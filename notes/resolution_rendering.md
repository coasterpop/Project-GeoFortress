# Internal resolution investigation, 2026-11-02

Owner requirements: 1x..8x internal 3D resolution, live R1+SELECT graphics menu,
native UI/portraits/text, 4:3/16:9, and anisotropic filtering Off/4x/8x/16x.
Always boot normally through run_current.bat. Never auto-load a state.

## Measured failure of the current approach

The owner still reports excessive GPU load and slowdowns above3x after native
allocation and canonical-mirror corrections. The feature is NOT accepted.

A real frame captured without controller input or a savestate is retained in
generated/resolution_scene_capture (6982 native GIF transfers). Replaying this
same input with GPU timestamps gives:

| Internal multiplier | Shading | Texture upload | Readback stage |
| --- | ---: | ---: | ---: |
| 1x | 2.3265 ms | 0.0889 ms | 1.0396 ms |
| 3x | 10.6035 ms | 0.4052 ms | 1.8152 ms |
| 4x | 14.0657 ms | 0.3988 ms | 1.0722 ms |
| 8x | 45.8097 ms | 2.4572 ms | 2.0020 ms |

These are diagnostic replay measurements, not a proof of in-game frame times.
The replay forces PATH1 expanded-camera provenance; capture stores canonical
GS state/VRAM, not every host high-resolution cache entry. It is suitable for
locating the dominant stage, but requires image validation before equivalence
claims. Logs: generated/resolution_frame_benchmark.{out,err}.

Most measured time is in the compute raster/shading stage, not presentation or
texture uploads. Existing SSAA extensions remain structurally expensive:
per-sample VRAM planes, canonical resolves and high-resolution texture arrays.
Two earlier fixes were real but insufficient: active NxN sample selection and
subgroup reductions; then on-demand storage (no SS references at1x), native
canonical mirror, and high resolution only for the independent host surface.
Synthetic tests prove native UI pixels, preserved canonical4MiB and transitions;
they do not prove acceptable performance of a complete game scene.

## PCSX2 principles verified in upstream sources

PCSX2's hardware texture cache stores an unscaled target size plus a scale.
Target allocation uses ceil(width*scale), ceil(height*scale), with corresponding
color/depth targets and scaled copy regions. It tracks target provenance and
valid areas, allowing rendered surfaces to be reused as textures. Reference:
[GSTextureCache.cpp](https://github.com/PCSX2/pcsx2/blob/master/pcsx2/GS/Renderers/HW/GSTextureCache.cpp),
ScaleRenderTargetSize, CreateTarget, LookupDrawTarget.

The hardware renderer configures vertex transforms using the target scale and
physical target dimensions. This is actual rendering into larger targets.
It also recognizes scaling/feedback operations that need native handling;
it does not provide a universal semantic separation of every game's HUD.
Anisotropy is selected for triangle primitives, with automatic LOD under its
applicable filtering path. Reference:
[GSRendererHW.cpp](https://github.com/PCSX2/pcsx2/blob/master/pcsx2/GS/Renderers/HW/GSRendererHW.cpp),
GetOutput, SetupIA, IsScalingDraw, vertex_scale, sw_aniso.

The Vulkan backend issues ordinary GPU draw/indexed-draw commands for these
primitives and uses color/depth attachment textures. Its current sampler path
does not simply enable Vulkan sampler anisotropy: MaxAnisotropy is carried into
the renderer's shader policy. Therefore merely setting an anisotropic sampler
while keeping our explicit-LOD sampling would not reproduce that behavior.
Reference:
[GSDeviceVK.cpp](https://github.com/PCSX2/pcsx2/blob/master/pcsx2/GS/Renderers/Vulkan/GSDeviceVK.cpp),
DrawIndexedPrimitive, LookupNativeFormat, GetSampler.

## Consequence for this project

Our compute-SSAA implementation is not the PCSX2 hardware scaling mechanism.
Changing its output dimensions cannot turn it into the same rendering path.
The next experiment must use an actual high-resolution color/depth target and
hardware triangle rasterization, with original game textures retained at their
asset resolution and UI composition kept on its native grid. Validate offline
against the captured frame before replacing the game renderer. This is a
design conclusion, not a claim that a new hardware path is implemented.

Do not copy the GPL renderer into the existing backend. Study principles and
implement project-owned code; preserve the working native rendering path.


## 2026-11-03 — current host renderer API boundary
The independent draw rasterizer now lives in tools/windows/native_hw/renderer.hpp.
Renderer owns its GPU cache/state; construct it on the GS owner thread, call
configure(scale, AF) at an ordered frame boundary, render using the actual GPU
textures, and forward VRAM damage. The device must enable dualSrcBlend through
normal Granite feature selection (staged build_hw_context.py object).

present takes original GS registers plus a separately resolved host framebuffer
ID:512/655 do not fit DISPFB's9-bit field. OutputLayout selects shader-readable
or transfer-source layout for frontend GPU transport. Reset before device teardown;
release all returned image handles before destroying the Vulkan device. The core
contains no diagnostic environment settings, file exports or CPU readbacks.

The replay adapter is still used to validate this API. Production integration,
4:3 target dimensions and full GPU-frame performance are not yet established.


configureTargets(width,height) now sets native storage dimensions explicitly.
Changing dimensions retires cache entries without recreating the device. Scanout
checks the actual stored framebuffer stride;512x416 and684x416 GPU fixtures pass.
Caller must still connect the real camera/aspect policy; accepting a512px target
does not by itself implement or verify the game's4:3 view.
