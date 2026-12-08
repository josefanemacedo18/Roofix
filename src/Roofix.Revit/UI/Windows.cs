using System.Collections;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Roofix.Core.Engine;
using Roofix.Core.Export;
using Roofix.Core.Intelligence;
using Roofix.Core.Model;
using Roofix.Core.Quantities;
using Roofix.Core.Settings;
using Roofix.Core.Validation;

namespace Roofix.Revit.UI;

/// <summary>Quantitativos: resumo, itens, romaneio, plano de corte, etapas e exportação.</summary>
public sealed class ResultsWindow : Window
{
    public ResultsWindow(Takeoff t, string title, Action<string, bool> export, Takeoff previous = null)
    {
        Theme.Apply(this, "Quantitativos — " + title, 1100, 720);
        var tabs = new TabControl { Margin = new Thickness(10, 10, 10, 0) };
        var sheets = Exporters.BuildSheets(t, title);
        foreach (var s in sheets) tabs.Items.Add(new TabItem { Header = s.Name, Content = Grid(s) });
        if (previous != null)
        {
            var diff = Validator.Compare(previous, t);
            var s = new Sheet("Comparação com a versão anterior", "Item", "Unidade", "Antes", "Depois", "Diferença", "Diferença (%)");
            foreach (var d in diff) s.Add(d.Item, d.Unit, Math.Round(d.Before, 3), Math.Round(d.After, 3), Math.Round(d.Delta, 3), Math.Round(d.DeltaPct, 1));
            tabs.Items.Add(new TabItem { Header = "Comparar", Content = Grid(s) });
        }
        var dstv = new CheckBox { Content = "Incluir arquivos DSTV (NC1) das peças de aço", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        var bar = Theme.ButtonBar(Theme.Button("Fechar", (_, _) => Close()), Theme.Button("Exportar…", (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Pasta para exportar (Excel, PDF, CSV, JSON)" };
            if (dlg.ShowDialog(this) == true) export(dlg.FolderName, dstv.IsChecked == true);
        }, true, "Exporta XLSX, PDF, CSV e JSON (e DSTV opcional)"));
        bar.Children.Insert(0, dstv); DockPanel.SetDock(dstv, Dock.Left);
        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Bottom);
        root.Children.Add(bar);
        root.Children.Add(tabs);
        Content = root;
    }

    public static DataGrid Grid(Sheet s)
    {
        var dg = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, HeadersVisibility = DataGridHeadersVisibility.Column, GridLinesVisibility = DataGridGridLinesVisibility.Horizontal, HorizontalGridLinesBrush = Theme.Border, RowHeaderWidth = 0 };
        for (int i = 0; i < s.Header.Count; i++)
        {
            var col = new DataGridTextColumn { Header = s.Header[i], Binding = new System.Windows.Data.Binding($"[{i}]") };
            dg.Columns.Add(col);
        }
        var br = CultureInfo.GetCultureInfo("pt-BR");
        dg.ItemsSource = s.Rows.Select(r => r.Select(c => c switch { double d => d.ToString("#,##0.###", br), null => "", _ => c.ToString() }).ToList()).ToList();
        return dg;
    }
}

