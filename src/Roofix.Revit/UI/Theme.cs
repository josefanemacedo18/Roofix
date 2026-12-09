using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Roofix.Core.Model;

namespace Roofix.Revit.UI;

/// <summary>Cores, fontes e fábricas de controles para uma interface consistente.</summary>
public static class Theme
{
    public static readonly SolidColorBrush Accent = Brush(0x8A, 0x3B, 0x12);
    public static readonly SolidColorBrush AccentLight = Brush(0xF6, 0xEC, 0xE4);
    public static readonly SolidColorBrush Text = Brush(0x22, 0x22, 0x22);
    public static readonly SolidColorBrush Muted = Brush(0x6B, 0x6B, 0x6B);
    public static readonly SolidColorBrush Border = Brush(0xDD, 0xD8, 0xD2);
    public static readonly SolidColorBrush Panel = Brush(0xFA, 0xF8, 0xF6);
    public static readonly SolidColorBrush Error = Brush(0xC6, 0x28, 0x28);
    public static readonly SolidColorBrush Warning = Brush(0xD9, 0x8E, 0x04);
    public static readonly SolidColorBrush Info = Brush(0x1E, 0x6F, 0xB8);
    public static readonly SolidColorBrush Ok = Brush(0x2E, 0x7D, 0x32);
    public static readonly FontFamily Font = new("Segoe UI");

    public static SolidColorBrush Brush(byte r, byte g, byte b) { var s = new SolidColorBrush(Color.FromRgb(r, g, b)); s.Freeze(); return s; }

    public static SolidColorBrush LevelBrush(IssueLevel l) => l switch { IssueLevel.Erro => Error, IssueLevel.Atencao => Warning, _ => Info };
    public static string LevelGlyph(IssueLevel l) => l switch { IssueLevel.Erro => "⛔", IssueLevel.Atencao => "⚠", _ => "ℹ" };

    public static void Apply(Window w, string title, double width, double height)
    {
        w.Title = "Roofix — " + title;
        w.Width = width; w.Height = height;
        w.MinWidth = Math.Min(width, 640); w.MinHeight = Math.Min(height, 420);
        w.FontFamily = Font; w.FontSize = 12.5;
        w.Background = Brushes.White;
        w.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        w.ShowInTaskbar = false;
        w.UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(w, TextFormattingMode.Display);
    }

    /// <summary>Define a janela principal do Revit como dona (modal correto, sem sumir atrás).</summary>
    public static bool? ShowModal(Window w, IntPtr owner)
    {
        if (owner != IntPtr.Zero) new WindowInteropHelper(w).Owner = owner;
        else w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        return w.ShowDialog();
    }

    public static Button Button(string text, RoutedEventHandler click, bool primary = false, string tip = null)
    {
        var b = new Button
        {
            Content = text, Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(4, 0, 0, 0), MinWidth = 84,
            Background = primary ? Accent : Brushes.White, Foreground = primary ? Brushes.White : Text,
            BorderBrush = primary ? Accent : Border, Cursor = System.Windows.Input.Cursors.Hand, ToolTip = tip
        };
        if (click != null) b.Click += click;
        return b;
    }

    public static TextBlock Title(string text) => new() { Text = text, FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Accent, Margin = new Thickness(0, 0, 0, 4) };
    public static TextBlock Caption(string text) => new() { Text = text, Foreground = Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
    public static TextBlock Header(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Foreground = Text, Margin = new Thickness(0, 10, 0, 4) };

    public static Border Card(UIElement child, Thickness? margin = null) => new()
    {
        Child = child, Background = Panel, BorderBrush = Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
        Padding = new Thickness(10), Margin = margin ?? new Thickness(0, 0, 0, 8)
    };

    public static DockPanel ButtonBar(params UIElement[] right)
    {
        var d = new DockPanel { LastChildFill = false, Margin = new Thickness(10, 8, 10, 10) };
        foreach (var r in right) { DockPanel.SetDock(r, Dock.Right); }
        foreach (var r in Enumerable.Reverse(right)) d.Children.Add(r);
        return d;
    }

    /// <summary>Lista de alertas com botão de correção (quando houver).</summary>
    public static StackPanel IssueList(IEnumerable<Issue> issues, Action<Issue> fix)
    {
        var sp = new StackPanel();
        foreach (var i in issues.OrderByDescending(x => x.Level))
        {
            var g = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var icon = new TextBlock { Text = LevelGlyph(i.Level), Foreground = LevelBrush(i.Level), FontSize = 14, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Top };
            DockPanel.SetDock(icon, Dock.Left);
            g.Children.Add(icon);
            if (fix != null && !string.IsNullOrEmpty(i.FixAction))
            {
                var b = new Button { Content = "Corrigir", Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top, Background = AccentLight, BorderBrush = Accent, ToolTip = i.FixAction };
                var issue = i;
                b.Click += (_, _) => fix(issue);
                DockPanel.SetDock(b, Dock.Right);
                g.Children.Add(b);
            }
            var tb = new TextBlock { TextWrapping = TextWrapping.Wrap };
            tb.Inlines.Add(new System.Windows.Documents.Run(i.Message) { Foreground = Text });
            if (!string.IsNullOrEmpty(i.Suggestion)) { tb.Inlines.Add(new System.Windows.Documents.LineBreak()); tb.Inlines.Add(new System.Windows.Documents.Run(i.Suggestion) { Foreground = Muted, FontStyle = FontStyles.Italic }); }
            g.Children.Add(tb);
            sp.Children.Add(g);
        }
        if (sp.Children.Count == 0) sp.Children.Add(new TextBlock { Text = "✔ Nenhum alerta.", Foreground = Ok });
        return sp;
    }

    public static Grid KeyValues(IEnumerable<KeyValuePair<string, string>> kv)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Auto) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        int r = 0;
        foreach (var p in kv)
        {
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var k = new TextBlock { Text = p.Key, Foreground = Muted, Margin = new Thickness(0, 1, 10, 1) };
            var v = new TextBlock { Text = p.Value, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 1), FontWeight = FontWeights.SemiBold };
            Grid.SetRow(k, r); Grid.SetRow(v, r); Grid.SetColumn(v, 1);
            g.Children.Add(k); g.Children.Add(v);
            r++;
        }
        return g;
    }

    public static MessageBoxResult Ask(string text, string caption = "Roofix") => MessageBox.Show(text, caption, MessageBoxButton.YesNo, MessageBoxImage.Question);
    public static void Inform(string text, string caption = "Roofix") => MessageBox.Show(text, caption, MessageBoxButton.OK, MessageBoxImage.Information);
}
