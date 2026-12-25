# Конвертация «3 soldier low poly» (buh, Sketchfab, CC-BY) в FBX для Unity: имена костей Mixamo,
# поза T, текстура 2K. Запуск:
#   BLEND="<...>/source/0 group.blend" TEXDIR="<...>/textures" OUTDIR=art/sketchfab/3-soldiers-buh \
#   /Applications/Blender.app/Contents/MacOS/Blender -b --disable-autoexec --python scripts/blender/convert-3-soldiers-buh.py

import bpy, os, sys
from mathutils import Vector, Matrix
SRC_TEX = os.environ["TEXDIR"]; OUT = os.environ["OUTDIR"]

# Схема костей (одинакова у A, R, S). Персонаж смотрит в -Y, его левая сторона — +X.
MAP = {
 "Bone.001":"Hips","Bone.002":"Spine","Bone.003":"Spine2","Bone.004":"Neck","Bone.005":"Head",
 "Bone.006":"LeftShoulder","Bone.013":"LeftArm","Bone.014":"LeftForeArm","Bone.015":"LeftHand",
 "Bone.016":"LeftHandThumb1","Bone.017":"LeftHandThumb2","Bone.018":"LeftHandThumb3",
 "Bone.019":"LeftHandIndex1","Bone.023":"LeftHandIndex2","Bone.027":"LeftHandIndex3","Bone.031":"LeftHandIndex4",
 "Bone.020":"LeftHandMiddle1","Bone.024":"LeftHandMiddle2","Bone.028":"LeftHandMiddle3","Bone.032":"LeftHandMiddle4",
 "Bone.021":"LeftHandRing1","Bone.025":"LeftHandRing2","Bone.029":"LeftHandRing3","Bone.033":"LeftHandRing4",
 "Bone.022":"LeftHandPinky1","Bone.026":"LeftHandPinky2","Bone.030":"LeftHandPinky3","Bone.034":"LeftHandPinky4",
 "Bone.035":"RightShoulder","Bone.036":"RightArm","Bone.037":"RightForeArm","Bone.038":"RightHand",
 "Bone.039":"RightHandThumb1","Bone.040":"RightHandThumb2","Bone.041":"RightHandThumb3",
 "Bone.042":"RightHandIndex1","Bone.046":"RightHandIndex2","Bone.050":"RightHandIndex3","Bone.054":"RightHandIndex4",
 "Bone.043":"RightHandMiddle1","Bone.047":"RightHandMiddle2","Bone.051":"RightHandMiddle3","Bone.055":"RightHandMiddle4",
 "Bone.044":"RightHandRing1","Bone.048":"RightHandRing2","Bone.052":"RightHandRing3","Bone.056":"RightHandRing4",
 "Bone.045":"RightHandPinky1","Bone.049":"RightHandPinky2","Bone.053":"RightHandPinky3","Bone.057":"RightHandPinky4",
 "Bone.007":"LeftUpLeg","Bone.008":"LeftLeg","Bone.009":"LeftFoot",
 "Bone.010":"RightUpLeg","Bone.011":"RightLeg","Bone.012":"RightFoot",
 "Bone":"Root",
}
# Солдаты: (префикс объектов, текстура, имя для Unity). Можно переопределить: JOBS="S:S_All_8K.png:ScavElite"
JOBS = [("A","A_All_8K.png","Scav"), ("R","R_All_8K.png","Raider")]
if os.environ.get("JOBS"):
    JOBS = [tuple(j.split(":")) for j in os.environ["JOBS"].split(",")]
# Сократить треугольники до этого числа (0 — не сокращать)
MAX_TRIS = int(os.environ.get("MAX_TRIS", "0"))

def select_only(objs):
    bpy.ops.object.mode_set(mode="OBJECT") if bpy.context.object and bpy.context.object.mode!="OBJECT" else None
    for o in bpy.context.view_layer.objects: o.select_set(False)
    for o in objs: o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]

def straighten(arm, chain, target):
    """Поворачивает кости цепочки так, чтобы каждая шла вдоль target (поза T)."""
    for name in chain:
        bpy.context.view_layer.update()
        pb = arm.pose.bones[name]
        head = pb.head.copy(); d = (pb.tail - pb.head).normalized()
        q = d.rotation_difference(target)
        R = Matrix.Translation(head) @ q.to_matrix().to_4x4() @ Matrix.Translation(-head)
        pb.matrix = R @ pb.matrix

