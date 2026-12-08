using Roofix.Core.Generation;
using Roofix.Core.Geometry;
using Roofix.Core.Model;
using Roofix.Core.Settings;

namespace Roofix.Core.Equipment;

/// <summary>
/// Equipamentos sobre a cobertura: fotovoltaico, caixa d'água, ar-condicionado, mastro e SPDA.
/// Convenção de norte: RoofModel.TrueNorthAngle é o azimute (rad, horário a partir do +Y do projeto) do norte verdadeiro.
/// </summary>
public static class EquipmentGenerator
{
    const double G = 9.81;

    /// <summary>Azimute verdadeiro (rad, 0 = norte, horário) de uma direção horizontal do projeto.</summary>
    public static double TrueAzimuth(RoofModel m, Vec3 dir)
    {
        var a = Math.Atan2(dir.X, dir.Y) - m.TrueNorthAngle;
        while (a < 0) a += 2 * Math.PI;
        while (a >= 2 * Math.PI) a -= 2 * Math.PI;
        return a;
    }

    static double AngleDiff(double a, double b)
    {
        var d = Math.Abs(a - b) % (2 * Math.PI);
        return d > Math.PI ? 2 * Math.PI - d : d;
    }

    /// <summary>Fator aproximado de aproveitamento conforme desvio do azimute ideal e inclinação.</summary>
    public static double OrientationFactor(double deviationRad, double tiltRad, double latitudeDeg)
    {
        var dev = deviationRad * 180 / Math.PI;
        var tilt = tiltRad * 180 / Math.PI;
        var ideal = Math.Abs(latitudeDeg);
        var f = 1.0 - 0.0035 * Math.Abs(tilt - ideal) - 0.0011 * dev * (tilt / 30.0);
        return Math.Clamp(f, 0.55, 1.0);
    }

