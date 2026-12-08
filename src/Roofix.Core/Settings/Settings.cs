using System.Text.Json;

namespace Roofix.Core.Settings;

/// <summary>Metadados de campo para geração automática da interface.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class FieldAttribute : Attribute
{
    public string Label { get; }
    public string Group { get; }
    public string Help { get; }
    public string Unit { get; set; }
    public double Min { get; set; } = double.NaN;
    public double Max { get; set; } = double.NaN;
    /// <summary>Fonte de opções: "profiles", "profiles:Madeira", "tiles", "gutters", "downpipes", "layers:Forro", "wood", "steel", "pv", "tanks", "levels", "roofTypes", "wallTypes".</summary>
    public string Choices { get; set; }
    public bool Advanced { get; set; }
    public int Order { get; set; }
    public FieldAttribute(string label, string group, string help) { Label = label; Group = group; Help = help; }
}

public enum StructuralSystem { Madeira, AcoLeve, AcoLaminado, Misto }
public enum TrussType { Howe, Pratt, Fink, Warren, Pendural }
public enum WoodConnection { ChapaDentada, Parafusos, Pregos }
public enum ProtectionType { Nenhuma, TratamentoAutoclave, Pintura, Galvanizacao }
public enum SagRodMode { Automatico, Sempre, Nunca }

[Flags]
public enum SideFilter { Nenhum = 0, Frente = 1, Fundos = 2, Esquerda = 4, Direita = 8, Todos = 15 }

public abstract class ToolSettings
{
    public ToolSettings Clone() => (ToolSettings)JsonSerializer.Deserialize(JsonSerializer.Serialize(this, GetType(), Json.Options), GetType(), Json.Options);
    public string ToJson() => JsonSerializer.Serialize(this, GetType(), Json.Options);
    public static T FromJson<T>(string json) where T : ToolSettings, new()
    {
        if (string.IsNullOrWhiteSpace(json)) return new T();
        try { return JsonSerializer.Deserialize<T>(json, Json.Options) ?? new T(); } catch { return new T(); }
    }
}

public static class Json
{
    public static JsonSerializerOptions Options { get; } = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals
    };
}

// ============================ M1 ============================
public enum RoofShapeType { UmaAgua, DuasAguas, QuatroAguas, Mansarda, Shed, Curvo }
public enum FootprintSource { Paredes, Linhas }
public enum LinesMeaning { FaceExternaDaParede, ContornoDoBeiral }

public sealed class RoofGenSettings : ToolSettings
{
    [Field("Tipo de telhado", "Forma", "Define quais bordas recebem inclinação.", Order = 1)]
    public RoofShapeType Shape { get; set; } = RoofShapeType.DuasAguas;
    [Field("Inclinação", "Forma", "Inclinação das águas. Deve respeitar o mínimo da telha.", Unit = "%", Min = 1, Max = 400, Order = 2)]
    public double SlopePct { get; set; } = 30;
    [Field("Beiral", "Forma", "Avanço do telhado além da face externa das paredes.", Unit = "m", Min = 0, Max = 3, Order = 3)]
    public double Overhang { get; set; } = 0.6;
    [Field("As linhas representam", "Forma", "Ao gerar a partir de linhas/DWG: o que o contorno representa.", Order = 4)]
    public LinesMeaning LinesAre { get; set; } = LinesMeaning.FaceExternaDaParede;
    [Field("Lado baixo (uma água)", "Forma", "Para telhado de uma água: lado para onde a água escoa.", Order = 5)]
    public SideFilter LowSide { get; set; } = SideFilter.Frente;
    [Field("Nível", "Revit", "Nível de base do telhado.", Choices = "levels", Order = 10)]
    public string Level { get; set; }
    [Field("Deslocamento da base", "Revit", "Altura da base do telhado acima do nível.", Unit = "m", Min = -50, Max = 50, Order = 11)]
    public double BaseOffset { get; set; } = 0;
    [Field("Tipo de telhado Revit", "Revit", "Tipo (família de sistema) usado no telhado criado.", Choices = "roofTypes", Order = 12)]
    public string RoofType { get; set; }
    [Field("Inclinação inferior (mansarda)", "Mansarda", "Inclinação da parte íngreme.", Unit = "%", Min = 50, Max = 1000, Order = 20)]
    public double MansardLowerSlopePct { get; set; } = 250;
    [Field("Altura da quebra (mansarda)", "Mansarda", "Altura onde a inclinação muda.", Unit = "m", Min = 0.3, Max = 10, Order = 21)]
    public double MansardBreakHeight { get; set; } = 1.5;
    [Field("Número de sheds", "Shed", "Quantidade de dentes de serra.", Min = 1, Max = 40, Order = 30)]
    public int ShedCount { get; set; } = 3;
    [Field("Fechamento vertical em vidro", "Shed", "Gera o pano de vidro na face vertical de cada shed.", Order = 31)]
    public bool ShedGlazing { get; set; } = true;
    [Field("Flecha do arco (curvo)", "Curvo", "Altura do arco do telhado curvo.", Unit = "m", Min = 0.2, Max = 20, Order = 40)]
    public double CurvedRise { get; set; } = 1.5;
    [Field("Espessura (curvo)", "Curvo", "Espessura da extrusão do telhado curvo.", Unit = "m", Min = 0.01, Max = 1, Order = 41, Advanced = true)]
    public double CurvedThickness { get; set; } = 0.1;
}

// ============================ M3 ============================
public sealed class FramingSettings : ToolSettings
{
    [Field("Sistema estrutural", "Sistema", "Ao trocar, os perfis padrão do sistema são aplicados.", Order = 1)]
    public StructuralSystem System { get; set; } = StructuralSystem.Madeira;
    [Field("Classe da madeira", "Sistema", "Classe de resistência (NBR 7190). Define resistência, rigidez e peso.", Choices = "wood", Order = 2)]
    public string WoodClass { get; set; } = "D30 (dicotiledônea)";
    [Field("Aço", "Sistema", "Grau do aço para perfis laminados e dobrados.", Choices = "steel", Order = 3)]
    public string SteelGrade { get; set; } = "ASTM A36";
    [Field("Telha considerada", "Sistema", "Usada para galga, espaçamento de terças e peso próprio.", Choices = "tiles", Order = 4)]
    public string Tile { get; set; } = "Cerâmica Romana";
    [Field("Beiral", "Sistema", "Distância horizontal do beiral até a linha de apoio (parede).", Unit = "m", Min = 0, Max = 3, Order = 5)]
    public double Overhang { get; set; } = 0.6;

