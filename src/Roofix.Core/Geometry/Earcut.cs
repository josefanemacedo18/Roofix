namespace Roofix.Core.Geometry;

/// <summary>
/// Triangulação por corte de orelhas com índice em curva Z (porte do algoritmo "earcut", licença ISC, Mapbox).
/// Aceita furos e polígonos degenerados; O(n log n) na prática.
/// </summary>
internal static class Earcut
{
    sealed class Node
    {
        public int I; public double X, Y; public Node Prev, Next, PrevZ, NextZ; public int Z; public bool Steiner;
        public Node(int i, double x, double y) { I = i; X = x; Y = y; }
    }

    public static void Run(List<Vec2> pts, List<int> holeStarts, List<int> tris)
    {
        int outerLen = holeStarts.Count > 0 ? holeStarts[0] : pts.Count;
        var outer = LinkedList(pts, 0, outerLen, true);
        if (outer == null || outer.Next == outer.Prev) return;
        if (holeStarts.Count > 0) outer = EliminateHoles(pts, holeStarts, outer);
        double minX = 0, minY = 0, inv = 0;
        if (pts.Count > 80)
        {
            double maxX, maxY; minX = maxX = pts[0].X; minY = maxY = pts[0].Y;
            for (int i = 1; i < outerLen; i++)
            {
                var p = pts[i];
                if (p.X < minX) minX = p.X; if (p.Y < minY) minY = p.Y;
                if (p.X > maxX) maxX = p.X; if (p.Y > maxY) maxY = p.Y;
            }
            inv = Math.Max(maxX - minX, maxY - minY);
            inv = inv != 0 ? 32767 / inv : 0;
        }
        EarcutLinked(outer, tris, minX, minY, inv, 0);
    }

    static Node LinkedList(List<Vec2> pts, int start, int end, bool ccw)
    {
        Node last = null;
        if (ccw == (SignedArea(pts, start, end) > 0))
            for (int i = start; i < end; i++) last = Insert(i, pts[i].X, pts[i].Y, last);
        else
            for (int i = end - 1; i >= start; i--) last = Insert(i, pts[i].X, pts[i].Y, last);
        if (last != null && Equals(last, last.Next)) { Remove(last); last = last.Next; }
        return last;
    }

    static double SignedArea(List<Vec2> pts, int start, int end)
    {
        double sum = 0;
        for (int i = start, j = end - 1; i < end; j = i, i++) sum += (pts[j].X - pts[i].X) * (pts[i].Y + pts[j].Y);
        return sum;
    }

    static Node Filter(Node start, Node end = null)
    {
        if (start == null) return start;
        end ??= start;
        var p = start; bool again;
        do
        {
            again = false;
            if (!p.Steiner && (Equals(p, p.Next) || Area(p.Prev, p, p.Next) == 0))
            {
                Remove(p);
                p = end = p.Prev;
                if (p == p.Next) break;
                again = true;
            }
            else p = p.Next;
        } while (again || p != end);
        return end;
    }

    static void EarcutLinked(Node ear, List<int> tris, double minX, double minY, double inv, int pass)
    {
        if (ear == null) return;
        if (pass == 0 && inv != 0) IndexCurve(ear, minX, minY, inv);
        var stop = ear;
        int guard = 0;
        while (ear.Prev != ear.Next && guard++ < 10_000_000)
        {
            var prev = ear.Prev; var next = ear.Next;
            if (inv != 0 ? IsEarHashed(ear, minX, minY, inv) : IsEar(ear))
            {
                tris.Add(prev.I); tris.Add(ear.I); tris.Add(next.I);
                Remove(ear);
                ear = next.Next; stop = next.Next;
                continue;
            }
            ear = next;
            if (ear == stop)
            {
                if (pass == 0) EarcutLinked(Filter(ear), tris, minX, minY, inv, 1);
                else if (pass == 1) { ear = CureLocalIntersections(Filter(ear), tris); EarcutLinked(ear, tris, minX, minY, inv, 2); }
                else if (pass == 2) SplitEarcut(ear, tris, minX, minY, inv);
                break;
            }
        }
    }

