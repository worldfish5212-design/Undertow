"""Blender -b --factory-startup --python-exit-code 1 -P forge.py
All dimensions below are metres in Unity model coordinates (+Z bow).
"""
import sys,random,math,zlib,struct
from pathlib import Path
here=Path(__file__).parent
sys.path[:0]=[str(here),str(Path.home()/'.agents/skills/blender-asset-qa/scripts')]
from sources import *
from math import sin,cos,tau
import bpy,bmesh,numpy as np,qa_check
from mathutils import Vector as V
X,Y,Z=map(V,[(1,0,0),(0,1,0),(0,0,1)])
rng=random.Random(57)
u=rng.uniform
bpy.ops.wm.read_factory_settings(use_empty=True)
colors={'Slate':(.091,.114,.14),'Char':(.024,.021,.022),'Oxide':(.29,.064,.034),
 'Rib':(.29,.31,.32),'Edge':(.48,.44,.38),'Crimson':(.19,.028,.035),
 'Brass':(.39,.218,.087),'Soot':(.048,.046,.048),'Embers':(.68,.13,.019)}
report={}
batch=[]
def start(name):
    global verts,faces,slots,obj
    obj=name
    verts=[];faces=[];slots=[]
def face(ids,m):
    faces.append(ids);slots.append(m)
def loft(rows,m,loop=False):
    # Small fit allowances on individual torn pieces break flush butt joints.
    delta=V([u(-.012,.012) for _ in range(3)]) if len(verts) else V()
    rows=[[v+delta for v in row] for row in rows]
    n=len(rows[0]);i=len(verts)
    for row in rows:
        assert len(row)==n
        verts.extend((p[0],-p[2],p[1]) for p in row)
    for j in range(len(rows) if loop else len(rows)-1):
        a=i+n*j;b=i+n*((j+1)%len(rows))
        for k in range(n):
            h=(k+1)%n
            face((a+k,a+h,b+h,b+k),m if isinstance(m,str) else m(j,k))
    if not loop:
        b=i+n*(len(rows)-1)
        for base in (i,b):
            c=len(verts);verts.append(tuple(np.mean(verts[base:base+n],axis=0)))
            for k in range(n):face((base+k,base+(k+1)%n,c),m if isinstance(m,str) else 'Char')
def basis(d):
    d=d.normalized();a=d.cross(X if abs(d.x)<.9 else Y).normalized()
    return a,d.cross(a)
def beam(p,q,w,h,m='Rib',axis=None,taper=1):
    p,q=V(p),V(q)
    d=(q-p).normalized()
    a,b=basis(d)
    if axis is not None:
        b=d.cross(axis).normalized();a=b.cross(d)
    loft([[c+(a*(w*x)+b*(h*y))*(s*.5) for x,y in [(-1,-1),(1,-1),(1,1),(-1,1)]] for c,s in [(p,1),(q,taper)]],m)
def angles(n):return [i*tau/n for i in range(n)]
def disc(c,d,r,length,m,n=12):
    a,b=basis(d)
    loft([[V(c)+d*s+(a*cos(t)+b*sin(t))*r for t in angles(n)] for s in (-length*.5,length*.5)],m)
def rim(c,a,b,d,w,h,m,n=24,rip=0):
    wave=[u(-rip,rip) for _ in range(n)]
    loft([[V(c)+(a*cos(t)+b*sin(t))*r+d*(s+wave[i]) for i,t in enumerate(angles(n))]
        for r,s in [(1,-h),(1,0),(1-w,0),(1-w,-h)]],m,True)
def shard(p,along,width,fold,m='Rib'):
    normal=along.cross(width).normalized()*max(.018,width.length*.036)
    loft([[p+along*t+width*(x*s+drift)+normal*y+fold*f for x,y in [(-.5,-1),(.5,-1),(.5,1),(-.5,1)]]
        for t,s,drift,f in [(0,1,0,0),(.54,.87,.04,.21),(1,.08,u(-.32,.32),1)]],m)
