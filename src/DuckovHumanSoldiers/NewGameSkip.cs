using System;
using System.Reflection;
using Duckov.Scenes;
using Duckov.Utilities;
using Eflatun.SceneReference;
using Saves;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DuckovHumanSoldiers
{
    /// <summary>
    /// Новая игра: видеозаставка про планету, затем сразу пробуждение в тюрьме (Стан, 23.12) — без бегущей утки
    /// и комнаты с зеркалом, где настраивают лицо.
    /// Обычный путь игры: ContinueButton.OnButtonClicked → сцена PREPARE (GamePrepareProcess: выбор сложности) →
    /// CutScene_EggPlanet → Prologue_Main/Prologue_1 (утка бежит к зеркалу, Interact_CustomFace) → дверь ToPrison
    /// (SceneLoaderProxy) → Level_Guide_Main с заставкой «LoadingScreen Wakeup».
    /// Мод в CutScene_EggPlanet меняет цель её SceneLoaderProxy с Prologue_Main на Level_Guide_Main и ставит ту же
    /// заставку пробуждения. Грузит сама игра в конце видео или при его пропуске. Если база или тюрьма уже
    /// посещены (не новая игра), мод ничего не трогает. Комната с зеркалом с базы работает как раньше.
    /// </summary>
    internal static class NewGameSkip
    {
        private const string Tag = "[DuckovHumanSoldiers] ";
        private const string IntroScene = "CutScene_EggPlanet";
        private const string PrologueID = "Prologue_Main", GuideID = "Level_Guide_Main", BaseID = "Base";
        private const string WakeupCurtain = "Assets/Scenes/LoadingScreens/LoadingScreen Wakeup.unity";
        private const string FaceKey = "CustomFace_MainCharacter"; // CustomFaceManager.SaveSettingToMainCharacter

        private const BindingFlags Priv = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly FieldInfo TargetField = typeof(SceneLoaderProxy).GetField("sceneID", Priv);
        private static readonly FieldInfo CurtainField = typeof(SceneLoaderProxy).GetField("overrideCurtainScene", Priv);

        /// <summary>config.ini: skipPrologue</summary>
        public static bool On = true;

        /// <summary>Имя файла сцены тюрьмы, загрузки которой ждём после видеозаставки; null — не ждём</summary>
        private static string pendingScene;

        public static void Enable()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
            SceneLoader.onStartedLoadingScene += OnStartedLoading;
        }

        public static void Disable()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneLoader.onStartedLoadingScene -= OnStartedLoading;
            pendingScene = null;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name != IntroScene) return;
            pendingScene = null;
            if (!On) return;
            try
            {
                if (MultiSceneCore.GetVisited(BaseID) || MultiSceneCore.GetVisited(GuideID)) return; // не новая игра
                SceneLoaderProxy proxy = null;
                if (TargetField != null && CurtainField != null)
                    foreach (var root in scene.GetRootGameObjects())
                        foreach (var p in root.GetComponentsInChildren<SceneLoaderProxy>(true))
                            if (TargetField.GetValue(p) as string == PrologueID) proxy = p;
                if (proxy == null)
                {
                    Debug.LogWarning(Tag + "новая игра: в видеозаставке нет перехода в " + PrologueID + " — обычное начало игры");
                    return;
                }
                // SceneLoader молча ничего не грузит, если сцены нет: проверяем заранее, чтобы не зависнуть
                var info = SceneInfoCollection.GetSceneInfo(GuideID);
                if (info == null || info.SceneReference.UnsafeReason != SceneReferenceUnsafeReason.None)
                {
                    Debug.LogWarning(Tag + "новая игра: сцены " + GuideID + " нет в игре — обычное начало игры");
                    return;
                }
                string target = info.SceneReference.Name;
                SceneReference curtain = null;
                try { curtain = SceneReference.FromScenePath(WakeupCurtain); }
                catch (Exception e) { Debug.LogWarning(Tag + "новая игра: заставка пробуждения не найдена, будет обычная: " + e.Message); }
                if (curtain != null && curtain.UnsafeReason == SceneReferenceUnsafeReason.None) CurtainField.SetValue(proxy, curtain);

                TargetField.SetValue(proxy, GuideID);
                pendingScene = target;
                Debug.Log(Tag + "новая игра: после видеозаставки вместо " + PrologueID + " сразу " + GuideID);
            }
            catch (Exception e)
            {
                pendingScene = null;
                Debug.LogWarning(Tag + "новая игра: " + e + " — обычное начало игры");
            }
        }

        /// <summary>Видео кончилось или пропущено, началась загрузка тюрьмы: записать то, что записал бы пропущенный пролог</summary>
        private static void OnStartedLoading(SceneLoadingContext context)
        {
            if (pendingScene == null) return;
            bool ours = context.sceneName == pendingScene;
            pendingScene = null;
            if (!ours) return;
            try
            {
                // Комната с зеркалом: посещена, обе её сценки показаны (иначе сыграли бы при визите с базы)
                MultiSceneCore.SetVisited("Prologue_Main");
                MultiSceneCore.SetVisited("Prologue_1");
                SavesSystem.Save("CutScene_DreamCustomFace", true);
                SavesSystem.Save("CutScene_DreamGoOut", true);
                // Лицо — стандартное, как если нажать «Подтвердить», ничего не меняя
                if (!SavesSystem.KeyExisits(FaceKey))
                {
                    var face = GameplayDataSettings.CustomFaceData.DefaultPreset.settings;
                    face.savedSetting = true;
                    SavesSystem.Save(FaceKey, face);
                }
                // Комната с зеркалом для игры — «база»: там новый персонаж лечится до полного, и это здоровье
                // переходит в тюрьму. Без него он просыпается с 0 и умирает от первого удара (сверено с обычным
                // началом). LevelManager сам обрежет до максимума персонажа.
                SavesSystem.Save("MainCharacterHealth", 1000f);
                SetPrologueClock();
                Debug.Log(Tag + "новая игра: отметки пролога записаны (слот " + SavesSystem.CurrentSlot + ")");
            }
            catch (Exception e) { Debug.LogWarning(Tag + "новая игра: отметки пролога: " + e); }
        }

        /// <summary>
        /// Часы как после пролога: день 0, 08:02 — тогда в тюрьме, как и в обычной игре, день 1, 08:00
        /// (без этого счёт дней отстаёт на один). Перевод часов на 7 утра (newBoot) пролог уже сделал бы.
        /// </summary>
        private static void SetPrologueClock()
        {
            var type = typeof(GameClock).GetNestedType("SaveData", BindingFlags.NonPublic);
            var seconds = type != null ? type.GetField("secondsOfDay") : null;
            if (seconds == null || SavesSystem.KeyExisits("GameClock")) return;
            object data = Activator.CreateInstance(type);
            seconds.SetValue(data, new TimeSpan(8, 2, 0).TotalSeconds);
            foreach (var m in typeof(SavesSystem).GetMethods(BindingFlags.Static | BindingFlags.Public))
                if (m.Name == "Save" && m.GetParameters().Length == 2)
                {
                    m.MakeGenericMethod(type).Invoke(null, new[] { "GameClock", data });
                    GameManager.newBoot = false;
                    return;
                }
        }
    }
}
