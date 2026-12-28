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

Note N(uint i, string b = "hi") => new(i, "App", "T", b);
var q = new NoteQueue();
Is(q.Add(N(1)), true, "the first notification shows at once");
Is(q.Add(N(2)), false, "the next one waits"); q.Add(N(3));
Is(q.Next().Note?.Id, 2u, "in order");
for (uint i = 4; i < 9; i++) q.Add(N(i));
Is(q.Next() is var (n, s) ? (n?.Id, s) : default, (8u, 6), "a pile of them shows the newest and how many");
Is(q.Remove(8), true, "knows when the one on screen was dismissed");
Is(q.Next().Note, null, "then nothing is left"); Is(q.Current, null, "and the island is free");
for (uint i = 0; i < 60; i++) q.Add(N(i)); Is(q.Waiting, 20, "keeps at most 20");
Is(NoteQueue.ShowFor(N(1), 4500, false), 4500, "short text: 4.5 s"); Is(NoteQueue.ShowFor(N(1, new string('a', 900)), 4500, false), 14000, "long text: at most 14 s");
Is(NoteQueue.ShowFor(N(1), 4500, true), 3000, "3 s when others wait");

Is(Motion.Spring(0), 0.0, "motion starts at rest"); Is(Motion.Spring(1), 1.0, "and ends in place"); Is(Enumerable.Range(0, 100).Max(i => Motion.Spring(i / 100.0)) is > 1.01 and < 1.12, true, "with a small bounce");
var px = new byte[400]; for (int i = 0; i < 400; i += 4) { px[i] = 20; px[i + 1] = 20; px[i + 2] = (byte)(i < 200 ? 120 : 20); px[i + 3] = 255; }
var a = Accent.From(px); Is(a.R >= 205 && a.R > a.G * 2, true, $"accent of a dark red cover is bright red ({a})"); Is(Accent.From(new byte[400]), ((byte)255, (byte)255, (byte)255), "black cover gives white");
foreach (var (id, show) in new[] { ("Spotify.exe", true), ("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", true), ("chrome.exe", false), ("MSEdge", false), ("Chrome", false), ("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic", true), ("Microsoft.ZuneVideo_8wekyb3d8bbwe!Microsoft.ZuneVideo", false), ("308046B0AF4A39CB", false) })
    Is(MediaFilter.Show(id, true, ""), show, $"media from {id}: {(show ? "shown" : "hidden")}");
Is(MediaFilter.Show("chrome.exe", true, "chrome, spotify"), true, "an app you name is shown anyway"); Is(MediaFilter.Show("Other.exe", false, "spotify"), false, "and others are not");
Console.WriteLine(bad == 0 ? "island: all passed" : $"island: {bad} FAILED"); return bad;
