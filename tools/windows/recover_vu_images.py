"""GPT6: recover candidate VU images from bounded VIF captures; never auto-enable them.

Blocks can start mid-payload. Only parse from block start, stop at unknown/truncated
commands, and retain provenance. A hash match is required before using a candidate.
"""
from pathlib import Path
import json
import struct
import sys

ROOT = Path(__file__).resolve().parents[2]
TARGETS = set('ec8bff763f67cff9 a864497e421cdf33 cbe035f85cb97b7d eb38d54cfe752650 80c81bc66e940991 82a7b0c7d20f0578 3e88c2afffba584a e66db2446a859452 9223147fa34f0102'.split())


def hash_image(data):
    value = 1469598103934665603
    for byte in data:
        value = ((value ^ byte) * 1099511628211) & 0xffffffffffffffff
    return f'{value:016x}'


def main():
    seeds = [bytes(16384)] + [p.read_bytes() for p in (ROOT / 'game/vu1').glob('*.bin')]
    output = ROOT / 'generated/vu1_recovered'
    output.mkdir(exist_ok=True)
    found = []
    for arg in sys.argv[1:]:
        data = Path(arg).read_bytes()
        cursor = block = 0
        while cursor + 4 <= len(data):
            length, = struct.unpack_from('<I', data, cursor)
            cursor += 4
            if length > len(data) - cursor:
                raise ValueError(f'truncated capture: {arg}')
            payload = data[cursor:cursor + length]
            cursor += length
            images = [bytearray(seed) for seed in seeds]
            pos, cycle, modified = 0, 0x101, False
            while pos + 4 <= length:
                word, = struct.unpack_from('<I', payload, pos)
                pos += 4
                op, num, imm = (word >> 24) & 127, (word >> 16) & 255, word & 65535
                count = num or 256
                size = 0
                if op == 1:
                    cycle = imm
                elif op in (0x50, 0x51):
                    size = (imm or 65536) * 16
                elif op == 0x4a:
                    size = count * 8
                    dest = imm * 8
                    if pos + size > length or dest + size > 16384:
                        break
                    for image in images:
                        image[dest:dest + size] = payload[pos:pos + size]
                    modified = True
                elif op == 0x20:
                    size = 4
                elif op in (0x30, 0x31):
                    size = 16
                elif op & 0x60 == 0x60:
                    vn, vl = (op >> 2) & 3, op & 3
                    bits = 16 if vl == 3 and vn == 3 else (vn + 1) * (32 >> vl)
                    cl, wl = (cycle & 255) or 1, ((cycle >> 8) & 255) or 1
                    if cl < wl:
                        count = (count // wl) * cl + min(count % wl, cl)
                    size = (count * ((bits + 7) // 8) + 3) & ~3
                elif op in (0, 2, 3, 4, 5, 6, 7, 0x10, 0x11, 0x13, 0x14, 0x15, 0x17):
                    if modified and op in (0x14, 0x15, 0x17):
                        for index, image in enumerate(images):
                            digest = hash_image(image)
                            if digest in TARGETS:
                                (output / f'vu1_{digest}.bin').write_bytes(image)
                                found.append(dict(hash=digest, capture=arg, block=block, offset=pos - 4, seed=index))
                        modified = False
                else:
                    break
                if pos + size > length:
                    break
                pos += size
                if word & 0x80000000:
                    break
            block += 1
    (output / 'provenance.json').write_text(json.dumps(found, indent=2))
    print(f'exact target matches: {len(set(item["hash"] for item in found))}/9')


if __name__ == '__main__':
    main()
