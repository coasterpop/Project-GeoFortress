#!/usr/bin/env bash
set -euo pipefail

VERSION="${1:-v0.9.1.1}"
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
FONTS_LIC="$PROJ/launcher/assets/fonts/OFL-fonts.txt"
if [[ ! -f "$FONTS_LIC" ]]; then
    echo "Error: required font license missing: $FONTS_LIC" >&2
    exit 1
fi
cp "$FONTS_LIC" "$STAGE/licenses/fonts-OFL-1.1.txt"
FFMPEG_LGPL="$PROJ/third_party/licenses/FFmpeg-LGPL-2.1.txt"
if [[ ! -f "$FFMPEG_LGPL" ]]; then
    echo "Error: required FFmpeg LGPL-2.1 license missing: $FFMPEG_LGPL" >&2
    exit 1
fi
cp "$FFMPEG_LGPL" "$STAGE/licenses/FFmpeg-LGPL-2.1.txt"
LZMA_LIC="$PROJ/third_party/libchdr/deps/lzma-26.02/LICENSE"
if [[ ! -f "$LZMA_LIC" ]]; then
    echo "Error: required libchdr LZMA license missing: $LZMA_LIC" >&2
    exit 1
fi
cp "$LZMA_LIC" "$STAGE/licenses/libchdr-lzma-LICENSE.txt"
DEPS_DIR=""
for cand_deps in "/opt/ubuntu2204/build-us/_deps" "/mnt/c/sfexa/PS2Recomp/out/build-clang/_deps"; do
    if [[ -d "$cand_deps" ]] && compgen -G "$cand_deps/*-src" >/dev/null; then
        DEPS_DIR="$cand_deps"
        break
    fi
done
if [[ -z "$DEPS_DIR" ]]; then
    echo "Error: required _deps/*-src directory not found for third-party licenses" >&2
    exit 1
fi
for comp_dir in "$DEPS_DIR"/*-src; do
    [[ -d "$comp_dir" ]] || continue
    comp="$(basename -- "$comp_dir")"
    for lic in "$comp_dir"/LICENSE* "$comp_dir"/COPYING* "$comp_dir"/COPYRIGHT*; do
        [[ -f "$lic" ]] || continue
        cp "$lic" "$STAGE/licenses/${comp}-$(basename -- "$lic").txt"
    done
done
GRANITE_LIC="$DEPS_DIR/parallel_gs-src/Granite/LICENSE"
if [[ ! -f "$GRANITE_LIC" ]]; then
    echo "Error: required Granite MIT license missing: $GRANITE_LIC" >&2
    exit 1
fi
cp "$GRANITE_LIC" "$STAGE/licenses/Granite-MIT.txt"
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

# Do not ship writable root .settings.ini files: GeoFortress.sh stores standalone settings
# under ./config/ps2EntryRunner.settings.ini so extracting a newer release archive never wipes user settings.

# Explicit package allowlist: reject disc files, savestates/memory cards, logs, writable configs, and proprietary upscaler libraries.
BAD_FILES="$(find "$STAGE" -type f \( \
    -iname 'SLUS_*' -o -iname 'SLPM_*' -o -iname 'SYSTEM.CNF' -o \
    -iname '0FLIST.DIR' -o -iname 'dirinfo.bin' -o -iname 'modules.bin' -o -iname 'ioprp*' -o \
    -iname '*.iso' -o -iname '*.chd' -o -iname '*.img' -o -iname '*.irx' -o \
    -iname '*.state' -o -iname '*.mcd' -o -iname '*.ps2' -o -iname '*.pdb' -o -iname '*.log' -o \
    -iname '*.settings.ini' -o -iname '*.controls.ini' -o \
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
