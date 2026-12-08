using Roofix.Core.Analysis;
using Roofix.Core.Geometry;
using Roofix.Core.Model;

namespace Roofix.Core.Tests;

/// <summary>Telhados de referência usados nos testes.</summary>
public static class RoofSamples
{
    static List<List<Vec3>> F(params (double x, double y, double z)[] pts) => new() { pts.Select(p => new Vec3(p.x, p.y, p.z)).ToList() };

    /// <summary>Duas águas 10 x 8 m (projeção com beiral), 30%, beiral em z=3.</summary>
    public static RoofInput Gable(double L = 10, double W = 8, double slope = 0.30, double z = 3, double thickness = 0.02)
    {
        var h = z + slope * W / 2;
        return new RoofInput
        {
            RoofKey = "gable", Name = "Duas águas", Thickness = thickness, LevelElevation = z - 0.5, GroundElevation = 0,
            Faces =
            {
                F((0, 0, z), (L, 0, z), (L, W / 2, h), (0, W / 2, h)),
                F((0, W, z), (0, W / 2, h), (L, W / 2, h), (L, W, z)),
            }
        };
    }

    /// <summary>Quatro águas 10 x 8 m, 30%.</summary>
    public static RoofInput Hip(double L = 10, double W = 8, double slope = 0.30, double z = 3)
    {
        var r = W / 2; var h = z + slope * r;
        return new RoofInput
        {
            RoofKey = "hip", Name = "Quatro águas", Thickness = 0.02, LevelElevation = z - 0.5,
            Faces =
            {
                F((0, 0, z), (L, 0, z), (L - r, r, h), (r, r, h)),
                F((L, W, z), (0, W, z), (r, r, h), (L - r, r, h)),
                F((0, W, z), (0, 0, z), (r, r, h)),
                F((L, 0, z), (L, W, z), (L - r, r, h)),
            }
        };
    }

    /// <summary>Uma água 6 x 4 m, 10%, caindo para -Y.</summary>
    public static RoofInput Shed(double L = 6, double W = 4, double slope = 0.10, double z = 3)
        => new()
        {
            RoofKey = "shed", Name = "Uma água", Thickness = 0.05, LevelElevation = z - 0.5,
            Faces = { F((0, 0, z), (L, 0, z), (L, W, z + slope * W), (0, W, z + slope * W)) }
        };

    /// <summary>Laje plana 10 x 6.</summary>
    public static RoofInput Flat(double L = 10, double W = 6, double z = 3)
        => new() { RoofKey = "flat", Name = "Laje", Thickness = 0.12, IsFloor = true, Faces = { F((0, 0, z), (L, 0, z), (L, W, z), (0, W, z)) } };

    /// <summary>Telhado em L (duas alas de duas águas com rincão).</summary>
    public static RoofInput LShape()
    {
        // ala A: x 0..12, y 0..6, cumeeira y=3; ala B: x 0..6, y 6..14, cumeeira x=3. slope 50%
        double z = 3, s = 0.5, h = z + 3 * s;
        return new RoofInput
        {
            RoofKey = "L", Name = "Em L", Thickness = 0.02,
            Faces =
            {
                F((0, 0, z), (12, 0, z), (12, 3, h), (3, 3, h), (0, 0, z)),
                F((12, 6, z), (6, 6, z), (3, 3, h), (12, 3, h)),
                F((0, 14, z), (0, 0, z), (3, 3, h), (3, 14, h)),
                F((6, 14, z), (3, 14, h), (3, 3, h), (6, 6, z)),
            }
        };
    }

    public static RoofModel Analyze(RoofInput i) => RoofAnalyzer.Analyze(i);
}
