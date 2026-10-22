"""Read EE memory of a game running in PCSX2 over PINE (Settings > Advanced > Enable PINE).

Reference only: compare game state with the recompiled build. Read-only, no writes.

  python tools/pine.py info
  python tools/pine.py dump 493a00 40          # hex words
  python tools/pine.py save 4d9d00 100000 out.bin
"""
import socket
import struct
import sys

PORT = 28011
OP_READ8, OP_READ32, OP_READ64 = 0, 2, 3
OP_VERSION, OP_TITLE, OP_ID, OP_UUID, OP_GAMEVER, OP_STATUS = 8, 0xB, 0xC, 0xD, 0xE, 0xF
BATCH = 4096  # Read64 commands per message (PCSX2 limits a reply to ~450 KB)


class Pine:
    def __init__(self, port=PORT):
        self.sock = socket.create_connection(("127.0.0.1", port), timeout=10)

    def _call(self, payload):
        self.sock.sendall(struct.pack("<I", len(payload) + 4) + payload)
        head = self._recv(4)
        size = struct.unpack("<I", head)[0]
        body = self._recv(size - 4)
        if body[0] != 0:
            raise RuntimeError("PINE request failed")
        return body[1:]

    def _recv(self, n):
        data = b""
        while len(data) < n:
            chunk = self.sock.recv(n - len(data))
            if not chunk:
                raise ConnectionError("PINE connection closed")
            data += chunk
        return data

    def string(self, op):
        body = self._call(bytes([op]))
        size = struct.unpack_from("<I", body)[0]
        return body[4:4 + size].split(b"\0")[0].decode(errors="replace")

    def status(self):
        return {0: "running", 1: "paused", 2: "shutdown"}.get(struct.unpack("<I", self._call(bytes([OP_STATUS])))[0])

    def read(self, address, size):
        """Reads size bytes (multiple of 8 after alignment) from EE memory."""
        start = address & ~7
        end = (address + size + 7) & ~7
        out = bytearray()
        for base in range(start, end, BATCH * 8):
            count = min(BATCH, (end - base) // 8)
            msg = b"".join(bytes([OP_READ64]) + struct.pack("<I", base + i * 8) for i in range(count))
            out += self._call(msg)
        return bytes(out[address - start:address - start + size])


def main():
    pine = Pine()
    cmd = sys.argv[1] if len(sys.argv) > 1 else "info"
    if cmd == "info":
        print("version:", pine.string(OP_VERSION))
        print("status:", pine.status())
        for name, op in (("title", OP_TITLE), ("id", OP_ID), ("uuid", OP_UUID), ("game version", OP_GAMEVER)):
            try:
                print(name + ":", pine.string(op))
            except Exception as error:  # no game loaded
                print(name + ":", error)
    elif cmd == "dump":
        address, size = int(sys.argv[2], 16), int(sys.argv[3], 16)
        data = pine.read(address, size)
        for offset in range(0, len(data), 32):
            words = struct.unpack_from("<%dI" % (min(32, len(data) - offset) // 4), data, offset)
            print("%08x: %s" % (address + offset, " ".join("%08x" % w for w in words)))
    elif cmd == "save":
        address, size = int(sys.argv[2], 16), int(sys.argv[3], 16)
        open(sys.argv[4], "wb").write(pine.read(address, size))
    else:
        sys.exit(__doc__)


if __name__ == "__main__":
    main()
