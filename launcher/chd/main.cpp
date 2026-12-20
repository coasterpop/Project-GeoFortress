#define _FILE_OFFSET_BITS 64
#include <libchdr/chd.h>
#include <algorithm>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <filesystem>
#include <stdexcept>
#include <string>
#include <unordered_set>
#include <vector>

#if defined(_WIN32)
#include <fcntl.h>
#include <io.h>
#include <share.h>
#include <sys/stat.h>
#else
#include <fcntl.h>
#include <sys/stat.h>
#include <unistd.h>
#endif

namespace fs = std::filesystem;

struct DiscLayout {
    unsigned int stride = 2048, offset = 0;
    unsigned long long sectors = 0, bytes = 0;
    bool framed = false, mode2 = false;
};

static DiscLayout layout(chd_file* chd, const chd_header* h) {
    DiscLayout result;
    if (!h->logicalbytes || !h->hunkbytes || h->hunkbytes > 16 * 1024 * 1024)
        throw std::runtime_error("Invalid CHD logical or hunk size.");
    if (h->unitbytes == 2448 || h->unitbytes == 2352) {
        char metadata[1024] = {};
        uint32_t length = 0;
        uint32_t tag = CDROM_TRACK_METADATA2_TAG;
        chd_error error = chd_get_metadata(chd, tag, 0, metadata, sizeof(metadata) - 1, &length, nullptr, nullptr);
        bool extended = error == CHDERR_NONE;
        if (!extended) {
            tag = CDROM_TRACK_METADATA_TAG;
            error = chd_get_metadata(chd, tag, 0, metadata, sizeof(metadata) - 1, &length, nullptr, nullptr);
        }
        if (error != CHDERR_NONE || length >= sizeof(metadata))
            throw std::runtime_error("Raw-sector CHD is missing supported track metadata.");
        int track = 0, frames = 0, pregap = 0, postgap = 0;
        char type[64] = {}, subtype[64] = {}, pgtype[64] = {}, pgsub[64] = {};
        int fields = extended
            ? sscanf(metadata, "TRACK:%d TYPE:%63s SUBTYPE:%63s FRAMES:%d PREGAP:%d PGTYPE:%63s PGSUB:%63s POSTGAP:%d",
                     &track, type, subtype, &frames, &pregap, pgtype, pgsub, &postgap)
            : sscanf(metadata, "TRACK:%d TYPE:%63s SUBTYPE:%63s FRAMES:%d", &track, type, subtype, &frames);
        if (fields != (extended ? 8 : 4) || track != 1 || frames <= 0 || pregap != 0 || postgap != 0)
            throw std::runtime_error("CHD track layout is unsupported: one data track without gaps is required.");
        for (uint32_t otherTag : {(uint32_t)CDROM_TRACK_METADATA_TAG, (uint32_t)CDROM_TRACK_METADATA2_TAG}) {
            if (chd_get_metadata(chd, otherTag, 1, metadata, sizeof(metadata) - 1, nullptr, nullptr, nullptr) == CHDERR_NONE)
                throw std::runtime_error("Multitrack/audio CHDs are unsupported for this game.");
        }
        if (strcmp(type, "MODE1") == 0 || strcmp(type, "MODE2_FORM1") == 0) result.offset = 0;
        else if (strcmp(type, "MODE1_RAW") == 0) result.offset = 16;
        else if (strcmp(type, "MODE2_RAW") == 0) { result.offset = 24; result.mode2 = true; }
        else throw std::runtime_error(std::string("Unsupported CHD data track type: ") + type);
        result.stride = h->unitbytes;
        result.framed = true;
        result.sectors = (unsigned long long)frames;
        if (h->hunkbytes % result.stride || h->logicalbytes % result.stride || result.sectors > h->logicalbytes / result.stride)
            throw std::runtime_error("CHD data track exceeds available sectors or crosses hunk boundaries.");
        result.bytes = result.sectors * 2048;
    } else {
        // Older/generic CHDs can label a contiguous DVD byte stream with 512-byte units.
        if ((h->unitbytes != 2048 && h->unitbytes != 512 && h->unitbytes != 1) || h->logicalbytes % 2048)
            throw std::runtime_error("Unsupported CHD sector layout: unit=" + std::to_string(h->unitbytes) +
                                     ", hunk=" + std::to_string(h->hunkbytes) +
                                     ", logical=" + std::to_string(h->logicalbytes) + ". Please report these values.");
        result.bytes = h->logicalbytes;
        result.sectors = result.bytes / 2048;
    }
    return result;
}

