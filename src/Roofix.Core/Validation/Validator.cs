using System.Globalization;
using Roofix.Core.Generation;
using Roofix.Core.Geometry;
using Roofix.Core.Model;
using Roofix.Core.Quantities;
using Roofix.Core.Settings;

namespace Roofix.Core.Validation;

public sealed class ChecklistItem
{
    public string Text { get; set; }
    public bool Done { get; set; }
    public bool Automatic { get; set; }
    public string Hint { get; set; }
}

public sealed class DiffLine
{
    public string Item { get; set; }
    public string Unit { get; set; }
    public double Before { get; set; }
    public double After { get; set; }
    public double Delta => After - Before;
    public double DeltaPct => Math.Abs(Before) < 1e-9 ? (Math.Abs(After) < 1e-9 ? 0 : 100) : Delta / Before * 100;
}

/// <summary>Validação do conjunto gerado, regras do escritório, checklist e comparação entre versões.</summary>
public static class Validator
{
    /// <summary>Métricas disponíveis para as regras do escritório.</summary>
    public static Dictionary<string, double> Metrics(RoofModel m, IReadOnlyList<GenResult> results, Takeoff t)
    {
        var d = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var sloped = m.Planes.Where(p => !p.IsFlat).ToList();
        d["Inclinacao"] = sloped.Count > 0 ? sloped.Min(p => p.SlopePercent) : 0;
        d["InclinacaoMax"] = sloped.Count > 0 ? sloped.Max(p => p.SlopePercent) : 0;
        d["Area"] = m.TotalArea;
        d["AreaProjetada"] = m.ProjectedArea;
        d["Aguas"] = m.WaterCount;
        d["AlturaCumeeira"] = m.MaxZ - m.MinZ;
        d["AlturaTotal"] = m.MaxZ - m.GroundElevation;
        d["Beiral"] = Analysis.RoofAnalyzer.EstimateOverhang(m) ?? 0;
        var util = results.SelectMany(r => r.Elements).Where(e => !double.IsNaN(e.Utilization)).Select(e => e.Utilization).DefaultIfEmpty(0).Max();
        d["Utilizacao"] = util * 100;
        if (t != null)
        {
            d["AcoKgM2"] = t.RoofArea > 0 ? t.SteelKg / t.RoofArea : 0;
            d["MadeiraDm3M2"] = t.RoofArea > 0 ? t.WoodM3 * 1000 / t.RoofArea : 0;
            d["CustoM2"] = t.RoofArea > 0 ? t.TotalCost / t.RoofArea : 0;
            d["Custo"] = t.TotalCost;
            d["Dias"] = t.Days;
        }
        d["Condutores"] = results.SelectMany(r => r.Elements).Count(e => e.Role == "Condutor");
        d["Tesouras"] = results.SelectMany(r => r.Trusses).Count();
        return d;
    }

