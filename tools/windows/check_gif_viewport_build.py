"""GPT6: compile changed runtime translation units and execute the real arbiter test."""
from pathlib import Path
import json
import re
import subprocess
import sys

root=Path(__file__).resolve().parents[2]
runtime=root.parent/'PS2Recomp/ps2xRuntime'
build=root.parent/'PS2Recomp/out/build-clang'
work=root/'generated/gif_viewport_metadata_check';work.mkdir(exist_ok=True)
entries=json.loads((build/'compile_commands.json').read_text())
for filename in ('ps2_gif_arbiter.cpp','gs_frontend.cpp','gs_parallel_backend.cpp',
                 'ps2_memory.cpp','ps2_runtime.cpp','ps2_vu1_core.cpp'):
    if '--test-only' in sys.argv:
        if not (work/(filename+'.obj')).exists():raise ValueError('Missing compiled runtime object')
        continue
    entry=next(e for e in entries if e['file'].endswith('/'+filename))
    command=entry['command']
    command,count=re.subn(r'/Fo\S+',lambda _: '/Fo'+str(work/(filename+'.obj')),command)
    if count!=1:raise ValueError('Unknown object output syntax')
    command=re.sub(r'/Fd\S+',lambda _: '/Fd'+str(work/'metadata.pdb'),command)
    print('Compiling',filename,flush=True)
    subprocess.run(command,cwd=entry['directory'],check=True)
subprocess.run(['clang-cl','/nologo','/EHsc','/std:c++20','/MD','/O2','/c',
                '/I'+str(runtime/'include'),str(root/'tools/windows/test_gif_viewport_metadata.cpp'),
                '/Fo'+str(work/'test.obj')],check=True)
subprocess.run(['clang-cl','/nologo',str(work/'test.obj'),str(work/'ps2_gif_arbiter.cpp.obj'),
                '/Fe'+str(work/'test.exe')],check=True)
subprocess.run([str(work/'test.exe')],check=True)
(work/'passed.txt').write_text('GPT6: six actual runtime translation units compile; real arbiter snapshot/queue test passes. Full runner and real asynchronous GS execution not validated yet.\n')
