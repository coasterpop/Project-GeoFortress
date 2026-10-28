"""GPT6: compare a replay of the same GS dump with its embedded PCSX2 image.

Measure stable text and panels separately from animated scene/wheel content.
Keep native raster size explicit; this tool never changes runtime settings.
"""
import argparse
import json
from pathlib import Path

import numpy as np
from PIL import Image


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--reference', type=Path, default=Path('generated/pcsx2_menu_embedded_gpt6.png'))
    parser.add_argument('--replay', type=Path, default=Path('generated/replay_native_gpt6_3_512x448.rgba'))
    parser.add_argument('--output', type=Path, default=Path('generated/same_dump_pixels_gpt6.json'))
    args = parser.parse_args()
    reference = Image.open(args.reference).convert('RGB')
    source = Image.frombytes('RGBA', (512, 448), args.replay.read_bytes()).convert('RGB')
    # The dump parser keeps16 timing-border lines above and below416 active lines.
    source = source.crop((0, 16, 512, 432))
    regions = {'level_label': (35,365,220,410), 'panel_left': (27,357,306,417),
               'panel_right_labels': (350,365,470,410), 'help_text': (28,441,250,469)}
    result = {'reference_size': reference.size, 'source_size': source.size, 'regions': {}}
    ref = np.asarray(reference).astype(np.int16)
    for name, bounds in regions.items():
        x0,y0,x1,y1 = bounds
        result['regions'][name] = {}
        for mode, method in [('point',Image.Resampling.NEAREST),('linear',Image.Resampling.BILINEAR)]:
            rendered = np.asarray(source.resize(reference.size, method)).astype(np.int16)
            error = np.abs(rendered[y0:y1,x0:x1] - ref[y0:y1,x0:x1])
            # Row-wise residuals help distinguish a wrong vertical field phase
            # from general scale/filter differences. Absolute values are8-bit RGB.
            result['regions'][name][mode] = {'mean_abs_rgb': float(error.mean()),
                'p95_abs_rgb': float(np.percentile(error,95)),
                'mean_abs_rgb_per_row': error.mean(axis=(1,2)).tolist()}
    args.output.write_text(json.dumps(result,indent=2))
    print(json.dumps({name:{mode:round(values['mean_abs_rgb'],4) for mode,values in modes.items()}
                      for name,modes in result['regions'].items()}))


if __name__ == '__main__':
    main()
