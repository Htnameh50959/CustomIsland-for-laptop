"""What the island shows and for how long, without any window: what was copied, which
notification is next, how it moves. The same rules as island.js, motion.js and, on Windows,
windows/src/Island.Core/Rules.cs."""
import html
import math
import re
from dataclasses import dataclass, field
from urllib.parse import quote

# ----------------------------------------------------------- fullscreen --
def behind_fullscreen(windows, x, y):
    """Whether the frontmost app window at this point of the screen fills it. windows: Cutefish's list, bottom to top."""
    def there(w):
        left, top, width, height = w["bounds"]
        return w["role"] == "normal" and w["visible"] and left <= x < left + width and top <= y < top + height
    front = next((w for w in reversed(windows) if there(w)), None)
    return front is not None and front["state"] == "fullscreen"


# ------------------------------------------------------------- copy & go --
LINK = re.compile(r"(https?://|www\.)\S+\.\S+", re.I)
ANY_LINK = re.compile(r"(https?://|www\.)[^\s<>]+\.[^\s<>]+", re.I)
EMAIL = re.compile(r"[^\s@]+@[^\s@]+\.[a-z]{2,}", re.I)
PHONE = re.compile(r"[+()0-9][0-9 ()\-.]{5,20}")
DOMAIN = re.compile(r"[a-z0-9.-]+\.[a-z]{2,}", re.I)


@dataclass(frozen=True)
class Copied:
    kind: str           # link, email, phone, secret, text
    heading: str
    shown: str
    actions: tuple      # (label, uri), the first one is the main one


def normalise(link):
    return "https://" + link if link.lower().startswith("www.") else link


def pretty(link):
    link = re.sub(r"^https?://(www\.)?", "", link, flags=re.I)
    return re.sub(r"[?#].*$", "", link).removesuffix("/")


def find_link(text):
    """The first web link in a notification, or None."""
    found = ANY_LINK.search(text)
    return normalise(found[0].rstrip(".,);!?\"'")) if found else None


def looks_secret(text):
    """One word of 8 to 64 characters mixing letters and digits, and not a web address."""
    return (8 <= len(text) <= 64 and not re.search(r"\s", text) and re.search("[a-zA-Z]", text) is not None
            and re.search("[0-9]", text) is not None and not DOMAIN.fullmatch(text))


def look(text):
    """What to offer for something that was just copied, or None."""
    text = (text or "").strip()
    if not 0 < len(text) <= 20000:
        return None
    if LINK.fullmatch(text):
        link = normalise(text)
        return Copied("link", "COPY & GO", pretty(link), (("Open", link),))
    if EMAIL.fullmatch(text):
        return Copied("email", "COPY & GO", text, (("Write", f"mailto:{text}"),))
    if PHONE.fullmatch(text) and 7 <= len(re.sub("[^0-9]", "", text)) <= 15:
        number = re.sub("[^0-9+]", "", text)
        return Copied("phone", "COPY & GO", text, (("Call", f"tel:{number}"), ("Message", f"sms:{number}")))
    if looks_secret(text):
        return Copied("secret", "COPIED", "••••••••", ())
    words = quote(text[:1000], safe="")
    return Copied("text", "COPY & GO", re.sub(r"\s+", " ", text)[:200], (
        ("Search", f"https://www.google.com/search?q={words}"),
        ("Translate", f"https://translate.google.com/?sl=auto&op=translate&text={words}")))


# --------------------------------------------------------- notifications --
LOW, NORMAL, CRITICAL = 0, 1, 2
LIVE = (
    ("TIMER", r"\b(timer|stopwatch|countdown|alarm)\b", r"\b(clock|timers?)\b"),
    ("NAVIGATION", r"\b(navigation|navigating|route|turn left|turn right|arriving|destination)\b",
     r"\b(maps?|waze|navigation)\b"),
    ("CALL", r"\b(incoming call|ongoing call|in call|call in progress|calling|ringing)\b",
     r"^(phone|calls?|dialer|telecom|phone services)$"),
)


def live_kind(app, title, body):
    """TIMER, NAVIGATION or CALL: something that goes on and stays until it's over. None for a message."""
    app = re.sub(r"\s*\(phone\)\s*$", "", app.lower()).strip()
    text = f"{app} {title} {body}".lower()
    return next((kind for kind, words, apps in LIVE if re.search(words, text) or re.search(apps, app)), None)


def plain(body):
    """A notification's text without its markup: <b>, <i>, <a href>, &amp;"""
    body = re.sub(r"<br\s*/?>", "\n", body, flags=re.I)
    body = re.sub(r"</?(?:b|i|u|a|img|span|p)(?:\s[^<>]*)?/?>", "", body, flags=re.I)
    return html.unescape(body).strip()


@dataclass
class Note:
    id: int
    app: str
    title: str
    body: str
    urgency: int = NORMAL
    desktop: str = ""                                       # the app's .desktop name, if it gave one
    icon: object = field(default=None, compare=False)       # picture: a file, an icon name or a pixbuf
    badge: object = field(default=None, compare=False)      # the app's own icon when the picture is someone's

    def __post_init__(self):
        self.link = find_link(f"{self.title} {self.body}")
        self.live = live_kind(self.app, self.title, self.body)