for prefix, tex, outname in JOBS:
    bpy.ops.wm.open_mainfile(filepath=os.environ["BLEND"], load_ui=False)
    arm = bpy.data.objects.get(prefix + " Скелет") or next(o for o in bpy.data.objects if o.type == "ARMATURE")
    mesh = bpy.data.objects[prefix + " 1"]
    # Удалить двух других солдат
    for o in list(bpy.data.objects):
        if o not in (arm, mesh): bpy.data.objects.remove(o, do_unlink=True)
    # 1. Позвоночник — ребёнок таза (Unity требует, чтобы Spine был потомком Hips)
    select_only([arm]); bpy.ops.object.mode_set(mode="EDIT")
    eb = arm.data.edit_bones; eb["Bone.002"].parent = eb["Bone.001"]
    bpy.ops.object.mode_set(mode="OBJECT")
    # 2. Имена Mixamo (группы вершин меша переименовываются вместе с костями)
    for b in arm.data.bones:
        if b.name in MAP: b.name = "mixamorig:" + MAP[b.name]
    for vg in mesh.vertex_groups:
        if vg.name in MAP: vg.name = "mixamorig:" + MAP[vg.name]
    # 3. Поза T: руки горизонтально (левая к +X, правая к -X), затем применить как исходную
    select_only([arm]); bpy.ops.object.mode_set(mode="POSE")
    for side, vec in (("Left", Vector((1,0,0))), ("Right", Vector((-1,0,0)))):
        straighten(arm, ["mixamorig:%sArm"%side, "mixamorig:%sForeArm"%side, "mixamorig:%sHand"%side], vec)
    bpy.ops.object.mode_set(mode="OBJECT")
    bpy.context.view_layer.update()
    select_only([mesh])
    mod = next(m for m in mesh.modifiers if m.type=="ARMATURE")
    name = mod.name
    bpy.ops.object.modifier_apply(modifier=name)          # меш запоминает позу T
    m2 = mesh.modifiers.new("Armature", "ARMATURE"); m2.object = arm
    select_only([arm]); bpy.ops.object.mode_set(mode="POSE")
    bpy.ops.pose.armature_apply(selected=False)            # поза T становится исходной
    bpy.ops.object.mode_set(mode="OBJECT")
    # 3б. Сокращение сетки (вершинные группы сохраняются)
    tris = sum(len(p.vertices) - 2 for p in mesh.data.polygons)
    if MAX_TRIS and tris > MAX_TRIS:
        select_only([mesh])
        d = mesh.modifiers.new("dec", "DECIMATE"); d.ratio = MAX_TRIS / tris
        bpy.ops.object.modifier_move_to_index(modifier="dec", index=0)
        bpy.ops.object.modifier_apply(modifier="dec")
    print("TRIS", outname, tris, "->", sum(len(p.vertices) - 2 for p in mesh.data.polygons))
    # 4. В центр сцены
    arm.location.x = 0; arm.location.y = 0
    # 5. Текстура 2K в основной материал, стекло — тёмное
    img = bpy.data.images.load(os.path.join(SRC_TEX, tex)); img.scale(2048, 2048)
    out_tex = os.path.join(OUT, outname + "_albedo.png"); img.filepath_raw = out_tex; img.file_format="PNG"; img.save()
    dark = bpy.data.images.new(outname + "_glass", 4, 4); dark.pixels = [0.05,0.05,0.06,1]*16
    dark.filepath_raw = os.path.join(OUT, outname + "_glass.png"); dark.file_format="PNG"; dark.save()
    for slot in mesh.material_slots:
        m = slot.material
        if m is None: continue
        m.use_nodes = True; nt = m.node_tree
        bsdf = next((n for n in nt.nodes if n.type=="BSDF_PRINCIPLED"), None) or nt.nodes.new("ShaderNodeBsdfPrincipled")
        tn = nt.nodes.new("ShaderNodeTexImage")
        tn.image = dark if "стекло" in m.name else img
        nt.links.new(tn.outputs["Color"], bsdf.inputs["Base Color"])
        m.name = outname + ("_Glass" if "стекло" in m.name else "_Body")
    # 6. FBX для Unity
    select_only([arm, mesh])
    path = os.path.join(OUT, outname + ".fbx")
    bpy.ops.export_scene.fbx(filepath=path, use_selection=True, object_types={"ARMATURE","MESH"},
        apply_scale_options="FBX_SCALE_ALL", axis_forward="-Z", axis_up="Y", add_leaf_bones=False,
        bake_anim=False, path_mode="COPY", embed_textures=True, mesh_smooth_type="FACE")
    print("EXPORTED", path, os.path.getsize(path))
