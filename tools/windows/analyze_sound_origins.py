"""GPT6: group request creation sites for a captured SNDF ID; no causal verdict."""
import argparse
from collections import Counter
import csv
import json
from pathlib import Path


parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('trace', type=Path)
parser.add_argument('--sound-id', type=lambda x: int(x, 0), default=0xa9)
args = parser.parse_args()
rows = list(csv.DictReader(args.trace.open(), delimiter='\t'))
allocations = [r for r in rows if r['entry'] == '001b1280' and int(r['a1'], 16) == args.sound_id]
origins = Counter((r.get('outer_ra', ''), r['a0'], r['caller_ra']) for r in allocations)
requests = [r for r in rows if r['entry'] == '002634c0']
print(json.dumps({
    'sound_id': hex(args.sound_id),
    'allocations': len(allocations),
    'creation_sites': [dict(outer_ra=k[0], group=k[1], allocator_caller=k[2], count=v) for k, v in origins.most_common()],
    'recent_requests': requests[-5:],
}, indent=2))
