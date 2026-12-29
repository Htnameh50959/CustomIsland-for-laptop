using System.IO;
using System.Text.Json;
using WinCommon;

namespace IslandApp;

/// <summary>The GNOME version's settings (schemas/*.gschema.xml), with the same meanings, limits and defaults.
/// The names of version 1.0.0 are kept, so its settings.json still works.</summary>
public sealed class Settings
{
    public const string Below = "below", Beside = "beside-clock", Replace = "replace-clock";

    // look & position
    public string Position { get; set; } = Below;
    public int BesideGap { get; set; } = 8;
    public bool HideWhenIdle { get; set; } = true;
    public int TopGap { get; set; } = 6;
    public int PillHeight { get; set; } = 32;
    public int IdleWidth { get; set; }
    public int ExpandedWidth { get; set; } = 400;
    public int NotificationWidth { get; set; } = 380;
    public int NotificationGap { get; set; }
    public int MaxRadius { get; set; } = 30;
    public int AnimationMs { get; set; } = 620;
    public int HoverExpandMs { get; set; } = 180;
    public int HoverCollapseMs { get; set; } = 380;
    // media
    public bool HideVideos { get; set; } = true;
    public string OnlyPlayers { get; set; } = "";
    // notifications
    public bool Notifications { get; set; } = true;
    public bool RespectDnd { get; set; } = true;
    public bool RespectAppSettings { get; set; }
    public int NotificationMs { get; set; } = 4500;
    // volume & more
    public bool Volume { get; set; } = true;
    public int VolumeMs { get; set; } = 1600;
    public bool Charging { get; set; } = true;
    public int ChargingMs { get; set; } = 3000;
    public bool Privacy { get; set; } = true;
    public bool Hotspot { get; set; } = true;
    public bool CopyAndGo { get; set; } = true;
    public int CopyMs { get; set; } = 5000;

    static string FilePath => Path.Combine(AppHost.DataDir, "settings.json");
    public static Settings Load()
    {
        try { return (JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new()).Sane(); }
        catch (Exception e) when (e is IOException or JsonException) { return new(); }
    }
    Settings Sane()
    {
        if (Position is not (Below or Beside or Replace)) Position = Below;
        OnlyPlayers ??= "";
        BesideGap = Math.Clamp(BesideGap, 0, 40); TopGap = Math.Clamp(TopGap, 0, 40); PillHeight = Math.Clamp(PillHeight, 0, 56); IdleWidth = Math.Clamp(IdleWidth, 0, 320);
        ExpandedWidth = Math.Clamp(ExpandedWidth, 300, 640); NotificationWidth = Math.Clamp(NotificationWidth, 260, 640); NotificationGap = Math.Clamp(NotificationGap, 0, 60); MaxRadius = Math.Clamp(MaxRadius, 0, 40);
        AnimationMs = Math.Clamp(AnimationMs, 150, 1500); HoverExpandMs = Math.Clamp(HoverExpandMs, 0, 2000); HoverCollapseMs = Math.Clamp(HoverCollapseMs, 0, 3000);
        NotificationMs = Math.Clamp(NotificationMs, 1000, 30000); VolumeMs = Math.Clamp(VolumeMs, 500, 10000); ChargingMs = Math.Clamp(ChargingMs, 500, 15000); CopyMs = Math.Clamp(CopyMs, 1000, 15000);
        return this;
    }
    /// <summary>Everything back to its default.</summary>
    public void Reset() { var fresh = new Settings(); foreach (var p in typeof(Settings).GetProperties().Where(p => p.CanWrite)) p.SetValue(this, p.GetValue(fresh)); }
    public void Save() => AppHost.Try("saving settings", () => File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true })));
}
