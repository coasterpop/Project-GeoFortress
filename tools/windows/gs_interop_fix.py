"""Stage the narrowly scoped interop fix; install only with --install."""
from pathlib import Path
import argparse
import difflib

def fix_source(source: str, opaque: bool = True) -> str:
    old = '            CloseHandle(handle.handle); // Win32 imports retain their own reference.'
    new = '''            // Process/check the import before releasing the application's NT handle.
            // Closing first produced GL_OUT_OF_MEMORY on the tested NVIDIA driver.
            const auto importError = GetError();
            CloseHandle(handle.handle);
            if (importError)
                fail("Win32 external object import (GL error " + std::to_string(importError) + ")");'''
    if new not in source:
        if source.count(old) != 1:
            raise ValueError('Win32 interop import preimage changed')
        source = source.replace(old, new)
    if opaque:
        anchor = '            gl.TexParameteri(Texture2D, 0x2801, 0x2601);'
        addition = '''            // Presentation is opaque; preserve framebuffer alpha in GS/Vulkan memory.
            gl.TexParameteri(Texture2D, 0x8E45, 1); // GL_TEXTURE_SWIZZLE_A = GL_ONE.
'''
        if addition not in source:
            if source.count(anchor) != 1:
                raise ValueError('Shared texture parameters preimage changed')
            source = source.replace(anchor, addition + anchor)
    return fix_context_source(source)

def fix_context_source(source: str) -> str:
    marker = '// sfexa: shared producer context and retained-frame-safe slot selection.'
    if marker in source:
        return source
    def replace(old, new):
        nonlocal source
        if source.count(old) != 1:
            raise ValueError('Interop context preimage changed: '+old[:70])
        source = source.replace(old, new)
    replace('#include <iterator>', '#include <iterator>\n#include <mutex>')
    replace('    struct DeviceState\n', '''    struct ScopedInteropContext
    {
        bool changed = false;
        explicit ScopedInteropContext(GLFWwindow *producer)
        {
            if (!glfwGetCurrentContext())
            {
                glfwMakeContextCurrent(producer);
                if (glfwGetCurrentContext() != producer)
                    fail("could not make the shared producer context current");
                changed = true;
            }
        }
        ~ScopedInteropContext() { if (changed) glfwMakeContextCurrent(nullptr); }
    };

    struct DeviceState
''')
    replace('        bool produced = false,', '        std::recursive_mutex frameMutex;\n        bool produced = false,')
    for declaration in ('uint32_t AcquireTexture() override', 'void ReleaseTexture() override', 'void copy(const Vulkan::Image &source)'):
        replace('        '+declaration+'\n        {', '        '+declaration+'\n        {\n            std::lock_guard<std::recursive_mutex> frameLock(frameMutex);')
    replace('    std::array<std::shared_ptr<Slot>, 2> slots;', '''    // sfexa: shared producer context and retained-frame-safe slot selection.
    std::vector<std::shared_ptr<Slot>> slots = std::vector<std::shared_ptr<Slot>>(2);
    std::weak_ptr<Slot> lastPresented;
    GLFWwindow *producerWindow = nullptr;
    std::mutex producerMutex;''')
    replace('            slot->initialize(1, 1);\n        }\n    }', '''            slot->initialize(1, 1);
        }
        auto *ownerWindow = glfwGetCurrentContext();
        const int visibleHint = glfwGetWindowAttrib(ownerWindow, GLFW_VISIBLE);
        glfwWindowHint(GLFW_VISIBLE, GLFW_FALSE);
        producerWindow = glfwCreateWindow(1, 1, "GS shared producer", nullptr, ownerWindow);
        glfwWindowHint(GLFW_VISIBLE, visibleHint);
        if (!producerWindow) fail("shared producer context creation failed");
    }''')
    replace('        state->device.wait_idle();\n    }\n};', '''        state->device.wait_idle();
        slots.clear();
        if (producerWindow) glfwDestroyWindow(producerWindow);
    }
};''')
    replace('    if (!scanout.image)\n        return {};', '''    std::lock_guard<std::mutex> producerLock(m_impl->producerMutex);
    ScopedInteropContext producerContext(m_impl->producerWindow);
    if (!scanout.image)
        return {};''')
    replace('    const auto width = scanout.image->get_width(), height = scanout.image->get_height();\n    auto &slot = m_impl->slots[m_impl->next++ % 2];', '''    size_t selected = m_impl->slots.size();
    for (size_t i = 0; i < m_impl->slots.size(); ++i)
    {
        const size_t index = (m_impl->next + i) % m_impl->slots.size();
        if (m_impl->slots[index].use_count() == 1) { selected = index; break; }
    }
    if (selected == m_impl->slots.size())
    {
        if (m_impl->slots.size() < 4)
            m_impl->slots.emplace_back(std::make_shared<Slot>(m_impl->state));
        else
        {
            // Consumer still owns every slot: repeat its latest image instead of
            // overwriting pixels/semaphores that may still be in use.
            auto previous = m_impl->lastPresented.lock();
            if (!previous) fail("no reusable interop frame");
            PresentationFrame frame;frame.gpu = previous;
            frame.width = previous->image->get_width();frame.height = previous->image->get_height();
            frame.aspectRatio = 4.0f / 3.0f;
            if (scanout.mode_width && scanout.mode_height && scanout.internal_height)
                frame.aspectRatio *= (float(scanout.internal_width) / scanout.mode_width) /
                                     (float(scanout.internal_height) / scanout.mode_height);
            return frame;
        }
    }
    m_impl->next = unsigned(selected + 1);
    const auto width = scanout.image->get_width(), height = scanout.image->get_height();
    auto &slot = m_impl->slots[selected];''')
    replace('    if (slot->image->get_width() != width || slot->image->get_height() != height)',
            '    if (!slot->image || slot->image->get_width() != width || slot->image->get_height() != height)')
    replace('    slot->copy(*scanout.image);', '    slot->copy(*scanout.image);\n    m_impl->lastPresented = slot;')
    return source