    public static List<Issue> Run(RoofModel m, IReadOnlyList<GenResult> results, CoverTemplate tpl, Catalog.Catalog cat, Takeoff takeoff = null, string officeRules = null)
    {
        var issues = new List<Issue>();
        var tools = new HashSet<string>(results.Select(r => r.Tool ?? ""), StringComparer.OrdinalIgnoreCase);
        var all = results.SelectMany(r => r.Elements).ToList();
        var tile = cat.Tile(tpl.Covering.Tile);

        // 1. inclinação × telha
        foreach (var p in m.Planes.Where(p => !p.IsFlat))
        {
            if (tile != null && p.SlopePercent < tile.MinSlopePct - 0.5)
                issues.Add(Issue.Error("VAL_INCLINACAO", $"Água {p.Id}: {p.SlopePercent:0}% abaixo do mínimo da telha {tile.Name} ({tile.MinSlopePct:0}%).", "Aumente a inclinação ou troque a telha."));
            if (tile != null && p.SlopePercent > tile.MaxSlopePct + 0.5)
                issues.Add(Issue.Warn("VAL_INCLINACAO_MAX", $"Água {p.Id}: {p.SlopePercent:0}% acima do máximo da telha ({tile.MaxSlopePct:0}%): exige fixação de todas as peças."));
        }
        // 2. peças reprovadas
        var over = all.Where(e => !double.IsNaN(e.Utilization) && e.Utilization > 1.0).ToList();
        if (over.Count > 0)
            issues.Add(new Issue(IssueLevel.Erro, "VAL_UTILIZACAO", $"{over.Count} peça(s) com utilização acima de 100% (máx. {over.Max(e => e.Utilization) * 100:0}%).", "Abra a ferramenta Estrutura e aplique as correções sugeridas.") { ElementKeys = over.Select(e => e.Key).ToList() });
        var near = all.Count(e => !double.IsNaN(e.Utilization) && e.Utilization > 0.95 && e.Utilization <= 1.0);
        if (near > 0) issues.Add(Issue.Info("VAL_UTILIZACAO_LIMITE", $"{near} peça(s) entre 95% e 100% de utilização."));
        // 3. completude
        bool sloped = m.Planes.Any(p => !p.IsFlat);
        if (sloped && !tools.Contains("Estrutura")) issues.Add(Issue.Warn("VAL_SEM_ESTRUTURA", "Telhado inclinado sem estrutura gerada."));
        if (sloped && !tools.Contains("Cobertura")) issues.Add(Issue.Warn("VAL_SEM_TELHAMENTO", "Telhamento (telhas, cumeeiras, camadas) não gerado."));
        if (m.EdgesOf(EdgeType.Beiral).Any() && !tools.Contains("Drenagem")) issues.Add(Issue.Warn("VAL_SEM_CALHAS", "Há beirais e nenhuma drenagem gerada (calhas/rufos)."));
        if (m.Planes.Any(p => p.IsFlat) && !tools.Contains("Laje")) issues.Add(Issue.Warn("VAL_SEM_IMPERM", "Laje plana sem impermeabilização/caimento gerados."));
        if (sloped && !tools.Contains("Ventilação"))
            issues.Add(Issue.Info("VAL_VENTILACAO", "Ático sem ventilação dimensionada.", "Use Cobertura › Ventilação."));
        // 4. conflitos simples
        var openings = results.SelectMany(r => r.Openings).ToList();
        var downs = all.Where(e => e.Role == "Condutor").ToList();
        foreach (var d in downs)
            foreach (var o in openings)
                if (o.PlanPolygon.Count >= 3 && Poly2.DistanceToBoundary(o.PlanPolygon, d.Start.XY) < 0.1)
                    issues.Add(Issue.Warn("VAL_CONDUTOR_ABERTURA", $"Condutor {d.Mark} junto à abertura {o.Key}."));
        // 5. cargas extras não consideradas
        var extra = results.SelectMany(r => r.ExtraLoads).GroupBy(k => k.Key).ToDictionary(g => g.Key, g => g.Sum(x => x.Value));
        foreach (var kv in extra)
        {
            tpl.Framing.ExtraLoadByPlane.TryGetValue(kv.Key, out var cons);
            if (kv.Value > cons + 0.05 && tools.Contains("Estrutura"))
                issues.Add(Issue.Warn("VAL_CARGA_EXTRA", $"Água {kv.Key}: carga de equipamentos/camadas {kv.Value:0.00} kN/m² não considerada na estrutura.", "Regenere a estrutura (o Roofix inclui a carga automaticamente)."));
        }
        // 6. normas e boas práticas (telhado cerâmico, beiral, subcobertura, ventilação, calhas e condutores)
        issues.AddRange(Practices(m, results, tpl, cat, tools));
        // 7. regras do escritório
        if (!string.IsNullOrWhiteSpace(officeRules)) issues.AddRange(EvaluateRules(officeRules, Metrics(m, results, takeoff)));
        return issues;
    }

