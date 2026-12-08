using Roofix.Core.Covering;
using Roofix.Core.Generation;
using Roofix.Core.Geometry;
using Roofix.Core.Model;
using Roofix.Core.Settings;

namespace Roofix.Core.Safety;

/// <summary>Segurança e acesso: linha de vida, ancoragens, guarda-corpo, escada marinheiro, alçapão, passarela.</summary>
public static class SafetyGenerator
{
    const string Steel = "Roofix Aço galvanizado";

    // ------------------------------------------------------------------ linha de vida
    public static GenResult Lifeline(RoofModel m, SafetySettings s)
    {
        var r = new GenResult { Tool = "Linha de vida", RoofKey = m.RoofKey };
        var lines = new List<(Vec3 A, Vec3 B)>();
        var ridges = m.EdgesOf(EdgeType.Cumeeira).OrderByDescending(e => e.Length).ToList();
        if (ridges.Count > 0)
        {
            foreach (var e in s.LifelineAllRidges ? ridges : ridges.Take(1))
                if (e.Length >= 1.0) lines.Add((e.A, e.B));
        }
        else if (m.Footprint.Count > 0)
        {
            // laje/uma água: linha ao longo do eixo maior, no centro (ou no topo da água)
            var fp = m.Footprint.OrderByDescending(Poly2.Area).First();
            var (o, ax, len, w) = Poly2.OrientedBoxLong(fp);
            var perp = ax.Perp;
            var a = o + perp * (w / 2) + ax * 0.5; var b = o + perp * (w / 2) + ax * (len - 0.5);
            if (m.Planes.Count == 1 && !m.Planes[0].IsFlat)
            {
                var p = m.Planes[0];
                // ao longo do topo da água
                var top = p.Outer.OrderByDescending(v => v.Z).Take(2).ToList();
                var dir = (top[1] - top[0]).Horizontal.Normalize();
                // 1 m abaixo do topo, recuado 0,5 m das extremidades
                a = (top[0] + p.Downhill * 1.0).XY + dir.XY * 0.5;
                b = (top[1] + p.Downhill * 1.0).XY - dir.XY * 0.5;
            }
            double za = m.SurfaceZ(a.X, a.Y), zb = m.SurfaceZ(b.X, b.Y);
            if (!double.IsNaN(za) && !double.IsNaN(zb) && a.DistanceTo(b) > 1) lines.Add((a.ToVec3(za), b.ToVec3(zb)));
        }
        if (lines.Count == 0)
        {
            r.Issues.Add(Issue.Error("LINHA_VIDA_SEM_TRAJETO", "Não foi possível definir o trajeto da linha de vida.", "Use ancoragens individuais."));
            return r;
        }
        int li = 0; double cable = 0; int anchors = 0;
        foreach (var (A, B) in lines)
        {
            li++;
            var L = A.DistanceTo(B);
            int spans = Math.Max(1, (int)Math.Ceiling(L / s.LifelineMaxSpan - 1e-9));
            Vec3 prevTop = default;
            for (int i = 0; i <= spans; i++)
            {
                var p = Vec3.Lerp(A, B, (double)i / spans);
                var top = p + Vec3.UnitZ * s.LifelinePostHeight;
                var post = Gen.Cyl($"LV{li}-POSTE-{i}", Cat.Seguranca, "Ancoragem de linha de vida", "Poste de linha de vida", p - Vec3.UnitZ * 0.05, top, 0.03, Steel);
                post.Stage = 9; r.Add(post); anchors++;
                if (i > 0)
                {
                    var c = Gen.Cyl($"LV{li}-CABO-{i}", Cat.Seguranca, "Cabo de linha de vida", "Cabo de aço Ø8", prevTop, top, 0.004, Steel);
                    c.Stage = 9; r.Add(c);
                }
                prevTop = top;
            }
            cable += L + 2.0; // folga para terminais
            if (L / spans > s.LifelineMaxSpan + 1e-6) r.Issues.Add(Issue.Warn("LINHA_VIDA_VAO", $"Linha {li}: vão acima do máximo."));
        }
        r.Item("Segurança", "Cabo de linha de vida", "m", cable, "Cabo de linha de vida", "Linha de vida");
        r.Item("Segurança", "Ancoragem de linha de vida", "un", anchors);
        r.Item("Segurança", "Absorvedor de energia", "un", lines.Count);
        r.Item("Segurança", "Tensionador", "un", lines.Count);
        r.Summary["Linhas de vida"] = $"{lines.Count} · {cable:0.0} m de cabo · {anchors} ancoragens";
        r.Issues.Add(Issue.Info("LINHA_VIDA_PROJETO", "Linha de vida gerada como pré-dimensionamento: o sistema deve ser projetado e certificado por profissional habilitado (NR-35)."));
        Marks.Assign(r.Elements);
        return r;
    }

