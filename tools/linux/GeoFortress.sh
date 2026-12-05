#!/usr/bin/env bash
# Project Geo-Fortress — Experimental Linux / Steam Deck Launcher
# Usage:
#   ./GeoFortress.sh [path/to/SLUS_215.67 | path/to/SLPM_666.46 | path/to/disc_dir | path/to/game.iso | path/to/game.chd]
#   ./GeoFortress.sh --prepare --game=<path>   (RecompLauncher setup hook)
#   ./GeoFortress.sh --play                    (RecompLauncher launch hook)
#   ./GeoFortress.sh --download-upscalers      (Download official Linux NVIDIA DLSS 3/4/4.5 library into upscalers/; AMD FSR 3.1 is built-in)
#   ./GeoFortress.sh --check-gpu               (Print Vulkan GPU / driver compatibility report)
set -euo pipefail

SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
cd "$SCRIPT_DIR"

# Ensure bundled shared libraries (if any) next to the script are found
export LD_LIBRARY_PATH="$SCRIPT_DIR${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"

US_ELF_SHA256="82e4a390a0865699db094be1518bdb5b70994ba3e8c9d001c5cd626bff3afee3"
JP_ELF_SHA256="bc5ee157fa4e61e34895652ec623754ec2bf5787b28b30ac8e060f2257882548"

MODE="standalone"
GAME_ARG=""
POSITIONAL_ARG=""

