using Roofix.Core.Catalog;
using Roofix.Core.Generation;
using Roofix.Core.Geometry;
using Roofix.Core.Model;
using Roofix.Core.Settings;

namespace Roofix.Core.Structure;

/// <summary>Gera a estrutura do telhado (madeira, aço leve, aço laminado ou misto).</summary>
public static class FramingGenerator
{
    sealed class Layer
    {
        public RoofPlane P;
        public double Offset;
        public List<Vec2> Poly = new();
        public List<CutPlane> EdgeCuts = new();
        public List<List<Vec2>> Holes = new();
        public bool Valid => Poly.Count >= 3 && Poly2.Area(Poly) > Tol.Area;
    }

    sealed class Ctx
    {
        public RoofModel M; public FramingSettings S; public Catalog.Catalog Cat; public GenResult R;
        public TileSpec Tile; public WoodClass Wood; public SteelGrade Steel;
        public Profile Batten, Rafter, Purlin, WallPlate, Ridge, Hip, Top, Bottom, Web, Bracing, SagRod, Post, Fascia;
        public bool UsePosts;
        public bool UseBattens, UseRafters, UsePurlins, UseTrusses;
        public double Gauge, PurlinSpacing;
        public double CB, CR, CP, CT, CRidge, CHip;
        public List<double> Stations = new();
        public List<double> JackStations = new();
        public List<HipZone> HipZones = new();
        public double? TrussBaseZ;
        public Vec3 D, Pdir;
        public Dictionary<int, List<double>> PurlinVs = new();
        public Dictionary<int, bool> SagRodPlanes = new();
        public int Seq;
        public double GTile => Tile.WeightKgM2 * 0.00981;
    }

    public static GenResult Generate(RoofModel m, FramingSettings s, Catalog.Catalog cat)
    {
        if (s.Sections == SectionMode.Manual || !m.Planes.Any(p => !p.IsFlat)) return GenerateCore(m, s, cat);
        return SectionAdvisor.Run(m, s, cat, GenerateCore);
    }

    /// <summary>Geração com os perfis exatamente como configurados.</summary>
    public static GenResult GenerateCore(RoofModel m, FramingSettings s, Catalog.Catalog cat)
    {
        var r = new GenResult { Tool = "Estrutura", RoofKey = m.RoofKey };
        var c = new Ctx { M = m, S = s, Cat = cat, R = r };
        if (!Resolve(c)) return r;
        var planes = m.Planes.Where(p => !p.IsFlat || s.UseTrusses).ToList();
        if (planes.Count == 0)
        {
            r.Issues.Add(Issue.Error("EST_SEM_AGUAS", "Não há águas inclinadas para gerar estrutura.", "Para lajes planas use o módulo Laje e Impermeabilização."));
            return r;
        }

        c.D = m.MainDirection; c.Pdir = Vec3.UnitZ.Cross(c.D).Normalize();
        ComputeStations(c);

        foreach (var p in m.Planes.Where(p => !p.IsFlat))
        {
            if (c.UsePurlins) GeneratePurlins(c, p);
            if (c.UseRafters) GenerateRafters(c, p);
            if (c.UseBattens) GenerateBattens(c, p);
        }
        GenerateRidgesAndHips(c);
        if (c.UseTrusses) GenerateTrusses(c);
        if (c.UseTrusses && c.S.WallPlateEnabled && c.WallPlate != null) GenerateWallPlates(c);
        if (c.UsePosts && c.Post != null) GeneratePosts(c);
        if (c.Fascia != null && c.UseRafters) GenerateFascia(c);
        if (s.BracingEnabled && c.UseTrusses && c.Bracing != null) GenerateBracing(c);
        if (c.UsePurlins && c.SagRod != null && s.SagRods != SagRodMode.Nunca) GenerateSagRods(c);
        CheckMembers(c);
        Connections(c);
        Protection(c);
        Marks.Assign(r.Elements);
        Summarize(c);
        return r;
    }

    // ------------------------------------------------------------------ resolução
    static Profile Need(Ctx c, string name, string label)
    {
        var p = c.Cat.Profile(name);
        if (p == null) c.R.Issues.Add(Issue.Error("PERFIL_INEXISTENTE", $"Perfil \"{name}\" ({label}) não existe no catálogo.", "Escolha outro perfil nas configurações."));
        return p;
    }

    static bool Resolve(Ctx c)
    {
        var s = c.S;
        c.Tile = c.Cat.Tile(s.Tile);
        c.Wood = c.Cat.Wood(s.WoodClass);
        c.Steel = c.Cat.Steel(s.SteelGrade);
        if (c.Tile == null) { c.R.Issues.Add(Issue.Error("SEM_TELHA", "Nenhuma telha no catálogo.")); return false; }

        c.UseBattens = s.BattensEnabled; c.UseRafters = s.RaftersEnabled; c.UsePurlins = s.PurlinsEnabled;
        c.UseTrusses = s.UseTrusses && s.Support == SupportMode.Tesouras;
        c.UsePosts = s.Support == SupportMode.PontaletesSobreLaje && s.PurlinsEnabled;
        if (c.Tile.Support == TileSupport.Tercas && (c.UseBattens || c.UseRafters))
        {
            c.UseBattens = false; c.UseRafters = false;
            c.R.Issues.Add(Issue.Info("TELHA_EM_TERCAS", $"{c.Tile.Name} apoia diretamente nas terças: caibros e ripas não foram gerados."));
        }
        if (c.Tile.Support == TileSupport.Deck && c.UseBattens)
        {
            c.UseBattens = false;
            c.R.Issues.Add(Issue.Info("TELHA_EM_DECK", "Shingle apoia em chapa (deck): ripas não foram geradas; o deck entra no quantitativo de cobertura."));
        }
        if (!c.UsePurlins && !c.UseTrusses && !c.UseRafters && !c.UseBattens)
        {
            c.R.Issues.Add(Issue.Error("EST_NADA", "Nenhuma camada estrutural habilitada.", "Habilite terças, caibros, ripas ou tesouras."));
            return false;
        }

        if (c.UseBattens) c.Batten = Need(c, s.BattenProfile, "ripas");
        if (c.UseRafters) c.Rafter = Need(c, s.RafterProfile, "caibros");
        if (c.UsePurlins)
        {
            c.Purlin = Need(c, s.PurlinProfile, "terças");
            c.Ridge = Need(c, s.RidgeProfile, "cumeeira");
            if (s.WallPlateEnabled) c.WallPlate = Need(c, s.WallPlateProfile, "frechal");
        }
        c.Hip = Need(c, s.HipValleyProfile, "espigão/rincão");
        if (c.UseTrusses)
        {
            c.Top = Need(c, s.TopChordProfile, "banzo superior");
            c.Bottom = Need(c, s.BottomChordProfile, "banzo inferior");
            c.Web = Need(c, s.WebProfile, "montantes/diagonais");
        }
        if (s.BracingEnabled) c.Bracing = Need(c, s.BracingProfile, "contraventamento");
        if (c.UsePosts) c.Post = Need(c, s.PostProfile, "pontaletes");
        if (s.Fascia) c.Fascia = c.Cat.Profile(s.FasciaProfile);
        if (s.SagRods != SagRodMode.Nunca) c.SagRod = c.Cat.Profile(s.SagRodProfile);
        if (c.R.HasErrors) return false;

        c.UseBattens &= c.Batten != null; c.UseRafters &= c.Rafter != null; c.UsePurlins &= c.Purlin != null;
        c.UseTrusses &= c.Top != null && c.Bottom != null && c.Web != null;

        c.Gauge = s.BattenGauge > 0 ? s.BattenGauge : (c.Tile.GaugeM > 0 ? c.Tile.GaugeM : 0.35);
        // espessura do telhado Revit = camada de telha; estrutura logo abaixo
        double t = Math.Max(c.M.Thickness, 0);
        double hB = c.UseBattens ? c.Batten.Depth : 0, hR = c.UseRafters ? c.Rafter.Depth : 0, hP = c.UsePurlins ? c.Purlin.Depth : 0;
        double hT = c.UseTrusses ? c.Top.Depth : 0;
        c.CB = t + hB / 2;
        c.CR = t + hB + hR / 2;
        c.CP = t + hB + hR + hP / 2;
        c.CT = t + hB + hR + hP + hT / 2;
        c.CRidge = c.UsePurlins ? t + hB + hR + c.Ridge.Depth / 2 : c.CR;
        c.CHip = c.UseRafters ? t + hB + (c.Hip?.Depth ?? 0) / 2 : (c.UsePurlins ? t + hB + (c.Hip?.Depth ?? 0) / 2 : c.CT);

        c.PurlinSpacing = s.PurlinSpacing > 0 ? s.PurlinSpacing : AutoPurlinSpacing(c);
        if (c.Tile.Support == TileSupport.Tercas && c.Tile.MaxPurlinSpacingM > 0 && c.PurlinSpacing > c.Tile.MaxPurlinSpacingM + 1e-6)
            c.R.Issues.Add(Issue.Warn("TERCA_ESPACAMENTO", $"Espaçamento de terças {c.PurlinSpacing:0.00} m maior que o máximo da telha ({c.Tile.MaxPurlinSpacingM:0.00} m).",
                "Reduza o espaçamento de terças.", $"set:Framing.PurlinSpacing={c.Tile.MaxPurlinSpacingM:0.00}"));
        return true;
    }

    static double AutoPurlinSpacing(Ctx c)
    {
        if (c.Tile.Support == TileSupport.Tercas && c.Tile.MaxPurlinSpacingM > 0) return c.Tile.MaxPurlinSpacingM;
        if (c.UseRafters)
        {
            var mp = MaterialProps.For(c.Rafter, c.Wood, c.Steel);
            var slope = c.M.Planes.Where(p => !p.IsFlat).Select(p => p.SlopeRad).DefaultIfEmpty(0.3).Max();
            double best = 0.8;
            for (double L = 0.8; L <= 1.6 + 1e-9; L += 0.05)
            {
                var (g, q) = AreaLoads(c, slope, includeRafters: false, includeBattens: true);
                var res = BeamCheckFor(c, c.Rafter, mp, L, c.S.RafterSpacing, slope, g, q, true, 1);
                if (res.Utilization <= 0.9) best = L; else break;
            }
            return Math.Round(best, 2);
        }
        return 1.2;
    }

