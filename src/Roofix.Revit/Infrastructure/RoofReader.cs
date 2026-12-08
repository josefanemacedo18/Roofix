using Autodesk.Revit.DB;
using Roofix.Core.Analysis;
using Roofix.Core.Geometry;
using Roofix.Core.Model;

namespace Roofix.Revit.Infrastructure;

/// <summary>Lê telhados, pisos e lajes do Revit e monta a entrada do analisador.</summary>
public static class RoofReader
{
    public static bool IsRoofLike(Element e) => e is RoofBase || e is Floor || (e?.Category != null && e.Category.Id.Value == (long)BuiltInCategory.OST_Roofs && e is not DirectShape);

    public static RoofInput Read(Document doc, Element el)
    {
        var input = new RoofInput { RoofKey = el.UniqueId, Name = el.Name, IsFloor = el is Floor };
        // faces superiores
        var faces = new List<Face>();
        if (el is HostObject ho)
        {
            try
            {
                foreach (var r in HostObjectUtils.GetTopFaces(ho))
                    if (el.GetGeometryObjectFromReference(r) is Face f) faces.Add(f);
            }
            catch { /* alguns tipos não suportam */ }
        }
        if (faces.Count == 0) faces.AddRange(UpwardFaces(el));
        foreach (var f in faces)
        {
            if (f is PlanarFace pf)
            {
                var loops = new List<List<Vec3>>();
                foreach (EdgeArray ea in pf.EdgeLoops)
                {
                    var pts = new List<Vec3>();
                    foreach (Edge e in ea)
                    {
                        var tess = e.Tessellate();
                        // a aresta pode estar invertida em relação ao laço; o analisador reordena pela proximidade
                        for (int i = 0; i < tess.Count - 1; i++) pts.Add(Conv.V(tess[i]));
                    }
                    var ordered = OrderLoop(pf, ea);
                    loops.Add(ordered.Count >= 3 ? ordered : pts);
                }
                if (loops.Count > 0 && loops[0].Count >= 3)
                {
                    // o primeiro laço deve ser o externo: escolhe o de maior área
                    var outerIdx = 0; double best = -1;
                    for (int i = 0; i < loops.Count; i++)
                    {
                        var a = Math.Abs(NewellArea(loops[i]));
                        if (a > best) { best = a; outerIdx = i; }
                    }
                    if (outerIdx != 0) (loops[0], loops[outerIdx]) = (loops[outerIdx], loops[0]);
                    input.Faces.Add(loops);
                }
            }
            else
            {
                input.CurvedSurfaces.Add(new CurvedSurface { Area = f.Area * Conv.Ft * Conv.Ft, ProjectedArea = ProjectedArea(f) });
            }
        }
        // espessura
        try
        {
            if (el is RoofBase rb && rb.RoofType?.GetCompoundStructure() is CompoundStructure cs) input.Thickness = Conv.ToM(cs.GetWidth());
            else if (el is Floor fl && fl.FloorType?.GetCompoundStructure() is CompoundStructure cs2) input.Thickness = Conv.ToM(cs2.GetWidth());
        }
        catch { }
        if (input.Thickness <= 0) input.Thickness = 0.02;
        // níveis
        var level = doc.GetElement(el.LevelId) as Level;
        var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().ToList();
        input.LevelElevation = level != null ? Conv.ToM(level.ProjectElevation) : 0;
        input.GroundElevation = levels.Count > 0 ? Conv.ToM(levels.Min(l => l.ProjectElevation)) : 0;
        // norte verdadeiro e latitude
        try
        {
            var pl = doc.ActiveProjectLocation;
            // transformação interna → compartilhada: o +Y compartilhado é o norte verdadeiro
            var north = pl.GetTotalTransform().Inverse.OfVector(XYZ.BasisY);
            input.TrueNorthAngle = Math.Atan2(north.X, north.Y);
            var site = pl.GetSiteLocation();
            if (site != null) input.LatitudeDeg = site.Latitude * 180 / Math.PI;
        }
        catch { }
        input.Supports = ReadSupports(doc, el, input);
        return input;
    }

    static List<Vec3> OrderLoop(PlanarFace pf, EdgeArray ea)
    {
        // percorre as arestas com a orientação correta do laço (Edge.AsCurveFollowingFace)
        var pts = new List<Vec3>();
        try
        {
            foreach (Edge e in ea)
            {
                var c = e.AsCurveFollowingFace(pf);
                var tess = c.Tessellate();
                for (int i = 0; i < tess.Count - 1; i++) pts.Add(Conv.V(tess[i]));
            }
        }
        catch { pts.Clear(); }
        return pts;
    }

