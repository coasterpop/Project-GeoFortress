param([switch]$LoadReference, [string]$Tag = 'blockers', [switch]$DialogTrace, [switch]$Profile, [switch]$VerifyVu, [switch]$KeepCards, [switch]$DetailedStats, [switch]$Original43, [switch]$SideExpansion = $true, [switch]$Progressive = $true, [switch]$AudioTrace, [switch]$Unmuted, [switch]$VifProfile, [ValidateSet('1','lines','callers','owncallers')][string]$VifHostProfile='1', [string]$Runner = 'C:/sfexa/PS2Recomp/out/build-clang/ps2xRuntime/ps2EntryRunner.exe')
$ErrorActionPreference = 'Stop'
# A second runner shares control files and invalidates captures.
if (Get-Process -Name ps2EntryRunner -ErrorAction SilentlyContinue) {
    throw 'ps2EntryRunner is already running; leave its window and captures intact.'
}
$env:PS2X_AUDIO_MUTE = if ($Unmuted) { '0' } else { '1' }
# Capture the SPU2 mix before device muting and host queue drops.
if ($AudioTrace) {
    $audioCapture = Join-Path $PSScriptRoot "../../generated/audio_$Tag"
    New-Item -ItemType Directory -Force $audioCapture | Out-Null
    $env:PS2X_SPU_STATS = '1'
    $env:PS2X_AUDIO_DUMP = Join-Path (Resolve-Path $audioCapture).Path 'spu2.s16le'
    $env:PS2X_SPU_VOICE_TRACE = Join-Path (Resolve-Path $audioCapture).Path 'voices'
} else {
    Remove-Item Env:PS2X_SPU_STATS,Env:PS2X_AUDIO_DUMP,Env:PS2X_SPU_VOICE_TRACE -ErrorAction SilentlyContinue
}
# Owner-confirmed progressive default; original samplers and current side raster.
$env:PS2X_480P='0'
$env:PS2X_PROGRESSIVE_TEST=if ($Progressive) { '1' } else { '0' }
Remove-Item Env:PS2X_PRESENT_FILTER,Env:PS2X_HUD_LAYOUT_TRACE -ErrorAction SilentlyContinue
$env:PS2X_FORCE_POINT='0'
$env:PS2X_CIRCUIT_SCANOUT='1'
$env:PS2X_GS_DETAIL='0'
if ($Original43) { $SideExpansion = $false }
$env:PS2X_SIDE_EXPANSION = if ($SideExpansion) { '1' } else { '0' }
$env:PS2X_SIDE_GS_READY = if ($SideExpansion) { '1' } else { '0' }
if ($SideExpansion) { $env:PS2X_GIF_VIEWPORT_QWORD='0x2DA' }
else { Remove-Item Env:PS2X_GIF_VIEWPORT_QWORD,Env:PS2X_SIDE_PACKET_TRACE -ErrorAction SilentlyContinue }
$env:PS2X_WIDESCREEN='0'
$env:PS2X_ORIGINAL_43=if ($SideExpansion) { '0' } else { '1' }
# Detailed GS counters allocate strings/lock a map on millions of VIF/GIF events,
# and scan VRAM every 120 presents. Keep them explicit even in sampling-profile runs.
if ($DetailedStats) { $env:PS2X_GS_STATS = '1' }
else { Remove-Item Env:PS2X_GS_STATS -ErrorAction SilentlyContinue }
if (!$KeepCards -or !$env:PS2X_MC_ROOT) {
    # Use the existing owner-save working copy; never silently select the empty card.
    $referenceCards = 'C:/sfexa/Project-GeoFortress/generated/mc_blockers_reference'
    if (Test-Path "$referenceCards/mc0") {
        $env:PS2X_MC_ROOT = $referenceCards
    } else {
        $env:PS2X_MC_ROOT = 'C:/sfexa/Project-GeoFortress/generated/mc_blockers'
    }
}
Remove-Item Env:PS2X_PAD_SCRIPT -ErrorAction SilentlyContinue
Remove-Item Env:PS2X_RUN_TICK,Env:PS2X_BUFFER_HEAP_CAPTURE -ErrorAction SilentlyContinue
if ($VerifyVu) {
    $env:PS2X_VU1_VERIFY = '1'
} elseif (!$env:PS2X_VU1_VERIFY) {
    # Sample compiled slices in local and automatic cold starts.
    $env:PS2X_VU1_VERIFY = '2048'
}
if ($Profile) {
    # Separate performance diagnosis from hardware-write-watch overhead.
    Remove-Item Env:PS2X_WATCH -ErrorAction SilentlyContinue
    $env:PS2X_VIF_PROF = '1'
    $env:PS2X_HOST_PROF_VIF1 = $VifHostProfile
}
# Normal launches must not inherit intrusive VIF timers/sampling.
if (!$Profile) {
    'PS2X_VIF_PROF','PS2X_HOST_PROF_VIF1','PS2X_HOST_PROF','PS2X_HOST_PROF_GS' | ForEach-Object {
        Remove-Item "Env:$_" -ErrorAction SilentlyContinue
    }
}
# Always retain unknown images and update coverage for the next launch.
if ($VifProfile) { $env:PS2X_VIF_PROF = '1' } # Timers only, after inherited sampling is cleared.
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
if ($Profile) {
    $control = Join-Path $PSScriptRoot '../../generated/ctl_blockers'
    New-Item -ItemType Directory -Force $control | Out-Null
    Remove-Item -LiteralPath (Join-Path $control 'watch.req') -ErrorAction SilentlyContinue
    $env:PS2X_CONTROL = (Resolve-Path $control).Path
}
$runLogDir = if ($env:SFEXA_LAUNCHER_LOG_DIR) { $env:SFEXA_LAUNCHER_LOG_DIR } else { 'C:/sfexa' }
# Keep only the last 5 run logs/err files in $runLogDir so local runs do not accumulate unboundedly.
foreach ($pattern in @('run_*.log', 'run_*.err')) {
    Get-ChildItem -LiteralPath $runLogDir -Filter $pattern -File -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTimeUtc -Descending | Select-Object -Skip 5 |
        Remove-Item -Force -ErrorAction SilentlyContinue
}
$p = Start-Process -FilePath $Runner -ArgumentList 'C:/sfexa/disc/SLUS_215.67' -WorkingDirectory 'C:/sfexa/Project-GeoFortress/generated' -WindowStyle Hidden -RedirectStandardOutput (Join-Path $runLogDir "run_$Tag.log") -RedirectStandardError (Join-Path $runLogDir "run_$Tag.err") -PassThru
"runner pid $($p.Id)"
if ($env:SFEXA_LAUNCHER_HANDOFF) { Set-Content -LiteralPath $env:SFEXA_LAUNCHER_HANDOFF -Value $p.Id }
$watchPython = Join-Path $env:USERPROFILE '.cache/codex-runtimes/codex-primary-runtime/dependencies/python/python.exe'
$vuWatchScript = Join-Path $PSScriptRoot 'watch_vu_coverage.py'
if ((Test-Path -LiteralPath $watchPython) -and (Test-Path -LiteralPath $vuWatchScript)) {
    foreach ($pattern in @('vu_auto_*.log', 'vu_auto_*.err')) {
        Get-ChildItem -LiteralPath 'C:/sfexa/Project-GeoFortress/generated' -Filter $pattern -File -ErrorAction SilentlyContinue |
            Sort-Object LastWriteTimeUtc -Descending | Select-Object -Skip 5 |
            Remove-Item -Force -ErrorAction SilentlyContinue
    }
    $vuWatchLog = "C:/sfexa/Project-GeoFortress/generated/vu_auto_$Tag"
    Start-Process -FilePath $watchPython -ArgumentList @('-u', $vuWatchScript, "$($p.Id)") -WindowStyle Hidden -RedirectStandardOutput "$vuWatchLog.log" -RedirectStandardError "$vuWatchLog.err" | Out-Null
}
# Manual verification: leave the runner running until the owner closes its window.
