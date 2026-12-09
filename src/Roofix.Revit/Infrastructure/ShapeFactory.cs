using Autodesk.Revit.DB;
using Roofix.Core.Generation;
using Roofix.Core.Geometry;
using CoreCatalog = Roofix.Core.Catalog.Catalog;

namespace Roofix.Revit.Infrastructure;

/// <summary>Converte elementos do núcleo em sólidos do Revit (com cortes de extremidade e materiais).</summary>
public sealed class ShapeFactory
{
    readonly Document _doc;
    readonly CoreCatalog _cat;
    readonly Dictionary<string, ElementId> _materials = new(StringComparer.OrdinalIgnoreCase);
    readonly double _minEdgeFt;
    public int Simplified { get; private set; }
    public int Failed { get; private set; }
    /// <summary>Partes de conjuntos (fiadas, segmentos de calha…) que o Revit recusou e ficaram de fora.</summary>
    public int PartsOmitted { get; private set; }

    public ShapeFactory(Document doc, CoreCatalog cat)
    {
        _doc = doc; _cat = cat;
        _mesh = new MeshBuilder(cat);
        _minEdgeFt = Math.Max(doc.Application.ShortCurveTolerance * 1.5, Conv.ToFt(0.0009));
    }

    public ElementId Material(string name, string color = null) => Materials.Get(_doc, name, _materials, color);

    /// <summary>Material único quando a geometria vai para uma família (o material entra pelo parâmetro da família).</summary>
    public bool ForFamily { get; set; }

    /// <summary>
    /// Geometria pela malha do núcleo (padrão): peças já cortadas e recortadas fora do Revit, sem operações booleanas,
    /// criadas com TessellatedShapeBuilder. Rápido e igual à pré-visualização. Desligado = sólidos do Revit (famílias).
    /// </summary>
    public bool UseMesh { get; set; } = true;
    public DetailLevel Detail { get => _mesh.Detail; set => _mesh.Detail = value; }
    readonly MeshBuilder _mesh;
    /// <summary>Elementos que ficaram como malha (sem sólido): telhas e peças muito recortadas.</summary>
    public int AsMesh { get; private set; }

    /// <summary>Cria os sólidos do elemento. Em caso de falha tenta uma versão simplificada (sem cortes / caixa envolvente).</summary>
    public IList<GeometryObject> Build(GenElement e)
    {
        if (UseMesh && e.Kind != ShapeKind.Lines)
        {
            try
            {
                var r = Tessellate(e);
                if (r != null && r.Count > 0) return r;
            }
            catch { /* cai no caminho de sólidos */ }
        }
        if (e.Kind == ShapeKind.Composite) return Composite(e);
        var opts = new SolidOptions(ForFamily ? ElementId.InvalidElementId : Material(e.MaterialName, e.Color), ElementId.InvalidElementId);
        try
        {
            var s = BuildSolid(e, opts, withCuts: true);
            if (Valid(s)) return new List<GeometryObject> { s };
        }
        catch { /* tenta simplificar */ }
        try
        {
            var s = BuildSolid(e, opts, withCuts: false);
            if (Valid(s)) { Simplified++; return new List<GeometryObject> { s }; }
        }
        catch { }
        try
        {
            var s = Fallback(e, opts);
            if (Valid(s)) { Simplified++; return new List<GeometryObject> { s }; }
        }
        catch { }
        Failed++;
        return null;
    }

    static bool Valid(Solid s) => s != null && s.Volume > 1e-9 && s.Faces.Size > 0;

    // ------------------------------------------------------------------ malha do núcleo → TessellatedShapeBuilder
    /// <summary>Limite de triângulos para tentar sólido; acima disso (fiadas de telha) vai direto como malha, bem mais leve.</summary>
    const int SolidTriangleLimit = 3000;

