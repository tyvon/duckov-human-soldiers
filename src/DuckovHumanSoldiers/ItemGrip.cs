using UnityEngine;

namespace DuckovHumanSoldiers
{
    /// <summary>
    /// Обычные предметы в правой руке солдата (Стан, 24.12): баскетбольный мяч лежит на ладони, камень —
    /// в согнутых пальцах, фонарик и казу — в кулаке. Раньше мод держал их как автомат: предметы вдвое
    /// больше настоящих висели рядом с кистью. Уменьшаются только сами модели: свет фонарика прежний.
    /// </summary>
    internal static class ItemGrip
    {
        public enum Kind { None, Ball, Stone, Flashlight, Kazoo, Icon }

        public static Kind KindOf(DuckovItemAgent agent)
        {
            if (agent == null || agent.Item == null) return Kind.None;
            switch (agent.Item.name.Replace("(Clone)", "").Trim())
            {
                case "Basketball": return Kind.Ball;
                case "Stone": return Kind.Stone;
                case "Flashlight": return Kind.Flashlight;
                case "Kazoo": return Kind.Kazoo;
                default: return IconGrip.Is(agent) ? Kind.Icon : Kind.None;
            }
        }

        // Размер к модели игры: мяч 50 → 30 см, камень 27 → 13, фонарик 48 → 26, казу 47 → 22 (настоящее 15 тонуло в кулаке).
        // Солдат выше настоящего человека в 1,25 раза, и предметы — настоящие × 1,25
        private static float SizeOf(Kind k) => k == Kind.Ball ? 0.6f : k == Kind.Stone ? 0.5f : k == Kind.Flashlight ? 0.55f : 0.48f;

        /// <summary>Уменьшить модель предмета, не трогая свет и частицы. Один раз на каждый взятый предмет</summary>
        public static void Resize(DuckovItemAgent agent, Kind kind)
        {
            float k = SizeOf(kind);
            foreach (var mf in agent.GetComponentsInChildren<MeshFilter>(true))
            {
                var t = mf.transform;
                if (mf.sharedMesh == null || t.parent != agent.transform || t.name.Contains("Light") && !t.name.StartsWith("Flashlight")) continue;
                t.localPosition *= k;
                t.localScale *= k;
            }
        }

        /// <summary>Ставит правую руку и возвращает место предмета. aim — куда предмет повёрнут игрой (луч фонарика)</summary>
        public static bool Place(Animator an, Kind kind, Transform body, float scale, float unit, float wristMax, Quaternion aim, out Vector3 pos, out Quaternion rot)
        {
            float k = SizeOf(kind) * unit;
            if (kind == Kind.Flashlight || kind == Kind.Kazoo)
            {
                bool torch = kind == Kind.Flashlight;
                Vector3 dir = torch ? aim * Vector3.forward : (body.forward * 0.8f + body.up * 0.6f - body.right * 0.15f).normalized;
                Vector3 side = Vector3.ProjectOnPlane(-body.up, dir);
                if (side.sqrMagnitude < 1e-6f) side = Vector3.ProjectOnPlane(body.forward, dir);
                Quaternion rest = Quaternion.LookRotation(side.normalized, dir);
                var h = new MeleeGrip.Handle { Half = Vector2.one * ((torch ? 0.061f : 0.038f) * k), Measured = true };
                if (!MeleeGrip.Place(an, rest, Quaternion.identity, h, scale, torch ? Mathf.Max(wristMax, 80f) : wristMax, body, out pos, out rot)) return false;
                if (torch) ThumbAround(an, pos, dir, h.Half.x + MeleeGrip.FingerThick * scale);
                rot = torch ? aim : rest * Quaternion.FromToRotation(KazooAxis, Vector3.up);
                // Точка модели в середине кулака: рукоять фонарика; узкий конец казу (мундштук вперёд-вверх)
                pos -= rot * ((torch ? new Vector3(0f, 0.041f, 0.03f) : KazooCenter - KazooAxis * 0.13f) * k);
                return true;
            }
            bool ball = kind == Kind.Ball;
            // Полуоси предмета; у камня плоская сторона (−Y модели) лежит на ладони
            return Cup(an, ball, body, scale, (ball ? Vector3.one * 0.25f : new Vector3(0.134f, 0.089f, 0.134f)) * k, ball ? Vector3.zero : new Vector3(0f, 0.024f * k, 0f), out pos, out rot);
        }

