# Конвертация моделей Sketchfab (GLB, автоконвертация сайта) в FBX для Unity:
# убирает оружие и реквизит (всё без скина), ставит модель вертикально лицом к -Y,
# переименовывает кости в Mixamo, приводит к нужному росту, ставит на пол, сокращает сетку,
# сохраняет текстуры (до 2K) и встраивает их в FBX. Запуск:
#   GLB=<модель>.glb JOB=Killa OUTDIR=<папка> \
#   /Applications/Blender.app/Contents/MacOS/Blender -b --disable-autoexec --python scripts/blender/convert-sketchfab-glb.py
# Настройки каждой модели — в JOBS ниже.

import bpy, os, re
from mathutils import Vector, Matrix

SIDES = (("l", "Left"), ("r", "Right"))
FINGERS = ("Thumb", "Index", "Middle", "Ring", "Pinky")

def ue_map():
    m = {"pelvis":"Hips","spine_01":"Spine","spine_02":"Spine1","spine_03":"Spine2","neck_01":"Neck","head":"Head"}
    for s, S in SIDES:
        m.update({f"clavicle_{s}":f"{S}Shoulder", f"upperarm_{s}":f"{S}Arm", f"lowerarm_{s}":f"{S}ForeArm",
                  f"hand_{s}":f"{S}Hand", f"thigh_{s}":f"{S}UpLeg", f"calf_{s}":f"{S}Leg",
                  f"foot_{s}":f"{S}Foot", f"ball_{s}":f"{S}ToeBase"})
        for f in FINGERS:
            for i in (1, 2, 3): m[f"{f.lower()}_0{i}_{s}"] = f"{S}Hand{f}{i}"
    return m

def arp_map():
    m = {"root.x":"Hips","spine_01.x":"Spine","spine_02.x":"Spine1","spine_03.x":"Spine2","neck.x":"Neck","head.x":"Head"}
    for s, S in SIDES:
        m.update({f"shoulder.{s}":f"{S}Shoulder", f"arm_stretch.{s}":f"{S}Arm", f"forearm_stretch.{s}":f"{S}ForeArm",
                  f"hand.{s}":f"{S}Hand", f"thigh_stretch.{s}":f"{S}UpLeg", f"leg_stretch.{s}":f"{S}Leg",
                  f"foot.{s}":f"{S}Foot", f"toes_01.{s}":f"{S}ToeBase"})
        for f in FINGERS:
            for i in (1, 2, 3): m[f"{f.lower()}{i}.{s}"] = f"{S}Hand{f}{i}"
    return m

def bone_map_killa():
    # Безымянный скелет Speznaz1K: персонаж смотрит в -Y, его левая сторона — +X. Кости кисти нет.
    m = {"Bone":"Hips","Bone.001":"Spine","Bone.002":"Spine2","Bone.003":"Neck","Bone.004":"Head","Bone.059":"HeadTop_End",
         "Bone.005":"RightShoulder","Bone.006":"RightArm","Bone.007":"RightForeArm",
         "Bone.035":"LeftShoulder","Bone.036":"LeftArm","Bone.037":"LeftForeArm",
         "Bone.027":"RightUpLeg","Bone.028":"RightLeg","Bone.029":"RightFoot","Bone.030":"RightToeBase",
         "Bone.031":"LeftUpLeg","Bone.032":"LeftLeg","Bone.033":"LeftFoot","Bone.034":"LeftToeBase"}
    fing = {"Right": [("Thumb",[15,16,17]),("Pinky",[8,9,10,11]),("Ring",[12,18,19,20]),("Middle",[13,21,22,23]),("Index",[14,24,25,26])],
            "Left":  [("Thumb",[38,39,40]),("Pinky",[41,42,43,44]),("Ring",[45,46,47,48]),("Middle",[49,50,51,52]),("Index",[53,54,55,56])]}
    for S, fl in fing.items():
        for f, nums in fl:
            for i, n in enumerate(nums, 1): m["Bone.%03d" % n] = f"{S}Hand{f}{i}"
    return m

def bone_map_mixamo_plain():
    m = {"Spine02":"Spine","Spine01":"Spine1","Spine":"Spine2","neck":"Neck"}
    for S in ("Left", "Right"):
        for b in ("UpLeg","Leg","Foot","ToeBase","Shoulder","Arm","ForeArm","Hand"): m[S+b] = S+b
    m.update({"Hips":"Hips","Head":"Head"})
    return m

