using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Roofix.Core.Generation;
using Roofix.Core.Geometry;
using Roofix.Core.Model;
using Roofix.Core.Settings;

namespace Roofix.Revit.UI;

/// <summary>Resultado da prévia: elementos, alertas, resumo e (opcional) linhas extras para desenhar.</summary>
public sealed class PreviewData
{
    public RoofModel Model { get; set; }
    public List<GenResult> Results { get; set; } = new();
    public List<(Vec3 A, Vec3 B)> Lines { get; set; } = new();
    public IEnumerable<GenElement> Elements => Results.SelectMany(r => r.Elements);
    public IEnumerable<Issue> Issues => Results.SelectMany(r => r.Issues).Concat(Model?.Issues ?? new List<Issue>());
}

/// <summary>
/// Janela de ferramenta: configurações (esquerda), prévia 3D (centro), resumo e alertas com correção (direita).
/// A prévia é recalculada automaticamente ao alterar qualquer campo.
/// </summary>
public sealed class ToolWindow : Window
{
    readonly CoverTemplate _t;
    readonly string[] _sections;
    readonly Func<CoverTemplate, PreviewData> _compute;
    readonly Func<string, IEnumerable<string>> _choices;
    readonly Func<string, (double, double)> _profileSize;
    readonly Preview3D _preview = new();
    readonly ContentControl _editorHost = new();
    readonly StackPanel _summary = new();
    readonly StackPanel _issues = new();
    readonly TextBlock _status = new() { Foreground = Theme.Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
    readonly CheckBox _advanced = new() { Content = "Mostrar opções avançadas", Margin = new Thickness(0, 6, 0, 0) };
    readonly CheckBox _util = new() { Content = "Colorir por utilização", Margin = new Thickness(0, 6, 0, 0) };
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(450) };
    readonly List<SettingsEditor> _editors = new();
    TabControl _tabs;
    public PreviewData Last { get; private set; }
    public CoverTemplate Cover => _t;

    public ToolWindow(string title, string description, CoverTemplate template, string[] sections, Func<CoverTemplate, PreviewData> compute,
        Func<string, IEnumerable<string>> choices, Func<string, (double, double)> profileSize, string okText = "Gerar no modelo")
    {
        _t = template; _sections = sections; _compute = compute; _choices = choices; _profileSize = profileSize;
        Theme.Apply(this, title, 1240, 780);

        var root = new DockPanel();
        // barra inferior
        var ok = Theme.Button(okText, (_, _) => { if (_timer.IsEnabled) { _timer.Stop(); Recompute(); } if (Last == null) return; if (Last != null && Last.Issues.Any(i => i.Code is "FALHA_INTERNA" or "SEM_TELHADO")) { Theme.Inform("Corrija os erros antes de gerar."); return; } DialogResult = true; }, true, "Cria/atualiza os elementos no modelo (Ctrl+Enter)");
        var cancel = Theme.Button("Cancelar", (_, _) => DialogResult = false);
        cancel.IsCancel = true;
        var bottom = Theme.ButtonBar(cancel, ok);
        bottom.Children.Insert(0, _status);
        DockPanel.SetDock(_status, Dock.Left);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        // esquerda
        var left = new DockPanel { Width = 400, Margin = new Thickness(10, 10, 6, 0) };
        var head = new StackPanel();
        head.Children.Add(Theme.Title(title));
        head.Children.Add(Theme.Caption(description));
        DockPanel.SetDock(head, Dock.Top);
        left.Children.Add(head);
        var tools = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        tools.Children.Add(Theme.Button("↶ Desfazer", (_, _) => { foreach (var e in _editors.Where(e => e.IsVisible || _editors.Count == 1)) e.Undo(); }, tip: "Desfazer a última alteração"));
        tools.Children.Add(Theme.Button("↷ Refazer", (_, _) => { foreach (var e in _editors.Where(e => e.IsVisible || _editors.Count == 1)) e.Redo(); }));
        tools.Children.Add(Theme.Button("Padrões", (_, _) => { if (Theme.Ask("Restaurar os valores padrão desta ferramenta?") == MessageBoxResult.Yes) foreach (var e in _editors) e.ResetDefaults(); }));
        var opts = new StackPanel();
        opts.Children.Add(tools); opts.Children.Add(_advanced); opts.Children.Add(_util);
        DockPanel.SetDock(opts, Dock.Bottom);
        left.Children.Add(opts);
        left.Children.Add(new ScrollViewer { Content = _editorHost, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 6, 0) });
        DockPanel.SetDock(left, Dock.Left);
        root.Children.Add(left);

