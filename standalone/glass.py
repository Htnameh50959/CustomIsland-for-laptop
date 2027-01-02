"""Gleam OS's liquid glass behind the island, drawn by the desktop itself (Cutefish's compositor).

The desktop offers it to any native window through two Wayland protocols of its own, which GTK doesn't know:
cutefish_surface_blur_v1 (the glass) and cutefish_window_hints_v1 (stays on top, where it opens, its outline).
So they are described here and spoken through libwayland directly. What is sent takes effect with the next frame
GTK draws, so the glass moves together with what is on it."""
import ctypes
import struct
from ctypes import POINTER, Structure, Union, c_char_p, c_int, c_int32, c_size_t, c_uint32, c_void_p

ABOVE_DOCK = 2
TOP, BOTTOM = 1, 2


class Interface(Structure):
    pass


class Message(Structure):
    _fields_ = [("name", c_char_p), ("signature", c_char_p), ("types", POINTER(c_void_p))]


Interface._fields_ = [("name", c_char_p), ("version", c_int), ("method_count", c_int), ("methods", POINTER(Message)),
                      ("event_count", c_int), ("events", POINTER(Message))]


class Array(Structure):
    _fields_ = [("size", c_size_t), ("alloc", c_size_t), ("data", c_void_p)]


class Argument(Union):
    _fields_ = [("i", c_int32), ("u", c_uint32), ("f", c_int32), ("s", c_char_p), ("o", c_void_p), ("a", c_void_p)]


def describe(name, requests, events=()):
    """A protocol's requests and events in order, each as (name, signature)."""
    nothing = (c_void_p * 16)()

    def table(messages):
        return (Message * max(1, len(messages)))(*(Message(n.encode(), s.encode(), nothing) for n, s in messages))
    made = Interface(name.encode(), 1, len(requests), table(requests), len(events), table(events))
    made.keep = nothing
    return made


# The order is the protocol. Only what Gleam OS 1.2.4 and later has.
BLUR = [("destroy", ""), ("set", "oiiiii"), ("unset", "o"), ("set_glass", "o"), ("unset_glass", "o"),
        ("set_glass_material", "offfffff"), ("set_glass_lighting", "offffff"), ("set_glass_tint", "offff"),
        ("set_shape", "oa"), ("unset_shape", "o"), ("set_glass_saturation", "of"), ("set_glass_rim", "of")]
HINTS = [("destroy", ""), ("set_skip_taskbar", "ou"), ("set_always_on_top", "ou"), ("set_resize_anchor", "ou"),
         ("set_server_resize", "ou"), ("set_restore_id", "os"), ("set_restore_size", "oii"),
         ("set_placement_anchor", "oiiiiuu"), ("unset_placement_anchor", "o"), ("set_body_shape", "oa"),
         ("unset_body_shape", "o"), ("set_shadow", "ou"), ("set_opacity", "of"), ("hide_application", "o"),
         ("set_fullscreen_bars", "oiu"), ("set_level", "ou")]
HINT_EVENTS = [("interactive_resize", "ou"), ("work_area", "siiiiu"), ("fullscreen_reveal", "oiu")]


def pill(x, y, w, h, r):
    """A rounded rectangle as the protocol's list of numbers: 0 x y moves, 1 x y a line, 2 a curve, 3 closes."""
    k = r * .44772
    right, bottom = x + w, y + h

    def point(*numbers):
        return [round(n * 256) for n in numbers]
    return [0, *point(x + r, y), 1, *point(right - r, y), 2, *point(right - k, y, right, y + k, right, y + r),
            1, *point(right, bottom - r), 2, *point(right, bottom - k, right - k, bottom, right - r, bottom),
            1, *point(x + r, bottom), 2, *point(x + k, bottom, x, bottom - k, x, bottom - r),
            1, *point(x, y + r), 2, *point(x, y + k, x + k, y, x + r, y), 3]


def material(dark, side, strength=1.0):
    """The glass of Cutefish's Control Center, with a lip that fits this height:
    (blur, bevel, depth, ior, profile, displacement, chroma), (r, g, b, alpha), saturation, rim"""
    bevel = max(1, min(14, side / 2))
    tint = (.17, .17, .19, .6 * strength) if dark else (1, 1, 1, .6 * strength)
    return (4.0, bevel, 16 * bevel / 14, 1.7, 2.5, min(36, .9 * side), .03), tint, 2.0, 1.0


def pointer(thing):
    """The C object in a PyGObject."""
    return c_void_p.from_address(id(thing) + object.__basicsize__).value


