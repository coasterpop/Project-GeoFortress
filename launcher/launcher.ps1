param([switch]$AutoPlay, [switch]$RenderOnly, [switch]$RenderSettings, [int]$ObserveRunnerId = 0)
$ErrorActionPreference = 'Stop'
# WPF font discovery requires WINDIR, which is absent in some tool-hosted shells.
if (!$env:WINDIR) { $env:WINDIR = [Environment]::GetFolderPath('Windows') }
if (!$env:USERPROFILE) { $env:USERPROFILE = [Environment]::GetFolderPath('UserProfile') }
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase
Add-Type -Path (Join-Path $PSScriptRoot 'DiscInstaller.dll')
# Keep this WPF window separate from the PowerShell host's taskbar group.
if (!('GeoFortress.ShellIdentity' -as [type])) {
 Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
namespace GeoFortress {
 public static class ShellIdentity {
  [DllImport("shell32.dll", CharSet=CharSet.Unicode)]
  public static extern int SetCurrentProcessExplicitAppUserModelID(string appID);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)]
  public static extern IntPtr LoadImage(IntPtr instance,string name,uint type,int width,int height,uint flags);
  [DllImport("user32.dll")]
  public static extern IntPtr SendMessage(IntPtr window,uint message,IntPtr wParam,IntPtr lParam);
  [DllImport("user32.dll")]
  public static extern bool DestroyIcon(IntPtr icon);
 }
}
'@
}
[void][GeoFortress.ShellIdentity]::SetCurrentProcessExplicitAppUserModelID('ProjectGeoFortress.Launcher')
$root = Split-Path $PSScriptRoot -Parent
$data = Join-Path $root 'generated\launcher'
[void](New-Item -ItemType Directory -Force -Path $data)
$settingsFile = Join-Path $data 'settings.json'
. (Join-Path $PSScriptRoot 'settings.ps1')
$script:settings = @{ frameRate=60; hideWhilePlaying=$true }
foreach ($spec in $script:optionSpecs) { $script:settings[$spec.key] = $spec.default }
if (Test-Path -LiteralPath $settingsFile) {
    try {
        $saved = Get-Content -LiteralPath $settingsFile -Raw | ConvertFrom-Json
        if ($saved.frameRate -in 30,60) { $script:settings.frameRate = [int]$saved.frameRate }
        if ($saved.hideWhilePlaying -is [bool]) { $script:settings.hideWhilePlaying = $saved.hideWhilePlaying }
        foreach ($spec in $script:optionSpecs) {
            $value = [string]$saved.($spec.key)
            if ($spec.values -contains $value) { $script:settings[$spec.key] = $value }
        }
    } catch { Write-Warning 'Could not read saved settings. Using defaults.' }
}
foreach ($entry in (Read-RunnerSettings).GetEnumerator()) {
    $spec = $script:optionSpecs | Where-Object key -eq $entry.Key | Select-Object -First 1
    if ($spec -and $spec.values -contains $entry.Value) { $script:settings[$entry.Key] = $entry.Value }
}
$script:sessionFile = $null
$script:sessionProcess = $null
$script:wasRunning = $false
$script:lastState = ''
$script:closing = $false
$uiMutex = New-Object Threading.Mutex($false, 'Local\GeoFortressLauncherUI')
$uiLocked = $false
if (!$RenderOnly) { $uiLocked = $uiMutex.WaitOne(0) }
if (!$RenderOnly -and !$uiLocked) {
    [void][Windows.MessageBox]::Show('The launcher is already open.', 'Project Geo-Fortress')
    $uiMutex.Dispose()
    exit
}
[xml]$xaml = @'
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
 xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
 xmlns:shell="clr-namespace:System.Windows.Shell;assembly=PresentationFramework"
 Title="Project Geo-Fortress" Width="1200" Height="752" MinWidth="960" MinHeight="601"
 WindowStyle="None" ResizeMode="CanResize" BorderThickness="0" WindowStartupLocation="CenterScreen"
 Background="#faf6ee" FontFamily="Georgia" FontWeight="Normal" Foreground="#112d43">
 <shell:WindowChrome.WindowChrome>
  <shell:WindowChrome CaptionHeight="0" ResizeBorderThickness="6" CornerRadius="0" GlassFrameThickness="0" UseAeroCaptionButtons="False"/>
 </shell:WindowChrome.WindowChrome>
 <Window.Resources>
  <Style x:Key="Hotspot" TargetType="Button">
   <Setter Property="Background" Value="Transparent"/>
   <Setter Property="BorderThickness" Value="0"/>
   <Setter Property="Cursor" Value="Hand"/>
   <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="Button">
    <Border Background="{TemplateBinding Background}" BorderThickness="0"><ContentPresenter/></Border>
    <ControlTemplate.Triggers>
     <Trigger Property="IsKeyboardFocused" Value="True"><Setter Property="Background" Value="#159c7d50"/></Trigger>
     <Trigger Property="IsMouseOver" Value="True"><Setter Property="Background" Value="#0c9c7d50"/></Trigger>
     <Trigger Property="IsEnabled" Value="False"><Setter Property="Cursor" Value="Arrow"/></Trigger>
    </ControlTemplate.Triggers>
   </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key="TextButton" TargetType="Button">
   <Setter Property="FontFamily" Value="Georgia"/><Setter Property="FontSize" Value="23"/>
   <Setter Property="Foreground" Value="#112d43"/><Setter Property="Background" Value="Transparent"/>
   <Setter Property="BorderThickness" Value="0"/><Setter Property="Padding" Value="12,7"/>
   <Setter Property="Cursor" Value="Hand"/>
  </Style>
 </Window.Resources>
 <Viewbox Stretch="Uniform">
  <Grid Width="1584" Height="992">
   <Image x:Name="Artwork" Stretch="Fill" RenderOptions.BitmapScalingMode="HighQuality"/>
   <Canvas>
    <Border x:Name="DragBar" Canvas.Left="20" Canvas.Top="12" Width="1435" Height="58" Background="Transparent"/>
    <Canvas x:Name="Branding" Width="580" Height="540" IsHitTestVisible="False"/>
    <Button x:Name="Play" Canvas.Left="210" Canvas.Top="584" Width="220" Height="54" Style="{StaticResource Hotspot}" AutomationProperties.Name="Play"/>
    <Button x:Name="Settings" Canvas.Left="210" Canvas.Top="648" Width="220" Height="54" Style="{StaticResource Hotspot}" AutomationProperties.Name="Settings"/>
    <Button x:Name="Exit" Canvas.Left="210" Canvas.Top="712" Width="220" Height="54" Style="{StaticResource Hotspot}" AutomationProperties.Name="Exit"/>
    <Button x:Name="Minimize" Canvas.Left="1467" Canvas.Top="17" Width="42" Height="42" Style="{StaticResource Hotspot}" AutomationProperties.Name="Minimize"/>
    <Button x:Name="Close" Canvas.Left="1523" Canvas.Top="17" Width="42" Height="42" Style="{StaticResource Hotspot}" AutomationProperties.Name="Close"/>
    <StackPanel Canvas.Left="58" Canvas.Top="810" Orientation="Horizontal" IsHitTestVisible="False">
     <Ellipse x:Name="StatusDot" Width="12" Height="12" Fill="#BE3A34" VerticalAlignment="Center" Margin="0,0,14,0"/>
     <TextBlock x:Name="StatusText" Text="Checking game files..." FontSize="19" VerticalAlignment="Center"/>
    </StackPanel>
    <TextBlock x:Name="LegalFooter" xml:space="preserve" Canvas.Left="58" Canvas.Top="916" Width="700" FontSize="10.5" LineHeight="14" Foreground="#A0988E" TextWrapping="Wrap" IsHitTestVisible="False"><Italic>Project Geo-Fortress </Italic><Run Text="is a non-commercial fan project. The original game "/><Italic>Shining Force EXA</Italic><Run Text=" (&#169; 2007 SEGA) was developed by Neverland Co., Ltd. and published by SEGA. "/><Italic>Shining Force</Italic><Run Text=", all related characters, logos, and original assets are trademarks or registered trademarks of SEGA Corporation. This project is not affiliated with, endorsed, sponsored, or specifically approved by SEGA."/></TextBlock>
   </Canvas>
   <Grid x:Name="SettingsPanel" Visibility="Collapsed" Background="#45000000">
    <Border Width="850" Background="#faf6ee" BorderBrush="#b5a18a" BorderThickness="1" CornerRadius="12" Padding="35" VerticalAlignment="Center">
     <StackPanel>
      <TextBlock Text="Settings" FontSize="35" Margin="0,0,0,30"/>
      <ScrollViewer MaxHeight="570" VerticalScrollBarVisibility="Auto" Margin="0,0,0,16">
       <Grid x:Name="OptionsGrid"><Grid.ColumnDefinitions><ColumnDefinition Width="350"/><ColumnDefinition Width="*"/></Grid.ColumnDefinitions></Grid>
      </ScrollViewer>
      <TextBlock x:Name="OptionsHint" FontSize="17" TextWrapping="Wrap" Foreground="#74695e" Margin="0,0,0,14"/>
      <CheckBox x:Name="HidePlaying" Content="Hide launcher while playing" FontSize="21" Margin="0,0,0,16"/>
      <TextBlock Text="Applies on next launch. In-game menu: R1 + SELECT" FontSize="18" Foreground="#74695e" Margin="0,0,0,15"/>
      <Separator Background="#d7cdbc" Margin="0,0,0,18"/>
      <WrapPanel>
       <Button x:Name="InstallGame" Content="Install game disc" Style="{StaticResource TextButton}"/>
       <Button x:Name="Logs" Content="Open logs" Style="{StaticResource TextButton}"/>
       <Button x:Name="Saves" Content="Save folder" Style="{StaticResource TextButton}"/>
      </WrapPanel>
      <StackPanel Orientation="Horizontal" HorizontalAlignment="Right" Margin="0,25,0,0">
       <Button x:Name="CancelSettings" Content="Cancel" Style="{StaticResource TextButton}"/>
       <Button x:Name="SaveSettings" Content="Save" Style="{StaticResource TextButton}"/>
      </StackPanel>
     </StackPanel>
    </Border>
   </Grid>
   <Grid x:Name="BusyPanel" Visibility="Collapsed" Background="#45000000">
    <Border Width="560" Background="#faf6ee" BorderBrush="#b5a18a" BorderThickness="1" CornerRadius="12" Padding="38" VerticalAlignment="Center">
     <StackPanel>
      <TextBlock x:Name="SessionText" Text="Starting game..." FontSize="27" TextWrapping="Wrap" Margin="0,0,0,18"/>
      <ProgressBar x:Name="InstallProgress" Minimum="0" Maximum="100" Height="14" Margin="0,0,0,18" Visibility="Collapsed" Foreground="#9D8053" Background="#E7DED0"/>
      <TextBlock x:Name="ProgressHint" Text="Close the game window to return to the launcher." FontSize="18" TextWrapping="Wrap" Foreground="#74695e"/>
     </StackPanel>
    </Border>
   </Grid>
  </Grid>
 </Viewbox>