        /// <summary>Большой палец по кругу вокруг толстой рукояти, навстречу остальным</summary>
        internal static void ThumbAround(Animator an, Vector3 center, Vector3 axis, float radius)
        {
            var hand = an.GetBoneTransform(HumanBodyBones.RightHand);
            var mid = an.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
            var th = new[] { an.GetBoneTransform(HumanBodyBones.RightThumbProximal), an.GetBoneTransform(HumanBodyBones.RightThumbIntermediate), an.GetBoneTransform(HumanBodyBones.RightThumbDistal) };
            if (hand == null || mid == null || th[0] == null || th[1] == null || th[2] == null) return;
            Vector3 tip = th[2].InverseTransformDirection(th[2].position - th[1].position);
            for (int i = 0; i < 3; i++)
            {
                Vector3 now = i < 2 ? th[i + 1].position - th[i].position : th[2].TransformDirection(tip);
                // Касательная к рукояти в этом суставе, от запястья в сторону ладони; дальше от рукояти — ближе к ней
                Vector3 r = Vector3.ProjectOnPlane(th[i].position - center, axis);
                Vector3 along = Vector3.Cross(axis, r).normalized;
                Vector3 palmSide = Vector3.ProjectOnPlane(center - hand.position, axis);
                if (i == 0 ? Vector3.Dot(along, palmSide) < 0f : Vector3.Dot(along, th[i].position - th[i - 1].position) < 0f) along = -along;
                float over = Mathf.Clamp(r.magnitude / Mathf.Max(1e-3f, radius) - 1f, -0.5f, 0.8f);
                Vector3 d = along - r.normalized * (over + 0.35f * (i == 2 ? 1f : 0f)) + axis * 0.2f;
                th[i].rotation = Quaternion.FromToRotation(now, d) * th[i].rotation;
            }
        }

        // Казу в префабе лежит наискосок: ось трубки (к широкому концу, который берут в рот) и её середина
        private static readonly Vector3 KazooAxis = new Vector3(-0.6555f, 0.7183f, 0.2331f).normalized;
        private static readonly Vector3 KazooCenter = new Vector3(-0.0724f, 0.0805f, 0.0595f);

