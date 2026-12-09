using System.Text.Json;
using System.Text.Json.Serialization;

namespace Roofix.Core.Catalog;

public sealed class WoodClass
{
    public string Name { get; set; }
    public double Fc0k { get; set; }   // MPa
    public double Fvk { get; set; }    // MPa
    public double Ec0m { get; set; }   // MPa
    public double Density { get; set; } // kg/m³
    public override string ToString() => Name;
}

public sealed class SteelGrade
{
    public string Name { get; set; }
    public double Fy { get; set; } // MPa
    public double Fu { get; set; } // MPa
    public double E { get; set; } = 200000;
    public override string ToString() => Name;
}

public enum TileFamily { Ceramica, Concreto, Fibrocimento, Metalica, Sanduiche, Plastico, Policarbonato, FibraDeVidro, Polialuminio, Shingle }
public enum TileSupport { Ripas, Tercas, Deck }

/// <summary>Perfil transversal da telha (corte paralelo ao beiral).</summary>
public enum TileProfile { CapaCanal, Romana, Portuguesa, Francesa, Plan, Americana, DuploS, Ondulada, Trapezoidal, Plana, Shingle }

/// <summary>Perfil da peça de cumeeira/espigão.</summary>
public enum RidgeProfile { Capa, Angular, Trapezoidal, Plana }

/// <summary>
/// Telha do catálogo. Dimensões em metros. Valores de referência de fabricantes brasileiros: confira com o fabricante escolhido
/// (inclinação mínima, galga e recobrimento variam por modelo).
/// </summary>
public sealed class TileSpec
{
    public string Name { get; set; }
    public TileFamily Family { get; set; }
    public TileProfile Profile { get; set; }
    /// <summary>Peças por m² (telhas pequenas) ou 1 para chapas vendidas por m².</summary>
    public double UnitsPerM2 { get; set; }
    public double MinSlopePct { get; set; }
    public double MaxSlopePct { get; set; } = 400;
    public double WeightKgM2 { get; set; }
    /// <summary>Galga (espaçamento de ripas) = comprimento útil por fiada, m. 0 = não usa ripas.</summary>
    public double GaugeM { get; set; }
    /// <summary>Espaçamento máximo entre terças (telhas em chapa), m.</summary>
    public double MaxPurlinSpacingM { get; set; }
    public TileSupport Support { get; set; }
    public double RidgePiecesPerM { get; set; }
    public double HipPiecesPerM { get; set; }
    public double FixingsPerM2 { get; set; }
    public string FixingName { get; set; }
    public string Unit { get; set; } = "un";
    /// <summary>Espessura da peça/chapa, m.</summary>
    public double ThicknessM { get; set; } = 0.02;

    // ---------- geometria ----------
    /// <summary>Largura útil de uma peça ou chapa ao longo do beiral, m.</summary>
    public double UsefulWidthM { get; set; } = 0.20;
    /// <summary>Comprimento total da peça/chapa no sentido do caimento, m.</summary>
    public double LengthM { get; set; } = 0.40;
    /// <summary>Comprimento útil por fiada (peça menos recobrimento), m. Para telhas cerâmicas é a galga.</summary>
    public double UsefulLengthM { get; set; } = 0.33;
    /// <summary>Passo da onda (largura de um módulo do perfil), m.</summary>
    public double WavePitchM { get; set; } = 0.20;
    /// <summary>Altura da onda/nervura, m.</summary>
    public double WaveHeightM { get; set; } = 0.06;
    /// <summary>Avanço da telha além da borda do telhado no beiral, m.</summary>
    public double EaveProjectionM { get; set; } = 0.05;
    /// <summary>Cor de referência (#RRGGBB) para material e textura.</summary>
    public string Color { get; set; } = "#B5532C";
    /// <summary>Material Revit usado nas telhas.</summary>
    public string Material { get; set; } = "Roofix Telha cerâmica";

    // ---------- cumeeira ----------
    public RidgeProfile Ridge { get; set; } = RidgeProfile.Capa;
    /// <summary>Comprimento útil da peça de cumeeira, m.</summary>
    public double RidgeUsefulLengthM { get; set; } = 0.33;
    /// <summary>Largura da cumeeira (abertura das abas), m.</summary>
    public double RidgeWidthM { get; set; } = 0.24;
    /// <summary>Altura da cumeeira acima da linha da aresta, m.</summary>
    public double RidgeHeightM { get; set; } = 0.11;
    public override string ToString() => Name;
}

