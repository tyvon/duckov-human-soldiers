using UnityEngine;

namespace DuckovHumanSoldiers
{
    /// <summary>
    /// Коробка с лутом убитого врага. Игра рисует её «жареной уткой»; мод прячет эту модель,
    /// а лежащий солдат становится телом, которое лутают (сама коробка и её лут не меняются).
    /// </summary>
    internal static class DeathLoot
    {
        private const string Tag = "[DuckovHumanSoldiers] ";
        private static bool loggedName;

        /// <summary>Коробка, которую игра только что создала на месте смерти, или null.</summary>
        public static InteractableLootbox Find(CharacterMainControl ch)
        {
            // Игра ставит коробку в transform.position + up*0.1 до события Health.OnDead
            Vector3 pos = ch.transform.position + Vector3.up * 0.1f;
            string prefabName = ch.deadLootBoxPrefab != null ? ch.deadLootBoxPrefab.name : null;

            InteractableLootbox best = null;
            float bestDist = 0.5f;
            foreach (var box in Object.FindObjectsByType<InteractableLootbox>(FindObjectsSortMode.None))
            {
                if (box == null) continue;
                if (prefabName != null && !box.name.StartsWith(prefabName)) continue;
                float d = Vector3.Distance(box.transform.position, pos);
                if (d < bestDist) { bestDist = d; best = box; }
            }
            if (best != null && !loggedName)
            {
                loggedName = true;
                Debug.Log(Tag + "коробка убитого врага: " + best.name + " → тело солдата");
            }
            return best;
        }

        /// <summary>Спрятать модель «жареной утки», не трогая коллайдеры и лут.</summary>
        public static void HideModel(InteractableLootbox box)
        {
            foreach (var r in box.GetComponentsInChildren<Renderer>(true))
                if (r is MeshRenderer || r is SkinnedMeshRenderer) r.enabled = false;
        }
    }

    /// <summary>Тело: после анимации смерти аниматор выключается, поза застывает (экономит кадр).</summary>
    internal class CorpseFreeze : MonoBehaviour
    {
        public Animator Animator;
        public float FreezeAt;

        private void Update()
        {
            if (Time.time < FreezeAt) return;
            if (Animator != null) Animator.enabled = false;
            Destroy(this);
        }
    }

    /// <summary>
    /// Тело, которое игрок поднял (игра вешает коробку с лутом перед грудью несущего, в той же позе):
    /// пока несут — поза «на плече» (CarryPose) у правого плеча несущего; положили — прежняя поза лёжа.
    /// </summary>
    [DefaultExecutionOrder(100)] // после SkinController: плечо несущего уже на месте
    internal class CorpseCarry : MonoBehaviour
    {
        /// <summary>Тело обвисло на плече (HangPose); false — прежний вид (CarryPose). config.ini: carryHang</summary>
        public static bool Hang = true;
        private HangPose hang;
        public Animator Animator;
        private HumanPoseHandler handler;
        private Transform[] bones;
        private Quaternion[] savedRot;
        private Vector3[] savedPos;
        private Vector3 savedLocalPos;
        private Quaternion savedLocalRot;
        private bool carried;

        private void LateUpdate()
        {
            if (Animator == null || transform.parent == null) return;
            var carrier = transform.parent.GetComponentInParent<CharacterMainControl>();
            if (carrier != null && !carried) StartCarry();
            else if (carrier == null && carried) StopCarry();
            if (!carried || carrier == null) return;

            Vector3 top; Vector3 fwd = carrier.characterModel != null ? carrier.characterModel.transform.forward : carrier.transform.forward;
            var sc = carrier.characterModel != null ? carrier.characterModel.GetComponent<SkinController>() : null;
            var shoulder = sc != null ? sc.Bone(HumanBodyBones.RightUpperArm) : null;
            var chest = sc != null ? sc.Bone(HumanBodyBones.UpperChest) ?? sc.Bone(HumanBodyBones.Chest) : null;
            if (shoulder != null)
            {
                float h = chest != null ? Mathf.Abs(shoulder.position.y - chest.position.y) : 0.1f;
                top = shoulder.position + Vector3.up * Mathf.Max(0.08f, h * 0.8f);
            }
            else top = carrier.transform.position + Vector3.up * 1.4f;
            if (Hang && handler != null)
            {
                if (hang == null) hang = new HangPose();
                if (!hang.Ready) hang.Build(transform, Animator, handler);
                // Без оружия солдат повёрнут по ходу, а не как утка: берём разворот его тела
                hang.Place(transform, top, sc != null ? sc.BodyForward : fwd);
                return;
            }
            if (hang != null) { hang = null; if (handler != null) CarryPose.Apply(handler); } // примерка: вернули прежний вид
            CarryPose.Place(transform, Animator, top, fwd, Vector3.Cross(Vector3.up, fwd));
        }

        private void StartCarry()
        {
            carried = true;
            Animator.enabled = false;
            var freeze = GetComponent<CorpseFreeze>();
            if (freeze != null) Destroy(freeze);
            bones = Animator.GetComponentsInChildren<Transform>(true);
            savedRot = new Quaternion[bones.Length];
            savedPos = new Vector3[bones.Length];
            for (int i = 0; i < bones.Length; i++) { savedRot[i] = bones[i].localRotation; savedPos[i] = bones[i].localPosition; }
            savedLocalPos = transform.localPosition;
            savedLocalRot = transform.localRotation;
            if (handler == null && Animator.avatar != null && Animator.avatar.isHuman)
                handler = new HumanPoseHandler(Animator.avatar, Animator.transform);
            hang = null;
            if (handler != null) CarryPose.Apply(handler);
        }

        private void StopCarry()
        {
            carried = false;
            if (bones != null)
                for (int i = 0; i < bones.Length; i++)
                    if (bones[i] != null) { bones[i].localRotation = savedRot[i]; bones[i].localPosition = savedPos[i]; }
            transform.localPosition = savedLocalPos;
            transform.localRotation = savedLocalRot;
        }

        private void OnDestroy() => handler?.Dispose();
    }
}
