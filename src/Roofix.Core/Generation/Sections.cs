using Roofix.Core.Catalog;
using Roofix.Core.Geometry;

namespace Roofix.Core.Generation;

/// <summary>Nível de detalhe da geometria gerada (leveza × realismo).</summary>
public enum DetailLevel { Leve, Normal, Alto }

/// <summary>Seções transversais (telhas, cumeeiras, calhas) e utilitários para chapas.</summary>
public static class Sections
{
    public static int SamplesPerWave(DetailLevel d) => d switch { DetailLevel.Leve => 6, DetailLevel.Alto => 16, _ => 10 };
    public static int ArcSegments(DetailLevel d) => d switch { DetailLevel.Leve => 8, DetailLevel.Alto => 24, _ => 14 };

    /// <summary>
    /// Altura normalizada (0 = apoio, 1 = topo da onda) do perfil da telha na fase p ∈ [0,1) do módulo.
    /// </summary>
    public static double TileShape(TileProfile pr, double p)
    {
        p -= Math.Floor(p);
        static double Bump(double q) => Math.Sin(Math.PI * Math.Clamp(q, 0, 1));
        static double Trap(double q, double ramp) // trapézio suave: 0→1→0
        {
            q = Math.Clamp(q, 0, 1);
            if (q < ramp) return q / ramp;
            if (q > 1 - ramp) return (1 - q) / ramp;
            return 1;
        }
        switch (pr)
        {
            case TileProfile.CapaCanal:
            {
                const double c = 0.58; // canal mais largo, capa mais estreita por cima
                return p < c ? 0.5 - 0.5 * Bump(p / c) : 0.5 + 0.5 * Bump((p - c) / (1 - c));
            }
            case TileProfile.Plan:
            {
                const double c = 0.56;
                return p < c ? 0.5 - 0.5 * Trap(p / c, 0.3) : 0.5 + 0.5 * Trap((p - c) / (1 - c), 0.3);
            }
            case TileProfile.Romana:
            {
                const double c = 0.68; // bandeja levemente côncava + rolo
                return p < c ? 0.15 * (1 - Bump(p / c)) : 0.15 + 0.85 * Bump((p - c) / (1 - c));
            }
            case TileProfile.Portuguesa:
            {
                const double c = 0.55;
                return p < c ? 0.35 * (1 - Bump(p / c)) : 0.35 + 0.65 * Bump((p - c) / (1 - c));
            }
            case TileProfile.Francesa:
            {
                double y = 0.18;
                if (p >= 0.22 && p <= 0.34) y = 0.18 + 0.40 * Bump((p - 0.22) / 0.12);
                else if (p >= 0.52 && p <= 0.60) y = 0.18 * (1 - Bump((p - 0.52) / 0.08));
                else if (p >= 0.84) y = 0.18 + 0.82 * Bump((p - 0.84) / 0.16);
                return y;
            }
            case TileProfile.Americana:
            {
                // "S" assimétrico: canal largo e crista arredondada
                var q = p + 0.10 * Math.Sin(2 * Math.PI * p);
                return 0.5 - 0.5 * Math.Cos(2 * Math.PI * q);
            }
            case TileProfile.DuploS: return 0.5 - 0.5 * Math.Cos(4 * Math.PI * p);
            case TileProfile.Ondulada: return 0.5 - 0.5 * Math.Cos(2 * Math.PI * p);
            case TileProfile.Trapezoidal:
                if (p < 0.56) return 0;
                if (p < 0.68) return (p - 0.56) / 0.12;
                if (p < 0.88) return 1;
                return (1 - p) / 0.12;
            default: return 0;
        }
    }

    /// <summary>Fases de amostragem de um módulo (inclui as quinas dos perfis trapezoidais).</summary>
    public static List<double> PhaseSamples(TileProfile pr, DetailLevel d)
    {
        switch (pr)
        {
            case TileProfile.Trapezoidal: return new() { 0, 0.56, 0.68, 0.88 };
            case TileProfile.Plana:
            case TileProfile.Shingle: return new() { 0 };
            default:
            {
                int n = SamplesPerWave(d);
                if (pr == TileProfile.DuploS) n *= 2;
                return Enumerable.Range(0, n).Select(i => (double)i / n).ToList();
            }
        }
    }

