# Shared by the launcher and its session helper. All writable files stay in the project.
$script:runnerSource = 'C:\sfexa\PS2Recomp\out\build-clang\ps2xRuntime\ps2EntryRunner.exe'
$script:runnerDirectory = Join-Path $root 'generated\launcher\runtime'
$script:runnerCopy = Join-Path $script:runnerDirectory 'ps2EntryRunner.exe'
$script:runtimeSettingsFile = Join-Path $script:runnerDirectory 'ps2EntryRunner.settings.ini'
$script:portable = Test-Path -LiteralPath (Join-Path $root 'release.json')
if ($script:portable) {
    $script:runnerSource = Join-Path $root 'runtime\ps2EntryRunner.exe'
    $script:runnerDirectory = Join-Path $root 'runtime'
    $script:runnerCopy = $script:runnerSource
    $script:runtimeSettingsFile = Join-Path $script:runnerDirectory 'ps2EntryRunner.settings.ini'
}
function Test-GameInstalled {
    $gameRoot = Join-Path $root 'data\game'
    try {
        $manifest = Get-Content -LiteralPath (Join-Path $gameRoot 'install.json') -Raw -ErrorAction Stop | ConvertFrom-Json
        if ($manifest.schema -ne 1 -or !$manifest.files.Count) { return $false }
        $isUs = ($manifest.game -eq 'SLUS-21567' -and $manifest.region -eq 'NTSC-U')
        $isJp = ($manifest.game -eq 'SLPM-66646' -and $manifest.region -eq 'NTSC-J')
        if (!$isUs -and !$isJp) { return $false }
        $canonical = [IO.Path]::GetFullPath($gameRoot) + [IO.Path]::DirectorySeparatorChar
        foreach ($file in $manifest.files) {
            $path = [IO.Path]::GetFullPath((Join-Path $gameRoot $file.path))
            if (!$path.StartsWith($canonical,[StringComparison]::OrdinalIgnoreCase)) { return $false }
            $actual = Get-Item -LiteralPath $path -ErrorAction Stop
            if ($actual.PSIsContainer -or $actual.Length -ne [long]$file.size) { return $false }
        }
        $elfName = if ($isJp) { 'SLPM_666.46' } else { 'SLUS_215.67' }
        $expectedHash = if ($isJp) { 'BC5EE157FA4E61E34895652EC623754EC2BF5787B28B30AC8E060F2257882548' } else { '82E4A390A0865699DB094BE1518BDB5B70994BA3E8C9D001C5CD626BFF3AFEE3' }
        $hash = (Get-FileHash -LiteralPath (Join-Path $gameRoot $elfName) -Algorithm SHA256 -ErrorAction Stop).Hash
        return $hash -eq $expectedHash
    } catch { return $false }
}
function Get-LaunchReadiness {
    if (!(Test-Path -LiteralPath $script:runnerSource)) { return @{ ready=$false; message='Runner is missing' } }
    if ($script:portable) {
        $inventory = Join-Path $root 'SHA256SUMS.txt'
        if (Test-Path -LiteralPath $inventory) {
            foreach ($line in [IO.File]::ReadAllLines($inventory)) {
                if ($line -match '^[0-9a-fA-F]{64}\s+runtime/([^/]+\.dll)$') {
                    if (!(Test-Path -LiteralPath (Join-Path $root ('runtime\'+$matches[1])))) { return @{ready=$false;message='Runtime dependency is missing'} }
                }
            }
        }
        if (!(Test-GameInstalled)) { return @{ ready=$false; message='Game not installed or incomplete' } }
    } else {
        $elf = Join-Path (Split-Path $root -Parent) 'disc\SLUS_215.67'
        if (!(Test-Path -LiteralPath $elf)) { return @{ ready=$false; message='Game data is missing' } }
    }
    return @{ ready=$true; message='Ready to play' }
}
$script:optionSpecs = @(
    @{ key='PS2X_ASPECT'; label='Aspect ratio'; values=@('4:3','16:10','16:9','21:9','32:9'); shown=@('4:3 - Original','16:10 - Widescreen','16:9 - Widescreen','21:9 - Ultrawide','32:9 - Super Ultrawide'); default='16:9' },
    @{ key='PS2X_GS_BACKEND'; label='Renderer'; values=@('engine','parallel'); shown=@('Geo renderer','paraLLEl-GS'); default='engine' },
    @{ key='windowMode'; label='Display mode'; values=@('windowed','borderless'); shown=@('Windowed','Windowed fullscreen'); default='borderless' },
    @{ key='PS2X_PRESENT_PACING'; label='VSync'; values=@('vsync','0'); shown=@('On','Off (60 Hz timer)'); default='vsync' },
    @{ key='PS2X_GSN_SCALE'; label='Internal resolution'; values=@('1','2','3','4','5','6','7','8','9','10'); shown=@('1x - Native (~480p)','2x (~720p)','3x (~1080p)','4x (~1440p)','5x (~4K)','6x (~4K+)','7x (~5K)','8x (~6K)','9x (~7K)','10x (~8K)'); default='1'; nativeOnly=$true },
    @{ key='PS2X_GSN_ANISO'; label='Anisotropic filtering'; values=@('1','4','8','16'); shown=@('Off','4x','8x','16x'); default='1'; nativeOnly=$true },
    @{ key='PS2X_GSN_MSAA'; label='MSAA'; values=@('1','2','4','8'); shown=@('Off','2x','4x','8x'); default='1'; nativeOnly=$true },
    @{ key='PS2X_POST_AA'; label='Post AA'; values=@('off','fxaa','smaa'); shown=@('Off','FXAA','SMAA'); default='off' },
    @{ key='PS2X_ANTI_BLUR'; label='Anti-blur'; values=@('0','1'); shown=@('Off','On'); default='1'; nativeOnly=$true },
    @{ key='PS2X_DISTANCE_CULLING'; label='Distance culling'; values=@('original','match','light','off'); shown=@('Original (PS2)','Match draw distance','Light','Off'); default='original' },
    @{ key='PS2X_OUTLINES'; label='Model outlines'; values=@('0','thin','1'); shown=@('Off','Thin (HD)','Original (PS2)'); default='1' },
    @{ key='PS2X_PRESENT_FILTER'; label='Output filter'; values=@('0','1'); shown=@('Sharp','Smooth'); default='1' },
    @{ key='PS2X_60FPS'; label='Frame rate'; values=@('0','1'); shown=@('30 FPS - Original','60 FPS'); default='1' },
    @{ key='PS2X_AUDIO_MUTE'; label='Audio'; values=@('0','1'); shown=@('On','Muted'); default='0' }
)
function Read-RunnerSettings {
    $result = @{}
    $path = $script:runtimeSettingsFile
    if (!(Test-Path -LiteralPath $path)) { $path = [IO.Path]::ChangeExtension($script:runnerSource, '.settings.ini') }
    if (Test-Path -LiteralPath $path) {
        foreach ($line in [IO.File]::ReadAllLines($path)) {
            if ($line -match '^\s*(PS2X_[A-Z0-9_]+)\s*=\s*(.*?)\s*$') {
                $val = $matches[2]
                if ($matches[1] -eq 'PS2X_GS_BACKEND' -and $val -eq 'native') { $val = 'engine' }
                if ($matches[1] -eq 'PS2X_POST_AA' -and $val -eq 'smaa_extreme') { $val = 'smaa' }
                $result[$matches[1]] = $val
            }
        }
    }
    return $result
}
function Write-RunnerSettings([hashtable]$preferences) {
    [void](New-Item -ItemType Directory -Force -Path $script:runnerDirectory)
    $values = Read-RunnerSettings
    foreach ($spec in $script:optionSpecs) {
        if ($spec.key -like 'PS2X_*' -and $spec.values -contains [string]$preferences[$spec.key]) {
            $values[$spec.key] = [string]$preferences[$spec.key]
        }
    }
    if (@('windowed','borderless') -contains [string]$preferences['windowMode']) {
        $values['PS2X_WINDOW_MODE'] = [string]$preferences['windowMode']
    }
    $text = @('# Shared launcher / in-game menu settings. R1+SELECT remains available.')
    $text += @($values.Keys | Sort-Object | ForEach-Object { $_ + '=' + $values[$_] })
    [IO.File]::WriteAllLines("$script:runtimeSettingsFile.tmp", [string[]]$text)
    Move-Item -LiteralPath "$script:runtimeSettingsFile.tmp" -Destination $script:runtimeSettingsFile -Force
}
function Get-RunnerLaunchEnvironment {
    $saved = Read-RunnerSettings
    $values = @{}
    foreach ($spec in $script:optionSpecs) {
        if ($spec.key -notlike 'PS2X_*') { continue }
        $value = [string]$saved[$spec.key]
        if ($spec.values -notcontains $value) { $value = $spec.default }
        $values[$spec.key] = $value
    }
    # Same accepted video baseline as run_current/check_blockers_local.
    # Side expansion requires the game's progressive 512x416 camera surface.
    $values['PS2X_480P']='0'
    $values['PS2X_PROGRESSIVE_TEST']='1'
    $values['PS2X_CIRCUIT_SCANOUT']='1'
    $values['PS2X_FORCE_POINT']='0'
    $values['PS2X_WIDESCREEN']='0'
    $wide = $values['PS2X_ASPECT'] -ne '4:3'
    $values['PS2X_SIDE_EXPANSION']=if($wide){'1'}else{'0'}
    $values['PS2X_SIDE_GS_READY']=if($wide){'1'}else{'0'}
    $values['PS2X_ORIGINAL_43']=if($wide){'0'}else{'1'}
    $values['PS2X_GIF_VIEWPORT_QWORD']=if($wide){'0x2DA'}else{''}
    $values['PS2X_SIDE_PACKET_TRACE']=''
    return $values
}
function Prepare-Runner {
    if (!(Test-Path -LiteralPath $script:runnerSource)) { throw "Runner not found: $script:runnerSource" }
    if ($script:portable) { return $script:runnerSource }
    [void](New-Item -ItemType Directory -Force -Path $script:runnerDirectory)
    $files = @(Get-Item -LiteralPath $script:runnerSource)
    $files += @(Get-ChildItem -LiteralPath (Split-Path $script:runnerSource -Parent) -File -Filter '*.dll')
    foreach ($file in $files) {
        $destination = Join-Path $script:runnerDirectory $file.Name
        $copy = Get-Item -LiteralPath $destination -ErrorAction SilentlyContinue
        if (!$copy -or $copy.Length -ne $file.Length -or $copy.LastWriteTimeUtc -ne $file.LastWriteTimeUtc) {
            Copy-Item -LiteralPath $file.FullName -Destination "$destination.tmp" -Force
            Move-Item -LiteralPath "$destination.tmp" -Destination $destination -Force
        }
    }
    if (!(Test-Path -LiteralPath $script:runtimeSettingsFile)) {
        $original = [IO.Path]::ChangeExtension($script:runnerSource, '.settings.ini')
        if (Test-Path -LiteralPath $original) { Copy-Item -LiteralPath $original -Destination $script:runtimeSettingsFile }
    }
    return $script:runnerCopy
}
function Set-GameDisplayMode([Diagnostics.Process]$runner, [string]$mode) {
    if ($mode -ne 'borderless') { return }
    if (!('GeoFortressDisplay' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class GeoFortressDisplay {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct MONITORINFO { public int cbSize; public RECT monitor, work; public uint flags; }
    [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr w, uint flags);
    [DllImport("user32.dll")] public static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
    [DllImport("user32.dll", EntryPoint="GetWindowLongW")] public static extern int GetWindowLong(IntPtr w, int index);
    [DllImport("user32.dll", EntryPoint="SetWindowLongW")] public static extern int SetWindowLong(IntPtr w, int index, int value);
    [DllImport("user32.dll", SetLastError=true)] public static extern bool SetWindowPos(IntPtr w, IntPtr after, int x, int y, int cx, int cy, uint flags);
    public static void Borderless(IntPtr w) {
        var monitor = new MONITORINFO(); monitor.cbSize=Marshal.SizeOf(typeof(MONITORINFO));
        if(!GetMonitorInfo(MonitorFromWindow(w, 2), ref monitor)) throw new Exception("Cannot determine game monitor.");
        int style=GetWindowLong(w, -16); SetWindowLong(w, -16, style & ~0x00CF0000);
        var r=monitor.monitor;
        if(!SetWindowPos(w, IntPtr.Zero, r.Left, r.Top, r.Right-r.Left, r.Bottom-r.Top, 0x0020 | 0x0040 | 0x0004))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
    }
}
'@
    }
    $deadline = [DateTime]::UtcNow.AddSeconds(30)
    do {
        $runner.Refresh()
        if ($runner.HasExited) { throw 'Game exited before its window was ready.' }
        if ($runner.MainWindowHandle -ne [IntPtr]::Zero) {
            [GeoFortressDisplay]::Borderless($runner.MainWindowHandle)
            return
        }
        Start-Sleep -Milliseconds 250
    } while ([DateTime]::UtcNow -lt $deadline)
    throw 'Could not find the game window for fullscreen mode.'
}
