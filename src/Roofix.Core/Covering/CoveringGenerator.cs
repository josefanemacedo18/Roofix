using Roofix.Core.Catalog;
using Roofix.Core.Generation;
using Roofix.Core.Geometry;
using Roofix.Core.Model;
using Roofix.Core.Settings;

namespace Roofix.Core.Covering;

public static class RoofGeometryHelpers
{
    /// <summary>Contorno interno (paredes) = contorno do telhado recuado pelo beiral.</summary>
    public static List<List<Vec2>> InnerFootprint(RoofModel m, double overhang)
    {
        var res = new List<List<Vec2>>();
        foreach (var f in m.Footprint)
        {
            var inner = overhang > 0 ? Poly2.Offset(f, overhang) : Poly2.EnsureCcw(f);
            if (inner.Count >= 3) res.Add(inner);
        }
        return res;
    }

    public static double InnerArea(RoofModel m, double overhang) => InnerFootprint(m, overhang).Sum(Poly2.Area);

    /// <summary>Lado (frente/fundos/esquerda/direita) para onde aponta uma direção horizontal.</summary>
    public static SideFilter SideOf(Vec3 dir)
    {
        var d = dir.Horizontal.Normalize();
        if (d.IsZero()) return SideFilter.Nenhum;
        if (Math.Abs(d.Y) >= Math.Abs(d.X)) return d.Y < 0 ? SideFilter.Frente : SideFilter.Fundos;
        return d.X < 0 ? SideFilter.Esquerda : SideFilter.Direita;
    }

    /// <summary>Direção horizontal para fora do telhado na aresta (perpendicular à aresta).</summary>
    public static Vec3 OutwardOf(RoofModel m, RoofEdge e)
    {
        var p = m.Plane(e.PlaneIds[0]);
        var dir = (e.B - e.A).Horizontal.Normalize();
        var perp = Vec3.UnitZ.Cross(dir).Normalize();
        if (perp.IsZero()) return p.Downhill;
        var probe = e.Mid.XY + perp.XY * 0.05;
        bool inside = Poly2.Contains(p.ProjectedOuter(), probe, 1e-6);
        return inside ? -perp : perp;
    }
}