    // ------------------------------------------------------------------ camadas
    static Layer BuildLayer(Ctx c, RoofPlane p, double offset, Dictionary<EdgeType, double> shifts = null)
    {
        var L = new Layer { P = p, Offset = offset };
        var basePlane = p.Plane;
        var off = basePlane.Offset(-offset);
        var centroid3 = p.Frame.ToWorld(Poly2.Centroid(p.Local), -offset - 0.01);
        int n = p.Outer.Count;
        var lines = new List<(Vec2 P, Vec2 D, CutPlane Cut)>();
        for (int i = 0; i < n; i++)
        {
            var a = p.Outer[i]; var b = p.Outer[(i + 1) % n];
            var edge = FindEdge(c.M, a, b);
            Vec3 nb; double shift = 0;
            RoofPlane q = null;
            if (edge != null && edge.PlaneIds.Count >= 2)
            {
                var qid = edge.PlaneIds.First(id => id != p.Id);
                q = c.M.Plane(qid);
            }
            if (q != null && (p.Normal - q.Normal).Length > 1e-3 && edge.Type != EdgeType.Interna)
            {
                nb = (p.Normal - q.Normal).Normalize();
                if (shifts != null && shifts.TryGetValue(edge.Type, out var sh)) shift = sh;
            }
            else
            {
                var dir = (b - a).Normalize();
                nb = Vec3.UnitZ.Cross(dir).Normalize();
                if (nb.IsZero()) nb = p.Normal.Cross(dir).Normalize();
            }
            var cut = Plane3.FromPointNormal(a, nb);
            if (cut.SignedDistance(centroid3) < 0) cut = new Plane3(-cut.Normal, -cut.D);
            if (shift > 0) cut = cut.Offset(shift);
            if (!Plane3.Intersect(off, cut, (a + b) * 0.5 - p.Normal * offset, out var pt, out var ld))
            {
                // planos paralelos: usa a projeção da aresta
                pt = a - p.Normal * offset; ld = (b - a).Normalize();
            }
            var p2 = p.Frame.ToLocal(pt);
            var d2 = (p.Frame.ToLocal(pt + ld) - p2).Normalize();
            lines.Add((p2, d2, new CutPlane { Point = cut.Normal * cut.D, Normal = cut.Normal }));
        }
        for (int i = 0; i < n; i++)
        {
            var l0 = lines[(i - 1 + n) % n]; var l1 = lines[i];
            var den = l0.D.Cross(l1.D);
            Vec2 v;
            if (Math.Abs(den) < 1e-9)
            {
                var orig = p.Local[i];
                v = l1.P + l1.D * (orig - l1.P).Dot(l1.D);
            }
            else
            {
                var t = (l1.P - l0.P).Cross(l1.D) / den;
                v = l0.P + l0.D * t;
            }
            L.Poly.Add(v);
            L.EdgeCuts.Add(l1.Cut);
        }
        if (Poly2.SignedArea(L.Poly) <= 0) L.Poly.Clear();
        L.Holes = c.M.Openings.Where(o => o.PlaneId == p.Id).Select(o => o.LocalPolygon).ToList();
        return L;
    }

    static RoofEdge FindEdge(RoofModel m, Vec3 a, Vec3 b)
    {
        foreach (var e in m.Edges)
            if ((e.A.DistanceTo(a) < 1e-3 && e.B.DistanceTo(b) < 1e-3) || (e.A.DistanceTo(b) < 1e-3 && e.B.DistanceTo(a) < 1e-3)) return e;
        return null;
    }

    /// <summary>Recorta a reta (P + t·D) na camada e devolve segmentos com cortes nas extremidades.</summary>
    static IEnumerable<(Vec2 A, Vec2 B, CutPlane CA, CutPlane CB)> Clip(Layer L, Vec2 p, Vec2 d, double minLen)
    {
        foreach (var (t0, t1) in Poly2.ClipLine(L.Poly, L.Holes, p, d))
        {
            var a = p + d * t0; var b = p + d * t1;
            if (a.DistanceTo(b) < minLen) continue;
            yield return (a, b, EdgeCutAt(L, a), EdgeCutAt(L, b));
        }
    }

    static CutPlane EdgeCutAt(Layer L, Vec2 q)
    {
        int best = -1; double bd = double.MaxValue;
        for (int i = 0; i < L.Poly.Count; i++)
        {
            var d = Poly2.DistanceToSegment(q, L.Poly[i], L.Poly[(i + 1) % L.Poly.Count]);
            if (d < bd) { bd = d; best = i; }
        }
        return bd < 1e-4 && best >= 0 ? L.EdgeCuts[best] : null;
    }

    static GenElement Member(Ctx c, string role, Profile prof, Vec3 a, Vec3 b, Vec3 up, int planeId, params CutPlane[] cuts)
    {
        if (prof == null || a.DistanceTo(b) < Tol.MinMember) return null;
        var len = a.DistanceTo(b);
        var axis = (b - a).Normalize();
        var e = new GenElement
        {
            Key = $"EST-{role}-{planeId}-{++c.Seq}",
            Role = role,
            Category = Cat.Estrutura,
            Name = $"{role} {prof.Name}",
            Kind = ShapeKind.Member,
            Profile = prof.Name,
            Start = a, End = b,
            Up = Gen.UpFor(axis, up),
            PlaneId = planeId,
            LengthM = len,
            MassKg = prof.MassPerMeter(c.Wood.Density) * len,
            VolumeM3 = prof.IsWood ? prof.Section.Area * len : 0,
            MaterialName = MaterialName(prof),
            Stage = Generation.Role.Stage(role)
        };
        foreach (var cp in cuts)
            if (cp != null && Math.Abs(cp.Normal.Dot(axis)) > 0.05) e.Cuts.Add(cp);
        c.R.Add(e);
        return e;
    }

    public static string MaterialName(Profile p) => p.Material switch
    {
        MaterialKind.Madeira => "Roofix Madeira",
        MaterialKind.AcoLaminado => "Roofix Aço laminado",
        MaterialKind.AcoLeve => "Roofix Aço galvanizado",
        MaterialKind.Aluminio => "Roofix Alumínio",
        MaterialKind.PVC => "Roofix PVC",
        _ => "Roofix Genérico"
    };

    // ------------------------------------------------------------------ terças
    static void GeneratePurlins(Ctx c, RoofPlane p)
    {
        var L = BuildLayer(c, p, c.CP);
        if (!L.Valid) return;
        var vmin = L.Poly.Min(v => v.Y); var vmax = L.Poly.Max(v => v.Y);
        var hasEave = c.M.Edges.Any(e => e.Type == EdgeType.Beiral && e.PlaneIds.Contains(p.Id));
        var hasRidge = c.M.Edges.Any(e => e.Type == EdgeType.Cumeeira && e.PlaneIds.Contains(p.Id));
        var vEave = p.Local.Min(v => v.Y);
        var cos = Math.Cos(p.SlopeRad);
        double vWall = hasEave ? vEave + c.S.Overhang / Math.Max(cos, 0.05) : vmin + c.Purlin.Width / 2 + 0.01;
        double halfW = c.Purlin.Width / 2;
        vWall = Math.Max(vWall, vmin + halfW + 0.005);
        double vTop = hasRidge ? vmax : vmax - halfW - 0.01;
        var vs = new List<double>();
        if (vTop - vWall < 0.05) { vs.Add(vWall); }
        else
        {
            int n = Math.Max(1, (int)Math.Ceiling((vTop - vWall) / c.PurlinSpacing - 1e-6));
            for (int k = 0; k <= n; k++)
            {
                if (k == n && hasRidge) break;
                vs.Add(vWall + k * (vTop - vWall) / n);
            }
        }
        c.PurlinVs[p.Id] = vs.Concat(hasRidge ? new[] { vmax } : Array.Empty<double>()).OrderBy(x => x).ToList();
        bool dbl = c.S.DoublePurlinAboveSlopePct > 0 && p.SlopePercent > c.S.DoublePurlinAboveSlopePct;
        for (int k = 0; k < vs.Count; k++)
        {
            var isPlate = k == 0 && hasEave && c.S.WallPlateEnabled && c.WallPlate != null && !c.UseTrusses;
            var role = isPlate ? Generation.Role.Frechal : Generation.Role.Terca;
            var prof = isPlate ? c.WallPlate : c.Purlin;
            var offs = dbl && !isPlate ? new[] { -(prof.Width / 2 + 0.005), prof.Width / 2 + 0.005 } : new[] { 0.0 };
            foreach (var o in offs)
            {
                var v = vs[k] + o;
                var layer = isPlate ? BuildLayer(c, p, c.CP - c.Purlin.Depth / 2 + c.WallPlate.Depth / 2) : L;
                if (!layer.Valid) continue;
                foreach (var (a, b, ca, cb) in Clip(layer, new Vec2(0, v), new Vec2(1, 0), Tol.MinMember * 2))
                {
                    var e = Member(c, role, prof, p.Frame.ToWorld(a, -layer.Offset), p.Frame.ToWorld(b, -layer.Offset), p.Normal, p.Id, ca, cb);
                    if (e != null) e.Data["v"] = v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
                }
            }
        }
    }

    // ------------------------------------------------------------------ caibros
    static void GenerateRafters(Ctx c, RoofPlane p)
    {
        var shifts = c.UseRafters ? new Dictionary<EdgeType, double> { [EdgeType.Espigao] = (c.Hip?.Width ?? 0) / 2, [EdgeType.Rincao] = (c.Hip?.Width ?? 0) / 2 } : null;
        var L = BuildLayer(c, p, c.CR, shifts);
        if (!L.Valid) return;
        var umin = L.Poly.Min(v => v.X); var umax = L.Poly.Max(v => v.X);
        var hw = c.Rafter.Width / 2;
        var us = new List<double>();
        for (var u = umin + hw + 0.01; u <= umax - hw - 0.01 + 1e-9; u += c.S.RafterSpacing) us.Add(u);
        if (us.Count == 0 || umax - hw - 0.01 - us[^1] > c.S.RafterSpacing * 0.4) us.Add(umax - hw - 0.01);
        // contorno de aberturas
        var trim = new List<double>();
        foreach (var h in L.Holes)
        {
            var hu0 = h.Min(v => v.X) - hw; var hu1 = h.Max(v => v.X) + hw;
            trim.Add(hu0); trim.Add(hu1);
            var hv0 = h.Min(v => v.Y) - hw; var hv1 = h.Max(v => v.Y) + hw;
            foreach (var hv in new[] { hv0, hv1 })
            {
                var a = p.Frame.ToWorld(new Vec2(hu0, hv), -c.CR); var b = p.Frame.ToWorld(new Vec2(hu1, hv), -c.CR);
                Member(c, Generation.Role.Chevron, c.Rafter, a, b, p.Normal, p.Id);
            }
        }
        us = us.Where(u => trim.All(t => Math.Abs(t - u) > c.Rafter.Width * 1.5)).ToList();
        foreach (var u in us)
            foreach (var (a, b, ca, cb) in Clip(L, new Vec2(u, 0), new Vec2(0, 1), Tol.MinMember * 2))
                Member(c, Generation.Role.Caibro, c.Rafter, p.Frame.ToWorld(a, -c.CR), p.Frame.ToWorld(b, -c.CR), p.Normal, p.Id, ca, cb);
        foreach (var u in trim)
            foreach (var (a, b, ca, cb) in Clip(L, new Vec2(u, 0), new Vec2(0, 1), Tol.MinMember * 2))
                Member(c, Generation.Role.Chevron, c.Rafter, p.Frame.ToWorld(a, -c.CR), p.Frame.ToWorld(b, -c.CR), p.Normal, p.Id, ca, cb);
    }

