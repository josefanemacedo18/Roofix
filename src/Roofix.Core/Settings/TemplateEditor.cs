using System.Globalization;
using System.Reflection;

namespace Roofix.Core.Settings;

/// <summary>Leitura/escrita de configurações por caminho ("Framing.TrussSpacing") e aplicação de ações "set:".</summary>
public static class TemplateEditor
{
    public static PropertyInfo Find(CoverTemplate t, string path, out object owner)
    {
        owner = null;
        if (t == null || string.IsNullOrWhiteSpace(path)) return null;
        var parts = path.Trim().Split('.');
        if (parts.Length != 2) return null;
        var sp = typeof(CoverTemplate).GetProperty(parts[0], BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
        owner = sp?.GetValue(t);
        if (owner == null) return null;
        return owner.GetType().GetProperty(parts[1], BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
    }

    public static object Get(CoverTemplate t, string path) { var p = Find(t, path, out var o); return p?.GetValue(o); }

    /// <summary>Converte texto em valor do tipo (aceita vírgula ou ponto decimal, enums por nome e true/false/sim/não).</summary>
    public static bool TryConvert(string text, Type type, out object value)
    {
        value = null;
        text = text?.Trim() ?? "";
        if (type == typeof(string)) { value = text; return true; }
        if (type == typeof(double))
        {
            var t = text.Replace("%", "").Replace("m", "").Trim();
            if (double.TryParse(t.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) { value = d; return true; }
            if (t.Equals("NaN", StringComparison.OrdinalIgnoreCase)) { value = double.NaN; return true; }
            return false;
        }
        if (type == typeof(int))
        {
            if (double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) { value = (int)Math.Round(d); return true; }
            return false;
        }
        if (type == typeof(bool))
        {
            var l = text.ToLowerInvariant();
            if (l is "true" or "sim" or "1" or "s" or "ligado" or "ligar") { value = true; return true; }
            if (l is "false" or "não" or "nao" or "0" or "n" or "desligado" or "desligar") { value = false; return true; }
            return false;
        }
        if (type.IsEnum)
        {
            // aceita combinações "Frente|Fundos" para flags
            if (type.GetCustomAttribute<FlagsAttribute>() != null && text.Contains('|'))
            {
                long acc = 0;
                foreach (var part in text.Split('|'))
                {
                    if (!Enum.TryParse(type, part.Trim(), true, out var ev)) return false;
                    acc |= Convert.ToInt64(ev);
                }
                value = Enum.ToObject(type, acc); return true;
            }
            if (Enum.TryParse(type, text, true, out var e)) { value = e; return true; }
            return false;
        }
        return false;
    }

    public static bool Set(CoverTemplate t, string path, string text, out string error)
    {
        error = null;
        var p = Find(t, path, out var owner);
        if (p == null || !p.CanWrite) { error = $"Configuração '{path}' não existe."; return false; }
        if (!TryConvert(text, p.PropertyType, out var v)) { error = $"Valor '{text}' inválido para '{path}'."; return false; }
        var f = p.GetCustomAttribute<FieldAttribute>();
        if (f != null && v is double d && !double.IsNaN(d))
        {
            if (!double.IsNaN(f.Min) && d < f.Min) { error = $"{f.Label}: mínimo {f.Min}."; return false; }
            if (!double.IsNaN(f.Max) && d > f.Max) { error = $"{f.Label}: máximo {f.Max}."; return false; }
        }
        if (f != null && v is int i)
        {
            if (!double.IsNaN(f.Min) && i < f.Min) { error = $"{f.Label}: mínimo {f.Min}."; return false; }
            if (!double.IsNaN(f.Max) && i > f.Max) { error = $"{f.Label}: máximo {f.Max}."; return false; }
        }
        // trocar o sistema estrutural aplica os perfis padrão
        if (owner is FramingSettings fs && p.Name == nameof(FramingSettings.System) && v is StructuralSystem ss) fs.ApplySystemDefaults(ss);
        else p.SetValue(owner, v);
        if (path.StartsWith("Covering.Tile", StringComparison.OrdinalIgnoreCase) || path.StartsWith("Framing.Tile", StringComparison.OrdinalIgnoreCase))
        { t.Covering.Tile = (string)v; t.Framing.Tile = (string)v; }
        if (path.EndsWith(".Overhang", StringComparison.OrdinalIgnoreCase) && v is double ov)
        { t.Framing.Overhang = ov; t.Covering.Overhang = ov; t.Drainage.Overhang = ov; t.Ventilation.Overhang = ov; }
        return true;
    }

    /// <summary>Aplica uma ação "set:Caminho=valor;Caminho2=valor2". Retorna as mensagens de erro (vazio = ok).</summary>
    public static List<string> ApplyAction(CoverTemplate t, string action)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(action)) return errors;
        var a = action.Trim();
        if (a.StartsWith("set:", StringComparison.OrdinalIgnoreCase)) a = a[4..];
        foreach (var part in a.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0) { errors.Add($"Ação inválida: {part}"); continue; }
            if (!Set(t, part[..eq].Trim(), part[(eq + 1)..].Trim(), out var err)) errors.Add(err);
        }
        return errors;
    }

