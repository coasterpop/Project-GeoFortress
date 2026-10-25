# Keep the executable beside its DLLs so the saved runner can be launched directly.
param([string]$Exe = 'C:\sfexa\PS2Recomp\out\build-clang\ps2xRuntime\ps2EntryRunner.exe')
$ErrorActionPreference = 'Stop'
if (Test-Path -LiteralPath $Exe) {
    $backup = Join-Path (Split-Path -Parent $Exe) ('ps2EntryRunner.previous.' + (Get-Date -Format 'yyyyMMdd_HHmmss_fff') + '.exe')
    Copy-Item -LiteralPath $Exe -Destination $backup
    Write-Output "Saved runner: $backup"
}
