"""What the island listens to on a desktop that isn't GNOME. Every source calls back on the main loop."""
import glob
import json
import os
import re
import threading
import time
import urllib.parse
import urllib.request

import gi
gi.require_version("GdkPixbuf", "2.0")
from gi.repository import GdkPixbuf, Gio, GLib

import rules

BUS = ("org.freedesktop.DBus", "/org/freedesktop/DBus")
PROPERTIES = "org.freedesktop.DBus.Properties"


def log(what, problem):
    print(f"custom-island: {what}: {problem}", flush=True)


def call(bus, name, path, interface, method, args=None, done=None, autostart=False):
    """Calls without waiting. done(result) gets the unpacked answer, or None when there is none."""
    def finish(_bus, result):
        try:
            answer = bus.call_finish(result).unpack()
        except GLib.Error:
            answer = None
        if done:
            done(answer)
    flags = Gio.DBusCallFlags.NONE if autostart else Gio.DBusCallFlags.NO_AUTO_START
    bus.call(name, path, interface, method, args, None, flags, 5000, None, finish)


def run(argv, done):
    """Runs a small program; done(its output), '' when it failed."""
    try:
        launcher = Gio.SubprocessLauncher.new(
            Gio.SubprocessFlags.STDOUT_PIPE | Gio.SubprocessFlags.STDERR_SILENCE)
        launcher.setenv("LC_ALL", "C.UTF-8", True)
        process = launcher.spawnv(argv)
    except GLib.Error:
        done("")
        return

    def finish(_process, result):
        try:
            _ok, out, _err = process.communicate_utf8_finish(result)
        except GLib.Error:
            out = ""
        done(out or "")
    process.communicate_utf8_async(None, None, finish)


# ----------------------------------------------------------------- music --
class Player:
    def __init__(self, bus, name, changed):
        self.bus, self.name, self.changed = bus, name, changed
        self.short = name.removeprefix(Players.PREFIX)
        self.identity, self.desktop = self.short.split(".")[0], ""
        self.props, self.active_at = {}, time.monotonic()
        self.sub = bus.signal_subscribe(name, PROPERTIES, "PropertiesChanged", Players.PATH, None,
                                        Gio.DBusSignalFlags.NONE, self._on_changed)
        call(bus, name, Players.PATH, PROPERTIES, "GetAll", GLib.Variant("(s)", [Players.ROOT]), self._on_root)
        self._load()

    def _on_root(self, answer):
        root = answer[0] if answer else {}
        self.identity = root.get("Identity") or self.identity
        self.desktop = root.get("DesktopEntry") or ""
        self.changed()

    def _load(self):
        def done(answer):
            if answer:
                self.props = answer[0]
                self.changed()
        call(self.bus, self.name, Players.PATH, PROPERTIES, "GetAll", GLib.Variant("(s)", [Players.PLAYER]), done)

    def _on_changed(self, _bus, _sender, _path, _interface, _signal, args):
        interface, changed, gone = args.unpack()
        if interface != Players.PLAYER:
            return
        self.active_at = time.monotonic()
        self.props |= changed
        self._load() if gone else self.changed()

    @property
    def meta(self):
        return self.props.get("Metadata") or {}

    status = property(lambda self: self.props.get("PlaybackStatus", "Stopped"))
    playing = property(lambda self: self.status == "Playing")
    title = property(lambda self: str(self.meta.get("xesam:title") or ""))
    url = property(lambda self: str(self.meta.get("xesam:url") or ""))
    art = property(lambda self: str(self.meta.get("mpris:artUrl") or ""))
    can_next = property(lambda self: self.props.get("CanGoNext", True))
    can_previous = property(lambda self: self.props.get("CanGoPrevious", True))

    @property
    def artist(self):
        artist = self.meta.get("xesam:artist") or ""
        return artist if isinstance(artist, str) else ", ".join(map(str, artist))

    @property
    def length(self):
        """Seconds."""
        try:
            return int(self.meta.get("mpris:length") or 0) / 1e6
        except (TypeError, ValueError):
            return 0

    def position(self, done):
        """MPRIS never says when it moves: it has to be asked. done(seconds)"""
        call(self.bus, self.name, Players.PATH, PROPERTIES, "Get", GLib.Variant("(ss)", [Players.PLAYER, "Position"]),
             lambda answer: answer and done(answer[0] / 1e6))

    def tell(self, what):
        """PlayPause, Next, Previous"""
        call(self.bus, self.name, Players.PATH, Players.PLAYER, what)

    def show(self):
        call(self.bus, self.name, Players.PATH, Players.ROOT, "Raise")


