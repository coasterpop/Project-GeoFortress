param([string]$Name='ProjectGeoFortress-Win')
$ErrorActionPreference='Stop'
$root=(Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
if($Name -notmatch '^[A-Za-z0-9._-]+$'){throw 'Invalid release folder name.'}
$destination=Join-Path $root ('releases\'+$Name)
if(Test-Path -LiteralPath $destination){throw "Release folder already exists: $destination. Choose a new name; existing files are never removed."}
& (Join-Path $root 'launcher\build.ps1')
foreach($directory in @('launcher\assets','runtime','tools\windows','licenses','source\launcher','source\patches')) {
 [void](New-Item -ItemType Directory -Force -Path (Join-Path $destination $directory))
}
Copy-Item -LiteralPath (Join-Path $root 'launcher\GeoFortress.exe') -Destination (Join-Path $destination 'GeoFortress.exe')
foreach($name in @('launcher.ps1','settings.ps1','launch-session.ps1','install-game.ps1','DiscInstaller.dll')) {
 Copy-Item -LiteralPath (Join-Path $root ('launcher\'+$name)) -Destination (Join-Path $destination 'launcher')
}
[void](New-Item -ItemType Directory -Force -Path (Join-Path $destination 'launcher\tools'))
Copy-Item -LiteralPath (Join-Path $root 'launcher\tools\GeoChdTool.exe') -Destination (Join-Path $destination 'launcher\tools')
foreach($name in @('launcher-art-boar.png','reference-emblem.png','clean-emblem.png','launcher-layout.png','launcher.ico','project-sword.ico')) {
 Copy-Item -LiteralPath (Join-Path $root ('launcher\assets\'+$name)) -Destination (Join-Path $destination 'launcher\assets')
}
$runner='C:\sfexa\PS2Recomp\out\build-clang\ps2xRuntime\ps2EntryRunner.exe'
Copy-Item -LiteralPath $runner -Destination (Join-Path $destination 'runtime')
Get-ChildItem -LiteralPath (Split-Path $runner -Parent) -File -Filter '*.dll' | Copy-Item -Destination (Join-Path $destination 'runtime')
# Fresh defaults, never copy the owner's settings, memory cards, logs or caches.
$defaults=@('PS2X_60FPS=1','PS2X_ANTI_BLUR=1','PS2X_ASPECT=16:9','PS2X_AUDIO_MUTE=0','PS2X_GSN_ANISO=1','PS2X_GSN_MSAA=1','PS2X_GSN_SCALE=1','PS2X_GS_BACKEND=engine','PS2X_POST_AA=off','PS2X_PRESENT_FILTER=1','PS2X_PRESENT_PACING=vsync','PS2X_WINDOW_MODE=borderless')
[IO.File]::WriteAllLines((Join-Path $destination 'runtime\ps2EntryRunner.settings.ini'),$defaults)
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'run_portable.ps1') -Destination (Join-Path $destination 'tools\windows')
$batch="@echo off`r`nsetlocal`r`npowershell.exe -NoProfile -ExecutionPolicy Bypass -File `"%~dp0run_portable.ps1`"`r`nexit /b %errorlevel%`r`n"
[IO.File]::WriteAllText((Join-Path $destination 'tools\windows\run_current.bat'),$batch,[Text.Encoding]::ASCII)
$repoTag = ''
$repoCommit = ''
try { $repoTag = (& git -C $root describe --tags --exact-match 2>$null | Select-Object -First 1).Trim() } catch {}
try { $repoCommit = (& git -C $root rev-parse --short HEAD 2>$null | Select-Object -First 1).Trim() } catch {}
if (!$repoTag) { $repoTag = '0.7.1 Beta' }
@{schema=1;version=$repoTag;commit=$repoCommit;repository='https://github.com/coasterpop/Project-GeoFortress';game='Shining Force EXA';region='NTSC-U';serial='SLUS-21567';elfSha256='82e4a390a0865699db094be1518bdb5b70994ba3e8c9d001c5cd626bff3afee3';containsDiscData=$false} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $destination 'release.json') -Encoding UTF8
Copy-Item -LiteralPath 'C:\sfexa\PS2Recomp\LICENSE' -Destination (Join-Path $destination 'licenses\PS2Recomp-GPL-3.0.txt')
Get-ChildItem -LiteralPath 'C:\sfexa\PS2Recomp\out\build-clang\_deps' -Directory -Filter '*-src' | ForEach-Object {
 $component=$_.Name
 Get-ChildItem -LiteralPath $_.FullName -File | Where-Object Name -match '^(LICENSE|COPYING|COPYRIGHT)' | ForEach-Object {
  Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $destination ('licenses\'+$component+'-'+$_.Name+'.txt'))
 }
}
$ffmpegLicenses='C:\sfexa\PS2Recomp\out\build-clang\ThirdParty\ffmpeg-prefix\src\ffmpeg_external\licenses'
if(Test-Path -LiteralPath $ffmpegLicenses){Copy-Item -LiteralPath $ffmpegLicenses -Destination (Join-Path $destination 'licenses\ffmpeg') -Recurse}
Get-ChildItem -LiteralPath (Join-Path $root 'launcher') -File | Where-Object Extension -in '.cs','.ps1','.py' | Copy-Item -Destination (Join-Path $destination 'source\launcher')
Copy-Item -LiteralPath (Join-Path $root 'launcher\chd') -Destination (Join-Path $destination 'source\launcher\chd') -Recurse
[void](New-Item -ItemType Directory -Force -Path (Join-Path $destination 'source\third_party'))
Copy-Item -LiteralPath (Join-Path $root 'third_party\libchdr') -Destination (Join-Path $destination 'source\third_party\libchdr') -Recurse
Copy-Item -LiteralPath (Join-Path $root 'third_party\libchdr\LICENSE.txt') -Destination (Join-Path $destination 'licenses\libchdr-BSD-3-Clause.txt')
[void](New-Item -ItemType Directory -Force -Path (Join-Path $destination 'source\launcher\assets'))
foreach($name in @('launcher.ico','project-sword.ico','sword-icon.png','clean-emblem.png','reference-emblem.png')) {
 Copy-Item -LiteralPath (Join-Path $root ('launcher\assets\'+$name)) -Destination (Join-Path $destination 'source\launcher\assets')
}
Get-ChildItem -LiteralPath (Join-Path $root 'patches') -File -Filter '*.patch' | Copy-Item -Destination (Join-Path $destination 'source\patches')
Copy-Item -LiteralPath $PSCommandPath -Destination (Join-Path $destination 'source\package-release.ps1')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'run_portable.ps1') -Destination (Join-Path $destination 'source')
$upstream=([IO.File]::ReadAllText('C:\sfexa\PS2Recomp\.git\HEAD')).Trim()
if($upstream.StartsWith('ref: ')){$upstream=([IO.File]::ReadAllText((Join-Path 'C:\sfexa\PS2Recomp\.git' $upstream.Substring(5)))).Trim()}
[IO.File]::WriteAllText((Join-Path $destination 'source\RUNTIME-SOURCE.txt'),"PS2Recomp: https://github.com/ran-j/PS2Recomp`r`nCheckout: $upstream`r`nLocal patch copies are in source/patches. No generated game C++ or disc files are included.`r`n")
$readme=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'release-readme.txt'))
[IO.File]::WriteAllText((Join-Path $destination 'README.txt'),$readme)
Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination (Join-Path $destination 'LICENSE.txt') -Force
$inventory=@(Get-ChildItem -LiteralPath $destination -Recurse -File | Sort-Object FullName | ForEach-Object {
 $relative=$_.FullName.Substring($destination.Length+1).Replace('\','/')
 (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()+'  '+$relative
})
[IO.File]::WriteAllLines((Join-Path $destination 'SHA256SUMS.txt'),$inventory)
# Explicit package allowlist: fail rather than copying unknown content silently.
$bad=@(Get-ChildItem -LiteralPath $destination -Recurse -File | Where-Object { $_.Name -match '^(SLUS_|SYSTEM\.CNF|0FLIST\.DIR|dirinfo\.bin|modules\.bin|ioprp)' -or $_.Extension -in '.iso','.irx','.img','.pdb','.log' })
if($bad.Count){throw 'Unexpected disc data or development files in release folder.'}
Write-Output $destination
