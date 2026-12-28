using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Island.Core;
using Microsoft.Win32;
using WinCommon;

namespace IslandApp;

sealed class SpringEase : EasingFunctionBase
{
    public SpringEase() => EasingMode = EasingMode.EaseIn;
    protected override double EaseInCore(double t) => Motion.Spring(t);
    protected override Freezable CreateInstanceCore() => new SpringEase();
}

/// <summary>The pill at the top of the screen. The window is a fixed, see-through area; only the pill
/// inside it moves, and Windows passes clicks beside it through to what's behind.</summary>
public sealed class IslandWindow : Window
{
    const double Area = 640, AreaHeight = 460;
    static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    static Brush Hex(string c) { var b = (Brush)new BrushConverter().ConvertFromString(c)!; b.Freeze(); return b; }
    static readonly Brush Blue = Hex("#D90A84FF"), Green = Hex("#30D158"), Orange = Hex("#FF9F0A"), Red = Hex("#FF453A"), Sky = Hex("#64D2FF"),
        Grey = Hex("#8E8E93"), Soft = Hex("#C7C7CC"), Dark = Hex("#2C2C2E"), Glass = Hex("#29FFFFFF"), GlassEdge = Hex("#38FFFFFF"), Track = Hex("#2EFFFFFF");

    public event Action? OpenSettings;
    readonly Settings _s;
    readonly Border _pill;
    readonly Grid _stage = new() { ClipToBounds = true };
    readonly Dictionary<string, FrameworkElement> _views = [];
    string _view = "", _activity = "";
    readonly DispatcherTimer _activityTimer = new(), _hover = new(), _second = new() { Interval = TimeSpan.FromSeconds(1) };
    DateTime _activityEnds;
    bool _expanded, _over, _full;
    double _toW, _toH;

    readonly MediaWatcher _media;
    readonly NotificationWatcher _notes = new();
    readonly NoteQueue _queue = new();
    readonly BluetoothWatcher _bt = new();
    readonly BrightnessWatcher _bright = new();
    SpeakerVolume? _volume;
    float _level = -1; bool _muted;
    NowPlaying? _np;
    Using _using = new(false, false, false, 0);
    int _micFor, _camFor, _tick;
    bool? _dnd;
    bool? _plugged;
    string? _lastCopy, _fromPhone; DateTime _lastCopyAt;
    Action? _linkMain;
    nint _hwnd;

