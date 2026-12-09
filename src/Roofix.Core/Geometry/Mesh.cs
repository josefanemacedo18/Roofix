namespace Roofix.Core.Geometry;

/// <summary>
/// Malha triangular fechada (sólido facetado). Todo o recorte de peças é feito aqui, sem booleanas do Revit:
/// extrusão de perfis, corte por semiespaço com tampa, recorte por prisma convexo, loft e varredura.
/// Coordenadas em metros, triângulos em sentido anti-horário vistos de fora.
/// </summary>
public sealed class Mesh
{
    public List<Vec3> V { get; } = new();
    public List<int> T { get; } = new();

    public int TriangleCount => T.Count / 3;
    public bool IsEmpty => T.Count == 0;

    public int Add(Vec3 p) { V.Add(p); return V.Count - 1; }
    public void Tri(int a, int b, int c) { T.Add(a); T.Add(b); T.Add(c); }

    public void Append(Mesh m)
    {
        int o = V.Count;
        V.AddRange(m.V);
        foreach (var i in m.T) T.Add(i + o);
    }

    public Mesh Clone() { var m = new Mesh(); m.V.AddRange(V); m.T.AddRange(T); return m; }

    public Mesh Transformed(Func<Vec3, Vec3> f) { var m = new Mesh(); foreach (var p in V) m.V.Add(f(p)); m.T.AddRange(T); return m; }

    /// <summary>Volume pelo teorema da divergência (positivo para malha fechada e orientada para fora).</summary>
    public double Volume()
    {
        double v = 0;
        for (int i = 0; i + 2 < T.Count; i += 3) v += V[T[i]].Dot(V[T[i + 1]].Cross(V[T[i + 2]]));
        return v / 6;
    }

    public (Vec3 Min, Vec3 Max) Bounds()
    {
        if (V.Count == 0) return (Vec3.Zero, Vec3.Zero);
        double x0 = double.MaxValue, y0 = double.MaxValue, z0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue, z1 = double.MinValue;
        foreach (var i in T)
        {
            var p = V[i];
            x0 = Math.Min(x0, p.X); y0 = Math.Min(y0, p.Y); z0 = Math.Min(z0, p.Z);
            x1 = Math.Max(x1, p.X); y1 = Math.Max(y1, p.Y); z1 = Math.Max(z1, p.Z);
        }
        return (new Vec3(x0, y0, z0), new Vec3(x1, y1, z1));
    }

    /// <summary>Remove triângulos degenerados (área quase nula).</summary>
    public Mesh Compact(double minArea = 1e-12)
    {
        var m = new Mesh();
        var map = new Dictionary<int, int>();
        int M(int i) { if (!map.TryGetValue(i, out var j)) { j = m.Add(V[i]); map[i] = j; } return j; }
        for (int i = 0; i + 2 < T.Count; i += 3)
        {
            var a = V[T[i]]; var b = V[T[i + 1]]; var c = V[T[i + 2]];
            if ((b - a).Cross(c - a).Length * 0.5 <= minArea) continue;
            m.Tri(M(T[i]), M(T[i + 1]), M(T[i + 2]));
        }
        return m;
    }

    // ------------------------------------------------------------------ construção