    /// <summary>
    /// Verificações de norma e de boa prática:
    /// telha cerâmica com inclinação mínima de 30% (fabricantes/NBR 15310), beiral de pelo menos 50 cm protegendo as fachadas,
    /// subcobertura em telhados cerâmicos, ventilação do ático com manta não respirável, calha com caimento mínimo de 0,5%
    /// e condutor vertical com diâmetro mínimo de 70 mm (NBR 10844).
    /// </summary>
    public static List<Issue> Practices(RoofModel m, IReadOnlyList<GenResult> results, CoverTemplate tpl, Catalog.Catalog cat, ISet<string> tools)
    {
        var l = new List<Issue>();
        bool sloped = m.Planes.Any(p => !p.IsFlat);
        if (!sloped) return l;
        var tile = cat.Tile(tpl.Covering.Tile);
        bool ceramic = tile != null && tile.Family is Catalog.TileFamily.Ceramica or Catalog.TileFamily.Concreto;
        var minSlope = m.Planes.Where(p => !p.IsFlat).Min(p => p.SlopePercent);
        if (ceramic && minSlope < 30 - 0.5 && tile.MinSlopePct < 30)
            l.Add(Issue.Warn("NORMA_CERAMICA_30", $"Telha {tile.Name} com {minSlope:0}% de inclinação: o usual para telhas cerâmicas e de concreto é no mínimo 30%.",
                "Confira o mínimo do fabricante; abaixo dele, use subcobertura e aumente o recobrimento."));
        // beiral
        bool hasEave = m.EdgesOf(EdgeType.Beiral).Any();
        var ov = tpl.Framing.Overhang;
        if (hasEave && ov < 0.50 - 1e-6)
            l.Add(Issue.Warn("NORMA_BEIRAL_50", $"Beiral de {ov * 100:0} cm: abaixo de 50 cm as fachadas ficam pouco protegidas da chuva.",
                tools.Contains("Drenagem") ? "Mantenha a calha e use pingadeira." : "Aumente o beiral ou preveja calha e pingadeira.", "set:Framing.Overhang=0.6"));
        // subcobertura
        if (ceramic && string.IsNullOrWhiteSpace(tpl.Covering.Underlay))
            l.Add(Issue.Info("NORMA_SUBCOBERTURA", "Telhado cerâmico sem subcobertura: com vento e chuva forte a água pode passar entre as telhas.",
                "Use manta de subcobertura sobre os caibros com contrarripa (Telhas › Subcobertura)."));
        // ventilação do ático
        var und = tpl.Covering.Underlay ?? "";
        if (!tools.Contains("Ventilação") && und.Contains("aluminizada", StringComparison.OrdinalIgnoreCase))
            l.Add(Issue.Warn("NORMA_VENTILACAO", "Manta aluminizada (não respirável) sem ventilação do ático dimensionada: risco de condensação sob a manta.",
                "Use Telhado › Ventilação: entrada de ar no beiral e saída na cumeeira (ventilação cruzada)."));
        // calhas e condutores (NBR 10844)
        if (tools.Contains("Drenagem"))
        {
            if (tpl.Drainage.SlopePct < 0.5 - 1e-9)
                l.Add(Issue.Warn("NORMA_CALHA_CAIMENTO", $"Calha com {tpl.Drainage.SlopePct:0.0#}% de caimento: a NBR 10844 pede no mínimo 0,5%.", null, "set:Drainage.SlopePct=0.5"));
            var dp = cat.Downpipe(tpl.Drainage.Downpipe);
            if (dp != null && (dp.IsRound ? dp.DiameterM : Math.Min(dp.DiameterM, dp.DepthM)) < 0.070 - 1e-6 && dp.SectionCm2 < Math.PI * 3.5 * 3.5)
                l.Add(Issue.Error("NORMA_CONDUTOR_70", $"{dp.Name}: a NBR 10844 pede condutor vertical com diâmetro interno mínimo de 70 mm.", "Escolha um condutor de Ø75 mm ou maior."));
        }
        return l;
    }

    /// <summary>
    /// Regras no formato: <c>Métrica operador valor [: Nível [: mensagem]]</c>, uma por linha. Ex.:
    /// <c>Inclinacao &gt;= 30 : Erro : Inclinação mínima do escritório é 30%</c>. Linhas iniciadas por # são comentários.
    /// A regra exige que a condição seja verdadeira; se falhar, gera o alerta.
    /// </summary>
    public static List<Issue> EvaluateRules(string rules, Dictionary<string, double> metrics)
    {
        var res = new List<Issue>();
        int ln = 0;
        foreach (var raw in rules.Split('\n'))
        {
            ln++;
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var parts = line.Split(':', 3);
            var cond = parts[0].Trim();
            var level = parts.Length > 1 ? parts[1].Trim().ToLowerInvariant() : "atenção";
            var msg = parts.Length > 2 ? parts[2].Trim() : null;
            string op = null;
            foreach (var o in new[] { ">=", "<=", "!=", "==", ">", "<", "=" })
                if (cond.Contains(o)) { op = o; break; }
            if (op == null) { res.Add(Issue.Warn("REGRA_INVALIDA", $"Regra {ln}: operador não encontrado.")); continue; }
            var idx = cond.IndexOf(op, StringComparison.Ordinal);
            var name = cond[..idx].Trim();
            var valTxt = cond[(idx + op.Length)..].Trim().Replace(',', '.');
            if (!metrics.TryGetValue(name, out var v)) { res.Add(Issue.Warn("REGRA_METRICA", $"Regra {ln}: métrica '{name}' desconhecida. Disponíveis: {string.Join(", ", metrics.Keys)}.")); continue; }
            if (!double.TryParse(valTxt, NumberStyles.Float, CultureInfo.InvariantCulture, out var x)) { res.Add(Issue.Warn("REGRA_VALOR", $"Regra {ln}: valor inválido.")); continue; }
            bool ok = op switch
            {
                ">=" => v >= x - 1e-9, "<=" => v <= x + 1e-9, ">" => v > x, "<" => v < x, "!=" => Math.Abs(v - x) > 1e-9, _ => Math.Abs(v - x) <= 1e-9
            };
            if (ok) continue;
            var text = msg ?? $"Regra do escritório não atendida: {cond} (atual {v:0.##}).";
            var lvl = level.StartsWith("e") ? IssueLevel.Erro : level.StartsWith("i") ? IssueLevel.Info : IssueLevel.Atencao;
            res.Add(new Issue(lvl, "REGRA_ESCRITORIO", text + (msg != null ? $" (atual {v:0.##})" : "")));
        }
        return res;
    }

