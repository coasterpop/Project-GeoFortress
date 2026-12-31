param([string]$Name='ProjectGeoFortress-Win')
$ErrorActionPreference='Stop'
$root=(Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
if($Name -notmatch '^[A-Za-z0-9._-]+$'){throw 'Invalid release folder name.'}
$destination=Join-Path $root ('releases\'+$Name)
if(Test-Path -LiteralPath $destination){throw "Release folder already exists: $destination. Choose a new name; existing files are never removed."}
$recompJsonPath = Join-Path $root 'recomplauncher.json'
if(!(Test-Path -LiteralPath $recompJsonPath)){throw "Missing recomplauncher.json: $recompJsonPath"}
Get-Content -LiteralPath $recompJsonPath -Raw -Encoding UTF8 | ConvertFrom-Json | Out-Null
& (Join-Path $root 'launcher\build.ps1')
foreach($directory in @('launcher\assets','launcher\tools','runtime','licenses','source\launcher','source\overrides','source\patches')) {
 [void](New-Item -ItemType Directory -Force -Path (Join-Path $destination $directory))
}
Copy-Item -LiteralPath (Join-Path $root 'launcher\GeoFortress.exe') -Destination (Join-Path $destination 'GeoFortress.exe')
Copy-Item -LiteralPath (Join-Path $root 'recomplauncher.json') -Destination (Join-Path $destination 'recomplauncher.json')
Copy-Item -LiteralPath (Join-Path $root 'launcher\tools\GeoChdTool.exe') -Destination (Join-Path $destination 'launcher\tools')
foreach($name in @('launcher.ico','project-sword.ico')) {
 Copy-Item -LiteralPath (Join-Path $root ('launcher\assets\'+$name)) -Destination (Join-Path $destination 'launcher\assets')
}
$runner='C:\sfexa\PS2Recomp\out\build-clang\ps2xRuntime\ps2EntryRunner.exe'
Copy-Item -LiteralPath $runner -Destination (Join-Path $destination 'runtime')
$runnerJp='C:\sfexa\PS2Recomp\out\build-clang-jp\ps2xRuntime\ps2EntryRunner_jp.exe'
if(!(Test-Path -LiteralPath $runnerJp)){throw "Required JP runner binary is missing: $runnerJp"}
Copy-Item -LiteralPath $runnerJp -Destination (Join-Path $destination 'runtime')
$worldBakePolicy = Join-Path $root 'generated\b1_profile_policy.json'
if(!(Test-Path -LiteralPath $worldBakePolicy)){throw "Required world tessellation policy is missing: $worldBakePolicy"}
Copy-Item -LiteralPath $worldBakePolicy -Destination (Join-Path $destination 'runtime\b1_profile_policy.json')
$worldRoadUv = Join-Path $root 'generated\world_road_uv.bin'
if(!(Test-Path -LiteralPath $worldRoadUv)){throw "Required world RoadV table is missing: $worldRoadUv"}
Copy-Item -LiteralPath $worldRoadUv -Destination (Join-Path $destination 'runtime\world_road_uv.bin')
$runnerDir = Split-Path $runner -Parent
$requiredDlls = @(
 'avcodec-61.dll','avutil-59.dll','swscale-8.dll','swresample-5.dll',
 'zlib1.dll','brotlicommon.dll','brotlidec.dll','brotlienc.dll',
 'jxl.dll','jxl_cms.dll','jxl_threads.dll',
 'libwebp.dll','libwebpmux.dll','libsharpyuv.dll'
)
foreach($dll in $requiredDlls) {
 $dllPath = Join-Path $runnerDir $dll
 if(!(Test-Path -LiteralPath $dllPath)){throw "Required runtime DLL is missing: $dllPath"}
 Copy-Item -LiteralPath $dllPath -Destination (Join-Path $destination 'runtime')
}
# Do not ship writable runtime\ps2EntryRunner{,_jp}.settings.ini files: GeoFortress.exe stores
# standalone portable settings under config\ so extracting a newer archive never overwrites user settings.
$repoTag = ''
$repoCommit = ''
$repoDirty = $false
try { $repoDirty = [bool](& git -C $root status --porcelain 2>$null | Select-Object -First 1) } catch {}
if (!$repoDirty) { try { $repoTag = (& git -C $root describe --tags --exact-match 2>$null | Select-Object -First 1).Trim() } catch {} }
try { $repoCommit = (& git -C $root rev-parse --short HEAD 2>$null | Select-Object -First 1).Trim() } catch {}
if (!$repoTag) { $repoTag = '0.9.2 Beta' }
$releaseJson = @{schema=1;version=$repoTag;commit=$repoCommit;repository='https://github.com/coasterpop/Project-GeoFortress';game='Shining Force EXA';region='NTSC-U / NTSC-J';serial='SLUS-21567 / SLPM-66646';elfSha256='82e4a390a0865699db094be1518bdb5b70994ba3e8c9d001c5cd626bff3afee3';jpElfSha256='bc5ee157fa4e61e34895652ec623754ec2bf5787b28b30ac8e060f2257882548';containsDiscData=$false} | ConvertTo-Json
[System.IO.File]::WriteAllText((Join-Path $destination 'release.json'), $releaseJson, [System.Text.UTF8Encoding]::new($false))
Copy-Item -LiteralPath 'C:\sfexa\PS2Recomp\LICENSE' -Destination (Join-Path $destination 'licenses\PS2Recomp-GPL-3.0.txt')
# Explicit allowlist of actually shipped runtime dependencies (never glob build-only _deps/*-src).
$shippedDeps = @(
 'gsn_vma-src', 'gsn_volk-src', 'gsn_vulkan_headers-src',
 'imgui-src', 'parallel_gs-src', 'raylib-src', 'sdl3-src', 'zstd-src'
)
foreach ($component in $shippedDeps) {
 $compDir = Join-Path 'C:\sfexa\PS2Recomp\out\build-clang\_deps' $component
 if (!(Test-Path -LiteralPath $compDir)) { throw "Required shipped dependency source missing: $compDir" }
 Get-ChildItem -LiteralPath $compDir -File | Where-Object Name -match '^(LICENSE|COPYING|COPYRIGHT)' | ForEach-Object {
  Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $destination ('licenses\'+$component+'-'+$_.Name+'.txt'))
 }
}
Get-ChildItem -LiteralPath (Join-Path $root 'launcher') -File | Where-Object { $_.Extension -in '.cs','.xaml','.manifest','.ps1' } | Copy-Item -Destination (Join-Path $destination 'source\launcher')
Copy-Item -LiteralPath (Join-Path $root 'launcher\chd') -Destination (Join-Path $destination 'source\launcher\chd') -Recurse
Get-ChildItem -LiteralPath (Join-Path $root 'overrides') -File | Where-Object { $_.Extension -in '.cpp','.h' } | Copy-Item -Destination (Join-Path $destination 'source\overrides')
[void](New-Item -ItemType Directory -Force -Path (Join-Path $destination 'source\third_party'))
Copy-Item -LiteralPath (Join-Path $root 'third_party\libchdr') -Destination (Join-Path $destination 'source\third_party\libchdr') -Recurse
Copy-Item -LiteralPath (Join-Path $root 'third_party\libchdr\LICENSE.txt') -Destination (Join-Path $destination 'licenses\libchdr-BSD-3-Clause.txt')
$smaaLic = 'C:\sfexa\PS2Recomp\ps2xRuntime\src\lib\third_party\smaa\LICENSE.txt'
if (!(Test-Path -LiteralPath $smaaLic)) { throw "Required third-party license is missing: $smaaLic" }
Copy-Item -LiteralPath $smaaLic -Destination (Join-Path $destination 'licenses\SMAA-MIT.txt')
$requiredLicenses = @(
 @{ Src = (Join-Path $root 'launcher\assets\fonts\OFL-fonts.txt'); Dst = 'fonts-OFL-1.1.txt' },
 @{ Src = 'C:\sfexa\PS2Recomp\out\build-clang\_deps\parallel_gs-src\Granite\LICENSE'; Dst = 'Granite-MIT.txt' },
 @{ Src = (Join-Path $root 'third_party\libchdr\deps\lzma-26.02\LICENSE'); Dst = 'libchdr-lzma-LICENSE.txt' },
 @{ Src = (Join-Path $root 'third_party\licenses\miniz-MIT.txt'); Dst = 'miniz-MIT.txt' },
 @{ Src = (Join-Path $root 'third_party\licenses\FidelityFX-SDK-MIT.txt'); Dst = 'FidelityFX-SDK-MIT.txt' },
 @{ Src = (Join-Path $root 'third_party\licenses\Streamline-MIT.txt'); Dst = 'Streamline-MIT.txt' },
 @{ Src = (Join-Path $root 'third_party\licenses\FFmpeg-LGPL-2.1.txt'); Dst = 'FFmpeg-LGPL-2.1.txt' },
 @{ Src = (Join-Path $root 'third_party\licenses\zlib-LICENSE.txt'); Dst = 'zlib-LICENSE.txt' },
 @{ Src = (Join-Path $root 'third_party\licenses\brotli-MIT.txt'); Dst = 'brotli-MIT.txt' },
 @{ Src = (Join-Path $root 'third_party\licenses\libjxl-BSD-3-Clause.txt'); Dst = 'libjxl-BSD-3-Clause.txt' },
 @{ Src = (Join-Path $root 'third_party\licenses\libwebp-BSD-3-Clause.txt'); Dst = 'libwebp-BSD-3-Clause.txt' },
 @{ Src = (Join-Path $root 'third_party\licenses\OpenSubdiv-Apache-2.0.txt'); Dst = 'OpenSubdiv-Apache-2.0.txt' }
)
foreach ($lic in $requiredLicenses) {
 if (!(Test-Path -LiteralPath $lic.Src)) { throw ('Required third-party license is missing: ' + $lic.Src) }
 Copy-Item -LiteralPath $lic.Src -Destination (Join-Path $destination ('licenses\' + $lic.Dst))
}
[void](New-Item -ItemType Directory -Force -Path (Join-Path $destination 'source\launcher\assets'))
foreach($name in @('launcher.ico','project-sword.ico')) {
 Copy-Item -LiteralPath (Join-Path $root ('launcher\assets\'+$name)) -Destination (Join-Path $destination 'source\launcher\assets')
}
$fontsSrc = Join-Path $root 'launcher\assets\fonts'
if (Test-Path -LiteralPath $fontsSrc) { Copy-Item -LiteralPath $fontsSrc -Destination (Join-Path $destination 'source\launcher\assets\fonts') -Recurse -Force }
Get-ChildItem -LiteralPath (Join-Path $root 'patches') -File -Filter '*.patch' | Copy-Item -Destination (Join-Path $destination 'source\patches')
$upstream=([IO.File]::ReadAllText('C:\sfexa\PS2Recomp\.git\HEAD')).Trim()
if($upstream.StartsWith('ref: ')){$upstream=([IO.File]::ReadAllText((Join-Path 'C:\sfexa\PS2Recomp\.git' $upstream.Substring(5)))).Trim()}
[IO.File]::WriteAllText((Join-Path $destination 'source\RUNTIME-SOURCE.txt'),"PS2Recomp: https://github.com/ran-j/PS2Recomp`r`nCheckout: $upstream`r`nLocal patch copies are in source/patches. No generated game C++ or disc files are included.`r`n")
$readme=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'release-readme.txt'))
[IO.File]::WriteAllText((Join-Path $destination 'README.txt'),$readme)
Copy-Item -LiteralPath (Join-Path $root 'CHANGELOG.md') -Destination (Join-Path $destination 'CHANGELOG.md') -Force
Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination (Join-Path $destination 'LICENSE.txt') -Force
$inventory=@(Get-ChildItem -LiteralPath $destination -Recurse -File | Sort-Object FullName | ForEach-Object {
 $relative=$_.FullName.Substring($destination.Length+1).Replace('\','/')
 (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()+'  '+$relative
})
[IO.File]::WriteAllLines((Join-Path $destination 'SHA256SUMS.txt'),$inventory)
# Explicit package allowlist: fail rather than copying unknown content silently.
$bad=@(Get-ChildItem -LiteralPath $destination -Recurse -File | Where-Object {
 $_.Name -match '^(SLUS_|SLPM_|SYSTEM\.CNF|0FLIST\.DIR|dirinfo\.bin|modules\.bin|ioprp)' -or
 $_.Name -match '^(sl\..*\.dll|nvngx_.*\.dll|amd_fidelityfx_.*\.dll)$' -or
 $_.Name -match '\.settings\.ini$' -or
 $_.Name -match '\.controls\.ini$' -or
 $_.Name -match '^settings\.json$' -or
 $_.Name -match '\.ncnn\.bin$' -or
 $_.Name -match '^world_subdiv_l0_.*\.bin$' -or
 $_.Name -match '^sfexa_texgen' -or
 $_.Extension -in '.iso','.chd','.irx','.img','.pdb','.log','.state','.mcd','.ps2','.dds','.ktx2','.onnx','.param','.pth','.safetensors'
})
if($bad.Count){throw ('Unexpected disc data, upscaler DLLs, or development files in release folder: ' + (($bad | ForEach-Object Name) -join ', '))}
Write-Output $destination
