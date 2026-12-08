using Roofix.Core.Catalog;
using Roofix.Core.Generation;

namespace Roofix.Core.Structure;

/// <summary>Propriedades de cálculo do material (MPa). Verificação indicativa, não substitui projeto estrutural.</summary>
public sealed class MaterialProps
{
    public string Name { get; init; }
    public double Fbd { get; init; }   // resistência de cálculo à flexão/compressão
    public double Ftd { get; init; }   // resistência de cálculo à tração
    public double Fk { get; init; }    // resistência característica (para esbeltez reduzida)
    public double E { get; init; }     // módulo efetivo
    public double SlenderLimit { get; init; }
    public bool IsWood { get; init; }

    public static MaterialProps For(Profile p, WoodClass wood, SteelGrade steel)
    {
        if (p.IsWood)
        {
            const double kmod = 0.56;
            var fc0d = kmod * wood.Fc0k / 1.4;
            var ft0k = wood.Fc0k / 0.77;
            return new MaterialProps
            {
                Name = wood.Name, Fbd = fc0d, Ftd = kmod * ft0k / 1.8, Fk = wood.Fc0k,
                E = kmod * wood.Ec0m, SlenderLimit = 140, IsWood = true
            };
        }
        if (p.Material is MaterialKind.Aluminio)
            return new MaterialProps { Name = "Alumínio", Fbd = 150 / 1.1, Ftd = 150 / 1.1, Fk = 150, E = 70000, SlenderLimit = 200 };
        return new MaterialProps
        {
            Name = steel.Name, Fbd = steel.Fy / 1.1, Ftd = steel.Fy / 1.1, Fk = steel.Fy, E = steel.E,
            SlenderLimit = p.Shape == ProfileShape.Barra ? double.MaxValue : 200
        };
    }
}

public sealed class CheckResult
{
    public double Utilization { get; set; }
    public double Bending { get; set; }
    public double Deflection { get; set; }
    public double Axial { get; set; }
    public string Note { get; set; } = "";
    public bool Ok => Utilization <= 1.0;
}

public static class Checks
{
    public const double GammaF = 1.4;

    /// <summary>
    /// Viga biapoiada com carga distribuída.
    /// qPerp/qPar: cargas características (kN/m) perpendicular e paralela ao plano;
    /// qUplift: sucção característica (kN/m) perpendicular (combinação com γ=1,4 e permanente γ=1,0).
    /// </summary>
    public static CheckResult Beam(Profile p, MaterialProps m, double span, double qPerpG, double qPerpQ, double qParG, double qParQ,
        double qUplift, double deflLimit, bool weakAxisRestrained, double weakSpanFactor = 1.0)
    {
        var r = new CheckResult();
        if (span <= 0 || p.Section.Wx <= 0) return r;
        var s = p.Section;
        var qd = GammaF * (qPerpG + qPerpQ);
        var qdUp = Math.Abs(1.0 * qPerpG - GammaF * qUplift);
        var qdPerp = Math.Max(qd, qUplift > 0 ? qdUp : 0);
        var mx = qdPerp * span * span / 8;          // kN·m
        var sx = mx * 1e-3 / s.Wx;                   // MPa
        double sy = 0;
        if (!weakAxisRestrained && s.Wy > 0)
        {
            var ly = span * weakSpanFactor;
            var my = GammaF * (qParG + qParQ) * ly * ly / 8;
            sy = my * 1e-3 / s.Wy;
        }
        r.Bending = (sx + sy) / m.Fbd;
        var qk = qPerpG + qPerpQ;
        var defl = 5 * qk * 1e3 * Math.Pow(span, 4) / (384 * m.E * 1e6 * s.Ix);
        r.Deflection = defl / (span / deflLimit);
        r.Utilization = Math.Max(r.Bending, r.Deflection);
        r.Note = $"L={span:0.00} m; σ={sx + sy:0.0} MPa; δ={defl * 1000:0.0} mm (lim {span / deflLimit * 1000:0.0} mm)";
        return r;
    }

