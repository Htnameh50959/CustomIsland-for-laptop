using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Microsoft.Win32;

namespace Adw;

/// <summary>libadwaita's colours, light and dark, and the text sizes that go with them.</summary>
public static class Look
{
    /// <summary>11 pt, GNOME's text size; "smaller" is a sixth less.</summary>
    public const double Size = 11 * 96 / 72.0, Smaller = Size / 1.2;
    public static readonly FontFamily Font = new("Segoe UI Variable Text, Segoe UI");

    static readonly Dictionary<string, (string Light, string Dark)> Palette = new()
    {
        ["window"] = ("#FAFAFA", "#242424"), ["fg"] = ("#CC000000", "#FFFFFF"), ["card"] = ("#FFFFFF", "#14FFFFFF"), ["card.shade"] = ("#12000000", "#5C000000"), ["header.shade"] = ("#1F000000", "#5C000000"),
        ["popover"] = ("#FFFFFF", "#383838"), ["popover.line"] = ("#24000000", "#24000000"), ["dialog"] = ("#FAFAFA", "#383838"), ["dim"] = ("#24000000", "#80000000"),
        ["accent"] = ("#3584E4", "#3584E4"), ["accent.text"] = ("#1C71D8", "#78AEED"), ["focus.line"] = ("#801C71D8", "#8078AEED"), ["destructive"] = ("#E01B24", "#C01C28"), ["destructive.text"] = ("#C01C28", "#FF7B63"),
        ["knob"] = ("#FFFFFF", "#D2D2D2"),
    };
    static readonly int[] Tints = [3, 5, 7, 8, 10, 13, 15, 20, 30, 40];

    public static bool Dark { get; private set; }
    public static event Action? Changed;
    static bool? _forced;

    /// <summary>Once, before the first window. Follows Windows' light or dark setting unless <paramref name="dark"/> says which.</summary>
    public static void Install(bool? dark = null)
    {
        _forced = dark;
        Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Adw;component/Adw.xaml") });
        Apply();
        SystemEvents.UserPreferenceChanged += (_, e) => { if (_forced == null && e.Category == UserPreferenceCategory.General) Application.Current?.Dispatcher.BeginInvoke(Apply); };
    }

    static void Apply()
    {
        Dark = _forced ?? Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;
        var r = Application.Current.Resources;
        foreach (var (k, (light, dark)) in Palette) r["adw." + k] = Solid((Color)ColorConverter.ConvertFromString(Dark ? dark : light));
        // "alpha(currentColor, x)": the text colour, which is itself see-through in the light look
        foreach (int t in Tints) r[$"adw.fg{t:00}"] = Solid(Dark ? Color.FromArgb((byte)Math.Round(t * 2.55), 255, 255, 255) : Color.FromArgb((byte)Math.Round(t * 2.04), 0, 0, 0));
        Changed?.Invoke();
    }
    static SolidColorBrush Solid(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    public static readonly DependencyProperty RadiusProperty = DependencyProperty.RegisterAttached("Radius", typeof(double), typeof(Look), new FrameworkPropertyMetadata(6.0));
    public static double GetRadius(DependencyObject o) => (double)o.GetValue(RadiusProperty);
    public static void SetRadius(DependencyObject o, double v) => o.SetValue(RadiusProperty, v);

    internal static T Ink<T>(this T e, string key) where T : FrameworkElement { e.SetResourceReference(TextElement.ForegroundProperty, "adw." + key); return e; }
    internal static T Fill<T>(this T e, string key) where T : FrameworkElement { e.SetResourceReference(e is Border ? Border.BackgroundProperty : e is Panel ? Panel.BackgroundProperty : Control.BackgroundProperty, "adw." + key); return e; }
    internal static T Styled<T>(this T e, string key) where T : FrameworkElement { e.SetResourceReference(FrameworkElement.StyleProperty, "adw." + key); return e; }
    internal static TextBlock Text(string t, double size = Size, bool bold = false, bool dim = false) => new() { Text = t, FontSize = size, FontWeight = bold ? FontWeights.Bold : FontWeights.Normal, Opacity = dim ? .55 : 1, TextWrapping = TextWrapping.Wrap };
}

/// <summary>A border whose corners are never rounder than half its height, so a big Max makes a pill.</summary>
public class Round : Border
{
    public static readonly DependencyProperty MaxProperty = DependencyProperty.Register(nameof(Max), typeof(double), typeof(Round), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsArrange));
    public double Max { get => (double)GetValue(MaxProperty); set => SetValue(MaxProperty, value); }
    protected override Size ArrangeOverride(Size s)
    {
        double r = Math.Min(Max, Math.Min(s.Width, s.Height) / 2);
        if (CornerRadius.TopLeft != r) CornerRadius = new CornerRadius(r);
        return base.ArrangeOverride(s);
    }
}

