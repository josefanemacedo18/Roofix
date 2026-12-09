using Roofix.Core.Catalog;
using Roofix.Core.Generation;
using Roofix.Core.Geometry;

namespace Roofix.Core.Detail;

/// <summary>Hachura de cada material no corte (NBR 6492: elementos cortados com hachura e traço mais grosso).</summary>
public enum Hatch { Nenhuma, Alvenaria, Concreto, MadeiraCorte, MadeiraVeio, Argamassa, Reboco, Telha, Metal, Manta, Forro }

/// <summary>Espessura de traço: corte (grosso), vista (médio), fina (hachuras, cotas), oculta (tracejada), interrupção.</summary>
public enum Pen { Corte, Vista, Fina, Oculta }

public enum DetailKind { Beiral, Platibanda, Cumeeira }

/// <summary>Região fechada hachurada (vira FilledRegion no Revit). Coordenadas em metros: X horizontal, Y vertical.</summary>
public sealed class DRegion
{
    public List<Vec2> Loop { get; set; } = new();
    public Hatch Hatch { get; set; }
    /// <summary>Ângulo do veio (madeira em corte longitudinal), graus.</summary>
    public double Angle { get; set; }
    /// <summary>Traço do contorno.</summary>
    public Pen Edge { get; set; } = Pen.Corte;
    /// <summary>Nome da peça (nomenclatura usada nas notas).</summary>
    public string Label { get; set; }
}

public sealed class DLine
{
    public List<Vec2> Points { get; set; } = new();
    public Pen Pen { get; set; }
}

/// <summary>Nota com linha de chamada: Anchor = ponto na peça; Text = posição do texto.</summary>
public sealed class DNote
{
    public Vec2 Anchor { get; set; }
    public Vec2 Text { get; set; }
    public string Content { get; set; }
}

/// <summary>Cota linear entre A e B, medida na direção Dir, afastada Offset.</summary>
public sealed class DDim
{
    public Vec2 A { get; set; }
    public Vec2 B { get; set; }
    public Vec2 Dir { get; set; } = new(1, 0);
    public double Offset { get; set; }
    public string Text { get; set; }
}

public sealed class DetailDrawing
{
    public string Title { get; set; }
    public List<DRegion> Regions { get; } = new();
    public List<DLine> Lines { get; } = new();
    public List<DNote> Notes { get; } = new();
    public List<DDim> Dims { get; } = new();
    /// <summary>Texto solto (ex.: inclinação), posição e conteúdo.</summary>
    public List<(Vec2 At, string Text)> Labels { get; } = new();

    public (Vec2 Min, Vec2 Max) Bounds()
    {
        var pts = Regions.SelectMany(r => r.Loop).Concat(Lines.SelectMany(l => l.Points)).ToList();
        if (pts.Count == 0) return (new Vec2(0, 0), new Vec2(1, 1));
        return Poly2.Bounds(pts);
    }

    internal DRegion Add(IEnumerable<Vec2> loop, Hatch h, string label, Pen edge = Pen.Corte, double angle = 0)
    {
        var l = Poly2.Clean(loop.ToList(), 1e-6);
        if (l.Count < 3 || Poly2.Area(l) < 1e-8) return null;
        var r = new DRegion { Loop = Poly2.EnsureCcw(l), Hatch = h, Label = label, Edge = edge, Angle = angle };
        Regions.Add(r);
        return r;
    }

    internal void Line(Pen p, params Vec2[] pts) => Lines.Add(new DLine { Pen = p, Points = pts.ToList() });

    /// <summary>Espelha o desenho em torno de X = x0 (usado para a água esquerda da cumeeira).</summary>
    internal static List<Vec2> Mirror(IEnumerable<Vec2> l, double x0 = 0) => l.Select(p => new Vec2(2 * x0 - p.X, p.Y)).Reverse().ToList();
}

