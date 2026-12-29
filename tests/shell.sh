#!/usr/bin/env bash
# Tests the extension in a GNOME Shell of its own, without a screen, and photographs every view.
# Made for a throw-away machine (.github/workflows/linux.yml): it installs into the account it runs in.
#   tests/shell.sh <folder for the pictures> [folder with another version of the extension]
[ -n "$CI" ] || { echo "This changes the GNOME settings of the account it runs in, so it only runs on a test machine (CI=1)."; exit 1; }
cd "$(dirname "$0")" || exit 1
export ISLAND_TESTS=$PWD ISLAND_OUT=$1 ; mkdir -p "$1"; ISLAND_OUT=$(cd "$1" && pwd)
convert -size 300x300 gradient:'#7b2ff7-#f77f2f' "$ISLAND_OUT/cover.png"
( cd "${2:-..}" && bash install.sh ) || exit 1
cp -r island-test@test ~/.local/share/gnome-shell/extensions/
export XDG_RUNTIME_DIR=/tmp/island-run LIBGL_ALWAYS_SOFTWARE=1; mkdir -p -m 700 $XDG_RUNTIME_DIR; rm -f "$ISLAND_OUT/result.txt"
cat > /tmp/island-session.sh <<'S'
gsettings set org.gnome.shell enabled-extensions "['custom-island@hemanth','island-test@test']"
gsettings set org.gnome.shell disable-user-extensions false
gsettings set org.gnome.shell welcome-dialog-last-shown-version 99
gsettings set org.gnome.desktop.interface font-name 'Cantarell 11'
gnome-shell --headless --wayland --no-x11 --virtual-monitor 1280x800 & p=$!
for _ in $(seq 240); do [ -f "$ISLAND_OUT/result.txt" ] && break; sleep 1; done
sleep 1; kill $p
S
dbus-run-session bash /tmp/island-session.sh > "$ISLAND_OUT/shell.log" 2>&1
cat "$ISLAND_OUT/result.txt" || tail -40 "$ISLAND_OUT/shell.log"
echo; echo "The shell's own complaints about the island:"
if grep -aE "custom-island|island\.js|JS ERROR|already disposed" "$ISLAND_OUT/shell.log" | grep -av "ISLAND " | sort | uniq -c | head -30 | grep .; then echo "FAIL  complaints"; exit 1; fi
grep -q "all passed" "$ISLAND_OUT/result.txt"