/// <summary>Formato da calha (modelos usuais no Brasil).</summary>
public enum GutterShape
{
    /// <summary>Meia-cana (semicircular) com friso frontal.</summary>
    Semicircular,
    /// <summary>Retangular (quadrada) de beiral com friso.</summary>
    Retangular,
    /// <summary>Moldura (frente em "S"/ogee, tipo americana).</summary>
    Moldura,
    /// <summary>Trapezoidal (fundo menor que a boca).</summary>
    Trapezoidal,
    /// <summary>Calha de platibanda (caixa) com abas de encosto na parede e sob a telha.</summary>
    Platibanda,
    /// <summary>Calha de concreto/alvenaria impermeabilizada (moldada no local).</summary>
    Alvenaria
}

/// <summary>Calha paramétrica. Dimensões em metros.</summary>
public sealed class GutterSpec
{
    public string Name { get; set; }
    public GutterShape Shape { get; set; }
    public string Material { get; set; }
    /// <summary>Largura da boca, m.</summary>
    public double WidthM { get; set; }
    /// <summary>Altura (profundidade), m.</summary>
    public double DepthM { get; set; }
    public double Manning { get; set; } = 0.011;
    /// <summary>Espessura da chapa (ou da parede, na calha de alvenaria), m.</summary>
    public double ThicknessM { get; set; } = 0.00065;
    /// <summary>Desenvolvimento (largura da chapa antes da dobra), m. 0 = calculado.</summary>
    public double DevelopedWidthM { get; set; }
    /// <summary>Diâmetro do friso (enrolado) da borda frontal, m. 0 = sem friso.</summary>
    public double BeadM { get; set; } = 0.012;
    /// <summary>Aba traseira (sobe atrás e entra sob a telha), m.</summary>
    public double BackFlangeM { get; set; } = 0.06;
    /// <summary>Quanto a borda frontal fica abaixo da traseira (o transbordo vai para fora), m.</summary>
    public double FrontDropM { get; set; } = 0.01;
    /// <summary>Platibanda: altura da aba de encosto na parede, m.</summary>
    public double WallFlangeM { get; set; } = 0.15;
    /// <summary>Trapezoidal / moldura: fundo em relação à boca (0–1).</summary>
    public double BottomRatio { get; set; } = 0.7;
    /// <summary>Cor de referência (#RRGGBB).</summary>
    public string Color { get; set; } = "#B9BEC4";
    public override string ToString() => Name;
}

public enum DownpipeShape { Redondo, Retangular }

/// <summary>Condutor vertical (tubo de queda). Dimensões externas em metros.</summary>
public sealed class DownpipeSpec
{
    public string Name { get; set; }
    public DownpipeShape Shape { get; set; } = DownpipeShape.Redondo;
    /// <summary>Redondo: diâmetro externo. Retangular: largura (paralela à parede).</summary>
    public double DiameterM { get; set; }
    /// <summary>Retangular: profundidade (perpendicular à parede). 0 no redondo.</summary>
    public double DepthM { get; set; }
    public string Material { get; set; }
    /// <summary>Cor de referência (#RRGGBB). Vazio = cor do material.</summary>
    public string Color { get; set; }
    /// <summary>Linha comercial / referência de catálogo.</summary>
    public string Line { get; set; }
    public bool IsRound => Shape == DownpipeShape.Redondo || DepthM <= 0;
    /// <summary>Medida perpendicular à parede.</summary>
    public double Across => IsRound ? DiameterM : DepthM;
    public double SectionCm2 => IsRound ? Math.PI * Math.Pow(DiameterM * 100 / 2, 2) : DiameterM * DepthM * 1e4;
    public override string ToString() => Name;
}

public sealed class LayerSpec
{
    public string Name { get; set; }
    /// <summary>Subcobertura, Isolante, Forro, Impermeabilizacao, Drenagem, Substrato, Filtro, Lastro, Protecao.</summary>
    public string Kind { get; set; }
    public double ThicknessM { get; set; }
    public double DensityKgM3 { get; set; }
    public double OverlapPct { get; set; }
    public override string ToString() => Name;
}

public sealed class PriceItem
{
    public string Key { get; set; }
    public string Unit { get; set; }
    public double Price { get; set; }
}

public sealed class LaborRate
{
    public string Key { get; set; }
    public string Unit { get; set; }
    public double HoursPerUnit { get; set; }
    public int Stage { get; set; }
}

