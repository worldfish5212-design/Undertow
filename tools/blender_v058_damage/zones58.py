"""K-99B per-zone battle damage (v058) -> out/K99B_BattleDamage_v058.glb

Contract (src/Undertow.Core/Boss/K99BBattleDamage.cs, read-only):
  * one node per zone key (23 = 22 setup UnitPart keys with drone_catapult split L/R, + spine);
  * when a zone is lost the game *removes* that zone's Rev15 triangles (same keying as Refresh():
    dominant bone -> setup zone, with per-mesh overrides) and shows our node in the bind-pose
    model frame (sail zones re-parented to DEF_Sail_R with the bind rotation -> also bind frame);
  * Hull_Main is never removed, only dented (bow z=94 / spine z=-12 / twin_stern z=-91), so those
    zones carry breach overlays fitted to the *dented* hull surface.

So every node = the zone's own Rev15 triangles (original UVs + Rev15 material names) driven into a
damaged state + generated breach detail (M_UT58_* materials, no emissive):
  hatches/doors/fins/planes are pushed along their *real* Rev15 hinge (largest deviation found in
  the 16 clips) - blown past open and warped, jammed ajar, sunk into the well, or gone;
  smooth dent / twist / buckle fields; charred faces -> M_UT58_Soot; curled thick plates, T-frames,
  soot floors and split canisters in exposed wells. No spikes, no sine crumpling.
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
from glb_io import Glb, Poser, REV15, setup, art   # noqa: E402

SKIP = {'Lance_Assembly', 'Barbette_Stage1_Only', 'PD_TurretProxy', 'Deck_Fittings', 'Spine_Doors', 'Hull_Main'}
OVERRIDE = {'Stern_Propulsion': 'twin_stern', 'DivePlanes': 'bow', 'Railgun_Cooling': 'railgun_cooling',
            'Autoloader': 'WP_Autoloader', 'Sail_AESA': 'sail_aesa', 'PD_Grid': 'pd_grid'}
ZONES = ['WP_Autoloader', 'aft_sam', 'ballast_port', 'ballast_stbd', 'bow', 'cm_port', 'cm_stbd',
         'drone_catapult_L', 'drone_catapult_R', 'flank_sam_port', 'flank_sam_stbd', 'pd_grid', 'port_fore_sam',
         'railgun_cooling', 'sail', 'sail_aesa', 'sail_fcr', 'spine', 'tactical_vls', 'torp_bow', 'torp_waist',
         'tow_array', 'twin_stern']
SOOT, OX, STEEL, TILE = 'M_UT58_Soot', 'M_UT58_RedOxide', 'M_UT58_TornSteel', 'M_UT58_AnechoicTile'
T_FRAME = [(-.045, .02), (-.045, -.26), (-.15, -.26), (-.15, -.33), (.15, -.33), (.15, -.26), (.045, -.26), (.045, .02)]


# ----------------------------------------------------------------------------------------------
# quaternions (glTF xyzw)
# ----------------------------------------------------------------------------------------------
def qmul(a, b):
    ax, ay, az, aw = a; bx, by, bz, bw = b
    return np.array([aw * bx + ax * bw + ay * bz - az * by, aw * by - ax * bz + ay * bw + az * bx,
                     aw * bz + ax * by - ay * bx + az * bw, aw * bw - ax * bx - ay * by - az * bz])


def qinv(q):
    return np.array([-q[0], -q[1], -q[2], q[3]]) / np.dot(q, q)


def q_aa(q):
    q = q / np.linalg.norm(q)
    if q[3] < 0:
        q = -q
    s = np.linalg.norm(q[:3])
    ang = 2 * math.atan2(s, q[3])
    return (q[:3] / s if s > 1e-9 else np.array([1.0, 0, 0])), ang


def aa_q(ax, ang):
    ax = np.asarray(ax, 'f8') / np.linalg.norm(ax)
    return np.array([*(ax * math.sin(ang / 2)), math.cos(ang / 2)])


def rot(ax, ang):
    ax = np.asarray(ax, 'f8') / np.linalg.norm(ax)
    K = np.array([[0, -ax[2], ax[1]], [ax[2], 0, -ax[0]], [-ax[1], ax[0], 0]])
    return np.eye(3) + math.sin(ang) * K + (1 - math.cos(ang)) * K @ K


def smooth01(x):
    x = np.clip(x, 0, 1)
    return x * x * (3 - 2 * x)


# ----------------------------------------------------------------------------------------------
class Rig:
    """Rev15 skeleton + per-bone 'open' state = largest local deviation from rest over all clips."""

    def __init__(self, g):
        self.g = g
        self.poser = Poser(g)
        self.names = [n['name'] for n in g.g['nodes']]
        self.idx = {n: i for i, n in enumerate(self.names)}
        self.open = {}
        rest = self.poser.rest
        for a in g.g['animations']:
            for ch in a['channels']:
                path = ch['target']['path']
                if path not in ('rotation', 'translation'):
                    continue
                node = ch['target']['node']
                V = g.accessor(a['samplers'][ch['sampler']]['output']).astype('f8')
                st = self.open.setdefault(node, dict(r=rest[node]['r'].copy(), t=rest[node]['t'].copy(), score=0.0, rs=0.0, ts=0.0))
                if path == 'rotation':
                    q0 = rest[node]['r']
                    ang = np.array([q_aa(qmul(qinv(q0), v))[1] for v in V])
                    k = int(ang.argmax())
                    if ang[k] > st['rs']:
                        st['rs'] = float(ang[k]); st['r'] = V[k].copy()
                else:
                    d = np.linalg.norm(V - rest[node]['t'], axis=1)
                    k = int(d.argmax())
                    if d[k] > st['ts']:
                        st['ts'] = float(d[k]); st['t'] = V[k].copy()

    def moving(self, name, min_deg=3.0, min_t=.05):
        st = self.open.get(self.idx[name])
        if name == 'DEF_Root' or not st:
            return False
        return bool(st['rs'] > math.radians(min_deg) or (st['ts'] > min_t and st['ts'] < .6))

    def locals(self, factors):
        """factors: {bone name: f or (f, extra_quat_local)} -> pose locals."""
        Lc = self.poser.local()
        for name, f in factors.items():
            extra = None
            if isinstance(f, tuple):
                f, extra = f
            i = self.idx[name]
            st = self.open.get(i)
            r0, t0 = self.poser.rest[i]['r'], self.poser.rest[i]['t']
            if name == 'DEF_Root':
                continue
            if st:
                ax, ang = q_aa(qmul(qinv(r0), st['r']))
                if ang > math.radians(150):          # spinners (rotors, radar, winch): small random clock
                    ang, f = math.radians(25), float(np.clip(f, -1, 1))
                Lc[i]['r'] = qmul(r0, aa_q(ax, ang * f))
                # only hinge motion is driven; long slides / launches / lifts stay stowed (a wrecked
                # mechanism jams, it does not fly 58 m out of its bay)
                if st['ts'] < .6:
                    Lc[i]['t'] = t0 + (st['t'] - t0) * min(max(f, 0.0), 1.0)
            if extra is not None:
                Lc[i]['r'] = qmul(Lc[i]['r'], extra)
        return Lc

    def skin(self, mesh, Lc):
        W = self.poser.world(Lc)
        return self.poser.skin(mesh, W), W


def zone_masks(g, S):
    """{zone: [(mesh_name, tri_mask)]} with exactly K99BBattleDamage.Refresh() keying."""
    Z = {b: k for k, z in S['UnitPart'].items() for b in z['bones']}
    out = {}
    for mn in g.mesh_names():
        mid = mn[8:] if mn.startswith('SK_K99B_') else mn
        if mid in SKIP:
            continue
        m = g.mesh(mn)
        a = m['T'][:, 0]
        keys = np.array([Z[b] for b in m['bone'][a]], object)
        if mid == 'DroneCatapult':
            keys = np.where(m['P'][a, 0] < 0, 'drone_catapult_L', 'drone_catapult_R').astype(object)
        elif mid in OVERRIDE:
            keys[:] = OVERRIDE[mid]
        elif mid == 'Sail_System':
            keys = np.where(keys == 'sail_fcr', 'sail_fcr', 'sail').astype(object)
        for k in set(keys.tolist()):
            out.setdefault(k, []).append((mn, keys == k))
    return out


class Probe:
    """Ray caster over a triangle soup (model frame)."""

    def __init__(self, P, T):
        self.A = P[T[:, 0]]; self.E1 = P[T[:, 1]] - self.A; self.E2 = P[T[:, 2]] - self.A
        n = np.cross(self.E1, self.E2)
        self.N = n / np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-12)

    def cast(self, o, d):
        o = np.asarray(o, 'f8'); d = np.asarray(d, 'f8'); d = d / np.linalg.norm(d)
        p = np.cross(d, self.E2); det = (self.E1 * p).sum(1)
        ok = np.abs(det) > 1e-12
        inv = np.where(ok, 1 / np.where(ok, det, 1), 0)
        s = o - self.A
        u = (s * p).sum(1) * inv
        q = np.cross(s, self.E1)
        v = (q * d).sum(1) * inv
        t = (self.E2 * q).sum(1) * inv
        m = ok & (u >= -1e-9) & (v >= -1e-9) & (u + v <= 1 + 1e-9) & (t > 1e-6)
        if not m.any():
            return None
        i = np.nonzero(m)[0][np.argmin(t[m])]
        n = self.N[i] if self.N[i].dot(d) < 0 else -self.N[i]
        return o + d * t[i], n


def dented_hull(g, region):
    """Replicates the Hull_Main vertex displacement of K99BBattleDamage.Refresh() for one region."""
    m = g.mesh('SK_K99B_Hull_Main')
    P = m['P'].astype('f8').copy()
    c = {'bow': 94, 'spine': -12, 'twin_stern': -91}[region]
    reg = np.where(P[:, 2] > 65, 'bow', np.where(P[:, 2] < -65, 'twin_stern', 'spine'))
    sel = reg == region
    dz = (P[:, 2] - c) / 7; dy = (P[:, 1] + 3) / 4.4; dx = P[:, 0] / 5
    side = sel & (np.abs(P[:, 0]) > 10)
    P[side, 0] -= np.sign(P[side, 0]) * 2.4 * np.maximum(0, 1 - dz[side] ** 2 - dy[side] ** 2)
    if region != 'twin_stern':
        top = sel & (P[:, 1] > 3)
        P[top, 1] -= 2.7 * np.maximum(0, 1 - dz[top] ** 2 - dx[top] ** 2)
    return P, m['T']


# ----------------------------------------------------------------------------------------------
# generated breach detail
# ----------------------------------------------------------------------------------------------
def frame_basis(n, along=(0, 0, 1)):
    n = np.asarray(n, 'f8'); n = n / np.linalg.norm(n)
    e1 = np.asarray(along, 'f8') - n * np.dot(along, n)
    if np.linalg.norm(e1) < 1e-6:
        e1 = np.cross(n, [1, 0, 0])
    e1 /= np.linalg.norm(e1)
    return n, e1, np.cross(n, e1)


def petals(B, c, n, r, count, rng, length=(.9, 2.0), curl=(35, 80), thick=.16, outer='M_K99B_Hull_Anechoic', inner=OX,
           rim=STEEL, along=(0, 0, 1), lift=.03, probe=None, inward=0.0):
    """Thick plates hinged on a circle of radius r around c (surface normal n).
    Outward petals curl up and back (blast-back); inward petals fold down into the breach.
    Hinges sit on the real (dented) surface when a probe is given. Tips are rounded: the free edge
    keeps >= 60 % of the hinge width, so nothing reads as a spike."""
    n, e1, e2 = frame_basis(n, along)
    nu, nv = 6, 5
    a0 = rng.uniform(0, 2 * np.pi)
    for i in range(count):
        am = a0 + 2 * np.pi * i / count + rng.normal(0, .12)
        half = np.pi / count * rng.uniform(.72, .9)
        inn = rng.random() < inward
        Lp = rng.uniform(*length) * (.62 if inn else 1.0)
        cu = math.radians(rng.uniform(*curl) * (.45 if inn else 1.0))
        sgn = -1.0 if inn else 1.0
        twist = rng.normal(0, .1)
        O = np.zeros((nu, nv, 3)); I = np.zeros((nu, nv, 3))
        for j in range(nv):
            w = 2 * j / (nv - 1) - 1
            Lj = Lp * (.8 + .2 * math.cos(w * math.pi / 2))
            ah = am + half * w
            erh = math.cos(ah) * e1 + math.sin(ah) * e2
            base = c + erh * r
            nb = n
            if probe is not None:
                h = probe.cast(base + n * 4, -n)
                if h is not None:
                    base, nb = h[0], h[1]
            nb = nb / np.linalg.norm(nb)
            for k in range(nu):
                s_ = k / (nu - 1)
                a = am + half * w * (1 - .34 * s_)
                er = math.cos(a) * e1 + math.sin(a) * e2
                er = er - nb * er.dot(nb); er /= np.linalg.norm(er)
                et = np.cross(nb, er)
                phi = cu * s_
                Rc = Lj / cu
                p = base + sgn * er * (Rc * math.sin(phi)) + sgn * nb * (Rc * (1 - math.cos(phi))) + nb * lift                     + et * (twist * s_ * w * Lj * .3)
                if k == nu - 1:
                    p = p + er * rng.normal(0, .045) + et * rng.normal(0, .03)
                ns = -math.sin(phi) * er * sgn + math.cos(phi) * nb
                if inn:
                    ns = math.sin(phi) * er + math.cos(phi) * nb
                O[k, j] = p; I[k, j] = p - ns * thick
        B.solid(O, I, (outer, inner, rim))


def surface_patch(B, probe, c, n, r, mat, rng, rings=4, seg=18, off=.03, thick=.04, r_in=0.0, ragged=.18, along=(0, 0, 1)):
    """Thin closed sheet conforming to the surface (soot floor / scorch annulus)."""
    n, e1, e2 = frame_basis(n, along)
    O = []
    rr = np.linspace(max(r_in, 1e-3) if r_in else .05, r, rings)
    jag = 1 + ragged * (rng.random(seg) - .5)
    for ri, rad in enumerate(rr):
        row = []
        for j in range(seg):
            a = 2 * np.pi * j / seg
            rad_j = rad * (jag[j] if ri == rings - 1 else 1)
            q = c + (math.cos(a) * e1 + math.sin(a) * e2) * rad_j
            h = probe.cast(q + n * 4, -n) if probe is not None else None
            row.append(h[0] + h[1] * off if h is not None else q + n * off)
        O.append(row)
    O = np.array(O)
    I = O - n * thick
    # u = angle (wrapped), v = radius; a disc keeps a 5 cm pin-hole (closed tube wall) at the centre
    B.solid(np.transpose(O, (1, 0, 2)), np.transpose(I, (1, 0, 2)), (mat, mat, mat), wrap_u=True)


def ribs(B, probe, c, n, r, rng, pitch=1.2, along=(0, 0, 1), mat='M_UT58_ZincPrimer', out=.30, samples=9):
    """Exposed T-section frames across a breach, following the (dented) surface."""
    n, e1, e2 = frame_basis(n, along)
    ks = np.arange(-math.floor(r / pitch), math.floor(r / pitch) + 1) * pitch + rng.uniform(-.2, .2)
    for k in ks:
        if abs(k) > r - .25:
            continue
        h = math.sqrt(max(r * r - k * k, 0)) * .92
        pts = []
        for t in np.linspace(-h, h, samples):
            q = c + e1 * k + e2 * t
            hit = probe.cast(q + n * 4, -n) if probe is not None else None
            p0, nn = (hit if hit is not None else (q, n))
            pts.append(p0 + nn * out)
        pts = np.array(pts)
        if len(pts) >= 3:
            B.bar(pts, 0, 0, mat, up=n, profile=T_FRAME)


def canister(B, base, aim, r, h, rng, mat=SOOT):
    """Split missile canister: tilted short tube with a flared (burst, not spiky) top."""
    aim = np.asarray(aim, 'f8'); aim = aim / np.linalg.norm(aim)
    tilt = rot(np.cross(aim, [0.3, 0, 1]) + 1e-6, math.radians(rng.uniform(4, 12)))
    d = tilt @ aim
    path = [base + d * (h * s) for s in (0, .55, .85, 1.0)]
    B.tube(path, [r, r, r * 1.08, r * 1.28], mat, sides=12, cap_mat=SOOT)


def casing(B, p, d, r=.17, L=1.1, mat='M_K99B_Busbar_Copper'):
    d = np.asarray(d, 'f8'); d /= np.linalg.norm(d)
    B.tube([p - d * L / 2, p + d * L / 2], r, mat, sides=10)


def slab(B, c, u, v, w, h, t, mat):
    """Small closed plate (detached AESA tile / door fragment)."""
    u = np.asarray(u, 'f8') / np.linalg.norm(u); v = np.asarray(v, 'f8') / np.linalg.norm(v)
    n = np.cross(u, v)
    O = np.array([[c + u * (a * w / 2) + v * (b * h / 2) + n * t / 2 for b in (-1, 1)] for a in (-1, 1)])
    I = O - n * t
    B.solid(O, I, (mat, mat, mat))


# ----------------------------------------------------------------------------------------------
# post-object vertex fields (applied to Rev15 copies; position-only => closure preserved)
# ----------------------------------------------------------------------------------------------
def dent(P, c, n, R, depth, aniso=None):
    """Smooth push of depth along -n inside radius R (C2 bump)."""
    n = np.asarray(n, 'f8'); n = n / np.linalg.norm(n)
    d = P - c
    if aniso is not None:
        d = d * np.asarray(aniso)
    rr = np.linalg.norm(d - np.outer(d @ n, n), axis=1) / R
    w = np.clip(1 - rr * rr, 0, 1) ** 2
    near = np.abs(d @ n) < R
    return P - np.outer(w * near * depth, n)


def char_faces(ob, centers, radius, prob, rng, facing=None, max_area=None):
    """Re-assign faces near impact centres to M_UT58_Soot (burnt paint)."""
    me = ob.data
    if SOOT not in [m.name for m in me.materials]:
        me.materials.append(bpy.data.materials[SOOT] if SOOT in bpy.data.materials else LIB.get(SOOT))
    si = [m.name for m in me.materials].index(SOOT)
    nf = len(me.polygons)
    cen = np.zeros(nf * 3); me.polygons.foreach_get('center', cen); cen = L.to_m(cen.reshape(-1, 3))
    nrm = np.zeros(nf * 3); me.polygons.foreach_get('normal', nrm); nrm = L.to_m(nrm.reshape(-1, 3))
    mi = np.zeros(nf, 'i4'); me.polygons.foreach_get('material_index', mi)
    hit = np.zeros(nf, bool)
    for c in centers:
        dd = np.linalg.norm(cen - c, axis=1) / radius
        p = prob * np.clip(1.15 - dd, 0, 1)
        hit |= rng.random(nf) < p
    if facing is not None:
        hit &= (nrm @ np.asarray(facing)) > .2
    if max_area is not None:
        ar = np.zeros(nf); me.polygons.foreach_get('area', ar)
        hit &= ar < max_area
    glass = [k for k, m in enumerate(me.materials) if 'Glass' in m.name or 'Glow' in m.name]
    mi[hit] = si
    me.polygons.foreach_set('material_index', mi)
    me.update()
    return int(hit.sum())


def subdivide_z(ob, z0, z1, step):
    me = ob.data
    bm = bmesh.new(); bm.from_mesh(me)
    for z in np.arange(z0, z1 + 1e-6, step):
        geom = bm.verts[:] + bm.edges[:] + bm.faces[:]
        bmesh.ops.bisect_plane(bm, geom=geom, plane_co=(0, -z, 0), plane_no=(0, 1, 0), dist=1e-5)
    bmesh.ops.triangulate(bm, faces=bm.faces[:])
    bm.to_mesh(me); bm.free()


def plate_axes(Q):
    c = Q.mean(0)
    _, _, Vt = np.linalg.svd(Q - c, full_matrices=False)
    return c, Vt          # rows: largest .. smallest


def bend_plate(P, sel, origin, k, rng):
    """Warp a (posed) hatch / fin: displacement along its thin axis ~ k * distance^2 from origin."""
    if sel.sum() < 4:
        return P
    Q = P[sel]
    c, Vt = plate_axes(Q)
    n = Vt[2]
    d = Q - origin
    inplane = d - np.outer(d @ n, n)
    s = np.linalg.norm(inplane, axis=1)
    Q = Q + np.outer(k * s * s, n)
    P = P.copy(); P[sel] = Q
    return P


def rigid(P, sel, pivot, axis, ang, trans=(0, 0, 0)):
    P = P.copy()
    R = rot(axis, ang)
    P[sel] = (P[sel] - pivot) @ R.T + pivot + np.asarray(trans)
    return P


LIB = None


# ----------------------------------------------------------------------------------------------
# zone context
# ----------------------------------------------------------------------------------------------
class Ctx:
    def __init__(self):
        global LIB
        self.g = Glb(REV15)
        self.S = setup()
        self.rig = Rig(self.g)
        self.masks = zone_masks(self.g, self.S)
        self.lib = LIB = L.MatLib(self.g)
        self.meshes = {}
        self.cells = {}
        for grp in self.S['vls_cells'].values():
            for c in grp:
                self.cells.setdefault(c['hatch'], []).append(c)
        self.zone_bones = {k: set(z['bones']) for k, z in self.S['UnitPart'].items()}
        self.hull = {}

    def mesh(self, mn):
        if mn not in self.meshes:
            self.meshes[mn] = self.g.mesh(mn)
        return self.meshes[mn]

    def hull_probe(self, region=None):
        if region not in self.hull:
            if region:
                P, T = dented_hull(self.g, region)
            else:
                m = self.g.mesh('SK_K99B_Hull_Main'); P, T = m['P'].astype('f8'), m['T']
            self.hull[region] = Probe(P, T)
        return self.hull[region]

    def pivot(self, bone):
        return art(self.S['bones'][bone]['pivot'])


class _FakeG:
    def __init__(self, d):
        self.d = d

    def mesh(self, name):
        return self.d[name]


class Zone:
    """Collects the posed / deformed Rev15 parts of one zone plus generated detail."""

    def __init__(self, ctx, key):
        self.ctx, self.key = ctx, key
        self.rng = np.random.default_rng(zlib.crc32(key.encode()) + 58)
        self.B = L.Builder()
        self.parts = []          # (mesh_name, P, tri_mask, mats, bones)
        self.notes = {}

    # Rev15 parts ------------------------------------------------------------------------------
    def load(self, factors=None):
        out = []
        Lc = self.ctx.rig.locals(factors or {})
        for mn, mask in self.ctx.masks.get(self.key, []):
            m = self.ctx.mesh(mn)
            P, W = self.ctx.rig.skin(m, Lc)
            mat = m['mat'].copy()
            # the loader lights *RadiatorCore / *LockGlow emissive: a destroyed zone must not glow
            dead = np.char.endswith(mat.astype(str), 'RadiatorCore') | np.char.endswith(mat.astype(str), 'LockGlow')
            mat = np.where(dead, SOOT, mat)
            out.append(dict(mn=mn, P=P, mask=mask.copy(), mat=mat, bone=m['bone'], T=m['T'], W=W))
        self.parts = out
        return out

    def bones_moving(self):
        bs = set()
        for pt in self.parts:
            used = np.unique(pt['T'][pt['mask']])
            bs |= set(pt['bone'][used].tolist())
        return sorted(b for b in bs if self.ctx.rig.moving(b))

    def sel(self, pt, bone):
        return pt['bone'] == bone

    def drop_bone(self, pt, bone):
        a = pt['T'][:, 0]
        pt['mask'] &= ~(pt['bone'][a] == bone)

    def objects(self):
        obs = []
        for k, pt in enumerate(self.parts):
            if not pt['mask'].any():
                continue
            d = dict(self.ctx.mesh(pt['mn']))
            d['P'] = pt['P']; d['mat'] = pt['mat']
            obs.append(L.rev15_object(_FakeG({pt['mn']: d}), pt['mn'], self.ctx.lib, '%s_r%d' % (self.key, k), pt['mask']))
        return obs

    def finish(self, post=None):
        obs = self.objects()
        if post:
            for o in obs:
                post(o)
        if self.B.F:
            gen = self.B.to_object(self.key + '_gen', self.ctx.lib)
            L.finish(gen, merge=1e-6)
            obs.append(gen)
        ob = L.join(obs, self.key) if len(obs) > 1 else obs[0]
        ob.name = self.key; ob.data.name = self.key
        L.finish(ob, merge=0)
        return ob

    # hatches ----------------------------------------------------------------------------------
    def hatch_plan(self, bones, weights):
        names = list(weights)
        p = np.array([weights[n] for n in names], 'f8'); p /= p.sum()
        plan = {}
        for b in bones:
            st = names[self.rng.choice(len(names), p=p)]
            if st in ('blown', 'ajar') and not self.ctx.rig.moving(b):
                st = 'sunk'
            plan[b] = st
        return plan

    def factors_for(self, plan):
        f = {}
        for b, st in plan.items():
            if st == 'blown':
                ax = self.rng.normal(size=3)
                f[b] = (self.rng.uniform(1.12, 1.45), aa_q(ax, math.radians(self.rng.uniform(4, 10))))
            elif st == 'ajar':
                f[b] = (self.rng.uniform(.12, .36), aa_q(self.rng.normal(size=3), math.radians(self.rng.uniform(2, 6))))
        return f

    def apply_hatches(self, plan, up=None):
        rng = self.rng
        for pt in self.parts:
            for b, st in plan.items():
                sel = self.sel(pt, b)
                if not sel.any():
                    continue
                if st == 'gone':
                    self.drop_bone(pt, b)
                elif st == 'blown':
                    o = pt['W'][self.ctx.rig.idx[b]][:3, 3]
                    pt['P'] = bend_plate(pt['P'], sel, o, rng.choice([-1, 1]) * rng.uniform(.025, .06), rng)
                elif st == 'sunk':
                    Q = pt['P'][sel]
                    c, Vt = plate_axes(Q)
                    n = Vt[2] if up is None else np.asarray(up, 'f8')
                    if n[1] < 0 and up is None:
                        n = -n
                    pt['P'] = rigid(pt['P'], sel, c, Vt[0], math.radians(rng.uniform(4, 9)) * rng.choice([-1, 1]),
                                    -n * rng.uniform(.14, .32))
        self.notes['hatches'] = {s: sum(1 for v in plan.values() if v == s) for s in set(plan.values())}

    def rest_points(self, bone):
        for pt in self.parts:
            m = self.ctx.mesh(pt['mn'])
            sel = m['bone'] == bone
            if sel.any():
                return m['P'][sel].astype('f8')
        return None

    def scorch_ring(self, bone, aim, extra=.45, h_off=.02):
        """Burnt-paint border hugging the hatch footprint (rounded rectangle, smoothly varying width),
        lying on the deck around the opening - never covers the well."""
        Q = self.rest_points(bone)
        if Q is None:
            return
        aim = np.asarray(aim, 'f8'); aim /= np.linalg.norm(aim)
        c = Q.mean(0)
        top = (Q - c) @ aim
        c = c + aim * (top.max() + h_off + self.rng.uniform(0, .015))
        d = Q - c; d = d - np.outer(d @ aim, aim)
        _, _, Vt = np.linalg.svd(d, full_matrices=False)
        u = Vt[0] - aim * Vt[0].dot(aim); u /= np.linalg.norm(u); v = np.cross(aim, u)
        ea, eb = np.abs(d @ u).max() + .03, np.abs(d @ v).max() + .03
        seg, m = 48, 6.0
        ph = self.rng.uniform(0, 6.3, 2)
        O = []
        for k in range(seg):
            t = 2 * np.pi * k / seg
            ct, st = math.cos(t), math.sin(t)
            sx = math.copysign(abs(ct) ** (2 / m), ct); sy = math.copysign(abs(st) ** (2 / m), st)
            w = extra * (.75 + .3 * math.sin(3 * t + ph[0]) + .15 * math.sin(7 * t + ph[1]))
            O.append([c + u * (ea * sx) + v * (eb * sy), c + u * ((ea + w) * sx) + v * ((eb + w) * sy)])
        O = np.array(O)
        self.B.solid(O, O - aim * .035, (SOOT, SOOT, SOOT), wrap_u=True)

    def wells(self, plan):
        rng = self.rng
        n = 0
        for b, st in plan.items():
            if st not in ('blown', 'ajar', 'gone'):
                continue
            for c in self.ctx.cells.get(b, []):
                p = art(c['pos']); a = art(c['aim']); a /= np.linalg.norm(a)
                r = c['well']['r_in']
                floor = p - a * 1.98
                surface_patch(self.B, None, floor, a, r * .96, SOOT, rng, rings=2, seg=14, off=.03, thick=.05, ragged=.05)
                if st != 'ajar' and rng.random() < .62:
                    canister(self.B, floor + a * .06, a, r * .74, rng.uniform(.6, 1.6), rng,
                             mat=SOOT if rng.random() < .5 else STEEL)
                n += 1
            if st in ('blown', 'gone') or rng.random() < .4:
                cs = self.ctx.cells.get(b)
                aim = art(cs[0]['aim']) if cs else np.array([0, 1.0, 0])
                self.scorch_ring(b, aim)
        self.notes['wells'] = n

    # breaches ---------------------------------------------------------------------------------
    def breach(self, probe, c, n, r, count, inward=.0, along=(0, 0, 1), frames=True, length=(.9, 1.9), thick=.16,
               outer='M_K99B_Hull_Anechoic'):
        surface_patch(self.B, probe, c, n, r * .94, SOOT, self.rng, rings=4, seg=18, off=.03, thick=.04)
        if frames:
            ribs(self.B, probe, c, n, r * .9, self.rng, along=along)
        petals(self.B, c, n, r, count, self.rng, length=length, thick=thick, along=along, probe=probe,
               inward=inward, outer=outer)

    def side_breach(self, region, side, y, z, r=2.1, count=7, inward=.45):
        probe = self.ctx.hull_probe(region)
        h = probe.cast((side * 45.0, y, z), (-side, 0, 0))
        if h is None:
            return None
        self.breach(probe, h[0], h[1], r, count, inward=inward)
        return h[0]


# ----------------------------------------------------------------------------------------------
# recipes
# ----------------------------------------------------------------------------------------------
VLS_W = dict(blown=.30, ajar=.22, sunk=.18, gone=.14, intact=.16)


def r_vls(z):
    z.load()
    bones = z.bones_moving() or sorted({b for pt in z.parts for b in pt['bone'][np.unique(pt['T'][pt['mask']])]})
    plan = z.hatch_plan(bones, VLS_W)
    z.load(z.factors_for(plan))
    z.apply_hatches(plan)
    z.wells(plan)
    return z.finish()


def r_pd(z):
    z.load()
    bones = [b for b in z.bones_moving()]
    plan = z.hatch_plan(bones, dict(blown=.28, ajar=.26, sunk=.26, intact=.2))
    z.load(z.factors_for(plan))
    z.apply_hatches(plan)
    for b, st in plan.items():
        if st == 'blown':
            z.scorch_ring(b, (0, 1, 0), extra=.35)
    return z.finish()


def r_doors(z, weights=dict(blown=.4, ajar=.3, sunk=.2, intact=.1), scorch=True, breach_at=None):
    """Torpedo muzzle doors / CM launchers / tow fairing: hinge-driven doors + scorched recess."""
    z.load()
    bones = z.bones_moving()
    plan = z.hatch_plan(bones, weights)
    z.load(z.factors_for(plan))
    z.apply_hatches(plan)
    centers = []
    for b, st in plan.items():
        Q = z.rest_points(b)
        if Q is None:
            continue
        c, Vt = plate_axes(Q)
        n = Vt[2]
        out = c - np.array([0, -5.0, c[2]]) if abs(c[0]) < 1 else np.array([np.sign(c[0]), 0, 0])
        if n.dot(out) < 0:
            n = -n
        centers.append(c)
        if scorch and st in ('blown', 'gone'):
            z.scorch_ring(b, n, extra=.3, h_off=.02)
    hp = z.ctx.hull_probe()
    if breach_at is not None:
        c0, n0, r0, k0 = breach_at
        h = hp.cast(np.asarray(c0) + np.asarray(n0) * 6, -np.asarray(n0, 'f8'))
        if h is not None:
            z.breach(hp, h[0], h[1], r0, k0, inward=0, length=(.6, 1.3), thick=.12)
    return z.finish(post=lambda o: char_faces(o, centers, 1.6, .45, z.rng))


def r_ballast(z):
    z.load()
    s = -1 if z.key.endswith('port') else 1
    hits = []
    hp = z.ctx.hull_probe()
    for zc, yc in ((-51.0, -.2), (28.0, .3)):
        h = hp.cast((s * 45.0, yc, zc), (-s, 0, 0))
        if h is None:
            continue
        hits.append((h[0], h[1]))
        z.breach(hp, h[0], h[1], 1.9, 7, inward=0, length=(.8, 1.7), thick=.15)

    def post(o):
        subdivide_z(o, -66, 66, .75)
        P = L.get_co(o)
        for c, n in hits:
            P = dent(P, c, n, 3.2, .5)
        L.set_co(o, P)
        char_faces(o, [c for c, _ in hits], 3.0, .8, z.rng)
    return z.finish(post=post)


def r_cooling(z):
    z.load()
    bones = z.bones_moving()
    rng = z.rng
    impacts = [np.array([6.0, 2.5, 24.0]), np.array([-6.0, 2.0, -17.0]), np.array([6.0, 3.0, -31.0])]
    f, plan = {}, {}
    for b in bones:
        q = z.rest_points(b)
        dmin = min(np.linalg.norm(q.mean(0) - c) for c in impacts) if q is not None else 99
        if dmin < 4.5 and rng.random() < .5:
            plan[b] = 'gone'
        elif dmin < 9:
            plan[b] = 'blown'; f[b] = (rng.uniform(.9, 1.5), aa_q(rng.normal(size=3), math.radians(rng.uniform(8, 22))))
        else:
            plan[b] = 'ajar'; f[b] = (rng.uniform(-.1, 1.1), aa_q(rng.normal(size=3), math.radians(rng.uniform(0, 4))))
    z.load(f)
    for pt in z.parts:
        for b, st in plan.items():
            sel = z.sel(pt, b)
            if not sel.any():
                continue
            if st == 'gone':
                z.drop_bone(pt, b)
            elif st == 'blown':
                o = pt['W'][z.ctx.rig.idx[b]][:3, 3]
                pt['P'] = bend_plate(pt['P'], sel, o, rng.choice([-1, 1]) * rng.uniform(.03, .08), rng)
        # twisted rail segments: smooth roll about the run axis near each impact
        P = pt['P']
        for c in impacts:
            w = np.exp(-((P[:, 2] - c[2]) / 5.0) ** 2) * (np.sign(P[:, 0]) == np.sign(c[0]))
            ang = math.radians(16) * w
            y0 = 1.8
            dx = P[:, 0] - np.sign(c[0]) * 6.0; dy = P[:, 1] - y0
            P[:, 0] = np.sign(c[0]) * 6.0 + dx * np.cos(ang) - dy * np.sin(ang) * np.sign(c[0])
            P[:, 1] = y0 + dx * np.sin(ang) * np.sign(c[0]) + dy * np.cos(ang)
        pt['P'] = P
    z.notes['fins'] = {s: sum(1 for v in plan.values() if v == s) for s in set(plan.values())}
    hp = z.ctx.hull_probe()
    for c in impacts:
        h = hp.cast((0, c[1], c[2]), (np.sign(c[0]), 0, 0))
        if h is not None:
            z.breach(hp, h[0], h[1], 1.5, 6, inward=0, length=(.6, 1.3), thick=.12, along=(0, 0, 1))
    return z.finish(post=lambda o: char_faces(o, impacts, 5.0, .7, z.rng))


def r_autoloader(z):
    rng = z.rng
    z.load()
    bones = z.bones_moving()
    f = {b: (rng.uniform(-.3, 1.3), aa_q(rng.normal(size=3), math.radians(rng.uniform(3, 14)))) for b in bones}
    z.load(f)
    c = np.array([0.0, -2.0, -33.75])
    for pt in z.parts:
        P = dent(pt['P'], c + [0, 1.0, 0], (0, 1, 0), 5.5, 1.1)
        # lateral bulge of the magazine walls
        w = np.clip(1 - ((P[:, 2] - c[2]) / 7.5) ** 2, 0, 1) * np.clip((P[:, 1] + 10.9) / 9, 0, 1)
        P[:, 0] += np.sign(P[:, 0]) * .35 * w ** 2
        pt['P'] = P
    hp = z.ctx.hull_probe()
    petals(z.B, c, (0, 1, 0), 3.0, 7, rng, length=(.8, 1.5), curl=(45, 85), thick=.14, outer='M_K99B_Armor_Heavy',
           probe=hp)
    surface_patch(z.B, None, c + [0, .05, 0], (0, 1, 0), 2.6, SOOT, rng, rings=3, seg=20, off=0, thick=.04)
    for i in range(9):
        a = rng.uniform(0, 2 * np.pi); rr = rng.uniform(2.2, 4.6)
        p = c + np.array([math.cos(a) * rr * .9, .2, math.sin(a) * rr * 1.6])
        p[0] = np.clip(p[0], -4.9, 4.9)
        casing(z.B, p, (math.cos(a + 1.3), rng.uniform(-.1, .1), math.sin(a + 1.3)),
               mat='M_K99B_Busbar_Copper' if i % 3 else 'M_K99B_Ochre')
    return z.finish(post=lambda o: char_faces(o, [c, c - [0, 3, 0]], 6.0, .75, rng, facing=None))


def r_sail(z):
    rng = z.rng
    z.load()
    bones = z.bones_moving()
    f = {b: (rng.uniform(0, .35), aa_q(rng.normal(size=3), math.radians(rng.uniform(4, 16)))) for b in bones}
    z.load(f)
    imp = [(np.array([16.3, 3.0, 47.0]), np.array([1.0, 0, 0]), 2.6, .8), (np.array([12.6, 5.8, 54.5]), np.array([0, 1.0, 0]), 3.0, .65)]
    for pt in z.parts:
        P = pt['P']
        for c, n, R, d in imp:
            P = dent(P, c, n, R, d)
        pt['P'] = P
    tri = []
    for pt in z.parts:
        tri.append((pt['P'], pt['T'][pt['mask']]))
    pr = Probe(np.concatenate([t[0] for t in tri]), np.concatenate([t[1] + sum(len(x[0]) for x in tri[:k]) for k, t in enumerate(tri)]))
    for c, n, R, d in imp[:1]:
        h = pr.cast(c + n * 3, -n)
        if h is not None:
            z.breach(pr, h[0], h[1], 1.05, 6, inward=.3, length=(.5, 1.1), thick=.1, along=(0, 1, 0))
    return z.finish(post=lambda o: char_faces(o, [c for c, *_ in imp], 2.8, .7, rng))


def r_aesa(z):
    rng = z.rng
    z.load()
    imp = []
    for k, pt in enumerate(z.parts):
        bs = sorted(set(pt['bone'][np.unique(pt['T'][pt['mask']])].tolist()))
        sc = np.array([12.75, 0.8, 45.5])
        for b in bs:
            sel = z.sel(pt, b)
            Q = pt['P'][sel]
            c, Vt = plate_axes(Q)
            n = Vt[2] * (1 if Vt[2].dot(c - sc) > 0 else -1)
            hor = np.cross(n, [0, 1, 0]); hor /= np.linalg.norm(hor)
            bottom = c.copy(); bottom[1] = Q[:, 1].min()
            ang = math.radians(rng.uniform(5, 13))
            pt['P'] = rigid(pt['P'], sel, bottom, hor, ang * (1 if np.cross(hor, [0, 1, 0]).dot(n) > 0 else -1))
            ext = np.abs((Q - c) @ Vt[0]).max()
            if rng.random() < .75:
                ic = c + Vt[0] * rng.uniform(-.5, .5) * ext + np.array([0, rng.uniform(-.2, .4), 0])
                imp.append((ic, n))
        for ic, n in imp:
            pt['P'] = dent(pt['P'], ic, n, 1.7, .32)
    T = [pt['T'][pt['mask']] for pt in z.parts]
    pr = Probe(z.parts[0]['P'], T[0]) if len(z.parts) == 1 else None
    for ic, n in imp:
        h = pr.cast(ic + n * 2, -n) if pr else None
        c0 = h[0] if h is not None else ic
        surface_patch(z.B, pr, c0, n, .85, SOOT, rng, rings=3, seg=16, off=.04, thick=.035)
        up = np.array([0, 1.0, 0]); hor = np.cross(n, up); hor /= np.linalg.norm(hor)
        for t in range(4):
            u = rot(n, rng.uniform(-.9, .9)) @ hor
            v = rot(hor, rng.uniform(.3, 1.1)) @ up
            p = c0 + n * rng.uniform(.12, .35) + hor * rng.uniform(-.8, .8) - up * rng.uniform(.3, 1.0)
            slab(z.B, p, u, v, rng.uniform(.36, .55), rng.uniform(.36, .55), .07, 'M_K99B_Radar_AESA')
    z.notes['impacts'] = len(imp)
    return z.finish(post=lambda o: char_faces(o, [c for c, _ in imp], 1.2, .8, rng))


def r_fcr(z):
    rng = z.rng
    z.load()
    for pt in z.parts:
        P = pt['P']
        hinge = np.array([12.6, 2.6, 42.6])
        top = P[:, 1] > hinge[1]
        P = rigid(P, top, hinge, (0, 0, 1), math.radians(27))
        P = rigid(P, top, hinge, (0, 1, 0), math.radians(14))
        # smooth bend of the pedestal just under the hinge
        w = smooth01((P[:, 1] - (hinge[1] - 1.6)) / 1.6) * (~top)
        P[:, 0] -= .32 * w ** 2
        pt['P'] = P
        pt['mat'] = np.where(pt['mat'] == 'M_K99B_FCR_LockGlow', SOOT, pt['mat'])
    hc = np.array([12.6, 2.6, 42.6])
    surface_patch(z.B, None, hc + [0, .05, 0], (0, 1, 0), .6, SOOT, rng, rings=2, seg=14, off=0, thick=.04)
    return z.finish(post=lambda o: char_faces(o, [hc, hc + [-1.2, 1.5, 0]], 1.8, .6, rng))


def r_catapult(z):
    rng = z.rng
    s = -1 if z.key.endswith('L') else 1
    z.load()
    bones = z.bones_moving()
    plan = z.hatch_plan(bones, dict(blown=.35, ajar=.35, sunk=.1, intact=.2))
    fac = z.factors_for(plan)
    for b in list(fac):
        if 'CatapultDoor' in b or 'JBD' in b:       # 30 m bay doors jam part-open, twisted and buckled
            fac[b] = (rng.uniform(.25, .55), aa_q((0, 0, 1), math.radians(rng.uniform(3, 6) * s)))
    z.load(fac)
    z.apply_hatches(plan)
    cx, cy = s * 7.2, 4.4
    for pt in z.parts:
        P = pt['P']
        u = np.clip((P[:, 2] - 72) / 18, 0, 1)
        tw = math.radians(15) * np.sin(np.pi * u) ** 2 * s
        dx, dy = P[:, 0] - cx, P[:, 1] - cy
        P[:, 0] = cx + dx * np.cos(tw) - dy * np.sin(tw)
        P[:, 1] = cy + dx * np.sin(tw) + dy * np.cos(tw)
        ub = np.clip((P[:, 2] - 75) / 12, 0, 1)
        P[:, 1] += .75 * np.sin(np.pi * ub) ** 2
        P[:, 0] += s * .25 * np.sin(np.pi * ub) ** 2 * np.clip((P[:, 1] - 2) / 4, 0, 1)
        pt['P'] = P
    c = np.array([s * 7.2, 5.8, 81.0])
    T = [(pt['P'], pt['T'][pt['mask']]) for pt in z.parts]
    pr = Probe(T[0][0], T[0][1])
    h = pr.cast(c + [0, 6, 0], (0, -1, 0))
    if h is not None:
        z.breach(pr, h[0], h[1], 1.6, 7, inward=.35, length=(.7, 1.5), thick=.13, frames=True)
    return z.finish(post=lambda o: char_faces(o, [c, c + [0, 0, 6], c - [0, 0, 7]], 3.2, .7, rng))


def r_bow(z):
    rng = z.rng
    z.load()
    bones = z.bones_moving()
    f = {b: (rng.uniform(-.2, 1.25), aa_q(rng.normal(size=3), math.radians(rng.uniform(2, 9)))) for b in bones}
    z.load(f)
    hp0 = z.ctx.hull_probe()
    for pt in z.parts:
        P = pt['P']
        for sd, droop in ((-1, 16.0), (1, 6.0)):
            h = hp0.cast((sd * 40.0, -.4, 102.0), (-sd, 0, 0))
            root = h[0][0] if h is not None else sd * 9.5
            sel = (P[:, 0] * sd) > abs(root) - .2
            ang = math.radians(droop) * sd * -1
            P = rigid(P, sel, np.array([root, -.4, 102.0]), (0, 0, 1), -ang)
            # tip curl
            k = np.clip((P[:, 0] * sd - abs(root) - 2.0) / 2.5, 0, 1) * sel
            P[:, 1] += (.55 if sd > 0 else -.35) * k ** 2
            P[:, 2] -= .25 * k ** 2
        pt['P'] = P
    for sd in (-1, 1):
        z.side_breach('bow', sd, -3.0, 94.0, r=2.2, count=8)
    hp = z.ctx.hull_probe('bow')
    h = hp.cast((0.0, 30.0, 94.0), (0, -1, 0))
    if h is not None and h[0][1] < 4.5:
        z.breach(hp, h[0], h[1], 2.0, 7, inward=.4, along=(0, 0, 1))
    return z.finish(post=lambda o: char_faces(o, [np.array([-12.0, -.8, 102.0])], 3.0, .6, rng))


def r_spine(z):
    rng = z.rng
    hp = z.ctx.hull_probe('spine')
    pts = []
    for sd in (-1, 1):
        p = z.side_breach('spine', sd, -3.0, -12.0, r=2.4, count=9)
        if p is not None:
            pts.append(p)
    # deck edge blast beside the trench (deck not dented in-game: outward petals only)
    h = z.ctx.hull_probe().cast((9.0, 30.0, -9.5), (0, -1, 0))
    if h is not None:
        z.breach(z.ctx.hull_probe(), h[0], h[1], 1.6, 7, inward=0, length=(.7, 1.5), thick=.14)
    z.notes['breaches'] = len(pts) + (h is not None)
    ob = z.B.to_object('spine', z.ctx.lib)
    L.finish(ob, merge=1e-6)
    return ob


def r_stern(z):
    rng = z.rng
    z.load()
    bones = z.bones_moving()
    f = {}
    for b in bones:
        if 'Rotor' in b:
            continue
        f[b] = (rng.uniform(-.25, 1.2), aa_q(rng.normal(size=3), math.radians(rng.uniform(1, 6))))
    z.load(f)
    from wreck58 import bend_blades
    for pt in z.parts:
        pt['P'] = bend_blades(pt['P'], pt['bone'], z.ctx.S)
        c = z.ctx.pivot('DEF_Rotor_L')
    T = [(pt['P'], pt['T'][pt['mask']]) for pt in z.parts]
    pr = Probe(T[0][0], T[0][1])
    cL = z.ctx.pivot('DEF_Rotor_L')
    h = pr.cast(cL + np.array([-9.0, 5.0, 1.5]), -np.array([-9.0, 5.0, 0.0]))
    dents = []
    if h is not None:
        dents.append((h[0], h[1]))
        for pt in z.parts:
            pt['P'] = dent(pt['P'], h[0], h[1], 2.2, .5)
    for sd in (-1, 1):
        z.side_breach('twin_stern', sd, -3.0, -91.0, r=2.0, count=7)
    return z.finish(post=lambda o: char_faces(o, [d[0] for d in dents], 2.2, .7, rng))


def r_tow(z):
    rng = z.rng
    out = r_doors_build(z, dict(blown=.5, ajar=.5))
    return out


def r_doors_build(z, weights):
    z.load()
    bones = z.bones_moving()
    plan = z.hatch_plan(bones, weights)
    z.load(z.factors_for(plan))
    z.apply_hatches(plan)
    P = np.concatenate([pt['P'][np.unique(pt['T'][pt['mask']])] for pt in z.parts])
    tail = P[np.argmin(P[:, 2])]
    # parted tow cable trailing aft and drooping (frayed end flares, no spikes)
    path = [tail + np.array([0, -.2 * k - .05 * k * k, -1.4 * k]) for k in range(9)]
    z.B.tube(path, [.09] * 8 + [.14], 'M_UT58_Cable', sides=10)
    return z.finish(post=lambda o: char_faces(o, [tail + [0, 0, 6]], 4.0, .5, z.rng))


RECIPES = {
    'tactical_vls': r_vls, 'port_fore_sam': r_vls, 'flank_sam_port': r_vls, 'flank_sam_stbd': r_vls, 'aft_sam': r_vls,
    'pd_grid': r_pd,
    'torp_bow': lambda z: r_doors(z, breach_at=((-6.5, -6.2, 107.8), (-.3, 0, 1), 1.0, 6)),
    'torp_waist': lambda z: r_doors(z),
    'cm_port': lambda z: r_doors(z, breach_at=((-21.0, -4.6, -73.0), (-1, 0, 0), 1.2, 6)),
    'cm_stbd': lambda z: r_doors(z, breach_at=((21.0, -4.6, -75.5), (1, 0, 0), 1.2, 6)),
    'tow_array': r_tow,
    'ballast_port': r_ballast, 'ballast_stbd': r_ballast,
    'railgun_cooling': r_cooling, 'WP_Autoloader': r_autoloader,
    'sail': r_sail, 'sail_aesa': r_aesa, 'sail_fcr': r_fcr,
    'drone_catapult_L': r_catapult, 'drone_catapult_R': r_catapult,
    'bow': r_bow, 'spine': r_spine, 'twin_stern': r_stern,
}


def build(keys=None):
    L.reset()
    ctx = Ctx()
    objs, notes = [], {}
    for k in (keys or ZONES):
        z = Zone(ctx, k)
        ob = RECIPES[k](z)
        rp = L.qa(ob)
        if not rp['pass']:
            L.repair(ob, rounds=3)
            rp2 = L.qa(ob)
            z.notes['repaired_from'] = dict(nm=rp['nonmanifold_edges'], boundary=rp['boundary_edges'], inverted=rp['inverted_islands'])
        objs.append(ob)
        notes[k] = z.notes
        print('ZONE', k, L.qa(ob)['tris'], L.qa(ob)['pass'], z.notes, flush=True)
    return objs, ctx, notes


if __name__ == '__main__':
    import json
    args = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    keys = [a for a in args if not a.startswith('-')] or None
    objs, ctx, notes = build(keys)
    out = Path(__file__).resolve().parent / 'out'
    out.mkdir(exist_ok=True)
    qa = {o.name: L.qa(o) for o in objs}
    if keys is None:
        path = out / 'K99B_BattleDamage_v058.glb'
        rep, size = L.write_glb(path, objs, ctx.lib, extras=dict(source='K99B_Rev15_Undertow.glb bind pose', zones=len(objs)))
        aud = L.audit_glb(path)
        res = dict(qa=qa, notes=notes, write=rep, audit=aud, bytes=size)
        (Path(__file__).resolve().parent / 'qa_zones_v058.json').write_text(json.dumps(res, indent=1, default=str))
        print('WROTE', path, size)
    else:
        print(json.dumps({k: {kk: v[kk] for kk in ('tris', 'pass', 'nonmanifold_edges', 'boundary_edges', 'inverted_islands', 'materials')} for k, v in qa.items()}, indent=0, default=str))
    if '--blend' in args:
        bpy.ops.file.pack_all()
        (out.parent / '_work').mkdir(exist_ok=True)
        bpy.ops.wm.save_as_mainfile(filepath=str(out.parent / '_work' / ('zones_v058.blend' if keys is None else 'zones_dbg.blend')))
