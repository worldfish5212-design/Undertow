"""Shared Blender 5.2 helpers for the v058 damage packs.

Frames: generators work in the glTF / Unity model frame (metres, +Z bow, +Y up, +X starboard).
Blender objects hold B = (x, -z, y). The custom GLB writer maps back exactly.
"""
import math
import os
import struct
import json
import tempfile
from pathlib import Path

import bpy
import bmesh
import numpy as np
from mathutils import Vector

HERE = Path(__file__).resolve().parent
import sys
sys.path.insert(0, str(HERE))
import glb_io  # noqa: E402
import tex58  # noqa: E402

SMOOTH = math.radians(30)
UV_TILE = 2.5           # metres per texture repeat on generated geometry
TRI_LIMIT = 50000


def to_b(P):
    P = np.asarray(P, 'f8')
    return np.stack([P[..., 0], -P[..., 2], P[..., 1]], -1)


def to_m(B):
    B = np.asarray(B, 'f8')
    return np.stack([B[..., 0], B[..., 2], -B[..., 1]], -1)


def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)


# ----------------------------------------------------------------------------------------------
# Materials
# ----------------------------------------------------------------------------------------------
class MatLib:
    """Blender materials for rendering + glTF definitions for export."""

    def __init__(self, rev15=None):
        self.defs = {}         # name -> dict(kind, gltf material json, images)
        self.rev15 = rev15
        self.tmp = Path(tempfile.mkdtemp(prefix='ut58_'))
        self._img = {}

    def _image(self, key, png):
        if key in self._img:
            return self._img[key]
        f = self.tmp / (key.replace('/', '_') + '.png')
        f.write_bytes(png)
        im = bpy.data.images.load(str(f))
        im.name = key
        self._img[key] = im
        return im

    def _bsdf(self, name, base, rough, metal, albedo=None, normal=None, mr=None, nscale=1.0, alpha_clip=None):
        mat = bpy.data.materials.new(name)
        mat.use_nodes = True
        nt = mat.node_tree
        b = nt.nodes.get('Principled BSDF')
        if b is None:
            for n in list(nt.nodes):
                nt.nodes.remove(n)
            b = nt.nodes.new('ShaderNodeBsdfPrincipled')
            o = nt.nodes.new('ShaderNodeOutputMaterial')
            nt.links.new(b.outputs[0], o.inputs['Surface'])
        b.inputs['Base Color'].default_value = (*base[:3], 1)
        b.inputs['Roughness'].default_value = rough
        b.inputs['Metallic'].default_value = metal
        if albedo is not None:
            t = nt.nodes.new('ShaderNodeTexImage'); t.image = albedo
            nt.links.new(t.outputs['Color'], b.inputs['Base Color'])
            if alpha_clip is not None:
                nt.links.new(t.outputs['Alpha'], b.inputs['Alpha'])
        if mr is not None:
            t = nt.nodes.new('ShaderNodeTexImage'); t.image = mr
            mr.colorspace_settings.name = 'Non-Color'
            sep = nt.nodes.new('ShaderNodeSeparateColor')
            nt.links.new(t.outputs['Color'], sep.inputs['Color'])
            nt.links.new(sep.outputs['Green'], b.inputs['Roughness'])
            nt.links.new(sep.outputs['Blue'], b.inputs['Metallic'])
        if normal is not None:
            t = nt.nodes.new('ShaderNodeTexImage'); t.image = normal
            normal.colorspace_settings.name = 'Non-Color'
            nm = nt.nodes.new('ShaderNodeNormalMap'); nm.inputs['Strength'].default_value = nscale
            nt.links.new(t.outputs['Color'], nm.inputs['Color'])
            nt.links.new(nm.outputs['Normal'], b.inputs['Normal'])
        mat.diffuse_color = (*base[:3], 1)
        return mat

    def get(self, name):
        m = bpy.data.materials.get(name)
        if m is not None:
            return m
        if name in tex58.SPEC:
            alb, nrm, mr, lin, rough, metal = tex58.maps(name)
            A = self._image(name + '_Albedo', alb)
            Nm = self._image(name + '_Normal', nrm)
            MR = self._image(name + '_MR', mr)
            mat = self._bsdf(name, lin, rough, metal, A, Nm, MR)
            self.defs[name] = dict(kind='ut58', images=[(name + '_Albedo', alb), (name + '_Normal', nrm), (name + '_MR', mr)],
                                   json=dict(name=name, doubleSided=False,
                                             pbrMetallicRoughness=dict(baseColorTexture='A', metallicRoughnessTexture='MR',
                                                                       metallicFactor=1.0, roughnessFactor=1.0),
                                             normalTexture='N'))
            return mat
        if self.rev15 is not None and name.startswith('M_K99B_'):
            return self._rev15(name)
        raise KeyError(name)

    def flat(self, name, rgb_lin, rough=.6, metal=.1, tile=None):
        """Factor material (e.g. per-boat hull paint from UTRF colours) with an optional tiling map set."""
        m = bpy.data.materials.get(name)
        if m is not None:
            return m
        if tile:
            alb, nrm, mr, lin, r0, m0 = tex58.maps(tile)
            A = self._image(name + '_Albedo', alb); Nm = self._image(name + '_Normal', nrm); MR = self._image(name + '_MR', mr)
            # tint factor = requested colour / texture mean so the product averages to rgb_lin
            fac = [min(4.0, c / max(t, 1e-3)) for c, t in zip(rgb_lin, lin)]
            mat = self._bsdf(name, rgb_lin, rough, metal, A, Nm, MR)
            # Blender preview: multiply via mix is overkill; use texture straight (close in tone)
            self.defs[name] = dict(kind='ut58', images=[(name + '_Albedo', alb), (name + '_Normal', nrm), (name + '_MR', mr)],
                                   json=dict(name=name, doubleSided=False,
                                             pbrMetallicRoughness=dict(baseColorTexture='A', metallicRoughnessTexture='MR',
                                                                       baseColorFactor=[*fac, 1.0], metallicFactor=1.0,
                                                                       roughnessFactor=1.0),
                                             normalTexture='N'))
            nt = mat.node_tree
            b = nt.nodes['Principled BSDF']
            tex = [n for n in nt.nodes if n.type == 'TEX_IMAGE' and n.image == A][0]
            mix = nt.nodes.new('ShaderNodeMix'); mix.data_type = 'RGBA'; mix.blend_type = 'MULTIPLY'
            mix.inputs['Factor'].default_value = 1
            mix.inputs['B'].default_value = (*fac, 1)
            nt.links.new(tex.outputs['Color'], mix.inputs['A'])
            nt.links.new(mix.outputs['Result'], b.inputs['Base Color'])
            return mat
        mat = self._bsdf(name, rgb_lin, rough, metal)
        self.defs[name] = dict(kind='flat', images=[], json=dict(
            name=name, pbrMetallicRoughness=dict(baseColorFactor=[*rgb_lin, 1.0], metallicFactor=metal, roughnessFactor=rough)))
        return mat

    def _rev15(self, name):
        g = self.rev15
        src = next(m for m in g.g['materials'] if m['name'] == name)
        pbr = src.get('pbrMetallicRoughness', {})
        imgs = {}

        def tex(ref, key):
            if ref is None:
                return None
            ii = g.g['textures'][ref['index']]['source']
            iname = g.g['images'][ii]['name']
            raw = g.image_bytes(ii)
            imgs[key] = (iname, raw)
            return self._image('REV15_' + iname, raw)
        A = tex(pbr.get('baseColorTexture'), 'A')
        MR = tex(pbr.get('metallicRoughnessTexture'), 'MR')
        Nm = tex(src.get('normalTexture'), 'N')
        base = pbr.get('baseColorFactor', [1, 1, 1, 1])
        mat = self._bsdf(name, base, pbr.get('roughnessFactor', 1.0), pbr.get('metallicFactor', 1.0), A, Nm, MR,
                         src.get('normalTexture', {}).get('scale', 1.0), alpha_clip=src.get('alphaCutoff'))
        if src.get('alphaMode') == 'MASK':
            try:
                mat.blend_method = 'CLIP'
            except Exception:
                pass
        self.defs[name] = dict(kind='rev15', src=src, imgs=imgs)
        return mat


