using Roofix.Core.Catalog;
using Roofix.Core.Covering;
using Roofix.Core.Generation;
using Roofix.Core.Geometry;
using Roofix.Core.Model;
using Roofix.Core.Settings;

namespace Roofix.Core.Drainage;

/// <summary>Hidráulica de calhas (NBR 10844: Q = I·A/60; Manning com K = 60 000).</summary>
public static class Hydraulics
{
    /// <summary>Vazão de projeto em L/min.</summary>
    public static double Flow(double intensityMmH, double areaM2) => intensityMmH * areaM2 / 60.0;

    /// <summary>Área de contribuição de um plano inclinado: A = (a + h/2)·b, generalizada como projeção + h·b/2.</summary>
    public static double ContributionArea(double projectedArea, double rise, double eaveLength) => projectedArea + rise * eaveLength / 2;

    /// <summary>Capacidade da calha (L/min) pela fórmula de Manning com lâmina de 75% da altura (NBR 10844).</summary>
    public static double GutterCapacity(GutterSpec g, double slopePct)
    {
        double fill = 0.75;
        double S, P;
        switch (g.Shape)
        {
            case GutterShape.Semicircular:
            {
                var R = g.WidthM / 2;
                var h = Math.Min(fill * Math.Min(g.DepthM, R), R);
                var theta = 2 * Math.Acos((R - h) / R);
                S = R * R / 2 * (theta - Math.Sin(theta));
                P = R * theta;
                break;
            }
            case GutterShape.Trapezoidal:
            {
                var h = fill * g.DepthM;
                var b = g.WidthM * Math.Clamp(g.BottomRatio, 0.3, 1);
                var wh = b + (g.WidthM - b) * fill;
                S = h * (b + wh) / 2;
                P = b + 2 * Math.Sqrt(h * h + Math.Pow((wh - b) / 2, 2));
                break;
            }
            default:
            {
                var h = fill * g.DepthM;
                var k = g.Shape == GutterShape.Moldura ? 0.88 : 1.0;
                S = g.WidthM * h * k;
                P = g.WidthM * k + 2 * h;
                break;
            }
        }
        if (S <= 0 || P <= 0) return 0;
        var rh = S / P;
        var i = slopePct / 100;
        return 60000 * S / g.Manning * Math.Pow(rh, 2.0 / 3) * Math.Sqrt(i);
    }

    /// <summary>Calha do catálogo com as dimensões sob medida das configurações.</summary>
    public static GutterSpec Customize(GutterSpec g, DrainageSettings s)
    {
        var c = new GutterSpec
        {
            Name = g.Name, Shape = g.Shape, Material = g.Material, WidthM = g.WidthM, DepthM = g.DepthM, Manning = g.Manning, ThicknessM = g.ThicknessM,
            DevelopedWidthM = g.DevelopedWidthM, BeadM = g.BeadM, BackFlangeM = g.BackFlangeM, FrontDropM = g.FrontDropM, WallFlangeM = g.WallFlangeM,
            BottomRatio = g.BottomRatio, Color = g.Color
        };
        bool custom = false;
        if (!double.IsNaN(s.Width) && s.Width > 0.03) { c.WidthM = s.Width; custom = true; }
        if (!double.IsNaN(s.Depth) && s.Depth > 0.02) { c.DepthM = s.Depth; custom = true; }
        if (!double.IsNaN(s.Thickness) && s.Thickness > 0.0002) c.ThicknessM = s.Thickness;
        if (!double.IsNaN(s.BackFlange) && s.BackFlange >= 0) c.BackFlangeM = s.BackFlange;
        if (!double.IsNaN(s.Bead) && s.Bead >= 0) c.BeadM = s.Bead;
        if (custom) { c.DevelopedWidthM = 0; c.Name = $"{g.Name} (sob medida {c.WidthM * 100:0}×{c.DepthM * 100:0} cm)"; }
        return c;
    }
}

public static class DrainageGenerator
{
    sealed class Run
    {
        public List<RoofEdge> Edges = new();
        public List<Vec3> Pts = new();
        public bool Closed;
        public double Length;
        public double Area;
    }

    /// <summary>Bordas escolhidas pelos cliques (nenhum clique = beirais dos lados configurados).</summary>
    public static List<RoofEdge> SelectedEdges(RoofModel m, DrainageSettings s, IReadOnlyList<Vec3> points, List<Issue> issues)
    {
        var candidates = m.Edges.Where(e => e.Type is EdgeType.Beiral or EdgeType.Borda && e.IsHorizontal).ToList();
        if (points == null || points.Count == 0)
            return m.EdgesOf(EdgeType.Beiral).Where(e => (s.Sides & RoofGeometryHelpers.SideOf(m.Plane(e.PlaneIds[0]).Downhill)) != 0).ToList();
        var sel = new List<RoofEdge>();
        int lost = 0;
        foreach (var pt in points)
        {
            // distância em planta + metade da diferença de cota: aceita a aresta inferior da testeira em telhados espessos
            RoofEdge best = null; double bd = 0.6;
            foreach (var e in candidates)
            {
                var d = DistToSegment(pt, e.A, e.B);
                if (d < bd) { bd = d; best = e; }
            }
            if (best == null) { lost++; issues.Add(Issue.Warn("CALHA_BORDA", $"O ponto ({pt.X:0.00}; {pt.Y:0.00}) não está numa borda horizontal (beiral) do telhado: ignorado.")); }
            else if (!sel.Contains(best)) sel.Add(best);
        }
        if (sel.Count == 0 && lost > 0)
            issues.Add(Issue.Error("SELECAO_PERDIDA", "Nenhuma das bordas escolhidas existe mais no telhado: o lote foi mantido como estava.", "Use a ferramenta Calhas novamente e clique nos beirais."));
        return sel;
    }

