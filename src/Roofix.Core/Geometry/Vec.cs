using System.Globalization;

namespace Roofix.Core.Geometry;

/// <summary>Tolerâncias geométricas (metros).</summary>
public static class Tol
{
    public const double Length = 1e-4;     // 0,1 mm
    public const double Snap = 2e-3;       // 2 mm: junção de vértices
    public const double Angle = 1e-3;      // rad
    public const double Area = 1e-4;      // m²
    public const double MinMember = 0.10;  // comprimento mínimo de peça gerada
}

public readonly struct Vec2 : IEquatable<Vec2>
{
    public readonly double X, Y;
    [System.Text.Json.Serialization.JsonConstructor]
    public Vec2(double x, double y) { X = x; Y = y; }
    public static readonly Vec2 Zero = new(0, 0);
    public static Vec2 operator +(Vec2 a, Vec2 b) => new(a.X + b.X, a.Y + b.Y);
    public static Vec2 operator -(Vec2 a, Vec2 b) => new(a.X - b.X, a.Y - b.Y);
    public static Vec2 operator -(Vec2 a) => new(-a.X, -a.Y);
    public static Vec2 operator *(Vec2 a, double s) => new(a.X * s, a.Y * s);
    public static Vec2 operator *(double s, Vec2 a) => new(a.X * s, a.Y * s);
    public static Vec2 operator /(Vec2 a, double s) => new(a.X / s, a.Y / s);
    public double Dot(Vec2 o) => X * o.X + Y * o.Y;
    public double Cross(Vec2 o) => X * o.Y - Y * o.X;
    public double Length => Math.Sqrt(X * X + Y * Y);
    public Vec2 Normalize() { var l = Length; return l < 1e-12 ? Zero : this / l; }
    public Vec2 Perp => new(-Y, X);
    public double DistanceTo(Vec2 o) => (this - o).Length;
    public bool AlmostEquals(Vec2 o, double tol = Tol.Length) => DistanceTo(o) <= tol;
    public Vec3 ToVec3(double z = 0) => new(X, Y, z);
    public bool Equals(Vec2 o) => X == o.X && Y == o.Y;
    public override bool Equals(object obj) => obj is Vec2 v && Equals(v);
    public override int GetHashCode() => HashCode.Combine(X, Y);
    public override string ToString() => string.Format(CultureInfo.InvariantCulture, "({0:0.###}, {1:0.###})", X, Y);
}

