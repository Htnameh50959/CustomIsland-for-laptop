using System.Reflection;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Adw;
using WinCommon;

namespace IslandApp;

/// <summary>prefs.js for Windows: the same pages, groups and rows. What Windows can't do is left out (see windows/README.md).</summary>
public sealed class SettingsWindow : PreferencesWindow
{
    const string Url = "https://github.com/Htnameh50959/CustomIsland-for-laptop";
    /// <param name="reopen">After "Reset all settings": shows a new window, on the page it's given.</param>
    public SettingsWindow(Settings s, Action apply, Action<int> reopen) : base("Custom Island", Pages(s, apply, out var ask))
    {
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/app.ico"));
        ask.Now = () => Ask("Reset all settings?", "Every Custom Island option goes back to its default.", "Cancel", "Reset", true, () => { s.Reset(); s.Save(); apply(); reopen(Visible); });
        Closed += (_, _) => ask.Done?.Invoke();
    }
    sealed class Later { public Action? Now, Done; }

    static List<Page> Pages(Settings s, Action apply, out Later later)
    {
        var ask = later = new Later();
        // a change is saved and shown once the clicking pauses
        var soon = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        void Now() { soon.Stop(); s.Save(); apply(); }
        soon.Tick += (_, _) => Now(); ask.Done = () => { if (soon.IsEnabled) Now(); };
        void Changed() { soon.Stop(); soon.Start(); }

        SwitchRow Toggle(string title, string subtitle, bool on, Action<bool> set) => new(title, subtitle, on, v => { set(v); Changed(); });
        SpinRow Pixels(string title, string subtitle, int value, int min, int max, int step, Action<int> set) => new(title, subtitle, value, min, max, step, 0, v => { set((int)v); Changed(); });
        SpinRow Seconds(string title, string subtitle, int ms, double min, double max, Action<int> set, double step = .1, int digits = 1) => new(title, subtitle, ms / 1000.0, min, max, step, digits, v => { set((int)Math.Round(v * 1000)); Changed(); });
        ActionRow Link(string title, string subtitle, string target) => new(title, subtitle, "adw-external-link", () => AppHost.Open(target)) { ToolTip = target };

        // ------------------------------------------------------ page: Look --
        var gap = Pixels("Space from the date and time", "Pixels", s.BesideGap, 0, 40, 1, v => s.BesideGap = v);
        var hide = Toggle("Hide when there’s nothing to show", "The island disappears until music, a notification or volume needs it", s.HideWhenIdle, v => s.HideWhenIdle = v);
        var height = Pixels("Island height", "Starts at 0. How tall the island is, in pixels", s.PillHeight, 0, 56, 2, v => s.PillHeight = v);
        var idle = Pixels("Idle width", "Starts at 0 (a round dot). Drag up to grow the idle island", s.IdleWidth, 0, 320, 4, v => s.IdleWidth = v);
        string[] places = [Settings.Below, Settings.Beside, Settings.Replace];
        void Fit() { hide.IsEnabled = idle.IsEnabled = s.Position != Settings.Replace; height.IsEnabled = s.Position == Settings.Below; gap.IsEnabled = s.Position == Settings.Beside; }
        Fit();
        var look = new Page("Look", "preferences-desktop-appearance",
            new Group("Position", "",
                new ComboRow("Where the island sits", "", ["Float at the top of the screen", "Next to the date and time", "In place of the date and time"], Array.IndexOf(places, s.Position), i => { s.Position = places[i]; Fit(); Changed(); }),
                gap, hide,
                Pixels("Gap above", "Pixels", s.TopGap, 0, 40, 1, v => s.TopGap = v)),
            new Group("Edit island size", "The island sizes itself to each event. These widths are upper limits for longer content.",
                height, idle,
                Pixels("Media player maximum width", "When hovering over music", s.ExpandedWidth, 300, 640, 10, v => s.ExpandedWidth = v),
                Pixels("Event maximum width", "Notifications and Copy & Go", s.NotificationWidth, 260, 640, 10, v => s.NotificationWidth = v),
                Pixels("Notification gap", "Extra padding inside notifications", s.NotificationGap, 0, 60, 1, v => s.NotificationGap = v),
                Pixels("Corner roundness", "0 is square, 30 is fully round", s.MaxRadius, 0, 40, 1, v => s.MaxRadius = v)),
            new Group("Music", "",
                Toggle("Sound only, no video", "Hide YouTube and other browser videos, video player apps and video files", s.HideVideos, v => s.HideVideos = v),
                new EntryRow("Only these apps (optional)", s.OnlyPlayers, v => { s.OnlyPlayers = v; Changed(); })),
            new Group("Motion", "",
                Seconds("Animation length", "Seconds — lower is snappier", s.AnimationMs, .15, 1.5, v => s.AnimationMs = v, .05, 2),
                Seconds("Open player after hovering for", "Seconds", s.HoverExpandMs, 0, 2, v => s.HoverExpandMs = v, .05, 2),
                Seconds("Close player after leaving for", "Seconds", s.HoverCollapseMs, 0, 3, v => s.HoverCollapseMs = v, .05, 2)));

        // --------------------------------------------- page: Notifications --
        var notifications = new Page("Notifications", "preferences-system-notifications",
            new Group("Where they appear", "",
                Toggle("Show notifications in the Island", "They stay in the notification list under the clock", s.Notifications, v => s.Notifications = v),
                Link("Stop Windows banners", "Windows doesn’t let Island hide them. To see notifications only here, turn off “Show notification banners” for each app", "ms-settings:notifications"),
                Link("Notification access", NotificationWatcher.Status, "ms-settings:privacy-notifications")),
            new Group("Which ones", "Live activities (calls, navigation, timers) stay until they finish. Phone notifications from PhoneLink count as normal notifications",
                Toggle("Respect Do Not Disturb", "Off: show everything even in Do Not Disturb", s.RespectDnd, v => s.RespectDnd = v),
                Toggle("Respect per-app settings", "Skip apps whose pop-ups are off in Settings → Notifications", s.RespectAppSettings, v => s.RespectAppSettings = v)),
            new Group("Timing", "",
                Seconds("Show each one for", "Seconds. Stays while the pointer is on it. A newer one takes over at once", s.NotificationMs, 1, 30, v => s.NotificationMs = v, .5)));

        // --------------------------------------------- page: Volume & more --
        var chargeFor = Seconds("Show for", "Seconds", s.ChargingMs, .5, 15, v => s.ChargingMs = v); chargeFor.IsEnabled = s.Charging;
        var copyFor = Seconds("Show for", "Seconds", s.CopyMs, 1, 15, v => s.CopyMs = v, .5); copyFor.IsEnabled = s.CopyAndGo;
        var version = Assembly.GetExecutingAssembly().GetName().Version!.ToString(3);
        var more = new Page("Volume & more", "audio-volume-high",
            new Group("Volume and brightness", "",
                Toggle("Show in the island", "Windows’ own volume/brightness pop-up still appears too", s.Volume, v => s.Volume = v),
                Seconds("Show for", "Seconds", s.VolumeMs, .5, 10, v => s.VolumeMs = v)),
            new Group("Charging", "", Toggle("Show when the charger is plugged in", "", s.Charging, v => { s.Charging = v; chargeFor.IsEnabled = v; }), chargeFor),
            new Group("Privacy & hotspot", "",
                Toggle("Mic & camera in use", "Orange mic / green camera pill while an app is using them", s.Privacy, v => s.Privacy = v),
                Toggle("Hotspot devices", "Show Wi-Fi hotspot on and how many devices are connected", s.Hotspot, v => s.Hotspot = v)),
            new Group("Copy & Go", "Links inside notifications always get an Open button",
                Toggle("Copy & Go smart suggestions", "Recognise copied links, emails and phone numbers and offer Open, Call, Message, New contact, Search or Translate", s.CopyAndGo, v => { s.CopyAndGo = v; copyFor.IsEnabled = v; }), copyFor),
            new Group("Windows", "", new SwitchRow("Start with Windows", "Island is there as soon as you sign in", AppHost.StartsWithWindows, v => AppHost.Try("start with Windows", () => AppHost.StartsWithWindows = v))),
            new Group("About", $"Custom Island {version}",
                Link("Project page", "Source code, updates and how to install", Url),
                Link("Report a problem", "Open an issue on GitHub", Url + "/issues"),
                Link("Log folder", "What to send along with a problem", AppHost.DataDir)),
            new Group("", "", new PillButton("Reset all settings", "destructive", () => ask.Now?.Invoke()) { Margin = new System.Windows.Thickness(0, 12, 0, 0) }));
        return [look, notifications, more];
    }
}
