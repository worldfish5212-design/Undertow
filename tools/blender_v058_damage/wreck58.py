"""K-99B torn-hull sinking wreck (v058).

The exterior is the shipped Rev15 GLB, skinned into the assembled-railgun pose
(K99B_03_Railgun_Assemble at 80 %), cut by Blender bisect_plane at a frame station and
stepped back along plate seams. Original Rev15 UVs and material names are kept on every
exterior face. A double-hull cutaway is generated behind each tear:
outer light hull (thickened 0.35 m band, red-oxide inside, torn-steel rims), 8-14 curled plates,
ballast-tank webs and Kingston valves, pressure hull with T-section ring frames at 1.2 m,
bent decks, buckled watertight bulkhead with stiffeners, catenary service pipes and cable
trays, and split VLS tubes. Crush* = Torn* with the same topology and a smooth field:
sin^2 inter-frame dishing in 3 adjacent bays + one 4-lobe compartment buckle.
"""
import math
import random
import sys
from pathlib import Path

import bpy
import bmesh
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

sys.path.insert(0, str(Path(__file__).resolve().parent))
import lib58 as L          # noqa: E402
from glb_io import Glb, Poser, REV15, setup, art  # noqa: E402

POSE = ('K99B_03_Railgun_Assemble', 0.80)
Z_TEAR = 3.0
PITCH = 1.2                     # ring-frame pitch
NRINGS = 10                     # cutaway depth = 12 m
DEPTH = NRINGS * PITCH
BAND = 6 * PITCH                # thickened outer-skin band / ballast-space transverse frame
C_AXIS = np.array([0.0, -5.6])  # pressure hull axis (x, y)
R_PH = 8.8                      # pressure hull outer radius
T_PH = 0.30
SKIN = 0.35                     # outer light-hull band thickness
EXTERIOR_TARGET = {'Fore': 28500, 'Aft': 25000}
STEP_PLANES = [PITCH, 2 * PITCH, 3 * PITCH, 4 * PITCH]
BAYS = [(15.6, 1.2), (18.0, 1.5)]          # hungry-horse dishing in 2 adjacent bays between 3 rigid ring frames
BAY_LEN = 2.4
BAY_PLANES = [float(x) for x in np.arange(15.6, 20.41, 0.6)]


def plane(s):
    """Tear plane for half s (+1 fore, -1 aft): point and unit normal pointing INTO the half."""
    n = np.array([0.035, -0.02, 1.0]); n /= np.linalg.norm(n)
    return np.array([0.0, 0.0, Z_TEAR]), n * s


def dist(P, s):
    p0, n = plane(s)
    return (np.asarray(P) - p0) @ n


def theta(P):
    P = np.asarray(P)
    return np.mod(np.arctan2(P[..., 1] - C_AXIS[1], P[..., 0] - C_AXIS[0]), 2 * np.pi)


class Tear:
    """Plate-seam step pattern of one half."""

    def __init__(self, s, rng):
        self.s = s
        n = 14
        w = np.array([rng.uniform(.7, 1.3) for _ in range(n)]); w *= 2 * np.pi / w.sum()
        self.edges = np.concatenate([[0], np.cumsum(w)]) + rng.uniform(0, .4)
        pattern = [0, 2, 1, 3, 0, 1, 4, 2, 0, 3, 1, 2, 0, 1] if s > 0 else [1, 3, 0, 2, 1, 0, 2, 4, 1, 0, 3, 1, 2, 0]
        self.depth = np.array(pattern, 'i4')                 # rings of outer skin torn away per column
        self.ph_depth = np.array([max(0, d - 1 + (i % 3 == 0)) for i, d in enumerate(pattern)], 'i4')
        self.rng = rng

    def col(self, th):
        th = np.mod(np.asarray(th) - self.edges[0], 2 * np.pi) + self.edges[0]
        return np.clip(np.searchsorted(self.edges, th, side='right') - 1, 0, len(self.depth) - 1)

    def cut(self, th, which='outer'):
        d = self.depth if which == 'outer' else self.ph_depth
        return d[self.col(th)] * PITCH


# ----------------------------------------------------------------------------------------------
def posed_meshes(g):
    ps = Poser(g)
    W = ps.world(ps.local(POSE[0], ps.duration(POSE[0]) * POSE[1]))
    out = {}
    for n in g.mesh_names():
        m = g.mesh(n)
        m = dict(m); m['P'] = ps.skin(m, W)
        out[n] = m
    return out


def rev15_from(meshdict, name, lib, obj_name=None):
    """lib58.rev15_object on an already-posed mesh dict. The loader lights *RadiatorCore emissive:
    a sunken wreck never glows, so those faces become M_UT58_Soot."""
    meshdict = dict(meshdict)
    mat = meshdict['mat'].astype(str)
    meshdict['mat'] = np.where(np.char.endswith(mat, 'RadiatorCore'), 'M_UT58_Soot', mat)

    class G:
        def mesh(self, _):
            return meshdict
    return L.rev15_object(G(), name, lib, obj_name)


def bend_lance(P, bones, s):
    """Snapped railgun: barrel ends sag toward the break about a hinge 11 m inside the half."""
    P = P.copy()
    d = dist(P, s)
    hinge_d, y_h = 11.0, 10.4
    sel = (P[:, 1] > 6.6) & (d < hinge_d)
    k = np.clip((hinge_d - d[sel]) / hinge_d, 0, 1.3)
    a = np.radians(10.0) * k ** 1.5
    z_h = Z_TEAR + s * hinge_d
    dz = P[sel, 2] - z_h
    dy = P[sel, 1] - y_h
    # rotate in the (z, y) plane so the free end (toward the tear) drops
    sg = -s
    P[sel, 2] = z_h + dz * np.cos(a) + sg * dy * np.sin(a) * 0
    P[sel, 1] = y_h + dy * np.cos(a) - np.abs(dz) * np.sin(a)
    return P


