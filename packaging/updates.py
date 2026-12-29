#!/usr/bin/python3 -I
"""New versions of this package from its GitHub releases, for the app's update row (updaterow.js).

    updates.py REPO PACKAGE check       prints {"version": …, "notes": …} or {}
    updates.py REPO PACKAGE install     downloads the newest, checks it, asks for the password, installs it

Nothing about this computer is sent. install-update.sh checks the file again, as root.
"""
import hashlib
import json
import os
import re
import subprocess
import sys
import tempfile
import urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
MAX_SIZE = 100 * 1024 * 1024


def number(version):
    return tuple(int(part) for part in version.split("."))


def pick(releases, version, repo, package):
    """The newest Linux release after ``version``: {version, url, sha256, notes}, or None."""
    best = None
    for release in releases if isinstance(releases, list) else []:
        tag = re.fullmatch(r"linux-v(\d+(?:\.\d+)*)", str(release.get("tag_name")))
        if not tag or release.get("draft") or number(tag[1]) <= number(best["version"] if best else version):
            continue
        for asset in release.get("assets") or []:
            url, digest = str(asset.get("browser_download_url")), str(asset.get("digest"))
            if (asset.get("name") == f"{package}_{tag[1]}_all.deb"
                    and url.startswith(f"https://github.com/{repo}/releases/download/")
                    and re.fullmatch(r"sha256:[0-9a-f]{64}", digest)):
                best = {"version": tag[1], "url": url, "sha256": digest[len("sha256:"):],
                        "notes": plain(str(release.get("body") or ""))}
    return best


def plain(notes):
    """Release notes without the install instructions and Markdown's marks."""
    text = re.split(r"^#+ *Install", notes, maxsplit=1, flags=re.M)[0]
    text = re.sub(r"\*\*|`|^#+ *", "", text, flags=re.M)
    return re.sub(r"^[-*] ", "• ", text, flags=re.M).strip()


def fetch(url):
    return urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": "updates"}), timeout=20)


def current():
    with open(os.path.join(HERE, "VERSION"), encoding="utf-8") as f:
        return f.read().strip()


def check(repo, package):
    with fetch(f"https://api.github.com/repos/{repo}/releases?per_page=100") as response:
        return pick(json.load(response), current(), repo, package)


def download(update, folder):
    """The update's file, checked. ValueError when it isn't what GitHub announced."""
    digest, size = hashlib.sha256(), 0
    path = os.path.join(folder, "update.deb")
    with open(path, "wb") as out, fetch(update["url"]) as response:
        while block := response.read(1 << 16):
            size += len(block)
            if size > MAX_SIZE:
                raise ValueError("the download is too large")
            digest.update(block)
            out.write(block)
    if digest.hexdigest() != update["sha256"]:
        raise ValueError("the download is damaged. Try again")
    return path


def install(repo, package):
    update = check(repo, package)
    if not update:
        raise ValueError("there is no newer version")
    with tempfile.TemporaryDirectory() as folder:
        path = download(update, folder)
        result = subprocess.run(["pkexec", "bash", os.path.join(HERE, "install-update.sh"), path,
                                 update["sha256"], package], capture_output=True, text=True, check=False)
    if result.returncode in (126, 127):
        raise ValueError("cancelled")
    if result.returncode:
        lines = (result.stderr or result.stdout).strip().splitlines()
        raise ValueError(lines[-1] if lines else f"error {result.returncode}")


def main():
    repo, package, what = sys.argv[1:]
    try:
        if what == "install":
            install(repo, package)
        else:
            found = check(repo, package)
            print(json.dumps({k: found[k] for k in ("version", "notes")} if found else {}))
    except (OSError, ValueError) as error:
        sys.exit(str(error))


if __name__ == "__main__":
    main()