/// <summary>Dados do corte: o que vem do projeto (inclinação, beiral, telha, peças) e o que só o desenho precisa (parede, laje).</summary>
public sealed class DetailInput
{
    public DetailKind Kind { get; set; } = DetailKind.Beiral;
    public double SlopePct { get; set; } = 35;
    public double Overhang { get; set; } = 0.6;
    public double WallThickness { get; set; } = 0.15;
    /// <summary>Altura de parede mostrada abaixo da cinta (a partir daí, linha de interrupção).</summary>
    public double WallShown { get; set; } = 0.6;
    public double BeamHeight { get; set; } = 0.20;
    public bool Slab { get; set; }
    public double SlabThickness { get; set; } = 0.10;
    /// <summary>Tesouras (true) ou terças sobre pontaletes/paredes.</summary>
    public bool Trusses { get; set; } = true;
    public double ParapetHeight { get; set; } = 0.80;
    public bool Underlay { get; set; } = true;
    public bool Soffit { get; set; } = true;
    public bool Gutter { get; set; } = true;
    public bool Annotate { get; set; }
    public TileSpec Tile { get; set; }
    public GutterSpec GutterSpec { get; set; }
    public Profile Rafter { get; set; }
    public Profile Batten { get; set; }
    public Profile Purlin { get; set; }
    public Profile Plate { get; set; }
    public Profile Fascia { get; set; }
    public Profile Chord { get; set; }
    public Profile Post { get; set; }

    /// <summary>Preenche o que faltar com as peças padrão do catálogo.</summary>
    public DetailInput Complete(Catalog.Catalog cat)
    {
        Tile ??= cat.Tiles.FirstOrDefault(t => t.Family == TileFamily.Ceramica) ?? cat.Tiles.First();
        GutterSpec ??= cat.Gutters.FirstOrDefault(g => Kind == DetailKind.Platibanda ? g.Shape == GutterShape.Platibanda : g.Shape == GutterShape.Retangular) ?? cat.Gutters.First();
        if (Kind == DetailKind.Platibanda && GutterSpec.Shape != GutterShape.Platibanda)
            GutterSpec = cat.Gutters.FirstOrDefault(g => g.Shape == GutterShape.Platibanda) ?? GutterSpec;
        Rafter ??= cat.Profile("Caibro 5x6"); Batten ??= cat.Profile("Ripa 1,5x5"); Purlin ??= cat.Profile("Viga 6x16");
        Plate ??= cat.Profile("Viga 6x12"); Fascia ??= cat.Profile("Tábua 2,5x15"); Chord ??= cat.Profile("Viga 6x16"); Post ??= cat.Profile("Pontalete 7,5x7,5");
        return this;
    }
}

/// <summary>
/// Desenho 2D de detalhes construtivos do telhado (beiral, platibanda, cumeeira), montado peça a peça a partir das
/// mesmas especificações usadas na geração 3D: parede, cinta, laje, tesoura/terça, caibro, manta, contrarripa, ripas,
/// telhas com garra, testeira, forro, calha, rufo, contrarrufo, cumeeira e emboçamento.
/// </summary>
public static class DetailBuilder
{
    const double Gap = 0.9; // quanto do telhado aparece além do apoio (linha de interrupção)

    public static DetailDrawing Build(DetailInput p, Catalog.Catalog cat)
    {
        p.Complete(cat);
        var d = p.Kind switch
        {
            DetailKind.Platibanda => Parapet(p),
            DetailKind.Cumeeira => Ridge(p),
            _ => Eave(p)
        };
        if (p.Annotate) Annotate(d, p);
        return d;
    }

    // ------------------------------------------------------------------ água (caibro → manta → contrarripa → ripas → telhas)

    /// <summary>Uma água descendo para +X. A linha de referência é o topo do caibro, que passa por (xr, yr).</summary>
    sealed class Slope
    {
        public double S, Cos, Sin, Alpha;
        public double Xr, Yr;
        public double Hc, Under, Bt, Bw, Te;
        public Slope(double slopePct, DetailInput p)
        {
            S = slopePct / 100; Alpha = Math.Atan(S); Cos = Math.Cos(Alpha); Sin = Math.Sin(Alpha);
            Hc = p.Rafter.Depth; Bt = Math.Min(p.Batten.H, p.Batten.B); Bw = Math.Max(p.Batten.H, p.Batten.B);
            Under = p.Underlay ? 0.002 + 0.015 : 0; // manta + contrarripa 1,5 cm
            Te = Math.Clamp(p.Tile.ThicknessM, 0.008, 0.03);
        }
        public Vec2 U => new(Cos, -Sin);     // descendo
        public Vec2 N => new(Sin, Cos);      // normal para cima
        public double Top(double x) => Yr - S * (x - Xr);
        public double Bottom(double x) => Top(x) - Hc / Cos;
        /// <summary>Ponto da linha de topo do caibro, mais o afastamento perpendicular o.</summary>
        public Vec2 On(double x, double o = 0) => new Vec2(x, Top(x)) + N * o;
        /// <summary>Topo das ripas.</summary>
        public double BattenTopOffset => Under + Bt;
    }

