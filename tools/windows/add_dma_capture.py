"""Record source spans for VIF chains containing allocator header bytes."""
from pathlib import Path
root = Path(__file__).resolve().parents[2]
p = root.parent / 'PS2Recomp/ps2xRuntime/src/lib/ps2_memory.cpp'
s = p.read_text()
anchor = '                    std::vector<uint8_t> chainBuf = takeChainBuffer();\n'
assert s.count(anchor) == 1
s = s.replace(anchor, anchor + '''                    const char *dmaCapture = channelBase == 0x10009000u ? std::getenv("PS2X_VIF_CAPTURE") : nullptr;
                    struct SourceSpan { uint32_t offset, source, bytes, tag; };
                    std::vector<SourceSpan> sourceSpans;
                    uint32_t captureTag = 0;
''')
anchor = '                            chainBuf.insert(chainBuf.end(), base2 + src, base2 + src + chunk);'
assert s.count(anchor) == 1
s = s.replace(anchor, '''                            if (dmaCapture)
                                sourceSpans.push_back({static_cast<uint32_t>(chainBuf.size()), srcAddr, chunk, captureTag});
''' + anchor)
anchor = '                        chainBuf.insert(chainBuf.end(), localBase + tagPhys + 8u, localBase + tagPhys + 16u);'
assert s.count(anchor) == 1
s = s.replace(anchor, '''                        if (dmaCapture)
                            sourceSpans.push_back({static_cast<uint32_t>(chainBuf.size()), localTagAddr + 8u, 8u, captureTag});
''' + anchor)
anchor = '                        const uint32_t currentTagAddr = tagAddr;'
assert s.count(anchor) == 1
s = s.replace(anchor, anchor + '\n                        captureTag = tagAddr;')
anchor = '                    if (tagsProcessed >= kMaxChainTags)\n'
assert s.count(anchor) == 1
s = s.replace(anchor, '''                    if (dmaCapture)
                    {
                        const uint8_t marker[] = {0x00, 0x43, 0x42, 0x55, 0x46, 0x00, 0x04, 0x00};
                        static uint32_t captures = 0;
                        if (captures < 8 && std::search(chainBuf.begin(), chainBuf.end(), std::begin(marker), std::end(marker)) != chainBuf.end())
                        {
                            const std::string prefix = std::string(dmaCapture) + ".dma." + std::to_string(captures++);
                            if (FILE *out = std::fopen((prefix + ".txt").c_str(), "w"))
                            {
                                std::fprintf(out, "chcr=%08x bytes=%zu\\n", value, chainBuf.size());
                                for (const auto &span : sourceSpans)
                                    std::fprintf(out, "%08x %08x %08x %08x\\n", span.offset, span.source, span.bytes, span.tag);
                                std::fclose(out);
                            }
                            if (FILE *out = std::fopen((prefix + ".ram").c_str(), "wb"))
                            {
                                std::fwrite(m_rdram, 1, PS2_RAM_SIZE, out);
                                std::fclose(out);
                            }
                            std::fprintf(stderr, "[dma:capture] %s\\n", prefix.c_str());
                        }
                    }

''' + anchor)
p.write_text(s, newline='\n')
print('Added opt-in DMA source capture')
