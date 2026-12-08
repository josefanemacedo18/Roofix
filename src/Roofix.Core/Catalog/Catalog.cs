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

public enum TileFamily { Ceramica, Concreto, Fibrocimento, Metalica, Sanduiche, Policarbonato, Shingle, Vidro }
public enum TileSupport { Ripas, Tercas, Deck }

public sealed class TileSpec
{
    public string Name { get; set; }
    public TileFamily Family { get; set; }
    public double UnitsPerM2 { get; set; }
    public double MinSlopePct { get; set; }
    public double MaxSlopePct { get; set; } = 400;
    public double WeightKgM2 { get; set; }
    /// <summary>Galga (espaçamento de ripas), m. 0 = não usa ripas.</summary>
    public double GaugeM { get; set; }
    /// <summary>Espaçamento máximo entre terças (telhas em chapa), m.</summary>
    public double MaxPurlinSpacingM { get; set; }
    public TileSupport Support { get; set; }
    public double RidgePiecesPerM { get; set; }
    public double HipPiecesPerM { get; set; }
    public double FixingsPerM2 { get; set; }
    public string FixingName { get; set; }
    public string Unit { get; set; } = "un";
    public double ThicknessM { get; set; } = 0.02;
    public override string ToString() => Name;
}

public enum GutterShape { Semicircular, Retangular, Caixa }

public sealed class GutterSpec
{
    public string Name { get; set; }
    public GutterShape Shape { get; set; }
    public string Material { get; set; }
    public double WidthM { get; set; }
    public double DepthM { get; set; }
    public double Manning { get; set; } = 0.011;
    public double ThicknessM { get; set; } = 0.0015;
    public double DevelopedWidthM { get; set; }
    public override string ToString() => Name;
}

public sealed class DownpipeSpec
{
    public string Name { get; set; }
    public double DiameterM { get; set; }
    public string Material { get; set; }
    public double SectionCm2 => Math.PI * Math.Pow(DiameterM * 100 / 2, 2);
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

public sealed class PvModule
{
    public string Name { get; set; }
    public double WidthM { get; set; }
    public double HeightM { get; set; }
    public double PowerW { get; set; }
    public double WeightKg { get; set; }
    public double ThicknessM { get; set; } = 0.035;
    public override string ToString() => Name;
}

public sealed class WaterTank
{
    public string Name { get; set; }
    public double CapacityL { get; set; }
    public double DiameterM { get; set; }
    public double HeightM { get; set; }
    public double WeightKg { get; set; }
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
    public List<PvModule> PvModules { get; set; } = new();
    public List<WaterTank> WaterTanks { get; set; } = new();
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
    public PvModule Pv(string name) =>
        PvModules.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) ?? PvModules.FirstOrDefault();
    public WaterTank Tank(string name) =>
        WaterTanks.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) ?? WaterTanks.FirstOrDefault();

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
            Merge(c.PvModules, u.PvModules, x => x.Name);
            Merge(c.WaterTanks, u.WaterTanks, x => x.Name);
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
