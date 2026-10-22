"""Summarise a PCSX2 GS dump (.gs, uncompressed, header version 9): GIF transfers per path, GIF tag
formats and primitives, and save the embedded screenshot as PNG.

  python tools/gsdump_stats.py dump.gs [screenshot.png]

The transfer path id is not the GIF path: current PCSX2 merges PATH1/2/3 in its GIF unit and records
every transfer with id 3, so per-path counts only say "GIF".
"""
import collections
import struct
import sys
import zlib

PATHS = {3: "GIF"}
PRIMS = ["point", "line", "linestrip", "tri", "tristrip", "trifan", "sprite", "?"]


def write_png(path, width, height, rgba):
    raw = b"".join(b"\0" + rgba[y * width * 4:(y + 1) * width * 4] for y in range(height))

    def chunk(kind, body):
        return struct.pack(">I", len(body)) + kind + body + struct.pack(">I", zlib.crc32(kind + body) & 0xFFFFFFFF)

    with open(path, "wb") as out:
        out.write(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">2I5B", width, height, 8, 6, 0, 0, 0)) +
                  chunk(b"IDAT", zlib.compress(raw, 6)) + chunk(b"IEND", b""))


def main():
    data = open(sys.argv[1], "rb").read()
    magic, header_size = struct.unpack_from("<2I", data, 0)
    if magic != 0xFFFFFFFF:
        sys.exit("old or compressed dump format; save it uncompressed")
    _, state_size, serial_off, serial_size, crc, width, height, shot_off, shot_size = struct.unpack_from("<9I", data, 8)
    header = data[8:8 + header_size]
    print("serial", header[serial_off:serial_off + serial_size].decode(), "crc %08x" % crc)
    if len(sys.argv) > 2 and shot_size:
        write_png(sys.argv[2], width, height, header[shot_off:shot_off + shot_size])

    offset = 8 + header_size + state_size + 8192
    transfers, sizes, formats, prims = (collections.Counter() for _ in range(4))
    vsyncs = 0
    while offset < len(data):
        kind = data[offset]
        offset += 1
        if kind == 0:
            path = data[offset]
            size = struct.unpack_from("<I", data, offset + 1)[0]
            packet = data[offset + 5:offset + 5 + size]
            offset += 5 + size
            name = PATHS.get(path, str(path))
            transfers[name] += 1
            sizes[name] += size
            pos = 0
            while pos + 16 <= len(packet):
                lo = struct.unpack_from("<Q", packet, pos)[0]
                pos += 16
                nloop, flg = lo & 0x7FFF, (lo >> 58) & 3
                nreg = (lo >> 60) & 15 or 16
                formats[(name, ["PACKED", "REGLIST", "IMAGE", "IMAGE*"][flg])] += 1
                if (lo >> 46) & 1:
                    prim = (lo >> 47) & 0x7FF
                    prims[(name, PRIMS[prim & 7], "tex" if prim & 0x10 else "flat")] += 1
                pos += nloop * nreg * 16 if flg == 0 else ((nloop * nreg * 8 + 15) & ~15) if flg == 1 else nloop * 16
        elif kind == 1:
            offset += 1
            vsyncs += 1
        elif kind == 2:
            offset += 4
        elif kind == 3:
            offset += 8192
        else:
            sys.exit("unknown packet type %d at 0x%x" % (kind, offset - 1))
    print("vsyncs", vsyncs)
    for name in transfers:
        print("%-6s transfers=%d bytes=%d" % (name, transfers[name], sizes[name]))
    print("tag formats:", dict(formats))
    print("PRE primitives:", dict(prims))


if __name__ == "__main__":
    main()
