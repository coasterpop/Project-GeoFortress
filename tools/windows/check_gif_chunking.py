"""GPT6: the same GS bytes must render identically across DMA chunk boundaries."""
import argparse
import json
import os
from pathlib import Path
import struct
import subprocess

ROOT = Path(__file__).resolve().parents[2]


def split_dump(source, destination, chunk_bytes):
    data = source.read_bytes()
    header_size = struct.unpack_from('<I', data, 4)[0]
    state_size = struct.unpack_from('<I', data, 12)[0]
    position = 8 + header_size + state_size + 8192
    output = bytearray(data[:position])
    count = 0
    while position < len(data):
        event = data[position]
        position += 1
        if event == 0:
            path, size = struct.unpack_from('<BI', data, position)
            position += 5
            payload = data[position:position+size]
            if size % 16 or len(payload) != size:
                raise ValueError('Unaligned or incomplete GIF transfer')
            position += size
            for start in range(0, size, chunk_bytes):
                part = payload[start:start+chunk_bytes]
                output += struct.pack('<BBI', 0, path, len(part)) + part
                count += 1
        elif event in (1, 2, 3):
            size = {1: 1, 2: 4, 3: 8192}[event]
            output.append(event)
            output += data[position:position+size]
            position += size
        else:
            raise ValueError(f'Unknown event {event}')
    destination.write_bytes(output)
    return count


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--chunk-bytes',type=int,default=64)
    args = parser.parse_args()
    if args.chunk_bytes <= 0 or args.chunk_bytes % 16:
        parser.error('chunk size must be a positive multiple of16')
    work = ROOT / 'generated'
    dump = work / 'pcsx2_menu_reference_gpt6.gs'
    split = work / 'pcsx2_menu_chunks_gpt6.gs'
    transfers = split_dump(dump, split, args.chunk_bytes)
    prefix = work / 'replay_chunks_gpt6'
    report = {'chunk_bytes': args.chunk_bytes, 'transfers': transfers}
    with (work / 'replay_chunks_gpt6.log').open('w') as log:
        try:
            result = subprocess.run([str(work/'gs_detail_replay/gs_detail_replay.exe'),
                str(split), str(prefix), '1', '0'], stdout=log, stderr=log, timeout=20,
                env={**os.environ,'PS2X_FORCE_POINT':'0'})
            report['returncode'] = result.returncode
            if result.returncode == 0:
                report['frames_identical'] = [
                    (work/f'replay_native_gpt6_{i}_512x448.rgba').read_bytes() ==
                    Path(str(prefix)+f'_{i}_512x448.rgba').read_bytes() for i in range(4)]
        except subprocess.TimeoutExpired:
            report['timed_out_seconds'] = 20
    (work/'gif_chunking_check_gpt6.json').write_text(json.dumps(report,indent=2))
    (work/f'gif_chunking_check_{args.chunk_bytes}_gpt6.json').write_text(json.dumps(report,indent=2))
    print(json.dumps(report))
    if report.get('frames_identical') != [True]*4:
        raise SystemExit(1)


if __name__ == '__main__':
    main()
