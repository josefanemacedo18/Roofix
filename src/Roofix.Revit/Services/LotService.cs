using Autodesk.Revit.DB;
using Roofix.Core.Engine;
using Roofix.Core.Generation;
using Roofix.Core.Geometry;
using Roofix.Core.Model;
using Roofix.Revit.Infrastructure;

namespace Roofix.Revit.Services;

public sealed class ApplyReport
{
    public int Created, Updated, Kept, Deleted, Locked, Failed, Simplified, Natives, Omitted;
    /// <summary>O tipo do hospedeiro recebeu/perdeu camadas: a face superior pode ter mudado.</summary>
    public bool TypeChanged;
    public List<string> Messages { get; } = new();
    public override string ToString()
    {
        var parts = new List<string>();
        if (Created > 0) parts.Add($"{Created} criado(s)");
        if (Updated > 0) parts.Add($"{Updated} atualizado(s)");
        if (Kept > 0) parts.Add($"{Kept} sem alteração");
        if (Deleted > 0) parts.Add($"{Deleted} removido(s)");
        if (Locked > 0) parts.Add($"{Locked} travado(s) preservado(s)");
        if (Natives > 0) parts.Add($"{Natives} elemento(s) nativo(s)");
        if (Simplified > 0) parts.Add($"{Simplified} peça(s) simplificada(s)");
        if (Omitted > 0) parts.Add($"{Omitted} parte(s) de conjunto omitida(s) (geometria recusada pelo Revit)");
        if (Failed > 0) parts.Add($"{Failed} com falha de geometria");
        return parts.Count == 0 ? "Nada a alterar." : string.Join(" · ", parts);
    }
}

/// <summary>Cria/atualiza os elementos de um lote no modelo com regeneração incremental.</summary>
public static class LotService
{
    public static LotRecord FindSingle(ProjectData pd, string tool, string roofId) =>
        pd.Lots.FirstOrDefault(l => l.Tool == tool && l.RoofId == roofId);

    public static IEnumerable<ElementId> ElementIds(Document doc, LotRecord lot)
    {
        foreach (var uid in lot.Elements.Values.Concat(lot.Natives.Values))
        {
            var e = doc.GetElement(uid);
            if (e != null && e.IsValidObject) yield return e.Id;
        }
    }

    /// <summary>Aplica o resultado. Deve rodar dentro de uma transação.</summary>
    /// <param name="baker">Quando informado, as peças do madeiramento/ferragem viram instâncias de família.</param>
    public static ApplyReport Apply(Document doc, ProjectData pd, LotRecord lot, GenResult r, Element host, ShapeFactory f, FamilyBaker baker = null)
    {
        var rep = new ApplyReport();
        if (!pd.Lots.Contains(lot)) pd.Lots.Add(lot);
        var label = lot.Label;

        // chaves únicas
        var seen = new Dictionary<string, int>();
        foreach (var g in r.Elements)
        {
            g.Key ??= "EL";
            if (seen.TryGetValue(g.Key, out var n)) { seen[g.Key] = n + 1; g.Key = $"{g.Key}#{n + 1}"; }
            else seen[g.Key] = 0;
        }
        Level level = null;
        if (baker != null)
        {
            level = host != null ? doc.GetElement(host.LevelId) as Level : null;
            level ??= new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.ProjectElevation).FirstOrDefault();
        }

