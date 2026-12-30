using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

public sealed class Ps2SaveImportResult
{
    public List<string> ImportedSaves = new List<string>();
    public List<string> BackedUpSaves = new List<string>();
    public string BackupDirectory = "";
    public string TargetDirectory = "";
}

public static class Ps2SaveImporter
{
    private static readonly string[] SavePrefixes = new[] { "BASLUS-21567", "BISLPM-66646" };
    private const string McMagic = "Sony PS2 Memory Card Format ";
    private const ushort DfFile = 0x0010;
    private const ushort DfDirectory = 0x0020;
    private const ushort DfExists = 0x8000;

    public static List<string> InspectSource(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
            throw new ArgumentException("No save source was selected.");
        if (Directory.Exists(sourcePath))
        {
            var found = FindSaveDirectories(sourcePath);
            var names = new List<string>();
            foreach (string dir in found)
                names.Add(Path.GetFileName(dir));
            return names;
        }
        if (!File.Exists(sourcePath))
            throw new FileNotFoundException("Selected save file was not found.", sourcePath);

        string ext = Path.GetExtension(sourcePath).ToLowerInvariant();
        if (ext == ".psu")
            return InspectPsu(sourcePath);
        return InspectMemoryCard(sourcePath);
    }

    public static Ps2SaveImportResult Import(string sourcePath, string targetMcDirectory, bool allowOverwrite)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
            throw new ArgumentException("No save source was selected.");
        if (string.IsNullOrWhiteSpace(targetMcDirectory))
            throw new ArgumentException("Target memory card folder is not configured.");

        Dictionary<string, Dictionary<string, byte[]>> saves;
        if (Directory.Exists(sourcePath))
            saves = ReadSavesFromDirectory(sourcePath);
        else if (File.Exists(sourcePath))
        {
            string ext = Path.GetExtension(sourcePath).ToLowerInvariant();
            saves = ext == ".psu" ? ReadSavesFromPsu(sourcePath) : ReadSavesFromMemoryCard(sourcePath);
        }
        else
            throw new FileNotFoundException("Selected save source was not found.", sourcePath);

        if (saves.Count == 0)
            throw new InvalidDataException("No Shining Force EXA (SLUS-21567 / SLPM-66646) saves were found in the selected source.");

        Directory.CreateDirectory(targetMcDirectory);

        var result = new Ps2SaveImportResult { TargetDirectory = targetMcDirectory };
        string backupRoot = null;
        string slotPrefix = Path.GetFileName(targetMcDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.IsNullOrWhiteSpace(slotPrefix)) slotPrefix = "mc0";

        // Pre-validate every save and file name plus overwrite policy before modifying mc0/mc1.
        foreach (var kv in saves)
        {
            ValidateSafeName(kv.Key);
            string destDir = Path.Combine(targetMcDirectory, kv.Key);
            if (Directory.Exists(destDir) && !allowOverwrite)
                throw new IOException("Save already exists: " + kv.Key);
            foreach (var fileKv in kv.Value)
                ValidateSafeName(fileKv.Key);
        }

