using Roofix.Core.Catalog;
using Roofix.Core.Engine;
using Roofix.Core.Export;
using Roofix.Core.Generation;
using Roofix.Core.Geometry;
using Roofix.Core.Model;
using Roofix.Core.Quantities;
using Roofix.Core.RoofGen;
using Roofix.Core.Settings;
using Roofix.Core.Validation;
using Xunit;
using Xunit.Abstractions;

namespace Roofix.Core.Tests;

/// <summary>Varredura de robustez: todas as ferramentas × modelos × formatos extremos.</summary>
public class StressTests
{
    readonly ITestOutputHelper _out;
    public StressTests(ITestOutputHelper o) => _out = o;
    static readonly Catalog.Catalog Cat = CatalogDefaults.Create();

    static IEnumerable<(string Name, RoofInput Input)> Roofs()
    {
        yield return ("duas águas", RoofSamples.Gable());
        yield return ("duas águas pequena", RoofSamples.Gable(2.5, 2, 0.30));
        yield return ("duas águas galpão", RoofSamples.Gable(60, 30, 0.10, 8));
        yield return ("duas águas íngreme", RoofSamples.Gable(10, 8, 1.0));
        yield return ("duas águas baixa", RoofSamples.Gable(10, 8, 0.05));
        yield return ("quatro águas", RoofSamples.Hip());
        yield return ("quatro águas quadrada", RoofSamples.Hip(8, 8, 0.35));
        yield return ("uma água", RoofSamples.Shed());
        yield return ("laje", RoofSamples.Flat());
        yield return ("laje grande", RoofSamples.Flat(40, 25));
        yield return ("em L", RoofSamples.LShape());
    }

    static void CheckFinite(Vec3 v, string what) =>
        Assert.True(double.IsFinite(v.X) && double.IsFinite(v.Y) && double.IsFinite(v.Z), what + " não finito");

    static int CheckResult(GenResult r)
    {
        Assert.DoesNotContain(r.Issues, i => i.Code == "FALHA_INTERNA");
        int bad = 0;
        foreach (var e in r.Elements)
        {
            Assert.False(string.IsNullOrEmpty(e.Key), "chave vazia");
            switch (e.Kind)
            {
                case ShapeKind.Member:
                    CheckFinite(e.Start, e.Key); CheckFinite(e.End, e.Key);
                    Assert.True(e.Start.DistanceTo(e.End) > 1e-3, $"{e.Key}: comprimento nulo");
                    Assert.False(string.IsNullOrEmpty(e.Profile) && e.CustomProfile == null, $"{e.Key}: sem perfil");
                    break;
                case ShapeKind.Box:
                    CheckFinite(e.Center, e.Key);
                    Assert.True(e.SizeX > 0 && e.SizeY > 0 && e.SizeZ > 0, $"{e.Key}: caixa sem volume");
                    break;
                case ShapeKind.Cylinder:
                    CheckFinite(e.Start, e.Key); CheckFinite(e.End, e.Key);
                    Assert.True(e.Radius > 0, $"{e.Key}: raio nulo");
                    break;
                case ShapeKind.Slab:
                    Assert.True(e.Polygon != null && e.Polygon.Count >= 3, $"{e.Key}: polígono inválido");
                    foreach (var p in e.Polygon) CheckFinite(p, e.Key);
                    Assert.True(e.Thickness > 0, $"{e.Key}: espessura nula");
                    break;
            }
            if (e.Kind == ShapeKind.Member && e.Utilization > 1.0) bad++;
        }
        foreach (var it in r.Items) Assert.True(double.IsFinite(it.Qty) && it.Qty >= 0, $"{it.Item}: quantidade inválida");
        return bad;
    }