def tilt_sail(P):
    a = math.radians(8.0)
    cx, cy = 12.5, 5.8
    x, y = P[:, 0] - cx, P[:, 1] - cy
    w = np.clip((P[:, 1] - 1.0) / 6.0, 0, 1)        # bottom stays seated
    aa = a * w
    P = P.copy()
    P[:, 0] = cx + x * np.cos(aa) + y * np.sin(aa)
    P[:, 1] = cy - x * np.sin(aa) + y * np.cos(aa) - .35 * w
    return P


def bend_blades(P, bones, setupj):
    """Two blades per pumpjet rotor bent aft at the tips, one chipped (tip folded hard)."""
    P = P.copy()
    for side in 'LR':
        sel = np.array([b == 'DEF_Rotor_' + side for b in bones])
        if not sel.any():
            continue
        c = art(setupj['bones']['DEF_Rotor_' + side]['pivot'])
        Q = P[sel] - c
        r = np.hypot(Q[:, 0], Q[:, 1])
        R = r.max()
        ang = np.mod(np.arctan2(Q[:, 1], Q[:, 0]), 2 * np.pi)
        for a0, deg in ((0.6 if side == 'L' else 2.1, 24.0), (3.4 if side == 'L' else 4.6, 48.0)):
            m = (np.abs(np.angle(np.exp(1j * (ang - a0)))) < .38) & (r > .5 * R)
            k = np.clip((r - .5 * R) / (.5 * R), 0, 1)
            Q[m, 2] -= np.sin(np.radians(deg) * k[m]) * (r[m] - .5 * R)
            Q[m, 0] *= 1 - .1 * k[m]; Q[m, 1] *= 1 - .1 * k[m]
        P[sel] = Q + c
    return P


# ----------------------------------------------------------------------------------------------
def bisect_keep(ob, s, fill_mat, extra_planes=(), tear=None):
    """bisect_plane at the tear, keep half s; optional plate-seam step-back of the outer zone;
    fill each open loop with a torn-steel cap."""
    me = ob.data
    p0, n = plane(s)
    co = L.to_b(p0); no = L.to_b(n)
    bm = bmesh.new(); bm.from_mesh(me)
    for k in extra_planes:
        geom = bm.verts[:] + bm.edges[:] + bm.faces[:]
        bmesh.ops.bisect_plane(bm, geom=geom, plane_co=Vector(L.to_b(p0 + n * k)), plane_no=Vector(no), dist=1e-4)
    geom = bm.verts[:] + bm.edges[:] + bm.faces[:]
    bmesh.ops.bisect_plane(bm, geom=geom, plane_co=Vector(co), plane_no=Vector(no), dist=1e-4, clear_inner=True)
    if tear is not None:
        kill = []
        for f in bm.faces:
            c = L.to_m(np.array(f.calc_center_median()))
            if np.hypot(c[0] - C_AXIS[0], c[1] - C_AXIS[1]) > 9.4 and dist(c, s) < tear.cut(theta(c)) - 1e-3:
                kill.append(f)
        if kill:
            bmesh.ops.delete(bm, geom=kill, context='FACES')
            bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context='VERTS')
    if fill_mat is not None:
        slot = slot_index(ob, fill_mat)
        bnd = [e for e in bm.edges if e.is_boundary]
        if bnd:
            res = bmesh.ops.holes_fill(bm, edges=bnd, sides=0)
            for f in res['faces']:
                f.material_index = slot
            bmesh.ops.triangulate(bm, faces=res['faces'])
    bm.to_mesh(me); bm.free(); me.update()
    return ob


def slot_index(ob, mat):
    mats = [m.name for m in ob.data.materials]
    if mat.name not in mats:
        ob.data.materials.append(mat)
        mats.append(mat.name)
    return mats.index(mat.name)


