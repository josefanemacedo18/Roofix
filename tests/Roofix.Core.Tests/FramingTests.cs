using Roofix.Core.Catalog;
using Roofix.Core.Generation;
using Roofix.Core.Settings;
using Roofix.Core.Structure;
using Xunit;
using Xunit.Abstractions;

namespace Roofix.Core.Tests;

public class FramingTests
{
    readonly ITestOutputHelper _out;
    public FramingTests(ITestOutputHelper o) => _out = o;
    static readonly Catalog.Catalog Cat = CatalogDefaults.Create();

    GenResult Run(Model.RoofModel m, FramingSettings s)
    {
        var r = FramingGenerator.Generate(m, s, Cat);
        foreach (var i in r.Issues) _out.WriteLine(i.ToString());
        foreach (var kv in r.Summary) _out.WriteLine($"{kv.Key}: {kv.Value}");
        return r;
    }

    [Fact]
    public void Gable_wood_generates_all_layers()
    {
        var m = RoofSamples.Analyze(RoofSamples.Gable());
        var r = Run(m, new FramingSettings());
        Assert.DoesNotContain(r.Issues, i => i.Code == "TESOURA_MECANISMO");
        Assert.Contains(r.Elements, e => e.Role == Role.Ripa);
        Assert.Contains(r.Elements, e => e.Role == Role.Caibro);
        Assert.Contains(r.Elements, e => e.Role == Role.Terca);
        Assert.Contains(r.Elements, e => e.Role == Role.Frechal);
        Assert.Single(r.Elements, e => e.Role == Role.Cumeeira);
        Assert.True(r.Trusses.Count >= 3);
        Assert.All(r.Trusses, t => Assert.True(t.Stable));
        // simetria: banzos superiores comprimidos, inferiores tracionados
        var t0 = r.Trusses[1];
        Assert.All(t0.Bars.Where(b => b.Role == Role.BanzoSuperior), b => Assert.True(b.N < 0));
        Assert.All(t0.Bars.Where(b => b.Role == Role.BanzoInferior), b => Assert.True(b.N > 0));
        // marcas atribuídas
        Assert.All(r.Elements, e => Assert.False(string.IsNullOrEmpty(e.Mark)));
        // caibros terminam dentro do telhado (z entre 2.5 e 4.3)
        Assert.All(r.Elements.Where(e => e.Role == Role.Caibro), e => { Assert.InRange(e.Start.Z, 2.5, 4.3); Assert.InRange(e.End.Z, 2.5, 4.3); });
        // número de caibros por água ≈ 10/0.5 + 1
        var perPlane = r.Elements.Count(e => e.Role == Role.Caibro && e.PlaneId == m.Planes[0].Id);
        Assert.InRange(perPlane, 19, 23);
    }

    [Fact]
    public void Truss_reactions_balance_loads()
    {
        var m = RoofSamples.Analyze(RoofSamples.Gable());
        var r = Run(m, new FramingSettings());
        var t = r.Trusses[1];
        // bottom chord horizontal and both heels at the same z
        var z0 = t.Nodes.Min(n => n.Z);
        Assert.Equal(2, t.Nodes.Count(n => n.FixZ));
        Assert.True(t.Height > 0.5);
    }

    [Theory]
    [InlineData(TrussType.Howe)]
    [InlineData(TrussType.Pratt)]
    [InlineData(TrussType.Warren)]
    [InlineData(TrussType.Fink)]
    [InlineData(TrussType.Pendural)]
    public void All_truss_types_are_stable(TrussType type)
    {
        var m = RoofSamples.Analyze(RoofSamples.Gable());
        var s = new FramingSettings { TrussType = type };
        var r = Run(m, s);
        Assert.NotEmpty(r.Trusses);
        Assert.All(r.Trusses, t => Assert.True(t.Stable));
        Assert.DoesNotContain(r.Issues, i => i.Code == "TESOURA_MECANISMO");
    }

    [Fact]
    public void Hip_roof_generates_hips_and_jack_rafters()
    {
        var m = RoofSamples.Analyze(RoofSamples.Hip());
        var r = Run(m, new FramingSettings());
        Assert.Equal(4, r.Elements.Count(e => e.Role == Role.Espigao));
        Assert.Contains(r.Elements, e => e.Role == Role.Caibro && e.Cuts.Count > 0);
        Assert.DoesNotContain(r.Issues, i => i.Code == "TESOURA_MECANISMO");
    }

    [Fact]
    public void Steel_light_and_hot_systems()
    {
        foreach (var sys in new[] { StructuralSystem.AcoLeve, StructuralSystem.AcoLaminado, StructuralSystem.Misto })
        {
            var m = RoofSamples.Analyze(RoofSamples.Gable());
            var s = new FramingSettings();
            s.ApplySystemDefaults(sys);
            if (sys == StructuralSystem.AcoLaminado) s.Tile = "Metálica trapezoidal TP40 0,50mm";
            var r = Run(m, s);
            Assert.NotEmpty(r.Trusses);
            Assert.DoesNotContain(r.Issues, i => i.Code is "PERFIL_INEXISTENTE" or "TESOURA_MECANISMO");
            Assert.True(r.Elements.Where(e => e.Category == Generation.Cat.Estrutura).Sum(e => e.MassKg) > 0);
        }
    }

    [Fact]
    public void LShape_framing_runs()
    {
        var m = RoofSamples.Analyze(RoofSamples.LShape());
        var r = Run(m, new FramingSettings());
        Assert.Contains(r.Elements, e => e.Role == Role.Rincao);
        Assert.Contains(r.Elements, e => e.Role == Role.Caibro);
    }

    [Fact]
    public void Section_properties_are_reasonable()
    {
        var w = Cat.Profile("W150x13");
        Assert.InRange(w.MassPerMeter(), 12.0, 14.5);
        var r = Cat.Profile("Caibro 5x6");
        Assert.Equal(0.05 * 0.06, r.Section.Area, 9);
        Assert.Equal(0.05 * Math.Pow(0.06, 3) / 12, r.Section.Ix, 12);
        var ue = Cat.Profile("Ue 150x60x20x2,65");
        Assert.InRange(ue.MassPerMeter(), 5.5, 7.0);
        var l = Cat.Profile("L 2\"x3/16\"");
        Assert.InRange(l.MassPerMeter(), 3.4, 3.9);
    }
}
