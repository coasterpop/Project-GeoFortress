"""GPT6: captured PRIM44 fade state over the expanded-world GS fixture."""
from pathlib import Path
import json, os, shutil, struct, subprocess, sys
import numpy as np

root = Path(__file__).resolve().parents[2]
base = root / 'generated/production_camera_fixture'
source = base / 'expanded_copy'
world = (source / 'gif.bin').read_bytes()
world_size = struct.unpack_from('<I', world, 4)[0]
copy = world[8 + world_size:]
env = os.environ.copy()
env.update(PS2X_SIDE_EXPANSION='1', PS2X_SIDE_GS_READY='1', PS2X_WIDESCREEN='0',
           SFEXA_REPLAY_PATH1_EXPANDED='1', SFEXA_REPLAY_NO_FREEZE_EXPORT='1')

def packet(regs):
    payload = struct.pack('<QQ', len(regs) | (1 << 15) | (1 << 60), 14)
    payload += b''.join(struct.pack('<QQ', v, r) for v, r in regs)
    return struct.pack('<II', 2, len(payload)) + payload

def fade(alpha):
    # Actual transition capture: two PRIM44 triangles, ALPHA44, TEST3800D.
    regs = [(1, 0x1a), (0xff00000000080000, 0x4c), (0x1010000d0, 0x4e),
            (511 << 16 | 415 << 48, 0x40), (28672 | 29440 << 32, 0x18),
            (0x8000000044, 0x42), (0x3800d, 0x47), (0x44, 0),
            ((0x3f800000 << 32) | (alpha << 24), 1)]
    for x, y in [(0, 0), (0, 416), (512, 0), (512, 416)]:
        regs.append(((28672 + x * 16) | ((29440 + y * 16) << 16), 5))
    return packet(regs)

images = {}
for alpha in (0, 64, 128):
    name = 'transition_' + str(alpha)
    out = base / name
    out.mkdir(exist_ok=True)
    for f in ('gs_initial.gs', 'gs_final.gs'):
        shutil.copyfile(source / f, out / f)
    (out / 'gif.bin').write_bytes(world + fade(alpha) + copy)
    dump = base / (name + '.gs')
    subprocess.run([sys.executable, str(root / 'tools/windows/make_native_gs_dump.py'),
                    str(out), str(dump)], check=True)
    with (base / (name + '.log')).open('w') as log:
        subprocess.run([str(root / 'generated/gs_detail_replay/gs_detail_replay.exe'),
                        str(dump), str(base / name), '0', '0', 'side-world-pcrtc'],
                       env=env, stdout=log, stderr=subprocess.STDOUT, check=True)
    images[alpha] = np.fromfile(base / (name + '_0_684x416.rgba'), np.uint8).reshape(416, 684, 4)[:, :, :3]

results = {}
for name, lo, hi in [('left', 0, 86), ('center', 86, 598), ('right', 598, 684)]:
    original = images[0][:, lo:hi].astype(np.int16)
    half = images[64][:, lo:hi].astype(np.int16)
    black = images[128][:, lo:hi]
    error = np.abs(half * 2 - original)
    results[name] = {'baseline_max': int(original.max()), 'black_max': int(black.max()),
                     'half_error_max': int(error.max())}
passed = all(v['baseline_max'] > 0 and v['black_max'] == 0 and v['half_error_max'] <= 2
             for v in results.values())
def render_extra(name, commands):
    out = base / name
    out.mkdir(exist_ok=True)
    for f in ('gs_initial.gs', 'gs_final.gs'):
        shutil.copyfile(source / f, out / f)
    (out / 'gif.bin').write_bytes(world + commands + copy)
    dump = base / (name + '.gs')
    subprocess.run([sys.executable, str(root / 'tools/windows/make_native_gs_dump.py'), str(out), str(dump)], check=True)
    with (base / (name + '.log')).open('w') as log:
        subprocess.run([str(root / 'generated/gs_detail_replay/gs_detail_replay.exe'), str(dump), str(base / name),
                        '0', '0', 'side-world-pcrtc'], env=env, stdout=log, stderr=subprocess.STDOUT, check=True)
    return np.fromfile(base / (name + '_0_684x416.rgba'), np.uint8).reshape(416, 684, 4)[:, :, :3]

# The normal world fixture already copied color0 to display104. Clear color0,
# then restore it from104 using the captured triangle path. Stale side pixels
# or using the canonical source instead of the coherent host source must fail.
regs = [(1, 0x1a), (0xff00000000080000, 0x4c), (0x1010000d0, 0x4e),
        (511 << 16 | 415 << 48, 0x40), (28672 | 29440 << 32, 0x18),
        (0x30000, 0x47), (0, 0x42), (6, 0), (0x3f80000000000000, 1),
        (28672 | 29440 << 16, 5), ((28672 + 512*16) | (29440 + 416*16) << 16, 5),
        (0x264120d00, 6), (0x60, 0x14), (5, 8), (0x3000d, 0x47),
        (0x8000000044, 0x42), (0x5c, 0), (0x3f80000080808080, 1)]
for x, y in [(0, 0), (512, 0), (0, 416), (512, 416)]:
    st = int.from_bytes(struct.pack('<ff', x/512., y/512.), 'little')
    regs += [(st, 2), ((28672+x*16) | ((29440+y*16) << 16), 5)]
restored = render_extra('transition_restore', packet(regs))
restore_error = int(np.abs(restored.astype(np.int16)-images[0].astype(np.int16)).max())

# Captured PRIM4C color transition state; opaque white makes missing coverage
# unambiguous on all columns. Original per-vertex color/Y is otherwise retained.
regs = [(1, 0x1a), (0xff00000000080000, 0x4c), (0x1010000d0, 0x4e),
        (511 << 16 | 415 << 48, 0x40), (28672 | 29440 << 32, 0x18),
        (0x8000000044, 0x42), (0x5000d, 0x47), (0x4c, 0), (0x3f80000080ffffff, 1)]
for x, y in [(0, 0), (512, 0), (0, 416), (512, 416)]:
    regs.append(((28672+x*16) | ((29440+y*16) << 16) | (0xffffff << 32), 5))
colored = render_extra('transition_color', packet(regs))
color_min = int(colored.min())
passed = passed and restore_error <= 1 and color_min == 255
result = {'passed': passed, 'regions': results, 'restore_error_max': restore_error, 'opaque_color_min': color_min,
          'scope': 'Captured transition GS state on diagnostic expanded world; live route acceptance separate.'}
(base / 'transition_verification.json').write_text(json.dumps(result, indent=2))
print(json.dumps(result, indent=2))
raise SystemExit(0 if passed else 1)
