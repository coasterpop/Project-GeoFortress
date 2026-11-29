param([switch]$AutoPlay, [switch]$RenderOnly, [switch]$RenderSettings, [int]$ObserveRunnerId = 0)
$ErrorActionPreference = 'Stop'
# WPF font discovery requires WINDIR, which is absent in some tool-hosted shells.
if (!$env:WINDIR) { $env:WINDIR = [Environment]::GetFolderPath('Windows') }
if (!$env:USERPROFILE) { $env:USERPROFILE = [Environment]::GetFolderPath('UserProfile') }
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase, System.Windows.Forms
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
            if ($spec.key -eq 'PS2X_GS_BACKEND' -and $value -eq 'native') { $value = 'engine' }
            if ($spec.key -eq 'PS2X_POST_AA' -and $value -eq 'smaa_extreme') { $value = 'smaa' }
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
 WindowStyle="None" ResizeMode="CanResize" BorderThickness="1" BorderBrush="#D6C7B0"
 WindowStartupLocation="CenterScreen" Background="#FAF6EE"
 FontFamily="Segoe UI" FontWeight="Normal" Foreground="#172B40"
 TextOptions.TextFormattingMode="Ideal" TextOptions.TextRenderingMode="ClearType">
 <shell:WindowChrome.WindowChrome>
  <shell:WindowChrome CaptionHeight="0" ResizeBorderThickness="6" CornerRadius="0" GlassFrameThickness="0" UseAeroCaptionButtons="False"/>
 </shell:WindowChrome.WindowChrome>
 <Window.Resources>
  <Style x:Key="PrimaryButton" TargetType="Button">
   <Setter Property="Height" Value="62"/>
   <Setter Property="FontFamily" Value="Georgia"/>
   <Setter Property="FontSize" Value="24"/>
   <Setter Property="FontWeight" Value="Bold"/>
   <Setter Property="Foreground" Value="#FCF8F0"/>
   <Setter Property="Cursor" Value="Hand"/>
   <Setter Property="Template">
    <Setter.Value>
     <ControlTemplate TargetType="Button">
      <Border x:Name="Bd" CornerRadius="10" BorderThickness="1.5" BorderBrush="#C89B54" Padding="24,0">
       <Border.Background>
        <LinearGradientBrush StartPoint="0,0" EndPoint="1,1">
         <GradientStop Color="#1B3552" Offset="0"/>
         <GradientStop Color="#13263C" Offset="1"/>
        </LinearGradientBrush>
       </Border.Background>
       <Border.Effect>
        <DropShadowEffect Color="#3A2510" ShadowDepth="3" BlurRadius="14" Opacity="0.24" Direction="270"/>
       </Border.Effect>
       <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
      </Border>
      <ControlTemplate.Triggers>
       <Trigger Property="IsMouseOver" Value="True">
        <Setter TargetName="Bd" Property="BorderBrush" Value="#E3BA72"/>
        <Setter TargetName="Bd" Property="Background">
         <Setter.Value>
          <LinearGradientBrush StartPoint="0,0" EndPoint="1,1">
           <GradientStop Color="#25476D" Offset="0"/>
           <GradientStop Color="#1A3350" Offset="1"/>
          </LinearGradientBrush>
         </Setter.Value>
        </Setter>
       </Trigger>
       <Trigger Property="IsPressed" Value="True">
        <Setter TargetName="Bd" Property="Background" Value="#0F1F30"/>
       </Trigger>
       <Trigger Property="IsEnabled" Value="False">
        <Setter TargetName="Bd" Property="Opacity" Value="0.55"/>
        <Setter Property="Cursor" Value="Arrow"/>
       </Trigger>
      </ControlTemplate.Triggers>
     </ControlTemplate>
    </Setter.Value>
   </Setter>
  </Style>

  <Style x:Key="SecondaryButton" TargetType="Button">
   <Setter Property="Height" Value="54"/>
   <Setter Property="FontFamily" Value="Georgia"/>
   <Setter Property="FontSize" Value="20"/>
   <Setter Property="FontWeight" Value="SemiBold"/>
   <Setter Property="Foreground" Value="#1B324A"/>
   <Setter Property="Cursor" Value="Hand"/>
   <Setter Property="Template">
    <Setter.Value>
     <ControlTemplate TargetType="Button">
      <Border x:Name="Bd" CornerRadius="10" Background="#EBFAF5EC" BorderBrush="#CBB696" BorderThickness="1.25" Padding="20,0">
       <Border.Effect>
        <DropShadowEffect Color="#5E4A32" ShadowDepth="2" BlurRadius="10" Opacity="0.10" Direction="270"/>
       </Border.Effect>
       <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
      </Border>
      <ControlTemplate.Triggers>
       <Trigger Property="IsMouseOver" Value="True">
        <Setter TargetName="Bd" Property="Background" Value="#FFFDF9"/>
        <Setter TargetName="Bd" Property="BorderBrush" Value="#B68740"/>
       </Trigger>
       <Trigger Property="IsPressed" Value="True">
        <Setter TargetName="Bd" Property="Background" Value="#EFE4D2"/>
       </Trigger>
       <Trigger Property="IsEnabled" Value="False">
        <Setter TargetName="Bd" Property="Opacity" Value="0.5"/>
        <Setter Property="Cursor" Value="Arrow"/>
       </Trigger>
      </ControlTemplate.Triggers>
     </ControlTemplate>
    </Setter.Value>
   </Setter>
  </Style>

  <Style x:Key="ModalActionButton" TargetType="Button">
   <Setter Property="Height" Value="42"/>
   <Setter Property="FontFamily" Value="Segoe UI"/>
   <Setter Property="FontSize" Value="16"/>
   <Setter Property="FontWeight" Value="SemiBold"/>
   <Setter Property="Foreground" Value="#1B324A"/>
   <Setter Property="Cursor" Value="Hand"/>
   <Setter Property="Margin" Value="0,0,10,8"/>
   <Setter Property="Template">
    <Setter.Value>
     <ControlTemplate TargetType="Button">
      <Border x:Name="Bd" CornerRadius="7" Background="#F4EDE0" BorderBrush="#CEBC9F" BorderThickness="1" Padding="16,0">
       <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
      </Border>
      <ControlTemplate.Triggers>
       <Trigger Property="IsMouseOver" Value="True">
        <Setter TargetName="Bd" Property="Background" Value="#FFFBF2"/>
        <Setter TargetName="Bd" Property="BorderBrush" Value="#B68740"/>
       </Trigger>
       <Trigger Property="IsPressed" Value="True">
        <Setter TargetName="Bd" Property="Background" Value="#E9DEC9"/>
       </Trigger>
      </ControlTemplate.Triggers>
     </ControlTemplate>
    </Setter.Value>
   </Setter>
  </Style>

  <Style x:Key="ModalPrimaryButton" TargetType="Button">
   <Setter Property="Height" Value="44"/>
   <Setter Property="MinWidth" Value="120"/>
   <Setter Property="FontFamily" Value="Segoe UI"/>
   <Setter Property="FontSize" Value="17"/>
   <Setter Property="FontWeight" Value="SemiBold"/>
   <Setter Property="Foreground" Value="#FCF8F0"/>
   <Setter Property="Cursor" Value="Hand"/>
   <Setter Property="Template">
    <Setter.Value>
     <ControlTemplate TargetType="Button">
      <Border x:Name="Bd" CornerRadius="8" Background="#19334E" BorderBrush="#C89B54" BorderThickness="1.2" Padding="24,0">
       <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
      </Border>
      <ControlTemplate.Triggers>
       <Trigger Property="IsMouseOver" Value="True">
        <Setter TargetName="Bd" Property="Background" Value="#24466A"/>
        <Setter TargetName="Bd" Property="BorderBrush" Value="#E3BA72"/>
       </Trigger>
       <Trigger Property="IsPressed" Value="True">
        <Setter TargetName="Bd" Property="Background" Value="#102235"/>
       </Trigger>
      </ControlTemplate.Triggers>
     </ControlTemplate>
    </Setter.Value>
   </Setter>
  </Style>

  <Style x:Key="WindowChromeBtn" TargetType="Button">
   <Setter Property="Width" Value="42"/>
   <Setter Property="Height" Value="42"/>
   <Setter Property="FontFamily" Value="Segoe UI"/>
   <Setter Property="FontSize" Value="18"/>
   <Setter Property="Foreground" Value="#3E362E"/>
   <Setter Property="Cursor" Value="Hand"/>
   <Setter Property="Template">
    <Setter.Value>
     <ControlTemplate TargetType="Button">
      <Border x:Name="Bd" CornerRadius="21" Background="#CCFAF6EE" BorderBrush="#D6C6AE" BorderThickness="1">
       <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
      </Border>
      <ControlTemplate.Triggers>
       <Trigger Property="IsMouseOver" Value="True">
        <Setter TargetName="Bd" Property="Background" Value="#FFFDF9"/>
        <Setter TargetName="Bd" Property="BorderBrush" Value="#B68740"/>
       </Trigger>
      </ControlTemplate.Triggers>
     </ControlTemplate>
    </Setter.Value>
   </Setter>
  </Style>

  <Style x:Key="WindowCloseBtn" TargetType="Button" BasedOn="{StaticResource WindowChromeBtn}">
   <Setter Property="Template">
    <Setter.Value>
     <ControlTemplate TargetType="Button">
      <Border x:Name="Bd" CornerRadius="21" Background="#CCFAF6EE" BorderBrush="#D6C6AE" BorderThickness="1">
       <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
      </Border>
      <ControlTemplate.Triggers>
       <Trigger Property="IsMouseOver" Value="True">
        <Setter TargetName="Bd" Property="Background" Value="#C43B35"/>
        <Setter TargetName="Bd" Property="BorderBrush" Value="#A52E28"/>
        <Setter Property="Foreground" Value="#FFFFFF"/>
       </Trigger>
      </ControlTemplate.Triggers>
     </ControlTemplate>
    </Setter.Value>
   </Setter>
  </Style>
 </Window.Resources>

 <Viewbox Stretch="Uniform">
  <Grid Width="1584" Height="992" Background="#FAF6EE">
   <!-- Original watercolor artwork with breathing room from the window borders -->
   <Image x:Name="Artwork" Stretch="Uniform" Height="880" Margin="0,56,42,56" HorizontalAlignment="Right" VerticalAlignment="Center" RenderOptions.BitmapScalingMode="HighQuality"/>

   <!-- Subtle warm parchment scrim on the left so typography and controls sit cleanly over the canvas -->
   <Rectangle IsHitTestVisible="False">
    <Rectangle.Fill>
     <LinearGradientBrush StartPoint="0,0.5" EndPoint="0.62,0.5">
      <GradientStop Color="#F4FAF6EE" Offset="0.0"/>
      <GradientStop Color="#E6FAF6EE" Offset="0.58"/>
      <GradientStop Color="#99FAF6EE" Offset="0.80"/>
      <GradientStop Color="#00FAF6EE" Offset="1.0"/>
     </LinearGradientBrush>
    </Rectangle.Fill>
   </Rectangle>

   <!-- Subtle top-to-bottom warm vignette accent -->
   <Border BorderBrush="#CBB89C" BorderThickness="1" IsHitTestVisible="False"/>

   <!-- Draggable top bar -->
   <Border x:Name="DragBar" VerticalAlignment="Top" Height="74" Background="Transparent"/>

   <!-- Top-right window buttons -->
   <StackPanel Orientation="Horizontal" HorizontalAlignment="Right" VerticalAlignment="Top" Margin="0,20,24,0">
    <Button x:Name="Minimize" Content="&#x2013;" Style="{StaticResource WindowChromeBtn}" Margin="0,0,10,0" AutomationProperties.Name="Minimize"/>
    <Button x:Name="Close" Content="&#x2715;" Style="{StaticResource WindowCloseBtn}" AutomationProperties.Name="Close"/>
   </StackPanel>

   <!-- Left Hero Panel -->
   <Grid HorizontalAlignment="Left" Width="640" Margin="68,46,0,34">
    <Grid.RowDefinitions>
     <RowDefinition Height="*"/>
     <RowDefinition Height="Auto"/>
     <RowDefinition Height="Auto"/>
    </Grid.RowDefinitions>

    <!-- Brand + Action stack -->
    <StackPanel Grid.Row="0" VerticalAlignment="Center" HorizontalAlignment="Center" Width="500">
     <Grid Height="370" HorizontalAlignment="Center" Margin="0,0,0,10">
      <Image x:Name="Emblem" Height="370" Stretch="Uniform" HorizontalAlignment="Center" VerticalAlignment="Center" RenderOptions.BitmapScalingMode="HighQuality">
       <Image.Effect>
        <DropShadowEffect Color="#7A5B32" ShadowDepth="2" BlurRadius="16" Opacity="0.16"/>
       </Image.Effect>
      </Image>
      <StackPanel VerticalAlignment="Center" HorizontalAlignment="Center" Margin="0,42,0,0" IsHitTestVisible="False">
       <TextBlock Text="Project" FontFamily="Georgia" FontSize="48" FontWeight="Bold" Foreground="#1E2B38" HorizontalAlignment="Center" Margin="0,0,0,-6">
        <TextBlock.Effect>
         <DropShadowEffect Color="#FFFDF7" ShadowDepth="0" BlurRadius="12" Opacity="1"/>
        </TextBlock.Effect>
       </TextBlock>
       <TextBlock Text="Geo-Fortress" FontFamily="Georgia" FontSize="66" FontWeight="Bold" Foreground="#162638" HorizontalAlignment="Center">
        <TextBlock.Effect>
         <DropShadowEffect Color="#FFFDF7" ShadowDepth="0" BlurRadius="14" Opacity="1"/>
        </TextBlock.Effect>
       </TextBlock>
      </StackPanel>
     </Grid>

     <!-- Ornamental gold divider -->
     <Grid Width="310" Margin="0,2,0,10">
      <Rectangle Height="1.2" VerticalAlignment="Center">
       <Rectangle.Fill>
        <LinearGradientBrush StartPoint="0,0.5" EndPoint="1,0.5">
         <GradientStop Color="#00C49A55" Offset="0"/>
         <GradientStop Color="#C49A55" Offset="0.5"/>
         <GradientStop Color="#00C49A55" Offset="1"/>
        </LinearGradientBrush>
       </Rectangle.Fill>
      </Rectangle>
      <Polygon Points="0,6 6,0 12,6 6,12" Fill="#C49A55" HorizontalAlignment="Center" VerticalAlignment="Center"/>
     </Grid>

     <TextBlock Text="Shining Force EXA Recompiled" FontFamily="Georgia" FontSize="24" FontWeight="Bold" Foreground="#233344" HorizontalAlignment="Center" Margin="0,0,0,34"/>

     <!-- Action buttons -->
     <StackPanel Width="340" HorizontalAlignment="Center">
      <Button x:Name="Play" Content="Play" Style="{StaticResource PrimaryButton}" Margin="0,0,0,14" AutomationProperties.Name="Play"/>
      <Grid Margin="0,0,0,14">
       <Grid.ColumnDefinitions>
        <ColumnDefinition Width="*"/>
        <ColumnDefinition Width="12"/>
        <ColumnDefinition Width="*"/>
       </Grid.ColumnDefinitions>
       <Button x:Name="Settings" Grid.Column="0" Content="Settings" Style="{StaticResource SecondaryButton}" AutomationProperties.Name="Settings"/>
       <Button x:Name="Exit" Grid.Column="2" Content="Exit" Style="{StaticResource SecondaryButton}" AutomationProperties.Name="Exit"/>
      </Grid>
      <!-- Update available banner (shown when a newer GitHub release is detected) -->
      <Button x:Name="UpdateBanner" Visibility="Collapsed" Cursor="Hand" Margin="0,2,0,0" AutomationProperties.Name="Update Available">
       <Button.Template>
        <ControlTemplate TargetType="Button">
         <Border x:Name="Bd" CornerRadius="9" Background="#FFF6E2" BorderBrush="#C89B54" BorderThickness="1.25" Padding="14,9">
          <StackPanel Orientation="Horizontal" HorizontalAlignment="Center">
           <Ellipse Width="9" Height="9" Fill="#C89B54" VerticalAlignment="Center" Margin="0,0,9,0"/>
           <TextBlock x:Name="UpdateBannerText" Text="Update available" FontFamily="Segoe UI" FontSize="15" FontWeight="SemiBold" Foreground="#1B324A" VerticalAlignment="Center"/>
          </StackPanel>
         </Border>
         <ControlTemplate.Triggers>
          <Trigger Property="IsMouseOver" Value="True">
           <Setter TargetName="Bd" Property="Background" Value="#FFFDF5"/>
           <Setter TargetName="Bd" Property="BorderBrush" Value="#A87A32"/>
          </Trigger>
         </ControlTemplate.Triggers>
        </ControlTemplate>
       </Button.Template>
      </Button>
     </StackPanel>
    </StackPanel>

    <!-- Status pill + Repository & Update links (shared baseline alignment) -->
    <StackPanel Grid.Row="1" Margin="0,0,0,14">
     <Border HorizontalAlignment="Left" Background="#E6FAF5EC" BorderBrush="#D6C6AE" BorderThickness="1" CornerRadius="18" Padding="16,9" Margin="0,0,0,10">
      <StackPanel Orientation="Horizontal" VerticalAlignment="Center">
       <Ellipse x:Name="StatusDot" Width="11" Height="11" Fill="#BE3A34" VerticalAlignment="Center" Margin="0,1,10,0"/>
       <TextBlock FontFamily="Segoe UI" FontSize="15.5" VerticalAlignment="Center">
        <Run x:Name="StatusText" Text="Checking game files..." FontWeight="SemiBold" Foreground="#1E3347"/>
        <Run x:Name="ConfigSummary" Text="" Foreground="#7A6D5E"/>
       </TextBlock>
      </StackPanel>
     </Border>
     <TextBlock FontFamily="Segoe UI" FontSize="13.5" Margin="2,0,0,0" VerticalAlignment="Center">
      <Hyperlink x:Name="RepoLink" NavigateUri="https://github.com/coasterpop/Project-GeoFortress" Foreground="#1B4874" TextDecorations="None">GitHub: coasterpop/Project-GeoFortress</Hyperlink>
      <Run Text="  &#x2022;  " Foreground="#A59580"/>
      <Hyperlink x:Name="CheckUpdatesLink" Foreground="#8C6429" TextDecorations="None">Check for updates</Hyperlink>
      <Run x:Name="VersionLabel" Text="" Foreground="#8E8070"/>
     </TextBlock>
    </StackPanel>

    <!-- Exact Legal / Rights Footer preserved at bottom -->
    <TextBlock x:Name="LegalFooter" Grid.Row="2" xml:space="preserve" Width="640" FontFamily="Georgia" FontSize="11" LineHeight="15" Foreground="#877E73" TextWrapping="Wrap" IsHitTestVisible="False"><Italic>Project Geo-Fortress </Italic><Run Text="is a non-commercial fan project. The original game "/><Italic>Shining Force EXA</Italic><Run Text=" (&#169; 2007 SEGA) was developed by Neverland Co., Ltd. and published by SEGA. "/><Italic>Shining Force</Italic><Run Text=", all related characters, logos, and original assets are trademarks or registered trademarks of SEGA Corporation. This project is not affiliated with, endorsed, sponsored, or specifically approved by SEGA."/></TextBlock>
   </Grid>

   <!-- Settings Modal -->
   <Grid x:Name="SettingsPanel" Visibility="Collapsed" Background="#66101B28">
    <Border Width="880" Background="#FAF6EE" BorderBrush="#C8A979" BorderThickness="1.5" CornerRadius="14" Padding="38,32,38,30" VerticalAlignment="Center">
     <Border.Effect>
      <DropShadowEffect Color="#000000" ShadowDepth="8" BlurRadius="30" Opacity="0.32"/>
     </Border.Effect>
     <StackPanel>
      <Grid Margin="0,0,0,18">
       <StackPanel>
        <TextBlock Text="SETTINGS" FontFamily="Segoe UI" FontSize="13" FontWeight="SemiBold" Foreground="#9A7643"/>
        <TextBlock Text="Graphics, Audio &amp; Game Data" FontFamily="Palatino Linotype, Georgia" FontSize="32" FontWeight="Bold" Foreground="#142940"/>
       </StackPanel>
      </Grid>
      <Rectangle Height="1" Fill="#DFD3C0" Margin="0,0,0,18"/>
      <ScrollViewer MaxHeight="510" VerticalScrollBarVisibility="Auto" Margin="0,0,0,14">
       <Grid x:Name="OptionsGrid">
        <Grid.ColumnDefinitions>
         <ColumnDefinition Width="340"/>
         <ColumnDefinition Width="*"/>
        </Grid.ColumnDefinitions>
       </Grid>
      </ScrollViewer>
      <TextBlock x:Name="OptionsHint" FontSize="15.5" TextWrapping="Wrap" Foreground="#6E6254" Margin="0,0,0,12"/>
      <CheckBox x:Name="HidePlaying" Content="Hide launcher while playing" FontSize="17" Foreground="#1E3347" Margin="0,0,0,8"/>
      <TextBlock Text="In-game settings menu: R1 + SELECT (or F1)  &#x2022;  Performance overlay: F3" FontSize="15" Foreground="#7A6D5E" Margin="0,0,0,14"/>
      <Rectangle Height="1" Fill="#DFD3C0" Margin="0,0,0,16"/>
      <WrapPanel>
       <Button x:Name="InstallGame" Content="Install Image (.iso/.chd/.bin/.cue)" Style="{StaticResource ModalActionButton}"/>
       <Button x:Name="InstallFolder" Content="Install Folder" Style="{StaticResource ModalActionButton}"/>
       <Button x:Name="ImportSaves" Content="Import PS2 / PCSX2 Saves" Style="{StaticResource ModalActionButton}"/>
       <Button x:Name="Logs" Content="Open Logs" Style="{StaticResource ModalActionButton}"/>
       <Button x:Name="Saves" Content="Save Folder" Style="{StaticResource ModalActionButton}" Margin="0,0,0,8"/>
      </WrapPanel>
      <StackPanel Orientation="Horizontal" HorizontalAlignment="Right" Margin="0,18,0,0">
       <Button x:Name="CancelSettings" Content="Cancel" Style="{StaticResource ModalActionButton}" Height="44" MinWidth="110" Margin="0,0,12,0"/>
       <Button x:Name="SaveSettings" Content="Save" Style="{StaticResource ModalPrimaryButton}"/>
      </StackPanel>
     </StackPanel>
    </Border>
   </Grid>

   <!-- Install Source Picker Modal (shown when clicking Play before game data is installed) -->
   <Grid x:Name="InstallSourcePanel" Visibility="Collapsed" Background="#66101B28">
    <Border Width="640" Background="#FAF6EE" BorderBrush="#C8A979" BorderThickness="1.5" CornerRadius="14" Padding="38,32" VerticalAlignment="Center">
     <Border.Effect>
      <DropShadowEffect Color="#000000" ShadowDepth="8" BlurRadius="30" Opacity="0.32"/>
     </Border.Effect>
     <StackPanel>
      <TextBlock Text="GAME DATA REQUIRED" FontFamily="Segoe UI" FontSize="13" FontWeight="SemiBold" Foreground="#9A7643"/>
      <TextBlock Text="Install Shining Force EXA (NTSC-U)" FontFamily="Palatino Linotype, Georgia" FontSize="30" FontWeight="Bold" Foreground="#142940" Margin="0,2,0,12"/>
      <TextBlock Text="Choose your own USA (SLUS-21567) disc backup image or a folder containing the extracted disc files. Your original files are never modified." FontSize="16" TextWrapping="Wrap" Foreground="#5A4F44" LineHeight="23" Margin="0,0,0,24"/>
      <Button x:Name="PickDiscImage" Content="Select Disc Image  (.iso, .chd, .bin, .cue)" Style="{StaticResource PrimaryButton}" Height="56" FontSize="20" Margin="0,0,0,12"/>
      <Button x:Name="PickDiscFolder" Content="Select Extracted Game Folder" Style="{StaticResource SecondaryButton}" Height="52" FontSize="19" Margin="0,0,0,20"/>
      <Button x:Name="CancelInstallSource" Content="Cancel" Style="{StaticResource ModalActionButton}" HorizontalAlignment="Right" MinWidth="110" Margin="0"/>
     </StackPanel>
    </Border>
   </Grid>

   <!-- Import PS2 / PCSX2 Save Modal -->
   <Grid x:Name="ImportSavePanel" Visibility="Collapsed" Background="#66101B28">
    <Border Width="640" Background="#FAF6EE" BorderBrush="#C8A979" BorderThickness="1.5" CornerRadius="14" Padding="38,32" VerticalAlignment="Center">
     <Border.Effect>
      <DropShadowEffect Color="#000000" ShadowDepth="8" BlurRadius="30" Opacity="0.32"/>
     </Border.Effect>
     <StackPanel>
      <TextBlock Text="SAVE DATA IMPORT" FontFamily="Segoe UI" FontSize="13" FontWeight="SemiBold" Foreground="#9A7643"/>
      <TextBlock Text="Import PS2 / PCSX2 Saves" FontFamily="Palatino Linotype, Georgia" FontSize="30" FontWeight="Bold" Foreground="#142940" Margin="0,2,0,12"/>
      <TextBlock Text="Import Shining Force EXA (USA / SLUS-21567) saves from a PCSX2 memory card image (.ps2, .mcd), a uLaunchELF/GameFAQs archive (.psu), or a PCSX2 Folder Memory Card / save folder. Existing saves are backed up automatically before overwriting." FontSize="15.5" TextWrapping="Wrap" Foreground="#5A4F44" LineHeight="22" Margin="0,0,0,22"/>
      <Button x:Name="PickSaveFile" Content="Select Memory Card / Save File  (.ps2, .psu, .mcd)" Style="{StaticResource PrimaryButton}" Height="56" FontSize="19" Margin="0,0,0,12"/>
      <Button x:Name="PickSaveFolder" Content="Select PCSX2 / PS2 Save Folder" Style="{StaticResource SecondaryButton}" Height="52" FontSize="19" Margin="0,0,0,20"/>
      <Button x:Name="CancelImportSave" Content="Cancel" Style="{StaticResource ModalActionButton}" HorizontalAlignment="Right" MinWidth="110" Margin="0"/>
     </StackPanel>
    </Border>
   </Grid>

   <!-- Busy / Progress Modal -->
   <Grid x:Name="BusyPanel" Visibility="Collapsed" Background="#66101B28">
    <Border Width="580" Background="#FAF6EE" BorderBrush="#C8A979" BorderThickness="1.5" CornerRadius="14" Padding="38,34" VerticalAlignment="Center">
     <Border.Effect>
      <DropShadowEffect Color="#000000" ShadowDepth="8" BlurRadius="30" Opacity="0.32"/>
     </Border.Effect>
     <StackPanel>
      <TextBlock x:Name="SessionText" Text="Starting game..." FontFamily="Palatino Linotype, Georgia" FontSize="28" FontWeight="Bold" Foreground="#142940" TextWrapping="Wrap" Margin="0,0,0,18"/>
      <ProgressBar x:Name="InstallProgress" Minimum="0" Maximum="100" Height="14" Margin="0,0,0,16" Visibility="Collapsed" Foreground="#B98A42" Background="#E7DDD0"/>
      <TextBlock x:Name="ProgressHint" Text="Close the game window to return to the launcher." FontSize="17" TextWrapping="Wrap" Foreground="#6A5F52"/>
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
foreach ($name in 'Artwork','Emblem','Play','Settings','Exit','Minimize','Close','DragBar','SettingsPanel','OptionsGrid','OptionsHint','HidePlaying','Logs','Saves','InstallGame','InstallFolder','ImportSaves','CancelSettings','SaveSettings','InstallSourcePanel','PickDiscImage','PickDiscFolder','CancelInstallSource','ImportSavePanel','PickSaveFile','PickSaveFolder','CancelImportSave','BusyPanel','SessionText','ProgressHint','InstallProgress','StatusDot','StatusText','ConfigSummary','LegalFooter','UpdateBanner','RepoLink','CheckUpdatesLink','VersionLabel') {
    $controls[$name] = $window.FindName($name)
}
$script:optionControls = @{}
$row = 0
foreach ($spec in $script:optionSpecs) {
    [void]$controls.OptionsGrid.RowDefinitions.Add((New-Object Windows.Controls.RowDefinition))
    $label = New-Object Windows.Controls.TextBlock
    $label.Text = $spec.label
    $label.FontFamily = New-Object Windows.Media.FontFamily('Segoe UI')
    $label.FontSize = 18
    $label.Foreground = [Windows.Media.BrushConverter]::new().ConvertFromString('#1F3347')
    $label.VerticalAlignment = 'Center'
    $label.Margin = '0,6,14,8'
    [Windows.Controls.Grid]::SetRow($label, $row)
    [void]$controls.OptionsGrid.Children.Add($label)
    $combo = New-Object Windows.Controls.ComboBox
    $combo.FontFamily = New-Object Windows.Media.FontFamily('Segoe UI')
    $combo.FontSize = 17
    $combo.Padding = '10,6'
    $combo.Margin = '0,4,14,8'
    [Windows.Automation.AutomationProperties]::SetName($combo, $spec.label)
    foreach ($text in $spec.shown) { [void]$combo.Items.Add($text) }
    $idx = [Array]::IndexOf($spec.values, [string]$script:settings[$spec.key])
    $combo.SelectedIndex = if ($idx -ge 0) { $idx } else { 0 }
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
    $controls.OptionsHint.Text = if (!$native) { 'Resolution, AF, MSAA and anti-blur are available with Geo renderer.' }
        else { 'Resolution scales 3D targets; UI and text keep their native pixel grid.' }
}
$script:optionControls['PS2X_GS_BACKEND'].Add_SelectionChanged({ Update-OptionAvailability })
Update-OptionAvailability

