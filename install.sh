#!/usr/bin/env bash
# Copy the extension into GNOME Shell's extensions folder and enable it.
set -e
cd "$(dirname "$0")"
UUID="custom-island@hemanth"
DEST="$HOME/.local/share/gnome-shell/extensions/$UUID"
mkdir -p "$DEST/schemas"
cp extension.js island.js keys.js motion.js mpris.js privacy.js prefs.js metadata.json stylesheet.css "$DEST"/
cp schemas/*.gschema.xml "$DEST/schemas/"
glib-compile-schemas "$DEST/schemas"
# GNOME only finds new extensions at login, so then put it on the list directly
gnome-extensions enable "$UUID" 2>/dev/null || python3 - "$UUID" <<'PY' || echo "Couldn't turn the extension on: do it in the Extensions app after logging in again."
import ast, subprocess, sys
get = ["gsettings", "get", "org.gnome.shell", "enabled-extensions"]
on = ast.literal_eval(subprocess.check_output(get, text=True).replace("@as ", "").strip())
if sys.argv[1] not in on:
    subprocess.check_call(["gsettings", "set", "org.gnome.shell", "enabled-extensions", str(on + [sys.argv[1]])])
PY
echo "Installed to $DEST"
echo "Log out and back in (Wayland) or press Alt+F2, type r, Enter (X11) to load changes."