        var newMap = new Dictionary<string, string>();
        int asFamily = 0, familyFallback = 0;
        foreach (var g in r.Elements)
        {
            var catId = RfxCategories.IdFor(doc, g.Category);
            var hash = g.GeometryHash();
            bool wantFamily = baker != null && FamilyBaker.Wants(g);
            Element old = null;
            if (lot.Elements.TryGetValue(g.Key, out var uid)) old = doc.GetElement(uid);
            if (old != null && old.IsValidObject)
            {
                var tag = Storage.Read(old);
                if (tag?.Locked == true) { rep.Locked++; newMap[g.Key] = old.UniqueId; continue; }
                bool sameKind = wantFamily ? old is FamilyInstance : old is DirectShape;
                if (sameKind && tag?.Hash == hash && (old is FamilyInstance || old.Category?.Id == catId))
                {
                    rep.Kept++;
                    if (old is DirectShape ds0) try { ds0.SetName(g.Name ?? g.Role ?? "Roofix"); } catch { }
                    SharedParams.Fill(old, g, label, lot.Tool);
                    newMap[g.Key] = old.UniqueId;
                    if (old is FamilyInstance) asFamily++;
                    continue;
                }
                if (sameKind && old is DirectShape ds1 && ds1.Category?.Id == catId)
                {
                    var geo = f.Build(g);
                    if (geo == null) { rep.Failed++; rep.Messages.Add($"Geometria inválida: {g.Name} ({g.Key})"); }
                    else if (TrySetShape(ds1, geo, rep, g)) rep.Updated++;
                    Storage.Write(ds1, lot.Id, g.Key, hash, false);
                    try { ds1.SetName(g.Name ?? g.Role ?? "Roofix"); } catch { }
                    SharedParams.Fill(ds1, g, label, lot.Tool);
                    newMap[g.Key] = ds1.UniqueId;
                    continue;
                }
                // mudou de tipo (família ↔ forma direta) ou de geometria numa família: recria
                try { doc.Delete(old.Id); } catch { }
                rep.Deleted++;
            }
            if (wantFamily)
            {
                var fi = baker.Place(g, level);
                if (fi != null)
                {
                    Storage.Write(fi, lot.Id, g.Key, hash, false);
                    SharedParams.Fill(fi, g, label, lot.Tool);
                    newMap[g.Key] = fi.UniqueId;
                    rep.Created++; asFamily++;
                    continue;
                }
                familyFallback++;
            }
            var shape = f.Build(g);
            if (shape == null) { rep.Failed++; rep.Messages.Add($"Geometria inválida: {g.Name} ({g.Key})"); continue; }
            var ds = DirectShape.CreateElement(doc, catId);
            ds.ApplicationId = "Roofix";
            ds.ApplicationDataId = g.Key;
            if (!TrySetShape(ds, shape, rep, g)) { try { doc.Delete(ds.Id); } catch { } continue; }
            try { ds.SetName(g.Name ?? g.Role ?? "Roofix"); } catch { }
            Storage.Write(ds, lot.Id, g.Key, hash, false);
            SharedParams.Fill(ds, g, label, lot.Tool);
            newMap[g.Key] = ds.UniqueId;
            rep.Created++;
        }
        if (asFamily > 0) rep.Messages.Add($"{lot.Label}: {asFamily} peça(s) como família do Revit ({baker?.Families ?? 0} família(s) nova(s)).");
        if (familyFallback > 0) rep.Messages.Add($"{lot.Label}: {familyFallback} peça(s) ficaram como forma direta. {baker?.Problem}");
        // remove os que não existem mais (exceto travados)
        foreach (var kv in lot.Elements)
        {
            if (newMap.ContainsKey(kv.Key)) continue;
            var e = doc.GetElement(kv.Value);
            if (e == null || !e.IsValidObject) continue;
            if (Storage.Read(e)?.Locked == true) { newMap[kv.Key] = kv.Value; rep.Locked++; continue; }
            doc.Delete(e.Id); rep.Deleted++;
        }
        lot.Elements = newMap;

        // elementos nativos: recria
        foreach (var uid in lot.Natives.Values)
        {
            var e = doc.GetElement(uid);
            if (e != null && e.IsValidObject && Storage.Read(e)?.Locked != true) { try { doc.Delete(e.Id); } catch { } }
        }
        lot.Natives = new Dictionary<string, string>();
        NativeCreator.Create(doc, lot, r, host, rep);

        // modo textura: pinta as faces das águas (e despinta as que este lote havia pintado)
        if (host != null && (r.Textures.Count > 0 || lot.Painted?.Count > 0)) TextureService.Paint(doc, host, lot, r.Textures, rep);

