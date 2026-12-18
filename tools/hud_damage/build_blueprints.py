"""Undertow 0.0.58 Track A1 - StatusDisplay damage blueprints for UT_Skua / UT_Angler.

Run:
  "C:/Program Files/Blender Foundation/Blender 5.2/blender.exe" -b --factory-startup ^
      --python-exit-code 1 --python art/hud_damage/tools/build_blueprints.py

Geometry is the shipped runtime mesh (dist/Undertow/models/<name>.utrefit, LOD0),
projected top-down (Unity +Z nose -> image up, +X starboard -> image right).
Silhouettes and part joints come from a height-buffered id map, surface detail
from the mesh's own crease/material seams, and the structural layer (spars, ribs,
frames, bays, hidden gear wells, pylons) from the aircraft design sheets
(art/<name>/design.json, mapped with that sheet's `origin`).
Everything is drawn at 2048^2 and box-filtered to 512^2.
"""
import sys, json, time
from pathlib import Path
sys.path.insert(0, str(Path(__file__).parent))
from bp_core import *          # noqa
from bp_edges import feature_edges, visible_segments

OUT = ROOT / 'art' / 'hud_damage'
R_PRI, R_SEC, R_HID = 4.0, 3.0, 2.5          # stroke radii @2048 (=> ~2.2 / 1.7 / 1.4 px @512)
A_SEC, A_HID = .9, .62
FILL = .26
DASH = (13, 9)


class Sheet:
    def __init__(self, name, parts, drawn, transparent, frame):
        self.name = name
        self.P = parts
        self.fr = frame
        self.pri, self.sec, self.hid, self.feat = Ink(), Ink(), Ink(), Ink()
        self.ids = {}
        self.cover = {}
        self.zbuf = None
        cols = np.arange(RES) + .5
        self.X, _ = frame.m(cols, cols)
        _, self.Z = frame.m(cols, cols)
        self.Xg = np.broadcast_to(self.X[None, :], (RES, RES))
        self.Zg = np.broadcast_to(self.Z[:, None], (RES, RES))
        t = time.time()
        zb = idb = None
        for i, k in enumerate(drawn):
            self.ids[k] = i
            pts, tris, tm = parts[k]
            x, y = frame.px(pts[:, 0], pts[:, 2])
            xy = np.stack([x, y], -1)[tris]
            zb, idb = raster(xy, pts[:, 1][tris], np.full(len(tris), i, np.int32), zb, idb)
        self.zbuf, self.idbuf = zb, idb
        # transparent layer (rotor): own id map, drawn on top without occluding
        self.tz = self.tid = None
        for j, k in enumerate(transparent):
            self.ids[k] = 1000 + j
            pts, tris, tm = parts[k]
            x, y = frame.px(pts[:, 0], pts[:, 2])
            xy = np.stack([x, y], -1)[tris]
            self.tz, self.tid = raster(xy, pts[:, 1][tris], np.full(len(tris), 1000 + j, np.int32), self.tz, self.tid)
        print(name, 'raster', round(time.time() - t, 1), flush=True)
        self.pri.add_mask(id_edges(self.idbuf))
        if transparent:
            self.pri.add_mask(id_edges(self.tid))

    # ---------------------------------------------------------- masks
    def cov(self, k):
        if k not in self.cover:
            pts, tris, tm = self.P[k]
            self.cover[k] = cover_of(self.fr, pts, tris)
        return self.cover[k]

    def vis(self, *names, erode_px=4):
        m = np.isin(self.idbuf, [self.ids[n] for n in names])
        return erode(m, erode_px) if erode_px else m

    def tvis(self, *names, erode_px=3):
        m = np.isin(self.tid, [self.ids[n] for n in names])
        return erode(m, erode_px) if erode_px else m

    def px(self, x, z):
        return self.fr.px(x, z)

    def P2(self, pts):
        return [self.px(x, z) for x, z in pts]

    # ---------------------------------------------------------- mesh detail
    def features(self, names, crease=35, ignore=('Mark', 'Badge', 'Accent', 'NavRed', 'NavGreen', 'Light'),
                 seam_ignore=(), zb=None, min_len=3.0):
        zb = self.zbuf if zb is None else zb
        for k in names:
            pts, tris, tm = self.P[k]
            E = feature_edges(pts, tris, tm, crease, mats_ignore=ignore, seam_pairs_ignore=seam_ignore)
            for s in visible_segments(self.fr, E, zb, min_len=min_len):
                self.feat.poly(s)

    # ---------------------------------------------------------- vector helpers (metres)
    def line(self, ink, a, b, clip=None, dash=None):
        ink.seg(self.px(*a), self.px(*b), clip=clip, dash=dash)

    def polyl(self, ink, pts, closed=False, clip=None, dash=None):
        ink.poly([self.px(x, z) for x, z in pts], closed=closed, clip=clip, dash=dash)

    def rect(self, ink, x0, x1, z0, z1, clip=None, dash=None):
        self.polyl(ink, [(x0, z0), (x1, z0), (x1, z1), (x0, z1)], True, clip, dash)

    def ellipse(self, ink, cx, cz, rx, rz, clip=None, dash=None, n=96):
        t = np.linspace(0, 2 * np.pi, n + 1)
        self.polyl(ink, list(zip(cx + rx * np.cos(t), cz + rz * np.sin(t))), clip=clip, dash=dash)

    def capsule(self, ink, x, z0, z1, w, clip=None, dash=None):
        """Slim pylon / probe plan form with pointed ends, along z."""
        h = w / 2
        self.polyl(ink, [(x, z0), (x - h, z0 - w), (x - h, z1 + w), (x, z1), (x + h, z1 + w), (x + h, z0 - w)],
                   True, clip, dash)

    def extent_at_z(self, mask, z):
        """Image-row extents (metres x) of a mask at station z."""
        r = int(np.clip(self.px(0, z)[1], 0, RES - 1))
        cols = np.nonzero(mask[r])[0]
        if not len(cols):
            return None
        return self.X[cols[0]], self.X[cols[-1]]

    def frames(self, ink, mask, z_list, clip, inset=0.0):
        for z in z_list:
            e = self.extent_at_z(mask, z)
            if e:
                self.line(ink, (e[0] + inset, z), (e[1] - inset, z), clip=clip)

    # ---------------------------------------------------------- compose
    def declutter(self, win=14, limit=.2):
        """Drop mesh-feature ink where small facets pile up into solid blobs."""
        f = self.feat.m.astype(np.float32)
        c = np.cumsum(np.cumsum(np.pad(f, ((1, 0), (1, 0))), 0), 1)
        h = win // 2
        y = np.clip(np.arange(RES)[:, None] + np.array([-h, h])[None], 0, RES)
        x = y
        D = (c[y[:, 1][:, None], x[:, 1][None]] - c[y[:, 0][:, None], x[:, 1][None]]
             - c[y[:, 1][:, None], x[:, 0][None]] + c[y[:, 0][:, None], x[:, 0][None]]) / (win * win)
        dense = D > limit
        self.dropped = int((self.feat.m & dense).sum())
        self.sec.add_mask(self.feat.m & ~dense)

    def layers(self):
        self.declutter()
        P = self.pri.stroke(R_PRI)
        S = self.sec.stroke(R_SEC)
        H = self.hid.stroke(R_HID)
        return P, S, H

    def build(self, regions, extra_region_ink=None):
        P, S, H = self.layers()
        a = np.maximum(np.maximum(down(P), A_SEC * down(S)), A_HID * down(H))
        out = {'base': a}
        stats = {}
        for key, reg in regions.items():
            near = dilate(reg, 6)
            edge = dilate(boundary(reg), R_PRI)
            lp = down((P & near) | edge)
            ls = down(S & near)
            lh = down(H & near)
            if extra_region_ink and key in extra_region_ink:
                lp = np.maximum(lp, down(extra_region_ink[key]))
            lines = np.maximum(np.maximum(lp, A_SEC * ls), A_HID * lh)
            fill = FILL * down(reg)
            out[key] = 1 - (1 - lines) * (1 - fill)
            stats[key] = float(down(reg).sum())
        return out, stats


