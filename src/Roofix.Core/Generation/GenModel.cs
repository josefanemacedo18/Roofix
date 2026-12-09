using Roofix.Core.Geometry;
using Roofix.Core.Model;

namespace Roofix.Core.Generation;

public enum ShapeKind { Member, Box, Cylinder, Slab, Lines, Composite, Loft, Sweep }

/// <summary>Categoria BIM em que o elemento é criado no Revit.</summary>
public static class Cat
{
    public const string Estrutura = "Estrutura";
    public const string Ligacao = "Ligacao";
    public const string Cobertura = "Cobertura";
    public const string Forro = "Forro";
    public const string Calha = "Calha";
    public const string Condutor = "Condutor";
    public const string Rufo = "Rufo";
    public const string Acabamento = "Acabamento";
    public const string Impermeabilizacao = "Impermeabilizacao";
    public const string Abertura = "Abertura";
    public const string Vidro = "Vidro";
    public const string Analise = "Analise";
}

/// <summary>Funções (papéis) das peças.</summary>
public static class Role
{
    public const string Ripa = "Ripa", Caibro = "Caibro", Terca = "Terça", Frechal = "Frechal", Cumeeira = "Cumeeira",
        Espigao = "Espigão", Rincao = "Rincão", BanzoSuperior = "Banzo superior", BanzoInferior = "Banzo inferior",
        Montante = "Montante", Diagonal = "Diagonal", Contraventamento = "Contraventamento", Travamento = "Travamento longitudinal",
        TiranteTerca = "Tirante de terça", Chevron = "Chevron (contorno de abertura)", ChapaNo = "Chapa de nó", PlacaBase = "Placa de base",
        Pontalete = "Pontalete", MaoFrancesa = "Mão-francesa", Testeira = "Testeira", Estribo = "Estribo", Ferragem = "Ferragem";

    /// <summary>Nome usual em madeira (perna, linha, pendural, escora).</summary>
    public static string WoodName(string role) => role switch
    {
        BanzoSuperior => "Perna", BanzoInferior => "Linha", Montante => "Pendural", Diagonal => "Escora", _ => role
    };

    public static int Stage(string role) => role switch
    {
        PlacaBase or Frechal or Pontalete => 1,
        BanzoSuperior or BanzoInferior or Montante or Diagonal or ChapaNo or Estribo or Ferragem => 2,
        Terca or Cumeeira or Espigao or Rincao or TiranteTerca => 3,
        Contraventamento or Travamento or MaoFrancesa => 4,
        Caibro or Ripa or Chevron or Testeira => 5,
        _ => 6
    };

    public static string MarkPrefix(string role) => role switch
    {
        Ripa => "RP", Caibro => "CB", Terca => "TR", Frechal => "FR", Cumeeira => "CM", Espigao => "ES", Rincao => "RC",
        BanzoSuperior => "BS", BanzoInferior => "BI", Montante => "MT", Diagonal => "DG", Contraventamento => "CV",
        Travamento => "TL", TiranteTerca => "TT", Chevron => "CH", ChapaNo => "CN", PlacaBase => "PB",
        Pontalete => "PT", MaoFrancesa => "MF", Testeira => "TS", Estribo => "EB", Ferragem => "FG",
        _ => "PC"
    };

    public static string LaborKey(string role) => role switch
    {
        Ripa => "Ripa", Caibro or Chevron => "Caibro", Terca => "Terça", Frechal => "Frechal", Cumeeira => "Cumeeira estrutural",
        Espigao or Rincao => "Espigão/Rincão", BanzoSuperior or BanzoInferior or Montante or Diagonal => "Tesoura",
        Contraventamento or Travamento or MaoFrancesa => "Contraventamento", TiranteTerca => "Tirante de terça",
        Pontalete => "Terça", Testeira => "Caibro", _ => null
    };
}

/// <summary>Plano de corte de extremidade: mantém o lado para onde a normal aponta.</summary>
public sealed class CutPlane
{
    public Vec3 Point { get; set; }
    public Vec3 Normal { get; set; }
}

/// <summary>Item de quantitativo (com ou sem elemento associado).</summary>
public sealed class QuantityItem
{
    public string Category { get; set; }
    public string Item { get; set; }
    public string Unit { get; set; }
    public double Qty { get; set; }
    public string PriceKey { get; set; }
    public string LaborKey { get; set; }
    public QuantityItem() { }
    public QuantityItem(string cat, string item, string unit, double qty, string priceKey = null, string laborKey = null)
    { Category = cat; Item = item; Unit = unit; Qty = qty; PriceKey = priceKey ?? item; LaborKey = laborKey; }
    public override string ToString() => $"{Category} | {Item}: {Qty:0.##} {Unit}";
}

