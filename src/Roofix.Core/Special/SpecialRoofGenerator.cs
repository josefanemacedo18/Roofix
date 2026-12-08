using Roofix.Core.Generation;
using Roofix.Core.Geometry;
using Roofix.Core.Model;
using Roofix.Core.Settings;

namespace Roofix.Core.Special;

/// <summary>Coberturas especiais: telhado verde e cobertura invertida (camadas sobre a laje/telhado).</summary>
public static class SpecialRoofGenerator
{
    const double G = 9.81;

    sealed record LayerDef(string Name, double Thickness, double DensityKgM3, string Category, string Material, double AreaFactor = 1.0, string Unit = "m²");

    static void StackLayers(GenResult r, RoofModel m, IEnumerable<RoofPlane> planes, List<LayerDef> layers, bool model, string prefix)
    {
        foreach (var p in planes)
        {
            double off = 0, kg = 0;
            foreach (var L in layers)
            {
                if (model && L.Thickness >= 0.001)
                {
                    var poly = p.Outer.Select(v => v + p.Normal * off).ToList();
                    var holes = p.Holes.Count > 0 ? p.Holes.Select(h => h.Select(v => v + p.Normal * off).ToList()).ToList() : null;
                    var el = Gen.Slab($"{prefix}-{p.Id}-{L.Name}", L.Category, L.Name, L.Name, poly, p.Normal, L.Thickness, L.Material, holes);
                    el.PlaneId = p.Id; el.Stage = 6; el.AreaM2 = p.Area; el.VolumeM3 = p.Area * L.Thickness;
                    el.MassKg = el.VolumeM3 * L.DensityKgM3;
                    r.Add(el);
                }
                off += L.Thickness;
                kg += p.Area * L.Thickness * L.DensityKgM3;
            }
            var q = kg * G / 1000 / Math.Max(p.Area, 1e-6);
            r.ExtraLoads[p.Id] = q;
        }
        var area = planes.Sum(p => p.Area);
        foreach (var L in layers)
        {
            if (L.Unit == "m³") r.Item("Cobertura especial", L.Name, "m³", area * L.Thickness * L.AreaFactor, L.Name, "Impermeabilização");
            else r.Item("Cobertura especial", L.Name, "m²", area * L.AreaFactor, L.Name, "Impermeabilização");
        }
    }

