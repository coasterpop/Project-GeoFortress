"""Precompile exact-image combinations of observed SLUS_215.67 VU overlays.

Candidates contain only bytes from captured images. They stay under generated/;
the runtime still requires its exact full-image FNV hash, with no fuzzy matching.
"""
from itertools import product
from pathlib import Path
import json
import sys

from vu1_coverage_report import update_report

ROOT = Path(__file__).resolve().parents[2]
# Observed USA microcode variation boundaries, all aligned to instruction pairs.
RANGES = ((0x4E0, 0x628), (0x628, 0x6B0))
MAX_COMBINATIONS = 8192


def image_hash(data):
    value = 1469598103934665603
    for byte in data:
        value = ((value ^ byte) * 1099511628211) & 0xFFFFFFFFFFFFFFFF
    return f'{value:016x}'


def main():
    source = ROOT / 'game/vu1'
    output = ROOT / 'generated/vu1_overlay_candidates'
    output.mkdir(exist_ok=True)
    images = {}
    for path in sorted(source.glob('vu1_*.bin')):
        data = path.read_bytes()
        if len(data) != 16384 or path.stem != 'vu1_' + image_hash(data):
            raise ValueError(f'invalid image/hash: {path}')
        images[image_hash(data)] = data
    if not images:
        raise ValueError('no captured VU images')
    variants = [sorted({data[a:b] for data in images.values()}) for a, b in RANGES]
    bases = {}
    for data in images.values():
        key = data[:RANGES[0][0]] + data[RANGES[-1][1]:]
        bases.setdefault(key, data)
    count = len(bases)
    for choices in variants:
        count *= len(choices)
    hashes = set(images)
    generated = set()
    # Preserve existing coverage when a new capture makes the cross product too large.
    # Exact captures must still make it into the runner.
    expansion_deferred = count > MAX_COMBINATIONS
    if expansion_deferred:
        print(f'VU1 overlay expansion deferred: {count} combinations exceed {MAX_COMBINATIONS}; retaining existing candidates')
        for path in output.glob('vu1_*.bin'):
            data = path.read_bytes()
            digest = image_hash(data)
            if len(data) != 16384 or path.stem != 'vu1_' + digest:
                raise ValueError(f'invalid candidate image/hash: {path}')
            if digest not in images:
                hashes.add(digest)
                generated.add(path.name)

    overlays = () if expansion_deferred else product(bases.values(), product(*variants))
    for base, patches in overlays:
        candidate = bytearray(base)
        for (a, b), patch in zip(RANGES, patches):
            candidate[a:b] = patch
        digest = image_hash(candidate)
        hashes.add(digest)
        if digest in images:
            continue
        path = output / f'vu1_{digest}.bin'
        if not path.exists() or path.read_bytes() != candidate:
            path.write_bytes(candidate)
        generated.add(path.name)
    # Remove only stale files produced by this tool, inside its dedicated output.
    for path in output.glob('vu1_*.bin'):
        if path.name not in generated:
            path.unlink()
    report = dict(captured=len(images), bases=len(bases), variants=list(map(len, variants)),
                  candidate_only=len(generated), total=len(hashes), ranges=RANGES,
                  possible_combinations=count, expansion_deferred=expansion_deferred)
    (output / 'manifest.json').write_text(json.dumps(report, indent=2) + '\n')
    print(json.dumps(report))
    update_report()


if __name__ == '__main__':
    main()