</Window>
'@
$window = [Windows.Markup.XamlReader]::Load((New-Object Xml.XmlNodeReader $xaml))
$window.Icon = [Windows.Media.Imaging.BitmapFrame]::Create((New-Object Uri((Join-Path $PSScriptRoot 'assets\project-sword.ico'))))
$script:shellSmallIcon=[IntPtr]::Zero
$script:shellLargeIcon=[IntPtr]::Zero
function Set-LauncherShellIcon($targetWindow) {
 $path=Join-Path $PSScriptRoot 'assets\project-sword.ico'
 if($script:shellSmallIcon -eq [IntPtr]::Zero){$script:shellSmallIcon=[GeoFortress.ShellIdentity]::LoadImage([IntPtr]::Zero,$path,1,16,16,0x10)}
 if($script:shellLargeIcon -eq [IntPtr]::Zero){$script:shellLargeIcon=[GeoFortress.ShellIdentity]::LoadImage([IntPtr]::Zero,$path,1,32,32,0x10)}
 $handle=(New-Object Windows.Interop.WindowInteropHelper($targetWindow)).Handle
 if($script:shellSmallIcon -ne [IntPtr]::Zero){[void][GeoFortress.ShellIdentity]::SendMessage($handle,0x80,[IntPtr]::Zero,$script:shellSmallIcon)}
 if($script:shellLargeIcon -ne [IntPtr]::Zero){[void][GeoFortress.ShellIdentity]::SendMessage($handle,0x80,[IntPtr]1,$script:shellLargeIcon)}
}
$window.Add_SourceInitialized({ Set-LauncherShellIcon $window })
$window.Add_ContentRendered({ Set-LauncherShellIcon $window })
$controls = @{}
foreach ($name in 'Artwork','Branding','Play','Settings','Exit','Minimize','Close','DragBar','SettingsPanel','OptionsGrid','OptionsHint','HidePlaying','Logs','Saves','InstallGame','CancelSettings','SaveSettings','BusyPanel','SessionText','ProgressHint','InstallProgress','StatusDot','StatusText','LegalFooter') {
    $controls[$name] = $window.FindName($name)
}
$script:optionControls = @{}
$row = 0
foreach ($spec in $script:optionSpecs) {
    [void]$controls.OptionsGrid.RowDefinitions.Add((New-Object Windows.Controls.RowDefinition))
    $label = New-Object Windows.Controls.TextBlock
    $label.Text = $spec.label
    $label.FontSize = 22
    $label.VerticalAlignment = 'Center'
    $label.Margin = '0,5,12,8'
    [Windows.Controls.Grid]::SetRow($label, $row)
    [void]$controls.OptionsGrid.Children.Add($label)
    $combo = New-Object Windows.Controls.ComboBox
    $combo.FontFamily = New-Object Windows.Media.FontFamily('Georgia')
    $combo.FontSize = 21
    $combo.Padding = '8,4'
    $combo.Margin = '0,4,15,8'
    [Windows.Automation.AutomationProperties]::SetName($combo, $spec.label)
    foreach ($text in $spec.shown) { [void]$combo.Items.Add($text) }
    $combo.SelectedIndex = [Array]::IndexOf($spec.values, [string]$script:settings[$spec.key])
    [Windows.Controls.Grid]::SetRow($combo, $row)
    [Windows.Controls.Grid]::SetColumn($combo, 1)
    [void]$controls.OptionsGrid.Children.Add($combo)
    $script:optionControls[$spec.key] = $combo
    $row++
}
function Update-OptionAvailability {
    $native = $script:optionControls['PS2X_GS_BACKEND'].SelectedIndex -eq 0
    foreach ($spec in $script:optionSpecs) {
        if ($spec.nativeOnly) { $script:optionControls[$spec.key].IsEnabled = $native }
    }
    $lowResolution = $script:optionControls['PS2X_GSN_SCALE'].SelectedIndex -le 1
    $script:optionControls['PS2X_GSN_MSAA'].IsEnabled = $native -and $lowResolution
    $controls.OptionsHint.Text = if (!$native) { 'Resolution, AF, MSAA and anti-blur are available with the Native hardware renderer.' }
        elseif (!$lowResolution) { 'MSAA is available at internal resolution 1x or 2x. Higher resolutions use post anti-aliasing.' }
        else { 'Resolution scales 3D targets; UI and text keep their native pixel grid.' }
}
$script:optionControls['PS2X_GS_BACKEND'].Add_SelectionChanged({ Update-OptionAvailability })
$script:optionControls['PS2X_GSN_SCALE'].Add_SelectionChanged({ Update-OptionAvailability })
Update-OptionAvailability
$bitmap = New-Object Windows.Media.Imaging.BitmapImage
$bitmap.BeginInit()
$bitmap.CacheOption = [Windows.Media.Imaging.BitmapCacheOption]::OnLoad
$bitmap.UriSource = New-Object Uri((Join-Path $PSScriptRoot 'assets\launcher-layout.png'))
$bitmap.EndInit()
$bitmap.Freeze()
$controls.Artwork.Source = $bitmap
$letteringHalo=New-Object Windows.Media.Effects.DropShadowEffect
$letteringHalo.Color=[Windows.Media.Colors]::FloralWhite
$letteringHalo.ShadowDepth=0
$letteringHalo.BlurRadius=9
$letteringHalo.Opacity=1
$letteringHalo.Freeze()
function New-LetteringImage([string]$name,[double]$height) {
    $image=New-Object Windows.Controls.Image
    $image.Source=[Windows.Media.Imaging.BitmapFrame]::Create((New-Object Uri((Join-Path $PSScriptRoot ('assets\letter-'+$name+'.png')))))
    $image.Height=$height
    $image.Stretch='Uniform'
    $image.Effect=$letteringHalo
    [Windows.Media.RenderOptions]::SetBitmapScalingMode($image,'HighQuality')
    return $image
}
foreach($item in @(@{name='project';height=58;top=245},@{name='fortress';height=68;top=315},@{name='subtitle';height=35;top=480})) {
    $image=New-LetteringImage $item.name $item.height
    $width=$image.Source.Width*$item.height/$image.Source.Height
    [Windows.Controls.Canvas]::SetLeft($image,320-$width/2)
    [Windows.Controls.Canvas]::SetTop($image,$item.top)
    [void]$controls.Branding.Children.Add($image)
}
foreach($item in @(@{control='Play';name='play';height=36},@{control='Settings';name='settings';height=37},@{control='Exit';name='exit';height=28})) {
    $image=New-LetteringImage $item.name $item.height
    $image.Width=$image.Source.Width*$item.height/$image.Source.Height
    $image.HorizontalAlignment='Center'
    $controls[$item.control].Content=$image
}
function Save-Preferences {
    $script:settings.frameRate = if ($script:settings['PS2X_60FPS'] -eq '0') { 30 } else { 60 }
    Write-RunnerSettings $script:settings
    $temp = "$settingsFile.tmp"
    $script:settings | ConvertTo-Json | Set-Content -LiteralPath $temp -Encoding UTF8
    Move-Item -LiteralPath $temp -Destination $settingsFile -Force
}
function Show-Error([string]$message) {
    [void][Windows.MessageBox]::Show($window, $message, 'Project Geo-Fortress', 'OK', 'Error')
}
function Update-ReadyStatus {
    $readiness = Get-LaunchReadiness
    $controls.StatusDot.Fill = if ($readiness.ready) { '#79B73D' } else { '#BE3A34' }
    $controls.StatusText.Text = $readiness.message
}
function Update-InstallProgress($state) {
    $percent = [Math]::Max(0,[Math]::Min(100,[int]$state.percent))
    $controls.InstallProgress.Visibility = 'Visible'
    $controls.InstallProgress.IsIndeterminate = $false
    $controls.InstallProgress.Value = $percent
    $controls.SessionText.Text = $state.message
    $controls.ProgressHint.Text = "Installing your disc data: $percent%"
    $controls.StatusDot.Fill = '#BE3A34'
    $controls.StatusText.Text = "Installing game data: $percent%"
}
Update-ReadyStatus
function Install-Game {
    if ($script:sessionFile) { return }
    if (Test-GameInstalled) { [void][Windows.MessageBox]::Show($window,'Game data is already installed.','Project Geo-Fortress'); return }
    $dialog = New-Object Microsoft.Win32.OpenFileDialog
    $dialog.Title = 'Select a backup file from your own game disc (NTSC-U, SLUS-21567)'
    $dialog.Filter = 'Your game disc backup (including CHD)|*.*|Compressed DVD backup (*.chd)|*.chd'
    if (!$dialog.ShowDialog($window)) { return }
    $controls.SettingsPanel.Visibility = 'Collapsed'
    $session = Join-Path $data ('install_' + (Get-Date -Format 'yyyyMMdd_HHmmss_fff') + '.json')
    $installer = Join-Path $PSScriptRoot 'install-game.ps1'
    $arguments = '-NoProfile -ExecutionPolicy Bypass -File "' + $installer + '" -DiscPath "' + $dialog.FileName + '" -StatusFile "' + $session + '"'
    try {
        $script:sessionProcess = Start-Process -FilePath "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -ArgumentList $arguments -WorkingDirectory $root -WindowStyle Hidden -PassThru
        $script:sessionFile = $session
        $script:lastState = ''
        $controls.Play.IsEnabled = $false
        $controls.Settings.IsEnabled = $false
        $controls.BusyPanel.Visibility = 'Visible'
        $controls.SessionText.Text = 'Checking your game disc...'
        $controls.ProgressHint.Text = 'Installing data from your game disc backup. The source file will not be modified.'
        $controls.InstallProgress.Visibility = 'Visible'
        $controls.InstallProgress.IsIndeterminate = $true
        $controls.InstallProgress.Value = 0
        $controls.StatusDot.Fill = '#BE3A34'
        $controls.StatusText.Text = 'Checking your game disc...'
    } catch { Show-Error $_.Exception.Message }
}
function Start-Game {
    if ($script:sessionFile) { return }
    if ($script:portable -and !(Test-GameInstalled)) { Install-Game; return }
    if (!$ObserveRunnerId -and (Get-Process -Name ps2EntryRunner -ErrorAction SilentlyContinue)) {
        Show-Error 'The game is already running. Close its window before starting another session.'
        return
    }
    try {
        Save-Preferences
        $session = Join-Path $data ('session_' + (Get-Date -Format 'yyyyMMdd_HHmmss_fff') + '.json')
        $sessionScript = Join-Path $PSScriptRoot 'launch-session.ps1'
        $arguments = '-NoProfile -ExecutionPolicy Bypass -File "' + $sessionScript + '" -StatusFile "' + $session + '" -FrameRate ' + $script:settings.frameRate
        if ($ObserveRunnerId) { $arguments += ' -ObserveRunnerId ' + $ObserveRunnerId }
        $script:sessionProcess = Start-Process -FilePath "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -ArgumentList $arguments -WorkingDirectory $root -WindowStyle Hidden -PassThru
        $script:sessionFile = $session
        $script:wasRunning = $false
        $script:lastState = ''
        $controls.Play.IsEnabled = $false
        $controls.Settings.IsEnabled = $false
        $controls.BusyPanel.Visibility = 'Visible'
        $controls.SessionText.Text = 'Starting game...'
        $controls.InstallProgress.Visibility = 'Collapsed'
        $controls.ProgressHint.Text = 'Close the game window to return to the launcher.'
    } catch { Show-Error $_.Exception.Message }
}
$controls.Play.Add_Click({ Start-Game })
$controls.InstallGame.Add_Click({ Install-Game })
$controls.Settings.Add_Click({
    foreach ($entry in (Read-RunnerSettings).GetEnumerator()) {
        $spec = $script:optionSpecs | Where-Object key -eq $entry.Key | Select-Object -First 1
        if ($spec -and $spec.values -contains $entry.Value) { $script:settings[$entry.Key] = $entry.Value }
    }
    foreach ($spec in $script:optionSpecs) {
        $script:optionControls[$spec.key].SelectedIndex = [Array]::IndexOf($spec.values, [string]$script:settings[$spec.key])
    }
    Update-OptionAvailability
    $controls.HidePlaying.IsChecked = $script:settings.hideWhilePlaying
    $controls.SettingsPanel.Visibility = 'Visible'
    [void]$script:optionControls['PS2X_ASPECT'].Focus()
})
$controls.SaveSettings.Add_Click({
    try {
        foreach ($spec in $script:optionSpecs) {
            $script:settings[$spec.key] = $spec.values[$script:optionControls[$spec.key].SelectedIndex]
        }
        if ([int]$script:settings['PS2X_GSN_SCALE'] -gt 2) { $script:settings['PS2X_GSN_MSAA'] = '1' }
        $script:settings.hideWhilePlaying = [bool]$controls.HidePlaying.IsChecked
        Save-Preferences
        Update-ReadyStatus
        $controls.SettingsPanel.Visibility = 'Collapsed'
        [void]$controls.Settings.Focus()
    } catch { Show-Error $_.Exception.Message }
})
$controls.CancelSettings.Add_Click({ $controls.SettingsPanel.Visibility = 'Collapsed'; [void]$controls.Settings.Focus() })
$controls.Logs.Add_Click({ Start-Process explorer.exe -ArgumentList ('"' + $data + '"') })
$controls.Saves.Add_Click({
    $cards = $env:PS2X_MC_ROOT
    if ($script:portable) { $cards = Join-Path $root 'saves' }
    if (!$cards) {
        $cards = Join-Path $root 'generated\mc_blockers_reference'
        if (!(Test-Path (Join-Path $cards 'mc0'))) { $cards = Join-Path $root 'generated\mc_blockers' }
    }
    if (Test-Path -LiteralPath $cards) { Start-Process explorer.exe -ArgumentList ('"' + $cards + '"') }
    else { Show-Error 'The save folder has not been created yet.' }
})
$controls.Minimize.Add_Click({ $window.WindowState = 'Minimized' })
$controls.Close.Add_Click({ $window.Close() })
$controls.Exit.Add_Click({ $window.Close() })
$controls.DragBar.Add_MouseLeftButtonDown({ if ($_.ButtonState -eq 'Pressed') { $window.DragMove() } })
$window.Add_KeyDown({
    if ($_.Key -eq 'Escape' -and $controls.SettingsPanel.Visibility -eq 'Visible') { $controls.SettingsPanel.Visibility = 'Collapsed' }
})
$timer = New-Object Windows.Threading.DispatcherTimer
$timer.Interval = [TimeSpan]::FromMilliseconds(400)
$script:nextReadyCheck = [DateTime]::MinValue
function Poll-Session {
    if (!$script:sessionFile) {
        if ([DateTime]::UtcNow -ge $script:nextReadyCheck) {
            Update-ReadyStatus
            $script:nextReadyCheck = [DateTime]::UtcNow.AddSeconds(3)
        }
        return
    }
    $state = $null
    try { if (Test-Path -LiteralPath $script:sessionFile) { $state = [ExaLauncherStatus]::ReadJson($script:sessionFile) | ConvertFrom-Json } } catch { return }
    if (!$state) {
        if ($script:sessionProcess.HasExited) {
            $state = [pscustomobject]@{ state='error'; message='Launch helper exited before reporting status. Check generated/launcher.' }
        } else { return }
    }
    if ($state.kind -eq 'install' -and $state.state -eq 'installing') {
        Update-InstallProgress $state
    }
    if ($state.state -eq $script:lastState) { return }
    $script:lastState = $state.state
    if ($state.state -eq 'running') {
        $script:wasRunning = $true
        $controls.SessionText.Text = 'Game is running'
        $controls.StatusText.Text = 'Game is running'
        $controls.StatusDot.Fill = '#79B73D'
        if ($script:settings.hideWhilePlaying) { $window.Hide() }
    }
    if ($state.state -in 'finished','error') {
        $controls.BusyPanel.Visibility = 'Collapsed'
        $controls.Play.IsEnabled = $true
        $controls.Settings.IsEnabled = $true
        if (!$RenderOnly) {
            $window.Show()
            $window.WindowState = 'Normal'
            [void]$window.Activate()
        }
        $script:sessionFile = $null
        $controls.InstallProgress.Visibility = 'Collapsed'
        Update-ReadyStatus
        if ($state.state -eq 'error') { $controls.StatusDot.Fill = '#BE3A34'; $controls.StatusText.Text = 'Installation or launch failed' }
        if ($state.state -eq 'error') { Show-Error $state.message }
        elseif ($state.kind -eq 'install') { [void][Windows.MessageBox]::Show($window,$state.message,'Project Geo-Fortress') }
        elseif ($null -ne $state.exitCode -and $state.exitCode -ne 0) { Show-Error "The game exited with code $($state.exitCode). See the latest run_manual log." }
    }
}
$timer.Add_Tick({ Poll-Session })
$timer.Start()
$window.Add_Closed({
    if($script:shellSmallIcon -ne [IntPtr]::Zero){[void][GeoFortress.ShellIdentity]::DestroyIcon($script:shellSmallIcon)}
    if($script:shellLargeIcon -ne [IntPtr]::Zero){[void][GeoFortress.ShellIdentity]::DestroyIcon($script:shellLargeIcon)}
    $script:shellSmallIcon=[IntPtr]::Zero
    $script:shellLargeIcon=[IntPtr]::Zero
    $script:closing = $true
    $timer.Stop()
    if (!$RenderOnly) { [Windows.Threading.Dispatcher]::CurrentDispatcher.BeginInvokeShutdown('Background') }
})
try {
    if ($RenderOnly) {
        $window.Show()
        if ($RenderSettings) {
            $controls.Settings.RaiseEvent((New-Object Windows.RoutedEventArgs([Windows.Controls.Button]::ClickEvent)))
        }
        $window.UpdateLayout()
        $target = New-Object Windows.Media.Imaging.RenderTargetBitmap([int]$window.ActualWidth,[int]$window.ActualHeight,96,96,[Windows.Media.PixelFormats]::Pbgra32)
        $target.Render($window.Content)
        $encoder = New-Object Windows.Media.Imaging.PngBitmapEncoder
        $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($target))
        $renderName = if ($RenderSettings) { 'settings-panel.png' } else { 'prototype.png' }
        $stream = [IO.File]::Create((Join-Path $data $renderName))
        try { $encoder.Save($stream) } finally { $stream.Dispose() }
        $window.Close()
    } else {
        # Reopening the launcher can reconnect to its live session without a second boot.
        foreach ($candidate in (Get-ChildItem -LiteralPath $data -Filter 'session_*.json' | Sort-Object LastWriteTime -Descending | Select-Object -First 20)) {
            try {
                $live = [ExaLauncherStatus]::ReadJson($candidate.FullName) | ConvertFrom-Json
                if ($live.state -ne 'running') { continue }
                $liveProcess = Get-Process -Id $live.runnerPid -ErrorAction Stop
                if ($liveProcess.ProcessName -ne 'ps2EntryRunner') { continue }
                $script:sessionFile = $candidate.FullName
                $controls.Play.IsEnabled = $false
                $controls.Settings.IsEnabled = $false
                $controls.BusyPanel.Visibility = 'Visible'
                break
            } catch { continue }
        }
        if ($AutoPlay -and !$script:sessionFile) { $window.Add_ContentRendered({ Start-Game }) }
        # ShowDialog returns on Hide; keep a dispatcher alive so we can return after gameplay.
        $window.Show()
        [Windows.Threading.Dispatcher]::Run()
    }
} finally {
    $timer.Stop()
    if ($uiLocked) { $uiMutex.ReleaseMutex() }
    $uiMutex.Dispose()
}