# ----------------------------------------------------------------------------------------------
# Geometry builder (model frame)
# ----------------------------------------------------------------------------------------------
class Builder:
    def __init__(self):
        self.V = []
        self.F = []
        self.M = []
        self.n = 0

    def _add(self, P):
        P = np.asarray(P, 'f8').reshape(-1, 3)
        assert np.isfinite(P).all()
        i = self.n
        self.V.append(P)
        self.n += len(P)
        return i

    def face(self, ids, mat):
        self.F.append(tuple(int(i) for i in ids))
        self.M.append(mat)

    def grid(self, P, mat, wrap_u=False, wrap_v=False, flip=False):
        P = np.asarray(P, 'f8')
        nu, nv = P.shape[:2]
        b = self._add(P)
        idx = lambda i, j: b + (i % nu) * nv + (j % nv)  # noqa: E731
        for i in range(nu if wrap_u else nu - 1):
            for j in range(nv if wrap_v else nv - 1):
                q = [idx(i, j), idx(i + 1, j), idx(i + 1, j + 1), idx(i, j + 1)]
                m = mat(i, j) if callable(mat) else mat
                self.face(q[::-1] if flip else q, m)
        return b

    def solid(self, O, I, mats, wrap_u=False):
        """Closed thick sheet between grids O (outer) and I (inner), both (nu, nv, 3).
        mats = (outer, inner, rim) where rim may be callable(edge_name) or a name."""
        O = np.asarray(O, 'f8'); I = np.asarray(I, 'f8')
        nu, nv = O.shape[:2]
        bo = self.grid(O, mats[0], wrap_u)
        bi = self.grid(I, mats[1], wrap_u, flip=True)
        rim = mats[2]
        io = lambda i, j: bo + (i % nu) * nv + j  # noqa: E731
        ii = lambda i, j: bi + (i % nu) * nv + j  # noqa: E731
        for i in range(nu if wrap_u else nu - 1):
            for j, s in ((0, 1), (nv - 1, -1)):
                q = [io(i, j), ii(i, j), ii(i + 1, j), io(i + 1, j)]
                self.face(q if s > 0 else q[::-1], rim if isinstance(rim, str) else rim('v0' if j == 0 else 'v1'))
        if not wrap_u:
            for i, s in ((0, -1), (nu - 1, 1)):
                for j in range(nv - 1):
                    q = [io(i, j), ii(i, j), ii(i, j + 1), io(i, j + 1)]
                    self.face(q if s > 0 else q[::-1], rim if isinstance(rim, str) else rim('u0' if i == 0 else 'u1'))

    def tube(self, path, radius, mat, sides=8, cap_mat=None, up=None):
        """Round bar along a polyline with parallel-transport frames, capped."""
        path = np.asarray(path, 'f8')
        n = len(path)
        r = np.broadcast_to(np.asarray(radius, 'f8'), (n,))
        T = np.gradient(path, axis=0)
        T /= np.linalg.norm(T, axis=1, keepdims=True)
        ref = np.array(up if up is not None else ([0, 1, 0] if abs(T[0][1]) < .9 else [1, 0, 0]), 'f8')
        a = np.cross(T[0], ref); a /= np.linalg.norm(a)
        rows = []
        for k in range(n):
            a = a - T[k] * a.dot(T[k]); a /= np.linalg.norm(a)
            b = np.cross(T[k], a)
            ang = np.arange(sides) * 2 * np.pi / sides
            rows.append(path[k] + r[k] * (np.cos(ang)[:, None] * a + np.sin(ang)[:, None] * b))
        R = np.array(rows)            # (n, sides, 3)
        base = self.grid(R, mat, wrap_v=True)
        cm = cap_mat or mat
        for k, flip in ((0, True), (n - 1, False)):
            c = self._add(path[k][None])
            ids = [base + k * sides + j for j in range(sides)]
            for j in range(sides):
                f = [ids[j], ids[(j + 1) % sides], c]
                self.face(f[::-1] if flip else f, cm)

    def bar(self, path, w, h, mat, up=(0, 1, 0), profile=None):
        """One continuous closed rectangular (or custom-profile) section swept along a polyline."""
        path = np.asarray(path, 'f8')
        T = np.gradient(path, axis=0)
        T /= np.linalg.norm(T, axis=1, keepdims=True)
        prof = np.array(profile if profile is not None else [(-.5 * w, -.5 * h), (.5 * w, -.5 * h), (.5 * w, .5 * h), (-.5 * w, .5 * h)], 'f8')
        upv = np.asarray(up, 'f8')
        rows = []
        for k in range(len(path)):
            a = np.cross(upv, T[k])
            if np.linalg.norm(a) < 1e-6:
                a = np.cross([1, 0, 0], T[k])
            a /= np.linalg.norm(a)
            b = np.cross(T[k], a)
            rows.append([path[k] + a * x + b * y for x, y in prof])
        R = np.array(rows)
        n = len(prof)
        b0 = self.grid(R, mat, wrap_v=True)
        for k, flip in ((0, True), (len(path) - 1, False)):
            ids = [b0 + k * n + j for j in range(n)]
            self.face(ids[::-1] if flip else ids, mat)

    def box(self, p, q, w, h, mat, up=(0, 1, 0), taper=1.0):
        p = np.asarray(p, 'f8'); q = np.asarray(q, 'f8')
        d = q - p; L = np.linalg.norm(d); d /= L
        up = np.asarray(up, 'f8')
        a = np.cross(up, d)
        if np.linalg.norm(a) < 1e-6:
            a = np.cross([1, 0, 0], d)
        a /= np.linalg.norm(a)
        b = np.cross(d, a)
        sq = np.array([[-1, -1], [1, -1], [1, 1], [-1, 1]], 'f8') * .5
        O = np.array([[c + a * (x * w * s) + b * (y * h * s) for x, y in sq] for c, s in ((p, 1), (q, taper))])
        b0 = self.grid(O, mat, wrap_v=True)
        self.face([b0 + 3, b0 + 2, b0 + 1, b0 + 0], mat)
        self.face([b0 + 4, b0 + 5, b0 + 6, b0 + 7], mat)

    def extend(self, other):
        off = self.n
        for P in other.V:
            self._add(P)
        for f, m in zip(other.F, other.M):
            self.face([i + off for i in f], m)

    def to_object(self, name, lib, uv_tile=UV_TILE):
        V = to_b(np.concatenate(self.V)) if self.V else np.zeros((0, 3))
        me = bpy.data.meshes.new(name)
        me.from_pydata(V.tolist(), [], self.F)
        me.validate(clean_customdata=False)
        keys = list(dict.fromkeys(self.M))
        for k in keys:
            me.materials.append(lib.get(k))
        me.polygons.foreach_set('material_index', np.array([keys.index(k) for k in self.M], 'i4'))
        ob = bpy.data.objects.new(name, me)
        bpy.context.scene.collection.objects.link(ob)
        box_uv(me, uv_tile)
        return ob


