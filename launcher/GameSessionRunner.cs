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
    internal sealed partial class LauncherApp
    {
        private const long MaxSessionLogBytes = 16L * 1024 * 1024;
        private const int LogTailCapacity = 64;

        internal sealed class BoundedLogState
        {
            public long WrittenBytes;
            public bool Truncated;
            public readonly string[] Tail = new string[LogTailCapacity];
            public int TailHead;
            public int TailCount;
        }

        internal static void WriteBoundedLogLine(StreamWriter writer, BoundedLogState state, string line)
        {
            string safeLine = line ?? "";
            if (state.Truncated)
            {
                state.Tail[state.TailHead] = safeLine.Length > 8192 ? safeLine.Substring(0, 8192) : safeLine;
                state.TailHead = (state.TailHead + 1) % LogTailCapacity;
                if (state.TailCount < LogTailCapacity) state.TailCount++;
                return;
            }
            long bytes = Encoding.UTF8.GetByteCount(safeLine) + Encoding.UTF8.GetByteCount(Environment.NewLine);
            if (state.WrittenBytes + bytes > MaxSessionLogBytes)
            {
                state.Truncated = true;
                try
                {
                    writer.WriteLine("[launcher] Log size limit (16 MB) reached; further output suppressed (keeping last 64 lines before exit).");
                }
                catch (IOException) { }
                state.Tail[0] = safeLine.Length > 8192 ? safeLine.Substring(0, 8192) : safeLine;
                state.TailHead = 1 % LogTailCapacity;
                state.TailCount = 1;
                return;
            }
            try
            {
                writer.WriteLine(safeLine);
                state.WrittenBytes += bytes;
            }
            catch (IOException)
            {
                state.Truncated = true;
                state.Tail[0] = safeLine.Length > 8192 ? safeLine.Substring(0, 8192) : safeLine;
                state.TailHead = 1 % LogTailCapacity;
                state.TailCount = 1;
            }
        }

        internal static void FlushBoundedLogTail(StreamWriter writer, BoundedLogState state)
        {
            if (!state.Truncated || state.TailCount <= 0) return;
            try
            {
                writer.WriteLine("--- [launcher] tail (last " + state.TailCount + " lines before exit) ---");
                int start = (state.TailHead - state.TailCount + LogTailCapacity) % LogTailCapacity;
                for (int i = 0; i < state.TailCount; i++)
                    writer.WriteLine(state.Tail[(start + i) % LogTailCapacity]);
                writer.Flush();
            }
            catch (IOException) { }
        }

        private void RotateLogs()
        {
            string[] patterns = { "game_*.log", "game_*.err", "install_*.json", "prepare_*.json" };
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
            if (string.IsNullOrEmpty(_externalSettingsFile) && File.Exists(_runtimeSettingsFile))
            {
                string targetIni = System.IO.Path.ChangeExtension(runnerSource, ".settings.ini");
                if (!string.Equals(targetIni, _runtimeSettingsFile, StringComparison.OrdinalIgnoreCase))
                {
                    try { CopyFileAtomic(_runtimeSettingsFile, targetIni); } catch { }
                }
            }
            if (string.IsNullOrEmpty(_externalSettingsFile))
            {
                string targetCtrl = System.IO.Path.ChangeExtension(runnerSource, ".controls.ini");
                if (!string.Equals(targetCtrl, _runtimeControlsFile, StringComparison.OrdinalIgnoreCase))
                {
                    if (File.Exists(_runtimeControlsFile))
                    {
                        try { CopyFileAtomic(_runtimeControlsFile, targetCtrl); } catch { }
                    }
                    else if (File.Exists(targetCtrl))
                    {
                        try { File.Delete(targetCtrl); } catch { }
                    }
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
                    CopyFileAtomic(fi.FullName, dest);
            }
            string roadUvSrc = System.IO.Path.Combine(srcDir, "world_road_uv.bin");
            if (!File.Exists(roadUvSrc))
                roadUvSrc = System.IO.Path.Combine(_root, "generated", "world_road_uv.bin");
            if (File.Exists(roadUvSrc))
            {
                var fiRoad = new FileInfo(roadUvSrc);
                string destRoad = System.IO.Path.Combine(_runnerDirectory, "world_road_uv.bin");
                var existingRoad = new FileInfo(destRoad);
                if (!existingRoad.Exists || existingRoad.Length != fiRoad.Length || existingRoad.LastWriteTimeUtc != fiRoad.LastWriteTimeUtc)
                    CopyFileAtomic(fiRoad.FullName, destRoad);
            }
            string policySrc = ResolveWorldBakePolicyPath(runnerSource);
            if (!string.IsNullOrEmpty(policySrc) && File.Exists(policySrc))
            {
                var fiPol = new FileInfo(policySrc);
                string destPol = System.IO.Path.Combine(_runnerDirectory, "b1_profile_policy.json");
                var existingPol = new FileInfo(destPol);
                if (!existingPol.Exists || existingPol.Length != fiPol.Length || existingPol.LastWriteTimeUtc != fiPol.LastWriteTimeUtc)
                    CopyFileAtomic(fiPol.FullName, destPol);
            }
            string srcUpscalers = System.IO.Path.Combine(srcDir, "upscalers");
            if (Directory.Exists(srcUpscalers))
            {
                string dstUpscalers = System.IO.Path.Combine(_runnerDirectory, "upscalers");
                Directory.CreateDirectory(dstUpscalers);
                foreach (var dll in new DirectoryInfo(srcUpscalers).GetFiles("*.dll"))
                {
                    string dest = System.IO.Path.Combine(dstUpscalers, dll.Name);
                    var existing = new FileInfo(dest);
                    if (!existing.Exists || existing.Length != dll.Length || existing.LastWriteTimeUtc != dll.LastWriteTimeUtc)
                        CopyFileAtomic(dll.FullName, dest);
                }
            }
            if (!File.Exists(_runtimeSettingsFile))
            {
                string origIni = System.IO.Path.ChangeExtension(runnerSource, ".settings.ini");
                if (File.Exists(origIni)) CopyFileAtomic(origIni, _runtimeSettingsFile);
            }
            string copiedRunner = System.IO.Path.Combine(_runnerDirectory, System.IO.Path.GetFileName(runnerSource));
            if (File.Exists(_runtimeSettingsFile))
            {
                string copiedIni = System.IO.Path.ChangeExtension(copiedRunner, ".settings.ini");
                if (!string.Equals(copiedIni, _runtimeSettingsFile, StringComparison.OrdinalIgnoreCase))
                {
                    try { CopyFileAtomic(_runtimeSettingsFile, copiedIni); } catch { }
                }
            }
            string copiedCtrl = System.IO.Path.ChangeExtension(copiedRunner, ".controls.ini");
            if (!string.Equals(copiedCtrl, _runtimeControlsFile, StringComparison.OrdinalIgnoreCase))
            {
                if (File.Exists(_runtimeControlsFile))
                {
                    try { CopyFileAtomic(_runtimeControlsFile, copiedCtrl); } catch { }
                }
                else if (File.Exists(copiedCtrl))
                {
                    try { File.Delete(copiedCtrl); } catch { }
                }
            }
            return copiedRunner;
        }

        private ProcessStartInfo BuildRunnerStartInfo(string runnerExe, string elfPath, bool syncFromIni = true)
        {
            var psi = new ProcessStartInfo
            {
                FileName = runnerExe,
                Arguments = QuoteWindowsArg(elfPath),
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

            // Let GeoFortress.exe own exit-code-75 restarts (renderer switch, GPU change, DLSS FG, Restart Now)
            // so logs, window state, and RecompLauncher .settings.ini sync remain intact.
            psi.EnvironmentVariables["SFEXA_LAUNCHER_HANDOFF"] = "1";
            if (!string.IsNullOrEmpty(_externalSettingsFile))
                psi.EnvironmentVariables["PS2X_SETTINGS_FILE"] = _externalSettingsFile;
            if (!string.IsNullOrEmpty(_recompDataDir))
            {
                psi.EnvironmentVariables["PS2X_UPSCALER_DIR"] = UpscalerDir();
                if (ShowHdPackUi)
                {
                    string hdDir = HdPackDir();
                    if (Directory.Exists(hdDir))
                        psi.EnvironmentVariables["PS2X_HD_PACK_DIR"] = hdDir;
                }
            }

            string mcRoot = GetSaveCardRoot();
            Directory.CreateDirectory(System.IO.Path.Combine(mcRoot, "mc0"));
            Directory.CreateDirectory(System.IO.Path.Combine(mcRoot, "mc1"));
            psi.EnvironmentVariables["PS2X_MC_ROOT"] = mcRoot;
            if (_portable || !string.IsNullOrEmpty(_recompDataDir))
            {
                string stateDir = System.IO.Path.Combine(mcRoot, "states");
                Directory.CreateDirectory(stateDir);
                psi.EnvironmentVariables["PS2X_STATE_DIR"] = stateDir;
            }
            try
            {
                string shotsDir = GetScreenshotsDir();
                psi.EnvironmentVariables["PS2X_SCREENSHOT_DIR"] = shotsDir;
            }
            catch { }

            Dictionary<string, string> snap;
            string selectedGpuSnap;
            string debugEnvSnap;
            lock (_settingsSync)
            {
                if (syncFromIni) SyncFromRunnerIni();
                snap = new Dictionary<string, string>(_settings, StringComparer.OrdinalIgnoreCase);
                selectedGpuSnap = _selectedGpu;
                debugEnvSnap = _debugEnvText;
            }

            string fps60, targetFps;
            SplitUnifiedFps(snap["PS2X_UNIFIED_FPS"], out fps60, out targetFps);
            psi.EnvironmentVariables["PS2X_60FPS"] = fps60;
            psi.EnvironmentVariables["PS2X_TARGET_FPS"] = targetFps;

            foreach (var spec in OptionSpecs)
            {
                if (!spec.VirtualKey && spec.Tab != "Debug" && spec.Key != "PS2X_STATE_LOAD" &&
                    spec.Key.StartsWith("PS2X_", StringComparison.OrdinalIgnoreCase))
                    psi.EnvironmentVariables[spec.Key] = (!ShowHdPackUi && IsHdPackKey(spec.Key)) ? "0" : snap[spec.Key];
            }
            psi.EnvironmentVariables["PS2X_WINDOW_MODE"] = snap["windowMode"];
            if (!string.IsNullOrWhiteSpace(selectedGpuSnap) && !string.Equals(selectedGpuSnap, "auto", StringComparison.OrdinalIgnoreCase))
                psi.EnvironmentVariables["PS2X_VK_GPU"] = selectedGpuSnap.Trim();
            else
                psi.EnvironmentVariables.Remove("PS2X_VK_GPU");
            psi.EnvironmentVariables["PS2X_480P"] = "0";
            psi.EnvironmentVariables["PS2X_PROGRESSIVE_TEST"] = "1";
            psi.EnvironmentVariables["PS2X_CIRCUIT_SCANOUT"] = "1";
            psi.EnvironmentVariables["PS2X_WIDESCREEN"] = "0";
            psi.EnvironmentVariables["PS2X_EE_CYCLE_SCALE"] = snap.ContainsKey("PS2X_EE_CYCLE_SCALE") ? snap["PS2X_EE_CYCLE_SCALE"] : "0";
            psi.EnvironmentVariables.Remove("PS2X_NATIVE_DRAW");

            if (snap.ContainsKey("PS2X_STATE_LOAD") && !string.IsNullOrEmpty(snap["PS2X_STATE_LOAD"]))
                psi.EnvironmentVariables["PS2X_STATE_LOAD"] = snap["PS2X_STATE_LOAD"];
            else
                psi.EnvironmentVariables.Remove("PS2X_STATE_LOAD");
            if (snap.ContainsKey("PS2X_DRAWSTATS") && snap["PS2X_DRAWSTATS"] == "1")
                psi.EnvironmentVariables["PS2X_DRAWSTATS"] = "1";
            else
                psi.EnvironmentVariables.Remove("PS2X_DRAWSTATS");
            if (snap.ContainsKey("PS2X_DIALOG_TRACE") && snap["PS2X_DIALOG_TRACE"] == "1")
                psi.EnvironmentVariables["PS2X_DIALOG_TRACE"] = "1";
            else
                psi.EnvironmentVariables.Remove("PS2X_DIALOG_TRACE");

            bool wide = snap["PS2X_ASPECT"] != "4:3";
            psi.EnvironmentVariables["PS2X_SIDE_EXPANSION"] = wide ? "1" : "0";
            psi.EnvironmentVariables["PS2X_SIDE_GS_READY"] = wide ? "1" : "0";
            psi.EnvironmentVariables["PS2X_ORIGINAL_43"] = wide ? "0" : "1";
            if (wide) psi.EnvironmentVariables["PS2X_GIF_VIEWPORT_QWORD"] = "0x2DA";
            else psi.EnvironmentVariables.Remove("PS2X_GIF_VIEWPORT_QWORD");

            var overrideKeys = new List<string>();
            if (!string.IsNullOrWhiteSpace(debugEnvSnap))
            {
                foreach (string rawLine in debugEnvSnap.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string line = rawLine.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    if (k.Length == 0) continue;
                    if (v.Length == 0) psi.EnvironmentVariables.Remove(k);
                    else
                    {
                        psi.EnvironmentVariables[k] = v;
                        if (k.StartsWith("PS2X_", StringComparison.OrdinalIgnoreCase))
                            overrideKeys.Add(k);
                    }
                }
            }
            if (overrideKeys.Count > 0)
                psi.EnvironmentVariables["PS2X_OVERRIDE_KEYS"] = string.Join(",", overrideKeys.ToArray());
            else
                psi.EnvironmentVariables.Remove("PS2X_OVERRIDE_KEYS");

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

        private string GetDebugEnvOverride(string key)
        {
            string snap;
            lock (_settingsSync) { snap = _debugEnvText; }
            if (string.IsNullOrWhiteSpace(snap)) return null;
            string found = null;
            foreach (string rawLine in snap.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string k = line.Substring(0, eq).Trim();
                if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase))
                    found = line.Substring(eq + 1).Trim();
            }
            return string.IsNullOrWhiteSpace(found) ? null : found;
        }

        private string GetEffectiveBackendSetting()
        {
            string dbg = GetDebugEnvOverride("PS2X_GS_BACKEND");
            if (!string.IsNullOrEmpty(dbg)) return dbg.Trim().ToLowerInvariant();
            string val = "engine";
            lock (_settingsSync)
            {
                if (_settings.ContainsKey("PS2X_GS_BACKEND") && !string.IsNullOrWhiteSpace(_settings["PS2X_GS_BACKEND"]))
                    val = _settings["PS2X_GS_BACKEND"];
            }
            return val.Trim().ToLowerInvariant();
        }

        private string GetEffectiveTessellationSetting()
        {
            string dbg = GetDebugEnvOverride("PS2X_TESSELLATION");
            if (!string.IsNullOrEmpty(dbg)) return NormalizeTessellation(dbg);
            string val = "off";
            lock (_settingsSync)
            {
                if (_settings.ContainsKey("PS2X_TESSELLATION"))
                    val = _settings["PS2X_TESSELLATION"];
            }
            return NormalizeTessellation(val);
        }

        private string ResolveWorldL0CachePath(string runnerExe, bool isJp)
        {
            string envOverride = GetDebugEnvOverride("PS2X_WORLD_L0_CACHE");
            if (string.IsNullOrEmpty(envOverride))
                envOverride = (Environment.GetEnvironmentVariable("PS2X_WORLD_L0_CACHE") ?? "").Trim();
            if (!string.IsNullOrEmpty(envOverride))
                return envOverride;

            string fileName = isJp ? "world_subdiv_l0_jp.bin" : "world_subdiv_l0_us.bin";
            if (!string.IsNullOrEmpty(_recompDataDir))
                return System.IO.Path.Combine(_recompDataDir, "cache", fileName);
            string exeDir = System.IO.Path.GetDirectoryName(runnerExe) ?? _root;
            return System.IO.Path.Combine(exeDir, "cache", fileName);
        }

        private string ResolveWorldBakePolicyPath(string runnerExe)
        {
            var candidates = new List<string>();
            string envOverride = GetDebugEnvOverride("PS2X_WORLD_BAKE_POLICY");
            if (string.IsNullOrEmpty(envOverride))
                envOverride = (Environment.GetEnvironmentVariable("PS2X_WORLD_BAKE_POLICY") ?? "").Trim();
            if (!string.IsNullOrEmpty(envOverride))
                candidates.Add(envOverride);

            string exeDir = !string.IsNullOrEmpty(runnerExe) ? System.IO.Path.GetDirectoryName(runnerExe) : null;
            if (!string.IsNullOrEmpty(exeDir))
            {
                candidates.Add(System.IO.Path.Combine(exeDir, "b1_profile_policy.json"));
                candidates.Add(System.IO.Path.Combine(exeDir, "generated", "b1_profile_policy.json"));
            }
            if (!string.IsNullOrEmpty(_recompDataDir))
                candidates.Add(System.IO.Path.Combine(_recompDataDir, "b1_profile_policy.json"));
            if (!string.IsNullOrEmpty(_root))
            {
                candidates.Add(System.IO.Path.Combine(_root, "b1_profile_policy.json"));
                candidates.Add(System.IO.Path.Combine(_root, "generated", "b1_profile_policy.json"));
                try { candidates.Add(System.IO.Path.GetFullPath(System.IO.Path.Combine(_root, "..", "tex_extract", "b1_profile_policy.json"))); } catch { }
            }
            if (!string.IsNullOrEmpty(exeDir))
            {
                try { candidates.Add(System.IO.Path.GetFullPath(System.IO.Path.Combine(exeDir, "..", "..", "tex_extract", "b1_profile_policy.json"))); } catch { }
                try { candidates.Add(System.IO.Path.GetFullPath(System.IO.Path.Combine(exeDir, "..", "..", "..", "tex_extract", "b1_profile_policy.json"))); } catch { }
                try { candidates.Add(System.IO.Path.GetFullPath(System.IO.Path.Combine(exeDir, "..", "..", "..", "..", "tex_extract", "b1_profile_policy.json"))); } catch { }
            }

            foreach (string c in candidates)
            {
                if (!string.IsNullOrEmpty(c) && File.Exists(c))
                    return c;
            }
            return null;
        }

        private static readonly Regex WorldBakeProgressRegex =
            new Regex(@"^\[bake\]\s+(\d+)\s*/\s*(\d+)\s+(\S+)", RegexOptions.Compiled);

        internal static bool TryParseWorldBakeProgressLine(string line, out int done, out int total, out string stageId)
        {
            done = 0;
            total = 0;
            stageId = "";
            if (string.IsNullOrWhiteSpace(line)) return false;
            var m = WorldBakeProgressRegex.Match(line.Trim());
            if (!m.Success) return false;
            if (!int.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out done)) return false;
            if (!int.TryParse(m.Groups[2].Value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out total) || total <= 0) return false;
            stageId = m.Groups[3].Value;
            return true;
        }

        private static void CleanupWorldBakeTmpFiles(string l0OutPath, string roadUvOutPath)
        {
            try
            {
                if (!string.IsNullOrEmpty(l0OutPath) && File.Exists(l0OutPath + ".tmp"))
                    File.Delete(l0OutPath + ".tmp");
            }
            catch { }
            try
            {
                if (!string.IsNullOrEmpty(roadUvOutPath) && File.Exists(roadUvOutPath + ".tmp"))
                    File.Delete(roadUvOutPath + ".tmp");
            }
            catch { }
        }

        private static bool CheckWorldL0Cache(string runnerExe, string discDir, string policyPath,
                                              string l0OutPath, CancellationToken ct, int timeoutMs,
                                              out bool timedOut, out bool cancelled, out string statusLine)
        {
            timedOut = false;
            cancelled = false;
            statusLine = "";
            if (ct.IsCancellationRequested)
            {
                cancelled = true;
                return false;
            }
            var psi = new ProcessStartInfo
            {
                FileName = runnerExe,
                Arguments = "--check-world-cache --disc-dir " + QuoteWindowsArg(discDir) +
                            " --policy " + QuoteWindowsArg(policyPath) +
                            " --out " + QuoteWindowsArg(l0OutPath),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            var outBuf = new StringBuilder();
            using (var proc = new Process { StartInfo = psi })
            {
                proc.OutputDataReceived += (s, e) => { if (e.Data != null) lock (outBuf) { if (outBuf.Length > 0) outBuf.AppendLine(); outBuf.Append(e.Data); } };
                proc.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (outBuf) { if (outBuf.Length > 0) outBuf.AppendLine(); outBuf.Append(e.Data); } };
                if (!proc.Start()) return false;
                using (ct.Register(() =>
                {
                    try { if (!proc.HasExited) proc.Kill(); } catch { }
                }))
                {
                    proc.BeginOutputReadLine();
                    proc.BeginErrorReadLine();
                    if (!proc.WaitForExit(timeoutMs))
                    {
                        try { if (!proc.HasExited) proc.Kill(); } catch { }
                        try { proc.WaitForExit(1000); } catch { }
                        timedOut = !ct.IsCancellationRequested;
                        cancelled = ct.IsCancellationRequested;
                        statusLine = timedOut ? "timeout" : "cancelled";
                        return false;
                    }
                }
                if (ct.IsCancellationRequested)
                {
                    cancelled = true;
                    statusLine = "cancelled";
                    return false;
                }
                statusLine = outBuf.ToString().Trim();
                return proc.ExitCode == 0;
            }
        }

        private static bool RunWorldL0Bake(string runnerExe, string discDir, string policyPath,
                                           string l0OutPath, string roadUvOutPath,
                                           CancellationToken ct,
                                           Action<int, int, string> onProgress,
                                           out bool cancelled,
                                           out string errorMsg)
        {
            cancelled = false;
            errorMsg = "";
            string outDir = System.IO.Path.GetDirectoryName(l0OutPath);
            if (!string.IsNullOrEmpty(outDir))
                Directory.CreateDirectory(outDir);

            // Default user-safe thread cap inside runner (never pass --threads from launcher!).
            var psi = new ProcessStartInfo
            {
                FileName = runnerExe,
                Arguments = "--bake-world-cache --disc-dir " + QuoteWindowsArg(discDir) +
                            " --policy " + QuoteWindowsArg(policyPath) +
                            " --out " + QuoteWindowsArg(l0OutPath) +
                            " --road-uv-out " + QuoteWindowsArg(roadUvOutPath),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            var errLines = new List<string>();
            using (var proc = new Process { StartInfo = psi })
            {
                proc.OutputDataReceived += (s, e) =>
                {
                    if (e.Data == null) return;
                    int done, total;
                    string stageId;
                    if (TryParseWorldBakeProgressLine(e.Data, out done, out total, out stageId))
                    {
                        if (onProgress != null) onProgress(done, total, stageId);
                    }
                };
                proc.ErrorDataReceived += (s, e) =>
                {
                    if (string.IsNullOrWhiteSpace(e.Data)) return;
                    lock (errLines)
                    {
                        if (errLines.Count >= 12) errLines.RemoveAt(0);
                        errLines.Add(e.Data.Trim());
                    }
                };
                if (!proc.Start())
                {
                    errorMsg = "Failed to start ps2EntryRunner.exe for world cache build.";
                    return false;
                }
                using (ct.Register(() =>
                {
                    try { if (!proc.HasExited) proc.Kill(); } catch { }
                }))
                {
                    proc.BeginOutputReadLine();
                    proc.BeginErrorReadLine();
                    proc.WaitForExit();
                }

                if (ct.IsCancellationRequested)
                {
                    cancelled = true;
                    CleanupWorldBakeTmpFiles(l0OutPath, roadUvOutPath);
                    return false;
                }
                if (proc.ExitCode != 0)
                {
                    CleanupWorldBakeTmpFiles(l0OutPath, roadUvOutPath);
                    lock (errLines)
                    {
                        errorMsg = errLines.Count > 0
                            ? string.Join(Environment.NewLine, errLines.ToArray())
                            : ("exit code " + proc.ExitCode);
                    }
                    return false;
                }
                return true;
            }
        }

        private int _worldCacheProbeGeneration = 0;
        private bool _worldCacheCanRebuild = true;
        private string _worldCacheStatusKey = "Checking...";

        private static bool HasDiscFilesForWorldBake(string discDir)
        {
            if (string.IsNullOrEmpty(discDir) || !Directory.Exists(discDir)) return false;
            bool hasImg = false, hasInfo = false;
            try
            {
                foreach (string f in Directory.GetFiles(discDir))
                {
                    string n = System.IO.Path.GetFileName(f);
                    if (string.Equals(n, "DIRIMAGE.DAT", StringComparison.OrdinalIgnoreCase)) hasImg = true;
                    else if (string.Equals(n, "DIRINFO.BIN", StringComparison.OrdinalIgnoreCase)) hasInfo = true;
                }
            }
            catch { return false; }
            return hasImg && hasInfo;
        }

        private void ApplyWorldCacheStatusUi(string statusKey, bool canRebuild)
        {
            _worldCacheStatusKey = statusKey;
            _worldCacheCanRebuild = canRebuild;
            string disp = LauncherI18n.Tr(statusKey);
            Brush col = BrushFromHex(statusKey == "Valid"
                ? (_isDarkTheme ? "#6BD296" : "#246B43")
                : (statusKey == "Missing" || statusKey == "Stale")
                    ? (_isDarkTheme ? "#E5B45B" : "#9E6312")
                    : (_isDarkTheme ? "#8491A3" : "#6B6357"));
            if (_worldCacheStatusText != null)
            {
                _worldCacheStatusText.Text = LauncherI18n.Tr("Status") + ": " + disp;
                _worldCacheStatusText.Foreground = col;
            }
            if (_graphicsWorldCacheStatusText != null)
            {
                _graphicsWorldCacheStatusText.Text = disp;
                _graphicsWorldCacheStatusText.Foreground = col;
            }
            if (_rebuildWorldCacheBtn != null)
            {
                _rebuildWorldCacheBtn.IsEnabled = !_busy && !_worldBakeBusy && canRebuild;
                ToolTipService.SetShowOnDisabled(_rebuildWorldCacheBtn, true);
                _rebuildWorldCacheBtn.ToolTip = canRebuild
                    ? null
                    : LauncherI18n.Tr("Disc files (DIRIMAGE.DAT) were not found to build world cache.");
            }
            if (_graphicsWorldCacheRebuildBtn != null)
            {
                bool native = !_optionControls.ContainsKey("PS2X_GS_BACKEND") || _optionControls["PS2X_GS_BACKEND"].SelectedIndex == 0;
                _graphicsWorldCacheRebuildBtn.IsEnabled = native && !_busy && !_worldBakeBusy && canRebuild;
                ToolTipService.SetShowOnDisabled(_graphicsWorldCacheRebuildBtn, true);
                _graphicsWorldCacheRebuildBtn.ToolTip = !native
                    ? LauncherI18n.Tr("Requires Geo renderer.")
                    : (!canRebuild ? LauncherI18n.Tr("Disc files (DIRIMAGE.DAT) were not found to build world cache.") : null);
            }
        }

        private void ProbeWorldCacheStatusAsync()
        {
            int gen = Interlocked.Increment(ref _worldCacheProbeGeneration);
            ApplyWorldCacheStatusUi("Checking...", false);
            bool isJp;
            string expectedHash;
            string elfPath = ResolveElfPath(out isJp, out expectedHash);
            string discDir = !string.IsNullOrEmpty(elfPath) ? System.IO.Path.GetDirectoryName(elfPath) : "";
            string runnerExe = ResolveGpuProbeExe();
            string policyPath = ResolveWorldBakePolicyPath(runnerExe);
            string l0OutPath = !string.IsNullOrEmpty(runnerExe) ? ResolveWorldL0CachePath(runnerExe, isJp) : "";

            ThreadPool.QueueUserWorkItem(_ =>
            {
                string statusKey = "Missing";
                bool canRebuild = false;
                try
                {
                    bool hasDisc = HasDiscFilesForWorldBake(discDir);
                    bool hasPolicy = !string.IsNullOrEmpty(policyPath) && File.Exists(policyPath);
                    bool hasRunner = !string.IsNullOrEmpty(runnerExe) && File.Exists(runnerExe);
                    canRebuild = hasDisc && hasPolicy && hasRunner;

                    if (!hasDisc)
                    {
                        statusKey = "No disc";
                    }
                    else if (!hasPolicy || !hasRunner || string.IsNullOrEmpty(l0OutPath) || !File.Exists(l0OutPath))
                    {
                        statusKey = "Missing";
                    }
                    else
                    {
                        string checkOut;
                        bool valid = CheckWorldL0CacheWithTimeout(runnerExe, discDir, policyPath, l0OutPath, 5000, out checkOut);
                        statusKey = valid ? "Valid" : "Stale";
                    }
                }
                catch
                {
                    statusKey = "Missing";
                }
                if (_window != null)
                {
                    SafeDispatch(new Action(() =>
                    {
                        if (gen != _worldCacheProbeGeneration) return;
                        ApplyWorldCacheStatusUi(statusKey, canRebuild);
                    }));
                }
            });
        }

        private static bool CheckWorldL0CacheWithTimeout(string runnerExe, string discDir, string policyPath,
                                                         string l0OutPath, int timeoutMs, out string statusLine)
        {
            bool timedOut, cancelled;
            return CheckWorldL0Cache(runnerExe, discDir, policyPath, l0OutPath, CancellationToken.None, timeoutMs,
                                     out timedOut, out cancelled, out statusLine);
        }

        private void RebuildWorldTessellationCache()
        {
            if (_busy || _worldBakeBusy) return;
            if (Process.GetProcessesByName("ps2EntryRunner").Length > 0 || Process.GetProcessesByName("ps2EntryRunner_jp").Length > 0)
            {
                ShowError(LauncherI18n.Tr("Close the game before rebuilding the world tessellation cache."));
                return;
            }

            bool isJp;
            string expectedHash;
            string elfPath = ResolveElfPath(out isJp, out expectedHash);
            string discDir = !string.IsNullOrEmpty(elfPath) ? System.IO.Path.GetDirectoryName(elfPath) : "";
            if (!HasDiscFilesForWorldBake(discDir))
            {
                ShowError(LauncherI18n.Tr("Disc files (DIRIMAGE.DAT) were not found to build world cache."));
                return;
            }

            string runnerExe;
            try
            {
                runnerExe = PrepareRunnerBinary(isJp);
            }
            catch (Exception ex)
            {
                ShowError(ex.Message);
                return;
            }

            string policyPath = ResolveWorldBakePolicyPath(runnerExe);
            if (string.IsNullOrEmpty(policyPath) || !File.Exists(policyPath))
            {
                ShowError(LauncherI18n.Tr("World tessellation policy file (b1_profile_policy.json) was not found."));
                return;
            }

            if (MessageBox.Show(
                    _window,
                    LauncherI18n.Tr("Rebuild world tessellation cache from disc? (~1 min)"),
                    LauncherI18n.Tr("Rebuild World Tessellation Cache"),
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            string l0OutPath = ResolveWorldL0CachePath(runnerExe, isJp);
            string roadUvOutPath = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(l0OutPath) ?? _root, "world_road_uv.bin");

            var bakeCts = new CancellationTokenSource();
            _worldBakeCts = bakeCts;
            _worldBakeBusy = true;
            _worldBakeDoneEvent.Reset();
            _busy = true;
            _play.IsEnabled = false;
            _settingsBtn.IsEnabled = false;
            if (_rebuildWorldCacheBtn != null) _rebuildWorldCacheBtn.IsEnabled = false;
            if (_graphicsWorldCacheRebuildBtn != null) _graphicsWorldCacheRebuildBtn.IsEnabled = false;
            _busyPanel.Visibility = Visibility.Visible;
            _sessionText.Text = string.Format(LauncherI18n.Tr("Building world tessellation cache... ({0} / {1})"), 0, 241);
            _progressHint.Text = LauncherI18n.Tr("One-time setup from your game disc. Future launches start instantly.");
            _installProgress.Visibility = Visibility.Visible;
            _installProgress.IsIndeterminate = false;
            _installProgress.Minimum = 0;
            _installProgress.Maximum = 100;
            _installProgress.Value = 0;
            if (_cancelInstallBtn != null)
            {
                _cancelInstallBtn.Content = LauncherI18n.Tr("Cancel");
                _cancelInstallBtn.IsEnabled = true;
                _cancelInstallBtn.Visibility = Visibility.Visible;
            }
            UpdateModalFocusState(_busyPanel, _cancelInstallBtn);

            ThreadPool.QueueUserWorkItem(_ =>
            {
                bool cancelled = false;
                string errMsg = "";
                bool ok = false;
                try
                {
                    ok = RunWorldL0Bake(
                        runnerExe, discDir, policyPath, l0OutPath, roadUvOutPath,
                        bakeCts.Token,
                        (done, total, stageId) =>
                        {
                            double pct = total > 0 ? Math.Max(0.0, Math.Min(100.0, (100.0 * done) / total)) : 0.0;
                            SafeDispatch(new Action(() =>
                            {
                                if (!_worldBakeBusy) return;
                                _installProgress.Value = pct;
                                _sessionText.Text = string.Format(
                                    LauncherI18n.Tr("Building world tessellation cache... ({0} / {1})"), done, total);
                            }));
                        },
                        out cancelled,
                        out errMsg);
                }
                catch (Exception ex)
                {
                    errMsg = ex.Message;
                }
                finally
                {
                    _worldBakeBusy = false;
                    _worldBakeCts = null;
                    try { bakeCts.Dispose(); } catch { }
                    _worldBakeDoneEvent.Set();
                }

                SafeDispatch(new Action(() =>
                {
                    _busy = false;
                    _busyPanel.Visibility = Visibility.Collapsed;
                    if (_cancelInstallBtn != null) _cancelInstallBtn.Visibility = Visibility.Collapsed;
                    _installProgress.Visibility = Visibility.Collapsed;
                    _play.IsEnabled = true;
                    _settingsBtn.IsEnabled = true;
                    UpdateModalFocusState();
                    UpdateReadyStatus();
                    ProbeWorldCacheStatusAsync();
                    if (ok)
                    {
                        MessageBox.Show(_window,
                            LauncherI18n.Tr("World tessellation cache rebuilt."),
                            LauncherI18n.Tr("Rebuild World Tessellation Cache"),
                            MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    else if (!cancelled)
                    {
                        ShowError(string.Format(
                            LauncherI18n.Tr("Failed to build world tessellation cache.\n\n{0}\n\nYou can retry or set Geometry tessellation to Off or Characters in Settings."),
                            errMsg));
                    }
                }));
            });
        }

        private void StartGame()
        {
            if (_busy) return;
            if (_portable && !IsGameInstalled())
            {
                _installSourcePanel.Visibility = Visibility.Visible;
                UpdateModalFocusState(_installSourcePanel, _pickDiscImage);
                return;
            }
            if (Process.GetProcessesByName("ps2EntryRunner").Length > 0 || Process.GetProcessesByName("ps2EntryRunner_jp").Length > 0)
            {
                ShowError(LauncherI18n.Tr("The game is already running. Close its window before starting another session."));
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
                    ShowError(string.Format(LauncherI18n.Tr("Game executable {0} was not found."), System.IO.Path.GetFileName(elfPath)));
                    return;
                }
                if (_portable && !string.Equals(ComputeSha256Hex(elfPath), expectedHash, StringComparison.OrdinalIgnoreCase))
                {
                    ShowError(string.Format(LauncherI18n.Tr("Unsupported or corrupted {0} executable."), System.IO.Path.GetFileName(elfPath)));
                    return;
                }

                lock (_settingsSync) { SyncFromRunnerIni(); }
                bool needWorldCacheCheck =
                    !string.Equals(GetEffectiveBackendSetting(), "parallel", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(GetEffectiveTessellationSetting(), "all", StringComparison.OrdinalIgnoreCase);

                _busy = true;
                _play.IsEnabled = false;
                _settingsBtn.IsEnabled = false;
                _busyPanel.Visibility = Visibility.Visible;
                if (_cancelInstallBtn != null) _cancelInstallBtn.Visibility = Visibility.Collapsed;
                _installProgress.Visibility = Visibility.Collapsed;
                UpdateModalFocusState(_busyPanel, needWorldCacheCheck ? _cancelInstallBtn : null);

                if (needWorldCacheCheck)
                {
                    // Keep launcher visible until cache validation / one-time L0 build finishes, and allow canceling right away.
                    var checkBakeCts = new CancellationTokenSource();
                    _worldBakeCts = checkBakeCts;
                    _worldBakeBusy = true;
                    _worldBakeDoneEvent.Reset();
                    _sessionText.Text = LauncherI18n.Tr("Checking world tessellation cache...");
                    _progressHint.Text = LauncherI18n.Tr("One-time setup from your game disc. Future launches start instantly.");
                    _statusDot.Fill = BrushFromHex("#B57B28");
                    _statusText.Text = LauncherI18n.Tr("Checking world tessellation cache...");
                    if (_cancelInstallBtn != null)
                    {
                        _cancelInstallBtn.Content = LauncherI18n.Tr("Cancel");
                        _cancelInstallBtn.IsEnabled = true;
                        _cancelInstallBtn.Visibility = Visibility.Visible;
                    }
                }
                else
                {
                    _sessionText.Text = LauncherI18n.Tr("Game is running");
                    _progressHint.Text = LauncherI18n.Tr("Close the game window to return to the launcher.");
                    _statusDot.Fill = BrushFromHex("#2E7D4F");
                    _statusText.Text = LauncherI18n.Tr("Game is running");
                    if (_hideWhilePlaying) _window.Hide();
                }

                _activeGameRunnerExe = runnerExe;
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    int exitCode = 0;
                    int restartCount = 0;
                    bool launchAborted = false;
                    string launchError = null;
                    string lastErrLogPath = null;
                    try
                    {
                        if (needWorldCacheCheck)
                        {
                            var bakeCts = _worldBakeCts;
                            CancellationToken checkCt = bakeCts != null ? bakeCts.Token : CancellationToken.None;
                            try
                            {
                                string discDir = System.IO.Path.GetDirectoryName(elfPath);
                                string policyPath = ResolveWorldBakePolicyPath(runnerExe);
                                string l0OutPath = ResolveWorldL0CachePath(runnerExe, isJp);
                                string roadUvOutPath = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(l0OutPath) ?? _root, "world_road_uv.bin");

                                if (string.IsNullOrEmpty(policyPath) || !File.Exists(policyPath))
                                {
                                    launchAborted = true;
                                    launchError = LauncherI18n.Tr("World tessellation policy file (b1_profile_policy.json) was not found.");
                                }
                                else
                                {
                                    bool checkTimedOut, checkCancelled;
                                    string checkOut;
                                    bool cacheValid = CheckWorldL0Cache(runnerExe, discDir, policyPath, l0OutPath,
                                                                        checkCt, 15000,
                                                                        out checkTimedOut, out checkCancelled, out checkOut);
                                    if (checkCancelled)
                                    {
                                        launchAborted = true;
                                    }
                                    else if (checkTimedOut)
                                    {
                                        launchAborted = true;
                                        launchError = LauncherI18n.Tr("World tessellation cache check timed out.");
                                    }
                                    else if (!cacheValid)
                                    {
                                        SafeDispatchInvoke(new Action(() =>
                                        {
                                            _busyPanel.Visibility = Visibility.Visible;
                                            _sessionText.Text = string.Format(LauncherI18n.Tr("Building world tessellation cache... ({0} / {1})"), 0, 241);
                                            _progressHint.Text = LauncherI18n.Tr("One-time setup from your game disc. Future launches start instantly.");
                                            _installProgress.Visibility = Visibility.Visible;
                                            _installProgress.IsIndeterminate = false;
                                            _installProgress.Minimum = 0;
                                            _installProgress.Maximum = 100;
                                            _installProgress.Value = 0;
                                            if (_cancelInstallBtn != null)
                                            {
                                                _cancelInstallBtn.Content = LauncherI18n.Tr("Cancel");
                                                _cancelInstallBtn.IsEnabled = true;
                                                _cancelInstallBtn.Visibility = Visibility.Visible;
                                            }
                                            _statusDot.Fill = BrushFromHex("#B57B28");
                                            _statusText.Text = LauncherI18n.Tr("Building world tessellation cache...");
                                        }));

                                        bool bakeCancelled;
                                        string bakeErr;
                                        bool bakeOk = RunWorldL0Bake(
                                            runnerExe, discDir, policyPath, l0OutPath, roadUvOutPath,
                                            checkCt,
                                            (done, total, stageId) =>
                                            {
                                                double pct = total > 0 ? Math.Max(0.0, Math.Min(100.0, (100.0 * done) / total)) : 0.0;
                                                SafeDispatch(new Action(() =>
                                                {
                                                    if (!_worldBakeBusy) return;
                                                    _installProgress.Value = pct;
                                                    _sessionText.Text = string.Format(
                                                        LauncherI18n.Tr("Building world tessellation cache... ({0} / {1})"), done, total);
                                                }));
                                            },
                                            out bakeCancelled,
                                            out bakeErr);

                                        if (bakeCancelled)
                                        {
                                            launchAborted = true;
                                        }
                                        else if (!bakeOk)
                                        {
                                            launchAborted = true;
                                            launchError = string.Format(
                                                LauncherI18n.Tr("Failed to build world tessellation cache.\n\n{0}\n\nYou can retry or set Geometry tessellation to Off or Characters in Settings."),
                                                bakeErr);
                                        }
                                    }
                                }
                            }
                            finally
                            {
                                _worldBakeBusy = false;
                                _worldBakeCts = null;
                                if (bakeCts != null) { try { bakeCts.Dispose(); } catch { } }
                                _worldBakeDoneEvent.Set();
                            }

                            if (!launchAborted)
                            {
                                SafeDispatchInvoke(new Action(() =>
                                {
                                    if (_cancelInstallBtn != null) _cancelInstallBtn.Visibility = Visibility.Collapsed;
                                    _installProgress.Visibility = Visibility.Collapsed;
                                    _sessionText.Text = LauncherI18n.Tr("Game is running");
                                    _progressHint.Text = LauncherI18n.Tr("Close the game window to return to the launcher.");
                                    _statusDot.Fill = BrushFromHex("#2E7D4F");
                                    _statusText.Text = LauncherI18n.Tr("Game is running");
                                    if (_hideWhilePlaying) _window.Hide();
                                }));
                            }
                        }

                        while (!launchAborted)
                        {
                            RotateLogs();
                            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
                            string logOut = System.IO.Path.Combine(_dataDir, "game_" + stamp + ".log");
                            string logErr = System.IO.Path.Combine(_dataDir, "game_" + stamp + ".err");
                            lastErrLogPath = logErr;

                            var psi = BuildRunnerStartInfo(runnerExe, elfPath, restartCount > 0);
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
                            SyncRuntimeSettingsToExternal();
                            if (exitCode == 75 && ++restartCount <= 16)
                            {
                                SafeDispatch(new Action(() => { _sessionText.Text = LauncherI18n.Tr("Restarting game..."); }));
                                continue;
                            }
                            break;
                        }
                    }
                    catch (Exception ex) { launchError = ex.Message; }
                    finally
                    {
                        _activeGameRunnerExe = null;
                        if (!launchAborted)
                        {
                            try
                            {
                                SyncRunnerIniToRuntime(runnerExe);
                                SyncRuntimeSettingsToExternal();
                            }
                            catch { }
                        }
                    }

                    SafeDispatch(new Action(() =>
                    {
                        _busy = false;
                        _busyPanel.Visibility = Visibility.Collapsed;
                        if (_cancelInstallBtn != null) _cancelInstallBtn.Visibility = Visibility.Collapsed;
                        _installProgress.Visibility = Visibility.Collapsed;
                        _play.IsEnabled = true;
                        _settingsBtn.IsEnabled = true;
                        if (!launchAborted)
                        {
                            SyncRuntimeSettingsToExternal();
                            SyncFromRunnerIni();
                            if (_homeLangCombo != null)
                            {
                                int langIdx = Array.IndexOf(LauncherI18n.LangCodes, _settings["PS2X_LANG"]);
                                _syncingLangCombo = true;
                                _homeLangCombo.SelectedIndex = langIdx >= 0 ? langIdx : 0;
                                _syncingLangCombo = false;
                            }
                            ApplyLocalization();
                            ApplyTheme();
                        }
                        if (!_window.IsVisible) _window.Show();
                        if (_window.WindowState == WindowState.Minimized)
                            _window.WindowState = WindowState.Normal;
                        _window.Activate();
                        UpdateModalFocusState();
                        UpdateReadyStatus();
                        if (launchError != null) ShowError(launchError);
                        else if (!launchAborted && exitCode != 0) ShowCrashDialog(exitCode, lastErrLogPath);
                    }));
                });
            }
            catch (Exception ex)
            {
                _busy = false;
                _busyPanel.Visibility = Visibility.Collapsed;
                if (_cancelInstallBtn != null) _cancelInstallBtn.Visibility = Visibility.Collapsed;
                _installProgress.Visibility = Visibility.Collapsed;
                _play.IsEnabled = true;
                _settingsBtn.IsEnabled = true;
                UpdateModalFocusState();
                ShowError(ex.Message);
            }
        }

        private void ShowCrashDialog(int exitCode, string errLogPath)
        {
            string summary = string.Format(LauncherI18n.Tr("The game exited with code {0}. Check logs for details."), exitCode);
            string tailText = "";
            if (!string.IsNullOrEmpty(errLogPath) && File.Exists(errLogPath))
            {
                try
                {
                    var nonEmpty = new List<string>();
                    foreach (string raw in File.ReadAllLines(errLogPath))
                    {
                        string trimmed = (raw ?? "").TrimEnd();
                        if (!string.IsNullOrWhiteSpace(trimmed)) nonEmpty.Add(trimmed);
                    }
                    int start = Math.Max(0, nonEmpty.Count - 6);
                    var slice = new List<string>();
                    for (int i = start; i < nonEmpty.Count; i++) slice.Add(nonEmpty[i]);
                    tailText = string.Join(Environment.NewLine, slice.ToArray());
                }
                catch { }
            }
            if (_crashPanel == null || _crashExitText == null || _crashErrTail == null)
            {
                ShowError(string.IsNullOrEmpty(tailText) ? summary : (summary + "\r\n\r\n" + tailText));
                return;
            }
            _crashExitText.Text = summary;
            if (string.IsNullOrEmpty(tailText))
            {
                _crashErrTail.Text = LauncherI18n.Tr("No stderr output recorded.");
            }
            else
            {
                _crashErrTail.Text = tailText;
            }
            _crashPanel.Visibility = Visibility.Visible;
            UpdateModalFocusState(_crashPanel, _crashCloseBtn);
        }
    }
}
