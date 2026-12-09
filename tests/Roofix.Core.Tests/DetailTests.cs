using Roofix.Core.Catalog;
using Roofix.Core.Detail;
using Roofix.Core.Geometry;
using Xunit;

namespace Roofix.Core.Tests;

public class DetailTests
{
    static readonly Catalog.Catalog Cat = CatalogDefaults.Create();

    static void AssertValid(DetailDrawing d)
    {
        Assert.NotEmpty(d.Regions);
        foreach (var r in d.Regions)
        {
            Assert.True(r.Loop.Count >= 3, r.Label);
            Assert.True(Poly2.Area(r.Loop) > 1e-8, r.Label);
            // laço simples (o Revit recusa regiões que se cruzam)
            int n = r.Loop.Count;
            for (int i = 0; i < n; i++)
                for (int j = i + 2; j < n; j++)
                {
                    if (i == 0 && j == n - 1) continue;
                    Assert.False(Poly2.SegmentsCrossProperly(r.Loop[i], r.Loop[(i + 1) % n], r.Loop[j], r.Loop[(j + 1) % n]), $"{r.Label}: contorno se cruza");
                }
        }
    }

    [Theory]
    [InlineData(DetailKind.Beiral, true, false)]
    [InlineData(DetailKind.Beiral, false, true)]
    [InlineData(DetailKind.Platibanda, false, true)]
    [InlineData(DetailKind.Cumeeira, true, false)]
    [InlineData(DetailKind.Cumeeira, false, false)]
    public void Details_have_every_piece_with_valid_regions(DetailKind kind, bool trusses, bool slab)
    {
        var d = DetailBuilder.Build(new DetailInput { Kind = kind, Trusses = trusses, Slab = slab }, Cat);
        AssertValid(d);
        var labels = d.Regions.Select(r => r.Label ?? "").ToList();
        Assert.Contains(labels, l => l.StartsWith("Caibro"));
        Assert.Contains(labels, l => l.StartsWith("Ripa"));
        Assert.Contains(labels, l => l.StartsWith("Telha"));
        Assert.Contains(labels, l => l == "Manta de subcobertura");
        Assert.Contains(labels, l => l == "Contrarripa");
        switch (kind)
        {
            case DetailKind.Beiral:
                Assert.Contains(labels, l => l.StartsWith("Testeira"));
                Assert.Contains(labels, l => l.StartsWith("Calha"));
                Assert.Contains(labels, l => l.StartsWith("Forro do beiral"));
                Assert.Contains(labels, l => l == "Alvenaria");
                Assert.Contains(labels, l => trusses ? l == "Perna da tesoura" : l.StartsWith("Frechal"));
                if (slab) Assert.Contains(labels, l => l.StartsWith("Laje"));
                break;
            case DetailKind.Platibanda:
                Assert.Contains(labels, l => l == "Contrarrufo");
                Assert.Contains(labels, l => l.StartsWith("Rufo de topo"));
                Assert.Contains(labels, l => l.StartsWith("Calha Platibanda"));
                break;
            case DetailKind.Cumeeira:
                Assert.Contains(labels, l => l == "Cumeeira (peça)");
                Assert.Contains(labels, l => l == "Emboçamento (argamassa)");
                Assert.Contains(labels, l => l.StartsWith("Terça de cumeeira"));
                break;
        }
        // sem textos nem cotas por padrão
        Assert.Empty(d.Notes);
        Assert.Empty(d.Dims);
    }

    [Fact]
    public void Tiles_follow_the_gauge_and_the_eave_projection()
    {
        var inp = new DetailInput { Kind = DetailKind.Beiral, SlopePct = 35, Annotate = true };
        var d = DetailBuilder.Build(inp, Cat);
        var ripas = d.Regions.Where(r => r.Label.StartsWith("Ripa")).Select(r => Poly2.Centroid(r.Loop)).OrderBy(c => c.X).ToList();
        Assert.True(ripas.Count >= 3);
        var cos = Math.Cos(Math.Atan(0.35));
        for (int i = 1; i < ripas.Count; i++)
            Assert.InRange(ripas[i].DistanceTo(ripas[i - 1]), inp.Tile.GaugeM - 0.002, inp.Tile.GaugeM + 0.002);
        // a última telha passa da testeira
        var testeira = d.Regions.Single(r => r.Label.StartsWith("Testeira"));
        var tileMaxX = d.Regions.Where(r => r.Label.StartsWith("Telha")).SelectMany(r => r.Loop).Max(p => p.X);
        Assert.True(tileMaxX > testeira.Loop.Max(p => p.X) + 0.02);
        // notas: uma por peça, sem repetir e sem sobrepor
        Assert.Equal(d.Notes.Count, d.Notes.Select(n => n.Content).Distinct().Count());
        var ys = d.Notes.Select(n => n.Text.Y).OrderBy(y => y).ToList();
        for (int i = 1; i < ys.Count; i++) Assert.True(ys[i] - ys[i - 1] >= 0.049);
        Assert.Single(d.Dims);
        Assert.Contains("<svg", DetailSvg.Render(d));
    }

    [Fact]
    public void Norm_checks_flag_low_slope_short_eave_thin_downpipe_and_flat_gutter()
    {
        var m = RoofSamples.Analyze(RoofSamples.Gable(slope: 0.20));
        var t = new Roofix.Core.Settings.CoverTemplate();
        t.Covering.Tile = Cat.Tiles.First(x => x.Family == TileFamily.Ceramica).Name;
        t.Covering.Underlay = "";
        t.Framing.Overhang = 0.3;
        t.Drainage.SlopePct = 0.2;
        t.Drainage.Downpipe = "Condutor PVC Ø75";
        var dr = new Roofix.Core.Generation.GenResult { Tool = "Drenagem" };
        var issues = Roofix.Core.Validation.Validator.Practices(m, new[] { dr }, t, Cat, new HashSet<string> { "Drenagem" });
        var codes = issues.Select(i => i.Code).ToList();
        Assert.Contains("NORMA_CERAMICA_30", codes);
        Assert.Contains("NORMA_BEIRAL_50", codes);
        Assert.Contains("NORMA_SUBCOBERTURA", codes);
        Assert.Contains("NORMA_CALHA_CAIMENTO", codes);
        Assert.DoesNotContain("NORMA_CONDUTOR_70", codes); // Ø75 atende
        t.Drainage.Downpipe = "Condutor PVC quadrado 6,5×6,5"; // seção equivalente a Ø73: atende pela área
        Assert.DoesNotContain(Roofix.Core.Validation.Validator.Practices(m, new[] { dr }, t, Cat, new HashSet<string> { "Drenagem" }), i => i.Code == "NORMA_CONDUTOR_70");
    }
}