def box_uv(me, tile=UV_TILE, faces=None):
    """Box-project UVs (per face dominant axis) in Blender space."""
    if not me.uv_layers:
        me.uv_layers.new(name='UVMap')
    uv = me.uv_layers.active.data
    co = np.zeros(len(me.vertices) * 3); me.vertices.foreach_get('co', co); co = co.reshape(-1, 3)
    lv = np.zeros(len(me.loops), 'i4'); me.loops.foreach_get('vertex_index', lv)
    ls = np.zeros(len(me.polygons), 'i4'); me.polygons.foreach_get('loop_start', ls)
    lt = np.zeros(len(me.polygons), 'i4'); me.polygons.foreach_get('loop_total', lt)
    nrm = np.zeros(len(me.polygons) * 3); me.polygons.foreach_get('normal', nrm); nrm = nrm.reshape(-1, 3)
    out = np.zeros((len(me.loops), 2)); uv.foreach_get('uv', out.reshape(-1))
    out = out.reshape(-1, 2)
    sel = range(len(me.polygons)) if faces is None else faces
    for f in sel:
        k = int(np.argmax(np.abs(nrm[f])))
        a, b = (k + 1) % 3, (k + 2) % 3
        for l in range(ls[f], ls[f] + lt[f]):
            p = co[lv[l]]
            out[l] = (p[a] / tile, p[b] / tile)
    uv.foreach_set('uv', out.reshape(-1))


