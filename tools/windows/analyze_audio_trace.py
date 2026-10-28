"""GPT6: summarize SPU2 key-on identities and host starvation without guessing causality."""
import argparse
from collections import Counter
import json
from pathlib import Path
import re


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("logs", nargs="+", type=Path)
    parser.add_argument("--pcm", type=Path)
    args = parser.parse_args()
    keys = Counter()
    intervals = []
    for path in args.logs:
        for line in path.read_text(errors="replace").splitlines():
            match = re.search(r"\[spu2:kon\] core(\d+) v(\d+) ssa=([0-9a-f]+) pitch=([0-9a-f]+)", line)
            if match:
                core, voice, ssa, pitch = match.groups()
                keys[(int(core), ssa, pitch)] += 1
            match = re.search(r"\[audio\] in=([\d.]+)/s out=([\d.]+)/s peak=(\d+) underruns=(\d+) dropped=(\d+) queued=(\d+)", line)
            if match:
                intervals.append(dict(zip(("in_per_s", "out_per_s", "peak", "underruns", "dropped", "queued"), map(float, match.groups()))))
    count = sum(keys.values())
    report = {
        "key_on_count": count,
        "key_on_trace_may_be_capped": count >= 200,
        "samples": [dict(core=k[0], ssa_halfword=k[1], pitch=k[2], count=v) for k, v in keys.most_common()],
        "host_audio_intervals": len(intervals),
        "intervals_with_underruns": sum(x["underruns"] > 0 for x in intervals),
        "intervals_with_drops": sum(x["dropped"] > 0 for x in intervals),
        "last_host_interval": intervals[-1] if intervals else None,
        "interpretation": "Key-ons identify sample starts, not game sound IDs. Drops/underruns do not prove the source of the unwanted sound.",
    }
    if args.pcm:
        size = args.pcm.stat().st_size
        report["spu_pcm"] = dict(bytes=size, seconds=size / (48000 * 4), format="s16le stereo 48000Hz, before host drops/mute")
    print(json.dumps(report, indent=2))


if __name__ == "__main__":
    main()