# name: (карта костей или None если уже mixamorig, рост в м, предел треугольников, удалить меши по имени,
#        прикрепить меши без скина к кости, добавить кости кисти)
JOBS = {
 # Killa — из исходного .blend (в GLB сайта часть брони искажена), текстуры по имени материала из TEXDIR
 "Killa":      dict(map=bone_map_killa(), height=1.90, tris=40000, add_hands=True,
                    merge_bones={"Bone.057":"Hips","Bone.058":"Hips"}, tex_by_material=True),
 "Tagilla":    dict(map=bone_map_mixamo_plain(), height=1.95, tris=40000),
 "Commander":  dict(map=None, height=1.85, tris=40000),
 "Guard":      dict(map=None, height=1.83, tris=40000),  # магазины и оружие без скина удаляются
 "PrisonGuard":dict(map=None, height=1.83, tris=40000, attach={"helmet": "Head"}),
 "PrisonBoss": dict(map=arp_map(), height=1.84, tris=40000),
 "Winter":     dict(map=None, height=1.82, tris=40000),
 "StormBoss":  dict(map=ue_map(), height=1.95, tris=45000, drop=["Hand_gun"]),
 "LabBoss":    dict(map=None, height=1.85, tris=40000),
}

GLB = os.environ["GLB"]; NAME = os.environ["JOB"]; OUT = os.environ["OUTDIR"]
J = JOBS[NAME]
os.makedirs(os.path.join(OUT, "tex"), exist_ok=True)

bpy.ops.wm.read_factory_settings(use_empty=True)
if GLB.endswith(".blend"):
    # Объекты из .blend добавляются в пустую сцену (открытие файла целиком ломает контекст операторов)
    with bpy.data.libraries.load(GLB, link=False) as (src, dst):
        dst.objects = [n for n in src.objects]
    for o in dst.objects:
        if o is not None and o.type in ("ARMATURE", "MESH"): bpy.context.scene.collection.objects.link(o)
else:
    bpy.ops.import_scene.gltf(filepath=GLB)
arm = next(o for o in bpy.data.objects if o.type == "ARMATURE")
# Анимация из GLB (поза витрины) не нужна: только исходная поза
for o in bpy.data.objects: o.animation_data_clear()
for pb in arm.pose.bones: pb.matrix_basis = Matrix.Identity(4)

if J.get("tex_by_material"):
    TEX = os.environ["TEXDIR"]
    for mat in list(bpy.data.materials):
        base = os.path.join(TEX, mat.name + "_Base_Color.png")
        if not os.path.exists(base): continue
        mat.use_nodes = True; nt = mat.node_tree; nt.nodes.clear()
        out = nt.nodes.new("ShaderNodeOutputMaterial"); bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
        nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
        ti = nt.nodes.new("ShaderNodeTexImage"); ti.image = bpy.data.images.load(base)
        nt.links.new(ti.outputs["Color"], bsdf.inputs["Base Color"])
        nrm = os.path.join(TEX, mat.name + "_Normal_OpenGL.png")
        if os.path.exists(nrm):
            tn = nt.nodes.new("ShaderNodeTexImage"); tn.image = bpy.data.images.load(nrm); tn.image.colorspace_settings.name = "Non-Color"
            nm = nt.nodes.new("ShaderNodeNormalMap")
            nt.links.new(tn.outputs["Color"], nm.inputs["Color"]); nt.links.new(nm.outputs["Normal"], bsdf.inputs["Normal"])
        mat.name = re.sub(r"[^A-Za-z0-9_]+", "_", {"шлем":"helmet","маска":"mask","подушки":"pads"}.get(mat.name, mat.name))

def desel():
    for o in bpy.context.scene.objects:
        if o is not None: o.select_set(False)

def skinned(o): return any(m.type == "ARMATURE" and m.object for m in o.modifiers)
def clean(n): return re.sub(r"_\d+$", "", re.sub(r"_Armature$", "", n))

# 1. Удалить всё лишнее: оружие, магазины, конвейер, сферы-формы костей
attach = J.get("attach", {})
for o in list(bpy.data.objects):
    if o.type == "MESH":
        name = o.name + " " + " ".join(s.material.name for s in o.material_slots if s.material)
        if any(d.lower() in name.lower() for d in J.get("drop", [])):
            bpy.data.objects.remove(o, do_unlink=True); continue
        if not skinned(o):
            bone = next((b for pat, b in attach.items() if re.search(pat, o.name)), None)
            if bone:
                o["attach_bone"] = bone; continue
            bpy.data.objects.remove(o, do_unlink=True)
    elif o.type not in ("ARMATURE", "EMPTY"):
        bpy.data.objects.remove(o, do_unlink=True)

