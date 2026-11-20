#include "sfexa_rigid_frame.h"

#include "../sfexa_native_mesh_loader.h"
#include "game_overrides.h"
#include "ps2_runtime.h"

#include <cstdlib>
#include <fstream>

namespace SfexaNative
{
namespace
{
std::vector<uint32_t> readShader(const std::string &path)
{
    std::ifstream file(path, std::ios::binary | std::ios::ate);
    if (!file)
        return {};
    const auto bytes = file.tellg();
    if (bytes <= 0 || bytes > 1024 * 1024 || bytes % sizeof(uint32_t) != 0)
        return {};
    std::vector<uint32_t> code(static_cast<size_t>(bytes) / sizeof(uint32_t));
    file.seekg(0);
    if (!file.read(reinterpret_cast<char *>(code.data()), bytes) || code.front() != 0x07230203u)
        return {};
    return code;
}

struct Preview
{
    struct Targets
    {
        std::array<std::shared_ptr<gsn::OutputFrame>, 3> colors;
        std::unique_ptr<rhi::Image> depth;
    };

    Preview(std::shared_ptr<rhi::Device> device, std::unique_ptr<rhi::Pipeline> pipeline,
            std::unique_ptr<rhi::Pipeline> blendPipeline)
        : device(std::move(device)), renderer(*this->device, std::move(pipeline), std::move(blendPipeline)) {}

    ~Preview() { device->waitIdle(); }

    void endFrame(PS2Runtime &runtime)
    {
        const auto width = std::exchange(pendingWidth, 0u);
        if (!width)
        {
            runtime.publishHostDrawFrame({});
            return;
        }
        constexpr uint32_t height = 416;
        auto &targets = surfaces[width == 684 ? 1 : 0];
        if (!targets.depth)
            targets.depth = device->createImage(width, height, "EXA scene depth", rhi::ImageFormat::Depth32);
        for (auto &color : targets.colors)
        {
            if (!color)
                color = std::make_shared<gsn::OutputFrame>(device, width, height);
            if (!color->valid() || color.use_count() != 1 || !targets.depth)
                continue;
            if (renderer.submitToOutput(*color, *targets.depth))
            {
                auto frame = std::make_shared<PresentationFrame>();
                frame->gpu = color;
                frame->width = width;
                frame->height = height;
                frame->aspectRatio = width == 684 ? 16.f / 9.f : 4.f / 3.f;
                runtime.publishHostDrawFrame(std::move(frame));
            }
            return;
        }
        renderer.discardDraws();
    }

    std::shared_ptr<rhi::Device> device;
    std::array<Targets, 2> surfaces;
    RigidFrameRenderer renderer;
    uint32_t pendingWidth = 0;
};

std::unique_ptr<Preview> preview;

void installPreview(PS2Runtime &runtime)
{
    const char *enabled = std::getenv("SFEXA_NATIVE_SCENE_PREVIEW");
    if (!enabled || std::strcmp(enabled, "1") != 0 || preview)
        return;
    auto device = rhi::hostVulkanDevice();
    if (!device)
        return;
    const auto directory = gsn::exeDirectory();
    const auto vertex = readShader(directory + "sfexa_rigid_lit_vs.spv");
    const auto pixel = readShader(directory + "sfexa_rigid_lit_ps.spv");
    const auto blend = readShader(directory + "sfexa_rigid_lit_blend_ps.spv");
    auto pipeline = createRigidPipeline(*device, vertex, pixel);
    auto blendPipeline = createRigidPipeline(*device, vertex, blend, true);
    if (!pipeline)
        return;
    if (!installMeshLoader(runtime, [](PS2Runtime &, uint32_t node, std::vector<LoadedRigidPart> &&parts) {
            if (preview)
                preview->renderer.replaceNode(node, parts);
        }) || !installRigidDrawReceiver(runtime,
        [](PS2Runtime &, std::span<const uint8_t> ram, const RigidPartDraw &draw) {
            if (!preview)
                return;
            const auto viewport = mainRigidDrawViewport(draw.uniforms);
            if (!viewport || (preview->pendingWidth && viewport->width != preview->pendingWidth))
                return;
            rhi::SamplerDesc sampler{};
            const auto texture = Detail::guestBytes(ram, draw.textureEntry, 0x28);
            if (texture.empty())
                return;
            const auto tex1 = Detail::read<uint64_t>(texture, 0);
            const auto minFilter = (tex1 >> 6) & 7u;
            if (minFilter > 1)
                return;
            sampler.linearMag = ((tex1 >> 5) & 1) != 0;
            sampler.linearMin = minFilter == 1;
            if (preview->renderer.addDraw(ram, draw, *viewport, sampler))
                preview->pendingWidth = viewport->width;
        }, [](PS2Runtime &runtime) {
            if (preview)
                preview->endFrame(runtime);
        }))
        return;
    preview = std::make_unique<Preview>(std::move(device), std::move(pipeline), std::move(blendPipeline));
}
}
}

PS2_REGISTER_GAME_OVERRIDE("Shining Force EXA native scene preview", "SLUS_215.67", 0x100008u, 0u,
                           &SfexaNative::installPreview)
