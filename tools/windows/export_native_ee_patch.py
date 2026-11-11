"""Write patches/sfexa-native-ee.patch from the PS2Recomp tree (native EE threads, notes/native_ee.md).

The patch applies last, after ps2recomp-upstream-prs, sfexa-runtime, sfexa-gs-workload, sfexa-iop-native and
sfexa-host-menu. The base is rebuilt in a temporary git worktree (pinned commit + those patches); every listed
file is diffed against it. Export the other patches first when their files changed, or this one absorbs it.
"""
import difflib
import pathlib
import subprocess
import tempfile

root = pathlib.Path(__file__).resolve().parents[2]
runtime = root.parent / 'PS2Recomp'
out = root / 'patches/sfexa-native-ee.patch'
COMMIT = 'eb8688b2fd191129f103a39543002c005b33409c'
BASE_PATCHES = ['ps2recomp-upstream-prs.patch', 'sfexa-runtime.patch', 'sfexa-gs-workload.patch',
                'sfexa-iop-native.patch', 'sfexa-host-menu.patch']

FILES = [
    # Direct calls in generated code (PS2Runtime::callGuest): emitter, its include path, the inline call.
    'ps2xRecomp/CMakeLists.txt',
    'ps2xRecomp/src/lib/control_flow_emitter.cpp',
    'ps2xRuntime/include/ps2_runtime.h',
    'ps2xRuntime/CMakeLists.txt',
    'ps2xRuntime/include/runtime/ee_scheduler.h',
    'ps2xRuntime/src/lib/Kernel/EeScheduler.cpp',
    'ps2xRuntime/src/lib/Kernel/Syscalls/Interrupt.cpp',
    'ps2xRuntime/src/lib/Kernel/Syscalls/RPC.cpp',
    'ps2xRuntime/src/lib/Kernel/Syscalls/System.cpp',
    'ps2xRuntime/src/lib/Kernel/Syscalls/Thread.cpp',
    'ps2xRuntime/src/lib/ps2_runtime.cpp',
    'ps2xRuntime/src/lib/ps2_savestate.cpp',
]

# The VIF1 per-op profiler counters were renamed in the tree only (ps2_runtime.cpp and ps2_memory.cpp together).
SKIP_HUNKS = ['g_sfexaVif1Op']


def text(path):
    return path.read_text(encoding='utf-8').replace('\r\n', '\n') if path.exists() else ''


def section(name, old, new):
    diff = ''.join(difflib.unified_diff(old.splitlines(keepends=True), new.splitlines(keepends=True),
                                        fromfile='a/' + name if old else '/dev/null', tofile='b/' + name))
    # Hunks that are older drift between the working tree and the earlier patches, not this work.
    lines = diff.splitlines(keepends=True)
    kept, hunk = lines[:2], []
    for line in lines[2:] + ['@@ end']:
        if line.startswith('@@') and hunk:
            if not any(mark in row for row in hunk for mark in SKIP_HUNKS):
                kept += hunk
            hunk = []
        hunk.append(line)
    diff = ''.join(kept) if len(kept) > 2 else ''
    if not diff:
        return ''
    head = 'diff --git a/' + name + ' b/' + name + '\n'
    if not old:
        head += 'new file mode 100644\n'
    return head + diff


def main():
    with tempfile.TemporaryDirectory() as tmp:
        base = pathlib.Path(tmp) / 'base'
        subprocess.run(['git', '-C', str(runtime), 'worktree', 'add', '-q', '--detach', str(base), COMMIT], check=True)
        try:
            for p in BASE_PATCHES:
                subprocess.run(['git', '-C', str(base), 'apply', '--whitespace=nowarn', str(root / 'patches' / p)],
                               check=True)
            parts = [section(f, text(base / f), text(runtime / f)) for f in FILES]
            out.write_bytes(''.join(parts).encode('utf-8'))
            subprocess.run(['git', '-C', str(base), 'apply', '--check', '--whitespace=nowarn', str(out)], check=True)
        finally:
            subprocess.run(['git', '-C', str(runtime), 'worktree', 'remove', '--force', str(base)], check=True)
    patch = ''.join(parts)
    out.write_bytes(patch.encode('utf-8'))
    print('%s: %d files, %d bytes' % (out.name, sum(1 for p in parts if p), len(patch)))


if __name__ == '__main__':
    main()
