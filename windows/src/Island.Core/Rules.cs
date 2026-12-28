using System.Text.RegularExpressions;

namespace Island.Core;

public enum CopyKind { Link, Email, Phone, Secret, Text }
public enum Glyph { Globe, Mail, Phone, Lock, Copy }
/// <summary>A suggestion button: opens <paramref name="Uri"/>.</summary>
public sealed record Suggestion(string Label, bool Primary, string Uri);
public sealed record Copied(CopyKind Kind, string Heading, string Shown, IReadOnlyList<Suggestion> Actions);

/// <summary>Copy &amp; Go: what to offer for something that was just copied.</summary>
public static partial class CopyAndGo
{
    public static Copied? Look(string? text)
    {
        var t = (text ?? "").Trim();
        if (t.Length is 0 or > 20000) return null;
        bool single = !t.Any(char.IsWhiteSpace);
        if (single && Link().IsMatch(t))
        {
            var url = Normalise(t);
            return new(CopyKind.Link, "COPY & GO", Pretty(url), [new("Open", true, url)]);
        }
        if (single && Email().IsMatch(t)) return new(CopyKind.Email, "COPY & GO", t, [new("Write", true, $"mailto:{t}")]);
        if (IsPhone(t))
        {
            var n = new string([.. t.Where(c => char.IsAsciiDigit(c) || c == '+')]);
            return new(CopyKind.Phone, "COPY & GO", t, [new("Call", true, $"tel:{n}"), new("Message", false, $"sms:{n}"), new("New contact", false, "ms-people:")]);
        }
        if (LooksSecret(t)) return new(CopyKind.Secret, "COPIED", "••••••••", []);
        var q = Uri.EscapeDataString(Cut(t, 1000));
        return new(CopyKind.Text, "COPY & GO", Cut(Spaces().Replace(t, " "), 200),
            [new("Search", true, $"https://www.google.com/search?q={q}"), new("Translate", false, $"https://translate.google.com/?sl=auto&op=translate&text={q}")]);
    }

    /// <summary>One word of 8–64 characters mixing letters and digits, and not a web address.</summary>
    public static bool LooksSecret(string t) => t.Length is >= 8 and <= 64 && !t.Any(char.IsWhiteSpace)
        && t.Any(char.IsAsciiLetter) && t.Any(char.IsAsciiDigit) && !Domain().IsMatch(t);

    static bool IsPhone(string t) => PhoneShape().IsMatch(t) && t.Count(char.IsAsciiDigit) is >= 7 and <= 15;
    /// <summary>Cuts without splitting an emoji in two.</summary>
    public static string Cut(string t, int max) => t.Length <= max ? t : t[..(char.IsHighSurrogate(t[max - 1]) ? max - 1 : max)];
    static string Normalise(string t) => t.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? "https://" + t : t;
    static string Pretty(string url)
    {
        var s = Regex.Replace(url, @"^https?://(www\.)?", "", RegexOptions.IgnoreCase).TrimEnd('/');
        return s.Length > 60 ? Cut(s, 59) + "…" : s;
    }

    /// <summary>The first web link in a notification.</summary>
    public static string? FindLink(string text)
    {
        var m = AnyLink().Match(text);
        return m.Success ? Normalise(m.Value.TrimEnd('.', ',', ')', ';', '!', '?', '"', '\'')) : null;
    }
    public static string PrettyLink(string url) => Pretty(url);

    [GeneratedRegex(@"^(https?://|www\.)\S+\.\S+", RegexOptions.IgnoreCase)] private static partial Regex Link();
    [GeneratedRegex(@"(https?://|www\.)[^\s<>]+\.[^\s<>]+", RegexOptions.IgnoreCase)] private static partial Regex AnyLink();
    [GeneratedRegex(@"^[^\s@]+@[^\s@]+\.[a-z]{2,}$", RegexOptions.IgnoreCase)] private static partial Regex Email();
    [GeneratedRegex(@"^[+()0-9][0-9 ()\-.]{5,20}$")] private static partial Regex PhoneShape();
    [GeneratedRegex(@"^[a-z0-9.-]+\.[a-z]{2,}$", RegexOptions.IgnoreCase)] private static partial Regex Domain();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
}

