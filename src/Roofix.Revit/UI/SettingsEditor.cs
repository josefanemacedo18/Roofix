using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Roofix.Core.Settings;

namespace Roofix.Revit.UI;

/// <summary>
/// Editor gerado automaticamente a partir dos atributos [Field]: grupos recolhíveis, unidades, limites,
/// listas do catálogo/projeto, ajuda contextual, desfazer/refazer e campos avançados ocultos por padrão.
/// </summary>
public sealed class SettingsEditor : UserControl
{
    readonly ToolSettings _target;
    readonly Func<string, IEnumerable<string>> _choices;
    readonly Stack<string> _undo = new(), _redo = new();
    readonly StackPanel _root = new();
    string _last;
    bool _advanced;
    bool _building;
    static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");

    public event Action Changed;
    public ToolSettings Target => _target;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public SettingsEditor(ToolSettings target, Func<string, IEnumerable<string>> choices, bool advanced = false)
    {
        _target = target; _choices = choices ?? (_ => Array.Empty<string>()); _advanced = advanced;
        _last = target.ToJson();
        Content = _root;
        Build();
    }

    public bool ShowAdvanced { get => _advanced; set { _advanced = value; Build(); } }

    public void Undo() { if (_undo.Count == 0) return; _redo.Push(_target.ToJson()); Restore(_undo.Pop()); }
    public void Redo() { if (_redo.Count == 0) return; _undo.Push(_target.ToJson()); Restore(_redo.Pop()); }

    public void ResetDefaults()
    {
        Commit();
        var def = (ToolSettings)Activator.CreateInstance(_target.GetType());
        Copy(def, _target);
        _last = _target.ToJson();
        Build(); Changed?.Invoke();
    }

    void Restore(string json)
    {
        var src = (ToolSettings)JsonSerializer.Deserialize(json, _target.GetType(), Json.Options);
        Copy(src, _target);
        _last = _target.ToJson();
        Build(); Changed?.Invoke();
    }

