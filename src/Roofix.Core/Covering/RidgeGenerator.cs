using Roofix.Core.Catalog;
using Roofix.Core.Generation;
using Roofix.Core.Geometry;
using Roofix.Core.Model;
using Roofix.Core.Settings;

namespace Roofix.Core.Covering;

/// <summary>
/// Cumeeiras e espigões em peças 3D: perfil conforme a telha (capa, angular, trapezoidal, plana), sobreposição com degrau,
/// arremates de ponta e emboço de argamassa.
/// </summary>
public static class RidgeGenerator
{
    public static GenResult Generate(RoofModel m, RidgeSettings s, CoveringSettings cov, Catalog.Catalog cat)
    {
        var r = new GenResult { Tool = "Cumeeira", RoofKey = m.RoofKey };
        var tile = cat.Tile(cov.Tile);
        if (tile == null) { r.Issues.Add(Issue.Error("SEM_TELHA", "Telha não encontrada no catálogo.")); return r; }
        var edges = m.Edges.Where(e => (e.Type == EdgeType.Cumeeira && s.Ridges) || (e.Type == EdgeType.Espigao && s.Hips))
            .Where(e => e.PlaneIds.Count >= 2 && e.Length > 0.05).ToList();
        if (edges.Count == 0)
        {
            r.Issues.Add(Issue.Warn("SEM_CUMEEIRA", "O telhado não tem cumeeiras/espigões entre duas águas (ou eles foram desligados)."));
            return r;
        }
        var profile = s.Profile switch
        {
            RidgeChoice.Capa => RidgeProfile.Capa,
            RidgeChoice.Angular => RidgeProfile.Angular,
            RidgeChoice.Trapezoidal => RidgeProfile.Trapezoidal,
            RidgeChoice.Plana => RidgeProfile.Plana,
            _ => tile.Ridge
        };
        bool tiles3D = cov.Representation == TileRepresentation.Telhas3D;
        var th = Math.Max(tile.ThicknessM, 0.0015);
        // base das abas: topo das telhas 3D (onda + espessura + degrau) ou a própria face (textura)
        var hb = tiles3D ? tile.WaveHeightM + th * 2.2 + 0.004 : 0.004;
        var ul = !double.IsNaN(s.UsefulLength) && s.UsefulLength > 0.05 ? s.UsefulLength : Math.Max(tile.RidgeUsefulLengthM, 0.1);
        var ov = Math.Max(s.Overlap, 0);
        bool continuous = profile == RidgeProfile.Trapezoidal && tile.Family is TileFamily.Metalica or TileFamily.Sanduiche;
        bool mortar = s.Mortar && tile.Family is TileFamily.Ceramica or TileFamily.Concreto && profile is RidgeProfile.Capa or RidgeProfile.Angular;
        var pt = profile switch { RidgeProfile.Capa => 0.012, RidgeProfile.Angular => tile.Family is TileFamily.Ceramica or TileFamily.Concreto ? 0.012 : Math.Max(th, 0.003), RidgeProfile.Plana => 0.006, _ => 0.0015 };
        var mat = profile == RidgeProfile.Trapezoidal ? (tile.Family == TileFamily.Plastico ? tile.Material : "Roofix Aço galvalume") : tile.Material;

        int ridgePieces = 0, hipPieces = 0, caps = 0;
        double mortarVol = 0, metalLen = 0;
        int k = 0;
        foreach (var e in edges)
        {
            k++;
            var pa = m.Plane(e.PlaneIds[0]); var pb = m.Plane(e.PlaneIds[1]);
            if (pa == null || pb == null) continue;
            // hips: do pé para o alto (a água escorre sobre as emendas)
            var (A, B) = e.Type == EdgeType.Espigao && e.A.Z > e.B.Z ? (e.B, e.A) : (e.A, e.B);
            var L = A.DistanceTo(B);
            var d = (B - A).Normalize();
            var up = Gen.UpFor(d, (pa.Normal + pb.Normal).Normalize());
            var side = Gen.SideFor(d, up);
            Vec2 Wing(RoofPlane p)
            {
                var w = p.Normal.Cross(d).Normalize();
                var probe = p.Frame.ToLocal(e.Mid + w * 0.05);
                if (!Poly2.Contains(p.Local, probe, 1e-4)) w = -w;
                return new Vec2(w.Dot(side), w.Dot(up)).Normalize();
            }
            var wa = Wing(pa); var wb = Wing(pb);
            if (wa.X > wb.X) (wa, wb) = (wb, wa); // wa = lado −X, wb = lado +X
            var cosA = Math.Max(up.Dot(pa.Normal), 0.2);
            var apex = new Vec2(0, hb / cosA);
            var W = Math.Max(tile.RidgeWidthM, 0.1);
            var Lp = apex + wa * (W / 2 / Math.Max(Math.Abs(wa.X), 0.2));
            var Rp = apex + wb * (W / 2 / Math.Max(Math.Abs(wb.X), 0.2));
            var section = RidgeSection(profile, Lp, Rp, apex, tile.RidgeHeightM, pt, s.Detail);
            var cap = RidgeFill(profile, Lp, Rp, apex, tile.RidgeHeightM, s.Detail);
            var step = pt * 1.25 + 0.002;

            var parts = new List<GenElement>();
            if (continuous)
            {
                parts.Add(Gen.Bar("P1", Cat.Cobertura, "Peça de cumeeira", "Cumeeira metálica", A, B, up, new() { section }, mat));
                metalLen += L;
            }
            else
            {
                // peças cerâmicas/concreto são cônicas: a boca larga de cada peça cobre a ponta estreita da anterior
                bool conical = profile == RidgeProfile.Capa && tile.Family is TileFamily.Ceramica or TileFamily.Concreto;
                var tail = conical ? Scale(section, apex, 0.88) : section;
                int n = Math.Max(1, (int)Math.Ceiling(L / ul - 1e-6));
                for (int i = 0; i < n; i++)
                {
                    var t0 = i * ul; var t1 = Math.Min(L, t0 + ul + (i < n - 1 ? ov : 0));
                    if (t1 - t0 < 0.02) continue;
                    var a = A + d * t0 + up * (i == 0 ? 0 : 0.002);
                    var b = A + d * t1;
                    var piece = Gen.Bar($"P{i + 1}", Cat.Cobertura, "Peça de cumeeira", $"Peça {i + 1}", a, b, up, new() { section }, mat);
                    if (conical) { piece.Kind = ShapeKind.Loft; piece.ProfileEnd = tail; }
                    parts.Add(piece);
                }
                if (e.Type == EdgeType.Cumeeira) ridgePieces += parts.Count; else hipPieces += parts.Count;
            }
            // arremates nas pontas livres (empena / pé do espigão)
            if (s.EndCaps && cap.Count >= 3)
            {
                foreach (var (P, dirOut) in new[] { (A, -d), (B, d) })
                {
                    if (!IsFreeEnd(m, e, P)) continue;
                    if (e.Type == EdgeType.Espigao && P.Z > Math.Min(A.Z, B.Z) + 0.05) continue; // espigão: só no pé
                    var c0 = P - dirOut * 0.002; var c1 = P + dirOut * 0.015;
                    parts.Add(Gen.Bar($"T{caps + 1}", Cat.Cobertura, "Arremate de cumeeira", "Arremate de ponta", c0, c1, up, new() { cap }, mat));
                    caps++;
                }
            }
            // emboço: cordão de argamassa sob as abas, dos dois lados
            if (mortar)
            {
                foreach (var (edgePt, w) in new[] { (Lp, wa), (Rp, wb) })
                {
                    var upv = new Vec2(0, 1);
                    // cordão recuado sob a aba: aparece só um friso de ~1 cm entre a peça e as ondas
                    var q = new List<Vec2> { edgePt + w * 0.008 - upv * (hb * 0.75), edgePt - w * 0.05 - upv * (hb * 0.75), edgePt - w * 0.05 + upv * 0.006, edgePt - w * 0.004 + upv * 0.002 };
                    parts.Add(Gen.Bar($"E{parts.Count}", Cat.Cobertura, "Emboço de cumeeira", "Emboço", A, B, up, new() { Poly2.EnsureCcw(q) }, "Roofix Argamassa"));
                    mortarVol += Poly2.Area(q) * L;
                }
            }
            if (parts.Count == 0) continue;
            var el = new GenElement
            {
                Key = $"{(e.Type == EdgeType.Cumeeira ? "CUM" : "ESP")}-{k}", Category = Cat.Cobertura,
                Role = e.Type == EdgeType.Cumeeira ? "Cumeeira de telha" : "Espigão de telha",
                Name = (e.Type == EdgeType.Cumeeira ? "Cumeeira" : "Espigão") + $" {k} · {L:0.00} m", Kind = ShapeKind.Composite, Parts = parts,
                MaterialName = mat, Start = A, End = B, Up = up, LengthM = L, Stage = 6, Color = tile.Color
            };
            el.Data["Peças"] = parts.Count(p => p.Role == "Peça de cumeeira").ToString();
            r.Add(el);
        }

        // capas nas empenas (arremate lateral emboçado)
        int rakePieces = 0;
        if (s.RakeCaps && tiles3D && tile.Family is TileFamily.Ceramica or TileFamily.Concreto)
        {
            int j = 0;
            foreach (var e in m.Edges.Where(e => e.Type == EdgeType.Empena && e.PlaneIds.Count >= 1 && e.Length > 0.3))
            {
                var p = m.Plane(e.PlaneIds[0]);
                if (p == null || p.IsFlat) continue;
                var (A, B) = e.A.Z <= e.B.Z ? (e.A, e.B) : (e.B, e.A);
                var L = A.DistanceTo(B);
                var d = (B - A).Normalize();
                var up = Gen.UpFor(d, p.Normal);
                var side = Gen.SideFor(d, up);
                var inward = p.Normal.Cross(d).Normalize();
                if (!Poly2.Contains(p.Local, p.Frame.ToLocal(e.Mid + inward * 0.1), 1e-4)) inward = -inward;
                var sg = Math.Sign(inward.Dot(side));
                var W = Math.Max(tile.RidgeWidthM, 0.1);
                var cx = sg * W * 0.35; // a capa avança ~15% da largura além da borda, sobre a testeira
                var apexR = new Vec2(cx, hb);
                var Lr = new Vec2(cx - W / 2, hb); var Rr = new Vec2(cx + W / 2, hb);
                var sec = RidgeSection(RidgeProfile.Capa, Lr, Rr, apexR, tile.RidgeHeightM * 0.9, 0.012, s.Detail);
                var tailSec = Scale(sec, apexR, 0.88);
                var parts = new List<GenElement>();
                int n = Math.Max(1, (int)Math.Ceiling(L / ul - 1e-6));
                for (int i = 0; i < n; i++)
                {
                    var t0 = i * ul; var t1 = Math.Min(L, t0 + ul + (i < n - 1 ? ov : 0));
                    if (t1 - t0 < 0.02) continue;
                    var piece = Gen.Bar($"P{i + 1}", Cat.Cobertura, "Capa de empena", $"Capa {i + 1}", A + d * t0 + up * (i == 0 ? 0 : 0.002), A + d * t1, up, new() { sec }, tile.Material);
                    piece.Kind = ShapeKind.Loft; piece.ProfileEnd = tailSec;
                    parts.Add(piece);
                }
                if (s.Mortar)
                {
                    var q = Poly2.EnsureCcw(new List<Vec2> { Lr + new Vec2(sg * 0.01, -hb * 0.75), Lr + new Vec2(sg * 0.06, -hb * 0.75), Lr + new Vec2(sg * 0.06, 0.006), Lr + new Vec2(sg * 0.012, 0.002) });
                    if (sg < 0) q = Poly2.EnsureCcw(new List<Vec2> { Rr + new Vec2(sg * 0.01, -hb * 0.75), Rr + new Vec2(sg * 0.06, -hb * 0.75), Rr + new Vec2(sg * 0.06, 0.006), Rr + new Vec2(sg * 0.012, 0.002) });
                    parts.Add(Gen.Bar("E", Cat.Cobertura, "Emboço de empena", "Emboço", A, B, up, new() { q }, "Roofix Argamassa"));
                    mortarVol += Poly2.Area(q) * L;
                }
                rakePieces += parts.Count(x => x.Role == "Capa de empena");
                r.Add(new GenElement
                {
                    Key = $"EMP-{++j}", Category = Cat.Cobertura, Role = "Capa de empena", Name = $"Capas de empena {j} · {L:0.00} m", Kind = ShapeKind.Composite,
                    Parts = parts, MaterialName = tile.Material, Start = A, End = B, Up = up, LengthM = L, Stage = 6, Color = tile.Color
                });
            }
            if (rakePieces > 0) r.Item("Cumeeira", "Capa de empena (peça)", "un", Math.Ceiling(rakePieces * 1.03), "Cumeeira (peça)");
        }

        bool sheet = continuous || tile.Unit == "m²";
        if (continuous) r.Item("Cumeeira", "Cumeeira metálica", "m", metalLen * 1.05, "Cumeeira metálica");
        else
        {
            r.Item("Cumeeira", tile.Family is TileFamily.Ceramica or TileFamily.Concreto ? "Cumeeira (peça)" : "Cumeeira (chapa)", "un", Math.Ceiling(ridgePieces * 1.03), "Cumeeira (peça)");
            r.Item("Cumeeira", tile.Family is TileFamily.Ceramica or TileFamily.Concreto ? "Espigão (peça)" : "Espigão (chapa)", "un", Math.Ceiling(hipPieces * 1.03), "Espigão (peça)");
        }
        r.Item("Cumeeira", "Arremate de ponta", "un", caps);
        if (mortarVol > 0) r.Item("Cumeeira", "Argamassa de emboço", "m³", mortarVol * 1.15);
        r.Item("Cumeeira", "Cumeeiras e espigões (montagem)", "m", edges.Sum(e => e.Length), "", "Cumeeira de telha");
        r.Summary["Cumeeiras"] = $"{edges.Where(e => e.Type == EdgeType.Cumeeira).Sum(e => e.Length):0.00} m";
        r.Summary["Espigões"] = $"{edges.Where(e => e.Type == EdgeType.Espigao).Sum(e => e.Length):0.00} m";
        r.Summary["Peças"] = sheet && continuous ? $"contínua ({metalLen:0.00} m)" : $"{ridgePieces + hipPieces} un + {caps} arremate(s)";
        r.Summary["Perfil"] = profile.ToString();
        Marks.Assign(r.Elements);
        return r;
    }

