param([int]$RestartFrom = 0)
$ErrorActionPreference='Stop'
if ($RestartFrom) {
 $previous = Get-Process -Id $RestartFrom -ErrorAction SilentlyContinue
 if (!$previous -or ($previous.ProcessName -ne 'ps2EntryRunner' -and $previous.ProcessName -ne 'ps2EntryRunner_jp')) { return }
 $null = $previous.Handle
 $previous.WaitForExit()
 if ($previous.ExitCode -ne 75) { return }
}
$root=(Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$elfUs=Join-Path $root 'data\game\SLUS_215.67'
$elfJp=Join-Path $root 'data\game\SLPM_666.46'
$isJp=$false
if(Test-Path -LiteralPath $elfUs){
 $elf=$elfUs
 if((Get-FileHash -LiteralPath $elf -Algorithm SHA256).Hash -ne '82E4A390A0865699DB094BE1518BDB5B70994BA3E8C9D001C5CD626BFF3AFEE3'){throw 'Unsupported game executable.'}
} elseif(Test-Path -LiteralPath $elfJp){
 $elf=$elfJp
 $isJp=$true
 if((Get-FileHash -LiteralPath $elf -Algorithm SHA256).Hash -ne 'BC5EE157FA4E61E34895652EC623754EC2BF5787B28B30AC8E060F2257882548'){throw 'Unsupported game executable.'}
} else {
 throw 'Game data is not installed. Select your NTSC-U or NTSC-J game disc backup in the launcher.'
}
if((Get-Process -Name ps2EntryRunner -ErrorAction SilentlyContinue) -or (Get-Process -Name ps2EntryRunner_jp -ErrorAction SilentlyContinue)){throw 'The game is already running.'}
$run=Join-Path $root 'generated\launcher'
[void](New-Item -ItemType Directory -Force -Path $run)
# Keep only the last 5 launch logs / session files so the folder never grows unbounded.
foreach($pattern in @('game_*.log','game_*.err','game_*.launch.json','session_*.json','session_*.json.log','session_*.json.runner-pid','install_*.json')) {
 Get-ChildItem -LiteralPath $run -Filter $pattern -File -ErrorAction SilentlyContinue |
  Sort-Object LastWriteTimeUtc -Descending | Select-Object -Skip 5 |
  Remove-Item -Force -ErrorAction SilentlyContinue
}
$env:PS2X_MC_ROOT=Join-Path $root 'saves'
[void](New-Item -ItemType Directory -Force -Path (Join-Path $env:PS2X_MC_ROOT 'mc0'),(Join-Path $env:PS2X_MC_ROOT 'mc1'))
# Retail boot only; never inherit diagnostic control or savestate/pad playback.
Get-ChildItem Env: | Where-Object { $_.Name -match '^PS2X_.*(DUMP|TRACE|PROF|CONTROL|PAD_SCRIPT|SAVE_STATE|SAVESTATE|WATCH)' } | ForEach-Object { Remove-Item ('Env:'+ $_.Name) }
. (Join-Path $root 'launcher\settings.ps1')
$launchEnvironment=Get-RunnerLaunchEnvironment
foreach($entry in $launchEnvironment.GetEnumerator()) {
 [Environment]::SetEnvironmentVariable($entry.Key,[string]$entry.Value,'Process')
}
# Shader / pipeline caches belong to the user, not to the install folder (which may be read-only and is replaced by
# updates): %LOCALAPPDATA%\ProjectGeoFortress\ShaderCache. The runner reads these paths with the ANSI code page, so
# a folder name outside it (a user name in another script) is passed as its 8.3 short form when one exists.
$cache=Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'ProjectGeoFortress\ShaderCache'
try {
 [void](New-Item -ItemType Directory -Force -Path $cache)
 $ansi=[Text.Encoding]::Default
 if($ansi.GetString($ansi.GetBytes($cache)) -ne $cache){
  $short=(New-Object -ComObject Scripting.FileSystemObject).GetFolder($cache).ShortPath
  if($short){$cache=$short}
 }
 $env:PS2X_GSN_PIPELINE_CACHE=$cache
 $env:PS2X_PGS_PIPELINE_CACHE=Join-Path $cache 'pipeline_cache.bin'
} catch {
 # No user cache folder: the runner keeps its caches next to its executable as before.
}
$log=Join-Path $run ('game_'+(Get-Date -Format 'yyyyMMdd_HHmmss_fff'))
$launchEnvironment | ConvertTo-Json | Set-Content -LiteralPath ($log+'.launch.json') -Encoding UTF8
$runner=Join-Path $root $(if($isJp){'runtime\ps2EntryRunner_jp.exe'}else{'runtime\ps2EntryRunner.exe'})
$process=Start-Process -FilePath $runner -ArgumentList ('"'+$elf+'"') -WorkingDirectory $run -WindowStyle Hidden -RedirectStandardOutput ($log+'.log') -RedirectStandardError ($log+'.err') -PassThru
"runner pid $($process.Id)"
if ($env:SFEXA_LAUNCHER_HANDOFF) { Set-Content -LiteralPath $env:SFEXA_LAUNCHER_HANDOFF -Value $process.Id }
Start-Process powershell.exe -ArgumentList '-NoProfile','-ExecutionPolicy','Bypass','-File',('"'+$PSCommandPath+'"'),'-RestartFrom',$process.Id -WindowStyle Hidden
