#!/usr/bin/env bash
# Installs an update of a package. The app runs it (updates.py), as root:
#   install-update.sh FILE.deb SHA256 PACKAGE
set -euo pipefail

# All in a function: bash has then read the whole file before the update replaces it.
main() {
    [[ $EUID -eq 0 && $# -eq 3 ]] || { echo "The app runs this itself" >&2; exit 1; }
    local dir new old
    dir="$(mktemp -d)"
    trap "rm -rf '$dir'" EXIT
    chmod 755 "$dir"                        # apt reads it as its own user
    # A copy nobody else can change between checking and installing
    install -m 644 "$1" "$dir/update.deb"
    sha256sum --status -c <<<"$2  $dir/update.deb" || { echo "The download is damaged" >&2; exit 1; }
    [[ "$(dpkg-deb -f "$dir/update.deb" Package)" == "$3" ]] || { echo "This isn't $3" >&2; exit 1; }
    new="$(dpkg-deb -f "$dir/update.deb" Version)"
    old="$(dpkg-query -W -f='${Version}' "$3")"
    dpkg --compare-versions "$new" gt "$old" || { echo "$old is installed already" >&2; exit 1; }
    DEBIAN_FRONTEND=noninteractive apt-get -o DPkg::Lock::Timeout=120 install -y "$dir/update.deb"
}
main "$@"; exit
