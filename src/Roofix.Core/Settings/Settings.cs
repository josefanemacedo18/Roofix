using System.Text.Json;
using Roofix.Core.Generation;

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
    /// <summary>Fonte de opções: "profiles", "profiles:Madeira", "tiles", "gutters", "downpipes", "layers:Forro", "wood", "steel", "levels", "roofTypes", "wallTypes".</summary>
    public string Choices { get; set; }
    public bool Advanced { get; set; }
    public int Order { get; set; }
    public FieldAttribute(string label, string group, string help) { Label = label; Group = group; Help = help; }
}

public enum StructuralSystem { Madeira, AcoLeve, AcoLaminado, Misto }
public enum TrussType { Howe, Pratt, Fink, Warren, Pendural }
/// <summary>Como as terças são apoiadas.</summary>
public enum SupportMode { Tesouras, PontaletesSobreLaje, Paredes }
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

/// <summary>Como o gerador trata as seções das peças.</summary>
public enum SectionMode { Manual, Indicar, Aplicar }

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

    [Field("Seção das peças", "Sistema", "Manual: usa os perfis escolhidos. Indicar: gera com os perfis escolhidos e informa a seção ideal de cada peça. Aplicar: usa automaticamente a menor seção que atende às verificações (NBR 7190 / NBR 8800 / NBR 14762).", Order = 6)]
    public SectionMode Sections { get; set; } = SectionMode.Indicar;
    [Field("Peças como famílias do Revit", "Sistema", "Desligado (recomendado): cada peça é uma forma direta já cortada, criada em segundos. Ligado: cada peça diferente vira uma família 'Roofix …' (mais lento: o Revit cria um arquivo de família por peça distinta).", Order = 8, Advanced = true)]
    public bool AsFamilies { get; set; } = false;
    [Field("Utilização alvo", "Sistema", "Folga desejada na seção ideal (1,00 = no limite).", Min = 0.5, Max = 1, Order = 7, Advanced = true)]
    public double TargetUtilization { get; set; } = 0.90;

    [Field("Apoio das terças", "Tesouras", "Tesouras: tesouras inteiras na zona da cumeeira e meias-tesouras nos espigões. Pontaletes sobre laje: terças sobre pontaletes apoiados na laje (comum em casas com laje). Paredes: terças apoiadas direto em paredes/oitões.", Order = 9)]
    public SupportMode Support { get; set; } = SupportMode.Tesouras;
    /// <summary>Compatibilidade: false equivale a "Paredes".</summary>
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

    [Field("Perfil dos pontaletes", "Pontaletes", "Peças verticais que levam a carga das terças até a laje.", Choices = "profiles", Order = 19)]
    public string PostProfile { get; set; } = "Pontalete 7,5x7,5";
    [Field("Espaçamento dos pontaletes", "Pontaletes", "Distância máxima entre pontaletes ao longo da terça (vão da terça).", Unit = "m", Min = 0.5, Max = 4, Order = 19)]
    public double PostSpacing { get; set; } = 2.0;
    [Field("Altura da terça sobre a laje no beiral", "Pontaletes", "Folga entre a laje e a face inferior da terça da linha das paredes (calço/pontalete curto).", Unit = "m", Min = 0.02, Max = 1.5, Order = 19)]
    public double PostMinHeight { get; set; } = 0.25;
    [Field("Cota da laje", "Pontaletes", "Cota absoluta da face superior da laje. Vazio = calculada pela altura da terça no beiral.", Unit = "m", Order = 19, Advanced = true)]
    public double SlabElevation { get; set; } = double.NaN;
    [Field("Mãos-francesas", "Pontaletes", "Escoras inclinadas entre pontalete e terça quando o pontalete passa de 1,2 m.", Order = 19)]
    public bool KneeBraces { get; set; } = true;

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

    [Field("Testeira", "Caibros e ripas", "Tábua pregada na ponta dos caibros no beiral e nas empenas (acabamento do beiral).", Order = 36)]
    public bool Fascia { get; set; } = true;
    [Field("Perfil da testeira", "Caibros e ripas", "Tábua da testeira.", Choices = "profiles", Order = 37)]
    public string FasciaProfile { get; set; } = "Tábua 2,5x15";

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

