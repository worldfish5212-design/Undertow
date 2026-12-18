"""EEVEE review-shot helpers (model-frame camera placement)."""
import math
from pathlib import Path

import bpy
import numpy as np
from mathutils import Vector

from lib58 import to_b


def engine(scene):
    for e in ('BLENDER_EEVEE', 'BLENDER_EEVEE_NEXT'):
        try:
            scene.render.engine = e
            return e
        except TypeError:
            continue
    scene.render.engine = 'CYCLES'
    return 'CYCLES'


def setup(res=(1600, 900), world=(0.02, 0.05, 0.09), strength=1.0, transparent=False):
    sc = bpy.context.scene
    engine(sc)
    sc.render.resolution_x, sc.render.resolution_y = res
    sc.render.resolution_percentage = 100
    sc.render.film_transparent = transparent
    sc.render.image_settings.file_format = 'PNG'
    sc.render.image_settings.color_mode = 'RGBA' if transparent else 'RGB'
    try:
        sc.view_settings.view_transform = 'AgX'
        sc.view_settings.look = 'AgX - Medium High Contrast'
    except TypeError:
        try:
            sc.view_settings.view_transform = 'Filmic'
        except TypeError:
            pass
    sc.world = bpy.data.worlds.new('W')
    sc.world.use_nodes = True
    nt = sc.world.node_tree
    bg = nt.nodes.get('Background')
    if bg is None:
        for n in list(nt.nodes):
            nt.nodes.remove(n)
        bg = nt.nodes.new('ShaderNodeBackground')
        out = nt.nodes.new('ShaderNodeOutputWorld')
        nt.links.new(bg.outputs[0], out.inputs['Surface'])
    bg.inputs['Color'].default_value = (*world, 1)
    bg.inputs['Strength'].default_value = strength
    try:
        sc.eevee.taa_render_samples = 48
        sc.eevee.use_shadows = True
    except AttributeError:
        pass
    return sc


def clear_lights_cams():
    for ob in list(bpy.data.objects):
        if ob.type in ('LIGHT', 'CAMERA'):
            bpy.data.objects.remove(ob)


def sun(direction_model, energy=3.0, color=(1, 1, 1), angle=2.0, name='Sun'):
    d = Vector(to_b(np.asarray(direction_model, 'f8')).tolist()).normalized()
    li = bpy.data.lights.new(name, 'SUN')
    li.energy = energy; li.color = color; li.angle = math.radians(angle)
    ob = bpy.data.objects.new(name, li)
    bpy.context.scene.collection.objects.link(ob)
    # sun shines along -Z of the object; point -Z toward direction d (light travels along d)
    ob.rotation_euler = d.to_track_quat('-Z', 'Y').to_euler()
    return ob


def point(pos_model, energy=2000, color=(1, 1, 1), radius=0.5, name='Pt'):
    li = bpy.data.lights.new(name, 'POINT')
    li.energy = energy; li.color = color; li.shadow_soft_size = radius
    ob = bpy.data.objects.new(name, li)
    ob.location = Vector(to_b(np.asarray(pos_model, 'f8')).tolist())
    bpy.context.scene.collection.objects.link(ob)
    return ob


def camera(eye_model, target_model, lens=35, ortho=None, name='Cam', clip=(0.1, 4000)):
    cam = bpy.data.cameras.new(name)
    cam.lens = lens
    cam.clip_start, cam.clip_end = clip
    if ortho:
        cam.type = 'ORTHO'; cam.ortho_scale = ortho
    ob = bpy.data.objects.new(name, cam)
    bpy.context.scene.collection.objects.link(ob)
    e = Vector(to_b(np.asarray(eye_model, 'f8')).tolist())
    t = Vector(to_b(np.asarray(target_model, 'f8')).tolist())
    ob.location = e
    ob.rotation_euler = (t - e).to_track_quat('-Z', 'Y').to_euler()
    bpy.context.scene.camera = ob
    return ob


def fog(density=0.004, color=(0.02, 0.07, 0.11), anisotropy=0.2, half=260.0, center=(0, -6, 0)):
    """Underwater haze as a *bounded* volume box (camera inside).

    An infinite world volume extinguishes sun + world light completely (EEVEE Next and Cycles agree),
    which rendered the 100 m shot pure black; a finite box only attenuates over its own extent.
    """
    for o in list(bpy.data.objects):
        if o.name.startswith('_FogBox'):
            bpy.data.objects.remove(o)
    import bmesh
    me = bpy.data.meshes.new('_FogBox')
    bm = bmesh.new(); bmesh.ops.create_cube(bm, size=2 * half); bm.to_mesh(me); bm.free()
    ob = bpy.data.objects.new('_FogBox', me)
    ob.location = Vector(to_b(np.asarray(center, 'f8')).tolist())
    bpy.context.scene.collection.objects.link(ob)
    mat = bpy.data.materials.new('_FogVol'); mat.use_nodes = True
    nt = mat.node_tree
    for n in list(nt.nodes):
        nt.nodes.remove(n)
    vol = nt.nodes.new('ShaderNodeVolumePrincipled')
    vol.inputs['Color'].default_value = (*color, 1)
    vol.inputs['Density'].default_value = density
    vol.inputs['Anisotropy'].default_value = anisotropy
    out = nt.nodes.new('ShaderNodeOutputMaterial')
    nt.links.new(vol.outputs[0], out.inputs['Volume'])
    me.materials.append(mat)
    ob.hide_render = False
    sc = bpy.context.scene
    try:
        sc.eevee.volumetric_end = 2 * half
        sc.eevee.volumetric_tile_size = '4'
    except (AttributeError, TypeError):
        pass
    return ob


def shot(path, warmup=True):
    """EEVEE compiles new (volume) shaders asynchronously in background mode; the first frame using
    a fresh world-volume shader can come out black. A throw-away low-res render warms the cache."""
    sc = bpy.context.scene
    if warmup:
        pct = sc.render.resolution_percentage
        sc.render.resolution_percentage = 10
        bpy.ops.render.render(write_still=False)
        sc.render.resolution_percentage = pct
    sc.render.filepath = str(path)
    bpy.ops.render.render(write_still=True)
    return path


def show_only(objs):
    keep = set(o.name for o in objs)
    for ob in bpy.data.objects:
        if ob.type == 'MESH' and not ob.name.startswith('_FogBox'):
            ob.hide_render = ob.name not in keep


def underwater_world(top=(.10, .32, .40), bottom=(.004, .018, .03), strength=1.0):
    """Vertical gradient (lit surface above, black abyss below)."""
    w = bpy.context.scene.world
    nt = w.node_tree
    bg = next(n for n in nt.nodes if n.type == 'BACKGROUND')
    tc = nt.nodes.new('ShaderNodeTexCoord')
    sep = nt.nodes.new('ShaderNodeSeparateXYZ')
    nt.links.new(tc.outputs['Generated'], sep.inputs[0])
    ramp = nt.nodes.new('ShaderNodeValToRGB')
    ramp.color_ramp.elements[0].position = .35
    ramp.color_ramp.elements[0].color = (*bottom, 1)
    ramp.color_ramp.elements[1].position = .85
    ramp.color_ramp.elements[1].color = (*top, 1)
    nt.links.new(sep.outputs['Z'], ramp.inputs['Fac'])
    nt.links.new(ramp.outputs['Color'], bg.inputs['Color'])
    bg.inputs['Strength'].default_value = strength