function Load-FrozenBitmap([string]$path) {
    $bmp = New-Object Windows.Media.Imaging.BitmapImage
    $bmp.BeginInit()
    $bmp.CacheOption = [Windows.Media.Imaging.BitmapCacheOption]::OnLoad
    $bmp.UriSource = New-Object Uri($path)
    $bmp.EndInit()
    $bmp.Freeze()
    return $bmp
}
$artPath = Join-Path $PSScriptRoot 'assets\launcher-art-boar.png'
if (!(Test-Path -LiteralPath $artPath)) { $artPath = Join-Path $PSScriptRoot 'assets\launcher-layout.png' }
$controls.Artwork.Source = Load-FrozenBitmap $artPath
$emblemPath = Join-Path $PSScriptRoot 'assets\reference-emblem.png'
if (!(Test-Path -LiteralPath $emblemPath)) { $emblemPath = Join-Path $PSScriptRoot 'assets\clean-emblem.png' }
if (Test-Path -LiteralPath $emblemPath) { $controls.Emblem.Source = Load-FrozenBitmap $emblemPath }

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
    $controls.StatusDot.Fill = if ($readiness.ready) { '#5DA832' } else { '#C94038' }
    $controls.StatusText.Text = $readiness.message
    $rName = if ($script:settings['PS2X_GS_BACKEND'] -eq 'parallel') { 'paraLLEl-GS' } else { 'Geo renderer' }
    $fps = if ($script:settings['PS2X_60FPS'] -eq '0') { '30 FPS' } else { '60 FPS' }
    $controls.ConfigSummary.Text = "   $rName  •  $fps  •  $($script:settings['PS2X_ASPECT'])"
}
function Update-InstallProgress($state) {
    $percent = [Math]::Max(0,[Math]::Min(100,[int]$state.percent))
    $controls.InstallProgress.Visibility = 'Visible'
    $controls.InstallProgress.IsIndeterminate = $false
    $controls.InstallProgress.Value = $percent
    $controls.SessionText.Text = $state.message
    $controls.ProgressHint.Text = "Installing your disc data: $percent%"
    $controls.StatusDot.Fill = '#C89B54'
    $controls.StatusText.Text = "Installing game data: $percent%"
}
Update-ReadyStatus

