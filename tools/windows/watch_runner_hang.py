"""GPT6: request RAM/frame snapshots on a repeated allocator stall; never send input or stop a runner."""
from pathlib import Path
import argparse
import re
import shutil
import time

TICK = re.compile(r'\[run:tick\].*?pc=0x([0-9a-f]+).*?dma=(\d+) gif=(\d+)', re.I)


class StallTracker:
    def __init__(self):
        self.previous = None
        self.repeats = 0
        self.triggered = False

    def feed(self, line):
        match = TICK.search(line)
        if not match:
            return False
        state = tuple(int(v, 16 if i == 0 else 10) for i, v in enumerate(match.groups()))
        # 1A1440 is the observed forward allocator search loop. Restrict detection
        # to this PC: ordinary idle menus legitimately repeat other PCs/counters.
        self.repeats = self.repeats + 1 if state == self.previous else 1
        self.previous = state
        if state[0] == 0x1A1440 and self.repeats >= 3 and not self.triggered:
            self.triggered = True
            return True
        return False


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('log', type=Path)
    parser.add_argument('control', type=Path)
    parser.add_argument('output', type=Path)
    args = parser.parse_args()
    tracker = StallTracker()
    offset = 0
    pending = None
    saved = set()
    baseline = {}
    while True:
        if args.log.exists():
            with args.log.open('r', errors='replace') as stream:
                stream.seek(offset)
                lines = stream.readlines()
                offset = stream.tell()
            for line in lines:
                if tracker.feed(line):
                    pending = time.monotonic()
                    for name in ('ram.bin', 'shot.png'):
                        path = args.control / name
                        baseline[name] = path.stat().st_mtime_ns if path.exists() else None
                    (args.control / 'ram.req').touch()
                    (args.control / 'shot.req').touch()
                    print('[GPT6:hang] allocator PC/counters repeated; snapshots requested', flush=True)
                if '[run] exiting loop' in line:
                    return
        if pending is not None:
            for name in ('ram.bin', 'shot.png'):
                path = args.control / name
                if name in saved or not path.exists():
                    continue
                stat = path.stat()
                if stat.st_mtime_ns == baseline[name] or (name == 'ram.bin' and stat.st_size != 33554432):
                    continue
                # Requests run on the presenting thread; allow its file close to finish.
                if time.time() - stat.st_mtime < 1:
                    continue
                destination = args.output.with_name(args.output.name + '_' + name)
                shutil.copyfile(path, destination)
                saved.add(name)
                print(f'[GPT6:hang] saved {destination}', flush=True)
            if len(saved) == 2 or time.monotonic() - pending > 30:
                if len(saved) != 2:
                    print('[GPT6:hang] snapshot request incomplete; runner not stopped', flush=True)
                return
        time.sleep(0.5)


if __name__ == '__main__':
    main()
