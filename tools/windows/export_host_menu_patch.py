"""Write patches/sfexa-host-menu.patch from the PS2Recomp tree (in-game settings menu of the runner window).

The patch applies last, after ps2recomp-upstream-prs, sfexa-runtime, sfexa-gs-workload and sfexa-iop-native.
New files are taken whole. For the edited files the base is the current file with this patch's own edits undone
(EDITS: exact (before, after) text pairs), so the other patches' sections stay untouched.
"""
import difflib
import pathlib
import subprocess

root = pathlib.Path(__file__).resolve().parents[2]
runtime = root.parent / 'PS2Recomp'
out = root / 'patches/sfexa-host-menu.patch'

NEW_FILES = [
    'ps2xRuntime/include/runtime/ps2_host_menu.h',
    'ps2xRuntime/include/runtime/gs/gs_scanout_options.h',
    'ps2xRuntime/src/lib/ps2_host_menu.cpp',
    'ps2xRuntime/include/runtime/ps2_post_aa.h',
    'ps2xRuntime/src/lib/ps2_post_aa.cpp',
    # Display refresh period and vblank times from the compositor, for the 60 Hz frame grid.
    'ps2xRuntime/src/lib/sfexa_display_timing.h',
    'ps2xRuntime/src/lib/sfexa_display_timing.cpp',
    # Host frame output through an own Vulkan swapchain (FIFO + present_wait), bound to the hardware vblank. Its
    # CMake block and the ps2_runtime.cpp wiring travel in sfexa-native-ee.patch (both files are listed there).
    'ps2xRuntime/src/lib/sfexa_vk_present.h',
    'ps2xRuntime/src/lib/sfexa_vk_present.cpp',
    # SMAA 1x for ps2_post_aa.cpp (iryoku/smaa, MIT), vendored by tools/windows/gen_smaa_glsl.py.
    'ps2xRuntime/src/lib/third_party/smaa/AreaTex.h',
    'ps2xRuntime/src/lib/third_party/smaa/SearchTex.h',
    'ps2xRuntime/src/lib/third_party/smaa/LICENSE.txt',
    'ps2xRuntime/src/lib/third_party/smaa/smaa_glsl.inc',
]

