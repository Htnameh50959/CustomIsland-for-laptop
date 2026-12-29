using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;

namespace IslandApp;

/// <summary>Where the taskbar, the icons by the clock and the clock are, in screen pixels. Null: no taskbar along the top or bottom, or it's hiding.</summary>
sealed record Taskbar(Rect Bar, double IconsLeft, Rect Clock)
{
    /// <summary>Slow (it asks the taskbar), so not on the window's own thread.</summary>
    public static Taskbar? Find()
    {
        var bar = FindWindow("Shell_TrayWnd", null); if (bar == 0 || !IsWindowVisible(bar) || !GetWindowRect(bar, out var b)) return null;
        var screen = new Rect(0, 0, GetSystemMetrics(0), GetSystemMetrics(1)); var all = b.ToRect(); var seen = Rect.Intersect(all, screen);
        if (all.Width < all.Height || seen.IsEmpty || seen.Height < 24) return null;
        var tray = FindWindowEx(bar, 0, "TrayNotifyWnd", null); double left = tray != 0 && GetWindowRect(tray, out var t) && t.R > t.L ? t.L : seen.Right - 260;
        // Windows 10 has a window for the clock; in Windows 11 it's one of the taskbar's drawn buttons
        var old = tray == 0 ? 0 : FindWindowEx(tray, 0, "TrayClockWClass", null);
        Rect clock = old != 0 && IsWindowVisible(old) && GetWindowRect(old, out var c) && c.R - c.L > 20 ? c.ToRect() : Drawn(bar) ?? new Rect(Math.Max(left, seen.Right - 100), seen.Top, Math.Min(100, seen.Right - left), seen.Height);
        return new Taskbar(seen, Math.Min(left, clock.Left), clock);
    }
    static Rect? Drawn(nint bar)
    {
        try
        {
            var buttons = AutomationElement.FromHandle(bar).FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ClassNameProperty, "SystemTray.OmniButton"));
            return buttons.Cast<AutomationElement>().Select(x => x.Current.BoundingRectangle).Where(r => !r.IsEmpty && r.Width > 20).OrderByDescending(r => r.Right).Select(r => (Rect?)r).FirstOrDefault();
        }
        catch (Exception e) when (e is ElementNotAvailableException or COMException or InvalidOperationException or ArgumentException) { return null; }
    }

    [StructLayout(LayoutKind.Sequential)] struct Edges { public int L, T, R, B; public readonly Rect ToRect() => new(L, T, Math.Max(0, R - L), Math.Max(0, B - T)); }
    [DllImport("user32", CharSet = CharSet.Unicode, EntryPoint = "FindWindowW")] static extern nint FindWindow(string cls, string? title);
    [DllImport("user32", CharSet = CharSet.Unicode, EntryPoint = "FindWindowExW")] static extern nint FindWindowEx(nint parent, nint after, string cls, string? title);
    [DllImport("user32")] static extern bool GetWindowRect(nint h, out Edges r);
    [DllImport("user32")] static extern bool IsWindowVisible(nint h);
    [DllImport("user32")] static extern int GetSystemMetrics(int i);
}
