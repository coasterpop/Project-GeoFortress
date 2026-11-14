"""Write patches/sfexa-gs-workload.patch from the PS2Recomp tree (native renderer work).

The patch applies after ps2recomp-upstream-prs.patch and sfexa-runtime.patch. New files are taken whole;
for files that also carry sfexa-runtime.patch changes, the base is the current file with this patch's own
insertions (listed in OWN_INSERTIONS) removed, so the two patches never overlap.
"""
import difflib
import pathlib
import subprocess
import tempfile

import export_host_menu_patch as host_menu

root = pathlib.Path(__file__).resolve().parents[2]
runtime = root.parent / 'PS2Recomp'
out = root / 'patches/sfexa-gs-workload.patch'

NEW_FILES = [
    'ps2xRuntime/include/runtime/gs/gs_workload.h',
    'ps2xRuntime/src/lib/gs/gs_workload_recorder.cpp',
    'ps2xRuntime/src/tools/gs_workload_replay.cpp',
    'ps2xRuntime/src/tools/gs_replay_trap.cpp',
    'ps2xRuntime/cmake/Zstd.cmake',
    # phase 2: native hardware renderer (replay tool; live runtime with PS2X_GS_BACKEND=native)
    'ps2xRuntime/cmake/NativeGs.cmake',
    'ps2xRuntime/src/lib/gs/native/rhi.h',
    'ps2xRuntime/src/lib/gs/native/rhi_vulkan.cpp',
    'ps2xRuntime/src/lib/gs/native/gs_native_backend.h',
    'ps2xRuntime/src/lib/gs/native/gs_native_backend.cpp',
    'ps2xRuntime/src/lib/gs/native/gs_native_gl.h',
    'ps2xRuntime/include/runtime/sfexa_pic_trace.h', # per-picture GPU timing for PS2X_VK_SHOWN_DUMP
    'ps2xRuntime/src/lib/gs/native/gs_native_gl.cpp',
    'ps2xRuntime/src/lib/gs/native/shaders/common.hlsli',
    'ps2xRuntime/src/lib/gs/native/shaders/draw.hlsl',
    'ps2xRuntime/src/lib/gs/native/shaders/hwdepth.hlsl',
    'ps2xRuntime/src/lib/gs/native/shaders/target.hlsl',
    'ps2xRuntime/src/lib/gs/native/shaders/transfer.hlsl',
    'ps2xRuntime/src/lib/gs/native/shaders/scanout.hlsl',
    'ps2xRuntime/src/lib/gs/native/shaders/texcache.hlsl',
    'ps2xRuntime/src/lib/gs/native/shaders/msaa.hlsl',
    'ps2xRuntime/src/lib/gs/native/shaders/glow.hlsl',
    'ps2xRuntime/src/tools/gs_replay_profiler.cpp',
]

# file -> blocks of lines this patch inserts (exact text, newline-normalized)
OWN_INSERTIONS = {
    'ps2xRuntime/src/lib/gs/gs_frontend.cpp': [
        '// sfexa: PS2X_GS_RECORD=<folder> records the backend\'s whole workload (gs_workload_recorder.cpp).\n'
        'std::unique_ptr<GSRasterBackend> sfexaWrapWorkloadRecorder(std::unique_ptr<GSRasterBackend> backend, const GSRegisters *priv);\n'
        '\n',
        '    backend = sfexaWrapWorkloadRecorder(std::move(backend), m_privRegs);\n',
    ],
    'ps2xRuntime/CMakeLists.txt': [
        '    src/lib/gs/gs_workload_recorder.cpp\n',
        'include("${CMAKE_CURRENT_SOURCE_DIR}/cmake/Zstd.cmake")\n'
        'target_link_libraries(ps2_runtime PRIVATE libzstd_static)\n'
        '\n',
    ],
    'ps2xRuntime/cmake/ParallelGS.cmake': [],  # filled below: everything from the replay comment to its last line
    # phase 3: PS2X_GS_BACKEND=native in the live runtime
    'ps2xRuntime/src/lib/ps2_runtime.cpp': [
        """#ifdef PS2X_GS_NATIVE
#include "gs_native_backend.h"
#endif
""",
        """#ifdef PS2X_GS_NATIVE
                    // sfexa: the project's hardware renderer is the default (notes/native_hw_renderer.md);
                    // PS2X_GS_BACKEND=parallel selects paraLLEl-GS, which is also the fallback when the native
                    // renderer finds no suitable Vulkan device.
                    if (std::unique_ptr<GSRasterBackend> native = std::strcmp(backendName ? backendName : "", "parallel") != 0 ? CreateNativeGSBackend(m_memory.gs()) : nullptr)
                        m_gs.setRasterBackend(std::move(native));
                    else
#endif
""",
    ],
}


def read(path):
    # The host settings menu's edits belong to sfexa-host-menu.patch, applied after this one.
    return host_menu.undo(path, (runtime / path).read_text(encoding='utf-8').replace('\r\n', '\n'))


def section(name, old, new):
    diff = ''.join(difflib.unified_diff(old.splitlines(keepends=True), new.splitlines(keepends=True),
                                        fromfile='a/' + name if old else '/dev/null', tofile='b/' + name))
    head = 'diff --git a/' + name + ' b/' + name + '\n'
    if not old:
        head += 'new file mode 100644\n'
    return head + diff


parts = []
for name in NEW_FILES:
    parts.append(section(name, '', read(name)))

pgs = read('ps2xRuntime/cmake/ParallelGS.cmake')
start = pgs.index('\n# sfexa: offline replay of recorded GS workload streams') + 1
end_marker = '    target_compile_definitions(gs_workload_replay PRIVATE PS2X_GS_NATIVE=1)\nendif()\n'
end = pgs.index(end_marker) + len(end_marker)
if pgs[end:end + 1] == '\n':  # the blank line after the block is the patch's too (the base has none there)
    end += 1
OWN_INSERTIONS['ps2xRuntime/cmake/ParallelGS.cmake'] = [pgs[start:end]]

for name, blocks in OWN_INSERTIONS.items():
    new = read(name)
    old = new
    for block in blocks:
        assert old.count(block) == 1, (name, block[:60])
        old = old.replace(block, '')
    parts.append(section(name, old, new))

out.write_text(''.join(parts), encoding='utf-8', newline='\n')
print('wrote', out)

# Check: the patch reverses cleanly on the current tree (it is exactly what the tree adds). Files that also carry the
# host menu's edits are left out (git apply cannot check two stacked patches on one file; their sections are the
# tree text with those edits undone, export_host_menu_patch.py checks its own layer).
excludes = ['--exclude=' + name for name in host_menu.EDITS]
r = subprocess.run(['git', '-C', str(runtime), 'apply', '--check', '--reverse', '--ignore-whitespace', *excludes, str(out)],
                   capture_output=True, text=True)
print('reverse check:', 'OK' if r.returncode == 0 else r.stderr)