while [[ $# -gt 0 ]]; do
    case "$1" in
        --prepare)
            MODE="prepare"
            shift
            ;;
        --play)
            MODE="play"
            shift
            ;;
        --download-upscalers)
            MODE="download_upscalers"
            shift
            ;;
        --check-gpu)
            MODE="check_gpu"
            shift
            ;;
        --game=*)
            GAME_ARG="${1#--game=}"
            shift
            ;;
        --game)
            if [[ $# -ge 2 ]]; then
                GAME_ARG="$2"
                shift 2
            else
                shift
            fi
            ;;
        *)
            if [[ -z "$POSITIONAL_ARG" ]]; then
                POSITIONAL_ARG="$1"
            fi
            shift
            ;;
    esac
done

RECOMP_DATA="${RECOMPLAUNCHER_DATA:-}"
UNDER_RECOMP="${RECOMPLAUNCHER:-0}"

if [[ "$MODE" == "check_gpu" ]]; then
    PROBE_BIN=""
    if [[ -x "$SCRIPT_DIR/ps2EntryRunner" ]]; then
        PROBE_BIN="$SCRIPT_DIR/ps2EntryRunner"
    elif [[ -x "$SCRIPT_DIR/ps2EntryRunner_jp" ]]; then
        PROBE_BIN="$SCRIPT_DIR/ps2EntryRunner_jp"
    fi
    if [[ -z "$PROBE_BIN" ]]; then
        echo "Error: ps2EntryRunner binary not found in $SCRIPT_DIR" >&2
        exit 1
    fi
    exec "$PROBE_BIN" --check-gpu
fi

if [[ "$MODE" == "download_upscalers" ]]; then
    UPS_DIR="$SCRIPT_DIR/upscalers"
    mkdir -p "$UPS_DIR"
    if ! command -v curl >/dev/null 2>&1; then
        echo "Error: curl is required to download upscaler libraries." >&2
        exit 1
    fi
    TAG="$(curl -fsSL -H 'User-Agent: Project-GeoFortress' 'https://api.github.com/repos/NVIDIA/DLSS/releases/latest' | sed -n 's/.*"tag_name"[[:space:]]*:[[:space:]]*"\([^"]*\)".*/\1/p' | head -n 1 || true)"
    [[ -n "$TAG" ]] || TAG="v310.9.16"
    VER="${TAG#v}"
    LIB_NAME="libnvidia-ngx-dlss.so.${VER}"
    URL="https://raw.githubusercontent.com/NVIDIA/DLSS/${TAG}/lib/Linux_x86_64/rel/${LIB_NAME}"
    echo "Downloading official NVIDIA DLSS ${TAG} (${LIB_NAME}) into ${UPS_DIR}..."
    curl -fL --progress-bar "$URL" -o "$UPS_DIR/$LIB_NAME"
    ln -sf "$LIB_NAME" "$UPS_DIR/libnvidia-ngx-dlss.so"
    RR_NAME="libnvidia-ngx-dlssd.so.${VER}"
    RR_URL="https://raw.githubusercontent.com/NVIDIA/DLSS/${TAG}/lib/Linux_x86_64/rel/${RR_NAME}"
    if curl -fL --progress-bar "$RR_URL" -o "$UPS_DIR/$RR_NAME" 2>/dev/null; then
        ln -sf "$RR_NAME" "$UPS_DIR/libnvidia-ngx-dlssd.so"
        echo "Done: $UPS_DIR/$LIB_NAME + $UPS_DIR/$RR_NAME"
    else
        rm -f "$UPS_DIR/$RR_NAME"
        echo "Done: $UPS_DIR/$LIB_NAME"
    fi
    exit 0
fi

show_error() {
    local msg="$1"
    echo "Error: $msg" >&2
    if [[ "$UNDER_RECOMP" != "1" && "$MODE" == "standalone" && -n "${DISPLAY:-}${WAYLAND_DISPLAY:-}" && "${SteamDeck:-0}" != "1" ]]; then
        if command -v zenity >/dev/null 2>&1; then
            zenity --error --title="Project Geo-Fortress" --text="$msg" 2>/dev/null || true
        elif command -v kdialog >/dev/null 2>&1; then
            kdialog --error "$msg" --title "Project Geo-Fortress" 2>/dev/null || true
        fi
    fi
}

find_elf_in_dir() {
    local dir="$1"
    for cand in SLUS_215.67 SLPM_666.46 slus_215.67 slpm_666.46; do
        if [[ -f "$dir/$cand" ]]; then
            printf '%s\n' "$dir/$cand"
            return 0
        fi
    done
    return 1
}

resolve_cue_image() {
    local cue="$1"
    local cue_dir
    cue_dir="$(cd -- "$(dirname -- "$cue")" && pwd)"
    local target=""
    while IFS= read -r line || [[ -n "$line" ]]; do
        line="${line%$'\r'}"
        if [[ "$line" =~ ^[[:space:]]*FILE[[:space:]]+\"([^\"]+)\" ]]; then
            target="${BASH_REMATCH[1]}"
            break
        elif [[ "$line" =~ ^[[:space:]]*FILE[[:space:]]+([^[:space:]]+) ]]; then
            target="${BASH_REMATCH[1]}"
            break
        fi
    done < "$cue"
    if [[ -n "$target" && -f "$cue_dir/$target" ]]; then
        printf '%s\n' "$cue_dir/$target"
        return 0
    fi
    return 1
}

extract_disc_image() {
    local img="$1"
    local dest="$2"
    local tool="$SCRIPT_DIR/GeoChdTool"
    if [[ ! -x "$tool" ]]; then
        show_error "GeoChdTool not found next to GeoFortress.sh; cannot extract $img."
        return 1
    fi
    local lower="${img,,}"
    if [[ "$lower" == *.cue ]]; then
        local resolved
        if ! resolved="$(resolve_cue_image "$img")"; then
            show_error "Could not locate binary image referenced by CUE sheet: $img"
            return 1
        fi
        img="$resolved"
        lower="${img,,}"
    fi
    local mode=""
    if [[ "$lower" == *.chd ]]; then
        mode="--extract-chd"
    elif [[ "$lower" == *.iso || "$lower" == *.bin || "$lower" == *.img ]]; then
        mode="--extract-iso"
    else
        show_error "Unsupported disc image format: $img (expected .iso, .chd, .bin/.cue, or extracted folder)."
        return 1
    fi
    mkdir -p "$dest"
    if [[ "$MODE" != "prepare" ]]; then
        echo "[GeoFortress] Extracting disc image: $img -> $dest"
    fi
    if ! "$tool" "$mode" "$img" "$dest"; then
        show_error "Failed to extract disc image: $img"
        return 1
    fi
    if [[ "$MODE" != "prepare" ]]; then
        echo "[GeoFortress] Extraction complete."
    fi
    return 0
}

verify_and_write_install_json() {
    local game_dir="$1"
    local elf_path
    elf_path="$(find_elf_in_dir "$game_dir" || true)"
    if [[ -z "$elf_path" ]]; then
        echo "Shining Force EXA executable (SLUS_215.67 or SLPM_666.46) was not found in extracted data." >&2
        return 2
    fi
    local elf_name
    elf_name="$(basename -- "$elf_path")"
    local elf_upper="${elf_name^^}"
    local serial="SLUS-21567"
    local region="NTSC-U"
    local expected_hash="$US_ELF_SHA256"
    if [[ "$elf_upper" == "SLPM_666.46" ]]; then
        serial="SLPM-66646"
        region="NTSC-J"
        expected_hash="$JP_ELF_SHA256"
    fi
    local actual_hash="$expected_hash"
    if command -v sha256sum >/dev/null 2>&1; then
        actual_hash="$(sha256sum "$elf_path" | awk '{print tolower($1)}')"
        if [[ "$actual_hash" != "$expected_hash" ]]; then
            echo "Unsupported or modified executable ($elf_name). Expected original $serial ($region) disc." >&2
            return 2
        fi
    fi
    printf '{"schema":1,"game":"%s","region":"%s","elf":"%s","elfSha256":"%s"}\n' \
        "$serial" "$region" "$elf_name" "$actual_hash" > "$game_dir/install.json"
    return 0
}

# ── RecompLauncher --prepare mode ────────────────────────────────────────────
if [[ "$MODE" == "prepare" ]]; then
    TARGET_GAME_DIR="${RECOMP_DATA:+$RECOMP_DATA/game}"
    TARGET_GAME_DIR="${TARGET_GAME_DIR:-$SCRIPT_DIR/data}"

    if [[ -f "$TARGET_GAME_DIR/install.json" ]] && find_elf_in_dir "$TARGET_GAME_DIR" >/dev/null 2>&1; then
        echo "progress 1 Already built"
        exit 0
    fi

    SRC="${GAME_ARG:-$POSITIONAL_ARG}"
    if [[ -z "$SRC" ]]; then
        echo "Game files are missing. Please select your Shining Force EXA (SLUS-21567 / SLPM-66646) copy again." >&2
        exit 1
    fi

    echo "progress 0.05 Checking Shining Force EXA disc copy..."
    STAGING_DIR="${TARGET_GAME_DIR}.staging.$$"
    rm -rf "$STAGING_DIR"
    mkdir -p "$STAGING_DIR"

    prep_rc=0
    if [[ -d "$SRC" ]]; then
        echo "progress 0.15 Copying extracted Shining Force EXA disc files..."
        cp -a "$SRC/." "$STAGING_DIR/" || prep_rc=$?
    elif [[ -f "$SRC" ]]; then
        echo "progress 0.15 Extracting Shining Force EXA disc image..."
        extract_disc_image "$SRC" "$STAGING_DIR" >&2 || prep_rc=$?
    else
        echo "Selected game path does not exist: $SRC" >&2
        prep_rc=1
    fi

    if [[ $prep_rc -ne 0 ]]; then
        rm -rf "$STAGING_DIR"
        exit "$prep_rc"
    fi

    echo "progress 0.90 Verifying extracted disc files..."
    if ! verify_and_write_install_json "$STAGING_DIR"; then
        rm -rf "$STAGING_DIR"
        exit 2
    fi

    rm -rf "$TARGET_GAME_DIR"
    mkdir -p "$(dirname -- "$TARGET_GAME_DIR")"
    mv "$STAGING_DIR" "$TARGET_GAME_DIR"
    echo "progress 1 Ready"
    exit 0
fi

# ── Locate ELF (RecompLauncher --play or standalone) ─────────────────────────
ELF_PATH=""
if [[ -n "$RECOMP_DATA" ]]; then
    ELF_PATH="$(find_elf_in_dir "$RECOMP_DATA/game" || true)"
    if [[ -z "$ELF_PATH" ]]; then
        echo "Shining Force EXA disc files (SLUS_215.67 or SLPM_666.46) were not found in $RECOMP_DATA/game." >&2
        exit 2
    fi
else
    if [[ -n "$POSITIONAL_ARG" ]]; then
        arg="$POSITIONAL_ARG"
        if [[ -f "$arg" ]]; then
            lower_arg="${arg,,}"
            if [[ "$lower_arg" == *.iso || "$lower_arg" == *.chd || "$lower_arg" == *.bin || "$lower_arg" == *.cue || "$lower_arg" == *.img ]]; then
                extract_disc_image "$arg" "$SCRIPT_DIR/data"
                ELF_PATH="$(find_elf_in_dir "$SCRIPT_DIR/data" || true)"
            else
                ELF_PATH="$arg"
            fi
        elif [[ -d "$arg" ]]; then
            ELF_PATH="$(find_elf_in_dir "$arg" || true)"
        fi
    fi

    if [[ -z "$ELF_PATH" ]]; then
        for dir in "$SCRIPT_DIR/data" "$SCRIPT_DIR"; do
            ELF_PATH="$(find_elf_in_dir "$dir" || true)"
            [[ -n "$ELF_PATH" ]] && break
        done
    fi

    # Auto-extract a .chd or .iso placed inside ./data/ or next to GeoFortress.sh
    if [[ -z "$ELF_PATH" ]]; then
        shopt -s nullglob nocaseglob
        IMAGES=("$SCRIPT_DIR/data/"*.chd "$SCRIPT_DIR/data/"*.iso "$SCRIPT_DIR/"*.chd "$SCRIPT_DIR/"*.iso)
        shopt -u nullglob nocaseglob
        if [[ ${#IMAGES[@]} -ge 1 ]]; then
            extract_disc_image "${IMAGES[0]}" "$SCRIPT_DIR/data"
            ELF_PATH="$(find_elf_in_dir "$SCRIPT_DIR/data" || true)"
        fi
    fi

    if [[ -z "$ELF_PATH" ]]; then
        show_error "Could not find Shining Force EXA disc files (SLUS_215.67 or SLPM_666.46).

Place your .iso, .chd, or extracted disc files into:
  $SCRIPT_DIR/data/

Then run ./GeoFortress.sh again."
        exit 2
    fi
fi

ELF_NAME="$(basename -- "$ELF_PATH")"
RUNNER="$SCRIPT_DIR/ps2EntryRunner"
if [[ "${ELF_NAME^^}" == "SLPM_666.46" ]]; then
    RUNNER="$SCRIPT_DIR/ps2EntryRunner_jp"
fi

if [[ ! -x "$RUNNER" ]]; then
    show_error "Runner binary not found or not executable: $RUNNER"
    exit 1
fi

# ── Paths, saves, cache & settings sync for RecompLauncher ───────────────────
RUNNER_INI="${RUNNER}.settings.ini"
EXT_INI=""
LOG_DIR="$SCRIPT_DIR/logs"

if [[ -n "$RECOMP_DATA" ]]; then
    SAVES_DIR="$RECOMP_DATA/saves"
    CACHE_DIR="$RECOMP_DATA/cache"
    LOG_DIR="$RECOMP_DATA/logs"
    EXT_INI="$RECOMP_DATA/ps2EntryRunner.settings.ini"

    mkdir -p "$SAVES_DIR/mc0" "$SAVES_DIR/mc1" "$SAVES_DIR/states" "$CACHE_DIR" "$LOG_DIR"
    export PS2X_MC_ROOT="$SAVES_DIR"
    export PS2X_STATE_DIR="$SAVES_DIR/states"
    export PS2X_GSN_PIPELINE_CACHE="$CACHE_DIR"
    export PS2X_PGS_PIPELINE_CACHE="$CACHE_DIR/pipeline_cache.bin"

    if [[ -f "$EXT_INI" ]]; then
        cp -f "$EXT_INI" "$RUNNER_INI"
    fi

    RECOMP_MODE="${RECOMPLAUNCHER_MODE:-}"
    if [[ "${RECOMP_MODE,,}" == "bigpicture" ]]; then
        if [[ ! -f "$RUNNER_INI" ]] || ! grep -qi '^PS2X_WINDOW_MODE=' "$RUNNER_INI" 2>/dev/null; then
            export PS2X_WINDOW_MODE="${PS2X_WINDOW_MODE:-borderless}"
        fi
    fi
fi

# Default baseline (all heavy / experimental features strictly OFF; .settings.ini overrides these)
export PS2X_GS_BACKEND="${PS2X_GS_BACKEND:-engine}"
export PS2X_60FPS="${PS2X_60FPS:-1}"
export PS2X_TARGET_FPS="${PS2X_TARGET_FPS:-60}"
export PS2X_DYNAMIC_FPS="${PS2X_DYNAMIC_FPS:-0}"
export PS2X_PT_MODE="${PS2X_PT_MODE:-0}"
export PS2X_PT_DENOISER="${PS2X_PT_DENOISER:-reblur}"
export PS2X_UPSCALER="${PS2X_UPSCALER:-off}"
export PS2X_UPSCALER_QUALITY="${PS2X_UPSCALER_QUALITY:-quality}"
export PS2X_DLSS_PRESET="${PS2X_DLSS_PRESET:-auto}"
export PS2X_DLSS_RR_PRESET="${PS2X_DLSS_RR_PRESET:-auto}"
export PS2X_UPSCALER_HUD="${PS2X_UPSCALER_HUD:-0}"
export PS2X_FRAME_GEN="${PS2X_FRAME_GEN:-off}"
export PS2X_PRESENT_PACING="${PS2X_PRESENT_PACING:-mailbox}"
export PS2X_PRESENT_FILTER="${PS2X_PRESENT_FILTER:-1}"
export PS2X_WINDOW_MODE="${PS2X_WINDOW_MODE:-borderless}"
export PS2X_LANG="${PS2X_LANG:-auto}"
export PS2X_PAD_PROMPTS="${PS2X_PAD_PROMPTS:-auto}"
export PS2X_HIDE_HUD="${PS2X_HIDE_HUD:-0}"

# Steam Deck (1280x800, 16:10) vs desktop Linux aspect, scale & perf bar defaults when not overridden
if [[ "${SteamDeck:-0}" == "1" ]]; then
    export PS2X_ASPECT="${PS2X_ASPECT:-16:10}"
    export PS2X_GSN_SCALE="${PS2X_GSN_SCALE:-2}"
    export PS2X_GSN_MSAA="${PS2X_GSN_MSAA:-1}"
    export PS2X_POST_AA="${PS2X_POST_AA:-off}"
    export PS2X_SHOW_FPS="${PS2X_SHOW_FPS:-bar}"
else
    export PS2X_ASPECT="${PS2X_ASPECT:-16:9}"
    export PS2X_GSN_SCALE="${PS2X_GSN_SCALE:-1}"
    export PS2X_SHOW_FPS="${PS2X_SHOW_FPS:-1}"
fi

# Rotate logs (keep last 5 runs)
mkdir -p "$LOG_DIR"
mapfile -t OLD_LOGS < <(ls -1t "$LOG_DIR"/run_*.log 2>/dev/null || true)
if [[ ${#OLD_LOGS[@]} -ge 5 ]]; then
    for old in "${OLD_LOGS[@]:4}"; do
        rm -f -- "$old"
    done
fi
LOG_FILE="$LOG_DIR/run_$(date +%Y%m%d_%H%M%S).log"

rc=0
while true; do
    set +e
    "$RUNNER" "$ELF_PATH" 2> >(tee "$LOG_FILE" >&2)
    rc=$?
    set -e
    if [[ -n "$EXT_INI" && -f "$RUNNER_INI" ]]; then
        cp -f "$RUNNER_INI" "$EXT_INI" || true
    fi
    if [[ $rc -eq 75 ]]; then
        continue
    fi
    break
done
exit "$rc"
