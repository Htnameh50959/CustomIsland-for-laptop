using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Island.Core;
using Microsoft.Win32;
using WinCommon;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Media.Control;
using Windows.Networking.Connectivity;
using Windows.Networking.NetworkOperators;
using Windows.Storage.Streams;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace IslandApp;

public sealed record NowPlaying(string AppId, string Title, string Artist, bool Playing, bool CanPrev, bool CanNext, TimeSpan Position, TimeSpan Length, DateTime At)
{
    public TimeSpan PositionNow => Playing ? Position + (DateTime.UtcNow - At) : Position;
}

/// <summary>What's playing, from the same place as Windows' own media controls.</summary>
public sealed class MediaWatcher(Settings s)
{
    GlobalSystemMediaTransportControlsSessionManager? _mgr;
    GlobalSystemMediaTransportControlsSession? _now;
    string _artKey = "";
    bool _busy;
    /// <summary>What's playing (null: nothing), and the cover when it changed.</summary>
    public event Action<NowPlaying?, byte[]?, bool>? Changed;

    public async Task StartAsync()
    {
        try { _mgr = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync(); }
        catch (Exception e) { AppHost.Log($"media controls: {e.Message}"); }
    }

    /// <summary>Called every second. Events alone aren't enough: some players never send them.</summary>
    public async Task PollAsync()
    {
        if (_mgr == null || _busy) return;
        _busy = true;
        try
        {
            GlobalSystemMediaTransportControlsSession? best = null; bool bestPlays = false;
            if (s.Media)
                foreach (var x in _mgr.GetSessions())
                {
                    if (!MediaFilter.Show(x.SourceAppUserModelId, s.HideVideos, s.OnlyPlayers)) continue;
                    var info = x.GetPlaybackInfo();
                    if (s.HideVideos && s.OnlyPlayers.Length == 0 && info.PlaybackType == Windows.Media.MediaPlaybackType.Video) continue;
                    bool plays = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                    if (info.PlaybackStatus is not (GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing or GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused)) continue;
                    if (best == null || plays && !bestPlays) (best, bestPlays) = (x, plays);
                }
            _now = best;
            if (best == null) { _artKey = ""; Changed?.Invoke(null, null, false); return; }
            var p = await best.TryGetMediaPropertiesAsync();
            var t = best.GetTimelineProperties(); var c = best.GetPlaybackInfo().Controls;
            var np = new NowPlaying(best.SourceAppUserModelId, p.Title ?? "", p.Artist ?? "", bestPlays, c.IsPreviousEnabled, c.IsNextEnabled, t.Position - t.StartTime, t.EndTime - t.StartTime,
                t.LastUpdatedTime.Year > 2000 ? t.LastUpdatedTime.UtcDateTime : DateTime.UtcNow);
            var key = $"{np.AppId}|{np.Title}|{np.Artist}|{p.Thumbnail != null}";
            if (key == _artKey) { Changed?.Invoke(np, null, false); return; }
            _artKey = key;
            Changed?.Invoke(np, await ReadAsync(p.Thumbnail), true);
        }
        catch (Exception e) when (e is COMException or InvalidOperationException) { AppHost.Log($"media: {e.Message}"); }
        finally { _busy = false; }
    }

    public static async Task<byte[]?> ReadAsync(IRandomAccessStreamReference? r)
    {
        if (r == null) return null;
        try
        {
            using var st = await r.OpenReadAsync();
            if (st.Size is 0 or > 20_000_000) return null;
            var buf = new Windows.Storage.Streams.Buffer((uint)st.Size);
            return (await st.ReadAsync(buf, buf.Capacity, InputStreamOptions.None)).ToArray();
        }
        catch (Exception e) { AppHost.Log($"picture: {e.Message}"); return null; }
    }

    async void Do(Func<GlobalSystemMediaTransportControlsSession, Windows.Foundation.IAsyncOperation<bool>> f)
    {
        if (_now == null) return;
        try { await f(_now); await Task.Delay(150); await PollAsync(); } catch (Exception e) { AppHost.Log($"media key: {e.Message}"); }
    }
    public void PlayPause() => Do(x => x.TryTogglePlayPauseAsync());
    public void Next() => Do(x => x.TrySkipNextAsync());
    public void Previous() => Do(x => x.TrySkipPreviousAsync());
    public void Seek(TimeSpan t) => Do(x => x.TryChangePlaybackPositionAsync(t.Ticks));
}

/// <summary>New Windows notifications. Windows only lets normal apps ask for the list, so it is asked every second.</summary>
public sealed class NotificationWatcher
{
    public static string Status { get; private set; } = "Checking access to notifications…";
    public static event Action? StatusChanged;
    public event Action<Note>? Added;
    public event Action<uint>? Removed;
    UserNotificationListener? _l;
    HashSet<uint>? _seen;
    bool _busy, _off;
    int _failures;

    static void Say(string t) { if (t == Status) return; Status = t; AppHost.Log(t); StatusChanged?.Invoke(); }

    public async Task StartAsync()
    {
        try
        {
            _l = UserNotificationListener.Current;
            var a = await _l.RequestAccessAsync();
            Say(a == UserNotificationListenerAccessStatus.Allowed ? "Windows lets Island read notifications."
                : "Windows isn't letting Island read notifications. Turn on notification access for Island (or for desktop apps) below, then restart Island.");
            if (a != UserNotificationListenerAccessStatus.Allowed) _l = null;
        }
        catch (Exception e) { _l = null; Say($"This Windows doesn't let Island read notifications ({e.Message.Trim()}). Everything else still works."); }
    }

