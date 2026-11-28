param([Parameter(Mandatory=$true)][string]$DiscPath,[Parameter(Mandatory=$true)][string]$StatusFile)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$temporary=$null
$decoderProcess=$null
$expectedElfHash='82e4a390a0865699db094be1518bdb5b70994ba3e8c9d001c5cd626bff3afee3'
function Set-InstallProgress([string]$message,[int]$percent) {
 [ExaLauncherStatus]::WriteInstall($StatusFile,'installing',$message,$percent)
}
function Resolve-CueImage([string]$cuePath) {
 $cueDir=[IO.Path]::GetDirectoryName($cuePath)
 foreach($line in [IO.File]::ReadAllLines($cuePath)) {
  if($line -match '^\s*FILE\s+"([^"]+)"\s+\S+' -or $line -match '^\s*FILE\s+(\S+)\s+\S+') {
   $ref=$Matches[1]
   $candidate=if([IO.Path]::IsPathRooted($ref)){$ref}else{Join-Path $cueDir $ref}
   if(!(Test-Path -LiteralPath $candidate -PathType Leaf)){throw "CUE references missing image file: $ref"}
   return (Resolve-Path -LiteralPath $candidate).Path
  }
 }
 throw 'The selected CUE sheet does not reference a disc image file.'
}
try {
 Add-Type -Path (Join-Path $PSScriptRoot 'DiscInstaller.dll')
 [ExaDiscInstaller]::ProgressBase=0
 $inputPath=(Resolve-Path -LiteralPath $DiscPath).Path
 if(Test-Path -LiteralPath $inputPath -PathType Container) {
  [ExaDiscInstaller]::InstallFolder($inputPath,(Join-Path $root 'data\game'),$expectedElfHash,$StatusFile)
  exit 0
 }
 if([IO.Path]::GetExtension($inputPath) -ieq '.cue') {
  Set-InstallProgress 'Reading CUE sheet...' 0
  $inputPath=Resolve-CueImage $inputPath
 }
 $stream=[IO.File]::OpenRead($inputPath)
 try {
  $header=New-Object byte[] 8
  $read=$stream.Read($header,0,8)
  $isChd=$read -eq 8 -and [Text.Encoding]::ASCII.GetString($header) -eq 'MComprHD'
 } finally {$stream.Dispose()}
 if($isChd -or [IO.Path]::GetExtension($inputPath) -ieq '.chd') {
  if(!$isChd){throw 'This file is not a valid CHD backup.'}
  if(Test-Path -LiteralPath (Join-Path $root 'data\game')){throw 'Game data already exists. The installer never overwrites an installation.'}
  $decoder=Join-Path $PSScriptRoot 'tools\GeoChdTool.exe'
  if(!(Test-Path -LiteralPath $decoder)){throw 'The bundled CHD decoder is missing. Extract the complete release folder.'}
  Set-InstallProgress 'Checking CHD backup...' 0
  $info=& $decoder --info $inputPath 2>&1
  if($LASTEXITCODE -ne 0){throw ('CHD: '+($info -join ' '))}
  $sizeLine=$info | Where-Object {$_ -match '^BYTES=\d+$'} | Select-Object -First 1
  if(!$sizeLine){throw 'Cannot determine the CHD backup size.'}
  $bytes=[long]($sizeLine.Substring(6))
  $dataRoot=Join-Path $root 'data'
  [void](New-Item -ItemType Directory -Force -Path $dataRoot)
  if(([IO.File]::GetAttributes($dataRoot) -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw 'The install directory must not be a link.'}
  $drive=New-Object IO.DriveInfo([IO.Path]::GetPathRoot($dataRoot))
  if($bytes -gt ([long]::MaxValue-134217728)/2 -or $drive.AvailableFreeSpace -lt ($bytes*2+134217728)){throw 'Not enough free disk space for CHD decompression and game data.'}
  $temporary=Join-Path $dataRoot ('.chd-'+[Guid]::NewGuid().ToString('N'))
  [void](New-Item -ItemType Directory -Path $temporary)
  $decoded=Join-Path $temporary 'decoded.disc'
  $arguments='"'+$inputPath+'" "'+$decoded+'"'
  $start=New-Object Diagnostics.ProcessStartInfo
  $start.FileName=$decoder
  $start.Arguments=$arguments
  $start.UseShellExecute=$false
  $start.CreateNoWindow=$true
  $start.RedirectStandardOutput=$true
  $start.RedirectStandardError=$true
  $decoderProcess=New-Object Diagnostics.Process
  $decoderProcess.StartInfo=$start
  [void]$decoderProcess.Start()
  $lineTask=$decoderProcess.StandardOutput.ReadLineAsync()
  $errorTask=$decoderProcess.StandardError.ReadToEndAsync()
  $last=-1
  Set-InstallProgress 'Decompressing CHD backup...' 0
  while($true) {
   if(!$lineTask.IsCompleted){Start-Sleep -Milliseconds 100;continue}
   $line=$lineTask.Result
   if($null -eq $line){break}
   if($line -match '^PROGRESS (\d+)$') {
    $percent=[int]([int]$Matches[1]*35/100)
    if($percent -ne $last){Set-InstallProgress 'Decompressing CHD backup...' $percent; $last=$percent}
   }
   $lineTask=$decoderProcess.StandardOutput.ReadLineAsync()
  }
  $decoderProcess.WaitForExit()
  if($decoderProcess.ExitCode -ne 0){throw ('CHD: '+$errorTask.Result.Trim())}
  $inputPath=$decoded
  [ExaDiscInstaller]::ProgressBase=35
 }
 [ExaDiscInstaller]::Install($inputPath,(Join-Path $root 'data\game'),$expectedElfHash,$StatusFile)
} catch {
 [ExaLauncherStatus]::WriteInstall($StatusFile,'error',$_.Exception.GetBaseException().Message,0)
 exit 1
} finally {
 if($decoderProcess){if(!$decoderProcess.HasExited){$decoderProcess.Kill();$decoderProcess.WaitForExit()};$decoderProcess.Dispose()}
 if($temporary -and (Test-Path -LiteralPath $temporary)) {
  foreach($name in @('decoded.disc','decoder.out','decoder.err')) {
   $file=Join-Path $temporary $name
   if(Test-Path -LiteralPath $file){Remove-Item -LiteralPath $file -Force}
  }
  Remove-Item -LiteralPath $temporary -Force
 }
}
