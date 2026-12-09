using Roofix.Core.Catalog;
using Roofix.Core.Covering;
using Roofix.Core.Drainage;
using Roofix.Core.FlatRoof;
using Roofix.Core.Generation;
using Roofix.Core.Geometry;
using Roofix.Core.Model;
using Roofix.Core.Openings;
using Roofix.Core.Settings;
using Roofix.Core.Special;
using Roofix.Core.Structure;

namespace Roofix.Core.Engine;

/// <summary>Entrada pedida ao usuário. Aguas/Bordas: cliques nas faces/bordas do telhado (nenhum clique = todas).</summary>
public enum InputKind { Nenhuma, Pontos, Ponto, Caminho, Aguas, Bordas }

/// <summary>Descrição de uma ferramenta de geração (para faixa de opções, painel e assistente).</summary>
public sealed class ToolInfo
{
    public string Id { get; init; }
    public string Label { get; init; }
    public string Panel { get; init; }
    public string SettingsName { get; init; }
    public InputKind Input { get; init; }
    public string Description { get; init; }
    public string Prompt { get; init; }
    /// <summary>Ferramentas de lote único por telhado (regenerar substitui); demais acumulam (ex.: passagens).</summary>
    public bool SingleLot { get; init; } = true;
    public bool ForFlat { get; init; } = true;
    public bool ForSloped { get; init; } = true;
}

public sealed class ToolInput
{
    public List<Vec3> Points { get; set; } = new();
    /// <summary>Calhas: pontos indicados para os condutores (na calha, no beiral ou na parede). Vazio = posição automática.</summary>
    public List<Vec3> Downpipes { get; set; } = new();
    /// <summary>Cota de apoio (caixa d'água) em metros absolutos.</summary>
    public double BaseZ { get; set; } = double.NaN;
    /// <summary>Linhas de apoio extras (pares de pontos), ex.: tesouras existentes.</summary>
    public List<Vec2> SupportLines { get; set; } = new();
    public List<int> Planes { get; set; } = new();
}

public static class Tools
{
    public const string Cobertura = "Cobertura", Cumeeira = "Cumeeira", Estrutura = "Estrutura", Drenagem = "Drenagem", Laje = "Laje",
        Platibanda = "Platibanda", Lanternim = "Lanternim", Ventilacao = "Ventilação", TelhadoVerde = "Telhado verde", Invertida = "Cobertura invertida";

