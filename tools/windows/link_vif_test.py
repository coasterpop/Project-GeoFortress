"""Test-only workaround for raylib/SDL duplicate matrix symbols in the local test executable."""
import pathlib
import subprocess
import os
root = pathlib.Path(__file__).resolve().parents[2]
runtime = root.parent / 'PS2Recomp'
build = runtime / 'out/build-clang'
ninja = r'C:\Program Files\Microsoft Visual Studio\18\Community\Common7\IDE\CommonExtensions\Microsoft\CMake\Ninja\ninja.exe'
commands = subprocess.check_output([ninja, '-C', str(build), '-t', 'commands', 'ps2x_tests'], text=True)
command = commands.splitlines()[-1]
assert '/machine:x64' in command
command = command.replace('/machine:x64', '/machine:x64 /FORCE:MULTIPLE')
result = subprocess.run(command, cwd=build, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
(root / 'generated/test_link.log').write_bytes(result.stdout)
if result.returncode:
    print(result.stdout.decode(errors='replace')[-1500:])
    raise SystemExit(result.returncode)
with (runtime.parent / 'test_vif_direct.log').open('wb') as out:
    env = dict(os.environ, PS2X_VIF1_THREAD='0', PS2X_GS_THREAD='0', PS2X_GS_BACKEND='cpu')
    result = subprocess.run([str(build / 'ps2xTest/ps2x_tests.exe')], cwd=runtime, stdout=out, stderr=subprocess.STDOUT, env=env)
print('test exit', result.returncode)
