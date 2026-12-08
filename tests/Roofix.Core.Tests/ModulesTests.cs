using System.IO.Compression;
using Roofix.Core.Catalog;
using Roofix.Core.Engine;
using Roofix.Core.Equipment;
using Roofix.Core.Export;
using Roofix.Core.Generation;
using Roofix.Core.Geometry;
using Roofix.Core.Intelligence;
using Roofix.Core.Model;
using Roofix.Core.Quantities;
using Roofix.Core.RoofGen;
using Roofix.Core.Settings;
using Roofix.Core.Validation;
using Xunit;
using Xunit.Abstractions;

namespace Roofix.Core.Tests;

public class ModulesTests
{
    readonly ITestOutputHelper _out;
    public ModulesTests(ITestOutputHelper o) => _out = o;
    static readonly Catalog.Catalog Cat = CatalogDefaults.Create();

    void Dump(GenResult r)
    {
        _out.WriteLine($"== {r.Tool}: {r.Elements.Count} elementos, {r.Items.Count} itens");
        foreach (var i in r.Issues) _out.WriteLine("  " + i);
        foreach (var kv in r.Summary) _out.WriteLine($"  {kv.Key}: {kv.Value}");
    }

    static void AssertGeometryValid(GenResult r)
    {
        foreach (var e in r.Elements)
        {
            Assert.False(string.IsNullOrEmpty(e.Key));
            switch (e.Kind)
            {
                case ShapeKind.Member:
                    Assert.True(e.Start.DistanceTo(e.End) > 1e-3, $"{e.Key} comprimento nulo");
                    Assert.False(e.Up.IsZero(), $"{e.Key} sem Up");
                    break;
                case ShapeKind.Cylinder:
                    Assert.True(e.Start.DistanceTo(e.End) > 1e-3 && e.Radius > 0, $"{e.Key} cilindro inválido");
                    break;
                case ShapeKind.Box:
                    Assert.True(e.SizeX > 0 && e.SizeY > 0 && e.SizeZ > 0, $"{e.Key} caixa inválida");
                    Assert.True(Math.Abs(e.AxisX.Dot(e.AxisY)) < 1e-6, $"{e.Key} eixos não ortogonais");
                    break;
                case ShapeKind.Slab:
                    Assert.True(e.Polygon.Count >= 3 && e.Thickness > 0, $"{e.Key} laje inválida");
                    break;
            }
            foreach (var v in new[] { e.Start, e.End, e.Center })
                Assert.False(double.IsNaN(v.X) || double.IsNaN(v.Y) || double.IsNaN(v.Z), $"{e.Key} NaN");
        }
    }

    [Fact]
    public void Engine_generates_complete_gable()
    {
        var m = RoofSamples.Analyze(RoofSamples.Gable());
        var t = new CoverTemplate();
        var ids = RoofixEngine.DefaultSet(m);
        ids.Add(Tools.Spda); ids.Add(Tools.Fotovoltaico); ids.Add(Tools.Lanternim);
        var res = RoofixEngine.RunSet(m, t, Cat, ids);
        foreach (var r in res) { Dump(r); AssertGeometryValid(r); }
        Assert.DoesNotContain(res.SelectMany(r => r.Issues), i => i.Code == "FALHA_INTERNA");
        Assert.Contains(res, r => r.Tool == Tools.Estrutura && r.Elements.Count > 50);
        Assert.Contains(res, r => r.Tool == Tools.Cobertura && r.Items.Count > 3);
        Assert.Contains(res, r => r.Tool == Tools.Drenagem && r.Elements.Any(e => e.Role == "Condutor"));
        // carga do fotovoltaico entrou na estrutura (gerada depois)
        Assert.True(t.Framing.ExtraLoadByPlane.Count > 0);

        var tk = QuantityEngine.Build(res.SelectMany(r => r.Elements), res.SelectMany(r => r.Items), Cat, t.General, m.TotalArea);
        foreach (var kv in tk.Summary) _out.WriteLine($"{kv.Key}: {kv.Value}");
        _out.WriteLine("Sem preço: " + string.Join(" / ", tk.MissingPrices.Distinct()));
        Assert.True(tk.TotalCost > 0);
        Assert.True(tk.Days > 0);
        Assert.NotEmpty(tk.Cuts);
        Assert.NotEmpty(tk.Pieces);

        var val = Validator.Run(m, res, t, Cat, tk, "Inclinacao >= 35 : Erro : Mínimo do escritório 35%");
        foreach (var i in val) _out.WriteLine("VAL " + i);
        Assert.Contains(val, i => i.Code == "REGRA_ESCRITORIO");
        var ck = Validator.Checklist("Residencial", m, res);
        Assert.Contains(ck, c => c.Automatic && c.Done);
    }