    /// <summary>Reduz a seção em torno do ápice (as abas continuam sobre as águas).</summary>
    static List<Vec2> Scale(List<Vec2> sec, Vec2 c, double k) => sec.Select(p => new Vec2(c.X + (p.X - c.X) * k, c.Y + (p.Y - c.Y) * k)).ToList();

    static bool IsFreeEnd(RoofModel m, RoofEdge e, Vec3 p) =>
        !m.Edges.Any(o => o != e && o.Type is EdgeType.Cumeeira or EdgeType.Espigao or EdgeType.Rincao && (o.A.DistanceTo(p) < 0.03 || o.B.DistanceTo(p) < 0.03));

    /// <summary>Seção da peça de cumeeira (laço fechado), em (lateral, para cima) relativo à aresta.</summary>
    public static List<Vec2> RidgeSection(RidgeProfile pr, Vec2 L, Vec2 R, Vec2 apex, double height, double t, DetailLevel d)
    {
        List<Vec2> line;
        switch (pr)
        {
            case RidgeProfile.Capa:
                line = Arch(L, R, apex, height, Sections.ArcSegments(d));
                break;
            case RidgeProfile.Trapezoidal:
                line = new() { L + new Vec2(0, -0.025), L, apex + new Vec2(0, 0.025), R, R + new Vec2(0, -0.025) };
                break;
            default:
                line = new() { L, apex + new Vec2(0, Math.Min(height * 0.25, 0.02)), R };
                break;
        }
        // espessura para baixo (à direita do percurso da esquerda para a direita)
        return Poly2.EnsureCcw(Sections.Thicken(line, t, -1));
    }

