using UnityEngine;

namespace DuckovHumanSoldiers
{
    /// <summary>
    /// Кисти на оружии. Оружие стоит там, где его ставит наведение (его не трогаем: прицел, лазер
    /// и пули считаются от дульного среза), а руки дотягиваются до него двухзвенным IK:
    /// правая ладонь — на пистолетную рукоять (начало модели оружия: там же её держит утка),
    /// указательный палец тогда ложится у спуска; левая ладонь — под цевьё.
    /// Поворот кистей остаётся от анимации, двигаются плечо и локоть.
    /// </summary>
    internal static class HandsOnGun
    {
        /// <summary>Двухзвенный IK: ладонь (точка между кистью и основанием среднего пальца) в target.
        /// Локоть остаётся с той же стороны, что в позе анимации.</summary>
        public static void Reach(Animator anim, bool right, Vector3 target, float weight, Vector3 poleBias = default, float poleBiasWeight = 0f)
        {
            if (weight <= 0.001f) return;
            var upper = anim.GetBoneTransform(right ? HumanBodyBones.RightUpperArm : HumanBodyBones.LeftUpperArm);
            var lower = anim.GetBoneTransform(right ? HumanBodyBones.RightLowerArm : HumanBodyBones.LeftLowerArm);
            var hand = anim.GetBoneTransform(right ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand);
            var middle = anim.GetBoneTransform(right ? HumanBodyBones.RightMiddleProximal : HumanBodyBones.LeftMiddleProximal);
            if (upper == null || lower == null || hand == null || middle == null) return;
            Quaternion handRot = hand.rotation;
            Vector3 palmOff = (middle.position - hand.position) * 0.55f;
            Vector3 start = hand.position + palmOff;
            target = Vector3.Lerp(start, target, weight);
            Vector3 t = target - palmOff; // куда поставить сам сустав кисти

            Vector3 a = upper.position, b = lower.position, c = hand.position;
            float la = (b - a).magnitude, lb = (c - b).magnitude;
            if (la < 1e-4f || lb < 1e-4f) return;
            Vector3 toT = t - a;
            float d = Mathf.Clamp(toT.magnitude, Mathf.Abs(la - lb) + 1e-3f, la + lb - 1e-3f);
            Vector3 dir = toT.normalized;
            Vector3 pole = Vector3.ProjectOnPlane(b - a, dir);
            if (pole.sqrMagnitude < 1e-6f) pole = Vector3.ProjectOnPlane(Vector3.down, dir);
            pole.Normalize();
            // Локоть можно увести в сторону poleBias (например, вниз), сохранив изгиб
            if (poleBiasWeight > 0f)
            {
                Vector3 pb = Vector3.ProjectOnPlane(poleBias, dir);
                if (pb.sqrMagnitude > 1e-6f) pole = Vector3.Slerp(pole, pb.normalized, Mathf.Clamp01(poleBiasWeight)).normalized;
            }
            float cos = Mathf.Clamp((la * la + d * d - lb * lb) / (2f * la * d), -1f, 1f);
            Vector3 elbow = a + dir * (la * cos) + pole * (la * Mathf.Sqrt(1f - cos * cos));
            upper.rotation = Quaternion.FromToRotation(b - a, elbow - a) * upper.rotation;
            Vector3 t2 = a + dir * d;
            lower.rotation = Quaternion.FromToRotation(hand.position - lower.position, t2 - lower.position) * lower.rotation;
            hand.rotation = handRot;
        }
    }
}