/// <summary>Elemento a ser criado no Revit (DirectShape).</summary>
public sealed class GenElement
{
    public string Key { get; set; }
    public string Role { get; set; }
    public string Category { get; set; }
    public string Name { get; set; }
    public string Mark { get; set; }
    public string MaterialName { get; set; }
    public ShapeKind Kind { get; set; }

    // Member
    public string Profile { get; set; }
    public List<List<Vec2>> CustomProfile { get; set; }
    public Vec3 Start { get; set; }
    public Vec3 End { get; set; }
    public Vec3 Up { get; set; }
    public List<CutPlane> Cuts { get; set; } = new();
    /// <summary>Loft: seção na extremidade End (mesmo número de pontos que CustomProfile[0]).</summary>
    public List<Vec2> ProfileEnd { get; set; }
    /// <summary>Sweep: polilinha percorrida pelo perfil (Up orienta o perfil no início).</summary>
    public List<Vec3> Path { get; set; }

    // Box (Center + eixos), Cylinder (Start/End + Radius), Slab (Polygon + Thickness ao longo de Normal)
    public Vec3 Center { get; set; }
    public Vec3 AxisX { get; set; }
    public Vec3 AxisY { get; set; }
    public double SizeX { get; set; }
    public double SizeY { get; set; }
    public double SizeZ { get; set; }
    public double Radius { get; set; }
    public List<Vec3> Polygon { get; set; }
    public List<List<Vec3>> PolygonHoles { get; set; }
    public Vec3 Normal { get; set; }
    public double Thickness { get; set; }
    public List<Segment3> Lines { get; set; }

    // Recorte: o sólido é intersectado com o prisma do polígono (extrudado ±ClipDepth ao longo de ClipNormal) e os furos são subtraídos
    public List<Vec3> ClipPolygon { get; set; }
    public List<List<Vec3>> ClipHoles { get; set; }
    public Vec3 ClipNormal { get; set; }
    public double ClipDepth { get; set; } = 0.5;

    /// <summary>Composite: partes criadas juntas como um único elemento (cada parte com seu material).</summary>
    public List<GenElement> Parts { get; set; }

    // Dados
    public double LengthM { get; set; }
    public double MassKg { get; set; }
    public double VolumeM3 { get; set; }
    public double AreaM2 { get; set; }
    public int PlaneId { get; set; }
    public int Group { get; set; } = -1;
    public double Utilization { get; set; } = double.NaN;
    public int Stage { get; set; } = 6;
    public string Color { get; set; }
    public List<QuantityItem> Items { get; set; } = new();
    public Dictionary<string, string> Data { get; set; } = new();

    [System.Text.Json.Serialization.JsonIgnore] public double AxisLength => Start.DistanceTo(End);
    [System.Text.Json.Serialization.JsonIgnore] public Vec3 Direction => (End - Start).Normalize();

    /// <summary>Hash FNV-1a estável entre sessões (string.GetHashCode é aleatório no .NET).</summary>
    public static string StableHash(string s)
    {
        ulong h = 14695981039346656037UL;
        foreach (var ch in s) { h ^= ch; h *= 1099511628211UL; }
        return h.ToString("X16");
    }

    /// <summary>Assinatura geométrica para regeneração incremental.</summary>
    public string GeometryHash()
    {
        static string R(double v) => Math.Round(v, 4).ToString(System.Globalization.CultureInfo.InvariantCulture);
        static string V(Vec3 v) => $"{R(v.X)},{R(v.Y)},{R(v.Z)}";
        var sb = new System.Text.StringBuilder();
        sb.Append(Kind).Append('|').Append(Profile).Append('|').Append(V(Start)).Append(V(End)).Append(V(Up)).Append(V(Center))
          .Append(V(AxisX)).Append(V(AxisY)).Append(R(SizeX)).Append(R(SizeY)).Append(R(SizeZ)).Append(R(Radius)).Append(R(Thickness))
          .Append(MaterialName).Append(Category);
        if (Polygon != null) foreach (var p in Polygon) sb.Append(V(p));
        foreach (var c in Cuts) sb.Append(V(c.Point)).Append(V(c.Normal));
        if (CustomProfile != null) foreach (var l in CustomProfile) foreach (var p in l) sb.Append(R(p.X)).Append(R(p.Y));
        if (ProfileEnd != null) { sb.Append('E'); foreach (var p in ProfileEnd) sb.Append(R(p.X)).Append(R(p.Y)); }
        if (Path != null) { sb.Append('W'); foreach (var p in Path) sb.Append(V(p)); }
        if (Lines != null) foreach (var l in Lines) sb.Append(V(l.A)).Append(V(l.B));
        if (ClipPolygon != null) { sb.Append('C'); foreach (var p in ClipPolygon) sb.Append(V(p)); sb.Append(V(ClipNormal)).Append(R(ClipDepth)); }
        if (ClipHoles != null) foreach (var h in ClipHoles) { sb.Append('H'); foreach (var p in h) sb.Append(V(p)); }
        if (Parts != null) foreach (var part in Parts) sb.Append('P').Append(part.GeometryHash()).Append(part.MaterialName);
        return StableHash(sb.ToString());
    }
}