class NoteQueue:
    """Which notification is on the island, for how long, and which ones wait. Times are in milliseconds."""
    MAX_WAITING, MIN_READ, LIVE_MS = 20, 1800, 4500

    def __init__(self):
        self.current, self.gone, self.shown_at, self.burst, self.waiting = None, False, 0, 0, []

    def _put(self, note, now):
        self.current, self.gone, self.shown_at = note, False, now

    def hold(self, note):
        if any(w.id == note.id for w in self.waiting):
            return
        self.waiting = [*self.waiting, note][-self.MAX_WAITING:]

    def update(self, note):
        """The app changed a notification it sent before. 'current', 'waiting' or None when it's a new one."""
        if self.current and self.current.id == note.id:
            self.current = note
            return "current"
        for i, waits in enumerate(self.waiting):
            if waits.id == note.id:
                self.waiting[i] = note
                return "waiting"
        return None

    def arrive(self, note, now):
        """'shows', 'replaces' or 'waits'. A newer one takes over, but one that only just appeared is read first."""
        now_on = self.current
        if now_on:
            if not now_on.live and now - self.shown_at < self.MIN_READ:
                self.hold(note)
                return "waits"
            if now_on.live and not self.gone:       # a call or timer that's still going comes back afterwards
                self.hold(now_on)
        self.burst = 1
        self._put(note, now)
        return "replaces" if now_on else "shows"

    def set_aside(self):
        """Something else needs the island for a moment: this one is shown again afterwards."""
        if self.current and not self.gone:
            self.hold(self.current)
        self.current = None

    def end(self):
        self.current = None

    def next(self, now):
        """The next one, or None. More than three waiting: only the newest, with how many there were."""
        if not self.waiting:
            return None
        pile = len(self.waiting) > 3
        note, self.burst = (self.waiting[-1], len(self.waiting)) if pile else (self.waiting[0], 1)
        self.waiting = [] if pile else self.waiting[1:]
        self._put(note, now)
        return note

    def remove(self, note_id):
        """It was closed elsewhere. True when the one on the island is over with that: a call that ended."""
        self.waiting = [w for w in self.waiting if w.id != note_id]
        if not self.current or self.current.id != note_id:
            return False
        self.gone = True
        return self.current.live is not None

    def show_for(self, base):
        """Longer text stays longer, at most 14 s; if others wait, three seconds."""
        note = self.current
        if not note:
            return base
        ms = min(base + max(0, len(note.title) + len(note.body) - 60) * 45, max(base, 14000))
        if self.waiting:
            ms = min(ms, 3000)
        return max(ms, self.LIVE_MS) if note.live else ms

    def heading(self):
        """MESSAGES  ·  2 MORE"""
        note = self.current
        what = "" if not note else f"LIVE · {note.live}" if note.live else note.app.upper()
        more = (f"{len(self.waiting)} MORE" if self.waiting else f"{self.burst} NEW" if self.burst > 1 else "")
        return "  ·  ".join(part for part in (what, more) if part)


# ----------------------------------------------------------------- music --
BROWSERS = ("firefox", "chromium", "chrome", "brave", "edge", "vivaldi", "opera", "epiphany", "librewolf",
            "zen", "floorp", "waterfox", "yandex", "plasma-browser-integration")
VIDEO_APPS = ("totem", "videos", "celluloid", "haruna", "showtime", "clapper", "smplayer", "dragonplayer",
              "parole", "kodi", "stremio", "jellyfin", "cutefish-video-player", "video player")
VIDEO_FILE = re.compile(r"\.(mp4|m4v|mkv|webm|avi|mov|wmv|flv|mpe?g|ts|m2ts|3gp|ogv)(\?|#|$)", re.I)


def shows_player(bus, identity, url, hide_videos, only):
    """Whether this player's music belongs on the island. only: comma-separated app names; empty for all."""
    bus, identity = bus.lower(), identity.lower()
    if hide_videos and (any(n in bus or n in identity for n in BROWSERS + VIDEO_APPS) or VIDEO_FILE.search(url)):
        return False
    only = [name.strip().lower() for name in only.split(",") if name.strip()]
    return not only or any(name in (bus, bus.split(".")[0], identity) for name in only)


def accent(pixels, channels):
    """The colour that stands out in an album cover, bright enough for the bars: (r, g, b), each 0 to 1."""
    r = g = b = total = 0.0
    for i in range(0, len(pixels) - channels + 1, channels):
        pr, pg, pb = pixels[i:i + 3]
        most = max(pr, pg, pb)
        vivid = (most - min(pr, pg, pb)) / most if most else 0
        weight = vivid * vivid * most / 255 + 0.02
        r, g, b, total = r + pr * weight, g + pg * weight, b + pb * weight, total + weight
    top = max(r, g, b) / total if total else 0
    if top < 1:
        return 1.0, 1.0, 1.0
    k = max(1, 210 / top) / total / 255
    return min(1, r * k), min(1, g * k), min(1, b * k)


def clock(seconds):
    """1:23, or 1:02:33"""
    s = max(0, int(seconds))
    return f"{s // 3600}:{s // 60 % 60:02}:{s % 60:02}" if s >= 3600 else f"{s // 60}:{s % 60:02}"


# ---------------------------------------------------------------- motion --
def spring(start, speed, to, t, bounce):
    """(place, speed) at time t, 0 to 1. Growing overshoots a little; shrinking settles. As in motion.js."""
    if t >= 1:
        return to, 0.0
    away = start - to
    if bounce:
        damp, turn = 6.5, 2.4 * math.pi
        side = (speed + damp * away) / turn
        c, s, e = math.cos(turn * t), math.sin(turn * t), math.exp(-damp * t)
        return (to + e * (away * c + side * s),
                e * (turn * (side * c - away * s) - damp * (away * c + side * s)))
    damp = 9
    push, e = speed + damp * away, math.exp(-damp * t)
    return to + (away + push * t) * e, e * (push - damp * (away + push * t))