    static double DistToSegment(Vec3 p, Vec3 a, Vec3 b)
    {
        var ab = (b - a).Horizontal; var l2 = ab.LengthSq;
        var t = l2 < 1e-12 ? 0 : Math.Clamp((p - a).Horizontal.Dot(ab) / l2, 0, 1);
        var q = a + (b - a) * t;
        return (p - q).Horizontal.Length + Math.Abs(p.Z - q.Z) * 0.5;
    }

    public static GenResult Generate(RoofModel m, DrainageSettings s, Catalog.Catalog cat, IReadOnlyList<Vec3> points = null, IReadOnlyList<Vec3> downpipePoints = null)
    {
        var r = new GenResult { Tool = "Drenagem", RoofKey = m.RoofKey };
        var g0 = cat.Gutter(s.Gutter);
        var dp = cat.Downpipe(s.Downpipe);
        if (g0 == null || dp == null) { r.Issues.Add(Issue.Error("DRENAGEM_CATALOGO", "Calha ou condutor não encontrados no catálogo.")); return r; }
        var g = Hydraulics.Customize(g0, s);
        double bottomZ = double.IsNaN(s.DownpipeBottom) ? m.GroundElevation : s.DownpipeBottom;
        var gMat = MaterialFor(g.Material);
        var dpMat = MaterialFor(dp.Material);
        var dpColor = string.IsNullOrEmpty(dp.Color) ? null : dp.Color;
        bool pvc = g.Material == "PVC";

        var eaves = SelectedEdges(m, s, points, r.Issues);
        if (!eaves.Any())
            r.Issues.Add(Issue.Warn("SEM_CALHA", "Nenhuma borda selecionada para calha.", "Clique nas bordas horizontais (beirais) do telhado."));

        // contribuição por aresta
        var areaOf = new Dictionary<RoofEdge, double>();
        foreach (var p in m.Planes)
        {
            var pe = m.Edges.Where(e => e.Type is EdgeType.Beiral or EdgeType.Borda && e.PlaneIds.Contains(p.Id)).ToList();
            var tot = pe.Sum(e => e.Length);
            if (tot <= 0) continue;
            var A = Hydraulics.ContributionArea(p.ProjectedArea, p.MaxZ - p.MinZ, tot);
            foreach (var e in pe) areaOf[e] = A * e.Length / tot;
        }

        var section = Sections.GutterSection(g, s.Detail);
        var capFill = Sections.GutterCap(g, s.Detail);
        var bracketLine = Sections.GutterLine(g, s.Detail);
        bool brackets = s.ModelSupports && g.Shape is not (GutterShape.Alvenaria or GutterShape.Platibanda);

        var runs = BuildRuns(eaves);
        var picks = MatchDownpipes(m, runs, downpipePoints, g, r.Issues);
        int runIdx = 0, dpCount = 0, supports = 0, caps = 0, joints = 0;
        var fit = new FittingCount();
        double gutterLen = 0, dpLen = 0, guard = 0;
        int tieRods = 0, overflows = 0;
        var dpPositions = new List<Vec3>();
        foreach (var run in runs)
        {
            runIdx++;
            run.Area = run.Edges.Sum(e => areaOf.TryGetValue(e, out var a) ? a : 0);
            var Q = Hydraulics.Flow(s.RainIntensity, run.Area);
            var aPerDp = dp.SectionCm2 / Math.Max(s.DownpipeCm2PerM2, 0.01);
            int nNeed = Math.Max(1, Math.Max((int)Math.Ceiling(run.Area / aPerDp - 1e-9), (int)Math.Ceiling(run.Length / s.MaxDownpipeSpacing - 1e-9)));
            var cap = Hydraulics.GutterCapacity(g, s.SlopePct);
            var mine = picks.Where(x => x.Run == run).OrderBy(x => x.T).ToList();
            // posições ao longo do trecho: as clicadas ou, sem clique, distribuídas
            var ts = new List<double>();
            int n;
            if (mine.Count > 0)
            {
                foreach (var pk in mine)
                {
                    var t = run.Closed ? pk.T : Math.Clamp(pk.T, Math.Min(0.10, run.Length / 2), Math.Max(run.Length - 0.10, run.Length / 2));
                    if (!ts.Any(x => Math.Abs(x - t) < 0.25)) ts.Add(t);
                }
                ts.Sort();
                n = ts.Count;
                if (n < nNeed)
                    r.Issues.Add(Issue.Warn("CONDUTORES_INSUFICIENTES", $"Trecho {runIdx}: {n} condutor(es) indicado(s); a área de contribuição ({run.Area:0.0} m²) e o espaçamento pedem {nNeed}.",
                        "Indique mais pontos de descida ou escolha um condutor maior."));
            }
            else
            {
                n = nNeed;
                double QsegAuto() => Q / (2.0 * n);
                if (QsegAuto() > cap && s.AutoAdjust)
                {
                    int n0 = n;
                    while (QsegAuto() > cap && n < 200) n++;
                    if (n > n0) r.Issues.Add(Issue.Info("CONDUTORES_AJUSTADOS", $"Trecho {runIdx}: condutores aumentados de {n0} para {n} para a calha comportar a vazão."));
                }
                for (int k = 0; k < n; k++) ts.Add((k + 0.5) * run.Length / n);
            }
            var highs = new List<double>();
            if (!run.Closed) highs.Add(0);
            for (int k = 0; k + 1 < n; k++) highs.Add((ts[k] + ts[k + 1]) / 2);
            if (!run.Closed) highs.Add(run.Length);
            else { highs.Add((ts[^1] + ts[0] + run.Length) / 2 % run.Length); }
            // vazão do maior trecho de calha que escoa para um mesmo bocal (de um divisor de águas até o bocal)
            double longest = 0;
            for (int k = 0; k + 1 < n; k++) longest = Math.Max(longest, (ts[k + 1] - ts[k]) / 2);
            if (run.Closed) longest = Math.Max(longest, (ts[0] + run.Length - ts[^1]) / 2);
            else longest = Math.Max(longest, Math.Max(ts[0], run.Length - ts[^1]));
            var Qmax = Q * Math.Max(longest, 1e-6) / Math.Max(run.Length, 1e-6);
            if (Qmax > cap)
                r.Issues.Add(Issue.Error("CALHA_CAPACIDADE", $"Trecho {runIdx}: vazão {Qmax:0} L/min acima da capacidade da calha ({cap:0} L/min).",
                    mine.Count > 0 ? "Indique mais condutores, escolha uma calha maior ou aumente a declividade." : "Escolha uma calha maior ou aumente a declividade.", BiggerGutter(cat, g, s, Qmax)));
            r.Summary[$"Trecho {runIdx}"] = $"{run.Length:0.00} m · {run.Area:0.0} m² · {Q:0} L/min · {n} condutor(es)";

            var corners = CornerParams(run).Where(t => t > 1e-6 && t < run.Length - 1e-6).ToList();
            var breaks = ts.Concat(highs).Concat(corners).Select(t => Math.Clamp(t, 0, run.Length)).Distinct().OrderBy(t => t).ToList();
            if (breaks.Count == 0 || breaks[0] > 1e-6) breaks.Insert(0, 0);
            if (breaks[^1] < run.Length - 1e-6) breaks.Add(run.Length);

            double zTop = run.Pts.Max(p => p.Z) - s.GutterDrop;
            double ZAt(double t)
            {
                double best = double.MaxValue;
                foreach (var h in highs)
                {
                    var d = Math.Abs(t - h);
                    if (run.Closed) d = Math.Min(d, run.Length - d);
                    best = Math.Min(best, d);
                }
                return zTop - s.SlopePct / 100 * best;
            }
            bool IsCorner(double t) => corners.Any(c => Math.Abs(c - t) < 1e-6) || (run.Closed && (t < 1e-6 || t > run.Length - 1e-6));
            Vec3 DirAt(double t) { var (a, _) = PointAt(m, run, Math.Max(t - 0.01, 0)); var (b, _) = PointAt(m, run, Math.Min(t + 0.01, run.Length)); return (b - a).Horizontal.Normalize(); }
            Vec3 DirBefore(double t) { var (a, _) = PointAt(m, run, t - 0.02); var (b, _) = PointAt(m, run, t - 0.005); return (b - a).Horizontal.Normalize(); }
            Vec3 DirAfter(double t) { var (a, _) = PointAt(m, run, t + 0.005); var (b, _) = PointAt(m, run, t + 0.02); return (b - a).Horizontal.Normalize(); }

            // ---- calha: segmentos retos com caimento, esquadria nos cantos ----
            var parts = new List<GenElement>();
            for (int i = 0; i + 1 < breaks.Count; i++)
            {
                var ta = breaks[i]; var tb = breaks[i + 1];
                if (tb - ta < 0.005) continue;
                var (pa, _) = PointAt(m, run, ta + 1e-7);
                var (pb, _) = PointAt(m, run, tb - 1e-7);
                var (_, outM) = PointAt(m, run, (ta + tb) / 2);
                var A3 = pa.WithZ(ZAt(ta)); var B3 = pb.WithZ(ZAt(tb));
                // nos cantos o sólido é estendido e aparado pelo plano bissetor (esquadria) na criação da geometria
                var A0 = A3; var B0 = B3;
                var cuts = new List<CutPlane>();
                if (IsCorner(ta))
                {
                    var nrm = (DirBefore(ta < 1e-6 ? run.Length : ta) + DirAfter(ta)).Normalize();
                    if (!nrm.IsZero()) cuts.Add(new CutPlane { Point = A0, Normal = nrm });
                }
                if (IsCorner(tb))
                {
                    var nrm = (DirBefore(tb) + DirAfter(tb > run.Length - 1e-6 ? 0 : tb)).Normalize();
                    if (!nrm.IsZero()) cuts.Add(new CutPlane { Point = B0, Normal = -nrm });
                }
                var (sa, sb) = OrientForSide(A3, B3, Vec3.UnitZ, outM);
                var seg = Gen.Bar($"S{i + 1}", Cat.Calha, "Calha", g.Name, sa, sb, Vec3.UnitZ, new List<List<Vec2>> { section }, gMat);
                seg.Cuts = cuts;
                parts.Add(seg);
            }
            // contrarufo: chapa embutida na platibanda cobrindo a aba de encosto da calha
            if (g.Shape == GutterShape.Platibanda && s.Counterflashing)
            {
                double hf = Math.Max(g.WallFlangeM, 0.05), w = g.WidthM, zMin = breaks.Min(ZAt);
                var line = new List<Vec2> { new(w + 0.025, hf + 0.06), new(w + 0.002, hf + 0.06), new(w + 0.002, hf - 0.05 - (zTop - zMin)), new(w - 0.012, hf - 0.065 - (zTop - zMin)) };
                var prof = Sections.Thicken(line, 0.0012, +1);
                for (int i = 0; i + 1 < breaks.Count; i++)
                {
                    var ta = breaks[i]; var tb = breaks[i + 1];
                    if (tb - ta < 0.005) continue;
                    var (pa, _) = PointAt(m, run, ta + 1e-7);
                    var (pb, _) = PointAt(m, run, tb - 1e-7);
                    var (_, outM) = PointAt(m, run, (ta + tb) / 2);
                    var (sa, sb) = OrientForSide(pa.WithZ(zTop), pb.WithZ(zTop), Vec3.UnitZ, outM);
                    var cf = Gen.Bar($"R{i + 1}", Cat.Calha, "Contrarufo", "Contrarufo", sa, sb, Vec3.UnitZ, new List<List<Vec2>> { prof }, "Roofix Aço galvanizado");
                    cf.Cuts = parts.OfType<GenElement>().FirstOrDefault(x => x.Key == $"S{i + 1}")?.Cuts?.Select(c => new CutPlane { Point = c.Point.WithZ(zTop), Normal = c.Normal }).ToList();
                    parts.Add(cf);
                }
                r.Item("Rufos", "Contrarufo", "m", run.Length * 1.05, "Contrarufo", "Rufo");
            }
            // emendas (luvas) das barras de calha de PVC, a cada 3 m
            if (pvc)
            {
                var band = Sections.Thicken(Sections.GutterLine(g, s.Detail), 0.0025, -1);
                for (double t = 3.0; t < run.Length - 0.2; t += 3.0)
                {
                    var (p, outward) = PointAt(m, run, t);
                    var d = DirAt(t);
                    var c = p.WithZ(ZAt(t));
                    var (ea, eb) = OrientForSide(c - d * 0.05, c + d * 0.05, Vec3.UnitZ, outward);
                    parts.Add(Gen.Bar($"E{++joints}", Cat.Calha, "Emenda de calha", "Emenda", ea, eb, Vec3.UnitZ, new List<List<Vec2>> { band }, gMat));
                }
            }
            // cabeceiras nas pontas
            if (!run.Closed)
                foreach (var t in new[] { 0.0, run.Length })
                {
                    var (p, outw) = PointAt(m, run, t);
                    var d = DirAt(t) * (t < 1e-6 ? -1 : 1); // para fora da calha
                    var c0 = p.WithZ(ZAt(t)) - d * 0.001; var c1 = c0 + d * Math.Max(g.ThicknessM * 2, 0.002);
                    var (ca, cb) = OrientForSide(c0, c1, Vec3.UnitZ, outw);
                    parts.Add(Gen.Bar($"C{t:0}", Cat.Calha, "Cabeceira de calha", "Cabeceira", ca, cb, Vec3.UnitZ, new List<List<Vec2>> { capFill }, gMat));
                    caps++;
                }
            // bocais
            foreach (var t in ts)
            {
                var (p, outward) = PointAt(m, run, t);
                var c = (p + outward * (g.WidthM / 2)).WithZ(ZAt(t) - g.DepthM);
                var bocal = Gen.Bar($"B{dpCount + 1}", Cat.Calha, "Bocal de saída", "Bocal", c + Vec3.UnitZ * 0.01, c - Vec3.UnitZ * 0.07, -outward.Horizontal.Normalize(),
                    new List<List<Vec2>> { PipeProfile(dp, 0.004, s.Detail) }, gMat);
                parts.Add(bocal);
            }
            if (parts.Count > 0)
            {
                var gel = new GenElement
                {
                    Key = $"CALHA-{runIdx}", Category = Cat.Calha, Role = "Calha", Name = $"Calha {runIdx} · {g.Name} · {run.Length:0.00} m", Kind = ShapeKind.Composite,
                    Parts = parts, MaterialName = gMat, Start = run.Pts[0], End = run.Pts[^1], LengthM = run.Length, Stage = 7, Group = runIdx, Color = g.Color
                };
                gel.Data["Calha"] = g.Name;
                gel.Data["Desenvolvimento"] = $"{Sections.Developed(g) * 100:0} cm";
                gel.Data["Capacidade"] = $"{cap:0} L/min";
                r.Add(gel);
            }
            gutterLen += run.Length;

            // ---- condutores ----
            foreach (var t in ts)
            {
                var (p, outward) = PointAt(m, run, t);
                var top = (p + outward * (g.WidthM / 2)).WithZ(ZAt(t) - g.DepthM - 0.07);
                if (top.Z - bottomZ < 0.2) { r.Issues.Add(Issue.Warn("CONDUTOR_CURTO", "Condutor com menos de 20 cm: confira a cota de chegada.")); continue; }
                var inward = -outward.Horizontal.Normalize();
                var pick = mine.FirstOrDefault(x => Math.Abs(x.T - t) < 0.3);
                // face da parede: a clicada (clique abaixo do beiral) ou a dos apoios lidos do Revit
                double face = pick != null && !double.IsNaN(pick.WallFace) ? pick.WallFace + g.WidthM / 2 : WallDistance(m, top, inward, s.Overhang, g.WidthM);
                double offset = face - dp.Across / 2 - s.WallGap;
                bool built = g.Shape is GutterShape.Platibanda or GutterShape.Alvenaria;
                bool toWall = s.DownpipeToWall && !built && offset > 0.04;
                var el = BuildDownpipe($"COND-{runIdx}-{++dpCount}", top, inward, offset, toWall, bottomZ, dp, s, dpMat, dpColor, fit);
                el.Group = runIdx;
                r.Add(el);
                dpLen += el.LengthM;
                dpPositions.Add(top);
            }
            // ---- suportes ----
            var spacing = pvc ? Math.Min(s.SupportSpacing, 0.60) : s.SupportSpacing; // PVC: até 60 cm, o primeiro a 30 cm da ponta
            double end0 = run.Closed ? 0 : Math.Min(0.30, run.Length / 2);
            int ns = run.Closed ? Math.Max(1, (int)Math.Ceiling(run.Length / spacing)) : Math.Max(2, (int)Math.Ceiling((run.Length - 2 * end0) / spacing) + 1);
            supports += g.Shape is GutterShape.Alvenaria ? 0 : ns;
            if (brackets)
            {
                var sparts = new List<GenElement>();
                var bsec = Sections.Thicken(bracketLine, 0.003, -1);
                for (int k = 0; k < ns; k++)
                {
                    var t = run.Closed ? k * run.Length / ns : end0 + k * (run.Length - 2 * end0) / Math.Max(ns - 1, 1);
                    var (p, outward) = PointAt(m, run, t);
                    var d = DirAt(t);
                    var c = p.WithZ(ZAt(t) - g.ThicknessM);
                    var (ba, bb) = OrientForSide(c - d * 0.0125, c + d * 0.0125, Vec3.UnitZ, outward);
                    sparts.Add(Gen.Bar($"U{k + 1}", Cat.Calha, "Suporte de calha", "Suporte", ba, bb, Vec3.UnitZ, new List<List<Vec2>> { bsec }, "Roofix Aço galvanizado"));
                }
                if (sparts.Count > 0)
                    r.Add(new GenElement
                    {
                        Key = $"CALHA-SUP-{runIdx}", Category = Cat.Calha, Role = "Suporte de calha", Name = $"Suportes da calha {runIdx} ({sparts.Count} un)",
                        Kind = ShapeKind.Composite, Parts = sparts, MaterialName = "Roofix Aço galvanizado", Start = run.Pts[0], End = run.Pts[^1], Stage = 7, Group = runIdx
                    });
            }
            if (s.GutterGuard) guard += run.Length;
            if (g.WidthM >= s.TieRodMinWidth && g.Shape != GutterShape.Alvenaria) tieRods += (int)Math.Ceiling(run.Length / 1.0);
            if (s.Overflow && g.Shape is GutterShape.Platibanda or GutterShape.Alvenaria) overflows++;
        }

        var dev = Sections.Developed(g);
        r.Item("Calhas", g.Name, "m", gutterLen * 1.05, g0.Name, "Calha");
        if (g.Shape != GutterShape.Alvenaria) r.Item("Calhas", $"Chapa da calha (desenvolvimento {dev * 100:0} cm)", "m²", gutterLen * 1.05 * dev);
        else
        {
            r.Item("Calhas", "Concreto da calha", "m³", gutterLen * ((g.WidthM + 2 * g.ThicknessM) * (g.DepthM + g.ThicknessM) - g.WidthM * g.DepthM));
            r.Item("Calhas", "Impermeabilização da calha", "m²", gutterLen * (g.WidthM + 2 * g.DepthM) * 1.15, "Manta asfáltica 4mm", "Impermeabilização");
        }
        r.Item("Calhas", "Suporte de calha", "un", supports);
        r.Item("Calhas", "Cabeceira de calha", "un", caps);
        r.Item("Calhas", "Tela de proteção de calha", "m", guard);
        r.Item("Calhas", "Tirante de calha", "un", tieRods);
        r.Item("Calhas", "Extravasor", "un", overflows);
        r.Item("Condutores", dp.Name, "m", dpLen * 1.05, dp.Name, "Condutor");
        r.Item("Calhas", "Emenda de calha", "un", joints);
        r.Item("Condutores", "Bocal de saída", "un", dpCount);
        r.Item("Condutores", "Curva 45° de condutor", "un", fit.Curva45);
        r.Item("Condutores", "Joelho 60° de condutor", "un", fit.Joelho60);
        r.Item("Condutores", "Joelho 90° de condutor", "un", fit.Joelho90);
        r.Item("Condutores", "Luva de condutor", "un", fit.Luvas);
        r.Item("Condutores", "Braçadeira de condutor", "un", fit.Bracadeiras);
        r.Item("Condutores", "Caixa de areia", "un", fit.Caixas);

        // rufos e acabamentos
        if (s.Flashings)
        {
            int k = 0;
            double len = 0;
            foreach (var e in m.Edges.Where(e => e.Type is EdgeType.Empena or EdgeType.Encontro))
            {
                len += e.Length;
                if (!s.ModelFlashings) continue;
                var p = m.Plane(e.PlaneIds[0]);
                var outward = RoofGeometryHelpers.OutwardOf(m, e);
                var (a, b) = OrientForSide(e.A, e.B, p.Normal, outward);
                var w = s.FlashingWidth / 2; const double t = 0.002;
                var leg = e.Type == EdgeType.Empena ? -0.08 : 0.15;
                var prof = new List<List<Vec2>>
                {
                    leg < 0
                        ? new() { new(-w, 0), new(0, 0), new(0, leg), new(t, leg), new(t, t), new(-w, t) }
                        : new() { new(-w, 0), new(t, 0), new(t, leg), new(0, leg), new(0, t), new(-w, t) }
                };
                var el = Gen.Bar($"RUFO-{++k}", Cat.Rufo, "Rufo", e.Type == EdgeType.Empena ? "Rufo de empena" : "Rufo de encontro", a, b, p.Normal, prof, "Roofix Aço galvanizado");
                el.Stage = 7;
                r.Add(el);
            }
            r.Item("Rufos", "Rufo", "m", len * 1.05, "Rufo", "Rufo");
        }
        if (s.DripEdge) r.Item("Acabamentos", "Pingadeira", "m", m.LengthOf(EdgeType.Beiral) * 1.05, "Pingadeira", "Rufo");

        r.Summary["Calha"] = g.Name;
        r.Summary["Calhas"] = $"{gutterLen:0.00} m ({runs.Count} trecho(s))";
        r.Summary["Condutores"] = $"{dpCount} un · {dpLen:0.0} m · {dp.Name}" + (picks.Count > 0 ? " (posições indicadas)" : "");
        r.Summary["Capacidade da calha"] = $"{Hydraulics.GutterCapacity(g, s.SlopePct):0} L/min";
        Marks.Assign(r.Elements);
        return r;
    }