    [Fact]
    public void Engine_flat_roof_tools()
    {
        var m = RoofSamples.Analyze(RoofSamples.Flat());
        var t = new CoverTemplate();
        var res = RoofixEngine.RunSet(m, t, Cat, new[] { Tools.Laje, Tools.Platibanda, Tools.GuardaCorpo, Tools.TelhadoVerde, Tools.Invertida, Tools.Fotovoltaico, Tools.Spda });
        foreach (var r in res) { Dump(r); AssertGeometryValid(r); }
        Assert.DoesNotContain(res.SelectMany(r => r.Issues), i => i.Code == "FALHA_INTERNA");
        Assert.Contains(res, r => r.Tool == Tools.Platibanda && r.Walls.Count == 4);
        Assert.Contains(res, r => r.Tool == Tools.Fotovoltaico && r.Elements.Count > 5);
        Assert.Contains(res, r => r.Tool == Tools.TelhadoVerde && r.ExtraLoads.Values.All(q => q > 1.0));
    }

    [Fact]
    public void Point_tools_work_on_hip_roof()
    {
        var m = RoofSamples.Analyze(RoofSamples.Hip());
        var t = new CoverTemplate();
        var pts = new List<Vec3> { new(5, 2, 0) };
        foreach (var id in new[] { Tools.Claraboia, Tools.Passagens, Tools.Ancoragens, Tools.Escada, Tools.Alcapao, Tools.ArCondicionado, Tools.Mastro, Tools.CaixaDagua })
        {
            var r = RoofixEngine.Run(id, m, t, Cat, new ToolInput { Points = pts, BaseZ = 2.6 });
            Dump(r); AssertGeometryValid(r);
            Assert.DoesNotContain(r.Issues, i => i.Code == "FALHA_INTERNA");
            Assert.NotEmpty(r.Elements);
        }
        var walk = RoofixEngine.Run(Tools.Passarela, m, t, Cat, new ToolInput { Points = new() { new(2, 1.5, 0), new(8, 1.5, 0) } });
        Assert.NotEmpty(walk.Elements);
        var missing = RoofixEngine.Run(Tools.Claraboia, m, t, Cat, new ToolInput());
        Assert.Contains(missing.Issues, i => i.Code == "SEM_PONTOS");
    }

    [Fact]
    public void Skylight_creates_opening_and_framing_avoids_it()
    {
        var m = RoofSamples.Analyze(RoofSamples.Gable());
        var t = new CoverTemplate();
        var sky = RoofixEngine.Run(Tools.Claraboia, m, t, Cat, new ToolInput { Points = { new Vec3(5, 2, 0) } });
        Assert.Single(sky.PlaneOpenings);
        Assert.Single(sky.Openings);
        var res = RoofixEngine.RunSet(m, t, Cat, new[] { Tools.Estrutura }, new[] { sky });
        Assert.Contains(m.Openings, o => o.Kind == "Claraboia");
        Assert.DoesNotContain(res[0].Issues, i => i.Code == "FALHA_INTERNA");
    }