    // ------------------------------------------------------------------ ripas
    static void GenerateBattens(Ctx c, RoofPlane p)
    {
        var L = BuildLayer(c, p, c.CB);
        if (!L.Valid) return;
        var vmin = L.Poly.Min(v => v.Y); var vmax = L.Poly.Max(v => v.Y);
        var hw = c.Batten.Width / 2;
        var vs = new List<double>();
        for (var v = vmin + hw + 0.01; v <= vmax - hw - 0.01 + 1e-9; v += c.Gauge) vs.Add(v);
        if (vs.Count == 0 || vmax - hw - 0.01 - vs[^1] > c.Gauge * 0.5) vs.Add(vmax - hw - 0.01);
        foreach (var v in vs)
            foreach (var (a, b, ca, cb) in Clip(L, new Vec2(0, v), new Vec2(1, 0), Tol.MinMember * 2))
                Member(c, Generation.Role.Ripa, c.Batten, p.Frame.ToWorld(a, -c.CB), p.Frame.ToWorld(b, -c.CB), p.Normal, p.Id, ca, cb);
    }

    // ------------------------------------------------------------------ cumeeira, espigão, rincão
    static void GenerateRidgesAndHips(Ctx c)
    {
        foreach (var e in c.M.Edges)
        {
            if (e.PlaneIds.Count < 2) continue;
            var a = c.M.Plane(e.PlaneIds[0]); var b = c.M.Plane(e.PlaneIds[1]);
            Profile prof; string role; double off;
            switch (e.Type)
            {
                case EdgeType.Cumeeira:
                    if (!c.UsePurlins && !c.UseRafters) continue;
                    prof = c.UsePurlins ? c.Ridge : c.Hip; role = Generation.Role.Cumeeira; off = c.UsePurlins ? c.CRidge : c.CR; break;
                case EdgeType.Espigao:
                    if (c.Hip == null || (!c.UsePurlins && !c.UseRafters)) continue;
                    prof = c.Hip; role = Generation.Role.Espigao; off = c.CHip; break;
                case EdgeType.Rincao:
                    if (c.Hip == null || (!c.UsePurlins && !c.UseRafters)) continue;
                    prof = c.Hip; role = Generation.Role.Rincao; off = c.CHip; break;
                default: continue;
            }
            if (prof == null) continue;
            var pa = a.Plane.Offset(-off); var pb = b.Plane.Offset(-off);
            if (!Plane3.Intersect(pa, pb, e.Mid, out var pt, out var dir)) continue;
            var A = pt + dir * (e.A - pt).Dot(dir);
            var B = pt + dir * (e.B - pt).Dot(dir);
            var up = e.Type == EdgeType.Cumeeira ? Vec3.UnitZ : (a.Normal + b.Normal).Normalize();
            var el = Member(c, role, prof, A, B, up, a.Id);
            if (el != null) el.Data["planos"] = $"{a.Id},{b.Id}";
        }
    }

    // ------------------------------------------------------------------ tesouras
    // Lógica construtiva:
    //  · tesouras inteiras só na zona da cumeeira (inclusive as duas das pontas da cumeeira, onde nascem os espigões);
    //  · em cada ponta com espigões: meia-tesoura central ao longo da cumeeira (da parede de testa até a tesoura da ponta)
    //    e meias-tesouras laterais (da parede lateral até a central) quando a zona passa do espaçamento;
    //  · nós do banzo superior exatamente sob as terças (a terça descarrega no nó, não no meio da perna).

    sealed class HipZone { public double SWall, SEnd, Xc; }

    /// <summary>Faixa das paredes ao longo de D (apoios de oitão ou contorno menos o beiral).</summary>
    static (double s0, double s1) WallRange(Ctx c)
    {
        var pts = c.M.Footprint.SelectMany(f => f).Select(v => v.ToVec3()).ToList();
        if (pts.Count == 0) pts = c.M.Planes.SelectMany(p => p.Outer).ToList();
        var smin = pts.Min(v => v.Dot(c.D)); var smax = pts.Max(v => v.Dot(c.D));
        double ov = c.S.Overhang;
        var ends = c.M.Supports.Where(w => Math.Abs((w.B - w.A).Normalize().ToVec3().Dot(c.D)) < 0.1)
            .Select(w => ((w.A + w.B) * 0.5).ToVec3().Dot(c.D)).Where(sv => sv >= smin - 0.01 && sv <= smax + 0.01).ToList();
        double s0 = smin + ov, s1 = smax - ov;
        if (ends.Count >= 2) { s0 = ends.Min(); s1 = ends.Max(); }
        if (s1 - s0 < 0.3) { s0 = smin; s1 = smax; }
        return (s0, s1);
    }

    static void ComputeStations(Ctx c)
    {
        if (!c.UseTrusses) return;
        var (s0, s1) = WallRange(c);
        double fa = s0, fb = s1;
        var ridges = c.M.EdgesOf(EdgeType.Cumeeira).Where(e => Math.Abs((e.B - e.A).Normalize().Dot(c.D)) > 0.95).ToList();
        var hips = c.M.EdgesOf(EdgeType.Espigao).ToList();
        double xc = double.NaN;
        if (ridges.Count > 0)
        {
            var main = ridges.OrderByDescending(e => e.Length).First();
            xc = main.A.Dot(c.Pdir);
            var ra = ridges.Min(e => Math.Min(e.A.Dot(c.D), e.B.Dot(c.D)));
            var rb = ridges.Max(e => Math.Max(e.A.Dot(c.D), e.B.Dot(c.D)));
            // cumeeira que termina antes da parede de testa = ponta com espigões
            bool HipAt(double sr) => hips.Any(h => Math.Abs(h.A.Dot(c.D) - sr) < 0.05 || Math.Abs(h.B.Dot(c.D) - sr) < 0.05);
            if (ra > s0 + 0.05 && HipAt(ra)) fa = Math.Min(ra, s1);
            if (rb < s1 - 0.05 && HipAt(rb)) fb = Math.Max(rb, s0);
        }
        else if (hips.Count >= 3)
        {
            // pirâmide: uma tesoura no ápice e espigões para todos os lados
            var apex = hips.SelectMany(h => new[] { h.A, h.B }).OrderByDescending(v => v.Z).First();
            fa = fb = apex.Dot(c.D); xc = apex.Dot(c.Pdir);
        }
        if (fb < fa) fa = fb = (fa + fb) / 2;
        int n = Math.Max(1, (int)Math.Ceiling((fb - fa) / c.S.TrussSpacing - 1e-6));
        if (fb - fa < 0.05) n = 0;
        for (int k = 0; k <= n; k++)
        {
            var st = fa + (n == 0 ? 0 : k * (fb - fa) / n);
            bool gableEnd = (k == 0 && fa <= s0 + 1e-6) || (k == n && fb >= s1 - 1e-6);
            if (gableEnd && !c.S.EndTrusses) continue; // oitão de alvenaria
            c.Stations.Add(st);
        }
        if (c.Stations.Count == 0 && fb - fa > 0.3) c.Stations.Add((fa + fb) / 2);
        if (!double.IsNaN(xc))
        {
            if (fa > s0 + 0.3) c.HipZones.Add(new HipZone { SWall = s0, SEnd = fa, Xc = xc });
            if (fb < s1 - 0.3) c.HipZones.Add(new HipZone { SWall = s1, SEnd = fb, Xc = xc });
        }
    }

    sealed class SecLine { public RoofPlane P; public double X0, X1; public Plane3 Off; }

    /// <summary>Plano vertical da tesoura: normal A (na cota a) e eixo corrente R.</summary>
    sealed class TrussPlane
    {
        public Vec3 A, R; public double At;
        public Vec3 World(double r, double z) => A * At + R * r + Vec3.UnitZ * z;
    }

    static double OffsetZ(SecLine l, TrussPlane tp, double r)
    {
        var n = l.Off.Normal;
        return (l.Off.D - tp.At * n.Dot(tp.A) - r * n.Dot(tp.R)) / n.Z;
    }

    static List<SecLine> SectionLines(Ctx c, TrussPlane tp)
    {
        var lines = new List<SecLine>();
        foreach (var p in c.M.Planes)
        {
            if (p.Normal.Z < 0.05) continue;
            var xs = new List<double>();
            for (int i = 0; i < p.Outer.Count; i++)
            {
                var a = p.Outer[i]; var b = p.Outer[(i + 1) % p.Outer.Count];
                var da = a.Dot(tp.A) - tp.At; var db = b.Dot(tp.A) - tp.At;
                if ((da > 0) != (db > 0)) xs.Add(Vec3.Lerp(a, b, da / (da - db)).Dot(tp.R));
            }
            xs.Sort();
            for (int i = 0; i + 1 < xs.Count; i += 2)
                if (xs[i + 1] - xs[i] > 0.01)
                    lines.Add(new SecLine { P = p, X0 = xs[i], X1 = xs[i + 1], Off = p.Plane.Offset(-c.CT) });
        }
        return lines;
    }

    static void GenerateTrusses(Ctx c)
    {
        int idx = 0;
        var signatures = new Dictionary<string, string>();
        void Register(TrussInfo info, string prefix)
        {
            var sig = prefix + string.Join(";", info.Nodes.Select(n => $"{Math.Round(n.X - info.Nodes[0].X, 2)}:{Math.Round(n.Z - info.Nodes[0].Z, 2)}"));
            if (!signatures.TryGetValue(sig, out var tm)) { tm = $"{prefix}{signatures.Values.Count(v => v.StartsWith(prefix)) + 1}"; signatures[sig] = tm; }
            info.TypeMark = tm;
            foreach (var b in info.Bars) if (b.Element != null) { b.Element.Data["Tesoura"] = $"{tm} (nº {info.Index})"; b.Element.Group = info.Index; }
            c.R.Trusses.Add(info);
        }
        var tpFor = new Func<double, TrussPlane>(s => new TrussPlane { A = c.D, R = c.Pdir, At = s });
        for (int k = 0; k < c.Stations.Count; k++)
        {
            var s = c.Stations[k];
            double sPrev = k > 0 ? c.Stations[k - 1] : s - Math.Min(c.S.TrussSpacing, HipLen(c, s));
            double sNext = k < c.Stations.Count - 1 ? c.Stations[k + 1] : s + Math.Min(c.S.TrussSpacing, HipLen(c, s));
            double trib = Math.Abs(sNext - sPrev) / 2;
            var info = BuildTruss(c, tpFor(s), trib, ++idx, null, null, "Tesoura");
            if (info == null) { idx--; continue; }
            Register(info, "T");
        }
        foreach (var z in c.HipZones)
        {
            var dir = Math.Sign(z.SEnd - z.SWall);
            var len = Math.Abs(z.SEnd - z.SWall);
            // meia-tesoura central, ao longo da cumeeira (eixo corrente = D)
            var tpc = new TrussPlane { A = c.Pdir, R = c.D, At = z.Xc };
            double r0 = Math.Min(z.SWall, z.SEnd), r1 = Math.Max(z.SWall, z.SEnd);
            var walls = WallXs(c, (z.SWall + z.SEnd) / 2);
            var mc = BuildTruss(c, tpc, walls.Count >= 2 ? (walls[^1] - walls[0]) / 2 : c.S.TrussSpacing, ++idx, r0, r1, "Meia-tesoura central");
            if (mc != null) Register(mc, "MT"); else idx--;
            // meias-tesouras laterais (da parede lateral até a central)
            int n = (int)Math.Ceiling(len / c.S.TrussSpacing - 1e-6);
            for (int k = 1; k < n; k++)
            {
                var s = z.SWall + dir * k * len / n;
                c.JackStations.Add(s);
                var xs = WallXs(c, s);
                if (xs.Count < 2) continue;
                foreach (var (a, b) in new[] { (xs[0], z.Xc), (z.Xc, xs[^1]) })
                {
                    if (b - a < 0.5) continue;
                    var mj = BuildTruss(c, tpFor(s), len / n, ++idx, a, b, "Meia-tesoura");
                    if (mj != null) Register(mj, "MT"); else idx--;
                }
            }
        }
        c.R.Summary["Tesouras"] = c.R.Trusses.Count(t => t.Kind == "Tesoura").ToString();
        var halves = c.R.Trusses.Count(t => t.Kind != "Tesoura");
        if (halves > 0) c.R.Summary["Meias-tesouras"] = halves.ToString();
        c.R.Summary["Tipos de tesoura"] = signatures.Count.ToString();
    }

