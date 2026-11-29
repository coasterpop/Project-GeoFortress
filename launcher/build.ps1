$ErrorActionPreference = 'Stop'
if (!(Test-Path -LiteralPath (Join-Path $PSScriptRoot 'tools\GeoChdTool.exe'))) {
    & (Join-Path $PSScriptRoot 'chd\build.ps1')
}
$compiler = Join-Path ([Environment]::GetFolderPath('Windows')) 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $compiler)) { throw 'The Windows .NET Framework C# compiler is unavailable.' }
$arguments = @('/nologo', '/target:winexe', '/optimize+', '/reference:System.Windows.Forms.dll',
    ('/win32icon:' + (Join-Path $PSScriptRoot 'assets\project-sword.ico')),
    ('/out:' + (Join-Path $PSScriptRoot 'GeoFortress.exe')),
    (Join-Path $PSScriptRoot 'Launcher.cs'))
& $compiler @arguments
if ($LASTEXITCODE -ne 0) { throw 'Launcher compilation failed.' }
Write-Output (Join-Path $PSScriptRoot 'GeoFortress.exe')
& $compiler /nologo /target:library /optimize+ /reference:System.Web.Extensions.dll (('/out:' + (Join-Path $PSScriptRoot 'DiscInstaller.dll'))) (Join-Path $PSScriptRoot 'DiscInstaller.cs') (Join-Path $PSScriptRoot 'Ps2SaveImporter.cs')
if ($LASTEXITCODE -ne 0) { throw 'Disc installer compilation failed.' }
