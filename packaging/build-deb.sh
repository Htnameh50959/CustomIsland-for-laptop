#!/usr/bin/env bash
# Builds custom-island_VERSION_all.deb (Ubuntu 24.04, Mint 22, Debian 13 and newer). No sudo needed.
#   packaging/build-deb.sh [OUTPUT_FOLDER]      default: dist/
set -euo pipefail
umask 022
VERSION=1.2.0
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
SRC="$(dirname "$HERE")"
OUT="${1:-$SRC/dist}"; mkdir -p "$OUT"
ROOT="$(mktemp -d)"; trap 'rm -rf "$ROOT"' EXIT
chmod 755 "$ROOT"
UUID=custom-island@hemanth
APP_ID=io.github.Htnameh50959.CustomIsland
EXT="$ROOT/usr/share/gnome-shell/extensions/$UUID"

install -D -m 644 -t "$EXT" "$SRC"/{extension,island,keys,motion,mpris,privacy,prefs,settingsui,app,updaterow}.js \
    "$SRC"/{metadata.json,stylesheet.css}
install -D -m 644 -t "$EXT/app" "$SRC/app/no-gnome.py"
install -m 755 "$SRC/app/custom-island.sh" "$EXT/app/"
install -D -m 644 -t "$EXT/standalone" "$SRC"/standalone/{glass,rules,sources}.py
install -m 755 "$SRC/standalone/island.py" "$EXT/standalone/"
install -m 755 "$HERE"/{uninstall.sh,extension-on.py,updates.py,install-update.sh} "$EXT/"
install -D -m 644 -t "$EXT/schemas" "$SRC"/schemas/*.gschema.xml
glib-compile-schemas --strict "$EXT/schemas"
install -D -m 644 "$SRC/app/icon.svg" "$ROOT/usr/share/icons/hicolor/scalable/apps/$APP_ID.svg"
install -D -m 644 -t "$ROOT/usr/share/doc/custom-island" "$SRC/README.md"
install -m 644 "$SRC/LICENSE" "$ROOT/usr/share/doc/custom-island/copyright"

# The app compares this with what GNOME runs, to say when to log out after an update
python3 -I - "$EXT/metadata.json" "$VERSION" <<'PY'
import json, pathlib, sys
file = pathlib.Path(sys.argv[1])
file.write_text(json.dumps(json.loads(file.read_text()) | {"version-name": sys.argv[2]}, indent=2) + "\n")
PY
echo "$VERSION" >"$EXT/VERSION"

# The app's texts name install.sh, which a package doesn't have. Stops the build if they change.
python3 -I - "$EXT" <<'PY'
import pathlib, sys
root = pathlib.Path(sys.argv[1])
for name, old, new, count in [
    ("app.js", "Install GNOME, run install.sh again, then", "Install GNOME, then", 1),
    ("app.js", "To have it back, run install.sh again.", "To have it back, install the package again.", 1),
    ("app/no-gnome.py", ", run install.sh again, then log out", ", then log out", 1),
    ("app/no-gnome.py", "To have it back, run install.sh again.", "To have it back, install the package again.", 1),
]:
    text = (root / name).read_text()
    assert text.count(old) == count, f"{name}: {old!r} found {text.count(old)} times"
    (root / name).write_text(text.replace(old, new))
PY

mkdir -p "$ROOT/usr/bin" "$ROOT/usr/share/applications" "$ROOT/etc/xdg/autostart" "$ROOT/DEBIAN"
cat >"$ROOT/usr/bin/custom-island" <<EOF
#!/bin/sh
/usr/share/gnome-shell/extensions/$UUID/extension-on.py $UUID custom-island || true
exec bash /usr/share/gnome-shell/extensions/$UUID/app/custom-island.sh "\$@"
EOF
chmod 755 "$ROOT/usr/bin/custom-island"
cat >"$ROOT/usr/share/applications/$APP_ID.desktop" <<EOF
[Desktop Entry]
Type=Application
Name=Custom Island
Comment=Settings for the island at the top of the screen
Exec=/usr/bin/custom-island
Icon=$APP_ID
Terminal=false
Categories=Settings;DesktopSettings;
Keywords=island;notification;music;volume;settings;uninstall;
StartupNotify=true
EOF
cat >"$ROOT/etc/xdg/autostart/custom-island-extension.desktop" <<EOF
[Desktop Entry]
Type=Application
Name=Custom Island extension
Comment=Turns the island on, once
Exec=/usr/share/gnome-shell/extensions/$UUID/extension-on.py $UUID custom-island
TryExec=/usr/share/gnome-shell/extensions/$UUID/extension-on.py
OnlyShowIn=GNOME;
NoDisplay=true
EOF
# Gleam OS (Cutefish) has no GNOME extensions: there the island is a program of its own
cat >"$ROOT/etc/xdg/autostart/custom-island-standalone.desktop" <<EOF
[Desktop Entry]
Type=Application
Name=Custom Island
Comment=The island at the top of the screen
Exec=/usr/bin/python3 -I /usr/share/gnome-shell/extensions/$UUID/standalone/island.py
TryExec=/usr/share/gnome-shell/extensions/$UUID/standalone/island.py
Icon=$APP_ID
OnlyShowIn=Cutefish;
NoDisplay=true
EOF
printf '/etc/xdg/autostart/custom-island-%s.desktop\n' extension standalone >"$ROOT/DEBIAN/conffiles"
cat >"$ROOT/DEBIAN/control" <<EOF
Package: custom-island
Version: $VERSION
Architecture: all
Maintainer: Htnameh50959 <Htnameh50959@users.noreply.github.com>
Installed-Size: $(du -sk --exclude=DEBIAN "$ROOT" | cut -f1)
Section: gnome
Priority: optional
Homepage: https://github.com/Htnameh50959/CustomIsland-for-laptop
Depends: gjs, python3, python3-gi, python3-gi-cairo, gir1.2-gtk-3.0, gir1.2-gtk-4.0, gir1.2-adw-1, libglib2.0-bin, pulseaudio-utils
Recommends: pkexec, adwaita-icon-theme
Suggests: gnome-shell (>= 46), gnome-session
Description: Dynamic Island for GNOME and Gleam OS
 Music, notifications, volume, charging and copied text pop out of a small
 pill at the top of the screen. Comes with an app for its settings.
 .
 The island shows in a GNOME session (GNOME 46, 47 or 48) and on Gleam OS's
 own desktop, Cutefish.
EOF
dpkg-deb --root-owner-group -Zxz --build "$ROOT" "$OUT/custom-island_${VERSION}_all.deb"
