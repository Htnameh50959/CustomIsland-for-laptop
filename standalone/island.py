#!/usr/bin/python3 -I
"""The island for desktops that aren't GNOME (Gleam OS and other Cutefish desktops): a pill that
floats under the top bar, with the sizes and timing of island.js.

    island.py                       runs it; does nothing when it already runs or is turned off
    island.py --replace             takes over from one that runs, after an update
    island.py --quit                stops it
    island.py --demo VIEW [--still] shows one view with made-up content

On Cutefish its body is the desktop's own liquid glass (glass.py), in a native window that is always there
and see-through: a new window would take the keyboard each time. Without the glass it is an X11 pop-up."""
import locale
import os
import pathlib
import random
import re
import sys
import time

HERE = pathlib.Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
# Importing Gdk already opens the display, so this comes first
os.environ["GDK_BACKEND"] = "x11" if "--x11" in sys.argv else "wayland,x11"

import cairo
import gi
gi.require_version("Gdk", "3.0")
gi.require_version("Gtk", "3.0")
from gi.repository import Gdk, GdkPixbuf, Gio, GLib, Gtk, Pango

import glass
import rules
import sources

del os.environ["GDK_BACKEND"]       # only for this window, not for the apps it opens

NAME = "io.github.Htnameh50959.CustomIsland.Island"
PATH = "/io/github/Htnameh50959/CustomIsland/Island"
CONTROL = f"<node><interface name='{NAME}'><method name='Quit'/>" \
          "<property name='Version' type='s' access='read'/></interface></node>"
SCHEMA = "org.gnome.shell.extensions.custom-island"
WIDTH, HEIGHT, TOP = 720, 620, 12       # the see-through window; the pill hangs TOP below its edge
VIEWS = "idle compact expanded osd brightness charge status privacy link email phone text secret notif notif-open call"

GREEN, ORANGE, BLUE, GREY, VIOLET = "#30d158", "#ff9f0a", "#0a84ff", "#8e8e93", "#5e5ce6"
# On dark glass, on the island's own dark body, and on light glass. The names are those in the CSS below.
DARK = {"ink": "#ffffff", "soft": "#dcdce2", "faint": "#c4c4cc", "green": "#30d158", "orange": "#ff9f0a", "sky": "#64d2ff"}
PILL = DARK | {"soft": "#b4b4ba", "faint": "#8e8e93"}
LIGHT = {"ink": "#1c1c1e", "soft": "#2c2c30", "faint": "#424248", "green": "#157a35", "orange": "#b25000", "sky": "#0060c0"}
# stylesheet.css, for GTK. 10px is a size on a 100 % screen; css() makes it fit the others.
CSS = """
* { all: unset; }
window { color: @ink; font-family: "Inter", "Cantarell", "Noto Sans", sans-serif; }
.clock { font-weight: 700; font-size: 10.5pt; }
.clock, .time, .percent { font-feature-settings: "tnum"; }
.title { font-weight: 700; font-size: 11.5pt; }
.artist { color: @soft; font-size: 10pt; }
.small { color: @faint; font-size: 8.5pt; font-weight: 600; }
.time { color: @faint; font-size: 8.5pt; }
.label { font-weight: 600; font-size: 10pt; }
.percent { font-weight: 700; font-size: 10pt; }
.note-title { font-weight: 700; font-size: 10.5pt; }
.note-body { color: @soft; font-size: 9.5pt; }
.green { color: @green; } .orange { color: @orange; } .sky { color: @sky; } .grey { color: @faint; }
button { border-radius: 999px; }
button:disabled { opacity: 0.35; }
.control { padding: 6px; }
.control:hover { background-color: alpha(@ink,0.12); }
.control:active { background-color: alpha(@ink,0.22); }
.close { padding: 5px; color: @soft; background-color: alpha(@ink,0.10); }
.close:hover { color: @ink; background-color: alpha(@ink,0.20); }
.close:active { background-color: alpha(@ink,0.28); }
.link { padding: 4px 10px; color: @sky; font-size: 9pt; font-weight: 600;
  background-color: alpha(@ink,0.14); border: 1px solid alpha(@ink,0.22); }
.link:hover { background-color: alpha(@ink,0.18); }
.action { padding: 5px 14px; font-size: 9pt; font-weight: 600;
  background-color: alpha(@ink,0.16); border: 1px solid alpha(@ink,0.22); }
.action:hover { background-color: alpha(@ink,0.24); }
.action:active { background-color: alpha(@ink,0.32); }
.main { color: #ffffff; background-color: rgba(10,132,255,0.90); border-color: alpha(@ink,0.30); }
.main:hover { background-color: #409cff; }
.main:active { background-color: #0060df; }
"""


def now():
    return GLib.get_monotonic_time() / 1000


def settings():
    folder = HERE.parent / "schemas"
    source = Gio.SettingsSchemaSource.new_from_directory(str(folder), Gio.SettingsSchemaSource.get_default(), False)
    return Gio.Settings.new_full(source.lookup(SCHEMA, True), None, None)


def open_link(uri):
    Gio.AppInfo.launch_default_for_uri_async(uri, None, None, lambda _s, result: _opened(result))


def _opened(result):
    try:
        Gio.AppInfo.launch_default_for_uri_finish(result)
    except GLib.Error as problem:
        sources.log("open", problem.message)


def open_app(desktop, name=""):
    info = sources.app_info(desktop, name)
    try:
        return info is not None and info.launch([], None)
    except GLib.Error as problem:
        sources.log("open", problem.message)
        return False


def rounded(cr, x, y, w, h, r):
    r = max(0, min(r, w / 2, h / 2))
    quarter = 1.5707963267948966
    cr.new_sub_path()
    cr.arc(x + w - r, y + r, r, -quarter, 0)
    cr.arc(x + w - r, y + h - r, r, 0, quarter)
    cr.arc(x + r, y + h - r, r, quarter, 2 * quarter)
    cr.arc(x + r, y + r, r, 2 * quarter, 3 * quarter)
    cr.close_path()


# ------------------------------------------------------------ small parts --
def ease_out(t):
    return 1 - (1 - t) ** 2


def ease_back(t):
    return 1 + 2.7 * (t - 1) ** 3 + 1.7 * (t - 1) ** 2


class Tween:
    """A number on its way to another one."""

    def __init__(self, value):
        self.start = self.to = value
        self.at, self.ms, self.ease = 0, 0, ease_out

    def go(self, to, ms, after=0, start=None, ease=ease_out):
        self.start, self.to = self.value if start is None else start, to
        self.at, self.ms, self.ease = now() + after, ms if Tween.animated else 0, ease

    @property
    def busy(self):
        return now() < self.at + self.ms

    @property
    def value(self):
        t = (now() - self.at) / self.ms if self.ms else 1
        return self.to if t >= 1 else self.start if t <= 0 else self.start + (self.to - self.start) * self.ease(t)

    animated = True