    /// <summary>
    /// Desenha caibro (de xa a xb, cortes a prumo), manta, contrarripa, ripas e telhas. Ripas a partir da ponta baixa (xb), na galga da telha;
    /// a primeira telha avança <paramref name="proj"/> além da ponta. Retorna a posição (x) da face de cada ripa.
    /// </summary>
    static void Stack(DetailDrawing d, Slope s, DetailInput p, double xa, double xb, double proj, bool fromTop, double topGap = 0.04)
    {
        var ang = -s.Alpha * 180 / Math.PI;
        // caibro (corte longitudinal: veio inclinado)
        d.Add(new[] { s.On(xa), s.On(xb), new Vec2(xb, s.Bottom(xb)), new Vec2(xa, s.Bottom(xa)) }, Hatch.MadeiraVeio, $"Caibro {Dim(p.Rafter)}", Pen.Corte, ang);
        double L = (xb - xa) / s.Cos; // comprimento inclinado
        Vec2 Along(double dist, double o) => s.On(xb, o) - s.U * dist; // dist medido da ponta baixa, subindo
        if (p.Underlay)
        {
            d.Add(new[] { Along(0, 0), Along(L, 0), Along(L, 0.002), Along(0, 0.002) }, Hatch.Manta, "Manta de subcobertura", Pen.Fina);
            d.Add(new[] { Along(0.01, 0.002), Along(L, 0.002), Along(L, s.Under), Along(0.01, s.Under) }, Hatch.MadeiraVeio, "Contrarripa", Pen.Corte, ang);
        }
        var G = p.Tile.GaugeM > 0 ? p.Tile.GaugeM : p.Tile.UsefulLengthM;
        var Lt = Math.Max(p.Tile.LengthM, G + 0.04);
        // faces superiores das ripas (distância da ponta baixa)
        var faces = new List<double>();
        if (fromTop)
        {
            for (double e = topGap; e < L - 0.02; e += G) faces.Add(L - e); // da cumeeira para baixo
            faces.Reverse();
        }
        else
            for (double f = Lt - proj; f < L - 0.02; f += G) faces.Add(f);
        foreach (var f in faces)
            d.Add(new[] { Along(f - s.Bw, s.Under), Along(f, s.Under), Along(f, s.BattenTopOffset), Along(f - s.Bw, s.BattenTopOffset) }, Hatch.MadeiraCorte, $"Ripa {Dim(p.Batten)}");
        // telhas: cada uma presa pela garra na face da ripa, apoiada na de baixo (ergue a ponta baixa uma espessura)
        double nib = Math.Min(0.012, s.Bt * 0.8);
        for (int k = 0; k < faces.Count; k++)
        {
            var f = faces[k];
            if (fromTop && f - Lt < 0) continue; // não passa da linha de interrupção
            var A = Along(f, s.BattenTopOffset);
            bool restsOnTile = k > 0 || fromTop;
            var low = f - Lt;
            var B = Along(low, s.BattenTopOffset + (restsOnTile ? s.Te : 0));
            var dir = (B - A).Normalize();
            var n = new Vec2(-dir.Y, dir.X); if (n.Y < 0) n = -n;
            var up = new Vec2(-s.U.X, -s.U.Y);
            var loop = new List<Vec2>
            {
                A, B, B + n * s.Te, A + n * s.Te + up * 0.012, A + up * 0.012 - s.N * nib, A - s.N * nib
            };
            d.Add(loop, Hatch.Telha, $"Telha {p.Tile.Name}");
        }
    }

    // ------------------------------------------------------------------ beiral