# 2. Имена костей (группы вершин переименовываются вместе с костями)
bmap = J["map"]
for b in arm.data.bones:
    c = clean(b.name)
    new = None
    if bmap is None:
        if c.startswith("mixamorig"): new = "mixamorig:" + c.split(":")[-1]
    elif c in bmap:
        new = "mixamorig:" + bmap[c]
    if new is None: new = c
    old = b.name; b.name = new
    for o in bpy.data.objects:
        if o.type == "MESH":
            vg = o.vertex_groups.get(old)
            if vg and old != b.name: vg.name = b.name

def wpos(n): return arm.matrix_world @ arm.data.bones[n].head_local

# 3. Ориентация: голова вверх (+Z), носки вперёд (-Y)
up = (wpos("mixamorig:Head") - (wpos("mixamorig:LeftFoot") + wpos("mixamorig:RightFoot")) / 2).normalized()
fwd = ((wpos("mixamorig:LeftToeBase") - wpos("mixamorig:LeftFoot")) + (wpos("mixamorig:RightToeBase") - wpos("mixamorig:RightFoot")))
fwd = (fwd - fwd.dot(up) * up).normalized()
side = fwd.cross(up)
src = Matrix((side, fwd, up)).transposed()            # колонки: правая, вперёд, вверх в мире
dst = Matrix((Vector((-1,0,0)), Vector((0,-1,0)), Vector((0,0,1)))).transposed()
R = (dst @ src.inverted()).to_4x4()
tops = [o for o in bpy.data.objects if o.parent is None]
for o in tops: o.matrix_world = R @ o.matrix_world
bpy.context.view_layer.update()

# Снять иерархию (сохраняя положение), применить повороты и масштабы
for o in bpy.data.objects:
    mw = o.matrix_world.copy(); o.parent = None; o.matrix_world = mw
for o in list(bpy.data.objects):
    if o.type == "EMPTY": bpy.data.objects.remove(o, do_unlink=True)
desel()
for o in bpy.data.objects: o.select_set(True)
bpy.context.view_layer.objects.active = arm
bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

meshes = [o for o in bpy.data.objects if o.type == "MESH"]

# 4. Лишние кости без родителя: их вес переходит на указанную кость, сами кости удаляются
if J.get("merge_bones"):
    for o in meshes:
        for n, into in J["merge_bones"].items():
            vg = o.vertex_groups.get(n)
            if not vg: continue
            dst_vg = o.vertex_groups.get("mixamorig:" + into) or o.vertex_groups.new(name="mixamorig:" + into)
            for v in o.data.vertices:
                w = next((g.weight for g in v.groups if g.group == vg.index), 0)
                if w <= 0: continue
                cur = next((g.weight for g in v.groups if g.group == dst_vg.index), 0)
                dst_vg.add([v.index], min(1.0, cur + w), "REPLACE")
            o.vertex_groups.remove(vg)
    desel(); arm.select_set(True); bpy.context.view_layer.objects.active = arm
    bpy.ops.object.mode_set(mode="EDIT")
    for n in J["merge_bones"]:
        if n in arm.data.edit_bones: arm.data.edit_bones.remove(arm.data.edit_bones[n])
    bpy.ops.object.mode_set(mode="OBJECT")

# 5. Кости кисти, если их нет: от запястья к средним пальцам; вес кисти забирается у предплечья
if J.get("add_hands"):
    desel(); arm.select_set(True); bpy.context.view_layer.objects.active = arm
    bpy.ops.object.mode_set(mode="EDIT")
    eb = arm.data.edit_bones; planes = {}
    for S in ("Left", "Right"):
        fa = eb[f"mixamorig:{S}ForeArm"]
        roots = [c for c in fa.children]
        tip = sum((c.head for c in roots), Vector()) / len(roots)
        wrist = fa.head + (fa.tail - fa.head).normalized() * ((tip - fa.head).length * 0.82)
        h = eb.new(f"mixamorig:{S}Hand"); h.head = wrist; h.tail = tip; h.roll = fa.roll; h.parent = fa
        for c in roots: c.parent = h
        planes[S] = (wrist.copy(), (tip - fa.head).normalized())
    bpy.ops.object.mode_set(mode="OBJECT")
    for o in meshes:
        for S, (p, d) in planes.items():
            src_vg = o.vertex_groups.get(f"mixamorig:{S}ForeArm")
            if not src_vg: continue
            hv = o.vertex_groups.new(name=f"mixamorig:{S}Hand")
            for v in o.data.vertices:
                if (v.co - p).dot(d) <= 0: continue
                for g in v.groups:
                    if g.group == src_vg.index and g.weight > 0:
                        hv.add([v.index], g.weight, "REPLACE"); src_vg.remove([v.index]); break