    /// <summary>Lista os campos editáveis de um objeto de configurações, ordenados.</summary>
    public static List<(PropertyInfo Prop, FieldAttribute Field)> Fields(Type settingsType) =>
        settingsType.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => (p, p.GetCustomAttribute<FieldAttribute>()))
            .Where(x => x.Item2 != null && x.p.CanWrite)
            .OrderBy(x => x.Item2.Order).ToList();

    /// <summary>Rótulo amigável de um valor de enum (separa palavras e acentua termos comuns).</summary>
    public static string EnumLabel(object v)
    {
        var s = v?.ToString() ?? "";
        var map = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["UmaAgua"] = "Uma água", ["DuasAguas"] = "Duas águas", ["QuatroAguas"] = "Quatro águas", ["AcoLeve"] = "Aço leve (LSF)",
            ["AcoLaminado"] = "Aço laminado", ["ChapaDentada"] = "Chapa de dentes estampados", ["TratamentoAutoclave"] = "Tratamento em autoclave",
            ["Galvanizacao"] = "Galvanização", ["Automatico"] = "Automático", ["BanzoInferior"] = "Banzo inferior da tesoura",
            ["FaceExternaDaParede"] = "Face externa da parede", ["ContornoDoBeiral"] = "Contorno do beiral", ["Chamine"] = "Chaminé",
            ["TuboAgua"] = "Tubo de água", ["ArCondicionado"] = "Ar-condicionado", ["Ventilacao"] = "Ventilação", ["Retrato"] = "Retrato", ["Paisagem"] = "Paisagem",
            ["Nenhuma"] = "Nenhuma", ["Pintura"] = "Pintura", ["Pregos"] = "Pregos", ["Parafusos"] = "Parafusos", ["Personalizado"] = "Personalizado",
            ["Curva45"] = "Curva 45°", ["Joelho60"] = "Joelho 60°", ["Joelho90"] = "Joelho 90° (trecho horizontal)",
            ["CurvaDeSaida"] = "Curva de saída (despeja afastado)", ["JoelhoParaCaixa"] = "Joelho 90° até a caixa de areia", ["CaixaDeAreia"] = "Direto na caixa de areia / ralo",
            ["Livre"] = "Livre (sem arremate)",
            ["DesenhoComHachuras"] = "Desenho 2D com hachuras (vista de desenho)", ["CorteDoModelo"] = "Corte do modelo 3D", ["ConformeEstrutura"] = "Conforme a estrutura",
        };
        if (map.TryGetValue(s, out var l)) return l;
        return System.Text.RegularExpressions.Regex.Replace(s, "(?<=[a-z])(?=[A-Z])", " ");
    }
}
