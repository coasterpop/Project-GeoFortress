# One Vulkan output path (no OpenGL, no second device)

Started 2026-11-14. Replaces the layered chain:

- raylib GL window;
- GS image exported to GL (gs_native_gl SharedFrame, gs_gl_interop);
- GL draws (post AA, area filter, menu, rlImGui, captures) into a GL FBO on shared Vulkan memory;
- sfexa_vk_present (its own VkInstance/VkDevice) imports it into a child HWND swapchain;
- a host pacer on a vblank grid: slot boundaries, a fixed lead of refreshes (PS2X_VK_LEAD), a wait for the slot's GS
  latch (PS2X_LATCH_WAIT_US), feed/repeat presents, phase fixes.

## Target structure (one of each, no modes, no knobs)

- **Window and input:** SDL3 is the window owner (SDL_CreateWindow with SDL_WINDOW_VULKAN). Keyboard and mouse come
  from SDL events; gamepads come from the existing SDL pad code. ImGui uses imgui_impl_sdl3. raylib takes no part in
  the window, input or drawing; it only stays for audio (raudio, owned by the audio work). PNG writing moves to
  stb_image_write.
- **Device:** one `rhi::hostVulkanDevice()`, shared by the GS native renderer and the window output. It carries the
  surface extensions, VK_KHR_swapchain, present_id/present_wait and NV low_latency2. The window output uses queue
  index 1 of the GS queue family.
- **Scanout handoff:** `gsn::OutputFrame`. It is a plain device RGBA8 image with two binary semaphores of the same
  device: `ready` (scanout submit to output) and `released` (output to the next scanout). There is no external
  memory, no queue family transfer and no GL.
- **Window output** (sfexa_vk_present, raw Vulkan through volk on the shared device). Per GS picture:
  1. take the GS frame, or upload CPU pixels for non-native backends;
  2. post AA (FXAA, SMAA 1x, SMAA extreme; dxc shaders) at source size;
  3. scale into the output image (nearest or area filter), black outside the picture rect;
  4. capture readback (shot.req, present.req, burst, PS2X_FRAME_DUMP / FRAME_RAW) from the output image, before the
     UI;
  5. ImGui draw data (FPS line, notices, host menu, debug panel) over it, through imgui_impl_vulkan;
  6. copy to the swapchain image and present (FIFO).
- **Pacing:** the GS latch drives the output. Every finished latch (the picture of a guest VBlank) wakes the window
  thread, which presents that picture at once. The display shows it at the first refresh after its GPU work is done.
  The guest VBlank clock is already phase-locked to the display, so there is no host grid, no fixed lead, no latch
  wait, no feed/repeat and no phase fix. present_wait only feeds statistics (refreshes between shown pictures).
- **Host menu:** drawn with ImGui draw lists, not raylib DrawText.

## Removed

These go to C:\sfexa\trash\vk_output_2026-11-14, not deleted:

- gs_native_gl.{h,cpp}, gs_gl_interop.cpp;
- the GL parts and own device of sfexa_vk_present;
- rlImGui;
- ps2_post_aa GLSL;
- the AreaFilter GL shader;
- the GL capture code;
- the host present pacer, together with PS2X_VK_LEAD, PS2X_LATCH_WAIT_US, PS2X_VK_FEED, PS2X_VK_PHASE and
  PS2X_VK_WATCH.

paraLLEl-GS loses its GL GPU handoff and presents CPU pixels. Launches run on the native renderer only.

## Result (2026-11-14, runner 19:1x build)

- Build: SDL3 without Render/GPU/Camera subsystems (SDL_d3dmath clashed with raylib rcore, which raudio pulls in;
  the old /FORCE:MULTIPLE hid it). rhi_vulkan.cpp lost VkBufferImpl/VkImageImpl along with the interop code at
  first; restored. Present pipelines use the entry point "main" (NativeGs.cmake -fspv-entrypoint-name=main); the
  HLSL names gave VK_ERROR_UNKNOWN from vkCreateGraphicsPipelines.
- Run from slot 1 (ee_test vkdirect, 40 s, 8x, 240 Hz monitor): [run:fps] 59.98-59.99, missed 0 after the load;
  [present:vk] shown 300, not shown 0 every 5 s, present->screen avg 12.8 ms (max 14-15), present intervals
  15-19 ms; [present:clock] hardware vblank, err max 0.1 ms, 0 rejected, 0 re-locks; [present:dwm] missed 0.
- Captures: shot.png, present_source.png (2736x1664) and present_window.png (2560x1369) correct, present.json
  "gpu": true. FXAA and SMAA extreme runs: pipelines built, picture shown. present.req holds the window thread
  ~1.1 s for the PNG encode (diagnostic only, as before).
- Not checked here (needs the owner at the window): F1 menu and debug panel input, keyboard keys, gamepad.
- Perf gate: the GS renderer is unchanged (only the removed pic_trace hook), gs_workload_replay builds.
