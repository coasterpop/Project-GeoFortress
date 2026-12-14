#!/usr/bin/env bash
# Project Geo-Fortress — Experimental Linux / Steam Deck Launcher
# Usage:
#   ./GeoFortress.sh [options] [path/to/SLUS_215.67 | path/to/SLPM_666.46 | path/to/disc_dir | path/to/game.iso | path/to/game.chd]
#   ./GeoFortress.sh --help                    (Show usage and options)
#   ./GeoFortress.sh --us | --jp | --region=us|jp
#   ./GeoFortress.sh --install-desktop         (Create ~/.local/share/applications/project-geofortress.desktop)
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
CLI_REGION=""
FORCE_DOWNLOAD=0

show_help() {
    cat <<'EOF'
Project Geo-Fortress — Linux x64 / Steam Deck Launcher

Usage:
  ./GeoFortress.sh [options] [disc-image-or-folder]

Options:
  -h, --help                Show this help text and exit
  --us                      Launch USA (NTSC-U / SLUS-21567) edition
  --jp                      Launch Japan (NTSC-J / SLPM-66646) edition
  --region=us|jp            Select region explicitly (overrides SFEXA_REGION)
  --install-desktop         Install desktop shortcut in ~/.local/share/applications/
  --download-upscalers      Download official Linux NVIDIA DLSS 3/4/4.5 libraries (--force to re-download)
  --check-gpu               Print Vulkan GPU / driver compatibility report
  --prepare --game=<path>   RecompLauncher disc preparation hook
  --play                    RecompLauncher launch hook

Paths (standalone):
  Game data:   ./data/game_us/ and ./data/game_jp/
  Settings:    ./config/ps2EntryRunner.settings.ini (+ .controls.ini)
  Saves:       ./mc0/, ./mc1/, ./states/
  Logs:        ./logs/
EOF
}