/// <summary>Telhado a criar (gerador M1).</summary>
public sealed class RoofCreateSpec
{
    public bool IsExtrusion { get; set; }
    public List<Vec2> Footprint { get; set; } = new();
    /// <summary>Inclinação (rad) por índice de aresta do contorno; ausente = sem inclinação.</summary>
    public Dictionary<int, double> EdgeSlopes { get; set; } = new();
    public double BaseOffset { get; set; }
    public double? CutoffOffset { get; set; }
    // extrusão (curvo)
    public Vec3 ProfileStart { get; set; }
    public Vec3 ProfileEnd { get; set; }
    public Vec3 ProfileMid { get; set; }
    public Vec3 ExtrusionDir { get; set; }
    public double ExtrusionLength { get; set; }
    public string Name { get; set; }
}

public sealed class WallSpec
{
    public Vec3 A { get; set; }
    public Vec3 B { get; set; }
    public double Height { get; set; }
    public string Key { get; set; }
}

public sealed class OpeningSpec
{
    /// <summary>Contorno em planta (corte vertical).</summary>
    public List<Vec2> PlanPolygon { get; set; } = new();
    public string Key { get; set; }
}

public sealed class TrussNode { public double X, Z; public bool FixX, FixZ; public double Fx, Fz; public Vec3 World; }
public sealed class TrussBar { public int I, J; public string Role; public string Profile; public double N, NMin, NMax; public double Utilization = double.NaN; public GenElement Element; }

public sealed class TrussInfo
{
    public int Index { get; set; }
    public string TypeMark { get; set; }
    /// <summary>"Tesoura", "Meia-tesoura" (espigão) ou "Meia-tesoura central".</summary>
    public string Kind { get; set; } = "Tesoura";
    /// <summary>Normal (horizontal) do plano da tesoura.</summary>
    public Vec3 Normal { get; set; }
    public double Station { get; set; }
    public double Span { get; set; }
    public double Height { get; set; }
    public List<TrussNode> Nodes { get; } = new();
    public List<TrussBar> Bars { get; } = new();
    public double MassKg { get; set; }
    public bool Stable { get; set; } = true;
}

/// <summary>Resultado de uma ferramenta.</summary>
/// <summary>Camada a acrescentar ao tipo nativo do Revit (de cima para baixo na ordem da lista invertida: o primeiro é o mais baixo).</summary>
public sealed class LayerSpec
{
    public string Name { get; set; }
    public double ThicknessM { get; set; }
    public string Material { get; set; }
    public bool Insulation { get; set; }
}


/// <summary>Telha aplicada como material/textura numa água (modo textura).</summary>
public sealed class TextureSpec
{
    public int PlaneId { get; set; }
    /// <summary>Ponto interno da água (para localizar a face no Revit).</summary>
    public Vec3 Point { get; set; }
    public Vec3 Normal { get; set; }
    public string Tile { get; set; }
    public string Material { get; set; }
    public string Color { get; set; }
    /// <summary>Módulo do desenho: largura (ao longo do beiral) e comprimento (no caimento), m.</summary>
    public double ModuleWidth { get; set; }
    public double ModuleLength { get; set; }
    /// <summary>Direção do beiral (para alinhar o desenho).</summary>
    public Vec3 Along { get; set; }
}

