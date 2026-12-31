#!/usr/bin/env bash
set -euo pipefail

export PKG_CONFIG_PATH="/opt/ffmpeg-static/lib/pkgconfig"

JOBS="${JOBS:-$(nproc)}"
RECONFIGURE=0
for arg in "$@"; do
    case "$arg" in
        --reconfigure) RECONFIGURE=1 ;;
        -h|--help)
            echo "Usage: $0 [--reconfigure]"
            echo "Env: JOBS=<n> (default: nproc=$JOBS)"
            exit 0
            ;;
        *)
            echo "ERROR: unknown argument: $arg" >&2
            exit 2
            ;;
    esac
done

USE_CCACHE=0
CCACHE_ARGS=()
if command -v ccache >/dev/null 2>&1; then
    USE_CCACHE=1
    export CCACHE_DIR="${CCACHE_DIR:-/ccache}"
    export CCACHE_NOHASHDIR=1
    export CCACHE_BASEDIR=/
    export CCACHE_SLOPPINESS="pch_defines,time_macros,include_file_mtime"
    mkdir -p "$CCACHE_DIR"
    CCACHE_ARGS=(
        -DPS2X_ENABLE_SCCACHE=OFF
        -DCMAKE_C_COMPILER_LAUNCHER=ccache
        -DCMAKE_CXX_COMPILER_LAUNCHER=ccache
    )
fi

DEPS_ARGS=(
    -G Ninja
    -DCMAKE_BUILD_TYPE=Release
    -DCMAKE_C_COMPILER=clang-15
    -DCMAKE_CXX_COMPILER=clang++-15
    -DCMAKE_EXE_LINKER_FLAGS="-fuse-ld=lld-15 -static-libstdc++ -static-libgcc -Wl,--as-needed -Wl,--gc-sections -Wl,--icf=safe"
    -DPS2X_ENABLE_LTO=OFF
    -DPS2X_ENABLE_AGRESSIVE_LOGS=OFF
    -DPS2X_BUILD_ANALYZER=OFF
    -DPS2X_BUILD_RECOMP=OFF
    -DPS2X_BUILD_STUDIO=OFF
    -DPS2X_BUILD_TEST=OFF
    -DPS2X_BUILD_TEXGEN=OFF
    -DPS2X_DXC=/opt/dxc/bin/dxc
    -DSFEXA_OVERRIDES_DIR=/mnt/c/sfexa/Project-GeoFortress/overrides
    -DFETCHCONTENT_SOURCE_DIR_RAYLIB=/mnt/c/sfexa/PS2Recomp/out/build-clang/_deps/raylib-src
    -DFETCHCONTENT_SOURCE_DIR_SDL3=/mnt/c/sfexa/PS2Recomp/out/build-clang/_deps/sdl3-src
    -DFETCHCONTENT_SOURCE_DIR_IMGUI=/mnt/c/sfexa/PS2Recomp/out/build-clang/_deps/imgui-src
    -DFETCHCONTENT_SOURCE_DIR_PARALLEL_GS=/mnt/c/sfexa/PS2Recomp/out/build-clang/_deps/parallel_gs-src
    -DFETCHCONTENT_SOURCE_DIR_GSN_VMA=/mnt/c/sfexa/PS2Recomp/out/build-clang/_deps/gsn_vma-src
    -DFETCHCONTENT_SOURCE_DIR_GSN_VOLK=/mnt/c/sfexa/PS2Recomp/out/build-clang/_deps/gsn_volk-src
    -DFETCHCONTENT_SOURCE_DIR_GSN_VULKAN_HEADERS=/mnt/c/sfexa/PS2Recomp/out/build-clang/_deps/gsn_vulkan_headers-src
    -DFETCHCONTENT_SOURCE_DIR_ZSTD=/mnt/c/sfexa/PS2Recomp/out/build-clang/_deps/zstd-src
    -DFETCHCONTENT_UPDATES_DISCONNECTED=ON
    "${CCACHE_ARGS[@]}"
)

need_configure() {
    local bdir="$1"
    local check_texgen="${2:-0}"
    if [[ "$RECONFIGURE" -eq 1 || ! -f "$bdir/build.ninja" || ! -f "$bdir/CMakeCache.txt" ]]; then
        return 0
    fi
    if [[ "$USE_CCACHE" -eq 1 ]] && ! grep -q '^CMAKE_CXX_COMPILER_LAUNCHER:.*=ccache$' "$bdir/CMakeCache.txt"; then
        return 0
    fi
    if [[ "$check_texgen" -eq 1 ]] && grep -q '^PS2X_BUILD_TEXGEN:BOOL=ON$' "$bdir/CMakeCache.txt"; then
        return 0
    fi
    return 1
}

echo "=== Linux portable chroot build (JOBS=$JOBS, ccache=$USE_CCACHE, reconfigure=$RECONFIGURE) ==="

if need_configure /build-us 1; then
    echo "=== [Configure] US runner (/build-us) ==="
    cmake -S /mnt/c/sfexa/PS2Recomp -B /build-us "${DEPS_ARGS[@]}"
fi

if need_configure /build-jp 1; then
    echo "=== [Configure] JP runner (/build-jp) ==="
    cmake -S /mnt/c/sfexa/PS2Recomp -B /build-jp "${DEPS_ARGS[@]}" \
        -DSFEXA_REGION_JP=ON \
        -DSFEXA_RUNNER_SRC_DIR=/mnt/c/sfexa/PS2Recomp/ps2xRuntime/src/runner_jp \
        -DSFEXA_RUNNER_INC_DIR=/mnt/c/sfexa/PS2Recomp/ps2xRuntime/include_jp
fi

