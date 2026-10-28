"""GPT6: build a small offline renderer against existing GS libraries."""
from pathlib import Path
import json,re,subprocess,sys,shutil
root=Path(__file__).resolve().parents[2]
build=root.parent/'PS2Recomp/out/build-clang'
entries=json.loads((build/'compile_commands.json').read_text())
cmd=next(x['command'] for x in entries if x['file'].endswith('gs_parallel_backend.cpp'))
includes=[s.replace('\\\\','\\') for s in re.findall(r'-I(\S+)',cmd)]
vendor=build/'_deps/parallel_gs-src'
includes.append(str(vendor/'dump'))
includes.append(str(root/'tools/windows'))
work=root/'generated/gs_detail_replay';work.mkdir(parents=True,exist_ok=True)
objects=[]
sources=[root/'tools/windows/gs_detail_replay.cpp',vendor/'dump/gs_dump_parser.cpp']
if '--feedback-test' in sys.argv[1:]:
    work=root/'generated/side_feedback_test';work.mkdir(exist_ok=True)
    sources[0]=root/'tools/windows/test_side_feedback.cpp'
parser=(vendor/'dump/gs_dump_parser.cpp').read_text()
call='iface->gif_transfer(path, gif_tag_buffer.data(), size);'
if parser.count(call)!=1:raise ValueError('Diagnostic parser transfer context changed')
parser='#include "sfexa_side_raster.h"\n#include <cstdlib>\n'+parser.replace(call,
    '{ const char *v=std::getenv("SFEXA_REPLAY_PATH1_EXPANDED");\n'
    'if(v && v[0]==\'1\') SfexaSideRaster::packet()=path==1 ? SfexaSideRaster::Packet{1,{342.f,-208.f,2134.f,2048.f},true} : SfexaSideRaster::Packet{};\n'
    +call+' }')
customParser=work/'gs_dump_parser.cpp';customParser.write_text(parser,newline='\n')
sources[1]=customParser
for source in sources:
    obj=work/(source.stem+'.obj');objects.append(str(obj))
    subprocess.run(['clang-cl','/nologo','/std:c++20','/EHsc','/MD','/O2','/DGRANITE_SHIPPING',
                    *['/I'+p for p in includes],'/c',str(source),'/Fo'+str(obj)],check=True)
libs=[build/'_deps/parallel_gs-build'/p for p in ['gs/parallel-gs.lib',
    'Granite/vulkan/granite-vulkan.lib','Granite/third_party/granite-volk.lib',
    'Granite/util/granite-util.lib','Granite/math/granite-math.lib']]
objects.append(str(build/'ps2xRuntime/CMakeFiles/ps2_runtime.dir/src/lib/gs/ps2_gs_memory.cpp.obj'))
subprocess.run(['lld-link','/out:'+str(work/'gs_detail_replay.exe'),*objects,*map(str,libs),
    'kernel32.lib','user32.lib','gdi32.lib','ole32.lib','advapi32.lib','shell32.lib','winmm.lib'],check=True)