public sealed class GenResult
{
    public string Tool { get; set; }
    public string RoofKey { get; set; }
    public List<GenElement> Elements { get; } = new();
    public List<QuantityItem> Items { get; } = new();
    public List<Issue> Issues { get; } = new();
    public List<TrussInfo> Trusses { get; } = new();
    public List<RoofCreateSpec> Roofs { get; } = new();
    public List<WallSpec> Walls { get; } = new();
    public List<OpeningSpec> Openings { get; } = new();
    /// <summary>Camadas acrescentadas ao tipo nativo do hospedeiro (da mais baixa para a mais alta).</summary>
    public List<LayerSpec> Layers { get; } = new();
    /// <summary>Faces do telhado que recebem a telha como material (modo textura).</summary>
    public List<TextureSpec> Textures { get; } = new();
    /// <summary>Aberturas que a estrutura deve contornar ao ser regenerada.</summary>
    public List<PlaneOpening> PlaneOpenings { get; } = new();
    /// <summary>Indicadores principais (nome → valor) mostrados no resumo.</summary>
    public Dictionary<string, string> Summary { get; } = new();
    /// <summary>Cargas extras por água geradas por esta ferramenta (kN/m²).</summary>
    public Dictionary<int, double> ExtraLoads { get; } = new();

    public void Add(GenElement e) { if (e != null) Elements.Add(e); }
    public void Item(string cat, string item, string unit, double qty, string priceKey = null, string laborKey = null)
    {
        if (qty <= 1e-9) return;
        Items.Add(new QuantityItem(cat, item, unit, qty, priceKey, laborKey));
    }
    [System.Text.Json.Serialization.JsonIgnore] public bool HasErrors => Issues.Any(i => i.Level == IssueLevel.Erro);

    public void Merge(GenResult o)
    {
        Elements.AddRange(o.Elements); Items.AddRange(o.Items); Issues.AddRange(o.Issues); Trusses.AddRange(o.Trusses);
        Roofs.AddRange(o.Roofs); Walls.AddRange(o.Walls); Openings.AddRange(o.Openings); PlaneOpenings.AddRange(o.PlaneOpenings);
        foreach (var kv in o.Summary) Summary[kv.Key] = kv.Value;
        foreach (var kv in o.ExtraLoads) ExtraLoads[kv.Key] = (ExtraLoads.TryGetValue(kv.Key, out var v) ? v : 0) + kv.Value;
    }
}

/// <summary>Fábrica de elementos simples.</summary>
public static class Gen
{
    public static GenElement Box(string key, string cat, string role, string name, Vec3 center, Vec3 ax, Vec3 ay, double sx, double sy, double sz, string material)
        => new() { Key = key, Category = cat, Role = role, Name = name, Kind = ShapeKind.Box, Center = center, AxisX = ax.Normalize(), AxisY = ay.Normalize(), SizeX = sx, SizeY = sy, SizeZ = sz, MaterialName = material };

    public static GenElement Cyl(string key, string cat, string role, string name, Vec3 a, Vec3 b, double r, string material)
        => new() { Key = key, Category = cat, Role = role, Name = name, Kind = ShapeKind.Cylinder, Start = a, End = b, Radius = r, MaterialName = material, LengthM = a.DistanceTo(b) };

    public static GenElement Slab(string key, string cat, string role, string name, List<Vec3> poly, Vec3 normal, double t, string material, List<List<Vec3>> holes = null)
        => new() { Key = key, Category = cat, Role = role, Name = name, Kind = ShapeKind.Slab, Polygon = poly, PolygonHoles = holes, Normal = normal.Normalize(), Thickness = t, MaterialName = material };

    public static GenElement Bar(string key, string cat, string role, string name, Vec3 a, Vec3 b, Vec3 up, List<List<Vec2>> profile, string material)
        => new() { Key = key, Category = cat, Role = role, Name = name, Kind = ShapeKind.Member, Start = a, End = b, Up = up.Normalize(), CustomProfile = profile, MaterialName = material, LengthM = a.DistanceTo(b) };

    /// <summary>Vetor "para cima" perpendicular ao eixo, o mais próximo possível do desejado.</summary>
    public static Vec3 UpFor(Vec3 axis, Vec3 desired)
    {
        var a = axis.Normalize();
        var u = desired - a * desired.Dot(a);
        if (u.Length < 1e-6) u = a.AnyPerpendicular();
        return u.Normalize();
    }

    /// <summary>
    /// Convenção de perfil: ponto 2D (x,y) vai para Start + x·Side + y·Up, com Side = eixo × Up.
    /// </summary>
    public static Vec3 SideFor(Vec3 axis, Vec3 up) => axis.Normalize().Cross(up.Normalize()).Normalize();

    public static List<Vec2> RectProfile(double w, double h) =>
        new() { new(-w / 2, -h / 2), new(w / 2, -h / 2), new(w / 2, h / 2), new(-w / 2, h / 2) };
}