# ----------------------------------------------------------------------------------------------
# Rev15 import
# ----------------------------------------------------------------------------------------------
def rev15_object(g, mesh_name, lib, obj_name=None, tri_mask=None):
    """Static bind-pose copy of a Rev15 mesh with original UVs and material slot names.
    Vertex attribute 'bone' (int) indexes BONES list; coincident verts merged."""
    m = g.mesh(mesh_name)
    P, T, UV = m['P'], m['T'], m['UV']
    mats = m['mat']
    if tri_mask is not None:
        T = T[tri_mask]; mats = mats[tri_mask]
    used = np.unique(T)
    remap = -np.ones(len(P), 'i8'); remap[used] = np.arange(len(used))
    T2 = remap[T]
    Pb = to_b(P[used])
    me = bpy.data.meshes.new(obj_name or mesh_name)
    me.from_pydata(Pb.tolist(), [], T2.tolist())
    keys = list(dict.fromkeys(mats.tolist()))
    for k in keys:
        me.materials.append(lib.get(k))
    me.polygons.foreach_set('material_index', np.array([keys.index(k) for k in mats], 'i4'))
    uvl = me.uv_layers.new(name='UVMap')
    luv = UV[T].reshape(-1, 2).copy(); luv[:, 1] = 1 - luv[:, 1]
    uvl.data.foreach_set('uv', luv.reshape(-1))
    bones = m.get('bone')
    att = me.attributes.new('bone', 'INT', 'POINT')
    att.data.foreach_set('value', np.array([bone_id(b) for b in bones[used]], 'i4'))
    ob = bpy.data.objects.new(obj_name or mesh_name, me)
    bpy.context.scene.collection.objects.link(ob)
    bm = bmesh.new(); bm.from_mesh(me)
    # merge glTF seam splits per dominant bone, so separately animated parts that touch in a
    # posed state (e.g. railgun fold joint) stay separate closed shells
    lay = bm.verts.layers.int.get('bone')
    groups = {}
    for v in bm.verts:
        groups.setdefault(v[lay] if lay else 0, []).append(v)
    for vs in groups.values():
        bmesh.ops.remove_doubles(bm, verts=vs, dist=1e-4)
    bm.to_mesh(me); bm.free()
    return ob


BONES = []


def bone_id(name):
    if name not in BONES:
        BONES.append(name)
    return BONES.index(name)


def join(objs, name):
    objs = [o for o in objs if o is not None and len(o.data.polygons)]
    with bpy.context.temp_override(active_object=objs[0], selected_editable_objects=objs, object=objs[0]):
        bpy.ops.object.join()
    objs[0].name = name
    objs[0].data.name = name
    return objs[0]


def get_co(ob):
    me = ob.data
    co = np.zeros(len(me.vertices) * 3); me.vertices.foreach_get('co', co)
    return to_m(co.reshape(-1, 3))


def set_co(ob, P):
    ob.data.vertices.foreach_set('co', to_b(P).astype('f4').reshape(-1))
    ob.data.update()


def decimate(ob, ratio):
    if ratio >= .999:
        return
    mod = ob.modifiers.new('dec', 'DECIMATE')
    mod.ratio = ratio
    mod.use_collapse_triangulate = True
    with bpy.context.temp_override(object=ob, active_object=ob):
        bpy.ops.object.modifier_apply(modifier=mod.name)