    /// <summary>Contorno cheio da peça (para o arremate de ponta).</summary>
    public static List<Vec2> RidgeFill(RidgeProfile pr, Vec2 L, Vec2 R, Vec2 apex, double height, DetailLevel d)
    {
        var line = pr == RidgeProfile.Capa ? Arch(L, R, apex, height, Sections.ArcSegments(d))
            : new List<Vec2> { L, apex + new Vec2(0, Math.Min(height * 0.25, 0.02)), R };
        line.Add(apex - new Vec2(0, Math.Max(apex.Y * 0.5, 0.005)));
        return Poly2.EnsureCcw(Poly2.Clean(line, 1e-5));
    }

    /// <summary>Arco da capa: apoia nas abas e sobe "height" acima do ápice.</summary>
    static List<Vec2> Arch(Vec2 L, Vec2 R, Vec2 apex, double height, int n)
    {
        var res = new List<Vec2>();
        double w = R.X - L.X;
        if (w <= 1e-6) return new() { L, R };
        double Base(double x) => L.Y + (R.Y - L.Y) * (x - L.X) / w;
        // altura da peça medida das abas (peça real: 7–9 cm), sem afundar abaixo do ápice
        var hEff = Math.Max(Math.Max(height, 0.02), apex.Y - Base(0) + 0.03);
        for (int i = 0; i <= n; i++)
        {
            var th = Math.PI - Math.PI * i / n;
            var x = (L.X + R.X) / 2 + w / 2 * Math.Cos(th);
            var y = Base(x) + hEff * Math.Pow(Math.Max(Math.Sin(th), 0), 0.8);
            res.Add(new Vec2(x, y));
        }
        return res;
    }
}
