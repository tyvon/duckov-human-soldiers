using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace DuckovHumanSoldiers
{
    /// <summary>
    /// Тело перекинуто через плечо и обвисло (carryHang = true; Стан одобрил 24.12): живот на правом плече,
    /// голова и руки свисают за спиной несущего, ноги — перед грудью. Прежний вид — CarryPose (carryHang = false).
    /// Поза строится один раз по направлениям костей, дальше тело только ставится на плечо.
    /// </summary>
    internal class HangPose
    {
        // Направления костей в осях несущего: x — вправо, y — вверх, z — вперёд. Длины — в метрах при росте 1
        private static readonly Dictionary<string, Vector3> P = Defaults();

        private static Dictionary<string, Vector3> Defaults() => new Dictionary<string, Vector3>
        {
            ["at"] = new Vector3(0.10f, 0.04f, 0.09f),      // таз относительно верха плеча
            ["hips"] = new Vector3(0f, 0.15f, -1f),
            ["spine"] = new Vector3(0f, -0.25f, -1f),
            ["chest"] = new Vector3(0f, -0.8f, -0.7f),
            ["upper"] = new Vector3(0f, -1f, -0.25f),
            ["neck"] = new Vector3(0.05f, -1f, 0.05f),
            ["armL"] = new Vector3(-0.12f, -1f, 0.05f),     // левая рука тела — справа у несущего
            ["foreL"] = new Vector3(0.02f, -1f, 0.12f),
            ["armR"] = new Vector3(0.08f, -1f, -0.05f),
            ["foreR"] = new Vector3(-0.05f, -1f, 0.1f),
            ["legL"] = new Vector3(0.05f, -1f, 0.38f),
            ["shinL"] = new Vector3(0f, -1f, 0.12f),
            ["legR"] = new Vector3(-0.03f, -1f, 0.5f),
            ["shinR"] = new Vector3(0f, -1f, 0f),
            ["foot"] = new Vector3(0f, -1f, -0.45f),
        };

        private Quaternion rot;    // поворот тела, когда несущий смотрит по +Z
        private Vector3 hipsToRoot; // от таза до корня тела, там же
        public bool Ready { get; private set; }

        public void Build(Transform body, Animator a, HumanPoseHandler h)
        {
            Ready = true;
            Relax(h);
            var hips = a.GetBoneTransform(HumanBodyBones.Hips);
            var lu = a.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
            var ru = a.GetBoneTransform(HumanBodyBones.RightUpperLeg);
            var neck = a.GetBoneTransform(HumanBodyBones.Neck) ?? a.GetBoneTransform(HumanBodyBones.Head);
            // Таз: спиной вверх, головой назад
            Vector3 up = neck.position - hips.position, fwd = Vector3.Cross(ru.position - lu.position, up);
            Vector3 wantUp = P["hips"].normalized;
            body.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(Vector3.down, wantUp), wantUp)
                            * Quaternion.Inverse(Quaternion.LookRotation(Vector3.ProjectOnPlane(fwd, up), up)) * body.rotation;

            var spine = a.GetBoneTransform(HumanBodyBones.Spine);
            var chest = a.GetBoneTransform(HumanBodyBones.Chest);
            var upper = a.GetBoneTransform(HumanBodyBones.UpperChest);
            Aim(spine, chest ?? upper ?? neck, "spine");
            if (chest != null) Aim(chest, upper ?? neck, upper != null ? "chest" : "upper");
            if (upper != null) Aim(upper, neck, "upper");
            Aim(a.GetBoneTransform(HumanBodyBones.Neck), a.GetBoneTransform(HumanBodyBones.Head), "neck");
            Limb(a, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, "armL", "foreL");
            Limb(a, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, "armR", "foreR");
            Limb(a, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, "legL", "shinL");
            Limb(a, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, "legR", "shinR");
            Aim(a.GetBoneTransform(HumanBodyBones.LeftFoot), a.GetBoneTransform(HumanBodyBones.LeftToes), "foot");
            Aim(a.GetBoneTransform(HumanBodyBones.RightFoot), a.GetBoneTransform(HumanBodyBones.RightToes), "foot");

            rot = body.rotation;
            hipsToRoot = body.position - hips.position;
        }

        /// <summary>Каждый кадр: положить на плечо</summary>
        public void Place(Transform body, Vector3 shoulderTop, Vector3 forward)
        {
            forward.y = 0f;
            if (forward.sqrMagnitude < 1e-4f) return;
            var q = Quaternion.LookRotation(forward);
            body.rotation = q * rot;
            body.position = shoulderTop + q * (P["at"] * body.lossyScale.y + hipsToRoot);
        }

        private static void Limb(Animator a, HumanBodyBones b0, HumanBodyBones b1, HumanBodyBones b2, string d0, string d1)
        {
            Aim(a.GetBoneTransform(b0), a.GetBoneTransform(b1), d0);
            Aim(a.GetBoneTransform(b1), a.GetBoneTransform(b2), d1);
        }

        private static void Aim(Transform bone, Transform child, string dir)
        {
            if (bone == null || child == null) return;
            bone.rotation = Quaternion.FromToRotation(child.position - bone.position, P[dir]) * bone.rotation;
        }

        /// <summary>Расслабленная прямая поза: от неё кости поворачиваются с меньшим скручиванием</summary>
        private static void Relax(HumanPoseHandler h)
        {
            var pose = new HumanPose();
            h.GetHumanPose(ref pose);
            for (int i = 0; i < pose.muscles.Length; i++)
            {
                string n = HumanTrait.MuscleName[i];
                pose.muscles[i] = n.EndsWith("Lower Leg Stretch") ? 0.9f
                    : n.EndsWith("Upper Leg Front-Back") ? 0.3f
                    : n.EndsWith("Shoulder Down-Up") ? 0.5f
                    : n.EndsWith("Arm Down-Up") ? 0.9f
                    : n.EndsWith("Forearm Stretch") ? 0.9f
                    : n.Contains("Stretched") ? 0.2f : 0f;
            }
            pose.bodyPosition = Vector3.up;
            pose.bodyRotation = Quaternion.identity;
            h.SetHumanPose(ref pose);
        }
    }
}