# ----------------------------------------------------------------------------------------------
# Finishing + QA
# ----------------------------------------------------------------------------------------------
def finish(ob, merge=1e-5, smooth=True):
    me = ob.data
    bm = bmesh.new(); bm.from_mesh(me)
    if merge:
        bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=merge)
    bmesh.ops.triangulate(bm, faces=bm.faces[:], quad_method='BEAUTY', ngon_method='BEAUTY')
    bmesh.ops.dissolve_degenerate(bm, dist=1e-5, edges=bm.edges[:])
    bmesh.ops.triangulate(bm, faces=bm.faces[:])
    bad = [f for f in bm.faces if f.calc_area() < 1e-8]
    if bad:
        bmesh.ops.delete(bm, geom=bad, context='FACES')
    loose = [v for v in bm.verts if not v.link_faces]
    if loose:
        bmesh.ops.delete(bm, geom=loose, context='VERTS')
    orient(bm)
    bm.to_mesh(me); bm.free()
    if smooth:
        me.shade_smooth()
        me.set_sharp_from_angle(angle=SMOOTH)
    me.update()
    return ob


def repair(ob, fill_mat_index=None, rounds=4):
    """Make every island closed 2-manifold: drop fans on >2-face edges, refill open loops."""
    me = ob.data
    bm = bmesh.new(); bm.from_mesh(me)
    def _vol(grp):
        ref = grp[0].verts[0].co.copy(); v = 0.0
        for f in grp:
            a, b, c = [x.co - ref for x in f.verts[:3]]
            v += a.dot(b.cross(c)) / 6
        return abs(v)
    debris = []
    for grp in islands(bm):
        if len(grp) > 6:
            continue
        area = sum(f.calc_area() for f in grp)
        if area < .5 or (area > 4 and _vol(grp) < .02 * area ** 1.5):   # crumbs, or big plates collapsed to paper tetrahedra
            debris += grp
    if debris:
        bmesh.ops.delete(bm, geom=debris, context='FACES')
        bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context='VERTS')
    for rnd in range(rounds + 2):
        bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-6)
        bv = list({v for e in bm.edges if e.is_boundary for v in e.verts})
        if bv:
            bmesh.ops.remove_doubles(bm, verts=bv, dist=.015)      # collapse millimetre slits
        bad = {f for e in bm.edges if len(e.link_faces) > 2 for f in e.link_faces}
        if bad:
            bmesh.ops.delete(bm, geom=list(bad), context='FACES')
        loose = [v for v in bm.verts if not v.link_faces]
        if loose:
            bmesh.ops.delete(bm, geom=loose, context='VERTS')
        wire = [e for e in bm.edges if not e.link_faces]
        if wire:
            bmesh.ops.delete(bm, geom=wire, context='EDGES')
        bnd = [e for e in bm.edges if e.is_boundary]
        if not bnd and not bad:
            break
        if bnd and rnd >= 2:
            _fan_fill(bm, bnd, fill_mat_index)
            bad0 = [f for f in bm.faces if f.calc_area() < 1e-8]
            if bad0:
                bmesh.ops.delete(bm, geom=bad0, context='FACES')
        elif bnd:
            res = bmesh.ops.holes_fill(bm, edges=bnd, sides=0)
            if fill_mat_index is not None:
                for f in res['faces']:
                    f.material_index = fill_mat_index
            bmesh.ops.triangulate(bm, faces=res['faces'])
            left = [e for e in bm.edges if e.is_boundary]
            if left:
                _fan_fill(bm, left, fill_mat_index)
    bad = [f for f in bm.faces if f.calc_area() < 1e-8]
    if bad:
        bmesh.ops.delete(bm, geom=bad, context='FACES')
    orient(bm)
    bm.to_mesh(me); bm.free(); me.update()
    me.shade_smooth()
    me.set_sharp_from_angle(angle=SMOOTH)
    me.update()


def _fan_fill(bm, edges, mat):
    """Close leftover boundary loops (incl. bow-tie vertices) with a centroid fan."""
    todo = set(edges)
    while todo:
        e0 = todo.pop()
        loop = [e0.verts[0], e0.verts[1]]
        used = {e0}
        while True:
            v = loop[-1]
            nxt = [e for e in v.link_edges if e in todo and e not in used]
            if not nxt:
                break
            e = nxt[0]; used.add(e); todo.discard(e)
            w = e.other_vert(v)
            if w == loop[0]:
                break
            loop.append(w)
        if len(loop) < 3:
            continue
        c = bm.verts.new(sum((v.co for v in loop), Vector()) / len(loop))
        for a, b in zip(loop, loop[1:] + loop[:1]):
            try:
                f = bm.faces.new([b, a, c])
                if mat is not None:
                    f.material_index = mat
            except ValueError:
                pass


def islands(bm):
    bm.faces.ensure_lookup_table()
    left = set(bm.faces)
    out = []
    while left:
        f0 = left.pop(); grp = [f0]; k = 0
        while k < len(grp):
            f = grp[k]; k += 1
            for e in f.edges:
                for g in e.link_faces:
                    if g in left:
                        left.remove(g); grp.append(g)
        out.append(grp)
    return out


def orient(bm):
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    for grp in islands(bm):
        ref = grp[0].verts[0].co.copy()
        vol = 0.0
        for f in grp:
            a, b, c = [v.co - ref for v in f.verts[:3]]
            vol += a.dot(b.cross(c))
        if vol < 0:
            bmesh.ops.reverse_faces(bm, faces=grp)
    bm.normal_update()


