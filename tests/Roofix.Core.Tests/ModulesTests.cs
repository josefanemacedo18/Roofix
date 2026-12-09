using System.IO.Compression;
using Roofix.Core.Catalog;
using Roofix.Core.Engine;
using Roofix.Core.Export;
using Roofix.Core.Generation;
using Roofix.Core.Geometry;
using Roofix.Core.Intelligence;
using Roofix.Core.Model;
using Roofix.Core.Quantities;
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
                case ShapeKind.Composite:
                    Assert.True(e.Parts.Count > 0, $"{e.Key} composto vazio");
                    foreach (var part in e.Parts)
                    {
                        Assert.NotEqual(ShapeKind.Composite, part.Kind);
                        if (part.Kind == ShapeKind.Member)
                        {
                            Assert.True(part.Start.DistanceTo(part.End) > 1e-4, $"{e.Key}/{part.Key} comprimento nulo");
                            Assert.True(part.CustomProfile != null && part.CustomProfile.Count > 0 && part.CustomProfile[0].Count >= 3, $"{e.Key}/{part.Key} sem seção");
                            foreach (var v in part.CustomProfile[0]) Assert.False(double.IsNaN(v.X) || double.IsNaN(v.Y), $"{e.Key}/{part.Key} seção NaN");
                        }
                        foreach (var v in new[] { part.Start, part.End })
                            Assert.False(double.IsNaN(v.X) || double.IsNaN(v.Y) || double.IsNaN(v.Z), $"{e.Key}/{part.Key} NaN");
                    }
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
        ids.Add(Tools.Lanternim);
        var res = RoofixEngine.RunSet(m, t, Cat, ids);
        foreach (var r in res) { Dump(r); AssertGeometryValid(r); }
        Assert.DoesNotContain(res.SelectMany(r => r.Issues), i => i.Code == "FALHA_INTERNA");
        Assert.Contains(res, r => r.Tool == Tools.Estrutura && r.Elements.Count > 50);
        Assert.Contains(res, r => r.Tool == Tools.Cobertura && r.Items.Count > 3);
        // telhas 3D: um elemento composto por água, com as fiadas como partes
        var cov = res.Single(r => r.Tool == Tools.Cobertura);
        Assert.Equal(m.Planes.Count(p => !p.IsFlat), cov.Elements.Count(e => e.Role == "Telhas" && e.Kind == ShapeKind.Composite));
        Assert.All(cov.Elements.Where(e => e.Role == "Telhas"), e => Assert.True(e.Parts.Count > 5));
        // cumeeira em peças
        var rid = res.Single(r => r.Tool == Tools.Cumeeira);
        Assert.NotEmpty(rid.Elements);
        Assert.True(rid.Elements[0].Parts.Count > 5);
        // calha 3D e condutores
        var dr = res.Single(r => r.Tool == Tools.Drenagem);
        Assert.Contains(dr.Elements, e => e.Role == "Calha" && e.Kind == ShapeKind.Composite);
        Assert.Contains(dr.Elements, e => e.Role == "Condutor");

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
        var res = RoofixEngine.RunSet(m, t, Cat, new[] { Tools.Laje, Tools.Platibanda, Tools.TelhadoVerde, Tools.Invertida });
        foreach (var r in res) { Dump(r); AssertGeometryValid(r); }
        Assert.DoesNotContain(res.SelectMany(r => r.Issues), i => i.Code == "FALHA_INTERNA");
        Assert.Contains(res, r => r.Tool == Tools.Platibanda && r.Walls.Count == 4);
        Assert.Contains(res, r => r.Tool == Tools.TelhadoVerde && r.ExtraLoads.Values.All(q => q > 1.0));
    }

    [Fact]
    public void Selected_waters_and_edges_limit_generation()
    {
        var m = RoofSamples.Analyze(RoofSamples.Hip());
        var t = new CoverTemplate();
        var p = m.Planes.First(x => !x.IsFlat);
        var c = Poly2.Centroid(p.Local);
        var pick = p.Frame.ToWorld(c, 0);
        var cov = RoofixEngine.Run(Tools.Cobertura, m, t, Cat, new ToolInput { Points = new() { pick } });
        Dump(cov); AssertGeometryValid(cov);
        Assert.Single(cov.Elements, e => e.Role == "Telhas");
        Assert.Equal($"TELHAS-{p.Id}", cov.Elements.Single(e => e.Role == "Telhas").Key);

        var eave = m.Edges.First(e => e.Type == EdgeType.Beiral);
        var mid = (eave.A + eave.B) * 0.5;
        var dr = RoofixEngine.Run(Tools.Drenagem, m, t, Cat, new ToolInput { Points = new() { mid } });
        Dump(dr); AssertGeometryValid(dr);
        var gut = dr.Elements.Where(e => e.Role == "Calha").ToList();
        Assert.Single(gut);
        Assert.InRange(gut[0].LengthM, eave.Length - 0.01, eave.Length + 0.01);
        var all = RoofixEngine.Run(Tools.Drenagem, m, t, Cat);
        Assert.True(all.Elements.Where(e => e.Role == "Calha").Sum(e => e.LengthM) > gut[0].LengthM * 2);
    }

    [Fact]
    public void Downpipes_go_where_the_user_clicked_with_real_fittings()
    {
        var m = RoofSamples.Analyze(RoofSamples.Gable());
        var t = new CoverTemplate();
        t.Drainage.Bend = DownpipeBend.Joelho60;
        t.Drainage.Foot = DownpipeFoot.JoelhoParaCaixa;
        var eave = m.Edges.First(e => e.Type == EdgeType.Beiral);
        var outward = Roofix.Core.Covering.RoofGeometryHelpers.OutwardOf(m, eave).Horizontal.Normalize();
        var along = (eave.B - eave.A).Horizontal.Normalize();
        // clique na parede, 0,5 m para dentro do beiral e 1 m abaixo, a 2 m da ponta
        var click = eave.A + along * 2.0 - outward * 0.5 - Vec3.UnitZ * 1.0;
        var dr = RoofixEngine.Run(Tools.Drenagem, m, t, Cat, new ToolInput { Points = new() { (eave.A + eave.B) * 0.5 }, Downpipes = new() { click } });
        Dump(dr); AssertGeometryValid(dr);
        var cond = dr.Elements.Where(e => e.Role == "Condutor").ToList();
        Assert.Single(cond);
        var pipe = cond[0].Parts.Single(p => p.Kind == ShapeKind.Sweep);
        // o trecho vertical fica junto à parede clicada (folga + meio diâmetro), na posição clicada ao longo do beiral
        var dp = Cat.Downpipe(t.Drainage.Downpipe);
        var vertical = new List<Vec3>();
        for (int i = 0; i + 1 < pipe.Path.Count; i++)
        {
            var a = pipe.Path[i]; var b = pipe.Path[i + 1];
            if (a.Z - b.Z > 1.0 && (a - b).Horizontal.Length < 1e-6) { vertical.Add(a); vertical.Add(b); }
        }
        Assert.NotEmpty(vertical);
        foreach (var v in vertical)
        {
            var inside = -(v - eave.A).Horizontal.Dot(outward);
            Assert.InRange(inside, 0.5 - dp.Across / 2 - t.Drainage.WallGap - 0.01, 0.5 - dp.Across / 2 - t.Drainage.WallGap + 0.01);
            Assert.InRange((v - eave.A).Horizontal.Dot(along), 1.98, 2.02);
        }
        Assert.Contains(cond[0].Parts, p => p.Role == "Caixa de areia");
        Assert.Contains(cond[0].Parts, p => p.Role == "Braçadeira");
        double Q(string k) => dr.Items.Where(i => i.Item == k).Sum(i => i.Qty);
        Assert.Equal(2, Q("Joelho 60° de condutor"));
        Assert.Equal(1, Q("Joelho 90° de condutor"));
        Assert.Equal(1, Q("Caixa de areia"));
        Assert.True(Q("Braçadeira de condutor") >= 2);
        // braçadeiras a no máximo 1,5 m
        var clamps = cond[0].Parts.Where(p => p.Role == "Braçadeira" && p.Kind == ShapeKind.Member).Select(p => p.Start.Z).OrderBy(z => z).ToList();
        for (int i = 1; i < clamps.Count; i++) Assert.True(clamps[i] - clamps[i - 1] <= 1.5 + 1e-6);
        // ponto longe de qualquer calha: avisa e ignora
        var far = RoofixEngine.Run(Tools.Drenagem, m, t, Cat, new ToolInput { Downpipes = new() { new Vec3(50, 50, 0) } });
        Assert.Contains(far.Issues, i => i.Code == "CONDUTOR_PONTO");
    }

    [Fact]
    public void Rectangular_downpipe_and_platibanda_gutter_with_counterflashing()
    {
        var m = RoofSamples.Analyze(RoofSamples.Gable());
        var t = new CoverTemplate();
        t.Drainage.Downpipe = "Condutor PVC retangular 10×6,5";
        t.Drainage.Gutter = "Platibanda (caixa) galvanizada 30×20";
        var dr = RoofixEngine.Run(Tools.Drenagem, m, t, Cat);
        AssertGeometryValid(dr);
        Assert.Contains(dr.Elements.SelectMany(e => e.Parts ?? new()), p => p.Role == "Contrarufo");
        Assert.True(dr.Items.Where(i => i.Item == "Contrarufo").Sum(i => i.Qty) > 0);
        var mb = new MeshBuilder(Cat);
        foreach (var e in dr.Elements.Where(e => e.Role == "Condutor"))
            Assert.All(mb.Build(e), part => Assert.True(part.Mesh.Volume() > 0));
        // cabeceira da calha de platibanda fecha a boca inteira (retângulo, não triângulo)
        var cap = Sections.GutterCap(Cat.Gutter(t.Drainage.Gutter), DetailLevel.Normal);
        Assert.InRange(Math.Abs(Poly2.Area(cap)), 0.30 * 0.20 * 0.95, 0.30 * 0.20 * 1.05);
        // PVC: suportes a no máximo 60 cm
        t.Drainage.Gutter = "Meia-cana PVC 170 mm";
        var pv = RoofixEngine.Run(Tools.Drenagem, m, t, Cat);
        var sup = pv.Elements.Where(e => e.Role == "Suporte de calha").SelectMany(e => e.Parts).Count();
        var len = pv.Elements.Where(e => e.Role == "Calha").Sum(e => e.LengthM);
        Assert.True(sup >= len / 0.6, $"{sup} suportes em {len:0.0} m");
    }

    [Fact]
    public void Tile_quantity_is_counted_once()
    {
        var m = RoofSamples.Analyze(RoofSamples.Gable());
        var t = new CoverTemplate();
        var cov = RoofixEngine.Run(Tools.Cobertura, m, t, Cat);
        var tile = Cat.Tile(t.Covering.Tile);
        var tk = QuantityEngine.Build(cov.Elements, cov.Items, Cat, t.General, m.TotalArea);
        var line = tk.Lines.Single(l => l.Item == tile.Name);
        var area = m.Planes.Where(p => !p.IsFlat).Sum(p => p.Area);
        Assert.Equal(area * tile.UnitsPerM2 * (1 + t.Covering.WastePct / 100), line.Qty, 3);
    }

    [Fact]
    public void Lost_or_flat_selection_never_spreads_to_whole_roof()
    {
        var m = RoofSamples.Analyze(RoofSamples.Hip());
        var t = new CoverTemplate();
        // pontos de um telhado antigo, fora do atual: nada é gerado e o lote deve ser mantido
        var far = new List<Vec3> { new(50, 50, 3) };
        var cov = RoofixEngine.Run(Tools.Cobertura, m, t, Cat, new ToolInput { Points = far });
        Dump(cov);
        Assert.Empty(cov.Elements);
        Assert.Contains(cov.Issues, i => i.Code == "SELECAO_PERDIDA" && i.Level == IssueLevel.Erro);
        var dr = RoofixEngine.Run(Tools.Drenagem, m, t, Cat, new ToolInput { Points = far });
        Assert.DoesNotContain(dr.Elements, e => e.Role == "Calha");
        Assert.Contains(dr.Issues, i => i.Code == "SELECAO_PERDIDA" && i.Level == IssueLevel.Erro);
        // clique em laje plana: ignorado com aviso, sem telhas
        var flat = RoofSamples.Analyze(RoofSamples.Flat());
        var fp = flat.Planes[0];
        var onFlat = RoofixEngine.Run(Tools.Cobertura, flat, t, Cat, new ToolInput { Points = new() { RoofixEngine.PointOn(fp) } });
        Assert.Empty(onFlat.Elements);
        Assert.Contains(onFlat.Issues, i => i.Code == "COB_AGUA_PLANA");
    }

    [Fact]
    public void Eave_pick_on_lower_fascia_edge_is_accepted()
    {
        var m = RoofSamples.Analyze(RoofSamples.Gable());
        var eave = m.Edges.First(e => e.Type == EdgeType.Beiral);
        var inward = -Roofix.Core.Covering.RoofGeometryHelpers.OutwardOf(m, eave);
        // aresta inferior de um telhado de 30 cm com corte em esquadro: mais baixa e um pouco para dentro
        var low = (eave.A + eave.B) * 0.5 + inward * 0.09 - Vec3.UnitZ * 0.29;
        var issues = new List<Issue>();
        var sel = Roofix.Core.Drainage.DrainageGenerator.SelectedEdges(m, new CoverTemplate().Drainage, new List<Vec3> { low }, issues);
        Assert.Single(sel);
        Assert.Same(eave, sel[0]);
    }

    [Fact]
    public void Section_advisor_never_calls_a_failing_section_ideal()
    {
        var m = RoofSamples.Analyze(RoofSamples.Hip(24, 14));
        var t = new CoverTemplate();
        t.Framing.Sections = SectionMode.Indicar;
        var r = RoofixEngine.Run(Tools.Estrutura, m, t, Cat);
        Dump(r);
        foreach (var kv in r.Summary.Where(k => k.Key.StartsWith("Seção ideal")))
        {
            if (kv.Value.StartsWith("nenhuma")) { Assert.Contains(r.Issues, i => i.Code == "SECAO_INSUFICIENTE"); continue; }
            var pct = double.Parse(System.Text.RegularExpressions.Regex.Match(kv.Value, @"\((\d+)%\)").Groups[1].Value);
            Assert.True(pct <= 100, $"{kv.Key}: {kv.Value}");
        }
    }

    [Fact]
    public void New_selection_takes_waters_and_edges_from_older_lots()
    {
        var m = RoofSamples.Analyze(RoofSamples.Hip());
        var t = new CoverTemplate();
        var sloped = m.Planes.Where(p => !p.IsFlat).ToList();
        var one = new List<Vec3> { RoofixEngine.PointOn(sloped[0]) };
        // lote antigo com todas as águas; o novo pega uma → o antigo fica com as outras
        var (changed, empty, rest) = RoofixEngine.Remaining(Tools.Cobertura, m, t, new List<Vec3>(), one, t);
        Assert.True(changed); Assert.False(empty);
        Assert.Equal(sloped.Count - 1, rest.Count);
        var restPlanes = Roofix.Core.Covering.CoveringGenerator.SelectedPlanes(m, rest).Select(p => p.Id).ToList();
        Assert.DoesNotContain(sloped[0].Id, restPlanes);
        Assert.Equal(sloped.Count - 1, restPlanes.Distinct().Count());
        // novo lote com tudo: o antigo some
        var all = RoofixEngine.Remaining(Tools.Cobertura, m, t, one, new List<Vec3>(), t);
        Assert.True(all.Empty);
        // seleções disjuntas não mexem no antigo
        var other = new List<Vec3> { RoofixEngine.PointOn(sloped[1]) };
        Assert.False(RoofixEngine.Remaining(Tools.Cobertura, m, t, one, other, t).Changed);
        // calhas por borda
        var eaves = m.Edges.Where(e => e.Type == EdgeType.Beiral).ToList();
        var e0 = new List<Vec3> { (eaves[0].A + eaves[0].B) * 0.5 };
        var g = RoofixEngine.Remaining(Tools.Drenagem, m, t, new List<Vec3>(), e0, t);
        Assert.True(g.Changed); Assert.Equal(eaves.Count - 1, g.Points.Count);
    }

    [Fact]
    public void Texture_mode_paints_instead_of_modeling()
    {
        var m = RoofSamples.Analyze(RoofSamples.Gable());
        var t = new CoverTemplate();
        t.Covering.Representation = TileRepresentation.Textura;
        var cov = RoofixEngine.Run(Tools.Cobertura, m, t, Cat);
        Dump(cov);
        Assert.DoesNotContain(cov.Elements, e => e.Role == "Telhas");
        Assert.Equal(m.Planes.Count(p => !p.IsFlat), cov.Textures.Count);
        Assert.All(cov.Textures, x => Assert.True(x.ModuleWidth > 0.05 && x.ModuleLength > 0.05));
        Assert.Contains(cov.Items, i => i.Unit == "un" && i.Qty > 100);
    }

    [Fact]
    public void Every_catalog_tile_and_gutter_has_valid_geometry()
    {
        var m = RoofSamples.Analyze(RoofSamples.Gable());
        foreach (var tile in Cat.Tiles)
        {
            foreach (var d in Enum.GetValues<DetailLevel>())
            {
                var sec = Sections.TileSection(tile, 0, Math.Min(tile.UsefulWidthM * 2, 2), 0, d);
                Assert.True(sec.Count >= 4, $"{tile.Name}: seção com {sec.Count} pontos");
                Assert.True(Math.Abs(Poly2.SignedArea(sec)) > 1e-6, $"{tile.Name}: seção sem área");
            }
            var t = new CoverTemplate();
            t.Covering.Tile = tile.Name; t.Ridge.Profile = RidgeChoice.Automatico;
            var res = RoofixEngine.RunSet(m, t, Cat, new[] { Tools.Cobertura, Tools.Cumeeira });
            foreach (var r in res)
            {
                Assert.DoesNotContain(r.Issues, i => i.Code == "FALHA_INTERNA");
                AssertGeometryValid(r);
            }
        }
        foreach (var g in Cat.Gutters)
        {
            var sec = Sections.GutterSection(g, DetailLevel.Normal);
            Assert.True(Math.Abs(Poly2.SignedArea(sec)) > 1e-6, $"{g.Name}: seção sem área");
            Assert.True(Drainage.Hydraulics.GutterCapacity(g, 0.5) > 50, $"{g.Name}: capacidade nula");
            Assert.True(Sections.Developed(g) > g.WidthM, $"{g.Name}: desenvolvimento");
            var t = new CoverTemplate();
            t.Drainage.Gutter = g.Name;
            var r = RoofixEngine.Run(Tools.Drenagem, m, t, Cat);
            Assert.DoesNotContain(r.Issues, i => i.Code == "FALHA_INTERNA");
            AssertGeometryValid(r);
            Assert.Contains(r.Elements, e => e.Role == "Calha");
        }
    }

    [Fact]
    public void Results_round_trip_with_parts_and_layers()
    {
        var m = RoofSamples.Analyze(RoofSamples.Gable());
        var t = new CoverTemplate();
        var dr = RoofixEngine.Run(Tools.Drenagem, m, t, Cat);
        var back = ResultStore.Deserialize(ResultStore.Serialize(dr));
        Assert.Equal(dr.Elements.Count, back.Elements.Count);
        // a cópia guardada no projeto é leve (sem a geometria das partes), mas mantém chaves, quantitativos e resumo
        Assert.Equal(dr.Elements.Select(e => e.Key), back.Elements.Select(e => e.Key));
        Assert.Equal(dr.Items.Count, back.Items.Count);
        Assert.Equal(dr.Summary["Calhas"], back.Summary["Calhas"]);
        var clone = ResultStore.Clone(dr.Elements.First(e => e.Role == "Calha"));
        Assert.Equal(dr.Elements.First(e => e.Role == "Calha").GeometryHash(), clone.GeometryHash());
        var flat = RoofSamples.Analyze(RoofSamples.Flat());
        var green = RoofixEngine.Run(Tools.TelhadoVerde, flat, t, Cat);
        Assert.Empty(green.Elements);
        Assert.True(green.Layers.Count >= 4);
        Assert.NotEmpty(green.ExtraLoads);
        var laje = RoofixEngine.Run(Tools.Laje, flat, t, Cat);
        Assert.DoesNotContain(laje.Elements, e => e.Category == Roofix.Core.Generation.Cat.Impermeabilizacao);
        Assert.NotEmpty(laje.Layers);
    }

    [Fact]
    public void Section_advisor_indicates_and_applies_ideal_sections()
    {
        var m = RoofSamples.Analyze(RoofSamples.Gable());
        var t = new CoverTemplate();
        t.Framing.Sections = SectionMode.Indicar;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var ind = RoofixEngine.Run(Tools.Estrutura, m, t, Cat);
        _out.WriteLine($"indicar: {sw.ElapsedMilliseconds} ms");
        Dump(ind);
        Assert.Contains(ind.Summary.Keys, k => k.StartsWith("Seção ideal"));
        t.Framing.Sections = SectionMode.Aplicar;
        var app = RoofixEngine.Run(Tools.Estrutura, m, t, Cat);
        Dump(app);
        Assert.DoesNotContain(app.Issues, i => i.Code == "VERIFICACAO");
        Assert.All(app.Elements.Where(e => !double.IsNaN(e.Utilization) && e.Role is "Ripa" or "Caibro" or "Terça"), e => Assert.True(e.Utilization <= 1.0));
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

        var c2 = CommandParser.Parse("telha metálica trapezoidal e calha de platibanda com caimento 0,5%", Cat);
        foreach (var u in c2.Understood) _out.WriteLine(u);
        Assert.Contains("Covering.Tile=Metálica trapezoidal TP40 0,50 mm", c2.Settings);
        Assert.Contains("Drainage.Gutter=Platibanda (caixa) galvanizada 30×20", c2.Settings);
        Assert.Contains("Drainage.SlopePct=0.5", c2.Settings);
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
                ids.Add(Tools.Lanternim);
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