    static double HipLen(Ctx c, double s)
    {
        foreach (var z in c.HipZones) if (Math.Abs(z.SEnd - s) < 1e-6) return Math.Abs(z.SEnd - z.SWall) / Math.Max(1, Math.Ceiling(Math.Abs(z.SEnd - z.SWall) / c.S.TrussSpacing - 1e-6));
        return c.S.Overhang + 0.3;
    }

    /// <summary>Posições (ao longo de Pdir) das paredes que a estação s atravessa (apoios ou contorno menos o beiral).</summary>
    static List<double> WallXs(Ctx c, double s)
    {
        var walls = c.M.Supports.Where(w =>
        {
            var wd = (w.B - w.A).Normalize().ToVec3();
            if (Math.Abs(wd.Dot(c.D)) < 0.95) return false;
            var sa = w.A.ToVec3().Dot(c.D); var sb = w.B.ToVec3().Dot(c.D);
            return s >= Math.Min(sa, sb) - 0.05 && s <= Math.Max(sa, sb) + 0.05;
        }).Select(w => w.A.ToVec3().Dot(c.Pdir)).OrderBy(x => x).ToList();
        if (walls.Count >= 2) return walls;
        var fpXs = new List<double>();
        foreach (var pts in c.M.Footprint)
            for (int i = 0; i < pts.Count; i++)
            {
                var a = pts[i].ToVec3(); var b = pts[(i + 1) % pts.Count].ToVec3();
                var da = a.Dot(c.D) - s; var db = b.Dot(c.D) - s;
                if ((da > 0) != (db > 0)) fpXs.Add(Vec3.Lerp(a, b, da / (da - db)).Dot(c.Pdir));
            }
        if (fpXs.Count < 2) return fpXs;
        return new List<double> { fpXs.Min() + c.S.Overhang, fpXs.Max() - c.S.Overhang };
    }

    /// <summary>
    /// Monta uma tesoura no plano vertical <paramref name="tp"/>. Sem limites (r0/r1 nulos) vai de parede a parede;
    /// com limites é uma meia-tesoura (a extremidade interna apoia na tesoura ou meia-tesoura central).
    /// </summary>
    static TrussInfo BuildTruss(Ctx c, TrussPlane tp, double trib, int index, double? r0, double? r1, string kind)
    {
        var lines = SectionLines(c, tp);
        if (lines.Count == 0) return null;
        double ext = Math.Max(0.3, 3 * c.CT);
        double Zt(double x)
        {
            double best = double.NaN;
            foreach (var l in lines)
                if (x >= l.X0 - ext && x <= l.X1 + ext)
                {
                    var z = OffsetZ(l, tp, x);
                    if (double.IsNaN(best) || z > best) best = z;
                }
            return best;
        }
        double xL, xR; var interior = new List<double>();
        if (r0.HasValue && r1.HasValue) { xL = r0.Value; xR = r1.Value; }
        else
        {
            double f0 = lines.Min(l => l.X0), f1 = lines.Max(l => l.X1);
            var ws = WallXs(c, tp.At);
            if (ws.Count >= 2) { xL = Math.Max(ws[0], f0); xR = Math.Min(ws[^1], f1); interior = ws.Skip(1).Take(ws.Count - 2).Where(x => x - xL > 0.5 && xR - x > 0.5).ToList(); }
            else { xL = f0 + c.S.Overhang; xR = f1 - c.S.Overhang; }
        }
        if (xR - xL < 1.0)
        {
            if (kind == "Tesoura") c.R.Issues.Add(Issue.Warn("TESOURA_VAO", $"Estação {tp.At:0.00}: vão menor que 1 m; tesoura não gerada."));
            return null;
        }

        // banzo superior (envelope das águas)
        var cand = new List<double> { xL, xR };
        foreach (var l in lines) { cand.Add(l.X0); cand.Add(l.X1); }
        for (int i = 0; i < lines.Count; i++)
            for (int j = i + 1; j < lines.Count; j++)
            {
                var li = lines[i]; var lj = lines[j];
                var zi0 = OffsetZ(li, tp, 0); var zi1 = OffsetZ(li, tp, 1);
                var zj0 = OffsetZ(lj, tp, 0); var zj1 = OffsetZ(lj, tp, 1);
                var den = (zi1 - zi0) - (zj1 - zj0);
                if (Math.Abs(den) < 1e-9) continue;
                var x = (zj0 - zi0) / den;
                if (x > Math.Max(li.X0, lj.X0) - ext && x < Math.Min(li.X1, lj.X1) + ext) cand.Add(x);
            }
        var keys = cand.Where(x => x >= xL - 1e-6 && x <= xR + 1e-6).Select(x => Math.Clamp(x, xL, xR)).OrderBy(x => x).ToList();
        var dedup = new List<double>();
        foreach (var x in keys) if (dedup.Count == 0 || x - dedup[^1] > 0.02) dedup.Add(x);
        if (dedup[^1] < xR - 1e-6) dedup.Add(xR);
        var poly = dedup.Select(x => (x, z: Zt(x))).Where(v => !double.IsNaN(v.z)).ToList();
        if (poly.Count < 2) return null;
        var simplified = new List<(double x, double z)> { poly[0] };
        for (int i = 1; i < poly.Count - 1; i++)
        {
            var a = simplified[^1]; var b = poly[i]; var d = poly[i + 1];
            var cross = (b.x - a.x) * (d.z - a.z) - (b.z - a.z) * (d.x - a.x);
            if (Math.Abs(cross) > 1e-4) simplified.Add(b);
        }
        simplified.Add(poly[^1]);
        double z0 = Math.Min(simplified[0].z, simplified[^1].z);
        if (kind != "Tesoura") z0 = c.TrussBaseZ ?? z0; // meias-tesouras na mesma cota das tesouras
        var peak = simplified.OrderByDescending(v => v.z).First();
        if (peak.z - z0 < c.S.MinTrussHeight)
        {
            if (kind == "Tesoura")
                c.R.Issues.Add(Issue.Warn("TESOURA_BAIXA", $"Estação {tp.At:0.00}: altura {peak.z - z0:0.00} m menor que o mínimo; tesoura não gerada.",
                    "Reduza a altura mínima de tesoura ou use terças apoiadas em paredes."));
            return null;
        }
        if (kind == "Tesoura") c.TrussBaseZ ??= z0;

        // nós sob as terças: águas cujas terças cruzam este plano
        var nodes = new List<double>();
        foreach (var l in lines)
        {
            if (Math.Abs(l.P.Frame.U.Dot(tp.R)) > 0.3 || !c.PurlinVs.TryGetValue(l.P.Id, out var vs)) continue;
            foreach (var v in vs)
            {
                var r = l.P.Frame.ToWorld(new Vec2(0, v), -c.CP).Dot(tp.R);
                if (r > xL + 0.05 && r < xR - 0.05 && r >= l.X0 - 0.05 && r <= l.X1 + 0.05) nodes.Add(r);
            }
        }

        var type = c.S.TrussType;
        bool symmetricPeak = peak.x - xL > 0.2 * (xR - xL) && xR - peak.x > 0.2 * (xR - xL)
            && simplified[0].z - z0 < 0.02 && simplified[^1].z - z0 < 0.02 && simplified.Count == 3;
        if (kind != "Tesoura") type = c.S.TrussType == TrussType.Pratt ? TrussType.Pratt : TrussType.Howe;
        else if ((type == TrussType.Fink || type == TrussType.Pendural) && !symmetricPeak)
        {
            c.R.Issues.Add(Issue.Info("TESOURA_TIPO", $"Tesoura {index}: geometria não simétrica; usado tipo Howe no lugar de {type}."));
            type = TrussType.Howe;
        }
        var info = TryBuild(c, tp, trib, index, type, simplified, z0, peak.x, interior, nodes);
        if (info == null || !info.Stable)
        {
            if (type != TrussType.Howe)
                info = TryBuild(c, tp, trib, index, TrussType.Howe, simplified, z0, peak.x, interior, nodes);
            if (info == null || !info.Stable)
            {
                c.R.Issues.Add(Issue.Error("TESOURA_MECANISMO", $"{kind} {index}: não foi possível montar uma treliça estável.", "Altere o tipo de tesoura ou o painel máximo."));
                return null;
            }
        }
        info.Kind = kind; info.Normal = tp.A;
        // cria elementos
        bool wood = c.Top.IsWood;
        foreach (var b in info.Bars)
        {
            var ni = info.Nodes[b.I]; var nj = info.Nodes[b.J];
            var prof = c.Cat.Profile(b.Profile);
            var axis = (nj.World - ni.World).Normalize();
            var up = axis.Cross(tp.A).Normalize();
            if (up.Z < 0) up = -up;
            if (up.IsZero()) up = tp.R;
            b.Element = Member(c, b.Role, prof, ni.World, nj.World, up, -1);
            if (b.Element != null)
            {
                b.Element.Utilization = b.Utilization;
                b.Element.Data["N"] = $"{b.NMin:0.0} / {b.NMax:0.0} kN";
                b.Element.Data["Peça"] = wood ? Generation.Role.WoodName(b.Role) : b.Role;
                if (wood) b.Element.Name = $"{Generation.Role.WoodName(b.Role)} {prof.Name}";
                if (kind != "Tesoura") b.Element.Name += $" · {kind.ToLowerInvariant()}";
            }
        }
        TrimWebs(c, info, tp);
        info.MassKg = info.Bars.Where(b => b.Element != null).Sum(b => b.Element.MassKg);
        return info;
    }

