"""Render 04: K-99B zone damage in game context.
blender -b _work/zones_v058.blend -P render_zones.py
Rebuilds the bind-pose Rev15 boat exactly as K99BBattleDamage.Refresh() leaves it with every zone
lost (zone triangles removed, Hull_Main dented at bow/spine/twin_stern), shows the v058 zone nodes.
"""
import sys
from pathlib import Path

import bpy
import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
import lib58 as L        # noqa: E402
import render58 as R     # noqa: E402
import stitch            # noqa: E402
import zones58 as Z      # noqa: E402
from glb_io import Glb, REV15   # noqa: E402

OUT = Path(__file__).resolve().parent / 'renders'
g = Glb(REV15)
lib = L.MatLib(g)
Z.LIB = lib
masks = Z.zone_masks(g, Z.setup())
zone_objs = [o for o in bpy.data.objects if o.type == 'MESH']

ctx_boat = []
for mn in g.mesh_names():
    mid = mn[8:]
    m = g.mesh(mn)
    keep = np.ones(len(m['T']), bool)
    for k, lst in masks.items():
        for n2, mk in lst:
            if n2 == mn:
                keep &= ~mk
    if mid == 'Hull_Main':
        P = m['P'].astype('f8').copy()
        for reg in ('bow', 'spine', 'twin_stern'):
            Pd, _ = Z.dented_hull(g, reg)
            ch = np.any(np.abs(Pd - m['P']) > 1e-6, axis=1)
            P[ch] = Pd[ch]
        d = dict(m); d['P'] = P
        ob = L.rev15_object(Z._FakeG({mn: d}), mn, lib, 'boat_' + mid)
    else:
        if not keep.any():
            continue
        ob = L.rev15_object(g, mn, lib, 'boat_' + mid, keep)
    L.finish(ob, merge=0)
    ctx_boat.append(ob)


def light_studio():
    R.sun((-.3, -1, .35), 3.2)
    R.sun((.8, -.25, -.2), 1.6, name='graze', angle=2)
    R.sun((.5, .3, -.6), .7, name='fill')


shots = [
    ('A_overview', (95, 70, 20), (0, -2, 5), 24, 'all zones lost (game state)'),
    ('B_vls', (-34, 26, -10), (-8, 4, 10), 30, 'tactical VLS / port fore SAM'),
    ('C_catapult', (24, 22, 104), (0, 3, 80), 30, 'drone catapults L/R'),
    ('D_sail', (32, 16, 62), (12, 2, 45), 32, 'sail / AESA / FCR'),
    ('E_stern', (-36, 10, -140), (0, -3, -105), 30, 'twin stern / tow / CM'),
    ('F_bow', (-34, 8, 126), (-6, -2, 98), 30, 'bow planes + hull breach'),
]
imgs, labels = [], []
for tag, eye, tgt, lens, lab in shots:
    R.clear_lights_cams()
    R.setup((960, 600), world=(.30, .37, .44), strength=1.0)
    light_studio()
    R.camera(eye, tgt, lens=lens, clip=(.05, 1500))
    p = OUT / ('_04_' + tag + '.png')
    R.shot(p, warmup=False)
    imgs.append(p); labels.append(lab)
stitch.grid(imgs, 3, OUT / '04_k99b_zones_vls_catapult.png', labels=labels)
print('DONE')
