using Roofix.Core.Model;
using Xunit;

namespace Roofix.Core.Tests;

public class AnalyzerTests
{
    [Fact]
    public void Gable_classifies_edges()
    {
        var m = RoofSamples.Analyze(RoofSamples.Gable());
        Assert.Equal(2, m.Planes.Count);
        Assert.Equal(2, m.EdgesOf(EdgeType.Beiral).Count());
        Assert.Single(m.EdgesOf(EdgeType.Cumeeira));
        Assert.Equal(4, m.EdgesOf(EdgeType.Empena).Count());
        Assert.Equal(30.0, m.Planes[0].SlopePercent, 1);
        Assert.Equal(80.0, m.ProjectedArea, 3);
        Assert.Equal(80.0, m.FootprintArea, 3);
        Assert.Equal(1.0, Math.Abs(m.MainDirection.X), 6);
    }

    [Fact]
    public void Hip_classifies_edges()
    {
        var m = RoofSamples.Analyze(RoofSamples.Hip());
        Assert.Equal(4, m.Planes.Count);
        Assert.Equal(4, m.EdgesOf(EdgeType.Beiral).Count());
        Assert.Single(m.EdgesOf(EdgeType.Cumeeira));
        Assert.Equal(4, m.EdgesOf(EdgeType.Espigao).Count());
        Assert.Empty(m.EdgesOf(EdgeType.Empena));
        Assert.Equal(80.0, m.ProjectedArea, 3);
    }

    [Fact]
    public void LShape_has_valley()
    {
        var m = RoofSamples.Analyze(RoofSamples.LShape());
        Assert.Equal(4, m.Planes.Count);
        Assert.Single(m.EdgesOf(EdgeType.Rincao));
        Assert.Single(m.EdgesOf(EdgeType.Espigao));
        Assert.Equal(2, m.EdgesOf(EdgeType.Cumeeira).Count());
    }

    [Fact]
    public void Shed_has_top_junction()
    {
        var m = RoofSamples.Analyze(RoofSamples.Shed());
        Assert.Single(m.Planes);
        Assert.Single(m.EdgesOf(EdgeType.Beiral));
        Assert.Single(m.EdgesOf(EdgeType.Encontro));
        Assert.Equal(2, m.EdgesOf(EdgeType.Empena).Count());
    }

    [Fact]
    public void Flat_is_flat()
    {
        var m = RoofSamples.Analyze(RoofSamples.Flat());
        Assert.True(m.Planes[0].IsFlat);
        Assert.Equal(4, m.EdgesOf(EdgeType.Borda).Count());
    }

    [Fact]
    public void Coplanar_faces_are_merged()
    {
        var i = RoofSamples.Gable();
        // divide a primeira água em duas faces coplanares
        var f = i.Faces[0][0];
        var mid0 = (f[0] + f[1]) * 0.5; var mid1 = (f[2] + f[3]) * 0.5;
        i.Faces[0] = new() { new() { f[0], mid0, mid1, f[3] } };
        i.Faces.Add(new() { new() { mid0, f[1], f[2], mid1 } });
        var m = RoofSamples.Analyze(i);
        Assert.Equal(2, m.Planes.Count);
        Assert.Contains(m.Issues, x => x.Code == "REPARO_COPLANAR");
        Assert.Single(m.EdgesOf(EdgeType.Cumeeira));
    }

    [Fact]
    public void Surface_height_lookup()
    {
        var m = RoofSamples.Analyze(RoofSamples.Gable());
        Assert.Equal(3.0 + 0.3 * 2, m.SurfaceZ(5, 2), 6);
        Assert.True(double.IsNaN(m.SurfaceZ(-1, -1)));
    }
}

public class ResultStoreTests
{
    [Fact]
    public void Roundtrip_keeps_quantities()
    {
        var m = RoofSamples.Analyze(RoofSamples.Gable());
        var r = Roofix.Core.Structure.FramingGenerator.Generate(m, new Roofix.Core.Settings.FramingSettings(), Roofix.Core.Catalog.CatalogDefaults.Create());
        var json = Roofix.Core.Generation.ResultStore.Serialize(r);
        var b = Roofix.Core.Generation.ResultStore.Deserialize(json);
        Assert.NotNull(b);
        Assert.Equal(r.Elements.Count, b.Elements.Count);
        Assert.Equal(r.Items.Count, b.Items.Count);
        Assert.Equal(r.Elements[0].Start.X, b.Elements[0].Start.X, 9);
        Assert.Equal(r.Elements.Sum(e => e.MassKg), b.Elements.Sum(e => e.MassKg), 6);
        Assert.Equal(r.Summary.Count, b.Summary.Count);
        Assert.Contains(b.Elements, e => double.IsNaN(e.Utilization) || e.Utilization >= 0);
    }
}
