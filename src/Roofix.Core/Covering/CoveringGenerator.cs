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

/// <summary>Telhas (3D ou textura) nas águas escolhidas, subcobertura, isolantes e arremate de aberturas existentes.</summary>
public static class CoveringGenerator
{
    /// <summary>
    /// Águas escolhidas pelos pontos clicados (nenhum ponto = todas as inclinadas). Águas planas clicadas são ignoradas.
    /// Se nenhum ponto cair mais numa água (o telhado mudou), retorna vazio: nunca amplia a escolha para o telhado todo.
    /// </summary>
    public static List<RoofPlane> SelectedPlanes(RoofModel m, IReadOnlyList<Vec3> points, List<Issue> issues = null)
    {
        var sloped = m.Planes.Where(p => !p.IsFlat).ToList();
        if (points == null || points.Count == 0) return sloped;
        var sel = new List<RoofPlane>();
        int flat = 0, lost = 0;
        foreach (var pt in points)
        {
            // água cujo plano passa mais perto do ponto clicado, entre as que o contêm em planta
            RoofPlane best = null; double bd = double.MaxValue;
            foreach (var p in m.Planes)
            {
                if (!Poly2.Contains(p.ProjectedOuter(), pt.XY, 0.02)) continue;
                var d = Math.Abs(p.ZAt(pt.X, pt.Y) - pt.Z);
                if (d < bd) { bd = d; best = p; }
            }
            if (best == null || bd > 1.5) { lost++; continue; }
            if (best.IsFlat) { flat++; continue; }
            if (!sel.Contains(best)) sel.Add(best);
        }
        if (flat > 0) issues?.Add(Issue.Warn("COB_AGUA_PLANA", $"{flat} clique(s) em água plana ignorado(s): telhas não se aplicam a águas planas.", "Use o módulo Laje para a parte plana."));
        if (lost > 0) issues?.Add(Issue.Warn("SELECAO_PERDIDA", $"{lost} água(s) escolhida(s) não foram encontradas no telhado (ele foi alterado?).", "Use a ferramenta novamente e clique nas águas."));
        return sel;
    }

