using Roofix.Core.Covering;
using Roofix.Core.Generation;
using Roofix.Core.Geometry;
using Roofix.Core.Model;
using Roofix.Core.Settings;

namespace Roofix.Core.Openings;

/// <summary>Claraboias, lanternim, ventilação e passagens (chaminé, dutos, antenas...).</summary>
public static class OpeningsGenerator
{
    public static GenResult Lantern(RoofModel m, LanternSettings s)
    {
        var r = new GenResult { Tool = "Lanternim", RoofKey = m.RoofKey };
        var ridge = m.EdgesOf(EdgeType.Cumeeira).OrderByDescending(e => e.Length).FirstOrDefault();
        if (ridge == null) { r.Issues.Add(Issue.Error("LANTERNIM_SEM_CUMEEIRA", "O lanternim precisa de uma cumeeira.", "Use em telhados de duas ou quatro águas.")); return r; }
        var dir = (ridge.B - ridge.A).Normalize();
        var L = ridge.Length * s.LengthPct / 100;
        var mid = ridge.Mid;
        var a = mid - dir * (L / 2); var b = mid + dir * (L / 2);
        var side = Vec3.UnitZ.Cross(dir).Normalize();
        var zr = mid.Z;
        var zs = Math.Min(m.SurfaceZ((mid + side * (s.Width / 2)).X, (mid + side * (s.Width / 2)).Y), m.SurfaceZ((mid - side * (s.Width / 2)).X, (mid - side * (s.Width / 2)).Y));
        if (double.IsNaN(zs)) zs = zr - 0.3;
        var zTop = zr + s.Height;
        foreach (var sg in new[] { 1, -1 })
        {
            var cBase = mid + side * (sg * s.Width / 2);
            var center = cBase.WithZ((zs + zTop) / 2);
            var el = Gen.Box($"LANT-VENEZ-{sg}", Cat.Abertura, "Veneziana de lanternim", "Veneziana de lanternim", center, dir, Vec3.UnitZ, L, zTop - zs, 0.03, "Roofix Aço galvanizado");
            el.Stage = 6; r.Add(el);
        }
        var ov = 0.15;
        var apex = zTop + (s.Width / 2 + ov) * s.CapSlopePct / 100;
        foreach (var sg in new[] { 1, -1 })
        {
            var e0 = a - dir * ov + side * (sg * (s.Width / 2 + ov)); var e1 = b + dir * ov + side * (sg * (s.Width / 2 + ov));
            var poly = new List<Vec3> { e0.WithZ(zTop), e1.WithZ(zTop), (b + dir * ov).WithZ(apex), (a - dir * ov).WithZ(apex) };
            var n = RoofAnalyzerNormal(poly);
            var el = Gen.Slab($"LANT-CHAPEU-{sg}", Cat.Abertura, "Chapéu de lanternim", "Chapéu de lanternim", poly, n, 0.04, "Roofix Telha");
            el.Stage = 6; r.Add(el);
        }
        if (s.CutRoof)
            r.Openings.Add(new OpeningSpec
            {
                Key = "LANT",
                PlanPolygon = new() { (a + side * (s.Width / 2)).XY, (b + side * (s.Width / 2)).XY, (b - side * (s.Width / 2)).XY, (a - side * (s.Width / 2)).XY }
            });
        r.Item("Aberturas", "Lanternim", "m", L);
        r.Item("Aberturas", "Rufo", "m", 2 * L + 2 * s.Width, "Rufo", "Rufo");
        r.Summary["Lanternim"] = $"{L:0.00} m × {s.Width:0.00} m · ventilação {2 * L * s.Height:0.00} m²";
        Marks.Assign(r.Elements);
        return r;
    }

    static Vec3 RoofAnalyzerNormal(List<Vec3> poly)
    {
        var n = Analysis.RoofAnalyzer.NewellNormal(poly).Normalize();
        return n.Z < 0 ? -n : n;
    }

    // ------------------------------------------------------------------ ventilação
    public static GenResult Ventilation(RoofModel m, VentilationSettings s)
    {
        var r = new GenResult { Tool = "Ventilação", RoofKey = m.RoofKey };
        var ceilingArea = RoofGeometryHelpers.InnerArea(m, s.Overhang);
        if (ceilingArea <= 0) ceilingArea = m.ProjectedArea;
        var need = ceilingArea / s.Ratio;
        var ridges = m.EdgesOf(EdgeType.Cumeeira).ToList();
        var highPct = ridges.Count > 0 ? s.HighPct : 0;
        if (ridges.Count == 0 && s.HighPct > 0) r.Issues.Add(Issue.Info("VENT_SEM_CUMEEIRA", "Sem cumeeira: toda a ventilação foi considerada pelo beiral."));
        var high = need * highPct / 100; var low = need - high;
        var nTiles = (int)Math.Ceiling(high / s.TileVentArea - 1e-9);
        var nGrilles = (int)Math.Ceiling(low / s.SoffitVentArea - 1e-9);
        // posiciona telhas de ventilação ao longo das cumeeiras
        var ridgeLen = ridges.Sum(e => e.Length);
        int placed = 0;
        foreach (var e in ridges)
        {
            int n = ridgeLen > 0 ? (int)Math.Round(nTiles * e.Length / ridgeLen) : 0;
            for (int i = 0; i < n; i++)
            {
                var t = (i + 0.5) / n;
                var pid = e.PlaneIds[i % e.PlaneIds.Count];
                var p = m.Plane(pid);
                var pos = Vec3.Lerp(e.A, e.B, t) + (-p.Frame.V) * 0.6;
                var el = Gen.Box($"VENT-T-{++placed}", Cat.Abertura, "Telha de ventilação", "Telha de ventilação", pos + p.Normal * 0.04, p.Frame.U, p.Frame.V, 0.25, 0.35, 0.06, "Roofix Telha");
                el.Stage = 6; r.Add(el);
            }
        }
        r.Item("Ventilação", "Telha de ventilação", "un", nTiles);
        r.Item("Ventilação", "Grelha de ventilação de beiral", "un", nGrilles);
        r.Summary["Área do forro"] = $"{ceilingArea:0.00} m²";
        r.Summary["Ventilação exigida"] = $"{need * 10000:0} cm² (1/{s.Ratio:0})";
        r.Summary["Telhas de ventilação"] = nTiles.ToString();
        r.Summary["Grelhas de beiral"] = nGrilles.ToString();
        Marks.Assign(r.Elements);
        return r;
    }

    // ------------------------------------------------------------------ passagens
}
