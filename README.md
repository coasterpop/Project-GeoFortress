<div align="center">

# Project Geo-Fortress

Static recompilation and native PC port of _Shining Force EXA_ (PS2, Neverland / SEGA, 2007)

<p>
  <a href="CHANGELOG.md"><img src="https://img.shields.io/badge/version-0.9.2%20Beta-C88A2E?style=flat&labelColor=1C2128" alt="Version 0.9.2 Beta" /></a>
  <a href="https://github.com/coasterpop/Project-GeoFortress/releases"><img src="https://img.shields.io/badge/platform-Windows%20%26%20Linux%20x64-2F6F9F?style=flat&labelColor=1C2128" alt="Windows and Linux x64" /></a>
  <a href="#architecture"><img src="https://img.shields.io/badge/renderer-Vulkan%201.2%2B-A63A3A?style=flat&labelColor=1C2128&logo=vulkan&logoColor=white" alt="Vulkan 1.2+" /></a>
  <a href="#features"><img src="https://img.shields.io/badge/disc-USA%20%26%20Japan-2E7D5B?style=flat&labelColor=1C2128" alt="USA and Japan" /></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-GPL--3.0-5C6B7A?style=flat&labelColor=1C2128" alt="GPL-3.0" /></a>
</p>

<p>
  <a href="https://recomplauncher.com/game/project-geofortress"><picture><source media="(prefers-color-scheme: dark)" srcset="https://recomplauncher.com/assets/press/launcher/badge-light.svg"><img alt="Get it on RecompLauncher" src="https://recomplauncher.com/assets/press/launcher/badge-dark.svg" height="44"></picture></a>&nbsp;&nbsp;<a href="https://quiverlauncher.com/apps/shining-force-exa-project-geo-fortress"><img src="https://quiverlauncher.com/badges/available-on-quiver.png" alt="Available on Quiver Launcher" height="44" /></a>
</p>

<p>
  <a href="#geo-rt-showcase">Video</a> ·
  <a href="#screenshots">Screenshots</a> ·
  <a href="#features">Features</a> ·
  <a href="#quick-start">Quick Start</a> ·
  <a href="#controls">Controls</a> ·
  <a href="#architecture">Architecture</a> ·
  <a href="#building-from-source">Build</a> ·
  <a href="#roadmap">Roadmap</a>
</p>

</div>

---

<table>
  <tr>
    <td>
      <p><em>Back in 2007, Shining Force EXA slipped under almost everyone's radar as a late-era PS2 hidden gem. Underneath, it is an endlessly addictive Japanese hack-and-slash action RPG from Neverland and SEGA.</em></p>
      <p>Humans (Noswald) and demons (Fyrlandt) are locked in a brutal war until two young adventurers, Toma and Cyrille, claim the legendary Shining Force sword and awaken the Geo-Fortress, an ancient mobile stronghold. You switch between both heroes on the fly: raid dungeons and chase rare loot with one, defend the fortress walls from invading armies with the other. Pure late-PS2 magic, rebuilt to run natively on modern hardware at 60 FPS.</p>
    </td>
  </tr>
</table>