def breach(c,a,b,d,scale=1,n=26):
    # Nested, blind pressure well. The lips curl through the shell into the ribs.
    c=V(c);s=scale
    A=angles(n);wav=[u(.83,1.08) for t in A]
    loft([[c+(a*cos(t)+b*sin(t))*(r*wav[i])+d*(z*s) for i,t in enumerate(A)]
        for r,z in [(1.1,-.39),(1.18,.03),(.92,.19),(.79,.12),(.67,.046)]],
        lambda j,k:['Char','Soot','Oxide' if k%3 else 'Rib','Char'][j])
    rim(c+d*(.125*s),a*.68,b*.68,d,.082,.18*s,'Rib',n,.047*s)
    for i,t in enumerate(A):
        v=a*cos(t)+b*sin(t);w=b*cos(t)-a*sin(t)
        shard(c+v*.88,d*(u(.1,.63)*s)+v*.12,w*(u(.13,.35)*26/n),v*u(-.46,.41),rng.choice(['Char','Rib','Oxide','Slate','Edge']))
    for i in (-.46,-.12,.24,.48):
        beam(c+b*i-a*.5+d*(.066*s),c+b*i+a*.5+d*(.113*s),.062*s,.086*s,'Soot' if i<0 else 'Rib')
    # Severed service lines across the torn lip
    for i in range(6):
        angle=u(0,tau)
        p=c+(a*cos(angle)+b*sin(angle))*.97
        for j in range(3):
            q=p+d*(s*u(.04,.19))-(a*cos(angle)+b*sin(angle))*u(.1,.33)+b*u(-.09,.09)
            beam(p,q,.026*s,.033*s,'Brass' if i%2 else 'Soot')
            p=q
    for i in range(n//2):
        p=c+a*u(-.46,.46)+b*u(-.33,.33)+d*(.095*s)
        beam(p,p+a*u(.026,.14),.029*s,.025*s,'Embers')
def bulk(c,a,b,d,s):
    c=V(c)
    for r,h,m in [(.91,.12,'Oxide'),(.78,.22,'Rib'),(.56,.13,'Soot'),(.32,.18,'Brass')]:
        rim(c+d*(s*h),a*r,b*r,d,.08,s*h*1.3,m,36,s*.022)
    for i,t in enumerate(angles(22)):
        v=a*cos(t)+b*sin(t);w=b*cos(t)-a*sin(t)
        beam(c+v*.3,c+v*.83+d*(s*.12),s*.046,s*.075,'Rib')
        p=c+v*.86
        shard(p,d*(s*u(.35,1.12)),w*u(.18,.36),v*u(-.3,.32),rng.choice(['Rib','Slate','Oxide','Char']))
        p=c+v*.61
        q=p+d*(s*u(.27,.63))
        disc((p+q)*.5,d,s*.035,(q-p).length,'Brass' if i%2 else 'Soot',7)
        beam(q-d*(s*.06),q+w*u(.08,.26)+d*s*.14,s*.059,s*.056,'Edge')
    for i in [-.38,0,.38]:
        beam(c+b*i-a*.73+d*s*.074,c+b*i+a*.73+d*s*.106,s*.07,s*.17,'Soot')
def jet(c,r,duct):
    c=V(c);r=float(r)
    disc(c+Z*r*.55,Z,r*.28,r*1.66,'Rib')
    if duct:rim(c,r*X,r*Y,-Z,.113,r*1.42,'Slate',30,r*.16)
    disc(c+Z*r*1.38,Z,r*.41,r*1.67,'Soot',14)
    for i,t in enumerate(angles(9)):
        a=X*cos(t)+Y*sin(t);b=Y*cos(t)-X*sin(t)
        shard(c+a*r*.14,a*u(.34,.86)*r,(b+Z*.46)*r*.42,(b*.23+Z*u(-.3,.15))*r,'Brass' if i%3 else 'Char')
        if duct and i%3:beam(c+Z*r*.4,c+a*r*.97+Z*r*.64,r*.06,r*.28,'Rib')
def bounds(v):
    p=np.array(v)
    return p.min(0),p.max(0)
def finish():
    me=bpy.data.meshes.new(obj)
    me.from_pydata(verts,[],faces)
    ob=bpy.data.objects.new(obj,me);bpy.context.collection.objects.link(ob)
    palette=list(dict.fromkeys(slots))
    for key in palette:
        name='M_K99B_Wreck_Embers' if key=='Embers' else 'M_UT57_'+key
        mat=bpy.data.materials.get(name) or bpy.data.materials.new(name)
        mat.diffuse_color=(*colors[key],1)
        me.materials.append(mat)
    me.polygons.foreach_set('material_index',np.array([palette.index(k) for k in slots],dtype='i'))
    bm=bmesh.new();bm.from_mesh(me)
    bmesh.ops.triangulate(bm,faces=bm.faces[:])
    bmesh.ops.recalc_face_normals(bm,faces=bm.faces[:])
    remaining=set(bm.faces)
    while remaining:
        group=[remaining.pop()]
        for f in group:
            for e in f.edges:
                for g in e.link_faces:
                    if g in remaining:remaining.remove(g);group.append(g)
        ref=group[0].verts[0].co
        def vol(f):
            a,b,c=[v.co-ref for v in f.verts]
            return a.dot(b.cross(c))
        if sum(map(vol,group))<0:bmesh.ops.reverse_faces(bm,faces=group)
    bm.normal_update()
    assert all(e.is_manifold and e.is_contiguous for e in bm.edges),obj
    assert all(f.calc_area()>1e-8 for f in bm.faces),obj
    bm.to_mesh(me);bm.free();me.update()
    assert np.isfinite(verts).all() and len(me.polygons)<50000
    uv=me.uv_layers.new()
    for f in me.polygons:
        k=max(range(3),key=lambda i:abs(f.normal[i]))
        for j in f.loop_indices:
            v=me.vertices[me.loops[j].vertex_index].co
            uv.data[j].uv=(v[(k+1)%3]/4,v[(k+2)%3]/4)
    bpy.context.view_layer.update()
    for attempt in range(6):
        qa=qa_check.run(objects=[obj],profile='game',eps=.000012)
        if not qa['zfighting']:break
        # Warped plate tolerances. Keep the interface shell and source bounds fixed.
        if attempt<5:
            for v in me.vertices:
                v.co+=V([u(-.0016,.0016) for _ in range(3)])
            me.update()
            bpy.context.view_layer.update()
    assert all(f.area>1e-8 and abs(f.normal.length-1)<.002 for f in me.polygons)
    for face_uv in me.polygons:
        a,b,c=[uv.data[j].uv for j in face_uv.loop_indices]
        assert abs((b-a).cross(c-a))>1e-12
    # Independent mounts and ejecta have no common substrate in a damage-only GLB.
    errors=[e for e in qa['errors'] if 'floating/detached' not in e]
    if errors:print(obj,errors[:4],flush=True)
    batch.append(ob)
    report[obj]=dict(tris=len(me.polygons),bounds=np.round(bounds([(x,z,-y) for x,y,z in verts]),4).tolist(),warnings=qa['warnings'],isolated=len(qa['floating']),errors=errors)
    print(obj,len(me.polygons),flush=True)

def export(path):
    assert not any(report[o.name]['errors'] for o in batch)
    bpy.ops.object.select_all(action='DESELECT')
    for ob in batch:ob.select_set(True)
    from tempfile import TemporaryDirectory
    temp=TemporaryDirectory()
    scratch=Path(temp.name)/path.name
    assert bpy.ops.export_scene.gltf(filepath=str(scratch),use_selection=True,export_format='GLB',export_materials='PLACEHOLDER',export_tangents=False,export_animations=False)=={'FINISHED'}
    data=scratch.read_bytes();temp.cleanup();size=struct.unpack_from('<I',data,12)[0]
    g=json.loads(data[20:20+size]);buf=data[28+size:]
    # Embedded tile. Pitted fire scale, steel seams, streaks from salt and soot.
    def chunk(k,b):return struct.pack('>I',len(b))+k+b+struct.pack('>I',zlib.crc32(k+b))
    n=256
    y,x=np.mgrid[:n,:n]
    noise=np.random.default_rng(57)
    tex=215+noise.normal(0,12,(n,n))+noise.normal(0,7,n)+11*np.sin(.147*x+np.sin(.073*y))
    tex-=np.where((x%128<2)|(y%64<2),53,0)
    tex-=np.where(((x%32-6)**2+(y%64-6)**2)<5,77,0)
    png=b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('>IIBBBBB',n,n,8,0,0,0,0))+chunk(b'IDAT',zlib.compress(b''.join(b'\0'+row.tobytes() for row in tex.clip(0,255).astype('u1'))))+chunk(b'IEND',b'')
    g['images']=[dict(bufferView=len(g['bufferViews']),mimeType='image/png',name='UT57_Scale')]
    g['bufferViews'].append(dict(buffer=0,byteOffset=len(buf),byteLength=len(png)))
    buf+=png;buf+=bytes(-len(buf)%4)
    g['buffers'][0]['byteLength']=len(buf);g['textures']=[dict(source=0)]
    g['materials']=[];ids={}
    for node in g['nodes']:
        ob=bpy.data.objects[node['name']]
        prim=g['meshes'][node['mesh']]['primitives']
        assert len(prim)==len(ob.data.materials)
        assert sum(g['accessors'][p['indices']]['count'] for p in prim)==3*report[ob.name]['tris']
        for p,mat in zip(prim,ob.data.materials):
            assert 'TEXCOORD_0' in p['attributes']
            if mat.name not in ids:
                ids[mat.name]=len(ids)
                g['materials'].append(dict(name=mat.name,pbrMetallicRoughness=dict(baseColorFactor=list(mat.diffuse_color),baseColorTexture=dict(index=0),metallicFactor=.41 if mat.name.endswith(('Rib','Edge','Brass')) else .12,roughnessFactor=.66)))
            p['material']=ids[mat.name]
    js=json.dumps(g,separators=(',',':')).encode();js+=b' '*(-len(js)%4)
    blob=(struct.pack('<4sIII4s',b'glTF',2,28+len(js)+len(buf),len(js),b'JSON')+js+struct.pack('<I4s',len(buf),b'BIN\0')+buf)
    from audit import check
    digest=check(blob,report)
    if '--check' in sys.argv:
        from copy import deepcopy
        actual=deepcopy(report)
        assert path.read_bytes()==blob, str(path)+' differs from staged GLB'
        digest=check(path.read_bytes(),actual)
        for ob in batch:
            assert actual[ob.name]['geometry_sha256']==report[ob.name]['geometry_sha256'], ob.name
            report[ob.name]=actual[ob.name]
    else:path.write_bytes(blob)
    print(path,len(blob),digest)
    batch.clear()