    [Field("Gerar tesouras/treliças", "Tesouras", "Desligado: terças apoiadas diretamente em paredes/oitões.", Order = 10)]
    public bool UseTrusses { get; set; } = true;
    [Field("Tipo de tesoura", "Tesouras", "Howe/Pratt para vãos médios e grandes; Pendural e Fink para vãos curtos.", Order = 11)]
    public TrussType TrussType { get; set; } = TrussType.Howe;
    [Field("Espaçamento entre tesouras", "Tesouras", "Menor espaçamento = mais tesouras e terças menores.", Unit = "m", Min = 0.4, Max = 12, Order = 12)]
    public double TrussSpacing { get; set; } = 3.0;
    [Field("Painel máximo", "Tesouras", "Distância máxima entre nós do banzo.", Unit = "m", Min = 0.4, Max = 4, Order = 13)]
    public double TrussPanelMax { get; set; } = 1.5;
    [Field("Tesouras nas extremidades", "Tesouras", "Desligue quando as extremidades forem oitões de alvenaria.", Order = 14)]
    public bool EndTrusses { get; set; } = true;
    [Field("Banzo superior", "Tesouras", "Perfil do banzo superior (empena).", Choices = "profiles", Order = 15)]
    public string TopChordProfile { get; set; } = "Viga 6x16";
    [Field("Banzo inferior", "Tesouras", "Perfil do banzo inferior (linha).", Choices = "profiles", Order = 16)]
    public string BottomChordProfile { get; set; } = "Viga 6x16";
    [Field("Montantes e diagonais", "Tesouras", "Perfil das barras internas.", Choices = "profiles", Order = 17)]
    public string WebProfile { get; set; } = "Viga 6x12";
    [Field("Altura mínima de tesoura", "Tesouras", "Tesouras mais baixas que isso não são geradas.", Unit = "m", Min = 0.1, Max = 3, Order = 18, Advanced = true)]
    public double MinTrussHeight { get; set; } = 0.30;

    [Field("Gerar terças", "Terças", "Peças paralelas ao beiral que apoiam caibros ou telhas.", Order = 20)]
    public bool PurlinsEnabled { get; set; } = true;
    [Field("Perfil das terças", "Terças", "Perfil das terças.", Choices = "profiles", Order = 21)]
    public string PurlinProfile { get; set; } = "Viga 6x16";
    [Field("Espaçamento das terças", "Terças", "Medido ao longo da inclinação. 0 = automático pela telha/caibro.", Unit = "m", Min = 0, Max = 5, Order = 22)]
    public double PurlinSpacing { get; set; } = 0;
    [Field("Terça dupla acima de", "Terças", "Inclinação a partir da qual as terças são duplas. 0 = nunca.", Unit = "%", Min = 0, Max = 400, Order = 23, Advanced = true)]
    public double DoublePurlinAboveSlopePct { get; set; } = 0;
    [Field("Tirantes de terça (correntes)", "Terças", "Travam as terças no eixo fraco no meio do vão.", Order = 24)]
    public SagRodMode SagRods { get; set; } = SagRodMode.Automatico;
    [Field("Perfil do tirante de terça", "Terças", "Barra usada nos tirantes de terça.", Choices = "profiles", Order = 25, Advanced = true)]
    public string SagRodProfile { get; set; } = "Barra redonda Ø12,5";
    [Field("Gerar frechal", "Terças", "Peça sobre a parede, na linha de apoio.", Order = 26)]
    public bool WallPlateEnabled { get; set; } = true;
    [Field("Perfil do frechal", "Terças", "Perfil do frechal.", Choices = "profiles", Order = 27)]
    public string WallPlateProfile { get; set; } = "Viga 6x12";
    [Field("Perfil da cumeeira", "Terças", "Terça de cumeeira.", Choices = "profiles", Order = 28)]
    public string RidgeProfile { get; set; } = "Viga 6x16";
    [Field("Perfil de espigão/rincão", "Terças", "Peças nas arestas inclinadas.", Choices = "profiles", Order = 29)]
    public string HipValleyProfile { get; set; } = "Viga 6x16";

    [Field("Gerar caibros", "Caibros e ripas", "Peças no sentido da inclinação, sobre as terças.", Order = 30)]
    public bool RaftersEnabled { get; set; } = true;
    [Field("Perfil dos caibros", "Caibros e ripas", "Perfil dos caibros.", Choices = "profiles", Order = 31)]
    public string RafterProfile { get; set; } = "Caibro 5x6";
    [Field("Espaçamento dos caibros", "Caibros e ripas", "Distância entre eixos.", Unit = "m", Min = 0.2, Max = 2, Order = 32)]
    public double RafterSpacing { get; set; } = 0.50;
    [Field("Gerar ripas", "Caibros e ripas", "Peças paralelas ao beiral que recebem a telha.", Order = 33)]
    public bool BattensEnabled { get; set; } = true;
    [Field("Perfil das ripas", "Caibros e ripas", "Perfil das ripas.", Choices = "profiles", Order = 34)]
    public string BattenProfile { get; set; } = "Ripa 1,5x5";
    [Field("Galga", "Caibros e ripas", "Espaçamento entre ripas. 0 = pela telha.", Unit = "m", Min = 0, Max = 1, Order = 35)]
    public double BattenGauge { get; set; } = 0;

    [Field("Gerar contraventamento", "Contraventamento", "Cruzetas no plano da cobertura nos vãos de extremidade.", Order = 40)]
    public bool BracingEnabled { get; set; } = true;
    [Field("Perfil do contraventamento", "Contraventamento", "Perfil das diagonais.", Choices = "profiles", Order = 41)]
    public string BracingProfile { get; set; } = "Sarrafo 2,5x10";
    [Field("Vãos contraventados por extremidade", "Contraventamento", "Quantos vãos entre tesouras recebem X em cada ponta.", Min = 1, Max = 5, Order = 42)]
    public int BracingBays { get; set; } = 1;
    [Field("Travamento longitudinal", "Contraventamento", "Linha de travamento no banzo inferior e X vertical no pendural.", Order = 43)]
    public bool LongitudinalBracing { get; set; } = true;