**Project Geo-Fortress** rebuilds _Shining Force EXA_ into a native x64 executable for Windows and Linux / Steam Deck on top of [PS2Recomp](https://github.com/ran-j/PS2Recomp). Emotion Engine game code and IOP sound drivers are statically recompiled to C++ and paired with a custom Vulkan 1.2+ Geo renderer drawing directly from engine-level geometry, textures, and UI.

> [!IMPORTANT]
> **Status** — `0.9.2 Beta`, playable on Windows x64 (plus an experimental Linux x64 / Steam Deck build) for both USA (`SLUS-21567`) and Japan (`SLPM-66646`) releases at native 60 FPS on a unified core Vulkan 1.2+ pipeline (resolving AMD GPU black-screen and AMD RDNA2 Geo RT pipeline issues), with optional 120/144/240 Hz 3D interpolation, Dynamic FPS, and `OpenSubdiv` geometry tessellation (`Characters` / `All` with one-time local L0 cache auto-bake). Includes the upgraded optional **Geo RT v2.2** renderer (`Normal` and `High` quality tiers) with `SVGF+` cross-vendor denoising, dynamic world & VFX orb lights, Water V2 with wet shorelines, BRDF V2 with skin SSS and rain wetness, foliage shadows/self-AO, dark-dungeon hero light, native keyboard & mouse controls with full remapping, AMD FSR 3.1/4 (with FSR 3.1.4 built in on Linux), NVIDIA DLSS 3/4/4.5, DLSS Ray Reconstruction, and hardware-gated DLSS Frame Generation (all optional features disabled by default). See [CHANGELOG.md](CHANGELOG.md) for recent changes. A full start-to-finish playthrough has not been verified yet.

> [!WARNING]
> **Bring your own disc** — This repository and its releases contain no copyrighted game assets. You must supply your own USA (`SLUS-21567`) or Japan (`SLPM-66646`) copy of _Shining Force EXA_.

---

## Geo RT Showcase

<p align="center">
  <a href="https://youtu.be/U5VAZos8LMg">
    <img src="https://img.youtube.com/vi/U5VAZos8LMg/maxresdefault.jpg" alt="Project Geo-Fortress — Geo RT v2.0 Showcase on YouTube" width="840" />
  </a><br />
  <sub><b>Watch on YouTube:</b> <a href="https://youtu.be/U5VAZos8LMg">Project Geo-Fortress — Geo RT v2.0 Showcase</a></sub>
</p>

**Geo RT v2.2 (`0.9.2 Beta`)** — Optional 5-pass wavefront Vulkan Ray Query pipeline (`Normal` and `High` quality tiers) driven by a 236-stage lighting database and a 2,820-material PBR database. Features universal dynamic world and VFX orb lights with ReSTIR direct shadows, dark-dungeon warm RT hero lighting, Water V2 (5 optical water classes, shore foam and wet shoreline bands, animated flow advection, feathered dungeon puddles, and 3D translucent icebergs), BRDF V2 (multi-scatter GGX, skin subsurface scattering, ray-traced sky-sheltered rain wetness and ripples, and native PS2 bloom), foliage shadows and self-AO, High-tier 2-ray architectural contact RTAO and 4-pass ray-traced volumetrics, and the upgraded `SVGF+` cross-vendor denoiser alongside NVIDIA DLSS Ray Reconstruction.

> [!NOTE]
> **Geo RT & Tessellation status** — Both Geo RT and `OpenSubdiv` geometry tessellation are disabled by default (`0.00 ms` / `0 B` overhead when off) and remain under active development. Visual edge cases still exist in specific scenes and continue to be refined across beta updates.

## Screenshots

### v0.9.2 Beta — Tessellation & Geo RT v2.2 (21:9)

<table>
  <tr>
    <td align="center" width="50%">
      <img src="docs/screenshots/v0.9.2/tessellation-off.jpg" alt="Tessellation Off" width="100%" /><br />
      <sub><b>Tessellation: Off</b></sub>
    </td>
    <td align="center" width="50%">
      <img src="docs/screenshots/v0.9.2/tessellation-on.jpg" alt="Tessellation On" width="100%" /><br />
      <sub><b>Tessellation: On</b></sub>
    </td>
  </tr>
  <tr>
    <td align="center" width="50%">
      <img src="docs/screenshots/v0.9.2/glacier-ice-reflections.jpg" alt="Glacier ice mirror reflections in Geo RT v2.2" width="100%" /><br />
      <sub><b>Glacier Ice</b> — Translucent ice refraction &amp; crisp character reflections</sub>
    </td>
    <td align="center" width="50%">
      <img src="docs/screenshots/v0.9.2/rain-wetness-flame.jpg" alt="Rain wetness, ripples and dynamic blue flame lighting in Geo RT v2.2" width="100%" /><br />
      <sub><b>Rain Wetness &amp; Dynamic VFX Lighting</b> — Sky-sheltered wet terrain, ripples &amp; RT shadows</sub>
    </td>
  </tr>
</table>

<p align="center">
  <img src="docs/screenshots/v0.9.2/dark-dungeon-hero-light.jpg" alt="Dark underground mine lit by warm RT hero lighting" width="100%" /><br />
  <sub><b>Dark-Dungeon Hero RT Lighting</b> — Automatic warm diffuse RT light &amp; shadows in pitch-dark caverns</sub>
</p>

<details>
<summary>More Geo RT screenshots (v0.9.0 Beta)</summary>
<br />
<table>
  <tr>
    <td align="center" width="50%">
      <img src="docs/screenshots/v0.9.0/geo-fortress-quarters.jpg" alt="Geo-Fortress living quarters in Geo RT v2" width="100%" /><br />
      <sub><b>Geo-Fortress Quarters</b> — GGX polished marble reflections &amp; architectural contact AO</sub>
    </td>
    <td align="center" width="50%">
      <img src="docs/screenshots/v0.9.0/geo-fortress-sanctum.jpg" alt="Geo-Fortress fire sanctum with ray-traced volumetrics" width="100%" /><br />
      <sub><b>Fire Sanctum</b> — High-tier ray-traced volumetric lighting &amp; torchlight reflections</sub>
    </td>
  </tr>
  <tr>
    <td align="center" width="50%">
      <img src="docs/screenshots/v0.9.0/river-bridge.jpg" alt="Stone bridge over clear river in Geo RT v2" width="100%" /><br />
      <sub><b>River Bridge</b> — Clear Beer-Lambert water, pillar reflections &amp; sunlit foliage</sub>
    </td>
    <td align="center" width="50%">
      <img src="docs/screenshots/v0.9.0/shallow-marsh-water.jpg" alt="Shallow freshwater marsh with caustics and reflections" width="100%" /><br />
      <sub><b>Shallow Water &amp; Caustics</b> — Snell refraction, depth absorption &amp; crisp surface reflections</sub>
    </td>
  </tr>
  <tr>
    <td align="center" width="50%">
      <img src="docs/screenshots/v0.9.0/dungeon-lightning-combat.jpg" alt="Dungeon combat with dynamic lightning spell lighting" width="100%" /><br />
      <sub><b>Dungeon Combat</b> — Dynamic emissive spell lighting &amp; wet-stone specular response</sub>
    </td>
    <td align="center" width="50%">
      <img src="docs/screenshots/v0.9.0/crystal-cavern.jpg" alt="Glowing blue crystal in wet cavern" width="100%" /><br />
      <sub><b>Crystal Cavern</b> — Emissive crystal GI, crystal refraction &amp; soft RT shadows</sub>
    </td>
  </tr>
</table>

<p align="center">
  <img src="docs/screenshots/v0.9.0/dungeon-orbs-ruins.jpg" alt="Ancient ruins lit by dual glowing orbs" width="100%" /><br />
  <sub><b>Ancient Ruins</b> — Multi-light ReSTIR direct illumination &amp; dual-orb emissive shadows</sub>
</p>
</details>

<details>
<summary>Classic Geo renderer screenshots (16:9 &amp; 32:9)</summary>
<br />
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
      <sub><b>Field Combat</b> — High-resolution scaling and crisp HUD</sub>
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
<p align="center">
  <img src="docs/screenshots/fortress-exterior-32x9.jpg" alt="Geo-Fortress exterior in 32:9 super-ultrawide" width="100%" /><br />
  <sub><b>Geo-Fortress Exterior</b> — 32:9</sub>
</p>
<p align="center">
  <img src="docs/screenshots/meadow-32x9.jpg" alt="Overworld meadow in 32:9 super-ultrawide" width="100%" /><br />
  <sub><b>Overworld Field</b> — 32:9</sub>
</p>
</details>

---

## Features

- **Vulkan 1.2+ Geo Renderer & Tessellation** — Draws directly from game meshes, skinning, textures, and 2D producers using cross-vendor SPIR-V 1.5 shaders. Supports live `1×–10×` scaling, optional `OpenSubdiv` geometry tessellation (`Off`, `Characters`, `All` with one-time local L0 world cache auto-bake), uniform MSAA `2x/4x/8x` outlines, live hardware anisotropic filtering (`1x..16x`), FXAA/SMAA, single-pass RCAS output sharpening with Lanczos/FSR 1.0 EASU, model outlines, draw distance and culling controls, plus live switching to `paraLLEl-GS` (up to `16:9`).
- **Geo RT v2.2 & Upscaling** — Optional hardware ray tracing (`Normal` and `High` tiers) with soft shadows, universal dynamic world & VFX orb lights, Water V2 + wet shorelines, BRDF V2 + skin SSS + rain wetness, foliage shadows/self-AO, dark-dungeon hero light, reflections, GI, refraction, RTAO, and volumetric lighting, denoised by `SVGF+` (default cross-vendor denoiser) or NVIDIA DLSS Ray Reconstruction. AMD FSR 3.1/4, NVIDIA DLSS 3/4/4.5, and live DLSS Frame Generation (`2x`–`4x` on Windows) work on both Classic Geo and Geo RT — all off by default.
- **Widescreen & Ultrawide** — Live `4:3`, `16:10`, `16:9`, `21:9`, and `32:9` aspect ratios with unstretched HUD, portraits, FMVs, and extended full-width `LargeMap` view.
- **60 FPS & High-FPS Interpolation** — Native 60 FPS gameplay (30 FPS optional, with 60 FPS spell/charge timing parity across USA & Japan), `120 / 144 / 240 Hz` and `Match Hz` 3D interpolation, `Dynamic FPS`, and live `Mailbox` / `FIFO` / `Off` VSync modes.
- **Dual-Region & Unicode Support** — Full parity for USA (`SLUS-21567`) and Japan (`SLPM-66646`) releases side by side, with automatic region detection, separate savestates, and full Unicode path support.
- **In-Game Overlay & QoL** — 7-language UI (with automatic English fallback) and `Light` / `Dark` / `Auto` themes, universal resolution-independent `F1` menu & `F3` overlay scaling (Steam Deck 800p through 4K/5K & ultrawide), integrated GPU confirmation guard before enabling Geo RT, configurable Pause in menu (`Auto` / `On` / `Off`), Mute in background, save states manager with thumbnails, `Overwrite?` confirmation, and one-step Undo (slots 1–9), `F2` HUD toggle, color-coded `F3` telemetry in any corner, intro skip, HD button prompt overrides (`PlayStation`, `Xbox / Deck`, `Keyboard & Mouse`, or `Auto`), and `F12` cropped PNG screenshots.
- **Audio, Video & Input** — Recompiled IOP sound drivers on a 48 kHz host mixer with reverb and live volume control, FFmpeg FMV playback, SDL3 gamepad support with rumble and full 16-button dual-slot gamepad remapping + trigger threshold, native keyboard and mouse controls (4 presets plus custom remapping, 3D mouse aiming, contextual menu mouse, and custom auto-hiding cursor), and file-backed memory cards.
- **Launcher & Disc Installer** — `GeoFortress.exe` verifies and extracts `.iso`, `.chd`, `.bin/.cue`, or disc folders (including drag-and-drop), runs a pre-launch system check, imports and backs up PS2/PCSX2 saves, provides one-click quick presets with Undo, and checks GitHub for updates. On Linux, `GeoFortress.sh` supports `--us`, `--jp`, `--region=`, `--install-desktop`, `--download-upscalers`, `--check-gpu`, `--help`, and desktop disc/region pickers.

---

## Quick Start

| Requirement | Details |
| --- | --- |
| **OS & GPU** | Windows 10 / 11 (64-bit, AVX2 CPU) or Linux x64 / Steam Deck (experimental, glibc 2.35+ / SteamOS 3+) with a Vulkan 1.2+ GPU |
| **Game copy** | USA (`SLUS-21567`) or Japan (`SLPM-66646`) copy as `.iso`, `.chd`, `.bin`/`.cue`, or extracted folder |
| **Storage** | ~4.5 GB free for installed game data |
| **Input** | Any SDL3-compatible gamepad (with rumble) or keyboard and mouse |

<table>
  <tr>
    <td width="50%" valign="top">
      <b>Windows x64</b>
      <ol>
        <li>Download <code>ProjectGeoFortress-vX.Y.Z-Windows-x64.zip</code> from <a href="https://github.com/coasterpop/Project-GeoFortress/releases">Releases</a> and extract it to a writable folder.</li>
        <li>Run <code>GeoFortress.exe</code> and click <code>Play</code> (or <code>Data &amp; Saves → Install Image / Install Folder</code>).</li>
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
> **Undub & upgrading** — Community Undub patches applied to a clean USA (`SLUS-21567`) Redump ISO (with the original executable intact) work out of the box. Releases are self-contained; keep `data/`, `saves/`, `config/` (`config/ps2EntryRunner.settings.ini`, `config/ps2EntryRunner.controls.ini`, `config/settings.json`), and `runtime/upscalers/` (or `mc0/`, `mc1/`, `states/`, `upscalers/` on Linux) when updating. Legacy `generated/launcher/settings.json` and `runtime/ps2EntryRunner*.{settings,controls}.ini` files are migrated into `config/` automatically.

---

## Controls

Native keyboard, mouse, and gamepad controls are configurable in both the in-game `F1` `Controls` tab and the Windows launcher (`Settings → Controls`), saved to `config/ps2EntryRunner.controls.ini` alongside `config/ps2EntryRunner.settings.ini`:

- **Keyboard & Mouse presets** — `Classic` (default), `PC Mouse + WASD`, `Keyboard Arrows`, `Left-Hand Mouse`, and `Custom` (dual-slot remapping for all gameplay actions and hotkeys, including mouse buttons and scroll wheel, with live conflict highlighting).
- **Gamepad remapping** — Full 16-button dual-slot PS2 gamepad remapping and analog trigger threshold (`L2` / `R2`), configurable in both the Windows launcher (`Controls → Gamepad`) and the in-game `F1` `Controls` tab.
- **Mouse aiming & cursor** — Optional 3D cursor aiming (`Off`, `Aim & Cast`, `Aim Only`), contextual left/right-click confirm and cancel in menus and dialogs, custom DPI-aware cursor with idle auto-hide, and `Hold` / `Toggle` walk modifier.

| Shortcut | Action |
| --- | --- |
| `R1 + Select`, `Esc`, `F1` | Toggle in-game settings overlay (`System`, `General`, `Display`, `Graphics`, `Ray Tracing`, `Audio`, `Controls`, `States`) |
| `Alt + Enter` | Switch between windowed and borderless fullscreen display modes |
| `F2` | Hide or show gameplay HUD while keeping dialogs and menus visible |
| `F3` | Cycle the live performance overlay (`Compact`, `Top Bar`, `Detailed`, or `Off`) |
| `F12` | Save a lossless PNG screenshot to `screenshots/` with automatic black-bar cropping |
| `M` (`F10` in mouse presets) | Mute or unmute game audio on the fly |
| `F5` / `F9` | Quick-save or quick-load the active savestate slot across Geo and `paraLLEl-GS` |
| `F6` / `F7` | Select the previous or next savestate slot (slots 1–9) |

Launcher and in-game settings stay synchronized in `config/ps2EntryRunner.settings.ini` and `config/ps2EntryRunner.controls.ini`.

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

Set before launch (values saved in `config/ps2EntryRunner.settings.ini` take precedence):

| Variable | Effect |
| --- | --- |
| `PS2X_60FPS=0` | Run at original 30 FPS (`1` = native 60 FPS default) |
| `PS2X_TARGET_FPS=60` | High-FPS 3D interpolation target (`60` default, `120`, `144`, `240`, `auto` Match Hz) |
| `PS2X_DYNAMIC_FPS=0` | Decouple 60 Hz game logic below 60 FPS (`0` default, `1` on; automatic above 60 FPS) |
| `PS2X_ASPECT=21:9` | Aspect ratio (`4:3`, `16:10`, `16:9`, `21:9`, `32:9`) |
| `PS2X_PRESENT_FILTER=1` | Output scaling filter (`0` Sharp, `1` Smooth default, `lanczos`, `fsr1`) |
| `PS2X_SHARPEN=0` | Hybrid RCAS output sharpening (`0` off default, `10`–`100`) |
| `PS2X_GSN_SCALE=1` | Internal resolution scale (`1` = ~480p to `10` = ~8K) |
| `PS2X_GSN_MSAA=1` | Hardware MSAA in Geo renderer (`1` off default, `2`, `4`, `8`; up to `4x` scale without RT/upscaler/FG) |
| `PS2X_POST_AA=off` | Post-process edge anti-aliasing (`off` default, `fxaa`, `smaa`) |
| `PS2X_GSN_ANISO=1` | Anisotropic filtering (`1` off default, `4`, `8`, `16`) |
| `PS2X_ANTI_BLUR=1` | Remove PS2 interlace / half-pixel anti-flicker softening (`1` on default, `0` off) |
| `PS2X_DRAW_DISTANCE=1` | Draw distance scale (`1` = PS2 default, `1.5`, `2`, `3`) |
| `PS2X_DISTANCE_CULLING=original` | Distance haze/culling (`original`, `match`, `light`, `off`) |
| `PS2X_OUTLINES=1` | Model outlines (`1` = Original PS2, `thin` = Thin HD, `0` = Off) |
| `PS2X_TESSELLATION=off` | Optional `OpenSubdiv` geometry tessellation (`off` default, `characters`, `all` with local L0 world cache auto-bake) |
| `PS2X_GSN_SPRITE_FILTER=0` | Sprite filtering (`0` = nearest default, `1` = bilinear) |
| `PS2X_GS_BACKEND=parallel` | Use `paraLLEl-GS` instead of the default Geo renderer |
| `PS2X_WINDOW_MODE=borderless` | Window mode (`windowed` or `borderless`) |
| `PS2X_PRESENT_PACING=mailbox` | VSync mode (`mailbox` default, `vsync` FIFO, `0` off / timer) |
| `PS2X_LANG=auto` | Interface language (`auto` default, `zh`, `en`, `fr`, `ja`, `pt`, `ru`, `es`) |
| `PS2X_THEME=light` | Interface theme (`light` default, `dark`, `auto`) |
| `PS2X_SHOW_FPS=1` | Performance overlay (`0` Off, `1` Compact default, `bar` Top Bar, `2` Detailed) |
| `PS2X_FPS_POS=top_right` | Screen corner for `F3` overlay (`top_right` default, `top_left`, `bottom_left`, `bottom_right`) |
| `PS2X_PAD_PROMPTS=auto` | Button prompts (`auto` default, `ps`, `xbox`, `kbm`) |
| `PS2X_PAUSE_MENU=auto` | Pause gameplay and audio in the `F1` menu (`auto` default keeps Display/Graphics/RT live, `on`, `off`) |
| `PS2X_INPUT_PRESET=classic` | Keyboard & mouse preset (`classic` default, `pc_mouse`, `keyboard_arrows`, `left_hand`, `custom`) |
| `PS2X_MOUSE_AIM=off` | 3D mouse aiming mode (`off` default, `aim_cast`, `aim_only`) |
| `PS2X_MENU_POINT_CLICK=0` | Experimental mouse hover/click inside in-game menus (`0` off default, `1` on) |
| `PS2X_CURSOR_AUTOHIDE=1` | Auto-hide mouse cursor when idle (`1` on default, `0` off) |
| `PS2X_HIDE_HUD=0` | Hide gameplay HUD (`0` default, `1` hidden; `F2` toggles in-game) |
| `PS2X_SKIP_INTRO=all` | Intro skip (`off` default, `logos`, `movie`, `all`) |
| `PS2X_PT_MODE=2` | Enable Geo RT (`0` = off default, `2` = on) |
| `PS2X_RT_QUALITY=high` | Geo RT quality tier (`normal` or `high` default) |
| `PS2X_VK_GPU=auto` | Preferred Vulkan GPU adapter (`auto`, 0-based index, or device name substring) |
| `PS2X_PT_DENOISER=svgf` | Geo RT denoiser (`svgf` SVGF+ default, `dlss_rr`) |
| `PS2X_UPSCALER=dlss` | Temporal upscaler for Geo renderer & Geo RT (`off` default, `fsr`, `dlss`) |
| `PS2X_UPSCALER_QUALITY=quality` | Upscaler quality (`native`, `quality`, `balanced`, `performance`, `ultra_performance`) |
| `PS2X_DLSS_PRESET=auto` | DLSS SR preset (`auto`, `k`, `l`, `m`, `j`, or DLSS 3 CNN `e`, `f`) |
| `PS2X_DLSS_RR_PRESET=auto` | DLSS Ray Reconstruction preset (`auto`, `d`, `e`, `f`) |
| `PS2X_FRAME_GEN=off` | Hardware-gated NVIDIA DLSS Frame Generation on Windows (`off` default, `dlss_fg`, `dlss_mfg_3x`, `dlss_mfg_4x`) |
| `PS2X_NATIVE_BLUR=1` | Scale-matched native blur softness (`1` default, `0` off) |
| `PS2X_AUDIO_VOLUME=100` | Master audio volume (`0`–`100`, `100` default) |
| `PS2X_AUDIO_INTERP=sinc` | SPU2 voice interpolation (`sinc` default, `cubic`, `gaussian`) |
| `PS2X_AUDIO_MUTE=1` | Start muted (`M` toggles in-game; `F10` in mouse presets) |
| `PS2X_MUTE_BG=1` | Mute audio automatically when the game window loses focus (`1` on default, `0` off) |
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
- **Geo RT & world tessellation ongoing polish** — Continued scene coverage, world tessellation UV refinement, and lighting consistency across the full campaign.
- **Optional visual physics** — Host-side death ragdolls, destructible props, and foliage sway planned for a future release.
- **D3D11 / OpenGL renderer backends** — Alternative Geo renderer backends alongside Vulkan 1.2+ for broader legacy GPU support.
- ~~**Geo RT v2.2 (Water V2, BRDF V2, rain wetness, foliage shadows, dark-dungeon hero light & `SVGF+`)**~~ ✅ *(v0.9.2 Beta)*
- ~~**Optional `OpenSubdiv` geometry tessellation (`Characters` / `All`)**~~ ✅ *(v0.9.2 Beta)*
- ~~**AMD GPU black-screen & RDNA2 Geo RT pipeline fixes**~~ ✅ *(v0.9.2 Beta)*
- ~~**Unlocked framerate (`120+ FPS`)**~~ ✅ *(v0.9.0 Beta — 120/144/240 Hz & Match Hz 3D interpolation + Dynamic FPS)*
- ~~**Geo RT v2 Quality Overhaul, FSR 3.1/4, DLSS 4/4.5, DLSS RR & Live Frame Generation**~~ ✅ *(v0.8.0–v0.9.0 Beta — Classic Geo & Geo RT)*
- ~~**Output scaling filters (`Lanczos AR`, `FSR 1.0 EASU`) & Hybrid `RCAS` sharpening**~~ ✅ *(v0.9.0 Beta)*
- ~~**Native blur & 8-tap Sinc audio engine**~~ ✅ *(v0.8.0 Beta)*
- ~~**Ultrawide screens (`16:10`, `21:9`, `32:9`)**~~ ✅ *(v0.7.1 Beta)*
- ~~**Draw distance scaling & crisp sprite filtering**~~ ✅ *(v0.7.2 Beta)*

### Platforms & Performance
- **Native Linux x64 / Steam Deck build** — Portable `glibc 2.35` build with built-in AMD FSR 3.1.4; real-hardware verification and AppImage packaging planned next.
- **macOS (Apple Silicon / MoltenVK)** — Native macOS port planned for a future release.
- **Low-spec PC profile** — Lightweight preset tuned for older CPUs and integrated GPUs.

### Regions & Compatibility
- ~~**Japanese version (`SLPM-66646`) support**~~ ✅ *(v0.7.5 Beta — full NTSC-J parity with auto-detection & Redump verification)*
- ~~**Undub support**~~ ✅ *(community Undub patches on USA `SLUS-21567` work out of the box)*
- ~~**Full Windows Unicode path support**~~ ✅ *(v0.9.0 Beta — end-to-end UTF-16 support for non-ASCII install directories)*

### Quality of Life & QA
- ~~**Native keyboard & mouse support with presets, 3D mouse aiming & full remapping**~~ ✅ *(v0.9.1 Beta)*
- ~~**7-language UI, embedded OFL typography & Light/Dark/Auto themes**~~ ✅ *(v0.9.0 Beta)*
- ~~**Save states thumbnails, Hide HUD (`F2`), fast `Restart Now` & handheld `Top Bar`**~~ ✅ *(v0.9.0 Beta)*
- ~~**Instant intro skip & `F12` screenshots**~~ ✅ *(v0.7.8 Beta)*
- ~~**Tabbed in-game menu & Save States manager**~~ ✅ *(v0.7.2 Beta)*
- **Full campaign verification** — End-to-end playthrough testing across all chapters, cutscenes, and bosses.

---

## Legal & License

Project Geo-Fortress is an independent, non-commercial fan project and is not affiliated with, endorsed by, sponsored by, or approved by SEGA Corporation or Neverland Co., Ltd. _Shining Force EXA_ © 2007 SEGA was developed by Neverland Co., Ltd. and published by SEGA. All trademarks, characters, logos, and original assets belong to their respective owners.

This repository and its releases do not contain or distribute copyrighted game binaries, disc data, or BIOS files. You must provide your own legally obtained USA (`SLUS-21567`) or Japan (`SLPM-66646`) copy of _Shining Force EXA_.

- **Project license** — Source code is licensed under GNU GPL v3.0 ([LICENSE](LICENSE)), matching [PS2Recomp](https://github.com/ran-j/PS2Recomp).
- **Third-party components** — [PS2Recomp](https://github.com/ran-j/PS2Recomp) (GPL-3.0), [libchdr](https://github.com/rtissera/libchdr) (BSD-3-Clause, with LZMA SDK and miniz MIT), OpenSubdiv (Apache-2.0), AMD FidelityFX SDK (MIT, built in on Linux), NVIDIA Streamline SDK headers (MIT, Windows), SDL3 (zlib), FFmpeg (LGPL-2.1, plus Windows runtime dependencies zlib, brotli, libjxl, and libwebp), Dear ImGui (MIT), paraLLEl-GS (LGPL-3.0) with Granite (MIT), VMA (MIT), Volk (MIT), raylib (zlib), zstd (BSD-3-Clause), SMAA (MIT), and embedded SIL OFL 1.1 fonts (Cinzel, Plus Jakarta Sans, JetBrains Mono). Full license texts are included in `licenses/` in each release package.
