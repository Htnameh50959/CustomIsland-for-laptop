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
        _settings = Settings.Load();
        _island = new IslandWindow(_settings);
        _island.OpenSettings += OpenSettings;
        _island.Show();
        _tray = AppHost.AddTray("Island", OpenSettings, ("Settings", OpenSettings), ("-", () => { }), ("Quit", Quit));
        if (e.Args.Contains("--demo")) _island.Demo(e.Args.SkipWhile(a => a != "--demo").Skip(1).FirstOrDefault() ?? "");
        else if (!e.Args.Contains("--tray")) OpenSettings();
    }

    void OpenSettings()
    {
        if (_window == null) { _window = new SettingsWindow(_settings, () => _island!.Apply()); _window.Closed += (_, _) => _window = null; _window.Show(); }
        _window.Activate();
    }

    void Quit() { _tray?.Dispose(); Shutdown(); }
}
