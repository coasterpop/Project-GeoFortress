"""GPT6: wrap a native capture with its actual GS freezes for PCSX2 playback."""
import argparse
from pathlib import Path
import struct


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('capture',type=Path)
    parser.add_argument('output',type=Path)
    parser.add_argument('--diagnostic-frame',type=lambda value:int(value,0),
                        help='GS FRAME register of the draw target to inspect; diagnostic scanout only')
    args=parser.parse_args()
    initial=(args.capture/'gs_initial.gs').read_bytes()
    final=(args.capture/'gs_final.gs').read_bytes()
    data=(args.capture/'gif.bin').read_bytes()
    if not data:raise ValueError('Empty native GIF capture')
    for freeze in (initial,final):
        if struct.unpack_from('<II',freeze)!=(0xffffffff,46):
            raise ValueError('Unexpected freeze header')
        state_size=struct.unpack_from('<I',freeze,12)[0]
        if len(freeze)!=54+state_size+8192:raise ValueError('Incomplete GS freeze')
    initial=bytearray(initial)
    final=bytearray(final)
    if args.diagnostic_frame is not None:
        # A one-frame capture may draw into the back buffer while final DISPFB
        # still selects the pre-existing front buffer. Make draw mutations
        # observable before using this dump as renderer-equivalence evidence.
        frame=args.diagnostic_frame
        if frame < 0 or frame >= 1 << 64:
            raise ValueError('Invalid FRAME register')
        fbp,fbw,psm=frame&511,(frame>>16)&63,(frame>>24)&63
        if not fbw:
            raise ValueError('FRAME cannot be represented as a DISPFB target')
        for slot in (7,9):
            offset=len(final)-8192+slot*16
            old=struct.unpack_from('<Q',final,offset)[0]
            # FRAME and DISPFB both use 8192-byte FBP pages (not TEX0 blocks).
            dispfb=(old&~0x1fffff)|fbp|(fbw<<9)|(psm<<15)
            struct.pack_into('<Q',final,offset,dispfb)
    result=bytearray(initial)
    position=0;packets=0
    while position<len(data):
        path,size=struct.unpack_from('<II',data,position);position+=8
        payload=data[position:position+size];position+=size
        if len(payload)!=size or size%16:raise ValueError('Incomplete/unaligned GIF transfer')
        # Modern PCSX2 dump paths are1/2/3. Index0 is the legacy16KiB
        # ring-buffer format and cannot contain a flat native XGKICK payload.
        if path not in (1,2,3):raise ValueError('Unsupported native GIF path')
        result+=struct.pack('<BBI',0,path,size)+payload
        packets+=1
    # Guest video registers can flip scanout source outside the GIF stream.
    result+=bytes([3])+final[-8192:]+bytes([1,0])
    args.output.write_bytes(result)
    print(f'GPT6: native GS dump {args.output}: {packets} transfers, {len(result)}bytes')


if __name__=='__main__':main()
