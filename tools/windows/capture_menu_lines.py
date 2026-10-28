"""GPT6: preserve Start-wheel evidence without sending game input or stopping it."""
import argparse
import ctypes
import json
from pathlib import Path
import shutil
import time

from PIL import Image, ImageChops, ImageStat


def wheel_signature(path):
    # Ring edges are stable while icons/selection/background can animate.
    with Image.open(path) as image:
        image = image.convert('L').resize((960, 513))
        return [image.crop(box) for box in
                [(441, 70, 516, 84), (335, 182, 347, 219),
                 (611, 182, 623, 219), (453, 324, 508, 335)]]


def capture(control, name, alive, timeout=8):
    target = control / (name + '.bin' if name != 'shot' else 'shot.png')
    before = target.stat().st_mtime_ns if target.exists() else 0
    (control / (name + '.req')).touch()
    until = time.monotonic() + timeout
    while alive() and time.monotonic() < until:
        if target.exists() and target.stat().st_mtime_ns > before:
            # Control writer publishes files in-place; wait for a stable size.
            size = target.stat().st_size
            time.sleep(0.15)
            if size and target.stat().st_size == size:
                return target
        time.sleep(0.1)
    raise TimeoutError(name + ' control capture did not complete')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('pid', type=int)
    args = parser.parse_args()
    root = Path(__file__).resolve().parents[2]
    control = root / 'generated/ctl_blockers'
    reference = wheel_signature(root / 'generated/hud_menu_wave_bands_gpt6.png')
    kernel = ctypes.WinDLL('kernel32', use_last_error=True)
    kernel.OpenProcess.restype = ctypes.c_void_p
    kernel.WaitForSingleObject.argtypes = [ctypes.c_void_p, ctypes.c_uint32]
    kernel.CloseHandle.argtypes = [ctypes.c_void_p]
    handle = kernel.OpenProcess(0x100000, False, args.pid)  # SYNCHRONIZE only
    if not handle:
        raise ctypes.WinError(ctypes.get_last_error())
    alive = lambda: kernel.WaitForSingleObject(handle, 0) == 258
    try:
        while alive():
            shot = capture(control, 'shot', alive)
            signature = wheel_signature(shot)
            errors = [ImageStat.Stat(ImageChops.difference(a, b)).mean[0]
                      for a, b in zip(reference, signature)]
            if max(errors) < 28 and sum(errors) / len(errors) < 19:
                prefix = root / 'generated' / ('menu_lines_' + time.strftime('%Y%m%d_%H%M%S') + '_gpt6')
                shutil.copyfile(shot, str(prefix) + '.before.png')
                gif = capture(control, 'gif', alive)
                shutil.copyfile(gif, str(prefix) + '.gif.bin')
                shutil.copyfile(control / 'vram.bin', str(prefix) + '.vram.bin')
                ram = capture(control, 'ram', alive)
                shutil.copyfile(ram, str(prefix) + '.ram.bin')
                shot = capture(control, 'shot', alive)
                shutil.copyfile(shot, str(prefix) + '.after.png')
                # GIF/VRAM share the runtime capture boundary; RAM and screenshots
                # bracket it, and are explicitly not claimed to be one frame.
                Path(str(prefix) + '.json').write_text(json.dumps({
                    'pid': args.pid, 'ring_difference': errors,
                    'timing': 'GIF and initial VRAM paired; RAM and shots adjacent',
                }, indent=2))
                print('Captured Start wheel:', prefix, flush=True)
                return
            time.sleep(5)
    finally:
        kernel.CloseHandle(handle)


if __name__ == '__main__':
    main()