    static DetailDrawing Eave(DetailInput p)
    {
        var d = new DetailDrawing { Title = "Detalhe do beiral" };
        var s = new Slope(p.SlopePct, p);
        double t = p.WallThickness, xl = -t - Gap, xb = Math.Max(p.Overhang, 0.15);
        double yTop = 0; // topo do apoio (laje ou cinta)
        Wall(d, p, -t, 0, yTop, xl);
        // apoio do caibro
        double xs = -t / 2;
        if (p.Trusses)
        {
            // tesoura além do corte: linha sobre a parede, perna, terça de beiral sobre a perna
            var hl = p.Chord.Depth; var hp = p.Chord.Depth;
            var xh = -0.02;
            double PernaTop(double x) => hl + hp / s.Cos - s.S * (x - xh);
            d.Add(new[] { new Vec2(xl, 0), new Vec2(0, 0), new Vec2(0, hl), new Vec2(xl, hl) }, Hatch.Nenhuma, "Linha da tesoura", Pen.Vista);
            d.Add(new[] { new Vec2(xl, PernaTop(xl) - hp / s.Cos), new Vec2(xh, hl), new Vec2(0, hl), new Vec2(0, PernaTop(0)), new Vec2(xl, PernaTop(xl)) }, Hatch.Nenhuma, "Perna da tesoura", Pen.Vista);
            var bT = p.Purlin.Width; var hT = p.Purlin.Depth;
            var yb = PernaTop(xs + bT / 2);
            d.Add(Rect(xs - bT / 2, yb, xs + bT / 2, yb + hT), Hatch.MadeiraCorte, $"Terça {Dim(p.Purlin)}");
            // caibro apoiado no canto externo do topo da terça
            s.Xr = xs + bT / 2; s.Yr = yb + hT + s.Hc / s.Cos;
        }
        else
        {
            var bF = p.Plate.Width; var hF = p.Plate.Depth;
            d.Add(Rect(xs - bF / 2, yTop, xs + bF / 2, yTop + hF), Hatch.MadeiraCorte, $"Frechal {Dim(p.Plate)}");
            s.Xr = xs + bF / 2; s.Yr = yTop + hF + s.Hc / s.Cos;
        }
        var proj = Math.Max(p.Tile.EaveProjectionM, 0.03) + p.Fascia.Width / s.Cos;
        Stack(d, s, p, xl, xb, proj, false);
        // testeira na ponta dos caibros, com o topo no nível do topo das ripas (apoia a primeira fiada)
        var ft = p.Fascia.Width; var fh = p.Fascia.Depth;
        var yR = s.Top(xb) + s.BattenTopOffset / s.Cos;
        d.Add(Rect(xb, yR - fh, xb + ft, yR), Hatch.MadeiraCorte, $"Testeira {Dim(p.Fascia)}");
        // forro do beiral (lambri) da parede à testeira
        if (p.Soffit)
        {
            var yf = Math.Min(yR - fh, s.Bottom(xb)) ;
            d.Add(Rect(0, yf - 0.01, xb, yf), Hatch.Forro, "Forro do beiral (lambri)", Pen.Corte, 0);
            d.Add(Rect(0, yf, 0.025, yf + 0.05), Hatch.MadeiraCorte, "Sarrafo de fixação do forro");
        }
        // calha suspensa presa na testeira, aba traseira sob a telha
        if (p.Gutter && p.GutterSpec != null)
        {
            var g = p.GutterSpec;
            var ox = xb + ft; var oy = yR - 0.02;
            // aba traseira: sobe pela testeira e dobra sob a primeira telha, no caimento
            var body = Sections.GutterLine(g, DetailLevel.Normal).SkipWhile(v => v.Y > 0.0001).Select(v => new Vec2(ox + v.X, oy + v.Y)).ToList();
            var top = new Vec2(ox, yR + 0.001);
            var line = new List<Vec2> { top - s.U * Math.Max(g.BackFlangeM, 0.05), top };
            line.AddRange(body);
            d.Add(Sections.Thicken(line, Math.Max(g.ThicknessM, 0.0012), +1), Hatch.Metal, $"Calha {g.Name}");
            // suporte (além do corte)
            var bracket = body.Select(v => v - new Vec2(0, 0.004)).ToList();
            if (bracket.Count > 1) d.Lines.Add(new DLine { Pen = Pen.Vista, Points = bracket });
        }
        // linha de interrupção do telhado (à esquerda)
        BreakV(d, xl, s.Bottom(xl) - 0.02, s.On(xl, s.BattenTopOffset + 0.06).Y);
        SlopeMark(d, s, xl + 0.25);
        if (p.Annotate) d.Dims.Add(new DDim { A = new Vec2(0, 0), B = new Vec2(xb + ft, 0), Dir = new Vec2(1, 0), Offset = -(p.Slab ? p.SlabThickness : 0) - p.BeamHeight - 0.25, Text = $"Beiral {xb * 100:0} cm" });
        return d;
    }

