using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using Roofix.Core.Engine;
using Roofix.Core.Generation;
using Roofix.Revit.Commands;
using Roofix.Revit.Infrastructure;
using Roofix.Revit.Services;
using Roofix.Revit.UI;
using WColor = System.Windows.Media.Color;

namespace Roofix.Revit;

/// <summary>Aplicação: fita "Roofix", painel lateral e atualização automática dos lotes.</summary>
public sealed class App : IExternalApplication
{
    public static readonly DockablePaneId PaneId = new(new Guid("6C3E0F55-8E2B-4B7A-9D41-5A0F2C0E9201"));
    /// <summary>Verdadeiro enquanto o próprio Roofix altera o modelo (o atualizador ignora).</summary>
    public static bool Suppress { get; set; }

    static RoofUpdater _updater;
    static InfoPane _pane;
    static readonly HashSet<(string Doc, string Roof)> Pending = new();
    static readonly object Gate = new();

    public Result OnStartup(UIControlledApplication app)
    {
        try
        {
            BuildRibbon(app);
            _pane = new InfoPane();
            app.RegisterDockablePane(PaneId, "Roofix", _pane);
            app.SelectionChanged += OnSelectionChanged;
            _updater = new RoofUpdater(app.ActiveAddInId);
            if (!UpdaterRegistry.IsUpdaterRegistered(_updater.GetUpdaterId()))
            {
                UpdaterRegistry.RegisterUpdater(_updater, true);
                var filter = new ElementMulticategoryFilter(new[] { BuiltInCategory.OST_Roofs, BuiltInCategory.OST_Floors });
                UpdaterRegistry.AddTrigger(_updater.GetUpdaterId(), filter, Element.GetChangeTypeGeometry());
            }
            app.Idling += OnIdling;
            return Result.Succeeded;
        }
        catch (Exception ex)
        {
            Session.Log("Startup: " + ex);
            TaskDialog.Show("Roofix", "Falha ao iniciar o Roofix: " + ex.Message);
            return Result.Failed;
        }
    }

    public Result OnShutdown(UIControlledApplication app)
    {
        try
        {
            app.Idling -= OnIdling;
            app.SelectionChanged -= OnSelectionChanged;
            if (_updater != null && UpdaterRegistry.IsUpdaterRegistered(_updater.GetUpdaterId())) UpdaterRegistry.UnregisterUpdater(_updater.GetUpdaterId());
            Session.Usage.Save(Session.UsageFile);
        }
        catch { }
        return Result.Succeeded;
    }

    // ───────────────────────── fita ─────────────────────────

