using Roofix.Core.Covering;
using Roofix.Core.Generation;
using Roofix.Core.Geometry;
using Roofix.Core.Model;
using Roofix.Core.Settings;

namespace Roofix.Core.Openings;

/// <summary>Claraboias, lanternim, ventilação e passagens (chaminé, dutos, antenas...).</summary>
public static class OpeningsGenerator
{
    // ------------------------------------------------------------------ claraboia
    public static GenResult Skylights(RoofModel m, SkylightSettings s, IReadOnlyList<Vec3> points)
    {
        var r = new GenResult { Tool = "Claraboia", RoofKey = m.RoofKey };
        var pts = points?.ToList() ?? new();
        if (pts.Count == 0)
            pts = m.Planes.Where(p => !p.IsFlat).OrderByDescending(p => p.Area).Take(1).Select(p => p.Frame.ToWorld(Poly2.Centroid(p.Local))).ToList();
        int k = 0;
        double glass = 0, per = 0;
        foreach (var pt in pts)
        {
            var p = m.PlaneAt(pt.X, pt.Y);
            if (p == null) { r.Issues.Add(Issue.Warn("CLARABOIA_FORA", "Ponto fora do telhado ignorado.")); continue; }
            var c = p.Frame.ToLocal(new Vec3(pt.X, pt.Y, p.ZAt(pt.X, pt.Y)));
            var rect = new List<Vec2> { c + new Vec2(-s.Width / 2, -s.Length / 2), c + new Vec2(s.Width / 2, -s.Length / 2), c + new Vec2(s.Width / 2, s.Length / 2), c + new Vec2(-s.Width / 2, s.Length / 2) };
            var margin = Poly2.Offset(p.Local, 0.2);
            if (margin.Count < 3 || !Poly2.RectInside(margin, p.LocalHoles, rect))
            {
                r.Issues.Add(Issue.Error("CLARABOIA_ESPACO", $"Claraboia {k + 1}: não cabe na água {p.Id} com 20 cm de folga das bordas.", "Mova o ponto ou reduza as dimensões."));
                continue;
            }
            k++;
            var corners = rect.Select(v => p.Frame.ToWorld(v)).ToList();
            var h = s.CurbHeight;
            for (int i = 0; i < 4; i++)
            {
                var a = corners[i] + p.Normal * (h / 2); var b = corners[(i + 1) % 4] + p.Normal * (h / 2);
                var el = Gen.Bar($"CLAR-{k}-MOLD-{i}", Cat.Abertura, "Caixilho de claraboia", "Caixilho de claraboia", a, b, p.Normal, new() { Gen.RectProfile(0.06, h) }, "Roofix Alumínio");
                el.Stage = 6; r.Add(el);
            }
            var top = corners.Select(v => v + p.Normal * h).ToList();
            var g = Gen.Slab($"CLAR-{k}-VIDRO", Cat.Vidro, s.Type == SkylightType.Domo ? "Domo" : "Claraboia",
                s.Type == SkylightType.Domo ? "Domo" : "Vidro de claraboia", top, p.Normal, s.Type == SkylightType.Domo ? 0.15 : 0.012, "Roofix Vidro");
            g.AreaM2 = s.Width * s.Length; g.Stage = 6; r.Add(g);
            glass += s.Width * s.Length; per += 2 * (s.Width + s.Length);
            r.PlaneOpenings.Add(new PlaneOpening { PlaneId = p.Id, LocalPolygon = rect, Kind = "Claraboia" });
            if (s.CutRoof) r.Openings.Add(new OpeningSpec { PlanPolygon = corners.Select(v => v.XY).ToList(), Key = $"CLAR-{k}" });
        }
        r.Item("Aberturas", s.Type == SkylightType.Domo ? "Domo" : "Claraboia", "m²", glass);
        r.Item("Aberturas", "Rufo de passagem", "m", per + 0.2 * k, "Rufo de passagem", "Rufo");
        r.Item("Aberturas", "Selante", "un", Math.Ceiling(per / 6));
        r.Item("Aberturas", "Claraboia (montagem)", "un", k, "", "Claraboia");
        r.Summary["Claraboias"] = $"{k} un · {glass:0.00} m²";
        Marks.Assign(r.Elements);
        return r;
    }

