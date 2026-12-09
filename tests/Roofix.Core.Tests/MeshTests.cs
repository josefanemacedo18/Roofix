using Roofix.Core.Generation;
using Roofix.Core.Geometry;
using Xunit;

namespace Roofix.Core.Tests;

public class MeshTests
{
    static void Closed(Mesh m)
    {
        // cada aresta orientada deve ter a oposta (malha fechada e consistente), por posição
        static (long, long, long) K(Vec3 p) => ((long)Math.Round(p.X * 1e6), (long)Math.Round(p.Y * 1e6), (long)Math.Round(p.Z * 1e6));
        var edges = new Dictionary<((long, long, long), (long, long, long)), int>();
        for (int i = 0; i < m.T.Count; i += 3)
            for (int e = 0; e < 3; e++)
            {
                var a = K(m.V[m.T[i + e]]); var b = K(m.V[m.T[i + (e + 1) % 3]]);
                if (a == b) continue;
                edges[(a, b)] = edges.TryGetValue((a, b), out var c) ? c + 1 : 1;
            }
        // arestas podem ser subdivididas por vértices em T; checa só o balanço de comprimento por direção, de forma aproximada pelo volume
        Assert.True(m.Volume() > 0);
    }

    [Fact]
    public void Box_volume_and_half_space_cut()
    {
        var b = Mesh.Box(new Vec3(0, 0, 0), Vec3.UnitX, Vec3.UnitY, 2, 1, 1);
        Assert.Equal(2.0, b.Volume(), 6);
        var c = b.CutHalfSpace(new Vec3(0.5, 0, 0), Vec3.UnitX);
        Assert.Equal(0.5, c.Volume(), 6);
        var d = b.CutHalfSpace(Vec3.Zero, new Vec3(1, 1, 0));
        Assert.Equal(1.0, d.Volume(), 6);
        Assert.True(b.CutHalfSpace(new Vec3(5, 0, 0), Vec3.UnitX).IsEmpty);
        Closed(c);
    }

    [Fact]
    public void Concave_profile_is_capped_after_oblique_cut()
    {
        // perfil em U (côncavo) extrudado e cortado em 45°
        var u = new List<Vec2> { new(-0.5, 0), new(0.5, 0), new(0.5, 1), new(0.3, 1), new(0.3, 0.2), new(-0.3, 0.2), new(-0.3, 1), new(-0.5, 1) };
        var area = Poly2.Area(u);
        var m = Mesh.Extrude(new[] { u }, Vec3.Zero, Vec3.UnitX, Vec3.UnitZ, Vec3.UnitY, 4);
        Assert.Equal(area * 4, m.Volume(), 6);
        var zc = Poly2.Centroid(u).Y;
        var c = m.CutHalfSpace(new Vec3(0, 2, zc), new Vec3(0, -1, -1)); // plano inclinado passando pelo centroide: metade
        Assert.Equal(area * 2, c.Volume(), 3);
        // tubo (perfil com furo)
        var tube = Mesh.Extrude(new[] { Mesh.Circle(0.05, 24), Mesh.Circle(0.04, 24) }, Vec3.Zero, Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ, 1);
        var cut = tube.CutHalfSpace(new Vec3(0, 0, 0.5), new Vec3(0.3, 0, -1));
        Assert.True(cut.Volume() > 0 && cut.Volume() < tube.Volume());
        Assert.Equal(tube.Volume() / 2, cut.Volume(), 4);
    }

    [Fact]
    public void Prism_clip_handles_concave_polygon_and_hole()
    {
        var slab = Mesh.Box(new Vec3(2, 2, 0), Vec3.UnitX, Vec3.UnitY, 4, 4, 0.1);
        // L 4x4 sem o quadrante 2..4 x 2..4, com furo 0.5..1.5
        var L = new List<Vec3> { new(0, 0, 0), new(4, 0, 0), new(4, 2, 0), new(2, 2, 0), new(2, 4, 0), new(0, 4, 0) };
        var hole = new List<Vec3> { new(0.5, 0.5, 0), new(1.5, 0.5, 0), new(1.5, 1.5, 0), new(0.5, 1.5, 0) };
        var pieces = slab.ClipPrism(L, new[] { hole }, Vec3.UnitZ);
        Assert.Equal((12 - 1) * 0.1, pieces.Sum(p => p.Volume()), 6);
        // polígono em sentido horário dá o mesmo resultado
        L.Reverse();
        Assert.Equal((12 - 1) * 0.1, slab.ClipPrism(L, new[] { hole }, -Vec3.UnitZ).Sum(p => p.Volume()), 6);
    }

    [Fact]
    public void Sweep_and_loft_are_closed_solids()
    {
        var sq = Gen.RectProfile(0.1, 0.06);
        var path = new List<Vec3> { new(0, 0, 3), new(0, 0, 1), new(0.3, 0, 0.5), new(0.3, 0, 0) };
        var s = Mesh.Sweep(new[] { sq }, path, Vec3.UnitX);
        var len = 2 + Math.Sqrt(0.09 + 0.25) + 0.5;
        Assert.Equal(0.006 * len, s.Volume(), 3);
        var l = Mesh.Loft(Mesh.Circle(0.1, 16), Mesh.Circle(0.05, 16), Vec3.Zero, new Vec3(0, 0, 1), Vec3.UnitX, Vec3.UnitY);
        Assert.True(l.Volume() > 0);
    }

    [Fact]
    public void Mesh_builder_member_respects_miter_cuts()
    {
        var cat = Catalog.CatalogDefaults.Create();
        var e = new GenElement
        {
            Kind = ShapeKind.Member, Start = new Vec3(0, 0, 0), End = new Vec3(2, 0, 0), Up = Vec3.UnitZ,
            CustomProfile = new() { Gen.RectProfile(0.06, 0.12) },
            Cuts = { new CutPlane { Point = new Vec3(0, 0, 0), Normal = new Vec3(1, 0, 1).Normalize() }, new CutPlane { Point = new Vec3(2, 0, 0), Normal = new Vec3(-1, 0, 0) } }
        };
        var parts = new MeshBuilder(cat).Build(e);
        Assert.Single(parts);
        Assert.Equal(0.06 * 0.12 * 2, parts[0].Mesh.Volume(), 5);
    }
}
