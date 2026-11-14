# Fills the GPU driver's shader cache for a freshly built runner (build.bat runs this after a build).
#
# A build with other GS shaders starts with a cold driver cache: the first game start then compiled every listed
# pipeline (gsn_pipelines.txt) on the workers while the game ran. In a cold start that was 47-49 s of compiles,
# single pipelines up to 217 ms, and over 3500 draws with the generic pipelines. A second start of the same exe:
# 1.9 s, at most 46 ms. Only the game process itself warms the cache for the game: the same pipelines compiled
# by a separate tool process left the next start at 26 s (2026-11-14, notes/log.md).
#
# So this boots the game once in the background, hidden and muted, on private state, control and memory card
# folders (the owner's are never touched), with the settings in the runner's own settings file, and stops it as
# soon as the background pipeline compiles are done.
param([string]$Runner = 'C:/sfexa/PS2Recomp/out/build-clang/ps2xRuntime/ps2EntryRunner.exe',
      [string]$Elf = 'C:/sfexa/disc/SLUS_215.67', [string]$WorkDir = 'C:/sfexa/Project-GeoFortress/generated',
      [int]$TimeoutSeconds = 180, [int]$SettleSeconds = 15,
      [string]$CacheDir = '')  # CacheDir: tests only; the default is the runner's own folder
$ErrorActionPreference = 'Stop'
if (!(Test-Path $Runner)) { throw "runner not found: $Runner" }
$name = [System.IO.Path]::GetFileNameWithoutExtension($Runner)
if (Get-Process -Name $name -ErrorAction SilentlyContinue) { "prewarm skipped: $name is running"; exit 0 }
$work = Join-Path $env:TEMP 'geofortress_prewarm'
Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
foreach ($d in 'states', 'control', 'mc') { New-Item -ItemType Directory -Force (Join-Path $work $d) | Out-Null }
$env:PS2X_STATE_DIR = Join-Path $work 'states'
$env:PS2X_CONTROL = Join-Path $work 'control'
$env:PS2X_MC_ROOT = Join-Path $work 'mc'
$env:PS2X_AUDIO_MUTE = '1'
foreach ($k in 'PS2X_STATE_LOAD', 'PS2X_PAD_SCRIPT', 'PS2X_GS_RECORD', 'PS2X_GSN_PIPELINE_CACHE') { Remove-Item "Env:$k" -ErrorAction SilentlyContinue }
if ($CacheDir) { $env:PS2X_GSN_PIPELINE_CACHE = $CacheDir }
$err = Join-Path $work 'runner.err'
$t0 = Get-Date
$p = Start-Process -FilePath $Runner -ArgumentList $Elf -WorkingDirectory $WorkDir -WindowStyle Hidden `
     -RedirectStandardOutput (Join-Path $work 'runner.log') -RedirectStandardError $err -PassThru
$listed = 0; $done = $false; $line = ''
try {
    while (!$p.HasExited -and ((Get-Date) - $t0).TotalSeconds -lt $TimeoutSeconds) {
        Start-Sleep -Seconds 1
        $text = ''
        try {  # shared read: the runner holds the log open for writing
            $fs = [System.IO.File]::Open($err, 'Open', 'Read', 'ReadWrite')
            try { $text = (New-Object System.IO.StreamReader($fs)).ReadToEnd() } finally { $fs.Dispose() }
        } catch { continue }
        $m = [regex]::Match($text, 'pipelines prewarmed: \d+ \((\d+) listed')
        if ($m.Success) { $listed = [int]$m.Groups[1].Value }
        # Stats every 5 s: "pipelines background=N (... ms, max ... ms) pending=P"; done when nothing is pending.
        $stats = [regex]::Matches($text, 'pipelines background=(\d+) \(([\d.]+) ms, max ([\d.]+) ms\) pending=(\d+)')
        if ($stats.Count -gt 0) {
            $m = $stats[$stats.Count - 1]
            $line = "$($m.Groups[1].Value) pipelines, $([math]::Round([double]$m.Groups[2].Value / 1000, 1)) s of compiles, at most $($m.Groups[3].Value) ms"
            if ([int]$m.Groups[4].Value -eq 0 -and [int]$m.Groups[1].Value -gt 0) { $done = $true; break }
        }
    }
    # The game writes the pipeline cache file at most every 10 s after new compiles (the next start needs it as well
    # as the driver's own cache): 15 s after the last compile it has been written with all of them.
    if ($done -and !$p.HasExited) { Start-Sleep -Seconds $SettleSeconds }
} finally {
    # Never leaves the hidden game running, whatever stopped the script.
    if (!$p.HasExited) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue; $p.WaitForExit() }
}
$secs = [math]::Round(((Get-Date) - $t0).TotalSeconds)
if ($done) { "prewarm done in $secs s: $line ($listed listed)"; exit 0 }
"prewarm incomplete after $secs s ($line); the first start compiles the rest. Log: $err"
exit 1
