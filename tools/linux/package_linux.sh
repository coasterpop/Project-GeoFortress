#!/usr/bin/env bash
set -euo pipefail

VERSION="${1:-v0.9.1}"
PROJ="/mnt/c/sfexa/Project-GeoFortress"
STAGING="$PROJ/releases/linux-staging"
STAGE="/tmp/ProjectGeoFortress-Linux"
OUT="$PROJ/releases/ProjectGeoFortress-${VERSION}-Linux-x64-Experimental.tar.gz"

rm -rf "$STAGE"
mkdir -p "$STAGE/data" "$STAGE/licenses"
cp "$STAGING/ps2EntryRunner" "$STAGE/ps2EntryRunner"
cp "$STAGING/ps2EntryRunner_jp" "$STAGE/ps2EntryRunner_jp"
cp "$STAGING/GeoChdTool" "$STAGE/GeoChdTool"
tr -d '\r' < "$PROJ/tools/linux/GeoFortress.sh" > "$STAGE/GeoFortress.sh"
tr -d '\r' < "$PROJ/tools/linux/README_LINUX.txt" > "$STAGE/README_LINUX.txt"
tr -d '\r' < "$PROJ/CHANGELOG.md" > "$STAGE/CHANGELOG.md"
tr -d '\r' < "$PROJ/recomplauncher.json" > "$STAGE/recomplauncher.json"
cp "$PROJ/LICENSE" "$STAGE/LICENSE"
cp /mnt/c/sfexa/PS2Recomp/LICENSE "$STAGE/licenses/PS2Recomp-GPL-3.0.txt"
cp "$PROJ/third_party/libchdr/LICENSE.txt" "$STAGE/licenses/libchdr-BSD-3-Clause.txt"
SMAA_LIC="/mnt/c/sfexa/PS2Recomp/ps2xRuntime/src/lib/third_party/smaa/LICENSE.txt"
if [[ ! -f "$SMAA_LIC" ]]; then
    echo "Error: required SMAA license missing: $SMAA_LIC" >&2
    exit 1
fi
cp "$SMAA_LIC" "$STAGE/licenses/SMAA-MIT.txt"
FFX_LIC=""
for cand in "/opt/ffx-sdk/FidelityFX-SDK/LICENSE.txt" "/opt/ubuntu2204/opt/ffx-sdk/FidelityFX-SDK/LICENSE.txt"; do
    if [[ -f "$cand" ]]; then
        FFX_LIC="$cand"
        break
    fi
done
if [[ -z "$FFX_LIC" ]]; then
    echo "Error: required AMD FidelityFX SDK license missing" >&2
    exit 1
fi
cp "$FFX_LIC" "$STAGE/licenses/FidelityFX-SDK-MIT.txt"
[[ -f "$PROJ/launcher/assets/fonts/OFL-fonts.txt" ]] && cp "$PROJ/launcher/assets/fonts/OFL-fonts.txt" "$STAGE/licenses/fonts-OFL-1.1.txt"
DEPS_DIR="/mnt/c/sfexa/PS2Recomp/out/build-clang/_deps"
if [[ -d "$DEPS_DIR" ]]; then
    for comp_dir in "$DEPS_DIR"/*-src; do
        [[ -d "$comp_dir" ]] || continue
        comp="$(basename -- "$comp_dir")"
        for lic in "$comp_dir"/LICENSE* "$comp_dir"/COPYING* "$comp_dir"/COPYRIGHT*; do
            [[ -f "$lic" ]] || continue
            cp "$lic" "$STAGE/licenses/${comp}-$(basename -- "$lic").txt"
        done
    done
fi
FFMPEG_LIC="/mnt/c/sfexa/PS2Recomp/out/build-clang/ThirdParty/ffmpeg-prefix/src/ffmpeg_external/licenses"
if [[ -d "$FFMPEG_LIC" ]]; then
    cp -r "$FFMPEG_LIC" "$STAGE/licenses/ffmpeg"
fi
chmod 0755 "$STAGE/ps2EntryRunner" "$STAGE/ps2EntryRunner_jp" "$STAGE/GeoChdTool" "$STAGE/GeoFortress.sh"

# Verify built-in static Linux AMD FSR 3.1.4 is linked, no unexpected libatomic.so dependency, and recomplauncher.json is valid JSON.
for bin in "$STAGE/ps2EntryRunner" "$STAGE/ps2EntryRunner_jp"; do
    if ! (nm "$bin" 2>/dev/null; strings "$bin") | grep -E 'ffxFsr3UpscalerContextCreate|cbFSR3UPSCALER_t' >/dev/null; then
        echo "Error: built-in Linux FSR 3.1.4 data missing in $bin" >&2
        exit 1
    fi
    if ldd "$bin" 2>/dev/null | grep -i 'libatomic' >/dev/null; then
        echo "Error: unexpected dynamic libatomic dependency in $bin" >&2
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
PS2X_CONFIG_VERSION=2
PS2X_CURSOR_AUTOHIDE=1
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
PS2X_INPUT_PRESET=classic
PS2X_LANG=auto
PS2X_MOUSE_AIM=off
PS2X_NATIVE_BLUR=1
PS2X_OUTLINES=1
PS2X_PAD_PROMPTS=auto
PS2X_POST_AA=off
PS2X_PRESENT_FILTER=1
PS2X_PRESENT_PACING=mailbox
PS2X_PT_DENOISER=reblur
PS2X_PT_MODE=0
PS2X_RT_QUALITY=high
PS2X_SHARPEN=0
PS2X_SKIP_INTRO=off
PS2X_TARGET_FPS=60
PS2X_THEME=light
PS2X_UPSCALER=off
PS2X_UPSCALER_HUD=0
PS2X_UPSCALER_QUALITY=quality
PS2X_WINDOW_MODE=borderless
EOF
cp "$STAGE/ps2EntryRunner.settings.ini" "$STAGE/ps2EntryRunner_jp.settings.ini"

# Explicit package allowlist: reject disc files, savestates/memory cards, logs, and proprietary upscaler libraries.
BAD_FILES="$(find "$STAGE" -type f \( \
    -iname 'SLUS_*' -o -iname 'SLPM_*' -o -iname 'SYSTEM.CNF' -o \
    -iname '0FLIST.DIR' -o -iname 'dirinfo.bin' -o -iname 'modules.bin' -o -iname 'ioprp*' -o \
    -iname '*.iso' -o -iname '*.chd' -o -iname '*.img' -o -iname '*.irx' -o \
    -iname '*.state' -o -iname '*.mcd' -o -iname '*.ps2' -o -iname '*.pdb' -o -iname '*.log' -o \
    -iname '*.controls.ini' -o \
    -iname 'libnvidia-ngx-*.so*' -o -iname 'sl.*.dll' -o -iname 'nvngx_*.dll' -o -iname 'amd_fidelityfx_*.dll' \
\))"
if [[ -n "$BAD_FILES" ]]; then
    echo "Error: unexpected disc data, upscaler libraries, or development files in staging:" >&2
    echo "$BAD_FILES" >&2
    exit 1
fi

tar -czf "$OUT" -C /tmp ProjectGeoFortress-Linux
(cd "$(dirname "$OUT")" && sha256sum "$(basename "$OUT")" > "$(basename "$OUT").sha256")

rm -rf "$STAGE" /tmp/ps2EntryRunner /tmp/ps2EntryRunner_jp
ls -lh "$OUT"
cat "${OUT}.sha256"
tar -tzf "$OUT"