# ======================================================================= Skua
def skua():
    P = load('Skua')
    design = json.loads((ROOT / 'art/skua/design.json').read_text('utf-8-sig'))
    S0 = design['origin'][0]            # unity z = S0 - s

    def Zs(s):
        return S0 - s
    drawn = [k for k in P if not k.startswith(('Interior', 'Badge', 'Gear', 'CrewDoor', 'BayDoor', 'Turret', 'Radome'))]
    allp = np.concatenate([P[k][0][P[k][1].ravel()] for k in drawn])
    lo, hi = allp.min(0), allp.max(0)
    fr = Frame(lo[0], hi[0], lo[2], hi[2], safe=SAFE - 6)
    sh = Sheet('Skua', P, drawn, [], fr)

    # ---- surface detail from the mesh
    body = [k for k in drawn if not k.startswith(('Engine',))]
    sh.features(body)
    sh.features(['Engine_L', 'Engine_R'], ignore=('Dark', 'Metal', 'Radome', 'Mark', 'Accent', 'Badge'), crease=50)

    sec, hid, pri = sh.sec, sh.hid, sh.pri
    fus = sh.vis('Fuselage')
    fus_full = sh.cov('Fuselage')
    for side in (-1, 1):
        sd = 'L' if side < 0 else 'R'
        wing = sh.vis('Wing_' + sd)
        flap = sh.vis('Wing_Flap_' + sd)
        ail = sh.vis('Wing_Aileron_' + sd)
        w = next(p for p in design['parts'] if p['name'] == 'Wing')
        (rs, rx, _), rc = w['root']['le'], w['root']['chord']
        (ts, tx, _), tc = w['tip']['le'], w['tip']['chord']

        def chord_pt(x, f):
            t = (x - rx) / (tx - rx)
            s = rs + (ts - rs) * t + f * (rc + (tc - rc) * t)
            return (side * x, Zs(s))
        # main box: front / rear spars, auxiliary LE spar, ribs, access panels
        for f, ink in ((.16, pri), (.62, pri), (.07, sec)):
            sh.line(ink, chord_pt(1.6, f), chord_pt(12.45, f), clip=wing)
        for i, x in enumerate(np.arange(2.0, 12.4, .85)):
            sh.line(sec, chord_pt(x, .07), chord_pt(x, .62), clip=wing)
        # fuel tank / access panel outlines between ribs
        for x0 in np.arange(2.45, 11.6, 1.7):
            a, b, c, d = chord_pt(x0 + .15, .24), chord_pt(x0 + .7, .24), chord_pt(x0 + .7, .48), chord_pt(x0 + .15, .48)
            sh.polyl(sec, [a, b, c, d], True, clip=wing)
        # flap & aileron structure (hinge spar, ribs, actuator stations)
        span = tx - rx
        for surf, mask, step in (('Flap', flap, .9), ('Aileron', ail, .62)):
            sdef = next(s for s in w['surfaces'] if s['name'] == surf)
            xa, xb = rx + sdef['from'] * span, rx + sdef['to'] * span
            f0 = 1 - sdef['chord']
            sh.line(sec, chord_pt(xa, f0 + .06), chord_pt(xb, f0 + .06), clip=mask)
            for x in np.arange(xa + step / 2, xb, step):
                sh.line(sec, chord_pt(x, f0 + .06), chord_pt(x, 1.0), clip=mask)
            # hinge line on the wing ahead of the moving surface
            sh.line(sec, chord_pt(xa, f0 - .035), chord_pt(xb, f0 - .035), clip=wing, dash=DASH)
        # pylons (under wing, hidden)
        for pn in ('InnerPylon', 'OuterPylon'):
            pp = next(p for p in design['parts'] if p['name'] == pn)['points']
            ss = [q[0] for q in pp]; xx = [q[1] for q in pp]
            x = side * np.mean(xx)
            sh.capsule(hid, x, Zs(min(ss)), Zs(max(ss)), max(xx) - min(xx) + .08, dash=DASH)
        # engine nacelle
        nac = next(p for p in design['parts'] if p['name'] == 'Nacelle')
        nx = side * nac['sections'][0]['x']
        eng = sh.vis('Engine_' + sd, erode_px=3)
        eng_full = sh.cov('Engine_' + sd)
        s_in = nac['sections'][0]['s']
        sh.frames(pri, eng_full, [Zs(s_in + .16)], clip=eng)                          # intake lip
        sh.frames(hid, eng_full, [Zs(c['centre'][0]) for c in nac['cut']], clip=eng)  # fan faces
        sh.frames(sec, eng_full, [Zs(s) for s in (7.1, 7.75, 8.4, 9.05, 9.7, 10.3)], clip=eng)
        noz = next(p for p in design['parts'] if p['name'] == 'Nozzle')
        sh.frames(pri, eng_full, [Zs(noz['centre'][0] - .05)], clip=eng)
        # nacelle centre / cowl split and fan disc (hidden)
        sh.line(sec, (nx, Zs(s_in + .3)), (nx, Zs(10.6)), clip=eng, dash=DASH)
        r = nac['cut'][0]['radius']
        sh.ellipse(hid, nx, Zs(nac['cut'][1]['centre'][0]), r * .92, .12, dash=(8, 6))
        # main gear wells (hidden)
        gw = next(w_ for w_ in design['wells'] if w_['name'] == 'GearWell_Main')
        sh.rect(hid, side * gw['x'][0], side * gw['x'][1], Zs(gw['s'][0]), Zs(gw['s'][1]), dash=DASH)
        # tailplane box
        tp = next(p for p in design['parts'] if p['name'] == 'Tailplane')
        (rs2, rx2, _), rc2 = tp['root']['le'], tp['root']['chord']
        (ts2, tx2, _), tc2 = tp['tip']['le'], tp['tip']['chord']

        def tp_pt(x, f):
            t = (x - rx2) / (tx2 - rx2)
            return (side * x, Zs(rs2 + (ts2 - rs2) * t + f * (rc2 + (tc2 - rc2) * t)))
        tpm = sh.vis('Tailplane_' + sd)
        for f in (.18, .58):
            sh.line(pri if f < .3 else sec, tp_pt(.3, f), tp_pt(4.2, f), clip=tpm)
        for x in np.arange(.75, 4.2, .6):
            sh.line(sec, tp_pt(x, .18), tp_pt(x, .64), clip=tpm)
        elv = sh.vis('Tailplane_Elevator_' + sd)
        for x in np.arange(.9, 4.1, .8):
            sh.line(sec, tp_pt(x, .72), tp_pt(x, 1), clip=elv)
    # ---- fuselage structure
    fz = [Zs(s) for s in np.arange(4.6, 20.6, 1.0)]
    sh.frames(sec, fus_full, fz, clip=sh.vis('Fuselage', erode_px=6), inset=.05)
    sh.frames(pri, fus_full, [Zs(.95), Zs(4.1)], clip=sh.vis('Fuselage', erode_px=5))   # radome joint, cockpit bulkhead
    for xs in (-.42, .42):  # dorsal longerons
        sh.line(sec, (xs, Zs(4.4)), (xs, Zs(16.2)), clip=sh.vis('Fuselage', erode_px=6), dash=(22, 8))
    # nose radar antenna (hidden) & radome
    sh.ellipse(hid, 0, Zs(.62), .44, .1, dash=(7, 5))
    sh.line(hid, (0, Zs(.2)), (0, Zs(.95)), dash=(7, 5))
    rad = P['Radome'][0]
    sh.ellipse(hid, 0, (rad[:, 2].min() + rad[:, 2].max()) / 2, rad[:, 0].max(), (rad[:, 2].max() - rad[:, 2].min()) / 2, dash=DASH)
    sh.ellipse(hid, 0, (rad[:, 2].min() + rad[:, 2].max()) / 2, rad[:, 0].max() * .62, .16, dash=(7, 5))
    tur = P['Turret'][0]
    sh.ellipse(hid, 0, tur[:, 2].mean(), tur[:, 0].max(), tur[:, 0].max(), dash=(7, 5))
    # weapon bay doors (hidden), door split and hinge ribs
    bay = next(w_ for w_ in design['wells'] if w_['name'] == 'WeaponBay')
    z0, z1 = Zs(bay['s'][0]), Zs(bay['s'][1])
    sh.rect(hid, bay['x'][0], bay['x'][1], z0, z1, dash=DASH)
    sh.line(hid, (0, z0), (0, z1), dash=DASH)
    for s in np.linspace(bay['s'][0], bay['s'][1], 5)[1:-1]:
        sh.line(hid, (bay['x'][0], Zs(s)), (bay['x'][1], Zs(s)), dash=(7, 6))
    # nose gear well (hidden)
    gw = next(w_ for w_ in design['wells'] if w_['name'] == 'GearWell_Nose')
    sh.rect(hid, gw['x'][0], gw['x'][1], Zs(gw['s'][0]), Zs(gw['s'][1]), dash=DASH)
    # sonobuoy launchers: belly ports + internal rack (from the cabin mesh)
    bp = next(p for p in design['parts'] if p['name'] == 'BuoyPort')
    for i in range(bp['nx']):
        x = (i - (bp['nx'] - 1) / 2) * bp['pitch']
        sh.ellipse(hid, x, Zs(bp['s']), bp['radius'], bp['radius'], dash=(7, 5), n=48)
    # internal sonobuoy rack (IntBuoy tubes of the cabin mesh): 2 x (6 x 4) launch tubes
    ipts, itri, itm = P['Interior']
    bv = ipts[np.unique(itri[itm == 'IntBuoy'])]
    for sg in (-1, 1):
        v = bv[bv[:, 0] * sg > 0]
        xa, xb = np.abs(v[:, 0]).min(), np.abs(v[:, 0]).max()
        za, zb = v[:, 2].min(), v[:, 2].max()
        sh.rect(hid, sg * (xa - .03), sg * (xb + .03), za - .03, zb + .03, dash=(7, 5))
        nx, nz = 6, 4
        for i in range(nx):
            for j in range(nz):
                x = xa + (xb - xa) * (i + .5) / nx
                z = za + (zb - za) * (j + .5) / nz
                hid.pts(*[np.array([c]) for c in sh.px(sg * x, z)])
    # MAD boom stations and probe tip
    mb = next(p for p in design['parts'] if p['name'] == 'MadBoom')
    mad = sh.vis('MadBoom', erode_px=2)
    sh.frames(sec, sh.cov('MadBoom'), [Zs(q['s']) for q in mb['sections'][1:3]] + [Zs(23.1)], clip=mad)
    sh.line(sec, (0, Zs(21.5)), (0, Zs(24.45)), clip=mad, dash=(10, 6))
    # crew door (on the port wall, edge-on from above)
    cd = P['CrewDoor'][0]
    sh.line(hid, (cd[:, 0].min() + .02, cd[:, 2].min()), (cd[:, 0].min() + .02, cd[:, 2].max()), dash=(7, 5))

    # ---- regions
    X, Z = sh.Xg, sh.Zg
    C = sh.cov
    eng = {s: C('Engine_' + s) | C('EngineFan_' + s) for s in 'LR'}
    tail = C('Fin') | C('Fin_RudderLower') | C('Fin_RudderUpper')
    for s in 'LR':
        tail |= C('Tailplane_' + s) | C('Tailplane_Elevator_' + s)
    fusm = (fus_full | C('MadBoom')) & ~tail
    zf_nose, zf_c, zf_r = Zs(4.1), Zs(7.6), Zs(15.6)   # cockpit bulkhead / wing-box front frame / aft pressure frame
    reg = {
        'nose': fusm & (Z >= zf_nose),
        'fuselage_F': fusm & (Z < zf_nose) & (Z >= zf_c),
        'fuselage_C': fusm & (Z < zf_c) & (Z >= zf_r),
        'fuselage_R': fusm & (Z < zf_r),
        'tail': tail,
    }
    split = 7.8
    for s, sg in (('L', -1), ('R', 1)):
        wing = (C('Wing_' + s) | C('Wing_Flap_' + s) | C('Wing_Aileron_' + s)) & ~fus_full & ~eng[s]
        reg['wing_in_' + s] = wing & (np.abs(X) < split)
        reg['wing_out_' + s] = wing & (np.abs(X) >= split)
        reg['engine_' + s] = eng[s]
    for s, sg in (('L', -1), ('R', 1)):
        col = int(round(sh.px(sg * split, 0)[0]))
        rows = np.nonzero(reg['wing_in_' + s][:, col - sg * 2] | reg['wing_out_' + s][:, col + sg * 2])[0]
        if len(rows):
            pri.seg((col, rows[0]), (col, rows[-1]), clip=sh.vis('Wing_' + s, 'Wing_Flap_' + s, 'Wing_Aileron_' + s, erode_px=0))
    order = ['nose', 'fuselage_F', 'fuselage_C', 'fuselage_R', 'wing_in_L', 'wing_in_R', 'wing_out_L', 'wing_out_R',
             'engine_L', 'engine_R', 'tail']
    out, stats = sh.build({k: reg[k] for k in order})
    mapping = {
        'nose': 'Fuselage (z >= %.2f: radome nose + flight deck + windscreen) + Radome/Turret/nose gear well (hidden)' % zf_nose,
        'fuselage_F': 'Fuselage %.2f > z >= %.2f (forward cabin, crew door, under-floor radar)' % (zf_nose, zf_c),
        'fuselage_C': 'Fuselage %.2f > z >= %.2f (wing box, weapon bay, main gear pods, buoy rack)' % (zf_c, zf_r),
        'fuselage_R': 'Fuselage z < %.2f + MadBoom (aft fuselage, buoy ports, MAD boom)' % zf_r,
        'wing_in_L': 'Wing_L |x|<%.1f + Wing_Flap_L (outside fuselage & nacelle)' % split,
        'wing_in_R': 'Wing_R |x|<%.1f + Wing_Flap_R' % split,
        'wing_out_L': 'Wing_L |x|>=%.1f + Wing_Aileron_L + tip pod' % split,
        'wing_out_R': 'Wing_R |x|>=%.1f + Wing_Aileron_R + tip pod' % split,
        'engine_L': 'Engine_L + EngineFan_L', 'engine_R': 'Engine_R + EngineFan_R',
        'tail': 'Fin + Fin_Rudder* + Tailplane_* + Tailplane_Elevator_*',
    }
    return sh, out, stats, mapping


