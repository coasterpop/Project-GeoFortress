"""GPT6: summarize measured FPS intervals without confusing host refresh with game FPS."""
import argparse
from pathlib import Path
import re
import statistics


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('logs', nargs='+', type=Path)
    parser.add_argument('--tail', type=int, default=0, help='last N FPS intervals, 0 = all')
    args = parser.parse_args()
    for path in args.logs:
        rows = []
        for line in path.read_text(errors='replace').splitlines():
            if '[run:fps]' not in line:
                continue
            values = {key: float(value) for key, value in
                      re.findall(r'\b(game5|vsync5|host|vif1ms|vu1ms)=([\d.]+)', line)}
            if 'game5' in values:
                rows.append(values)
        if args.tail:
            rows = rows[-args.tail:]
        print(f'{path.name}: {len(rows)} intervals (scene/loading/menu may differ)')
        for key in ('game5', 'vsync5', 'host', 'vif1ms', 'vu1ms'):
            values = sorted(row[key] for row in rows if key in row)
            if values:
                print(f'  {key}: min={values[0]:.3f} median={statistics.median(values):.3f}'
                      f' max={values[-1]:.3f}')
        print(f"  game5 below 29: {sum(row['game5'] < 29 for row in rows)}/{len(rows)}")
        print('  vu1ms measures MSCAL only; MSCNT cost is included in VIF opcode 17.')


if __name__ == '__main__':
    main()
