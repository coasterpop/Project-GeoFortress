"""GPT6: compare EXA Level glyph commands against a real uncompressed PCSX2 GS dump.

Read-only to the emulator. Decoded game data and the report stay under generated/.
Format reference: PCSX2 GS/GSDump.h and GSState::Freeze (state version9).
"""
import argparse
import contextlib
import hashlib
import io
import json
from pathlib import Path
import runpy
import struct
import sys

ROOT=Path(__file__).resolve().parents[2]
FONT=0x2007bf05dd40bcd4


def extract_dump(path,prefix):
    data=path.read_bytes()
    magic,header_size=struct.unpack_from('<II',data)
    if magic!=0xffffffff:raise ValueError('Expected a modern uncompressed PCSX2 GS dump')
    version,state_size,_,_,_,_,_,_,_=struct.unpack_from('<9I',data,8)
    if version!=9:raise ValueError('VRAM extraction is validated only for state version9')
    state=8+header_size
    # Four saved GIF paths (16-byte tag +4-byte register cursor), then4-byteQ.
    vram_start=state+state_size-4194304-(4*20+4)
    vram=data[vram_start:vram_start+4194304]
    position=state+state_size+8192
    packets=[];fields=[]
    while position<len(data):
        event=data[position];position+=1
        if event==0:
            path=data[position];size=struct.unpack_from('<I',data,position+1)[0];position+=5
            payload=data[position:position+size];position+=size
            if len(payload)!=size:raise ValueError('Incomplete transfer')
            if path not in (1,2,3):raise ValueError('Legacy PATH1 ring-buffer dump is unsupported')
            gif_path=path
            packets.append(struct.pack('<II',gif_path,size)+payload)
        elif event==1:fields.append(data[position]);position+=1
        elif event==2:position+=4
        elif event==3:position+=8192
        else:raise ValueError(f'Unknown GS dump event {event}')
    gif=Path(str(prefix)+'.gif.bin');gif.write_bytes(b''.join(packets))
    Path(str(prefix)+'.vram.bin').write_bytes(vram)
    return gif,vram,fields


def glyphs(path,bounds):
    previous=sys.argv
    try:
        sys.argv=['inspect',str(path),'--bounds',*map(str,bounds),'--path','0','--texture',hex(FONT),'--limit','1']
        with contextlib.redirect_stdout(io.StringIO()):
            result=runpy.run_path(str(ROOT/'tools/windows/inspect_menu_gif.py'))
    finally:sys.argv=previous
    rows=[];seen=set()
    for hit in result['hits']:
        vertices=hit[5]
        key=tuple(tuple(vertex) for vertex in vertices)
        if key in seen or len(vertices)!=2:continue
        seen.add(key);a,b=vertices
        rows.append({'xy':[a[:2],b[:2]],'size':[b[0]-a[0],b[1]-a[1]],
                     'texels':[a[2:],b[2:]],'tex1':hit[6]['tex1']})
    return rows[-5:]


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('pcsx2_dump',type=Path)
    parser.add_argument('--runtime-gif',type=Path,default=ROOT/'generated/ctl_blockers/gif.bin')
    parser.add_argument('--runtime-vram',type=Path,default=ROOT/'generated/ctl_blockers/vram.bin')
    parser.add_argument('--prefix',type=Path,default=ROOT/'generated/pcsx2_menu_comparison_gpt6')
    args=parser.parse_args()
    gif,pcs_vram,fields=extract_dump(args.pcsx2_dump,args.prefix)
    runtime_vram=args.runtime_vram.read_bytes()
    report={'PCSX2':glyphs(gif,[20,310,220,337]),
            'Runtime':glyphs(args.runtime_gif,[70,310,235,337]),'fields':fields,'atlas':{}}
    for name,start,size in [('indices',(FONT&16383)*256,8192),('palette',((FONT>>37)&16383)*256,1024)]:
        a,b=pcs_vram[start:start+size],runtime_vram[start:start+size]
        report['atlas'][name]={'identical':a==b,'bytes':size,'pcsx2_sha256':hashlib.sha256(a).hexdigest(),
                               'runtime_sha256':hashlib.sha256(b).hexdigest()}
    output=Path(str(args.prefix)+'.json');output.write_text(json.dumps(report,indent=2))
    print(json.dumps({'output':str(output),'glyph_counts':[len(report['PCSX2']),len(report['Runtime'])],
                      'atlas_identical':all(v['identical'] for v in report['atlas'].values()),
                      'PCSX2_sizes':[v['size'] for v in report['PCSX2']],
                      'runtime_sizes':[v['size'] for v in report['Runtime']]}))


if __name__=='__main__':main()
