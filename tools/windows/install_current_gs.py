"""GPT6: install the single current native-density GS implementation."""
from pathlib import Path
import subprocess

root=Path(__file__).resolve().parents[2]
runtime=root.parent/'PS2Recomp'
build=runtime/'out/build-clang'
vendor=build/'_deps/parallel_gs-src'
patch=root/'patches/sfexa-side-gs.patch'
if not (vendor/'.git').exists():
    subprocess.run(['cmake','-S',str(runtime),'-B',str(build)],check=True)
def check(*args):
    return subprocess.run(['git','-C',str(vendor),'apply','--check',*args,str(patch)],capture_output=True).returncode==0
if check('--reverse'):
    print('GPT6: current GS patch already installed')
elif check():
    subprocess.run(['git','-C',str(vendor),'apply','--whitespace=nowarn',str(patch)],check=True)
else:
    raise RuntimeError('GS sources differ from both pinned base and current patch; refusing overwrite')
# CMake regenerates the active transfer-tail translation unit from vendor sources.
subprocess.run(['cmake','-S',str(runtime),'-B',str(build)],check=True)
