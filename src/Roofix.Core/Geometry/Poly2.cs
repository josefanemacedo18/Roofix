namespace Roofix.Core.Geometry;

/// <summary>Operações com polígonos 2D (listas de vértices sem repetir o primeiro).</summary>
public static class Poly2
{
    public static double SignedArea(IReadOnlyList<Vec2> p)
    {
        double a = 0;
        for (int i = 0, n = p.Count; i < n; i++)
        {
            var c = p[i]; var d = p[(i + 1) % n];
            a += c.X * d.Y - d.X * c.Y;
        }
        return a * 0.5;
    }

    public static double Area(IReadOnlyList<Vec2> p) => Math.Abs(SignedArea(p));

    public static List<Vec2> EnsureCcw(IReadOnlyList<Vec2> p)
    {
        var l = p.ToList();
        if (SignedArea(l) < 0) l.Reverse();
        return l;
    }

    public static double Perimeter(IReadOnlyList<Vec2> p)
    {
        double s = 0;
        for (int i = 0; i < p.Count; i++) s += p[i].DistanceTo(p[(i + 1) % p.Count]);
        return s;
    }

    public static Vec2 Centroid(IReadOnlyList<Vec2> p)
    {
        double a = 0, cx = 0, cy = 0;
        for (int i = 0, n = p.Count; i < n; i++)
        {
            var c = p[i]; var d = p[(i + 1) % n];
            var cr = c.X * d.Y - d.X * c.Y;
            a += cr; cx += (c.X + d.X) * cr; cy += (c.Y + d.Y) * cr;
        }
        if (Math.Abs(a) < 1e-12)
            return new Vec2(p.Average(v => v.X), p.Average(v => v.Y));
        a *= 0.5;
        return new Vec2(cx / (6 * a), cy / (6 * a));
    }

    public static (Vec2 Min, Vec2 Max) Bounds(IEnumerable<Vec2> pts)
    {
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        foreach (var v in pts)
        {
            x0 = Math.Min(x0, v.X); y0 = Math.Min(y0, v.Y);
            x1 = Math.Max(x1, v.X); y1 = Math.Max(y1, v.Y);
        }
        return (new Vec2(x0, y0), new Vec2(x1, y1));
    }

    /// <summary>Ponto dentro do polígono (regra par-ímpar). Pontos sobre a borda contam como dentro.</summary>
    public static bool Contains(IReadOnlyList<Vec2> poly, Vec2 pt, double tol = Tol.Length)
    {
        if (DistanceToBoundary(poly, pt) <= tol) return true;
        bool inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
        {
            var a = poly[i]; var b = poly[j];
            if ((a.Y > pt.Y) != (b.Y > pt.Y))
            {
                var x = (b.X - a.X) * (pt.Y - a.Y) / (b.Y - a.Y) + a.X;
                if (pt.X < x) inside = !inside;
            }
        }
        return inside;
    }

    /// <summary>Contém considerando furos.</summary>
    public static bool Contains(IReadOnlyList<Vec2> outer, IEnumerable<IReadOnlyList<Vec2>> holes, Vec2 pt, double tol = Tol.Length)
    {
        if (!Contains(outer, pt, tol)) return false;
        if (holes != null)
            foreach (var h in holes)
                if (Contains(h, pt, -tol) && DistanceToBoundary(h, pt) > tol) return false;
        return true;
    }

    public static double DistanceToSegment(Vec2 p, Vec2 a, Vec2 b)
    {
        var ab = b - a; var l2 = ab.Dot(ab);
        if (l2 < 1e-18) return p.DistanceTo(a);
        var t = Math.Clamp((p - a).Dot(ab) / l2, 0, 1);
        return p.DistanceTo(a + ab * t);
    }

    public static double DistanceToBoundary(IReadOnlyList<Vec2> poly, Vec2 p)
    {
        double d = double.MaxValue;
        for (int i = 0; i < poly.Count; i++)
            d = Math.Min(d, DistanceToSegment(p, poly[i], poly[(i + 1) % poly.Count]));
        return d;
    }

