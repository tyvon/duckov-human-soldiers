using UnityEngine;

namespace DuckovHumanSoldiers
{
    /// <summary>
    /// Магическая рука боссов Blue и Red (Стан, 24.12): в игре это рука самого босса — крылья у этих уток
    /// выключены. Поэтому солдат её не держит, как автомат, а носит вместо правой: плечевой конец сидит
    /// в плечевом суставе, своя правая рука на это время сжата в сустав. Модель — цельная фигура, надеть
    /// её поверх рукава нельзя.
    /// </summary>
    internal class MagicArm
    {
        // Середина плечевого конца в осях предмета: чуть глубже края, чтобы срез прятался в плече
        private static readonly Vector3 Stump = new Vector3(0f, 0.06f, -0.5f);

        // Клочья рукава у сустава торчали сквозь руку: сжатую руку убираем внутрь груди, магическую — чуть наружу (м, рост модели 1)
        private const float Tuck = 0.1f, Outward = 0.025f;

        private Transform upper, socket, home, bodyT;
        private Vector3 armScale, armPos;
        private bool on;

        public bool On => on;

        /// <summary>По модели в руках, а не по врагу: рука встанет всем, у кого это оружие</summary>
        public static bool Is(DuckovItemAgent agent)
        {
            if (agent == null) return false;
            string n = agent.name;
            return n.StartsWith("Agent_Handheld_Blue") || n.StartsWith("Agent_Handheld_Red");
        }

        /// <summary>Спрятать или вернуть свою правую руку. Сокет оружия на это время висит на теле, а не на сжатой кисти</summary>
        public void Set(bool want, Animator an, Transform body, Transform weaponSocket)
        {
            if (want == on) return;
            if (want)
            {
                upper = an != null && an.isHuman ? an.GetBoneTransform(HumanBodyBones.RightUpperArm) : null;
                if (upper == null || weaponSocket == null) return;
                socket = weaponSocket;
                home = socket.parent;
                armScale = upper.localScale;
                armPos = upper.localPosition;
                bodyT = body;
                socket.SetParent(body, false);
                upper.localScale = armScale * 0.001f;
            }
            else
            {
                if (upper != null) { upper.localScale = armScale; upper.localPosition = armPos; }
                if (socket != null && home != null) { socket.SetParent(home, false); socket.localPosition = Vector3.zero; }
            }
            on = want;
        }

        /// <summary>Плечевой конец — в плечевой сустав; поворот не меняется</summary>
        public void Stick(DuckovItemAgent agent)
        {
            if (!on || agent == null || upper == null) return;
            Vector3 joint = upper.parent.TransformPoint(armPos), right = bodyT.right * bodyT.lossyScale.x;
            upper.position = joint - right * Tuck;
            socket.position += joint + right * Outward - agent.transform.TransformPoint(Stump);
        }
    }
}