    public async Task PollAsync()
    {
        if (_l == null || _busy || _off) return;
        _busy = true;
        try
        {
            var list = await _l.GetNotificationsAsync(NotificationKinds.Toast);
            var ids = list.Select(n => n.Id).ToHashSet();
            if (_seen == null) { _seen = ids; return; }     // what was already there stays there
            foreach (var gone in _seen.Where(i => !ids.Contains(i)).ToList()) Removed?.Invoke(gone);
            foreach (var n in list.Where(n => !_seen.Contains(n.Id)).OrderBy(n => n.CreationTime))
                try { if (await Read(n) is { } note) Added?.Invoke(note); } catch (Exception e) { AppHost.Log($"notification: {e.Message}"); }
            _seen = ids; _failures = 0;
        }
        catch (Exception e)
        {
            if (++_failures >= 5) { _off = true; Say($"Windows stopped giving Island the notifications ({e.Message.Trim()}). Restart Island to try again."); }
        }
        finally { _busy = false; }
    }

    static async Task<Note?> Read(UserNotification n)
    {
        var texts = n.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric)?.GetTextElements().Select(t => t.Text?.Trim() ?? "").Where(t => t.Length > 0).ToList() ?? [];
        string app = "", id = ""; byte[]? icon = null;
        try
        {
            app = n.AppInfo.DisplayInfo.DisplayName; id = n.AppInfo.AppUserModelId;
            icon = await MediaWatcher.ReadAsync(n.AppInfo.DisplayInfo.GetLogo(new Windows.Foundation.Size(64, 64)));
        }
        catch (Exception) { }       // classic apps may have no details
        return texts.Count == 0 && app.Length == 0 ? null : new Note(n.Id, app, texts.FirstOrDefault() ?? app, string.Join("\n", texts.Skip(1)), id, icon);
    }

    public void Dismiss(uint id) { try { _seen?.Remove(id); _l?.RemoveNotification(id); } catch (Exception e) { AppHost.Log($"dismiss: {e.Message}"); } }
}

public sealed record Using(bool Mic, bool Camera, bool Hotspot, int HotspotDevices);

/// <summary>Microphone, camera, hotspot, Do not disturb, full-screen apps.</summary>
public static class SystemState
{
    const string Store = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\";

    /// <summary>Windows notes when each app started and stopped using a device; "stopped" is 0 while it's in use.</summary>
    public static bool InUse(string device)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(Store + device);
            return k != null && Any(k);
        }
        catch (Exception e) when (e is IOException or System.Security.SecurityException or UnauthorizedAccessException) { return false; }

        static bool Any(RegistryKey k)
        {
            foreach (var name in k.GetSubKeyNames())
            {
                using var a = k.OpenSubKey(name);
                if (a == null) continue;
                if (name == "NonPackaged") { if (Any(a)) return true; }
                else if (a.GetValue("LastUsedTimeStart") is long start && start > 0 && a.GetValue("LastUsedTimeStop") is long stop && stop == 0) return true;
            }
            return false;
        }
    }

    static bool _noHotspot;
    public static (bool On, int Devices) Hotspot()
    {
        if (_noHotspot) return default;
        try
        {
            var p = NetworkInformation.GetInternetConnectionProfile();
            if (p == null) return default;
            var m = NetworkOperatorTetheringManager.CreateFromConnectionProfile(p);
            return (m.TetheringOperationalState == TetheringOperationalState.On, (int)m.ClientCount);
        }
        catch (Exception e) { _noHotspot = true; AppHost.Log($"hotspot: {e.Message}"); return default; }
    }

    /// <summary>Do not disturb. Windows has no official way to ask; this is the value its own tools read. Null: unknown.</summary>
    public static bool? DoNotDisturb()
    {
        try
        {
            ulong name = 0x0D83063EA3BF1C75; int stamp = 0, value = 0, size = 4;
            return NtQueryWnfStateData(ref name, 0, 0, ref stamp, ref value, ref size) == 0 && size == 4 ? value != 0 : null;
        }
        catch (EntryPointNotFoundException) { return null; }
    }

    /// <summary>A game, a full-screen film or a presentation.</summary>
    public static bool FullScreen() => SHQueryUserNotificationState(out int s) == 0 && s is 2 or 3 or 4;

    [DllImport("ntdll")] static extern int NtQueryWnfStateData(ref ulong name, nint type, nint scope, ref int stamp, ref int data, ref int size);
    [DllImport("shell32")] static extern int SHQueryUserNotificationState(out int state);
}

public sealed class BluetoothWatcher
{
    public event Action<string, bool>? Changed;
    DeviceWatcher? _w;
    readonly Dictionary<string, string> _names = [];
    volatile bool _ready;

    public void Start() => AppHost.Try("Bluetooth devices", () =>
    {
        _w = DeviceInformation.CreateWatcher(BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected));
        _w.Added += (_, d) => { lock (_names) _names[d.Id] = d.Name; if (_ready) Changed?.Invoke(d.Name, true); };
        _w.Removed += (_, d) => { string? n; lock (_names) _names.Remove(d.Id, out n); if (n != null) Changed?.Invoke(n, false); };
        _w.Updated += (_, _) => { };
        _w.EnumerationCompleted += (_, _) => _ready = true;
        _w.Start();
    });
}

public sealed class BrightnessWatcher
{
    public event Action<int>? Changed;
    ManagementEventWatcher? _w;
    public void Start() => Task.Run(() => AppHost.Try("brightness", () =>
    {
        _w = new ManagementEventWatcher(new ManagementScope(@"root\wmi"), new EventQuery("SELECT * FROM WmiMonitorBrightnessEvent"));
        _w.EventArrived += (_, e) => Changed?.Invoke(Convert.ToInt32(e.NewEvent["Brightness"]));
        _w.Start();
    }));
}
