$ErrorActionPreference = 'Stop'
$chdExe = Join-Path $PSScriptRoot 'tools\GeoChdTool.exe'
$chdNeedsBuild = !(Test-Path -LiteralPath $chdExe)
if (!$chdNeedsBuild) {
    $exeTime = (Get-Item -LiteralPath $chdExe).LastWriteTimeUtc
    foreach ($src in @('chd\main.cpp', 'chd\CMakeLists.txt')) {
        $sp = Join-Path $PSScriptRoot $src
        if ((Test-Path -LiteralPath $sp) -and ((Get-Item -LiteralPath $sp).LastWriteTimeUtc -gt $exeTime)) {
            $chdNeedsBuild = $true
            break
        }
    }
}
if ($chdNeedsBuild) {
    & (Join-Path $PSScriptRoot 'chd\build.ps1')
}
$fwDir = Join-Path ([Environment]::GetFolderPath('Windows')) 'Microsoft.NET\Framework64\v4.0.30319'
$wpfDir = Join-Path $fwDir 'WPF'

# Prefer modern Roslyn csc.exe from Visual Studio (cleaner PE/IL metadata, /deterministic);
# fall back to the built-in .NET Framework 4.x csc.exe if Visual Studio is not installed.
$compiler = $null
$useRoslyn = $false
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (Test-Path -LiteralPath $vswhere) {
    $vsPath = (& $vswhere -latest -products * -property installationPath 2>$null | Select-Object -First 1)
    if ($vsPath) {
        $roslyn = Join-Path $vsPath 'MSBuild\Current\Bin\Roslyn\csc.exe'
        if (Test-Path -LiteralPath $roslyn) {
            $compiler = $roslyn
            $useRoslyn = $true
        }
    }
}
if (!$compiler) {
    $compiler = Join-Path $fwDir 'csc.exe'
}
if (!(Test-Path -LiteralPath $compiler)) { throw 'No C# compiler (Visual Studio Roslyn or .NET Framework csc.exe) is available.' }

$arguments = @(
    '/nologo',
    '/target:winexe',
    '/platform:x64',
    '/highentropyva+',
    '/optimize+'
)

if ($useRoslyn) {
    $arguments += @(
        '/deterministic',
        '/nostdlib+',
        ('/reference:' + (Join-Path $fwDir 'mscorlib.dll')),
        ('/reference:' + (Join-Path $fwDir 'System.dll')),
        ('/reference:' + (Join-Path $fwDir 'System.Core.dll')),
        ('/reference:' + (Join-Path $fwDir 'System.Drawing.dll')),
        ('/reference:' + (Join-Path $fwDir 'System.Xaml.dll')),
        ('/reference:' + (Join-Path $fwDir 'System.Windows.Forms.dll')),
        ('/reference:' + (Join-Path $fwDir 'System.Web.Extensions.dll')),
        ('/reference:' + (Join-Path $fwDir 'System.Xml.dll')),
        ('/reference:' + (Join-Path $fwDir 'System.IO.Compression.dll')),
        ('/reference:' + (Join-Path $fwDir 'System.IO.Compression.FileSystem.dll'))
    )
} else {
    $arguments += @(
        '/reference:System.Xaml.dll',
        '/reference:System.Windows.Forms.dll',
        '/reference:System.Web.Extensions.dll',
        '/reference:System.Xml.dll',
        '/reference:System.IO.Compression.dll',
        '/reference:System.IO.Compression.FileSystem.dll'
    )
}

# Pack embedded SIL OFL 1.1 TrueType fonts (Cinzel, Plus Jakarta Sans, JetBrains Mono) into a WPF .g.resources stream
# so GeoFortress.exe remains a self-contained single-file executable with zero external font files required.
$gResPath = Join-Path ([System.IO.Path]::GetTempPath()) ("GeoFortress_" + [Guid]::NewGuid().ToString('N') + ".g.resources")
$fontsDir = Join-Path $PSScriptRoot 'assets\fonts'
$fontStreams = @()
try {
    $rw = New-Object System.Resources.ResourceWriter($gResPath)
    try {
        foreach ($ttf in (Get-ChildItem -LiteralPath $fontsDir -Filter '*.ttf' | Sort-Object Name)) {
            $key = 'fonts/' + $ttf.Name.ToLowerInvariant()
            $fs = [System.IO.File]::OpenRead($ttf.FullName)
            $fontStreams += $fs
            $rw.AddResource($key, $fs)
        }
        $rw.Generate()
    } finally {
        $rw.Close()
        foreach ($fs in $fontStreams) { $fs.Dispose() }
    }

    $arguments += @(
        ('/reference:' + (Join-Path $wpfDir 'PresentationFramework.dll')),
        ('/reference:' + (Join-Path $wpfDir 'PresentationCore.dll')),
        ('/reference:' + (Join-Path $wpfDir 'WindowsBase.dll')),
        ('/resource:' + (Join-Path $PSScriptRoot 'MainWindow.xaml') + ',MainWindow.xaml'),
        ('/resource:' + $gResPath + ',GeoFortress.g.resources'),
        ('/win32icon:' + (Join-Path $PSScriptRoot 'assets\project-sword.ico')),
        ('/win32manifest:' + (Join-Path $PSScriptRoot 'app.manifest')),
        ('/out:' + (Join-Path $PSScriptRoot 'GeoFortress.exe')),
        (Join-Path $PSScriptRoot 'LauncherI18n.cs'),
        (Join-Path $PSScriptRoot 'NativeMethods.cs'),
        (Join-Path $PSScriptRoot 'ControlsConfig.cs'),
        (Join-Path $PSScriptRoot 'LauncherConfig.cs'),
        (Join-Path $PSScriptRoot 'GameSessionRunner.cs'),
        (Join-Path $PSScriptRoot 'Launcher.cs'),
        (Join-Path $PSScriptRoot 'DiscInstaller.cs'),
        (Join-Path $PSScriptRoot 'Ps2SaveImporter.cs')
    )

    & $compiler @arguments
    if ($LASTEXITCODE -ne 0) { throw 'Launcher compilation failed.' }
} finally {
    if (Test-Path -LiteralPath $gResPath) { Remove-Item -LiteralPath $gResPath -Force -ErrorAction SilentlyContinue }
}
Write-Output (Join-Path $PSScriptRoot 'GeoFortress.exe')
