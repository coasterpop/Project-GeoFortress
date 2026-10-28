"""Refresh only the four affected sections of sfexa-runtime.patch."""
import difflib
import pathlib
import re
import shutil
import subprocess

root = pathlib.Path(__file__).resolve().parents[2]
runtime = root.parent / 'PS2Recomp'
patch_path = root / 'patches/sfexa-runtime.patch'
before = root / 'generated/vif_direct_before'
base = root / 'generated/vif_direct_base'
paths = [p.relative_to(before).as_posix() for p in before.rglob('*') if p.is_file()]
original = root / 'generated/vif_direct_original.patch'
if not original.exists():
    original.write_bytes(subprocess.check_output(['git', 'show', 'HEAD:patches/sfexa-runtime.patch'], cwd=root))
for name in paths:
    dest = base / name
    dest.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(before / name, dest)
subprocess.run(['git', 'apply', '--reverse', '--unsafe-paths', '--whitespace=nowarn',
                '--directory=generated/vif_direct_base', *['--include=generated/vif_direct_base/' + p for p in paths],
                str(original)], cwd=root, check=True)
patch = original.read_text()
for name in paths:
    old = (base / name).read_text().splitlines(keepends=True)
    new = (runtime / name).read_text().splitlines(keepends=True)
    section = 'diff --git a/' + name + ' b/' + name + '\n'
    section += ''.join(difflib.unified_diff(old, new, fromfile='a/' + name, tofile='b/' + name))
    pattern = r'^diff --git a/' + re.escape(name) + r' b/[^\n]+\n.*?(?=^diff --git |\Z)'
    patch, count = re.subn(pattern, lambda _: section, patch, flags=re.M | re.S)
    assert count == 1, (name, count)
patch_path.write_text(patch, newline='\n')
print('Updated', len(paths), 'runtime patch sections')
verify = root / 'generated/vif_direct_verify'
for name in paths:
    dest = verify / name
    dest.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(base / name, dest)
subprocess.run(['git', 'apply', '--unsafe-paths', '--whitespace=nowarn',
                '--directory=generated/vif_direct_verify',
                *['--include=generated/vif_direct_verify/' + p for p in paths], str(patch_path)], cwd=root, check=True)
for name in paths:
    assert (verify / name).read_text() == (runtime / name).read_text(), name
print('Verified: patch reconstructs all four modified files exactly')
