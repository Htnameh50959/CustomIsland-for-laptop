using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Adw;
using Island.Core;
using Microsoft.Win32;
using WinCommon;
using static IslandApp.Parts;
using Icon = Adw.Icon;

namespace IslandApp;

/// <summary>island.js for Windows: one pill that springs between views, with the same sizes, colours and timing.
/// The window is a fixed, see-through area; only the pill inside it moves, and Windows passes clicks beside it through to what's behind.
/// What it listens to is in IslandWindow.Sources.cs.</summary>
public sealed partial class IslandWindow : Window
{
    const double AreaWidth = 720, AreaHeight = 620;

    readonly Settings _s;
    // pill: the shape; stage: the views, cut off at the pill's edge
    readonly Grid _pill = new() { Width = 2, Height = 2, Opacity = 0, RenderTransformOrigin = new Point(.5, .5), RenderTransform = new ScaleTransform(1, 1) };
    readonly Canvas _stage = new();
    readonly Border _back = new() { Background = new LinearGradientBrush(Color.FromArgb(240, 30, 30, 36), Color.FromArgb(247, 4, 4, 6), 90) }, _rim = new() { BorderThickness = new Thickness(1), BorderBrush = Hex("#24FFFFFF"), IsHitTestVisible = false };
    readonly Glow _glow = new();
    readonly Border _under = new() { Height = 2, CornerRadius = new CornerRadius(1), Background = Blue, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 1), IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    readonly Dictionary<string, FrameworkElement> _views = [];
    string _view = "", _activity = "";
    bool _sticky, _expanded, _over, _full, _shown;
    double _toW = 2, _toH = 2;
    readonly DispatcherTimer _activityTimer = new(), _nextTimer = new(), _hover = new(), _bars = new() { Interval = TimeSpan.FromMilliseconds(320) };
    int _held;
    nint _hwnd;
    Taskbar? _taskbar;

    // the parts of the views that change
    TextBlock _idleClock = null!, _compactClock = null!, _player = null!, _title = null!, _artist = null!, _elapsed = null!, _left = null!, _osdLabel = null!, _osdPercent = null!, _xferLabel = null!, _xferPercent = null!, _xferSpeed = null!,
        _statusTitle = null!, _statusValue = null!, _chargeText = null!, _chargePercent = null!, _noteApp = null!, _noteTitle = null!, _noteBody = null!, _noteLinkText = null!, _linkKind = null!, _linkText = null!, _hotCount = null!, _cardTitle = null!, _cardSize = null!, _cardPercent = null!, _cardSpeed = null!, _cardLeft = null!;
    Border _artSmall = null!, _artBig = null!, _fill = null!, _osdFill = null!, _xferFill = null!, _noteIcon = null!, _cardDisc = null!, _cardFill = null!;
    Grid _track = null!, _osdTrack = null!, _noteButtons = null!;
    Bars _barsSmall = null!, _barsBig = null!;
    Button _prev = null!, _play = null!, _next = null!, _noteLink = null!, _noteClose = null!, _linkClose = null!;
    Box _controls = null!, _linkButtons = null!, _cardUnder = null!;
    Icon _osdIcon = null!, _xferIcon = null!, _statusIcon = null!, _linkIcon = null!, _mic = null!, _cam = null!, _hot = null!, _cardIcon = null!;
    double _trackW;
    bool _noteOpen;
    Action? _linkMain;

