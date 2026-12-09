using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Roofix.Core.Engine;
using Roofix.Core.Generation;
using Roofix.Core.Geometry;
using Roofix.Core.Model;
using Roofix.Revit.Infrastructure;

namespace Roofix.Revit.Services;

public sealed class ApplyReport
{
    public int Created, Updated, Kept, Deleted, Locked, Failed, Simplified, Natives;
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
        if (Simplified > 0) parts.Add($"{Simplified} simplificado(s)");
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
    public static ApplyReport Apply(Document doc, ProjectData pd, LotRecord lot, GenResult r, Element host, ShapeFactory f)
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

        var newMap = new Dictionary<string, string>();
        foreach (var g in r.Elements)
        {
            var catId = RfxCategories.IdFor(doc, g.Category);
            var hash = g.GeometryHash();
            DirectShape ds = null;
            if (lot.Elements.TryGetValue(g.Key, out var uid)) ds = doc.GetElement(uid) as DirectShape;
            if (ds != null && ds.IsValidObject)
            {
                var tag = Storage.Read(ds);
                if (tag?.Locked == true) { rep.Locked++; newMap[g.Key] = ds.UniqueId; continue; }
                if (ds.Category?.Id != catId)
                {
                    doc.Delete(ds.Id); ds = null;
                }
                else
                {
                    if (tag?.Hash != hash)
                    {
                        var geo = f.Build(g);
                        if (geo == null) { rep.Failed++; rep.Messages.Add($"Geometria inválida: {g.Name} ({g.Key})"); }
                        else if (TrySetShape(ds, geo, rep, g)) rep.Updated++;
                    }
                    else rep.Kept++;
                    Storage.Write(ds, lot.Id, g.Key, hash, false);
                    try { ds.SetName(g.Name ?? g.Role ?? "Roofix"); } catch { }
                    SharedParams.Fill(ds, g, label, lot.Tool);
                    newMap[g.Key] = ds.UniqueId;
                    continue;
                }
            }
            var shape = f.Build(g);
            if (shape == null) { rep.Failed++; rep.Messages.Add($"Geometria inválida: {g.Name} ({g.Key})"); continue; }
            ds = DirectShape.CreateElement(doc, catId);
            ds.ApplicationId = "Roofix";
            ds.ApplicationDataId = g.Key;
            if (!TrySetShape(ds, shape, rep, g)) { try { doc.Delete(ds.Id); } catch { } continue; }
            try { ds.SetName(g.Name ?? g.Role ?? "Roofix"); } catch { }
            Storage.Write(ds, lot.Id, g.Key, hash, false);
            SharedParams.Fill(ds, g, label, lot.Tool);
            newMap[g.Key] = ds.UniqueId;
            rep.Created++;
        }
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