    [Field("Modelar ligações", "Ligações", "Cria chapas de nó e placas de base no modelo (além do quantitativo).", Order = 50)]
    public bool ModelConnections { get; set; } = true;
    [Field("Ligação de madeira", "Ligações", "Tipo de ligação nos nós de tesoura de madeira.", Order = 51)]
    public WoodConnection WoodConnection { get; set; } = WoodConnection.ChapaDentada;
    [Field("Parafusos por ligação (aço laminado)", "Ligações", "Parafusos por barra ligada.", Min = 1, Max = 20, Order = 52)]
    public int BoltsPerConnection { get; set; } = 2;
    [Field("Parafusos autobrocantes por ligação (aço leve)", "Ligações", "Parafusos por barra ligada.", Min = 1, Max = 30, Order = 53)]
    public int ScrewsPerConnection { get; set; } = 4;
    [Field("Pregos por cruzamento (madeira)", "Ligações", "Pregos em cada cruzamento de peças.", Min = 1, Max = 10, Order = 54)]
    public int NailsPerCrossing { get; set; } = 2;
    [Field("Proteção", "Ligações", "Tratamento da madeira ou proteção do aço.", Order = 55)]
    public ProtectionType Protection { get; set; } = ProtectionType.TratamentoAutoclave;

    [Field("Carga permanente adicional", "Cargas", "Forro, instalações, isolantes (além de telha e estrutura).", Unit = "kN/m²", Min = 0, Max = 10, Order = 60)]
    public double ExtraDeadLoad { get; set; } = 0.15;
    [Field("Sobrecarga", "Cargas", "Sobrecarga de cobertura (NBR 6120).", Unit = "kN/m²", Min = 0, Max = 10, Order = 61)]
    public double LiveLoad { get; set; } = 0.25;
    [Field("Pressão de vento (sucção)", "Cargas", "Sucção característica perpendicular à cobertura (NBR 6123). 0 = ignorar.", Unit = "kN/m²", Min = 0, Max = 5, Order = 62)]
    public double WindSuction { get; set; } = 0;
    [Field("Flecha limite madeira (L/x)", "Cargas", "Limite de deslocamento para peças de madeira.", Min = 100, Max = 500, Order = 63, Advanced = true)]
    public double DeflectionLimitWood { get; set; } = 200;
    [Field("Flecha limite aço (L/x)", "Cargas", "Limite de deslocamento para peças de aço.", Min = 100, Max = 500, Order = 64, Advanced = true)]
    public double DeflectionLimitSteel { get; set; } = 180;

    /// <summary>Carga adicional por água (kN/m²) vinda de equipamentos (painéis, cobertura verde). Preenchido automaticamente.</summary>
    public Dictionary<int, double> ExtraLoadByPlane { get; set; } = new();

    /// <summary>Aplica perfis padrão do sistema escolhido.</summary>
    public void ApplySystemDefaults(StructuralSystem s)
    {
        System = s;
        switch (s)
        {
            case StructuralSystem.Madeira:
                TopChordProfile = "Viga 6x16"; BottomChordProfile = "Viga 6x16"; WebProfile = "Viga 6x12";
                PurlinProfile = "Viga 6x16"; WallPlateProfile = "Viga 6x12"; RidgeProfile = "Viga 6x16"; HipValleyProfile = "Viga 6x16";
                RafterProfile = "Caibro 5x6"; BattenProfile = "Ripa 1,5x5"; BracingProfile = "Sarrafo 2,5x10";
                TrussSpacing = 3.0; TrussPanelMax = 1.5; Protection = ProtectionType.TratamentoAutoclave; TrussType = TrussType.Howe;
                RaftersEnabled = true; BattensEnabled = true; SagRods = SagRodMode.Nunca;
                break;
            case StructuralSystem.AcoLeve:
                TopChordProfile = "Ue 90x40x12x0,95"; BottomChordProfile = "Ue 90x40x12x0,95"; WebProfile = "Ue 90x40x12x0,95";
                PurlinProfile = "Ue 100x40x17x2,00"; WallPlateProfile = "U 90x40x0,95"; RidgeProfile = "Ue 100x40x17x2,00"; HipValleyProfile = "Ue 140x40x12x1,25";
                RafterProfile = "Ue 90x40x12x0,95"; BattenProfile = "Cartola 20x70x0,80"; BracingProfile = "Fita metálica 50x0,95";
                TrussSpacing = 1.2; TrussPanelMax = 1.2; Protection = ProtectionType.Galvanizacao; TrussType = TrussType.Pratt;
                RaftersEnabled = false; BattensEnabled = true; SagRods = SagRodMode.Automatico;
                break;
            case StructuralSystem.AcoLaminado:
                TopChordProfile = "L 2.1/2\"x1/4\""; BottomChordProfile = "L 2.1/2\"x1/4\""; WebProfile = "L 2\"x3/16\"";
                PurlinProfile = "Ue 150x60x20x2,65"; WallPlateProfile = "U 6\" (152x49)"; RidgeProfile = "Ue 150x60x20x2,65"; HipValleyProfile = "U 6\" (152x49)";
                RafterProfile = "Ue 75x40x15x2,00"; BattenProfile = "Cartola 30x90x0,95"; BracingProfile = "Barra redonda Ø12,5";
                TrussSpacing = 5.0; TrussPanelMax = 1.8; Protection = ProtectionType.Pintura; TrussType = TrussType.Pratt;
                RaftersEnabled = false; BattensEnabled = false; SagRods = SagRodMode.Automatico;
                break;
            case StructuralSystem.Misto:
                TopChordProfile = "Ue 100x50x17x2,25"; BottomChordProfile = "Ue 100x50x17x2,25"; WebProfile = "Ue 75x40x15x2,00";
                PurlinProfile = "Viga 6x16"; WallPlateProfile = "Viga 6x12"; RidgeProfile = "Viga 6x16"; HipValleyProfile = "Viga 6x16";
                RafterProfile = "Caibro 5x6"; BattenProfile = "Ripa 1,5x5"; BracingProfile = "Barra redonda Ø12,5";
                TrussSpacing = 3.0; TrussPanelMax = 1.5; Protection = ProtectionType.Pintura; TrussType = TrussType.Pratt;
                RaftersEnabled = true; BattensEnabled = true; SagRods = SagRodMode.Nunca;
                break;
        }
    }
}