    /// <summary>
    /// Extrusão de laços 2D (primeiro externo, demais furos) colocados em origin + side·x + up·y, ao longo de axis por length.
    /// </summary>
    public static Mesh Extrude(IReadOnlyList<IReadOnlyList<Vec2>> loops, Vec3 origin, Vec3 side, Vec3 up, Vec3 axis, double length)
    {
        var m = new Mesh();
        if (loops == null || loops.Count == 0 || length <= 0) return m;
        var outer = loops[0];
        var holes = loops.Skip(1).ToList();
        var (pts, tris) = Triangulator.Triangulate(outer, holes);
        if (tris.Count == 0) return m;
        // orientação: o perfil (x,y) com side×up deve apontar ao longo de axis para que a tampa final fique para fora
        bool flip = side.Cross(up).Dot(axis) < 0;
        Vec3 P(Vec2 q, double t) => origin + side * q.X + up * q.Y + axis * t;
        // tampas
        var b0 = m.V.Count; foreach (var q in pts) m.Add(P(q, 0));
        var b1 = m.V.Count; foreach (var q in pts) m.Add(P(q, length));
        for (int i = 0; i < tris.Count; i += 3)
        {
            int a = tris[i], b = tris[i + 1], c = tris[i + 2];
            if (!flip) { m.Tri(b0 + a, b0 + c, b0 + b); m.Tri(b1 + a, b1 + b, b1 + c); }
            else { m.Tri(b0 + a, b0 + b, b0 + c); m.Tri(b1 + a, b1 + c, b1 + b); }
        }
        // laterais
        for (int k = 0; k < loops.Count; k++)
        {
            var l = loops[k].ToList();
            if (l.Count < 3) continue;
            var area = Poly2.SignedArea(l);
            bool ccw = area > 0;
            // externo CCW e furos CW na convenção (x,y); assegura isso
            if (k == 0 && !ccw) l.Reverse();
            if (k > 0 && ccw) l.Reverse();
            int n = l.Count;
            for (int i = 0; i < n; i++)
            {
                var qa = l[i]; var qb = l[(i + 1) % n];
                if (qa.DistanceTo(qb) < 1e-12) continue;
                int a0 = m.Add(P(qa, 0)), b0_ = m.Add(P(qb, 0)), a1 = m.Add(P(qa, length)), b1_ = m.Add(P(qb, length));
                if (!flip) { m.Tri(a0, b0_, b1_); m.Tri(a0, b1_, a1); }
                else { m.Tri(a0, b1_, b0_); m.Tri(a0, a1, b1_); }
            }
        }
        return m;
    }

    /// <summary>Caixa centrada em c com eixos x,y (z = x×y).</summary>
    public static Mesh Box(Vec3 c, Vec3 ax, Vec3 ay, double sx, double sy, double sz)
    {
        var x = ax.Normalize(); var y = (ay - x * ay.Dot(x)).Normalize();
        var z = x.Cross(y).Normalize();
        var r = new List<Vec2> { new(-sx / 2, -sy / 2), new(sx / 2, -sy / 2), new(sx / 2, sy / 2), new(-sx / 2, sy / 2) };
        // perfil no plano (x,y) e extrusão em z: side = x, up = y, axis = z
        return Extrude(new[] { r }, c - z * (sz / 2), x, y, z, sz);
    }

    public static List<Vec2> Circle(double r, int seg, double phase = 0)
    {
        var l = new List<Vec2>();
        for (int i = 0; i < seg; i++) { var a = phase + 2 * Math.PI * i / seg; l.Add(new Vec2(r * Math.Cos(a), r * Math.Sin(a))); }
        return l;
    }

    public static Mesh Cylinder(Vec3 a, Vec3 b, double r, int seg = 16)
    {
        var axis = (b - a).Normalize();
        var up = axis.AnyPerpendicular().Normalize();
        var side = axis.Cross(up).Normalize();
        return Extrude(new[] { Circle(r, seg) }, a, side, up, axis, a.DistanceTo(b));
    }

    /// <summary>Placa: polígono 3D (com furos) extrudado por t ao longo de dir.</summary>
    public static Mesh Slab(IReadOnlyList<Vec3> poly, IEnumerable<IReadOnlyList<Vec3>> holes, Vec3 dir, double t)
    {
        var n = Analysis.RoofAnalyzer.NewellNormal(poly.ToList()).Normalize();
        if (n.IsZero()) return new Mesh();
        var d = dir.IsZero() ? n : dir.Normalize();
        if (Math.Abs(n.Dot(d)) < 0.05) return new Mesh();
        var f = PlaneFrame.FromNormal(poly[0], n);
        // base do perfil: U,V do plano; extrusão ao longo de d (oblíqua quando d ≠ n)
        var loops = new List<IReadOnlyList<Vec2>> { poly.Select(f.ToLocal).ToList() };
        foreach (var h in holes ?? Enumerable.Empty<IReadOnlyList<Vec3>>()) if (h != null && h.Count >= 3) loops.Add(h.Select(f.ToLocal).ToList());
        // Extrude usa axis = d e len = t, com side=U, up=V
        var m = Extrude(loops, f.Origin, f.U, f.V, d, t);
        return m;
    }