        /// <summary>Мяч и камень: рука перед собой, предмет на ладони, пальцы ложатся на его поверхность</summary>
        internal static bool Cup(Animator an, bool ball, Transform body, float scale, Vector3 half, Vector3 mc, out Vector3 pos, out Quaternion rot, float forward = 0f, float thumb = 60f, float seat = 0f)
        {
            pos = default; rot = default;
            var upper = an.GetBoneTransform(HumanBodyBones.RightUpperArm);
            var lower = an.GetBoneTransform(HumanBodyBones.RightLowerArm);
            var hand = an.GetBoneTransform(HumanBodyBones.RightHand);
            var mid = an.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
            var mid2 = an.GetBoneTransform(HumanBodyBones.RightMiddleIntermediate);
            var idx = an.GetBoneTransform(HumanBodyBones.RightIndexProximal);
            var lit = an.GetBoneTransform(HumanBodyBones.RightLittleProximal);
            if (upper == null || lower == null || hand == null || mid == null || mid2 == null || idx == null || lit == null) return false;

            Vector3 fwd = body.forward, up = body.up, right = body.right;
            // Куда смотрят пальцы и ладонь: мяч — на раскрытой ладони, камень — ладонь вверх и к себе
            Vector3 wantF = (ball ? fwd * 0.9f - right * 0.3f : fwd * 0.9f - right * 0.25f + up * 0.1f).normalized;
            Vector3 wantP = Vector3.ProjectOnPlane(ball ? up : up * 0.75f - right * 0.6f, wantF).normalized;

            Vector3 f = (mid.position - hand.position).normalized;
            Vector3 across = Vector3.ProjectOnPlane(idx.position - lit.position, f).normalized;
            Vector3 palm = Vector3.Cross(across, f);
            if (Vector3.Dot(palm, mid2.position - mid.position) < 0f) palm = -palm;
            Quaternion natural = hand.localRotation;
            Vector3 palmLocal = hand.InverseTransformDirection(palm);
            hand.rotation = Quaternion.LookRotation(wantF, wantP) * Quaternion.Inverse(Quaternion.LookRotation(f, palm)) * hand.rotation;

            float arm = (lower.position - upper.position).magnitude + (hand.position - lower.position).magnitude;
            Vector3 to = upper.position + (ball ? fwd * 0.72f - up * 0.45f + right * 0.02f : fwd * 0.62f - up * 0.5f + right * 0.05f) * arm + fwd * (forward * arm);
            HandsOnGun.Reach(an, true, to, 1f, (-up * 0.8f + right * 0.5f).normalized, 0.8f);

            // Разворот ладони вверх делит с кистью предплечье, иначе запястье скручивается
            Quaternion set = hand.rotation;
            Vector3 fore = (hand.position - lower.position).normalized;
            Vector3 was = Vector3.ProjectOnPlane(lower.rotation * natural * palmLocal, fore), now = Vector3.ProjectOnPlane(set * palmLocal, fore);
            if (was.sqrMagnitude > 1e-4f && now.sqrMagnitude > 1e-4f)
                lower.rotation = Quaternion.AngleAxis(Vector3.SignedAngle(was, now, fore) * 0.6f, fore) * lower.rotation;
            hand.rotation = set;

            f = mid.position - hand.position;
            across = Vector3.ProjectOnPlane(idx.position - lit.position, f).normalized;
            Vector3 fn = f.normalized;
            palm = wantP;
            rot = Quaternion.LookRotation(fn, palm);
            Vector3 c = hand.position + f * (ball ? 0.85f : 0.95f) + palm * (MeleeGrip.PalmThick * scale + half.y);
            // seat — середина самой ладони: доля пути от запястья к основаниям пальцев, поперёк — между указательным и мизинцем
            if (seat > 0f) c = hand.position + Vector3.ProjectOnPlane((idx.position + lit.position) * 0.5f - hand.position, palm) * seat + palm * (MeleeGrip.PalmThick * scale + half.y);
            pos = c - rot * mc;

            Quaternion inv = Quaternion.Inverse(rot);
            float skin = MeleeGrip.FingerThick * scale;
            Vector3 e = half + Vector3.one * skin;
            bool Hit(Vector3 a, Vector3 b)
            {
                for (int i = 1; i <= 8; i++)
                {
                    Vector3 p = inv * (Vector3.Lerp(a, b, i / 8f) - c);
                    if (new Vector3(p.x / e.x, p.y / e.y, p.z / e.z).sqrMagnitude < 1f) return true;
                }
                return false;
            }
            // Пальцы: на мяче разведены, потом сгибаются сустав за суставом до поверхности
            Vector3 bend = Vector3.Cross(fn, palm).normalized;
            float outSign = Mathf.Sign(Vector3.Dot(Vector3.Cross(palm, fn), across));
            var fingers = MeleeGrip.Fingers;
            for (int n = 0; n < fingers.Length; n += 3)
            {
                var j = new[] { an.GetBoneTransform(fingers[n]), an.GetBoneTransform(fingers[n + 1]), an.GetBoneTransform(fingers[n + 2]) };
                if (j[0] == null || j[1] == null || j[2] == null) continue;
                if (ball) j[0].rotation = Quaternion.AngleAxis(outSign * (12f - n / 3 * 9f), palm) * j[0].rotation;
                Curl(j, bend, ball ? 45f : 90f);
            }
            var th = new[] { an.GetBoneTransform(HumanBodyBones.RightThumbProximal), an.GetBoneTransform(HumanBodyBones.RightThumbIntermediate), an.GetBoneTransform(HumanBodyBones.RightThumbDistal) };
            if (th[0] != null && th[1] != null && th[2] != null)
            {
                // Большой палец в сторону от ладони и по боку предмета
                Vector3 tip = th[2].InverseTransformDirection(th[2].position - th[1].position);
                Vector3 d = ball ? across * 0.9f + fn * 0.35f : across * 0.8f + fn * 0.2f + palm * 0.4f;
                th[0].rotation = Quaternion.FromToRotation(th[1].position - th[0].position, d) * th[0].rotation;
                th[1].rotation = Quaternion.FromToRotation(th[2].position - th[1].position, d) * th[1].rotation;
                th[2].rotation = Quaternion.FromToRotation(th[2].TransformDirection(tip), d) * th[2].rotation;
                Curl(th, Vector3.Cross(d, c - th[0].position).normalized, thumb);
            }
            return true;

            void Curl(Transform[] j, Vector3 axis, float max)
            {
                Vector3 tipLocal = j[2].InverseTransformPoint(j[2].position + (j[2].position - j[1].position) * 0.8f);
                Vector3 End(int i) => i < 2 ? j[i + 1].position : j[2].TransformPoint(tipLocal);
                for (int i = 0; i < 3; i++)
                {
                    float bent = 0f;
                    while (bent > -60f && Hit(j[i].position, End(i))) { j[i].rotation = Quaternion.AngleAxis(-4f, axis) * j[i].rotation; bent -= 4f; }
                    if (bent < 0f) continue;
                    while (bent < max)
                    {
                        var before = j[i].rotation;
                        j[i].rotation = Quaternion.AngleAxis(4f, axis) * before;
                        if (Hit(j[i].position, End(i))) { j[i].rotation = before; break; }
                        bent += 4f;
                    }
                }
            }
        }
    }
}