    static void BuildRibbon(UIControlledApplication app)
    {
        const string tab = "Roofix";
        try { app.CreateRibbonTab(tab); } catch { /* já existe */ }
        var asm = Assembly.GetExecutingAssembly().Location;
        var avail = typeof(ProjectAvailability).FullName;

        PushButtonData B<T>(string text, string tip, string glyph, WColor color, string longTip = null) where T : IExternalCommand
        {
            var d = new PushButtonData(typeof(T).Name, text, asm, typeof(T).FullName)
            {
                ToolTip = tip,
                LongDescription = longTip,
                LargeImage = Icon(glyph, color, 32),
                Image = Icon(glyph, color, 16),
                AvailabilityClassName = avail
            };
            return d;
        }
        PushButtonData T<TC>(string id, string glyph, WColor color) where TC : IExternalCommand
        {
            var info = Tools.Get(id);
            return B<TC>(info.Label, info.Description, glyph, color, info.Prompt != null ? "Depois de selecionar o telhado: " + info.Prompt + " (ESC para terminar)." : null);
        }

        var brown = WColor.FromRgb(0x8A, 0x3B, 0x12);
        var wood = WColor.FromRgb(0xA0, 0x6A, 0x2C);
        var tile = WColor.FromRgb(0xC0, 0x4A, 0x20);
        var water = WColor.FromRgb(0x1E, 0x6F, 0xB8);
        var slab = WColor.FromRgb(0x55, 0x6B, 0x7A);
        var open = WColor.FromRgb(0x2A, 0x8C, 0x9E);
        var safe = WColor.FromRgb(0xD9, 0x8E, 0x04);
        var equip = WColor.FromRgb(0x4E, 0x5B, 0x9C);
        var green = WColor.FromRgb(0x2E, 0x7D, 0x32);
        var gray = WColor.FromRgb(0x55, 0x55, 0x55);

        var p1 = app.CreateRibbonPanel(tab, "Início");
        p1.AddItem(B<CmdGerarTudo>("Gerar\ntudo", "Gera a cobertura completa com um clique: estrutura, telhamento, calhas, ventilação e segurança, a partir de um modelo pronto ou de um comando em português.", "★", brown));
        p1.AddItem(B<CmdGerarTelhado>("Gerar\ntelhado", "Cria telhados nativos (1, 2, 4 águas, mansarda, shed, curvo) a partir de paredes ou linhas.", "⌂", brown));

        var p2 = app.CreateRibbonPanel(tab, "Estrutura");
        p2.AddItem(T<CmdEstrutura>(Tools.Estrutura, "▲", wood));
        p2.AddItem(B<CmdOtimizar>("Sugerir\nalternativas", "Compara sistemas, espaçamentos e tipos de tesoura e sugere a opção mais econômica que atende.", "$", wood));

        var p3 = app.CreateRibbonPanel(tab, "Cobertura");
        p3.AddItem(T<CmdCobertura>(Tools.Cobertura, "≋", tile));
        p3.AddItem(T<CmdDrenagem>(Tools.Drenagem, "⌄", water));
        p3.AddStackedItems(T<CmdLanternim>(Tools.Lanternim, "⌂", open), T<CmdVentilacao>(Tools.Ventilacao, "~", open), T<CmdPassagens>(Tools.Passagens, "○", open));
        p3.AddItem(T<CmdClaraboia>(Tools.Claraboia, "□", open));

        var p4 = app.CreateRibbonPanel(tab, "Laje");
        p4.AddItem(T<CmdLaje>(Tools.Laje, "▭", slab));
        p4.AddStackedItems(T<CmdPlatibanda>(Tools.Platibanda, "▐", slab), T<CmdTelhadoVerde>(Tools.TelhadoVerde, "♣", green), T<CmdInvertida>(Tools.Invertida, "≡", slab));

        var p5 = app.CreateRibbonPanel(tab, "Segurança");
        var sp = (PulldownButton)p5.AddItem(new PulldownButtonData("RoofixSeguranca", "Segurança") { LargeImage = Icon("!", safe, 32), Image = Icon("!", safe, 16), ToolTip = "Linha de vida, ancoragens, guarda-corpo, escada, alçapão e passarelas (NR-35)." });
        sp.AddPushButton(T<CmdLinhaDeVida>(Tools.LinhaDeVida, "—", safe));
        sp.AddPushButton(T<CmdAncoragens>(Tools.Ancoragens, "●", safe));
        sp.AddPushButton(T<CmdGuardaCorpo>(Tools.GuardaCorpo, "╥", safe));
        sp.AddPushButton(T<CmdEscada>(Tools.Escada, "#", safe));
        sp.AddPushButton(T<CmdAlcapao>(Tools.Alcapao, "▣", safe));
        sp.AddPushButton(T<CmdPassarela>(Tools.Passarela, "=", safe));

        var p6 = app.CreateRibbonPanel(tab, "Equipamentos");
        p6.AddItem(T<CmdFotovoltaico>(Tools.Fotovoltaico, "☀", equip));
        var ep = (PulldownButton)p6.AddItem(new PulldownButtonData("RoofixEquip", "Equipamentos") { LargeImage = Icon("⚙", equip, 32), Image = Icon("⚙", equip, 16), ToolTip = "Caixa d'água, ar-condicionado, mastros e SPDA." });
        ep.AddPushButton(T<CmdCaixaDagua>(Tools.CaixaDagua, "▤", equip));
        ep.AddPushButton(T<CmdArCondicionado>(Tools.ArCondicionado, "❄", equip));
        ep.AddPushButton(T<CmdMastro>(Tools.Mastro, "|", equip));
        ep.AddPushButton(T<CmdSpda>(Tools.Spda, "ϟ", equip));

        var p7 = app.CreateRibbonPanel(tab, "Resultados");
        p7.AddItem(B<CmdQuantitativos>("Quanti-\ntativos", "Quantitativos, custos, romaneio de peças, plano de corte, etapas e exportação (Excel, PDF, CSV, JSON, DSTV). Selecione um telhado para filtrar.", "Σ", green));
        p7.AddItem(B<CmdValidar>("Validar", "Verifica inclinações, dimensionamento, completude, NR-35, colisões e regras do escritório; checklist da obra.", "✓", green));
        p7.AddStackedItems(
            B<CmdLotes>("Lotes", "Regenerar, selecionar, isolar, travar ou excluir o que foi gerado.", "≣", gray),
            B<CmdRegenerar>("Regenerar", "Regenera os lotes do telhado selecionado (ou de todo o projeto) após alterações.", "↻", gray),
            B<CmdColorir>("Colorir utilização", "Colore as peças pela utilização estrutural na vista ativa.", "◐", gray));
        p7.AddItem(B<CmdTravar>("Travar /\ndestravar", "Protege peças editadas manualmente contra a regeneração.", "⊡", gray));

        var p8 = app.CreateRibbonPanel(tab, "Configurar");
        p8.AddItem(B<CmdConfiguracoes>("Configu-\nrações", "Configurações do projeto e modelos de cobertura (salvar, aplicar, compartilhar).", "⚙", gray));
        var cat = B<CmdCatalogo>("Catálogo", "Perfis, telhas, calhas, camadas, preços e mão de obra.", "☰", gray);
        cat.AvailabilityClassName = null;
        var pane = B<CmdPainel>("Painel", "Mostra/oculta o painel com informações da peça selecionada.", "▯", gray);
        pane.AvailabilityClassName = null;
        var about = B<CmdSobre>("Sobre", "Versão e informações.", "i", gray);
        about.AvailabilityClassName = null;
        p8.AddStackedItems(cat, pane, about);
    }

