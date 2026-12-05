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

# Verify built-in static Linux AMD FSR 3.1.4 is linked into both runners and recomplauncher.json is valid JSON.
for bin in "$STAGE/ps2EntryRunner" "$STAGE/ps2EntryRunner_jp"; do
    if ! (nm "$bin" 2>/dev/null || strings "$bin") | grep -q 'ffxFsr3UpscalerContextCreate'; then
        echo "Error: built-in Linux FSR 3.1.4 symbol missing in $bin" >&2
        exit 1
    fi
done
if command -v python3 >/dev/null 2>&1; then
    python3 -m json.tool "$STAGE/recomplauncher.json" >/dev/null
fi

# Fresh default settings (PS2X_ASPECT, PS2X_GSN_SCALE, and PS2X_SHOW_FPS are intentionally provided by GeoFortress.sh
# so SteamDeck=1 gets 16:10 / 2x / bar and desktop Linux gets 16:9 / 1x / 1 until customized in the in-game menu).
cat > "$STAGE/ps2EntryRunner.settings.ini" <<'EOF'
# Default settings for Project Geo-Fortress (Linux / Steam Deck).
# PS2X_ASPECT, PS2X_GSN_SCALE, and PS2X_SHOW_FPS default via GeoFortress.sh
# (16:10 / 2x / bar on Steam Deck, 16:9 / 1x / 1 on desktop).
PS2X_60FPS=1
PS2X_ANTI_BLUR=1
PS2X_AUDIO_INTERP=sinc
PS2X_AUDIO_MUTE=0
PS2X_AUDIO_VOLUME=100
PS2X_DISTANCE_CULLING=original
PS2X_DLSS_PRESET=auto
PS2X_DLSS_RR_PRESET=auto
PS2X_DRAW_DISTANCE=1
PS2X_DYNAMIC_FPS=0
PS2X_FRAME_GEN=off
PS2X_GSN_ANISO=1
PS2X_GSN_MSAA=1
PS2X_GSN_SPRITE_FILTER=0
PS2X_GS_BACKEND=engine
PS2X_HIDE_HUD=0
PS2X_LANG=auto
PS2X_NATIVE_BLUR=1
PS2X_OUTLINES=1
PS2X_PAD_PROMPTS=auto
PS2X_POST_AA=off
PS2X_PRESENT_FILTER=1
PS2X_PRESENT_PACING=mailbox
PS2X_PT_DENOISER=reblur
PS2X_PT_MODE=0
PS2X_SKIP_INTRO=off
PS2X_TARGET_FPS=60
PS2X_UPSCALER=off
PS2X_UPSCALER_HUD=0
PS2X_UPSCALER_QUALITY=quality
PS2X_WINDOW_MODE=borderless
EOF
cp "$STAGE/ps2EntryRunner.settings.ini" "$STAGE/ps2EntryRunner_jp.settings.ini"

tar -czf "$OUT" -C /tmp ProjectGeoFortress-Linux
(cd "$(dirname "$OUT")" && sha256sum "$(basename "$OUT")" > "$(basename "$OUT").sha256")

rm -rf "$STAGE" /tmp/ps2EntryRunner /tmp/ps2EntryRunner_jp "$STAGING"
ls -lh "$OUT"
cat "${OUT}.sha256"
tar -tzf "$OUT"
