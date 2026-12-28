# Island for Windows

The island at the top of the screen: music, timers, notifications, copied text, volume, charging and file transfers from PhoneLink.

**Download `Island.exe` from the [releases page](https://github.com/Htnameh50959/CustomIsland-for-laptop/releases)** and start it. Nothing to install. Windows 10 (2004) or 11, 64-bit.

This is a first version: it has been tested with Wine on Linux, not yet on a Windows PC.

## First start

* Windows warns about programs without a paid signature: **More info → Run anyway**.
* Hover over the island to open it. Its settings are in the icon next to the clock.
* Settings and a log are in `%LOCALAPPDATA%\Island`.

## Not in the Windows version

Buttons inside other apps' notifications: Windows doesn't give them to other programs. Its own banners still appear unless you turn on Do not disturb.

## Building

Needs the .NET 10 SDK, on Linux or Windows: `./build.sh`

    dotnet run -c Release --project tests/Island.Tests
