<div align="center">

# Project Geo-Fortress

<img src="docs/shining-force-exa-banner.png" alt="Project Geo-Fortress — Shining Force EXA Recompiled" width="100%" />

Static recompilation and native PC port of _Shining Force EXA_ (PS2, Neverland / SEGA, 2007)

<p>
  <a href="CHANGELOG.md"><img src="https://img.shields.io/badge/version-0.8.1.1%20Beta-C88A2E?style=flat&labelColor=1C2128" alt="Version 0.8.1.1 Beta" /></a>
  <a href="https://github.com/coasterpop/Project-GeoFortress/releases"><img src="https://img.shields.io/badge/platform-Windows%20%26%20Linux%20x64-2F6F9F?style=flat&labelColor=1C2128" alt="Windows and Linux x64" /></a>
  <a href="#architecture"><img src="https://img.shields.io/badge/renderer-Vulkan%201.2%2B-A63A3A?style=flat&labelColor=1C2128&logo=vulkan&logoColor=white" alt="Vulkan 1.2+" /></a>
  <a href="#features"><img src="https://img.shields.io/badge/disc-USA%20%26%20Japan-2E7D5B?style=flat&labelColor=1C2128" alt="USA and Japan" /></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-GPL--3.0-5C6B7A?style=flat&labelColor=1C2128" alt="GPL-3.0" /></a>
</p>

<p>
  <a href="https://recomplauncher.com/game/project-geofortress"><picture><source media="(prefers-color-scheme: dark)" srcset="https://recomplauncher.com/assets/press/launcher/badge-light.svg"><img alt="Get it on RecompLauncher" src="https://recomplauncher.com/assets/press/launcher/badge-dark.svg" height="44"></picture></a>
</p>

<p>
  <a href="#screenshots">Screenshots</a> &nbsp;·&nbsp;
  <a href="#features">Features</a> &nbsp;·&nbsp;
  <a href="#quick-start">Quick Start</a> &nbsp;·&nbsp;
  <a href="#controls">Controls</a> &nbsp;·&nbsp;
  <a href="#architecture">Architecture</a> &nbsp;·&nbsp;
  <a href="#building-from-source">Build</a> &nbsp;·&nbsp;
  <a href="#roadmap">Roadmap</a>
</p>

</div>

---

> _Remember those late-era PS2 hidden gems you stumbled onto by chance and couldn't put down? Shining Force EXA is one of them — a gloriously chaotic Japanese hack-and-slash action RPG from Neverland and SEGA._
>
> **Why this game still hits different** — Caught in a relentless war between the human empire of Noswald and the demon empire of Fyrlandt, two young adventurers — brash swordsman Toma and sharp-tongued mage Cyrille — pull the legendary Shining Force sword and inherit a walking ancient citadel: the Geo-Fortress. One minute you're carving through swarms of monsters in a dungeon, chasing that next overpowered drop to upgrade back at camp; the next, the alarm goes off and you're swapping to the other hero to hold the fortress walls against a siege. It's fast, charming, endlessly replayable, and pure 2007 comfort food — now running natively on modern PCs at 60 FPS.

