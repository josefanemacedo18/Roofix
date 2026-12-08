using Roofix.Core.Geometry;
using Roofix.Core.Model;

namespace Roofix.Core.Analysis;

public sealed class AnalyzerOptions
{
    /// <summary>Faces com área menor que isso são descartadas (lascas).</summary>
    public double MinFaceArea { get; set; } = 0.01;
    /// <summary>Inclinação abaixo da qual o plano é tratado como laje plana (graus).</summary>
    public double FlatSlopeDeg { get; set; } = 1.0;
    /// <summary>Tolerância de junção de vértices (m).</summary>
    public double SnapTolerance { get; set; } = Tol.Snap;
    /// <summary>Tolerância angular para fundir faces coplanares (graus).</summary>
    public double CoplanarDeg { get; set; } = 0.5;
}

/// <summary>
/// Lê as faces do telhado, repara a geometria, identifica águas e classifica arestas
/// (beiral, cumeeira, espigão, rincão, empena, encontro).
/// </summary>
public static class RoofAnalyzer
{
    public static RoofModel Analyze(RoofInput input, AnalyzerOptions opt = null)
    {
        opt ??= new AnalyzerOptions();
        var model = new RoofModel
        {
            RoofKey = input.RoofKey,
            Name = input.Name,
            Thickness = input.Thickness,
            LevelElevation = input.LevelElevation,
            GroundElevation = input.GroundElevation,
            Supports = input.Supports?.ToList() ?? new(),
            TrueNorthAngle = input.TrueNorthAngle,
            LatitudeDeg = input.LatitudeDeg,
            CurvedSurfaces = input.CurvedSurfaces?.ToList() ?? new(),
            IsFloor = input.IsFloor
        };

        if (model.CurvedSurfaces.Count > 0)
            model.Issues.Add(Issue.Warn("CURVO", $"{model.CurvedSurfaces.Count} superfície(s) curva(s): apenas áreas e quantitativos serão calculados para elas.",
                "Para gerar estrutura em telhado curvo, divida-o em águas planas (facetas)."));

        // 1) junção de vértices
        var pool = new List<Vec3>();
        Vec3 Snap(Vec3 v)
        {
            foreach (var p in pool) if (p.DistanceTo(v) <= opt.SnapTolerance) return p;
            pool.Add(v); return v;
        }

        var faces = new List<(List<Vec3> Outer, List<List<Vec3>> Holes, Vec3 N)>();
        int discarded = 0, vertical = 0, repaired = 0;
        foreach (var face in input.Faces ?? new())
        {
            if (face == null || face.Count == 0) continue;
            var loops = face.Select(l => CleanLoop(l.Select(Snap).ToList(), opt.SnapTolerance, ref repaired)).Where(l => l.Count >= 3).ToList();
            if (loops.Count == 0) { discarded++; continue; }
            // laço externo = maior área
            loops = loops.OrderByDescending(l => NewellNormal(l).Length).ToList();
            var outer = loops[0];
            var n = NewellNormal(outer);
            var area = n.Length * 0.5;
            if (area < opt.MinFaceArea) { discarded++; continue; }
            n = n.Normalize();
            if (Math.Abs(n.Z) < 0.05) { vertical++; continue; }
            if (n.Z < 0) { outer.Reverse(); n = -n; }
            var holes = loops.Skip(1).ToList();
            faces.Add((outer, holes, n));
        }
        if (discarded > 0) model.Issues.Add(Issue.Info("REPARO_LASCAS", $"{discarded} face(s) degenerada(s) ou muito pequena(s) descartada(s)."));
        if (vertical > 0) model.Issues.Add(Issue.Info("FACES_VERTICAIS", $"{vertical} face(s) vertical(is) ignorada(s) (não são águas)."));
        if (repaired > 0) model.Issues.Add(Issue.Info("REPARO_VERTICES", $"{repaired} vértice(s) duplicado(s) ou colinear(es) removido(s)."));

        // 2) funde faces coplanares adjacentes
        var merged = MergeCoplanar(faces, opt, model);

        // 3) insere vértices T e cria planos
        var allVerts = merged.SelectMany(f => f.Outer).ToList();
        int pid = 0;
        foreach (var f in merged)
        {
            var outer = InsertTVertices(f.Outer, allVerts, opt.SnapTolerance);
            var plane = BuildPlane(++pid, outer, f.Holes, f.N, opt);
            if (plane.Area < opt.MinFaceArea) continue;
            model.Planes.Add(plane);
            foreach (var h in plane.LocalHoles)
                model.Openings.Add(new PlaneOpening { PlaneId = plane.Id, LocalPolygon = h.ToList(), Kind = "Abertura existente", AddTrimmers = true });
        }

        if (model.Planes.Count == 0 && model.CurvedSurfaces.Count == 0)
        {
            model.Issues.Add(Issue.Error("SEM_AGUAS", "Nenhuma água válida foi encontrada no elemento selecionado.",
                "Selecione um telhado, laje ou piso com faces superiores planas."));
            return model;
        }

        // 4) classificação das arestas
        ClassifyEdges(model, opt);

        // 5) contorno (projeção) e direção principal
        var proj = model.Planes.Select(p => (IReadOnlyList<Vec2>)p.ProjectedOuter()).ToList();
        var fp = Poly2.UnionByEdges(proj, opt.SnapTolerance).Where(l => Poly2.SignedArea(l) > 0).ToList();
        if (fp.Count == 0) fp = proj.Select(p => Poly2.EnsureCcw(p)).ToList();
        model.Footprint = fp;
        model.MainDirection = ComputeMainDirection(model);

        Diagnose(model);
        return model;
    }

