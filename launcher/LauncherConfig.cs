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

namespace GeoFortress
{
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

    internal sealed partial class LauncherApp
    {
        private const bool ShowHdPackUi = false;
        private static bool IsHdPackKey(string key)
        {
            return string.Equals(key, "PS2X_HD_WORLD_PACK", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(key, "PS2X_HD_HUD_PACK", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(key, "PS2X_HD_VRAM_BUDGET_MB", StringComparison.OrdinalIgnoreCase);
        }

        private const string CacheSchemaMarkerName = ".cache_schema_v090";

        private static readonly OptionSpec[] OptionSpecs = new[]
        {
            // 1. General
            new OptionSpec { Tab="General", Section="INTERFACE & HUD", Key="PS2X_LANG", Label="Language", Description="Interface language for the launcher and in-game menu (Auto detects OS language).", Values=LauncherI18n.LangCodes, Shown=LauncherI18n.LangDisplayNames, Default="auto" },
            new OptionSpec { Tab="General", Key="PS2X_THEME", Label="Theme", Description="Interface theme for the launcher and all in-game overlays (Light default, Auto follows OS).", Values=new[]{"auto","light","dark"}, Shown=new[]{"Auto (System)","Light","Dark"}, Default="light" },
            new OptionSpec { Tab="General", Key="PS2X_SHOW_FPS", Label="Performance overlay (F3)", Description="On-screen FPS, frame time, and hardware telemetry mode.", Values=new[]{"0","1","bar","2"}, Shown=new[]{"Off","Compact","Top Bar","Detailed"}, Default="1" },
            new OptionSpec { Tab="General", Key="PS2X_FPS_POS", Label="Overlay position", Description="Screen corner for the performance overlay.", Values=new[]{"top_right","top_left","bottom_left","bottom_right"}, Shown=new[]{"Top right","Top left","Bottom left","Bottom right"}, Default="top_right" },
            new OptionSpec { Tab="General", Key="PS2X_PAD_PROMPTS", Label="Button prompts", Description="Button icon style for in-game prompts (Geo renderer) and the F1 menu (Auto switches live between gamepad and KB/M).", Values=new[]{"auto","ps","xbox","kbm"}, Shown=new[]{"Auto","PlayStation (×/○)","Xbox / Deck (A/B)","Keyboard & Mouse"}, Default="auto" },
            new OptionSpec { Tab="General", Key="PS2X_HIDE_HUD", Label="Hide gameplay HUD (F2)", Description="Hide gameplay HUD while keeping dialogs and menus visible.", Values=new[]{"0","1"}, Shown=new[]{"Off","On"}, Default="0" },
            new OptionSpec { Tab="General", Section="BEHAVIOR", Key="PS2X_PAUSE_MENU", Label="Pause in menu", Description="Pause gameplay while the menu is open (Auto keeps General, Display, Graphics, Ray Tracing & Audio live).", Values=new[]{"auto","on","off"}, Shown=new[]{"Auto","On","Off"}, Default="auto" },
            new OptionSpec { Tab="General", Key="PS2X_SKIP_INTRO", Label="Skip intro", Description="Automatically skip boot logos, opening movie, or both on startup.", Values=new[]{"off","logos","movie","all"}, Shown=new[]{"Off","Logos only","Intro movie only","Logos & intro"}, Default="off" },
            new OptionSpec { Tab="General", Key="PS2X_STATE_LOAD", Label="Auto-load savestate", Description="Load a savestate slot immediately on game boot.", Values=new[]{"","1","2","3","4","5","6","7","8","9"}, Shown=new[]{"Off","Slot 1","Slot 2","Slot 3","Slot 4","Slot 5","Slot 6","Slot 7","Slot 8","Slot 9"}, Default="" },

            // 2. Display
            new OptionSpec { Tab="Display", Section="OUTPUT & WINDOW", Key="PS2X_GS_BACKEND", Label="Renderer", Description="Native Vulkan Geo renderer or software-accurate paraLLEl-GS.", Values=new[]{"engine","parallel"}, Shown=new[]{"Geo renderer","paraLLEl-GS"}, Default="engine" },
            new OptionSpec { Tab="Display", Key="windowMode", Label="Display mode", Description="Borderless fullscreen or resizable desktop window.", Values=new[]{"windowed","borderless"}, Shown=new[]{"Windowed","Fullscreen"}, Default="borderless" },
            new OptionSpec { Tab="Display", Key="PS2X_ASPECT", Label="Aspect ratio", Description="Native widescreen & ultrawide camera expansion (no stretching).", Values=new[]{"4:3","16:10","16:9","21:9","32:9"}, Shown=new[]{"4:3","16:10","16:9","21:9 (Ultrawide)","32:9 (Super Ultrawide)"}, Default="16:9" },
            new OptionSpec { Tab="Display", Key="PS2X_PRESENT_FILTER", Label="Output filter", Description="Output scaling filter: Sharp (nearest), Smooth (area), Anti-Ringing Lanczos, or FSR 1.0 EASU.", Values=new[]{"0","1","lanczos","fsr1"}, Shown=new[]{"Sharp","Smooth","Lanczos (AR)","FSR 1.0 (EASU)"}, Default="1" },
            new OptionSpec { Tab="Display", Key="PS2X_SHARPEN", Label="Sharpening", Description="Adaptive Hybrid RCAS contrast sharpening without outline halos or noise amplification.", Values=new[]{"0","10","20","30","40","50","60","70","80","90","100"}, Shown=new[]{"Off","10%","20%","30%","40%","50%","60%","70%","80%","90%","100%"}, Default="0" },
            new OptionSpec { Tab="Display", Section="FRAME PACING", Key="PS2X_UNIFIED_FPS", Label="Frame rate", Description="30 FPS original, native 60 FPS, or >60 FPS 3D interpolation (Geo renderer). With DLSS FG/MFG, sets the output target (render rate = target / multiplier, min 60 FPS).", Values=new[]{"30","60","120","144","240","auto"}, Shown=new[]{"30 FPS","60 FPS","120 FPS","144 FPS","240 FPS","Match Hz"}, Default="60", VirtualKey=true },
            new OptionSpec { Tab="Display", Key="PS2X_PRESENT_PACING", Label="VSync", Description="FIFO sync, low-latency Mailbox (no tearing), or Off (timer / VRR). With DLSS FG/MFG, Reflex paces generated frames automatically.", Values=new[]{"vsync","mailbox","0"}, Shown=new[]{"On","Mailbox (fast)","Off (timer / VRR)"}, Default="mailbox" },
            new OptionSpec { Tab="Display", Key="PS2X_DYNAMIC_FPS", Label="Dynamic FPS", Description="Decouples 60 Hz game logic from GPU frame rate to prevent slow-motion below 60 FPS.", Values=new[]{"0","1"}, Shown=new[]{"Off","On"}, Default="0", NativeOnly=true },

            // 2. Graphics
            new OptionSpec { Tab="Graphics", Section="RESOLUTION & UPSCALING", Key="PS2X_GSN_SCALE", Label="Internal resolution", Description="3D render target scale multiplier (Geo renderer).", Values=new[]{"1","2","3","4","5","6","7","8","9","10"}, Shown=new[]{"1x (~480p)","2x (~720p)","3x (~1080p)","4x (~1440p)","5x (~4K)","6x (~4K+)","7x (~5K)","8x (~6K)","9x (~7K)","10x (~8K)"}, Default="1", NativeOnly=true },
            new OptionSpec { Tab="Graphics", Key="PS2X_UPSCALER", Label="Upscaler", Description="Temporal upscaling for Geo renderer & Geo RT: AMD FSR 3.1/4 or NVIDIA DLSS 3/4/4.5.", Values=new[]{"off","fsr","dlss"}, Shown=new[]{"Off","AMD FSR 3.1/4","NVIDIA DLSS 3/4/4.5"}, Default="off", NativeOnly=true },
            new OptionSpec { Tab="Graphics", Key="PS2X_UPSCALER_QUALITY", Label="Upscaler quality", Description="Internal render scale for FSR / DLSS (from Native AA / DLAA to Ultra Performance).", Values=new[]{"native","quality","balanced","performance","ultra_performance"}, Shown=new[]{"Native AA / DLAA (1.0x)","Quality (0.67x)","Balanced (0.58x)","Performance (0.50x)","Ultra Performance (0.33x)"}, Default="quality", NativeOnly=true },
            new OptionSpec { Tab="Graphics", Key="PS2X_DLSS_PRESET", Label="DLSS SR preset", Description="DLSS Transformer (K/L/M/J) or fast DLSS 3 CNN (E/F, recommended for RTX 20/30).", Values=new[]{"auto","k","l","m","j","e","f"}, Shown=new[]{"Auto (DLSS 4.5)","Preset K (DLSS 4)","Preset L (DLSS 4.5)","Preset M (DLSS 4.5)","Preset J (DLSS 4)","Preset E (DLSS 3 CNN)","Preset F (DLSS 3 CNN)"}, Default="auto", NativeOnly=true },
            new OptionSpec { Tab="Graphics", Key="PS2X_FRAME_GEN", Label="Frame generation", Description="NVIDIA DLSS Frame Generation (2x on RTX 40+, MFG 3x/4x on RTX 50+).", Values=new[]{"off","dlss_fg","dlss_mfg_3x","dlss_mfg_4x"}, Shown=new[]{"Off","DLSS FG (2x)","DLSS MFG (3x)","DLSS MFG (4x)"}, Default="off", NativeOnly=true },
            new OptionSpec { Tab="Graphics", Key="PS2X_GSN_MSAA", Label="MSAA", Description="Hardware multisampling (available up to 4x resolution when RT/Upscaler/FG are off).", Values=new[]{"1","2","4","8"}, Shown=new[]{"Off","2x","4x","8x"}, Default="1", NativeOnly=true },
            new OptionSpec { Tab="Graphics", Key="PS2X_POST_AA", Label="Post-process AA", Description="Post-process edge anti-aliasing pass.", Values=new[]{"off","fxaa","smaa"}, Shown=new[]{"Off","FXAA","SMAA"}, Default="off" },
            new OptionSpec { Tab="Graphics", Section="GEOMETRY & WORLD", Key="PS2X_GSN_ANISO", Label="Anisotropic filtering", Description="Improves 3D texture sharpness at oblique angles.", Values=new[]{"1","4","8","16"}, Shown=new[]{"Off","4x","8x","16x"}, Default="1", NativeOnly=true },
            new OptionSpec { Tab="Graphics", Key="PS2X_OUTLINES", Label="Model outlines", Description="Black cel-shading contour around characters and 3D objects.", Values=new[]{"0","thin","1"}, Shown=new[]{"Off","Thin (HD)","Original (PS2)"}, Default="1" },
            new OptionSpec { Tab="Graphics", Key="PS2X_TESSELLATION", Label="Geometry tessellation", Description="Smooth curved character or world geometry using OpenSubdiv (Geo renderer).", Values=new[]{"off","characters","all"}, Shown=new[]{"Off","Characters","All"}, Default="off", NativeOnly=true },
            new OptionSpec { Tab="Graphics", Key="PS2X_DRAW_DISTANCE", Label="Draw distance", Description="Extends character & object visibility without changing AI or aggro.", Values=new[]{"1","1.5","2","3"}, Shown=new[]{"1x (PS2)","1.5x","2x","3x"}, Default="1" },
            new OptionSpec { Tab="Graphics", Key="PS2X_DISTANCE_CULLING", Label="Distance haze", Description="Adjusts how far and how strongly distant scenery fades into background haze.", Values=new[]{"original","match","light","off"}, Shown=new[]{"Original (PS2)","Match draw dist.","Light haze","Off"}, Default="original" },
            new OptionSpec { Tab="Graphics", Section="2D & EFFECTS", Key="PS2X_GSN_SPRITE_FILTER", Label="Sprite filtering", Description="Sharp unfiltered (Off) or bilinear (On) for portraits, HUD & 2D sprites.", Values=new[]{"0","1"}, Shown=new[]{"Off (Sharp)","On (Bilinear)"}, Default="0", NativeOnly=true },
            new OptionSpec { Tab="Graphics", Key="PS2X_NATIVE_BLUR", Label="Dialog & DoF blur", Description="Matches native 1x blur softness for dialog backgrounds and depth-of-field at high resolutions.", Values=new[]{"0","1"}, Shown=new[]{"Off","On"}, Default="1", NativeOnly=true },
            new OptionSpec { Tab="Graphics", Key="PS2X_ANTI_BLUR", Label="PS2 anti-blur", Description="Removes PS2 interlace / half-pixel anti-flicker softening (paraLLEl-GS only).", Values=new[]{"0","1"}, Shown=new[]{"Off","On"}, Default="1" },
            new OptionSpec { Tab="Graphics", Key="PS2X_HD_WORLD_PACK", Label="HD textures (3D / PBR)", Description="Load optional user-supplied HD 3D textures and PBR maps from hd_packs/.", Values=new[]{"0","1"}, Shown=new[]{"Off","On"}, Default="0", NativeOnly=true },
            new OptionSpec { Tab="Graphics", Key="PS2X_HD_HUD_PACK", Label="HD HUD & portraits", Description="Load optional user-supplied HD 2D HUD, portrait, and font packs from hd_packs/.", Values=new[]{"0","1"}, Shown=new[]{"Off","On"}, Default="0", NativeOnly=true },
            new OptionSpec { Tab="Graphics", Key="PS2X_HD_VRAM_BUDGET_MB", Label="HD VRAM budget", Description="Maximum VRAM budget for cached HD textures (Auto adapts to GPU memory).", Values=new[]{"0","256","512","1024","2048"}, Shown=new[]{"Auto","256 MB","512 MB","1024 MB","2048 MB"}, Default="0", NativeOnly=true },

            // 3. Ray Tracing
            new OptionSpec { Tab="RtUpscaling", Section="GEO RT", Key="PS2X_PT_MODE", Label="Geo RT", Description="Real-time hardware ray-traced soft shadows, reflections & GI (requires RT GPU).", Values=new[]{"0","2"}, Shown=new[]{"Off","On"}, Default="0", NativeOnly=true },
            new OptionSpec { Tab="RtUpscaling", Key="PS2X_RT_QUALITY", Label="RT quality", Description="Normal: soft shadows, reflections, GI & refraction. High: adds deep RTAO, RT-lit reflections & volumetric lighting.", Values=new[]{"normal","high"}, Shown=new[]{"Normal","High"}, Default="high", NativeOnly=true },
            new OptionSpec { Tab="RtUpscaling", Section="DENOISING", Key="PS2X_PT_DENOISER", Label="RT denoiser", Description="RT denoiser: cross-vendor SVGF+ or NVIDIA DLSS Ray Reconstruction.", Values=new[]{"svgf","dlss_rr"}, Shown=new[]{"SVGF+ (Cross-Vendor)","NVIDIA DLSS RR (4/4.5)"}, Default="svgf", NativeOnly=true },
            new OptionSpec { Tab="RtUpscaling", Key="PS2X_DLSS_RR_PRESET", Label="DLSS RR preset", Description="Ray Reconstruction Transformer preset: D / E (DLSS 4.0) or F (DLSS 4.5).", Values=new[]{"auto","d","e","f"}, Shown=new[]{"Auto (DLSS 4.5 F)","Preset D (DLSS 4 RR)","Preset E (DLSS 4 RR)","Preset F (DLSS 4.5 RR)"}, Default="auto", NativeOnly=true },

            // 5. Audio
            new OptionSpec { Tab="Audio", Section="AUDIO", Key="PS2X_AUDIO_VOLUME", Label="Master volume", Description="Overall game audio output volume (0% to 100%).", Values=new[]{"0","5","10","15","20","25","30","35","40","45","50","55","60","65","70","75","80","85","90","95","100"}, Shown=new[]{"0%","5%","10%","15%","20%","25%","30%","35%","40%","45%","50%","55%","60%","65%","70%","75%","80%","85%","90%","95%","100%"}, Default="100" },
            new OptionSpec { Tab="Audio", Key="PS2X_AUDIO_MUTE", Label="Mute audio (M)", Description="Mute all game audio output.", Values=new[]{"0","1"}, Shown=new[]{"Off","On"}, Default="0" },
            new OptionSpec { Tab="Audio", Key="PS2X_MUTE_BG", Label="Mute in background", Description="Automatically mute game audio when the window loses focus.", Values=new[]{"0","1"}, Shown=new[]{"Off","On"}, Default="1" },
            new OptionSpec { Tab="Audio", Key="PS2X_AUDIO_INTERP", Label="Audio interpolation", Description="SPU2 voice resampling filter: PS2 Gaussian, Cubic Hermite, or 8-tap Windowed Sinc.", Values=new[]{"gaussian","cubic","sinc"}, Shown=new[]{"Gaussian (PS2)","Cubic","Sinc (8-tap)"}, Default="sinc" },

            // Debug (inside collapsible Advanced section of Data & Saves)
            new OptionSpec { Tab="Debug", Key="PS2X_EE_CYCLE_SCALE", Label="EE cycle scale", Description="CPU timing throttle: 0 = unlimited host speed, 1 = native EE.", Values=new[]{"0","1"}, Shown=new[]{"0 - Unlimited","1 - Native EE"}, Default="0" },
            new OptionSpec { Tab="Debug", Key="PS2X_DRAWSTATS", Label="Draw statistics", Description="Log per-frame draw call statistics to stderr.", Values=new[]{"0","1"}, Shown=new[]{"Off","On"}, Default="0" },
            new OptionSpec { Tab="Debug", Key="PS2X_DIALOG_TRACE", Label="Dialog trace", Description="Log 60 FPS dialog & camera script trace to stderr.", Values=new[]{"0","1"}, Shown=new[]{"Off","On"}, Default="0" },
        };

        private static bool IsProtectedWorldCacheFileName(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return false;
            string lower = fileName.ToLowerInvariant();
            if (lower == "world_road_uv.bin") return true;
            return lower.StartsWith("world_subdiv_l0_", StringComparison.Ordinal) &&
                   lower.EndsWith(".bin", StringComparison.Ordinal);
        }

        private static bool IsLegacyShaderCacheFileName(string fileName)
        {
            if (string.IsNullOrEmpty(fileName) || IsProtectedWorldCacheFileName(fileName)) return false;
            string lower = fileName.ToLowerInvariant();
            if (lower == "sfexa_geo_pipeline.cache" ||
                lower == "sfexa_present_pipeline.cache" ||
                lower == "pipeline_cache.bin")
                return true;
            if (lower.EndsWith(".cache", StringComparison.Ordinal))
                return true;
            return lower.StartsWith("gsn_pipeline_cache_", StringComparison.Ordinal) &&
                   lower.EndsWith(".bin", StringComparison.Ordinal);
        }

        private string GetScreenshotsDir()
        {
            if (!string.IsNullOrEmpty(_recompDataDir))
                return System.IO.Path.Combine(_recompDataDir, "screenshots");
            string dir = System.IO.Path.Combine(_portable ? _root : _dataDir, "screenshots");
            if (!Directory.Exists(dir))
            {
                string alt = System.IO.Path.Combine(_dataDir, "screenshots");
                if (Directory.Exists(alt)) return alt;
            }
            return dir;
        }

        internal static string GetControlsPathForSettingsIni(string settingsIniPath)
        {
            if (string.IsNullOrEmpty(settingsIniPath)) return null;
            const string suffix = ".settings.ini";
            if (settingsIniPath.Length > suffix.Length &&
                settingsIniPath.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                return settingsIniPath.Substring(0, settingsIniPath.Length - suffix.Length) + ".controls.ini";
            return System.IO.Path.ChangeExtension(settingsIniPath, ".controls.ini");
        }

        private static string MakeUniqueTempPath(string destPath)
        {
            return destPath + ".tmp." + Process.GetCurrentProcess().Id + "." + Guid.NewGuid().ToString("N");
        }

        private static void WriteAllTextAtomic(string destPath, string content, Encoding encoding)
        {
            string dir = System.IO.Path.GetDirectoryName(destPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = MakeUniqueTempPath(destPath);
            try
            {
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var sw = new StreamWriter(fs, encoding))
                {
                    sw.Write(content ?? "");
                    sw.Flush();
                    fs.Flush(true);
                }
                ReplaceFile(tmp, destPath);
                tmp = null;
            }
            finally
            {
                if (tmp != null)
                {
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                }
            }
        }

        private static void WriteAllLinesAtomic(string destPath, string[] lines, Encoding encoding)
        {
            string joined = (lines != null && lines.Length > 0)
                ? (string.Join(Environment.NewLine, lines) + Environment.NewLine)
                : "";
            WriteAllTextAtomic(destPath, joined, encoding);
        }

        private static void CopyFileAtomic(string srcPath, string destPath)
        {
            string dir = System.IO.Path.GetDirectoryName(destPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = MakeUniqueTempPath(destPath);
            try
            {
                File.Copy(srcPath, tmp, true);
                ReplaceFile(tmp, destPath);
                tmp = null;
            }
            finally
            {
                if (tmp != null)
                {
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                }
            }
        }

        private void SyncExternalSettingsToRuntime()
        {
            if (!string.IsNullOrEmpty(_externalSettingsFile) && File.Exists(_externalSettingsFile) &&
                !string.Equals(_externalSettingsFile, _runtimeSettingsFile, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    Directory.CreateDirectory(_runnerDirectory);
                    CopyFileAtomic(_externalSettingsFile, _runtimeSettingsFile);
                }
                catch { }
            }
            if (!string.IsNullOrEmpty(_externalControlsFile) && File.Exists(_externalControlsFile) &&
                !string.Equals(_externalControlsFile, _runtimeControlsFile, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    Directory.CreateDirectory(_runnerDirectory);
                    CopyFileAtomic(_externalControlsFile, _runtimeControlsFile);
                }
                catch { }
            }
        }

        private void SyncRuntimeSettingsToExternal()
        {
            if (!string.IsNullOrEmpty(_externalSettingsFile) && File.Exists(_runtimeSettingsFile) &&
                !string.Equals(_externalSettingsFile, _runtimeSettingsFile, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    CopyFileAtomic(_runtimeSettingsFile, _externalSettingsFile);
                }
                catch { }
            }
            if (!string.IsNullOrEmpty(_externalControlsFile) && File.Exists(_runtimeControlsFile) &&
                !string.Equals(_externalControlsFile, _runtimeControlsFile, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    CopyFileAtomic(_runtimeControlsFile, _externalControlsFile);
                }
                catch { }
            }
        }

        private void SyncRunnerIniToRuntime(string runnerExe)
        {
            if (string.IsNullOrEmpty(runnerExe) || !string.IsNullOrEmpty(_externalSettingsFile)) return;
            string runnerIni = System.IO.Path.ChangeExtension(runnerExe, ".settings.ini");
            if (!string.Equals(runnerIni, _runtimeSettingsFile, StringComparison.OrdinalIgnoreCase) && File.Exists(runnerIni))
            {
                try { CopyFileAtomic(runnerIni, _runtimeSettingsFile); } catch { }
            }
            string runnerCtrl = System.IO.Path.ChangeExtension(runnerExe, ".controls.ini");
            if (!string.Equals(runnerCtrl, _runtimeControlsFile, StringComparison.OrdinalIgnoreCase))
            {
                if (File.Exists(runnerCtrl))
                {
                    try { CopyFileAtomic(runnerCtrl, _runtimeControlsFile); } catch { }
                }
                else if (File.Exists(_runtimeControlsFile))
                {
                    try { File.Delete(_runtimeControlsFile); } catch { }
                }
            }
        }

        private void LoadControlsConfig(bool preferControlsFile = false)
        {
            string ctrlPath = _runtimeControlsFile;
            if (!File.Exists(ctrlPath) && !string.IsNullOrEmpty(_runnerSource))
            {
                string srcCtrl = System.IO.Path.ChangeExtension(_runnerSource, ".controls.ini");
                if (File.Exists(srcCtrl)) ctrlPath = srcCtrl;
                else if (!string.IsNullOrEmpty(_runnerDirectory))
                {
                    string jpCtrl = System.IO.Path.Combine(_runnerDirectory, "ps2EntryRunner_jp.controls.ini");
                    if (File.Exists(jpCtrl)) ctrlPath = jpCtrl;
                }
            }
            string iniPath = _runtimeSettingsFile;
            if (!preferControlsFile && !File.Exists(iniPath) && !string.IsNullOrEmpty(_runnerSource))
                iniPath = System.IO.Path.ChangeExtension(_runnerSource, ".settings.ini");

            bool iniNewer = !preferControlsFile && _underRecompLauncher;
            if (!preferControlsFile && !iniNewer && !string.IsNullOrEmpty(iniPath) && File.Exists(iniPath) &&
                !string.IsNullOrEmpty(ctrlPath) && File.Exists(ctrlPath))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(iniPath) > File.GetLastWriteTimeUtc(ctrlPath))
                        iniNewer = true;
                }
                catch { }
            }
            var ini = preferControlsFile
                ? (File.Exists(_runtimeSettingsFile) ? ReadIniFile(_runtimeSettingsFile) : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase))
                : ReadRunnerSettings();
            _controlsConfig = ControlsConfig.ResolveStartup(ctrlPath, ini, iniNewer);
        }