    public static readonly IReadOnlyList<ToolInfo> All = new List<ToolInfo>
    {
        new() { Id = Cobertura, Label = "Telhas", Panel = "Telhado", SettingsName = nameof(CoverTemplate.Covering), ForFlat = false, Input = InputKind.Aguas, SingleLot = false,
            Prompt = "Clique nas águas que recebem telha (ESC sem clicar = todas as águas).",
            Description = "Telhas do catálogo nas águas escolhidas: em 3D (fiadas com o perfil real da telha, sobreposição e recortes) ou como textura aplicada à face. Inclinação mínima e quantitativos conforme o fabricante." },
        new() { Id = Cumeeira, Label = "Cumeeira", Panel = "Telhado", SettingsName = nameof(CoverTemplate.Ridge), ForFlat = false,
            Description = "Peças de cumeeira e espigão em 3D, com o perfil adequado à telha, sobreposição, arremates de ponta e emboço opcional." },
        new() { Id = Estrutura, Label = "Madeiramento / ferragem", Panel = "Estrutura", SettingsName = nameof(CoverTemplate.Framing), ForFlat = false,
            Description = "Escolha as peças (tesouras, terças, caibros, ripas, cumeeira, espigões, frechais, contraventamento). Cada peça é dimensionada (NBR 7190 / NBR 8800 / NBR 14762), recebe marca própria e vira uma família do Revit." },
        new() { Id = Drenagem, Label = "Calhas", Panel = "Calhas", SettingsName = nameof(CoverTemplate.Drainage), ForFlat = false, Input = InputKind.Bordas, SingleLot = false,
            Prompt = "Clique nas bordas do telhado que recebem calha (ESC sem clicar = todos os beirais).",
            Description = "Calhas suspensas (meia-cana, retangular, moldura, trapezoidal), de platibanda com contrarufo ou de alvenaria, com caimento, cabeceiras, bocais e suportes. Condutores redondos ou retangulares onde você clicar, com joelhos, curvas, luvas, braçadeiras e caixa de areia. Dimensionamento pela NBR 10844." },
        new() { Id = Laje, Label = "Laje impermeabilizada", Panel = "Laje", SettingsName = nameof(CoverTemplate.FlatRoof), ForSloped = false,
            Description = "Caimento, ralos, regularização e juntas; acrescenta impermeabilização e proteção às camadas do tipo da laje." },
        new() { Id = Platibanda, Label = "Platibanda", Panel = "Laje", SettingsName = nameof(CoverTemplate.Parapet),
            Description = "Paredes de platibanda no contorno, rufo de topo e contrarrufo." },
        new() { Id = Lanternim, Label = "Lanternim", Panel = "Telhado", SettingsName = nameof(CoverTemplate.Lantern), ForFlat = false,
            Description = "Lanternim sobre a cumeeira principal com venezianas e chapéu." },
        new() { Id = Ventilacao, Label = "Ventilação", Panel = "Telhado", SettingsName = nameof(CoverTemplate.Ventilation), ForFlat = false,
            Description = "Dimensiona a ventilação do ático (telhas de ventilação e grelhas de beiral)." },
        new() { Id = TelhadoVerde, Label = "Telhado verde", Panel = "Laje", SettingsName = nameof(CoverTemplate.GreenRoof),
            Description = "Acrescenta as camadas de telhado verde ao tipo da laje/telhado e verifica a carga saturada." },
        new() { Id = Invertida, Label = "Cobertura invertida", Panel = "Laje", SettingsName = nameof(CoverTemplate.InvertedRoof), ForSloped = false,
            Description = "Acrescenta isolante e lastro ao tipo da laje e verifica a flutuação." },
    };

    public static ToolInfo Get(string id) => All.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Orquestra as ferramentas: entradas, dependências (cargas, aberturas, cota de forro) e a geração completa.</summary>
public static class RoofixEngine
{
    /// <summary>Cota do forro a partir da estrutura gerada (face inferior do banzo inferior ou frechal).</summary>
    public static double CeilingZFrom(GenResult framing, Catalog.Catalog cat)
    {
        if (framing == null) return double.NaN;
        double Bottom(GenElement e)
        {
            var d = cat.Profile(e.Profile)?.Depth ?? 0;
            return Math.Min(e.Start.Z, e.End.Z) - d / 2;
        }
        var bc = framing.Elements.Where(e => e.Role == Role.BanzoInferior).ToList();
        if (bc.Count > 0) return bc.Min(Bottom);
        var fr = framing.Elements.Where(e => e.Role == Role.Frechal).ToList();
        if (fr.Count > 0) return fr.Min(Bottom);
        return double.NaN;
    }

    /// <summary>Acrescenta ao modelo aberturas de outros lotes (para a estrutura contornar).</summary>
    public static void ApplyOpenings(RoofModel m, IEnumerable<PlaneOpening> openings)
    {
        foreach (var o in openings ?? Enumerable.Empty<PlaneOpening>())
        {
            if (o?.LocalPolygon == null || o.LocalPolygon.Count < 3 || m.Plane(o.PlaneId) == null) continue;
            var c = Poly2.Centroid(o.LocalPolygon);
            if (m.Openings.Any(x => x.PlaneId == o.PlaneId && Poly2.Centroid(x.LocalPolygon).DistanceTo(c) < 0.01)) continue;
            m.Openings.Add(o);
        }
    }