    public static GenResult Generate(RoofModel m, CoveringSettings s, Catalog.Catalog cat, IReadOnlyList<Vec3> points = null)
    {
        var r = new GenResult { Tool = "Cobertura", RoofKey = m.RoofKey };
        var tile = cat.Tile(s.Tile);
        if (tile == null) { r.Issues.Add(Issue.Error("SEM_TELHA", "Telha não encontrada no catálogo.")); return r; }
        var waste = 1 + s.WastePct / 100;
        var planes = SelectedPlanes(m, points, r.Issues);
        if (planes.Count == 0)
        {
            if (points == null || points.Count == 0)
                r.Issues.Add(Issue.Warn("COB_PLANA", "Não há águas inclinadas: telhas não se aplicam.", "Use o módulo Laje."));
            else if (r.Issues.Any(i => i.Code == "SELECAO_PERDIDA"))
                r.Issues.Add(Issue.Error("SELECAO_PERDIDA", "Nenhuma das águas escolhidas existe mais no telhado: o lote foi mantido como estava.", "Use a ferramenta Telhas novamente e clique nas águas."));
            return r;
        }

        double area = 0;
        foreach (var p in planes)
        {
            area += p.Area;
            if (p.SlopePercent < tile.MinSlopePct - 0.05)
                r.Issues.Add(Issue.Error("INCLINACAO_MINIMA", $"Água {p.Id}: inclinação {p.SlopePercent:0.0}% abaixo do mínimo da telha {tile.Name} ({tile.MinSlopePct:0}%).",
                    "Aumente a inclinação do telhado ou escolha outra telha (conferir no manual do fabricante).", BetterTile(cat, tile, p.SlopePercent)));
            else if (p.SlopePercent > tile.MaxSlopePct + 0.05)
                r.Issues.Add(Issue.Warn("INCLINACAO_MAXIMA", $"Água {p.Id}: inclinação {p.SlopePercent:0.0}% acima do recomendado para {tile.Name} ({tile.MaxSlopePct:0}%).",
                    "Prever amarração de todas as peças."));
        }

        // ---------------- geometria ----------------
        if (s.Representation == TileRepresentation.Telhas3D)
        {
            foreach (var p in planes)
            {
                var el = TileWater(m, p, tile, s);
                if (el != null) r.Add(el);
            }
        }
        else
        {
            foreach (var p in planes)
            {
                var c = Poly2.Centroid(p.Local);
                if (!Poly2.Contains(p.Local, p.LocalHoles, c)) c = Poly2.NearestInside(p.Local, c);
                r.Textures.Add(new TextureSpec
                {
                    PlaneId = p.Id, Point = p.Frame.ToWorld(c), Normal = p.Normal, Tile = tile.Name, Material = tile.Material + " (textura)",
                    Color = tile.Color, ModuleWidth = Math.Max(tile.WavePitchM, 0.05), ModuleLength = Gauge(tile, s), Along = p.Frame.U
                });
            }
        }

        // ---------------- quantitativos ----------------
        bool sheet = tile.Unit == "m²";
        r.Item("Cobertura", tile.Name, tile.Unit, area * tile.UnitsPerM2 * waste, tile.Name);
        r.Item("Cobertura", "Área de telhamento", "m²", area, "", "Telhamento");
        r.Item("Cobertura", tile.FixingName ?? "Fixação de telha", "un", Math.Ceiling(area * tile.FixingsPerM2), "Fixação de telha");
        var valleyLen = m.EdgesOf(EdgeType.Rincao).Where(e => e.PlaneIds.Any(id => planes.Any(p => p.Id == id))).Sum(e => e.Length);
        r.Item("Cobertura", "Rufo de rincão", "m", valleyLen * 1.05, "Rufo de rincão", "Rufo");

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
        var innerArea = inner.Sum(Poly2.Area) * (planes.Count == m.Planes.Count(p => !p.IsFlat) ? 1 : planes.Sum(p => p.ProjectedArea) / Math.Max(m.ProjectedArea, 1e-6));
        var insulation = cat.Layer(s.Insulation);
        if (insulation != null)
        {
            var a = innerArea > 0 ? innerArea : area;
            r.Item("Camadas", insulation.Name, "m²", a * (1 + insulation.OverlapPct / 100), insulation.Name);
            r.Item("Camadas", "Isolante (montagem)", "m²", a, "", "Isolante");
        }
        var acoustic = cat.Layer(s.Acoustic);
        if (acoustic != null) r.Item("Camadas", acoustic.Name, "m²", area * (1 + acoustic.OverlapPct / 100), acoustic.Name, null);

        if (s.OpeningFlashings)
        {
            var existing = m.Openings.Where(o => o.LocalPolygon != null && o.LocalPolygon.Count >= 3 && planes.Any(p => p.Id == o.PlaneId)).ToList();
            if (existing.Count > 0)
            {
                var per = existing.Sum(o => Poly2.Perimeter(o.LocalPolygon));
                r.Item("Aberturas", "Rufo de passagem", "m", per * 1.1 + 0.2 * existing.Count, "Rufo de passagem", "Rufo");
                r.Item("Aberturas", "Selante", "un", Math.Ceiling(per / 6) + existing.Count);
                r.Summary["Aberturas arrematadas"] = $"{existing.Count} ({per:0.0} m de rufo)";
            }
        }

        r.Summary["Telha"] = tile.Name;
        r.Summary["Águas"] = $"{planes.Count} · {area:0.00} m²";
        r.Summary["Quantidade"] = $"{area * tile.UnitsPerM2 * waste:0} {tile.Unit} (com {s.WastePct:0}% de perda)";
        r.Summary["Representação"] = s.Representation == TileRepresentation.Telhas3D ? $"3D · {s.Detail}" : "Textura";
        r.Summary["Peso"] = $"{area * tile.WeightKgM2:0} kg ({tile.WeightKgM2:0} kg/m²)";
        if (!sheet) r.Summary["Galga"] = $"{Gauge(tile, s) * 100:0.0} cm";
        Marks.Assign(r.Elements);
        return r;
    }

    /// <summary>Clareia (f &gt; 1) ou escurece (f &lt; 1) uma cor "#RRGGBB".</summary>
    public static string Shade(string hex, double f)
    {
        var c = MaterialPalette.Hex(hex) ?? ((byte)178, (byte)74, (byte)46);
        byte S(byte v) => (byte)Math.Clamp(Math.Round(v * f), 0, 255);
        return $"#{S(c.R):X2}{S(c.G):X2}{S(c.B):X2}";
    }

    public static double Gauge(TileSpec t, CoveringSettings s) =>
        !double.IsNaN(s.Gauge) && s.Gauge > 0.05 ? s.Gauge : (t.UsefulLengthM > 0.05 ? t.UsefulLengthM : t.GaugeM > 0 ? t.GaugeM : 0.33);

    static string BetterTile(Catalog.Catalog cat, TileSpec t, double slopePct)
    {
        var alt = cat.Tiles.Where(x => x.MinSlopePct <= slopePct + 1e-6 && x.Name != t.Name).OrderBy(x => x.Family == t.Family ? 0 : 1).ThenByDescending(x => x.MinSlopePct).FirstOrDefault();
        return alt == null ? null : $"set:Covering.Tile={alt.Name}";
    }