        rep.Simplified = f.Simplified;
        rep.Omitted = f.PartsOmitted;
        lot.ResultJson = ResultStore.Serialize(r);
        // camadas (laje, telhado verde, invertida) entram no tipo nativo do telhado/piso
        if (NativeCreator.ApplyLayers(doc, pd, host, rep)) rep.TypeChanged = true;
        lot.Summary = new Dictionary<string, string>(r.Summary);
        lot.Errors = r.Issues.Count(i => i.Level == IssueLevel.Erro);
        lot.Warnings = r.Issues.Count(i => i.Level == IssueLevel.Atencao);
        lot.Updated = DateTime.Now;
        return rep;
    }

    static bool TrySetShape(DirectShape ds, IList<GeometryObject> geo, ApplyReport rep, GenElement g)
    {
        try { ds.SetShape(geo); return true; }
        catch (Exception ex) { rep.Failed++; rep.Messages.Add($"Geometria recusada pelo Revit: {g.Name} ({g.Key}): {ex.Message}"); return false; }
    }

    /// <summary>Exclui o lote (elementos travados podem ser mantidos). Deve rodar dentro de uma transação.</summary>
    public static int Delete(Document doc, ProjectData pd, LotRecord lot, bool keepLocked)
    {
        int n = 0;
        foreach (var uid in lot.Elements.Values.Concat(lot.Natives.Values).ToList())
        {
            var e = doc.GetElement(uid);
            if (e == null || !e.IsValidObject) continue;
            if (keepLocked && Storage.Read(e)?.Locked == true) continue;
            try { doc.Delete(e.Id); n++; } catch { }
        }
        pd.Lots.Remove(lot);
        // retira do tipo as camadas que este lote havia acrescentado e a pintura do modo textura
        var host = doc.GetElement(lot.RoofId);
        if (host != null)
        {
            try { TextureService.Unpaint(doc, host, lot); } catch { }
            NativeCreator.ApplyLayers(doc, pd, host, new ApplyReport());
        }
        return n;
    }

    /// <summary>Remove do registro elementos que o usuário apagou manualmente e lotes vazios.</summary>
    public static void Purge(Document doc, ProjectData pd)
    {
        foreach (var lot in pd.Lots.ToList())
        {
            lot.Elements = lot.Elements.Where(kv => doc.GetElement(kv.Value) is Element e && e.IsValidObject).ToDictionary(kv => kv.Key, kv => kv.Value);
            lot.Natives = lot.Natives.Where(kv => doc.GetElement(kv.Value) is Element e && e.IsValidObject).ToDictionary(kv => kv.Key, kv => kv.Value);
            if (lot.Elements.Count == 0 && lot.Natives.Count == 0 && doc.GetElement(lot.RoofId) == null) pd.Lots.Remove(lot);
        }
    }

    public static List<GenResult> Results(ProjectData pd, string roofId = null) =>
        pd.Lots.Where(l => roofId == null || l.RoofId == roofId).Select(l => ResultStore.Deserialize(l.ResultJson)).Where(r => r != null).ToList();
}