    // ------------------------------------------------------------------ ancoragens individuais
    public static GenResult Anchors(RoofModel m, SafetySettings s, IReadOnlyList<Vec3> points)
    {
        var r = new GenResult { Tool = "Pontos de ancoragem", RoofKey = m.RoofKey };
        int k = 0;
        foreach (var pt in points ?? Array.Empty<Vec3>())
        {
            var z = m.SurfaceZ(pt.X, pt.Y);
            if (double.IsNaN(z)) { r.Issues.Add(Issue.Warn("ANCORAGEM_FORA", "Ponto fora do telhado ignorado.")); continue; }
            k++;
            var b = new Vec3(pt.X, pt.Y, z);
            var el = Gen.Cyl($"ANC-{k}", Cat.Seguranca, "Ponto de ancoragem", "Ponto de ancoragem", b - Vec3.UnitZ * 0.05, b + Vec3.UnitZ * s.AnchorHeight, 0.025, Steel);
            el.Stage = 9; r.Add(el);
        }
        r.Item("Segurança", "Ponto de ancoragem", "un", k);
        r.Summary["Ancoragens"] = k.ToString();
        Marks.Assign(r.Elements);
        return r;
    }

    // ------------------------------------------------------------------ guarda-corpo
    public static GenResult Guardrail(RoofModel m, SafetySettings s)
    {
        var r = new GenResult { Tool = "Guarda-corpo", RoofKey = m.RoofKey };
        var edges = m.Edges.Where(e => (e.Type == EdgeType.Beiral || e.Type == EdgeType.Borda) && e.Length > 0.3
                                       && (s.GuardSides & RoofGeometryHelpers.SideOf(RoofGeometryHelpers.OutwardOf(m, e))) != 0).ToList();
        if (edges.Count == 0) { r.Issues.Add(Issue.Warn("GUARDA_CORPO_SEM_BORDAS", "Nenhuma borda selecionada para guarda-corpo.")); return r; }
        int k = 0, posts = 0; double rail = 0;
        foreach (var e in edges)
        {
            k++;
            var outw = RoofGeometryHelpers.OutwardOf(m, e);
            var inset = -outw * 0.10;
            var a = e.A + inset; var b = e.B + inset;
            var L = a.DistanceTo(b);
            int n = Math.Max(1, (int)Math.Ceiling(L / s.GuardPostSpacing - 1e-9));
            for (int i = 0; i <= n; i++)
            {
                var p = Vec3.Lerp(a, b, (double)i / n);
                var post = Gen.Cyl($"GC{k}-POSTE-{i}", Cat.Seguranca, "Poste de guarda-corpo", "Poste de guarda-corpo", p, p + Vec3.UnitZ * s.GuardHeight, 0.024, Steel);
                post.Stage = 9; r.Add(post); posts++;
            }
            foreach (var (h, nm) in new[] { (s.GuardHeight, "SUP"), (s.GuardMid, "INT") })
            {
                var el = Gen.Cyl($"GC{k}-TRAV-{nm}", Cat.Seguranca, "Travessa de guarda-corpo", "Travessa de guarda-corpo", a + Vec3.UnitZ * h, b + Vec3.UnitZ * h, 0.019, Steel);
                el.Stage = 9; r.Add(el);
            }
            var dir = (b - a).Normalize();
            var toe = Gen.Box($"GC{k}-RODAPE", Cat.Seguranca, "Rodapé de guarda-corpo", "Rodapé de guarda-corpo", Vec3.Lerp(a, b, 0.5) + Vec3.UnitZ * (s.ToeBoard / 2), dir, Vec3.UnitZ, L, s.ToeBoard, 0.02, Steel);
            toe.Stage = 9; r.Add(toe);
            rail += L;
        }
        r.Item("Segurança", "Poste de guarda-corpo", "un", posts, null, null);
        r.Item("Segurança", "Travessa de guarda-corpo", "m", rail * 2, null, "Guarda-corpo");
        r.Item("Segurança", "Rodapé de guarda-corpo", "m", rail);
        r.Summary["Guarda-corpo"] = $"{rail:0.0} m · {posts} postes · h = {s.GuardHeight:0.00} m";
        if (s.GuardHeight < 1.2 - 1e-6) r.Issues.Add(Issue.Warn("GUARDA_CORPO_ALTURA", "Altura do travessão superior abaixo de 1,20 m (NR-18).", fix: "set:Safety.GuardHeight=1.2"));
        Marks.Assign(r.Elements);
        return r;
    }