public enum TileRepresentation { Telhas3D, Textura }

public sealed class CoveringSettings : ToolSettings
{
    [Field("Telha", "Telhas", "Modelo do catálogo: define perfil, galga, inclinação mínima, peso e peças por m².", Choices = "tiles", Order = 1)]
    public string Tile { get; set; } = "Cerâmica Romana";
    [Field("Representação", "Telhas", "Telhas 3D: fiadas com o perfil real (mais realista). Textura: material com o desenho da telha aplicado à face (mais leve).", Order = 2)]
    public TileRepresentation Representation { get; set; } = TileRepresentation.Telhas3D;
    [Field("Nível de detalhe", "Telhas", "Leve: menos pontos por onda (arquivo menor). Alto: curvas mais suaves para vistas próximas e renderização.", Order = 3)]
    public DetailLevel Detail { get; set; } = DetailLevel.Normal;
    [Field("Avanço da telha no beiral", "Telhas", "Quanto a primeira fiada avança além da borda do telhado (pingadeira sobre a calha). Vazio/0 = valor da telha.", Unit = "m", Min = 0, Max = 0.3, Order = 4)]
    public double EaveProjection { get; set; } = double.NaN;
    [Field("Galga", "Telhas", "Comprimento útil por fiada (distância entre ripas). NaN = valor do fabricante.", Unit = "m", Min = 0.1, Max = 12, Order = 5, Advanced = true)]
    public double Gauge { get; set; } = double.NaN;
    [Field("Perda", "Quantitativos", "Acréscimo para cortes e quebras.", Unit = "%", Min = 0, Max = 50, Order = 6)]
    public double WastePct { get; set; } = 5;
    [Field("Rufos em aberturas existentes", "Quantitativos", "Conta rufo e selante ao redor de claraboias, chaminés e aberturas já existentes no telhado.", Order = 7)]
    public bool OpeningFlashings { get; set; } = true;
    [Field("Subcobertura", "Camadas", "Manta sob a telha. Vazio = nenhuma.", Choices = "layers:Subcobertura", Order = 10)]
    public string Underlay { get; set; } = "Manta aluminizada";
    [Field("Isolante térmico", "Camadas", "Vazio = nenhum.", Choices = "layers:Isolante", Order = 11)]
    public string Insulation { get; set; } = "";
    [Field("Isolamento acústico", "Camadas", "Vazio = nenhum.", Choices = "layers:Acustico", Order = 12)]
    public string Acoustic { get; set; } = "";
    [Field("Deck para shingle", "Camadas", "Usado automaticamente quando a telha é shingle.", Choices = "layers:Deck", Order = 13)]
    public string Deck { get; set; } = "Chapa OSB 11mm";
    [Field("Beiral", "Camadas", "Usado para descontar o beiral da área de isolamento sob o telhado.", Unit = "m", Min = 0, Max = 3, Order = 25)]
    public double Overhang { get; set; } = 0.6;
}