    /// <summary>
    /// Montantes e diagonais terminam na face dos banzos (não atravessam a perna e a linha):
    /// corta cada barra interna pelos planos das faces internas dos banzos que ela toca.
    /// </summary>
    static void TrimWebs(Ctx c, TrussInfo info, TrussPlane tp)
    {
        var chords = info.Bars.Where(b => b.Element != null && (b.Role == Generation.Role.BanzoSuperior || b.Role == Generation.Role.BanzoInferior)).ToList();
        foreach (var w in info.Bars.Where(b => b.Element != null && (b.Role == Generation.Role.Montante || b.Role == Generation.Role.Diagonal)))
        {
            foreach (var end in new[] { w.I, w.J })
            {
                var other = end == w.I ? w.J : w.I;
                var pEnd = info.Nodes[end].World; var pOther = info.Nodes[other].World;
                // banzos que chegam no nó: usa o primeiro cuja face interna fica entre os dois nós
                CutPlane best = null; double bestT = double.MaxValue;
                foreach (var ch in chords.Where(ch => ch.I == end || ch.J == end))
                {
                    var prof = c.Cat.Profile(ch.Profile);
                    var a = info.Nodes[ch.I].World; var b = info.Nodes[ch.J].World;
                    var axis = (b - a).Normalize();
                    var nrm = axis.Cross(tp.A).Normalize(); // perpendicular ao banzo, no plano da tesoura
                    if (nrm.Dot(pOther - pEnd) < 0) nrm = -nrm;   // aponta para dentro (lado da barra)
                    var face = pEnd + nrm * (prof.Depth / 2);
                    var t = (face - pEnd).Dot((pOther - pEnd).Normalize());
                    if (t <= 0 || t >= pEnd.DistanceTo(pOther) * 0.45) continue;
                    if (t < bestT) { bestT = t; best = new CutPlane { Point = face, Normal = nrm }; }
                }
                if (best != null) w.Element.Cuts.Add(best);
            }
        }
    }

    static TrussInfo TryBuild(Ctx c, TrussPlane tp, double trib, int index, TrussType type, List<(double x, double z)> top, double z0, double xPeak, List<double> interiorSupports, List<double> purlinNodes)
    {
        var info = new TrussInfo { Index = index, Station = tp.At, Span = top[^1].x - top[0].x, Height = top.Max(v => v.z) - z0 };
        double ZtAt(double x)
        {
            for (int i = 0; i + 1 < top.Count; i++)
                if (x >= top[i].x - 1e-9 && x <= top[i + 1].x + 1e-9)
                {
                    var t = (x - top[i].x) / Math.Max(top[i + 1].x - top[i].x, 1e-12);
                    return top[i].z + t * (top[i + 1].z - top[i].z);
                }
            return x < top[0].x ? top[0].z : top[^1].z;
        }
        int Node(double x, double z)
        {
            for (int i = 0; i < info.Nodes.Count; i++)
                if (Math.Abs(info.Nodes[i].X - x) < 0.01 && Math.Abs(info.Nodes[i].Z - z) < 0.01) return i;
            info.Nodes.Add(new TrussNode { X = x, Z = z, World = tp.World(x, z) });
            return info.Nodes.Count - 1;
        }
        var pairs = new HashSet<(int, int)>();
        void Bar(int i, int j, string role, string prof)
        {
            if (i == j) return;
            var key = i < j ? (i, j) : (j, i);
            if (!pairs.Add(key)) return;
            if (Math.Abs(info.Nodes[i].X - info.Nodes[j].X) < 1e-6 && Math.Abs(info.Nodes[i].Z - info.Nodes[j].Z) < 1e-6) return;
            info.Bars.Add(new TrussBar { I = i, J = j, Role = role, Profile = prof });
        }
        string topP = c.Top.Name, botP = c.Bottom.Name, webP = c.Web.Name;
        double xL = top[0].x, xR = top[^1].x;

        if (type == TrussType.Fink || type == TrussType.Pendural)
        {
            int hl = Node(xL, z0), hr = Node(xR, z0), pk = Node(xPeak, ZtAt(xPeak));
            var ml = Node((xL + xPeak) / 2, ZtAt((xL + xPeak) / 2)); var mr = Node((xR + xPeak) / 2, ZtAt((xR + xPeak) / 2));
            Bar(hl, ml, Generation.Role.BanzoSuperior, topP); Bar(ml, pk, Generation.Role.BanzoSuperior, topP);
            Bar(pk, mr, Generation.Role.BanzoSuperior, topP); Bar(mr, hr, Generation.Role.BanzoSuperior, topP);
            if (type == TrussType.Fink)
            {
                var b1 = Node(xL + (xR - xL) / 3, z0); var b2 = Node(xL + 2 * (xR - xL) / 3, z0);
                Bar(hl, b1, Generation.Role.BanzoInferior, botP); Bar(b1, b2, Generation.Role.BanzoInferior, botP); Bar(b2, hr, Generation.Role.BanzoInferior, botP);
                Bar(ml, b1, Generation.Role.Diagonal, webP); Bar(b1, pk, Generation.Role.Diagonal, webP);
                Bar(pk, b2, Generation.Role.Diagonal, webP); Bar(b2, mr, Generation.Role.Diagonal, webP);
                if ((xPeak - xL) / 2 > 2 * c.S.TrussPanelMax)
                    c.R.Issues.Add(Issue.Warn("FINK_PAINEL", $"Tesoura {index}: painel Fink de {(xPeak - xL) / 2:0.00} m excede o recomendado.", "Use Howe para este vão.", "set:Framing.TrussType=Howe"));
            }
            else
            {
                // tesoura simples: pernas, linha, pendural central e duas escoras (do pé do pendural ao meio das pernas)
                var bp = Node(xPeak, z0);
                Bar(hl, bp, Generation.Role.BanzoInferior, botP); Bar(bp, hr, Generation.Role.BanzoInferior, botP);
                Bar(pk, bp, Generation.Role.Montante, webP);
                Bar(bp, ml, Generation.Role.Diagonal, webP); Bar(bp, mr, Generation.Role.Diagonal, webP);
                if ((xR - xL) > 8)
                    c.R.Issues.Add(Issue.Warn("PENDURAL_VAO", $"Tesoura {index}: vão de {xR - xL:0.0} m é grande para tesoura simples com pendural.", "Use Howe (pendurais e escoras).", "set:Framing.TrussType=Howe"));
            }
        }
        else
        {
            // nós: vértices do banzo superior + posições das terças; vãos maiores que o painel máximo são subdivididos
            var xs = top.Select(v => v.x).ToList();
            foreach (var r in purlinNodes)
                if (xs.All(x => Math.Abs(x - r) > 0.12)) xs.Add(r);
            foreach (var w in interiorSupports)
                if (xs.All(x => Math.Abs(x - w) > 0.15)) xs.Add(w);
            xs.Sort();
            var full = new List<double>();
            for (int i = 0; i + 1 < xs.Count; i++)
            {
                var a = xs[i]; var b = xs[i + 1];
                int np = Math.Max(1, (int)Math.Ceiling((b - a) / c.S.TrussPanelMax - 1e-6));
                for (int k = 0; k < np; k++) full.Add(a + k * (b - a) / np);
            }
            full.Add(xs[^1]);
            xs = full;
            var B = xs.Select(x => Node(x, z0)).ToList();
            var T = xs.Select(x => { var z = ZtAt(x); return z - z0 < 0.02 ? Node(x, z0) : Node(x, z); }).ToList();
            for (int i = 0; i + 1 < xs.Count; i++)
            {
                Bar(T[i], T[i + 1], Generation.Role.BanzoSuperior, topP);
                Bar(B[i], B[i + 1], Generation.Role.BanzoInferior, botP);
            }
            for (int i = 0; i < xs.Count; i++)
            {
                bool end = i == 0 || i == xs.Count - 1;
                bool atPeak = Math.Abs(xs[i] - xPeak) < 0.02;
                bool wantVertical = type != TrussType.Warren || end || atPeak;
                if (wantVertical) Bar(T[i], B[i], Generation.Role.Montante, webP);
            }
            for (int i = 0; i + 1 < xs.Count; i++)
            {
                bool left = xs[i + 1] <= xPeak + 1e-6;
                int a, b;
                switch (type)
                {
                    // Howe (tesoura brasileira): pendurais tracionados e escoras comprimidas, do pé do pendural interno até a perna
                    case TrussType.Howe: (a, b) = left ? (T[i], B[i + 1]) : (B[i], T[i + 1]); break;
                    case TrussType.Warren:
                        {
                            int k = left ? i : xs.Count - 2 - i;
                            bool even = k % 2 == 0;
                            (a, b) = left ? (even ? (B[i], T[i + 1]) : (T[i], B[i + 1])) : (even ? (T[i], B[i + 1]) : (B[i], T[i + 1]));
                            break;
                        }
                    default: (a, b) = left ? (B[i], T[i + 1]) : (T[i], B[i + 1]); break; // Pratt
                }
                Bar(a, b, Generation.Role.Diagonal, webP);
            }
        }
        // apoios
        var heelL = info.Nodes.Select((n, i) => (n, i)).Where(t => Math.Abs(t.n.X - xL) < 0.02 && Math.Abs(t.n.Z - z0) < 0.02).Select(t => t.i).FirstOrDefault(-1);
        var heelR = info.Nodes.Select((n, i) => (n, i)).Where(t => Math.Abs(t.n.X - xR) < 0.02 && Math.Abs(t.n.Z - z0) < 0.02).Select(t => t.i).FirstOrDefault(-1);
        if (heelL < 0 || heelR < 0) { info.Stable = false; return info; }
        info.Nodes[heelL].FixX = true; info.Nodes[heelL].FixZ = true;
        info.Nodes[heelR].FixZ = true;
        foreach (var w in interiorSupports)
        {
            var ni = info.Nodes.Select((n, i) => (n, i)).Where(t => Math.Abs(t.n.Z - z0) < 0.02).OrderBy(t => Math.Abs(t.n.X - w)).First().i;
            info.Nodes[ni].FixZ = true;
        }
        SolveTruss(c, info, trib, tp);
        return info;
    }

    static void SolveTruss(Ctx c, TrussInfo info, double trib, TrussPlane tp)
    {
        // cargas nos nós superiores
        var topNodes = new HashSet<int>();
        foreach (var b in info.Bars.Where(b => b.Role == Generation.Role.BanzoSuperior)) { topNodes.Add(b.I); topNodes.Add(b.J); }
        var sorted = topNodes.OrderBy(i => info.Nodes[i].X).ToList();
        double w = c.S.WindSuction;
        var gravity = new double[info.Nodes.Count];
        var uplift = new double[info.Nodes.Count];
        for (int k = 0; k < sorted.Count; k++)
        {
            var n = info.Nodes[sorted[k]];
            var x0 = k > 0 ? (info.Nodes[sorted[k - 1]].X + n.X) / 2 : n.X;
            var x1 = k < sorted.Count - 1 ? (info.Nodes[sorted[k + 1]].X + n.X) / 2 : n.X;
            var wpt = tp.World(n.X, 0);
            var plane = c.M.PlaneAt(wpt.X, wpt.Y) ?? c.M.Planes.First();
            var cos = Math.Max(Math.Cos(plane.SlopeRad), 0.1);
            var (g, q) = AreaLoads(c, plane.SlopeRad, true, true, plane.Id);
            var area = (x1 - x0) * trib;
            gravity[sorted[k]] += -Checks.GammaF * (g / cos + q) * area;
            uplift[sorted[k]] += (-(1.0 * g / cos) + Checks.GammaF * w) * area;
        }
        // peso próprio das barras
        foreach (var b in info.Bars)
        {
            var prof = c.Cat.Profile(b.Profile);
            var L = Math.Sqrt(Math.Pow(info.Nodes[b.J].X - info.Nodes[b.I].X, 2) + Math.Pow(info.Nodes[b.J].Z - info.Nodes[b.I].Z, 2));
            var wkN = prof.MassPerMeter(c.Wood.Density) * L * 0.00981;
            gravity[b.I] -= Checks.GammaF * wkN / 2; gravity[b.J] -= Checks.GammaF * wkN / 2;
            uplift[b.I] -= wkN / 2; uplift[b.J] -= wkN / 2;
        }
        var bars = info.Bars.Select(b =>
        {
            var prof = c.Cat.Profile(b.Profile);
            var mp = MaterialProps.For(prof, c.Wood, c.Steel);
            return (b.I, b.J, mp.E * 1e3 * prof.Section.Area);
        }).ToList();

        for (int i = 0; i < info.Nodes.Count; i++) { info.Nodes[i].Fx = 0; info.Nodes[i].Fz = gravity[i]; }
        if (!TrussSolver.Solve(info.Nodes, bars, out var f1)) { info.Stable = false; return; }
        double[] f2 = null;
        if (w > 0)
        {
            for (int i = 0; i < info.Nodes.Count; i++) info.Nodes[i].Fz = uplift[i];
            TrussSolver.Solve(info.Nodes, bars, out f2);
        }
        for (int b = 0; b < info.Bars.Count; b++)
        {
            var bar = info.Bars[b];
            bar.N = f1[b];
            bar.NMax = Math.Max(f1[b], f2?[b] ?? f1[b]);
            bar.NMin = Math.Min(f1[b], f2?[b] ?? f1[b]);
            var prof = c.Cat.Profile(bar.Profile);
            var mp = MaterialProps.For(prof, c.Wood, c.Steel);
            var L = Math.Sqrt(Math.Pow(info.Nodes[bar.J].X - info.Nodes[bar.I].X, 2) + Math.Pow(info.Nodes[bar.J].Z - info.Nodes[bar.I].Z, 2));
            bar.Utilization = Checks.Axial(prof, mp, L, bar.NMax, bar.NMin).Utilization;
        }
    }