EDITS = {
    'ps2xRuntime/CMakeLists.txt': [
        ('    src/lib/ps2_pad.cpp\n',
         '    src/lib/ps2_host_menu.cpp\n    src/lib/ps2_post_aa.cpp\n    src/lib/sfexa_display_timing.cpp\n    src/lib/ps2_pad.cpp\n'),
    ],
    'ps2xRuntime/src/lib/ps2_runtime.cpp': [
        ('#include "ps2_runtime.h"\n',
         '#include "ps2_runtime.h"\n#include "runtime/ps2_host_menu.h"\n#include "runtime/ps2_post_aa.h"\n'),
        # 2026-11-11: 16:9 follows the host settings menu while the game runs (native renderer).
        ('''        static const bool original43 = [] {
            const char *v = std::getenv("PS2X_ORIGINAL_43");
            return v && v[0] == '1';
        }();
        if (original43) aspectRatio = 4.0f / 3.0f;
        // The extra columns are rasterized pixels, not an image stretch.
        static const bool sideAspect=[] {const char *v=std::getenv("PS2X_SIDE_EXPANSION");return v && v[0]=='1';}();
''', '''        static const bool original43AtStart = [] {
            const char *v = std::getenv("PS2X_ORIGINAL_43");
            return v && v[0] == '1';
        }();
        // The extra columns are rasterized pixels, not an image stretch. 16:9 follows the host settings menu while
        // the game runs; switched to 4:3 there, the picture is the original 4:3 one.
        const bool sideAspect = SfexaSideRaster::enabled();
        const bool original43 = original43AtStart || (!sideAspect && SfexaSideRaster::atStart());
        if (original43) aspectRatio = 4.0f / 3.0f;
'''),
        ('''        if(sideAspect)aspectRatio=(guestWidth==684 && guestHeight==416) ? 16.f/9.f : 4.f/3.f;
        BeginDrawing();
''', '''        if(sideAspect)aspectRatio=(guestWidth==684 && guestHeight==416) ? 16.f/9.f : 4.f/3.f;
        // sfexa: post anti-aliasing (host settings menu / PS2X_POST_AA) on the frame at its own size, before scaling.
        presentationTexture = ps2_post_aa::apply(presentationTexture, presentationTexture.width, presentationTexture.height);
        BeginDrawing();
'''),
        ('''bool PS2Runtime::initialize(const char *title)
{
    try
    {
''', '''bool PS2Runtime::initialize(const char *title)
{
    try
    {
        // sfexa: the host menu's settings file (next to the runner) overrides the environment knobs it holds;
        // read before anything reads them (window, GS backend, game overrides).
        ps2_host_menu::loadSettings();
'''),
        ('''        if (m_debugUiInitialized && m_debugUiDrawCallback)
        {
            m_debugUiDrawCallback(*this, m_debugUiUserData);
        }
        const auto hitchDrawn''', '''        // sfexa: host settings menu (R1+Select or F1), over the picture and the overlays.
        const bool menuQuit = ps2_host_menu::frame();
        if (m_debugUiInitialized && m_debugUiDrawCallback)
        {
            m_debugUiDrawCallback(*this, m_debugUiUserData);
        }
        const auto hitchDrawn'''),
        ('        if (WindowShouldClose())\n        {\n            RUNTIME_LOG("[run] window close requested',
         '        if (WindowShouldClose() || menuQuit)\n        {\n            RUNTIME_LOG("[run] window close requested'),
        # 2026-11-13: the window output filter is the menu's "Output filter" (sharp by default, smooth = area filter).
        ("""    // weights are a sharp bilinear. PS2X_PRESENT_FILTER=0 draws nearest as before.
""", """    // weights are a sharp bilinear. Used while the "Output filter" option is "smooth" (ps2_host_menu::presentSmooth,
    // PS2X_PRESENT_FILTER=1); "sharp", the default, draws nearest.
"""),
        ("""            AreaFilter r;
            const char *v = std::getenv("PS2X_PRESENT_FILTER");
            if (v && v[0] == '0')
                return r;
            r.shader""", """            AreaFilter r;
            r.shader"""),
        ("""            std::fprintf(stderr, "[present] area filter %s%c", r.ok ? "on" : "off", 10);""",
         """            std::fprintf(stderr, "[present] area filter %s, output %s at start%c", r.ok ? "ready" : "unavailable",
                         ps2_host_menu::presentSmooth().load(std::memory_order_relaxed) ? "smooth" : "sharp", 10);"""),
        ("""            AreaFilter &af = areaFilter();
            if (af.ok)
            {""", """            AreaFilter &af = areaFilter();
            const bool smooth = af.ok && ps2_host_menu::presentSmooth().load(std::memory_order_relaxed);
            if (smooth)
            {"""),
        ("""            DrawTexturePro(presentationTexture, srcRect, dstRect, Vector2{0.0f, 0.0f}, 0.0f, WHITE);
            if (af.ok)
                EndShaderMode();""", """            DrawTexturePro(presentationTexture, srcRect, dstRect, Vector2{0.0f, 0.0f}, 0.0f, WHITE);
            if (smooth)
                EndShaderMode();"""),
    ],
    'ps2xRuntime/src/lib/gs/gs_parallel_backend.cpp': [
        ('#include "runtime/gs/gs_frontend.h"\n',
         '#include "runtime/gs/gs_frontend.h"\n#include "runtime/gs/gs_scanout_options.h"\n'),
        ('''            // resolution. TODO: an on/off graphics option.
            info.anti_blur = true;''', '''            // resolution. On by default; PS2X_ANTI_BLUR=0 or the host settings menu (R1+Select) turns it off.
            info.anti_blur = g_ps2xGsAntiBlur.load(std::memory_order_relaxed);'''),
        # 2026-11-11: the menu switches 16:9 while the game runs on the native renderer; paraLLEl-GS keeps the
        # aspect it started with (VRAM sized at start).
        ('            if(SfexaSideRaster::enabled())detailOptions.vram_size=8u*1024u*1024u;\n',
         '            if(SfexaSideRaster::atStart())detailOptions.vram_size=8u*1024u*1024u;\n'),
        ('            if(SfexaSideRaster::enabled()) {\n                ',
         '            if(SfexaSideRaster::atStart()) {\n                '),
        ('            const size_t vramBytes = SfexaSideRaster::enabled() ? 8u * 1024u * 1024u : VramSize;\n',
         '            const size_t vramBytes = SfexaSideRaster::atStart() ? 8u * 1024u * 1024u : VramSize;\n'),
    ],
    'ps2xRuntime/src/lib/vu/ps2_vu1_core.cpp': [
        ('#include "runtime/vu/vu1_exec.h"\n',
         '#include "runtime/vu/vu1_exec.h"\n#include "sfexa_side_raster.h"\n'),
        ('''    static const int viewportQword=[] {
        const char *value=std::getenv("PS2X_GIF_VIEWPORT_QWORD");
        if(!value || !*value)return -1; char *end=nullptr;
        const long qword=std::strtol(value,&end,0);
        return end && !*end && qword>=0 && qword<=1022 ? int(qword) : -1;
    }();
''', '''    static const int viewportQwordEnv=[] {
        const char *value=std::getenv("PS2X_GIF_VIEWPORT_QWORD");
        if(!value || !*value)return -1; char *end=nullptr;
        const long qword=std::strtol(value,&end,0);
        return end && !*end && qword>=0 && qword<=1022 ? int(qword) : -1;
    }();
    // 16:9 switched on in the host settings menu while the game runs: the viewport the side camera writes (0x2DA).
    const int viewportQword=viewportQwordEnv>=0 || !SfexaSideRaster::enabled() ? viewportQwordEnv : 0x2DA;
'''),
    ],
    'ps2xRuntime/src/lib/gs/native/gs_native_backend.cpp': [
        ('#include "runtime/gs/gs_frontend.h"\n',
         '#include "runtime/gs/gs_frontend.h"\n#include "runtime/gs/gs_scanout_options.h"\n'),
        ('''            else
                antiBlur(pmode, request.smode2, dispfb, display);''', '''            else if (g_ps2xGsAntiBlur.load(std::memory_order_relaxed)) // host settings menu / PS2X_ANTI_BLUR
                antiBlur(pmode, request.smode2, dispfb, display);'''),
        ('''                const uint32_t push[4] = {0u, scale,
                                          (batch.topology != rhi::Topology::Triangles ? 1u : 0u) | (pass == 1 ? 2u : 0u) |
                                              (mirror() ? 1u << 24 : 0u),
                                          exp()};
''', '''                const uint32_t push[4] = {0u, scale,
                                          (batch.topology != rhi::Topology::Triangles ? 1u : 0u) | (pass == 1 ? 2u : 0u) | (aniso << 8) |
                                              (mirror() ? 1u << 24 : 0u),
                                          exp()};
'''),
        ('''            const uint32_t variant = (pass == 2 ? batch.variant : batch.variant & ~kVariantHwTex) | (pass << kVariantPassShift);
''', '''            // Anisotropic filtering (host settings menu / PS2X_GSN_ANISO): a variant bit for textured draws, the tap
            // limit in push bits 8-12.
            const uint32_t aniso = g_ps2xGsAniso.load(std::memory_order_relaxed);
            const uint32_t variant = (pass == 2 ? batch.variant : batch.variant & ~kVariantHwTex) | (pass << kVariantPassShift) |
                                     (aniso > 1u && !(batch.variant & kVariantNoTex) ? kVariantAniso : 0u);
'''),
    ],
    'ps2xRuntime/src/lib/ps2_pad.cpp': [
        ('#include "runtime/ps2_pad_sdl.h"\n',
         '#include "runtime/ps2_pad_sdl.h"\n#include "runtime/ps2_host_menu.h"\n'),
        ('''bool PSPadBackend::readState(int port, int /*slot*/, uint8_t *data, size_t size)
{
    if (!data || size < 32)
        return false;

    std::memset(data, 0, 32);
    data[0] = 0x01;
    data[1] = kPadAnalogMarker;
    data[2] = 0xFF;
    data[3] = 0xFF;
    data[4] = data[5] = data[6] = data[7] = kPadStickCenter;

    uint16_t btns = 0xFFFFu;
    constexpr int kGamepad = 0;
    // SDL3 reads DualShock 4 / DualSense (also over Bluetooth) and XInput pads; raylib's own
    // gamepad support stays as the fallback when SDL has no pad for this port.
    ps2_sdl_pad::State sdlPad;
    const bool useSdl = ps2_sdl_pad::read(port, sdlPad);
    const bool useGamepad = !useSdl && port == 0 && IsGamepadAvailable(kGamepad);
''', '''namespace
{
    // Host pad buttons of `port` (libpad order, active-low) from SDL, raylib's gamepad and the keyboard; sticks go to
    // data[4..7]. Shared by the game's pad reads and the host settings menu (ps2_host_menu.cpp).
    uint16_t collectHostButtons(int port, uint8_t *data, ps2_sdl_pad::State &sdlPad, bool &useSdl, bool &useGamepad)
    {
    uint16_t btns = 0xFFFFu;
    constexpr int kGamepad = 0;
    // SDL3 reads DualShock 4 / DualSense (also over Bluetooth) and XInput pads; raylib's own
    // gamepad support stays as the fallback when SDL has no pad for this port.
    useSdl = ps2_sdl_pad::read(port, sdlPad);
    useGamepad = !useSdl && port == 0 && IsGamepadAvailable(kGamepad);
'''),
        ('''        if (IsKeyDown(KEY_TAB))
            clearBit(PAD_SELECT);
    }

    applyPadScript(btns);
    applyPadControl(btns, data);
''', '''        if (IsKeyDown(KEY_TAB))
            clearBit(PAD_SELECT);
    }
    return btns;
    }
}

uint16_t ps2PadHostButtons(int port)
{
    uint8_t data[8] = {};
    ps2_sdl_pad::State sdlPad;
    bool useSdl = false, useGamepad = false;
    return collectHostButtons(port, data, sdlPad, useSdl, useGamepad);
}

bool PSPadBackend::readState(int port, int /*slot*/, uint8_t *data, size_t size)
{
    if (!data || size < 32)
        return false;

    std::memset(data, 0, 32);
    data[0] = 0x01;
    data[1] = kPadAnalogMarker;
    data[2] = 0xFF;
    data[3] = 0xFF;
    data[4] = data[5] = data[6] = data[7] = kPadStickCenter;

    ps2_sdl_pad::State sdlPad;
    bool useSdl = false, useGamepad = false;
    constexpr int kGamepad = 0;
    uint16_t btns = collectHostButtons(port, data, sdlPad, useSdl, useGamepad);
    const uint16_t hostBtns = btns;

    applyPadScript(btns);
    applyPadControl(btns, data);
    // sfexa: the host settings menu (R1+Select) takes the pad while it is open; the game sees a released pad.
    const bool menuBlocked = ps2_host_menu::filterGameInput(port, btns, static_cast<uint16_t>(hostBtns & ~btns));
    if (menuBlocked)
    {
        btns = 0xFFFFu;
        data[4] = data[5] = data[6] = data[7] = kPadStickCenter;
    }
'''),
        ('        const uint8_t analog = useSdl ? sdlPad.pressure[i] : 0u;',
         '        const uint8_t analog = useSdl && !menuBlocked ? sdlPad.pressure[i] : 0u;'),
    ],
}