    // ------------------------------------------------------------------ platibanda

    static DetailDrawing Parapet(DetailInput p)
    {
        var d = new DetailDrawing { Title = "Detalhe da platibanda com calha" };
        var s = new Slope(p.SlopePct, p);
        double t = p.WallThickness;
        var g = p.GutterSpec;
        double w = g.WidthM, dp = g.DepthM, bed = 0.02;
        double xl = -w - Gap - 0.4;
        // parede, cinta e laje (a laje entra para a esquerda)
        p.Slab = true;
        Wall(d, p, 0, t, 0, xl);
        // berço de argamassa sob a calha, com caimento
        d.Add(new[] { new Vec2(-w - 0.03, 0), new Vec2(0, 0), new Vec2(0, bed), new Vec2(-w - 0.03, bed) }, Hatch.Argamassa, "Berço de argamassa");
        // calha de platibanda: caixa junto à parede, aba sob as telhas, aba de encosto na platibanda
        var oy = bed + dp; // topo da calha
        var hf = Math.Max(g.WallFlangeM, 0.05);
        // telhado: a primeira telha avança dentro da calha
        var xTile = -w + 0.06; var yTile = oy + 0.02;
        var proj = 0.07;
        var xb = xTile - proj * s.Cos;
        s.Xr = xTile; s.Yr = yTile - s.BattenTopOffset / s.Cos;
        // terça sobre pontalete apoiado na laje
        var bT = p.Purlin.Width; var hT = p.Purlin.Depth;
        var xs = xb - 0.30;
        var yTb = s.Bottom(xs + bT / 2) - hT;
        if (yTb > 0.06)
        {
            var bp = p.Post.Width;
            d.Add(Rect(xs - bp / 2, 0, xs + bp / 2, yTb), Hatch.Nenhuma, $"Pontalete {Dim(p.Post)}", Pen.Vista);
            d.Add(Rect(xs - bT / 2, yTb, xs + bT / 2, yTb + hT), Hatch.MadeiraCorte, $"Terça {Dim(p.Purlin)}");
        }
        else
        {
            // pouca altura: terça deitada sobre calço na laje
            var y0 = Math.Max(s.Bottom(xs + bT / 2) - hT, 0.0);
            d.Add(Rect(xs - bT / 2, y0, xs + bT / 2, s.Bottom(xs + bT / 2)), Hatch.MadeiraCorte, $"Terça {Dim(p.Purlin)}");
        }
        Stack(d, s, p, xl, xb, proj, false);
        // calha de platibanda: aba sob as telhas (no caimento), caixa, aba de encosto subindo na platibanda
        {
            var yUnder = s.Top(-w) + s.BattenTopOffset / s.Cos - 0.004;
            var bk = new Vec2(-w, yUnder);
            var gl = new List<Vec2> { bk - s.U * Math.Max(g.BackFlangeM, 0.08), bk, new(-w, bed), new(0, bed), new(0, oy + hf) };
            d.Add(Sections.Thicken(gl, Math.Max(g.ThicknessM, 0.0012), +1), Hatch.Metal, $"Calha {g.Name}");
        }
        // ripa dupla na ponta (apoia a primeira fiada)
        var a0 = s.On(xb, s.Under) - s.U * 0.01; var a1 = a0 - s.U * s.Bw;
        d.Add(new[] { a1, a0, a0 + s.N * s.Bt, a1 + s.N * s.Bt }, Hatch.MadeiraCorte, "Ripa dupla de beiral");
        // platibanda acima da laje, com rufo de topo e contrarrufo
        var roofAtWall = s.On(0, s.BattenTopOffset + 0.05).Y;
        var yp = Math.Max(p.ParapetHeight, Math.Max(roofAtWall + 0.25, oy + hf + 0.25));
        d.Add(Rect(0.015, 0, t - 0.015, yp), Hatch.Alvenaria, "Platibanda (alvenaria)");
        d.Add(Rect(0, 0, 0.015, yp), Hatch.Reboco, "Reboco", Pen.Corte);
        d.Add(Rect(t - 0.015, 0, t, yp), Hatch.Reboco, "Reboco", Pen.Corte);
        d.Add(new[] { new Vec2(0, yp), new Vec2(t, yp), new Vec2(t, yp + 0.006), new Vec2(t / 2, yp + 0.02), new Vec2(0, yp + 0.006) }, Hatch.Argamassa, "Argamassa de caimento");
        var cap = new List<Vec2> { new(-0.03, yp - 0.05), new(-0.03, yp + 0.008), new(t / 2, yp + 0.024), new(t + 0.03, yp + 0.008), new(t + 0.03, yp - 0.05) };
        d.Add(Sections.Thicken(cap, 0.0015, -1), Hatch.Metal, "Rufo de topo (chapéu)");
        var cf = new List<Vec2> { new(0.025, oy + hf + 0.06), new(0.002, oy + hf + 0.06), new(0.002, oy + hf - 0.05), new(-0.012, oy + hf - 0.065) };
        d.Add(Sections.Thicken(cf, 0.0015, +1), Hatch.Metal, "Contrarrufo");
        BreakV(d, xl, s.Bottom(xl) - 0.02, s.On(xl, s.BattenTopOffset + 0.06).Y);
        SlopeMark(d, s, xl + 0.25);
        if (p.Annotate) d.Dims.Add(new DDim { A = new Vec2(-w, bed), B = new Vec2(0, bed), Dir = new Vec2(1, 0), Offset = -p.SlabThickness - p.BeamHeight - 0.2, Text = $"Calha {w * 100:0} cm" });
        return d;
    }