public readonly struct Vec3 : IEquatable<Vec3>
{
    public readonly double X, Y, Z;
    [System.Text.Json.Serialization.JsonConstructor]
    public Vec3(double x, double y, double z) { X = x; Y = y; Z = z; }
    public static readonly Vec3 Zero = new(0, 0, 0);
    public static readonly Vec3 UnitX = new(1, 0, 0);
    public static readonly Vec3 UnitY = new(0, 1, 0);
    public static readonly Vec3 UnitZ = new(0, 0, 1);
    public static Vec3 operator +(Vec3 a, Vec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vec3 operator -(Vec3 a, Vec3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Vec3 operator -(Vec3 a) => new(-a.X, -a.Y, -a.Z);
    public static Vec3 operator *(Vec3 a, double s) => new(a.X * s, a.Y * s, a.Z * s);
    public static Vec3 operator *(double s, Vec3 a) => new(a.X * s, a.Y * s, a.Z * s);
    public static Vec3 operator /(Vec3 a, double s) => new(a.X / s, a.Y / s, a.Z / s);
    public double Dot(Vec3 o) => X * o.X + Y * o.Y + Z * o.Z;
    public Vec3 Cross(Vec3 o) => new(Y * o.Z - Z * o.Y, Z * o.X - X * o.Z, X * o.Y - Y * o.X);
    public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
    public double LengthSq => X * X + Y * Y + Z * Z;
    public Vec3 Normalize() { var l = Length; return l < 1e-12 ? Zero : this / l; }
    public Vec3 Horizontal => new(X, Y, 0);
    public Vec2 XY => new(X, Y);
    public double DistanceTo(Vec3 o) => (this - o).Length;
    public bool AlmostEquals(Vec3 o, double tol = Tol.Length) => DistanceTo(o) <= tol;
    public bool IsZero(double tol = 1e-9) => Length <= tol;
    public static Vec3 Lerp(Vec3 a, Vec3 b, double t) => a + (b - a) * t;
    public Vec3 WithZ(double z) => new(X, Y, z);

    /// <summary>Vetor qualquer perpendicular a este.</summary>
    public Vec3 AnyPerpendicular()
    {
        var a = Math.Abs(Z) < 0.9 ? UnitZ : UnitX;
        return Cross(a).Normalize();
    }

    public bool Equals(Vec3 o) => X == o.X && Y == o.Y && Z == o.Z;
    public override bool Equals(object obj) => obj is Vec3 v && Equals(v);
    public override int GetHashCode() => HashCode.Combine(X, Y, Z);
    public override string ToString() => string.Format(CultureInfo.InvariantCulture, "({0:0.###}, {1:0.###}, {2:0.###})", X, Y, Z);
}

/// <summary>Plano infinito n·X = d (n unitário).</summary>
public readonly struct Plane3
{
    public readonly Vec3 Normal;
    public readonly double D;
    public Plane3(Vec3 normal, double d) { Normal = normal; D = d; }
    public static Plane3 FromPointNormal(Vec3 p, Vec3 n) { var u = n.Normalize(); return new Plane3(u, u.Dot(p)); }
    public double SignedDistance(Vec3 p) => Normal.Dot(p) - D;
    public Plane3 Offset(double dist) => new(Normal, D + dist);
    public Vec3 Project(Vec3 p) => p - Normal * SignedDistance(p);

    /// <summary>Interseção com a reta P + t·dir. Retorna null se paralela.</summary>
    public double? IntersectLineParam(Vec3 p, Vec3 dir)
    {
        var den = Normal.Dot(dir);
        if (Math.Abs(den) < 1e-12) return null;
        return (D - Normal.Dot(p)) / den;
    }

    /// <summary>Ponto da interseção de dois planos mais próximo de "near" e a direção da reta.</summary>
    public static bool Intersect(Plane3 a, Plane3 b, Vec3 near, out Vec3 point, out Vec3 dir)
    {
        dir = a.Normal.Cross(b.Normal);
        point = Vec3.Zero;
        if (dir.Length < 1e-9) return false;
        dir = dir.Normalize();
        var c = Plane3.FromPointNormal(near, dir);
        return Solve3(a, b, c, out point);
    }

    /// <summary>Resolve a interseção de três planos (regra de Cramer).</summary>
    public static bool Solve3(Plane3 a, Plane3 b, Plane3 c, out Vec3 p)
    {
        var n1 = a.Normal; var n2 = b.Normal; var n3 = c.Normal;
        var det = n1.Dot(n2.Cross(n3));
        p = Vec3.Zero;
        if (Math.Abs(det) < 1e-12) return false;
        p = (n2.Cross(n3) * a.D + n3.Cross(n1) * b.D + n1.Cross(n2) * c.D) / det;
        return true;
    }
}

/// <summary>
/// Sistema local de um plano de telhado: U horizontal ao longo do beiral,
/// V subindo a inclinação dentro do plano, N normal para cima.
/// </summary>
public sealed class PlaneFrame
{
    public Vec3 Origin { get; }
    public Vec3 U { get; }
    public Vec3 V { get; }
    public Vec3 N { get; }

    public PlaneFrame(Vec3 origin, Vec3 u, Vec3 v, Vec3 n) { Origin = origin; U = u; V = v; N = n; }

    public static PlaneFrame FromNormal(Vec3 origin, Vec3 normal)
    {
        var n = normal.Normalize();
        if (n.Z < 0) n = -n;
        Vec3 u;
        var horiz = n.Horizontal;
        if (horiz.Length < 1e-6)
            u = Vec3.UnitX; // plano horizontal
        else
            u = Vec3.UnitZ.Cross(horiz).Normalize(); // horizontal, perpendicular ao caimento
        var v = n.Cross(u).Normalize();
        if (v.Z < 0) { u = -u; v = n.Cross(u).Normalize(); }
        return new PlaneFrame(origin, u, v, n);
    }

    public Vec2 ToLocal(Vec3 p) { var d = p - Origin; return new Vec2(d.Dot(U), d.Dot(V)); }
    public Vec3 ToWorld(Vec2 p, double offsetN = 0) => Origin + U * p.X + V * p.Y + N * offsetN;
    public Plane3 Plane => Plane3.FromPointNormal(Origin, N);
}

public readonly struct Segment3
{
    public readonly Vec3 A, B;
    [System.Text.Json.Serialization.JsonConstructor]
    public Segment3(Vec3 a, Vec3 b) { A = a; B = b; }
    public double Length => A.DistanceTo(B);
    public Vec3 Direction => (B - A).Normalize();
    public Vec3 Mid => (A + B) * 0.5;
    public Vec3 At(double t) => A + (B - A) * t;
    public Segment3 Reversed => new(B, A);
}
