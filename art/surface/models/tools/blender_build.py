# Undertow · 水面舰艇正式模型（第 2 步，Blender headless）
# blender -b --factory-startup -P tools/blender_build.py -- <models 目录>
# 读 build/<id>.json，建 surface_ships.blend，逐舰导出 out/<id>/<id>.fbx。
# .blend 里的集合：
#   <id>                 整舰（根空物体 <id>）
#     <id>_LOD0/1/2      各档的组空物体和分部件网格（LOD1/2 默认隐藏）
#     <id>_anchors       Anchor_* 挂点空物体
#   KIT_<id>             六类固定安装件的单件，原点在安装面上，可单独选中、复制、改
# 轴向：整舰的网格数据和挂点按 FBX 的 Y-up 存（x 左舷、y 上、z 艏），根空物体绕 X 转 +90° 立起来，所以在视图里是正的。
#   这样导出时不用 bake_space_transform（它在“根 → LOD 组 → 网格”两层父子下会给网格多转 90°），FBX 里所有节点旋转为 0。
#   场景里物体不能重名，两舰的挂点在 .blend 里叫 <id>.Anchor_*，导出时临时改回 Anchor_*。
import json
import math
import os
import sys

import bpy

ROOT = os.path.abspath(sys.argv[sys.argv.index("--") + 1])
ids = json.load(open(os.path.join(ROOT, "build", "index.json"), encoding="utf-8"))["ids"]
BLEND = os.path.join(ROOT, "surface_ships.blend")

FBX_OPTS = dict(
    use_selection=True, object_types={"EMPTY", "MESH"}, axis_forward="-Z", axis_up="Y",
    apply_unit_scale=True, apply_scale_options="FBX_SCALE_UNITS", bake_space_transform=False,
    mesh_smooth_type="FACE", use_mesh_modifiers=False, use_tspace=False, use_custom_props=False,
    bake_anim=False, add_leaf_bones=False, path_mode="STRIP", embed_textures=False,
)

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.wm.save_as_mainfile(filepath=BLEND)  # 先存一次，贴图才能写成相对路径
scene = bpy.context.scene
scene.unit_settings.system = "METRIC"


def image(rel, data):
    img = bpy.data.images.load(os.path.join(ROOT, rel))
    img.filepath = "//" + rel
    if data:
        img.colorspace_settings.name = "Non-Color"
        img.alpha_mode = "CHANNEL_PACKED"
    return img


def lin(c):
    return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4


def material(m, d):
    mat = bpy.data.materials.new(m["name"])
    try:
        mat.use_nodes = True
    except Exception:
        pass
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial"); out.location = (500, 0)
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled"); bsdf.location = (200, 0)
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
    if m["atlas"]:
        alb = nt.nodes.new("ShaderNodeTexImage"); alb.location = (-500, 200); alb.label = "albedo"
        alb.image = image(d["albedo"], False)
        nt.links.new(alb.outputs["Color"], bsdf.inputs["Base Color"])
        msk = nt.nodes.new("ShaderNodeTexImage"); msk.location = (-500, -150); msk.label = "mask R=metal A=smooth"
        msk.image = image(d["mask"], True)
        sep = nt.nodes.new("ShaderNodeSeparateColor"); sep.location = (-200, -100)
        nt.links.new(msk.outputs["Color"], sep.inputs[0])
        nt.links.new(sep.outputs[0], bsdf.inputs["Metallic"])
        inv = nt.nodes.new("ShaderNodeMath"); inv.location = (-200, -300); inv.operation = "SUBTRACT"
        inv.inputs[0].default_value = 1.0
        nt.links.new(msk.outputs["Alpha"], inv.inputs[1])
        nt.links.new(inv.outputs[0], bsdf.inputs["Roughness"])
        nt.nodes.active = alb
    else:
        rgba = [lin(c) for c in m["rgba"][:3]] + [1.0]  # 清单里是 sRGB 数值
        bsdf.inputs["Base Color"].default_value = rgba
        bsdf.inputs["Metallic"].default_value = m["metallic"]
        bsdf.inputs["Roughness"].default_value = 1.0 - m["smoothness"]
        mat.diffuse_color = rgba
        mat.metallic = m["metallic"]
        mat.roughness = 1.0 - m["smoothness"]
    return mat


