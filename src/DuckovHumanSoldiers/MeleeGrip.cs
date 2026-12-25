using System.Collections.Generic;
using UnityEngine;

namespace DuckovHumanSoldiers
{
    /// <summary>
    /// Хват холодного оружия одной правой рукой: рукоять лежит в ладони по своей толщине, пальцы смыкаются
    /// вокруг неё, а при ударе взмах ведёт вся рука (плечо, предплечье, кисть), иначе предмет крутился
    /// отдельно от почти неподвижной кисти (по фото холодного оружия, 21.12).
    /// </summary>
    internal static class MeleeGrip
    {
        /// <summary>Рукоять у начала модели: центр и половины толщины по X и Z, м (в осях предмета)</summary>
        public struct Handle
        {
            public Vector2 Center, Half;
            public float Shift; // на сколько предмет выдвинут вперёд из кулака, м: у длинных хват у конца рукояти
            public bool Measured;
            public static Handle Default => new Handle { Half = new Vector2(0.018f, 0.022f) };
        }

        internal static float Along = 0.75f; // где дальний край рукояти вдоль кисти: 0 — запястье, 1 — костяшки
        internal static float ButtBehind = 0.08f;
        internal static float PalmThick = 0.018f; // от линии костей кисти до поверхности ладони

        /// <summary>Сечение рукояти плоскостями у точки хвата. grip — сокет в руке (ось Y вдоль рукояти), root — предмет в нём</summary>
        public static Handle Measure(Transform grip, Transform root, float outward = 0f, bool middle = false, bool crooked = false)
        {
            var res = Handle.Default;
            float k = grip.lossyScale.x;
            if (k < 1e-4f) return res;
            Vector2 min = Vector2.positiveInfinity, max = Vector2.negativeInfinity;
            var meshes = new List<(Vector3[] p, int[] tri)>();
            float bottom = 0f;
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>())
            {
                var mr = mf.GetComponent<MeshRenderer>();
                if (mf.sharedMesh == null || mr == null || !mr.enabled) continue;
                // Свет игры — невидимый шар на несколько метров: посох 109 из-за него улетал на 3,6 м от руки (Стан, 24.12)
                if (mf.sharedMesh.name.StartsWith("SodaPointLight")) continue;
                if (!Read(mf.sharedMesh, out var v, out var tri)) continue;
                var p = new Vector3[v.Length];
                for (int i = 0; i < v.Length; i++) { p[i] = grip.InverseTransformPoint(mf.transform.TransformPoint(v[i])) * k; bottom = Mathf.Min(bottom, p[i].y); }
                meshes.Add((p, tri));
            }
            // Длинная рукоять позади кулака (коса, бита) уходила в живот и в левую руку: держим ближе к концу,
            // позади кулака остаётся ~8 см (Стан, коса, 22.12)
            if (!middle && -bottom > ButtBehind + 0.04f) res.Shift = -bottom - ButtBehind;
            res.Shift += outward;
            foreach (var (p, tri) in meshes)
            {
                foreach (float dy in new[] { -0.03f, 0f, 0.03f })
                {
                    float y = dy - res.Shift;
                    for (int i = 0; i + 2 < tri.Length; i += 3)
                        for (int e = 0; e < 3; e++)
                        {
                            Vector3 a = p[tri[i + e]], b = p[tri[i + (e + 1) % 3]];
                            if ((a.y < y) == (b.y < y)) continue;
                            Vector3 c = Vector3.Lerp(a, b, (y - a.y) / (b.y - a.y));
                            min = Vector2.Min(min, new Vector2(c.x, c.z)); max = Vector2.Max(max, new Vector2(c.x, c.z));
                        }
                }
            }
            if (min.x > max.x) return res;
            // Кольца и гарды рядом с рукоятью не должны уводить предмет из руки
            res.Center = Vector2.ClampMagnitude((min + max) * 0.5f, crooked ? 0.3f : 0.04f);
            res.Half = Vector2.Max(Vector2.Min((max - min) * 0.5f, Vector2.one * 0.06f), Vector2.one * 0.008f);
            res.Measured = true;
            return res;
        }

