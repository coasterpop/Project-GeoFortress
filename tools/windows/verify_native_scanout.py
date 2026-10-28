"""GPT6: exercise the real Vulkan scanout with an independently encoded pixel grid."""
from pathlib import Path
import json,subprocess
root=Path(__file__).resolve().parents[2]
exe=root/'generated/gs_detail_replay/gs_detail_replay.exe'
dump=root/'generated/pcsx2_menu_reference_gpt6.gs'
prefix=root/'generated/pixel_grid_gpt6'
subprocess.run([str(exe),str(dump),str(prefix),'1','0','grid'],check=True)
report={'width':512,'height':416,'phases':[]}
for phase in range(2):
    pixels=Path(str(prefix)+f'_{phase}_512x416.rgba').read_bytes()
    assert len(pixels)==512*416*4
    errors=0
    for y in range(416):
        for x in range(512):
            pos=(y*512+x)*4
            expected=bytes((x&255,y&255,(x>>8)|((y>>8)<<1)|((x^y)&252)))
            errors+=pixels[pos:pos+3]!=expected
    report['phases'].append({'phase':phase,'pixels':512*416,'mismatches':errors})
(root/'generated/native_scanout_check_gpt6.json').write_text(json.dumps(report,indent=2))
print(json.dumps(report))
assert all(p['mismatches']==0 for p in report['phases']), 'Native scanout lost or changed source pixels'