        private void DeleteControlsFilesForReset()
        {
            var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(_runtimeControlsFile)) candidates.Add(_runtimeControlsFile);
            if (!string.IsNullOrEmpty(_externalControlsFile)) candidates.Add(_externalControlsFile);
            if (!string.IsNullOrEmpty(_runnerDirectory))
            {
                candidates.Add(System.IO.Path.Combine(_runnerDirectory, "ps2EntryRunner.controls.ini"));
                candidates.Add(System.IO.Path.Combine(_runnerDirectory, "ps2EntryRunner_jp.controls.ini"));
            }
            if (!string.IsNullOrEmpty(_runnerSource))
                candidates.Add(System.IO.Path.ChangeExtension(_runnerSource, ".controls.ini"));
            string jpSrc = GetRunnerSourceForRegion(true);
            if (!string.IsNullOrEmpty(jpSrc))
                candidates.Add(System.IO.Path.ChangeExtension(jpSrc, ".controls.ini"));

            foreach (string p in candidates)
            {
                try { if (File.Exists(p)) File.Delete(p); } catch { }
            }
        }

        private void WriteControlsFile(ControlsConfig cfg)
        {
            if (cfg == null || string.IsNullOrEmpty(_runtimeControlsFile)) return;
            WriteAllTextAtomic(_runtimeControlsFile, cfg.SerializeIni(), new UTF8Encoding(false));
            SyncRuntimeSettingsToExternal();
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

        private static string NormalizeTessellation(string val)
        {
            string s = (val ?? "").Trim().ToLowerInvariant();
            if (s == "0" || s == "off" || s == "false" || s == "none" || string.IsNullOrEmpty(s)) return "off";
            if (s == "1" || s == "chars" || s == "char" || s == "characters") return "characters";
            if (s == "2" || s == "world" || s == "all" || s == "true") return "all";
            return s;
        }

        private static string NormalizePresentFilter(string val)
        {
            string s = (val ?? "").Trim().ToLowerInvariant();
            if (s == "0" || s == "sharp" || s == "nearest") return "0";
            if (s == "1" || s == "smooth" || s == "area") return "1";
            if (s == "2" || s == "lanczos") return "lanczos";
            if (s == "3" || s == "fsr1" || s == "easu") return "fsr1";
            return "1";
        }

        private static string NormalizeSharpen(string val)
        {
            string s = (val ?? "").Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(s) || s == "off") return "0";
            int n;
            if (!int.TryParse(s, out n)) return "0";
            if (n < 0) n = 0;
            if (n > 100) n = 100;
            return (((n + 5) / 10) * 10).ToString();
        }