    /// <summary>Cargas de área (kN/m² inclinado para permanente; kN/m² horizontal para sobrecarga).</summary>
    static (double g, double q) AreaLoads(Ctx c, double slope, bool includeRafters, bool includeBattens, int planeId = -1)
    {
        double g = c.GTile + c.S.ExtraDeadLoad;
        if (includeBattens && c.UseBattens) g += c.Batten.MassPerMeter(c.Wood.Density) / c.Gauge * 0.00981;
        if (includeRafters && c.UseRafters) g += c.Rafter.MassPerMeter(c.Wood.Density) / c.S.RafterSpacing * 0.00981;
        if (planeId >= 0 && c.S.ExtraLoadByPlane != null && c.S.ExtraLoadByPlane.TryGetValue(planeId, out var extra)) g += extra;
        return (g, c.S.LiveLoad);
    }

    static CheckResult BeamCheckFor(Ctx c, Profile prof, MaterialProps mp, double span, double tribWidth, double slope, double gArea, double qArea, bool restrained, double weakFactor)
    {
        var cos = Math.Cos(slope); var sin = Math.Sin(slope);
        double self = prof.MassPerMeter(c.Wood.Density) * 0.00981;
        double gLine = gArea * tribWidth + self;
        double qLine = qArea * tribWidth * cos; // sobrecarga horizontal → por metro inclinado
        double limit = prof.IsWood ? c.S.DeflectionLimitWood : c.S.DeflectionLimitSteel;
        return Checks.Beam(prof, mp, span, gLine * cos, qLine * cos, gLine * sin, qLine * sin, c.S.WindSuction * tribWidth, limit, restrained, weakFactor);
    }

    // ------------------------------------------------------------------ frechal sob as tesouras
    /// <summary>Contorno das paredes (apoios) em planta: apoios lidos do Revit ou contorno do telhado menos o beiral.</summary>
    static List<List<Vec2>> WallLoops(Ctx c)
    {
        var res = new List<List<Vec2>>();
        foreach (var f in c.M.Footprint)
        {
            if (f == null || f.Count < 3) continue;
            var o = Poly2.Offset(Poly2.EnsureCcw(f), c.S.Overhang);
            if (o != null && o.Count >= 3 && Poly2.Area(o) > 0.5) res.Add(o);
        }
        return res;
    }

    /// <summary>Peça horizontal ao longo de um contorno fechado, com meia-esquadria nos cantos.</summary>
    static void Ring(Ctx c, List<Vec2> loop, double zc, string role, Profile prof, double inset = 0)
    {
        int n = loop.Count;
        for (int i = 0; i < n; i++)
        {
            Vec2 p0 = loop[(i - 1 + n) % n], a = loop[i], b = loop[(i + 1) % n], p3 = loop[(i + 2) % n];
            var d = (b - a).Normalize();
            if ((b - a).Length < 0.2) continue;
            var dPrev = (a - p0).Normalize(); var dNext = (p3 - b).Normalize();
            var ba = (dPrev + d).Normalize(); var bb = (d + dNext).Normalize();
            var A = new Vec3(a.X, a.Y, zc); var B = new Vec3(b.X, b.Y, zc);
            var e = Member(c, role, prof, A, B, Vec3.UnitZ, -1,
                ba.Length > 1e-6 ? new CutPlane { Point = A, Normal = ba.ToVec3() } : null,
                bb.Length > 1e-6 ? new CutPlane { Point = B, Normal = -bb.ToVec3() } : null);
            if (e != null) e.Data["Apoio"] = "parede";
        }
    }

    static void GenerateWallPlates(Ctx c)
    {
        if (c.TrussBaseZ is not double z0) return;
        var zc = z0 - c.Bottom.Depth / 2 - c.WallPlate.Depth / 2;
        foreach (var loop in WallLoops(c)) Ring(c, loop, zc, Generation.Role.Frechal, c.WallPlate);
    }

    // ------------------------------------------------------------------ pontaletes sobre laje
    /// <summary>
    /// Terças, cumeeira, frechal e espigões apoiados em pontaletes sobre a laje (prática comum em casas com laje):
    /// pontaletes a cada "Espaçamento dos pontaletes", topo cortado na face inferior da peça, mãos-francesas nos altos.
    /// </summary>
    static void GeneratePosts(Ctx c)
    {
        var carriers = c.R.Elements.Where(e => e.Kind == ShapeKind.Member && e.Role is Generation.Role.Terca or Generation.Role.Cumeeira or Generation.Role.Frechal
            or Generation.Role.Espigao or Generation.Role.Rincao).ToList();
        if (carriers.Count == 0) return;
        Vec3 Bottom(GenElement e, Vec3 p, out Vec3 up)
        {
            var prof = c.Cat.Profile(e.Profile);
            up = Gen.UpFor(e.Direction, e.Up);
            return p - up * (prof.Depth / 2);
        }
        double slabZ = c.S.SlabElevation;
        if (double.IsNaN(slabZ))
        {
            var low = carriers.Where(e => e.Role is Generation.Role.Frechal or Generation.Role.Terca).DefaultIfEmpty(carriers[0])
                .Min(e => Math.Min(Bottom(e, e.Start, out _).Z, Bottom(e, e.End, out _).Z) - c.Cat.Profile(e.Profile).Width / 2 * Math.Abs(Gen.UpFor(e.Direction, e.Up).Cross(e.Direction).Z));
            slabZ = low - c.S.PostMinHeight;
        }
        var brace = c.Cat.Profile("Caibro 6x6") ?? c.Post;
        int count = 0;
        var done = new List<Vec3>();
        foreach (var e in carriers)
        {
            var L = e.AxisLength;
            var inset = Math.Min(0.15, L / 4);
            int n = Math.Max(1, (int)Math.Ceiling((L - 2 * inset) / c.S.PostSpacing - 1e-6));
            for (int i = 0; i <= n; i++)
            {
                var p = e.Start + e.Direction * (inset + i * (L - 2 * inset) / n);
                if (done.Any(q => q.Horizontal.DistanceTo(p.Horizontal) < c.Post.Width * 1.5)) continue; // cruzamento já apoiado
                var bot = Bottom(e, p, out var up);
                var h = bot.Z - slabZ;
                if (h < 0.03) continue;
                done.Add(p);
                var top = new Vec3(p.X, p.Y, bot.Z + c.Post.Width); // passa da face; o corte acerta
                var post = Member(c, Generation.Role.Pontalete, c.Post, new Vec3(p.X, p.Y, slabZ), top, e.Direction.Horizontal.IsZero() ? Vec3.UnitX : e.Direction.Horizontal, e.PlaneId,
                    new CutPlane { Point = bot, Normal = -up });
                if (post == null) continue;
                post.Data["Apoia"] = e.Role;
                count++;
                if (c.S.KneeBraces && h > 1.2 && brace != null)
                {
                    var hd = e.Direction.Horizontal.Normalize();
                    if (hd.IsZero()) continue;
                    foreach (var sgn in new[] { -1.0, 1.0 })
                    {
                        var along = hd * sgn;
                        var a = new Vec3(p.X, p.Y, bot.Z - 0.6) + along * (c.Post.Width / 2);
                        var tip = p + e.Direction * (sgn * 0.6 * (e.Direction.Dot(hd) >= 0 ? 1 : -1));
                        var b = Bottom(e, tip, out var up2);
                        if (b.DistanceTo(a) < 0.3) continue;
                        Member(c, Generation.Role.MaoFrancesa, brace, a, b + up2 * 0.02, along.Cross(Vec3.UnitZ), e.PlaneId,
                            new CutPlane { Point = b, Normal = -up2 }, new CutPlane { Point = a, Normal = along });
                    }
                }
            }
        }
        c.R.Summary["Pontaletes"] = count.ToString();
        c.R.Summary["Cota da laje"] = $"{slabZ:0.00} m";
    }

    // ------------------------------------------------------------------ testeira
    /// <summary>Testeira: tábua na ponta dos caibros, no beiral e nas empenas.</summary>
    static void GenerateFascia(Ctx c)
    {
        double t = Math.Max(c.M.Thickness, 0) + (c.UseBattens ? c.Batten.Depth : 0);
        foreach (var edge in c.M.Edges.Where(e => e.Type is EdgeType.Beiral or EdgeType.Empena))
        {
            var p = c.M.Plane(edge.PlaneIds.FirstOrDefault());
            if (p == null || p.IsFlat) continue;
            var axis = (edge.B - edge.A).Normalize();
            var nb = Vec3.UnitZ.Cross(axis).Normalize();
            var inner = p.Frame.ToWorld(Poly2.Centroid(p.Local));
            if (nb.Dot(inner - edge.A) > 0) nb = -nb; // para fora
            var cos = Math.Max(Math.Cos(p.SlopeRad), 0.2);
            var drop = edge.Type == EdgeType.Beiral ? t / cos : t / cos;
            var up = Gen.UpFor(axis, Vec3.UnitZ);
            var off = nb * (c.Fascia.Width / 2) - Vec3.UnitZ * drop - up * (c.Fascia.Depth / 2);
            var a = edge.A + off - axis * c.Fascia.Width; var b = edge.B + off + axis * c.Fascia.Width;
            var e = Member(c, Generation.Role.Testeira, c.Fascia, a, b, up, p.Id);
            if (e != null) e.Data["Borda"] = edge.Type == EdgeType.Beiral ? "beiral" : "empena";
        }
    }

