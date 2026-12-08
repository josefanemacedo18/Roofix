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
        else if (Has(t, "francesa")) tile = "Cerâmica Francesa";
        else if (Has(t, "colonial")) tile = "Cerâmica Colonial";
        else if (Has(t, "ceramica")) tile = "Cerâmica Romana";
        else if (Has(t, "telha de concreto", "concreto")) tile = "Concreto";
        else if (Has(t, "fibrocimento", "eternit", "brasilit")) tile = Has(t, "8mm", "8 mm") ? "Fibrocimento ondulada 8mm 3,66x1,10" : "Fibrocimento ondulada 6mm 2,44x1,10";
        else if (Has(t, "sanduiche", "termoacustica")) tile = "Telha sanduíche PIR 30mm";
        else if (Has(t, "trapezoidal", "telha metalica", "tp40", "zinco")) tile = "Metálica trapezoidal TP40 0,50mm";
        else if (Has(t, "policarbonato")) tile = "Policarbonato alveolar 10mm";
        else if (Has(t, "shingle")) tile = "Shingle";
        if (tile != null && (cat == null || cat.Tiles.Any(x => x.Name == tile))) S("Covering.Tile", tile, $"telha {tile}");

        // geometria
        var slope = Number(t, @"(inclinacao|caimento|declividade)", @"(%|graus|°)?");
        if (slope != null)
        {
            var m = Regex.Match(t, @"(inclinacao|caimento|declividade)[^0-9]{0,25}?(\d+(?:[.,]\d+)?)\s*(graus|°)");
            var pct = m.Success ? Math.Tan(double.Parse(m.Groups[2].Value.Replace(',', '.'), CultureInfo.InvariantCulture) * Math.PI / 180) * 100 : slope.Value;
            if (Has(t, "calha")) S("Drainage.SlopePct", Inv(pct), $"caimento da calha {pct:0.##}%");
            else S("RoofGen.SlopePct", Inv(pct), $"inclinação {pct:0.#}%");
        }
        var ov = Number(t, "beira[il]s?", @"(m|cm)?");
        if (ov is >= 0 and < 3) S("Framing.Overhang", Inv(ov.Value), $"beiral {ov:0.##} m");
        if (Has(t, "uma agua", "meia agua")) S("RoofGen.Shape", "UmaAgua", "telhado uma água");
        else if (Has(t, "duas aguas")) S("RoofGen.Shape", "DuasAguas", "telhado duas águas");
        else if (Has(t, "quatro aguas", "4 aguas")) S("RoofGen.Shape", "QuatroAguas", "telhado quatro águas");
        else if (Has(t, "mansarda")) S("RoofGen.Shape", "Mansarda", "mansarda");
        else if (Has(t, "shed", "dente de serra")) S("RoofGen.Shape", "Shed", "shed");
        else if (Has(t, "curvo", "arco", "abobada")) S("RoofGen.Shape", "Curvo", "telhado curvo");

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
            if (Has(t, "pvc")) S("Drainage.Gutter", "Calha PVC 125mm", "calha de PVC");
            if (Has(t, "semicircular")) S("Drainage.Gutter", "Calha semicircular galvanizada 15cm", "calha semicircular");
            if (Has(t, "calha caixa", "platibanda")) S("Drainage.Gutter", "Calha caixa (platibanda) 30x20", "calha caixa");
        }
        var rain = Number(t, @"(chuva|intensidade)", @"(mm/h)?");
        if (rain is >= 50 and <= 400) { S("Drainage.RainIntensity", Inv(rain.Value), $"chuva {rain:0} mm/h"); S("FlatRoof.RainIntensity", Inv(rain.Value), ""); c.Understood.RemoveAt(c.Understood.Count - 1); }
        if (Has(t, "sem forro")) S("Covering.Ceiling", "", "sem forro");
        else if (Has(t, "forro de pvc", "forro pvc")) S("Covering.Ceiling", "Forro de PVC 8mm", "forro de PVC");
        else if (Has(t, "forro de gesso", "forro gesso")) S("Covering.Ceiling", "Forro de gesso 12,5mm", "forro de gesso");
        else if (Has(t, "lambri", "forro de madeira")) S("Covering.Ceiling", "Forro de madeira (lambri) 10mm", "forro de madeira");
        if (Has(t, "la de vidro")) S("Covering.Insulation", "Lã de vidro 50mm", "isolante lã de vidro");
        if (Has(t, "la de rocha")) S("Covering.Insulation", "Lã de rocha 50mm", "isolante lã de rocha");
        var spdaLevel = Regex.Match(t, @"(spda|para-?raios?)[^ivx]{0,20}nivel\s*(iv|iii|ii|i)\b");
        if (spdaLevel.Success) S("Spda.Level", spdaLevel.Groups[2].Value.ToUpperInvariant(), $"SPDA nível {spdaLevel.Groups[2].Value.ToUpperInvariant()}");

        // ferramentas
        if (Has(t, "estrutura", "madeiramento", "tesoura", "trelica", "tercas")) T(Engine.Tools.Estrutura);
        if (Has(t, "telhamento", "telhas", "telha ", "cumeeira", "forro", "manta")) T(Engine.Tools.Cobertura);
        if (Has(t, "rufo", "condutor", "drenagem", "testeira")) T(Engine.Tools.Drenagem);
        if (Has(t, "impermeabiliza", "laje")) T(Engine.Tools.Laje);
        if (Has(t, "platibanda")) T(Engine.Tools.Platibanda);
        if (Has(t, "lanternim")) T(Engine.Tools.Lanternim);
        if (Has(t, "ventilacao", "ventilar")) T(Engine.Tools.Ventilacao);
        if (Has(t, "linha de vida")) T(Engine.Tools.LinhaDeVida);
        if (Has(t, "guarda-corpo", "guarda corpo")) T(Engine.Tools.GuardaCorpo);
        if (Has(t, "solar", "fotovoltaic", "placas", "paineis", "modulos")) T(Engine.Tools.Fotovoltaico);
        if (Has(t, "spda", "para-raio", "pararaio", "para raio")) T(Engine.Tools.Spda);
        if (Has(t, "telhado verde", "jardim", "vegetacao")) T(Engine.Tools.TelhadoVerde);
        if (Has(t, "invertida")) T(Engine.Tools.Invertida);
        // ferramentas que pedem pontos
        if (Has(t, "claraboia", "domo")) T(Engine.Tools.Claraboia);
        if (Has(t, "chamine", "duto", "exaustor", "passagem")) T(Engine.Tools.Passagens);
        if (Has(t, "escada")) T(Engine.Tools.Escada);
        if (Has(t, "alcapao")) T(Engine.Tools.Alcapao);
        if (Has(t, "caixa d'agua", "caixa dagua", "reservatorio")) T(Engine.Tools.CaixaDagua);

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
