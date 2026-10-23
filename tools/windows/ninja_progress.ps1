# Project GeoFortress - build ps2EntryRunner with Ninja and a percentage progress bar.
# Called from build.bat (ninja / clang modes). ASCII-only on purpose.
#
# Ninja numbers its steps "[done/total]"; the latest such line in the output gives the
# percentage. The full output goes to the log as well.
param(
    [Parameter(Mandatory = $true)][string]$BuildDir,
    [Parameter(Mandatory = $true)][string]$Log,
    [int]$Jobs = 16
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

$outFile = "$Log.ninja"
$errFile = "$Log.stderr"
$cmArgs = @("--build", "`"$BuildDir`"", "--target", "ps2EntryRunner", "-j", "$Jobs")
$proc = Start-Process -FilePath "cmake" -ArgumentList $cmArgs -NoNewWindow -PassThru `
        -RedirectStandardOutput $outFile -RedirectStandardError $errFile
$null = $proc.Handle   # needed so ExitCode is available after the process ends

$start = Get-Date
$done = 0
$total = 0
$stage = "configuring"
while (-not $proc.HasExited) {
    Start-Sleep -Milliseconds 1000
    try {
        $fs = [System.IO.File]::Open($outFile, 'Open', 'Read', 'ReadWrite')
        $sr = New-Object System.IO.StreamReader($fs)
        $text = $sr.ReadToEnd()
        $sr.Close()
    } catch { continue }
    $m = [regex]::Matches($text, '\[(\d+)/(\d+)\]\s+(\S+)')
    if ($m.Count -gt 0) {
        $last = $m[$m.Count - 1]
        $done = [int]$last.Groups[1].Value
        $total = [int]$last.Groups[2].Value
        $stage = if ($last.Groups[3].Value -eq "Linking") { "linking" } else { "compiling" }
    }
    $elapsed = (Get-Date) - $start
    $pct = if ($total -gt 0) { [int](100 * $done / $total) } else { 0 }
    $eta = ""
    if ($done -gt 0 -and $total -gt $done) {
        $left = [TimeSpan]::FromSeconds($elapsed.TotalSeconds * ($total - $done) / $done)
        $eta = ("  ~{0:mm\:ss} left" -f $left)
    }
    Show-Bar $pct ("{0}/{1} {2}  {3:mm\:ss}{4}" -f $done, $total, $stage, $elapsed, $eta)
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
