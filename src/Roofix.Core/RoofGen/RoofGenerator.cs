using Roofix.Core.Generation;
using Roofix.Core.Geometry;
using Roofix.Core.Model;
using Roofix.Core.Settings;

namespace Roofix.Core.RoofGen;

/// <summary>Gerador de telhados (M1): monta especificações de telhado por contorno/extrusão para criação no Revit.</summary>
public static class RoofGenerator
{
    /// <summary>
    /// Encadeia segmentos (eixos de paredes ou linhas) em um contorno fechado.
    /// Cantos são recalculados pela interseção das retas consecutivas, tolerando pequenas folgas e sobreposições.
    /// </summary>
    public static List<Vec2> ChainLoop(IReadOnlyList<(Vec2 A, Vec2 B)> segments, double tol = 0.10)
    {
        var segs = segments.Where(s => s.A.DistanceTo(s.B) > 1e-3).ToList();
        if (segs.Count < 3) return new List<Vec2>();
        var used = new bool[segs.Count];
        var order = new List<(Vec2 A, Vec2 B)> { segs[0] };
        used[0] = true;
        var cur = segs[0].B;
        while (true)
        {
            int best = -1; bool flip = false; double bd = double.MaxValue;
            for (int i = 0; i < segs.Count; i++)
            {
                if (used[i]) continue;
                var da = segs[i].A.DistanceTo(cur); var db = segs[i].B.DistanceTo(cur);
                if (da < bd) { bd = da; best = i; flip = false; }
                if (db < bd) { bd = db; best = i; flip = true; }
            }
            if (best < 0 || bd > tol) break;
            used[best] = true;
            var s = flip ? (segs[best].B, segs[best].A) : segs[best];
            order.Add(s);
            cur = s.Item2;
        }
        if (order.Count < 3 || order[^1].B.DistanceTo(order[0].A) > tol) return new List<Vec2>();
        // cantos pela interseção das retas
        var pts = new List<Vec2>();
        for (int i = 0; i < order.Count; i++)
        {
            var s0 = order[(i - 1 + order.Count) % order.Count]; var s1 = order[i];
            var d0 = s0.B - s0.A; var d1 = s1.B - s1.A;
            var den = d0.Cross(d1);
            if (Math.Abs(den) < 1e-9 * d0.Length * d1.Length) { pts.Add(s1.A); continue; } // colineares
            var t = (s1.A - s0.A).Cross(d1) / den;
            pts.Add(s0.A + d0 * t);
        }
        return Poly2.EnsureCcw(Poly2.Clean(pts));
    }

    /// <summary>Contorno do beiral a partir do contorno base (face externa das paredes ou contorno já do beiral).</summary>
    public static List<Vec2> EaveOutline(List<Vec2> outline, RoofGenSettings s)
    {
        var ccw = Poly2.EnsureCcw(Poly2.Clean(outline));
        if (s.LinesAre == LinesMeaning.ContornoDoBeiral || s.Overhang <= 1e-6) return ccw;
        var o = Poly2.Offset(ccw, -s.Overhang);
        return o.Count >= 3 ? o : ccw;
    }

    static SideFilter SideOfOutward(Vec2 outward)
    {
        if (Math.Abs(outward.X) > Math.Abs(outward.Y)) return outward.X > 0 ? SideFilter.Direita : SideFilter.Esquerda;
        return outward.Y > 0 ? SideFilter.Fundos : SideFilter.Frente;
    }