// ============================ M4 ============================
public enum CeilingLevel { BanzoInferior, Frechal, Personalizado }

public sealed class CoveringSettings : ToolSettings
{
    [Field("Telha", "Telhamento", "Define quantidade por m², inclinação mínima e peças especiais.", Choices = "tiles", Order = 1)]
    public string Tile { get; set; } = "Cerâmica Romana";
    [Field("Perda", "Telhamento", "Acréscimo para cortes e quebras.", Unit = "%", Min = 0, Max = 50, Order = 2)]
    public double WastePct { get; set; } = 5;
    [Field("Modelar cumeeiras e espigões de telha", "Telhamento", "Cria as peças de arremate sobre cumeeiras e espigões.", Order = 3)]
    public bool ModelRidgeCaps { get; set; } = true;
    [Field("Modelar camada de telha", "Telhamento", "Cria uma camada com a espessura da telha sobre cada água.", Order = 4)]
    public bool ModelTileLayer { get; set; } = false;
    [Field("Subcobertura", "Camadas", "Manta sob a telha. Vazio = nenhuma.", Choices = "layers:Subcobertura", Order = 10)]
    public string Underlay { get; set; } = "Manta aluminizada";
    [Field("Isolante térmico", "Camadas", "Vazio = nenhum.", Choices = "layers:Isolante", Order = 11)]
    public string Insulation { get; set; } = "";
    [Field("Isolamento acústico", "Camadas", "Vazio = nenhum.", Choices = "layers:Acustico", Order = 12)]
    public string Acoustic { get; set; } = "";
    [Field("Deck para shingle", "Camadas", "Usado automaticamente quando a telha é shingle.", Choices = "layers:Deck", Order = 13)]
    public string Deck { get; set; } = "Chapa OSB 11mm";
    [Field("Forro", "Forro", "Vazio = sem forro.", Choices = "layers:Forro", Order = 20)]
    public string Ceiling { get; set; } = "Forro de gesso 12,5mm";
    [Field("Altura do forro", "Forro", "Onde o forro é posicionado.", Order = 21)]
    public CeilingLevel CeilingAt { get; set; } = CeilingLevel.BanzoInferior;
    [Field("Cota personalizada do forro", "Forro", "Usada quando a altura do forro é Personalizado (relativa ao nível).", Unit = "m", Min = -10, Max = 50, Order = 22)]
    public double CeilingCustomHeight { get; set; } = 2.8;
    [Field("Espaçamento da estrutura do forro", "Forro", "Perfis/sarrafos que sustentam o forro.", Unit = "m", Min = 0.2, Max = 1.5, Order = 23)]
    public double CeilingFramingSpacing { get; set; } = 0.6;
    [Field("Modelar forro", "Forro", "Cria o forro no modelo.", Order = 24)]
    public bool ModelCeiling { get; set; } = true;
    [Field("Beiral (para forro)", "Forro", "Usado para descontar o beiral da área de forro.", Unit = "m", Min = 0, Max = 3, Order = 25)]
    public double Overhang { get; set; } = 0.6;
}

// ============================ M5 ============================
public sealed class DrainageSettings : ToolSettings
{
    [Field("Beirais com calha", "Calhas", "Lados que recebem calha (em relação ao projeto: Frente = -Y).", Order = 1)]
    public SideFilter Sides { get; set; } = SideFilter.Todos;
    [Field("Calha", "Calhas", "Modelo de calha.", Choices = "gutters", Order = 2)]
    public string Gutter { get; set; } = "Calha retangular galvanizada 15x10";
    [Field("Declividade da calha", "Calhas", "Mínimo recomendado 0,5% (NBR 10844).", Unit = "%", Min = 0.1, Max = 5, Order = 3)]
    public double SlopePct { get; set; } = 0.5;
    [Field("Intensidade de chuva", "Calhas", "Intensidade pluviométrica de projeto do local.", Unit = "mm/h", Min = 50, Max = 400, Order = 4)]
    public double RainIntensity { get; set; } = 150;
    [Field("Ajustar automaticamente", "Calhas", "Aumenta o número de condutores até a calha comportar a vazão.", Order = 5)]
    public bool AutoAdjust { get; set; } = true;
    [Field("Afastamento da calha abaixo do beiral", "Calhas", "Distância vertical entre beiral e topo da calha.", Unit = "m", Min = 0, Max = 0.3, Order = 6, Advanced = true)]
    public double GutterDrop { get; set; } = 0.03;
    [Field("Condutor", "Condutores", "Modelo de condutor vertical.", Choices = "downpipes", Order = 10)]
    public string Downpipe { get; set; } = "Condutor PVC Ø100";
    [Field("Espaçamento máximo entre condutores", "Condutores", "Limite de distância entre descidas.", Unit = "m", Min = 2, Max = 60, Order = 11)]
    public double MaxDownpipeSpacing { get; set; } = 15;
    [Field("Seção de condutor por m² (regra prática)", "Condutores", "cm² de condutor por m² de área de contribuição.", Unit = "cm²/m²", Min = 0.3, Max = 3, Order = 12, Advanced = true)]
    public double DownpipeCm2PerM2 { get; set; } = 1.0;
    [Field("Cota de chegada dos condutores", "Condutores", "Relativa ao nível de referência. NaN = térreo do projeto.", Unit = "m", Order = 13)]
    public double DownpipeBottom { get; set; } = double.NaN;
    [Field("Modelar suportes", "Acessórios", "Cria os suportes de calha.", Order = 20)]
    public bool ModelSupports { get; set; } = true;
    [Field("Espaçamento dos suportes", "Acessórios", "Distância entre suportes.", Unit = "m", Min = 0.3, Max = 2, Order = 21)]
    public double SupportSpacing { get; set; } = 0.8;
    [Field("Tela de proteção", "Acessórios", "Tela contra folhas e pássaros.", Order = 22)]
    public bool GutterGuard { get; set; } = false;
    [Field("Tirante para calha a partir de", "Acessórios", "Largura de calha a partir da qual se usa tirante.", Unit = "m", Min = 0.1, Max = 1, Order = 23, Advanced = true)]
    public double TieRodMinWidth { get; set; } = 0.25;
    [Field("Extravasor em calha caixa", "Acessórios", "Inclui extravasor em calhas tipo caixa.", Order = 24)]
    public bool Overflow { get; set; } = true;
    [Field("Rufos em empenas e encontros", "Rufos e acabamentos", "Rufo nas bordas inclinadas e encontros com parede.", Order = 30)]
    public bool Flashings { get; set; } = true;
    [Field("Modelar rufos", "Rufos e acabamentos", "Cria os rufos no modelo.", Order = 31)]
    public bool ModelFlashings { get; set; } = true;
    [Field("Desenvolvimento do rufo", "Rufos e acabamentos", "Largura da chapa do rufo.", Unit = "m", Min = 0.1, Max = 1.5, Order = 32)]
    public double FlashingWidth { get; set; } = 0.30;
    [Field("Testeira", "Rufos e acabamentos", "Tábua/chapa de acabamento nas bordas.", Order = 33)]
    public bool Fascia { get; set; } = true;
    [Field("Perfil da testeira", "Rufos e acabamentos", "Perfil da testeira.", Choices = "profiles", Order = 34)]
    public string FasciaProfile { get; set; } = "Tábua 2,5x20";
    [Field("Forro de beiral", "Rufos e acabamentos", "Fechamento inferior do beiral.", Order = 35)]
    public bool Soffit { get; set; } = true;
    [Field("Beiral (para forro de beiral)", "Rufos e acabamentos", "Largura do forro de beiral.", Unit = "m", Min = 0, Max = 3, Order = 36)]
    public double Overhang { get; set; } = 0.6;
    [Field("Pingadeira de beiral", "Rufos e acabamentos", "Chapa de pingadeira ao longo dos beirais.", Order = 37)]
    public bool DripEdge { get; set; } = false;
}

