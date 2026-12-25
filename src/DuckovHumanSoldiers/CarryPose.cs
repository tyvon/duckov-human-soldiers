using UnityEngine;

namespace DuckovHumanSoldiers
{
    /// <summary>
    /// Поза тела «на плече» (пожарный перенос): тело сложено в поясе, живот на правом плече несущего,
    /// голова и руки свисают за спиной, ноги спереди. Без анимаций: мышцы гуманоида задаются напрямую.
    /// Этот же код (копия) проверяется в Unity: unity/Assets/Editor/ZzArmsTest/CarryShot.cs
    /// </summary>
    internal static class CarryPose
    {
        public static float SpineBend = -0.7f, HipFlex = -0.9f, KneeStretch = 0.6f, ArmDown = 0.7f, ArmFront = -0.2f, ElbowStretch = 0.7f, HeadNod = 0.3f, TorsoBack = 0.25f;

        public static void Apply(HumanPoseHandler h)
        {
            var pose = new HumanPose();
            h.GetHumanPose(ref pose);
            var m = pose.muscles;
            for (int i = 0; i < m.Length; i++) m[i] = 0f;
            for (int i = 0; i < HumanTrait.MuscleCount; i++)
            {
                string n = HumanTrait.MuscleName[i];
                if (n == "Spine Front-Back" || n == "Chest Front-Back" || n == "UpperChest Front-Back") m[i] = SpineBend;
                else if (n.EndsWith("Upper Leg Front-Back")) m[i] = HipFlex;
                else if (n.EndsWith("Lower Leg Stretch")) m[i] = KneeStretch;
                else if (n.EndsWith("Arm Down-Up")) m[i] = ArmDown;
                else if (n.EndsWith("Arm Front-Back") && !n.Contains("Fore")) m[i] = ArmFront;
                else if (n.EndsWith("Forearm Stretch")) m[i] = ElbowStretch;
                else if (n == "Neck Nod Down-Up" || n == "Head Nod Down-Up") m[i] = HeadNod;
                else if (n.Contains("Stretched") || n.Contains("Spread")) m[i] = 0.3f; // пальцы расслаблены
            }
            pose.bodyPosition = new Vector3(0f, 1f, 0f);
            pose.bodyRotation = Quaternion.identity;
            h.SetHumanPose(ref pose);
        }

        /// <summary>Поставить тело (корень body) так, чтобы таз лёг на плечо, туловище свисало за спину.</summary>
        public static void Place(Transform body, Animator a, Vector3 shoulderTop, Vector3 carrierForward, Vector3 carrierRight)
        {
            var hips = a.GetBoneTransform(HumanBodyBones.Hips);
            var head = a.GetBoneTransform(HumanBodyBones.Head);
            var lf = a.GetBoneTransform(HumanBodyBones.LeftFoot);
            var rf = a.GetBoneTransform(HumanBodyBones.RightFoot);
            if (hips == null || head == null || lf == null || rf == null) return;
            Vector3 t = (head.position - hips.position).normalized;
            Vector3 l = ((lf.position + rf.position) * 0.5f - hips.position).normalized;
            Vector3 fwd = carrierForward; fwd.y = 0f; fwd.Normalize();
            // Туловище свисает за спиной почти отвесно, ноги — вперёд-вниз перед грудью, сгиб — на плече
            Vector3 wantT = (Vector3.down - fwd * TorsoBack).normalized;
            Quaternion r1 = Quaternion.FromToRotation(t, wantT);
            if (Vector3.Dot(t, wantT) < -0.99f) r1 = Quaternion.AngleAxis(180f, Vector3.Cross(fwd, Vector3.up)) * Quaternion.FromToRotation(t, -wantT);
            Vector3 l1 = r1 * l;
            Vector3 lp = Vector3.ProjectOnPlane(l1, wantT), fp = Vector3.ProjectOnPlane(fwd, wantT);
            Quaternion r2 = (lp.sqrMagnitude > 1e-6f && fp.sqrMagnitude > 1e-6f) ? Quaternion.AngleAxis(Vector3.SignedAngle(lp, fp, wantT), wantT) : Quaternion.identity; // только вокруг туловища (FromTo на 180° мог перевернуть)
            body.rotation = r2 * r1 * body.rotation;
            // Точка сгиба (чуть ниже таза, у живота) — на плечо
            Vector3 belly = hips.position + Vector3.down * (0.1f * body.lossyScale.y);
            body.position += shoulderTop - belly;
        }
    }
}
