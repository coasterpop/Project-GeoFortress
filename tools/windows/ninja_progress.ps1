# Project GeoFortress - build ps2EntryRunner with Ninja and a percentage progress bar.
# Called from build.bat (ninja / clang modes). ASCII-only on purpose.
#
# Ninja numbers its steps "[done/total]"; the latest such line in the output gives the
# percentage. The full output goes to the log as well.
# -Watch <file>: only show the bar for a build that is already running and writing Ninja output
# to <file>, until ninja exits.
param(
    [string]$BuildDir,
    [string]$Log,
    [int]$Jobs = 16,
    [string]$Watch
)

$ErrorActionPreference = "Stop"

function Show-Bar([int]$pct, [string]$text) {
    $pct = [Math]::Max(0, [Math]::Min(100, $pct))
    $width = 40
    $fill = [int]($width * $pct / 100)
    $bar = ("#" * $fill) + ("." * ($width - $fill))
    $line = ("  [{0}] {1,3}%  {2}" -f $bar, $pct, $text)
    Write-Host -NoNewline ("`r" + $line.PadRight(100))
}

function Read-Progress([string]$file) {
    try {
        $fs = [System.IO.File]::Open($file, 'Open', 'Read', 'ReadWrite')
        $sr = New-Object System.IO.StreamReader($fs)
        $text = $sr.ReadToEnd()
        $sr.Close()
    } catch { return $null }
    $m = [regex]::Matches($text, '\[(\d+)/(\d+)\]\s+(\S+)')
    if ($m.Count -eq 0) { return $null }
    $last = $m[$m.Count - 1]
    return @([int]$last.Groups[1].Value, [int]$last.Groups[2].Value,
             $(if ($last.Groups[3].Value -eq "Linking") { "linking" } else { "compiling" }))
}

function Show-Progress($p, [datetime]$start, [int]$doneAtStart) {
    $elapsed = (Get-Date) - $start
    if ($p -eq $null) { Show-Bar 0 ("starting  {0:mm\:ss}" -f $elapsed); return }
    $done, $total, $stage = $p
    $pct = if ($total -gt 0) { [int](100 * $done / $total) } else { 0 }
    $eta = ""
    if ($done -gt $doneAtStart -and $total -gt $done) {
        $left = [TimeSpan]::FromSeconds($elapsed.TotalSeconds * ($total - $done) / ($done - $doneAtStart))
        $eta = ("  ~{0:mm\:ss} left" -f $left)
    }
    Show-Bar $pct ("{0}/{1} {2}  {3:mm\:ss}{4}" -f $done, $total, $stage, $elapsed, $eta)
}

if ($Watch) {
    $start = Get-Date
    $p0 = Read-Progress $Watch
    $doneAtStart = if ($p0) { $p0[0] } else { 0 }
    while (Get-Process ninja -ErrorAction SilentlyContinue) {
        Show-Progress (Read-Progress $Watch) $start $doneAtStart
        Start-Sleep -Milliseconds 1000
    }
    Show-Progress (Read-Progress $Watch) $start $doneAtStart
    Write-Host ""
    exit 0
}

$outFile = "$Log.ninja"
$errFile = "$Log.stderr"
$cmArgs = @("--build", "`"$BuildDir`"", "--target", "ps2EntryRunner", "-j", "$Jobs")
$proc = Start-Process -FilePath "cmake" -ArgumentList $cmArgs -NoNewWindow -PassThru `
        -RedirectStandardOutput $outFile -RedirectStandardError $errFile
$null = $proc.Handle   # needed so ExitCode is available after the process ends

$start = Get-Date
while (-not $proc.HasExited) {
    Start-Sleep -Milliseconds 1000
    Show-Progress (Read-Progress $outFile) $start 0
}
$proc.WaitForExit()

Get-Content $outFile, $errFile -ErrorAction SilentlyContinue | Add-Content $Log
$elapsed = (Get-Date) - $start
if ($proc.ExitCode -ne 0) {
    Write-Host ""
    Write-Host "  [!] Ninja build failed (exit $($proc.ExitCode)). Errors:"
    Get-Content $outFile, $errFile -ErrorAction SilentlyContinue |
        Where-Object { $_ -match 'FAILED:|error|fatal' } | Select-Object -First 15 | ForEach-Object { Write-Host "      $_" }
    exit 1
}
Show-Bar 100 ("done in {0:mm\:ss}" -f $elapsed)
Write-Host ""
exit 0