/// <summary>One of GNOME's symbolic icons, in the colour of the text around it.</summary>
public sealed class Icon : FrameworkElement
{
    static readonly Dictionary<string, List<(Geometry Shape, double Opacity)>> All = [];
    static Icon() => Add(typeof(Icon).Assembly.GetManifestResourceStream("icons.txt")!);

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(nameof(Kind), typeof(string), typeof(Icon), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(nameof(Size), typeof(double), typeof(Icon), new FrameworkPropertyMetadata(16.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(Icon), new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));
    public string Kind { get => (string)GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    public Icon() { HorizontalAlignment = HorizontalAlignment.Center; VerticalAlignment = VerticalAlignment.Center; IsHitTestVisible = false; }
    public Icon(string kind, double size = 16) : this() { Kind = kind; Size = size; }

    /// <summary>More icons, from a file made by tools/icons.py.</summary>
    public static void Add(Stream file)
    {
        using var r = new StreamReader(file);
        var fresh = new Dictionary<string, List<(Geometry, double)>>();
        while (r.ReadLine() is { } l)
        {
            if (l.Split('\t') is not [var name, var opacity, var path]) continue;
            // F1: SVG fills overlapping shapes, WPF would cut them out
            var g = Geometry.Parse("F1 " + path); g.Freeze();
            if (!fresh.TryGetValue(name, out var parts)) fresh[name] = parts = [];
            parts.Add((g, double.Parse(opacity, CultureInfo.InvariantCulture)));
        }
        foreach (var (k, v) in fresh) All[k] = v;
    }

    protected override Size MeasureOverride(Size _) => new(Size, Size);
    protected override void OnRender(DrawingContext d)
    {
        if (Size <= 0 || !All.TryGetValue(Kind ?? "", out var parts)) return;
        d.PushTransform(new ScaleTransform(Size / 16, Size / 16));
        foreach (var (shape, opacity) in parts) { if (opacity < 1) d.PushOpacity(opacity); d.DrawGeometry(Foreground, null, shape); if (opacity < 1) d.Pop(); }
        d.Pop();
    }
}

/// <summary>Keeps a page readable in a wide window: never wider than 600, and easing towards that from 400 (AdwClamp).</summary>
public sealed class Clamp : Decorator
{
    public double Most { get; set; } = 600;
    public double Tight { get; set; } = 400;
    double For(double all)
    {
        if (double.IsInfinity(all)) return Most;
        double upper = Tight + 3 * (Most - Tight);
        if (all <= Tight) return all;
        if (all >= upper) return Most;
        double p = 1 - (all - Tight) / (upper - Tight);
        return Math.Round(Tight + (Most - Tight) * (1 - p * p * p));
    }
    protected override Size MeasureOverride(Size s) { double w = For(s.Width); Child?.Measure(new Size(w, s.Height)); return new Size(Math.Min(w, s.Width), Child?.DesiredSize.Height ?? 0); }
    protected override Size ArrangeOverride(Size s) { double w = For(s.Width); Child?.Arrange(new Rect(Math.Round((s.Width - w) / 2), 0, w, s.Height)); return s; }
}