    IList<GeometryObject> Tessellate(GenElement e)
    {
        var parts = _mesh.Build(e);
        if (parts.Count == 0) return null;
        int tris = parts.Sum(p => p.Mesh.TriangleCount);
        bool trySolid = tris <= SolidTriangleLimit && e.Category != Cat.Cobertura;
        var b = new TessellatedShapeBuilder();
        int faces = 0;
        foreach (var part in parts)
        {
            var mat = ForFamily ? ElementId.InvalidElementId : Material(part.Material ?? e.MaterialName, part.Color ?? e.Color);
            var m = part.Mesh;
            b.OpenConnectedFaceSet(trySolid);
            for (int i = 0; i + 2 < m.T.Count; i += 3)
            {
                var a = m.V[m.T[i]]; var c = m.V[m.T[i + 1]]; var d = m.V[m.T[i + 2]];
                if ((c - a).Cross(d - a).Length < 1e-10) continue;
                b.AddFace(new TessellatedFace(new List<XYZ> { Conv.P(a), Conv.P(c), Conv.P(d) }, mat));
                faces++;
            }
            b.CloseConnectedFaceSet();
        }
        if (faces == 0) return null;
        b.Target = trySolid ? TessellatedShapeBuilderTarget.AnyGeometry : TessellatedShapeBuilderTarget.Mesh;
        b.Fallback = TessellatedShapeBuilderFallback.Mesh;
        b.Build();
        var res = b.GetBuildResult();
        if (res.Outcome == TessellatedShapeBuilderOutcome.Nothing) return null;
        var objs = res.GetGeometricalObjects();
        if (objs == null || objs.Count == 0) return null;
        if (objs.Any(o => o is Autodesk.Revit.DB.Mesh)) AsMesh++;
        return objs;
    }

    // ------------------------------------------------------------------ composto (telhas por água, calha, cumeeira…)
    /// <summary>
    /// Um sólido por parte (cada uma com seu material). Partes com recorte são intersectadas com o prisma do polígono da água
    /// e têm as aberturas subtraídas. Uma parte que falhar é simplificada ou omitida sem derrubar o conjunto.
    /// </summary>
    IList<GeometryObject> Composite(GenElement e)
    {
        var list = new List<GeometryObject>();
        if (e.Parts == null) return null;
        int failed = 0;
        foreach (var part in e.Parts)
        {
            if (part == null || part.Kind == ShapeKind.Composite) continue;
            var mat = ForFamily ? ElementId.InvalidElementId : Material(part.MaterialName ?? e.MaterialName, part.Color ?? e.Color);
            var opts = new SolidOptions(mat, ElementId.InvalidElementId);
            Solid s = null;
            try { s = BuildSolid(part, opts, withCuts: true); } catch { }
            if (!Valid(s)) { try { s = BuildSolid(part, opts, withCuts: false); if (Valid(s)) Simplified++; } catch { s = null; } }
            bool clip = part.ClipPolygon != null && part.ClipPolygon.Count >= 3;
            if (!Valid(s))
            {
                // fiada recortada que não pôde ser modelada: placa com o contorno já recortado
                s = clip ? FlatBand(part, opts) : null;
                if (Valid(s)) { Simplified++; list.Add(s); } else failed++;
                continue;
            }
            if (clip)
            {
                bool outside;
                var clipped = Clip(s, part, opts, out outside);
                if (clipped == null)
                {
                    if (outside) continue; // a fiada inteira está fora da água
                    clipped = FlatBand(part, opts);
                    if (!Valid(clipped)) { failed++; continue; }
                    Simplified++;
                }
                s = clipped;
            }
            list.Add(s);
        }
        PartsOmitted += failed;
        if (list.Count == 0) { Failed++; return null; }
        return list;
    }

    /// <summary>Recorta a parte pelo prisma da água. Retorna null se o recorte falhou (<paramref name="outside"/> = a parte está toda fora).</summary>
    Solid Clip(Solid s, GenElement part, SolidOptions o, out bool outside)
    {
        outside = false;
        var n = ClipNormal(part);
        var depth = Math.Max(part.ClipDepth, 0.05);
        try
        {
            var prism = Prism(part.ClipPolygon, n, depth, o);
            if (prism == null) return null;
            var r = BooleanOperationsUtils.ExecuteBooleanOperation(s, prism, BooleanOperationsType.Intersect);
            if (!Valid(r)) { outside = true; return null; }
            s = r;
        }
        catch { return null; } // a fiada retangular passaria por cima da água vizinha: melhor a placa recortada
        foreach (var h in part.ClipHoles ?? new())
        {
            if (h == null || h.Count < 3) continue;
            try
            {
                var hp = Prism(h, n, depth + 0.1, o);
                if (hp == null) continue;
                var r = BooleanOperationsUtils.ExecuteBooleanOperation(s, hp, BooleanOperationsType.Difference);
                if (Valid(r)) s = r;
            }
            catch { }
        }
        return s;
    }