        rep.Simplified = f.Simplified;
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
        // retira do tipo as camadas que este lote havia acrescentado
        var host = doc.GetElement(lot.RoofId);
        if (host != null) NativeCreator.ApplyLayers(doc, pd, host, new ApplyReport());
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

/// <summary>Cria elementos nativos do Revit: paredes (platibanda), aberturas, calhas, guarda-corpos e camadas do tipo.</summary>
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
        CreateGutters(doc, lot, r, host, rep);
        CreateRailings(doc, lot, r, host, rep);
    }

    static WallType ResolveWallType(Document doc, LotRecord lot)
    {
        string name = null;
        try { name = Core.Settings.CoverTemplate.FromJson(lot.TemplateJson)?.Parapet?.WallType; } catch { }
        var types = new FilteredElementCollector(doc).OfClass(typeof(WallType)).Cast<WallType>().Where(t => t.Kind == WallKind.Basic).ToList();
        return types.FirstOrDefault(t => t.Name == name) ?? types.OrderBy(t => Math.Abs(t.Width - Conv.ToFt(0.15))).FirstOrDefault();
    }

    // ------------------------------------------------------------------ calhas nativas (Telhado › Calha)
    static void CreateGutters(Document doc, LotRecord lot, GenResult r, Element host, ApplyReport rep)
    {
        if (r.Gutters.Count == 0) return;
        if (host is not RoofBase)
        {
            rep.Messages.Add("Calhas: o hospedeiro não é um telhado nativo; use Telhado › Calha do Revit manualmente.");
            return;
        }
        string name = null;
        try { name = Core.Settings.CoverTemplate.FromJson(lot.TemplateJson)?.Drainage?.RevitGutterType; } catch { }
        var types = new FilteredElementCollector(doc).OfClass(typeof(GutterType)).Cast<GutterType>().OrderBy(t => t.Name).ToList();
        var type = types.FirstOrDefault(t => t.Name == name) ?? types.FirstOrDefault();
        if (type == null)
        {
            rep.Messages.Add("Calhas: o projeto não tem nenhum tipo de calha (Telhado › Calha). Carregue um perfil de calha e gere de novo; o dimensionamento e os condutores foram criados.");
            return;
        }
        var edges = RoofEdges(host);
        int i = 0;
        foreach (var run in r.Gutters)
        {
            var refs = new List<Reference>();
            for (int k = 0; k + 1 < run.Count; k++)
            {
                var e = MatchEdge(edges, Conv.P(run[k]), Conv.P(run[k + 1]));
                if (e != null && !refs.Any(x => x.EqualTo(e.Reference))) refs.Add(e.Reference);
            }
            if (refs.Count == 0) { rep.Messages.Add($"Calha {i + 1}: nenhuma borda do telhado encontrada no beiral; use Telhado › Calha."); i++; continue; }
            // tenta uma calha contínua; se o Revit recusar (bordas não encadeadas), uma por borda
            try
            {
                var ra = new ReferenceArray();
                foreach (var x in refs) ra.Append(x);
                var g = doc.Create.NewGutter(type, ra);
                lot.Natives[$"CALHA-{++i}"] = g.UniqueId; rep.Natives++;
            }
            catch
            {
                foreach (var x in refs)
                {
                    try { var g = doc.Create.NewGutter(type, x); lot.Natives[$"CALHA-{++i}"] = g.UniqueId; rep.Natives++; }
                    catch (Exception ex) { rep.Messages.Add($"Calha {i + 1}: {ex.Message}"); }
                }
            }
        }
    }

    sealed record EdgeRef(Reference Reference, XYZ A, XYZ B);

    static List<EdgeRef> RoofEdges(Element host)
    {
        var list = new List<EdgeRef>();
        var opt = new Options { ComputeReferences = true, DetailLevel = ViewDetailLevel.Fine };
        var ge = host.get_Geometry(opt);
        if (ge == null) return list;
        foreach (var o in ge)
        {
            if (o is not Solid sol || sol.Edges.Size == 0) continue;
            foreach (Edge e in sol.Edges)
            {
                if (e.Reference == null || e.AsCurve() is not Line ln) continue;
                var a = ln.GetEndPoint(0); var b = ln.GetEndPoint(1);
                if (Math.Abs(a.Z - b.Z) > 0.01) continue; // beiral = borda horizontal
                list.Add(new EdgeRef(e.Reference, a, b));
            }
        }
        return list;
    }

    /// <summary>Borda horizontal do telhado alinhada ao trecho do beiral: a mais próxima em planta e, entre as próximas, a mais alta.</summary>
    static EdgeRef MatchEdge(List<EdgeRef> edges, XYZ a, XYZ b)
    {
        var d = new XYZ(b.X - a.X, b.Y - a.Y, 0);
        var len = d.GetLength();
        if (len < 0.05) return null;
        d = d / len;
        double Dist(XYZ p) { var v = new XYZ(p.X - a.X, p.Y - a.Y, 0); return Math.Abs(v.X * d.Y - v.Y * d.X); }
        double T(XYZ p) => (p.X - a.X) * d.X + (p.Y - a.Y) * d.Y;
        var cands = edges.Select(e =>
        {
            var ed = new XYZ(e.B.X - e.A.X, e.B.Y - e.A.Y, 0);
            var el = ed.GetLength();
            if (el < 0.05) return (E: e, Dist: double.MaxValue);
            var par = Math.Abs((ed / el).DotProduct(d));
            if (par < 0.995) return (E: e, Dist: double.MaxValue);
            double t0 = Math.Min(T(e.A), T(e.B)), t1 = Math.Max(T(e.A), T(e.B));
            var overlap = Math.Min(t1, len) - Math.Max(t0, 0);
            if (overlap < Math.Min(len, el) * 0.5) return (E: e, Dist: double.MaxValue);
            return (E: e, Dist: Math.Max(Dist(e.A), Dist(e.B)));
        }).Where(x => x.Dist < Conv.ToFt(0.5)).ToList();
        if (cands.Count == 0) return null;
        var best = cands.Min(x => x.Dist);
        return cands.Where(x => x.Dist < best + Conv.ToFt(0.03)).OrderByDescending(x => x.E.A.Z).First().E;
    }

    // ------------------------------------------------------------------ guarda-corpos nativos
    static void CreateRailings(Document doc, LotRecord lot, GenResult r, Element host, ApplyReport rep)
    {
        if (r.Railings.Count == 0) return;
        string name = null;
        try { name = Core.Settings.CoverTemplate.FromJson(lot.TemplateJson)?.Safety?.RailingType; } catch { }
        var types = new FilteredElementCollector(doc).OfClass(typeof(RailingType)).Cast<RailingType>().OrderBy(t => t.Name).ToList();
        var type = types.FirstOrDefault(t => t.Name == name) ?? types.FirstOrDefault(t => t.Name.Contains("1100")) ?? types.FirstOrDefault();
        if (type == null) { rep.Messages.Add("Guarda-corpo: o projeto não tem tipos de guarda-corpo; carregue um e gere de novo."); return; }
        var level = host != null ? doc.GetElement(host.LevelId) as Level : null;
        level ??= new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.ProjectElevation).FirstOrDefault();
        if (level == null) return;
        int i = 0;
        foreach (var spec in r.Railings)
        {
            try
            {
                if (spec.Path.Count < 2) continue;
                var z = level.ProjectElevation;
                var curves = new List<Curve>();
                for (int k = 0; k + 1 < spec.Path.Count; k++)
                {
                    var a = Conv.P(spec.Path[k]); var b = Conv.P(spec.Path[k + 1]);
                    var pa = new XYZ(a.X, a.Y, z); var pb = new XYZ(b.X, b.Y, z);
                    if (pa.DistanceTo(pb) > 0.05) curves.Add(Line.CreateBound(pa, pb));
                }
                if (curves.Count == 0) continue;
                var rail = Railing.Create(doc, CurveLoop.Create(curves), type.Id, level.Id);
                var baseZ = Conv.ToFt(spec.Path.Min(p => p.Z)) - level.ProjectElevation;
                rail.get_Parameter(BuiltInParameter.STAIRS_RAILING_HEIGHT_OFFSET)?.Set(baseZ);
                lot.Natives[spec.Key ?? $"GC-{++i}"] = rail.UniqueId;
                rep.Natives++;
            }
            catch (Exception ex) { rep.Messages.Add($"Guarda-corpo {spec.Key}: {ex.Message}"); }
        }
        var typeH = type.get_Parameter(BuiltInParameter.STAIRS_RAILING_HEIGHT)?.AsDouble() ?? 0;
        var wanted = r.Railings.Max(x => x.Height);
        if (typeH > 0 && Conv.ToM(typeH) + 0.005 < wanted)
            rep.Messages.Add($"Guarda-corpo: o tipo '{type.Name}' tem {Conv.ToM(typeH):0.00} m, abaixo da altura exigida de {wanted:0.00} m (NR-35/NBR 14718). Escolha outro tipo.");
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
