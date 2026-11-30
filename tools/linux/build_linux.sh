#!/usr/bin/env bash
# Project Geo-Fortress — Experimental Linux x64 / Steam Deck Build Script
# Prerequisites (Ubuntu/Debian):
#   sudo apt-get install -y build-essential cmake ninja-build clang lld pkg-config python3 \
#       libavcodec-dev libavformat-dev libavutil-dev libswresample-dev libswscale-dev \
#       libx11-dev libxext-dev libxrandr-dev libxcursor-dev libxi-dev libxfixes-dev \
#       libwayland-dev libxkbcommon-dev libdbus-1-dev libudev-dev libasound2-dev libpulse-dev \
#       libvulkan-dev
# Plus DXC (DirectX Shader Compiler with SPIR-V support) on PATH or via PS2X_DXC=/path/to/dxc.
#
# Usage:
#   ./build_linux.sh [us|jp|both]
set -euo pipefail

REGION="${1:-us}"
SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
PROJ_DIR="$(cd -- "$SCRIPT_DIR/../.." && pwd)"
RECOMP_DIR="${PS2RECOMP_DIR:-$(cd -- "$PROJ_DIR/../PS2Recomp" && pwd)}"

if [[ ! -f "$RECOMP_DIR/CMakeLists.txt" ]]; then
    echo "Error: PS2Recomp not found at $RECOMP_DIR (set PS2RECOMP_DIR=/path/to/PS2Recomp)." >&2
    exit 1
fi

CC_BIN="${CC:-clang}"
CXX_BIN="${CXX:-clang++}"
JOBS="${JOBS:-$(nproc)}"
DXC_ARG=()
if [[ -n "${PS2X_DXC:-}" ]]; then
    DXC_ARG=("-DPS2X_DXC=${PS2X_DXC}")
fi

build_one() {
    local tag="$1"
    local gen_dir="$2"
    local runner_src="$3"
    local runner_inc="$4"
    local build_dir="$5"
    local jp_flag="$6"

    if [[ ! -d "$gen_dir" ]]; then
        echo "Error: generated directory missing: $gen_dir" >&2
        exit 1
    fi

    echo "[$tag] Syncing generated sources & overrides..."
    mkdir -p "$runner_src" "$runner_inc"
    rm -f "$runner_src"/*.cpp "$runner_src"/*.h "$runner_inc"/ps2_recompiled_*.h
    cp "$gen_dir"/*.cpp "$runner_src"/
    cp "$PROJ_DIR/overrides"/*.cpp "$PROJ_DIR/overrides"/*.h "$runner_src"/
    if ls "$gen_dir"/*.h >/dev/null 2>&1; then
        cp "$gen_dir"/*.h "$runner_inc"/
    fi

    echo "[$tag] Configuring CMake ($build_dir)..."
    cmake -S "$RECOMP_DIR" -B "$build_dir" -G Ninja \
        -DCMAKE_BUILD_TYPE=Release \
        -DCMAKE_C_COMPILER="$CC_BIN" \
        -DCMAKE_CXX_COMPILER="$CXX_BIN" \
        -DPS2X_ENABLE_LTO=OFF \
        -DPS2X_ENABLE_AGRESSIVE_LOGS=OFF \
        -DPS2X_BUILD_ANALYZER=OFF \
        -DPS2X_BUILD_RECOMP=OFF \
        -DPS2X_BUILD_STUDIO=OFF \
        -DPS2X_BUILD_TEST=OFF \
        -DSFEXA_REGION_JP="$jp_flag" \
        -DSFEXA_RUNNER_SRC_DIR="$runner_src" \
        -DSFEXA_RUNNER_INC_DIR="$runner_inc" \
        "${DXC_ARG[@]}"

    echo "[$tag] Building runner ($JOBS jobs)..."
    cmake --build "$build_dir" --target ps2EntryRunner -- -j "$JOBS"
}

case "$REGION" in
    us)
        build_one "US" "$PROJ_DIR/generated" \
            "$RECOMP_DIR/ps2xRuntime/src/runner" \
            "$RECOMP_DIR/ps2xRuntime/include" \
            "$RECOMP_DIR/out/build-linux-us" OFF
        ;;
    jp)
        build_one "JP" "$PROJ_DIR/generated_jp" \
            "$RECOMP_DIR/ps2xRuntime/src/runner_jp" \
            "$RECOMP_DIR/ps2xRuntime/include_jp" \
            "$RECOMP_DIR/out/build-linux-jp" ON
        ;;
    both)
        build_one "US" "$PROJ_DIR/generated" \
            "$RECOMP_DIR/ps2xRuntime/src/runner" \
            "$RECOMP_DIR/ps2xRuntime/include" \
            "$RECOMP_DIR/out/build-linux-us" OFF
        build_one "JP" "$PROJ_DIR/generated_jp" \
            "$RECOMP_DIR/ps2xRuntime/src/runner_jp" \
            "$RECOMP_DIR/ps2xRuntime/include_jp" \
            "$RECOMP_DIR/out/build-linux-jp" ON
        ;;
    *)
        echo "Usage: $0 [us|jp|both]" >&2
        exit 1
        ;;
esac

echo "[OK] Linux build complete."
