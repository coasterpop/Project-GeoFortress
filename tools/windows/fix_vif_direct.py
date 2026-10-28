"""Apply the DIRECT continuation fix to the local patched PS2Recomp checkout."""
import pathlib
import shutil
import sys

project = pathlib.Path(__file__).resolve().parents[2]
runtime = project.parent / 'PS2Recomp'
before = project / 'generated/vif_direct_before'
paths = ['ps2xRuntime/include/runtime/ps2_memory.h',
         'ps2xRuntime/src/lib/ps2_memory.cpp',
         'ps2xRuntime/src/lib/ps2_vif1_interpreter.cpp',
         'ps2xTest/src/ps2_memory_tests.cpp']

def change(path, old, new, count=1):
    target = runtime / path
    text = target.read_text()
    assert text.count(old) == count, (path, old[:60], text.count(old))
    target.write_text(text.replace(old, new), newline='\n')

for name in paths:
    dest = before / name
    dest.parent.mkdir(parents=True, exist_ok=True)
    if not dest.exists():
        shutil.copyfile(runtime / name, dest)

test = '''        tc.Run("VIF1 DIRECT keeps payload length across input buffers", [](TestCase &t)
        {
            for (uint32_t cut : {0u, 16u, 32u, 48u})
            {
                PS2Memory mem;
                t.IsTrue(mem.initialize(), "initialize");
                mem.setGifPathsKeepState(true);
                std::vector<uint8_t> captured;
                mem.setGifPacketCallback([&](const uint8_t *p, uint32_t n)
                { captured.insert(captured.end(), p, p + n); });
                const uint64_t words[] = {0x1000000000008003ull, 0xEull,
                    0x800C1017800C1017ull, 0x1ull, 0x11ull, 0x1ull, 0x22ull, 0x1ull};
                std::vector<uint8_t> payload(sizeof(words));
                std::memcpy(payload.data(), words, sizeof(words));
                std::vector<uint8_t> first(4u + cut);
                const uint32_t direct = makeVifCmd(0x50u, 0u, 4u);
                std::memcpy(first.data(), &direct, 4u);
                std::memcpy(first.data() + 4u, payload.data(), cut);
                mem.processVIF1Data(first.data(), static_cast<uint32_t>(first.size()));
                mem.processVIF1Data(payload.data() + cut, static_cast<uint32_t>(payload.size()) - cut);
                const uint32_t mark = makeVifCmd(0x07u, 0u, 0x1234u);
                mem.processVIF1Data(reinterpret_cast<const uint8_t *>(&mark), 4u);
                t.IsTrue(captured == payload, "DIRECT must deliver each payload byte exactly once");
                t.Equals(mem.readIORegister(0x10003C30u), 0x1234u, "following MARK must execute");
                t.Equals(mem.readIORegister(0x10003C00u) & 0xC00u, 0u, "pixel high bits must not stall VIF");
            }
        });

'''
testpath = paths[3]
if 'DIRECT keeps payload length across input buffers' not in (runtime / testpath).read_text():
    change(testpath, '        tc.Run("PATH3 mask queues packets until unmask",',
           test + '        tc.Run("PATH3 mask queues packets until unmask",')
if '--test-only' in sys.argv:
    raise SystemExit(0)
change(paths[0], '    bool m_path3Masked = false;', '''    bool m_path3Masked = false;
    uint32_t m_vif1DirectRemainingBytes = 0u;
    bool m_vif1DirectHl = false;''')
change(paths[1], '    m_path2CutRemainingBytes = 0u;',
       '    m_path2CutRemainingBytes = 0u;\n    m_vif1DirectRemainingBytes = 0u;', count=2)
source = paths[2]
change(source, '        if (m_vif1IrqStallPending)\n', '''        if (m_vif1DirectRemainingBytes != 0u)
        {
            const uint32_t take = std::min(m_vif1DirectRemainingBytes, (sizeBytes - pos) & ~15u);
            if (take == 0u)
                break;
            forwardPath2Payload(data + pos, take, m_vif1DirectHl);
            m_vif1DirectRemainingBytes -= take;
            pos += take;
            continue;
        }
        if (m_vif1IrqStallPending)
''')
change(source, '            uint32_t qwCount = imm;\n',
       '            uint32_t qwCount = imm;\n            m_vif1DirectHl = opcode == VIF_DIRECTHL;\n')
change(source, '            const uint32_t availableQw = (sizeBytes - pos) / 16u;\n',
       '            const uint32_t requestedBytes = qwCount * 16u;\n            const uint32_t availableQw = (sizeBytes - pos) / 16u;\n')
change(source, '            pos += qwCount * 16;\n',
       '            m_vif1DirectRemainingBytes = requestedBytes - qwCount * 16u;\n            pos += qwCount * 16;\n')
change(source, '    if (m_vif1IrqStallPending)\n',
       '    if (m_vif1IrqStallPending && m_vif1DirectRemainingBytes == 0u)\n', count=2)
print('DIRECT continuation fix and regression test applied')