    // ------------------------------------------------------------------ condutores

    sealed class Pick { public Run Run; public double T; public double WallFace = double.NaN; }

    const string Steel = "#A9AEB4";

    sealed class FittingCount { public int Curva45, Joelho60, Joelho90, Luvas, Bracadeiras, Caixas; }

    /// <summary>
    /// Associa cada ponto indicado ao trecho de calha mais próximo (em planta). Clique abaixo do beiral, para dentro da linha do beiral,
    /// é tomado como a face da parede onde o condutor desce.
    /// </summary>
    static List<Pick> MatchDownpipes(RoofModel m, List<Run> runs, IReadOnlyList<Vec3> pts, GutterSpec g, List<Issue> issues)
    {
        var l = new List<Pick>();
        if (pts == null) return l;
        foreach (var pt in pts)
        {
            Pick best = null; double bd = 2.5;
            foreach (var run in runs)
            {
                int ns = run.Closed ? run.Pts.Count : run.Pts.Count - 1;
                double acc = 0;
                for (int i = 0; i < ns; i++)
                {
                    var a = run.Pts[i]; var b = run.Pts[(i + 1) % run.Pts.Count];
                    var ab = (b - a).Horizontal; var len = ab.Length;
                    if (len < 1e-9) continue;
                    var f = Math.Clamp((pt - a).Horizontal.Dot(ab) / (len * len), 0, 1);
                    var q = a + (b - a) * f;
                    var d = (pt - q).Horizontal.Length;
                    if (d < bd)
                    {
                        bd = d;
                        var outward = RoofGeometryHelpers.OutwardOf(m, run.Edges[Math.Min(i, run.Edges.Count - 1)]).Horizontal.Normalize();
                        var inside = -(pt - q).Horizontal.Dot(outward);
                        best = new Pick { Run = run, T = acc + f * len, WallFace = inside > 0.05 && pt.Z < q.Z - 0.15 ? inside : double.NaN };
                    }
                    acc += len;
                }
            }
            if (best == null) issues.Add(Issue.Warn("CONDUTOR_PONTO", $"O ponto ({pt.X:0.00}; {pt.Y:0.00}) está longe de qualquer calha: condutor ignorado.", "Clique sobre a calha, o beiral ou a parede logo abaixo."));
            else l.Add(best);
        }
        return l;
    }

