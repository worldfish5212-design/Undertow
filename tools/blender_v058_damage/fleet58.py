"""Fleet battle damage (v058): Murmur / Scylla / Warden / Maelstrom -> out/<boat>_BattleDamage_v058.glb

Contract (src/Undertow.Core/Content/SubmarineBattleDamage.cs, read-only): 8 nodes per boat
  <boat>_stern/_midships/_bow (+ _seal each), <boat>_sail, <boat>_Radar, all in the UT_Model frame.
On a structural split the game hides Hull/Hull_LOD*/Marks_Hull*/UTD_Steel*/UTD_Dark* and shows, per
section, the ruin (lost) or the seal (intact). It additionally hides BowPlane*/Hatch_Tube/UTD_Elastomer
(bow lost), Propeller/SternPlane/Duct/Tow/UTD_Anode (stern lost), Hatch_VLS/Hatch_Special/FlankArray
(midships lost), Sail/Mast/Badge/UTD_Glass (sail lost), Mast_Radar (radar lost) - so each ruin carries
damaged copies of exactly those parts.

Geometry is sliced from the real .utrefit: the closed main shell is bisected at the v057 section
stations (-0.38 L, +0.49 L) and capped; panel/decal islands go whole to the section holding their
centroid and are given 5 mm thickness so every node is closed. Ruins: smooth dents, breaches with
5-9 thick curled plates + T ring frames + soot floor, torn ends (soot cap, pressure-hull ring, frame,
peeled rim plates), hinge-driven hatches, bent planes, bent propeller blades, snapped masts.
"""
import math
import sys
import zlib
from pathlib import Path

import bpy
import bmesh
import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
import lib58 as L                      # noqa: E402
import zones58 as Z                    # noqa: E402
from fleet_io import parts, BOATS     # noqa: E402

SOOT, STEEL, OX = Z.SOOT, Z.STEEL, Z.OX
HIDE = dict(
    split=lambda n: n == 'Hull' or n.startswith('Marks_Hull') or n.startswith('UTD_Steel') or n.startswith('UTD_Dark'),
    bow=lambda n: n.startswith('BowPlane') or 'Hatch_Tube' in n or n.startswith('UTD_Elastomer'),
    stern=lambda n: n.startswith('Propeller') or n.startswith('SternPlane') or n.startswith('Duct') or 'Tow' in n or n.startswith('UTD_Anode'),
    midships=lambda n: 'Hatch_VLS' in n or 'Hatch_Special' in n or n.startswith('FlankArray'),
    sail=lambda n: 'Sail' in n or 'Mast' in n or n.startswith('Badge') or n.startswith('UTD_Glass'),
    Radar=lambda n: 'Mast_Radar' in n,
)


# ----------------------------------------------------------------------------------------------
def merged(P, T, tol=1e-4):
    key = np.round(P / tol).astype('i8')
    _, first, inv = np.unique(key, axis=0, return_index=True, return_inverse=True)
    return P[first], inv.reshape(-1)[T]


def tri_islands(T, nv):
    lab = np.arange(nv)
    while True:
        m = lab[T].min(1)
        new = lab.copy()
        for k in range(3):
            np.minimum.at(new, T[:, k], m)
        new = new[new]
        if (new == lab).all():
            break
        lab = new
    return lab[T[:, 0]]


class Part:
    """One UTRF part as merged arrays (model frame) with per-triangle material names."""

    def __init__(self, p):
        T = np.concatenate(list(p['faces'].values()))
        mats = np.concatenate([[k] * len(v) for k, v in p['faces'].items()])
        self.name = p['name']
        self.P, self.T = merged(p['P'], T)
        self.mat = mats
        keep = np.array([len(set(t)) == 3 for t in self.T])
        self.T, self.mat = self.T[keep], self.mat[keep]

    def sub(self, mask):
        q = Part.__new__(Part)
        q.name, q.P, q.T, q.mat = self.name, self.P, self.T[mask], self.mat[mask]
        return q

    def centroid(self):
        return self.P[np.unique(self.T)].mean(0)