    static List<Vec3> CleanLoop(List<Vec3> loop, double tol, ref int repaired)
    {
        var l = new List<Vec3>();
        foreach (var v in loop)
            if (l.Count == 0 || l[^1].DistanceTo(v) > tol) l.Add(v); else repaired++;
        if (l.Count > 1 && l[0].DistanceTo(l[^1]) <= tol) { l.RemoveAt(l.Count - 1); repaired++; }
        bool changed = true;
        while (changed && l.Count >= 3)
        {
            changed = false;
            for (int i = 0; i < l.Count; i++)
            {
                var a = l[(i - 1 + l.Count) % l.Count]; var b = l[i]; var c = l[(i + 1) % l.Count];
                if (DistPointSeg(b, a, c) <= tol * 0.5) { l.RemoveAt(i); repaired++; changed = true; break; }
            }
        }
        return l;
    }

    static double DistPointSeg(Vec3 p, Vec3 a, Vec3 b)
    {
        var ab = b - a; var l2 = ab.LengthSq;
        if (l2 < 1e-18) return p.DistanceTo(a);
        var t = Math.Clamp((p - a).Dot(ab) / l2, 0, 1);
        return p.DistanceTo(a + ab * t);
    }

    public static Vec3 NewellNormal(IReadOnlyList<Vec3> l)
    {
        double x = 0, y = 0, z = 0;
        for (int i = 0; i < l.Count; i++)
        {
            var a = l[i]; var b = l[(i + 1) % l.Count];
            x += (a.Y - b.Y) * (a.Z + b.Z);
            y += (a.Z - b.Z) * (a.X + b.X);
            z += (a.X - b.X) * (a.Y + b.Y);
        }
        return new Vec3(x, y, z);
    }