    /// <summary>Seção do condutor (redonda ou retangular de cantos arredondados), com folga opcional. Y = perpendicular à parede.</summary>
    static List<Vec2> PipeProfile(DownpipeSpec dp, double outset, DetailLevel d)
    {
        if (dp.IsRound) return Mesh.Circle(dp.DiameterM / 2 + outset, d switch { DetailLevel.Leve => 10, DetailLevel.Alto => 28, _ => 16 });
        double hx = dp.DiameterM / 2 + outset, hy = dp.DepthM / 2 + outset, rc = Math.Min(0.006 + outset, Math.Min(hx, hy) * 0.4);
        int k = d == DetailLevel.Leve ? 1 : 3;
        var l = new List<Vec2>();
        void Corner(double cx, double cy, double a0)
        {
            for (int i = 0; i <= k; i++) { var a = a0 + Math.PI / 2 * i / k; l.Add(new Vec2(cx + rc * Math.Cos(a), cy + rc * Math.Sin(a))); }
        }
        Corner(hx - rc, hy - rc, 0); Corner(-hx + rc, hy - rc, Math.PI / 2); Corner(-hx + rc, -hy + rc, Math.PI); Corner(hx - rc, -hy + rc, 1.5 * Math.PI);
        return l;
    }

    /// <summary>
    /// Condutor completo: saída do bocal, desvio até a parede com duas conexões (curva 45°, joelho 60° ou joelho 90°), descida junto à parede
    /// com luvas e braçadeiras, e o pé (curva de saída, joelho até a caixa de areia, caixa sob o condutor ou livre).
    /// </summary>
    static GenElement BuildDownpipe(string key, Vec3 top, Vec3 inward, double offset, bool toWall, double bottomZ, DownpipeSpec dp, DrainageSettings s,
        string mat, string color, FittingCount fit)
    {
        var parts = new List<GenElement>();
        var D = Math.Max(dp.DiameterM, dp.Across);
        var prof = PipeProfile(dp, 0, s.Detail);
        var sock = PipeProfile(dp, 0.003, s.Detail);
        var up = Vec3.UnitZ;
        var path = new List<Vec3> { top };
        var bends = new List<(int Index, double Radius, string Kind)>();
        double theta = s.Bend switch { DownpipeBend.Curva45 => 45, DownpipeBend.Joelho90 => 90, _ => 60 } * Math.PI / 180;
        string bendName = s.Bend switch { DownpipeBend.Curva45 => "Curva 45°", DownpipeBend.Joelho90 => "Joelho 90°", _ => "Joelho 60°" };
        double bendR = s.Bend == DownpipeBend.Curva45 ? 1.2 * D : 0.7 * D;
        if (toWall)
        {
            var p1 = top - up * 0.06;
            var drop = s.Bend == DownpipeBend.Joelho90 ? offset * 0.01 : offset / Math.Tan(theta);
            var p2 = p1 + inward * offset - up * drop;
            if (p2.Z - bottomZ > 0.6)
            {
                path.Add(p1); bends.Add((path.Count - 1, bendR, bendName));
                path.Add(p2); bends.Add((path.Count - 1, bendR, bendName));
                if (s.Bend == DownpipeBend.Curva45) fit.Curva45 += 2; else if (s.Bend == DownpipeBend.Joelho90) fit.Joelho90 += 2; else fit.Joelho60 += 2;
            }
            else toWall = false;
        }
        var axis = path[^1];
        var away = -inward; // para fora da parede
        Vec3 caixa = Vec3.Zero; bool hasCaixa = false;
        switch (s.Foot)
        {
            case DownpipeFoot.CurvaDeSaida:
            {
                var p3 = axis.WithZ(bottomZ + 0.12 + 1.2 * D);
                path.Add(p3); bends.Add((path.Count - 1, 1.2 * D, "Curva de saída 45°"));
                path.Add(p3 + (away - up).Normalize() * (0.12 + D));
                fit.Curva45++;
                break;
            }
            case DownpipeFoot.JoelhoParaCaixa:
            {
                var p3 = axis.WithZ(bottomZ - 0.30);
                path.Add(p3); bends.Add((path.Count - 1, 0.7 * D, "Joelho 90°"));
                path.Add(p3 + away * 0.32);
                caixa = axis.WithZ(bottomZ) + away * 0.52; hasCaixa = true;
                fit.Joelho90++; fit.Caixas++;
                break;
            }
            case DownpipeFoot.CaixaDeAreia:
                path.Add(axis.WithZ(bottomZ - 0.10));
                // a face da caixa encosta na parede; o condutor entra junto a ela
                caixa = axis.WithZ(bottomZ) + away * (0.25 - dp.Across / 2 - s.WallGap); hasCaixa = true; fit.Caixas++;
                break;
            default:
                path.Add(axis.WithZ(bottomZ + 0.02));
                break;
        }
        // trecho vertical junto à parede (do fim do desvio até o pé)
        var vTop = axis; var vBot = path[toWall ? 3 : 1];
        var smooth = Fillet(path, bends, s.Detail, out var sockets);
        var pipe = new GenElement
        {
            Key = "TUBO", Category = Cat.Condutor, Role = "Condutor", Name = dp.Name, Kind = ShapeKind.Sweep, Path = smooth, Up = inward,
            CustomProfile = new List<List<Vec2>> { prof }, MaterialName = mat, Color = color
        };
        parts.Add(pipe);
        // bolsas das conexões (as pontas de cada curva/joelho)
        int k = 0;
        foreach (var (pt, dir) in sockets)
            parts.Add(Gen.Bar($"K{++k}", Cat.Condutor, "Conexão de condutor", "Conexão", pt - dir * 0.03, pt + dir * 0.005, inward, new List<List<Vec2>> { sock }, mat));
        foreach (var p in parts.Where(x => x.Role == "Conexão de condutor")) p.Color = color;
        // luvas de emenda das barras no trecho vertical
        var vLen = vTop.Z - vBot.Z;
        for (double z = vTop.Z - s.PipeLength; z > vBot.Z + 0.3; z -= s.PipeLength)
        {
            var c = vTop.WithZ(z);
            parts.Add(Gen.Bar($"L{++fit.Luvas}", Cat.Condutor, "Luva de condutor", "Luva", c + up * 0.04, c - up * 0.04, inward, new List<List<Vec2>> { sock }, mat));
            parts[^1].Color = color;
        }
        // braçadeiras: anel + chapa de fixação na parede, até ClampSpacing entre si
        if (vLen > 0.3)
        {
            int nb = Math.Max(2, (int)Math.Ceiling((vLen - 0.5) / Math.Max(s.ClampSpacing, 0.3)) + 1);
            var ring = PipeProfile(dp, 0.0025, s.Detail);
            for (int i = 0; i < nb; i++)
            {
                var z = vTop.Z - 0.25 - i * (vLen - 0.5) / Math.Max(nb - 1, 1);
                var c = vTop.WithZ(z);
                parts.Add(Gen.Bar($"A{i + 1}", Cat.Condutor, "Braçadeira", "Braçadeira", c + up * 0.012, c - up * 0.012, inward, new List<List<Vec2>> { ring }, "Roofix Aço galvanizado"));
                parts[^1].Color = Steel;
                if (toWall || s.WallGap > 0)
                {
                    var gap = s.WallGap;
                    var bc = c + inward * (dp.Across / 2 + gap / 2 + 0.001);
                    parts.Add(Gen.Box($"AF{i + 1}", Cat.Condutor, "Braçadeira", "Braçadeira", bc, inward, inward.Cross(up).Normalize(), gap + 0.004, 0.025, 0.024, "Roofix Aço galvanizado"));
                    parts[^1].Color = Steel;
                    var plate = c + inward * (dp.Across / 2 + gap + 0.0015);
                    parts.Add(Gen.Box($"AP{i + 1}", Cat.Condutor, "Braçadeira", "Braçadeira", plate, inward, inward.Cross(up).Normalize(), 0.003, Math.Max(D, 0.06) + 0.04, 0.03, "Roofix Aço galvanizado"));
                    parts[^1].Color = Steel;
                }
                fit.Bracadeiras++;
            }
        }
        if (hasCaixa)
        {
            // caixa de areia de concreto com grelha, topo no nível do terreno
            var side = inward.Cross(up).Normalize();
            parts.Add(Gen.Box("CX", Cat.Condutor, "Caixa de areia", "Caixa de areia 40×40", caixa - up * 0.235, inward, side, 0.50, 0.50, 0.50, "Roofix Concreto"));
            parts[^1].Color = "#9C9A96";
            parts.Add(Gen.Box("CXG", Cat.Condutor, "Caixa de areia", "Grelha", caixa + up * 0.0225, inward, side, 0.40, 0.40, 0.015, "Roofix Aço galvanizado"));
            parts[^1].Color = "#6E7276";
        }
        double len = 0;
        for (int i = 0; i + 1 < path.Count; i++) len += path[i].DistanceTo(path[i + 1]);
        return new GenElement
        {
            Key = key, Category = Cat.Condutor, Role = "Condutor", Name = $"{dp.Name} · {len:0.00} m", Kind = ShapeKind.Composite,
            Parts = parts, MaterialName = mat, Color = color, Start = path[^1], End = path[0], LengthM = len, Stage = 7
        };
    }