    static Vec3 ClipNormal(GenElement part) =>
        part.ClipNormal.IsZero() ? Core.Analysis.RoofAnalyzer.NewellNormal(part.ClipPolygon).Normalize() : part.ClipNormal.Normalize();

    /// <summary>Versão simplificada de uma fiada recortada: placa plana com o contorno recortado, na altura e espessura do perfil.</summary>
    Solid FlatBand(GenElement part, SolidOptions o)
    {
        try
        {
            var n = ClipNormal(part);
            if (n.IsZero()) return null;
            double y0 = 0, y1 = 0.01;
            var pts = part.CustomProfile?.SelectMany(l => l).ToList();
            if (pts != null && pts.Count > 0) { y0 = pts.Min(p => p.Y); y1 = pts.Max(p => p.Y); }
            var axis = (part.End - part.Start).Normalize();
            var up = Gen.UpFor(axis, part.Up.IsZero() ? Vec3.UnitZ : part.Up); // como em Member
            // cota da face inferior do perfil em relação ao plano do contorno
            var baseOff = (part.Start + up * y0 - part.ClipPolygon[0]).Dot(n);
            var poly = part.ClipPolygon.Select(p => p + n * baseOff).ToList();
            return Slab(poly, part.ClipHoles?.Select(h => h.Select(p => p + n * baseOff).ToList()).ToList(), n, Math.Max(y1 - y0, 0.004), o);
        }
        catch { return null; }
    }

    /// <summary>Prisma do polígono ao longo da normal, de −depth a +depth.</summary>
    Solid Prism(List<Vec3> poly, Vec3 n, double depth, SolidOptions o)
    {
        var origin = poly[0];
        var pts = Clean(poly.Select(p => Conv.P(p - n * ((p - origin).Dot(n) + depth))).ToList());
        if (pts.Count < 3) return null;
        return GeometryCreationUtilities.CreateExtrusionGeometry(new List<CurveLoop> { Loop(pts) }, Conv.D(n), Conv.ToFt(depth * 2), o);
    }

    Solid BuildSolid(GenElement e, SolidOptions o, bool withCuts) => e.Kind switch
    {
        ShapeKind.Member => Member(e, o, withCuts),
        ShapeKind.Box => Box(e.Center, e.AxisX, e.AxisY, e.SizeX, e.SizeY, e.SizeZ, o),
        ShapeKind.Cylinder => Cylinder(e.Start, e.End, e.Radius, o),
        ShapeKind.Slab => Slab(e.Polygon, e.PolygonHoles, e.Normal, e.Thickness, o),
        _ => null
    };

    // ------------------------------------------------------------------ barra com perfil
    Solid Member(GenElement e, SolidOptions o, bool withCuts)
    {
        var L = e.Start.DistanceTo(e.End);
        if (L < 0.002) return null;
        var axis = (e.End - e.Start).Normalize();
        var up = Gen.UpFor(axis, e.Up.IsZero() ? Vec3.UnitZ : e.Up);
        var side = Gen.SideFor(axis, up);
        var loops = e.CustomProfile;
        double extent;
        if (loops == null || loops.Count == 0)
        {
            var prof = _cat.Profile(e.Profile);
            loops = prof?.Outline(true) ?? new List<List<Vec2>> { Gen.RectProfile(0.05, 0.05) };
        }
        loops = loops.Where(l => l != null && l.Count >= 3).ToList();
        if (loops.Count == 0) return null;
        extent = loops.SelectMany(l => l).Max(p => Math.Max(Math.Abs(p.X), Math.Abs(p.Y)));
        double extS = 0, extE = 0;
        var cuts = withCuts ? e.Cuts.Where(c => c != null && !c.Normal.IsZero()).ToList() : new List<CutPlane>();
        foreach (var c in cuts)
        {
            var t = (c.Point - e.Start).Dot(axis);
            var cos = Math.Abs(c.Normal.Normalize().Dot(axis));
            var ext = Math.Min(extent * 2 / Math.Max(cos, 0.15) + 0.01, Math.Max(0.5, L));
            if (t < L / 2) extS = Math.Max(extS, ext); else extE = Math.Max(extE, ext);
        }
        var origin = e.Start - axis * extS;
        var len = L + extS + extE;
        var curveLoops = new List<CurveLoop>();
        foreach (var l in loops)
        {
            var pts = Clean(l.Select(p => Conv.P(origin + side * p.X + up * p.Y)).ToList());
            if (pts.Count < 3) continue;
            curveLoops.Add(Loop(pts));
        }
        if (curveLoops.Count == 0) return null;
        var solid = GeometryCreationUtilities.CreateExtrusionGeometry(curveLoops, Conv.D(axis), Conv.ToFt(len), o);
        bool startOk = false, endOk = false;
        foreach (var c in cuts)
        {
            var plane = Plane.CreateByNormalAndOrigin(Conv.D(c.Normal), Conv.P(c.Point));
            Solid cut;
            try { cut = BooleanOperationsUtils.CutWithHalfSpace(solid, plane); }
            catch { continue; }
            if (!Valid(cut)) continue;
            solid = cut;
            if ((c.Point - e.Start).Dot(axis) < L / 2) startOk = true; else endOk = true;
        }
        // extensão cujo corte falhou: apara na extremidade original
        if (extS > 0 && !startOk) solid = TrimEnd(solid, e.Start, axis);
        if (extE > 0 && !endOk) solid = TrimEnd(solid, e.End, -axis);
        return solid;
    }