def mk(name, P, T, mats, lib, uv=True):
    used = np.unique(T)
    rm = -np.ones(len(P), 'i8'); rm[used] = np.arange(len(used))
    me = bpy.data.meshes.new(name)
    me.from_pydata(L.to_b(P[used]).tolist(), [], rm[T].tolist())
    keys = list(dict.fromkeys(mats.tolist()))
    for k in keys:
        me.materials.append(lib.get(k))
    me.polygons.foreach_set('material_index', np.array([keys.index(k) for k in mats], 'i4'))
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    if uv:
        L.box_uv(me, 2.0)
    return ob


def thicken_open(ob, t=.005):
    """Close open panel/decal sheets by a 5 mm inward solidify with rims."""
    bm = bmesh.new(); bm.from_mesh(ob.data)
    open_ = any(len(e.link_faces) < 2 for e in bm.edges)
    bm.free()
    if not open_:
        return
    mod = ob.modifiers.new('sol', 'SOLIDIFY')
    mod.thickness = t; mod.offset = -1; mod.use_rim = True; mod.use_even_offset = False
    mod.solidify_mode = 'NON_MANIFOLD'; mod.nonmanifold_boundary_mode = 'FLAT'
    with bpy.context.temp_override(object=ob, active_object=ob):
        bpy.ops.object.modifier_apply(modifier=mod.name)


def bisect_cap(ob, z0, z1, cap_mat, lib):
    """Keep z0 < z < z1 (model), fill the cut loops with cap_mat. Returns cut loops (model coords)."""
    me = ob.data
    if cap_mat not in [m.name for m in me.materials]:
        me.materials.append(lib.get(cap_mat))
    ci = [m.name for m in me.materials].index(cap_mat)
    bm = bmesh.new(); bm.from_mesh(me)
    for z, outer in ((z0, False), (z1, True)):
        if z is None:
            continue
        geom = bm.verts[:] + bm.edges[:] + bm.faces[:]
        bmesh.ops.bisect_plane(bm, geom=geom, plane_co=(0, -z, 0), plane_no=(0, -1, 0), dist=1e-5,
                               clear_inner=not outer, clear_outer=outer)
    bnd = [e for e in bm.edges if len(e.link_faces) < 2]
    res = bmesh.ops.holes_fill(bm, edges=bnd, sides=0)
    for f in res['faces']:
        f.material_index = ci
    bmesh.ops.triangulate(bm, faces=res['faces'])
    bm.to_mesh(me); bm.free()
    me.update()


def subdivide_near(ob, centers, radius, max_edge=.45, rounds=4):
    me = ob.data
    for _ in range(rounds):
        bm = bmesh.new(); bm.from_mesh(me)
        sel = []
        for e in bm.edges:
            a, b = e.verts[0].co, e.verts[1].co
            if (a - b).length < max_edge:
                continue
            m = L.to_m(np.array((a + b) / 2))
            if any(np.linalg.norm(m - c) < r for c, r in zip(centers, radius)):
                sel.append(e)
        if not sel:
            bm.free(); break
        bmesh.ops.subdivide_edges(bm, edges=sel, cuts=1, use_grid_fill=False)
        bmesh.ops.triangulate(bm, faces=bm.faces[:])
        bm.to_mesh(me); bm.free()
    me.update()


def obj_probe(obs):
    Ps, Ts, off = [], [], 0
    for o in obs:
        me = o.data
        P = L.get_co(o)
        T = []
        for p in me.polygons:
            vs = list(p.vertices)
            for k in range(1, len(vs) - 1):
                T.append((vs[0], vs[k], vs[k + 1]))
        Ps.append(P); Ts.append(np.array(T, 'i8') + off); off += len(P)
    return Z.Probe(np.concatenate(Ps), np.concatenate(Ts))


def outline(probe, z, n_end, c, k=40):
    """Outer skin outline at station z (rays from outside inward, just inside the section)."""
    pts = []
    for a in np.linspace(0, 2 * np.pi, k, endpoint=False):
        d = np.array([math.cos(a), math.sin(a), 0.0])
        o = np.array([c[0], c[1], z]) - n_end * .06 + d * 40
        h = probe.cast(o, -d)
        if h is not None:
            pts.append(h[0])
    return np.array(pts)