// ============================ M6 ============================
public sealed class FlatRoofSettings : ToolSettings
{
    [Field("Caimento", "Caimento", "Inclinação do contrapiso de regularização até os ralos.", Unit = "%", Min = 0.5, Max = 5, Order = 1)]
    public double SlopePct { get; set; } = 1.0;
    [Field("Espessura mínima da regularização", "Caimento", "Espessura no ponto mais baixo (ralo).", Unit = "m", Min = 0.01, Max = 0.1, Order = 2)]
    public double MinScreed { get; set; } = 0.02;
    [Field("Impermeabilização", "Impermeabilização", "Sistema impermeabilizante.", Choices = "layers:Impermeabilizacao", Order = 10)]
    public string Waterproofing { get; set; } = "Manta asfáltica 4mm";
    [Field("Altura do rodapé", "Impermeabilização", "Subida da impermeabilização nas paredes/platibandas.", Unit = "m", Min = 0, Max = 1, Order = 11)]
    public double Upturn { get; set; } = 0.30;
    [Field("Consumo de primer", "Impermeabilização", "Litros por m².", Unit = "L/m²", Min = 0, Max = 2, Order = 12)]
    public double PrimerPerM2 { get; set; } = 0.35;
    [Field("Proteção mecânica", "Impermeabilização", "Inclui proteção mecânica sobre a impermeabilização.", Order = 13)]
    public bool MechanicalProtection { get; set; } = true;
    [Field("Juntas da proteção a cada", "Impermeabilização", "Malha de juntas na proteção mecânica.", Unit = "m", Min = 1, Max = 10, Order = 14)]
    public double JointSpacing { get; set; } = 3.0;
    [Field("Intensidade de chuva", "Ralos", "Intensidade pluviométrica de projeto.", Unit = "mm/h", Min = 50, Max = 400, Order = 20)]
    public double RainIntensity { get; set; } = 150;
    [Field("Diâmetro do ralo/condutor", "Ralos", "Diâmetro de saída.", Unit = "m", Min = 0.05, Max = 0.3, Order = 21)]
    public double DrainDiameter { get; set; } = 0.10;
    [Field("Área máxima por ralo", "Ralos", "Limite de área de contribuição por ralo.", Unit = "m²", Min = 5, Max = 500, Order = 22)]
    public double MaxAreaPerDrain { get; set; } = 60;
    [Field("Modelar ralos", "Ralos", "Cria os ralos no modelo.", Order = 23)]
    public bool ModelDrains { get; set; } = true;
    [Field("Modelar camada de impermeabilização", "Ralos", "Cria a camada sobre a laje.", Order = 24)]
    public bool ModelLayer { get; set; } = false;
}

public sealed class ParapetSettings : ToolSettings
{
    [Field("Altura da platibanda", "Platibanda", "Altura acima da laje/telhado.", Unit = "m", Min = 0.2, Max = 5, Order = 1)]
    public double Height { get; set; } = 1.0;
    [Field("Tipo de parede", "Platibanda", "Tipo de parede Revit.", Choices = "wallTypes", Order = 2)]
    public string WallType { get; set; }
    [Field("Rufo/pingadeira no topo", "Platibanda", "Arremate do topo da platibanda.", Order = 3)]
    public bool Coping { get; set; } = true;
    [Field("Contrapingadeira", "Platibanda", "Chapa embutida na platibanda sobre o rodapé de impermeabilização.", Order = 4)]
    public bool CounterFlashing { get; set; } = true;
    [Field("Juntas de dilatação a cada", "Platibanda", "Espaçamento máximo entre juntas.", Unit = "m", Min = 2, Max = 30, Order = 5)]
    public double JointSpacing { get; set; } = 6.0;
}

// ============================ M7 ============================
public enum SkylightType { Plana, Domo }
public enum PenetrationType { Chamine, Duto, Exaustor, Antena, TuboAgua, ArCondicionado, Ventilacao, Cabo }