    /// <summary>
    /// Seção fechada da telha entre x0 e x1 (coordenada ao longo do beiral; fase 0 em x = origin).
    /// Y = 0 no apoio. Telhas sanduíche têm face inferior plana.
    /// </summary>
    public static List<Vec2> TileSection(TileSpec t, double x0, double x1, double origin, DetailLevel d)
    {
        var pitch = Math.Max(t.WavePitchM, 0.02);
        var h = Math.Max(t.WaveHeightM, 0);
        var th = Math.Max(t.ThicknessM, 0.0015);
        var phases = PhaseSamples(t.Profile, d);
        var xs = new List<double> { x0 };
        var k0 = Math.Floor((x0 - origin) / pitch);
        for (var k = k0; origin + k * pitch < x1; k++)
            foreach (var ph in phases)
            {
                var x = origin + (k + ph) * pitch;
                if (x > x0 + 1e-6 && x < x1 - 1e-6) xs.Add(x);
            }
        xs.Add(x1);
        double Y(double x) => h * TileShape(t.Profile, (x - origin) / pitch);
        bool sandwich = t.Family == TileFamily.Sanduiche;
        var top = xs.Select(x => new Vec2(x, Y(x) + (sandwich ? 0 : th))).ToList();
        var loop = new List<Vec2>(top);
        if (sandwich)
        {
            // núcleo: face inferior plana abaixo do vale das nervuras
            loop.Add(new Vec2(x1, -th));
            loop.Add(new Vec2(x0, -th));
        }
        else
            for (int i = xs.Count - 1; i >= 0; i--) loop.Add(new Vec2(xs[i], Y(xs[i])));
        return Poly2.Clean(loop, 1e-5);
    }

    /// <summary>Engrossa uma linha aberta (eixo da chapa) para um lado, formando um laço fechado.</summary>
    /// <param name="side">+1: espessura à esquerda do sentido de percurso; -1: à direita.</param>
    public static List<Vec2> Thicken(IReadOnlyList<Vec2> line, double t, int side = 1)
    {
        var pts = new List<Vec2>();
        foreach (var p in line) if (pts.Count == 0 || pts[^1].DistanceTo(p) > 1e-6) pts.Add(p);
        if (pts.Count < 2) return pts;
        var off = new List<Vec2>();
        for (int i = 0; i < pts.Count; i++)
        {
            Vec2 Nrm(Vec2 a, Vec2 b) { var d = (b - a).Normalize(); return new Vec2(-d.Y, d.X) * side; }
            Vec2 n;
            if (i == 0) n = Nrm(pts[0], pts[1]);
            else if (i == pts.Count - 1) n = Nrm(pts[^2], pts[^1]);
            else
            {
                var n1 = Nrm(pts[i - 1], pts[i]); var n2 = Nrm(pts[i], pts[i + 1]);
                var m = (n1 + n2);
                var len = m.Length;
                if (len < 1e-6) n = n1;
                else
                {
                    m = m / len;
                    var cos = Math.Max(m.Dot(n1), 0.3); // limita a esquina em ângulos fechados
                    n = m / cos;
                }
            }
            off.Add(pts[i] + n * t);
        }
        var loop = new List<Vec2>(pts);
        for (int i = off.Count - 1; i >= 0; i--) loop.Add(off[i]);
        return loop;
    }

    /// <summary>Arco de (cx,cy) com raios rx, ry de a0 a a1 (rad), n segmentos.</summary>
    public static List<Vec2> Arc(double cx, double cy, double rx, double ry, double a0, double a1, int n)
    {
        var l = new List<Vec2>();
        for (int i = 0; i <= n; i++)
        {
            var a = a0 + (a1 - a0) * i / n;
            l.Add(new Vec2(cx + rx * Math.Cos(a), cy + ry * Math.Sin(a)));
        }
        return l;
    }

