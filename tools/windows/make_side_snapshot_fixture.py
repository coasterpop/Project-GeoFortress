"""GPT6: world -> display copy -> reduced snapshot -> menu grid regression."""
from pathlib import Path
import struct,shutil
root=Path(__file__).resolve().parents[2]
base=root/'generated/production_camera_fixture'
def packet(regs):
    data=struct.pack('<QQ',len(regs)|(1<<15)|(1<<60),14)
    data+=b''.join(struct.pack('<QQ',v,r) for v,r in regs)
    return struct.pack('<II',3,len(data))+data
def st(s,t):return int.from_bytes(struct.pack('<ff',s,t),'little')
def xy(x,y):return int(28672+x*16)|(int(29440+y*16)<<16)
for kind in ('native','expanded'):
    source=base/(kind+'_copy');out=base/(kind+'_snapshot');out.mkdir(exist_ok=True)
    for name in ('gs_initial.gs','gs_final.gs'):shutil.copyfile(source/name,out/name)
    # Actual28BCA0 passes a3=0 to28A100: target FRAME is CT32, later read as CT24.
    regs=[(1,0x1A),(504|(2<<16),0x4C),(208|(1<<32),0x4E),
          (127<<16|127<<48,0x40),(28672|(29440<<32),0x18),
          (0x264120d00,6),(0x60,0x14),(5,8),(0x30000,0x47),(0,0x42),(0x5e,0),
          (0x3f80000080808080,1),(st(.5/512,.5/512),2),(xy(0,0),5),
          (st(511.5/512,415.5/512),2),(xy(128,128),5)]
    mesh=[(0xff00000000080000,0x4C),(511<<16|415<<48,0x40),
          (208|(1<<24),0x4E),(0x5000d,0x47),(0x8000000044,0x42),(0x1dc10bf00,6),(0x5b,0)]
    # Actual menu topology:64x52 cells, two triangles per8px cell.
    for y in range(0,416,8):
        for x in range(0,512,8):
            for xx,yy in ((x,y),(x+8,y),(x,y+8),(x,y+8),(x+8,y),(x+8,y+8)):
                mesh.extend([(st(xx/512,yy/416),2),(xy(xx,yy),5)])
    # GIF NLOOP is15bit: split on triangle boundaries into bounded packets.
    clear=[(0x80000,0x4C),(208|(1<<24),0x4E),(511<<16|415<<48,0x40),(6,0),
           (0x3f80000080000000,1),(xy(0,0),5),(xy(512,416),5)]
    # Erase the world before the mesh: nonblack sides must come from snapshot.
    data=(source/'gif.bin').read_bytes()+packet(regs)+packet(clear)+packet(mesh[:7])+packet([(0x3f80000080808080,1)])
    for start in range(7,len(mesh),6000):data+=packet(mesh[start:start+6000])
    original=(source/'gif.bin').read_bytes()
    world_size=struct.unpack_from('<I',original,4)[0]
    data+=original[8+world_size:] # actual0->104 copy, after menu on source0.
    (out/'gif.bin').write_bytes(data)
    print(out)