    // ------------------------------------------------------------------ contraventamento
    static void GenerateBracing(Ctx c)
    {
        if (c.Stations.Count < 2) return;
        var pairs = new List<(double, double)>();
        int bays = Math.Min(c.S.BracingBays, Math.Max(1, (c.Stations.Count - 1) / 2));
        for (int i = 0; i < bays; i++)
        {
            pairs.Add((c.Stations[i], c.Stations[i + 1]));
            var j = c.Stations.Count - 1 - i;
            if (j - 1 > i) pairs.Add((c.Stations[j - 1], c.Stations[j]));
        }
        pairs = pairs.Distinct().ToList();
        foreach (var p in c.M.Planes.Where(p => !p.IsFlat && Math.Abs(p.Frame.U.Dot(c.D)) > 0.9))
        {
            var L = BuildLayer(c, p, c.CT + (c.Top?.Depth ?? 0) / 2 + c.Bracing.Depth / 2);
            if (!L.Valid) continue;
            double U(double st) => (st - p.Frame.Origin.Dot(c.D)) / p.Frame.U.Dot(c.D);
            foreach (var (sa, sb) in pairs)
            {
                var ia = Poly2.ClipLine(L.Poly, L.Holes, new Vec2(U(sa), 0), new Vec2(0, 1)).OrderByDescending(t => t.T1 - t.T0).FirstOrDefault();
                var ib = Poly2.ClipLine(L.Poly, L.Holes, new Vec2(U(sb), 0), new Vec2(0, 1)).OrderByDescending(t => t.T1 - t.T0).FirstOrDefault();
                if (ia.T1 - ia.T0 < 0.5 || ib.T1 - ib.T0 < 0.5) continue;
                var v0 = Math.Max(ia.T0, ib.T0) + 0.05; var v1 = Math.Min(ia.T1, ib.T1) - 0.05;
                // só entre o apoio (parede) e a cumeeira: nada no beiral
                if (c.PurlinVs.TryGetValue(p.Id, out var pvs) && pvs.Count >= 2) { v0 = Math.Max(v0, pvs[0]); v1 = Math.Min(v1, pvs[^1]); }
                if (v1 - v0 < 0.5) continue;
                var a0 = p.Frame.ToWorld(new Vec2(U(sa), v0), -L.Offset); var a1 = p.Frame.ToWorld(new Vec2(U(sa), v1), -L.Offset);
                var b0 = p.Frame.ToWorld(new Vec2(U(sb), v0), -L.Offset); var b1 = p.Frame.ToWorld(new Vec2(U(sb), v1), -L.Offset);
                Member(c, Generation.Role.Contraventamento, c.Bracing, a0, b1, p.Normal, p.Id);
                Member(c, Generation.Role.Contraventamento, c.Bracing, b0, a1, p.Normal, p.Id);
            }
        }
        if (c.S.LongitudinalBracing && c.R.Trusses.Count(t => t.Kind == "Tesoura") >= 2)
        {
            var ts = c.R.Trusses.Where(t => t.Kind == "Tesoura").OrderBy(t => t.Station).ToList();
            for (int i = 0; i + 1 < ts.Count; i++)
            {
                var ta = ts[i]; var tb = ts[i + 1];
                var pa = PeakPair(ta); var pb = PeakPair(tb);
                if (pa.bottom == null || pb.bottom == null) continue;
                Member(c, Generation.Role.Travamento, c.Bracing, pa.bottom.World, pb.bottom.World, Vec3.UnitZ, -1);
                bool endBay = i < c.S.BracingBays || i >= ts.Count - 1 - c.S.BracingBays;
                if (endBay && pa.top != null && pb.top != null && pa.top.Z - pa.bottom.Z > 0.3)
                {
                    Member(c, Generation.Role.Contraventamento, c.Bracing, pa.top.World, pb.bottom.World, c.Pdir, -1);
                    Member(c, Generation.Role.Contraventamento, c.Bracing, pa.bottom.World, pb.top.World, c.Pdir, -1);
                }
            }
        }
    }

    static (TrussNode top, TrussNode bottom) PeakPair(TrussInfo t)
    {
        var top = t.Nodes.OrderByDescending(n => n.Z).FirstOrDefault();
        if (top == null) return (null, null);
        var z0 = t.Nodes.Min(n => n.Z);
        var bottom = t.Nodes.Where(n => Math.Abs(n.Z - z0) < 0.02).OrderBy(n => Math.Abs(n.X - top.X)).FirstOrDefault();
        return (top, bottom);
    }

    // ------------------------------------------------------------------ tirantes de terça
    static void GenerateSagRods(Ctx c)
    {
        if (!c.Purlin.IsSteel) return;
        foreach (var p in c.M.Planes.Where(p => !p.IsFlat))
        {
            bool need = c.S.SagRods == SagRodMode.Sempre;
            if (!need)
            {
                var mp = MaterialProps.For(c.Purlin, c.Wood, c.Steel);
                var span = PurlinSpan(c, p);
                var (g, q) = AreaLoads(c, p.SlopeRad, true, true, p.Id);
                var r1 = BeamCheckFor(c, c.Purlin, mp, span, c.PurlinSpacing, p.SlopeRad, g, q, c.UseRafters, 1.0);
                need = r1.Utilization > 1.0 && !c.UseRafters;
            }
            if (!need) continue;
            c.SagRodPlanes[p.Id] = true;
            var L = BuildLayer(c, p, c.CP);
            if (!L.Valid || !c.PurlinVs.TryGetValue(p.Id, out var vs) || vs.Count < 2) continue;
            var us = new List<double>();
            if (c.Stations.Count >= 2 && Math.Abs(p.Frame.U.Dot(c.D)) > 0.9)
                for (int i = 0; i + 1 < c.Stations.Count; i++)
                    us.Add(((c.Stations[i] + c.Stations[i + 1]) / 2 - p.Frame.Origin.Dot(c.D)) / p.Frame.U.Dot(c.D));
            else us.Add((L.Poly.Min(v => v.X) + L.Poly.Max(v => v.X)) / 2);
            foreach (var u in us)
                foreach (var (a, b, _, _) in Clip(L, new Vec2(u, 0), new Vec2(0, 1), 0.3))
                {
                    var va = Math.Max(a.Y, vs.First()); var vb = Math.Min(b.Y, vs.Last());
                    if (vb - va < 0.3) continue;
                    Member(c, Generation.Role.TiranteTerca, c.SagRod, p.Frame.ToWorld(new Vec2(u, va), -c.CP), p.Frame.ToWorld(new Vec2(u, vb), -c.CP), p.Normal, p.Id);
                }
        }
        if (c.SagRodPlanes.Count > 0)
            c.R.Issues.Add(Issue.Info("TIRANTES", $"Tirantes de terça gerados em {c.SagRodPlanes.Count} água(s) para travar o eixo fraco."));
    }

    static double PurlinSpan(Ctx c, RoofPlane p)
    {
        if (c.UseTrusses && c.Stations.Count >= 2)
        {
            double max = 0;
            for (int i = 0; i + 1 < c.Stations.Count; i++) max = Math.Max(max, c.Stations[i + 1] - c.Stations[i]);
            return max;
        }
        var us = p.Local.Select(v => v.X).ToList();
        return us.Max() - us.Min();
    }

    // ------------------------------------------------------------------ verificação
    static void CheckMembers(Ctx c)
    {
        var fails = new Dictionary<string, int>();
        var worst = new Dictionary<string, double>();
        foreach (var e in c.R.Elements.Where(e => e.Category == Cat.Estrutura))
        {
            if (!double.IsNaN(e.Utilization)) { Track(e); continue; }
            var prof = c.Cat.Profile(e.Profile);
            if (prof == null) continue;
            var p = c.M.Plane(e.PlaneId);
            if (p == null) continue;
            var mp = MaterialProps.For(prof, c.Wood, c.Steel);
            CheckResult res = null;
            switch (e.Role)
            {
                case Generation.Role.Ripa:
                    {
                        var span = c.UseRafters ? c.S.RafterSpacing : (c.UsePurlins ? c.PurlinSpacing : c.S.TrussSpacing);
                        var (g, q) = AreaLoads(c, p.SlopeRad, false, false, p.Id);
                        res = BeamCheckFor(c, prof, mp, span, c.Gauge, p.SlopeRad, g - c.S.ExtraDeadLoad, q, true, 1);
                        break;
                    }
                case Generation.Role.Caibro:
                    {
                        var span = MaxGap(c.PurlinVs.TryGetValue(p.Id, out var vs) ? vs : null, c.PurlinSpacing);
                        var (g, q) = AreaLoads(c, p.SlopeRad, false, true, p.Id);
                        res = BeamCheckFor(c, prof, mp, span, c.S.RafterSpacing, p.SlopeRad, g, q, true, 1);
                        break;
                    }
                case Generation.Role.Terca:
                case Generation.Role.Cumeeira:
                    {
                        var span = PurlinSpan(c, p);
                        var trib = MaxGap(c.PurlinVs.TryGetValue(p.Id, out var vs) ? vs : null, c.PurlinSpacing);
                        var (g, q) = AreaLoads(c, p.SlopeRad, true, true, p.Id);
                        var sag = c.SagRodPlanes.ContainsKey(p.Id);
                        res = BeamCheckFor(c, prof, mp, span, trib, p.SlopeRad, g, q, c.UseRafters || e.Role == Generation.Role.Cumeeira, sag ? 0.5 : 1.0);
                        break;
                    }
            }
            if (res == null) continue;
            e.Utilization = res.Utilization;
            e.Data["Verificação"] = res.Note;
            Track(e);
        }
        void Track(GenElement e)
        {
            if (double.IsNaN(e.Utilization)) return;
            worst[e.Role] = Math.Max(worst.TryGetValue(e.Role, out var w) ? w : 0, e.Utilization);
            if (e.Utilization > 1.0) fails[e.Role] = (fails.TryGetValue(e.Role, out var n) ? n : 0) + 1;
        }
        foreach (var kv in fails)
        {
            var (field, current) = kv.Key switch
            {
                Generation.Role.Ripa => ("BattenProfile", c.S.BattenProfile),
                Generation.Role.Caibro => ("RafterProfile", c.S.RafterProfile),
                Generation.Role.Terca => ("PurlinProfile", c.S.PurlinProfile),
                Generation.Role.Cumeeira => ("RidgeProfile", c.S.RidgeProfile),
                Generation.Role.BanzoSuperior => ("TopChordProfile", c.S.TopChordProfile),
                Generation.Role.BanzoInferior => ("BottomChordProfile", c.S.BottomChordProfile),
                _ => ("WebProfile", c.S.WebProfile)
            };
            var better = NextProfile(c, current, worst[kv.Key]);
            c.R.Issues.Add(Issue.Error("VERIFICACAO", $"{kv.Value} peça(s) de {kv.Key} com utilização acima de 100% (máx. {worst[kv.Key] * 100:0}%).",
                better != null ? $"Use {better} ou reduza o espaçamento." : "Reduza o espaçamento ou aumente a seção.",
                better != null ? $"set:Framing.{field}={better}" : null));
        }
        foreach (var kv in worst.Where(kv => kv.Value > 0.9 && kv.Value <= 1.0))
            c.R.Issues.Add(Issue.Warn("VERIFICACAO_LIMITE", $"{kv.Key}: utilização próxima do limite ({kv.Value * 100:0}%)."));
        if (worst.Count > 0)
            c.R.Summary["Utilização máxima"] = $"{worst.Values.Max() * 100:0}%";
        c.R.Issues.Add(Issue.Info("VERIFICACAO_INDICATIVA", "A verificação estrutural é indicativa (pré-dimensionamento) e não substitui o projeto do responsável técnico."));
    }

