using System.Collections.Generic;
using UnityEngine;

namespace DuckovHumanSoldiers
{
    /// <summary>
    /// Утка-NPC без персонажа (продавцы, квестодатели, качок на базе): это просто CharacterModel
    /// в сцене рядом с интерактивным объектом. Продавцы магазинов и лодочник — ещё проще, одна анимированная
    /// утка без CharacterModel (тогда root — её корень). Солдат ставится на её место и стоит в стойке,
    /// утиные рендеры прячутся. Торговля и квесты не трогаются.
    /// </summary>
    internal class NpcSkin : MonoBehaviour
    {
        private GameObject instance;
        private readonly List<Renderer> hidden = new List<Renderer>();
        private float nextHide, bornAt;
        private RelaxedArms arms;

        public GameObject Instance => instance;
        /// <summary>Кто это (для лога и проверочных снимков)</summary>
        public string Who { get; internal set; }

        public static NpcSkin Attach(Transform root, GameObject prefab, float scale, int layer)
        {
            var c = root.gameObject.AddComponent<NpcSkin>();
            c.instance = Instantiate(prefab, root, false);
            c.instance.name = "DuckovHumanSoldiersNpc";
            c.instance.transform.localScale = Vector3.one * scale;
            SetLayer(c.instance.transform, layer);
            var anim = c.instance.GetComponentInChildren<Animator>();
            if (anim != null)
            {
                anim.applyRootMotion = false;
                anim.Play(0, 0, Random.value); // разные NPC не дышат в такт
                // Новый бандл: слои стойки без оружия; старый — руки опускает RelaxedArms
                int stand = anim.GetLayerIndex("Unarmed"), armsL = anim.GetLayerIndex("UnarmedArms");
                if (stand > 0)
                {
                    anim.SetLayerWeight(stand, 1f);
                    if (armsL > 0) anim.SetLayerWeight(armsL, 1f);
                }
                else c.arms = new RelaxedArms(anim, c.instance.transform);
            }
            c.bornAt = Time.unscaledTime;
            c.Hide();
            return c;
        }

        public void Detach()
        {
            foreach (var r in hidden)
                if (r != null) r.enabled = true;
            if (instance != null) Destroy(instance);
            Destroy(this);
        }

        private void LateUpdate()
        {
            // Продавцы и квестодатели без оружия: руки вдоль тела, а не на невидимом автомате
            if (instance != null) arms?.Apply(1f, false, true);
            if (instance == null || Time.unscaledTime < nextHide) return;
            // Первые секунды игра ещё собирает лицо и одежду утки: прячем каждый кадр
            if (Time.unscaledTime - bornAt > 2f) nextHide = Time.unscaledTime + 1f;
            Hide();
        }

        private void Hide()
        {
            var instT = instance.transform;
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
                if (!r.enabled || r.transform.IsChildOf(instT)) continue;
                r.enabled = false;
                hidden.Add(r);
            }
        }

        private static void SetLayer(Transform t, int layer)
        {
            t.gameObject.layer = layer;
            for (int i = 0; i < t.childCount; i++) SetLayer(t.GetChild(i), layer);
        }
    }
}