    /// <summary>
    /// Loft entre dois laços com o mesmo número de pontos (perfil em origin + side·x + up·y); a peça vai de a até b.
    /// Usado em peças cônicas (cumeeira cerâmica, bocais).
    /// </summary>
    public static Mesh Loft(IReadOnlyList<Vec2> l0, IReadOnlyList<Vec2> l1, Vec3 a, Vec3 b, Vec3 side, Vec3 up)
    {
        var m = new Mesh();
        if (l0 == null || l1 == null || l0.Count != l1.Count || l0.Count < 3) return m;
        var axis = (b - a).Normalize();
        var p0 = l0.ToList(); var p1 = l1.ToList();
        if (Poly2.SignedArea(p0) < 0) { p0.Reverse(); p1.Reverse(); }
        bool flip = side.Cross(up).Dot(axis) < 0;
        Vec3 P(Vec2 q, Vec3 o) => o + side * q.X + up * q.Y;
        var (t0p, t0) = Triangulator.Triangulate(p0);
        var (t1p, t1) = Triangulator.Triangulate(p1);
        int b0 = m.V.Count; foreach (var q in t0p) m.Add(P(q, a));
        int b1 = m.V.Count; foreach (var q in t1p) m.Add(P(q, b));
        for (int i = 0; i < t0.Count; i += 3) { if (!flip) m.Tri(b0 + t0[i], b0 + t0[i + 2], b0 + t0[i + 1]); else m.Tri(b0 + t0[i], b0 + t0[i + 1], b0 + t0[i + 2]); }
        for (int i = 0; i < t1.Count; i += 3) { if (!flip) m.Tri(b1 + t1[i], b1 + t1[i + 1], b1 + t1[i + 2]); else m.Tri(b1 + t1[i], b1 + t1[i + 2], b1 + t1[i + 1]); }
        int n = p0.Count;
        for (int i = 0; i < n; i++)
        {
            int j = (i + 1) % n;
            int a0 = m.Add(P(p0[i], a)), b0_ = m.Add(P(p0[j], a)), a1 = m.Add(P(p1[i], b)), b1_ = m.Add(P(p1[j], b));
            if (!flip) { m.Tri(a0, b0_, b1_); m.Tri(a0, b1_, a1); }
            else { m.Tri(a0, b1_, b0_); m.Tri(a0, a1, b1_); }
        }
        return m;
    }

    /// <summary>
    /// Varredura de um perfil ao longo de uma polilinha (juntas em meia-esquadria). up0 orienta o perfil no início.
    /// Cada trecho é uma extrusão cortada pelos planos bissetores, sem booleanas.
    /// </summary>
    public static Mesh Sweep(IReadOnlyList<IReadOnlyList<Vec2>> loops, IReadOnlyList<Vec3> path, Vec3 up0)
    {
        var m = new Mesh();
        if (path == null || path.Count < 2) return m;
        double ext = loops.SelectMany(l => l).Max(p => Math.Max(Math.Abs(p.X), Math.Abs(p.Y)));
        var up = up0;
        for (int i = 0; i + 1 < path.Count; i++)
        {
            var a = path[i]; var b = path[i + 1];
            var L = a.DistanceTo(b);
            if (L < 1e-6) continue;
            var axis = (b - a) / L;
            // transporte paralelo do vetor "up"
            up = (up - axis * up.Dot(axis));
            if (up.Length < 1e-6) up = axis.AnyPerpendicular();
            up = up.Normalize();
            var side = axis.Cross(up).Normalize();
            double e0 = i > 0 ? ext * 3 : 0, e1 = i + 2 < path.Count ? ext * 3 : 0;
            var seg = Extrude(loops, a - axis * e0, side, up, axis, L + e0 + e1);
            if (i > 0)
            {
                var prev = (a - path[i - 1]).Normalize();
                var n = (prev + axis).Normalize();
                if (!n.IsZero()) seg = seg.CutHalfSpace(a, n);
            }
            if (i + 2 < path.Count)
            {
                var next = (path[i + 2] - b).Normalize();
                var n = (axis + next).Normalize();
                if (!n.IsZero()) seg = seg.CutHalfSpace(b, -n);
            }
            m.Append(seg);
        }
        return m;
    }

    // ------------------------------------------------------------------ corte

