# Custom Island

## [⬇ Download for Windows: Island-Setup.exe](https://github.com/Htnameh50959/CustomIsland-for-laptop/releases/download/windows-v1.1.1/Island-Setup.exe)

For Windows 10 and 11. Open it to install Island as an app. [More about the Windows version](windows/README.md). From [What it does](#what-it-does) on, this page is about the Linux version.

A Dynamic-Island-style pill at the top of the screen, for GNOME and Gleam OS. Music, notifications, volume, charging and things you copy pop out of it, then it shrinks back out of the way.

Works on GNOME Shell 46, 47 and 48 (Ubuntu 24.04 and newer, Fedora 40 and newer), and on Gleam OS's own desktop, Cutefish ([what is different there](#on-gleam-os)).


## Setup

| | Linux | Windows | Phone |
|---|---|---|---|
| Needs | GNOME 46, 47 or 48, or Gleam OS | Windows 10 (2004) or 11, 64-bit | a separate app: [Island for Android](https://github.com/Htnameh50959/IslandApp) |
| Download | [.deb package](https://github.com/Htnameh50959/CustomIsland-for-laptop/releases/download/linux-v1.2.0/custom-island_1.2.0_all.deb) | [Island-Setup.exe](https://github.com/Htnameh50959/CustomIsland-for-laptop/releases/download/windows-v1.1.1/Island-Setup.exe) | |

### Linux (Ubuntu 24.04, Mint 22, Debian 13, Gleam OS and newer)

1. Download **[custom-island_1.2.0_all.deb](https://github.com/Htnameh50959/CustomIsland-for-laptop/releases/download/linux-v1.2.0/custom-island_1.2.0_all.deb)**.
2. Open a terminal in the folder it's in and run:

   ```sh
   sudo apt install ./custom-island_1.2.0_all.deb
   ```
3. Log out and back in. GNOME loads new extensions only at login. On Gleam OS you can skip this.
4. Open **Custom Island** from the app menu to turn it on or off and change its settings.

* **Update:** click **Update** in the Custom Island app, or install the newer .deb.
* **Remove:** `sudo apt remove custom-island`
* **Fedora and others with GNOME:** use [`install.sh`](#other-ways-to-install-on-linux) instead of the package.
* **KDE, Cinnamon, Xfce:** the island can't appear there: it is made for GNOME and for Gleam OS's Cutefish desktop.

### Windows

1. Download **[Island-Setup.exe](https://github.com/Htnameh50959/CustomIsland-for-laptop/releases/download/windows-v1.1.1/Island-Setup.exe)** and open it. It needs no administrator rights.
2. If Windows shows "Windows protected your PC", click **More info → Run anyway**. The program has no paid signature.
3. For notifications, open its settings from the icon next to the clock, turn on **Settings → Notifications → Notification access**, then restart Island.

* **Update:** open a newer Island-Setup.exe. Your settings stay.
* **Remove:** Windows **Settings → Apps**.

[What is different on Windows](windows/README.md)

## What it does

| Feature | What it does |
|---|---|
| Music playback | Album art and equalizer for any MPRIS player (Spotify, browser, VLC…). Hover for the full player; scroll to change track. |
| Timer & stopwatch | Clock / timer notifications stay as a live activity until they finish. |
| Navigation | Maps / navigation notifications stay until the route ends. |
| Call status | Phone / call notifications stay on the island while the call is active. |
| Notifications | Show the sender's picture with the app's icon on its corner. Click to expand (Clear, Open and the app's own buttons), click again to open the app; right-click for the controls. Notifications that arrive together wait their turn ("· 2 MORE"); scroll over the island to skip to the next. Turn on **Stop GNOME banners** so they pop up only in the Island; they still stay in the notification list under the clock, and clearing one in the Island clears it there too. |
| Questions with buttons | An urgent notification with buttons (PhoneLink's "wants to send you a file") opens at once and stays until you answer, close it or its app takes it back: over other cards, in Do Not Disturb, in front of a fullscreen app, and again after unlocking. Super+N takes the keyboard to its buttons. On the lock screen itself GNOME doesn't run the island. |
| File transfers | Transfers an app reports to the island (today only PhoneLink on Windows does), with a thin blue line while something else is showing. Hover for size, speed and time left. |
| Copy & Go | Recognises copied links, emails and phone numbers and offers **Open**, **Write**, **Call / Message / New contact**, or **Search / Translate**. Text that looks like a password is shown as dots, with no Search button; passwords copied from a password manager get no card at all. |
| Smart suggestions | Action buttons for whatever you just copied. |
| Volume / brightness | Replaces GNOME's OSD pop-up. |
| Charging | Shows "Charging" and the battery level. |

Every pop-out has a **✕** button to close it.

### Where it sits

Pick in **Settings → Look → Position**:

| Position | What it does |
|---|---|
| Float below the top bar | A floating pill centred under the bar. It hides when there's nothing to show. |
| Next to the date and time | Inside the top bar, left or right of the clock (your choice, with adjustable spacing). |
| In place of the date and time | Inside the top bar, covering the clock. Click it to open the calendar. |

With GNOME's **Reduce animation** on, the island changes without moving.

Size, roundness, animation speed, hover delays, how long each pop-out stays, Do Not Disturb behaviour and more are all in the settings window.

## On Gleam OS

Gleam OS runs its own desktop, Cutefish, which has no GNOME extensions. There the island is a small program of its own (`standalone/`) that starts when you log in. It has the same views and the same settings app, and is made of the desktop's own liquid glass: what is behind it bends and blurs through it, and it is light or dark with the desktop. **Liquid glass** in the settings turns that off, for the dark island of the other systems; where the desktop has no such glass, the island is dark too. What is different:

* It always floats below the top bar: Cutefish doesn't let other programs into its bar.
* Cutefish keeps showing its own notification and volume pop-ups too. You can turn the notification pop-ups off for each app in Cutefish's **Settings → Notifications** ("Notification Center only"). The island still shows them, unless you turn on **Respect per-app settings** in its settings.
* Notification cards have **Clear**, **Open** and a button for a link, but not the app's own buttons: only the desktop can press those.
* Where the desktop has no liquid glass, windows that are set to stay on top cover the island.
* There are no hotspot messages and no clipboard sync with PhoneLink.

## Other ways to install on Linux

**One file for Windows and Linux:** [Install-CustomIsland.cmd](https://github.com/Htnameh50959/CustomIsland-for-laptop/releases/download/linux-v1.2.0/Install-CustomIsland.cmd) finds the newest version for the computer it runs on, checks it and installs it. In Windows double-click it. In Linux (Ubuntu, Mint, Debian, GleamOS) run `bash Install-CustomIsland.cmd` in its folder.

You need GNOME's `glib-compile-schemas` (installed with GNOME).

```sh
cd CustomIsland-for-laptop
./install.sh
```

`install.sh` copies the extension to `~/.local/share/gnome-shell/extensions/custom-island@hemanth`, compiles its settings, enables it and adds **Custom Island** to your app menu.

Then **log out and back in**. On Wayland (the default on Ubuntu and Fedora) GNOME only loads new or updated extensions at login. On X11 you can instead press `Alt+F2`, type `r` and press Enter.

### As a .deb package (Ubuntu 24.04, Mint 22, Debian 13 and newer)

**[⬇ Download custom-island_1.2.0_all.deb](https://github.com/Htnameh50959/CustomIsland-for-laptop/releases/download/linux-v1.2.0/custom-island_1.2.0_all.deb)**, then `sudo apt install ./custom-island_1.2.0_all.deb` in the folder it's in. Or build it yourself:

```sh
packaging/build-deb.sh          # makes dist/custom-island_1.2.0_all.deb
sudo apt install ./dist/custom-island_1.2.0_all.deb
```

Then log out and back in. Remove it with `sudo apt remove custom-island`.

Installed from this folder before? Run `./uninstall.sh --keep-settings` first: those copies in your home folder would be used instead of the package's.

### Open the settings

Open **Custom Island** from the app menu. It shows whether the island is running, turns it on or off, has every setting, updates itself when you click Update (the package only; it asks GitHub once a day, when you open it), and can uninstall it. GNOME's **Extensions** app opens the same settings.

### Update

```sh
cd custom-island
git pull
./install.sh
```

Then log out and back in.

### Uninstall

Press **Uninstall…** in the Custom Island app, or run:

```sh
./uninstall.sh                  # removes the island, its app and its settings
./uninstall.sh --keep-settings  # leaves your settings for a later install
```

## If it isn't working

**Nothing on Gleam OS.** Open **Custom Island** from the app menu: that starts the island if it isn't running, and says whether it is on. Then copy a link; with nothing to show, the island hides.

**KDE, Cinnamon or another desktop.** The island can't appear there. The Custom Island app does show up in the app menu and says what is missing. To see the island, install GNOME (`sudo apt install gnome-shell gnome-session`), run `./install.sh` again, then choose GNOME at the login screen. On Debian based systems `apt` also brings GNOME's own login screen (`gdm3`); if it asks which one to use, keep the one you have.

**Nothing shows up after installing.** GNOME hasn't loaded it yet: log out and back in. Then check:

```sh
gnome-extensions info custom-island@hemanth
```

`State` should be `ACTIVE`. If it says `INITIALIZED` or `DISABLED`, run `gnome-extensions enable custom-island@hemanth`.

**"Extension not found".** It isn't installed in the right place. Run `./install.sh` again from the cloned folder.

**State is `ERROR`.** See what went wrong:

```sh
journalctl --user -b | grep -i custom-island
```

Most often this is an unsupported GNOME version. Check yours with `gnome-shell --version`; it must be 46, 47 or 48.

**The island is there but I don't see it.** With "Float below the top bar" and "Hide when there's nothing to show" on, it only appears when something happens. Play some music or copy a link to test it.

**Notifications don't show.** Check that Do Not Disturb is off, or turn off "Respect Do Not Disturb" in the settings. To hide GNOME's own banners, keep **Stop GNOME banners — show notifications in the Island** on. Only the pop-up is hidden: notifications still collect in the list under the clock.

**Copy & Go doesn't show.** Skipped while a fullscreen app is in front. Make sure **Copy & Go smart suggestions** is on in **Settings → Volume & more**.

**I changed something and nothing happened.** Most settings apply at once. Position and size settings rebuild the island, which takes a moment.

## How it works

- `extension.js` adds the island to the shell when the extension is enabled and rebuilds it when a layout setting changes.
- `island.js` is the island: a black pill that springs between "views" (clock, compact media, full player, volume, notification, charging, copy card).
- Media comes from MPRIS over D-Bus (`mpris.js`). Notifications come from GNOME's message tray, whose own banners are hidden while the island is running (optional).
- Copy suggestions watch the clipboard through GNOME Shell's selection API. Copied text is only kept in memory long enough to show the card; nothing is saved. If PhoneLink's receiver is running (`$XDG_RUNTIME_DIR/phone-notify.sock`), copies are passed to it for clipboard sync with your phone, except passwords and text that looks like one.

| File | Purpose |
|---|---|
| `extension.js` | Enables and disables the extension; rebuilds the island when layout settings change |
| `island.js` | The island: views, spring animation, media, notifications, copy suggestions, OSD, charging |
| `motion.js` | The spring, and how sizes and times are written |
| `mpris.js` | Watches media players on the session bus |
| `keys.js` | Maps the settings keys used by the extension and the settings window |
| `settingsui.js` | The settings pages |
| `prefs.js` | Shows them in GNOME's Extensions app |
| `app.js`, `app/` | The Custom Island app in the menu, and its window for desktops without GNOME |
| `standalone/` | The island on Gleam OS: `island.py` (window and views), `glass.py` (the desktop's liquid glass), `sources.py` (music, notifications, volume…), `rules.py` (what shows and for how long) |
| `schemas/` | Settings schema |
| `stylesheet.css` | Styles |
| `install.sh` | Copies the extension into place, compiles the schema, enables it and adds the app to the menu |
| `uninstall.sh` | Removes all of that |

## Tests

`tests/shell.sh` runs the extension in a GNOME Shell of its own, asks questions with `notify-send`, answers them on the island and photographs every view. It changes the account it runs in, so it runs on GitHub (`.github/workflows/linux.yml`), not on your computer. `python3 tests/test_rules.py` and `python3 tests/test_glass.py` test the rules and glass of the Gleam OS island anywhere, and `standalone/island.py --demo expanded` shows one of its views.

## Build a zip (for extensions.gnome.org)

```sh
gnome-extensions pack --force \
  --extra-source=island.js --extra-source=keys.js --extra-source=motion.js \
  --extra-source=mpris.js --extra-source=privacy.js --extra-source=settingsui.js
```

This creates `custom-island@hemanth.shell-extension.zip`. Install it with `gnome-extensions install --force <zip>`, or upload it to extensions.gnome.org.

## Related

- [PhoneLink](../PhoneLink): your Android phone's notifications on the PC over Bluetooth. They appear in the island like any other notification.
- [Island for Android](../IslandApp): the same idea on your phone, around the front camera.

## License

GPL-2.0-or-later. See [LICENSE](LICENSE).
