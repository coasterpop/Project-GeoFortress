"""Export only this feature over the saved pre-feature working sources."""
from pathlib import Path
import difflib,subprocess
root=Path(__file__).resolve().parents[2]
runtime=root.parent/'PS2Recomp'
vendor=runtime/'out/build-clang/_deps/parallel_gs-src'
saved=root/'generated/resolution_preimages'

def diff(relative,before,after):
    return ''.join(difflib.unified_diff(before.splitlines(True),after.splitlines(True),
        fromfile='a/'+relative if before else '/dev/null',tofile='b/'+relative,n=3))

parts=[]
for path in sorted((saved/'out/build-clang/_deps/parallel_gs-src').rglob('*')):
    if path.is_file():
        relative=path.relative_to(saved/'out/build-clang/_deps/parallel_gs-src').as_posix()
        parts.append(diff(relative,path.read_text(),(vendor/relative).read_text()))
parts.append(diff('gs/shaders/slangmosh.hpp',(saved/'slangmosh.hpp').read_text(),
                  (vendor/'gs/shaders/slangmosh.hpp').read_text()))
(root/'patches/sfexa-resolution-gs.patch').write_text(''.join(parts),encoding='utf-8',newline='\n')

parts=[]
for path in sorted((saved/'ps2xRuntime').rglob('*')):
    if path.is_file():
        relative=path.relative_to(saved).as_posix()
        parts.append(diff(relative,path.read_text(),(runtime/relative).read_text()))
relative='ps2xRuntime/include/runtime/sfexa_graphics_menu.h'
parts.append(diff(relative,'',(runtime/relative).read_text()))
relative='ps2xRuntime/include/sfexa_side_presentation.h'
before=subprocess.run(['git','show','HEAD:tools/windows/sfexa_side_presentation.h'],cwd=root,
                      capture_output=True,text=True,check=True).stdout
parts.append(diff(relative,before,(runtime/relative).read_text()))
(root/'patches/sfexa-resolution-runtime.patch').write_text(''.join(parts),encoding='utf-8',newline='\n')
for name in ['sfexa-resolution-gs.patch','sfexa-resolution-runtime.patch']:
    path=root/'patches'/name
    print(name,path.stat().st_size,'bytes')