    /// <summary>Arredonda os vértices indicados da polilinha (curvas e joelhos) e devolve as pontas de cada conexão (para as bolsas).</summary>
    static List<Vec3> Fillet(List<Vec3> path, List<(int Index, double Radius, string Kind)> bends, DetailLevel d, out List<(Vec3 P, Vec3 Dir)> sockets)
    {
        sockets = new();
        var res = new List<Vec3> { path[0] };
        for (int i = 1; i + 1 < path.Count; i++)
        {
            var v = path[i];
            var b = bends.FirstOrDefault(x => x.Index == i);
            var a = (v - path[i - 1]).Normalize(); var c = (path[i + 1] - v).Normalize();
            var cos = Math.Clamp(a.Dot(c), -1, 1);
            var phi = Math.Acos(cos); // ângulo de desvio
            if (b.Kind == null || phi < 1e-3) { res.Add(v); continue; }
            var tl = Math.Min(b.Radius * Math.Tan(phi / 2), 0.45 * Math.Min(v.DistanceTo(path[i - 1]), v.DistanceTo(path[i + 1])));
            var R = tl / Math.Tan(phi / 2);
            var S = v - a * tl; var E = v + c * tl;
            var nrm = (c - a * cos).Normalize();
            var C = S + nrm * R;
            var ax = a.Cross(c).Normalize();
            int k = Math.Max(2, (int)Math.Ceiling(phi / (d == DetailLevel.Leve ? 0.5 : d == DetailLevel.Alto ? 0.15 : 0.3)));
            for (int j = 0; j <= k; j++)
            {
                var ang = phi * j / k;
                var r0 = S - C;
                // Rodrigues: gira r0 em torno de ax
                var rot = r0 * Math.Cos(ang) + ax.Cross(r0) * Math.Sin(ang) + ax * ax.Dot(r0) * (1 - Math.Cos(ang));
                res.Add(C + rot);
            }
            sockets.Add((S, a));
            sockets.Add((E, -c));
        }
        res.Add(path[^1]);
        return res;
    }

