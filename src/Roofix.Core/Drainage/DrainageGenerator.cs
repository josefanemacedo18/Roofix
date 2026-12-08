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

    /// <summary>Capacidade da calha (L/min) com lâmina de 75% da altura.</summary>
    public static double GutterCapacity(GutterSpec g, double slopePct)
    {
        double fill = 0.75;
        double S, P;
        if (g.Shape == GutterShape.Semicircular)
        {
            var R = g.WidthM / 2;
            var h = Math.Min(fill * Math.Min(g.DepthM, R), R);
            var theta = 2 * Math.Acos((R - h) / R);
            S = R * R / 2 * (theta - Math.Sin(theta));
            P = R * theta;
        }
        else
        {
            var h = fill * g.DepthM;
            S = g.WidthM * h;
            P = g.WidthM + 2 * h;
        }
        if (S <= 0 || P <= 0) return 0;
        var rh = S / P;
        var i = slopePct / 100;
        return 60000 * S / g.Manning * Math.Pow(rh, 2.0 / 3) * Math.Sqrt(i);
    }

    public static List<List<Vec2>> GutterProfile(GutterSpec g)
    {
        var t = Math.Max(g.ThicknessM, 0.002);
        var w = g.WidthM; var d = g.DepthM;
        if (g.Shape == GutterShape.Semicircular)
        {
            var R = w / 2; var outer = new List<Vec2>(); var inner = new List<Vec2>();
            int n = 16;
            for (int k = 0; k <= n; k++)
            {
                var a = Math.PI + Math.PI * k / n;
                outer.Add(new Vec2(R * Math.Cos(a), Math.Max(R * Math.Sin(a), -d)));
            }
            for (int k = n; k >= 0; k--)
            {
                var a = Math.PI + Math.PI * k / n;
                inner.Add(new Vec2((R - t) * Math.Cos(a), Math.Max((R - t) * Math.Sin(a), -d + t)));
            }
            var poly = outer.Concat(inner).ToList();
            return new() { Poly2.Clean(poly, 1e-5) };
        }
        return new()
        {
            new() { new(-w / 2, 0), new(-w / 2, -d), new(w / 2, -d), new(w / 2, 0), new(w / 2 - t, 0), new(w / 2 - t, -d + t), new(-w / 2 + t, -d + t), new(-w / 2 + t, 0) }
        };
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

    public static GenResult Generate(RoofModel m, DrainageSettings s, Catalog.Catalog cat)
    {
        var r = new GenResult { Tool = "Drenagem", RoofKey = m.RoofKey };
        var g = cat.Gutter(s.Gutter);
        var dp = cat.Downpipe(s.Downpipe);
        if (g == null || dp == null) { r.Issues.Add(Issue.Error("DRENAGEM_CATALOGO", "Calha ou condutor não encontrados no catálogo.")); return r; }
        double bottomZ = double.IsNaN(s.DownpipeBottom) ? m.GroundElevation : s.DownpipeBottom;

        var eaves = m.EdgesOf(EdgeType.Beiral).Where(e => (s.Sides & RoofGeometryHelpers.SideOf(m.Plane(e.PlaneIds[0]).Downhill)) != 0).ToList();
        if (!eaves.Any())
            r.Issues.Add(Issue.Warn("SEM_CALHA", "Nenhum beiral selecionado para calha.", "Verifique os lados escolhidos ou se o telhado tem beirais."));

        // contribuição por aresta
        var areaOf = new Dictionary<RoofEdge, double>();
        foreach (var p in m.Planes)
        {
            var pe = m.EdgesOf(EdgeType.Beiral).Where(e => e.PlaneIds.Contains(p.Id)).ToList();
            var tot = pe.Sum(e => e.Length);
            if (tot <= 0) continue;
            var A = Hydraulics.ContributionArea(p.ProjectedArea, p.MaxZ - p.MinZ, tot);
            foreach (var e in pe) areaOf[e] = A * e.Length / tot;
        }

        var runs = BuildRuns(eaves);
        int runIdx = 0, dpCount = 0, supports = 0;
        double gutterLen = 0, dpLen = 0, guard = 0;
        int tieRods = 0, overflows = 0;
        var dpPositions = new List<Vec3>();
        foreach (var run in runs)
        {
            runIdx++;
            run.Area = run.Edges.Sum(e => areaOf.TryGetValue(e, out var a) ? a : 0);
            var Q = Hydraulics.Flow(s.RainIntensity, run.Area);
            var aPerDp = dp.SectionCm2 / Math.Max(s.DownpipeCm2PerM2, 0.01);
            int n = Math.Max(1, Math.Max((int)Math.Ceiling(run.Area / aPerDp - 1e-9), (int)Math.Ceiling(run.Length / s.MaxDownpipeSpacing - 1e-9)));
            var cap = Hydraulics.GutterCapacity(g, s.SlopePct);
            double Qseg() => Q / (2.0 * n);
            if (Qseg() > cap)
            {
                if (s.AutoAdjust)
                {
                    int n0 = n;
                    while (Qseg() > cap && n < 200) n++;
                    if (n > n0) r.Issues.Add(Issue.Info("CONDUTORES_AJUSTADOS", $"Trecho {runIdx}: condutores aumentados de {n0} para {n} para a calha comportar a vazão."));
                }
                if (Qseg() > cap)
                    r.Issues.Add(Issue.Error("CALHA_CAPACIDADE", $"Trecho {runIdx}: vazão {Qseg():0} L/min acima da capacidade da calha ({cap:0} L/min).",
                        "Escolha uma calha maior ou aumente a declividade.", BiggerGutter(cat, g, s, Qseg())));
            }
            r.Summary[$"Trecho {runIdx}"] = $"{run.Length:0.00} m · {run.Area:0.0} m² · {Q:0} L/min · {n} condutor(es)";

            // posições ao longo do trecho
            var ts = new List<double>();
            for (int k = 0; k < n; k++) ts.Add(run.Closed ? (k + 0.5) * run.Length / n : (k + 0.5) * run.Length / n);
            var highs = new List<double>();
            if (!run.Closed) highs.Add(0);
            for (int k = 0; k + 1 < n; k++) highs.Add((ts[k] + ts[k + 1]) / 2);
            if (!run.Closed) highs.Add(run.Length);
            else { highs.Add((ts[^1] + ts[0] + run.Length) / 2 % run.Length); }
            var breaks = ts.Concat(highs).Concat(CornerParams(run)).Select(t => Math.Clamp(t, 0, run.Length)).Distinct().OrderBy(t => t).ToList();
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
            var prof = Hydraulics.GutterProfile(g);
            for (int k = 0; k + 1 < breaks.Count; k++)
            {
                var t0 = breaks[k]; var t1 = breaks[k + 1];
                if (t1 - t0 < 0.01) continue;
                var (a, outA) = PointAt(m, run, t0 + 1e-6);
                var (b, outB) = PointAt(m, run, t1 - 1e-6);
                var outward = (outA + outB).Normalize();
                var off = outward * (g.WidthM / 2 - 0.03);
                var A = (a + off).WithZ(ZAt(t0)); var B = (b + off).WithZ(ZAt(t1));
                // orienta para que o perfil fique com o lado aberto para cima
                var el = Gen.Bar($"CALHA-{runIdx}-{k}", Cat.Calha, "Calha", g.Name, A, B, Vec3.UnitZ, prof, MaterialFor(g.Material));
                el.Stage = 7; el.Group = runIdx;
                el.Data["Declividade"] = $"{s.SlopePct:0.0}%";
                r.Add(el);
            }
            gutterLen += run.Length;
            // condutores
            foreach (var t in ts)
            {
                var (p, outward) = PointAt(m, run, t);
                var c = (p + outward * (g.WidthM / 2 - 0.03)).WithZ(ZAt(t) - g.DepthM);
                var bottom = c.WithZ(bottomZ);
                if (c.Z - bottom.Z < 0.2) { r.Issues.Add(Issue.Warn("CONDUTOR_CURTO", "Condutor com menos de 20 cm: confira a cota de chegada.")); continue; }
                var el = Gen.Cyl($"COND-{runIdx}-{++dpCount}", Cat.Condutor, "Condutor", dp.Name, bottom, c, dp.DiameterM / 2, MaterialFor(dp.Material));
                el.Stage = 7; el.Group = runIdx;
                r.Add(el);
                dpLen += c.Z - bottom.Z;
                dpPositions.Add(c);
            }
            // suportes
            int ns = (int)Math.Ceiling(run.Length / s.SupportSpacing) + (run.Closed ? 0 : 1);
            supports += ns;
            if (s.ModelSupports)
                for (int k = 0; k < ns; k++)
                {
                    var t = Math.Min(run.Length, k * run.Length / Math.Max(ns - (run.Closed ? 0 : 1), 1));
                    var (p, outward) = PointAt(m, run, t);
                    var c = (p + outward * (g.WidthM / 2 - 0.03)).WithZ(ZAt(t) - g.DepthM - 0.002);
                    var el = Gen.Box($"CALHA-SUP-{runIdx}-{k}", Cat.Calha, "Suporte de calha", "Suporte de calha", c, outward, Vec3.UnitZ,
                        g.WidthM + 0.06, 0.004, 0.025, "Roofix Aço galvanizado");
                    el.Stage = 7;
                    r.Add(el);
                }
            if (s.GutterGuard) guard += run.Length;
            if (g.WidthM >= s.TieRodMinWidth) tieRods += (int)Math.Ceiling(run.Length / 1.0);
            if (s.Overflow && g.Shape == GutterShape.Caixa) overflows++;
        }

        r.Item("Calhas", g.Name, "m", gutterLen * 1.05, g.Name, "Calha");
        r.Item("Calhas", "Suporte de calha", "un", supports);
        r.Item("Calhas", "Tela de proteção de calha", "m", guard);
        r.Item("Calhas", "Tirante de calha", "un", tieRods);
        r.Item("Calhas", "Extravasor", "un", overflows);
        r.Item("Condutores", dp.Name, "m", dpLen * 1.05, dp.Name, "Condutor");
        r.Item("Condutores", "Bocal de saída", "un", dpCount);
        r.Item("Condutores", "Curva de condutor", "un", dpCount * 2);
        r.Item("Condutores", "Braçadeira de condutor", "un", dpPositions.Sum(p => Math.Ceiling((p.Z - bottomZ) / 2.0) + 1));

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
        var edgesFascia = m.Edges.Where(e => e.Type is EdgeType.Beiral or EdgeType.Empena).ToList();
        if (s.Fascia)
        {
            var fp = cat.Profile(s.FasciaProfile);
            double len = edgesFascia.Sum(e => e.Length);
            r.Item("Acabamentos", "Testeira", "m", len * 1.05, "Testeira", "Testeira");
            if (fp != null)
            {
                int k = 0;
                foreach (var e in edgesFascia)
                {
                    var outward = RoofGeometryHelpers.OutwardOf(m, e);
                    var axis = (e.B - e.A).Normalize();
                    var up = Gen.UpFor(axis, Vec3.UnitZ);
                    var shift = outward * (fp.B / 2) - up * (fp.H / 2) + Vec3.UnitZ * 0;
                    var el = new GenElement
                    {
                        Key = $"TESTEIRA-{++k}", Category = Cat.Acabamento, Role = "Testeira", Name = $"Testeira {fp.Name}", Kind = ShapeKind.Member,
                        Profile = fp.Name, Start = e.A + shift, End = e.B + shift, Up = up, LengthM = e.Length, MaterialName = Structure.FramingGenerator.MaterialName(fp), Stage = 8
                    };
                    r.Add(el);
                }
            }
        }
        if (s.Soffit)
        {
            var inner = RoofGeometryHelpers.InnerFootprint(m, s.Overhang);
            var soffitArea = Math.Max(0, m.FootprintArea - inner.Sum(Poly2.Area));
            r.Item("Acabamentos", "Forro de beiral", "m²", soffitArea * 1.05, "Forro de beiral", "Forro de beiral");
            if (soffitArea > 0.01 && m.Footprint.Count == inner.Count && m.EdgesOf(EdgeType.Beiral).Any())
            {
                var z = m.EdgesOf(EdgeType.Beiral).Min(e => e.A.Z) - (cat.Profile(s.FasciaProfile)?.H ?? 0.15);
                for (int i = 0; i < m.Footprint.Count; i++)
                {
                    var outer = Poly2.EnsureCcw(m.Footprint[i]).Select(v => v.ToVec3(z)).ToList();
                    var hole = inner[i].Select(v => v.ToVec3(z)).ToList();
                    var el = Gen.Slab($"FORRO-BEIRAL-{i}", Cat.Acabamento, "Forro de beiral", "Forro de beiral", outer, -Vec3.UnitZ, 0.01, "Roofix Forro", new() { hole });
                    el.AreaM2 = soffitArea; el.Stage = 8;
                    r.Add(el);
                }
            }
            r.Summary["Forro de beiral"] = $"{soffitArea:0.00} m²";
        }
        if (s.DripEdge) r.Item("Acabamentos", "Pingadeira", "m", m.LengthOf(EdgeType.Beiral) * 1.05, "Pingadeira", "Rufo");

        r.Summary["Calhas"] = $"{gutterLen:0.00} m ({runs.Count} trecho(s))";
        r.Summary["Condutores"] = $"{dpCount} un · {dpLen:0.0} m";
        r.Summary["Capacidade da calha"] = $"{Hydraulics.GutterCapacity(g, s.SlopePct):0} L/min";
        Marks.Assign(r.Elements);
        return r;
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
        _ => "Roofix Aço galvanizado"
    };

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
