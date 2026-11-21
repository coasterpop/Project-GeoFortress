# Keep the executable beside its DLLs so the saved runner can be launched directly.
# Only the newest $Keep copies stay (each is ~200 MB; without a limit they filled the build folder).
param([string]$Exe = 'C:\sfexa\PS2Recomp\out\build-clang\ps2xRuntime\ps2EntryRunner.exe', [int]$Keep = 2)
$ErrorActionPreference = 'Stop'
if (Test-Path -LiteralPath $Exe) {
    $dir = Split-Path -Parent $Exe
    $backup = Join-Path $dir ('ps2EntryRunner.previous.' + (Get-Date -Format 'yyyyMMdd_HHmmss_fff') + '.exe')
    Copy-Item -LiteralPath $Exe -Destination $backup
    Write-Output "Saved runner: $backup"
    Get-ChildItem -LiteralPath $dir -Filter 'ps2EntryRunner.previous.*.exe' -File | Sort-Object Name -Descending |
        Select-Object -Skip $Keep | ForEach-Object { Remove-Item -LiteralPath $_.FullName -Force; Write-Output "Removed old runner: $($_.Name)" }
}
