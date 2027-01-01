"""The Custom Island window for a desktop without GNOME's libraries: says why there is no island, and uninstalls.
Uses GTK 3, which other desktops usually have."""
import os
import pathlib
import subprocess

import gi
gi.require_version("Gtk", "3.0")
from gi.repository import Gio, GLib, Gtk

ROOT = pathlib.Path(__file__).resolve().parent.parent
GLib.set_prgname("io.github.Htnameh50959.CustomIsland")

TEXT = """The island is part of GNOME's top bar, so it can't appear on this desktop.

To use it, install GNOME with the command below (Debian and Ubuntu based systems), run install.sh again, then log out and choose GNOME at the login screen."""
TITLE = "Custom Island needs GNOME"
COMMAND = "sudo apt install gnome-shell gnome-session"


def on_cutefish():      # Gleam OS: standalone/island.py
    desktops = os.environ.get("XDG_CURRENT_DESKTOP", "").split(":")
    if "Cutefish" in desktops or "GNOME" in desktops:
        return "Cutefish" in desktops
    try:
        return Gio.bus_get_sync(Gio.BusType.SESSION, None).call_sync(
            "org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "NameHasOwner",
            GLib.Variant("(s)", ["org.cutefish.Services"]), None, Gio.DBusCallFlags.NONE, 1000, None).unpack()[0]
    except GLib.Error:
        return False


if on_cutefish():
    TITLE = "Something is missing"
    TEXT = "The settings need a few libraries that aren't installed. Install them with this command, then open this again."
    COMMAND = "sudo apt install gjs gir1.2-gtk-4.0 gir1.2-adw-1 python3-gi-cairo pulseaudio-utils"


def message(parent, kind, buttons, title, body):
    box = Gtk.MessageDialog(transient_for=parent, modal=True, message_type=kind, buttons=buttons, text=title)
    box.format_secondary_text(body)
    answer = box.run()
    box.destroy()
    return answer


def uninstall(_button, window):
    if message(window, Gtk.MessageType.QUESTION, Gtk.ButtonsType.OK_CANCEL, "Uninstall Custom Island?",
               "The island, this app and its settings are removed from this computer.") != Gtk.ResponseType.OK:
        return
    done = subprocess.run(["bash", str(ROOT / "uninstall.sh")], stdout=subprocess.PIPE,
                          stderr=subprocess.STDOUT, text=True)
    if done.returncode:
        message(window, Gtk.MessageType.ERROR, Gtk.ButtonsType.OK, "Couldn't uninstall", done.stdout)
        return
    message(window, Gtk.MessageType.INFO, Gtk.ButtonsType.CLOSE, "Custom Island is removed",
            "To have it back, run install.sh again.")
    window.destroy()


window = Gtk.Window(title="Custom Island", default_width=460, border_width=24, resizable=False)
window.connect("destroy", Gtk.main_quit)
box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=16)
title = Gtk.Label(xalign=0)
title.set_markup(f"<span size='x-large' weight='bold'>{TITLE}</span>")
command = Gtk.Entry(text=COMMAND, editable=False)
remove = Gtk.Button(label="Uninstall…", halign=Gtk.Align.END)
remove.get_style_context().add_class("destructive-action")
remove.connect("clicked", uninstall, window)
for part in (title, Gtk.Label(label=TEXT, wrap=True, xalign=0, max_width_chars=52), command, remove):
    box.add(part)
window.add(box)
window.show_all()
remove.grab_focus()
Gtk.main()