/// <summary>Validação: alertas, checklist e regras do escritório.</summary>
public sealed class ValidationWindow : Window
{
    public string Rules { get; private set; }
    public ValidationWindow(List<Issue> issues, List<ChecklistItem> checklist, string rules, Action<IEnumerable<string>> select)
    {
        Theme.Apply(this, "Validação", 980, 700);
        Rules = rules ?? "";
        var tabs = new TabControl { Margin = new Thickness(10, 10, 10, 0) };
        var issuesPanel = new StackPanel { Margin = new Thickness(8) };
        foreach (var grp in issues.GroupBy(i => i.Level).OrderByDescending(g => g.Key))
        {
            issuesPanel.Children.Add(Theme.Header($"{Theme.LevelGlyph(grp.Key)} {grp.Key} ({grp.Count()})"));
            foreach (var i in grp)
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
                if (i.ElementKeys.Count > 0 && select != null)
                {
                    var b = Theme.Button("Selecionar", (_, _) => select(i.ElementKeys));
                    DockPanel.SetDock(b, Dock.Right); row.Children.Add(b);
                }
                row.Children.Add(new TextBlock { Text = i.Message + (string.IsNullOrEmpty(i.Suggestion) ? "" : " — " + i.Suggestion), TextWrapping = TextWrapping.Wrap, Foreground = Theme.LevelBrush(i.Level) });
                issuesPanel.Children.Add(row);
            }
        }
        if (issues.Count == 0) issuesPanel.Children.Add(new TextBlock { Text = "✔ Nenhum problema encontrado.", Foreground = Theme.Ok, FontSize = 14 });
        tabs.Items.Add(new TabItem { Header = $"Alertas ({issues.Count})", Content = new ScrollViewer { Content = issuesPanel } });

        var ck = new StackPanel { Margin = new Thickness(8) };
        foreach (var c in checklist)
            ck.Children.Add(new CheckBox { Content = c.Text + (c.Hint != null ? $"  ({c.Hint})" : "") + (c.Automatic ? "" : "  · manual"), IsChecked = c.Done, IsEnabled = !c.Automatic, Margin = new Thickness(0, 3, 0, 3) });
        tabs.Items.Add(new TabItem { Header = "Checklist", Content = new ScrollViewer { Content = ck } });

        var rulesBox = new TextBox { Text = Rules, AcceptsReturn = true, FontFamily = new System.Windows.Media.FontFamily("Consolas"), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, TextWrapping = TextWrapping.NoWrap };
        var help = Theme.Caption("Uma regra por linha: Métrica operador valor : Nível : mensagem. Ex.: Inclinacao >= 30 : Erro : Mínimo do escritório 30%\n" +
            "Métricas: Inclinacao, InclinacaoMax, Area, AreaProjetada, Aguas, AlturaCumeeira, AlturaTotal, Beiral, Utilizacao, AcoKgM2, MadeiraDm3M2, CustoM2, Custo, Dias, Condutores, Tesouras.");
        var rp = new DockPanel { Margin = new Thickness(8) };
        DockPanel.SetDock(help, Dock.Top); rp.Children.Add(help); rp.Children.Add(rulesBox);
        tabs.Items.Add(new TabItem { Header = "Regras do escritório", Content = rp });

        var bar = Theme.ButtonBar(Theme.Button("Fechar", (_, _) => { Rules = rulesBox.Text; DialogResult = true; }, true));
        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Bottom); root.Children.Add(bar); root.Children.Add(tabs);
        Content = root;
    }
}

public sealed class LotRow
{
    public string Id { get; set; }
    public string Ferramenta { get; set; }
    public string Telhado { get; set; }
    public int Elementos { get; set; }
    public string Alertas { get; set; }
    public string Atualizado { get; set; }
    public string Resumo { get; set; }
}

/// <summary>Gerenciador de lotes: regenerar, excluir, isolar, selecionar, travar.</summary>
public sealed class LotsWindow : Window
{
    readonly DataGrid _grid = new() { AutoGenerateColumns = true, IsReadOnly = true, SelectionMode = DataGridSelectionMode.Extended, CanUserAddRows = false, RowHeaderWidth = 0 };
    public string Action { get; private set; }
    public List<string> SelectedIds { get; private set; } = new();

