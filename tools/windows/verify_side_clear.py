"""GPT6: lower-Z second scene must replace both side color AND side depth."""
from pathlib import Path
import argparse
import json
import numpy as np

if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('folder',type=Path)
    folder=parser.parse_args().folder
    def read(name,width):return np.frombuffer((folder/name).read_bytes(),np.uint8).reshape(416,width,4)[:,:,:3]
    native=read('native_clear_0_512x416.rgba',512)
    expanded=read('expanded_clear_0_684x416.rgba',684)
    expected=np.array([0x50,0xD0,0],np.uint8)
    checks={'native_second_scene_color':bool(np.all(native==expected)),
            'canonical_center_unchanged':bool(np.array_equal(native,expanded[:,86:598])),
            'both_sides_replaced_after_depth_clear':bool(np.all(expanded==expected))}
    result={'diagnostic_only':True,'passed':all(checks.values()),'checks':checks,
            'scope':'Synthetic high-Z scene, clear, lower-Z scene, framebuffer copy; does not validate warning waves or partial fullscreen effects.'}
    (folder/'clear_verification.json').write_text(json.dumps(result,indent=2));print(json.dumps(result,indent=2))
    raise SystemExit(0 if result['passed'] else 1)