class Players:
    """Every music player on the session bus, and the one that matters: playing, or else the last one used."""
    PREFIX, PATH = "org.mpris.MediaPlayer2.", "/org/mpris/MediaPlayer2"
    ROOT, PLAYER = "org.mpris.MediaPlayer2", "org.mpris.MediaPlayer2.Player"

    def __init__(self, bus, changed):
        self.bus, self.changed, self.all = bus, changed, {}
        bus.signal_subscribe(BUS[0], BUS[0], "NameOwnerChanged", BUS[1], None, Gio.DBusSignalFlags.NONE,
                             lambda *a: self._owner(*a[5].unpack()))
        call(bus, *BUS, BUS[0], "ListNames", None, lambda answer: [self._add(n) for n in (answer or [[]])[0]])

    def _owner(self, name, old, new):
        if old and name in self.all:
            self.bus.signal_unsubscribe(self.all.pop(name).sub)
            self.changed()
        if new:
            self._add(name)

    def _add(self, name):
        # playerctld mirrors the other players
        if name.startswith(self.PREFIX) and name not in self.all and not name.endswith(".playerctld"):
            self.all[name] = Player(self.bus, name, self.changed)

    def best(self, hide_videos, only):
        fit = [p for p in self.all.values() if p.status != "Stopped" and p.title
               and rules.shows_player(p.short, p.identity, p.url, hide_videos, only)]
        return max(fit, key=lambda p: (p.playing, p.active_at), default=None)


def load_art(url, size, done):
    """An album cover as a square pixbuf; done(None) when there is none."""
    def work():
        try:
            kind = urllib.parse.urlsplit(url).scheme
            if kind == "file":
                with open(urllib.parse.unquote(urllib.parse.urlsplit(url).path), "rb") as f:
                    data = f.read(20_000_000)
            elif kind in ("http", "https", "data"):
                with urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": "Mozilla/5.0"}),
                                            timeout=10) as f:
                    data = f.read(20_000_000)
            else:
                raise ValueError("no picture")
            loader = GdkPixbuf.PixbufLoader()
            loader.write(data)
            loader.close()
            picture = loader.get_pixbuf()
            w, h = picture.get_width(), picture.get_height()
            side = min(w, h)
            picture = picture.new_subpixbuf((w - side) // 2, (h - side) // 2, side, side).scale_simple(
                size, size, GdkPixbuf.InterpType.BILINEAR)
        except (OSError, ValueError, GLib.Error):
            picture = None
        GLib.idle_add(lambda: done(picture) and False)
    threading.Thread(target=work, daemon=True).start()