    public static GenResult Run(string toolId, RoofModel m, CoverTemplate t, Catalog.Catalog cat, ToolInput input = null, GenResult framingForCeiling = null)
    {
        input ??= new ToolInput();
        var info = Tools.Get(toolId);
        if (info == null) { var r0 = new GenResult { Tool = toolId }; r0.Issues.Add(Issue.Error("FERRAMENTA", $"Ferramenta '{toolId}' desconhecida.")); return r0; }
        if (m == null || m.Planes.Count == 0)
        {
            var r0 = new GenResult { Tool = info.Id };
            r0.Issues.Add(Issue.Error("SEM_TELHADO", "Nenhuma face de telhado válida foi encontrada.", "Selecione um telhado ou piso com faces superiores planas."));
            return r0;
        }
        if ((info.Input is InputKind.Ponto or InputKind.Pontos or InputKind.Caminho) && (input.Points == null || input.Points.Count == 0))
        {
            var r0 = new GenResult { Tool = info.Id, RoofKey = m.RoofKey };
            r0.Issues.Add(Issue.Error("SEM_PONTOS", "Esta ferramenta precisa de pontos indicados no modelo.", info.Prompt));
            return r0;
        }
        t.Sync();
        GenResult r;
        try
        {
            r = info.Id switch
            {
                Tools.Estrutura => FramingGenerator.Generate(m, t.Framing, cat),
                Tools.Cobertura => CoveringGenerator.Generate(m, t.Covering, cat, input.Points),
                Tools.Cumeeira => RidgeGenerator.Generate(m, t.Ridge, t.Covering, cat),
                Tools.Drenagem => DrainageGenerator.Generate(m, t.Drainage, cat, input.Points, input.Downpipes),
                Tools.Laje => FlatRoofGenerator.Generate(m, t.FlatRoof, cat),
                Tools.Platibanda => ParapetGenerator.Generate(m, t.Parapet),
                Tools.Lanternim => OpeningsGenerator.Lantern(m, t.Lantern),
                Tools.Ventilacao => OpeningsGenerator.Ventilation(m, t.Ventilation),
                Tools.TelhadoVerde => SpecialRoofGenerator.GreenRoof(m, t.GreenRoof, cat),
                Tools.Invertida => SpecialRoofGenerator.InvertedRoof(m, t.InvertedRoof, cat),
                _ => new GenResult { Tool = info.Id }
            };
        }
        catch (Exception ex)
        {
            r = new GenResult { Tool = info.Id, RoofKey = m.RoofKey };
            r.Issues.Add(Issue.Error("FALHA_INTERNA", $"Falha ao gerar {info.Label}: {ex.Message}", "Tente com outras configurações e informe o suporte se persistir."));
        }
        r.Tool ??= info.Id;
        r.RoofKey ??= m.RoofKey;
        foreach (var e in r.Elements) e.Data["Ferramenta"] = info.Id;
        return r;
    }

    /// <summary>Ordem de dependência: aberturas e cargas antes da estrutura; estrutura antes das telhas; telhas antes da cumeeira e das calhas.</summary>
    public static readonly string[] Order = { Tools.Lanternim, Tools.TelhadoVerde, Tools.Invertida, Tools.Estrutura, Tools.Cobertura, Tools.Cumeeira,
        Tools.Drenagem, Tools.Laje, Tools.Platibanda, Tools.Ventilacao };

    /// <summary>Lista padrão de ferramentas para "Gerar tudo" conforme o tipo de telhado.</summary>
    public static List<string> DefaultSet(RoofModel m)
    {
        var l = new List<string>();
        bool sloped = m.Planes.Any(p => !p.IsFlat);
        bool flat = m.Planes.Any(p => p.IsFlat);
        if (sloped) { l.Add(Tools.Estrutura); l.Add(Tools.Cobertura); l.Add(Tools.Cumeeira); l.Add(Tools.Drenagem); }
        if (flat) l.Add(Tools.Laje);
        return l;
    }