class Ink:
    """What is drawn here, on dark or light glass."""
    dark, rgb = True, (1, 1, 1)

    @classmethod
    def use(cls, dark):
        cls.dark = dark
        colour = Gdk.RGBA()
        colour.parse((DARK if dark else LIGHT)["ink"])
        cls.rgb = colour.red, colour.green, colour.blue


class Painted(Gtk.DrawingArea):
    """A part that is drawn here. Sizes are whole pixels."""

    def __init__(self, w, h):
        super().__init__(halign=Gtk.Align.CENTER, valign=Gtk.Align.CENTER)
        self.set_size_request(w, h)
        self.connect("draw", self._draw)

    def _draw(self, _widget, cr):
        self.paint(cr, self.get_allocated_width(), self.get_allocated_height())
        return True


class Track(Painted):
    """A thin bar that fills up."""

    def __init__(self, w, thick):
        super().__init__(w, thick)
        self.part, self.colour = Tween(0), Ink.rgb

    def paint(self, cr, w, h):
        rounded(cr, 0, 0, w, h, h / 2)
        cr.set_source_rgba(*Ink.rgb, .18)
        cr.fill()
        full = w * max(0, min(1, self.part.value))
        if full >= 1:
            rounded(cr, 0, 0, max(full, h), h, h / 2)
            cr.set_source_rgb(*self.colour)
            cr.fill()


class Bars(Painted):
    """The equalizer: every 320 ms each bar goes to a new height."""
    STILL = (.5, .9, .65, .8, .45)

    def __init__(self, count, most, k):
        self.k, self.most, self.rest = k, most, 3 * k
        super().__init__(round((count * 5 - 2) * k), round(most))
        self.bars, self.colour = [Tween(self.rest) for _ in range(count)], Ink.rgb

    def beat(self, playing):
        for still, bar in zip(self.STILL, self.bars):
            to = self.rest if not playing else self.most * still if not Tween.animated else random.uniform(
                self.rest, self.most)
            bar.go(to, 300)
        self.queue_draw()

    def paint(self, cr, _w, h):
        cr.set_source_rgb(*self.colour)
        for i, bar in enumerate(self.bars):
            rounded(cr, i * 5 * self.k, (h - bar.value) / 2, 3 * self.k, bar.value, 1.5 * self.k)
            cr.fill()


class Picture(Painted):
    """An album cover, or a notification's picture with its app's icon on the corner."""

    def __init__(self, size, radius, fallback, icon_size, themes):
        super().__init__(size, size)
        self.radius, self.themes = radius, themes
        self.fallback, self.icon_size = fallback, icon_size
        self.picture = self.badge = None

    def show_icons(self, picture, badge=None):
        size = self.get_size_request()[0]
        self.picture, self.badge = self._load(picture, size), self._load(badge, round(size * .45))
        self.queue_draw()

    def _load(self, icon, size):
        """A pixbuf from a pixbuf, a file, an icon's name or a GIcon."""
        if icon is None or icon == "":
            return None
        big = size * self.get_scale_factor()
        try:
            if isinstance(icon, str) and icon.startswith(("/", "file:")):
                path = Gio.File.new_for_uri(icon).get_path() if icon.startswith("file:") else icon
                return GdkPixbuf.Pixbuf.new_from_file_at_scale(path, big, big, True)
            if isinstance(icon, GdkPixbuf.Pixbuf):
                part = big / max(icon.get_width(), icon.get_height())
                return icon.scale_simple(max(1, round(icon.get_width() * part)), max(1, round(icon.get_height() * part)),
                                         GdkPixbuf.InterpType.BILINEAR)
            if isinstance(icon, str):
                icon = Gio.ThemedIcon.new_with_default_fallbacks(icon)
            found = self.themes.lookup_by_gicon(icon, big, Gtk.IconLookupFlags.FORCE_SIZE)
            return found.load_symbolic(Gdk.RGBA(*Ink.rgb, 1))[0] if found else None
        except (GLib.Error, TypeError) as problem:
            sources.log("picture", problem)
            return None

    def paint(self, cr, w, h):
        if self.picture is None:
            if self.radius:
                rounded(cr, 0, 0, w, h, self.radius)
                cr.set_source_rgba(*Ink.rgb, .14)
                cr.fill()
            self._icon(cr, self._load(self.fallback, self.icon_size), w / 2, h / 2, .56)
            return
        cr.save()
        rounded(cr, 0, 0, w, h, self.radius)
        cr.clip()
        self._icon(cr, self.picture, w / 2, h / 2)
        cr.restore()
        if self.badge:
            r = self.badge.get_width() / self.get_scale_factor() / 2
            cr.arc(w - r, h - r, r + 2, 0, 6.2832)
            cr.set_source_rgb(0, 0, 0)
            cr.fill()
            self._icon(cr, self.badge, w - r, h - r)

    def _icon(self, cr, icon, x, y, alpha=1):
        if icon is None:
            return
        s = self.get_scale_factor()
        cr.save()
        cr.translate(x - icon.get_width() / s / 2, y - icon.get_height() / s / 2)
        cr.scale(1 / s, 1 / s)
        Gdk.cairo_set_source_pixbuf(cr, icon, 0, 0)
        cr.paint_with_alpha(alpha)
        cr.restore()


