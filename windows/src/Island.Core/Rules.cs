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
        if (url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)) return url[7..];
        var s = Regex.Replace(url, @"^https?://(www\.)?", "", RegexOptions.IgnoreCase);
        return Regex.Replace(Regex.Replace(s, "[?#].*$", ""), "/$", "");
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

public sealed partial record Note(uint Id, string App, string Title, string Body, string? AppId = null, object? Icon = null)
{
    public string? Link { get; } = CopyAndGo.FindLink(Title + " " + Body);
    /// <summary>TIMER, NAVIGATION or CALL: something that's going on and stays until it's over. Null for a message.</summary>
    public string? Live { get; } = Classify(App, Title, Body);

    static string? Classify(string app, string title, string body)
    {
        app = OnPhone().Replace(app.ToLowerInvariant(), "").Trim(); var text = $"{app} {title} {body}".ToLowerInvariant();
        if (TimerText().IsMatch(text) || TimerApp().IsMatch(app)) return "TIMER";
        if (WayText().IsMatch(text) || WayApp().IsMatch(app)) return "NAVIGATION";
        if (CallText().IsMatch(text) || CallApp().IsMatch(app)) return "CALL";
        return null;
    }
    [GeneratedRegex(@"\s*\(phone\)\s*$")] private static partial Regex OnPhone();
    [GeneratedRegex(@"\b(timer|stopwatch|countdown|alarm)\b")] private static partial Regex TimerText();
    [GeneratedRegex(@"\b(clock|timers?)\b")] private static partial Regex TimerApp();
    [GeneratedRegex(@"\b(navigation|navigating|route|turn left|turn right|arriving|destination)\b")] private static partial Regex WayText();
    [GeneratedRegex(@"\b(maps?|waze|navigation)\b")] private static partial Regex WayApp();
    [GeneratedRegex(@"\b(incoming call|ongoing call|in call|call in progress|calling|ringing)\b")] private static partial Regex CallText();
    [GeneratedRegex(@"^(phone|calls?|dialer|telecom|phone services)$")] private static partial Regex CallApp();
}

public enum Arrival { Shows, Replaces, Waits }

/// <summary>Which notification is on the island, for how long, and which ones wait. As in island.js. Times are in milliseconds.</summary>
public sealed class NoteQueue
{
    public const int MaxWaiting = 20, MinRead = 1800, LiveMs = 4500;
    readonly List<Note> _waiting = [];
    public Note? Current { get; private set; }
    /// <summary>It was dismissed elsewhere while it's on the island.</summary>
    public bool Gone { get; private set; }
    public double ShownAt { get; private set; }
    public int Burst { get; private set; }
    public int Waiting => _waiting.Count;

    void Put(Note n, double now) { Current = n; Gone = false; ShownAt = now; }

    /// <summary>For later: while a full-screen app is in front.</summary>
    public void Hold(Note n)
    {
        if (_waiting.Any(w => w.Id == n.Id)) return;
        _waiting.Add(n);
        if (_waiting.Count > MaxWaiting) _waiting.RemoveAt(0);
    }

    /// <summary>A newer one takes over at once, but one that only just appeared is read first.</summary>
    public Arrival Arrive(Note n, double now)
    {
        if (Current is { } c)
        {
            if (c.Live == null && now - ShownAt < MinRead) { Hold(n); return Arrival.Waits; }
            if (c.Live != null && !Gone) Hold(c);       // a call or timer that's still going comes back afterwards
        }
        bool replaces = Current != null;
        Burst = 1; Put(n, now);
        return replaces ? Arrival.Replaces : Arrival.Shows;
    }

    /// <summary>Something else needs the island for a moment: this one is shown again afterwards.</summary>
    public void SetAside() { if (Current is { } c && !Gone) Hold(c); Current = null; }
    public void End() => Current = null;

    /// <summary>The next one. More than three waiting: only the newest, with how many there were.</summary>
    public Note? Next(double now)
    {
        if (_waiting.Count == 0) return null;
        bool pile = _waiting.Count > 3; var n = pile ? _waiting[^1] : _waiting[0];
        Burst = pile ? _waiting.Count : 1;
        if (pile) _waiting.Clear(); else _waiting.RemoveAt(0);
        Put(n, now);
        return n;
    }

    /// <summary>It was dismissed elsewhere. True when the one on the island is over with that: a call that ended.</summary>
    public bool Remove(uint id)
    {
        _waiting.RemoveAll(w => w.Id == id);
        if (Current?.Id != id) return false;
        Gone = true;
        return Current.Live != null;
    }

    public void Clear() { _waiting.Clear(); Current = null; }

    /// <summary>Longer text stays longer, at most 14 s; if others wait, three seconds.</summary>
    public int ShowFor(int baseMs)
    {
        if (Current is not { } n) return baseMs;
        int ms = Math.Min(baseMs + Math.Max(0, n.Title.Length + n.Body.Length - 60) * 45, 14000);
        if (Waiting > 0) ms = Math.Min(ms, 3000);
        return n.Live != null ? Math.Max(ms, LiveMs) : ms;
    }

    /// <summary>MESSAGES  ·  2 MORE</summary>
    public string Heading()
    {
        var what = Current?.Live is { } live ? "LIVE · " + live : (Current?.App ?? "").ToUpperInvariant();
        var more = Waiting > 0 ? $"{Waiting} MORE" : Burst > 1 ? $"{Burst} NEW" : "";
        return string.Join("  ·  ", new[] { what, more }.Where(x => x.Length > 0));
    }
}

public static class Motion
{
    /// <summary>Place and speed at time t (0 → 1, the length of the animation; the speed is per that length). It starts
    /// at the speed it already has. Growing overshoots a little; shrinking settles without swinging past. As in motion.js.</summary>
    public static (double At, double Speed) Spring(double from, double speed, double to, double t, bool bounce)
    {
        if (t >= 1) return (to, 0);
        double away = from - to;
        if (bounce)
        {
            const double damp = 6.5, turn = 2.4 * Math.PI;
            double side = (speed + damp * away) / turn, c = Math.Cos(turn * t), s = Math.Sin(turn * t), e = Math.Exp(-damp * t);
            return (to + e * (away * c + side * s), e * (turn * (side * c - away * s) - damp * (away * c + side * s)));
        }
        const double calm = 9; double push = speed + calm * away, f = Math.Exp(-calm * t);
        return (to + (away + push * t) * f, f * (push - calm * (away + push * t)));
    }
}

public static class Say
{
    /// <summary>62000000 → 62 MB</summary>
    public static string Size(double bytes)
    {
        string[] units = ["B", "kB", "MB", "GB", "TB"]; int i = 0;
        for (; bytes >= 999.5 && i < units.Length - 1; i++) bytes /= 1000;
        return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{(i > 1 && bytes < 9.95 ? bytes.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) : Math.Round(bytes))} {units[i]}");
    }
    public static string Left(double s)
    {
        if (!double.IsFinite(s) || s < 0) return "";
        if (s < 60) return $"{Math.Max(1, Math.Round(s))} s left";
        long min = (long)Math.Round(s / 60); return min < 60 ? $"{min} min left" : $"{min / 60} h {min % 60} min left";
    }
    /// <summary>1:23, or 1:02:33</summary>
    public static string Time(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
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
            double sat = max == 0 ? 0 : (double)(max - min) / max, w = sat * sat * max / 255 + 0.02;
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