    /// <summary>
    /// Intervalos de parâmetro t (reta P + t·D) que ficam dentro do polígono com furos.
    /// D não precisa ser unitário; o parâmetro é na unidade de D.
    /// </summary>
    public static List<(double T0, double T1)> ClipLine(IReadOnlyList<Vec2> outer, IEnumerable<IReadOnlyList<Vec2>> holes, Vec2 p, Vec2 d)
    {
        var ts = new List<double>();
        void Collect(IReadOnlyList<Vec2> poly)
        {
            var nrm = d.Perp.Normalize();
            for (int i = 0; i < poly.Count; i++)
            {
                var a = poly[i]; var b = poly[(i + 1) % poly.Count];
                var sa = (a - p).Dot(nrm); var sb = (b - p).Dot(nrm);
                // regra semiaberta evita contagem dupla em vértices
                if ((sa > 0) != (sb > 0))
                {
                    var t = sa / (sa - sb);
                    var x = a + (b - a) * t;
                    ts.Add((x - p).Dot(d) / d.Dot(d));
                }
            }
        }
        Collect(outer);
        if (holes != null) foreach (var h in holes) Collect(h);
        ts.Sort();
        var res = new List<(double, double)>();
        for (int i = 0; i + 1 < ts.Count; i += 2)
        {
            var t0 = ts[i]; var t1 = ts[i + 1];
            if (t1 - t0 > 1e-9) res.Add((t0, t1));
        }
        return res;
    }

    /// <summary>Recorta o polígono pelo semiplano n·x >= c (Sutherland–Hodgman).</summary>
    public static List<Vec2> ClipHalfPlane(IReadOnlyList<Vec2> poly, Vec2 n, double c)
    {
        var res = new List<Vec2>();
        if (poly.Count == 0) return res;
        for (int i = 0; i < poly.Count; i++)
        {
            var a = poly[i]; var b = poly[(i + 1) % poly.Count];
            var da = n.Dot(a) - c; var db = n.Dot(b) - c;
            if (da >= 0) res.Add(a);
            if ((da >= 0) != (db >= 0))
            {
                var t = da / (da - db);
                res.Add(a + (b - a) * t);
            }
        }
        return Clean(res);
    }

    /// <summary>Remove vértices repetidos e colineares.</summary>
    public static List<Vec2> Clean(IReadOnlyList<Vec2> poly, double tol = Tol.Length)
    {
        var l = new List<Vec2>();
        foreach (var v in poly)
            if (l.Count == 0 || !l[^1].AlmostEquals(v, tol)) l.Add(v);
        if (l.Count > 1 && l[0].AlmostEquals(l[^1], tol)) l.RemoveAt(l.Count - 1);
        bool changed = true;
        while (changed && l.Count >= 3)
        {
            changed = false;
            for (int i = 0; i < l.Count; i++)
            {
                var a = l[(i - 1 + l.Count) % l.Count]; var b = l[i]; var c = l[(i + 1) % l.Count];
                if (DistanceToSegment(b, a, c) <= tol)
                {
                    l.RemoveAt(i); changed = true; break;
                }
            }
        }
        return l;
    }

    /// <summary>
    /// Desloca o polígono (CCW) para dentro (dist &gt; 0) ou para fora (dist &lt; 0) com cantos em esquadria.
    /// Retorna lista vazia se o polígono degenerar.
    /// </summary>
    public static List<Vec2> Offset(IReadOnlyList<Vec2> poly, double dist)
    {
        var p = EnsureCcw(Clean(poly));
        int n = p.Count;
        if (n < 3) return new List<Vec2>();
        var lines = new List<(Vec2 P, Vec2 D)>();
        for (int i = 0; i < n; i++)
        {
            var a = p[i]; var b = p[(i + 1) % n];
            var d = (b - a).Normalize();
            var inward = d.Perp; // CCW: interior à esquerda
            lines.Add((a + inward * dist, d));
        }
        var res = new List<Vec2>();
        for (int i = 0; i < n; i++)
        {
            var l0 = lines[(i - 1 + n) % n]; var l1 = lines[i];
            var den = l0.D.Cross(l1.D);
            if (Math.Abs(den) < 1e-9) { res.Add(l1.P); continue; }
            var t = (l1.P - l0.P).Cross(l1.D) / den;
            var miter = l0.P + l0.D * t;
            // limita esquadrias muito agudas
            if (miter.DistanceTo(p[i]) > Math.Abs(dist) * 6) miter = p[i] + (l0.D.Perp + l1.D.Perp).Normalize() * dist;
            res.Add(miter);
        }
        var cleaned = Clean(res);
        if (cleaned.Count < 3) return new List<Vec2>();
        // degenerou (inverteu orientação)?
        if (SignedArea(cleaned) <= Tol.Area) return new List<Vec2>();
        return cleaned;
    }