public sealed class RidgeSettings : ToolSettings
{
    [Field("Cumeeiras", "Peças", "Gera as peças sobre as cumeeiras (arestas horizontais entre águas).", Order = 1)]
    public bool Ridges { get; set; } = true;
    [Field("Espigões", "Peças", "Gera as peças sobre os espigões (arestas inclinadas entre águas).", Order = 2)]
    public bool Hips { get; set; } = true;
    [Field("Perfil da peça", "Peças", "Automático = o indicado para a telha escolhida.", Order = 3)]
    public RidgeChoice Profile { get; set; } = RidgeChoice.Automatico;
    [Field("Comprimento útil da peça", "Peças", "NaN = valor da telha.", Unit = "m", Min = 0.1, Max = 3, Order = 4, Advanced = true)]
    public double UsefulLength { get; set; } = double.NaN;
    [Field("Sobreposição entre peças", "Peças", "Trecho em que uma peça cobre a outra.", Unit = "m", Min = 0, Max = 0.3, Order = 5)]
    public double Overlap { get; set; } = 0.07;
    [Field("Arremates de ponta", "Peças", "Peças de arremate nas pontas da cumeeira (empenas) e no pé dos espigões.", Order = 6)]
    public bool EndCaps { get; set; } = true;
    [Field("Capas nas empenas", "Peças", "Arremate das empenas (bordas inclinadas livres) com capas cerâmicas emboçadas, como na obra. Só para telhas cerâmicas e de concreto.", Order = 7)]
    public bool RakeCaps { get; set; } = true;
    [Field("Emboço (argamassa)", "Peças", "Cordão de argamassa sob as abas da cumeeira (telhas cerâmicas e de concreto).", Order = 7)]
    public bool Mortar { get; set; } = true;
    [Field("Nível de detalhe", "Peças", "Leve: menos segmentos nas curvas.", Order = 8)]
    public DetailLevel Detail { get; set; } = DetailLevel.Normal;
}

public enum RidgeChoice { Automatico, Capa, Angular, Trapezoidal, Plana }