function Start-InstallFromPath([string]$sourcePath) {
    $controls.SettingsPanel.Visibility = 'Collapsed'
    $controls.InstallSourcePanel.Visibility = 'Collapsed'
    $session = Join-Path $data ('install_' + (Get-Date -Format 'yyyyMMdd_HHmmss_fff') + '.json')
    $installer = Join-Path $PSScriptRoot 'install-game.ps1'
    $arguments = '-NoProfile -ExecutionPolicy Bypass -File "' + $installer + '" -DiscPath "' + $sourcePath + '" -StatusFile "' + $session + '"'
    try {
        $script:sessionProcess = Start-Process -FilePath "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -ArgumentList $arguments -WorkingDirectory $root -WindowStyle Hidden -PassThru
        $script:sessionFile = $session
        $script:lastState = ''
        $controls.Play.IsEnabled = $false
        $controls.Settings.IsEnabled = $false
        $controls.BusyPanel.Visibility = 'Visible'
        $controls.SessionText.Text = 'Checking your game files...'
        $controls.ProgressHint.Text = 'Installing data from your game backup. Source files will not be modified.'
        $controls.InstallProgress.Visibility = 'Visible'
        $controls.InstallProgress.IsIndeterminate = $true
        $controls.InstallProgress.Value = 0
        $controls.StatusDot.Fill = '#C89B54'
        $controls.StatusText.Text = 'Checking your game files...'
    } catch { Show-Error $_.Exception.Message }
}

