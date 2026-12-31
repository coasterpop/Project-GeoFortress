#!/usr/bin/env bash
set -euo pipefail

VERSION="${1:-v0.9.2}"
PROJ="/mnt/c/sfexa/Project-GeoFortress"
STAGING="$PROJ/releases/linux-staging"
STAGE="$(mktemp -d /tmp/ProjectGeoFortress-Linux.XXXXXX)"
OUT="$PROJ/releases/ProjectGeoFortress-${VERSION}-Linux-x64-Experimental.tar.gz"
trap 'rm -rf "$STAGE"' EXIT
mkdir -p "$STAGE/data" "$STAGE/licenses" "$STAGE/source/overrides" "$STAGE/source/patches" "$STAGE/source/launcher" "$STAGE/source/third_party"
cp "$STAGING/ps2EntryRunner" "$STAGE/ps2EntryRunner"
cp "$STAGING/ps2EntryRunner_jp" "$STAGE/ps2EntryRunner_jp"
cp "$STAGING/GeoChdTool" "$STAGE/GeoChdTool"
WORLD_POLICY="$PROJ/generated/b1_profile_policy.json"
if [[ ! -f "$WORLD_POLICY" ]]; then
    echo "Error: required world tessellation policy missing: $WORLD_POLICY" >&2
    exit 1
fi
cp "$WORLD_POLICY" "$STAGE/b1_profile_policy.json"
WORLD_ROAD_UV="$PROJ/generated/world_road_uv.bin"
if [[ ! -f "$WORLD_ROAD_UV" ]]; then
    echo "Error: required world RoadV table missing: $WORLD_ROAD_UV" >&2
    exit 1
fi
cp "$WORLD_ROAD_UV" "$STAGE/world_road_uv.bin"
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
FFX_LIC="$PROJ/third_party/licenses/FidelityFX-SDK-MIT.txt"
if [[ ! -f "$FFX_LIC" ]]; then
    echo "Error: required AMD FidelityFX SDK license missing: $FFX_LIC" >&2
    exit 1
fi
cp "$FFX_LIC" "$STAGE/licenses/FidelityFX-SDK-MIT.txt"
MINIZ_LIC="$PROJ/third_party/licenses/miniz-MIT.txt"
if [[ ! -f "$MINIZ_LIC" ]]; then
    echo "Error: required miniz MIT license missing: $MINIZ_LIC" >&2
    exit 1
fi
cp "$MINIZ_LIC" "$STAGE/licenses/miniz-MIT.txt"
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
    if [[ -d "$cand_deps/sdl3-src" ]]; then
        DEPS_DIR="$cand_deps"
        break
    fi
done
if [[ -z "$DEPS_DIR" ]]; then
    echo "Error: required _deps directory not found for third-party licenses" >&2
    exit 1
fi
# Explicit allowlist of actually shipped runtime dependencies (never glob build-only _deps/*-src).
SHIPPED_DEPS=(
    gsn_vma-src gsn_volk-src gsn_vulkan_headers-src
    imgui-src parallel_gs-src raylib-src sdl3-src zstd-src
)
for comp in "${SHIPPED_DEPS[@]}"; do
    comp_dir="$DEPS_DIR/$comp"
    if [[ ! -d "$comp_dir" ]]; then
        echo "Error: required shipped dependency source missing: $comp_dir" >&2
        exit 1
    fi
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
OSD_LIC="$PROJ/third_party/licenses/OpenSubdiv-Apache-2.0.txt"
if [[ ! -f "$OSD_LIC" ]]; then
    echo "Error: required OpenSubdiv license missing: $OSD_LIC" >&2
    exit 1
fi
cp "$OSD_LIC" "$STAGE/licenses/OpenSubdiv-Apache-2.0.txt"

# GPL-3.0 corresponding source mirror (matches Windows package-release.ps1).
cp "$PROJ/patches/"*.patch "$STAGE/source/patches/"
cp "$PROJ/overrides/"*.cpp "$PROJ/overrides/"*.h "$STAGE/source/overrides/"
cp -r "$PROJ/launcher/chd" "$STAGE/source/launcher/chd"
cp -r "$PROJ/third_party/libchdr" "$STAGE/source/third_party/libchdr"
tr -d '\r' < "$PROJ/tools/linux/GeoFortress.sh" > "$STAGE/source/GeoFortress.sh"
UPSTREAM_HEAD="$(tr -d '\r\n' < /mnt/c/sfexa/PS2Recomp/.git/HEAD)"
if [[ "$UPSTREAM_HEAD" == ref:\ * ]]; then
    UPSTREAM_HEAD="$(tr -d '\r\n' < "/mnt/c/sfexa/PS2Recomp/.git/${UPSTREAM_HEAD#ref: }")"
fi
cat > "$STAGE/source/RUNTIME-SOURCE.txt" <<EOF
PS2Recomp: https://github.com/ran-j/PS2Recomp
Checkout: ${UPSTREAM_HEAD}
Local patch copies are in source/patches and game hooks are in source/overrides. No generated game C++ or disc files are included.
EOF
chmod 0755 "$STAGE/ps2EntryRunner" "$STAGE/ps2EntryRunner_jp" "$STAGE/GeoChdTool" "$STAGE/GeoFortress.sh"

# Verify stripped ELFs (0 .debug_* and 0 .symtab), built-in static Linux AMD FSR 3.1.4, no libatomic.so, and valid JSON.
for bin in "$STAGE/ps2EntryRunner" "$STAGE/ps2EntryRunner_jp" "$STAGE/GeoChdTool"; do
    if readelf -S "$bin" | grep -E '\.debug_|\.symtab' >/dev/null; then
        echo "Error: unstripped debug/symtab sections found in $bin" >&2
        exit 1
    fi
    if ldd "$bin" 2>/dev/null | grep -i 'libatomic' >/dev/null; then
        echo "Error: unexpected dynamic libatomic dependency in $bin" >&2
        exit 1
    fi
done
for bin in "$STAGE/ps2EntryRunner" "$STAGE/ps2EntryRunner_jp"; do
    if ! (nm "$bin" 2>/dev/null; strings "$bin") | grep -E 'ffxFsr3UpscalerContextCreate|cbFSR3UPSCALER_t' >/dev/null; then
        echo "Error: built-in Linux FSR 3.1.4 data missing in $bin" >&2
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
    -iname '*.dds' -o -iname '*.ktx2' -o -iname '*.onnx' -o -iname '*.param' -o \
    -iname '*.ncnn.bin' -o -iname '*.pth' -o -iname '*.safetensors' -o \
    -iname 'world_subdiv_l0_*.bin' -o -iname 'sfexa_texgen*' -o \
    -iname 'libnvidia-ngx-*.so*' -o -iname 'sl.*.dll' -o -iname 'nvngx_*.dll' -o -iname 'amd_fidelityfx_*.dll' \
\))"
if [[ -n "$BAD_FILES" ]]; then
    echo "Error: unexpected disc data, upscaler libraries, or development files in staging:" >&2
    echo "$BAD_FILES" >&2
    exit 1
fi

tar -czf "$OUT" -C "$STAGE" . --transform='s,^\.,ProjectGeoFortress-Linux,'
(cd "$(dirname "$OUT")" && sha256sum "$(basename "$OUT")" > "$(basename "$OUT").sha256")

rm -rf "$STAGE"
trap - EXIT
ls -lh "$OUT"
cat "${OUT}.sha256"
tar -tzf "$OUT"