    static Solid TrimEnd(Solid s, Vec3 at, Vec3 keepDir)
    {
        try
        {
            var c = BooleanOperationsUtils.CutWithHalfSpace(s, Plane.CreateByNormalAndOrigin(Conv.D(keepDir), Conv.P(at)));
            return Valid(c) ? c : s;
        }
        catch { return s; }
    }

    // ------------------------------------------------------------------ caixa
    Solid Box(Vec3 c, Vec3 ax, Vec3 ay, double sx, double sy, double sz, SolidOptions o)
    {
        var x = ax.Normalize(); var y = (ay - x * ay.Dot(x)).Normalize();
        if (x.IsZero() || y.IsZero()) return null;
        var z = x.Cross(y).Normalize();
        sx = Math.Max(sx, 0.002); sy = Math.Max(sy, 0.002); sz = Math.Max(sz, 0.002);
        var b = c - x * (sx / 2) - y * (sy / 2) - z * (sz / 2);
        var pts = new List<XYZ> { Conv.P(b), Conv.P(b + x * sx), Conv.P(b + x * sx + y * sy), Conv.P(b + y * sy) };
        return GeometryCreationUtilities.CreateExtrusionGeometry(new List<CurveLoop> { Loop(pts) }, Conv.D(z), Conv.ToFt(sz), o);
    }

    // ------------------------------------------------------------------ cilindro
    Solid Cylinder(Vec3 a, Vec3 b, double r, SolidOptions o)
    {
        var L = a.DistanceTo(b);
        if (L < 0.002) return null;
        r = Math.Max(r, 0.0015);
        var axis = (b - a).Normalize();
        var plane = Plane.CreateByNormalAndOrigin(Conv.D(axis), Conv.P(a));
        var rf = Conv.ToFt(r);
        var loop = new CurveLoop();
        loop.Append(Arc.Create(plane, rf, 0, Math.PI));
        loop.Append(Arc.Create(plane, rf, Math.PI, 2 * Math.PI));
        return GeometryCreationUtilities.CreateExtrusionGeometry(new List<CurveLoop> { loop }, Conv.D(axis), Conv.ToFt(L), o);
    }

    // ------------------------------------------------------------------ placa (polígono extrudado)
    Solid Slab(List<Vec3> poly, List<List<Vec3>> holes, Vec3 normal, double t, SolidOptions o)
    {
        if (poly == null || poly.Count < 3) return null;
        var n = Core.Analysis.RoofAnalyzer.NewellNormal(poly).Normalize();
        if (n.IsZero()) return null;
        var dir = normal.IsZero() ? n : normal.Normalize();
        if (Math.Abs(n.Dot(dir)) < 0.05) return null;
        var origin = poly[0];
        Vec3 Proj(Vec3 p) => p - n * (p - origin).Dot(n);
        var loops = new List<CurveLoop>();
        var outer = Clean(poly.Select(p => Conv.P(Proj(p))).ToList());
        if (outer.Count < 3) return null;
        loops.Add(Loop(outer));
        foreach (var h in holes ?? new())
        {
            if (h == null || h.Count < 3) continue;
            var hp = Clean(h.Select(p => Conv.P(Proj(p))).ToList());
            if (hp.Count >= 3) loops.Add(Loop(hp));
        }
        try { return GeometryCreationUtilities.CreateExtrusionGeometry(loops, Conv.D(dir), Conv.ToFt(Math.Max(t, 0.002)), o); }
        catch when (loops.Count > 1)
        {
            return GeometryCreationUtilities.CreateExtrusionGeometry(new List<CurveLoop> { loops[0] }, Conv.D(dir), Conv.ToFt(Math.Max(t, 0.002)), o);
        }
    }