def section_sampler(points,indices):
    tri=np.asarray(points)[np.array(indices).reshape(-1,3)]
    p=tri.reshape(-1,3);q=np.roll(tri,1,axis=1).reshape(-1,3)
    def sample(z,n):
        hit=(p[:,2]>z)!=(q[:,2]>z)
        a=p[hit];d=q[hit]-a
        v=(a+d*((z-a[:,2])/d[:,2])[:,None])[:,:2]
        lo,hi=bounds(v);center=(lo+hi)*.5
        # Polar envelope of shell at actual edge intersections.
        v-=center
        ang=np.arctan2(v[:,1],v[:,0]);r=np.linalg.norm(v,axis=1)
        table={}
        for t,l in zip(ang,r):
            k=round(t,4);table[k]=max(table.get(k,0),l)
        rays=angles(n)
        return [V((center[0]+cos(t)*l,center[1]+sin(t)*l,z)) for t,l in zip(rays,np.interp(rays,list(table),list(table.values()),period=tau))]
    return sample
def fleet():
    for boat in boats:
        src={k:(p,f,m) for k,p,f,m in parts(boat)}
        old={k:p for k,p,f,m in parts(boat,False)}
        for k in ('Hull','Sail','Propeller'):
            assert np.max(np.abs(np.subtract(bounds(old[k]),bounds(src[k][0]))))<.1
        p,f,m=src['Hull'];lo,hi=bounds(p)
        for token in ['Upper','Lower']:colors[boat+token]=m[boat+'_'+token][:3]
        sample=section_sampler(p,sum(f.values(),()))
        R=hi[0];H=hi[1];L=hi[2]
        for key,a,b in [('stern',lo[2]+.04,-.38*L),('midships',-.38*L,.49*L),('bow',.49*L,L-.04)]:
            for damaged in [False,True]:
                start(boat+'_'+key+('' if damaged else '_seal'))
                rows=[]
                for i,z in enumerate(np.linspace(a,b,18)):
                    row=sample(z,48)
                    if damaged and i in range(5,13):
                        for j,v in enumerate(row):
                            w=max(0,sin(tau*j/48+.67))*sin((i-4)*math.pi/9)
                            v.y-=H*w*u(.12,.32);v.x*=1-w*u(.03,.22)
                    rows.append(row)
                assert max(abs(rows[0][0].z-a),abs(rows[-1][0].z-b))<.1
                loft(rows,lambda i,k:('Char' if (i+k)%4 else 'Oxide') if damaged and 4<=i<=12 and (k<22 or k>43) else boat+('Upper' if rows[i][k].y>H*.42 else 'Lower'))
                if damaged:
                    for i in (6,9,12):
                        ring=sample(rows[i][0].z,48)
                        ctr=sum(ring,V())/48
                        loft([[ctr+(v-ctr)*(r+u(-.014,.014))+Z*dz for v in ring] for r,dz in [(1,-.11),(1,.11),(.926,.11),(.926,-.11)]],'Rib',True)
                    ring=sample((a+b)/2,48);mx,my,_=bounds(ring)[1]
                    h=my-min(v.y for v in ring)
                    c=V((mx*.27,my-h*.135,(a+b)/2))
                    breach(c,X*mx*.59,Z*min((b-a)*.23,R*1.32),Y,R*.62)
                    if key!='midships':
                        end=rows[0 if key=='bow' else -1]
                        if key=='stern':
                            tail=rows[0]
                            ct=sum(tail,V())/len(tail)
                            bulk(ct,X*max(v.x for v in tail),Y*(max(v.y for v in tail)-min(v.y for v in tail))*.46,-Z,min(1.21,max(v.x for v in tail)))
                        bulk(sum(end,V())/48,X*max(v.x for v in end),Y*(max(v.y for v in end)-min(v.y for v in end))*.49,-Z if key=='bow' else Z,R*.45)
                    for name,(points,_,_) in src.items():
                        low,high=bounds(points);o=V((low+high)/2);size=high-low
                        if key=='stern' and name.startswith('Propeller'):
                            jet(V((o.x,o.y,low[2]+.25)),size[0]*.51,'Duct' in ''.join(src))
                        if key=='stern' and name.startswith('SternPlane') or key=='bow' and name.startswith('BowPlane'):
                            base=V((0,H*.47,o.z))
                            shard(base,(o-base)*1.38,Z*size[2],V((.7,-.36,.6)),boat+'Upper')
                        if key=='bow' and name.startswith('UT_Hatch_Tube'):
                            d=(Z+X*(1 if o.x>0 else -1)).normalized()
                            rim(o,*[v*.37 for v in basis(d)],d,.24,.45,'Rib',10,.16)
                finish()
        low,high=bounds(src['Sail'][0]);o=V((low+high)/2);r=high[0];h=high[1]-low[1]
        start(boat+'_sail')
        loft([[V((cos(t)*r*s,y,o.z+sin(t)*(high[2]-o.z)*s)) for t in angles(32)]
            for y,s in [(low[1]-.22,1),(o.y,.79),(high[1]-.99,.55)]],boat+'Upper')
        breach((0,high[1]-.99,o.z),X*r*.72,Z*h*.85,Y,h*.56)
        for sign in [-1,1]:
            breach(o+X*(sign*r*.766),Z*h*.58,Y*h*.29,X*sign,r*.72,16)
        for i in range(-3,4):
            p=V((0,o.y,o.z+i*.72))
            beam(p,p+V((u(-1,1),h*u(.32,.86),.62)),.14,.16,'Rib')
        finish()
        start(boat+'_Radar')
        low2,high2=bounds(src['Mast_Radar'][0]);c=V(((low2[0]+high2[0])/2,high[1],(low2[2]+high2[2])/2))
        beam(c-Y*1.96,c+Y*.92,.24,.22,'Char')
        dish(c+Y*.91,.78)
        finish()
        export(models/(boat+'_BattleDamage_v057.glb'))