        private void EnsureShaderCacheSchema()
        {
            try
            {
                string cacheDir = GetShaderCacheDir();
                string marker = System.IO.Path.Combine(cacheDir, CacheSchemaMarkerName);
                if (File.Exists(marker)) return;

                if (Directory.Exists(cacheDir))
                {
                    foreach (var fi in new DirectoryInfo(cacheDir).GetFiles("*", SearchOption.AllDirectories))
                    {
                        if (string.Equals(fi.Name, CacheSchemaMarkerName, StringComparison.OrdinalIgnoreCase)) continue;
                        if (IsProtectedWorldCacheFileName(fi.Name)) continue;
                        if (IsLegacyShaderCacheFileName(fi.Name))
                        {
                            try { fi.Delete(); } catch { }
                        }
                    }
                }
                if (!string.IsNullOrEmpty(_recompDataDir))
                {
                    string parentCache = System.IO.Path.Combine(_recompDataDir, "cache");
                    if (Directory.Exists(parentCache))
                    {
                        foreach (var fi in new DirectoryInfo(parentCache).GetFiles("*", SearchOption.TopDirectoryOnly))
                        {
                            if (IsLegacyShaderCacheFileName(fi.Name))
                            {
                                try { fi.Delete(); } catch { }
                            }
                        }
                    }
                }
                if (!string.IsNullOrEmpty(_runnerDirectory) && Directory.Exists(_runnerDirectory))
                {
                    foreach (var fi in new DirectoryInfo(_runnerDirectory).GetFiles("*", SearchOption.TopDirectoryOnly))
                    {
                        if (IsLegacyShaderCacheFileName(fi.Name))
                        {
                            try { fi.Delete(); } catch { }
                        }
                    }
                }
                Directory.CreateDirectory(cacheDir);
                File.WriteAllText(marker, "v0.9.0\n", new UTF8Encoding(false));
            }
            catch { }
        }

        private static bool IsValidLangCode(string val)
        {
            if (string.IsNullOrWhiteSpace(val)) return false;
            switch (val.Trim().ToLowerInvariant())
            {
                case "auto":
                case "en":
                case "ru":
                case "ja":
                case "es":
                case "fr":
                case "pt":
                case "zh":
                    return true;
                default:
                    return false;
            }
        }

        private static void TryBackupPre090File(string srcPath)
        {
            if (string.IsNullOrEmpty(srcPath) || !File.Exists(srcPath)) return;
            try
            {
                string bakPath = System.IO.Path.ChangeExtension(srcPath, ".v08.bak");
                if (!File.Exists(bakPath))
                    File.Copy(srcPath, bakPath, false);
            }
            catch { }
        }

        private string GetConfigSchemaMarkerPath()
        {
            string dir = !string.IsNullOrEmpty(_recompDataDir)
                ? _recompDataDir
                : System.IO.Path.GetDirectoryName(_settingsJsonPath);
            return System.IO.Path.Combine(dir, ConfigSchemaMarkerName);
        }