    static List<(List<Vec3> Outer, List<List<Vec3>> Holes, Vec3 N)> MergeCoplanar(
        List<(List<Vec3> Outer, List<List<Vec3>> Holes, Vec3 N)> faces, AnalyzerOptions opt, RoofModel model)
    {
        int n = faces.Count;
        var parent = Enumerable.Range(0, n).ToArray();
        int Find(int i) { while (parent[i] != i) i = parent[i] = parent[parent[i]]; return i; }
        var cosTol = Math.Cos(opt.CoplanarDeg * Math.PI / 180);
        for (int i = 0; i < n; i++)
            for (int j = i + 1; j < n; j++)
            {
                if (faces[i].N.Dot(faces[j].N) < cosTol) continue;
                var pl = Plane3.FromPointNormal(faces[i].Outer[0], faces[i].N);
                if (faces[j].Outer.Any(v => Math.Abs(pl.SignedDistance(v)) > opt.SnapTolerance * 2)) continue;
                if (!ShareEdge(faces[i].Outer, faces[j].Outer, opt.SnapTolerance)) continue;
                parent[Find(i)] = Find(j);
            }
        var groups = Enumerable.Range(0, n).GroupBy(Find).ToList();
        var result = new List<(List<Vec3>, List<List<Vec3>>, Vec3)>();
        int mergedCount = 0;
        foreach (var g in groups)
        {
            var idx = g.ToList();
            if (idx.Count == 1) { result.Add(faces[idx[0]]); continue; }
            var nrm = faces[idx[0]].N;
            var frame = PlaneFrame.FromNormal(faces[idx[0]].Outer[0], nrm);
            var loops2 = idx.Select(i => (IReadOnlyList<Vec2>)faces[i].Outer.Select(frame.ToLocal).ToList()).ToList();
            var union = Poly2.UnionByEdges(loops2, opt.SnapTolerance);
            var outers = union.Where(l => Poly2.SignedArea(l) > 0).OrderByDescending(Poly2.Area).ToList();
            if (outers.Count != 1)
            {
                // não foi possível unir: mantém separado
                foreach (var i in idx) result.Add(faces[i]);
                continue;
            }
            mergedCount += idx.Count - 1;
            var holes = union.Where(l => Poly2.SignedArea(l) < 0).Select(l => l.Select(p => frame.ToWorld(p)).ToList()).ToList();
            holes.AddRange(idx.SelectMany(i => faces[i].Holes));
            result.Add((outers[0].Select(p => frame.ToWorld(p)).ToList(), holes, nrm));
        }
        if (mergedCount > 0)
            model.Issues.Add(Issue.Info("REPARO_COPLANAR", $"{mergedCount} face(s) coplanar(es) unida(s) à água vizinha."));
        return result;
    }

    static bool ShareEdge(List<Vec3> a, List<Vec3> b, double tol)
    {
        for (int i = 0; i < a.Count; i++)
        {
            var a0 = a[i]; var a1 = a[(i + 1) % a.Count];
            for (int j = 0; j < b.Count; j++)
            {
                var b0 = b[j]; var b1 = b[(j + 1) % b.Count];
                // sobreposição colinear com comprimento positivo
                if (DistPointSeg(b0, a0, a1) <= tol && DistPointSeg(b1, a0, a1) <= tol && b0.DistanceTo(b1) > tol) return true;
                if (DistPointSeg(a0, b0, b1) <= tol && DistPointSeg(a1, b0, b1) <= tol && a0.DistanceTo(a1) > tol) return true;
            }
        }
        return false;
    }

    static List<Vec3> InsertTVertices(List<Vec3> loop, List<Vec3> verts, double tol)
    {
        var res = new List<Vec3>();
        for (int i = 0; i < loop.Count; i++)
        {
            var a = loop[i]; var b = loop[(i + 1) % loop.Count];
            res.Add(a);
            var ab = b - a; var l2 = ab.LengthSq;
            if (l2 < 1e-12) continue;
            var inner = new List<(double t, Vec3 v)>();
            foreach (var v in verts)
            {
                if (v.DistanceTo(a) <= tol || v.DistanceTo(b) <= tol) continue;
                if (DistPointSeg(v, a, b) > tol) continue;
                var t = (v - a).Dot(ab) / l2;
                if (t > 1e-6 && t < 1 - 1e-6 && !inner.Any(x => x.v.DistanceTo(v) <= tol)) inner.Add((t, v));
            }
            res.AddRange(inner.OrderBy(x => x.t).Select(x => x.v));
        }
        return res;
    }

