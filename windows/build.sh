#!/usr/bin/env bash
# Builds dist/Island.exe. Works on Linux and on Windows (Git Bash). Needs the .NET 10 SDK.
set -euo pipefail
cd "$(dirname "$0")"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
DOTNET=$(command -v dotnet || echo "$HOME/.dotnet/dotnet")
mkdir -p dist
"$DOTNET" publish src/Island/Island.csproj -c Release -v q -o src/Island/bin/publish
cp src/Island/bin/publish/Island.exe dist/
ls -lh dist/Island.exe