def cap(B, ring, n_end, mat, thick=.06):
    """Closed bulkhead disc filling the outline (pin-hole centre ring keeps it a clean solid)."""
    cc = ring.mean(0)
    rows = [cc + (ring - cc) * f for f in (.03, .35, .7, .985)]
    O = np.transpose(np.array(rows), (1, 0, 2)) - n_end * .005
    B.solid(O, O - n_end * thick, (mat, mat, mat), wrap_u=True)


def rim_petals(B, ring, c, n_end, rng, count, outer, length=(.7, 1.8), thick=.12):
    """Hull skin peeled back from a torn end: hinged on the cut outline, flaring outward."""
    k = len(ring)
    if k < 8:
        return
    starts = np.sort(rng.choice(k, count, replace=False))
    for s in starts:
        w = rng.integers(3, 5)
        idx = [(s + j) % k for j in range(w)]
        hinge = ring[idx]
        Lp = rng.uniform(*length)
        cu = math.radians(rng.uniform(30, 75))
        O = np.zeros((6, len(idx), 3)); I = np.zeros_like(O)
        for j, h in enumerate(hinge):
            er = h - c; er[2] = 0; er /= max(np.linalg.norm(er), 1e-6)
            tip = 1 - .25 * abs(2 * j / (len(idx) - 1) - 1)
            for i in range(6):
                s_ = i / 5
                phi = cu * s_
                Rc = Lp * tip / cu
                p = h + n_end * (Rc * math.sin(phi)) + er * (Rc * (1 - math.cos(phi)))
                if i == 5:
                    p = p + rng.normal(0, .04, 3)
                ns = -math.sin(phi) * n_end + math.cos(phi) * er
                O[i, j] = p; I[i, j] = p - ns * thick
        B.solid(O, I, (outer, OX, STEEL))


def torn_end(B, probe, z, n_end, c, rng, outer):
    ring = outline(probe, z, n_end, c)
    if len(ring) < 8:
        return
    cc = ring.mean(0)
    # pressure-hull ring inset, last T frame on the cap, peeled rim plates
    ph = cc + (ring - cc) * .72 + n_end * .06
    B.tube(ph[:-1], .09, STEEL, sides=6)
    fr = cc + (ring - cc) * .9 + n_end * .03
    B.bar(fr[1:-2], 0, 0, 'M_UT58_ZincPrimer', up=n_end * -1, profile=[(x * .7, y * .7) for x, y in Z.T_FRAME])
    cap(B, ring, n_end, SOOT)
    rim_petals(B, ring, cc, n_end, rng, int(rng.integers(5, 8)), outer)


def bend_blades(P, c, axis_z, R, rng, blades=((0.5, 26.0), (2.6, 44.0), (4.4, 14.0))):
    Q = P - c
    r = np.hypot(Q[:, 0], Q[:, 1])
    ang = np.arctan2(Q[:, 1], Q[:, 0])
    for a0, deg in blades:
        dth = np.abs(np.angle(np.exp(1j * (ang - a0))))
        w = Z.smooth01(1 - dth / .55)
        k = np.clip((r - .45 * R) / (.55 * R), 0, 1)
        Q[:, 2] -= w * np.sin(np.radians(deg) * k) * (r - .45 * R).clip(0) * axis_z
    return Q + c


