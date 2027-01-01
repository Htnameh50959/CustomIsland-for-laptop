#!/usr/bin/env bash
# Custom Island installed as a package: the app's Uninstall button. Asks for your password.
#   uninstall.sh [--keep-settings]      (sudo apt remove custom-island works too; it keeps your settings)
set -uo pipefail
UUID="custom-island@hemanth"
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

# All in a function: bash has then read the whole file before the package deletes it.
main() {
    local keep=0 schemas out
    [[ "${1:-}" != --keep-settings ]] || keep=1
    schemas="$(mktemp -d)" || return 1
    cp "$HERE"/schemas/* "$schemas/"      # settings can only be reset while their schema is there
    if ! out="$(pkexec /usr/bin/env DEBIAN_FRONTEND=noninteractive apt-get remove -y custom-island 2>&1)"; then
        printf '%s\n' "$out" | tail -n 5
        rm -rf "$schemas"
        return 1
    fi
    # Gleam OS: stop the island that runs
    gdbus call --session --timeout 3 -d io.github.Htnameh50959.CustomIsland.Island \
        -o /io/github/Htnameh50959/CustomIsland/Island -m io.github.Htnameh50959.CustomIsland.Island.Quit >/dev/null 2>&1
    # Off GNOME's lists. The marker goes too, so a later install turns the island on again.
    /usr/bin/python3 -I - "$UUID" <<'PY'
import sys
from gi.repository import Gio
if Gio.SettingsSchemaSource.get_default().lookup("org.gnome.shell", True):
    shell = Gio.Settings.new("org.gnome.shell")
    for key in "enabled-extensions", "disabled-extensions":
        names = shell.get_strv(key)
        if sys.argv[1] in names:
            shell.set_strv(key, [n for n in names if n != sys.argv[1]])
    Gio.Settings.sync()
PY
    rm -f "${XDG_STATE_HOME:-$HOME/.local/state}/custom-island/extension-on"
    ((keep)) || gsettings --schemadir "$schemas" reset-recursively org.gnome.shell.extensions.custom-island
    rm -rf "$schemas" "${XDG_CACHE_HOME:-$HOME/.cache}/custom-island"
    echo "Custom Island is removed."
    return 0
}
main "$@"; exit