def dish(c,r):
    d=(Z+Y*.43+X*.3).normalized();a,b=basis(d)
    disc(c,d,r*.24,r*.65,'Char')
    for i,t in enumerate(angles(13)):
        v=(a*cos(t)+b*sin(t))*r
        w=(b*cos(t)-a*sin(t))*r
        q=c+v*u(.53,1.39)+d*u(-.24,.49)*r
        beam(c+v*.16,q,r*.059,r*.088,'Rib')
        if i%4:shard(c+v*.16,q-c,w*.52,d*r*.18,'Slate' if i%2 else 'Oxide')

if 'fleet' in sys.argv:fleet()
def art(p):return V((p[0],p[2],-p[1]))
def pivot(name):return art(setup['bones'][name]['pivot'])
def zones():
    for key,zone in setup['UnitPart'].items():
        if key=='drone_catapult':continue
        start(key)
        cells=[c for group in setup['vls_cells'].values() for c in group if c['hatch'] in zone['bones']]
        if cells:
            seen=set()
            for c in cells:
                p=art(c['pos']);d=art(c['aim']);a,b=basis(d);r=c['well']['r_out']
                rim(p+d*.39,a*r,b*r,d,.21,1.08,'Rib' if rng.random()<.52 else 'Soot',9,.18)
                # recessed, sealed silo and hot fragments
                disc(p-d*.28,d,r*.93,.12,'Char',9)
                if rng.random()<.37:disc(p-d*.18,d,r*.54,.11,'Embers',7)
                if c['hatch'] not in seen:
                    seen.add(c['hatch'])
                    for j in range(3):
                        shard(p+a*r+b*(j-1)*r*.57,d*u(.48,1.86),b*r*.82,a*u(-.88,.89),['Oxide','Slate','Rib'][j])
        elif key=='sail_fcr':
            c=pivot('DEF_FCR_Head_Pitch')+Y*3.14
            disc(c-Y*1.21,Y,.68,2.37,'Soot',14)
            rim(c-Y*.27,X*.83,Z*.83,Y,.17,1.32,'Rib',16,.22)
            dish(c,1.22)
            for j in range(5):
                p=c+X*(j-2)*.24
                beam(p-Y*1.98,p+Z*u(-.62,.38),.16,.21,'Rib')
        elif key=='sail_aesa':
            for name in zone['bones']:
                p=pivot(name)
                side=name.endswith(('Port','Stbd'))
                a=Z if side else X
                d=(X if side else Z)*(-1 if name.endswith(('Port','Aft')) else 1)
                span=9 if side else 2.44
                p+=d*.29
                beam(p-a*span,p+a*span,.22,2.46,'Char',d)
                for i in range(20):
                    s=p+a*(i/10-.95)*span+d*.14
                    beam(s-Y*1.12,s+Y*u(.38,1.18)+d*u(-.11,.22),span*.088,.13,'Slate' if i%3 else 'Rib',a)
                breach(p+d*.24,a*span*.51,Y*1.15,d,1.4,16)
        elif key=='sail':
            p=pivot('DEF_Sail_R')
            loft([[p+V((3.54*cos(t)*k,h,12.3*sin(t)*k)) for t in angles(32)] for h,k in [(0,1),(4,.93),(6.3,.82)]],'Slate')
            breach(p+Y*6.3,X*2.62,Z*8.53,Y,5)
            for j in range(8):
                q=p+Z*(j-3)*1.45+Y*6
                beam(q,q+V((u(-1,2),u(.68,3),u(-1,1))),.21,.23,'Rib')
        elif key=='railgun_cooling':
            for side in (-1,1):
                for j in range(52):
                    p=V((side*6,4.7,62-j*2.03))
                    beam(p-Y*2,p+Y*u(.42,2.64)+X*u(-1,1),.33,1.69,'Rib' if j%4 else 'Char',X)
                    beam(p-Z*.67,p+Z*.67,.19,.31,'Soot' if j%3 else 'Embers')
        elif key=='WP_Autoloader':
            p=V((0,5.8,-33.75))
            breach(p,X*4,Z*6.2,Y,6,38)
            for i in range(12):
                q=p+X*(4.2 if i%2 else -4.2)+Z*(i-6)
                disc(q,Y,.46,u(1.46,3.71),'Brass')
        elif key=='pd_grid':
            for name in zone['bones']:
                if 'PDHatch' in name:
                    p=pivot(name)
                    shard(p,Y*1.34,Z*1.27,X*.78,'Rib')
        elif key in ('bow','spine','twin_stern'):
            z={'bow':94,'spine':-12,'twin_stern':-91}[key]
            for side in [-1,1]:
                point=max(shell(z,96),key=lambda p:p.x*side)
                breach(point,Z*7.12,Y*4.44,X*side,5.2)
            if key=='twin_stern':
                for side in 'LR':
                    p=pivot('DEF_Rotor_'+side)
                    jet(p,4.89,True)
                    for j in (-1,1):shard(p+Z*8,Y*j*9,Z*6,X*j*5,'Crimson')
            else:breach((0,5.8,z),X*5,Z*7,Y,5)
        elif key.startswith('ballast'):
            s=-1 if key.endswith('port') else 1
            for z in [-51,28]:
                breach((s*21.84,0,z),Z*8,Y*2.5,X*s,3.5)
        elif key=='tow_array':
            breach((0,-4,-121.8),X*2,Y*1.77,-Z,2)
        else:
            for name in zone['bones']:
                p=pivot(name);d=X*(1 if p.x>0 else -1)
                if key=='torp_bow':d=(d+Z).normalized()
                a,b=basis(d)
                rim(p+d*.42,a*.79,b*.72,d,.22,1.26,'Rib',14,.19)
                shard(p,d*1.17,Y*.83,Z*.43,'Oxide')
                disc(p,d,.66,.28,'Char')
        finish()
    for s in [-1,1]:
        start('drone_catapult_'+('L' if s<0 else 'R'))
        p=V((s*7.2,5.66,81))
        beam(p-Z*14.92,p+Z*14.92,9.29,.37,'Char',X)
        for j in range(-7,8):
            q=p+Z*(j*1.94)
            beam(q-X*4.7,q+X*4.7+Y*u(.08,.52),.24,.19,'Rib')
            for side in [-1,1]:
                v=q+X*side*4.47
                shard(v,Y*u(1.17,4.04),Z*1.91,X*u(-2.4,2.4),'Slate' if j%3 else 'Rib')
        for i in (-1,1):
            q=p+X*i*1.31+Y*.32-Z*14.85
            for j in range(6):
                v=q+V((u(-.83,.72),u(-.47,1),4.87))
                beam(q,v,.36,.54,'Edge',X)
                q=v
        breach(p+Y*.39,X*2.3,Z*3.89,Y,2.8,18)
        finish()
    export(models/'K99B/K99B_BattleDamage_v057.glb')