    public static GenResult GreenRoof(RoofModel m, GreenRoofSettings s, Catalog.Catalog cat)
    {
        var r = new GenResult { Tool = "Telhado verde", RoofKey = m.RoofKey };
        var planes = m.Planes.Where(p => p.SlopePercent <= 100).ToList();
        if (planes.Count == 0) { r.Issues.Add(Issue.Error("VERDE_INCLINACAO", "Nenhuma água com inclinação até 100% para telhado verde.")); return r; }
        foreach (var p in m.Planes.Except(planes))
            r.Issues.Add(Issue.Warn("VERDE_AGUA_IGNORADA", $"Água {p.Id} ({p.SlopePercent:0}%) ignorada: inclinação excessiva."));
        if (planes.Any(p => p.SlopePercent > 30))
            r.Issues.Add(Issue.Warn("VERDE_ANTIDESLIZANTE", "Águas acima de 30%: prever travas/grelhas antideslizamento do substrato."));
        if (planes.Any(p => p.SlopePercent < 2))
            r.Issues.Add(Issue.Info("VERDE_CAIMENTO", "Águas com caimento abaixo de 2%: garantir a camada drenante e ralos com caixa de inspeção."));
        double D(string name, double def) => cat.Layer(name)?.DensityKgM3 > 0 ? cat.Layer(name).DensityKgM3 : def;
        double T(string name, double def) => cat.Layer(name)?.ThicknessM > 0 ? cat.Layer(name).ThicknessM : def;
        var layers = new List<LayerDef>
        {
            new("Membrana anti-raiz", T("Membrana anti-raiz", 0.004), D("Membrana anti-raiz", 1100), Cat.Impermeabilizacao, "Roofix Impermeabilização", 1.10),
            new("Camada drenante 25mm", T("Camada drenante 25mm", 0.025), D("Camada drenante 25mm", 400), Cat.Cobertura, "Roofix Drenagem", 1.05),
            new("Geotêxtil filtrante", T("Geotêxtil filtrante", 0.002), D("Geotêxtil filtrante", 200), Cat.Cobertura, "Roofix Geotêxtil", 1.10),
            new("Substrato extensivo", s.SubstrateThickness, s.SubstrateDensity, Cat.Cobertura, "Roofix Substrato", 1.0, "m³"),
            new("Vegetação extensiva", 0.03, 150, Cat.Cobertura, "Roofix Vegetação"),
        };
        StackLayers(r, m, planes, layers, s.ModelLayers, "VERDE");
        var maxQ = r.ExtraLoads.Count > 0 ? r.ExtraLoads.Values.Max() : 0;
        if (maxQ > s.AllowableLoad)
            r.Issues.Add(Issue.Error("VERDE_CARGA", $"Carga saturada {maxQ:0.00} kN/m² acima da admissível {s.AllowableLoad:0.00} kN/m².",
                "Reduza a espessura do substrato ou reforce a estrutura.", $"set:GreenRoof.SubstrateThickness={Math.Max(0.06, s.SubstrateThickness * s.AllowableLoad / maxQ):0.00}"));
        var perim = planes.Sum(p => Poly2.Perimeter(p.Local));
        r.Item("Cobertura especial", "Faixa de brita perimetral", "m", perim, "Brita (lastro)");
        r.Summary["Área vegetada"] = $"{planes.Sum(p => p.Area):0.00} m²";
        r.Summary["Carga saturada"] = $"{maxQ:0.00} kN/m²";
        r.Summary["Substrato"] = $"{planes.Sum(p => p.Area) * s.SubstrateThickness:0.00} m³";
        Marks.Assign(r.Elements);
        return r;
    }

    public static GenResult InvertedRoof(RoofModel m, InvertedRoofSettings s, Catalog.Catalog cat)
    {
        var r = new GenResult { Tool = "Cobertura invertida", RoofKey = m.RoofKey };
        var planes = m.Planes.Where(p => p.SlopePercent <= 5).ToList();
        if (planes.Count == 0) { r.Issues.Add(Issue.Error("INVERTIDA_PLANA", "Cobertura invertida só se aplica a lajes (até 5%).")); return r; }
        var ins = cat.Layer(s.Insulation);
        var layers = new List<LayerDef>
        {
            new(ins?.Name ?? s.Insulation, ins?.ThicknessM > 0 ? ins.ThicknessM : 0.05, ins?.DensityKgM3 > 0 ? ins.DensityKgM3 : 35, Cat.Cobertura, "Roofix Isolante"),
            new("Geotêxtil filtrante", 0.002, 200, Cat.Cobertura, "Roofix Geotêxtil", 1.10),
            new("Brita (lastro)", s.BallastThickness, 1700, Cat.Cobertura, "Roofix Brita", 1.0, "m³"),
        };
        StackLayers(r, m, planes, layers, s.ModelLayers, "INV");
        var q = r.ExtraLoads.Count > 0 ? r.ExtraLoads.Values.Max() : 0;
        // lastro mínimo contra flutuação/vento do isolante (regra prática: 0,5 kN/m² a cada 50 mm de XPS)
        var need = 0.5 * (layers[0].Thickness / 0.05);
        if (q < need)
            r.Issues.Add(Issue.Warn("INVERTIDA_LASTRO", $"Lastro {q:0.00} kN/m² pode ser insuficiente contra flutuação do isolante (≈{need:0.00} kN/m²).",
                fix: $"set:InvertedRoof.BallastThickness={Math.Ceiling(need * 1000 / (1700 * G) * 100) / 100:0.00}"));
        r.Summary["Área"] = $"{planes.Sum(p => p.Area):0.00} m²";
        r.Summary["Carga adicional"] = $"{q:0.00} kN/m²";
        Marks.Assign(r.Elements);
        return r;
    }
}
