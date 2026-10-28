"""GPT6: inspect saved native rows without modifying the runner or game state."""
import argparse
import json
from pathlib import Path

import numpy as np


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('capture', type=Path)
    args = parser.parse_args()
    metadata = json.loads((args.capture / 'scanout.json').read_text())
    w, h = metadata['width'], metadata['height']
    rgb = np.frombuffer((args.capture / 'scanout.rgba').read_bytes(), np.uint8).reshape(h, w, 4)[:, :, :3]
    # A doubled half-height field produces identical neighboring row pairs.
    equal = np.all(rgb[1:] == rgb[:-1], axis=(1, 2))
    report = {'size': [w, h], 'identical_adjacent_rows': np.flatnonzero(equal).tolist(),
              'unique_rgb_rows': len({row.tobytes() for row in rgb}),
              'pair_equal_fraction_phase0': float(equal[::2].mean()),
              'pair_equal_fraction_phase1': float(equal[1::2].mean())}
    dispfb = int(metadata['dispfb2'], 16)
    psm = (dispfb >> 15) & 31
    if psm in (0, 1):
        vram = np.frombuffer((args.capture / 'vram.bin').read_bytes(), np.uint8)
        yy, xx = np.indices((h, w))
        xx += (dispfb >> 32) & 2047
        yy += (dispfb >> 43) & 2047
        blocks = np.array([[0,1,4,5,16,17,20,21], [2,3,6,7,18,19,22,23],
                           [8,9,12,13,24,25,28,29], [10,11,14,15,26,27,30,31]])
        column = ((yy & 7) // 2) * 16 + (yy & 1) * 2 + ((xx & 7) // 2) * 4 + (xx & 1)
        address = ((dispfb & 511) * 8192
                   + ((yy // 32) * ((dispfb >> 9) & 63) + xx // 64) * 8192
                   + blocks[(yy % 32) // 8, (xx % 64) // 8] * 256 + column * 4) % 4194304
        decoded = vram[address[:, :, None] + np.arange(3)]
        same = np.all(decoded == rgb, axis=2)
        report['vram_rgb_exact_fraction'] = float(same.mean())
        report['vram_exact_rows'] = int(np.all(same, axis=1).sum())
        report['capture_caveat'] = 'VRAM and scanout may represent different frame times; mismatch alone is not a rendering error.'
    output = args.capture / 'row_audit_gpt6.json'
    output.write_text(json.dumps(report, indent=2))
    print(json.dumps(report))


if __name__ == '__main__':
    main()
