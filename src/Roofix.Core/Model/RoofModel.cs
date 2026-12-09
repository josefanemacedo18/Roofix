using Roofix.Core.Geometry;

namespace Roofix.Core.Model;

public enum IssueLevel { Info, Atencao, Erro }

/// <summary>Alerta gerado por análise, geração ou validação.</summary>
public sealed class Issue
{
    public IssueLevel Level { get; set; }
    public string Code { get; set; }
    public string Message { get; set; }
    /// <summary>Sugestão de correção em texto.</summary>
    public string Suggestion { get; set; }
    /// <summary>Identificador de ação de correção automática (ex.: "set:Framing.PurlinSpacing=1.2").</summary>
    public string FixAction { get; set; }
    /// <summary>Chaves de elementos relacionados (para seleção no modelo).</summary>
    public List<string> ElementKeys { get; set; } = new();

    public Issue() { }
    public Issue(IssueLevel level, string code, string message, string suggestion = null, string fix = null)
    { Level = level; Code = code; Message = message; Suggestion = suggestion; FixAction = fix; }

    public static Issue Info(string code, string msg, string sug = null, string fix = null) => new(IssueLevel.Info, code, msg, sug, fix);
    public static Issue Warn(string code, string msg, string sug = null, string fix = null) => new(IssueLevel.Atencao, code, msg, sug, fix);
    public static Issue Error(string code, string msg, string sug = null, string fix = null) => new(IssueLevel.Erro, code, msg, sug, fix);

    public override string ToString() => $"[{Level}] {Code}: {Message}";
}

public enum EdgeType
{
    Beiral,       // borda inferior horizontal
    Cumeeira,     // aresta horizontal convexa entre águas
    Espigao,      // aresta inclinada convexa
    Rincao,       // aresta côncava (água-furtada)
    Empena,       // borda inclinada livre (oitão)
    Encontro,     // borda horizontal superior/intermediária (encontro com parede)
    Interna,      // entre faces coplanares
    Borda         // borda de laje plana
}

public sealed class RoofPlane
{
    public int Id { get; set; }
    /// <summary>Contorno externo em coordenadas do mundo (m), CCW visto de cima.</summary>
    public List<Vec3> Outer { get; set; } = new();
    public List<List<Vec3>> Holes { get; set; } = new();
    public Vec3 Normal { get; set; }
    public PlaneFrame Frame { get; set; }
    public double Area { get; set; }
    public double ProjectedArea { get; set; }
    public double SlopeRad { get; set; }
    public double SlopePercent => Math.Tan(SlopeRad) * 100.0;
    public double SlopeDeg => SlopeRad * 180.0 / Math.PI;
    /// <summary>Direção horizontal de descida da água (zero se plana).</summary>
    public Vec3 Downhill { get; set; }
    public bool IsFlat { get; set; }
    public double MinZ { get; set; }
    public double MaxZ { get; set; }
    /// <summary>Contorno local (u,v) no Frame.</summary>
    public List<Vec2> Local { get; set; } = new();
    public List<List<Vec2>> LocalHoles { get; set; } = new();
    public Plane3 Plane => Plane3.FromPointNormal(Outer[0], Normal);

    /// <summary>Cota z do plano no ponto (x,y). </summary>
    public double ZAt(double x, double y)
    {
        var n = Normal; var p = Outer[0];
        if (Math.Abs(n.Z) < 1e-9) return p.Z;
        return p.Z - (n.X * (x - p.X) + n.Y * (y - p.Y)) / n.Z;
    }

    public List<Vec2> ProjectedOuter() => Outer.Select(v => v.XY).ToList();

    /// <summary>Azimute da descida (rad, a partir do +Y do projeto, horário).</summary>
    public double DownhillAzimuth => Math.Atan2(Downhill.X, Downhill.Y);
}

public sealed class RoofEdge
{
    public Vec3 A { get; set; }
    public Vec3 B { get; set; }
    public EdgeType Type { get; set; }
    public List<int> PlaneIds { get; set; } = new();
    public double Length => A.DistanceTo(B);
    public bool IsHorizontal => Math.Abs(A.Z - B.Z) <= Math.Max(Tol.Snap, Length * 0.005);
    public Vec3 Direction => (B - A).Normalize();
    public Vec3 Mid => (A + B) * 0.5;
    public override string ToString() => $"{Type} {A}->{B}";
}