def qa(ob):
    me = ob.data
    bm = bmesh.new(); bm.from_mesh(me)
    nm_e = [e for e in bm.edges if len(e.link_faces) > 2]
    nonman = len(nm_e)
    nm_where = [np.round(to_m(np.array((e.verts[0].co + e.verts[1].co) / 2)), 2).tolist() + [len(e.link_faces)] for e in nm_e[:4]]
    boundary = sum(1 for e in bm.edges if len(e.link_faces) < 2)
    zero = sum(1 for f in bm.faces if f.calc_area() < 1e-8)
    co = np.array([v.co for v in bm.verts]) if bm.verts else np.zeros((0, 3))
    isl = islands(bm)
    inverted = 0
    flat = 0
    bad_isl = []
    for grp in isl:
        ref = grp[0].verts[0].co.copy(); vol = 0.0; area = 0.0
        for f in grp:
            a, b, c = [v.co - ref for v in f.verts[:3]]
            vol += a.dot(b.cross(c)) / 6
            area += f.calc_area()
        if abs(vol) < 2e-3 * area ** 1.5:      # zero-volume sheet (decal / louvre): orientation n/a
            flat += 1
        elif vol < 0:
            inverted += 1
            pts = np.array([v.co for f in grp for v in f.verts])
            bad_isl.append(dict(faces=len(grp), vol=round(vol, 4), area=round(area, 3), center=np.round(to_m(pts.mean(0)), 2).tolist()))
    nonunit = sum(1 for f in bm.faces if abs(f.normal.length - 1) > 1e-3)
    tris = len(bm.faces)
    bm.free()
    P = to_m(co)
    r = dict(tris=tris, verts=len(me.vertices), islands=len(isl), nonmanifold_edges=nonman, nonmanifold_where=nm_where, boundary_edges=boundary,
             zero_area=zero, inverted_islands=int(inverted), inverted_detail=bad_isl[:5], flat_sheet_islands=int(flat), nonunit_normals=nonunit, nan=bool(not np.isfinite(co).all()),
             bounds=[np.round(P.min(0), 3).tolist(), np.round(P.max(0), 3).tolist()] if len(P) else None,
             materials=[m.name for m in me.materials])
    r['pass'] = bool(tris < TRI_LIMIT and nonman == 0 and boundary == 0 and zero == 0 and not inverted and not r['nan']
                     and nonunit == 0)
    return r


# ----------------------------------------------------------------------------------------------
# GLB writer (positions/normals/tangents/uv, u32 indices, one primitive per material)
# ----------------------------------------------------------------------------------------------
def _corner_arrays(ob):
    me = ob.data
    me.calc_tangents(uvmap=me.uv_layers.active.name)
    nl = len(me.loops)
    lv = np.zeros(nl, 'i4'); me.loops.foreach_get('vertex_index', lv)
    cn = np.zeros(nl * 3, 'f4'); me.corner_normals.foreach_get('vector', cn)
    tg = np.zeros(nl * 3, 'f4'); me.loops.foreach_get('tangent', tg)
    bs = np.zeros(nl, 'f4'); me.loops.foreach_get('bitangent_sign', bs)
    uv = np.zeros(nl * 2, 'f4'); me.uv_layers.active.data.foreach_get('uv', uv)
    co = np.zeros(len(me.vertices) * 3, 'f4'); me.vertices.foreach_get('co', co)
    mi = np.zeros(len(me.polygons), 'i4'); me.polygons.foreach_get('material_index', mi)
    fn = np.zeros(len(me.polygons) * 3, 'f4'); me.polygons.foreach_get('normal', fn)
    cn = cn.reshape(-1, 3)
    bad = np.linalg.norm(cn, axis=1) < 1e-6          # sliver corners: fall back to the face normal
    if bad.any():
        cn[bad] = np.repeat(fn.reshape(-1, 3), 3, axis=0)[bad]
    lt = np.zeros(len(me.polygons), 'i4'); me.polygons.foreach_get('loop_total', lt)
    assert (lt == 3).all(), ob.name
    me.free_tangents()
    return dict(lv=lv, cn=cn, tg=tg.reshape(-1, 3), bs=bs, uv=uv.reshape(-1, 2), co=co.reshape(-1, 3),
                mi=np.repeat(mi, 3), mats=[m.name for m in me.materials])


def _layout(c):
    """Deduplicate corners per material. Returns list of (material, rep_loops, indices)."""
    prims = []
    q = np.concatenate([c['lv'][:, None].astype('f8'), np.round(c['cn'] * 1e3), np.round(c['uv'] * 1e5),
                        np.round(c['tg'] * 20), c['bs'][:, None]], 1)
    for k, name in enumerate(c['mats']):
        loops = np.nonzero(c['mi'] == k)[0]
        if not len(loops):
            continue
        _, first, inv = np.unique(q[loops], axis=0, return_index=True, return_inverse=True)
        prims.append((name, loops[first], inv.reshape(-1).astype('u4')))
    return prims