static std::string pathToUtf8(const fs::path& p) {
    const auto u8 = p.u8string();
    return std::string(reinterpret_cast<const char*>(u8.data()), u8.size());
}

static FILE* openReadBinary(const fs::path& p) {
#if defined(_WIN32)
    return _wfopen(p.c_str(), L"rb");
#else
    return std::fopen(p.c_str(), "rb");
#endif
}

static FILE* openWriteBinary(const fs::path& p) {
#if defined(_WIN32)
    return _wfopen(p.c_str(), L"wb");
#else
    return std::fopen(p.c_str(), "wb");
#endif
}

static bool seek64(FILE* f, uint64_t offset) {
#if defined(_WIN32)
    return _fseeki64(f, static_cast<long long>(offset), SEEK_SET) == 0;
#else
    return fseeko(f, static_cast<off_t>(offset), SEEK_SET) == 0;
#endif
}

struct SectorReader {
    virtual ~SectorReader() = default;
    virtual uint64_t totalSectors() const = 0;
    virtual void readSector(uint64_t lba, uint8_t out[2048]) = 0;
};

struct IsoSectorReader final : SectorReader {
    FILE* file = nullptr;
    uint64_t sectors = 0;
    uint64_t stride = 2048;
    uint64_t dataOffset = 0;

    explicit IsoSectorReader(const fs::path& path) {
        file = openReadBinary(path);
        if (!file)
            throw std::runtime_error("Cannot open disc image for reading: " + pathToUtf8(path));
        std::error_code ec;
        const uint64_t sz = fs::file_size(path, ec);
        if (ec || sz < 2048ULL * 17ULL) {
            std::fclose(file);
            file = nullptr;
            throw std::runtime_error("Disc image is too small or unreadable.");
        }

        struct Scheme { uint64_t stride; uint64_t offset; };
        constexpr Scheme kSchemes[] = {
            {2048, 0},
            {2352, 16},
            {2352, 24},
            {2448, 16},
            {2448, 24},
            {2336, 8},
        };
        uint8_t probe[2048];
        bool detected = false;
        for (const Scheme& sc : kSchemes) {
            const uint64_t count = sz / sc.stride;
            if (count <= 16) continue;
            const uint64_t limit = std::min<uint64_t>(count, 80);
            for (uint64_t lba = 16; lba < limit; ++lba) {
                const uint64_t pos = lba * sc.stride + sc.offset;
                if (pos + 2048 > sz) break;
                if (!seek64(file, pos) || std::fread(probe, 1, 2048, file) != 2048) break;
                if (probe[0] == 1 && std::memcmp(probe + 1, "CD001", 5) == 0 && probe[6] == 1) {
                    stride = sc.stride;
                    dataOffset = sc.offset;
                    sectors = count;
                    detected = true;
                    break;
                }
            }
            if (detected) break;
        }
        if (!detected) {
            stride = 2048;
            dataOffset = 0;
            sectors = sz / 2048;
        }
    }
    ~IsoSectorReader() override {
        if (file) std::fclose(file);
    }
    uint64_t totalSectors() const override { return sectors; }
    void readSector(uint64_t lba, uint8_t out[2048]) override {
        if (lba >= sectors)
            throw std::runtime_error("Disc sector out of range: " + std::to_string(lba));
        if (!seek64(file, lba * stride + dataOffset) || std::fread(out, 1, 2048, file) != 2048)
            throw std::runtime_error("Failed to read disc sector " + std::to_string(lba));
    }
};

struct ChdSectorReader final : SectorReader {
    FILE* file = nullptr;
    chd_file* chd = nullptr;
    const chd_header* hdr = nullptr;
    DiscLayout disc{};
    std::vector<uint8_t> hunkBuf;
    uint64_t cachedHunk = UINT64_MAX;

