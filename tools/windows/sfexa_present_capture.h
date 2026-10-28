// GPT6: capture the exact texture and window from the same DrawTexturePro call.
// Diagnostic only: does not replace pixels, filters, guest state, or dimensions.
#pragma once
#include "raylib.h"
#include "rlgl.h"
#include <cstdio>
#include <cstdlib>
#include <string>

inline void sfexaCapturePresentation(Texture2D texture, Rectangle source,
    Rectangle destination, bool interop) {
    static const char *folder = std::getenv("PS2X_CONTROL");
    static unsigned poll = 0;
    if (!folder || (++poll % 6u)) return;
    const std::string root(folder), request = root + "/present.req";
    FILE *trigger = std::fopen(request.c_str(), "rb");
    if (!trigger) return;
    std::fclose(trigger);
    // Flush this draw before either readback. Interop is still acquired here.
    rlDrawRenderBatchActive();
    Image input = LoadImageFromTexture(texture);
    Image output = LoadImageFromScreen();
    bool saved = input.data && output.data;
    if (saved) {
        saved = ExportImage(input, (root + "/present_source.png").c_str());
        saved = ExportImage(output, (root + "/present_window.png").c_str()) && saved;
    }
    if (saved) {
        if (FILE *meta = std::fopen((root + "/present.json").c_str(), "w")) {
            std::fprintf(meta,
                "{\"texture\":[%d,%d],\"window\":[%d,%d],"
                "\"source\":[%.9g,%.9g,%.9g,%.9g],"
                "\"destination\":[%.9g,%.9g,%.9g,%.9g],\"interop\":%s}\n",
                input.width, input.height, output.width, output.height,
                source.x, source.y, source.width, source.height,
                destination.x, destination.y, destination.width, destination.height,
                interop ? "true" : "false");
            saved = std::fclose(meta) == 0;
        } else saved = false;
    }
    if (input.data) UnloadImage(input);
    if (output.data) UnloadImage(output);
    if (saved) {
        std::remove(request.c_str());
        std::fprintf(stderr, "[sfexa:present-capture] same-draw texture/window saved\n");
    }
}