    [Fact]
    public void TodasFerramentas_TodosModelos_TodosFormatos()
    {
        var noInput = Tools.All.Where(t => t.Input == InputKind.Nenhuma).Select(t => t.Id).ToList();
        int runs = 0, failedMembers = 0;
        var tmp = Path.Combine(Path.GetTempPath(), "roofix-stress");
        foreach (var (name, input) in Roofs())
        {
            foreach (var preset in Presets.BuiltIn())
            {
                var m = RoofSamples.Analyze(input);
                Assert.NotEmpty(m.Planes);
                var t = preset.Clone();
                var tools = noInput.Where(id =>
                {
                    var info = Tools.Get(id);
                    bool sloped = m.Planes.Any(p => !p.IsFlat), flat = m.Planes.Any(p => p.IsFlat);
                    return (sloped && info.ForSloped) || (flat && info.ForFlat);
                }).ToList();
                var res = RoofixEngine.RunSet(m, t, Cat, tools);
                foreach (var r in res) { failedMembers += CheckResult(r); runs++; }

                // ferramentas por ponto, no centro do telhado
                var c = m.Planes[0].Outer.Aggregate(Vec3.Zero, (a, b) => a + b) * (1.0 / m.Planes[0].Outer.Count);
                var c2 = c + new Vec3(0.8, 0.4, 0);
                foreach (var id in Tools.All.Where(x => x.Input != InputKind.Nenhuma).Select(x => x.Id))
                {
                    var pts = new List<Vec3> { c, c2 };
                    var r = RoofixEngine.Run(id, m, t, Cat, new ToolInput { Points = pts }, res.FirstOrDefault(x => x.Tool == Tools.Estrutura));
                    CheckResult(r); runs++;
                    res.Add(r);
                }

                // persistência
                foreach (var r in res)
                {
                    var back = ResultStore.Deserialize(ResultStore.Serialize(r));
                    Assert.NotNull(back);
                    Assert.Equal(r.Elements.Count, back.Elements.Count);
                    for (int i = 0; i < r.Elements.Count; i++)
                    {
                        var a = r.Elements[i]; var b = back.Elements[i];
                        Assert.Equal(a.Key, b.Key); Assert.Equal(a.Kind, b.Kind); Assert.Equal(a.Profile, b.Profile);
                        Assert.True(a.Start.DistanceTo(b.Start) < 1e-5 && a.End.DistanceTo(b.End) < 1e-5);
                        Assert.Equal(a.MassKg, b.MassKg, 6); Assert.Equal(a.Utilization, b.Utilization, 6);
                        var full = ResultStore.Clone(a);
                        Assert.True(a.GeometryHash() == full.GeometryHash(), $"{r.Tool}/{a.Key}/{a.Kind}: clone difere; cuts {a.Cuts.Count}/{full.Cuts.Count} poly {a.Polygon?.Count}/{full.Polygon?.Count} lines {a.Lines?.Count}/{full.Lines?.Count} prof {a.CustomProfile?.Count}/{full.CustomProfile?.Count}");
                    }
                    Assert.Equal(r.PlaneOpenings.Count, back.PlaneOpenings.Count);
                    Assert.Equal(r.ExtraLoads.Count, back.ExtraLoads.Count);
                }

                // quantitativo, validação e exportação
                var els = res.SelectMany(r => r.Elements).ToList();
                var tk = QuantityEngine.Build(els, res.SelectMany(r => r.Items), Cat, t.General, m.TotalArea);
                Assert.True(double.IsFinite(tk.TotalCost) && tk.TotalCost >= 0, "custo inválido");
                Assert.True(tk.Lines.All(l => double.IsFinite(l.Qty) && double.IsFinite(l.MaterialCost) && double.IsFinite(l.LaborCost)));
                var issues = Validator.Run(m, res, t, Cat, tk, "Inclinacao >= 1 : Atencao : teste");
                Assert.NotNull(issues);
                Validator.Checklist("residencial", m, res);
                if (name == "em L")
                {
                    var dir = Path.Combine(tmp, preset.Name.Replace(' ', '_').Replace('/', '_'));
                    Directory.CreateDirectory(dir);
                    var files = Exporters.ExportAll(tk, els, Cat, "Teste " + preset.Name, dir, true, t.Framing.SteelGrade);
                    Assert.All(files, f => Assert.True(new FileInfo(f).Length > 0, f));
                }
            }
        }
        _out.WriteLine($"{runs} execuções; {failedMembers} barras reprovadas (indicadas como erro ao usuário).");
    }

    [Fact]
    public void GeradorDeTelhado_TodosFormatos_ContornosVariados()
    {
        var outlines = new List<List<Vec2>>
        {
            new() { new(0, 0), new(12, 0), new(12, 8), new(0, 8) },
            new() { new(0, 0), new(8, 0), new(8, 8), new(0, 8) },
            new() { new(0, 0), new(12, 0), new(12, 5), new(6, 5), new(6, 10), new(0, 10) },
            new() { new(0, 0), new(40, 0), new(40, 20), new(0, 20) },
            new() { new(0, 0), new(3, 0), new(3, 2.5), new(0, 2.5) },
        };
        foreach (var o in outlines)
            foreach (RoofShapeType shape in Enum.GetValues(typeof(RoofShapeType)))
                foreach (var dir in new[] { false, true })
                {
                    var poly = dir ? Enumerable.Reverse(o).ToList() : o;
                    var s = new RoofGenSettings { Shape = shape, SlopePct = 30, Overhang = 0.5 };
                    var r = RoofGenerator.Generate(poly, s, 25);
                    Assert.DoesNotContain(r.Issues, i => i.Code == "FALHA_INTERNA");
                    Assert.True(r.Roofs.Count > 0 || r.HasErrors, $"{shape}: nenhum telhado e nenhum erro");
                    foreach (var spec in r.Roofs)
                    {
                        if (spec.IsExtrusion) { Assert.True(spec.ExtrusionLength > 0); continue; }
                        Assert.True(spec.Footprint.Count >= 3);
                        Assert.True(Math.Abs(Poly2.Area(spec.Footprint)) > 0.5, $"{shape}: contorno degenerado");
                        foreach (var kv in spec.EdgeSlopes) Assert.InRange(kv.Key, 0, spec.Footprint.Count - 1);
                    }
                }
    }
}