# ===================================================================== Angler
def angler():
    P = load('Angler')
    design = json.loads((ROOT / 'art/angler/design.json').read_text('utf-8-sig'))
    S0 = design['origin'][0]

    def Zs(s):
        return S0 - s
    blades = [k for k in P if k.startswith('MainRotor')]
    # Blueprint pose: the shipped mesh parks blade 1 straight down the tail boom.
    # Rotate the whole rotor about its shaft so one blade points at the nose
    # (symmetric 0/72/144/216/288 deg plan view) - nothing else is moved.
    rot0 = next(p for p in design['parts'] if p['name'] == 'MainRotor')
    hz0 = Zs(rot0['hub'][0])
    ang = [np.degrees(np.arctan2(P[k][0][:, 0].mean(), P[k][0][:, 2].mean() - hz0)) for k in blades if 'Blade' in k]
    ph = np.degrees(np.angle(np.mean(np.exp(1j * np.radians(np.array(ang) * 5))))) / 5
    dl = np.radians(-ph)
    for k in blades:
        pts, tris, tm = P[k]
        pts = pts.copy()
        x, z = pts[:, 0].copy(), pts[:, 2] - hz0
        pts[:, 0] = x * np.cos(dl) + z * np.sin(dl)
        pts[:, 2] = hz0 + z * np.cos(dl) - x * np.sin(dl)
        P[k] = (pts, tris, tm)
    print('rotor re-posed by %.1f deg' % -ph)
    drawn = [k for k in P if not k.startswith(('Interior', 'Badge', 'Gear', 'DipEye', 'DipProbe', 'DipHatch', 'Radome',
                                                'Turret', 'MainRotor'))]
    rot = next(p for p in design['parts'] if p['name'] == 'MainRotor')
    hub = (0.0, Zs(rot['hub'][0]))
    bl = np.concatenate([P[k][0] for k in blades if 'Blade' in k])
    R = np.hypot(bl[:, 0] - hub[0], bl[:, 2] - hub[1]).max()
    allp = np.concatenate([P[k][0][P[k][1].ravel()] for k in drawn])
    lo, hi = allp.min(0), allp.max(0)
    fr = Frame(min(lo[0], -R), max(hi[0], R), min(lo[2], hub[1] - R), max(hi[2], hub[1] + R), safe=SAFE - 6)
    sh = Sheet('Angler', P, drawn, blades, fr)
    sec, hid, pri = sh.sec, sh.hid, sh.pri

    sh.features([k for k in drawn if not k.startswith('Engine')])
    sh.features(['Engine_L', 'Engine_R'], ignore=('Dark', 'Metal', 'Radome', 'Mark', 'Accent', 'Badge'), crease=60)
    sh.features(blades, zb=sh.tz, crease=55)

    fus_full = sh.cov('Fuselage')
    fusv = sh.vis('Fuselage', erode_px=6)
    # fuselage frames, cockpit bulkhead, nose radar joint, transmission deck
    sh.frames(sec, fus_full, [Zs(s) for s in np.arange(3.9, 10.0, .8)], clip=fusv, inset=.04)
    sh.frames(pri, fus_full, [Zs(1.0), Zs(3.4)], clip=sh.vis('Fuselage', erode_px=5))
    for xs in (-.5, .5):
        sh.line(sec, (xs, Zs(3.6)), (xs, Zs(9.6)), clip=fusv, dash=(22, 8))
    # radome, FLIR turret, nose radar (hidden)
    rad = P['Radome'][0]
    rz = (rad[:, 2].min() + rad[:, 2].max()) / 2
    sh.ellipse(hid, 0, rz, rad[:, 0].max(), (rad[:, 2].max() - rad[:, 2].min()) / 2, dash=DASH)
    sh.ellipse(hid, 0, rz, rad[:, 0].max() * .6, .12, dash=(7, 5))
    tur = P['Turret'][0]
    sh.ellipse(hid, 0, tur[:, 2].mean(), tur[:, 0].max(), tur[:, 0].max(), dash=(7, 5))
    sh.ellipse(hid, 0, Zs(.45), .36, .08, dash=(7, 5))
    # dipping sonar well + hatch
    dw = next(w for w in design['wells'] if w['name'] == 'DipWell')
    zc = Zs(sum(dw['s']) / 2)
    sh.rect(hid, dw['x'][0], dw['x'][1], Zs(dw['s'][0]), Zs(dw['s'][1]), dash=(9, 6))
    sh.ellipse(hid, 0, zc, dw['tube']['radius'], dw['tube']['radius'], dash=(7, 5), n=48)
    sh.ellipse(hid, 0, zc, dw['tube']['iris'] * .6, dw['tube']['iris'] * .6, dash=(5, 4), n=32)
    # gear wells
    for w in design['wells']:
        if not w.get('gear'):
            continue
        for sg in ((-1, 1) if w.get('mirror') else (1,)):
            xa, xb = w['x']
            if w.get('mirror'):
                xa, xb = sg * xa, sg * xb
            sh.rect(hid, xa, xb, Zs(w['s'][0]), Zs(w['s'][1]), dash=DASH)
    # cabin door & rail (starboard wall)
    door = next(p for p in design['parts'] if p['name'] == 'CabinDoor')
    rail = next(p for p in design['parts'] if p['name'] == 'DoorRail')
    dxv = P['CabinDoor'][0][:, 0].max()
    sh.line(sec, (dxv - .07, Zs(door['s'][0])), (dxv - .07, Zs(door['s'][1])), clip=sh.vis('Fuselage', 'CabinDoor', erode_px=0))
    sh.line(hid, (dxv - .14, Zs(rail['s'][0])), (dxv - .14, Zs(rail['s'][1])), dash=(9, 6))
    for side in (-1, 1):
        sd = 'L' if side < 0 else 'R'
        # sponson frames + float cover split
        sp = sh.vis('Sponson_' + sd, erode_px=4)
        spf = sh.cov('Sponson_' + sd)
        sh.frames(sec, spf, [Zs(s) for s in (5.7, 6.35, 7.0, 7.6)], clip=sp)
        sh.line(sec, (side * 1.62, Zs(5.2)), (side * 1.62, Zs(8.3)), clip=sp, dash=(14, 7))
        # stub wing spar + pylon (hidden)
        sw = next(p for p in design['parts'] if p['name'] == 'StubWing')
        (rs, rx, _), rc = sw['root']['le'], sw['root']['chord']
        (ts, tx, _), tc = sw['tip']['le'], sw['tip']['chord']

        def sw_pt(x, f):
            t = (x - rx) / (tx - rx)
            return (side * x, Zs(rs + (ts - rs) * t + f * (rc + (tc - rc) * t)))
        swm = sh.vis('StubWing_' + sd, erode_px=3)
        for f in (.22, .66):
            sh.line(pri if f < .3 else sec, sw_pt(rx, f), sw_pt(tx, f), clip=swm)
        for x in np.linspace(rx + .2, tx - .12, 3):
            sh.line(sec, sw_pt(x, .22), sw_pt(x, .66), clip=swm)
        py = next(p for p in design['parts'] if p['name'] == 'Pylon')['points']
        ss = [q[0] for q in py]; xx = [q[1] for q in py]
        sh.capsule(hid, side * np.mean(xx), Zs(min(ss)), Zs(max(ss)), max(xx) - min(xx), dash=(7, 5))
        # engines: intake lip, cowl frames, firewall, exhaust
        en = next(p for p in design['parts'] if p['name'] == 'Engine')
        ev = sh.vis('Engine_' + sd, erode_px=3)
        ef = sh.cov('Engine_' + sd)
        s_in = en['sections'][0]['s']
        sh.frames(pri, ef, [Zs(s_in + .14)], clip=ev)
        sh.frames(hid, ef, [Zs(en['cut'][0]['centre'][0] + .2)], clip=ev)
        sh.frames(sec, ef, [Zs(s) for s in np.arange(5.0, 7.7, .55)], clip=ev)
        sh.line(sec, (side * .82, Zs(s_in + .3)), (side * .82, Zs(7.5)), clip=ev, dash=(16, 7))
        ex = next(p for p in design['parts'] if p['name'] == 'Exhaust')
        sh.ellipse(sec, side * ex['centre'][1], Zs(ex['centre'][0]), ex['radius'] * 1.1, ex['radius'] * .85, clip=ev, n=40)
        # stabilator spar & ribs
        st = next(p for p in design['parts'] if p['name'] == 'Stabilator')
        (rs, rx, _), rc = st['root']['le'], st['root']['chord']
        (ts, tx, _), tc = st['tip']['le'], st['tip']['chord']

        def st_pt(x, f):
            t = (x - rx) / (tx - rx)
            return (side * x, Zs(rs + (ts - rs) * t + f * (rc + (tc - rc) * t)))
        stm = sh.vis('Stabilator_' + sd, erode_px=3)
        sh.line(pri, st_pt(rx, .28), st_pt(tx, .28), clip=stm)
        sh.line(sec, st_pt(rx, .7), st_pt(tx, .7), clip=stm)
        for x in np.linspace(rx + .3, tx - .2, 4):
            sh.line(sec, st_pt(x, .28), st_pt(x, .95), clip=stm)
    # tail boom frames, fold hinge, fenestron shroud and fan
    tb = sh.vis('TailBoom', erode_px=4)
    tbf = sh.cov('TailBoom')
    sh.frames(sec, tbf, [Zs(s) for s in np.arange(10.3, 13.0, .5)], clip=tb)
    sh.frames(pri, tbf, [Zs(9.9)], clip=sh.vis('TailBoom', 'Fuselage', erode_px=3))   # fold joint
    tf = next(p for p in design['parts'] if p['name'] == 'TailFan')
    fz = Zs(tf['centre'][0]); fr_ = tf['radius']
    fin = next(p for p in design['parts'] if p['name'] == 'Fin')
    hw = fin['thickness'] / 2 + .02
    shroud = (fz - fr_ - .05, fz + fr_ + .05)
    sh.rect(pri, -hw, hw, shroud[0], shroud[1], clip=None)
    for k in range(tf['blades'] // 2):
        z = fz + (k - (tf['blades'] // 2 - 1) / 2) * (2 * fr_ / (tf['blades'] // 2 + .5))
        sh.line(sec, (-hw + .05, z), (hw - .05, z))
    sh.line(sec, (0, shroud[0] + .03), (0, shroud[1] - .03), dash=(7, 5))
    # rotor disc, hub swashplate rings, blade spars and tip caps
    hx, hz = hub
    rot_ink = Ink()
    t = np.linspace(0, 2 * np.pi, 361)
    rot_ink.poly([sh.px(hx + R * np.cos(a), hz + R * np.sin(a)) for a in t], dash=(26, 16))
    sec.add_mask(rot_ink.m)
    for r_ in (rot['hubRadius'] * .55, rot['hubRadius'] * .85):
        sh.ellipse(sec, hx, hz, r_, r_, n=64)
    tipf = rot['tip']['from']
    for k in blades:
        if 'Blade' not in k:
            continue
        v = P[k][0]
        d = np.array([v[:, 0].mean() - hx, v[:, 2].mean() - hz])
        d /= np.linalg.norm(d)
        n = np.array([-d[1], d[0]])
        bv = sh.tvis(k, erode_px=3)
        for off in (-.06, .1):
            p0 = np.array(hub) + d * (rot['hubRadius'] + .25) + n * off
            p1 = np.array(hub) + d * (R * tipf) + n * off
            sh.line(sec if off > 0 else pri, tuple(p0), tuple(p1), clip=bv)
        for rr in (1.25, R * tipf):
            a = np.array(hub) + d * rr
            sh.line(pri, tuple(a - n * .5), tuple(a + n * .5), clip=bv)
        for rr in np.arange(2.0, R * tipf, 1.1):
            a = np.array(hub) + d * rr
            sh.line(sec, tuple(a - n * .5), tuple(a + n * .5), clip=bv, dash=(5, 6))

    # ---- regions
    X, Z = sh.Xg, sh.Zg
    C = sh.cov
    eng = {s: C('Engine_' + s) for s in 'LR'}
    shroud_box = (np.abs(X) <= hw + .03) & (Z >= shroud[0] - .03) & (Z <= shroud[1] + .03)
    trot = (C('TailFan') | shroud_box) & (C('TailBoom') | C('TailFan'))
    tboom = (C('TailBoom') | C('Stabilator_L') | C('Stabilator_R')) & ~trot
    z_nose = Zs(3.4)
    body = (fus_full | C('CabinDoor') | C('Sponson_L') | C('Sponson_R') | C('StubWing_L') | C('StubWing_R')) & ~eng['L'] & ~eng['R']
    rotor = np.zeros((RES, RES), bool)
    for k in blades:
        rotor |= C(k)
    reg = {
        'nose': fus_full & (Z >= z_nose),
        'fuselage_C': body & ~(fus_full & (Z >= z_nose)) & ~tboom & ~trot,
        'engine_L': eng['L'], 'engine_R': eng['R'],
        'rotor': rotor,
        'tail_boom': tboom,
        'tail_rotor': trot,
    }
    disc_edge = dilate(rot_ink.m, R_SEC)
    out, stats = sh.build(reg, extra_region_ink={'rotor': disc_edge})
    mapping = {
        'nose': 'Fuselage z >= %.2f (nose, cockpit, canopy) + Radome/FLIR turret/nose gear well (hidden)' % z_nose,
        'fuselage_C': 'Fuselage z < %.2f + CabinDoor + Sponson_L/R + StubWing_L/R (cabin, dip-sonar well, main gear)' % z_nose,
        'engine_L': 'Engine_L', 'engine_R': 'Engine_R',
        'rotor': 'MainRotor hub + MainRotor_Blade1..5 (+ dashed disc, R=%.2f m)' % R,
        'tail_boom': 'TailBoom (minus fenestron) + Stabilator_L/R',
        'tail_rotor': 'TailFan + fenestron shroud of TailBoom (z %.2f..%.2f)' % shroud,
    }
    return sh, out, stats, mapping


# ===================================================================== output
def bbox(a):
    ys, xs = np.nonzero(a > 0)
    return [int(xs.min()), int(ys.min()), int(xs.max()), int(ys.max())]


def save(name, sh, out, stats, mapping, manifest):
    d = OUT / name.lower()
    files = {}
    base = out.pop('base')
    write_png(d / ('UT_%s_Status_Base.png' % name), base)
    files['UT_%s_Status_Base.png' % name] = dict(bbox=bbox(base), coverage=round(float(base.sum()), 1))
    for k, a in out.items():
        fn = 'UT_%s_Part_%s.png' % (name, k)
        write_png(d / fn, a)
        files[fn] = dict(bbox=bbox(a), coverage=round(float(a.sum()), 1), region_px=round(stats[k], 1), source=mapping[k])
    bb = bbox(base)
    safe0 = (OUT_RES - SAFE) / 2
    assert bb[0] >= safe0 - 1 and bb[1] >= safe0 - 1 and bb[2] <= OUT_RES - safe0 and bb[3] <= OUT_RES - safe0, bb
    manifest[name] = dict(
        unit='UT_' + name, size=[OUT_RES, OUT_RES], format='RGBA8 straight alpha, RGB=#FFFFFF',
        orientation='nose +Y (up), starboard +X (right), top-down', safe_box=[safe0, safe0, OUT_RES - safe0, OUT_RES - safe0],
        pixels_per_metre=round(sh.fr.s / SS, 4),
        centre_unity_xz=[round(float(sh.fr.cx), 4), round(float(sh.fr.cz), 4)],
        pixel_from_unity='px = 256 + (x - cx)*k ; py = 256 - (z - cz)*k',
        base_bbox=bb, files=files)
    return base, out


def validate(manifest):
    """Re-read every PNG from disk and check the StatusDisplay contract."""
    safe0 = (OUT_RES - SAFE) // 2
    qa = {}
    for name in ('Skua', 'Angler'):
        d = OUT / name.lower()
        base = read_png(d / ('UT_%s_Status_Base.png' % name))
        ba = base[..., 3]
        bl = dilate(ba > 60, 1.5)
        for fn in manifest[name]['files']:
            img = read_png(d / fn)
            a = img[..., 3]
            ys, xs = np.nonzero(a)
            r = dict(
                size=list(img.shape), rgba=img.shape == (OUT_RES, OUT_RES, 4),
                corners_clear=bool(a[0, 0] == a[0, -1] == a[-1, 0] == a[-1, -1] == 0),
                white_where_visible=bool((img[a > 0, :3] == 255).all()),
                inside_safe_box=bool(xs.min() >= safe0 and ys.min() >= safe0 and xs.max() < OUT_RES - safe0 and ys.max() < OUT_RES - safe0),
                bbox=[int(xs.min()), int(ys.min()), int(xs.max()), int(ys.max())],
                alpha_max=int(a.max()))
            if 'Part' in fn:
                strong = a > 200
                r['lines_on_base'] = round(float((strong & bl).sum() / max(1, strong.sum())), 3)
                fill = (a > 40) & (a < 90)
                r['fill_px'] = int(fill.sum())
            ok = r['rgba'] and r['corners_clear'] and r['white_where_visible'] and r['inside_safe_box']
            if 'Part' in fn:
                ok = ok and r['lines_on_base'] > .85 and r['fill_px'] > 50
            r['pass'] = bool(ok)
            assert ok, (fn, r)
            qa[fn] = r
    print('QA: %d PNGs pass' % len(qa))
    return qa


def main():
    manifest = {}
    previews = {}
    for fn in (skua, angler):
        sh, out, stats, mapping = fn()
        name = sh.name
        base, parts = save(name, sh, out, stats, mapping, manifest)
        previews[name] = (base, parts)
        print(name, 'written', flush=True)
    manifest['qa'] = validate(manifest)
    (OUT / 'manifest.json').write_text(json.dumps(manifest, indent=2))
    import preview
    preview.sheet(previews, OUT / 'preview_blueprints.png')


if __name__ == '__main__':
    main()