    static double NewellArea(List<Vec3> l) => RoofAnalyzer.NewellNormal(l).Length; // proporcional à área

    static double ProjectedArea(Face f)
    {
        try
        {
            var mesh = f.Triangulate();
            double a = 0;
            for (int i = 0; i < mesh.NumTriangles; i++)
            {
                var t = mesh.get_Triangle(i);
                var p0 = Conv.V(t.get_Vertex(0)); var p1 = Conv.V(t.get_Vertex(1)); var p2 = Conv.V(t.get_Vertex(2));
                a += Math.Abs((p1.X - p0.X) * (p2.Y - p0.Y) - (p2.X - p0.X) * (p1.Y - p0.Y)) / 2;
            }
            return a;
        }
        catch { return 0; }
    }

    static IEnumerable<Face> UpwardFaces(Element el)
    {
        var opt = new Options { ComputeReferences = false, DetailLevel = ViewDetailLevel.Fine };
        var geo = el.get_Geometry(opt);
        if (geo == null) yield break;
        foreach (var s in Solids(geo))
            foreach (Face f in s.Faces)
            {
                if (f is PlanarFace pf)
                {
                    if (pf.FaceNormal.Z > 0.05) yield return pf;
                }
                else
                {
                    bool up = false;
                    try { var bb = f.GetBoundingBox(); up = f.ComputeNormal((bb.Min + bb.Max) / 2).Z > 0.05; } catch { }
                    if (up) yield return f;
                }
            }
    }

    static IEnumerable<Solid> Solids(GeometryElement ge)
    {
        foreach (var o in ge)
        {
            if (o is Solid s && s.Volume > 1e-9) yield return s;
            else if (o is GeometryInstance gi) foreach (var x in Solids(gi.GetInstanceGeometry())) yield return x;
        }
    }

    /// <summary>Paredes e vigas sob o telhado viram apoios (linha em planta + cota de topo).</summary>
    static List<Support> ReadSupports(Document doc, Element roof, RoofInput input)
    {
        var res = new List<Support>();
        var bb = roof.get_BoundingBox(null);
        if (bb == null) return res;
        var outline = new Outline(new XYZ(bb.Min.X, bb.Min.Y, bb.Min.Z - Conv.ToFt(6)), new XYZ(bb.Max.X, bb.Max.Y, bb.Max.Z));
        var filter = new BoundingBoxIntersectsFilter(outline);
        foreach (var w in new FilteredElementCollector(doc).OfClass(typeof(Wall)).WherePasses(filter).Cast<Wall>())
        {
            if (w.WallType?.Kind == WallKind.Curtain) continue;
            if (w.Location is not LocationCurve lc || lc.Curve is not Line line) continue;
            var wb = w.get_BoundingBox(null);
            if (wb == null) continue;
            res.Add(new Support { A = Conv.V2(line.GetEndPoint(0)), B = Conv.V2(line.GetEndPoint(1)), TopZ = Conv.ToM(wb.Max.Z), Width = Conv.ToM(w.Width), Kind = "Parede", SourceId = w.UniqueId });
        }
        foreach (var b in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralFraming).WhereElementIsNotElementType().WherePasses(filter))
        {
            if (b is DirectShape) continue;
            if (b.Location is not LocationCurve lc || lc.Curve is not Line line) continue;
            var wb = b.get_BoundingBox(null);
            if (wb == null) continue;
            // largura: extensão da caixa envolvente perpendicular ao eixo (vigas alinhadas); senão um valor típico
            var d = line.Direction;
            double width = Math.Abs(d.X) > 0.97 ? wb.Max.Y - wb.Min.Y : Math.Abs(d.Y) > 0.97 ? wb.Max.X - wb.Min.X : Conv.ToFt(0.15);
            width = Math.Clamp(Conv.ToM(width), 0.05, 1.0);
            res.Add(new Support { A = Conv.V2(line.GetEndPoint(0)), B = Conv.V2(line.GetEndPoint(1)), TopZ = Conv.ToM(wb.Max.Z), Width = width, Kind = "Viga", SourceId = b.UniqueId });
        }
        return res;
    }

    public static RoofModel Analyze(Document doc, Element el, out RoofInput input)
    {
        input = Read(doc, el);
        return RoofAnalyzer.Analyze(input);
    }
}
