"""Add bounded, opt-in VIF input capture for the black-screen investigation."""
from pathlib import Path

root = Path(__file__).resolve().parents[2]
p = root.parent / 'PS2Recomp/ps2xRuntime/src/lib/ps2_vif1_interpreter.cpp'
s = p.read_text()
anchor = '    // A VIFcode with the interrupt bit stalls VIF1 after it completes until\n'
assert s.count(anchor) == 1
s = s.replace(anchor, '''    // GPT6: retain at most 32 MiB of input for diagnosing command/pixel desynchronization.
    static const char *capturePath = std::getenv("PS2X_VIF_CAPTURE");
    static thread_local std::vector<std::vector<uint8_t>> captureRing(64);
    static thread_local uint32_t captureNext = 0;
    if (capturePath && !m_vif1Stalled)
    {
        const uint32_t kept = std::min(sizeBytes, 512u * 1024u);
        captureRing[captureNext].assign(data, data + kept);
        captureNext = (captureNext + 1u) % 64u;
    }

''' + anchor)
anchor = '            queueIntcCause(5u); // INTC_VIF1\n'
assert s.count(anchor) == 1
s = s.replace(anchor, '''            if (capturePath)
            {
                if (FILE *out = std::fopen(capturePath, "wb"))
                {
                    for (uint32_t n = 0; n < 64; ++n)
                    {
                        const auto &chunk = captureRing[(captureNext + n) % 64u];
                        uint32_t length = static_cast<uint32_t>(chunk.size());
                        std::fwrite(&length, 4, 1, out);
                        std::fwrite(chunk.data(), 1, length, out);
                    }
                    std::fclose(out);
                }
                std::fprintf(stderr, "[vif:capture] cmd=%08x offset=%x size=%x directRemaining=%u gifRemaining=%u file=%s\\n",
                    cmd, pos - 4u, sizeBytes, m_vif1DirectRemainingBytes, m_path2CutRemainingBytes, capturePath);
            }
''' + anchor)
p.write_text(s, newline='\n')
print('Added opt-in bounded VIF capture')
