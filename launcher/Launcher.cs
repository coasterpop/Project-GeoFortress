using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;
using System.Windows.Threading;
using System.Xml;

[assembly: AssemblyTitle("Project Geo-Fortress")]
[assembly: AssemblyProduct("Project Geo-Fortress")]
[assembly: AssemblyDescription("Native Windows launcher for Project Geo-Fortress (Shining Force EXA Recompiled)")]
[assembly: AssemblyCompany("Project Geo-Fortress")]
[assembly: AssemblyCopyright("Copyright (c) 2026 Project Geo-Fortress")]
[assembly: ComVisible(false)]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]
[assembly: AssemblyVersion("0.8.1.1")]
[assembly: AssemblyFileVersion("0.8.1.1")]

namespace GeoFortress
{
    internal static class NativeMethods
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern int SetCurrentProcessExplicitAppUserModelID(string appID);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr LoadImage(IntPtr instance, string name, uint type, int width, int height, uint flags);

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr icon);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern uint GetShortPathNameW(string longPath, StringBuilder shortPath, uint bufferLength);

        [DllImport("kernel32.dll")]
        public static extern bool IsProcessorFeaturePresent(int processorFeature);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr LoadLibraryW(string lpLibFileName);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool FreeLibrary(IntPtr hModule);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        public struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        public static string ToShortPathIfNonAscii(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            bool ascii = true;
            for (int i = 0; i < path.Length; i++)
            {
                if (path[i] > 127) { ascii = false; break; }
            }
            if (ascii) return path;
            var sb = new StringBuilder(1024);
            uint len = GetShortPathNameW(path, sb, (uint)sb.Capacity);
            return len > 0 && len < sb.Capacity ? sb.ToString() : path;
        }
    }

    internal sealed class OptionSpec
    {
        public string Tab;     // Display, Graphics, RtUpscaling, AudioQol, Debug
        public string Section; // Optional visual section title before this row
        public string Key;
        public string Label;
        public string Description;
        public string[] Values;
        public string[] Shown;
        public string Default;
        public bool NativeOnly;
        public bool VirtualKey;
    }

    internal sealed class ReleaseInfo
    {
        public bool Ok;
        public int Status;
        public string Tag = "";
        public string Name = "";
        public string Url = "";
        public string Notes = "";
        public string Error = "";
    }

    internal sealed class LauncherApp
    {
        private const string ExpectedElfSha256 = "82E4A390A0865699DB094BE1518BDB5B70994BA3E8C9D001C5CD626BFF3AFEE3";
        private const string ExpectedJpElfSha256 = "BC5EE157FA4E61E34895652EC623754EC2BF5787B28B30AC8E060F2257882548";
        private const string ReleasesApiUrl = "https://api.github.com/repos/coasterpop/Project-GeoFortress/releases/latest";

        private static readonly OptionSpec[] OptionSpecs = new[]
        {
            // Display
            new OptionSpec { Tab="Display", Section="OUTPUT & WINDOW", Key="PS2X_GS_BACKEND", Label="Renderer", Description="Native Vulkan Geo renderer or software-accurate paraLLEl-GS.", Values=new[]{"engine","parallel"}, Shown=new[]{"Geo renderer","paraLLEl-GS"}, Default="engine" },
            new OptionSpec { Tab="Display", Key="windowMode", Label="Display mode", Description="Borderless fullscreen or resizable desktop window.", Values=new[]{"windowed","borderless"}, Shown=new[]{"Windowed","Fullscreen"}, Default="borderless" },
            new OptionSpec { Tab="Display", Key="PS2X_ASPECT", Label="Aspect ratio", Description="Native widescreen & ultrawide camera expansion (no stretching).", Values=new[]{"4:3","16:10","16:9","21:9","32:9"}, Shown=new[]{"4:3","16:10","16:9","21:9 (Ultrawide)","32:9 (Super Ultrawide)"}, Default="16:9" },
            new OptionSpec { Tab="Display", Key="PS2X_PRESENT_FILTER", Label="Output filter", Description="Nearest-neighbor (sharp) or area-filtered (smooth) window scaling.", Values=new[]{"0","1"}, Shown=new[]{"Sharp","Smooth"}, Default="1" },
            new OptionSpec { Tab="Display", Section="FRAME PACING", Key="PS2X_UNIFIED_FPS", Label="Frame rate", Description="30 FPS original, native 60 FPS, or >60 FPS 3D interpolation (Geo renderer).", Values=new[]{"30","60","120","144","240","auto"}, Shown=new[]{"30 FPS","60 FPS","120 FPS","144 FPS","240 FPS","Match Hz"}, Default="60", VirtualKey=true },
            new OptionSpec { Tab="Display", Key="PS2X_PRESENT_PACING", Label="VSync", Description="FIFO sync, low-latency Mailbox (no tearing), or Off (timer / VRR).", Values=new[]{"vsync","mailbox","0"}, Shown=new[]{"On","Mailbox (fast)","Off (timer / VRR)"}, Default="mailbox" },
            new OptionSpec { Tab="Display", Key="PS2X_DYNAMIC_FPS", Label="Dynamic FPS", Description="Decouples 60 Hz game logic from GPU frame rate to prevent slow-motion below 60 FPS.", Values=new[]{"0","1"}, Shown=new[]{"Off","On"}, Default="0", NativeOnly=true },

            // Graphics
            new OptionSpec { Tab="Graphics", Section="RESOLUTION & AA", Key="PS2X_GSN_SCALE", Label="Internal resolution", Description="3D render target scale multiplier (Geo renderer).", Values=new[]{"1","2","3","4","5","6","7","8","9","10"}, Shown=new[]{"1x (~480p)","2x (~720p)","3x (~1080p)","4x (~1440p)","5x (~4K)","6x (~4K+)","7x (~5K)","8x (~6K)","9x (~7K)","10x (~8K)"}, Default="1", NativeOnly=true },
            new OptionSpec { Tab="Graphics", Key="PS2X_GSN_MSAA", Label="MSAA", Description="Hardware multisampling (available up to 4x resolution when RT/Upscaler/FG are off).", Values=new[]{"1","2","4","8"}, Shown=new[]{"Off","2x","4x","8x"}, Default="1", NativeOnly=true },
            new OptionSpec { Tab="Graphics", Key="PS2X_POST_AA", Label="Post-process AA", Description="Post-process edge anti-aliasing pass.", Values=new[]{"off","fxaa","smaa"}, Shown=new[]{"Off","FXAA","SMAA"}, Default="off" },
            new OptionSpec { Tab="Graphics", Section="TEXTURES & ART STYLE", Key="PS2X_GSN_ANISO", Label="Anisotropic filtering", Description="Improves 3D texture sharpness at oblique angles.", Values=new[]{"1","4","8","16"}, Shown=new[]{"Off","4x","8x","16x"}, Default="1", NativeOnly=true },
            new OptionSpec { Tab="Graphics", Key="PS2X_OUTLINES", Label="Model outlines", Description="Black cel-shading contour around characters and 3D objects.", Values=new[]{"0","thin","1"}, Shown=new[]{"Off","Thin (HD)","Original (PS2)"}, Default="1" },
            new OptionSpec { Tab="Graphics", Key="PS2X_GSN_SPRITE_FILTER", Label="Sprite filtering", Description="Sharp unfiltered (Off) or bilinear (On) for portraits, HUD & 2D sprites.", Values=new[]{"0","1"}, Shown=new[]{"Off (Sharp)","On (Bilinear)"}, Default="0", NativeOnly=true },
            new OptionSpec { Tab="Graphics", Key="PS2X_NATIVE_BLUR", Label="Dialog & DoF blur", Description="Matches native 1x blur softness for dialog backgrounds and depth-of-field at high resolutions.", Values=new[]{"0","1"}, Shown=new[]{"Off","On"}, Default="1", NativeOnly=true },
            new OptionSpec { Tab="Graphics", Key="PS2X_ANTI_BLUR", Label="PS2 anti-blur", Description="Removes PS2 interlace / half-pixel anti-flicker softening.", Values=new[]{"0","1"}, Shown=new[]{"Off","On"}, Default="1" },
            new OptionSpec { Tab="Graphics", Section="WORLD & VISIBILITY", Key="PS2X_DRAW_DISTANCE", Label="Draw distance", Description="Extends character & object visibility without changing AI or aggro.", Values=new[]{"1","1.5","2","3"}, Shown=new[]{"1x (PS2)","1.5x","2x","3x"}, Default="1" },
            new OptionSpec { Tab="Graphics", Key="PS2X_DISTANCE_CULLING", Label="Distance culling", Description="Adjusts how far and how strongly distant scenery fades into background haze.", Values=new[]{"original","match","light","off"}, Shown=new[]{"Original (PS2)","Match draw dist.","Light","Off"}, Default="original" },

            // RT & Upscaling
            new OptionSpec { Tab="RtUpscaling", Section="RAY TRACING", Key="PS2X_PT_MODE", Label="Geo RT", Description="Real-time hardware ray-traced soft shadows, reflections & GI (requires RT GPU).", Values=new[]{"0","2"}, Shown=new[]{"Off","On"}, Default="0", NativeOnly=true },
            new OptionSpec { Tab="RtUpscaling", Key="PS2X_PT_DENOISER", Label="RT denoiser", Description="Cross-vendor ReBLUR, NVIDIA DLSS Ray Reconstruction, or fast SVGF.", Values=new[]{"reblur","dlss_rr","svgf"}, Shown=new[]{"ReBLUR (Cross-Vendor)","NVIDIA DLSS RR (4/4.5)","SVGF (Fast)"}, Default="reblur", NativeOnly=true },
            new OptionSpec { Tab="RtUpscaling", Key="PS2X_DLSS_RR_PRESET", Label="DLSS RR preset", Description="Ray Reconstruction Transformer preset: D / E (DLSS 4.0) or F (DLSS 4.5).", Values=new[]{"auto","d","e","f"}, Shown=new[]{"Auto (DLSS 4.5 F)","Preset D (DLSS 4 RR)","Preset E (DLSS 4 RR)","Preset F (DLSS 4.5 RR)"}, Default="auto", NativeOnly=true },
            new OptionSpec { Tab="RtUpscaling", Section="TEMPORAL UPSCALING & FG", Key="PS2X_UPSCALER", Label="Upscaler", Description="Temporal upscaling for Geo renderer & Geo RT: AMD FSR 3.1/4 or NVIDIA DLSS 3/4/4.5.", Values=new[]{"off","fsr","dlss"}, Shown=new[]{"Off","AMD FSR 3.1/4","NVIDIA DLSS 3/4/4.5"}, Default="off", NativeOnly=true },
            new OptionSpec { Tab="RtUpscaling", Key="PS2X_UPSCALER_QUALITY", Label="Upscaler quality", Description="Internal render scale for FSR / DLSS (from Native AA / DLAA to Ultra Performance).", Values=new[]{"native","quality","balanced","performance","ultra_performance"}, Shown=new[]{"Native AA / DLAA (1.0x)","Quality (0.67x)","Balanced (0.58x)","Performance (0.50x)","Ultra Performance (0.33x)"}, Default="quality", NativeOnly=true },
            new OptionSpec { Tab="RtUpscaling", Key="PS2X_DLSS_PRESET", Label="DLSS SR preset", Description="DLSS Transformer (K/L/M/J) or fast DLSS 3 CNN (E/F, recommended for RTX 20/30).", Values=new[]{"auto","k","l","m","j","e","f"}, Shown=new[]{"Auto (DLSS 4.5)","Preset K (DLSS 4)","Preset L (DLSS 4.5)","Preset M (DLSS 4.5)","Preset J (DLSS 4)","Preset E (DLSS 3 CNN)","Preset F (DLSS 3 CNN)"}, Default="auto", NativeOnly=true },
            new OptionSpec { Tab="RtUpscaling", Key="PS2X_FRAME_GEN", Label="Frame generation", Description="NVIDIA DLSS Frame Generation (2x on RTX 40+, MFG 3x/4x on RTX 50+).", Values=new[]{"off","dlss_fg","dlss_mfg_3x","dlss_mfg_4x"}, Shown=new[]{"Off","DLSS FG (2x)","DLSS MFG (3x)","DLSS MFG (4x)"}, Default="off", NativeOnly=true },

            // Audio & QoL
            new OptionSpec { Tab="AudioQol", Section="AUDIO", Key="PS2X_AUDIO_VOLUME", Label="Master volume", Description="Overall game audio output volume (0% to 100%).", Values=new[]{"0","10","20","30","40","50","60","70","80","90","100"}, Shown=new[]{"0%","10%","20%","30%","40%","50%","60%","70%","80%","90%","100%"}, Default="100" },
            new OptionSpec { Tab="AudioQol", Key="PS2X_AUDIO_MUTE", Label="Mute audio (M)", Description="Mute all game audio output (in-game shortcut: M).", Values=new[]{"0","1"}, Shown=new[]{"Off","On"}, Default="0" },
            new OptionSpec { Tab="AudioQol", Key="PS2X_AUDIO_INTERP", Label="Audio interpolation", Description="SPU2 voice resampling filter: PS2 Gaussian, Cubic Hermite, or 8-tap Windowed Sinc.", Values=new[]{"gaussian","cubic","sinc"}, Shown=new[]{"Gaussian (PS2)","Cubic","Sinc (8-tap)"}, Default="sinc" },
            new OptionSpec { Tab="AudioQol", Section="INTERFACE & LANGUAGE", Key="PS2X_LANG", Label="Language", Description="Interface language for the launcher and in-game menu (Auto detects OS language).", Values=LauncherI18n.LangCodes, Shown=LauncherI18n.LangDisplayNames, Default="auto" },
            new OptionSpec { Tab="AudioQol", Key="PS2X_SHOW_FPS", Label="Performance overlay (F3)", Description="On-screen FPS, frame time and hardware telemetry mode (hotkey: F3).", Values=new[]{"0","1","bar","2"}, Shown=new[]{"Off","Compact","Top Bar","Detailed"}, Default="1" },
            new OptionSpec { Tab="AudioQol", Key="PS2X_PAD_PROMPTS", Label="Button prompts", Description="Gamepad icon style in menu hints (Auto detects PlayStation vs Xbox/Steam Deck).", Values=new[]{"auto","ps","xbox"}, Shown=new[]{"Auto (Detect)","PlayStation (X/O)","Xbox / Deck (A/B)"}, Default="auto" },
            new OptionSpec { Tab="AudioQol", Key="PS2X_HIDE_HUD", Label="Hide gameplay HUD (F2)", Description="Hide gameplay HUD while keeping dialogs and menus visible (hotkey: F2).", Values=new[]{"0","1"}, Shown=new[]{"Off","On"}, Default="0" },
            new OptionSpec { Tab="AudioQol", Key="PS2X_SKIP_INTRO", Label="Skip intro", Description="Automatically skip boot logos, opening movie, or both on startup.", Values=new[]{"off","logos","movie","all"}, Shown=new[]{"Off","Logos only","Intro movie only","Logos & intro"}, Default="off" },
            new OptionSpec { Tab="AudioQol", Key="PS2X_STATE_LOAD", Label="Auto-load savestate", Description="Load a savestate slot immediately on game boot.", Values=new[]{"","1","2","3","4","5","6","7","8","9"}, Shown=new[]{"Off","Slot 1","Slot 2","Slot 3","Slot 4","Slot 5","Slot 6","Slot 7","Slot 8","Slot 9"}, Default="" },

            // Debug (inside collapsible Advanced section of Data & Saves)
            new OptionSpec { Tab="Debug", Key="PS2X_EE_CYCLE_SCALE", Label="EE cycle scale", Description="CPU timing throttle: 0 = unlimited host speed, 1 = native EE.", Values=new[]{"0","1"}, Shown=new[]{"0 - Unlimited","1 - Native EE"}, Default="0" },
            new OptionSpec { Tab="Debug", Key="PS2X_FORCE_POINT", Label="Force point sampling", Description="Force nearest-neighbor sampling on all textures including 3D.", Values=new[]{"0","1"}, Shown=new[]{"Off","On"}, Default="0" },
            new OptionSpec { Tab="Debug", Key="PS2X_DRAWSTATS", Label="Draw statistics", Description="Log per-frame draw call statistics to stderr.", Values=new[]{"0","1"}, Shown=new[]{"Off","On"}, Default="0" },
            new OptionSpec { Tab="Debug", Key="PS2X_DIALOG_TRACE", Label="Dialog trace", Description="Log 60 FPS dialog & camera script trace to stderr.", Values=new[]{"0","1"}, Shown=new[]{"Off","On"}, Default="0" },
        };

        private readonly string _root;
        private readonly string _launcherDir;
        private readonly string _assetsDir;
        private readonly string _dataDir;
        private readonly string _settingsJsonPath;
        private readonly bool _portable;
        private readonly bool _underRecompLauncher;
        private readonly string _recompDataDir;
        private readonly string _externalSettingsFile;
        private readonly string _runnerSource;
        private readonly string _runnerDirectory;
        private readonly string _runnerCopy;
        private readonly string _runtimeSettingsFile;

        private readonly Dictionary<string, string> _settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private bool _hideWhilePlaying = true;
        private string _debugEnvText = "";
        private string _selectedRegion = "auto";
        private string _repoUrl = "https://github.com/coasterpop/Project-GeoFortress";
        private string _localVersion = "0.8.1.1 Beta";
        private string _localCommit = "";

        private Window _window;
        private Grid _rootGrid;
        private IntPtr _shellSmallIcon = IntPtr.Zero;
        private IntPtr _shellLargeIcon = IntPtr.Zero;
        private readonly Dictionary<string, ComboBox> _optionControls = new Dictionary<string, ComboBox>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, CheckBox> _optionToggles = new Dictionary<string, CheckBox>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, TextBlock> _optionToggleLabels = new Dictionary<string, TextBlock>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, TextBlock> _optionLabelBlocks = new Dictionary<string, TextBlock>(StringComparer.OrdinalIgnoreCase);
        private readonly List<Tuple<TextBlock, string>> _i18nBlocks = new List<Tuple<TextBlock, string>>();
        private TextBlock _hidePlayingLabel;

        private Button _play, _settingsBtn, _dataSavesBtn, _minimize, _maximize, _close;
        private Button _installGame, _installFolder, _importSaves, _logsBtn, _savesBtn, _screenshotsBtn, _clearCacheBtn, _runCompatFromDataBtn;
        private Button _cancelSettings, _saveSettings, _resetDefaults, _pickDiscImage, _pickDiscFolder, _cancelInstallSource;
        private Button _pickSaveFile, _pickSaveFolder, _cancelImportSave, _updateBanner;
        private Button _copyCompatReport, _rerunCompatBtn, _closeCompat;
        private Button _tabDisplay, _tabGraphics, _tabRtUpscaling, _tabAudioQol, _tabData;
        private Button _presetPs2, _presetHd, _presetHandheld, _presetGeoRt;
        private Button _homePresetPs2, _homePresetHd, _homePresetHandheld, _homePresetGeoRt;
        private Button _regionSwitchBtn;
        private Button _downloadFsrBtn, _downloadDlssBtn;
        private ComboBox _homeLangCombo, _regionCombo;
        private bool _syncingRegionCombo;
        private TextBlock _upscalerStatusText, _homeGpuText, _regionTag, _settingsHeaderTitle, _playBtnText, _homePresetLabel;
        private TextBlock _settingsRailTitle, _presetsRailTitle, _dataInstallHeader, _dataInstallDesc, _regionSelectLabel, _regionStatusText, _dataSavesHeader;
        private TextBlock _compatKicker, _compatTitle, _compatVerdict, _compatSummary;
        private TextBlock _cardSysTitle, _cardSysBody, _cardGpuTitle, _cardGpuBody, _cardRenTitle, _cardRenBody, _cardRtTitle, _cardRtBody;
        private Expander _advancedExpander;
        private volatile bool _upscalerDownloading;
        private Border _dragBar, _compatBadge;
        private Grid _settingsPanel, _installSourcePanel, _importSavePanel, _compatPanel, _busyPanel;
        private StackPanel _displayOptionsHost, _graphicsOptionsHost, _rtUpscalingOptionsHost, _audioQolOptionsHost, _debugOptionsHost;
        private ScrollViewer _displayTabView, _graphicsTabView, _rtUpscalingTabView, _audioQolTabView, _dataTabView;
        private TextBox _debugEnvBox, _compatReport;
        private TextBlock _optionsHint, _sessionText, _progressHint, _statusText, _configSummary;
        private CheckBox _hidePlaying;
        private ProgressBar _installProgress;
        private Ellipse _statusDot;
        private Run _versionLabel, _systemCheckLinkText;
        private Hyperlink _repoLink, _checkUpdatesLink, _systemCheckLink;

        private int _currentSettingsTab = 0;
        private bool _syncingLangCombo = false;
        private DispatcherTimer _timer;
        private DateTime _nextReadyCheck = DateTime.MinValue;
        private volatile bool _busy = false;
        private string _activeInstallStatusFile = null;
        private ReleaseInfo _latestRelease = null;
        private volatile bool _checkingUpdates = false;

        public LauncherApp(string root, string launcherDir)
        {
            _root = root;
            _launcherDir = launcherDir;
            _assetsDir = System.IO.Path.Combine(launcherDir, "assets");
            _underRecompLauncher = string.Equals(Environment.GetEnvironmentVariable("RECOMPLAUNCHER"), "1", StringComparison.Ordinal);
            _recompDataDir = (Environment.GetEnvironmentVariable("RECOMPLAUNCHER_DATA") ?? "").Trim();

            if (!string.IsNullOrEmpty(_recompDataDir))
            {
                Directory.CreateDirectory(_recompDataDir);
                _dataDir = System.IO.Path.Combine(_recompDataDir, "logs");
                Directory.CreateDirectory(_dataDir);
                _settingsJsonPath = System.IO.Path.Combine(_recompDataDir, "launcher-settings.json");
                _externalSettingsFile = System.IO.Path.Combine(_recompDataDir, "ps2EntryRunner.settings.ini");
            }
            else
            {
                _dataDir = System.IO.Path.Combine(root, "generated", "launcher");
                Directory.CreateDirectory(_dataDir);
                _settingsJsonPath = System.IO.Path.Combine(_dataDir, "settings.json");
                _externalSettingsFile = null;
            }

            _portable = File.Exists(System.IO.Path.Combine(root, "release.json"));
            if (_portable)
            {
                _runnerDirectory = System.IO.Path.Combine(root, "runtime");
                _runnerSource = System.IO.Path.Combine(_runnerDirectory, "ps2EntryRunner.exe");
                _runnerCopy = _runnerSource;
                _runtimeSettingsFile = System.IO.Path.Combine(_runnerDirectory, "ps2EntryRunner.settings.ini");
            }
            else
            {
                _runnerSource = @"C:\sfexa\PS2Recomp\out\build-clang\ps2xRuntime\ps2EntryRunner.exe";
                _runnerDirectory = System.IO.Path.Combine(_dataDir, "runtime");
                _runnerCopy = System.IO.Path.Combine(_runnerDirectory, "ps2EntryRunner.exe");
                _runtimeSettingsFile = System.IO.Path.Combine(_runnerDirectory, "ps2EntryRunner.settings.ini");
            }

            LoadManifest();
            LoadPreferences();
        }

        private string GetGameDataDir()
        {
            if (!string.IsNullOrEmpty(_recompDataDir))
                return System.IO.Path.Combine(_recompDataDir, "game");
            return System.IO.Path.Combine(_root, "data", "game");
        }

        private string GetShaderCacheDir()
        {
            return !string.IsNullOrEmpty(_recompDataDir)
                ? System.IO.Path.Combine(_recompDataDir, "cache")
                : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ProjectGeoFortress", "ShaderCache");
        }

        private string GetScreenshotsDir()
        {
            string dir = System.IO.Path.Combine(_portable ? _root : _dataDir, "screenshots");
            if (!Directory.Exists(dir))
            {
                string alt = System.IO.Path.Combine(_dataDir, "screenshots");
                if (Directory.Exists(alt)) return alt;
            }
            return dir;
        }

        private void SyncExternalSettingsToRuntime()
        {
            if (string.IsNullOrEmpty(_externalSettingsFile) || !File.Exists(_externalSettingsFile)) return;
            try
            {
                Directory.CreateDirectory(_runnerDirectory);
                File.Copy(_externalSettingsFile, _runtimeSettingsFile, true);
            }
            catch { }
        }

        private void SyncRuntimeSettingsToExternal()
        {
            if (string.IsNullOrEmpty(_externalSettingsFile) || !File.Exists(_runtimeSettingsFile)) return;
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_externalSettingsFile));
                File.Copy(_runtimeSettingsFile, _externalSettingsFile, true);
            }
            catch { }
        }

        private void SyncRunnerIniToRuntime(string runnerExe)
        {
            if (string.IsNullOrEmpty(runnerExe)) return;
            string runnerIni = System.IO.Path.ChangeExtension(runnerExe, ".settings.ini");
            if (!string.Equals(runnerIni, _runtimeSettingsFile, StringComparison.OrdinalIgnoreCase) && File.Exists(runnerIni))
            {
                try { File.Copy(runnerIni, _runtimeSettingsFile, true); } catch { }
            }
        }

        private void LoadManifest()
        {
            string manifestPath = System.IO.Path.Combine(_root, "release.json");
            if (!File.Exists(manifestPath)) return;
            try
            {
                var ser = new JavaScriptSerializer();
                var map = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(manifestPath, Encoding.UTF8));
                if (map == null) return;
                if (map.ContainsKey("version") && map["version"] != null) _localVersion = Convert.ToString(map["version"]);
                if (map.ContainsKey("commit") && map["commit"] != null) _localCommit = Convert.ToString(map["commit"]);
                if (map.ContainsKey("repository") && map["repository"] != null) _repoUrl = Convert.ToString(map["repository"]);
            }
            catch { }
        }

        private static string ComputeUnifiedFps(string fps60, string targetFps)
        {
            if (fps60 != "1") return "30";
            if (string.IsNullOrEmpty(targetFps) || targetFps == "60") return "60";
            if (targetFps == "auto" || targetFps == "match" || targetFps == "refresh") return "auto";
            int n;
            if (int.TryParse(targetFps, out n))
            {
                if (n <= 60) return "60";
                if (n <= 130) return "120";
                if (n <= 180) return "144";
                return "240";
            }
            return "60";
        }

        private static void SplitUnifiedFps(string unified, out string fps60, out string targetFps)
        {
            if (unified == "30") { fps60 = "0"; targetFps = "60"; return; }
            fps60 = "1";
            if (unified == "120" || unified == "144" || unified == "240" || unified == "auto")
                targetFps = unified;
            else
                targetFps = "60";
        }

        private void LoadPreferences()
        {
            foreach (var spec in OptionSpecs)
                _settings[spec.Key] = spec.Default;
            _settings["PS2X_60FPS"] = "1";
            _settings["PS2X_TARGET_FPS"] = "60";

            if (File.Exists(_settingsJsonPath))
            {
                try
                {
                    var ser = new JavaScriptSerializer();
                    var map = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(_settingsJsonPath, Encoding.UTF8));
                    if (map != null)
                    {
                        if (map.ContainsKey("hideWhilePlaying") && map["hideWhilePlaying"] is bool)
                            _hideWhilePlaying = (bool)map["hideWhilePlaying"];
                        if (map.ContainsKey("debugEnv") && map["debugEnv"] != null)
                            _debugEnvText = Convert.ToString(map["debugEnv"]);
                        if (map.ContainsKey("region") && map["region"] != null)
                        {
                            string r = Convert.ToString(map["region"]).Trim().ToLowerInvariant();
                            if (r == "us" || r == "jp" || r == "auto") _selectedRegion = r;
                        }
                        if (map.ContainsKey("PS2X_VK_GPU") && map["PS2X_VK_GPU"] != null)
                        {
                            string gv = Convert.ToString(map["PS2X_VK_GPU"]).Trim();
                            _selectedGpu = string.IsNullOrEmpty(gv) ? "auto" : gv;
                        }
                        if (map.ContainsKey("PS2X_60FPS") && map["PS2X_60FPS"] != null)
                            _settings["PS2X_60FPS"] = Convert.ToString(map["PS2X_60FPS"]);
                        if (map.ContainsKey("PS2X_TARGET_FPS") && map["PS2X_TARGET_FPS"] != null)
                            _settings["PS2X_TARGET_FPS"] = Convert.ToString(map["PS2X_TARGET_FPS"]);
                        foreach (var spec in OptionSpecs)
                        {
                            if (spec.VirtualKey || !map.ContainsKey(spec.Key) || map[spec.Key] == null) continue;
                            string val = Convert.ToString(map[spec.Key]);
                            if (spec.Key == "PS2X_GS_BACKEND" && val == "native") val = "engine";
                            if (spec.Key == "PS2X_POST_AA" && val == "smaa_extreme") val = "smaa";
                            if (Array.IndexOf(spec.Values, val) >= 0) _settings[spec.Key] = val;
                        }
                    }
                }
                catch { }
            }

            _settings["PS2X_UNIFIED_FPS"] = ComputeUnifiedFps(_settings["PS2X_60FPS"], _settings["PS2X_TARGET_FPS"]);
            SyncFromRunnerIni();
            LauncherI18n.SetLangSetting(_settings["PS2X_LANG"]);
        }

        private Dictionary<string, string> ReadRunnerSettings()
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string path = _runtimeSettingsFile;
            if (!File.Exists(path)) path = System.IO.Path.ChangeExtension(_runnerSource, ".settings.ini");
            if (!File.Exists(path)) return result;

            var rx = new Regex(@"^\s*(PS2X_[A-Z0-9_]+)\s*=\s*(.*?)\s*$");
            foreach (string line in File.ReadAllLines(path))
            {
                var m = rx.Match(line);
                if (!m.Success) continue;
                string key = m.Groups[1].Value;
                string val = m.Groups[2].Value;
                if (key == "PS2X_GS_BACKEND" && val == "native") val = "engine";
                if (key == "PS2X_POST_AA" && val == "smaa_extreme") val = "smaa";
                result[key] = val;
            }
            return result;
        }

        private static readonly string[] GeoBackupKeys = new[]
        {
            "PS2X_ASPECT", "PS2X_PT_MODE", "PS2X_PT_DENOISER",
            "PS2X_UPSCALER", "PS2X_UPSCALER_HUD", "PS2X_FRAME_GEN", "PS2X_GSN_MSAA",
            "PS2X_TARGET_FPS", "PS2X_DYNAMIC_FPS"
        };
        private const string GeoBackupPrefix = "PS2X_GEOBACKUP_";
        private readonly Dictionary<string, string> _geoBackup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private ComboBox _gpuCombo;
        private readonly List<string> _gpuValues = new List<string> { "auto" };
        private string _selectedGpu = "auto";
        private string _detectedPrimaryGpu = "";
        private bool _gpuProbeDone = false;

        private void SyncGpuComboSelection()
        {
            if (_gpuCombo == null) return;
            string want = string.IsNullOrWhiteSpace(_selectedGpu) ? "auto" : _selectedGpu.Trim();
            int found = -1;
            for (int i = 0; i < _gpuValues.Count; i++)
            {
                if (string.Equals(_gpuValues[i], want, StringComparison.OrdinalIgnoreCase))
                {
                    found = i;
                    break;
                }
            }
            if (found < 0 && !string.Equals(want, "auto", StringComparison.OrdinalIgnoreCase))
            {
                _gpuValues.Add(want);
                _gpuCombo.Items.Add(new ComboBoxItem { Content = want + (_gpuProbeDone ? " (not detected)" : "") });
                found = _gpuValues.Count - 1;
            }
            _gpuCombo.SelectedIndex = found >= 0 ? found : 0;
        }

        private void ApplyDetectedGpusToCombo(List<string> detectedGpus, string primaryGpuName)
        {
            if (!string.IsNullOrWhiteSpace(primaryGpuName))
            {
                _detectedPrimaryGpu = primaryGpuName.Trim();
                if (_homeGpuText != null) _homeGpuText.Text = _detectedPrimaryGpu;
            }
            if (_gpuCombo == null || detectedGpus == null) return;
            string current = _selectedGpu;
            if (_gpuCombo.SelectedIndex >= 0 && _gpuCombo.SelectedIndex < _gpuValues.Count)
                current = _gpuValues[_gpuCombo.SelectedIndex];
            _gpuValues.Clear();
            _gpuCombo.Items.Clear();
            _gpuValues.Add("auto");
            _gpuCombo.Items.Add(new ComboBoxItem { Content = LauncherI18n.Tr("Auto (Recommended)") });
            foreach (string entry in detectedGpus)
            {
                string[] parts = entry.Split('|');
                string name = parts.Length > 0 ? parts[0].Trim() : "";
                string dtype = parts.Length > 1 ? parts[1].Trim() : "";
                if (string.IsNullOrEmpty(name)) continue;
                bool dup = false;
                for (int i = 1; i < _gpuValues.Count; i++)
                    if (string.Equals(_gpuValues[i], name, StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                if (dup) continue;
                _gpuValues.Add(name);
                string label = string.IsNullOrEmpty(dtype) ? name : (name + " (" + dtype + ")");
                _gpuCombo.Items.Add(new ComboBoxItem { Content = label });
            }
            _gpuProbeDone = true;
            _selectedGpu = string.IsNullOrWhiteSpace(current) ? "auto" : current.Trim();
            SyncGpuComboSelection();
        }

        private void ProbeAvailableGpusAsync()
        {
            string probeExe = null;
            if (File.Exists(_runnerCopy)) probeExe = _runnerCopy;
            else if (File.Exists(_runnerSource)) probeExe = _runnerSource;
            if (string.IsNullOrEmpty(probeExe)) return;
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    var psi = new ProcessStartInfo(probeExe, "--check-gpu")
                    {
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                        WorkingDirectory = System.IO.Path.GetDirectoryName(probeExe)
                    };
                    psi.EnvironmentVariables.Remove("PS2X_VK_GPU");
                    var kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    using (var p = Process.Start(psi))
                    {
                        string stdout = p.StandardOutput.ReadToEnd();
                        if (!p.WaitForExit(6000)) { try { p.Kill(); } catch { } }
                        foreach (string raw in stdout.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                        {
                            int eq = raw.IndexOf('=');
                            if (eq > 0) kv[raw.Substring(0, eq).Trim()] = raw.Substring(eq + 1).Trim();
                        }
                    }
                    var detected = new List<string>();
                    int gpuCount = 0;
                    if (kv.ContainsKey("GPU_COUNT")) int.TryParse(kv["GPU_COUNT"], out gpuCount);
                    for (int gi = 0; gi < gpuCount; gi++)
                    {
                        string gVal;
                        if (kv.TryGetValue("GPU_" + gi, out gVal) && !string.IsNullOrWhiteSpace(gVal))
                            detected.Add(gVal);
                    }
                    string primaryGpu = kv.ContainsKey("GPU_NAME") ? kv["GPU_NAME"] : "";
                    if ((detected.Count > 0 || !string.IsNullOrEmpty(primaryGpu)) && _window != null)
                        _window.Dispatcher.BeginInvoke(new Action(() => ApplyDetectedGpusToCombo(detected, primaryGpu)));
                }
                catch { }
            });
        }

        private void SyncFromRunnerIni()
        {
            var ini = ReadRunnerSettings();
            _geoBackup.Clear();
            foreach (var kv in ini)
            {
                if (kv.Key.StartsWith(GeoBackupPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    _geoBackup[kv.Key.Substring(GeoBackupPrefix.Length)] = kv.Value;
                    continue;
                }
                if (kv.Key == "PS2X_WINDOW_MODE" && (kv.Value == "windowed" || kv.Value == "borderless"))
                {
                    _settings["windowMode"] = kv.Value;
                    continue;
                }
                if (string.Equals(kv.Key, "PS2X_VK_GPU", StringComparison.OrdinalIgnoreCase))
                {
                    _selectedGpu = string.IsNullOrWhiteSpace(kv.Value) ? "auto" : kv.Value.Trim();
                    continue;
                }
                if (string.Equals(kv.Key, "PS2X_60FPS", StringComparison.OrdinalIgnoreCase))
                {
                    _settings["PS2X_60FPS"] = kv.Value;
                    continue;
                }
                if (string.Equals(kv.Key, "PS2X_TARGET_FPS", StringComparison.OrdinalIgnoreCase))
                {
                    _settings["PS2X_TARGET_FPS"] = kv.Value;
                    continue;
                }
                foreach (var spec in OptionSpecs)
                {
                    if (!spec.VirtualKey && string.Equals(spec.Key, kv.Key, StringComparison.OrdinalIgnoreCase) && Array.IndexOf(spec.Values, kv.Value) >= 0)
                    {
                        _settings[spec.Key] = kv.Value;
                        break;
                    }
                }
            }
            _settings["PS2X_UNIFIED_FPS"] = ComputeUnifiedFps(_settings["PS2X_60FPS"], _settings["PS2X_TARGET_FPS"]);
            LauncherI18n.SetLangSetting(_settings["PS2X_LANG"]);
        }

        private void SavePreferences()
        {
            string fps60, targetFps;
            SplitUnifiedFps(_settings["PS2X_UNIFIED_FPS"], out fps60, out targetFps);
            _settings["PS2X_60FPS"] = fps60;
            _settings["PS2X_TARGET_FPS"] = targetFps;

            Directory.CreateDirectory(_dataDir);
            var jsonMap = new Dictionary<string, object>();
            jsonMap["frameRate"] = fps60 == "1" ? 60 : 30;
            jsonMap["hideWhilePlaying"] = _hideWhilePlaying;
            jsonMap["debugEnv"] = _debugEnvText ?? "";
            jsonMap["region"] = _selectedRegion ?? "auto";
            jsonMap["PS2X_VK_GPU"] = string.IsNullOrWhiteSpace(_selectedGpu) ? "auto" : _selectedGpu.Trim();
            jsonMap["PS2X_60FPS"] = fps60;
            jsonMap["PS2X_TARGET_FPS"] = targetFps;
            foreach (var spec in OptionSpecs)
            {
                if (!spec.VirtualKey)
                    jsonMap[spec.Key] = _settings[spec.Key];
            }

            var ser = new JavaScriptSerializer();
            string tmpJson = _settingsJsonPath + ".tmp";
            File.WriteAllText(tmpJson, ser.Serialize(jsonMap), Encoding.UTF8);
            ReplaceFile(tmpJson, _settingsJsonPath);

            Directory.CreateDirectory(_runnerDirectory);
            var ini = ReadRunnerSettings();
            ini["PS2X_60FPS"] = fps60;
            ini["PS2X_TARGET_FPS"] = targetFps;
            foreach (var spec in OptionSpecs)
            {
                if (!spec.VirtualKey && spec.Tab != "Debug" && spec.Key != "PS2X_STATE_LOAD" &&
                    spec.Key.StartsWith("PS2X_", StringComparison.OrdinalIgnoreCase))
                    ini[spec.Key] = _settings[spec.Key];
            }
            if (_settings.ContainsKey("windowMode"))
                ini["PS2X_WINDOW_MODE"] = _settings["windowMode"];
            ini["PS2X_VK_GPU"] = string.IsNullOrWhiteSpace(_selectedGpu) ? "auto" : _selectedGpu.Trim();

            foreach (string k in GeoBackupKeys)
                ini.Remove(GeoBackupPrefix + k);
            foreach (var kv in _geoBackup)
                ini[GeoBackupPrefix + kv.Key] = kv.Value;

            var keys = new List<string>(ini.Keys);
            keys.Sort(StringComparer.Ordinal);
            var lines = new List<string> { "# Shared launcher / in-game menu settings. R1+SELECT / F1 remains available." };
            foreach (string k in keys) lines.Add(k + "=" + ini[k]);

            string tmpIni = _runtimeSettingsFile + ".tmp";
            File.WriteAllLines(tmpIni, lines.ToArray(), new UTF8Encoding(false));
            ReplaceFile(tmpIni, _runtimeSettingsFile);
            SyncRuntimeSettingsToExternal();
        }

        private static void ReplaceFile(string tempPath, string destPath)
        {
            if (File.Exists(destPath)) File.Delete(destPath);
            File.Move(tempPath, destPath);
        }

        private bool IsValidInstalledDirForRegion(string gameRoot, bool expectJp)
        {
            if (string.IsNullOrEmpty(gameRoot) || !Directory.Exists(gameRoot)) return false;
            string installJson = System.IO.Path.Combine(gameRoot, "install.json");
            if (!File.Exists(installJson)) return false;
            try
            {
                var ser = new JavaScriptSerializer();
                var map = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(installJson, Encoding.UTF8));
                if (map == null) return false;
                if (Convert.ToInt32(map["schema"]) != 1) return false;
                string gameSerial = Convert.ToString(map["game"]);
                string gameRegion = Convert.ToString(map["region"]);
                bool isUs = gameSerial == "SLUS-21567" && gameRegion == "NTSC-U";
                bool isJp = gameSerial == "SLPM-66646" && gameRegion == "NTSC-J";
                if (expectJp ? !isJp : !isUs) return false;
                var files = map["files"] as ArrayList;
                if (files == null || files.Count == 0) return false;

                string canonical = System.IO.Path.GetFullPath(gameRoot) + System.IO.Path.DirectorySeparatorChar;
                foreach (object item in files)
                {
                    var fm = item as Dictionary<string, object>;
                    if (fm == null) return false;
                    string rel = Convert.ToString(fm["path"]);
                    long expectedSize = Convert.ToInt64(fm["size"]);
                    string full = System.IO.Path.GetFullPath(System.IO.Path.Combine(gameRoot, rel));
                    if (!full.StartsWith(canonical, StringComparison.OrdinalIgnoreCase)) return false;
                    var fi = new FileInfo(full);
                    if (!fi.Exists || fi.Length != expectedSize) return false;
                }
                string elfPath = System.IO.Path.Combine(gameRoot, expectJp ? "SLPM_666.46" : "SLUS_215.67");
                string expectedHash = expectJp ? ExpectedJpElfSha256 : ExpectedElfSha256;
                return string.Equals(ComputeSha256Hex(elfPath), expectedHash, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private string FindInstalledRegionDir(bool isJp)
        {
            if (_portable)
            {
                string primary = GetGameDataDir();
                if (IsValidInstalledDirForRegion(primary, isJp)) return primary;
                string alt = System.IO.Path.Combine(_dataDir, isJp ? "game_jp" : "game_us");
                if (IsValidInstalledDirForRegion(alt, isJp)) return alt;
                return null;
            }
            string parentDir = System.IO.Path.GetDirectoryName(_root);
            string devDir = System.IO.Path.Combine(parentDir, isJp ? "disc_jp" : "disc");
            string devElf = System.IO.Path.Combine(devDir, isJp ? "SLPM_666.46" : "SLUS_215.67");
            return File.Exists(devElf) ? devDir : null;
        }

        private bool IsRegionInstalled(bool isJp)
        {
            return FindInstalledRegionDir(isJp) != null;
        }

        private bool IsGameInstalled()
        {
            return IsRegionInstalled(false) || IsRegionInstalled(true);
        }

        private bool ResolveActiveIsJp()
        {
            string envRegion = Environment.GetEnvironmentVariable("SFEXA_REGION");
            if (string.Equals(envRegion, "JP", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(envRegion, "US", StringComparison.OrdinalIgnoreCase)) return false;

            bool hasUs = IsRegionInstalled(false);
            bool hasJp = IsRegionInstalled(true);
            if (_selectedRegion == "jp" && hasJp) return true;
            if (_selectedRegion == "us" && hasUs) return false;
            if (hasJp && !hasUs) return true;
            return false;
        }

        private string GetRunnerSourceForRegion(bool isJp)
        {
            if (!isJp) return _runnerSource;
            return _portable
                ? System.IO.Path.Combine(_runnerDirectory, "ps2EntryRunner_jp.exe")
                : @"C:\sfexa\PS2Recomp\out\build-clang-jp\ps2xRuntime\ps2EntryRunner_jp.exe";
        }

        private string ResolveInstallTargetDir(string detectedRegion, out bool willReplaceExisting)
        {
            bool wantJp = string.Equals(detectedRegion, "jp", StringComparison.OrdinalIgnoreCase);
            string existing = _portable ? FindInstalledRegionDir(wantJp) : null;
            if (existing != null)
            {
                willReplaceExisting = true;
                return existing;
            }
            string defDir = GetGameDataDir();
            if (!Directory.Exists(defDir))
            {
                willReplaceExisting = false;
                return defDir;
            }
            // If data\game holds the OTHER region, place this region cleanly alongside it in game_jp / game_us.
            if (IsValidInstalledDirForRegion(defDir, !wantJp))
            {
                string sideDir = System.IO.Path.Combine(_dataDir, wantJp ? "game_jp" : "game_us");
                willReplaceExisting = Directory.Exists(sideDir);
                return sideDir;
            }
            // Incomplete or corrupted existing folder at data\game: offer replacement.
            willReplaceExisting = true;
            return defDir;
        }

        private static string ComputeSha256Hex(string path)
        {
            using (var sha = SHA256.Create())
            using (var fs = File.OpenRead(path))
            {
                byte[] hash = sha.ComputeHash(fs);
                var sb = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash) sb.Append(b.ToString("X2"));
                return sb.ToString();
            }
        }

        private bool CheckReadiness(out string message)
        {
            bool activeJp = ResolveActiveIsJp();
            string activeRunner = GetRunnerSourceForRegion(activeJp);
            if (!File.Exists(activeRunner))
            {
                message = activeJp ? "Japanese runner (ps2EntryRunner_jp.exe) is missing" : "Runner is missing";
                return false;
            }
            if (_portable)
            {
                string sums = System.IO.Path.Combine(_root, "SHA256SUMS.txt");
                if (File.Exists(sums))
                {
                    var rx = new Regex(@"^[0-9a-fA-F]{64}\s+runtime/([^/]+\.dll)$");
                    foreach (string line in File.ReadAllLines(sums))
                    {
                        var m = rx.Match(line);
                        if (m.Success && !File.Exists(System.IO.Path.Combine(_root, "runtime", m.Groups[1].Value)))
                        {
                            message = "Runtime dependency is missing";
                            return false;
                        }
                    }
                }
                if (!IsGameInstalled()) { message = "Game not installed or incomplete"; return false; }
            }
            else
            {
                if (!IsGameInstalled()) { message = "Game data is missing"; return false; }
            }
            message = "Ready to play";
            return true;
        }

        private static SolidColorBrush BrushFromHex(string hex)
        {
            return (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
        }

        private void ApplyShellIcon()
        {
            string icoPath = System.IO.Path.Combine(_assetsDir, "project-sword.ico");
            if (!File.Exists(icoPath)) return;
            if (_shellSmallIcon == IntPtr.Zero) _shellSmallIcon = NativeMethods.LoadImage(IntPtr.Zero, icoPath, 1, 16, 16, 0x10);
            if (_shellLargeIcon == IntPtr.Zero) _shellLargeIcon = NativeMethods.LoadImage(IntPtr.Zero, icoPath, 1, 32, 32, 0x10);
            IntPtr hwnd = new WindowInteropHelper(_window).Handle;
            if (_shellSmallIcon != IntPtr.Zero) NativeMethods.SendMessage(hwnd, 0x80, IntPtr.Zero, _shellSmallIcon);
            if (_shellLargeIcon != IntPtr.Zero) NativeMethods.SendMessage(hwnd, 0x80, new IntPtr(1), _shellLargeIcon);
        }

        private void ShowError(string message)
        {
            MessageBox.Show(_window, message, "Project Geo-Fortress", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        private void ApplyLocalization()
        {
            if (_playBtnText != null) _playBtnText.Text = LauncherI18n.Tr("Play");
            if (_settingsBtn != null) _settingsBtn.Content = LauncherI18n.Tr("Settings");
            if (_dataSavesBtn != null) _dataSavesBtn.Content = LauncherI18n.Tr("Data & Saves");
            if (_systemCheckLinkText != null) _systemCheckLinkText.Text = LauncherI18n.Tr("System Check");
            if (_homePresetLabel != null) _homePresetLabel.Text = LauncherI18n.Tr("PROFILE");
            if (_homePresetPs2 != null) _homePresetPs2.Content = LauncherI18n.Tr("PS2 Authentic");
            if (_homePresetHd != null) _homePresetHd.Content = LauncherI18n.Tr("HD Classic");
            if (_homePresetHandheld != null) _homePresetHandheld.Content = LauncherI18n.Tr("Handheld");
            if (_homePresetGeoRt != null) _homePresetGeoRt.Content = "Geo RT";
            if (!_underRecompLauncher && !_checkingUpdates && _checkUpdatesLink != null)
            {
                _checkUpdatesLink.Inlines.Clear();
                _checkUpdatesLink.Inlines.Add(LauncherI18n.Tr("Updates"));
            }
            if (_homeGpuText != null && string.IsNullOrEmpty(_detectedPrimaryGpu))
                _homeGpuText.Text = LauncherI18n.Tr("Checking GPU...");

            // Settings rail & buttons
            if (_settingsRailTitle != null) _settingsRailTitle.Text = LauncherI18n.Tr("Settings").ToUpperInvariant();
            if (_presetsRailTitle != null) _presetsRailTitle.Text = LauncherI18n.Tr("QUICK PRESETS");
            if (_tabDisplay != null) _tabDisplay.Content = LauncherI18n.Tr("Display");
            if (_tabGraphics != null) _tabGraphics.Content = LauncherI18n.Tr("Graphics");
            if (_tabRtUpscaling != null) _tabRtUpscaling.Content = LauncherI18n.Tr("RT & Upscaling");
            if (_tabAudioQol != null) _tabAudioQol.Content = LauncherI18n.Tr("Audio & QoL");
            if (_tabData != null) _tabData.Content = LauncherI18n.Tr("Data & Saves");
            if (_presetPs2 != null) _presetPs2.Content = LauncherI18n.Tr("PS2 Authentic");
            if (_presetHd != null) _presetHd.Content = LauncherI18n.Tr("HD Classic");
            if (_presetHandheld != null) _presetHandheld.Content = LauncherI18n.Tr("Handheld");
            if (_resetDefaults != null) _resetDefaults.Content = LauncherI18n.Tr("Reset to Defaults");
            if (_cancelSettings != null) _cancelSettings.Content = LauncherI18n.Tr("Cancel");
            if (_saveSettings != null) _saveSettings.Content = LauncherI18n.Tr("Save");
            if (_hidePlayingLabel != null) _hidePlayingLabel.Text = LauncherI18n.Tr("Hide launcher window while playing");

            // Data & Saves
            if (_dataInstallHeader != null) _dataInstallHeader.Text = LauncherI18n.Tr("GAME INSTALLATION");
            if (_dataInstallDesc != null) _dataInstallDesc.Text = LauncherI18n.Tr("Install or switch between Shining Force EXA USA (NTSC-U / Undub) and Japan (NTSC-J). Both regions can be installed side by side without affecting saves.");
            if (_regionSelectLabel != null) _regionSelectLabel.Text = LauncherI18n.Tr("Active game region");
            if (_dataSavesHeader != null) _dataSavesHeader.Text = LauncherI18n.Tr("SAVES, MEDIA & CACHE");
            if (_installGame != null) _installGame.Content = LauncherI18n.Tr("Install Image (.iso/.chd/.bin/.cue)");
            if (_installFolder != null) _installFolder.Content = LauncherI18n.Tr("Install Folder");
            if (_importSaves != null) _importSaves.Content = LauncherI18n.Tr("Import PS2 / PCSX2 Saves");
            if (_savesBtn != null) _savesBtn.Content = LauncherI18n.Tr("Open Save Folder");
            if (_screenshotsBtn != null) _screenshotsBtn.Content = LauncherI18n.Tr("Open Screenshots Folder");
            if (_clearCacheBtn != null) _clearCacheBtn.Content = LauncherI18n.Tr("Clear Shader Cache");
            if (_logsBtn != null) _logsBtn.Content = LauncherI18n.Tr("Open Logs Folder");
            if (_runCompatFromDataBtn != null) _runCompatFromDataBtn.Content = LauncherI18n.Tr("Run System Check");
            if (_advancedExpander != null) _advancedExpander.Header = LauncherI18n.Tr("Advanced / Developer Environment");

            // System Check
            if (_compatKicker != null) _compatKicker.Text = LauncherI18n.Tr("PRE-LAUNCH DIAGNOSTICS");
            if (_compatTitle != null) _compatTitle.Text = LauncherI18n.Tr("System Compatibility Check");
            if (_cardSysTitle != null) _cardSysTitle.Text = LauncherI18n.Tr("SYSTEM & CPU");
            if (_cardGpuTitle != null) _cardGpuTitle.Text = LauncherI18n.Tr("ACTIVE VULKAN GPU");
            if (_cardRenTitle != null) _cardRenTitle.Text = LauncherI18n.Tr("RENDERERS");
            if (_cardRtTitle != null) _cardRtTitle.Text = LauncherI18n.Tr("GEO RT, UPSCALING & FG");
            if (_copyCompatReport != null) _copyCompatReport.Content = LauncherI18n.Tr("Copy Full Report");
            if (_rerunCompatBtn != null) _rerunCompatBtn.Content = LauncherI18n.Tr("Re-run Check");
            if (_closeCompat != null) _closeCompat.Content = LauncherI18n.Tr("Close");

            foreach (var pair in _i18nBlocks)
                pair.Item1.Text = LauncherI18n.Tr(pair.Item2);
            foreach (var kv in _optionLabelBlocks)
                kv.Value.Text = LauncherI18n.Tr(kv.Key);

            // Refresh translated ComboBox item labels without triggering selection churn
            if (_homeLangCombo != null && _homeLangCombo.Items.Count > 0)
            {
                var firstItem = _homeLangCombo.Items[0] as ComboBoxItem;
                if (firstItem != null) firstItem.Content = LauncherI18n.Tr("Auto (System)");
            }
            if (_gpuCombo != null && _gpuCombo.Items.Count > 0)
            {
                var firstGpu = _gpuCombo.Items[0] as ComboBoxItem;
                if (firstGpu != null) firstGpu.Content = LauncherI18n.Tr("Auto (Recommended)");
            }
            foreach (var spec in OptionSpecs)
            {
                if (!_optionControls.ContainsKey(spec.Key)) continue;
                var cb = _optionControls[spec.Key];
                for (int i = 0; i < spec.Shown.Length && i < cb.Items.Count; i++)
                {
                    var ci = cb.Items[i] as ComboBoxItem;
                    if (ci != null) ci.Content = LauncherI18n.Tr(spec.Shown[i]);
                }
                if (_optionToggleLabels.ContainsKey(spec.Key))
                {
                    int curIdx = cb.SelectedIndex >= 0 && cb.SelectedIndex < spec.Shown.Length ? cb.SelectedIndex : 0;
                    _optionToggleLabels[spec.Key].Text = LauncherI18n.Tr(spec.Shown[curIdx]);
                }
            }

            SelectSettingsTab(_currentSettingsTab);
            UpdateReadyStatus();
        }

        private void UpdateReadyStatus()
        {
            if (_busy) return;
            string msg;
            bool ready = CheckReadiness(out msg);
            if (ready)
            {
                _statusDot.Fill = BrushFromHex("#2E7D4F");
                _statusText.Text = LauncherI18n.Tr(msg);
            }
            else if (_portable && !IsGameInstalled())
            {
                _statusDot.Fill = BrushFromHex("#B57B28");
                _statusText.Text = LauncherI18n.Tr("Select your disc backup to install");
            }
            else
            {
                _statusDot.Fill = BrushFromHex("#B53835");
                _statusText.Text = LauncherI18n.Tr(msg);
            }

            bool hasUs = IsRegionInstalled(false);
            bool hasJp = IsRegionInstalled(true);
            bool isJp = ResolveActiveIsJp();
            bool canToggleRegion = hasUs && hasJp;
            if (_regionTag != null)
            {
                _regionTag.Text = canToggleRegion
                    ? (isJp ? "NTSC-J  \u21C4" : "NTSC-U  \u21C4")
                    : (isJp ? "NTSC-J" : "NTSC-U");
                _regionTag.Foreground = BrushFromHex(canToggleRegion ? "#8C6930" : "#5E5549");
            }
            if (_regionSwitchBtn != null)
            {
                _regionSwitchBtn.IsEnabled = canToggleRegion;
                _regionSwitchBtn.Cursor = canToggleRegion ? Cursors.Hand : Cursors.Arrow;
                _regionSwitchBtn.ToolTip = canToggleRegion
                    ? LauncherI18n.Tr("Click to switch between NTSC-U (USA) and NTSC-J (Japan)")
                    : null;
            }
            SyncRegionCombo();

            string renderer = _settings["PS2X_GS_BACKEND"] == "parallel" ? "paraLLEl-GS" : "Geo";
            string scaleStr = _settings["PS2X_GS_BACKEND"] == "parallel" ? "1x" : (_settings["PS2X_GSN_SCALE"] + "x");
            string ufps = _settings["PS2X_UNIFIED_FPS"];
            string fps = ufps == "auto" ? LauncherI18n.Tr("Match Hz") : (ufps + " FPS");
            string aspect = _settings["PS2X_ASPECT"];
            string rtTag = (_settings["PS2X_GS_BACKEND"] != "parallel" && _settings["PS2X_PT_MODE"] != "0") ? "  ·  RT" : "";
            _configSummary.Text = string.Format("{0} {1}{2}  ·  {3}  ·  {4}", renderer, scaleStr, rtTag, fps, aspect);
            _play.IsEnabled = ready || (_portable && !IsGameInstalled());
            UpdateHomePresetHighlights();
        }

        private string DetectActivePreset()
        {
            if (_settings["PS2X_GS_BACKEND"] != "engine") return "";
            if (_settings["PS2X_PT_MODE"] == "2") return "geort";
            if (_settings["PS2X_PT_MODE"] != "0") return "";
            if (_settings["PS2X_ASPECT"] == "4:3" && _settings["PS2X_GSN_SCALE"] == "1" && _settings["PS2X_UNIFIED_FPS"] == "30")
                return "ps2";
            if (_settings["PS2X_ASPECT"] == "16:9" && _settings["PS2X_GSN_SCALE"] == "4" && _settings["PS2X_UNIFIED_FPS"] == "60" && _settings["PS2X_POST_AA"] == "smaa")
                return "hd";
            if (_settings["PS2X_ASPECT"] == "16:10" && _settings["PS2X_GSN_SCALE"] == "2" && _settings["PS2X_UNIFIED_FPS"] == "60")
                return "handheld";
            return "";
        }

        private void UpdateHomePresetHighlights()
        {
            string active = DetectActivePreset();
            var pairs = new[]
            {
                Tuple.Create(_homePresetPs2, "ps2"),
                Tuple.Create(_homePresetHd, "hd"),
                Tuple.Create(_homePresetHandheld, "handheld"),
                Tuple.Create(_homePresetGeoRt, "geort"),
            };
            foreach (var p in pairs)
            {
                if (p.Item1 == null) continue;
                bool on = p.Item2 == active;
                p.Item1.Background = on ? BrushFromHex("#18212E") : BrushFromHex("#E8E0D1");
                p.Item1.BorderBrush = on ? BrushFromHex("#111722") : BrushFromHex("#D6CBB8");
                p.Item1.Foreground = on ? BrushFromHex("#FAF7F0") : BrushFromHex("#4B453C");
            }
        }

        private void ApplyHomePreset(string preset)
        {
            ApplyPresetToControls(preset);
            try
            {
                foreach (var spec in OptionSpecs)
                    _settings[spec.Key] = spec.Values[_optionControls[spec.Key].SelectedIndex];
                SavePreferences();
                UpdateReadyStatus();
            }
            catch (Exception ex) { ShowError(ex.Message); }
        }

        private bool _updatingAvailability = false;
        private bool _lastNativeRenderer = true;
        private void UpdateOptionAvailability()
        {
            if (_updatingAvailability) return;
            _updatingAvailability = true;
            try
            {
                bool native = _optionControls["PS2X_GS_BACKEND"].SelectedIndex == 0;
                if (!native && _lastNativeRenderer)
                {
                    foreach (string k in GeoBackupKeys)
                    {
                        if (_geoBackup.ContainsKey(k)) continue;
                        if (k == "PS2X_TARGET_FPS" && _optionControls.ContainsKey("PS2X_UNIFIED_FPS"))
                        {
                            var uspec = Array.Find(OptionSpecs, s => s.Key == "PS2X_UNIFIED_FPS");
                            int uidx = _optionControls["PS2X_UNIFIED_FPS"].SelectedIndex;
                            string f60, tf;
                            SplitUnifiedFps(uspec.Values[Math.Max(0, uidx)], out f60, out tf);
                            _geoBackup[k] = tf;
                            continue;
                        }
                        if (!_optionControls.ContainsKey(k)) continue;
                        var spec = Array.Find(OptionSpecs, s => s.Key == k);
                        int idx = _optionControls[k].SelectedIndex;
                        if (spec != null && idx >= 0 && idx < spec.Values.Length)
                            _geoBackup[k] = spec.Values[idx];
                    }
                }
                else if (native && !_lastNativeRenderer && _geoBackup.Count > 0)
                {
                    foreach (string k in GeoBackupKeys)
                    {
                        if (!_geoBackup.ContainsKey(k)) continue;
                        if (k == "PS2X_TARGET_FPS" && _optionControls.ContainsKey("PS2X_UNIFIED_FPS"))
                        {
                            var uspec = Array.Find(OptionSpecs, s => s.Key == "PS2X_UNIFIED_FPS");
                            bool is60 = _optionControls["PS2X_UNIFIED_FPS"].SelectedIndex >= 1;
                            string restored = ComputeUnifiedFps(is60 ? "1" : "0", _geoBackup[k]);
                            int uidx = Array.IndexOf(uspec.Values, restored);
                            if (uidx >= 0) _optionControls["PS2X_UNIFIED_FPS"].SelectedIndex = uidx;
                            continue;
                        }
                        if (!_optionControls.ContainsKey(k)) continue;
                        var spec = Array.Find(OptionSpecs, s => s.Key == k);
                        if (spec == null) continue;
                        int idx = Array.IndexOf(spec.Values, _geoBackup[k]);
                        if (idx >= 0) _optionControls[k].SelectedIndex = idx;
                    }
                    _geoBackup.Clear();
                }
                _lastNativeRenderer = native;

                if (!native)
                {
                    if (_optionControls.ContainsKey("PS2X_ASPECT") && _optionControls["PS2X_ASPECT"].SelectedIndex > 2)
                        _optionControls["PS2X_ASPECT"].SelectedIndex = 2;
                    if (_optionControls.ContainsKey("PS2X_PT_MODE")) _optionControls["PS2X_PT_MODE"].SelectedIndex = 0;
                    if (_optionControls.ContainsKey("PS2X_PT_DENOISER")) _optionControls["PS2X_PT_DENOISER"].SelectedIndex = 0;
                    if (_optionControls.ContainsKey("PS2X_UPSCALER")) _optionControls["PS2X_UPSCALER"].SelectedIndex = 0;
                    if (_optionControls.ContainsKey("PS2X_FRAME_GEN")) _optionControls["PS2X_FRAME_GEN"].SelectedIndex = 0;
                    if (_optionControls.ContainsKey("PS2X_GSN_MSAA")) _optionControls["PS2X_GSN_MSAA"].SelectedIndex = 0;
                    if (_optionControls.ContainsKey("PS2X_UNIFIED_FPS") && _optionControls["PS2X_UNIFIED_FPS"].SelectedIndex > 1)
                        _optionControls["PS2X_UNIFIED_FPS"].SelectedIndex = 1;
                    if (_optionControls.ContainsKey("PS2X_DYNAMIC_FPS")) _optionControls["PS2X_DYNAMIC_FPS"].SelectedIndex = 0;
                }

                if (_optionControls.ContainsKey("PS2X_ASPECT"))
                {
                    var aspectCombo = _optionControls["PS2X_ASPECT"];
                    for (int i = 3; i < aspectCombo.Items.Count; i++)
                    {
                        var item = aspectCombo.Items[i] as ComboBoxItem;
                        if (item != null) item.IsEnabled = native;
                    }
                }
                if (_optionControls.ContainsKey("PS2X_UNIFIED_FPS"))
                {
                    var fpsCombo = _optionControls["PS2X_UNIFIED_FPS"];
                    for (int i = 2; i < fpsCombo.Items.Count; i++)
                    {
                        var item = fpsCombo.Items[i] as ComboBoxItem;
                        if (item != null) item.IsEnabled = native;
                    }
                }

                foreach (var spec in OptionSpecs)
                {
                    if (spec.NativeOnly && _optionControls.ContainsKey(spec.Key))
                        _optionControls[spec.Key].IsEnabled = native;
                }

                bool rtOn = native && _optionControls.ContainsKey("PS2X_PT_MODE") && _optionControls["PS2X_PT_MODE"].SelectedIndex != 0;
                int upIdx = _optionControls.ContainsKey("PS2X_UPSCALER") ? _optionControls["PS2X_UPSCALER"].SelectedIndex : 0;
                bool fgOn = native && _optionControls.ContainsKey("PS2X_FRAME_GEN") && _optionControls["PS2X_FRAME_GEN"].SelectedIndex != 0;
                bool dlssSrAllowed = native && upIdx == 2;
                bool dlssRrAllowed = rtOn && upIdx == 2;

                if (_optionControls.ContainsKey("PS2X_PT_DENOISER"))
                {
                    var dnCombo = _optionControls["PS2X_PT_DENOISER"];
                    if (!dlssRrAllowed && dnCombo.SelectedIndex == 1)
                        dnCombo.SelectedIndex = 0;
                    if (dnCombo.Items.Count > 1)
                    {
                        var rrItem = dnCombo.Items[1] as ComboBoxItem;
                        if (rrItem != null) rrItem.IsEnabled = dlssRrAllowed;
                    }
                }

                int dnIdx = _optionControls.ContainsKey("PS2X_PT_DENOISER") ? _optionControls["PS2X_PT_DENOISER"].SelectedIndex : 0;
                bool rrOn = dlssRrAllowed && dnIdx == 1;
                bool anyUp = native && upIdx != 0;
                int scaleIdx = _optionControls.ContainsKey("PS2X_GSN_SCALE") ? _optionControls["PS2X_GSN_SCALE"].SelectedIndex : 0;

                if (anyUp || rtOn || fgOn || scaleIdx >= 4)
                {
                    if (_optionControls.ContainsKey("PS2X_GSN_MSAA") && _optionControls["PS2X_GSN_MSAA"].SelectedIndex != 0)
                        _optionControls["PS2X_GSN_MSAA"].SelectedIndex = 0;
                }
                if (anyUp && _optionControls.ContainsKey("PS2X_POST_AA") && _optionControls["PS2X_POST_AA"].SelectedIndex != 0)
                    _optionControls["PS2X_POST_AA"].SelectedIndex = 0;

                bool interpOn = native && _optionControls.ContainsKey("PS2X_UNIFIED_FPS") && _optionControls["PS2X_UNIFIED_FPS"].SelectedIndex >= 2;
                if (fgOn && interpOn)
                {
                    _optionControls["PS2X_UNIFIED_FPS"].SelectedIndex = 1;
                    interpOn = false;
                }

                Action<string, bool> setEn = delegate(string k, bool en)
                {
                    if (_optionControls.ContainsKey(k))
                    {
                        _optionControls[k].IsEnabled = en;
                        _optionControls[k].Opacity = en ? 1.0 : 0.45;
                    }
                };
                setEn("PS2X_GS_BACKEND", true);
                setEn("PS2X_GSN_MSAA", native && !rtOn && !anyUp && !fgOn && scaleIdx < 4);
                setEn("PS2X_POST_AA", !anyUp);
                setEn("PS2X_PT_DENOISER", rtOn);
                setEn("PS2X_UPSCALER", native);
                setEn("PS2X_UPSCALER_QUALITY", anyUp);
                setEn("PS2X_DLSS_PRESET", dlssSrAllowed && !rrOn);
                setEn("PS2X_DLSS_RR_PRESET", dlssRrAllowed && rrOn);
                setEn("PS2X_FRAME_GEN", native);
                setEn("PS2X_DYNAMIC_FPS", native && !(interpOn && !fgOn));

                if (_optionsHint != null)
                {
                    _optionsHint.Text = native
                        ? "Internal resolution scales 3D targets; Sprite filtering controls 2D portraits, HUD & sprites."
                        : "paraLLEl-GS uses safe 4:3–16:9 settings (Geo RT, upscaling, MSAA and ultrawide require Geo renderer).";
                }
            }
            finally
            {
                _updatingAvailability = false;
            }
        }

        private void ApplyPresetToControls(string preset)
        {
            Action<string, string> pick = (key, val) =>
            {
                var spec = Array.Find(OptionSpecs, s => s.Key == key);
                if (spec == null || !_optionControls.ContainsKey(key)) return;
                int idx = Array.IndexOf(spec.Values, val);
                if (idx >= 0) _optionControls[key].SelectedIndex = idx;
            };
            pick("PS2X_GS_BACKEND", "engine");
            if (preset == "ps2")
            {
                pick("PS2X_ASPECT", "4:3");
                pick("PS2X_GSN_SCALE", "1");
                pick("PS2X_GSN_MSAA", "1");
                pick("PS2X_POST_AA", "off");
                pick("PS2X_GSN_ANISO", "1");
                pick("PS2X_OUTLINES", "1");
                pick("PS2X_GSN_SPRITE_FILTER", "0");
                pick("PS2X_NATIVE_BLUR", "1");
                pick("PS2X_ANTI_BLUR", "0");
                pick("PS2X_DRAW_DISTANCE", "1");
                pick("PS2X_DISTANCE_CULLING", "original");
                pick("PS2X_PT_MODE", "0");
                pick("PS2X_UPSCALER", "off");
                pick("PS2X_FRAME_GEN", "off");
                pick("PS2X_UNIFIED_FPS", "30");
            }
            else if (preset == "hd")
            {
                pick("PS2X_ASPECT", "16:9");
                pick("PS2X_GSN_SCALE", "4");
                pick("PS2X_GSN_MSAA", "1");
                pick("PS2X_POST_AA", "smaa");
                pick("PS2X_GSN_ANISO", "16");
                pick("PS2X_OUTLINES", "thin");
                pick("PS2X_GSN_SPRITE_FILTER", "0");
                pick("PS2X_NATIVE_BLUR", "1");
                pick("PS2X_ANTI_BLUR", "1");
                pick("PS2X_DRAW_DISTANCE", "2");
                pick("PS2X_DISTANCE_CULLING", "match");
                pick("PS2X_PT_MODE", "0");
                pick("PS2X_UPSCALER", "off");
                pick("PS2X_FRAME_GEN", "off");
                pick("PS2X_UNIFIED_FPS", "60");
            }
            else if (preset == "handheld")
            {
                pick("PS2X_ASPECT", "16:10");
                pick("PS2X_GSN_SCALE", "2");
                pick("PS2X_GSN_MSAA", "1");
                pick("PS2X_POST_AA", "off");
                pick("PS2X_GSN_ANISO", "8");
                pick("PS2X_OUTLINES", "thin");
                pick("PS2X_GSN_SPRITE_FILTER", "0");
                pick("PS2X_NATIVE_BLUR", "1");
                pick("PS2X_ANTI_BLUR", "1");
                pick("PS2X_DRAW_DISTANCE", "1.5");
                pick("PS2X_DISTANCE_CULLING", "match");
                pick("PS2X_PT_MODE", "0");
                pick("PS2X_UPSCALER", "off");
                pick("PS2X_FRAME_GEN", "off");
                pick("PS2X_UNIFIED_FPS", "60");
                pick("PS2X_SHOW_FPS", "bar");
            }
            else if (preset == "geort")
            {
                pick("PS2X_ASPECT", "16:9");
                pick("PS2X_GSN_SCALE", "4");
                pick("PS2X_GSN_MSAA", "1");
                pick("PS2X_POST_AA", "off");
                pick("PS2X_GSN_ANISO", "16");
                pick("PS2X_OUTLINES", "thin");
                pick("PS2X_GSN_SPRITE_FILTER", "0");
                pick("PS2X_NATIVE_BLUR", "1");
                pick("PS2X_ANTI_BLUR", "1");
                pick("PS2X_DRAW_DISTANCE", "3");
                pick("PS2X_DISTANCE_CULLING", "match");
                pick("PS2X_PT_MODE", "2");
                bool isNvidia = _detectedPrimaryGpu.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0;
                pick("PS2X_UPSCALER", isNvidia ? "dlss" : "fsr");
                pick("PS2X_UPSCALER_QUALITY", "quality");
                pick("PS2X_PT_DENOISER", isNvidia ? "dlss_rr" : "reblur");
                pick("PS2X_UNIFIED_FPS", "60");
            }
            UpdateOptionAvailability();
        }

        private string UpscalerDir()
        {
            return System.IO.Path.Combine(_runnerDirectory, "upscalers");
        }

        private void UpdateUpscalerStatus(string customStatus = null)
        {
            if (_upscalerStatusText == null) return;
            if (!string.IsNullOrEmpty(customStatus))
            {
                _upscalerStatusText.Text = customStatus;
                return;
            }
            string dir = UpscalerDir();
            bool hasFsr = File.Exists(System.IO.Path.Combine(dir, "amd_fidelityfx_loader_vk.dll")) &&
                          File.Exists(System.IO.Path.Combine(dir, "amd_fidelityfx_upscaler_vk.dll"));
            bool hasDlss = File.Exists(System.IO.Path.Combine(dir, "sl.interposer.dll")) &&
                           File.Exists(System.IO.Path.Combine(dir, "nvngx_dlss.dll"));
            bool hasRr = File.Exists(System.IO.Path.Combine(dir, "sl.dlss_d.dll")) &&
                         File.Exists(System.IO.Path.Combine(dir, "nvngx_dlssd.dll"));
            bool hasFg = File.Exists(System.IO.Path.Combine(dir, "sl.dlss_g.dll")) &&
                         File.Exists(System.IO.Path.Combine(dir, "nvngx_dlssg.dll"));
            _upscalerStatusText.Text = string.Format(
                "AMD FSR 3.1/4: {0}  |  DLSS 4/4.5: {1}  |  DLSS RR: {2}  |  DLSS FG: {3}",
                hasFsr ? "Installed" : "Not installed",
                hasDlss ? "Installed" : "Not installed",
                hasRr ? "Installed" : "Not installed",
                hasFg ? "Installed" : "Not installed");
        }

        private void StartUpscalerDownload(bool isDlss)
        {
            if (_upscalerDownloading) return;
            _upscalerDownloading = true;
            if (_downloadFsrBtn != null) _downloadFsrBtn.IsEnabled = false;
            if (_downloadDlssBtn != null) _downloadDlssBtn.IsEnabled = false;
            UpdateUpscalerStatus(isDlss
                ? "Checking latest official NVIDIA Streamline / DLSS release..."
                : "Checking latest official AMD FidelityFX SDK release...");

            var t = new Thread(delegate()
            {
                string err = null;
                try
                {
                    ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
                    string dir = UpscalerDir();
                    Directory.CreateDirectory(dir);
                    using (var wc = new WebClient())
                    {
                        wc.Headers["User-Agent"] = "Project-GeoFortress-Launcher";
                        if (!isDlss)
                        {
                            string tag = "v2.4.0";
                            try
                            {
                                string json = wc.DownloadString("https://api.github.com/repos/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK/releases/latest");
                                var m = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"([^\"]+)\"");
                                if (m.Success) tag = m.Groups[1].Value;
                            }
                            catch { }

                            string rawBase = "https://raw.githubusercontent.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK/" + tag + "/Kits/FidelityFX/signedbin/";
                            _window.Dispatcher.Invoke(new Action(delegate { UpdateUpscalerStatus("Downloading AMD FidelityFX " + tag + " (amd_fidelityfx_loader_vk.dll)..."); }));
                            wc.DownloadFile(rawBase + "amd_fidelityfx_loader_vk.dll", System.IO.Path.Combine(dir, "amd_fidelityfx_loader_vk.dll"));
                            _window.Dispatcher.Invoke(new Action(delegate { UpdateUpscalerStatus("Downloading AMD FidelityFX " + tag + " (amd_fidelityfx_upscaler_vk.dll, ~35 MB)..."); }));
                            wc.DownloadFile(rawBase + "amd_fidelityfx_upscaler_vk.dll", System.IO.Path.Combine(dir, "amd_fidelityfx_upscaler_vk.dll"));
                        }
                        else
                        {
                            string zipUrl = "https://github.com/NVIDIA-RTX/Streamline/releases/download/v2.14.16/streamline-sdk-v2.14.16.zip";
                            string tag = "v2.14.16";
                            try
                            {
                                string json = wc.DownloadString("https://api.github.com/repos/NVIDIA-RTX/Streamline/releases/latest");
                                var mt = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"([^\"]+)\"");
                                if (mt.Success) tag = mt.Groups[1].Value;
                                foreach (Match mx in Regex.Matches(json, "\"browser_download_url\"\\s*:\\s*\"(https://[^\"]+/streamline-sdk-[^\"]+\\.zip)\""))
                                {
                                    string cand = mx.Groups[1].Value;
                                    if (cand.IndexOf("aarch64", StringComparison.OrdinalIgnoreCase) < 0 &&
                                        cand.IndexOf("arm64", StringComparison.OrdinalIgnoreCase) < 0)
                                    {
                                        zipUrl = cand;
                                        break;
                                    }
                                }
                            }
                            catch { }

                            string tmpZip = System.IO.Path.Combine(dir, "streamline_tmp.zip");
                            _window.Dispatcher.Invoke(new Action(delegate { UpdateUpscalerStatus("Downloading NVIDIA Streamline " + tag + " (~260 MB, please wait)..."); }));
                            wc.DownloadFile(zipUrl, tmpZip);
                            _window.Dispatcher.Invoke(new Action(delegate { UpdateUpscalerStatus("Extracting NVIDIA DLSS 4/4.5 & FG libraries..."); }));
                            var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
                                "sl.interposer.dll", "sl.common.dll", "sl.dlss.dll", "sl.dlss_d.dll", "sl.dlss_g.dll",
                                "sl.reflex.dll", "sl.pcl.dll", "nvngx_dlss.dll", "nvngx_dlssd.dll", "nvngx_dlssg.dll"
                            };
                            using (var za = ZipFile.OpenRead(tmpZip))
                            {
                                foreach (var e in za.Entries)
                                {
                                    if (!e.FullName.StartsWith("bin/x64/", StringComparison.OrdinalIgnoreCase)) continue;
                                    string fn = System.IO.Path.GetFileName(e.FullName);
                                    if (wanted.Contains(fn))
                                        e.ExtractToFile(System.IO.Path.Combine(dir, fn), true);
                                }
                            }
                            try { File.Delete(tmpZip); } catch { }
                        }
                    }
                }
                catch (Exception ex)
                {
                    err = ex.Message;
                }
                _window.Dispatcher.Invoke(new Action(delegate
                {
                    _upscalerDownloading = false;
                    if (_downloadFsrBtn != null) _downloadFsrBtn.IsEnabled = true;
                    if (_downloadDlssBtn != null) _downloadDlssBtn.IsEnabled = true;
                    if (err != null)
                        UpdateUpscalerStatus("Download failed: " + err);
                    else
                        UpdateUpscalerStatus();
                }));
            });
            t.IsBackground = true;
            t.Start();
        }

        private void SelectSettingsTab(int tab)
        {
            _currentSettingsTab = tab;
            var buttons = new[] { _tabDisplay, _tabGraphics, _tabRtUpscaling, _tabAudioQol, _tabData };
            UIElement[] views = new UIElement[] { _displayTabView, _graphicsTabView, _rtUpscalingTabView, _audioQolTabView, _dataTabView };
            string[] titles = new[] { "Display", "Graphics", "RT & Upscaling", "Audio & QoL", "Data & Saves" };
            for (int i = 0; i < buttons.Length; i++)
            {
                bool active = i == tab;
                views[i].Visibility = active ? Visibility.Visible : Visibility.Collapsed;
                buttons[i].Background = BrushFromHex(active ? "#1D2F45" : "#00F2ECE0");
                buttons[i].Foreground = BrushFromHex(active ? "#FAF7F0" : "#3D4959");
            }
            if (_settingsHeaderTitle != null && tab >= 0 && tab < titles.Length)
                _settingsHeaderTitle.Text = LauncherI18n.Tr(titles[tab]);
        }

        private void OpenSettingsModal(int initialTab)
        {
            SyncFromRunnerIni();
            foreach (var spec in OptionSpecs)
            {
                int idx = Array.IndexOf(spec.Values, _settings[spec.Key]);
                if (_optionControls.ContainsKey(spec.Key))
                    _optionControls[spec.Key].SelectedIndex = idx >= 0 ? idx : 0;
            }
            _lastNativeRenderer = _optionControls["PS2X_GS_BACKEND"].SelectedIndex == 0;
            UpdateOptionAvailability();
            SyncGpuComboSelection();
            SyncRegionCombo();
            if (!_gpuProbeDone) ProbeAvailableGpusAsync();
            _hidePlaying.IsChecked = _hideWhilePlaying;
            _debugEnvBox.Text = _debugEnvText ?? "";
            SelectSettingsTab(initialTab);
            _settingsPanel.Visibility = Visibility.Visible;
        }

        private string GetSaveCardRoot()
        {
            if (!string.IsNullOrEmpty(_recompDataDir)) return System.IO.Path.Combine(_recompDataDir, "saves");
            string envMc = Environment.GetEnvironmentVariable("PS2X_MC_ROOT");
            if (_portable) return System.IO.Path.Combine(_root, "saves");
            if (!string.IsNullOrEmpty(envMc)) return envMc;
            string refCards = System.IO.Path.Combine(_root, "generated", "mc_blockers_reference");
            if (Directory.Exists(System.IO.Path.Combine(refCards, "mc0"))) return refCards;
            return System.IO.Path.Combine(_root, "generated", "mc_blockers");
        }

        private void ClearShaderCache()
        {
            string cacheDir = GetShaderCacheDir();
            if (!Directory.Exists(cacheDir))
            {
                MessageBox.Show(_window, "Shader cache is already empty.", "Project Geo-Fortress", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (MessageBox.Show(_window, "Clear the compiled Vulkan pipeline & shader cache?\r\nIt will rebuild automatically on the next launch.", "Clear Shader Cache", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            try
            {
                long freed = 0;
                foreach (var fi in new DirectoryInfo(cacheDir).GetFiles("*", SearchOption.AllDirectories))
                {
                    freed += fi.Length;
                    try { fi.Delete(); } catch { }
                }
                MessageBox.Show(_window, string.Format(System.Globalization.CultureInfo.InvariantCulture, "Shader cache cleared ({0:0.0} MB freed).", freed / (1024.0 * 1024.0)), "Project Geo-Fortress", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex) { ShowError(ex.Message); }
        }

        private void ImportPs2SavesFromPath(string sourcePath)
        {
            _importSavePanel.Visibility = Visibility.Collapsed;
            if (Process.GetProcessesByName("ps2EntryRunner").Length > 0)
            {
                ShowError("Close the game before importing save data.");
                return;
            }
            try
            {
                var found = Ps2SaveImporter.InspectSource(sourcePath);
                if (found == null || found.Count == 0)
                {
                    MessageBox.Show(_window, "No Shining Force EXA (SLUS-21567 / SLPM-66646) saves were found in the selected source.", "Import PS2 / PCSX2 Saves", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                string mc0Dir = System.IO.Path.Combine(GetSaveCardRoot(), "mc0");
                var conflicts = new List<string>();
                foreach (string name in found)
                {
                    if (Directory.Exists(System.IO.Path.Combine(mc0Dir, name))) conflicts.Add(name);
                }
                if (conflicts.Count > 0)
                {
                    conflicts.Sort(StringComparer.OrdinalIgnoreCase);
                    string conflictMsg = "The following save(s) already exist in your memory card and will be replaced (an automatic backup will be created first):\r\n\r\n" +
                                         string.Join(", ", conflicts.ToArray()) + "\r\n\r\nContinue with import?";
                    if (MessageBox.Show(_window, conflictMsg, "Overwrite Existing Saves?", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                        return;
                }
                var res = Ps2SaveImporter.Import(sourcePath, mc0Dir, true);
                string msg = "Imported " + res.ImportedSaves.Count + " save(s) into:\r\n" + res.TargetDirectory + "\r\n\r\n  - " + string.Join("\r\n  - ", res.ImportedSaves.ToArray());
                if (!string.IsNullOrEmpty(res.BackupDirectory))
                    msg += "\r\n\r\nPrevious saves were backed up to:\r\n" + res.BackupDirectory;
                MessageBox.Show(_window, msg, "Import Complete — Project Geo-Fortress", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex) { ShowError(ex.Message); }
        }

        private static string ResolveCueImage(string cuePath)
        {
            string cueDir = System.IO.Path.GetDirectoryName(cuePath);
            var rxQuoted = new Regex(@"^\s*FILE\s+""([^""]+)""\s+\S+", RegexOptions.IgnoreCase);
            var rxBare = new Regex(@"^\s*FILE\s+(\S+)\s+\S+", RegexOptions.IgnoreCase);
            foreach (string line in File.ReadAllLines(cuePath))
            {
                var m = rxQuoted.Match(line);
                if (!m.Success) m = rxBare.Match(line);
                if (m.Success)
                {
                    string fileRef = m.Groups[1].Value;
                    string candidate = System.IO.Path.IsPathRooted(fileRef) ? fileRef : System.IO.Path.Combine(cueDir, fileRef);
                    if (!File.Exists(candidate)) throw new FileNotFoundException("CUE references missing image file: " + fileRef);
                    return System.IO.Path.GetFullPath(candidate);
                }
            }
            throw new InvalidDataException("The selected CUE sheet does not reference a disc image file.");
        }

        private void SyncRegionCombo()
        {
            if (_regionCombo == null) return;
            bool hasUs = IsRegionInstalled(false);
            bool hasJp = IsRegionInstalled(true);
            bool activeJp = ResolveActiveIsJp();
            string notInst = " (" + LauncherI18n.Tr("not installed") + ")";

            _syncingRegionCombo = true;
            try
            {
                _regionCombo.Items.Clear();
                var usItem = new ComboBoxItem
                {
                    Content = "NTSC-U (SLUS-21567)" + (hasUs ? "" : notInst),
                    Tag = "us",
                    IsEnabled = hasUs
                };
                var jpItem = new ComboBoxItem
                {
                    Content = "NTSC-J (SLPM-66646)" + (hasJp ? "" : notInst),
                    Tag = "jp",
                    IsEnabled = hasJp
                };
                _regionCombo.Items.Add(usItem);
                _regionCombo.Items.Add(jpItem);
                _regionCombo.SelectedIndex = activeJp ? 1 : 0;
                _regionCombo.IsEnabled = hasUs || hasJp;
            }
            finally { _syncingRegionCombo = false; }

            if (_regionStatusText != null)
            {
                if (hasUs && hasJp)
                    _regionStatusText.Text = LauncherI18n.Tr("Installed: NTSC-U & NTSC-J");
                else if (hasUs)
                    _regionStatusText.Text = LauncherI18n.Tr("Installed: NTSC-U (install a JP disc to add NTSC-J)");
                else if (hasJp)
                    _regionStatusText.Text = LauncherI18n.Tr("Installed: NTSC-J (install a USA disc to add NTSC-U)");
                else
                    _regionStatusText.Text = LauncherI18n.Tr("No game disc installed yet");
            }
        }

        private void StartInstallFromPath(string sourcePath)
        {
            if (_busy) return;
            string preInputPath = System.IO.Path.GetFullPath(sourcePath);
            string preDetectedRegion = null;
            bool preIsChd = false;
            try
            {
                if (Directory.Exists(preInputPath))
                {
                    preDetectedRegion = ExaDiscInstaller.DetectFolderRegion(preInputPath);
                }
                else
                {
                    string probePath = preInputPath;
                    if (string.Equals(System.IO.Path.GetExtension(probePath), ".cue", StringComparison.OrdinalIgnoreCase))
                        probePath = ResolveCueImage(probePath);
                    using (var fs = File.OpenRead(probePath))
                    {
                        byte[] hdr = new byte[8];
                        if (fs.Read(hdr, 0, 8) == 8 && Encoding.ASCII.GetString(hdr) == "MComprHD")
                            preIsChd = true;
                    }
                    if (!preIsChd && !string.Equals(System.IO.Path.GetExtension(probePath), ".chd", StringComparison.OrdinalIgnoreCase))
                        preDetectedRegion = ExaDiscInstaller.DetectDiscRegion(probePath);
                }
            }
            catch { }

            if (!preIsChd && preDetectedRegion != null)
            {
                bool preReplace;
                ResolveInstallTargetDir(preDetectedRegion, out preReplace);
                if (preReplace)
                {
                    string rLabel = preDetectedRegion == "jp" ? "NTSC-J (SLPM-66646)" : "NTSC-U (SLUS-21567)";
                    string prompt = string.Format(LauncherI18n.Tr("{0} is already installed.\n\nReplace its game disc files with the selected copy? Your saves and settings will be kept."), rLabel);
                    if (MessageBox.Show(_window, prompt, "Project Geo-Fortress", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                        return;
                }
            }

            _settingsPanel.Visibility = Visibility.Collapsed;
            _installSourcePanel.Visibility = Visibility.Collapsed;
            _busy = true;
            _play.IsEnabled = false;
            _settingsBtn.IsEnabled = false;
            _busyPanel.Visibility = Visibility.Visible;
            _sessionText.Text = "Checking your game files...";
            _progressHint.Text = "Installing data from your game backup. Source files will not be modified.";
            _installProgress.Visibility = Visibility.Visible;
            _installProgress.IsIndeterminate = true;
            _installProgress.Value = 0;
            _statusDot.Fill = BrushFromHex("#B57B28");
            _statusText.Text = "Checking your game files...";

            string statusFile = System.IO.Path.Combine(_dataDir, "install_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".json");
            _activeInstallStatusFile = statusFile;

            ThreadPool.QueueUserWorkItem(_ =>
            {
                string tempChdDir = null;
                string backupDir = null;
                string targetDir = null;
                string installedRegion = preDetectedRegion;
                bool cancelled = false;
                string errorMessage = null;
                string successMessage = "Game data installed successfully.";
                try
                {
                    string inputPath = System.IO.Path.GetFullPath(sourcePath);
                    ExaDiscInstaller.ProgressBase = 0;

                    if (Directory.Exists(inputPath))
                    {
                        installedRegion = ExaDiscInstaller.DetectFolderRegion(inputPath) ?? "us";
                        bool replace;
                        targetDir = ResolveInstallTargetDir(installedRegion, out replace);
                        if (replace && Directory.Exists(targetDir))
                        {
                            backupDir = targetDir + ".replace-bak-" + Guid.NewGuid().ToString("N");
                            Directory.Move(targetDir, backupDir);
                        }
                        ExaDiscInstaller.InstallFolder(inputPath, targetDir, ExpectedElfSha256.ToLowerInvariant(), statusFile);
                    }
                    else
                    {
                        if (string.Equals(System.IO.Path.GetExtension(inputPath), ".cue", StringComparison.OrdinalIgnoreCase))
                        {
                            ExaLauncherStatus.WriteInstall(statusFile, "installing", "Reading CUE sheet...", 0);
                            inputPath = ResolveCueImage(inputPath);
                        }

                        bool isChd = false;
                        using (var fs = File.OpenRead(inputPath))
                        {
                            byte[] hdr = new byte[8];
                            if (fs.Read(hdr, 0, 8) == 8 && Encoding.ASCII.GetString(hdr) == "MComprHD")
                                isChd = true;
                        }

                        if (isChd || string.Equals(System.IO.Path.GetExtension(inputPath), ".chd", StringComparison.OrdinalIgnoreCase))
                        {
                            if (!isChd) throw new InvalidDataException("This file is not a valid CHD backup.");
                            string decoder = System.IO.Path.Combine(_launcherDir, "tools", "GeoChdTool.exe");
                            if (!File.Exists(decoder)) throw new FileNotFoundException("The bundled CHD decoder is missing. Extract the complete release folder.");

                            ExaLauncherStatus.WriteInstall(statusFile, "installing", "Checking CHD backup...", 0);
                            long chdBytes = QueryChdSize(decoder, inputPath);

                            string dataRoot = _dataDir;
                            Directory.CreateDirectory(dataRoot);
                            if ((File.GetAttributes(dataRoot) & FileAttributes.ReparsePoint) != 0)
                                throw new IOException("The install directory must not be a link.");

                            var drive = new DriveInfo(System.IO.Path.GetPathRoot(dataRoot));
                            if (chdBytes > (long.MaxValue - 134217728L) / 2L || drive.AvailableFreeSpace < (chdBytes * 2L + 134217728L))
                                throw new IOException("Not enough free disk space for CHD decompression and game data.");

                            tempChdDir = System.IO.Path.Combine(dataRoot, ".chd-" + Guid.NewGuid().ToString("N"));
                            Directory.CreateDirectory(tempChdDir);
                            string decodedPath = System.IO.Path.Combine(tempChdDir, "decoded.disc");

                            DecompressChd(decoder, inputPath, decodedPath, statusFile);
                            inputPath = decodedPath;
                            ExaDiscInstaller.ProgressBase = 35;

                            installedRegion = ExaDiscInstaller.DetectDiscRegion(inputPath) ?? "us";
                            bool chdReplace;
                            targetDir = ResolveInstallTargetDir(installedRegion, out chdReplace);
                            if (chdReplace && Directory.Exists(targetDir))
                            {
                                string rLabel = installedRegion == "jp" ? "NTSC-J (SLPM-66646)" : "NTSC-U (SLUS-21567)";
                                string prompt = string.Format(LauncherI18n.Tr("{0} is already installed.\n\nReplace its game disc files with the selected copy? Your saves and settings will be kept."), rLabel);
                                bool confirmed = false;
                                _window.Dispatcher.Invoke(new Action(() =>
                                {
                                    confirmed = MessageBox.Show(_window, prompt, "Project Geo-Fortress", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
                                }));
                                if (!confirmed)
                                {
                                    cancelled = true;
                                    return;
                                }
                                backupDir = targetDir + ".replace-bak-" + Guid.NewGuid().ToString("N");
                                Directory.Move(targetDir, backupDir);
                            }
                        }
                        else
                        {
                            installedRegion = ExaDiscInstaller.DetectDiscRegion(inputPath) ?? "us";
                            bool replace;
                            targetDir = ResolveInstallTargetDir(installedRegion, out replace);
                            if (replace && Directory.Exists(targetDir))
                            {
                                backupDir = targetDir + ".replace-bak-" + Guid.NewGuid().ToString("N");
                                Directory.Move(targetDir, backupDir);
                            }
                        }

                        ExaDiscInstaller.Install(inputPath, targetDir, ExpectedElfSha256.ToLowerInvariant(), statusFile);
                    }

                    if (backupDir != null && Directory.Exists(backupDir))
                    {
                        try { Directory.Delete(backupDir, true); } catch { }
                        backupDir = null;
                    }
                    if (installedRegion == "us" || installedRegion == "jp")
                        successMessage = string.Format(LauncherI18n.Tr("{0} installed successfully."), installedRegion == "jp" ? "NTSC-J (SLPM-66646)" : "NTSC-U (SLUS-21567)");
                }
                catch (Exception ex)
                {
                    if (backupDir != null && Directory.Exists(backupDir))
                    {
                        try
                        {
                            if (targetDir != null && Directory.Exists(targetDir)) Directory.Delete(targetDir, true);
                            if (targetDir != null) Directory.Move(backupDir, targetDir);
                        }
                        catch { }
                    }
                    errorMessage = ex.GetBaseException().Message;
                    try { ExaLauncherStatus.WriteInstall(statusFile, "error", errorMessage, 0); } catch { }
                }
                finally
                {
                    if (tempChdDir != null && Directory.Exists(tempChdDir))
                    {
                        try { Directory.Delete(tempChdDir, true); } catch { }
                    }
                }

                _window.Dispatcher.BeginInvoke(new Action(() =>
                {
                    _activeInstallStatusFile = null;
                    _busy = false;
                    _busyPanel.Visibility = Visibility.Collapsed;
                    _installProgress.Visibility = Visibility.Collapsed;
                    _play.IsEnabled = true;
                    _settingsBtn.IsEnabled = true;
                    if (!cancelled && errorMessage == null && (installedRegion == "us" || installedRegion == "jp"))
                    {
                        _selectedRegion = installedRegion;
                        try { SavePreferences(); } catch { }
                    }
                    UpdateReadyStatus();
                    if (cancelled) return;
                    if (errorMessage != null)
                    {
                        _statusDot.Fill = BrushFromHex("#B53835");
                        _statusText.Text = "Installation failed";
                        ShowError(errorMessage);
                    }
                    else
                    {
                        MessageBox.Show(_window, successMessage, "Project Geo-Fortress", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }));
            });
        }

        private static long QueryChdSize(string decoder, string chdPath)
        {
            var psi = new ProcessStartInfo
            {
                FileName = decoder,
                Arguments = "--info \"" + chdPath + "\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using (var proc = Process.Start(psi))
            {
                string stdout = proc.StandardOutput.ReadToEnd();
                string stderr = proc.StandardError.ReadToEnd();
                proc.WaitForExit();
                if (proc.ExitCode != 0) throw new InvalidOperationException("CHD: " + (stdout + " " + stderr).Trim());
                var m = Regex.Match(stdout, @"(?m)^BYTES=(\d+)\r?$");
                if (!m.Success) throw new InvalidDataException("Cannot determine the CHD backup size.");
                return long.Parse(m.Groups[1].Value);
            }
        }

        private static void DecompressChd(string decoder, string chdPath, string decodedPath, string statusFile)
        {
            var psi = new ProcessStartInfo
            {
                FileName = decoder,
                Arguments = "\"" + chdPath + "\" \"" + decodedPath + "\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using (var proc = Process.Start(psi))
            {
                var errBuf = new StringBuilder();
                proc.ErrorDataReceived += (s, e) => { if (e.Data != null) errBuf.AppendLine(e.Data); };
                proc.BeginErrorReadLine();
                int last = -1;
                ExaLauncherStatus.WriteInstall(statusFile, "installing", "Decompressing CHD backup...", 0);
                string line;
                while ((line = proc.StandardOutput.ReadLine()) != null)
                {
                    var m = Regex.Match(line, @"^PROGRESS (\d+)$");
                    if (m.Success)
                    {
                        int pct = int.Parse(m.Groups[1].Value) * 35 / 100;
                        if (pct != last)
                        {
                            ExaLauncherStatus.WriteInstall(statusFile, "installing", "Decompressing CHD backup...", pct);
                            last = pct;
                        }
                    }
                }
                proc.WaitForExit();
                if (proc.ExitCode != 0) throw new InvalidOperationException("CHD: " + errBuf.ToString().Trim());
            }
        }

        private void RotateLogs()
        {
            string[] patterns = { "game_*.log", "game_*.err", "install_*.json" };
            foreach (string pat in patterns)
            {
                try
                {
                    var files = new DirectoryInfo(_dataDir).GetFiles(pat);
                    Array.Sort(files, (a, b) => b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));
                    for (int i = 5; i < files.Length; i++)
                    {
                        try { files[i].Delete(); } catch { }
                    }
                }
                catch { }
            }
        }

        private string ResolveElfPath(out bool isJp, out string expectedHash)
        {
            isJp = ResolveActiveIsJp();
            expectedHash = isJp ? ExpectedJpElfSha256 : ExpectedElfSha256;
            string dir = FindInstalledRegionDir(isJp);
            if (!string.IsNullOrEmpty(dir))
                return System.IO.Path.Combine(dir, isJp ? "SLPM_666.46" : "SLUS_215.67");
            if (_portable)
                return System.IO.Path.Combine(GetGameDataDir(), isJp ? "SLPM_666.46" : "SLUS_215.67");
            string parentDir = System.IO.Path.GetDirectoryName(_root);
            return System.IO.Path.Combine(parentDir, isJp ? "disc_jp" : "disc", isJp ? "SLPM_666.46" : "SLUS_215.67");
        }

        private string PrepareRunnerBinary(bool isJp = false)
        {
            string runnerSource = GetRunnerSourceForRegion(isJp);
            if (!File.Exists(runnerSource)) throw new FileNotFoundException("Runner not found: " + runnerSource);
            if (File.Exists(_runtimeSettingsFile))
            {
                string targetIni = System.IO.Path.ChangeExtension(runnerSource, ".settings.ini");
                if (!string.Equals(targetIni, _runtimeSettingsFile, StringComparison.OrdinalIgnoreCase))
                {
                    try { File.Copy(_runtimeSettingsFile, targetIni, true); } catch { }
                }
            }
            if (_portable) return runnerSource;

            Directory.CreateDirectory(_runnerDirectory);
            string srcDir = System.IO.Path.GetDirectoryName(runnerSource);
            var toCopy = new List<FileInfo> { new FileInfo(runnerSource) };
            foreach (var dll in new DirectoryInfo(srcDir).GetFiles("*.dll"))
                toCopy.Add(dll);

            foreach (var fi in toCopy)
            {
                string dest = System.IO.Path.Combine(_runnerDirectory, fi.Name);
                var existing = new FileInfo(dest);
                if (!existing.Exists || existing.Length != fi.Length || existing.LastWriteTimeUtc != fi.LastWriteTimeUtc)
                {
                    string tmp = dest + ".tmp";
                    File.Copy(fi.FullName, tmp, true);
                    ReplaceFile(tmp, dest);
                }
            }
            if (!File.Exists(_runtimeSettingsFile))
            {
                string origIni = System.IO.Path.ChangeExtension(runnerSource, ".settings.ini");
                if (File.Exists(origIni)) File.Copy(origIni, _runtimeSettingsFile, true);
            }
            string copiedRunner = System.IO.Path.Combine(_runnerDirectory, System.IO.Path.GetFileName(runnerSource));
            if (File.Exists(_runtimeSettingsFile))
            {
                string copiedIni = System.IO.Path.ChangeExtension(copiedRunner, ".settings.ini");
                if (!string.Equals(copiedIni, _runtimeSettingsFile, StringComparison.OrdinalIgnoreCase))
                {
                    try { File.Copy(_runtimeSettingsFile, copiedIni, true); } catch { }
                }
            }
            return copiedRunner;
        }

        private ProcessStartInfo BuildRunnerStartInfo(string runnerExe, string elfPath)
        {
            var psi = new ProcessStartInfo
            {
                FileName = runnerExe,
                Arguments = "\"" + elfPath + "\"",
                WorkingDirectory = _dataDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            var toRemove = new List<string>();
            foreach (DictionaryEntry de in psi.EnvironmentVariables)
            {
                string k = Convert.ToString(de.Key);
                if (Regex.IsMatch(k, @"^PS2X_.*(DUMP|TRACE|PROF|CONTROL|PAD_SCRIPT|SAVE_STATE|SAVESTATE|WATCH)", RegexOptions.IgnoreCase))
                    toRemove.Add(k);
            }
            foreach (string k in toRemove) psi.EnvironmentVariables.Remove(k);

            string mcRoot = GetSaveCardRoot();
            Directory.CreateDirectory(System.IO.Path.Combine(mcRoot, "mc0"));
            Directory.CreateDirectory(System.IO.Path.Combine(mcRoot, "mc1"));
            psi.EnvironmentVariables["PS2X_MC_ROOT"] = mcRoot;
            if (!string.IsNullOrEmpty(_recompDataDir))
            {
                string stateDir = System.IO.Path.Combine(mcRoot, "states");
                Directory.CreateDirectory(stateDir);
                psi.EnvironmentVariables["PS2X_STATE_DIR"] = stateDir;
            }

            SyncFromRunnerIni();
            string fps60, targetFps;
            SplitUnifiedFps(_settings["PS2X_UNIFIED_FPS"], out fps60, out targetFps);
            psi.EnvironmentVariables["PS2X_60FPS"] = fps60;
            psi.EnvironmentVariables["PS2X_TARGET_FPS"] = targetFps;

            foreach (var spec in OptionSpecs)
            {
                if (!spec.VirtualKey && spec.Tab != "Debug" && spec.Key != "PS2X_STATE_LOAD" &&
                    spec.Key.StartsWith("PS2X_", StringComparison.OrdinalIgnoreCase))
                    psi.EnvironmentVariables[spec.Key] = _settings[spec.Key];
            }
            psi.EnvironmentVariables["PS2X_WINDOW_MODE"] = _settings["windowMode"];
            if (!string.IsNullOrWhiteSpace(_selectedGpu) && !string.Equals(_selectedGpu, "auto", StringComparison.OrdinalIgnoreCase))
                psi.EnvironmentVariables["PS2X_VK_GPU"] = _selectedGpu.Trim();
            else
                psi.EnvironmentVariables.Remove("PS2X_VK_GPU");
            psi.EnvironmentVariables["PS2X_480P"] = "0";
            psi.EnvironmentVariables["PS2X_PROGRESSIVE_TEST"] = "1";
            psi.EnvironmentVariables["PS2X_CIRCUIT_SCANOUT"] = "1";
            psi.EnvironmentVariables["PS2X_FORCE_POINT"] = _settings.ContainsKey("PS2X_FORCE_POINT") ? _settings["PS2X_FORCE_POINT"] : "0";
            psi.EnvironmentVariables["PS2X_WIDESCREEN"] = "0";
            psi.EnvironmentVariables["PS2X_EE_CYCLE_SCALE"] = _settings.ContainsKey("PS2X_EE_CYCLE_SCALE") ? _settings["PS2X_EE_CYCLE_SCALE"] : "0";
            psi.EnvironmentVariables.Remove("PS2X_NATIVE_DRAW");

            if (_settings.ContainsKey("PS2X_STATE_LOAD") && !string.IsNullOrEmpty(_settings["PS2X_STATE_LOAD"]))
                psi.EnvironmentVariables["PS2X_STATE_LOAD"] = _settings["PS2X_STATE_LOAD"];
            if (_settings.ContainsKey("PS2X_DRAWSTATS") && _settings["PS2X_DRAWSTATS"] == "1")
                psi.EnvironmentVariables["PS2X_DRAWSTATS"] = "1";
            if (_settings.ContainsKey("PS2X_DIALOG_TRACE") && _settings["PS2X_DIALOG_TRACE"] == "1")
                psi.EnvironmentVariables["PS2X_DIALOG_TRACE"] = "1";

            bool wide = _settings["PS2X_ASPECT"] != "4:3";
            psi.EnvironmentVariables["PS2X_SIDE_EXPANSION"] = wide ? "1" : "0";
            psi.EnvironmentVariables["PS2X_SIDE_GS_READY"] = wide ? "1" : "0";
            psi.EnvironmentVariables["PS2X_ORIGINAL_43"] = wide ? "0" : "1";
            if (wide) psi.EnvironmentVariables["PS2X_GIF_VIEWPORT_QWORD"] = "0x2DA";
            else psi.EnvironmentVariables.Remove("PS2X_GIF_VIEWPORT_QWORD");

            if (!string.IsNullOrWhiteSpace(_debugEnvText))
            {
                foreach (string rawLine in _debugEnvText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string line = rawLine.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    if (k.Length == 0) continue;
                    if (v.Length == 0) psi.EnvironmentVariables.Remove(k);
                    else psi.EnvironmentVariables[k] = v;
                }
            }

            try
            {
                string cache = GetShaderCacheDir();
                Directory.CreateDirectory(cache);
                cache = NativeMethods.ToShortPathIfNonAscii(cache);
                psi.EnvironmentVariables["PS2X_GSN_PIPELINE_CACHE"] = cache;
                psi.EnvironmentVariables["PS2X_PGS_PIPELINE_CACHE"] = System.IO.Path.Combine(cache, "pipeline_cache.bin");
            }
            catch { }

            return psi;
        }

        private void StartGame()
        {
            if (_busy) return;
            if (_portable && !IsGameInstalled())
            {
                _installSourcePanel.Visibility = Visibility.Visible;
                return;
            }
            if (Process.GetProcessesByName("ps2EntryRunner").Length > 0 || Process.GetProcessesByName("ps2EntryRunner_jp").Length > 0)
            {
                ShowError("The game is already running. Close its window before starting another session.");
                return;
            }

            try
            {
                SavePreferences();
                bool isJp;
                string expectedHash;
                string elfPath = ResolveElfPath(out isJp, out expectedHash);
                string runnerExe = PrepareRunnerBinary(isJp);

                if (!File.Exists(elfPath))
                {
                    ShowError("Game executable " + System.IO.Path.GetFileName(elfPath) + " was not found.");
                    return;
                }
                if (_portable && !string.Equals(ComputeSha256Hex(elfPath), expectedHash, StringComparison.OrdinalIgnoreCase))
                {
                    ShowError("Unsupported or corrupted " + System.IO.Path.GetFileName(elfPath) + " executable.");
                    return;
                }

                _busy = true;
                _play.IsEnabled = false;
                _settingsBtn.IsEnabled = false;
                _busyPanel.Visibility = Visibility.Visible;
                _sessionText.Text = "Game is running";
                _installProgress.Visibility = Visibility.Collapsed;
                _progressHint.Text = "Close the game window to return to the launcher.";
                _statusDot.Fill = BrushFromHex("#2E7D4F");
                _statusText.Text = "Game is running";

                if (_hideWhilePlaying) _window.Hide();

                ThreadPool.QueueUserWorkItem(_ =>
                {
                    int exitCode = 0;
                    string launchError = null;
                    try
                    {
                        while (true)
                        {
                            RotateLogs();
                            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
                            string logOut = System.IO.Path.Combine(_dataDir, "game_" + stamp + ".log");
                            string logErr = System.IO.Path.Combine(_dataDir, "game_" + stamp + ".err");

                            var psi = BuildRunnerStartInfo(runnerExe, elfPath);
                            using (var outWriter = new StreamWriter(logOut, false, Encoding.UTF8))
                            using (var errWriter = new StreamWriter(logErr, false, Encoding.UTF8))
                            using (var proc = new Process { StartInfo = psi })
                            {
                                proc.OutputDataReceived += (s, e) => { if (e.Data != null) lock (outWriter) { outWriter.WriteLine(e.Data); } };
                                proc.ErrorDataReceived += (s, e) =>
                                {
                                    if (e.Data == null) return;
                                    lock (errWriter) { errWriter.WriteLine(e.Data); }
                                    lock (outWriter) { outWriter.WriteLine("[err] " + e.Data); }
                                };
                                if (!proc.Start()) throw new InvalidOperationException("Failed to start ps2EntryRunner.exe.");
                                proc.BeginOutputReadLine();
                                proc.BeginErrorReadLine();
                                proc.WaitForExit();
                                exitCode = proc.ExitCode;
                            }

                            SyncRunnerIniToRuntime(runnerExe);
                            if (exitCode == 75)
                            {
                                _window.Dispatcher.BeginInvoke(new Action(() => { _sessionText.Text = "Restarting game..."; }));
                                continue;
                            }
                            break;
                        }
                    }
                    catch (Exception ex) { launchError = ex.Message; }

                    _window.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        _busy = false;
                        _busyPanel.Visibility = Visibility.Collapsed;
                        _play.IsEnabled = true;
                        _settingsBtn.IsEnabled = true;
                        SyncRuntimeSettingsToExternal();
                        SyncFromRunnerIni();
                        ApplyLocalization();
                        _window.Show();
                        _window.WindowState = WindowState.Normal;
                        _window.Activate();
                        UpdateReadyStatus();
                        if (launchError != null) ShowError(launchError);
                        else if (exitCode != 0) ShowError("The game exited with code " + exitCode + ". Check logs for details.");
                    }));
                });
            }
            catch (Exception ex)
            {
                _busy = false;
                _busyPanel.Visibility = Visibility.Collapsed;
                _play.IsEnabled = true;
                _settingsBtn.IsEnabled = true;
                ShowError(ex.Message);
            }
        }

        private static bool TryParseVersionParts(string tag, out int[] nums, out int stage, out int preNum)
        {
            nums = new int[4];
            stage = 4;
            preNum = 0;
            if (string.IsNullOrWhiteSpace(tag)) return false;

            string s = tag.Trim().TrimStart('v', 'V');
            var numMatch = Regex.Match(s, @"^(\d+(?:\.\d+){0,3})");
            if (!numMatch.Success) return false;

            string[] parts = numMatch.Groups[1].Value.Split('.');
            for (int i = 0; i < parts.Length && i < 4; i++)
            {
                int val;
                if (!int.TryParse(parts[i], out val)) return false;
                nums[i] = val;
            }

            string tail = s.Substring(numMatch.Length).Trim();
            if (!string.IsNullOrEmpty(tail))
            {
                var preMatch = Regex.Match(tail, @"(?i)\b(alpha|beta|rc|pre)(?:[.\-\s_]*(\d+))?");
                if (preMatch.Success)
                {
                    string kind = preMatch.Groups[1].Value.ToLowerInvariant();
                    if (kind == "alpha") stage = 1;
                    else if (kind == "beta") stage = 2;
                    else stage = 3;

                    if (preMatch.Groups[2].Success)
                    {
                        int n;
                        if (int.TryParse(preMatch.Groups[2].Value, out n)) preNum = n;
                    }
                }
            }
            return true;
        }

        private static bool IsRemoteNewer(string localTag, string remoteTag)
        {
            if (string.IsNullOrWhiteSpace(remoteTag)) return false;
            string a = (localTag ?? "").Trim().TrimStart('v', 'V');
            string b = remoteTag.Trim().TrimStart('v', 'V');
            if (string.IsNullOrEmpty(a)) return true;
            if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return false;

            int[] va, vb;
            int sa, sb, pa, pb;
            if (TryParseVersionParts(a, out va, out sa, out pa) && TryParseVersionParts(b, out vb, out sb, out pb))
            {
                for (int i = 0; i < 4; i++)
                {
                    if (vb[i] != va[i]) return vb[i] > va[i];
                }
                if (sb != sa) return sb > sa;
                return pb > pa;
            }

            return !string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        private void ShowUpdatePrompt()
        {
            if (_latestRelease == null) return;
            string tag = _latestRelease.Tag;
            string url = string.IsNullOrEmpty(_latestRelease.Url) ? (_repoUrl + "/releases/latest") : _latestRelease.Url;
            string body = _latestRelease.Notes ?? "";
            if (body.Length > 320) body = body.Substring(0, 320).Trim() + "...";
            string msg = "A new release of Project Geo-Fortress is available: " + tag;
            if (!string.IsNullOrEmpty(_localVersion)) msg += " (installed: " + _localVersion + ")";
            if (!string.IsNullOrEmpty(body)) msg += "\r\n\r\n" + body;
            msg += "\r\n\r\nOpen the GitHub release page to download the update?";
            if (MessageBox.Show(_window, msg, "Update Available — Project Geo-Fortress", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }

        private void StartUpdateCheck(bool manual)
        {
            if (_underRecompLauncher) return;
            if (_checkingUpdates) return;
            _checkingUpdates = true;
            if (manual)
            {
                _checkUpdatesLink.Inlines.Clear();
                _checkUpdatesLink.Inlines.Add(LauncherI18n.Tr("Checking..."));
            }

            ThreadPool.QueueUserWorkItem(_ =>
            {
                var info = new ReleaseInfo();
                try
                {
                    ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                    var req = (HttpWebRequest)WebRequest.Create(ReleasesApiUrl);
                    req.Method = "GET";
                    req.CachePolicy = new System.Net.Cache.HttpRequestCachePolicy(System.Net.Cache.HttpRequestCacheLevel.NoCacheNoStore);
                    req.UserAgent = "ProjectGeoFortress-Launcher";
                    req.Accept = "application/vnd.github+json";
                    req.Timeout = 6000;
                    req.ReadWriteTimeout = 6000;
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        var ser = new JavaScriptSerializer();
                        var map = ser.Deserialize<Dictionary<string, object>>(sr.ReadToEnd());
                        info.Ok = true;
                        info.Status = 200;
                        if (map != null)
                        {
                            if (map.ContainsKey("tag_name") && map["tag_name"] != null) info.Tag = Convert.ToString(map["tag_name"]);
                            if (map.ContainsKey("name") && map["name"] != null) info.Name = Convert.ToString(map["name"]);
                            if (map.ContainsKey("html_url") && map["html_url"] != null) info.Url = Convert.ToString(map["html_url"]);
                            if (map.ContainsKey("body") && map["body"] != null) info.Notes = Convert.ToString(map["body"]);
                        }
                    }
                }
                catch (WebException wex)
                {
                    info.Ok = false;
                    var hr = wex.Response as HttpWebResponse;
                    info.Status = hr != null ? (int)hr.StatusCode : 0;
                    info.Error = wex.Message;
                }
                catch (Exception ex) { info.Ok = false; info.Error = ex.Message; }

                _window.Dispatcher.BeginInvoke(new Action(() =>
                {
                    _checkingUpdates = false;
                    _checkUpdatesLink.Inlines.Clear();
                    _checkUpdatesLink.Inlines.Add(LauncherI18n.Tr("Check for updates"));
                    if (!info.Ok)
                    {
                        if (manual)
                        {
                            if (info.Status == 404)
                                MessageBox.Show(_window, "No published GitHub releases were found yet.\r\n\r\nRepository: " + _repoUrl, "Project Geo-Fortress", MessageBoxButton.OK, MessageBoxImage.Information);
                            else
                                MessageBox.Show(_window, "Could not reach GitHub to check for updates. Check your internet connection or visit:\r\n" + _repoUrl + "/releases", "Project Geo-Fortress", MessageBoxButton.OK, MessageBoxImage.Warning);
                        }
                        return;
                    }
                    if (IsRemoteNewer(_localVersion, info.Tag))
                    {
                        _latestRelease = info;
                        _updateBanner.Visibility = Visibility.Visible;
                        _updateBanner.ApplyTemplate();
                        var tb = _updateBanner.Template.FindName("UpdateBannerText", _updateBanner) as TextBlock;
                        if (tb != null) tb.Text = "Update available: " + info.Tag + "  ·  Click to download";
                        if (manual) ShowUpdatePrompt();
                    }
                    else if (manual)
                    {
                        string upToDateMsg = string.IsNullOrEmpty(_localVersion)
                            ? ("You are up to date (" + info.Tag + ").")
                            : ("You are up to date.\r\n\r\nInstalled: " + _localVersion + "\r\nLatest release: " + info.Tag);
                        MessageBox.Show(_window, upToDateMsg, "Project Geo-Fortress", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }));
            });
        }

        private void PollStatus()
        {
            if (_activeInstallStatusFile != null)
            {
                try
                {
                    if (File.Exists(_activeInstallStatusFile))
                    {
                        string json = ExaLauncherStatus.ReadJson(_activeInstallStatusFile);
                        var ser = new JavaScriptSerializer();
                        var map = ser.Deserialize<Dictionary<string, object>>(json);
                        if (map != null && Convert.ToString(map["state"]) == "installing")
                        {
                            int pct = Math.Max(0, Math.Min(100, Convert.ToInt32(map["percent"])));
                            string msg = Convert.ToString(map["message"]);
                            _installProgress.Visibility = Visibility.Visible;
                            _installProgress.IsIndeterminate = false;
                            _installProgress.Value = pct;
                            _sessionText.Text = msg;
                            _progressHint.Text = "Installing your disc data: " + pct + "%";
                            _statusDot.Fill = BrushFromHex("#B57B28");
                            _statusText.Text = "Installing game data: " + pct + "%";
                        }
                    }
                }
                catch { }
                return;
            }

            if (!_busy && DateTime.UtcNow >= _nextReadyCheck)
            {
                UpdateReadyStatus();
                _nextReadyCheck = DateTime.UtcNow.AddSeconds(3);
            }
        }

        private void ToggleMaximize()
        {
            _window.WindowState = _window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }

        private void HandleDragStripMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2)
            {
                ToggleMaximize();
                return;
            }
            if (e.ButtonState == MouseButtonState.Pressed)
                _window.DragMove();
        }

        private void AddSectionHeader(StackPanel host, string sectionKey, bool first)
        {
            var tb = new TextBlock
            {
                Text = LauncherI18n.Tr(sectionKey),
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                Foreground = BrushFromHex("#8C7E6A"),
                Margin = new Thickness(0, first ? 2 : 14, 0, 6)
            };
            _i18nBlocks.Add(Tuple.Create(tb, sectionKey));
            host.Children.Add(tb);
        }

        private void AddFlatOptionRow(StackPanel host, string labelKey, string desc, FrameworkElement control, bool topBorder)
        {
            var border = new Border
            {
                BorderBrush = BrushFromHex("#E4DCCE"),
                BorderThickness = new Thickness(0, topBorder ? 1 : 0, 0, 1),
                Padding = new Thickness(2, 9, 2, 9)
            };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(258) });

            var labelStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
            var lbl = new TextBlock
            {
                Text = LauncherI18n.Tr(labelKey),
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = BrushFromHex("#182230")
            };
            _optionLabelBlocks[labelKey] = lbl;
            labelStack.Children.Add(lbl);
            if (!string.IsNullOrEmpty(desc))
            {
                var descBlock = new TextBlock
                {
                    Text = LauncherI18n.Tr(desc),
                    FontSize = 11.5,
                    Foreground = BrushFromHex("#6B6357"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 2, 0, 0)
                };
                _i18nBlocks.Add(Tuple.Create(descBlock, desc));
                labelStack.Children.Add(descBlock);
            }
            Grid.SetColumn(labelStack, 0);
            grid.Children.Add(labelStack);

            control.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(control, 1);
            grid.Children.Add(control);

            border.Child = grid;
            host.Children.Add(border);
        }

        private void BuildWindow()
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("MainWindow.xaml"))
            {
                if (stream == null) throw new InvalidOperationException("Embedded MainWindow.xaml resource is missing.");
                using (var xr = XmlReader.Create(stream))
                    _window = (Window)XamlReader.Load(xr);
            }

            var work = SystemParameters.WorkArea;
            if (work.Width > 0 && work.Height > 0)
            {
                double maxW = work.Width * 0.92;
                double maxH = work.Height * 0.92;
                double fit = Math.Min(1.0, Math.Min(maxW / _window.Width, maxH / _window.Height));
                if (fit < 1.0)
                {
                    _window.Width = Math.Max(_window.MinWidth, Math.Round(_window.Width * fit));
                    _window.Height = Math.Max(_window.MinHeight, Math.Round(_window.Height * fit));
                }
            }

            _window.Icon = BitmapFrame.Create(new Uri(System.IO.Path.Combine(_assetsDir, "project-sword.ico"), UriKind.Absolute));
            _window.SourceInitialized += (s, e) => ApplyShellIcon();
            _window.ContentRendered += (s, e) => ApplyShellIcon();

            _rootGrid = (Grid)_window.FindName("RootGrid");
            _play = (Button)_window.FindName("Play");
            _playBtnText = (TextBlock)_window.FindName("PlayBtnText");
            _homePresetLabel = (TextBlock)_window.FindName("HomePresetLabel");
            _homePresetPs2 = (Button)_window.FindName("HomePresetPs2");
            _homePresetHd = (Button)_window.FindName("HomePresetHd");
            _homePresetHandheld = (Button)_window.FindName("HomePresetHandheld");
            _homePresetGeoRt = (Button)_window.FindName("HomePresetGeoRt");
            _settingsBtn = (Button)_window.FindName("Settings");
            _dataSavesBtn = (Button)_window.FindName("DataSavesBtn");
            _minimize = (Button)_window.FindName("Minimize");
            _maximize = (Button)_window.FindName("Maximize");
            _close = (Button)_window.FindName("Close");
            _dragBar = (Border)_window.FindName("DragBar");
            _homeLangCombo = (ComboBox)_window.FindName("HomeLangCombo");
            _homeGpuText = (TextBlock)_window.FindName("HomeGpuText");
            _regionTag = (TextBlock)_window.FindName("RegionTag");
            _regionSwitchBtn = (Button)_window.FindName("RegionSwitchBtn");
            _systemCheckLink = (Hyperlink)_window.FindName("SystemCheckLink");
            _systemCheckLinkText = (Run)_window.FindName("SystemCheckLinkText");

            _settingsPanel = (Grid)_window.FindName("SettingsPanel");
            _settingsRailTitle = (TextBlock)_window.FindName("SettingsRailTitle");
            _presetsRailTitle = (TextBlock)_window.FindName("PresetsRailTitle");
            _settingsHeaderTitle = (TextBlock)_window.FindName("SettingsHeaderTitle");
            _tabDisplay = (Button)_window.FindName("TabDisplay");
            _tabGraphics = (Button)_window.FindName("TabGraphics");
            _tabRtUpscaling = (Button)_window.FindName("TabRtUpscaling");
            _tabAudioQol = (Button)_window.FindName("TabAudioQol");
            _tabData = (Button)_window.FindName("TabData");
            _presetPs2 = (Button)_window.FindName("PresetPs2");
            _presetHd = (Button)_window.FindName("PresetHd");
            _presetHandheld = (Button)_window.FindName("PresetHandheld");
            _presetGeoRt = (Button)_window.FindName("PresetGeoRt");

            _displayTabView = (ScrollViewer)_window.FindName("DisplayTabView");
            _graphicsTabView = (ScrollViewer)_window.FindName("GraphicsTabView");
            _rtUpscalingTabView = (ScrollViewer)_window.FindName("RtUpscalingTabView");
            _audioQolTabView = (ScrollViewer)_window.FindName("AudioQolTabView");
            _dataTabView = (ScrollViewer)_window.FindName("DataTabView");

            _displayOptionsHost = (StackPanel)_window.FindName("DisplayOptionsHost");
            _graphicsOptionsHost = (StackPanel)_window.FindName("GraphicsOptionsHost");
            _rtUpscalingOptionsHost = (StackPanel)_window.FindName("RtUpscalingOptionsHost");
            _audioQolOptionsHost = (StackPanel)_window.FindName("AudioQolOptionsHost");
            _debugOptionsHost = (StackPanel)_window.FindName("DebugOptionsHost");
            _debugEnvBox = (TextBox)_window.FindName("DebugEnvBox");
            _optionsHint = (TextBlock)_window.FindName("OptionsHint");
            _upscalerStatusText = (TextBlock)_window.FindName("UpscalerStatusText");
            _downloadFsrBtn = (Button)_window.FindName("DownloadFsrBtn");
            _downloadDlssBtn = (Button)_window.FindName("DownloadDlssBtn");
            _hidePlaying = (CheckBox)_window.FindName("HidePlaying");
            _hidePlayingLabel = (TextBlock)_window.FindName("HidePlayingLabel");

            _dataInstallHeader = (TextBlock)_window.FindName("DataInstallHeader");
            _dataInstallDesc = (TextBlock)_window.FindName("DataInstallDesc");
            _regionSelectLabel = (TextBlock)_window.FindName("RegionSelectLabel");
            _regionStatusText = (TextBlock)_window.FindName("RegionStatusText");
            _regionCombo = (ComboBox)_window.FindName("RegionCombo");
            _dataSavesHeader = (TextBlock)_window.FindName("DataSavesHeader");
            _installGame = (Button)_window.FindName("InstallGame");
            _installFolder = (Button)_window.FindName("InstallFolder");
            _importSaves = (Button)_window.FindName("ImportSaves");
            _savesBtn = (Button)_window.FindName("Saves");
            _screenshotsBtn = (Button)_window.FindName("ScreenshotsBtn");
            _clearCacheBtn = (Button)_window.FindName("ClearCacheBtn");
            _logsBtn = (Button)_window.FindName("Logs");
            _runCompatFromDataBtn = (Button)_window.FindName("RunCompatFromDataBtn");
            _advancedExpander = (Expander)_window.FindName("AdvancedExpander");

            _resetDefaults = (Button)_window.FindName("ResetDefaults");
            _cancelSettings = (Button)_window.FindName("CancelSettings");
            _saveSettings = (Button)_window.FindName("SaveSettings");

            _compatPanel = (Grid)_window.FindName("CompatPanel");
            _compatKicker = (TextBlock)_window.FindName("CompatKicker");
            _compatTitle = (TextBlock)_window.FindName("CompatTitle");
            _compatBadge = (Border)_window.FindName("CompatBadge");
            _compatVerdict = (TextBlock)_window.FindName("CompatVerdict");
            _compatSummary = (TextBlock)_window.FindName("CompatSummary");
            _cardSysTitle = (TextBlock)_window.FindName("CardSysTitle");
            _cardSysBody = (TextBlock)_window.FindName("CardSysBody");
            _cardGpuTitle = (TextBlock)_window.FindName("CardGpuTitle");
            _cardGpuBody = (TextBlock)_window.FindName("CardGpuBody");
            _cardRenTitle = (TextBlock)_window.FindName("CardRenTitle");
            _cardRenBody = (TextBlock)_window.FindName("CardRenBody");
            _cardRtTitle = (TextBlock)_window.FindName("CardRtTitle");
            _cardRtBody = (TextBlock)_window.FindName("CardRtBody");
            _compatReport = (TextBox)_window.FindName("CompatReport");
            _copyCompatReport = (Button)_window.FindName("CopyCompatReport");
            _rerunCompatBtn = (Button)_window.FindName("RerunCompatBtn");
            _closeCompat = (Button)_window.FindName("CloseCompat");

            _installSourcePanel = (Grid)_window.FindName("InstallSourcePanel");
            _pickDiscImage = (Button)_window.FindName("PickDiscImage");
            _pickDiscFolder = (Button)_window.FindName("PickDiscFolder");
            _cancelInstallSource = (Button)_window.FindName("CancelInstallSource");
            _importSavePanel = (Grid)_window.FindName("ImportSavePanel");
            _pickSaveFile = (Button)_window.FindName("PickSaveFile");
            _pickSaveFolder = (Button)_window.FindName("PickSaveFolder");
            _cancelImportSave = (Button)_window.FindName("CancelImportSave");
            _busyPanel = (Grid)_window.FindName("BusyPanel");
            _sessionText = (TextBlock)_window.FindName("SessionText");
            _progressHint = (TextBlock)_window.FindName("ProgressHint");
            _installProgress = (ProgressBar)_window.FindName("InstallProgress");
            _statusDot = (Ellipse)_window.FindName("StatusDot");
            _statusText = (TextBlock)_window.FindName("StatusText");
            _configSummary = (TextBlock)_window.FindName("ConfigSummary");
            _updateBanner = (Button)_window.FindName("UpdateBanner");
            _repoLink = (Hyperlink)_window.FindName("RepoLink");
            _checkUpdatesLink = (Hyperlink)_window.FindName("CheckUpdatesLink");
            _versionLabel = (Run)_window.FindName("VersionLabel");

            if (!string.IsNullOrEmpty(_localVersion))
                _versionLabel.Text = "v" + _localVersion.TrimStart('v', 'V');
            else if (!string.IsNullOrEmpty(_localCommit))
                _versionLabel.Text = _localCommit;

            // Populate Home language dropdown
            foreach (string disp in LauncherI18n.LangDisplayNames)
                _homeLangCombo.Items.Add(new ComboBoxItem { Content = disp });
            int initLangIdx = Array.IndexOf(LauncherI18n.LangCodes, _settings["PS2X_LANG"]);
            _syncingLangCombo = true;
            _homeLangCombo.SelectedIndex = initLangIdx >= 0 ? initLangIdx : 0;
            _syncingLangCombo = false;
            _homeLangCombo.SelectionChanged += (s, e) =>
            {
                if (_syncingLangCombo || _homeLangCombo.SelectedIndex < 0) return;
                string code = LauncherI18n.LangCodes[_homeLangCombo.SelectedIndex];
                _settings["PS2X_LANG"] = code;
                LauncherI18n.SetLangSetting(code);
                if (_optionControls.ContainsKey("PS2X_LANG"))
                {
                    _syncingLangCombo = true;
                    _optionControls["PS2X_LANG"].SelectedIndex = _homeLangCombo.SelectedIndex;
                    _syncingLangCombo = false;
                }
                ApplyLocalization();
                try { SavePreferences(); } catch { }
            };

            // Build Flat Hairline Option Rows inside each Tab
            var seenFirst = new HashSet<string>();
            Style toggleStyle = (Style)_window.FindResource("ToggleSwitch");
            foreach (var spec in OptionSpecs)
            {
                StackPanel host = spec.Tab == "Graphics" ? _graphicsOptionsHost :
                                  spec.Tab == "RtUpscaling" ? _rtUpscalingOptionsHost :
                                  spec.Tab == "AudioQol" ? _audioQolOptionsHost :
                                  spec.Tab == "Debug" ? _debugOptionsHost : _displayOptionsHost;
                bool isFirst = seenFirst.Add(spec.Tab);
                if (!string.IsNullOrEmpty(spec.Section))
                    AddSectionHeader(host, spec.Section, isFirst);

                var combo = new ComboBox();
                AutomationProperties.SetName(combo, spec.Label);
                foreach (string s in spec.Shown) combo.Items.Add(new ComboBoxItem { Content = s });
                int idx = Array.IndexOf(spec.Values, _settings[spec.Key]);
                combo.SelectedIndex = idx >= 0 ? idx : 0;
                _optionControls[spec.Key] = combo;

                bool isBoolToggle = spec.Values.Length == 2 && spec.Shown.Length == 2 &&
                    spec.Shown[0].StartsWith("Off", StringComparison.OrdinalIgnoreCase) &&
                    spec.Shown[1].StartsWith("On", StringComparison.OrdinalIgnoreCase);

                if (isBoolToggle)
                {
                    var stateLbl = new TextBlock
                    {
                        Text = LauncherI18n.Tr(spec.Shown[combo.SelectedIndex]),
                        FontSize = 12.5,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = BrushFromHex(combo.SelectedIndex == 1 ? "#182230" : "#7B7265"),
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, 0, 12, 0)
                    };
                    var toggle = new CheckBox
                    {
                        Style = toggleStyle,
                        IsChecked = combo.SelectedIndex == 1
                    };
                    AutomationProperties.SetName(toggle, spec.Label);
                    var capturedSpec = spec;
                    var capturedCombo = combo;
                    var capturedToggle = toggle;
                    var capturedLbl = stateLbl;
                    bool syncingToggle = false;

                    toggle.Checked += (s, e) =>
                    {
                        if (syncingToggle) return;
                        syncingToggle = true;
                        capturedCombo.SelectedIndex = 1;
                        capturedLbl.Text = LauncherI18n.Tr(capturedSpec.Shown[1]);
                        capturedLbl.Foreground = BrushFromHex("#182230");
                        syncingToggle = false;
                    };
                    toggle.Unchecked += (s, e) =>
                    {
                        if (syncingToggle) return;
                        syncingToggle = true;
                        capturedCombo.SelectedIndex = 0;
                        capturedLbl.Text = LauncherI18n.Tr(capturedSpec.Shown[0]);
                        capturedLbl.Foreground = BrushFromHex("#7B7265");
                        syncingToggle = false;
                    };
                    combo.SelectionChanged += (s, e) =>
                    {
                        if (syncingToggle) return;
                        syncingToggle = true;
                        bool on = capturedCombo.SelectedIndex == 1;
                        capturedToggle.IsChecked = on;
                        capturedLbl.Text = LauncherI18n.Tr(capturedSpec.Shown[on ? 1 : 0]);
                        capturedLbl.Foreground = BrushFromHex(on ? "#182230" : "#7B7265");
                        syncingToggle = false;
                    };
                    combo.IsEnabledChanged += (s, e) =>
                    {
                        bool en = capturedCombo.IsEnabled;
                        capturedToggle.IsEnabled = en;
                        capturedLbl.Opacity = en ? 1.0 : 0.45;
                    };

                    var rowRight = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    rowRight.Children.Add(stateLbl);
                    rowRight.Children.Add(toggle);
                    _optionToggles[spec.Key] = toggle;
                    _optionToggleLabels[spec.Key] = stateLbl;
                    AddFlatOptionRow(host, spec.Label, spec.Description, rowRight, !string.IsNullOrEmpty(spec.Section) || isFirst);
                }
                else
                {
                    AddFlatOptionRow(host, spec.Label, spec.Description, combo, !string.IsNullOrEmpty(spec.Section) || isFirst);
                }

                if (spec.Key == "PS2X_GS_BACKEND")
                {
                    _gpuCombo = new ComboBox();
                    AutomationProperties.SetName(_gpuCombo, "Graphics adapter (GPU)");
                    _gpuCombo.Items.Add(new ComboBoxItem { Content = LauncherI18n.Tr("Auto (Recommended)") });
                    SyncGpuComboSelection();
                    AddFlatOptionRow(host, "Graphics adapter (GPU)", "Choose which Vulkan GPU runs Geo renderer and paraLLEl-GS.", _gpuCombo, false);
                }
            }

            if (_optionControls.ContainsKey("PS2X_LANG"))
            {
                _optionControls["PS2X_LANG"].SelectionChanged += (s, e) =>
                {
                    if (_syncingLangCombo) return;
                    int idx = _optionControls["PS2X_LANG"].SelectedIndex;
                    if (idx < 0 || idx >= LauncherI18n.LangCodes.Length) return;
                    _syncingLangCombo = true;
                    _homeLangCombo.SelectedIndex = idx;
                    _syncingLangCombo = false;
                    LauncherI18n.SetLangSetting(LauncherI18n.LangCodes[idx]);
                    ApplyLocalization();
                };
            }

            if (_downloadFsrBtn != null) _downloadFsrBtn.Click += delegate { StartUpscalerDownload(false); };
            if (_downloadDlssBtn != null) _downloadDlssBtn.Click += delegate { StartUpscalerDownload(true); };
            UpdateUpscalerStatus();

            _tabDisplay.Click += (s, e) => SelectSettingsTab(0);
            _tabGraphics.Click += (s, e) => SelectSettingsTab(1);
            _tabRtUpscaling.Click += (s, e) => SelectSettingsTab(2);
            _tabAudioQol.Click += (s, e) => SelectSettingsTab(3);
            _tabData.Click += (s, e) => SelectSettingsTab(4);

            _presetPs2.Click += (s, e) => ApplyPresetToControls("ps2");
            _presetHd.Click += (s, e) => ApplyPresetToControls("hd");
            _presetHandheld.Click += (s, e) => ApplyPresetToControls("handheld");
            _presetGeoRt.Click += (s, e) => ApplyPresetToControls("geort");

            if (_homePresetPs2 != null) _homePresetPs2.Click += (s, e) => ApplyHomePreset("ps2");
            if (_homePresetHd != null) _homePresetHd.Click += (s, e) => ApplyHomePreset("hd");
            if (_homePresetHandheld != null) _homePresetHandheld.Click += (s, e) => ApplyHomePreset("handheld");
            if (_homePresetGeoRt != null) _homePresetGeoRt.Click += (s, e) => ApplyHomePreset("geort");

            _resetDefaults.Click += (s, e) =>
            {
                _geoBackup.Clear();
                foreach (var spec in OptionSpecs)
                {
                    int idx = Array.IndexOf(spec.Values, spec.Default);
                    _optionControls[spec.Key].SelectedIndex = idx >= 0 ? idx : 0;
                }
                _hidePlaying.IsChecked = true;
                _debugEnvBox.Text = "";
                _selectedGpu = "auto";
                if (_gpuCombo != null) _gpuCombo.SelectedIndex = 0;
                _lastNativeRenderer = _optionControls["PS2X_GS_BACKEND"].SelectedIndex == 0;
                UpdateOptionAvailability();
            };

            _optionControls["PS2X_GS_BACKEND"].SelectionChanged += (s, e) => UpdateOptionAvailability();
            _optionControls["PS2X_ASPECT"].SelectionChanged += (s, e) => UpdateOptionAvailability();
            _optionControls["PS2X_GSN_SCALE"].SelectionChanged += (s, e) => UpdateOptionAvailability();
            _optionControls["PS2X_PT_MODE"].SelectionChanged += (s, e) => UpdateOptionAvailability();
            _optionControls["PS2X_PT_DENOISER"].SelectionChanged += (s, e) => UpdateOptionAvailability();
            _optionControls["PS2X_UPSCALER"].SelectionChanged += (s, e) => UpdateOptionAvailability();
            _optionControls["PS2X_FRAME_GEN"].SelectionChanged += (s, e) => UpdateOptionAvailability();
            _optionControls["PS2X_UNIFIED_FPS"].SelectionChanged += (s, e) =>
            {
                if (!_updatingAvailability && _optionControls["PS2X_UNIFIED_FPS"].SelectedIndex >= 2 &&
                    _optionControls.ContainsKey("PS2X_FRAME_GEN") && _optionControls["PS2X_FRAME_GEN"].SelectedIndex != 0)
                {
                    _optionControls["PS2X_FRAME_GEN"].SelectedIndex = 0; // zero deadlock: >60 FPS auto-clears FG
                }
                UpdateOptionAvailability();
            };
            _lastNativeRenderer = _optionControls["PS2X_GS_BACKEND"].SelectedIndex == 0;
            UpdateOptionAvailability();

            if (_regionSwitchBtn != null)
            {
                _regionSwitchBtn.Click += (s, e) =>
                {
                    if (!(IsRegionInstalled(false) && IsRegionInstalled(true))) return;
                    _selectedRegion = ResolveActiveIsJp() ? "us" : "jp";
                    try { SavePreferences(); } catch { }
                    UpdateReadyStatus();
                };
            }
            if (_regionCombo != null)
            {
                _regionCombo.SelectionChanged += (s, e) =>
                {
                    if (_syncingRegionCombo) return;
                    var item = _regionCombo.SelectedItem as ComboBoxItem;
                    if (item == null || !item.IsEnabled) return;
                    string tag = Convert.ToString(item.Tag);
                    if (tag == "us" || tag == "jp")
                    {
                        _selectedRegion = tag;
                        try { SavePreferences(); } catch { }
                        UpdateReadyStatus();
                    }
                };
            }

            _play.Click += (s, e) => StartGame();
            _settingsBtn.Click += (s, e) => OpenSettingsModal(0);
            _dataSavesBtn.Click += (s, e) => OpenSettingsModal(4);
            _installGame.Click += (s, e) => PickAndInstallImage();
            _installFolder.Click += (s, e) => PickAndInstallFolder();
            _pickDiscImage.Click += (s, e) => PickAndInstallImage();
            _pickDiscFolder.Click += (s, e) => PickAndInstallFolder();
            _cancelInstallSource.Click += (s, e) => _installSourcePanel.Visibility = Visibility.Collapsed;

            _importSaves.Click += (s, e) => { if (!_busy) { _settingsPanel.Visibility = Visibility.Collapsed; _importSavePanel.Visibility = Visibility.Visible; } };
            _cancelImportSave.Click += (s, e) => { _importSavePanel.Visibility = Visibility.Collapsed; _settingsPanel.Visibility = Visibility.Visible; };
            _pickSaveFile.Click += (s, e) =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog
                {
                    Title = "Select a PS2 / PCSX2 Memory Card or Save File (SLUS-21567 / SLPM-66646)",
                    Filter = "All supported PS2 saves (*.ps2;*.psu;*.mcd;*.bin)|*.ps2;*.psu;*.mcd;*.bin|All files (*.*)|*.*"
                };
                if (dlg.ShowDialog(_window) == true) ImportPs2SavesFromPath(dlg.FileName);
            };
            _pickSaveFolder.Click += (s, e) =>
            {
                using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
                {
                    dlg.Description = "Select a PCSX2 Folder Memory Card or a BASLUS-21567 / BISLPM-66646 save folder";
                    dlg.ShowNewFolderButton = false;
                    if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                        ImportPs2SavesFromPath(dlg.SelectedPath);
                }
            };

            _saveSettings.Click += (s, e) =>
            {
                try
                {
                    foreach (var spec in OptionSpecs)
                        _settings[spec.Key] = spec.Values[_optionControls[spec.Key].SelectedIndex];
                    if (_gpuCombo != null && _gpuCombo.SelectedIndex >= 0 && _gpuCombo.SelectedIndex < _gpuValues.Count)
                        _selectedGpu = _gpuValues[_gpuCombo.SelectedIndex];
                    _hideWhilePlaying = _hidePlaying.IsChecked == true;
                    _debugEnvText = _debugEnvBox.Text ?? "";
                    LauncherI18n.SetLangSetting(_settings["PS2X_LANG"]);
                    SavePreferences();
                    ApplyLocalization();
                    _settingsPanel.Visibility = Visibility.Collapsed;
                }
                catch (Exception ex) { ShowError(ex.Message); }
            };
            _cancelSettings.Click += (s, e) =>
            {
                LauncherI18n.SetLangSetting(_settings["PS2X_LANG"]);
                int savedLangIdx = Array.IndexOf(LauncherI18n.LangCodes, _settings["PS2X_LANG"]);
                _syncingLangCombo = true;
                _homeLangCombo.SelectedIndex = savedLangIdx >= 0 ? savedLangIdx : 0;
                _syncingLangCombo = false;
                ApplyLocalization();
                _settingsPanel.Visibility = Visibility.Collapsed;
            };

            _logsBtn.Click += (s, e) => Process.Start(new ProcessStartInfo("explorer.exe", "\"" + _dataDir + "\"") { UseShellExecute = true });
            _savesBtn.Click += (s, e) =>
            {
                string cards = GetSaveCardRoot();
                if (Directory.Exists(cards)) Process.Start(new ProcessStartInfo("explorer.exe", "\"" + cards + "\"") { UseShellExecute = true });
                else ShowError("The save folder has not been created yet.");
            };
            _screenshotsBtn.Click += (s, e) =>
            {
                string dir = GetScreenshotsDir();
                Directory.CreateDirectory(dir);
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true });
            };
            _clearCacheBtn.Click += (s, e) => ClearShaderCache();
            _runCompatFromDataBtn.Click += (s, e) => { _settingsPanel.Visibility = Visibility.Collapsed; RunSystemCompatibilityCheck(); };

            _repoLink.RequestNavigate += (s, e) => { Process.Start(new ProcessStartInfo(_repoUrl) { UseShellExecute = true }); e.Handled = true; };
            if (_underRecompLauncher)
            {
                _checkUpdatesLink.Inlines.Clear();
                _checkUpdatesLink.Inlines.Add("Managed by RecompLauncher");
                _checkUpdatesLink.IsEnabled = false;
                _updateBanner.Visibility = Visibility.Collapsed;
            }
            else
            {
                _checkUpdatesLink.Click += (s, e) => StartUpdateCheck(true);
                _updateBanner.Click += (s, e) => ShowUpdatePrompt();
            }

            _minimize.Click += (s, e) => _window.WindowState = WindowState.Minimized;
            _maximize.Click += (s, e) => ToggleMaximize();
            _close.Click += (s, e) => _window.Close();
            _window.StateChanged += (s, e) =>
            {
                bool isMax = _window.WindowState == WindowState.Maximized;
                _maximize.Content = isMax ? "\u2750" : "\u25A1";
                _rootGrid.Margin = isMax ? new Thickness(7) : new Thickness(0);
            };
            _dragBar.MouseLeftButtonDown += HandleDragStripMouseDown;

            _systemCheckLink.Click += (s, e) => RunSystemCompatibilityCheck();
            _rerunCompatBtn.Click += (s, e) => RunSystemCompatibilityCheck();
            _closeCompat.Click += (s, e) => _compatPanel.Visibility = Visibility.Collapsed;
            _copyCompatReport.Click += (s, e) =>
            {
                try { Clipboard.SetText(_compatReport.Text ?? ""); _copyCompatReport.Content = LauncherI18n.Tr("Copied!"); }
                catch { }
            };

            _window.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    if (_settingsPanel.Visibility == Visibility.Visible) _cancelSettings.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if (_installSourcePanel.Visibility == Visibility.Visible) _installSourcePanel.Visibility = Visibility.Collapsed;
                    if (_importSavePanel.Visibility == Visibility.Visible) _importSavePanel.Visibility = Visibility.Collapsed;
                    if (_compatPanel.Visibility == Visibility.Visible) _compatPanel.Visibility = Visibility.Collapsed;
                }
            };

            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            _timer.Tick += (s, e) => PollStatus();

            _window.Closed += (s, e) =>
            {
                _timer.Stop();
                if (_shellSmallIcon != IntPtr.Zero) { NativeMethods.DestroyIcon(_shellSmallIcon); _shellSmallIcon = IntPtr.Zero; }
                if (_shellLargeIcon != IntPtr.Zero) { NativeMethods.DestroyIcon(_shellLargeIcon); _shellLargeIcon = IntPtr.Zero; }
                Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
            };

            ApplyLocalization();
            ProbeAvailableGpusAsync();
        }

        private void RunSystemCompatibilityCheck()
        {
            _copyCompatReport.Content = LauncherI18n.Tr("Copy Full Report");
            _compatVerdict.Text = "CHECKING...";
            _compatBadge.Background = BrushFromHex("#EFE9DC");
            _compatBadge.BorderBrush = BrushFromHex("#C8B9A2");
            _compatVerdict.Foreground = BrushFromHex("#48505C");
            _compatSummary.Text = "Probing OS, CPU instructions, memory, and Vulkan graphics capabilities...";
            _cardSysBody.Text = _cardGpuBody.Text = _cardRenBody.Text = _cardRtBody.Text = "Checking...";
            _compatReport.Text = "Running diagnostics...";
            _compatPanel.Visibility = Visibility.Visible;

            string probeExe = null;
            if (File.Exists(_runnerSource)) probeExe = _runnerSource;
            else
            {
                string jpPackaged = System.IO.Path.Combine(_runnerDirectory, "ps2EntryRunner_jp.exe");
                string jpDev = @"C:\sfexa\PS2Recomp\out\build-clang-jp\ps2xRuntime\ps2EntryRunner_jp.exe";
                if (File.Exists(jpPackaged)) probeExe = jpPackaged;
                else if (File.Exists(jpDev)) probeExe = jpDev;
            }

            System.Threading.Tasks.Task.Run(() =>
            {
                var lines = new List<string>();
                var fails = new List<string>();
                var warns = new List<string>();
                var sysCard = new List<string>();
                var gpuCard = new List<string>();
                var renCard = new List<string>();
                var rtCard = new List<string>();

                lines.Add("=== System ===");
                bool is64 = Environment.Is64BitOperatingSystem;
                lines.Add((is64 ? "[OK]   " : "[FAIL] ") + "OS: " + Environment.OSVersion.VersionString + (is64 ? " (64-bit)" : " (32-bit)"));
                sysCard.Add((is64 ? "OK   " : "FAIL ") + "Windows " + (is64 ? "64-bit" : "32-bit"));
                if (!is64) fails.Add("64-bit Windows is required.");

                bool hasAvx2 = false;
                try { hasAvx2 = NativeMethods.IsProcessorFeaturePresent(40); } catch { }
                lines.Add((hasAvx2 ? "[OK]   " : "[FAIL] ") + "CPU AVX2: " + (hasAvx2 ? "Supported" : "Not supported") + " (" + Environment.ProcessorCount + " logical cores)");
                sysCard.Add((hasAvx2 ? "OK   " : "FAIL ") + "AVX2 (" + Environment.ProcessorCount + " threads)");
                if (!hasAvx2) fails.Add("CPU does not support AVX2 instructions.");

                double totalGb = 0;
                try
                {
                    var mem = new NativeMethods.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(NativeMethods.MEMORYSTATUSEX)) };
                    if (NativeMethods.GlobalMemoryStatusEx(ref mem))
                        totalGb = mem.ullTotalPhys / (1024.0 * 1024.0 * 1024.0);
                }
                catch { }
                if (totalGb > 0)
                {
                    bool lowRam = totalGb < 7.5;
                    bool critRam = totalGb < 3.5;
                    string ramStr = string.Format(System.Globalization.CultureInfo.InvariantCulture, "RAM: {0:0.0} GB", totalGb);
                    lines.Add((critRam ? "[FAIL] " : lowRam ? "[WARN] " : "[OK]   ") + ramStr);
                    sysCard.Add((critRam ? "FAIL " : lowRam ? "WARN " : "OK   ") + ramStr);
                    if (critRam) fails.Add("Less than 4 GB RAM detected.");
                    else if (lowRam) warns.Add("Less than 8 GB RAM: stick to 1x-2x scale.");
                }

                IntPtr vkLib = NativeMethods.LoadLibraryW("vulkan-1.dll");
                bool hasVkDll = vkLib != IntPtr.Zero;
                if (hasVkDll) NativeMethods.FreeLibrary(vkLib);
                lines.Add((hasVkDll ? "[OK]   " : "[FAIL] ") + "Vulkan Loader: " + (hasVkDll ? "Installed (vulkan-1.dll)" : "Not found"));
                sysCard.Add((hasVkDll ? "OK   " : "FAIL ") + "Vulkan Loader (vulkan-1.dll)");
                if (!hasVkDll) fails.Add("Vulkan driver (vulkan-1.dll) is not installed.");

                if (hasAvx2 && hasVkDll && !string.IsNullOrEmpty(probeExe))
                {
                    try
                    {
                        var psi = new ProcessStartInfo(probeExe, "--check-gpu")
                        {
                            UseShellExecute = false,
                            RedirectStandardOutput = true,
                            RedirectStandardError = true,
                            CreateNoWindow = true,
                            WorkingDirectory = System.IO.Path.GetDirectoryName(probeExe)
                        };
                        if (!string.IsNullOrWhiteSpace(_selectedGpu) && !string.Equals(_selectedGpu, "auto", StringComparison.OrdinalIgnoreCase))
                            psi.EnvironmentVariables["PS2X_VK_GPU"] = _selectedGpu.Trim();
                        else
                            psi.EnvironmentVariables.Remove("PS2X_VK_GPU");
                        var kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        using (var p = Process.Start(psi))
                        {
                            string stdout = p.StandardOutput.ReadToEnd();
                            if (!p.WaitForExit(8000)) { try { p.Kill(); } catch { } }
                            foreach (string raw in stdout.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                            {
                                int eq = raw.IndexOf('=');
                                if (eq > 0) kv[raw.Substring(0, eq).Trim()] = raw.Substring(eq + 1).Trim();
                            }
                        }

                        var detectedGpus = new List<string>();
                        int gpuCount = 0;
                        if (kv.ContainsKey("GPU_COUNT")) int.TryParse(kv["GPU_COUNT"], out gpuCount);
                        for (int gi = 0; gi < gpuCount; gi++)
                        {
                            string gVal;
                            if (kv.TryGetValue("GPU_" + gi, out gVal) && !string.IsNullOrWhiteSpace(gVal))
                                detectedGpus.Add(gVal);
                        }

                        lines.Add("");
                        lines.Add("=== Graphics & Renderers ===");

                        string vkOk;
                        if (kv.TryGetValue("VK_OK", out vkOk) && vkOk == "1")
                        {
                            string gpu = kv.ContainsKey("GPU_NAME") ? kv["GPU_NAME"] : "Unknown GPU";
                            string devType = kv.ContainsKey("DEVICE_TYPE") ? kv["DEVICE_TYPE"] : "";
                            bool isSoftwareCpu = string.Equals(devType, "CPU", StringComparison.OrdinalIgnoreCase) ||
                                                 gpu.IndexOf("llvmpipe", StringComparison.OrdinalIgnoreCase) >= 0;
                            string api = kv.ContainsKey("VK_API") ? kv["VK_API"] : "1.2";
                            string gpuApiVer = kv.ContainsKey("GPU_API_VERSION") ? kv["GPU_API_VERSION"] : api;
                            string drvName = kv.ContainsKey("DRIVER_NAME") ? kv["DRIVER_NAME"] : "";
                            string drvInfo = kv.ContainsKey("DRIVER_INFO") ? kv["DRIVER_INFO"] : "";
                            string drvVer = kv.ContainsKey("DRIVER_VERSION") ? kv["DRIVER_VERSION"] : "";
                            bool hasOut = kv.ContainsKey("HAS_OUTPUT") && kv["HAS_OUTPUT"] == "1";
                            bool dynRop = kv.ContainsKey("DYNAMIC_ROP") && kv["DYNAMIC_ROP"] == "1";
                            bool dualSrc = kv.ContainsKey("DUAL_SRC_BLEND") && kv["DUAL_SRC_BLEND"] == "1";
                            bool sharedQ = kv.ContainsKey("SHARED_QUEUE") && kv["SHARED_QUEUE"] == "1";
                            string msaa = kv.ContainsKey("MAX_MSAA") ? kv["MAX_MSAA"] : "1";
                            string aniso = kv.ContainsKey("MAX_ANISO") ? kv["MAX_ANISO"] : "1";
                            bool hasRt = kv.ContainsKey("RAY_TRACING") && kv["RAY_TRACING"] == "1";
                            bool hasBindless = kv.ContainsKey("BINDLESS") && kv["BINDLESS"] == "1";
                            string vendorId = kv.ContainsKey("VENDOR_ID") ? kv["VENDOR_ID"] : "";
                            long vramMb = 0;
                            if (kv.ContainsKey("VRAM_MB")) long.TryParse(kv["VRAM_MB"], out vramMb);

                            bool isNvidia = string.Equals(vendorId, "0x10DE", StringComparison.OrdinalIgnoreCase) || gpu.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0;
                            bool isAmd = string.Equals(vendorId, "0x1002", StringComparison.OrdinalIgnoreCase) || gpu.IndexOf("AMD", StringComparison.OrdinalIgnoreCase) >= 0 || gpu.IndexOf("Radeon", StringComparison.OrdinalIgnoreCase) >= 0;
                            bool isRtx = isNvidia && (gpu.IndexOf("RTX", StringComparison.OrdinalIgnoreCase) >= 0 || Regex.IsMatch(gpu, @"\b(A[2456]\d{3}|L40|L4)\b", RegexOptions.IgnoreCase));
                            bool isRtx50 = isNvidia && (Regex.IsMatch(gpu, @"RTX\s*50\d{2}", RegexOptions.IgnoreCase) || gpu.IndexOf("Blackwell", StringComparison.OrdinalIgnoreCase) >= 0);
                            bool isRtx40 = isNvidia && (Regex.IsMatch(gpu, @"RTX\s*40\d{2}", RegexOptions.IgnoreCase) || Regex.IsMatch(gpu, @"RTX\s*\d{4}\s*Ada", RegexOptions.IgnoreCase));
                            bool isAmdRdna4 = isAmd && Regex.IsMatch(gpu, @"RX\s*9\d{3}", RegexOptions.IgnoreCase);

                            string vramStr = vramMb > 0 ? string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.0} GB VRAM", vramMb / 1024.0) : "";
                            string drvLine = !string.IsNullOrEmpty(drvInfo) ? drvInfo : (!string.IsNullOrEmpty(drvVer) ? drvVer : drvName);

                            gpuCard.Add(gpu);
                            gpuCard.Add((!string.IsNullOrEmpty(devType) ? devType + " · " : "") + vramStr);
                            gpuCard.Add("Vulkan " + gpuApiVer + (string.IsNullOrEmpty(drvLine) ? "" : " · " + drvLine));
                            gpuCard.Add(hasOut ? (sharedQ ? "WARN Shared single queue" : "OK   Dedicated render + present") : "FAIL No swapchain");

                            lines.Add((isSoftwareCpu ? "[WARN] " : "[OK]   ") + "Selected GPU: " + gpu + (string.IsNullOrEmpty(vramStr) ? "" : " (" + devType + ", " + vramStr + ")"));
                            lines.Add((api == "1.3" ? "[OK]   " : "[WARN] ") + "Driver & API: " + drvName + " " + drvLine + " — Vulkan " + gpuApiVer);
                            if (isSoftwareCpu) warns.Add("Software CPU Vulkan renderer active.");
                            if (api == "1.2") warns.Add("Driver supports Vulkan 1.2 (KHR fallback).");
                            if (!hasOut) fails.Add("GPU does not expose a Vulkan swapchain.");
                            else if (sharedQ) warns.Add("Single graphics queue: recommended 1x-2x scale.");

                            bool geoOk = dualSrc;
                            renCard.Add(geoOk ? ("OK   Geo Renderer (MSAA " + msaa + "x, AF " + aniso + "x)") : "WARN Geo Renderer unavailable");
                            renCard.Add(dynRop ? "OK   Dynamic ROP state" : "INFO Static pipeline mode");
                            renCard.Add("OK   paraLLEl-GS (<= 16:9)");
                            renCard.Add("INFO " + Math.Max(1, detectedGpus.Count) + " Vulkan device(s) detected");

                            lines.Add((geoOk ? "[OK]   " : "[WARN] ") + "Geo Renderer: " + (geoOk ? ("Supported (MSAA " + msaa + "x, AF " + aniso + "x)") : "Unsupported (fallback paraLLEl-GS)"));
                            lines.Add("[OK]   paraLLEl-GS: Supported");

                            string upDir = UpscalerDir();
                            bool hasFsrDll = File.Exists(System.IO.Path.Combine(upDir, "amd_fidelityfx_loader_vk.dll")) &&
                                             File.Exists(System.IO.Path.Combine(upDir, "amd_fidelityfx_upscaler_vk.dll"));
                            bool hasDlssDll = File.Exists(System.IO.Path.Combine(upDir, "sl.interposer.dll")) &&
                                              File.Exists(System.IO.Path.Combine(upDir, "nvngx_dlss.dll"));
                            bool hasRrDll = File.Exists(System.IO.Path.Combine(upDir, "sl.dlss_d.dll")) &&
                                            File.Exists(System.IO.Path.Combine(upDir, "nvngx_dlssd.dll"));
                            bool hasFgDll = File.Exists(System.IO.Path.Combine(upDir, "sl.dlss_g.dll")) &&
                                            File.Exists(System.IO.Path.Combine(upDir, "nvngx_dlssg.dll"));

                            bool hagsEnabled = false;
                            try
                            {
                                object hagsVal = Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", null);
                                if (hagsVal != null) hagsEnabled = Convert.ToInt32(hagsVal) == 2;
                            }
                            catch { }

                            bool rtReady = geoOk && hasRt && hasBindless && !isSoftwareCpu;
                            string fsrVer = isAmdRdna4 ? "FSR 4.1.2" : "FSR 3.1.6";
                            rtCard.Add(rtReady ? "OK   Geo RT (Ray Query + Bindless)" : "INFO Geo RT not supported");
                            rtCard.Add("OK   AMD " + fsrVer + (hasFsrDll ? " [Installed]" : " [Download]"));
                            rtCard.Add(isRtx ? ("OK   DLSS 4.5" + (hasRrDll ? " + RR" : "") + (hasDlssDll ? " [Installed]" : " [Download]")) : "INFO NVIDIA DLSS (RTX only)");
                            if (isRtx50)
                            {
                                rtCard.Add((hagsEnabled ? "OK   " : "WARN ") + "DLSS MFG 4x" + (hasFgDll ? " [Installed]" : " [Download]"));
                                if (!hagsEnabled) warns.Add("Windows HAGS is OFF (required for DLSS Frame Generation).");
                            }
                            else if (isRtx40)
                            {
                                rtCard.Add((hagsEnabled ? "OK   " : "WARN ") + "DLSS FG 2x" + (hasFgDll ? " [Installed]" : " [Download]"));
                                if (!hagsEnabled) warns.Add("Windows HAGS is OFF (required for DLSS Frame Generation).");
                            }
                            else
                            {
                                rtCard.Add("INFO Frame Gen (RTX 40/50 only)");
                            }

                            lines.Add("");
                            lines.Add("=== Ray Tracing, Upscalers & Frame Generation ===");
                            lines.Add((rtReady ? "[OK]   " : "[INFO] ") + "Geo RT: " + (rtReady ? "Supported" : "Not supported"));
                            lines.Add("[OK]   AMD " + fsrVer + " [" + (hasFsrDll ? "Installed" : "Not downloaded") + "]");
                            lines.Add((isRtx ? "[OK]   " : "[INFO] ") + "NVIDIA DLSS: " + (isRtx ? ("DLSS 4.5 [" + (hasDlssDll ? "Installed" : "Not downloaded") + "]") : "RTX only"));
                        }
                        else
                        {
                            string err = kv.ContainsKey("VK_ERROR") ? kv["VK_ERROR"] : "No compatible Vulkan 1.2+ GPU detected.";
                            lines.Add("[FAIL] Vulkan GPU: " + err);
                            gpuCard.Add("FAIL " + err);
                            renCard.Add("FAIL No compatible GPU");
                            rtCard.Add("INFO Unavailable");
                            fails.Add(err);
                        }
                    }
                    catch (Exception ex)
                    {
                        lines.Add("[WARN] GPU probe failed: " + ex.Message);
                        gpuCard.Add("WARN Probe failed");
                        warns.Add("Could not complete GPU probe: " + ex.Message);
                    }
                }
                else
                {
                    gpuCard.Add("FAIL Runner executable missing");
                    renCard.Add("FAIL Unavailable");
                    rtCard.Add("INFO Unavailable");
                    fails.Add("Runner executable is missing.");
                }

                if (fails.Count > 0) { lines.Add(""); lines.Add("--- Blocking Issues ---"); foreach (string f in fails) lines.Add(" * " + f); }
                if (warns.Count > 0) { lines.Add(""); lines.Add("--- Notes ---"); foreach (string w in warns) lines.Add(" * " + w); }

                string reportText = string.Join(Environment.NewLine, lines);
                string sText = string.Join(Environment.NewLine, sysCard);
                string gText = string.Join(Environment.NewLine, gpuCard);
                string rText = string.Join(Environment.NewLine, renCard);
                string rtText = string.Join(Environment.NewLine, rtCard);

                _window.Dispatcher.Invoke(() =>
                {
                    _cardSysBody.Text = sText;
                    _cardGpuBody.Text = gText;
                    _cardRenBody.Text = rText;
                    _cardRtBody.Text = rtText;
                    _compatReport.Text = reportText;
                    if (fails.Count > 0)
                    {
                        _compatVerdict.Text = "NOT COMPATIBLE";
                        _compatBadge.Background = BrushFromHex("#FCE8E6");
                        _compatBadge.BorderBrush = BrushFromHex("#C6483E");
                        _compatVerdict.Foreground = BrushFromHex("#9E241C");
                        _compatSummary.Text = "Your system does not meet one or more mandatory requirements. See details below.";
                    }
                    else if (warns.Count > 0)
                    {
                        _compatVerdict.Text = "CONDITIONAL (OK)";
                        _compatBadge.Background = BrushFromHex("#FFF4DE");
                        _compatBadge.BorderBrush = BrushFromHex("#CC9230");
                        _compatVerdict.Foreground = BrushFromHex("#8E5C10");
                        _compatSummary.Text = "Your system can run Project Geo-Fortress with the notes listed below.";
                    }
                    else
                    {
                        _compatVerdict.Text = "COMPATIBLE (OK)";
                        _compatBadge.Background = BrushFromHex("#E4F2E8");
                        _compatBadge.BorderBrush = BrushFromHex("#4C9A63");
                        _compatVerdict.Foreground = BrushFromHex("#1F6E4A");
                        _compatSummary.Text = "All system requirements are met. Geo renderer and 60 FPS mode are fully supported.";
                    }
                });
            });
        }

        private void PickAndInstallImage()
        {
            if (_busy) return;
            if (IsGameInstalled()) { MessageBox.Show(_window, "Game data is already installed.", "Project Geo-Fortress"); return; }
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Select a disc backup image (NTSC-U SLUS-21567 / Undub or NTSC-J SLPM-66646)",
                Filter = "All supported disc images (*.iso;*.chd;*.bin;*.cue;*.img)|*.iso;*.chd;*.bin;*.cue;*.img|All files (*.*)|*.*"
            };
            if (dlg.ShowDialog(_window) == true) StartInstallFromPath(dlg.FileName);
        }

        private void PickAndInstallFolder()
        {
            if (_busy) return;
            if (IsGameInstalled()) { MessageBox.Show(_window, "Game data is already installed.", "Project Geo-Fortress"); return; }
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = "Select the folder containing extracted Shining Force EXA disc files";
                dlg.ShowNewFolderButton = false;
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                    StartInstallFromPath(dlg.SelectedPath);
            }
        }

        public int RunPrepareCli(string sourcePath)
        {
            string tempChdDir = null;
            try
            {
                if (IsGameInstalled()) { Console.WriteLine("progress 1 Already built"); Console.Out.Flush(); return 0; }
                if (string.IsNullOrWhiteSpace(sourcePath))
                {
                    Console.Error.WriteLine("Game files are missing. Please select your Shining Force EXA copy again.");
                    return 1;
                }
                string inputPath = System.IO.Path.GetFullPath(sourcePath);
                string targetDir = GetGameDataDir();
                string statusFile = System.IO.Path.Combine(_dataDir, "prepare_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".json");
                ExaDiscInstaller.ProgressBase = 0;
                ExaLauncherStatus.ProgressCallback = (fraction, message) =>
                {
                    Console.WriteLine("progress " + fraction.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " " + (message ?? ""));
                    Console.Out.Flush();
                };
                Console.WriteLine("progress 0.01 Checking Shining Force EXA disc copy...");
                Console.Out.Flush();

                if (Directory.Exists(inputPath))
                {
                    ExaDiscInstaller.InstallFolder(inputPath, targetDir, ExpectedElfSha256.ToLowerInvariant(), statusFile);
                }
                else
                {
                    if (string.Equals(System.IO.Path.GetExtension(inputPath), ".cue", StringComparison.OrdinalIgnoreCase))
                        inputPath = ResolveCueImage(inputPath);
                    bool isChd = false;
                    using (var fs = File.OpenRead(inputPath))
                    {
                        byte[] hdr = new byte[8];
                        if (fs.Read(hdr, 0, 8) == 8 && Encoding.ASCII.GetString(hdr) == "MComprHD") isChd = true;
                    }
                    if (isChd || string.Equals(System.IO.Path.GetExtension(inputPath), ".chd", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!isChd) throw new InvalidDataException("This file is not a valid CHD backup.");
                        if (Directory.Exists(targetDir)) throw new IOException("Game data already exists.");
                        string decoder = System.IO.Path.Combine(_launcherDir, "tools", "GeoChdTool.exe");
                        if (!File.Exists(decoder)) throw new FileNotFoundException("The bundled CHD decoder is missing.");
                        long chdBytes = QueryChdSize(decoder, inputPath);
                        string scratchBase = Environment.GetEnvironmentVariable("TEMP");
                        if (string.IsNullOrWhiteSpace(scratchBase) || !Directory.Exists(scratchBase))
                            scratchBase = System.IO.Path.GetDirectoryName(targetDir);
                        Directory.CreateDirectory(scratchBase);
                        var drive = new DriveInfo(System.IO.Path.GetPathRoot(scratchBase));
                        if (chdBytes > (long.MaxValue - 134217728L) / 2L || drive.AvailableFreeSpace < (chdBytes + 134217728L))
                            throw new IOException("Not enough free disk space for CHD decompression.");
                        tempChdDir = System.IO.Path.Combine(scratchBase, ".chd-" + Guid.NewGuid().ToString("N"));
                        Directory.CreateDirectory(tempChdDir);
                        string decodedPath = System.IO.Path.Combine(tempChdDir, "decoded.disc");
                        DecompressChd(decoder, inputPath, decodedPath, statusFile);
                        inputPath = decodedPath;
                        ExaDiscInstaller.ProgressBase = 35;
                    }
                    ExaDiscInstaller.Install(inputPath, targetDir, ExpectedElfSha256.ToLowerInvariant(), statusFile);
                }
                Console.WriteLine("progress 1 Ready");
                Console.Out.Flush();
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex.GetBaseException().Message); return 1; }
            finally
            {
                ExaLauncherStatus.ProgressCallback = null;
                if (tempChdDir != null && Directory.Exists(tempChdDir)) { try { Directory.Delete(tempChdDir, true); } catch { } }
            }
        }

        public int RunPlayCli()
        {
            try
            {
                SyncExternalSettingsToRuntime();
                SyncFromRunnerIni();
                if (string.Equals(Environment.GetEnvironmentVariable("RECOMPLAUNCHER_MODE"), "bigpicture", StringComparison.OrdinalIgnoreCase))
                {
                    var extIni = ReadRunnerSettings();
                    if (!extIni.ContainsKey("PS2X_WINDOW_MODE")) _settings["windowMode"] = "borderless";
                }
                bool isJp;
                string expectedHash;
                string elfPath = ResolveElfPath(out isJp, out expectedHash);
                string runnerExe = PrepareRunnerBinary(isJp);
                if (!File.Exists(elfPath)) { Console.Error.WriteLine("Game executable not found."); return 2; }
                if (_portable && !string.Equals(ComputeSha256Hex(elfPath), expectedHash, StringComparison.OrdinalIgnoreCase))
                {
                    Console.Error.WriteLine("Unsupported or corrupted game executable.");
                    return 2;
                }
                int exitCode = 0;
                while (true)
                {
                    RotateLogs();
                    string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
                    string logOut = System.IO.Path.Combine(_dataDir, "game_" + stamp + ".log");
                    string logErr = System.IO.Path.Combine(_dataDir, "game_" + stamp + ".err");
                    var psi = BuildRunnerStartInfo(runnerExe, elfPath);
                    using (var outWriter = new StreamWriter(logOut, false, Encoding.UTF8))
                    using (var errWriter = new StreamWriter(logErr, false, Encoding.UTF8))
                    using (var proc = new Process { StartInfo = psi })
                    {
                        proc.OutputDataReceived += (s, e) => { if (e.Data != null) lock (outWriter) { outWriter.WriteLine(e.Data); } };
                        proc.ErrorDataReceived += (s, e) =>
                        {
                            if (e.Data == null) return;
                            lock (errWriter) { errWriter.WriteLine(e.Data); }
                            lock (outWriter) { outWriter.WriteLine("[err] " + e.Data); }
                        };
                        if (!proc.Start()) throw new InvalidOperationException("Failed to start ps2EntryRunner.exe.");
                        proc.BeginOutputReadLine();
                        proc.BeginErrorReadLine();
                        proc.WaitForExit();
                        exitCode = proc.ExitCode;
                    }
                    SyncRunnerIniToRuntime(runnerExe);
                    if (exitCode == 75) continue;
                    break;
                }
                SyncRuntimeSettingsToExternal();
                return exitCode;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex.GetBaseException().Message); return 1; }
        }

        public int Run(bool renderOnly, bool renderSettings, bool renderCompat)
        {
            BuildWindow();
            if (renderOnly)
            {
                _window.Show();
                if (renderSettings) OpenSettingsModal(0);
                else if (renderCompat)
                {
                    RunSystemCompatibilityCheck();
                    // Let background GPU probe complete for clean render capture
                    var until = DateTime.UtcNow.AddMilliseconds(2200);
                    while (DateTime.UtcNow < until)
                    {
                        _window.Dispatcher.Invoke(DispatcherPriority.Background, new Action(delegate { }));
                        Thread.Sleep(40);
                    }
                }
                else
                {
                    var until = DateTime.UtcNow.AddMilliseconds(1200);
                    while (DateTime.UtcNow < until)
                    {
                        _window.Dispatcher.Invoke(DispatcherPriority.Background, new Action(delegate { }));
                        Thread.Sleep(40);
                    }
                }
                _window.UpdateLayout();
                var rtb = new RenderTargetBitmap((int)_window.ActualWidth, (int)_window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                rtb.Render((Visual)_window.Content);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(rtb));
                string outName = renderCompat ? "compat-panel.png" : renderSettings ? "settings-panel.png" : "prototype.png";
                using (var fs = File.Create(System.IO.Path.Combine(_dataDir, outName)))
                    enc.Save(fs);
                _window.Close();
                return 0;
            }

            _timer.Start();
            _window.ContentRendered += (s, e) => StartUpdateCheck(false);
            _window.Show();
            Dispatcher.Run();
            return 0;
        }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            bool checkOnly = false;
            bool renderOnly = false;
            bool renderSettings = false;
            bool renderCompat = false;
            bool prepareMode = false;
            bool playMode = false;
            string gameArg = null;
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (arg == "--check") checkOnly = true;
                else if (arg == "--render-only") renderOnly = true;
                else if (arg == "--render-settings") { renderOnly = true; renderSettings = true; }
                else if (arg == "--render-compat") { renderOnly = true; renderCompat = true; }
                else if (arg == "--prepare") prepareMode = true;
                else if (arg == "--play") playMode = true;
                else if (arg.StartsWith("--game=", StringComparison.OrdinalIgnoreCase)) gameArg = arg.Substring("--game=".Length);
                else if (string.Equals(arg, "--game", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) gameArg = args[++i];
            }

            string baseDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
            string launcherDir = baseDir;
            string rootDir = baseDir;
            if (Directory.Exists(System.IO.Path.Combine(baseDir, "launcher", "assets")))
            {
                launcherDir = System.IO.Path.Combine(baseDir, "launcher");
                rootDir = baseDir;
            }
            else if (Directory.Exists(System.IO.Path.Combine(baseDir, "assets")))
            {
                launcherDir = baseDir;
                rootDir = System.IO.Path.GetDirectoryName(baseDir);
            }

            if (prepareMode) return new LauncherApp(rootDir, launcherDir).RunPrepareCli(gameArg);
            if (playMode) return new LauncherApp(rootDir, launcherDir).RunPlayCli();

            try
            {
                string assetsDir = System.IO.Path.Combine(launcherDir, "assets");
                foreach (string asset in new[] { "launcher.ico", "project-sword.ico" })
                {
                    if (!File.Exists(System.IO.Path.Combine(assetsDir, asset)))
                        throw new FileNotFoundException("Launcher asset is missing: " + asset);
                }
                if (checkOnly) return 0;

                NativeMethods.SetCurrentProcessExplicitAppUserModelID("ProjectGeoFortress.Launcher");

                bool createdNew;
                using (var mutex = new Mutex(false, @"Local\GeoFortressLauncherUI", out createdNew))
                {
                    bool locked = false;
                    if (!renderOnly)
                    {
                        locked = mutex.WaitOne(0);
                        if (!locked)
                        {
                            MessageBox.Show("The launcher is already open.", "Project Geo-Fortress", MessageBoxButton.OK, MessageBoxImage.Information);
                            return 0;
                        }
                    }
                    try
                    {
                        var app = new LauncherApp(rootDir, launcherDir);
                        return app.Run(renderOnly, renderSettings, renderCompat);
                    }
                    finally
                    {
                        if (locked) mutex.ReleaseMutex();
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Project Geo-Fortress", MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
        }
    }
}
