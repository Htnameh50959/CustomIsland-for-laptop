using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Adw;

/// <summary>One line of a group: a title, a dim line under it, and something at the right.</summary>
public class Row : ContentControl
{
    public static readonly DependencyProperty CornersProperty = DependencyProperty.Register(nameof(Corners), typeof(CornerRadius), typeof(Row));
    public static readonly DependencyProperty ActivatableProperty = DependencyProperty.Register(nameof(Activatable), typeof(bool), typeof(Row));
    public static readonly DependencyProperty EditingProperty = DependencyProperty.Register(nameof(Editing), typeof(bool), typeof(Row));
    internal CornerRadius Corners { get => (CornerRadius)GetValue(CornersProperty); set => SetValue(CornersProperty, value); }
    /// <summary>Clicking anywhere on it does something.</summary>
    public bool Activatable { get => (bool)GetValue(ActivatableProperty); set => SetValue(ActivatableProperty, value); }
    /// <summary>Its text is being typed in: draws the ring around it.</summary>
    protected internal bool Editing { get => (bool)GetValue(EditingProperty); set => SetValue(EditingProperty, value); }
    public string Title { get; }
    public string Subtitle { get; }
    public event Action? Activated;
    protected readonly DockPanel Line = new() { MinHeight = 50 };

    public Row(string title, string subtitle = "")
    {
        Title = title; Subtitle = subtitle; Content = Line; IsTabStop = true; SetResourceReference(StyleProperty, typeof(Row));      // the kinds of rows don't inherit it
        AutomationProperties.SetName(this, title); if (subtitle.Length > 0) AutomationProperties.SetHelpText(this, subtitle);
        MouseLeftButtonUp += (_, e) => { if (Activatable && !e.Handled) { e.Handled = true; Focus(); Activate(); } };
        KeyDown += (_, e) => { if (Activatable && e.OriginalSource == this && e.Key is Key.Space or Key.Enter) { e.Handled = true; Activate(); } };
    }

    /// <summary>Title and subtitle at the left, <paramref name="suffixes"/> at the right.</summary>
    protected void Lay(params FrameworkElement[] suffixes)
    {
        foreach (var s in suffixes.Reverse()) { DockPanel.SetDock(s, Dock.Right); s.VerticalAlignment = VerticalAlignment.Center; s.Margin = new Thickness(s.Margin.Left + 6, s.Margin.Top, s.Margin.Right, s.Margin.Bottom); Line.Children.Add(s); }
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 0, 6), Children = { Look.Text(Title) } };
        if (Subtitle.Length > 0) { var t = Look.Text(Subtitle, Look.Smaller, dim: true); t.Margin = new Thickness(0, 3, 0, 0); words.Children.Add(t); }
        Line.Children.Add(words);
    }

    public virtual void Activate() => Activated?.Invoke();

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);
    sealed class Peer(Row r) : FrameworkElementAutomationPeer(r), IInvokeProvider
    {
        protected override string GetClassNameCore() => "Row";
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ListItem;
        public override object? GetPattern(PatternInterface p) => p == PatternInterface.Invoke && r.Activatable ? this : base.GetPattern(p);
        public void Invoke() => r.Dispatcher.BeginInvoke(r.Activate);
    }
}

/// <summary>A row that opens something.</summary>
public sealed class ActionRow : Row
{
    /// <param name="icon">At the right; adw-external-link for something that opens elsewhere.</param>
    public ActionRow(string title, string subtitle, string? icon, Action? click) : base(title, subtitle)
    {
        Activatable = click != null; if (click != null) Activated += click;
        if (icon != null) Lay(new Icon(icon)); else Lay();
    }
    public ActionRow(string title, string subtitle, params FrameworkElement[] suffixes) : base(title, subtitle) => Lay(suffixes);
}

