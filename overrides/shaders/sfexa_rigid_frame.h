#pragma once

#include "../sfexa_native_draw_receiver.h"
#include "sfexa_rigid_pass.h"
#include "gs_native_frame.h"

#include <unordered_map>

namespace SfexaNative
{
// Called serially by the game render thread. The caller provides the viewport,
// attachments and scissor and retains those until the returned fence retires.
class RigidFrameRenderer
{
public:
    RigidFrameRenderer(rhi::Device &device, std::unique_ptr<rhi::Pipeline> pipeline,
                       std::unique_ptr<rhi::Pipeline> blendPipeline = {})
        : device_(device), pipeline_(std::move(pipeline)), blendPipeline_(std::move(blendPipeline)) {}

    ~RigidFrameRenderer() { reset(); }
    RigidFrameRenderer(const RigidFrameRenderer &) = delete;
    RigidFrameRenderer &operator=(const RigidFrameRenderer &) = delete;

    void replaceNode(uint32_t node, std::span<const LoadedRigidPart> parts)
    {
        auto &addresses = nodes_[node];
        for (const auto address : addresses)
        {
            const auto part = meshes_.find(address);
            if (part != meshes_.end() && part->second.node == node)
                meshes_.erase(part);
        }
        addresses.clear();
        for (const auto &part : parts)
        {
            auto mesh = uploadRigidMesh(device_, part.mesh);
            if (!mesh.vertices)
                continue;
            addresses.push_back(part.compiledPart);
            meshes_.insert_or_assign(part.compiledPart,
                MeshEntry{node, std::make_shared<GpuRigidMesh>(std::move(mesh))});
        }
    }

    bool addDraw(std::span<const uint8_t> ram, const RigidPartDraw &draw,
                 const RigidDrawViewport &viewport, rhi::SamplerDesc sampler)
    {
        const auto mesh = meshes_.find(draw.compiledPart);
        auto *pipeline = draw.blendEquation ? blendPipeline_.get() : pipeline_.get();
        if (!pipeline || mesh == meshes_.end() || (draw.shaderIndex != 0 && draw.shaderIndex != 40) ||
            (draw.blendEquation && *draw.blendEquation != 0x44u))
            return false;
        const auto entry = Detail::guestBytes(ram, draw.textureEntry, 0x28);
        if (entry.empty())
            return false;
        const auto tex0 = Detail::read<uint64_t>(entry, 8);
        if (((tex0 >> 35) & 3) != 0 || ((draw.alphaTest & 1u) && (draw.alphaTest & 0x3000u)))
            return false;
        auto uniforms = draw.uniforms;
        if (!setRigidDrawViewport(uniforms, viewport))
            return false;

        // The EE can release the source data before frame submission.
        auto texture = decodeNativeTexture(ram, draw.textureEntry);
        if (!texture)
            return false;
        const auto flags = uint32_t((tex0 >> 34) & 1) | (draw.fogColor ? 2u : 0u) | (draw.shaderIndex == 40 ? 4u : 0u);
        pending_.push_back({mesh->second.gpu, std::move(*texture), uniforms, sampler,
                            draw.fogColor.value_or(0), flags, draw.alphaTest, pipeline});
        return true;
    }

    std::shared_ptr<rhi::Fence> submit(const rhi::RenderTargets &targets, const rhi::Rect &scissor)
    {
        return submitPass(targets, scissor, nullptr);
    }

    // The caller selects an output image that the window no longer holds.
    // Both the output image and depth attachment must use this renderer's device.
    std::shared_ptr<rhi::Fence> submitToOutput(gsn::OutputFrame &output, rhi::Image &depth)
    {
        if (!output.valid() || output.width() != depth.width() || output.height() != depth.height())
        {
            pending_.clear();
            return {};
        }
        rhi::RenderTargets targets{};
        targets.color = output.image();
        targets.depth = &depth;
        targets.colorLoad = rhi::LoadOp::Clear;
        targets.depthLoad = rhi::LoadOp::Clear;
        return submitPass(targets, {0, 0, output.width(), output.height()}, &output);
    }

    void reset()
    {
        retire();
        pending_.clear();
        meshes_.clear();
        nodes_.clear();
    }

    void discardDraws() { pending_.clear(); }

private:
    std::shared_ptr<rhi::Fence> submitPass(const rhi::RenderTargets &targets, const rhi::Rect &scissor,
                                           gsn::OutputFrame *output)
    {
        auto pending = std::exchange(pending_, {});
        if (pending.empty() || !targets.color || !targets.depth || !scissor.w || !scissor.h)
            return {};
        retire();
        auto &commands = device_.commands();
        std::vector<RigidRenderDraw> draws;
        draws.reserve(pending.size());
        for (const auto &draw : pending)
        {
            auto texture = uploadNativeTexture(device_, commands, draw.texture);
            if (!texture.image)
                continue;
            draws.push_back({draw.mesh.get(), texture.image.get(), draw.sampler, draw.uniforms,
                             draw.fogColor, draw.flags, draw.alphaTest, draw.pipeline});
            inFlightTextures_.push_back(std::move(texture));
            inFlightMeshes_.push_back(draw.mesh);
        }
        commands.barrier();
        inFlightUniforms_ = recordRigidPass(device_, commands, targets, scissor, draws);
        if (output && inFlightUniforms_)
        {
            rhi::Semaphore *waits[2];
            const auto waitCount = output->beginWrite(waits);
            auto *signal = output->ready();
            commands.barrier();
            fence_ = device_.submit(waits, waitCount, &signal, 1);
            output->endWrite();
        }
        else
        {
            // An unsuccessful pass can still have recorded texture uploads.
            fence_ = device_.submit();
        }
        return inFlightUniforms_ ? fence_ : nullptr;
    }

    struct MeshEntry
    {
        uint32_t node;
        std::shared_ptr<GpuRigidMesh> gpu;
    };
    struct PendingDraw
    {
        std::shared_ptr<GpuRigidMesh> mesh;
        NativeTexture texture;
        RigidDrawUniforms uniforms;
        rhi::SamplerDesc sampler;
        uint32_t fogColor;
        uint32_t flags;
        uint32_t alphaTest;
        rhi::Pipeline *pipeline;
    };

    void retire()
    {
        if (fence_)
            fence_->wait();
        fence_.reset();
        inFlightUniforms_.reset();
        inFlightTextures_.clear();
        inFlightMeshes_.clear();
    }

    rhi::Device &device_;
    std::unique_ptr<rhi::Pipeline> pipeline_;
    std::unique_ptr<rhi::Pipeline> blendPipeline_;
    std::unordered_map<uint32_t, std::vector<uint32_t>> nodes_;
    std::unordered_map<uint32_t, MeshEntry> meshes_;
    std::vector<PendingDraw> pending_;
    std::shared_ptr<rhi::Fence> fence_;
    std::unique_ptr<rhi::Buffer> inFlightUniforms_;
    std::vector<GpuTextureUpload> inFlightTextures_;
    std::vector<std::shared_ptr<GpuRigidMesh>> inFlightMeshes_;
};
}