    /// <summary>Ícone desenhado em tempo de execução (quadrado arredondado com símbolo).</summary>
    public static BitmapSource Icon(string glyph, WColor color, int size)
    {
        const double dpi = 96;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            var r = size * 0.18;
            dc.DrawRoundedRectangle(new SolidColorBrush(color), null, new Rect(0.5, 0.5, size - 1, size - 1), r, r);
            var ft = new System.Windows.Media.FormattedText(glyph, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI Symbol"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), size * 0.62, Brushes.White, 1.0);
            dc.DrawText(ft, new System.Windows.Point((size - ft.Width) / 2, (size - ft.Height) / 2));
        }
        var bmp = new RenderTargetBitmap(size, size, dpi, dpi, PixelFormats.Pbgra32);
        bmp.Render(dv);
        bmp.Freeze();
        return bmp;
    }

    // ───────────────────────── painel ─────────────────────────

    static void OnSelectionChanged(object sender, Autodesk.Revit.UI.Events.SelectionChangedEventArgs e)
    {
        try
        {
            if (_pane == null || !_pane.IsVisible) return;
            var doc = e.GetDocument();
            var ids = e.GetSelectedElements();
            _pane.Update(doc, ids);
        }
        catch (Exception ex) { Session.Log("Painel: " + ex.Message); }
    }

    // ───────────────────────── atualização automática ─────────────────────────

    internal static void MarkChanged(Document doc, string roofUid)
    {
        lock (Gate) Pending.Add((doc.PathName + "|" + doc.Title, roofUid));
    }

    static void OnIdling(object sender, IdlingEventArgs e)
    {
        if (Pending.Count == 0 || Suppress) return;
        var uiapp = sender as UIApplication;
        var doc = uiapp?.ActiveUIDocument?.Document;
        if (doc == null || doc.IsReadOnly || doc.IsModifiable) return;
        var key = doc.PathName + "|" + doc.Title;
        List<string> roofs;
        lock (Gate)
        {
            roofs = Pending.Where(p => p.Doc == key).Select(p => p.Roof).Distinct().ToList();
            Pending.RemoveWhere(p => p.Doc == key);
        }
        if (roofs.Count == 0) return;
        try
        {
            var pd = Storage.Load(doc);
            if (!Storage.Template(pd).General.AutoRegenerate) return;
            var lots = pd.Lots.Where(l => roofs.Contains(l.RoofId)).ToList();
            if (lots.Count == 0) return;
            Suppress = true;
            using var t = new Transaction(doc, "Roofix: atualização automática");
            WarningSwallower.Attach(t);
            t.Start();
            var rep = Workflow.Regenerate(doc, Workflow.Ordered(lots), pd);
            Storage.Save(doc, pd);
            t.Commit();
            Session.Log("Atualização automática: " + rep);
        }
        catch (Exception ex) { Session.Log("Atualização automática: " + ex); }
        finally { Suppress = false; }
    }
}

/// <summary>Registra telhados/pisos alterados; a regeneração acontece no Idling (fora do atualizador).</summary>
public sealed class RoofUpdater : IUpdater
{
    readonly UpdaterId _id;
    public RoofUpdater(AddInId addin) => _id = new UpdaterId(addin, new Guid("6C3E0F55-8E2B-4B7A-9D41-5A0F2C0E9301"));
    public void Execute(UpdaterData data)
    {
        if (App.Suppress) return;
        var doc = data.GetDocument();
        foreach (var id in data.GetModifiedElementIds())
        {
            var e = doc.GetElement(id);
            if (e is RoofBase || e is Floor) App.MarkChanged(doc, e.UniqueId);
        }
    }
    public UpdaterId GetUpdaterId() => _id;
    public ChangePriority GetChangePriority() => ChangePriority.FloorsRoofsStructuralWalls;
    public string GetUpdaterName() => "Roofix: atualização de coberturas";
    public string GetAdditionalInformation() => "Regenera estrutura, telhamento e demais itens do Roofix quando o telhado muda (opção 'Atualização automática').";
}