public sealed record Note(uint Id, string App, string Title, string Body, string? AppId = null, object? Icon = null)
{
    public string? Link { get; } = CopyAndGo.FindLink(Title + " " + Body);
}

/// <summary>Which notification is on the island, for how long, and which ones wait.</summary>
public sealed class NoteQueue
{
    public const int MaxWaiting = 20, MinRead = 1800;
    readonly List<Note> _waiting = [];
    public Note? Current { get; private set; }
    public int Waiting => _waiting.Count;

    /// <summary>True when it should be shown now; otherwise it waits its turn.</summary>
    public bool Add(Note n)
    {
        if (Current == null) { Current = n; return true; }
        _waiting.Add(n);
        if (_waiting.Count > MaxWaiting) _waiting.RemoveAt(0);
        return false;
    }

    /// <summary>Goes on to the next one. More than three waiting: only the newest, with how many there were.</summary>
    public (Note? Note, int Skipped) Next()
    {
        if (_waiting.Count == 0) { Current = null; return (null, 0); }
        if (_waiting.Count > 3)
        {
            int n = _waiting.Count;
            Current = _waiting[^1]; _waiting.Clear();
            return (Current, n);
        }
        Current = _waiting[0]; _waiting.RemoveAt(0);
        return (Current, 0);
    }

    /// <summary>It was dismissed elsewhere. True when it was the one on screen.</summary>
    public bool Remove(uint id)
    {
        _waiting.RemoveAll(w => w.Id == id);
        return Current?.Id == id;
    }

    public void Clear() { _waiting.Clear(); Current = null; }

    /// <summary>Longer text stays longer; if others wait, three seconds.</summary>
    public static int ShowFor(Note n, int baseMs, bool othersWait) =>
        othersWait ? Math.Max(MinRead, Math.Min(baseMs, 3000)) : Math.Min(baseMs + Math.Max(0, n.Title.Length + n.Body.Length - 60) * 45, Math.Max(baseMs, 14000));
}

public static class Motion
{
    /// <summary>A small spring: overshoots a little, then settles.</summary>
    public static double Spring(double t) => t >= 1 ? 1 : 1 - Math.Exp(-6.5 * t) * Math.Cos(2.4 * Math.PI * t);
}

public static class Accent
{
    /// <summary>The colour that stands out in an album cover, bright enough for the bars. BGRA in.</summary>
    public static (byte R, byte G, byte B) From(ReadOnlySpan<byte> bgra)
    {
        double r = 0, g = 0, b = 0, sum = 0;
        for (int i = 0; i + 3 < bgra.Length; i += 4)
        {
            int B = bgra[i], G = bgra[i + 1], R = bgra[i + 2], max = Math.Max(R, Math.Max(G, B)), min = Math.Min(R, Math.Min(G, B));
            double w = max == 0 ? 0 : (double)(max - min) / max * max / 255 + 0.02;
            r += R * w; g += G * w; b += B * w; sum += w;
        }
        if (sum == 0) return (255, 255, 255);
        r /= sum; g /= sum; b /= sum;
        double top = Math.Max(r, Math.Max(g, b));
        if (top < 1) return (255, 255, 255);
        double k = Math.Max(1, 210 / top);
        return ((byte)Math.Min(255, r * k), (byte)Math.Min(255, g * k), (byte)Math.Min(255, b * k));
    }
}

public static partial class MediaFilter
{
    static readonly string[] Video = ["chrome", "msedge", "edge", "firefox", "308046b0af4a39cb", "brave", "opera", "vivaldi", "chromium", "arc", "zunevideo", "vlc", "mpv", "mpc-hc", "mpc-be", "potplayer", "netflix", "disney", "primevideo", "explorer"];
    /// <param name="onlyThese">Comma-separated app names; empty for all.</param>
    public static bool Show(string appId, bool hideVideos, string onlyThese)
    {
        var id = appId.ToLowerInvariant();
        var only = onlyThese.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (only.Length > 0) return only.Any(o => id.Contains(o, StringComparison.OrdinalIgnoreCase));
        return !hideVideos || !Words().Split(id).Any(w => Video.Contains(w));
    }
    [GeneratedRegex(@"[^a-z0-9-]+")] private static partial Regex Words();
}
