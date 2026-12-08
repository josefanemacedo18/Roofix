using Roofix.Core.Geometry;

namespace Roofix.Core.Catalog;

public enum MaterialKind { Madeira, AcoLaminado, AcoLeve, Aluminio, PVC, Concreto, Outro }

public enum ProfileShape { Retangular, I, U, Ue, Z, L, Cartola, TuboRetangular, Barra, TuboRedondo }

/// <summary>Perfil de barra (madeira, aço laminado ou aço dobrado a frio). Dimensões em metros.</summary>
public sealed class Profile
{
    public string Name { get; set; }
    public MaterialKind Material { get; set; }
    public ProfileShape Shape { get; set; }
    /// <summary>Altura (direção "para cima" da peça).</summary>
    public double H { get; set; }
    /// <summary>Largura (mesa/base).</summary>
    public double B { get; set; }
    /// <summary>Espessura da alma / chapa / parede.</summary>
    public double T { get; set; }
    /// <summary>Espessura da mesa (perfil I/U laminado). 0 = igual a T.</summary>
    public double Tf { get; set; }
    /// <summary>Enrijecedor (Ue, Z, cartola).</summary>
    public double Lip { get; set; }
    /// <summary>Diâmetro (barra/tubo redondo).</summary>
    public double D { get; set; }

    Section _section;
    public Section Section => _section ??= Section.Compute(this);

    public override string ToString() => Name;

    public bool IsSteel => Material is MaterialKind.AcoLaminado or MaterialKind.AcoLeve;
    public bool IsWood => Material == MaterialKind.Madeira;

    /// <summary>Altura total da seção (para empilhamento de camadas).</summary>
    public double Depth => Shape is ProfileShape.Barra or ProfileShape.TuboRedondo ? D : H;
    public double Width => Shape is ProfileShape.Barra or ProfileShape.TuboRedondo ? D : B;

    public double DensityKgM3(double woodDensity = 650) => Material switch
    {
        MaterialKind.Madeira => woodDensity,
        MaterialKind.AcoLaminado or MaterialKind.AcoLeve => 7850,
        MaterialKind.Aluminio => 2700,
        MaterialKind.PVC => 1400,
        MaterialKind.Concreto => 2500,
        _ => 1000
    };

    public double MassPerMeter(double woodDensity = 650) => Section.Area * DensityKgM3(woodDensity);

    /// <summary>
    /// Contorno(s) da seção centrados no centro do retângulo envolvente:
    /// X = largura (lateral), Y = altura. Primeiro laço é externo; demais são furos.
    /// </summary>
    /// <param name="modeling">Se true, espessuras mínimas são aumentadas para 1 mm (limite geométrico do Revit).</param>
    public List<List<Vec2>> Outline(bool modeling = true)
    {
        double minT = modeling ? 0.0012 : 0.0;
        double t = Math.Max(T, minT);
        double tf = Math.Max(Tf > 0 ? Tf : T, minT);
        double h = H, b = B, lip = Lip;
        double hx = b / 2, hy = h / 2;
        List<Vec2> P(params double[] xy)
        {
            var l = new List<Vec2>();
            for (int i = 0; i < xy.Length; i += 2) l.Add(new Vec2(xy[i], xy[i + 1]));
            return l;
        }
        switch (Shape)
        {
            case ProfileShape.Retangular:
                return new() { P(-hx, -hy, hx, -hy, hx, hy, -hx, hy) };
            case ProfileShape.I:
                return new() { P(-hx, -hy, hx, -hy, hx, -hy + tf, t / 2, -hy + tf, t / 2, hy - tf, hx, hy - tf, hx, hy, -hx, hy, -hx, hy - tf, -t / 2, hy - tf, -t / 2, -hy + tf, -hx, -hy + tf) };
            case ProfileShape.U:
                return new() { P(-hx, -hy, hx, -hy, hx, -hy + tf, -hx + t, -hy + tf, -hx + t, hy - tf, hx, hy - tf, hx, hy, -hx, hy) };
            case ProfileShape.Ue:
                {
                    var l = Math.Max(lip, t * 2);
                    return new() { P(-hx, -hy, hx, -hy, hx, -hy + l, hx - t, -hy + l, hx - t, -hy + t, -hx + t, -hy + t,
                                     -hx + t, hy - t, hx - t, hy - t, hx - t, hy - l, hx, hy - l, hx, hy, -hx, hy) };
                }
            case ProfileShape.Z:
                {
                    // mesa superior para +X, inferior para -X; alma no centro
                    var l = Math.Max(lip, t * 2);
                    double w = b / 2; // cada mesa
                    return new() { P(-t / 2, -hy + t, -w, -hy + t, -w, -hy + l, -w - t, -hy + l, -w - t, -hy, t / 2, -hy,
                                     t / 2, hy - t, w, hy - t, w, hy - l, w + t, hy - l, w + t, hy, -t / 2, hy) };
                }
            case ProfileShape.L:
                return new() { P(-hx, -hy, hx, -hy, hx, -hy + t, -hx + t, -hy + t, -hx + t, hy, -hx, hy) };
            case ProfileShape.Cartola:
                {
                    // abas inferiores de largura "lip", topo de largura b - 2·lip
                    var l = Math.Max(lip, t * 2);
                    double top = hx - l;
                    return new() { P(-hx, -hy, -top, -hy, -top, hy - t, top, hy - t, top, -hy, hx, -hy, hx, -hy + t, top + t, -hy + t,
                                     top + t, hy, -top - t, hy, -top - t, -hy + t, -hx, -hy + t) };
                }
            case ProfileShape.TuboRetangular:
                return new() { P(-hx, -hy, hx, -hy, hx, hy, -hx, hy), P(-hx + t, -hy + t, -hx + t, hy - t, hx - t, hy - t, hx - t, -hy + t) };
            case ProfileShape.Barra:
                return new() { Circle(D / 2) };
            case ProfileShape.TuboRedondo:
                {
                    var inner = Circle(D / 2 - t); inner.Reverse();
                    return new() { Circle(D / 2), inner };
                }
            default:
                return new() { P(-hx, -hy, hx, -hy, hx, hy, -hx, hy) };
        }
    }

