param([switch]$LoadReference, [string]$Tag = 'blockers', [switch]$DialogTrace, [switch]$Profile, [switch]$VerifyVu, [switch]$KeepCards, [switch]$DetailedStats, [switch]$MonitorPacing, [switch]$Original43, [switch]$SideExpansion = $true, [switch]$Progressive = $true, [switch]$AudioTrace, [switch]$Unmuted, [switch]$VifProfile, [ValidateSet('1','lines','callers','owncallers')][string]$VifHostProfile='1')
$ErrorActionPreference = 'Stop'
# GPT6: a second runner shares control files and invalidates captures.
if (Get-Process -Name ps2EntryRunner -ErrorAction SilentlyContinue) {
    throw 'ps2EntryRunner is already running; leave its window and captures intact.'
}
$env:PS2X_AUDIO_MUTE = if ($Unmuted) { '0' } else { '1' }
# GPT6: capture the SPU2 mix before device muting and host queue drops.
if ($AudioTrace) {
    $audioCapture = Join-Path $PSScriptRoot "../../generated/audio_$Tag"
    New-Item -ItemType Directory -Force $audioCapture | Out-Null
    $env:PS2X_SPU_STATS = '1'
    $env:PS2X_AUDIO_DUMP = Join-Path (Resolve-Path $audioCapture).Path 'spu2.s16le'
    $env:PS2X_SPU_VOICE_TRACE = Join-Path (Resolve-Path $audioCapture).Path 'voices'
} else {
    Remove-Item Env:PS2X_SPU_STATS,Env:PS2X_AUDIO_DUMP,Env:PS2X_SPU_VOICE_TRACE -ErrorAction SilentlyContinue
}
# GPT6: owner-confirmed progressive default; original samplers and current side raster.
$env:PS2X_480P='0'
$env:PS2X_PROGRESSIVE_TEST=if ($Progressive) { '1' } else { '0' }
Remove-Item Env:PS2X_PRESENT_FILTER,Env:PS2X_HUD_LAYOUT_TRACE -ErrorAction SilentlyContinue
$env:PS2X_FORCE_POINT='0'
$env:PS2X_SHARP_SCANOUT='0'
$env:PS2X_PCSX2_SCANOUT='1'
$env:PS2X_GS_DETAIL='0'
if ($Original43) { $SideExpansion = $false }
$env:PS2X_SIDE_EXPANSION = if ($SideExpansion) { '1' } else { '0' }
$env:PS2X_SIDE_GS_READY = if ($SideExpansion) { '1' } else { '0' }
if ($SideExpansion) { $env:PS2X_GIF_VIEWPORT_QWORD='0x2DA'; $env:PS2X_SIDE_PACKET_TRACE='1' }
else { Remove-Item Env:PS2X_GIF_VIEWPORT_QWORD,Env:PS2X_SIDE_PACKET_TRACE -ErrorAction SilentlyContinue }
$env:PS2X_WIDESCREEN='0'
$env:PS2X_ORIGINAL_43=if ($SideExpansion) { '0' } else { '1' }
# GPT6: 240-Hz monitors otherwise repeat GS upload/readback four times per 60-Hz tick.
# Timer pacing changes host presentation only, never guest update/VBlank frequency.
if ($MonitorPacing) { $env:PS2X_PRESENT_PACING = 'vsync' }
elseif (!$env:PS2X_PRESENT_PACING) { $env:PS2X_PRESENT_PACING = '0' }
# GPT6: detailed GS counters allocate strings/lock a map on millions of VIF/GIF events,
# and scan VRAM every 120 presents. Keep them explicit even in sampling-profile runs.
if ($DetailedStats) { $env:PS2X_GS_STATS = '1' }
else { Remove-Item Env:PS2X_GS_STATS -ErrorAction SilentlyContinue }
if (!$KeepCards -or !$env:PS2X_MC_ROOT) {
    # GPT6: use the existing owner-save working copy; never silently select the empty card.
    $referenceCards = 'C:/sfexa/Project-GeoFortress/generated/mc_blockers_reference'
    if (Test-Path "$referenceCards/mc0") {
        $env:PS2X_MC_ROOT = $referenceCards
    } else {
        $env:PS2X_MC_ROOT = 'C:/sfexa/Project-GeoFortress/generated/mc_blockers'
    }
}
Remove-Item Env:PS2X_PAD_SCRIPT -ErrorAction SilentlyContinue
$env:PS2X_RUN_TICK = '1'
# GPT6: preserve an invalid split before corruption; this optional override never changes guest logic.
$env:PS2X_BUFFER_HEAP_CAPTURE = "C:/sfexa/Project-GeoFortress/generated/heap_first_$Tag.bin"
if ($VerifyVu) {
    $env:PS2X_VU1_VERIFY = '1'
}
if ($Profile) {
    # GPT6: separate performance diagnosis from hardware-write-watch overhead.
    Remove-Item Env:PS2X_WATCH -ErrorAction SilentlyContinue
    $env:PS2X_VIF_PROF = '1'
    $env:PS2X_HOST_PROF_VIF1 = $VifHostProfile
}
# GPT6: normal launches must not inherit intrusive VIF timers/sampling.
if (!$Profile) {
    'PS2X_VIF_PROF','PS2X_HOST_PROF_VIF1','PS2X_HOST_PROF','PS2X_HOST_PROF_GS' | ForEach-Object {
        Remove-Item "Env:$_" -ErrorAction SilentlyContinue
    }
}
# GPT6: always retain unknown images and update coverage for the next launch.
if ($VifProfile) { $env:PS2X_VIF_PROF = '1' } # GPT6: timers only, after inherited sampling is cleared.
$vuDump = Join-Path $PSScriptRoot '../../generated/vu1_profile'
New-Item -ItemType Directory -Force $vuDump | Out-Null
$env:PS2X_VU1_DUMP = (Resolve-Path $vuDump).Path
if ($LoadReference) {
    $env:PS2X_MC_ROOT = 'C:/sfexa/Project-GeoFortress/generated/mc_blockers_reference'
    New-Item -ItemType Directory -Force $env:PS2X_MC_ROOT | Out-Null
    Copy-Item -Recurse -Force 'C:/sfexa/memsave/mc0','C:/sfexa/memsave/mc1' $env:PS2X_MC_ROOT
}
if ($DialogTrace) {
    $env:PS2X_DIALOG_TRACE = '1'
}
$control = Join-Path $PSScriptRoot '../../generated/ctl_blockers'
New-Item -ItemType Directory -Force $control | Out-Null
if ($Profile) {
    Remove-Item -LiteralPath (Join-Path $control 'watch.req') -ErrorAction SilentlyContinue
}
$env:PS2X_CONTROL = (Resolve-Path $control).Path
$p = Start-Process -FilePath 'C:/sfexa/PS2Recomp/out/build-clang/ps2xRuntime/ps2EntryRunner.exe' -ArgumentList 'C:/sfexa/disc/SLUS_215.67' -WorkingDirectory 'C:/sfexa/Project-GeoFortress/generated' -WindowStyle Hidden -RedirectStandardOutput "C:/sfexa/run_$Tag.log" -RedirectStandardError "C:/sfexa/run_$Tag.err" -PassThru
"runner pid $($p.Id)"
$watchPython = Join-Path $env:USERPROFILE '.cache/codex-runtimes/codex-primary-runtime/dependencies/python/python.exe'
$watchScript = Join-Path $PSScriptRoot 'watch_runner_hang.py'
$watchPrefix = "C:/sfexa/Project-GeoFortress/generated/hang_$Tag"
Start-Process -FilePath $watchPython -ArgumentList @('-u', $watchScript, "C:/sfexa/run_$Tag.log", $env:PS2X_CONTROL, $watchPrefix) -WindowStyle Hidden -RedirectStandardOutput "$watchPrefix.log" -RedirectStandardError "$watchPrefix.err" | Out-Null
$vuWatchScript = Join-Path $PSScriptRoot 'watch_vu_coverage.py'
$vuWatchLog = "C:/sfexa/Project-GeoFortress/generated/vu_auto_$Tag"
Start-Process -FilePath $watchPython -ArgumentList @('-u', $vuWatchScript, "$($p.Id)") -WindowStyle Hidden -RedirectStandardOutput "$vuWatchLog.log" -RedirectStandardError "$vuWatchLog.err" | Out-Null
# Manual verification: leave the runner running until the owner closes its window.