    // ------------------------------------------------------------------ lanternim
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
    public static GenResult Penetrations(RoofModel m, PenetrationSettings s, IReadOnlyList<Vec3> points)
    {
        var r = new GenResult { Tool = "Passagens", RoofKey = m.RoofKey };
        int k = 0; double flash = 0;
        foreach (var pt in points ?? Array.Empty<Vec3>())
        {
            var p = m.PlaneAt(pt.X, pt.Y);
            if (p == null) { r.Issues.Add(Issue.Warn("PASSAGEM_FORA", "Ponto fora do telhado ignorado.")); continue; }
            k++;
            bool rect = s.Type == PenetrationType.Chamine;
            var w = s.Size; var d = rect ? s.Depth : s.Size;
            var u = p.Frame.U.Horizontal.Normalize(); if (u.IsZero()) u = Vec3.UnitX;
            var v = Vec3.UnitZ.Cross(u);
            var plan = rect
                ? new List<Vec2> { (pt.XY - u.XY * (w / 2) - v.XY * (d / 2)), (pt.XY + u.XY * (w / 2) - v.XY * (d / 2)), (pt.XY + u.XY * (w / 2) + v.XY * (d / 2)), (pt.XY - u.XY * (w / 2) + v.XY * (d / 2)) }
                : Enumerable.Range(0, 12).Select(i => pt.XY + new Vec2(Math.Cos(i * Math.PI / 6), Math.Sin(i * Math.PI / 6)) * (w / 2)).ToList();
            var zs = plan.Select(q => m.SurfaceZ(q.X, q.Y)).Where(z => !double.IsNaN(z)).DefaultIfEmpty(p.ZAt(pt.X, pt.Y)).ToList();
            var zLow = zs.Min() - 0.3; var zTop = zs.Max() + s.HeightAbove;
            var name = s.Type switch
            {
                PenetrationType.Chamine => "Chaminé", PenetrationType.Duto => "Duto", PenetrationType.Exaustor => "Exaustor",
                PenetrationType.Antena => "Antena", PenetrationType.TuboAgua => "Tubo de água", PenetrationType.ArCondicionado => "Passagem de ar-condicionado",
                PenetrationType.Ventilacao => "Ventilação sanitária", _ => "Passagem de cabo"
            };
            GenElement el = rect
                ? Gen.Box($"PASS-{k}", Cat.Abertura, name, name, new Vec3(pt.X, pt.Y, (zLow + zTop) / 2), u, Vec3.UnitZ, w, zTop - zLow, d, "Roofix Alvenaria")
                : Gen.Cyl($"PASS-{k}", Cat.Abertura, name, name, new Vec3(pt.X, pt.Y, zLow), new Vec3(pt.X, pt.Y, zTop), Math.Max(w / 2, 0.005), "Roofix Aço galvanizado");
            if (rect) { el.AxisY = v; el.SizeY = d; el.SizeZ = zTop - zLow; el.AxisX = u; }
            el.Stage = 6;
            r.Add(el);
            var perim = rect ? 2 * (w + d) : Math.PI * w;
            flash += perim + 0.1;
            if (rect && w > 0.75) r.Issues.Add(Issue.Info("CAPELINHA", $"{name} {k}: largura acima de 75 cm — prever capelinha (desviador) a montante."));
            if (s.CutRoof && s.Type is PenetrationType.Chamine or PenetrationType.Duto or PenetrationType.Exaustor)
                r.Openings.Add(new OpeningSpec { Key = $"PASS-{k}", PlanPolygon = plan });
            if (s.AffectFraming && w >= 0.1)
                r.PlaneOpenings.Add(new PlaneOpening { PlaneId = p.Id, Kind = name, LocalPolygon = plan.Select(q => p.Frame.ToLocal(new Vec3(q.X, q.Y, p.ZAt(q.X, q.Y)))).ToList() });
        }
        if (k == 0) r.Issues.Add(Issue.Warn("PASSAGEM_NENHUMA", "Nenhuma passagem criada.", "Clique em pontos sobre o telhado."));
        r.Item("Passagens", "Rufo de passagem", "m", flash, "Rufo de passagem", "Rufo");
        r.Item("Passagens", "Selante", "un", k);
        r.Item("Passagens", "Passagem (montagem)", "un", k, "", "Passagem");
        r.Summary["Passagens"] = k.ToString();
        Marks.Assign(r.Elements);
        return r;
    }
}