# --------------------------------------------------------- notifications --
class Notifications:
    """Reads along with the desktop's own notifications. The desktop still shows and keeps them;
    only it can press an app's buttons, so the island has none of those."""
    NAME, PATH = "org.freedesktop.Notifications", "/org/freedesktop/Notifications"
    RULES = ["type='method_call',interface='org.freedesktop.Notifications',member='Notify'",
             "type='method_return',sender='org.freedesktop.Notifications'",
             "type='signal',interface='org.freedesktop.Notifications',member='NotificationClosed'"]

    def __init__(self, bus, added, closed):
        self.bus, self.added, self.closed = bus, added, closed
        self.asked = {}         # (sender, serial) → what Notify was called with, until its number is known
        flags = Gio.DBusConnectionFlags
        try:
            # a connection of its own: one that reads along may not do anything else
            self.reader = Gio.DBusConnection.new_for_address_sync(
                Gio.dbus_address_get_for_bus_sync(Gio.BusType.SESSION, None),
                flags.AUTHENTICATION_CLIENT | flags.MESSAGE_BUS_CONNECTION, None, None)
            self.reader.set_exit_on_close(False)
            self.reader.add_filter(self._filter)
            self.reader.call_sync(*BUS, "org.freedesktop.DBus.Monitoring", "BecomeMonitor",
                                  GLib.Variant("(asu)", [self.RULES, 0]), None, Gio.DBusCallFlags.NONE, 5000, None)
        except GLib.Error as problem:
            log("notifications", problem.message)

    def _filter(self, _connection, message, incoming):
        """In GLib's own thread. A call is swallowed here, or GLib would answer it with an error."""
        if not incoming:
            return message
        kind, body = message.get_message_type(), message.get_body()
        if kind == Gio.DBusMessageType.METHOD_CALL:
            if message.get_member() == "Notify" and body and body.get_type_string() == "(susssasa{sv}i)":
                GLib.idle_add(self._notify, (message.get_sender(), message.get_serial()), body)
            return None
        if kind == Gio.DBusMessageType.METHOD_RETURN and body and body.get_type_string() == "(u)":
            GLib.idle_add(self._number, (message.get_destination(), message.get_reply_serial()), body.unpack()[0])
        elif kind == Gio.DBusMessageType.SIGNAL and message.get_member() == "NotificationClosed" and body:
            number, reason = body.unpack()
            if reason != 1:     # 1: only its pop-up timed out
                GLib.idle_add(lambda: self.closed(number) and False)
        return message

    def _notify(self, key, body):
        self.asked[key] = body
        while len(self.asked) > 50:
            del self.asked[next(iter(self.asked))]

    def _number(self, key, number):
        body = self.asked.pop(key, None)
        if body is not None and number:         # 0: the desktop dropped it as a repeat
            self.added(self.read(number, body))

    @staticmethod
    def read(number, body):
        app, _replaces, app_icon, title, text, _actions, _hints, _timeout = body.unpack()
        hints = body.get_child_value(6)
        hint = {k: hints.lookup_value(k, None) for k in ("urgency", "desktop-entry", "image-data", "image_data",
                                                         "icon_data", "image-path", "image_path")}
        desktop = str(hint["desktop-entry"].unpack()) if hint["desktop-entry"] else ""
        info = app_info(desktop, app)
        own = info.get_icon() if info else None
        data = hint["image-data"] or hint["image_data"] or hint["icon_data"]
        path = hint["image-path"] or hint["image_path"]
        picture = pixels(data) if data else str(path.unpack()) if path else None
        main = picture or app_icon or own
        try:
            urgency = int(hint["urgency"].unpack())
        except (AttributeError, TypeError, ValueError):
            urgency = rules.NORMAL
        name = app if app and app != "notify-send" else info.get_display_name() if info else "Notification"
        return rules.Note(number, name, rules.plain(title), rules.plain(text), urgency,
                          info.get_id() if info else desktop, main, (own or app_icon) if picture else None)

    def close(self, number):
        call(self.bus, self.NAME, self.PATH, self.NAME, "CloseNotification", GLib.Variant("(u)", [number]))


def pixels(data):
    """The picture a notification carries as raw pixels, or None."""
    try:
        w, h, stride, alpha, bits, channels, raw = data.unpack()
        if not (0 < w <= 4096 and 0 < h <= 4096 and bits == 8 and channels == 3 + alpha
                and len(raw) >= stride * (h - 1) + w * channels and stride >= w * channels):
            return None
        return GdkPixbuf.Pixbuf.new_from_bytes(GLib.Bytes.new(bytes(raw)), GdkPixbuf.Colorspace.RGB, alpha, 8,
                                               w, h, stride)
    except (TypeError, ValueError, GLib.Error):
        return None


