using Island.Core;
int bad = 0;
void Is<T>(T got, T want, string what) { bool ok = Equals(got, want); if (!ok) bad++; Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}{(ok ? "" : $"  got {got}, wanted {want}")}"); }

foreach (var (t, k) in new[] { ("https://www.example.com/a?b=1", CopyKind.Link), ("www.example.com", CopyKind.Link), ("a.b@mail.co.in", CopyKind.Email), ("+91 98765 43210", CopyKind.Phone),
    ("(022) 2345-6789", CopyKind.Phone), ("12345", CopyKind.Text), ("hunter2hunter2", CopyKind.Secret), ("site2.example.com", CopyKind.Text), ("meeting at 5pm", CopyKind.Text), ("see https://x.y now", CopyKind.Text) })
    Is(CopyAndGo.Look(t)?.Kind, k, $"copying \"{t}\" is seen as {k}");
Is(CopyAndGo.Look("  \n"), null, "nothing for blank text");
var secret = CopyAndGo.Look("Tr0ub4dor&3xyz")!;
Is((secret.Shown.Contains("Tr0"), secret.Actions.Count), (false, 0), "a password is never shown, searched or sent");
Is(CopyAndGo.Look("+91 98765-43210")!.Actions[0].Uri, "tel:+919876543210", "Call dials only digits");
Is(CopyAndGo.Look("a&b #c")!.Actions[0].Uri, "https://www.google.com/search?q=a%26b%20%23c", "search text is encoded");
Is(CopyAndGo.Look("https://www.example.com/")!.Shown, "example.com", "links are shown short");
Is(CopyAndGo.FindLink("Docs: https://a.b/c). Bye"), "https://a.b/c", "finds the link in a notification");
Is(CopyAndGo.Look(new string('x', 199) + "😀 ok")!.Shown.EndsWith('\ud83d'), false, "never cuts an emoji in half");

Is(CopyAndGo.Look("https://www.example.com/some/long/path?x=1#top")!.Shown, "example.com/some/long/path", "without what follows the path");

Note N(uint i, string b = "hi", string app = "App") => new(i, app, "T", b);
var q = new NoteQueue();
Is(q.Arrive(N(1), 0), Arrival.Shows, "the first notification shows at once");
Is(q.Arrive(N(2), 1000), Arrival.Waits, "one that comes within 1.8 s waits"); Is(q.Heading(), "APP  ·  1 MORE", "and is counted");
Is(q.Arrive(N(3), 2000), Arrival.Replaces, "later the newer one takes over"); Is(q.Current?.Id, 3u, "at once");
Is(q.Next(3000)?.Id, 2u, "then the one that waited"); Is(q.Next(4000), null, "then nothing is left"); q.End();
for (uint i = 4; i < 9; i++) q.Hold(N(i));
Is(q.Next(0)?.Id, 8u, "a pile of them shows the newest"); Is(q.Heading(), "APP  ·  5 NEW", "and how many");
Is(q.Remove(8), false, "a message dismissed elsewhere stays until it was read"); Is(q.Gone, true, "but it's known to be gone"); q.SetAside(); Is(q.Waiting, 0, "and doesn't come back");
q.Arrive(N(20, "Incoming call", "Phone"), 0); Is(q.Current?.Live, "CALL", "a call is a live activity"); Is(q.Heading(), "LIVE · CALL", "and says so");
Is(q.Arrive(N(21), 500), Arrival.Replaces, "a message shows over a call"); Is(q.Next(1000)?.Id, 20u, "and the call comes back"); Is(q.Remove(20), true, "until it ends"); q.Clear();
q.Arrive(N(30), 0); q.SetAside(); Is((q.Current, q.Waiting), ((Note?)null, 1), "interrupted by the volume, it is shown again"); q.Clear();
for (uint i = 0; i < 60; i++) q.Hold(N(i)); Is(q.Waiting, 20, "keeps at most 20"); q.Hold(N(59)); Is(q.Waiting, 20, "each only once"); q.Clear();
int For(Note n, bool wait = false) { q.Clear(); q.Arrive(n, 0); if (wait) q.Hold(N(99)); return q.ShowFor(4500); }
Is(For(N(1)), 4500, "short text: 4.5 s"); Is(For(N(1, new string('a', 900))), 14000, "long text: at most 14 s"); Is(For(N(1), true), 3000, "3 s when others wait");
foreach (var (app, body, live) in new[] { ("Clock", "10 minutes are over", "TIMER"), ("Google Maps", "Turn left", "NAVIGATION"), ("WhatsApp (phone)", "hi", null), ("Phone (phone)", "Mom", "CALL"), ("Mail", "The pizza timer rang", "TIMER") })
    Is(N(1, body, app).Live, live, $"{app}: {live ?? "a message"}");

Is(Motion.Spring(32, 0, 380, 0, true).At, 32.0, "motion starts where it is"); Is(Motion.Spring(32, 0, 380, 1, true), (380.0, 0.0), "and ends in place");
Is(Enumerable.Range(0, 100).Max(i => Motion.Spring(32, 0, 380, i / 100.0, true).At) is > 385 and < 410, true, "growing overshoots a little"); Is(Enumerable.Range(0, 100).Min(i => Motion.Spring(380, 0, 32, i / 100.0, false).At) >= 32, true, "shrinking doesn't");
var mid = Motion.Spring(32, 0, 380, .2, true); Is(Motion.Spring(mid.At, mid.Speed, 200, 0, true), mid, "a new target takes over the speed");
Is(Say.Size(62e6), "62 MB", "a size"); Is(Say.Size(4.2e9), "4.2 GB", "a bigger one"); Is(Say.Left(12), "12 s left", "seconds left"); Is(Say.Left(4000), "1 h 7 min left", "hours left"); Is(Say.Left(double.NaN), "", "not known");
Is(Say.Time(TimeSpan.FromSeconds(83)), "1:23", "a time"); Is(Say.Time(TimeSpan.FromSeconds(3753)), "1:02:33", "with hours");
var px = new byte[400]; for (int i = 0; i < 400; i += 4) { px[i] = 20; px[i + 1] = 20; px[i + 2] = (byte)(i < 200 ? 120 : 20); px[i + 3] = 255; }
var a = Accent.From(px); Is(a.R >= 205 && a.R > a.G * 2, true, $"accent of a dark red cover is bright red ({a})"); Is(Accent.From(new byte[400]), ((byte)255, (byte)255, (byte)255), "black cover gives white");
foreach (var (id, show) in new[] { ("Spotify.exe", true), ("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", true), ("chrome.exe", false), ("MSEdge", false), ("Chrome", false), ("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic", true), ("Microsoft.ZuneVideo_8wekyb3d8bbwe!Microsoft.ZuneVideo", false), ("308046B0AF4A39CB", false) })
    Is(MediaFilter.Show(id, true, ""), show, $"media from {id}: {(show ? "shown" : "hidden")}");
Is(MediaFilter.Show("chrome.exe", true, "chrome, spotify"), true, "an app you name is shown anyway"); Is(MediaFilter.Show("Other.exe", false, "spotify"), false, "and others are not");
Console.WriteLine(bad == 0 ? "island: all passed" : $"island: {bad} FAILED"); return bad;
