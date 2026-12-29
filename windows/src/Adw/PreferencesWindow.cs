using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Adw;

/// <summary>A page of groups, with its name and icon in the title bar.</summary>
public sealed class Page(string title, string icon, params Group[] groups)
{
    public string Title { get; } = title;
    public string Icon { get; } = icon;
    public List<Group> Groups { get; } = [.. groups];
    public Page Add(Group g) { Groups.Add(g); return this; }
    internal ScrollViewer? View;
}

/// <summary>A window of settings: pages in the title bar (below, when it's narrow) and a search over all of them.</summary>
public class PreferencesWindow : Window
{
    readonly List<Page> _pages = [];
    readonly Grid _body = new(), _title = new(), _root = new();
    readonly UniformGrid _wide = new() { Rows = 1, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, _narrow = new() { Rows = 1, HorizontalAlignment = HorizontalAlignment.Center };
    readonly Border _bottom; readonly TextBlock _name;
    readonly Border _undershoot = new() { Height = 4, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    readonly ToggleButton _find; readonly TextBox _query; readonly Border _searchBox; readonly ScrollViewer _results; readonly StackPanel _found = new();
    int _at = -1;

    /// <param name="width">GNOME's own size for these windows is 620 × 760.</param>
    public PreferencesWindow(string title, IEnumerable<Page> pages, double width = 620, double height = 760)
    {
        Title = title; Width = width; Height = Math.Min(height, SystemParameters.WorkArea.Height); MinWidth = 360; MinHeight = 300; WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = Look.Font; FontSize = Look.Size; UseLayoutRounding = true; this.Fill("window").Ink("fg"); SetResourceReference(ForegroundProperty, "adw.fg");
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 46, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0, 0, 0, 1), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false });

        _find = Hit(new ToggleButton { Content = new Icon("edit-find"), Width = 34, Padding = new Thickness(0), ToolTip = "Search" }.Styled("flat")); AutomationProperties.SetName(_find, "Search");
        _find.Click += (_, _) => Searching(_find.IsChecked == true);
        var close = Hit(new Button { Content = new Icon("window-close"), ToolTip = "Close" }.Styled("caption")); AutomationProperties.SetName(close, "Close"); close.Click += (_, _) => Close();

        _query = new TextBox { FontSize = Look.Size, Height = 34 }.Styled("text"); AutomationProperties.SetName(_query, "Search preferences"); _query.TextChanged += (_, _) => Find();
        var hint = Look.Text("Search preferences", dim: true); hint.VerticalAlignment = VerticalAlignment.Center; hint.IsHitTestVisible = false; hint.TextWrapping = TextWrapping.NoWrap;
        var clear = new Button { Content = new Icon("edit-clear"), Width = 24, MinHeight = 24, Padding = new Thickness(0), Focusable = false, Visibility = Visibility.Collapsed, Opacity = .7 }.Styled("flat"); AutomationProperties.SetName(clear, "Clear"); clear.Click += (_, _) => { _query.Clear(); _query.Focus(); };
        _query.TextChanged += (_, _) => { hint.Visibility = _query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; clear.Visibility = _query.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible; };
        var glass = new Icon("edit-find") { Margin = new Thickness(0, 0, 6, 0), Opacity = .7 };
        var line = new DockPanel(); DockPanel.SetDock(glass, Dock.Left); DockPanel.SetDock(clear, Dock.Right); line.Children.Add(glass); line.Children.Add(clear); line.Children.Add(new Grid { Children = { hint, _query } });
        _searchBox = Hit(new Border { CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(2), Padding = new Thickness(7, 0, 4, 0), Height = 34, MaxWidth = 400, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed, Child = line }.Fill("fg10")); _searchBox.SetResourceReference(Border.BorderBrushProperty, "adw.focus.line");
        _name = Look.Text(title, bold: true); _name.HorizontalAlignment = HorizontalAlignment.Center; _name.VerticalAlignment = VerticalAlignment.Center;
        foreach (var e in new UIElement[] { _wide, _name, _searchBox }) _title.Children.Add(e);

        // the middle is centred in the window, not in what the buttons leave
        var head = new Grid { Height = 46, Margin = new Thickness(6, 0, 6, 0) };
        foreach (var w in new[] { new GridLength(40), new GridLength(1, GridUnitType.Star), new GridLength(40) }) head.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        _find.HorizontalAlignment = HorizontalAlignment.Left; close.HorizontalAlignment = HorizontalAlignment.Right; Grid.SetColumn(_title, 1); Grid.SetColumn(close, 2);
        head.Children.Add(_find); head.Children.Add(_title); head.Children.Add(close);