        // direita
        var right = new StackPanel { Margin = new Thickness(6, 10, 10, 0) };
        right.Children.Add(Theme.Header("Resumo"));
        right.Children.Add(Theme.Card(_summary));
        right.Children.Add(Theme.Header("Alertas e verificações"));
        right.Children.Add(_issues);
        var rs = new ScrollViewer { Content = right, Width = 340, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        DockPanel.SetDock(rs, Dock.Right);
        root.Children.Add(rs);

        _preview.Margin = new Thickness(0, 10, 0, 0);
        root.Children.Add(_preview);
        Content = root;

        BuildEditors();
        _advanced.Checked += (_, _) => { foreach (var e in _editors) e.ShowAdvanced = true; };
        _advanced.Unchecked += (_, _) => { foreach (var e in _editors) e.ShowAdvanced = false; };
        _util.Checked += (_, _) => { _preview.ColorByUtilization = true; Redraw(); };
        _util.Unchecked += (_, _) => { _preview.ColorByUtilization = false; Redraw(); };
        _timer.Tick += (_, _) => { _timer.Stop(); Recompute(); };
        KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control) ok.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); };
        Loaded += (_, _) => Recompute();
    }

    void BuildEditors()
    {
        _editors.Clear();
        var sel = _tabs?.SelectedIndex ?? 0;
        foreach (var s in _sections)
        {
            var target = _t.Get(s);
            if (target == null) continue;
            var ed = new SettingsEditor(target, _choices, _advanced.IsChecked == true);
            ed.Changed += () => { _status.Text = "Atualizando prévia…"; _timer.Stop(); _timer.Start(); };
            _editors.Add(ed);
        }
        if (_editors.Count == 1) { _editorHost.Content = _editors[0]; _tabs = null; return; }
        _tabs = new TabControl();
        for (int i = 0; i < _editors.Count; i++)
            _tabs.Items.Add(new TabItem { Header = SectionLabel(_sections[i]), Content = _editors[i] });
        _tabs.SelectedIndex = Math.Clamp(sel, 0, Math.Max(0, _editors.Count - 1));
        _editorHost.Content = _tabs;
    }

    public static string SectionLabel(string s) => s switch
    {
        "RoofGen" => "Telhado", "Framing" => "Estrutura", "Covering" => "Telhamento", "Drainage" => "Calhas", "FlatRoof" => "Laje",
        "Parapet" => "Platibanda", "Skylight" => "Claraboia", "Lantern" => "Lanternim", "Ventilation" => "Ventilação", "Penetration" => "Passagens",
        "Safety" => "Segurança", "Pv" => "Fotovoltaico", "Equipment" => "Equipamentos", "Spda" => "SPDA", "GreenRoof" => "Telhado verde",
        "InvertedRoof" => "Invertida", "General" => "Geral", _ => s
    };

    void Recompute()
    {
        try
        {
            Cursor = System.Windows.Input.Cursors.Wait;
            _t.Sync();
            Last = _compute(_t);
            Redraw();
            var n = Last.Elements.Count();
            var e = Last.Issues.Count(i => i.Level == IssueLevel.Erro);
            var w = Last.Issues.Count(i => i.Level == IssueLevel.Atencao);
            _status.Text = $"{n} elemento(s) · {e} erro(s) · {w} atenção";
        }
        catch (Exception ex)
        {
            _status.Text = "Falha na prévia: " + ex.Message;
            Services.Session.Log("Prévia: " + ex);
        }
        finally { Cursor = null; }
    }

    void Redraw()
    {
        if (Last == null) return;
        _preview.Show(Last.Model, Last.Elements, Last.Lines, _profileSize == null ? null : p => _profileSize(p));
        _summary.Children.Clear();
        _summary.Children.Add(Theme.KeyValues(Last.Results.SelectMany(r => r.Summary)));
        _issues.Children.Clear();
        _issues.Children.Add(Theme.IssueList(Last.Issues.GroupBy(i => i.Code + i.Message).Select(g => g.First()), Fix));
    }

    void Fix(Issue i)
    {
        var errs = TemplateEditor.ApplyAction(_t, i.FixAction);
        if (errs.Count > 0) { Theme.Inform(string.Join("\n", errs)); return; }
        BuildEditors();
        Recompute();
    }
}