# ----------------------------------------------------------------------------------------------
class BoatBuilder:
    def __init__(self, boat, lib):
        self.boat, self.lib = boat, lib
        self.rng = np.random.default_rng(zlib.crc32(boat.encode()) + 58)
        ps, mats = parts(boat)
        for k, v in mats.items():
            lib.flat(k, tuple(float(x) for x in v[:3]), rough=float(np.clip(1 - v[4], .05, 1)), metal=float(v[5]))
        self.parts = {p['name']: Part(p) for p in ps if not p['lod']}
        hull = self.parts['Hull']
        lab = tri_islands(hull.T, len(hull.P))
        ids, cnt = np.unique(lab, return_counts=True)
        main = ids[cnt.argmax()]
        self.shell = hull.sub(lab == main)
        self.panels = [hull.sub(lab == i) for i in ids if i != main]
        self.lo, self.hi = hull.P[:, 2].min(), hull.P[:, 2].max()
        Lz = self.hi
        self.cuts = (-.38 * Lz, .49 * Lz)
        self.sections = dict(stern=(None, self.cuts[0]), midships=self.cuts, bow=(self.cuts[1], None))
        self.upper = boat + '_Upper'
        self.notes = {}
        # accessories that the split hides, cut into islands
        self.acc = []
        for n, p in self.parts.items():
            if n != 'Hull' and HIDE['split'](n):
                lb = tri_islands(p.T, len(p.P))
                for i in np.unique(lb):
                    self.acc.append(p.sub(lb == i))

    def in_sec(self, z, key):
        a, b = self.sections[key]
        return (a is None or z >= a) and (b is None or z < b)

    def owned(self, key):
        return [p for n, p in self.parts.items() if HIDE.get(key, lambda n: False)(n) and n != 'Hull'
                and not HIDE['split'](n)]

    def section(self, key, ruin):
        lib, rng, boat = self.lib, self.rng, self.boat
        a, b = self.sections[key]
        hull = self.parts['Hull']
        shell = mk('%s_%s_hull' % (boat, key), hull.P, hull.T, hull.mat, lib)
        me = shell.data
        bm = bmesh.new(); bm.from_mesh(me)
        for z, outer in ((a, False), (b, True)):
            if z is None:
                continue
            geom = bm.verts[:] + bm.edges[:] + bm.faces[:]
            bmesh.ops.bisect_plane(bm, geom=geom, plane_co=(0, -z, 0), plane_no=(0, -1, 0), dist=1e-5,
                                   clear_inner=not outer, clear_outer=outer)
        bm.to_mesh(me); bm.free()
        B = L.Builder()
        P = L.get_co(shell)
        zlo, zhi = P[:, 2].min(), P[:, 2].max()
        R = max(np.abs(P[:, 0]).max(), 1.0)
        ytop, ybot = P[:, 1].max(), P[:, 1].min()
        cy = (ytop + ybot) / 2
        brs = []
        if ruin:
            full = Z.Probe(hull.P, hull.T)
            nb = 2 if zhi - zlo > 25 else 1
            for i in range(nb):
                zc = zlo + (zhi - zlo) * ((i + 1) / (nb + 1)) + rng.uniform(-2, 2)
                side = 1 if (i + zlib.crc32(key.encode())) % 2 else -1
                yc = cy + rng.uniform(-.15, .2) * (ytop - ybot)
                h = full.cast((side * (R + 30), yc, zc), (-side, 0, 0))
                if h is not None:
                    brs.append((h[0], h[1], rng.uniform(.16, .22) * (ytop - ybot) + .6))
            subdivide_near(shell, [c for c, _, _ in brs], [r * 2.2 for *_, r in brs])
            P = L.get_co(shell)
            for c, n, r in brs:
                P = Z.dent(P, c, n, r * 2.1, r * .32)
            L.set_co(shell, P)
        dent_probe = obj_probe([shell])
        thicken_open(shell, .02)
        obs = [shell]
        for p in self.acc:
            if self.in_sec(p.centroid()[2], key):
                o = mk('%s_%s_acc' % (boat, key), p.P, p.T, p.mat, lib)
                thicken_open(o)
                obs.append(o)
        c0 = np.array([0.0, cy, 0.0])
        for z, n_end in ((a, np.array([0, 0, -1.0])), (b, np.array([0, 0, 1.0]))):
            if z is None:
                continue
            if ruin:
                torn_end(B, dent_probe, z, n_end, c0, rng, self.upper)
            else:
                ring = outline(dent_probe, z, n_end, c0)
                if len(ring) >= 8:
                    cap(B, ring, n_end, 'M_UT58_Bulkhead', .08)
        for c, n, r in brs:
            h = dent_probe.cast(c + n * 6, -n)
            c2 = h[0] if h is not None else c
            Z.surface_patch(B, dent_probe, c2, n, r * .92, SOOT, rng, rings=4, seg=18, off=.04, thick=.035)
            Z.ribs(B, dent_probe, c2, n, r * .9, rng, pitch=.8, out=.22)
            Z.petals(B, c2, n, r, int(rng.integers(5, 10)), rng, length=(.5 * r, 1.0 * r), thick=.1,
                     outer=self.upper, probe=dent_probe, inward=.45, lift=.05)
        if ruin:
            self.notes.setdefault(key, {})['breaches'] = len(brs)
            for p in self.owned(key):
                o = self.damaged_part(p, key, B)
                if o is not None:
                    obs.append(o)
        if B.F:
            gen = B.to_object('%s_%s_gen' % (boat, key), lib)
            L.finish(gen, merge=0)
            obs.append(gen)
        ob = L.join(obs, '%s_%s%s' % (boat, key, '' if ruin else '_seal'))
        L.finish(ob, merge=0)
        if ruin:
            Z.char_faces(ob, [c for c, _, _ in brs], 3.0, .6, rng, max_area=.6)
        return ob

    # damaged accessory parts ------------------------------------------------------------------
    def damaged_part(self, p, key, B):
        rng = self.rng
        P = p.P.copy()
        mat = p.mat.copy()
        n = p.name
        used = np.unique(p.T)
        Q = P[used]
        c, Vt = Z.plate_axes(Q)
        if n.startswith('Propeller'):
            lo, hi = Q.min(0), Q.max(0)
            hub = np.array([(lo[0] + hi[0]) / 2, (lo[1] + hi[1]) / 2, c[2]])
            Rr = max(hi[0] - lo[0], hi[1] - lo[1]) / 2
            P = bend_blades(P, hub, 1.0, Rr, rng)
        elif n.startswith(('SternPlane', 'BowPlane', 'SailPlane')):
            root = Q[np.argmin(np.hypot(Q[:, 0] - (0 if not n.startswith('SailPlane') else 0), Q[:, 1] - c[1] if False else Q[:, 0] * 0))]
            inner = Q[np.argmin(np.abs(Q[:, 0]) + 0 * Q[:, 1])]
            axis = np.array([0, 0, 1.0])
            P = Z.rigid(P, np.ones(len(P), bool), inner, axis, math.radians(rng.uniform(12, 24)) * rng.choice([-1, 1]))
            out = np.abs(P[:, 0] - inner[0])
            P[:, 1] -= .06 * out ** 2 * rng.choice([-1, 1])
        elif 'Hatch' in n:
            nrm = Vt[2] if Vt[2].dot(c - np.array([0, c[1] - 3, c[2]])) > 0 else -Vt[2]
            st = rng.choice(['blown', 'ajar', 'sunk', 'gone'], p=[.4, .25, .2, .15])
            ext = Q - c
            hinge_dir = np.array([0, 0, 1.0]) if 'Tube' not in n else np.array([0, 1.0, 0])
            hinge_dir = hinge_dir - nrm * hinge_dir.dot(nrm); hinge_dir /= np.linalg.norm(hinge_dir)
            side = np.cross(nrm, hinge_dir)
            edge = c + side * np.abs(ext @ side).max() * np.sign(c[0] if abs(c[0]) > .05 else 1)
            if st == 'gone':
                Z.surface_patch(B, None, c - nrm * .12, nrm, max(np.abs(ext @ side).max(), .2), SOOT, rng, rings=2, seg=14, off=0, thick=.03)
                return None
            if st == 'blown':
                P = Z.rigid(P, np.ones(len(P), bool), edge, hinge_dir, math.radians(rng.uniform(70, 130)) * np.sign(side.dot(edge - c)) * -1)
                P = Z.bend_plate(P, np.ones(len(P), bool), edge, rng.uniform(.04, .1), rng)
            elif st == 'ajar':
                P = Z.rigid(P, np.ones(len(P), bool), edge, hinge_dir, math.radians(rng.uniform(15, 35)) * np.sign(side.dot(edge - c)) * -1)
            else:
                P = Z.rigid(P, np.ones(len(P), bool), c, hinge_dir, math.radians(rng.uniform(4, 9)), -nrm * rng.uniform(.08, .18))
            if st != 'sunk':
                Z.surface_patch(B, None, c - nrm * .1, nrm, max(np.abs(ext @ side).max(), .2) * .9, SOOT, rng, rings=2, seg=14, off=0, thick=.03)
            self.notes.setdefault(key, {}).setdefault('hatches', []).append(str(st))
        elif n.startswith('FlankArray') or n.startswith('UTD_Elastomer') or n.startswith('Duct') or n.startswith('UTD_Anode'):
            pass       # dented / charred below (after subdivision)
        elif 'Mast' in n:
            y0 = Q[:, 1].min() + (Q[:, 1].max() - Q[:, 1].min()) * rng.uniform(.45, .7)
            top = P[:, 1] > y0
            ax = np.array([1.0, 0, rng.uniform(-.4, .4)])
            P = Z.rigid(P, top, np.array([c[0], y0, c[2]]), ax, math.radians(rng.uniform(25, 60)) * rng.choice([-1, 1]))
            w = Z.smooth01((P[:, 1] - (y0 - 1.5)) / 1.5) * ~top
            P[:, 2] -= .25 * w ** 2
            mat = np.where(np.char.find(mat.astype(str), 'Glass') >= 0, SOOT, mat)
        elif n == 'Sail' or n.startswith('Sail_') or n.startswith('SailPanel') or n.startswith('Badge') or n.startswith('Marks_Sail'):
            pass
        elif n.startswith('UTD_Glass'):
            mat = np.full(len(mat), SOOT, object).astype(mat.dtype) if False else np.array([SOOT] * len(mat))
        o = mk('%s_%s_%s' % (self.boat, key, n), P, p.T, mat, self.lib)
        thicken_open(o)
        if n.startswith(('FlankArray', 'UTD_Elastomer', 'Duct', 'Sail')) and not n.startswith(('SailPanel', 'SailPlane', 'Sail_MastHouse')):
            if n == 'Sail':
                L_ = L
                ctr = [c + np.array([np.sign(rng.normal()) * (Q[:, 0].max()), .6, (Q[:, 2].max() - c[2]) * .35]),
                       np.array([c[0], Q[:, 1].max(), Q[:, 2].max() - 1.2])]
            else:
                ctr = [Q[rng.integers(len(Q))]]
            subdivide_near(o, ctr, [2.5] * len(ctr), max_edge=.4, rounds=5)
            PP = L.get_co(o)
            for cc in ctr:
                nn = cc - c; nn[2] = 0 if n != 'Sail' or cc[1] < Q[:, 1].max() - .1 else nn[2]
                if n == 'Sail' and cc[1] >= Q[:, 1].max() - .1:
                    nn = np.array([0, 1.0, .5])
                nn = nn / max(np.linalg.norm(nn), 1e-6)
                PP = Z.dent(PP, cc, nn, 2.0, .45 if n == 'Sail' else .3)
            L.set_co(o, PP)
            if n == 'Sail':
                pr = obj_probe([o])
                cc = ctr[0]; nn = np.array([np.sign(cc[0]), 0, 0.0])
                h = pr.cast(cc + nn * 4, -nn)
                if h is not None:
                    Z.surface_patch(B, pr, h[0], h[1], .9, SOOT, rng, rings=3, seg=16, off=.025, thick=.03, along=(0, 1, 0))
                    Z.ribs(B, pr, h[0], h[1], .85, rng, pitch=.6, along=(0, 1, 0), out=.15)
                    Z.petals(B, h[0], h[1], 1.0, int(rng.integers(5, 8)), rng, length=(.45, .9), thick=.08,
                             outer=self.upper, probe=pr, inward=.4, along=(0, 1, 0))
        return o

    def sail(self):
        B = L.Builder()
        obs = []
        for n, p in self.parts.items():
            if HIDE['sail'](n):
                o = self.damaged_part(p, 'sail', B)
                if o is not None:
                    obs.append(o)
        # list the whole sail 5 deg about its root line (slumped on cracked foundations)
        root_y = self.parts['Sail'].P[:, 1].min()
        if B.F:
            gen = B.to_object(self.boat + '_sail_gen', self.lib); L.finish(gen, merge=0); obs.append(gen)
        ob = L.join(obs, self.boat + '_sail')
        P = L.get_co(ob)
        zc = self.parts['Sail'].centroid()[2]
        P = Z.rigid(P, P[:, 1] > root_y - .5, np.array([0, root_y, zc]), (0, 0, 1), math.radians(5 * (1 if self.rng.random() < .5 else -1)))
        L.set_co(ob, P)
        L.finish(ob, merge=0)
        Z.char_faces(ob, [self.parts['Sail'].centroid()], 3.5, .35, self.rng, max_area=.8)
        return ob

    def radar(self):
        B = L.Builder()
        p = self.parts['Mast_Radar']
        o = self.damaged_part(p, 'Radar', B)
        ob = L.join([o], self.boat + '_Radar') if True else o
        ob.name = self.boat + '_Radar'; ob.data.name = ob.name
        L.finish(ob, merge=0)
        Z.char_faces(ob, [p.centroid()], 2.0, .5, self.rng)
        return ob

    def build(self):
        out = []
        for key in ('bow', 'midships', 'stern'):
            out.append(self.section(key, True))
            out.append(self.section(key, False))
        out.append(self.sail())
        out.append(self.radar())
        return out


