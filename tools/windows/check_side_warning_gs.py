"""GPT6: expanded segmented surround through production GS; not live Warning."""
from pathlib import Path
import os,struct,subprocess,sys,json,shutil
import numpy as np
root=Path(__file__).resolve().parents[2];folder=root/'generated/production_camera_fixture'
out=folder/'expanded_warning';out.mkdir(exist_ok=True)
source=folder/'expanded_copy'
for name in ('gs_initial.gs','gs_final.gs'):shutil.copyfile(source/name,out/name)
regs=[(1,0x1A),(0x1080068,0x4C),(208|(1<<32),0x4E),(511<<16|415<<48,0x40),
      (28672|(29440<<32),0x18),(0x30000,0x47),(0,0x42),(11,0),(0x3f80000080000080,1)]
for x0,y0,x1,y1 in ((0,0,512,16),(0,400,512,416),(0,16,16,400),(496,16,512,400)):
    for x,y in ((x0,y0),(x1,y0),(x0,y1),(x0,y1),(x1,y0),(x1,y1)):
        # Same fixed-point affine expansion as the verified caller-gated override.
        xx=(x*16*684)//512+28672-86*16
        regs.append((xx|((29440+y*16)<<16),5))
payload=struct.pack('<QQ',len(regs)|(1<<15)|(1<<60),14)+b''.join(struct.pack('<QQ',v,r) for v,r in regs)
(out/'gif.bin').write_bytes((source/'gif.bin').read_bytes()+struct.pack('<II',3,len(payload))+payload)
dump=folder/'expanded_warning.gs'
subprocess.run([sys.executable,str(root/'tools/windows/make_native_gs_dump.py'),str(out),str(dump)],check=True)
env=os.environ.copy();env.update(PS2X_SIDE_EXPANSION='1',PS2X_SIDE_GS_READY='1',PS2X_WIDESCREEN='0',SFEXA_REPLAY_PATH1_EXPANDED='1')
with (folder/'warning_replay.log').open('w') as log:
    subprocess.run([str(root/'generated/gs_detail_replay/gs_detail_replay.exe'),str(dump),str(folder/'expanded_warning'),'0','0','side-world-pcrtc'],env=env,stdout=log,stderr=subprocess.STDOUT,check=True)
pixels=np.fromfile(folder/'expanded_warning_0_684x416.rgba',np.uint8).reshape(416,684,4)[:,:,:3]
original=np.fromfile(folder/'expanded_copy_0_684x416.rgba',np.uint8).reshape(416,684,4)[:,:,:3]
red=np.array([128,0,0],np.uint8)
checks={'top_full_width':bool(np.all(pixels[:16]==red)),
        'bottom_full_width':bool(np.all(pixels[400:]==red)),
        'left_full_height':bool(np.all(pixels[:,:18]==red)),
        'right_full_height':bool(np.all(pixels[:,-18:]==red)),
        'center_unchanged':bool(np.array_equal(pixels[16:400,24:660],original[16:400,24:660]))}
result={'passed':all(checks.values()),'checks':checks,'scope':'Synthetic four-segment red surround after expanded world. Does not verify real Warning state/texture/animation or guest override execution.'}
(folder/'warning_verification.json').write_text(json.dumps(result,indent=2));print(json.dumps(result,indent=2))
raise SystemExit(0 if result['passed'] else 1)
