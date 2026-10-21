#!/usr/bin/env bash
# Рекомпилирует ELF и собирает ps2EntryRunner с кодом Shining Force EXA.
# Использование: tools/build_runner.sh [путь к PS2Recomp] [Release|Debug]
set -euo pipefail
PROJ="$(cd "$(dirname "$0")/.." && pwd)"
RECOMP="${1:-$PROJ/../PS2Recomp}"
CFG="${2:-Release}"
RT="$RECOMP/ps2xRuntime"
cd "$PROJ"
git -C "$PROJ" pull --ff-only -q || echo "[warn] git pull failed"
python3 -I tools/fix_ghidra_map.py config/ghidra/sfexa_functions.csv config/ghidra/sfexa_functions.fixed.csv --manual config/ghidra/manual_functions.csv
"$RECOMP/out/build/ps2xRecomp/ps2_recomp" config/sfexa.toml > notes/recomp.log 2>&1
echo "recomp: $(grep -c '\[error\]' notes/recomp.log || true) errors"
# Подменяем код раннера сгенерированным
# rsync --checksum: неизменённые файлы сохраняют mtime -> пересобираются только изменённые unity-блоки
STAGE="$(mktemp -d)"
cp generated/*.cpp "$STAGE/"
if compgen -G "overrides/*.cpp" > /dev/null; then cp overrides/*.cpp "$STAGE/"; fi
rsync -a --checksum --delete --exclude main.cpp "$STAGE/" "$RT/src/runner/"
rsync -a --checksum generated/*.h "$RT/include/"
rm -rf "$STAGE"
EXTRA=""
case "$(uname -s)" in Linux*|Darwin*) EXTRA="-DCMAKE_CXX_FLAGS=-msse4.2 -DCMAKE_C_FLAGS=-msse4.2";; esac
cmake -S "$RECOMP" -B "$RECOMP/out/build" -DCMAKE_BUILD_TYPE="$CFG" \
  -DPS2X_ENABLE_RUNNER_UNITY_BUILD=ON -DPS2X_RUNNER_UNITY_BUILD_BATCH_SIZE=64 $EXTRA > /dev/null
cmake --build "$RECOMP/out/build" --config "$CFG" --target ps2EntryRunner -j"$(nproc)"