public sealed class SwitchRow : Row
{
    readonly ToggleButton _switch = new ToggleButton().Styled("switch");
    readonly Action<bool> _set;
    public SwitchRow(string title, string subtitle, bool on, Action<bool> set) : base(title, subtitle)
    {
        _set = set; Activatable = true; _switch.IsChecked = on; AutomationProperties.SetName(_switch, title);
        _switch.Click += (_, _) => _set(On);
        _switch.MouseLeftButtonUp += (_, e) => e.Handled = true;
        Lay(_switch);
    }
    /// <summary>Setting it doesn't call back.</summary>
    public bool On { get => _switch.IsChecked == true; set => _switch.IsChecked = value; }
    public override void Activate() { On = !On; _set(On); }
}

/// <summary>A number with − and +. It can be typed; ↑ ↓ and Page Up/Down change it too.</summary>
public sealed class SpinRow : Row
{
    readonly TextBox _text = new TextBox { MinWidth = 40, FontSize = Look.Size, TextAlignment = TextAlignment.Right, Padding = new Thickness(6, 0, 6, 0) }.Styled("text");
    readonly RepeatButton _less, _more;
    readonly double _min, _max, _step; readonly int _digits; readonly Action<double> _set;
    double _value;

    public SpinRow(string title, string subtitle, double value, double min, double max, double step, int digits, Action<double> set) : base(title, subtitle)
    {
        (_min, _max, _step, _digits, _set) = (min, max, step, digits, set); Activatable = true; IsTabStop = false;
        RepeatButton Btn(string icon, string name, int way) { var b = new RepeatButton { Content = new Icon(icon), Margin = new Thickness(2, 10, 2, 10), Delay = 400, Interval = 60, Focusable = false }.Styled("round"); AutomationProperties.SetName(b, $"{name}: {title}"); b.Click += (_, _) => { Read(); Put(_value + way * _step); }; b.MouseLeftButtonUp += (_, e) => e.Handled = true; return b; }
        _less = Btn("value-decrease", "Less", -1); _more = Btn("value-increase", "More", 1);
        AutomationProperties.SetName(_text, title); Typography.SetNumeralAlignment(_text, FontNumeralAlignment.Tabular);
        _text.GotKeyboardFocus += (_, _) => Editing = true;
        _text.LostKeyboardFocus += (_, _) => { Editing = false; Read(); };
        _text.PreviewKeyDown += (_, e) =>
        {
            int way = e.Key switch { Key.Up => 1, Key.Down => -1, Key.PageUp => 10, Key.PageDown => -10, _ => 0 };
            if (way != 0) { e.Handled = true; Read(); Put(_value + way * _step); } else if (e.Key == Key.Enter) { e.Handled = true; Read(); _text.SelectAll(); }
        };
        Lay(_text, _less, _more); Value = value;
    }
    /// <summary>Setting it doesn't call back.</summary>
    public double Value
    {
        get => _value;
        set { _value = Math.Round(Math.Clamp(value, _min, _max), _digits); _text.Text = _value.ToString("F" + _digits, CultureInfo.CurrentCulture); _less.IsEnabled = _value > _min; _more.IsEnabled = _value < _max; }
    }
    void Read() { if (double.TryParse(_text.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var v) || double.TryParse(_text.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) Put(v); else Value = _value; }
    void Put(double v) { double old = _value; Value = v; if (_value != old) _set(_value); }
    public override void Activate() { _text.Focus(); _text.SelectAll(); }
}

/// <summary>One of several: the choice at the right, the others in a list that opens under it.</summary>
public sealed class ComboRow : Row
{
    readonly TextBlock _now = new() { FontSize = Look.Size, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly IReadOnlyList<string> _all; readonly Action<int> _set; readonly Icon _arrow = new("pan-down") { Margin = new Thickness(6, 0, 0, 0) };
    int _at; Popup? _open; DateTime _closed;

    public ComboRow(string title, string subtitle, IReadOnlyList<string> all, int at, Action<int> set) : base(title, subtitle)
    {
        _all = all; _set = set; Activatable = true;
        _now.MaxWidth = 240;
        Lay(new StackPanel { Orientation = Orientation.Horizontal, Children = { _now, _arrow } }); At = at;
    }
    /// <summary>Setting it doesn't call back.</summary>
    public int At { get => _at; set { _at = Math.Clamp(value, 0, _all.Count - 1); _now.Text = _all[_at]; AutomationProperties.SetItemStatus(this, _all[_at]); } }

    public override void Activate()
    {
        if (_open != null || DateTime.UtcNow - _closed < TimeSpan.FromMilliseconds(200)) return;
        var list = new StackPanel(); var items = new List<Button>();
        for (int i = 0; i < _all.Count; i++)
        {
            int me = i; var tick = new Icon("object-select") { Margin = new Thickness(6, 0, 0, 0), Visibility = i == _at ? Visibility.Visible : Visibility.Hidden };
            var line = new DockPanel(); DockPanel.SetDock(tick, Dock.Right); line.Children.Add(tick); line.Children.Add(new TextBlock { Text = _all[i], FontSize = Look.Size, FontWeight = FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center });
            var b = new Button { Content = line, Padding = new Thickness(12, 9, 12, 9), MinHeight = 0, HorizontalContentAlignment = HorizontalAlignment.Stretch }.Styled("flat"); AutomationProperties.SetName(b, _all[i]);
            b.Click += (_, _) => { _open!.IsOpen = false; if (me != _at) { At = me; _set(me); } };
            items.Add(b); list.Children.Add(b);
        }
        var back = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Margin = new Thickness(14), Padding = new Thickness(6), MinWidth = 120, Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Direction = 270, Opacity = .22 }, Child = list }.Fill("popover").Ink("fg");
        back.SetResourceReference(Border.BorderBrushProperty, "adw.popover.line");
        TextElement.SetFontFamily(back, Look.Font);
        // the little arrow that points at the row; Windows decides if there's room for it below
        var tip = new System.Windows.Shapes.Polygon { Points = [new(0, 9), new(10, 0), new(20, 9)], HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 0, 0) };
        tip.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "adw.popover");
        _open = new Popup { Child = new Grid { Children = { back, tip } }, PlacementTarget = _arrow, Placement = PlacementMode.Custom, AllowsTransparency = true, StaysOpen = false, PopupAnimation = PopupAnimation.Fade,
            CustomPopupPlacementCallback = (pop, target, _) => [new(new Point((target.Width - pop.Width) / 2, target.Height), PopupPrimaryAxis.Horizontal)] };
        _open.Closed += (_, _) => { _open = null; _closed = DateTime.UtcNow; };
        back.PreviewKeyDown += (_, e) =>
        {
            int at = items.FindIndex(x => x.IsKeyboardFocused);
            if (e.Key == Key.Escape) _open!.IsOpen = false; else if (e.Key == Key.Down) items[Math.Min(at + 1, items.Count - 1)].Focus(); else if (e.Key == Key.Up) items[Math.Max(at - 1, 0)].Focus(); else return;
            e.Handled = true;
        };
        _open.IsOpen = true; items[_at].Focus();
    }
}

