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
[assembly: AssemblyVersion("0.9.2.0")]
[assembly: AssemblyFileVersion("0.9.2.0")]

namespace GeoFortress
{



    internal sealed partial class LauncherApp
    {
        private const string ExpectedElfSha256 = "82E4A390A0865699DB094BE1518BDB5B70994BA3E8C9D001C5CD626BFF3AFEE3";
        private const string ExpectedJpElfSha256 = "BC5EE157FA4E61E34895652EC623754EC2BF5787B28B30AC8E060F2257882548";
        private const string ReleasesApiUrl = "https://api.github.com/repos/coasterpop/Project-GeoFortress/releases/latest";
        private const int CurrentConfigVersion = 2;
        private const string ConfigSchemaMarkerName = ".config_schema_v090";

        private readonly string _root;
        private readonly string _launcherDir;
        private readonly string _assetsDir;
        private readonly string _dataDir;
        private readonly string _settingsJsonPath;
        private readonly bool _portable;
        private readonly bool _underRecompLauncher;
        private readonly string _recompDataDir;
        private readonly string _externalSettingsFile;
        private readonly string _externalControlsFile;
        private readonly string _runnerSource;
        private readonly string _runnerDirectory;
        private readonly string _runnerCopy;
        private readonly string _runtimeSettingsFile;
        private readonly string _runtimeControlsFile;

        private readonly Dictionary<string, string> _settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private ControlsConfig _controlsConfig = ControlsConfig.MakePreset("classic");
        private ControlsConfig _editingControls = ControlsConfig.MakePreset("classic");
        private bool _controlsDirty = false;
        private bool _syncingControlsUi = false;
        private bool _captureActive = false;
        private bool _captureIsHotkey = false;
        private string _captureKey = "";
        private int _captureSlot = 0;
        private DateTime _captureArmedAtUtc = DateTime.MinValue;
        private bool _hideWhilePlaying = true;
        private string _debugEnvText = "";
        private string _selectedRegion = "auto";
        private string _repoUrl = "https://github.com/coasterpop/Project-GeoFortress";
        private string _localVersion = "0.9.2 Beta";
        private string _localCommit = "";

        private Window _window;
        private Grid _rootGrid;
        private IntPtr _shellSmallIcon = IntPtr.Zero;
        private IntPtr _shellLargeIcon = IntPtr.Zero;
        private readonly Dictionary<string, ComboBox> _optionControls = new Dictionary<string, ComboBox>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, CheckBox> _optionToggles = new Dictionary<string, CheckBox>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, TextBlock> _optionToggleLabels = new Dictionary<string, TextBlock>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Border> _optionRowBorders = new Dictionary<string, Border>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, TextBlock> _optionLabelBlocks = new Dictionary<string, TextBlock>(StringComparer.OrdinalIgnoreCase);
        private readonly List<Tuple<TextBlock, string>> _i18nBlocks = new List<Tuple<TextBlock, string>>();
        private readonly List<Tuple<FrameworkElement, string>> _i18nToolTips = new List<Tuple<FrameworkElement, string>>();
        private TextBlock _hidePlayingLabel, _hidePlayingState;
        private HwndSource _hwndSource;
        private bool _settingsSessionOpen = false;
        private string _regionAtSettingsOpen = "";

        private Button _play, _settingsBtn, _dataSavesBtn, _minimize, _maximize, _close;
        private Button _installGame, _installFolder, _importSaves, _backupSavesBtn, _openConfigBtn, _logsBtn, _savesBtn, _screenshotsBtn, _clearCacheBtn, _rebuildWorldCacheBtn, _graphicsWorldCacheRebuildBtn, _runCompatFromDataBtn;
        private Button _cancelSettings, _saveSettings, _resetDefaults, _pickDiscImage, _pickDiscFolder, _cancelInstallSource;
        private Button _pickSaveFile, _pickSaveFolder, _cancelImportSave, _updateBanner;
        private Button _copyCompatReport, _compatOpenLogsBtn, _rerunCompatBtn, _closeCompat;
        private Button _tabGeneral, _tabDisplay, _tabGraphics, _tabRtUpscaling, _tabAudio, _tabControls, _tabData;
        private Border _settingsNoticeBanner;
        private TextBlock _settingsNoticeText;
        private DispatcherTimer _settingsNoticeTimer;
        private Button _presetPs2, _presetHd, _presetHandheld, _presetGeoRt;
        private Button _homePresetPs2, _homePresetHd, _homePresetHandheld, _homePresetGeoRt, _homePresetUndoBtn;
        private Button _regionSwitchBtn, _homeThemeBtn;
        private Button _downloadFsrBtn, _downloadDlssBtn, _openUpscalersFolderBtn, _removeUpscalersBtn, _cancelUpscalerDownloadBtn;
        private Button _texGenGenerateBtn, _texGenDownloadModelBtn, _texGenOpenFolderBtn, _texGenRemovePackBtn, _texGenPauseBtn, _texGenCancelBtn;
        private Border _texGenCard;
        private TextBlock _texGenTitle, _texGenStatusText, _texGenPresetLabel, _texGenScopeLabel, _texGenHudLabel, _texGenHudState, _texGenProgressDetail;
        private ComboBox _texGenPresetCombo, _texGenScopeCombo;
        private CheckBox _texGenHudToggle;
        private StackPanel _texGenProgressPanel;
        private ProgressBar _texGenProgressBar;
        private volatile bool _texGenBusy;
        private volatile bool _texGenPaused;
        private CancellationTokenSource _texGenCts;
        private Process _texGenProcess;
        private readonly object _texGenProcLock = new object();
        private Button _captureClearBtn, _captureCancelBtn, _cancelInstallBtn, _crashOpenLogsBtn, _crashCloseBtn;
        private Button _controlsSearchClearBtn, _jumpMovement, _jumpCombat, _jumpQuickSlots, _jumpMenu, _jumpHotkeys;
        private Button _controlsModeKbmBtn, _controlsModeGamepadBtn, _ctrlGpResetBtn;
        private Border _controlsGeneralCard, _controlsGamepadCard;
        private Grid _controlsFilterRow;
        private StackPanel _controlsGamepadHost, _controlsGamepadBindingsHost;
        private ComboBox _ctrlGpTriggerCombo;
        private int _controlsMode = 0; // 0 = Keyboard & Mouse, 1 = Gamepad
        private bool _firstConflictIsGamepad = false;
        private readonly Dictionary<string, ComboBox[]> _ctrlGpSlotCombos = new Dictionary<string, ComboBox[]>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Border> _ctrlGpRowBorders = new Dictionary<string, Border>(StringComparer.OrdinalIgnoreCase);
        private ComboBox _homeLangCombo, _regionCombo, _importTargetCombo;
        private bool _syncingThemeCombo, _isDarkTheme, _pendingResetDefaults, _pendingResetFull;
        private readonly ManualResetEventSlim _worldBakeDoneEvent = new ManualResetEventSlim(true);
        private readonly ManualResetEventSlim _installDoneEvent = new ManualResetEventSlim(true);
        private readonly ManualResetEventSlim _upscalerDoneEvent = new ManualResetEventSlim(true);
        private readonly ManualResetEventSlim _texGenDoneEvent = new ManualResetEventSlim(true);
        private volatile string _activeGameRunnerExe;
        private TextBlock _upscalerStatusText, _upscalerProgressDetail, _homeGpuText, _regionTag, _settingsHeaderTitle, _settingsHeaderHotkeys, _homeHotkeysFooter, _playBtnText, _homePresetLabel, _homePresetToastText;
        private TextBlock _settingsRailTitle, _presetsRailTitle, _dataInstallHeader, _dataInstallDesc, _regionSelectLabel, _regionStatusText, _dataSavesHeader, _dataSavesDesc;
        private TextBlock _worldCacheHeader, _worldCacheDesc, _worldCacheStatusText, _graphicsWorldCacheStatusText;
        private TextBlock _upscalerLibsTitle, _customEnvHeader, _installKicker, _installTitle, _installDesc, _importKicker, _importTitle, _importDesc, _importTargetLabel;
        private TextBlock _crashKicker, _crashTitle, _crashExitText, _dropOverlayTitle, _dropOverlayText, _controlsSearchPlaceholder;
        private Run _installSupportedRun;
        private TextBlock _compatKicker, _compatTitle, _compatVerdict, _compatSummary;
        private TextBlock _cardSysTitle, _cardGpuTitle, _cardRenTitle, _cardRtTitle;
        private StackPanel _cardSysRows, _cardGpuRows, _cardRenRows, _cardRtRows;
        private enum CompatTone { Ok, Warn, Fail, Info }
        private sealed class CompatRow
        {
            public CompatTone Tone;
            public string Badge;
            public string Label;
            public string Detail;
            public CompatRow(CompatTone tone, string badge, string label, string detail)
            {
                Tone = tone;
                Badge = badge ?? "";
                Label = label ?? "";
                Detail = detail ?? "";
            }
        }
        private List<CompatRow> _lastSysRows, _lastGpuRows, _lastRenRows, _lastRtRows;
        private CompatTone _lastCompatVerdictTone = CompatTone.Info;
        private bool _lastCompatVerdictChecking = true;
        private int _compatCheckGen = 0;
        private bool _compatRenderSimIgpu = false;
        private volatile bool _compatCheckComplete = false;
        private Expander _advancedExpander;
        private volatile bool _upscalerDownloading;
        private CancellationTokenSource _upscalerDownloadCts;
        private CancellationTokenSource _installCts;
        private CancellationTokenSource _worldBakeCts;
        private volatile bool _worldBakeBusy;
        private Border _dragBar, _compatBadge, _controlsConflictBanner, _homePresetToast, _crashLogBox, _homeBottomBar;
        private Grid _settingsPanel, _installSourcePanel, _importSavePanel, _compatPanel, _bindingCapturePanel, _busyPanel, _crashPanel, _dropOverlay, _controlsTabView, _homeCenterStage;
        private IInputElement _preModalFocus;
        private StackPanel _generalOptionsHost, _displayOptionsHost, _graphicsOptionsHost, _rtUpscalingOptionsHost, _audioOptionsHost, _controlsGeneralHost, _controlsBindingsHost, _debugOptionsHost, _upscalerProgressPanel;
        private ScrollViewer _generalTabView, _displayTabView, _graphicsTabView, _rtUpscalingTabView, _audioTabView, _controlsBindingsScroll, _dataTabView;
        private TextBlock _controlsConflictText, _captureKicker, _captureTitle, _capturePrompt, _captureHint;
        private ComboBox _ctrlPresetCombo, _ctrlMouseAimCombo, _ctrlWalkModeCombo;
        private CheckBox _ctrlMenuMouseToggle, _ctrlAutoHideToggle, _ctrlMenuPointClickToggle;
        private TextBlock _ctrlMenuMouseState, _ctrlAutoHideState, _ctrlMenuPointClickState;
        private Button _ctrlResetPresetBtn;
        private readonly Dictionary<string, Button[]> _ctrlSlotButtons = new Dictionary<string, Button[]>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Border> _ctrlRowBorders = new Dictionary<string, Border>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, FrameworkElement> _ctrlSectionHeaders = new Dictionary<string, FrameworkElement>(StringComparer.OrdinalIgnoreCase);
        private readonly List<Tuple<ControlsRowDef, Border, string>> _ctrlFilterRows = new List<Tuple<ControlsRowDef, Border, string>>();
        private string _firstConflictMapKey = null;
        private DispatcherTimer _conflictHighlightTimer;
        private Border _highlightedConflictBorder;
        private DispatcherTimer _homePresetToastTimer;
        private DispatcherTimer _copiedResetTimer;
        private Dictionary<string, string> _homePresetUndoSnapshot;
        private Dictionary<string, string> _homePresetUndoGeoBackup;
        private TextBox _debugEnvBox, _compatReport, _controlsSearchBox, _crashErrTail;
        private TextBlock _optionsHint, _sessionText, _progressHint, _statusText, _configSummary;
        private CheckBox _hidePlaying;
        private ProgressBar _installProgress, _upscalerProgressBar;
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

        private readonly bool _skipConfigMigration;

        public LauncherApp(string root, string launcherDir, bool skipConfigMigration = false)
        {
            _root = root;
            _launcherDir = launcherDir;
            _assetsDir = System.IO.Path.Combine(launcherDir, "assets");
            _skipConfigMigration = skipConfigMigration ||
                string.Equals(Environment.GetEnvironmentVariable("PS2X_SKIP_CONFIG_MIGRATION"), "1", StringComparison.Ordinal);
            _underRecompLauncher = string.Equals(Environment.GetEnvironmentVariable("RECOMPLAUNCHER"), "1", StringComparison.Ordinal);
            _recompDataDir = (Environment.GetEnvironmentVariable("RECOMPLAUNCHER_DATA") ?? "").Trim();

            _portable = File.Exists(System.IO.Path.Combine(root, "release.json"));
            bool migratedPortableConfig = false;
            if (!string.IsNullOrEmpty(_recompDataDir))
            {
                Directory.CreateDirectory(_recompDataDir);
                _dataDir = System.IO.Path.Combine(_recompDataDir, "logs");
                Directory.CreateDirectory(_dataDir);
                _settingsJsonPath = System.IO.Path.Combine(_recompDataDir, "launcher-settings.json");
                _externalSettingsFile = System.IO.Path.Combine(_recompDataDir, "ps2EntryRunner.settings.ini");
                _externalControlsFile = GetControlsPathForSettingsIni(_externalSettingsFile);
            }
            else if (_portable)
            {
                // Keep standalone portable launcher settings in a dedicated config\ folder so updates
                // (via RecompLauncher or extracting a newer release archive) preserve user settings.
                _dataDir = System.IO.Path.Combine(root, "generated", "launcher");
                Directory.CreateDirectory(_dataDir);
                string configDir = System.IO.Path.Combine(root, "config");
                Directory.CreateDirectory(configDir);
                _settingsJsonPath = System.IO.Path.Combine(configDir, "settings.json");
                _externalSettingsFile = System.IO.Path.Combine(configDir, "ps2EntryRunner.settings.ini");
                _externalControlsFile = GetControlsPathForSettingsIni(_externalSettingsFile);

                string legacyJson = System.IO.Path.Combine(_dataDir, "settings.json");
                if (!File.Exists(_settingsJsonPath) && File.Exists(legacyJson))
                {
                    try { File.Copy(legacyJson, _settingsJsonPath, false); migratedPortableConfig = true; } catch { }
                }
                string newMarker = System.IO.Path.Combine(configDir, ConfigSchemaMarkerName);
                if (!File.Exists(newMarker))
                {
                    string legacyDataMarker = System.IO.Path.Combine(_dataDir, ConfigSchemaMarkerName);
                    string legacyRuntimeMarker = System.IO.Path.Combine(root, "runtime", ConfigSchemaMarkerName);
                    if (File.Exists(legacyDataMarker)) { try { File.Copy(legacyDataMarker, newMarker, false); } catch { } }
                    else if (File.Exists(legacyRuntimeMarker)) { try { File.Copy(legacyRuntimeMarker, newMarker, false); } catch { } }
                }
                string newMarkerJp = System.IO.Path.Combine(configDir, ConfigSchemaMarkerName + "_jp");
                if (!File.Exists(newMarkerJp))
                {
                    string legacyRuntimeMarkerJp = System.IO.Path.Combine(root, "runtime", ConfigSchemaMarkerName + "_jp");
                    if (File.Exists(legacyRuntimeMarkerJp)) { try { File.Copy(legacyRuntimeMarkerJp, newMarkerJp, false); } catch { } }
                }
            }
            else
            {
                _dataDir = System.IO.Path.Combine(root, "generated", "launcher");
                Directory.CreateDirectory(_dataDir);
                _settingsJsonPath = System.IO.Path.Combine(_dataDir, "settings.json");
                _externalSettingsFile = null;
                _externalControlsFile = null;
            }

            if (_portable)
            {
                _runnerDirectory = System.IO.Path.Combine(root, "runtime");
                _runnerSource = System.IO.Path.Combine(_runnerDirectory, "ps2EntryRunner.exe");
                _runnerCopy = _runnerSource;
                _runtimeSettingsFile = !string.IsNullOrEmpty(_externalSettingsFile)
                    ? _externalSettingsFile
                    : System.IO.Path.Combine(_runnerDirectory, "ps2EntryRunner.settings.ini");
            }
            else
            {
                _runnerSource = ResolveDevRunnerPath(root, false);
                _runnerDirectory = System.IO.Path.Combine(_dataDir, "runtime");
                _runnerCopy = System.IO.Path.Combine(_runnerDirectory, "ps2EntryRunner.exe");
                _runtimeSettingsFile = !string.IsNullOrEmpty(_externalSettingsFile)
                    ? _externalSettingsFile
                    : System.IO.Path.Combine(_runnerDirectory, "ps2EntryRunner.settings.ini");
            }
            _runtimeControlsFile = GetControlsPathForSettingsIni(_runtimeSettingsFile);
            bool iniMissingWithExistingJson = !migratedPortableConfig &&
                File.Exists(_settingsJsonPath) &&
                !File.Exists(_runtimeSettingsFile) &&
                (string.IsNullOrEmpty(_externalSettingsFile) || !File.Exists(_externalSettingsFile));
            if (!iniMissingWithExistingJson && !string.IsNullOrEmpty(_externalSettingsFile) && !File.Exists(_externalSettingsFile))
            {
                try
                {
                    string legacyIni = System.IO.Path.Combine(_runnerDirectory, "ps2EntryRunner.settings.ini");
                    if (!File.Exists(legacyIni))
                        legacyIni = System.IO.Path.Combine(_runnerDirectory, "ps2EntryRunner_jp.settings.ini");
                    if (File.Exists(legacyIni))
                    {
                        bool copyLegacyIni = !migratedPortableConfig;
                        if (migratedPortableConfig)
                        {
                            // Release zips no longer ship runtime\*.settings.ini, so an existing v2 INI
                            // newer than legacy generated\launcher\settings.json holds real F1 in-game edits.
                            string legacyJsonPath = System.IO.Path.Combine(_dataDir, "settings.json");
                            var legacyKv = ReadIniFile(legacyIni);
                            int legacyVer = 0;
                            string verStr;
                            if (legacyKv.TryGetValue("PS2X_CONFIG_VERSION", out verStr))
                                int.TryParse(verStr, out legacyVer);
                            if (legacyVer >= CurrentConfigVersion &&
                                (!File.Exists(legacyJsonPath) ||
                                 File.GetLastWriteTimeUtc(legacyIni) > File.GetLastWriteTimeUtc(legacyJsonPath).AddSeconds(1)))
                            {
                                copyLegacyIni = true;
                            }
                        }
                        if (copyLegacyIni)
                            File.Copy(legacyIni, _externalSettingsFile, false);
                    }
                }
                catch { }
            }
            if (!iniMissingWithExistingJson && !string.IsNullOrEmpty(_externalControlsFile) && !File.Exists(_externalControlsFile))
            {
                try
                {
                    string defaultCtrl = System.IO.Path.Combine(_runnerDirectory, "ps2EntryRunner.controls.ini");
                    if (!File.Exists(defaultCtrl))
                        defaultCtrl = System.IO.Path.Combine(_runnerDirectory, "ps2EntryRunner_jp.controls.ini");
                    if (File.Exists(defaultCtrl)) File.Copy(defaultCtrl, _externalControlsFile, false);
                }
                catch { }
            }

            if (!_skipConfigMigration)
                EnsureShaderCacheSchema();
            LoadManifest();
            LoadPreferences(iniMissingWithExistingJson, migratedPortableConfig);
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
                ? System.IO.Path.Combine(_recompDataDir, "cache", "shaders")
                : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ProjectGeoFortress", "ShaderCache");
        }


        private sealed class ElfHashCacheEntry
        {
            public long Length;
            public DateTime LastWriteTimeUtc;
            public string Sha256;
        }

        private static readonly object _elfHashCacheLock = new object();
        private static readonly Dictionary<string, ElfHashCacheEntry> _elfHashCache =
            new Dictionary<string, ElfHashCacheEntry>(StringComparer.OrdinalIgnoreCase);

        private static string ComputeSha256HexCached(string path)
        {
            string full = System.IO.Path.GetFullPath(path);
            var fi = new FileInfo(full);
            if (!fi.Exists) return "";
            long len = fi.Length;
            DateTime mtime = fi.LastWriteTimeUtc;
            lock (_elfHashCacheLock)
            {
                ElfHashCacheEntry entry;
                if (_elfHashCache.TryGetValue(full, out entry) &&
                    entry.Length == len && entry.LastWriteTimeUtc == mtime)
                    return entry.Sha256;
            }
            string hex = ComputeSha256Hex(full);
            lock (_elfHashCacheLock)
            {
                _elfHashCache[full] = new ElfHashCacheEntry
                {
                    Length = len,
                    LastWriteTimeUtc = mtime,
                    Sha256 = hex
                };
            }
            return hex;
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
                return string.Equals(ComputeSha256HexCached(elfPath), expectedHash, StringComparison.OrdinalIgnoreCase);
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
                string parent = System.IO.Path.GetDirectoryName(primary) ?? _root;
                string alt = System.IO.Path.Combine(parent, isJp ? "game_jp" : "game_us");
                if (IsValidInstalledDirForRegion(alt, isJp)) return alt;
                string legacyAlt = System.IO.Path.Combine(_dataDir, isJp ? "game_jp" : "game_us");
                if (IsValidInstalledDirForRegion(legacyAlt, isJp)) return legacyAlt;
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
                : ResolveDevRunnerPath(_root, true);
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
                string parent = System.IO.Path.GetDirectoryName(defDir) ?? _root;
                string sideDir = System.IO.Path.Combine(parent, wantJp ? "game_jp" : "game_us");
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
                message = LauncherI18n.Tr(activeJp ? "Japanese runner (ps2EntryRunner_jp.exe) is missing" : "Runner is missing");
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
                            message = LauncherI18n.Tr("Runtime dependency is missing");
                            return false;
                        }
                    }
                }
                if (!IsGameInstalled()) { message = LauncherI18n.Tr("Game not installed or incomplete"); return false; }
            }
            else
            {
                if (!IsGameInstalled()) { message = LauncherI18n.Tr("Game data is missing"); return false; }
            }
            message = LauncherI18n.Tr("Ready to play");
            return true;
        }

        private static SolidColorBrush BrushFromHex(string hex)
        {
            var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
            if (b != null && b.CanFreeze) b.Freeze();
            return b;
        }

        private static bool DetectSystemDarkTheme()
        {
            try
            {
                object v = Microsoft.Win32.Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "AppsUseLightTheme", 1);
                if (v is int) return ((int)v) == 0;
            }
            catch { }
            return false;
        }

        private bool ResolveDarkTheme(string overrideMode = null)
        {
            string mode = !string.IsNullOrEmpty(overrideMode)
                ? overrideMode
                : (_settings.ContainsKey("PS2X_THEME") ? (_settings["PS2X_THEME"] ?? "light") : "light");
            if (string.Equals(mode, "dark", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(mode, "light", StringComparison.OrdinalIgnoreCase)) return false;
            return DetectSystemDarkTheme();
        }

        private void ApplyDwmWindowChrome(bool dark)
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(_window).Handle;
                if (hwnd == IntPtr.Zero) return;
                int darkMode = dark ? 1 : 0;
                NativeMethods.DwmSetWindowAttribute(hwnd, 20, ref darkMode, 4); // DWMWA_USE_IMMERSIVE_DARK_MODE
                // COLORREF is 0x00BBGGRR: Light=#D4C9B8 -> 0x00B8C9D4; Dark=#2A3444 -> 0x0044342A
                int borderColor = dark ? 0x0044342A : 0x00B8C9D4;
                NativeMethods.DwmSetWindowAttribute(hwnd, 34, ref borderColor, 4); // DWMWA_BORDER_COLOR
            }
            catch { }
        }

        private void UpdateThemeButtonText(string overrideMode = null)
        {
            if (_homeThemeBtn == null) return;
            string mode = !string.IsNullOrEmpty(overrideMode)
                ? overrideMode
                : (_settings.ContainsKey("PS2X_THEME") ? (_settings["PS2X_THEME"] ?? "light") : "light");
            if (mode == "dark")
                _homeThemeBtn.Content = "\u263E " + LauncherI18n.Tr("Dark");
            else if (mode == "light")
                _homeThemeBtn.Content = "\u2600 " + LauncherI18n.Tr("Light");
            else
                _homeThemeBtn.Content = (_isDarkTheme ? "\u263E " : "\u2600 ") + LauncherI18n.Tr("Auto");
        }

        private void ApplyTheme(string overrideMode = null)
        {
            if (_window == null) return;
            bool dark = ResolveDarkTheme(overrideMode);
            _isDarkTheme = dark;
            var res = _window.Resources;
            Action<string, string> setSolid = (key, hex) => res[key] = BrushFromHex(hex);

            if (dark)
            {
                setSolid("ThWinBg", "#10151D");
                setSolid("ThWinBorder", "#2A3444");
                var rootGrad = new RadialGradientBrush
                {
                    Center = new Point(0.78, 0.28),
                    GradientOrigin = new Point(0.78, 0.28),
                    RadiusX = 0.88,
                    RadiusY = 0.95
                };
                rootGrad.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#1D2636"), 0.0));
                rootGrad.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#131924"), 0.50));
                rootGrad.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#0D1119"), 1.0));
                rootGrad.Freeze();
                res["ThRootBg"] = rootGrad;

                setSolid("ThBottomBg", "#0B0F17");
                setSolid("ThBottomBorder", "#222C3B");
                setSolid("ThText", "#EFEAE0");
                setSolid("ThTitle", "#FAF6EE");
                setSolid("ThSub", "#9BA7B8");
                setSolid("ThMuted", "#8491A3");
                setSolid("ThMutedStrong", "#A4B0C0");
                setSolid("ThSep", "#3D495C");
                setSolid("ThAccentGold", "#CFA963");
                setSolid("ThAccentCrimson", "#C93D3F");
                setSolid("ThLinkBlue", "#7CC2F4");
                setSolid("ThLinkGold", "#CFA963");
                setSolid("ThChromeFg", "#9AA6B7");
                setSolid("ThChromeHov", "#242F40");
                setSolid("ThChromePress", "#2E3B50");

                var playBg = new LinearGradientBrush(
                    (Color)ColorConverter.ConvertFromString("#FBF8F1"),
                    (Color)ColorConverter.ConvertFromString("#EAE2D3"), 90.0);
                playBg.Freeze();
                var playHov = new LinearGradientBrush(
                    (Color)ColorConverter.ConvertFromString("#FFFFFF"),
                    (Color)ColorConverter.ConvertFromString("#F3ECE0"), 90.0);
                playHov.Freeze();
                res["ThPlayBg"] = playBg;
                res["ThPlayBgHov"] = playHov;
                setSolid("ThPlayBgPress", "#DDD4C2");
                setSolid("ThPlayBorder", "#FFFDF9");
                setSolid("ThPlayFg", "#121822");
                setSolid("ThPlayTri", "#B83234");

                setSolid("ThSecBg", "#1B2330");
                setSolid("ThSecBgHov", "#232D3D");
                setSolid("ThSecBgPress", "#151C27");
                setSolid("ThSecBorder", "#313D50");
                setSolid("ThSecBorderHov", "#4D5D78");
                setSolid("ThSecFg", "#EFEAE0");

                setSolid("ThModalPrimBg", "#FAF6EE");
                setSolid("ThModalPrimBgHov", "#FFFFFF");
                setSolid("ThModalPrimBgPress", "#E6DEC9");
                setSolid("ThModalPrimBorder", "#FFFDF9");
                setSolid("ThModalPrimFg", "#121822");

                setSolid("ThModalActBg", "#1B2330");
                setSolid("ThModalActBgHov", "#242F40");
                setSolid("ThModalActBgPress", "#141A24");

                setSolid("ThPresetBarBg", "#161D29");
                setSolid("ThPresetBarBorder", "#293446");
                setSolid("ThPresetBg", "#1C2432");
                setSolid("ThPresetBgHov", "#263143");
                setSolid("ThPresetBorder", "#2C374A");
                setSolid("ThPresetBorderHov", "#8E7342");
                setSolid("ThPresetFg", "#B4BFCE");
                setSolid("ThPresetFgHov", "#FAF6EE");
                setSolid("ThPresetActBgHov", "#3A3123");
                setSolid("ThPresetActBorderHov", "#E0BA74");
                setSolid("ThPresetActFgHov", "#FFF4DA");
                setSolid("ThRailTabHov", "#1C2636");
                setSolid("ThFocusRing", "#E2BE78");

                setSolid("ThAstroRing", "#5A4D36");
                setSolid("ThAstroDash", "#4B4232");
                setSolid("ThAstroDiamond", "#4A515E");
                setSolid("ThAstroLine", "#2E3542");
                setSolid("ThAstroCenter", "#FAF6EE");
                setSolid("ThJpFg", "#A68C58");

                setSolid("ThBackdrop", "#9906090E");
                setSolid("ThModalBg", "#141A24");
                setSolid("ThModalBorder", "#2E394B");
                setSolid("ThRailBg", "#10151E");
                setSolid("ThRailBorder", "#252F3E");
                setSolid("ThCardBg", "#1A222E");
                setSolid("ThCardBorder", "#2A3546");
                setSolid("ThHairline", "#232C3B");
                setSolid("ThLogBg", "#0F141D");
                setSolid("ThInputBg", "#1B2330");
                setSolid("ThInputBgHov", "#232D3E");
                setSolid("ThInputBorder", "#323F52");
                setSolid("ThInputArrow", "#A4B0C0");
                setSolid("ThPopupBg", "#18202C");
                setSolid("ThPopupBorder", "#364459");
                setSolid("ThPopupHov", "#242F40");
                setSolid("ThPopupSelBg", "#FAF6EE");
                setSolid("ThPopupSelFg", "#121822");
                setSolid("ThToggleOffBg", "#2C3646");
                setSolid("ThToggleOffBgHov", "#364357");
                setSolid("ThToggleOffBorder", "#3F4C63");
                setSolid("ThToggleOnBg", "#CFA963");
                setSolid("ThToggleOnBgHov", "#DFBA76");
                setSolid("ThToggleOnBorder", "#E2BE78");
                setSolid("ThToggleOffKnob", "#D5DCE6");
                setSolid("ThToggleOnKnob", "#121822");
                setSolid("ThRegionHovBg", "#222C3C");
                setSolid("ThRegionHovBorder", "#5A4D36");
                setSolid("ThScrollTrack", "#111721");
                setSolid("ThScrollThumb", "#303D52");
                setSolid("ThScrollThumbHov", "#495B77");
            }
            else
            {
                setSolid("ThWinBg", "#F6F1E7");
                setSolid("ThWinBorder", "#D4C9B8");
                var rootGrad = new RadialGradientBrush
                {
                    Center = new Point(0.80, 0.28),
                    GradientOrigin = new Point(0.80, 0.28),
                    RadiusX = 0.88,
                    RadiusY = 0.95
                };
                rootGrad.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#FCF9F2"), 0.0));
                rootGrad.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#F6F1E6"), 0.52));
                rootGrad.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#ECE4D5"), 1.0));
                rootGrad.Freeze();
                res["ThRootBg"] = rootGrad;

                setSolid("ThBottomBg", "#EDE6D8");
                setSolid("ThBottomBorder", "#D8CEBC");
                setSolid("ThText", "#182230");
                setSolid("ThTitle", "#131B26");
                setSolid("ThSub", "#4C5868");
                setSolid("ThMuted", "#6B6357");
                setSolid("ThMutedStrong", "#5A5247");
                setSolid("ThSep", "#B8AC99");
                setSolid("ThAccentGold", "#8C6930");
                setSolid("ThAccentCrimson", "#A62E30");
                setSolid("ThLinkBlue", "#245B8A");
                setSolid("ThLinkGold", "#8A652A");
                setSolid("ThChromeFg", "#48505C");
                setSolid("ThChromeHov", "#E2DAC9");
                setSolid("ThChromePress", "#D4C9B6");

                var playBg = new LinearGradientBrush(
                    (Color)ColorConverter.ConvertFromString("#1F2530"),
                    (Color)ColorConverter.ConvertFromString("#11151D"), 90.0);
                playBg.Freeze();
                var playHov = new LinearGradientBrush(
                    (Color)ColorConverter.ConvertFromString("#2A3242"),
                    (Color)ColorConverter.ConvertFromString("#181E29"), 90.0);
                playHov.Freeze();
                res["ThPlayBg"] = playBg;
                res["ThPlayBgHov"] = playHov;
                setSolid("ThPlayBgPress", "#0C1017");
                setSolid("ThPlayBorder", "#0B0E14");
                setSolid("ThPlayFg", "#FAF7F0");
                setSolid("ThPlayTri", "#D4494B");

                setSolid("ThSecBg", "#FAF6EE");
                setSolid("ThSecBgHov", "#FFFFFF");
                setSolid("ThSecBgPress", "#ECE4D5");
                setSolid("ThSecBorder", "#CFC4B0");
                setSolid("ThSecBorderHov", "#9E927E");
                setSolid("ThSecFg", "#1C2C40");

                setSolid("ThModalPrimBg", "#1D2F45");
                setSolid("ThModalPrimBgHov", "#28405E");
                setSolid("ThModalPrimBgPress", "#142233");
                setSolid("ThModalPrimBorder", "#152436");
                setSolid("ThModalPrimFg", "#FAF7F0");

                setSolid("ThModalActBg", "#F4EFE4");
                setSolid("ThModalActBgHov", "#FFFFFF");
                setSolid("ThModalActBgPress", "#E7DEC9");

                setSolid("ThPresetBarBg", "#EFE8DB");
                setSolid("ThPresetBarBorder", "#D6CBB7");
                setSolid("ThPresetBg", "#E7DFCF");
                setSolid("ThPresetBgHov", "#FAF7F0");
                setSolid("ThPresetBorder", "#D6CBB8");
                setSolid("ThPresetBorderHov", "#B89960");
                setSolid("ThPresetFg", "#5C5449");
                setSolid("ThPresetFgHov", "#141C27");
                setSolid("ThPresetActBgHov", "#243449");
                setSolid("ThPresetActBorderHov", "#111722");
                setSolid("ThPresetActFgHov", "#FAF7F0");
                setSolid("ThRailTabHov", "#E7DFCF");
                setSolid("ThFocusRing", "#9C7532");

                setSolid("ThAstroRing", "#CFC3AC");
                setSolid("ThAstroDash", "#C7B89C");
                setSolid("ThAstroDiamond", "#BFB096");
                setSolid("ThAstroLine", "#D6CAB5");
                setSolid("ThAstroCenter", "#1B2330");
                setSolid("ThJpFg", "#9B8C74");

                setSolid("ThBackdrop", "#66141D29");
                setSolid("ThModalBg", "#FAF6EE");
                setSolid("ThModalBorder", "#C8B9A2");
                setSolid("ThRailBg", "#F2ECE0");
                setSolid("ThRailBorder", "#DFD5C4");
                setSolid("ThCardBg", "#F3EDE1");
                setSolid("ThCardBorder", "#DDD2BF");
                setSolid("ThHairline", "#E4DCCE");
                setSolid("ThLogBg", "#F2ECE0");
                setSolid("ThInputBg", "#FAF6EE");
                setSolid("ThInputBgHov", "#FFFFFF");
                setSolid("ThInputBorder", "#CFC4B0");
                setSolid("ThInputArrow", "#556070");
                setSolid("ThPopupBg", "#FAF6EE");
                setSolid("ThPopupBorder", "#BEB19B");
                setSolid("ThPopupHov", "#EAE2D3");
                setSolid("ThPopupSelBg", "#1D2F45");
                setSolid("ThPopupSelFg", "#FAF7F0");
                setSolid("ThToggleOffBg", "#CFC5B4");
                setSolid("ThToggleOffBgHov", "#C2B7A4");
                setSolid("ThToggleOffBorder", "#B8AC99");
                setSolid("ThToggleOnBg", "#182332");
                setSolid("ThToggleOnBgHov", "#24354B");
                setSolid("ThToggleOnBorder", "#101824");
                setSolid("ThToggleOffKnob", "#FAF7F0");
                setSolid("ThToggleOnKnob", "#FAF7F0");
                setSolid("ThRegionHovBg", "#EAE2D2");
                setSolid("ThRegionHovBorder", "#C8B99D");
                setSolid("ThScrollTrack", "#EFE8DB");
                setSolid("ThScrollThumb", "#C6B9A3");
                setSolid("ThScrollThumbHov", "#A79982");
            }

            ApplyDwmWindowChrome(dark);
            UpdateThemeButtonText(overrideMode);
            SelectSettingsTab(_currentSettingsTab);
            UpdateHomePresetHighlights();
            foreach (var kv in _optionToggleLabels)
            {
                bool on = _optionControls.ContainsKey(kv.Key) && _optionControls[kv.Key].SelectedIndex == 1;
                kv.Value.Foreground = BrushFromHex(dark ? (on ? "#F5DFB0" : "#8491A3") : (on ? "#182230" : "#7B7265"));
            }
            if (_ctrlMenuMouseState != null && _ctrlMenuMouseToggle != null)
            {
                bool on = _ctrlMenuMouseToggle.IsChecked == true;
                _ctrlMenuMouseState.Foreground = BrushFromHex(dark ? (on ? "#F5DFB0" : "#8491A3") : (on ? "#182230" : "#7B7265"));
            }
            if (_ctrlAutoHideState != null && _ctrlAutoHideToggle != null)
            {
                bool on = _ctrlAutoHideToggle.IsChecked == true;
                _ctrlAutoHideState.Foreground = BrushFromHex(dark ? (on ? "#F5DFB0" : "#8491A3") : (on ? "#182230" : "#7B7265"));
            }
            if (_ctrlMenuPointClickState != null && _ctrlMenuPointClickToggle != null)
            {
                bool on = _ctrlMenuPointClickToggle.IsChecked == true;
                _ctrlMenuPointClickState.Foreground = BrushFromHex(dark ? (on ? "#F5DFB0" : "#8491A3") : (on ? "#182230" : "#7B7265"));
            }
            UpdateHidePlayingStateLabel();
            RefreshControlsUi();
            RefreshCompatCardTheme();
            UpdateReadyStatus();
        }

        private void UpdateHidePlayingStateLabel()
        {
            if (_hidePlayingState == null || _hidePlaying == null) return;
            bool on = _hidePlaying.IsChecked == true;
            _hidePlayingState.Text = LauncherI18n.Tr(on ? "On" : "Off");
            _hidePlayingState.Foreground = BrushFromHex(_isDarkTheme
                ? (on ? "#F5DFB0" : "#8491A3")
                : (on ? "#182230" : "#7B7265"));
        }

        private void ApplyShellIcon()
        {
            ApplyDwmWindowChrome(_isDarkTheme);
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
            if (_playBtnText != null) _playBtnText.Text = LauncherI18n.Tr((_portable && !IsGameInstalled()) ? "Install Disc" : "Play");
            if (_settingsBtn != null) _settingsBtn.Content = LauncherI18n.Tr("Settings");
            if (_dataSavesBtn != null) _dataSavesBtn.Content = LauncherI18n.Tr("Data & Saves");
            if (_systemCheckLinkText != null) _systemCheckLinkText.Text = LauncherI18n.Tr("System Check");
            if (_homePresetLabel != null) _homePresetLabel.Text = LauncherI18n.Tr("PROFILE");
            if (_homePresetPs2 != null)
            {
                _homePresetPs2.Content = LauncherI18n.Tr("PS2 Authentic");
                _homePresetPs2.ToolTip = LauncherI18n.Tr("4:3 · 1x (480p) · 30 FPS · Original PS2 look");
            }
            if (_homePresetHd != null)
            {
                _homePresetHd.Content = LauncherI18n.Tr("HD Classic");
                _homePresetHd.ToolTip = LauncherI18n.Tr("16:9 · 4x (1440p) · 60 FPS · SMAA · 16x AF · 3x Draw Distance");
            }
            if (_homePresetHandheld != null)
            {
                _homePresetHandheld.Content = LauncherI18n.Tr("Handheld");
                _homePresetHandheld.ToolTip = LauncherI18n.Tr("16:10 · 2x (720p) · 60 FPS · 8x AF · 1.5x Draw Distance");
            }
            if (_homePresetGeoRt != null)
            {
                _homePresetGeoRt.Content = "Geo RT";
                _homePresetGeoRt.ToolTip = LauncherI18n.Tr("16:9 · 4x · 60 FPS · Geo RT High + Upscaler (requires RT GPU)");
            }
            if (_homePresetUndoBtn != null) _homePresetUndoBtn.Content = LauncherI18n.Tr("Undo");
            if (_checkUpdatesLink != null)
            {
                if (_underRecompLauncher)
                {
                    _checkUpdatesLink.Inlines.Clear();
                    _checkUpdatesLink.Inlines.Add(LauncherI18n.Tr("Managed by RecompLauncher"));
                }
                else if (!_checkingUpdates)
                {
                    _checkUpdatesLink.Inlines.Clear();
                    _checkUpdatesLink.Inlines.Add(LauncherI18n.Tr("Updates"));
                }
            }
            if (_latestRelease != null && _updateBanner != null && _updateBanner.Visibility == Visibility.Visible)
            {
                _updateBanner.ApplyTemplate();
                var tb = _updateBanner.Template.FindName("UpdateBannerText", _updateBanner) as TextBlock;
                if (tb != null) tb.Text = string.Format(LauncherI18n.Tr("Update available: {0}  ·  Click to download"), _latestRelease.Tag);
            }
            if (_homeGpuText != null && string.IsNullOrEmpty(_detectedPrimaryGpu))
                _homeGpuText.Text = LauncherI18n.Tr("Checking GPU...");
            UpdateThemeButtonText();

            // Settings rail & buttons
            if (_settingsRailTitle != null) _settingsRailTitle.Text = LauncherI18n.Tr("Settings").ToUpperInvariant();
            if (_presetsRailTitle != null) _presetsRailTitle.Text = LauncherI18n.Tr("QUICK PRESETS");
            if (_tabGeneral != null) _tabGeneral.Content = LauncherI18n.Tr("General");
            if (_tabDisplay != null) _tabDisplay.Content = LauncherI18n.Tr("Display");
            if (_tabGraphics != null) _tabGraphics.Content = LauncherI18n.Tr("Graphics");
            if (_tabRtUpscaling != null) _tabRtUpscaling.Content = LauncherI18n.Tr("Ray Tracing");
            if (_tabAudio != null) _tabAudio.Content = LauncherI18n.Tr("Audio");
            if (_tabControls != null) _tabControls.Content = LauncherI18n.Tr("Controls");
            if (_tabData != null) _tabData.Content = LauncherI18n.Tr("Data & Saves");
            if (_presetPs2 != null) _presetPs2.Content = LauncherI18n.Tr("PS2 Authentic");
            if (_presetHd != null) _presetHd.Content = LauncherI18n.Tr("HD Classic");
            if (_presetHandheld != null) _presetHandheld.Content = LauncherI18n.Tr("Handheld");
            if (_resetDefaults != null) _resetDefaults.Content = LauncherI18n.Tr("Reset to Defaults");
            if (_cancelSettings != null) _cancelSettings.Content = LauncherI18n.Tr("Cancel");
            UpdateSaveButtonDirtyState();
            if (_hidePlayingLabel != null) _hidePlayingLabel.Text = LauncherI18n.Tr("Hide launcher window while playing");

            // Data & Saves
            if (_dataInstallHeader != null) _dataInstallHeader.Text = LauncherI18n.Tr("GAME INSTALLATION");
            if (_dataInstallDesc != null) _dataInstallDesc.Text = LauncherI18n.Tr("Install or switch between Shining Force EXA USA (NTSC-U / Undub) and Japan (NTSC-J). Both regions can be installed side by side without affecting saves.");
            if (_regionSelectLabel != null) _regionSelectLabel.Text = LauncherI18n.Tr("Active game region");
            if (_dataSavesHeader != null) _dataSavesHeader.Text = LauncherI18n.Tr("SAVES, MEDIA & CACHE");
            if (_dataSavesDesc != null) _dataSavesDesc.Text = LauncherI18n.Tr("Import existing PS2 / PCSX2 saves (with automatic backup), access local folders, clear Vulkan shader cache, or run diagnostics.");
            if (_upscalerLibsTitle != null) _upscalerLibsTitle.Text = LauncherI18n.Tr("Upscaler & Ray Reconstruction Libraries (Official AMD / NVIDIA Releases)");
            if (_downloadFsrBtn != null) _downloadFsrBtn.Content = LauncherI18n.Tr("Download AMD FSR 3.1/4");
            if (_downloadDlssBtn != null) _downloadDlssBtn.Content = LauncherI18n.Tr("Download NVIDIA DLSS 4/4.5 + RR + FG");
            if (_openUpscalersFolderBtn != null) _openUpscalersFolderBtn.Content = LauncherI18n.Tr("Open Folder");
            if (_removeUpscalersBtn != null) _removeUpscalersBtn.Content = LauncherI18n.Tr("Remove");
            if (_cancelUpscalerDownloadBtn != null) _cancelUpscalerDownloadBtn.Content = LauncherI18n.Tr("Cancel");
            if (_texGenTitle != null) _texGenTitle.Text = LauncherI18n.Tr("HD & PBR Texture Generator (Local Disc Processing)");
            if (_texGenPresetLabel != null) _texGenPresetLabel.Text = LauncherI18n.Tr("Generation preset");
            if (_texGenScopeLabel != null) _texGenScopeLabel.Text = LauncherI18n.Tr("Scope");
            if (_texGenHudLabel != null) _texGenHudLabel.Text = LauncherI18n.Tr("Include HD HUD, Portraits & Fonts");
            if (_texGenGenerateBtn != null) _texGenGenerateBtn.Content = LauncherI18n.Tr("Generate HD Pack");
            if (_texGenDownloadModelBtn != null) _texGenDownloadModelBtn.Content = LauncherI18n.Tr("Download AI Upscale Model (~5 MB)");
            if (_texGenOpenFolderBtn != null) _texGenOpenFolderBtn.Content = LauncherI18n.Tr("Open Folder");
            if (_texGenRemovePackBtn != null) _texGenRemovePackBtn.Content = LauncherI18n.Tr("Remove");
            if (_texGenPauseBtn != null) _texGenPauseBtn.Content = LauncherI18n.Tr(_texGenPaused ? "Resume" : "Pause");
            if (_texGenCancelBtn != null) _texGenCancelBtn.Content = LauncherI18n.Tr("Cancel");
            PopulateTexGenCombos();
            UpdateTexGenHudStateLabel();
            if (!_texGenBusy) UpdateTexGenStatus();
            if (_customEnvHeader != null) _customEnvHeader.Text = LauncherI18n.Tr("CUSTOM ENVIRONMENT VARIABLES (KEY=VALUE, ONE PER LINE)");
            if (_installGame != null) _installGame.Content = LauncherI18n.Tr("Install Image (.iso/.chd/.bin/.cue)");
            if (_installFolder != null) _installFolder.Content = LauncherI18n.Tr("Install Folder");
            if (_importSaves != null) _importSaves.Content = LauncherI18n.Tr("Import PS2 / PCSX2 Saves");
            if (_backupSavesBtn != null) _backupSavesBtn.Content = LauncherI18n.Tr("Backup Saves (.zip)");
            if (_savesBtn != null) _savesBtn.Content = LauncherI18n.Tr("Open Save Folder");
            if (_openConfigBtn != null) _openConfigBtn.Content = LauncherI18n.Tr("Open Config Folder");
            if (_screenshotsBtn != null) _screenshotsBtn.Content = LauncherI18n.Tr("Open Screenshots Folder");
            if (_clearCacheBtn != null) _clearCacheBtn.Content = LauncherI18n.Tr("Clear Shader Cache");
            if (_worldCacheHeader != null) _worldCacheHeader.Text = LauncherI18n.Tr("WORLD TESSELLATION CACHE");
            if (_worldCacheDesc != null) _worldCacheDesc.Text = LauncherI18n.Tr("Pre-built local mesh cache used when Geometry tessellation is set to All. Rebuild from your game disc if missing or outdated.");
            if (_rebuildWorldCacheBtn != null) _rebuildWorldCacheBtn.Content = LauncherI18n.Tr("Rebuild World Tessellation Cache");
            if (_graphicsWorldCacheRebuildBtn != null) _graphicsWorldCacheRebuildBtn.Content = LauncherI18n.Tr("Rebuild");
            ApplyWorldCacheStatusUi(_worldCacheStatusKey, _worldCacheCanRebuild);
            if (_logsBtn != null) _logsBtn.Content = LauncherI18n.Tr("Open Logs Folder");
            if (_runCompatFromDataBtn != null) _runCompatFromDataBtn.Content = LauncherI18n.Tr("Run System Check");
            if (_advancedExpander != null) _advancedExpander.Header = LauncherI18n.Tr("Advanced / Developer Environment");

            // Controls filter, jump pills, mode switch & capture buttons
            if (_controlsModeKbmBtn != null) _controlsModeKbmBtn.Content = LauncherI18n.Tr("Keyboard & Mouse");
            if (_controlsModeGamepadBtn != null) _controlsModeGamepadBtn.Content = LauncherI18n.Tr("Gamepad");
            if (_controlsSearchPlaceholder != null) _controlsSearchPlaceholder.Text = LauncherI18n.Tr("Filter bindings...");
            if (_jumpMovement != null) _jumpMovement.Content = LauncherI18n.Tr("Movement");
            if (_jumpCombat != null) _jumpCombat.Content = LauncherI18n.Tr("Combat");
            if (_jumpQuickSlots != null) _jumpQuickSlots.Content = LauncherI18n.Tr("Quick Slots");
            if (_jumpMenu != null) _jumpMenu.Content = LauncherI18n.Tr("Menu");
            if (_jumpHotkeys != null) _jumpHotkeys.Content = LauncherI18n.Tr("Hotkeys");
            if (_captureClearBtn != null) _captureClearBtn.Content = LauncherI18n.Tr("Clear");
            if (_captureCancelBtn != null) _captureCancelBtn.Content = LauncherI18n.Tr("Cancel");

            // Install & Import & Busy & Crash & Drop modals
            if (_installKicker != null) _installKicker.Text = LauncherI18n.Tr("GAME DATA REQUIRED");
            if (_installTitle != null) _installTitle.Text = LauncherI18n.Tr("Install Shining Force EXA");
            if (_installDesc != null) _installDesc.Text = LauncherI18n.Tr("Select a disc backup image or a folder with extracted disc files. Your original files are never modified.");
            if (_installSupportedRun != null) _installSupportedRun.Text = LauncherI18n.Tr("Supported: ");
            if (_pickDiscImage != null) _pickDiscImage.Content = LauncherI18n.Tr("Select Disc Image (.iso, .chd, .bin, .cue)");
            if (_pickDiscFolder != null) _pickDiscFolder.Content = LauncherI18n.Tr("Select Extracted Game Folder");
            if (_cancelInstallSource != null) _cancelInstallSource.Content = LauncherI18n.Tr("Cancel");
            if (_importKicker != null) _importKicker.Text = LauncherI18n.Tr("SAVE DATA IMPORT");
            if (_importTitle != null) _importTitle.Text = LauncherI18n.Tr("Import PS2 / PCSX2 Saves");
            if (_importDesc != null) _importDesc.Text = LauncherI18n.Tr("Import Shining Force EXA (SLUS-21567 / SLPM-66646) saves from a memory card image (.ps2, .mcd), a save archive (.psu), or a folder memory card. Existing saves are backed up automatically.");
            if (_importTargetLabel != null) _importTargetLabel.Text = LauncherI18n.Tr("Target memory card");
            if (_importTargetCombo != null && _importTargetCombo.Items.Count >= 2)
            {
                var mc0Item = _importTargetCombo.Items[0] as ComboBoxItem;
                var mc1Item = _importTargetCombo.Items[1] as ComboBoxItem;
                if (mc0Item != null) mc0Item.Content = LauncherI18n.Tr("Memory Card 1 (mc0)");
                if (mc1Item != null) mc1Item.Content = LauncherI18n.Tr("Memory Card 2 (mc1)");
            }
            if (_pickSaveFile != null) _pickSaveFile.Content = LauncherI18n.Tr("Select Memory Card / Save File (.ps2, .psu, .mcd)");
            if (_pickSaveFolder != null) _pickSaveFolder.Content = LauncherI18n.Tr("Select PCSX2 / PS2 Save Folder");
            if (_cancelImportSave != null) _cancelImportSave.Content = LauncherI18n.Tr("Cancel");
            if (_cancelInstallBtn != null) _cancelInstallBtn.Content = LauncherI18n.Tr("Cancel");
            if (!_busy && _sessionText != null) _sessionText.Text = LauncherI18n.Tr("Starting game...");
            if (!_busy && _progressHint != null) _progressHint.Text = LauncherI18n.Tr("Close the game window to return to the launcher.");
            if (_crashKicker != null) _crashKicker.Text = LauncherI18n.Tr("SESSION ENDED UNEXPECTEDLY");
            if (_crashTitle != null) _crashTitle.Text = LauncherI18n.Tr("The game exited unexpectedly");
            if (_crashOpenLogsBtn != null) _crashOpenLogsBtn.Content = LauncherI18n.Tr("Open Logs Folder");
            if (_crashCloseBtn != null) _crashCloseBtn.Content = LauncherI18n.Tr("Close");
            if (_dropOverlayTitle != null) _dropOverlayTitle.Text = LauncherI18n.Tr("Drop to Install or Import");
            if (_dropOverlayText != null) _dropOverlayText.Text = LauncherI18n.Tr("Drop disc image / folder to install, or .ps2/.psu save to import");

            // System Check
            if (_compatKicker != null) _compatKicker.Text = LauncherI18n.Tr("PRE-LAUNCH DIAGNOSTICS");
            if (_compatTitle != null) _compatTitle.Text = LauncherI18n.Tr("System Compatibility Check");
            if (_cardSysTitle != null) _cardSysTitle.Text = LauncherI18n.Tr("SYSTEM & CPU");
            if (_cardGpuTitle != null) _cardGpuTitle.Text = LauncherI18n.Tr("ACTIVE VULKAN GPU");
            if (_cardRenTitle != null) _cardRenTitle.Text = LauncherI18n.Tr("RENDERERS");
            if (_cardRtTitle != null) _cardRtTitle.Text = LauncherI18n.Tr("GEO RT, UPSCALING & FG");
            if (_copyCompatReport != null) _copyCompatReport.Content = LauncherI18n.Tr("Copy Full Report");
            if (_compatOpenLogsBtn != null) _compatOpenLogsBtn.Content = LauncherI18n.Tr("Open Logs Folder");
            if (_rerunCompatBtn != null) _rerunCompatBtn.Content = LauncherI18n.Tr("Re-run Check");
            if (_closeCompat != null) _closeCompat.Content = LauncherI18n.Tr("Close");

            foreach (var pair in _i18nBlocks)
                pair.Item1.Text = LauncherI18n.Tr(pair.Item2);
            foreach (var pair in _i18nToolTips)
                pair.Item1.ToolTip = LauncherI18n.Tr(pair.Item2);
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
                for (int gi = 1; gi < _gpuCombo.Items.Count && gi < _gpuValues.Count; gi++)
                {
                    var item = _gpuCombo.Items[gi] as ComboBoxItem;
                    if (item != null && string.Equals(Convert.ToString(item.Tag), "missing_gpu", StringComparison.Ordinal))
                        item.Content = _gpuValues[gi] + (_gpuProbeDone ? (" (" + LauncherI18n.Tr("not detected") + ")") : "");
                }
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
                    if (spec.Key == "PS2X_DYNAMIC_FPS" && _optionControls.ContainsKey("PS2X_GS_BACKEND") &&
                        _optionControls["PS2X_GS_BACKEND"].SelectedIndex == 0 &&
                        _optionControls.ContainsKey("PS2X_UNIFIED_FPS") && _optionControls["PS2X_UNIFIED_FPS"].SelectedIndex >= 2 &&
                        (!_optionControls.ContainsKey("PS2X_FRAME_GEN") || _optionControls["PS2X_FRAME_GEN"].SelectedIndex == 0))
                        _optionToggleLabels[spec.Key].Text = LauncherI18n.Tr("Auto (>60)");
                    else
                        _optionToggleLabels[spec.Key].Text = LauncherI18n.Tr(spec.Shown[curIdx]);
                }
            }

            if (_ctrlPresetCombo != null)
            {
                for (int i = 0; i < ControlsConfig.PresetLabels.Length && i < _ctrlPresetCombo.Items.Count; i++)
                {
                    var ci = _ctrlPresetCombo.Items[i] as ComboBoxItem;
                    if (ci != null) ci.Content = LauncherI18n.Tr(ControlsConfig.PresetLabels[i]);
                }
            }
            if (_ctrlMouseAimCombo != null)
            {
                for (int i = 0; i < ControlsConfig.MouseAimLabels.Length && i < _ctrlMouseAimCombo.Items.Count; i++)
                {
                    var ci = _ctrlMouseAimCombo.Items[i] as ComboBoxItem;
                    if (ci != null) ci.Content = LauncherI18n.Tr(ControlsConfig.MouseAimLabels[i]);
                }
            }
            if (_ctrlWalkModeCombo != null)
            {
                for (int i = 0; i < ControlsConfig.WalkModeLabels.Length && i < _ctrlWalkModeCombo.Items.Count; i++)
                {
                    var ci = _ctrlWalkModeCombo.Items[i] as ComboBoxItem;
                    if (ci != null) ci.Content = LauncherI18n.Tr(ControlsConfig.WalkModeLabels[i]);
                }
            }
            if (_ctrlResetPresetBtn != null) _ctrlResetPresetBtn.Content = LauncherI18n.Tr("Reset to preset");
            if (_ctrlGpResetBtn != null) _ctrlGpResetBtn.Content = LauncherI18n.Tr("Reset gamepad");
            if (_ctrlGpTriggerCombo != null && _ctrlGpTriggerCombo.Items.Count > 3)
            {
                var defItem = _ctrlGpTriggerCombo.Items[3] as ComboBoxItem;
                if (defItem != null) defItem.Content = LauncherI18n.Tr("25% (Default)");
            }
            if (_captureHint != null) _captureHint.Text = LauncherI18n.Tr("Esc \u2014 cancel   \u00B7   Backspace \u2014 clear");

            UpdateHidePlayingStateLabel();
            RefreshControlsUi();
            UpdateDynamicHotkeysUi();
            SelectSettingsTab(_currentSettingsTab);
            if (_optionControls.ContainsKey("PS2X_GS_BACKEND")) UpdateOptionAvailability();
            if (_settingsPanel != null && _settingsPanel.Visibility == Visibility.Visible)
                SyncRegionCombo(true);
            if (_upscalerStatusText != null && !_upscalerDownloading)
                UpdateUpscalerStatus();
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
                _statusText.Text = msg;
            }
            else if (_portable && !IsGameInstalled())
            {
                _statusDot.Fill = BrushFromHex("#B57B28");
                _statusText.Text = LauncherI18n.Tr("Select your disc backup to install");
            }
            else
            {
                _statusDot.Fill = BrushFromHex("#B53835");
                _statusText.Text = msg;
            }

            bool hasUs = IsRegionInstalled(false);
            bool hasJp = IsRegionInstalled(true);
            bool hasAnyDisc = hasUs || hasJp;
            bool isJp = ResolveActiveIsJp();
            bool canToggleRegion = hasUs && hasJp;
            if (_playBtnText != null)
                _playBtnText.Text = LauncherI18n.Tr((_portable && !hasAnyDisc) ? "Install Disc" : "Play");
            if (_regionTag != null)
            {
                if (_portable && !hasAnyDisc)
                {
                    _regionTag.Text = LauncherI18n.Tr("NO DISC");
                    _regionTag.Foreground = BrushFromHex(_isDarkTheme ? "#8491A3" : "#7B7265");
                }
                else
                {
                    _regionTag.Text = canToggleRegion
                        ? (isJp ? "NTSC-J  \u21C4" : "NTSC-U  \u21C4")
                        : (isJp ? "NTSC-J" : "NTSC-U");
                    _regionTag.Foreground = BrushFromHex(_isDarkTheme
                        ? (canToggleRegion ? "#CFA963" : "#9BA7B8")
                        : (canToggleRegion ? "#8C6930" : "#5E5549"));
                }
            }
            if (_regionSwitchBtn != null)
            {
                _regionSwitchBtn.IsEnabled = !IsAnyModalOpen() && canToggleRegion;
                _regionSwitchBtn.Cursor = canToggleRegion ? Cursors.Hand : Cursors.Arrow;
                ToolTipService.SetShowOnDisabled(_regionSwitchBtn, true);
                if (canToggleRegion)
                    _regionSwitchBtn.ToolTip = LauncherI18n.Tr("Click to switch between NTSC-U (USA) and NTSC-J (Japan)");
                else if (hasUs)
                    _regionSwitchBtn.ToolTip = LauncherI18n.Tr("NTSC-U installed. Install a Japan disc in Data & Saves to switch regions.");
                else if (hasJp)
                    _regionSwitchBtn.ToolTip = LauncherI18n.Tr("NTSC-J installed. Install a USA disc in Data & Saves to switch regions.");
                else
                    _regionSwitchBtn.ToolTip = LauncherI18n.Tr("No game disc installed yet");
            }
            if (_settingsPanel == null || _settingsPanel.Visibility != Visibility.Visible)
                SyncRegionCombo();

            string renderer = _settings["PS2X_GS_BACKEND"] == "parallel" ? "paraLLEl-GS" : "Geo";
            string scaleStr = _settings["PS2X_GS_BACKEND"] == "parallel" ? "1x" : (_settings["PS2X_GSN_SCALE"] + "x");
            string ufps = _settings["PS2X_UNIFIED_FPS"];
            string fps = ufps == "auto" ? LauncherI18n.Tr("Match Hz") : (ufps + " FPS");
            string aspect = _settings["PS2X_ASPECT"];
            string rtTag = "";
            if (_settings["PS2X_GS_BACKEND"] != "parallel" && _settings["PS2X_PT_MODE"] != "0")
            {
                bool rtNorm = _settings.ContainsKey("PS2X_RT_QUALITY") &&
                              string.Equals(_settings["PS2X_RT_QUALITY"], "normal", StringComparison.OrdinalIgnoreCase);
                rtTag = "  ·  " + LauncherI18n.Tr(rtNorm ? "RT Normal" : "RT High");
            }
            _configSummary.Text = string.Format("{0} {1}{2}  ·  {3}  ·  {4}", renderer, scaleStr, rtTag, fps, aspect);
            _play.IsEnabled = ready || (_portable && !IsGameInstalled());
            UpdateHomePresetHighlights();
        }


        private string UpscalerDir()
        {
            if (!string.IsNullOrEmpty(_recompDataDir))
                return System.IO.Path.Combine(_recompDataDir, "upscalers");
            return System.IO.Path.Combine(_runnerDirectory, "upscalers");
        }

        private string FindUpscalerFilePath(string fileName)
        {
            string primary = System.IO.Path.Combine(UpscalerDir(), fileName);
            if (File.Exists(primary)) return primary;
            string fallback = System.IO.Path.Combine(_runnerDirectory, "upscalers", fileName);
            if (File.Exists(fallback)) return fallback;
            return null;
        }

        private bool HasUpscalerFile(string fileName)
        {
            return FindUpscalerFilePath(fileName) != null;
        }

        private string GetUpscalerDllVersion(string fileName)
        {
            string path = FindUpscalerFilePath(fileName);
            if (string.IsNullOrEmpty(path)) return "";
            try
            {
                var fvi = FileVersionInfo.GetVersionInfo(path);
                if (fvi.FileMajorPart > 0 || fvi.FileMinorPart > 0 || fvi.FileBuildPart > 0)
                {
                    return fvi.FileBuildPart > 0
                        ? string.Format("{0}.{1}.{2}", fvi.FileMajorPart, fvi.FileMinorPart, fvi.FileBuildPart)
                        : string.Format("{0}.{1}", fvi.FileMajorPart, fvi.FileMinorPart);
                }
                if (!string.IsNullOrWhiteSpace(fvi.FileVersion))
                    return fvi.FileVersion.Trim().Replace(',', '.').Replace(" ", "");
            }
            catch { }
            return "";
        }

        private void UpdateUpscalerStatus(string customStatus = null)
        {
            if (_upscalerStatusText == null) return;
            bool hasFsr = HasUpscalerFile("amd_fidelityfx_loader_vk.dll") &&
                          HasUpscalerFile("amd_fidelityfx_upscaler_vk.dll");
            bool hasDlss = HasUpscalerFile("sl.interposer.dll") &&
                           HasUpscalerFile("nvngx_dlss.dll");
            bool hasRr = hasDlss &&
                         HasUpscalerFile("sl.dlss_d.dll") &&
                         HasUpscalerFile("nvngx_dlssd.dll");
            bool hasFg = hasDlss &&
                         HasUpscalerFile("sl.dlss_g.dll") &&
                         HasUpscalerFile("nvngx_dlssg.dll");
            if (_removeUpscalersBtn != null)
                _removeUpscalersBtn.IsEnabled = !_upscalerDownloading && (hasFsr || hasDlss || hasRr || hasFg);
            if (!string.IsNullOrEmpty(customStatus))
            {
                _upscalerStatusText.Text = customStatus;
                return;
            }
            string sYes = LauncherI18n.Tr("Installed");
            string sOpt = LauncherI18n.Tr("Supported · Optional");
            string sUnavail = LauncherI18n.Tr("Unavailable");
            string sRtxOnly = LauncherI18n.Tr("RTX only");
            string sFgOnly = LauncherI18n.Tr("RTX 40/50 only");

            bool hwExtOk = !_gpuCapsKnown || _gpuHasExtStorage;
            bool hwRtxOk = !_gpuCapsKnown || (_gpuIsNvidiaRtx && _gpuHasExtStorage);
            bool hwFgOk = !_gpuCapsKnown || (_detectedMaxFgMult >= 2 && _gpuHasExtStorage);

            string fsrVer = hasFsr ? GetUpscalerDllVersion("amd_fidelityfx_upscaler_vk.dll") : "";
            string dlssVer = hasDlss ? GetUpscalerDllVersion("nvngx_dlss.dll") : "";
            string slVer = hasDlss ? GetUpscalerDllVersion("sl.interposer.dll") : "";
            string fsrTag = hasFsr
                ? (string.IsNullOrEmpty(fsrVer) ? sYes : (sYes + " (v" + fsrVer + ")"))
                : (hwExtOk ? sOpt : sUnavail);
            string dlssTag;
            if (hasDlss)
            {
                if (!string.IsNullOrEmpty(dlssVer) && !string.IsNullOrEmpty(slVer))
                    dlssTag = sYes + " (v" + dlssVer + " / SL v" + slVer + ")";
                else if (!string.IsNullOrEmpty(dlssVer))
                    dlssTag = sYes + " (v" + dlssVer + ")";
                else if (!string.IsNullOrEmpty(slVer))
                    dlssTag = sYes + " (SL v" + slVer + ")";
                else
                    dlssTag = sYes;
            }
            else if (_gpuCapsKnown && !_gpuIsNvidiaRtx)
                dlssTag = sRtxOnly;
            else if (!hwRtxOk)
                dlssTag = sUnavail;
            else
                dlssTag = sOpt;

            string rrTag = hasRr ? sYes : ((_gpuCapsKnown && !_gpuIsNvidiaRtx) ? sRtxOnly : (hwRtxOk ? sOpt : sUnavail));
            string fgTag = hasFg ? sYes : ((_gpuCapsKnown && _detectedMaxFgMult < 2) ? sFgOnly : (hwFgOk ? sOpt : sUnavail));

            _upscalerStatusText.Text = string.Format(
                "AMD FSR 3.1/4: {0}  |  DLSS 4/4.5: {1}  |  DLSS RR: {2}  |  DLSS FG: {3}",
                fsrTag,
                dlssTag,
                rrTag,
                fgTag);
        }

        private void OpenUpscalersFolder()
        {
            try
            {
                string dir = UpscalerDir();
                Directory.CreateDirectory(dir);
                Process.Start(new ProcessStartInfo("explorer.exe", QuoteWindowsArg(dir)) { UseShellExecute = true });
            }
            catch (Exception ex) { ShowError(ex.Message); }
        }

        private void RemoveInstalledUpscalers()
        {
            if (_upscalerDownloading) return;
            if (Process.GetProcessesByName("ps2EntryRunner").Length > 0 || Process.GetProcessesByName("ps2EntryRunner_jp").Length > 0)
            {
                ShowError(LauncherI18n.Tr("Close the game before downloading or updating upscaler libraries."));
                return;
            }
            if (MessageBox.Show(_window,
                LauncherI18n.Tr("Remove all downloaded AMD FSR and NVIDIA DLSS libraries from the upscalers folder?"),
                "Project Geo-Fortress", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            try
            {
                string[] patterns = new[] { "amd_fidelityfx_*.dll", "sl.*.dll", "nvngx_*.dll" };
                var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { UpscalerDir() };
                if (!string.IsNullOrEmpty(_runnerDirectory))
                    dirs.Add(System.IO.Path.Combine(_runnerDirectory, "upscalers"));
                foreach (string d in dirs)
                {
                    if (!Directory.Exists(d)) continue;
                    foreach (string pat in patterns)
                    {
                        foreach (string file in Directory.GetFiles(d, pat))
                        {
                            try { File.Delete(file); } catch { }
                        }
                    }
                }
                UpdateUpscalerStatus();
                if (_optionControls.ContainsKey("PS2X_GS_BACKEND"))
                    UpdateOptionAvailability();
            }
            catch (Exception ex) { ShowError(ex.Message); }
        }

        private static string HttpGetStringAsync(string url, CancellationToken ct)
        {
            const int maxBytes = 2 * 1024 * 1024;
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.UserAgent = "Project-GeoFortress-Launcher";
            req.Timeout = 10000;
            req.ReadWriteTimeout = 10000;
            using (ct.Register(() => { try { req.Abort(); } catch { } }))
            using (var resp = (HttpWebResponse)req.GetResponse())
            {
                if (resp.ResponseUri == null || !string.Equals(resp.ResponseUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Refused non-HTTPS redirect.");
                if (resp.ContentLength > maxBytes)
                    throw new IOException("API response exceeds maximum size limit.");
                using (var src = resp.GetResponseStream())
                using (var ms = new MemoryStream())
                {
                    var buf = new byte[16384];
                    int n;
                    while ((n = src.Read(buf, 0, buf.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        if (ms.Length + n > maxBytes)
                            throw new IOException("API response exceeds maximum size limit.");
                        ms.Write(buf, 0, n);
                    }
                    return Encoding.UTF8.GetString(ms.ToArray());
                }
            }
        }

        private void SafeDispatch(Action action)
        {
            if (action == null || _window == null) return;
            var disp = _window.Dispatcher;
            if (disp == null || disp.HasShutdownStarted || disp.HasShutdownFinished) return;
            try
            {
                disp.BeginInvoke(action);
            }
            catch (System.Threading.Tasks.TaskCanceledException) { }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private void SafeDispatchInvoke(Action action)
        {
            if (action == null || _window == null) return;
            var disp = _window.Dispatcher;
            if (disp == null || disp.HasShutdownStarted || disp.HasShutdownFinished) return;
            try
            {
                if (disp.CheckAccess()) action();
                else disp.Invoke(action);
            }
            catch (System.Threading.Tasks.TaskCanceledException) { }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private T SafeDispatchInvoke<T>(Func<T> func, T fallback)
        {
            if (func == null || _window == null) return fallback;
            var disp = _window.Dispatcher;
            if (disp == null || disp.HasShutdownStarted || disp.HasShutdownFinished) return fallback;
            try
            {
                return disp.CheckAccess() ? func() : disp.Invoke(func);
            }
            catch (System.Threading.Tasks.TaskCanceledException) { return fallback; }
            catch (ObjectDisposedException) { return fallback; }
            catch (InvalidOperationException) { return fallback; }
        }

        private void HideSettingsNotice()
        {
            if (_settingsNoticeTimer != null) _settingsNoticeTimer.Stop();
            if (_settingsNoticeBanner != null) _settingsNoticeBanner.Visibility = Visibility.Collapsed;
        }

        private void ShowSettingsNotice(string text)
        {
            if (_settingsNoticeBanner == null || _settingsNoticeText == null || string.IsNullOrWhiteSpace(text))
                return;
            _settingsNoticeText.Text = text;
            _settingsNoticeBanner.Visibility = Visibility.Visible;
            if (_settingsNoticeTimer == null)
            {
                _settingsNoticeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5.5) };
                _settingsNoticeTimer.Tick += (s, e) =>
                {
                    _settingsNoticeTimer.Stop();
                    if (_settingsNoticeBanner != null) _settingsNoticeBanner.Visibility = Visibility.Collapsed;
                };
            }
            _settingsNoticeTimer.Stop();
            _settingsNoticeTimer.Start();
        }

        private static bool IsValidPeBinary(string path)
        {
            try
            {
                using (var fs = File.OpenRead(path))
                {
                    if (fs.Length < 64) return false;
                    byte[] magic = new byte[2];
                    return fs.Read(magic, 0, 2) == 2 && magic[0] == (byte)'M' && magic[1] == (byte)'Z';
                }
            }
            catch { return false; }
        }

        private void DownloadFileStreaming(string url, string destPath, CancellationToken ct)
        {
            const long maxDownloadBytes = 512L * 1024L * 1024L;
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.UserAgent = "Project-GeoFortress-Launcher";
            req.Timeout = 15000;
            req.ReadWriteTimeout = 20000;
            using (ct.Register(() => { try { req.Abort(); } catch { } }))
            using (var resp = (HttpWebResponse)req.GetResponse())
            {
                if (resp.ResponseUri == null || !string.Equals(resp.ResponseUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Refused non-HTTPS download redirect.");
                if (resp.ContentLength > maxDownloadBytes)
                    throw new IOException("Download exceeds maximum allowed size (512 MB).");
                using (var src = resp.GetResponseStream())
                using (var dst = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536))
                {
                    long total = resp.ContentLength;
                    long received = 0;
                    var buf = new byte[65536];
                    var sw = Stopwatch.StartNew();
                    long lastUiMs = -200;
                    int n;
                    while ((n = src.Read(buf, 0, buf.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        if (received + n > maxDownloadBytes)
                            throw new IOException("Download exceeds maximum allowed size (512 MB).");
                        dst.Write(buf, 0, n);
                        received += n;
                        long nowMs = sw.ElapsedMilliseconds;
                        if (nowMs - lastUiMs >= 100 || (total > 0 && received >= total))
                        {
                            lastUiMs = nowMs;
                            double recMb = received / (1024.0 * 1024.0);
                            double totMb = total > 0 ? (total / (1024.0 * 1024.0)) : 0;
                            double sec = Math.Max(0.1, sw.Elapsed.TotalSeconds);
                            double mbps = recMb / sec;
                            int pct = total > 0 ? (int)Math.Min(100, (received * 100L) / total) : 0;
                            bool indet = total <= 0;
                            string detail = total > 0
                                ? string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.1} / {1:0.1} MB  \u00B7  {2:0.1} MB/s", recMb, totMb, mbps)
                                : string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.1} MB  \u00B7  {1:0.1} MB/s", recMb, mbps);
                            SafeDispatch(new Action(() =>
                            {
                                if (_upscalerProgressBar != null)
                                {
                                    _upscalerProgressBar.IsIndeterminate = indet;
                                    if (!indet) _upscalerProgressBar.Value = pct;
                                }
                                if (_upscalerProgressDetail != null) _upscalerProgressDetail.Text = detail;
                            }));
                        }
                    }
                    if (total > 0 && received != total)
                        throw new IOException(string.Format("Incomplete download ({0} of {1} bytes).", received, total));
                }
            }
        }

        private void CancelUpscalerDownload()
        {
            var cts = _upscalerDownloadCts;
            if (cts != null)
            {
                try { cts.Cancel(); } catch { }
            }
        }

        private void StartUpscalerDownload(bool isDlss, Action onSuccess = null)
        {
            if (_upscalerDownloading) return;
            if (Process.GetProcessesByName("ps2EntryRunner").Length > 0 || Process.GetProcessesByName("ps2EntryRunner_jp").Length > 0)
            {
                ShowError(LauncherI18n.Tr("Close the game before downloading or updating upscaler libraries."));
                return;
            }
            if (isDlss && _gpuCapsKnown && !_gpuIsNvidiaRtx)
            {
                if (MessageBox.Show(_window,
                    LauncherI18n.Tr("Your detected GPU is not an NVIDIA RTX GPU. NVIDIA DLSS requires an NVIDIA RTX GPU (AMD FSR works on all GPUs).\r\n\r\nDownload NVIDIA DLSS libraries anyway?"),
                    "Project Geo-Fortress", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                    return;
            }
            _upscalerDownloading = true;
            _upscalerDoneEvent.Reset();
            _upscalerDownloadCts = new CancellationTokenSource();
            var ct = _upscalerDownloadCts.Token;
            if (_downloadFsrBtn != null) _downloadFsrBtn.IsEnabled = false;
            if (_downloadDlssBtn != null) _downloadDlssBtn.IsEnabled = false;
            if (_removeUpscalersBtn != null) _removeUpscalersBtn.IsEnabled = false;
            if (_upscalerProgressPanel != null) _upscalerProgressPanel.Visibility = Visibility.Visible;
            if (_upscalerProgressBar != null) { _upscalerProgressBar.IsIndeterminate = true; _upscalerProgressBar.Value = 0; }
            if (_upscalerProgressDetail != null) _upscalerProgressDetail.Text = "";
            UpdateUpscalerStatus(LauncherI18n.Tr(isDlss
                ? "Checking latest official NVIDIA Streamline / DLSS release..."
                : "Checking latest official AMD FidelityFX SDK release..."));

            var t = new Thread(delegate()
            {
                string err = null;
                bool wasCancelled = false;
                try
                {
                    ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
                    string dir = UpscalerDir();
                    Directory.CreateDirectory(dir);
                    if (!isDlss)
                    {
                        string tag = "v2.4.0";
                        try
                        {
                            string json = HttpGetStringAsync("https://api.github.com/repos/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK/releases/latest", ct);
                            var m = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"([^\"]+)\"");
                            if (m.Success && Regex.IsMatch(m.Groups[1].Value, @"^v?\d+(\.\d+){1,3}$"))
                                tag = m.Groups[1].Value;
                        }
                        catch (OperationCanceledException) { throw; }
                        catch { }

                        ct.ThrowIfCancellationRequested();
                        string rawBase = "https://raw.githubusercontent.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK/" + tag + "/Kits/FidelityFX/signedbin/";
                        string loaderTmp = System.IO.Path.Combine(dir, "amd_fidelityfx_loader_vk.dll.tmp");
                        string upscalerTmp = System.IO.Path.Combine(dir, "amd_fidelityfx_upscaler_vk.dll.tmp");
                        try
                        {
                            SafeDispatch(new Action(delegate { UpdateUpscalerStatus(string.Format(LauncherI18n.Tr("Downloading AMD FidelityFX {0} ({1})..."), tag, "amd_fidelityfx_loader_vk.dll")); }));
                            DownloadFileStreaming(rawBase + "amd_fidelityfx_loader_vk.dll", loaderTmp, ct);
                            SafeDispatch(new Action(delegate { UpdateUpscalerStatus(string.Format(LauncherI18n.Tr("Downloading AMD FidelityFX {0} ({1})..."), tag, "amd_fidelityfx_upscaler_vk.dll, ~35 MB")); }));
                            DownloadFileStreaming(rawBase + "amd_fidelityfx_upscaler_vk.dll", upscalerTmp, ct);
                            if (new FileInfo(loaderTmp).Length < 4096 || new FileInfo(upscalerTmp).Length < 65536 ||
                                !IsValidPeBinary(loaderTmp) || !IsValidPeBinary(upscalerTmp))
                                throw new InvalidDataException("Downloaded AMD FidelityFX library is incomplete or invalid.");
                            ReplaceFile(loaderTmp, System.IO.Path.Combine(dir, "amd_fidelityfx_loader_vk.dll"));
                            ReplaceFile(upscalerTmp, System.IO.Path.Combine(dir, "amd_fidelityfx_upscaler_vk.dll"));
                        }
                        finally
                        {
                            try { if (File.Exists(loaderTmp)) File.Delete(loaderTmp); } catch { }
                            try { if (File.Exists(upscalerTmp)) File.Delete(upscalerTmp); } catch { }
                        }
                    }
                    else
                    {
                        string zipUrl = "https://github.com/NVIDIA-RTX/Streamline/releases/download/v2.14.16/streamline-sdk-v2.14.16.zip";
                        string tag = "v2.14.16";
                        try
                        {
                            string json = HttpGetStringAsync("https://api.github.com/repos/NVIDIA-RTX/Streamline/releases/latest", ct);
                            var mt = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"([^\"]+)\"");
                            if (mt.Success && Regex.IsMatch(mt.Groups[1].Value, @"^v?\d+(\.\d+){1,3}$"))
                                tag = mt.Groups[1].Value;
                            foreach (Match mx in Regex.Matches(json, "\"browser_download_url\"\\s*:\\s*\"(https://[^\"]+/streamline-sdk-[^\"]+\\.zip)\""))
                            {
                                string cand = mx.Groups[1].Value;
                                if (cand.StartsWith("https://github.com/NVIDIA-RTX/Streamline/releases/download/", StringComparison.OrdinalIgnoreCase) &&
                                    cand.IndexOf("aarch64", StringComparison.OrdinalIgnoreCase) < 0 &&
                                    cand.IndexOf("arm64", StringComparison.OrdinalIgnoreCase) < 0)
                                {
                                    zipUrl = cand;
                                    break;
                                }
                            }
                        }
                        catch (OperationCanceledException) { throw; }
                        catch { }

                        ct.ThrowIfCancellationRequested();
                        string tmpZip = System.IO.Path.Combine(dir, "streamline_tmp.zip");
                        string stageDir = System.IO.Path.Combine(dir, "_dlss_stage_" + Process.GetCurrentProcess().Id);
                        try
                        {
                            SafeDispatch(new Action(delegate { UpdateUpscalerStatus(string.Format(LauncherI18n.Tr("Downloading NVIDIA Streamline {0} (~260 MB, please wait)..."), tag)); }));
                            DownloadFileStreaming(zipUrl, tmpZip, ct);
                            ct.ThrowIfCancellationRequested();
                            SafeDispatch(new Action(delegate
                            {
                                if (_upscalerProgressBar != null) _upscalerProgressBar.IsIndeterminate = true;
                                UpdateUpscalerStatus(LauncherI18n.Tr("Extracting NVIDIA DLSS 4/4.5 & FG libraries..."));
                            }));
                            var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
                                "sl.interposer.dll", "sl.common.dll", "sl.dlss.dll", "sl.dlss_d.dll", "sl.dlss_g.dll",
                                "sl.reflex.dll", "sl.pcl.dll", "nvngx_dlss.dll", "nvngx_dlssd.dll", "nvngx_dlssg.dll"
                            };
                            Directory.CreateDirectory(stageDir);
                            var extracted = new List<string>();
                            using (var za = ZipFile.OpenRead(tmpZip))
                            {
                                foreach (var e in za.Entries)
                                {
                                    ct.ThrowIfCancellationRequested();
                                    if (!e.FullName.StartsWith("bin/x64/", StringComparison.OrdinalIgnoreCase)) continue;
                                    string fn = System.IO.Path.GetFileName(e.FullName);
                                    if (wanted.Contains(fn))
                                    {
                                        string outPath = System.IO.Path.Combine(stageDir, fn);
                                        e.ExtractToFile(outPath, true);
                                        if (!IsValidPeBinary(outPath))
                                            throw new InvalidDataException("Extracted DLSS binary is invalid: " + fn);
                                        extracted.Add(fn);
                                    }
                                }
                            }
                            if (!File.Exists(System.IO.Path.Combine(stageDir, "sl.interposer.dll")) ||
                                !File.Exists(System.IO.Path.Combine(stageDir, "nvngx_dlss.dll")))
                                throw new InvalidDataException("Streamline archive did not contain required DLSS x64 binaries.");
                            foreach (string fn in extracted)
                                ReplaceFile(System.IO.Path.Combine(stageDir, fn), System.IO.Path.Combine(dir, fn));
                        }
                        finally
                        {
                            try { if (File.Exists(tmpZip)) File.Delete(tmpZip); } catch { }
                            try { if (Directory.Exists(stageDir)) Directory.Delete(stageDir, true); } catch { }
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    wasCancelled = true;
                }
                catch (WebException wex)
                {
                    if (ct.IsCancellationRequested || wex.Status == WebExceptionStatus.RequestCanceled)
                        wasCancelled = true;
                    else
                        err = wex.Message;
                }
                catch (Exception ex)
                {
                    if (ct.IsCancellationRequested) wasCancelled = true;
                    else err = ex.Message;
                }
                finally
                {
                    _upscalerDownloading = false;
                    var doneCts = Interlocked.Exchange(ref _upscalerDownloadCts, null);
                    if (doneCts != null) { try { doneCts.Dispose(); } catch { } }
                    _upscalerDoneEvent.Set();
                }
                SafeDispatch(new Action(delegate
                {
                    if (_downloadFsrBtn != null) _downloadFsrBtn.IsEnabled = true;
                    if (_downloadDlssBtn != null) _downloadDlssBtn.IsEnabled = true;
                    if (_upscalerProgressPanel != null) _upscalerProgressPanel.Visibility = Visibility.Collapsed;
                    if (wasCancelled)
                        UpdateUpscalerStatus(LauncherI18n.Tr("Download cancelled."));
                    else if (err != null)
                        UpdateUpscalerStatus(string.Format(LauncherI18n.Tr("Download failed: {0}"), err));
                    else
                    {
                        UpdateUpscalerStatus();
                        if (onSuccess != null) onSuccess();
                    }
                    if (_optionControls.ContainsKey("PS2X_GS_BACKEND"))
                        UpdateOptionAvailability();
                }));
            });
            t.IsBackground = true;
            t.Start();
        }

        // ---------------------------------------------------------------------
        // Stage 13C: Native HD & PBR Texture Generator Wizard (sfexa_texgen.exe)
        // ---------------------------------------------------------------------
        private string HdPackDir()
        {
            if (!string.IsNullOrEmpty(_recompDataDir))
                return System.IO.Path.Combine(_recompDataDir, "hd_packs");
            return System.IO.Path.Combine(_portable ? _root : _runnerDirectory, "hd_packs");
        }

        private void ProbeHdPackAvailability(out bool hasWorld, out bool hasHud)
        {
            hasWorld = false;
            hasHud = false;
            try
            {
                string dir = HdPackDir();
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                    return;
                string wdir = System.IO.Path.Combine(dir, "world");
                if (Directory.Exists(wdir))
                {
                    foreach (string f in Directory.EnumerateFiles(wdir))
                    {
                        string ext = System.IO.Path.GetExtension(f).ToLowerInvariant();
                        if (ext == ".dds" || ext == ".ktx2" || ext == ".png") { hasWorld = true; break; }
                    }
                }
                string hdir = System.IO.Path.Combine(dir, "hud");
                if (Directory.Exists(hdir))
                {
                    foreach (string f in Directory.EnumerateFiles(hdir))
                    {
                        string ext = System.IO.Path.GetExtension(f).ToLowerInvariant();
                        if (ext == ".dds" || ext == ".ktx2" || ext == ".png") { hasHud = true; break; }
                    }
                }
                if (!hasHud)
                {
                    string fdir = System.IO.Path.Combine(dir, "fonts");
                    if (Directory.Exists(fdir))
                    {
                        foreach (string f in Directory.EnumerateFiles(fdir))
                        {
                            string ext = System.IO.Path.GetExtension(f).ToLowerInvariant();
                            if (ext == ".ttf" || ext == ".otf") { hasHud = true; break; }
                        }
                    }
                }
                if (!hasWorld || !hasHud)
                {
                    string mf = System.IO.Path.Combine(dir, "manifest.json");
                    if (File.Exists(mf))
                    {
                        string body = File.ReadAllText(mf);
                        Func<string, bool> hasNonEmptyArraySection = key =>
                        {
                            int searchFrom = 0;
                            while (searchFrom < body.Length)
                            {
                                int kpos = body.IndexOf(key, searchFrom, StringComparison.Ordinal);
                                if (kpos < 0) return false;
                                int i = kpos + key.Length;
                                while (i < body.Length && (body[i] == ' ' || body[i] == '\t' || body[i] == '\r' || body[i] == '\n')) i++;
                                if (i < body.Length && body[i] == ':')
                                {
                                    i++;
                                    while (i < body.Length && (body[i] == ' ' || body[i] == '\t' || body[i] == '\r' || body[i] == '\n')) i++;
                                    if (i < body.Length && body[i] == '[')
                                    {
                                        for (int j = i + 1; j < body.Length; j++)
                                        {
                                            char ch = body[j];
                                            if (ch == ' ' || ch == '\t' || ch == '\r' || ch == '\n') continue;
                                            return ch != ']';
                                        }
                                        return false;
                                    }
                                }
                                searchFrom = kpos + key.Length;
                            }
                            return false;
                        };
                        if (!hasWorld && hasNonEmptyArraySection("\"world\""))
                            hasWorld = true;
                        if (!hasHud && (hasNonEmptyArraySection("\"hud\"") ||
                                        body.IndexOf(".ttf", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                        body.IndexOf(".otf", StringComparison.OrdinalIgnoreCase) >= 0))
                            hasHud = true;
                    }
                }
            }
            catch { }
        }

        private string TexGenModelDir()
        {
            return System.IO.Path.Combine(HdPackDir(), "models");
        }

        private string FindTexGenExe()
        {
            string[] candidates = new[]
            {
                System.IO.Path.Combine(_root, "sfexa_texgen.exe"),
                System.IO.Path.Combine(_runnerDirectory, "sfexa_texgen.exe"),
                System.IO.Path.Combine(System.IO.Path.GetDirectoryName(_root) ?? _root, "PS2Recomp", "out", "build-clang", "ps2xRuntime", "sfexa_texgen.exe")
            };
            foreach (string c in candidates)
            {
                if (!string.IsNullOrEmpty(c) && File.Exists(c)) return c;
            }
            return null;
        }

        private bool HasRealCuganModels()
        {
            string dir = TexGenModelDir();
            bool has4x = File.Exists(System.IO.Path.Combine(dir, "up4x-conservative.param")) &&
                         (File.Exists(System.IO.Path.Combine(dir, "up4x-conservative.bin")) ||
                          File.Exists(System.IO.Path.Combine(dir, "up4x-conservative.ncnn.bin")));
            return has4x;
        }

        private void PopulateTexGenCombos()
        {
            if (_texGenPresetCombo != null)
            {
                int prev = _texGenPresetCombo.SelectedIndex >= 0 ? _texGenPresetCombo.SelectedIndex : 0;
                _texGenPresetCombo.Items.Clear();
                _texGenPresetCombo.Items.Add(LauncherI18n.Tr("Full HD + PBR (4x)"));
                _texGenPresetCombo.Items.Add(LauncherI18n.Tr("HD Albedo Only (4x)"));
                _texGenPresetCombo.Items.Add(LauncherI18n.Tr("PBR Maps Only (1x)"));
                _texGenPresetCombo.SelectedIndex = Math.Min(prev, 2);
            }
            if (_texGenScopeCombo != null)
            {
                int prev = _texGenScopeCombo.SelectedIndex >= 0 ? _texGenScopeCombo.SelectedIndex : 0;
                _texGenScopeCombo.Items.Clear();
                _texGenScopeCombo.Items.Add(LauncherI18n.Tr("Vertical Slice (Fast Preview)"));
                _texGenScopeCombo.Items.Add(LauncherI18n.Tr("Full Disc (All Stages & Portraits)"));
                _texGenScopeCombo.SelectedIndex = Math.Min(prev, 1);
            }
        }

        private void UpdateTexGenHudStateLabel()
        {
            if (_texGenHudState != null && _texGenHudToggle != null)
                _texGenHudState.Text = LauncherI18n.Tr(_texGenHudToggle.IsChecked == true ? "On" : "Off");
        }

        private void UpdateTexGenStatus(string customStatus = null)
        {
            if (_texGenCard != null)
                _texGenCard.Visibility = (ShowHdPackUi && FindTexGenExe() != null) ? Visibility.Visible : Visibility.Collapsed;
            if (_texGenStatusText == null) return;
            string packDir = HdPackDir();
            bool hasPack = File.Exists(System.IO.Path.Combine(packDir, "manifest.json"));
            bool hasModel = HasRealCuganModels();
            if (_texGenRemovePackBtn != null)
                _texGenRemovePackBtn.IsEnabled = !_texGenBusy && hasPack;
            if (!string.IsNullOrEmpty(customStatus))
            {
                _texGenStatusText.Text = customStatus;
                return;
            }
            string packState = LauncherI18n.Tr(hasPack ? "Installed" : "Not generated");
            string modelState = LauncherI18n.Tr(hasModel ? "Real-CUGAN 4x" : "CPU Fallback");
            _texGenStatusText.Text = string.Format(LauncherI18n.Tr("Pack: {0}  |  AI Model: {1}"), packState, modelState);
        }

        private void SetTexGenControlsEnabled(bool enabled)
        {
            if (_texGenGenerateBtn != null) _texGenGenerateBtn.IsEnabled = enabled;
            if (_texGenDownloadModelBtn != null) _texGenDownloadModelBtn.IsEnabled = enabled;
            if (_texGenPresetCombo != null) _texGenPresetCombo.IsEnabled = enabled;
            if (_texGenScopeCombo != null) _texGenScopeCombo.IsEnabled = enabled;
            if (_texGenHudToggle != null) _texGenHudToggle.IsEnabled = enabled;
            if (_texGenRemovePackBtn != null)
                _texGenRemovePackBtn.IsEnabled = enabled && File.Exists(System.IO.Path.Combine(HdPackDir(), "manifest.json"));
        }

        private void OpenHdPacksFolder()
        {
            try
            {
                string dir = HdPackDir();
                Directory.CreateDirectory(dir);
                Process.Start(new ProcessStartInfo("explorer.exe", QuoteWindowsArg(dir)) { UseShellExecute = true });
            }
            catch (Exception ex) { ShowError(ex.Message); }
        }

        private void RemoveHdPack()
        {
            if (_texGenBusy) return;
            if (Process.GetProcessesByName("ps2EntryRunner").Length > 0 || Process.GetProcessesByName("ps2EntryRunner_jp").Length > 0)
            {
                ShowError(LauncherI18n.Tr("Close the game before generating or modifying HD texture packs."));
                return;
            }
            if (MessageBox.Show(_window,
                LauncherI18n.Tr("Remove all generated HD texture pack files from hd_packs/?"),
                "Project Geo-Fortress", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            try
            {
                string dir = HdPackDir();
                foreach (string sub in new[] { "world", "hud", "fonts" })
                {
                    string p = System.IO.Path.Combine(dir, sub);
                    if (Directory.Exists(p)) Directory.Delete(p, true);
                }
                foreach (string fn in new[] { "manifest.json", ".texgen_cache" })
                {
                    string p = System.IO.Path.Combine(dir, fn);
                    if (File.Exists(p)) File.Delete(p);
                }
                UpdateTexGenStatus();
                UpdateOptionAvailability();
            }
            catch (Exception ex) { ShowError(ex.Message); }
        }

        private static string ComputeFileSha256Hex(string path)
        {
            using (var sha = SHA256.Create())
            using (var fs = File.OpenRead(path))
            {
                byte[] hash = sha.ComputeHash(fs);
                var sb = new StringBuilder(64);
                foreach (byte b in hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        private void DownloadFileToTexGenBar(string url, string destPath, CancellationToken ct)
        {
            const long maxModelBytes = 128L * 1024L * 1024L;
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.UserAgent = "Project-GeoFortress-Launcher";
            req.Timeout = 15000;
            req.ReadWriteTimeout = 20000;
            using (ct.Register(() => { try { req.Abort(); } catch { } }))
            using (var resp = (HttpWebResponse)req.GetResponse())
            {
                if (resp.ResponseUri == null || !string.Equals(resp.ResponseUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Refused non-HTTPS model download redirect.");
                if (resp.ContentLength > maxModelBytes)
                    throw new IOException("Model download exceeds maximum allowed size (128 MB).");
                using (var src = resp.GetResponseStream())
                using (var dst = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536))
                {
                    long total = resp.ContentLength;
                    long received = 0;
                    var buf = new byte[65536];
                    var sw = Stopwatch.StartNew();
                    long lastUiMs = -200;
                    int n;
                    while ((n = src.Read(buf, 0, buf.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        if (received + n > maxModelBytes)
                            throw new IOException("Model download exceeds maximum allowed size (128 MB).");
                        dst.Write(buf, 0, n);
                        received += n;
                        long nowMs = sw.ElapsedMilliseconds;
                        if (nowMs - lastUiMs >= 100 || (total > 0 && received >= total))
                        {
                            lastUiMs = nowMs;
                            int pct = total > 0 ? (int)Math.Min(100, (received * 100L) / total) : 0;
                            bool indet = total <= 0;
                            double recMb = received / (1024.0 * 1024.0);
                            double totMb = total > 0 ? (total / (1024.0 * 1024.0)) : 0;
                            string detail = total > 0
                                ? string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.2} / {1:0.2} MB", recMb, totMb)
                                : string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.2} MB", recMb);
                            SafeDispatch(new Action(() =>
                            {
                                if (_texGenProgressBar != null)
                                {
                                    _texGenProgressBar.IsIndeterminate = indet;
                                    if (!indet) _texGenProgressBar.Value = pct;
                                }
                                if (_texGenProgressDetail != null) _texGenProgressDetail.Text = detail;
                            }));
                        }
                    }
                    if (total > 0 && received != total)
                        throw new IOException(string.Format("Incomplete download ({0} of {1} bytes).", received, total));
                }
            }
        }

        private void StartTexGenModelDownload()
        {
            if (_texGenBusy) return;
            _texGenBusy = true;
            _texGenPaused = false;
            _texGenDoneEvent.Reset();
            _texGenCts = new CancellationTokenSource();
            var ct = _texGenCts.Token;
            SetTexGenControlsEnabled(false);
            if (_texGenPauseBtn != null) _texGenPauseBtn.Visibility = Visibility.Collapsed;
            if (_texGenProgressPanel != null) _texGenProgressPanel.Visibility = Visibility.Visible;
            if (_texGenProgressBar != null) { _texGenProgressBar.IsIndeterminate = true; _texGenProgressBar.Value = 0; }
            if (_texGenProgressDetail != null) _texGenProgressDetail.Text = "";
            UpdateTexGenStatus(LauncherI18n.Tr("Downloading Real-CUGAN conservative AI models (~5.4 MB)..."));

            // Verified MIT open-weights Real-CUGAN conservative models (nihui/realcugan-ncnn-vulkan) with pinned SHA-256.
            var files = new[]
            {
                Tuple.Create("up4x-conservative.param", "ffbcdc7ef979e13f4d0b61542d32e88ec6316e4962535f851a9ddfccc4cad4c1"),
                Tuple.Create("up4x-conservative.bin",   "1ffde324bf3444adade3e70ff4ff4eac7a4bfbf4c01b5aab4563a89e5cec16da"),
                Tuple.Create("up2x-conservative.param", "4b3b5c5710ad1d00503c8243417aa75f13fe497723e8b4952e8b1abfc08f9b84"),
                Tuple.Create("up2x-conservative.bin",   "91c72c136e7ff8556323d4449c5ceeff22d9829bf8463a01137cadb8d59b84a0"),
            };
            const string baseUrl = "https://raw.githubusercontent.com/nihui/realcugan-ncnn-vulkan/master/models/models-se/";

            var th = new Thread(delegate()
            {
                string err = null;
                bool cancelled = false;
                try
                {
                    ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
                    string dir = TexGenModelDir();
                    Directory.CreateDirectory(dir);
                    foreach (var f in files)
                    {
                        ct.ThrowIfCancellationRequested();
                        string tmp = System.IO.Path.Combine(dir, f.Item1 + ".tmp");
                        string dst = System.IO.Path.Combine(dir, f.Item1);
                        try
                        {
                            DownloadFileToTexGenBar(baseUrl + f.Item1, tmp, ct);
                            SafeDispatch(new Action(() => UpdateTexGenStatus(LauncherI18n.Tr("Verifying SHA-256 checksums..."))));
                            string actual = ComputeFileSha256Hex(tmp);
                            if (!string.Equals(actual, f.Item2, StringComparison.OrdinalIgnoreCase))
                                throw new InvalidDataException(string.Format(LauncherI18n.Tr("SHA-256 verification failed for {0}."), f.Item1));
                            ReplaceFile(tmp, dst);
                        }
                        finally
                        {
                            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                        }
                    }
                }
                catch (OperationCanceledException) { cancelled = true; }
                catch (WebException wex)
                {
                    if (ct.IsCancellationRequested || wex.Status == WebExceptionStatus.RequestCanceled) cancelled = true;
                    else err = wex.Message;
                }
                catch (Exception ex)
                {
                    if (ct.IsCancellationRequested) cancelled = true;
                    else err = ex.Message;
                }
                finally
                {
                    _texGenBusy = false;
                    var doneCts = Interlocked.Exchange(ref _texGenCts, null);
                    if (doneCts != null) { try { doneCts.Dispose(); } catch { } }
                    _texGenDoneEvent.Set();
                }
                SafeDispatch(new Action(() =>
                {
                    SetTexGenControlsEnabled(true);
                    if (_texGenProgressPanel != null) _texGenProgressPanel.Visibility = Visibility.Collapsed;
                    if (_texGenPauseBtn != null) _texGenPauseBtn.Visibility = Visibility.Visible;
                    if (cancelled) UpdateTexGenStatus(LauncherI18n.Tr("Download cancelled."));
                    else if (err != null) UpdateTexGenStatus(string.Format(LauncherI18n.Tr("Download failed: {0}"), err));
                    else UpdateTexGenStatus(LauncherI18n.Tr("Real-CUGAN AI models installed and verified."));
                }));
            });
            th.IsBackground = true;
            th.Start();
        }

        private void ToggleTexGenPause()
        {
            Process proc;
            lock (_texGenProcLock) proc = _texGenProcess;
            if (proc == null) return;
            try
            {
                if (proc.HasExited) return;
                if (!_texGenPaused)
                {
                    NativeMethods.NtSuspendProcess(proc.Handle);
                    _texGenPaused = true;
                    if (_texGenPauseBtn != null) _texGenPauseBtn.Content = LauncherI18n.Tr("Resume");
                    UpdateTexGenStatus(LauncherI18n.Tr("Paused"));
                }
                else
                {
                    NativeMethods.NtResumeProcess(proc.Handle);
                    _texGenPaused = false;
                    if (_texGenPauseBtn != null) _texGenPauseBtn.Content = LauncherI18n.Tr("Pause");
                    UpdateTexGenStatus(LauncherI18n.Tr("Generating HD textures from your local disc..."));
                }
            }
            catch { }
        }

        private void CancelTexGen()
        {
            var cts = _texGenCts;
            if (cts != null) { try { cts.Cancel(); } catch { } }
            Process proc;
            lock (_texGenProcLock) proc = _texGenProcess;
            if (proc != null)
            {
                try
                {
                    if (_texGenPaused)
                    {
                        try { NativeMethods.NtResumeProcess(proc.Handle); } catch { }
                        _texGenPaused = false;
                    }
                    if (!proc.HasExited) proc.Kill();
                }
                catch { }
            }
        }

        private void StartTexGenRun()
        {
            if (_texGenBusy) return;
            if (Process.GetProcessesByName("ps2EntryRunner").Length > 0 || Process.GetProcessesByName("ps2EntryRunner_jp").Length > 0)
            {
                ShowError(LauncherI18n.Tr("Close the game before generating or modifying HD texture packs."));
                return;
            }
            string discDir = FindInstalledRegionDir(ResolveActiveIsJp());
            if (string.IsNullOrEmpty(discDir) || !File.Exists(System.IO.Path.Combine(discDir, "DIRIMAGE.DAT")))
            {
                ShowError(LauncherI18n.Tr("Install your Shining Force EXA disc backup first before generating HD textures."));
                return;
            }
            string texGenExe = FindTexGenExe();
            if (string.IsNullOrEmpty(texGenExe))
            {
                ShowError(LauncherI18n.Tr("Texture generator binary (sfexa_texgen.exe) was not found next to the launcher."));
                return;
            }

            int presetIdx = _texGenPresetCombo != null ? _texGenPresetCombo.SelectedIndex : 0;
            string presetArg = presetIdx == 1 ? "hd_albedo" : (presetIdx == 2 ? "pbr_only" : "full_hd_pbr");
            bool vertSlice = _texGenScopeCombo == null || _texGenScopeCombo.SelectedIndex == 0;
            bool includeHud = _texGenHudToggle == null || _texGenHudToggle.IsChecked == true;
            string outDir = HdPackDir();
            string modelDir = TexGenModelDir();

            // Disk-space pre-check on target volume
            try
            {
                Directory.CreateDirectory(outDir);
                string rootPath = System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(outDir));
                if (!string.IsNullOrEmpty(rootPath))
                {
                    var di = new DriveInfo(rootPath);
                    long estMb = vertSlice ? (includeHud ? 1350L : 420L) : (includeHud ? 3200L : 1400L);
                    long availMb = di.AvailableFreeSpace / (1024L * 1024L);
                    if (availMb < estMb)
                    {
                        ShowError(string.Format(LauncherI18n.Tr("Insufficient free disk space on the target drive. Estimated required: {0} MB, available: {1} MB."), estMb, availMb));
                        return;
                    }
                }
            }
            catch { }

            _texGenBusy = true;
            _texGenPaused = false;
            _texGenDoneEvent.Reset();
            _texGenCts = new CancellationTokenSource();
            var ct = _texGenCts.Token;
            SetTexGenControlsEnabled(false);
            if (_texGenPauseBtn != null)
            {
                _texGenPauseBtn.Visibility = Visibility.Visible;
                _texGenPauseBtn.Content = LauncherI18n.Tr("Pause");
            }
            if (_texGenProgressPanel != null) _texGenProgressPanel.Visibility = Visibility.Visible;
            if (_texGenProgressBar != null) { _texGenProgressBar.IsIndeterminate = true; _texGenProgressBar.Value = 0; }
            if (_texGenProgressDetail != null) _texGenProgressDetail.Text = "";
            UpdateTexGenStatus(LauncherI18n.Tr("Generating HD textures from your local disc..."));

            var argsSb = new StringBuilder();
            argsSb.Append("--disc-dir ").Append(QuoteWindowsArg(discDir)).Append(' ');
            argsSb.Append("--out-dir ").Append(QuoteWindowsArg(outDir)).Append(' ');
            argsSb.Append("--preset ").Append(presetArg).Append(' ');
            argsSb.Append("--hud ").Append(includeHud ? "1" : "0").Append(' ');
            argsSb.Append("--scale 4 ");
            if (vertSlice) argsSb.Append("--vertical-slice ");
            if (HasRealCuganModels()) argsSb.Append("--model-dir ").Append(QuoteWindowsArg(modelDir)).Append(' ');

            string argLine = argsSb.ToString();
            var th = new Thread(delegate()
            {
                int exitCode = -1;
                bool cancelled = false;
                string lastErr = null;
                try
                {
                    ct.ThrowIfCancellationRequested();
                    var psi = new ProcessStartInfo(texGenExe, argLine)
                    {
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                        StandardOutputEncoding = Encoding.UTF8,
                        StandardErrorEncoding = Encoding.UTF8
                    };
                    using (var proc = Process.Start(psi))
                    {
                        bool cancelledOnStart = false;
                        lock (_texGenProcLock)
                        {
                            if (ct.IsCancellationRequested)
                            {
                                cancelledOnStart = true;
                            }
                            else
                            {
                                _texGenProcess = proc;
                            }
                        }
                        if (cancelledOnStart)
                        {
                            try { if (!proc.HasExited) proc.Kill(); } catch { }
                            ct.ThrowIfCancellationRequested();
                        }
                        proc.ErrorDataReceived += (s, ev) =>
                        {
                            if (!string.IsNullOrEmpty(ev.Data) && ev.Data.StartsWith("ERROR:", StringComparison.OrdinalIgnoreCase))
                                lastErr = ev.Data;
                        };
                        proc.BeginErrorReadLine();
                        string line;
                        while ((line = proc.StandardOutput.ReadLine()) != null)
                        {
                            if (line.StartsWith("PROGRESS ", StringComparison.Ordinal))
                            {
                                string[] parts = line.Split(new[] { ' ' }, 5);
                                long cur, tot;
                                if (parts.Length >= 5 && long.TryParse(parts[1], out cur) && long.TryParse(parts[2], out tot) && tot > 0)
                                {
                                    int pct = (int)Math.Min(100, (cur * 100L) / tot);
                                    string detail = string.Format("{0}/{1} ({2})  \u00B7  {3}", cur, tot, parts[3], parts[4]);
                                    SafeDispatch(new Action(() =>
                                    {
                                        if (_texGenProgressBar != null)
                                        {
                                            _texGenProgressBar.IsIndeterminate = false;
                                            _texGenProgressBar.Value = pct;
                                        }
                                        if (_texGenProgressDetail != null) _texGenProgressDetail.Text = detail;
                                    }));
                                }
                            }
                        }
                        proc.WaitForExit();
                        exitCode = proc.ExitCode;
                        lock (_texGenProcLock) _texGenProcess = null;
                    }
                    if (ct.IsCancellationRequested || exitCode == 130) cancelled = true;
                }
                catch (OperationCanceledException)
                {
                    cancelled = true;
                    lock (_texGenProcLock) _texGenProcess = null;
                }
                catch (Exception ex)
                {
                    if (ct.IsCancellationRequested) cancelled = true;
                    else lastErr = ex.Message;
                    lock (_texGenProcLock) _texGenProcess = null;
                }
                finally
                {
                    _texGenBusy = false;
                    _texGenPaused = false;
                    var doneCts = Interlocked.Exchange(ref _texGenCts, null);
                    if (doneCts != null) { try { doneCts.Dispose(); } catch { } }
                    _texGenDoneEvent.Set();
                }

                SafeDispatch(new Action(() =>
                {
                    SetTexGenControlsEnabled(true);
                    if (_texGenProgressPanel != null) _texGenProgressPanel.Visibility = Visibility.Collapsed;
                    if (cancelled)
                    {
                        UpdateTexGenStatus(LauncherI18n.Tr("Generation cancelled (progress saved — click Generate to resume)."));
                    }
                    else if (exitCode == 0)
                    {
                        UpdateTexGenStatus();
                        UpdateOptionAvailability();
                        if (MessageBox.Show(_window,
                            LauncherI18n.Tr("HD texture pack generated successfully! Enable HD textures now?"),
                            "Project Geo-Fortress", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                        {
                            if (_optionControls.ContainsKey("PS2X_HD_WORLD_PACK")) _optionControls["PS2X_HD_WORLD_PACK"].SelectedIndex = 1;
                            if (includeHud && _optionControls.ContainsKey("PS2X_HD_HUD_PACK")) _optionControls["PS2X_HD_HUD_PACK"].SelectedIndex = 1;
                            UpdateOptionAvailability();
                            UpdateSaveButtonDirtyState();
                        }
                    }
                    else
                    {
                        UpdateTexGenStatus(!string.IsNullOrEmpty(lastErr)
                            ? lastErr
                            : string.Format(LauncherI18n.Tr("Generation failed (exit code {0})."), exitCode));
                    }
                }));
            });
            th.IsBackground = true;
            th.Start();
        }

        private void SelectSettingsTab(int tab)
        {
            var buttons = new[] { _tabGeneral, _tabDisplay, _tabGraphics, _tabRtUpscaling, _tabAudio, _tabControls, _tabData };
            UIElement[] views = new UIElement[] { _generalTabView, _displayTabView, _graphicsTabView, _rtUpscalingTabView, _audioTabView, _controlsTabView, _dataTabView };
            string[] titles = new[] { "General", "Display", "Graphics", "Ray Tracing", "Audio", "Controls", "Data & Saves" };
            tab = Math.Max(0, Math.Min(buttons.Length - 1, tab));
            _currentSettingsTab = tab;
            for (int i = 0; i < buttons.Length; i++)
            {
                bool active = i == tab;
                if (views[i] != null) views[i].Visibility = active ? Visibility.Visible : Visibility.Collapsed;
                if (buttons[i] != null)
                {
                    buttons[i].Tag = active ? "active" : null;
                    if (_isDarkTheme)
                    {
                        buttons[i].Background = active ? BrushFromHex("#FAF6EE") : Brushes.Transparent;
                        buttons[i].Foreground = BrushFromHex(active ? "#121822" : "#A6B2C3");
                    }
                    else
                    {
                        buttons[i].Background = active ? BrushFromHex("#1D2F45") : Brushes.Transparent;
                        buttons[i].Foreground = BrushFromHex(active ? "#FAF7F0" : "#3D4959");
                    }
                }
            }
            if (_settingsHeaderTitle != null && tab >= 0 && tab < titles.Length)
                _settingsHeaderTitle.Text = LauncherI18n.Tr(titles[tab]);
        }

        private bool IsAnyModalOpen()
        {
            return (_settingsPanel != null && _settingsPanel.Visibility == Visibility.Visible) ||
                   (_compatPanel != null && _compatPanel.Visibility == Visibility.Visible) ||
                   (_installSourcePanel != null && _installSourcePanel.Visibility == Visibility.Visible) ||
                   (_importSavePanel != null && _importSavePanel.Visibility == Visibility.Visible) ||
                   (_bindingCapturePanel != null && _bindingCapturePanel.Visibility == Visibility.Visible) ||
                   (_busyPanel != null && _busyPanel.Visibility == Visibility.Visible) ||
                   (_crashPanel != null && _crashPanel.Visibility == Visibility.Visible);
        }

        private void UpdateModalFocusState(UIElement openedModal = null, UIElement preferredFocus = null)
        {
            bool anyOpen = IsAnyModalOpen();
            if (anyOpen)
            {
                if (_preModalFocus == null)
                    _preModalFocus = Keyboard.FocusedElement;
                if (_homeCenterStage != null) _homeCenterStage.IsEnabled = false;
                if (_homeBottomBar != null) _homeBottomBar.IsEnabled = false;
                if (_regionSwitchBtn != null) _regionSwitchBtn.IsEnabled = false;
                if (_homeThemeBtn != null) _homeThemeBtn.IsEnabled = false;
                if (_homeLangCombo != null) _homeLangCombo.IsEnabled = false;

                UIElement targetModal = openedModal;
                if (targetModal == null)
                {
                    if (_bindingCapturePanel != null && _bindingCapturePanel.Visibility == Visibility.Visible) targetModal = _bindingCapturePanel;
                    else if (_crashPanel != null && _crashPanel.Visibility == Visibility.Visible) targetModal = _crashPanel;
                    else if (_busyPanel != null && _busyPanel.Visibility == Visibility.Visible) targetModal = _busyPanel;
                    else if (_importSavePanel != null && _importSavePanel.Visibility == Visibility.Visible) targetModal = _importSavePanel;
                    else if (_installSourcePanel != null && _installSourcePanel.Visibility == Visibility.Visible) targetModal = _installSourcePanel;
                    else if (_compatPanel != null && _compatPanel.Visibility == Visibility.Visible) targetModal = _compatPanel;
                    else if (_settingsPanel != null && _settingsPanel.Visibility == Visibility.Visible) targetModal = _settingsPanel;
                }
                if (targetModal != null && _window != null)
                {
                    _window.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                    {
                        if (targetModal.Visibility != Visibility.Visible) return;
                        if (preferredFocus != null && preferredFocus.Focusable && preferredFocus.IsEnabled && preferredFocus.IsVisible)
                        {
                            Keyboard.Focus(preferredFocus);
                        }
                        else if (!targetModal.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)))
                        {
                            Keyboard.Focus(_window);
                        }
                    }));
                }
            }
            else
            {
                if (_homeCenterStage != null) _homeCenterStage.IsEnabled = true;
                if (_homeBottomBar != null) _homeBottomBar.IsEnabled = true;
                if (_homeThemeBtn != null) _homeThemeBtn.IsEnabled = true;
                if (_homeLangCombo != null) _homeLangCombo.IsEnabled = true;
                UpdateReadyStatus();
                IInputElement restore = _preModalFocus;
                _preModalFocus = null;
                if (_window != null)
                {
                    _window.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                    {
                        if (IsAnyModalOpen()) return;
                        var ui = restore as UIElement;
                        if (ui != null && ui.Focusable && ui.IsEnabled && ui.IsVisible)
                            Keyboard.Focus(ui);
                        else if (_play != null && _play.IsEnabled && _play.IsVisible)
                            Keyboard.Focus(_play);
                    }));
                }
            }
        }

        private void OpenSettingsModal(int initialTab)
        {
            EndBindingCapture();
            _pendingResetDefaults = false;
            _pendingResetFull = false;
            HideSettingsNotice();
            SyncFromRunnerIni();
            _editingControls = _controlsConfig != null ? _controlsConfig.Clone() : ControlsConfig.MakePreset("classic");
            _controlsDirty = false;
            ResetEditIntentFromSaved();
            _syncingLangCombo = true;
            _syncingThemeCombo = true;
            try
            {
                UpdateOptionAvailability();
            }
            finally
            {
                _syncingLangCombo = false;
                _syncingThemeCombo = false;
            }
            SyncGpuComboSelection();
            SyncRegionCombo();
            var initRegItem = _regionCombo != null ? (_regionCombo.SelectedItem as ComboBoxItem) : null;
            _regionAtSettingsOpen = (initRegItem != null && initRegItem.IsEnabled) ? (Convert.ToString(initRegItem.Tag) ?? "") : "";
            RefreshControlsUi();
            UpdateDynamicHotkeysUi();
            UpdateUpscalerStatus();
            ProbeWorldCacheStatusAsync();
            if (!_gpuProbeDone) ProbeAvailableGpusAsync();
            _hidePlaying.IsChecked = _hideWhilePlaying;
            UpdateHidePlayingStateLabel();
            _debugEnvBox.Text = _debugEnvText ?? "";
            SelectSettingsTab(initialTab);
            _settingsSessionOpen = true;
            UpdateSaveButtonDirtyState();
            _settingsPanel.Visibility = Visibility.Visible;
            var tabButtons = new[] { _tabGeneral, _tabDisplay, _tabGraphics, _tabRtUpscaling, _tabAudio, _tabControls, _tabData };
            UIElement initialFocus = (_currentSettingsTab >= 0 && _currentSettingsTab < tabButtons.Length) ? (UIElement)tabButtons[_currentSettingsTab] : _saveSettings;
            UpdateModalFocusState(_settingsPanel, initialFocus);
        }

        private bool HasUnsavedSettingsChanges()
        {
            if (!_settingsSessionOpen) return false;
            if (_pendingResetDefaults) return true;
            foreach (var spec in OptionSpecs)
            {
                if (!ShowHdPackUi && IsHdPackKey(spec.Key)) continue;
                string cur = GetIntentValue(spec.Key, spec.Default);
                string saved = _settings.ContainsKey(spec.Key) ? _settings[spec.Key] : spec.Default;
                if (!string.Equals(cur, saved, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            if (_gpuCombo != null && _gpuCombo.SelectedIndex >= 0 && _gpuCombo.SelectedIndex < _gpuValues.Count)
            {
                string pickedGpu = _gpuValues[_gpuCombo.SelectedIndex];
                if (!string.Equals(pickedGpu, string.IsNullOrWhiteSpace(_selectedGpu) ? "auto" : _selectedGpu.Trim(), StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            if (_regionCombo != null)
            {
                var rItem = _regionCombo.SelectedItem as ComboBoxItem;
                string curReg = (rItem != null && rItem.IsEnabled) ? (Convert.ToString(rItem.Tag) ?? "") : "";
                if (!string.Equals(curReg, _regionAtSettingsOpen ?? "", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            if (_hidePlaying != null && (_hidePlaying.IsChecked == true) != _hideWhilePlaying)
                return true;
            if (_debugEnvBox != null && !string.Equals(_debugEnvBox.Text ?? "", _debugEnvText ?? "", StringComparison.Ordinal))
                return true;
            if (_controlsDirty) return true;
            if (_editingControls != null && _controlsConfig != null && !_editingControls.ContentEquals(_controlsConfig))
                return true;
            return false;
        }

        private void UpdateSaveButtonDirtyState()
        {
            if (_saveSettings == null) return;
            string label = LauncherI18n.Tr("Save");
            _saveSettings.Content = HasUnsavedSettingsChanges() ? (label + " *") : label;
        }

        private bool CommitAndCloseSettings()
        {
            try
            {
                EndBindingCapture();
                bool resetFull = _pendingResetFull;
                _pendingResetDefaults = false;
                _pendingResetFull = false;
                _geoBackup.Clear();
                foreach (var spec in OptionSpecs)
                {
                    if (!ShowHdPackUi && IsHdPackKey(spec.Key)) continue;
                    _settings[spec.Key] = GetIntentValue(spec.Key, spec.Default);
                }
                if (_gpuCombo != null && _gpuCombo.SelectedIndex >= 0 && _gpuCombo.SelectedIndex < _gpuValues.Count)
                    _selectedGpu = _gpuValues[_gpuCombo.SelectedIndex];
                if (_regionCombo != null)
                {
                    var rItem = _regionCombo.SelectedItem as ComboBoxItem;
                    string rTag = rItem != null && rItem.IsEnabled ? Convert.ToString(rItem.Tag) : null;
                    if (rTag == "us" || rTag == "jp")
                        _selectedRegion = rTag;
                }
                _hideWhilePlaying = _hidePlaying.IsChecked == true;
                _debugEnvText = _debugEnvBox.Text ?? "";
                LauncherI18n.SetLangSetting(_settings["PS2X_LANG"]);
                bool saveControls = _controlsDirty;
                if (resetFull && !saveControls)
                {
                    _controlsConfig = ControlsConfig.MakePreset("classic");
                    DeleteControlsFilesForReset();
                }
                else if (saveControls && _editingControls != null)
                {
                    _controlsConfig = _editingControls.Clone();
                    WriteControlsFile(_controlsConfig);
                    _controlsDirty = false;
                }
                SavePreferences(resetFull, saveControls);
                // Clear stale Home preset Undo toast/snapshot when Settings modal commits changes (M-P2-06).
                _homePresetUndoSnapshot = null;
                _homePresetUndoGeoBackup = null;
                if (_homePresetToastTimer != null) _homePresetToastTimer.Stop();
                if (_homePresetToast != null) _homePresetToast.Visibility = Visibility.Collapsed;
                HideSettingsNotice();
                _settingsSessionOpen = false;
                _settingsPanel.Visibility = Visibility.Collapsed;
                ApplyLocalization();
                ApplyTheme();
                UpdateDynamicHotkeysUi();
                UpdateModalFocusState();
                return true;
            }
            catch (Exception ex)
            {
                ShowError(ex.Message);
                return false;
            }
        }

        private bool ConfirmLeaveSettings()
        {
            if (!_settingsSessionOpen) return true;
            if (!HasUnsavedSettingsChanges())
            {
                RevertUnsavedSettingsChanges();
                return true;
            }
            var res = MessageBox.Show(
                _window,
                LauncherI18n.Tr("You have unsaved settings changes.\r\n\r\nYes — Save changes\r\nNo — Discard changes\r\nCancel — Keep editing"),
                LauncherI18n.Tr("Unsaved Changes — Project Geo-Fortress"),
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Warning);
            if (res == MessageBoxResult.Yes)
                return CommitAndCloseSettings();
            if (res == MessageBoxResult.No)
            {
                RevertUnsavedSettingsChanges();
                return true;
            }
            return false;
        }

        private void RevertUnsavedSettingsChanges()
        {
            EndBindingCapture();
            if (!_settingsSessionOpen && (_settingsPanel == null || _settingsPanel.Visibility != Visibility.Visible))
                return;
            _settingsSessionOpen = false;
            _pendingResetDefaults = false;
            _pendingResetFull = false;
            HideSettingsNotice();
            _controlsDirty = false;
            _editingControls = _controlsConfig != null ? _controlsConfig.Clone() : ControlsConfig.MakePreset("classic");
            ResetEditIntentFromSaved();
            _syncingLangCombo = true;
            _syncingThemeCombo = true;
            try
            {
                int savedLangIdx = Array.IndexOf(LauncherI18n.LangCodes, _settings["PS2X_LANG"]);
                if (_homeLangCombo != null) _homeLangCombo.SelectedIndex = savedLangIdx >= 0 ? savedLangIdx : 0;
                if (_hidePlaying != null) _hidePlaying.IsChecked = _hideWhilePlaying;
                if (_debugEnvBox != null) _debugEnvBox.Text = _debugEnvText ?? "";
                UpdateOptionAvailability();
            }
            finally
            {
                _syncingLangCombo = false;
                _syncingThemeCombo = false;
            }
            LauncherI18n.SetLangSetting(_settings["PS2X_LANG"]);
            // Always invalidate any in-flight preview GPU probe started during the cancelled Settings session.
            Interlocked.Increment(ref _gpuProbeGeneration);
            SyncGpuComboSelection();
            if (!string.Equals(_lastProbedGpu, _selectedGpu, StringComparison.OrdinalIgnoreCase))
                ProbeAvailableGpusAsync(_selectedGpu);
            if (_settingsPanel != null) _settingsPanel.Visibility = Visibility.Collapsed;
            SyncRegionCombo();
            ApplyLocalization();
            ApplyTheme();
            UpdateOptionAvailability();
            UpdateDynamicHotkeysUi();
            UpdateModalFocusState();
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
            var targets = new List<FileInfo>();
            if (Directory.Exists(cacheDir))
            {
                foreach (var fi in new DirectoryInfo(cacheDir).GetFiles("*", SearchOption.AllDirectories))
                {
                    if (string.Equals(fi.Name, CacheSchemaMarkerName, StringComparison.OrdinalIgnoreCase)) continue;
                    if (IsProtectedWorldCacheFileName(fi.Name)) continue;
                    targets.Add(fi);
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
                            targets.Add(fi);
                    }
                }
            }
            if (targets.Count == 0)
            {
                MessageBox.Show(_window, LauncherI18n.Tr("Shader cache is already empty."), "Project Geo-Fortress", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (MessageBox.Show(_window, LauncherI18n.Tr("Clear the compiled Vulkan pipeline & shader cache?\r\nIt will rebuild automatically on the next launch."), LauncherI18n.Tr("Clear Shader Cache"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            try
            {
                long freed = 0;
                foreach (var fi in targets)
                {
                    if (IsProtectedWorldCacheFileName(fi.Name)) continue;
                    long len = 0;
                    try { len = fi.Length; } catch { }
                    try { fi.Delete(); freed += len; } catch { }
                }
                MessageBox.Show(_window, string.Format(System.Globalization.CultureInfo.InvariantCulture, LauncherI18n.Tr("Shader cache cleared ({0:0.0} MB freed)."), freed / (1024.0 * 1024.0)), "Project Geo-Fortress", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex) { ShowError(ex.Message); }
        }

        private string GetConfigDir()
        {
            if (!string.IsNullOrEmpty(_recompDataDir)) return _recompDataDir;
            return System.IO.Path.GetDirectoryName(_settingsJsonPath) ?? _dataDir;
        }

        private void OpenConfigFolder()
        {
            try
            {
                string dir = GetConfigDir();
                Directory.CreateDirectory(dir);
                Process.Start(new ProcessStartInfo("explorer.exe", QuoteWindowsArg(dir)) { UseShellExecute = true });
            }
            catch (Exception ex) { ShowError(ex.Message); }
        }

        private void BackupSavesZip()
        {
            try
            {
                string root = GetSaveCardRoot();
                string[] subDirs = new[] { "mc0", "mc1", "states" };
                var filesToPack = new List<Tuple<string, string>>();
                foreach (string sub in subDirs)
                {
                    string fullSub = System.IO.Path.Combine(root, sub);
                    if (!Directory.Exists(fullSub)) continue;
                    foreach (string f in Directory.GetFiles(fullSub, "*", SearchOption.AllDirectories))
                    {
                        string rel = sub + "/" + f.Substring(fullSub.Length).TrimStart('\\', '/').Replace('\\', '/');
                        filesToPack.Add(Tuple.Create(f, rel));
                    }
                }
                if (filesToPack.Count == 0)
                {
                    MessageBox.Show(_window, LauncherI18n.Tr("No saves or savestates were found to back up."), "Project Geo-Fortress", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                var dlg = new Microsoft.Win32.SaveFileDialog
                {
                    Title = LauncherI18n.Tr("Backup Saves (.zip)"),
                    Filter = "ZIP Archive (*.zip)|*.zip",
                    FileName = "GeoFortress_Saves_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".zip"
                };
                if (dlg.ShowDialog(_window) != true) return;
                string tmpZip = dlg.FileName + ".tmp_" + Process.GetCurrentProcess().Id + "_" + Guid.NewGuid().ToString("N");
                try
                {
                    using (var za = ZipFile.Open(tmpZip, ZipArchiveMode.Create))
                    {
                        foreach (var pair in filesToPack)
                            za.CreateEntryFromFile(pair.Item1, pair.Item2, CompressionLevel.Optimal);
                    }
                    ReplaceFile(tmpZip, dlg.FileName);
                }
                finally
                {
                    try { if (File.Exists(tmpZip)) File.Delete(tmpZip); } catch { }
                }
                MessageBox.Show(
                    _window,
                    string.Format(LauncherI18n.Tr("Backed up {0} file(s) to:\r\n{1}"), filesToPack.Count, dlg.FileName),
                    "Project Geo-Fortress",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex) { ShowError(ex.Message); }
        }

        private string GetSelectedImportTargetSlot()
        {
            if (_importTargetCombo != null)
            {
                var item = _importTargetCombo.SelectedItem as ComboBoxItem;
                string tag = item != null ? Convert.ToString(item.Tag) : null;
                if (string.Equals(tag, "mc1", StringComparison.OrdinalIgnoreCase)) return "mc1";
            }
            return "mc0";
        }

        private void ImportPs2SavesFromPath(string sourcePath, string targetSlot = null)
        {
            _importSavePanel.Visibility = Visibility.Collapsed;
            RevertUnsavedSettingsChanges();
            UpdateModalFocusState();
            if (Process.GetProcessesByName("ps2EntryRunner").Length > 0 || Process.GetProcessesByName("ps2EntryRunner_jp").Length > 0)
            {
                ShowError(LauncherI18n.Tr("Close the game before importing save data."));
                return;
            }
            try
            {
                var found = Ps2SaveImporter.InspectSource(sourcePath);
                if (found == null || found.Count == 0)
                {
                    MessageBox.Show(_window, LauncherI18n.Tr("No Shining Force EXA (SLUS-21567 / SLPM-66646) saves were found in the selected source."), LauncherI18n.Tr("Import PS2 / PCSX2 Saves"), MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                string slot = string.Equals(targetSlot, "mc1", StringComparison.OrdinalIgnoreCase) ? "mc1" : "mc0";
                string targetMcDir = System.IO.Path.Combine(GetSaveCardRoot(), slot);
                var conflicts = new List<string>();
                foreach (string name in found)
                {
                    if (Directory.Exists(System.IO.Path.Combine(targetMcDir, name))) conflicts.Add(name);
                }
                if (conflicts.Count > 0)
                {
                    conflicts.Sort(StringComparer.OrdinalIgnoreCase);
                    string conflictMsg = string.Format(
                        LauncherI18n.Tr("The following save(s) already exist in your memory card and will be replaced (an automatic backup will be created first):\r\n\r\n{0}\r\n\r\nContinue with import?"),
                        string.Join(", ", conflicts.ToArray()));
                    if (MessageBox.Show(_window, conflictMsg, LauncherI18n.Tr("Overwrite Existing Saves?"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                        return;
                }
                var res = Ps2SaveImporter.Import(sourcePath, targetMcDir, true);
                string msg = string.Format(
                    LauncherI18n.Tr("Imported {0} save(s) into:\r\n{1}\r\n\r\n{2}"),
                    res.ImportedSaves.Count, res.TargetDirectory, "  - " + string.Join("\r\n  - ", res.ImportedSaves.ToArray()));
                if (!string.IsNullOrEmpty(res.BackupDirectory))
                    msg += "\r\n\r\n" + string.Format(LauncherI18n.Tr("Previous saves were backed up to:\r\n{0}"), res.BackupDirectory);
                MessageBox.Show(_window, msg, LauncherI18n.Tr("Import Complete — Project Geo-Fortress"), MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex) { ShowError(ex.Message); }
        }

        private static bool TryResolveCueFromLines(string[] lines, string cueDir, string cueDirPrefix, out string resolvedPath, out string missingRef)
        {
            resolvedPath = null;
            missingRef = null;
            var rxQuoted = new Regex(@"^\s*FILE\s+""([^""]+)""\s+\S+", RegexOptions.IgnoreCase);
            var rxBare = new Regex(@"^\s*FILE\s+(\S+)\s+\S+", RegexOptions.IgnoreCase);
            foreach (string line in lines)
            {
                var m = rxQuoted.Match(line);
                if (!m.Success) m = rxBare.Match(line);
                if (m.Success)
                {
                    string fileRef = m.Groups[1].Value;
                    string candidate = System.IO.Path.GetFullPath(
                        System.IO.Path.IsPathRooted(fileRef) ? fileRef : System.IO.Path.Combine(cueDir, fileRef));
                    if (!candidate.StartsWith(cueDirPrefix, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("CUE sheet references a file outside its folder: " + fileRef);
                    if (File.Exists(candidate))
                    {
                        resolvedPath = candidate;
                        return true;
                    }
                    missingRef = fileRef;
                    return false;
                }
            }
            return false;
        }

        private static string ResolveCueImage(string cuePath)
        {
            var cueFi = new FileInfo(cuePath);
            if (!cueFi.Exists) throw new FileNotFoundException("CUE sheet was not found.", cuePath);
            if (cueFi.Length > 1024L * 1024L)
                throw new InvalidDataException("The selected CUE sheet is unexpectedly large (> 1 MB).");
            string cueDir = System.IO.Path.GetFullPath(System.IO.Path.GetDirectoryName(cuePath));
            string cueDirPrefix = cueDir.EndsWith(System.IO.Path.DirectorySeparatorChar.ToString())
                ? cueDir
                : (cueDir + System.IO.Path.DirectorySeparatorChar);

            string resolved, missingRef;
            if (TryResolveCueFromLines(File.ReadAllLines(cuePath, Encoding.UTF8), cueDir, cueDirPrefix, out resolved, out missingRef))
                return resolved;

            string fallbackResolved, fallbackMissing;
            if (TryResolveCueFromLines(File.ReadAllLines(cuePath, Encoding.Default), cueDir, cueDirPrefix, out fallbackResolved, out fallbackMissing))
                return fallbackResolved;

            string reportRef = !string.IsNullOrEmpty(missingRef) ? missingRef : fallbackMissing;
            if (!string.IsNullOrEmpty(reportRef))
                throw new FileNotFoundException("CUE references missing image file: " + reportRef);
            throw new InvalidDataException("The selected CUE sheet does not reference a disc image file.");
        }

        private void SyncRegionCombo(bool preserveSelection = false)
        {
            if (_regionCombo == null) return;
            bool hasUs = IsRegionInstalled(false);
            bool hasJp = IsRegionInstalled(true);
            bool activeJp = ResolveActiveIsJp();
            string notInst = " (" + LauncherI18n.Tr("not installed") + ")";
            int prevIdx = preserveSelection ? _regionCombo.SelectedIndex : -1;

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
            if (preserveSelection && (prevIdx == 0 || prevIdx == 1))
                _regionCombo.SelectedIndex = prevIdx;
            else
                _regionCombo.SelectedIndex = activeJp ? 1 : 0;
            _regionCombo.IsEnabled = hasUs || hasJp;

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

        internal static void EnsureChdDiskSpace(long chdBytes, string tempBaseDir, string targetDir)
        {
            const long margin = 134217728L;
            if (chdBytes > (long.MaxValue - margin) / 2L)
                throw new IOException("Not enough free disk space for CHD decompression and game data.");
            string tempRoot = System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(tempBaseDir));
            string targetRoot = System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(targetDir));
            bool tempIsLocal = !string.IsNullOrEmpty(tempRoot) && !tempRoot.StartsWith(@"\\", StringComparison.Ordinal);
            bool targetIsLocal = !string.IsNullOrEmpty(targetRoot) && !targetRoot.StartsWith(@"\\", StringComparison.Ordinal);

            if (tempIsLocal && targetIsLocal && string.Equals(tempRoot, targetRoot, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var drive = new DriveInfo(tempRoot);
                    if (drive.AvailableFreeSpace < (chdBytes * 2L + margin))
                        throw new IOException("Not enough free disk space for CHD decompression and game data.");
                }
                catch (ArgumentException) { }
                return;
            }
            if (tempIsLocal)
            {
                try
                {
                    if (new DriveInfo(tempRoot).AvailableFreeSpace < (chdBytes + margin))
                        throw new IOException("Not enough free disk space in the temporary folder for CHD decompression.");
                }
                catch (ArgumentException) { }
            }
            if (targetIsLocal)
            {
                try
                {
                    if (new DriveInfo(targetRoot).AvailableFreeSpace < (chdBytes + margin))
                        throw new IOException("Not enough free disk space on the game drive for extracted disc data.");
                }
                catch (ArgumentException) { }
            }
        }

        private static void SwapStagingIntoTarget(string stageDir, string targetDir)
        {
            string parent = System.IO.Path.GetDirectoryName(targetDir);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            string backupDir = null;
            if (Directory.Exists(targetDir))
            {
                backupDir = targetDir + ".replace-bak-" + Guid.NewGuid().ToString("N");
                Directory.Move(targetDir, backupDir);
            }
            try
            {
                Directory.Move(stageDir, targetDir);
            }
            catch
            {
                if (backupDir != null && Directory.Exists(backupDir))
                {
                    try
                    {
                        if (Directory.Exists(targetDir)) Directory.Delete(targetDir, true);
                        Directory.Move(backupDir, targetDir);
                    }
                    catch { }
                }
                throw;
            }
            if (backupDir != null && Directory.Exists(backupDir))
            {
                try { Directory.Delete(backupDir, true); } catch { }
            }
        }

        private void StartInstallFromPath(string sourcePath)
        {
            if (_busy) return;
            if (Process.GetProcessesByName("ps2EntryRunner").Length > 0 || Process.GetProcessesByName("ps2EntryRunner_jp").Length > 0)
            {
                ShowError(LauncherI18n.Tr("Close the game before installing or replacing disc data."));
                return;
            }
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

            RevertUnsavedSettingsChanges();
            _settingsPanel.Visibility = Visibility.Collapsed;
            _installSourcePanel.Visibility = Visibility.Collapsed;
            if (_crashPanel != null) _crashPanel.Visibility = Visibility.Collapsed;
            _busy = true;
            _installDoneEvent.Reset();
            _installCts = new CancellationTokenSource();
            var installCt = _installCts.Token;
            _play.IsEnabled = false;
            _settingsBtn.IsEnabled = false;
            _busyPanel.Visibility = Visibility.Visible;
            if (_cancelInstallBtn != null) { _cancelInstallBtn.IsEnabled = true; _cancelInstallBtn.Visibility = Visibility.Visible; }
            UpdateModalFocusState(_busyPanel, _cancelInstallBtn);
            _sessionText.Text = LauncherI18n.Tr("Checking your game files...");
            _progressHint.Text = LauncherI18n.Tr("Installing data from your game backup. Source files will not be modified.");
            _installProgress.Visibility = Visibility.Visible;
            _installProgress.IsIndeterminate = true;
            _installProgress.Value = 0;
            _statusDot.Fill = BrushFromHex("#B57B28");
            _statusText.Text = LauncherI18n.Tr("Checking your game files...");

            string statusFile = System.IO.Path.Combine(_dataDir, "install_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".json");
            _activeInstallStatusFile = statusFile;

            ThreadPool.QueueUserWorkItem(_ =>
            {
                string tempChdDir = null;
                string stageDir = null;
                string targetDir = null;
                string installedRegion = null;
                bool cancelled = false;
                string errorMessage = null;
                string successMessage = "Game data installed successfully.";
                try
                {
                    installCt.ThrowIfCancellationRequested();
                    string inputPath = System.IO.Path.GetFullPath(sourcePath);
                    int progressBase = 0;

                    if (Directory.Exists(inputPath))
                    {
                        installedRegion = ExaDiscInstaller.DetectFolderRegion(inputPath);
                        if (installedRegion == null)
                            throw new InvalidDataException("Selected folder is missing SLUS_215.67 / SLPM_666.46 or SYSTEM.CNF. Shining Force EXA NTSC-U or NTSC-J is required.");
                        bool replace;
                        targetDir = ResolveInstallTargetDir(installedRegion, out replace);
                        stageDir = targetDir + ".install-stage-" + Guid.NewGuid().ToString("N");
                        ExaDiscInstaller.InstallFolder(inputPath, stageDir, statusFile, installCt, progressBase);
                        installCt.ThrowIfCancellationRequested();
                        SwapStagingIntoTarget(stageDir, targetDir);
                        stageDir = null;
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

                        bool wasChd = isChd || string.Equals(System.IO.Path.GetExtension(inputPath), ".chd", StringComparison.OrdinalIgnoreCase);
                        if (wasChd)
                        {
                            if (!isChd) throw new InvalidDataException("This file is not a valid CHD backup.");
                            string decoder = System.IO.Path.Combine(_launcherDir, "tools", "GeoChdTool.exe");
                            if (!File.Exists(decoder)) throw new FileNotFoundException("The bundled CHD decoder is missing. Extract the complete release folder.");

                            ExaLauncherStatus.WriteInstall(statusFile, "installing", "Checking CHD backup...", 0);
                            long chdBytes = QueryChdSize(decoder, inputPath, installCt);
                            installCt.ThrowIfCancellationRequested();

                            string scratchBase = System.IO.Path.GetTempPath();
                            if (string.IsNullOrWhiteSpace(scratchBase) || !Directory.Exists(scratchBase))
                                scratchBase = System.IO.Path.GetDirectoryName(GetGameDataDir()) ?? _root;
                            Directory.CreateDirectory(scratchBase);
                            EnsureChdDiskSpace(chdBytes, scratchBase, GetGameDataDir());

                            tempChdDir = System.IO.Path.Combine(scratchBase, ".sfexa-chd-" + Guid.NewGuid().ToString("N"));
                            Directory.CreateDirectory(tempChdDir);
                            string decodedPath = System.IO.Path.Combine(tempChdDir, "decoded.disc");

                            DecompressChd(decoder, inputPath, decodedPath, statusFile, installCt);
                            installCt.ThrowIfCancellationRequested();
                            inputPath = decodedPath;
                            progressBase = 35;
                        }

                        installedRegion = ExaDiscInstaller.DetectDiscRegion(inputPath);
                        if (installedRegion == null)
                            throw new InvalidDataException("Wrong game or region. Shining Force EXA NTSC-U (SLUS-21567) or NTSC-J (SLPM-66646) is required.");

                        bool replace;
                        targetDir = ResolveInstallTargetDir(installedRegion, out replace);
                        if (wasChd && replace && Directory.Exists(targetDir))
                        {
                            string rLabel = installedRegion == "jp" ? "NTSC-J (SLPM-66646)" : "NTSC-U (SLUS-21567)";
                            string prompt = string.Format(LauncherI18n.Tr("{0} is already installed.\n\nReplace its game disc files with the selected copy? Your saves and settings will be kept."), rLabel);
                            bool confirmed = SafeDispatchInvoke(() =>
                                MessageBox.Show(_window, prompt, "Project Geo-Fortress", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes,
                                false);
                            if (!confirmed)
                            {
                                cancelled = true;
                                return;
                            }
                        }

                        stageDir = targetDir + ".install-stage-" + Guid.NewGuid().ToString("N");
                        ExaDiscInstaller.Install(inputPath, stageDir, statusFile, installCt, progressBase);
                        installCt.ThrowIfCancellationRequested();
                        SwapStagingIntoTarget(stageDir, targetDir);
                        stageDir = null;
                    }

                    if (installedRegion == "us" || installedRegion == "jp")
                        successMessage = string.Format(LauncherI18n.Tr("{0} installed successfully."), installedRegion == "jp" ? "NTSC-J (SLPM-66646)" : "NTSC-U (SLUS-21567)");
                }
                catch (OperationCanceledException)
                {
                    cancelled = true;
                }
                catch (Exception ex)
                {
                    if (installCt.IsCancellationRequested)
                    {
                        cancelled = true;
                    }
                    else
                    {
                        errorMessage = ex.GetBaseException().Message;
                        try { ExaLauncherStatus.WriteInstall(statusFile, "error", errorMessage, 0); } catch { }
                    }
                }
                finally
                {
                    if (stageDir != null && Directory.Exists(stageDir))
                    {
                        try { Directory.Delete(stageDir, true); } catch { }
                    }
                    if (tempChdDir != null && Directory.Exists(tempChdDir))
                    {
                        try { Directory.Delete(tempChdDir, true); } catch { }
                    }
                    _installDoneEvent.Set();
                }

                SafeDispatch(new Action(() =>
                {
                    _activeInstallStatusFile = null;
                    var oldCts = _installCts;
                    _installCts = null;
                    if (oldCts != null) { try { oldCts.Dispose(); } catch { } }
                    _busy = false;
                    _busyPanel.Visibility = Visibility.Collapsed;
                    if (_cancelInstallBtn != null) _cancelInstallBtn.Visibility = Visibility.Collapsed;
                    _installProgress.Visibility = Visibility.Collapsed;
                    _play.IsEnabled = true;
                    _settingsBtn.IsEnabled = true;
                    UpdateModalFocusState();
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
                        _statusText.Text = LauncherI18n.Tr("Installation failed");
                        ShowError(errorMessage);
                    }
                    else
                    {
                        MessageBox.Show(_window, successMessage, "Project Geo-Fortress", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }));
            });
        }

        private static long QueryChdSize(string decoder, string chdPath, CancellationToken ct = default(CancellationToken))
        {
            var psi = new ProcessStartInfo
            {
                FileName = decoder,
                Arguments = "--info " + QuoteWindowsArg(chdPath),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using (var proc = Process.Start(psi))
            using (ct.Register(() => { try { if (!proc.HasExited) proc.Kill(); } catch { } }))
            {
                try
                {
                    var errBuf = new StringBuilder();
                    proc.ErrorDataReceived += (s, e) => { if (e.Data != null) errBuf.AppendLine(e.Data); };
                    proc.BeginErrorReadLine();
                    string stdout = proc.StandardOutput.ReadToEnd();
                    proc.WaitForExit();
                    ct.ThrowIfCancellationRequested();
                    string stderr = errBuf.ToString();
                    if (proc.ExitCode != 0) throw new InvalidOperationException("CHD: " + (stdout + " " + stderr).Trim());
                    var m = Regex.Match(stdout, @"(?m)^BYTES=(\d+)\r?$");
                    if (!m.Success) throw new InvalidDataException("Cannot determine the CHD backup size.");
                    return long.Parse(m.Groups[1].Value);
                }
                finally
                {
                    try { if (!proc.HasExited) proc.Kill(); } catch { }
                    try { proc.WaitForExit(3000); } catch { }
                }
            }
        }

        private static void DecompressChd(string decoder, string chdPath, string decodedPath, string statusFile, CancellationToken ct = default(CancellationToken))
        {
            var psi = new ProcessStartInfo
            {
                FileName = decoder,
                Arguments = QuoteWindowsArg(chdPath) + " " + QuoteWindowsArg(decodedPath),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using (var proc = Process.Start(psi))
            using (ct.Register(() => { try { if (!proc.HasExited) proc.Kill(); } catch { } }))
            {
                try
                {
                    var errBuf = new StringBuilder();
                    proc.ErrorDataReceived += (s, e) => { if (e.Data != null) errBuf.AppendLine(e.Data); };
                    proc.BeginErrorReadLine();
                    int last = -1;
                    ExaLauncherStatus.WriteInstall(statusFile, "installing", "Decompressing CHD backup...", 0);
                    string line;
                    while ((line = proc.StandardOutput.ReadLine()) != null)
                    {
                        ct.ThrowIfCancellationRequested();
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
                    ct.ThrowIfCancellationRequested();
                    if (proc.ExitCode != 0) throw new InvalidOperationException("CHD: " + errBuf.ToString().Trim());
                }
                finally
                {
                    try { if (!proc.HasExited) proc.Kill(); } catch { }
                    try { proc.WaitForExit(3000); } catch { }
                }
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
            string url = string.IsNullOrEmpty(_latestRelease.Url) ? (_repoUrl + "/releases/latest") : _latestRelease.Url.Trim();
            if (!url.StartsWith("https://github.com/coasterpop/Project-GeoFortress", StringComparison.OrdinalIgnoreCase))
                url = _repoUrl + "/releases/latest";
            string body = _latestRelease.Notes ?? "";
            if (body.Length > 320) body = body.Substring(0, 320).Trim() + "...";
            string msg = string.Format(LauncherI18n.Tr("A new release of Project Geo-Fortress is available: {0}"), tag);
            if (!string.IsNullOrEmpty(_localVersion)) msg += string.Format(LauncherI18n.Tr(" (installed: {0})"), _localVersion);
            if (!string.IsNullOrEmpty(body)) msg += "\r\n\r\n" + body;
            msg += "\r\n\r\n" + LauncherI18n.Tr("Open the GitHub release page to download the update?");
            if (MessageBox.Show(_window, msg, LauncherI18n.Tr("Update Available — Project Geo-Fortress"), MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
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

                SafeDispatch(new Action(() =>
                {
                    _checkingUpdates = false;
                    _checkUpdatesLink.Inlines.Clear();
                    _checkUpdatesLink.Inlines.Add(LauncherI18n.Tr("Updates"));
                    if (!info.Ok)
                    {
                        if (manual)
                        {
                            if (info.Status == 404)
                                MessageBox.Show(_window, LauncherI18n.Tr("No published GitHub releases were found yet.") + "\r\n\r\n" + _repoUrl, "Project Geo-Fortress", MessageBoxButton.OK, MessageBoxImage.Information);
                            else
                                MessageBox.Show(_window, LauncherI18n.Tr("Could not reach GitHub to check for updates. Check your internet connection or visit:") + "\r\n" + _repoUrl + "/releases", "Project Geo-Fortress", MessageBoxButton.OK, MessageBoxImage.Warning);
                        }
                        return;
                    }
                    if (IsRemoteNewer(_localVersion, info.Tag))
                    {
                        _latestRelease = info;
                        _updateBanner.Visibility = Visibility.Visible;
                        _updateBanner.ApplyTemplate();
                        var tb = _updateBanner.Template.FindName("UpdateBannerText", _updateBanner) as TextBlock;
                        if (tb != null) tb.Text = string.Format(LauncherI18n.Tr("Update available: {0}  ·  Click to download"), info.Tag);
                        if (manual) ShowUpdatePrompt();
                    }
                    else if (manual)
                    {
                        string upToDateMsg = string.IsNullOrEmpty(_localVersion)
                            ? string.Format(LauncherI18n.Tr("You are up to date ({0})."), info.Tag)
                            : string.Format(LauncherI18n.Tr("You are up to date.\r\n\r\nInstalled: {0}\r\nLatest release: {1}"), _localVersion, info.Tag);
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
                            _progressHint.Text = string.Format(LauncherI18n.Tr("Installing your disc data: {0}%"), pct);
                            _statusDot.Fill = BrushFromHex("#B57B28");
                            _statusText.Text = string.Format(LauncherI18n.Tr("Installing game data: {0}%"), pct);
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
                Margin = new Thickness(0, first ? 2 : 14, 0, 6)
            };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "ThAccentGold");
            _i18nBlocks.Add(Tuple.Create(tb, sectionKey));
            host.Children.Add(tb);
        }

        private StackPanel AddFlatOptionRow(StackPanel host, string labelKey, string desc, FrameworkElement control, bool topBorder, string optionKey = null)
        {
            var border = new Border
            {
                BorderThickness = new Thickness(0, topBorder ? 1 : 0, 0, 1),
                Padding = new Thickness(2, 9, 2, 9)
            };
            border.SetResourceReference(Border.BorderBrushProperty, "ThHairline");
            if (!string.IsNullOrEmpty(optionKey))
                _optionRowBorders[optionKey] = border;
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(258) });

            var labelStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
            var lbl = new TextBlock
            {
                Text = LauncherI18n.Tr(labelKey),
                FontSize = 14,
                FontWeight = FontWeights.SemiBold
            };
            lbl.SetResourceReference(TextBlock.ForegroundProperty, "ThText");
            _optionLabelBlocks[labelKey] = lbl;
            labelStack.Children.Add(lbl);
            if (!string.IsNullOrEmpty(desc))
            {
                var descBlock = new TextBlock
                {
                    Text = LauncherI18n.Tr(desc),
                    FontSize = 11.5,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 2, 0, 0)
                };
                descBlock.SetResourceReference(TextBlock.ForegroundProperty, "ThMuted");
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
            return labelStack;
        }

        private void UpdateDynamicHotkeysUi()
        {
            var cfg = (_settingsPanel != null && _settingsPanel.Visibility == Visibility.Visible && _editingControls != null)
                ? _editingControls
                : (_controlsConfig ?? ControlsConfig.MakePreset("classic"));

            string hkMenu = cfg.FormatHotkeyPrimary("host_menu", "\u2014");
            string hkHud = cfg.FormatHotkeyPrimary("hide_hud", "\u2014");
            string hkPerf = cfg.FormatHotkeyPrimary("perf_overlay", "\u2014");
            string hkShot = cfg.FormatHotkeyPrimary("screenshot", "\u2014");
            string hkMute = cfg.FormatHotkeyPrimary("mute", "\u2014");

            if (_homeHotkeysFooter != null)
            {
                _homeHotkeysFooter.Text = string.Format(
                    LauncherI18n.Tr("In-game: {0} Menu  \u00B7  {1} HUD  \u00B7  {2} Stats  \u00B7  {3} Screenshot"),
                    hkMenu, hkHud, hkPerf, hkShot);
            }
            if (_settingsHeaderHotkeys != null)
            {
                _settingsHeaderHotkeys.Text = string.Format(
                    LauncherI18n.Tr("In-game: R1+Select / {0}  \u00B7  Perf: {1}"),
                    hkMenu, hkPerf);
            }
            // Keep Audio & QoL hotkey hint labels dynamically synced with active Controls config.
            if (_optionLabelBlocks.ContainsKey("Mute audio (M)"))
                _optionLabelBlocks["Mute audio (M)"].Text = LauncherI18n.Tr("Mute audio (M)").Replace("(M)", "(" + hkMute + ")");
            if (_optionLabelBlocks.ContainsKey("Performance overlay (F3)"))
                _optionLabelBlocks["Performance overlay (F3)"].Text = LauncherI18n.Tr("Performance overlay (F3)").Replace("(F3)", "(" + hkPerf + ")");
            if (_optionLabelBlocks.ContainsKey("Hide gameplay HUD (F2)"))
                _optionLabelBlocks["Hide gameplay HUD (F2)"].Text = LauncherI18n.Tr("Hide gameplay HUD (F2)").Replace("(F2)", "(" + hkHud + ")");
        }

        private void BuildControlsTab()
        {
            if (_controlsGeneralHost == null || _controlsBindingsHost == null) return;
            _controlsGeneralHost.Children.Clear();
            _controlsBindingsHost.Children.Clear();
            if (_controlsGamepadHost != null) _controlsGamepadHost.Children.Clear();
            if (_controlsGamepadBindingsHost != null) _controlsGamepadBindingsHost.Children.Clear();
            _ctrlSlotButtons.Clear();
            _ctrlRowBorders.Clear();
            _ctrlSectionHeaders.Clear();
            _ctrlFilterRows.Clear();
            _ctrlGpSlotCombos.Clear();
            _ctrlGpRowBorders.Clear();

            Style toggleStyle = (Style)_window.FindResource("ToggleSwitch");
            Style slotBtnStyle = (Style)_window.FindResource("BindingSlotButton");
            Style actionBtnStyle = (Style)_window.FindResource("ModalActionButton");

            // Compact 2-column GENERAL card (keeps MOVEMENT & AIM immediately visible without scrolling)
            AddSectionHeader(_controlsGeneralHost, "GENERAL", true);
            var genGrid = new Grid();
            genGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            genGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            genGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            genGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Row 0: Preset + inline Reset
            genGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Row 1: Mouse aiming | Walk mode
            genGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Row 2: Menu mouse | Auto-hide cursor
            genGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Row 3: Menu point-and-click (experimental)

            // Row 0: Preset label + combo + inline Reset to preset button
            var presetRowGrid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            presetRowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            presetRowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            presetRowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var presetLbl = new TextBlock
            {
                Text = LauncherI18n.Tr("Control preset"),
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0),
                ToolTip = LauncherI18n.Tr("Choose a keyboard & mouse preset (editing any binding switches to Custom).")
            };
            presetLbl.SetResourceReference(TextBlock.ForegroundProperty, "ThText");
            _i18nBlocks.Add(Tuple.Create(presetLbl, "Control preset"));
            _i18nToolTips.Add(Tuple.Create((FrameworkElement)presetLbl, "Choose a keyboard & mouse preset (editing any binding switches to Custom)."));
            Grid.SetColumn(presetLbl, 0);
            presetRowGrid.Children.Add(presetLbl);

            _ctrlPresetCombo = new ComboBox { Height = 30, FontSize = 12.5, ToolTip = LauncherI18n.Tr("Choose a keyboard & mouse preset (editing any binding switches to Custom).") };
            _i18nToolTips.Add(Tuple.Create((FrameworkElement)_ctrlPresetCombo, "Choose a keyboard & mouse preset (editing any binding switches to Custom)."));
            AutomationProperties.SetName(_ctrlPresetCombo, "Control preset");
            for (int pi = 0; pi < ControlsConfig.PresetLabels.Length; pi++)
            {
                bool isCustomItem = string.Equals(ControlsConfig.PresetIds[pi], "custom", StringComparison.OrdinalIgnoreCase);
                _ctrlPresetCombo.Items.Add(new ComboBoxItem
                {
                    Content = LauncherI18n.Tr(ControlsConfig.PresetLabels[pi]),
                    IsEnabled = !isCustomItem,
                    Visibility = isCustomItem ? Visibility.Collapsed : Visibility.Visible
                });
            }
            _ctrlPresetCombo.SelectionChanged += (s, e) =>
            {
                if (_syncingControlsUi || _ctrlPresetCombo.SelectedIndex < 0 || _ctrlPresetCombo.SelectedIndex >= ControlsConfig.PresetIds.Length) return;
                string pid = ControlsConfig.PresetIds[_ctrlPresetCombo.SelectedIndex];
                if (pid == "custom") return;
                var nextCfg = ControlsConfig.MakePreset(pid, _editingControls);
                if (_editingControls == null || !_editingControls.ContentEquals(nextCfg))
                {
                    _editingControls = nextCfg;
                    _controlsDirty = true;
                }
                RefreshControlsUi();
                UpdateDynamicHotkeysUi();
            };
            Grid.SetColumn(_ctrlPresetCombo, 1);
            presetRowGrid.Children.Add(_ctrlPresetCombo);

            _ctrlResetPresetBtn = new Button
            {
                Content = LauncherI18n.Tr("Reset to preset"),
                Style = actionBtnStyle,
                Height = 30,
                FontSize = 12,
                Margin = new Thickness(10, 0, 0, 0),
                ToolTip = LauncherI18n.Tr("Restore all bindings to the active preset defaults (or Classic if Custom).")
            };
            _i18nToolTips.Add(Tuple.Create((FrameworkElement)_ctrlResetPresetBtn, "Restore all bindings to the active preset defaults (or Classic if Custom)."));
            _ctrlResetPresetBtn.Click += (s, e) =>
            {
                string target = (_editingControls != null && !string.Equals(_editingControls.Preset, "custom", StringComparison.OrdinalIgnoreCase))
                    ? _editingControls.Preset
                    : "classic";
                var nextCfg = ControlsConfig.MakePreset(target, _editingControls);
                if (_editingControls == null || !_editingControls.ContentEquals(nextCfg))
                {
                    _editingControls = nextCfg;
                    _controlsDirty = true;
                }
                RefreshControlsUi();
                UpdateDynamicHotkeysUi();
            };
            Grid.SetColumn(_ctrlResetPresetBtn, 2);
            presetRowGrid.Children.Add(_ctrlResetPresetBtn);
            Grid.SetRow(presetRowGrid, 0);
            Grid.SetColumnSpan(presetRowGrid, 3);
            genGrid.Children.Add(presetRowGrid);

            // Row 1 Col 0: Mouse aiming
            var aimCol = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var aimLbl = new TextBlock
            {
                Text = LauncherI18n.Tr("Mouse aiming"),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
                ToolTip = LauncherI18n.Tr("Aim attacks and magic toward the mouse cursor in 3D gameplay.")
            };
            aimLbl.SetResourceReference(TextBlock.ForegroundProperty, "ThText");
            _i18nBlocks.Add(Tuple.Create(aimLbl, "Mouse aiming"));
            _i18nToolTips.Add(Tuple.Create((FrameworkElement)aimLbl, "Aim attacks and magic toward the mouse cursor in 3D gameplay."));
            DockPanel.SetDock(aimLbl, Dock.Left);
            aimCol.Children.Add(aimLbl);

            _ctrlMouseAimCombo = new ComboBox { Height = 28, FontSize = 12, ToolTip = LauncherI18n.Tr("Aim attacks and magic toward the mouse cursor in 3D gameplay.") };
            _i18nToolTips.Add(Tuple.Create((FrameworkElement)_ctrlMouseAimCombo, "Aim attacks and magic toward the mouse cursor in 3D gameplay."));
            AutomationProperties.SetName(_ctrlMouseAimCombo, "Mouse aiming");
            foreach (string lbl in ControlsConfig.MouseAimLabels)
                _ctrlMouseAimCombo.Items.Add(new ComboBoxItem { Content = LauncherI18n.Tr(lbl) });
            _ctrlMouseAimCombo.SelectionChanged += (s, e) =>
            {
                if (_syncingControlsUi || _ctrlMouseAimCombo.SelectedIndex < 0 || _ctrlMouseAimCombo.SelectedIndex >= ControlsConfig.MouseAimIds.Length) return;
                string nextAim = ControlsConfig.MouseAimIds[_ctrlMouseAimCombo.SelectedIndex];
                if (!string.Equals(_editingControls.MouseAimMode, nextAim, StringComparison.OrdinalIgnoreCase))
                {
                    _editingControls.MouseAimMode = nextAim;
                    _controlsDirty = true;
                }
                RefreshControlsUi();
            };
            aimCol.Children.Add(_ctrlMouseAimCombo);
            Grid.SetRow(aimCol, 1);
            Grid.SetColumn(aimCol, 0);
            genGrid.Children.Add(aimCol);

            // Row 1 Col 2: Walk modifier mode
            var walkCol = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var walkLbl = new TextBlock
            {
                Text = LauncherI18n.Tr("Walk modifier mode"),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
                ToolTip = LauncherI18n.Tr("Hold the Walk key to walk instead of running, or press once to toggle.")
            };
            walkLbl.SetResourceReference(TextBlock.ForegroundProperty, "ThText");
            _i18nBlocks.Add(Tuple.Create(walkLbl, "Walk modifier mode"));
            _i18nToolTips.Add(Tuple.Create((FrameworkElement)walkLbl, "Hold the Walk key to walk instead of running, or press once to toggle."));
            DockPanel.SetDock(walkLbl, Dock.Left);
            walkCol.Children.Add(walkLbl);

            _ctrlWalkModeCombo = new ComboBox { Height = 28, FontSize = 12, ToolTip = LauncherI18n.Tr("Hold the Walk key to walk instead of running, or press once to toggle.") };
            _i18nToolTips.Add(Tuple.Create((FrameworkElement)_ctrlWalkModeCombo, "Hold the Walk key to walk instead of running, or press once to toggle."));
            AutomationProperties.SetName(_ctrlWalkModeCombo, "Walk modifier mode");
            foreach (string lbl in ControlsConfig.WalkModeLabels)
                _ctrlWalkModeCombo.Items.Add(new ComboBoxItem { Content = LauncherI18n.Tr(lbl) });
            _ctrlWalkModeCombo.SelectionChanged += (s, e) =>
            {
                if (_syncingControlsUi || _ctrlWalkModeCombo.SelectedIndex < 0 || _ctrlWalkModeCombo.SelectedIndex >= ControlsConfig.WalkModeIds.Length) return;
                string nextWalk = ControlsConfig.WalkModeIds[_ctrlWalkModeCombo.SelectedIndex];
                if (!string.Equals(_editingControls.WalkMode, nextWalk, StringComparison.OrdinalIgnoreCase))
                {
                    _editingControls.WalkMode = nextWalk;
                    _controlsDirty = true;
                }
                UpdateSaveButtonDirtyState();
            };
            walkCol.Children.Add(_ctrlWalkModeCombo);
            Grid.SetRow(walkCol, 1);
            Grid.SetColumn(walkCol, 2);
            genGrid.Children.Add(walkCol);

            // Row 2 Col 0: Contextual menu mouse toggle
            var menuMouseCol = new DockPanel { ToolTip = LauncherI18n.Tr("Use left/right click to confirm or cancel inside in-game menus and dialogs.") };
            _i18nToolTips.Add(Tuple.Create((FrameworkElement)menuMouseCol, "Use left/right click to confirm or cancel inside in-game menus and dialogs."));
            _ctrlMenuMouseState = new TextBlock
            {
                Text = LauncherI18n.Tr("On"),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            _ctrlMenuMouseToggle = new CheckBox { Style = toggleStyle };
            AutomationProperties.SetName(_ctrlMenuMouseToggle, "Contextual menu mouse");
            _ctrlMenuMouseToggle.Checked += (s, e) => { if (!_syncingControlsUi && !_editingControls.MenuMouse) { _editingControls.MenuMouse = true; _controlsDirty = true; RefreshControlsUi(); } };
            _ctrlMenuMouseToggle.Unchecked += (s, e) => { if (!_syncingControlsUi && _editingControls.MenuMouse) { _editingControls.MenuMouse = false; _controlsDirty = true; RefreshControlsUi(); } };
            var menuMouseRight = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            menuMouseRight.Children.Add(_ctrlMenuMouseState);
            menuMouseRight.Children.Add(_ctrlMenuMouseToggle);
            DockPanel.SetDock(menuMouseRight, Dock.Right);
            menuMouseCol.Children.Add(menuMouseRight);
            var menuMouseLbl = new TextBlock
            {
                Text = LauncherI18n.Tr("Contextual menu mouse"),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            menuMouseLbl.SetResourceReference(TextBlock.ForegroundProperty, "ThText");
            _i18nBlocks.Add(Tuple.Create(menuMouseLbl, "Contextual menu mouse"));
            menuMouseCol.Children.Add(menuMouseLbl);
            Grid.SetRow(menuMouseCol, 2);
            Grid.SetColumn(menuMouseCol, 0);
            genGrid.Children.Add(menuMouseCol);

            // Row 2 Col 2: Auto-hide cursor toggle
            var autoHideCol = new DockPanel { ToolTip = LauncherI18n.Tr("Automatically hide the mouse cursor when idle during gameplay or menus.") };
            _i18nToolTips.Add(Tuple.Create((FrameworkElement)autoHideCol, "Automatically hide the mouse cursor when idle during gameplay or menus."));
            _ctrlAutoHideState = new TextBlock
            {
                Text = LauncherI18n.Tr("On"),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            _ctrlAutoHideToggle = new CheckBox { Style = toggleStyle };
            AutomationProperties.SetName(_ctrlAutoHideToggle, "Auto-hide cursor");
            _ctrlAutoHideToggle.Checked += (s, e) => { if (!_syncingControlsUi && !_editingControls.CursorAutoHide) { _editingControls.CursorAutoHide = true; _controlsDirty = true; RefreshControlsUi(); } };
            _ctrlAutoHideToggle.Unchecked += (s, e) => { if (!_syncingControlsUi && _editingControls.CursorAutoHide) { _editingControls.CursorAutoHide = false; _controlsDirty = true; RefreshControlsUi(); } };
            var autoHideRight = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            autoHideRight.Children.Add(_ctrlAutoHideState);
            autoHideRight.Children.Add(_ctrlAutoHideToggle);
            DockPanel.SetDock(autoHideRight, Dock.Right);
            autoHideCol.Children.Add(autoHideRight);
            var autoHideLbl = new TextBlock
            {
                Text = LauncherI18n.Tr("Auto-hide cursor"),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            autoHideLbl.SetResourceReference(TextBlock.ForegroundProperty, "ThText");
            _i18nBlocks.Add(Tuple.Create(autoHideLbl, "Auto-hide cursor"));
            autoHideCol.Children.Add(autoHideLbl);
            Grid.SetRow(autoHideCol, 2);
            Grid.SetColumn(autoHideCol, 2);
            genGrid.Children.Add(autoHideCol);

            // Row 3 Col 0: Menu point-and-click (experimental)
            var pointClickCol = new DockPanel { Margin = new Thickness(0, 6, 0, 0), ToolTip = LauncherI18n.Tr("Experimental direct click selection on Title, List, and Game Over menus (falls back safely to contextual mouse elsewhere).") };
            _i18nToolTips.Add(Tuple.Create((FrameworkElement)pointClickCol, "Experimental direct click selection on Title, List, and Game Over menus (falls back safely to contextual mouse elsewhere)."));
            _ctrlMenuPointClickState = new TextBlock
            {
                Text = LauncherI18n.Tr("Off"),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            _ctrlMenuPointClickToggle = new CheckBox { Style = toggleStyle };
            AutomationProperties.SetName(_ctrlMenuPointClickToggle, "Menu point-and-click (Experimental)");
            _ctrlMenuPointClickToggle.Checked += (s, e) => { if (!_syncingControlsUi && !_editingControls.MenuPointClick) { _editingControls.MenuPointClick = true; _controlsDirty = true; RefreshControlsUi(); } };
            _ctrlMenuPointClickToggle.Unchecked += (s, e) => { if (!_syncingControlsUi && _editingControls.MenuPointClick) { _editingControls.MenuPointClick = false; _controlsDirty = true; RefreshControlsUi(); } };
            var pointClickRight = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            pointClickRight.Children.Add(_ctrlMenuPointClickState);
            pointClickRight.Children.Add(_ctrlMenuPointClickToggle);
            DockPanel.SetDock(pointClickRight, Dock.Right);
            pointClickCol.Children.Add(pointClickRight);
            var pointClickLbl = new TextBlock
            {
                Text = LauncherI18n.Tr("Menu point-and-click (Experimental)"),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            pointClickLbl.SetResourceReference(TextBlock.ForegroundProperty, "ThText");
            _i18nBlocks.Add(Tuple.Create(pointClickLbl, "Menu point-and-click (Experimental)"));
            pointClickCol.Children.Add(pointClickLbl);
            Grid.SetRow(pointClickCol, 3);
            Grid.SetColumn(pointClickCol, 0);
            genGrid.Children.Add(pointClickCol);

            _controlsGeneralHost.Children.Add(genGrid);

            // Grouped binding tables
            bool firstGroup = true;
            string currentSection = "";
            foreach (var row in ControlsConfig.UiRows)
            {
                bool startsSection = !string.IsNullOrEmpty(row.Section);
                if (startsSection)
                {
                    currentSection = row.Section;
                    var hdrGrid = new Grid { Margin = new Thickness(0, firstGroup ? 2 : 14, 0, 6) };
                    hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(116) });
                    hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
                    hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(116) });

                    var secLbl = new TextBlock
                    {
                        Text = LauncherI18n.Tr(row.Section),
                        FontSize = 11,
                        FontWeight = FontWeights.Bold,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    secLbl.SetResourceReference(TextBlock.ForegroundProperty, "ThAccentGold");
                    _i18nBlocks.Add(Tuple.Create(secLbl, row.Section));
                    Grid.SetColumn(secLbl, 0);
                    hdrGrid.Children.Add(secLbl);

                    var s1Lbl = new TextBlock
                    {
                        Text = LauncherI18n.Tr("Slot 1"),
                        FontSize = 10.5,
                        FontWeight = FontWeights.SemiBold,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    s1Lbl.SetResourceReference(TextBlock.ForegroundProperty, "ThMuted");
                    _i18nBlocks.Add(Tuple.Create(s1Lbl, "Slot 1"));
                    Grid.SetColumn(s1Lbl, 1);
                    hdrGrid.Children.Add(s1Lbl);

                    var s2Lbl = new TextBlock
                    {
                        Text = LauncherI18n.Tr("Slot 2"),
                        FontSize = 10.5,
                        FontWeight = FontWeights.SemiBold,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    s2Lbl.SetResourceReference(TextBlock.ForegroundProperty, "ThMuted");
                    _i18nBlocks.Add(Tuple.Create(s2Lbl, "Slot 2"));
                    Grid.SetColumn(s2Lbl, 3);
                    hdrGrid.Children.Add(s2Lbl);

                    _ctrlSectionHeaders[currentSection] = hdrGrid;
                    _controlsBindingsHost.Children.Add(hdrGrid);
                    firstGroup = false;
                }

                var border = new Border
                {
                    BorderThickness = new Thickness(0, startsSection ? 1 : 0, 0, 1),
                    Padding = new Thickness(2, 6, 2, 6)
                };
                border.SetResourceReference(Border.BorderBrushProperty, "ThHairline");

                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(116) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(116) });

                var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
                var titleTb = new TextBlock
                {
                    Text = LauncherI18n.Tr(row.Label),
                    FontSize = 13.5,
                    FontWeight = FontWeights.SemiBold
                };
                titleTb.SetResourceReference(TextBlock.ForegroundProperty, "ThText");
                _i18nBlocks.Add(Tuple.Create(titleTb, row.Label));
                textStack.Children.Add(titleTb);

                var descTb = new TextBlock
                {
                    Text = LauncherI18n.Tr(row.Description),
                    FontSize = 11,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 1.5, 0, 0)
                };
                descTb.SetResourceReference(TextBlock.ForegroundProperty, "ThMuted");
                _i18nBlocks.Add(Tuple.Create(descTb, row.Description));
                textStack.Children.Add(descTb);
                Grid.SetColumn(textStack, 0);
                grid.Children.Add(textStack);

                var btn0 = new Button { Style = slotBtnStyle, Content = "\u2014", VerticalAlignment = VerticalAlignment.Center };
                var btn1 = new Button { Style = slotBtnStyle, Content = "\u2014", VerticalAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(btn0, row.Label + " Slot 1");
                AutomationProperties.SetName(btn1, row.Label + " Slot 2");

                var capturedRow = row;
                btn0.Click += (s, e) => StartBindingCapture(capturedRow.IsHotkey, capturedRow.Key, capturedRow.Label, 0);
                btn1.Click += (s, e) => StartBindingCapture(capturedRow.IsHotkey, capturedRow.Key, capturedRow.Label, 1);
                btn0.MouseRightButtonUp += (s, e) => { ClearBindingSlot(capturedRow.IsHotkey, capturedRow.Key, 0); e.Handled = true; };
                btn1.MouseRightButtonUp += (s, e) => { ClearBindingSlot(capturedRow.IsHotkey, capturedRow.Key, 1); e.Handled = true; };

                Grid.SetColumn(btn0, 1);
                Grid.SetColumn(btn1, 3);
                grid.Children.Add(btn0);
                grid.Children.Add(btn1);

                string mapKey = (row.IsHotkey ? "H:" : "A:") + row.Key;
                _ctrlSlotButtons[mapKey] = new[] { btn0, btn1 };
                _ctrlRowBorders[mapKey] = border;
                _ctrlFilterRows.Add(Tuple.Create(row, border, currentSection));

                border.Child = grid;
                _controlsBindingsHost.Children.Add(border);
            }

            // Gamepad Settings card & 16-button table
            if (_controlsGamepadHost != null && _controlsGamepadBindingsHost != null)
            {
                AddSectionHeader(_controlsGamepadHost, "GAMEPAD SETTINGS", true);
                var gpRowGrid = new Grid();
                gpRowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                gpRowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                gpRowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var trigLbl = new TextBlock
                {
                    Text = LauncherI18n.Tr("Trigger threshold"),
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 10, 0),
                    ToolTip = LauncherI18n.Tr("Minimum analog trigger pull required to register L2 / R2.")
                };
                trigLbl.SetResourceReference(TextBlock.ForegroundProperty, "ThText");
                _i18nBlocks.Add(Tuple.Create(trigLbl, "Trigger threshold"));
                _i18nToolTips.Add(Tuple.Create((FrameworkElement)trigLbl, "Minimum analog trigger pull required to register L2 / R2."));
                Grid.SetColumn(trigLbl, 0);
                gpRowGrid.Children.Add(trigLbl);

                _ctrlGpTriggerCombo = new ComboBox
                {
                    Height = 30,
                    FontSize = 12.5,
                    ToolTip = LauncherI18n.Tr("Minimum analog trigger pull required to register L2 / R2.")
                };
                _i18nToolTips.Add(Tuple.Create((FrameworkElement)_ctrlGpTriggerCombo, "Minimum analog trigger pull required to register L2 / R2."));
                AutomationProperties.SetName(_ctrlGpTriggerCombo, "Trigger threshold");
                for (int ti = 0; ti < ControlsConfig.TriggerThresholdLabels.Length; ti++)
                {
                    string tLbl = (ti == 3)
                        ? LauncherI18n.Tr("25% (Default)")
                        : ControlsConfig.TriggerThresholdLabels[ti];
                    _ctrlGpTriggerCombo.Items.Add(new ComboBoxItem { Content = tLbl });
                }
                _ctrlGpTriggerCombo.SelectionChanged += (s, e) =>
                {
                    if (_syncingControlsUi || _editingControls == null) return;
                    int idx = _ctrlGpTriggerCombo.SelectedIndex;
                    if (idx < 0 || idx >= ControlsConfig.TriggerThresholdValues.Length) return;
                    int nextVal = ControlsConfig.TriggerThresholdValues[idx];
                    if (_editingControls.GamepadTriggerThreshold != nextVal)
                    {
                        _editingControls.GamepadTriggerThreshold = nextVal;
                        _controlsDirty = true;
                        UpdateSaveButtonDirtyState();
                    }
                };
                Grid.SetColumn(_ctrlGpTriggerCombo, 1);
                gpRowGrid.Children.Add(_ctrlGpTriggerCombo);

                _ctrlGpResetBtn = new Button
                {
                    Content = LauncherI18n.Tr("Reset gamepad"),
                    Style = actionBtnStyle,
                    Height = 30,
                    FontSize = 12,
                    Margin = new Thickness(10, 0, 0, 0),
                    ToolTip = LauncherI18n.Tr("Restore all gamepad button bindings and trigger threshold to defaults.")
                };
                _i18nToolTips.Add(Tuple.Create((FrameworkElement)_ctrlGpResetBtn, "Restore all gamepad button bindings and trigger threshold to defaults."));
                _ctrlGpResetBtn.Click += (s, e) =>
                {
                    if (_editingControls == null) return;
                    var before = _editingControls.Clone();
                    _editingControls.ResetGamepadDefaults();
                    if (!_editingControls.ContentEquals(before))
                        _controlsDirty = true;
                    RefreshControlsUi();
                };
                Grid.SetColumn(_ctrlGpResetBtn, 2);
                gpRowGrid.Children.Add(_ctrlGpResetBtn);
                _controlsGamepadHost.Children.Add(gpRowGrid);

                // GAMEPAD BUTTONS section header
                var gpHdr = new Grid { Margin = new Thickness(0, 2, 0, 6) };
                gpHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                gpHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(136) });
                gpHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
                gpHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(136) });

                var gpSecLbl = new TextBlock
                {
                    Text = LauncherI18n.Tr("GAMEPAD BUTTONS"),
                    FontSize = 11,
                    FontWeight = FontWeights.Bold,
                    VerticalAlignment = VerticalAlignment.Center
                };
                gpSecLbl.SetResourceReference(TextBlock.ForegroundProperty, "ThAccentGold");
                _i18nBlocks.Add(Tuple.Create(gpSecLbl, "GAMEPAD BUTTONS"));
                Grid.SetColumn(gpSecLbl, 0);
                gpHdr.Children.Add(gpSecLbl);

                var gpS1Lbl = new TextBlock
                {
                    Text = LauncherI18n.Tr("Slot 1"),
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                gpS1Lbl.SetResourceReference(TextBlock.ForegroundProperty, "ThMuted");
                _i18nBlocks.Add(Tuple.Create(gpS1Lbl, "Slot 1"));
                Grid.SetColumn(gpS1Lbl, 1);
                gpHdr.Children.Add(gpS1Lbl);

                var gpS2Lbl = new TextBlock
                {
                    Text = LauncherI18n.Tr("Slot 2"),
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                gpS2Lbl.SetResourceReference(TextBlock.ForegroundProperty, "ThMuted");
                _i18nBlocks.Add(Tuple.Create(gpS2Lbl, "Slot 2"));
                Grid.SetColumn(gpS2Lbl, 3);
                gpHdr.Children.Add(gpS2Lbl);

                _controlsGamepadBindingsHost.Children.Add(gpHdr);

                bool gpFirstRow = true;
                foreach (var gpRow in ControlsConfig.GamepadUiRows)
                {
                    var border = new Border
                    {
                        BorderThickness = new Thickness(0, gpFirstRow ? 1 : 0, 0, 1),
                        Padding = new Thickness(2, 6, 2, 6)
                    };
                    border.SetResourceReference(Border.BorderBrushProperty, "ThHairline");
                    gpFirstRow = false;

                    var grid = new Grid();
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(136) });
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(136) });

                    var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
                    var titleTb = new TextBlock
                    {
                        Text = LauncherI18n.Tr(gpRow.Label),
                        FontSize = 13.5,
                        FontWeight = FontWeights.SemiBold
                    };
                    titleTb.SetResourceReference(TextBlock.ForegroundProperty, "ThText");
                    _i18nBlocks.Add(Tuple.Create(titleTb, gpRow.Label));
                    textStack.Children.Add(titleTb);

                    var descTb = new TextBlock
                    {
                        Text = LauncherI18n.Tr(gpRow.Description),
                        FontSize = 11,
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 1.5, 0, 0)
                    };
                    descTb.SetResourceReference(TextBlock.ForegroundProperty, "ThMuted");
                    _i18nBlocks.Add(Tuple.Create(descTb, gpRow.Description));
                    textStack.Children.Add(descTb);
                    Grid.SetColumn(textStack, 0);
                    grid.Children.Add(textStack);

                    var combos = new ComboBox[2];
                    for (int s = 0; s < 2; s++)
                    {
                        var cb = new ComboBox
                        {
                            Height = 28,
                            FontSize = 12,
                            VerticalAlignment = VerticalAlignment.Center
                        };
                        AutomationProperties.SetName(cb, gpRow.Label + " Gamepad Slot " + (s + 1));
                        for (int ti = 0; ti < ControlsConfig.GamepadTokens.Length; ti++)
                            cb.Items.Add(new ComboBoxItem { Content = ControlsConfig.GamepadTokens[ti].Label });

                        string capturedKey = gpRow.Key;
                        int capturedSlot = s;
                        cb.SelectionChanged += (sender, args) =>
                        {
                            if (_syncingControlsUi || _editingControls == null) return;
                            int selIdx = cb.SelectedIndex;
                            if (selIdx < 0 || selIdx >= ControlsConfig.GamepadTokens.Length) return;
                            string tok = ControlsConfig.GamepadTokens[selIdx].Token;
                            if (_editingControls.SetGamepadBinding(capturedKey, capturedSlot, tok))
                            {
                                _controlsDirty = true;
                                RefreshControlsUi();
                            }
                        };
                        cb.PreviewMouseRightButtonUp += (sender, args) =>
                        {
                            if (_editingControls == null) return;
                            if (_editingControls.SetGamepadBinding(capturedKey, capturedSlot, ""))
                            {
                                _controlsDirty = true;
                                RefreshControlsUi();
                            }
                            args.Handled = true;
                        };

                        combos[s] = cb;
                        Grid.SetColumn(cb, s == 0 ? 1 : 3);
                        grid.Children.Add(cb);
                    }

                    _ctrlGpSlotCombos[gpRow.Key] = combos;
                    _ctrlGpRowBorders[gpRow.Key] = border;
                    border.Child = grid;
                    _controlsGamepadBindingsHost.Children.Add(border);
                }
            }
            SetControlsMode(_controlsMode);
        }

        private void ApplyControlsModeVisuals()
        {
            if (_controlsModeKbmBtn == null || _controlsModeGamepadBtn == null) return;
            bool kbmActive = (_controlsMode == 0);
            if (_isDarkTheme)
            {
                _controlsModeKbmBtn.Background = kbmActive ? BrushFromHex("#FAF6EE") : Brushes.Transparent;
                _controlsModeKbmBtn.Foreground = BrushFromHex(kbmActive ? "#121822" : "#A6B2C3");
                _controlsModeGamepadBtn.Background = !kbmActive ? BrushFromHex("#FAF6EE") : Brushes.Transparent;
                _controlsModeGamepadBtn.Foreground = BrushFromHex(!kbmActive ? "#121822" : "#A6B2C3");
            }
            else
            {
                _controlsModeKbmBtn.Background = kbmActive ? BrushFromHex("#1D2F45") : Brushes.Transparent;
                _controlsModeKbmBtn.Foreground = BrushFromHex(kbmActive ? "#FAF7F0" : "#3D4959");
                _controlsModeGamepadBtn.Background = !kbmActive ? BrushFromHex("#1D2F45") : Brushes.Transparent;
                _controlsModeGamepadBtn.Foreground = BrushFromHex(!kbmActive ? "#FAF7F0" : "#3D4959");
            }
        }

        private void SetControlsMode(int mode)
        {
            _controlsMode = (mode == 1) ? 1 : 0;
            bool isGp = (_controlsMode == 1);
            if (_controlsGeneralCard != null) _controlsGeneralCard.Visibility = isGp ? Visibility.Collapsed : Visibility.Visible;
            if (_controlsGamepadCard != null) _controlsGamepadCard.Visibility = isGp ? Visibility.Visible : Visibility.Collapsed;
            if (_controlsFilterRow != null) _controlsFilterRow.Visibility = isGp ? Visibility.Collapsed : Visibility.Visible;
            if (_controlsBindingsHost != null) _controlsBindingsHost.Visibility = isGp ? Visibility.Collapsed : Visibility.Visible;
            if (_controlsGamepadBindingsHost != null) _controlsGamepadBindingsHost.Visibility = isGp ? Visibility.Visible : Visibility.Collapsed;
            if (_controlsBindingsScroll != null) _controlsBindingsScroll.ScrollToTop();
            ApplyControlsModeVisuals();
            RefreshControlsUi();
        }

        private void ClearBindingSlot(bool isHotkey, string key, int slot)
        {
            if (_editingControls == null) return;
            if (_editingControls.SetBinding(isHotkey, key, slot, ControlsBinding.None()))
            {
                _controlsDirty = true;
                RefreshControlsUi();
                UpdateDynamicHotkeysUi();
            }
        }

        private void ApplyControlsSearchFilter()
        {
            string q = (_controlsSearchBox != null ? (_controlsSearchBox.Text ?? "") : "").Trim();
            if (_controlsSearchPlaceholder != null)
                _controlsSearchPlaceholder.Visibility = string.IsNullOrEmpty(q) ? Visibility.Visible : Visibility.Collapsed;
            if (_controlsSearchClearBtn != null)
                _controlsSearchClearBtn.Visibility = string.IsNullOrEmpty(q) ? Visibility.Collapsed : Visibility.Visible;

            var sectionHasVisible = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in _ctrlFilterRows)
            {
                var row = entry.Item1;
                var border = entry.Item2;
                string sec = entry.Item3;
                bool match = string.IsNullOrEmpty(q);
                if (!match)
                {
                    string lbl = LauncherI18n.Tr(row.Label);
                    string desc = LauncherI18n.Tr(row.Description);
                    match = row.Label.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                            lbl.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                            desc.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!match && _editingControls != null)
                    {
                        var pair = row.IsHotkey ? _editingControls.Hotkeys[row.Key] : _editingControls.Actions[row.Key];
                        for (int s = 0; s < 2 && !match; s++)
                        {
                            if (pair != null && s < pair.Length && pair[s] != null && !pair[s].IsNone)
                            {
                                string disp = pair[s].FormatDisplay();
                                if (disp.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) match = true;
                            }
                        }
                    }
                }
                border.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
                if (match) sectionHasVisible.Add(sec);
            }
            foreach (var kv in _ctrlSectionHeaders)
                kv.Value.Visibility = sectionHasVisible.Contains(kv.Key) ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ScrollControlsElementToTop(FrameworkElement target)
        {
            if (target == null || _controlsBindingsScroll == null) return;
            _window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (target == null || _controlsBindingsScroll == null || target.Visibility != Visibility.Visible) return;
                try
                {
                    _controlsBindingsScroll.UpdateLayout();
                    var content = _controlsBindingsScroll.Content as Visual;
                    if (content != null && target.IsDescendantOf(content))
                    {
                        Point pt = target.TransformToAncestor(content).Transform(new Point(0, 0));
                        _controlsBindingsScroll.ScrollToVerticalOffset(Math.Max(0, pt.Y - 8));
                        return;
                    }
                }
                catch { }
                target.BringIntoView();
            }));
        }

        private void JumpToControlsSection(string sectionKey)
        {
            if (_controlsSearchBox != null && !string.IsNullOrEmpty(_controlsSearchBox.Text))
                _controlsSearchBox.Text = "";
            FrameworkElement hdr;
            if (_ctrlSectionHeaders.TryGetValue(sectionKey, out hdr) && hdr != null)
                ScrollControlsElementToTop(hdr);
        }

        private void ScrollToFirstConflict()
        {
            if (string.IsNullOrEmpty(_firstConflictMapKey)) return;
            Border target = null;
            if (_firstConflictIsGamepad)
            {
                if (_controlsMode != 1)
                    SetControlsMode(1);
                _ctrlGpRowBorders.TryGetValue(_firstConflictMapKey, out target);
            }
            else
            {
                if (_controlsMode != 0)
                    SetControlsMode(0);
                if (_controlsSearchBox != null && !string.IsNullOrEmpty(_controlsSearchBox.Text))
                    _controlsSearchBox.Text = "";
                _ctrlRowBorders.TryGetValue(_firstConflictMapKey, out target);
            }
            if (target == null) return;
            ScrollControlsElementToTop(target);
            if (_highlightedConflictBorder != null)
                _highlightedConflictBorder.ClearValue(Border.BackgroundProperty);
            _highlightedConflictBorder = target;
            target.Background = BrushFromHex(_isDarkTheme ? "#352814" : "#FFF1D6");
            if (_conflictHighlightTimer == null)
            {
                _conflictHighlightTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(950) };
                _conflictHighlightTimer.Tick += (s, e) =>
                {
                    _conflictHighlightTimer.Stop();
                    if (_highlightedConflictBorder != null)
                    {
                        _highlightedConflictBorder.ClearValue(Border.BackgroundProperty);
                        _highlightedConflictBorder = null;
                    }
                };
            }
            _conflictHighlightTimer.Stop();
            _conflictHighlightTimer.Start();
        }

        private void RefreshControlsUi()
        {
            if (_ctrlPresetCombo == null || _editingControls == null) return;
            _syncingControlsUi = true;
            try
            {
                string normPreset = ControlsConfig.NormalizePreset(_editingControls.Preset);
                int customIdx = Array.IndexOf(ControlsConfig.PresetIds, "custom");
                if (customIdx >= 0 && customIdx < _ctrlPresetCombo.Items.Count)
                {
                    var customItem = _ctrlPresetCombo.Items[customIdx] as ComboBoxItem;
                    if (customItem != null)
                    {
                        customItem.IsEnabled = false;
                        customItem.Visibility = string.Equals(normPreset, "custom", StringComparison.OrdinalIgnoreCase)
                            ? Visibility.Visible
                            : Visibility.Collapsed;
                    }
                }
                int pIdx = Array.IndexOf(ControlsConfig.PresetIds, normPreset);
                _ctrlPresetCombo.SelectedIndex = pIdx >= 0 ? pIdx : 0;

                int aIdx = Array.IndexOf(ControlsConfig.MouseAimIds, ControlsConfig.NormalizeMouseAim(_editingControls.MouseAimMode));
                _ctrlMouseAimCombo.SelectedIndex = aIdx >= 0 ? aIdx : 0;

                int wIdx = string.Equals(_editingControls.WalkMode, "toggle", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                _ctrlWalkModeCombo.SelectedIndex = wIdx;

                _ctrlMenuMouseToggle.IsChecked = _editingControls.MenuMouse;
                _ctrlMenuMouseState.Text = LauncherI18n.Tr(_editingControls.MenuMouse ? "On" : "Off");
                _ctrlMenuMouseState.Foreground = BrushFromHex(_isDarkTheme
                    ? (_editingControls.MenuMouse ? "#F5DFB0" : "#8491A3")
                    : (_editingControls.MenuMouse ? "#182230" : "#7B7265"));

                _ctrlAutoHideToggle.IsChecked = _editingControls.CursorAutoHide;
                _ctrlAutoHideState.Text = LauncherI18n.Tr(_editingControls.CursorAutoHide ? "On" : "Off");
                _ctrlAutoHideState.Foreground = BrushFromHex(_isDarkTheme
                    ? (_editingControls.CursorAutoHide ? "#F5DFB0" : "#8491A3")
                    : (_editingControls.CursorAutoHide ? "#182230" : "#7B7265"));

                if (_ctrlMenuPointClickToggle != null && _ctrlMenuPointClickState != null)
                {
                    _ctrlMenuPointClickToggle.IsChecked = _editingControls.MenuPointClick;
                    _ctrlMenuPointClickState.Text = LauncherI18n.Tr(_editingControls.MenuPointClick ? "On" : "Off");
                    _ctrlMenuPointClickState.Foreground = BrushFromHex(_isDarkTheme
                        ? (_editingControls.MenuPointClick ? "#F5DFB0" : "#8491A3")
                        : (_editingControls.MenuPointClick ? "#182230" : "#7B7265"));
                }

                if (_ctrlGpTriggerCombo != null)
                {
                    int tIdx = ControlsConfig.NearestTriggerThresholdIndex(_editingControls.GamepadTriggerThreshold);
                    _ctrlGpTriggerCombo.SelectedIndex = tIdx;
                }
                foreach (var gpRow in ControlsConfig.GamepadUiRows)
                {
                    ComboBox[] cbs;
                    if (!_ctrlGpSlotCombos.TryGetValue(gpRow.Key, out cbs)) continue;
                    string[] pair;
                    _editingControls.GamepadButtons.TryGetValue(gpRow.Key, out pair);
                    for (int s = 0; s < 2; s++)
                    {
                        string tok = (pair != null && s < pair.Length) ? (pair[s] ?? "") : "";
                        cbs[s].SelectedIndex = ControlsConfig.GamepadTokenIndex(tok);
                    }
                }
            }
            finally
            {
                _syncingControlsUi = false;
            }

            ApplyControlsModeVisuals();

            var conflicts = _editingControls.FindConflicts();
            var gpConflicts = _editingControls.FindGamepadConflicts();
            bool r1SelectWarn = _editingControls.HasR1SelectMenuComboConflict();
            bool gpR1SelectWarn = _editingControls.HasGamepadR1SelectConflict();

            Brush amberBg = BrushFromHex(_isDarkTheme ? "#352814" : "#FFF1D6");
            Brush amberBorder = BrushFromHex(_isDarkTheme ? "#E0A43B" : "#C8841D");
            Brush amberFg = BrushFromHex(_isDarkTheme ? "#FAD88A" : "#7A4C07");

            foreach (var row in ControlsConfig.UiRows)
            {
                string mapKey = (row.IsHotkey ? "H:" : "A:") + row.Key;
                Button[] btns;
                if (!_ctrlSlotButtons.TryGetValue(mapKey, out btns)) continue;
                var pair = row.IsHotkey ? _editingControls.Hotkeys[row.Key] : _editingControls.Actions[row.Key];
                for (int s = 0; s < 2; s++)
                {
                    var binding = (pair != null && s < pair.Length) ? pair[s] : ControlsBinding.None();
                    string disp = (binding != null && !binding.IsNone) ? binding.FormatDisplay() : "";
                    bool empty = string.IsNullOrEmpty(disp);
                    btns[s].Content = empty ? "\u2014" : disp;

                    // Check conflict on this exact slot
                    ControlsConflict hit = null;
                    foreach (var c in conflicts)
                    {
                        if ((c.FirstIsHotkey == row.IsHotkey && string.Equals(c.FirstKey, row.Key, StringComparison.OrdinalIgnoreCase) && c.FirstSlot == s) ||
                            (c.SecondIsHotkey == row.IsHotkey && string.Equals(c.SecondKey, row.Key, StringComparison.OrdinalIgnoreCase) && c.SecondSlot == s))
                        {
                            hit = c;
                            break;
                        }
                    }

                    if (hit != null)
                    {
                        bool otherIsHk = (hit.FirstIsHotkey == row.IsHotkey && string.Equals(hit.FirstKey, row.Key, StringComparison.OrdinalIgnoreCase) && hit.FirstSlot == s)
                            ? hit.SecondIsHotkey : hit.FirstIsHotkey;
                        string otherKey = (hit.FirstIsHotkey == row.IsHotkey && string.Equals(hit.FirstKey, row.Key, StringComparison.OrdinalIgnoreCase) && hit.FirstSlot == s)
                            ? hit.SecondKey : hit.FirstKey;
                        string otherLabel = LauncherI18n.Tr(ControlsConfig.GetRowLabel(otherIsHk, otherKey));

                        btns[s].Background = amberBg;
                        btns[s].BorderBrush = amberBorder;
                        btns[s].BorderThickness = new Thickness(1.5);
                        btns[s].Foreground = amberFg;
                        btns[s].ToolTip = string.Format(LauncherI18n.Tr("Conflict: {0} is also bound to {1}"), disp, otherLabel);
                    }
                    else
                    {
                        btns[s].ClearValue(Button.BackgroundProperty);
                        btns[s].ClearValue(Button.BorderBrushProperty);
                        btns[s].BorderThickness = new Thickness(1);
                        if (empty)
                            btns[s].SetResourceReference(Button.ForegroundProperty, "ThMuted");
                        else
                            btns[s].ClearValue(Button.ForegroundProperty);
                        btns[s].ToolTip = empty ? null : LauncherI18n.Tr("Right-click to clear");
                    }
                }
            }

            // Update gamepad slot ComboBox conflict styling & right-click tooltips
            foreach (var gpRow in ControlsConfig.GamepadUiRows)
            {
                ComboBox[] cbs;
                if (!_ctrlGpSlotCombos.TryGetValue(gpRow.Key, out cbs)) continue;
                string[] pair;
                _editingControls.GamepadButtons.TryGetValue(gpRow.Key, out pair);
                for (int s = 0; s < 2; s++)
                {
                    string tok = (pair != null && s < pair.Length) ? (pair[s] ?? "") : "";
                    bool empty = string.IsNullOrEmpty(tok);
                    GamepadConflict gpHit = null;
                    foreach (var c in gpConflicts)
                    {
                        if ((string.Equals(c.FirstKey, gpRow.Key, StringComparison.OrdinalIgnoreCase) && c.FirstSlot == s) ||
                            (string.Equals(c.SecondKey, gpRow.Key, StringComparison.OrdinalIgnoreCase) && c.SecondSlot == s))
                        {
                            gpHit = c;
                            break;
                        }
                    }
                    if (gpHit != null)
                    {
                        string otherKey = (string.Equals(gpHit.FirstKey, gpRow.Key, StringComparison.OrdinalIgnoreCase) && gpHit.FirstSlot == s)
                            ? gpHit.SecondKey : gpHit.FirstKey;
                        string otherLabel = LauncherI18n.Tr(ControlsConfig.GetRowLabel(false, otherKey));
                        string tokLabel = ControlsConfig.FormatGamepadTokenLabel(tok);
                        cbs[s].Background = amberBg;
                        cbs[s].BorderBrush = amberBorder;
                        cbs[s].BorderThickness = new Thickness(1.5);
                        cbs[s].Foreground = amberFg;
                        cbs[s].ToolTip = string.Format(LauncherI18n.Tr("Conflict: {0} is also bound to {1}"), tokLabel, otherLabel);
                    }
                    else
                    {
                        cbs[s].ClearValue(ComboBox.BackgroundProperty);
                        cbs[s].ClearValue(ComboBox.BorderBrushProperty);
                        cbs[s].BorderThickness = new Thickness(1);
                        if (empty)
                            cbs[s].SetResourceReference(ComboBox.ForegroundProperty, "ThMuted");
                        else
                            cbs[s].ClearValue(ComboBox.ForegroundProperty);
                        cbs[s].ToolTip = empty ? null : LauncherI18n.Tr("Right-click to clear");
                    }
                }
            }

            _firstConflictMapKey = null;
            _firstConflictIsGamepad = false;
            if (_controlsConflictBanner != null && _controlsConflictText != null)
            {
                bool showGpFirst = (_controlsMode == 1 && (gpConflicts.Count > 0 || gpR1SelectWarn)) ||
                                   (conflicts.Count == 0 && gpConflicts.Count > 0);
                if (conflicts.Count > 0 || gpConflicts.Count > 0 || r1SelectWarn)
                {
                    _controlsConflictBanner.Background = amberBg;
                    _controlsConflictBanner.BorderBrush = amberBorder;
                    _controlsConflictText.Foreground = amberFg;
                    var msgs = new List<string>();
                    if (showGpFirst && gpConflicts.Count > 0)
                    {
                        var first = gpConflicts[0];
                        _firstConflictMapKey = first.FirstKey;
                        _firstConflictIsGamepad = true;
                        string firstDisp = ControlsConfig.FormatGamepadTokenLabel(first.Token);
                        string l1 = LauncherI18n.Tr(ControlsConfig.GetRowLabel(false, first.FirstKey));
                        string l2 = LauncherI18n.Tr(ControlsConfig.GetRowLabel(false, first.SecondKey));
                        string line = string.Format(LauncherI18n.Tr("Conflict: {0} is also bound to {1}"), firstDisp, l2) + " (" + l1 + ")";
                        if (gpConflicts.Count > 1)
                            line += "  [+" + (gpConflicts.Count - 1) + "]";
                        msgs.Add(line);
                    }
                    else if (conflicts.Count > 0)
                    {
                        var first = conflicts[0];
                        _firstConflictMapKey = (first.FirstIsHotkey ? "H:" : "A:") + first.FirstKey;
                        _firstConflictIsGamepad = false;
                        string firstDisp = first.Input != null ? first.Input.FormatDisplay() : "";
                        string l1 = LauncherI18n.Tr(ControlsConfig.GetRowLabel(first.FirstIsHotkey, first.FirstKey));
                        string l2 = LauncherI18n.Tr(ControlsConfig.GetRowLabel(first.SecondIsHotkey, first.SecondKey));
                        string line = string.Format(LauncherI18n.Tr("Conflict: {0} is also bound to {1}"), firstDisp, l2) + " (" + l1 + ")";
                        if (conflicts.Count > 1)
                            line += "  [+" + (conflicts.Count - 1) + "]";
                        msgs.Add(line);
                    }
                    else if (r1SelectWarn)
                    {
                        if (gpR1SelectWarn)
                        {
                            string[] gpR1;
                            _editingControls.GamepadButtons.TryGetValue("r1", out gpR1);
                            bool hasR1 = gpR1 != null && (!string.IsNullOrEmpty(gpR1[0]) || (gpR1.Length > 1 && !string.IsNullOrEmpty(gpR1[1])));
                            _firstConflictMapKey = hasR1 ? "select" : "r1";
                            _firstConflictIsGamepad = true;
                        }
                        else
                        {
                            _firstConflictMapKey = "H:host_menu";
                            _firstConflictIsGamepad = false;
                        }
                    }
                    if (r1SelectWarn)
                        msgs.Add(LauncherI18n.Tr("Warning: conflicts with the R1+Select menu shortcut."));
                    _controlsConflictText.Text = string.Join("\n", msgs.ToArray());
                    _controlsConflictBanner.ToolTip = LauncherI18n.Tr("Click to jump to the conflicting binding");
                    _controlsConflictBanner.Visibility = Visibility.Visible;
                }
                else
                {
                    _controlsConflictBanner.Visibility = Visibility.Collapsed;
                }
            }
            UpdateSaveButtonDirtyState();
        }

        private void StartBindingCapture(bool isHotkey, string key, string labelKey, int slot)
        {
            if (_bindingCapturePanel == null) return;
            _captureActive = true;
            _captureIsHotkey = isHotkey;
            _captureKey = key;
            _captureSlot = slot;
            _captureArmedAtUtc = DateTime.UtcNow.AddMilliseconds(90);

            if (_captureKicker != null)
                _captureKicker.Text = LauncherI18n.Tr(isHotkey ? "HOTKEYS" : "Controls").ToUpperInvariant();
            if (_captureTitle != null)
                _captureTitle.Text = LauncherI18n.Tr(labelKey) + "  \u2014  " + LauncherI18n.Tr(slot == 0 ? "Slot 1" : "Slot 2");
            if (_capturePrompt != null)
                _capturePrompt.Text = LauncherI18n.Tr(isHotkey
                    ? "Press key or chord (Ctrl/Alt/Shift + key)..."
                    : "Press any key or mouse button...");
            if (_captureHint != null)
                _captureHint.Text = LauncherI18n.Tr("Esc \u2014 cancel   \u00B7   Backspace \u2014 clear");

            _bindingCapturePanel.Visibility = Visibility.Visible;
            UpdateModalFocusState(_bindingCapturePanel, _captureCancelBtn);
            _window.Focus();
        }

        private void EndBindingCapture()
        {
            bool wasVisible = _bindingCapturePanel != null && _bindingCapturePanel.Visibility == Visibility.Visible;
            _captureActive = false;
            if (_bindingCapturePanel != null)
                _bindingCapturePanel.Visibility = Visibility.Collapsed;
            if (wasVisible)
                UpdateModalFocusState();
        }

        private void CommitCapturedBinding(ControlsBinding binding)
        {
            if (!_captureActive || _editingControls == null) return;
            if (_editingControls.SetBinding(_captureIsHotkey, _captureKey, _captureSlot, binding))
                _controlsDirty = true;
            EndBindingCapture();
            RefreshControlsUi();
            UpdateDynamicHotkeysUi();
        }

        private static bool IsSyntheticAltGrLeftControl(int vk, bool extended)
        {
            const int vkControl = 0x11;
            const int vkMenu = 0x12;
            const uint wmKeyDown = 0x0100;
            const uint wmSysKeyDown = 0x0104;
            const uint wmKeyFirst = 0x0100;
            const uint wmKeyLast = 0x0109;
            const uint pmNoRemove = 0x0000;
            if (vk != vkControl || extended) return false;
            NativeMethods.MSG nextMsg;
            uint msgTime = NativeMethods.GetMessageTime();
            if (NativeMethods.PeekMessageW(out nextMsg, IntPtr.Zero, wmKeyFirst, wmKeyLast, pmNoRemove))
            {
                if ((nextMsg.message == wmKeyDown || nextMsg.message == wmSysKeyDown) &&
                    (nextMsg.wParam.ToInt32() & 0xFFFF) == vkMenu &&
                    ((nextMsg.lParam.ToInt64() >> 24) & 1L) != 0L &&
                    nextMsg.time == msgTime)
                {
                    return true;
                }
            }
            return false;
        }

        private IntPtr CaptureWndProcHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (!_captureActive) return IntPtr.Zero;
            const int wmKeyDown = 0x0100;
            const int wmKeyUp = 0x0101;
            const int wmSysKeyDown = 0x0104;
            const int wmSysKeyUp = 0x0105;
            if (msg != wmKeyDown && msg != wmSysKeyDown && msg != wmKeyUp && msg != wmSysKeyUp)
                return IntPtr.Zero;

            int vk = wParam.ToInt32() & 0xFFFF;
            long lp = lParam.ToInt64();
            int scanCode = (int)((lp >> 16) & 0xFF);
            bool extended = ((lp >> 24) & 1L) != 0L;
            bool isRepeat = ((lp >> 30) & 1L) != 0L;
            bool isSynthAltGr = (msg == wmKeyDown || msg == wmSysKeyDown) && IsSyntheticAltGrLeftControl(vk, extended);
            int activeMods = _captureIsHotkey ? ControlsBinding.GetCurrentWin32Modifiers() : ControlsBinding.ModNone;

            ControlsBinding captured;
            bool cancelCapture;
            if (!ControlsBinding.EvaluateWin32CaptureKey(
                    msg, vk, scanCode, extended, isRepeat, _captureIsHotkey, activeMods, isSynthAltGr,
                    out captured, out cancelCapture))
                return IntPtr.Zero;

            handled = true;
            if (cancelCapture)
                EndBindingCapture();
            else if (captured != null)
                CommitCapturedBinding(captured);
            return IntPtr.Zero;
        }

        private void HandleCapturePreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!_captureActive) return;
            e.Handled = true;
            if (e.IsRepeat) return;
            Key actualKey = e.Key;
            if (actualKey == Key.System) actualKey = e.SystemKey;
            else if (actualKey == Key.ImeProcessed) actualKey = e.ImeProcessedKey;
            else if (actualKey == Key.DeadCharProcessed) actualKey = e.DeadCharProcessedKey;

            if (actualKey == Key.Escape)
            {
                EndBindingCapture();
                return;
            }
            if (actualKey == Key.Back)
            {
                CommitCapturedBinding(ControlsBinding.None());
                return;
            }
            if (actualKey == Key.LWin || actualKey == Key.RWin)
                return;
            if (_captureIsHotkey && ControlsBinding.IsWpfModifierKey(actualKey))
                return;

            string sdlName = ControlsBinding.MapWpfKeyToSdlName(actualKey);
            if (string.IsNullOrEmpty(sdlName) || ControlsBinding.IsSdlGuiName(sdlName)) return;

            int mods = ControlsBinding.ModNone;
            if (_captureIsHotkey)
            {
                mods = ControlsBinding.GetCurrentWin32Modifiers();
                if (string.Equals(sdlName, "F4", StringComparison.OrdinalIgnoreCase) && (mods & ControlsBinding.ModAlt) != 0)
                    return;
            }
            CommitCapturedBinding(ControlsBinding.Key(sdlName, mods));
        }

        private static bool IsClickInsideElement(DependencyObject src, DependencyObject target)
        {
            if (src == null || target == null) return false;
            DependencyObject cur = src;
            while (cur != null)
            {
                if (ReferenceEquals(cur, target)) return true;
                cur = VisualTreeHelper.GetParent(cur);
            }
            return false;
        }

        private void HandleCapturePreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (!_captureActive) return;
            var src = e.OriginalSource as DependencyObject;
            if (IsClickInsideElement(src, _captureClearBtn) || IsClickInsideElement(src, _captureCancelBtn))
                return;
            e.Handled = true;
            if (DateTime.UtcNow < _captureArmedAtUtc) return;
            if (_captureIsHotkey) return;

            string mouseTok = null;
            switch (e.ChangedButton)
            {
                case MouseButton.Left: mouseTok = "Mouse1"; break;
                case MouseButton.Middle: mouseTok = "Mouse2"; break;
                case MouseButton.Right: mouseTok = "Mouse3"; break;
                case MouseButton.XButton1: mouseTok = "Mouse4"; break;
                case MouseButton.XButton2: mouseTok = "Mouse5"; break;
            }
            if (!string.IsNullOrEmpty(mouseTok))
                CommitCapturedBinding(ControlsBinding.Mouse(mouseTok));
        }

        private void HandleCapturePreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (!_captureActive) return;
            e.Handled = true;
            if (_captureIsHotkey || e.Delta == 0) return;
            CommitCapturedBinding(e.Delta > 0 ? ControlsBinding.WheelUp() : ControlsBinding.WheelDown());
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
                _window.MinWidth = Math.Min(_window.MinWidth, Math.Max(720.0, Math.Floor(work.Width - 24.0)));
                _window.MinHeight = Math.Min(_window.MinHeight, Math.Max(420.0, Math.Floor(work.Height - 24.0)));
                double maxW = work.Width * 0.92;
                double maxH = work.Height * 0.92;
                double fit = Math.Min(1.0, Math.Min(maxW / _window.Width, maxH / _window.Height));
                if (fit < 1.0)
                {
                    _window.Width = Math.Max(_window.MinWidth, Math.Round(_window.Width * fit));
                    _window.Height = Math.Max(_window.MinHeight, Math.Round(_window.Height * fit));
                }
            }

            string iconPath = System.IO.Path.Combine(_assetsDir, "project-sword.ico");
            if (File.Exists(iconPath))
            {
                using (var iconStream = new FileStream(iconPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    var iconFrame = BitmapFrame.Create(iconStream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                    iconFrame.Freeze();
                    _window.Icon = iconFrame;
                }
            }
            _window.SourceInitialized += (s, e) =>
            {
                ApplyShellIcon();
                if (_hwndSource == null)
                {
                    _hwndSource = PresentationSource.FromVisual(_window) as HwndSource;
                    if (_hwndSource != null) _hwndSource.AddHook(CaptureWndProcHook);
                }
            };
            _window.ContentRendered += (s, e) => ApplyShellIcon();
            _window.Deactivated += (s, e) => { if (_captureActive) EndBindingCapture(); };

            _rootGrid = (Grid)_window.FindName("RootGrid");
            _homeCenterStage = (Grid)_window.FindName("HomeCenterStage");
            _homeBottomBar = (Border)_window.FindName("HomeBottomBar");
            _play = (Button)_window.FindName("Play");
            _playBtnText = (TextBlock)_window.FindName("PlayBtnText");
            _homePresetLabel = (TextBlock)_window.FindName("HomePresetLabel");
            _homePresetPs2 = (Button)_window.FindName("HomePresetPs2");
            _homePresetHd = (Button)_window.FindName("HomePresetHd");
            _homePresetHandheld = (Button)_window.FindName("HomePresetHandheld");
            _homePresetGeoRt = (Button)_window.FindName("HomePresetGeoRt");
            _homePresetToast = (Border)_window.FindName("HomePresetToast");
            _homePresetToastText = (TextBlock)_window.FindName("HomePresetToastText");
            _homePresetUndoBtn = (Button)_window.FindName("HomePresetUndoBtn");
            _settingsBtn = (Button)_window.FindName("Settings");
            _dataSavesBtn = (Button)_window.FindName("DataSavesBtn");
            _minimize = (Button)_window.FindName("Minimize");
            _maximize = (Button)_window.FindName("Maximize");
            _close = (Button)_window.FindName("Close");
            _dragBar = (Border)_window.FindName("DragBar");
            _homeThemeBtn = (Button)_window.FindName("HomeThemeBtn");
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
            _settingsHeaderHotkeys = (TextBlock)_window.FindName("SettingsHeaderHotkeys");
            _settingsNoticeBanner = (Border)_window.FindName("SettingsNoticeBanner");
            _settingsNoticeText = (TextBlock)_window.FindName("SettingsNoticeText");
            _homeHotkeysFooter = (TextBlock)_window.FindName("HomeHotkeysFooter");
            _tabGeneral = (Button)_window.FindName("TabGeneral");
            _tabDisplay = (Button)_window.FindName("TabDisplay");
            _tabGraphics = (Button)_window.FindName("TabGraphics");
            _tabRtUpscaling = (Button)_window.FindName("TabRtUpscaling");
            _tabAudio = (Button)_window.FindName("TabAudio");
            _tabControls = (Button)_window.FindName("TabControls");
            _tabData = (Button)_window.FindName("TabData");
            _presetPs2 = (Button)_window.FindName("PresetPs2");
            _presetHd = (Button)_window.FindName("PresetHd");
            _presetHandheld = (Button)_window.FindName("PresetHandheld");
            _presetGeoRt = (Button)_window.FindName("PresetGeoRt");

            _generalTabView = (ScrollViewer)_window.FindName("GeneralTabView");
            _displayTabView = (ScrollViewer)_window.FindName("DisplayTabView");
            _graphicsTabView = (ScrollViewer)_window.FindName("GraphicsTabView");
            _rtUpscalingTabView = (ScrollViewer)_window.FindName("RtUpscalingTabView");
            _audioTabView = (ScrollViewer)_window.FindName("AudioTabView");
            _controlsTabView = (Grid)_window.FindName("ControlsTabView");
            _controlsBindingsScroll = (ScrollViewer)_window.FindName("ControlsBindingsScroll");
            _dataTabView = (ScrollViewer)_window.FindName("DataTabView");

            _generalOptionsHost = (StackPanel)_window.FindName("GeneralOptionsHost");
            _displayOptionsHost = (StackPanel)_window.FindName("DisplayOptionsHost");
            _graphicsOptionsHost = (StackPanel)_window.FindName("GraphicsOptionsHost");
            _rtUpscalingOptionsHost = (StackPanel)_window.FindName("RtUpscalingOptionsHost");
            _audioOptionsHost = (StackPanel)_window.FindName("AudioOptionsHost");
            _controlsGeneralHost = (StackPanel)_window.FindName("ControlsGeneralHost");
            _controlsBindingsHost = (StackPanel)_window.FindName("ControlsBindingsHost");
            _controlsModeKbmBtn = (Button)_window.FindName("ControlsModeKbmBtn");
            _controlsModeGamepadBtn = (Button)_window.FindName("ControlsModeGamepadBtn");
            _controlsGeneralCard = (Border)_window.FindName("ControlsGeneralCard");
            _controlsGamepadCard = (Border)_window.FindName("ControlsGamepadCard");
            _controlsGamepadHost = (StackPanel)_window.FindName("ControlsGamepadHost");
            _controlsFilterRow = (Grid)_window.FindName("ControlsFilterRow");
            _controlsGamepadBindingsHost = (StackPanel)_window.FindName("ControlsGamepadBindingsHost");
            _controlsSearchBox = (TextBox)_window.FindName("ControlsSearchBox");
            _controlsSearchPlaceholder = (TextBlock)_window.FindName("ControlsSearchPlaceholder");
            _controlsSearchClearBtn = (Button)_window.FindName("ControlsSearchClearBtn");
            _jumpMovement = (Button)_window.FindName("JumpMovement");
            _jumpCombat = (Button)_window.FindName("JumpCombat");
            _jumpQuickSlots = (Button)_window.FindName("JumpQuickSlots");
            _jumpMenu = (Button)_window.FindName("JumpMenu");
            _jumpHotkeys = (Button)_window.FindName("JumpHotkeys");
            _controlsConflictBanner = (Border)_window.FindName("ControlsConflictBanner");
            _controlsConflictText = (TextBlock)_window.FindName("ControlsConflictText");
            _debugOptionsHost = (StackPanel)_window.FindName("DebugOptionsHost");
            _debugEnvBox = (TextBox)_window.FindName("DebugEnvBox");
            _optionsHint = (TextBlock)_window.FindName("OptionsHint");
            _upscalerStatusText = (TextBlock)_window.FindName("UpscalerStatusText");
            _upscalerProgressPanel = (StackPanel)_window.FindName("UpscalerProgressPanel");
            _upscalerProgressBar = (ProgressBar)_window.FindName("UpscalerProgressBar");
            _upscalerProgressDetail = (TextBlock)_window.FindName("UpscalerProgressDetail");
            _cancelUpscalerDownloadBtn = (Button)_window.FindName("CancelUpscalerDownloadBtn");
            _downloadFsrBtn = (Button)_window.FindName("DownloadFsrBtn");
            _downloadDlssBtn = (Button)_window.FindName("DownloadDlssBtn");
            _openUpscalersFolderBtn = (Button)_window.FindName("OpenUpscalersFolderBtn");
            _removeUpscalersBtn = (Button)_window.FindName("RemoveUpscalersBtn");
            _texGenCard = (Border)_window.FindName("TexGenCard");
            _texGenTitle = (TextBlock)_window.FindName("TexGenTitle");
            _texGenStatusText = (TextBlock)_window.FindName("TexGenStatusText");
            _texGenPresetLabel = (TextBlock)_window.FindName("TexGenPresetLabel");
            _texGenScopeLabel = (TextBlock)_window.FindName("TexGenScopeLabel");
            _texGenHudLabel = (TextBlock)_window.FindName("TexGenHudLabel");
            _texGenHudState = (TextBlock)_window.FindName("TexGenHudState");
            _texGenProgressDetail = (TextBlock)_window.FindName("TexGenProgressDetail");
            _texGenPresetCombo = (ComboBox)_window.FindName("TexGenPresetCombo");
            _texGenScopeCombo = (ComboBox)_window.FindName("TexGenScopeCombo");
            _texGenHudToggle = (CheckBox)_window.FindName("TexGenHudToggle");
            _texGenProgressPanel = (StackPanel)_window.FindName("TexGenProgressPanel");
            _texGenProgressBar = (ProgressBar)_window.FindName("TexGenProgressBar");
            _texGenGenerateBtn = (Button)_window.FindName("TexGenGenerateBtn");
            _texGenDownloadModelBtn = (Button)_window.FindName("TexGenDownloadModelBtn");
            _texGenOpenFolderBtn = (Button)_window.FindName("TexGenOpenFolderBtn");
            _texGenRemovePackBtn = (Button)_window.FindName("TexGenRemovePackBtn");
            _texGenPauseBtn = (Button)_window.FindName("TexGenPauseBtn");
            _texGenCancelBtn = (Button)_window.FindName("TexGenCancelBtn");
            if (_texGenHudToggle != null)
            {
                _texGenHudToggle.Checked += (s, e) => UpdateTexGenHudStateLabel();
                _texGenHudToggle.Unchecked += (s, e) => UpdateTexGenHudStateLabel();
            }
            _hidePlaying = (CheckBox)_window.FindName("HidePlaying");
            _hidePlayingLabel = (TextBlock)_window.FindName("HidePlayingLabel");
            _hidePlayingState = (TextBlock)_window.FindName("HidePlayingState");
            if (_hidePlaying != null)
            {
                _hidePlaying.Checked += (s, e) => { UpdateHidePlayingStateLabel(); UpdateSaveButtonDirtyState(); };
                _hidePlaying.Unchecked += (s, e) => { UpdateHidePlayingStateLabel(); UpdateSaveButtonDirtyState(); };
            }

            _dataInstallHeader = (TextBlock)_window.FindName("DataInstallHeader");
            _dataInstallDesc = (TextBlock)_window.FindName("DataInstallDesc");
            _regionSelectLabel = (TextBlock)_window.FindName("RegionSelectLabel");
            _regionStatusText = (TextBlock)_window.FindName("RegionStatusText");
            _regionCombo = (ComboBox)_window.FindName("RegionCombo");
            _dataSavesHeader = (TextBlock)_window.FindName("DataSavesHeader");
            _dataSavesDesc = (TextBlock)_window.FindName("DataSavesDesc");
            _upscalerLibsTitle = (TextBlock)_window.FindName("UpscalerLibsTitle");
            _customEnvHeader = (TextBlock)_window.FindName("CustomEnvHeader");
            _installKicker = (TextBlock)_window.FindName("InstallKicker");
            _installTitle = (TextBlock)_window.FindName("InstallTitle");
            _installDesc = (TextBlock)_window.FindName("InstallDesc");
            _installSupportedRun = (Run)_window.FindName("InstallSupportedRun");
            _importKicker = (TextBlock)_window.FindName("ImportKicker");
            _importTitle = (TextBlock)_window.FindName("ImportTitle");
            _importDesc = (TextBlock)_window.FindName("ImportDesc");
            _importTargetLabel = (TextBlock)_window.FindName("ImportTargetLabel");
            _importTargetCombo = (ComboBox)_window.FindName("ImportTargetCombo");
            _installGame = (Button)_window.FindName("InstallGame");
            _installFolder = (Button)_window.FindName("InstallFolder");
            _importSaves = (Button)_window.FindName("ImportSaves");
            _backupSavesBtn = (Button)_window.FindName("BackupSavesBtn");
            _savesBtn = (Button)_window.FindName("Saves");
            _openConfigBtn = (Button)_window.FindName("OpenConfigBtn");
            _screenshotsBtn = (Button)_window.FindName("ScreenshotsBtn");
            _clearCacheBtn = (Button)_window.FindName("ClearCacheBtn");
            _worldCacheHeader = (TextBlock)_window.FindName("WorldCacheHeader");
            _worldCacheDesc = (TextBlock)_window.FindName("WorldCacheDesc");
            _worldCacheStatusText = (TextBlock)_window.FindName("WorldCacheStatusText");
            _rebuildWorldCacheBtn = (Button)_window.FindName("RebuildWorldCacheBtn");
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
            _cardSysRows = (StackPanel)_window.FindName("CardSysRows");
            _cardGpuTitle = (TextBlock)_window.FindName("CardGpuTitle");
            _cardGpuRows = (StackPanel)_window.FindName("CardGpuRows");
            _cardRenTitle = (TextBlock)_window.FindName("CardRenTitle");
            _cardRenRows = (StackPanel)_window.FindName("CardRenRows");
            _cardRtTitle = (TextBlock)_window.FindName("CardRtTitle");
            _cardRtRows = (StackPanel)_window.FindName("CardRtRows");
            _compatReport = (TextBox)_window.FindName("CompatReport");
            _copyCompatReport = (Button)_window.FindName("CopyCompatReport");
            _compatOpenLogsBtn = (Button)_window.FindName("CompatOpenLogsBtn");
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
            _bindingCapturePanel = (Grid)_window.FindName("BindingCapturePanel");
            _captureKicker = (TextBlock)_window.FindName("CaptureKicker");
            _captureTitle = (TextBlock)_window.FindName("CaptureTitle");
            _capturePrompt = (TextBlock)_window.FindName("CapturePrompt");
            _captureHint = (TextBlock)_window.FindName("CaptureHint");
            _captureClearBtn = (Button)_window.FindName("CaptureClearBtn");
            _captureCancelBtn = (Button)_window.FindName("CaptureCancelBtn");
            _busyPanel = (Grid)_window.FindName("BusyPanel");
            _sessionText = (TextBlock)_window.FindName("SessionText");
            _progressHint = (TextBlock)_window.FindName("ProgressHint");
            _installProgress = (ProgressBar)_window.FindName("InstallProgress");
            _cancelInstallBtn = (Button)_window.FindName("CancelInstallBtn");
            _crashPanel = (Grid)_window.FindName("CrashPanel");
            _crashKicker = (TextBlock)_window.FindName("CrashKicker");
            _crashTitle = (TextBlock)_window.FindName("CrashTitle");
            _crashExitText = (TextBlock)_window.FindName("CrashExitText");
            _crashLogBox = (Border)_window.FindName("CrashLogBox");
            _crashErrTail = (TextBox)_window.FindName("CrashErrTail");
            _crashOpenLogsBtn = (Button)_window.FindName("CrashOpenLogsBtn");
            _crashCloseBtn = (Button)_window.FindName("CrashCloseBtn");
            _dropOverlay = (Grid)_window.FindName("DropOverlay");
            _dropOverlayTitle = (TextBlock)_window.FindName("DropOverlayTitle");
            _dropOverlayText = (TextBlock)_window.FindName("DropOverlayText");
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
                SyncFromRunnerIni();
                _settings["PS2X_LANG"] = code;
                _editIntent["PS2X_LANG"] = code;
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
                if (!ShowHdPackUi && IsHdPackKey(spec.Key)) continue;
                StackPanel host = spec.Tab == "General" ? _generalOptionsHost :
                                  spec.Tab == "Graphics" ? _graphicsOptionsHost :
                                  spec.Tab == "RtUpscaling" ? _rtUpscalingOptionsHost :
                                  spec.Tab == "Audio" ? _audioOptionsHost :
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
                        capturedLbl.Foreground = BrushFromHex(_isDarkTheme ? "#F5DFB0" : "#182230");
                        syncingToggle = false;
                    };
                    toggle.Unchecked += (s, e) =>
                    {
                        if (syncingToggle) return;
                        syncingToggle = true;
                        capturedCombo.SelectedIndex = 0;
                        capturedLbl.Text = LauncherI18n.Tr(capturedSpec.Shown[0]);
                        capturedLbl.Foreground = BrushFromHex(_isDarkTheme ? "#8491A3" : "#7B7265");
                        syncingToggle = false;
                    };
                    combo.SelectionChanged += (s, e) =>
                    {
                        if (syncingToggle) return;
                        syncingToggle = true;
                        bool on = capturedCombo.SelectedIndex == 1;
                        capturedToggle.IsChecked = on;
                        capturedLbl.Text = LauncherI18n.Tr(capturedSpec.Shown[on ? 1 : 0]);
                        capturedLbl.Foreground = BrushFromHex(_isDarkTheme ? (on ? "#F5DFB0" : "#8491A3") : (on ? "#182230" : "#7B7265"));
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
                    var toggleLabelStack = AddFlatOptionRow(host, spec.Label, spec.Description, rowRight, !string.IsNullOrEmpty(spec.Section) || isFirst, spec.Key);
                    if (spec.Key == "PS2X_PT_MODE")
                    {
                        _rtHardwareNote = new TextBlock
                        {
                            Text = LauncherI18n.Tr("Active GPU does not report Vulkan Ray Tracing support."),
                            FontSize = 11,
                            FontStyle = FontStyles.Italic,
                            TextWrapping = TextWrapping.Wrap,
                            Margin = new Thickness(0, 3, 0, 0),
                            Visibility = Visibility.Collapsed
                        };
                        _rtHardwareNote.SetResourceReference(TextBlock.ForegroundProperty, "ThAccentGold");
                        toggleLabelStack.Children.Add(_rtHardwareNote);
                    }
                }
                else
                {
                    var labelStack = AddFlatOptionRow(host, spec.Label, spec.Description, combo, !string.IsNullOrEmpty(spec.Section) || isFirst, spec.Key);
                    if (spec.Key == "PS2X_UPSCALER")
                    {
                        _upscalerHardwareNote = new TextBlock
                        {
                            Text = LauncherI18n.Tr("NVIDIA DLSS requires an NVIDIA RTX GPU (AMD FSR works on all GPUs)."),
                            FontSize = 11,
                            FontStyle = FontStyles.Italic,
                            TextWrapping = TextWrapping.Wrap,
                            Margin = new Thickness(0, 3, 0, 0),
                            Visibility = Visibility.Collapsed
                        };
                        _upscalerHardwareNote.SetResourceReference(TextBlock.ForegroundProperty, "ThAccentGold");
                        labelStack.Children.Add(_upscalerHardwareNote);
                    }
                    else if (spec.Key == "PS2X_FRAME_GEN")
                    {
                        _fgHardwareNote = new TextBlock
                        {
                            Text = LauncherI18n.Tr("Requires NVIDIA RTX 40+ on Windows."),
                            FontSize = 11,
                            FontStyle = FontStyles.Italic,
                            TextWrapping = TextWrapping.Wrap,
                            Margin = new Thickness(0, 3, 0, 0),
                            Visibility = Visibility.Collapsed
                        };
                        _fgHardwareNote.SetResourceReference(TextBlock.ForegroundProperty, "ThAccentGold");
                        labelStack.Children.Add(_fgHardwareNote);
                    }
                }
                var capturedRowSpec = spec;
                combo.SelectionChanged += (s, e) => { if (!_updatingAvailability) OnUserOptionChanged(capturedRowSpec); };

                if (spec.Key == "PS2X_GS_BACKEND")
                {
                    _gpuCombo = new ComboBox();
                    AutomationProperties.SetName(_gpuCombo, "Graphics adapter (GPU)");
                    _gpuCombo.Items.Add(new ComboBoxItem { Content = LauncherI18n.Tr("Auto (Recommended)") });
                    SyncGpuComboSelection();
                    _gpuCombo.SelectionChanged += (s, e) =>
                    {
                        if (_syncingGpuCombo || _updatingAvailability) return;
                        if (_gpuCombo.SelectedIndex >= 0 && _gpuCombo.SelectedIndex < _gpuValues.Count)
                        {
                            string pickedGpu = _gpuValues[_gpuCombo.SelectedIndex];
                            if (!string.Equals(pickedGpu, _lastProbedGpu, StringComparison.OrdinalIgnoreCase))
                                ProbeAvailableGpusAsync(pickedGpu);
                        }
                        UpdateSaveButtonDirtyState();
                    };
                    AddFlatOptionRow(host, "Graphics adapter (GPU)", "Choose which Vulkan GPU runs Geo renderer and paraLLEl-GS.", _gpuCombo, false);
                }

                if (spec.Key == "PS2X_TESSELLATION")
                {
                    _graphicsWorldCacheStatusText = new TextBlock
                    {
                        Text = LauncherI18n.Tr("Checking..."),
                        FontFamily = (FontFamily)_window.FindResource("FontMono"),
                        FontSize = 12,
                        FontWeight = FontWeights.SemiBold,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, 0, 12, 0)
                    };
                    _graphicsWorldCacheRebuildBtn = new Button
                    {
                        Content = LauncherI18n.Tr("Rebuild"),
                        Style = (Style)_window.FindResource("ModalActionButton"),
                        Height = 30,
                        MinWidth = 88,
                        FontSize = 12.5,
                        Margin = new Thickness(0)
                    };
                    AutomationProperties.SetName(_graphicsWorldCacheRebuildBtn, "Rebuild World Tessellation Cache");
                    _graphicsWorldCacheRebuildBtn.Click += (s, e) => RebuildWorldTessellationCache();
                    var wcRight = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    wcRight.Children.Add(_graphicsWorldCacheStatusText);
                    wcRight.Children.Add(_graphicsWorldCacheRebuildBtn);
                    AddFlatOptionRow(host, "World tessellation cache", "Rebuild the local world tessellation cache from your game disc.", wcRight, false);
                }
            }

            if (_homeThemeBtn != null)
            {
                _homeThemeBtn.Click += (s, e) =>
                {
                    SyncFromRunnerIni();
                    string cur = _settings.ContainsKey("PS2X_THEME") ? _settings["PS2X_THEME"] : "auto";
                    string next = cur == "auto" ? "light" : cur == "light" ? "dark" : "auto";
                    _settings["PS2X_THEME"] = next;
                    _editIntent["PS2X_THEME"] = next;
                    if (_optionControls.ContainsKey("PS2X_THEME"))
                    {
                        _syncingThemeCombo = true;
                        _optionControls["PS2X_THEME"].SelectedIndex = next == "light" ? 1 : next == "dark" ? 2 : 0;
                        _syncingThemeCombo = false;
                    }
                    ApplyTheme();
                    try { SavePreferences(); } catch { }
                };
            }
            if (_optionControls.ContainsKey("PS2X_THEME"))
            {
                _optionControls["PS2X_THEME"].SelectionChanged += (s, e) =>
                {
                    if (_syncingThemeCombo || _updatingAvailability) return;
                    int idx = _optionControls["PS2X_THEME"].SelectedIndex;
                    if (idx < 0 || idx > 2) return;
                    string previewMode = idx == 1 ? "light" : idx == 2 ? "dark" : "auto";
                    ApplyTheme(previewMode);
                };
            }

            if (_optionControls.ContainsKey("PS2X_LANG"))
            {
                _optionControls["PS2X_LANG"].SelectionChanged += (s, e) =>
                {
                    if (_syncingLangCombo || _updatingAvailability) return;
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
            if (_openUpscalersFolderBtn != null) _openUpscalersFolderBtn.Click += delegate { OpenUpscalersFolder(); };
            if (_removeUpscalersBtn != null) _removeUpscalersBtn.Click += delegate { RemoveInstalledUpscalers(); };
            if (_cancelUpscalerDownloadBtn != null) _cancelUpscalerDownloadBtn.Click += delegate { CancelUpscalerDownload(); };
            UpdateUpscalerStatus();

            if (_texGenGenerateBtn != null) _texGenGenerateBtn.Click += delegate { StartTexGenRun(); };
            if (_texGenDownloadModelBtn != null) _texGenDownloadModelBtn.Click += delegate { StartTexGenModelDownload(); };
            if (_texGenOpenFolderBtn != null) _texGenOpenFolderBtn.Click += delegate { OpenHdPacksFolder(); };
            if (_texGenRemovePackBtn != null) _texGenRemovePackBtn.Click += delegate { RemoveHdPack(); };
            if (_texGenPauseBtn != null) _texGenPauseBtn.Click += delegate { ToggleTexGenPause(); };
            if (_texGenCancelBtn != null) _texGenCancelBtn.Click += delegate { CancelTexGen(); };
            PopulateTexGenCombos();
            UpdateTexGenHudStateLabel();
            UpdateTexGenStatus();

            BuildControlsTab();

            if (_controlsModeKbmBtn != null) _controlsModeKbmBtn.Click += (s, e) => SetControlsMode(0);
            if (_controlsModeGamepadBtn != null) _controlsModeGamepadBtn.Click += (s, e) => SetControlsMode(1);
            if (_controlsSearchBox != null) _controlsSearchBox.TextChanged += (s, e) => ApplyControlsSearchFilter();
            if (_controlsSearchClearBtn != null) _controlsSearchClearBtn.Click += (s, e) => { if (_controlsSearchBox != null) _controlsSearchBox.Text = ""; };
            if (_jumpMovement != null) _jumpMovement.Click += (s, e) => JumpToControlsSection("MOVEMENT & AIM");
            if (_jumpCombat != null) _jumpCombat.Click += (s, e) => JumpToControlsSection("COMBAT");
            if (_jumpQuickSlots != null) _jumpQuickSlots.Click += (s, e) => JumpToControlsSection("QUICK SLOTS");
            if (_jumpMenu != null) _jumpMenu.Click += (s, e) => JumpToControlsSection("MENU & MAP");
            if (_jumpHotkeys != null) _jumpHotkeys.Click += (s, e) => JumpToControlsSection("HOTKEYS");
            if (_controlsConflictBanner != null) _controlsConflictBanner.MouseLeftButtonUp += (s, e) => ScrollToFirstConflict();
            if (_captureClearBtn != null) _captureClearBtn.Click += (s, e) => CommitCapturedBinding(ControlsBinding.None());
            if (_captureCancelBtn != null) _captureCancelBtn.Click += (s, e) => EndBindingCapture();
            if (_regionCombo != null) _regionCombo.SelectionChanged += (s, e) => UpdateSaveButtonDirtyState();
            if (_debugEnvBox != null) _debugEnvBox.TextChanged += (s, e) => UpdateSaveButtonDirtyState();

            _tabGeneral.Click += (s, e) => SelectSettingsTab(0);
            _tabDisplay.Click += (s, e) => SelectSettingsTab(1);
            _tabGraphics.Click += (s, e) => SelectSettingsTab(2);
            _tabRtUpscaling.Click += (s, e) => SelectSettingsTab(3);
            _tabAudio.Click += (s, e) => SelectSettingsTab(4);
            _tabControls.Click += (s, e) => SelectSettingsTab(5);
            _tabData.Click += (s, e) => SelectSettingsTab(6);

            _presetPs2.Click += (s, e) => ApplyPresetToControls("ps2");
            _presetHd.Click += (s, e) => ApplyPresetToControls("hd");
            _presetHandheld.Click += (s, e) => ApplyPresetToControls("handheld");
            _presetGeoRt.Click += (s, e) => { if (ConfirmGeoRtPresetIfNeeded()) ApplyPresetToControls("geort"); };

            if (_homePresetPs2 != null) _homePresetPs2.Click += (s, e) => ApplyHomePreset("ps2");
            if (_homePresetHd != null) _homePresetHd.Click += (s, e) => ApplyHomePreset("hd");
            if (_homePresetHandheld != null) _homePresetHandheld.Click += (s, e) => ApplyHomePreset("handheld");
            if (_homePresetGeoRt != null) _homePresetGeoRt.Click += (s, e) => ApplyHomePreset("geort");
            if (_homePresetUndoBtn != null) _homePresetUndoBtn.Click += (s, e) => UndoHomePreset();

            _resetDefaults.Click += (s, e) =>
            {
                var choice = MessageBox.Show(
                    _window,
                    LauncherI18n.Tr("Choose what to reset to defaults:\r\n\r\nYes — Reset Video & Audio only (keeps Language, Theme, GPU, Debug env & Controls)\r\nNo — Reset Everything (also resets Language, Theme, GPU, Debug env and deletes custom controls.ini)\r\nCancel — Keep current settings"),
                    LauncherI18n.Tr("Reset to Defaults — Project Geo-Fortress"),
                    MessageBoxButton.YesNoCancel,
                    MessageBoxImage.Warning);
                if (choice == MessageBoxResult.Cancel) return;

                bool fullReset = (choice == MessageBoxResult.No);
                _pendingResetDefaults = true;
                _pendingResetFull = fullReset;
                HideSettingsNotice();
                if (_editIntent.Count == 0)
                    ResetEditIntentFromSaved();

                foreach (var spec in OptionSpecs)
                {
                    if (!ShowHdPackUi && IsHdPackKey(spec.Key)) continue;
                    if (!fullReset && (spec.Key == "PS2X_LANG" || spec.Key == "PS2X_THEME"))
                        continue;
                    _editIntent[spec.Key] = spec.Default;
                }

                if (fullReset)
                {
                    _syncingLangCombo = true;
                    _syncingThemeCombo = true;
                    try
                    {
                        if (_homeLangCombo != null) _homeLangCombo.SelectedIndex = 0;
                        _hidePlaying.IsChecked = true;
                        _debugEnvBox.Text = "";
                        if (_gpuCombo != null)
                        {
                            _syncingGpuCombo = true;
                            try { _gpuCombo.SelectedIndex = 0; } finally { _syncingGpuCombo = false; }
                        }
                    }
                    finally
                    {
                        _syncingLangCombo = false;
                        _syncingThemeCombo = false;
                    }
                    if (!string.Equals(_lastProbedGpu, "auto", StringComparison.OrdinalIgnoreCase))
                        ProbeAvailableGpusAsync("auto");
                    _editingControls = ControlsConfig.MakePreset("classic");
                    _controlsDirty = false;
                    LauncherI18n.SetLangSetting("auto");
                    ApplyLocalization();
                    ApplyTheme("light");
                    UpdateHidePlayingStateLabel();
                    RefreshControlsUi();
                    UpdateDynamicHotkeysUi();
                }
                UpdateOptionAvailability();
                ShowSettingsNotice(LauncherI18n.Tr(fullReset
                    ? "All settings reset to defaults (click Save to apply)."
                    : "Video & Audio settings reset to defaults (click Save to apply)."));
            };

            ResetEditIntentFromSaved();
            UpdateOptionAvailability();

            if (_regionSwitchBtn != null)
            {
                _regionSwitchBtn.Click += (s, e) =>
                {
                    if (!(IsRegionInstalled(false) && IsRegionInstalled(true))) return;
                    SyncFromRunnerIni();
                    _selectedRegion = ResolveActiveIsJp() ? "us" : "jp";
                    try { SavePreferences(); } catch { }
                    UpdateReadyStatus();
                };
            }

            _play.Click += (s, e) => StartGame();
            _settingsBtn.Click += (s, e) => OpenSettingsModal(0);
            _dataSavesBtn.Click += (s, e) => OpenSettingsModal(6);
            _installGame.Click += (s, e) => { if (ConfirmLeaveSettings()) PickAndInstallImage(); };
            _installFolder.Click += (s, e) => { if (ConfirmLeaveSettings()) PickAndInstallFolder(); };
            _pickDiscImage.Click += (s, e) => PickAndInstallImage();
            _pickDiscFolder.Click += (s, e) => PickAndInstallFolder();
            _cancelInstallSource.Click += (s, e) => { _installSourcePanel.Visibility = Visibility.Collapsed; UpdateModalFocusState(); };
            if (_cancelInstallBtn != null)
            {
                _cancelInstallBtn.Click += (s, e) =>
                {
                    var cts = _installCts;
                    if (cts != null)
                    {
                        _cancelInstallBtn.IsEnabled = false;
                        try { cts.Cancel(); } catch { }
                    }
                    var bcts = _worldBakeCts;
                    if (bcts != null)
                    {
                        _cancelInstallBtn.IsEnabled = false;
                        if (_sessionText != null) _sessionText.Text = LauncherI18n.Tr("Cancelling...");
                        try { bcts.Cancel(); } catch { }
                    }
                };
            }

            _importSaves.Click += (s, e) =>
            {
                if (_busy) return;
                if (!ConfirmLeaveSettings()) return;
                _importSavePanel.Visibility = Visibility.Visible;
                UpdateModalFocusState(_importSavePanel, _pickSaveFile);
            };
            _cancelImportSave.Click += (s, e) =>
            {
                _importSavePanel.Visibility = Visibility.Collapsed;
                if (_settingsSessionOpen) _settingsPanel.Visibility = Visibility.Visible;
                UpdateModalFocusState();
            };
            _pickSaveFile.Click += (s, e) =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog
                {
                    Title = LauncherI18n.Tr("Select a PS2 / PCSX2 Memory Card or Save File (SLUS-21567 / SLPM-66646)"),
                    Filter = "All supported PS2 saves (*.ps2;*.psu;*.mcd;*.bin)|*.ps2;*.psu;*.mcd;*.bin|All files (*.*)|*.*"
                };
                if (dlg.ShowDialog(_window) == true) ImportPs2SavesFromPath(dlg.FileName, GetSelectedImportTargetSlot());
            };
            _pickSaveFolder.Click += (s, e) =>
            {
                string picked = PickFolderModern(LauncherI18n.Tr("Select a PCSX2 Folder Memory Card or a BASLUS-21567 / BISLPM-66646 save folder"));
                if (!string.IsNullOrEmpty(picked)) ImportPs2SavesFromPath(picked, GetSelectedImportTargetSlot());
            };

            _saveSettings.Click += (s, e) => CommitAndCloseSettings();
            _cancelSettings.Click += (s, e) => ConfirmLeaveSettings();

            _logsBtn.Click += (s, e) => { Directory.CreateDirectory(_dataDir); Process.Start(new ProcessStartInfo("explorer.exe", QuoteWindowsArg(_dataDir)) { UseShellExecute = true }); };
            if (_backupSavesBtn != null) _backupSavesBtn.Click += (s, e) => BackupSavesZip();
            if (_openConfigBtn != null) _openConfigBtn.Click += (s, e) => OpenConfigFolder();
            _savesBtn.Click += (s, e) =>
            {
                string cards = GetSaveCardRoot();
                Directory.CreateDirectory(cards);
                Process.Start(new ProcessStartInfo("explorer.exe", QuoteWindowsArg(cards)) { UseShellExecute = true });
            };
            _screenshotsBtn.Click += (s, e) =>
            {
                string dir = GetScreenshotsDir();
                Directory.CreateDirectory(dir);
                Process.Start(new ProcessStartInfo("explorer.exe", QuoteWindowsArg(dir)) { UseShellExecute = true });
            };
            _clearCacheBtn.Click += (s, e) => ClearShaderCache();
            if (_rebuildWorldCacheBtn != null) _rebuildWorldCacheBtn.Click += (s, e) => RebuildWorldTessellationCache();
            _runCompatFromDataBtn.Click += (s, e) => { if (ConfirmLeaveSettings()) RunSystemCompatibilityCheck(); };

            _repoLink.RequestNavigate += (s, e) => { Process.Start(new ProcessStartInfo(_repoUrl) { UseShellExecute = true }); e.Handled = true; };
            if (_underRecompLauncher)
            {
                _checkUpdatesLink.Inlines.Clear();
                _checkUpdatesLink.Inlines.Add(LauncherI18n.Tr("Managed by RecompLauncher"));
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
            _window.Closing += (s, e) =>
            {
                if (_texGenBusy)
                {
                    if (MessageBox.Show(_window,
                        LauncherI18n.Tr("A texture pack generation or model download is in progress. Cancel and close the launcher?"),
                        "Project Geo-Fortress", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                    {
                        e.Cancel = true;
                        return;
                    }
                }
                if (_upscalerDownloading)
                {
                    if (MessageBox.Show(_window,
                        LauncherI18n.Tr("An upscaler download is in progress. Cancel the download and close the launcher?"),
                        "Project Geo-Fortress", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                    {
                        e.Cancel = true;
                        return;
                    }
                }
                if (_busy)
                {
                    bool isInstalling = _installCts != null;
                    bool isWorldBaking = _worldBakeBusy || _worldBakeCts != null;
                    string msg = LauncherI18n.Tr(isWorldBaking
                        ? "World tessellation cache build is in progress. Cancel and close the launcher?"
                        : (isInstalling
                            ? "A disc installation is in progress. Cancel the installation and close the launcher?"
                            : "The game is currently running. Close the launcher anyway?"));
                    if (MessageBox.Show(_window, msg, "Project Geo-Fortress", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                    {
                        e.Cancel = true;
                        return;
                    }
                }
                if (_settingsSessionOpen && !ConfirmLeaveSettings())
                {
                    e.Cancel = true;
                    return;
                }
                CancelUpscalerDownload();
                CancelTexGen();
                var icts = _installCts;
                if (icts != null) { try { icts.Cancel(); } catch { } }
                var wbcts = _worldBakeCts;
                if (wbcts != null) { try { wbcts.Cancel(); } catch { } }

                // M-P2-18: Flush reverse settings sync if closing while a game session is active.
                string runningExe = _activeGameRunnerExe;
                if (!string.IsNullOrEmpty(runningExe))
                {
                    try { SyncRunnerIniToRuntime(runningExe); } catch { }
                    try { SyncRuntimeSettingsToExternal(); } catch { }
                }

                // M-P1-16: Bounded wait (<= 5s total) for active background workers to terminate children & delete temp files.
                var waitSw = Stopwatch.StartNew();
                var doneEvents = new[] { _worldBakeDoneEvent, _installDoneEvent, _upscalerDoneEvent, _texGenDoneEvent };
                foreach (var ev in doneEvents)
                {
                    int remMs = 5000 - (int)waitSw.ElapsedMilliseconds;
                    if (remMs <= 0) break;
                    try { ev.Wait(remMs); } catch { }
                }
            };
            _window.StateChanged += (s, e) =>
            {
                bool isMax = _window.WindowState == WindowState.Maximized;
                _maximize.Content = isMax ? "\u2750" : "\u25A1";
                _rootGrid.Margin = isMax ? new Thickness(7) : new Thickness(0);
            };
            _dragBar.MouseLeftButtonDown += HandleDragStripMouseDown;

            _systemCheckLink.Click += (s, e) => RunSystemCompatibilityCheck();
            _rerunCompatBtn.Click += (s, e) => RunSystemCompatibilityCheck();
            _closeCompat.Click += (s, e) => { _compatPanel.Visibility = Visibility.Collapsed; UpdateModalFocusState(); };
            if (_compatOpenLogsBtn != null) _compatOpenLogsBtn.Click += (s, e) => { Directory.CreateDirectory(_dataDir); Process.Start(new ProcessStartInfo("explorer.exe", QuoteWindowsArg(_dataDir)) { UseShellExecute = true }); };
            if (_crashOpenLogsBtn != null) _crashOpenLogsBtn.Click += (s, e) => { Directory.CreateDirectory(_dataDir); Process.Start(new ProcessStartInfo("explorer.exe", QuoteWindowsArg(_dataDir)) { UseShellExecute = true }); };
            if (_crashCloseBtn != null) _crashCloseBtn.Click += (s, e) => { if (_crashPanel != null) _crashPanel.Visibility = Visibility.Collapsed; UpdateModalFocusState(); };
            _copyCompatReport.Click += (s, e) =>
            {
                try
                {
                    Clipboard.SetText(_compatReport.Text ?? "");
                    _copyCompatReport.Content = LauncherI18n.Tr("Copied!");
                    if (_copiedResetTimer == null)
                    {
                        _copiedResetTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                        _copiedResetTimer.Tick += (ts, te) =>
                        {
                            _copiedResetTimer.Stop();
                            if (_copyCompatReport != null) _copyCompatReport.Content = LauncherI18n.Tr("Copy Full Report");
                        };
                    }
                    _copiedResetTimer.Stop();
                    _copiedResetTimer.Start();
                }
                catch { }
            };

            // Drag-and-Drop disc install or PS2 save import
            _window.PreviewDragEnter += (s, e) => HandleWindowDragOver(e);
            _window.PreviewDragOver += (s, e) => HandleWindowDragOver(e);
            _window.PreviewDragLeave += (s, e) => { if (_dropOverlay != null) _dropOverlay.Visibility = Visibility.Collapsed; };
            _window.PreviewDrop += (s, e) => HandleWindowDrop(e);

            _window.PreviewKeyDown += (s, e) =>
            {
                if (_captureActive)
                {
                    HandleCapturePreviewKeyDown(s, e);
                    return;
                }
                if (_settingsPanel != null && _settingsPanel.Visibility == Visibility.Visible)
                {
                    if (e.Key == Key.Escape && _controlsSearchBox != null && _controlsSearchBox.IsKeyboardFocusWithin && !string.IsNullOrEmpty(_controlsSearchBox.Text))
                    {
                        _controlsSearchBox.Text = "";
                        e.Handled = true;
                        return;
                    }
                    bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
                    if (ctrl && e.Key == Key.S)
                    {
                        CommitAndCloseSettings();
                        e.Handled = true;
                        return;
                    }
                    if (ctrl && e.Key == Key.Tab)
                    {
                        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
                        int nextTab = (_currentSettingsTab + (shift ? 6 : 1)) % 7;
                        SelectSettingsTab(nextTab);
                        e.Handled = true;
                        return;
                    }
                }
            };
            _window.PreviewMouseDown += HandleCapturePreviewMouseDown;
            _window.PreviewMouseWheel += HandleCapturePreviewMouseWheel;

            _window.KeyDown += (s, e) =>
            {
                if (_captureActive) return;
                if (e.Key == Key.Escape)
                {
                    if (_crashPanel != null && _crashPanel.Visibility == Visibility.Visible)
                    {
                        _crashPanel.Visibility = Visibility.Collapsed;
                        UpdateModalFocusState();
                        e.Handled = true;
                    }
                    else if (_busyPanel != null && _busyPanel.Visibility == Visibility.Visible)
                    {
                        e.Handled = true;
                    }
                    else if (_importSavePanel.Visibility == Visibility.Visible)
                    {
                        _importSavePanel.Visibility = Visibility.Collapsed;
                        if (_settingsSessionOpen) _settingsPanel.Visibility = Visibility.Visible;
                        UpdateModalFocusState();
                        e.Handled = true;
                    }
                    else if (_installSourcePanel.Visibility == Visibility.Visible)
                    {
                        _installSourcePanel.Visibility = Visibility.Collapsed;
                        UpdateModalFocusState();
                        e.Handled = true;
                    }
                    else if (_compatPanel.Visibility == Visibility.Visible)
                    {
                        _compatPanel.Visibility = Visibility.Collapsed;
                        UpdateModalFocusState();
                        e.Handled = true;
                    }
                    else if (_settingsPanel.Visibility == Visibility.Visible)
                    {
                        ConfirmLeaveSettings();
                        e.Handled = true;
                    }
                }
            };

            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            _timer.Tick += (s, e) => PollStatus();

            _window.Closed += (s, e) =>
            {
                CancelUpscalerDownload();
                CancelTexGen();
                var icts = _installCts;
                if (icts != null) { try { icts.Cancel(); } catch { } }
                var wbcts = _worldBakeCts;
                if (wbcts != null) { try { wbcts.Cancel(); } catch { } }
                _timer.Stop();
                if (_hwndSource != null) { _hwndSource.RemoveHook(CaptureWndProcHook); _hwndSource = null; }
                if (_shellSmallIcon != IntPtr.Zero) { NativeMethods.DestroyIcon(_shellSmallIcon); _shellSmallIcon = IntPtr.Zero; }
                if (_shellLargeIcon != IntPtr.Zero) { NativeMethods.DestroyIcon(_shellLargeIcon); _shellLargeIcon = IntPtr.Zero; }
                Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
            };

            ApplyLocalization();
            ApplyTheme();
            if (!_skipConfigMigration)
                ProbeAvailableGpusAsync();
        }

        private void RenderCompatCardRows(StackPanel host, List<CompatRow> rows)
        {
            if (host == null) return;
            host.Children.Clear();
            if (rows == null || rows.Count == 0) return;

            var monoFont = _window != null ? (_window.TryFindResource("FontMono") as FontFamily) : null;
            if (monoFont == null) monoFont = new FontFamily("Consolas");

            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                string pillBgHex, pillBorderHex, pillFgHex, detailFgHex;
                if (_isDarkTheme)
                {
                    switch (row.Tone)
                    {
                        case CompatTone.Ok:
                            pillBgHex = "#143022"; pillBorderHex = "#2F7D50"; pillFgHex = "#78E6A4"; detailFgHex = "#C2D9CB";
                            break;
                        case CompatTone.Warn:
                            pillBgHex = "#332510"; pillBorderHex = "#B3832E"; pillFgHex = "#F7CE76"; detailFgHex = "#F2D28E";
                            break;
                        case CompatTone.Fail:
                            pillBgHex = "#38161A"; pillBorderHex = "#B84048"; pillFgHex = "#FF969A"; detailFgHex = "#F5A4A8";
                            break;
                        default:
                            pillBgHex = "#1B2638"; pillBorderHex = "#3C5170"; pillFgHex = "#94B2D8"; detailFgHex = "#9EAAC0";
                            break;
                    }
                }
                else
                {
                    switch (row.Tone)
                    {
                        case CompatTone.Ok:
                            pillBgHex = "#DFEFE4"; pillBorderHex = "#489660"; pillFgHex = "#1B6640"; detailFgHex = "#2B4035";
                            break;
                        case CompatTone.Warn:
                            pillBgHex = "#FFF1D4"; pillBorderHex = "#C48622"; pillFgHex = "#855008"; detailFgHex = "#78490A";
                            break;
                        case CompatTone.Fail:
                            pillBgHex = "#FBE4E2"; pillBorderHex = "#C6453C"; pillFgHex = "#991F18"; detailFgHex = "#8E201A";
                            break;
                        default:
                            pillBgHex = "#E4EBF2"; pillBorderHex = "#6E87A3"; pillFgHex = "#2E4E6E"; detailFgHex = "#4A5868";
                            break;
                    }
                }

                var grid = new Grid { Margin = new Thickness(0, 0, 0, i + 1 < rows.Count ? 6 : 0) };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var badgeBorder = new Border
                {
                    CornerRadius = new CornerRadius(4),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(4, 1.5, 4, 1.5),
                    Background = BrushFromHex(pillBgHex),
                    BorderBrush = BrushFromHex(pillBorderHex),
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 1, 0, 0)
                };
                badgeBorder.Child = new TextBlock
                {
                    Text = row.Badge,
                    FontFamily = monoFont,
                    FontSize = 10,
                    FontWeight = FontWeights.Bold,
                    Foreground = BrushFromHex(pillFgHex),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    TextAlignment = TextAlignment.Center
                };
                Grid.SetColumn(badgeBorder, 0);
                grid.Children.Add(badgeBorder);

                var text = new TextBlock
                {
                    FontSize = 12,
                    LineHeight = 16.5,
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(9, 0, 0, 0)
                };
                if (!string.IsNullOrEmpty(row.Label))
                {
                    var labelRun = new Run(row.Label)
                    {
                        FontWeight = FontWeights.SemiBold,
                        Foreground = BrushFromHex(_isDarkTheme ? "#EEF2F7" : "#161F2B")
                    };
                    text.Inlines.Add(labelRun);
                    if (!string.IsNullOrEmpty(row.Detail))
                    {
                        text.Inlines.Add(new Run("  ·  ") { Foreground = BrushFromHex(_isDarkTheme ? "#5A677A" : "#A09585") });
                        text.Inlines.Add(new Run(row.Detail)
                        {
                            FontWeight = (row.Tone == CompatTone.Fail || row.Tone == CompatTone.Warn) ? FontWeights.SemiBold : FontWeights.Normal,
                            Foreground = BrushFromHex(detailFgHex)
                        });
                    }
                }
                else
                {
                    text.Inlines.Add(new Run(row.Detail)
                    {
                        FontWeight = FontWeights.SemiBold,
                        Foreground = BrushFromHex(_isDarkTheme ? "#FAF6EE" : "#131B26")
                    });
                }
                Grid.SetColumn(text, 1);
                grid.Children.Add(text);
                host.Children.Add(grid);
            }
        }

        private void ApplyCompatVerdictBadgeTheme()
        {
            if (_compatBadge == null || _compatVerdict == null) return;
            if (_lastCompatVerdictChecking)
            {
                _compatBadge.Background = BrushFromHex(_isDarkTheme ? "#1B2330" : "#EFE9DC");
                _compatBadge.BorderBrush = BrushFromHex(_isDarkTheme ? "#354358" : "#C8B9A2");
                _compatVerdict.Foreground = BrushFromHex(_isDarkTheme ? "#A4B0C0" : "#48505C");
                return;
            }
            switch (_lastCompatVerdictTone)
            {
                case CompatTone.Fail:
                    _compatBadge.Background = BrushFromHex(_isDarkTheme ? "#2E1619" : "#FCE8E6");
                    _compatBadge.BorderBrush = BrushFromHex(_isDarkTheme ? "#993B40" : "#C6483E");
                    _compatVerdict.Foreground = BrushFromHex(_isDarkTheme ? "#F59598" : "#9E241C");
                    break;
                case CompatTone.Warn:
                    _compatBadge.Background = BrushFromHex(_isDarkTheme ? "#2B2213" : "#FFF4DE");
                    _compatBadge.BorderBrush = BrushFromHex(_isDarkTheme ? "#9E7730" : "#CC9230");
                    _compatVerdict.Foreground = BrushFromHex(_isDarkTheme ? "#F0CA7B" : "#8E5C10");
                    break;
                default:
                    _compatBadge.Background = BrushFromHex(_isDarkTheme ? "#142B1E" : "#E4F2E8");
                    _compatBadge.BorderBrush = BrushFromHex(_isDarkTheme ? "#3B8258" : "#4C9A63");
                    _compatVerdict.Foreground = BrushFromHex(_isDarkTheme ? "#7CE6A6" : "#1F6E4A");
                    break;
            }
        }

        private void RefreshCompatCardTheme()
        {
            ApplyCompatVerdictBadgeTheme();
            if (_lastSysRows != null) RenderCompatCardRows(_cardSysRows, _lastSysRows);
            if (_lastGpuRows != null) RenderCompatCardRows(_cardGpuRows, _lastGpuRows);
            if (_lastRenRows != null) RenderCompatCardRows(_cardRenRows, _lastRenRows);
            if (_lastRtRows != null) RenderCompatCardRows(_cardRtRows, _lastRtRows);
        }

        private void RunSystemCompatibilityCheck()
        {
            int checkGen = Interlocked.Increment(ref _compatCheckGen);
            _compatCheckComplete = false;
            _lastCompatVerdictChecking = true;
            _lastCompatVerdictTone = CompatTone.Info;
            _copyCompatReport.Content = LauncherI18n.Tr("Copy Full Report");
            _compatVerdict.Text = LauncherI18n.Tr("CHECKING...");
            _compatSummary.Text = LauncherI18n.Tr("Probing OS, CPU instructions, memory, and Vulkan graphics capabilities...");
            var checkingRows = new List<CompatRow> { new CompatRow(CompatTone.Info, "...", "", LauncherI18n.Tr("Checking...")) };
            _lastSysRows = _lastGpuRows = _lastRenRows = _lastRtRows = checkingRows;
            RefreshCompatCardTheme();
            _compatReport.Text = LauncherI18n.Tr("Checking...");
            _compatPanel.Visibility = Visibility.Visible;
            UpdateModalFocusState(_compatPanel, _closeCompat);

            string probeExe = ResolveGpuProbeExe();
            bool simIgpu = _compatRenderSimIgpu;
            string verSnap = string.IsNullOrEmpty(_localCommit) ? _localVersion : (_localVersion + " (" + _localCommit + ")");
            string regionSnap = ResolveActiveIsJp() ? "NTSC-J (SLPM-66646)" : "NTSC-U (SLUS-21567)";
            string backendSnap = _settings.ContainsKey("PS2X_GS_BACKEND") ? _settings["PS2X_GS_BACKEND"] : "engine";
            string scaleSnap = _settings.ContainsKey("PS2X_GSN_SCALE") ? _settings["PS2X_GSN_SCALE"] : "1";
            string fpsSnap = _settings.ContainsKey("PS2X_UNIFIED_FPS") ? _settings["PS2X_UNIFIED_FPS"] : "60";
            string ptSnap = _settings.ContainsKey("PS2X_PT_MODE") ? _settings["PS2X_PT_MODE"] : "0";
            string rtQualSnap = _settings.ContainsKey("PS2X_RT_QUALITY") ? _settings["PS2X_RT_QUALITY"] : "high";
            string upSnap = _settings.ContainsKey("PS2X_UPSCALER") ? _settings["PS2X_UPSCALER"] : "off";
            string upQualSnap = _settings.ContainsKey("PS2X_UPSCALER_QUALITY") ? _settings["PS2X_UPSCALER_QUALITY"] : "quality";
            string fgSnap = _settings.ContainsKey("PS2X_FRAME_GEN") ? _settings["PS2X_FRAME_GEN"] : "off";

            System.Threading.Tasks.Task.Run(() =>
            {
                var lines = new List<string>();
                var fails = new List<string>();
                var warns = new List<string>();
                var sysRows = new List<CompatRow>();
                var gpuRows = new List<CompatRow>();
                var renRows = new List<CompatRow>();
                var rtRows = new List<CompatRow>();

                lines.Add("=== Geo-Fortress ===");
                lines.Add("Version: " + (string.IsNullOrEmpty(verSnap) ? "Dev" : verSnap));
                lines.Add("Active Region: " + regionSnap);
                lines.Add("Config: renderer=" + backendSnap + ", scale=" + scaleSnap + "x, fps=" + fpsSnap +
                          ", rt=" + (ptSnap != "0" ? ("on/" + rtQualSnap) : "off") +
                          ", upscaler=" + upSnap + (upSnap != "off" ? ("/" + upQualSnap) : "") +
                          ", fg=" + fgSnap);
                lines.Add("");

                lines.Add("=== System ===");
                bool is64 = Environment.Is64BitOperatingSystem;
                lines.Add((is64 ? "[OK]   " : "[FAIL] ") + "OS: " + Environment.OSVersion.VersionString + (is64 ? " (64-bit)" : " (32-bit)"));
                sysRows.Add(new CompatRow(is64 ? CompatTone.Ok : CompatTone.Fail, is64 ? "OK" : "FAIL", "OS", "Windows " + (is64 ? "64-bit" : "32-bit")));
                if (!is64) fails.Add("64-bit Windows is required.");

                bool hasAvx2 = false;
                try { hasAvx2 = NativeMethods.IsProcessorFeaturePresent(40); } catch { }
                lines.Add((hasAvx2 ? "[OK]   " : "[FAIL] ") + "CPU AVX2: " + (hasAvx2 ? "Supported" : "Not supported") + " (" + Environment.ProcessorCount + " logical cores)");
                sysRows.Add(new CompatRow(hasAvx2 ? CompatTone.Ok : CompatTone.Fail, hasAvx2 ? "OK" : "FAIL", "CPU",
                    (hasAvx2 ? "AVX2" : LauncherI18n.Tr("Not supported")) + " (" + Environment.ProcessorCount + "T)"));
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
                    string ramVal = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.0} GB", totalGb);
                    lines.Add((critRam ? "[FAIL] " : lowRam ? "[WARN] " : "[OK]   ") + "RAM: " + ramVal);
                    sysRows.Add(new CompatRow(critRam ? CompatTone.Fail : (lowRam ? CompatTone.Warn : CompatTone.Ok),
                        critRam ? "FAIL" : (lowRam ? "WARN" : "OK"), "RAM", ramVal));
                    if (critRam) fails.Add("Less than 4 GB RAM detected.");
                    else if (lowRam) warns.Add("Less than 8 GB RAM: stick to 1x-2x scale.");
                }

                IntPtr vkLib = NativeMethods.LoadLibraryW("vulkan-1.dll");
                bool hasVkDll = vkLib != IntPtr.Zero;
                if (hasVkDll) NativeMethods.FreeLibrary(vkLib);
                lines.Add((hasVkDll ? "[OK]   " : "[FAIL] ") + "Vulkan Loader: " + (hasVkDll ? "Installed (vulkan-1.dll)" : "Not found"));
                sysRows.Add(new CompatRow(hasVkDll ? CompatTone.Ok : CompatTone.Fail, hasVkDll ? "OK" : "FAIL", "Vulkan", "vulkan-1.dll"));
                if (!hasVkDll) fails.Add("Vulkan driver (vulkan-1.dll) is not installed.");

                bool probedCapsValid = false;
                int probedMaxFgMult = 1;
                int probedMaxMsaa = 8;
                bool probedHasRt = false;
                bool probedIsIntegrated = false;
                bool probedIsNvidia = false;
                bool probedIsNvidiaRtx = false;
                bool probedHasExtStorage = true;
                string probedGpuTarget = string.IsNullOrWhiteSpace(_selectedGpu) ? "auto" : _selectedGpu.Trim();

                if (hasAvx2 && hasVkDll && (!string.IsNullOrEmpty(probeExe) || simIgpu))
                {
                    try
                    {
                        Dictionary<string, string> kv;
                        if (simIgpu)
                        {
                            kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                            {
                                { "VK_OK", "1" },
                                { "GPU_NAME", "AMD Radeon(TM) Graphics" },
                                { "VENDOR_ID", "0x1002" },
                                { "DEVICE_TYPE", "Integrated" },
                                { "IS_INTEGRATED", "1" },
                                { "VRAM_MB", "512" },
                                { "VK_API", "1.3" },
                                { "GPU_API_VERSION", "1.3.292" },
                                { "DRIVER_NAME", "AMD proprietary driver" },
                                { "DRIVER_INFO", "24.12.1" },
                                { "HAS_OUTPUT", "1" },
                                { "DUAL_SRC_BLEND", "1" },
                                { "SHARED_QUEUE", "1" },
                                { "MAX_MSAA", "8" },
                                { "MAX_ANISO", "16" },
                                { "RAY_TRACING", "1" },
                                { "BINDLESS", "1" },
                                { "STORAGE_EXT_FORMATS", "1" },
                                { "MAX_FG_MULT", "1" },
                                { "GPU_COUNT", "1" },
                                { "GPU_0", "AMD Radeon(TM) Graphics" }
                            };
                        }
                        else
                        {
                            kv = RunGpuCheckProcess(probeExe, _selectedGpu, 8000);
                        }

                        probedCapsValid = !simIgpu && kv.ContainsKey("VK_OK");
                        probedMaxFgMult = ParseMaxFgMult(kv);
                        int parsedMsaa;
                        if (kv.ContainsKey("MAX_MSAA") && int.TryParse(kv["MAX_MSAA"], out parsedMsaa) && parsedMsaa >= 1)
                            probedMaxMsaa = parsedMsaa;
                        bool pVkOk = kv.ContainsKey("VK_OK") && kv["VK_OK"] == "1";
                        string pGpu = kv.ContainsKey("GPU_NAME") ? kv["GPU_NAME"] : "";
                        string pVid = kv.ContainsKey("VENDOR_ID") ? kv["VENDOR_ID"] : "";
                        probedIsIntegrated = pVkOk && ParseIsIntegratedGpu(kv);
                        probedIsNvidia = pVkOk && (string.Equals(pVid, "0x10DE", StringComparison.OrdinalIgnoreCase) || pGpu.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0);
                        probedIsNvidiaRtx = probedIsNvidia && IsNvidiaRtxGpuName(pGpu);
                        probedHasExtStorage = !kv.ContainsKey("STORAGE_EXT_FORMATS") || kv["STORAGE_EXT_FORMATS"] == "1";
                        probedHasRt = pVkOk && probedHasExtStorage &&
                                      kv.ContainsKey("RAY_TRACING") && kv["RAY_TRACING"] == "1" &&
                                      kv.ContainsKey("BINDLESS") && kv["BINDLESS"] == "1";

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
                            bool isIntegrated = ParseIsIntegratedGpu(kv);
                            bool isSoftwareCpu = string.Equals(devType, "CPU", StringComparison.OrdinalIgnoreCase) ||
                                                 gpu.IndexOf("llvmpipe", StringComparison.OrdinalIgnoreCase) >= 0;
                            string api = kv.ContainsKey("VK_API") ? kv["VK_API"] : "1.2";
                            string gpuApiVer = kv.ContainsKey("GPU_API_VERSION") ? kv["GPU_API_VERSION"] : api;
                            string drvName = kv.ContainsKey("DRIVER_NAME") ? kv["DRIVER_NAME"] : "";
                            string drvInfo = kv.ContainsKey("DRIVER_INFO") ? kv["DRIVER_INFO"] : "";
                            string drvVer = kv.ContainsKey("DRIVER_VERSION") ? kv["DRIVER_VERSION"] : "";
                            bool hasOut = kv.ContainsKey("HAS_OUTPUT") && kv["HAS_OUTPUT"] == "1";
                            bool dualSrc = kv.ContainsKey("DUAL_SRC_BLEND") && kv["DUAL_SRC_BLEND"] == "1";
                            bool sharedQ = kv.ContainsKey("SHARED_QUEUE") && kv["SHARED_QUEUE"] == "1";
                            string msaa = kv.ContainsKey("MAX_MSAA") ? kv["MAX_MSAA"] : "1";
                            string aniso = kv.ContainsKey("MAX_ANISO") ? kv["MAX_ANISO"] : "1";
                            bool hasRt = kv.ContainsKey("RAY_TRACING") && kv["RAY_TRACING"] == "1";
                            bool hasBindless = kv.ContainsKey("BINDLESS") && kv["BINDLESS"] == "1";
                            bool hasExtStorage = !kv.ContainsKey("STORAGE_EXT_FORMATS") || kv["STORAGE_EXT_FORMATS"] == "1";
                            string vendorId = kv.ContainsKey("VENDOR_ID") ? kv["VENDOR_ID"] : "";
                            long vramMb = 0;
                            if (kv.ContainsKey("VRAM_MB")) long.TryParse(kv["VRAM_MB"], out vramMb);

                            bool isNvidia = string.Equals(vendorId, "0x10DE", StringComparison.OrdinalIgnoreCase) || gpu.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0;
                            bool isAmd = string.Equals(vendorId, "0x1002", StringComparison.OrdinalIgnoreCase) || gpu.IndexOf("AMD", StringComparison.OrdinalIgnoreCase) >= 0 || gpu.IndexOf("Radeon", StringComparison.OrdinalIgnoreCase) >= 0;
                            bool isRtx = isNvidia && IsNvidiaRtxGpuName(gpu);
                            bool isRtx50 = isNvidia && (Regex.IsMatch(gpu, @"RTX\s*50\d{2}", RegexOptions.IgnoreCase) || gpu.IndexOf("Blackwell", StringComparison.OrdinalIgnoreCase) >= 0);
                            bool isRtx40 = isNvidia && (Regex.IsMatch(gpu, @"RTX\s*40\d{2}", RegexOptions.IgnoreCase) || Regex.IsMatch(gpu, @"RTX\s*\d{4}\s*Ada", RegexOptions.IgnoreCase));
                            bool isAmdRdna4 = isAmd && Regex.IsMatch(gpu, @"RX\s*9\d{3}", RegexOptions.IgnoreCase);

                            string vramStr = vramMb > 0 ? string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.0} GB VRAM", vramMb / 1024.0) : "";
                            string drvLine = !string.IsNullOrEmpty(drvInfo) ? drvInfo : (!string.IsNullOrEmpty(drvVer) ? drvVer : drvName);

                            string devTypeDisp = isSoftwareCpu ? LauncherI18n.Tr("Software CPU")
                                : (isIntegrated ? LauncherI18n.Tr("Integrated GPU") : LauncherI18n.Tr("Discrete GPU"));
                            gpuRows.Add(new CompatRow(
                                isSoftwareCpu ? CompatTone.Fail : (isIntegrated ? CompatTone.Warn : CompatTone.Ok),
                                isSoftwareCpu ? "CPU" : (isIntegrated ? "iGPU" : "GPU"),
                                "", gpu));
                            gpuRows.Add(new CompatRow(
                                isSoftwareCpu ? CompatTone.Fail : (isIntegrated ? CompatTone.Warn : CompatTone.Ok),
                                isSoftwareCpu ? "WARN" : (isIntegrated ? "iGPU" : "OK"),
                                LauncherI18n.Tr("Type / VRAM"),
                                string.IsNullOrEmpty(vramStr) ? devTypeDisp : (devTypeDisp + " · " + vramStr)));
                            gpuRows.Add(new CompatRow(
                                api == "1.3" ? CompatTone.Ok : CompatTone.Warn,
                                api == "1.3" ? "OK" : "WARN",
                                LauncherI18n.Tr("Driver"),
                                "Vulkan " + gpuApiVer + (string.IsNullOrEmpty(drvLine) ? "" : " · " + drvLine)));
                            gpuRows.Add(new CompatRow(
                                !hasOut ? CompatTone.Fail : (sharedQ ? CompatTone.Info : CompatTone.Ok),
                                !hasOut ? "FAIL" : (sharedQ ? "INFO" : "OK"),
                                LauncherI18n.Tr("GPU Queue"),
                                LauncherI18n.Tr(!hasOut ? "No swapchain" : (sharedQ ? "Shared single queue" : "Dedicated render + present"))));

                            bool lowVram = !isIntegrated && !isSoftwareCpu && vramMb > 0 && vramMb < 3072;
                            lines.Add((isSoftwareCpu ? "[WARN] " : "[OK]   ") + "Selected GPU: " + gpu + (string.IsNullOrEmpty(vramStr) ? "" : " (" + devType + ", " + vramStr + ")"));
                            lines.Add((api == "1.3" ? "[OK]   " : "[WARN] ") + "Driver & API: " + drvName + " " + drvLine + " — Vulkan " + gpuApiVer);
                            if (hasOut && sharedQ)
                                lines.Add("[INFO] GPU Queue: Shared single queue (standard on AMD/Intel Vulkan drivers)");
                            if (isSoftwareCpu) warns.Add("Software CPU Vulkan renderer active.");
                            if (isIntegrated) warns.Add("Integrated GPU detected: Classic Geo (1x-2x) recommended; Geo RT may run at 1-5 FPS on weak iGPUs.");
                            else if (lowVram) warns.Add("Low VRAM (<3 GB): Classic Geo (1x-2x) recommended.");
                            if (api == "1.2") warns.Add("Driver supports Vulkan 1.2 (KHR fallback).");
                            if (!hasOut) fails.Add("GPU does not expose a Vulkan swapchain.");

                            bool geoOk = dualSrc;
                            string geoDetail = !geoOk
                                ? LauncherI18n.Tr("Unavailable")
                                : ((isIntegrated || lowVram)
                                    ? LauncherI18n.Tr("Recommended (1x–2x)")
                                    : (LauncherI18n.Tr("Supported") + " (MSAA " + msaa + "x, AF " + aniso + "x)"));
                            renRows.Add(new CompatRow(geoOk ? CompatTone.Ok : CompatTone.Warn, geoOk ? "OK" : "WARN",
                                LauncherI18n.Tr("Geo Renderer"), geoDetail));
                            renRows.Add(new CompatRow(CompatTone.Ok, "OK", "paraLLEl-GS",
                                LauncherI18n.Tr("Supported") + " (<= 16:9)"));
                            renRows.Add(new CompatRow(CompatTone.Info, "INFO", LauncherI18n.Tr("Vulkan GPUs"),
                                Math.Max(1, detectedGpus.Count) + " " + LauncherI18n.Tr("detected")));

                            lines.Add((geoOk ? "[OK]   " : "[WARN] ") + "Geo Renderer: " + (geoOk ? ("Supported (MSAA " + msaa + "x, AF " + aniso + "x)") : "Unsupported (fallback paraLLEl-GS)"));
                            lines.Add("[OK]   paraLLEl-GS: Supported");

                            bool hasFsrDll = !simIgpu && HasUpscalerFile("amd_fidelityfx_loader_vk.dll") &&
                                             HasUpscalerFile("amd_fidelityfx_upscaler_vk.dll");
                            bool hasDlssDll = !simIgpu && HasUpscalerFile("sl.interposer.dll") &&
                                              HasUpscalerFile("nvngx_dlss.dll");
                            bool hasRrDll = hasDlssDll && HasUpscalerFile("sl.dlss_d.dll") &&
                                            HasUpscalerFile("nvngx_dlssd.dll");
                            bool hasFgDll = hasDlssDll && HasUpscalerFile("sl.dlss_g.dll") &&
                                            HasUpscalerFile("nvngx_dlssg.dll");

                            bool hagsEnabled = false;
                            try
                            {
                                object hagsVal = Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", null);
                                if (hagsVal != null) hagsEnabled = Convert.ToInt32(hagsVal) == 2;
                            }
                            catch { }

                            bool upscalerReady = geoOk && hasExtStorage && !isSoftwareCpu;
                            bool rtReady = upscalerReady && hasRt && hasBindless;
                            bool dlssReady = isRtx && upscalerReady;
                            string fsrVer = isAmdRdna4 ? "FSR 4.1.2" : "FSR 3.1.6";
                            if (!hasExtStorage)
                                warns.Add("GPU lacks shaderStorageImageExtendedFormats: Geo RT and upscalers (FSR/DLSS/FG) unavailable.");

                            if (rtReady && isIntegrated)
                            {
                                bool weakIgpu = (vramMb > 0 && vramMb < 3072);
                                rtRows.Add(new CompatRow(
                                    weakIgpu ? CompatTone.Fail : CompatTone.Warn,
                                    "iGPU",
                                    "Geo RT",
                                    LauncherI18n.Tr(weakIgpu ? "Not recommended · weak iGPU" : "Integrated GPU · confirm to enable")));
                            }
                            else if (rtReady)
                            {
                                rtRows.Add(new CompatRow(CompatTone.Ok, "OK", "Geo RT",
                                    LauncherI18n.Tr("Supported (Ray Query + Bindless)")));
                            }
                            else if (!hasExtStorage && geoOk && hasRt && hasBindless && !isSoftwareCpu)
                            {
                                rtRows.Add(new CompatRow(CompatTone.Info, "INFO", "Geo RT",
                                    LauncherI18n.Tr("No ext. storage formats")));
                            }
                            else
                            {
                                rtRows.Add(new CompatRow(CompatTone.Info, "INFO", "Geo RT",
                                    LauncherI18n.Tr("Not supported")));
                            }

                            if (upscalerReady)
                            {
                                rtRows.Add(new CompatRow(CompatTone.Ok, "OK", "AMD " + fsrVer,
                                    LauncherI18n.Tr(hasFsrDll ? "Installed" : "Supported · Optional")));
                            }
                            else
                            {
                                rtRows.Add(new CompatRow(CompatTone.Info, "INFO", "AMD " + fsrVer,
                                    LauncherI18n.Tr(!hasExtStorage ? "No ext. storage formats" : "Unavailable")));
                            }

                            if (dlssReady)
                            {
                                rtRows.Add(new CompatRow(CompatTone.Ok, "OK", "DLSS 4.5" + (hasRrDll ? " + RR" : ""),
                                    LauncherI18n.Tr(hasDlssDll ? "Installed" : "Supported · Optional")));
                            }
                            else if (isRtx)
                            {
                                rtRows.Add(new CompatRow(CompatTone.Info, "INFO", "DLSS 4.5",
                                    LauncherI18n.Tr(!hasExtStorage ? "No ext. storage formats" : "Unavailable")));
                            }
                            else
                            {
                                rtRows.Add(new CompatRow(CompatTone.Info, "INFO", "NVIDIA DLSS",
                                    LauncherI18n.Tr("RTX only")));
                            }

                            int maxFgMult = ParseMaxFgMult(kv);
                            string fgReportLine;
                            if (maxFgMult >= 2)
                            {
                                string fgName = maxFgMult >= 4 ? "DLSS MFG 4x" : (maxFgMult == 3 ? "DLSS MFG 3x" : "DLSS FG 2x");
                                string fgModState = LauncherI18n.Tr(hasFgDll ? "Installed" : "Supported · Optional");
                                rtRows.Add(new CompatRow(
                                    hagsEnabled ? CompatTone.Ok : CompatTone.Warn,
                                    hagsEnabled ? "OK" : "WARN",
                                    fgName,
                                    hagsEnabled ? fgModState : (LauncherI18n.Tr("Windows HAGS is OFF") + " · " + fgModState)));
                                if (!hagsEnabled) warns.Add("Windows HAGS is OFF (required for DLSS Frame Generation).");
                                fgReportLine = (hagsEnabled ? "[OK]   " : "[WARN] ") + "DLSS Frame Generation: " + fgName + " [" + (hasFgDll ? "Installed" : "Supported · Optional") + "]" + (hagsEnabled ? "" : " (Windows HAGS is OFF)");
                            }
                            else if (!hasExtStorage && (isRtx50 || isRtx40))
                            {
                                string fgTier = isRtx50 ? "DLSS MFG 4x" : "DLSS FG 2x";
                                rtRows.Add(new CompatRow(CompatTone.Info, "INFO", fgTier, LauncherI18n.Tr("No ext. storage formats")));
                                fgReportLine = "[INFO] DLSS Frame Generation: Unavailable (missing shaderStorageImageExtendedFormats)";
                            }
                            else if (!upscalerReady && (isRtx50 || isRtx40))
                            {
                                string fgTier = isRtx50 ? "DLSS MFG 4x" : "DLSS FG 2x";
                                rtRows.Add(new CompatRow(CompatTone.Info, "INFO", fgTier, LauncherI18n.Tr("Unavailable")));
                                fgReportLine = "[INFO] DLSS Frame Generation: Unavailable";
                            }
                            else
                            {
                                rtRows.Add(new CompatRow(CompatTone.Info, "INFO", "DLSS Frame Gen", LauncherI18n.Tr("RTX 40/50 only")));
                                fgReportLine = "[INFO] DLSS Frame Generation: RTX 40/50 only";
                            }

                            lines.Add("");
                            lines.Add("=== Ray Tracing, Upscalers & Frame Generation ===");
                            lines.Add((rtReady ? (isIntegrated ? "[WARN] " : "[OK]   ") : "[INFO] ") + "Geo RT: " + (rtReady
                                ? (isIntegrated ? "Integrated GPU (confirm to enable; 1-5 FPS on weak iGPUs)" : "Supported")
                                : (!hasExtStorage && geoOk && hasRt && hasBindless && !isSoftwareCpu)
                                    ? "Unavailable (missing shaderStorageImageExtendedFormats)"
                                    : "Not supported"));
                            lines.Add((upscalerReady ? "[OK]   " : "[INFO] ") + "AMD " + fsrVer + ": " + (upscalerReady
                                ? ("Supported [" + (hasFsrDll ? "Installed" : "Supported · Optional") + "]")
                                : (!hasExtStorage ? "Unavailable (missing shaderStorageImageExtendedFormats)" : "Unavailable")));
                            lines.Add((dlssReady ? "[OK]   " : "[INFO] ") + "NVIDIA DLSS: " + (dlssReady
                                ? ("DLSS 4.5 [" + (hasDlssDll ? "Installed" : "Supported · Optional") + "]")
                                : (isRtx ? (!hasExtStorage ? "Unavailable (missing shaderStorageImageExtendedFormats)" : "Unavailable") : "RTX only")));
                            lines.Add(fgReportLine);
                        }
                        else
                        {
                            string err = kv.ContainsKey("VK_ERROR") ? kv["VK_ERROR"] : "No compatible Vulkan 1.2+ GPU detected.";
                            lines.Add("[FAIL] Vulkan GPU: " + err);
                            gpuRows.Add(new CompatRow(CompatTone.Fail, "FAIL", "Vulkan", err));
                            renRows.Add(new CompatRow(CompatTone.Fail, "FAIL", LauncherI18n.Tr("Geo Renderer"), LauncherI18n.Tr("Unavailable")));
                            rtRows.Add(new CompatRow(CompatTone.Info, "INFO", "Geo RT", LauncherI18n.Tr("Unavailable")));
                            fails.Add(err);
                        }
                    }
                    catch (Exception ex)
                    {
                        lines.Add("[WARN] GPU probe failed: " + ex.Message);
                        gpuRows.Add(new CompatRow(CompatTone.Warn, "WARN", "GPU", ex.Message));
                        warns.Add("Could not complete GPU probe: " + ex.Message);
                    }
                }
                else if (string.IsNullOrEmpty(probeExe))
                {
                    gpuRows.Add(new CompatRow(CompatTone.Fail, "FAIL", "Runner", "Runner executable missing"));
                    renRows.Add(new CompatRow(CompatTone.Fail, "FAIL", LauncherI18n.Tr("Geo Renderer"), LauncherI18n.Tr("Unavailable")));
                    rtRows.Add(new CompatRow(CompatTone.Info, "INFO", "Geo RT", LauncherI18n.Tr("Unavailable")));
                    fails.Add("Runner executable is missing.");
                }
                else
                {
                    string skipReason = !hasAvx2 && !hasVkDll
                        ? "Skipped (CPU lacks AVX2 and vulkan-1.dll missing)"
                        : (!hasAvx2 ? "Skipped (CPU lacks AVX2)" : "Skipped (vulkan-1.dll missing)");
                    lines.Add("");
                    lines.Add("=== Graphics & Renderers ===");
                    lines.Add("[FAIL] GPU probe skipped: " + skipReason);
                    gpuRows.Add(new CompatRow(CompatTone.Fail, "FAIL", "GPU", skipReason));
                    renRows.Add(new CompatRow(CompatTone.Fail, "FAIL", LauncherI18n.Tr("Geo Renderer"), LauncherI18n.Tr("Unavailable")));
                    rtRows.Add(new CompatRow(CompatTone.Info, "INFO", "Geo RT", LauncherI18n.Tr("Unavailable")));
                }

                if (fails.Count > 0) { lines.Add(""); lines.Add("--- Blocking Issues ---"); foreach (string f in fails) lines.Add(" * " + f); }
                if (warns.Count > 0) { lines.Add(""); lines.Add("--- Notes ---"); foreach (string w in warns) lines.Add(" * " + w); }

                string reportText = string.Join(Environment.NewLine, lines);

                SafeDispatch(() =>
                {
                    if (checkGen != _compatCheckGen)
                        return;
                    if (probedCapsValid)
                    {
                        _detectedMaxFgMult = probedMaxFgMult;
                        _gpuMaxMsaaSamples = probedMaxMsaa;
                        _gpuHasRayTracing = probedHasRt;
                        _gpuIsIntegrated = probedIsIntegrated;
                        _gpuIsNvidia = probedIsNvidia;
                        _gpuIsNvidiaRtx = probedIsNvidiaRtx;
                        _gpuHasExtStorage = probedHasExtStorage;
                        _gpuCapsKnown = true;
                        _lastProbedGpu = probedGpuTarget;
                        UpdateUpscalerStatus();
                        if (_optionControls.ContainsKey("PS2X_GS_BACKEND"))
                            UpdateOptionAvailability();
                    }
                    _lastSysRows = sysRows;
                    _lastGpuRows = gpuRows;
                    _lastRenRows = renRows;
                    _lastRtRows = rtRows;
                    _lastCompatVerdictChecking = false;
                    _compatReport.Text = reportText;
                    if (fails.Count > 0)
                    {
                        _lastCompatVerdictTone = CompatTone.Fail;
                        _compatVerdict.Text = LauncherI18n.Tr("NOT COMPATIBLE");
                        _compatSummary.Text = LauncherI18n.Tr("Your system does not meet one or more mandatory requirements. See details below.");
                    }
                    else if (warns.Count > 0)
                    {
                        _lastCompatVerdictTone = CompatTone.Warn;
                        _compatVerdict.Text = LauncherI18n.Tr("CONDITIONAL (OK)");
                        _compatSummary.Text = LauncherI18n.Tr("Your system can run Project Geo-Fortress with the notes listed below.");
                    }
                    else
                    {
                        _lastCompatVerdictTone = CompatTone.Ok;
                        _compatVerdict.Text = LauncherI18n.Tr("COMPATIBLE (OK)");
                        _compatSummary.Text = LauncherI18n.Tr("All system requirements are met. Geo renderer and 60 FPS mode are fully supported.");
                    }
                    RefreshCompatCardTheme();
                    _compatCheckComplete = true;
                });
            });
        }

        private string PickFolderModern(string title)
        {
            IntPtr hwnd = _window != null ? new WindowInteropHelper(_window).Handle : IntPtr.Zero;
            string selected;
            if (NativeMethods.TryPickFolderVista(hwnd, title, out selected))
                return string.IsNullOrEmpty(selected) ? null : selected;

            using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = title;
                dlg.ShowNewFolderButton = false;
                return dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK ? dlg.SelectedPath : null;
            }
        }

        private void HandleWindowDragOver(DragEventArgs e)
        {
            if (!_busy && !_captureActive && e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
                if (_dropOverlay != null) _dropOverlay.Visibility = Visibility.Visible;
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
        }

        private static bool IsPs2MemoryCardFile(string path)
        {
            try
            {
                using (var fs = File.OpenRead(path))
                {
                    byte[] buf = new byte[28];
                    if (fs.Read(buf, 0, buf.Length) == buf.Length)
                        return Encoding.ASCII.GetString(buf) == "Sony PS2 Memory Card Format ";
                }
            }
            catch { }
            return false;
        }

        private void HandleWindowDrop(DragEventArgs e)
        {
            if (_dropOverlay != null) _dropOverlay.Visibility = Visibility.Collapsed;
            if (_busy || _captureActive || e.Data == null || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            e.Handled = true;
            var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths == null || paths.Length == 0) return;
            string path = paths[0];
            if (string.IsNullOrWhiteSpace(path)) return;

            if (File.Exists(path))
            {
                string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
                if (ext == ".ps2" || ext == ".psu" || ext == ".mcd" || (ext == ".bin" && IsPs2MemoryCardFile(path)))
                {
                    if (ConfirmLeaveSettings()) ImportPs2SavesFromPath(path, GetSelectedImportTargetSlot());
                    return;
                }
                if (ext == ".iso" || ext == ".chd" || ext == ".bin" || ext == ".cue" || ext == ".img")
                {
                    if (ConfirmLeaveSettings()) StartInstallFromPath(path);
                    return;
                }
                ShowError(LauncherI18n.Tr("Unsupported file dropped. Drop a disc image (.iso, .chd, .bin, .cue), extracted game folder, or PS2 save (.ps2, .psu, .mcd)."));
                return;
            }
            if (Directory.Exists(path))
            {
                if (ExaDiscInstaller.DetectFolderRegion(path) != null)
                {
                    if (ConfirmLeaveSettings()) StartInstallFromPath(path);
                    return;
                }
                try
                {
                    var found = Ps2SaveImporter.InspectSource(path);
                    if (found != null && found.Count > 0)
                    {
                        if (ConfirmLeaveSettings()) ImportPs2SavesFromPath(path, GetSelectedImportTargetSlot());
                        return;
                    }
                }
                catch { }
                ShowError(LauncherI18n.Tr("Dropped folder is neither an extracted Shining Force EXA disc folder nor a PS2 save folder."));
            }
        }

        private void PickAndInstallImage()
        {
            if (_busy) return;
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = LauncherI18n.Tr("Select a disc backup image (NTSC-U SLUS-21567 / Undub or NTSC-J SLPM-66646)"),
                Filter = "All supported disc images (*.iso;*.chd;*.bin;*.cue;*.img)|*.iso;*.chd;*.bin;*.cue;*.img|All files (*.*)|*.*"
            };
            if (dlg.ShowDialog(_window) == true) StartInstallFromPath(dlg.FileName);
        }

        private void PickAndInstallFolder()
        {
            if (_busy) return;
            string picked = PickFolderModern(LauncherI18n.Tr("Select the folder containing extracted Shining Force EXA disc files"));
            if (!string.IsNullOrEmpty(picked)) StartInstallFromPath(picked);
        }

        private static bool HasChdMagic(string path)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    byte[] hdr = new byte[8];
                    return fs.Read(hdr, 0, 8) == 8 && Encoding.ASCII.GetString(hdr) == "MComprHD";
                }
            }
            catch { return false; }
        }

        private static string ComputeChdHeaderFingerprint(string chdPath)
        {
            try
            {
                using (var fs = new FileStream(chdPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var sha = SHA256.Create())
                {
                    byte[] lenBytes = BitConverter.GetBytes(fs.Length);
                    byte[] hdr = new byte[128];
                    int read = fs.Read(hdr, 0, hdr.Length);
                    byte[] buf = new byte[lenBytes.Length + read];
                    Buffer.BlockCopy(lenBytes, 0, buf, 0, lenBytes.Length);
                    Buffer.BlockCopy(hdr, 0, buf, lenBytes.Length, read);
                    byte[] hash = sha.ComputeHash(buf);
                    var sb = new StringBuilder(hash.Length * 2);
                    foreach (byte b in hash) sb.Append(b.ToString("X2"));
                    return sb.ToString();
                }
            }
            catch { return null; }
        }

        private static bool MatchesInstalledChdStamp(string dir, string fingerprint, out string region)
        {
            region = null;
            if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(fingerprint)) return false;
            string stampPath = System.IO.Path.Combine(dir, ".chd_source.txt");
            if (!File.Exists(stampPath)) return false;
            try
            {
                string text = File.ReadAllText(stampPath, Encoding.UTF8).Trim();
                int bar = text.IndexOf('|');
                if (bar <= 0) return false;
                string r = text.Substring(0, bar).Trim().ToLowerInvariant();
                string fp = text.Substring(bar + 1).Trim();
                if ((r == "us" || r == "jp") && string.Equals(fp, fingerprint, StringComparison.OrdinalIgnoreCase))
                {
                    region = r;
                    return true;
                }
            }
            catch { }
            return false;
        }

        private static void WriteInstalledChdStamp(string dir, string region, string fingerprint)
        {
            if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(region) || string.IsNullOrEmpty(fingerprint)) return;
            try
            {
                File.WriteAllText(System.IO.Path.Combine(dir, ".chd_source.txt"),
                    region + "|" + fingerprint + "\n", new UTF8Encoding(false));
            }
            catch { }
        }

        private bool IsRegionAlreadyInstalledForPrepare(string region, out string existingDir)
        {
            existingDir = null;
            if (region != "us" && region != "jp") return false;
            bool isJp = (region == "jp");
            if (!string.IsNullOrEmpty(_recompDataDir))
            {
                string dir = GetGameDataDir();
                if (IsValidInstalledDirForRegion(dir, isJp))
                {
                    existingDir = dir;
                    return true;
                }
                return false;
            }
            string found = _portable ? FindInstalledRegionDir(isJp) : (IsRegionInstalled(isJp) ? GetGameDataDir() : null);
            if (!string.IsNullOrEmpty(found) && IsValidInstalledDirForRegion(found, isJp))
            {
                existingDir = found;
                return true;
            }
            return false;
        }

        public int RunPrepareCli(string sourcePath)
        {
            string tempChdDir = null;
            string stageDir = null;
            try
            {
                if (string.IsNullOrWhiteSpace(sourcePath))
                {
                    if (IsGameInstalled()) { Console.WriteLine("progress 1 Already built"); Console.Out.Flush(); return 0; }
                    Console.Error.WriteLine("Game files are missing. Please select your Shining Force EXA copy again.");
                    return 1;
                }
                string inputPath = System.IO.Path.GetFullPath(sourcePath);
                bool inputIsDir = Directory.Exists(inputPath);
                bool inputIsChd = false;
                string chdFingerprint = null;
                if (!inputIsDir)
                {
                    string probePath = inputPath;
                    if (string.Equals(System.IO.Path.GetExtension(probePath), ".cue", StringComparison.OrdinalIgnoreCase))
                    {
                        try { probePath = ResolveCueImage(probePath); } catch { }
                    }
                    bool hasChdMagic = HasChdMagic(probePath);
                    inputIsChd = hasChdMagic || string.Equals(System.IO.Path.GetExtension(probePath), ".chd", StringComparison.OrdinalIgnoreCase);
                    if (hasChdMagic)
                        chdFingerprint = ComputeChdHeaderFingerprint(probePath);
                }

                if (IsGameInstalled())
                {
                    string existingDir;
                    if (inputIsChd)
                    {
                        // Do NOT pass raw .chd bytes to DetectDiscRegion() (always fails ISO9660 probe).
                        // First check the fast CHD header fingerprint stamp on installed directories to avoid
                        // re-decompressing 3-4.7 GB when the same CHD is already installed.
                        if (!string.IsNullOrEmpty(chdFingerprint))
                        {
                            var dirsToCheck = new List<string>();
                            if (!string.IsNullOrEmpty(_recompDataDir))
                            {
                                dirsToCheck.Add(GetGameDataDir());
                            }
                            else
                            {
                                string usDir = _portable ? FindInstalledRegionDir(false) : GetGameDataDir();
                                string jpDir = _portable ? FindInstalledRegionDir(true) : null;
                                if (!string.IsNullOrEmpty(usDir)) dirsToCheck.Add(usDir);
                                if (!string.IsNullOrEmpty(jpDir)) dirsToCheck.Add(jpDir);
                            }
                            foreach (string d in dirsToCheck)
                            {
                                string stampedRegion;
                                if (MatchesInstalledChdStamp(d, chdFingerprint, out stampedRegion) &&
                                    IsRegionAlreadyInstalledForPrepare(stampedRegion, out existingDir))
                                {
                                    if (string.IsNullOrEmpty(_recompDataDir))
                                    {
                                        _selectedRegion = stampedRegion;
                                        try { SavePreferences(); } catch { }
                                    }
                                    Console.WriteLine("progress 1 Already built");
                                    Console.Out.Flush();
                                    return 0;
                                }
                            }
                        }
                    }
                    else
                    {
                        string probePath = inputPath;
                        if (!inputIsDir && string.Equals(System.IO.Path.GetExtension(probePath), ".cue", StringComparison.OrdinalIgnoreCase))
                        {
                            try { probePath = ResolveCueImage(probePath); } catch { }
                        }
                        string detected = inputIsDir
                            ? ExaDiscInstaller.DetectFolderRegion(probePath)
                            : ExaDiscInstaller.DetectDiscRegion(probePath);
                        if (IsRegionAlreadyInstalledForPrepare(detected, out existingDir))
                        {
                            if (string.IsNullOrEmpty(_recompDataDir) && (detected == "us" || detected == "jp"))
                            {
                                _selectedRegion = detected;
                                try { SavePreferences(); } catch { }
                            }
                            Console.WriteLine("progress 1 Already built");
                            Console.Out.Flush();
                            return 0;
                        }
                    }
                }
                string targetDir = GetGameDataDir();
                string statusFile = System.IO.Path.Combine(_dataDir, "prepare_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".json");
                int progressBase = 0;
                ExaLauncherStatus.ProgressCallback = (fraction, message) =>
                {
                    Console.WriteLine("progress " + fraction.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " " + (message ?? ""));
                    Console.Out.Flush();
                };
                Console.WriteLine("progress 0.01 Checking Shining Force EXA disc copy...");
                Console.Out.Flush();

                string installedRegion = null;

                if (inputIsDir)
                {
                    installedRegion = ExaDiscInstaller.DetectFolderRegion(inputPath);
                    if (!string.IsNullOrEmpty(installedRegion))
                    {
                        if (!string.IsNullOrEmpty(_recompDataDir))
                            targetDir = GetGameDataDir();
                        else
                        {
                            bool replace;
                            targetDir = ResolveInstallTargetDir(installedRegion, out replace);
                        }
                    }
                    string stageParent = System.IO.Path.GetDirectoryName(targetDir);
                    if (!string.IsNullOrEmpty(stageParent)) Directory.CreateDirectory(stageParent);
                    stageDir = targetDir + ".prepare-stage-" + Guid.NewGuid().ToString("N");
                    ExaDiscInstaller.InstallFolder(inputPath, stageDir, statusFile, default(CancellationToken), progressBase);
                }
                else
                {
                    if (string.Equals(System.IO.Path.GetExtension(inputPath), ".cue", StringComparison.OrdinalIgnoreCase))
                        inputPath = ResolveCueImage(inputPath);
                    bool isChd = HasChdMagic(inputPath);
                    if (isChd || string.Equals(System.IO.Path.GetExtension(inputPath), ".chd", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!isChd) throw new InvalidDataException("This file is not a valid CHD backup.");
                        if (string.IsNullOrEmpty(chdFingerprint))
                            chdFingerprint = ComputeChdHeaderFingerprint(inputPath);
                        string decoder = System.IO.Path.Combine(_launcherDir, "tools", "GeoChdTool.exe");
                        if (!File.Exists(decoder)) throw new FileNotFoundException("The bundled CHD decoder is missing.");
                        long chdBytes = QueryChdSize(decoder, inputPath);
                        string scratchBase = System.IO.Path.GetTempPath();
                        if (string.IsNullOrWhiteSpace(scratchBase) || !Directory.Exists(scratchBase))
                            scratchBase = System.IO.Path.GetDirectoryName(targetDir);
                        Directory.CreateDirectory(scratchBase);
                        EnsureChdDiskSpace(chdBytes, scratchBase, targetDir);
                        tempChdDir = System.IO.Path.Combine(scratchBase, ".sfexa-chd-" + Guid.NewGuid().ToString("N"));
                        Directory.CreateDirectory(tempChdDir);
                        string decodedPath = System.IO.Path.Combine(tempChdDir, "decoded.disc");
                        DecompressChd(decoder, inputPath, decodedPath, statusFile);
                        inputPath = decodedPath;
                        progressBase = 35;
                    }
                    installedRegion = ExaDiscInstaller.DetectDiscRegion(inputPath);
                    string existingDir;
                    if (isChd && IsRegionAlreadyInstalledForPrepare(installedRegion, out existingDir))
                    {
                        WriteInstalledChdStamp(existingDir, installedRegion, chdFingerprint);
                        if (string.IsNullOrEmpty(_recompDataDir))
                        {
                            _selectedRegion = installedRegion;
                            try { SavePreferences(); } catch { }
                        }
                        Console.WriteLine("progress 1 Already built");
                        Console.Out.Flush();
                        return 0;
                    }
                    if (!string.IsNullOrEmpty(installedRegion))
                    {
                        if (!string.IsNullOrEmpty(_recompDataDir))
                        {
                            // Under RecompLauncher, replace {RECOMPLAUNCHER_DATA}/game directly so US <-> JP disc switch
                            // updates the active install (parity with GeoFortress.sh:576-577).
                            targetDir = GetGameDataDir();
                        }
                        else
                        {
                            bool replace;
                            targetDir = ResolveInstallTargetDir(installedRegion, out replace);
                        }
                    }
                    // Stage extraction as a sibling on the exact same volume as targetDir so Directory.Move is atomic.
                    string stageParent = System.IO.Path.GetDirectoryName(targetDir);
                    if (!string.IsNullOrEmpty(stageParent)) Directory.CreateDirectory(stageParent);
                    stageDir = targetDir + ".prepare-stage-" + Guid.NewGuid().ToString("N");
                    ExaDiscInstaller.Install(inputPath, stageDir, statusFile, default(CancellationToken), progressBase);
                    if (isChd && !string.IsNullOrEmpty(installedRegion))
                        WriteInstalledChdStamp(stageDir, installedRegion, chdFingerprint);
                }
                if (string.IsNullOrEmpty(installedRegion))
                {
                    installedRegion = ExaDiscInstaller.DetectFolderRegion(stageDir);
                    if (!string.IsNullOrEmpty(installedRegion))
                    {
                        if (!string.IsNullOrEmpty(_recompDataDir))
                            targetDir = GetGameDataDir();
                        else
                        {
                            bool replace;
                            targetDir = ResolveInstallTargetDir(installedRegion, out replace);
                        }
                    }
                }
                SwapStagingIntoTarget(stageDir, targetDir);
                stageDir = null;
                if (string.IsNullOrEmpty(_recompDataDir) && (installedRegion == "us" || installedRegion == "jp"))
                {
                    _selectedRegion = installedRegion;
                    try { SavePreferences(); } catch { }
                }
                Console.WriteLine("progress 1 Ready");
                Console.Out.Flush();
                return 0;
            }
            catch (InvalidDataException ex) { Console.Error.WriteLine(ex.GetBaseException().Message); return 2; }
            catch (Exception ex) { Console.Error.WriteLine(ex.GetBaseException().Message); return 1; }
            finally
            {
                ExaLauncherStatus.ProgressCallback = null;
                if (tempChdDir != null && Directory.Exists(tempChdDir)) { try { Directory.Delete(tempChdDir, true); } catch { } }
                if (stageDir != null && Directory.Exists(stageDir)) { try { Directory.Delete(stageDir, true); } catch { } }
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
                if (!string.Equals(GetEffectiveBackendSetting(), "parallel", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(GetEffectiveTessellationSetting(), "all", StringComparison.OrdinalIgnoreCase))
                {
                    string discDir = System.IO.Path.GetDirectoryName(elfPath);
                    string policyPath = ResolveWorldBakePolicyPath(runnerExe);
                    string l0OutPath = ResolveWorldL0CachePath(runnerExe, isJp);
                    string roadUvOutPath = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(l0OutPath) ?? _root, "world_road_uv.bin");
                    if (string.IsNullOrEmpty(policyPath) || !File.Exists(policyPath))
                    {
                        Console.Error.WriteLine("World tessellation policy file (b1_profile_policy.json) was not found.");
                        return 2;
                    }
                    string checkOut;
                    bool checkTimedOut, checkCancelled;
                    if (!CheckWorldL0Cache(runnerExe, discDir, policyPath, l0OutPath, CancellationToken.None, 15000, out checkTimedOut, out checkCancelled, out checkOut))
                    {
                        Console.WriteLine("progress 0.00 Building world tessellation cache (0/241)");
                        Console.Out.Flush();
                        bool bakeCancelled;
                        string bakeErr;
                        bool bakeOk = RunWorldL0Bake(
                            runnerExe, discDir, policyPath, l0OutPath, roadUvOutPath,
                            CancellationToken.None,
                            (done, total, stageId) =>
                            {
                                double frac = total > 0 ? Math.Max(0.0, Math.Min(1.0, (double)done / total)) : 0.0;
                                Console.WriteLine(string.Format(
                                    System.Globalization.CultureInfo.InvariantCulture,
                                    "progress {0:0.00} Building world tessellation cache ({1}/{2})",
                                    frac, done, total));
                                Console.Out.Flush();
                            },
                            out bakeCancelled,
                            out bakeErr);
                        if (!bakeOk)
                        {
                            Console.Error.WriteLine("Failed to build world tessellation cache: " + bakeErr);
                            return 1;
                        }
                    }
                }
                int exitCode = 0;
                int restartCount = 0;
                while (true)
                {
                    RotateLogs();
                    string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
                    string logOut = System.IO.Path.Combine(_dataDir, "game_" + stamp + ".log");
                    string logErr = System.IO.Path.Combine(_dataDir, "game_" + stamp + ".err");
                    var psi = BuildRunnerStartInfo(runnerExe, elfPath);
                    var outLog = new BoundedLogState();
                    var errLog = new BoundedLogState();
                    using (var outWriter = new StreamWriter(logOut, false, Encoding.UTF8))
                    using (var errWriter = new StreamWriter(logErr, false, Encoding.UTF8))
                    using (var proc = new Process { StartInfo = psi })
                    {
                        proc.OutputDataReceived += (s, e) => { if (e.Data != null) lock (outWriter) { WriteBoundedLogLine(outWriter, outLog, e.Data); } };
                        proc.ErrorDataReceived += (s, e) =>
                        {
                            if (e.Data == null) return;
                            lock (errWriter) { WriteBoundedLogLine(errWriter, errLog, e.Data); }
                            lock (outWriter) { WriteBoundedLogLine(outWriter, outLog, "[err] " + e.Data); }
                        };
                        if (!proc.Start()) throw new InvalidOperationException("Failed to start ps2EntryRunner.exe.");
                        proc.BeginOutputReadLine();
                        proc.BeginErrorReadLine();
                        proc.WaitForExit();
                        exitCode = proc.ExitCode;
                        lock (errWriter) { FlushBoundedLogTail(errWriter, errLog); }
                        lock (outWriter) { FlushBoundedLogTail(outWriter, outLog); }
                    }
                    SyncRunnerIniToRuntime(runnerExe);
                    if (exitCode == 75 && ++restartCount <= 16) continue;
                    break;
                }
                SyncRuntimeSettingsToExternal();
                return exitCode;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex.GetBaseException().Message); return 1; }
        }

        public int Run(bool renderOnly, bool renderSettings, bool renderCompat, string renderThemeOverride = null, int renderSettingsTab = 0, string renderLangOverride = null, int renderControlsMode = 0, bool renderSimIgpu = false)
        {
            _compatRenderSimIgpu = renderOnly && renderCompat && renderSimIgpu;
            if (!string.IsNullOrEmpty(renderThemeOverride))
                _settings["PS2X_THEME"] = renderThemeOverride;
            if (!string.IsNullOrEmpty(renderLangOverride))
            {
                _settings["PS2X_LANG"] = renderLangOverride;
                LauncherI18n.SetLangSetting(renderLangOverride);
            }
            BuildWindow();
            if (renderOnly)
            {
                _window.Show();
                if (renderSettings)
                {
                    int clampedTab = Math.Max(0, Math.Min(6, renderSettingsTab));
                    OpenSettingsModal(clampedTab);
                    if (clampedTab == 5 && renderControlsMode == 1)
                        SetControlsMode(1);
                    if (!string.IsNullOrEmpty(renderLangOverride))
                    {
                        _settings["PS2X_LANG"] = renderLangOverride;
                        _editIntent["PS2X_LANG"] = renderLangOverride;
                        LauncherI18n.SetLangSetting(renderLangOverride);
                        ApplyLocalization();
                    }
                    if (!string.IsNullOrEmpty(renderThemeOverride))
                        ApplyTheme(renderThemeOverride);
                    UpdateSaveButtonDirtyState();
                }
                else if (renderCompat)
                {
                    RunSystemCompatibilityCheck();
                    var until = DateTime.UtcNow.AddMilliseconds(12000);
                    while (!_compatCheckComplete && DateTime.UtcNow < until)
                    {
                        _window.Dispatcher.Invoke(DispatcherPriority.Background, new Action(delegate { }));
                        Thread.Sleep(30);
                    }
                    _window.Dispatcher.Invoke(DispatcherPriority.Render, new Action(delegate { }));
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
                string tabSuffix = renderSettings ? ("-tab" + Math.Max(0, Math.Min(6, renderSettingsTab))) : "";
                string langSuffix = !string.IsNullOrEmpty(renderLangOverride) ? ("-" + renderLangOverride) : "";
                string suffix = !string.IsNullOrEmpty(renderThemeOverride) ? ("-" + renderThemeOverride) : "";
                string igpuSuffix = _compatRenderSimIgpu ? "-igpu" : "";
                string outName = (renderCompat ? "compat-panel" : renderSettings ? "settings-panel" : "prototype") + tabSuffix + langSuffix + suffix + igpuSuffix + ".png";
                using (var fs = File.Create(System.IO.Path.Combine(_dataDir, outName)))
                    enc.Save(fs);
                _settingsSessionOpen = false;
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
        private static void LogUnhandledException(string rootDir, string source, Exception ex)
        {
            try
            {
                string recompData = (Environment.GetEnvironmentVariable("RECOMPLAUNCHER_DATA") ?? "").Trim();
                string logDir = !string.IsNullOrEmpty(recompData)
                    ? System.IO.Path.Combine(recompData, "logs")
                    : System.IO.Path.Combine(rootDir, "generated", "launcher");
                Directory.CreateDirectory(logDir);
                string logPath = System.IO.Path.Combine(logDir, "launcher_crash.log");
                string entry = string.Format(
                    "[{0}] Unhandled {1} exception:{2}{3}{2}{2}",
                    DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss 'UTC'"),
                    source,
                    Environment.NewLine,
                    ex != null ? ex.ToString() : "(null)");
                File.AppendAllText(logPath, entry, new UTF8Encoding(false));
            }
            catch { }
        }

        [STAThread]
        private static int Main(string[] args)
        {
            bool checkOnly = false;
            bool renderOnly = false;
            bool renderSettings = false;
            bool renderCompat = false;
            bool renderSimIgpu = false;
            string renderThemeOverride = null;
            int renderSettingsTab = 0;
            int renderControlsMode = 0;
            string renderLangOverride = null;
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
                else if (arg == "--render-sim-igpu") { renderOnly = true; renderCompat = true; renderSimIgpu = true; }
                else if (arg == "--render-dark") { renderOnly = true; renderThemeOverride = "dark"; }
                else if (arg == "--render-light") { renderOnly = true; renderThemeOverride = "light"; }
                else if (arg.StartsWith("--render-tab=", StringComparison.OrdinalIgnoreCase))
                {
                    int parsedTab;
                    if (int.TryParse(arg.Substring("--render-tab=".Length), out parsedTab))
                        renderSettingsTab = parsedTab;
                }
                else if (arg.StartsWith("--render-lang=", StringComparison.OrdinalIgnoreCase))
                    renderLangOverride = arg.Substring("--render-lang=".Length).Trim().ToLowerInvariant();
                else if (string.Equals(arg, "--render-controls-mode=gamepad", StringComparison.OrdinalIgnoreCase))
                    renderControlsMode = 1;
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

            if (!checkOnly && !renderOnly)
            {
                AppDomain.CurrentDomain.UnhandledException += (sender, ev) =>
                {
                    LogUnhandledException(rootDir, "AppDomain", ev.ExceptionObject as Exception);
                };
                Dispatcher.CurrentDispatcher.UnhandledException += (sender, ev) =>
                {
                    LogUnhandledException(rootDir, "Dispatcher", ev.Exception);
                    try
                    {
                        MessageBox.Show(
                            "An unexpected launcher error occurred (details written to launcher_crash.log):\r\n\r\n" + ev.Exception.Message,
                            "Project Geo-Fortress", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                    catch { }
                    ev.Handled = true;
                };
            }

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
                        try { locked = mutex.WaitOne(0); }
                        catch (AbandonedMutexException) { locked = true; }
                        if (!locked)
                        {
                            IntPtr existingHwnd = NativeMethods.FindExistingLauncherWindow();
                            if (existingHwnd != IntPtr.Zero)
                            {
                                NativeMethods.ShowWindow(existingHwnd, NativeMethods.IsIconic(existingHwnd) ? 9 : 5);
                                NativeMethods.SetForegroundWindow(existingHwnd);
                                return 0;
                            }
                            LauncherI18n.SetLangSetting("auto");
                            MessageBox.Show(LauncherI18n.Tr("The launcher is already open."), "Project Geo-Fortress", MessageBoxButton.OK, MessageBoxImage.Information);
                            return 0;
                        }
                    }
                    try
                    {
                        var app = new LauncherApp(rootDir, launcherDir, renderOnly);
                        return app.Run(renderOnly, renderSettings, renderCompat, renderThemeOverride, renderSettingsTab, renderLangOverride, renderControlsMode, renderSimIgpu);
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
