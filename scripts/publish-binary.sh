#!/usr/bin/env bash
# Publishes wayfinder-exchange as one self-contained file for a runtime, archived for download:
#
#   scripts/publish-binary.sh linux-x64 0.1.0 binaries
#
# writes binaries/wayfinder-exchange-0.1.0-linux-x64.tar.gz (a .zip for Windows), holding the executable,
# README.md and LICENSE. Nothing else is needed on the machine that runs it, not even .NET.
set -euo pipefail

rid="$1"
version="$2"
out="$3"
root="$(cd "$(dirname "$0")/.." && pwd)"
staging="$(mktemp -d)"
trap 'rm -rf "$staging"' EXIT

dotnet publish "$root/src/Wayfinder.Exchange.Cli" -c Release -r "$rid" --self-contained \
  -p:PublishSingleFile=true -p:DebugType=none -o "$staging/publish"

name="wayfinder-exchange-$version-$rid"
mkdir -p "$staging/$name" "$out"
case "$rid" in
  win-*) cp "$staging/publish/Wayfinder.Exchange.Cli.exe" "$staging/$name/wayfinder-exchange.exe" ;;
  *) cp "$staging/publish/Wayfinder.Exchange.Cli" "$staging/$name/wayfinder-exchange" ;;
esac
cp "$root/README.md" "$root/LICENSE" "$staging/$name/"

out="$(cd "$out" && pwd)"
case "$rid" in
  win-*) (cd "$staging" && zip -qr "$out/$name.zip" "$name") ;;
  *) tar -czf "$out/$name.tar.gz" -C "$staging" "$name" ;;
esac
echo "$out/$name"