    [Fact]
    public void Pv_respects_orientation()
    {
        // águas para -Y (sul do projeto) e +Y (norte). Norte verdadeiro = +Y; hemisfério sul → só a água norte.
        var m = RoofSamples.Analyze(RoofSamples.Gable(L: 12, W: 10));
        m.LatitudeDeg = -23; m.TrueNorthAngle = 0;
        var r = EquipmentGenerator.Photovoltaic(m, new PvSettings { MaxAzimuthDeviation = 60 }, Cat);
        Dump(r);
        var planes = r.Elements.Select(e => e.PlaneId).Distinct().ToList();
        Assert.Single(planes);
        Assert.True(m.Plane(planes[0]).Downhill.Y > 0);
        // girando o norte 180°, troca a água
        m.TrueNorthAngle = Math.PI;
        var r2 = EquipmentGenerator.Photovoltaic(m, new PvSettings { MaxAzimuthDeviation = 60 }, Cat);
        Assert.True(m.Plane(r2.Elements[0].PlaneId).Downhill.Y < 0);
        // módulos não se sobrepõem
        var c = r.Elements.Select(e => e.Center).ToList();
        for (int i = 0; i < c.Count; i++)
            for (int j = i + 1; j < c.Count; j++)
                Assert.True(c[i].DistanceTo(c[j]) > 0.9);
    }

    [Fact]
    public void Spda_down_conductors_follow_level()
    {
        var m = RoofSamples.Analyze(RoofSamples.Gable(L: 30, W: 20));
        var r1 = EquipmentGenerator.Spda(m, new SpdaSettings { Level = SpdaLevel.I });
        var r4 = EquipmentGenerator.Spda(m, new SpdaSettings { Level = SpdaLevel.IV });
        int d1 = r1.Elements.Count(e => e.Role == "Descida SPDA"), d4 = r4.Elements.Count(e => e.Role == "Descida SPDA");
        _out.WriteLine($"descidas I={d1} IV={d4}");
        Assert.True(d1 > d4);
        Assert.True(d4 >= 5); // perímetro 100 m / 20
    }

    [Theory]
    [InlineData(RoofShapeType.UmaAgua, 1)]
    [InlineData(RoofShapeType.DuasAguas, 1)]
    [InlineData(RoofShapeType.QuatroAguas, 1)]
    [InlineData(RoofShapeType.Mansarda, 2)]
    [InlineData(RoofShapeType.Shed, 3)]
    [InlineData(RoofShapeType.Curvo, 1)]
    public void RoofGen_shapes(RoofShapeType shape, int roofs)
    {
        var outline = new List<Vec2> { new(0, 0), new(12, 0), new(12, 8), new(0, 8) };
        var r = RoofGenerator.Generate(outline, new RoofGenSettings { Shape = shape });
        Dump(r);
        Assert.Equal(roofs, r.Roofs.Count);
        var fp = r.Roofs[0].Footprint;
        Assert.True(r.Roofs.Sum(x => Poly2.Area(x.Footprint)) > 96, "beiral aplicado");
        if (shape == RoofShapeType.DuasAguas)
        {
            Assert.Equal(2, r.Roofs[0].EdgeSlopes.Count);
            foreach (var k in r.Roofs[0].EdgeSlopes.Keys)
            {
                var d = fp[(k + 1) % fp.Count] - fp[k];
                Assert.True(Math.Abs(d.X) > Math.Abs(d.Y), "inclinação nas bordas longas");
            }
        }
        if (shape == RoofShapeType.UmaAgua) Assert.Single(r.Roofs[0].EdgeSlopes);
    }

    [Fact]
    public void ChainLoop_from_wall_axes()
    {
        var segs = new List<(Vec2, Vec2)> { (new(0, 0), new(10, 0)), (new(0, 8), new(0, 0.02)), (new(10, 8), new(0, 8)), (new(10, 0.03), new(10, 8)) };
        var loop = RoofGenerator.ChainLoop(segs);
        Assert.Equal(4, loop.Count);
        Assert.Equal(80, Poly2.Area(loop), 1);
    }

