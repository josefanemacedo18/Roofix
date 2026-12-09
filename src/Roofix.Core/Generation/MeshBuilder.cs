using Roofix.Core.Geometry;

namespace Roofix.Core.Generation;

/// <summary>Pedaço de malha com um material (um elemento pode ter vários).</summary>
public sealed class MeshPart
{
    public string Material { get; set; }
    public string Color { get; set; }
    public Mesh Mesh { get; set; }
}

/// <summary>
/// Converte os elementos gerados em malhas facetadas fechadas, já cortadas e recortadas.
/// É a mesma geometria que vai para o Revit (TessellatedShapeBuilder → DirectShape) e para a pré-visualização,
/// sem operações booleanas do Revit: rápido e previsível.
/// </summary>
public sealed class MeshBuilder
{
    readonly Catalog.Catalog _cat;
    public DetailLevel Detail { get; set; } = DetailLevel.Normal;
    public MeshBuilder(Catalog.Catalog cat) { _cat = cat; }

    int CircleSegments => Detail switch { DetailLevel.Leve => 10, DetailLevel.Alto => 28, _ => 18 };

    public List<MeshPart> Build(GenElement e)
    {
        var res = new List<MeshPart>();
        if (e == null) return res;
        if (e.Kind == ShapeKind.Composite)
        {
            foreach (var p in e.Parts ?? new())
            {
                if (p == null || p.Kind == ShapeKind.Composite) continue;
                foreach (var m in BuildOne(p))
                    res.Add(new MeshPart { Material = p.MaterialName ?? e.MaterialName, Color = p.Color ?? e.Color, Mesh = m });
            }
        }
        else
            foreach (var m in BuildOne(e)) res.Add(new MeshPart { Material = e.MaterialName, Color = e.Color, Mesh = m });
        return res;
    }

    /// <summary>Uma parte (já sem composição): sólido com cortes e, se houver, recorte pelo contorno.</summary>
    public List<Mesh> BuildOne(GenElement e)
    {
        Mesh m = null;
        try
        {
            m = e.Kind switch
            {
                ShapeKind.Member => Member(e),
                ShapeKind.Box => Mesh.Box(e.Center, e.AxisX, e.AxisY, Math.Max(e.SizeX, 0.001), Math.Max(e.SizeY, 0.001), Math.Max(e.SizeZ, 0.001)),
                ShapeKind.Cylinder => e.Start.DistanceTo(e.End) < 1e-4 ? null : Mesh.Cylinder(e.Start, e.End, Math.Max(e.Radius, 0.001), CircleSegments),
                ShapeKind.Slab => e.Polygon == null || e.Polygon.Count < 3 ? null
                    : Mesh.Slab(e.Polygon, e.PolygonHoles?.Cast<IReadOnlyList<Vec3>>(), e.Normal, Math.Max(e.Thickness, 0.001)),
                ShapeKind.Loft => Loft(e),
                ShapeKind.Sweep => Sweep(e),
                _ => null
            };
        }
        catch { m = null; }
        var list = new List<Mesh>();
        if (m == null || m.IsEmpty) return list;
        foreach (var c in e.Cuts ?? new())
        {
            if (c == null || c.Normal.IsZero() || e.Kind == ShapeKind.Member) continue; // Member já cortado
            m = m.CutHalfSpace(c.Point, c.Normal);
            if (m.IsEmpty) return list;
        }
        if (e.ClipPolygon != null && e.ClipPolygon.Count >= 3)
        {
            var n = e.ClipNormal.IsZero() ? Analysis.RoofAnalyzer.NewellNormal(e.ClipPolygon).Normalize() : e.ClipNormal.Normalize();
            list.AddRange(m.ClipPrism(e.ClipPolygon, e.ClipHoles?.Cast<IReadOnlyList<Vec3>>(), n));
            return list;
        }
        list.Add(m);
        return list;
    }

    List<List<Vec2>> Loops(GenElement e)
    {
        var loops = e.CustomProfile;
        if (loops == null || loops.Count == 0)
        {
            var prof = _cat?.Profile(e.Profile);
            loops = prof?.Outline(true) ?? new List<List<Vec2>> { Gen.RectProfile(0.05, 0.05) };
            if (prof != null && prof.Shape is Catalog.ProfileShape.Barra or Catalog.ProfileShape.TuboRedondo)
            {
                var r = prof.D / 2;
                loops = new List<List<Vec2>> { Mesh.Circle(r, Detail == DetailLevel.Leve ? 8 : 12) };
                if (prof.Shape == Catalog.ProfileShape.TuboRedondo && prof.T > 0 && prof.T < r)
                    loops.Add(Mesh.Circle(r - prof.T, Detail == DetailLevel.Leve ? 8 : 12));
            }
        }
        return loops.Where(l => l != null && l.Count >= 3).ToList();
    }

    Mesh Member(GenElement e)
    {
        var L = e.Start.DistanceTo(e.End);
        if (L < 0.002) return null;
        var axis = (e.End - e.Start).Normalize();
        var up = Gen.UpFor(axis, e.Up.IsZero() ? Vec3.UnitZ : e.Up);
        var side = Gen.SideFor(axis, up);
        var loops = Loops(e);
        if (loops.Count == 0) return null;
        var extent = loops.SelectMany(l => l).Max(p => Math.Max(Math.Abs(p.X), Math.Abs(p.Y)));
        double extS = 0, extE = 0;
        var cuts = (e.Cuts ?? new()).Where(c => c != null && !c.Normal.IsZero()).ToList();
        foreach (var c in cuts)
        {
            var t = (c.Point - e.Start).Dot(axis);
            var cos = Math.Abs(c.Normal.Normalize().Dot(axis));
            var ext = Math.Min(extent * 2 / Math.Max(cos, 0.15) + 0.01, Math.Max(0.5, L));
            if (t < L / 2) extS = Math.Max(extS, ext); else extE = Math.Max(extE, ext);
        }
        var m = Mesh.Extrude(loops.Cast<IReadOnlyList<Vec2>>().ToList(), e.Start - axis * extS, side, up, axis, L + extS + extE);
        bool startOk = false, endOk = false;
        foreach (var c in cuts)
        {
            var r = m.CutHalfSpace(c.Point, c.Normal);
            if (r.IsEmpty || r.Volume() < 1e-12) continue; // corte que eliminaria a peça: ignora
            m = r;
            if ((c.Point - e.Start).Dot(axis) < L / 2) startOk = true; else endOk = true;
        }
        if (extS > 0 && !startOk) m = m.CutHalfSpace(e.Start, axis);
        if (extE > 0 && !endOk) m = m.CutHalfSpace(e.End, -axis);
        return m;
    }

    Mesh Loft(GenElement e)
    {
        var l0 = e.CustomProfile?.FirstOrDefault();
        var l1 = e.ProfileEnd ?? l0;
        if (l0 == null) return null;
        var axis = (e.End - e.Start).Normalize();
        var up = Gen.UpFor(axis, e.Up.IsZero() ? Vec3.UnitZ : e.Up);
        var side = Gen.SideFor(axis, up);
        return Mesh.Loft(l0, l1, e.Start, e.End, side, up);
    }

    Mesh Sweep(GenElement e)
    {
        if (e.Path == null || e.Path.Count < 2) return null;
        var loops = Loops(e);
        if (loops.Count == 0) return null;
        var axis0 = (e.Path[1] - e.Path[0]).Normalize();
        return Mesh.Sweep(loops.Cast<IReadOnlyList<Vec2>>().ToList(), e.Path, Gen.UpFor(axis0, e.Up.IsZero() ? Vec3.UnitZ : e.Up));
    }
}