function Install-GameImage {
    if ($script:sessionFile) { return }
    if (Test-GameInstalled) { [void][Windows.MessageBox]::Show($window,'Game data is already installed.','Project Geo-Fortress'); return }
    $dialog = New-Object Microsoft.Win32.OpenFileDialog
    $dialog.Title = 'Select a disc backup image (NTSC-U, SLUS-21567)'
    $dialog.Filter = 'All supported disc images (*.iso;*.chd;*.bin;*.cue;*.img)|*.iso;*.chd;*.bin;*.cue;*.img|ISO image (*.iso)|*.iso|Compressed DVD (*.chd)|*.chd|BIN/CUE image (*.bin;*.cue)|*.bin;*.cue|All files (*.*)|*.*'
    if (!$dialog.ShowDialog($window)) { return }
    Start-InstallFromPath $dialog.FileName
}

function Install-GameFolder {
    if ($script:sessionFile) { return }
    if (Test-GameInstalled) { [void][Windows.MessageBox]::Show($window,'Game data is already installed.','Project Geo-Fortress'); return }
    $dialog = New-Object System.Windows.Forms.FolderBrowserDialog
    $dialog.Description = 'Select the folder containing extracted Shining Force EXA (SLUS-21567) disc files (SLUS_215.67, SYSTEM.CNF, etc.)'
    $dialog.ShowNewFolderButton = $false
    if ($dialog.ShowDialog() -ne [System.Windows.Forms.DialogResult]::OK) { return }
    Start-InstallFromPath $dialog.SelectedPath
}