    static RoofPlane BuildPlane(int id, List<Vec3> outer, List<List<Vec3>> holes, Vec3 n, AnalyzerOptions opt)
    {
        var frame = PlaneFrame.FromNormal(outer[0], n);
        var local = Poly2.EnsureCcw(outer.Select(frame.ToLocal).ToList());
        // reordena o contorno 3D de acordo com o local (CCW)
        var outer3 = local.Select(p => frame.ToWorld(p)).ToList();
        var lholes = holes.Select(h => h.Select(frame.ToLocal).ToList()).Where(h => h.Count >= 3 && Poly2.Area(h) > Tol.Area).ToList();
        var area = Poly2.Area(local) - lholes.Sum(Poly2.Area);
        var slope = Math.Acos(Math.Clamp(frame.N.Z, -1, 1));
        var flat = slope * 180 / Math.PI < opt.FlatSlopeDeg;
        return new RoofPlane
        {
            Id = id,
            Outer = outer3,
            Holes = lholes.Select(h => h.Select(p => frame.ToWorld(p)).ToList()).ToList(),
            Normal = frame.N,
            Frame = frame,
            Local = local,
            LocalHoles = lholes,
            Area = area,
            ProjectedArea = area * Math.Cos(slope),
            SlopeRad = slope,
            IsFlat = flat,
            Downhill = flat ? Vec3.Zero : frame.N.Horizontal.Normalize(),
            MinZ = outer3.Min(v => v.Z),
            MaxZ = outer3.Max(v => v.Z)
        };
    }

    static void ClassifyEdges(RoofModel model, AnalyzerOptions opt)
    {
        var tol = opt.SnapTolerance;
        var entries = new List<(Vec3 A, Vec3 B, int Plane)>();
        foreach (var p in model.Planes)
            for (int i = 0; i < p.Outer.Count; i++)
                entries.Add((p.Outer[i], p.Outer[(i + 1) % p.Outer.Count], p.Id));

        var used = new bool[entries.Count];
        int nonManifold = 0;
        for (int i = 0; i < entries.Count; i++)
        {
            if (used[i]) continue;
            used[i] = true;
            var e = entries[i];
            var mates = new List<int>();
            for (int j = i + 1; j < entries.Count; j++)
            {
                if (used[j]) continue;
                var f = entries[j];
                bool same = (f.A.DistanceTo(e.A) <= tol && f.B.DistanceTo(e.B) <= tol) || (f.A.DistanceTo(e.B) <= tol && f.B.DistanceTo(e.A) <= tol);
                if (same && f.Plane != e.Plane) { mates.Add(j); used[j] = true; }
            }
            var edge = new RoofEdge { A = e.A, B = e.B };
            edge.PlaneIds.Add(e.Plane);
            foreach (var m in mates) edge.PlaneIds.Add(entries[m].Plane);
            if (edge.PlaneIds.Count > 2) nonManifold++;
            // orienta horizontal/inclinada de baixo para cima
            if (edge.A.Z > edge.B.Z + tol) (edge.A, edge.B) = (edge.B, edge.A);
            edge.Type = Classify(model, edge, tol);
            model.Edges.Add(edge);
        }
        if (nonManifold > 0)
            model.Issues.Add(Issue.Warn("ARESTA_MULTIPLA", $"{nonManifold} aresta(s) compartilhada(s) por mais de duas águas.",
                "Verifique sobreposição de telhados ou faces duplicadas."));
    }

    static EdgeType Classify(RoofModel model, RoofEdge e, double tol)
    {
        var pa = model.Plane(e.PlaneIds[0]);
        if (e.PlaneIds.Count >= 2)
        {
            var pb = model.Plane(e.PlaneIds[1]);
            if (pa.Normal.Dot(pb.Normal) > Math.Cos(0.5 * Math.PI / 180)) return EdgeType.Interna;
            if (pa.IsFlat && pb.IsFlat) return EdgeType.Interna;
            var convex = IsConvex(pa, pb, e);
            if (!convex) return EdgeType.Rincao;
            return e.IsHorizontal ? EdgeType.Cumeeira : EdgeType.Espigao;
        }
        if (pa.IsFlat) return EdgeType.Borda;
        if (e.IsHorizontal)
            return Math.Abs(e.A.Z - pa.MinZ) <= Math.Max(tol, 0.01) ? EdgeType.Beiral : EdgeType.Encontro;
        return EdgeType.Empena;
    }