    // ------------------------------------------------------------------ fotovoltaico
    public static GenResult Photovoltaic(RoofModel m, PvSettings s, Catalog.Catalog cat, IReadOnlyCollection<int> onlyPlanes = null)
    {
        var r = new GenResult { Tool = "Fotovoltaico", RoofKey = m.RoofKey };
        var mod = cat.Pv(s.Module);
        if (mod == null) { r.Issues.Add(Issue.Error("PV_MODULO", "Módulo fotovoltaico não encontrado no catálogo.")); return r; }
        var ideal = m.LatitudeDeg <= 0 ? 0.0 : Math.PI; // hemisfério sul: módulos voltados ao norte
        double totalKwp = 0, totalKwh = 0, railLen = 0; int total = 0;
        var maxDev = s.MaxAzimuthDeviation * Math.PI / 180;
        int pi = 0;
        foreach (var p in m.Planes)
        {
            if (onlyPlanes != null && onlyPlanes.Count > 0 && !onlyPlanes.Contains(p.Id)) continue;
            pi++;
            bool flat = p.IsFlat || p.SlopeDeg < 3;
            double dev = 0;
            if (!flat)
            {
                // módulo "olha" para onde a água desce
                dev = AngleDiff(TrueAzimuth(m, p.Downhill), ideal);
                if (dev > maxDev) continue;
            }
            double du = s.Orientation == PvOrientation.Retrato ? mod.WidthM : mod.HeightM;
            double dv = s.Orientation == PvOrientation.Retrato ? mod.HeightM : mod.WidthM;
            var usable = Poly2.Offset(p.Local, s.Setback);
            if (usable.Count < 3) continue;
            var holes = p.LocalHoles.Select(h => (IReadOnlyList<Vec2>)Poly2.Offset(h, -s.Setback)).Where(h => h.Count >= 3).ToList();
            foreach (var o in m.Openings.Where(o => o.PlaneId == p.Id))
            {
                var h = Poly2.Offset(o.LocalPolygon, -s.Setback);
                if (h.Count >= 3) holes.Add(h);
            }

            // em laje: módulos inclinados em fileiras voltadas para o equador, com afastamento contra sombreamento
            double rowPitch = dv + s.Gap;
            Vec3 U = p.Frame.U, V = p.Frame.V, N = p.Normal;
            double tiltRad = p.SlopeRad;
            if (flat)
            {
                var tilt = s.FlatTiltDeg * Math.PI / 180;
                var sunAlt = Math.Max(10, 90 - Math.Abs(m.LatitudeDeg) - 23.45) * Math.PI / 180;
                var proj = dv * Math.Cos(tilt);
                var shadow = dv * Math.Sin(tilt) / Math.Tan(sunAlt);
                rowPitch = proj + shadow + s.Gap;
                tiltRad = tilt;
            }
            var (mn, mx) = Poly2.Bounds(usable);
            var planeMods = 0;
            for (double v0 = mn.Y; v0 + (flat ? dv * Math.Cos(tiltRad) : dv) <= mx.Y + 1e-9; v0 += rowPitch)
            {
                var v1 = v0 + (flat ? dv * Math.Cos(tiltRad) : dv);
                var starts = new List<double>();
                foreach (var vv in new[] { v0 + 1e-4, v1 - 1e-4 })
                    foreach (var iv in Poly2.ClipLine(usable, holes, new Vec2(0, vv), new Vec2(1, 0)))
                        starts.Add(iv.T0);
                if (starts.Count == 0) continue;
                double uMin = starts.Min();
                int rowCount = 0; double rowStart = double.NaN, rowEnd = 0;
                for (double uu = uMin; uu + du <= mx.X + 1e-9; uu += 0.05)
                {
                    var rect = new List<Vec2> { new(uu, v0), new(uu + du, v0), new(uu + du, v1), new(uu, v1) };
                    if (!Poly2.RectInside(usable, holes, rect)) continue;
                    // posiciona módulo
                    total++; planeMods++; rowCount++;
                    if (double.IsNaN(rowStart)) rowStart = uu;
                    rowEnd = uu + du;
                    var c2 = new Vec2(uu + du / 2, (v0 + v1) / 2);
                    GenElement el;
                    if (!flat)
                    {
                        var c = p.Frame.ToWorld(c2, 0.10 + mod.ThicknessM / 2);
                        el = Gen.Box($"PV-{p.Id}-{total}", Cat.Equipamento, "Módulo fotovoltaico", mod.Name, c, U, V, du, dv, mod.ThicknessM, "Roofix Vidro");
                    }
                    else
                    {
                        // fileira inclinada: eixo Y sobe em direção ao lado oposto ao equador
                        var eq = ideal == 0 ? 0.0 : Math.PI;
                        var az = eq + m.TrueNorthAngle; // direção do equador no projeto
                        var toEq = new Vec3(Math.Sin(az), Math.Cos(az), 0);
                        var axY = (-toEq * Math.Cos(tiltRad) + Vec3.UnitZ * Math.Sin(tiltRad)).Normalize();
                        var axX = axY.Cross(Vec3.UnitZ).Normalize();
                        var basePt = p.Frame.ToWorld(c2);
                        var c = basePt + Vec3.UnitZ * (0.15 + dv * Math.Sin(tiltRad) / 2);
                        el = Gen.Box($"PV-{p.Id}-{total}", Cat.Equipamento, "Módulo fotovoltaico", mod.Name, c, axX, axY, du, dv, mod.ThicknessM, "Roofix Vidro");
                    }
                    el.PlaneId = p.Id; el.Stage = 9; el.MassKg = mod.WeightKg;
                    el.Data["Potência (W)"] = mod.PowerW.ToString("0");
                    r.Add(el);
                    uu += du + s.Gap - 0.05;
                }
                if (rowCount > 0) railLen += 2 * (rowEnd - rowStart + 0.1);
            }
            if (planeMods == 0) continue;
            var kwp = planeMods * mod.PowerW / 1000;
            var f = flat ? 0.97 : OrientationFactor(dev, tiltRad, m.LatitudeDeg);
            var kwh = kwp * 4.5 * 365 * 0.80 * f;
            totalKwp += kwp; totalKwh += kwh;
            var loadKg = planeMods * (mod.WeightKg + du * dv * s.MountingKgM2);
            var q = loadKg * G / 1000 / Math.Max(p.Area, 1e-6);
            r.ExtraLoads[p.Id] = q;
            r.Summary[$"Água {p.Id}"] = $"{planeMods} módulos · {kwp:0.00} kWp · aproveitamento {f * 100:0}%";
        }
        if (total == 0)
        {
            r.Issues.Add(Issue.Warn("PV_NENHUM", "Nenhum módulo coube nas águas com orientação adequada.",
                "Reduza o afastamento das bordas, aumente o desvio máximo do norte ou troque a orientação.", "set:Pv.MaxAzimuthDeviation=180"));
            return r;
        }
        r.Item("Fotovoltaico", mod.Name, "un", total, mod.Name, "Módulo fotovoltaico");
        r.Item("Fotovoltaico", "Trilho fotovoltaico", "m", railLen);
        r.Item("Fotovoltaico", "Gancho fotovoltaico", "un", Math.Ceiling(railLen / s.HookSpacing) + 2);
        r.Item("Fotovoltaico", "Grampo fotovoltaico", "un", total * 2 + 4);
        r.Summary["Módulos"] = total.ToString();
        r.Summary["Potência"] = $"{totalKwp:0.00} kWp";
        r.Summary["Geração estimada"] = $"{totalKwh:0} kWh/ano (~{totalKwh / 12:0} kWh/mês)";
        r.Issues.Add(Issue.Info("PV_CARGA", "Peso dos módulos adicionado como carga permanente nas águas; regenere a estrutura para reverificar."));
        Marks.Assign(r.Elements);
        return r;
    }