    /// <summary>
    /// Gera um conjunto de ferramentas respeitando dependências: cargas de equipamentos/camadas entram na estrutura,
    /// aberturas são contornadas, e o forro usa a cota real do banzo inferior.
    /// </summary>
    public static List<GenResult> RunSet(RoofModel m, CoverTemplate t, Catalog.Catalog cat, IEnumerable<string> toolIds,
        IEnumerable<GenResult> existing = null, IProgress<(int, string)> progress = null, CancellationToken ct = default)
    {
        var ids = toolIds.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var order = Order;
        ids = ids.OrderBy(i => { var k = Array.IndexOf(order, Tools.Get(i)?.Id ?? i); return k < 0 ? 99 : k; }).ToList();
        var prev = (existing ?? Enumerable.Empty<GenResult>()).ToList();
        var res = new List<GenResult>();
        int step = 0;
        foreach (var id in ids)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report((step * 100 / Math.Max(1, ids.Count), Tools.Get(id)?.Label ?? id));
            step++;
            var ctx = prev.Where(p => !string.Equals(p.Tool, id, StringComparison.OrdinalIgnoreCase)).Concat(res).ToList();
            // aberturas existentes valem para todas as ferramentas (estrutura, telhamento, calhas, FV…)
            ApplyOpenings(m, ctx.SelectMany(x => x.PlaneOpenings));
            if (id == Tools.Estrutura)
            {
                t.Framing.ExtraLoadByPlane = ctx.SelectMany(x => x.ExtraLoads).GroupBy(k => k.Key).ToDictionary(g => g.Key, g => g.Sum(x => x.Value));
            }
            var framing = ctx.LastOrDefault(x => x.Tool == Tools.Estrutura);
            var r = Run(id, m, t, cat, null, framing);
            res.Add(r);
        }
        progress?.Report((100, "Concluído"));
        return res;
    }

    /// <summary>
    /// Seleção que sobra para um lote de águas/bordas quando um lote novo da mesma ferramenta passa a cobrir parte dela
    /// (ex.: telha 3D em duas águas e depois outra telha em uma delas). Pontos vazios em um lote significam "todas".
    /// </summary>
    /// <returns>Changed = a seleção antiga perdeu itens; Empty = não sobrou nada (o lote antigo deve ser excluído); Points = nova seleção explícita.</returns>
    public static (bool Changed, bool Empty, List<Vec3> Points) Remaining(string toolId, RoofModel m, CoverTemplate oldT, IReadOnlyList<Vec3> oldPts, IReadOnlyList<Vec3> newPts, CoverTemplate newT)
    {
        switch (toolId)
        {
            case Tools.Cobertura:
            {
                var olds = CoveringGenerator.SelectedPlanes(m, oldPts);
                var news = CoveringGenerator.SelectedPlanes(m, newPts).Select(p => p.Id).ToHashSet();
                var rest = olds.Where(p => !news.Contains(p.Id)).ToList();
                if (rest.Count == olds.Count) return (false, false, oldPts?.ToList() ?? new());
                if (rest.Count == 0) return (true, true, new());
                return (true, false, rest.Select(PointOn).ToList());
            }
            case Tools.Drenagem:
            {
                var ignore = new List<Issue>();
                var olds = DrainageGenerator.SelectedEdges(m, oldT.Drainage, oldPts, ignore);
                var news = DrainageGenerator.SelectedEdges(m, newT.Drainage, newPts, ignore).ToHashSet();
                var rest = olds.Where(e => !news.Contains(e)).ToList();
                if (rest.Count == olds.Count) return (false, false, oldPts?.ToList() ?? new());
                if (rest.Count == 0) return (true, true, new());
                return (true, false, rest.Select(e => (e.A + e.B) * 0.5).ToList());
            }
            default: return (false, false, oldPts?.ToList() ?? new());
        }
    }

    /// <summary>Ponto sobre a água (dentro do contorno), usado para registrar a seleção.</summary>
    public static Vec3 PointOn(RoofPlane p)
    {
        var poly = p.Local;
        var c = Poly2.Centroid(poly);
        if (!Poly2.Contains(poly, c, 0) || Poly2.DistanceToBoundary(poly, c) < 0.05) c = Poly2.NearestInside(poly, c, 0.2);
        return p.Frame.ToWorld(c, 0);
    }
}
