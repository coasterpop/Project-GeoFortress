"""patches/sfexa-host-registers.patch: GSRasterBackend::WriteRegistersRaw, a run of GS register writes built
on the host (native draw path: the engine's draw list translated without VIF1 / VU1 / GIF packets), with the
VU viewport the side expansion needs, under one backend lock.

usage: python export_host_registers_patch.py [--apply] [PS2Recomp root]
  --apply: insert the code into the tree (after the rest of the chain) before exporting.
The base of the patch is each file with the inserted blocks taken out, so it applies after the chain."""
import difflib, os, sys

args = [a for a in sys.argv[1:] if a != "--apply"]
APPLY = "--apply" in sys.argv
ROOT = args[0] if args else r"C:\sfexa\PS2Recomp"
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "patches", "sfexa-host-registers.patch")

# (file, anchor line the block goes after, block lines)
EDITS = [
    ("ps2xRuntime/include/runtime/gs/gs_backend.h",
     "struct GSDebugSnapshot;",
     ["",
      "// One GS register write built on the host (address, 64-bit value).",
      "struct GsRegisterWrite",
      "{",
      "    uint8_t addr;",
      "    uint64_t value;",
      "};"]),
    ("ps2xRuntime/include/runtime/gs/gs_backend.h",
     "    virtual void WriteRegisterRaw(uint8_t, uint64_t) {}",
     ["    // A run of host-built register writes in order (the native draw path); viewport: the VU viewport rows the",
      "    // writes were computed with (PATH1 provenance for the side expansion).",
      "    virtual void WriteRegistersRaw(const GsRegisterWrite *writes, uint32_t count, const GsPacketViewport &)",
      "    {",
      "        for (uint32_t i = 0; i < count; ++i)",
      "            WriteRegisterRaw(writes[i].addr, writes[i].value);",
      "    }"]),
    ("ps2xRuntime/src/lib/gs/native/gs_native_backend.cpp",
     "        void Submit(const GSPrimitiveBatch &) override { throw std::logic_error(\"gs-native received a CPU primitive batch\"); }",
     None),  # placeholder, replaced below (block goes before the anchor)
    ("ps2xRuntime/src/lib/gs/gs_parallel_backend.cpp",
     "        void WriteRegisterRaw(uint8_t addr, uint64_t value) override",
     None),
    ("ps2xRuntime/src/lib/gs/gs_workload_recorder.cpp",
     "        void ReadRegisterState(GSDebugSnapshot &s) const override { m_inner->ReadRegisterState(s); }",
     None),
]

BEFORE = {
    "ps2xRuntime/src/lib/gs/native/gs_native_backend.cpp": [
        "        void WriteRegistersRaw(const GsRegisterWrite *writes, uint32_t count, const GsPacketViewport &viewport) override",
        "        {",
        "            std::lock_guard<BackendLock> lock(mutex);",
        "            if (!writes || !count)",
        "                return;",
        "            SfexaSideRaster::PacketScope sidePacket(1, viewport);",
        "            const uint64_t t0 = __rdtsc();",
        "            ++stats.packets;",
        "            for (uint32_t i = 0; i < count; ++i)",
        "            {",
        "                const uint8_t addr = writes[i].addr;",
        "                if (addr < 0x59)",
        "                    writeRegister(addr, writes[i].value);",
        "                else",
        "                    WriteRegisterRaw(addr, writes[i].value);",
        "            }",
        "            stats.gifTicks += __rdtsc() - t0;",
        "        }",
        ""],
    "ps2xRuntime/src/lib/gs/gs_parallel_backend.cpp": [
        "        void WriteRegistersRaw(const GsRegisterWrite *writes, uint32_t count, const GsPacketViewport &viewport) override",
        "        {",
        "            Lock lock(mutex);",
        "            SfexaSideRaster::PacketScope sidePacket(1, viewport);",
        "            for (uint32_t i = 0; i < count; ++i)",
        "                WriteRegisterRaw(writes[i].addr, writes[i].value);",
        "        }",
        ""],
    "ps2xRuntime/src/lib/gs/gs_workload_recorder.cpp": [
        "        void WriteRegistersRaw(const GsRegisterWrite *writes, uint32_t count, const GsPacketViewport &viewport) override",
        "        {",
        "            for (uint32_t i = 0; i < count; ++i)",
        "                record(gwl::Rec::Register, writes[i].addr, 0, &writes[i].value, 8);",
        "            m_inner->WriteRegistersRaw(writes, count, viewport);",
        "        }",
        ""],
}

files = {}
for rel, anchor, block in EDITS:
    if rel not in files:
        text = open(os.path.join(ROOT, rel), "rb").read().decode()
        files[rel] = {"nl": "\r\n" if "\r\n" in text else "\n", "new": text, "blocks": []}
    f = files[rel]
    nl = f["nl"]
    if block is None:
        ins = nl.join(BEFORE[rel]) + nl
        before, after = ins + anchor, anchor
    else:
        ins = nl + nl.join(block)
        before, after = anchor + ins, anchor
    f["blocks"].append((before, after))
    if before in f["new"]:
        continue
    assert f["new"].count(anchor) == 1, (rel, anchor)
    if not APPLY:
        raise SystemExit("not applied yet: %s (run with --apply)" % rel)
    f["new"] = f["new"].replace(anchor, before, 1)
for f in files.values():
    old = f["new"]
    for before, after in f["blocks"]:
        assert old.count(before) == 1
        old = old.replace(before, after, 1)
    f["old"] = old

out = []
for rel, f in files.items():
    if APPLY:
        open(os.path.join(ROOT, rel), "wb").write(f["new"].encode())
    old, new = f["old"], f["new"]
    assert old != new, rel
    diff = difflib.unified_diff(old.splitlines(True), new.splitlines(True), "a/" + rel, "b/" + rel)
    out.append("diff --git a/%s b/%s\n" % (rel, rel) + "".join(diff))
open(OUT, "w", newline="").write("".join(out))
print("wrote", os.path.normpath(OUT))
