"""Retain new VU images and rebuild coverage after the owning runner exits."""
import argparse
import os
import ctypes
import msvcrt
from pathlib import Path
import subprocess
import sys
import time

from expand_vu_overlays import ROOT, image_hash
from vu1_coverage_report import update_report

RESTART_EXIT_CODE = 75


def retain(source):
    data = source.read_bytes()
    if len(data) != 16384 or source.stem != 'vu1_' + image_hash(data):
        return False
    destination = ROOT / 'game/vu1' / source.name
    destination.parent.mkdir(parents=True, exist_ok=True)
    if destination.exists():
        if destination.read_bytes() != data:
            raise ValueError(f'Image identity collision: {source.name}')
        return False
    destination.write_bytes(data)
    print(f'[vu-auto] retained {source.name}; queued for next runner build', flush=True)
    return True


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('pid', type=int)
    args = parser.parse_args()
    # A single coverage watcher owns the build queue. This file remains local/ignored.
    lock = (ROOT / 'generated/vu_coverage.lock').open('a+b')
    lock.seek(0)
    if not lock.read(1):
        lock.write(b'0')
        lock.flush()
    lock.seek(0)
    try:
        msvcrt.locking(lock.fileno(), msvcrt.LK_NBLCK, 1)
    except OSError:
        raise RuntimeError('Another VU coverage watcher owns the queue')
    kernel = ctypes.WinDLL('kernel32', use_last_error=True)
    kernel.OpenProcess.argtypes = [ctypes.c_uint32, ctypes.c_int, ctypes.c_uint32]
    kernel.OpenProcess.restype = ctypes.c_void_p
    kernel.WaitForSingleObject.argtypes = [ctypes.c_void_p, ctypes.c_uint32]
    kernel.WaitForSingleObject.restype = ctypes.c_uint32
    kernel.CloseHandle.argtypes = [ctypes.c_void_p]
    kernel.GetExitCodeProcess.argtypes = [ctypes.c_void_p, ctypes.POINTER(ctypes.c_uint32)]
    kernel.GetExitCodeProcess.restype = ctypes.c_int
    handle = kernel.OpenProcess(0x101000, False, args.pid)  # SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION
    if not handle:
        raise ctypes.WinError(ctypes.get_last_error())
    print(f'[vu-auto] watching runner pid={args.pid}', flush=True)
    seen = {}
    failed = False
    dirty = False
    try:
        while True:
            exited = kernel.WaitForSingleObject(handle, 0)
            if exited not in (0, 258):
                raise ctypes.WinError(ctypes.get_last_error())
            for source in sorted((ROOT / 'generated/vu1_profile').glob('vu1_*.bin')):
                stamp = (source.stat().st_mtime_ns, source.stat().st_size)
                if seen.get(source) == stamp:
                    continue
                # Ignore incomplete files; retry them on the next pass.
                if stamp[1] != 16384:
                    continue
                data = source.read_bytes()
                if source.stem != 'vu1_' + image_hash(data):
                    continue
                dirty |= retain(source)
                seen[source] = stamp
                target = ROOT / 'generated' / (source.stem + '.cpp')
                if not target.exists():
                    dirty = True
                    # Generate this exact image immediately, with low CPU priority.
                    code = subprocess.call([sys.executable, str(ROOT / 'tools/vu1recomp/vu1recomp.py'),
                                            str(ROOT / 'generated'), str(source)],
                                           creationflags=subprocess.CREATE_NO_WINDOW |
                                           subprocess.BELOW_NORMAL_PRIORITY_CLASS)
                    failed |= bool(code)
            if exited == 0:
                exit_code = ctypes.c_uint32()
                if not kernel.GetExitCodeProcess(handle, ctypes.byref(exit_code)):
                    raise ctypes.WinError(ctypes.get_last_error())
                restart = exit_code.value == RESTART_EXIT_CODE
                break
            time.sleep(2)
    finally:
        kernel.CloseHandle(handle)
    if failed:
        raise RuntimeError('VU generation failed; runner rebuild withheld, see log')
    if not dirty:
        update_report()
        print('[vu-auto] no new coverage; rebuild unnecessary', flush=True)
        if not restart:
            return
    else:
        print('[vu-auto] runner exited; building retained exact coverage', flush=True)
        result = subprocess.call(['cmd', '/c', str(ROOT / 'tools/windows/build_blockers_local.cmd'), '--no-run'],
                                 cwd=ROOT, creationflags=subprocess.CREATE_NEW_CONSOLE |
                                 subprocess.BELOW_NORMAL_PRIORITY_CLASS)
        print(f'[vu-auto] build exit={result}', flush=True)
        if result:
            sys.exit(result)
    # Release queue ownership before the new launch starts its own watcher.
    lock.close()
    if restart:
        print('[vu-auto] restarting runner at the title screen', flush=True)
        sys.exit(subprocess.call(['cmd', '/d', '/c', str(ROOT / 'tools/windows/run_current.bat')],
                                 cwd=ROOT, creationflags=subprocess.CREATE_NO_WINDOW))
    tag = time.strftime('vu_auto_%Y%m%d_%H%M%S')
    print(f'[vu-auto] starting rebuilt runner tag={tag}', flush=True)
    result = subprocess.call(['powershell', '-NoProfile', '-ExecutionPolicy', 'Bypass',
                              '-File', str(ROOT / 'tools/windows/check_blockers_local.ps1'),
                              '-SideExpansion', '-KeepCards', '-Tag', tag,
                              *(['-Progressive'] if os.environ.get('PS2X_PROGRESSIVE_TEST') == '1' else [])],
                             cwd=ROOT, creationflags=subprocess.CREATE_NO_WINDOW)
    sys.exit(result)


if __name__ == '__main__':
    main()
