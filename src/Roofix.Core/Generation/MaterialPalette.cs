namespace Roofix.Core.Generation;

/// <summary>Cores dos materiais "Roofix …" (Revit e pré-visualização usam a mesma tabela).</summary>
public static class MaterialPalette
{
    public static readonly IReadOnlyDictionary<string, (byte R, byte G, byte B, int T)> Colors =
        new Dictionary<string, (byte R, byte G, byte B, int T)>(StringComparer.OrdinalIgnoreCase)
        {
            ["Roofix Madeira"] = (176, 122, 70, 0),
            ["Roofix Madeira tratada"] = (150, 112, 70, 0),
            ["Roofix Aço laminado"] = (95, 105, 120, 0),
            ["Roofix Aço galvanizado"] = (170, 178, 186, 0),
            ["Roofix Alumínio"] = (200, 204, 210, 0),
            ["Roofix PVC"] = (235, 235, 230, 0),
            ["Roofix Concreto"] = (165, 165, 160, 0),
            ["Roofix Telha"] = (178, 74, 46, 0),
            ["Roofix Vidro"] = (150, 200, 230, 60),
            ["Roofix Forro"] = (240, 238, 232, 0),
            ["Roofix Cobre"] = (184, 115, 51, 0),
            ["Roofix Impermeabilização"] = (40, 40, 45, 0),
            ["Roofix Alvenaria"] = (190, 120, 90, 0),
            ["Roofix Isolante"] = (240, 210, 80, 0),
            ["Roofix Drenagem"] = (60, 60, 70, 0),
            ["Roofix Geotêxtil"] = (220, 220, 220, 0),
            ["Roofix Substrato"] = (95, 70, 45, 0),
            ["Roofix Vegetação"] = (80, 150, 60, 0),
            ["Roofix Brita"] = (150, 150, 145, 0),
            ["Roofix Argamassa"] = (185, 180, 170, 0),
            ["Roofix Subcobertura"] = (200, 205, 210, 0),
        };

    public static (byte R, byte G, byte B)? Hex(string hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        var h = hex.Trim().TrimStart('#');
        if (h.Length != 6) return null;
        try { return (Convert.ToByte(h[..2], 16), Convert.ToByte(h.Substring(2, 2), 16), Convert.ToByte(h.Substring(4, 2), 16)); }
        catch { return null; }
    }

    /// <summary>Cor efetiva: tabela, cor do catálogo (hex) ou cinza; transparência para vidro/policarbonato.</summary>
    public static (byte R, byte G, byte B, int T) Resolve(string name, string hex)
    {
        name ??= "";
        if (Colors.TryGetValue(name, out var c)) return c;
        if (Hex(hex) is { } h) return (h.R, h.G, h.B, name.Contains("Policarbonato") || name.Contains("Vidro") || name.Contains("PRFV") ? 45 : 0);
        return (160, 160, 160, 0);
    }
}
