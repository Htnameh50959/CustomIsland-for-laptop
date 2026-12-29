using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using Adw;
using Island.Core;
using Icon = Adw.Icon;

namespace IslandApp;

/// <summary>GNOME's BoxLayout: one after the other with the same gap; hidden ones take no gap. The one marked Fill takes what's left.</summary>
sealed class Box : Panel
{
    readonly bool _down; readonly double _gap;
    public UIElement? Fill { get; init; }
    public Box(bool down, double gap, params UIElement[] all) { _down = down; _gap = gap; foreach (var e in all) Children.Add(e); }
    IEnumerable<UIElement> Seen => Children.Cast<UIElement>().Where(c => c.Visibility != Visibility.Collapsed);
    protected override Size MeasureOverride(Size s)
    {
        double along = 0, across = 0, room = _down ? s.Height : s.Width; int n = 0;
        foreach (var c in Seen.OrderBy(c => c == Fill)) { double left = Math.Max(0, room - along - _gap * n); c.Measure(_down ? new Size(s.Width, left) : new Size(left, s.Height)); along += _down ? c.DesiredSize.Height : c.DesiredSize.Width; across = Math.Max(across, _down ? c.DesiredSize.Width : c.DesiredSize.Height); n++; }
        along += _gap * Math.Max(0, n - 1);
        return _down ? new Size(across, along) : new Size(along, across);
    }
    protected override Size ArrangeOverride(Size s)
    {
        var seen = Seen.ToList(); double Of(UIElement c) => _down ? c.DesiredSize.Height : c.DesiredSize.Width;
        double extra = Math.Max(0, (_down ? s.Height : s.Width) - seen.Sum(Of) - _gap * Math.Max(0, seen.Count - 1)), at = 0;
        foreach (var c in seen) { double size = Of(c) + (c == Fill ? extra : 0); c.Arrange(_down ? new Rect(0, at, s.Width, size) : new Rect(at, 0, size, s.Height)); at += size + _gap; }
        return s;
    }
}

/// <summary>The soft light along the top edge: "box-shadow: inset 0 8px 24px rgba(255, 255, 255, 0.12)".</summary>
sealed class Glow : FrameworkElement
{
    public double Radius { get; set; }
    public Glow() { IsHitTestVisible = false; Effect = new BlurEffect { Radius = 32, KernelType = KernelType.Gaussian }; }
    protected override void OnRender(DrawingContext d)
    {
        double w = ActualWidth, h = ActualHeight; if (w < 4 || h < 4) return;
        var hole = new RectangleGeometry(new Rect(0, 8, w, h), Radius, Radius);
        d.DrawGeometry(Parts.Hex("#1FFFFFFF"), null, new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(-50, -50, w + 100, h + 100)), hole));
    }
}

/// <summary>The equalizer: every 320 ms each bar goes to a new height.</summary>
sealed class Bars : Panel
{
    readonly double _most; static readonly Random Dice = new();
    public Bars(int count, double most) { _most = most; VerticalAlignment = VerticalAlignment.Center; for (int i = 0; i < count; i++) Children.Add(new Border { Width = 3, Height = 3, CornerRadius = new CornerRadius(1.5), Background = Brushes.White }); }
    protected override Size MeasureOverride(Size s) { foreach (UIElement c in Children) c.Measure(s); return new Size(Children.Count * 5 - 2, _most); }
    protected override Size ArrangeOverride(Size s) { for (int i = 0; i < Children.Count; i++) { double h = Children[i].DesiredSize.Height; Children[i].Arrange(new Rect(i * 5, (s.Height - h) / 2, 3, h)); } return s; }
    public Brush Colour { set { foreach (Border b in Children) b.Background = value; } }
    public void Tick(bool playing)
    {
        if (!Parts.Animated)
        {
            // still bars, uneven while something plays
            for (int i = 0; i < Children.Count; i++) { Children[i].BeginAnimation(HeightProperty, null); ((Border)Children[i]).Height = playing ? Math.Round(_most * new[] { .5, .9, .65, .8, .45 }[i]) : 3; }
            return;
        }
        foreach (Border b in Children)
        {
            var a = new DoubleAnimation(playing ? Math.Round(3 + Dice.NextDouble() * (_most - 3)) : 3, TimeSpan.FromMilliseconds(300)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
            Timeline.SetDesiredFrameRate(a, 30); b.BeginAnimation(HeightProperty, a);
        }
    }
}

/// <summary>stylesheet.css: the colours, text and buttons of the island.</summary>
static class Parts
{
    /// <summary>Windows' "Animation effects" setting.</summary>
    public static bool Animated { get; set; } = SystemParameters.ClientAreaAnimation;
    static readonly Dictionary<string, Brush> Brushes_ = [];
    public static Brush Hex(string c) { if (Brushes_.TryGetValue(c, out var b)) return b; b = (Brush)new BrushConverter().ConvertFromString(c)!; b.Freeze(); return Brushes_[c] = b; }
    public static readonly Brush Green = Hex("#30D158"), Orange = Hex("#FF9F0A"), Red = Hex("#FF453A"), Sky = Hex("#64D2FF"), Grey = Hex("#8E8E93"), Blue = Hex("#0A84FF"), Dark = Hex("#2C2C2E");