def fix_runtime_source(source: str) -> str:
    old = '    m_memory.stopVif1Thread();\n    m_gs.shutdownBackend();\n    CloseWindow();'
    new = '''    m_memory.stopVif1Thread();
    // Release the frontend's last shared GL frame while its context still exists.
    gridGpuFrame.reset();
    m_gs.shutdownBackend();
    CloseWindow();'''
    if new in source:
        return source
    if source.count(old) != 1:
        raise ValueError('Runtime GPU frame shutdown preimage changed')
    return source.replace(old, new)

def main():
    root = Path(__file__).resolve().parents[2]
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--source', type=Path, default=root.parent/'PS2Recomp/ps2xRuntime/src/lib/gs/gs_gl_interop.cpp')
    parser.add_argument('--runtime-source', type=Path, default=root.parent/'PS2Recomp/ps2xRuntime/src/lib/ps2_runtime.cpp')
    parser.add_argument('--install', action='store_true')
    args = parser.parse_args()
    work = root/'generated/gs_interop_fix';work.mkdir(parents=True, exist_ok=True)
    patches=[];writes=[]
    for path,transform,name in (
        (args.source,fix_source,'ps2xRuntime/src/lib/gs/gs_gl_interop.cpp'),
        (args.runtime_source,fix_runtime_source,'ps2xRuntime/src/lib/ps2_runtime.cpp')):
        currentBytes=path.read_bytes();current=path.read_text();fixed=transform(current)
        base=work/(path.stem+'.original.cpp')
        if not base.exists():
            if fixed==current:raise RuntimeError('Original source required to export the feature patch')
            base.write_bytes(currentBytes)
        original=base.read_text()
        if current not in (original,transform(original)):
            raise RuntimeError('Runtime source differs from preserved feature preimage: '+name)
        if current==original and base.read_bytes()!=currentBytes:
            # Earlier staging normalized line endings. The still-unmodified
            # source is authoritative for restoring its exact byte preimage.
            base.write_bytes(currentBytes)
        originalBytes=base.read_bytes()
        newline='\r\n' if b'\r\n' in originalBytes else '\n'
        fixedBytes=fixed.replace('\n',newline).encode('utf-8')
        (work/(path.stem+'.fixed.cpp')).write_bytes(fixedBytes)
        patches.append(''.join(difflib.unified_diff(originalBytes.decode('utf-8').splitlines(True),
            transform(original).replace('\n',newline).splitlines(True),fromfile='a/'+name,tofile='b/'+name)))
        writes.append((path,fixedBytes))
    patch=''.join(patches)
    (root/'patches/sfexa-gs-interop.patch').write_bytes(patch.encode('utf-8'))
    if args.install:
        for path,fixed in writes:path.write_bytes(fixed)
        print('Installed source fix; executable and launch settings unchanged')
    else:
        print('Staged source and patch only; runtime source/executable unchanged')

if __name__ == '__main__':
    main()