    /// <summary>
    /// Mantém a parte em que (p − point)·normal ≥ 0 e fecha o corte com uma tampa.
    /// Robusto para perfis côncavos (tampas com vários laços e furos).
    /// </summary>
    public Mesh CutHalfSpace(Vec3 point, Vec3 normal, double eps = 1e-9)
    {
        var n = normal.Normalize();
        if (n.IsZero() || IsEmpty) return Clone();
        var d = new double[V.Count];
        bool anyNeg = false, anyPos = false;
        for (int i = 0; i < V.Count; i++)
        {
            var s = (V[i] - point).Dot(n);
            if (Math.Abs(s) <= eps) s = 0;
            d[i] = s;
        }
        foreach (var i in T) { if (d[i] < 0) anyNeg = true; else anyPos = true; }
        if (!anyNeg) return Clone();
        if (!anyPos) return new Mesh();

        var r = new Mesh();
        var map = new Dictionary<int, int>();
        int Keep(int i) { if (!map.TryGetValue(i, out var j)) { j = r.Add(V[i]); map[i] = j; } return j; }
        var cutPts = new Dictionary<(int, int), int>();
        int Cut(int i, int j)
        {
            var k = i < j ? (i, j) : (j, i);
            if (cutPts.TryGetValue(k, out var id)) return id;
            var (p, q) = (V[k.Item1], V[k.Item2]); var (dp, dq) = (d[k.Item1], d[k.Item2]);
            var t = dp / (dp - dq);
            id = r.Add(p + (q - p) * t);
            cutPts[k] = id;
            return id;
        }
        var segs = new List<(Vec3 A, Vec3 B)>();
        var poly = new List<int>(5);
        for (int k = 0; k + 2 < T.Count; k += 3)
        {
            int i0 = T[k], i1 = T[k + 1], i2 = T[k + 2];
            bool k0 = d[i0] >= 0, k1 = d[i1] >= 0, k2 = d[i2] >= 0;
            if (k0 && k1 && k2) { r.Tri(Keep(i0), Keep(i1), Keep(i2)); continue; }
            if (!k0 && !k1 && !k2) continue;
            // Sutherland–Hodgman no triângulo
            poly.Clear();
            int entry = -1, exit = -1;
            var tri = new[] { i0, i1, i2 };
            for (int e = 0; e < 3; e++)
            {
                int a = tri[e], b = tri[(e + 1) % 3];
                bool ka = d[a] >= 0, kb = d[b] >= 0;
                if (ka) poly.Add(Keep(a));
                if (ka != kb)
                {
                    var c = Cut(a, b);
                    if (ka) exit = c; else entry = c;
                    poly.Add(c);
                }
            }
            for (int e = 1; e + 1 < poly.Count; e++) r.Tri(poly[0], poly[e], poly[e + 1]);
            // aresta no plano percorrida pelo triângulo: exit → entry (fronteira do material). A tampa a percorre ao contrário.
            if (entry >= 0 && exit >= 0) segs.Add((r.V[entry], r.V[exit]));
        }
        Cap(r, segs, n);
        return r.Compact(1e-14);
    }

    /// <summary>Fecha o corte: encadeia as arestas no plano e triangula os laços (tampa com normal −n).</summary>
    static void Cap(Mesh r, List<(Vec3 A, Vec3 B)> segs, Vec3 n)
    {
        if (segs.Count < 3) return;
        static (long, long, long) K(Vec3 p) => ((long)Math.Round(p.X * 1e7), (long)Math.Round(p.Y * 1e7), (long)Math.Round(p.Z * 1e7));
        var next = new Dictionary<(long, long, long), List<int>>();
        for (int i = 0; i < segs.Count; i++)
        {
            var k = K(segs[i].A);
            if (!next.TryGetValue(k, out var l)) next[k] = l = new List<int>();
            l.Add(i);
        }
        var used = new bool[segs.Count];
        var loops = new List<List<Vec3>>();
        for (int s = 0; s < segs.Count; s++)
        {
            if (used[s]) continue;
            var loop = new List<Vec3>();
            int cur = s; int guard = 0;
            var startK = K(segs[s].A);
            while (cur >= 0 && !used[cur] && guard++ < segs.Count + 5)
            {
                used[cur] = true;
                loop.Add(segs[cur].A);
                var endK = K(segs[cur].B);
                if (endK == startK) break;
                cur = -1;
                if (next.TryGetValue(endK, out var cand))
                    foreach (var c in cand) if (!used[c]) { cur = c; break; }
            }
            if (loop.Count >= 3) loops.Add(loop);
        }
        if (loops.Count == 0) return;
        // plano da tampa: normal −n. Frame com N = −n
        var f = Frame(loops[0][0], -n);
        var l2 = loops.Select(l => l.Select(f.ToLocal).ToList()).ToList();
        // os laços vêm orientados como fronteira da tampa vista de −n: externos CCW, furos CW
        var outers = new List<int>(); var holes = new List<int>();
        for (int i = 0; i < l2.Count; i++) { var a = Poly2.SignedArea(l2[i]); if (Math.Abs(a) < 1e-16) continue; if (a > 0) outers.Add(i); else holes.Add(i); }
        var holeOf = outers.ToDictionary(o => o, o => new List<IReadOnlyList<Vec2>>());
        foreach (var h in holes)
        {
            int best = -1; double ba = double.MaxValue;
            foreach (var o in outers)
            {
                if (!Poly2.Contains(l2[o], l2[h][0], 1e-9)) continue;
                var a = Poly2.Area(l2[o]);
                if (a < ba) { ba = a; best = o; }
            }
            if (best >= 0) holeOf[best].Add(l2[h]);
        }
        foreach (var o in outers)
        {
            var (pts, tris) = Triangulator.Triangulate(l2[o], holeOf[o]);
            int b = r.V.Count;
            foreach (var p in pts) r.Add(f.Origin + f.U * p.X + f.V * p.Y);
            for (int i = 0; i < tris.Count; i += 3) r.Tri(b + tris[i], b + tris[i + 1], b + tris[i + 2]);
        }
    }

