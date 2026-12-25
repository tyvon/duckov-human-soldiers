# Добавляет Тагилле кости пальцев: в исходной модели кисть цельная, и хват оружия на ней не работал.
# blender -b --factory-startup -P add-fingers.py -- вход.fbx выход.fbx [рендер.png]
import bpy, sys, math
from mathutils import Vector, Matrix, Quaternion
a = sys.argv[sys.argv.index('--') + 1:]
bpy.ops.wm.read_factory_settings(use_empty=True); bpy.ops.import_scene.fbx(filepath=a[0])
arm = [o for o in bpy.data.objects if o.type == 'ARMATURE'][0]
meshes = [o for o in bpy.data.objects if o.type == 'MESH']
# В осях кисти: y — к кончикам, z — от большого пальца (−) к мизинцу (+), ладонь — по sx·x
LANES = {'Index': (-.050, .255), 'Middle': (-.010, .255), 'Ring': (.027, .245), 'Pinky': (.060, .208)}
KNUCKLE = {'Index': .140, 'Middle': .143, 'Ring': .138, 'Pinky': .128}
sm = lambda t: max(0., min(1., t)) ** 2 * (3 - 2 * max(0., min(1., t)))
plan = {}
for side, sx in (('Right', 1), ('Left', -1)):
    hb = arm.data.bones['mixamorig:%sHand' % side]; H = arm.matrix_world @ hb.matrix_local; Hi = H.inverted()
    pts = []
    for m in meshes:
        g = m.vertex_groups.get(hb.name)
        if not g: continue
        for v in m.data.vertices:
            w = [x.weight for x in v.groups if x.group == g.index]
            p = Hi @ m.matrix_world @ v.co
            # слабый вес — это плащ и рукав, их не трогаем
            if w and w[0] > .5 and p.y < .27: pts.append((m, v.index, p, w[0]))
    # большой палец: отдельный отросток со стороны −z
    def thumb(p, sx=sx): return p.y < .152 and ((p.z < -.066 and (p.y < .1 or sx * p.x > .015)) or (p.z < -.045 and p.y < .125 and sx * p.x > .022 and p.y > .035))
    fing = [q for q in pts if not thumb(q[2]) and q[2].y > .10]
    # центры полос уточняем по концам пальцев
    c = {n: z for n, (z, _) in LANES.items()}
    for _ in range(12):
        acc = {n: [] for n in c}
        for _, _, p, _ in fing:
            if p.y > .165: acc[min(c, key=lambda n: abs(p.z - c[n]))].append(p.z)
        c = {n: (min(z) + max(z)) / 2 if z else c[n] for n, z in acc.items()}
    own = lambda p: min(c, key=lambda n: abs(p.z - c[n]))
    chains = {}
    for n in c:
        mine = [p for _, _, p, _ in fing if own(p) == n]; tip = max(p.y for p in mine); y0 = KNUCKLE[n]; L = tip - y0
        ys = [y0, y0 + L * .42, y0 + L * .72, tip]
        def mid(y):
            s = sorted(sx * p.x for p in mine if abs(p.y - y) < .014) or [0]
            return sx * (s[0] + s[-1]) / 2
        chains[n] = [Vector((mid(min(y, tip - .008)), y, c[n])) for y in ys]
    th = [p for _, _, p, _ in pts if thumb(p)]
    tip = max(th, key=lambda p: p.y); near = [p for p in th if p.y > tip.y - .015]; tip = sum(near, Vector()) / len(near)
    base = Vector((sx * .012, .035, -.050))
    mids = [p for p in th if .07 < p.y < .09]; m1 = sum(mids, Vector()) / len(mids) if mids else base.lerp(tip, .45)
    chains['Thumb'] = [base, m1, m1.lerp(tip, .55), tip + (tip - m1).normalized() * .006]
    print(side, {n: [tuple(round(x, 3) for x in p) for p in ch] for n, ch in chains.items()})
    plan[side] = (hb.name, H, pts, thumb, own, chains, sx)
