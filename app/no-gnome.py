"""The Custom Island window for a desktop without GNOME's libraries: says why there is no island, and uninstalls.
Uses GTK 3, which other desktops usually have."""
import pathlib
import subprocess

import gi
gi.require_version("Gtk", "3.0")
from gi.repository import GLib, Gtk

ROOT = pathlib.Path(__file__).resolve().parent.parent
GLib.set_prgname("io.github.Htnameh50959.CustomIsland")

TEXT = """The island is part of GNOME's top bar, so it can't appear on this desktop.

To use it, install GNOME with the command below (Debian and Ubuntu based systems), run install.sh again, then log out and choose GNOME at the login screen."""
COMMAND = "sudo apt install gnome-shell gnome-session"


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
title.set_markup("<span size='x-large' weight='bold'>Custom Island needs GNOME</span>")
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