    /// <summary>Base ortonormal com N exatamente igual ao dado (U×V = N).</summary>
    public static PlaneFrame Frame(Vec3 origin, Vec3 normal)
    {
        var nn = normal.Normalize();
        var u = nn.AnyPerpendicular().Normalize();
        var v = nn.Cross(u).Normalize();
        return new PlaneFrame(origin, u, v, nn);
    }

    /// <summary>Recorta pelo prisma convexo (polígono CCW visto de n, prisma infinito ao longo de n).</summary>
    public Mesh ClipConvexPrism(IReadOnlyList<Vec3> convex, Vec3 n)
    {
        var m = this;
        int c = convex.Count;
        for (int i = 0; i < c && !m.IsEmpty; i++)
        {
            var a = convex[i]; var b = convex[(i + 1) % c];
            var e = b - a;
            if (e.Length < 1e-9) continue;
            var inward = n.Cross(e).Normalize();
            m = m.CutHalfSpace(a, inward);
        }
        return m;
    }

    /// <summary>
    /// Recorta pelo prisma do polígono (com furos) projetado ao longo de n. Polígonos côncavos e furos são
    /// decompostos em peças convexas; cada peça recorta uma cópia da malha.
    /// </summary>
    public List<Mesh> ClipPrism(IReadOnlyList<Vec3> polygon, IEnumerable<IReadOnlyList<Vec3>> holes, Vec3 normal)
    {
        var res = new List<Mesh>();
        var n = normal.Normalize();
        if (polygon == null || polygon.Count < 3 || n.IsZero()) { res.Add(Clone()); return res; }
        var f = Frame(polygon[0], n);
        var outer = polygon.Select(f.ToLocal).ToList();
        var hs = (holes ?? Enumerable.Empty<IReadOnlyList<Vec3>>()).Where(h => h != null && h.Count >= 3)
            .Select(h => (IReadOnlyList<Vec2>)h.Select(f.ToLocal).ToList()).ToList();
        // descarta rápido peças fora da caixa da malha
        var mb = Bounds2(f);
        foreach (var piece in Triangulator.ConvexPieces(outer, hs))
        {
            var pb = Poly2.Bounds(piece);
            if (pb.Max.X < mb.Min.X - 1e-6 || pb.Min.X > mb.Max.X + 1e-6 || pb.Max.Y < mb.Min.Y - 1e-6 || pb.Min.Y > mb.Max.Y + 1e-6) continue;
            var p3 = piece.Select(q => f.Origin + f.U * q.X + f.V * q.Y).ToList();
            var m = ClipConvexPrism(p3, n);
            if (!m.IsEmpty && m.Volume() > 1e-12) res.Add(m);
        }
        return res;
    }

    (Vec2 Min, Vec2 Max) Bounds2(PlaneFrame f)
    {
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        foreach (var p in V) { var q = f.ToLocal(p); x0 = Math.Min(x0, q.X); y0 = Math.Min(y0, q.Y); x1 = Math.Max(x1, q.X); y1 = Math.Max(y1, q.Y); }
        return (new Vec2(x0, y0), new Vec2(x1, y1));
    }
}