        foreach (var kv in saves)
        {
            string saveName = kv.Key;
            string destDir = Path.Combine(targetMcDirectory, saveName);
            string stageDir = Path.Combine(targetMcDirectory, ".import_stage_" + Guid.NewGuid().ToString("N"));
            string displacedDir = null;
            string backupSaveDir = null;
            bool committed = false;
            try
            {
                Directory.CreateDirectory(stageDir);
                foreach (var fileKv in kv.Value)
                    File.WriteAllBytes(Path.Combine(stageDir, fileKv.Key), fileKv.Value);

                if (Directory.Exists(destDir))
                {
                    if (backupRoot == null)
                    {
                        string parent = Path.GetDirectoryName(targetMcDirectory);
                        if (string.IsNullOrEmpty(parent)) parent = targetMcDirectory;
                        backupRoot = Path.Combine(parent, slotPrefix + "_backup_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
                        Directory.CreateDirectory(backupRoot);
                        result.BackupDirectory = backupRoot;
                    }
                    backupSaveDir = Path.Combine(backupRoot, saveName);
                    CopyDirectoryRecursive(destDir, backupSaveDir);
                    result.BackedUpSaves.Add(saveName);

                    // Move existing save aside on the same volume instead of deleting before commit so we can roll back atomically.
                    displacedDir = Path.Combine(targetMcDirectory, ".import_old_" + Guid.NewGuid().ToString("N"));
                    Directory.Move(destDir, displacedDir);
                }

                Directory.Move(stageDir, destDir);
                stageDir = null;
                committed = true;
                result.ImportedSaves.Add(saveName);

                if (displacedDir != null && Directory.Exists(displacedDir))
                {
                    try { Directory.Delete(displacedDir, true); } catch { }
                    displacedDir = null;
                }
            }
            catch
            {
                // Roll back displaced existing save if final move into destDir failed.
                if (!committed && !Directory.Exists(destDir))
                {
                    bool restored = false;
                    if (displacedDir != null && Directory.Exists(displacedDir))
                    {
                        try
                        {
                            Directory.Move(displacedDir, destDir);
                            displacedDir = null;
                            restored = true;
                        }
                        catch { }
                    }
                    if (!restored && backupSaveDir != null && Directory.Exists(backupSaveDir))
                    {
                        try { CopyDirectoryRecursive(backupSaveDir, destDir); } catch { }
                    }
                }
                throw;
            }
            finally
            {
                if (stageDir != null && Directory.Exists(stageDir))
                {
                    try { Directory.Delete(stageDir, true); } catch { }
                }
                if (committed && displacedDir != null && Directory.Exists(displacedDir))
                {
                    try { Directory.Delete(displacedDir, true); } catch { }
                }
            }
        }

        result.ImportedSaves.Sort(StringComparer.OrdinalIgnoreCase);
        result.BackedUpSaves.Sort(StringComparer.OrdinalIgnoreCase);
        return result;
    }

    private static bool IsExaSaveName(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        foreach (string prefix in SavePrefixes)
        {
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static readonly HashSet<string> ReservedWinNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    private static void ValidateSafeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) ||
            name == "." || name == ".." ||
            name.EndsWith(".") || name.EndsWith(" ") ||
            name.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new InvalidDataException("Invalid save entry name: " + name);
        string baseName = name;
        int dot = baseName.IndexOf('.');
        if (dot >= 0) baseName = baseName.Substring(0, dot);
        if (ReservedWinNames.Contains(baseName))
            throw new InvalidDataException("Reserved save entry name: " + name);
    }

    private static string ReadAsciiZ(byte[] buffer, int offset, int maxLen)
    {
        int len = 0;
        while (len < maxLen && offset + len < buffer.Length && buffer[offset + len] != 0)
            len++;
        return Encoding.ASCII.GetString(buffer, offset, len).Trim();
    }

    private static ushort ReadU16(byte[] b, int o)
    {
        return (ushort)(b[o] | (b[o + 1] << 8));
    }