    // ------------------------------------------------------------------ cumeeira

    static DetailDrawing Ridge(DetailInput p)
    {
        var d = new DetailDrawing { Title = "Detalhe da cumeeira" };
        var s = new Slope(p.SlopePct, p);
        double xr = Gap;
        var bT = p.Purlin.Width; var hT = p.Purlin.Depth;
        double yb = 0; // base da terça de cumeeira
        // terça de cumeeira (cortada)
        d.Add(Rect(-bT / 2, yb, bT / 2, yb + hT), Hatch.MadeiraCorte, $"Terça de cumeeira {Dim(p.Purlin)}");
        // caibros apoiados no canto externo do topo da terça; encontro a prumo no eixo
        s.Xr = bT / 2; s.Yr = yb + hT + s.Hc / s.Cos;
        var right = new DetailDrawing();
        Stack(right, s, p, 0, xr, 0.05, true);
        foreach (var r in right.Regions)
        {
            d.Regions.Add(r);
            d.Regions.Add(new DRegion { Loop = Poly2.EnsureCcw(DetailDrawing.Mirror(r.Loop)), Hatch = r.Hatch, Label = r.Label, Edge = r.Edge, Angle = -r.Angle });
        }
        // apoio da terça: pendural e pernas da tesoura (além do corte) ou pontalete
        if (p.Trusses)
        {
            var hp = p.Chord.Depth;
            double PTop(double x) => yb - s.S * Math.Abs(x);
            foreach (var sg in new[] { 1, -1 })
            {
                var loop = new List<Vec2> { new(0, PTop(0)), new(sg * xr, PTop(xr)), new(sg * xr, PTop(xr) - hp / s.Cos), new(0, PTop(0) - hp / s.Cos) };
                d.Add(loop, Hatch.Nenhuma, "Perna da tesoura", Pen.Vista);
            }
            var bp = p.Chord.Width;
            d.Add(Rect(-bp / 2, PTop(0) - hp / s.Cos - 0.55, bp / 2, PTop(0) - hp / s.Cos), Hatch.Nenhuma, "Pendural da tesoura", Pen.Vista);
            BreakH(d, -bp, bp, PTop(0) - hp / s.Cos - 0.55);
        }
        else
        {
            var bp = p.Post.Width;
            d.Add(Rect(-bp / 2, yb - 0.7, bp / 2, yb), Hatch.Nenhuma, $"Pontalete {Dim(p.Post)}", Pen.Vista);
            BreakH(d, -bp, bp, yb - 0.7);
        }
        // peça de cumeeira com emboçamento de argamassa
        var W = Math.Max(p.Tile.RidgeWidthM, 0.12); var Hr = Math.Max(p.Tile.RidgeHeightM, 0.05);
        double tileTop(double x) => s.Top(Math.Abs(x)) + (s.BattenTopOffset + s.Te) / s.Cos; // topo da última fiada
        var ye = tileTop(W / 2) + 0.005;
        var yApex = Math.Max(tileTop(0) + 0.03, ye + Hr * 0.55);
        var outer = new List<Vec2>(); var inner = new List<Vec2>();
        int n = 16; var tc = 0.012;
        for (int i = 0; i <= n; i++)
        {
            var a = Math.PI * i / n;
            var x = -W / 2 * Math.Cos(a); var y = ye + (yApex - ye) * Math.Sin(a);
            if (p.Tile.Ridge == RidgeProfile.Angular) y = ye + (yApex - ye) * (1 - Math.Abs(x) / (W / 2));
            inner.Add(new Vec2(x, y));
            outer.Add(new Vec2(x * (1 + tc / (W / 2)), y + tc));
        }
        var piece = new List<Vec2>(inner); piece.AddRange(Enumerable.Reverse(outer));
        var mortar = inner.Where(q => Math.Abs(q.X) < W / 2 - 0.01).ToList();
        mortar.Add(new Vec2(W / 2 - 0.01, tileTop(W / 2 - 0.01)));
        mortar.Add(new Vec2(0, tileTop(0)));
        mortar.Add(new Vec2(-W / 2 + 0.01, tileTop(W / 2 - 0.01)));
        // argamassa só acima das telhas
        d.Add(mortar.Select(q => new Vec2(q.X, Math.Max(q.Y, tileTop(q.X)))).ToList(), Hatch.Argamassa, "Emboçamento (argamassa)");
        d.Add(piece, Hatch.Telha, "Cumeeira (peça)");
        BreakV(d, xr, s.Bottom(xr) - 0.02, s.On(xr, s.BattenTopOffset + 0.06).Y);
        BreakV(d, -xr, s.Bottom(xr) - 0.02, s.On(xr, s.BattenTopOffset + 0.06).Y);
        SlopeMark(d, s, 0.45);
        return d;
    }