    explicit ChdSectorReader(const fs::path& path) {
        file = openReadBinary(path);
        if (!file)
            throw std::runtime_error("Cannot open CHD image for reading: " + pathToUtf8(path));
        chd_error err = chd_open_file(file, CHD_OPEN_READ, nullptr, &chd);
        if (err != CHDERR_NONE) {
            std::fclose(file);
            file = nullptr;
            throw std::runtime_error(chd_error_string(err));
        }
        try {
            hdr = chd_get_header(chd);
            disc = layout(chd, hdr);
            hunkBuf.resize(hdr->hunkbytes);
        } catch (...) {
            chd_close(chd);
            chd = nullptr;
            std::fclose(file);
            file = nullptr;
            throw;
        }
    }
    ~ChdSectorReader() override {
        if (chd) chd_close(chd);
        if (file) std::fclose(file);
    }
    uint64_t totalSectors() const override { return disc.sectors; }
    void loadHunk(uint64_t hunkIdx) {
        if (cachedHunk == hunkIdx) return;
        if (!hdr || hunkIdx >= hdr->totalhunks)
            throw std::runtime_error("CHD hunk index out of range.");
        chd_error err = chd_read(chd, static_cast<uint32_t>(hunkIdx), hunkBuf.data());
        if (err != CHDERR_NONE)
            throw std::runtime_error(chd_error_string(err));
        cachedHunk = hunkIdx;
    }
    void readSector(uint64_t lba, uint8_t out[2048]) override {
        if (lba >= disc.sectors)
            throw std::runtime_error("CHD sector out of range: " + std::to_string(lba));
        const uint64_t rawByteOff = lba * static_cast<uint64_t>(disc.stride);
        const uint64_t hunkBytes = hdr->hunkbytes;
        if (disc.framed) {
            const uint64_t hunkIdx = rawByteOff / hunkBytes;
            const size_t inHunk = static_cast<size_t>(rawByteOff % hunkBytes);
            loadHunk(hunkIdx);
            const uint8_t* sector = hunkBuf.data() + inHunk;
            if (disc.offset) {
                if (sector[0] != 0 || sector[11] != 0 || sector[15] != (disc.mode2 ? 2 : 1))
                    throw std::runtime_error("Invalid raw CD sector header.");
                for (int n = 1; n < 11; ++n)
                    if (sector[n] != 255)
                        throw std::runtime_error("Invalid raw CD sector sync.");
                if (disc.mode2 && (sector[18] & 0x20))
                    throw std::runtime_error("Mode 2 Form 2 sectors cannot contain this game's DVD filesystem.");
            }
            std::memcpy(out, sector + disc.offset, 2048);
        } else {
            size_t copied = 0;
            while (copied < 2048) {
                const uint64_t absOff = rawByteOff + copied;
                const uint64_t hunkIdx = absOff / hunkBytes;
                const size_t inHunk = static_cast<size_t>(absOff % hunkBytes);
                const size_t chunk = std::min<size_t>(2048 - copied, static_cast<size_t>(hunkBytes - inHunk));
                loadHunk(hunkIdx);
                std::memcpy(out + copied, hunkBuf.data() + inHunk, chunk);
                copied += chunk;
            }
        }
    }
};

static uint32_t readLe32(const uint8_t* p) {
    return uint32_t(p[0]) | (uint32_t(p[1]) << 8) | (uint32_t(p[2]) << 16) | (uint32_t(p[3]) << 24);
}

struct IsoEntry {
    uint32_t lba = 0;
    uint32_t size = 0;
    fs::path relPath;
};

static std::string cleanIsoName(const uint8_t* raw, size_t len) {
    std::string s(reinterpret_cast<const char*>(raw), len);
    if (s.find('\0') != std::string::npos)
        throw std::runtime_error("Unsafe ISO9660 filename containing NUL byte.");
    const size_t semi = s.find(';');
    if (semi != std::string::npos) s.resize(semi);
    while (!s.empty() && (s.back() == '.' || s.back() == ' ')) s.pop_back();
    if (s.empty() || s == "." || s == "..")
        throw std::runtime_error("Unsafe ISO9660 filename: " + s);
    for (unsigned char ch : s) {
        if (ch < 0x20u || ch == '/' || ch == '\\' || ch == ':' || ch == '*' ||
            ch == '?' || ch == '"' || ch == '<' || ch == '>' || ch == '|')
            throw std::runtime_error("Unsafe ISO9660 filename: " + s);
    }
    std::string stem = s;
    const size_t dot = stem.find('.');
    if (dot != std::string::npos) stem.resize(dot);
    for (char& ch : stem)
        if (ch >= 'a' && ch <= 'z') ch = char(ch - 'a' + 'A');
    static const std::unordered_set<std::string> kReservedWinNames = {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };
    if (kReservedWinNames.count(stem) != 0u)
        throw std::runtime_error("Reserved Windows device name in ISO9660 filesystem: " + s);
    return s;
}