    // ------------------------------------------------------------------ verificação de apoio
    static double DistanceToSupport(RoofModel m, Vec2 p, IReadOnlyList<Vec2> extraLines)
    {
        double best = double.MaxValue;
        foreach (var s in m.Supports) best = Math.Min(best, Poly2.DistanceToSegment(p, s.A, s.B));
        if (extraLines != null)
            for (int i = 0; i + 1 < extraLines.Count; i += 2) best = Math.Min(best, Poly2.DistanceToSegment(p, extraLines[i], extraLines[i + 1]));
        return best;
    }

    // ------------------------------------------------------------------ caixa d'água
    public static GenResult WaterTank(RoofModel m, EquipmentSettings s, Catalog.Catalog cat, Vec3 point, double baseZ, IReadOnlyList<Vec2> trussLines = null)
    {
        var r = new GenResult { Tool = "Caixa d'água", RoofKey = m.RoofKey };
        var t = cat.Tank(s.Tank);
        if (t == null) { r.Issues.Add(Issue.Error("CAIXA_CATALOGO", "Caixa d'água não encontrada no catálogo.")); return r; }
        var c = new Vec3(point.X, point.Y, baseZ);
        var tank = Gen.Cyl("CAIXA", Cat.Equipamento, "Caixa d'água", t.Name, c + Vec3.UnitZ * 0.10, c + Vec3.UnitZ * (0.10 + t.HeightM), t.DiameterM / 2, "Roofix PVC");
        tank.Stage = 9; tank.MassKg = t.WeightKg + t.CapacityL; r.Add(tank);
        // base: duas vigas
        foreach (var sg in new[] { -1, 1 })
        {
            var off = new Vec3(0, sg * t.DiameterM * 0.3, 0.05);
            var b = Gen.Box($"CAIXA-BASE-{sg}", Cat.Equipamento, "Base de equipamento", "Base de caixa d'água", c + off, Vec3.UnitX, Vec3.UnitY, t.DiameterM + 0.3, 0.10, 0.10, "Roofix Madeira");
            b.Stage = 9; r.Add(b);
        }
        // verifica altura livre sob o telhado em pontos da borda superior
        double minClear = double.MaxValue;
        for (int i = 0; i < 12; i++)
        {
            var a = i * Math.PI / 6;
            var q = new Vec2(point.X + Math.Cos(a) * t.DiameterM / 2, point.Y + Math.Sin(a) * t.DiameterM / 2);
            var z = m.SurfaceZ(q.X, q.Y);
            if (double.IsNaN(z)) continue;
            minClear = Math.Min(minClear, z - m.Thickness - (baseZ + 0.10 + t.HeightM));
        }
        if (minClear < double.MaxValue && minClear < 0.30)
            r.Issues.Add(Issue.Error("CAIXA_ALTURA", $"Altura livre acima da caixa: {minClear * 100:0} cm (mínimo recomendado 30 cm para tampa e manutenção).", "Mova a caixa para perto da cumeeira ou escolha um modelo mais baixo."));
        var load = (t.WeightKg + t.CapacityL) * G / 1000;
        var d = DistanceToSupport(m, point.XY, trussLines);
        if (d > s.MaxDistanceToSupport)
            r.Issues.Add(Issue.Warn("CAIXA_APOIO", $"Caixa a {d:0.00} m do apoio mais próximo; carga cheia {load:0.0} kN.", "Posicione sobre parede/viga ou preveja vigas de apoio dimensionadas."));
        r.Item("Equipamentos", t.Name, "un", 1, t.Name);
        r.Item("Equipamentos", "Base de equipamento", "m", 2 * (t.DiameterM + 0.3));
        r.Summary["Caixa d'água"] = $"{t.Name} · carga cheia {load:0.0} kN";
        Marks.Assign(r.Elements);
        return r;
    }