def read(path):
    return (runtime / path).read_text(encoding='utf-8').replace('\r\n', '\n')


def section(name, old, new):
    diff = ''.join(difflib.unified_diff(old.splitlines(keepends=True), new.splitlines(keepends=True),
                                        fromfile='a/' + name if old else '/dev/null', tofile='b/' + name))
    head = 'diff --git a/' + name + ' b/' + name + '\n'
    if not old:
        head += 'new file mode 100644\n'
    return head + diff


def undo(name, text):
    """`text` of `name` without this patch's edits (also used by export_gs_workload_patch.py for whole files)."""
    for before, after in EDITS.get(name, []):
        assert text.count(after) == 1, (name, after[:70])
        text = text.replace(after, before)
    return text


def main():
    parts = [section(name, '', read(name)) for name in NEW_FILES]
    for name in EDITS:
        new = read(name)
        parts.append(section(name, undo(name, new), new))

    out.write_text(''.join(parts), encoding='utf-8', newline='\n')
    print('wrote', out)

    # Check: the patch reverses cleanly on the current tree (it is exactly what the tree adds).
    r = subprocess.run(['git', '-C', str(runtime), 'apply', '--check', '--reverse', '--ignore-whitespace', str(out)],
                       capture_output=True, text=True)
    print('reverse check:', 'OK' if r.returncode == 0 else r.stderr)


if __name__ == '__main__':
    main()