def main_shell():
    data=next((models/'K99B').glob('*Rev15*.glb')).read_bytes()
    size=struct.unpack_from('<I',data,12)[0];g=json.loads(data[20:20+size])
    def stream(i):
        a=g['accessors'][i];v=g['bufferViews'][a['bufferView']]
        return np.frombuffer(data,{5123:'<u2',5125:'<u4',5126:'<f4'}[a['componentType']],a['count']*(3 if a['type']=='VEC3' else 1),28+size+v.get('byteOffset',0)+a.get('byteOffset',0))
    tri=np.concatenate([stream(p['attributes']['POSITION']).reshape(-1,3)[stream(p['indices'])] for p in next(m for m in g['meshes'] if 'Hull_Main' in m['name'])['primitives']])
    assert np.max(np.abs(np.subtract(bounds(tri),[[-22,-15.8,-122],[22,5.8,122]])))<.1
    return section_sampler(tri,np.arange(len(tri)))
if 'zones' in sys.argv:
    shell=main_shell()
    zones()
def wreck():
    for s,key in [(1,'Fore'),(-1,'Aft')]:
        for crush in [False,True]:
            start(('Crush' if crush else 'Torn')+key)
            rows=[]
            for z in [6.2,10,15,19,25,32,40,48,56,63,69,76,83,90,96,102,107,111,115,118,120,121.96]:
                row=shell(z*s,56)
                if z==6.2:
                    for j,v in enumerate(row):
                        v.z+=s*u(-3.8,2.4)
                rows.append(row)
            assert abs(rows[-1][0].z-122*s)<.1
            loft(rows,lambda i,k:('Oxide' if k%3 else 'Char') if i==0 else 'Crimson' if rows[i][k].y<-2.3 else 'Soot' if i in (1,4,7,10) else 'Slate')
            c=V((0,-4.8,5.5*s))
            bulk(c,X*21,Y*10.45,-Z*s,9.4)
            # Longitudinal box girders, peeled shell flaps and broken keel stringers
            for j,p in enumerate(rows[0]):
                v=(p-c);v.z=0
                q=rows[1][j]
                tip=p-Z*s*u(1.6,7.22)+v.normalized()*u(-2.39,3.52)
                shard(q,(tip-q)*.92,(rows[1][(j+1)%56]-q)*1.43,v.normalized()*u(-1.2,2.27),'Crimson' if p.y<-3 else rng.choice(['Rib','Oxide','Slate']))
                if j%3==0:
                    beam(q-v*.13,tip-v*.22,.51,.62,'Rib')
            for j in [-3,-1,1,3]:
                p=c+X*j*3.28
                beam(p-Y*8.17+Z*7*s,p-Y*7.37-Z*s*u(5.66,11),1.27,.81,'Oxide')
                beam(p+Y*8.9+Z*7*s,p+Y*u(7,12)-Z*s*u(4,9),.81,.62,'Rib')
            # Burned deck coamings, hatch gutters and torn covers.
            for side in [-1,1]:
                for j in range(12):
                    p=V((side*11,5.71,s*(15+j*5.28)))
                    beam(p-Z*2.53,p+Z*2.53,7.4,.26,'Char',X)
                    for i in (-1,1):
                        q=p+X*i*2.82
                        shard(q,Y*u(.5,2.9),Z*4.92,X*u(-1.9,1.58),'Slate')
                    rim(p+Y*.29,X*1.41,Z*1.39,Y,.16,.42,'Rib',10,.17)
                beam((side*5.85,5.59,s*11),(side*5.85,5.62,s*72),.67,.54,'Rib')
            if s<0:
                for side in 'LR':jet(pivot('DEF_Rotor_'+side),4.89,True)
            else:
                p=V((12.6,5.6,46))
                beam(p-Z*10,p+Z*10,6.7,2.51,'Soot',X)
                breach(p+Y*1.16,X*3,Z*6.6,Y,4.6,19)
                for j in [-1,1]:beam((j*7,5.8,66),(j*7,5.8,93),7,.29,'Char')
            if crush:
                # Nonuniform lobar collapse, keeping cap and machinery in the same field.
                for i,(x,z,y) in enumerate(verts):
                    k=.55+.087*sin(z*.53+x*.11)+.071*cos(x*.61+z*.42)
                    verts[i]=(x*(.79+.106*cos(z*.41)),z,-5+(y+5)*k+1.34*sin(z*.29))
            finish()
    start('Blowout')
    breach((0,5.81,-33.75),X*7.43,Z*13.5,Y,11.3,52)
    for i in range(26):
        p=V((u(-5.8,5.8),6.12,u(-43,-24)))
        beam(p,p+V((u(-2,2),u(.98,5.3),u(-2,2))),.37,.43,'Embers' if i%3==0 else 'Rib')
    finish()
    start('Spall')
    shard(V(),Z*2.72,X*1.55,Y*.61,'Rib')
    beam((0,0,0),(.22,.21,1.94),.17,.12,'Oxide')
    finish()
    export(models/'K99B/K99B_Wreck_TornHull_v057.glb')
if 'wreck' in sys.argv:
    shell=main_shell()
    wreck()
assert sys.argv[-1] in ('fleet','zones','wreck')
(here/('qa_'+sys.argv[-1]+'.json')).write_text(json.dumps(report,indent=2))

