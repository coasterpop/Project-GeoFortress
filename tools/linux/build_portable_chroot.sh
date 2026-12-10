#!/usr/bin/env bash
set -euo pipefail

export PKG_CONFIG_PATH="/opt/ffmpeg-static/lib/pkgconfig"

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
    -DPS2X_DXC=/opt/dxc/bin/dxc
    -DFETCHCONTENT_SOURCE_DIR_RAYLIB=/mnt/c/sfexa/PS2Recomp/out/build-clang/_deps/raylib-src
    -DFETCHCONTENT_SOURCE_DIR_SDL3=/mnt/c/sfexa/PS2Recomp/out/build-clang/_deps/sdl3-src
    -DFETCHCONTENT_SOURCE_DIR_IMGUI=/mnt/c/sfexa/PS2Recomp/out/build-clang/_deps/imgui-src
    -DFETCHCONTENT_SOURCE_DIR_PARALLEL_GS=/mnt/c/sfexa/PS2Recomp/out/build-clang/_deps/parallel_gs-src
    -DFETCHCONTENT_SOURCE_DIR_GSN_VMA=/mnt/c/sfexa/PS2Recomp/out/build-clang/_deps/gsn_vma-src
    -DFETCHCONTENT_SOURCE_DIR_GSN_VOLK=/mnt/c/sfexa/PS2Recomp/out/build-clang/_deps/gsn_volk-src
    -DFETCHCONTENT_SOURCE_DIR_GSN_VULKAN_HEADERS=/mnt/c/sfexa/PS2Recomp/out/build-clang/_deps/gsn_vulkan_headers-src
    -DFETCHCONTENT_SOURCE_DIR_ZSTD=/mnt/c/sfexa/PS2Recomp/out/build-clang/_deps/zstd-src
    -DFETCHCONTENT_UPDATES_DISCONNECTED=ON
)

echo "=== [1/2] Building portable US runner (glibc 2.35, static FFmpeg, -static-libstdc++, -msse4.2) ==="
cmake -S /mnt/c/sfexa/PS2Recomp -B /build-us "${DEPS_ARGS[@]}"
cmake --build /build-us --target ps2EntryRunner -- -j 16

echo "=== [2/2] Building portable JP runner (glibc 2.35, static FFmpeg, -static-libstdc++, -msse4.2) ==="
cmake -S /mnt/c/sfexa/PS2Recomp -B /build-jp "${DEPS_ARGS[@]}" \
    -DSFEXA_REGION_JP=ON \
    -DSFEXA_RUNNER_SRC_DIR=/mnt/c/sfexa/PS2Recomp/ps2xRuntime/src/runner_jp \
    -DSFEXA_RUNNER_INC_DIR=/mnt/c/sfexa/PS2Recomp/ps2xRuntime/include_jp
cmake --build /build-jp --target ps2EntryRunner -- -j 16

echo "=== [3/3] Building portable GeoChdTool (ISO/CHD extractor, glibc 2.35) ==="
cmake -S /mnt/c/sfexa/Project-GeoFortress/launcher/chd -B /build-chd \
    -G Ninja \
    -DCMAKE_BUILD_TYPE=Release \
    -DCMAKE_C_COMPILER=clang-15 \
    -DCMAKE_CXX_COMPILER=clang++-15 \
    -DCMAKE_C_FLAGS="-O2 -msse4.2" \
    -DCMAKE_CXX_FLAGS="-O2 -msse4.2" \
    -DCMAKE_EXE_LINKER_FLAGS="-fuse-ld=lld-15 -static-libstdc++ -static-libgcc -Wl,--as-needed -Wl,--gc-sections"
cmake --build /build-chd --target GeoChdTool -- -j 16

echo "=== Stripping & inspecting ==="
mkdir -p /mnt/c/sfexa/Project-GeoFortress/releases/linux-staging
cp -f /build-us/ps2xRuntime/ps2EntryRunner /mnt/c/sfexa/Project-GeoFortress/releases/linux-staging/ps2EntryRunner
cp -f /build-jp/ps2xRuntime/ps2EntryRunner_jp /mnt/c/sfexa/Project-GeoFortress/releases/linux-staging/ps2EntryRunner_jp
cp -f /build-chd/GeoChdTool /mnt/c/sfexa/Project-GeoFortress/releases/linux-staging/GeoChdTool
strip --strip-unneeded /mnt/c/sfexa/Project-GeoFortress/releases/linux-staging/ps2EntryRunner
strip --strip-unneeded /mnt/c/sfexa/Project-GeoFortress/releases/linux-staging/ps2EntryRunner_jp
strip --strip-unneeded /mnt/c/sfexa/Project-GeoFortress/releases/linux-staging/GeoChdTool
ls -lh /mnt/c/sfexa/Project-GeoFortress/releases/linux-staging/ps2EntryRunner* /mnt/c/sfexa/Project-GeoFortress/releases/linux-staging/GeoChdTool
ldd /mnt/c/sfexa/Project-GeoFortress/releases/linux-staging/ps2EntryRunner
ldd /mnt/c/sfexa/Project-GeoFortress/releases/linux-staging/ps2EntryRunner_jp
ldd /mnt/c/sfexa/Project-GeoFortress/releases/linux-staging/GeoChdTool
for unstripped in /build-us/ps2xRuntime/ps2EntryRunner /build-jp/ps2xRuntime/ps2EntryRunner_jp; do
    if ! nm "$unstripped" | grep -F 'ffxFsr3UpscalerContextCreate' >/dev/null; then
        echo "ERROR: built-in Linux FSR 3.1.4 symbol missing in $unstripped" >&2
        exit 1
    fi
done
for bin in /mnt/c/sfexa/Project-GeoFortress/releases/linux-staging/ps2EntryRunner /mnt/c/sfexa/Project-GeoFortress/releases/linux-staging/ps2EntryRunner_jp; do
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
readelf -V /mnt/c/sfexa/Project-GeoFortress/releases/linux-staging/ps2EntryRunner | grep -oE 'GLIBC_[0-9.]+' | sort -Vu | tail -n 5
readelf -V /mnt/c/sfexa/Project-GeoFortress/releases/linux-staging/ps2EntryRunner_jp | grep -oE 'GLIBC_[0-9.]+' | sort -Vu | tail -n 5
readelf -V /mnt/c/sfexa/Project-GeoFortress/releases/linux-staging/GeoChdTool | grep -oE 'GLIBC_[0-9.]+' | sort -Vu | tail -n 5
