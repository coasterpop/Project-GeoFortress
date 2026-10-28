"""Ask the same compiler/build flags for PS2Memory field offsets; no runner edits."""
import json
import pathlib
import subprocess

project = pathlib.Path(__file__).resolve().parents[2]
build = project.parent / 'PS2Recomp/out/build-clang'
entries = json.loads((build / 'compile_commands.json').read_text())
entry = next(e for e in entries if e['file'].endswith('ps2_memory.cpp'))
command = entry['command'].replace(' -- ', ' /Y- /Zs /clang:-Xclang /clang:-fdump-record-layouts -- ')
result = subprocess.run(command, cwd=build, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
(project / 'generated/memory_layout.txt').write_bytes(result.stdout)
lines = result.stdout.decode(errors='replace').splitlines()
active = False
for line in lines:
    if '| class PS2Memory' in line:
        active = True
    if active and any(s in line for s in ('m_rdram', 'm_path2Cut', 'm_vif1Stalled', 'vif1_regs', 'sizeof=')):
        print(line)
    if active and 'sizeof=' in line:
        break
raise SystemExit(result.returncode)
