"""Mark each known VU1 image by whether a playthrough has observed its full hash."""
import csv
from pathlib import Path
import re
from tempfile import NamedTemporaryFile


ROOT = Path(__file__).resolve().parents[2]
REPORT = ROOT / 'generated/vu1_coverage.csv'
IMAGE = re.compile(r'vu1_([0-9a-f]{16})\.bin')
OBSERVATION = re.compile(
    rb'\[run:vu1\] (?:image \d+ |no compiled program for image )([0-9a-f]{1,16})\b',
    re.IGNORECASE,
)


def image_hashes(directory):
    return {match.group(1) for path in directory.glob('vu1_*.bin')
            if (match := IMAGE.fullmatch(path.name))}


def update_report():
    captured = image_hashes(ROOT / 'game/vu1')
    candidates = image_hashes(ROOT / 'generated/vu1_overlay_candidates')
    observed = set(captured)
    if REPORT.exists():
        with REPORT.open(encoding='utf-8', newline='') as stream:
            observed.update(row['hash'] for row in csv.DictReader(stream) if row['encountered'] == 'yes')
    for path in ROOT.parent.glob('run_*.*'):
        if path.suffix not in ('.log', '.err') or '.gpu.' in path.name:
            continue
        try:
            with path.open('rb') as log:
                for line in log:
                    observed.update(match.group(1).decode().lower().zfill(16)
                                    for match in OBSERVATION.finditer(line))
        except FileNotFoundError:
            continue

    # Keep observations from earlier runs even if an old log is removed.
    known = captured | candidates | observed
    REPORT.parent.mkdir(exist_ok=True)
    with NamedTemporaryFile('w', encoding='utf-8', newline='', dir=REPORT.parent,
                            prefix='vu1_coverage_', suffix='.tmp', delete=False) as stream:
        pending = Path(stream.name)
        writer = csv.writer(stream)
        writer.writerow(('hash', 'encountered'))
        writer.writerows((code, 'yes' if code in observed else 'no') for code in sorted(known))
    try:
        pending.replace(REPORT)
    finally:
        pending.unlink(missing_ok=True)
    print(f'VU1 coverage: {len(observed)} encountered, {len(known - observed)} not yet encountered',
          flush=True)


if __name__ == '__main__':
    update_report()