    static string BiggerGutter(Catalog.Catalog cat, GutterSpec g, DrainageSettings s, double need)
    {
        var b = cat.Gutters.Where(x => x.Name != g.Name && Hydraulics.GutterCapacity(x, s.SlopePct) >= need)
            .OrderBy(x => x.WidthM * x.DepthM).FirstOrDefault();
        return b == null ? null : $"set:Drainage.Gutter={b.Name}";
    }

    static string MaterialFor(string m) => m switch
    {
        "PVC" => "Roofix PVC",
        "Alumínio" => "Roofix Alumínio",
        "Cobre" => "Roofix Cobre",
        "Concreto" => "Roofix Concreto",
        _ => "Roofix Aço galvanizado"
    };

    /// <summary>Distância horizontal do bocal até a face da parede mais próxima (apoios lidos do Revit) ou, sem apoios, beiral + meia calha.</summary>
    static double WallDistance(RoofModel m, Vec3 from, Vec3 inward, double overhang, double gutterWidth)
    {
        double best = double.MaxValue;
        var o = from.XY; var d = inward.XY.Normalize();
        foreach (var sp in m.Supports)
        {
            var a = sp.A; var b = sp.B;
            var e = b - a;
            var den = d.Cross(e);
            if (Math.Abs(den) < 1e-9) continue;
            var t = (a - o).Cross(e) / den;
            var u = (a - o).Cross(d) / den;
            if (t <= 0 || u < -0.01 || u > 1.01) continue;
            best = Math.Min(best, t - sp.Width / 2);
        }
        if (best < double.MaxValue && best < 3) return best;
        return Math.Max(overhang, 0) + gutterWidth / 2;
    }