def cull_hidden(ob, probe, s):
    """Delete fitting islands sealed inside the intact pressure-tight skin, away from the cutaway."""
    bm = bmesh.new(); bm.from_mesh(ob.data)
    kill = []
    for grp in L.islands(bm):
        vs = list({v for f in grp for v in f.verts})
        P = L.to_m(np.array([v.co for v in vs]))
        if dist(P, s).min() < BAND + 3.0:
            continue
        inside = True
        for p in P[::max(1, len(P) // 24)]:
            q, n, i, dd = probe.bvh.find_nearest(Vector(p))
            if q is None or (Vector(p) - q).dot(n) > -.25:
                inside = False; break
        if inside:
            kill += grp
    if kill:
        bmesh.ops.delete(bm, geom=list(set(kill)), context='FACES')
        bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context='VERTS')
    bm.to_mesh(ob.data); bm.free(); ob.data.update()
    return len(kill)


def delete_islands(ob, predicate):
    bm = bmesh.new(); bm.from_mesh(ob.data)
    kill = []
    for grp in L.islands(bm):
        vs = {v for f in grp for v in f.verts}
        c = L.to_m(np.array([v.co for v in vs])).mean(0)
        size = np.ptp(L.to_m(np.array([v.co for v in vs])), 0)
        if predicate(c, size, len(grp)):
            kill += grp
    if kill:
        bmesh.ops.delete(bm, geom=list(set(kill)), context='FACES')
        loose = [v for v in bm.verts if not v.link_faces]
        bmesh.ops.delete(bm, geom=loose, context='VERTS')
    bm.to_mesh(ob.data); bm.free(); ob.data.update()
    return len(kill)


# ----------------------------------------------------------------------------------------------
def hull_half(hull_full, s, tear, lib, rng):
    """Outer light hull: planar cut + ring cuts, plate-seam step-back, thickened band, cap."""
    ob = hull_full.copy(); ob.data = hull_full.data.copy(); bpy.context.scene.collection.objects.link(ob)
    ob.name = 'hull_' + str(s)
    bisect_keep(ob, s, None, extra_planes=STEP_PLANES + [5 * PITCH, BAND] + BAY_PLANES)
    # keep dish-bay seams only on the side walls (where the crush field acts): dissolve the rest
    bm = bmesh.new(); bm.from_mesh(ob.data)
    rm = []
    for v in bm.verts:
        p = L.to_m(np.array(v.co))
        dd = dist(p, s)
        if min(abs(dd - b) for b in BAY_PLANES) < 2e-3 and math.cos(theta(p)) ** 2 < .2 and dd > BAND + .1:
            rm.append(v)
    if rm:
        bmesh.ops.dissolve_verts(bm, verts=rm)
        bmesh.ops.triangulate(bm, faces=bm.faces[:])
    bm.to_mesh(ob.data); bm.free()
    me = ob.data
    s_in = slot_index(ob, lib.get('M_UT58_RedOxide'))
    s_rim = slot_index(ob, lib.get('M_UT58_TornSteel'))
    s_cap = slot_index(ob, lib.get('M_UT58_Soot'))
    s_soot = slot_index(ob, lib.get('M_UT58_Soot'))
    s_peel = s_in
    bm = bmesh.new(); bm.from_mesh(me)
    bm.faces.ensure_lookup_table()
    # 1. plate-seam step-back
    kill = []
    for f in bm.faces:
        c = L.to_m(np.array(f.calc_center_median()))
        d = dist(c, s)
        if d < BAND and d < tear.cut(theta(c)) - 1e-3:
            kill.append(f)
    bmesh.ops.delete(bm, geom=kill, context='FACES')
    bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context='VERTS')
    L.orient(bm)
    # 2. peeled anechoic tiles / scorch near the torn edge (outer faces)
    uvl = bm.loops.layers.uv.active
    peel_faces = []
    for f in bm.faces:
        c = L.to_m(np.array(f.calc_center_median()))
        d = dist(c, s); th = theta(c); col = tear.col(th)
        x = d - tear.cut(th)
        if x < 0 or x > 3.2:
            continue
        nz = math.sin(7.3 * th + 1.7 * d + s) * .5 + math.sin(13.1 * th - 2.9 * d) * .3
        if x < .9 + 1.2 * (nz + .5) and (col % 3 != 2 or x < .6):
            f.material_index = s_soot if (nz > .25 and x < 1.6) else s_peel
            peel_faces.append(f)
    # 3. thickened band
    band = [f for f in bm.faces if dist(L.to_m(np.array(f.calc_center_median())), s) < BAND]
    bvs = {v for f in band for v in f.verts}
    off = {}
    for v in bvs:
        off[v] = bm.verts.new(v.co - v.normal * SKIN)
    new = []
    for f in band:
        try:
            nf = bm.faces.new([off[v] for v in reversed(f.verts)])
        except ValueError:
            continue
        c = L.to_m(np.array(f.calc_center_median())); d = dist(c, s)
        nf.material_index = s_soot if d < tear.cut(theta(c)) + .8 and tear.col(theta(c)) % 3 == 0 else s_in
        new.append(nf)
    rims = []
    for e in [e for e in bm.edges if e.is_boundary and all(v in off for v in e.verts) and not any(v in off.values() for v in e.verts)]:
        a, b = e.verts
        try:
            rf = bm.faces.new([a, b, off[b], off[a]])
            rf.material_index = s_rim; rims.append(rf)
        except ValueError:
            pass
    bnd = [e for e in bm.edges if e.is_boundary]
    res = bmesh.ops.holes_fill(bm, edges=bnd, sides=0)
    for f in res['faces']:
        f.material_index = s_cap
    bmesh.ops.triangulate(bm, faces=bm.faces[:])
    L.orient(bm)
    bm.to_mesh(me); bm.free(); me.update()
    # UVs: box-projected on generated / repainted faces only (Rev15 faces keep original UVs)
    mi = np.zeros(len(me.polygons), 'i4'); me.polygons.foreach_get('material_index', mi)
    L.box_uv(me, L.UV_TILE, faces=np.nonzero(np.isin(mi, [s_in, s_rim, s_cap, s_soot]))[0])
    return ob


# ----------------------------------------------------------------------------------------------
class HullProbe:
    """Ray-cast the intact posed outer hull.
    hit(): outermost skin along a ray from far outside toward the hull axis (skips the railgun trench).
    inner(): first skin hit from an interior point outward (ballast-space extent)."""

    def __init__(self, P, T):
        self.bvh = BVHTree.FromPolygons([tuple(p) for p in P], [tuple(int(i) for i in t) for t in T])

    def hit(self, z, th):
        d = Vector((math.cos(th), math.sin(th), 0))
        o = Vector((C_AXIS[0], C_AXIS[1], z)) + d * 70
        loc, nrm, idx, dd = self.bvh.ray_cast(o, -d, 90)
        if loc is None:
            return None, None
        n = np.array(nrm)
        if n @ np.array(d) < 0:
            n = -n
        return np.array(loc), n / np.linalg.norm(n)

    def inner(self, origin, th):
        d = Vector((math.cos(th), math.sin(th), 0))
        loc, nrm, idx, dd = self.bvh.ray_cast(Vector(origin), d, 80)
        return None if loc is None else np.array(loc)


def z_at(d, s):
    """Model z of a point on the axis at distance d into half s (plane tilt ignored on axis)."""
    p0, n = plane(s)
    return Z_TEAR + s * d / abs(n[2])