    static bool IsEar(Node ear)
    {
        Node a = ear.Prev, b = ear, c = ear.Next;
        if (Area(a, b, c) >= 0) return false;
        double x0 = Math.Min(a.X, Math.Min(b.X, c.X)), y0 = Math.Min(a.Y, Math.Min(b.Y, c.Y));
        double x1 = Math.Max(a.X, Math.Max(b.X, c.X)), y1 = Math.Max(a.Y, Math.Max(b.Y, c.Y));
        var p = c.Next;
        while (p != a)
        {
            if (p.X >= x0 && p.X <= x1 && p.Y >= y0 && p.Y <= y1 && PointInTriangle(a.X, a.Y, b.X, b.Y, c.X, c.Y, p.X, p.Y) && Area(p.Prev, p, p.Next) >= 0) return false;
            p = p.Next;
        }
        return true;
    }

    static bool IsEarHashed(Node ear, double minX, double minY, double inv)
    {
        Node a = ear.Prev, b = ear, c = ear.Next;
        if (Area(a, b, c) >= 0) return false;
        double x0 = Math.Min(a.X, Math.Min(b.X, c.X)), y0 = Math.Min(a.Y, Math.Min(b.Y, c.Y));
        double x1 = Math.Max(a.X, Math.Max(b.X, c.X)), y1 = Math.Max(a.Y, Math.Max(b.Y, c.Y));
        int minZ = ZOrder(x0, y0, minX, minY, inv), maxZ = ZOrder(x1, y1, minX, minY, inv);
        var p = ear.PrevZ; var n = ear.NextZ;
        bool Blocks(Node q) => q.X >= x0 && q.X <= x1 && q.Y >= y0 && q.Y <= y1 && q != a && q != c
                               && PointInTriangle(a.X, a.Y, b.X, b.Y, c.X, c.Y, q.X, q.Y) && Area(q.Prev, q, q.Next) >= 0;
        while (p != null && p.Z >= minZ && n != null && n.Z <= maxZ)
        {
            if (Blocks(p)) return false; p = p.PrevZ;
            if (Blocks(n)) return false; n = n.NextZ;
        }
        while (p != null && p.Z >= minZ) { if (Blocks(p)) return false; p = p.PrevZ; }
        while (n != null && n.Z <= maxZ) { if (Blocks(n)) return false; n = n.NextZ; }
        return true;
    }

    static Node CureLocalIntersections(Node start, List<int> tris)
    {
        var p = start;
        do
        {
            Node a = p.Prev, b = p.Next.Next;
            if (!Equals(a, b) && Intersects(a, p, p.Next, b) && LocallyInside(a, b) && LocallyInside(b, a))
            {
                tris.Add(a.I); tris.Add(p.I); tris.Add(b.I);
                Remove(p); Remove(p.Next);
                p = start = b;
            }
            p = p.Next;
        } while (p != start);
        return Filter(p);
    }

    static void SplitEarcut(Node start, List<int> tris, double minX, double minY, double inv)
    {
        var a = start;
        do
        {
            var b = a.Next.Next;
            while (b != a.Prev)
            {
                if (a.I != b.I && IsValidDiagonal(a, b))
                {
                    var c = Split(a, b);
                    a = Filter(a, a.Next); c = Filter(c, c.Next);
                    EarcutLinked(a, tris, minX, minY, inv, 0);
                    EarcutLinked(c, tris, minX, minY, inv, 0);
                    return;
                }
                b = b.Next;
            }
            a = a.Next;
        } while (a != start);
    }

    static Node EliminateHoles(List<Vec2> pts, List<int> holeStarts, Node outer)
    {
        var queue = new List<Node>();
        for (int i = 0; i < holeStarts.Count; i++)
        {
            int s = holeStarts[i], e = i < holeStarts.Count - 1 ? holeStarts[i + 1] : pts.Count;
            var list = LinkedList(pts, s, e, false);
            if (list == null) continue;
            if (list == list.Next) list.Steiner = true;
            queue.Add(LeftMost(list));
        }
        queue.Sort((p, q) => p.X.CompareTo(q.X));
        foreach (var h in queue) outer = EliminateHole(h, outer);
        return outer;
    }