    static double MaxGap(List<double> vs, double fallback)
    {
        if (vs == null || vs.Count < 2) return fallback;
        double m = 0;
        for (int i = 0; i + 1 < vs.Count; i++) m = Math.Max(m, vs[i + 1] - vs[i]);
        return m > 0 ? m : fallback;
    }

    /// <summary>Próximo perfil do mesmo material com módulo resistente suficiente.</summary>
    static string NextProfile(Ctx c, string current, double util)
    {
        var p = c.Cat.Profile(current);
        if (p == null) return null;
        var need = p.Section.Wx * util * 1.05;
        var needI = p.Section.Ix * util * 1.05;
        return c.Cat.Profiles.Where(x => x.Material == p.Material && x.Shape == p.Shape && x.Section.Wx >= need && x.Section.Ix >= needI && x.Name != p.Name)
            .OrderBy(x => x.Section.Area).Select(x => x.Name).FirstOrDefault()
            ?? c.Cat.Profiles.Where(x => x.Material == p.Material && x.Section.Wx >= need && x.Name != p.Name)
            .OrderBy(x => x.Section.Area).Select(x => x.Name).FirstOrDefault();
    }

    // ------------------------------------------------------------------ ligações
    static void Connections(Ctx c)
    {
        var r = c.R;
        var steelHot = c.Top?.Material == MaterialKind.AcoLaminado;
        var steelLight = c.Top?.Material == MaterialKind.AcoLeve;
        int plates = 0, bolts = 0, screws = 0, nails = 0, gussets = 0, basePlates = 0, anchors = 0, cleats = 0, heelAnchors = 0;
        foreach (var t in r.Trusses)
        {
            var deg = new int[t.Nodes.Count];
            foreach (var b in t.Bars) { deg[b.I]++; deg[b.J]++; }
            var plateSize = steelLight ? 0.15 : 0.22;
            for (int i = 0; i < t.Nodes.Count; i++)
            {
                var k = deg[i];
                if (k < 2) continue;
                var n = t.Nodes[i];
                bool support = n.FixZ;
                if (c.Top.IsWood)
                {
                    switch (c.S.WoodConnection)
                    {
                        case WoodConnection.ChapaDentada: plates += 2; break;
                        case WoodConnection.Parafusos: bolts += 2 * (k - 1); break;
                        default: nails += 6 * (k - 1); break;
                    }
                }
                else if (steelHot) { gussets++; bolts += c.S.BoltsPerConnection * k; }
                else { screws += c.S.ScrewsPerConnection * (k - 1); }
                if (support)
                {
                    if (steelHot) { basePlates++; anchors += 4; }
                    else if (steelLight) { cleats++; anchors += 2; }
                    else heelAnchors++;
                }
                if (c.S.ModelConnections && (k >= 3 || support))
                {
                    var thick = steelHot ? 0.008 : (c.Top.IsWood ? 0.002 : 0.0015);
                    var N = t.Normal.IsZero() ? c.D : t.Normal.Normalize();
                    var inPlane = Vec3.UnitZ.Cross(N).Normalize();
                    var offsetD = (c.Top.Width / 2 + thick / 2);
                    // madeira com chapa de dentes: uma chapa em cada face da tesoura; aço: chapa gusset no plano médio
                    var sides = c.Top.IsWood ? new[] { -1.0, 1.0 } : new[] { 1.0 };
                    foreach (var sg in sides)
                    {
                        var center = n.World + N * (offsetD * sg);
                        var el = Gen.Box($"LIG-NO-{t.Index}-{i}{(sg < 0 ? "a" : "")}", Cat.Ligacao, Generation.Role.ChapaNo,
                            $"{(c.Top.IsWood ? "Chapa de dentes" : "Chapa de nó")} {t.TypeMark ?? "T"}{t.Index}", center, inPlane, Vec3.UnitZ, plateSize, plateSize * (support ? 0.8 : 1), thick,
                            "Roofix Aço galvanizado");
                        el.Stage = 2; el.Group = t.Index;
                        el.MassKg = plateSize * plateSize * thick * 7850;
                        r.Add(el);
                    }
                    if (support && (steelHot || steelLight))
                    {
                        var bp = Gen.Box($"LIG-BASE-{t.Index}-{i}", Cat.Ligacao, Generation.Role.PlacaBase, $"Placa de base T{t.Index}",
                            n.World - Vec3.UnitZ * ((c.Bottom.Depth / 2) + 0.008), inPlane, N, 0.25, 0.20, 0.016, "Roofix Aço galvanizado");
                        bp.Stage = 1; bp.MassKg = 0.25 * 0.2 * 0.016 * 7850;
                        r.Add(bp);
                    }
                }
            }
        }
        // cruzamentos
        var members = r.Elements.Where(e => e.Category == Cat.Estrutura).ToList();
        var purlins = members.Where(e => e.Role is Generation.Role.Terca or Generation.Role.Cumeeira or Generation.Role.Frechal).ToList();
        int purlinTruss = 0;
        foreach (var pm in purlins)
        {
            if (c.Stations.Count == 0) { purlinTruss += 2; continue; }
            var sa = pm.Start.Dot(c.D); var sb = pm.End.Dot(c.D);
            if (Math.Abs(pm.Direction.Dot(c.D)) > 0.9)
                purlinTruss += c.Stations.Count(st => st >= Math.Min(sa, sb) - 0.05 && st <= Math.Max(sa, sb) + 0.05);
            else purlinTruss += 2;
        }
        int rafterPurlin = 0, battenRafter = 0;
        foreach (var g in members.GroupBy(e => e.PlaneId).Where(g => g.Key >= 0))
        {
            var p = c.M.Plane(g.Key);
            if (p == null) continue;
            var pv = g.Where(e => e.Role is Generation.Role.Terca or Generation.Role.Frechal or Generation.Role.Cumeeira).Select(e => p.Frame.ToLocal(e.Start).Y).ToList();
            foreach (var rf in g.Where(e => e.Role is Generation.Role.Caibro or Generation.Role.Chevron))
            {
                var va = p.Frame.ToLocal(rf.Start).Y; var vb = p.Frame.ToLocal(rf.End).Y;
                rafterPurlin += pv.Count(v => v >= Math.Min(va, vb) - 0.05 && v <= Math.Max(va, vb) + 0.05);
            }
            var ru = g.Where(e => e.Role == Generation.Role.Caibro).Select(e => p.Frame.ToLocal(e.Start).X).ToList();
            foreach (var bt in g.Where(e => e.Role == Generation.Role.Ripa))
            {
                var ua = p.Frame.ToLocal(bt.Start).X; var ub = p.Frame.ToLocal(bt.End).X;
                battenRafter += ru.Count(u => u >= Math.Min(ua, ub) - 0.02 && u <= Math.Max(ua, ub) + 0.02);
            }
        }
        if (c.UsePurlins)
        {
            if (c.Purlin.IsSteel) { cleats += purlinTruss; if (c.Purlin.Material == MaterialKind.AcoLaminado) bolts += 2 * purlinTruss; else screws += 4 * purlinTruss; }
            else nails += c.S.NailsPerCrossing * 2 * purlinTruss;
        }
        if (c.UseRafters) { if (c.Rafter.IsSteel) screws += 2 * rafterPurlin; else nails += c.S.NailsPerCrossing * rafterPurlin; }
        if (c.UseBattens) { if (c.Batten.IsSteel) screws += 2 * battenRafter; else nails += c.S.NailsPerCrossing * battenRafter; }
        if (c.UseBattens && !c.UseRafters && c.Batten.IsSteel)
            screws += 2 * members.Count(e => e.Role == Generation.Role.Ripa) * Math.Max(1, c.Stations.Count / 2);

        r.Item("Ligações", "Chapa de dentes estampados", "un", plates);
        r.Item("Ligações", "Parafuso de ligação", "un", bolts);
        r.Item("Ligações", "Parafuso autobrocante", "un", screws);
        r.Item("Ligações", "Prego", "un", nails);
        r.Item("Ligações", "Chapa gusset", "un", gussets);
        r.Item("Ligações", "Placa de base", "un", basePlates, null, "Apoios");
        r.Item("Ligações", "Chumbador", "un", anchors);
        r.Item("Ligações", "Cantoneira de apoio", "un", cleats);
        r.Item("Ligações", "Ancoragem de tesoura", "un", heelAnchors, null, "Apoios");
        r.Item("Montagem", "Içamento de tesoura", "un", r.Trusses.Count, "", "Içamento de tesoura");
    }

    static void Protection(Ctx c)
    {
        var members = c.R.Elements.Where(e => e.Category == Cat.Estrutura).ToList();
        var wood = members.Where(e => c.Cat.Profile(e.Profile)?.IsWood == true).Sum(e => e.VolumeM3);
        var steel = members.Where(e => c.Cat.Profile(e.Profile)?.IsSteel == true).ToList();
        var steelKg = steel.Sum(e => e.MassKg) + c.R.Elements.Where(e => e.Category == Cat.Ligacao).Sum(e => e.MassKg);
        var paint = steel.Where(e => c.Cat.Profile(e.Profile).Material == MaterialKind.AcoLaminado).Sum(e => c.Cat.Profile(e.Profile).Section.Perimeter * e.LengthM);
        if (wood > 0 && c.S.Protection == ProtectionType.TratamentoAutoclave) c.R.Item("Proteção", "Tratamento de madeira", "m³", wood);
        if (paint > 0 && c.S.Protection == ProtectionType.Pintura) c.R.Item("Proteção", "Pintura", "m²", paint);
        if (steelKg > 0 && c.S.Protection == ProtectionType.Galvanizacao) c.R.Item("Proteção", "Galvanização", "kg", steelKg);
    }

    static void Summarize(Ctx c)
    {
        var m = c.R.Elements.Where(e => e.Category == Cat.Estrutura).ToList();
        foreach (var g in m.GroupBy(e => e.Role).OrderBy(g => Generation.Role.Stage(g.Key)))
            c.R.Summary[g.Key] = $"{g.Count()} peças · {g.Sum(e => e.LengthM):0.0} m";
        var wood = m.Sum(e => e.VolumeM3);
        var steel = m.Where(e => c.Cat.Profile(e.Profile)?.IsSteel == true).Sum(e => e.MassKg);
        if (wood > 0) c.R.Summary["Madeira"] = $"{wood:0.00} m³";
        if (steel > 0) c.R.Summary["Aço"] = $"{steel:0} kg";
        c.R.Summary["Espaçamento de terças"] = c.UsePurlins ? $"{c.PurlinSpacing:0.00} m" : "—";
        if (c.UseBattens) c.R.Summary["Galga"] = $"{c.Gauge:0.000} m";
    }
}