    public LotsWindow(List<LotRow> rows)
    {
        Theme.Apply(this, "Lotes gerados", 1060, 560);
        _grid.ItemsSource = rows;
        _grid.AutoGeneratingColumn += (_, e) => { if (e.PropertyName == "Id") e.Cancel = true; if (e.PropertyName == "Resumo") ((DataGridTextColumn)e.Column).Width = new DataGridLength(1, DataGridLengthUnitType.Star); };
        Button B(string text, string action, string tip, bool primary = false) => Theme.Button(text, (_, _) =>
        {
            SelectedIds = _grid.SelectedItems.Cast<LotRow>().Select(r => r.Id).ToList();
            if (SelectedIds.Count == 0 && action != "regenerar-todos") { Theme.Inform("Selecione um ou mais lotes."); return; }
            if (action == "excluir" && Theme.Ask($"Excluir {SelectedIds.Count} lote(s) e seus elementos (os travados são mantidos)?") != MessageBoxResult.Yes) return;
            Action = action; DialogResult = true;
        }, primary, tip);
        var bar = Theme.ButtonBar(Theme.Button("Fechar", (_, _) => DialogResult = false),
            B("Regenerar todos", "regenerar-todos", "Regenera todos os lotes (ex.: após alterar o telhado)"),
            B("Regenerar", "regenerar", "Regenera os lotes selecionados com as mesmas configurações", true),
            B("Selecionar", "selecionar", "Seleciona os elementos no modelo"),
            B("Isolar", "isolar", "Isola temporariamente na vista ativa"),
            B("Travar", "travar", "Protege os elementos contra regeneração"),
            B("Destravar", "destravar", "Remove a proteção"),
            B("Excluir", "excluir", "Exclui o lote"));
        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Bottom); root.Children.Add(bar);
        var cap = Theme.Caption("Cada ferramenta aplicada sobre um telhado forma um lote. Regenerar mantém as peças iguais, atualiza as alteradas e preserva as travadas.");
        cap.Margin = new Thickness(10, 10, 10, 6);
        DockPanel.SetDock(cap, Dock.Top); root.Children.Add(cap);
        _grid.Margin = new Thickness(10, 0, 10, 0);
        root.Children.Add(_grid);
        Content = root;
    }
}

/// <summary>Assistente "Gerar tudo": modelo pronto, comando em português e ferramentas do conjunto.</summary>
public sealed class AssistantWindow : Window
{
    readonly ComboBox _preset = new() { Margin = new Thickness(0, 0, 0, 8) };
    readonly TextBox _cmd = new() { Height = 60, AcceptsReturn = false, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    readonly TextBlock _understood = new() { Foreground = Theme.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8) };
    readonly Dictionary<string, CheckBox> _checks = new();
    public CoverTemplate Cover { get; private set; }
    public List<string> ToolIds { get; private set; } = new();
    public ParsedCommand Command { get; private set; }

