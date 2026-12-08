using Roofix.Core.Generation;
using Roofix.Core.Geometry;
using Roofix.Core.Model;
using Roofix.Core.Settings;

namespace Roofix.Core.FlatRoof;

/// <summary>Laje de cobertura: caimento, ralos, impermeabilização, proteção e juntas.</summary>
public static class FlatRoofGenerator
{
    public static GenResult Generate(RoofModel m, FlatRoofSettings s, Catalog.Catalog cat)
    {
        var r = new GenResult { Tool = "Laje", RoofKey = m.RoofKey };
        var flats = m.Planes.Where(p => p.IsFlat || p.SlopePercent < 5).ToList();
        if (flats.Count == 0)
        {
            r.Issues.Add(Issue.Error("LAJE_SEM_PLANO", "Nenhuma área plana (inclinação < 5%) no elemento selecionado.", "Selecione uma laje, piso ou telhado plano."));
            return r;
        }
        if (flats.Count < m.Planes.Count) r.Issues.Add(Issue.Info("LAJE_PARCIAL", $"{m.Planes.Count - flats.Count} água(s) inclinada(s) ignorada(s)."));
        var wp = cat.Layer(s.Waterproofing);
        if (wp == null) r.Issues.Add(Issue.Warn("SEM_IMPERM", "Sistema de impermeabilização não encontrado no catálogo."));

        double totalArea = 0, totalPer = 0, screedVol = 0, joints = 0;
        int drainCount = 0;
        var drainSection = Math.PI * Math.Pow(s.DrainDiameter * 100 / 2, 2);
        foreach (var p in flats)
        {
            var poly = p.ProjectedOuter();
            poly = Poly2.EnsureCcw(poly);
            var holes = p.Holes.Select(h => h.Select(v => v.XY).ToList()).ToList();
            var A = p.ProjectedArea; var per = Poly2.Perimeter(poly);
            totalArea += A; totalPer += per;
            var z = p.MaxZ;
            int n = Math.Max(1, Math.Max((int)Math.Ceiling(A / s.MaxAreaPerDrain - 1e-9), (int)Math.Ceiling(A / drainSection - 1e-9)));
            var ob = Poly2.OrientedBox(poly);
            var ax = ob.Axis; var len = ob.Length;
            // eixo longo
            if (ob.Width > ob.Length) { ax = ax.Perp; len = ob.Width; }
            var a0 = poly.Min(v => v.Dot(ax)); var a1 = poly.Max(v => v.Dot(ax));
            double dmaxAll = 0;
            for (int k = 0; k < n; k++)
            {
                var lo = a0 + k * (a1 - a0) / n; var hi = a0 + (k + 1) * (a1 - a0) / n;
                var strip = Poly2.ClipHalfPlane(poly, ax, lo);
                strip = Poly2.ClipHalfPlane(strip, -ax, -hi);
                if (strip.Count < 3) continue;
                var c = Poly2.NearestInside(poly, Poly2.Centroid(strip), 0.3);
                var dmax = strip.Max(v => v.DistanceTo(c));
                dmaxAll = Math.Max(dmaxAll, dmax);
                screedVol += Poly2.Area(strip) * (s.MinScreed + s.SlopePct / 100 * dmax * 0.55);
                drainCount++;
                if (s.ModelDrains)
                {
                    var el = Gen.Cyl($"RALO-{p.Id}-{k}", Cat.Condutor, "Ralo", "Ralo", c.ToVec3(z - 0.15), c.ToVec3(z + 0.01), s.DrainDiameter / 2 + 0.02, "Roofix PVC");
                    el.Stage = 6;
                    r.Add(el);
                }
            }
            var maxScreed = s.MinScreed + s.SlopePct / 100 * dmaxAll;
            if (maxScreed > 0.10)
                r.Issues.Add(Issue.Warn("REGULARIZACAO_ESPESSA", $"Laje {p.Id}: regularização chega a {maxScreed * 100:0} cm.", "Aumente o número de ralos (reduza a área por ralo).",
                    $"set:FlatRoof.MaxAreaPerDrain={Math.Max(5, s.MaxAreaPerDrain / 2):0}"));
            // juntas da proteção mecânica
            if (s.MechanicalProtection && s.JointSpacing > 0)
            {
                var (min, max) = Poly2.Bounds(poly);
                for (var x = min.X + s.JointSpacing; x < max.X; x += s.JointSpacing)
                    joints += Poly2.ClipLine(poly, holes, new Vec2(x, 0), new Vec2(0, 1)).Sum(t => t.T1 - t.T0);
                for (var y = min.Y + s.JointSpacing; y < max.Y; y += s.JointSpacing)
                    joints += Poly2.ClipLine(poly, holes, new Vec2(0, y), new Vec2(1, 0)).Sum(t => t.T1 - t.T0);
                joints += per;
            }
            if (s.ModelLayer && wp != null)
            {
                var el = Gen.Slab($"IMPERM-{p.Id}", Cat.Impermeabilizacao, "Impermeabilização", wp.Name, poly.Select(v => v.ToVec3(z)).ToList(), Vec3.UnitZ,
                    Math.Max(wp.ThicknessM, 0.003), "Roofix Impermeabilização", holes.Count > 0 ? holes.Select(h => h.Select(v => v.ToVec3(z)).ToList()).ToList() : null);
                el.AreaM2 = A; el.Stage = 6;
                r.Add(el);
            }
        }
        var wpArea = totalArea + totalPer * s.Upturn;
        if (wp != null) r.Item("Impermeabilização", wp.Name, "m²", wpArea * (1 + wp.OverlapPct / 100), wp.Name);
        r.Item("Impermeabilização", "Impermeabilização (aplicação)", "m²", wpArea, "", "Impermeabilização");
        r.Item("Impermeabilização", "Primer", "L", wpArea * s.PrimerPerM2);
        r.Item("Impermeabilização", "Regularização (argamassa)", "m³", screedVol);
        if (s.MechanicalProtection)
        {
            r.Item("Impermeabilização", "Proteção mecânica (argamassa)", "m²", totalArea);
            r.Item("Impermeabilização", "Junta de dilatação", "m", joints);
        }
        r.Item("Drenagem", "Ralo", "un", drainCount);
        r.Summary["Área da laje"] = $"{totalArea:0.00} m²";
        r.Summary["Área impermeabilizada"] = $"{wpArea:0.00} m² (rodapé {s.Upturn:0.00} m)";
        r.Summary["Ralos"] = drainCount.ToString();
        r.Summary["Regularização"] = $"{screedVol:0.00} m³";
        r.Summary["Vazão total"] = $"{Drainage.Hydraulics.Flow(s.RainIntensity, totalArea):0} L/min";
        Marks.Assign(r.Elements);
        return r;
    }
}

