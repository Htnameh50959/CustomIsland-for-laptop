using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Island.Core;
using Microsoft.Win32;
using WinCommon;
using static IslandApp.Parts;

namespace IslandApp;

/// <summary>What the island listens to: players, notifications, volume, charger, devices, the clipboard and PhoneLink.</summary>
public sealed partial class IslandWindow
{
    readonly MediaWatcher _media;
    readonly NotificationWatcher _notes = new();
    readonly NoteQueue _queue = new();
    readonly BluetoothWatcher _bt = new();
    readonly BrightnessWatcher _bright = new();
    readonly DispatcherTimer _second = new() { Interval = TimeSpan.FromSeconds(1) };
    SpeakerVolume? _volume;
    float _level = -1; bool _muted;
    NowPlaying? _np;
    Using _using = new(false, false, false, 0);
    int _micFor, _camFor, _tick;
    bool? _dnd, _plugged;
    bool _wasFull;
    string? _lastCopy, _fromPhone, _btName; double _lastCopyAt, _btAt;
    readonly Dictionary<string, double> _btSeen = [];

    async Task StartWatching()
    {
        _media.Changed += (np, art, isNew) => Dispatcher.BeginInvoke(() => OnMedia(np, art, isNew));
        _notes.Added += n => Dispatcher.BeginInvoke(() => OnNote(n));
        _notes.Removed += id => Dispatcher.BeginInvoke(() => { if (_queue.Remove(id) && _activity == "notif") EndActivity(); });
        _bt.Changed += (d, on) => Dispatcher.BeginInvoke(() => OnBluetooth(d, on));
        _bt.Battery += (name, level) => Dispatcher.BeginInvoke(() =>
        {
            // only fills in the pill that's still up
            if (name != _btName || Now - _btAt > 8000 || _view != "status" || _statusTitle.Text != name) return;
            _statusValue.Text = $"{level}%"; _statusValue.Foreground = level <= 20 ? Red : Green; Render();
        });
        _bright.Changed += v => Dispatcher.BeginInvoke(() => { if (_s.Volume && !_full) ShowOsd("display-brightness", null, v / 100.0); });
        _bt.Start(); _bright.Start(); WatchVolume(); ListenForPhone(); ListenForNotes();
        SystemEvents.PowerModeChanged += (_, _) => Dispatcher.BeginInvoke(CheckPower);
        SystemEvents.SessionSwitch += (_, e) => { if (e.Reason == SessionSwitchReason.SessionUnlock) Dispatcher.BeginInvoke(ShowUnlocked); };
        CheckPower();
        _second.Tick += (_, _) => EverySecond(); _second.Start();
        await _media.StartAsync();
        await _notes.StartAsync();
    }

    async void EverySecond()
    {
        _tick++;
        _full = SystemState.FullScreen();
        if (_full != _wasFull) { _wasFull = _full; Render(); if (!_full) NextNote(); }
        if (!_full && (InBar || _tick % 5 == 0)) SetWindowPos(_hwnd, -1, 0, 0, 0, 0, 0x13);        // stay above windows that also ask to be on top
        if (_tick % 3 == 0) { LookForTaskbar(); if (SpeakerVolume.DefaultId() is { } id && id != _volume?.Id) WatchVolume(); }
        _micFor = _s.Privacy && SystemState.InUse("microphone") ? _micFor + 1 : 0; _camFor = _s.Privacy && SystemState.InUse("webcam") ? _camFor + 1 : 0;
        var hot = !_s.Hotspot ? default : _tick % 5 == 1 ? await Task.Run(SystemState.Hotspot) : (_using.Hotspot, _using.HotspotDevices);
        SetUsing(new Using(_micFor >= 2, _camFor >= 2, hot.Item1, hot.Item2));
        var dnd = SystemState.DoNotDisturb();
        if (_dnd != null && dnd != null && dnd != _dnd) ShowDnd(dnd == true);
        _dnd = dnd;
        await _media.PollAsync();
        if (_s.Notifications) await _notes.PollAsync();
        if (_view == "expanded") Progress();
        Clock();
    }

    void ShowDnd(bool on) => ShowStatus(on ? "notifications-disabled" : "preferences-system-notifications", on ? Hex("#5E5CE6") : Grey, "Do Not Disturb", on ? "On" : "Off");
    void SetUsing(Using u) { if (u == _using) return; _using = u; FillPrivacy(); Render(); }

    void ShowUnlocked()
    {
        var how = SystemState.UnlockedWith();
        ShowStatus(how == "Fingerprint" ? "auth-fingerprint" : "dialog-password", Green, "Unlocked", how, ms: 1800);
    }

