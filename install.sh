#!/usr/bin/env bash
# Copies the extension into GNOME Shell's extensions folder, turns it on, and puts
# its app (settings, on/off, uninstall) in the app menu. ./uninstall.sh removes it all.
set -e
cd "$(dirname "$0")"
UUID="custom-island@hemanth"
APP_ID="io.github.Htnameh50959.CustomIsland"
DATA="${XDG_DATA_HOME:-$HOME/.local/share}"
DEST="$DATA/gnome-shell/extensions/$UUID"
mkdir -p "$DEST/schemas" "$DEST/app" "$DEST/standalone" "$DATA/applications" "$DATA/icons/hicolor/scalable/apps"
cp extension.js island.js keys.js motion.js mpris.js privacy.js prefs.js settingsui.js app.js updaterow.js \
   metadata.json stylesheet.css uninstall.sh "$DEST"/
cp app/custom-island.sh app/no-gnome.py "$DEST/app/"
cp standalone/*.py "$DEST/standalone/"
cp schemas/*.gschema.xml "$DEST/schemas/"
glib-compile-schemas "$DEST/schemas"

# The app in the menu
cp app/icon.svg "$DATA/icons/hicolor/scalable/apps/$APP_ID.svg"
start="${DEST//%/%%}/app/custom-island.sh"
cat > "$DATA/applications/$APP_ID.desktop" <<EOF
[Desktop Entry]
Type=Application
Name=Custom Island
Comment=Settings for the island at the top of the screen
Exec=bash "$start"
Icon=$APP_ID
Terminal=false
Categories=Settings;DesktopSettings;
Keywords=island;notification;music;volume;settings;uninstall;
StartupNotify=true
EOF
update-desktop-database "$DATA/applications" 2>/dev/null || true
echo "Installed to $DEST"
echo "Custom Island is in your app menu: settings, on/off and uninstall."

# Gleam OS (Cutefish) has no GNOME extensions: there the island is a program of its own
on_cutefish() {
    case ":${XDG_CURRENT_DESKTOP:-}:" in *:Cutefish:*) return 0 ;; *:GNOME:*) return 1 ;; esac
    [[ "$(gdbus call --session --timeout 3 -d org.freedesktop.DBus -o /org/freedesktop/DBus \
    -m org.freedesktop.DBus.NameHasOwner org.cutefish.Services 2>/dev/null)" == *true* ]]
}
if on_cutefish; then
    autostart="${XDG_CONFIG_HOME:-$HOME/.config}/autostart"
    mkdir -p "$autostart"
    cat > "$autostart/custom-island-standalone.desktop" <<EOF
[Desktop Entry]
Type=Application
Name=Custom Island
Comment=The island at the top of the screen
Exec=/usr/bin/python3 -I "${DEST//%/%%}/standalone/island.py"
Icon=$APP_ID
OnlyShowIn=Cutefish;
NoDisplay=true
EOF
    if ! /usr/bin/python3 -I -c 'import cairo, gi; gi.require_foreign("cairo"); gi.require_version("Gtk", "3.0")' 2>/dev/null ||
       ! command -v pactl >/dev/null || ! command -v gjs >/dev/null; then
        echo
        echo "Some parts are missing. Install them, then run this again:"
        echo "  sudo apt install python3-gi-cairo gir1.2-gtk-3.0 pulseaudio-utils gjs gir1.2-gtk-4.0 gir1.2-adw-1"
        exit 1
    fi
    setsid /usr/bin/python3 -I "$DEST/standalone/island.py" --replace >/dev/null 2>&1 </dev/null &
    echo "The island is running, and starts by itself when you log in. Copy a link to see it."
    exit 0
fi

if ! command -v gnome-shell >/dev/null; then
    echo
    echo "The island itself WON'T SHOW yet: here it is part of GNOME's top bar, and GNOME isn't installed here."
    echo "Install it (Debian, Ubuntu: sudo apt install gnome-shell gnome-session), run this again,"
    echo "then log out and choose GNOME at the login screen."
    exit 0
fi
# GNOME only finds new extensions at login, so then put it on the list directly
gnome-extensions enable "$UUID" 2>/dev/null || python3 - "$UUID" <<'PY' || echo "Couldn't turn the extension on: do it in the Custom Island app after logging in again."
import ast, subprocess, sys
def names(key):
    get = ["gsettings", "get", "org.gnome.shell", key]
    return ast.literal_eval(subprocess.check_output(get, text=True).replace("@as ", "").strip())
def put(key, value):
    subprocess.check_call(["gsettings", "set", "org.gnome.shell", key, str(value)])
me, on, off = sys.argv[1], names("enabled-extensions"), names("disabled-extensions")
if me in off:
    put("disabled-extensions", [n for n in off if n != me])
if me not in on:
    put("enabled-extensions", on + [me])
PY
if [[ "${XDG_CURRENT_DESKTOP:-}" == *GNOME* ]]; then
    echo "Log out and back in (Wayland) or press Alt+F2, type r, Enter (X11) to load changes."
else
    echo "The island shows only in GNOME: log out and choose GNOME at the login screen."
fi
