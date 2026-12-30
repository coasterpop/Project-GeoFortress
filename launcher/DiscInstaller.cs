using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Threading;

public static class ExaLauncherStatus
{
    private static T Synchronized<T>(string file, Func<T> action) {
        string key;
        using (var hash = SHA256.Create())
            key = BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(Path.GetFullPath(file).ToUpperInvariant()))).Replace("-", "");
        using (var mutex = new Mutex(false, "Local\\GeoFortressStatus-" + key)) {
            bool held = false;
            try {
                try { held = mutex.WaitOne(5000); } catch (AbandonedMutexException) { held = true; }
                if (!held) throw new IOException("Timed out waiting for launcher status access.");
                return action();
            } finally { if (held) mutex.ReleaseMutex(); }
        }
    }
    public static string ReadJson(string file) {
        return Synchronized(file, () => {
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var reader = new StreamReader(stream, Encoding.UTF8, true)) return reader.ReadToEnd();
        });
    }
    public static void WriteJson(string file, string json) {
        if (String.IsNullOrEmpty(file)) return;
        byte[] bytes = new UTF8Encoding(false).GetBytes(json);
        Synchronized(file, () => {
            for (int attempt = 0; ; attempt++) {
                try {
                    // Keep the same file: PowerShell readers can deny deletion/rename.
                    using (var stream = new FileStream(file, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite)) {
                        stream.Write(bytes, 0, bytes.Length);
                        stream.SetLength(bytes.Length);
                        stream.Flush();
                    }
                    return true;
                } catch (IOException error) {
                    int code = error.HResult & 65535;
                    if (attempt >= 99 || (code != 32 && code != 33)) throw;
                    Thread.Sleep(25);
                }
            }
        });
    }
    public static Action<double, string> ProgressCallback = null;

    public static void WriteInstall(string file, string state, string message, int percent) {
        if (ProgressCallback != null && state == "installing")
            ProgressCallback(Math.Max(0.0, Math.Min(1.0, percent / 100.0)), message ?? "");
        WriteJson(file, new JavaScriptSerializer().Serialize(new { kind = "install", state = state, message = message, percent = percent }));
    }
}

public static class ExaDiscInstaller
{
    private sealed class Entry { public string Path; public long Offset, Size; }
    private sealed class FolderEntry { public string RelativePath, FullPath; public long Size; }
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

    private sealed class SectorLayout
    {
        public int Stride;
        public int DataOffset;
        public long LogicalLength;
    }

    private sealed class InstallProgressState
    {
        private readonly int _base;
        private int _lastPct = -1;
        private string _lastState = null;

        public InstallProgressState(int progressBase) {
            _base = Math.Max(0, Math.Min(99, progressBase));
        }

        public void Report(string file, string state, string message, int percent) {
            percent = _base + percent * (100 - _base) / 100;
            if (state == "installing" && _lastState == "installing" && percent == _lastPct)
                return;
            _lastState = state;
            _lastPct = percent;
            ExaLauncherStatus.WriteInstall(file, state, message, percent);
        }
    }