    // Earbuds, headphones, speakers, mice and keyboards: not phones or computers.
    // The two buds (and each audio profile) connect separately: show it once.
    void OnBluetooth(BluetoothThing d, bool on)
    {
        var key = $"{on}|{d.Name}"; if (_btSeen.TryGetValue(key, out var last) && Now - last < 15000) return;
        _btSeen[key] = Now; if (on) (_btName, _btAt) = (d.Name, Now);
        ShowStatus(d.Icon, on ? Blue : Grey, d.Name, on ? "Connected" : "Disconnected", ms: on ? 2800 : 2600);
        if (on) _bt.AskBattery(d);
    }

    void WatchVolume()
    {
        _volume?.Dispose(); _volume = null;
        AppHost.Try("volume", () =>
        {
            _volume = new SpeakerVolume(null, (level, muted) => Dispatcher.BeginInvoke(() =>
            {
                bool changed = Math.Abs(level - _level) > .001 || muted != _muted; (_level, _muted) = (level, muted);
                if (!changed || !_s.Volume || _full) return;
                double l = muted ? 0 : level;
                ShowOsd(l <= 0 ? "audio-volume-muted" : l <= 1 / 3.0 ? "audio-volume-low" : l <= 2 / 3.0 ? "audio-volume-medium" : "audio-volume-high", null, l);
            }));
            (_level, _muted) = (_volume.Level, _volume.Muted);
        });
    }

    void CheckPower()
    {
        var p = System.Windows.Forms.SystemInformation.PowerStatus;
        bool plugged = p.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online, battery = (p.BatteryChargeStatus & System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) == 0;
        int pct = (int)Math.Round(Math.Min(1, p.BatteryLifePercent) * 100);
        if (_plugged == false && plugged && _s.Charging && battery && !_full) ShowCharge(pct, pct >= 100);
        _plugged = plugged;
    }

    /// <summary>What GNOME opens under its clock. In Windows it has a shortcut of its own.</summary>
    static void OpenCalendar()
    {
        bool eleven = Environment.OSVersion.Version.Build >= 22000;     // Win+N; Windows 10: Win+Alt+D
        byte[] keys = eleven ? [0x5B, 0x4E] : [0x5B, 0x12, 0x44];
        foreach (var k in keys) keybd_event(k, 0, 0, 0);
        foreach (var k in keys.Reverse()) keybd_event(k, 0, 2, 0);
    }

