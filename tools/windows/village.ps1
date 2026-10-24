# Live run from the reference save into the village field (Memory Stone), then measure.
#   village.ps1 -Tag t1 [-Measure 30] [-Keep]   (-Keep leaves the game running)
#   -Save C:\sfexa\memsave_heavy                 loads at the village Memory Stone; the heavy open field is east
#                                                along the cliff path (also where New Game starts: run_ng -Fast)
param([string]$Tag = 'village', [int]$Measure = 30, [switch]$Keep, [string]$Save = 'C:\sfexa\memsave')
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$c = "$dir\ctl.ps1"
& "$dir\run_ng.ps1" -Load -Save $Save -Tag $Tag | Select-Object -First 1
# Intro movie -> start; title -> start; Load -> cross; slot 1 -> cross; journal -> circle.
Start-Sleep 22; & $c press start | Out-Null
Start-Sleep 4; & $c press start | Out-Null
Start-Sleep 8; & $c press cross | Out-Null
Start-Sleep 5; & $c press cross | Out-Null
Start-Sleep 12; & $c press circle | Out-Null
Start-Sleep $Measure
Select-String "C:\sfexa\run_$Tag.log" -Pattern '\[run:fps\]' | Select-Object -Last ([Math]::Max(1, [int]($Measure / 5) - 1)) | ForEach-Object Line
if (-not $Keep) { & $c stop | Out-Null }
