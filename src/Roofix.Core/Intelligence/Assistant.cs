using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Roofix.Core.Engine;
using Roofix.Core.Generation;
using Roofix.Core.Model;
using Roofix.Core.Quantities;
using Roofix.Core.Settings;
using Roofix.Core.Structure;

namespace Roofix.Core.Intelligence;

/// <summary>Resultado da interpretação de um comando em português.</summary>
public sealed class ParsedCommand
{
    public List<string> Tools { get; } = new();
    public List<string> Settings { get; } = new();   // "Caminho=valor"
    public List<string> Understood { get; } = new();
    public bool All { get; set; }
    public bool Quantities { get; set; }
    public bool Validate { get; set; }
    public string Preset { get; set; }
    public bool IsEmpty => Tools.Count == 0 && Settings.Count == 0 && !All && !Quantities && !Validate && Preset == null;
    public string ToAction() => Settings.Count == 0 ? null : "set:" + string.Join(";", Settings);
}

/// <summary>Interpreta comandos curtos em português ("estrutura de aço leve com tesouras a cada 1,2 m e telha shingle").</summary>
public static class CommandParser
{
    static string Norm(string s)
    {
        var d = (s ?? "").ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var c in d) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    static bool Has(string t, params string[] words) => words.Any(w => Regex.IsMatch(t, @"(^|[^a-z])" + Regex.Escape(w)));