class Glass:
    """The island's window as Cutefish sees it. Raises OSError on a desktop without the glass."""

    def __init__(self, display):
        self.way, self.gdk = ctypes.CDLL("libwayland-client.so.0"), ctypes.CDLL("libgdk-3.so.0")
        way = self.way
        for name, result, args in (
                ("wl_proxy_marshal_array_flags", c_void_p, [c_void_p, c_uint32, c_void_p, c_uint32, c_uint32, c_void_p]),
                ("wl_proxy_add_listener", c_int, [c_void_p, c_void_p, c_void_p]),
                ("wl_proxy_create_wrapper", c_void_p, [c_void_p]), ("wl_proxy_wrapper_destroy", None, [c_void_p]),
                ("wl_proxy_set_queue", None, [c_void_p, c_void_p]), ("wl_proxy_destroy", None, [c_void_p]),
                ("wl_display_create_queue", c_void_p, [c_void_p]),
                ("wl_display_roundtrip_queue", c_int, [c_void_p, c_void_p])):
            function = getattr(way, name)
            function.restype, function.argtypes = result, args
        for name in ("gdk_wayland_display_get_wl_display", "gdk_wayland_window_get_wl_surface"):
            function = getattr(self.gdk, name)
            function.restype, function.argtypes = c_void_p, [c_void_p]
        if type(display).__name__ != "GdkWaylandDisplay":
            raise OSError("not a Wayland display")
        self.blur = self.hints = self.surface = None
        self.kinds = {b"cutefish_surface_blur_v1": describe("cutefish_surface_blur_v1", BLUR),
                      b"cutefish_window_hints_v1": describe("cutefish_window_hints_v1", HINTS, HINT_EVENTS)}
        self._bind(self.gdk.gdk_wayland_display_get_wl_display(pointer(display)))
        if not self.blur or not self.hints:
            raise OSError("this desktop has no glass")

    def _bind(self, display):
        """Asks for the two protocols, on a queue of its own so GTK's events stay GTK's."""
        way, found = self.way, {}
        queue = way.wl_display_create_queue(display)
        wrapper = way.wl_proxy_create_wrapper(display)
        way.wl_proxy_set_queue(wrapper, queue)
        kind = Interface.in_dll(way, "wl_registry_interface")
        registry = way.wl_proxy_marshal_array_flags(wrapper, 1, ctypes.addressof(kind), 1, 0, (Argument * 1)())
        way.wl_proxy_wrapper_destroy(wrapper)
        added = ctypes.CFUNCTYPE(None, c_void_p, c_void_p, c_uint32, c_char_p, c_uint32)(
            lambda _d, _r, number, name, _version: found.__setitem__(name, number))
        removed = ctypes.CFUNCTYPE(None, c_void_p, c_void_p, c_uint32)(lambda *_: None)
        listener = (c_void_p * 2)(ctypes.cast(added, c_void_p), ctypes.cast(removed, c_void_p))
        way.wl_proxy_add_listener(registry, listener, None)
        way.wl_display_roundtrip_queue(display, queue)
        made = {}
        for name, kind in self.kinds.items():
            if name in found:
                args = (Argument * 4)(Argument(u=found[name]), Argument(s=name), Argument(u=1), Argument())
                made[name] = way.wl_proxy_marshal_array_flags(registry, 0, ctypes.addressof(kind), 1, 0, args)
                way.wl_proxy_set_queue(made[name], None)
        way.wl_proxy_destroy(registry)
        self.blur, self.hints = (made.get(name) for name in self.kinds)

    def _send(self, proxy, requests, name, *values):
        number = next(i for i, request in enumerate(requests) if request[0] == name)
        args, keep = (Argument * (len(values) + 1))(Argument(o=self.surface)), []
        for i, (kind, value) in enumerate(zip(requests[number][1][1:], values), 1):
            if kind == "f":
                args[i].f = round(value * 256)
            elif kind == "a":
                data = ctypes.create_string_buffer(struct.pack(f"={len(value)}i", *value), len(value) * 4)
                array = Array(len(value) * 4, len(value) * 4, ctypes.addressof(data))
                keep += [data, array]
                args[i].a = ctypes.addressof(array)
            else:
                setattr(args[i], kind, value)
        self.way.wl_proxy_marshal_array_flags(proxy, number, None, 1, 0, args)

    def attach(self, window, x, y):
        """Before the window is first shown: above the bar and windows, not in the dock, its top centre at x, y
        (or the nearest place below the bar)."""
        self.surface = self.gdk.gdk_wayland_window_get_wl_surface(pointer(window))
        if not self.surface:
            raise OSError("the window has no surface")
        self._send(self.hints, HINTS, "set_skip_taskbar", 1)
        self._send(self.hints, HINTS, "set_level", ABOVE_DOCK)
        self._send(self.hints, HINTS, "set_placement_anchor", x, y, 0, 0, BOTTOM, BOTTOM)
        self._send(self.hints, HINTS, "set_body_shape", pill(0, 0, 1, 1, 0))
        self._send(self.hints, HINTS, "set_shadow", 0)
        self.shown = None

    def show(self, x, y, w, h, radius, dark, glass=True, strength=1.0):
        """The pill is here in this frame. Without glass only its shadow is the desktop's."""
        now = (x, y, w, h, radius, dark, glass, round(strength, 2))
        if now == self.shown:
            return
        if self.shown is None:
            self._send(self.hints, HINTS, "set_shadow", 1)
        self.shown = now
        self._send(self.hints, HINTS, "set_body_shape", pill(x, y, w, h, radius))
        if not glass:
            self._send(self.blur, BLUR, "unset")
            return
        lens, tint, saturation, rim = material(dark, min(w, h), strength)
        self._send(self.blur, BLUR, "set", x, y, w, h, round(radius))
        self._send(self.blur, BLUR, "set_glass")
        self._send(self.blur, BLUR, "set_glass_material", *lens)
        self._send(self.blur, BLUR, "set_glass_tint", *tint)
        self._send(self.blur, BLUR, "set_glass_saturation", saturation)
        self._send(self.blur, BLUR, "set_glass_rim", rim * strength)

    def hide(self):
        if self.shown is not None:
            self.shown = None
            self._send(self.blur, BLUR, "unset")
            self._send(self.hints, HINTS, "set_shadow", 0)