def app_info(desktop, name=""):
    """The app's entry in the menu, by its .desktop name or else by what it calls itself."""
    if desktop:
        try:
            return Gio.DesktopAppInfo.new(desktop.removesuffix(".desktop") + ".desktop")
        except TypeError:       # there is none
            pass
    name = name.lower()
    return next((a for a in Gio.AppInfo.get_all() if name and a.should_show() and name in (
        a.get_display_name().lower(), (a.get_id() or "").removesuffix(".desktop").lower())), None)


class Desktop:
    """Cutefish itself: Do Not Disturb, apps whose pop-ups are off, light or dark, and its windows."""
    NAME, PATH = "org.cutefish.Notification", "/Notification"

    LOOK, LOOK_PATH = "org.cutefish.Services", "/org/cutefish/Services/Appearance"
    WINDOWS, WINDOWS_PATH = "org.cutefish.WindowDebug1", "/org/cutefish/WindowDebug1"

    def __init__(self, bus, dnd_changed, look_changed):
        self.bus, self.dnd, self.dnd_changed = bus, None, dnd_changed
        self.dark, self.in_use = True, None
        look = self.LOOK + ".Appearance"
        try:
            self.dark = bus.call_sync(self.LOOK, self.LOOK_PATH, PROPERTIES, "Get", GLib.Variant("(ss)", [look, "isDarkMode"]),
                                      None, Gio.DBusCallFlags.NONE, 1000, None).unpack()[0]
        except GLib.Error as problem:
            log("light or dark", problem.message)

        def changed(_bus, _sender, _path, _interface, _signal, args):
            self.dark = args.unpack()[0]
            look_changed()
        bus.signal_subscribe(self.LOOK, look, "darkModeChanged", self.LOOK_PATH, None, Gio.DBusSignalFlags.NONE, changed)
        bus.signal_subscribe(self.NAME, self.NAME, "doNotDisturbChanged", self.PATH, None,
                             Gio.DBusSignalFlags.NONE, lambda *_: self._ask())
        self._ask()

    def _ask(self):
        def done(answer):
            before, self.dnd = self.dnd, bool(answer and answer[0])
            if before is not None and before != self.dnd:
                self.dnd_changed(self.dnd)
        call(self.bus, self.NAME, self.PATH, PROPERTIES, "Get",
             GLib.Variant("(ss)", [self.NAME, "doNotDisturb"]), done)

    def popups_off(self, note, done):
        """done(True) when this app's pop-ups are off in the desktop's settings."""
        names = {note.desktop.removesuffix(".desktop").lower(), note.app.lower()}

        def answer(got):
            done(any(a.get("mode", 0) != 0 and names & {str(a.get("key", "")).removesuffix(".desktop").lower(),
                                                        str(a.get("name", "")).lower()}
                     for a in (got[0] if got else [])))
        call(self.bus, self.NAME, self.PATH, self.NAME, "applications", None, answer)

    def fullscreen(self, x, y, done):
        """done(True) when a fullscreen app is in front at this point of the screen."""
        def answer(got):
            try:
                windows = self._others(got[0])
                full = rules.behind_fullscreen(windows, x, y)
            except (TypeError, KeyError, ValueError):       # a Cutefish that doesn't say
                full = False
            done(full)
        call(self.bus, self.WINDOWS, self.WINDOWS_PATH, self.WINDOWS, "ListWindows", None, answer)

    @staticmethod
    def _others(text):
        """The windows, bottom to top, without the island's own."""
        return [w for w in json.loads(text) if w["title"] != "Custom Island" or w["role"] != "normal"
                or w["appId"] != GLib.get_prgname()]

    def remember_focus(self):
        """The pointer came to the island, so a click may follow."""
        def answer(got):
            try:
                self.in_use = next((int(w["id"]) for w in self._others(got[0]) if w["active"]), None)
            except (TypeError, KeyError, ValueError):
                self.in_use = None
        call(self.bus, self.WINDOWS, self.WINDOWS_PATH, self.WINDOWS, "ListWindows", None, answer)

    def give_back_focus(self, clicked):
        """A click on the island makes it the window in use: the one before is that again. So does closing the
        window in use, as the island is on top of the others: then it is the next one's turn."""
        def answer(got):
            try:
                windows = [w for w in self._others(got[0]) if w["visible"] and w["role"] in ("normal", "desktop")]
                ids = [int(w["id"]) for w in windows]
            except (TypeError, KeyError, ValueError):
                return
            if ids:
                back = self.in_use if clicked and self.in_use in ids else ids[-1]
                call(self.bus, self.WINDOWS, self.WINDOWS_PATH, self.WINDOWS, "ActivateWindow", GLib.Variant("(t)", [back]))
        call(self.bus, self.WINDOWS, self.WINDOWS_PATH, self.WINDOWS, "ListWindows", None, answer)

    def bar_middle(self):
        """Just below the middle of the bar at the top of the main screen: (x, y), or None."""
        try:
            text = self.bus.call_sync(self.WINDOWS, self.WINDOWS_PATH, self.WINDOWS, "ListWindows", None, None,
                                      Gio.DBusCallFlags.NONE, 1000, None).unpack()[0]
            x, y, w, h = next(w["bounds"] for w in json.loads(text) if w["role"] == "panel")
            return x + w // 2, y + h
        except (GLib.Error, StopIteration, TypeError, KeyError, ValueError):
            return None


