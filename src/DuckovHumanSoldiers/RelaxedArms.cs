using UnityEngine;

namespace DuckovHumanSoldiers
{
    /// <summary>
    /// Все клипы Mixamo у солдата — с винтовкой: даже без оружия руки держат невидимый автомат.
    /// Здесь поверх позы аниматора (в LateUpdate) руки опускаются вдоль тела, локти чуть согнуты,
    /// а при ходьбе руки качаются в противофазе ногам. Сила наложения плавно меняется (weight),
    /// чтобы не было рывка, когда оружие берут в руки или начинается бег с клипами sprint.
    /// </summary>
    internal class RelaxedArms
    {
        private readonly Animator anim;
        private readonly Transform body; // по его осям «вперёд/вправо/вверх»
        private float weight;
        private float swing;

        // Небольшой отвод плеча от тела и сгиб локтя в покое, градусы
        private const float ShoulderOut = 0.12f;
        private const float ElbowBend = 14f;
        private const float MaxSwing = 14f;

        public RelaxedArms(Animator anim, Transform body)
        {
            this.anim = anim;
            this.body = body;
        }

        /// <param name="target">0 — поза аниматора как есть, 1 — руки вниз</param>
        /// <param name="swingWithLegs">качать руками в такт шагам (ходьба)</param>
        /// <param name="snap">сразу, без плавного перехода (появление модели)</param>
        public void Apply(float target, bool swingWithLegs, bool snap = false)
        {
            if (anim == null || !anim.isHuman || body == null) return;
            float dt = Time.deltaTime;
            weight = snap ? target : Mathf.MoveTowards(weight, target, dt * 4f);
            if (weight <= 0.001f) { swing = 0f; return; }

            float swingTarget = swingWithLegs ? LegSwing() : 0f;
            swing = snap ? swingTarget : Mathf.Lerp(swing, swingTarget, 1f - Mathf.Exp(-12f * dt));

            Pose(HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, 1f, -swing);
            Pose(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, -1f, swing);
        }

        private float holdWeight;

        /// <summary>Холодное оружие: правая рука поднята перед собой (плечо вперёд-вниз, предплечье вперёд),
        /// поверх Apply. upperDeg/lowerDeg — угол от «вниз» к «вперёд»</summary>
        public void HoldRightForward(bool on, float upperDeg, float lowerDeg)
        {
            if (anim == null || !anim.isHuman || body == null) return;
            holdWeight = Mathf.MoveTowards(holdWeight, on ? 1f : 0f, Time.deltaTime * 5f);
            if (holdWeight <= 0.001f) return;
            float keep = weight;
            weight = holdWeight;
            Pose(HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, 1f, upperDeg, lowerDeg - upperDeg - ElbowBend);
            weight = keep;
        }

        // Качание: правая нога впереди — правая рука сзади (и наоборот)
        private float LegSwing() => LegSwing(body.forward);

        // dir — по какой оси мерить шаг. С холодным тело смотрит на прицел, а идёт куда угодно:
        // по оси тела шаг боком почти не виден, и рука дёргалась сама по себе (Стан, 22.12) — меряем по ходу
        private float LegSwing(Vector3 dir)
        {
            var hips = anim.GetBoneTransform(HumanBodyBones.Hips);
            var lf = anim.GetBoneTransform(HumanBodyBones.LeftFoot);
            var rf = anim.GetBoneTransform(HumanBodyBones.RightFoot);
            if (hips == null || lf == null || rf == null) return 0f;
            float leg = Mathf.Max(0.1f, hips.position.y - Mathf.Min(lf.position.y, rf.position.y));
            float d = Vector3.Dot(rf.position - lf.position, dir) / leg;
            return Mathf.Clamp(d * 22f, -MaxSwing, MaxSwing);
        }

        private float guardWeight, guardSwing;