static void walkIsoDir(SectorReader& reader, uint32_t dirLba, uint32_t dirSize, const fs::path& relDir,
                       std::vector<IsoEntry>& out, std::unordered_set<uint32_t>& visitedDirs,
                       std::unordered_set<std::string>& seenPaths, int depth = 0) {
    constexpr uint32_t kMaxDirBytes = 4u * 1024u * 1024u;
    constexpr size_t kMaxIsoEntries = 65536u;
    if (depth > 16)
        throw std::runtime_error("ISO9660 directory nesting too deep.");
    if (dirSize > kMaxDirBytes)
        throw std::runtime_error("ISO9660 directory exceeds maximum size limit.");
    if (!visitedDirs.insert(dirLba).second)
        throw std::runtime_error("ISO9660 directory loop detected.");
    const uint64_t secCount = (uint64_t(dirSize) + 2047ULL) / 2048ULL;
    if (uint64_t(dirLba) + secCount > reader.totalSectors())
        throw std::runtime_error("ISO9660 directory extends past end of disc image.");
    uint8_t sec[2048];
    for (uint64_t s = 0; s < secCount; ++s) {
        reader.readSector(uint64_t(dirLba) + s, sec);
        size_t pos = 0;
        while (pos < 2048) {
            const uint8_t recLen = sec[pos];
            if (recLen == 0) break;
            if (pos + recLen > 2048 || recLen < 34)
                throw std::runtime_error("Corrupt ISO9660 directory record.");
            const uint32_t entryLba = readLe32(sec + pos + 2);
            const uint32_t entrySize = readLe32(sec + pos + 10);
            const uint8_t flags = sec[pos + 25];
            const uint8_t nameLen = sec[pos + 32];
            if (33u + nameLen > recLen)
                throw std::runtime_error("Corrupt ISO9660 filename length.");
            const uint8_t* namePtr = sec + pos + 33;
            const bool isDot = (nameLen == 1 && (namePtr[0] == 0x00 || namePtr[0] == 0x01));
            if (!isDot) {
                if (flags & 0x80)
                    throw std::runtime_error("Multi-extent ISO9660 files are unsupported.");
                const std::string name = cleanIsoName(namePtr, nameLen);
                const fs::path rel = relDir.empty() ? fs::path(name) : (relDir / name);
                std::string relKey = rel.generic_string();
                for (char& ch : relKey)
                    if (ch >= 'A' && ch <= 'Z') ch = char(ch - 'A' + 'a');
                if (!seenPaths.insert(relKey).second)
                    throw std::runtime_error("Duplicate ISO9660 path: " + rel.generic_string());
                if (flags & 0x02) {
                    walkIsoDir(reader, entryLba, entrySize, rel, out, visitedDirs, seenPaths, depth + 1);
                } else {
                    if (out.size() >= kMaxIsoEntries)
                        throw std::runtime_error("ISO9660 filesystem exceeds maximum file count.");
                    const uint64_t fileSecs = (uint64_t(entrySize) + 2047ULL) / 2048ULL;
                    if (uint64_t(entryLba) + fileSecs > reader.totalSectors())
                        throw std::runtime_error("ISO9660 file extends past end of disc image: " + name);
                    out.push_back({entryLba, entrySize, rel});
                }
            }
            pos += recLen;
        }
    }
}

