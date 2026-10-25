"""GPT6: inspect allocator links in a saved EE RAM image (read-only)."""
import argparse
import json
import struct
from pathlib import Path


def audit(path):
    ram = path.read_bytes()
    if len(ram) != 32 * 1024 * 1024:
        raise ValueError('Expected a complete 32 MiB EE RAM snapshot')
    descriptor = struct.unpack_from('<5I', ram, 0x493640)
    base, size, head, tail, alignment = descriptor
    markers = []
    pos = 0
    while True:
        pos = ram.find(b'CBUF', pos)
        if pos < 0:
            break
        markers.append(pos)
        pos += 4
    anomalies = []
    valid_alignment = alignment if alignment and alignment & (alignment - 1) == 0 else 16
    for pos in markers:
        if pos % valid_alignment:
            fields = struct.unpack_from('<4I', ram, pos)
            anomalies.append({'address': hex(pos), 'fields': [hex(v) for v in fields]})
    # Walk from the stored base too: a damaged head can orphan a still intact list.
    block, seen, free = base, set(), []
    chain_error = None
    while block:
        if block in seen or block % valid_alignment or not base <= block <= base + size - 16:
            chain_error = hex(block)
            break
        seen.add(block)
        tag, count, previous, following = struct.unpack_from('<4I', ram, block)
        if not tag:
            free.append(count)
        block = following
    return {
        'snapshot': str(path),
        'descriptor': hex(0x493640),
        'base_size_head_tail_alignment': [hex(v) for v in descriptor],
        'head_in_region': base <= head < base + size,
        'tail_in_region': base <= tail < base + size,
        'CBUF_count': len(markers),
        'unaligned_CBUF': anomalies,
        'base_chain_blocks': len(seen),
        'base_chain_error': chain_error,
        'base_chain_free_bytes': sum(free),
        'base_chain_largest_free': max(free, default=0),
    }


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('snapshots', nargs='+', type=Path)
    args = parser.parse_args()
    print(json.dumps([audit(path) for path in args.snapshots], indent=2))