    /// <summary>Ordena A/B para que Side (eixo × Up) aponte para fora.</summary>
    static (Vec3, Vec3) OrientForSide(Vec3 a, Vec3 b, Vec3 up, Vec3 outward)
    {
        var side = Gen.SideFor(b - a, up);
        return side.Dot(outward) >= 0 ? (a, b) : (b, a);
    }

    static List<Run> BuildRuns(List<RoofEdge> eaves)
    {
        var runs = new List<Run>();
        var left = new List<RoofEdge>(eaves);
        while (left.Count > 0)
        {
            var e0 = left[0]; left.RemoveAt(0);
            var chain = new LinkedList<(Vec3 A, Vec3 B, RoofEdge E)>();
            chain.AddFirst((e0.A, e0.B, e0));
            bool grown = true;
            while (grown)
            {
                grown = false;
                for (int i = 0; i < left.Count; i++)
                {
                    var e = left[i];
                    if (Math.Abs(e.A.Z - chain.First.Value.A.Z) > 0.02) continue;
                    var head = chain.First.Value.A; var tail = chain.Last.Value.B;
                    if (e.B.DistanceTo(tail) < 1e-3 || e.A.DistanceTo(tail) < 1e-3)
                    {
                        var (a, b) = e.A.DistanceTo(tail) < 1e-3 ? (e.A, e.B) : (e.B, e.A);
                        chain.AddLast((a, b, e)); left.RemoveAt(i); grown = true; break;
                    }
                    if (e.B.DistanceTo(head) < 1e-3 || e.A.DistanceTo(head) < 1e-3)
                    {
                        var (a, b) = e.B.DistanceTo(head) < 1e-3 ? (e.A, e.B) : (e.B, e.A);
                        chain.AddFirst((a, b, e)); left.RemoveAt(i); grown = true; break;
                    }
                }
            }
            var run = new Run();
            run.Pts.Add(chain.First.Value.A);
            foreach (var c in chain) { run.Pts.Add(c.B); run.Edges.Add(c.E); run.Length += c.A.DistanceTo(c.B); }
            run.Closed = run.Pts.Count > 2 && run.Pts[0].DistanceTo(run.Pts[^1]) < 1e-3;
            if (run.Closed) run.Pts.RemoveAt(run.Pts.Count - 1);
            runs.Add(run);
        }
        return runs;
    }

