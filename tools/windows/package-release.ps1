param([string]$Name='ProjectGeoFortress-Win')
$ErrorActionPreference='Stop'
$root=(Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
if($Name -notmatch '^[A-Za-z0-9._-]+$'){throw 'Invalid release folder name.'}
$destination=Join-Path $root ('releases\'+$Name)
if(Test-Path -LiteralPath $destination){throw "Release folder already exists: $destination. Choose a new name; existing files are never removed."}
& (Join-Path $root 'launcher\build.ps1')
foreach($directory in @('launcher\assets','launcher\tools','runtime','licenses','source\launcher','source\patches')) {
 [void](New-Item -ItemType Directory -Force -Path (Join-Path $destination $directory))
}
Copy-Item -LiteralPath (Join-Path $root 'launcher\GeoFortress.exe') -Destination (Join-Path $destination 'GeoFortress.exe')
Copy-Item -LiteralPath (Join-Path $root 'recomplauncher.json') -Destination (Join-Path $destination 'recomplauncher.json')
Copy-Item -LiteralPath (Join-Path $root 'launcher\tools\GeoChdTool.exe') -Destination (Join-Path $destination 'launcher\tools')
foreach($name in @('launcher-art-boar.png','reference-emblem.png','clean-emblem.png','launcher.ico','project-sword.ico')) {
 Copy-Item -LiteralPath (Join-Path $root ('launcher\assets\'+$name)) -Destination (Join-Path $destination 'launcher\assets')
}
$runner='C:\sfexa\PS2Recomp\out\build-clang\ps2xRuntime\ps2EntryRunner.exe'
Copy-Item -LiteralPath $runner -Destination (Join-Path $destination 'runtime')
$runnerJp='C:\sfexa\PS2Recomp\out\build-clang-jp\ps2xRuntime\ps2EntryRunner_jp.exe'
if(Test-Path -LiteralPath $runnerJp){Copy-Item -LiteralPath $runnerJp -Destination (Join-Path $destination 'runtime')}
Get-ChildItem -LiteralPath (Split-Path $runner -Parent) -File -Filter '*.dll' | Copy-Item -Destination (Join-Path $destination 'runtime')
# Fresh defaults, never copy the owner's settings, memory cards, logs or caches.
$defaults=@('PS2X_60FPS=1','PS2X_ANTI_BLUR=1','PS2X_ASPECT=16:9','PS2X_AUDIO_INTERP=sinc','PS2X_AUDIO_MUTE=0','PS2X_AUDIO_VOLUME=100','PS2X_DISTANCE_CULLING=original','PS2X_DLSS_PRESET=auto','PS2X_DLSS_RR_PRESET=auto','PS2X_DRAW_DISTANCE=1','PS2X_DYNAMIC_FPS=0','PS2X_FRAME_GEN=off','PS2X_GSN_ANISO=1','PS2X_GSN_MSAA=1','PS2X_GSN_SCALE=1','PS2X_GSN_SPRITE_FILTER=0','PS2X_GS_BACKEND=engine','PS2X_NATIVE_BLUR=1','PS2X_OUTLINES=1','PS2X_POST_AA=off','PS2X_PRESENT_FILTER=1','PS2X_PRESENT_PACING=mailbox','PS2X_PT_DENOISER=reblur','PS2X_PT_MODE=0','PS2X_SKIP_INTRO=off','PS2X_TARGET_FPS=60','PS2X_UPSCALER=off','PS2X_UPSCALER_HUD=0','PS2X_UPSCALER_QUALITY=quality','PS2X_WINDOW_MODE=borderless')
[IO.File]::WriteAllLines((Join-Path $destination 'runtime\ps2EntryRunner.settings.ini'),$defaults)
if(Test-Path -LiteralPath $runnerJp){[IO.File]::WriteAllLines((Join-Path $destination 'runtime\ps2EntryRunner_jp.settings.ini'),$defaults)}
$repoTag = ''
$repoCommit = ''
try { $repoTag = (& git -C $root describe --tags --exact-match 2>$null | Select-Object -First 1).Trim() } catch {}
try { $repoCommit = (& git -C $root rev-parse --short HEAD 2>$null | Select-Object -First 1).Trim() } catch {}
if (!$repoTag) { $repoTag = '0.8.1.1 Beta' }
@{schema=1;version=$repoTag;commit=$repoCommit;repository='https://github.com/coasterpop/Project-GeoFortress';game='Shining Force EXA';region='NTSC-U / NTSC-J';serial='SLUS-21567 / SLPM-66646';elfSha256='82e4a390a0865699db094be1518bdb5b70994ba3e8c9d001c5cd626bff3afee3';jpElfSha256='bc5ee157fa4e61e34895652ec623754ec2bf5787b28b30ac8e060f2257882548';containsDiscData=$false} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $destination 'release.json') -Encoding UTF8
Copy-Item -LiteralPath 'C:\sfexa\PS2Recomp\LICENSE' -Destination (Join-Path $destination 'licenses\PS2Recomp-GPL-3.0.txt')
Get-ChildItem -LiteralPath 'C:\sfexa\PS2Recomp\out\build-clang\_deps' -Directory -Filter '*-src' | ForEach-Object {
 $component=$_.Name
 Get-ChildItem -LiteralPath $_.FullName -File | Where-Object Name -match '^(LICENSE|COPYING|COPYRIGHT)' | ForEach-Object {
  Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $destination ('licenses\'+$component+'-'+$_.Name+'.txt'))
 }
}
$ffmpegLicenses='C:\sfexa\PS2Recomp\out\build-clang\ThirdParty\ffmpeg-prefix\src\ffmpeg_external\licenses'
if(Test-Path -LiteralPath $ffmpegLicenses){Copy-Item -LiteralPath $ffmpegLicenses -Destination (Join-Path $destination 'licenses\ffmpeg') -Recurse}
Get-ChildItem -LiteralPath (Join-Path $root 'launcher') -File | Where-Object Extension -in '.cs','.xaml' | Copy-Item -Destination (Join-Path $destination 'source\launcher')
Copy-Item -LiteralPath (Join-Path $root 'launcher\chd') -Destination (Join-Path $destination 'source\launcher\chd') -Recurse
Get-ChildItem -LiteralPath (Join-Path $destination 'source\launcher\chd') -Filter '*.ps1' -File -ErrorAction SilentlyContinue | Remove-Item -Force
[void](New-Item -ItemType Directory -Force -Path (Join-Path $destination 'source\third_party'))
Copy-Item -LiteralPath (Join-Path $root 'third_party\libchdr') -Destination (Join-Path $destination 'source\third_party\libchdr') -Recurse
Copy-Item -LiteralPath (Join-Path $root 'third_party\libchdr\LICENSE.txt') -Destination (Join-Path $destination 'licenses\libchdr-BSD-3-Clause.txt')
[void](New-Item -ItemType Directory -Force -Path (Join-Path $destination 'source\launcher\assets'))
foreach($name in @('launcher.ico','project-sword.ico','sword-icon.png','clean-emblem.png','reference-emblem.png')) {
 Copy-Item -LiteralPath (Join-Path $root ('launcher\assets\'+$name)) -Destination (Join-Path $destination 'source\launcher\assets')
}
Get-ChildItem -LiteralPath (Join-Path $root 'patches') -File -Filter '*.patch' | Copy-Item -Destination (Join-Path $destination 'source\patches')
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
$bad=@(Get-ChildItem -LiteralPath $destination -Recurse -File | Where-Object { $_.Name -match '^(SLUS_|SLPM_|SYSTEM\.CNF|0FLIST\.DIR|dirinfo\.bin|modules\.bin|ioprp)' -or $_.Extension -in '.iso','.irx','.img','.pdb','.log' })
if($bad.Count){throw 'Unexpected disc data or development files in release folder.'}
Write-Output $destination
