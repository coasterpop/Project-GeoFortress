# Live control of a runner started with run_ng.ps1 -Live.
#   ctl.ps1 press cross            one press (150 ms); several: ctl.ps1 press "start" "wait 500" "cross 300"
#   ctl.ps1 shot                   small PNG of the current frame -> C:\sfexa\ctl\shot.png
#   ctl.ps1 ram [path]             EE RAM snapshot (32 MiB) -> C:\sfexa\ctl\ram.bin, or moved to path
#   ctl.ps1 log [n]               last n lines of the run log (fps, pad, ticks)
#   ctl.ps1 stop                   close the runner
param([Parameter(Mandatory)][string]$Cmd, [Parameter(ValueFromRemainingArguments)][string[]]$Rest)
$ctl = 'C:\sfexa\ctl'
switch ($Cmd) {
  'press' { [IO.File]::WriteAllText("$ctl\pad.tmp", (($Rest -join "`n") + "`n")); Move-Item -Force "$ctl\pad.tmp" "$ctl\pad.txt"; "queued: $($Rest -join ', ')" }
  'shot' {
    Remove-Item "$ctl\shot.png" -ErrorAction SilentlyContinue
    New-Item -ItemType File "$ctl\shot.req" -Force | Out-Null
    for ($i = 0; $i -lt 50 -and -not (Test-Path "$ctl\shot.png"); $i++) { Start-Sleep -Milliseconds 100 }
    if (Test-Path "$ctl\shot.png") { "$ctl\shot.png" } else { 'no shot (runner not presenting?)' }
  }
  'ram' {
    # EE RAM snapshot (32 MiB) -> C:\sfexa\ctl\ram.bin, or to the path given: ctl.ps1 ram C:\sfexa\hp1.bin
    Remove-Item "$ctl\ram.bin" -ErrorAction SilentlyContinue
    New-Item -ItemType File "$ctl\ram.req" -Force | Out-Null
    for ($i = 0; $i -lt 50 -and -not (Test-Path "$ctl\ram.bin"); $i++) { Start-Sleep -Milliseconds 100 }
    if (-not (Test-Path "$ctl\ram.bin")) { 'no ram dump (runner not presenting?)'; return }
    if ($Rest) { Move-Item -Force "$ctl\ram.bin" $Rest[0]; $Rest[0] } else { "$ctl\ram.bin" }
  }
  'log' { $n = if ($Rest) { [int]$Rest[0] } else { 15 }; Get-ChildItem C:\sfexa\run_*.log | Sort-Object LastWriteTime | Select-Object -Last 1 | ForEach-Object { Get-Content $_.FullName -Tail $n } }
  'stop' { $id = Get-Content "$ctl\pid.txt" -ErrorAction SilentlyContinue; if ($id) { Stop-Process -Id ([int]$id) -Force -ErrorAction SilentlyContinue; "stopped $id" } }
}