    static Node EliminateHole(Node hole, Node outer)
    {
        var bridge = FindHoleBridge(hole, outer);
        if (bridge == null) return outer;
        var rev = Split(bridge, hole);
        Filter(rev, rev.Next);
        return Filter(bridge, bridge.Next);
    }

    static Node FindHoleBridge(Node hole, Node outer)
    {
        var p = outer; double hx = hole.X, hy = hole.Y, qx = double.NegativeInfinity; Node m = null;
        do
        {
            if (hy <= p.Y && hy >= p.Next.Y && p.Next.Y != p.Y)
            {
                var x = p.X + (hy - p.Y) * (p.Next.X - p.X) / (p.Next.Y - p.Y);
                if (x <= hx && x > qx)
                {
                    qx = x;
                    m = p.X < p.Next.X ? p : p.Next;
                    if (x == hx) return m;
                }
            }
            p = p.Next;
        } while (p != outer);
        if (m == null) return null;
        var stop = m; double mx = m.X, my = m.Y, tanMin = double.PositiveInfinity;
        p = m;
        do
        {
            if (hx >= p.X && p.X >= mx && hx != p.X &&
                PointInTriangle(hy < my ? hx : qx, hy, mx, my, hy < my ? qx : hx, hy, p.X, p.Y))
            {
                var tan = Math.Abs(hy - p.Y) / (hx - p.X);
                if (LocallyInside(p, hole) && (tan < tanMin || (tan == tanMin && (p.X > m.X || (p.X == m.X && SectorContainsSector(m, p))))))
                { m = p; tanMin = tan; }
            }
            p = p.Next;
        } while (p != stop);
        return m;
    }

    static bool SectorContainsSector(Node m, Node p) => Area(m.Prev, m, p.Prev) < 0 && Area(p.Next, m, m.Next) < 0;

    static void IndexCurve(Node start, double minX, double minY, double inv)
    {
        var p = start;
        do
        {
            if (p.Z == 0) p.Z = ZOrder(p.X, p.Y, minX, minY, inv);
            p.PrevZ = p.Prev; p.NextZ = p.Next; p = p.Next;
        } while (p != start);
        p.PrevZ.NextZ = null; p.PrevZ = null;
        SortLinked(p);
    }

    static Node SortLinked(Node list)
    {
        int inSize = 1, numMerges;
        do
        {
            var p = list; list = null; Node tail = null; numMerges = 0;
            while (p != null)
            {
                numMerges++;
                var q = p; int pSize = 0;
                for (int i = 0; i < inSize; i++) { pSize++; q = q.NextZ; if (q == null) break; }
                int qSize = inSize;
                while (pSize > 0 || (qSize > 0 && q != null))
                {
                    Node e;
                    if (pSize != 0 && (qSize == 0 || q == null || p.Z <= q.Z)) { e = p; p = p.NextZ; pSize--; }
                    else { e = q; q = q.NextZ; qSize--; }
                    if (tail != null) tail.NextZ = e; else list = e;
                    e.PrevZ = tail; tail = e;
                }
                p = q;
            }
            tail.NextZ = null;
            inSize *= 2;
        } while (numMerges > 1);
        return list;
    }

    static int ZOrder(double x0, double y0, double minX, double minY, double inv)
    {
        int x = (int)((x0 - minX) * inv), y = (int)((y0 - minY) * inv);
        x = (x | (x << 8)) & 0x00FF00FF; x = (x | (x << 4)) & 0x0F0F0F0F; x = (x | (x << 2)) & 0x33333333; x = (x | (x << 1)) & 0x55555555;
        y = (y | (y << 8)) & 0x00FF00FF; y = (y | (y << 4)) & 0x0F0F0F0F; y = (y | (y << 2)) & 0x33333333; y = (y | (y << 1)) & 0x55555555;
        return x | (y << 1);
    }

    static Node LeftMost(Node start)
    {
        Node p = start, l = start;
        do { if (p.X < l.X || (p.X == l.X && p.Y < l.Y)) l = p; p = p.Next; } while (p != start);
        return l;
    }

