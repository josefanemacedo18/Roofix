using Autodesk.Revit.DB;
using Roofix.Core.Generation;
using Roofix.Core.Geometry;
using Roofix.Core.Model;
using Roofix.Revit.Infrastructure;

namespace Roofix.Revit.Services;

public sealed class ApplyReport
{
    public int Created, Updated, Kept, Deleted, Locked, Failed, Simplified, Natives;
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

/// <summary>Cria elementos nativos do Revit: paredes (platibanda), aberturas e telhados.</summary>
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

    /// <summary>Cria telhados a partir das especificações do gerador M1.</summary>
    public static List<ElementId> CreateRoofs(Document doc, GenResult r, Level level, RoofType type, ApplyReport rep)
    {
        var ids = new List<ElementId>();
        foreach (var s in r.Roofs)
        {
            try
            {
                var baseZ = level.ProjectElevation + Conv.ToFt(s.BaseOffset);
                if (!s.IsExtrusion)
                {
                    var fp = s.Footprint;
                    var ca = new CurveArray();
                    for (int k = 0; k < fp.Count; k++)
                        ca.Append(Line.CreateBound(new XYZ(Conv.ToFt(fp[k].X), Conv.ToFt(fp[k].Y), level.ProjectElevation), new XYZ(Conv.ToFt(fp[(k + 1) % fp.Count].X), Conv.ToFt(fp[(k + 1) % fp.Count].Y), level.ProjectElevation)));
                    var roof = doc.Create.NewFootPrintRoof(ca, level, type, out ModelCurveArray mca);
                    foreach (ModelCurve mc in mca)
                    {
                        var c = mc.GeometryCurve;
                        var a = Conv.V2(c.GetEndPoint(0)); var b = Conv.V2(c.GetEndPoint(1));
                        int idx = -1;
                        for (int k = 0; k < fp.Count; k++)
                        {
                            var p = fp[k]; var q = fp[(k + 1) % fp.Count];
                            if ((p.DistanceTo(a) < 0.01 && q.DistanceTo(b) < 0.01) || (p.DistanceTo(b) < 0.01 && q.DistanceTo(a) < 0.01)) { idx = k; break; }
                        }
                        bool slope = idx >= 0 && s.EdgeSlopes.ContainsKey(idx);
                        roof.set_DefinesSlope(mc, slope);
                        if (slope) roof.set_SlopeAngle(mc, Math.Tan(s.EdgeSlopes[idx]));
                    }
                    roof.get_Parameter(BuiltInParameter.ROOF_LEVEL_OFFSET_PARAM)?.Set(Conv.ToFt(s.BaseOffset));
                    if (s.CutoffOffset is double co)
                    {
                        roof.get_Parameter(BuiltInParameter.ROOF_UPTO_LEVEL_PARAM)?.Set(level.Id);
                        roof.get_Parameter(BuiltInParameter.ROOF_UPTO_LEVEL_OFFSET_PARAM)?.Set(Conv.ToFt(co));
                    }
                    ids.Add(roof.Id);
                }
                else
                {
                    var a = Conv.P(s.ProfileStart.WithZ(0)) + XYZ.BasisZ * baseZ;
                    var b = Conv.P(s.ProfileEnd.WithZ(0)) + XYZ.BasisZ * baseZ;
                    var m = Conv.P(s.ProfileMid.WithZ(0)) + XYZ.BasisZ * (baseZ + Conv.ToFt(s.ProfileMid.Z));
                    var view = doc.ActiveView;
                    var rp = doc.Create.NewReferencePlane(a, b, XYZ.BasisZ, view);
                    rp.Name = "Roofix " + (s.Name ?? "curvo") + " " + Guid.NewGuid().ToString("N")[..6];
                    var ca = new CurveArray();
                    ca.Append(Arc.Create(a, b, m));
                    var n = rp.GetPlane().Normal;
                    var dir = Conv.D(s.ExtrusionDir);
                    var len = Conv.ToFt(s.ExtrusionLength);
                    double start = 0, end = len;
                    if (n.DotProduct(dir) < 0) { start = -len; end = 0; }
                    var roof = doc.Create.NewExtrusionRoof(ca, rp, level, type, start, end);
                    ids.Add(roof.Id);
                }
            }
            catch (Exception ex) { rep.Messages.Add($"{s.Name}: {ex.Message}"); rep.Failed++; }
        }
        return ids;
    }
}