    // ------------------------------------------------------------------ partes comuns

    /// <summary>Parede (alvenaria + reboco) entre x0 e x1, cinta de concreto e laje opcional; topo do apoio em yTop.</summary>
    static void Wall(DetailDrawing d, DetailInput p, double x0, double x1, double yTop, double xl)
    {
        double r = 0.015, hc = p.BeamHeight;
        double ySlabBot = p.Slab ? yTop - p.SlabThickness : yTop;
        if (p.Slab)
        {
            d.Add(Rect(Math.Min(xl, x0), ySlabBot, x1, yTop), Hatch.Concreto, $"Laje {p.SlabThickness * 100:0} cm");
            d.Add(Rect(Math.Min(xl, x0), ySlabBot - r, x0, ySlabBot), Hatch.Reboco, "Reboco", Pen.Corte);
            BreakV(d, Math.Min(xl, x0), ySlabBot - 0.03, yTop + 0.03);
        }
        d.Add(Rect(x0, ySlabBot - hc, x1, ySlabBot), Hatch.Concreto, "Cinta de amarração (concreto)");
        var yw = ySlabBot - hc - p.WallShown;
        d.Add(Rect(x0 + r, yw, x1 - r, ySlabBot - hc), Hatch.Alvenaria, "Alvenaria");
        d.Add(Rect(x0, yw, x0 + r, ySlabBot - hc), Hatch.Reboco, "Reboco");
        d.Add(Rect(x1 - r, yw, x1, ySlabBot - hc), Hatch.Reboco, "Reboco");
        BreakH(d, x0 - 0.05, x1 + 0.05, yw);
    }

