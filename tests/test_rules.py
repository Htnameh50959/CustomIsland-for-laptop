"""The standalone island's rules: python3 tests/test_rules.py. The same cases as windows/tests/Island.Tests."""
import pathlib
import sys
import unittest

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent.parent / "standalone"))
import rules
from rules import Note, NoteQueue


class Copying(unittest.TestCase):
    def test_kinds(self):
        for text, kind in {"https://www.example.com/a?b=1": "link", "www.example.com": "link", "a.b@mail.co.in": "email",
                           "+91 98765 43210": "phone", "(022) 2345-6789": "phone", "12345": "text", "hunter2hunter2": "secret",
                           "site2.example.com": "text", "meeting at 5pm": "text", "see https://x.y now": "text"}.items():
            self.assertEqual(rules.look(text).kind, kind, text)
        self.assertIsNone(rules.look("  \n"))

    def test_secret_is_never_shown_or_sent(self):
        secret = rules.look("Tr0ub4dor&3xyz")
        self.assertNotIn("Tr0", repr(secret))
        self.assertEqual(secret.actions, ())

    def test_actions(self):
        self.assertEqual(rules.look("+91 98765-43210").actions[0], ("Call", "tel:+919876543210"))
        self.assertEqual(rules.look("a&b #c").actions[0][1], "https://www.google.com/search?q=a%26b%20%23c")
        self.assertEqual(rules.look("https://www.example.com/some/path/?x=1#top").shown, "example.com/some/path")
        self.assertEqual(rules.find_link("Docs: https://a.b/c). Bye"), "https://a.b/c")


class Notifications(unittest.TestCase):
    def note(self, number, body="hi", app="App"):
        return Note(number, app, "T", body)

    def test_order(self):
        q = NoteQueue()
        self.assertEqual(q.arrive(self.note(1), 0), "shows")
        self.assertEqual(q.arrive(self.note(2), 1000), "waits")
        self.assertEqual(q.heading(), "APP  ·  1 MORE")
        self.assertEqual(q.arrive(self.note(3), 2000), "replaces")
        self.assertEqual(q.next(3000).id, 2)
        self.assertIsNone(q.next(4000))

    def test_pile(self):
        q = NoteQueue()
        for i in range(60):
            q.hold(self.note(i))
        q.hold(self.note(59))
        self.assertEqual(len(q.waiting), 20)
        self.assertEqual(q.next(0).id, 59)
        self.assertEqual(q.heading(), "APP  ·  20 NEW")

    def test_live_comes_back_until_it_ends(self):
        q = NoteQueue()
        q.arrive(self.note(20, "Incoming call", "Phone"), 0)
        self.assertEqual(q.heading(), "LIVE · CALL")
        self.assertEqual(q.arrive(self.note(21), 500), "replaces")
        self.assertEqual(q.next(1000).id, 20)
        self.assertTrue(q.remove(20))

    def test_closed_elsewhere(self):
        q = NoteQueue()
        q.arrive(self.note(8), 0)
        self.assertFalse(q.remove(8))       # a message stays until it was read
        q.set_aside()
        self.assertEqual(q.waiting, [])     # but doesn't come back

    def test_changed_by_its_app(self):
        q = NoteQueue()
        q.arrive(self.note(1, "10 %"), 0)
        q.hold(self.note(2))
        self.assertEqual(q.update(self.note(1, "20 %")), "current")
        self.assertEqual(q.current.body, "20 %")
        self.assertEqual(q.update(self.note(2, "new")), "waiting")
        self.assertIsNone(q.update(self.note(3)))

    def test_how_long(self):
        def ms(note, wait=False):
            q = NoteQueue()
            q.arrive(note, 0)
            if wait:
                q.hold(self.note(99))
            return q.show_for(4500)
        self.assertEqual((ms(self.note(1)), ms(self.note(1, "a" * 900)), ms(self.note(1), True)), (4500, 14000, 3000))

    def test_what_is_live(self):
        for app, body, live in (("Clock", "10 minutes are over", "TIMER"), ("Google Maps", "Turn left", "NAVIGATION"),
                                ("WhatsApp (phone)", "hi", None), ("Phone (phone)", "Mom", "CALL")):
            self.assertEqual(self.note(1, body, app).live, live, app)

    def test_markup(self):
        self.assertEqual(rules.plain('<b>Asha</b>: 1 &lt; 2 &amp; <a href="https://a.b">this</a><br/>ok'),
                         "Asha: 1 < 2 & this\nok")
        self.assertEqual(rules.plain("if a < b and c > d"), "if a < b and c > d")


class Rest(unittest.TestCase):
    def test_motion(self):
        at = [rules.spring(32, 0, 380, i / 100, True)[0] for i in range(100)]
        self.assertEqual((at[0], rules.spring(32, 0, 380, 1, True)), (32, (380, 0)))
        self.assertTrue(385 < max(at) < 410)
        self.assertGreaterEqual(min(rules.spring(380, 0, 32, i / 100, False)[0] for i in range(100)), 32)
        middle = rules.spring(32, 0, 380, .2, True)
        for got, want in zip(rules.spring(*middle, 200, 0, True), middle):
            self.assertAlmostEqual(got, want)

    def test_players(self):
        show = rules.shows_player
        self.assertTrue(show("spotify", "Spotify", "", True, ""))
        self.assertFalse(show("chromium.instance12", "Chromium", "", True, ""))
        self.assertTrue(show("chromium.instance12", "Chromium", "", False, "chromium"))
        self.assertFalse(show("vlc", "VLC media player", "file:///a/film.mkv", True, ""))
        self.assertFalse(show("vlc", "VLC media player", "", True, "spotify"))

    def test_fullscreen(self):
        def window(state, left=0, role="normal", visible=True):
            return {"bounds": [left, 0, 1366, 768], "role": role, "visible": visible, "state": state}
        def hides(*windows):
            return rules.behind_fullscreen(windows, 683, 50)
        self.assertTrue(hides(window("normal", role="desktop"), window("fullscreen"), window("normal", role="panel")))
        self.assertFalse(hides(window("fullscreen"), window("normal")))             # something in front of it
        self.assertFalse(hides(window("fullscreen", 1366)))                         # on the other screen
        self.assertTrue(hides(window("fullscreen"), window("normal", visible=False)))
        self.assertFalse(hides())

    def test_small_things(self):
        self.assertEqual((rules.clock(83), rules.clock(3753)), ("1:23", "1:02:33"))
        r, g, _b = rules.accent(bytes([120, 20, 20] * 50 + [20, 20, 20] * 50), 3)
        self.assertTrue(r > .8 and r > g * 2)
        self.assertEqual(rules.accent(bytes(300), 3), (1, 1, 1))


if __name__ == "__main__":
    unittest.main()
