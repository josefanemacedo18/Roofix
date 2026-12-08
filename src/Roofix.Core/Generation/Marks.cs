using System.Globalization;

namespace Roofix.Core.Generation;

/// <summary>Atribui marcas de peça: peças iguais (função, perfil, comprimento, cortes) recebem a mesma marca.</summary>
public static class Marks
{
    public static void Assign(IEnumerable<GenElement> elements)
    {
        foreach (var g in elements.Where(e => e != null).GroupBy(e => e.Role ?? e.Category ?? "Peça"))
        {
            var prefix = Role.MarkPrefix(g.Key);
            if (prefix == "PC") prefix = Initials(g.Key);
            int n = 0;
            foreach (var sg in g.GroupBy(Signature).OrderByDescending(x => x.First().LengthM).ThenBy(x => x.Key, StringComparer.Ordinal))
            {
                n++;
                var mark = $"{prefix}-{n:00}";
                foreach (var e in sg) e.Mark = mark;
            }
        }
    }

    /// <summary>Iniciais das palavras significativas (ex.: "Poste de guarda-corpo" → "PGC").</summary>
    public static string Initials(string text)
    {
        var words = (text ?? "").Split(new[] { ' ', '-', '/', '(', ')', ',' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length > 2 && char.IsLetter(w[0])).ToList();
        var ini = new string(words.Select(w => char.ToUpperInvariant(RemoveAccent(w[0]))).Take(3).ToArray());
        if (ini.Length >= 2) return ini;
        var letters = new string((text ?? "").Where(char.IsLetter).Select(RemoveAccent).Take(2).ToArray()).ToUpperInvariant();
        return letters.Length == 2 ? letters : "PC";
    }

    static char RemoveAccent(char c)
    {
        var s = c.ToString().Normalize(System.Text.NormalizationForm.FormD);
        foreach (var ch in s) if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) return ch;
        return c;
    }

    static string Signature(GenElement e)
    {
        static string R(double v, double step) => (Math.Round(v / step) * step).ToString("0.###", CultureInfo.InvariantCulture);
        return string.Join("|", e.Kind, e.Profile ?? "", R(e.LengthM, 0.005), e.Cuts.Count,
            R(e.SizeX, 0.005), R(e.SizeY, 0.005), R(e.SizeZ, 0.005), R(e.Radius, 0.001), R(e.AreaM2, 0.01), e.MaterialName ?? "");
    }
}
