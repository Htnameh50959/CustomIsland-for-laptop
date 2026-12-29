#!/usr/bin/env bash
# Opens the Custom Island app. Without GNOME's libraries (gjs, libadwaita) a small window says what is missing.
here="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
if gjs -c 'imports.gi.versions.Gtk = "4.0"; imports.gi.versions.Adw = "1"; imports.gi.Adw.AlertDialog.name;' 2>/dev/null; then
    exec gjs -m "$here/app.js" "$@"
fi
exec /usr/bin/python3 "$here/app/no-gnome.py"