        // Меши игры могут быть закрыты для чтения: тогда берём буферы с видеокарты
        private static bool Read(Mesh m, out Vector3[] v, out int[] tri)
        {
            v = null; tri = null;
            try
            {
                if (m.isReadable) { v = m.vertices; tri = m.triangles; return v.Length > 0; }
                if (m.GetVertexAttributeFormat(UnityEngine.Rendering.VertexAttribute.Position) != UnityEngine.Rendering.VertexAttributeFormat.Float32) return false;
                int stream = m.GetVertexAttributeStream(UnityEngine.Rendering.VertexAttribute.Position);
                int offset = m.GetVertexAttributeOffset(UnityEngine.Rendering.VertexAttribute.Position) / 4;
                int stride = m.GetVertexBufferStride(stream) / 4;
                using (var vb = m.GetVertexBuffer(stream))
                using (var ib = m.GetIndexBuffer())
                {
                    var f = new float[vb.count * vb.stride / 4]; vb.GetData(f);
                    v = new Vector3[m.vertexCount];
                    for (int i = 0; i < v.Length; i++) v[i] = new Vector3(f[i * stride + offset], f[i * stride + offset + 1], f[i * stride + offset + 2]);
                    var t = new List<int>();
                    var raw = new byte[ib.count * ib.stride]; ib.GetData(raw);
                    for (int s = 0; s < m.subMeshCount; s++)
                    {
                        var d = m.GetSubMesh(s);
                        if (d.topology != MeshTopology.Triangles) continue;
                        for (int i = d.indexStart; i < d.indexStart + d.indexCount; i++)
                            t.Add((ib.stride == 2 ? System.BitConverter.ToUInt16(raw, i * 2) : System.BitConverter.ToInt32(raw, i * 4)) + d.baseVertex);
                    }
                    tri = t.ToArray();
                }
                foreach (int i in tri) if (i < 0 || i >= v.Length) return false;
                return tri.Length > 0;
            }
            catch (System.Exception e) { Debug.LogWarning("[DuckovHumanSoldiers] рукоять " + m.name + " не измерить: " + e.Message); return false; }
        }

