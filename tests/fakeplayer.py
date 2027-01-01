"""A music player on the session bus for tests: fakeplayer.py [NAME]. Prints what it's told to do."""
import sys

from gi.repository import Gio, GLib

name = sys.argv[1] if len(sys.argv) > 1 else "testplayer"
XML = """<node><interface name='org.mpris.MediaPlayer2'><method name='Raise'/>
<property name='Identity' type='s' access='read'/><property name='DesktopEntry' type='s' access='read'/></interface>
<interface name='org.mpris.MediaPlayer2.Player'><method name='PlayPause'/><method name='Next'/><method name='Previous'/>
<property name='PlaybackStatus' type='s' access='read'/><property name='Metadata' type='a{sv}' access='read'/>
<property name='Position' type='x' access='read'/></interface></node>"""
state = {"playing": True, "track": 1}
bus = Gio.bus_get_sync(Gio.BusType.SESSION, None)


def props():
    return {"Identity": GLib.Variant("s", name.title()), "DesktopEntry": GLib.Variant("s", ""),
            "PlaybackStatus": GLib.Variant("s", "Playing" if state["playing"] else "Paused"),
            "Position": GLib.Variant("x", 83_000_000),
            "Metadata": GLib.Variant("a{sv}", {"xesam:title": GLib.Variant("s", f"Track {state['track']}"),
                                               "xesam:artist": GLib.Variant("as", ["The Testers"]),
                                               "mpris:length": GLib.Variant("x", 301_000_000)})}


def called(_bus, _sender, _path, _interface, method, _args, call):
    print(method, flush=True)
    if method == "PlayPause":
        state["playing"] = not state["playing"]
    state["track"] += {"Next": 1, "Previous": -1}.get(method, 0)
    call.return_value(None)
    now = {k: v for k, v in props().items() if k in ("PlaybackStatus", "Metadata")}
    bus.emit_signal(None, "/org/mpris/MediaPlayer2", "org.freedesktop.DBus.Properties", "PropertiesChanged",
                    GLib.Variant("(sa{sv}as)", ["org.mpris.MediaPlayer2.Player", now, []]))


for interface in Gio.DBusNodeInfo.new_for_xml(XML).interfaces:
    bus.register_object("/org/mpris/MediaPlayer2", interface, called, lambda *a: props()[a[4]], None)
Gio.bus_own_name_on_connection(bus, f"org.mpris.MediaPlayer2.{name}", Gio.BusNameOwnerFlags.NONE, None, None)
GLib.MainLoop().run()
