@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -Command ^
  "$mc='C:\sfexa\ee_test_mc_jp'; [void](New-Item -ItemType Directory -Force ($mc+'\mc0'),($mc+'\mc1'));" ^
  "$env:SFEXA_REGION='JP'; $env:PS2X_MC_ROOT=$mc; $env:PS2X_GS_BACKEND='engine'; $env:PS2X_60FPS='1';" ^
  "$env:PS2X_ASPECT='16:9'; $env:PS2X_SIDE_EXPANSION='1'; $env:PS2X_SIDE_GS_READY='1'; $env:PS2X_GIF_VIEWPORT_QWORD='0x2DA';" ^
  "$env:PS2X_PROGRESSIVE_TEST='1'; $env:PS2X_CIRCUIT_SCANOUT='1'; $env:PS2X_PRESENT_FILTER='1'; $env:PS2X_AUDIO_MUTE='0';" ^
  "$logDir='C:\sfexa';" ^
  "do {" ^
  "  foreach($pat in @('run_jp_*.log','run_jp_*.err')){ Get-ChildItem -LiteralPath $logDir -Filter $pat -File -EA SilentlyContinue | Sort-Object LastWriteTimeUtc -Desc | Select-Object -Skip 5 | Remove-Item -Force -EA SilentlyContinue };" ^
  "  $tag=Get-Date -Format 'yyyyMMdd_HHmmss';" ^
  "  $p=Start-Process -FilePath 'C:\sfexa\PS2Recomp\out\build-clang-jp\ps2xRuntime\ps2EntryRunner_jp.exe' -ArgumentList 'C:\sfexa\disc_jp\SLPM_666.46' -WorkingDirectory 'C:\sfexa\disc_jp' -WindowStyle Hidden -RedirectStandardOutput (Join-Path $logDir ('run_jp_'+$tag+'.log')) -RedirectStandardError (Join-Path $logDir ('run_jp_'+$tag+'.err')) -PassThru -Wait;" ^
  "} while ($p.ExitCode -eq 75)"