static void extractFilesystem(SectorReader& reader, const fs::path& outDir) {
    uint8_t pvd[2048];
    bool foundPvd = false;
    for (uint64_t s = 16; s < 80 && s < reader.totalSectors(); ++s) {
        reader.readSector(s, pvd);
        if (pvd[0] == 1 && std::memcmp(pvd + 1, "CD001", 5) == 0 && pvd[6] == 1) {
            foundPvd = true;
            break;
        }
        if (pvd[0] == 255) break;
    }
    if (!foundPvd)
        throw std::runtime_error("No ISO9660 Primary Volume Descriptor found in disc image.");

    const uint32_t rootLba = readLe32(pvd + 156 + 2);
    const uint32_t rootSize = readLe32(pvd + 156 + 10);
    if (rootLba == 0 || rootSize == 0)
        throw std::runtime_error("Invalid ISO9660 root directory.");

    std::vector<IsoEntry> entries;
    std::unordered_set<uint32_t> visitedDirs;
    std::unordered_set<std::string> seenPaths;
    walkIsoDir(reader, rootLba, rootSize, {}, entries, visitedDirs, seenPaths);
    if (entries.empty())
        throw std::runtime_error("ISO9660 filesystem contains no files.");

    uint64_t totalBytes = 0;
    const uint64_t discBytes = reader.totalSectors() * 2048ULL;
    for (const auto& e : entries) {
        if (totalBytes > discBytes - e.size)
            throw std::runtime_error("ISO9660 extracted size exceeds disc image capacity (overlapping extents).");
        totalBytes += e.size;
    }
    if (totalBytes == 0) totalBytes = 1;

    fs::create_directories(outDir);
    uint64_t doneBytes = 0;
    int lastPercent = -1;
    uint8_t sec[2048];

    for (const auto& e : entries) {
        const fs::path dest = outDir / e.relPath;
        if (dest.has_parent_path())
            fs::create_directories(dest.parent_path());
        FILE* f = openWriteBinary(dest);
        if (!f)
            throw std::runtime_error("Cannot create output file: " + pathToUtf8(dest));
        uint32_t remaining = e.size;
        uint64_t lba = e.lba;
        while (remaining > 0) {
            reader.readSector(lba++, sec);
            const size_t chunk = std::min<uint32_t>(remaining, 2048u);
            if (std::fwrite(sec, 1, chunk, f) != chunk) {
                std::fclose(f);
                throw std::runtime_error("Write failed (check free disk space): " + pathToUtf8(dest));
            }
            remaining -= static_cast<uint32_t>(chunk);
            doneBytes += chunk;
            const int pct = static_cast<int>((doneBytes * 100ULL) / totalBytes);
            if (pct != lastPercent) {
                std::printf("PROGRESS %d\n", pct);
                std::fflush(stdout);
                lastPercent = pct;
            }
        }
        if (std::fclose(f) != 0)
            throw std::runtime_error("Failed to finalize output file: " + pathToUtf8(dest));
    }
    if (lastPercent < 100) {
        std::printf("PROGRESS 100\n");
        std::fflush(stdout);
    }
    std::printf("EXTRACTED_FILES=%zu\nEXTRACTED_BYTES=%llu\n", entries.size(),
                static_cast<unsigned long long>(doneBytes));
}

