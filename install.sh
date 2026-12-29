#!/usr/bin/env bash
# Copies the extension into GNOME Shell's extensions folder, turns it on, and puts
# its app (settings, on/off, uninstall) in the app menu. ./uninstall.sh removes it all.
set -e
cd "$(dirname "$0")"
UUID="custom-island@hemanth"
APP_ID="io.github.Htnameh50959.CustomIsland"
DATA="${XDG_DATA_HOME:-$HOME/.local/share}"
DEST="$DATA/gnome-shell/extensions/$UUID"
mkdir -p "$DEST/schemas" "$DEST/app" "$DATA/applications" "$DATA/icons/hicolor/scalable/apps"
cp extension.js island.js keys.js motion.js mpris.js privacy.js prefs.js settingsui.js app.js updaterow.js \
   metadata.json stylesheet.css uninstall.sh "$DEST"/
cp app/custom-island.sh app/no-gnome.py "$DEST/app/"
cp schemas/*.gschema.xml "$DEST/schemas/"
glib-compile-schemas "$DEST/schemas"

# The app in the menu
cp app/icon.svg "$DATA/icons/hicolor/scalable/apps/$APP_ID.svg"
start="${DEST//%/%%}/app/custom-island.sh"
cat > "$DATA/applications/$APP_ID.desktop" <<EOF
[Desktop Entry]
Type=Application
Name=Custom Island
Comment=Settings for the island in the top bar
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

if ! command -v gnome-shell >/dev/null; then
    echo
    echo "The island itself WON'T SHOW yet: it is part of GNOME's top bar, and GNOME isn't installed here."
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