    public AssistantWindow(List<CoverTemplate> presets, CoverTemplate current, IEnumerable<string> defaults, Core.Catalog.Catalog cat, IEnumerable<string> favorites)
    {
        Theme.Apply(this, "Assistente", 760, 720);
        var sp = new StackPanel { Margin = new Thickness(14) };
        sp.Children.Add(Theme.Title("Gerar cobertura completa"));
        sp.Children.Add(Theme.Caption("Escolha um modelo pronto ou escreva o que quer — por exemplo: \"estrutura de aço leve com tesouras a cada 1,2 m, telha shingle, beiral de 80 cm e calhas só na frente\"."));
        sp.Children.Add(Theme.Header("Modelo de cobertura"));
        _preset.Items.Add(new ComboBoxItem { Content = "Configurações atuais do projeto", Tag = current });
        foreach (var p in presets) _preset.Items.Add(new ComboBoxItem { Content = p.Name, Tag = p, ToolTip = p.Description });
        _preset.SelectedIndex = 0;
        sp.Children.Add(_preset);
        sp.Children.Add(Theme.Header("Comando (opcional)"));
        sp.Children.Add(_cmd);
        sp.Children.Add(_understood);
        _cmd.TextChanged += (_, _) =>
        {
            var c = CommandParser.Parse(_cmd.Text, cat);
            _understood.Text = c.IsEmpty ? "" : "Entendido: " + string.Join(" · ", c.Understood);
            foreach (var t in c.Tools) if (_checks.TryGetValue(t, out var cb)) cb.IsChecked = true;
            if (c.All) foreach (var cb in _checks.Values.Where(x => x.Tag is true)) cb.IsChecked = true;
            if (c.Preset != null) foreach (ComboBoxItem it in _preset.Items) if (it.Content as string == c.Preset) _preset.SelectedItem = it;
        };
        sp.Children.Add(Theme.Header("Ferramentas"));
        var def = new HashSet<string>(defaults);
        var wrap = new WrapPanel();
        foreach (var t in Tools.All.Where(t => t.Input == InputKind.Nenhuma))
        {
            var cb = new CheckBox { Content = t.Label, IsChecked = def.Contains(t.Id), Width = 220, Margin = new Thickness(0, 3, 0, 3), ToolTip = t.Description, Tag = def.Contains(t.Id) };
            _checks[t.Id] = cb; wrap.Children.Add(cb);
        }
        sp.Children.Add(wrap);
        var fav = favorites?.ToList() ?? new();
        if (fav.Count > 0) sp.Children.Add(Theme.Caption("Mais usadas: " + string.Join(", ", fav)));
        var bar = Theme.ButtonBar(Theme.Button("Cancelar", (_, _) => DialogResult = false), Theme.Button("Continuar ›", (_, _) =>
        {
            var baseT = ((ComboBoxItem)_preset.SelectedItem).Tag as CoverTemplate ?? new CoverTemplate();
            Cover = baseT.Clone();
            Command = CommandParser.Parse(_cmd.Text, cat);
            var errs = TemplateEditor.ApplyAction(Cover, Command.ToAction());
            if (errs.Count > 0) Theme.Inform("Alguns itens do comando não foram aplicados:\n" + string.Join("\n", errs));
            ToolIds = _checks.Where(kv => kv.Value.IsChecked == true).Select(kv => kv.Key).ToList();
            if (ToolIds.Count == 0) { Theme.Inform("Selecione ao menos uma ferramenta."); return; }
            DialogResult = true;
        }, true));
        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Bottom); root.Children.Add(bar);
        root.Children.Add(new ScrollViewer { Content = sp, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
    }
}

/// <summary>Sugestões de otimização: compara alternativas de estrutura por custo e peso.</summary>
public sealed class OptimizerWindow : Window
{
    public string Action { get; private set; }
    public OptimizerWindow(List<Optimizer.Option> options, IEnumerable<Issue> hints)
    {
        Theme.Apply(this, "Sugerir alternativas", 900, 600);
        var dg = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, RowHeaderWidth = 0, SelectionMode = DataGridSelectionMode.Single, Margin = new Thickness(10, 0, 10, 0) };
        void Col(string h, string path, double w = 0) => dg.Columns.Add(new DataGridTextColumn { Header = h, Binding = new System.Windows.Data.Binding(path), Width = w > 0 ? new DataGridLength(w) : new DataGridLength(1, DataGridLengthUnitType.Star) });
        Col("Alternativa", "Titulo"); Col("Custo", "Custo", 130); Col("Economia", "Economia", 90); Col("Peso", "Peso", 100); Col("Utilização máx.", "Util", 110); Col("Situação", "Ok", 90);
        var br = CultureInfo.GetCultureInfo("pt-BR");
        dg.ItemsSource = options.Select(o => new
        {
            Titulo = o.Title, Custo = QuantityEngine.Money(o.Cost), Economia = $"{o.SavingPct:+0.0;-0.0;0}%", Peso = $"{o.MassKg:0} kg",
            Util = $"{o.MaxUtil * 100:0}%", Ok = o.Valid ? "✔ atende" : "✖ reprovada", o.Action
        }).ToList();
        var bar = Theme.ButtonBar(Theme.Button("Fechar", (_, _) => DialogResult = false), Theme.Button("Aplicar alternativa", (_, _) =>
        {
            var sel = dg.SelectedItem;
            var act = sel?.GetType().GetProperty("Action")?.GetValue(sel) as string;
            if (string.IsNullOrEmpty(act)) { Theme.Inform("Selecione uma alternativa diferente da atual."); return; }
            Action = act; DialogResult = true;
        }, true, "Aplica a alternativa às configurações do projeto e abre a Estrutura"));
        var top = new StackPanel { Margin = new Thickness(10) };
        top.Children.Add(Theme.Caption("Cada alternativa foi gerada e verificada de verdade sobre o telhado selecionado. Ordenado: alternativas que atendem primeiro, da mais barata para a mais cara."));
        top.Children.Add(Theme.IssueList(hints, null));
        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Bottom); root.Children.Add(bar);
        DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
        root.Children.Add(dg);
        Content = root;
    }
}

