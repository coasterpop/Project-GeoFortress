"""GPT6: bounded projected triangles for the production GS side-camera consumer."""
from pathlib import Path
import re
import struct

root=Path(__file__).resolve().parents[2]
output=root/'generated/production_camera_fixture';output.mkdir(exist_ok=True)
reference=root/'generated/original_43_20261027_gpt6'
study=(root/'generated/wide_camera_study_gpt6/result.txt').read_text()
line=next(s for s in study.splitlines() if s.startswith('original width='))
focal=float(re.search(r'horizontal_pixel_scale=([\d.]+)',line)[1])
for expanded in (False,True):
    folder=output/('expanded' if expanded else 'native');folder.mkdir(exist_ok=True)
    initial=bytearray((reference/'gs_initial.gs').read_bytes());final=bytearray(initial)
    size=struct.unpack_from('<I',initial,12)[0];vram=54+size-4194304-84
    for page in (0,208):initial[vram+page*8192:vram+(page+104)*8192]=bytes(104*8192)
    for slot in (7,9):struct.pack_into('<Q',final,len(final)-8192+slot*16,8<<9)
    for slot in (8,10):struct.pack_into('<Q',final,len(final)-8192+slot*16,(511<<32)|(415<<44))
    registers=[(1,0x1A),(0x80000|(0xFF000000<<32),0x4C),(208|(1<<24),0x4E),
               (511<<16|415<<48,0x40),(28672|(29440<<32),0x18),
               (0x50000,0x47),(11,0)]
    vertices=[(-.9,-32,0xFF2020),(.9,-32,0x20FF20),(-.9,448,0x2020FF),
              (-.9,448,0x2020FF),(.9,-32,0x20FF20),(.9,448,0xE0E020)]
    for ray,y,color in vertices:
        # Same focal density, camera center translated+86 in the expanded case.
        x=round((256+focal*ray+(86 if expanded else 0))*16)+28672
        registers.extend([(color|(128<<24)|(0x3F800000<<32),1),
                          (x|((29440+y*16)<<16)|(0x123456<<32),5)])
    tag=len(registers)|(1<<15)|(1<<60)
    payload=struct.pack('<QQ',tag,14)+b''.join(struct.pack('<QQ',value,reg) for value,reg in registers)
    (folder/'gif.bin').write_bytes(struct.pack('<II',1,len(payload))+payload)
    (folder/'gs_initial.gs').write_bytes(initial);(folder/'gs_final.gs').write_bytes(final)
    # Actual captured copy signature, after the bounded world geometry. This
    # makes the displayed target104 depend on the expanded source0.
    copyregs=[(1,0x1A),(0x1080068,0x4C),(208|(1<<24),0x4E),(511<<16|415<<48,0x40),
              (28672|(29440<<32),0x18),(0x264120000,6),(0x60,0x14),(0,8),
              (0x30000,0x47),(0,0x42),(0x5E,0),(0x3F80000080808080,1)]
    for x,y,u,v in [(-.5,-.5,.5,.5),(511.5,415.5,511.5,415.5)]:
        st=int.from_bytes(struct.pack('<ff',u/512,v/512),'little')
        xyz=int(28672+x*16)|(int(29440+y*16)<<16)
        copyregs.extend([(st,2),(xyz,5)])
    copytag=len(copyregs)|(1<<15)|(1<<60)
    copydata=struct.pack('<QQ',copytag,14)+b''.join(struct.pack('<QQ',value,reg) for value,reg in copyregs)
    copyfolder=output/('expanded_copy' if expanded else 'native_copy');copyfolder.mkdir(exist_ok=True)
    copyfinal=bytearray(final)
    for slot in (7,9):struct.pack_into('<Q',copyfinal,len(copyfinal)-8192+slot*16,0x9068)
    (copyfolder/'gif.bin').write_bytes(struct.pack('<II',1,len(payload))+payload+struct.pack('<II',3,len(copydata))+copydata)
    (copyfolder/'gs_initial.gs').write_bytes(initial);(copyfolder/'gs_final.gs').write_bytes(copyfinal)
    blendregs=[(0x8000000044 if reg==0x42 else value,reg) for value,reg in copyregs]
    blenddata=struct.pack('<QQ',copytag,14)+b''.join(struct.pack('<QQ',value,reg) for value,reg in blendregs)
    blendfolder=output/('expanded_copy_blend' if expanded else 'native_copy_blend');blendfolder.mkdir(exist_ok=True)
    (blendfolder/'gif.bin').write_bytes(struct.pack('<II',1,len(payload))+payload+struct.pack('<II',3,len(blenddata))+blenddata)
    (blendfolder/'gs_initial.gs').write_bytes(initial);(blendfolder/'gs_final.gs').write_bytes(copyfinal)
    # Depth regression: low-Z second scene must survive after a full clear.
    # A color-only or center-only clear leaves the old high-Z side geometry.
    clearregs=[(1,0x1A),(0x80000|(0xFF000000<<32),0x4C),(208|(1<<24),0x4E),
               (511<<16|415<<48,0x40),(28672|(29440<<32),0x18),(0x30000,0x47),
               (6,0),(0x3F80000080563412,1),
               (28672|(29440<<16),5),((28672+8192)|((29440+6656)<<16),5)]
    cleartag=len(clearregs)|(1<<15)|(1<<60)
    cleardata=struct.pack('<QQ',cleartag,14)+b''.join(struct.pack('<QQ',value,reg) for value,reg in clearregs)
    secondregs=[((0x3F8000008000D050 if reg==1 else (value&0xFFFFFFFF)|(0x1000<<32) if reg==5 else value),reg)
                for value,reg in registers]
    second=struct.pack('<QQ',tag,14)+b''.join(struct.pack('<QQ',value,reg) for value,reg in secondregs)
    clearfolder=output/('expanded_clear' if expanded else 'native_clear');clearfolder.mkdir(exist_ok=True)
    stream=b''.join(struct.pack('<II',path,len(data))+data for path,data in [(1,payload),(3,cleardata),(1,second),(3,copydata)])
    (clearfolder/'gif.bin').write_bytes(stream)
    (clearfolder/'gs_initial.gs').write_bytes(initial);(clearfolder/'gs_final.gs').write_bytes(copyfinal)
print('GPT6: projected camera fixtures generated; synthetic bounded geometry, not game-frame evidence')