    /// <summary>Barra axial (tesoura): N em kN (+ tração, − compressão).</summary>
    public static CheckResult Axial(Profile p, MaterialProps m, double length, double nMax, double nMin)
    {
        var r = new CheckResult();
        var s = p.Section;
        if (s.Area <= 0 || length <= 0) return r;
        double ut = 0, uc = 0;
        if (nMax > 0) ut = nMax * 1e-3 / (s.Area * m.Ftd);
        if (nMin < 0)
        {
            var nc = -nMin;
            var ncr = Math.PI * Math.PI * m.E * 1e6 * Math.Max(Math.Min(s.Ix, s.Iy), 1e-14) / (length * length) / 1e3; // kN
            var npl = s.Area * m.Fk * 1e3; // kN
            var lb = Math.Sqrt(npl / Math.Max(ncr, 1e-9));
            const double alpha = 0.49;
            var phi = 0.5 * (1 + alpha * (lb - 0.2) + lb * lb);
            var chi = Math.Min(1.0, 1.0 / (phi + Math.Sqrt(Math.Max(phi * phi - lb * lb, 0))));
            var nrd = chi * s.Area * m.Fbd * 1e3;
            uc = nc / Math.Max(nrd, 1e-9);
            var lambda = s.RMin > 0 ? length / s.RMin : double.MaxValue;
            if (lambda > m.SlenderLimit) { uc = Math.Max(uc, 1.01); r.Note = $"esbeltez {lambda:0} > {m.SlenderLimit:0}; "; }
            if (p.Shape == ProfileShape.Barra && nc > 0.1) { uc = Math.Max(uc, 9.99); r.Note += "barra redonda não resiste à compressão; "; }
        }
        r.Axial = Math.Max(ut, uc);
        r.Utilization = r.Axial;
        r.Note += $"N+={Math.Max(nMax, 0):0.0} kN; N-={Math.Min(nMin, 0):0.0} kN";
        return r;
    }
}

/// <summary>Treliça plana de nós articulados — método da rigidez direta.</summary>
public static class TrussSolver
{
    /// <summary>Resolve e grava N em cada barra. Retorna false se a treliça for hipostática (mecanismo).</summary>
    public static bool Solve(List<TrussNode> nodes, List<(int I, int J, double EA)> bars, out double[] forces)
    {
        int n = nodes.Count, dof = 2 * n;
        forces = new double[bars.Count];
        var K = new double[dof, dof];
        var F = new double[dof];
        foreach (var (i, j, ea) in bars)
        {
            var dx = nodes[j].X - nodes[i].X; var dz = nodes[j].Z - nodes[i].Z;
            var L = Math.Sqrt(dx * dx + dz * dz);
            if (L < 1e-9) continue;
            var c = dx / L; var s = dz / L; var k = ea / L;
            int[] map = { 2 * i, 2 * i + 1, 2 * j, 2 * j + 1 };
            double[] v = { -c, -s, c, s };
            for (int a = 0; a < 4; a++) for (int b = 0; b < 4; b++) K[map[a], map[b]] += k * v[a] * v[b];
        }
        for (int i = 0; i < n; i++) { F[2 * i] = nodes[i].Fx; F[2 * i + 1] = nodes[i].Fz; }
        var free = new List<int>();
        for (int i = 0; i < n; i++)
        {
            if (!nodes[i].FixX) free.Add(2 * i);
            if (!nodes[i].FixZ) free.Add(2 * i + 1);
        }
        int m = free.Count;
        var A = new double[m, m + 1];
        double maxDiag = 0;
        for (int a = 0; a < m; a++)
        {
            for (int b = 0; b < m; b++) A[a, b] = K[free[a], free[b]];
            A[a, m] = F[free[a]];
            maxDiag = Math.Max(maxDiag, Math.Abs(A[a, a]));
        }
        if (maxDiag <= 0) return false;
        // eliminação de Gauss com pivotamento parcial
        for (int col = 0; col < m; col++)
        {
            int piv = col; double best = Math.Abs(A[col, col]);
            for (int r = col + 1; r < m; r++) if (Math.Abs(A[r, col]) > best) { best = Math.Abs(A[r, col]); piv = r; }
            if (best < 1e-10 * maxDiag) return false;
            if (piv != col) for (int c = 0; c <= m; c++) (A[col, c], A[piv, c]) = (A[piv, c], A[col, c]);
            for (int r = col + 1; r < m; r++)
            {
                var f = A[r, col] / A[col, col];
                if (f == 0) continue;
                for (int c = col; c <= m; c++) A[r, c] -= f * A[col, c];
            }
        }
        var x = new double[m];
        for (int r = m - 1; r >= 0; r--)
        {
            var sum = A[r, m];
            for (int c = r + 1; c < m; c++) sum -= A[r, c] * x[c];
            x[r] = sum / A[r, r];
        }
        var u = new double[dof];
        for (int a = 0; a < m; a++) u[free[a]] = x[a];
        for (int b = 0; b < bars.Count; b++)
        {
            var (i, j, ea) = bars[b];
            var dx = nodes[j].X - nodes[i].X; var dz = nodes[j].Z - nodes[i].Z;
            var L = Math.Sqrt(dx * dx + dz * dz);
            if (L < 1e-9) continue;
            var c = dx / L; var s = dz / L;
            var elong = (u[2 * j] - u[2 * i]) * c + (u[2 * j + 1] - u[2 * i + 1]) * s;
            forces[b] = ea / L * elong;
        }
        // sanidade: deslocamentos absurdos indicam quase-mecanismo
        if (u.Any(v => double.IsNaN(v) || Math.Abs(v) > 1e3)) return false;
        return true;
    }
}
