"""Compile staged runtime changes with original flags; never replace the runner."""
from pathlib import Path
import ctypes,json,subprocess

root=Path(__file__).resolve().parents[2]
build=root.parent/'PS2Recomp/out/build-clang'
work=root/'generated/gs_interop_fix'
entries=json.loads((build/'compile_commands.json').read_text())
shell32=ctypes.WinDLL('shell32');kernel32=ctypes.WinDLL('kernel32')
shell32.CommandLineToArgvW.argtypes=[ctypes.c_wchar_p,ctypes.POINTER(ctypes.c_int)]
shell32.CommandLineToArgvW.restype=ctypes.POINTER(ctypes.c_wchar_p)
kernel32.LocalFree.argtypes=[ctypes.c_void_p]
def arguments(command):
    count=ctypes.c_int();pointer=shell32.CommandLineToArgvW(command,ctypes.byref(count))
    if not pointer:raise OSError('CommandLineToArgvW failed')
    try:return [pointer[i] for i in range(count.value)]
    finally:kernel32.LocalFree(pointer)
for name in ('gs_gl_interop','ps2_runtime'):
    entry=next(x for x in entries if x['file'].replace('\\','/').endswith('/'+name+'.cpp'))
    original=Path(entry['file']);staged=work/(name+'.fixed.cpp')
    if not staged.is_file():raise RuntimeError('Stage source before compiling')
    args=arguments(entry['command']);foundSource=False;foundObject=False
    for i,arg in enumerate(args):
        if arg.lower().startswith('/fo'):
            args[i]='/Fo'+str(work/(name+'.obj'));foundObject=True
        elif arg.lower().startswith('/fd'):
            args[i]='/Fd'+str(work/(name+'.pdb'))
        elif arg.replace('\\','/').lower()==str(original).replace('\\','/').lower():
            args[i]=str(staged);foundSource=True
    if not foundSource or not foundObject:raise RuntimeError('Compile command layout changed')
    args.insert(1,'/I'+str(original.parent))
    print('Compiling staged',name,flush=True)
    subprocess.run(args,cwd=entry['directory'],check=True)
print('Staged runtime objects compiled; runtime source, executable and launcher unchanged')
