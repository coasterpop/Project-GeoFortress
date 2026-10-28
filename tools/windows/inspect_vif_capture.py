from pathlib import Path
import struct
import sys

root = Path(__file__).resolve().parents[2]
d = (root / (sys.argv[1] if len(sys.argv)>1 else 'generated/vif_black_capture.bin')).read_bytes()
p = 0
chunks = []
while p < len(d):
    n = struct.unpack_from('<I', d, p)[0]
    p += 4
    chunks.append(d[p:p+n])
    p += n
print('blocks:', len(chunks))
for i, b in enumerate(chunks[-3:], len(chunks)-3):
    print(i, hex(len(b)), b[:32].hex(), b[-16:].hex())
b = chunks[-1]
print('last block head words:')
pos = 0
cycle = 0x101
history = []
while pos + 4 <= len(b):
    start = pos
    cmd = struct.unpack_from('<I', b, pos)[0]
    pos += 4
    op = (cmd >> 24) & 127
    num = (cmd >> 16) & 255
    imm = cmd & 65535
    history.append((start, cmd))
    if cmd & 0x80000000:
        print('IRQ reached', hex(start))
        break
    if op == 1:
        cycle = imm
    elif op in (0x50, 0x51):
        pos += (imm or 65536)*16
    elif op == 0x4a:
        pos += (num or 256)*8
    elif op == 0x20:
        pos += 4
    elif op in (0x30, 0x31):
        pos += 16
    elif op & 0x60 == 0x60:
        vn, vl = (op >> 2)&3, op&3
        bits = 16 if vl == 3 and vn == 3 else (vn+1)*(32 >> vl)
        count = num or 256
        cl, wl = (cycle&255) or 1, ((cycle>>8)&255) or 1
        if cl < wl:
            count = (count//wl)*cl + min(count%wl, cl)
        pos += ((count*((bits+7)//8))+3)&~3
for off, word in history[-35:]:
    print(f'{off:06x} {word:08x}')
print('raw near first divergence:')
divergence = history[-1][0]
for off in range((divergence&~15)-160, min((divergence&~15)+64, len(b)-15), 16):
    print(f'{off:06x}', ' '.join(f'{v:08x}' for v in struct.unpack_from('<4I', b, off)))
ram = (root / 'generated/ram_capture_same.bin').read_bytes()
needle = b[0x4b200:0x4b210]
at = ram.find(needle)
print('same corrupt header in previous RAM:', hex(at))
needle = b[0x4b1e0:0x4b200]
at = ram.find(needle)
matches = []
while at >= 0 and len(matches) < 15:
    matches.append(hex(at))
    at = ram.find(needle, at+1)
print('draw header locations:', matches)
magic = bytes.fromhex('00434255')
at = ram.find(magic)
matches = []
while at >= 0 and len(matches) < 20:
    matches.append((hex(at), ram[at:at+16].hex()))
    at = ram.find(magic, at+1)
print('UBC words in RAM:', matches)