// ============================ M5 ============================
public sealed class DrainageSettings : ToolSettings
{
    [Field("Beirais com calha (sem seleção)", "Calhas", "Usado quando nenhuma borda é clicada: lados que recebem calha (Frente = -Y do projeto).", Order = 1)]
    public SideFilter Sides { get; set; } = SideFilter.Todos;
    [Field("Calha", "Calhas", "Modelo de calha.", Choices = "gutters", Order = 2)]
    public string Gutter { get; set; } = "Retangular galvanizada 15×10";
    [Field("Declividade da calha", "Calhas", "Mínimo recomendado 0,5% (NBR 10844).", Unit = "%", Min = 0.1, Max = 5, Order = 3)]
    public double SlopePct { get; set; } = 0.5;
    [Field("Intensidade de chuva", "Calhas", "Intensidade pluviométrica de projeto do local.", Unit = "mm/h", Min = 50, Max = 400, Order = 4)]
    public double RainIntensity { get; set; } = 150;
    [Field("Ajustar automaticamente", "Calhas", "Aumenta o número de condutores até a calha comportar a vazão.", Order = 5)]
    public bool AutoAdjust { get; set; } = true;
    [Field("Afastamento da calha abaixo do beiral", "Calhas", "Distância vertical entre beiral e topo da calha.", Unit = "m", Min = 0, Max = 0.3, Order = 6, Advanced = true)]
    public double GutterDrop { get; set; } = 0.03;
    [Field("Largura da boca", "Dimensões da calha", "NaN = do catálogo. Ajuste para fazer a calha sob medida.", Unit = "m", Min = 0.06, Max = 1.2, Order = 7)]
    public double Width { get; set; } = double.NaN;
    [Field("Altura", "Dimensões da calha", "NaN = do catálogo.", Unit = "m", Min = 0.04, Max = 0.8, Order = 8)]
    public double Depth { get; set; } = double.NaN;
    [Field("Espessura da chapa", "Dimensões da calha", "NaN = do catálogo (#26 = 0,50 mm; #24 = 0,65 mm).", Unit = "m", Min = 0.0003, Max = 0.15, Order = 9, Advanced = true)]
    public double Thickness { get; set; } = double.NaN;
    [Field("Aba traseira (sob a telha)", "Dimensões da calha", "NaN = do catálogo.", Unit = "m", Min = 0, Max = 0.5, Order = 15, Advanced = true)]
    public double BackFlange { get; set; } = double.NaN;
    [Field("Friso frontal", "Dimensões da calha", "Diâmetro do enrolado da borda. NaN = do catálogo; 0 = sem friso.", Unit = "m", Min = 0, Max = 0.04, Order = 16, Advanced = true)]
    public double Bead { get; set; } = double.NaN;
    [Field("Nível de detalhe", "Dimensões da calha", "Leve: menos segmentos nas curvas.", Order = 17)]
    public DetailLevel Detail { get; set; } = DetailLevel.Normal;
    [Field("Condutor", "Condutores", "Modelo de condutor vertical.", Choices = "downpipes", Order = 10)]
    public string Downpipe { get; set; } = "Condutor PVC Ø100";
    [Field("Espaçamento máximo entre condutores", "Condutores", "Limite de distância entre descidas.", Unit = "m", Min = 2, Max = 60, Order = 11)]
    public double MaxDownpipeSpacing { get; set; } = 15;
    [Field("Seção de condutor por m² (regra prática)", "Condutores", "cm² de condutor por m² de área de contribuição.", Unit = "cm²/m²", Min = 0.3, Max = 3, Order = 12, Advanced = true)]
    public double DownpipeCm2PerM2 { get; set; } = 1.0;
    [Field("Cota de chegada dos condutores", "Condutores", "Relativa ao nível de referência. NaN = térreo do projeto.", Unit = "m", Order = 13)]
    public double DownpipeBottom { get; set; } = double.NaN;
    [Field("Condutor encostado na parede", "Condutores", "Desce do bocal, desvia até a parede com duas conexões e segue junto a ela (calha de beiral afastada da parede). Clique na parede ao indicar o condutor para fixar a face.", Order = 14)]
    public bool DownpipeToWall { get; set; } = true;
    [Field("Conexão do desvio", "Condutores", "Peça usada nas duas mudanças de direção entre o bocal e a parede. Joelho 60° é o padrão das linhas de PVC pluvial; joelho 90° faz um trecho horizontal sob o beiral.", Order = 15)]
    public DownpipeBend Bend { get; set; } = DownpipeBend.Joelho60;
    [Field("Pé do condutor", "Condutores", "Arremate na chegada: curva de saída (despeja afastado da parede), joelho 90° enterrado até a caixa de areia, direto na caixa/ralo ou livre.", Order = 16)]
    public DownpipeFoot Foot { get; set; } = DownpipeFoot.CurvaDeSaida;
    [Field("Braçadeiras a cada", "Condutores", "Espaçamento máximo das abraçadeiras no trecho vertical (fabricantes de PVC: até 1,5 m).", Unit = "m", Min = 0.5, Max = 3, Order = 18)]
    public double ClampSpacing { get; set; } = 1.5;
    [Field("Folga do condutor à parede", "Condutores", "Distância livre entre a face do condutor e a parede.", Unit = "m", Min = 0, Max = 0.2, Order = 19, Advanced = true)]
    public double WallGap { get; set; } = 0.025;
    [Field("Comprimento da barra", "Condutores", "Barras comerciais (3 m no PVC): define as luvas de emenda.", Unit = "m", Min = 1, Max = 6, Order = 19, Advanced = true)]
    public double PipeLength { get; set; } = 3.0;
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
    [Field("Contrarufo na calha de platibanda", "Rufos e acabamentos", "Chapa embutida na platibanda cobrindo a aba de encosto da calha (impede a água de escorrer por trás).", Order = 33)]
    public bool Counterflashing { get; set; } = true;
    [Field("Desenvolvimento do rufo", "Rufos e acabamentos", "Largura da chapa do rufo.", Unit = "m", Min = 0.1, Max = 1.5, Order = 32)]
    public double FlashingWidth { get; set; } = 0.30;
    [Field("Beiral", "Rufos e acabamentos", "Largura do beiral.", Unit = "m", Min = 0, Max = 3, Order = 36)]
    public double Overhang { get; set; } = 0.6;
    [Field("Pingadeira de beiral", "Rufos e acabamentos", "Chapa de pingadeira ao longo dos beirais.", Order = 37)]
    public bool DripEdge { get; set; } = false;
}

