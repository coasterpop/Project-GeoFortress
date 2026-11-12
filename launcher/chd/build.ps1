$ErrorActionPreference='Stop'
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$build=Join-Path $root 'generated\chd-build'
$cmake=Join-Path $env:ProgramFiles 'CMake\bin\cmake.exe'
& $cmake -S $PSScriptRoot -B $build -G 'Visual Studio 18 2026' -A x64
if($LASTEXITCODE -ne 0){throw 'CHD decoder configuration failed.'}
& $cmake --build $build --config Release --target GeoChdTool -- /m:1 /p:TrackFileAccess=false /nodeReuse:false
if($LASTEXITCODE -ne 0){throw 'CHD decoder build failed.'}
[void](New-Item -ItemType Directory -Force (Join-Path $root 'launcher\tools'))
Copy-Item -LiteralPath (Join-Path $build 'Release\GeoChdTool.exe') -Destination (Join-Path $root 'launcher\tools\GeoChdTool.exe')
