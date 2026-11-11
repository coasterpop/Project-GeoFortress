#!/usr/bin/env bash
# Recompiles the ELF and builds ps2EntryRunner with the Shining Force EXA code.
# Usage: tools/build_runner.sh [path to PS2Recomp] [Release|Debug]
set -euo pipefail
PROJ="$(cd "$(dirname "$0")/.." && pwd)"
RECOMP="${1:-$PROJ/../PS2Recomp}"
CFG="${2:-Release}"
RT="$RECOMP/ps2xRuntime"
cd "$PROJ"
# Pull first, then re-exec: bash reads scripts incrementally, so a pull that rewrites this
# file would otherwise make the running shell execute a shifted copy of it.
if [ -z "${SFEXA_PULLED:-}" ]; then
  git -C "$PROJ" pull --ff-only -q || echo "[warn] git pull failed"
  SFEXA_PULLED=1 exec "$PROJ/tools/build_runner.sh" "$@"
fi
# PS2Recomp = pinned commit + patches/ps2recomp-upstream-prs.patch + patches/sfexa-runtime.patch + patches/sfexa-gs-workload.patch
# + patches/sfexa-iop-native.patch (recompiled IOP sound drivers) + patches/sfexa-host-menu.patch (settings menu);
# re-applied only when any of them changes.
PIN=eb8688b2fd191129f103a39543002c005b33409c
PATCH="$PROJ/patches/ps2recomp-upstream-prs.patch"
PATCH2="$PROJ/patches/sfexa-runtime.patch"
PATCH3="$PROJ/patches/sfexa-gs-workload.patch"
PATCH4="$PROJ/patches/sfexa-iop-native.patch"
PATCH5="$PROJ/patches/sfexa-host-menu.patch"
PATCH6="$PROJ/patches/sfexa-native-ee.patch" # native EE threads (Windows fibers; other hosts keep the unwinding dispatcher)
MARK="$RECOMP/.sfexa-applied.patch"
COMBINED="$(mktemp)"
cat "$PATCH" "$PATCH2" "$PATCH3" "$PATCH4" "$PATCH5" "$PATCH6" > "$COMBINED"
if ! cmp -s "$COMBINED" "$MARK"; then
  echo "applying PS2Recomp patch set"
  git -C "$RECOMP" checkout -q --detach "$PIN"
  git -C "$RECOMP" checkout -q -- .
  # checkout keeps files a previous patch set added; apply would fail on them
  git -C "$RECOMP" clean -fdq -e ps2xRuntime/src/runner
  git -C "$RECOMP" apply --whitespace=nowarn "$PATCH"
  git -C "$RECOMP" apply --whitespace=nowarn "$PATCH2"
  git -C "$RECOMP" apply --whitespace=nowarn "$PATCH3"
  git -C "$RECOMP" apply --whitespace=nowarn "$PATCH4"
  git -C "$RECOMP" apply --whitespace=nowarn "$PATCH5"
  git -C "$RECOMP" apply --whitespace=nowarn "$PATCH6"
  cp "$COMBINED" "$MARK"
  cmake --build "$RECOMP/out/build" --target ps2_recomp ps2_analyzer -j"$(nproc)" > /dev/null
fi
rm -f "$COMBINED"
python3 -I tools/fix_ghidra_map.py config/ghidra/sfexa_functions.csv config/ghidra/sfexa_functions.fixed.csv --manual config/ghidra/manual_functions.csv --manual config/ghidra/pointer_functions.csv --manual config/ghidra/code_ref_functions.csv --elf game/SLUS_215.67
"$RECOMP/out/build/ps2xRecomp/ps2_recomp" config/sfexa.toml > notes/recomp.log 2>&1
echo "recomp: $(grep -c '\[error\]' notes/recomp.log || true) errors"
# Replace the runner sources with the generated code
# rsync --checksum: unchanged files keep their mtime -> only changed unity blocks are rebuilt
STAGE="$(mktemp -d)"
cp generated/*.cpp "$STAGE/"
if compgen -G "overrides/*.cpp" > /dev/null; then cp overrides/*.cpp "$STAGE/"; fi
if compgen -G "overrides/*.h" > /dev/null; then cp overrides/*.h "$STAGE/"; fi
rsync -a --checksum --delete --exclude main.cpp "$STAGE/" "$RT/src/runner/"
rsync -a --checksum generated/*.h "$RT/include/"
# Disc IRX modules (sound, pad, memory card) recompiled to C++ (tools/iop_recomp); used unless PS2X_IOP_NATIVE=0.
python3 -I tools/iop_recomp/iop_recomp.py generated/iop game/irx/10_SNDF_Driver.irx:sndf game/irx/09_CRI_ADX_Driver.irx:cri game/irx/07_sdr_driver.irx:sdrdrv game/irx/06_Sound_Device_Library.irx:libsd game/irx/00_sio2man.irx:sio2man game/irx/01_sio2d.irx:sio2d game/irx/02_Dbc_Manager.irx:dbcman game/irx/03_ds1o_d.irx:ds1o game/irx/04_mcman.irx:mcman game/irx/05_mcserv.irx:mcserv > /dev/null
mkdir -p "$RECOMP/ps2xIOP/src/native/generated"
rsync -a --checksum --delete --include "*.cpp" --exclude "*" generated/iop/ "$RECOMP/ps2xIOP/src/native/generated/"
rm -rf "$STAGE"
EXTRA=""
case "$(uname -s)" in Linux*|Darwin*) EXTRA="-DCMAKE_CXX_FLAGS=-msse4.2 -DCMAKE_C_FLAGS=-msse4.2";; esac
cmake -S "$RECOMP" -B "$RECOMP/out/build" -DCMAKE_BUILD_TYPE="$CFG" \
  -DPS2X_ENABLE_AGRESSIVE_LOGS="${SFEXA_TRACE:-OFF}" -DPS2X_ENABLE_RUNNER_UNITY_BUILD=ON -DPS2X_RUNNER_UNITY_BUILD_BATCH_SIZE=64 $EXTRA > /dev/null
cmake --build "$RECOMP/out/build" --config "$CFG" --target ps2EntryRunner -j"$(nproc)"
