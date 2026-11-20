"""Read a PS2X_NATIVE_VERIFY_DUMP file (overrides/sfexa_native_list.cpp): the engine's draw list of one frame and
the VU1 kicks after it. Prints the VIF command trace of the list (programs, MSCAL/MSCNT, UNPACK targets) and the
kick sequence, to check the verifier's model of VU1 memory against what VU1 really sent.
usage: python native_list_dump.py <dump> [--program 0x3a4ca0] [--max 400] [--kicks]"""
import struct, sys

KIND = {0: "VIF", 1: "DIRECT", 2: "PROGRAM"}
UNPACK_FMT = {0x0: "S-32", 0x1: "S-16", 0x2: "S-8", 0x4: "V2-32", 0x5: "V2-16", 0x6: "V2-8", 0x8: "V3-32", 0x9: "V3-16",
              0xA: "V3-8", 0xC: "V4-32", 0xD: "V4-16", 0xE: "V4-8", 0xF: "V4-5"}

def records(path):
    d = open(path, "rb").read()
    p = 0
    while p + 20 <= len(d):
        tag, a, b, c, size = struct.unpack_from("<5I", d, p)
        p += 20
        yield tag, a, b, c, d[p:p + size]
        p += size

def unpack_size(cmd, cl, wl):
    vn, vl = (cmd >> 26) & 3, (cmd >> 24) & 3
    num = (cmd >> 16) & 0xFF or 256
    bits = (32 >> vl) * (vn + 1)
    if wl <= cl:
        n = num
    else:
        n = cl * (num // wl) + min(num % wl, cl)
    return ((bits * n + 31) // 32) * 4

def vif_trace(data, state, out):
    p = 0
    while p + 4 <= len(data):
        cmd, = struct.unpack_from("<I", data, p)
        op = (cmd >> 24) & 0x7F
        imm = cmd & 0xFFFF
        p += 4
        if op == 0x01:
            state["cl"], state["wl"] = imm & 0xFF, (imm >> 8) & 0xFF
            out.append("STCYCL cl=%d wl=%d" % (state["cl"], state["wl"]))
        elif op == 0x02: out.append("OFFSET %#x" % (imm & 0x3FF))
        elif op == 0x03: out.append("BASE %#x" % (imm & 0x3FF))
        elif op == 0x04: out.append("ITOP %#x" % (imm & 0x3FF))
        elif op == 0x05: out.append("STMOD %d" % (imm & 3))
        elif op in (0x14, 0x15, 0x17):
            out.append("%s %#x" % ({0x14: "MSCAL", 0x15: "MSCALF", 0x17: "MSCNT"}[op], imm * 8 if op != 0x17 else 0))
        elif op in (0x10, 0x11, 0x13): out.append({0x10: "FLUSHE", 0x11: "FLUSH", 0x13: "FLUSHA"}[op])
        elif op == 0x20:
            out.append("STMASK %08x" % struct.unpack_from("<I", data, p)[0]); p += 4
        elif op in (0x30, 0x31):
            out.append("%s %s" % ("STROW" if op == 0x30 else "STCOL",
                                  " ".join("%08x" % v for v in struct.unpack_from("<4I", data, p)))); p += 16
        elif op == 0x4A:
            num = (cmd >> 16) & 0xFF or 256
            out.append("MPG %#x num %d" % (imm * 8, num)); p += num * 8
        elif op in (0x50, 0x51):
            out.append("DIRECT qwc %d" % (imm or 65536)); p += (imm or 65536) * 16
        elif op >= 0x60:
            size = unpack_size(cmd, state.get("cl", 1), state.get("wl", 1))
            first = data[p:p + min(size, 16)]
            out.append("UNPACK %s addr %#x%s%s%s num %d mask=%d bytes %d first %s" % (
                UNPACK_FMT.get((cmd >> 24) & 0xF, "?"), imm & 0x3FF, " +TOPS" if imm & 0x8000 else "",
                " usn" if imm & 0x4000 else "", "", (cmd >> 16) & 0xFF or 256, (cmd >> 28) & 1, size, first.hex()))
            p += size
        elif op == 0x00: pass
        else: out.append("?%08x" % cmd)

def main():
    path = sys.argv[1]
    focus = int(sys.argv[sys.argv.index("--program") + 1], 0) if "--program" in sys.argv else None
    limit = int(sys.argv[sys.argv.index("--max") + 1]) if "--max" in sys.argv else 400
    program, state, shown, kicks = None, {}, 0, []
    for tag, a, b, c, data in records(path):
        if tag == 0x4B43494B:
            kicks.append((a, data))
            continue
        kind, qwc = b >> 24, b & 0xFFFFFF
        if kind == 2:
            program = a
            if focus is None or program == focus:
                print("== PROGRAM %#08x" % a)
            continue
        lines = []
        if c:
            vif_trace(struct.pack("<I", c), state, lines)
        if kind == 0:
            vif_trace(data, state, lines)
        else:
            lines.append("DIRECT ref %#x qwc %d" % (a, qwc))
        if focus is None or program == focus:
            for l in lines:
                if shown < limit:
                    print("   ", l)
                    shown += 1
    print("kicks: %d" % len(kicks))
    if "--kicks" in sys.argv:
        for addr, data in kicks[:200]:
            tag, = struct.unpack_from("<Q", data, 0) if len(data) >= 8 else (0,)
            print("  kick %#06x bytes %4d nloop %d prim %#x first %s" % (addr, len(data), tag & 0x7FFF,
                  (tag >> 47) & 0x7FF, data[16:32].hex()))

if __name__ == "__main__":
    main()
