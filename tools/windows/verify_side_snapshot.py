"""GPT6: require snapshot-only scene recovery in both added screen regions."""
from pathlib import Path
import json
import numpy as np
root=Path(__file__).resolve().parents[2]
folder=root/'generated/production_camera_fixture'
pixels=np.fromfile(folder/'expanded_snapshot_0_684x416.rgba',np.uint8).reshape(416,684,4)[:,:,:3]
result={'scope':'Synthetic world, reduced snapshot, full screen erased, then64x52 cell mesh; production GS. No live menu/Warning verification.'}
for side,part in [('left',pixels[:,:86]),('right',pixels[:,598:])]:
    result[side]={'nonblack':int(np.any(part,axis=2).sum()),
                  'different_from_repeated_edge':int(np.any(part!=part[:,0:1],axis=2).sum())}
result['passed']=all(result[s]['nonblack']==86*416 and result[s]['different_from_repeated_edge']>0 for s in ('left','right'))
(folder/'snapshot_verification.json').write_text(json.dumps(result,indent=2))
print(json.dumps(result,indent=2))
raise SystemExit(0 if result['passed'] else 1)