    // ------------------------------------------------------------------ escada marinheiro
    public static GenResult Ladder(RoofModel m, SafetySettings s, Vec3 point)
    {
        var r = new GenResult { Tool = "Escada marinheiro", RoofKey = m.RoofKey };
        // encontra a borda (beiral/borda) mais próxima do ponto
        var cand = m.Edges.Where(e => e.Type is EdgeType.Beiral or EdgeType.Borda or EdgeType.Empena).ToList();
        if (cand.Count == 0) { r.Issues.Add(Issue.Error("ESCADA_SEM_BORDA", "Não há bordas no telhado para apoiar a escada.")); return r; }
        RoofEdge best = null; double bd = double.MaxValue; double bt = 0;
        foreach (var e in cand)
        {
            var d = (e.B - e.A).XY; var t = Math.Clamp((point.XY - e.A.XY).Dot(d) / Math.Max(d.Dot(d), 1e-12), 0, 1);
            var dist = (e.A.XY + d * t).DistanceTo(point.XY);
            if (dist < bd) { bd = dist; best = e; bt = t; }
        }
        var outw = RoofGeometryHelpers.OutwardOf(m, best);
        var dirE = (best.B - best.A).Horizontal.Normalize();
        var basePt = Vec3.Lerp(best.A, best.B, bt);
        var topZ = basePt.Z;
        var bottomZ = m.GroundElevation;
        if (topZ - bottomZ < 0.5) { r.Issues.Add(Issue.Error("ESCADA_ALTURA", "Altura insuficiente para escada.")); return r; }
        var c = basePt + outw * 0.20;
        var H = topZ - bottomZ;
        var top = topZ + s.LadderExtension;
        foreach (var sg in new[] { -1, 1 })
        {
            var x = c + dirE * (sg * s.LadderWidth / 2);
            var el = Gen.Cyl($"ESC-MONT-{sg}", Cat.Seguranca, "Montante de escada", "Montante de escada", x.WithZ(bottomZ), x.WithZ(top), 0.02, Steel);
            el.Stage = 9; r.Add(el);
        }
        int rungs = 0;
        for (double z = bottomZ + s.RungSpacing; z <= topZ + 1e-6; z += s.RungSpacing)
        {
            rungs++;
            var el = Gen.Cyl($"ESC-DEGRAU-{rungs}", Cat.Seguranca, "Degrau de escada", "Degrau", (c - dirE * (s.LadderWidth / 2)).WithZ(z), (c + dirE * (s.LadderWidth / 2)).WithZ(z), 0.011, Steel);
            el.Stage = 9; r.Add(el);
        }
        double cageLen = 0;
        if (H > s.CageFrom)
        {
            var cageStart = bottomZ + Math.Min(2.0, H * 0.4);
            var R = 0.35;
            int hoops = 0;
            for (double z = cageStart; z <= top + 1e-6; z += 0.9)
            {
                hoops++;
                var cc = c + outw * R;
                var pts = Enumerable.Range(0, 9).Select(i =>
                {
                    var ang = Math.PI * i / 8; // semicírculo pelo lado externo
                    return (cc - dirE * (Math.Cos(ang) * R) + outw * (Math.Sin(ang) * R) - outw * 0).WithZ(z);
                }).ToList();
                for (int i = 0; i < pts.Count - 1; i++)
                {
                    var el = Gen.Cyl($"ESC-GAIOLA-{hoops}-{i}", Cat.Seguranca, "Gaiola de escada", "Arco de gaiola", pts[i], pts[i + 1], 0.008, Steel);
                    el.Stage = 9; r.Add(el);
                }
            }
            for (int j = 0; j < 5; j++)
            {
                var ang = Math.PI * (j + 0.5) / 5;
                var x = c + outw * R - dirE * (Math.Cos(ang) * R) + outw * (Math.Sin(ang) * R);
                var el = Gen.Cyl($"ESC-GAIOLA-VERT-{j}", Cat.Seguranca, "Gaiola de escada", "Barra vertical de gaiola", x.WithZ(cageStart), x.WithZ(top), 0.008, Steel);
                el.Stage = 9; r.Add(el);
            }
            cageLen = top - cageStart;
        }
        r.Item("Segurança", "Escada marinheiro", "m", top - bottomZ, null, "Escada marinheiro");
        r.Item("Segurança", "Gaiola de escada", "m", cageLen);
        r.Summary["Escada"] = $"{H:0.00} m · {rungs} degraus" + (cageLen > 0 ? $" · gaiola {cageLen:0.0} m" : "");
        if (bd > 3) r.Issues.Add(Issue.Info("ESCADA_POSICAO", $"Escada posicionada na borda mais próxima ({bd:0.0} m do ponto clicado)."));
        Marks.Assign(r.Elements);
        return r;
    }

