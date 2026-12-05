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
        public string Tab; // Display, Graphics, Gameplay
        public string Key;
        public string Label;
        public string Description;
        public string[] Values;
        public string[] Shown;
        public string Default;
        public bool NativeOnly;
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
            new OptionSpec { Tab="Display", Key="PS2X_GS_BACKEND", Label="Renderer", Description="Native Vulkan Geo renderer or software-accurate paraLLEl-GS.", Values=new[]{"engine","parallel"}, Shown=new[]{"Geo renderer","paraLLEl-GS"}, Default="engine" },
            new OptionSpec { Tab="Display", Key="windowMode", Label="Display mode", Description="Borderless fullscreen or resizable desktop window.", Values=new[]{"windowed","borderless"}, Shown=new[]{"Windowed","Windowed fullscreen"}, Default="borderless" },
            new OptionSpec { Tab="Display", Key="PS2X_ASPECT", Label="Aspect ratio", Description="Native widescreen & ultrawide camera expansion (no stretching).", Values=new[]{"4:3","16:10","16:9","21:9","32:9"}, Shown=new[]{"4:3 - Original","16:10 - Widescreen","16:9 - Widescreen","21:9 - Ultrawide","32:9 - Super Ultrawide"}, Default="16:9" },
            new OptionSpec { Tab="Display", Key="PS2X_PRESENT_PACING", Label="VSync", Description="FIFO sync, low-latency Mailbox (no tearing), or Off (60 Hz timer / VRR).", Values=new[]{"vsync","mailbox","0"}, Shown=new[]{"On","Mailbox (fast)","Off (60 Hz timer)"}, Default="mailbox" },
            new OptionSpec { Tab="Display", Key="PS2X_PRESENT_FILTER", Label="Output filter", Description="Nearest-neighbor (sharp) or area-filtered (smooth) window scaling.", Values=new[]{"0","1"}, Shown=new[]{"Sharp","Smooth"}, Default="1" },
            // Graphics
            new OptionSpec { Tab="Graphics", Key="PS2X_GSN_SCALE", Label="Internal resolution", Description="3D render target scale multiplier (Geo renderer).", Values=new[]{"1","2","3","4","5","6","7","8","9","10"}, Shown=new[]{"1x - Native (~480p)","2x (~720p)","3x (~1080p)","4x (~1440p)","5x (~4K)","6x (~4K+)","7x (~5K)","8x (~6K)","9x (~7K)","10x (~8K)"}, Default="1", NativeOnly=true },
            new OptionSpec { Tab="Graphics", Key="PS2X_GSN_MSAA", Label="MSAA", Description="Hardware multisampling — best for native/low resolutions to get softer edges (available up to 4x resolution).", Values=new[]{"1","2","4","8"}, Shown=new[]{"Off","2x","4x","8x"}, Default="1", NativeOnly=true },
            new OptionSpec { Tab="Graphics", Key="PS2X_POST_AA", Label="Post AA", Description="Post-process edge anti-aliasing pass.", Values=new[]{"off","fxaa","smaa"}, Shown=new[]{"Off","FXAA","SMAA"}, Default="off" },
            new OptionSpec { Tab="Graphics", Key="PS2X_GSN_ANISO", Label="Anisotropic filtering", Description="Improves 3D texture sharpness at oblique angles.", Values=new[]{"1","4","8","16"}, Shown=new[]{"Off","4x","8x","16x"}, Default="1", NativeOnly=true },
            new OptionSpec { Tab="Graphics", Key="PS2X_GSN_SPRITE_FILTER", Label="Sprite filtering", Description="Sharp unfiltered (Off) or bilinear (On) for portraits, HUD & 2D sprites.", Values=new[]{"0","1"}, Shown=new[]{"Off - Sharp (Unfiltered)","On - Bilinear"}, Default="0", NativeOnly=true },
            new OptionSpec { Tab="Graphics", Key="PS2X_NATIVE_BLUR", Label="Native blur", Description="Matches native 1x blur softness for dialog backgrounds and depth-of-field at high resolutions.", Values=new[]{"0","1"}, Shown=new[]{"Off","On"}, Default="1", NativeOnly=true },
            new OptionSpec { Tab="Graphics", Key="PS2X_ANTI_BLUR", Label="Anti-blur", Description="Removes PS2 interlace / half-pixel anti-flicker softening.", Values=new[]{"0","1"}, Shown=new[]{"Off","On"}, Default="1", NativeOnly=true },
            new OptionSpec { Tab="Graphics", Key="PS2X_DRAW_DISTANCE", Label="Draw distance", Description="Extends character & object visibility without changing AI or aggro.", Values=new[]{"1","1.5","2","3"}, Shown=new[]{"1x - Original PS2","1.5x","2x","3x"}, Default="1" },
            new OptionSpec { Tab="Graphics", Key="PS2X_DISTANCE_CULLING", Label="Distance culling", Description="Adjusts how far and how strongly distant scenery fades into the background haze. Does not affect particle or spell effects.", Values=new[]{"original","match","light","off"}, Shown=new[]{"Original (PS2)","Match draw distance","Light","Off"}, Default="original" },
            new OptionSpec { Tab="Graphics", Key="PS2X_OUTLINES", Label="Model outlines", Description="Black cel-shading contour around characters and 3D objects.", Values=new[]{"0","thin","1"}, Shown=new[]{"Off","Thin (HD)","Original (PS2)"}, Default="1" },
            // RT & Upscaling
            new OptionSpec { Tab="RtUpscaling", Key="PS2X_PT_MODE", Label="Geo RT", Description="Real-time hardware ray-traced soft shadows, reflections & GI (requires RT GPU).", Values=new[]{"0","2"}, Shown=new[]{"Off","On"}, Default="0", NativeOnly=true },
            new OptionSpec { Tab="RtUpscaling", Key="PS2X_PT_DENOISER", Label="Denoiser", Description="RT denoiser: cross-vendor ReBLUR (all GPUs), NVIDIA DLSS Ray Reconstruction, or fast SVGF.", Values=new[]{"reblur","dlss_rr","svgf"}, Shown=new[]{"ReBLUR (Cross-Vendor)","NVIDIA DLSS RR (4/4.5)","SVGF (Fast)"}, Default="reblur", NativeOnly=true },
            new OptionSpec { Tab="RtUpscaling", Key="PS2X_UPSCALER", Label="Upscaler", Description="Temporal upscaling for Geo renderer and Geo RT: AMD FSR 3.1/4 or NVIDIA DLSS 3/4/4.5 (download official libraries below).", Values=new[]{"off","fsr","dlss"}, Shown=new[]{"Off","AMD FSR 3.1/4","NVIDIA DLSS 3/4/4.5"}, Default="off", NativeOnly=true },
            new OptionSpec { Tab="RtUpscaling", Key="PS2X_UPSCALER_QUALITY", Label="Upscaler quality", Description="Internal render scale for FSR / DLSS (from Native AA / DLAA down to Ultra Performance).", Values=new[]{"native","quality","balanced","performance","ultra_performance"}, Shown=new[]{"Native AA / DLAA (1.0x)","Quality (0.67x)","Balanced (0.58x)","Performance (0.50x)","Ultra Performance (0.33x)"}, Default="quality", NativeOnly=true },
            new OptionSpec { Tab="RtUpscaling", Key="PS2X_DLSS_PRESET", Label="DLSS model preset", Description="Select DLSS 4/4.5 Transformer (K/L/M/J) or fast DLSS 3 CNN (E/F, ideal for RTX 20/30).", Values=new[]{"auto","k","l","m","j","e","f"}, Shown=new[]{"Auto (DLSS 4.5)","Preset K (DLSS 4)","Preset L (DLSS 4.5)","Preset M (DLSS 4.5)","Preset J (DLSS 4)","Preset E (DLSS 3 CNN)","Preset F (DLSS 3 CNN)"}, Default="auto", NativeOnly=true },
            new OptionSpec { Tab="RtUpscaling", Key="PS2X_DLSS_RR_PRESET", Label="DLSS RR preset", Description="Select DLSS Ray Reconstruction Transformer preset: D / E (DLSS 4.0) or F (DLSS 4.5, default).", Values=new[]{"auto","d","e","f"}, Shown=new[]{"Auto (DLSS 4.5 F)","Preset D (DLSS 4 RR)","Preset E (DLSS 4 RR)","Preset F (DLSS 4.5 RR)"}, Default="auto", NativeOnly=true },
            new OptionSpec { Tab="RtUpscaling", Key="PS2X_UPSCALER_HUD", Label="Show on-screen upscaler indicator", Description="Show compact on-screen badge with active renderer, DLSS/FSR version, preset, FG & resolution.", Values=new[]{"0","1"}, Shown=new[]{"Off","On"}, Default="0", NativeOnly=true },
            new OptionSpec { Tab="RtUpscaling", Key="PS2X_FRAME_GEN", Label="Frame generation", Description="NVIDIA DLSS Frame Generation (2x on RTX 40+, MFG 3x/4x on RTX 50+).", Values=new[]{"off","dlss_fg","dlss_mfg_3x","dlss_mfg_4x"}, Shown=new[]{"Off","DLSS FG (2x)","DLSS MFG (3x)","DLSS MFG (4x)"}, Default="off", NativeOnly=true },
            // Gameplay
            new OptionSpec { Tab="Gameplay", Key="PS2X_60FPS", Label="Frame rate", Description="Native 60 FPS rendering, camera & animations while preserving original game logic.", Values=new[]{"0","1"}, Shown=new[]{"30 FPS - Original","60 FPS"}, Default="1" },
            new OptionSpec { Tab="Gameplay", Key="PS2X_TARGET_FPS", Label="Target frame rate", Description="Native 3D frame interpolation above 60 FPS while keeping game simulation at 60 Hz (Geo renderer).", Values=new[]{"60","120","144","240","auto"}, Shown=new[]{"60 FPS (Default)","120 FPS (Interp)","144 FPS (Interp)","240 FPS (Interp)","Match refresh"}, Default="60", NativeOnly=true },
            new OptionSpec { Tab="Gameplay", Key="PS2X_DYNAMIC_FPS", Label="Dynamic FPS", Description="Decouples 60 Hz game logic from GPU frame rate to prevent slow-motion below 60 FPS (auto-on above 60 FPS).", Values=new[]{"0","1"}, Shown=new[]{"Off (Default)","On (No slow-mo)"}, Default="0", NativeOnly=true },
            new OptionSpec { Tab="Gameplay", Key="PS2X_AUDIO_VOLUME", Label="Master volume", Description="Overall game audio output volume (0% to 100%).", Values=new[]{"0","10","20","30","40","50","60","70","80","90","100"}, Shown=new[]{"0%","10%","20%","30%","40%","50%","60%","70%","80%","90%","100%"}, Default="100" },
            new OptionSpec { Tab="Gameplay", Key="PS2X_AUDIO_INTERP", Label="Audio interpolation", Description="SPU2 voice resampling filter: PS2 Gaussian, Cubic Hermite, or 8-tap Windowed Sinc.", Values=new[]{"gaussian","cubic","sinc"}, Shown=new[]{"Gaussian (PS2)","Cubic","Sinc (8-tap)"}, Default="sinc" },
            new OptionSpec { Tab="Gameplay", Key="PS2X_AUDIO_MUTE", Label="Audio", Description="Mute all game audio output (in-game shortcut: M).", Values=new[]{"0","1"}, Shown=new[]{"On","Muted"}, Default="0" },
            new OptionSpec { Tab="Gameplay", Key="PS2X_SKIP_INTRO", Label="Skip intro", Description="Automatically skip boot logos, opening movie, or both on startup.", Values=new[]{"off","logos","movie","all"}, Shown=new[]{"Off","Logos only","Intro movie only","Logos & intro movie"}, Default="off" },
            // Debug (hidden environment knobs)
            new OptionSpec { Tab="Debug", Key="PS2X_STATE_LOAD", Label="Auto-load savestate", Description="Load a savestate slot immediately on game boot (PS2X_STATE_LOAD).", Values=new[]{"","1","2","3","4","5","6","7","8","9"}, Shown=new[]{"Off (Normal boot)","Slot 1","Slot 2","Slot 3","Slot 4","Slot 5","Slot 6","Slot 7","Slot 8","Slot 9"}, Default="" },
            new OptionSpec { Tab="Debug", Key="PS2X_EE_CYCLE_SCALE", Label="EE cycle scale", Description="CPU timing throttle: 0 = unlimited host speed, 1 = native EE (PS2X_EE_CYCLE_SCALE).", Values=new[]{"0","1"}, Shown=new[]{"0 - Unlimited (Default)","1 - Native EE"}, Default="0" },
            new OptionSpec { Tab="Debug", Key="PS2X_FORCE_POINT", Label="Force point sampling", Description="Force nearest-neighbor sampling on all textures including 3D (PS2X_FORCE_POINT).", Values=new[]{"0","1"}, Shown=new[]{"Off (Default)","On"}, Default="0" },
            new OptionSpec { Tab="Debug", Key="PS2X_DRAWSTATS", Label="Draw statistics", Description="Log per-frame draw call statistics to stderr (PS2X_DRAWSTATS).", Values=new[]{"0","1"}, Shown=new[]{"Off (Default)","On"}, Default="0" },
            new OptionSpec { Tab="Debug", Key="PS2X_DIALOG_TRACE", Label="Dialog trace", Description="Log 60 FPS dialog & camera script trace to stderr (PS2X_DIALOG_TRACE).", Values=new[]{"0","1"}, Shown=new[]{"Off (Default)","On"}, Default="0" },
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
        private string _repoUrl = "https://github.com/coasterpop/Project-GeoFortress";
        private string _localVersion = "0.8.1.1 Beta";
        private string _localCommit = "";

        private Window _window;
        private IntPtr _shellSmallIcon = IntPtr.Zero;
        private IntPtr _shellLargeIcon = IntPtr.Zero;
        private readonly Dictionary<string, ComboBox> _optionControls = new Dictionary<string, ComboBox>(StringComparer.OrdinalIgnoreCase);

        private Image _artwork, _emblem;
        private Button _play, _settingsBtn, _exitBtn, _minimize, _close, _installGame, _installFolder, _importSaves, _logsBtn, _savesBtn;
        private Button _cancelSettings, _saveSettings, _resetDefaults, _pickDiscImage, _pickDiscFolder, _cancelInstallSource;
        private Button _pickSaveFile, _pickSaveFolder, _cancelImportSave, _updateBanner;
        private Button _systemCheckBtn, _copyCompatReport, _closeCompat;
        private Button _tabDisplay, _tabGraphics, _tabRtUpscaling, _tabGameplay, _tabData, _tabDebug;
        private Button _downloadFsrBtn, _downloadDlssBtn;
        private TextBlock _upscalerStatusText;
        private volatile bool _upscalerDownloading;
        private Border _dragBar, _compatBadge;
        private Grid _settingsPanel, _displayOptionsGrid, _graphicsOptionsGrid, _rtUpscalingOptionsGrid, _gameplayOptionsGrid, _debugOptionsGrid, _installSourcePanel, _importSavePanel, _compatPanel, _busyPanel;
        private ScrollViewer _displayTabView, _graphicsTabView, _rtUpscalingTabView, _gameplayTabView, _debugTabView;
        private StackPanel _dataTabView;
        private TextBox _debugEnvBox, _compatReport;
        private TextBlock _optionsHint, _sessionText, _progressHint, _compatVerdict, _compatSummary;
        private CheckBox _hidePlaying;
        private ProgressBar _installProgress;
        private Ellipse _statusDot;
        private Run _statusText, _configSummary, _versionLabel;
        private Hyperlink _repoLink, _checkUpdatesLink;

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

        private void LoadPreferences()
        {
            foreach (var spec in OptionSpecs)
                _settings[spec.Key] = spec.Default;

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
                        if (map.ContainsKey("PS2X_VK_GPU") && map["PS2X_VK_GPU"] != null)
                        {
                            string gv = Convert.ToString(map["PS2X_VK_GPU"]).Trim();
                            _selectedGpu = string.IsNullOrEmpty(gv) ? "auto" : gv;
                        }
                        foreach (var spec in OptionSpecs)
                        {
                            if (!map.ContainsKey(spec.Key) || map[spec.Key] == null) continue;
                            string val = Convert.ToString(map[spec.Key]);
                            if (spec.Key == "PS2X_GS_BACKEND" && val == "native") val = "engine";
                            if (spec.Key == "PS2X_POST_AA" && val == "smaa_extreme") val = "smaa";
                            if (Array.IndexOf(spec.Values, val) >= 0) _settings[spec.Key] = val;
                        }
                    }
                }
                catch { }
            }

            SyncFromRunnerIni();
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

        private void ApplyDetectedGpusToCombo(List<string> detectedGpus)
        {
            if (_gpuCombo == null || detectedGpus == null) return;
            string current = _selectedGpu;
            if (_gpuCombo.SelectedIndex >= 0 && _gpuCombo.SelectedIndex < _gpuValues.Count)
                current = _gpuValues[_gpuCombo.SelectedIndex];
            _gpuValues.Clear();
            _gpuCombo.Items.Clear();
            _gpuValues.Add("auto");
            _gpuCombo.Items.Add(new ComboBoxItem { Content = "Auto (Recommended)" });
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
                    if (detected.Count > 0 && _window != null)
                        _window.Dispatcher.BeginInvoke(new Action(() => ApplyDetectedGpusToCombo(detected)));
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
                foreach (var spec in OptionSpecs)
                {
                    if (string.Equals(spec.Key, kv.Key, StringComparison.OrdinalIgnoreCase) && Array.IndexOf(spec.Values, kv.Value) >= 0)
                    {
                        _settings[spec.Key] = kv.Value;
                        break;
                    }
                }
            }
        }

        private void SavePreferences()
        {
            Directory.CreateDirectory(_dataDir);
            var jsonMap = new Dictionary<string, object>();
            jsonMap["frameRate"] = _settings["PS2X_60FPS"] == "1" ? 60 : 30;
            jsonMap["hideWhilePlaying"] = _hideWhilePlaying;
            jsonMap["debugEnv"] = _debugEnvText ?? "";
            jsonMap["PS2X_VK_GPU"] = string.IsNullOrWhiteSpace(_selectedGpu) ? "auto" : _selectedGpu.Trim();
            foreach (var spec in OptionSpecs)
                jsonMap[spec.Key] = _settings[spec.Key];

            var ser = new JavaScriptSerializer();
            string tmpJson = _settingsJsonPath + ".tmp";
            File.WriteAllText(tmpJson, ser.Serialize(jsonMap), Encoding.UTF8);
            ReplaceFile(tmpJson, _settingsJsonPath);

            Directory.CreateDirectory(_runnerDirectory);
            var ini = ReadRunnerSettings();
            foreach (var spec in OptionSpecs)
            {
                if (spec.Tab != "Debug" && spec.Key.StartsWith("PS2X_", StringComparison.OrdinalIgnoreCase))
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
            var lines = new List<string> { "# Shared launcher / in-game menu settings. R1+SELECT remains available." };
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

        private bool IsGameInstalled()
        {
            string gameRoot = GetGameDataDir();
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
                if (!isUs && !isJp) return false;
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
                string elfPath = System.IO.Path.Combine(gameRoot, isJp ? "SLPM_666.46" : "SLUS_215.67");
                string expectedHash = isJp ? ExpectedJpElfSha256 : ExpectedElfSha256;
                return string.Equals(ComputeSha256Hex(elfPath), expectedHash, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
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
            if (!File.Exists(_runnerSource)) { message = "Runner is missing"; return false; }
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
                string discElf = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(_root), "disc", "SLUS_215.67");
                if (!File.Exists(discElf)) { message = "Game data is missing"; return false; }
            }
            message = "Ready to play";
            return true;
        }

        private static BitmapImage LoadFrozenBitmap(string path)
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(path, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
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

        private void UpdateReadyStatus()
        {
            if (_busy) return;
            string msg;
            bool ready = CheckReadiness(out msg);
            if (ready)
            {
                _statusDot.Fill = BrushFromHex("#4E9A46");
                _statusText.Text = msg;
            }
            else if (_portable && !IsGameInstalled())
            {
                _statusDot.Fill = BrushFromHex("#C89B54");
                _statusText.Text = "Select your disc backup to install";
            }
            else
            {
                _statusDot.Fill = BrushFromHex("#BE3A34");
                _statusText.Text = msg;
            }
            string renderer = _settings["PS2X_GS_BACKEND"] == "parallel" ? "paraLLEl-GS" : "Geo renderer";
            string fps = "30 FPS";
            if (_settings["PS2X_60FPS"] == "1")
            {
                string tfps = _settings.ContainsKey("PS2X_TARGET_FPS") ? _settings["PS2X_TARGET_FPS"] : "60";
                bool fgActive = _settings.ContainsKey("PS2X_FRAME_GEN") && _settings["PS2X_FRAME_GEN"] != "off";
                if (_settings["PS2X_GS_BACKEND"] != "parallel" && !fgActive && tfps != "60")
                    fps = (tfps == "auto") ? "Match Hz" : (tfps + " FPS");
                else
                    fps = "60 FPS";
            }
            string aspect = _settings["PS2X_ASPECT"];
            _configSummary.Text = string.Format("  {0}  \u2022  {1}  \u2022  {2}", renderer, fps, aspect);
            _play.IsEnabled = ready || (_portable && !IsGameInstalled());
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
                    // Geo -> paraLLEl-GS: snapshot user's Geo settings before applying safe pGS defaults.
                    foreach (string k in GeoBackupKeys)
                    {
                        if (_geoBackup.ContainsKey(k) || !_optionControls.ContainsKey(k)) continue;
                        var spec = Array.Find(OptionSpecs, s => s.Key == k);
                        int idx = _optionControls[k].SelectedIndex;
                        if (spec != null && idx >= 0 && idx < spec.Values.Length)
                            _geoBackup[k] = spec.Values[idx];
                    }
                }
                else if (native && !_lastNativeRenderer && _geoBackup.Count > 0)
                {
                    // paraLLEl-GS -> Geo: restore user's previous Geo / Geo RT settings.
                    foreach (string k in GeoBackupKeys)
                    {
                        if (!_geoBackup.ContainsKey(k) || !_optionControls.ContainsKey(k)) continue;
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
                        _optionControls["PS2X_ASPECT"].SelectedIndex = 2; // clamp 21:9 / 32:9 -> 16:9
                    if (_optionControls.ContainsKey("PS2X_PT_MODE")) _optionControls["PS2X_PT_MODE"].SelectedIndex = 0;
                    if (_optionControls.ContainsKey("PS2X_PT_DENOISER")) _optionControls["PS2X_PT_DENOISER"].SelectedIndex = 0;
                    if (_optionControls.ContainsKey("PS2X_UPSCALER")) _optionControls["PS2X_UPSCALER"].SelectedIndex = 0;
                    if (_optionControls.ContainsKey("PS2X_UPSCALER_HUD")) _optionControls["PS2X_UPSCALER_HUD"].SelectedIndex = 0;
                    if (_optionControls.ContainsKey("PS2X_FRAME_GEN")) _optionControls["PS2X_FRAME_GEN"].SelectedIndex = 0;
                    if (_optionControls.ContainsKey("PS2X_GSN_MSAA")) _optionControls["PS2X_GSN_MSAA"].SelectedIndex = 0;
                    if (_optionControls.ContainsKey("PS2X_TARGET_FPS")) _optionControls["PS2X_TARGET_FPS"].SelectedIndex = 0;
                    if (_optionControls.ContainsKey("PS2X_DYNAMIC_FPS")) _optionControls["PS2X_DYNAMIC_FPS"].SelectedIndex = 0;
                }
                if (_optionControls.ContainsKey("PS2X_ASPECT"))
                {
                    var aspectCombo = _optionControls["PS2X_ASPECT"];
                    for (int i = 3; i < aspectCombo.Items.Count; i++)
                    {
                        var item = aspectCombo.Items[i] as ComboBoxItem;
                        if (item != null) { item.IsEnabled = native; item.Opacity = native ? 1.0 : 0.45; }
                    }
                }
                foreach (var spec in OptionSpecs)
                {
                    if (spec.NativeOnly) _optionControls[spec.Key].IsEnabled = native;
                }
                bool rtOn = native && _optionControls.ContainsKey("PS2X_PT_MODE") && _optionControls["PS2X_PT_MODE"].SelectedIndex != 0;
                int upIdx = _optionControls.ContainsKey("PS2X_UPSCALER") ? _optionControls["PS2X_UPSCALER"].SelectedIndex : 0; // 0=off,1=fsr,2=dlss
                bool fgOn = native && _optionControls.ContainsKey("PS2X_FRAME_GEN") && _optionControls["PS2X_FRAME_GEN"].SelectedIndex != 0;
                bool dlssSrAllowed = native && upIdx == 2;
                bool dlssRrAllowed = rtOn && upIdx == 2;
                if (_optionControls.ContainsKey("PS2X_PT_DENOISER"))
                {
                    var dnCombo = _optionControls["PS2X_PT_DENOISER"];
                    if (!dlssRrAllowed && dnCombo.SelectedIndex == 1)
                        dnCombo.SelectedIndex = 0; // force ReBLUR when Geo RT + NVIDIA DLSS is not active
                    if (dnCombo.Items.Count > 1)
                    {
                        var rrItem = dnCombo.Items[1] as ComboBoxItem;
                        if (rrItem != null) { rrItem.IsEnabled = dlssRrAllowed; rrItem.Opacity = dlssRrAllowed ? 1.0 : 0.45; }
                    }
                }
                int dnIdx = _optionControls.ContainsKey("PS2X_PT_DENOISER") ? _optionControls["PS2X_PT_DENOISER"].SelectedIndex : 0;
                bool rrOn = dlssRrAllowed && dnIdx == 1;
                bool anyUp = native && upIdx != 0;
                Action<string, bool> setEn = delegate(string k, bool en)
                {
                    if (_optionControls.ContainsKey(k))
                    {
                        _optionControls[k].IsEnabled = en;
                        _optionControls[k].Opacity = en ? 1.0 : 0.45;
                    }
                };
                int scaleIdx = _optionControls.ContainsKey("PS2X_GSN_SCALE") ? _optionControls["PS2X_GSN_SCALE"].SelectedIndex : 0; // >=4 is 5x..10x
                bool fps60On = _optionControls.ContainsKey("PS2X_60FPS") && _optionControls["PS2X_60FPS"].SelectedIndex != 0;
                if (fgOn && _optionControls.ContainsKey("PS2X_TARGET_FPS") && _optionControls["PS2X_TARGET_FPS"].SelectedIndex != 0)
                    _optionControls["PS2X_TARGET_FPS"].SelectedIndex = 0; // FG and >60 FPS interpolation are mutually exclusive
                bool interpOn = native && fps60On && _optionControls.ContainsKey("PS2X_TARGET_FPS") && _optionControls["PS2X_TARGET_FPS"].SelectedIndex != 0;
                setEn("PS2X_GS_BACKEND", true);
                setEn("PS2X_GSN_MSAA", native && !rtOn && !anyUp && !fgOn && scaleIdx < 4);
                setEn("PS2X_PT_DENOISER", rtOn);
                setEn("PS2X_UPSCALER", native);
                setEn("PS2X_UPSCALER_QUALITY", anyUp);
                setEn("PS2X_DLSS_PRESET", dlssSrAllowed && !rrOn);
                setEn("PS2X_DLSS_RR_PRESET", dlssRrAllowed && rrOn);
                setEn("PS2X_UPSCALER_HUD", native);
                setEn("PS2X_FRAME_GEN", native && !interpOn);
                setEn("PS2X_TARGET_FPS", native && fps60On && !fgOn);
                setEn("PS2X_DYNAMIC_FPS", native && !(interpOn && !fgOn));
                _optionsHint.Text = native
                    ? "Resolution scales 3D targets; sprite filtering controls 2D portraits, HUD & sprites."
                    : "paraLLEl-GS uses safe 4:3–16:9 settings (Geo RT, upscaling, MSAA and ultrawide require Geo renderer).";
            }
            finally
            {
                _updatingAvailability = false;
            }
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
                                var mu = Regex.Match(json, "\"browser_download_url\"\\s*:\\s*\"(https://[^\"]+/streamline-sdk-[^\"]+\\.zip)\"");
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
                                if (zipUrl.Length == 0 && mu.Success) zipUrl = mu.Groups[1].Value;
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
            var buttons = new[] { _tabDisplay, _tabGraphics, _tabRtUpscaling, _tabGameplay, _tabData, _tabDebug };
            UIElement[] views = new UIElement[] { _displayTabView, _graphicsTabView, _rtUpscalingTabView, _gameplayTabView, _dataTabView, _debugTabView };
            for (int i = 0; i < buttons.Length; i++)
            {
                bool active = i == tab;
                views[i].Visibility = active ? Visibility.Visible : Visibility.Collapsed;
                buttons[i].Background = BrushFromHex(active ? "#19334E" : "#00EFE6D7");
                buttons[i].Foreground = BrushFromHex(active ? "#FCF8F0" : "#1F3347");
                buttons[i].BorderBrush = BrushFromHex(active ? "#C89B54" : "#00EFE6D7");
            }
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
            catch (Exception ex)
            {
                ShowError(ex.Message);
            }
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

        private void StartInstallFromPath(string sourcePath)
        {
            if (_busy) return;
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
            _statusDot.Fill = BrushFromHex("#C89B54");
            _statusText.Text = "Checking your game files...";

            string statusFile = System.IO.Path.Combine(_dataDir, "install_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".json");
            _activeInstallStatusFile = statusFile;

            ThreadPool.QueueUserWorkItem(_ =>
            {
                string tempChdDir = null;
                string errorMessage = null;
                string successMessage = "Game data installed successfully.";
                try
                {
                    string inputPath = System.IO.Path.GetFullPath(sourcePath);
                    string targetDir = GetGameDataDir();
                    ExaDiscInstaller.ProgressBase = 0;

                    if (Directory.Exists(inputPath))
                    {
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
                            if (Directory.Exists(targetDir)) throw new IOException("Game data already exists. The installer never overwrites an installation.");
                            string decoder = System.IO.Path.Combine(_launcherDir, "tools", "GeoChdTool.exe");
                            if (!File.Exists(decoder)) throw new FileNotFoundException("The bundled CHD decoder is missing. Extract the complete release folder.");

                            ExaLauncherStatus.WriteInstall(statusFile, "installing", "Checking CHD backup...", 0);
                            long chdBytes = QueryChdSize(decoder, inputPath);

                            string dataRoot = System.IO.Path.GetDirectoryName(targetDir);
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
                        }

                        ExaDiscInstaller.Install(inputPath, targetDir, ExpectedElfSha256.ToLowerInvariant(), statusFile);
                    }
                }
                catch (Exception ex)
                {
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
                    UpdateReadyStatus();
                    if (errorMessage != null)
                    {
                        _statusDot.Fill = BrushFromHex("#C94038");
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
            if (_portable)
            {
                string gameDir = GetGameDataDir();
                string jpElf = System.IO.Path.Combine(gameDir, "SLPM_666.46");
                if (File.Exists(jpElf))
                {
                    isJp = true;
                    expectedHash = ExpectedJpElfSha256;
                    return jpElf;
                }
                isJp = false;
                expectedHash = ExpectedElfSha256;
                return System.IO.Path.Combine(gameDir, "SLUS_215.67");
            }
            string parentDir = System.IO.Path.GetDirectoryName(_root);
            if (string.Equals(Environment.GetEnvironmentVariable("SFEXA_REGION"), "JP", StringComparison.OrdinalIgnoreCase))
            {
                isJp = true;
                expectedHash = ExpectedJpElfSha256;
                return System.IO.Path.Combine(parentDir, "disc_jp", "SLPM_666.46");
            }
            isJp = false;
            expectedHash = ExpectedElfSha256;
            return System.IO.Path.Combine(parentDir, "disc", "SLUS_215.67");
        }

        private string PrepareRunnerBinary(bool isJp = false)
        {
            string runnerSource = isJp
                ? (_portable
                    ? System.IO.Path.Combine(_runnerDirectory, "ps2EntryRunner_jp.exe")
                    : @"C:\sfexa\PS2Recomp\out\build-clang-jp\ps2xRuntime\ps2EntryRunner_jp.exe")
                : _runnerSource;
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

            // Strip any inherited diagnostic variables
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

            // Reload fresh settings in case in-game menu changed them before restart
            SyncFromRunnerIni();
            foreach (var spec in OptionSpecs)
            {
                if (spec.Tab != "Debug" && spec.Key.StartsWith("PS2X_", StringComparison.OrdinalIgnoreCase))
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
                string cache = !string.IsNullOrEmpty(_recompDataDir)
                    ? System.IO.Path.Combine(_recompDataDir, "cache")
                    : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ProjectGeoFortress", "ShaderCache");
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
                _statusDot.Fill = BrushFromHex("#5DA832");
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
                                _window.Dispatcher.BeginInvoke(new Action(() =>
                                {
                                    _sessionText.Text = "Restarting game...";
                                }));
                                continue;
                            }
                            break;
                        }
                    }
                    catch (Exception ex)
                    {
                        launchError = ex.Message;
                    }

                    _window.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        _busy = false;
                        _busyPanel.Visibility = Visibility.Collapsed;
                        _play.IsEnabled = true;
                        _settingsBtn.IsEnabled = true;
                        SyncRuntimeSettingsToExternal();
                        SyncFromRunnerIni();
                        _window.Show();
                        _window.WindowState = WindowState.Normal;
                        _window.Activate();
                        UpdateReadyStatus();
                        if (launchError != null)
                            ShowError(launchError);
                        else if (exitCode != 0)
                            ShowError("The game exited with code " + exitCode + ". Check generated/launcher for the latest game log.");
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
            stage = 4; // 1=alpha, 2=beta, 3=rc/pre, 4=stable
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
                _checkUpdatesLink.Inlines.Add("Checking...");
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
                catch (Exception ex)
                {
                    info.Ok = false;
                    info.Error = ex.Message;
                }

                _window.Dispatcher.BeginInvoke(new Action(() =>
                {
                    _checkingUpdates = false;
                    _checkUpdatesLink.Inlines.Clear();
                    _checkUpdatesLink.Inlines.Add("Check for updates");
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
                        if (tb != null) tb.Text = "Update available: " + info.Tag + "  \u2022  Click to download";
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
                            _statusDot.Fill = BrushFromHex("#C89B54");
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

        private void BuildWindow()
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("MainWindow.xaml"))
            {
                if (stream == null) throw new InvalidOperationException("Embedded MainWindow.xaml resource is missing.");
                using (var xr = XmlReader.Create(stream))
                    _window = (Window)XamlReader.Load(xr);
            }

            // Fit enlarged default window cleanly inside smaller displays / high-DPI work areas.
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

            _artwork = (Image)_window.FindName("Artwork");
            _emblem = (Image)_window.FindName("Emblem");
            _play = (Button)_window.FindName("Play");
            _settingsBtn = (Button)_window.FindName("Settings");
            _exitBtn = (Button)_window.FindName("Exit");
            _systemCheckBtn = (Button)_window.FindName("SystemCheck");
            _compatPanel = (Grid)_window.FindName("CompatPanel");
            _compatBadge = (Border)_window.FindName("CompatBadge");
            _compatVerdict = (TextBlock)_window.FindName("CompatVerdict");
            _compatSummary = (TextBlock)_window.FindName("CompatSummary");
            _compatReport = (TextBox)_window.FindName("CompatReport");
            _copyCompatReport = (Button)_window.FindName("CopyCompatReport");
            _closeCompat = (Button)_window.FindName("CloseCompat");
            _minimize = (Button)_window.FindName("Minimize");
            _close = (Button)_window.FindName("Close");
            _dragBar = (Border)_window.FindName("DragBar");
            _settingsPanel = (Grid)_window.FindName("SettingsPanel");
            _tabDisplay = (Button)_window.FindName("TabDisplay");
            _tabGraphics = (Button)_window.FindName("TabGraphics");
            _tabRtUpscaling = (Button)_window.FindName("TabRtUpscaling");
            _tabGameplay = (Button)_window.FindName("TabGameplay");
            _tabData = (Button)_window.FindName("TabData");
            _tabDebug = (Button)_window.FindName("TabDebug");
            _displayTabView = (ScrollViewer)_window.FindName("DisplayTabView");
            _graphicsTabView = (ScrollViewer)_window.FindName("GraphicsTabView");
            _rtUpscalingTabView = (ScrollViewer)_window.FindName("RtUpscalingTabView");
            _gameplayTabView = (ScrollViewer)_window.FindName("GameplayTabView");
            _dataTabView = (StackPanel)_window.FindName("DataTabView");
            _debugTabView = (ScrollViewer)_window.FindName("DebugTabView");
            _displayOptionsGrid = (Grid)_window.FindName("DisplayOptionsGrid");
            _graphicsOptionsGrid = (Grid)_window.FindName("GraphicsOptionsGrid");
            _rtUpscalingOptionsGrid = (Grid)_window.FindName("RtUpscalingOptionsGrid");
            _gameplayOptionsGrid = (Grid)_window.FindName("GameplayOptionsGrid");
            _debugOptionsGrid = (Grid)_window.FindName("DebugOptionsGrid");
            _debugEnvBox = (TextBox)_window.FindName("DebugEnvBox");
            _optionsHint = (TextBlock)_window.FindName("OptionsHint");
            _upscalerStatusText = (TextBlock)_window.FindName("UpscalerStatusText");
            _downloadFsrBtn = (Button)_window.FindName("DownloadFsrBtn");
            _downloadDlssBtn = (Button)_window.FindName("DownloadDlssBtn");
            if (_downloadFsrBtn != null) _downloadFsrBtn.Click += delegate { StartUpscalerDownload(false); };
            if (_downloadDlssBtn != null) _downloadDlssBtn.Click += delegate { StartUpscalerDownload(true); };
            UpdateUpscalerStatus();
            _hidePlaying = (CheckBox)_window.FindName("HidePlaying");
            _installGame = (Button)_window.FindName("InstallGame");
            _installFolder = (Button)_window.FindName("InstallFolder");
            _importSaves = (Button)_window.FindName("ImportSaves");
            _logsBtn = (Button)_window.FindName("Logs");
            _savesBtn = (Button)_window.FindName("Saves");
            _resetDefaults = (Button)_window.FindName("ResetDefaults");
            _cancelSettings = (Button)_window.FindName("CancelSettings");
            _saveSettings = (Button)_window.FindName("SaveSettings");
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
            _statusText = (Run)_window.FindName("StatusText");
            _configSummary = (Run)_window.FindName("ConfigSummary");
            _updateBanner = (Button)_window.FindName("UpdateBanner");
            _repoLink = (Hyperlink)_window.FindName("RepoLink");
            _checkUpdatesLink = (Hyperlink)_window.FindName("CheckUpdatesLink");
            _versionLabel = (Run)_window.FindName("VersionLabel");

            _artwork.Source = LoadFrozenBitmap(System.IO.Path.Combine(_assetsDir, "launcher-art-boar.png"));
            _emblem.Source = LoadFrozenBitmap(System.IO.Path.Combine(_assetsDir, "reference-emblem.png"));

            if (!string.IsNullOrEmpty(_localVersion))
                _versionLabel.Text = "  \u2022  v" + _localVersion.TrimStart('v', 'V');
            else if (!string.IsNullOrEmpty(_localCommit))
                _versionLabel.Text = "  \u2022  " + _localCommit;

            var rowCounts = new Dictionary<string, int> { { "Display", 0 }, { "Graphics", 0 }, { "RtUpscaling", 0 }, { "Gameplay", 0 }, { "Debug", 0 } };
            foreach (var spec in OptionSpecs)
            {
                Grid targetGrid = spec.Tab == "Graphics" ? _graphicsOptionsGrid :
                                  spec.Tab == "RtUpscaling" ? _rtUpscalingOptionsGrid :
                                  spec.Tab == "Gameplay" ? _gameplayOptionsGrid :
                                  spec.Tab == "Debug" ? _debugOptionsGrid : _displayOptionsGrid;
                int row = rowCounts[spec.Tab];
                rowCounts[spec.Tab] = row + 1;
                targetGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                var labelStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 7, 18, 9) };
                labelStack.Children.Add(new TextBlock
                {
                    Text = spec.Label,
                    FontFamily = new FontFamily("Segoe UI"),
                    FontSize = 16.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = BrushFromHex("#182D42")
                });
                if (!string.IsNullOrEmpty(spec.Description))
                {
                    labelStack.Children.Add(new TextBlock
                    {
                        Text = spec.Description,
                        FontFamily = new FontFamily("Segoe UI"),
                        FontSize = 12.5,
                        Foreground = BrushFromHex("#6E6254"),
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 2, 0, 0)
                    });
                }
                Grid.SetRow(labelStack, row);
                Grid.SetColumn(labelStack, 0);
                targetGrid.Children.Add(labelStack);

                var combo = new ComboBox
                {
                    FontFamily = new FontFamily("Segoe UI"),
                    FontSize = 15.5,
                    Padding = new Thickness(10, 6, 10, 6),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 6, 4, 8)
                };
                AutomationProperties.SetName(combo, spec.Label);
                foreach (string s in spec.Shown) combo.Items.Add(new ComboBoxItem { Content = s });
                int idx = Array.IndexOf(spec.Values, _settings[spec.Key]);
                combo.SelectedIndex = idx >= 0 ? idx : 0;
                Grid.SetRow(combo, row);
                Grid.SetColumn(combo, 1);
                targetGrid.Children.Add(combo);
                _optionControls[spec.Key] = combo;

                if (spec.Key == "PS2X_GS_BACKEND")
                {
                    int gpuRow = rowCounts[spec.Tab];
                    rowCounts[spec.Tab] = gpuRow + 1;
                    targetGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                    var gpuLabel = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 7, 18, 9) };
                    gpuLabel.Children.Add(new TextBlock
                    {
                        Text = "Graphics adapter (GPU)",
                        FontFamily = new FontFamily("Segoe UI"),
                        FontSize = 16.5,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = BrushFromHex("#182D42")
                    });
                    gpuLabel.Children.Add(new TextBlock
                    {
                        Text = "Choose which Vulkan GPU to use for Geo renderer and paraLLEl-GS (Auto prefers discrete GPU).",
                        FontFamily = new FontFamily("Segoe UI"),
                        FontSize = 12.5,
                        Foreground = BrushFromHex("#6E6254"),
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 2, 0, 0)
                    });
                    Grid.SetRow(gpuLabel, gpuRow);
                    Grid.SetColumn(gpuLabel, 0);
                    targetGrid.Children.Add(gpuLabel);

                    _gpuCombo = new ComboBox
                    {
                        FontFamily = new FontFamily("Segoe UI"),
                        FontSize = 15.5,
                        Padding = new Thickness(10, 6, 10, 6),
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, 6, 4, 8)
                    };
                    AutomationProperties.SetName(_gpuCombo, "Graphics adapter (GPU)");
                    _gpuCombo.Items.Add(new ComboBoxItem { Content = "Auto (Recommended)" });
                    SyncGpuComboSelection();
                    Grid.SetRow(_gpuCombo, gpuRow);
                    Grid.SetColumn(_gpuCombo, 1);
                    targetGrid.Children.Add(_gpuCombo);
                }
            }
            _tabDisplay.Click += (s, e) => SelectSettingsTab(0);
            _tabGraphics.Click += (s, e) => SelectSettingsTab(1);
            _tabRtUpscaling.Click += (s, e) => SelectSettingsTab(2);
            _tabGameplay.Click += (s, e) => SelectSettingsTab(3);
            _tabData.Click += (s, e) => SelectSettingsTab(4);
            _tabDebug.Click += (s, e) => SelectSettingsTab(5);
            SelectSettingsTab(0);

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
            _optionControls["PS2X_60FPS"].SelectionChanged += (s, e) => UpdateOptionAvailability();
            _optionControls["PS2X_TARGET_FPS"].SelectionChanged += (s, e) => UpdateOptionAvailability();
            _lastNativeRenderer = _optionControls["PS2X_GS_BACKEND"].SelectedIndex == 0;
            UpdateOptionAvailability();
            UpdateReadyStatus();
            ProbeAvailableGpusAsync();

            _play.Click += (s, e) => StartGame();
            _installGame.Click += (s, e) => PickAndInstallImage();
            _installFolder.Click += (s, e) => PickAndInstallFolder();
            _pickDiscImage.Click += (s, e) => PickAndInstallImage();
            _pickDiscFolder.Click += (s, e) => PickAndInstallFolder();
            _cancelInstallSource.Click += (s, e) => _installSourcePanel.Visibility = Visibility.Collapsed;

            _importSaves.Click += (s, e) =>
            {
                if (_busy) return;
                _settingsPanel.Visibility = Visibility.Collapsed;
                _importSavePanel.Visibility = Visibility.Visible;
            };
            _cancelImportSave.Click += (s, e) =>
            {
                _importSavePanel.Visibility = Visibility.Collapsed;
                _settingsPanel.Visibility = Visibility.Visible;
            };
            _pickSaveFile.Click += (s, e) =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog
                {
                    Title = "Select a PS2 / PCSX2 Memory Card or Save File (SLUS-21567 / SLPM-66646)",
                    Filter = "All supported PS2 saves (*.ps2;*.psu;*.mcd;*.bin)|*.ps2;*.psu;*.mcd;*.bin|PCSX2 Memory Card (*.ps2;*.mcd)|*.ps2;*.mcd|PS2 Save Archive (*.psu)|*.psu|All files (*.*)|*.*"
                };
                if (dlg.ShowDialog(_window) == true) ImportPs2SavesFromPath(dlg.FileName);
            };
            _pickSaveFolder.Click += (s, e) =>
            {
                using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
                {
                    dlg.Description = "Select a PCSX2 Folder Memory Card (e.g. Mcd001.ps2) or a BASLUS-21567 / BISLPM-66646 save folder";
                    dlg.ShowNewFolderButton = false;
                    if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                        ImportPs2SavesFromPath(dlg.SelectedPath);
                }
            };

            _settingsBtn.Click += (s, e) =>
            {
                SyncFromRunnerIni();
                foreach (var spec in OptionSpecs)
                {
                    int idx = Array.IndexOf(spec.Values, _settings[spec.Key]);
                    _optionControls[spec.Key].SelectedIndex = idx >= 0 ? idx : 0;
                }
                _lastNativeRenderer = _optionControls["PS2X_GS_BACKEND"].SelectedIndex == 0;
            UpdateOptionAvailability();
                SyncGpuComboSelection();
                if (!_gpuProbeDone) ProbeAvailableGpusAsync();
                _hidePlaying.IsChecked = _hideWhilePlaying;
                _debugEnvBox.Text = _debugEnvText ?? "";
                _settingsPanel.Visibility = Visibility.Visible;
                _optionControls["PS2X_ASPECT"].Focus();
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
                    SavePreferences();
                    UpdateReadyStatus();
                    _settingsPanel.Visibility = Visibility.Collapsed;
                    _settingsBtn.Focus();
                }
                catch (Exception ex) { ShowError(ex.Message); }
            };
            _cancelSettings.Click += (s, e) =>
            {
                _settingsPanel.Visibility = Visibility.Collapsed;
                _settingsBtn.Focus();
            };

            _logsBtn.Click += (s, e) => Process.Start(new ProcessStartInfo("explorer.exe", "\"" + _dataDir + "\"") { UseShellExecute = true });
            _savesBtn.Click += (s, e) =>
            {
                string cards = GetSaveCardRoot();
                if (Directory.Exists(cards))
                    Process.Start(new ProcessStartInfo("explorer.exe", "\"" + cards + "\"") { UseShellExecute = true });
                else
                    ShowError("The save folder has not been created yet.");
            };

            _repoLink.RequestNavigate += (s, e) =>
            {
                Process.Start(new ProcessStartInfo(_repoUrl) { UseShellExecute = true });
                e.Handled = true;
            };
            if (_underRecompLauncher)
            {
                _checkUpdatesLink.Inlines.Clear();
                _checkUpdatesLink.Inlines.Add("RecompLauncher keeps this up to date");
                _checkUpdatesLink.IsEnabled = false;
                _updateBanner.Visibility = Visibility.Collapsed;
            }
            else
            {
                _checkUpdatesLink.Click += (s, e) => StartUpdateCheck(true);
                _updateBanner.Click += (s, e) => ShowUpdatePrompt();
            }

            _minimize.Click += (s, e) => _window.WindowState = WindowState.Minimized;
            _close.Click += (s, e) => _window.Close();
            _exitBtn.Click += (s, e) => _window.Close();
            _systemCheckBtn.Click += (s, e) => RunSystemCompatibilityCheck();
            _closeCompat.Click += (s, e) => _compatPanel.Visibility = Visibility.Collapsed;
            _copyCompatReport.Click += (s, e) =>
            {
                try { Clipboard.SetText(_compatReport.Text ?? ""); _copyCompatReport.Content = "Copied!"; }
                catch { }
            };
            _dragBar.MouseLeftButtonDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed) _window.DragMove(); };

            _window.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    if (_settingsPanel.Visibility == Visibility.Visible) _settingsPanel.Visibility = Visibility.Collapsed;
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
        }

        private void RunSystemCompatibilityCheck()
        {
            _copyCompatReport.Content = "Copy Report";
            _compatVerdict.Text = "CHECKING...";
            _compatBadge.Background = new SolidColorBrush(Color.FromRgb(236, 232, 222));
            _compatBadge.BorderBrush = new SolidColorBrush(Color.FromRgb(185, 165, 132));
            _compatVerdict.Foreground = new SolidColorBrush(Color.FromRgb(74, 64, 53));
            _compatSummary.Text = "Checking OS, CPU instructions, memory, and Vulkan graphics capabilities...";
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

                lines.Add("=== System ===");

                // 1. OS
                bool is64 = Environment.Is64BitOperatingSystem;
                lines.Add((is64 ? "[OK]   " : "[FAIL] ") + "OS: " + Environment.OSVersion.VersionString + (is64 ? " (64-bit)" : " (32-bit unsupported)"));
                if (!is64) fails.Add("64-bit Windows is required.");

                // 2. CPU AVX2 (PF_AVX2_INSTRUCTIONS_AVAILABLE = 40)
                bool hasAvx2 = false;
                try { hasAvx2 = NativeMethods.IsProcessorFeaturePresent(40); } catch { }
                lines.Add((hasAvx2 ? "[OK]   " : "[FAIL] ") + "CPU AVX2: " + (hasAvx2 ? "Supported" : "Not supported (required by native runner)") + " (" + Environment.ProcessorCount + " logical cores)");
                if (!hasAvx2) fails.Add("CPU does not support AVX2 instructions (Intel Haswell / AMD Excavator or newer required).");

                // 3. RAM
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
                    lines.Add((critRam ? "[FAIL] " : lowRam ? "[WARN] " : "[OK]   ") + string.Format(System.Globalization.CultureInfo.InvariantCulture, "RAM: {0:0.0} GB total", totalGb));
                    if (critRam) fails.Add("Less than 4 GB RAM detected (at least 4 GB required, 8 GB recommended).");
                    else if (lowRam) warns.Add("Less than 8 GB RAM: stick to 1x-2x resolution scale and avoid high MSAA.");
                }

                // 4. Vulkan Loader
                IntPtr vkLib = NativeMethods.LoadLibraryW("vulkan-1.dll");
                bool hasVkDll = vkLib != IntPtr.Zero;
                if (hasVkDll) NativeMethods.FreeLibrary(vkLib);
                lines.Add((hasVkDll ? "[OK]   " : "[FAIL] ") + "Vulkan Loader: " + (hasVkDll ? "Installed (vulkan-1.dll)" : "Not found (vulkan-1.dll)"));
                if (!hasVkDll) fails.Add("Vulkan driver (vulkan-1.dll) is not installed. Update your Intel, AMD, or NVIDIA graphics driver.");

                // 5. GPU / Vulkan feature probe via runner --check-gpu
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
                                                 gpu.IndexOf("llvmpipe", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                 gpu.IndexOf("SwiftShader", StringComparison.OrdinalIgnoreCase) >= 0;
                            string api = kv.ContainsKey("VK_API") ? kv["VK_API"] : "1.2";
                            string gpuApiVer = kv.ContainsKey("GPU_API_VERSION") ? kv["GPU_API_VERSION"] : "";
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
                            bool isIntel = string.Equals(vendorId, "0x8086", StringComparison.OrdinalIgnoreCase) || gpu.IndexOf("Intel", StringComparison.OrdinalIgnoreCase) >= 0;

                            var gpuMeta = new List<string>();
                            if (!string.IsNullOrEmpty(devType)) gpuMeta.Add(isSoftwareCpu ? "CPU software renderer" : devType);
                            if (vramMb > 0) gpuMeta.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.0} GB VRAM", vramMb / 1024.0));
                            string gpuSuffix = gpuMeta.Count > 0 ? " (" + string.Join(", ", gpuMeta) + ")" : "";
                            lines.Add((isSoftwareCpu ? "[WARN] " : "[OK]   ") + "Selected GPU: " + gpu + gpuSuffix);
                            if (isSoftwareCpu)
                                warns.Add("Software Vulkan renderer (CPU / llvmpipe) is active — performance will be very slow. Update your GPU Vulkan driver so the hardware GPU is selected.");

                            string driverDesc = "";
                            if (!string.IsNullOrEmpty(drvName)) driverDesc = drvName;
                            if (!string.IsNullOrEmpty(drvInfo) && !string.Equals(drvInfo, drvName, StringComparison.OrdinalIgnoreCase))
                                driverDesc = string.IsNullOrEmpty(driverDesc) ? drvInfo : driverDesc + " " + drvInfo;
                            if (string.IsNullOrEmpty(drvInfo) && !string.IsNullOrEmpty(drvVer))
                                driverDesc = string.IsNullOrEmpty(driverDesc) ? drvVer : driverDesc + " " + drvVer;
                            string apiDetail = !string.IsNullOrEmpty(gpuApiVer) ? "Vulkan " + gpuApiVer + " (using " + api + ")" : "Vulkan " + api;
                            if (!string.IsNullOrEmpty(driverDesc))
                                lines.Add((api == "1.3" ? "[OK]   " : "[WARN] ") + "Driver & API: " + driverDesc + " — " + apiDetail);
                            else
                                lines.Add((api == "1.3" ? "[OK]   " : "[WARN] ") + "Vulkan API: " + apiDetail + (api == "1.2" ? " (KHR compatibility mode)" : ""));
                            if (api == "1.2") warns.Add("Driver supports Vulkan 1.2 (KHR fallback mode). Updating to a Vulkan 1.3 driver is recommended.");

                            if (!hasOut)
                            {
                                lines.Add("[FAIL] Window Output: Unavailable (no Vulkan swapchain)");
                                fails.Add("GPU does not expose a Vulkan swapchain for window presentation.");
                            }
                            else if (sharedQ)
                            {
                                lines.Add("[WARN] Window Output: Single graphics queue (shared compatibility mode)");
                                warns.Add("Integrated / single-queue GPU detected: recommended 1x-2x resolution scale and MSAA Off for steady 60 FPS.");
                            }
                            else
                            {
                                lines.Add("[OK]   Window Output: Dedicated render + presentation queues");
                            }

                            bool geoOk = dualSrc;
                            if (geoOk && isSoftwareCpu)
                            {
                                lines.Add("[WARN] Geo Renderer: Software CPU fallback (very slow)");
                            }
                            else if (geoOk && dynRop)
                            {
                                lines.Add("[OK]   Geo Renderer: Supported (MSAA up to " + msaa + "x, AF up to " + aniso + "x)");
                            }
                            else if (geoOk)
                            {
                                lines.Add("[OK]   Geo Renderer: Supported (static pipeline mode, MSAA up to " + msaa + "x, AF up to " + aniso + "x)");
                            }
                            else
                            {
                                lines.Add("[WARN] Geo Renderer: Unsupported (missing dual-source blend; fallback to paraLLEl-GS)");
                                warns.Add("Geo renderer requires dual-source blend; the game will automatically use paraLLEl-GS (native PS2 resolution, no 2x-10x upscaling).");
                            }
                            lines.Add((isSoftwareCpu ? "[WARN] " : "[OK]   ") + "paraLLEl-GS: " + (isSoftwareCpu ? "Available (slow on CPU Vulkan)" : "Supported (software-accurate fallback, <= 16:9)"));

                            if (detectedGpus.Count > 0)
                            {
                                lines.Add("");
                                lines.Add("=== Detected Vulkan Devices (" + detectedGpus.Count + ") ===");
                                foreach (string entry in detectedGpus)
                                {
                                    string[] parts = entry.Split('|');
                                    if (parts.Length >= 5)
                                    {
                                        string dName = parts[0].Trim();
                                        string dType = parts[1].Trim();
                                        string dApi = parts[2].Trim();
                                        string dDrv = parts[3].Trim();
                                        string dStat = parts[4].Trim();
                                        string mark = string.Equals(dStat, "selected", StringComparison.OrdinalIgnoreCase) ? " * " : "   ";
                                        lines.Add(mark + dName + " — " + dType + ", " + dApi + ", " + dDrv + " [" + dStat + "]");
                                    }
                                    else
                                    {
                                        lines.Add("   " + entry);
                                    }
                                }
                            }

                            // 6. Ray Tracing, Upscalers & Frame Generation (with max supported version per GPU)
                            string upDir = UpscalerDir();
                            bool hasFsrDll = File.Exists(System.IO.Path.Combine(upDir, "amd_fidelityfx_loader_vk.dll")) &&
                                             File.Exists(System.IO.Path.Combine(upDir, "amd_fidelityfx_upscaler_vk.dll"));
                            bool hasDlssDll = File.Exists(System.IO.Path.Combine(upDir, "sl.interposer.dll")) &&
                                              File.Exists(System.IO.Path.Combine(upDir, "nvngx_dlss.dll"));
                            bool hasRrDll = File.Exists(System.IO.Path.Combine(upDir, "sl.dlss_d.dll")) &&
                                            File.Exists(System.IO.Path.Combine(upDir, "nvngx_dlssd.dll"));
                            bool hasFgDll = File.Exists(System.IO.Path.Combine(upDir, "sl.dlss_g.dll")) &&
                                            File.Exists(System.IO.Path.Combine(upDir, "nvngx_dlssg.dll"));

                            bool isRtx = isNvidia && (gpu.IndexOf("RTX", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                      Regex.IsMatch(gpu, @"\b(A[2456]\d{3}|L40|L4)\b", RegexOptions.IgnoreCase));
                            bool isRtx50 = isNvidia && (Regex.IsMatch(gpu, @"RTX\s*50\d{2}", RegexOptions.IgnoreCase) ||
                                                        gpu.IndexOf("Blackwell", StringComparison.OrdinalIgnoreCase) >= 0);
                            bool isRtx40 = isNvidia && (Regex.IsMatch(gpu, @"RTX\s*40\d{2}", RegexOptions.IgnoreCase) ||
                                                        Regex.IsMatch(gpu, @"RTX\s*\d{4}\s*Ada", RegexOptions.IgnoreCase));
                            bool isAmdRdna4 = isAmd && Regex.IsMatch(gpu, @"RX\s*9\d{3}", RegexOptions.IgnoreCase);

                            bool hagsEnabled = false;
                            try
                            {
                                object hagsVal = Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", null);
                                if (hagsVal != null) hagsEnabled = Convert.ToInt32(hagsVal) == 2;
                            }
                            catch { }

                            lines.Add("");
                            lines.Add("=== Ray Tracing, Upscalers & Frame Generation ===");

                            // 6a. Geo RT
                            bool rtReady = geoOk && hasRt && hasBindless && !isSoftwareCpu;
                            if (rtReady)
                            {
                                lines.Add("[OK]   Geo RT: Supported (Vulkan Ray Query 1.0 + Bindless)");
                                string denoiserMax = isRtx
                                    ? "ReBLUR, SVGF, NVIDIA DLSS Ray Reconstruction 4.5 (Preset F) [" + (hasRrDll ? "DLLs installed" : "DLLs not downloaded") + "]"
                                    : "ReBLUR, SVGF (DLSS Ray Reconstruction requires NVIDIA RTX)";
                                lines.Add("[OK]   RT Denoisers: " + denoiserMax);
                            }
                            else
                            {
                                lines.Add("[INFO] Geo RT: Not supported on this GPU/driver (standard Geo Renderer unaffected)");
                            }

                            // 6b. AMD FSR Upscaler
                            string fsrMaxVer = isAmdRdna4 ? "AMD FSR 4.1.2 (ML, RDNA 4)" : "AMD FSR 3.1.6 (Vulkan)";
                            lines.Add("[OK]   AMD FSR: Up to " + fsrMaxVer + " [" + (hasFsrDll ? "DLLs installed" : "Not downloaded — Options -> RT & Upscaling") + "]");

                            // 6c. NVIDIA DLSS Upscaler
                            if (isRtx)
                            {
                                lines.Add("[OK]   NVIDIA DLSS: Up to DLSS 4.5 (Transformer K/L/M, NGX 310.9.16) [" + (hasDlssDll ? "DLLs installed" : "Not downloaded — Options -> RT & Upscaling") + "]");
                            }
                            else if (isNvidia)
                            {
                                lines.Add("[INFO] NVIDIA DLSS: Not supported on non-RTX GPU (use AMD FSR 3.1.6)");
                            }
                            else
                            {
                                lines.Add("[INFO] NVIDIA DLSS: NVIDIA RTX only (use " + fsrMaxVer + ")");
                            }

                            // 6d. Frame Generation
                            if (isRtx50)
                            {
                                lines.Add((hagsEnabled ? "[OK]   " : "[WARN] ") + "Frame Generation: Up to DLSS Multi-Frame Gen 4x (RTX 50) [" + (hasFgDll ? "DLLs installed" : "Not downloaded") + "]");
                                if (!hagsEnabled) warns.Add("Windows Hardware-Accelerated GPU Scheduling (HAGS) is OFF: enable it in Windows Graphics Settings to use DLSS Frame Generation / MFG.");
                            }
                            else if (isRtx40)
                            {
                                lines.Add((hagsEnabled ? "[OK]   " : "[WARN] ") + "Frame Generation: Up to DLSS Frame Gen 2x (RTX 40) [" + (hasFgDll ? "DLLs installed" : "Not downloaded") + "]");
                                if (!hagsEnabled) warns.Add("Windows Hardware-Accelerated GPU Scheduling (HAGS) is OFF: enable it in Windows Graphics Settings to use DLSS Frame Generation.");
                            }
                            else if (isRtx)
                            {
                                lines.Add("[INFO] Frame Generation: Requires RTX 40+ (FG 2x) or RTX 50+ (MFG 3x/4x)");
                            }
                            else
                            {
                                lines.Add("[INFO] Frame Generation: NVIDIA RTX 40+ / 50+ only");
                            }
                        }
                        else
                        {
                            string err = kv.ContainsKey("VK_ERROR") ? kv["VK_ERROR"] : "No compatible Vulkan 1.2+ GPU detected.";
                            lines.Add("[FAIL] Vulkan GPU: " + err);
                            fails.Add(err + " Update your graphics driver.");
                            if (detectedGpus.Count > 0)
                            {
                                lines.Add("");
                                lines.Add("=== Detected Vulkan Devices (" + detectedGpus.Count + ") ===");
                                foreach (string entry in detectedGpus)
                                {
                                    string[] parts = entry.Split('|');
                                    if (parts.Length >= 5)
                                        lines.Add("   " + parts[0].Trim() + " — " + parts[1].Trim() + ", " + parts[2].Trim() + ", " + parts[3].Trim() + " [" + parts[4].Trim() + "]");
                                    else
                                        lines.Add("   " + entry);
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        lines.Add("[WARN] GPU probe failed: " + ex.Message);
                        warns.Add("Could not complete GPU capability probe: " + ex.Message);
                    }
                }
                else if (string.IsNullOrEmpty(probeExe))
                {
                    lines.Add("[FAIL] Runtime: ps2EntryRunner.exe not found in runtime folder.");
                    fails.Add("Runner executable is missing. Re-extract the Project Geo-Fortress archive.");
                }

                // Append summary notes
                if (fails.Count > 0)
                {
                    lines.Add("");
                    lines.Add("--- Blocking Issues ---");
                    foreach (string f in fails) lines.Add(" * " + f);
                }
                if (warns.Count > 0)
                {
                    lines.Add("");
                    lines.Add("--- Limitations / Recommendations ---");
                    foreach (string w in warns) lines.Add(" * " + w);
                }

                string reportText = string.Join(Environment.NewLine, lines);
                _window.Dispatcher.Invoke(() =>
                {
                    _compatReport.Text = reportText;
                    if (fails.Count > 0)
                    {
                        _compatVerdict.Text = "NOT COMPATIBLE";
                        _compatBadge.Background = new SolidColorBrush(Color.FromRgb(252, 232, 230));
                        _compatBadge.BorderBrush = new SolidColorBrush(Color.FromRgb(198, 72, 62));
                        _compatVerdict.Foreground = new SolidColorBrush(Color.FromRgb(158, 36, 28));
                        _compatSummary.Text = "Your system does not meet one or more mandatory requirements to launch Project Geo-Fortress. See blocking issues below.";
                    }
                    else if (warns.Count > 0)
                    {
                        _compatVerdict.Text = "CONDITIONAL (OK)";
                        _compatBadge.Background = new SolidColorBrush(Color.FromRgb(255, 244, 222));
                        _compatBadge.BorderBrush = new SolidColorBrush(Color.FromRgb(204, 146, 48));
                        _compatVerdict.Foreground = new SolidColorBrush(Color.FromRgb(142, 92, 16));
                        _compatSummary.Text = "Your system can run Project Geo-Fortress, with some limitations or recommended settings listed below.";
                    }
                    else
                    {
                        _compatVerdict.Text = "COMPATIBLE (OK)";
                        _compatBadge.Background = new SolidColorBrush(Color.FromRgb(230, 244, 234));
                        _compatBadge.BorderBrush = new SolidColorBrush(Color.FromRgb(76, 154, 99));
                        _compatVerdict.Foreground = new SolidColorBrush(Color.FromRgb(30, 107, 54));
                        _compatSummary.Text = "All system requirements are met. Geo renderer and 60 FPS mode are fully supported on your GPU.";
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
                Filter = "All supported disc images (*.iso;*.chd;*.bin;*.cue;*.img)|*.iso;*.chd;*.bin;*.cue;*.img|ISO image (*.iso)|*.iso|Compressed DVD (*.chd)|*.chd|BIN/CUE image (*.bin;*.cue)|*.bin;*.cue|All files (*.*)|*.*"
            };
            if (dlg.ShowDialog(_window) == true) StartInstallFromPath(dlg.FileName);
        }

        private void PickAndInstallFolder()
        {
            if (_busy) return;
            if (IsGameInstalled()) { MessageBox.Show(_window, "Game data is already installed.", "Project Geo-Fortress"); return; }
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = "Select the folder containing extracted Shining Force EXA (NTSC-U SLUS-21567 or NTSC-J SLPM-66646) disc files";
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
                if (IsGameInstalled())
                {
                    Console.WriteLine("progress 1 Already built");
                    Console.Out.Flush();
                    return 0;
                }
                if (string.IsNullOrWhiteSpace(sourcePath))
                {
                    Console.Error.WriteLine("Game files are missing. Please select your Shining Force EXA (SLUS-21567 / SLPM-66646) copy again.");
                    return 1;
                }

                string inputPath = System.IO.Path.GetFullPath(sourcePath);
                string targetDir = GetGameDataDir();
                string statusFile = System.IO.Path.Combine(_dataDir, "prepare_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".json");
                ExaDiscInstaller.ProgressBase = 0;
                ExaLauncherStatus.ProgressCallback = (fraction, message) =>
                {
                    string line = "progress " + fraction.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " " + (message ?? "");
                    Console.WriteLine(line);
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
                    {
                        Console.WriteLine("progress 0.02 Reading CUE sheet...");
                        Console.Out.Flush();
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
                        if (Directory.Exists(targetDir)) throw new IOException("Game data already exists. Remove the partial folder and try again.");
                        string decoder = System.IO.Path.Combine(_launcherDir, "tools", "GeoChdTool.exe");
                        if (!File.Exists(decoder)) throw new FileNotFoundException("The bundled CHD decoder is missing. Reinstall the release.");

                        Console.WriteLine("progress 0.02 Checking CHD backup...");
                        Console.Out.Flush();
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
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.GetBaseException().Message);
                return 1;
            }
            finally
            {
                ExaLauncherStatus.ProgressCallback = null;
                if (tempChdDir != null && Directory.Exists(tempChdDir))
                {
                    try { Directory.Delete(tempChdDir, true); } catch { }
                }
            }
        }

        public int RunPlayCli()
        {
            try
            {
                SyncExternalSettingsToRuntime();
                SyncFromRunnerIni();

                // In Big Picture mode, default to borderless fullscreen if no explicit window mode was written yet.
                if (string.Equals(Environment.GetEnvironmentVariable("RECOMPLAUNCHER_MODE"), "bigpicture", StringComparison.OrdinalIgnoreCase))
                {
                    var extIni = ReadRunnerSettings();
                    if (!extIni.ContainsKey("PS2X_WINDOW_MODE"))
                        _settings["windowMode"] = "borderless";
                }

                bool isJp;
                string expectedHash;
                string elfPath = ResolveElfPath(out isJp, out expectedHash);
                string runnerExe = PrepareRunnerBinary(isJp);

                if (!File.Exists(elfPath))
                {
                    Console.Error.WriteLine("Game executable " + System.IO.Path.GetFileName(elfPath) + " was not found.");
                    return 2;
                }
                if (_portable && !string.Equals(ComputeSha256Hex(elfPath), expectedHash, StringComparison.OrdinalIgnoreCase))
                {
                    Console.Error.WriteLine("Unsupported or corrupted " + System.IO.Path.GetFileName(elfPath) + " executable.");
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
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.GetBaseException().Message);
                return 1;
            }
        }

        public int Run(bool renderOnly, bool renderSettings)
        {
            BuildWindow();
            if (renderOnly)
            {
                _window.Show();
                if (renderSettings) _settingsBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                _window.UpdateLayout();
                var rtb = new RenderTargetBitmap((int)_window.ActualWidth, (int)_window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                rtb.Render((Visual)_window.Content);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(rtb));
                string outName = renderSettings ? "settings-panel.png" : "prototype.png";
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
            bool prepareMode = false;
            bool playMode = false;
            string gameArg = null;
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (arg == "--check") checkOnly = true;
                else if (arg == "--render-only") renderOnly = true;
                else if (arg == "--render-settings") { renderOnly = true; renderSettings = true; }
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

            if (prepareMode)
            {
                var app = new LauncherApp(rootDir, launcherDir);
                return app.RunPrepareCli(gameArg);
            }
            if (playMode)
            {
                var app = new LauncherApp(rootDir, launcherDir);
                return app.RunPlayCli();
            }

            try
            {
                string assetsDir = System.IO.Path.Combine(launcherDir, "assets");
                foreach (string asset in new[] { "launcher-art-boar.png", "reference-emblem.png", "project-sword.ico" })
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
                        return app.Run(renderOnly, renderSettings);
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