# ------------------------------------------------------------- the island --
class Island:
    def __init__(self, demo=None, still=False):
        self.settings, self.demo, self.still = settings(), demo, still
        self.player = self.cover = None
        self.queue = rules.NoteQueue()
        self.mic = self.camera = False
        self.view, self.activity, self.expanded = "", "", False
        self.over = self.shown = self.note_open = self.full = False
        self.middle = (0, 0)
        self.held = self.scrolled_at = self.scroll = 0
        self.copied, self.copied_at = "", 0
        self.timers, self.tick, self.beating = {}, 0, 0
        self.w, self.h, self.speed_w, self.speed_h = 2, 2, 0, 0
        self.from_w, self.from_h, self.to_w, self.to_h, self.moved_at, self.grows = 2, 2, 2, 2, 0, True
        self.fade, self.kick = Tween(0), Tween(1)
        self.main_action = None

        # Its own icons are GNOME's; those of apps come from the desktop's theme
        look = Gtk.Settings.get_default()
        self.themes = Gtk.IconTheme()
        self.themes.set_custom_theme(look.get_property("gtk-icon-theme-name"))
        look.set_property("gtk-icon-theme-name", "Adwaita")
        look.set_property("gtk-theme-name", "Adwaita")
        self.look = look

        screen = Gdk.Screen.get_default()
        try:
            self.glass = glass.Glass(Gdk.Display.get_default())
            self.window = window = Gtk.Window(title="Custom Island", app_paintable=True, decorated=False, resizable=False)
            window.connect("notify::is-active", lambda *_: window.is_active() and self.desktop.give_back_focus(self.over))
            window.connect("delete-event", lambda *_: True)
        except OSError as problem:
            if type(Gdk.Display.get_default()).__name__ == "GdkWaylandDisplay" and "--x11" not in sys.argv:
                sources.log("glass", problem)
                os.execv("/usr/bin/python3", ["/usr/bin/python3", "-I", __file__, *sys.argv[1:], "--x11"])
            self.glass = None
            # Without an owner of its own, Cutefish would tie the pop-up to the window in use and hide it along with that.
            self.owner = Gtk.Window(type=Gtk.WindowType.TOPLEVEL)
            self.owner.realize()
            self.window = window = Gtk.Window(type=Gtk.WindowType.POPUP, title="Custom Island", app_paintable=True,
                                              transient_for=self.owner, accept_focus=False,
                                              type_hint=Gdk.WindowTypeHint.NOTIFICATION)
        self.desktop = sources.Desktop(Gio.bus_get_sync(Gio.BusType.SESSION, None), self.dnd_changed,
                                       lambda: self.after("rebuild", 60, self.rebuild))
        window.set_visual(screen.get_rgba_visual() or screen.get_system_visual())
        mask = Gdk.EventMask
        window.add_events(mask.BUTTON_PRESS_MASK | mask.BUTTON_RELEASE_MASK | mask.SCROLL_MASK | mask.SMOOTH_SCROLL_MASK
                          | mask.ENTER_NOTIFY_MASK | mask.LEAVE_NOTIFY_MASK)
        self.stage = Gtk.Fixed(visible=True)
        self.stage.connect("draw", self._draw)
        window.add(self.stage)
        window.connect("enter-notify-event", self._crossed, True)
        window.connect("leave-notify-event", self._crossed, False)
        window.connect("button-release-event", self._clicked)
        window.connect("scroll-event", lambda *args: self._scrolled(*args) or True)
        self.provider = Gtk.CssProvider()
        Gtk.StyleContext.add_provider_for_screen(screen, self.provider, Gtk.STYLE_PROVIDER_PRIORITY_USER)

        self.build()
        for signal in ("monitors-changed", "size-changed"):
            screen.connect(signal, lambda *_: self.after("rebuild", 200, self.rebuild))
        look.connect("notify::gtk-xft-dpi", lambda *_: self.after("rebuild", 200, self.rebuild))
        window.connect("notify::scale-factor", lambda *_: self.after("rebuild", 200, self.rebuild))
        self.settings.connect("changed", self._settings_changed)
        if self.glass:
            window.realize()
            self.input_region(cairo.Region())
            self.glass.attach(window.get_window(), *self.middle)
            window.show()
        self.render()
        if demo:
            GLib.timeout_add(300, self.show_demo)
        else:
            self.listen()

    # ---------------------------------------------------------- helpers --
    def on(self, key):
        return self.settings.get_boolean(key)

    def number(self, key):
        return self.settings.get_int(key)

    def px(self, n):
        return round(n * self.k)

    def after(self, name, ms, what):
        """One timer for each name: a new one replaces the old one."""
        self.cancel(name)

        def done():
            del self.timers[name]
            what()
            return False
        self.timers[name] = GLib.timeout_add(max(0, int(ms)), done)

    def cancel(self, name):
        if name in self.timers:
            GLib.source_remove(self.timers.pop(name))

    def _settings_changed(self, _settings, key):
        if key == "show-island" and not self.on(key) and not self.demo:
            Gtk.main_quit()
        else:
            self.after("rebuild", 60, self.rebuild)

    def rebuild(self):
        self.build()
        self.view = ""
        if self.activity == "notif":
            self.fill_note()
        elif self.activity:
            self.cancel("activity")
            self.activity = ""
        self.fill_privacy()
        self.players_changed()
        self.render()

    # ------------------------------------------------------------ views --
    def build(self):
        # GTK already doubles everything on a 200 % screen. In between (125 %, 150 %) only the text grows by
        # itself, so the rest is made to fit here.
        self.k = k = max(.5, min(3, self.look.get_property("gtk-xft-dpi") / 1024 / 96)) \
            if self.look.get_property("gtk-xft-dpi") > 0 else 1
        self.glassy = self.glass is not None and self.on("liquid-glass")
        Ink.use(self.desktop.dark or not self.glassy)
        colours = PILL if not self.glassy else DARK if Ink.dark else LIGHT
        names = "".join(f"@define-color {name} {colour};\n" for name, colour in colours.items())
        self.provider.load_from_data(
            (names + re.sub(r"(\d+)px", lambda m: f"{max(1, round(int(m[1]) * k))}px", CSS)).encode())
        for child in self.stage.get_children():
            self.stage.remove(child)
        self.views, self.opacity, self.zoom = {}, {}, {}
        h = max(16, self.number("pill-height"))
        add, text, icon, row, column = self._add, self._text, self._icon, self._row, self._column

        dot = self.number("idle-width") or h
        empty = Gtk.Box()
        empty.set_size_request(self.px(dot), self.px(h))
        add("idle", empty)

        self.art = self._picture(max(4, h - 8), 6)
        self.time = text("clock")
        self.bars = Bars(4, round(h * .55 * k), k)
        add("compact", row(14, self.art, self.time, self.bars, fill=self.time), h, 4, 10)

        self.art_big = self._picture(64, 14)
        self.app, self.title, self.artist = text("small"), text("title"), text("artist")
        self.bars_big = Bars(5, 24 * k, k)
        words = column(0, self.app, self.title, self.artist)
        self.elapsed, self.left = text("time"), text("time", align=1)
        self.track = Track(self.px(80), self.px(5))
        self.track.set_halign(Gtk.Align.FILL)
        self.back = self._button("control", lambda: self.tell("Previous"), icon("media-skip-backward", 20), "Previous")
        self.play = self._button("control", lambda: self.tell("PlayPause"), icon("media-playback-start", 28), "Play or pause")
        self.skip = self._button("control", lambda: self.tell("Next"), icon("media-skip-forward", 20), "Next")
        controls = row(26, self.back, self.play, self.skip)
        controls.set_halign(Gtk.Align.CENTER)
        add("expanded", column(12, row(14, self.art_big, words, self.bars_big, fill=words),
                               row(10, self.elapsed, self.track, self.left, fill=self.track), controls), 0, 20, 20, 16, 12)

        self.osd_icon, self.osd_percent = icon("audio-volume-high", 16), text("percent", align=1)
        self.osd_percent.set_size_request(self.px(38), -1)
        self.osd_track = Track(self.px(150), self.px(5))
        add("osd", row(12, self.osd_icon, self.osd_track, self.osd_percent), h + 8, 16, 16)

        self.status_icon, self.status_title, self.status_value = icon("dialog-information", 16), text("label"), text("label", align=1)
        space = Gtk.Box()
        space.set_size_request(self.px(28), -1)
        add("status", row(10, self.status_icon, self.status_title, space, self.status_value, fill=self.status_value), h + 8, 12, 16)

        self.charge_text, self.charge_percent = text("label"), text("percent", "green")
        add("charge", row(10, icon("battery-full-charging", 18, "green"), self.charge_text, self.charge_percent,
                          fill=self.charge_text), h + 8, 18, 18)

        self.mic_icon, self.camera_icon = icon("audio-input-microphone", h * .5, "orange"), icon("camera-web", h * .5, "green")
        add("privacy", row(8, self.mic_icon, self.camera_icon), h, 12, 12)

        self.note_app, self.note_title, self.note_body = text("small"), text("note-title", wrap=True), text("note-body", wrap=True)
        self.note_icon = self._picture(40, 0, "preferences-system-notifications-symbolic", 32)
        self.note_icon.set_valign(Gtk.Align.START)
        self.note_link_text = text()
        self.note_link = self._button("link", self._open_note_link, row(6, icon("web-browser", 12), self.note_link_text), "Open link")
        self.note_link.set_halign(Gtk.Align.START)
        self.note_link.set_margin_top(self.px(6))
        words = column(0, self.note_app, self.note_title, self.note_body, self.note_link)
        close = self._button("close", self.end_activity, icon("window-close", 12), "Close")
        close.set_valign(Gtk.Align.START)
        clear = self._button("action", self._clear_note, text(words="Clear"), "Clear")
        go = self._button("action main", self._go_to_app, text(words="Open"), "Open")
        self.note_buttons = Gtk.Box(spacing=self.px(8), homogeneous=True)
        self.note_buttons.pack_start(clear, True, True, 0)
        self.note_buttons.pack_start(go, True, True, 0)
        gap = self.number("notif-gap")
        add("notif", column(10, row(14, self.note_icon, words, close, fill=words), self.note_buttons),
            0, 18 + gap, 18 + gap, 14 + gap, 14 + gap)

        self.link_icon, self.link_kind, self.link_text = icon("web-browser", 22, "sky"), text("small"), text("label")
        self.link_buttons = Gtk.Box(spacing=self.px(6), valign=Gtk.Align.CENTER)
        words = column(0, self.link_kind, self.link_text)
        add("link", row(12, self.link_icon, words, self.link_buttons,
                        self._button("close", self.end_activity, icon("window-close", 12), "Close"), fill=words), 0, 18, 14, 12, 12)
        self.place()

    def _add(self, name, content, height=0, left=0, right=0, top=0, bottom=0):
        content.show_all()
        frame = Gtk.Box(margin_start=self.px(left), margin_end=self.px(right), margin_top=self.px(top),
                        margin_bottom=self.px(bottom), visible=True)
        frame.pack_start(content, True, True, 0)
        view = Gtk.Box()
        view.pack_start(frame, True, True, 0)
        view.height = self.px(height)
        self.stage.put(view, 0, 0)
        self.views[name], self.opacity[name], self.zoom[name] = view, Tween(0), Tween(1)

    def _text(self, *classes, words="", wrap=False, align=0):
        label = Gtk.Label(label=words, xalign=align, valign=Gtk.Align.CENTER, wrap=wrap,
                          wrap_mode=Pango.WrapMode.WORD_CHAR,
                          ellipsize=Pango.EllipsizeMode.NONE if wrap or words else Pango.EllipsizeMode.END)
        for name in classes:
            label.get_style_context().add_class(name)
        return label

    def _icon(self, name, size, colour=None):
        image = Gtk.Image(icon_name=name + "-symbolic", pixel_size=self.px(size), valign=Gtk.Align.CENTER)
        if colour:
            image.get_style_context().add_class(colour)
        return image

    def _picture(self, size, radius, fallback="audio-x-generic-symbolic", icon_size=None):
        return Picture(self.px(size), self.px(radius), fallback, self.px(icon_size or size * .5), self.themes)

    def _row(self, gap, *parts, fill=None, down=False):
        box = Gtk.Box(spacing=self.px(gap), valign=Gtk.Align.CENTER,
                      orientation=Gtk.Orientation.VERTICAL if down else Gtk.Orientation.HORIZONTAL)
        for part in parts:
            box.pack_start(part, part is fill, True, 0)
        return box

    def _column(self, gap, *parts):
        return self._row(gap, *parts, down=True)

    @staticmethod
    def _button(classes, run, content, name):
        button = Gtk.Button(can_focus=False, valign=Gtk.Align.CENTER)
        button.add(content)
        content.set_halign(Gtk.Align.CENTER)
        button.get_accessible().set_name(name)
        for one in classes.split():
            button.get_style_context().add_class(one)
        button.connect("clicked", lambda _b: run())
        return button

    def place(self):
        display = Gdk.Display.get_default()
        monitor = display.get_primary_monitor() or display.get_monitor(0)
        if monitor is None:
            return
        screen, free = monitor.get_geometry(), monitor.get_workarea()
        self.most = screen.width - self.px(24)
        self.area_w, self.area_h = min(screen.width, self.px(WIDTH)), min(screen.height - self.px(40), self.px(HEIGHT))
        if self.glass:      # the desktop puts it right under the bar: the gap is inside the window
            self.area_h = min(self.area_h, screen.height - self.px(150))
            self.top = self.px(self.number("top-gap"))
            self.middle = self.desktop.bar_middle() or (screen.x + screen.width // 2, screen.y + 32)
            self.window.set_size_request(self.area_w, self.area_h)
            return
        self.top = self.px(TOP)
        self.window.set_size_request(self.area_w, self.area_h)
        self.window.resize(self.area_w, self.area_h)
        y = max(screen.y, free.y) + self.px(self.number("top-gap"))
        self.window.move(screen.x + (screen.width - self.area_w) // 2, y - self.top)
        self.middle = (screen.x + screen.width // 2, y + 1)

    def fit(self, name):
        """As wide as its content needs, between the view's limits: (width, height)."""
        view = self.views[name]
        view.set_size_request(-1, -1)
        least, most = {"expanded": (240, self.number("expanded-width")), "notif": (220, self.number("notif-width")),
                       "link": (240, self.number("notif-width"))}.get(name, (0, WIDTH))
        small, natural = view.get_preferred_width()
        most = min(self.px(most), self.most, self.area_w)
        w = max(min(natural, most), min(self.px(least), most), small)
        view.set_size_request(w, view.height or -1)
        return w, min(view.height or view.get_preferred_height_for_width(w)[0], self.area_h - self.top - self.px(12))

    # ----------------------------------------------------- what to show --
    def wanted(self):
        if self.activity:
            return self.activity
        if self.player:
            return "expanded" if self.expanded else "compact"
        return "privacy" if self.mic or self.camera else "idle"

    def render(self):
        kind = self.wanted()
        hide = self.full or kind == "idle" and self.on("hide-when-idle") and self.demo != "idle"
        if kind in ("idle", "compact"):
            self._clock()
        if kind != self.view:
            self._switch(kind)
        w, h = self.fit(kind)
        self.stage.move(self.views[kind], (self.area_w - w) // 2, self.top)
        if self.shown == hide:
            self.shown = not hide
            self.fade.go(0 if hide else 1, 360 if hide else 120)
            if hide:
                self.over = False
            else:
                self.place()
                self.window.show()
        # hidden: it shrinks to a dot and fades out, and springs open again from there
        to = (2, 2) if hide else (w, h)
        if to != (self.to_w, self.to_h):
            self._morph(*to)
        region = cairo.Region() if hide else cairo.Region(cairo.RectangleInt((self.area_w - w) // 2, self.top, w, h))
        self.input_region(region)
        self._animate()
        self._beat()
        if kind == "expanded":
            self._progress()

    def input_region(self, region):
        """Only the pill takes the pointer."""
        if self.window.get_window():
            self.window.get_window().input_shape_combine_region(region, 0, 0)

    def _switch(self, kind):
        old, self.view = self.view, kind
        for name, view in self.views.items():
            if name not in (old, kind):
                view.hide()
        if old in self.views:
            self.opacity[old].go(0, 140)
            self.zoom[old].go(.9, 140)
        self.views[kind].show()
        wait = 110 if old in self.views else 0
        self.opacity[kind].go(1, 280, wait, 0)
        self.zoom[kind].go(1, 280, wait, .9)

    def _morph(self, w, h):
        self._move()
        self.from_w, self.from_h, self.to_w, self.to_h = self.w, self.h, w, h
        self.grows, self.moved_at = w * h > self.w * self.h, now()

    def _move(self):
        """Where the pill is now, on its spring. True while it moves."""
        length = self.number("spring-ms") if Tween.animated else 0
        t = (now() - self.moved_at) / length if length else 1
        if t >= 1:
            self.w, self.h, self.speed_w, self.speed_h = self.to_w, self.to_h, 0, 0
            self.start_w = self.start_h = 0
            return False
        if t <= .001:
            self.start_w, self.start_h = self.speed_w, self.speed_h
        self.w, self.speed_w = rules.spring(self.from_w, self.start_w, self.to_w, t, self.grows)
        self.h, self.speed_h = rules.spring(self.from_h, self.start_h, self.to_h, t, self.grows)
        return True

    start_w = start_h = 0

    def _animate(self):
        Tween.animated = not self.still and self.look.get_property("gtk-enable-animations")
        self.stage.queue_draw()
        if not self.tick and self.window.get_mapped():
            self.tick = self.window.add_tick_callback(self._frame)

    def _frame(self, *_):
        moving = self._move()
        tweens = [self.fade, self.kick, *self.opacity.values(), *self.zoom.values(), self.track.part, self.osd_track.part]
        busy = moving or any(t.busy for t in tweens)
        self.stage.queue_draw()
        if busy:
            return True
        self.tick = 0
        for name, view in self.views.items():
            if name != self.view:
                view.hide()
        if not self.shown and not self.glass:
            self.window.hide()
        return False

    def bounce(self):
        """A quick swell-and-settle, like the island reacting to something new."""
        self.kick.go(1.045, 110)
        self.after("kick", 110, lambda: (self.kick.go(1, 460, ease=ease_back), self._animate()))

    def _paint_body(self, cr, h):
        """The island of its own: dark, lighter at the top. Liquid glass is the desktop's."""
        shade = cairo.LinearGradient(0, 0, 0, h)
        shade.add_color_stop_rgba(0, .118, .118, .141, .94)
        shade.add_color_stop_rgba(1, .016, .016, .024, .97)
        cr.set_source(shade)
        cr.fill_preserve()
        glow = cairo.LinearGradient(0, 0, 0, self.px(22))
        glow.add_color_stop_rgba(0, 1, 1, 1, .09)
        glow.add_color_stop_rgba(1, 1, 1, 1, 0)
        cr.set_source(glow)
        cr.fill_preserve()

    def _draw(self, stage, cr):
        cr.set_operator(cairo.OPERATOR_SOURCE)
        cr.set_source_rgba(0, 0, 0, 0)
        cr.paint()
        cr.set_operator(cairo.OPERATOR_OVER)
        alpha = self.fade.value
        if alpha <= 0:
            if self.glass:
                self.glass.hide()
            return True
        w, h = max(2, round(self.w)), max(2, round(self.h))
        middle, radius = self.area_w / 2, min(h / 2, self.px(self.number("max-radius")))
        if self.glass:
            kick = self.kick.value
            gw, gh = round(w * kick), round(h * kick)
            self.glass.show(round(middle - gw / 2), max(0, round(self.top + (h - gh) / 2)), gw, gh, min(gh / 2, radius * kick),
                            Ink.dark, self.glassy, alpha)
        if alpha < 1:
            cr.push_group()
        cr.save()
        cr.translate(middle, self.top + h / 2)
        cr.scale(self.kick.value, self.kick.value)
        cr.translate(-w / 2, -h / 2)
        rounded(cr, 0, 0, w, h, radius)
        if not self.glassy:
            self._paint_body(cr, h)
        cr.clip()
        for name, view in self.views.items():
            seen = self.opacity[name].value
            if seen <= 0 or not view.get_visible():
                continue
            box, zoom = view.get_allocation(), self.zoom[name].value
            cr.save()
            cr.translate(w / 2, h / 2)
            cr.scale(zoom, zoom)
            cr.translate(-box.width / 2 - box.x, -box.height / 2 - box.y)
            if seen < 1:
                cr.push_group()
            stage.propagate_draw(view, cr)
            if seen < 1:
                cr.pop_group_to_source()
                cr.paint_with_alpha(seen)
            cr.restore()
        cr.reset_clip()
        if not self.glassy:
            rounded(cr, .5, .5, w - 1, h - 1, radius - .5)
            cr.set_source_rgba(1, 1, 1, .14)
            cr.set_line_width(1)
            cr.stroke()
        cr.restore()
        if alpha < 1:
            cr.pop_group_to_source()
            cr.paint_with_alpha(alpha)
        return True

    # ------------------------------------------------------- activities --
    def look_first(self, then):
        """Runs then() once it's known whether a fullscreen app is in front: the island stays away from those."""
        def found(full):
            if full != self.full:
                self.full = full
                if full and self.activity:      # a notification comes back afterwards
                    self.queue.set_aside()
                    self.cancel("activity")
                    self.activity, self.note_open = "", False
                self.render()
                if not full:
                    self.after("next", 400, self._next_note)
            then()
        if self.demo:
            then()
        else:
            self.desktop.fullscreen(*self.middle, found)

    def show_activity(self, kind, ms):
        if self.full:
            return
        if kind != "notif" and self.activity == "notif":
            self.queue.set_aside()          # shown again afterwards
        self.activity, self.held = kind, 0
        self.cancel("next")
        if self.demo:
            self.cancel("activity")
        else:
            self.after("activity", ms, self._expire)
        self.render()

    def _expire(self):
        # reading it: it stays while the pointer is on it, up to twelve seconds more
        if self.activity in ("notif", "link") and self.over and self.held < 15:
            self.held += 1
            self.after("activity", 800, self._expire)
        else:
            self.end_activity()

    def end_activity(self, pause=0):
        self.cancel("activity")
        if self.activity == "notif":
            self.queue.end()
        self.activity, self.note_open = "", False
        self.render()
        # a moment to fold away before the next waiting notification grows out
        self.after("next", pause or 1, self._next_note)

    # ------------------------------------------------------------ input --
    def _crossed(self, _window, event, over):
        if over and self.glass:
            self.desktop.remember_focus()
        if event.detail == Gdk.NotifyType.INFERIOR:
            return
        self.over = over
        self.after("hover", self.number("hover-expand-ms" if over else "hover-collapse-ms"), lambda: self.expand(over))

    def expand(self, on):
        on = on and self.player is not None
        if on != self.expanded:
            self.expanded = on
            self.render()

    def _clicked(self, window, event):
        if event.window != window.get_window():     # one of the buttons, which does its own thing
            return False
        if event.time == self.clicked_at:       # GTK brings a click on a Wayland window twice
            return True
        self.clicked_at = event.time
        left = event.button == 1
        if self.view == "compact" and left:
            self.expand(True)
        elif self.view in ("compact", "expanded") and event.button in (2, 3):
            self.tell("PlayPause")
        elif self.view == "expanded":
            if self.player:
                if not open_app(self.player.desktop, self.player.identity):
                    self.player.show()
            self.expand(False)
        elif self.view == "link":
            if self.main_action:
                open_link(self.main_action)
            self.end_activity()
        elif self.view == "notif":
            # a click opens the whole card with its buttons; a click on the open card goes to the app
            self._go_to_app() if left and self.note_open else self._open_note()
        elif self.view == "idle":
            open_app("cutefish-calendar")
        elif self.activity:
            self.end_activity()
        return True

    clicked_at = 0

    def _scrolled(self, _window, event):
        up, down = Gdk.ScrollDirection.UP, Gdk.ScrollDirection.DOWN
        if event.direction == Gdk.ScrollDirection.SMOOTH:
            self.scroll += event.get_scroll_deltas()[2]
        elif event.direction in (up, down):
            self.scroll = 1 if event.direction == down else -1
        if abs(self.scroll) < 1:
            return
        later, self.scroll = self.scroll > 0, 0
        if now() - self.scrolled_at < 400:      # one step for each flick
            return
        self.scrolled_at = now()
        if self.activity == "notif" and self.queue.waiting:
            self.end_activity()
        elif self.player and not self.activity:
            self.tell("Next" if later else "Previous")

    # ------------------------------------------------- what comes in ----
    def listen(self):
        bus = Gio.bus_get_sync(Gio.BusType.SESSION, None)
        self.players = sources.Players(bus, self.players_changed)
        self.notes = sources.Notifications(bus, self.note_added, self.note_closed)
        self.sound = sources.Sound(self.volume_changed, self.mic_changed)
        self.brightness = sources.Brightness(
            lambda level: self.on("suppress-gnome-osd") and self.show_osd("display-brightness", level))
        self.charger = sources.Charger(self.plugged_in)
        # A program that runs isn't told about a new screen scale through Xwayland: only a new one gets it right
        bus.signal_subscribe("org.cutefish.DisplayConfig", "org.cutefish.DisplayConfig1", "StateChanged", None, None,
                             Gio.DBusSignalFlags.NONE, lambda *_: self.after("restart", 700, self._restart))
        started = now()
        # Wayland tells only the window in use what is copied; X11 programs hear it all
        self.x11 = Gdk.Display.open(os.environ.get("DISPLAY", "")) if self.glass else Gdk.Display.get_default()
        if self.x11 is None:
            sources.log("copied text", "no X11 display")
        clipboard = Gtk.Clipboard.get_for_display(self.x11 or Gdk.Display.get_default(), Gdk.SELECTION_CLIPBOARD)
        # what was copied before the island started is old news
        clipboard.connect("owner-change", lambda c, _e: now() - started > 1500 and self._copied(c))
        GLib.timeout_add_seconds(1, self._second)
        GLib.timeout_add_seconds(3, self._look_for_camera)

    def _restart(self):
        self.again = True
        Gtk.main_quit()

    again = False

    def _second(self):
        if self.shown or self.full:
            self.look_first(lambda: None)
        if self.view == "expanded":
            self._progress()
        elif self.view == "compact" and self.time.get_text() != self._time():
            self.render()
        return True

    def _look_for_camera(self):
        if not pathlib.Path(__file__).exists():     # uninstalled
            Gtk.main_quit()
            return False
        def found(on):
            if on != self.camera:
                self.camera = on
                self.fill_privacy()
                self.look_first(self.render)
        if self.on("privacy-indicators") and any(pathlib.Path("/dev").glob("video*")):
            sources.camera_in_use(found)
        elif self.camera:
            found(False)
        return True

    def mic_changed(self):
        self.mic = self.sound.mic and self.on("privacy-indicators")
        self.fill_privacy()
        self.look_first(self.render)

    def fill_privacy(self):
        self.mic_icon.set_visible(self.mic)
        self.camera_icon.set_visible(self.camera)

    @staticmethod
    def _time():
        twelve = any(mark in locale.nl_langinfo(locale.T_FMT) for mark in ("%r", "%p", "%I", "%l"))
        return time.strftime("%-I:%M" if twelve else "%-H:%M")

    def _clock(self):
        self.time.set_text(self._time())

    def show_osd(self, icon, level):
        self.osd_icon.set_from_icon_name(icon + "-symbolic", Gtk.IconSize.MENU)
        self.osd_percent.set_text(f"{round(level * 100)}%")
        self.osd_track.part.go(min(1, level), 120 if self.view == "osd" else 0)
        self.look_first(lambda: self.show_activity("osd", self.number("osd-ms")))

    def volume_changed(self, level, muted):
        if self.on("suppress-gnome-osd"):
            level = 0 if muted else level
            self.show_osd("audio-volume-" + ("muted" if level <= 0 else "low" if level <= 1 / 3 else
                                             "medium" if level <= 2 / 3 else "high"), level)

    def plugged_in(self, percent, full):
        if self.on("show-charging"):
            self.charge_text.set_text("Fully charged" if full else "Charging")
            self.charge_percent.set_text(f"{percent}%")
            self.look_first(lambda: self.show_activity("charge", self.number("charge-ms")))

    def dnd_changed(self, on):
        self.show_status("notifications-disabled" if on else "preferences-system-notifications",
                         "Do Not Disturb", "On" if on else "Off", VIOLET if on else GREY)

    def show_status(self, icon, title, value, colour):
        if self.activity == "notif":        # a notification on screen keeps its turn
            return
        self.status_icon.set_from_icon_name(icon + "-symbolic", Gtk.IconSize.MENU)
        self.status_title.set_text(title)
        self.status_value.set_markup(f'<span foreground="{colour}">{GLib.markup_escape_text(value)}</span>')
        self.look_first(lambda: self.show_activity("status", 2600))

    # ---------------------------------------------------- notifications --
    def note_added(self, note):
        if not self.on("suppress-gnome-banners") or note.urgency == rules.LOW and not self.on("notif-show-low-urgency"):
            return
        if note.urgency < rules.CRITICAL and self.on("notif-respect-dnd") and self.desktop.dnd:
            return
        if self.on("notif-respect-app-settings"):
            self.desktop.popups_off(note, lambda off: off or self.look_first(lambda: self.take_note(note)))
        else:
            self.look_first(lambda: self.take_note(note))

    def take_note(self, note):
        known = self.queue.update(note)
        if self.full:
            if not known:
                self.queue.hold(note)       # shown once the fullscreen app is gone
            return
        if known == "current" and self.activity == "notif":
            self.fill_note()
            self.show_activity("notif", self.queue.show_for(self.number("notif-ms")))
            return
        if known:
            return
        came = self.queue.arrive(note, now())
        if came == "waits":
            self.note_app.set_text(self.queue.heading())
            self.render()
            self.after("activity", self.queue.shown_at + rules.NoteQueue.MIN_READ - now(), self.end_activity)
        else:
            self._present(came == "replaces" and self.view == "notif")

    def note_closed(self, number):
        if self.queue.remove(number) and self.activity == "notif":
            self.end_activity()

    def _next_note(self):
        if not self.activity and not self.full and self.queue.next(now()):
            self._present(False)

    def _present(self, replacing):
        self.note_open = False
        self.fill_note()
        if replacing:
            self.opacity["notif"].go(1, 240, 0, .15)
            self.bounce()
        self.show_activity("notif", self.queue.show_for(self.number("notif-ms")))

    def fill_note(self):
        note = self.queue.current
        if not note:
            return
        self.note_icon.show_icons(note.icon, note.badge)
        self.note_app.set_text(self.queue.heading())
        for label, words, most in ((self.note_title, note.title, 200), (self.note_body, note.body, 1500 if self.note_open else 400)):
            label.set_text(words if len(words) <= most else words[:most].rstrip() + "…")
            label.set_visible(bool(words))
        self.note_link.set_visible(note.link is not None)
        link = rules.pretty(note.link) if note.link else ""
        self.note_link_text.set_text(link if len(link) <= 36 else link[:35] + "…")
        self.note_buttons.set_visible(self.note_open)

    def _open_note(self):
        if self.queue.current:
            self.note_open = True
            self.fill_note()
            self.bounce()
            self.show_activity("notif", 9000)

    def _open_note_link(self):
        if self.queue.current and self.queue.current.link:
            open_link(self.queue.current.link)
        self.end_activity()

    def _clear_note(self):
        note = self.queue.current
        if note and not note.live and not self.demo:
            self.notes.close(note.id)
        self.end_activity(650)

    def _go_to_app(self):
        note = self.queue.current
        if note and not self.demo:
            open_app(note.desktop, note.app)
            if not note.live:
                self.notes.close(note.id)
        self.end_activity(650)

    # -------------------------------------------------------- copy & go --
    def _copied(self, clipboard):
        def targets(_clipboard, atoms, *_):
            names = {atom.name() for atom in atoms or ()}
            # password managers mark what they copy: say nothing at all about it
            if "x-kde-passwordManagerHint" not in names and names & {"UTF8_STRING", "STRING", "text/plain",
                                                                     "text/plain;charset=utf-8"}:
                clipboard.request_text(lambda _c, text: text and self.look_first(lambda: self.show_copied(text)))
        if self.on("copied-links"):
            clipboard.request_targets(targets)

    def show_copied(self, text):
        text = text.strip()
        if self.full or text == self.copied and now() - self.copied_at < 1500:
            return
        self.copied, self.copied_at = text, now()
        copied = rules.look(text)
        if not copied:
            return
        actions = [(label, uri) for label, uri in copied.actions if uri.startswith("http") or self.demo
                   or Gio.AppInfo.get_default_for_uri_scheme(uri.partition(":")[0])]
        self.link_icon.set_from_icon_name({"link": "web-browser", "email": "mail-unread", "phone": "call-start",
                                           "secret": "dialog-password", "text": "edit-copy"}[copied.kind] + "-symbolic",
                                          Gtk.IconSize.MENU)
        self.link_kind.set_text(copied.heading)
        self.link_text.set_text(copied.shown)
        for old in self.link_buttons.get_children():
            self.link_buttons.remove(old)
        for i, (label, uri) in enumerate(actions):
            button = self._button("action main" if i == 0 else "action",
                                  lambda uri=uri: (open_link(uri), self.end_activity()), self._text(words=label), label)
            self.link_buttons.pack_start(button, False, True, 0)
            button.show_all()
        self.main_action = actions[0][1] if actions else None
        self.show_activity("link", self.number("link-ms"))

    # ------------------------------------------------------------ music --
    def players_changed(self):
        if not self.demo:
            self.player = self.players.best(self.on("hide-videos"), self.settings.get_string("media-players"))
        player = self.player
        if not player:
            self.expanded = False
            self.cover = None
        else:
            self.app.set_text(player.identity.upper())
            self.title.set_text(player.title)
            self.artist.set_text(player.artist)
            self.artist.set_visible(bool(player.artist))
            self.play.get_child().set_from_icon_name(
                f"media-playback-{'pause' if player.playing else 'start'}-symbolic", Gtk.IconSize.MENU)
            self.back.set_sensitive(player.can_previous)
            self.skip.set_sensitive(player.can_next)
            for label in (self.elapsed, self.left):
                label.set_size_request(self.px(60 if player.length >= 3600 else 44), -1)
            if self.cover is None or self.cover[0] != player.art:
                self.cover = (player.art, None)
                self._show_cover()
                sources.load_art(player.art, 256, lambda picture, art=player.art: self._cover_came(art, picture))
            else:
                self._show_cover()
        self.look_first(self.render)

    def _cover_came(self, art, picture):
        if self.cover and self.cover[0] == art and picture:
            self.cover = (art, picture)
            self._show_cover()
            self._animate()

    def _show_cover(self):
        picture, colour = self.cover[1], Ink.rgb
        if picture:
            small = picture.scale_simple(16, 16, GdkPixbuf.InterpType.BILINEAR)
            n, stride, data = small.get_n_channels(), small.get_rowstride(), small.get_pixels()
            colour = rules.accent(b"".join(data[y * stride:y * stride + 16 * n] for y in range(16)), n)
            if not Ink.dark:
                colour = tuple(c * .6 for c in colour)
        for art in (self.art, self.art_big):
            art.show_icons(picture)
        self.bars.colour = self.bars_big.colour = self.track.colour = colour

    def tell(self, what):
        if self.player and not self.demo:
            self.player.tell(what)

    def _progress(self):
        def at(seconds):
            if not self.player:
                return
            length = self.player.length
            seconds = max(0, min(seconds, length) if length else seconds)
            self.elapsed.set_text(rules.clock(seconds))
            self.left.set_text("-" + rules.clock(length - seconds) if length else "")
            self.track.part.go(seconds / length if length else 0, 250)
            self._animate()
        self.player.position(at)

    def _beat(self):
        """The equalizer's rhythm, only while it can be seen."""
        playing = bool(self.player and self.player.playing and self.shown and self.view in ("compact", "expanded"))
        bars = self.bars_big if self.view == "expanded" else self.bars
        if not playing:
            if self.beating:
                GLib.source_remove(self.beating)
                self.beating = 0
            self.bars.beat(False)
            self.bars_big.beat(False)
            return
        if self.beating:
            return
        bars.beat(True)
        self.beats = 0

        def step():
            bars = self.bars_big if self.view == "expanded" else self.bars
            self.beats += 1
            if self.beats % 8 == 0:
                bars.beat(True)
            elif Tween.animated:
                bars.queue_draw()
            return True
        self.beating = GLib.timeout_add(40, step)

    # -------------------------------------------------- made-up content --
    def show_demo(self):
        view = self.demo
        if view in ("compact", "expanded"):
            class Made:
                identity, desktop, title, artist = "Spotify", "", "Clair de Lune", "Claude Debussy"
                playing, can_previous, can_next, length, art = True, True, True, 301, ""

                @staticmethod
                def position(done):
                    done(83)
            self.player, self.expanded = Made, view == "expanded"
            cover = cairo.ImageSurface(cairo.FORMAT_RGB24, 256, 256)
            cr = cairo.Context(cover)
            paint = cairo.LinearGradient(0, 0, 0, 256)
            paint.add_color_stop_rgb(0, .48, .18, .97)
            paint.add_color_stop_rgb(1, .97, .5, .18)
            cr.set_source(paint)
            cr.paint()
            self.cover = ("", Gdk.pixbuf_get_from_surface(cover, 0, 0, 256, 256))
            self.players_changed()
        elif view in ("osd", "brightness"):
            self.show_osd(*(("audio-volume-medium", .62) if view == "osd" else ("display-brightness", .4)))
        elif view == "charge":
            self.charge_text.set_text("Charging")
            self.charge_percent.set_text("74%")
            self.show_activity("charge", 0)
        elif view == "status":
            self.dnd_changed(True)
        elif view == "privacy":
            self.mic = self.camera = True
            self.fill_privacy()
            self.render()
        elif view in ("link", "email", "phone", "text", "secret"):
            self.show_copied({"link": "https://github.com/GNOME/gtk", "email": "asha@example.com", "phone": "+91 98765 43210",
                              "text": "meeting notes from Tuesday", "secret": "Tr0ub4dor3xyz"}[view])
        elif view in ("notif", "notif-open"):
            self.take_note(rules.Note(1, "Messages", "Asha", "Are we still on for lunch? The place near the station has a "
                                      "table at one, and here is the menu: https://example.com/menu"))
            if view == "notif-open":
                self._open_note()
        elif view == "call":
            self.take_note(rules.Note(2, "Phone", "Mom", "Incoming call"))
        return False


# ----------------------------------------------------------------- running --
def tell_running(bus):
    """Asks an island that runs to stop. False when there was none."""
    try:
        bus.call_sync(NAME, PATH, NAME, "Quit", None, None, Gio.DBusCallFlags.NO_AUTO_START, 3000, None)
        return True
    except GLib.Error:
        return False


def main():
    GLib.set_prgname(NAME)
    locale.setlocale(locale.LC_ALL, "")
    args = sys.argv[1:]
    if "--demo" in args:
        view = args[args.index("--demo") + 1] if args[-1] != "--demo" else ""
        if view not in VIEWS.split():
            sys.exit(f"--demo needs one of: {VIEWS}")
        Island(view, "--still" in args)
        Gtk.main()
        return
    bus = Gio.bus_get_sync(Gio.BusType.SESSION, None)
    if "--quit" in args:
        tell_running(bus)
        return
    if "GNOME" in os.environ.get("XDG_CURRENT_DESKTOP", "").split(":"):
        sys.exit("In GNOME the island is an extension: open Custom Island from the app menu")
    if not settings().get_boolean("show-island"):
        return
    if "--replace" in args and tell_running(bus):
        time.sleep(.3)
    # ALLOW_REPLACEMENT isn't given: a second one leaves the first alone
    reply = bus.call_sync(*sources.BUS, sources.BUS[0], "RequestName", GLib.Variant("(su)", [NAME, 4]), None,
                          Gio.DBusCallFlags.NONE, -1, None).unpack()[0]
    if reply != 1:
        return

    def control(_bus, _sender, _path, _interface, _method, _args, call):
        call.return_value(None)
        GLib.idle_add(Gtk.main_quit)
    # which version runs: the app starts it anew after an update
    version = (HERE.parent / "VERSION").read_text().strip() if (HERE.parent / "VERSION").exists() else ""
    bus.register_object(PATH, Gio.DBusNodeInfo.new_for_xml(CONTROL).interfaces[0], control,
                        lambda *_: GLib.Variant("s", version), None)
    island = Island()
    Gtk.main()
    island.sound.stop()
    if island.again:
        bus.set_exit_on_close(False)
        bus.close_sync(None)        # gives the name free for the next one
        os.execv("/usr/bin/python3", ["/usr/bin/python3", "-I", __file__])


if __name__ == "__main__":
    main()