    [Fact]
    public void Cut_optimizer_respects_stock_and_splices()
    {
        var p = QuantityEngine.Optimize("X", MaterialKind.Madeira, new() { 2.9, 2.9, 1.0, 1.0, 7.0 }, new() { 3, 4, 6 }, 0.005);
        Assert.Equal(1, p.Splices);
        foreach (var b in p.Bars) Assert.True(b.Used(0.005) <= b.StockLength + 1e-9);
        Assert.Equal(p.NetLength, p.Bars.Sum(b => b.Pieces.Sum()), 6);
    }

    [Fact]
    public void Exporters_write_valid_files()
    {
        var m = RoofSamples.Analyze(RoofSamples.Gable());
        var t = new CoverTemplate();
        t.Framing.ApplySystemDefaults(StructuralSystem.AcoLaminado);
        var res = RoofixEngine.RunSet(m, t, Cat, new[] { Tools.Estrutura, Tools.Cobertura, Tools.Drenagem });
        var els = res.SelectMany(r => r.Elements).ToList();
        var tk = QuantityEngine.Build(els, res.SelectMany(r => r.Items), Cat, t.General, m.TotalArea);
        var dir = Path.Combine(Path.GetTempPath(), "roofix-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var files = Exporters.ExportAll(tk, els, Cat, "Teste ação/ç", dir, true, "ASTM A36");
            var xlsx = Directory.GetFiles(dir, "*.xlsx").Single();
            using (var z = ZipFile.OpenRead(xlsx)) Assert.Contains(z.Entries, e => e.FullName == "xl/worksheets/sheet2.xml");
            var pdf = File.ReadAllBytes(Directory.GetFiles(dir, "*.pdf").Single());
            Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
            Assert.Contains("%%EOF", System.Text.Encoding.ASCII.GetString(pdf, pdf.Length - 7, 7));
            Assert.NotEmpty(Directory.GetFiles(Path.Combine(dir, "DSTV"), "*.nc1"));
            Assert.True(Directory.GetFiles(dir, "*.csv").Length >= 4);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void CommandParser_understands_portuguese()
    {
        var c = CommandParser.Parse("Gerar estrutura de aço leve com tesouras a cada 1,2 m, telha shingle, beiral de 80 cm e calhas só na frente", Cat);
        foreach (var u in c.Understood) _out.WriteLine(u);
        Assert.Contains("Framing.System=AcoLeve", c.Settings);
        Assert.Contains("Framing.TrussSpacing=1.2", c.Settings);
        Assert.Contains("Covering.Tile=Shingle", c.Settings);
        Assert.Contains("Framing.Overhang=0.8", c.Settings);
        Assert.Contains("Drainage.Sides=Frente", c.Settings);
        Assert.Contains(Tools.Estrutura, c.Tools);
        Assert.Contains(Tools.Drenagem, c.Tools);

        var t = new CoverTemplate();
        Assert.Empty(TemplateEditor.ApplyAction(t, c.ToAction()));
        Assert.Equal(StructuralSystem.AcoLeve, t.Framing.System);
        Assert.Equal(1.2, t.Framing.TrussSpacing);
        Assert.Equal(0.8, t.Covering.Overhang);
        Assert.Equal(SideFilter.Frente, t.Drainage.Sides);

        var c2 = CommandParser.Parse("telha metálica trapezoidal inclinação 10% e SPDA nível II", Cat);
        Assert.Contains("Covering.Tile=Metálica trapezoidal TP40 0,50mm", c2.Settings);
        Assert.Contains("RoofGen.SlopePct=10", c2.Settings);
        Assert.Contains("Spda.Level=II", c2.Settings);
        Assert.DoesNotContain(c2.Settings, s => s.StartsWith("Framing.System"));
    }

    [Fact]
    public void TemplateEditor_validates_ranges()
    {
        var t = new CoverTemplate();
        Assert.NotEmpty(TemplateEditor.ApplyAction(t, "set:Framing.TrussSpacing=50"));
        Assert.NotEmpty(TemplateEditor.ApplyAction(t, "set:Framing.Inexistente=1"));
        Assert.Empty(TemplateEditor.ApplyAction(t, "set:Framing.TrussSpacing=2,5;Drainage.Sides=Frente|Fundos"));
        Assert.Equal(2.5, t.Framing.TrussSpacing);
        Assert.Equal(SideFilter.Frente | SideFilter.Fundos, t.Drainage.Sides);
        var json = t.ToJson();
        var back = CoverTemplate.FromJson(json);
        Assert.Equal(2.5, back.Framing.TrussSpacing);
        Assert.True(double.IsNaN(back.Drainage.DownpipeBottom));
    }

    [Fact]
    public void Optimizer_returns_options()
    {
        var m = RoofSamples.Analyze(RoofSamples.Gable());
        var opts = Optimizer.SuggestFraming(m, new CoverTemplate(), Cat);
        foreach (var o in opts) _out.WriteLine($"{o.Title}: {QuantityEngine.Money(o.Cost)} {o.MassKg:0} kg util {o.MaxUtil:0.00} {(o.Valid ? "OK" : "X")}");
        Assert.True(opts.Count > 5);
        Assert.Contains(opts, o => o.Valid);
    }

    [Fact]
    public void Presets_are_consistent()
    {
        foreach (var p in Presets.BuiltIn())
        {
            Assert.NotNull(Cat.Tile(p.Covering.Tile));
            Assert.Equal(p.Covering.Tile, Cat.Tile(p.Covering.Tile).Name);
            foreach (var prof in new[] { p.Framing.TopChordProfile, p.Framing.BottomChordProfile, p.Framing.WebProfile, p.Framing.PurlinProfile, p.Framing.RafterProfile, p.Framing.BattenProfile, p.Framing.BracingProfile, p.Framing.WallPlateProfile, p.Framing.RidgeProfile, p.Framing.HipValleyProfile, p.Framing.SagRodProfile })
                Assert.True(Cat.Profile(prof) != null, $"{p.Name}: perfil {prof} inexistente");
            Assert.NotNull(Cat.Gutter(p.Drainage.Gutter));
            Assert.Equal(p.Drainage.Gutter, Cat.Gutter(p.Drainage.Gutter).Name);
            if (!string.IsNullOrEmpty(p.Covering.Ceiling)) Assert.NotNull(Cat.Layer(p.Covering.Ceiling));
            if (!string.IsNullOrEmpty(p.Covering.Underlay)) Assert.NotNull(Cat.Layer(p.Covering.Underlay));
            Assert.NotNull(Cat.Layer(p.FlatRoof.Waterproofing));
        }
    }

    [Fact]
    public void All_presets_generate_without_internal_failures_on_all_samples()
    {
        var samples = new[] { RoofSamples.Gable(), RoofSamples.Hip(), RoofSamples.Shed(), RoofSamples.Flat(), RoofSamples.LShape() };
        foreach (var p in Presets.BuiltIn())
            foreach (var s in samples)
            {
                var m = RoofSamples.Analyze(s);
                var ids = RoofixEngine.DefaultSet(m);
                ids.AddRange(new[] { Tools.Spda, Tools.LinhaDeVida, Tools.GuardaCorpo, Tools.Fotovoltaico, Tools.Lanternim });
                var res = RoofixEngine.RunSet(m, p.Clone(), Cat, ids);
                foreach (var r in res)
                {
                    var fail = r.Issues.FirstOrDefault(i => i.Code == "FALHA_INTERNA");
                    Assert.True(fail == null, $"{p.Name} / {s.Name} / {r.Tool}: {fail?.Message}");
                    AssertGeometryValid(r);
                }
            }
    }
}