    public static List<ChecklistItem> Checklist(string workType, RoofModel m, IReadOnlyList<GenResult> results)
    {
        var tools = new HashSet<string>(results.Select(r => r.Tool ?? ""), StringComparer.OrdinalIgnoreCase);
        var roles = new HashSet<string>(results.SelectMany(r => r.Elements).Select(e => e.Role ?? ""), StringComparer.OrdinalIgnoreCase);
        var errors = results.SelectMany(r => r.Issues).Count(i => i.Level == IssueLevel.Erro);
        bool sloped = m.Planes.Any(p => !p.IsFlat);
        var l = new List<ChecklistItem>();
        void A(string text, bool done, string hint = null) => l.Add(new ChecklistItem { Text = text, Done = done, Automatic = true, Hint = hint });
        void Mn(string text, string hint = null) => l.Add(new ChecklistItem { Text = text, Automatic = false, Hint = hint });
        if (sloped)
        {
            A("Estrutura gerada e verificada", tools.Contains("Estrutura"));
            A("Telhamento, cumeeiras e camadas", tools.Contains("Cobertura"));
            A("Calhas e condutores dimensionados", tools.Contains("Drenagem"));
            A("Rufos em empenas e encontros", roles.Contains("Rufo") || roles.Contains("Rufo de empena") || tools.Contains("Drenagem"));
            A("Ventilação do ático", tools.Contains("Ventilação"));
        }
        if (m.Planes.Any(p => p.IsFlat)) A("Laje com caimento, ralos e impermeabilização", tools.Contains("Laje"));
        A("Sem erros pendentes nas ferramentas", errors == 0, errors > 0 ? $"{errors} erro(s)" : null);
        var wt = (workType ?? "").ToLowerInvariant();
        if (wt.Contains("indust") || wt.Contains("galp") || wt.Contains("comerc"))
        {
            A("Contraventamento", roles.Contains(Role.Contraventamento));
            A("Iluminação/ventilação zenital", (tools.Contains("Lanternim") || m.Openings.Count > 0));
            Mn("Verificação de vento (NBR 6123) com projetista", "Informe a sucção em Estrutura › Cargas.");
            Mn("Plano de içamento aprovado");
        }
        else
        {
            Mn("Conferir encaixe com projeto de arquitetura (beirais, alturas)");
            Mn("Conferir passagens de instalações (exaustão, antenas, caixa d'água)");
        }
        Mn("Revisão do quantitativo e preços do catálogo");
        return l;
    }

    public static List<DiffLine> Compare(Takeoff before, Takeoff after)
    {
        var res = new List<DiffLine>();
        var a = before?.Lines.GroupBy(x => (x.Item, x.Unit)).ToDictionary(g => g.Key, g => g.Sum(x => x.Qty)) ?? new();
        var b = after?.Lines.GroupBy(x => (x.Item, x.Unit)).ToDictionary(g => g.Key, g => g.Sum(x => x.Qty)) ?? new();
        foreach (var k in a.Keys.Union(b.Keys))
        {
            a.TryGetValue(k, out var va); b.TryGetValue(k, out var vb);
            if (Math.Abs(va - vb) < 1e-6) continue;
            res.Add(new DiffLine { Item = k.Item, Unit = k.Unit, Before = va, After = vb });
        }
        res.Add(new DiffLine { Item = "CUSTO TOTAL", Unit = "R$", Before = before?.TotalCost ?? 0, After = after?.TotalCost ?? 0 });
        return res.OrderByDescending(d => Math.Abs(d.DeltaPct)).ToList();
    }
}