    private static void EnsureFreeDiskSpace(string destination, long requiredBytes) {
        try {
            string root = Path.GetPathRoot(destination);
            if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal))
                return;
            var drive = new DriveInfo(root);
            if (drive.AvailableFreeSpace < requiredBytes)
                throw new IOException("Not enough free disk space for game data.");
        } catch (ArgumentException) {
            // UNC or non-standard mount root: skip local DriveInfo probe.
        }
    }

    private static SectorLayout DetectLayout(FileStream stream) {
        int[][] candidates = new int[][] {
            new[] { 2048, 0 },  // Standard ISO / 2048-byte BIN
            new[] { 2352, 16 }, // Raw Mode1/2352 BIN
            new[] { 2352, 24 }, // Raw Mode2/2352 BIN
            new[] { 2448, 16 }, // Raw 2448 Mode1 + subchannel
            new[] { 2448, 24 }, // Raw 2448 Mode2 + subchannel
            new[] { 2336, 8 }   // Mode2/2336
        };
        var probe = new byte[7];
        foreach (var c in candidates) {
            int stride = c[0], dataOffset = c[1];
            long sectors = stream.Length / stride;
            if (sectors <= 16) continue;
            long limit = Math.Min(sectors, 80L);
            for (long sector = 16; sector < limit; sector++) {
                long pos = sector * stride + dataOffset;
                if (pos + 2048L > stream.Length) break;
                stream.Position = pos;
                if (stream.Read(probe, 0, 7) != 7) break;
                if (Encoding.ASCII.GetString(probe, 1, 5) == "CD001") {
                    if (probe[0] == 1 && probe[6] == 1) {
                        return new SectorLayout { Stride = stride, DataOffset = dataOffset, LogicalLength = sectors * 2048L };
                    }
                    if (probe[0] == 255) break;
                }
            }
        }
        throw new InvalidDataException("Select a supported PS2 disc backup (.iso, .chd, .bin, .cue) or an extracted game folder.");
    }

    private static byte[] ReadLogical(FileStream stream, SectorLayout layout, long offset, int count) {
        if (offset < 0 || count < 0 || offset > layout.LogicalLength - count)
            throw new InvalidDataException("The disc contains an out-of-range extent.");
        var data = new byte[count];
        int done = 0;
        while (done < count) {
            long cur = offset + done;
            long sector = cur / 2048;
            int inSector = (int)(cur % 2048);
            int chunk = Math.Min(count - done, 2048 - inSector);
            stream.Position = sector * layout.Stride + layout.DataOffset + inSector;
            int n = stream.Read(data, done, chunk);
            if (n == 0) throw new EndOfStreamException();
            done += n;
        }
        return data;
    }

    private static void CopyLogicalToFile(FileStream stream, SectorLayout layout, long offset, long size, string output, string progressFile, string entryPath, ref long copied, long total, InstallProgressState progress, CancellationToken cancel) {
        using (var target = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
            if (layout.Stride == 2048 && layout.DataOffset == 0) {
                var buffer = new byte[1024 * 1024];
                stream.Position = offset;
                long left = size;
                while (left > 0) {
                    cancel.ThrowIfCancellationRequested();
                    int length = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
                    if (length == 0) throw new EndOfStreamException();
                    target.Write(buffer, 0, length);
                    left -= length;
                    copied += length;
                    progress.Report(progressFile, "installing", "Installing " + entryPath, (int)(copied * 99 / Math.Max(1, total)));
                }
            } else {
                // Read raw sectors in 128-sector bursts for fast extraction from 2352/2448-byte BIN images.
                const int burstSectors = 128;
                var rawBuf = new byte[burstSectors * layout.Stride];
                var outBuf = new byte[burstSectors * 2048];
                long cur = offset;
                long left = size;
                while (left > 0) {
                    cancel.ThrowIfCancellationRequested();
                    long startSector = cur / 2048;
                    int inSector = (int)(cur % 2048);
                    int sectorsNeeded = (int)Math.Min(burstSectors, (inSector + left + 2047) / 2048);
                    stream.Position = startSector * layout.Stride;
                    int rawBytes = sectorsNeeded * layout.Stride;
                    int got = 0;
                    while (got < rawBytes) {
                        cancel.ThrowIfCancellationRequested();
                        int n = stream.Read(rawBuf, got, rawBytes - got);
                        if (n == 0) throw new EndOfStreamException();
                        got += n;
                    }
                    int outLen = 0;
                    for (int s = 0; s < sectorsNeeded && left > 0; s++) {
                        int skip = (s == 0) ? inSector : 0;
                        int take = (int)Math.Min(2048 - skip, left);
                        Buffer.BlockCopy(rawBuf, s * layout.Stride + layout.DataOffset + skip, outBuf, outLen, take);
                        outLen += take;
                        cur += take;
                        left -= take;
                    }
                    target.Write(outBuf, 0, outLen);
                    copied += outLen;
                    progress.Report(progressFile, "installing", "Installing " + entryPath, (int)(copied * 99 / Math.Max(1, total)));
                }
            }
        }
    }

    private static uint U32(byte[] b, int p) { return BitConverter.ToUInt32(b, p); }
    private static string Hash(byte[] data) { using (var hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(data)).Replace("-", "").ToLowerInvariant(); }
    private static string HashFile(string path) {
        using (var hash = SHA256.Create())
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
    }

    private static string SafeName(string value) {
        int version = value.IndexOf(';'); if (version >= 0) value = value.Substring(0, version);
        value = value.TrimEnd('.');
        if (value.Length == 0 || value == "." || value == ".." || value.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || value.EndsWith(" "))
            throw new InvalidDataException("Invalid disc filename.");
        string stem = value.Split('.')[0].ToUpperInvariant();
        if (new[] { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" }.Contains(stem))
            throw new InvalidDataException("Reserved disc filename.");
        return value;
    }

    private static void Walk(FileStream stream, SectorLayout layout, long extent, int size, string prefix, List<Entry> files, HashSet<long> visited, HashSet<string> names, int depth) {
        if (depth > 32 || size > 32 * 1024 * 1024 || size < 0 || !visited.Add(extent)) throw new InvalidDataException("Invalid disc directory structure.");
        byte[] directory = ReadLogical(stream, layout, extent, size);
        for (int pos = 0; pos < directory.Length;) {
            int length = directory[pos];
            if (length == 0) { pos = ((pos / 2048) + 1) * 2048; continue; }
            if (length < 34 || pos + length > directory.Length) throw new InvalidDataException("Invalid disc directory record.");
            int nameLength = directory[pos + 32];
            if (nameLength == 0 || 33 + nameLength > length) throw new InvalidDataException("Invalid disc directory name.");
            if (nameLength == 1 && directory[pos + 33] <= 1) { pos += length; continue; }
            string name = SafeName(Encoding.ASCII.GetString(directory, pos + 33, nameLength));
            string relative = prefix.Length == 0 ? name : prefix + "/" + name;
            if (!names.Add(relative)) throw new InvalidDataException("Duplicate disc path: " + relative);
            long offset = (long)U32(directory, pos + 2) * 2048;
            long bytes = U32(directory, pos + 10);
            int flags = directory[pos + 25];
            if ((flags & 128) != 0 || directory[pos + 26] != 0 || directory[pos + 27] != 0) throw new InvalidDataException("Multi-extent or interleaved disc files are unsupported.");
            if (offset < 0 || bytes < 0 || offset > layout.LogicalLength - bytes) throw new InvalidDataException("Truncated disc file: " + relative);
            if ((flags & 2) != 0) Walk(stream, layout, offset, checked((int)bytes), relative, files, visited, names, depth + 1);
            else files.Add(new Entry { Path = relative, Offset = offset, Size = bytes });
            if (files.Count > 100000) throw new InvalidDataException("Too many disc files.");
            pos += length;
        }
    }

    private sealed class RegionSpec {
        public string ElfName;
        public string Serial;
        public string Region;
        public string Sha256;
    }

    private static readonly RegionSpec[] SupportedRegions = new[] {
        new RegionSpec { ElfName = "SLUS_215.67", Serial = "SLUS-21567", Region = "NTSC-U", Sha256 = "82E4A390A0865699DB094BE1518BDB5B70994BA3E8C9D001C5CD626BFF3AFEE3" },
        new RegionSpec { ElfName = "SLPM_666.46", Serial = "SLPM-66646", Region = "NTSC-J", Sha256 = "BC5EE157FA4E61E34895652EC623754EC2BF5787B28B30AC8E060F2257882548" }
    };

    public static string DetectFolderRegion(string sourceFolder) {
        try {
            sourceFolder = Path.GetFullPath(sourceFolder);
            if (!Directory.Exists(sourceFolder)) return null;
            if (File.Exists(Path.Combine(sourceFolder, "SLUS_215.67"))) return "us";
            if (File.Exists(Path.Combine(sourceFolder, "SLPM_666.46"))) return "jp";
        } catch { }
        return null;
    }

    public static string DetectDiscRegion(string discFile) {
        try {
            using (var stream = new FileStream(discFile, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                SectorLayout layout = DetectLayout(stream);
                byte[] descriptor = null;
                for (int sector = 16; sector < 80; sector++) {
                    var volume = ReadLogical(stream, layout, (long)sector * 2048, 2048);
                    if (Encoding.ASCII.GetString(volume, 1, 5) != "CD001") return null;
                    if (volume[0] == 1) { descriptor = volume; break; }
                    if (volume[0] == 255) break;
                }
                if (descriptor == null || descriptor[6] != 1 || BitConverter.ToUInt16(descriptor, 128) != 2048) return null;
                var files = new List<Entry>();
                Walk(stream, layout, (long)U32(descriptor, 158) * 2048, checked((int)U32(descriptor, 166)), "", files, new HashSet<long>(), new HashSet<string>(StringComparer.OrdinalIgnoreCase), 0);
                if (files.Any(f => f.Path.Equals("SLUS_215.67", StringComparison.OrdinalIgnoreCase))) return "us";
                if (files.Any(f => f.Path.Equals("SLPM_666.46", StringComparison.OrdinalIgnoreCase))) return "jp";
            }
        } catch { }
        return null;
    }

    public static void Install(string discFile, string destination, string progressFile, CancellationToken cancel = default(CancellationToken), int progressBase = 0) {
        var progress = new InstallProgressState(progressBase);
        destination = Path.GetFullPath(destination);
        if (Directory.Exists(destination) || File.Exists(destination)) throw new IOException("Game data already exists. The installer never overwrites an installation.");
        string parent = Path.GetDirectoryName(destination);
        Directory.CreateDirectory(parent);
        if ((File.GetAttributes(parent) & FileAttributes.ReparsePoint) != 0) throw new IOException("The install directory must not be a link.");
        string staging = Path.Combine(parent, ".install-" + Guid.NewGuid().ToString("N"));
        try {
            cancel.ThrowIfCancellationRequested();
            progress.Report(progressFile, "installing", "Checking disc image...", 0);
            using (var stream = new FileStream(discFile, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                SectorLayout layout = DetectLayout(stream);
                byte[] descriptor = null;
                for (int sector = 16; sector < 80; sector++) {
                    var volume = ReadLogical(stream, layout, (long)sector * 2048, 2048);
                    if (Encoding.ASCII.GetString(volume, 1, 5) != "CD001") throw new InvalidDataException("Select a supported backup file made from your own PS2 game disc.");
                    if (volume[0] == 1) { descriptor = volume; break; }
                    if (volume[0] == 255) break;
                }
                if (descriptor == null || descriptor[6] != 1 || BitConverter.ToUInt16(descriptor, 128) != 2048) throw new InvalidDataException("Unsupported disc filesystem.");
                var files = new List<Entry>();
                Walk(stream, layout, (long)U32(descriptor, 158) * 2048, checked((int)U32(descriptor, 166)), "", files, new HashSet<long>(), new HashSet<string>(StringComparer.OrdinalIgnoreCase), 0);
                RegionSpec matchedRegion = null;
                Entry elf = null;
                foreach (var spec in SupportedRegions) {
                    var candidate = files.FirstOrDefault(f => f.Path.Equals(spec.ElfName, StringComparison.OrdinalIgnoreCase));
                    if (candidate != null) { matchedRegion = spec; elf = candidate; break; }
                }
                var cnf = files.FirstOrDefault(f => f.Path.Equals("SYSTEM.CNF", StringComparison.OrdinalIgnoreCase));
                if (elf == null || cnf == null || cnf.Size > 65536 || elf.Size > 64 * 1024 * 1024) throw new InvalidDataException("Wrong game or region. Shining Force EXA NTSC-U (SLUS-21567) or NTSC-J (SLPM-66646) is required.");
                string config = Encoding.ASCII.GetString(ReadLogical(stream, layout, cnf.Offset, (int)cnf.Size));
                if (config.IndexOf(matchedRegion.ElfName, StringComparison.OrdinalIgnoreCase) < 0 || config.IndexOf("NTSC", StringComparison.OrdinalIgnoreCase) < 0)
                    throw new InvalidDataException("SYSTEM.CNF does not match Shining Force EXA " + matchedRegion.Region + ".");
                string elfHash = Hash(ReadLogical(stream, layout, elf.Offset, (int)elf.Size));
                if (!elfHash.Equals(matchedRegion.Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Unsupported executable revision or modified disc. Use an original " + matchedRegion.Serial + " disc.");
                long total = files.Sum(f => f.Size);
                if (total > layout.LogicalLength) throw new InvalidDataException("Invalid overlapping disc extents.");
                EnsureFreeDiskSpace(destination, total + 64 * 1024 * 1024);
                Directory.CreateDirectory(staging);
                long copied = 0;
                foreach (var entry in files) {
                    cancel.ThrowIfCancellationRequested();
                    string output = Path.GetFullPath(Path.Combine(staging, entry.Path.Replace('/', Path.DirectorySeparatorChar)));
                    if (!output.StartsWith(staging + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Unsafe extraction path.");
                    Directory.CreateDirectory(Path.GetDirectoryName(output));
                    CopyLogicalToFile(stream, layout, entry.Offset, entry.Size, output, progressFile, entry.Path, ref copied, total, progress, cancel);
                }
                cancel.ThrowIfCancellationRequested();
                File.WriteAllText(Path.Combine(staging, "install.json"), Json.Serialize(new { schema = 1, game = matchedRegion.Serial, region = matchedRegion.Region, elf = matchedRegion.ElfName, elfSha256 = elfHash, files = files.Select(f => new { path = f.Path, size = f.Size }).ToArray() }));
            }
            cancel.ThrowIfCancellationRequested();
            Directory.Move(staging, destination);
            progress.Report(progressFile, "finished", "Game installed. Select Play to start.", 100);
        } catch (Exception error) {
            if (Directory.Exists(staging)) { try { Directory.Delete(staging, true); } catch { } }
            progress.Report(progressFile, "error", error.Message, 0);
            throw;
        }
    }

    private static void EnumerateFolder(string root, string current, string prefix, List<FolderEntry> files, HashSet<string> names, int depth) {
        if (depth > 32) throw new InvalidDataException("Directory structure is too deep.");
        foreach (var file in Directory.GetFiles(current)) {
            if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) continue;
            string name = SafeName(Path.GetFileName(file));
            if (prefix.Length == 0 && name.Equals("install.json", StringComparison.OrdinalIgnoreCase)) continue;
            string rel = prefix.Length == 0 ? name : prefix + "/" + name;
            if (!names.Add(rel)) throw new InvalidDataException("Duplicate file path: " + rel);
            files.Add(new FolderEntry { RelativePath = rel, FullPath = file, Size = new FileInfo(file).Length });
            if (files.Count > 100000) throw new InvalidDataException("Too many files in folder.");
        }
        foreach (var dir in Directory.GetDirectories(current)) {
            if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) continue;
            string name = SafeName(Path.GetFileName(dir));
            string rel = prefix.Length == 0 ? name : prefix + "/" + name;
            EnumerateFolder(root, dir, rel, files, names, depth + 1);
        }
    }

    public static void InstallFolder(string sourceFolder, string destination, string progressFile, CancellationToken cancel = default(CancellationToken), int progressBase = 0) {
        var progress = new InstallProgressState(progressBase);
        sourceFolder = Path.GetFullPath(sourceFolder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        destination = Path.GetFullPath(destination);
        if (!Directory.Exists(sourceFolder)) throw new DirectoryNotFoundException("Selected game folder does not exist.");
        if ((File.GetAttributes(sourceFolder) & FileAttributes.ReparsePoint) != 0) throw new IOException("The source folder must not be a link.");
        if (Directory.Exists(destination) || File.Exists(destination)) throw new IOException("Game data already exists. The installer never overwrites an installation.");
        if (destination.StartsWith(sourceFolder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new IOException("The source folder cannot contain the install directory.");
        string parent = Path.GetDirectoryName(destination);
        Directory.CreateDirectory(parent);
        if ((File.GetAttributes(parent) & FileAttributes.ReparsePoint) != 0) throw new IOException("The install directory must not be a link.");
        string staging = Path.Combine(parent, ".install-" + Guid.NewGuid().ToString("N"));
        try {
            cancel.ThrowIfCancellationRequested();
            progress.Report(progressFile, "installing", "Checking extracted game folder...", 0);
            var files = new List<FolderEntry>();
            EnumerateFolder(sourceFolder, sourceFolder, "", files, new HashSet<string>(StringComparer.OrdinalIgnoreCase), 0);
            RegionSpec matchedRegion = null;
            FolderEntry elf = null;
            foreach (var spec in SupportedRegions) {
                var candidate = files.FirstOrDefault(f => f.RelativePath.Equals(spec.ElfName, StringComparison.OrdinalIgnoreCase));
                if (candidate != null) { matchedRegion = spec; elf = candidate; break; }
            }
            var cnf = files.FirstOrDefault(f => f.RelativePath.Equals("SYSTEM.CNF", StringComparison.OrdinalIgnoreCase));
            if (elf == null || cnf == null || cnf.Size > 65536 || elf.Size > 64 * 1024 * 1024)
                throw new InvalidDataException("Selected folder is missing SLUS_215.67 / SLPM_666.46 or SYSTEM.CNF. Shining Force EXA NTSC-U or NTSC-J is required.");
            string config = File.ReadAllText(cnf.FullPath, Encoding.ASCII);
            if (config.IndexOf(matchedRegion.ElfName, StringComparison.OrdinalIgnoreCase) < 0 || config.IndexOf("NTSC", StringComparison.OrdinalIgnoreCase) < 0)
                throw new InvalidDataException("SYSTEM.CNF does not match Shining Force EXA " + matchedRegion.Region + ".");
            string elfHash = HashFile(elf.FullPath);
            if (!elfHash.Equals(matchedRegion.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Unsupported executable revision or modified files. Use the original " + matchedRegion.Serial + " disc.");
            long total = files.Sum(f => f.Size);
            EnsureFreeDiskSpace(destination, total + 64 * 1024 * 1024);
            Directory.CreateDirectory(staging);
            long copied = 0;
            var buffer = new byte[1024 * 1024];
            foreach (var entry in files) {
                cancel.ThrowIfCancellationRequested();
                string output = Path.GetFullPath(Path.Combine(staging, entry.RelativePath.Replace('/', Path.DirectorySeparatorChar)));
                if (!output.StartsWith(staging + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Unsafe destination path.");
                Directory.CreateDirectory(Path.GetDirectoryName(output));
                using (var src = new FileStream(entry.FullPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var dst = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                    int n;
                    while ((n = src.Read(buffer, 0, buffer.Length)) > 0) {
                        cancel.ThrowIfCancellationRequested();
                        dst.Write(buffer, 0, n);
                        copied += n;
                        progress.Report(progressFile, "installing", "Copying " + entry.RelativePath, (int)(copied * 99 / Math.Max(1, total)));
                    }
                }
            }
            cancel.ThrowIfCancellationRequested();
            File.WriteAllText(Path.Combine(staging, "install.json"), Json.Serialize(new { schema = 1, game = matchedRegion.Serial, region = matchedRegion.Region, elf = matchedRegion.ElfName, elfSha256 = elfHash, files = files.Select(f => new { path = f.RelativePath, size = f.Size }).ToArray() }));
            Directory.Move(staging, destination);
            progress.Report(progressFile, "finished", "Game installed. Select Play to start.", 100);
        } catch (Exception error) {
            if (Directory.Exists(staging)) { try { Directory.Delete(staging, true); } catch { } }
            progress.Report(progressFile, "error", error.Message, 0);
            throw;
        }
    }
}
