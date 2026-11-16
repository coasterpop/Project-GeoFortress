param(
    [Parameter(Mandatory=$true)][string]$StatusFile,
    [ValidateSet(30,60)][int]$FrameRate = 60,
    [int]$ObserveRunnerId = 0
)
$ErrorActionPreference = 'Stop'
Add-Type -Path (Join-Path $PSScriptRoot 'DiscInstaller.dll')
if (!$env:USERPROFILE) { $env:USERPROFILE = [Environment]::GetFolderPath('UserProfile') }
$root = Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'settings.ps1')
$state = @{ state='starting'; message='Starting game'; runnerPid=0; exitCode=$null }
function Publish-State {
    [ExaLauncherStatus]::WriteJson($StatusFile,($state | ConvertTo-Json))
}
$mutex = New-Object Threading.Mutex($false, 'Local\GeoFortressLauncherSession')
$locked = $false
try {
    $locked = $mutex.WaitOne(0)
    if (!$locked) { throw 'Another launcher session is already starting the game.' }
    if (!$ObserveRunnerId -and (Get-Process -Name ps2EntryRunner -ErrorAction SilentlyContinue)) {
        throw 'The game is already running. Close its window before starting another session.'
    }
    Publish-State
    if ($ObserveRunnerId) {
        $runnerId = $ObserveRunnerId
    } else {
    $preparedRunner = Prepare-Runner
    $preferences = Get-Content -LiteralPath (Join-Path $root 'generated\launcher\settings.json') -Raw | ConvertFrom-Json
    $entry = Join-Path $root 'tools\windows\run_current.bat'
    if (!(Test-Path -LiteralPath $entry)) { throw "Missing launch script: $entry" }
    $info = New-Object Diagnostics.ProcessStartInfo
    $info.FileName = "$env:SystemRoot\System32\cmd.exe"
    $info.Arguments = '/d /s /c ""' + $entry + '" > "' + $StatusFile + '.log" 2>&1"'
    $info.WorkingDirectory = $root
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardInput = $true
    foreach ($entry in (Get-RunnerLaunchEnvironment).GetEnumerator()) {
        if ([string]::IsNullOrEmpty($entry.Value)) { $info.EnvironmentVariables.Remove($entry.Key) }
        else { $info.EnvironmentVariables[$entry.Key] = $entry.Value }
    }
    $info.EnvironmentVariables['PS2X_60FPS'] = if ($FrameRate -eq 60) { '1' } else { '0' }
    $info.EnvironmentVariables['SFEXA_LAUNCHER_RUNNER'] = $preparedRunner
    $info.EnvironmentVariables['SFEXA_LAUNCHER_HANDOFF'] = "$StatusFile.runner-pid"
    if ($preferences.PS2X_PRESENT_PACING -in 'vsync','0') { $info.EnvironmentVariables['PS2X_PRESENT_PACING'] = $preferences.PS2X_PRESENT_PACING }
    # Never inherit a pad script / savestate loader from a diagnostic shell.
    $info.EnvironmentVariables.Remove('PS2X_PAD_SCRIPT')
    $process = New-Object Diagnostics.Process
    $process.StartInfo = $info
    [void]$process.Start()
    $process.StandardInput.Close()
    # The existing entry point starts the runner and returns; it does not wait for gameplay.
    # Use a file rather than pipes: detached descendants can retain inherited pipe handles.
    if (!$process.WaitForExit(30000)) {
        throw "The launch script did not return within 30 seconds. See $StatusFile.log"
    }
    $logStream = [IO.File]::Open("$StatusFile.log", [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
    $logReader = New-Object IO.StreamReader($logStream)
    try { $output = $logReader.ReadToEnd() } finally { $logReader.Dispose() }
    $match = [regex]::Match($output, 'runner pid\s+(\d+)')
    if (!$match.Success) {
        throw "The game did not start. Launch script exit code: $($process.ExitCode). See $StatusFile.log"
    }
    $runnerId = [int]$match.Groups[1].Value
    }
    $runner = Get-Process -Id $runnerId -ErrorAction SilentlyContinue
    if (!$runner -or $runner.ProcessName -ne 'ps2EntryRunner') {
        throw "The game exited during startup. See $StatusFile.log and the latest run_manual log."
    }
    if (!$ObserveRunnerId) { Set-GameDisplayMode $runner $preferences.windowMode }
    $state.state = 'running'
    $state.message = 'Game is running'
    $state.runnerPid = $runnerId
    Publish-State
    # Observe only. The owner closes the game; closing the launcher never stops it.
    $runner.WaitForExit()
    while (!$ObserveRunnerId -and $runner.ExitCode -eq 75) {
        $state.state = 'starting'
        $state.message = 'Restarting game'
        Publish-State
        $deadline = (Get-Date).AddMinutes(15)
        $next = $null
        do {
            $candidate = 0
            $handoff = Get-Content -LiteralPath "$StatusFile.runner-pid" -ErrorAction SilentlyContinue
            if ([int]::TryParse($handoff, [ref]$candidate) -and $candidate -ne $runner.Id) {
                $next = Get-Process -Id $candidate -ErrorAction SilentlyContinue
            }
            if (!$next) { Start-Sleep -Milliseconds 250 }
        } until ($next -or (Get-Date) -ge $deadline)
        if (!$next -or $next.ProcessName -ne 'ps2EntryRunner') { throw 'The game did not restart.' }
        $runner = $next
        Set-GameDisplayMode $runner $preferences.windowMode
        $state.state = 'running'
        $state.message = 'Game is running'
        $state.runnerPid = $runner.Id
        Publish-State
        $runner.WaitForExit()
    }
    $state.state = 'finished'
    $state.message = 'Ready to play'
    $state.exitCode = $runner.ExitCode
    Publish-State
} catch {
    $state.state = 'error'
    $state.message = $_.Exception.Message
    Publish-State
    exit 1
} finally {
    if ($locked) { $mutex.ReleaseMutex() }
    $mutex.Dispose()
}
