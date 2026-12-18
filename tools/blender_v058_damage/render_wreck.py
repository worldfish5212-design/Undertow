"""Review renders for the v058 wreck: blender -b _work/wreck_v058.blend -P render_wreck.py"""
import math
import sys
from pathlib import Path

import bpy
import numpy as np
from mathutils import Euler, Matrix, Vector

sys.path.insert(0, str(Path(__file__).resolve().parent))
import lib58 as L  # noqa: E402
import render58 as R  # noqa: E402
import stitch  # noqa: E402

OUT = Path(__file__).resolve().parent / 'renders'
OUT.mkdir(exist_ok=True)
ob = bpy.data.objects


def place(name, t, rot_deg):
    """Unity-style separation (model frame translation + small Euler XYZ degrees)."""
    o = ob[name]
    o.location = Vector(L.to_b(np.array(t, 'f8')).tolist())
    rx, ry, rz = [math.radians(a) for a in rot_deg]
    # model axes -> blender axes: X->X, Y->Z, Z->-Y
    o.rotation_euler = Euler((rx, -rz, ry), 'XYZ')


def reset_all():
    for o in ob:
        if o.type == 'MESH' and not o.name.startswith('_FogBox'):
            o.location = (0, 0, 0); o.rotation_euler = (0, 0, 0); o.hide_render = True
        elif o.name.startswith('_FogBox'):
            bpy.data.objects.remove(o)


def underwater(density=.006):
    R.setup((1920, 1080), world=(.006, .028, .05), strength=1.0)
    R.fog(density, (.05, .16, .22), .45)


args = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else ['all']
want = lambda k: 'all' in args or k in args  # noqa: E731

if want('01'):
    reset_all(); R.clear_lights_cams()
    for n in ('TornFore', 'TornAft'):
        ob[n].hide_render = False
    place('TornFore', (8, -4.5, 13), (6, 6, 7))
    place('TornAft', (-8, -1.5, -13), (-4, -5, -6))
    R.setup((1920, 1080), world=(.02, .07, .1), strength=1.0)
    R.underwater_world((.16, .42, .50), (.003, .014, .024), 1.4)
    R.fog(.0035, (.10, .30, .36), .55)
    R.sun((.15, -1, .1), 8.0, (.70, .90, 1.0), angle=10)
    R.sun((-.4, .3, -.6), .8, (.2, .45, .6), name='bounce')
    R.camera((112, -27, -60), (0, -6, 2), lens=16, clip=(.05, 900))
    R.shot(OUT / '01_k99b_wreck_100m_silhouette.png')

if want('02'):
    reset_all(); R.clear_lights_cams()
    ob['TornFore'].hide_render = False
    R.setup((1920, 1080), world=(.012, .04, .065), strength=1.0)
    R.underwater_world((.07, .2, .26), (.003, .012, .02), 1.0)
    R.fog(.0045, (.08, .2, .25), .4)
    R.sun((.2, -1, .25), 2.5, (.8, .92, 1.0), angle=6)
    # ROV lamps beside the camera + one fill inside each pressure hull
    R.point((15, 1, -9), 16000, (1, .96, .88), 1.2, 'lampA')
    R.point((4, -12, -8), 9000, (1, .96, .88), 1.2, 'lampB')
    R.point((11.4, -5.5, 1.5), 1500, (1, .95, .85), .6, 'lampC')
    R.point((-11.4, -5.5, 1.5), 900, (1, .95, .85), .6, 'lampD')
    R.camera((19.5, 0.5, -10.5), (7.5, -6.8, 6.0), lens=24, clip=(.05, 800))
    R.shot(OUT / '02_k99b_wreck_15m_cutaway.png')

if want('03'):
    imgs = []
    for n in ('TornFore', 'CrushFore', 'TornAft', 'CrushAft'):
        reset_all(); R.clear_lights_cams()
        ob[n].hide_render = False
        R.setup((960, 600), world=(.30, .37, .44), strength=1.0)
        R.sun((-.3, -1, .35), 3.0)
        R.sun((.95, -.12, .1 if n.endswith('Fore') else -.1), 3.2, name='graze', angle=1)
        R.sun((.6, -.2, -.5), .8, name='fill')
        if n.endswith('Fore'):
            R.camera((62, 22, -34), (0, -5, 30), lens=28)
        else:
            R.camera((62, 22, 34), (0, -5, -30), lens=28)
        p = OUT / ('_03_' + n + '.png')
        R.shot(p); imgs.append(p)
    stitch.grid(imgs, 2, OUT / '03_k99b_torn_vs_crush.png', labels=['TornFore', 'CrushFore', 'TornAft', 'CrushAft'])

if want('diag'):
    for n, eye, tgt, nm in (('TornFore', (0, -5, -40), (0, -5, 10), 'face_fore'), ('TornAft', (0, -5, 40), (0, -5, -10), 'face_aft'),
                            ('TornFore', (70, 5, 3), (0, -5, 3), 'side_fore'), ('CrushFore', (70, 5, 3), (0, -5, 3), 'side_crushfore')):
        reset_all(); R.clear_lights_cams()
        ob[n].hide_render = False
        R.setup((1400, 800), world=(.30, .37, .44), strength=1.0)
        R.sun((-.3, -1, .35), 4.0); R.sun((.6, -.2, -.5), 1.4, name='fill'); R.sun((0, .1, 1 if 'aft' in nm else -1), 1.5, name='key2')
        R.camera(eye, tgt, lens=35, ortho=50 if 'face' in nm else 75)
        R.shot(OUT / ('_diag_' + nm + '.png'))

if want('iso'):
    for n in [o.name for o in ob if o.name.startswith('dbg_') and o.name.endswith(('Fore', '_1'))]:
        reset_all(); R.clear_lights_cams()
        ob[n].hide_render = False
        R.setup((1000, 600), world=(.30, .37, .44), strength=1.0)
        R.sun((-.3, -1, .35), 4.0); R.sun((.6, -.2, -.5), 1.4, name='fill'); R.sun((0, .1, 1), 1.5, name='key2')
        R.camera((0, -5, -40), (0, -5, 10), lens=35, ortho=50)
        R.shot(OUT / ('_iso_' + n + '.png'))