/// <summary>A line of text. The tick (or Enter) saves it, once it was changed.</summary>
public sealed class EntryRow : Row
{
    readonly TextBox _text = new TextBox { FontSize = Look.Size, VerticalAlignment = VerticalAlignment.Center }.Styled("text");
    readonly TextBlock _big, _small; readonly Button _apply; readonly Icon _pen = new("document-edit") { Margin = new Thickness(9) };
    readonly Action<string> _set; string _saved;

    public EntryRow(string title, string value, Action<string> apply) : base(title)
    {
        _set = apply; _saved = value; Activatable = true; IsTabStop = false; Cursor = Cursors.IBeam;
        _big = Look.Text(title, dim: true); _big.TextWrapping = TextWrapping.NoWrap; _big.TextTrimming = TextTrimming.CharacterEllipsis; _big.VerticalAlignment = VerticalAlignment.Center; _big.IsHitTestVisible = false;
        _small = Look.Text(title, Look.Smaller, dim: true); _small.IsHitTestVisible = false;
        _apply = new Button { Content = new Icon("adw-entry-apply"), ToolTip = "Apply", Focusable = false, Cursor = Cursors.Arrow }.Styled("apply"); AutomationProperties.SetName(_apply, $"Apply: {title}");
        _apply.Click += (_, _) => Save(); _apply.MouseLeftButtonUp += (_, e) => e.Handled = true;
        AutomationProperties.SetName(_text, title);
        _text.TextChanged += (_, _) => Now(); _text.GotKeyboardFocus += (_, _) => { Editing = true; Now(); }; _text.LostKeyboardFocus += (_, _) => { Editing = false; Now(); };
        _text.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Save(); } };
        foreach (var x in new FrameworkElement[] { _pen, _apply }) { DockPanel.SetDock(x, Dock.Right); Line.Children.Add(x); }
        Line.Children.Add(new Grid { Children = { _big, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _small, _text } } } });
        _text.Text = value; Now();
    }
    /// <summary>Setting it doesn't call back.</summary>
    public string Value { get => _saved; set { _saved = value; _text.Text = value; Now(); } }
    void Now()
    {
        bool open = Editing || _text.Text.Length > 0, changed = _text.Text != _saved;
        _big.Visibility = open ? Visibility.Collapsed : Visibility.Visible; _small.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        _apply.Visibility = changed ? Visibility.Visible : Visibility.Collapsed; _pen.Visibility = changed || Editing ? Visibility.Collapsed : Visibility.Visible;
    }
    void Save() { if (_text.Text == _saved) return; _saved = _text.Text = _text.Text.Trim(); Now(); _set(_saved); }
    public override void Activate() { _text.Focus(); _text.CaretIndex = _text.Text.Length; }
}