    static IEnumerable<double> CornerParams(Run run)
    {
        double acc = 0;
        int n = run.Closed ? run.Pts.Count : run.Pts.Count - 1;
        for (int i = 0; i < n; i++)
        {
            acc += run.Pts[i].DistanceTo(run.Pts[(i + 1) % run.Pts.Count]);
            yield return acc;
        }
    }

    /// <summary>Ponto (na linha do beiral) e direção para fora no parâmetro t.</summary>
    static (Vec3 P, Vec3 Out) PointAt(RoofModel m, Run run, double t)
    {
        int n = run.Closed ? run.Pts.Count : run.Pts.Count - 1;
        double acc = 0;
        t = run.Closed ? ((t % run.Length) + run.Length) % run.Length : Math.Clamp(t, 0, run.Length);
        for (int i = 0; i < n; i++)
        {
            var a = run.Pts[i]; var b = run.Pts[(i + 1) % run.Pts.Count];
            var len = a.DistanceTo(b);
            if (t <= acc + len + 1e-9 || i == n - 1)
            {
                var f = len > 0 ? Math.Clamp((t - acc) / len, 0, 1) : 0;
                var edge = run.Edges[Math.Min(i, run.Edges.Count - 1)];
                var outward = RoofGeometryHelpers.OutwardOf(m, edge);
                return (Vec3.Lerp(a, b, f), outward);
            }
            acc += len;
        }
        return (run.Pts[^1], RoofGeometryHelpers.OutwardOf(m, run.Edges[^1]));
    }
}