    /// <summary>Aresta convexa: a água B "cai" para longe do plano de A.</summary>
    static bool IsConvex(RoofPlane a, RoofPlane b, RoofEdge e)
    {
        var dir = (e.B - e.A).Normalize();
        var w = b.Normal.Cross(dir).Normalize();
        var probe = b.Frame.ToLocal(e.Mid + w * 0.01);
        if (!Poly2.Contains(b.Local, probe, 1e-6)) w = -w;
        return a.Normal.Dot(w) < 0;
    }

    static Vec3 ComputeMainDirection(RoofModel m)
    {
        var ridge = m.EdgesOf(EdgeType.Cumeeira).OrderByDescending(e => e.Length).FirstOrDefault();
        Vec3 d;
        if (ridge != null) d = (ridge.B - ridge.A).Horizontal.Normalize();
        else
        {
            var eave = m.Edges.Where(e => e.Type is EdgeType.Beiral or EdgeType.Borda or EdgeType.Encontro)
                .OrderByDescending(e => e.Length).FirstOrDefault();
            if (eave != null) d = (eave.B - eave.A).Horizontal.Normalize();
            else if (m.Footprint.Count > 0)
            {
                var ob = Poly2.OrientedBox(m.Footprint[0]);
                d = ob.Length >= ob.Width ? ob.Axis.ToVec3() : ob.Axis.Perp.ToVec3();
            }
            else d = Vec3.UnitX;
        }
        if (d.IsZero()) d = Vec3.UnitX;
        // forma canônica
        if (d.X < -1e-9 || (Math.Abs(d.X) <= 1e-9 && d.Y < 0)) d = -d;
        return d;
    }

    static void Diagnose(RoofModel m)
    {
        foreach (var p in m.Planes.Where(p => !p.IsFlat && p.SlopePercent > 200))
            m.Issues.Add(Issue.Warn("INCLINACAO_ALTA", $"Água {p.Id} com inclinação muito alta ({p.SlopePercent:0}%).", "Confira se a face é realmente uma água."));
        if (m.Planes.All(p => p.IsFlat))
            m.Issues.Add(Issue.Info("LAJE_PLANA", "Todas as faces são planas: use o módulo Laje e Impermeabilização."));
        var flatMixed = m.Planes.Where(p => p.IsFlat).ToList();
        if (flatMixed.Count > 0 && flatMixed.Count < m.Planes.Count)
            m.Issues.Add(Issue.Warn("PLANO_PLANO", $"{flatMixed.Count} água(s) praticamente plana(s) em telhado inclinado.", "Verifique o caimento mínimo dessas áreas."));
        if (!m.EdgesOf(EdgeType.Beiral).Any() && m.Planes.Any(p => !p.IsFlat))
            m.Issues.Add(Issue.Warn("SEM_BEIRAL", "Nenhum beiral identificado.", "Verifique se as águas terminam em bordas horizontais inferiores."));
        if (m.Supports.Count == 0)
            m.Issues.Add(Issue.Info("SEM_APOIOS", "Nenhuma parede ou viga de apoio detectada sob o telhado.", "O vão será estimado pelo contorno menos o beiral."));
    }

    /// <summary>Estima o beiral (m) pela distância entre beirais e paredes paralelas.</summary>
    public static double? EstimateOverhang(RoofModel m)
    {
        if (m.Supports.Count == 0) return null;
        var values = new List<double>();
        foreach (var e in m.EdgesOf(EdgeType.Beiral))
        {
            var p = m.Plane(e.PlaneIds[0]);
            var mid = e.Mid.XY; var inward = (-p.Downhill).XY.Normalize();
            var dir = (e.B - e.A).XY.Normalize();
            double best = double.MaxValue;
            foreach (var s in m.Supports)
            {
                var sd = (s.B - s.A).Normalize();
                if (Math.Abs(sd.Dot(dir)) < 0.98) continue;
                var d = (s.A - mid).Dot(inward);
                if (d <= 0 || d > 3) continue;
                var outerFace = d - s.Width / 2;
                if (outerFace >= 0 && outerFace < best) best = outerFace;
            }
            if (best < double.MaxValue) values.Add(best);
        }
        if (values.Count == 0) return null;
        values.Sort();
        return Math.Round(values[values.Count / 2], 3);
    }
}