public enum DownpipeBend { Curva45, Joelho60, Joelho90 }
public enum DownpipeFoot { CurvaDeSaida, JoelhoParaCaixa, CaixaDeAreia, Livre }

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
    [Field("Aplicar camadas no tipo do Revit", "Camadas", "Acrescenta impermeabilização e proteção às camadas do tipo de laje/telhado (cria um tipo derivado).", Order = 30)]
    public bool ApplyLayersToType { get; set; } = true;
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

// ============================ M10 ============================
public sealed class GreenRoofSettings : ToolSettings
{
    [Field("Espessura do substrato", "Telhado verde", "Extensivo: 8–15 cm; intensivo: > 20 cm.", Unit = "m", Min = 0.03, Max = 1.5, Order = 1)]
    public double SubstrateThickness { get; set; } = 0.10;
    [Field("Densidade saturada do substrato", "Telhado verde", "Peso específico saturado.", Unit = "kg/m³", Min = 500, Max = 2200, Order = 2)]
    public double SubstrateDensity { get; set; } = 1400;
    [Field("Carga admissível", "Telhado verde", "Carga máxima admitida pela estrutura (para alerta).", Unit = "kN/m²", Min = 0.5, Max = 50, Order = 3)]
    public double AllowableLoad { get; set; } = 3.0;
    [Field("Aplicar camadas no tipo do Revit", "Telhado verde", "Acrescenta as camadas do telhado verde ao tipo da laje/telhado (cria um tipo derivado).", Order = 4)]
    public bool ApplyLayersToType { get; set; } = true;
}

public sealed class InvertedRoofSettings : ToolSettings
{
    [Field("Isolante", "Cobertura invertida", "Isolante sobre a impermeabilização.", Choices = "layers:Isolante", Order = 1)]
    public string Insulation { get; set; } = "XPS 50mm";
    [Field("Espessura do lastro", "Cobertura invertida", "Brita ou placas.", Unit = "m", Min = 0.02, Max = 0.3, Order = 2)]
    public double BallastThickness { get; set; } = 0.05;
    [Field("Aplicar camadas no tipo do Revit", "Cobertura invertida", "Acrescenta isolante e lastro ao tipo da laje (cria um tipo derivado).", Order = 3)]
    public bool ApplyLayersToType { get; set; } = true;
}

// ============================ M11/M14/M16 ============================
public enum DetailCut { Beiral, Platibanda, Cumeeira, Transversal }
public enum DetailMode { DesenhoComHachuras, CorteDoModelo }
public enum DetailSlab { ConformeEstrutura, ComLaje, SemLaje }
public enum DetailStyle { Linhas, Sombreado, CoresConsistentes, Realista }

