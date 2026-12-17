"""Validate the final, split GLB streams as well as the Blender meshes."""
from collections import Counter
import json, struct, hashlib
import numpy as np
from sources import setup, boats, parts

def bounds(x):
    a=np.array(x)
    return np.stack([a.min(axis=0),a.max(axis=0)])

def box_gap(a,b):
    return float(np.linalg.norm(np.maximum(0,np.maximum(a[0]-b[1],b[0]-a[1]))))

def art(p):
    return [p[0],p[2],-p[1]]

def check(blob,report):
    magic,version,total,n,kind=struct.unpack_from('<4sIII4s',blob)
    assert (magic,version,total,kind)==(b'glTF',2,len(blob),b'JSON')
    g=json.loads(blob[20:20+n])
    def stream(i):
        a=g['accessors'][i];v=g['bufferViews'][a['bufferView']]
        w=dict(SCALAR=1,VEC3=3,VEC2=2)[a['type']]
        val=np.frombuffer(blob,{5123:'<u2',5125:'<u4',5126:'<f4'}[a['componentType']],a['count']*w,28+n+v.get('byteOffset',0)+a.get('byteOffset',0))
        assert np.isfinite(val).all()
        return val.reshape(-1,w) if w>1 else val
    hulls={}
    for node in g['nodes']:
        name=node['name']
        edges=Counter();cloud=[];triangles=[]
        for p in g['meshes'][node['mesh']]['primitives']:
            a=p['attributes']
            xyz=stream(a['POSITION']);uv=stream(a['TEXCOORD_0'])
            idx=stream(p['indices']).reshape(-1,3)
            assert idx.max()<len(xyz)
            ab,ac=[xyz[idx[:,i]]-xyz[idx[:,0]] for i in (1,2)]
            area=np.cross(ab,ac)
            assert (np.linalg.norm(area,axis=1)>1e-8).all(),name
            normals=stream(a['NORMAL'])
            assert np.max(abs(np.linalg.norm(normals,axis=1)-1))<.001
            assert ((normals[idx[:,0]]*area).sum(1)>0).all(),name
            ab,ac=[uv[idx[:,i]]-uv[idx[:,0]] for i in (1,2)]
            assert (abs(ab[:,0]*ac[:,1]-ab[:,1]*ac[:,0])>1e-12).all(),name
            points=list(map(tuple,xyz.tolist()))
            cloud.extend(points)
            mat=g['materials'][p['material']]['name']
            for i,j,k in idx:
                v,w,t=points[i],points[j],points[k]
                triangles.append((mat,*sorted((v,w,t))))
                edges.update([(v,w),(w,t),(t,v)])
        # Weld by position across UV, hard-normal and draw-call seams.
        assert all(edges[b,a]==count for (a,b),count in edges.items()),name
        assert sum(edges.values())==report[name]['tris']*3
        envelope=bounds(cloud)
        assert np.max(abs(envelope-report[name]['bounds']))<.005,name
        report[name]['bounds']=np.round(envelope,5).tolist()
        report[name]['geometry_sha256']=hashlib.sha256(repr(sorted(triangles)).encode()).hexdigest()
        if name.split('_')[0] in boats:
            boat,part=name.split('_',1)
            if boat not in hulls:hulls[boat]={k:bounds(v) for k,v,_,_ in parts(boat)}
            source=hulls[boat]
            host=source[{'Radar':'Mast_Radar','sail':'Sail'}.get(part,'Hull')].copy()
            if part=='Radar':
                # Bent antenna mounts at the sail roof, aft of the mast head.
                host[1,1]=source['Sail'][1,1]
            if part.startswith('bow'):host[0,2]=host[1,2]*.49
            if part.startswith('stern'):host[1,2]=-host[1,2]*.38
            if part.startswith('midships'):
                host[0,2]=-host[1,2]*.38
                host[1,2]*=.49
            if part.endswith('_seal'):
                assert np.max(np.abs(envelope[:,2]-host[:,2]))<.1
        elif name=='Spall':
            host=np.zeros((2,3))
        elif name.startswith(('Torn','Crush')):
            host=bounds([art(p) for p in setup['meshes']['SK_K99B_Hull_Main']['bounds']])
            j=int(name.endswith('Fore'))
            # Torn rotor fins project beyond the casing. Measure its 56-vertex end frame.
            ends=np.array(cloud)[:,2]
            assert np.count_nonzero(abs(ends-host[j,2])<.1)>=56
        elif name=='Blowout':
            host=bounds([[0,5.8,-33.75]])
        else:
            key='drone_catapult' if name.startswith('drone_catapult') else name
            zone=setup['UnitPart'][key]
            mesh=zone['mesh'] if key not in ('WP_Autoloader','spine') else 'SK_K99B_Hull_Main'
            host=bounds([art(p) for p in setup['meshes'][mesh]['bounds']])
            host[:,2]=[122-zone['station'][1],122-zone['station'][0]]
            if name.endswith('_L'):host[1,0]=0
            if name.endswith('_R'):host[0,0]=0
        gap=box_gap(host,envelope)
        assert gap<.1,(name,gap)
        report[name]['host_box_gap_m']=round(gap,6)
        report[name]['open_edges']=0
    return hashlib.sha256(blob).hexdigest()