        private void StampConfigSchemaMarkers()
        {
            try
            {
                string primary = GetConfigSchemaMarkerPath();
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(primary));
                if (!File.Exists(primary))
                    File.WriteAllText(primary, "v0.9.0\n", new UTF8Encoding(false));
                string iniDir = System.IO.Path.GetDirectoryName(_runtimeSettingsFile);
                if (!string.IsNullOrEmpty(iniDir) && Directory.Exists(iniDir))
                {
                    string iniMarker = System.IO.Path.Combine(iniDir, ConfigSchemaMarkerName);
                    if (!File.Exists(iniMarker))
                        File.WriteAllText(iniMarker, "v0.9.0\n", new UTF8Encoding(false));
                }
            }
            catch { }
        }

        private static string NormalizeAudioVolume(string val)
        {
            string s = (val ?? "").Trim();
            int n;
            if (!int.TryParse(s, out n)) return "100";
            if (n < 0) n = 0;
            if (n > 100) n = 100;
            return (((n + 2) / 5) * 5).ToString();
        }

        private static string NormalizeBool(string val, bool defaultOn)
        {
            string s = (val ?? "").Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(s)) return defaultOn ? "1" : "0";
            if (s == "0" || s == "false" || s == "off" || s == "no" || s == "disabled") return "0";
            if (s == "1" || s == "true" || s == "on" || s == "yes" || s == "enabled") return "1";
            return defaultOn ? "1" : "0";
        }

        private static string NormalizeMuteBg(string val)
        {
            return NormalizeBool(val, true);
        }

        private static string NormalizePauseMenu(string val)
        {
            string s = (val ?? "").Trim().ToLowerInvariant();
            if (s == "on" || s == "1" || s == "true") return "on";
            if (s == "off" || s == "0" || s == "false") return "off";
            return "auto";
        }

        private static string NormalizeFpsPos(string val)
        {
            string s = (val ?? "").Trim().ToLowerInvariant();
            if (s == "top_left" || s == "1") return "top_left";
            if (s == "bottom_left" || s == "2") return "bottom_left";
            if (s == "bottom_right" || s == "3") return "bottom_right";
            return "top_right";
        }

        private static string NormalizePtDenoiser(string val)
        {
            string s = (val ?? "").Trim().ToLowerInvariant();
            if (s == "dlss_rr" || s == "rr" || s == "1") return "dlss_rr";
            // Silently migrate legacy "reblur", "0", "native", "nrd", "fast", "2", empty, or unknown -> "svgf".
            return "svgf";
        }

        private void LoadPreferences(bool iniMissingWithExistingJson = false, bool migratedPortableConfig = false)
        {
            foreach (var spec in OptionSpecs)
                _settings[spec.Key] = spec.Default;
            _settings["PS2X_60FPS"] = "1";
            _settings["PS2X_TARGET_FPS"] = "60";

            Dictionary<string, object> jsonMap = null;
            int jsonConfigVersion = 0;
            bool jsonExists = File.Exists(_settingsJsonPath);
            if (jsonExists)
            {
                try
                {
                    var ser = new JavaScriptSerializer();
                    jsonMap = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(_settingsJsonPath, Encoding.UTF8));
                    if (jsonMap != null && jsonMap.ContainsKey("configVersion") && jsonMap["configVersion"] != null)
                        int.TryParse(Convert.ToString(jsonMap["configVersion"]), out jsonConfigVersion);
                }
                catch { jsonMap = null; }
            }

            bool activeIniExists = File.Exists(_runtimeSettingsFile);
            var activeIni = activeIniExists ? ReadIniFile(_runtimeSettingsFile) : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            int iniConfigVersion = 0;
            if (activeIni.ContainsKey("PS2X_CONFIG_VERSION"))
                int.TryParse(activeIni["PS2X_CONFIG_VERSION"], out iniConfigVersion);

            string primaryMarker = GetConfigSchemaMarkerPath();
            string iniDirPath = System.IO.Path.GetDirectoryName(_runtimeSettingsFile);
            string iniMarker = !string.IsNullOrEmpty(iniDirPath) ? System.IO.Path.Combine(iniDirPath, ConfigSchemaMarkerName) : "";
            bool alreadyMigrated = File.Exists(primaryMarker) || (!string.IsNullOrEmpty(iniMarker) && File.Exists(iniMarker));

            // M-P1-11:
            // (a) A valid v2 settings.json with a missing .settings.ini regenerates .settings.ini from settings.json
            //     instead of wiping all 40+ settings.
            // (b) A partial RecompLauncher / user INI lacking PS2X_CONFIG_VERSION is merged cleanly without resetting
            //     user choices to factory defaults (only explicit v1 or pre-0.9.0 legacy keys trigger one-time reset).
            bool jsonIsV2 = jsonExists && jsonMap != null && jsonConfigVersion >= CurrentConfigVersion;
            bool hasLegacyPre090IniKeys = activeIniExists && (
                activeIni.ContainsKey("PS2X_GSN_OUTPUT_SCALE") ||
                activeIni.ContainsKey("PS2X_GSN_XCLUT") ||
                activeIni.ContainsKey("PS2X_GSN_GPU_PRESENT") ||
                (activeIni.ContainsKey("PS2X_GS_BACKEND") && string.Equals(activeIni["PS2X_GS_BACKEND"], "native", StringComparison.OrdinalIgnoreCase)));
            bool jsonLegacy = !alreadyMigrated && jsonExists && jsonConfigVersion < CurrentConfigVersion;
            bool iniLegacy = !alreadyMigrated && activeIniExists && activeIni.Count > 0 &&
                             ((iniConfigVersion > 0 && iniConfigVersion < CurrentConfigVersion) || hasLegacyPre090IniKeys);
            bool regenerateMissingIniFromV2Json = iniMissingWithExistingJson && jsonIsV2 && !activeIniExists;

            if (!_skipConfigMigration && (jsonLegacy || iniLegacy))
            {
                // Preserve user identity / install choices across one-time 0.9.0 reset.
                if (jsonMap != null)
                {
                    if (jsonMap.ContainsKey("hideWhilePlaying") && jsonMap["hideWhilePlaying"] is bool)
                        _hideWhilePlaying = (bool)jsonMap["hideWhilePlaying"];
                    if (jsonMap.ContainsKey("region") && jsonMap["region"] != null)
                    {
                        string r = Convert.ToString(jsonMap["region"]).Trim().ToLowerInvariant();
                        if (r == "us" || r == "jp" || r == "auto") _selectedRegion = r;
                    }
                }
                string preservedLang = "auto";
                if (activeIni.ContainsKey("PS2X_LANG") && IsValidLangCode(activeIni["PS2X_LANG"]))
                    preservedLang = activeIni["PS2X_LANG"].Trim().ToLowerInvariant();
                else if (jsonMap != null && jsonMap.ContainsKey("PS2X_LANG") && jsonMap["PS2X_LANG"] != null && IsValidLangCode(Convert.ToString(jsonMap["PS2X_LANG"])))
                    preservedLang = Convert.ToString(jsonMap["PS2X_LANG"]).Trim().ToLowerInvariant();

                if (jsonLegacy) TryBackupPre090File(_settingsJsonPath);
                if (iniLegacy) TryBackupPre090File(_runtimeSettingsFile);

                _settings["PS2X_LANG"] = preservedLang;
                _settings["PS2X_UNIFIED_FPS"] = ComputeUnifiedFps(_settings["PS2X_60FPS"], _settings["PS2X_TARGET_FPS"]);
                _debugEnvText = "";
                _selectedGpu = "auto";
                _geoBackup.Clear();

                try
                {
                    SavePreferences(true, false);
                    if (string.IsNullOrEmpty(_externalSettingsFile))
                    {
                        string jpIniPath = System.IO.Path.Combine(_runnerDirectory, "ps2EntryRunner_jp.settings.ini");
                        if (File.Exists(jpIniPath) && !string.Equals(jpIniPath, _runtimeSettingsFile, StringComparison.OrdinalIgnoreCase))
                        {
                            var jpIni = ReadIniFile(jpIniPath);
                            int jpVer = 0;
                            if (jpIni.ContainsKey("PS2X_CONFIG_VERSION"))
                                int.TryParse(jpIni["PS2X_CONFIG_VERSION"], out jpVer);
                            if (jpVer > 0 && jpVer < CurrentConfigVersion)
                            {
                                TryBackupPre090File(jpIniPath);
                                CopyFileAtomic(_runtimeSettingsFile, jpIniPath);
                            }
                        }
                    }
                    StampConfigSchemaMarkers();
                }
                catch { }
                LauncherI18n.SetLangSetting(_settings["PS2X_LANG"]);
                LoadControlsConfig(true);
                return;
            }

            if (!_skipConfigMigration && !alreadyMigrated)
                StampConfigSchemaMarkers();

            if (jsonMap != null)
            {
                if (jsonMap.ContainsKey("hideWhilePlaying") && jsonMap["hideWhilePlaying"] is bool)
                    _hideWhilePlaying = (bool)jsonMap["hideWhilePlaying"];
                if (jsonMap.ContainsKey("debugEnv") && jsonMap["debugEnv"] != null)
                    _debugEnvText = Convert.ToString(jsonMap["debugEnv"]);
                if (jsonMap.ContainsKey("region") && jsonMap["region"] != null)
                {
                    string r = Convert.ToString(jsonMap["region"]).Trim().ToLowerInvariant();
                    if (r == "us" || r == "jp" || r == "auto") _selectedRegion = r;
                }
                if (jsonMap.ContainsKey("PS2X_VK_GPU") && jsonMap["PS2X_VK_GPU"] != null)
                {
                    string gv = Convert.ToString(jsonMap["PS2X_VK_GPU"]).Trim();
                    _selectedGpu = string.IsNullOrEmpty(gv) ? "auto" : gv;
                }
                if (jsonMap.ContainsKey("PS2X_60FPS") && jsonMap["PS2X_60FPS"] != null)
                    _settings["PS2X_60FPS"] = NormalizeBool(Convert.ToString(jsonMap["PS2X_60FPS"]), true);
                if (jsonMap.ContainsKey("PS2X_TARGET_FPS") && jsonMap["PS2X_TARGET_FPS"] != null)
                    _settings["PS2X_TARGET_FPS"] = Convert.ToString(jsonMap["PS2X_TARGET_FPS"]);
                foreach (var spec in OptionSpecs)
                {
                    if (spec.VirtualKey || !jsonMap.ContainsKey(spec.Key) || jsonMap[spec.Key] == null) continue;
                    string val = Convert.ToString(jsonMap[spec.Key]);
                    if (spec.Key == "PS2X_GS_BACKEND" && val == "native") val = "engine";
                    if (spec.Key == "PS2X_POST_AA" && val == "smaa_extreme") val = "smaa";
                    if (spec.Key == "PS2X_RT_QUALITY")
                    {
                        string rq = val.Trim().ToLowerInvariant();
                        val = (rq == "0" || rq == "normal") ? "normal" : "high";
                    }
                    if (spec.Key == "PS2X_PT_DENOISER") val = NormalizePtDenoiser(val);
                    if (spec.Key == "PS2X_TESSELLATION") val = NormalizeTessellation(val);
                    if (spec.Key == "PS2X_PRESENT_FILTER") val = NormalizePresentFilter(val);
                    if (spec.Key == "PS2X_SHARPEN") val = NormalizeSharpen(val);
                    if (spec.Key == "PS2X_AUDIO_VOLUME") val = NormalizeAudioVolume(val);
                    if (spec.Key == "PS2X_AUDIO_MUTE") val = NormalizeBool(val, false);
                    if (spec.Key == "PS2X_ANTI_BLUR") val = NormalizeBool(val, true);
                    if (spec.Key == "PS2X_NATIVE_BLUR") val = NormalizeBool(val, true);
                    if (spec.Key == "PS2X_MUTE_BG") val = NormalizeMuteBg(val);
                    if (spec.Key == "PS2X_PAUSE_MENU") val = NormalizePauseMenu(val);
                    if (spec.Key == "PS2X_FPS_POS") val = NormalizeFpsPos(val);
                    if (Array.IndexOf(spec.Values, val) >= 0) _settings[spec.Key] = val;
                }
            }

            _settings["PS2X_UNIFIED_FPS"] = ComputeUnifiedFps(_settings["PS2X_60FPS"], _settings["PS2X_TARGET_FPS"]);
            if ((migratedPortableConfig || regenerateMissingIniFromV2Json) && !File.Exists(_runtimeSettingsFile))
            {
                // Regenerate .settings.ini directly from valid v2 settings.json without wiping user choices.
                LoadControlsConfig(true);
                try
                {
                    SavePreferences(true, true);
                    if (!string.IsNullOrEmpty(_runtimeControlsFile) && File.Exists(_runtimeControlsFile))
                        File.SetLastWriteTimeUtc(_runtimeControlsFile, DateTime.UtcNow);
                }
                catch { }
                LauncherI18n.SetLangSetting(_settings["PS2X_LANG"]);
            }
            else
            {
                SyncFromRunnerIni();
                LauncherI18n.SetLangSetting(_settings["PS2X_LANG"]);
            }
        }

        private static Dictionary<string, string> ReadIniFile(string path)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return result;

            var rx = new Regex(@"^\s*(PS2X_[A-Z0-9_]+)\s*=\s*(.*?)\s*$");
            foreach (string line in File.ReadAllLines(path))
            {
                var m = rx.Match(line);
                if (!m.Success) continue;
                string key = m.Groups[1].Value;
                string val = m.Groups[2].Value;
                if (key == "PS2X_GS_BACKEND" && val == "native") val = "engine";
                if (key == "PS2X_POST_AA" && val == "smaa_extreme") val = "smaa";
                if (key == "PS2X_RT_QUALITY")
                {
                    string rq = val.Trim().ToLowerInvariant();
                    val = (rq == "0" || rq == "normal") ? "normal" : "high";
                }
                if (key == "PS2X_PT_DENOISER") val = NormalizePtDenoiser(val);
                if (key == "PS2X_TESSELLATION") val = NormalizeTessellation(val);
                if (key == "PS2X_PRESENT_FILTER") val = NormalizePresentFilter(val);
                if (key == "PS2X_SHARPEN") val = NormalizeSharpen(val);
                if (key == "PS2X_AUDIO_VOLUME") val = NormalizeAudioVolume(val);
                if (key == "PS2X_AUDIO_MUTE") val = NormalizeBool(val, false);
                if (key == "PS2X_ANTI_BLUR") val = NormalizeBool(val, true);
                if (key == "PS2X_NATIVE_BLUR") val = NormalizeBool(val, true);
                if (key == "PS2X_GSN_SPRITE_FILTER") val = NormalizeBool(val, false);
                if (key == "PS2X_DYNAMIC_FPS") val = NormalizeBool(val, false);
                if (key == "PS2X_HIDE_HUD") val = NormalizeBool(val, false);
                if (key == "PS2X_60FPS") val = NormalizeBool(val, true);
                if (key == "PS2X_MUTE_BG") val = NormalizeMuteBg(val);
                if (key == "PS2X_PAUSE_MENU") val = NormalizePauseMenu(val);
                if (key == "PS2X_FPS_POS") val = NormalizeFpsPos(val);
                if (key == "PS2X_PAD_PROMPTS")
                {
                    string pp = val.Trim().ToLowerInvariant();
                    if (pp == "playstation" || pp == "dualshock" || pp == "dualsense") val = "ps";
                    else if (pp == "deck" || pp == "steamdeck") val = "xbox";
                    else if (pp == "keyboard" || pp == "kbm" || pp == "kb" || pp == "mouse") val = "kbm";
                    else val = pp;
                }
                if (key == "PS2X_SHOW_FPS")
                {
                    string sf = val.Trim().ToLowerInvariant();
                    if (sf == "off" || sf == "false" || sf == "none") val = "0";
                    else if (sf == "on" || sf == "true" || sf == "compact") val = "1";
                    else if (sf == "topbar" || sf == "top_bar") val = "bar";
                    else if (sf == "detailed" || sf == "full") val = "2";
                    else val = sf;
                }
                if (key == "PS2X_PRESENT_PACING")
                {
                    string pc = val.Trim().ToLowerInvariant();
                    if (pc == "off" || pc == "false" || pc == "none") val = "0";
                    else if (pc == "on" || pc == "true" || pc == "1") val = "vsync";
                    else val = pc;
                }
                result[key] = val;
            }
            return result;
        }

        private Dictionary<string, string> ReadRunnerSettings()
        {
            string path = _runtimeSettingsFile;
            if (!File.Exists(path)) path = System.IO.Path.ChangeExtension(_runnerSource, ".settings.ini");
            return ReadIniFile(path);
        }

        private static readonly string[] GeoBackupKeys = new[]
        {
            "PS2X_ASPECT", "PS2X_PT_MODE", "PS2X_RT_QUALITY", "PS2X_PT_DENOISER",
            "PS2X_UPSCALER", "PS2X_UPSCALER_HUD", "PS2X_FRAME_GEN", "PS2X_GSN_MSAA",
            "PS2X_TARGET_FPS", "PS2X_DYNAMIC_FPS",
            "PS2X_HD_WORLD_PACK", "PS2X_HD_HUD_PACK", "PS2X_HD_VRAM_BUDGET_MB", "PS2X_TESSELLATION"
        };
        private const string GeoBackupPrefix = "PS2X_GEOBACKUP_";
        private readonly object _settingsSync = new object();
        private readonly Dictionary<string, string> _editIntent = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _geoBackup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private ComboBox _gpuCombo;
        private readonly List<string> _gpuValues = new List<string> { "auto" };
        private string _selectedGpu = "auto";
        private string _detectedPrimaryGpu = "";
        private string _lastProbedGpu = null;
        private bool _gpuProbeDone = false;
        private bool _syncingGpuCombo = false;
        private int _detectedMaxFgMult = 1;
        private int _gpuMaxMsaaSamples = 8;
        private bool _gpuCapsKnown = false;
        private bool _gpuHasRayTracing = false;
        private bool _gpuIsIntegrated = false;
        private bool _gpuIsNvidia = false;
        private bool _gpuIsNvidiaRtx = false;
        private bool _gpuHasExtStorage = true;

        private static bool ParseIsIntegratedGpu(Dictionary<string, string> kv)
        {
            if (kv == null) return false;
            string raw;
            if (kv.TryGetValue("IS_INTEGRATED", out raw))
                return string.Equals(raw.Trim(), "1", StringComparison.OrdinalIgnoreCase);
            if (kv.TryGetValue("DEVICE_TYPE", out raw))
                return string.Equals(raw.Trim(), "Integrated", StringComparison.OrdinalIgnoreCase);
            return false;
        }

        private static bool IsWindowsHagsEnabled()
        {
            try
            {
                object hagsVal = Microsoft.Win32.Registry.GetValue(
                    @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", null);
                if (hagsVal != null) return Convert.ToInt32(hagsVal) == 2;
            }
            catch { }
            return false;
        }

        private string GetIntentValue(string key, string fallback = "")
        {
            if (_editIntent.Count > 0 && _editIntent.ContainsKey(key) && _editIntent[key] != null)
                return _editIntent[key];
            if (_settings.ContainsKey(key) && _settings[key] != null)
                return _settings[key];
            return fallback;
        }

        private void ResetEditIntentFromSaved()
        {
            _editIntent.Clear();
            foreach (var spec in OptionSpecs)
            {
                _editIntent[spec.Key] = _settings.ContainsKey(spec.Key) && _settings[spec.Key] != null
                    ? _settings[spec.Key]
                    : spec.Default;
            }
            _editIntent["PS2X_60FPS"] = _settings.ContainsKey("PS2X_60FPS") ? _settings["PS2X_60FPS"] : "1";
            _editIntent["PS2X_TARGET_FPS"] = _settings.ContainsKey("PS2X_TARGET_FPS") ? _settings["PS2X_TARGET_FPS"] : "60";
            _editIntent["PS2X_UNIFIED_FPS"] = ComputeUnifiedFps(_editIntent["PS2X_60FPS"], _editIntent["PS2X_TARGET_FPS"]);
        }

        private static bool IsNvidiaRtxGpuName(string gpuName)
        {
            if (string.IsNullOrWhiteSpace(gpuName)) return false;
            return gpuName.IndexOf("RTX", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   Regex.IsMatch(gpuName, @"\b(A10G?|A40|A[2456]\d{3}|L40S?|L4|T4)\b", RegexOptions.IgnoreCase);
        }
        private int _gpuProbeGeneration = 0;
        private TextBlock _fgHardwareNote;
        private TextBlock _rtHardwareNote;
        private TextBlock _upscalerHardwareNote;

        private static int ParseMaxFgMult(Dictionary<string, string> kv)
        {
            if (kv == null) return 1;
            string vkOk;
            if (!kv.TryGetValue("VK_OK", out vkOk) || vkOk != "1") return 1;
            string rawFg;
            int parsedFg;
            if (kv.TryGetValue("MAX_FG_MULT", out rawFg) && int.TryParse(rawFg, out parsedFg))
                return Math.Max(1, Math.Min(4, parsedFg));

            // Conservative fallback for older runner binaries that do not emit MAX_FG_MULT.
            bool hasExtStorage = !kv.ContainsKey("STORAGE_EXT_FORMATS") || kv["STORAGE_EXT_FORMATS"] == "1";
            bool dualSrc = kv.ContainsKey("DUAL_SRC_BLEND") && kv["DUAL_SRC_BLEND"] == "1";
            string gpu = kv.ContainsKey("GPU_NAME") ? kv["GPU_NAME"] : "";
            string devType = kv.ContainsKey("DEVICE_TYPE") ? kv["DEVICE_TYPE"] : "";
            bool isSoftwareCpu = string.Equals(devType, "CPU", StringComparison.OrdinalIgnoreCase) ||
                                 gpu.IndexOf("llvmpipe", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!dualSrc || !hasExtStorage || isSoftwareCpu) return 1;
            string vendorId = kv.ContainsKey("VENDOR_ID") ? kv["VENDOR_ID"] : "";
            bool isNvidia = string.Equals(vendorId, "0x10DE", StringComparison.OrdinalIgnoreCase) ||
                            gpu.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0;
            bool isRtx50 = isNvidia && (Regex.IsMatch(gpu, @"RTX\s*50\d{2}", RegexOptions.IgnoreCase) ||
                                        gpu.IndexOf("Blackwell", StringComparison.OrdinalIgnoreCase) >= 0);
            bool isRtx40 = isNvidia && (Regex.IsMatch(gpu, @"RTX\s*40\d{2}", RegexOptions.IgnoreCase) ||
                                        Regex.IsMatch(gpu, @"RTX\s*\d{4}\s*Ada", RegexOptions.IgnoreCase));
            return isRtx50 ? 4 : (isRtx40 ? 2 : 1);
        }

        private void SyncGpuComboSelection()
        {
            if (_gpuCombo == null) return;
            _syncingGpuCombo = true;
            try
            {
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
                    _gpuCombo.Items.Add(new ComboBoxItem { Content = want + (_gpuProbeDone ? (" (" + LauncherI18n.Tr("not detected") + ")") : ""), Tag = "missing_gpu" });
                    found = _gpuValues.Count - 1;
                }
                _gpuCombo.SelectedIndex = found >= 0 ? found : 0;
            }
            finally
            {
                _syncingGpuCombo = false;
            }
        }

        private void ApplyDetectedGpusToCombo(List<string> detectedGpus, string primaryGpuName)
        {
            if (!string.IsNullOrWhiteSpace(primaryGpuName))
            {
                _detectedPrimaryGpu = primaryGpuName.Trim();
                if (_homeGpuText != null) _homeGpuText.Text = _detectedPrimaryGpu;
            }
            if (_gpuCombo == null || detectedGpus == null) return;
            _syncingGpuCombo = true;
            try
            {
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
                string want = string.IsNullOrWhiteSpace(current) ? "auto" : current.Trim();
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
                    _gpuCombo.Items.Add(new ComboBoxItem { Content = want + " (" + LauncherI18n.Tr("not detected") + ")", Tag = "missing_gpu" });
                    found = _gpuValues.Count - 1;
                }
                _gpuCombo.SelectedIndex = found >= 0 ? found : 0;
            }
            finally
            {
                _syncingGpuCombo = false;
            }
        }

        private static string QuoteWindowsArg(string arg)
        {
            if (string.IsNullOrEmpty(arg)) return "\"\"";
            var sb = new StringBuilder(arg.Length + 2);
            sb.Append('"');
            int backslashes = 0;
            for (int i = 0; i < arg.Length; i++)
            {
                char c = arg[i];
                if (c == '\\')
                {
                    backslashes++;
                }
                else if (c == '"')
                {
                    sb.Append('\\', backslashes * 2 + 1);
                    sb.Append('"');
                    backslashes = 0;
                }
                else
                {
                    if (backslashes > 0) { sb.Append('\\', backslashes); backslashes = 0; }
                    sb.Append(c);
                }
            }
            if (backslashes > 0) sb.Append('\\', backslashes * 2);
            sb.Append('"');
            return sb.ToString();
        }

        private static string ResolveDevRunnerPath(string projectRoot, bool isJp)
        {
            string envKey = isJp ? "SFEXA_DEV_RUNNER_JP" : "SFEXA_DEV_RUNNER_US";
            string envPath = Environment.GetEnvironmentVariable(envKey);
            if (!string.IsNullOrWhiteSpace(envPath)) return envPath.Trim();
            string parentDir = Directory.GetParent(projectRoot) != null ? Directory.GetParent(projectRoot).FullName : projectRoot;
            return System.IO.Path.Combine(
                parentDir,
                "PS2Recomp",
                "out",
                isJp ? "build-clang-jp" : "build-clang",
                "ps2xRuntime",
                isJp ? "ps2EntryRunner_jp.exe" : "ps2EntryRunner.exe");
        }

        private string ResolveGpuProbeExe()
        {
            if (File.Exists(_runnerSource)) return _runnerSource;
            if (File.Exists(_runnerCopy)) return _runnerCopy;
            string jpPackaged = System.IO.Path.Combine(_runnerDirectory, "ps2EntryRunner_jp.exe");
            if (File.Exists(jpPackaged)) return jpPackaged;
            if (!_portable)
            {
                string jpDev = ResolveDevRunnerPath(_root, true);
                if (File.Exists(jpDev)) return jpDev;
            }
            return null;
        }

        private static Dictionary<string, string> RunGpuCheckProcess(string probeExe, string selectedGpu, int timeoutMs)
        {
            var psi = new ProcessStartInfo(probeExe, "--check-gpu")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = System.IO.Path.GetDirectoryName(probeExe)
            };
            if (!string.IsNullOrWhiteSpace(selectedGpu) && !string.Equals(selectedGpu, "auto", StringComparison.OrdinalIgnoreCase))
                psi.EnvironmentVariables["PS2X_VK_GPU"] = selectedGpu.Trim();
            else
                psi.EnvironmentVariables.Remove("PS2X_VK_GPU");

            var kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using (var p = Process.Start(psi))
            {
                // Drain stderr asynchronously so >4 KB Vulkan layer/driver messages never deadlock the pipe.
                p.ErrorDataReceived += (s, e) => { };
                p.BeginErrorReadLine();
                var outTask = p.StandardOutput.ReadToEndAsync();
                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(); } catch { }
                    return kv;
                }
                string stdout = outTask.Wait(1000) ? outTask.Result : "";
                foreach (string raw in stdout.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    int eq = raw.IndexOf('=');
                    if (eq > 0) kv[raw.Substring(0, eq).Trim()] = raw.Substring(eq + 1).Trim();
                }
            }
            return kv;
        }

        private void ProbeAvailableGpusAsync(string targetGpu = null)
        {
            string probeExe = ResolveGpuProbeExe();
            if (string.IsNullOrEmpty(probeExe)) return;
            string gpuToProbe = string.IsNullOrWhiteSpace(targetGpu) ? _selectedGpu : targetGpu.Trim();
            int gen = Interlocked.Increment(ref _gpuProbeGeneration);
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    var kv = RunGpuCheckProcess(probeExe, gpuToProbe, 6000);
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
                    bool capsValid = kv.ContainsKey("VK_OK");
                    bool vkOk = kv.ContainsKey("VK_OK") && kv["VK_OK"] == "1";
                    int maxFg = ParseMaxFgMult(kv);
                    int maxMsaa = 8;
                    if (kv.ContainsKey("MAX_MSAA"))
                    {
                        int parsedMsaa;
                        if (int.TryParse(kv["MAX_MSAA"], out parsedMsaa) && parsedMsaa >= 1)
                            maxMsaa = parsedMsaa;
                    }
                    string vendorId = kv.ContainsKey("VENDOR_ID") ? kv["VENDOR_ID"] : "";
                    bool isNvidia = vkOk && (string.Equals(vendorId, "0x10DE", StringComparison.OrdinalIgnoreCase) ||
                                             primaryGpu.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0);
                    bool isNvidiaRtx = isNvidia && IsNvidiaRtxGpuName(primaryGpu);
                    bool hasExtStorage = !kv.ContainsKey("STORAGE_EXT_FORMATS") || kv["STORAGE_EXT_FORMATS"] == "1";
                    bool hasRt = vkOk && hasExtStorage &&
                                 kv.ContainsKey("RAY_TRACING") && kv["RAY_TRACING"] == "1" &&
                                 kv.ContainsKey("BINDLESS") && kv["BINDLESS"] == "1";
                    bool isIntegrated = vkOk && ParseIsIntegratedGpu(kv);
                    if ((detected.Count > 0 || !string.IsNullOrEmpty(primaryGpu) || capsValid) && _window != null)
                    {
                        SafeDispatch(new Action(() =>
                        {
                            if (gen != _gpuProbeGeneration) return;
                            _lastProbedGpu = string.IsNullOrWhiteSpace(gpuToProbe) ? "auto" : gpuToProbe;
                            if (capsValid)
                            {
                                _detectedMaxFgMult = maxFg;
                                _gpuMaxMsaaSamples = maxMsaa;
                                _gpuHasRayTracing = hasRt;
                                _gpuIsIntegrated = isIntegrated;
                                _gpuIsNvidia = isNvidia;
                                _gpuIsNvidiaRtx = isNvidiaRtx;
                                _gpuHasExtStorage = hasExtStorage;
                                _gpuCapsKnown = true;
                            }
                            if (detected.Count > 0 || !string.IsNullOrEmpty(primaryGpu))
                                ApplyDetectedGpusToCombo(detected, primaryGpu);
                            UpdateUpscalerStatus();
                            if (_optionControls.ContainsKey("PS2X_GS_BACKEND"))
                                UpdateOptionAvailability();
                        }));
                    }
                }
                catch { }
            });
        }

        private void SyncFromRunnerIni()
        {
            var ini = ReadRunnerSettings();
            _geoBackup.Clear();
            // M-P1-08: One-time migration of legacy PS2X_GEOBACKUP_* keys into primary saved intent.
            var legacyGeoBackups = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in ini)
            {
                if (kv.Key.StartsWith(GeoBackupPrefix, StringComparison.OrdinalIgnoreCase))
                    legacyGeoBackups[kv.Key.Substring(GeoBackupPrefix.Length)] = kv.Value;
            }
            foreach (var kv in legacyGeoBackups)
                ini[kv.Key] = kv.Value;

            foreach (var kv in ini)
            {
                if (kv.Key.StartsWith(GeoBackupPrefix, StringComparison.OrdinalIgnoreCase))
                    continue;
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
            LoadControlsConfig();
        }

        private void SavePreferences(bool resetIniClean = false, bool syncControlsKeys = false)
        {
            string fps60, targetFps;
            SplitUnifiedFps(_settings["PS2X_UNIFIED_FPS"], out fps60, out targetFps);
            _settings["PS2X_60FPS"] = fps60;
            _settings["PS2X_TARGET_FPS"] = targetFps;

            Directory.CreateDirectory(_dataDir);
            var jsonMap = new Dictionary<string, object>();
            jsonMap["configVersion"] = CurrentConfigVersion;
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
            WriteAllTextAtomic(_settingsJsonPath, ser.Serialize(jsonMap), Encoding.UTF8);

            Directory.CreateDirectory(_runnerDirectory);
            var ini = resetIniClean ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) : ReadRunnerSettings();
            ini["PS2X_CONFIG_VERSION"] = CurrentConfigVersion.ToString();
            ini["PS2X_60FPS"] = fps60;
            ini["PS2X_TARGET_FPS"] = targetFps;
            foreach (var spec in OptionSpecs)
            {
                if (!spec.VirtualKey && spec.Tab != "Debug" && spec.Key != "PS2X_STATE_LOAD" &&
                    spec.Key.StartsWith("PS2X_", StringComparison.OrdinalIgnoreCase))
                    ini[spec.Key] = _settings[spec.Key];
            }
            if (resetIniClean && !ini.ContainsKey("PS2X_UPSCALER_HUD"))
                ini["PS2X_UPSCALER_HUD"] = "0";
            if (_controlsConfig != null && (!resetIniClean || syncControlsKeys))
            {
                ini["PS2X_INPUT_PRESET"] = ControlsConfig.NormalizePreset(_controlsConfig.Preset);
                ini["PS2X_MOUSE_AIM"] = _controlsConfig.ToSettingsIniAimMode();
                ini["PS2X_MENU_POINT_CLICK"] = _controlsConfig.MenuPointClick ? "1" : "0";
                ini["PS2X_CURSOR_AUTOHIDE"] = _controlsConfig.CursorAutoHide ? "1" : "0";
            }
            else if (resetIniClean)
            {
                ini["PS2X_INPUT_PRESET"] = "classic";
                ini["PS2X_MOUSE_AIM"] = "off";
                ini["PS2X_MENU_POINT_CLICK"] = "0";
                ini["PS2X_CURSOR_AUTOHIDE"] = "1";
            }
            if (_settings.ContainsKey("windowMode"))
                ini["PS2X_WINDOW_MODE"] = _settings["windowMode"];
            ini["PS2X_VK_GPU"] = string.IsNullOrWhiteSpace(_selectedGpu) ? "auto" : _selectedGpu.Trim();

            // M-P1-08: Never emit legacy PS2X_GEOBACKUP_* keys; strip any leftovers.
            var backupKeysToRemove = new List<string>();
            foreach (string k in ini.Keys)
            {
                if (k.StartsWith(GeoBackupPrefix, StringComparison.OrdinalIgnoreCase))
                    backupKeysToRemove.Add(k);
            }
            foreach (string bk in backupKeysToRemove) ini.Remove(bk);

            var keys = new List<string>(ini.Keys);
            keys.Sort(StringComparer.Ordinal);
            var lines = new List<string> { "# Shared launcher / in-game menu settings. R1+SELECT / F1 remains available." };
            foreach (string k in keys) lines.Add(k + "=" + ini[k]);

            WriteAllLinesAtomic(_runtimeSettingsFile, lines.ToArray(), new UTF8Encoding(false));
            SyncRuntimeSettingsToExternal();
        }

        private static void ReplaceFile(string tempPath, string destPath)
        {
            // M-P1-10: Strict atomic replacement without ever deleting destPath beforehand.
            Exception lastEx = null;
            for (int attempt = 0; attempt < 6; attempt++)
            {
                try
                {
                    if (NativeMethods.MoveFileExW(
                            tempPath, destPath,
                            NativeMethods.MOVEFILE_REPLACE_EXISTING | NativeMethods.MOVEFILE_WRITE_THROUGH))
                    {
                        return;
                    }
                    int winErr = Marshal.GetLastWin32Error();
                    lastEx = new IOException("MoveFileExW failed (winerr=" + winErr + ") replacing " + destPath);
                    if (winErr != 32 && winErr != 5)
                        break;
                }
                catch (Exception ex)
                {
                    lastEx = ex;
                }
                Thread.Sleep(20);
            }
            if (File.Exists(destPath))
            {
                try
                {
                    File.Replace(tempPath, destPath, null, true);
                    return;
                }
                catch (Exception ex) { lastEx = ex; }
            }
            throw lastEx ?? new IOException("Atomic file replacement failed: " + destPath);
        }

        private string ExpectedGeoRtUpscaler()
        {
            bool isNvidia = _gpuCapsKnown
                ? _gpuIsNvidiaRtx
                : (_detectedPrimaryGpu.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0 && IsNvidiaRtxGpuName(_detectedPrimaryGpu));
            bool hasFsr = HasUpscalerFile("amd_fidelityfx_loader_vk.dll") &&
                          HasUpscalerFile("amd_fidelityfx_upscaler_vk.dll");
            bool hasDlss = HasUpscalerFile("sl.interposer.dll") &&
                           HasUpscalerFile("nvngx_dlss.dll");
            if (_gpuCapsKnown && !_gpuHasExtStorage) return "off";
            if (isNvidia && hasDlss) return "dlss";
            if (hasFsr) return "fsr";
            return "off";
        }

        private string ExpectedGeoRtDenoiser()
        {
            bool hasRr = HasUpscalerFile("sl.dlss_d.dll") &&
                         HasUpscalerFile("nvngx_dlssd.dll");
            return (ExpectedGeoRtUpscaler() == "dlss" && hasRr) ? "dlss_rr" : "svgf";
        }

        private string DetectActivePreset()
        {
            Func<string, string, string> get = (k, def) =>
                (_settings.ContainsKey(k) && _settings[k] != null) ? _settings[k] : def;
            bool isEngine = string.Equals(get("PS2X_GS_BACKEND", "engine"), "engine", StringComparison.OrdinalIgnoreCase);
            string aspect = get("PS2X_ASPECT", "16:9");
            string scale = get("PS2X_GSN_SCALE", "1");
            string msaa = get("PS2X_GSN_MSAA", "1");
            string postAa = get("PS2X_POST_AA", "off");
            string aniso = get("PS2X_GSN_ANISO", "1");
            string outlines = get("PS2X_OUTLINES", "1");
            string tess = NormalizeTessellation(get("PS2X_TESSELLATION", "off"));
            string spriteFilter = get("PS2X_GSN_SPRITE_FILTER", "0");
            string nativeBlur = get("PS2X_NATIVE_BLUR", "1");
            string antiBlur = get("PS2X_ANTI_BLUR", "1");
            string drawDist = get("PS2X_DRAW_DISTANCE", "1");
            string distCull = get("PS2X_DISTANCE_CULLING", "original");
            string rt = get("PS2X_PT_MODE", "0");
            string rtQual = get("PS2X_RT_QUALITY", "high");
            string denoiser = NormalizePtDenoiser(get("PS2X_PT_DENOISER", "svgf"));
            string up = get("PS2X_UPSCALER", "off");
            string upQual = get("PS2X_UPSCALER_QUALITY", "quality");
            string fg = get("PS2X_FRAME_GEN", "off");
            string fps = get("PS2X_UNIFIED_FPS", "60");
            string dynFps = get("PS2X_DYNAMIC_FPS", "0");

            if (!isEngine)
            {
                return (aspect == "4:3" && postAa == "off" && outlines == "1" && antiBlur == "0" &&
                        drawDist == "1" && distCull == "original" && fps == "30") ? "ps2" : "";
            }

            // Common invariants shared across all 4 canonical Geo presets (100% parity with ps2_host_menu_policy.cpp).
            if (msaa != "1" || tess != "off" || spriteFilter != "0" || nativeBlur != "1" ||
                !string.Equals(rtQual, "high", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(upQual, "quality", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(fg, "off", StringComparison.OrdinalIgnoreCase) ||
                dynFps != "0")
                return "";

            if (aspect == "4:3" && scale == "1" && postAa == "off" && aniso == "1" && outlines == "1" &&
                drawDist == "1" && distCull == "original" && rt == "0" &&
                string.Equals(denoiser, "svgf", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(up, "off", StringComparison.OrdinalIgnoreCase) && fps == "30")
                return "ps2";

            if (aspect == "16:9" && scale == "4" && postAa == "smaa" && aniso == "16" && outlines == "thin" &&
                drawDist == "3" && distCull == "match" && rt == "0" &&
                string.Equals(denoiser, "svgf", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(up, "off", StringComparison.OrdinalIgnoreCase) && fps == "60")
                return "hd";

            if (aspect == "16:10" && scale == "2" && postAa == "off" && aniso == "8" && outlines == "thin" &&
                drawDist == "1.5" && distCull == "match" && rt == "0" &&
                string.Equals(denoiser, "svgf", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(up, "off", StringComparison.OrdinalIgnoreCase) && fps == "60")
                return "handheld";

            string expectedGeoUp = ExpectedGeoRtUpscaler();
            string expectedGeoDn = ExpectedGeoRtDenoiser();
            if (aspect == "16:9" && scale == "4" && postAa == "off" && aniso == "16" && outlines == "thin" &&
                drawDist == "3" && distCull == "match" && rt == "2" &&
                string.Equals(denoiser, expectedGeoDn, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(up, expectedGeoUp, StringComparison.OrdinalIgnoreCase) && fps == "60")
                return "geort";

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
                p.Item1.Tag = on ? "active" : null;
                if (_isDarkTheme)
                {
                    p.Item1.Background = on ? BrushFromHex("#2E281E") : BrushFromHex("#1C2432");
                    p.Item1.BorderBrush = on ? BrushFromHex("#CFA963") : BrushFromHex("#2C374A");
                    p.Item1.Foreground = on ? BrushFromHex("#F5DFB0") : BrushFromHex("#B4BFCE");
                }
                else
                {
                    p.Item1.Background = on ? BrushFromHex("#18212E") : BrushFromHex("#E8E0D1");
                    p.Item1.BorderBrush = on ? BrushFromHex("#111722") : BrushFromHex("#D6CBB8");
                    p.Item1.Foreground = on ? BrushFromHex("#FAF7F0") : BrushFromHex("#4B453C");
                }
            }
        }

        private bool ConfirmIntegratedGpuGeoRtIfNeeded()
        {
            if (_gpuCapsKnown && _gpuIsIntegrated)
            {
                return MessageBox.Show(_window,
                    LauncherI18n.Tr("Integrated GPU detected — weak iGPUs (e.g. desktop 2-CU iGPUs) will run Geo RT at 1–5 FPS.\r\n\r\nEnable Geo RT anyway?"),
                    "Project Geo-Fortress", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
            }
            return true;
        }

        private bool ConfirmGeoRtPresetIfNeeded()
        {
            if (_gpuCapsKnown && !_gpuHasRayTracing)
            {
                MessageBox.Show(_window,
                    LauncherI18n.Tr("Your detected GPU does not report Vulkan Ray Tracing support. Geo RT requires a Vulkan Ray Tracing GPU (NVIDIA RTX, AMD RX 6000+, or Intel Arc)."),
                    "Project Geo-Fortress", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            return ConfirmIntegratedGpuGeoRtIfNeeded();
        }

        private string GetPresetDisplayName(string preset)
        {
            if (preset == "ps2") return LauncherI18n.Tr("PS2 Authentic");
            if (preset == "hd") return LauncherI18n.Tr("HD Classic");
            if (preset == "handheld") return LauncherI18n.Tr("Handheld");
            return "Geo RT";
        }

        private void ShowHomePresetToast(string presetName)
        {
            if (_homePresetToast == null || _homePresetToastText == null) return;
            _homePresetToastText.Text = string.Format(LauncherI18n.Tr("Applied {0}"), presetName);
            _homePresetToast.Visibility = Visibility.Visible;
            if (_homePresetToastTimer == null)
            {
                _homePresetToastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
                _homePresetToastTimer.Tick += (s, e) =>
                {
                    _homePresetToastTimer.Stop();
                    if (_homePresetToast != null) _homePresetToast.Visibility = Visibility.Collapsed;
                };
            }
            _homePresetToastTimer.Stop();
            _homePresetToastTimer.Start();
        }

        private void UndoHomePreset()
        {
            if (_homePresetUndoSnapshot == null) return;
            try
            {
                _settings.Clear();
                foreach (var kv in _homePresetUndoSnapshot) _settings[kv.Key] = kv.Value;
                _geoBackup.Clear();
                if (_homePresetUndoGeoBackup != null)
                {
                    foreach (var kv in _homePresetUndoGeoBackup) _geoBackup[kv.Key] = kv.Value;
                }
                _homePresetUndoSnapshot = null;
                _homePresetUndoGeoBackup = null;
                if (_homePresetToastTimer != null) _homePresetToastTimer.Stop();
                if (_homePresetToast != null) _homePresetToast.Visibility = Visibility.Collapsed;
                SavePreferences();
                UpdateReadyStatus();
            }
            catch (Exception ex) { ShowError(ex.Message); }
        }

        private void ApplyHomePreset(string preset)
        {
            try
            {
                if (preset == "geort" && !ConfirmGeoRtPresetIfNeeded()) return;
                SyncFromRunnerIni();
                _homePresetUndoSnapshot = new Dictionary<string, string>(_settings, StringComparer.OrdinalIgnoreCase);
                _homePresetUndoGeoBackup = new Dictionary<string, string>(_geoBackup, StringComparer.OrdinalIgnoreCase);
                _pendingResetDefaults = false;
                _pendingResetFull = false;
                ResetEditIntentFromSaved();
                ApplyPresetToIntent(_editIntent, preset);
                foreach (var spec in OptionSpecs)
                {
                    if (_editIntent.ContainsKey(spec.Key))
                        _settings[spec.Key] = _editIntent[spec.Key];
                }
                SavePreferences();
                UpdateOptionAvailability();
                UpdateReadyStatus();
                ShowHomePresetToast(GetPresetDisplayName(preset));
            }
            catch (Exception ex) { ShowError(ex.Message); }
        }

        private void OnUserOptionChanged(OptionSpec spec)
        {
            if (_updatingAvailability || spec == null || !_optionControls.ContainsKey(spec.Key)) return;
            var combo = _optionControls[spec.Key];
            if (combo.SelectedIndex < 0 || combo.SelectedIndex >= spec.Values.Length) return;

            string prevVal = GetIntentValue(spec.Key, spec.Default);
            string newVal = spec.Values[combo.SelectedIndex];

            // Integrated GPU Geo RT guard: require explicit warning confirmation (default = No) without hard-blocking strong APUs.
            if (spec.Key == "PS2X_PT_MODE" && string.Equals(prevVal, "0", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(newVal, "0", StringComparison.OrdinalIgnoreCase))
            {
                if (!ConfirmIntegratedGpuGeoRtIfNeeded())
                {
                    _editIntent["PS2X_PT_MODE"] = "0";
                    UpdateOptionAvailability();
                    return;
                }
            }

            bool dlssHwSupported = !_gpuCapsKnown || (_gpuIsNvidiaRtx && _gpuHasExtStorage);
            bool hasFsrDlls = HasUpscalerFile("amd_fidelityfx_loader_vk.dll") && HasUpscalerFile("amd_fidelityfx_upscaler_vk.dll");
            bool hasDlssDlls = HasUpscalerFile("sl.interposer.dll") && HasUpscalerFile("nvngx_dlss.dll");
            bool hasDlssRrDlls = hasDlssDlls && HasUpscalerFile("sl.dlss_d.dll") && HasUpscalerFile("nvngx_dlssd.dll");

            // Capability-first on-demand upscaler prompt: only ask to download when user explicitly picks FSR / DLSS / DLSS RR without local DLLs.
            if (spec.Key == "PS2X_UPSCALER")
            {
                if (string.Equals(newVal, "fsr", StringComparison.OrdinalIgnoreCase) && !hasFsrDlls)
                {
                    _editIntent["PS2X_UPSCALER"] = prevVal;
                    UpdateOptionAvailability();
                    if (MessageBox.Show(_window,
                        LauncherI18n.Tr("AMD FSR 3.1/4 is supported by your GPU, but the optional FSR module is not downloaded yet.\r\n\r\nDownload it now?"),
                        "Project Geo-Fortress", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) == MessageBoxResult.Yes)
                    {
                        StartUpscalerDownload(false, () =>
                        {
                            _editIntent["PS2X_UPSCALER"] = "fsr";
                            UpdateOptionAvailability();
                        });
                    }
                    return;
                }
                if (string.Equals(newVal, "dlss", StringComparison.OrdinalIgnoreCase) && dlssHwSupported && !hasDlssDlls)
                {
                    _editIntent["PS2X_UPSCALER"] = prevVal;
                    UpdateOptionAvailability();
                    if (MessageBox.Show(_window,
                        LauncherI18n.Tr("NVIDIA DLSS 3/4/4.5 is supported by your RTX GPU, but the optional DLSS module is not downloaded yet.\r\n\r\nDownload it now?"),
                        "Project Geo-Fortress", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) == MessageBoxResult.Yes)
                    {
                        StartUpscalerDownload(true, () =>
                        {
                            _editIntent["PS2X_UPSCALER"] = "dlss";
                            UpdateOptionAvailability();
                        });
                    }
                    return;
                }
            }
            if (spec.Key == "PS2X_PT_DENOISER" && string.Equals(newVal, "dlss_rr", StringComparison.OrdinalIgnoreCase) &&
                dlssHwSupported && !hasDlssRrDlls)
            {
                _editIntent["PS2X_PT_DENOISER"] = prevVal;
                UpdateOptionAvailability();
                if (MessageBox.Show(_window,
                    LauncherI18n.Tr("NVIDIA DLSS Ray Reconstruction is supported by your RTX GPU, but the optional DLSS module is not downloaded yet.\r\n\r\nDownload it now?"),
                    "Project Geo-Fortress", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) == MessageBoxResult.Yes)
                {
                    StartUpscalerDownload(true, () =>
                    {
                        _editIntent["PS2X_PT_DENOISER"] = "dlss_rr";
                        _editIntent["PS2X_UPSCALER"] = "dlss";
                        UpdateOptionAvailability();
                    });
                }
                return;
            }

            _editIntent[spec.Key] = newVal;

            // M-P2-01 Smart auto-resolution:
            // Selecting DLSS RR when Upscaler != DLSS auto-enables NVIDIA DLSS when RTX + DLLs are present.
            if (spec.Key == "PS2X_PT_DENOISER" && string.Equals(newVal, "dlss_rr", StringComparison.OrdinalIgnoreCase))
            {
                if (dlssHwSupported && hasDlssRrDlls &&
                    !string.Equals(GetIntentValue("PS2X_UPSCALER", "off"), "dlss", StringComparison.OrdinalIgnoreCase))
                {
                    _editIntent["PS2X_UPSCALER"] = "dlss";
                    ShowSettingsNotice(LauncherI18n.Tr("Enabled NVIDIA DLSS for DLSS Ray Reconstruction."));
                }
            }
            // Switching Upscaler away from DLSS while DLSS RR is saved keeps DLSS RR intent and notifies SVGF+ fallback.
            else if (spec.Key == "PS2X_UPSCALER")
            {
                bool rtOn = !string.Equals(GetIntentValue("PS2X_PT_MODE", "0"), "0", StringComparison.OrdinalIgnoreCase);
                bool savedRr = string.Equals(GetIntentValue("PS2X_PT_DENOISER", "svgf"), "dlss_rr", StringComparison.OrdinalIgnoreCase);
                if (rtOn && savedRr)
                {
                    if (string.Equals(prevVal, "dlss", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(newVal, "dlss", StringComparison.OrdinalIgnoreCase))
                    {
                        ShowSettingsNotice(LauncherI18n.Tr("RT denoiser switched to SVGF+ (DLSS RR requires NVIDIA DLSS)."));
                    }
                    else if (!string.Equals(prevVal, "dlss", StringComparison.OrdinalIgnoreCase) &&
                             string.Equals(newVal, "dlss", StringComparison.OrdinalIgnoreCase) &&
                             dlssHwSupported && hasDlssRrDlls)
                    {
                        ShowSettingsNotice(LauncherI18n.Tr("RT denoiser restored to NVIDIA DLSS RR."));
                    }
                }
            }

            UpdateOptionAvailability();
        }

        private bool _updatingAvailability = false;
        private bool _lastNativeRenderer = true;
        private void UpdateOptionAvailability()
        {
            if (_updatingAvailability) return;
            if (!_optionControls.ContainsKey("PS2X_GS_BACKEND")) return;
            _updatingAvailability = true;
            try
            {
                if (_editIntent.Count == 0)
                    ResetEditIntentFromSaved();

                Func<string, int> intentIdx = key =>
                {
                    var spec = Array.Find(OptionSpecs, s => s.Key == key);
                    if (spec == null) return 0;
                    string v = GetIntentValue(key, spec.Default);
                    int idx = Array.IndexOf(spec.Values, v);
                    return idx >= 0 ? idx : 0;
                };
                Action<string, int> setVisualIdx = (key, idx) =>
                {
                    ComboBox cb;
                    if (_optionControls.TryGetValue(key, out cb) && idx >= 0 && idx < cb.Items.Count && cb.SelectedIndex != idx)
                        cb.SelectedIndex = idx;
                };

                // First project every option's saved intent visually, then compute effective clamps/bypasses
                // strictly for display (NEVER mutating _editIntent or _settings!).
                foreach (var spec in OptionSpecs)
                    setVisualIdx(spec.Key, intentIdx(spec.Key));

                bool native = intentIdx("PS2X_GS_BACKEND") == 0;
                _lastNativeRenderer = native;

                bool rtHwSupported = !_gpuCapsKnown || _gpuHasRayTracing;
                bool upscalerHwSupported = !_gpuCapsKnown || _gpuHasExtStorage;
                bool dlssHwSupported = !_gpuCapsKnown || (_gpuIsNvidiaRtx && _gpuHasExtStorage);
                bool hasFsrDlls = HasUpscalerFile("amd_fidelityfx_loader_vk.dll") && HasUpscalerFile("amd_fidelityfx_upscaler_vk.dll");
                bool hasDlssDlls = HasUpscalerFile("sl.interposer.dll") && HasUpscalerFile("nvngx_dlss.dll");
                bool hasDlssRrDlls = hasDlssDlls && HasUpscalerFile("sl.dlss_d.dll") && HasUpscalerFile("nvngx_dlssd.dll");
                bool hasFgDlls = hasDlssDlls && HasUpscalerFile("sl.dlss_g.dll") && HasUpscalerFile("nvngx_dlssg.dll");
                bool hagsEnabled = IsWindowsHagsEnabled();

                int maxFgHwIdx = _gpuCapsKnown
                    ? (_detectedMaxFgMult >= 4 ? 3 : (_detectedMaxFgMult == 3 ? 2 : (_detectedMaxFgMult == 2 ? 1 : 0)))
                    : 3;
                bool fgReady = maxFgHwIdx > 0 && hasFgDlls && hagsEnabled;
                int maxFgEffIdx = fgReady ? maxFgHwIdx : 0;

                int maxMsaaIdx = _gpuCapsKnown
                    ? (_gpuMaxMsaaSamples >= 8 ? 3 : (_gpuMaxMsaaSamples >= 4 ? 2 : (_gpuMaxMsaaSamples >= 2 ? 1 : 0)))
                    : 3;

                // Compute effective display indices purely from _editIntent + hardware/DLL state.
                int effAspect = intentIdx("PS2X_ASPECT");
                if (!native && (effAspect == 1 || effAspect > 2)) effAspect = 2;

                int effFps = intentIdx("PS2X_UNIFIED_FPS");
                if (!native && effFps > 1) effFps = 1;
                bool is30Fps = (effFps == 0);
                bool interpOn = native && effFps >= 2;

                int effRt = (native && rtHwSupported) ? intentIdx("PS2X_PT_MODE") : 0;
                bool rtOn = effRt != 0;

                int effUp = (native && upscalerHwSupported) ? intentIdx("PS2X_UPSCALER") : 0;
                if (effUp == 1 && !hasFsrDlls) effUp = 0;
                if (effUp == 2 && (!dlssHwSupported || !hasDlssDlls)) effUp = 0;
                bool anyUp = effUp != 0;
                bool dlssSrAllowed = native && effUp == 2 && dlssHwSupported && hasDlssDlls;
                bool dlssRrHwReady = rtOn && dlssHwSupported && hasDlssRrDlls;

                int effDn = rtOn ? intentIdx("PS2X_PT_DENOISER") : 0;
                bool denoiserFellBackFromRr = false;
                if (effDn == 1 && (!dlssRrHwReady || effUp != 2))
                {
                    effDn = 0;
                    denoiserFellBackFromRr = (rtOn && intentIdx("PS2X_PT_DENOISER") == 1);
                }
                bool rrOn = rtOn && effUp == 2 && dlssRrHwReady && effDn == 1;

                int effFg = (native && !is30Fps) ? Math.Min(intentIdx("PS2X_FRAME_GEN"), maxFgEffIdx) : 0;
                bool fgOn = effFg != 0;

                int effScale = intentIdx("PS2X_GSN_SCALE");
                int effMsaa = native ? Math.Min(intentIdx("PS2X_GSN_MSAA"), maxMsaaIdx) : 0;
                if (rtOn || anyUp || fgOn || effScale >= 4) effMsaa = 0;

                int effPostAa = intentIdx("PS2X_POST_AA");
                if (anyUp || fgOn) effPostAa = 0;

                int effDyn = (native && !is30Fps) ? intentIdx("PS2X_DYNAMIC_FPS") : 0;
                int effTess = native ? intentIdx("PS2X_TESSELLATION") : 0;

                bool hdWorldAvail, hdHudAvail;
                ProbeHdPackAvailability(out hdWorldAvail, out hdHudAvail);
                int effHdWorld = (native && ShowHdPackUi && hdWorldAvail) ? intentIdx("PS2X_HD_WORLD_PACK") : 0;
                int effHdHud = (native && ShowHdPackUi && hdHudAvail) ? intentIdx("PS2X_HD_HUD_PACK") : 0;
                int effHdVram = (native && ShowHdPackUi && (effHdWorld != 0 || effHdHud != 0)) ? intentIdx("PS2X_HD_VRAM_BUDGET_MB") : 0;

                // Apply effective display indices to visual controls only (saved intent stays intact).
                setVisualIdx("PS2X_ASPECT", effAspect);
                setVisualIdx("PS2X_UNIFIED_FPS", effFps);
                setVisualIdx("PS2X_PT_MODE", effRt);
                setVisualIdx("PS2X_PT_DENOISER", effDn);
                setVisualIdx("PS2X_UPSCALER", effUp);
                setVisualIdx("PS2X_FRAME_GEN", effFg);
                setVisualIdx("PS2X_GSN_MSAA", effMsaa);
                setVisualIdx("PS2X_POST_AA", effPostAa);
                setVisualIdx("PS2X_DYNAMIC_FPS", effDyn);
                setVisualIdx("PS2X_TESSELLATION", effTess);
                setVisualIdx("PS2X_HD_WORLD_PACK", effHdWorld);
                setVisualIdx("PS2X_HD_HUD_PACK", effHdHud);
                setVisualIdx("PS2X_HD_VRAM_BUDGET_MB", effHdVram);
                if (!native)
                {
                    setVisualIdx("PS2X_RT_QUALITY", 1);
                }

                // Helper to set enabled state + ShowOnDisabled tooltip on ComboBox, Toggle, and Row Border.
                Action<string, bool, string> setEnTip = delegate(string k, bool en, string disabledReasonKey)
                {
                    string tip = (!en && !string.IsNullOrEmpty(disabledReasonKey)) ? LauncherI18n.Tr(disabledReasonKey) : null;
                    if (_optionControls.ContainsKey(k))
                    {
                        var ctrl = _optionControls[k];
                        ctrl.IsEnabled = en;
                        ctrl.Opacity = en ? 1.0 : 0.45;
                        ToolTipService.SetShowOnDisabled(ctrl, true);
                        ctrl.ToolTip = tip;
                    }
                    if (_optionToggles.ContainsKey(k))
                    {
                        var tog = _optionToggles[k];
                        ToolTipService.SetShowOnDisabled(tog, true);
                        tog.ToolTip = tip;
                    }
                    if (_optionRowBorders.ContainsKey(k))
                    {
                        ToolTipService.SetShowOnDisabled(_optionRowBorders[k], true);
                        _optionRowBorders[k].ToolTip = tip;
                    }
                };

                // M-P2-14: Baseline tooltip on ALL NativeOnly controls (SCALE, ANISO, TESSELLATION, SPRITE_FILTER, NATIVE_BLUR, etc.)
                foreach (var spec in OptionSpecs)
                {
                    if (spec.NativeOnly && _optionControls.ContainsKey(spec.Key))
                        setEnTip(spec.Key, native, "Requires Geo renderer.");
                }

                // Per-item disabled tooltips on ComboBoxItems (M-P2-14 + M-P3-03 + M-P2-01)
                if (_optionControls.ContainsKey("PS2X_ASPECT"))
                {
                    var aspectCombo = _optionControls["PS2X_ASPECT"];
                    string geoOnlyTip = native ? null : LauncherI18n.Tr("Requires Geo renderer.");
                    for (int i = 0; i < aspectCombo.Items.Count; i++)
                    {
                        var item = aspectCombo.Items[i] as ComboBoxItem;
                        if (item != null && (i == 1 || i >= 3))
                        {
                            item.IsEnabled = native;
                            ToolTipService.SetShowOnDisabled(item, true);
                            item.ToolTip = geoOnlyTip;
                        }
                    }
                }
                if (_optionControls.ContainsKey("PS2X_UNIFIED_FPS"))
                {
                    var fpsCombo = _optionControls["PS2X_UNIFIED_FPS"];
                    string geoOnlyTip = native ? null : LauncherI18n.Tr("Requires Geo renderer.");
                    for (int i = 2; i < fpsCombo.Items.Count; i++)
                    {
                        var item = fpsCombo.Items[i] as ComboBoxItem;
                        if (item != null)
                        {
                            item.IsEnabled = native;
                            ToolTipService.SetShowOnDisabled(item, true);
                            item.ToolTip = geoOnlyTip;
                        }
                    }
                }
                if (_optionControls.ContainsKey("PS2X_GSN_MSAA"))
                {
                    var msaaCombo = _optionControls["PS2X_GSN_MSAA"];
                    string msaaCapTip = maxMsaaIdx == 2 ? LauncherI18n.Tr("GPU max MSAA is 4x.")
                                      : maxMsaaIdx == 1 ? LauncherI18n.Tr("GPU max MSAA is 2x.")
                                      : LauncherI18n.Tr("GPU does not support hardware MSAA.");
                    for (int i = 1; i < msaaCombo.Items.Count; i++)
                    {
                        var item = msaaCombo.Items[i] as ComboBoxItem;
                        if (item != null)
                        {
                            bool itemOk = i <= maxMsaaIdx;
                            item.IsEnabled = itemOk;
                            ToolTipService.SetShowOnDisabled(item, true);
                            item.ToolTip = itemOk ? null : msaaCapTip;
                        }
                    }
                }
                if (_optionControls.ContainsKey("PS2X_FRAME_GEN"))
                {
                    var fgCombo = _optionControls["PS2X_FRAME_GEN"];
                    for (int i = 1; i < fgCombo.Items.Count; i++)
                    {
                        var item = fgCombo.Items[i] as ComboBoxItem;
                        if (item == null) continue;
                        bool itemOk = fgReady && i <= maxFgHwIdx;
                        item.IsEnabled = itemOk;
                        ToolTipService.SetShowOnDisabled(item, true);
                        if (itemOk)
                            item.ToolTip = null;
                        else if (_gpuCapsKnown && maxFgHwIdx == 0)
                            item.ToolTip = LauncherI18n.Tr("Requires NVIDIA RTX 40+ on Windows.");
                        else if (!hasFgDlls)
                            item.ToolTip = LauncherI18n.Tr("Requires NVIDIA DLSS pack (download below).");
                        else if (!hagsEnabled)
                            item.ToolTip = LauncherI18n.Tr("Requires Windows Hardware-Accelerated GPU Scheduling (HAGS).");
                        else if (i >= 2 && _gpuCapsKnown && maxFgHwIdx < i)
                            item.ToolTip = LauncherI18n.Tr("Requires NVIDIA RTX 50 series.");
                        else
                            item.ToolTip = LauncherI18n.Tr("Requires NVIDIA RTX 40+ on Windows.");
                    }
                }
                if (_optionControls.ContainsKey("PS2X_UPSCALER"))
                {
                    var upCombo = _optionControls["PS2X_UPSCALER"];
                    if (upCombo.Items.Count > 1)
                    {
                        var fsrItem = upCombo.Items[1] as ComboBoxItem;
                        if (fsrItem != null)
                        {
                            // Capability-first: keep FSR selectable whenever GPU supports it; selecting without DLLs prompts optional download.
                            fsrItem.IsEnabled = upscalerHwSupported;
                            ToolTipService.SetShowOnDisabled(fsrItem, true);
                            fsrItem.ToolTip = !upscalerHwSupported
                                ? LauncherI18n.Tr("GPU lacks extended storage image formats (required for FSR / DLSS).")
                                : (!hasFsrDlls ? LauncherI18n.Tr("Supported · Optional") : null);
                        }
                    }
                    if (upCombo.Items.Count > 2)
                    {
                        var dlssItem = upCombo.Items[2] as ComboBoxItem;
                        if (dlssItem != null)
                        {
                            // Capability-first: keep DLSS selectable on RTX GPUs; selecting without DLLs prompts optional download.
                            dlssItem.IsEnabled = dlssHwSupported;
                            ToolTipService.SetShowOnDisabled(dlssItem, true);
                            dlssItem.ToolTip = !upscalerHwSupported
                                ? LauncherI18n.Tr("GPU lacks extended storage image formats (required for FSR / DLSS).")
                                : (!dlssHwSupported
                                    ? LauncherI18n.Tr("NVIDIA DLSS requires an NVIDIA RTX GPU (AMD FSR works on all GPUs).")
                                    : (!hasDlssDlls ? LauncherI18n.Tr("Supported · Optional") : null));
                        }
                    }
                }
                if (_optionControls.ContainsKey("PS2X_PT_DENOISER"))
                {
                    var dnCombo = _optionControls["PS2X_PT_DENOISER"];
                    if (dnCombo.Items.Count > 1)
                    {
                        var rrItem = dnCombo.Items[1] as ComboBoxItem;
                        if (rrItem != null)
                        {
                            bool rrHwOk = rtOn && dlssHwSupported;
                            rrItem.IsEnabled = rrHwOk;
                            ToolTipService.SetShowOnDisabled(rrItem, true);
                            rrItem.ToolTip = !rtOn
                                ? LauncherI18n.Tr("Enable Geo RT first.")
                                : (!dlssHwSupported
                                    ? LauncherI18n.Tr("NVIDIA DLSS requires an NVIDIA RTX GPU (AMD FSR works on all GPUs).")
                                    : (!hasDlssRrDlls ? LauncherI18n.Tr("Supported · Optional") : null));
                        }
                    }
                }

                string msaaReason = !native ? "Requires Geo renderer." :
                                    maxMsaaIdx == 0 ? "GPU does not support hardware MSAA." :
                                    rtOn ? "Bypassed while Geo RT is active (saved choice preserved)." :
                                    anyUp ? "Bypassed while FSR / DLSS upscaling is active (saved choice preserved)." :
                                    fgOn ? "Bypassed while DLSS Frame Generation is active (saved choice preserved)." :
                                    effScale >= 4 ? "Bypassed above 4x internal resolution (saved choice preserved)." : null;
                string postAaReason = anyUp ? "Bypassed while FSR / DLSS upscaling is active (saved choice preserved)." :
                                      fgOn ? "Bypassed while DLSS Frame Generation is active (saved choice preserved)." : null;
                string rtSubReason = !native ? "Requires Geo renderer." : (!rtOn ? "Enable Geo RT first." : null);
                string dlssSrReason = !native ? "Requires Geo renderer." :
                                      !dlssSrAllowed ? "Requires Upscaler set to NVIDIA DLSS." :
                                      rrOn ? "Controlled by DLSS RR preset while Ray Reconstruction is active." : null;
                string dlssRrReason = !native ? "Requires Geo renderer." :
                                      !rtOn ? "Enable Geo RT first." :
                                      (!dlssHwSupported) ? "NVIDIA DLSS requires an NVIDIA RTX GPU (AMD FSR works on all GPUs)." :
                                      !hasDlssRrDlls ? "Download NVIDIA DLSS libraries below to enable Ray Reconstruction." :
                                      (effUp != 2) ? "Requires Upscaler set to NVIDIA DLSS." :
                                      !rrOn ? "Select NVIDIA DLSS RR as RT denoiser first." : null;
                string fgReason = !native ? "Requires Geo renderer." :
                                  (_gpuCapsKnown && maxFgHwIdx == 0) ? "Requires NVIDIA RTX 40+ on Windows." :
                                  !hasFgDlls ? "Requires NVIDIA DLSS pack (download below)." :
                                  !hagsEnabled ? "Requires Windows Hardware-Accelerated GPU Scheduling (HAGS)." :
                                  is30Fps ? "Requires 60 FPS or higher frame rate." : null;
                string rtModeReason = !native ? "Requires Geo renderer." :
                                      !rtHwSupported ? "Active GPU does not report Vulkan Ray Tracing support." : null;
                string upscalerReason = !native ? "Requires Geo renderer." :
                                        !upscalerHwSupported ? "GPU lacks extended storage image formats (required for FSR / DLSS)." : null;

                setEnTip("PS2X_GS_BACKEND", true, null);
                setEnTip("PS2X_ANTI_BLUR", !native, "Requires paraLLEl-GS renderer.");
                setEnTip("PS2X_GSN_MSAA", native && maxMsaaIdx > 0 && !rtOn && !anyUp && !fgOn && effScale < 4, msaaReason);
                setEnTip("PS2X_POST_AA", !anyUp && !fgOn, postAaReason);
                setEnTip("PS2X_PT_MODE", native && rtHwSupported, rtModeReason);
                setEnTip("PS2X_RT_QUALITY", rtOn, rtSubReason);
                setEnTip("PS2X_PT_DENOISER", rtOn, rtSubReason);
                if (rtOn && denoiserFellBackFromRr && _optionControls.ContainsKey("PS2X_PT_DENOISER"))
                {
                    string rrTip = LauncherI18n.Tr("RT denoiser switched to SVGF+ (DLSS RR requires NVIDIA DLSS).");
                    _optionControls["PS2X_PT_DENOISER"].ToolTip = rrTip;
                    if (_optionRowBorders.ContainsKey("PS2X_PT_DENOISER")) _optionRowBorders["PS2X_PT_DENOISER"].ToolTip = rrTip;
                }
                setEnTip("PS2X_UPSCALER", native && upscalerHwSupported, upscalerReason);
                setEnTip("PS2X_UPSCALER_QUALITY", anyUp && upscalerHwSupported, !native ? "Requires Geo renderer." : (!upscalerHwSupported ? "GPU lacks extended storage image formats (required for FSR / DLSS)." : "Select AMD FSR or NVIDIA DLSS first."));
                setEnTip("PS2X_DLSS_PRESET", dlssSrAllowed && !rrOn, dlssSrReason);
                setEnTip("PS2X_DLSS_RR_PRESET", dlssRrHwReady && rrOn, dlssRrReason);
                setEnTip("PS2X_FRAME_GEN", native && fgReady && !is30Fps, fgReason);

                if (_fgHardwareNote != null)
                {
                    if (_gpuCapsKnown && maxFgHwIdx == 0)
                    {
                        _fgHardwareNote.Text = LauncherI18n.Tr("Requires NVIDIA RTX 40+ on Windows.");
                        _fgHardwareNote.Visibility = Visibility.Visible;
                    }
                    else if (!hasFgDlls)
                    {
                        _fgHardwareNote.Text = LauncherI18n.Tr("Optional NVIDIA DLSS pack enables Frame Generation (download below).");
                        _fgHardwareNote.Visibility = Visibility.Visible;
                    }
                    else if (!hagsEnabled)
                    {
                        _fgHardwareNote.Text = LauncherI18n.Tr("Requires Windows Hardware-Accelerated GPU Scheduling (HAGS).");
                        _fgHardwareNote.Visibility = Visibility.Visible;
                    }
                    else if (_gpuCapsKnown && maxFgHwIdx == 1)
                    {
                        _fgHardwareNote.Text = LauncherI18n.Tr("Requires NVIDIA RTX 50 series.");
                        _fgHardwareNote.Visibility = Visibility.Visible;
                    }
                    else
                    {
                        _fgHardwareNote.Visibility = Visibility.Collapsed;
                    }
                }
                if (_rtHardwareNote != null)
                {
                    if (_gpuCapsKnown && !_gpuHasRayTracing)
                    {
                        _rtHardwareNote.Text = LauncherI18n.Tr("Active GPU does not report Vulkan Ray Tracing support.");
                        _rtHardwareNote.Visibility = Visibility.Visible;
                    }
                    else if (_gpuCapsKnown && _gpuIsIntegrated)
                    {
                        _rtHardwareNote.Text = LauncherI18n.Tr("Integrated GPU detected — Geo RT may run at 1–5 FPS on weak iGPUs.");
                        _rtHardwareNote.Visibility = Visibility.Visible;
                    }
                    else
                    {
                        _rtHardwareNote.Visibility = Visibility.Collapsed;
                    }
                }
                if (_upscalerHardwareNote != null)
                {
                    if (_gpuCapsKnown && !_gpuHasExtStorage)
                    {
                        _upscalerHardwareNote.Text = LauncherI18n.Tr("GPU lacks extended storage image formats (required for FSR / DLSS).");
                        _upscalerHardwareNote.Visibility = Visibility.Visible;
                    }
                    else if (_gpuCapsKnown && !_gpuIsNvidiaRtx)
                    {
                        _upscalerHardwareNote.Text = LauncherI18n.Tr("NVIDIA DLSS requires an NVIDIA RTX GPU (AMD FSR works on all GPUs).");
                        _upscalerHardwareNote.Visibility = Visibility.Visible;
                    }
                    else
                    {
                        _upscalerHardwareNote.Visibility = Visibility.Collapsed;
                    }
                }

                int effShowFps = intentIdx("PS2X_SHOW_FPS");
                bool fpsPosEnabled = (effShowFps != 0);
                setEnTip("PS2X_FPS_POS", fpsPosEnabled, "Enable Performance overlay first.");

                bool hdWorldOn = effHdWorld != 0;
                bool hdHudOn = effHdHud != 0;
                setEnTip("PS2X_HD_WORLD_PACK", native && hdWorldAvail,
                    !native ? "Requires Geo renderer." : "No HD 3D texture pack found in hd_packs/. Place user-supplied HD texture packs in hd_packs/ to enable.");
                setEnTip("PS2X_HD_HUD_PACK", native && hdHudAvail,
                    !native ? "Requires Geo renderer." : "No HD HUD / font pack found in hd_packs/. Place user-supplied HD texture packs in hd_packs/ to enable.");
                setEnTip("PS2X_HD_VRAM_BUDGET_MB", native && (hdWorldOn || hdHudOn),
                    !native ? "Requires Geo renderer."
                    : (!hdWorldAvail && !hdHudAvail) ? "No HD texture pack found in hd_packs/. Place user-supplied HD texture packs in hd_packs/ to enable."
                    : "Enable HD textures or HD HUD first.");

                bool dynAutoFg = native && fgOn && !is30Fps;
                bool dynAuto = native && (interpOn || dynAutoFg);
                string dynReason = !native ? "Requires Geo renderer." :
                                   is30Fps ? "Requires 60 FPS or higher frame rate." :
                                   dynAutoFg ? "Managed automatically while DLSS Frame Generation is active." :
                                   dynAuto ? "Managed automatically above 60 FPS." : null;
                setEnTip("PS2X_DYNAMIC_FPS", native && !dynAuto && !is30Fps, dynReason);
                if (_optionToggleLabels.ContainsKey("PS2X_DYNAMIC_FPS"))
                {
                    if (dynAutoFg)
                        _optionToggleLabels["PS2X_DYNAMIC_FPS"].Text = LauncherI18n.Tr("Auto (FG)");
                    else if (dynAuto)
                        _optionToggleLabels["PS2X_DYNAMIC_FPS"].Text = LauncherI18n.Tr("Auto (>60)");
                    else
                    {
                        bool dynOn = effDyn == 1;
                        _optionToggleLabels["PS2X_DYNAMIC_FPS"].Text = LauncherI18n.Tr(dynOn ? "On" : "Off");
                    }
                }

                if (_graphicsWorldCacheRebuildBtn != null)
                {
                    bool canRebuild = native && !_worldBakeBusy && !_busy && _worldCacheCanRebuild;
                    _graphicsWorldCacheRebuildBtn.IsEnabled = canRebuild;
                    ToolTipService.SetShowOnDisabled(_graphicsWorldCacheRebuildBtn, true);
                    _graphicsWorldCacheRebuildBtn.ToolTip = !native
                        ? LauncherI18n.Tr("Requires Geo renderer.")
                        : (!_worldCacheCanRebuild ? LauncherI18n.Tr("Disc files (DIRIMAGE.DAT) were not found to build world cache.") : null);
                }

                if (_optionsHint != null)
                {
                    _optionsHint.Text = LauncherI18n.Tr(native
                        ? "Internal resolution scales 3D targets; Sprite filtering controls 2D portraits, HUD & sprites."
                        : "paraLLEl-GS uses safe 4:3–16:9 settings (Geo RT, upscaling, MSAA and ultrawide require Geo renderer).");
                }
            }
            finally
            {
                _updatingAvailability = false;
            }
            UpdateSaveButtonDirtyState();
        }

        private void ApplyPresetToIntent(Dictionary<string, string> target, string preset)
        {
            Action<string, string> pick = (key, val) =>
            {
                var spec = Array.Find(OptionSpecs, s => s.Key == key);
                if (spec != null && Array.IndexOf(spec.Values, val) >= 0)
                    target[key] = val;
            };
            _geoBackup.Clear();
            if (preset != "ps2")
                pick("PS2X_GS_BACKEND", "engine");
            bool isEngine = !target.ContainsKey("PS2X_GS_BACKEND") ||
                            string.Equals(target["PS2X_GS_BACKEND"], "engine", StringComparison.OrdinalIgnoreCase);
            if (preset == "ps2")
            {
                pick("PS2X_ASPECT", "4:3");
                pick("PS2X_POST_AA", "off");
                pick("PS2X_OUTLINES", "1");
                pick("PS2X_DRAW_DISTANCE", "1");
                pick("PS2X_DISTANCE_CULLING", "original");
                pick("PS2X_UNIFIED_FPS", "30");
                if (!isEngine)
                {
                    pick("PS2X_ANTI_BLUR", "0");
                }
                else
                {
                    pick("PS2X_GSN_SCALE", "1");
                    pick("PS2X_GSN_MSAA", "1");
                    pick("PS2X_GSN_ANISO", "1");
                    pick("PS2X_TESSELLATION", "off");
                    pick("PS2X_GSN_SPRITE_FILTER", "0");
                    pick("PS2X_NATIVE_BLUR", "1");
                    pick("PS2X_PT_MODE", "0");
                    pick("PS2X_RT_QUALITY", "high");
                    pick("PS2X_PT_DENOISER", "svgf");
                    pick("PS2X_UPSCALER", "off");
                    pick("PS2X_UPSCALER_QUALITY", "quality");
                    pick("PS2X_FRAME_GEN", "off");
                    pick("PS2X_DYNAMIC_FPS", "0");
                }
            }
            else if (preset == "hd")
            {
                pick("PS2X_ASPECT", "16:9");
                pick("PS2X_GSN_SCALE", "4");
                pick("PS2X_GSN_MSAA", "1");
                pick("PS2X_POST_AA", "smaa");
                pick("PS2X_GSN_ANISO", "16");
                pick("PS2X_OUTLINES", "thin");
                pick("PS2X_TESSELLATION", "off");
                pick("PS2X_GSN_SPRITE_FILTER", "0");
                pick("PS2X_NATIVE_BLUR", "1");
                pick("PS2X_DRAW_DISTANCE", "3");
                pick("PS2X_DISTANCE_CULLING", "match");
                pick("PS2X_PT_MODE", "0");
                pick("PS2X_RT_QUALITY", "high");
                pick("PS2X_PT_DENOISER", "svgf");
                pick("PS2X_UPSCALER", "off");
                pick("PS2X_UPSCALER_QUALITY", "quality");
                pick("PS2X_FRAME_GEN", "off");
                pick("PS2X_UNIFIED_FPS", "60");
                pick("PS2X_DYNAMIC_FPS", "0");
            }
            else if (preset == "handheld")
            {
                pick("PS2X_ASPECT", "16:10");
                pick("PS2X_GSN_SCALE", "2");
                pick("PS2X_GSN_MSAA", "1");
                pick("PS2X_POST_AA", "off");
                pick("PS2X_GSN_ANISO", "8");
                pick("PS2X_OUTLINES", "thin");
                pick("PS2X_TESSELLATION", "off");
                pick("PS2X_GSN_SPRITE_FILTER", "0");
                pick("PS2X_NATIVE_BLUR", "1");
                pick("PS2X_DRAW_DISTANCE", "1.5");
                pick("PS2X_DISTANCE_CULLING", "match");
                pick("PS2X_PT_MODE", "0");
                pick("PS2X_RT_QUALITY", "high");
                pick("PS2X_PT_DENOISER", "svgf");
                pick("PS2X_UPSCALER", "off");
                pick("PS2X_UPSCALER_QUALITY", "quality");
                pick("PS2X_FRAME_GEN", "off");
                pick("PS2X_UNIFIED_FPS", "60");
                pick("PS2X_DYNAMIC_FPS", "0");
            }
            else if (preset == "geort")
            {
                pick("PS2X_ASPECT", "16:9");
                pick("PS2X_GSN_SCALE", "4");
                pick("PS2X_GSN_MSAA", "1");
                pick("PS2X_POST_AA", "off");
                pick("PS2X_GSN_ANISO", "16");
                pick("PS2X_OUTLINES", "thin");
                pick("PS2X_TESSELLATION", "off");
                pick("PS2X_GSN_SPRITE_FILTER", "0");
                pick("PS2X_NATIVE_BLUR", "1");
                pick("PS2X_DRAW_DISTANCE", "3");
                pick("PS2X_DISTANCE_CULLING", "match");
                pick("PS2X_PT_MODE", "2");
                pick("PS2X_RT_QUALITY", "high");
                pick("PS2X_UPSCALER", ExpectedGeoRtUpscaler());
                pick("PS2X_UPSCALER_QUALITY", "quality");
                pick("PS2X_PT_DENOISER", ExpectedGeoRtDenoiser());
                pick("PS2X_FRAME_GEN", "off");
                pick("PS2X_UNIFIED_FPS", "60");
                pick("PS2X_DYNAMIC_FPS", "0");
            }
        }

        private void ApplyPresetToControls(string preset)
        {
            if (_editIntent.Count == 0)
                ResetEditIntentFromSaved();
            ApplyPresetToIntent(_editIntent, preset);
            UpdateOptionAvailability();
        }
    }
}