    // ------------------------------------------------------------------ ar-condicionado
    public static GenResult AirConditioner(RoofModel m, EquipmentSettings s, Vec3 point, IReadOnlyList<Vec2> trussLines = null)
    {
        var r = new GenResult { Tool = "Ar-condicionado", RoofKey = m.RoofKey };
        var p = m.PlaneAt(point.X, point.Y);
        if (p == null) { r.Issues.Add(Issue.Error("AC_FORA", "Ponto fora do telhado.")); return r; }
        var z = p.ZAt(point.X, point.Y);
        var dir = p.IsFlat ? Vec3.UnitX : p.Frame.U;
        var side = Vec3.UnitZ.Cross(dir).Normalize();
        // base nivelada: suportes do telhado até a cota mais alta sob a base
        var corners = new[] { -1, 1 }.SelectMany(a => new[] { -1, 1 }.Select(b => point + dir * (a * s.AcWidth / 2 + a * 0.1) + side * (b * s.AcDepth / 2 + b * 0.1))).ToList();
        var zs = corners.Select(q => m.SurfaceZ(q.X, q.Y)).Where(v => !double.IsNaN(v)).DefaultIfEmpty(z).ToList();
        var topBase = zs.Max() + 0.15;
        int k = 0;
        foreach (var q in corners)
        {
            var zq = m.SurfaceZ(q.X, q.Y); if (double.IsNaN(zq)) zq = z;
            var el = Gen.Box($"AC-PE-{++k}", Cat.Equipamento, "Base de equipamento", "Suporte de condensadora", new Vec3(q.X, q.Y, (zq + topBase) / 2), dir, side, 0.05, 0.05, Math.Max(topBase - zq, 0.02), "Roofix Aço galvanizado");
            el.Stage = 9; // eixo Z do box = X×Y = dir×side = vertical
            r.Add(el);
        }
        var unit = Gen.Box("AC-UNIDADE", Cat.Equipamento, "Ar-condicionado", "Condensadora", new Vec3(point.X, point.Y, topBase + s.AcHeight / 2), dir, side, s.AcWidth, s.AcDepth, s.AcHeight, "Roofix Aço galvanizado");
        unit.Stage = 9; unit.MassKg = s.AcWeight; r.Add(unit);
        var d = DistanceToSupport(m, point.XY, trussLines);
        if (d > s.MaxDistanceToSupport)
            r.Issues.Add(Issue.Warn("AC_APOIO", $"Condensadora a {d:0.00} m do apoio mais próximo ({s.AcWeight:0} kg).", "Apoie sobre tesoura/viga ou laje."));
        if (!p.IsFlat && p.SlopePercent > 50) r.Issues.Add(Issue.Warn("AC_INCLINACAO", "Água muito inclinada para condensadora; prefira laje técnica."));
        r.Item("Equipamentos", "Unidade de ar-condicionado (base)", "un", 1);
        r.Summary["Ar-condicionado"] = $"{s.AcWidth:0.00}×{s.AcDepth:0.00}×{s.AcHeight:0.00} m · {s.AcWeight:0} kg";
        Marks.Assign(r.Elements);
        return r;
    }