TANGENT_W = 1.0    # glTF w == Blender bitangent_sign (matches 94% of Rev15 TANGENT data; rest are mirrored seams)


def write_glb(path, objects, lib, morph_pairs=None, extras=None):
    """objects: ordered list of Blender objects (node name = object name).
    morph_pairs: {target_name: source_name} -> target reuses source corner layout (identical topology)."""
    morph_pairs = morph_pairs or {}
    bin_ = bytearray()
    g = dict(asset=dict(version='2.0', generator='Undertow v058 forge (Blender 5.2)'), scene=0,
             scenes=[dict(name='Scene', nodes=[])], nodes=[], meshes=[], accessors=[], bufferViews=[],
             buffers=[dict(byteLength=0)], materials=[], textures=[], images=[], samplers=[dict(magFilter=9729, minFilter=9987)])
    if extras:
        g['asset']['extras'] = extras

    def view(data, target=None):
        while len(bin_) % 4:
            bin_.append(0)
        off = len(bin_); bin_.extend(data)
        v = dict(buffer=0, byteOffset=off, byteLength=len(data))
        if target:
            v['target'] = target
        g['bufferViews'].append(v)
        return len(g['bufferViews']) - 1

    def acc(arr, typ, comp=5126, target=34962, minmax=False):
        arr = np.ascontiguousarray(arr)
        a = dict(bufferView=view(arr.tobytes(), target), componentType=comp, count=int(arr.shape[0]), type=typ)
        if minmax:
            a['min'] = arr.min(0).tolist(); a['max'] = arr.max(0).tolist()
        g['accessors'].append(a)
        return len(g['accessors']) - 1

    mat_index = {}
    img_index = {}

    def image(key, png, extra=None):
        if key not in img_index:
            im = dict(bufferView=view(png), mimeType='image/png', name=key)
            if extra:
                im['extras'] = extra
            g['images'].append(im)
            g['textures'].append(dict(sampler=0, source=len(g['images']) - 1))
            img_index[key] = len(g['textures']) - 1
        return img_index[key]

    def material(name):
        if name in mat_index:
            return mat_index[name]
        d = lib.defs[name]
        if d['kind'] == 'rev15':
            js = json.loads(json.dumps(d['src']))
            for key in ('A', 'MR', 'N'):
                if key in d['imgs']:
                    iname, raw = d['imgs'][key]
                    small = lib.proxy_png(iname, raw, key)
                    ti = image(iname, small, dict(ut58_proxy_of='K99B_Rev15_Undertow.glb', note='256px proxy; loader binds Rev15 2K maps by material name'))
                    if key == 'A':
                        js['pbrMetallicRoughness']['baseColorTexture'] = dict(index=ti)
                    elif key == 'MR':
                        js['pbrMetallicRoughness']['metallicRoughnessTexture'] = dict(index=ti)
                    else:
                        js['normalTexture'] = dict(index=ti, scale=d['src']['normalTexture'].get('scale', 1))
            js['extras'] = dict(ut58_shared='K99B_Rev15')
        else:
            js = json.loads(json.dumps(d['json']))
            imgs = dict(zip(('A', 'N', 'MR'), d['images']))
            pbr = js.get('pbrMetallicRoughness', {})
            for k in ('baseColorTexture', 'metallicRoughnessTexture'):
                if k in pbr:
                    key, png = imgs[pbr[k]]
                    pbr[k] = dict(index=image(key, png))
            if 'normalTexture' in js:
                key, png = imgs['N']
                js['normalTexture'] = dict(index=image(key, png), scale=1.0)
        g['materials'].append(js)
        mat_index[name] = len(g['materials']) - 1
        return mat_index[name]

    layouts = {}
    report = {}
    for ob in objects:
        c = _corner_arrays(ob)
        src = morph_pairs.get(ob.name)
        if src:
            prims = layouts[src]
            assert len(c['lv']) == len(layouts[src + '#c']['lv']) and (c['lv'] == layouts[src + '#c']['lv']).all(), ob.name
        else:
            prims = _layout(c)
            layouts[ob.name] = prims; layouts[ob.name + '#c'] = c
        P = []
        mesh = dict(name=ob.name, primitives=[])
        nv = 0
        for name, rep, idx in prims:
            lv = c['lv'][rep]
            pos = to_m(c['co'][lv]).astype('f4')
            nrm = to_m(c['cn'][rep]).astype('f4')
            nrm /= np.maximum(np.linalg.norm(nrm, axis=1, keepdims=True), 1e-12)
            tg = to_m(c['tg'][rep]).astype('f4')
            tl = np.linalg.norm(tg, axis=1, keepdims=True)
            fallback = np.cross(nrm, np.where(np.abs(nrm[:, 1:2]) < .9, [[0, 1, 0]], [[1, 0, 0]]).astype('f4'))
            tg = np.where(tl > 1e-6, tg / np.maximum(tl, 1e-12), fallback / np.linalg.norm(fallback, axis=1, keepdims=True))
            tg4 = np.concatenate([tg, (c['bs'][rep] * TANGENT_W)[:, None]], 1).astype('f4')
            tg4[:, 3] = np.where(tg4[:, 3] >= 0, 1.0, -1.0)
            uv = c['uv'][rep].copy(); uv[:, 1] = 1 - uv[:, 1]
            assert np.isfinite(pos).all() and np.isfinite(nrm).all() and np.isfinite(tg4).all() and np.isfinite(uv).all()
            attrs = dict(POSITION=acc(pos, 'VEC3', minmax=True), NORMAL=acc(nrm, 'VEC3'), TANGENT=acc(tg4, 'VEC4'),
                         TEXCOORD_0=acc(uv.astype('f4'), 'VEC2'))
            ind = acc(idx.astype('u4'), 'SCALAR', 5125, 34963)
            mesh['primitives'].append(dict(attributes=attrs, indices=ind, material=material(name)))
            nv += len(rep)
        g['meshes'].append(mesh)
        g['nodes'].append(dict(name=ob.name, mesh=len(g['meshes']) - 1))
        g['scenes'][0]['nodes'].append(len(g['nodes']) - 1)
        report[ob.name] = dict(gltf_vertices=int(nv), gltf_triangles=int(sum(len(i) for _, _, i in prims) // 3))
    if not g['images']:
        for k in ('images', 'textures', 'samplers'):
            g.pop(k)
    while len(bin_) % 4:
        bin_.append(0)
    g['buffers'][0]['byteLength'] = len(bin_)
    js = json.dumps(g, separators=(',', ':')).encode()
    js += b' ' * (-len(js) % 4)
    blob = struct.pack('<4sII', b'glTF', 2, 12 + 8 + len(js) + 8 + len(bin_)) + struct.pack('<I4s', len(js), b'JSON') + js + \
        struct.pack('<I4s', len(bin_), b'BIN\0') + bytes(bin_)
    Path(path).write_bytes(blob)
    return report, len(blob)


def _proxy_png(self, iname, raw, key, size=256):
    k = 'PROXY_' + iname
    if k in self._img:
        return self._img[k]
    f = self.tmp / ('proxy_' + iname.replace('/', '_') + '.png')
    f.write_bytes(raw)
    im = bpy.data.images.load(str(f))
    im.colorspace_settings.name = 'sRGB' if key == 'A' else 'Non-Color'
    im.scale(size, size)
    px = np.zeros(size * size * 4, 'f4'); im.pixels.foreach_get(px)
    px = px.reshape(size, size, 4)[::-1]
    if key == 'A':
        arr = (np.clip(px, 0, 1) * 255).round().astype('u1')   # stored values already sRGB-encoded bytes/255
        out = tex58._png(arr if arr[..., 3].min() < 255 else arr[..., :3])
    else:
        out = tex58._png((np.clip(px[..., :3], 0, 1) * 255).round().astype('u1'))
    bpy.data.images.remove(im)
    self._img[k] = out
    return out


MatLib.proxy_png = _proxy_png


# ----------------------------------------------------------------------------------------------
# Readback audit (independent of Blender data): parse written GLB and verify invariants
# ----------------------------------------------------------------------------------------------
def audit_glb(path, pairs=None):
    g = glb_io.Glb(path)
    out = {}
    for node in g.g['nodes']:
        mesh = g.g['meshes'][node['mesh']]
        tris = 0; verts = 0; ok = True; mats = []
        for p in mesh['primitives']:
            P = g.accessor(p['attributes']['POSITION']); N = g.accessor(p['attributes']['NORMAL'])
            T = g.accessor(p['attributes']['TANGENT']); UV = g.accessor(p['attributes']['TEXCOORD_0'])
            I = g.accessor(p['indices']).reshape(-1, 3)
            tri = P[I]
            area = np.linalg.norm(np.cross(tri[:, 1] - tri[:, 0], tri[:, 2] - tri[:, 0]), axis=1) * .5
            ok &= bool(np.isfinite(P).all() and np.isfinite(N).all() and np.isfinite(T).all() and np.isfinite(UV).all())
            ok &= bool(np.abs(np.linalg.norm(N, axis=1) - 1).max() < 1e-3 and np.abs(np.linalg.norm(T[:, :3], axis=1) - 1).max() < 1e-3)
            ok &= bool((area > 1e-9).all()) and bool(I.max() < len(P))
            tris += len(I); verts += len(P)
            mats.append(g.g['materials'][p['material']]['name'])
        out[node['name']] = dict(tris=int(tris), verts=int(verts), stream_ok=ok, materials=mats)
    for a, b in (pairs or {}).items():
        out[a]['same_topology_as'] = b
        out[a]['topology_match'] = bool(out[a]['verts'] == out[b]['verts'] and out[a]['tris'] == out[b]['tris'])
        ma = g.g['meshes'][next(n['mesh'] for n in g.g['nodes'] if n['name'] == a)]
        mb = g.g['meshes'][next(n['mesh'] for n in g.g['nodes'] if n['name'] == b)]
        same_idx = all((g.accessor(pa['indices']) == g.accessor(pb['indices'])).all() for pa, pb in zip(ma['primitives'], mb['primitives']))
        out[a]['index_buffers_identical'] = bool(same_idx)
    return out