/// <summary>Configurações do projeto: todas as ferramentas, modelos (salvar/aplicar) e geral.</summary>
public sealed class TemplateWindow : Window
{
    public CoverTemplate Result { get; private set; }
    public TemplateWindow(CoverTemplate current, List<CoverTemplate> presets, Func<string, IEnumerable<string>> choices, Func<CoverTemplate, string> savePreset)
    {
        Theme.Apply(this, "Configurações do projeto", 900, 760);
        var t = current.Clone();
        var tabs = new TabControl { Margin = new Thickness(10, 6, 10, 0) };
        void Build()
        {
            tabs.Items.Clear();
            foreach (var name in new[] { "General", "RoofGen", "Framing", "Covering", "Drainage", "FlatRoof", "Parapet", "Skylight", "Lantern", "Ventilation", "Penetration", "Safety", "Pv", "Equipment", "Spda", "GreenRoof", "InvertedRoof" })
            {
                var s = t.Get(name);
                if (s == null) continue;
                tabs.Items.Add(new TabItem { Header = ToolWindow.SectionLabel(name), Content = new ScrollViewer { Content = new SettingsEditor(s, choices, true), Padding = new Thickness(6) } });
            }
        }
        Build();
        var presetBox = new ComboBox { Width = 320, Margin = new Thickness(0, 0, 6, 0) };
        foreach (var p in presets) presetBox.Items.Add(new ComboBoxItem { Content = p.Name, Tag = p, ToolTip = p.Description });
        var top = new DockPanel { Margin = new Thickness(10, 10, 10, 0) };
        var tp = new StackPanel { Orientation = Orientation.Horizontal };
        tp.Children.Add(new TextBlock { Text = "Modelo:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        tp.Children.Add(presetBox);
        tp.Children.Add(Theme.Button("Aplicar modelo", (_, _) =>
        {
            if (presetBox.SelectedItem is ComboBoxItem it && it.Tag is CoverTemplate p) { t = p.Clone(); Build(); }
        }));
        tp.Children.Add(Theme.Button("Salvar como modelo…", (_, _) =>
        {
            var name = Prompt("Nome do modelo:", t.Name == "Novo modelo" ? "" : t.Name);
            if (string.IsNullOrWhiteSpace(name)) return;
            t.Name = name;
            var f = savePreset(t);
            Theme.Inform("Modelo salvo em:\n" + f);
        }));
        top.Children.Add(tp);
        var bar = Theme.ButtonBar(Theme.Button("Cancelar", (_, _) => DialogResult = false), Theme.Button("Salvar no projeto", (_, _) => { t.Sync(); Result = t; DialogResult = true; }, true));
        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Bottom); root.Children.Add(bar);
        DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
        root.Children.Add(tabs);
        Content = root;
    }

    public static string Prompt(string text, string value)
    {
        var w = new Window();
        Theme.Apply(w, "Roofix", 420, 170);
        var tb = new TextBox { Text = value ?? "", Margin = new Thickness(0, 6, 0, 0) };
        var sp = new StackPanel { Margin = new Thickness(12) };
        sp.Children.Add(new TextBlock { Text = text });
        sp.Children.Add(tb);
        string res = null;
        var bar = Theme.ButtonBar(Theme.Button("Cancelar", (_, _) => w.DialogResult = false), Theme.Button("OK", (_, _) => { res = tb.Text; w.DialogResult = true; }, true));
        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Bottom); root.Children.Add(bar); root.Children.Add(sp);
        w.Content = root;
        w.Loaded += (_, _) => tb.Focus();
        w.ShowDialog();
        return res;
    }
}