def petals(B, probe, s, tear, rng):
    cols = list(range(len(tear.depth)))
    count = 0
    for c in cols:
        d = tear.depth[c]
        if d == 0 and c % 4:
            continue
        t0, t1 = tear.edges[c], tear.edges[c + 1]
        span = t1 - t0
        if span < .25:
            continue
        a0, a1 = t0 + span * rng.uniform(.06, .16), t1 - span * rng.uniform(.06, .16)
        hinge = d * PITCH
        hm, _ = probe.hit(z_at(hinge, s), .5 * (a0 + a1))
        width = (a1 - a0) * (np.hypot(hm[0] - C_AXIS[0], hm[1] - C_AXIS[1]) if hm is not None else 12)
        L0 = min(hinge + rng.uniform(.8, 1.8) if d else rng.uniform(1.4, 2.4), 4.2, .65 * width)
        curl = math.radians(rng.uniform(45, 85)) if d else math.radians(rng.uniform(20, 40))
        nu, nv = 5, 6
        O = np.zeros((nu, nv, 3)); I = np.zeros((nu, nv, 3))
        ok = True
        hinge_pts = []
        for i, th in enumerate(np.linspace(a0, a1, nu)):
            h, hn = probe.hit(z_at(hinge, s), th)
            if h is None or (abs(h[0]) < 6.5 and h[1] < 5.0):
                ok = False; break
            hinge_pts.append((h, hn))
        if not ok:
            continue
        e = -plane(s)[1]                                   # toward the break
        for i, th in enumerate(np.linspace(a0, a1, nu)):
            h, hn = hinge_pts[i]
            Li = L0 * (1 + .16 * math.sin(2.4 * i / (nu - 1) * math.pi + c))
            for j, sv in enumerate(np.linspace(0, Li, nv)):
                p, pn = probe.hit(z_at(hinge - sv, s), th)
                if p is None:
                    p, pn = h + e * sv, hn
                lat = p - (h + e * sv)
                k = curl / max(Li, 1e-3)
                ang = k * sv
                rho = 1 / k
                q = h + e * (rho * math.sin(ang)) + hn * (rho * (1 - math.cos(ang))) + lat * (1 + .12 * sv / Li)
                nq = hn * math.cos(ang) - e * math.sin(ang)
                q = q + hn * .02
                O[i, j] = q
                I[i, j] = q - nq * .28
        B.solid(O, I, ('M_UT58_AnechoicTile', 'M_UT58_RedOxide', 'M_UT58_TornSteel'))
        count += 1
    return count


# Twin pressure hulls either side of the railgun trench (Typhoon-style layout): (cx, cy, r_outer)
PHULLS = [(-11.4, -6.6, 7.0), (11.4, -6.6, 7.0)]


def interior(B, probe, s, tear, rng, setupj):
    for side, (cx, cy, R) in enumerate(PHULLS):
        pressure_hull(B, probe, s, tear, rng, cx, cy, R, side)
    # --- ballast-tank webs from each pressure hull to the outer skin ---
    for cx, cy, R in PHULLS:
        sg = 1 if cx > 0 else -1
        for t in np.radians([10, 52, 96, 300, 250, 215] if sg > 0 else [170, 128, 84, 240, 290, 325]):
            col_t = math.atan2(cy + R * math.sin(t) - C_AXIS[1], cx + R * math.cos(t) - C_AXIS[0])
            d_end = max(tear.cut(col_t), tear.cut(col_t, 'ph')) + .3
            nz = 6
            O = np.zeros((3, nz, 3)); I = np.zeros_like(O)
            tang = np.array([-math.sin(t), math.cos(t), 0])
            ok = True
            for j, u in enumerate(np.linspace(0, 1, nz)):
                d = BAND - .25 - u * (BAND - .25 - d_end)
                z = z_at(d, s)
                h = probe.inner((cx + (R + .05) * math.cos(t), cy + (R + .05) * math.sin(t), z), t)
                if h is None:
                    ok = False; break
                r_out = np.hypot(h[0] - cx, h[1] - cy) - SKIN - .1
                r_out -= .5 * u * u * (1 + math.sin(t * 3))
                if r_out < R + .5:
                    ok = False; break
                for i, r in enumerate(np.linspace(R - .02, r_out, 3)):
                    p = np.array([cx + r * math.cos(t), cy + r * math.sin(t), z])
                    O[i, j] = p + tang * .07; I[i, j] = p - tang * .07
            if ok:
                B.solid(O, I, ('M_UT58_RedOxide', 'M_UT58_RedOxide', 'M_UT58_TornSteel'))
    # --- Kingston sea valves under the pressure hulls ---
    for x, dd in ((-8.2, 2.6), (13.8, 4.4), (8.0, 5.8)):
        z = z_at(dd, s)
        h = probe.inner((x, -9.0, z), -math.pi / 2)
        if h is None:
            continue
        ybot = h[1] + SKIN + .02
        top = ybot + .9
        B.tube([[x, ybot, z], [x, top, z]], .5, 'M_UT58_CableTray', sides=10)
        B.tube([[x, top - .05, z], [x, top + .12, z]], .76, 'M_UT58_CableTray', sides=10)
        B.tube([[x, top + .1, z], [x, top + 1.0, z]], .08, 'M_UT58_TornSteel', sides=6)
        B.tube([[x - .45, top + 1.0, z], [x + .45, top + 1.0, z]], .07, 'M_UT58_FireMainRed', sides=6)
        sg = 1 if x < 0 else -1
        B.tube([[x + sg * .35, ybot + .45, z], [x + sg * .9, ybot + .5, z], [x + sg * 1.7, ybot + .8, z]], .2, 'M_UT58_FireMainRed', sides=8)
    # --- tactical VLS tubes split at the break (above the pressure hulls, x = +-13.8) ---
    cells = [art(c['pos']) for c in setupj['vls_cells']['tactical_vls']]
    near = [c for c in cells if 0 < dist(c, s) < 6.5]
    near.sort(key=lambda c: dist(c, s))
    for k, c in enumerate(near[:4]):
        d = dist(c, s)
        tilt = math.radians(rng.uniform(9, 20)) * (1.0 if d < 3 else .5)
        lean = np.array([np.sign(c[0]) * .4, 0, -plane(s)[1][2]]); lean /= np.linalg.norm(lean)
        top = np.array([c[0], 5.2, c[2]]); bot = np.array([c[0], 1.1, c[2]])
        axis = (top - bot); Lx = np.linalg.norm(axis); axis /= Lx
        ax = axis * math.cos(tilt) + lean * math.sin(tilt); ax /= np.linalg.norm(ax)
        a = np.cross(ax, [1, 0, 0]); a /= np.linalg.norm(a); b = np.cross(ax, a)
        nseg_t, rows_t = 12, 4
        Ot = np.zeros((nseg_t, rows_t, 3)); It = np.zeros_like(Ot)
        for i in range(nseg_t):
            tt = 2 * np.pi * i / nseg_t
            jag = (.5 + .9 * (math.sin(3 * tt + k) * .5 + .5)) * (1.0 if d < 3.5 else .35)
            for j, u in enumerate(np.linspace(0, 1, rows_t)):
                p = bot + ax * (u * (Lx - jag))
                rad = np.cos(tt) * a + np.sin(tt) * b
                Ot[i, j] = p + rad * .6; It[i, j] = p + rad * .48
        B.solid(Ot, It, ('M_UT58_ZincPrimer', 'M_UT58_Soot', 'M_UT58_TornSteel'), wrap_u=True)
        B.tube([bot + ax * .3, bot + ax * (Lx * .5)], .36, 'M_UT58_Bulkhead', sides=10)


