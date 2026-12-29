# Island for Windows

The same island as the GNOME version, with the same settings window: music, timers, notifications, copied text, volume, charging, and file transfers from PhoneLink.

**Download `Island-Setup.exe` from the [releases page](https://github.com/Htnameh50959/CustomIsland-for-laptop/releases)** and open it. It installs for you only, without administrator rights, and can start with Windows. A newer version installs over the old one and keeps your settings. Windows 10 (2004) or 11, 64-bit.

Every change is installed, started, updated and removed on a Windows Server 2025 test machine, which also photographs every view. That machine has no speakers, battery, Bluetooth or notification access, so those parts are checked with sample content only.

## First start

* Windows warns about programs without a paid signature: **More info → Run anyway**.
* Its settings are in the icon next to the clock.
* For notifications, turn on **Settings → Notifications → Notification access** there, then restart Island.
* Settings and a log are in `%LOCALAPPDATA%\Island`.

## Where it sits

| Position | On Windows |
|---|---|
| Float at the top of the screen | As under GNOME's top bar |
| Next to the date and time | In the taskbar, left of the icons by the clock; cards grow upward |
| In place of the date and time | In the taskbar, over the clock |

Without a taskbar along the top or bottom (or while it hides itself) the island floats at the top.

## What Windows doesn't allow

* **Hiding Windows' own volume and brightness pop-up.** Both show; turn the island's off under *Volume & more* if that's too much.
* **Hiding other apps' banners.** You can switch them off per app; Island links to that page.
* **Buttons of other apps' notifications** (Reply, Accept, Decline). Answer those in Windows' own banner. PhoneLink's questions have their own window with buttons.
* **Priorities.** Windows doesn't tell other programs which notifications are urgent or unimportant, so there is no "low-priority" setting and nothing gets past Do Not Disturb.
* **"Side of the clock".** There is no room to the right of the clock.
* **The keyboard shortcut** GNOME has for the notification on screen (Super+N).

Notifications from the phone come straight from PhoneLink (1.2.3 or newer), with Dismiss, Reply and Open on phone. When the island isn't running, or doesn't show notifications at the moment, PhoneLink sends a normal Windows notification instead.

Text is in Windows' own font, as it is in GNOME's on Linux. The clipboard goes to the phone through PhoneLink itself.

## Building

Needs the .NET 10 SDK, on Linux or Windows, and NSIS 3 for the installer: `./build.sh`

    dotnet run -c Release --project tests/Island.Tests

`tests/installer_test.ps1` and `tests/looks.ps1` change the account they run in: they are for test machines (see `.github/workflows/windows.yml`).

### Looking at a view without waiting for it

    Island.exe --demo <view> [--position below|beside-clock|replace-clock] [--still]
    Island.exe --settings <page>[:<scrolled down>] | search:<text>   [--look dark|light]

Views: `idle compact expanded expanded-long osd brightness charge status dnd unlocked privacy link email phone text secret transfer transfer-open transfer-done transfer-under notif notif-open call`. The content is made up and stays on screen. `--still` is Windows' "Animation effects: off". Quit a running Island first.

### Parts

| Folder | What it is |
|---|---|
| `src/Island` | The app |
| `src/Island.Core` | Rules without Windows: what was copied, which notification is next, motion |
| `src/Adw` | Settings windows that look like GNOME's (libadwaita); needs nothing else here |
| `src/WinCommon` | One running copy, tray icon, log, start with Windows |
| `tools/icons.py` | Makes `icons.txt` from the GNOME icons |

The icons are from GNOME's Adwaita icon theme, © the GNOME Project, LGPL 3 or CC BY-SA 3.0.
