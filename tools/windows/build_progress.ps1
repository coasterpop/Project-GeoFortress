# Project GeoFortress - build ps2EntryRunner with a percentage progress bar.
# Called from build.bat. ASCII-only on purpose.
#
# How the percentage is computed:
#   ps2EntryRunner is a CMake unity build: Unity\unity_N_cxx.cxx files #include the
#   generated .cpp files. Before building we count the unity blocks that are out of
#   date (no .obj yet, or an included .cpp is newer than the .obj). While MSBuild runs,
#   cl.exe prints the name of every unity block it compiles; done / pending = percent.
#   Linking is shown as a separate final stage.
param(
    [Parameter(Mandatory = $true)][string]$Recomp,
    [string]$Cfg = "Release",
    [Parameter(Mandatory = $true)][string]$Log
)

$ErrorActionPreference = "Stop"
$build    = Join-Path $Recomp "out\build"
$unityDir = Join-Path $build "ps2xRuntime\CMakeFiles\ps2EntryRunner.dir\Unity"
$objDir   = Join-Path $build "ps2xRuntime\ps2EntryRunner.dir\$Cfg"

function Get-PendingUnity {
    $all = @(Get-ChildItem -Path $unityDir -Filter "unity_*_cxx.cxx" -ErrorAction SilentlyContinue)
    if ($all.Count -eq 0) { return @{ All = 0; Pending = 0 } }
    $pending = 0
    foreach ($u in $all) {
        $obj = Join-Path $objDir ($u.BaseName + ".obj")
        if (-not (Test-Path $obj)) { $pending++; continue }
        $objTime = (Get-Item $obj).LastWriteTimeUtc
        if ($u.LastWriteTimeUtc -gt $objTime) { $pending++; continue }
        $newer = $false
        foreach ($line in [System.IO.File]::ReadLines($u.FullName)) {
            if ($line -match '#include\s+"([^"]+)"') {
                $src = $Matches[1] -replace '/', '\'
                if ((Test-Path $src) -and ((Get-Item $src).LastWriteTimeUtc -gt $objTime)) { $newer = $true; break }
            }
        }
        if ($newer) { $pending++ }
    }
    return @{ All = $all.Count; Pending = $pending }
}

function Show-Bar([int]$pct, [string]$text) {
    $pct = [Math]::Max(0, [Math]::Min(100, $pct))
    $width = 40
    $fill = [int]($width * $pct / 100)
    $bar = ("#" * $fill) + ("." * ($width - $fill))
    $line = ("  [{0}] {1,3}%  {2}" -f $bar, $pct, $text)
    Write-Host -NoNewline ("`r" + $line.PadRight(100))
}

$state = Get-PendingUnity
$total = $state.Pending
if ($total -eq 0) { $total = [Math]::Max(1, $state.All) }   # headers/PCH changed: assume full rebuild
Write-Host ("  Unity blocks: {0} total, {1} to compile" -f $state.All, $state.Pending)

$outFile = "$Log.msbuild"
$errFile = "$Log.stderr"
$cmArgs = @("--build", "`"$build`"", "--config", $Cfg, "--target", "ps2EntryRunner", "--", "/m", "/nodeReuse:false")
$proc = Start-Process -FilePath "cmake" -ArgumentList $cmArgs -NoNewWindow -PassThru `
        -RedirectStandardOutput $outFile -RedirectStandardError $errFile
$null = $proc.Handle   # needed so ExitCode is available after the process ends

$seen = New-Object 'System.Collections.Generic.HashSet[string]'
$linking = $false
$start = Get-Date
$lastPos = 0
while (-not $proc.HasExited) {
    Start-Sleep -Milliseconds 1000
    try {
        $fs = [System.IO.File]::Open($outFile, 'Open', 'Read', 'ReadWrite')
        $fs.Seek($lastPos, 'Begin') | Out-Null
        $sr = New-Object System.IO.StreamReader($fs)
        $chunk = $sr.ReadToEnd()
        $lastPos = $fs.Position
        $sr.Close(); $fs.Close()
    } catch { $chunk = "" }
    foreach ($m in [regex]::Matches($chunk, 'unity_\d+_cxx\.cxx')) { [void]$seen.Add($m.Value) }
    if ($chunk -match 'ps2EntryRunner\.vcxproj ->|Generating code|Creating library|Linking') { $linking = $true }
    $elapsed = (Get-Date) - $start
    $done = [Math]::Min($seen.Count, $total)
    if ($linking -and $done -ge $total) {
        Show-Bar 99 ("linking...  {0:mm\:ss}" -f $elapsed)
    } else {
        $pct = [int](95 * $done / $total)
        $eta = ""
        if ($done -gt 0) {
            $left = [TimeSpan]::FromSeconds($elapsed.TotalSeconds * ($total - $done) / $done)
            $eta = (" ~{0:hh\:mm\:ss} left" -f $left)
        }
        Show-Bar $pct ("{0}/{1} blocks  {2:hh\:mm\:ss}{3}" -f $done, $total, $elapsed, $eta)
    }
}
$proc.WaitForExit()
foreach ($f in @($outFile, $errFile)) {
    if (Test-Path $f) { Get-Content $f | Add-Content $Log; Remove-Item $f -ErrorAction SilentlyContinue }
}
if ($proc.ExitCode -eq 0) { Show-Bar 100 ("done in {0:hh\:mm\:ss}" -f ((Get-Date) - $start)) }
Write-Host ""
exit $proc.ExitCode