        /// <summary>Ставит правую руку и возвращает место предмета. rest — поворот в покое, swing — взмах от покоя (в мире)</summary>
        public static bool Place(Animator an, Quaternion rest, Quaternion swing, Handle h, float scale, float wristMax, Transform body, out Vector3 pos, out Quaternion rot)
        {
            pos = default; rot = rest;
            var upper = an.GetBoneTransform(HumanBodyBones.RightUpperArm);
            var lower = an.GetBoneTransform(HumanBodyBones.RightLowerArm);
            var hand = an.GetBoneTransform(HumanBodyBones.RightHand);
            var index = an.GetBoneTransform(HumanBodyBones.RightIndexProximal);
            // У ScavRage и Scav не все пальцы: кисть меряем по тем, что есть
            var middle = an.GetBoneTransform(HumanBodyBones.RightMiddleProximal) ?? index;
            var little = an.GetBoneTransform(HumanBodyBones.RightLittleProximal);
            var knuckle = an.GetBoneTransform(HumanBodyBones.RightMiddleIntermediate) ?? an.GetBoneTransform(HumanBodyBones.RightIndexIntermediate);
            if (upper == null || lower == null || hand == null || middle == null || index == null || knuckle == null) return false;
            // От мизинца к указательному; без мизинца — поперёк кисти и сгиба пальцев
            Vector3 Across(Vector3 along) => Vector3.ProjectOnPlane(little != null ? index.position - little.position : Vector3.Cross(along, knuckle.position - middle.position), along);

            // Взмах: рука ведёт кисть дугой перед телом (простой поворот плеча заводил её в грудь),
            // предплечье поворачивается само, остальное добирает кисть
            swing.ToAngleAxis(out float ang, out Vector3 axis);
            if (ang > 180f) { ang = 360f - ang; axis = -axis; }
            // Дальше ~100° клинок разворачивался бы на самого бойца
            if (ang > 100f) { ang = 100f; swing = Quaternion.AngleAxis(ang, axis); }
            float k = 0f;
            if (ang > 0.5f)
            {
                k = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 50f, ang));
                Vector3 up = body.up, was = Vector3.ProjectOnPlane(rest * Vector3.up, up), now = Vector3.ProjectOnPlane(swing * rest * Vector3.up, up);
                float yaw = was.sqrMagnitude > 1e-4f && now.sqrMagnitude > 1e-4f ? Vector3.SignedAngle(was, now, up) : 0f;
                yaw = Mathf.Clamp(yaw * 0.45f, -40f, 60f);
                Vector3 c = body.position, from = hand.position - c;
                float height = Vector3.Dot(from, up);
                Vector3 flat = Vector3.ProjectOnPlane(from, up);
                // Вытянутая вперёд рука: кисть не ближе ~45 см от оси тела
                Vector3 arc = Quaternion.AngleAxis(yaw, up) * flat.normalized * Mathf.Max(flat.magnitude, 0.46f * scale);
                // Reach оставляет кисть повёрнутой как была, и запястье выламывалось — кисть идёт за предплечьем.
                // Локоть — вниз и наружу, а не внутрь к груди (Стан, видео 22.12)
                Quaternion wrist = hand.localRotation;
                HandsOnGun.Reach(an, true, c + up * (height + 0.08f * scale) + arc, k, (-up * 0.7f + body.right * 0.7f).normalized, 0.8f);
                hand.localRotation = wrist;
                hand.rotation = Quaternion.AngleAxis(Mathf.Min(ang * 0.3f, 40f), axis) * hand.rotation;
            }
            rot = swing * rest;

            // Рукоять идёт поперёк кулака, от мизинца к указательному: доворачиваем кисть за рукоятью
            Vector3 f = middle.position - hand.position;
            Vector3 across = Across(f);
            if (across.sqrMagnitude < 1e-8f) return false;
            var turn = Quaternion.FromToRotation(across.normalized, rot * Vector3.up);
            hand.rotation = Quaternion.RotateTowards(Quaternion.identity, turn, wristMax) * hand.rotation;
            f = middle.position - hand.position;
            across = Across(f).normalized;
            // Кисть дальше не гнётся — остаток поворота снимаем с предмета, иначе он торчит из кулака вбок
            float left = Vector3.Angle(across, rot * Vector3.up);
            // Только во время удара: в покое предмет смотрит как задано (иначе коса ложилась поперёк живота)
            if (k > 0f && left > 20f) rot = Quaternion.Slerp(rot,  Quaternion.RotateTowards(Quaternion.identity, Quaternion.FromToRotation(rot * Vector3.up, across), left - 20f) * rot, k);

            // Ось рукояти — на поверхности ладони: чем толще рукоять, тем дальше от кисти
            Vector3 palm = Vector3.ProjectOnPlane(knuckle.position - middle.position, f).normalized;
            Vector3 lp = Quaternion.Inverse(rot) * palm;
            float r = Mathf.Sqrt(lp.x * lp.x * h.Half.x * h.Half.x + lp.z * lp.z * h.Half.y * h.Half.y);
            // Толстая рукоять глубже в ладони, чтобы пальцы дотянулись вокруг неё
            Vector3 lf = Quaternion.Inverse(rot) * f.normalized;
            float rf = Mathf.Sqrt(lf.x * lf.x * h.Half.x * h.Half.x + lf.z * lf.z * h.Half.y * h.Half.y);
            float along = Mathf.Max(0.5f, Along - rf / f.magnitude);
            Vector3 center = hand.position + f * along + palm * (PalmThick * scale + r);
            pos = center - rot * new Vector3(h.Center.x, -h.Shift, h.Center.y);
            Wrap(an, Vector3.Cross(f, palm).normalized, center, rot, h.Half, scale);
            return true;
        }

        /// <summary>Большой палец поверх остальных вокруг грифа: выпрямленный, он протыкал диск гантели (Стан, 23.12)</summary>
        public static void WrapThumb(Animator an, bool side = false)
        {
            var hand = an.GetBoneTransform(HumanBodyBones.RightHand);
            var mid = an.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
            var mid2 = an.GetBoneTransform(HumanBodyBones.RightMiddleIntermediate);
            var idx = an.GetBoneTransform(HumanBodyBones.RightIndexProximal);
            var lit = an.GetBoneTransform(HumanBodyBones.RightLittleProximal);
            var a = an.GetBoneTransform(HumanBodyBones.RightThumbProximal);
            var b = an.GetBoneTransform(HumanBodyBones.RightThumbIntermediate);
            var c = an.GetBoneTransform(HumanBodyBones.RightThumbDistal);
            if (hand == null || mid == null || mid2 == null || idx == null || lit == null || a == null || b == null || c == null) return;
            Vector3 f = (mid.position - hand.position).normalized;
            Vector3 across = Vector3.ProjectOnPlane(idx.position - lit.position, f).normalized;
            Vector3 palm = Vector3.Cross(across, f);
            if (Vector3.Dot(palm, mid2.position - mid.position) < 0f) palm = -palm;
            Vector3 tip = c.InverseTransformDirection(c.position - b.position); // концевая фаланга продолжает среднюю
            if (side)
            {
                // Толстую рукоять не обхватить: палец вдоль её боковой стороны у запястья
                a.rotation = Quaternion.FromToRotation(b.position - a.position, palm - f * 0.35f + across * 0.2f) * a.rotation;
                b.rotation = Quaternion.FromToRotation(c.position - b.position, palm - f * 0.1f + across * 0.2f) * b.rotation;
                c.rotation = Quaternion.FromToRotation(c.TransformDirection(tip), palm + f * 0.1f + across * 0.2f) * c.rotation;
                return;
            }
            a.rotation = Quaternion.FromToRotation(b.position - a.position, palm * 0.9f + f * 0.45f - across * 0.1f) * a.rotation;
            b.rotation = Quaternion.FromToRotation(c.position - b.position, f * 0.8f + palm * 0.5f - across * 0.35f) * b.rotation;
            c.rotation = Quaternion.FromToRotation(c.TransformDirection(tip), f * 0.8f - palm * 0.3f - across * 0.4f) * c.rotation;
        }

        // Кольца кастета (Knife_03) в осях предмета, м: Y — вдоль клинка, Z — от упора в ладони (+) к ударной стороне (−).
        // Порядок: указательный, средний, безымянный, мизинец
        private static readonly Vector2[] RingYZ = { new Vector2(0.182f, -0.045f), new Vector2(0.095f, -0.078f), new Vector2(0.002f, -0.071f), new Vector2(-0.072f, -0.013f) };
        internal static float RingAlong = 0.65f; // где кольцо на первой фаланге: 0 — костяшка, 1 — средний сустав

        /// <summary>
        /// Кастет: кисть уже стоит (Place), предмет кладём по ней — плоскость колец поперёк первых фаланг,
        /// каждый палец проходит через своё кольцо и сгибается за ним (Стан, 23.12)
        /// </summary>
        public static void PlaceRings(Animator an, float scale, ref Vector3 pos, ref Quaternion rot)
        {
            var hand = an.GetBoneTransform(HumanBodyBones.RightHand);
            var j = new Transform[Fingers.Length];
            for (int i = 0; i < j.Length; i++) if ((j[i] = an.GetBoneTransform(Fingers[i])) == null) return;
            Vector3 f = (j[3].position - hand.position).normalized;
            Vector3 across = Vector3.ProjectOnPlane(j[0].position - j[9].position, f).normalized;
            // Ладонь — туда, куда гнутся пальцы (после Wrap они согнуты)
            Vector3 palm = Vector3.Cross(across, f);
            if (Vector3.Dot(palm, j[4].position - j[3].position) < 0f) palm = -palm;
            Vector3 axis = Vector3.Cross(f, palm).normalized;

            // Кольца по костяшкам: сдвиг и поворот в плоскости кисти, лучшие для четырёх пальцев сразу
            Vector2 k0 = Vector2.zero, r0 = Vector2.zero;
            var k = new Vector2[4];
            for (int n = 0; n < 4; n++)
            {
                Vector3 d = j[n * 3].position - j[3].position;
                k[n] = new Vector2(Vector3.Dot(d, across), -Vector3.Dot(d, f));
                k0 += k[n] / 4f; r0 += RingYZ[n] * scale / 4f;
            }
            float dot = 0f, cross = 0f;
            for (int n = 0; n < 4; n++)
            {
                Vector2 a = RingYZ[n] * scale - r0, b = k[n] - k0;
                dot += a.x * b.x + a.y * b.y; cross += a.x * b.y - a.y * b.x;
            }
            float turn = Mathf.Atan2(cross, dot);
            Vector3 y = across * Mathf.Cos(turn) - f * Mathf.Sin(turn);
            Vector3 z = -across * Mathf.Sin(turn) - f * Mathf.Cos(turn);
            rot = Quaternion.LookRotation(z, y);
            float phalanx = (j[4].position - j[3].position).magnitude;
            Vector3 centre = j[3].position + across * k0.x - f * k0.y + palm * (phalanx * RingAlong);
            pos = centre - rot * new Vector3(0f, r0.x, r0.y);

            for (int n = 0; n < 4; n++)
            {
                Transform p = j[n * 3], m = j[n * 3 + 1], t = j[n * 3 + 2];
                Vector3 hole = pos + rot * new Vector3(0f, RingYZ[n].x, RingYZ[n].y) * scale;
                p.rotation = Quaternion.FromToRotation(m.position - p.position, hole - p.position) * p.rotation;
                Aim(m, t.position - m.position, -f * 0.95f + palm * 0.3f);
                Aim(t, t.position - m.position, -f * 0.6f - palm * 0.8f);
            }
            void Aim(Transform b, Vector3 now, Vector3 want) => b.rotation = Quaternion.AngleAxis(Vector3.SignedAngle(Vector3.ProjectOnPlane(now, axis), Vector3.ProjectOnPlane(want, axis), axis), axis) * b.rotation;
        }

        internal static readonly HumanBodyBones[] Fingers =
        {
            HumanBodyBones.RightIndexProximal, HumanBodyBones.RightIndexIntermediate, HumanBodyBones.RightIndexDistal,
            HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightMiddleIntermediate, HumanBodyBones.RightMiddleDistal,
            HumanBodyBones.RightRingProximal, HumanBodyBones.RightRingIntermediate, HumanBodyBones.RightRingDistal,
            HumanBodyBones.RightLittleProximal, HumanBodyBones.RightLittleIntermediate, HumanBodyBones.RightLittleDistal
        };
        private static readonly float[] MaxBend = { 85f, 100f, 70f };
        internal static float FingerThick = 0.006f;

        // Каждый палец от выпрямленного сгибается сустав за суставом, пока фаланга не ляжет на рукоять:
        // общий сгиб для всех толщин либо резал толстую рукоять, либо не доставал до тонкой
        private static void Wrap(Animator an, Vector3 axis, Vector3 center, Quaternion rot, Vector2 half, float scale)
        {
            Quaternion inv = Quaternion.Inverse(rot);
            float skin = FingerThick * scale;
            bool Hit(Vector3 a, Vector3 b)
            {
                for (int i = 1; i <= 6; i++)
                {
                    Vector3 p = inv * (Vector3.Lerp(a, b, i / 6f) - center);
                    float x = p.x / (half.x + skin), z = p.z / (half.y + skin);
                    if (x * x + z * z < 1f) return true;
                }
                return false;
            }
            for (int n = 0; n < Fingers.Length; n += 3)
            {
                var j = new[] { an.GetBoneTransform(Fingers[n]), an.GetBoneTransform(Fingers[n + 1]), an.GetBoneTransform(Fingers[n + 2]) };
                if (j[0] == null || j[1] == null || j[2] == null) continue;
                Vector3 tipLocal = j[2].InverseTransformPoint(j[2].position + (j[2].position - j[1].position) * 0.8f);
                Vector3 End(int k) => k < 2 ? j[k + 1].position : j[2].TransformPoint(tipLocal);
                for (int k = 0; k < 3; k++)
                {
                    // Сустав, который и так внутри рукояти, сначала разгибаем
                    float bent = 0f;
                    while (bent > -40f && Hit(j[k].position, End(k))) { j[k].rotation = Quaternion.AngleAxis(-5f, axis) * j[k].rotation; bent -= 5f; }
                    while (bent < MaxBend[k])
                    {
                        var was = j[k].rotation;
                        j[k].rotation = Quaternion.AngleAxis(5f, axis) * was;
                        if (Hit(j[k].position, End(k))) { j[k].rotation = was; break; }
                        bent += 5f;
                    }
                }
            }
        }
    }
}