# ------------------------------------------------- volume and microphone --
class Sound:
    """The speaker's volume and apps that record, from PipeWire or PulseAudio through pactl."""
    LEVEL_METERS = ("org.pulseaudio.pavucontrol", "org.gnome.volumecontrol")

    def __init__(self, volume_changed, mic_changed):
        self.volume_changed, self.mic_changed = volume_changed, mic_changed
        self.volume, self.mic = None, False
        self._soon, self._mic_soon, self._tries, self.process = 0, 0, 0, None
        self._listen()

    def stop(self):
        if self.process:
            self.process.force_exit()

    def _listen(self):
        try:
            launcher = Gio.SubprocessLauncher.new(Gio.SubprocessFlags.STDOUT_PIPE | Gio.SubprocessFlags.STDERR_SILENCE)
            launcher.setenv("LC_ALL", "C.UTF-8", True)
            self.process = launcher.spawnv(["pactl", "subscribe"])
        except GLib.Error as problem:
            log("volume", problem.message)
            return False
        self.out = Gio.DataInputStream.new(self.process.get_stdout_pipe())
        self._next()
        self._look()
        self._look_mic()
        return False

    def _next(self):
        def line(out, result):
            try:
                text, _length = out.read_line_finish_utf8(result)
            except GLib.Error:
                text = None
            if text is None:            # the sound server went away: it comes back in a moment
                self._tries += 1
                GLib.timeout_add_seconds(min(60, 2 ** self._tries), self._listen)
                return
            self._tries = 0
            if " source-output " in text and not self._mic_soon:
                self._mic_soon = GLib.timeout_add(300, self._look_mic)
            elif re.search(r" on (sink|server)\b", text) and not self._soon:
                self._soon = GLib.timeout_add(25, self._look)
            self._next()
        self.out.read_line_async(GLib.PRIORITY_DEFAULT, None, line)

    def _look(self):
        self._soon = 0

        def level(text):
            percent = re.search(r"(\d+)%", text)
            if percent:
                run(["pactl", "get-sink-mute", "@DEFAULT_SINK@"],
                    lambda mute: self._set(int(percent[1]) / 100, "yes" in mute))
        run(["pactl", "get-sink-volume", "@DEFAULT_SINK@"], level)
        return False

    def _set(self, level, muted):
        before, self.volume = self.volume, (level, muted)
        if before is not None and before != self.volume:
            self.volume_changed(level, muted)

    def _look_mic(self):
        self._mic_soon = 0

        def recording(text):
            apps = [a for a in re.split(r"\n(?=Source Output #)", text) if a.startswith("Source Output #")]
            on = any("Corked: no" in a and "stream.monitor = \"true\"" not in a
                     and not any(meter in a.lower() for meter in self.LEVEL_METERS) for a in apps)
            if on and not self.mic and not self._settling:
                # only when it's still recording a moment later
                self._settling = True
                GLib.timeout_add(1000, self._look_mic)
                return
            self._settling = False
            if on != self.mic:
                self.mic = on
                self.mic_changed()
        run(["pactl", "list", "source-outputs"], recording)
        return False

    _settling = False


