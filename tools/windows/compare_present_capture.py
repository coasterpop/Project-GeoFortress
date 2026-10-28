"""GPT6: compare a synchronized texture/window pair against its actual rectangles.

No resizing, registration, sharpening, or image filtering is performed. The
prediction follows the current unforced GL_NEAREST presentation sampler.
"""
import argparse
import json
from pathlib import Path

import numpy as np
from PIL import Image


def compare(folder):
    meta = json.loads((folder / 'present.json').read_text())
    source = np.array(Image.open(folder / 'present_source.png').convert('RGB'))
    window = np.array(Image.open(folder / 'present_window.png').convert('RGB'))
    if list(source.shape[1::-1]) != meta['texture'] or list(window.shape[1::-1]) != meta['window']:
        raise ValueError('Capture dimensions do not match metadata')
    sx, sy, sw, sh = meta['source']
    dx, dy, dw, dh = meta['destination']
    if min(sw, sh, dw, dh) <= 0:
        raise ValueError('Only positive capture rectangles supported')
    # Pixel centers, rather than an image-library resize convention.
    xs = np.arange(window.shape[1]) + .5
    ys = np.arange(window.shape[0]) + .5
    ix = np.flatnonzero((xs >= dx) & (xs < dx + dw))
    iy = np.flatnonzero((ys >= dy) & (ys < dy + dh))
    tx = np.floor(sx + (xs[ix] - dx) * sw / dw).astype(int)
    ty = np.floor(sy + (ys[iy] - dy) * sh / dh).astype(int)
    tx = np.clip(tx, 0, source.shape[1] - 1)
    ty = np.clip(ty, 0, source.shape[0] - 1)
    predicted = source[ty[:, None], tx[None, :]]
    actual = window[iy[:, None], ix[None, :]]
    delta = np.abs(predicted.astype(np.int16) - actual.astype(np.int16))
    changed = np.any(delta > 0, axis=2)
    report = {'stage': 'uploaded texture -> same-draw window',
              'sampler_hypothesis': 'GL_NEAREST, opaque RGB',
              'source_rows_observed': int(len(np.unique(ty))),
              'source_columns_observed': int(len(np.unique(tx))),
              'compared_pixels': int(changed.size),
              'different_pixels': int(changed.sum()),
              'mean_absolute_rgb': float(delta.mean()),
              'maximum_channel_difference': int(delta.max()),
              'pixels_over_2': int(np.any(delta > 2, axis=2).sum()),
              'scope': 'Proves this presentation only; does not validate rasterization or guest commands.'}
    (folder / 'present_comparison.json').write_text(json.dumps(report, indent=2))
    Image.fromarray(np.minimum(delta * 8, 255).astype(np.uint8)).save(folder / 'present_difference.png')
    return report


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('folder', type=Path)
    print(json.dumps(compare(parser.parse_args().folder), indent=2))
