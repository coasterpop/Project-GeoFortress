"""Install patches/sfexa-vu1.patch: VU1 interpreter and recompiled VU1 programs without /fp:fast
(no FMA contraction), applied on top of the PS2Recomp patch set. Idempotent."""
from pathlib import Path
import subprocess

root = Path(__file__).resolve().parents[2]
runtime = root.parent / 'PS2Recomp'
patch = root / 'patches/sfexa-vu1.patch'


def check(*args):
    return subprocess.run(['git', '-C', str(runtime), 'apply', '--check', '--whitespace=nowarn', *args, str(patch)],
                          capture_output=True).returncode == 0


if check('--reverse'):
    print('sfexa: VU1 patch already installed')
elif check():
    subprocess.run(['git', '-C', str(runtime), 'apply', '--whitespace=nowarn', str(patch)], check=True)
    print('sfexa: VU1 patch installed')
else:
    raise SystemExit('ps2xRuntime/CMakeLists.txt differs from both the patch base and the patched file')