def triples(a):
    return [tuple(a[i:i + 3]) for i in range(0, len(a), 3)]


def make_mesh(M, mats):
    me = bpy.data.meshes.new(M["name"])
    me.from_pydata(triples(M["verts"]), [], triples(M["tris"]))
    if me.validate(verbose=False):
        raise RuntimeError(M["name"] + ": mesh.validate() 改动了网格，生成数据有问题")
    me.uv_layers.new(name="UV0").data.foreach_set("uv", M["uv"])
    for s in M["slots"]:
        me.materials.append(mats[s])
    me.polygons.foreach_set("material_index", M["mat"])
    me.polygons.foreach_set("use_smooth", [False] * len(me.polygons))
    me.update()
    return bpy.data.objects.new(M["name"], me)


def coll(name, parent):
    c = bpy.data.collections.new(name)
    parent.children.link(c)
    return c


def empty(name, parent, c, size, kind="PLAIN_AXES", loc=(0, 0, 0)):
    e = bpy.data.objects.new(name, None)
    e.empty_display_type = kind
    e.empty_display_size = size
    e.location = loc
    e.parent = parent
    c.objects.link(e)
    return e


built = []
for sid in ids:
    d = json.load(open(os.path.join(ROOT, "build", sid + ".json"), encoding="utf-8"))
    mats = {m["name"]: material(m, d) for m in d["materials"]}
    top = coll(sid, scene.collection)
    root = empty(sid, None, top, 5.0)
    root.rotation_euler = (math.pi / 2, 0, 0)
    export = [root]
    lod_objs = []
    for L in d["lods"]:
        c = coll(L["node"], top)
        grp = empty(L["node"], root, c, 2.0)
        obs = []
        for M in L["meshes"]:
            ob = make_mesh(M, mats)
            ob.parent = grp
            c.objects.link(ob)
            obs.append(ob)
        export += [grp] + obs
        lod_objs.append((c, grp, obs))
    ca = coll(sid + "_anchors", top)
    anchors = []
    for a in d["anchors"]:
        anchors.append(empty(sid + "." + a["name"], root, ca, 1.5, "ARROWS", a["position"]))
    export += anchors
    kc = coll("KIT_" + sid, scene.collection)
    kit = []
    for M in d["kit"]:
        ob = make_mesh(M, mats)
        kc.objects.link(ob)
        kit.append(ob)
    built.append((sid, root, export, lod_objs, kit, d, anchors))

bpy.context.view_layer.update()
for sid, root, export, lod_objs, kit, d, anchors in built:
    for o in bpy.context.view_layer.objects:
        o.select_set(False)
    for o in export:
        o.select_set(True)
    bpy.context.view_layer.objects.active = root
    out = os.path.join(ROOT, "out", sid, sid + ".fbx")
    for a in anchors:
        a.name = a.name.split(".", 1)[1]
    bpy.ops.export_scene.fbx(filepath=out, **FBX_OPTS)
    for a in anchors:
        a.name = sid + "." + a.name
    print("FBX", sid, os.path.getsize(out), "bytes", [sum(len(o.data.polygons) for o in obs) for _, _, obs in lod_objs])

# .blend 里的摆放：两舰并排；LOD1/2 与 LOD0 重合，默认隐藏；安装件单件在各舰外侧排成一列
x = 0.0
for sid, root, export, lod_objs, kit, d, anchors in built:
    root.location = (x, 0, 0)
    for c, grp, obs in lod_objs[1:]:
        c.hide_render = True
        for o in [grp] + obs:
            o.hide_set(True)
            o.hide_render = True
    y = -d["halfLength"] + 10
    for ob in kit:
        ob.location = (x + 24, y, 0)
        y += 18
    x += 60
bpy.ops.wm.save_as_mainfile(filepath=BLEND, compress=True)
print("BLEND", BLEND, "collections", [c.name for c in scene.collection.children])