    // ------------------------------------------------------------------ mastro / antena
    public static GenResult Mast(RoofModel m, EquipmentSettings s, Vec3 point)
    {
        var r = new GenResult { Tool = "Mastro", RoofKey = m.RoofKey };
        var z = m.SurfaceZ(point.X, point.Y);
        if (double.IsNaN(z)) { r.Issues.Add(Issue.Error("MASTRO_FORA", "Ponto fora do telhado.")); return r; }
        var b = new Vec3(point.X, point.Y, z);
        var top = b + Vec3.UnitZ * s.MastHeight;
        var mast = Gen.Cyl("MASTRO", Cat.Equipamento, "Mastro", "Mastro", b - Vec3.UnitZ * 0.1, top, s.MastDiameter / 2, "Roofix Aço galvanizado");
        mast.Stage = 9; r.Add(mast);
        double guys = 0;
        if (s.MastGuys)
        {
            var att = b + Vec3.UnitZ * (s.MastHeight * 0.75);
            var rad = Math.Max(1.0, s.MastHeight * 0.5);
            for (int i = 0; i < 3; i++)
            {
                var a = i * 2 * Math.PI / 3 + Math.PI / 2;
                var g2 = point.XY + new Vec2(Math.Cos(a), Math.Sin(a)) * rad;
                var gz = m.SurfaceZ(g2.X, g2.Y);
                if (double.IsNaN(gz)) { r.Issues.Add(Issue.Warn("MASTRO_ESTAI", $"Estai {i + 1} cai fora do telhado.", "Mova o mastro para o interior.")); continue; }
                var g = g2.ToVec3(gz);
                var el = Gen.Cyl($"MASTRO-ESTAI-{i}", Cat.Equipamento, "Estai", "Estai", att, g, 0.003, "Roofix Aço galvanizado");
                el.Stage = 9; r.Add(el);
                guys += att.DistanceTo(g);
            }
        }
        r.Item("Equipamentos", "Mastro", "m", s.MastHeight + 0.1);
        r.Item("Equipamentos", "Estai", "m", guys);
        r.Item("Passagens", "Rufo de passagem", "m", Math.PI * s.MastDiameter + 0.1, "Rufo de passagem", "Rufo");
        r.Summary["Mastro"] = $"{s.MastHeight:0.0} m · Ø{s.MastDiameter * 1000:0} mm";
        Marks.Assign(r.Elements);
        return r;
    }

    // ------------------------------------------------------------------ SPDA (gaiola de Faraday)
    public static (double Mesh, double DownSpacing) SpdaParams(SpdaLevel l) => l switch
    {
        SpdaLevel.I => (5, 10), SpdaLevel.II => (10, 10), SpdaLevel.III => (15, 15), _ => (20, 20)
    };