    /// <summary>Retângulo (4 cantos) totalmente dentro do polígono, fora dos furos e sem cruzar bordas.</summary>
    public static bool RectInside(IReadOnlyList<Vec2> outer, IEnumerable<IReadOnlyList<Vec2>> holes, IReadOnlyList<Vec2> rect)
    {
        foreach (var c in rect)
            if (!Contains(outer, c)) return false;
        var hl = holes?.ToList() ?? new List<IReadOnlyList<Vec2>>();
        foreach (var h in hl)
        {
            foreach (var c in rect) if (Contains(h, c) && DistanceToBoundary(h, c) > Tol.Length) return false;
            foreach (var hv in h) if (Contains(rect, hv) && DistanceToBoundary(rect, hv) > Tol.Length) return false;
        }
        var all = new List<IReadOnlyList<Vec2>> { outer };
        all.AddRange(hl);
        for (int i = 0; i < 4; i++)
        {
            var a = rect[i]; var b = rect[(i + 1) % 4];
            foreach (var poly in all)
                for (int j = 0; j < poly.Count; j++)
                    if (SegmentsCrossProperly(a, b, poly[j], poly[(j + 1) % poly.Count])) return false;
        }
        // pontos do polígono externo estritamente dentro do retângulo (reentrâncias)
        foreach (var v in outer) if (Contains(rect, v) && DistanceToBoundary(rect, v) > Tol.Length) return false;
        return true;
    }

    public static bool SegmentsCrossProperly(Vec2 a, Vec2 b, Vec2 c, Vec2 d)
    {
        double o1 = (b - a).Cross(c - a), o2 = (b - a).Cross(d - a);
        double o3 = (d - c).Cross(a - c), o4 = (d - c).Cross(b - c);
        const double e = 1e-10;
        return ((o1 > e && o2 < -e) || (o1 < -e && o2 > e)) && ((o3 > e && o4 < -e) || (o3 < -e && o4 > e));
    }

    /// <summary>Ponto interno mais próximo de "p" (amostragem), útil quando o centroide cai fora.</summary>
    public static Vec2 NearestInside(IReadOnlyList<Vec2> poly, Vec2 p, double margin = 0.1)
    {
        if (Contains(poly, p) && DistanceToBoundary(poly, p) >= margin) return p;
        var (min, max) = Bounds(poly);
        var step = Math.Max((max - min).Length / 60, 0.05);
        Vec2 best = Centroid(poly); double bestD = double.MaxValue;
        for (var x = min.X; x <= max.X; x += step)
            for (var y = min.Y; y <= max.Y; y += step)
            {
                var q = new Vec2(x, y);
                if (!Contains(poly, q) || DistanceToBoundary(poly, q) < margin) continue;
                var d = q.DistanceTo(p);
                if (d < bestD) { bestD = d; best = q; }
            }
        return best;
    }

