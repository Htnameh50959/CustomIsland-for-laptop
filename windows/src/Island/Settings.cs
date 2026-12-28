using System.IO;
using System.Text.Json;
using WinCommon;

namespace IslandApp;

public sealed class Settings
{
    public bool HideWhenIdle { get; set; } = true;
    public int TopGap { get; set; } = 6;
    public int PillHeight { get; set; } = 32;
    public int AnimationMs { get; set; } = 620;
    public bool Media { get; set; } = true;
    public bool HideVideos { get; set; } = true;
    public string OnlyPlayers { get; set; } = "";
    public bool Notifications { get; set; } = true;
    public int NotificationMs { get; set; } = 4500;
    public bool RespectDnd { get; set; } = true;
    public bool Volume { get; set; } = true;
    public bool Charging { get; set; } = true;
    public bool Devices { get; set; } = true;
    public bool Privacy { get; set; } = true;
    public bool CopyAndGo { get; set; } = true;

    static string FilePath => Path.Combine(AppHost.DataDir, "settings.json");
    public static Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException) { return new(); }
    }
    public void Save() => AppHost.Try("saving settings", () => File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true })));
}
