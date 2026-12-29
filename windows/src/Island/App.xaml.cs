using System.Windows;
using WinCommon;

namespace IslandApp;

public partial class App : Application
{
    Tray? _tray;
    SettingsWindow? _window;
    IslandWindow? _island;
    Settings _settings = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // A tiny window costs less drawn by the processor than by waking the graphics card.
        System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        if (!AppHost.Start("Island", OpenSettings)) { Shutdown(); return; }
        string? Arg(string name) => e.Args.SkipWhile(a => a != name).Skip(1).FirstOrDefault();
        Adw.Look.Install(Arg("--look") is { } look ? look == "dark" : null);
        Adw.Icon.Add(typeof(App).Assembly.GetManifestResourceStream("icons.txt")!);
        _settings = Settings.Load();
        if (Arg("--position") is { } at) _settings.Position = at;
        _island = new IslandWindow(_settings);
        if (e.Args.Contains("--demo")) _island.Demo(Arg("--demo") ?? "", e.Args.Contains("--still"));      // for taking pictures of every view with sample content: see windows/README.md
        _island.Show();
        _tray = AppHost.AddTray("Island", OpenSettings, ("Settings", OpenSettings), ("-", () => { }), ("Quit", Quit));
        if (Arg("--settings") is { } page) ShowSettings(page);
        else if (!e.Args.Contains("--tray") && !e.Args.Contains("--demo")) OpenSettings();
    }

    void OpenSettings()
    {
        if (_window == null) Open(0);
        if (_window!.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }
    void Open(int page)
    {
        var old = _window;
        var w = _window = new SettingsWindow(_settings, () => _island!.Apply(), Open);
        if (old != null) { w.WindowStartupLocation = WindowStartupLocation.Manual; (w.Left, w.Top, w.Width, w.Height) = (old.Left, old.Top, old.Width, old.Height); }
        w.Closed += (_, _) => { if (_window == w) _window = null; };
        w.Visible = page; w.Show(); old?.Close();
    }
    /// <summary>--settings 0, 1 or 2 (the page), 0:900 (scrolled down), search:text</summary>
    void ShowSettings(string what)
    {
        var (first, rest) = what.Split(':', 2) is [var f, var r] ? (f, r) : (what, "");
        Open(int.TryParse(first, out int page) ? page : 0);
        if (first == "search") _window!.Search(rest);
        else if (double.TryParse(rest, out var y)) _window!.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => _window.ScrollTo(y));
    }

    void Quit() { _tray?.Dispose(); Shutdown(); }
}