def drop_bad_islands(ob, max_faces=400):
    """Last resort: delete small debris islands that still carry non-manifold / open edges."""
    bm = bmesh.new(); bm.from_mesh(ob.data)
    bad_e = {e.index for e in bm.edges if len(e.link_faces) != 2}
    kill, info = [], []
    for grp in L.islands(bm):
        if len(grp) <= max_faces and any(e.index in bad_e for f in grp for e in f.edges):
            kill += grp
            info.append(len(grp))
    if kill:
        bmesh.ops.delete(bm, geom=list(set(kill)), context='FACES')
        loose = [v for v in bm.verts if not v.link_faces]
        bmesh.ops.delete(bm, geom=loose, context='VERTS')
    bm.to_mesh(ob.data); bm.free()
    L.finish(ob, merge=0)
    return info


def build(boats=None):
    L.reset()
    lib = L.MatLib()
    Z.LIB = lib
    res = {}
    for boat in boats or BOATS:
        bb = BoatBuilder(boat, lib)
        objs = bb.build()
        fixed = {}
        for o in objs:
            q = L.qa(o)
            if not q['pass']:
                L.repair(o, rounds=4)
                if not L.qa(o)['pass']:
                    fixed[o.name]['dropped_islands'] = drop_bad_islands(o)
                fixed[o.name] = dict(nm=q['nonmanifold_edges'], boundary=q['boundary_edges'], inverted=q['inverted_islands'])
        res[boat] = (objs, bb.notes, fixed, lib)
        for o in objs:
            q = L.qa(o)
            print('NODE', o.name, q['tris'], q['pass'], q['boundary_edges'], q['nonmanifold_edges'], q['inverted_islands'], flush=True)
    return res


if __name__ == '__main__':
    import json
    args = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    boats = [a for a in args if a in BOATS] or None
    res = build(boats)
    out = Path(__file__).resolve().parent / 'out'
    out.mkdir(exist_ok=True)
    allqa = {}
    for boat, (objs, notes, fixed, lib) in res.items():
        path = out / (boat + '_BattleDamage_v058.glb')
        rep, size = L.write_glb(path, objs, lib, extras=dict(source=boat + '.utrefit', stations=[-.38, .49]))
        aud = L.audit_glb(path)
        allqa[boat] = dict(qa={o.name: L.qa(o) for o in objs}, notes=notes, repaired=fixed, write=rep, audit=aud, bytes=size)
        print('WROTE', path, size)
    (Path(__file__).resolve().parent / ('qa_fleet_v058.json' if boats is None else '_qa_fleet_dbg.json')).write_text(json.dumps(allqa, indent=1, default=str))
    if '--blend' in args:
        bpy.ops.file.pack_all()
        bpy.ops.wm.save_as_mainfile(filepath=str(out.parent / '_work' / 'fleet_v058.blend'))
