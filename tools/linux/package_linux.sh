#!/usr/bin/env bash
set -euo pipefail

VERSION="${1:-v0.8.1.1}"
PROJ="/mnt/c/sfexa/Project-GeoFortress"
STAGING="$PROJ/releases/linux-staging"
STAGE="/tmp/ProjectGeoFortress-Linux"
OUT="$PROJ/releases/ProjectGeoFortress-${VERSION}-Linux-x64-Experimental.tar.gz"

rm -rf "$STAGE"
mkdir -p "$STAGE/data"
cp "$STAGING/ps2EntryRunner" "$STAGE/ps2EntryRunner"
cp "$STAGING/ps2EntryRunner_jp" "$STAGE/ps2EntryRunner_jp"
cp "$STAGING/GeoChdTool" "$STAGE/GeoChdTool"
tr -d '\r' < "$PROJ/tools/linux/GeoFortress.sh" > "$STAGE/GeoFortress.sh"
tr -d '\r' < "$PROJ/tools/linux/README_LINUX.txt" > "$STAGE/README_LINUX.txt"
tr -d '\r' < "$PROJ/recomplauncher.json" > "$STAGE/recomplauncher.json"
cp "$PROJ/LICENSE" "$STAGE/LICENSE"
chmod 0755 "$STAGE/ps2EntryRunner" "$STAGE/ps2EntryRunner_jp" "$STAGE/GeoChdTool" "$STAGE/GeoFortress.sh"

tar -czf "$OUT" -C /tmp ProjectGeoFortress-Linux
(cd "$(dirname "$OUT")" && sha256sum "$(basename "$OUT")" > "$(basename "$OUT").sha256")

rm -rf "$STAGE" /tmp/ps2EntryRunner /tmp/ps2EntryRunner_jp "$STAGING"
ls -lh "$OUT"
cat "${OUT}.sha256"
tar -tzf "$OUT"