/// <summary>Catálogo completo. Valores padrão de referência; o escritório pode sobrescrever via JSON.</summary>
public sealed class Catalog
{
    public List<Profile> Profiles { get; set; } = new();
    public List<WoodClass> WoodClasses { get; set; } = new();
    public List<SteelGrade> SteelGrades { get; set; } = new();
    public List<TileSpec> Tiles { get; set; } = new();
    public List<GutterSpec> Gutters { get; set; } = new();
    public List<DownpipeSpec> Downpipes { get; set; } = new();
    public List<LayerSpec> Layers { get; set; } = new();
    /// <summary>Preços por chave (perfil, material, item). Preço por kg para aço quando a chave é "kg:...".</summary>
    public List<PriceItem> Prices { get; set; } = new();
    public List<LaborRate> Labor { get; set; } = new();
    /// <summary>Comprimentos comerciais de barras (m) por material.</summary>
    public Dictionary<string, List<double>> StockLengths { get; set; } = new();

    public Profile Profile(string name) =>
        Profiles.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
    public TileSpec Tile(string name) =>
        Tiles.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) ?? Tiles.FirstOrDefault();
    public GutterSpec Gutter(string name) =>
        Gutters.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) ?? Gutters.FirstOrDefault();
    public DownpipeSpec Downpipe(string name) =>
        Downpipes.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) ?? Downpipes.FirstOrDefault();
    public LayerSpec Layer(string name) =>
        Layers.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
    public WoodClass Wood(string name) =>
        WoodClasses.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) ?? WoodClasses.First();
    public SteelGrade Steel(string name) =>
        SteelGrades.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) ?? SteelGrades.First();

    public double PriceOf(string key) =>
        Prices.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase))?.Price ?? 0;
    public LaborRate LaborOf(string key) =>
        Labor.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));

    public List<double> StockFor(MaterialKind m)
    {
        var key = m.ToString();
        if (StockLengths.TryGetValue(key, out var l) && l.Count > 0) return l.OrderBy(x => x).ToList();
        return m == MaterialKind.Madeira ? new List<double> { 3, 4, 5, 6 } : new List<double> { 6, 12 };
    }

    public IEnumerable<string> ProfileNames(params MaterialKind[] kinds) =>
        Profiles.Where(p => kinds.Length == 0 || kinds.Contains(p.Material)).Select(p => p.Name);

    // ---------- persistência ----------
    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        PropertyNameCaseInsensitive = true
    };

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public static Catalog FromJson(string json)
    {
        var c = JsonSerializer.Deserialize<Catalog>(json, JsonOptions) ?? new Catalog();
        return c;
    }

    /// <summary>Carrega o catálogo padrão e aplica o arquivo do usuário (itens com mesmo nome substituem; novos são adicionados).</summary>
    public static Catalog Load(string userFile = null)
    {
        var c = CatalogDefaults.Create();
        if (string.IsNullOrEmpty(userFile) || !File.Exists(userFile)) return c;
        try
        {
            var u = FromJson(File.ReadAllText(userFile));
            Merge(c.Profiles, u.Profiles, x => x.Name);
            Merge(c.WoodClasses, u.WoodClasses, x => x.Name);
            Merge(c.SteelGrades, u.SteelGrades, x => x.Name);
            Merge(c.Tiles, u.Tiles, x => x.Name);
            Merge(c.Gutters, u.Gutters, x => x.Name);
            Merge(c.Downpipes, u.Downpipes, x => x.Name);
            Merge(c.Layers, u.Layers, x => x.Name);
            Merge(c.Prices, u.Prices, x => x.Key);
            Merge(c.Labor, u.Labor, x => x.Key);
            foreach (var kv in u.StockLengths ?? new()) c.StockLengths[kv.Key] = kv.Value;
        }
        catch (Exception ex)
        {
            c.LoadError = ex.Message;
        }
        return c;
    }

    [JsonIgnore] public string LoadError { get; private set; }

    static void Merge<T>(List<T> target, List<T> src, Func<T, string> key)
    {
        if (src == null) return;
        foreach (var s in src)
        {
            if (s == null || string.IsNullOrWhiteSpace(key(s))) continue;
            var i = target.FindIndex(t => string.Equals(key(t), key(s), StringComparison.OrdinalIgnoreCase));
            if (i >= 0) target[i] = s; else target.Add(s);
        }
    }
}