    /// <param name="pt">CSS points, as in the style sheet.</param>
    public static TextBlock Text(double pt, string colour = "#FFFFFF", int weight = 400, bool figures = false)
    {
        var t = new TextBlock { FontSize = pt * 96 / 72, Foreground = Hex(colour), FontWeight = FontWeight.FromOpenTypeWeight(weight), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        if (figures) System.Windows.Documents.Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
        return t;
    }
    public static TextBlock Wrapping(this TextBlock t) { t.TextWrapping = TextWrapping.Wrap; t.TextTrimming = TextTrimming.None; return t; }
    public static Icon Icon(string name, double size, Brush? colour = null) => new(name, size) { Foreground = colour ?? Brushes.White };
    public static Border Pad(UIElement what, double left, double top, double right, double bottom) => new() { Child = what, Padding = new Thickness(left, top, right, bottom) };

    /// <summary>What a text needs on one line.</summary>
    public static double Natural(this TextBlock t)
    {
        if (t.Visibility == Visibility.Collapsed) return 0;
        var copy = new TextBlock { Text = t.Text, FontFamily = t.FontFamily, FontSize = t.FontSize, FontWeight = t.FontWeight }; if (System.Windows.Documents.Typography.GetNumeralAlignment(t) == FontNumeralAlignment.Tabular) System.Windows.Documents.Typography.SetNumeralAlignment(copy, FontNumeralAlignment.Tabular);
        copy.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); return Math.Ceiling(copy.DesiredSize.Width) + 1;
    }
    public static double Natural(this UIElement e) { if (e is TextBlock t) return t.Natural(); if (e.Visibility == Visibility.Collapsed) return 0; e.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); return Math.Ceiling(e.DesiredSize.Width); }

    /// <summary>A thin bar that fills up.</summary>
    public static (Grid Bar, Border Fill) Track(double width)
    {
        var fill = new Border { Height = 5, CornerRadius = new CornerRadius(2.5), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        return (new Grid { Width = width, Height = 5, VerticalAlignment = VerticalAlignment.Center, Children = { new Border { Background = Hex("#2EFFFFFF"), CornerRadius = new CornerRadius(2.5) }, fill } }, fill);
    }

    /// <param name="edge">The line around it, or null.</param>
    public static Button Button(string name, UIElement content, Thickness pad, string back, string hover, string press, string? edge, Action run)
    {
        var round = new FrameworkElementFactory(typeof(Round), "Back");
        round.SetValue(Round.MaxProperty, 999.0); round.SetValue(Border.BackgroundProperty, Hex(back)); round.SetValue(Border.PaddingProperty, pad);
        if (edge != null) { round.SetValue(Border.BorderBrushProperty, Hex(edge)); round.SetValue(Border.BorderThicknessProperty, new Thickness(1)); }
        var inside = new FrameworkElementFactory(typeof(ContentPresenter)); inside.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center); inside.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center); round.AppendChild(inside);
        var t = new ControlTemplate(typeof(Button)) { VisualTree = round };
        foreach (var (p, c) in new[] { (UIElement.IsMouseOverProperty, hover), (ButtonBase.IsPressedProperty, press) }) t.Triggers.Add(new Trigger { Property = p, Value = true, Setters = { new Setter(Border.BackgroundProperty, Hex(c), "Back") } });
        t.Triggers.Add(new Trigger { Property = UIElement.IsEnabledProperty, Value = false, Setters = { new Setter(UIElement.OpacityProperty, 90 / 255.0) } });
        var b = new Button { Template = t, Content = content, Focusable = false, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => run(); b.MouseLeftButtonUp += (_, e) => e.Handled = true; b.MouseRightButtonUp += (_, e) => e.Handled = true;
        return b;
    }
    static TextBlock Label(string text, double pt, int weight) { var t = Text(pt, weight: weight); t.Text = text; return t; }
    /// <summary>.ci-btn: the player's buttons.</summary>
    public static Button Control(string name, Icon icon, Action run) => Button(name, icon, new Thickness(6), "#00FFFFFF", "#1FFFFFFF", "#38FFFFFF", null, run);
    /// <summary>.ci-close: ✕</summary>
    public static Button Close(Action run)
    {
        var x = Icon("window-close", 12, Hex("#AEAEB2")); var b = Button("Close", x, new Thickness(5), "#1AFFFFFF", "#33FFFFFF", "#47FFFFFF", null, run);
        b.MouseEnter += (_, _) => x.Foreground = Brushes.White; b.MouseLeave += (_, _) => x.Foreground = Hex("#AEAEB2"); return b;
    }
    /// <summary>.ci-open: what to do with something copied.</summary>
    public static Button Suggestion(string text, bool primary, Action run) => primary ? Button(text, Label(text, 9.5, 700), new Thickness(16, 6, 16, 6), "#D90A84FF", "#409CFF", "#0060DF", "#59FFFFFF", run) : Button(text, Label(text, 9.5, 700), new Thickness(16, 6, 16, 6), "#29FFFFFF", "#38FFFFFF", "#4DFFFFFF", "#40FFFFFF", run);
    /// <summary>.ci-notif-action: under an opened notification.</summary>
    public static Button Answer(string text, bool primary, Action run) => primary ? Button(text, Label(text, 9, 600), new Thickness(14, 5, 14, 5), "#E60A84FF", "#409CFF", "#0060DF", "#4DFFFFFF", run) : Button(text, Label(text, 9, 600), new Thickness(14, 5, 14, 5), "#29FFFFFF", "#3DFFFFFF", "#52FFFFFF", "#38FFFFFF", run);
    /// <summary>.ci-link: a link inside a notification.</summary>
    public static Button Link(TextBlock text, Action run) => Button("Open link", new Box(false, 6, Icon("web-browser", 12, Sky), text, Icon("adw-external-link", 11, Grey)), new Thickness(10, 4, 10, 4), "#24FFFFFF", "#2EFFFFFF", "#42FFFFFF", "#38FFFFFF", run);
}