    public static GenResult Spda(RoofModel m, SpdaSettings s)
    {
        var r = new GenResult { Tool = "SPDA", RoofKey = m.RoofKey };
        var (mesh, downSp) = SpdaParams(s.Level);
        var segs = new List<(Vec3 A, Vec3 B, string Kind)>();
        const double lift = 0.05;
        // cumeeiras, espigões e bordas
        foreach (var e in m.Edges)
        {
            if (e.Type is EdgeType.Cumeeira or EdgeType.Espigao) segs.Add((e.A, e.B, "Captação"));
            else if (e.Type is EdgeType.Beiral or EdgeType.Empena or EdgeType.Borda) segs.Add((e.A, e.B, "Perímetro"));
        }
        // malha transversal em cada água (linhas no sentido da inclinação)
        foreach (var p in m.Planes)
        {
            var (mn, mx) = Poly2.Bounds(p.Local);
            var w = mx.X - mn.X;
            int n = (int)Math.Ceiling(w / mesh - 1e-9);
            for (int i = 1; i < n; i++)
            {
                var u = mn.X + w * i / n;
                foreach (var iv in Poly2.ClipLine(p.Local, p.LocalHoles, new Vec2(u, 0), new Vec2(0, 1)))
                    segs.Add((p.Frame.ToWorld(new Vec2(u, iv.T0)), p.Frame.ToWorld(new Vec2(u, iv.T1)), "Malha"));
            }
            var hgt = mx.Y - mn.Y;
            int nv = (int)Math.Ceiling(hgt / mesh - 1e-9);
            for (int i = 1; i < nv; i++)
            {
                var v = mn.Y + hgt * i / nv;
                foreach (var iv in Poly2.ClipLine(p.Local, p.LocalHoles, new Vec2(0, v), new Vec2(1, 0)))
                    segs.Add((p.Frame.ToWorld(new Vec2(iv.T0, v)), p.Frame.ToWorld(new Vec2(iv.T1, v)), "Malha"));
            }
        }
        int k = 0; double roofLen = 0; int captors = 0, fixings = 0;
        foreach (var (A, B, kind) in segs)
        {
            var L = A.DistanceTo(B);
            if (L < 0.05) continue;
            k++;
            var a = A + Vec3.UnitZ * lift; var b = B + Vec3.UnitZ * lift;
            var el = Gen.Cyl($"SPDA-C-{k}", Cat.Spda, "Condutor SPDA", $"Condutor de captação ({kind})", a, b, 0.004, "Roofix Cobre");
            el.Stage = 9; r.Add(el);
            roofLen += L;
            fixings += (int)Math.Ceiling(L / s.FixingSpacing);
            if (kind != "Malha")
            {
                int nc = Math.Max(1, (int)Math.Floor(L / s.CaptorSpacing));
                for (int i = 0; i <= nc; i++)
                {
                    var q = Vec3.Lerp(a, b, (double)i / nc);
                    captors++;
                    var c = Gen.Cyl($"SPDA-T-{captors}", Cat.Spda, "Captor SPDA", "Terminal aéreo", q, q + Vec3.UnitZ * s.CaptorHeight, 0.005, "Roofix Cobre");
                    c.Stage = 9; r.Add(c);
                }
            }
        }
        // descidas no perímetro do contorno
        int downs = 0; double downLen = 0;
        foreach (var fp in m.Footprint)
        {
            var per = Poly2.Perimeter(fp);
            int n = Math.Max(2, (int)Math.Ceiling(per / downSp - 1e-9));
            var pts = PointsAlong(fp, n);
            foreach (var q in pts)
            {
                // cota do telhado no ponto (levemente para dentro)
                var inside = Poly2.NearestInside(fp, q, 0.05);
                var z = m.SurfaceZ(inside.X, inside.Y);
                if (double.IsNaN(z)) z = m.MinZ;
                downs++;
                var el = Gen.Cyl($"SPDA-D-{downs}", Cat.Spda, "Descida SPDA", "Condutor de descida", q.ToVec3(z), q.ToVec3(m.GroundElevation), 0.004, "Roofix Cobre");
                el.Stage = 9; r.Add(el);
                downLen += z - m.GroundElevation + 0.5;
            }
        }
        r.Item("SPDA", $"Condutor SPDA ({s.ConductorMaterial})", "m", (roofLen + downLen) * 1.05, "Condutor SPDA", "Condutor SPDA");
        r.Item("SPDA", "Captor SPDA", "un", captors);
        r.Item("SPDA", "Fixador SPDA", "un", fixings + (int)Math.Ceiling(downLen / s.FixingSpacing));
        r.Item("SPDA", "Haste de aterramento", "un", downs);
        r.Item("SPDA", "Caixa de inspeção SPDA", "un", downs);
        r.Summary["Nível"] = $"{s.Level} · malha {mesh:0}×{mesh * 2:0} m máx. · descidas a cada {downSp:0} m";
        r.Summary["Captação"] = $"{roofLen:0.0} m · {captors} terminais";
        r.Summary["Descidas"] = $"{downs} · {downLen:0.0} m";
        r.Issues.Add(Issue.Info("SPDA_PROJETO", "SPDA gerado por método das malhas (NBR 5419-3) como pré-projeto; a análise de risco e o projeto final cabem a profissional habilitado."));
        Marks.Assign(r.Elements);
        return r;
    }

    /// <summary>n pontos igualmente espaçados ao longo do perímetro, começando nos cantos quando possível.</summary>
    public static List<Vec2> PointsAlong(IReadOnlyList<Vec2> poly, int n)
    {
        var per = Poly2.Perimeter(poly);
        var res = new List<Vec2>();
        if (per <= 0 || n <= 0) return res;
        var step = per / n;
        double acc = 0, next = 0;
        for (int i = 0; i < poly.Count && res.Count < n; i++)
        {
            var a = poly[i]; var b = poly[(i + 1) % poly.Count];
            var L = a.DistanceTo(b);
            while (next <= acc + L + 1e-9 && res.Count < n)
            {
                var t = L < 1e-12 ? 0 : (next - acc) / L;
                res.Add(a + (b - a) * Math.Clamp(t, 0, 1));
                next += step;
            }
            acc += L;
        }
        return res;
    }
}