    static double? Number(string t, string after, string unitPattern = @"(m|cm|%)?")
    {
        var m = Regex.Match(t, "(?:" + after + @")[^0-9]{0,25}?(?<n>\d+(?:[.,]\d+)?)\s*(?<u>" + unitPattern + ")");
        if (!m.Success) return null;
        var v = double.Parse(m.Groups["n"].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
        if (m.Groups["u"].Value == "cm") v /= 100;
        return v;
    }

    static string Inv(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    public static ParsedCommand Parse(string text, Catalog.Catalog cat = null)
    {
        var c = new ParsedCommand();
        var t = Norm(text);
        if (string.IsNullOrWhiteSpace(t)) return c;
        void S(string path, string val, string what) { c.Settings.Add($"{path}={val}"); c.Understood.Add(what); }
        void T(string tool) { if (!c.Tools.Contains(tool)) { c.Tools.Add(tool); c.Understood.Add($"gerar {Engine.Tools.Get(tool)?.Label ?? tool}"); } }

        if (Has(t, "tudo", "completo", "cobertura completa", "todas as ferramentas")) { c.All = true; c.Understood.Add("gerar tudo"); }
        if (Has(t, "quantitativo", "orcamento", "custo", "lista de material", "romaneio")) { c.Quantities = true; c.Understood.Add("quantitativos"); }
        if (Has(t, "validar", "verificar tudo", "checklist", "conferir")) { c.Validate = true; c.Understood.Add("validação"); }

        // sistema estrutural
        if (Has(t, "aco leve", "lsf", "steel frame", "light steel")) S("Framing.System", "AcoLeve", "sistema: aço leve");
        else if (Has(t, "aco laminado", "estrutura de aco", "estrutura metalica", "trelica metalica", "cantoneira")) S("Framing.System", "AcoLaminado", "sistema: aço laminado");
        else if (Has(t, "misto", "mista")) S("Framing.System", "Misto", "sistema: misto");
        else if (Has(t, "madeira", "madeiramento")) S("Framing.System", "Madeira", "sistema: madeira");
        foreach (var tt in new[] { "howe", "pratt", "fink", "warren", "pendural" })
            if (Has(t, tt)) S("Framing.TrussType", char.ToUpper(tt[0]) + tt[1..], $"tesoura {tt}");
        var sp = Number(t, @"(tesouras?|trelicas?)\s*(a cada|cada|com espacamento de|espacadas? de|espacamento)");
        if (sp is > 0.3 and < 15) S("Framing.TrussSpacing", Inv(sp.Value), $"tesouras a cada {sp:0.##} m");
        var ps = Number(t, @"tercas?\s*(a cada|cada|com espacamento de|espacamento)");
        if (ps is > 0.2 and < 5) S("Framing.PurlinSpacing", Inv(ps.Value), $"terças a cada {ps:0.##} m");
        if (Has(t, "sem tesoura")) S("Framing.UseTrusses", "false", "sem tesouras");
        if (Has(t, "sem caibro")) S("Framing.RaftersEnabled", "false", "sem caibros");
        if (Has(t, "sem ripa")) S("Framing.BattensEnabled", "false", "sem ripas");
        var wind = Number(t, @"(vento|succao)", @"(kn/m2|kn/m²|kpa)?");
        if (wind is > 0 and < 5) S("Framing.WindSuction", Inv(wind.Value), $"sucção de vento {wind:0.##} kN/m²");

        // telhas
        string tile = null;
        if (Has(t, "romana")) tile = "Cerâmica Romana";
        else if (Has(t, "portuguesa")) tile = "Cerâmica Portuguesa";
        else if (Has(t, "francesa", "marselha")) tile = "Cerâmica Francesa (Marselha)";
        else if (Has(t, "colonial", "capa e canal")) tile = "Cerâmica Colonial (capa e canal)";
        else if (Has(t, "telha plan", " plan ")) tile = "Cerâmica Plan";
        else if (Has(t, "americana")) tile = "Cerâmica Americana";
        else if (Has(t, "ceramica")) tile = "Cerâmica Romana";
        else if (Has(t, "telha de concreto", "concreto")) tile = Has(t, "plana") ? "Concreto plana" : "Concreto duplo S";
        else if (Has(t, "fibrocimento", "eternit", "brasilit")) tile = Has(t, "8mm", "8 mm") ? "Fibrocimento ondulada 8 mm 3,66×1,10" : "Fibrocimento ondulada 6 mm 2,44×1,10";
        else if (Has(t, "sanduiche", "termoacustica")) tile = Has(t, "pu", "poliuretano") ? "Sanduíche trapezoidal PU 30 mm" : "Sanduíche trapezoidal EPS 30 mm";
        else if (Has(t, "tp25")) tile = "Metálica trapezoidal TP25 0,43 mm";
        else if (Has(t, "metalica ondulada", "zinco ondulad")) tile = "Metálica ondulada 0,43 mm";
        else if (Has(t, "trapezoidal", "telha metalica", "tp40", "zinco")) tile = "Metálica trapezoidal TP40 0,50 mm";
        else if (Has(t, "upvc", "pvc")) tile = Has(t, "colonial") ? "Termoacústica UPVC colonial" : "Termoacústica UPVC trapezoidal";
        else if (Has(t, "fibra de vidro", "prfv", "translucida")) tile = "Fibra de vidro ondulada (PRFV)";
        else if (Has(t, "polialuminio", "tetra pak", "reciclada")) tile = "Polialumínio ondulada";
        else if (Has(t, "policarbonato")) tile = Has(t, "compacto", "ondulad") ? "Policarbonato compacto ondulado" : "Policarbonato alveolar 10 mm";
        else if (Has(t, "shingle")) tile = "Shingle";
        if (tile != null && (cat == null || cat.Tiles.Any(x => x.Name == tile))) S("Covering.Tile", tile, $"telha {tile}");

        // geometria
        var slope = Number(t, @"(inclinacao|caimento|declividade)", @"(%|graus|°)?");
        if (slope != null)
        {
            var m = Regex.Match(t, @"(inclinacao|caimento|declividade)[^0-9]{0,25}?(\d+(?:[.,]\d+)?)\s*(graus|°)");
            var pct = m.Success ? Math.Tan(double.Parse(m.Groups[2].Value.Replace(',', '.'), CultureInfo.InvariantCulture) * Math.PI / 180) * 100 : slope.Value;
            if (Has(t, "calha")) S("Drainage.SlopePct", Inv(pct), $"caimento da calha {pct:0.##}%");
        }
        var ov = Number(t, "beira[il]s?", @"(m|cm)?");
        if (ov is >= 0 and < 3) S("Framing.Overhang", Inv(ov.Value), $"beiral {ov:0.##} m");

        // calhas / lados
        var sides = new List<string>();
        if (Has(t, "frente", "frontal")) sides.Add("Frente");
        if (Has(t, "fundos", "fundo", "traseira")) sides.Add("Fundos");
        if (Has(t, "esquerda")) sides.Add("Esquerda");
        if (Has(t, "direita")) sides.Add("Direita");
        if (Has(t, "calha", "calhas"))
        {
            T(Engine.Tools.Drenagem);
            if (sides.Count > 0 && Has(t, "so ", "somente", "apenas", "na ", "nos ", "no "))
                S("Drainage.Sides", string.Join("|", sides), "calhas em: " + string.Join(", ", sides));
            string gut = null;
            if (Has(t, "calha caixa", "platibanda")) gut = Has(t, "40") ? "Platibanda (caixa) galvanizada 40×25" : "Platibanda (caixa) galvanizada 30×20";
            else if (Has(t, "concreto", "alvenaria")) gut = "Concreto/alvenaria impermeabilizada 30×20";
            else if (Has(t, "moldura", "americana")) gut = "Moldura (americana) alumínio branca 13 cm";
            else if (Has(t, "trapezoidal")) gut = Has(t, "pvc") ? "Trapezoidal PVC 120 mm" : "Trapezoidal galvanizada 20×12";
            else if (Has(t, "semicircular", "meia cana", "meia-cana", "redonda")) gut = Has(t, "pvc") ? "Meia-cana PVC 125 mm" : Has(t, "cobre") ? "Meia-cana cobre 15 cm" : "Meia-cana galvanizada 15 cm";
            else if (Has(t, "pvc")) gut = "Meia-cana PVC 125 mm";
            else if (Has(t, "aluminio")) gut = "Retangular alumínio 15×10";
            else if (Has(t, "retangular", "quadrada")) gut = Has(t, "quadrada") ? "Quadrada galvanizada 12×12" : "Retangular galvanizada 15×10";
            if (gut != null && (cat == null || cat.Gutters.Any(x => x.Name == gut))) S("Drainage.Gutter", gut, $"calha {gut}");
        }
        var rain = Number(t, @"(chuva|intensidade)", @"(mm/h)?");
        if (rain is >= 50 and <= 400) { S("Drainage.RainIntensity", Inv(rain.Value), $"chuva {rain:0} mm/h"); S("FlatRoof.RainIntensity", Inv(rain.Value), ""); c.Understood.RemoveAt(c.Understood.Count - 1); }
        if (Has(t, "la de vidro")) S("Covering.Insulation", "Lã de vidro 50mm", "isolante lã de vidro");
        if (Has(t, "la de rocha")) S("Covering.Insulation", "Lã de rocha 50mm", "isolante lã de rocha");

        // ferramentas
        if (Has(t, "estrutura", "madeiramento", "tesoura", "trelica", "tercas")) T(Engine.Tools.Estrutura);
        if (Has(t, "telhamento", "telhas", "telha ", "manta")) T(Engine.Tools.Cobertura);
        if (Has(t, "cumeeira", "espigao")) T(Engine.Tools.Cumeeira);
        if (Has(t, "rufo", "condutor", "drenagem", "calha")) T(Engine.Tools.Drenagem);
        if (Has(t, "impermeabiliza", "laje")) T(Engine.Tools.Laje);
        if (Has(t, "platibanda")) T(Engine.Tools.Platibanda);
        if (Has(t, "lanternim")) T(Engine.Tools.Lanternim);
        if (Has(t, "ventilacao", "ventilar")) T(Engine.Tools.Ventilacao);
        if (Has(t, "telhado verde", "jardim", "vegetacao")) T(Engine.Tools.TelhadoVerde);
        if (Has(t, "invertida")) T(Engine.Tools.Invertida);

        foreach (var p in Presets.BuiltIn())
            if (t.Contains(Norm(p.Name))) { c.Preset = p.Name; c.Understood.Add($"modelo {p.Name}"); }
        c.Understood.RemoveAll(string.IsNullOrEmpty);
        return c;
    }
}

/// <summary>Sugestões de otimização baseadas em gerar alternativas e comparar custo/peso.</summary>
public static class Optimizer
{
    public sealed class Option
    {
        public string Title { get; set; }
        public string Action { get; set; }
        public double Cost { get; set; }
        public double MassKg { get; set; }
        public double MaxUtil { get; set; }
        public bool Valid { get; set; }
        public double SavingPct { get; set; }
    }

    static Option Evaluate(RoofModel m, CoverTemplate t, Catalog.Catalog cat, string title, string action)
    {
        var c = t.Clone();
        if (action != null && TemplateEditor.ApplyAction(c, action).Count > 0) return null;
        var r = FramingGenerator.Generate(m, c.Framing, cat);
        var tk = QuantityEngine.Build(r.Elements, r.Items, cat, c.General, m.TotalArea);
        var util = r.Elements.Where(e => !double.IsNaN(e.Utilization)).Select(e => e.Utilization).DefaultIfEmpty(0).Max();
        return new Option { Title = title, Action = action, Cost = tk.TotalCost, MassKg = r.Elements.Sum(e => e.MassKg), MaxUtil = util, Valid = !r.HasErrors && util <= 1.0 };
    }

    /// <summary>Gera alternativas de espaçamento, tipo de tesoura e sistema, retornando as melhores (válidas e mais baratas).</summary>
    public static List<Option> SuggestFraming(RoofModel m, CoverTemplate t, Catalog.Catalog cat, CancellationToken ct = default)
    {
        var res = new List<Option>();
        var baseOpt = Evaluate(m, t, cat, "Configuração atual", null);
        if (baseOpt == null) return res;
        res.Add(baseOpt);
        var f = t.Framing;
        var spacings = f.System switch
        {
            StructuralSystem.AcoLeve => new[] { 0.6, 0.8, 1.0, 1.2, 1.5 },
            StructuralSystem.AcoLaminado => new[] { 4.0, 5.0, 6.0, 7.5 },
            _ => new[] { 2.0, 2.5, 3.0, 3.5, 4.0 }
        };
        foreach (var s in spacings.Where(s => Math.Abs(s - f.TrussSpacing) > 1e-6))
        {
            ct.ThrowIfCancellationRequested();
            var o = Evaluate(m, t, cat, $"Tesouras a cada {s:0.##} m", $"set:Framing.TrussSpacing={s.ToString(CultureInfo.InvariantCulture)}");
            if (o != null) res.Add(o);
        }
        foreach (var tt in Enum.GetValues<TrussType>().Where(x => x != f.TrussType))
        {
            ct.ThrowIfCancellationRequested();
            var o = Evaluate(m, t, cat, $"Tesoura {tt}", $"set:Framing.TrussType={tt}");
            if (o != null) res.Add(o);
        }
        foreach (var sys in Enum.GetValues<StructuralSystem>().Where(x => x != f.System))
        {
            ct.ThrowIfCancellationRequested();
            var o = Evaluate(m, t, cat, $"Sistema {TemplateEditor.EnumLabel(sys)}", $"set:Framing.System={sys}");
            if (o != null) res.Add(o);
        }
        foreach (var o in res) o.SavingPct = baseOpt.Cost > 0 ? (baseOpt.Cost - o.Cost) / baseOpt.Cost * 100 : 0;
        return res.OrderByDescending(o => o.Valid).ThenBy(o => o.Cost).ToList();
    }

    /// <summary>Dicas rápidas sem regenerar (regras práticas).</summary>
    public static List<Issue> Hints(RoofModel m, CoverTemplate t, IReadOnlyList<GenResult> results)
    {
        var l = new List<Issue>();
        var fr = results.LastOrDefault(r => r.Tool == Engine.Tools.Estrutura);
        if (fr != null)
        {
            var utils = fr.Elements.Where(e => !double.IsNaN(e.Utilization)).GroupBy(e => e.Role).Select(g => (g.Key, Max: g.Max(e => e.Utilization))).ToList();
            foreach (var (role, max) in utils.Where(u => u.Max < 0.35))
                l.Add(Issue.Info("OTIM_FOLGA", $"{role}: utilização máxima {max * 100:0}% — perfil pode ser reduzido."));
        }
        if (t.Framing.System == StructuralSystem.Madeira && m.Planes.Any(p => !p.IsFlat))
        {
            var span = m.Footprint.Count > 0 ? Geometry.Poly2.OrientedBoxLong(m.Footprint[0]).Width : 0;
            if (span > 14) l.Add(Issue.Info("OTIM_VAO", $"Vão de {span:0.0} m em madeira: compare com aço laminado (ferramenta Sugerir)."));
        }
        if (results.Any(r => r.Tool == Engine.Tools.Drenagem && r.Summary.TryGetValue("Condutores", out var v) && v.StartsWith("1 ")))
            l.Add(Issue.Info("OTIM_CONDUTOR", "Apenas um condutor: prever ao menos dois para redundância em caso de entupimento."));
        return l;
    }
}

/// <summary>Memória de uso: lembra os últimos valores escolhidos por campo (sugestões no editor).</summary>
public sealed class UsageMemory
{
    public Dictionary<string, List<string>> Values { get; set; } = new();
    public Dictionary<string, int> ToolCount { get; set; } = new();

    public void Record(string path, string value)
    {
        if (string.IsNullOrEmpty(path) || value == null) return;
        if (!Values.TryGetValue(path, out var l)) Values[path] = l = new();
        l.Remove(value); l.Insert(0, value);
        if (l.Count > 8) l.RemoveAt(l.Count - 1);
    }

    public void RecordTool(string tool) => ToolCount[tool] = (ToolCount.TryGetValue(tool, out var n) ? n : 0) + 1;
    public IReadOnlyList<string> Recent(string path) => Values.TryGetValue(path, out var l) ? l : (IReadOnlyList<string>)Array.Empty<string>();
    public IEnumerable<string> FavoriteTools(int n) => ToolCount.OrderByDescending(k => k.Value).Take(n).Select(k => k.Key);

    public static UsageMemory Load(string file)
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize<UsageMemory>(File.ReadAllText(file)) ?? new() : new(); }
        catch { return new(); }
    }

    public void Save(string file)
    {
        try { Directory.CreateDirectory(Path.GetDirectoryName(file)!); File.WriteAllText(file, JsonSerializer.Serialize(this)); } catch { /* não crítico */ }
    }
}