/// <summary>Corte de detalhamento gerado a partir do modelo (sem textos nem cotas).</summary>
public sealed class DetailSettings : ToolSettings
{
    [Field("Forma do detalhe", "Corte", "Desenho com hachuras: vista de desenho 2D montada peça a peça (alvenaria, concreto, madeira, telha, calha…) com as penas da NBR 6492. Corte do modelo: vista de corte do 3D gerado.", Order = 0)]
    public DetailMode Mode { get; set; } = DetailMode.DesenhoComHachuras;
    [Field("Tipo de corte", "Corte", "Beiral (com calha e forro), Platibanda (calha de platibanda, rufo e contrarrufo), Cumeeira (com emboçamento) ou Transversal (só corte do modelo).", Order = 1)]
    public DetailCut Cut { get; set; } = DetailCut.Beiral;
    [Field("Escala 1:", "Corte", "Escala da vista.", Min = 1, Max = 500, Order = 2)]
    public int Scale { get; set; } = 10;
    [Field("Estilo visual", "Corte", "Estilo de exibição da vista.", Order = 3)]
    public DetailStyle Style { get; set; } = DetailStyle.Sombreado;
    [Field("Profundidade da vista", "Corte", "Quanto o corte enxerga além do plano de corte.", Unit = "m", Min = 0.05, Max = 20, Order = 4)]
    public double Depth { get; set; } = 0.6;
    [Field("Margem do recorte", "Corte", "Folga em volta do detalhe (beiral/cumeeira).", Unit = "m", Min = 0.05, Max = 5, Order = 5)]
    public double Margin { get; set; } = 0.35;
    [Field("Modelo de vista", "Corte", "Modelo de vista aplicado ao corte (vazio = nenhum).", Choices = "viewTemplates", Order = 6)]
    public string ViewTemplate { get; set; } = "";
    [Field("Esconder anotações", "Corte", "Corte do modelo: oculta níveis, eixos, cortes e cotas na vista (o detalhe sai limpo, sem textos).", Order = 7)]
    public bool HideAnnotations { get; set; } = true;
    [Field("Textos e cotas", "Desenho", "Inclui a nomenclatura das peças com chamadas, a inclinação e as cotas principais. Desligado = só o desenho, para anotar no seu padrão.", Order = 10)]
    public bool Annotate { get; set; } = false;
    [Field("Espessura da parede", "Desenho", "Parede acabada (alvenaria + reboco).", Unit = "m", Min = 0.08, Max = 0.5, Order = 11)]
    public double WallThickness { get; set; } = 0.15;
    [Field("Laje", "Desenho", "Conforme a estrutura: laje quando o madeiramento está em pontaletes sobre laje.", Order = 12)]
    public DetailSlab Slab { get; set; } = DetailSlab.ConformeEstrutura;
    [Field("Espessura da laje", "Desenho", "", Unit = "m", Min = 0.06, Max = 0.4, Order = 13)]
    public double SlabThickness { get; set; } = 0.10;
    [Field("Altura da platibanda", "Desenho", "Acima da laje (aumentada se necessário para cobrir o telhado).", Unit = "m", Min = 0.3, Max = 3, Order = 14)]
    public double ParapetHeight { get; set; } = 0.80;
    [Field("Forro do beiral", "Desenho", "Lambri sob os caibros, da parede à testeira.", Order = 15)]
    public bool Soffit { get; set; } = true;
    [Field("Calha no beiral", "Desenho", "Calha suspensa presa na testeira (modelo das configurações de calhas).", Order = 16)]
    public bool EaveGutter { get; set; } = true;
    [Field("Manta e contrarripa", "Desenho", "Subcobertura sobre os caibros com contrarripa (ventila e drena sob as telhas).", Order = 17)]
    public bool Underlay { get; set; } = true;
}

public sealed class GeneralSettings : ToolSettings
{
    [Field("Atualização automática", "Geral", "Regenera lotes quando o telhado muda.", Order = 1)]
    public bool AutoRegenerate { get; set; } = false;
    [Field("Modelo de família (.rft)", "Geral", "Modelo usado para criar as famílias das peças. Vazio = 'Modelo genérico métrico' da instalação do Revit.", Order = 2, Advanced = true)]
    public string FamilyTemplate { get; set; } = "";
    [Field("Nível de detalhe do modelo", "Geral", "Leve: curvas com poucos segmentos e telhas mais simples (arquivo menor, vistas rápidas). Médio: equilíbrio. Detalhado: curvas suaves para renderização e vistas próximas.", Order = 3)]
    public DetailLevel ModelDetail { get; set; } = DetailLevel.Normal;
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
    public FramingSettings Framing { get; set; } = new();
    public CoveringSettings Covering { get; set; } = new();
    public RidgeSettings Ridge { get; set; } = new();
    public DrainageSettings Drainage { get; set; } = new();
    public FlatRoofSettings FlatRoof { get; set; } = new();
    public ParapetSettings Parapet { get; set; } = new();
    public LanternSettings Lantern { get; set; } = new();
    public VentilationSettings Ventilation { get; set; } = new();
    public GreenRoofSettings GreenRoof { get; set; } = new();
    public InvertedRoofSettings InvertedRoof { get; set; } = new();
    public DetailSettings Detail { get; set; } = new();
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
