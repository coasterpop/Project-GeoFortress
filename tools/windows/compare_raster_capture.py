"""GPT6: compare actual live VRAM with replayed raster pixels from the SAME GIF.

Validates CT32/CT24 at an explicit FRAME target. It does not compare different
game scenes or treat an untouched front buffer as evidence about new draws.
"""
import argparse
import json
from pathlib import Path
import struct

import numpy as np
from PIL import Image


def decode(freeze, frame, width=512, height=416):
    data = freeze.read_bytes()
    magic, header = struct.unpack_from('<II', data)
    if magic != 0xffffffff or struct.unpack_from('<I', data, 8)[0] != 9:
        raise ValueError('Expected modern GS freeze version9')
    size = struct.unpack_from('<I', data, 12)[0]
    start = 8 + header
    if len(data) != start + size + 8192:
        raise ValueError('Incomplete GS freeze')
    base, bw, psm = frame & 511, (frame >> 16) & 63, (frame >> 24) & 63
    if psm not in (0, 1) or not bw:
        raise ValueError('Only CT32/CT24 FRAME supported')
    vram = np.frombuffer(data[start + size - 4194304 - 84:start + size - 84], np.uint8)
    blocks = np.array([[0,1,4,5,16,17,20,21], [2,3,6,7,18,19,22,23],
                       [8,9,12,13,24,25,28,29], [10,11,14,15,26,27,30,31]])
    y, x = np.indices((height, width))
    column = ((y & 7) // 2) * 16 + (y & 1) * 2 + ((x & 7) // 2) * 4 + (x & 1)
    address = (base * 8192 + ((y // 32) * bw + x // 64) * 8192
               + blocks[(y % 32) // 8, (x % 64) // 8] * 256 + column * 4)
    return vram[(address[:, :, None] + np.arange(3)) % 4194304]


def compare(freeze, reference, output, frame, raw=False):
    actual = decode(freeze, frame)
    if raw:
        data = reference.read_bytes()
        if len(data) != 512 * 448 * 4:
            raise ValueError('Expected 512x448 replay RGBA')
        other = np.frombuffer(data, np.uint8).reshape(448, 512, 4)[:, :, :3]
    else:
        other = np.array(Image.open(reference).convert('RGB'))
    if other.shape == (448, 512, 3):
        other = other[16:432]
    if other.shape != actual.shape:
        raise ValueError('Reference must be native512x416 or512x448 with16px timing border')
    delta = np.abs(actual.astype(np.int16) - other.astype(np.int16))
    report = {'actual': str(freeze), 'reference': str(reference), 'frame': hex(frame),
              'size': [512, 416], 'different_pixels': int(np.any(delta, axis=2).sum()),
              'mean_absolute_rgb': float(delta.mean()), 'maximum_channel_difference': int(delta.max()),
              'pixels_over_16': int(np.any(delta > 16, axis=2).sum()),
              'scope': 'This captured command stream and explicit draw target only.'}
    output.write_text(json.dumps(report, indent=2))
    Image.fromarray(actual).save(output.with_suffix('.actual.png'))
    Image.fromarray(np.minimum(delta * 8, 255).astype(np.uint8)).save(output.with_suffix('.difference.png'))
    return report


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('freeze', type=Path)
    parser.add_argument('reference', type=Path)
    parser.add_argument('output', type=Path)
    parser.add_argument('--frame', type=lambda x: int(x, 0), required=True)
    parser.add_argument('--raw', action='store_true')
    args = parser.parse_args()
    print(json.dumps(compare(args.freeze, args.reference, args.output, args.frame, args.raw), indent=2))