static int runApp(const std::vector<fs::path>& args) {
    FILE* input = nullptr;
    FILE* output = nullptr;
    chd_file* chd = nullptr;
    bool created = false;
    fs::path createdPath;
    try {
        if (args.size() == 4 && args[1] == "--extract-iso") {
            IsoSectorReader reader(args[2]);
            extractFilesystem(reader, args[3]);
            return 0;
        }
        if (args.size() == 4 && args[1] == "--extract-chd") {
            ChdSectorReader reader(args[2]);
            extractFilesystem(reader, args[3]);
            return 0;
        }

        const bool info = args.size() == 3 && args[1] == "--info";
        if (args.size() != 3)
            throw std::runtime_error(
                "Usage: GeoChdTool input.chd output.disc | --info input.chd | --extract-iso input.iso out_dir | --extract-chd input.chd out_dir");

        input = openReadBinary(args[info ? 2 : 1]);
        if (!input) throw std::runtime_error("Cannot open the CHD backup for reading.");
        chd_error error = chd_open_file(input, CHD_OPEN_READ, nullptr, &chd);
        if (error != CHDERR_NONE) throw std::runtime_error(chd_error_string(error));
        const chd_header* h = chd_get_header(chd);
        DiscLayout disc = layout(chd, h);
        if (info) {
            std::printf("BYTES=%llu\nUNIT=%u\nHUNK=%u\nFRAMED=%d\n", disc.bytes, h->unitbytes, h->hunkbytes, (int)disc.framed);
            chd_close(chd);
            std::fclose(input);
            return 0;
        }

        createdPath = args[2];
        int fd = -1;
#if defined(_WIN32)
        if (_wsopen_s(&fd, createdPath.c_str(), _O_CREAT | _O_EXCL | _O_WRONLY | _O_BINARY, _SH_DENYWR, _S_IREAD | _S_IWRITE) != 0)
            throw std::runtime_error("Cannot create temporary disc file; existing files are never overwritten.");
        created = true;
        output = _fdopen(fd, "wb");
        if (!output) { _close(fd); throw std::runtime_error("Cannot open temporary output stream."); }
#else
        fd = open(createdPath.c_str(), O_CREAT | O_EXCL | O_WRONLY, 0644);
        if (fd < 0)
            throw std::runtime_error("Cannot create temporary disc file; existing files are never overwritten.");
        created = true;
        output = fdopen(fd, "wb");
        if (!output) { close(fd); throw std::runtime_error("Cannot open temporary output stream."); }
#endif
        std::vector<unsigned char> buffer(h->hunkbytes);
        unsigned long long done = 0, written = 0;
        int last = -1;
        for (unsigned int index = 0; done < h->logicalbytes; ++index) {
            error = chd_read(chd, index, buffer.data());
            if (error != CHDERR_NONE) throw std::runtime_error(chd_error_string(error));
            size_t count = (size_t)std::min<unsigned long long>(buffer.size(), h->logicalbytes - done);
            if (disc.framed) {
                for (size_t pos = 0; pos < count && written < disc.bytes; pos += disc.stride) {
                    if (disc.offset) {
                        const unsigned char* sector = buffer.data() + pos;
                        if (sector[0] != 0 || sector[11] != 0 || sector[15] != (disc.mode2 ? 2 : 1))
                            throw std::runtime_error("Invalid raw CD sector header.");
                        for (int n = 1; n < 11; ++n)
                            if (sector[n] != 255)
                                throw std::runtime_error("Invalid raw CD sector sync.");
                        if (disc.mode2 && (sector[18] & 0x20))
                            throw std::runtime_error("Mode 2 Form 2 sectors cannot contain this game's DVD filesystem.");
                    }
                    if (std::fwrite(buffer.data() + pos + disc.offset, 1, 2048, output) != 2048)
                        throw std::runtime_error("Cannot write temporary disc data. Check free disk space.");
                    written += 2048;
                }
            } else {
                if (std::fwrite(buffer.data(), 1, count, output) != count)
                    throw std::runtime_error("Cannot write temporary disc data. Check free disk space.");
                written += count;
            }
            done += count;
            int percent = (int)(done * 100 / h->logicalbytes);
            if (percent != last) {
                std::printf("PROGRESS %d\n", percent);
                std::fflush(stdout);
                last = percent;
            }
        }
        if (written != disc.bytes) throw std::runtime_error("Truncated decoded CHD data.");
        int result = std::fclose(output);
        output = nullptr;
        if (result) throw std::runtime_error("Cannot finish writing temporary disc data.");
        chd_close(chd);
        std::fclose(input);
        return 0;
    } catch (const std::exception& e) {
        std::fprintf(stderr, "%s\n", e.what());
        if (output) std::fclose(output);
        if (chd) chd_close(chd);
        if (input) std::fclose(input);
        if (created) {
            std::error_code ec;
            fs::remove(createdPath, ec);
        }
        return 1;
    }
}

#if defined(_WIN32)
int wmain(int argc, wchar_t** argv) {
    std::vector<fs::path> args;
    args.reserve(argc);
    for (int i = 0; i < argc; ++i) args.emplace_back(argv[i]);
    return runApp(args);
}
#else
int main(int argc, char** argv) {
    std::vector<fs::path> args;
    args.reserve(argc);
    for (int i = 0; i < argc; ++i) args.emplace_back(argv[i]);
    return runApp(args);
}
#endif