        /// <summary>Холодное оружие держит одна правая: левая согнута сбоку от тела, а не лежит на оружии
        /// (клипы с винтовкой держат её на цевье). swingWithLegs — качать в такт шагам</summary>
        public void GuardLeft(bool on, bool swingWithLegs, bool snap = false, Vector3 moveDir = default)
        {
            if (anim == null || !anim.isHuman || body == null) return;
            guardWeight = snap ? (on ? 1f : 0f) : Mathf.MoveTowards(guardWeight, on ? 1f : 0f, Time.deltaTime * 5f);
            if (guardWeight <= 0.001f) { guardSwing = 0f; return; }
            moveDir.y = 0f;
            if (Vector3.Dot(moveDir, body.forward) < 0f) moveDir = -moveDir; // назад: рука против ноги в осях тела
            // Согнутая рука качается меньше прямой, как на бегу; плавнее, чтобы не дёргалась
            float legs = swingWithLegs ? 0.6f * (moveDir.sqrMagnitude > 0.01f ? LegSwing(moveDir.normalized) : LegSwing()) : 0f;
            guardSwing = Mathf.Lerp(guardSwing, legs, 1f - Mathf.Exp(-8f * Time.deltaTime));
            float keep = weight;
            weight = guardWeight;
            Pose(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, -1f, guardSwing - 5f, 55f, 0.22f, 0.3f); // локоть у бока, предплечье вперёд и к животу (Стан, 22.12: рука висела «лишней», потом торчала наружу)
            // Кисть из клипа с винтовкой была вывернута ладонью наружу: ставим её продолжением предплечья,
            // ладонью к телу (Стан, 22.12)
            var lower = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            var hand = anim.GetBoneTransform(HumanBodyBones.LeftHand);
            var mid = anim.GetBoneTransform(HumanBodyBones.LeftMiddleProximal);
            var index = anim.GetBoneTransform(HumanBodyBones.LeftIndexProximal);
            var little = anim.GetBoneTransform(HumanBodyBones.LeftLittleProximal);
            if (lower != null && hand != null && mid != null && index != null && little != null)
            {
                Vector3 f = mid.position - hand.position;
                Vector3 across = Vector3.ProjectOnPlane(index.position - little.position, f);
                Vector3 fore = (hand.position - lower.position).normalized;
                // Предплечье смотрит вперёд: большой палец вверх, ладонь к животу — от мизинца к указательному вверх.
                // Раньше было «вперёд», а при предплечье вперёд это вырождалось и кисть выворачивалась ладонью вверх
                Vector3 wantAcross = Vector3.ProjectOnPlane(body.up, fore);
                if (f.sqrMagnitude > 1e-8f && across.sqrMagnitude > 1e-8f && wantAcross.sqrMagnitude > 1e-6f)
                {
                    Quaternion want = Quaternion.LookRotation(fore, wantAcross) * Quaternion.Inverse(Quaternion.LookRotation(f, across)) * hand.rotation;
                    hand.rotation = Quaternion.Slerp(hand.rotation, want, guardWeight);
                }
            }
            weight = keep;
        }

        private void Pose(HumanBodyBones upperId, HumanBodyBones lowerId, HumanBodyBones handId, float side, float swingDeg, float extraElbow = 0f, float shoulderOut = ShoulderOut, float forearmIn = 0f)
        {
            var upper = anim.GetBoneTransform(upperId);
            var lower = anim.GetBoneTransform(lowerId);
            var hand = anim.GetBoneTransform(handId);
            if (upper == null || lower == null || hand == null) return;

            Vector3 up = body.up, fwd = body.forward, right = body.right * side;

            // Куда должны смотреть плечо и предплечье
            float a = swingDeg * Mathf.Deg2Rad;
            Vector3 upperDir = (-up * Mathf.Cos(a) + fwd * Mathf.Sin(a) + right * shoulderOut).normalized;
            // Рука впереди сгибается в локте сильнее, как при обычной ходьбе
            float b = (swingDeg + ElbowBend + (extraElbow != 0f ? extraElbow : Mathf.Max(0f, swingDeg) * 0.6f)) * Mathf.Deg2Rad;
            Vector3 lowerDir = (-up * Mathf.Cos(b) + fwd * Mathf.Sin(b) + right * (shoulderOut * 0.5f - forearmIn)).normalized;

            // Ось сгиба локтя в позе аниматора: по ней доворачиваем плечо вокруг его оси,
            // чтобы локоть гнулся вперёд, а не вбок
            Vector3 curUpper = lower.position - upper.position;
            Vector3 curLower = hand.position - lower.position;
            if (curUpper.sqrMagnitude < 1e-6f || curLower.sqrMagnitude < 1e-6f) return;
            Vector3 hinge = Vector3.Cross(curUpper.normalized, curLower.normalized);

            Quaternion q = Quaternion.FromToRotation(curUpper, upperDir);
            float hingeLen = hinge.magnitude;
            if (hingeLen > 0.2f)
            {
                Vector3 h = q * (hinge / hingeLen);
                Vector3 want = Vector3.Cross(upperDir, lowerDir);
                Vector3 hp = Vector3.ProjectOnPlane(h, upperDir);
                Vector3 wp = Vector3.ProjectOnPlane(want, upperDir);
                if (hp.sqrMagnitude > 1e-4f && wp.sqrMagnitude > 1e-4f)
                    q = Quaternion.AngleAxis(Vector3.SignedAngle(hp, wp, upperDir), upperDir) * q;
            }
            upper.rotation = Quaternion.Slerp(Quaternion.identity, q, weight) * upper.rotation;

            curLower = hand.position - lower.position;
            Quaternion q2 = Quaternion.FromToRotation(curLower, lowerDir);
            lower.rotation = Quaternion.Slerp(Quaternion.identity, q2, weight) * lower.rotation;
        }
    }
}