    /// <summary>
    /// Uma água de telhas em 3D: uma parte por fiada, com o perfil real da telha, inclinada para assentar sobre a fiada
    /// de baixo (degrau de sobreposição) e recortada pelo contorno da água e pelas aberturas.
    /// </summary>
    public static GenElement TileWater(RoofModel m, RoofPlane p, TileSpec tile, CoveringSettings s)
    {
        var f = p.Frame;
        var poly = Poly2.EnsureCcw(p.Local);
        if (poly.Count < 3) return null;
        double vmin = poly.Min(q => q.Y), vmax = poly.Max(q => q.Y);
        double umin = poly.Min(q => q.X);
        var proj = !double.IsNaN(s.EaveProjection) ? s.EaveProjection : tile.EaveProjectionM;
        // o beiral avança: vértices na borda inferior descem no caimento (só se a borda inferior for beiral)
        bool hasEave = m.Edges.Any(e => e.Type == EdgeType.Beiral && e.PlaneIds.Contains(p.Id));
        if (hasEave && proj > 0)
            poly = poly.Select(q => q.Y < vmin + 0.01 ? new Vec2(q.X, q.Y - proj) : q).ToList();
        var v0 = hasEave ? vmin - proj : vmin;
        var gauge = Gauge(tile, s);
        var lap = Math.Max(tile.LengthM - tile.UsefulLengthM, 0.02);
        var th = Math.Max(tile.ThicknessM, 0.0015);
        var step = Math.Max(th * 1.15 + 0.002, 0.004);
        int n = (int)Math.Ceiling((vmax - v0) / gauge - 1e-6);
        if (n > 400) { n = 400; }
        var localHoles = m.Openings.Where(o => o.PlaneId == p.Id && o.LocalPolygon?.Count >= 3).Select(o => o.LocalPolygon)
            .Concat(p.LocalHoles.Where(h => h.Count >= 3)).ToList();

        var parts = new List<GenElement>();
        for (int k = 0; k < n; k++)
        {
            var a = v0 + k * gauge;
            var b = Math.Min(a + gauge + (k < n - 1 ? lap : 0), vmax + 0.001);
            if (b - a < 0.01) continue;
            // faixa da fiada ∩ água
            var band = Poly2.ClipHalfPlane(poly, new Vec2(0, 1), a);   // v ≥ a
            band = Poly2.ClipHalfPlane(band, new Vec2(0, -1), -b);    // v ≤ b
            band = Poly2.Clean(band, 1e-4);
            if (band.Count < 3 || Poly2.Area(band) < 1e-4) continue;
            double bu0 = band.Min(q => q.X), bu1 = band.Max(q => q.X);
            // faixa retangular (sem espigão/rincão cortando) e sem aberturas: fiada sem recorte booleano (mais leve)
            bool rect = band.All(q => Math.Abs(q.X - bu0) < 1e-4 || Math.Abs(q.X - bu1) < 1e-4);
            var hs = localHoles.Where(h => h.Max(q => q.Y) > a && h.Min(q => q.Y) < b && h.Max(q => q.X) > bu0 && h.Min(q => q.X) < bu1).ToList();
            bool clip = !rect || hs.Count > 0;
            double u0 = clip ? bu0 - 0.01 : bu0, u1 = clip ? bu1 + 0.01 : bu1;
            var um = (u0 + u1) / 2;
            var sec = Sections.TileSection(tile, u0 - um, u1 - um, umin - um, s.Detail);
            // eixo da fiada: do pé (levantado pelo degrau) ao topo (apoiado)
            var start = f.ToWorld(new Vec2(um, a), k == 0 ? step * 0.5 : step);
            var end = f.ToWorld(new Vec2(um, b), 0);
            var part = Gen.Bar($"F{k + 1}", Cat.Cobertura, "Fiada de telha", $"Fiada {k + 1}", start, end, p.Normal, new() { sec }, tile.Material);
            // variação de tom entre fiadas (cerâmica e concreto queimam/curam com pequenas diferenças de cor)
            if (s.Detail != DetailLevel.Leve && tile.Family is TileFamily.Ceramica or TileFamily.Concreto)
            {
                var tone = (int)(GenElement.StableHash($"{p.Id}:{k}")[^1] % 3);
                if (tone > 0)
                {
                    part.MaterialName = $"{tile.Material} · tom {tone + 1}";
                    part.Color = Shade(tile.Color, tone == 1 ? 0.92 : 1.07);
                }
            }
            if (clip)
            {
                part.ClipPolygon = band.Select(q => f.ToWorld(q)).ToList();
                part.ClipNormal = p.Normal;
                part.ClipDepth = Math.Max(0.3, tile.WaveHeightM + 0.2);
                if (hs.Count > 0) part.ClipHoles = hs.Select(h => h.Select(q => f.ToWorld(q)).ToList()).ToList();
            }
            parts.Add(part);
        }
        if (parts.Count == 0) return null;
        var el = new GenElement
        {
            Key = $"TELHAS-{p.Id}", Category = Cat.Cobertura, Role = "Telhas", Name = $"Telhas · água {p.Id} · {tile.Name}", Kind = ShapeKind.Composite,
            Parts = parts, MaterialName = tile.Material, PlaneId = p.Id, AreaM2 = p.Area, Stage = 6, Color = tile.Color,
            Start = parts[0].Start, End = parts[^1].End, Up = p.Normal
        };
        el.Data["Telha"] = tile.Name;
        el.Data["Fiadas"] = parts.Count.ToString();
        el.Data["Galga"] = gauge.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
        // a quantidade de telhas é lançada uma única vez em Generate (com perdas); não repetir aqui
        return el;
    }
}