        _results = new ScrollViewer { Visibility = Visibility.Collapsed, Content = new Clamp { Child = _found } }.Styled("scroll"); _found.Margin = new Thickness(12, 24, 12, 24);
        _bottom = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Child = _narrow, Padding = new Thickness(6), Visibility = Visibility.Collapsed }.Fill("window"); _bottom.SetResourceReference(Border.BorderBrushProperty, "adw.header.shade");
        _undershoot.SetResourceReference(Border.BorderBrushProperty, "adw.header.shade"); _undershoot.BorderThickness = new Thickness(0, 1, 0, 0);

        var all = new DockPanel(); DockPanel.SetDock(head, Dock.Top); DockPanel.SetDock(_bottom, Dock.Bottom); all.Children.Add(head); all.Children.Add(_bottom); all.Children.Add(new Grid { Children = { _body, _undershoot } });
        _body.Children.Add(_results);
        _root.Children.Add(all); Content = _root;
        foreach (var p in pages) AddPage(p);
        Visible = 0;
        SizeChanged += (_, _) => Fit(); StateChanged += (_, _) => _root.Margin = new Thickness(WindowState == WindowState.Maximized ? 7 : 0);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { Searching(true); e.Handled = true; }
            else if (e.Key == Key.Escape && _find.IsChecked == true) { Searching(false); e.Handled = true; }
        };
        PreviewTextInput += (_, e) => { if (_find.IsChecked != true && _root.Children.Count == 1 && Keyboard.FocusedElement is not TextBox && !string.IsNullOrWhiteSpace(e.Text) && !char.IsControl(e.Text[0])) { Searching(true); _query.Text = e.Text; _query.CaretIndex = e.Text.Length; e.Handled = true; } };
        Fit();
    }

    static T Hit<T>(T e) where T : UIElement { WindowChrome.SetIsHitTestVisibleInChrome(e, true); return e; }

    void AddPage(Page p)
    {
        int me = _pages.Count; _pages.Add(p);
        var column = new StackPanel { Margin = new Thickness(12, 24, 12, 24) };
        foreach (var g in p.Groups) { if (column.Children.Count > 0) g.Margin = new Thickness(0, 24, 0, 0); column.Children.Add(g); }
        p.View = new ScrollViewer { Content = new Clamp { Child = column }, Visibility = Visibility.Collapsed }.Styled("scroll"); p.View.ScrollChanged += (_, _) => Shade(); _body.Children.Add(p.View);
        RadioButton Tab(string group, UIElement face) { var b = Hit(new RadioButton { GroupName = group, Content = face, Margin = new Thickness(1.5, 0, 1.5, 0) }.Styled("switcher")); AutomationProperties.SetName(b, p.Title); b.Checked += (_, _) => { if (Visible != me) Visible = me; }; return b; }
        var words = new TextBlock { Text = p.Title, FontSize = Look.Size, VerticalAlignment = VerticalAlignment.Center };
        _wide.Children.Add(Tab("wide", new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 2, 12, 2), Children = { new Icon(p.Icon) { Margin = new Thickness(0, 0, 6, 0) }, words } }));
        _narrow.Children.Add(Tab("narrow", new StackPanel { MinWidth = 80, Margin = new Thickness(3, 4, 3, 2), Children = { new Icon(p.Icon), new TextBlock { Text = p.Title, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) } } }));
    }

    /// <summary>The page on view.</summary>
    public int Visible
    {
        get => _at;
        set
        {
            if (value < 0 || value >= _pages.Count) return;
            _at = value;
            for (int i = 0; i < _pages.Count; i++) { _pages[i].View!.Visibility = i == value ? Visibility.Visible : Visibility.Collapsed; ((RadioButton)_wide.Children[i]).IsChecked = ((RadioButton)_narrow.Children[i]).IsChecked = i == value; }
            _pages[value].View!.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120)));
            Shade();
        }
    }
    /// <summary>How far the page is scrolled down.</summary>
    public void ScrollTo(double y) => _pages[_at].View!.ScrollToVerticalOffset(y);

    void Shade() { var v = _find.IsChecked == true ? _results : _at < 0 ? null : _pages[_at].View; _undershoot.Visibility = v?.VerticalOffset > 0 ? Visibility.Visible : Visibility.Collapsed; }

    void Fit()
    {
        _wide.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double room = ActualWidth > 0 ? ActualWidth : Width; bool wide = room > 600 && _wide.DesiredSize.Width <= room - 92 || _pages.Count < 2, searching = _find.IsChecked == true;
        _wide.Visibility = wide && !searching && _pages.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        _name.Visibility = (!wide || _pages.Count < 2) && !searching ? Visibility.Visible : Visibility.Collapsed;
        _bottom.Visibility = wide || searching ? Visibility.Collapsed : Visibility.Visible; _searchBox.Visibility = searching ? Visibility.Visible : Visibility.Collapsed;
    }

    // ------------------------------------------------------------ search --
    /// <summary>Opens the search with this in it.</summary>
    public void Search(string text) { Searching(true); _query.Text = text; }
    void Searching(bool on)
    {
        _find.IsChecked = on; Fit(); _results.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (_at >= 0) _pages[_at].View!.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        if (on) { Find(); Dispatcher.BeginInvoke(DispatcherPriority.Input, () => _query.Focus()); } else _query.Clear();
        Shade();
    }
    void Find()
    {
        _found.Children.Clear(); var q = _query.Text.Trim(); if (q.Length == 0) return;
        var hits = new Group();
        foreach (var p in _pages) foreach (var g in p.Groups) foreach (var r in g.Rows)
            if (r.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase) || r.Subtitle.Contains(q, StringComparison.CurrentCultureIgnoreCase))
                hits.Add(new ActionRow(r.Title, g.Title.Length > 0 ? $"{p.Title} → {g.Title}" : p.Title, null, () => Show(p, r)));
        if (hits.Rows.Count > 0) { _found.Children.Add(hits); return; }
        var none = Look.Text("No Results Found", 24, true); var hint = Look.Text("Try a different search.");
        foreach (var t in new[] { none, hint }) { t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 12, 0, 0); }
        _found.Children.Add(new StackPanel { Margin = new Thickness(0, 60, 0, 0), Children = { new Icon("edit-find", 128) { Opacity = .55, Margin = new Thickness(0, 0, 0, 24) }, none, hint } });
    }
    void Show(Page p, Row r)
    {
        Searching(false); Visible = _pages.IndexOf(p);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { r.BringIntoView(); r.Focus(); });
    }

    // ------------------------------------------------------------ questions --
    /// <summary>A question over the window. The dangerous answer is red; Escape is "no".</summary>
    public void Ask(string heading, string body, string no, string yes, bool dangerous, Action agreed)
    {
        var over = Hit(new Grid { Opacity = 0 });
        void Gone() { var a = new DoubleAnimation(0, TimeSpan.FromMilliseconds(150)); a.Completed += (_, _) => _root.Children.Remove(over); over.IsHitTestVisible = false; over.BeginAnimation(OpacityProperty, a); }
        var h = Look.Text(heading, 20, true); h.FontWeight = FontWeights.ExtraBold; var b = Look.Text(body); b.Margin = new Thickness(0, 10, 0, 0); h.TextAlignment = b.TextAlignment = TextAlignment.Center;
        Button Answer(string text, Action run) { var x = new Button { Content = text }.Styled("response"); x.Click += (_, _) => { Gone(); run(); }; return x; }
        var n = Answer(no, () => { }); n.IsCancel = true; var y = Answer(yes, agreed); y.SetResourceReference(ForegroundProperty, dangerous ? "adw.destructive.text" : "adw.accent.text");
        var two = new Grid(); two.ColumnDefinitions.Add(new ColumnDefinition()); two.ColumnDefinitions.Add(new ColumnDefinition()); two.Children.Add(n);
        var right = new Border { BorderThickness = new Thickness(1, 0, 0, 0), Child = y }; right.SetResourceReference(Border.BorderBrushProperty, "adw.fg15"); Grid.SetColumn(right, 1); two.Children.Add(right);
        var foot = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Child = two }; foot.SetResourceReference(Border.BorderBrushProperty, "adw.fg15"); DockPanel.SetDock(foot, Dock.Bottom);
        var sheet = new DockPanel { Children = { foot, new StackPanel { Margin = new Thickness(30, 24, 30, 24), Children = { h, b } } } };
        var back = new Border { CornerRadius = new CornerRadius(13), Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 2, Direction = 270, Opacity = .25 } }.Fill("dialog");
        var box = new Grid { Width = 346, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Children = { back, sheet } };
        sheet.SizeChanged += (_, e) => sheet.Clip = new RectangleGeometry(new Rect(e.NewSize), 13, 13);
        AutomationProperties.SetName(box, heading); KeyboardNavigation.SetTabNavigation(box, KeyboardNavigationMode.Cycle);
        over.Children.Add(new Border().Fill("dim")); over.Children.Add(box); _root.Children.Add(over);
        over.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(200)));
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => n.Focus());
    }
}