    private static uint ReadU32(byte[] b, int o)
    {
        return (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24));
    }

    private static void CopyDirectoryRecursive(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (string file in Directory.GetFiles(src))
            File.Copy(file, Path.Combine(dst, Path.GetFileName(file)), true);
        foreach (string sub in Directory.GetDirectories(src))
            CopyDirectoryRecursive(sub, Path.Combine(dst, Path.GetFileName(sub)));
    }

    // ---- Directory (PCSX2 Folder Memory Card or single BASLUS-21567-* folder) ----

    private static List<string> FindSaveDirectories(string rootDir)
    {
        var matches = new List<string>();
        string leaf = Path.GetFileName(rootDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (IsExaSaveName(leaf) && Directory.GetFiles(rootDir).Length > 0)
        {
            matches.Add(rootDir);
            return matches;
        }

        string[] searchRoots = new[] { rootDir, Path.Combine(rootDir, "mc0"), Path.Combine(rootDir, "mc1") };
        foreach (string candidateRoot in searchRoots)
        {
            if (!Directory.Exists(candidateRoot)) continue;
            foreach (string sub in Directory.GetDirectories(candidateRoot))
            {
                string name = Path.GetFileName(sub);
                if (IsExaSaveName(name) && Directory.GetFiles(sub).Length > 0)
                    matches.Add(sub);
            }
            if (matches.Count > 0) break;
        }
        return matches;
    }

    private static Dictionary<string, Dictionary<string, byte[]>> ReadSavesFromDirectory(string rootDir)
    {
        const long maxFileBytes = 8L * 1024L * 1024L;
        const long maxTotalBytes = 16L * 1024L * 1024L;
        long totalBytes = 0;
        var result = new Dictionary<string, Dictionary<string, byte[]>>(StringComparer.OrdinalIgnoreCase);
        foreach (string dir in FindSaveDirectories(rootDir))
        {
            var di = new DirectoryInfo(dir);
            if ((di.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Refusing symlink/reparse save directory: " + di.Name);
            string saveName = Path.GetFileName(dir);
            var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            foreach (string file in Directory.GetFiles(dir))
            {
                var fi = new FileInfo(file);
                if ((fi.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("Refusing symlink/reparse save file: " + fi.Name);
                if (fi.Length > maxFileBytes || totalBytes + fi.Length > maxTotalBytes)
                    throw new InvalidDataException("Save file exceeds maximum PS2 save size limit: " + fi.Name);
                totalBytes += fi.Length;
                files[Path.GetFileName(file)] = File.ReadAllBytes(file);
            }
            if (files.Count > 0)
                result[saveName] = files;
        }
        return result;
    }

    // ---- PSU (EMS / uLaunchELF single-save archive) ----

    private static List<string> InspectPsu(string path)
    {
        var saves = ReadSavesFromPsu(path);
        return new List<string>(saves.Keys);
    }

    private static Dictionary<string, Dictionary<string, byte[]>> ReadSavesFromPsu(string path)
    {
        var fi = new FileInfo(path);
        if (!fi.Exists || fi.Length < 512)
            throw new InvalidDataException("The selected .psu file is too small or corrupted.");
        if (fi.Length > 16L * 1024L * 1024L)
            throw new InvalidDataException("The selected .psu file exceeds the maximum PS2 save archive size (16 MB).");
        byte[] data = File.ReadAllBytes(path);

        ushort dirMode = ReadU16(data, 0x00);
        uint entryCount = ReadU32(data, 0x04);
        string saveName = ReadAsciiZ(data, 0x40, 32);

        if ((dirMode & DfDirectory) == 0 || entryCount < 2 || entryCount > 256)
            throw new InvalidDataException("The selected file is not a valid PS2 .psu save archive.");
        if (!IsExaSaveName(saveName))
            throw new InvalidDataException("This .psu save is for '" + saveName + "', not Shining Force EXA (USA SLUS-21567 / Japan SLPM-66646).");

        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        const long maxTotalBytes = 16L * 1024L * 1024L;
        long totalBytes = 0;
        int pos = 512;
        for (uint i = 0; i < entryCount; i++)
        {
            if (pos + 512 > data.Length)
                throw new InvalidDataException("Unexpected end of .psu file while reading entry header.");
            ushort mode = ReadU16(data, pos + 0x00);
            uint size = ReadU32(data, pos + 0x04);
            string name = ReadAsciiZ(data, pos + 0x40, 32);
            pos += 512;

            if ((mode & DfDirectory) != 0 || name == "." || name == "..")
                continue;
            if ((mode & DfFile) == 0)
                continue;

            if (size > 8u * 1024u * 1024u || totalBytes + (long)size > maxTotalBytes)
                throw new InvalidDataException("Entry '" + name + "' in .psu exceeds maximum PS2 save file size.");
            totalBytes += (long)size;
            long padded = (((long)size + 1023L) / 1024L) * 1024L;
            if (pos + (long)size > data.Length)
                throw new InvalidDataException("Unexpected end of .psu file while reading '" + name + "'.");

            byte[] content = new byte[size];
            Buffer.BlockCopy(data, pos, content, 0, (int)size);
            files[name] = content;
            if (pos + padded > data.Length && i + 1 < entryCount)
                throw new InvalidDataException("Corrupt .psu archive padding after '" + name + "'.");
            pos += (int)padded;
        }

        var result = new Dictionary<string, Dictionary<string, byte[]>>(StringComparer.OrdinalIgnoreCase);
        if (files.Count > 0)
            result[saveName] = files;
        return result;
    }

    // ---- PS2 MCFS (.ps2 / .mcd / .bin memory card image) ----

    private sealed class McfsReader : IDisposable
    {
        private readonly FileStream _stream;
        private readonly int _pageLen;
        private readonly int _rawPageLen;
        private readonly int _pagesPerCluster;
        private readonly int _clusterSize;
        private readonly uint _clustersPerCard;
        private readonly uint _allocOffset;
        private readonly uint _rootDirCluster;
        private readonly uint[] _ifcList = new uint[32];
        private readonly int _fatEntriesPerCluster;

        public McfsReader(string path)
        {
            _stream = File.OpenRead(path);
            try
            {
                if (_stream.Length < 512)
                    throw new InvalidDataException("File is too small to be a PS2 memory card image.");

                byte[] sb = new byte[512];
                if (_stream.Read(sb, 0, 512) != 512)
                    throw new InvalidDataException("Could not read PS2 memory card superblock.");

                string magic = Encoding.ASCII.GetString(sb, 0, McMagic.Length);
                if (magic != McMagic)
                    throw new InvalidDataException("Not a valid PS2 memory card image (.ps2 / .mcd).");

                _pageLen = ReadU16(sb, 0x28);
                _pagesPerCluster = ReadU16(sb, 0x2A);
                _clustersPerCard = ReadU32(sb, 0x30);
                _allocOffset = ReadU32(sb, 0x34);
                _rootDirCluster = ReadU32(sb, 0x3C);
                byte cardFlags = sb[0x152];

                if (_pageLen < 256 || _pageLen > 4096 || _pagesPerCluster < 1 || _pagesPerCluster > 16 ||
                    _clustersPerCard == 0 || _clustersPerCard > 262144u)
                    throw new InvalidDataException("Unsupported PS2 memory card geometry.");

                _clusterSize = _pageLen * _pagesPerCluster;
                _fatEntriesPerCluster = _clusterSize / 4;

                for (int i = 0; i < 32; i++)
                    _ifcList[i] = ReadU32(sb, 0x50 + i * 4);

                int eccBytes = (_pageLen / 128) * 4;
                long totalPages = (long)_clustersPerCard * _pagesPerCluster;
                long expectedNoEcc = totalPages * _pageLen;
                long expectedWithEcc = totalPages * (_pageLen + eccBytes);

                if (_stream.Length == expectedWithEcc)
                    _rawPageLen = _pageLen + eccBytes;
                else if (_stream.Length == expectedNoEcc)
                    _rawPageLen = _pageLen;
                else
                    _rawPageLen = (cardFlags & 0x01) != 0 ? _pageLen + eccBytes : _pageLen;
            }
            catch
            {
                _stream.Dispose();
                throw;
            }
        }

        public void Dispose() { _stream.Dispose(); }

        private byte[] ReadAbsoluteCluster(uint absCluster)
        {
            if (absCluster >= _clustersPerCard)
                throw new InvalidDataException("PS2 memory card cluster out of range: " + absCluster);

            byte[] data = new byte[_clusterSize];
            long firstPage = (long)absCluster * _pagesPerCluster;
            for (int p = 0; p < _pagesPerCluster; p++)
            {
                _stream.Seek((firstPage + p) * _rawPageLen, SeekOrigin.Begin);
                int read = _stream.Read(data, p * _pageLen, _pageLen);
                if (read != _pageLen)
                    throw new InvalidDataException("Unexpected end of PS2 memory card image.");
            }
            return data;
        }

        private uint NextRelativeCluster(uint relCluster)
        {
            uint fatClusterIndex = relCluster / (uint)_fatEntriesPerCluster;
            int fatOffset = (int)(relCluster % (uint)_fatEntriesPerCluster);
            uint ifcIndex = fatClusterIndex / (uint)_fatEntriesPerCluster;
            int ifcOffset = (int)(fatClusterIndex % (uint)_fatEntriesPerCluster);

            if (ifcIndex >= 32) return 0xFFFFFFFFu;
            uint ifcCluster = _ifcList[ifcIndex];
            if (ifcCluster == 0 || ifcCluster == 0xFFFFFFFFu) return 0xFFFFFFFFu;

            byte[] ifcData = ReadAbsoluteCluster(ifcCluster);
            uint fatCluster = ReadU32(ifcData, ifcOffset * 4);
            if (fatCluster == 0 || fatCluster == 0xFFFFFFFFu) return 0xFFFFFFFFu;

            byte[] fatData = ReadAbsoluteCluster(fatCluster);
            return ReadU32(fatData, fatOffset * 4);
        }

        private byte[] ReadChain(uint startRelCluster, long byteLength)
        {
            byte[] output = new byte[byteLength];
            long written = 0;
            uint current = startRelCluster;
            var visited = new HashSet<uint>();

            while (written < byteLength)
            {
                if (!visited.Add(current))
                    throw new InvalidDataException("Detected FAT loop in PS2 memory card image.");

                ulong absCluster = (ulong)_allocOffset + (ulong)current;
                if (absCluster >= (ulong)_clustersPerCard)
                    throw new InvalidDataException("PS2 memory card cluster out of range: " + absCluster);
                byte[] clusterData = ReadAbsoluteCluster((uint)absCluster);
                int toCopy = (int)Math.Min(clusterData.Length, byteLength - written);
                Buffer.BlockCopy(clusterData, 0, output, (int)written, toCopy);
                written += toCopy;

                if (written >= byteLength) break;
                uint fatEntry = NextRelativeCluster(current);
                if (fatEntry == 0xFFFFFFFFu || (fatEntry & 0x80000000u) == 0)
                    break;
                current = fatEntry & 0x7FFFFFFFu;
            }
            if (written < byteLength)
                throw new InvalidDataException("Truncated FAT chain in PS2 memory card image (expected " + byteLength + " bytes, read " + written + ").");
            return output;
        }

        private struct DirEntry
        {
            public ushort Mode;
            public uint Length;
            public uint Cluster;
            public string Name;
        }

        private List<DirEntry> ReadDirectory(uint startRelCluster, uint expectedCount)
        {
            uint count = expectedCount;
            if (count == 0)
            {
                byte[] first = ReadChain(startRelCluster, 512);
                count = ReadU32(first, 0x04);
            }
            if (count == 0 || count > 2048)
                return new List<DirEntry>();

            byte[] raw = ReadChain(startRelCluster, (long)count * 512L);
            var entries = new List<DirEntry>();
            for (uint i = 0; i < count; i++)
            {
                int o = (int)(i * 512);
                if (o + 512 > raw.Length) break;
                ushort mode = ReadU16(raw, o + 0x00);
                if ((mode & DfExists) == 0) continue;
                entries.Add(new DirEntry
                {
                    Mode = mode,
                    Length = ReadU32(raw, o + 0x04),
                    Cluster = ReadU32(raw, o + 0x10),
                    Name = ReadAsciiZ(raw, o + 0x40, 32)
                });
            }
            return entries;
        }

        public Dictionary<string, Dictionary<string, byte[]>> ExtractExaSaves()
        {
            const long maxTotalBytes = 16L * 1024L * 1024L;
            long totalBytes = 0;
            var result = new Dictionary<string, Dictionary<string, byte[]>>(StringComparer.OrdinalIgnoreCase);
            var rootEntries = ReadDirectory(_rootDirCluster, 0);
            foreach (var dir in rootEntries)
            {
                if ((dir.Mode & DfDirectory) == 0 || dir.Name == "." || dir.Name == "..")
                    continue;
                if (!IsExaSaveName(dir.Name))
                    continue;

                var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
                var subEntries = ReadDirectory(dir.Cluster, dir.Length);
                foreach (var f in subEntries)
                {
                    if ((f.Mode & DfFile) == 0 || f.Name == "." || f.Name == "..")
                        continue;
                    if (f.Length > 8 * 1024 * 1024 || totalBytes + (long)f.Length > maxTotalBytes)
                        throw new InvalidDataException("Save file '" + f.Name + "' exceeds maximum PS2 save size limit.");
                    totalBytes += (long)f.Length;
                    files[f.Name] = ReadChain(f.Cluster, f.Length);
                }
                if (files.Count > 0)
                    result[dir.Name] = files;
            }
            return result;
        }
    }

    private static List<string> InspectMemoryCard(string path)
    {
        using (var reader = new McfsReader(path))
            return new List<string>(reader.ExtractExaSaves().Keys);
    }

    private static Dictionary<string, Dictionary<string, byte[]>> ReadSavesFromMemoryCard(string path)
    {
        using (var reader = new McfsReader(path))
            return reader.ExtractExaSaves();
    }
}
