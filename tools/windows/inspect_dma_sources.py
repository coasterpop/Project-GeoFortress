from pathlib import Path
import struct

root = Path(__file__).resolve().parents[2]
prefix = root / 'generated/vif_codewatch_capture.bin.dma.0'
ram = Path(str(prefix) + '.ram').read_bytes()
lines = Path(str(prefix) + '.txt').read_text().splitlines()
print(lines[0])
for line in lines[1:]:
    off, src, size, tag = (int(v, 16) for v in line.split())
    if off < 0x4b280 and off + size > 0x4b1d0:
        print('span:', line)
        for addr in (tag, src):
            addr &= 0x1ffffff
            print(f'RAM {addr:08x}:', ram[addr:addr+64].hex())
        if off <= 0x4b200 < off + size:
            addr = (src + 0x4b200-off) & 0x1ffffff
            print('bad stream source:', hex(addr))
            for a in range((addr&~15)-32, (addr&~15)+96, 16):
                print(f'{a:08x}', ' '.join(f'{v:08x}' for v in struct.unpack_from('<4I', ram, a)))
