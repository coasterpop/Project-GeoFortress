param([switch]$LoadReference, [string]$Tag = 'blockers', [switch]$DialogTrace, [switch]$Profile, [switch]$VerifyVu, [switch]$KeepCards)
$ErrorActionPreference = 'Stop'
# GPT6: a second runner shares control files and invalidates captures.
if (Get-Process -Name ps2EntryRunner -ErrorAction SilentlyContinue) {
    throw 'ps2EntryRunner is already running; leave its window and captures intact.'
}
$env:PS2X_AUDIO_MUTE = '1'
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
    $env:PS2X_HOST_PROF_VIF1 = '1'
}
# GPT6: always retain unknown images and update coverage for the next launch.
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