/// <summary>Painel lateral: informações da peça ou telhado selecionado.</summary>
public sealed class InfoPane : Page, IDockablePaneProvider
{
    readonly StackPanel _body = new() { Margin = new Thickness(10) };

    public InfoPane()
    {
        Background = Theme.Panel;
        FontFamily = Theme.Font;
        Content = new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Empty();
    }

    public void SetupDockablePane(DockablePaneProviderData data)
    {
        data.FrameworkElement = this;
        data.InitialState = new DockablePaneState { DockPosition = DockPosition.Tabbed, TabBehind = DockablePanes.BuiltInDockablePanes.PropertiesPalette };
        data.VisibleByDefault = false;
    }

    void Empty()
    {
        _body.Children.Clear();
        _body.Children.Add(Theme.Title("Roofix"));
        _body.Children.Add(Theme.Caption("Selecione uma peça gerada ou um telhado para ver informações aqui."));
    }

    readonly Dictionary<string, (DateTime Updated, GenResult R)> _cache = new();
    GenResult Cached(LotRecord lot)
    {
        if (_cache.TryGetValue(lot.Id, out var c) && c.Updated == lot.Updated) return c.R;
        if (_cache.Count > 50) _cache.Clear();
        var r = ResultStore.Deserialize(lot.ResultJson);
        _cache[lot.Id] = (lot.Updated, r);
        return r;
    }

    public void Update(Document doc, ICollection<ElementId> ids)
    {
        _body.Children.Clear();
        _body.Children.Add(Theme.Title("Roofix"));
        if (doc == null || ids == null || ids.Count == 0) { Empty(); return; }
        if (ids.Count > 1)
        {
            int n = ids.Count(i => Storage.Read(doc.GetElement(i)) != null);
            _body.Children.Add(Theme.Caption($"{ids.Count} elementos selecionados, {n} do Roofix."));
            return;
        }
        var e = doc.GetElement(ids.First());
        if (e == null) { Empty(); return; }
        var pd = Storage.Load(doc);
        var tag = Storage.Read(e);
        if (tag != null)
        {
            var lot = pd.Lots.FirstOrDefault(l => l.Id == tag.Lot);
            var g = lot == null ? null : Cached(lot)?.Elements.FirstOrDefault(x => x.Key == tag.Key);
            var kv = new List<KeyValuePair<string, string>>
            {
                new("Lote", lot?.Label ?? "—"),
                new("Peça", g?.Name ?? e.Name),
                new("Função", g?.Role ?? "—"),
                new("Marca", g?.Mark ?? "—"),
                new("Perfil", g?.Profile ?? "—"),
                new("Material", g?.MaterialName ?? "—"),
            };
            if (g != null)
            {
                if (g.AxisLength > 0) kv.Add(new("Comprimento", $"{g.AxisLength:0.00} m"));
                if (g.Utilization > 0) kv.Add(new("Utilização", $"{g.Utilization * 100:0}%"));
            }
            kv.Add(new("Travada", tag.Locked ? "sim — não muda ao regenerar" : "não"));
            _body.Children.Add(Theme.KeyValues(kv));
            if (g?.Utilization > 1) _body.Children.Add(new TextBlock { Text = "⛔ Peça reprovada: aumente o perfil ou reduza o vão/espaçamento.", Foreground = Theme.Error, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
            return;
        }
        if (RoofReader.IsRoofLike(e))
        {
            var lots = pd.Lots.Where(l => l.RoofId == e.UniqueId).ToList();
            _body.Children.Add(Theme.Header(e.Name));
            if (lots.Count == 0) { _body.Children.Add(Theme.Caption("Nenhuma ferramenta aplicada. Use 'Gerar tudo' para começar.")); return; }
            foreach (var l in lots)
            {
                _body.Children.Add(Theme.Header($"{l.Tool}{(l.Errors > 0 ? "  ⛔" : l.Warnings > 0 ? "  ⚠" : "")}"));
                _body.Children.Add(Theme.KeyValues(l.Summary.Take(6)));
            }
            return;
        }
        Empty();
    }
}