    static List<Vec2> Circle(double r)
    {
        // aresta mínima ~2 mm
        int n = (int)Math.Clamp(Math.Floor(2 * Math.PI * r / 0.002), 8, 24);
        var l = new List<Vec2>();
        for (int i = 0; i < n; i++) { var a = 2 * Math.PI * i / n; l.Add(new Vec2(r * Math.Cos(a), r * Math.Sin(a))); }
        return l;
    }
}

/// <summary>Propriedades geométricas calculadas a partir do contorno real.</summary>
public sealed class Section
{
    public double Area { get; init; }      // m²
    public double Ix { get; init; }        // m⁴ (flexão com carga na direção da altura)
    public double Iy { get; init; }        // m⁴
    public double Wx { get; init; }        // m³
    public double Wy { get; init; }        // m³
    public double RMin { get; init; }      // m
    public double Perimeter { get; init; } // m (área de pintura por metro)

    public static Section Compute(Profile p)
    {
        var loops = p.Outline(modeling: false);
        double A = 0, Sx = 0, Sy = 0, Ixx = 0, Iyy = 0, per = 0;
        for (int k = 0; k < loops.Count; k++)
        {
            var l = Poly2.EnsureCcw(loops[k]);
            double sign = k == 0 ? 1 : -1;
            for (int i = 0; i < l.Count; i++)
            {
                var a = l[i]; var b = l[(i + 1) % l.Count];
                var cr = a.X * b.Y - b.X * a.Y;
                A += sign * cr / 2;
                Sx += sign * (a.X + b.X) * cr / 6;
                Sy += sign * (a.Y + b.Y) * cr / 6;
                Ixx += sign * (a.Y * a.Y + a.Y * b.Y + b.Y * b.Y) * cr / 12;
                Iyy += sign * (a.X * a.X + a.X * b.X + b.X * b.X) * cr / 12;
                per += a.DistanceTo(b);
            }
        }
        if (A <= 0) return new Section();
        var cx = Sx / A; var cy = Sy / A;
        var ix = Ixx - A * cy * cy;
        var iy = Iyy - A * cx * cx;
        var all = loops.SelectMany(x => x).ToList();
        var ymax = all.Max(v => Math.Abs(v.Y - cy));
        var xmax = all.Max(v => Math.Abs(v.X - cx));
        return new Section
        {
            Area = A,
            Ix = ix,
            Iy = iy,
            Wx = ymax > 0 ? ix / ymax : 0,
            Wy = xmax > 0 ? iy / xmax : 0,
            RMin = Math.Sqrt(Math.Max(Math.Min(ix, iy), 0) / A),
            Perimeter = per
        };
    }
}