    static bool PointInTriangle(double ax, double ay, double bx, double by, double cx, double cy, double px, double py) =>
        (cx - px) * (ay - py) >= (ax - px) * (cy - py) && (ax - px) * (by - py) >= (bx - px) * (ay - py) && (bx - px) * (cy - py) >= (cx - px) * (by - py);

    static bool IsValidDiagonal(Node a, Node b) =>
        a.Next.I != b.I && a.Prev.I != b.I && !IntersectsPolygon(a, b) &&
        ((LocallyInside(a, b) && LocallyInside(b, a) && MiddleInside(a, b) && (Area(a.Prev, a, b.Prev) != 0 || Area(a, b.Prev, b) != 0))
         || (Equals(a, b) && Area(a.Prev, a, a.Next) > 0 && Area(b.Prev, b, b.Next) > 0));

    static double Area(Node p, Node q, Node r) => (q.Y - p.Y) * (r.X - q.X) - (q.X - p.X) * (r.Y - q.Y);
    static bool Equals(Node a, Node b) => a.X == b.X && a.Y == b.Y;
    static int Sign(double v) => v > 0 ? 1 : v < 0 ? -1 : 0;

    static bool Intersects(Node p1, Node q1, Node p2, Node q2)
    {
        int o1 = Sign(Area(p1, q1, p2)), o2 = Sign(Area(p1, q1, q2)), o3 = Sign(Area(p2, q2, p1)), o4 = Sign(Area(p2, q2, q1));
        if (o1 != o2 && o3 != o4) return true;
        if (o1 == 0 && OnSegment(p1, p2, q1)) return true;
        if (o2 == 0 && OnSegment(p1, q2, q1)) return true;
        if (o3 == 0 && OnSegment(p2, p1, q2)) return true;
        if (o4 == 0 && OnSegment(p2, q1, q2)) return true;
        return false;
    }

    static bool OnSegment(Node p, Node q, Node r) =>
        q.X <= Math.Max(p.X, r.X) && q.X >= Math.Min(p.X, r.X) && q.Y <= Math.Max(p.Y, r.Y) && q.Y >= Math.Min(p.Y, r.Y);

    static bool IntersectsPolygon(Node a, Node b)
    {
        var p = a;
        do
        {
            if (p.I != a.I && p.Next.I != a.I && p.I != b.I && p.Next.I != b.I && Intersects(p, p.Next, a, b)) return true;
            p = p.Next;
        } while (p != a);
        return false;
    }

    static bool LocallyInside(Node a, Node b) =>
        Area(a.Prev, a, a.Next) < 0 ? Area(a, b, a.Next) >= 0 && Area(a, a.Prev, b) >= 0 : Area(a, b, a.Prev) < 0 || Area(a, a.Next, b) < 0;

    static bool MiddleInside(Node a, Node b)
    {
        var p = a; bool inside = false; double px = (a.X + b.X) / 2, py = (a.Y + b.Y) / 2;
        do
        {
            if ((p.Y > py) != (p.Next.Y > py) && p.Next.Y != p.Y && px < (p.Next.X - p.X) * (py - p.Y) / (p.Next.Y - p.Y) + p.X) inside = !inside;
            p = p.Next;
        } while (p != a);
        return inside;
    }

    static Node Split(Node a, Node b)
    {
        var a2 = new Node(a.I, a.X, a.Y); var b2 = new Node(b.I, b.X, b.Y); var an = a.Next; var bp = b.Prev;
        a.Next = b; b.Prev = a;
        a2.Next = an; an.Prev = a2;
        b2.Next = a2; a2.Prev = b2;
        bp.Next = b2; b2.Prev = bp;
        return b2;
    }

    static Node Insert(int i, double x, double y, Node last)
    {
        var p = new Node(i, x, y);
        if (last == null) { p.Prev = p; p.Next = p; }
        else { p.Next = last.Next; p.Prev = last; last.Next.Prev = p; last.Next = p; }
        return p;
    }

    static void Remove(Node p)
    {
        p.Next.Prev = p.Prev; p.Prev.Next = p.Next;
        if (p.PrevZ != null) p.PrevZ.NextZ = p.NextZ;
        if (p.NextZ != null) p.NextZ.PrevZ = p.PrevZ;
    }
}
