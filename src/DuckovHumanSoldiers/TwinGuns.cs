using UnityEngine;

namespace DuckovHumanSoldiers
{
    /// <summary>
    /// Парные пушки Roadblock, «Шторма-5», пауков и техники (Стан, 24.12). В игре они висят по бокам тела,
    /// стреляют по очереди. Пара жёстко связана и по ширине как плечи, поэтому солдат носит их как наручные
    /// орудия: середина пары перед грудью, обе кисти и предплечья входят в корпуса сзади.
    /// </summary>
    internal static class TwinGuns
    {
        // Вперёд от плеч и вниз, м (рост модели 1)
        private const float Forward = 0.33f, Down = 0.13f;

        public static bool Is(DuckovItemAgent agent)
        {
            if (agent == null) return false;
            string n = agent.name;
            return n.StartsWith("Agent_Handheld_Spider_") || n.StartsWith("Agent_Handheld_Storm5");
        }

        // Где кисть внутри правого корпуса, в осях пары (левый — зеркально)
        private static Vector3 Hold(DuckovItemAgent agent) =>
            agent.name.StartsWith("Agent_Handheld_Storm5") ? new Vector3(0.41f, 0f, 0.02f) : new Vector3(0.345f, 0f, 0.07f);

        /// <summary>Плечи поперёк прицела: в стойке с автоматом правое отведено назад, и одна пушка уходила за спину</summary>
        public static void Square(Animator an, Transform body)
        {
            var l = an.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            var r = an.GetBoneTransform(HumanBodyBones.RightUpperArm);
            var spine = an.GetBoneTransform(HumanBodyBones.Spine);
            var head = an.GetBoneTransform(HumanBodyBones.Head);
            if (l == null || r == null || spine == null) return;
            Vector3 up = body.up, line = Vector3.ProjectOnPlane(r.position - l.position, up);
            if (line.sqrMagnitude < 1e-6f) return;
            float yaw = Mathf.Clamp(Vector3.SignedAngle(line, body.right, up), -70f, 70f);
            Quaternion look = head != null ? head.rotation : Quaternion.identity;
            spine.rotation = Quaternion.AngleAxis(yaw, up) * spine.rotation;
            if (head != null) head.rotation = look;
        }

        private static readonly HumanBodyBones[] Knuckles =
        {
            HumanBodyBones.RightThumbProximal, HumanBodyBones.RightIndexProximal, HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightRingProximal, HumanBodyBones.RightLittleProximal,
            HumanBodyBones.LeftThumbProximal, HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftLittleProximal
        };

        /// <summary>Кулак шире корпуса, и пальцы торчали сквозь крышку: внутри пушки их не видно, сжимаем</summary>
        public static void HideFingers(Animator an, bool hide)
        {
            if (an == null || !an.isHuman) return;
            foreach (var b in Knuckles) { var t = an.GetBoneTransform(b); if (t != null) t.localScale = Vector3.one * (hide ? 0.3f : 1f); }
        }

        /// <summary>Куда поставить середину пары</summary>
        public static bool Centre(Animator an, Transform body, float scale, out Vector3 pos)
        {
            pos = default;
            var l = an.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            var r = an.GetBoneTransform(HumanBodyBones.RightUpperArm);
            if (l == null || r == null) return false;
            pos = (l.position + r.position) * 0.5f + (body.forward * Forward - body.up * Down) * scale;
            return true;
        }

        /// <summary>Обе руки — в корпуса. Сокет висит на правой кисти и едет за ней, его потом ставят обратно</summary>
        public static void Arms(Animator an, DuckovItemAgent agent, Transform body)
        {
            var t = agent.transform;
            Vector3 h = Hold(agent), right = t.TransformPoint(h), left = t.TransformPoint(new Vector3(-h.x, h.y, h.z));
            Vector3 fwd = t.forward;
            Arm(true, right); Arm(false, left);
            void Arm(bool rightSide, Vector3 target)
            {
                var hand = an.GetBoneTransform(rightSide ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand);
                var middle = an.GetBoneTransform(rightSide ? HumanBodyBones.RightMiddleProximal : HumanBodyBones.LeftMiddleProximal);
                if (hand == null || middle == null) return;
                hand.rotation = Quaternion.FromToRotation(middle.position - hand.position, fwd) * hand.rotation;
                HandsOnGun.Reach(an, rightSide, target, 1f, (-body.up + body.right * (rightSide ? 0.35f : -0.35f)).normalized, 0.85f);
            }
        }
    }
}