    public static GenResult Generate(List<Vec2> baseOutline, RoofGenSettings s, double minSlopePct = 0)
    {
        var r = new GenResult { Tool = "Gerar telhado" };
        if (baseOutline == null || baseOutline.Count < 3 || Poly2.Area(baseOutline) < 0.5)
        {
            r.Issues.Add(Issue.Error("TELHADO_CONTORNO", "Contorno inválido ou não fechado.", "Selecione paredes unidas formando um contorno fechado, ou linhas fechadas."));
            return r;
        }
        var fp = EaveOutline(baseOutline, s);
        var slope = Math.Atan(s.SlopePct / 100);
        if (minSlopePct > 0 && s.SlopePct < minSlopePct)
            r.Issues.Add(Issue.Warn("TELHADO_INCLINACAO", $"Inclinação {s.SlopePct:0}% abaixo do mínimo da telha ({minSlopePct:0}%).", fix: $"set:RoofGen.SlopePct={minSlopePct:0}"));
        var (org, axis, len, width) = Poly2.OrientedBoxLong(fp);
        int n = fp.Count;
        Vec2 Outward(int i) { var d = (fp[(i + 1) % n] - fp[i]).Normalize(); return new Vec2(d.Y, -d.X); } // CCW: exterior à direita

        switch (s.Shape)
        {
            case RoofShapeType.UmaAgua:
            {
                var spec = new RoofCreateSpec { Footprint = fp, BaseOffset = s.BaseOffset, Name = "Uma água" };
                // aresta mais longa do lado baixo escolhido; se nenhum, a aresta mais longa paralela ao eixo
                int best = -1; double bl = 0;
                for (int i = 0; i < n; i++)
                {
                    var L = fp[i].DistanceTo(fp[(i + 1) % n]);
                    if ((SideOfOutward(Outward(i)) & s.LowSide) != 0 && L > bl) { bl = L; best = i; }
                }
                if (best < 0) for (int i = 0; i < n; i++) { var L = fp[i].DistanceTo(fp[(i + 1) % n]); if (L > bl) { bl = L; best = i; } }
                spec.EdgeSlopes[best] = slope;
                r.Roofs.Add(spec);
                var depth = Poly2.Bounds(fp.Select(p => new Vec2((p - fp[best]).Dot(-Outward(best)), 0))).Max.X;
                r.Summary["Altura máxima"] = $"{depth * Math.Tan(slope):0.00} m";
                break;
            }
            case RoofShapeType.DuasAguas:
            {
                var spec = new RoofCreateSpec { Footprint = fp, BaseOffset = s.BaseOffset, Name = "Duas águas" };
                for (int i = 0; i < n; i++)
                {
                    var d = (fp[(i + 1) % n] - fp[i]).Normalize();
                    if (Math.Abs(d.Dot(axis)) > Math.Cos(30 * Math.PI / 180)) spec.EdgeSlopes[i] = slope;
                }
                if (spec.EdgeSlopes.Count < 2) for (int i = 0; i < n; i++) spec.EdgeSlopes[i] = slope;
                r.Roofs.Add(spec);
                r.Summary["Altura da cumeeira"] = $"{width / 2 * Math.Tan(slope):0.00} m";
                if (n > 4) r.Issues.Add(Issue.Info("TELHADO_FORMA", "Contorno não retangular: bordas paralelas ao eixo principal recebem inclinação; confira o resultado no Revit."));
                break;
            }
            case RoofShapeType.QuatroAguas:
            {
                var spec = new RoofCreateSpec { Footprint = fp, BaseOffset = s.BaseOffset, Name = "Quatro águas" };
                for (int i = 0; i < n; i++) spec.EdgeSlopes[i] = slope;
                r.Roofs.Add(spec);
                r.Summary["Altura da cumeeira"] = $"{width / 2 * Math.Tan(slope):0.00} m";
                break;
            }
            case RoofShapeType.Mansarda:
            {
                var low = Math.Atan(s.MansardLowerSlopePct / 100);
                var inset = s.MansardBreakHeight / Math.Tan(low);
                var upperFp = Poly2.Offset(fp, inset);
                if (upperFp.Count < 3 || inset * 2 >= width)
                {
                    r.Issues.Add(Issue.Error("MANSARDA_QUEBRA", "Altura da quebra grande demais para a largura do contorno.", fix: $"set:RoofGen.MansardBreakHeight={Math.Max(0.3, width * 0.3 * Math.Tan(low)):0.00}"));
                    return r;
                }
                var lower = new RoofCreateSpec { Footprint = fp, BaseOffset = s.BaseOffset, CutoffOffset = s.BaseOffset + s.MansardBreakHeight, Name = "Mansarda (inferior)" };
                for (int i = 0; i < n; i++) lower.EdgeSlopes[i] = low;
                var upper = new RoofCreateSpec { Footprint = upperFp, BaseOffset = s.BaseOffset + s.MansardBreakHeight, Name = "Mansarda (superior)" };
                for (int i = 0; i < upperFp.Count; i++) upper.EdgeSlopes[i] = slope;
                r.Roofs.Add(lower); r.Roofs.Add(upper);
                var (_, _, _, w2) = Poly2.OrientedBoxLong(upperFp);
                r.Summary["Altura total"] = $"{s.MansardBreakHeight + w2 / 2 * Math.Tan(slope):0.00} m";
                break;
            }
            case RoofShapeType.Shed:
            {
                int k = Math.Max(1, s.ShedCount);
                var perp = axis.Perp;
                // dentes ao longo do eixo principal; cada dente cai para -perp... os sheds se repetem ao longo do eixo
                double step = len / k;
                for (int i = 0; i < k; i++)
                {
                    var a0 = i * step; var a1 = (i + 1) * step;
                    var strip = new List<Vec2>(fp);
                    strip = Poly2.ClipHalfPlane(strip, axis, axis.Dot(org) + a0);
                    strip = Poly2.ClipHalfPlane(strip, -axis, -(axis.Dot(org) + a1));
                    if (strip.Count < 3) continue;
                    strip = Poly2.EnsureCcw(strip);
                    var spec = new RoofCreateSpec { Footprint = strip, BaseOffset = s.BaseOffset, Name = $"Shed {i + 1}" };
                    // aresta baixa: a de menor coordenada no eixo (perpendicular ao eixo), no início da faixa
                    int low = -1; double bestScore = double.MaxValue;
                    for (int j = 0; j < strip.Count; j++)
                    {
                        var A = strip[j]; var B = strip[(j + 1) % strip.Count];
                        var d = (B - A).Normalize();
                        if (Math.Abs(d.Dot(perp)) < 0.9) continue;
                        var sc = ((A + B) * 0.5 - org).Dot(axis);
                        if (sc < bestScore) { bestScore = sc; low = j; }
                    }
                    if (low < 0) continue;
                    spec.EdgeSlopes[low] = slope;
                    r.Roofs.Add(spec);
                    if (s.ShedGlazing)
                    {
                        // pano de vidro vertical na borda alta (fim da faixa)
                        var h = step * Math.Tan(slope);
                        var pA = org + axis * a1; var pB = pA + perp * width;
                        var glass = new List<Vec3> { pA.ToVec3(0), pB.ToVec3(0), pB.ToVec3(h), pA.ToVec3(h) };
                        var el = Gen.Slab($"SHED-VIDRO-{i + 1}", Cat.Vidro, "Vidro de shed", "Fechamento em vidro do shed", glass, (-axis).ToVec3(0), 0.01, "Roofix Vidro");
                        el.Data["RelativoAoNivel"] = "1";
                        el.AreaM2 = width * h;
                        r.Add(el);
                        r.Item("Aberturas", "Vidro laminado", "m²", width * h);
                    }
                }
                r.Summary["Sheds"] = $"{r.Roofs.Count} × {step:0.00} m · altura {step * Math.Tan(slope):0.00} m";
                break;
            }
            case RoofShapeType.Curvo:
            {
                var perp = axis.Perp;
                var a = org; var b = org + perp * width;
                var mid = (a + b) * 0.5;
                r.Roofs.Add(new RoofCreateSpec
                {
                    IsExtrusion = true, Footprint = fp, BaseOffset = s.BaseOffset, Name = "Curvo",
                    ProfileStart = a.ToVec3(0), ProfileEnd = b.ToVec3(0), ProfileMid = mid.ToVec3(s.CurvedRise),
                    ExtrusionDir = axis.ToVec3(0), ExtrusionLength = len
                });
                var R = (Math.Pow(width / 2, 2) + s.CurvedRise * s.CurvedRise) / (2 * s.CurvedRise);
                var ang = 2 * Math.Asin(Math.Min(1, width / 2 / R));
                r.Summary["Raio"] = $"{R:0.00} m";
                r.Summary["Área desenvolvida"] = $"{R * ang * len:0.00} m²";
                break;
            }
        }
        r.Summary["Contorno do beiral"] = $"{Poly2.Area(fp):0.00} m² · {len:0.00} × {width:0.00} m";
        return r;
    }
}