    static void Copy(object src, object dst)
    {
        foreach (var p in dst.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanRead && p.CanWrite))
            p.SetValue(dst, p.GetValue(src));
    }

    void Commit()
    {
        var now = _target.ToJson();
        if (now == _last) return;
        _undo.Push(_last); _redo.Clear();
        _last = now;
    }

    void Set(PropertyInfo p, object v)
    {
        if (_building) return;
        if (Equals(p.GetValue(_target), v)) return;
        // trocar o sistema estrutural aplica os perfis padrão e redesenha
        if (_target is FramingSettings fs && p.Name == nameof(FramingSettings.System) && v is StructuralSystem s)
        {
            fs.ApplySystemDefaults(s);
            Commit(); Build(); Changed?.Invoke();
            return;
        }
        p.SetValue(_target, v);
        Commit();
        Changed?.Invoke();
    }

    void Build()
    {
        _building = true;
        _root.Children.Clear();
        var fields = TemplateEditor.Fields(_target.GetType()).Where(f => _advanced || !f.Field.Advanced).ToList();
        foreach (var grp in fields.GroupBy(f => f.Field.Group))
        {
            var grid = new Grid { Margin = new Thickness(4, 4, 4, 6) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            int row = 0;
            foreach (var (prop, f) in grp)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var lbl = new TextBlock
                {
                    Text = f.Label + (f.Advanced ? " ·" : ""), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 3, 8, 3), ToolTip = f.Help, Foreground = Theme.Text
                };
                var editor = Editor(prop, f);
                editor.Margin = new Thickness(0, 3, 0, 3);
                ToolTipService.SetToolTip(editor, f.Help);
                Grid.SetRow(lbl, row); Grid.SetRow(editor, row); Grid.SetColumn(editor, 1);
                grid.Children.Add(lbl); grid.Children.Add(editor);
                row++;
            }
            var exp = new Expander
            {
                Header = new TextBlock { Text = grp.Key, FontWeight = FontWeights.SemiBold, Foreground = Theme.Accent },
                IsExpanded = true, Content = grid, Margin = new Thickness(0, 0, 0, 4), BorderBrush = Theme.Border
            };
            _root.Children.Add(exp);
        }
        _building = false;
    }

    FrameworkElement Editor(PropertyInfo p, FieldAttribute f)
    {
        var t = p.PropertyType;
        var val = p.GetValue(_target);
        if (t == typeof(bool))
        {
            var cb = new CheckBox { IsChecked = (bool)val, VerticalAlignment = VerticalAlignment.Center };
            cb.Checked += (_, _) => Set(p, true);
            cb.Unchecked += (_, _) => Set(p, false);
            return cb;
        }
        if (t.IsEnum && t.GetCustomAttribute<FlagsAttribute>() != null)
        {
            var wrap = new WrapPanel();
            var cur = Convert.ToInt64(val);
            foreach (var ev in Enum.GetValues(t))
            {
                var bits = Convert.ToInt64(ev);
                if (bits == 0 || (bits & (bits - 1)) != 0) continue; // só flags simples
                var cb = new CheckBox { Content = TemplateEditor.EnumLabel(ev), IsChecked = (cur & bits) != 0, Margin = new Thickness(0, 0, 10, 0) };
                cb.Checked += (_, _) => Set(p, Enum.ToObject(t, Convert.ToInt64(p.GetValue(_target)) | bits));
                cb.Unchecked += (_, _) => Set(p, Enum.ToObject(t, Convert.ToInt64(p.GetValue(_target)) & ~bits));
                wrap.Children.Add(cb);
            }
            return wrap;
        }
        if (t.IsEnum)
        {
            var cb = new ComboBox();
            foreach (var ev in Enum.GetValues(t)) cb.Items.Add(new ComboBoxItem { Content = TemplateEditor.EnumLabel(ev), Tag = ev });
            cb.SelectedIndex = Array.IndexOf(Enum.GetValues(t).Cast<object>().ToArray(), val);
            cb.SelectionChanged += (_, _) => { if (cb.SelectedItem is ComboBoxItem it) Set(p, it.Tag); };
            return cb;
        }
        if (t == typeof(string))
        {
            if (!string.IsNullOrEmpty(f.Choices))
            {
                var opts = _choices(f.Choices)?.ToList() ?? new List<string>();
                bool optional = f.Choices.StartsWith("layers", StringComparison.Ordinal) || f.Choices is "levels" or "roofTypes" or "wallTypes";
                var cb = new ComboBox { IsEditable = false };
                if (optional) cb.Items.Add(new ComboBoxItem { Content = f.Choices.StartsWith("layers") ? "(nenhum)" : "(automático)", Tag = "" });
                foreach (var o in opts) cb.Items.Add(new ComboBoxItem { Content = o, Tag = o });
                var s = (string)val ?? "";
                if (s.Length > 0 && !opts.Contains(s)) cb.Items.Add(new ComboBoxItem { Content = s + " (fora do catálogo)", Tag = s });
                foreach (ComboBoxItem it in cb.Items) if ((string)it.Tag == s) { cb.SelectedItem = it; break; }
                if (cb.SelectedItem == null && cb.Items.Count > 0) cb.SelectedIndex = 0;
                cb.SelectionChanged += (_, _) => { if (cb.SelectedItem is ComboBoxItem it) Set(p, (string)it.Tag); };
                return cb;
            }
            var tb = new TextBox { Text = (string)val ?? "" };
            tb.LostFocus += (_, _) => Set(p, tb.Text);
            return tb;
        }
        if (t == typeof(double) || t == typeof(int))
        {
            var dock = new DockPanel();
            var unit = new TextBlock { Text = f.Unit ?? "", Foreground = Theme.Muted, Width = 52, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(unit, Dock.Right);
            dock.Children.Add(unit);
            string Fmt(object v) => v is double d ? (double.IsNaN(d) ? "" : d.ToString("0.####", Br)) : Convert.ToString(v, Br);
            var tb = new TextBox { Text = Fmt(val), HorizontalContentAlignment = HorizontalAlignment.Right };
            var range = (!double.IsNaN(f.Min) ? $"mín. {f.Min.ToString(Br)}" : "") + (!double.IsNaN(f.Max) ? $"  máx. {f.Max.ToString(Br)}" : "");
            if (range.Length > 0) tb.ToolTip = f.Help + "\n" + range.Trim();
            void Apply()
            {
                var txt = tb.Text.Trim();
                if (t == typeof(double) && txt.Length == 0 && f.Min is double.NaN) { tb.BorderBrush = Theme.Border; Set(p, double.NaN); return; }
                if (TemplateEditor.TryConvert(txt, t, out var v))
                {
                    var d = Convert.ToDouble(v, CultureInfo.InvariantCulture);
                    bool ok = (double.IsNaN(f.Min) || d >= f.Min - 1e-12) && (double.IsNaN(f.Max) || d <= f.Max + 1e-12);
                    if (ok) { tb.BorderBrush = Theme.Border; tb.ClearValue(ToolTipProperty); tb.ToolTip = f.Help; Set(p, v); return; }
                    tb.ToolTip = $"Fora do intervalo ({range.Trim()})";
                }
                else tb.ToolTip = "Valor inválido";
                tb.BorderBrush = Theme.Error;
            }
            tb.LostFocus += (_, _) => Apply();
            tb.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) Apply(); };
            dock.Children.Add(tb);
            return dock;
        }
        return new TextBlock { Text = Convert.ToString(val), Foreground = Theme.Muted };
    }
}
