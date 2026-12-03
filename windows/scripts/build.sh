#!/usr/bin/env bash
# Runs the GlanceCore tests, then publishes a self-contained single-file GlanceHUD.exe (win-x64) into
# windows/build/. Works on macOS and Linux too (WPF compiles there; the exe only runs on Windows).
# Quiet on success; full logs go to windows/build/logs/.
set -euo pipefail
cd "$(dirname "$0")/.."

DOTNET="${DOTNET:-$(command -v dotnet || echo "$HOME/.dotnet/dotnet")}"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
mkdir -p build/logs

if ! "$DOTNET" test tests/GlanceCore.Tests -c Release >build/logs/test.log 2>&1; then
  grep -E "Failed |error|Passed!|Failed!" build/logs/test.log | tail -40 || true
  echo "Tests failed. Full log: windows/build/logs/test.log"
  exit 1
fi
grep -E "Passed!|Failed!" build/logs/test.log | tail -1

if ! "$DOTNET" publish src/GlanceHUD -c Release -r win-x64 --self-contained true \
    -p:PublishSingleFile=true -o build >build/logs/publish.log 2>&1; then
  grep -E "error" build/logs/publish.log | head -40 || tail -40 build/logs/publish.log
  echo "Publish failed. Full log: windows/build/logs/publish.log"
  exit 1
fi
echo "Built windows/build/GlanceHUD.exe ($(du -h build/GlanceHUD.exe | cut -f1))"