    // ------------------------------------------------------------------ alçapão
    public static GenResult Hatch(RoofModel m, SafetySettings s, Vec3 point)
    {
        var r = new GenResult { Tool = "Alçapão", RoofKey = m.RoofKey };
        var p = m.PlaneAt(point.X, point.Y);
        if (p == null) { r.Issues.Add(Issue.Error("ALCAPAO_FORA", "Ponto fora do telhado.")); return r; }
        var c = p.Frame.ToLocal(new Vec3(point.X, point.Y, p.ZAt(point.X, point.Y)));
        var h = s.HatchSize / 2;
        var rect = new List<Vec2> { c + new Vec2(-h, -h), c + new Vec2(h, -h), c + new Vec2(h, h), c + new Vec2(-h, h) };
        if (!Poly2.RectInside(Poly2.Offset(p.Local, 0.15), p.LocalHoles, rect))
        { r.Issues.Add(Issue.Error("ALCAPAO_ESPACO", "O alçapão não cabe nessa posição.", "Afaste das bordas.")); return r; }
        var w = rect.Select(v => p.Frame.ToWorld(v)).ToList();
        for (int i = 0; i < 4; i++)
        {
            var el = Gen.Bar($"ALC-MOLD-{i}", Cat.Seguranca, "Alçapão", "Moldura de alçapão", w[i] + p.Normal * 0.1, w[(i + 1) % 4] + p.Normal * 0.1, p.Normal, new() { Gen.RectProfile(0.05, 0.2) }, Steel);
            el.Stage = 9; r.Add(el);
        }
        var lid = Gen.Slab("ALC-TAMPA", Cat.Seguranca, "Alçapão", "Tampa de alçapão", w.Select(v => v + p.Normal * 0.2).ToList(), p.Normal, 0.04, Steel);
        lid.Stage = 9; r.Add(lid);
        r.Openings.Add(new OpeningSpec { Key = "ALC", PlanPolygon = w.Select(v => v.XY).ToList() });
        r.PlaneOpenings.Add(new PlaneOpening { PlaneId = p.Id, LocalPolygon = rect, Kind = "Alçapão" });
        r.Item("Segurança", "Alçapão", "un", 1);
        r.Summary["Alçapão"] = $"{s.HatchSize:0.00} × {s.HatchSize:0.00} m";
        Marks.Assign(r.Elements);
        return r;
    }

    // ------------------------------------------------------------------ passarela
    public static GenResult Walkway(RoofModel m, SafetySettings s, IReadOnlyList<Vec3> path)
    {
        var r = new GenResult { Tool = "Passarela", RoofKey = m.RoofKey };
        var pts = (path ?? Array.Empty<Vec3>()).ToList();
        if (pts.Count < 2) { r.Issues.Add(Issue.Error("PASSARELA_PONTOS", "Indique pelo menos dois pontos.")); return r; }
        double total = 0; int k = 0;
        for (int i = 0; i < pts.Count - 1; i++)
        {
            var a2 = pts[i].XY; var b2 = pts[i + 1].XY;
            var L = a2.DistanceTo(b2);
            if (L < 0.2) continue;
            int n = Math.Max(1, (int)Math.Ceiling(L / 1.0));
            for (int j = 0; j < n; j++)
            {
                var p0 = a2 + (b2 - a2) * ((double)j / n); var p1 = a2 + (b2 - a2) * ((double)(j + 1) / n);
                double z0 = m.SurfaceZ(p0.X, p0.Y), z1 = m.SurfaceZ(p1.X, p1.Y);
                if (double.IsNaN(z0) || double.IsNaN(z1)) { r.Issues.Add(Issue.Warn("PASSARELA_FORA", "Trecho fora do telhado ignorado.")); continue; }
                var A = p0.ToVec3(z0 + 0.12); var B = p1.ToVec3(z1 + 0.12);
                var axis = (B - A).Normalize();
                var side = Vec3.UnitZ.Cross(axis).Normalize();
                var up = axis.Cross(side).Normalize();
                k++;
                var el = Gen.Box($"PASS-{k}", Cat.Seguranca, "Passarela", "Passarela", Vec3.Lerp(A, B, 0.5), axis, side, A.DistanceTo(B), s.WalkwayWidth, 0.04, Steel);
                el.AxisY = side; el.Stage = 9;
                el.Data["Up"] = $"{up.X:0.###},{up.Y:0.###},{up.Z:0.###}";
                r.Add(el);
                total += A.DistanceTo(B);
            }
        }
        r.Item("Segurança", "Passarela", "m", total);
        r.Summary["Passarela"] = $"{total:0.0} m × {s.WalkwayWidth:0.00} m";
        Marks.Assign(r.Elements);
        return r;
    }
}