if need_configure /build-chd 0; then
    echo "=== [Configure] GeoChdTool (/build-chd) ==="
    cmake -S /mnt/c/sfexa/Project-GeoFortress/launcher/chd -B /build-chd \
        -G Ninja \
        -DCMAKE_BUILD_TYPE=Release \
        -DCMAKE_C_COMPILER=clang-15 \
        -DCMAKE_CXX_COMPILER=clang++-15 \
        -DCMAKE_C_FLAGS="-O2 -msse4.2" \
        -DCMAKE_CXX_FLAGS="-O2 -msse4.2" \
        -DCMAKE_EXE_LINKER_FLAGS="-fuse-ld=lld-15 -static-libstdc++ -static-libgcc -Wl,--as-needed -Wl,--gc-sections" \
        "${CCACHE_ARGS[@]}"
fi

if [[ "$USE_CCACHE" -eq 1 ]]; then
    echo "=== [Phase 1/2] Warming shared libraries in /build-us (ps2_runtime, gs_native; -j $JOBS) ==="
    cmake --build /build-us --target ps2_runtime gs_native -- -j "$JOBS"
fi

echo "=== [Phase 2/2] Building US runner, JP runner, and GeoChdTool in parallel (-j $JOBS -l $JOBS) ==="
cmake --build /build-us --target ps2EntryRunner -- -j "$JOBS" -l "$JOBS" &
PID_US=$!
cmake --build /build-jp --target ps2EntryRunner -- -j "$JOBS" -l "$JOBS" &
PID_JP=$!
cmake --build /build-chd --target GeoChdTool -- -j "$JOBS" -l "$JOBS" &
PID_CHD=$!

RC_US=0; RC_JP=0; RC_CHD=0
wait "$PID_US" || RC_US=$?
wait "$PID_JP" || RC_JP=$?
wait "$PID_CHD" || RC_CHD=$?
if [[ "$RC_US" -ne 0 || "$RC_JP" -ne 0 || "$RC_CHD" -ne 0 ]]; then
    echo "ERROR: parallel build failed (US=$RC_US, JP=$RC_JP, GeoChdTool=$RC_CHD)" >&2
    exit 1
fi

echo "=== Stripping & inspecting locally on ext4 ==="
STAGE_TMP="$(mktemp -d /tmp/sfexa_stage.XXXXXX)"
trap 'rm -rf "$STAGE_TMP"' EXIT

strip --strip-unneeded -o "$STAGE_TMP/ps2EntryRunner" /build-us/ps2xRuntime/ps2EntryRunner &
PID_S1=$!
strip --strip-unneeded -o "$STAGE_TMP/ps2EntryRunner_jp" /build-jp/ps2xRuntime/ps2EntryRunner_jp &
PID_S2=$!
strip --strip-unneeded -o "$STAGE_TMP/GeoChdTool" /build-chd/GeoChdTool &
PID_S3=$!
wait "$PID_S1" "$PID_S2" "$PID_S3"

for unstripped in /build-us/ps2xRuntime/ps2EntryRunner /build-jp/ps2xRuntime/ps2EntryRunner_jp; do
    if ! nm "$unstripped" | grep -F 'ffxFsr3UpscalerContextCreate' >/dev/null; then
        echo "ERROR: built-in Linux FSR 3.1.4 symbol missing in $unstripped" >&2
        exit 1
    fi
done
for bin in "$STAGE_TMP/ps2EntryRunner" "$STAGE_TMP/ps2EntryRunner_jp"; do
    if readelf -S "$bin" | grep -E '\.debug_|\.symtab' >/dev/null; then
        echo "ERROR: unstripped debug/symtab sections remain in $bin" >&2
        exit 1
    fi
    if ldd "$bin" | grep -i 'libatomic' >/dev/null; then
        echo "ERROR: dynamic libatomic.so still linked in $bin" >&2
        exit 1
    fi
    if ! strings "$bin" | grep -F 'cbFSR3UPSCALER_t' >/dev/null; then
        echo "ERROR: built-in Linux FSR 3.1.4 shader data missing in $bin" >&2
        exit 1
    fi
done

echo "=== Max GLIBC version required ==="
readelf -V "$STAGE_TMP/ps2EntryRunner" | grep -oE 'GLIBC_[0-9.]+' | sort -Vu | tail -n 5
readelf -V "$STAGE_TMP/ps2EntryRunner_jp" | grep -oE 'GLIBC_[0-9.]+' | sort -Vu | tail -n 5
readelf -V "$STAGE_TMP/GeoChdTool" | grep -oE 'GLIBC_[0-9.]+' | sort -Vu | tail -n 5

ldd "$STAGE_TMP/ps2EntryRunner"
ldd "$STAGE_TMP/ps2EntryRunner_jp"
ldd "$STAGE_TMP/GeoChdTool"

echo "=== Staging stripped binaries to /mnt/c/sfexa/Project-GeoFortress/releases/linux-staging ==="
mkdir -p /mnt/c/sfexa/Project-GeoFortress/releases/linux-staging
cp -f "$STAGE_TMP/ps2EntryRunner" /mnt/c/sfexa/Project-GeoFortress/releases/linux-staging/ps2EntryRunner
cp -f "$STAGE_TMP/ps2EntryRunner_jp" /mnt/c/sfexa/Project-GeoFortress/releases/linux-staging/ps2EntryRunner_jp
cp -f "$STAGE_TMP/GeoChdTool" /mnt/c/sfexa/Project-GeoFortress/releases/linux-staging/GeoChdTool
ls -lh /mnt/c/sfexa/Project-GeoFortress/releases/linux-staging/ps2EntryRunner* /mnt/c/sfexa/Project-GeoFortress/releases/linux-staging/GeoChdTool

if [[ "$USE_CCACHE" -eq 1 ]]; then
    echo "=== ccache summary ==="
    ccache -s
fi