public sealed class SkylightSettings : ToolSettings
{
    [Field("Tipo", "Claraboia", "Plana (vidro) ou domo (acrílico/policarbonato).", Order = 1)]
    public SkylightType Type { get; set; } = SkylightType.Plana;
    [Field("Largura", "Claraboia", "Dimensão paralela ao beiral.", Unit = "m", Min = 0.3, Max = 10, Order = 2)]
    public double Width { get; set; } = 1.0;
    [Field("Comprimento", "Claraboia", "Dimensão ao longo da inclinação.", Unit = "m", Min = 0.3, Max = 20, Order = 3)]
    public double Length { get; set; } = 1.2;
    [Field("Altura do caixilho", "Claraboia", "Altura da moldura acima do telhado.", Unit = "m", Min = 0.05, Max = 0.6, Order = 4)]
    public double CurbHeight { get; set; } = 0.15;
    [Field("Recortar telhado", "Claraboia", "Cria a abertura no telhado Revit.", Order = 5)]
    public bool CutRoof { get; set; } = true;
}

public sealed class LanternSettings : ToolSettings
{
    [Field("Comprimento (% da cumeeira)", "Lanternim", "Parte da cumeeira principal ocupada pelo lanternim.", Unit = "%", Min = 10, Max = 100, Order = 1)]
    public double LengthPct { get; set; } = 60;
    [Field("Largura", "Lanternim", "Largura da abertura sob o lanternim.", Unit = "m", Min = 0.3, Max = 6, Order = 2)]
    public double Width { get; set; } = 1.2;
    [Field("Altura das venezianas", "Lanternim", "Altura livre de ventilação.", Unit = "m", Min = 0.1, Max = 2, Order = 3)]
    public double Height { get; set; } = 0.5;
    [Field("Inclinação do chapéu", "Lanternim", "Inclinação da cobertura do lanternim.", Unit = "%", Min = 5, Max = 100, Order = 4)]
    public double CapSlopePct { get; set; } = 20;
    [Field("Recortar telhado", "Lanternim", "Cria a abertura sob o lanternim.", Order = 5)]
    public bool CutRoof { get; set; } = false;
}

public sealed class VentilationSettings : ToolSettings
{
    [Field("Área livre exigida (1/x da área do forro)", "Ventilação", "Ex.: 300 = 1/300 da área do forro.", Min = 50, Max = 1000, Order = 1)]
    public double Ratio { get; set; } = 300;
    [Field("Parcela alta (cumeeira)", "Ventilação", "Percentual da ventilação pela cumeeira; o resto pelo beiral.", Unit = "%", Min = 0, Max = 100, Order = 2)]
    public double HighPct { get; set; } = 50;
    [Field("Área livre por telha de ventilação", "Ventilação", "Área livre de cada telha/peça de ventilação.", Unit = "m²", Min = 0.001, Max = 0.1, Order = 3)]
    public double TileVentArea { get; set; } = 0.004;
    [Field("Área livre por grelha de beiral", "Ventilação", "Área livre de cada grelha.", Unit = "m²", Min = 0.001, Max = 0.2, Order = 4)]
    public double SoffitVentArea { get; set; } = 0.02;
    [Field("Beiral (para área de forro)", "Ventilação", "Descontado do contorno para obter a área do forro.", Unit = "m", Min = 0, Max = 3, Order = 5)]
    public double Overhang { get; set; } = 0.6;
}

public sealed class PenetrationSettings : ToolSettings
{
    [Field("Tipo", "Passagem", "Tipo de passagem.", Order = 1)]
    public PenetrationType Type { get; set; } = PenetrationType.Duto;
    [Field("Largura / diâmetro", "Passagem", "Para chaminé: largura. Demais: diâmetro.", Unit = "m", Min = 0.01, Max = 3, Order = 2)]
    public double Size { get; set; } = 0.15;
    [Field("Profundidade (chaminé)", "Passagem", "Segunda dimensão da chaminé.", Unit = "m", Min = 0.1, Max = 3, Order = 3)]
    public double Depth { get; set; } = 0.6;
    [Field("Altura acima do telhado", "Passagem", "Altura da saída acima do ponto mais alto de contato.", Unit = "m", Min = 0.1, Max = 10, Order = 4)]
    public double HeightAbove { get; set; } = 0.6;
    [Field("Recortar telhado", "Passagem", "Cria a abertura no telhado.", Order = 5)]
    public bool CutRoof { get; set; } = true;
    [Field("Trocar estrutura ao redor", "Passagem", "Considera a passagem como furo ao regenerar a estrutura.", Order = 6)]
    public bool AffectFraming { get; set; } = true;
}

// ============================ M8 ============================
public sealed class SafetySettings : ToolSettings
{
    [Field("Espaçamento máximo entre ancoragens", "Linha de vida", "Distância máxima entre pontos da linha de vida.", Unit = "m", Min = 2, Max = 30, Order = 1)]
    public double LifelineMaxSpan { get; set; } = 10;
    [Field("Altura dos postes", "Linha de vida", "Altura do cabo acima do telhado.", Unit = "m", Min = 0.1, Max = 2, Order = 2)]
    public double LifelinePostHeight { get; set; } = 0.5;
    [Field("Em todas as cumeeiras", "Linha de vida", "Desligado: só na cumeeira principal.", Order = 3)]
    public bool LifelineAllRidges { get; set; } = false;
    [Field("Altura do guarda-corpo", "Guarda-corpo", "Travessão superior (NR-18).", Unit = "m", Min = 0.9, Max = 1.5, Order = 10)]
    public double GuardHeight { get; set; } = 1.20;
    [Field("Travessão intermediário", "Guarda-corpo", "Altura do travessão intermediário.", Unit = "m", Min = 0.3, Max = 1.0, Order = 11)]
    public double GuardMid { get; set; } = 0.70;
    [Field("Rodapé", "Guarda-corpo", "Altura do rodapé.", Unit = "m", Min = 0.1, Max = 0.4, Order = 12)]
    public double ToeBoard { get; set; } = 0.20;
    [Field("Espaçamento de postes", "Guarda-corpo", "Distância máxima entre postes.", Unit = "m", Min = 0.5, Max = 3, Order = 13)]
    public double GuardPostSpacing { get; set; } = 1.5;
    [Field("Guarda-corpo nos beirais/bordas", "Guarda-corpo", "Lados que recebem guarda-corpo.", Order = 14)]
    public SideFilter GuardSides { get; set; } = SideFilter.Todos;
    [Field("Largura da escada", "Escada marinheiro", "Largura interna.", Unit = "m", Min = 0.3, Max = 1, Order = 20)]
    public double LadderWidth { get; set; } = 0.45;
    [Field("Espaçamento dos degraus", "Escada marinheiro", "Distância entre degraus.", Unit = "m", Min = 0.2, Max = 0.4, Order = 21)]
    public double RungSpacing { get; set; } = 0.30;
    [Field("Gaiola a partir de", "Escada marinheiro", "Altura a partir da qual a gaiola é gerada (conferir NR aplicável).", Unit = "m", Min = 0, Max = 10, Order = 22)]
    public double CageFrom { get; set; } = 3.5;
    [Field("Prolongamento acima da chegada", "Escada marinheiro", "Montantes acima do ponto de saída.", Unit = "m", Min = 0, Max = 2, Order = 23)]
    public double LadderExtension { get; set; } = 1.0;
    [Field("Tamanho do alçapão", "Alçapão", "Vão livre quadrado.", Unit = "m", Min = 0.5, Max = 2, Order = 30)]
    public double HatchSize { get; set; } = 0.70;
    [Field("Largura da passarela", "Passarela", "Largura útil.", Unit = "m", Min = 0.2, Max = 1.5, Order = 40)]
    public double WalkwayWidth { get; set; } = 0.40;
    [Field("Altura dos postes de ancoragem", "Ancoragem", "Altura dos pontos de ancoragem individuais.", Unit = "m", Min = 0.1, Max = 1.5, Order = 50)]
    public double AnchorHeight { get; set; } = 0.40;
}

