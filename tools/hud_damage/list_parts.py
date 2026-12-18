import sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[2]/'tools'))
import airframe_io,gzip,numpy as np
root=Path(__file__).resolve().parents[3]
for name in ['Skua','Angler']:
    raw=gzip.decompress((root/'dist/Undertow/models'/(name+'.utrefit')).read_bytes())
    unit,mats,parts=airframe_io.read(name,raw)
    print('==',name,unit,len(parts))
    for (lod,p),(pivot,v,no,uv,g) in parts.items():
        if lod:continue
        pts=v+pivot
        print(p,len(v),*[np.round(x,2) for x in (pts.min(0),pts.max(0))],' '.join(m.split('_',1)[1]+':'+str(len(t)) for m,t in g.items()))
