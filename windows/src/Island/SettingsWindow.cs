using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using WinCommon;

namespace IslandApp;

public sealed class SettingsWindow : Window
{
    readonly StackPanel _p = new() { Margin = new Thickness(24, 16, 24, 24) };
    readonly Action _apply;
    readonly Settings _s;

    public SettingsWindow(Settings s, Action apply)
    {
        _s = s; _apply = apply;
        Title = "Island"; Width = 500; Height = 720; WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/app.ico"));
        Content = new ScrollViewer { Content = _p, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        _p.Children.Add(new TextBlock { Text = "Island sits at the top of your main screen. Point at it to open the player; scroll on it to change track; right-click to dismiss.", TextWrapping = TextWrapping.Wrap, Opacity = .7 });
        Head("General");
        Check("Start with Windows", AppHost.StartsWithWindows, v => AppHost.Try("start with Windows", () => AppHost.StartsWithWindows = v));
        Check("Hide the island when there's nothing to show", s.HideWhenIdle, v => s.HideWhenIdle = v);
        Slide("Distance from the top", s.TopGap, 0, 60, " px", v => s.TopGap = v);
        Slide("Height", s.PillHeight, 26, 48, " px", v => s.PillHeight = v);
        Slide("Animation", s.AnimationMs, 200, 1200, " ms", v => s.AnimationMs = v);
        Head("Music");
        Check("Show what's playing", s.Media, v => s.Media = v);
        Check("Leave out browsers and video players", s.HideVideos, v => s.HideVideos = v);
        _p.Children.Add(new TextBlock { Text = "Only these apps (names separated by commas, empty for all)", Margin = new Thickness(0, 8, 0, 4) });
        var only = new TextBox { Text = s.OnlyPlayers };
        only.LostFocus += (_, _) => { s.OnlyPlayers = only.Text; Changed(); };
        _p.Children.Add(only);
        Head("Notifications");
        Check("Show notifications on the island", s.Notifications, v => s.Notifications = v);
        Slide("Stay for", s.NotificationMs, 2000, 12000, " ms", v => s.NotificationMs = v);
        Check("Stay quiet while Do not disturb is on", s.RespectDnd, v => s.RespectDnd = v);
        var access = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = .7, Margin = new Thickness(0, 6, 0, 6), Text = NotificationWatcher.Status };
        _p.Children.Add(access);
        NotificationWatcher.StatusChanged += () => Dispatcher.BeginInvoke(() => access.Text = NotificationWatcher.Status);
        Link("Open Windows notification access", "ms-settings:privacy-notifications");
        _p.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = .7, Margin = new Thickness(0, 6, 0, 0), Text = "Windows still shows its own banners as well. To see them only here, switch off \"Show notification banners\" for each app in Windows Settings." });
        Link("Open notification settings", "ms-settings:notifications");
        Head("Also show");
        Check("Volume and brightness changes", s.Volume, v => s.Volume = v);
        Check("Charging", s.Charging, v => s.Charging = v);
        Check("Bluetooth devices and Do not disturb", s.Devices, v => s.Devices = v);
        Check("Microphone, camera and mobile hotspot in use", s.Privacy, v => s.Privacy = v);
        Check("Copy & Go: suggestions for what you copy", s.CopyAndGo, v => s.CopyAndGo = v);
        Head("Help");
        Link("Open log folder", AppHost.DataDir);
    }

    void Changed() { _s.Save(); _apply(); }
    void Head(string t) => _p.Children.Add(new TextBlock { Text = t, FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 22, 0, 8) });
    void Check(string t, bool on, Action<bool> set)
    {
        var c = new CheckBox { Content = t, IsChecked = on, Margin = new Thickness(0, 2, 0, 2) };
        c.Click += (_, _) => { set(c.IsChecked == true); Changed(); };
        _p.Children.Add(c);
    }
    void Slide(string t, int value, int min, int max, string unit, Action<int> set)
    {
        var text = new TextBlock { Text = $"{t}: {value}{unit}", Margin = new Thickness(0, 8, 0, 0) };
        var sl = new Slider { Minimum = min, Maximum = max, Value = value, IsMoveToPointEnabled = true };
        sl.ValueChanged += (_, e) => { int v = (int)Math.Round(e.NewValue); text.Text = $"{t}: {v}{unit}"; set(v); Changed(); };
        _p.Children.Add(text); _p.Children.Add(sl);
    }
    void Link(string t, string target)
    {
        var b = new Button { Content = t, Margin = new Thickness(0, 4, 0, 0) };
        b.Click += (_, _) => AppHost.Open(target);
        _p.Children.Add(b);
    }
}