**Project Geo-Fortress** rebuilds _Shining Force EXA_ into a native x64 executable for Windows and Linux / Steam Deck on top of [PS2Recomp](https://github.com/ran-j/PS2Recomp). Emotion Engine game code and IOP sound drivers are statically recompiled to C++ and paired with a custom Vulkan 1.2+ Geo renderer drawing directly from engine-level geometry, textures, and UI.

> [!IMPORTANT]
> **Status** — `0.8.1.1 Beta`, playable at native 60 FPS on Windows x64 (plus an experimental Linux x64 / Steam Deck build) for both USA (`SLUS-21567`) and Japan (`SLPM-66646`) releases. Includes an optional experimental **Geo RT** prototype (hardware ray tracing) alongside AMD FSR 3.1/4 (with FSR 3.1 built in on Linux), NVIDIA DLSS 3/4/4.5, DLSS Ray Reconstruction, and DLSS Frame Generation (all disabled by default). See [CHANGELOG.md](CHANGELOG.md) for recent changes. A full start-to-finish playthrough has not been verified yet.

> [!WARNING]
> **Bring your own disc** — This repository and its releases contain no copyrighted game assets. You must supply your own USA (`SLUS-21567`) or Japan (`SLPM-66646`) copy of _Shining Force EXA_.

---

## Screenshots

<table>
  <tr>
    <td align="center" width="50%">
      <img src="docs/screenshots/fortress-16x9.jpg" alt="Geo-Fortress exterior in 16:9" width="100%" /><br />
      <sub><b>Geo-Fortress</b> — Native 16:9 widescreen</sub>
    </td>
    <td align="center" width="50%">
      <img src="docs/screenshots/combat-volcano-16x9.jpg" alt="Volcanic dungeon combat in 16:9" width="100%" /><br />
      <sub><b>Dungeon Combat</b> — 60 FPS with world-space gauges</sub>
    </td>
  </tr>
  <tr>
    <td align="center" width="50%">
      <img src="docs/screenshots/combat-field-16x9.jpg" alt="Overworld combat effects in 16:9" width="100%" /><br />
      <sub><b>Field Combat</b> — High-resolution scaling &amp; crisp HUD</sub>
    </td>
    <td align="center" width="50%">
      <img src="docs/screenshots/dialogue-jp-16x9.jpg" alt="Japanese version SLPM-66646 dialogue scene" width="100%" /><br />
      <sub><b>Japan Release (<code>SLPM-66646</code>)</b> — Dual-region parity</sub>
    </td>
  </tr>
</table>

<p align="center">
  <img src="docs/screenshots/fortress-hall-32x9.jpg" alt="Geo-Fortress main hall in 32:9 super-ultrawide" width="100%" /><br />
  <sub><b>32:9 Super-Ultrawide</b> — Expanded 3D viewport with unstretched HUD</sub>
</p>

<details>
<summary>More 32:9 screenshots</summary>
<br />
<p align="center">
  <img src="docs/screenshots/fortress-exterior-32x9.jpg" alt="Geo-Fortress exterior in 32:9 super-ultrawide" width="100%" /><br />
  <sub><b>Geo-Fortress Exterior</b> — 32:9</sub>
</p>
<p align="center">
  <img src="docs/screenshots/meadow-32x9.jpg" alt="Overworld meadow in 32:9 super-ultrawide" width="100%" /><br />
  <sub><b>Overworld Field</b> — 32:9</sub>
</p>
</details>

### Geo RT Preview Build

> [!NOTE]
> **Geo RT** is an early experimental prototype introduced in `0.8.0 Beta` to preview real-time Vulkan Ray Query shadows, reflections, ambient occlusion, and emissive GI alongside optional AMD FSR 3.1/4 (with FSR 3.1 built in on Linux), NVIDIA DLSS 3/4/4.5, DLSS Ray Reconstruction, and DLSS Frame Generation. It is disabled by default (zero overhead when off) and may pause for 1–2 seconds on first enable for warmup. Visual glitches and scene-specific edge cases are expected while in prototype stage.

<table>
  <tr>
    <td align="center" width="50%">
      <img src="docs/screenshots/v0.8.0/rt-off-1.jpg" alt="Dungeon crystal cavern — Geo RT Off" width="100%" /><br />
      <sub><b>Geo RT Off</b> — Standard Geo renderer</sub>
    </td>
    <td align="center" width="50%">
      <img src="docs/screenshots/v0.8.0/rt-on-1.jpg" alt="Dungeon crystal cavern — Geo RT On" width="100%" /><br />
      <sub><b>Geo RT On</b> — Emissive crystal GI, wet stone &amp; RT shadows</sub>
    </td>
  </tr>
  <tr>
    <td align="center" width="50%">
      <img src="docs/screenshots/v0.8.0/rt-off-5.jpg" alt="Geo-Fortress central fountain hall — Geo RT Off" width="100%" /><br />
      <sub><b>Geo RT Off</b> — Standard Geo renderer</sub>
    </td>
    <td align="center" width="50%">
      <img src="docs/screenshots/v0.8.0/rt-on-5.jpg" alt="Geo-Fortress central fountain hall — Geo RT On" width="100%" /><br />
      <sub><b>Geo RT On</b> — Marble reflections, contact AO &amp; translucent fountain</sub>
    </td>
  </tr>
</table>

---

## Features

- **Vulkan Geo Renderer** — Draws directly from game meshes, skinning, textures, and 2D producers. Supports live `1×–10×` (`~480p–~8K`) scaling, MSAA (up to `4×` scale for softer edges at lower resolutions), anisotropic filtering, FXAA/SMAA, native blur, anti-blur, model outlines, distance culling, draw distance scaling, sprite filtering, explicit Vulkan GPU selection, validated shader cache, and seamless switching with `paraLLEl-GS` (up to `16:9`) with automatic setting save/restore.
- **Geo RT & Upscaling** — Optional Vulkan Ray Query hardware ray tracing (soft shadows, reflections, contact AO, emissive GI, water reflections, and on-the-fly GPU PBR maps) paired with ReBLUR / NVIDIA DLSS Ray Reconstruction (`D/E/F` presets) / SVGF denoisers, AMD FSR 3.1/4 (with FSR 3.1 built in on Linux), NVIDIA DLSS 3/4/4.5 (CNN `E/F` & Transformer `K/L/M/J` presets), and NVIDIA DLSS Frame Generation / Multi-Frame Generation (2x/3x/4x), all off by default.
- **Widescreen & Ultrawide** — Live `4:3`, `16:10`, `16:9`, `21:9`, and `32:9` horizontal camera expansion. World-space gauges, damage numbers, and the large map extend to the full frame while HUD, portraits, and FMVs stay properly framed.
- **Native 60 FPS & Mailbox VSync** — 60 FPS rendering, camera, and animations with original game logic preserved (30 FPS remains selectable). Defaults to tear-free `Mailbox` VSync with a low-latency frame pacer, with `FIFO` and `Off` modes switchable live.
- **Dual-Region Support** — Full feature parity for USA (`SLUS-21567`) and Japan (`SLPM-66646`) releases, with automatic region detection and save import for both `BASLUS-21567` and `BISLPM-66646`.
- **In-Game Overlay & Quality of Life** — 6-tab overlay (`Display`, `Graphics`, `RT & Upscaling`, `Gameplay`, `States`, `System`) with a built-in save states manager (slots 1–9), instant intro skip (`Logos`, `Intro movie`, `All`), and lossless `F12` screenshots with automatic black-bar cropping.
- **Native Audio, Video & Input** — Recompiled IOP sound drivers on a 48 kHz 32-bit float host mixer with 8-tap Blackman-Harris Sinc interpolation (default), PS2 reverb, soft limiter, Dynamic Rate Control, live master volume, FFmpeg-decoded FMVs (`libmpeg` HLE), SDL3 controller support with rumble, file-backed memory cards, and cross-renderer savestates.
- **Launcher, Disc Installer & Save Import** — `GeoFortress.exe` verifies and extracts `.iso`, `.chd`, `.bin/.cue`, or disc folders without modifying source files, runs a pre-launch system compatibility check (including Geo RT / FSR / DLSS / FG readiness), imports PS2 saves (`.ps2`, `.mcd`, `.psu`, folder cards), and checks GitHub for updates.

---

## Quick Start

| Requirement | Details |
| --- | --- |
| **OS & GPU** | Windows 10 / 11 (64-bit) or Linux x64 / Steam Deck (experimental, glibc 2.35+ / SteamOS 3+) with a Vulkan 1.2+ GPU |
| **Game copy** | USA (`SLUS-21567`) or Japan (`SLPM-66646`) copy as `.iso`, `.chd`, `.bin`/`.cue`, or extracted folder |
| **Storage** | ~4.5 GB free for installed game data |
| **Input** | Any SDL3-compatible gamepad (with rumble) or keyboard |

<table>
  <tr>
    <td width="50%" valign="top">
      <b>Windows x64</b>
      <ol>
        <li>Download <code>ProjectGeoFortress-vX.Y.Z-Windows-x64.zip</code> from <a href="https://github.com/coasterpop/Project-GeoFortress/releases">Releases</a> and extract it to a writable folder.</li>
        <li>Run <code>GeoFortress.exe</code> and click <code>Play</code> (or <code>Settings → Install Image / Install Folder</code>).</li>
        <li>Select your USA (<code>SLUS-21567</code>) or Japan (<code>SLPM-66646</code>) image or folder, wait for verification and extraction, then launch.</li>
      </ol>
    </td>
    <td width="50%" valign="top">
      <b>Linux x64 / Steam Deck</b> <sub><i>(Experimental)</i></sub>
      <ol>
        <li>Download <code>ProjectGeoFortress-vX.Y.Z-Linux-x64-Experimental.tar.gz</code> from <a href="https://github.com/coasterpop/Project-GeoFortress/releases">Releases</a> and extract it to a writable folder.</li>
        <li>Place your <code>.iso</code> or <code>.chd</code> disc image in <code>data/</code> or pass it to <code>./GeoFortress.sh /path/to/disc.iso</code>.</li>
        <li><code>GeoFortress.sh</code> extracts it via <code>GeoChdTool</code> and starts the matching runner. See <code>README_LINUX.txt</code> inside the archive for Steam Deck setup.</li>
      </ol>
    </td>
  </tr>
</table>

> [!TIP]
> **Undub & upgrading** — Community Undub patches applied to a clean USA (`SLUS-21567`) Redump ISO (with the original executable intact) work out of the box. Releases are self-contained; keep `data/`, `saves/`, and `runtime/ps2EntryRunner.settings.ini` when updating.

---

## Controls

| Shortcut | Action |
| --- | --- |
| <kbd>R1</kbd> + <kbd>Select</kbd> &nbsp;/&nbsp; <kbd>Esc</kbd> &nbsp;/&nbsp; <kbd>F1</kbd> | Toggle in-game settings overlay |
| <kbd>Alt</kbd> + <kbd>Enter</kbd> | Toggle windowed / borderless fullscreen |
| <kbd>F3</kbd> | Cycle performance overlay (compact / detailed / off) |
| <kbd>F12</kbd> | Save lossless PNG screenshot to `screenshots/` |
| <kbd>M</kbd> | Toggle audio mute |
| <kbd>F5</kbd> / <kbd>F9</kbd> | Save / load savestate |
| <kbd>F6</kbd> / <kbd>F7</kbd> | Previous / next savestate slot |

Launcher and in-game settings stay synchronized in `ps2EntryRunner.settings.ini`.

---

## Architecture

Full breakdown: [notes/native_audit.md](notes/native_audit.md)

| Subsystem | Status | Implementation |
| --- | :---: | --- |
| **Game Code (EE)** | ✅ | Static C++ recompilation with inline direct calls (`JAL`, `J`, `JALR`, `JR`) |
| **Guest Threads** | ✅ | Host fiber per guest thread and interrupt handler |
| **EE Kernel & Timing** | ✅ | HLE kernel, host-clocked EE and IOP threads, dedicated VBlank thread |
| **Graphics** | ✅ | Custom Vulkan 1.2+ Geo renderer drawing directly from game meshes and 2D producers (`paraLLEl-GS` available live) |
| **Sound** | ✅ | Recompiled IOP sound drivers (`SNDF`, `CRI ADX`, `sdrdrv`) with native `libsd` and 48 kHz host mixer |
| **FMV / Movies** | ✅ | `libmpeg` HLE decoded on the host via FFmpeg |
| **Input & Saves** | ✅ | Host pad HLE (`libdbc` / `libpad2` / `libvib` with SDL3 rumble), file-backed memory cards, cross-renderer savestates |

---

## Building from Source

Prerequisites: Git, CMake, Python 3, and Visual Studio 2022 or 2026 (CMake 4.2+ for VS 2026) with Desktop development with C++ and C++ Clang (`clang-cl`, Ninja, `lld-link`). Ghidra 12.x + JDK 21 + [ghidra-emotionengine-reloaded](https://github.com/chaoticgd/ghidra-emotionengine-reloaded) are optional; a cleaned function map is already committed.

1. Place your disc files (`SLUS_215.67`, `SYSTEM.CNF`, `DIRIMAGE.DAT`, `dirinfo.bin`, `sfbgm.afs`, `ioprp310.img`, `modules.bin`) in `Desktop\Shining Force EXA`.
2. Run `tools\windows\setup.bat` to initialize `C:\sfexa` with pinned `PS2Recomp` and linked disc files.
3. Run `tools\windows\build.bat` to apply patches, recompile EE and IOP modules, and build `ps2EntryRunner.exe`.
4. Run `tools\windows\run_current.bat` to start the game.

<details>
<summary>Environment variables</summary>

Set before launch (values saved in `ps2EntryRunner.settings.ini` take precedence):

| Variable | Effect |
| --- | --- |
| `PS2X_60FPS=0` | Run at original 30 FPS |
| `PS2X_ASPECT=21:9` | Aspect ratio (`4:3`, `16:10`, `16:9`, `21:9`, `32:9`) |
| `PS2X_GSN_SCALE=1` | Internal resolution scale (`1` = ~480p to `10` = ~8K) |
| `PS2X_DRAW_DISTANCE=1` | Draw distance scale (`1` = PS2 default, `1.5`, `2`, `3`) |
| `PS2X_DISTANCE_CULLING=original` | Distance haze/culling (`original`, `match`, `light`, `off`) |
| `PS2X_OUTLINES=1` | Model outlines (`1` = Original PS2, `thin` = Thin HD, `0` = Off) |
| `PS2X_GSN_SPRITE_FILTER=0` | Sprite filtering (`0` = nearest default, `1` = bilinear) |
| `PS2X_GS_BACKEND=parallel` | Use `paraLLEl-GS` instead of the default Geo renderer |
| `PS2X_WINDOW_MODE=borderless` | Window mode (`windowed` or `borderless`) |
| `PS2X_PRESENT_PACING=mailbox` | VSync mode (`mailbox` default, `vsync` FIFO, `0` off / 60 Hz timer) |
| `PS2X_SKIP_INTRO=all` | Intro skip (`off` default, `logos`, `movie`, `all`) |
| `PS2X_PT_MODE=2` | Enable experimental Geo RT prototype (`0` = off default, `2` = on) |
| `PS2X_VK_GPU=auto` | Preferred Vulkan GPU adapter (`auto`, 0-based index, or device name substring) |
| `PS2X_PT_DENOISER=reblur` | Geo RT denoiser (`reblur` default, `dlss_rr`, `svgf`) |
| `PS2X_UPSCALER=dlss` | Temporal upscaler for Geo RT (`off` default, `fsr`, `dlss`) |
| `PS2X_UPSCALER_QUALITY=quality` | Upscaler quality (`native`, `quality`, `balanced`, `performance`, `ultra_performance`) |
| `PS2X_DLSS_PRESET=auto` | DLSS SR preset (`auto`, `k`, `l`, `m`, `j`, or DLSS 3 CNN `e`, `f`) |
| `PS2X_DLSS_RR_PRESET=auto` | DLSS Ray Reconstruction preset (`auto`, `d`, `e`, `f`) |
| `PS2X_FRAME_GEN=off` | NVIDIA DLSS Frame Generation (`off` default, `2x`, `3x`, `4x`) |
| `PS2X_NATIVE_BLUR=1` | Scale-matched native blur softness (`1` default, `0` off) |
| `PS2X_AUDIO_INTERP=sinc` | SPU2 voice interpolation (`sinc` default, `cubic`, `gaussian`) |
| `PS2X_AUDIO_MUTE=1` | Start muted (`M` toggles in-game) |
| `PS2X_IOP_NATIVE=0` | Run interpreted sound IRX instead of recompiled modules |
| `PS2X_SOUND_NATIVE=0` | Use disc `libsd` + SPU2 model instead of host mixer |
| `PS2X_PAD_HLE=0` | Route pad input through disc IRX / SIO2 |
| `PS2X_MOVIE_HLE=0` | Decode movies via IPU path instead of FFmpeg `libmpeg` HLE |

</details>

<details>
<summary>Repository layout & notes</summary>

| Path | Contents |
| --- | --- |
| `config/` | `ps2_recomp` configs, jump tables, cleaned Ghidra function maps |
| `overrides/` | Game-specific hooks (Geo renderer, 60 FPS, widescreen, pad/rumble/movie HLE) |
| `patches/` | Patch set applied on top of pinned `PS2Recomp` (`eb8688b`) — see [patches/README.md](patches/README.md) |
| `launcher/` | Windows WPF launcher (`GeoFortress.exe`), disc installer, `GeoChdTool` |
| `tools/` | IOP recompiler, screen-producer extractor, build/packaging scripts, test harnesses |
| `notes/` | Architecture and development notes |

Reference notes: [native_audit.md](notes/native_audit.md) · [disc.md](notes/disc.md) · [functions.md](notes/functions.md) · [engine_draw_map.md](notes/engine_draw_map.md) · [native_ee.md](notes/native_ee.md) · [native_iop_time.md](notes/native_iop_time.md)

</details>

---

## Roadmap

### Graphics & Rendering
- **Geo RT stabilization & polish** — Ongoing refinement of the experimental Geo RT prototype (lighting edge cases, material rules, and scene coverage across the full campaign).
- **Unlocked framerate (`120+ FPS`)** — Scene interpolation beyond 60 FPS while preserving original game timing.
- **D3D11 / OpenGL renderer backends** — Alternative Geo renderer backends alongside Vulkan 1.2+ for broader hardware support.
- **HD HUD & HD textures** — High-resolution interface elements, fonts, and texture replacement pipeline.
- ~~**Geo RT prototype, FSR 3.1/4, DLSS 4/4.5, DLSS RR & Frame Generation**~~ ✅ *(v0.8.0 Beta — experimental prototype)*
- ~~**Native blur & 8-tap Sinc audio engine**~~ ✅ *(v0.8.0 Beta)*
- ~~**Ultrawide screens (`16:10`, `21:9`, `32:9`)**~~ ✅ *(v0.7.1 Beta)*
- ~~**Draw distance scaling & crisp sprite filtering**~~ ✅ *(v0.7.2 Beta)*

### Platforms & Performance
- **Native Linux x64 / Steam Deck build** — Experimental build shipped in v0.7.7 Beta; real-hardware verification and AppImage packaging planned next.
- **Low-spec PC profile** — Lightweight preset tuned for older CPUs and integrated GPUs.

### Regions & Compatibility
- ~~**Japanese version (`SLPM-66646`) support**~~ ✅ *(v0.7.5 Beta — full NTSC-J parity with auto-detection)*
- ~~**Undub support**~~ ✅ *(community Undub patches on USA `SLUS-21567` work out of the box)*

### Quality of Life & QA
- ~~**Tabbed in-game menu & Save States manager**~~ ✅ *(v0.7.2 Beta)*
- ~~**Instant intro skip & `F12` screenshots**~~ ✅ *(v0.7.8 Beta)*
- **Full campaign verification** — End-to-end playthrough testing across all chapters, cutscenes, and bosses.

---

## Legal & License

Project Geo-Fortress is an independent, non-commercial fan project and is not affiliated with, endorsed by, sponsored by, or approved by SEGA Corporation or Neverland Co., Ltd. _Shining Force EXA_ © 2007 SEGA was developed by Neverland Co., Ltd. and published by SEGA. All trademarks, characters, logos, and original assets belong to their respective owners.

This repository and its releases do not contain or distribute copyrighted game binaries, disc data, or BIOS files. You must provide your own legally obtained USA (`SLUS-21567`) or Japan (`SLPM-66646`) copy of _Shining Force EXA_.

- **Project license** — Source code is licensed under GNU GPL v3.0 ([LICENSE](LICENSE)), matching [PS2Recomp](https://github.com/ran-j/PS2Recomp).
- **Third-party components** — [PS2Recomp](https://github.com/ran-j/PS2Recomp) (GPL-3.0), [libchdr](https://github.com/rtissera/libchdr) (BSD-3-Clause), SDL3 (zlib), FFmpeg (LGPL/GPL), Dear ImGui (MIT), paraLLEl-GS (MIT), and SMAA (MIT). Full license texts are included in `licenses/` in each release package.