# 6. Меши без скина (подсумки, каркас шлема) — жёстко на кость
for o in meshes:
    b = o.get("attach_bone")
    if not b: continue
    for vg in list(o.vertex_groups): o.vertex_groups.remove(vg)
    vg = o.vertex_groups.new(name="mixamorig:" + b); vg.add(list(range(len(o.data.vertices))), 1.0, "REPLACE")
    m = o.modifiers.new("Armature", "ARMATURE"); m.object = arm

# 7. Рост и пол: масштаб по высоте сетки, ступни на z=0, центр по X/Y
bpy.context.view_layer.update()
dg = bpy.context.evaluated_depsgraph_get()
pts = [o.matrix_world @ Vector(c) for o in meshes for c in o.evaluated_get(dg).bound_box]
zmin = min(p.z for p in pts); zmax = max(p.z for p in pts)
k = J["height"] / (zmax - zmin)
cx = (wpos("mixamorig:LeftFoot").x + wpos("mixamorig:RightFoot").x) / 2
cy = (wpos("mixamorig:LeftFoot").y + wpos("mixamorig:RightFoot").y) / 2
T = Matrix.Scale(k, 4) @ Matrix.Translation((-cx, -cy, -zmin))
for o in bpy.data.objects: o.matrix_world = T @ o.matrix_world
desel()
for o in bpy.data.objects: o.select_set(True)
bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
for o in meshes:
    o.parent = arm
    for m in o.modifiers:
        if m.type == "ARMATURE": m.object = arm

# 8. Сокращение сетки
total = sum(len(p.vertices) - 2 for o in meshes for p in o.data.polygons)
if total > J["tris"]:
    ratio = J["tris"] / total
    for o in meshes:
        if len(o.data.polygons) < 300: continue
        desel(); o.select_set(True); bpy.context.view_layer.objects.active = o
        d = o.modifiers.new("dec", "DECIMATE"); d.ratio = ratio
        bpy.ops.object.modifier_move_to_index(modifier="dec", index=0)
        bpy.ops.object.modifier_apply(modifier="dec")
after = sum(len(p.vertices) - 2 for o in meshes for p in o.data.polygons)
print("TRIS", NAME, total, "->", after)

# 9. Текстуры: файлы PNG до 2K рядом с FBX
for img in bpy.data.images:
    if img.type != "IMAGE" or not img.has_data and not img.packed_file: continue
    w, h = img.size
    if max(w, h) > 2048: img.scale(int(w * 2048 / max(w, h)), int(h * 2048 / max(w, h)))
    safe = re.sub(r"[^A-Za-z0-9_]+", "_", img.name)
    path = os.path.join(OUT, "tex", f"{NAME}_{safe}.png")
    img.filepath_raw = path; img.file_format = "PNG"; img.save()
    if img.packed_file: img.unpack(method="REMOVE")
    img.filepath = path
# Переименование меняет порядок коллекции, поэтому сначала список
for i, mat in enumerate(list(bpy.data.materials)):
    if not mat.name.startswith(NAME + "_"): mat.name = f"{NAME}_{i:02d}_{re.sub(r'[^A-Za-z0-9_]+', '_', mat.name)[:40]}"

# 10. FBX для Unity
desel()
for o in [arm] + meshes: o.select_set(True)
path = os.path.join(OUT, NAME + ".fbx")
bpy.ops.export_scene.fbx(filepath=path, use_selection=True, object_types={"ARMATURE","MESH"},
    apply_scale_options="FBX_SCALE_ALL", axis_forward="-Z", axis_up="Y", add_leaf_bones=False,
    bake_anim=False, path_mode="COPY", embed_textures=True, mesh_smooth_type="FACE")
hb = [b.name for b in arm.data.bones if b.name.startswith("mixamorig:")]
print("EXPORTED", path, os.path.getsize(path), "mixamo bones:", len(hb), "height:", round(J["height"], 2))
