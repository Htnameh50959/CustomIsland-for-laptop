#!/usr/bin/env bash
# Removes the island, its app in the menu and its settings. Safe to run again.
#   ./uninstall.sh                  removes everything
#   ./uninstall.sh --keep-settings  leaves your settings for a later install
set -uo pipefail

UUID="custom-island@hemanth"
APP_ID="io.github.Htnameh50959.CustomIsland"
SCHEMA="org.gnome.shell.extensions.custom-island"
DATA="${XDG_DATA_HOME:-$HOME/.local/share}"
DEST="$DATA/gnome-shell/extensions/$UUID"

# All in a function: bash has then read the whole file before it deletes itself.
main() {
    local keep=0
    case "${1:-}" in
        "") ;;
        --keep-settings) keep=1 ;;
        -h|--help) sed -n '2,4p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//'; return 0 ;;
        *) echo "Unknown option: $1 (only --keep-settings)" >&2; return 2 ;;
    esac

    # Gleam OS: stop the island that runs
    gdbus call --session --timeout 3 -d io.github.Htnameh50959.CustomIsland.Island \
        -o /io/github/Htnameh50959/CustomIsland/Island -m io.github.Htnameh50959.CustomIsland.Island.Quit >/dev/null 2>&1
    # While its files are still there, so a running GNOME takes the island down properly
    gnome-extensions disable "$UUID" 2>/dev/null
    # ...and off GNOME's lists, also when GNOME isn't running
    python3 - "$UUID" 2>/dev/null <<'PY'
import ast, subprocess, sys
for key in "enabled-extensions", "disabled-extensions":
    get = ["gsettings", "get", "org.gnome.shell", key]
    names = ast.literal_eval(subprocess.check_output(get, text=True).replace("@as ", "").strip())
    if sys.argv[1] in names:
        subprocess.check_call(["gsettings", "set", "org.gnome.shell", key, str([n for n in names if n != sys.argv[1]])])
PY
    # The settings can only be reset while their schema is there
    if ((!keep)) && [[ -e "$DEST/schemas/gschemas.compiled" ]]; then
        gsettings --schemadir "$DEST/schemas" reset-recursively "$SCHEMA" ||
            echo "Couldn't reset the settings; going on." >&2
    fi

    rm -rf "$DEST" "${XDG_CACHE_HOME:-$HOME/.cache}/custom-island" || return 1
    rm -f "${XDG_CONFIG_HOME:-$HOME/.config}/autostart/custom-island-standalone.desktop"
    rm -f "$DATA/applications/$APP_ID.desktop" "$DATA/icons/hicolor/scalable/apps/$APP_ID.svg" || return 1
    update-desktop-database "$DATA/applications" 2>/dev/null
    echo "Custom Island is removed."
    return 0
}
main "$@"; exit
