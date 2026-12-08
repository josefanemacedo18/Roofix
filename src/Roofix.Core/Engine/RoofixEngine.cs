using Roofix.Core.Catalog;
using Roofix.Core.Covering;
using Roofix.Core.Drainage;
using Roofix.Core.Equipment;
using Roofix.Core.FlatRoof;
using Roofix.Core.Generation;
using Roofix.Core.Geometry;
using Roofix.Core.Model;
using Roofix.Core.Openings;
using Roofix.Core.Safety;
using Roofix.Core.Settings;
using Roofix.Core.Special;
using Roofix.Core.Structure;

namespace Roofix.Core.Engine;

public enum InputKind { Nenhuma, Pontos, Ponto, Caminho }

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
    /// <summary>Cota de apoio (caixa d'água) em metros absolutos.</summary>
    public double BaseZ { get; set; } = double.NaN;
    /// <summary>Linhas de apoio extras (pares de pontos), ex.: tesouras existentes.</summary>
    public List<Vec2> SupportLines { get; set; } = new();
    public List<int> Planes { get; set; } = new();
}

public static class Tools
{
    public const string Estrutura = "Estrutura", Cobertura = "Cobertura", Drenagem = "Drenagem", Laje = "Laje", Platibanda = "Platibanda",
        Claraboia = "Claraboia", Lanternim = "Lanternim", Ventilacao = "Ventilação", Passagens = "Passagens",
        LinhaDeVida = "Linha de vida", Ancoragens = "Pontos de ancoragem", GuardaCorpo = "Guarda-corpo", Escada = "Escada marinheiro",
        Alcapao = "Alçapão", Passarela = "Passarela", Fotovoltaico = "Fotovoltaico", CaixaDagua = "Caixa d'água", ArCondicionado = "Ar-condicionado",
        Mastro = "Mastro", Spda = "SPDA", TelhadoVerde = "Telhado verde", Invertida = "Cobertura invertida";