function Start-Game {
    if ($script:sessionFile) { return }
    if ($script:portable -and !(Test-GameInstalled)) {
        $controls.InstallSourcePanel.Visibility = 'Visible'
        return
    }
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
$controls.InstallGame.Add_Click({ Install-GameImage })
$controls.InstallFolder.Add_Click({ Install-GameFolder })
$controls.PickDiscImage.Add_Click({ Install-GameImage })
$controls.PickDiscFolder.Add_Click({ Install-GameFolder })
$controls.CancelInstallSource.Add_Click({ $controls.InstallSourcePanel.Visibility = 'Collapsed' })
$controls.Settings.Add_Click({
    foreach ($entry in (Read-RunnerSettings).GetEnumerator()) {
        $spec = $script:optionSpecs | Where-Object key -eq $entry.Key | Select-Object -First 1
        if ($spec -and $spec.values -contains $entry.Value) { $script:settings[$entry.Key] = $entry.Value }
    }
    foreach ($spec in $script:optionSpecs) {
        $idx = [Array]::IndexOf($spec.values, [string]$script:settings[$spec.key])
        $script:optionControls[$spec.key].SelectedIndex = if ($idx -ge 0) { $idx } else { 0 }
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
        $script:settings.hideWhilePlaying = [bool]$controls.HidePlaying.IsChecked
        Save-Preferences
        Update-ReadyStatus
        $controls.SettingsPanel.Visibility = 'Collapsed'
        [void]$controls.Settings.Focus()
    } catch { Show-Error $_.Exception.Message }
})
$controls.CancelSettings.Add_Click({ $controls.SettingsPanel.Visibility = 'Collapsed'; [void]$controls.Settings.Focus() })
$controls.Logs.Add_Click({ Start-Process explorer.exe -ArgumentList ('"' + $data + '"') })
function Get-SaveCardRoot {
    $cards = $env:PS2X_MC_ROOT
    if ($script:portable) { $cards = Join-Path $root 'saves' }
    if (!$cards) {
        $cards = Join-Path $root 'generated\mc_blockers_reference'
        if (!(Test-Path (Join-Path $cards 'mc0'))) { $cards = Join-Path $root 'generated\mc_blockers' }
    }
    return $cards
}

function Import-Ps2SavesFromPath([string]$sourcePath) {
    $controls.ImportSavePanel.Visibility = 'Collapsed'
    if (Get-Process -Name ps2EntryRunner -ErrorAction SilentlyContinue) {
        Show-Error 'Close the game before importing save data.'
        return
    }
    try {
        $found = [Ps2SaveImporter]::InspectSource($sourcePath)
        if (!$found -or $found.Count -eq 0) {
            [void][Windows.MessageBox]::Show($window, "No Shining Force EXA (USA / SLUS-21567) saves were found in the selected source.", 'Import PS2 / PCSX2 Saves', 'OK', 'Information')
            return
        }
        $mc0Dir = Join-Path (Get-SaveCardRoot) 'mc0'
        $conflicts = @($found | Where-Object { Test-Path -LiteralPath (Join-Path $mc0Dir $_) })
        if ($conflicts.Count -gt 0) {
            $conflictList = ($conflicts | Sort-Object) -join ', '
            $confirm = [Windows.MessageBox]::Show($window, "The following save(s) already exist in your memory card and will be replaced (an automatic backup will be created first):`r`n`r`n$conflictList`r`n`r`nContinue with import?", 'Overwrite Existing Saves?', 'YesNo', 'Question')
            if ($confirm -ne 'Yes') { return }
        }
        $res = [Ps2SaveImporter]::Import($sourcePath, $mc0Dir, $true)
        $list = ($res.ImportedSaves -join "`r`n  - ")
        $msg = "Imported $($res.ImportedSaves.Count) save(s) into:`r`n$($res.TargetDirectory)`r`n`r`n  - $list"
        if ($res.BackupDirectory) {
            $msg += "`r`n`r`nPrevious saves were backed up to:`r`n$($res.BackupDirectory)"
        }
        [void][Windows.MessageBox]::Show($window, $msg, 'Import Complete — Project Geo-Fortress', 'OK', 'Information')
    } catch {
        Show-Error $_.Exception.Message
    }
}

$controls.ImportSaves.Add_Click({
    if ($script:sessionFile) { return }
    $controls.SettingsPanel.Visibility = 'Collapsed'
    $controls.ImportSavePanel.Visibility = 'Visible'
})
$controls.CancelImportSave.Add_Click({
    $controls.ImportSavePanel.Visibility = 'Collapsed'
    $controls.SettingsPanel.Visibility = 'Visible'
})
$controls.PickSaveFile.Add_Click({
    $dialog = New-Object Microsoft.Win32.OpenFileDialog
    $dialog.Title = 'Select a PS2 / PCSX2 Memory Card or Save File (SLUS-21567)'
    $dialog.Filter = 'All supported PS2 saves (*.ps2;*.psu;*.mcd;*.bin)|*.ps2;*.psu;*.mcd;*.bin|PCSX2 Memory Card (*.ps2;*.mcd)|*.ps2;*.mcd|PS2 Save Archive (*.psu)|*.psu|All files (*.*)|*.*'
    if (!$dialog.ShowDialog($window)) { return }
    Import-Ps2SavesFromPath $dialog.FileName
})
$controls.PickSaveFolder.Add_Click({
    $dialog = New-Object System.Windows.Forms.FolderBrowserDialog
    $dialog.Description = 'Select a PCSX2 Folder Memory Card (e.g. Mcd001.ps2) or a BASLUS-21567-* save folder'
    $dialog.ShowNewFolderButton = $false
    if ($dialog.ShowDialog() -ne [System.Windows.Forms.DialogResult]::OK) { return }
    Import-Ps2SavesFromPath $dialog.SelectedPath
})
$controls.Saves.Add_Click({
    $cards = Get-SaveCardRoot
    if (Test-Path -LiteralPath $cards) { Start-Process explorer.exe -ArgumentList ('"' + $cards + '"') }
    else { Show-Error 'The save folder has not been created yet.' }
})
$controls.Minimize.Add_Click({ $window.WindowState = 'Minimized' })
$controls.Close.Add_Click({ $window.Close() })
$controls.Exit.Add_Click({ $window.Close() })
$controls.DragBar.Add_MouseLeftButtonDown({ if ($_.ButtonState -eq 'Pressed') { $window.DragMove() } })

# Repository link & GitHub release update check
$script:repoUrl = 'https://github.com/coasterpop/Project-GeoFortress'
$script:releasesApiUrl = 'https://api.github.com/repos/coasterpop/Project-GeoFortress/releases/latest'
$script:localVersion = '0.7.1 Beta'
$script:localCommit = ''
$releaseManifestPath = Join-Path $root 'release.json'
if (Test-Path -LiteralPath $releaseManifestPath) {
    try {
        $rel = Get-Content -LiteralPath $releaseManifestPath -Raw | ConvertFrom-Json
        if ($rel.version) { $script:localVersion = [string]$rel.version }
        if ($rel.commit) { $script:localCommit = [string]$rel.commit }
        if ($rel.repository) { $script:repoUrl = [string]$rel.repository }
    } catch {}
}
if ($script:localVersion) {
    $controls.VersionLabel.Text = "  •  v$($script:localVersion.TrimStart('v','V'))"
} elseif ($script:localCommit) {
    $controls.VersionLabel.Text = "  •  $($script:localCommit)"
}
$script:latestRelease = $null
$script:updateJob = $null
$script:updateManual = $false

function Compare-ReleaseTag([string]$localTag, [string]$remoteTag) {
    if (!$remoteTag) { return $false }
    $a = $localTag.Trim().TrimStart('v','V')
    $b = $remoteTag.Trim().TrimStart('v','V')
    if (!$a) { return $true }
    if ($a -eq $b) { return $false }
    try {
        $va = [Version]($a -replace '[^0-9.].*$','')
        $vb = [Version]($b -replace '[^0-9.].*$','')
        if ($vb -ne $va) { return $vb -gt $va }
        $aPre = $a -match '(?i)(alpha|beta|rc|pre)'
        $bPre = $b -match '(?i)(alpha|beta|rc|pre)'
        return ($aPre -and !$bPre)
    } catch {
        return $a -ne $b
    }
}

function Show-UpdatePrompt {
    if (!$script:latestRelease) { return }
    $tag = [string]$script:latestRelease.tag
    $url = if ($script:latestRelease.url) { [string]$script:latestRelease.url } else { "$($script:repoUrl)/releases/latest" }
    $body = [string]$script:latestRelease.notes
    if ($body.Length -gt 320) { $body = $body.Substring(0, 320).Trim() + '...' }
    $msg = "A new release of Project GeoFortress is available: $tag"
    if ($script:localVersion) { $msg += " (installed: $($script:localVersion))" }
    if ($body) { $msg += "`r`n`r`n$body" }
    $msg += "`r`n`r`nOpen the GitHub release page to download the update?"
    $res = [Windows.MessageBox]::Show($window, $msg, 'Update Available — Project Geo-Fortress', 'YesNo', 'Information')
    if ($res -eq 'Yes') { Start-Process $url }
}

function Start-UpdateCheck([bool]$manual = $false) {
    if ($script:updateJob) { return }
    $script:updateManual = $manual
    if ($manual) { $controls.CheckUpdatesLink.Inlines.Clear(); $controls.CheckUpdatesLink.Inlines.Add('Checking...') }
    $ps = [PowerShell]::Create()
    [void]$ps.AddScript({
        param($apiUrl)
        try {
            [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
            $req = [Net.HttpWebRequest]::Create($apiUrl)
            $req.Method = 'GET'
            $req.UserAgent = 'ProjectGeoFortress-Launcher'
            $req.Accept = 'application/vnd.github+json'
            $req.Timeout = 6000
            $req.ReadWriteTimeout = 6000
            $resp = $req.GetResponse()
            try {
                $sr = New-Object IO.StreamReader($resp.GetResponseStream())
                $json = $sr.ReadToEnd() | ConvertFrom-Json
                return @{ ok=$true; status=200; tag=[string]$json.tag_name; name=[string]$json.name; url=[string]$json.html_url; notes=[string]$json.body }
            } finally { $resp.Close() }
        } catch [Net.WebException] {
            $code = 0
            if ($_.Exception.Response) { try { $code = [int]$_.Exception.Response.StatusCode } catch {} }
            return @{ ok=$false; status=$code; error=$_.Exception.Message }
        } catch {
            return @{ ok=$false; status=0; error=$_.Exception.Message }
        }
    }).AddArgument($script:releasesApiUrl)
    $script:updateJob = @{ ps=$ps; async=$ps.BeginInvoke() }
}

function Poll-UpdateCheck {
    if (!$script:updateJob -or !$script:updateJob.async.IsCompleted) { return }
    $job = $script:updateJob
    $script:updateJob = $null
    $manual = $script:updateManual
    $script:updateManual = $false
    $controls.CheckUpdatesLink.Inlines.Clear()
    $controls.CheckUpdatesLink.Inlines.Add('Check for updates')
    $result = $null
    try { $result = $job.ps.EndInvoke($job.async) | Select-Object -First 1 } catch {} finally { $job.ps.Dispose() }
    if (!$result -or !$result.ok) {
        if ($manual) {
            if ($result -and $result.status -eq 404) {
                [void][Windows.MessageBox]::Show($window, "No published GitHub releases were found yet.`r`n`r`nRepository: $($script:repoUrl)", 'Project Geo-Fortress', 'OK', 'Information')
            } else {
                [void][Windows.MessageBox]::Show($window, "Could not reach GitHub to check for updates. Check your internet connection or visit:`r`n$($script:repoUrl)/releases", 'Project Geo-Fortress', 'OK', 'Warning')
            }
        }
        return
    }
    $isNewer = Compare-ReleaseTag $script:localVersion $result.tag
    if ($isNewer) {
        $script:latestRelease = $result
        $controls.UpdateBanner.Visibility = 'Visible'
        $controls.UpdateBanner.ApplyTemplate()
        $tb = $controls.UpdateBanner.Template.FindName('UpdateBannerText', $controls.UpdateBanner)
        if ($tb) { $tb.Text = "Update available: $($result.tag)  •  Click to download" }
        if ($manual) { Show-UpdatePrompt }
    } elseif ($manual) {
        [void][Windows.MessageBox]::Show($window, "You are up to date ($($result.tag)).", 'Project Geo-Fortress', 'OK', 'Information')
    }
}

$controls.RepoLink.Add_RequestNavigate({
    Start-Process $script:repoUrl
    $_.Handled = $true
})
$controls.CheckUpdatesLink.Add_Click({ Start-UpdateCheck $true })
$controls.UpdateBanner.Add_Click({ Show-UpdatePrompt })
$window.Add_KeyDown({
    if ($_.Key -eq 'Escape') {
        if ($controls.SettingsPanel.Visibility -eq 'Visible') { $controls.SettingsPanel.Visibility = 'Collapsed' }
        if ($controls.InstallSourcePanel.Visibility -eq 'Visible') { $controls.InstallSourcePanel.Visibility = 'Collapsed' }
        if ($controls.ImportSavePanel.Visibility -eq 'Visible') { $controls.ImportSavePanel.Visibility = 'Collapsed' }
    }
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
        $controls.StatusDot.Fill = '#5DA832'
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
        if ($state.state -eq 'error') { $controls.StatusDot.Fill = '#C94038'; $controls.StatusText.Text = 'Installation or launch failed' }
        if ($state.state -eq 'error') { Show-Error $state.message }
        elseif ($state.kind -eq 'install') { [void][Windows.MessageBox]::Show($window,$state.message,'Project Geo-Fortress') }
        elseif ($null -ne $state.exitCode -and $state.exitCode -ne 0) { Show-Error "The game exited with code $($state.exitCode). See the latest run_manual log." }
    }
}
$timer.Add_Tick({ Poll-Session; Poll-UpdateCheck })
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
        $window.Add_ContentRendered({ Start-UpdateCheck $false })
        # ShowDialog returns on Hide; keep a dispatcher alive so we can return after gameplay.
        $window.Show()
        [Windows.Threading.Dispatcher]::Run()
    }
} finally {
    $timer.Stop()
    if ($uiLocked) { $uiMutex.ReleaseMutex() }
    $uiMutex.Dispose()
}