/// <summary>Cria elementos nativos do Revit: paredes (platibanda), aberturas e camadas do tipo.</summary>
public static class NativeCreator
{
    public static void Create(Document doc, LotRecord lot, GenResult r, Element host, ApplyReport rep)
    {
        int i = 0;
        if (r.Walls.Count > 0)
        {
            var level = host != null ? doc.GetElement(host.LevelId) as Level : null;
            level ??= new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.ProjectElevation).FirstOrDefault();
            var wallType = ResolveWallType(doc, lot);
            foreach (var w in r.Walls)
            {
                try
                {
                    if (w.A.DistanceTo(w.B) < 0.05 || w.Height <= 0.01 || level == null || wallType == null) continue;
                    var line = Line.CreateBound(Conv.P(w.A), Conv.P(w.B.WithZ(w.A.Z)));
                    var offset = Conv.ToFt(w.A.Z) - level.ProjectElevation;
                    var wall = Wall.Create(doc, line, wallType.Id, level.Id, Conv.ToFt(w.Height), offset, false, false);
                    lot.Natives[w.Key ?? $"PAREDE-{++i}"] = wall.UniqueId;
                    rep.Natives++;
                }
                catch (Exception ex) { rep.Messages.Add($"Parede {w.Key}: {ex.Message}"); }
            }
        }
        if (r.Openings.Count > 0)
        {
            if (host is HostObject && (host is RoofBase || host is Floor))
            {
                var z = host.get_BoundingBox(null)?.Min.Z ?? 0;
                foreach (var o in r.Openings)
                {
                    try
                    {
                        var poly = Poly2.EnsureCcw(Poly2.Clean(o.PlanPolygon, 0.003));
                        if (poly.Count < 3) continue;
                        var ca = new CurveArray();
                        for (int k = 0; k < poly.Count; k++)
                            ca.Append(Line.CreateBound(new XYZ(Conv.ToFt(poly[k].X), Conv.ToFt(poly[k].Y), z), new XYZ(Conv.ToFt(poly[(k + 1) % poly.Count].X), Conv.ToFt(poly[(k + 1) % poly.Count].Y), z)));
                        var op = doc.Create.NewOpening(host, ca, false);
                        lot.Natives[o.Key ?? $"ABERTURA-{++i}"] = op.UniqueId;
                        rep.Natives++;
                    }
                    catch (Exception ex) { rep.Messages.Add($"Abertura {o.Key}: {ex.Message}"); }
                }
            }
            else rep.Messages.Add("Aberturas não recortadas: o hospedeiro não é telhado/piso nativo.");
        }
    }

    static WallType ResolveWallType(Document doc, LotRecord lot)
    {
        string name = null;
        try { name = Core.Settings.CoverTemplate.FromJson(lot.TemplateJson)?.Parapet?.WallType; } catch { }
        var types = new FilteredElementCollector(doc).OfClass(typeof(WallType)).Cast<WallType>().Where(t => t.Kind == WallKind.Basic).ToList();
        return types.FirstOrDefault(t => t.Name == name) ?? types.OrderBy(t => Math.Abs(t.Width - Conv.ToFt(0.15))).FirstOrDefault();
    }

    // ------------------------------------------------------------------ camadas no tipo nativo
    /// <summary>Ordem das camadas de baixo para cima: impermeabilização da laje, invertida, telhado verde.</summary>
    static readonly string[] LayerOrder = { Tools.Laje, Tools.Invertida, Tools.TelhadoVerde };
    const string LayerPrefix = "Roofix ";
    const string TypeSuffix = " + Roofix";

    /// <summary>
    /// Acrescenta ao tipo do telhado/piso (lado externo = topo) as camadas pedidas por todos os lotes deste hospedeiro.
    /// O tipo original nunca é alterado: o hospedeiro passa para uma cópia "&lt;tipo&gt; + Roofix".
    /// Retorna true se a estrutura do tipo mudou. Deve rodar dentro de uma transação.
    /// </summary>
    public static bool ApplyLayers(Document doc, ProjectData pd, Element host, ApplyReport rep)
    {
        if (host is not (RoofBase or Floor)) return false;
        if (doc.GetElement(host.GetTypeId()) is not HostObjAttributes type) return false;
        var cs = type.GetCompoundStructure();
        if (cs == null || cs.LayerCount == 0) return false;

        // camadas desejadas, de baixo para cima
        var specs = pd.Lots.Where(l => l.RoofId == host.UniqueId)
            .OrderBy(l => { var k = Array.IndexOf(LayerOrder, l.Tool); return k < 0 ? 99 : k; })
            .Select(l => ResultStore.Deserialize(l.ResultJson)).Where(x => x != null)
            .SelectMany(x => x.Layers).Where(L => L.ThicknessM >= 0.001).ToList();
        var desired = Enumerable.Reverse(specs) // índice 0 = camada externa (topo)
            .Select(L => (W: Conv.ToFt(L.ThicknessM), Mat: Name(L), Ins: L.Insulation)).ToList();

        var layers = cs.GetLayers();
        int ext = cs.GetNumberOfShellLayers(ShellLayerType.Exterior);
        int intr = cs.GetNumberOfShellLayers(ShellLayerType.Interior);
        string MatName(CompoundStructureLayer L) => (doc.GetElement(L.MaterialId) as Material)?.Name ?? "";
        int old = 0;
        while (old < layers.Count && old < ext && MatName(layers[old]).StartsWith(LayerPrefix, StringComparison.Ordinal)) old++;
        bool same = old == desired.Count && Enumerable.Range(0, old).All(k => Math.Abs(layers[k].Width - desired[k].W) < 1e-6 && MatName(layers[k]) == desired[k].Mat);
        if (same) return false;
        if (old == 0 && desired.Count == 0) return false;

        try
        {
            int sIdx = cs.StructuralMaterialIndex, vIdx = cs.VariableLayerIndex;
            int shift = desired.Count - old;
            var cache = new Dictionary<string, ElementId>();
            var nl = new List<CompoundStructureLayer>();
            foreach (var d in desired)
                nl.Add(new CompoundStructureLayer(d.W, d.Ins ? MaterialFunctionAssignment.Insulation : MaterialFunctionAssignment.Finish2, Materials.Get(doc, d.Mat, cache)));
            nl.AddRange(layers.Skip(old));
            cs.SetLayers(nl);
            cs.SetNumberOfShellLayers(ShellLayerType.Exterior, Math.Max(0, ext + shift));
            cs.SetNumberOfShellLayers(ShellLayerType.Interior, intr);
            if (sIdx >= 0) try { cs.StructuralMaterialIndex = sIdx + shift; } catch { }
            if (vIdx >= 0) try { cs.VariableLayerIndex = vIdx + shift; } catch { }
            if (!cs.IsValid(doc, out _, out _)) { rep.Messages.Add($"Camadas: a estrutura do tipo '{type.Name}' não aceitou as camadas do Roofix; tipo mantido."); return false; }

            var target = OwnType(doc, host, type);
            target.SetCompoundStructure(cs);
            if (target.Id != type.Id) host.ChangeTypeId(target.Id);
            rep.Messages.Add(desired.Count > 0
                ? $"Camadas: {desired.Count} camada(s) acrescentada(s) ao tipo '{target.Name}' (Editar tipo › Estrutura)."
                : $"Camadas do Roofix retiradas do tipo '{target.Name}'.");
            return true;
        }
        catch (Exception ex) { rep.Messages.Add($"Camadas: {ex.Message}"); return false; }
    }

    static string Name(LayerSpec L)
    {
        var n = string.IsNullOrWhiteSpace(L.Material) ? LayerPrefix + L.Name : L.Material;
        return n.StartsWith(LayerPrefix, StringComparison.Ordinal) ? n : LayerPrefix + n;
    }

    /// <summary>Tipo exclusivo do hospedeiro: reaproveita "&lt;tipo&gt; + Roofix" se só ele o usa; senão duplica.</summary>
    static HostObjAttributes OwnType(Document doc, Element host, HostObjAttributes type)
    {
        if (type.Name.Contains(TypeSuffix))
        {
            var users = new FilteredElementCollector(doc).WhereElementIsNotElementType().OfCategoryId(host.Category.Id)
                .Where(e => e.GetTypeId() == type.Id).Take(2).Count();
            if (users <= 1) return type;
        }
        var baseName = type.Name.Contains(TypeSuffix) ? type.Name[..type.Name.IndexOf(TypeSuffix, StringComparison.Ordinal)] : type.Name;
        var taken = new HashSet<string>(new FilteredElementCollector(doc).OfClass(type.GetType()).Select(t => t.Name));
        var name = baseName + TypeSuffix;
        for (int k = 2; taken.Contains(name); k++) name = $"{baseName}{TypeSuffix} {k}";
        return (HostObjAttributes)type.Duplicate(name);
    }
}