def pressure_hull(B, probe, s, tear, rng, cx, cy, R, side):
    R_i = R - T_PH
    nseg = 32
    th = np.linspace(0, 2 * np.pi, nseg, endpoint=False)

    def col(t):  # tear column seen from the hull axis
        return math.atan2(cy + R * math.sin(t) - C_AXIS[1], cx + R * math.cos(t) - C_AXIS[0])
    # --- shell: thick tube with per-column torn end ---
    rows = 7
    O = np.zeros((nseg, rows, 3)); I = np.zeros((nseg, rows, 3))
    for i, t in enumerate(th):
        d_end = tear.cut(col(t), 'ph') + .25 * math.sin(3.1 * t + s + side)
        for j, u in enumerate(np.linspace(0, 1, rows)):
            d = DEPTH - .1 - u * (DEPTH - .1 - d_end)
            z = z_at(d, s)
            O[i, j] = (cx + R * math.cos(t), cy + R * math.sin(t), z)
            I[i, j] = (cx + R_i * math.cos(t), cy + R_i * math.sin(t), z)
    B.solid(O, I, ('M_UT58_ZincPrimer', 'M_UT58_Bulkhead', 'M_UT58_TornSteel'), wrap_u=True)
    # --- T-section ring frames at 1.2 m pitch (web 0.46 m + 0.36 m face flange) ---
    prof = [(0, -.07), (-.46, -.07), (-.46, -.18), (-.57, -.18), (-.57, .18), (-.46, .18), (-.46, .07), (0, .07)]
    nr = 22
    tr = np.linspace(0, 2 * np.pi, nr, endpoint=False)
    for k in range(1, NRINGS - 3):
        d_ring = k * PITCH
        keep = np.array([tear.cut(col(t), 'ph') <= d_ring - .05 for t in tr])
        arcs = []
        if keep.all():
            arcs = [(tr, True)]
        elif keep.any():
            k0 = int(np.argmin(keep)); cur = []
            for q in [(k0 + i) % nr for i in range(nr)]:
                if keep[q]:
                    t = tr[q]
                    if cur and t < cur[-1]:
                        t += 2 * np.pi
                    cur.append(t)
                elif cur:
                    arcs.append((np.array(cur), False)); cur = []
            if cur:
                arcs.append((np.array(cur), False))
        z = z_at(d_ring, s)
        for arc, wrap in arcs:
            if not wrap:
                if len(arc) < 2:
                    continue
                arc = np.linspace(arc[0] - .08, arc[-1] + .08, max(3, len(arc) + 1))
            G = np.array([[(cx + (R_i + dr) * math.cos(t), cy + (R_i + dr) * math.sin(t), z + dz) for dr, dz in prof] for t in arc])
            if wrap:
                B.grid(G, 'M_UT58_ZincPrimer', wrap_u=True, wrap_v=True)
            else:
                b0 = B.grid(G, 'M_UT58_ZincPrimer', wrap_v=True)
                n = len(prof)
                for end, flip in ((0, True), (len(arc) - 1, False)):
                    ids = [b0 + end * n + q for q in range(n)]
                    B.face(ids[::-1] if flip else ids, 'M_UT58_TornSteel')
    # --- watertight bulkhead buckled toward the break (0.45 m gland at centre) ---
    d_b = DEPTH - .55
    nrb, nt = 4, 24
    tb = np.linspace(0, 2 * np.pi, nt, endpoint=False)
    rr = np.linspace(.45, R_i - .02, nrb)

    def bulge(r, t):
        q = min(r / R_i, 1)
        return .6 * (1 - q * q) + .2 * math.sin(3 * t + .7 + side) * q * (1 - q) * 4
    Ob = np.zeros((nt, nrb, 3)); Ib = np.zeros((nt, nrb, 3))
    for i, t in enumerate(tb):
        for j, r in enumerate(rr):
            for A, off in ((Ob, 0), (Ib, .26)):
                A[i, j] = (cx + r * math.cos(t), cy + r * math.sin(t), z_at(d_b - bulge(r, t) + off, s))
    B.solid(Ob, Ib, ('M_UT58_Bulkhead', 'M_UT58_Bulkhead', 'M_UT58_TornSteel'), wrap_u=True)

    def bulk_pt(x, y):
        r = math.hypot(x - cx, y - cy); t = math.atan2(y - cy, x - cx)
        return np.array([x, y, z_at(d_b - bulge(r, t) - .13, s)])
    for dx in (-3.4, 0.0, 3.4):
        h = math.sqrt(max(R_i ** 2 - dx ** 2, 0)) - .3
        B.bar([bulk_pt(cx + dx, cy + y) for y in np.linspace(-h, h, 6)], .14, .26, 'M_UT58_ZincPrimer', up=(0, 0, 1))
    for dy in (-1.2,):
        h = math.sqrt(max(R_i ** 2 - dy ** 2, 0)) - .3
        B.bar([bulk_pt(cx + x, cy + dy) + [0, 0, -s * .15] for x in np.linspace(-h, h, 6)], .26, .14, 'M_UT58_ZincPrimer', up=(0, 0, 1))
    # watertight door frame on the upper deck
    yd_up = cy + 1.4
    door = [(-.55, 0), (-.55, 1.75), (.55, 1.75), (.55, 0)]
    B.bar([bulk_pt(cx + x, yd_up + y) + [0, 0, -s * .18] for x, y in door], .16, .16, 'M_UT58_FireMainRed', up=(0, 0, 1))
    # --- decks (bent down at the torn edge), each with two longitudinal girders ---
    for yd, droop, thick in ((cy - 3.0, .5, .22), (yd_up, 1.3, .24)):
        half = math.sqrt(R_i ** 2 - (yd - cy) ** 2) - .12
        xs = np.linspace(-half, half, 6) + cx
        nzr = 6
        O = np.zeros((len(xs), nzr, 3)); I = np.zeros_like(O)
        for i, x in enumerate(xs):
            t = math.atan2(yd - cy, x - cx)
            d_end = tear.cut(col(t), 'ph') * .6 + .4 + .5 * math.sin(1.7 * x + yd)
            for j, u in enumerate(np.linspace(0, 1, nzr)):
                d = d_b - .3 - u * (d_b - .3 - d_end)
                fall = droop * max(0, (u - .4) / .6) ** 2 * (1 + .35 * math.sin(x * .9))
                O[i, j] = (x, yd - fall, z_at(d, s))
                I[i, j] = (x, yd - fall - thick, z_at(d, s))
        B.solid(O, I, ('M_UT58_DeckPlate', 'M_UT58_ZincPrimer', 'M_UT58_TornSteel'))
        for k in (1, len(xs) - 2):
            B.bar(I[k, :, :] - [0, .17, 0], .15, .32, 'M_UT58_ZincPrimer')
    # --- overhead service runs spilling out of the break, gravity-draped ---
    runs = [(-1.6, 4.4, .19, 'M_UT58_HydraulicYellow', 3.2), (-.9, 4.8, .13, 'M_UT58_HydraulicYellow', 4.4),
            (1.5, 4.5, .22, 'M_UT58_FireMainRed', 3.4), (.3, 5.2, .11, 'M_UT58_Cable', 4.8)]
    for x, y, r, m, hang in runs:
        x = cx + x * (1 if side else -1); y = cy + y
        t = math.atan2(y - cy, x - cx)
        d_edge = tear.cut(col(t), 'ph') + .2
        pts = [[x, y, z_at(d, s)] for d in np.linspace(DEPTH - .6, d_edge, 4)]
        p = np.array(pts[-1]); e = -plane(s)[1]
        Lh = 1.4
        for kk in np.linspace(.4, hang, 7):
            hz = Lh * (1 - math.exp(-kk / Lh))
            pts.append((p + e * hz + np.array([.15 * math.sin(kk * 1.3 + x), -(kk - hz) * 1.05, 0])).tolist())
        B.tube(pts, r, m, sides=7)
        for d in np.arange(d_edge + 1.2, DEPTH - .6, 3.6):
            q = np.array([x, y, z_at(d, s)])
            B.box(q + [0, r + .02, 0], q + [0, r + .5, 0], .1, .1, 'M_UT58_CableTray', up=(0, 0, 1))
    # cable tray along the outboard side, sagging out of the break with its bundle
    x = cx + (3.9 if cx > 0 else -3.9); y = cy + 2.6
    t = math.atan2(y - cy, x - cx)
    d_edge = tear.cut(col(t), 'ph') + .3
    path = [[x, y, z_at(d, s)] for d in np.linspace(DEPTH - .8, d_edge, 4)]
    p = np.array(path[-1]); e = -plane(s)[1]
    for kk in np.linspace(.5, 3.0, 5):
        hz = 1.2 * (1 - math.exp(-kk / 1.2))
        path.append((p + e * hz - np.array([0, (kk - hz) * .9, 0])).tolist())
    tray = [(-.31, .16), (-.31, -.04), (.31, -.04), (.31, .16), (.25, .16), (.25, .03), (-.25, .03), (-.25, .16)]
    B.bar(path, 0, 0, 'M_UT58_CableTray', profile=tray)
    B.tube([np.add(q, [0, .12, 0]) for q in path], .15, 'M_UT58_Cable', sides=6)