def camera_in_use(done):
    """Whether WirePlumber lists an app under Video → Streams. As in privacy.js."""
    def read(text):
        video = text.partition("\nVideo")[2].partition("\nSettings")[0]
        streams = re.split(r"Streams:\s*\n", video, maxsplit=1)
        done(len(streams) == 2 and re.search(r"^\W*\d+\.\s+\S+", streams[1], re.M) is not None)
    run(["wpctl", "status"], read)


# -------------------------------------------------- brightness, charger --
class Brightness:
    """The screen's backlight. The kernel says when it changes."""

    def __init__(self, changed):
        folders = sorted(glob.glob("/sys/class/backlight/*"))
        if not folders:
            return
        try:
            self.most = int(open(folders[0] + "/max_brightness", encoding="ascii").read())
            self.fd = os.open(folders[0] + "/actual_brightness", os.O_RDONLY)
            self.level = self._read()
        except (OSError, ValueError) as problem:
            log("brightness", problem)
            return
        self.changed = changed
        GLib.io_add_watch(self.fd, GLib.PRIORITY_DEFAULT, GLib.IOCondition.PRI | GLib.IOCondition.ERR, self._event)

    def _read(self):
        os.lseek(self.fd, 0, os.SEEK_SET)
        return int(os.read(self.fd, 32)) / max(1, self.most)

    def _event(self, *_):
        try:
            level = self._read()
        except (OSError, ValueError):
            return False
        if abs(level - self.level) > .004:
            self.level = level
            self.changed(level)
        return True


class Charger:
    NAME, PATH = "org.freedesktop.UPower", "/org/freedesktop/UPower"
    BATTERY = "/org/freedesktop/UPower/devices/DisplayDevice"

    def __init__(self, plugged_in):
        self.plugged_in, self.on_battery = plugged_in, None
        try:
            self.bus = Gio.bus_get_sync(Gio.BusType.SYSTEM, None)
        except GLib.Error as problem:
            log("charger", problem.message)
            return
        self.bus.signal_subscribe(self.NAME, PROPERTIES, "PropertiesChanged", self.PATH, None,
                                  Gio.DBusSignalFlags.NONE, lambda *_: self._ask())
        self._ask()

    def _ask(self):
        def battery(answer):
            d = answer[0] if answer else {}
            if d.get("IsPresent") and d.get("Type") == 2:
                self.plugged_in(round(d.get("Percentage", 0)), d.get("State") == 4)

        def source(answer):
            if not answer:
                return
            before, self.on_battery = self.on_battery, answer[0]
            if before and not self.on_battery:
                call(self.bus, self.NAME, self.BATTERY, PROPERTIES, "GetAll",
                     GLib.Variant("(s)", ["org.freedesktop.UPower.Device"]), battery, autostart=True)
        call(self.bus, self.NAME, self.PATH, PROPERTIES, "Get", GLib.Variant("(ss)", [self.NAME, "OnBattery"]),
             source, autostart=True)
