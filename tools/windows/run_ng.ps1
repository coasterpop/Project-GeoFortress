# Unattended / live test runs of the clang runner (logs C:\sfexa\run_<Tag>.log/.err, frames C:\sfexa\frames_<Tag>_*).
#   run_ng.ps1 -Fast -Seconds 200 -Tag x   New Game by a timed button sequence, then cross for the tutorial
#   run_ng.ps1 -Load -Tag x                 load the reference save (C:\sfexa\memsave, copied per run) and
#                                           return at once; drive it live with ctl.ps1 (village.ps1 does it all)
#   run_ng.ps1 -Live -Tag x                 like -Load without the save
#   -Pad "<PS2X_PAD_SCRIPT>"                own timed sequence
param([int]$Seconds = 500, [string]$Tag = 'ng', [int]$Start = 212, [switch]$SecondStart, [switch]$Fast, [switch]$Repro,
      [switch]$Load, [switch]$Live, [string]$Save = 'C:\sfexa\memsave', [string]$Pad = '',
      [string]$Exe = 'C:\sfexa\PS2Recomp\out\build-clang\ps2xRuntime\ps2EntryRunner.exe')
$d = "C:\sfexa\frames_${Tag}_$(Get-Date -Format HHmmss)"; New-Item -ItemType Directory $d | Out-Null
if (-not $env:PS2X_AUDIO_MUTE) { $env:PS2X_AUDIO_MUTE = '1' }
$env:PS2X_MC_ROOT = 'C:/sfexa/memtest'; $env:PS2X_RUN_TICK = '1'; $env:PS2X_FRAME_DUMP = $d.Replace('\', '/')
$crosses = (($Start + 28)..1200 | Where-Object { $_ % 20 -eq 0 } | ForEach-Object { "$_=cross" }) -join ';'
if ($Load) {
  # Load the saved game: a fresh copy of the reference save ($Save\mc0, mc1) per run, so runs never change it.
  $mc = "C:\sfexa\memrun_$Tag"
  if (Test-Path $mc) { Remove-Item -Recurse -Force $mc }
  New-Item -ItemType Directory $mc | Out-Null
  Copy-Item -Recurse "$Save\*" $mc
  $env:PS2X_MC_ROOT = $mc.Replace('\', '/')
  $Live = $true
}
if ($Live) {
  # No button sequence: drive the game live through PS2X_CONTROL (ctl.ps1 press / shot).
  Remove-Item Env:PS2X_PAD_SCRIPT -ErrorAction SilentlyContinue
} elseif ($Fast) {
  # Skip the intro movie, title, "up" to New Game, confirm twice; then cross for the tutorial dialogs.
  $env:PS2X_PAD_SCRIPT = "20=start;26=start;32=up;38=start;44=start;" + ((60..1200 | Where-Object { $_ % 20 -eq 0 } | ForEach-Object { "$_=cross" }) -join ';')
  # Inventory crash repro: in the field open the menu (start), cross, then back out (circle, circle).
  if ($Repro) { $env:PS2X_PAD_SCRIPT = "20=start;26=start;32=up;38=start;44=start;60=cross;80=cross;100=cross;130=start;134=cross;138=circle;142=circle" }
} else {
  $env:PS2X_PAD_SCRIPT = if ($SecondStart) { "$Start=start;$($Start + 10)=start;$($Start + 20)=up;$crosses" } else { "$Start=start;$($Start + 12)=up;$($Start + 18)=cross;$crosses" }
}
if ($Pad) { $env:PS2X_PAD_SCRIPT = $Pad }
if ($Live) {
  $ctl = 'C:\sfexa\ctl'; New-Item -ItemType Directory -Force $ctl | Out-Null
  Remove-Item "$ctl\*" -Force -ErrorAction SilentlyContinue
  $env:PS2X_CONTROL = $ctl.Replace('\', '/')
}
Set-Location C:\sfexa\disc
$p = Start-Process -FilePath $Exe -ArgumentList 'C:\sfexa\disc\SLUS_215.67' -RedirectStandardOutput "C:\sfexa\run_$Tag.log" -RedirectStandardError "C:\sfexa\run_$Tag.err" -PassThru
if ($Live) { Set-Content -Path 'C:\sfexa\ctl\pid.txt' -Value $p.Id; "live: pid $($p.Id), log C:\sfexa\run_$Tag.log"; return }
# Stop after $Seconds, or earlier if the runner exits on its own (crash): report the exit code.
if (-not $p.WaitForExit($Seconds * 1000)) { Stop-Process -Id $p.Id -Force } else { "runner exited early: code $($p.ExitCode) after $([int]((Get-Date) - $p.StartTime).TotalSeconds) s" }
Select-String -Path "C:\sfexa\run_$Tag.err" -Pattern 'dormant-at-0\] thread [0-9]|missing-target|unhonoured|Error' | Select-Object -First 4 | ForEach-Object { $_.Line.Substring(0, [Math]::Min(400, $_.Line.Length)) }
Get-ChildItem $d | Sort-Object { [int]($_.BaseName -replace '\D', '') } | Select-Object -Last 12 Name, Length | Format-Table -AutoSize | Out-String -Width 100
Select-String -Path "C:\sfexa\run_$Tag.log" -Pattern '\[run:tick\]|\[run:fps\]' | Select-Object -Last 2 | ForEach-Object Line
$d
