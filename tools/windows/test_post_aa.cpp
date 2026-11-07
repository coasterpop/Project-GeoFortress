// Offline check of ps2_post_aa (FXAA / SMAA 1x) on a captured frame: hidden raylib window, the real apply(), GPU time
// per pass set with glFinish, result PNGs and changed-pixel counts.
// Build (from C:\sfexa\PS2Recomp, clang-cl): see notes/native_hw_renderer.md "Post anti-aliasing".
// Usage: test_post_aa <frame.png> <out prefix> [width height]  (the frame is resized to width x height when given)
#include "runtime/ps2_post_aa.h"
#include "raylib.h"
#include "rlgl.h"
#include <algorithm>
#include <chrono>
#include <cstdio>
#include <cstdlib>
#include <string>

extern "C" __declspec(dllimport) void __stdcall glFinish(void);

int main(int argc, char **argv)
{
    if (argc < 3)
    {
        std::fprintf(stderr, "usage: test_post_aa <frame.png> <out prefix> [width height]\n");
        return 2;
    }
    SetTraceLogLevel(LOG_WARNING);
    SetConfigFlags(FLAG_WINDOW_HIDDEN);
    InitWindow(64, 64, "test_post_aa");
    Image image = LoadImage(argv[1]);
    if (!image.data)
        return 1;
    ImageFormat(&image, PIXELFORMAT_UNCOMPRESSED_R8G8B8A8);
    if (argc >= 5)
        ImageResize(&image, std::atoi(argv[3]), std::atoi(argv[4]));
    Texture2D source = LoadTextureFromImage(image);
    std::printf("frame %dx%d\n", source.width, source.height);
    int failures = 0;
    for (int mode : {ps2_post_aa::Fxaa, ps2_post_aa::Smaa})
    {
        ps2_post_aa::g_mode.store(mode);
        Texture2D result{};
        for (int i = 0; i < 10; ++i) // warm-up: shader build, render targets
            result = ps2_post_aa::apply(source, source.width, source.height);
        glFinish();
        constexpr int kRuns = 100;
        const auto start = std::chrono::steady_clock::now();
        for (int i = 0; i < kRuns; ++i)
            result = ps2_post_aa::apply(source, source.width, source.height);
        glFinish();
        const double ms = std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - start).count() / kRuns;
        if (result.id == source.id)
        {
            std::printf("%s: apply returned the source (shaders failed?)\n", mode == ps2_post_aa::Fxaa ? "fxaa" : "smaa");
            ++failures;
            continue;
        }
        Image out = LoadImageFromTexture(result);
        ImageFormat(&out, PIXELFORMAT_UNCOMPRESSED_R8G8B8A8);
        const unsigned char *a = static_cast<const unsigned char *>(image.data), *b = static_cast<const unsigned char *>(out.data);
        long changed = 0, alphaNot255 = 0, big = 0;
        for (long i = 0; i < long(image.width) * image.height; ++i)
        {
            int d = 0;
            for (int c = 0; c < 3; ++c)
                d = std::max(d, std::abs(int(a[i * 4 + c]) - int(b[i * 4 + c])));
            changed += d > 0;
            big += d > 64;
            alphaNot255 += b[i * 4 + 3] != 255;
        }
        const char *name = mode == ps2_post_aa::Fxaa ? "fxaa" : "smaa";
        std::printf("%s: %.3f ms/frame, changed %.2f%% (>64: %.3f%%), alpha!=255 %ld\n", name, ms,
                    100.0 * changed / (double(image.width) * image.height), 100.0 * big / (double(image.width) * image.height),
                    alphaNot255);
        ExportImage(out, (std::string(argv[2]) + "_" + name + ".png").c_str());
        UnloadImage(out);
    }
    ExportImage(image, (std::string(argv[2]) + "_src.png").c_str());
    CloseWindow();
    return failures;
}