# кости
bpy.context.view_layer.objects.active = arm; bpy.ops.object.mode_set(mode='EDIT')
Ai = arm.matrix_world.inverted()
for side, (hn, H, pts, thumb, own, chains, sx) in plan.items():
    for n, ch in chains.items():
        par = arm.data.edit_bones[hn]
        for i in range(3):
            b = arm.data.edit_bones.new('mixamorig:%sHand%s%d' % (side, n, i + 1))
            b.head = Ai @ H @ ch[i]; b.tail = Ai @ H @ ch[i + 1]; b.parent = par; b.use_connect = False; par = b
            b.align_roll((Ai @ H).to_3x3() @ Vector((sx, 0, 0)))
bpy.ops.object.mode_set(mode='OBJECT')
# веса
for side, (hn, H, pts, thumb, own, chains, sx) in plan.items():
    for m, i, p, w in pts:
        if thumb(p): n = 'Thumb'
        elif p.y > .10: n = own(p)
        else: continue
        ch = chains[n]
        # положение вдоль цепочки: параметр ближайшей точки, для большого пальца — по его оси
        def past(k):  # 0…1 — насколько вершина за суставом k
            d = ((ch[k + 1] - ch[k]).normalized() + ((ch[k] - ch[k - 1]).normalized() if k else (ch[k + 1] - ch[k]).normalized())).normalized()
            r = .016 if k == 0 else .009
            return sm(((p - ch[k]).dot(d) + r) / (2 * r))
        t = [past(0), past(1), past(2)]; t[1] = min(t[1], t[0]); t[2] = min(t[2], t[1])
        ws = [1 - t[0], t[0] - t[1], t[1] - t[2], t[2]]
        for k, x in enumerate(ws):
            name = hn if k == 0 else 'mixamorig:%sHand%s%d' % (side, n, k)
            g = m.vertex_groups.get(name) or m.vertex_groups.new(name=name)
            if x > .002 or k == 0: g.add([i], w * x, 'REPLACE')
bpy.ops.object.select_all(action='DESELECT'); arm.select_set(True)
for m in meshes: m.select_set(True)
bpy.ops.export_scene.fbx(filepath=a[1], use_selection=True, object_types={"ARMATURE", "MESH"}, apply_scale_options="FBX_SCALE_ALL",
    axis_forward="-Z", axis_up="Y", add_leaf_bones=False, bake_anim=False, path_mode="COPY", embed_textures=True, mesh_smooth_type="FACE")
if len(a) > 2:
    # проверка: сжать кулак и снять кисти с двух сторон
    sc = bpy.context.scene; sc.render.engine = 'BLENDER_WORKBENCH'; sc.render.resolution_x = sc.render.resolution_y = 600
    cam = bpy.data.objects.new('c', bpy.data.cameras.new('c')); sc.collection.objects.link(cam); sc.camera = cam; cam.data.type = 'ORTHO'; cam.data.ortho_scale = .42
    for fist in (0, 1):
        for side, (hn, H, *_r, chains, sx) in plan.items():
            for n in chains:
                for k in range(3):
                    pb = arm.pose.bones['mixamorig:%sHand%s%d' % (side, n, k + 1)]
                    M = (arm.matrix_world @ pb.bone.matrix_local).to_3x3(); ax = M.inverted() @ (H.to_3x3() @ Vector((0, 0, -sx)))
                    pb.rotation_mode = 'QUATERNION'; pb.rotation_quaternion = Quaternion(ax, math.radians((0 if not fist else 25 if n == 'Thumb' else (70, 80, 50)[k])))
            for vi, dx in (('palm', sx), ('back', -sx), ('side', 0)):
                ctr = H @ Vector((0, .12, 0)); d = H.to_3x3() @ (Vector((dx, 0, 0)) if dx else Vector((0, 0, -1)))
                cam.location = ctr + d * (.14 if dx else .6); cam.rotation_euler = (d).to_track_quat('Z', 'Y').to_euler(); cam.data.clip_start = .01
                sc.render.filepath = a[2] + '%d_%s_%s.png' % (fist, side, vi); bpy.ops.render.render(write_still=True)