while [[ $# -gt 0 ]]; do
    case "$1" in
        -h|--help)
            show_help
            exit 0
            ;;
        --us)
            CLI_REGION="US"
            shift
            ;;
        --jp)
            CLI_REGION="JP"
            shift
            ;;
        --region=*)
            CLI_REGION="${1#--region=}"
            CLI_REGION="${CLI_REGION^^}"
            if [[ "$CLI_REGION" != "US" && "$CLI_REGION" != "JP" ]]; then
                echo "Error: invalid --region value '${1#--region=}' (expected 'us' or 'jp'). Run './GeoFortress.sh --help' for usage." >&2
                exit 2
            fi
            shift
            ;;
        --region)
            if [[ $# -lt 2 || "$2" == -* ]]; then
                echo "Error: --region requires an argument ('us' or 'jp'). Run './GeoFortress.sh --help' for usage." >&2
                exit 2
            fi
            CLI_REGION="${2^^}"
            if [[ "$CLI_REGION" != "US" && "$CLI_REGION" != "JP" ]]; then
                echo "Error: invalid --region value '$2' (expected 'us' or 'jp'). Run './GeoFortress.sh --help' for usage." >&2
                exit 2
            fi
            shift 2
            ;;
        --install-desktop)
            MODE="install_desktop"
            shift
            ;;
        --force)
            FORCE_DOWNLOAD=1
            shift
            ;;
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
            if [[ -z "$GAME_ARG" ]]; then
                echo "Error: --game= requires a path argument. Run './GeoFortress.sh --help' for usage." >&2
                exit 2
            fi
            shift
            ;;
        --game)
            if [[ $# -lt 2 || "$2" == -* ]]; then
                echo "Error: --game requires a path argument. Run './GeoFortress.sh --help' for usage." >&2
                exit 2
            fi
            GAME_ARG="$2"
            shift 2
            ;;
        --)
            shift
            if [[ $# -gt 0 && -z "$POSITIONAL_ARG" ]]; then
                POSITIONAL_ARG="$1"
            fi
            break
            ;;
        -*)
            echo "Error: unknown option '$1'. Run './GeoFortress.sh --help' for usage." >&2
            exit 2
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

if [[ "$MODE" == "install_desktop" ]]; then
    APPS_DIR="${XDG_DATA_HOME:-$HOME/.local/share}/applications"
    mkdir -p "$APPS_DIR"
    DESKTOP_FILE="$APPS_DIR/project-geofortress.desktop"
    # FreeDesktop Desktop Entry Spec applies general string unescaping before Exec double-quote unescaping:
    # \ -> \\\\, " -> \\", $ -> \\$, ` -> \\`, % -> %%.
    EXEC_ESC="${SCRIPT_DIR}/GeoFortress.sh"
    EXEC_ESC="${EXEC_ESC//\\/\\\\\\\\}"
    EXEC_ESC="${EXEC_ESC//\"/\\\\\"}"
    EXEC_ESC="${EXEC_ESC//\$/\\\\\$}"
    EXEC_ESC="${EXEC_ESC//\`/\\\\\`}"
    EXEC_ESC="${EXEC_ESC//%/%%}"
    PATH_ESC="${SCRIPT_DIR//\\/\\\\}"
    cat > "$DESKTOP_FILE" <<EOF
[Desktop Entry]
Type=Application
Name=Project Geo-Fortress
Comment=Shining Force EXA Native PC Port
Exec="${EXEC_ESC}"
Path=${PATH_ESC}
Terminal=false
Categories=Game;RolePlaying;
EOF
    chmod 0644 "$DESKTOP_FILE"
    echo "Installed desktop entry: $DESKTOP_FILE"
    exit 0
fi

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
    UPS_DIR="${RECOMP_DATA:+$RECOMP_DATA/upscalers}"
    UPS_DIR="${UPS_DIR:-$SCRIPT_DIR/upscalers}"
    mkdir -p "$UPS_DIR"
    if ! command -v curl >/dev/null 2>&1; then
        echo "Error: curl is required to download upscaler libraries." >&2
        exit 1
    fi
    has_nvidia=0
    if [[ -r /proc/driver/nvidia/version ]]; then
        has_nvidia=1
    elif command -v lspci >/dev/null 2>&1 && lspci 2>/dev/null | grep -qi 'nvidia'; then
        has_nvidia=1
    fi
    if [[ "$has_nvidia" -eq 0 ]]; then
        echo "Warning: No NVIDIA GPU / driver detected. NVIDIA DLSS requires an NVIDIA RTX GPU (AMD FSR 3.1 is already built into Linux binaries)." >&2
    fi
    TAG="$(curl -fsSL -H 'User-Agent: Project-GeoFortress' 'https://api.github.com/repos/NVIDIA/DLSS/releases/latest' | sed -n 's/.*"tag_name"[[:space:]]*:[[:space:]]*"\([^"]*\)".*/\1/p' | head -n 1 || true)"
    [[ -n "$TAG" ]] || TAG="v310.9.16"
    VER="${TAG#v}"
    is_valid_elf() {
        [[ -s "$1" && "$(head -c 4 "$1" 2>/dev/null | od -An -tx1 | tr -d ' \n')" == "7f454c46" ]]
    }
    LIB_NAME="libnvidia-ngx-dlss.so.${VER}"
    RR_NAME="libnvidia-ngx-dlssd.so.${VER}"
    NEED_SR=1
    NEED_RR=1
    if [[ "$FORCE_DOWNLOAD" -eq 0 ]] && is_valid_elf "$UPS_DIR/$LIB_NAME"; then
        NEED_SR=0
        ln -sf "$LIB_NAME" "$UPS_DIR/libnvidia-ngx-dlss.so"
    fi
    if [[ "$FORCE_DOWNLOAD" -eq 0 ]] && is_valid_elf "$UPS_DIR/$RR_NAME"; then
        NEED_RR=0
        ln -sf "$RR_NAME" "$UPS_DIR/libnvidia-ngx-dlssd.so"
    fi
    if [[ "$NEED_SR" -eq 0 && "$NEED_RR" -eq 0 ]]; then
        echo "NVIDIA DLSS ${TAG} (SR + RR) is already installed in ${UPS_DIR} (pass --force to re-download)."
        exit 0
    fi
    if [[ "$NEED_SR" -eq 1 ]]; then
        URL="https://raw.githubusercontent.com/NVIDIA/DLSS/${TAG}/lib/Linux_x86_64/rel/${LIB_NAME}"
        echo "Downloading official NVIDIA DLSS ${TAG} (${LIB_NAME}) into ${UPS_DIR}..."
        LIB_TMP="$UPS_DIR/${LIB_NAME}.tmp"
        rm -f "$LIB_TMP"
        if ! curl -fL --progress-bar "$URL" -o "$LIB_TMP" || ! is_valid_elf "$LIB_TMP"; then
            rm -f "$LIB_TMP"
            echo "Error: Failed to download valid ELF library ${LIB_NAME}." >&2
            exit 1
        fi
        mv -f "$LIB_TMP" "$UPS_DIR/$LIB_NAME"
        ln -sf "$LIB_NAME" "$UPS_DIR/libnvidia-ngx-dlss.so"
    fi
    if [[ "$NEED_RR" -eq 1 ]]; then
        RR_URL="https://raw.githubusercontent.com/NVIDIA/DLSS/${TAG}/lib/Linux_x86_64/rel/${RR_NAME}"
        RR_TMP="$UPS_DIR/${RR_NAME}.tmp"
        rm -f "$RR_TMP"
        echo "Downloading official NVIDIA DLSS Ray Reconstruction ${TAG} (${RR_NAME})..."
        if curl -fL --progress-bar "$RR_URL" -o "$RR_TMP" && is_valid_elf "$RR_TMP"; then
            mv -f "$RR_TMP" "$UPS_DIR/$RR_NAME"
            ln -sf "$RR_NAME" "$UPS_DIR/libnvidia-ngx-dlssd.so"
            echo "Done: $UPS_DIR/$LIB_NAME + $UPS_DIR/$RR_NAME"
        else
            rm -f "$RR_TMP"
            echo "Warning: Failed to download valid DLSS Ray Reconstruction library (${RR_NAME}); DLSS Super Resolution is installed." >&2
            echo "Done: $UPS_DIR/$LIB_NAME"
        fi
    else
        echo "Done: $UPS_DIR/$LIB_NAME + $UPS_DIR/$RR_NAME"
    fi
    exit 0
fi

show_error() {
    local msg="$1"
    echo "Error: $msg" >&2
    if [[ "$UNDER_RECOMP" != "1" && "$MODE" == "standalone" && -n "${DISPLAY:-}${WAYLAND_DISPLAY:-}" && "${SteamDeck:-0}" != "1" ]]; then
        if command -v zenity >/dev/null 2>&1; then
            zenity --error --no-markup --title="Project Geo-Fortress" --text="$msg" 2>/dev/null || true
        elif command -v kdialog >/dev/null 2>&1; then
            kdialog --error "$msg" --title "Project Geo-Fortress" 2>/dev/null || true
        fi
    fi
}

find_elf_in_dir() {
    local dir="$1"
    local pref="${PREF_REGION:-${CLI_REGION:-${SFEXA_REGION:-}}}"
    local cands=(SLUS_215.67 SLPM_666.46 slus_215.67 slpm_666.46)
    if [[ "${pref^^}" == "JP" ]]; then
        cands=(SLPM_666.46 slpm_666.46 SLUS_215.67 slus_215.67)
    elif [[ "${pref^^}" == "US" ]]; then
        cands=(SLUS_215.67 slus_215.67 SLPM_666.46 slpm_666.46)
    fi
    for cand in "${cands[@]}"; do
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
    cue_dir="$(cd -- "$(dirname -- "$cue")" && pwd -P)"
    local target=""
    while IFS= read -r line || [[ -n "$line" ]]; do
        line="${line%$'\r'}"
        if [[ "$line" =~ ^[[:space:]]*[Ff][Ii][Ll][Ee][[:space:]]+\"([^\"]+)\" ]]; then
            target="${BASH_REMATCH[1]}"
            break
        elif [[ "$line" =~ ^[[:space:]]*[Ff][Ii][Ll][Ee][[:space:]]+([^[:space:]]+) ]]; then
            target="${BASH_REMATCH[1]}"
            break
        fi
    done < "$cue"
    [[ -n "$target" ]] || return 1
    target="${target//\\//}"
    # Reject absolute paths or parent-directory traversal
    if [[ "$target" == /* || "$target" == ".." || "$target" == "../"* || "$target" == *"/.." || "$target" == *"/../"* ]]; then
        return 1
    fi
    local candidate="$cue_dir/$target"
    if [[ ! -f "$candidate" ]]; then
        # Case-insensitive fallback lookup inside cue_dir for Windows-authored CUE sheets
        local want_base
        want_base="$(basename -- "$target")"
        want_base="${want_base,,}"
        local f
        for f in "$cue_dir"/*; do
            [[ -f "$f" ]] || continue
            local b
            b="$(basename -- "$f")"
            if [[ "${b,,}" == "$want_base" ]]; then
                candidate="$f"
                break
            fi
        done
    fi
    if [[ -f "$candidate" ]]; then
        local resolved_dir
        resolved_dir="$(cd -- "$(dirname -- "$candidate")" && pwd -P)"
        if [[ "$resolved_dir" == "$cue_dir" || "$resolved_dir" == "$cue_dir/"* ]]; then
            printf '%s\n' "$resolved_dir/$(basename -- "$candidate")"
            return 0
        fi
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
    if [[ "$UNDER_RECOMP" != "1" && "$MODE" == "standalone" && -n "${DISPLAY:-}${WAYLAND_DISPLAY:-}" && "${SteamDeck:-0}" != "1" ]] && command -v zenity >/dev/null 2>&1; then
        local ext_rc=0
        set +e
        ( trap '' PIPE; exec "$tool" "$mode" "$img" "$dest" ) | ( zenity --progress --no-markup --pulsate --auto-close --no-cancel --title="Project Geo-Fortress" --text="Extracting $(basename -- "$img")..." 2>/dev/null || true; cat >/dev/null )
        ext_rc=${PIPESTATUS[0]}
        set -e
        if [[ $ext_rc -ne 0 ]]; then
            show_error "Failed to extract disc image: $img"
            return 1
        fi
    else
        if ! "$tool" "$mode" "$img" "$dest"; then
            show_error "Failed to extract disc image: $img"
            return 1
        fi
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
        actual_hash="$(sha256sum -- "$elf_path" | awk '{sub(/^\\/, "", $1); print tolower($1)}')"
        if [[ "$actual_hash" != "$expected_hash" ]]; then
            echo "Unsupported or modified executable ($elf_name). Expected original $serial ($region) disc." >&2
            return 2
        fi
    fi
    printf '{"schema":1,"game":"%s","region":"%s","elf":"%s","elfSha256":"%s"}\n' \
        "$serial" "$region" "$elf_name" "$actual_hash" > "$game_dir/install.json"
    return 0
}

LAST_EXTRACTED_DIR=""

extract_into_data_dir() {
    local img="$1"
    local dest="$2"
    LAST_EXTRACTED_DIR=""
    mkdir -p "$dest"
    local staging="$dest/.staging.$$"
    rm -rf "$staging"
    mkdir -p "$staging"
    if ! extract_disc_image "$img" "$staging"; then
        rm -rf "$staging"
        return 1
    fi
    if ! verify_and_write_install_json "$staging"; then
        rm -rf "$staging"
        show_error "Disc verification failed for $img. Expected an original Shining Force EXA (SLUS-21567 or SLPM-66646) copy."
        return 2
    fi
    # Isolate US and JP into dedicated clean subdirs (game_us / game_jp) so regions never mix
    # and re-extraction replaces atomically without hitting 'Directory not empty' or touching user images in dest.
    local staged_elf staged_name target_dir
    staged_elf="$(find_elf_in_dir "$staging" || true)"
    staged_name="$(basename -- "${staged_elf:-SLUS_215.67}")"
    if [[ "${staged_name^^}" == "SLPM_666.46" ]]; then
        target_dir="$dest/game_jp"
    else
        target_dir="$dest/game_us"
    fi
    chmod -R u+w "$target_dir" 2>/dev/null || true
    rm -rf "$target_dir"
    mv "$staging" "$target_dir"
    LAST_EXTRACTED_DIR="$target_dir"
    return 0
}

# ── RecompLauncher --prepare mode ────────────────────────────────────────────
if [[ "$MODE" == "prepare" ]]; then
    SRC="${GAME_ARG:-$POSITIONAL_ARG}"
    if [[ -n "$RECOMP_DATA" ]]; then
        PREP_CHECK_DIRS=("$RECOMP_DATA/game")
    else
        PREP_CHECK_DIRS=("$SCRIPT_DIR/data/game_us" "$SCRIPT_DIR/data/game_jp" "$SCRIPT_DIR/data/game")
    fi
    for check_dir in "${PREP_CHECK_DIRS[@]}"; do
        if [[ -f "$check_dir/install.json" ]] && existing_elf="$(find_elf_in_dir "$check_dir" 2>/dev/null)"; then
            if [[ -z "$SRC" ]]; then
                echo "progress 1 Already built"
                exit 0
            fi
            if [[ -d "$SRC" ]] && src_elf="$(find_elf_in_dir "$SRC" 2>/dev/null)"; then
                ex_base="$(basename -- "$existing_elf")"
                src_base="$(basename -- "$src_elf")"
                if [[ "${ex_base^^}" == "${src_base^^}" ]]; then
                    echo "progress 1 Already built"
                    exit 0
                fi
            fi
        fi
    done

    if [[ -z "$SRC" ]]; then
        echo "Game files are missing. Please select your Shining Force EXA (SLUS-21567 / SLPM-66646) copy again." >&2
        exit 1
    fi

    echo "progress 0.05 Checking Shining Force EXA disc copy..."
    if [[ -n "$RECOMP_DATA" ]]; then
        STAGING_DIR="$RECOMP_DATA/game.staging.$$"
    else
        mkdir -p "$SCRIPT_DIR/data"
        STAGING_DIR="$SCRIPT_DIR/.prepare-staging.$$"
    fi
    rm -rf "$STAGING_DIR"
    mkdir -p "$STAGING_DIR"

    prep_rc=0
    if [[ -d "$SRC" ]]; then
        echo "progress 0.15 Copying extracted Shining Force EXA disc files..."
        SRC_REAL="$(cd -- "$SRC" && pwd -P)"
        DATA_REAL="$(cd -- "$SCRIPT_DIR/data" && pwd -P)"
        if [[ -z "$RECOMP_DATA" && "$SRC_REAL" == "$DATA_REAL" ]]; then
            # Avoid copying sibling installed region folders or disc images when --game=./data is passed directly.
            while IFS= read -r -d '' item; do
                base="$(basename -- "$item")"
                case "$base" in
                    game|game_us|game_jp|.prepare-staging.*|*.iso|*.ISO|*.chd|*.CHD|*.bin|*.BIN|*.cue|*.CUE|*.img|*.IMG) continue ;;
                esac
                cp -a "$item" "$STAGING_DIR/" || { prep_rc=$?; break; }
            done < <(find "$SRC" -mindepth 1 -maxdepth 1 -print0)
        else
            cp -a "$SRC/." "$STAGING_DIR/" || prep_rc=$?
        fi
        chmod -R u+w "$STAGING_DIR" 2>/dev/null || true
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

    if [[ -n "$RECOMP_DATA" ]]; then
        TARGET_GAME_DIR="$RECOMP_DATA/game"
    else
        staged_elf="$(find_elf_in_dir "$STAGING_DIR" || true)"
        staged_name="$(basename -- "${staged_elf:-SLUS_215.67}")"
        if [[ "${staged_name^^}" == "SLPM_666.46" ]]; then
            TARGET_GAME_DIR="$SCRIPT_DIR/data/game_jp"
        else
            TARGET_GAME_DIR="$SCRIPT_DIR/data/game_us"
        fi
    fi

    chmod -R u+w "$TARGET_GAME_DIR" 2>/dev/null || true
    rm -rf "$TARGET_GAME_DIR"
    mkdir -p "$(dirname -- "$TARGET_GAME_DIR")"
    mv "$STAGING_DIR" "$TARGET_GAME_DIR"
    echo "progress 1 Ready"
    exit 0
fi

# ── Locate ELF (RecompLauncher --play or standalone) ─────────────────────────
ELF_PATH=""
PREF_REGION="${CLI_REGION:-${SFEXA_REGION:-}}"
PREF_REGION="${PREF_REGION^^}"
if [[ -n "$RECOMP_DATA" ]]; then
    if [[ "$PREF_REGION" == "JP" && -d "$RECOMP_DATA/game_jp" ]]; then
        ELF_PATH="$(find_elf_in_dir "$RECOMP_DATA/game_jp" || true)"
    elif [[ "$PREF_REGION" == "US" && -d "$RECOMP_DATA/game_us" ]]; then
        ELF_PATH="$(find_elf_in_dir "$RECOMP_DATA/game_us" || true)"
    fi
    if [[ -z "$ELF_PATH" ]]; then
        ELF_PATH="$(find_elf_in_dir "$RECOMP_DATA/game" || true)"
    fi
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
                extract_into_data_dir "$arg" "$SCRIPT_DIR/data"
                if [[ -n "$LAST_EXTRACTED_DIR" && -d "$LAST_EXTRACTED_DIR" ]]; then
                    ELF_PATH="$(find_elf_in_dir "$LAST_EXTRACTED_DIR" || true)"
                fi
                if [[ -z "$ELF_PATH" ]]; then
                    for cand_dir in "$SCRIPT_DIR/data/game_us" "$SCRIPT_DIR/data/game_jp" "$SCRIPT_DIR/data"; do
                        [[ -d "$cand_dir" ]] || continue
                        ELF_PATH="$(find_elf_in_dir "$cand_dir" || true)"
                        [[ -n "$ELF_PATH" ]] && break
                    done
                fi
            else
                ELF_PATH="$arg"
            fi
        elif [[ -d "$arg" ]]; then
            ELF_PATH="$(find_elf_in_dir "$arg" || true)"
        fi
    fi

    # Auto-extract any unextracted disc images (.chd, .iso, .cue, .bin, .img) placed inside ./data/ or next to GeoFortress.sh
    if [[ -z "$ELF_PATH" ]]; then
        HAS_EXISTING_US=""
        HAS_EXISTING_JP=""
        [[ -d "$SCRIPT_DIR/data/game_us" ]] && HAS_EXISTING_US="$(find_elf_in_dir "$SCRIPT_DIR/data/game_us" || true)"
        [[ -d "$SCRIPT_DIR/data/game_jp" ]] && HAS_EXISTING_JP="$(find_elf_in_dir "$SCRIPT_DIR/data/game_jp" || true)"
        HAS_EXISTING_ANY="$HAS_EXISTING_US$HAS_EXISTING_JP"
        if [[ -z "$HAS_EXISTING_ANY" ]]; then
            for cand_dir in "$SCRIPT_DIR/data" "$SCRIPT_DIR/data/game" "$SCRIPT_DIR"; do
                [[ -d "$cand_dir" ]] || continue
                tmp_elf="$(find_elf_in_dir "$cand_dir" || true)"
                if [[ -n "$tmp_elf" ]]; then HAS_EXISTING_ANY="$tmp_elf"; break; fi
            done
        fi

        if [[ -z "$HAS_EXISTING_ANY" ]]; then
            shopt -s nullglob nocaseglob
            RAW_IMAGES=(
                "$SCRIPT_DIR/data/"*.chd "$SCRIPT_DIR/data/"*.iso "$SCRIPT_DIR/data/"*.cue "$SCRIPT_DIR/data/"*.bin "$SCRIPT_DIR/data/"*.img
                "$SCRIPT_DIR/"*.chd "$SCRIPT_DIR/"*.iso "$SCRIPT_DIR/"*.cue "$SCRIPT_DIR/"*.bin "$SCRIPT_DIR/"*.img
            )
            shopt -u nullglob nocaseglob
            IMAGES=()
            for cand in "${RAW_IMAGES[@]}"; do
                [[ -f "$cand" ]] || continue
                cand_base="$(basename -- "$cand")"
                cand_lower="${cand_base,,}"
                # Skip known extracted PS2 game data files so partial/corrupt data folders are never misidentified as disc images
                if [[ "$cand_lower" == "dirinfo.bin" || "$cand_lower" == "modules.bin" || "$cand_lower" == ioprp*.img ]]; then
                    continue
                fi
                # Avoid extracting a .bin + .cue pair twice when a sibling .cue shares the same basename
                if [[ "$cand_lower" == *.bin ]]; then
                    cand_dir="$(dirname -- "$cand")"
                    cand_stem="${cand_lower%.bin}"
                    has_sibling_cue=0
                    for cue_cand in "${RAW_IMAGES[@]}"; do
                        [[ -f "$cue_cand" ]] || continue
                        cue_base="$(basename -- "$cue_cand")"
                        cue_lower="${cue_base,,}"
                        if [[ "$cue_lower" == "${cand_stem}.cue" && "$(dirname -- "$cue_cand")" == "$cand_dir" ]]; then
                            has_sibling_cue=1
                            break
                        fi
                    done
                    if [[ "$has_sibling_cue" -eq 1 ]]; then
                        continue
                    fi
                fi
                if [[ "$cand_lower" != *.cue ]]; then
                    cand_size="$(stat -c%s "$cand" 2>/dev/null || echo 0)"
                    if (( cand_size < 104857600 )); then
                        continue
                    fi
                fi
                IMAGES+=("$cand")
            done
            if [[ ${#IMAGES[@]} -ge 1 ]]; then
                for img_cand in "${IMAGES[@]}"; do
                    extract_into_data_dir "$img_cand" "$SCRIPT_DIR/data" || true
                done
            fi
        fi

        # Desktop region picker when both game_us and game_jp exist and no flag/env was passed
        US_ELF=""
        JP_ELF=""
        [[ -d "$SCRIPT_DIR/data/game_us" ]] && US_ELF="$(find_elf_in_dir "$SCRIPT_DIR/data/game_us" || true)"
        [[ -d "$SCRIPT_DIR/data/game_jp" ]] && JP_ELF="$(find_elf_in_dir "$SCRIPT_DIR/data/game_jp" || true)"
        if [[ -z "$PREF_REGION" && -n "$US_ELF" && -n "$JP_ELF" && "$UNDER_RECOMP" != "1" && -n "${DISPLAY:-}${WAYLAND_DISPLAY:-}" && "${SteamDeck:-0}" != "1" ]]; then
            PICKED_REG=""
            if command -v zenity >/dev/null 2>&1; then
                PICKED_REG="$(zenity --list --radiolist --no-markup --title="Project Geo-Fortress" --text="Both regions are installed. Choose which edition to launch:" --column="" --column="Region" --column="Edition" TRUE "US" "NTSC-U (USA / SLUS-21567)" FALSE "JP" "NTSC-J (Japan / SLPM-66646)" --print-column=2 2>/dev/null || true)"
                [[ -z "$PICKED_REG" ]] && exit 0
                PREF_REGION="${PICKED_REG^^}"
            elif command -v kdialog >/dev/null 2>&1; then
                PICKED_REG="$(kdialog --menu "Both regions are installed. Choose which edition to launch:" US "NTSC-U (USA / SLUS-21567)" JP "NTSC-J (Japan / SLPM-66646)" --title "Project Geo-Fortress" 2>/dev/null || true)"
                [[ -z "$PICKED_REG" ]] && exit 0
                PREF_REGION="${PICKED_REG^^}"
            fi
        fi

        SEARCH_DIRS=("$SCRIPT_DIR/data" "$SCRIPT_DIR/data/game" "$SCRIPT_DIR/data/game_us" "$SCRIPT_DIR/data/game_jp" "$SCRIPT_DIR")
        if [[ "$PREF_REGION" == "JP" ]]; then
            SEARCH_DIRS=("$SCRIPT_DIR/data/game_jp" "$SCRIPT_DIR/data/game" "$SCRIPT_DIR/data" "$SCRIPT_DIR/data/game_us" "$SCRIPT_DIR")
        elif [[ "$PREF_REGION" == "US" ]]; then
            SEARCH_DIRS=("$SCRIPT_DIR/data/game_us" "$SCRIPT_DIR/data/game" "$SCRIPT_DIR/data" "$SCRIPT_DIR/data/game_jp" "$SCRIPT_DIR")
        fi
        for dir in "${SEARCH_DIRS[@]}"; do
            [[ -d "$dir" ]] || continue
            ELF_PATH="$(find_elf_in_dir "$dir" || true)"
            [[ -n "$ELF_PATH" ]] && break
        done
    fi

    # Offer desktop disc picker on first run if no disc data was found
    if [[ -z "$ELF_PATH" && "$UNDER_RECOMP" != "1" && "$MODE" == "standalone" && -n "${DISPLAY:-}${WAYLAND_DISPLAY:-}" && "${SteamDeck:-0}" != "1" ]]; then
        PICKED_DISC=""
        if command -v zenity >/dev/null 2>&1; then
            PICKED_DISC="$(zenity --file-selection --title="Select Shining Force EXA disc image (.iso, .chd, .bin, .cue)" --file-filter="Disc images (*.iso *.chd *.bin *.cue *.img) | *.iso *.ISO *.chd *.CHD *.bin *.BIN *.cue *.CUE *.img *.IMG" 2>/dev/null || true)"
        elif command -v kdialog >/dev/null 2>&1; then
            PICKED_DISC="$(kdialog --getopenfilename "$HOME" "*.iso *.chd *.bin *.cue *.img|PS2 Disc Images" --title "Select Shining Force EXA disc image" 2>/dev/null || true)"
        fi
        if [[ -n "$PICKED_DISC" && -f "$PICKED_DISC" ]]; then
            extract_into_data_dir "$PICKED_DISC" "$SCRIPT_DIR/data"
            if [[ -n "$LAST_EXTRACTED_DIR" && -d "$LAST_EXTRACTED_DIR" ]]; then
                ELF_PATH="$(find_elf_in_dir "$LAST_EXTRACTED_DIR" || true)"
            fi
        elif [[ -n "${DISPLAY:-}${WAYLAND_DISPLAY:-}" ]] && (command -v zenity >/dev/null 2>&1 || command -v kdialog >/dev/null 2>&1); then
            exit 0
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

# ── Paths, saves, cache & settings sync (RecompLauncher + standalone config/) ─
RUNNER_INI="${RUNNER}.settings.ini"
EXT_INI=""
LOG_DIR="$SCRIPT_DIR/logs"

if [[ -n "$RECOMP_DATA" ]]; then
    SAVES_DIR="$RECOMP_DATA/saves"
    CACHE_DIR="$RECOMP_DATA/cache"
    LOG_DIR="$RECOMP_DATA/logs"
    EXT_INI="$RECOMP_DATA/ps2EntryRunner.settings.ini"

    mkdir -p "$SAVES_DIR/mc0" "$SAVES_DIR/mc1" "$SAVES_DIR/states" "$RECOMP_DATA/screenshots" "$CACHE_DIR" "$LOG_DIR"
    export PS2X_MC_ROOT="$SAVES_DIR"
    export PS2X_STATE_DIR="$SAVES_DIR/states"
    export PS2X_SCREENSHOT_DIR="$RECOMP_DATA/screenshots"
    export PS2X_GSN_PIPELINE_CACHE="$CACHE_DIR"
    export PS2X_PGS_PIPELINE_CACHE="$CACHE_DIR/pipeline_cache.bin"
    export PS2X_UPSCALER_DIR="$RECOMP_DATA/upscalers"

    # Point the runner directly at RecompLauncher's writable settings INI so $SCRIPT_DIR can remain strictly read-only.
    if [[ ! -f "$EXT_INI" && -f "$RUNNER_INI" ]]; then
        cp -f "$RUNNER_INI" "$EXT_INI" || true
    fi
    # Migrate existing controls.ini alongside settings.ini if present (never create an empty file).
    RUNNER_CONTROLS="${RUNNER}.controls.ini"
    EXT_CONTROLS="$RECOMP_DATA/ps2EntryRunner.controls.ini"
    if [[ ! -f "$EXT_CONTROLS" && -f "$RUNNER_CONTROLS" ]]; then
        cp -f "$RUNNER_CONTROLS" "$EXT_CONTROLS" || true
    fi
    export PS2X_SETTINGS_FILE="$EXT_INI"

    RECOMP_MODE="${RECOMPLAUNCHER_MODE:-}"
    if [[ "${RECOMP_MODE,,}" == "bigpicture" ]]; then
        if [[ ! -f "$EXT_INI" ]] || ! grep -qi '^PS2X_WINDOW_MODE=' "$EXT_INI" 2>/dev/null; then
            export PS2X_WINDOW_MODE="${PS2X_WINDOW_MODE:-borderless}"
        fi
    fi
else
    # Standalone Linux / Steam Deck: keep user settings inside ./config/ so extracting
    # a newer release archive over an existing folder never wipes settings or controls.
    CONFIG_DIR="$SCRIPT_DIR/config"
    mkdir -p "$CONFIG_DIR"
    EXT_INI="$CONFIG_DIR/ps2EntryRunner.settings.ini"
    EXT_CONTROLS="$CONFIG_DIR/ps2EntryRunner.controls.ini"

    if [[ ! -f "$EXT_INI" ]]; then
        for legacy_ini in "$RUNNER_INI" "$SCRIPT_DIR/ps2EntryRunner.settings.ini" "$SCRIPT_DIR/ps2EntryRunner_jp.settings.ini"; do
            if [[ -f "$legacy_ini" ]]; then
                cp -f "$legacy_ini" "$EXT_INI" || true
                break
            fi
        done
    fi
    if [[ ! -f "$EXT_CONTROLS" ]]; then
        for legacy_ctrl in "${RUNNER}.controls.ini" "$SCRIPT_DIR/ps2EntryRunner.controls.ini" "$SCRIPT_DIR/ps2EntryRunner_jp.controls.ini"; do
            if [[ -f "$legacy_ctrl" ]]; then
                cp -f "$legacy_ctrl" "$EXT_CONTROLS" || true
                break
            fi
        done
    fi
    if [[ ! -f "$CONFIG_DIR/.config_schema_v090" ]]; then
        for legacy_mark in "$SCRIPT_DIR/.config_schema_v090" "$SCRIPT_DIR/.config_schema_v090_jp"; do
            if [[ -f "$legacy_mark" ]]; then
                cp -f "$legacy_mark" "$CONFIG_DIR/.config_schema_v090" || true
                break
            fi
        done
    fi
    export PS2X_SETTINGS_FILE="$EXT_INI"
fi

migrate_ini_v090() {
    local ini_file="$1"
    local marker_file="$2"
    if [[ -f "$marker_file" || ! -f "$ini_file" || ! -w "$ini_file" ]]; then
        return 0
    fi
    local cfg_ver
    cfg_ver="$(grep -E '^PS2X_CONFIG_VERSION=' "$ini_file" 2>/dev/null | tail -n 1 | cut -d= -f2- | tr -d '[:space:]' || true)"
    if [[ ! "$cfg_ver" =~ ^[0-9]+$ ]] || (( cfg_ver < 2 )); then
        local saved_lang bak_ini
        saved_lang="$(grep -E '^PS2X_LANG=' "$ini_file" 2>/dev/null | tail -n 1 | cut -d= -f2- | tr -d '[:space:]' | tr '[:upper:]' '[:lower:]' || true)"
        case "$saved_lang" in
            auto|en|ru|ja|es|fr|pt|zh) ;;
            *) saved_lang="auto" ;;
        esac
        bak_ini="${ini_file%.ini}.v08.bak"
        [[ ! -f "$bak_ini" ]] && cp -f "$ini_file" "$bak_ini" 2>/dev/null || true
        cat > "${ini_file}.tmp" <<EOF
# Default settings for Project Geo-Fortress (Linux / Steam Deck, migrated to v0.9.0).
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
PS2X_FPS_POS=top_right
PS2X_FRAME_GEN=off
PS2X_GSN_ANISO=1
PS2X_GSN_MSAA=1
PS2X_GSN_SPRITE_FILTER=0
PS2X_GS_BACKEND=engine
PS2X_HIDE_HUD=0
PS2X_INPUT_PRESET=classic
PS2X_LANG=${saved_lang}
PS2X_MOUSE_AIM=off
PS2X_MUTE_BG=1
PS2X_NATIVE_BLUR=1
PS2X_OUTLINES=1
PS2X_PAD_PROMPTS=auto
PS2X_PAUSE_MENU=auto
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
        mv -f "${ini_file}.tmp" "$ini_file"
    fi
    printf 'v0.9.0\n' > "$marker_file" 2>/dev/null || true
}

# ── One-time v0.9.0 cache & settings migration (preserves saves, game data, upscalers & PS2X_LANG) ──
if [[ "${PS2X_SKIP_CONFIG_MIGRATION:-0}" != "1" ]]; then
    if [[ -n "$RECOMP_DATA" ]]; then
        ACTIVE_CACHE_DIR="$CACHE_DIR"
    else
        ACTIVE_CACHE_DIR="$SCRIPT_DIR"
    fi

    if [[ -w "$ACTIVE_CACHE_DIR" && ! -f "$ACTIVE_CACHE_DIR/.cache_schema_v090" ]]; then
        if [[ -n "$RECOMP_DATA" ]]; then
            rm -f -- "$ACTIVE_CACHE_DIR"/*.cache "$ACTIVE_CACHE_DIR"/*.bin 2>/dev/null || true
        else
            rm -f -- "$ACTIVE_CACHE_DIR/sfexa_geo_pipeline.cache" "$ACTIVE_CACHE_DIR/pipeline_cache.bin" 2>/dev/null || true
        fi
        printf 'v0.9.0\n' > "$ACTIVE_CACHE_DIR/.cache_schema_v090" 2>/dev/null || true
    fi

    if [[ -n "$RECOMP_DATA" ]]; then
        migrate_ini_v090 "$EXT_INI" "$(dirname -- "$EXT_INI")/.config_schema_v090"
    else
        migrate_ini_v090 "$EXT_INI" "$CONFIG_DIR/.config_schema_v090"
    fi
fi

# Default baseline (all heavy / experimental features strictly OFF; .settings.ini overrides these)
export PS2X_GS_BACKEND="${PS2X_GS_BACKEND:-engine}"
export PS2X_60FPS="${PS2X_60FPS:-1}"
export PS2X_TARGET_FPS="${PS2X_TARGET_FPS:-60}"
export PS2X_DYNAMIC_FPS="${PS2X_DYNAMIC_FPS:-0}"
export PS2X_PT_MODE="${PS2X_PT_MODE:-0}"
export PS2X_RT_QUALITY="${PS2X_RT_QUALITY:-high}"
export PS2X_PT_DENOISER="${PS2X_PT_DENOISER:-reblur}"
export PS2X_UPSCALER="${PS2X_UPSCALER:-off}"
export PS2X_UPSCALER_QUALITY="${PS2X_UPSCALER_QUALITY:-quality}"
export PS2X_DLSS_PRESET="${PS2X_DLSS_PRESET:-auto}"
export PS2X_DLSS_RR_PRESET="${PS2X_DLSS_RR_PRESET:-auto}"
export PS2X_UPSCALER_HUD="${PS2X_UPSCALER_HUD:-0}"
export PS2X_FRAME_GEN="${PS2X_FRAME_GEN:-off}"
export PS2X_PRESENT_PACING="${PS2X_PRESENT_PACING:-mailbox}"
export PS2X_PRESENT_FILTER="${PS2X_PRESENT_FILTER:-1}"
export PS2X_SHARPEN="${PS2X_SHARPEN:-0}"
export PS2X_WINDOW_MODE="${PS2X_WINDOW_MODE:-borderless}"
export PS2X_LANG="${PS2X_LANG:-auto}"
export PS2X_THEME="${PS2X_THEME:-light}"
export PS2X_PAD_PROMPTS="${PS2X_PAD_PROMPTS:-auto}"
export PS2X_HIDE_HUD="${PS2X_HIDE_HUD:-0}"
export PS2X_MUTE_BG="${PS2X_MUTE_BG:-1}"
export PS2X_PAUSE_MENU="${PS2X_PAUSE_MENU:-auto}"
export PS2X_FPS_POS="${PS2X_FPS_POS:-top_right}"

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

# Let GeoFortress.sh own exit-code-75 restarts so RecompLauncher settings stay synced across restarts/renderer switches.
export SFEXA_LAUNCHER_HANDOFF=1

# Cap log file growth at 16 MB + 64-line tail ring buffer (matches Windows launcher) while echoing live stdout.
bounded_log_tee() {
    local logfile="$1"
    if command -v awk >/dev/null 2>&1; then
        SFEXA_LOGFILE="$logfile" awk -v maxb=16777216 -v cap=64 '
            BEGIN { out = ENVIRON["SFEXA_LOGFILE"]; bytes = 0; trunc = 0; head = 0; cnt = 0 }
            {
                print $0
                fflush()
                n = length($0) + 1
                if (!trunc && bytes + n <= maxb) {
                    print $0 >> out
                    fflush(out)
                    bytes += n
                } else {
                    if (!trunc) {
                        print "--- [GeoFortress] log capped at 16 MB; keeping last 64 lines ---" >> out
                        fflush(out)
                        trunc = 1
                    }
                    ring[head] = $0
                    head = (head + 1) % cap
                    if (cnt < cap) cnt++
                }
            }
            END {
                if (trunc && cnt > 0) {
                    print "--- [GeoFortress] tail (last " cnt " lines before exit) ---" >> out
                    start = (head - cnt + cap) % cap
                    for (i = 0; i < cnt; i++) {
                        print ring[(start + i) % cap] >> out
                    }
                }
                close(out)
            }
        '
    else
        tee -a "$logfile"
    fi
}

rc=0
restarts=0
while true; do
    set +e
    "$RUNNER" "$ELF_PATH" 2>&1 | bounded_log_tee "$LOG_FILE"
    rc=${PIPESTATUS[0]}
    set -e
    if [[ $rc -eq 75 ]]; then
        restarts=$((restarts + 1))
        if (( restarts > 16 )); then
            echo "[GeoFortress] Aborting after 16 consecutive restarts." | tee -a "$LOG_FILE" >&2
            break
        fi
        echo "[GeoFortress] Restarting runner (exit 75, attempt $restarts)..." | tee -a "$LOG_FILE"
        continue
    fi
    break
done
if [[ $rc -ne 0 ]]; then
    show_error "The game exited unexpectedly (code $rc).

Log file:
  $LOG_FILE"
fi
exit "$rc"