    // ------------------------------------------------------------------ calhas
    /// <summary>
    /// Linha média da chapa da calha. X para fora do telhado (0 = face traseira, junto à testeira), Y para cima (0 = topo traseiro).
    /// </summary>
    public static List<Vec2> GutterLine(GutterSpec g, DetailLevel d)
    {
        double w = g.WidthM, dp = g.DepthM, fd = Math.Max(g.FrontDropM, 0), bf = Math.Max(g.BackFlangeM, 0);
        int n = ArcSegments(d);
        var l = new List<Vec2>();
        switch (g.Shape)
        {
            case GutterShape.Semicircular:
            {
                if (bf > 0) l.Add(new Vec2(0, bf));
                // semielipse do topo traseiro (0,0) ao topo frontal (w,-fd)
                var cy = -fd / 2;
                var ry = Math.Max(dp + cy, 0.02);
                l.AddRange(Arc(w / 2, cy, w / 2, ry, Math.PI, 2 * Math.PI, n));
                AddBead(l, g, n);
                break;
            }
            case GutterShape.Retangular:
                if (bf > 0) l.Add(new Vec2(0, bf));
                l.Add(new Vec2(0, 0)); l.Add(new Vec2(0, -dp)); l.Add(new Vec2(w, -dp)); l.Add(new Vec2(w, -fd));
                AddBead(l, g, n);
                break;
            case GutterShape.Trapezoidal:
            {
                var inset = (1 - Math.Clamp(g.BottomRatio, 0.3, 1)) * w / 2;
                if (bf > 0) l.Add(new Vec2(0, bf));
                l.Add(new Vec2(0, 0)); l.Add(new Vec2(inset, -dp)); l.Add(new Vec2(w - inset, -dp)); l.Add(new Vec2(w, -fd));
                AddBead(l, g, n);
                break;
            }
            case GutterShape.Moldura:
            {
                // frente em "S" (ogee) da calha tipo americana, com bainha interna
                if (bf > 0) l.Add(new Vec2(0, bf));
                l.Add(new Vec2(0, 0)); l.Add(new Vec2(0, -dp));
                l.Add(new Vec2(w * 0.58, -dp));
                var curve = Arc(w * 0.70, -dp * 0.72, w * 0.12, dp * 0.28, -Math.PI / 2, 0, Math.Max(3, n / 3));
                l.AddRange(curve.Skip(1));
                l.Add(new Vec2(w * 0.84, -dp * 0.62));
                var curve2 = Arc(w * 0.84, -dp * 0.30, w * 0.16, dp * 0.32, -Math.PI / 2, 0, Math.Max(3, n / 3));
                l.AddRange(curve2.Skip(1));
                l.Add(new Vec2(w, -fd));
                l.Add(new Vec2(w - 0.012, -fd)); // bainha
                break;
            }
            case GutterShape.Platibanda:
            {
                // aba sob a telha (sobe para dentro do telhado) → caixa → aba de encosto na parede
                var flange = Math.Max(g.BackFlangeM, 0.05);
                l.Add(new Vec2(-flange, 0.03)); l.Add(new Vec2(0, 0)); l.Add(new Vec2(0, -dp)); l.Add(new Vec2(w, -dp));
                l.Add(new Vec2(w, Math.Max(g.WallFlangeM, 0.05)));
                break;
            }
            default: // alvenaria: usa GutterSolid
                l.Add(new Vec2(0, 0)); l.Add(new Vec2(0, -dp)); l.Add(new Vec2(w, -dp)); l.Add(new Vec2(w, 0));
                break;
        }
        return l;
    }

    static void AddBead(List<Vec2> l, GutterSpec g, int n)
    {
        if (g.BeadM <= 0.003) return;
        // friso enrolado para fora na borda frontal
        var r = g.BeadM / 2;
        var top = l[^1];
        var c = new Vec2(top.X + r, top.Y);
        l.AddRange(Arc(c.X, c.Y, r, r, Math.PI, Math.PI - 2 * Math.PI * 0.8, Math.Max(6, n / 2)).Skip(1));
    }

    /// <summary>Seção fechada da calha (chapa engrossada para dentro; alvenaria com paredes cheias).</summary>
    public static List<Vec2> GutterSection(GutterSpec g, DetailLevel d)
    {
        if (g.Shape == GutterShape.Alvenaria)
        {
            double w = g.WidthM, dp = g.DepthM, tw = Math.Max(g.ThicknessM, 0.04);
            return new()
            {
                new(-tw, 0), new(0, 0), new(0, -dp), new(w, -dp), new(w, 0), new(w + tw, 0), new(w + tw, -dp - tw), new(-tw, -dp - tw)
            };
        }
        var t = Math.Max(g.ThicknessM, 0.0012);
        // percorrendo de trás para frente pelo fundo, o lado interno da calha fica à esquerda
        return Thicken(GutterLine(g, d), t, +1);
    }

    /// <summary>Contorno externo cheio (cabeceira/tampa): linha da calha fechada pelo topo.</summary>
    public static List<Vec2> GutterCap(GutterSpec g, DetailLevel d)
    {
        if (g.Shape == GutterShape.Alvenaria) return GutterSection(g, d);
        // parte da linha abaixo do topo (Y ≤ 0), com os pontos de cruzamento: fecha a boca da calha pelo topo
        var src = GutterLine(g, d);
        var line = new List<Vec2>();
        for (int i = 0; i < src.Count; i++)
        {
            var p = src[i];
            if (i > 0)
            {
                var q = src[i - 1];
                if ((q.Y > 0) != (p.Y > 0) && Math.Abs(p.Y - q.Y) > 1e-12)
                {
                    var f = q.Y / (q.Y - p.Y);
                    line.Add(new Vec2(q.X + (p.X - q.X) * f, 0));
                }
            }
            if (p.Y <= 0.0001) line.Add(p);
        }
        if (line.Count < 3) line = src;
        return Poly2.Clean(line, 1e-5);
    }

    /// <summary>Desenvolvimento da chapa (m).</summary>
    public static double Developed(GutterSpec g)
    {
        if (g.DevelopedWidthM > 0) return g.DevelopedWidthM;
        var l = GutterLine(g, DetailLevel.Normal);
        double s = 0;
        for (int i = 1; i < l.Count; i++) s += l[i].DistanceTo(l[i - 1]);
        return s + 0.03; // dobras e encaixes
    }
}
