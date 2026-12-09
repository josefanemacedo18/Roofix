using System.Globalization;
using System.Text;
using Roofix.Core.Geometry;

namespace Roofix.Core.Detail;

/// <summary>Exporta o detalhe em SVG (papel em mm na escala indicada), com hachuras e penas da NBR 6492. Serve de prévia e de arquivo para CAD.</summary>
public static class DetailSvg
{
    public static double PenMm(Pen p) => p switch { Pen.Corte => 0.50, Pen.Vista => 0.25, Pen.Oculta => 0.18, _ => 0.13 };

    public static string Render(DetailDrawing d, int scale = 10)
    {
        var ci = CultureInfo.InvariantCulture;
        var (min, max) = d.Bounds();
        foreach (var n in d.Notes) { min = new Vec2(Math.Min(min.X, n.Text.X - 0.9), Math.Min(min.Y, n.Text.Y)); max = new Vec2(Math.Max(max.X, n.Text.X + 0.9), Math.Max(max.Y, n.Text.Y)); }
        double k = 1000.0 / scale, m = 10; // mm de papel por metro
        double W = (max.X - min.X) * k + 2 * m, H = (max.Y - min.Y) * k + 2 * m;
        string X(double x) => ((x - min.X) * k + m).ToString("0.###", ci);
        string Y(double y) => ((max.Y - y) * k + m).ToString("0.###", ci);
        string P(IEnumerable<Vec2> l) => string.Join(" ", l.Select(v => X(v.X) + "," + Y(v.Y)));
        var sb = new StringBuilder();
        sb.Append($"<svg xmlns='http://www.w3.org/2000/svg' width='{W.ToString("0.#", ci)}mm' height='{H.ToString("0.#", ci)}mm' viewBox='0 0 {W.ToString("0.#", ci)} {H.ToString("0.#", ci)}'>");
        sb.Append("<defs>");
        sb.Append("<pattern id='alv' width='1.5' height='1.5' patternUnits='userSpaceOnUse' patternTransform='rotate(45)'><line x1='0' y1='0' x2='0' y2='1.5' stroke='#000' stroke-width='0.1'/></pattern>");
        sb.Append("<pattern id='conc' width='4' height='4' patternUnits='userSpaceOnUse'><circle cx='0.6' cy='0.8' r='0.18'/><circle cx='2.6' cy='2.9' r='0.14'/><path d='M2.8 0.6 l0.6 0.2 l-0.4 0.5z' fill='none' stroke='#000' stroke-width='0.08'/><path d='M0.8 2.6 l0.5 0.5 l-0.6 0.1z' fill='none' stroke='#000' stroke-width='0.08'/></pattern>");
        sb.Append("<pattern id='madc' width='2' height='2' patternUnits='userSpaceOnUse'><path d='M0 0L2 2M2 0L0 2' stroke='#000' stroke-width='0.08'/></pattern>");
        sb.Append("<pattern id='arg' width='1.2' height='1.2' patternUnits='userSpaceOnUse'><circle cx='0.3' cy='0.3' r='0.1'/><circle cx='0.9' cy='0.85' r='0.08'/></pattern>");
        sb.Append("<pattern id='reb' width='0.8' height='0.8' patternUnits='userSpaceOnUse'><circle cx='0.4' cy='0.4' r='0.06'/></pattern>");
        sb.Append("</defs><rect width='100%' height='100%' fill='#fff'/>");
        int vid = 0;
        foreach (var r in d.Regions)
        {
            string fill = r.Hatch switch
            {
                Hatch.Alvenaria => "url(#alv)", Hatch.Concreto => "url(#conc)", Hatch.MadeiraCorte => "url(#madc)", Hatch.Argamassa => "url(#arg)", Hatch.Reboco => "url(#reb)",
                Hatch.Telha => "#7a2e17", Hatch.Metal => "#222", Hatch.Manta => "#666", Hatch.MadeiraVeio or Hatch.Forro => "url(#veio" + (++vid) + ")", _ => "none"
            };
            if (r.Hatch is Hatch.MadeiraVeio or Hatch.Forro)
                sb.Append($"<defs><pattern id='veio{vid}' width='3' height='1.6' patternUnits='userSpaceOnUse' patternTransform='rotate({(-r.Angle).ToString("0.##", ci)})'><path d='M0 0.8 h3' stroke='#000' stroke-width='0.07'/></pattern></defs>");
            sb.Append($"<polygon points='{P(r.Loop)}' fill='{fill}' stroke='#000' stroke-width='{PenMm(r.Edge).ToString(ci)}' stroke-linejoin='round'/>");
        }
        foreach (var l in d.Lines)
            sb.Append($"<polyline points='{P(l.Points)}' fill='none' stroke='#000' stroke-width='{PenMm(l.Pen).ToString(ci)}'{(l.Pen == Pen.Oculta ? " stroke-dasharray='1.5 1'" : "")}/>");
        foreach (var (at, text) in d.Labels)
            sb.Append($"<text x='{X(at.X)}' y='{Y(at.Y)}' font-family='Arial' font-size='2.5'>{Esc(text)}</text>");
        foreach (var n in d.Notes)
        {
            var left = n.Text.X < n.Anchor.X;
            sb.Append($"<polyline points='{X(n.Anchor.X)},{Y(n.Anchor.Y)} {X(n.Text.X + (left ? 0.06 : -0.06))},{Y(n.Text.Y)} {X(n.Text.X)},{Y(n.Text.Y)}' fill='none' stroke='#000' stroke-width='0.13'/>");
            sb.Append($"<circle cx='{X(n.Anchor.X)}' cy='{Y(n.Anchor.Y)}' r='0.35'/>");
            sb.Append($"<text x='{X(n.Text.X + (left ? -0.01 : 0.01))}' y='{Y(n.Text.Y - 0.008)}' font-family='Arial' font-size='2.5'{(left ? " text-anchor='end'" : "")}>{Esc(n.Content)}</text>");
        }
        foreach (var dm in d.Dims)
        {
            var nrm = new Vec2(-dm.Dir.Y, dm.Dir.X);
            var a = dm.A + nrm * dm.Offset; var b = dm.A + dm.Dir * (dm.B - dm.A).Dot(dm.Dir) + nrm * dm.Offset;
            sb.Append($"<line x1='{X(a.X)}' y1='{Y(a.Y)}' x2='{X(b.X)}' y2='{Y(b.Y)}' stroke='#000' stroke-width='0.13'/>");
            foreach (var (q, e) in new[] { (dm.A, a), (dm.B, b) })
                sb.Append($"<line x1='{X(q.X)}' y1='{Y(q.Y)}' x2='{X(e.X)}' y2='{Y(e.Y)}' stroke='#000' stroke-width='0.13'/><circle cx='{X(e.X)}' cy='{Y(e.Y)}' r='0.4'/>");
            var c = (a + b) * 0.5;
            sb.Append($"<text x='{X(c.X)}' y='{Y(c.Y + 0.015)}' font-family='Arial' font-size='2.5' text-anchor='middle'>{Esc(dm.Text)}</text>");
        }
        sb.Append("</svg>");
        return sb.ToString();
    }

    static string Esc(string s) => (s ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
}
