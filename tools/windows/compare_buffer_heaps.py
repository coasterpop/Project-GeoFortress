"""GPT6: compare resource blocks and image ownership in two saved EE snapshots."""
import argparse
from collections import Counter
import json
from pathlib import Path
import struct


def inspect(path):
    ram = path.read_bytes()
    if len(ram) != 32 * 1024 * 1024:
        raise ValueError('Expected 32 MiB RAM')
    u32 = lambda address: struct.unpack_from('<I', ram, address)[0]
    base, size = u32(0x493640), u32(0x493644)
    blocks = {}
    address = base
    last = 0
    while address:
        if address in blocks or address % 64 or not base <= address <= base + size - 64:
            raise ValueError(f'Invalid base chain at {address:08x}')
        tag, length, previous, following = struct.unpack_from('<4I', ram, address)
        if previous != last or length % 64 or address + length + 64 > base + size:
            raise ValueError(f'Invalid block geometry at {address:08x}')
        if following and following != address + length + 64:
            raise ValueError(f'Non-contiguous block at {address:08x}')
        blocks[address] = (tag, length)
        last = address
        address = following
    table, count = u32(0x493680), u32(0x493684)
    if count > 65536 or table + count * 48 > len(ram):
        raise ValueError('Invalid image table')
    images = []
    for index in range(count):
        address = table + index * 48
        refs = struct.unpack_from('<h', ram, address + 34)[0]
        if refs:
            payload, owner = u32(address + 24), u32(address + 28)
            images.append(dict(entry=hex(address), payload=hex(payload), owner=hex(owner),
                               refs=refs, block=blocks.get(payload - 64),
                               identity=ram[address:address + 16].hex(),
                               owner_label=ram[owner + 12:owner + 16].decode('ascii', errors='replace')
                               if owner <= len(ram) - 16 else None,
                               format=ram[address + 16], dimensions=ram[address + 18]))
    return blocks, images


def compare(before, after):
    old, images = inspect(before)
    new, later_images = inspect(after)
    freed = []
    retained = []
    for address, (tag, size) in old.items():
        if not tag:
            continue
        container = next(((start, data) for start, data in new.items()
                          if start <= address < start + data[1] + 64), None)
        target = freed if container and container[1][0] == 0 else retained
        target.append((address, tag, size))
    def totals(rows):
        result = Counter()
        for address, tag, size in rows:
            result[struct.pack('<I', tag).decode('ascii', errors='replace')] += size
        return dict(result)
    def owner_bytes(items):
        result = Counter()
        for item in items:
            if item['block'] and item['block'][0] == 0x46554249:
                result[item['owner']] += item['block'][1]
        return dict(result)
    identities = Counter((item['owner'], item['identity']) for item in images)
    return dict(before=str(before), after=str(after), freed_payload=totals(freed),
                retained_or_reused_payload=totals(retained),
                active_images_before=len(images), active_images_after=len(later_images),
                owner_counts_before=dict(Counter(item['owner'] for item in images)),
                owner_counts_after=dict(Counter(item['owner'] for item in later_images)),
                image_bytes_before=owner_bytes(images), image_bytes_after=owner_bytes(later_images),
                duplicate_active_identities=[dict(owner=owner, identity=identity, count=count)
                                             for (owner, identity), count in identities.items() if count > 1],
                images_before=images, images_after=later_images)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('before', type=Path)
    parser.add_argument('after', type=Path)
    parser.add_argument('--output', type=Path)
    args = parser.parse_args()
    result = compare(args.before, args.after)
    if args.output:
        args.output.write_text(json.dumps(result, indent=2) + '\n', encoding='utf-8')
    print(json.dumps({key: value for key, value in result.items()
                      if not key.startswith('images_')}, indent=2))