    public static readonly IReadOnlyList<ToolInfo> All = new List<ToolInfo>
    {
        new() { Id = Estrutura, Label = "Estrutura", Panel = "Estrutura", SettingsName = nameof(CoverTemplate.Framing), ForFlat = false,
            Description = "Tesouras, terças, caibros, ripas, contraventamento e ligações em madeira, aço leve ou aço laminado, com verificação." },
        new() { Id = Cobertura, Label = "Telhamento", Panel = "Cobertura", SettingsName = nameof(CoverTemplate.Covering), ForFlat = false,
            Description = "Telhas, cumeeiras, espigões, subcobertura, isolantes e forro." },
        new() { Id = Drenagem, Label = "Calhas e rufos", Panel = "Cobertura", SettingsName = nameof(CoverTemplate.Drainage), ForFlat = false,
            Description = "Calhas dimensionadas (NBR 10844), condutores, suportes, rufos, testeiras e forro de beiral." },
        new() { Id = Laje, Label = "Laje impermeabilizada", Panel = "Laje", SettingsName = nameof(CoverTemplate.FlatRoof), ForSloped = false,
            Description = "Caimento, ralos, regularização, impermeabilização e proteção mecânica." },
        new() { Id = Platibanda, Label = "Platibanda", Panel = "Laje", SettingsName = nameof(CoverTemplate.Parapet),
            Description = "Paredes de platibanda no contorno, rufo de topo e contrarrufo." },
        new() { Id = Claraboia, Label = "Claraboia", Panel = "Aberturas", SettingsName = nameof(CoverTemplate.Skylight), Input = InputKind.Pontos, SingleLot = false,
            Prompt = "Clique nos pontos do telhado onde ficarão as claraboias (ESC para terminar).", Description = "Claraboias planas ou domos com caixilho, rufo e recorte." },
        new() { Id = Lanternim, Label = "Lanternim", Panel = "Aberturas", SettingsName = nameof(CoverTemplate.Lantern), ForFlat = false,
            Description = "Lanternim sobre a cumeeira principal com venezianas e chapéu." },
        new() { Id = Ventilacao, Label = "Ventilação", Panel = "Aberturas", SettingsName = nameof(CoverTemplate.Ventilation), ForFlat = false,
            Description = "Dimensiona a ventilação do ático (telhas de ventilação e grelhas de beiral)." },
        new() { Id = Passagens, Label = "Passagens", Panel = "Aberturas", SettingsName = nameof(CoverTemplate.Penetration), Input = InputKind.Pontos, SingleLot = false,
            Prompt = "Clique nos pontos das passagens (ESC para terminar).", Description = "Chaminés, dutos, exaustores, antenas e tubos com rufos e recorte." },
        new() { Id = LinhaDeVida, Label = "Linha de vida", Panel = "Segurança", SettingsName = nameof(CoverTemplate.Safety),
            Description = "Linha de vida na cumeeira com postes, cabo, absorvedor e tensionador." },
        new() { Id = Ancoragens, Label = "Ancoragens", Panel = "Segurança", SettingsName = nameof(CoverTemplate.Safety), Input = InputKind.Pontos, SingleLot = false,
            Prompt = "Clique nos pontos de ancoragem (ESC para terminar).", Description = "Pontos de ancoragem individuais." },
        new() { Id = GuardaCorpo, Label = "Guarda-corpo", Panel = "Segurança", SettingsName = nameof(CoverTemplate.Safety),
            Description = "Guarda-corpo nas bordas (NR-18): postes, travessões e rodapé." },
        new() { Id = Escada, Label = "Escada marinheiro", Panel = "Segurança", SettingsName = nameof(CoverTemplate.Safety), Input = InputKind.Ponto, SingleLot = false,
            Prompt = "Clique perto da borda onde a escada chega.", Description = "Escada marinheiro com gaiola automática." },
        new() { Id = Alcapao, Label = "Alçapão", Panel = "Segurança", SettingsName = nameof(CoverTemplate.Safety), Input = InputKind.Ponto, SingleLot = false,
            Prompt = "Clique no ponto do alçapão.", Description = "Alçapão de acesso com moldura e recorte." },
        new() { Id = Passarela, Label = "Passarela", Panel = "Segurança", SettingsName = nameof(CoverTemplate.Safety), Input = InputKind.Caminho, SingleLot = false,
            Prompt = "Clique os pontos do trajeto da passarela (ESC para terminar).", Description = "Passarela de circulação sobre a cobertura." },
        new() { Id = Fotovoltaico, Label = "Fotovoltaico", Panel = "Equipamentos", SettingsName = nameof(CoverTemplate.Pv),
            Description = "Distribui módulos nas águas bem orientadas, calcula kWp, geração e carga." },
        new() { Id = CaixaDagua, Label = "Caixa d'água", Panel = "Equipamentos", SettingsName = nameof(CoverTemplate.Equipment), Input = InputKind.Ponto, SingleLot = false,
            Prompt = "Clique o ponto da caixa d'água (em planta, sobre a laje/forro).", Description = "Caixa d'água com base, verificação de altura livre e apoio." },
        new() { Id = ArCondicionado, Label = "Ar-condicionado", Panel = "Equipamentos", SettingsName = nameof(CoverTemplate.Equipment), Input = InputKind.Ponto, SingleLot = false,
            Prompt = "Clique o ponto da condensadora.", Description = "Condensadora sobre base nivelada." },
        new() { Id = Mastro, Label = "Mastro/antena", Panel = "Equipamentos", SettingsName = nameof(CoverTemplate.Equipment), Input = InputKind.Ponto, SingleLot = false,
            Prompt = "Clique o ponto do mastro.", Description = "Mastro com estais." },
        new() { Id = Spda, Label = "SPDA", Panel = "Equipamentos", SettingsName = nameof(CoverTemplate.Spda),
            Description = "Captação em malha, terminais aéreos, descidas e aterramento (NBR 5419)." },
        new() { Id = TelhadoVerde, Label = "Telhado verde", Panel = "Laje", SettingsName = nameof(CoverTemplate.GreenRoof),
            Description = "Camadas de telhado verde com carga saturada." },
        new() { Id = Invertida, Label = "Cobertura invertida", Panel = "Laje", SettingsName = nameof(CoverTemplate.InvertedRoof), ForSloped = false,
            Description = "Isolante sobre a impermeabilização com lastro." },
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
                Tools.Cobertura => CoveringGenerator.Generate(m, t.Covering, cat, CeilingZFrom(framingForCeiling, cat)),
                Tools.Drenagem => DrainageGenerator.Generate(m, t.Drainage, cat),
                Tools.Laje => FlatRoofGenerator.Generate(m, t.FlatRoof, cat),
                Tools.Platibanda => ParapetGenerator.Generate(m, t.Parapet),
                Tools.Claraboia => OpeningsGenerator.Skylights(m, t.Skylight, input.Points),
                Tools.Lanternim => OpeningsGenerator.Lantern(m, t.Lantern),
                Tools.Ventilacao => OpeningsGenerator.Ventilation(m, t.Ventilation),
                Tools.Passagens => OpeningsGenerator.Penetrations(m, t.Penetration, input.Points),
                Tools.LinhaDeVida => SafetyGenerator.Lifeline(m, t.Safety),
                Tools.Ancoragens => SafetyGenerator.Anchors(m, t.Safety, input.Points),
                Tools.GuardaCorpo => SafetyGenerator.Guardrail(m, t.Safety),
                Tools.Escada => SafetyGenerator.Ladder(m, t.Safety, input.Points[0]),
                Tools.Alcapao => SafetyGenerator.Hatch(m, t.Safety, input.Points[0]),
                Tools.Passarela => SafetyGenerator.Walkway(m, t.Safety, input.Points),
                Tools.Fotovoltaico => EquipmentGenerator.Photovoltaic(m, t.Pv, cat, input.Planes),
                Tools.CaixaDagua => EquipmentGenerator.WaterTank(m, t.Equipment, cat, input.Points[0],
                    double.IsNaN(input.BaseZ) ? Math.Max(m.LevelElevation, input.Points[0].Z) : input.BaseZ, input.SupportLines),
                Tools.ArCondicionado => EquipmentGenerator.AirConditioner(m, t.Equipment, input.Points[0], input.SupportLines),
                Tools.Mastro => EquipmentGenerator.Mast(m, t.Equipment, input.Points[0]),
                Tools.Spda => EquipmentGenerator.Spda(m, t.Spda),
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

    /// <summary>Lista padrão de ferramentas para "Gerar tudo" conforme o tipo de telhado.</summary>
    public static List<string> DefaultSet(RoofModel m)
    {
        var l = new List<string>();
        bool sloped = m.Planes.Any(p => !p.IsFlat);
        bool flat = m.Planes.Any(p => p.IsFlat);
        if (sloped) { l.Add(Tools.Estrutura); l.Add(Tools.Cobertura); l.Add(Tools.Drenagem); l.Add(Tools.Ventilacao); }
        if (flat) l.Add(Tools.Laje);
        if (m.MaxZ - m.GroundElevation > 2.0) l.Add(sloped ? Tools.LinhaDeVida : Tools.GuardaCorpo);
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
        var order = new[] { Tools.Claraboia, Tools.Lanternim, Tools.Passagens, Tools.Alcapao, Tools.Fotovoltaico, Tools.TelhadoVerde, Tools.Invertida,
            Tools.Estrutura, Tools.Cobertura, Tools.Drenagem, Tools.Laje, Tools.Platibanda, Tools.Ventilacao, Tools.LinhaDeVida, Tools.Ancoragens,
            Tools.GuardaCorpo, Tools.Escada, Tools.Passarela, Tools.CaixaDagua, Tools.ArCondicionado, Tools.Mastro, Tools.Spda };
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
}