    static void SlopeMark(DetailDrawing d, Slope s, double x)
    {
        // triângulo de inclinação e texto (i = %)
        var y = s.Top(x) + (s.BattenTopOffset + 0.12) / s.Cos;
        var a = new Vec2(x, y); var b = new Vec2(x + 0.2, y); var c = new Vec2(x + 0.2, y - 0.2 * s.S);
        d.Line(Pen.Fina, a, b, c, a);
        d.Labels.Add((new Vec2(x + 0.02, y + 0.03), $"i = {s.S * 100:0}%"));
    }

    /// <summary>Linha de interrupção vertical (com o "zigue-zague").</summary>
    static void BreakV(DetailDrawing d, double x, double y0, double y1)
    {
        var m = (y0 + y1) / 2; var h = 0.03;
        d.Line(Pen.Fina, new Vec2(x, y0 - 0.04), new Vec2(x, m - h), new Vec2(x - 0.02, m - h / 3), new Vec2(x + 0.02, m + h / 3), new Vec2(x, m + h), new Vec2(x, y1 + 0.04));
    }

    static void BreakH(DetailDrawing d, double x0, double x1, double y)
    {
        var m = (x0 + x1) / 2; var h = 0.03;
        d.Line(Pen.Fina, new Vec2(x0 - 0.04, y), new Vec2(m - h, y), new Vec2(m - h / 3, y + 0.02), new Vec2(m + h / 3, y - 0.02), new Vec2(m + h, y), new Vec2(x1 + 0.04, y));
    }

    static List<Vec2> Rect(double x0, double y0, double x1, double y1) => new() { new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1) };

    static string Dim(Profile pr) => pr == null ? "" : $"{Math.Min(pr.Width, pr.Depth) * 100:0.#}×{Math.Max(pr.Width, pr.Depth) * 100:0.#} cm".Replace('.', ',');

    // ------------------------------------------------------------------ notas

    /// <summary>Notas com chamada para cada tipo de peça (uma por nome), em coluna ao lado do desenho, sem cruzar.</summary>
    static void Annotate(DetailDrawing d, DetailInput p)
    {
        var (min, max) = d.Bounds();
        var seen = new HashSet<string>();
        var items = new List<(Vec2 Anchor, string Text)>();
        foreach (var r in d.Regions)
        {
            if (string.IsNullOrEmpty(r.Label) || r.Label == "Reboco" || !seen.Add(r.Label)) continue;
            items.Add((Inner(r.Loop), r.Label));
        }
        bool right = p.Kind != DetailKind.Platibanda;
        var xText = right ? max.X + 0.25 : min.X - 0.25;
        // texto na altura da peça; empurra para baixo/cima só o necessário para não sobrepor (chamadas quase horizontais, sem cruzar)
        var ordered = items.OrderByDescending(i => i.Anchor.Y).ToList();
        const double step = 0.05;
        var ys = ordered.Select(i => i.Anchor.Y).ToArray();
        for (int i = 1; i < ys.Length; i++) ys[i] = Math.Min(ys[i], ys[i - 1] - step);
        var floor = min.Y;
        if (ys.Length > 0 && ys[^1] < floor)
        {
            ys[^1] = floor;
            for (int i = ys.Length - 2; i >= 0; i--) ys[i] = Math.Max(ys[i], ys[i + 1] + step);
        }
        for (int i = 0; i < ordered.Count; i++)
            d.Notes.Add(new DNote { Anchor = ordered[i].Anchor, Text = new Vec2(xText, ys[i]), Content = ordered[i].Text });
    }

    /// <summary>Ponto bem dentro da região (para a ponta da chamada).</summary>
    static Vec2 Inner(List<Vec2> loop)
    {
        var c = Poly2.Centroid(loop);
        if (Poly2.Contains(loop, c)) return c;
        // peças finas (chapas engrossadas): meio entre um ponto da linha e o seu correspondente do outro lado
        int n = loop.Count;
        for (int k = n / 4; k < n / 2; k++)
        {
            var m = (loop[k] + loop[n - 1 - k]) * 0.5;
            if (Poly2.Contains(loop, m)) return m;
        }
        return loop[0];
    }
}