def blowout(B, rng):
    """Burst magazine hatch at (0, 5.8, -33.75): curled deck plates, soot ring, magazine well."""
    c = np.array([0.0, 5.8, -33.75])
    rx, rz = 4.3, 6.4
    n = 36
    t = np.linspace(0, 2 * np.pi, n, endpoint=False)
    # magazine well (thick wall, sooted)
    rows = 5
    O = np.zeros((n, rows, 3)); I = np.zeros_like(O)
    for i, a in enumerate(t):
        for j, u in enumerate(np.linspace(0, 1, rows)):
            y = c[1] + .1 - u * 6.5
            k = 1 - .18 * u
            O[i, j] = c + [rx * k * math.cos(a), y - c[1], rz * k * math.sin(a)]
            I[i, j] = c + [(rx * k - .35) * math.cos(a), y - c[1], (rz * k - .35) * math.sin(a)]
    B.solid(O, I, ('M_UT58_Soot', 'M_UT58_Soot', 'M_UT58_TornSteel'), wrap_u=True)
    # scorch ring on deck
    O = np.zeros((n, 3, 3)); I = np.zeros_like(O)
    for i, a in enumerate(t):
        for j, r in enumerate((1.0, 1.35, 1.75 + .25 * math.sin(5 * a))):
            O[i, j] = c + [rx * r * math.cos(a), .06 + .01 * j, rz * r * math.sin(a)]
            I[i, j] = O[i, j] - [0, .04, 0]
    B.solid(O, I, ('M_UT58_Soot', 'M_UT58_Soot', 'M_UT58_Soot'), wrap_u=True)
    # curled hatch / deck plates (petals) bursting upward
    for k in range(9):
        a0 = 2 * np.pi * k / 9 + rng.uniform(-.1, .1)
        a1 = a0 + 2 * np.pi / 9 * rng.uniform(.7, .9)
        curl = math.radians(rng.uniform(70, 150))
        Lp = rng.uniform(2.2, 3.8)
        nu, nv = 5, 7
        O = np.zeros((nu, nv, 3)); I = np.zeros_like(O)
        for i, a in enumerate(np.linspace(a0, a1, nu)):
            h = c + [rx * math.cos(a), .12, rz * math.sin(a)]
            inward = -np.array([math.cos(a) / rx, 0, math.sin(a) / rz]); inward /= np.linalg.norm(inward)
            up = np.array([0, 1.0, 0])
            Li = Lp * (1 + .15 * math.sin(i + k))
            kk = curl / Li; rho = 1 / kk
            for j, sv in enumerate(np.linspace(0, Li, nv)):
                ang = kk * sv
                q = h + inward * (rho * math.sin(ang)) * -1 * -1 + up * (rho * (1 - math.cos(ang)))
                q = h + (-inward) * 0 + inward * rho * math.sin(ang) * .0 + (-inward * -1) * 0 + q - h
                nq = up * math.cos(ang) - inward * math.sin(ang)
                O[i, j] = q; I[i, j] = q - nq * .26
        B.solid(O, I, ('M_UT58_DeckPlate', 'M_UT58_Soot', 'M_UT58_TornSteel'))
    # bent hoist rails / shell casings
    for x in (-1.6, 1.6):
        pts = [c + [x, -6.0, 0], c + [x, -2.0, .2], c + [x * 1.3, .9, 1.1], c + [x * 2.1, 2.6, 2.9]]
        B.bar(pts, .32, .5, 'M_UT58_TornSteel')
    for k in range(4):
        p = c + [rng.uniform(-2.5, 2.5), rng.uniform(-3, -1), rng.uniform(-4, 4)]
        d = np.array([rng.uniform(-.6, .6), 1, rng.uniform(-.6, .6)]); d /= np.linalg.norm(d)
        B.tube([p, p + d * 2.4], .32, 'M_UT58_Soot', sides=10)