/// <summary>Apoio detectado (parede, viga, pilar) — linha em planta com cota de topo.</summary>
public sealed class Support
{
    public Vec2 A { get; set; }
    public Vec2 B { get; set; }
    public double TopZ { get; set; }
    public double Width { get; set; }
    public string Kind { get; set; } = "Parede";
    public string SourceId { get; set; }
    public double Length => A.DistanceTo(B);
}

/// <summary>Abertura/passagem no plano (furo para claraboia, chaminé, etc.).</summary>
public sealed class PlaneOpening
{
    public int PlaneId { get; set; }
    public List<Vec2> LocalPolygon { get; set; } = new();
    public string Kind { get; set; }
    public bool AddTrimmers { get; set; } = true;
}

/// <summary>Superfície curva (só quantitativos).</summary>
public sealed class CurvedSurface
{
    public double Area { get; set; }
    public double ProjectedArea { get; set; }
}

/// <summary>Dados brutos lidos do Revit.</summary>
public sealed class RoofInput
{
    public string RoofKey { get; set; }
    public string Name { get; set; }
    public List<List<List<Vec3>>> Faces { get; set; } = new(); // cada face: [externo, furos...]
    public List<CurvedSurface> CurvedSurfaces { get; set; } = new();
    public double Thickness { get; set; }
    public double LevelElevation { get; set; }
    public double GroundElevation { get; set; }
    public List<Support> Supports { get; set; } = new();
    public double TrueNorthAngle { get; set; }
    public double LatitudeDeg { get; set; } = -15.8;
    public bool IsFloor { get; set; }
}

public sealed class RoofModel
{
    public string RoofKey { get; set; }
    public string Name { get; set; }
    public List<RoofPlane> Planes { get; set; } = new();
    public List<RoofEdge> Edges { get; set; } = new();
    public List<Issue> Issues { get; set; } = new();
    public List<Support> Supports { get; set; } = new();
    public List<PlaneOpening> Openings { get; set; } = new();
    public List<CurvedSurface> CurvedSurfaces { get; set; } = new();
    public double Thickness { get; set; }
    public double LevelElevation { get; set; }
    public double GroundElevation { get; set; }
    public double TrueNorthAngle { get; set; }
    public double LatitudeDeg { get; set; }
    public bool IsFloor { get; set; }
    /// <summary>Contorno da projeção do telhado (beirais incluídos).</summary>
    public List<List<Vec2>> Footprint { get; set; } = new();
    /// <summary>Direção principal (horizontal) da cumeeira.</summary>
    public Vec3 MainDirection { get; set; } = Vec3.UnitX;

    public IEnumerable<RoofEdge> EdgesOf(EdgeType t) => Edges.Where(e => e.Type == t);
    public double LengthOf(EdgeType t) => EdgesOf(t).Sum(e => e.Length);
    public double TotalArea => Planes.Sum(p => p.Area) + CurvedSurfaces.Sum(c => c.Area);
    public double ProjectedArea => Planes.Sum(p => p.ProjectedArea) + CurvedSurfaces.Sum(c => c.ProjectedArea);
    public double MinZ => Planes.Count == 0 ? LevelElevation : Planes.Min(p => p.MinZ);
    public double MaxZ => Planes.Count == 0 ? LevelElevation : Planes.Max(p => p.MaxZ);
    public RoofPlane Plane(int id) => Planes.FirstOrDefault(p => p.Id == id);
    public int WaterCount => Planes.Count(p => !p.IsFlat);
    public double FootprintArea => Footprint.Sum(f => Poly2.Area(f));

    /// <summary>Plano que contém o ponto (x,y) em planta (o mais alto, se houver sobreposição).</summary>
    public RoofPlane PlaneAt(double x, double y)
    {
        RoofPlane best = null; double bz = double.MinValue;
        var pt = new Vec2(x, y);
        foreach (var p in Planes)
        {
            if (!Poly2.Contains(p.ProjectedOuter(), pt, 1e-3)) continue;
            var z = p.ZAt(x, y);
            if (z > bz) { bz = z; best = p; }
        }
        return best;
    }

    /// <summary>Cota da superfície do telhado em (x,y); NaN se fora.</summary>
    public double SurfaceZ(double x, double y)
    {
        var p = PlaneAt(x, y);
        return p == null ? double.NaN : p.ZAt(x, y);
    }
}
