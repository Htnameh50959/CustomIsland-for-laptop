#!/usr/bin/env bash
# Photographs the settings pages, inside xvfb-run and dbus-run-session (see .github/workflows/linux.yml): prefs.sh <folder for the pictures>
cd "$(dirname "$0")/.." || exit 1; out=$1; mkdir -p "$out"
python3 tests/prefs.py . /tmp/prefs; cp -r schemas /tmp/prefs-schemas; glib-compile-schemas /tmp/prefs-schemas
export GSK_RENDERER=cairo GSETTINGS_SCHEMA_DIR=/tmp/prefs-schemas GSETTINGS_BACKEND=memory
shot() { name=$1; shift; gjs -m /tmp/prefs/prefs.js "$@" & p=$!; sleep 4; import -window root $out/prefs-$name.png; convert $out/prefs-$name.png -trim +repage $out/prefs-$name.png; kill $p; wait $p 2>/dev/null; }
for s in dark light; do for i in 0 1 2; do shot $s-$i $i $s 760; shot $s-$i-tall $i $s 1500; done; done
shot search 0 dark 760 search; shot combo 0 dark 760 combo; shot reset 2 dark 760 reset; shot entry 0 dark 1500 entry
# (the last command above ends with the code of the window that was closed)
for f in "$out"/prefs-*.png; do [ "$(identify -format %w "$f")" -ge 600 ] || { echo "FAIL  no settings window in $f"; exit 1; }; done
[ "$(ls "$out"/prefs-*.png | wc -l)" = 16 ]