    public IslandWindow(Settings s)
    {
        _s = s; _media = new MediaWatcher(s);
        Title = "Island"; WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false; Topmost = true; ShowActivated = false; Width = AreaWidth; Height = AreaHeight; Focusable = false; UseLayoutRounding = true;
        FontFamily = Look.Font; Foreground = Brushes.White;

        var inside = new Grid { Children = { _back, _glow, _stage, _under, _rim } }; _pill.Children.Add(inside);
        _pill.SizeChanged += (_, e) =>
        {
            double r = Math.Min(e.NewSize.Height / 2, _s.MaxRadius);
            _back.CornerRadius = _rim.CornerRadius = new CornerRadius(r); _glow.Radius = r; inside.Clip = new RectangleGeometry(new Rect(e.NewSize), r, r);
            LayViews(); PlaceUnder();
        };
        Content = new Grid { Children = { _pill } };
        Build();

        _pill.MouseEnter += (_, _) => Hover(true); _pill.MouseLeave += (_, _) => Hover(false);
        _hover.Tick += (_, _) => { _hover.Stop(); Expand(_over); };
        _pill.MouseLeftButtonUp += (_, e) => { if (!e.Handled) Clicked(true); };
        _pill.MouseRightButtonUp += (_, e) => { if (!e.Handled) Clicked(false); };
        _pill.MouseWheel += (_, e) => Scrolled(e.Delta > 0);
        _activityTimer.Tick += (_, _) => Expire();
        _nextTimer.Tick += (_, _) => { _nextTimer.Stop(); NextNote(); };
        _stalled.Tick += (_, _) => { _stalled.Stop(); _underway = null; PlaceUnder(); };
        _bars.Tick += (_, _) => (_view == "expanded" ? _barsBig : _barsSmall).Tick(true);

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            SetWindowLongPtr(_hwnd, -20, GetWindowLongPtr(_hwnd, -20) | 0x08000000 | 0x80);     // never takes the keyboard, not in Alt+Tab
            HwndSource.FromHwnd(_hwnd)!.AddHook(Hook);
            AddClipboardFormatListener(_hwnd);
            Place();
        };
        SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.BeginInvoke(LookForTaskbar);
        SystemEvents.UserPreferenceChanged += (_, _) => Dispatcher.BeginInvoke(() => { if (!_demo) Animated = SystemParameters.ClientAreaAnimation; Place(); });
        Loaded += async (_, _) => { Clock(); Render(); LookForTaskbar(); if (!_demo) await StartWatching(); };
    }

    // ------------------------------------------------------------ where it is --
    /// <summary>In the taskbar: next to the clock, or over it. With no taskbar to sit in, it floats.</summary>
    bool InBar => _s.Position != Settings.Below && _taskbar != null;
    bool Replaces => _s.Position == Settings.Replace && _taskbar != null;
    double Scale => _hwnd == 0 ? 1 : GetDpiForWindow(_hwnd) / 96.0;
    double H => InBar ? Math.Max(24, _taskbar!.Bar.Height / Scale - 2 * _s.TopGap) : Math.Max(16, _s.PillHeight);

    async void LookForTaskbar()
    {
        if (_s.Position == Settings.Below) { if (_taskbar != null) { _taskbar = null; Rebuild(); } return; }
        var now = await Task.Run(Taskbar.Find); if (now == _taskbar) return;
        bool same = _taskbar != null && now != null && now.Bar == _taskbar.Bar && now.Clock.Width == _taskbar.Clock.Width; _taskbar = now;
        if (same) Place(); else Rebuild();
    }

    void Place()
    {
        if (InBar)
        {
            // inside the bar; a card grows out of it, away from the screen's edge
            var t = _taskbar!; double k = Scale; bool below = t.Bar.Top > 0;
            double right = (Replaces ? t.Clock.Right : t.IconsLeft) / k - (Replaces ? 0 : _s.BesideGap);
            _pill.HorizontalAlignment = HorizontalAlignment.Right; _pill.VerticalAlignment = below ? VerticalAlignment.Bottom : VerticalAlignment.Top;
            Left = Math.Round(right) - AreaWidth; Top = below ? t.Bar.Bottom / k - _s.TopGap - AreaHeight : t.Bar.Top / k + _s.TopGap;
            return;
        }
        var a = SystemParameters.WorkArea; _pill.HorizontalAlignment = HorizontalAlignment.Center; _pill.VerticalAlignment = VerticalAlignment.Top;
        Left = SystemParameters.PrimaryScreenWidth / 2 - AreaWidth / 2; Top = a.Top + _s.TopGap;
    }

    /// <summary>The settings changed.</summary>
    public void Apply() { Place(); Rebuild(); LookForTaskbar(); }
    void Rebuild() { Place(); Build(); _view = ""; Clock(); Refill(); Render(); }

    // ------------------------------------------------------------ views --
    static Border Art(double size, double round) => new() { Width = size, Height = size, CornerRadius = new CornerRadius(round), Background = Dark, VerticalAlignment = VerticalAlignment.Center, Child = Icon("audio-x-generic", Math.Round(size * .5), Grey) };

    void Build()
    {
        double h = H; _stage.Children.Clear(); _views.Clear();
        void Add(string name, FrameworkElement v)
        {
            v.Opacity = 0; v.Visibility = Visibility.Collapsed; v.RenderTransformOrigin = new Point(.5, .5); v.RenderTransform = new ScaleTransform(1, 1);
            if (Replaces) v.MinWidth = Math.Ceiling(_taskbar!.Clock.Width / Scale);     // Windows' own clock is still there, under it
            _views[name] = v; _stage.Children.Add(v);
        }
        Border Pill(double height, double left, double right, Box row) => new() { Height = height, Padding = new Thickness(left, 0, right, 0), Child = row };

        _idleClock = Text(10.5, weight: 700, figures: true); _idleClock.HorizontalAlignment = HorizontalAlignment.Center;
        Add("idle", Replaces ? new Border { Height = h, Padding = new Thickness(8, 0, 8, 0), Child = _idleClock } : new Border { Width = _s.IdleWidth > 0 ? _s.IdleWidth : h, Height = h });

        _artSmall = Art(Math.Max(4, h - 8), 6); _compactClock = Text(10.5, weight: 700, figures: true); _compactClock.HorizontalAlignment = HorizontalAlignment.Center; _barsSmall = new Bars(4, Math.Round(h * .55));
        if (InBar && !Replaces) _compactClock.Visibility = Visibility.Collapsed;     // the clock is right next to it
        Add("compact", Pill(h, 4, 10, new Box(false, 14, _artSmall, _compactClock, _barsSmall) { Fill = _compactClock }));

        // the player
        _artBig = Art(64, 14); _player = Text(8.5, "#8E8E93", 600); _title = Text(11.5, weight: 700); _artist = Text(10, "#A1A1A6"); _barsBig = new Bars(5, 24);
        var words = new Box(true, 0, _player, _title, _artist) { VerticalAlignment = VerticalAlignment.Center };
        _elapsed = Text(8.5, "#8E8E93", figures: true); _left = Text(8.5, "#8E8E93", figures: true); _left.TextAlignment = TextAlignment.Right;
        (_track, _fill) = Track(80); _track.Background = Brushes.Transparent;
        _prev = Control("Previous", Icon("media-skip-backward", 20), _media.Previous); _play = Control("Play or pause", Icon("media-playback-start", 28), _media.PlayPause); _next = Control("Next", Icon("media-skip-forward", 20), _media.Next);
        _controls = new Box(false, 26, _prev, _play, _next) { HorizontalAlignment = HorizontalAlignment.Center };
        Add("expanded", Pad(new Box(true, 12, new Box(false, 14, _artBig, words, _barsBig) { Fill = words }, new Box(false, 10, _elapsed, _track, _left), _controls), 20, 16, 20, 12));

        _osdIcon = Icon("audio-volume-high", 16); _osdLabel = Text(10, weight: 600); _osdPercent = Text(10, weight: 700, figures: true); _osdPercent.MinWidth = 38; (_osdTrack, _osdFill) = Track(150);
        Add("osd", Pill(h + 8, 16, 16, new Box(false, 12, _osdIcon, _osdLabel, _osdTrack, _osdPercent)));

        _xferIcon = Icon("go-up", 16); _xferLabel = Text(10, weight: 600); _xferPercent = Text(10, weight: 700, figures: true); _xferPercent.MinWidth = 38; _xferSpeed = Text(8.5, "#8E8E93", figures: true); (var xfer, _xferFill) = Track(110);
        Add("transfer", Pill(h + 8, 16, 16, new Box(false, 10, _xferIcon, _xferLabel, xfer, _xferPercent, _xferSpeed)));

        // hover over a transfer: what, how much, how fast, how long
        _cardIcon = Icon("go-up", 20); _cardDisc = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(20), Background = Blue, VerticalAlignment = VerticalAlignment.Center, Child = _cardIcon }; _cardIcon.HorizontalAlignment = HorizontalAlignment.Center; _cardIcon.VerticalAlignment = VerticalAlignment.Center;
        _cardTitle = Text(10.5, weight: 700); _cardSize = Text(10, "#A1A1A6"); _cardPercent = Text(11.5, weight: 700); _cardSpeed = Text(8.5, "#8E8E93", figures: true); _cardLeft = Text(8.5, "#8E8E93", figures: true);
        var cardWords = new Box(true, 0, _cardTitle, _cardSize) { VerticalAlignment = VerticalAlignment.Center }; (var cardTrack, _cardFill) = Track(280);
        Add("transfercard", Pad(new Box(true, 10, new Box(false, 14, _cardDisc, cardWords, _cardPercent) { Fill = cardWords }, cardTrack, _cardUnder = new Box(false, 0, _cardSpeed, _cardLeft) { Fill = _cardSpeed }), 20, 16, 20, 14)); _views["transfercard"].Width = 320;

        _statusIcon = Icon("bluetooth-active", 16); _statusTitle = Text(10, weight: 600); _statusValue = Text(10, weight: 600); _statusValue.HorizontalAlignment = HorizontalAlignment.Right;
        Add("status", Pill(h + 8, 12, 16, new Box(false, 10, _statusIcon, _statusTitle, new Border { Width = 28 }, _statusValue) { Fill = _statusValue }));

        _chargeText = Text(10, weight: 600); _chargePercent = Text(10, "#30D158", 700);
        Add("charge", Pill(h + 8, 18, 18, new Box(false, 10, Icon("battery-full-charging", 18, Green), _chargeText, _chargePercent) { Fill = _chargeText }));

        double size = Math.Round(h * .5); _mic = Icon("audio-input-microphone", size, Orange); _cam = Icon("camera-web", size, Green); _hot = Icon("network-wireless-hotspot", size, Green); _hotCount = Text(10, "#30D158", 700);
        Add("privacy", Pill(h, 12, 12, new Box(false, 8, _mic, _cam, _hot, _hotCount)));

        // a notification
        _noteApp = Text(8.5, "#8E8E93", 600); _noteTitle = Text(10.5, weight: 700).Wrapping(); _noteBody = Text(9.5, "#C7C7CC").Wrapping(); _noteLinkText = Text(9, "#64D2FF", 600); _noteLinkText.MaxWidth = 260;
        _noteLink = Parts.Link(_noteLinkText, () => { if (_queue.Current?.Link is { } l) AppHost.Open(l); EndActivity(); }); _noteLink.HorizontalAlignment = HorizontalAlignment.Left; _noteLink.Margin = new Thickness(0, 6, 0, 0);
        _noteIcon = new Border { Width = 40, Height = 40, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        _noteClose = Parts.Close(EndActivity); _noteClose.VerticalAlignment = VerticalAlignment.Top; _noteButtons = new Grid { Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
        var note = new Box(true, 0, _noteApp, _noteTitle, _noteBody, _noteLink) { VerticalAlignment = VerticalAlignment.Center };
        var iconBox = new Border { Width = 46, Height = 46, VerticalAlignment = VerticalAlignment.Top, Child = _noteIcon };
        double gap = _s.NotificationGap; Add("notif", Pad(new Box(true, 10, new Box(false, 14, iconBox, note, _noteClose) { Fill = note }, _noteButtons), 18 + gap, 14 + gap, 18 + gap, 14 + gap));

        // something copied
        _linkIcon = Icon("web-browser", 22, Sky); _linkKind = Text(8.5, "#8E8E93", 600); _linkText = Text(10, weight: 600); _linkButtons = new Box(false, 6) { VerticalAlignment = VerticalAlignment.Center }; _linkClose = Parts.Close(EndActivity);
        var copied = new Box(true, 0, _linkKind, _linkText) { VerticalAlignment = VerticalAlignment.Center };
        Add("link", Pad(new Box(false, 12, _linkIcon, copied, _linkButtons, _linkClose) { Fill = copied }, 18, 12, 14, 12));
    }

    /// <summary>As wide as its content needs, between these limits.</summary>
    void Wide(string view, double width, double least, double most)
    {
        most = Math.Min(most, SystemParameters.PrimaryScreenWidth - 24); _views[view].Width = Math.Round(Math.Min(most, Math.Max(Math.Min(least, most), width)));
    }
    void FitPlayer()
    {
        double text = Math.Max(_player.Natural(), Math.Max(_title.Natural(), _artist.Natural())), time = _np?.Length.TotalHours >= 1 ? 60 : 44; _elapsed.Width = _left.Width = time;
        Wide("expanded", Math.Max(40 + 64 + 14 + text + 14 + _barsBig.Natural(), Math.Max(40 + 2 * time + 2 * 10 + 80, 40 + _controls.Natural())), 240, _s.ExpandedWidth);
        _track.Width = _trackW = Math.Max(80, _views["expanded"].Width - 40 - 2 * time - 2 * 10);
    }
    void FitNote()
    {
        double text = new[] { _noteApp.Natural(), _noteTitle.Natural(), _noteBody.Natural(), _noteLink.Natural() }.Max();
        Wide("notif", 2 * (18 + _s.NotificationGap) + Math.Max(_noteClose.Natural() + 46 + 2 * 14 + text, _noteButtons.Natural()), 220, _s.NotificationWidth);
    }
    void FitCopied()
    {
        double chrome = _linkIcon.Natural() + _linkButtons.Natural() + _linkClose.Natural() + 32 + 3 * 12, text = Math.Max(_linkKind.Natural(), _linkText.Natural());
        // the buttons keep their whole names, and some of what was copied stays readable
        Wide("link", chrome + text, 240, Math.Max(_s.NotificationWidth, chrome + Math.Min(text, 110)));
    }

    // ------------------------------------------------------------ what to show --
    string Wanted() => _activity == "transfer" && _expanded ? "transfercard" : _activity.Length > 0 ? _activity : _using.Mic || _using.Camera || _using.Hotspot ? "privacy" : _np != null ? _expanded ? "expanded" : "compact" : "idle";

    void Render()
    {
        var kind = Wanted(); bool hide = _full || _s.HideWhenIdle && !Replaces && kind == "idle";
        if (kind != _view) Switch(kind);
        // through the window's own layout: measuring only the view misses what changed deeper inside
        UpdateLayout(); var v = _views[kind]; v.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        // hidden: it shrinks to a dot and fades out, and springs open again from there
        var (w, h) = hide ? (2, 2) : (Math.Ceiling(v.DesiredSize.Width), Math.Min(AreaHeight - 20, Math.Ceiling(v.DesiredSize.Height)));
        if (_shown == hide)
        {
            _shown = !hide; _pill.IsHitTestVisible = !hide; if (hide) _over = false;
            _pill.BeginAnimation(OpacityProperty, Ease(hide ? 0 : 1, hide ? 360 : 120));
        }
        if (w != _toW || h != _toH)
        {
            (_toW, _toH) = (w, h);
            Morph();
        }
        LayViews(); PlaceUnder();
        bool playing = _np is { Playing: true } && _shown && kind is "compact" or "expanded";
        if (playing && !_bars.IsEnabled) { _bars.Start(); (kind == "expanded" ? _barsBig : _barsSmall).Tick(true); }
        else if (!playing && _bars.IsEnabled) { _bars.Stop(); _barsSmall.Tick(false); _barsBig.Tick(false); }
        if (kind == "expanded") Progress();
    }

    // the pill's own movement: a spring that keeps the speed it already has (see Motion)
    double _fromW, _speedW, _fromH, _speedH, _movedFor = 1; bool _bounce, _moving; TimeSpan _movedAt = TimeSpan.MinValue;
    void Morph()
    {
        var (w, h) = Moved(); (_fromW, _speedW) = w; (_fromH, _speedH) = h;
        _bounce = _toW * _toH > _fromW * _fromH; _aimW = _toW; _aimH = _toH; _movedFor = 0; _movedAt = TimeSpan.MinValue;
        if (!Animated) { Stop(); return; }
        if (!_moving) { _moving = true; CompositionTarget.Rendering += Frame; }
    }
    double _aimW = 2, _aimH = 2;
    ((double, double) W, (double, double) H) Moved() => (Motion.Spring(_fromW, _speedW, _aimW, _movedFor, _bounce), Motion.Spring(_fromH, _speedH, _aimH, _movedFor, _bounce));
    void Frame(object? _, EventArgs e)
    {
        var at = ((RenderingEventArgs)e).RenderingTime; if (at == _movedAt) return;       // WPF calls this more than once a frame
        if (_movedAt != TimeSpan.MinValue) _movedFor += (at - _movedAt).TotalMilliseconds / Math.Max(1, _s.AnimationMs);
        _movedAt = at; if (_movedFor >= 1) { Stop(); return; }
        var (w, h) = Moved(); _pill.Width = Math.Max(2, Math.Round(w.Item1)); _pill.Height = Math.Max(2, Math.Round(h.Item1));
    }
    void Stop()
    {
        _movedFor = 1; if (_moving) { _moving = false; CompositionTarget.Rendering -= Frame; }
        _pill.Width = _aimW; _pill.Height = _aimH;
    }

    static DoubleAnimation Ease(double to, int ms, IEasingFunction? f = null, int after = 0) => new(to, TimeSpan.FromMilliseconds(Animated ? ms : 0)) { EasingFunction = f ?? new QuadraticEase(), BeginTime = TimeSpan.FromMilliseconds(Animated ? after : 0) };
    static void Zoom(UIElement e, double to, int ms, IEasingFunction? f = null, int after = 0) { var t = (ScaleTransform)e.RenderTransform; t.BeginAnimation(ScaleTransform.ScaleXProperty, Ease(to, ms, f, after)); t.BeginAnimation(ScaleTransform.ScaleYProperty, Ease(to, ms, f, after)); }

    void Switch(string kind)
    {
        var old = _views.GetValueOrDefault(_view); var now = _views[kind]; _view = kind;
        foreach (var v in _views.Values.Where(v => v != old && v != now)) v.Visibility = Visibility.Collapsed;
        if (old != null)
        {
            var a = Ease(0, 140); a.Completed += (_, _) => { if (_views.GetValueOrDefault(_view) != old) old.Visibility = Visibility.Collapsed; };
            old.BeginAnimation(OpacityProperty, a); Zoom(old, .9, 140);
        }
        now.Visibility = Visibility.Visible;
        now.BeginAnimation(OpacityProperty, null); now.Opacity = 0; var z = (ScaleTransform)now.RenderTransform; z.BeginAnimation(ScaleTransform.ScaleXProperty, null); z.BeginAnimation(ScaleTransform.ScaleYProperty, null); z.ScaleX = z.ScaleY = .9;
        int after = old != null ? 110 : 0; now.BeginAnimation(OpacityProperty, Ease(1, 280, null, after)); Zoom(now, 1, 280, null, after);
    }

    /// <summary>Views keep their own size and stay centred; the pill cuts them off, so they come into view as it springs open.</summary>
    void LayViews()
    {
        foreach (var v in _views.Values)
        {
            if (v.Visibility != Visibility.Visible) continue;
            v.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(v, Math.Round((_pill.ActualWidth - v.DesiredSize.Width) / 2)); Canvas.SetTop(v, Math.Round((_pill.ActualHeight - v.DesiredSize.Height) / 2));
        }
    }

    /// <summary>A quick swell-and-settle, like the island reacting to something new.</summary>
    void Kick()
    {
        if (!Animated) return;
        var t = (ScaleTransform)_pill.RenderTransform; _pill.RenderTransformOrigin = new Point(.5, .5);
        foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty })
        {
            var a = Ease(1.045, 110); a.Completed += (_, _) => t.BeginAnimation(p, Ease(1, 460, new BackEase { Amplitude = 1.7 }));
            t.BeginAnimation(p, a);
        }
    }

    // ------------------------------------------------------------ activities --
    double Now => Environment.TickCount64;

    void ShowActivity(string kind, int ms, bool sticky = false)
    {
        if (kind != "notif" && _activity == "notif") _queue.SetAside();      // shown again afterwards
        _activity = kind; _sticky = sticky; _held = 0;
        _activityTimer.Stop(); _activityTimer.Interval = TimeSpan.FromMilliseconds(_demo ? 600_000 : ms); _activityTimer.Start();
        Render();
    }
    void Shorten(double ms) { if (_activity.Length == 0 || _demo) return; _activityTimer.Stop(); _activityTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, ms)); _activityTimer.Start(); }

    void Expire()
    {
        // reading it: it stays while the pointer is on it, up to twelve seconds more
        if (_activity == "notif" && _over && _shown && ++_held < 15) { _activityTimer.Interval = TimeSpan.FromMilliseconds(800); return; }
        EndActivity();
    }
    void EndActivity() => EndActivity(0);
    /// <param name="pause">Lets the island fold away before the next waiting notification grows out.</param>
    void EndActivity(int pause)
    {
        _activityTimer.Stop(); _nextTimer.Stop(); if (_activity == "notif") _queue.End();
        _activity = ""; _noteOpen = false; Render();
        if (pause > 0) { _nextTimer.Interval = TimeSpan.FromMilliseconds(pause); _nextTimer.Start(); } else NextNote();
    }

    // ------------------------------------------------------------ input --
    void Hover(bool on) { _over = on; _hover.Stop(); _hover.Interval = TimeSpan.FromMilliseconds(Math.Max(1, on ? _s.HoverExpandMs : _s.HoverCollapseMs)); _hover.Start(); }
    void Expand(bool on)
    {
        on = on && (_np != null || _activity == "transfer"); if (on == _expanded) return;
        _expanded = on; Render();
    }

    void Clicked(bool left)
    {
        switch (_view)
        {
            case "idle": OpenCalendar(); break;
            case "compact": if (left) Expand(true); else _media.PlayPause(); break;
            case "expanded": if (left) { if (_np != null) OpenApp(_np.AppId); Expand(false); } else _media.PlayPause(); break;
            case "link": _linkMain?.Invoke(); EndActivity(); break;
            // a click opens the whole card with its buttons; a click on the open card goes to the app
            case "notif": if (!left || !_noteOpen) OpenNote(); else GoToApp(); break;
            default: EndActivity(); break;
        }
    }

    double _lastScroll;
    void Scrolled(bool up)
    {
        if (_activity == "notif" && _queue.Waiting > 0) { if (Now - _lastScroll > 400) { _lastScroll = Now; EndActivity(); } return; }
        if (_np == null || _activity.Length > 0) return;
        if (up) _media.Previous(); else _media.Next();
    }

    void Clock()
    {
        var now = DateTime.Now; var c = CultureInfo.CurrentCulture;
        var idle = $"{now.ToString("MMM d", c)}  {now.ToString("t", c)}"; var small = now.ToString(c.DateTimeFormat.ShortTimePattern.Contains('H') ? "H:mm" : "h:mm", c);
        if (idle == _idleClock.Text && small == _compactClock.Text) return;
        _idleClock.Text = idle; _compactClock.Text = small;
        if (_view is "idle" or "compact") Render();
    }

    // ------------------------------------------------------------ showing things --
    void ShowOsd(string icon, string? label, double? level)
    {
        _osdIcon.Kind = icon; _osdTrack.Visibility = _osdPercent.Visibility = level != null ? Visibility.Visible : Visibility.Collapsed;
        _osdLabel.Visibility = level == null && label != null ? Visibility.Visible : Visibility.Collapsed; _osdLabel.Text = label ?? "";
        if (level is { } l) { _osdPercent.Text = $"{Math.Round(l * 100)}%"; Slide(_osdFill, 150 * Math.Clamp(l, 0, 1), _view == "osd" ? 120 : 0); }
        ShowActivity("osd", _s.VolumeMs);
    }
    static void Slide(Border fill, double w, int ms) { if (ms == 0) { fill.BeginAnimation(WidthProperty, null); fill.Width = Math.Round(w); } else fill.BeginAnimation(WidthProperty, Ease(Math.Round(w), ms)); }

    /// <summary>icon · name ············ value</summary>
    void ShowStatus(string icon, Brush colour, string title, string value, Brush? valueColour = null, int ms = 2600)
    {
        _statusIcon.Kind = icon; _statusIcon.Foreground = colour; _statusTitle.Text = title; _statusValue.Text = value; _statusValue.Foreground = valueColour ?? colour;
        if (_activity == "notif") return;       // a notification on screen keeps its turn
        ShowActivity("status", ms);
    }

    void ShowCharge(int percent, bool full) { _chargeText.Text = full ? "Fully charged" : "Charging"; _chargePercent.Text = $"{percent}%"; ShowActivity("charge", _s.ChargingMs); }

    void FillPrivacy()
    {
        static Visibility V(bool b) => b ? Visibility.Visible : Visibility.Collapsed;
        _mic.Visibility = V(_using.Mic); _cam.Visibility = V(_using.Camera); _hot.Visibility = V(_using.Hotspot); _hotCount.Visibility = V(_using.Hotspot && _using.HotspotDevices > 0); _hotCount.Text = _using.HotspotDevices.ToString();
    }

    void ShowTransfer(bool sending, bool finished, bool failed, double done, double total, string peer, int count, string speed)
    {
        double part = total > 0 ? Math.Clamp(done / total, 0, 1) : 0;
        var files = count > 1 ? $" · {count} files" : "";
        _xferIcon.Kind = finished ? failed ? "dialog-error" : "object-select" : sending ? "go-up" : "go-down";
        _xferLabel.Text = finished ? $"{(failed ? "Not " : "")}{(sending ? "Sent" : "Received")}{files}" : $"{(sending ? "To" : "From")} {(peer.Length > 0 ? peer : "phone")}{files}";
        _xferPercent.Text = $"{Math.Round(part * 100)}%"; _xferSpeed.Text = finished ? "" : speed; _xferSpeed.Visibility = _xferSpeed.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _xferFill.Background = failed ? Red : finished ? Green : Brushes.White;
        Slide(_xferFill, 110 * (finished && !failed ? 1 : part), _view == "transfer" ? 400 : 0);

        var batch = $"{sending} {peer} {count} {total}"; if (batch != _batch || done < _batchDone) (_batch, _batchAt, _batchDone) = (batch, Now, done);
        double secs = (Now - _batchAt) / 1000, moved = done - _batchDone;
        _cardIcon.Kind = _xferIcon.Kind; _cardDisc.Background = failed ? Red : finished ? Hex("#248A3D") : Blue; _cardPercent.Text = _xferPercent.Text;
        _cardTitle.Text = finished ? $"{(failed ? "Not " : "")}{(sending ? "Sent to" : "Received from")} {(peer.Length > 0 ? peer : "phone")}" : $"{(sending ? "Sending to" : "Receiving from")} {(peer.Length > 0 ? peer : "phone")}";
        _cardSize.Text = $"{(count > 1 ? $"{count} files" : "1 file")} · {(finished && !failed ? Say.Size(total) : $"{Say.Size(done)} of {Say.Size(total)}")}";
        _cardUnder.Visibility = finished ? Visibility.Collapsed : Visibility.Visible; _cardSpeed.Text = _xferSpeed.Text; _cardLeft.Text = !finished && secs > .8 && moved > 0 ? Say.Left((total - done) * secs / moved) : "";
        _cardFill.Background = _xferFill.Background; Slide(_cardFill, 280 * (finished && !failed ? 1 : part), _view == "transfercard" ? 400 : 0);

        _stalled.Stop(); _underway = finished ? null : part; if (!finished && !_demo) _stalled.Start();
        PlaceUnder();
        if (_activity is not ("" or "transfer") && !finished) return;       // it comes back after what's on screen
        ShowActivity("transfer", finished ? 2600 : 5000);
    }

    string _batch = ""; double _batchAt, _batchDone;
    double? _underway;
    readonly DispatcherTimer _stalled = new() { Interval = TimeSpan.FromSeconds(5) };      // no news: it stopped
    /// <summary>A thin line along the bottom while files move and something else is showing.</summary>
    void PlaceUnder()
    {
        bool on = _underway != null && _shown && !_view.StartsWith("transfer"); _under.Visibility = on ? Visibility.Visible : Visibility.Collapsed; if (!on) return;
        double w = _pill.ActualWidth, round = Math.Min(_pill.ActualHeight / 2, _s.MaxRadius); _under.Margin = new Thickness(Math.Round(round), 0, 0, 1); _under.Width = Math.Max(2, Math.Round(Math.Max(0, w - 2 * round) * _underway!.Value));
    }

    // ------------------------------------------------------------ notifications --
    /// <summary>False when it won't be shown.</summary>
    bool OnNote(Note n)
    {
        if (!_s.Notifications || _s.RespectDnd && _dnd == true || _s.RespectAppSettings && SystemState.BannersOff(n.AppId)) return false;
        if (_full) { _queue.Hold(n); return true; }
        // the island may be showing something else at the moment: that one gives way
        switch (_queue.Arrive(n, Now))
        {
            case Arrival.Waits: _noteApp.Text = _queue.Heading(); FitNote(); Render(); Shorten(_queue.ShownAt + NoteQueue.MinRead - Now); break;
            case Arrival.Replaces: Present(true); break;
            default: Present(false); break;
        }
        return true;
    }
    void NextNote() { if (_activity.Length == 0 && !_full && _queue.Next(Now) != null) Present(false); }

    void Present(bool replacing)
    {
        _noteOpen = false; var n = _queue.Current!; var v = _views["notif"];
        if (replacing && _view == "notif")
        {
            // old text fades out, new text fades in, and the island gives a little bounce
            var a = Ease(0, 90, new QuadraticEase { EasingMode = EasingMode.EaseIn });
            a.Completed += (_, _) => { if (_queue.Current != n) return; FillNote(); Render(); v.BeginAnimation(OpacityProperty, Ease(1, 240)); Zoom(v, 1, 240); };
            v.BeginAnimation(OpacityProperty, a); Zoom(v, .96, 90); Kick();
        }
        else FillNote();
        ShowActivity("notif", _queue.ShowFor(_s.NotificationMs), n.Live != null);
    }

    void FillNote()
    {
        if (_queue.Current is not { } n) return;
        var pic = Picture(n.Icon as byte[], 80);
        _noteIcon.Background = pic == null ? null : new ImageBrush(pic) { Stretch = Stretch.Uniform }; _noteIcon.Child = pic == null ? Icon("preferences-system-notifications", 40) : null;
        _noteApp.Text = _queue.Heading(); _noteTitle.Text = n.Title; _noteTitle.Visibility = n.Title.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _noteBody.Text = CopyAndGo.Cut(n.Body, 1500); _noteBody.Visibility = n.Body.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _noteLink.Visibility = n.Link == null ? Visibility.Collapsed : Visibility.Visible; _noteLinkText.Text = n.Link == null ? "" : CopyAndGo.PrettyLink(n.Link);
        _noteButtons.Children.Clear(); _noteButtons.ColumnDefinitions.Clear(); _noteButtons.Visibility = _noteOpen ? Visibility.Visible : Visibility.Collapsed;
        if (_noteOpen)
        {
            void Button(string label, bool primary, Action run) { var b = Answer(label, primary, run); int at = _noteButtons.Children.Count; if (at > 0) b.Margin = new Thickness(8, 0, 0, 0); _noteButtons.ColumnDefinitions.Add(new()); Grid.SetColumn(b, at); _noteButtons.Children.Add(b); }
            if (_phoneNotes.TryGetValue(n.Id, out var phone))
            {
                Button(phone.Dismiss ? "Dismiss" : "Clear", false, () => { if (phone.Dismiss) phone.Tell("dismiss"); EndActivity(); });
                if (phone.Reply) Button("Reply", !phone.Open, () => { phone.Tell("reply"); EndActivity(); });
                if (phone.Open) Button("Open on phone", true, GoToApp);
            }
            else { Button("Clear", false, () => { if (n.Live == null) _notes.Dismiss(n.Id); EndActivity(); }); Button("Open", true, GoToApp); }
        }
        FitNote();
        // read out by a screen reader
        System.Windows.Automation.AutomationProperties.SetName(this, string.Join(", ", new[] { n.App, n.Title, n.Body }.Where(x => x.Length > 0)));
        System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(this)?.RaiseNotificationEvent(System.Windows.Automation.AutomationNotificationKind.ItemAdded, System.Windows.Automation.AutomationNotificationProcessing.ImportantMostRecent, System.Windows.Automation.AutomationProperties.GetName(this), "island");
    }
    void OpenNote() { if (_queue.Current == null) return; _noteOpen = true; FillNote(); Kick(); Render(); Shorten(9000); }
    void GoToApp()
    {
        if (_queue.Current is { } p && p.Id >= 0x8000_0000) { if (_phoneNotes.TryGetValue(p.Id, out var phone) && phone.Open) phone.Tell("open"); }
        else if (_queue.Current is { } n) { if (n.AppId is { Length: > 0 } id) OpenApp(id); if (n.Live == null) _notes.Dismiss(n.Id); }
        EndActivity(650);
    }

    // ------------------------------------------------------------ copy & go --
    void ShowCopied(string text)
    {
        var t = text.Trim();
        if (t == _lastCopy && Now - _lastCopyAt < 1000) return;
        (_lastCopy, _lastCopyAt) = (t, Now);
        if (CopyAndGo.Look(t) is not { } c) return;
        _linkIcon.Kind = c.Kind switch { CopyKind.Link => "web-browser", CopyKind.Email => "mail-unread", CopyKind.Phone => "call-start", CopyKind.Secret => "dialog-password", _ => "edit-copy" };
        _linkKind.Text = t == _fromPhone ? "FROM PHONE" : c.Heading; _linkText.Text = c.Shown;
        _linkButtons.Children.Clear(); _linkButtons.Visibility = c.Actions.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var a in c.Actions) _linkButtons.Children.Add(Suggestion(a.Label, a.Primary, () => { AppHost.Open(a.Uri); EndActivity(); }));
        _linkMain = c.Actions.Count > 0 ? () => AppHost.Open(c.Actions[0].Uri) : null;
        FitCopied(); ShowActivity("link", _s.CopyMs);
    }

    // ------------------------------------------------------------ music --
    void OnMedia(NowPlaying? np, byte[]? art, bool newArt)
    {
        bool looks = np == null != (_np == null) || np != null && _np != null && (np.Playing, np.Title, np.Artist, np.AppId, np.CanPrev, np.CanNext) != (_np.Playing, _np.Title, _np.Artist, _np.AppId, _np.CanPrev, _np.CanNext);
        _np = np; if (newArt) _art = art; if (np == null) _expanded = false;
        if (looks || newArt) { FillPlayer(newArt); Render(); }
    }
    byte[]? _art;

    void FillPlayer(bool cover)
    {
        if (_np is not { } n) return;
        _player.Text = AppName(n.AppId).ToUpperInvariant(); _title.Text = n.Title; _artist.Text = n.Artist; _artist.Visibility = n.Artist.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ((Icon)_play.Content).Kind = n.Playing ? "media-playback-pause" : "media-playback-start"; _prev.IsEnabled = n.CanPrev; _next.IsEnabled = n.CanNext;
        FitPlayer(); if (!cover) return;
        var pic = Picture(_art, 192); Brush bars = Brushes.White;
        foreach (var b in new[] { _artSmall, _artBig }) { b.Background = pic == null ? Dark : new ImageBrush(pic) { Stretch = Stretch.UniformToFill }; b.Child.Visibility = pic == null ? Visibility.Visible : Visibility.Hidden; }
        if (pic != null)
        {
            var small = new FormatConvertedBitmap(new TransformedBitmap(pic, new ScaleTransform(16.0 / pic.PixelWidth, 16.0 / pic.PixelHeight)), PixelFormats.Bgra32, null, 0);
            var px = new byte[small.PixelWidth * small.PixelHeight * 4]; small.CopyPixels(px, small.PixelWidth * 4, 0);
            var (r, g, b) = Accent.From(px); bars = new SolidColorBrush(Color.FromRgb(r, g, b));
        }
        _barsSmall.Colour = _barsBig.Colour = _fill.Background = bars;
    }

    static string AppName(string id)
    {
        var app = id.Split('!', '\\')[^1]; if (app.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) app = app[..^4];
        return app.Split('.')[^1];
    }
    void Progress()
    {
        if (_np is not { } n) return;
        var at = n.PositionNow; if (at < TimeSpan.Zero) at = TimeSpan.Zero; if (n.Length > TimeSpan.Zero && at > n.Length) at = n.Length;
        _elapsed.Text = Say.Time(at); _left.Text = n.Length > TimeSpan.Zero ? "-" + Say.Time(n.Length - at) : "";
        Slide(_fill, n.Length > TimeSpan.Zero ? _trackW * (at / n.Length) : 0, 250);
    }

    /// <summary>After the views were built anew: puts back what they showed.</summary>
    void Refill()
    {
        FillPlayer(true); FillPrivacy(); if (_activity == "notif") FillNote(); else if (_activity.Length > 0) { _activityTimer.Stop(); _activity = ""; }
    }

    static BitmapSource? Picture(byte[]? bytes, int size)
    {
        if (bytes == null) return null;
        try { var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelHeight = size; b.StreamSource = new MemoryStream(bytes); b.EndInit(); b.Freeze(); return b; }
        catch (Exception e) when (e is NotSupportedException or IOException or ArgumentException or InvalidOperationException or COMException) { return null; }
    }

    [DllImport("user32", EntryPoint = "GetWindowLongPtrW")] static extern nint GetWindowLongPtr(nint h, int i);
    [DllImport("user32", EntryPoint = "SetWindowLongPtrW")] static extern nint SetWindowLongPtr(nint h, int i, nint v);
    [DllImport("user32")] static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int hgt, uint flags);
    [DllImport("user32")] static extern bool AddClipboardFormatListener(nint h);
    [DllImport("user32")] static extern uint GetDpiForWindow(nint h);
}