// ============================ M9 ============================
public enum PvOrientation { Retrato, Paisagem }
public enum SpdaLevel { I = 1, II = 2, III = 3, IV = 4 }

public sealed class PvSettings : ToolSettings
{
    [Field("Módulo", "Fotovoltaico", "Modelo de módulo.", Choices = "pv", Order = 1)]
    public string Module { get; set; } = "Módulo 550 W (2278x1134)";
    [Field("Orientação", "Fotovoltaico", "Retrato: lado maior ao longo da inclinação.", Order = 2)]
    public PvOrientation Orientation { get; set; } = PvOrientation.Retrato;
    [Field("Afastamento das bordas", "Fotovoltaico", "Faixa livre nas bordas das águas.", Unit = "m", Min = 0, Max = 2, Order = 3)]
    public double Setback { get; set; } = 0.40;
    [Field("Espaço entre módulos", "Fotovoltaico", "Folga entre módulos.", Unit = "m", Min = 0, Max = 0.2, Order = 4)]
    public double Gap { get; set; } = 0.02;
    [Field("Desvio máximo do norte", "Fotovoltaico", "Águas com caimento até esse ângulo do norte verdadeiro recebem módulos.", Unit = "°", Min = 0, Max = 180, Order = 5)]
    public double MaxAzimuthDeviation { get; set; } = 100;
    [Field("Inclinação em laje plana", "Fotovoltaico", "Inclinação dos módulos em laje.", Unit = "°", Min = 0, Max = 45, Order = 6)]
    public double FlatTiltDeg { get; set; } = 15;
    [Field("Peso da estrutura de fixação", "Fotovoltaico", "Trilhos e ganchos por m².", Unit = "kg/m²", Min = 0, Max = 30, Order = 7)]
    public double MountingKgM2 { get; set; } = 3;
    [Field("Espaçamento de ganchos", "Fotovoltaico", "Distância entre ganchos no trilho.", Unit = "m", Min = 0.3, Max = 3, Order = 8)]
    public double HookSpacing { get; set; } = 1.2;
}

public sealed class EquipmentSettings : ToolSettings
{
    [Field("Caixa d'água", "Caixa d'água", "Capacidade.", Choices = "tanks", Order = 1)]
    public string Tank { get; set; } = "Caixa d'água 1000 L";
    [Field("Largura da condensadora", "Ar-condicionado", "Dimensão da unidade externa.", Unit = "m", Min = 0.3, Max = 3, Order = 10)]
    public double AcWidth { get; set; } = 0.95;
    [Field("Profundidade da condensadora", "Ar-condicionado", "Dimensão da unidade externa.", Unit = "m", Min = 0.2, Max = 2, Order = 11)]
    public double AcDepth { get; set; } = 0.40;
    [Field("Altura da condensadora", "Ar-condicionado", "Dimensão da unidade externa.", Unit = "m", Min = 0.3, Max = 2, Order = 12)]
    public double AcHeight { get; set; } = 0.80;
    [Field("Peso da condensadora", "Ar-condicionado", "Peso operacional.", Unit = "kg", Min = 10, Max = 1000, Order = 13)]
    public double AcWeight { get; set; } = 60;
    [Field("Altura do mastro", "Mastro/antena", "Altura acima do telhado.", Unit = "m", Min = 0.5, Max = 30, Order = 20)]
    public double MastHeight { get; set; } = 3.0;
    [Field("Diâmetro do mastro", "Mastro/antena", "Diâmetro do tubo.", Unit = "m", Min = 0.02, Max = 0.5, Order = 21)]
    public double MastDiameter { get; set; } = 0.06;
    [Field("Estais", "Mastro/antena", "Gera 3 estais a 120°.", Order = 22)]
    public bool MastGuys { get; set; } = true;
    [Field("Distância máxima a um apoio", "Verificação", "Equipamento mais distante que isso de uma parede/tesoura gera alerta.", Unit = "m", Min = 0.1, Max = 3, Order = 30)]
    public double MaxDistanceToSupport { get; set; } = 0.5;
}

public sealed class SpdaSettings : ToolSettings
{
    [Field("Nível de proteção", "SPDA", "Define malha e espaçamento de descidas (NBR 5419).", Order = 1)]
    public SpdaLevel Level { get; set; } = SpdaLevel.III;
    [Field("Terminais aéreos a cada", "SPDA", "Espaçamento de captores sobre os condutores.", Unit = "m", Min = 1, Max = 20, Order = 2)]
    public double CaptorSpacing { get; set; } = 5;
    [Field("Altura dos captores", "SPDA", "Altura dos terminais aéreos.", Unit = "m", Min = 0.1, Max = 2, Order = 3)]
    public double CaptorHeight { get; set; } = 0.30;
    [Field("Fixadores a cada", "SPDA", "Espaçamento dos suportes do condutor.", Unit = "m", Min = 0.3, Max = 3, Order = 4)]
    public double FixingSpacing { get; set; } = 1.0;
    [Field("Material do condutor", "SPDA", "Texto descritivo do condutor.", Order = 5)]
    public string ConductorMaterial { get; set; } = "Cobre nu 35 mm²";
}

