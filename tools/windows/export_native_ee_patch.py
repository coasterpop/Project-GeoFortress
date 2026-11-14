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
    # 2026-11-14 one Vulkan output path (notes/vk_output.md): SDL3 window, the GS frame straight to the swapchain on
    # the shared device, ImGui on Vulkan. OpenGL, interop, rlImGui and the host pacer are gone (deleted here), and
    # the stutter work of the same day (frame handoff gsn::OutputFrame, hitch counters, display timing) rides along.
    'ps2xRuntime/cmake/NativeGs.cmake',
    'ps2xRuntime/cmake/ParallelGS.cmake',
    'ps2xRuntime/include/runtime/gs/gs_types.h',
    'ps2xRuntime/include/runtime/ps2_host_menu.h',
    'ps2xRuntime/include/runtime/ps2_host_window.h',
    'ps2xRuntime/include/runtime/ps2_post_aa.h',
    'ps2xRuntime/include/runtime/sfexa_hitch.h',
    'ps2xRuntime/include/runtime/sfexa_pic_trace.h',
    'ps2xRuntime/src/lib/Kernel/Stubs/Pad.cpp',
    'ps2xRuntime/src/lib/gs/gs_frontend.cpp',
    'ps2xRuntime/src/lib/gs/gs_gl_interop.cpp',
    'ps2xRuntime/src/lib/gs/gs_gl_interop.h',
    'ps2xRuntime/src/lib/gs/gs_parallel_backend.cpp',
    'ps2xRuntime/src/lib/gs/gs_parallel_device.cpp',
    'ps2xRuntime/src/lib/gs/gs_parallel_device.h',
    'ps2xRuntime/src/lib/gs/gs_workload_recorder.cpp',
    'ps2xRuntime/src/lib/gs/native/gs_native_backend.cpp',
    'ps2xRuntime/src/lib/gs/native/gs_native_frame.cpp',
    'ps2xRuntime/src/lib/gs/native/gs_native_frame.h',
    'ps2xRuntime/src/lib/gs/native/gs_native_gl.cpp',
    'ps2xRuntime/src/lib/gs/native/gs_native_gl.h',
    'ps2xRuntime/src/lib/gs/native/rhi.h',
    'ps2xRuntime/src/lib/gs/native/rhi_vulkan.cpp',
    'ps2xRuntime/src/lib/gs/native/shaders/glow.hlsl',
    'ps2xRuntime/src/lib/gs/native/shaders/present.hlsl',
    'ps2xRuntime/src/lib/gs/native/shaders/present_common.hlsli',
    'ps2xRuntime/src/lib/gs/native/shaders/smaa.hlsl',
    'ps2xRuntime/src/lib/gs/native/shaders/smaa_ref.hlsli',
    'ps2xRuntime/src/lib/ps2_debug_panel.cpp',
    'ps2xRuntime/src/lib/ps2_host_menu.cpp',
    'ps2xRuntime/src/lib/ps2_host_window.cpp',
    'ps2xRuntime/src/lib/ps2_pad.cpp',
    'ps2xRuntime/src/lib/ps2_pad_sdl.cpp',
    'ps2xRuntime/src/lib/ps2_post_aa.cpp',
    'ps2xRuntime/src/lib/sfexa_display_timing.cpp',
    'ps2xRuntime/src/lib/sfexa_display_timing.h',
    'ps2xRuntime/src/lib/sfexa_present_capture.h',
    'ps2xRuntime/src/lib/sfexa_vk_present.cpp',
    'ps2xRuntime/src/lib/sfexa_vk_present.h',
    'ps2xRuntime/src/lib/third_party/smaa/smaa_glsl.inc',
    'ps2xRuntime/src/tools/gs_workload_replay.cpp',
]

# The VIF1 per-op profiler counters were renamed in the tree only (ps2_runtime.cpp and ps2_memory.cpp together).
SKIP_HUNKS = ['g_sfexaVif1Op']


def text(path):
    return path.read_text(encoding='utf-8').replace('\r\n', '\n') if path.exists() else ''


def section(name, old, new, deleted=False):
    diff = ''.join(difflib.unified_diff(old.splitlines(keepends=True), new.splitlines(keepends=True),
                                        fromfile='a/' + name if old else '/dev/null',
                                        tofile='/dev/null' if deleted else 'b/' + name))
    # Hunks that are older drift between the working tree and the earlier patches, not this work.
    lines = diff.splitlines(keepends=True)
    kept, hunk = lines[:2], []
    for line in lines[2:] + ['@@ end']:
        if line.startswith('@@') and hunk:
            if not any(mark in row for row in hunk if row[:1] in '+-' for mark in SKIP_HUNKS):
                kept += hunk
            hunk = []
        hunk.append(line)
    diff = ''.join(kept) if len(kept) > 2 else ''
    if not diff:
        return ''
    head = 'diff --git a/' + name + ' b/' + name + '\n'
    if not old:
        head += 'new file mode 100644\n'
    elif deleted:
        head += 'deleted file mode 100644\n'
    return head + diff


def main():
    with tempfile.TemporaryDirectory() as tmp:
        base = pathlib.Path(tmp) / 'base'
        subprocess.run(['git', '-C', str(runtime), 'worktree', 'add', '-q', '--detach', str(base), COMMIT], check=True)
        try:
            for p in BASE_PATCHES:
                subprocess.run(['git', '-C', str(base), 'apply', '--whitespace=nowarn', str(root / 'patches' / p)],
                               check=True)
            parts = [section(f, text(base / f), text(runtime / f), not (runtime / f).exists()) for f in FILES]
            out.write_bytes(''.join(parts).encode('utf-8'))
            subprocess.run(['git', '-C', str(base), 'apply', '--check', '--whitespace=nowarn', str(out)], check=True)
        finally:
            subprocess.run(['git', '-C', str(runtime), 'worktree', 'remove', '--force', str(base)], check=True)
    patch = ''.join(parts)
    out.write_bytes(patch.encode('utf-8'))
    print('%s: %d files, %d bytes' % (out.name, sum(1 for p in parts if p), len(patch)))


if __name__ == '__main__':
    main()
