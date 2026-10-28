# GPT6: inspect captured GIF primitives without modifying runtime data.
import argparse, struct, pathlib
parser=argparse.ArgumentParser(description=__doc__)
parser.add_argument('capture',nargs='?',default='generated/ctl_blockers/gif.bin')
parser.add_argument('--bounds',nargs=4,type=float,default=[200,170,320,230],metavar=('X0','Y0','X1','Y1'))
parser.add_argument('--path',type=int,choices=[0,1,2,3],default=2,help='0: all GIF paths')
parser.add_argument('--limit',type=int,default=35)
parser.add_argument('--texture',type=lambda value:int(value,0),help='exact TEX0 value (decimal or 0x...)')
args=parser.parse_args()
p=pathlib.Path(args.capture); data=p.read_bytes(); pos=0; prim=0; rgba=(128,128,128,128); tex=[0,0]; xy=[(32768,32768)]*2; verts=[]; hits=[]; seq=0
scissor=[(0,2047,0,2047)]*2; frame=[0,0]; prmode=0; prmodecont=1
alpha=[0,0];test=[0,0];clamp=[0,0];zbuf=[0,0]
tex1=[0,0];uv=(0.0,0.0)
st=(0.0,0.0);texQ=1.0

def reg(r,v,packed=False):
 global prim,rgba,verts,seq,prmode,prmodecont,uv,st,texQ
 if r==0: prim=v&2047;verts=[]
 elif r==1:
  rgba=tuple((v>>(32*i))&255 for i in range(4)) if packed else tuple((v>>(8*i))&255 for i in range(4))
  if not packed:texQ=struct.unpack('<f',struct.pack('<I',(v>>32)&0xffffffff))[0]
 elif r==2:
  st=struct.unpack('<2f',(v&((1<<64)-1)).to_bytes(8,'little'))
  if packed:texQ=struct.unpack('<f',struct.pack('<I',(v>>64)&0xffffffff))[0]
 elif r in (6,7):tex[r-6]=v&((1<<64)-1)
 elif r in (0x14,0x15):tex1[r-0x14]=v
 elif r==3:uv=((v&16383)/16,((v>>(32 if packed else 16))&16383)/16)
 elif r in (0x18,0x19):xy[r-0x18]=(v&65535,(v>>32)&65535)
 elif r in (0x40,0x41):scissor[r-0x40]=tuple((v>>(16*i))&2047 for i in range(4))
 elif r in (0x4c,0x4d):frame[r-0x4c]=v
 elif r in (0x4e,0x4f):zbuf[r-0x4e]=v
 elif r in (0x42,0x43):alpha[r-0x42]=v
 elif r in (0x47,0x48):test[r-0x47]=v
 elif r in (8,9):clamp[r-8]=v
 elif r==0x1a:prmodecont=v&1
 elif r==0x1b:prmode=v&2047
 elif r in (4,5,12,13):
  effective=prim if prmodecont else (prim&7)|(prmode&~7)
  c=(effective>>9)&1
  x=v&65535;y=(v>>(32 if packed else 16))&65535
  texel=uv if effective&(1<<8) else (st[0]*(1<<((tex[c]>>26)&15))/texQ,st[1]*(1<<((tex[c]>>30)&15))/texQ) if texQ else (float('nan'),float('nan'))
  verts.append(((x-xy[c][0])/16,(y-xy[c][1])/16,*texel));n={0:1,1:2,2:2,3:3,4:3,5:3,6:2}.get(prim&7,0)
  if n and len(verts)>=n:
   a=[verts[0],*verts[-2:]] if prim&7==5 else verts[-n:]
   xs=[z[0] for z in a];ys=[z[1] for z in a];seq+=1
   drawing=r not in (12,13) and not (packed and v&(1<<111))
   x0,y0,x1,y1=args.bounds
   if drawing and (not args.path or path==args.path) and (args.texture is None or tex[c]==args.texture) and min(xs)>=x0 and max(xs)<=x1 and min(ys)>=y0 and max(ys)<=y1:
    hits.append((seq,path,hex(effective),rgba,hex(tex[c]),a,{'scissor':scissor[c],'frame':hex(frame[c]),'zbuf':hex(zbuf[c]),'alpha':hex(alpha[c]),'test':hex(test[c]),'clamp':hex(clamp[c]),'tex1':hex(tex1[c]),'gif_tag':hex(tag),'gif_regs':hex(regs),'vertex_register':r,'vertex_format':'x,y,u,v in texels'}))
   if prim&7 in (0,1,3,6):verts=[]
   elif prim&7==5:verts=[verts[0],verts[-1]]
   else:verts=verts[-n+1:]
buffers={1:b"",2:b"",3:b""}
while pos+8<=len(data):
 path,size=struct.unpack_from('<II',data,pos);pos+=8;packet=buffers[path]+data[pos:pos+size];pos+=size;q=0
 if pos>len(data):raise ValueError('truncated capture record')
 while q+16<=len(packet):
  tag,regs=struct.unpack_from('<QQ',packet,q);n=tag&32767;flg=(tag>>58)&3;nr=(tag>>60)&15;nr=nr or 16
  need=16+(n*nr*16 if flg==0 else ((n*nr*8+15)&~15) if flg==1 else n*16)
  if q+need>len(packet):break
  q+=16
  if flg==0 and tag&(1<<46):reg(0,(tag>>47)&2047)
  if flg==0:
   for i in range(n*nr):
    if q+16>len(packet):break
    v=int.from_bytes(packet[q:q+16],'little');q+=16;r=(regs>>(4*(i%nr)))&15
    if r==14:reg((v>>64)&255,v&((1<<64)-1))
    elif r!=15:reg(r,v,True)
  elif flg==1:
   for i in range(n*nr):
    if q+8>len(packet):break
    v=struct.unpack_from('<Q',packet,q)[0];q+=8;reg((regs>>(4*(i%nr)))&15,v)
   q=(q+15)&~15
  else:q+=n*16
 buffers[path]=packet[q:]
print('primitives',seq,'matches',len(hits))
for h in hits[-max(1,args.limit):]:print(h)
print('remaining path bytes', {k:len(v) for k,v in buffers.items() if v})