// ============================ M10 ============================
public sealed class GreenRoofSettings : ToolSettings
{
    [Field("Espessura do substrato", "Telhado verde", "Extensivo: 8–15 cm; intensivo: > 20 cm.", Unit = "m", Min = 0.03, Max = 1.5, Order = 1)]
    public double SubstrateThickness { get; set; } = 0.10;
    [Field("Densidade saturada do substrato", "Telhado verde", "Peso específico saturado.", Unit = "kg/m³", Min = 500, Max = 2200, Order = 2)]
    public double SubstrateDensity { get; set; } = 1400;
    [Field("Carga admissível", "Telhado verde", "Carga máxima admitida pela estrutura (para alerta).", Unit = "kN/m²", Min = 0.5, Max = 50, Order = 3)]
    public double AllowableLoad { get; set; } = 3.0;
    [Field("Modelar camadas", "Telhado verde", "Cria as camadas no modelo.", Order = 4)]
    public bool ModelLayers { get; set; } = true;
}

public sealed class InvertedRoofSettings : ToolSettings
{
    [Field("Isolante", "Cobertura invertida", "Isolante sobre a impermeabilização.", Choices = "layers:Isolante", Order = 1)]
    public string Insulation { get; set; } = "XPS 50mm";
    [Field("Espessura do lastro", "Cobertura invertida", "Brita ou placas.", Unit = "m", Min = 0.02, Max = 0.3, Order = 2)]
    public double BallastThickness { get; set; } = 0.05;
    [Field("Modelar camadas", "Cobertura invertida", "Cria as camadas no modelo.", Order = 3)]
    public bool ModelLayers { get; set; } = true;
}

// ============================ M11/M14/M16 ============================
public sealed class GeneralSettings : ToolSettings
{
    [Field("Atualização automática", "Geral", "Regenera lotes quando o telhado muda.", Order = 1)]
    public bool AutoRegenerate { get; set; } = false;
    [Field("Afastamento ao desviar colisões", "Colisões", "Passo máximo de deslocamento ao desviar uma peça.", Unit = "m", Min = 0.01, Max = 1, Order = 10)]
    public double ClashMaxShift { get; set; } = 0.30;
    [Field("Tamanho da equipe", "Montagem", "Pessoas para estimativa de dias.", Min = 1, Max = 50, Order = 20)]
    public int TeamSize { get; set; } = 3;
    [Field("Horas por dia", "Montagem", "Jornada diária.", Unit = "h", Min = 1, Max = 24, Order = 21)]
    public double HoursPerDay { get; set; } = 8;
    [Field("Içamento manual até", "Montagem", "Peso máximo de peça para içamento manual.", Unit = "kg", Min = 10, Max = 200, Order = 22)]
    public double ManualLiftKg { get; set; } = 50;
    [Field("Talha/guincho até", "Montagem", "Acima disso, guindaste/munck.", Unit = "kg", Min = 50, Max = 5000, Order = 23)]
    public double HoistLiftKg { get; set; } = 300;
    [Field("Perda de corte", "Quantitativos", "Folga de serra por corte.", Unit = "m", Min = 0, Max = 0.05, Order = 30)]
    public double Kerf { get; set; } = 0.005;
    [Field("Custo da hora de mão de obra", "Quantitativos", "Valor médio por hora (com encargos).", Unit = "R$/h", Min = 0, Max = 1000, Order = 31)]
    public double LaborCostPerHour { get; set; } = 45;
    [Field("BDI", "Quantitativos", "Benefícios e despesas indiretas sobre o custo direto.", Unit = "%", Min = 0, Max = 100, Order = 32)]
    public double BdiPct { get; set; } = 0;
    [Field("Tipo de obra", "Validação", "Define o checklist usado antes de liberar.", Order = 40)]
    public string WorkType { get; set; } = "Residencial";
}

/// <summary>Modelo de cobertura: todas as configurações juntas (preset completo).</summary>
public sealed class CoverTemplate
{
    public string Name { get; set; } = "Novo modelo";
    public string Description { get; set; } = "";
    public string WorkType { get; set; } = "Residencial";
    public RoofGenSettings RoofGen { get; set; } = new();
    public FramingSettings Framing { get; set; } = new();
    public CoveringSettings Covering { get; set; } = new();
    public DrainageSettings Drainage { get; set; } = new();
    public FlatRoofSettings FlatRoof { get; set; } = new();
    public ParapetSettings Parapet { get; set; } = new();
    public SkylightSettings Skylight { get; set; } = new();
    public LanternSettings Lantern { get; set; } = new();
    public VentilationSettings Ventilation { get; set; } = new();
    public PenetrationSettings Penetration { get; set; } = new();
    public SafetySettings Safety { get; set; } = new();
    public PvSettings Pv { get; set; } = new();
    public EquipmentSettings Equipment { get; set; } = new();
    public SpdaSettings Spda { get; set; } = new();
    public GreenRoofSettings GreenRoof { get; set; } = new();
    public InvertedRoofSettings InvertedRoof { get; set; } = new();
    public GeneralSettings General { get; set; } = new();

    public string ToJson() => JsonSerializer.Serialize(this, Json.Options);
    public static CoverTemplate FromJson(string json)
    {
        try { return JsonSerializer.Deserialize<CoverTemplate>(json, Json.Options) ?? new CoverTemplate(); }
        catch { return new CoverTemplate(); }
    }
    public CoverTemplate Clone() => FromJson(ToJson());

    /// <summary>Retorna as configurações de uma ferramenta pelo nome da propriedade.</summary>
    public ToolSettings Get(string name) => (ToolSettings)GetType().GetProperty(name)?.GetValue(this);
    public void Set(string name, ToolSettings s) => GetType().GetProperty(name)?.SetValue(this, s);

    /// <summary>Mantém consistentes os campos repetidos entre ferramentas (beiral, telha).</summary>
    public void Sync()
    {
        Covering.Overhang = Framing.Overhang;
        Drainage.Overhang = Framing.Overhang;
        Ventilation.Overhang = Framing.Overhang;
        Framing.Tile = Covering.Tile;
    }
}