    // ------------------------------------------------------------------ versão mínima
    Solid Fallback(GenElement e, SolidOptions o)
    {
        switch (e.Kind)
        {
            case ShapeKind.Member:
            {
                var axis = (e.End - e.Start).Normalize();
                var up = Gen.UpFor(axis, e.Up.IsZero() ? Vec3.UnitZ : e.Up);
                var side = Gen.SideFor(axis, up);
                var custom = e.CustomProfile?.Where(l => l != null).SelectMany(l => l).ToList();
                if (custom != null && custom.Count >= 3)
                {
                    // perfil próprio (calha, cumeeira, telha): caixa envolvente do perfil, no lugar certo
                    double x0 = custom.Min(p => p.X), x1 = custom.Max(p => p.X), y0 = custom.Min(p => p.Y), y1 = custom.Max(p => p.Y);
                    var c = (e.Start + e.End) * 0.5 + side * ((x0 + x1) / 2) + up * ((y0 + y1) / 2);
                    return Box(c, axis, side, e.Start.DistanceTo(e.End), Math.Max(x1 - x0, 0.003), Math.Max(y1 - y0, 0.003), o);
                }
                var prof = _cat.Profile(e.Profile);
                var w = Math.Max(prof?.Width ?? 0.05, 0.005); var h = Math.Max(prof?.Depth ?? 0.05, 0.005);
                return Box((e.Start + e.End) * 0.5, axis, side, e.Start.DistanceTo(e.End), w, h, o);
            }
            case ShapeKind.Slab:
            {
                var (mn, mx) = (new Vec3(e.Polygon.Min(p => p.X), e.Polygon.Min(p => p.Y), e.Polygon.Min(p => p.Z)), new Vec3(e.Polygon.Max(p => p.X), e.Polygon.Max(p => p.Y), e.Polygon.Max(p => p.Z)));
                var c = (mn + mx) * 0.5;
                return Box(c, Vec3.UnitX, Vec3.UnitY, Math.Max(mx.X - mn.X, 0.01), Math.Max(mx.Y - mn.Y, 0.01), Math.Max(mx.Z - mn.Z, Math.Max(e.Thickness, 0.01)), o);
            }
            case ShapeKind.Cylinder:
            {
                var axis = (e.End - e.Start).Normalize();
                return Box((e.Start + e.End) * 0.5, axis, axis.AnyPerpendicular(), e.Start.DistanceTo(e.End), Math.Max(e.Radius * 2, 0.005), Math.Max(e.Radius * 2, 0.005), o);
            }
            default: return null;
        }
    }

    // ------------------------------------------------------------------ utilitários
    List<XYZ> Clean(List<XYZ> pts)
    {
        var res = new List<XYZ>();
        foreach (var p in pts)
            if (res.Count == 0 || res[^1].DistanceTo(p) >= _minEdgeFt) res.Add(p);
        while (res.Count > 2 && res[^1].DistanceTo(res[0]) < _minEdgeFt) res.RemoveAt(res.Count - 1);
        // remove colineares
        bool changed = true;
        while (changed && res.Count > 3)
        {
            changed = false;
            for (int i = 0; i < res.Count; i++)
            {
                var a = res[(i - 1 + res.Count) % res.Count]; var b = res[i]; var c = res[(i + 1) % res.Count];
                var ab = (b - a); var bc = (c - b);
                if (ab.CrossProduct(bc).GetLength() < 1e-9 * Math.Max(1e-9, ab.GetLength() * bc.GetLength()) && ab.DotProduct(bc) > 0)
                { res.RemoveAt(i); changed = true; break; }
            }
        }
        return res;
    }

    static CurveLoop Loop(List<XYZ> pts)
    {
        var loop = new CurveLoop();
        for (int i = 0; i < pts.Count; i++) loop.Append(Line.CreateBound(pts[i], pts[(i + 1) % pts.Count]));
        return loop;
    }
}