/// <summary>A heading, a dim line, and a card of rows. Anything that isn't a row (a pill button) stands under the card.</summary>
public sealed class Group : StackPanel
{
    readonly StackPanel _rows = new(); readonly Grid _card;
    public string Title { get; }
    internal List<Row> Rows { get; } = [];

    public Group(string title = "", string description = "", params UIElement[] children)
    {
        Title = title;
        if (title.Length > 0) Children.Add(Look.Text(title, bold: true));
        if (description.Length > 0) { var d = Look.Text(description, dim: true); if (title.Length > 0) d.Margin = new Thickness(0, 6, 0, 0); Children.Add(d); }
        var back = new Border { CornerRadius = new CornerRadius(12) }.Fill("card");
        void Shade() => back.Effect = Look.Dark ? null : new DropShadowEffect { BlurRadius = 6, ShadowDepth = 1, Direction = 270, Opacity = .13 };
        Shade(); Loaded += (_, _) => { Look.Changed -= Shade; Look.Changed += Shade; Shade(); }; Unloaded += (_, _) => Look.Changed -= Shade;
        _card = new Grid { Visibility = Visibility.Collapsed, Margin = new Thickness(0, Children.Count > 0 ? 12 : 0, 0, 0), Children = { back, _rows } };
        Children.Add(_card);
        foreach (var c in children) Add(c);
    }
    public Group Add(UIElement e)
    {
        if (e is not Row r) { Children.Add(e); return this; }
        Rows.Add(r); _rows.Children.Add(r); _card.Visibility = Visibility.Visible;
        for (int i = 0; i < Rows.Count; i++)
        {
            double top = i == 0 ? 12 : 0, bottom = i == Rows.Count - 1 ? 12 : 0;
            Rows[i].Corners = new CornerRadius(top, top, bottom, bottom); Rows[i].BorderThickness = new Thickness(0, 0, 0, bottom > 0 ? 0 : 1);
        }
        return this;
    }
}

/// <summary>The large round button: "destructive", "suggested" or plain.</summary>
public sealed class PillButton : Button
{
    public PillButton(string text, string kind, Action click) { Content = text; this.Styled(kind.Length > 0 ? "pill." + kind : "pill"); Click += (_, _) => click(); }
}