    /// <summary>Brings the app to the front: its window if it's an .exe, else as from the Start menu.</summary>
    static void OpenApp(string id)
    {
        if (id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(id)))
                using (p)
                    if (p.MainWindowHandle is not 0 and var h) { if (IsIconic(h)) ShowWindow(h, 9); SetForegroundWindow(h); return; }
            return;
        }
        AppHost.Open($@"shell:AppsFolder\{id}");
    }

    // ------------------------------------------------------------ clipboard --
    nint Hook(nint h, int msg, nint w, nint l, ref bool handled)
    {
        if (msg == 0x031D) Dispatcher.BeginInvoke(DispatcherPriority.Background, OnCopied);     // WM_CLIPBOARDUPDATE
        if (msg == 0x0021) { handled = true; return 3; }                                          // WM_MOUSEACTIVATE: MA_NOACTIVATE
        return 0;
    }

    void OnCopied()
    {
        if (!_s.CopyAndGo || _full || _demo) return;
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
        ShowTransfer(S("direction") == "send", B("finished"), B("failed"), N("done"), N("total"), S("peer"), (int)N("files"), S("speed"));
    }

    /// <summary>A notification PhoneLink handed over, and how to tell it what was chosen.</summary>
    sealed record PhoneNote(bool Reply, bool Open, bool Dismiss, Action<string> Tell);
    readonly Dictionary<uint, PhoneNote> _phoneNotes = []; uint _phoneId = 0x8000_0000;

    /// <summary>PhoneLink offers its notifications here, one per connection, and shows them itself unless the answer is "shown". Closing the connection takes one back.</summary>
    void ListenForNotes() => Task.Run(async () =>
    {
        while (true)
        {
            try
            {
                var pipe = new NamedPipeServerStream("staad.Island.notes", PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                try { await pipe.WaitForConnectionAsync(); } catch { pipe.Dispose(); throw; }
                _ = Talk(pipe);
            }
            catch (IOException) { await Task.Delay(500); }
            catch (Exception e) { AppHost.Log($"PhoneLink notifications: {e.Message}"); return; }
        }
    });

    async Task Talk(NamedPipeServerStream pipe)
    {
        uint id = 0;
        using (pipe) try
            {
                using var r = new StreamReader(pipe); using var soon = new CancellationTokenSource(2000);
                if (await r.ReadLineAsync(soon.Token) is not { } line) return;
                var j = JsonDocument.Parse(line).RootElement;
                void Tell(string what) { try { pipe.Write(System.Text.Encoding.UTF8.GetBytes(what + "\n")); } catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { } }
                id = await Dispatcher.InvokeAsync(() => FromPhone(j, Tell)); Tell(id != 0 ? "shown" : "no");
                if (id != 0) await r.ReadLineAsync();       // until PhoneLink hangs up
            }
            catch (Exception e) when (e is IOException or JsonException or OperationCanceledException or ObjectDisposedException) { }
        if (id != 0) _ = Dispatcher.BeginInvoke(() => { _phoneNotes.Remove(id); if (_queue.Remove(id) && _activity == "notif") EndActivity(); });
    }

    /// <summary>Its number, or 0 when notifications aren't shown now.</summary>
    uint FromPhone(JsonElement j, Action<string> tell)
    {
        string S(string k) => j.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        bool B(string k) => j.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
        byte[]? icon = null; try { if (S("icon").Length > 0) icon = Convert.FromBase64String(S("icon")); } catch (FormatException) { }
        uint id = _phoneId = _phoneId == uint.MaxValue ? 0x8000_0000 : _phoneId + 1; _phoneNotes[id] = new(B("reply"), B("open"), B("dismiss"), tell);
        if (OnNote(new Note(id, S("app"), S("title"), S("text"), "", icon))) return id;
        _phoneNotes.Remove(id); return 0;
    }

    // ------------------------------------------------------------ sample content --
    bool _demo;
    /// <summary>Shows one view with sample content and stays there, for looking at it: Island.exe --demo notif. The names are in windows/README.md.</summary>
    public void Demo(string view, bool still)
    {
        if (still) Animated = false;
        _demo = true; _s.HideWhenIdle = false;
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) }; t.Tick += (_, _) => { t.Stop(); Go(); }; t.Start();
        void Go()
        {
            switch (view)
            {
                case "compact" or "expanded" or "expanded-long": OnMedia(new NowPlaying("Spotify.exe", view == "expanded-long" ? "A two hour mix" : "Clair de Lune", "Claude Debussy", true, true, true, TimeSpan.FromSeconds(83), TimeSpan.FromSeconds(view == "expanded-long" ? 7500 : 302), DateTime.UtcNow), Cover(), true); Expand(view != "compact"); break;
                case "osd": ShowOsd("audio-volume-medium", null, .62); break;
                case "brightness": ShowOsd("display-brightness", null, .4); break;
                case "charge": ShowCharge(74, false); break;
                case "status": ShowStatus("audio-headphones", Blue, "WH-1000XM5", "Connected"); break;
                case "dnd": ShowDnd(true); break;
                case "unlocked": ShowUnlocked(); break;
                case "privacy": SetUsing(new Using(true, true, true, 2)); break;
                case "link": ShowCopied("https://github.com/dotnet/wpf"); break;
                case "email": ShowCopied("asha@example.com"); break;
                case "phone": ShowCopied("+91 98765 43210"); break;
                case "text": ShowCopied("meeting notes from Tuesday"); break;
                case "secret": ShowCopied("Tr0ub4dor3xyz"); break;
                case "transfer" or "transfer-open" or "transfer-under":
                    ShowTransfer(true, false, false, 55e6, 100e6, "Pixel 8", 3, "86 Mbit/s"); if (view == "transfer-open") Expand(true); if (view == "transfer-under") OnNote(new Note(1, "Messages", "Asha", "Are we still on for lunch?"));
                    var more = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) }; more.Tick += (_, _) => { more.Stop(); ShowTransfer(true, false, false, 62e6, 100e6, "Pixel 8", 3, "86 Mbit/s"); }; more.Start(); break;
                case "transfer-done": ShowTransfer(true, true, false, 100e6, 100e6, "Pixel 8", 3, ""); Expand(true); break;
                case "notif" or "notif-open": OnNote(new Note(1, "Messages", "Asha", "Are we still on for lunch? The place near the station has a table at one, and here is the menu: https://example.com/menu")); if (view == "notif-open") OpenNote(); break;
                case "call": OnNote(new Note(2, "Phone", "Mom", "Incoming call")); OnNote(new Note(3, "Mail", "Invoice", "")); _queue.Hold(new Note(4, "Mail", "x", "")); break;
            }
        }
    }
    static byte[] Cover()
    {
        var v = new DrawingVisual(); using (var d = v.RenderOpen()) d.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x7B, 0x2F, 0xF7), Color.FromRgb(0xF7, 0x7F, 0x2F), 90), null, new Rect(0, 0, 300, 300));
        var b = new RenderTargetBitmap(300, 300, 96, 96, PixelFormats.Pbgra32); b.Render(v); var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(b) } }; using var m = new MemoryStream(); png.Save(m); return m.ToArray();
    }

    [DllImport("user32")] static extern void keybd_event(byte key, byte scan, uint flags, nint extra);
    [DllImport("user32")] static extern bool IsIconic(nint h);
    [DllImport("user32")] static extern bool ShowWindow(nint h, int how);
    [DllImport("user32")] static extern bool SetForegroundWindow(nint h);
}
