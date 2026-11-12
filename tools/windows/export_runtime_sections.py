"""Refresh sections of patches/sfexa-runtime.patch from the PS2Recomp tree.

sfexa-runtime.patch is mostly written by hand; this rewrites the sections of the files named on the command line.
For each file, the tree text with the later patches' hunks reversed (sfexa-native-ee, sfexa-host-menu,
sfexa-iop-native, sfexa-gs-workload, in that order) is diffed against the pinned commit + the PR set. Export the
later patches first; then re-export sfexa-native-ee.patch, whose base includes this one.

    python tools/windows/export_runtime_sections.py ps2xRuntime/src/lib/gs/gs_frontend.cpp ...
"""
import difflib
import pathlib
import re
import subprocess
import sys
import tempfile

root = pathlib.Path(__file__).resolve().parents[2]
runtime = root.parent / 'PS2Recomp'
patches = root / 'patches'
out = patches / 'sfexa-runtime.patch'
COMMIT = 'eb8688b2fd191129f103a39543002c005b33409c'
LATER = ['sfexa-native-ee.patch', 'sfexa-host-menu.patch', 'sfexa-iop-native.patch', 'sfexa-gs-workload.patch']


def text(path):
    return path.read_text(encoding='utf-8').replace('\r\n', '\n') if path.exists() else ''


def section(name, old, new):
    diff = ''.join(difflib.unified_diff(old.splitlines(keepends=True), new.splitlines(keepends=True),
                                        fromfile='a/' + name, tofile='b/' + name))
    return 'diff --git a/' + name + ' b/' + name + '\n' + diff if diff else ''


def split_sections(patch):
    # [(name or None, text)], one entry per "diff --git" section, in order.
    parts = re.split(r'(?m)^(?=diff --git a/)', patch)
    result = []
    for part in parts:
        m = re.match(r'diff --git a/(\S+) b/', part)
        result.append((m.group(1) if m else None, part))
    return result


def main(files):
    with tempfile.TemporaryDirectory() as tmp:
        tmp = pathlib.Path(tmp)
        base = tmp / 'base'
        subprocess.run(['git', '-C', str(runtime), 'worktree', 'add', '-q', '--detach', str(base), COMMIT], check=True)
        try:
            subprocess.run(['git', '-C', str(base), 'apply', '--whitespace=nowarn',
                            str(patches / 'ps2recomp-upstream-prs.patch')], check=True)
            work = tmp / 'work'
            for f in files:
                (work / f).parent.mkdir(parents=True, exist_ok=True)
                (work / f).write_text(text(runtime / f), encoding='utf-8', newline='\n')
            subprocess.run(['git', 'init', '-q', str(work)], check=True)
            for p in LATER:
                args = ['git', '-C', str(work), 'apply', '--reverse', '--whitespace=nowarn']
                args += ['--include=' + f for f in files]
                subprocess.run(args + [str(patches / p)], check=True)
            new = {f: section(f, text(base / f), text(work / f)) for f in files}
        finally:
            subprocess.run(['git', '-C', str(runtime), 'worktree', 'remove', '--force', str(base)], check=True)

    sections = split_sections(text(out))
    seen = set()
    rebuilt = []
    for name, part in sections:
        if name in new:
            seen.add(name)
            rebuilt.append(new[name])
        else:
            rebuilt.append(part)
    missing = [f for f in files if f not in seen]
    assert not missing, ('files without a section in sfexa-runtime.patch', missing)
    out.write_text(''.join(rebuilt), encoding='utf-8', newline='\n')
    print('rewrote %d sections of %s' % (len(files), out.name))


if __name__ == '__main__':
    main(sys.argv[1:])
