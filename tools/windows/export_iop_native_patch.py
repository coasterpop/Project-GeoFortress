"""Write patches/sfexa-iop-native.patch from the PS2Recomp tree (recompiled IOP sound drivers).

The patch applies after ps2recomp-upstream-prs.patch and sfexa-runtime.patch. The base is rebuilt in a temporary
git worktree (pinned commit + those two patches); every listed file is diffed against it. The recompiled module
sources (ps2xIOP/src/native/generated) come from tools/iop_recomp at build time and are disc-derived: never in
the patch.
"""
import difflib
import pathlib
import subprocess
import tempfile

root = pathlib.Path(__file__).resolve().parents[2]
runtime = root.parent / 'PS2Recomp'
out = root / 'patches/sfexa-iop-native.patch'
COMMIT = 'eb8688b2fd191129f103a39543002c005b33409c'
BASE_PATCHES = ['ps2recomp-upstream-prs.patch', 'sfexa-runtime.patch']

FILES = [
    'ps2xIOP/CMakeLists.txt',
    'ps2xIOP/include/ps2x/iop/host_wait.h',
    'ps2xIOP/include/ps2x/iop/iop_host.h',
    'ps2xIOP/include/ps2x/iop/iop_subsystem.h',
    'ps2xIOP/include/ps2x/iop/iop_trace.h',
    'ps2xIOP/src/audio/host_mixer.cpp',
    'ps2xIOP/src/audio/host_mixer.h',
    'ps2xIOP/src/audio/native_libsd.cpp',
    'ps2xIOP/src/audio/native_libsd.h',
    'ps2xIOP/src/emulator/core/iop_kernel.cpp',
    'ps2xIOP/src/emulator/core/iop_kernel.h',
    'ps2xIOP/src/emulator/core/iop_memory.h',
    'ps2xIOP/src/emulator/imports/iop_vblank.cpp',
    'ps2xIOP/src/emulator/imports/iop_vblank.h',
    'ps2xIOP/src/emulator/iop_emulator.cpp',
    'ps2xIOP/src/emulator/iop_emulator.h',
    'ps2xIOP/src/emulator/services/iop_rpc.cpp',
    'ps2xIOP/src/host_wait.cpp',
    'ps2xIOP/src/iop_subsystem.cpp',
    'ps2xIOP/src/native/iop_native_bridge.inl',
    'ps2xIOP/src/native/iop_native_fiber.cpp',
    'ps2xIOP/src/native/iop_native_fiber.h',
    'ps2xIOP/src/native/iop_native_none.cpp',
    'ps2xIOP/src/native/iop_native_rt.h',
    'ps2xRuntime/include/runtime/ps2_audio.h',
    'ps2xRuntime/src/lib/Kernel/Stubs/SIF.cpp',
    'ps2xRuntime/src/lib/ps2_audio.cpp',
    'ps2xRuntime/src/lib/ps2_iop_host.cpp',
    'ps2xRuntime/src/lib/ps2_iop_host.h',
]


def text(path):
    return path.read_text(encoding='utf-8').replace('\r\n', '\n') if path.exists() else ''


def section(name, old, new):
    diff = ''.join(difflib.unified_diff(old.splitlines(keepends=True), new.splitlines(keepends=True),
                                        fromfile='a/' + name if old else '/dev/null', tofile='b/' + name))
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
        finally:
            subprocess.run(['git', '-C', str(runtime), 'worktree', 'remove', '--force', str(base)], check=True)
    patch = ''.join(parts)
    out.write_bytes(patch.encode('utf-8'))
    print('%s: %d files, %d bytes' % (out.name, sum(1 for p in parts if p), len(patch)))


if __name__ == '__main__':
    main()
