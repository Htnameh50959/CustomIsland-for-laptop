#!/usr/bin/env bash
# Builds dist/Island.exe and its installer, dist/Island-Setup.exe. Works on Linux and on Windows (Git Bash).
# Needs the .NET 10 SDK, and NSIS 3 for the installer.
set -euo pipefail
cd "$(dirname "$0")"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
DOTNET=$(command -v dotnet || echo "$HOME/.dotnet/dotnet")
mkdir -p dist
"$DOTNET" publish src/Island/Island.csproj -c Release -v q -o src/Island/bin/publish
cp src/Island/bin/publish/Island.exe dist/
MAKENSIS=$(command -v makensis || echo "/c/Program Files (x86)/NSIS/makensis.exe")
if [ -x "$MAKENSIS" ]; then
  version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props)
  (cd installer && "$MAKENSIS" -V2 -WX "-DVERSION=$version" "-DSIZE_KB=$(($(wc -c < ../dist/Island.exe) / 1024))" Island.nsi)
else
  echo "NSIS isn't installed, so there is no Island-Setup.exe (Ubuntu: sudo apt install nsis)"
fi
ls -lh dist