    // parts of the views that change
    readonly Border _artSmall = Art(6), _artBig = Art(14);
    readonly StackPanel _barsSmall = Bars(4), _barsBig = Bars(5);
    readonly TextBlock _clock = T(14, "#FFFFFF", 700), _player = T(11, "#8E8E93", 600), _title = T(15.5, "#FFFFFF", 700), _artist = T(13, "#A1A1A6"), _elapsed = T(11.5, "#8E8E93"), _left = T(11.5, "#8E8E93");
    readonly TextBlock _play = Icon("\uE768", 24), _osdIcon = Icon("\uE995", 15), _osdLabel = T(13.5, "#FFFFFF", 600), _osdPercent = T(13.5, "#FFFFFF", 700);
    readonly Border _progress = Fill(), _osdFill = Fill(), _xferFill = Fill();
    readonly TextBlock _xferIcon = Icon("\uE74A", 14), _xferLabel = T(13.5, "#FFFFFF", 600), _xferPercent = T(13.5, "#FFFFFF", 700), _xferSpeed = T(11.5, "#8E8E93");
    readonly TextBlock _statusIcon = Icon("\uE702", 15), _statusLabel = T(13.5, "#FFFFFF", 600), _statusValue = T(13.5, "#FFFFFF", 600);
    readonly TextBlock _chargeIcon = Icon("\uE945", 15), _chargeText = T(13.5, "#FFFFFF", 600), _chargePercent = T(13.5, "#30D158", 700);
    readonly TextBlock _noteApp = T(11.5, "#8E8E93", 600), _noteTitle = T(14, "#FFFFFF", 700), _noteBody = T(12.7, "#C7C7CC"), _noteLinkText = T(12, "#64D2FF", 600);
    readonly Border _noteIcon = new() { Width = 42, Height = 42, CornerRadius = new CornerRadius(10), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 14, 0) };
    readonly Button _noteLink;
    readonly TextBlock _linkIcon = Icon("\uE774", 20), _linkKind = T(11.5, "#8E8E93", 600), _linkText = T(13.5, "#FFFFFF", 600);
    readonly StackPanel _linkButtons = Row(6);
    readonly TextBlock _mic = Icon("\uE720", 15), _cam = Icon("\uE722", 15), _hot = Icon("\uE88A", 15), _hotCount = T(13.5, "#30D158", 700);

    public IslandWindow(Settings s)
    {
        _s = s; _media = new MediaWatcher(s);
        Title = "Island"; WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false; Topmost = true; ShowActivated = false; Width = Area; Height = AreaHeight; Focusable = false;
        FontFamily = new FontFamily("Segoe UI Variable, Segoe UI"); Foreground = Brushes.White;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);

        _pill = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, BorderThickness = new Thickness(1), BorderBrush = Hex("#24FFFFFF"),
            Background = new LinearGradientBrush(Color.FromArgb(240, 30, 30, 36), Color.FromArgb(247, 4, 4, 6), 90), Child = _stage, Opacity = 0, Width = 32, Height = 32,
            Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = .35, Direction = 270 },
        };
        _pill.SizeChanged += (_, _) => _pill.CornerRadius = new CornerRadius(Math.Min(30, _pill.ActualHeight / 2));
        Content = new Grid { Children = { _pill } };

        _noteLink = Click(Pad(Row(6, Icon("\uE774", 11, Sky), _noteLinkText), 10, 4), () => { if (_queue.Current?.Link is { } l) AppHost.Open(l); EndNote(true); }, Hex("#24FFFFFF"));
        _noteLink.HorizontalAlignment = HorizontalAlignment.Left; _noteLink.Margin = new Thickness(0, 6, 0, 0);
        BuildViews();

        _pill.MouseEnter += (_, _) => { _over = true; _hover.Interval = TimeSpan.FromMilliseconds(180); _hover.Start(); };
        _pill.MouseLeave += (_, _) => { _over = false; _hover.Interval = TimeSpan.FromMilliseconds(380); _hover.Start(); };
        _hover.Tick += (_, _) => { _hover.Stop(); if (_expanded != _over) { _expanded = _over; Render(); } };
        _pill.MouseLeftButtonUp += (_, e) => { if (!e.Handled) Clicked(); };
        _pill.MouseRightButtonUp += (_, _) => RightClicked();
        _pill.MouseWheel += (_, e) =>
        {
            if (_activity == "notif") EndNote(false);
            else if (_np != null) { if (e.Delta < 0) _media.Next(); else _media.Previous(); }
        };
        _activityTimer.Tick += (_, _) => ActivityOver();
        _second.Tick += (_, _) => EverySecond();

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            SetWindowLongPtr(_hwnd, -20, GetWindowLongPtr(_hwnd, -20) | 0x08000000 | 0x80);     // never takes the keyboard, not in Alt+Tab
            HwndSource.FromHwnd(_hwnd)!.AddHook(Hook);
            AddClipboardFormatListener(_hwnd);
            Place();
        };
        SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.BeginInvoke(Place);
        SystemEvents.UserPreferenceChanged += (_, _) => Dispatcher.BeginInvoke(Place);
        Loaded += async (_, _) => { Render(); await StartWatching(); };
    }

    void Place() { var a = SystemParameters.WorkArea; Left = a.Left + (a.Width - Area) / 2; Top = a.Top + _s.TopGap; }

    public void Apply() { Place(); BuildViews(); _view = ""; Render(); }

    async Task StartWatching()
    {
        _media.Changed += (np, art, isNew) => Dispatcher.BeginInvoke(() => OnMedia(np, art, isNew));
        _notes.Added += n => Dispatcher.BeginInvoke(() => OnNote(n));
        _notes.Removed += id => Dispatcher.BeginInvoke(() => { if (_queue.Remove(id) && _activity == "notif") EndNote(false); });
        _bt.Changed += (name, on) => Dispatcher.BeginInvoke(() => { if (_s.Devices) ShowStatus("\uE702", name.Length > 0 ? name : "Bluetooth device", on ? "Connected" : "Disconnected", on); });
        _bright.Changed += v => Dispatcher.BeginInvoke(() => { if (_s.Volume) ShowOsd("\uE706", "Brightness", v); });
        _bt.Start(); _bright.Start(); WatchVolume(); ListenForPhone();
        SystemEvents.PowerModeChanged += (_, _) => Dispatcher.BeginInvoke(CheckPower);
        CheckPower();
        _second.Start();
        await _media.StartAsync();
        await _notes.StartAsync();
    }

    async void EverySecond()
    {
        _tick++;
        bool full = SystemState.FullScreen();
        if (full != _full) { _full = full; Render(); }
        if (!_full && _tick % 5 == 0) SetWindowPos(_hwnd, -1, 0, 0, 0, 0, 0x13);        // stay above windows that also ask to be on top
        if (_tick % 3 == 0 && SpeakerVolume.DefaultId() is { } id && id != _volume?.Id) WatchVolume();
        if (_s.Privacy)
        {
            _micFor = SystemState.InUse("microphone") ? _micFor + 1 : 0; _camFor = SystemState.InUse("webcam") ? _camFor + 1 : 0;
            var hot = _tick % 5 == 1 ? await Task.Run(SystemState.Hotspot) : (_using.Hotspot, _using.HotspotDevices);
            SetUsing(new Using(_micFor >= 2, _camFor >= 2, hot.Item1, hot.Item2));
        }
        else SetUsing(new Using(false, false, false, 0));
        var dnd = SystemState.DoNotDisturb();
        if (_dnd != null && dnd != null && dnd != _dnd && _s.Devices) ShowStatus("\uE708", "Do not disturb", dnd == true ? "On" : "Off", dnd == true);
        _dnd = dnd;
        await _media.PollAsync();
        if (_s.Notifications) await _notes.PollAsync();
        if (_expanded) UpdateProgress();
        _clock.Text = DateTime.Now.ToShortTimeString();
    }

    // ------------------------------------------------------------ building blocks --
    static TextBlock T(double size, string color, int weight = 400) => new() { FontSize = size, Foreground = Hex(color), FontWeight = FontWeight.FromOpenTypeWeight(weight), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    static TextBlock Icon(string glyph, double size, Brush? b = null) => new() { Text = glyph, FontFamily = Icons, FontSize = size, Foreground = b ?? Brushes.White, VerticalAlignment = VerticalAlignment.Center };
    static Border Art(double r) => new() { CornerRadius = new CornerRadius(r), Background = Dark, VerticalAlignment = VerticalAlignment.Center, Child = new TextBlock { Text = "\uE8D6", FontFamily = Icons, Foreground = Grey, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
    static Border Fill() => new() { Height = 5, CornerRadius = new CornerRadius(2.5), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
    static Grid Bar(Border fill, double w) => new() { Width = w, Height = 5, VerticalAlignment = VerticalAlignment.Center, Children = { new Border { Background = Track, CornerRadius = new CornerRadius(2.5) }, fill } };
    static StackPanel Row(double gap, params UIElement[] items)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Tag = gap };
        foreach (var i in items) { if (p.Children.Count > 0) ((FrameworkElement)i).Margin = new Thickness(gap, 0, 0, 0); p.Children.Add(i); }
        return p;
    }
    static StackPanel Bars(int n)
    {
        var p = Row(2); p.Height = 18;
        for (int i = 0; i < n; i++) p.Children.Add(new Rectangle { Width = 3, Height = 18, RadiusX = 1.5, RadiusY = 1.5, Fill = Brushes.White, Margin = new Thickness(i > 0 ? 2 : 0, 0, 0, 0), RenderTransformOrigin = new Point(.5, .5), RenderTransform = new ScaleTransform(1, .2) });
        return p;
    }
    static Border Pad(UIElement c, double x, double y) => new() { Child = c, Padding = new Thickness(x, y, x, y) };
    static Button Click(UIElement content, Action run, Brush? back = null, double radius = 99)
    {
        // a bare template: Windows' own button look doesn't belong on the island
        var f = new FrameworkElementFactory(typeof(Border));
        f.SetValue(Border.BackgroundProperty, back ?? Brushes.Transparent); f.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius > 20 ? 14 : radius));
        var c = new FrameworkElementFactory(typeof(ContentPresenter)); f.AppendChild(c);
        var b = new Button { Template = new ControlTemplate(typeof(Button)) { VisualTree = f }, Content = content, Cursor = Cursors.Hand, Focusable = false, VerticalAlignment = VerticalAlignment.Center };
        b.MouseEnter += (_, _) => b.Opacity = .75; b.MouseLeave += (_, _) => b.Opacity = 1;
        b.Click += (_, _) => run();
        b.MouseLeftButtonUp += (_, e) => e.Handled = true;
        return b;
    }
    Button CloseButton(Action run) { var b = Click(new Border { Width = 24, Height = 24, Child = new TextBlock { Text = "\uE711", FontFamily = Icons, FontSize = 10, Foreground = Soft, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } }, run, Hex("#1AFFFFFF")); b.Margin = new Thickness(12, 0, 0, 0); return b; }
    static void Detach(params FrameworkElement[] all) { foreach (var e in all) { if (e.Parent is Panel p) p.Children.Remove(e); else if (e.Parent is Decorator d) d.Child = null; } }

    void BuildViews()
    {
        double H = _s.PillHeight;
        _stage.Children.Clear(); _views.Clear();
        Detach(_artSmall, _artBig, _barsSmall, _barsBig, _clock, _player, _title, _artist, _elapsed, _left, _play, _osdIcon, _osdLabel, _osdPercent, _progress, _osdFill, _xferFill, _xferIcon, _xferLabel, _xferPercent, _xferSpeed,
            _statusIcon, _statusLabel, _statusValue, _chargeIcon, _chargeText, _chargePercent, _noteApp, _noteTitle, _noteBody, _noteIcon, _noteLink, _linkIcon, _linkKind, _linkText, _linkButtons, _mic, _cam, _hot, _hotCount);
        void Add(string name, FrameworkElement v) { v.Opacity = 0; v.Visibility = Visibility.Collapsed; v.HorizontalAlignment = HorizontalAlignment.Center; v.VerticalAlignment = VerticalAlignment.Center; v.RenderTransformOrigin = new Point(.5, .5); v.RenderTransform = new ScaleTransform(1, 1); _views[name] = v; _stage.Children.Add(v); }
        Border Pill(UIElement row, double h, double l, double r) => new() { Height = h, Padding = new Thickness(l, 0, r, 0), Child = row };

        Add("idle", new Border { Width = H, Height = H });
        _artSmall.Width = _artSmall.Height = H - 10; ((TextBlock)_artSmall.Child!).FontSize = (H - 10) * .5;
        Add("compact", Pill(Row(14, _artSmall, _clock, _barsSmall), H, 6, 12));

        // player
        _artBig.Width = _artBig.Height = 64; ((TextBlock)_artBig.Child!).FontSize = 28;
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 14, 0), Children = { _player, _title, _artist } };
        var top = new DockPanel(); DockPanel.SetDock(_artBig, Dock.Left); DockPanel.SetDock(_barsBig, Dock.Right); top.Children.Add(_artBig); top.Children.Add(_barsBig); top.Children.Add(words);
        var bar = Bar(_progress, 252); bar.Background = Brushes.Transparent; bar.Height = 5; bar.Cursor = Cursors.Hand;
        bar.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (_np is { } n && n.Length > TimeSpan.Zero) _media.Seek(n.Length * Math.Clamp(e.GetPosition(bar).X / 252, 0, 1)); };
        _elapsed.Width = _left.Width = 44; _left.TextAlignment = TextAlignment.Right;
        var prog = Row(10, _elapsed, bar, _left); prog.Margin = new Thickness(0, 12, 0, 10);
        Button Ctl(TextBlock t, Action a) => Click(new Border { Width = 40, Height = 36, Child = t }, a);
        _play.HorizontalAlignment = HorizontalAlignment.Center;
        TextBlock C(string g) { var i = Icon(g, 17); i.HorizontalAlignment = HorizontalAlignment.Center; return i; }
        var ctl = Row(18, Ctl(C("\uE892"), _media.Previous), Ctl(_play, _media.PlayPause), Ctl(C("\uE893"), _media.Next)); ctl.HorizontalAlignment = HorizontalAlignment.Center;
        Add("expanded", new Border { Width = 400, Padding = new Thickness(20, 16, 20, 10), Child = new StackPanel { Children = { top, prog, ctl } } });

        _osdPercent.Width = _xferPercent.Width = 42; _osdPercent.TextAlignment = _xferPercent.TextAlignment = TextAlignment.Right;
        Add("osd", Pill(Row(12, _osdIcon, _osdLabel, Bar(_osdFill, 130), _osdPercent), H + 8, 16, 16));
        Add("transfer", Pill(Row(10, _xferIcon, _xferLabel, Bar(_xferFill, 110), _xferPercent, _xferSpeed), H + 8, 16, 16));
        _statusLabel.MaxWidth = 260;
        Add("status", Pill(Row(12, _statusIcon, _statusLabel, _statusValue), H + 8, 18, 18));
        _chargeIcon.Foreground = Green;
        Add("charge", Pill(Row(12, _chargeIcon, _chargeText, _chargePercent), H + 8, 18, 18));
        _mic.Foreground = Orange; _cam.Foreground = Green; _hot.Foreground = Green;
        Add("privacy", Pill(Row(8, _mic, _cam, _hot, _hotCount), H, 12, 12));

        // notification
        _noteTitle.TextWrapping = _noteBody.TextWrapping = TextWrapping.Wrap; _noteTitle.MaxHeight = 40; _noteBody.MaxHeight = 190;
        var note = new DockPanel(); var close = CloseButton(() => EndNote(true)); close.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(_noteIcon, Dock.Left); DockPanel.SetDock(close, Dock.Right); note.Children.Add(_noteIcon); note.Children.Add(close);
        note.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _noteApp, _noteTitle, _noteBody, _noteLink } });
        Add("notif", new Border { Width = 380, Padding = new Thickness(18, 14, 18, 14), Child = note });

        // copied
        _linkIcon.Foreground = Sky; _linkText.MaxWidth = 230;
        var ltext = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _linkKind, _linkText } };
        Add("link", new Border { MinWidth = 240, Padding = new Thickness(18, 12, 14, 12), Child = Row(12, _linkIcon, ltext, _linkButtons, CloseButton(EndActivity)) });
    }

    // ------------------------------------------------------------ what to show --
    void Render()
    {
        string v = _full ? "" : _activity.Length > 0 ? _activity : _np != null ? (_expanded ? "expanded" : _np.Playing || _expanded ? "compact" : AnyUse ? "privacy" : "compact")
            : AnyUse ? "privacy" : _s.HideWhenIdle ? "" : "idle";
        if (v.Length == 0) { Fade(_pill, 0, 200); _pill.IsHitTestVisible = false; Bounce(false); Show(null); _view = ""; return; }
        var el = _views[v];
        el.Visibility = Visibility.Visible;
        el.Measure(new Size(Area - 40, AreaHeight - 30));
        // Measured at rest: the stage may still be smaller while it grows.
        var size = el.DesiredSize; double w = Math.Max(size.Width, size.Height) + 2, h = size.Height + 2;
        bool wasHidden = _view.Length == 0;
        if (w != _toW || h != _toH || wasHidden)
        {
            (_toW, _toH) = (w, h);
            if (wasHidden) { _pill.BeginAnimation(WidthProperty, null); _pill.BeginAnimation(HeightProperty, null); _pill.Width = Math.Max(20, h * .8); _pill.Height = Math.Max(16, h * .6); }
            Grow(WidthProperty, w); Grow(HeightProperty, h);
        }
        Fade(_pill, 1, 160); _pill.IsHitTestVisible = true;
        if (v != _view) { _view = v; Show(el); }
        Bounce(_np is { Playing: true } && v is "compact" or "expanded");
        if (v == "expanded") UpdateProgress();
    }

    bool AnyUse => _using.Mic || _using.Camera || _using.Hotspot;

    void Grow(DependencyProperty p, double to) => _pill.BeginAnimation(p, new DoubleAnimation(to, TimeSpan.FromMilliseconds(_s.AnimationMs)) { EasingFunction = new SpringEase() });
    static void Fade(UIElement e, double to, int ms) => e.BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)));

    void Show(FrameworkElement? on)
    {
        foreach (var v in _views.Values)
            if (v != on && v.Visibility == Visibility.Visible)
            {
                var a = new DoubleAnimation(0, TimeSpan.FromMilliseconds(90)); var gone = v;
                a.Completed += (_, _) => { if (_views.GetValueOrDefault(_view) != gone) gone.Visibility = Visibility.Collapsed; };
                v.BeginAnimation(OpacityProperty, a);
            }
        if (on == null) return;
        on.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(220)) { BeginTime = TimeSpan.FromMilliseconds(60) });
        var t = (ScaleTransform)on.RenderTransform; var grow = new DoubleAnimation(.9, 1, TimeSpan.FromMilliseconds(_s.AnimationMs)) { EasingFunction = new SpringEase() };
        t.BeginAnimation(ScaleTransform.ScaleXProperty, grow); t.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
    }

    bool _bouncing;
    void Bounce(bool on)
    {
        if (on == _bouncing) return;
        _bouncing = on;
        foreach (var bars in new[] { _barsSmall, _barsBig })
            for (int i = 0; i < bars.Children.Count; i++)
            {
                var a = new DoubleAnimation(.2, new[] { .7, 1, .85, .6, .9 }[i], TimeSpan.FromMilliseconds(380 + i * 70)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
                Timeline.SetDesiredFrameRate(a, 30);
                ((Rectangle)bars.Children[i]).RenderTransform.BeginAnimation(ScaleTransform.ScaleYProperty, on ? a : null);
            }
    }

    void ShowActivity(string kind, int ms)
    {
        if (_full) return;
        _activity = kind; _activityTimer.Stop(); _activityTimer.Interval = TimeSpan.FromMilliseconds(ms); _activityTimer.Start(); _activityEnds = DateTime.UtcNow.AddMilliseconds(ms);
        Render();
    }

    void ActivityOver()
    {
        _activityTimer.Stop();
        // reading it: keep it while the pointer is on it
        if (_over && _activity is "notif" or "link" && _over) { _activityTimer.Interval = TimeSpan.FromMilliseconds(700); _activityTimer.Start(); return; }
        if (_activity == "notif") EndNote(false); else EndActivity();
    }

    void EndActivity()
    {
        _activityTimer.Stop(); _activity = "";
        if (_queue.Current is { } n) ShowNote(n, 0);        // it was interrupted, or came meanwhile
        else Render();
    }

    void Clicked()
    {
        switch (_activity)
        {
            case "notif": var n = _queue.Current; if (n?.AppId is { Length: > 0 } id) AppHost.Open($@"shell:AppsFolder\{id}"); EndNote(true); break;
            case "link": _linkMain?.Invoke(); EndActivity(); break;
            case "": if (_np != null && !_expanded) { _expanded = true; Render(); } else if (_np == null) OpenSettings?.Invoke(); break;
            default: EndActivity(); break;
        }
    }

    void RightClicked()
    {
        if (_activity == "notif") EndNote(true); else if (_activity.Length > 0) EndActivity(); else if (_np != null) _media.PlayPause(); else OpenSettings?.Invoke();
    }

    // ------------------------------------------------------------ sources --
    static BitmapSource? Picture(byte[]? bytes, int size)
    {
        if (bytes == null) return null;
        try { var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelHeight = size; b.StreamSource = new MemoryStream(bytes); b.EndInit(); b.Freeze(); return b; }
        catch (Exception e) when (e is NotSupportedException or IOException or ArgumentException or InvalidOperationException or COMException) { return null; }
    }

    void OnMedia(NowPlaying? np, byte[]? art, bool newArt)
    {
        bool looks = (np == null) != (_np == null) || np?.Playing != _np?.Playing;
        _np = np;
        if (np != null)
        {
            _title.Text = np.Title.Length > 0 ? np.Title : "Playing"; _artist.Text = np.Artist; _artist.Visibility = np.Artist.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            var app = np.AppId.Split('!', '\\')[^1]; if (app.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) app = app[..^4];
            _player.Text = app.Split('.')[^1]; _play.Text = np.Playing ? "\uE769" : "\uE768"; _clock.Text = DateTime.Now.ToShortTimeString();
            if (newArt)
            {
                var pic = Picture(art, 192);
                foreach (var b in new[] { _artSmall, _artBig }) { b.Background = pic == null ? Dark : new ImageBrush(pic) { Stretch = Stretch.UniformToFill }; b.Child!.Visibility = pic == null ? Visibility.Visible : Visibility.Hidden; }
                Brush bars = Brushes.White;
                if (pic != null)
                {
                    var small = new FormatConvertedBitmap(new TransformedBitmap(pic, new ScaleTransform(24.0 / pic.PixelWidth, 24.0 / pic.PixelHeight)), PixelFormats.Bgra32, null, 0);
                    var px = new byte[small.PixelWidth * small.PixelHeight * 4]; small.CopyPixels(px, small.PixelWidth * 4, 0);
                    var (r, g, bl) = Accent.From(px); bars = new SolidColorBrush(Color.FromRgb(r, g, bl));
                }
                foreach (Rectangle x in _barsSmall.Children.OfType<Rectangle>().Concat(_barsBig.Children.OfType<Rectangle>())) x.Fill = bars;
            }
        }
        if (looks) Render();
    }

    static string Time(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
    void UpdateProgress()
    {
        if (_np is not { } n) return;
        var at = n.PositionNow; if (at < TimeSpan.Zero) at = TimeSpan.Zero; if (n.Length > TimeSpan.Zero && at > n.Length) at = n.Length;
        _elapsed.Text = Time(at); _left.Text = n.Length > TimeSpan.Zero ? "-" + Time(n.Length - at) : "";
        _progress.Width = n.Length > TimeSpan.Zero ? 252 * (at / n.Length) : 0;
    }

    void OnNote(Note n)
    {
        if (!_s.Notifications || _full || _s.RespectDnd && _dnd == true) return;
        if (_queue.Add(n)) { if (_activity is "" or "osd" or "status" or "charge" or "transfer") ShowNote(n, 0); }
        else if (_activity == "notif") _noteApp.Text = Heading(_queue.Current!, 0);
    }

    string Heading(Note n, int skipped) => n.App + (skipped > 0 ? $" · {skipped} NEW" : "") + (_queue.Waiting > 0 ? $" · {_queue.Waiting} MORE" : "");

    void ShowNote(Note n, int skipped)
    {
        _noteApp.Text = Heading(n, skipped); _noteTitle.Text = n.Title;
        _noteBody.Text = CopyAndGo.Cut(n.Body, 600); _noteBody.Visibility = n.Body.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        var pic = Picture(n.Icon as byte[], 84);
        _noteIcon.Background = pic == null ? Dark : new ImageBrush(pic) { Stretch = Stretch.Uniform };
        _noteIcon.Child = pic == null ? new TextBlock { Text = "\uE7ED", FontFamily = Icons, FontSize = 18, Foreground = Grey, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } : null;
        _noteLink.Visibility = n.Link == null ? Visibility.Collapsed : Visibility.Visible; if (n.Link != null) _noteLinkText.Text = CopyAndGo.PrettyLink(n.Link);
        _view = _view == "notif" ? "" : _view; ShowActivity("notif", NoteQueue.ShowFor(n, _s.NotificationMs, _queue.Waiting > 0));
    }

    void EndNote(bool dismiss)
    {
        if (dismiss && _queue.Current is { } c) _notes.Dismiss(c.Id);
        var (next, skipped) = _queue.Next();
        if (next != null) ShowNote(next, skipped); else EndActivity();
    }

    void WatchVolume()
    {
        _volume?.Dispose(); _volume = null;
        AppHost.Try("volume", () =>
        {
            _volume = new SpeakerVolume(null, (level, muted) => Dispatcher.BeginInvoke(() =>
            {
                bool changed = Math.Abs(level - _level) > .001 || muted != _muted; (_level, _muted) = (level, muted);
                if (!changed || !_s.Volume) return;
                int pct = (int)Math.Round(level * 100);
                ShowOsd(muted ? "\uE74F" : pct == 0 ? "\uE992" : pct < 34 ? "\uE993" : pct < 67 ? "\uE994" : "\uE995", muted ? "Muted" : "Volume", muted ? 0 : pct);
            }));
            (_level, _muted) = (_volume.Level, _volume.Muted);
        });
    }

    void ShowOsd(string icon, string label, int percent)
    {
        if (_activity is "notif" or "link") return;
        _osdIcon.Text = icon; _osdLabel.Text = label; _osdPercent.Text = $"{percent}%"; Slide(_osdFill, 130 * percent / 100.0, 90);
        ShowActivity("osd", 1600);
    }
    void Slide(Border fill, double w, int ms) => fill.BeginAnimation(WidthProperty, new DoubleAnimation(w, TimeSpan.FromMilliseconds(ms)));

    void ShowStatus(string icon, string label, string value, bool on)
    {
        if (_activity is "notif" or "link") return;
        _statusIcon.Text = icon; _statusLabel.Text = label; _statusValue.Text = value; _statusValue.Foreground = on ? Green : Grey;
        ShowActivity("status", 2600);
    }

    void CheckPower()
    {
        var p = System.Windows.Forms.SystemInformation.PowerStatus;
        bool plugged = p.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online; int pct = (int)Math.Round(Math.Min(1, p.BatteryLifePercent) * 100);
        bool battery = (p.BatteryChargeStatus & System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) == 0;
        if (_plugged is { } was && was != plugged && _s.Charging && battery) ShowCharge(plugged, pct);
        _plugged = plugged;
    }

    void ShowCharge(bool plugged, int pct)
    {
        if (_activity is "notif" or "link") return;
        _chargeIcon.Text = plugged ? "\uE945" : "\uE83F"; _chargeText.Text = plugged ? pct >= 100 ? "Charged" : "Charging" : "On battery"; _chargePercent.Text = $"{pct}%";
        _chargeIcon.Foreground = _chargePercent.Foreground = plugged ? Green : pct <= 20 ? Red : Brushes.White;
        ShowActivity("charge", 3000);
    }

    void SetUsing(Using u)
    {
        if (u == _using) return;
        _using = u;
        static Visibility V(bool b) => b ? Visibility.Visible : Visibility.Collapsed;
        _mic.Visibility = V(u.Mic); _cam.Visibility = V(u.Camera); _hot.Visibility = V(u.Hotspot); _hotCount.Visibility = V(u.Hotspot && u.HotspotDevices > 0); _hotCount.Text = u.HotspotDevices.ToString();
        var first = true; foreach (var i in new[] { _mic, _cam, _hot, _hotCount }) { i.Margin = new Thickness(first ? 0 : 8, 0, 0, 0); if (i.Visibility == Visibility.Visible) first = false; }
        Render();
    }

    // ------------------------------------------------------------ copy & go --
    nint Hook(nint h, int msg, nint w, nint l, ref bool handled)
    {
        if (msg == 0x031D) Dispatcher.BeginInvoke(DispatcherPriority.Background, OnCopied);     // WM_CLIPBOARDUPDATE
        if (msg == 0x0021) { handled = true; return 3; }                                          // WM_MOUSEACTIVATE: MA_NOACTIVATE
        return 0;
    }

    void OnCopied()
    {
        if (!_s.CopyAndGo || _full) return;
        string text;
        try
        {
            var d = Clipboard.GetDataObject();
            if (d == null || !d.GetDataPresent(DataFormats.UnicodeText)) return;
            // Password managers mark what they copy: say nothing at all about it.
            if (d.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing") || d.GetDataPresent("Clipboard Viewer Ignore")) return;
            if (d.GetDataPresent("CanIncludeInClipboardHistory") && d.GetData("CanIncludeInClipboardHistory") is MemoryStream m && m.Length >= 4 && m.ToArray().Take(4).All(b => b == 0)) return;
            text = d.GetData(DataFormats.UnicodeText) as string ?? "";
        }
        catch (Exception e) when (e is COMException or ExternalException or OutOfMemoryException) { return; }      // another app has it open
        ShowCopied(text);
    }

    void ShowCopied(string text)
    {
        var t = text.Trim();
        if (t == _lastCopy && DateTime.UtcNow - _lastCopyAt < TimeSpan.FromSeconds(1)) return;
        (_lastCopy, _lastCopyAt) = (t, DateTime.UtcNow);
        if (CopyAndGo.Look(t) is not { } c) return;
        _linkIcon.Text = c.Kind switch { CopyKind.Link => "\uE774", CopyKind.Email => "\uE715", CopyKind.Phone => "\uE717", CopyKind.Secret => "\uE72E", _ => "\uE8C8" };
        _linkKind.Text = t == _fromPhone ? "FROM PHONE" : c.Heading; _linkText.Text = c.Shown;
        _linkButtons.Children.Clear();
        foreach (var a in c.Actions)
        {
            var label = T(12.7, "#FFFFFF", 700); label.Text = a.Label;
            var b = Click(Pad(label, 14, 5), () => { AppHost.Open(a.Uri); EndActivity(); }, a.Primary ? Blue : Glass); b.Margin = new Thickness(_linkButtons.Children.Count > 0 ? 6 : 0, 0, 0, 0);
            _linkButtons.Children.Add(b);
        }
        _linkMain = c.Actions.Count > 0 ? () => AppHost.Open(c.Actions[0].Uri) : null;
        if (_activity == "notif") return;
        ShowActivity("link", 5000);
    }

    // ------------------------------------------------------------ PhoneLink --
    /// <summary>PhoneLink on this computer says how a transfer is going, and what was copied on the phone.</summary>
    void ListenForPhone() => Task.Run(async () =>
    {
        while (true)
        {
            try
            {
                using var pipe = new NamedPipeServerStream("staad.Island", PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync();
                using var r = new StreamReader(pipe);
                while (await r.ReadLineAsync() is { } line)
                {
                    if (line.Length > 200_000) break;
                    var j = JsonDocument.Parse(line).RootElement;
                    _ = Dispatcher.BeginInvoke(() => FromPhone(j));
                }
            }
            catch (Exception e) when (e is IOException or JsonException) { }
            catch (Exception e) { AppHost.Log($"PhoneLink messages: {e.Message}"); return; }
        }
    });

    void FromPhone(JsonElement j)
    {
        string S(string k) => j.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        double N(string k) => j.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
        bool B(string k) => j.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
        if (S("copied") is { Length: > 0 } copied) { _fromPhone = copied.Trim(); return; }
        bool sending = S("direction") == "send", finished = B("finished"), failed = B("failed"); double part = N("total") > 0 ? Math.Min(1, N("done") / N("total")) : 0;
        var files = N("files") > 1 ? $" · {N("files")} files" : "";
        _xferIcon.Text = finished ? failed ? "\uE783" : "\uE73E" : sending ? "\uE74A" : "\uE74B";
        _xferLabel.Text = finished ? $"{(failed ? "Not " : "")}{(sending ? "Sent" : "Received")}{files}" : $"{(sending ? "To" : "From")} {(S("peer") is { Length: > 0 } p ? p : "phone")}{files}";
        _xferPercent.Text = $"{Math.Round((finished && !failed ? 1 : part) * 100)}%"; _xferSpeed.Text = finished ? "" : S("speed");
        _xferSpeed.Visibility = _xferSpeed.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _xferFill.Background = !finished ? Brushes.White : failed ? Red : Green;
        Slide(_xferFill, 110 * (finished && !failed ? 1 : part), 400);
        if (_activity is not ("" or "transfer") && !finished || _activity == "notif") return;
        ShowActivity("transfer", finished ? 2600 : 5000);
    }

    /// <summary>Sample content, for checking the look: Island.exe --demo notif, or --demo all</summary>
    public void Demo(string view)
    {
        string[] all = ["osd", "status", "charge", "transfer", "link", "text", "notif", "privacy", "compact", "expanded"];
        int step = 0; bool cycle = view == "all";
        void Go()
        {
            if (cycle) { if (step >= all.Length) return; view = all[step++]; _queue.Clear(); EndActivity(); }
            switch (view)
            {
                case "compact" or "expanded":
 _second.Stop(); _expanded = view == "expanded";
                    OnMedia(new NowPlaying("Spotify.exe", "Clair de Lune", "Claude Debussy", true, true, true, TimeSpan.FromSeconds(83), TimeSpan.FromSeconds(302), DateTime.UtcNow), null, true); break;
                case "osd": ShowOsd("\uE994", "Volume", 62); break;
                case "status": ShowStatus("\uE702", "WH-1000XM5", "Connected", true); break;
                case "charge": ShowCharge(true, 74); break;
                case "privacy": _second.Stop(); SetUsing(new Using(true, true, true, 2)); break;
                case "link": ShowCopied("https://github.com/dotnet/wpf"); break;
                case "text": ShowCopied("meeting notes from Tuesday"); break;
                case "transfer": FromPhone(JsonDocument.Parse("""{"direction":"send","peer":"Pixel 8","files":3,"done":62,"total":100,"speed":"86 Mbit/s"}""").RootElement); break;
                case "notif": OnNote(new Note(1, "Messages", "Asha", "Are we still on for lunch? The place near the station has a table at one, and here is the menu: https://example.com/menu")); OnNote(new Note(2, "Mail", "x", "y")); break;
            }
        }
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) }; t.Tick += (_, _) => { if (!cycle) t.Stop(); Go(); if (_activity.Length > 0) { _activityTimer.Interval = TimeSpan.FromMinutes(1); } }; t.Start();
    }

    [DllImport("user32", EntryPoint = "GetWindowLongPtrW")] static extern nint GetWindowLongPtr(nint h, int i);
    [DllImport("user32", EntryPoint = "SetWindowLongPtrW")] static extern nint SetWindowLongPtr(nint h, int i, nint v);
    [DllImport("user32")] static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int hgt, uint flags);
    [DllImport("user32")] static extern bool AddClipboardFormatListener(nint h);
}