/// <summary>Platibanda (paredes Revit), arremates e juntas.</summary>
public static class ParapetGenerator
{
    public static GenResult Generate(RoofModel m, ParapetSettings s, double wallThickness = 0.15)
    {
        var r = new GenResult { Tool = "Platibanda", RoofKey = m.RoofKey };
        if (m.Footprint.Count == 0) { r.Issues.Add(Issue.Error("SEM_CONTORNO", "Contorno do telhado/laje não encontrado.")); return r; }
        double per = 0; int k = 0;
        var z = m.Planes.Count > 0 ? m.Planes.Where(p => p.IsFlat).Select(p => p.MaxZ).DefaultIfEmpty(m.MinZ).Max() : m.MinZ;
        foreach (var poly in m.Footprint)
        {
            var inner = Poly2.Offset(poly, wallThickness / 2);
            if (inner.Count < 3) inner = Poly2.EnsureCcw(poly);
            for (int i = 0; i < inner.Count; i++)
            {
                var a = inner[i].ToVec3(z); var b = inner[(i + 1) % inner.Count].ToVec3(z);
                r.Walls.Add(new WallSpec { A = a, B = b, Height = s.Height, Key = $"PLAT-{++k}" });
                per += a.DistanceTo(b);
                if (s.Coping)
                {
                    var w = wallThickness + 0.06; var t = 0.002; var drop = 0.05;
                    var prof = new List<List<Vec2>> { new() { new(-w / 2, -drop), new(-w / 2 + t, -drop), new(-w / 2 + t, 0), new(w / 2 - t, 0), new(w / 2 - t, -drop), new(w / 2, -drop), new(w / 2, t), new(-w / 2, t) } };
                    var el = Gen.Bar($"RUFO-PLAT-{k}", Cat.Rufo, "Rufo de platibanda", "Rufo/pingadeira de platibanda", a.WithZ(z + s.Height), b.WithZ(z + s.Height), Vec3.UnitZ, prof, "Roofix Aço galvanizado");
                    el.Stage = 7;
                    r.Add(el);
                }
            }
        }
        if (s.Coping) r.Item("Platibanda", "Rufo", "m", per * 1.05, "Rufo", "Rufo");
        if (s.CounterFlashing) r.Item("Platibanda", "Contrapingadeira (rufo)", "m", per * 1.05, "Rufo", "Rufo");
        var nj = (int)Math.Ceiling(per / s.JointSpacing);
        r.Item("Platibanda", "Junta de dilatação", "m", nj * s.Height);
        r.Summary["Perímetro"] = $"{per:0.00} m";
        r.Summary["Juntas"] = $"{nj} un";
        r.Issues.Add(Issue.Info("PLATIBANDA_ESPESSURA", $"Paredes posicionadas para espessura de {wallThickness * 100:0} cm (tipo de parede escolhido)."));
        Marks.Assign(r.Elements);
        return r;
    }
}