def spall(B):
    nu, nv = 5, 6
    O = np.zeros((nu, nv, 3)); I = np.zeros_like(O)
    for i, u in enumerate(np.linspace(-.5, .5, nu)):
        for j, v in enumerate(np.linspace(0, 1, nv)):
            w = (1 - .25 * v) * (1 + .1 * math.sin(7 * u + 3 * v))
            q = np.array([u * 1.5 * w, .55 * v * v + .18 * math.cos(u * 2.2), v * 2.6])
            O[i, j] = q; I[i, j] = q - [0, .16, 0]
    B.solid(O, I, ('M_UT58_AnechoicTile', 'M_UT58_RedOxide', 'M_UT58_TornSteel'))
    B.box([0, -.05, .1], [.2, .25, 1.9], .14, .12, 'M_UT58_TornSteel')


# ----------------------------------------------------------------------------------------------
def crush_field(P, s, tear):
    """Same-topology hydrostatic crush: 3 adjacent dished bays + 1 four-lobe compartment."""
    P = np.array(P, 'f8')
    d = dist(P, s)
    dx, dy = P[:, 0] - C_AXIS[0], P[:, 1] - C_AXIS[1]
    r = np.hypot(dx, dy) + 1e-9
    th = np.arctan2(dy, dx)
    ux, uy = dx / r, dy / r
    # outer-skin reach weight (interior items deform less, axis items not at all)
    w_out = np.clip((r - 6.0) / 9.0, 0, 1)
    disp = np.zeros(len(P))
    # (a) hungry-horse dishing: bays of 4.8 m between rigid web frames at d = 15.6 .. 30.0
    side = np.cos(th) ** 2                       # flat side walls dish most
    keel = np.clip(-np.sin(th), 0, 1) * .45      # bottom plating some
    ang = np.clip(side + keel, 0, 1) * (.85 + .15 * np.cos(3 * th + s))
    for b0, A in BAYS:
        u = (d - b0) / BAY_LEN
        m = (u > 0) & (u < 1)
        disp[m] += A * np.sin(np.pi * u[m]) ** 2 * ang[m] * w_out[m]
    # (b) collapsed compartment: 4 lobes between the tear and the bulkhead (d = -1 .. 11.4)
    u = (d + 1.0) / 12.4
    m = (u > 0) & (u < 1)
    lobes = np.cos(3 * th + (.4 if s > 0 else 1.1))
    w_c = np.clip((r - 3.0) / 10.0, 0, 1.15)
    disp[m] += 1.55 * np.sin(np.pi * u[m]) ** 2 * (.45 + .55 * lobes[m]) * w_c[m]
    # telescoping: the compartment shortens by up to 0.7 m toward the bulkhead
    tele = np.where(m, .7 * np.sin(np.pi * np.clip(u, 0, 1)) ** 2 * (1 - .5 * u), 0)
    Q = P.copy()
    Q[:, 0] -= ux * disp
    Q[:, 1] -= uy * disp
    n = plane(s)[1]
    Q += n[None, :] * tele[:, None]
    return Q


