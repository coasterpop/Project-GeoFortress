"""GPT6: captured gameplay glow passes over diagnostic native-density world."""
from pathlib import Path
import json,struct,subprocess,sys,shutil,os,math
import numpy as np
root=Path(__file__).resolve().parents[2];base=root/'generated/production_camera_fixture'
captured=json.loads((root/'generated/game_light_live_25100_gpt6/post_sprites.json').read_text())
alpha_mode='--alpha' in sys.argv[1:]
glow=[h for h in captured if (24747<=h[0]<=24750 if alpha_mode else 24922<=h[0]<=24927)]
if len(glow)!=(4 if alpha_mode else 6):raise ValueError('Unexpected captured post-effect pass count')
prefix='alpha' if alpha_mode else 'light'
def packet(regs):
    data=struct.pack('<QQ',len(regs)|(1<<15)|(1<<60),14)+b''.join(struct.pack('<QQ',v,r) for v,r in regs)
    return struct.pack('<II',2,len(data))+data
def sprite(h):
    meta=h[6];t=int(h[4],16);tw=1<<((t>>26)&15);th=1<<((t>>30)&15)
    regs=[(int(meta[key],16),reg) for key,reg in [('frame',0x4c),('zbuf',0x4e),('test',0x47),('alpha',0x42),('clamp',8),('tex1',0x14)]]
    regs += [(511<<16|415<<48,0x40),(28672|(29440<<32),0x18),(t,6),(int(h[2],16),0)]
    rgba=sum(int(v)<<(8*i) for i,v in enumerate(h[3]))|(0x3f800000<<32)
    regs.append((rgba,1))
    for x,y,u,v in h[5]:
        if not(math.isfinite(u) and math.isfinite(v)):u=v=0
        st=int.from_bytes(struct.pack('<ff',u/tw,v/th),'little')
        regs += [(st,2),(int(28672+x*16)|(int(29440+y*16)<<16),5)]
    return packet(regs)
world=(base/'expanded_copy/gif.bin').read_bytes();world_size=struct.unpack_from('<I',world,4)[0]
copy=world[8+world_size:]
env=os.environ.copy();env.update(PS2X_SIDE_EXPANSION='1',PS2X_SIDE_GS_READY='1',PS2X_WIDESCREEN='0',SFEXA_REPLAY_PATH1_EXPANDED='1',SFEXA_REPLAY_NO_FREEZE_EXPORT='1')
for name,effects in [(prefix+'_control',False),(prefix+'_expanded',True)]:
    out=base/name;out.mkdir(exist_ok=True)
    for file in ('gs_initial.gs','gs_final.gs'):shutil.copyfile(base/'expanded_copy'/file,out/file)
    if alpha_mode:
        # Controlled CLUT alpha: actual TEX0/CBP/CSM, constant128 in every entry.
        # This checks physical source routing independently of scene stencil data.
        freeze=bytearray((out/'gs_initial.gs').read_bytes())
        size=struct.unpack_from('<I',freeze,12)[0];vram=54+size-4194304-84
        cbp=(int(glow[0][4],16)>>37)&16383;page=cbp//32
        freeze[vram+page*8192:vram+(page+2)*8192]=struct.pack('<I',0x80000000)*(16384//4)
        (out/'gs_initial.gs').write_bytes(freeze)
    (out/'gif.bin').write_bytes(world+(b''.join(sprite(h) for h in glow) if effects else b'')+copy)
    subprocess.run([sys.executable,str(root/'tools/windows/make_native_gs_dump.py'),str(out),str(base/(name+'.gs'))],check=True)
    with (base/(name+'.log')).open('w') as log:
        subprocess.run([str(root/'generated/gs_detail_replay/gs_detail_replay.exe'),str(base/(name+'.gs')),str(base/name),'0','0','side-world-pcrtc'],env=env,stdout=log,stderr=subprocess.STDOUT,check=True)
def read(name):return np.fromfile(base/(name+'_0_684x416.rgba'),np.uint8).reshape(416,684,4)[:,:,:3]
a=read(prefix+'_control');b=read(prefix+'_expanded');changed=np.any(a!=b,axis=2)
counts={name:int(changed[:,lo:hi].sum()) for name,lo,hi in [('left',0,86),('center',86,598),('right',598,684)]}
result={'passed':all(v>30000 for v in counts.values()),'changed_pixels':counts,'scope':('Four captured alpha passes with controlled CLUT alpha128' if alpha_mode else 'Six captured glow passes including original formats/blending')+', diagnostic expanded world. No live appearance confirmation.'}
(base/(prefix+'_verification.json')).write_text(json.dumps(result,indent=2));print(json.dumps(result,indent=2))
from PIL import Image
Image.fromarray(b).save(base/(prefix+'_expanded.png'))
raise SystemExit(0 if result['passed'] else 1)
