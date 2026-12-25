using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DuckovHumanSoldiers
{
    /// <summary>
    /// Умывальник в комнате игрока на базе больше не предлагает менять внешность (Стан, 23.12).
    /// В сцене Base_SceneV2 это отдельный объект CustomFace: зона, InteractableBase с подписью
    /// UI_Interact_CustomFace и SceneLoaderProxy в комнату с зеркалом (Prologue_Main). Сам умывальник — другие
    /// объекты, они остаются. Объект выключается сразу после загрузки сцены, до Start, поэтому белый значок
    /// даже не создаётся. Больше на него в игре никто не ссылается, задания тоже.
    /// </summary>
    internal static class BaseFaceEditor
    {
        private const string Tag = "[DuckovHumanSoldiers] ";
        private const string BaseScene = "Base_SceneV2", NameKey = "UI_Interact_CustomFace", MirrorRoom = "Prologue_Main";
        private static readonly FieldInfo TargetField = typeof(SceneLoaderProxy).GetField("sceneID", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary>config.ini: hideBaseFaceEditor</summary>
        public static bool On = true;

        /// <summary>Выключенный объект (для теста и чтобы вернуть его, если мод выключат)</summary>
        public static GameObject Hidden { get; private set; }

        public static void Enable()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
            for (int i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isLoaded) OnSceneLoaded(SceneManager.GetSceneAt(i), LoadSceneMode.Additive);
        }

        public static void Disable()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (Hidden != null) Hidden.SetActive(true);
            Hidden = null;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (!On || scene.name != BaseScene) return;
            try
            {
                foreach (var root in scene.GetRootGameObjects())
                    foreach (var it in root.GetComponentsInChildren<InteractableBase>(true))
                    {
                        if (it._overrideInteractNameKey != NameKey) continue;
                        var proxy = it.GetComponent<SceneLoaderProxy>();
                        if (proxy == null || TargetField == null || TargetField.GetValue(proxy) as string != MirrorRoom) continue;
                        it.gameObject.SetActive(false);
                        Hidden = it.gameObject;
                        Debug.Log(Tag + "база: смена внешности у умывальника убрана");
                        return;
                    }
                Debug.LogWarning(Tag + "база: смена внешности у умывальника не найдена, всё осталось как в игре");
            }
            catch (Exception e) { Debug.LogWarning(Tag + "база: умывальник: " + e.Message); }
        }
    }
}