/// <summary>Telhamento, peças especiais, subcobertura, isolantes, deck e forro.</summary>
public static class CoveringGenerator
{
    /// <param name="ceilingZ">Cota do forro calculada pela estrutura (banzo inferior/frechal). NaN = usar padrão.</param>
    public static GenResult Generate(RoofModel m, CoveringSettings s, Catalog.Catalog cat, double ceilingZ = double.NaN)
    {
        var r = new GenResult { Tool = "Cobertura", RoofKey = m.RoofKey };
        var tile = cat.Tile(s.Tile);
        if (tile == null) { r.Issues.Add(Issue.Error("SEM_TELHA", "Telha não encontrada no catálogo.")); return r; }
        var waste = 1 + s.WastePct / 100;
        var sloped = m.Planes.Where(p => !p.IsFlat).ToList();
        if (sloped.Count == 0)
            r.Issues.Add(Issue.Warn("COB_PLANA", "Não há águas inclinadas: telhamento não se aplica.", "Use o módulo Laje e Impermeabilização."));

        double area = 0;
        foreach (var p in sloped)
        {
            area += p.Area;
            if (p.SlopePercent < tile.MinSlopePct - 0.05)
                r.Issues.Add(Issue.Error("INCLINACAO_MINIMA", $"Água {p.Id}: inclinação {p.SlopePercent:0.0}% abaixo do mínimo da telha {tile.Name} ({tile.MinSlopePct:0}%).",
                    "Aumente a inclinação do telhado ou escolha outra telha."));
            else if (p.SlopePercent > tile.MaxSlopePct + 0.05)
                r.Issues.Add(Issue.Warn("INCLINACAO_MAXIMA", $"Água {p.Id}: inclinação {p.SlopePercent:0.0}% acima do recomendado para {tile.Name} ({tile.MaxSlopePct:0}%).",
                    "Prever fixação de todas as peças."));
        }
        area += m.CurvedSurfaces.Sum(c => c.Area);
        var ridgeLen = m.LengthOf(EdgeType.Cumeeira);
        var hipLen = m.LengthOf(EdgeType.Espigao);
        var valleyLen = m.LengthOf(EdgeType.Rincao);
        bool sheet = tile.Unit == "m²";

        r.Item("Cobertura", tile.Name, tile.Unit, area * tile.UnitsPerM2 * waste, tile.Name);
        r.Item("Cobertura", "Área de telhamento", "m²", area, "", "Telhamento");
        if (sheet)
        {
            r.Item("Cobertura", "Cumeeira metálica", "m", (ridgeLen + hipLen) * waste, "Cumeeira metálica");
        }
        else
        {
            r.Item("Cobertura", "Cumeeira (peça)", "un", Math.Ceiling(ridgeLen * tile.RidgePiecesPerM * waste), "Cumeeira (peça)");
            r.Item("Cobertura", "Espigão (peça)", "un", Math.Ceiling(hipLen * tile.HipPiecesPerM * waste), "Espigão (peça)");
        }
        r.Item("Cobertura", "Cumeeiras e espigões (montagem)", "m", ridgeLen + hipLen, "", "Cumeeira de telha");
        r.Item("Cobertura", "Rufo de rincão", "m", valleyLen * 1.05, "Rufo de rincão", "Rufo");
        r.Item("Cobertura", tile.FixingName ?? "Fixação de telha", "un", Math.Ceiling(area * tile.FixingsPerM2), "Fixação de telha");

        // camadas
        var underlay = cat.Layer(s.Underlay);
        if (underlay != null) r.Item("Camadas", underlay.Name, "m²", area * (1 + underlay.OverlapPct / 100), underlay.Name, null);
        if (underlay != null) r.Item("Camadas", "Subcobertura (montagem)", "m²", area, "", "Subcobertura");
        if (tile.Support == TileSupport.Deck)
        {
            var deck = cat.Layer(s.Deck);
            if (deck != null)
            {
                r.Item("Camadas", deck.Name, "m²", area * (1 + deck.OverlapPct / 100), deck.Name);
                r.Item("Camadas", "Deck (montagem)", "m²", area, "", "Deck");
            }
            if (underlay == null)
                r.Issues.Add(Issue.Warn("SHINGLE_SUBCOB", "Shingle exige subcobertura sobre o deck.", "Escolha uma subcobertura.", "set:Covering.Underlay=Membrana respirável"));
        }

        var inner = RoofGeometryHelpers.InnerFootprint(m, s.Overhang);
        var ceilingArea = inner.Sum(Poly2.Area);
        var ceiling = cat.Layer(s.Ceiling);
        var insulation = cat.Layer(s.Insulation);
        if (insulation != null)
        {
            var a = ceiling != null ? ceilingArea : area;
            r.Item("Camadas", insulation.Name, "m²", a * (1 + insulation.OverlapPct / 100), insulation.Name);
            r.Item("Camadas", "Isolante (montagem)", "m²", a, "", "Isolante");
        }
        var acoustic = cat.Layer(s.Acoustic);
        if (acoustic != null) r.Item("Camadas", acoustic.Name, "m²", area * (1 + acoustic.OverlapPct / 100), acoustic.Name, null);

        if (ceiling != null && ceilingArea > 0)
        {
            r.Item("Forro", ceiling.Name, "m²", ceilingArea * (1 + ceiling.OverlapPct / 100), ceiling.Name);
            r.Item("Forro", "Forro (montagem)", "m²", ceilingArea, "", "Forro");
            r.Item("Forro", "Estrutura de forro", "m", ceilingArea / s.CeilingFramingSpacing * 1.05, "Estrutura de forro");
            double z = s.CeilingAt switch
            {
                CeilingLevel.Personalizado => m.LevelElevation + s.CeilingCustomHeight,
                _ => double.IsNaN(ceilingZ) ? m.MinZ - 0.3 : ceilingZ
            };
            if (s.CeilingAt == CeilingLevel.BanzoInferior && double.IsNaN(ceilingZ))
                r.Issues.Add(Issue.Info("FORRO_COTA", "Sem estrutura gerada: forro posicionado 30 cm abaixo do beiral mais baixo.", "Gere a estrutura antes ou use cota personalizada."));
            if (s.ModelCeiling)
            {
                int i = 0;
                foreach (var poly in inner)
                {
                    var el = Gen.Slab($"FORRO-{++i}", Cat.Forro, "Forro", $"Forro {ceiling.Name}", poly.Select(v => v.ToVec3(z)).ToList(), -Vec3.UnitZ,
                        Math.Max(ceiling.ThicknessM, 0.005), "Roofix Forro");
                    el.AreaM2 = Poly2.Area(poly); el.Stage = 8;
                    r.Add(el);
                }
            }
            r.Summary["Área de forro"] = $"{ceilingArea:0.00} m²";
        }

        // peças de cumeeira modeladas
        if (s.ModelRidgeCaps)
        {
            int k = 0;
            foreach (var e in m.Edges.Where(e => e.Type is EdgeType.Cumeeira or EdgeType.Espigao))
            {
                var pa = m.Plane(e.PlaneIds[0]); var pb = m.Plane(e.PlaneIds[1]);
                var up = (pa.Normal + pb.Normal).Normalize();
                var w = sheet ? 0.30 : 0.25; var h = sheet ? 0.06 : 0.10;
                var prof = new List<List<Vec2>> { new() { new(-w / 2, 0), new(w / 2, 0), new(w * 0.3, h * 0.7), new(0, h), new(-w * 0.3, h * 0.7) } };
                var el = Gen.Bar($"COB-CUM-{++k}", Cat.Cobertura, e.Type == EdgeType.Cumeeira ? "Cumeeira de telha" : "Espigão de telha",
                    e.Type == EdgeType.Cumeeira ? "Cumeeira de telha" : "Espigão de telha", e.A + up * (tile.ThicknessM * 0.5), e.B + up * (tile.ThicknessM * 0.5), up, prof, "Roofix Telha");
                el.Stage = 6;
                r.Add(el);
            }
        }
        if (s.ModelTileLayer)
        {
            foreach (var p in sloped)
            {
                var el = Gen.Slab($"COB-CAMADA-{p.Id}", Cat.Cobertura, "Camada de telha", $"Telhas {tile.Name}", p.Outer.ToList(), p.Normal, Math.Max(tile.ThicknessM, 0.005),
                    "Roofix Telha", p.Holes.Count > 0 ? p.Holes : null);
                el.AreaM2 = p.Area; el.PlaneId = p.Id; el.Stage = 6;
                r.Add(el);
            }
        }

        r.Summary["Área de telhado"] = $"{area:0.00} m²";
        r.Summary["Telha"] = $"{tile.Name}: {area * tile.UnitsPerM2 * waste:0} {tile.Unit}";
        r.Summary["Cumeeira + espigão"] = $"{ridgeLen + hipLen:0.00} m";
        if (valleyLen > 0) r.Summary["Rincão"] = $"{valleyLen:0.00} m";
        Marks.Assign(r.Elements);
        return r;
    }
}
