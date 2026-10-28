// GPT6: private host-texture provenance for expanded framebuffer side strips.
#pragma once
namespace SfexaSideCopy {
inline unsigned &baseOffset() { static thread_local unsigned value=0;return value; }
}