# ----------------------------------------------------------------------------------------------
def build(out_dir):
    L.reset()
    rng = random.Random(58)
    g = Glb(REV15)
    lib = L.MatLib(g)
    sj = setup()
    posed = posed_meshes(g)
    hm = posed['SK_K99B_Hull_Main']
    probe = HullProbe(hm['P'], hm['T'])
    hull_full = rev15_from(hm, 'SK_K99B_Hull_Main', lib, 'hull_full')
    bpy.context.view_layer.update()
    me = hull_full.data
    bm = bmesh.new(); bm.from_mesh(me)
    n_before = len(bm.faces)
    # merge coplanar slivers on the flat stealth walls (keeps material/UV-island borders exact)
    bmesh.ops.dissolve_limit(bm, angle_limit=math.radians(.5), use_dissolve_boundaries=False,
                             verts=bm.verts[:], edges=bm.edges[:], delimit={'MATERIAL', 'UV', 'SHARP'})
    bmesh.ops.triangulate(bm, faces=bm.faces[:], quad_method='BEAUTY', ngon_method='BEAUTY')
    L.orient(bm); bm.to_mesh(me); bm.free()
    print('hull planar dissolve', n_before, '->', len(me.polygons), flush=True)
    halves = {}
    stats = {}
    for s, key in ((1, 'Fore'), (-1, 'Aft')):
        tear = Tear(s, rng)
        # ---- exterior Rev15 fittings (posed, cut, filled, decimated) ----
        parts = []
        for n, m in posed.items():
            if n in ('SK_K99B_Hull_Main', 'SK_K99B_Autoloader'):
                continue
            mm = dict(m)
            if n == 'SK_K99B_Lance_Assembly':
                mm['P'] = bend_lance(m['P'], m['bone'], s)
            if n in ('SK_K99B_Sail_System', 'SK_K99B_Sail_AESA') and s > 0:
                mm['P'] = tilt_sail(m['P'])
            if n == 'SK_K99B_Stern_Propulsion' and s < 0:
                mm['P'] = bend_blades(m['P'], m['bone'], sj)
            c = mm['P'][mm['T']].mean(1)
            dd = dist(c, s)
            if (dd > 0).sum() == 0:
                continue
            ob = rev15_from(mm, n, lib, n + '_' + key)
            bisect_keep(ob, s, lib.get('M_UT58_TornSteel'), extra_planes=STEP_PLANES + BAY_PLANES, tear=tear)
            if len(ob.data.polygons):
                parts.append(ob)
        ext = L.join(parts, 'ext_' + key)
        removed = delete_islands(ext, lambda c, size, nf: (dist(c, s) < tear.cut(theta(c)) + .4 and
                                                          np.hypot(c[0] - C_AXIS[0], c[1] - C_AXIS[1]) > 9.5) or
                                 (size.max() < .22))
        hidden = cull_hidden(ext, probe, s)
        bm = bmesh.new(); bm.from_mesh(ext.data)
        bmesh.ops.triangulate(bm, faces=bm.faces[:]); bm.to_mesh(ext.data); bm.free()
        n0 = len(ext.data.polygons)
        L.decimate(ext, EXTERIOR_TARGET[key] / n0)
        L.repair(ext, slot_index(ext, lib.get('M_UT58_TornSteel')))
        stats[key] = dict(hidden_culled_faces=hidden, exterior_source_tris=n0, exterior_after_decimate=len(ext.data.polygons), islands_removed_faces=removed)
        # ---- outer hull, petals, interior ----
        hull = hull_half(hull_full, s, tear, lib, rng)
        L.repair(hull, slot_index(hull, lib.get('M_UT58_TornSteel')))
        B = L.Builder()
        stats[key]['petals'] = petals(B, probe, s, tear, rng)
        interior(B, probe, s, tear, rng, sj)
        cut = B.to_object('cut_' + key, lib)
        L.repair(cut, slot_index(cut, lib.get('M_UT58_TornSteel')))
        for o in (ext, hull, cut):
            tmp = o.copy(); tmp.data = o.data.copy(); bpy.context.scene.collection.objects.link(tmp)
            L.finish(tmp, merge=1e-5)
            q = L.qa(tmp)
            stats[key]['part_' + o.name] = {k: q[k] for k in ('tris', 'nonmanifold_edges', 'boundary_edges', 'inverted_islands', 'islands')}
            bpy.data.objects.remove(tmp)
        if '--debug' in sys.argv:
            for o in (ext, hull, cut):
                tmp = o.copy(); tmp.data = o.data.copy(); tmp.name = 'dbg_' + o.name; bpy.context.scene.collection.objects.link(tmp)
        torn = L.join([ext, hull, cut], 'Torn' + key)
        L.finish(torn, merge=1e-5)
        L.repair(torn, slot_index(torn, lib.get('M_UT58_TornSteel')))
        halves[key] = (torn, tear, s)
    bpy.data.objects.remove(hull_full)
    objs = []
    for key in ('Fore', 'Aft'):
        torn, tear, s = halves[key]
        crush = torn.copy(); crush.data = torn.data.copy(); crush.name = 'Crush' + key; crush.data.name = 'Crush' + key
        bpy.context.scene.collection.objects.link(crush)
        L.set_co(crush, crush_field(L.get_co(torn), s, tear))
        objs += [torn, crush]
    B = L.Builder(); blowout(B, rng); bo = L.finish(B.to_object('Blowout', lib))
    B = L.Builder(); spall(B); sp = L.finish(B.to_object('Spall', lib))
    objs += [bo, sp]
    return objs, lib, stats, halves


if __name__ == '__main__':
    import json
    out = Path(__file__).resolve().parent / 'out'
    out.mkdir(exist_ok=True)
    objs, lib, stats, halves = build(out)
    qa = {o.name: L.qa(o) for o in objs}
    path = out / 'K99B_Wreck_TornHull_v058.glb'
    rep, size = L.write_glb(path, objs, lib, morph_pairs={'CrushFore': 'TornFore', 'CrushAft': 'TornAft'},
                            extras=dict(pose='%s@%.2f' % POSE, tear_z=Z_TEAR, ring_pitch=PITCH))
    aud = L.audit_glb(path, pairs={'CrushFore': 'TornFore', 'CrushAft': 'TornAft'})
    print(json.dumps(dict(stats=stats, qa=qa, write=rep, audit=aud, bytes=size), indent=1))
    (Path(__file__).resolve().parent / 'qa_wreck_v058.json').write_text(json.dumps(dict(stats=stats, qa=qa, write=rep, audit=aud, bytes=size), indent=1))
    if '--blend' in sys.argv:
        bpy.ops.file.pack_all()
        (out.parent / '_work').mkdir(exist_ok=True)
        bpy.ops.wm.save_as_mainfile(filepath=str(out.parent / '_work' / 'wreck_v058.blend'))
