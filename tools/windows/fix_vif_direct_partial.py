"""Keep sub-qword DIRECT fragments too (FIFO/TTE boundaries need not align to GIF qwords)."""
import pathlib
root = pathlib.Path(__file__).resolve().parents[2].parent / 'PS2Recomp'
def edit(name, old, new, count=1):
    p = root / name
    text = p.read_text()
    assert text.count(old) == count, (name, text.count(old), old[:40])
    p.write_text(text.replace(old, new), newline='\n')
edit('ps2xRuntime/include/runtime/ps2_memory.h', '    bool m_vif1DirectHl = false;',
     '    bool m_vif1DirectHl = false;\n    std::array<uint8_t, 16> m_vif1DirectPartial{};\n    uint32_t m_vif1DirectPartialBytes = 0u;')
edit('ps2xRuntime/src/lib/ps2_memory.cpp', '    m_vif1DirectRemainingBytes = 0u;',
     '    m_vif1DirectRemainingBytes = 0u;\n    m_vif1DirectPartialBytes = 0u;', 2)
name = 'ps2xRuntime/src/lib/ps2_vif1_interpreter.cpp'
edit(name, '''            const uint32_t take = std::min(m_vif1DirectRemainingBytes, (sizeBytes - pos) & ~15u);
            if (take == 0u)
                break;
            forwardPath2Payload(data + pos, take, m_vif1DirectHl);
            m_vif1DirectRemainingBytes -= take;
            pos += take;
            continue;''', '''            if (m_vif1DirectPartialBytes != 0u)
            {
                const uint32_t take = std::min(16u - m_vif1DirectPartialBytes,
                    std::min(m_vif1DirectRemainingBytes, sizeBytes - pos));
                std::memcpy(m_vif1DirectPartial.data() + m_vif1DirectPartialBytes, data + pos, take);
                m_vif1DirectPartialBytes += take;
                m_vif1DirectRemainingBytes -= take;
                pos += take;
                if (m_vif1DirectPartialBytes == 16u)
                {
                    forwardPath2Payload(m_vif1DirectPartial.data(), 16u, m_vif1DirectHl);
                    m_vif1DirectPartialBytes = 0u;
                }
                continue;
            }
            const uint32_t take = std::min(m_vif1DirectRemainingBytes, (sizeBytes - pos) & ~15u);
            if (take != 0u)
                forwardPath2Payload(data + pos, take, m_vif1DirectHl);
            else
            {
                m_vif1DirectPartialBytes = std::min(m_vif1DirectRemainingBytes, sizeBytes - pos);
                std::memcpy(m_vif1DirectPartial.data(), data + pos, m_vif1DirectPartialBytes);
            }
            const uint32_t consumed = take ? take : m_vif1DirectPartialBytes;
            m_vif1DirectRemainingBytes -= consumed;
            pos += consumed;
            continue;''')
p = root / name
s = p.read_text()
start = s.index('            uint32_t qwCount = imm;', s.index('else if (opcode == VIF_DIRECT'))
end = s.index('            continue;', start) + len('            continue;')
s = s[:start] + '''            m_vif1DirectRemainingBytes = (imm ? static_cast<uint32_t>(imm) : 65536u) * 16u;
            m_vif1DirectHl = opcode == VIF_DIRECTHL;
            // The next loop iteration consumes payload, including a partial first qword.
            continue;''' + s[end:]
p.write_text(s, newline='\n')
edit('ps2xTest/src/ps2_memory_tests.cpp', '            for (uint32_t cut : {0u, 16u, 32u, 48u})',
     '            for (uint32_t opcode : {0x50u, 0x51u})\n            for (uint32_t cut : {0u, 4u, 8u, 12u, 16u, 20u, 32u, 48u, 60u})')
edit('ps2xTest/src/ps2_memory_tests.cpp', 'const uint32_t direct = makeVifCmd(0x50u, 0u, 4u);',
     'const uint32_t direct = makeVifCmd(static_cast<uint8_t>(opcode), 0u, 4u);')
print('Sub-qword DIRECT continuation and DIRECTHL cases added')
