"""GPT6: locate old optimized-loop overreads in captured native GIF submissions.

Counts common3-register drawing packets and A+D-only optimized packets.
Capture must begin at a GIF tag boundary; incomplete final tags are reported.
"""
import argparse
import json
from pathlib import Path
import struct


def audit(path):
    data = path.read_bytes()
    position = 0
    states = {}
    hits = []
    packets = 0
    while position < len(data):
        native_path,size = struct.unpack_from('<II',data,position)
        position += 8
        payload = data[position:position+size]
        position += size
        if size % 16 or len(payload) != size:
            raise ValueError('Unaligned/incomplete capture')
        state = states.setdefault(native_path,{'loops':0,'reg':0})
        count = size//16
        i = 0
        while i<count:
            if not state['loops']:
                tag,registers = struct.unpack_from('<QQ',payload,i*16)
                nreg = (tag>>60)&15 or 16
                mask = (1<<(nreg*4))-1
                state.update(loops=tag&32767,reg=0,nreg=nreg,mode=(tag>>58)&3,
                    optimized=(nreg==3 and registers&4095 in (0x412,0x512,0x413,0x513))
                        or registers&mask == 0xeeeeeeeeeeeeeeee&mask)
                i += 1
            elif state['mode']==0:
                nreg = state['nreg']
                if state['reg']==0 and state['optimized']:
                    old_loops = min(count//nreg,state['loops'])
                    bounded_loops = min((count-i)//nreg,state['loops'])
                    if old_loops>bounded_loops or old_loops==0:
                        hits.append({'packet':packets,'path':native_path,'offset_qwords':i,
                            'packet_qwords':count,'nreg':nreg,'loops_old':old_loops,
                            'loops_available':bounded_loops})
                    if bounded_loops:
                        i += bounded_loops*nreg
                        state['loops'] -= bounded_loops
                        continue
                i += 1
                state['reg'] += 1
                if state['reg']==nreg:
                    state['reg']=0
                    state['loops']-=1
            elif state['mode']==1:
                for _ in range(2):
                    state['reg']+=1
                    if state['reg']==state['nreg']:
                        state['reg']=0
                        state['loops']-=1
                        if not state['loops']:
                            break
                i+=1
            else:
                take=min(count-i,state['loops'])
                state['loops']-=take
                i+=take
        packets+=1
    return {'capture':str(path),'packets':packets,'old_bounds_violations':len(hits),
            'examples':hits[:8], 'remaining_loops':{str(k):v['loops'] for k,v in states.items()}}


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('captures',type=Path,nargs='+')
    args=parser.parse_args()
    reports=[audit(path) for path in args.captures]
    Path('generated/native_gif_bounds_audit_gpt6.json').write_text(json.dumps(reports,indent=2))
    print(json.dumps(reports))
