"""Render 05: fleet ruins montage.  blender -b _work/fleet_v058.blend -P render_fleet.py
Per boat: (left) split state - bow + stern ruins drifting off an intact midships seal, sail + radar ruins;
(right) close-up of the midships ruin breach and torn end."""
import math
import sys
from pathlib import Path

import bpy
import numpy as np
from mathutils import Vector

sys.path.insert(0, str(Path(__file__).resolve().parent))
import lib58 as L        # noqa: E402
import render58 as R     # noqa: E402
import stitch            # noqa: E402

OUT = Path(__file__).resolve().parent / 'renders'
BOATS = ['Murmur', 'Scylla', 'Warden', 'Maelstrom']
ob = bpy.data.objects


def show(names, offs):
    for o in ob:
        if o.type == 'MESH':
            o.hide_render = o.name not in names
            o.location = (0, 0, 0); o.rotation_euler = (0, 0, 0)
    for n, (t, rz) in offs.items():
        ob[n].location = Vector(L.to_b(np.array(t, 'f8')).tolist())
        ob[n].rotation_euler = (math.radians(rz[0]), math.radians(-rz[2]), math.radians(rz[1]))


def bounds(names):
    P = np.concatenate([L.get_co(ob[n]) for n in names])
    return P.min(0), P.max(0)


imgs = []
for boat in BOATS:
    names = [boat + s for s in ('_bow', '_midships_seal', '_stern', '_sail', '_Radar')]
    lo, hi = bounds([boat + '_bow', boat + '_stern'])
    Lh = hi[2] - lo[2]
    offs = {boat + '_bow': ((0, -.6, Lh * .05), (4, 3, -5)), boat + '_stern': ((0, -.9, -Lh * .05), (-5, -4, 6))}
    show(names, offs)
    R.clear_lights_cams()
    R.setup((900, 560), world=(.30, .37, .44), strength=1.0)
    R.sun((-.3, -1, .35), 3.2); R.sun((.8, -.25, -.2), 1.4, name='g', angle=2); R.sun((.5, .3, -.6), .7, name='f')
    mid = (lo + hi) / 2
    R.camera((Lh * .62, Lh * .30, Lh * .30), (0, mid[1], 0), lens=30, clip=(.05, 2000))
    p = OUT / ('_05_%s_split.png' % boat); R.shot(p, warmup=False); imgs.append(p)

    names = [boat + s for s in ('_bow_seal', '_midships', '_stern_seal', '_sail', '_Radar')]
    show(names, {})
    lo2, hi2 = bounds([boat + '_midships'])
    c = (lo2 + hi2) / 2
    R.clear_lights_cams()
    R.setup((900, 560), world=(.30, .37, .44), strength=1.0)
    R.sun((-.3, -1, .35), 3.2); R.sun((.8, -.25, -.2), 1.4, name='g', angle=2); R.sun((.5, .3, -.6), .7, name='f')
    span = hi2[2] - lo2[2]
    for side in (1, -1):
        R.camera((side * span * .55, c[1] + span * .12, c[2] + span * .42), (0, c[1], c[2]), lens=32, clip=(.05, 2000))
        p = OUT / ('_05_%s_mid_%s.png' % (boat, 'S' if side > 0 else 'P')); R.shot(p, warmup=False); imgs.append(p)
stitch.grid(imgs, 3, OUT / '05_fleet_4subs_montage.png')
print('DONE')
