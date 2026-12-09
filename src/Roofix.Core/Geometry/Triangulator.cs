namespace Roofix.Core.Geometry;

/// <summary>
/// Triangulação de polígonos 2D com furos (corte de orelhas com pontes para os furos) e
/// decomposição convexa (Hertel–Mehlhorn). Usado pelo núcleo de malhas: tampas de extrusão,
/// tampas de corte e recorte de fiadas pelo contorno da água.
/// </summary>
public static class Triangulator
{
    /// <summary>
    /// Triangula o contorno <paramref name="outer"/> com os <paramref name="holes"/> (earcut com curva Z: rápido para perfis longos).
    /// Retorna os vértices usados e os triângulos (índices nesses vértices), todos em sentido anti-horário.
    /// </summary>
    public static (List<Vec2> Points, List<int> Triangles) Triangulate(IReadOnlyList<Vec2> outer, IEnumerable<IReadOnlyList<Vec2>> holes = null)
    {
        var pts = new List<Vec2>();
        var tris = new List<int>();
        var o = CleanLoop(outer);
        if (o.Count < 3) return (pts, tris);
        pts.AddRange(o);
        var holeStarts = new List<int>();
        foreach (var h in holes ?? Enumerable.Empty<IReadOnlyList<Vec2>>())
        {
            var c = CleanLoop(h);
            if (c.Count < 3 || Poly2.Area(c) < 1e-14) continue;
            holeStarts.Add(pts.Count);
            pts.AddRange(c);
        }
        Earcut.Run(pts, holeStarts, tris);
        // garante sentido anti-horário
        for (int i = 0; i + 2 < tris.Count; i += 3)
            if ((pts[tris[i + 1]] - pts[tris[i]]).Cross(pts[tris[i + 2]] - pts[tris[i]]) < 0) (tris[i + 1], tris[i + 2]) = (tris[i + 2], tris[i + 1]);
        return (pts, tris);
    }

    static List<Vec2> CleanLoop(IReadOnlyList<Vec2> loop)
    {
        var r = new List<Vec2>();
        if (loop == null) return r;
        foreach (var p in loop)
            if (r.Count == 0 || r[^1].DistanceTo(p) > 1e-10) r.Add(p);
        while (r.Count > 1 && r[^1].DistanceTo(r[0]) <= 1e-10) r.RemoveAt(r.Count - 1);
        return r;
    }

    /// <summary>
    /// Decomposição em polígonos convexos (Hertel–Mehlhorn): triangula e junta triângulos vizinhos enquanto o resultado é convexo.
    /// Os polígonos resultantes estão em sentido anti-horário.
    /// </summary>
    public static List<List<Vec2>> ConvexPieces(IReadOnlyList<Vec2> outer, IEnumerable<IReadOnlyList<Vec2>> holes = null)
    {
        var (pts, tris) = Triangulate(outer, holes);
        // chaves por posição (as pontes duplicam vértices)
        var key = new Dictionary<(long, long), int>();
        int K(Vec2 p)
        {
            var k = ((long)Math.Round(p.X * 1e7), (long)Math.Round(p.Y * 1e7));
            if (!key.TryGetValue(k, out var id)) { id = key.Count; key[k] = id; }
            return id;
        }
        var pos = new Dictionary<int, Vec2>();
        var polys = new List<List<int>>();
        for (int i = 0; i + 2 < tris.Count; i += 3)
        {
            var t = new List<int> { K(pts[tris[i]]), K(pts[tris[i + 1]]), K(pts[tris[i + 2]]) };
            pos[t[0]] = pts[tris[i]]; pos[t[1]] = pts[tris[i + 1]]; pos[t[2]] = pts[tris[i + 2]];
            if (t[0] == t[1] || t[1] == t[2] || t[0] == t[2]) continue;
            polys.Add(t);
        }
        bool merged = true;
        while (merged)
        {
            merged = false;
            for (int a = 0; a < polys.Count && !merged; a++)
                for (int b = a + 1; b < polys.Count && !merged; b++)
                {
                    var m = TryMerge(polys[a], polys[b], pos);
                    if (m == null) continue;
                    polys[a] = m; polys.RemoveAt(b); merged = true;
                }
        }
        return polys.Select(p => p.Select(i => pos[i]).ToList()).ToList();
    }

    static List<int> TryMerge(List<int> A, List<int> B, Dictionary<int, Vec2> pos)
    {
        for (int i = 0; i < A.Count; i++)
        {
            int u = A[i], v = A[(i + 1) % A.Count];
            int j = -1;
            for (int k = 0; k < B.Count; k++) if (B[k] == v && B[(k + 1) % B.Count] == u) { j = k; break; }
            if (j < 0) continue;
            // A: ... u v ... ; B: ... v u ... → A até u, B a partir de u (sem v), A a partir de v
            var r = new List<int>();
            for (int k = 0; k < A.Count; k++) { r.Add(A[(i + 1 + k) % A.Count]); } // começa em v ... termina em u
            // r = v, ..., u ; acrescenta B depois de u até antes de v
            for (int k = 2; k < B.Count; k++) r.Add(B[(j + k) % B.Count]); // B[j]=v, B[j+1]=u
            if (!IsConvex(r, pos)) return null;
            return r;
        }
        return null;
    }

    static bool IsConvex(List<int> r, Dictionary<int, Vec2> pos)
    {
        int n = r.Count;
        for (int i = 0; i < n; i++)
        {
            Vec2 a = pos[r[(i - 1 + n) % n]], b = pos[r[i]], c = pos[r[(i + 1) % n]];
            if ((b - a).Cross(c - b) < -1e-12) return false;
        }
        return true;
    }
}
