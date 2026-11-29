$ErrorActionPreference = 'Stop'
if (!(Test-Path -LiteralPath (Join-Path $PSScriptRoot 'tools\GeoChdTool.exe'))) {
    & (Join-Path $PSScriptRoot 'chd\build.ps1')
}
$fwDir = Join-Path ([Environment]::GetFolderPath('Windows')) 'Microsoft.NET\Framework64\v4.0.30319'
$wpfDir = Join-Path $fwDir 'WPF'
$compiler = Join-Path $fwDir 'csc.exe'
if (!(Test-Path -LiteralPath $compiler)) { throw 'The Windows .NET Framework C# compiler is unavailable.' }

$arguments = @(
    '/nologo',
    '/target:winexe',
    '/optimize+',
    ('/reference:' + (Join-Path $wpfDir 'PresentationFramework.dll')),
    ('/reference:' + (Join-Path $wpfDir 'PresentationCore.dll')),
    ('/reference:' + (Join-Path $wpfDir 'WindowsBase.dll')),
    '/reference:System.Xaml.dll',
    '/reference:System.Windows.Forms.dll',
    '/reference:System.Web.Extensions.dll',
    '/reference:System.Xml.dll',
    ('/resource:' + (Join-Path $PSScriptRoot 'MainWindow.xaml') + ',MainWindow.xaml'),
    ('/win32icon:' + (Join-Path $PSScriptRoot 'assets\project-sword.ico')),
    ('/out:' + (Join-Path $PSScriptRoot 'GeoFortress.exe')),
    (Join-Path $PSScriptRoot 'Launcher.cs'),
    (Join-Path $PSScriptRoot 'DiscInstaller.cs'),
    (Join-Path $PSScriptRoot 'Ps2SaveImporter.cs')
)
& $compiler @arguments
if ($LASTEXITCODE -ne 0) { throw 'Launcher compilation failed.' }
Write-Output (Join-Path $PSScriptRoot 'GeoFortress.exe')