    /// <summary>
    /// União de polígonos que compartilham arestas completas (ex.: projeção das águas de um telhado).
    /// Arestas opostas se cancelam; as restantes são encadeadas em laços.
    /// </summary>
    public static List<List<Vec2>> UnionByEdges(IEnumerable<IReadOnlyList<Vec2>> polys, double tol = Tol.Snap)
    {
        var pool = new List<Vec2>();
        int Id(Vec2 v)
        {
            for (int i = 0; i < pool.Count; i++) if (pool[i].AlmostEquals(v, tol)) return i;
            pool.Add(v); return pool.Count - 1;
        }
        var loops = polys.Select(p => EnsureCcw(Clean(p, tol)).Select(Id).ToList()).Where(l => l.Count >= 3).ToList();
        // divide arestas em vértices T (vértices de outros polígonos sobre a aresta)
        var edges = new List<(int A, int B)>();
        foreach (var l in loops)
            for (int i = 0; i < l.Count; i++)
            {
                int a = l[i], b = l[(i + 1) % l.Count];
                var pa = pool[a]; var pb = pool[b];
                var inner = new List<(double t, int id)>();
                for (int k = 0; k < pool.Count; k++)
                {
                    if (k == a || k == b) continue;
                    if (DistanceToSegment(pool[k], pa, pb) <= tol)
                    {
                        var t = (pool[k] - pa).Dot(pb - pa) / (pb - pa).Dot(pb - pa);
                        if (t > 1e-6 && t < 1 - 1e-6) inner.Add((t, k));
                    }
                }
                int prev = a;
                foreach (var (_, id) in inner.OrderBy(x => x.t)) { edges.Add((prev, id)); prev = id; }
                edges.Add((prev, b));
            }
        // cancela pares opostos
        var remaining = new List<(int A, int B)>(edges);
        for (int i = remaining.Count - 1; i >= 0; i--)
        {
            if (i >= remaining.Count) continue;
            var e = remaining[i];
            var j = remaining.FindIndex(x => x.A == e.B && x.B == e.A);
            if (j >= 0)
            {
                var hi = Math.Max(i, j); var lo = Math.Min(i, j);
                remaining.RemoveAt(hi); remaining.RemoveAt(lo);
            }
        }
        // encadeia
        var result = new List<List<Vec2>>();
        var used = new bool[remaining.Count];
        for (int s = 0; s < remaining.Count; s++)
        {
            if (used[s]) continue;
            var loop = new List<int>();
            int cur = s;
            int guard = 0;
            while (cur >= 0 && !used[cur] && guard++ < 100000)
            {
                used[cur] = true;
                loop.Add(remaining[cur].A);
                var end = remaining[cur].B;
                if (end == remaining[s].A) break;
                cur = -1;
                for (int k = 0; k < remaining.Count; k++)
                    if (!used[k] && remaining[k].A == end) { cur = k; break; }
            }
            var pts = Clean(loop.Select(i => pool[i]).ToList(), tol);
            if (pts.Count >= 3 && Area(pts) > Tol.Area) result.Add(pts);
        }
        return result;
    }

    /// <summary>Retângulo orientado mínimo alinhado a uma das arestas do polígono (eixo, origem, comprimento, largura).</summary>
    public static (Vec2 Origin, Vec2 Axis, double Length, double Width) OrientedBox(IReadOnlyList<Vec2> poly)
    {
        double bestArea = double.MaxValue;
        (Vec2, Vec2, double, double) best = (Vec2.Zero, new Vec2(1, 0), 0, 0);
        for (int i = 0; i < poly.Count; i++)
        {
            var ax = (poly[(i + 1) % poly.Count] - poly[i]).Normalize();
            if (ax.Length < 0.5) continue;
            var py = ax.Perp;
            double u0 = double.MaxValue, u1 = double.MinValue, v0 = double.MaxValue, v1 = double.MinValue;
            foreach (var p in poly)
            {
                u0 = Math.Min(u0, p.Dot(ax)); u1 = Math.Max(u1, p.Dot(ax));
                v0 = Math.Min(v0, p.Dot(py)); v1 = Math.Max(v1, p.Dot(py));
            }
            var area = (u1 - u0) * (v1 - v0);
            if (area < bestArea - 1e-9)
            {
                bestArea = area;
                best = (ax * u0 + py * v0, ax, u1 - u0, v1 - v0);
            }
        }
        return best;
    }

    /// <summary>Como OrientedBox, mas com o eixo sempre no lado maior (Length &gt;= Width).</summary>
    public static (Vec2 Origin, Vec2 Axis, double Length, double Width) OrientedBoxLong(IReadOnlyList<Vec2> poly)
    {
        var (o, ax, l, w) = OrientedBox(poly);
        if (w <= l) return (o, ax, l, w);
        // novo eixo = perpendicular; novo perp = -ax  → origem desloca para o outro extremo do eixo antigo
        return (o + ax * l, ax.Perp, w, l);
    }
}
