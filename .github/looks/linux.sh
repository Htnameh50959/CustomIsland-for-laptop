#!/usr/bin/env bash
# Inside xvfb-run + dbus-run-session: photographs prefs.js. Usage: linux.sh <repo>
export GSK_RENDERER=cairo GSETTINGS_SCHEMA_DIR=$1/schemas GSETTINGS_BACKEND=memory; mkdir -p /tmp/linux
shot() { name=$1; shift; gjs -m /tmp/prefs/prefs.js "$@" & p=$!; sleep 4; import -window root /tmp/linux/prefs-$name.png; convert /tmp/linux/prefs-$name.png -trim +repage /tmp/linux/prefs-$name.png; kill $p; wait $p 2>/dev/null; }
for s in dark light; do for i in 0 1 2; do shot $s-$i $i $s 760; shot $s-$i-tall $i $s 1500; done; done
shot search 0 dark 760 search; shot combo 0 dark 760 combo; shot reset 2 dark 760 reset; shot entry 0 dark 1500 entry
