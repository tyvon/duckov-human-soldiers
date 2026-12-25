using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace DuckovHumanSoldiers
{
    /// <summary>
    /// Заменяет уток (игрока и врагов) на людей из AssetBundle. Без Harmony:
    /// в Mac-версии игры (arm64) патчи Harmony не применяются ("Invalid function").
    /// Игрок и враги находятся опросом, на каждого вешается SkinController.
    /// </summary>
    public class ModBehaviour : Duckov.Modding.ModBehaviour
    {
        private const string Tag = "[DuckovHumanSoldiers] ";
        private const float ScanInterval = 0.5f;

        private Config cfg;
        private AssetBundle bundle;
        private readonly Dictionary<string, GameObject> prefabs = new Dictionary<string, GameObject>(StringComparer.OrdinalIgnoreCase);
        private float nextScan;

        // Модели, которые уже проверены и не подошли (по InstanceID), чтобы не проверять каждый раз
        private readonly HashSet<int> skipped = new HashSet<int>();
        // Чтобы не спамить лог одинаковыми строками о врагах
        private readonly HashSet<string> loggedPresets = new HashSet<string>();

        // Персонажи, которым другой мод задал модель (расчёты орудий из Military Vehicles): InstanceID → префаб
        private static readonly Dictionary<int, string> forced = new Dictionary<int, string>();

        /// <summary>
        /// Для других модов: надеть на персонажа модель из бандла по имени (например "Scav") вместо
        /// модели по правилам skin.*. Military Vehicles так одевает расчёты орудий. Вызывается через отражение.
        /// </summary>
        public static void ForceSkin(CharacterMainControl ch, string prefabName)
        {
            if (ch == null || string.IsNullOrEmpty(prefabName)) return;
            forced[ch.GetInstanceID()] = prefabName;
            // Если модель уже надета другая — снять, при следующем опросе наденется заданная
            var model = ch.characterModel;
            var sc = model != null ? model.GetComponent<SkinController>() : null;
            if (sc != null && sc.PrefabName != prefabName) sc.Detach(keepDuckHidden: true);
        }

        private string ModDir => Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);

        private Config LoadConfig()
        {
            var c = Config.Load(Path.Combine(ModDir, "config.ini"));
            NewGameSkip.On = c.SkipPrologue;
            BaseFaceEditor.On = c.HideBaseFaceEditor;
            Debug.Log(Tag + "настройки: config.ini" +
                      ", правил skin.*: " + c.SkinRules.Count + ", враги: " + (c.EnemiesEnabled ? "да" : "нет"));
            return c;
        }

        // ---------- жизненный цикл ----------

        private void OnEnable()
        {
            cfg = LoadConfig();
            Voices.Volume = cfg.VoiceVolume;
            Debug.Log(Tag + "включён, папка: " + ModDir + ", Harmony не используется");
            if (SkinController.RightHandSocketField == null)
                Debug.LogWarning(Tag + "поле CharacterModel.rightHandSocket не найдено, оружие к руке не привяжется");
            Health.OnDead += OnHealthDead;
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded;
            Application.onBeforeRender += ScanBeforeRender;
            LevelManager.OnAfterLevelInitialized += ScanEveryFrame;
            Duckov.Buildings.BuildingManager.OnBuildingListChanged += ScanEveryFrame; // построили магазин: продавец в нём тоже утка
            NewGameSkip.Enable();
            BaseFaceEditor.Enable();
            Voices.Language = cfg.VoiceLanguage;
            Voices.Load(ModDir);
            SodaCraft.Localizations.LocalizationManager.OnSetLanguage += Voices.OnGameLanguage;
            StartCoroutine(LoadBundle());
        }

        private void OnDisable()
        {
            Health.OnDead -= OnHealthDead;
            UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnSceneLoaded;
            Application.onBeforeRender -= ScanBeforeRender;
            LevelManager.OnAfterLevelInitialized -= ScanEveryFrame;
            Duckov.Buildings.BuildingManager.OnBuildingListChanged -= ScanEveryFrame;
            CharacterBeacon.RemoveFromPrefab();
            SodaCraft.Localizations.LocalizationManager.OnSetLanguage -= Voices.OnGameLanguage;
            NewGameSkip.Disable();
            BaseFaceEditor.Disable();
            DetachAll();
            if (bundle != null)
            {
                bundle.Unload(true);
                bundle = null;
            }
            UniformPaint.Clear();
            prefabs.Clear();
            Debug.Log(Tag + "выключен");
        }

        private IEnumerator LoadBundle()
        {
            if (bundle != null) yield break;
            // Модели собираются отдельно под каждую систему: soldier — macOS, soldier-windows — Windows
            // (и Linux через Proton, там игра тоже считает себя Windows).
            string file = Application.platform == RuntimePlatform.WindowsPlayer ? cfg.Bundle + "-windows" : cfg.Bundle;
            string path = Path.Combine(ModDir, file);
            if (!File.Exists(path))
            {
                Debug.LogWarning(Tag + "нет файла бандла: " + path + ". Модели не заменяются.");
                yield break;
            }
            var req = AssetBundle.LoadFromFileAsync(path);
            yield return req;
            bundle = req.assetBundle;
            if (bundle == null)
            {
                Debug.LogError(Tag + "бандл не загрузился (собран под другую систему или другой версией Unity?): " + path);
                yield break;
            }
            var all = bundle.LoadAllAssetsAsync<GameObject>();
            yield return all;
            foreach (var o in all.allAssets)
            {
                if (!(o is GameObject go) || go.GetComponentInChildren<Animator>() == null) continue;
                prefabs[go.name] = go;
                int n = cfg.ReplaceShader ? SkinController.PrepareShaders(go) : 0;
                Debug.Log(Tag + "префаб " + go.name + " загружен, материалов на шейдере игры: " + n);
            }
            if (!prefabs.ContainsKey(cfg.Prefab))
                Debug.LogError(Tag + "в бандле нет префаба игрока '" + cfg.Prefab + "'. Есть: " + string.Join(", ", prefabs.Keys));
        }

        /// <summary>Заставки загрузки (LoadingScreen_*): бегущая утка → солдат</summary>
        private void OnSceneLoaded(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
        {
            ScanEveryFrame();
            if (!cfg.LoadingScreen) return;
            LoadingScreenSkin.HideDuckPicture(scene);
            if (prefabs.TryGetValue(cfg.Prefab, out var p)) LoadingScreenSkin.Apply(scene, p, cfg);
        }

        private float nextBarRefresh;

        private void Update()
        {
            // Полоски здоровья: игра ставит их над HelmatSocket один раз при появлении,
            // а мы переносим его в голову солдата — пересчитываем высоту раз в секунду
            if (Time.unscaledTime >= nextBarRefresh)
            {
                nextBarRefresh = Time.unscaledTime + 1f;
                foreach (var bar in UnityEngine.Object.FindObjectsByType<Duckov.UI.HealthBar>(FindObjectsSortMode.None))
                    if (bar != null && bar.isActiveAndEnabled) bar.RefreshOffset();
            }
            if (prefabs.Count == 0) return;
            CharacterBeacon.PutOnPrefab();
            ScanCharacters(late: false);
            // Полный поиск по сцене стоит около 10 мс: раз в полсекунды, а каждый кадр только сразу
            // после загрузки, пока экран ещё чёрный
            if (Time.unscaledTime < nextScan && Time.unscaledTime > burstUntil) return;
            nextScan = Time.unscaledTime + ScanInterval;
            foreach (var ch in UnityEngine.Object.FindObjectsByType<CharacterMainControl>(FindObjectsSortMode.None))
                CharacterBeacon.Ensure(ch); // кто появился не из общей заготовки или до включения мода
            if (cfg.NpcsEnabled) { FindNpcs(); FindPropDucks(); }
            ScanCharacters(late: false);
            var main = CharacterMainControl.Main;
            bool mainDead = main != null && main.Health != null && main.Health.IsDead;
            if (cfg.CorpseStays && main != null && !mainDead) ReplaceOldTombs(main); // после свежей смерти тело кладёт PlayerCorpseToTomb
        }

        // Последняя проверка перед самой отрисовкой: кто появился уже после Update, тоже не успеет
        // показаться уткой (Стан, 24.12: «сначала появляется утка, потом вместо неё босс»)
        private void ScanBeforeRender()
        {
            if (cfg == null || prefabs.Count == 0) return;
            ScanCharacters(late: true);
        }

        // Сразу после загрузки сцены ищем каждый кадр, чтобы к концу затемнения уток уже не было
        private void ScanEveryFrame()
        {
            burstUntil = Time.unscaledTime + 1f;
            nextPropScan = 0f;
        }

        private float burstUntil;

        // ---------- поиск персонажей ----------

        /// <summary>Каждый кадр: персонажей даёт CharacterBeacon, поиска по всей сцене здесь нет.</summary>
        private void ScanCharacters(bool late)
        {
            var main = CharacterMainControl.Main;
            bool mainDead = main != null && main.Health != null && main.Health.IsDead;
            if (main != null && !mainDead && main.characterModel != null && main.characterModel.GetComponent<SkinController>() == null)
            {
                if (prefabs.TryGetValue(cfg.Prefab, out var p))
                {
                    var sc = SkinController.Attach(main, p, cfg, isPlayer: true);
                    DuckCloak.Drop(main.characterModel);
                    if (late) PoseNow(sc.Instance);
                }
            }

            if (cfg.NpcsEnabled) { ScanNpcs(late); ScanPropDucks(late); }
            if (!cfg.EnemiesEnabled) return;
            for (int i = CharacterBeacon.Live.Count - 1; i >= 0; i--)
            {
                var ch = CharacterBeacon.Live[i].Character;
                if (ch == null || ch == main) continue;
                var model = ch.characterModel;
                if (model == null) continue;
                int id = model.GetInstanceID();
                if (skipped.Contains(id)) continue;
                var worn = model.GetComponent<SkinController>();
                if (worn != null)
                {
                    if (late) worn.HideNewDuckParts();
                    continue;
                }
                // Игра ещё не сказала, кто это (игрок до назначения главным, персонаж другого мода):
                // не гадаем, а держим утку невидимой, пока не станет ясно
                if (ch.characterPreset == null && !forced.ContainsKey(ch.GetInstanceID()) && DuckCloak.Wait(model)) continue;

                var prefab = ChoosePrefab(ch, model);
                if (prefab == null)
                {
                    skipped.Add(id);
                    DuckCloak.Drop(model);
                    continue;
                }
                var sc = SkinController.Attach(ch, prefab, cfg, isPlayer: false);
                DuckCloak.Drop(model);
                var ps = ch.characterPreset;
                string rule = cfg.ResolveSkin(ps != null ? ps.name : null, ps != null ? ps.nameKey : null);
                if (IsPlayerPrefab(prefab)) PaintUniform(sc.Instance, Names(ps != null ? ps.name : null, ps != null ? ps.nameKey : null, model.transform));
                sc.IsDummy = rule != null && rule.Equals("all", StringComparison.OrdinalIgnoreCase);
                if (late) PoseNow(sc.Instance);
            }
        }

        // Аниматор этого кадра уже отработал: без пересчёта солдат один кадр стоял бы с раскинутыми руками
        private static void PoseNow(GameObject instance)
        {
            var anim = instance != null ? instance.GetComponentInChildren<Animator>() : null;
            if (anim != null && anim.isActiveAndEnabled) anim.Update(0f);
        }

        // Модели без персонажа, ещё не проверенные; среди них и выключенные: их меняем в том кадре, когда игра их включит
        private readonly List<CharacterModel> npcDucks = new List<CharacterModel>();

        private void FindNpcs()
        {
            npcDucks.Clear();
            foreach (var model in UnityEngine.Object.FindObjectsByType<CharacterModel>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (model.characterMainControl != null || skipped.Contains(model.GetInstanceID())) continue;
                if (model.GetComponent<NpcSkin>() != null || model.GetComponent<SkinController>() != null) continue;
                npcDucks.Add(model);
            }
        }

        /// <summary>Утки без персонажа: продавцы, квестодатели, качок на базе и т.п.</summary>
        private void ScanNpcs(bool late)
        {
            for (int i = npcDucks.Count - 1; i >= 0; i--)
            {
                var model = npcDucks[i];
                if (model != null && !model.gameObject.activeInHierarchy) continue; // ждём, пока игра его включит
                npcDucks.RemoveAt(i);
                if (model == null) continue;
                int id = model.GetInstanceID();
                if (skipped.Contains(id) || model.GetComponent<NpcSkin>() != null || model.GetComponent<SkinController>() != null)
                    continue;
                // Утки на заставках загрузки бегут: их меняет LoadingScreenSkin при загрузке сцены
                if (LoadingScreenSkin.IsLoadingScene(model.gameObject.scene))
                {
                    skipped.Add(id);
                    continue;
                }
                // Модель персонажа (игрок, враг, питомец) обрабатывается отдельно
                if (model.characterMainControl != null || model.GetComponentInParent<CharacterMainControl>(true) != null)
                    continue;

                string name = model.name.Replace("(Clone)", "").Trim();
                string parent = model.transform.parent != null ? model.transform.parent.name : "";
                bool duck = model.CustomFace != null || name.IndexOf("Duck", StringComparison.OrdinalIgnoreCase) >= 0;
                string skin = cfg.ResolveSkin(name, parent);
                GameObject prefab = null;
                if (duck && (skin == null || !skin.Equals("none", StringComparison.OrdinalIgnoreCase)))
                {
                    if (skin != null)
                        foreach (var n in skin.Split('|'))
                            if (prefabs.TryGetValue(n.Trim(), out prefab)) break;
                    if (prefab == null) prefabs.TryGetValue(cfg.Prefab, out prefab);
                }
                if (loggedPresets.Add("npc:" + name + "/" + parent))
                    Debug.Log(Tag + "NPC " + name + " (в " + parent + ") → " +
                              (prefab != null ? prefab.name : duck ? "не меняется по правилу" : "не меняется: не утка"));
                if (prefab == null)
                {
                    skipped.Add(id);
                    continue;
                }
                var npc = NpcSkin.Attach(model.transform, prefab, cfg.Scale, model.gameObject.layer);
                npc.Who = name + "/" + parent;
                if (IsPlayerPrefab(prefab)) PaintUniform(npc.Instance, Names(null, null, model.transform));
                if (late) PoseNow(npc.Instance);
            }
        }

        // ---------- цвет униформы ----------

        private bool IsPlayerPrefab(GameObject prefab) => prefab != null && prefab.name.Equals(cfg.Prefab, StringComparison.OrdinalIgnoreCase);

        /// <summary>Имена для правил color.*: пресет, nameKey, модель и все объекты над ней в сцене</summary>
        private static List<string> Names(string presetName, string nameKey, Transform t)
        {
            var names = new List<string> { presetName, nameKey };
            for (; t != null; t = t.parent) names.Add(t.name.Replace("(Clone)", "").Trim());
            return names;
        }

        /// <summary>Модель игрока на ком-то другом: униформа своего цвета, чтобы солдат игрока был один такой (Стан, 24.12)</summary>
        private void PaintUniform(GameObject instance, List<string> names)
        {
            bool rule = cfg.ResolveColor(names, out var color);
            string who = names[0] ?? names[2];
            if (!UniformPaint.Paint(instance, color)) return;
            if (loggedPresets.Add("color:" + who + "/" + string.Join("/", names)))
                Debug.Log(Tag + "униформа " + who + (names.Count > 3 ? " (в " + names[3] + ")" : "") + " → #" + ColorUtility.ToHtmlStringRGB(color) + (rule ? "" : " (запасной цвет)"));
        }

        private float nextPropScan;
        private readonly List<SkinnedMeshRenderer> propDucks = new List<SkinnedMeshRenderer>();

        /// <summary>
        /// Утки совсем без компонентов персонажа — просто анимированная фигура в сцене: продавцы в магазинах оружия,
        /// брони и в универсальном, лодочник, друзья у салюта. Меняются только те, для кого есть правило color.*:
        /// статуи и утки-тайники остаются.
        /// </summary>
        private void FindPropDucks()
        {
            if (!prefabs.TryGetValue(cfg.Prefab, out var prefab)) return;
            if (Time.unscaledTime >= nextPropScan || Time.unscaledTime <= burstUntil)
            {
                nextPropScan = Time.unscaledTime + 2f;
                propDucks.Clear();
                // Вместе с выключенными: игра включает некоторых уток позже, их меняем в том же кадре
                foreach (var smr in UnityEngine.Object.FindObjectsByType<SkinnedMeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    if (smr == null || (smr.name != "Player_Duck_Head" && smr.name != "DuckBody")) continue;
                    var root = smr.transform.parent;
                    if (root == null) continue;
                    int id = smr.GetInstanceID();
                    if (skipped.Contains(id) || root.GetComponent<NpcSkin>() != null) continue;
                    if (smr.GetComponentInParent<CharacterModel>(true) != null || smr.GetComponentInParent<CharacterMainControl>(true) != null) continue;
                    var names = Names(null, null, root);
                    bool found = !LoadingScreenSkin.IsLoadingScene(smr.gameObject.scene) && cfg.ResolveColor(names, out _);
                    if (loggedPresets.Add("prop:" + string.Join("/", names)))
                        Debug.Log(Tag + "утка без персонажа " + string.Join(" < ", names.GetRange(2, names.Count - 2)) + (found ? " → " + prefab.name : " → не меняется: нет правила color.*"));
                    if (!found) { skipped.Add(id); continue; }
                    propDucks.Add(smr);
                }
            }
        }

        private void ScanPropDucks(bool late)
        {
            if (propDucks.Count == 0 || !prefabs.TryGetValue(cfg.Prefab, out var prefab)) return;
            for (int i = propDucks.Count - 1; i >= 0; i--)
            {
                var smr = propDucks[i];
                if (smr == null) { propDucks.RemoveAt(i); continue; }
                if (!smr.gameObject.activeInHierarchy) continue;
                propDucks.RemoveAt(i);
                var root = smr.transform.parent;
                if (root == null || root.GetComponent<NpcSkin>() != null) continue;
                var names = Names(null, null, root);
                var npc = NpcSkin.Attach(root, prefab, cfg.Scale, smr.gameObject.layer);
                npc.Who = names[2] + "/" + (names.Count > 3 ? names[3] : "") + "/" + (names.Count > 4 ? names[4] : "");
                PaintUniform(npc.Instance, names);
                if (late) PoseNow(npc.Instance);
            }
        }

        private GameObject ChoosePrefab(CharacterMainControl ch, CharacterModel model)
        {
            var preset = ch.characterPreset;
            string presetName = preset != null ? preset.name : "(без пресета)";
            string nameKey = preset != null ? preset.nameKey : null;

            if (forced.TryGetValue(ch.GetInstanceID(), out var forcedName) && prefabs.TryGetValue(forcedName, out var forcedPrefab))
                return forcedPrefab;
            string skin = cfg.ResolveSkin(presetName, nameKey);
            // Союзники игрока (питомец и т.п.) не меняются, если для них нет явного правила
            // (продавцы и квестодатели на базе тоже в команде игрока — им правило задаётся)
            if (ch.Team == Teams.player && skin == null) return Skip(presetName, nameKey, ch, model, "союзник игрока");
            // Меняем только уток: у обычных утиных моделей есть CustomFace (лицо, клюв, глаза),
            // у боссов-уток бывают свои модели с Duck в имени (CharacterModel_Duck_Boss_1 и т.п.)
            // Манекены тира (skin.* = all)
            if (skin != null && skin.Equals("all", StringComparison.OrdinalIgnoreCase))
                return DummyPrefab();
            // Островные боссы-NPC (Джефф, Оранжевый, Ву: 0_CharacterModel_Boss_*) — тоже утки, но без CustomFace
            // и без Duck в имени модели (Стан, 19.12)
            bool duck = model.CustomFace != null || model.name.IndexOf("Duck", StringComparison.OrdinalIgnoreCase) >= 0
                        || model.name.StartsWith("0_CharacterModel_Boss_", StringComparison.OrdinalIgnoreCase);
            if (!duck) return Skip(presetName, nameKey, ch, model, "не утка");

            GameObject prefab = null;
            // "ScavElite|Scav": первый префаб, который есть в бандле
            if (skin != null && !skin.Equals("none", StringComparison.OrdinalIgnoreCase))
                foreach (var name in skin.Split('|'))
                    if (prefabs.TryGetValue(name.Trim(), out prefab)) break;
            if (skin == null || (prefab == null && !skin.Equals("none", StringComparison.OrdinalIgnoreCase)))
                prefabs.TryGetValue(cfg.Prefab, out prefab); // нет правила или префаба — модель игрока

            if (loggedPresets.Add(presetName))
                Debug.Log(Tag + "враг " + presetName + " (" + nameKey + ", " + ch.Team + ", модель " + model.name + ") → " +
                          (prefab != null ? prefab.name : "не меняется") + (skin != null ? " по правилу " + skin : ""));
            return prefab;
        }

        /// <summary>Манекены тира (skin.* = all) — все в одной модели, rangeDummyModel</summary>
        private GameObject DummyPrefab()
        {
            if (!string.IsNullOrEmpty(cfg.RangeDummyModel) && prefabs.TryGetValue(cfg.RangeDummyModel, out var p)) return p;
            return prefabs.TryGetValue(cfg.Prefab, out var player) ? player : null;
        }

        private GameObject Skip(string presetName, string nameKey, CharacterMainControl ch, CharacterModel model, string reason)
        {
            if (loggedPresets.Add(presetName))
                Debug.Log(Tag + "враг " + presetName + " (" + nameKey + ", " + ch.Team + ", модель " + model.name + ") → не меняется: " + reason);
            return null;
        }

        private void OnHealthDead(Health health, DamageInfo info)
        {
            var ch = health != null ? health.TryGetCharacter() : null;
            if (ch == null || ch.characterModel == null) return;
            var c = ch.characterModel.GetComponent<SkinController>();
            if (c == null) return;
            if (c.IsPlayer)
            {
                // Игрок: игра ставит своё надгробие (LootBoxPrefab_Tomb), а солдат исчезал. Теперь солдат
                // падает и лежит телом, как NPC, а камень прячется (Стан, 19.12). Надгробие появляется
                // в задаче смерти игры, поэтому ищем его следующие кадры
                if (!cfg.CorpseStays) { c.Die(null); return; }
                Vector3 at = ch.transform.position;
                var corpse = c.Die(null, keep: true);
                if (corpse != null) StartCoroutine(PlayerCorpseToTomb(corpse, at));
                return;
            }
            // Коробка с лутом убитого: «жареная утка» прячется, тело солдата остаётся на её месте
            InteractableLootbox box = cfg.CorpseStays ? DeathLoot.Find(ch) : null;
            if (box != null) DeathLoot.HideModel(box);
            c.Die(box != null ? box.transform : null);
        }

        // Надгробия прошлых смертей игрока: игра ставит их при загрузке карты (DeadBodyManager), там лут
        // и метка на карте. Камень прячем, на его месте лежит солдат — видно, где твоё тело (Стан, 19.12)
        private readonly HashSet<int> tombsDone = new HashSet<int>();
        private void ReplaceOldTombs(CharacterMainControl main)
        {
            var sc = main.characterModel != null ? main.characterModel.GetComponent<SkinController>() : null;
            if (sc == null || !prefabs.TryGetValue(cfg.Prefab, out var prefab)) return;
            Vector3 scale = sc.InstanceWorldScale;
            if (scale == Vector3.zero) return;
            string tombName = null;
            try { tombName = Duckov.Utilities.GameplayDataSettings.Prefabs.LootBoxPrefab_Tomb != null ? Duckov.Utilities.GameplayDataSettings.Prefabs.LootBoxPrefab_Tomb.name : null; } catch { }
            if (tombName == null) return;
            foreach (var box in UnityEngine.Object.FindObjectsByType<InteractableLootbox>(FindObjectsSortMode.None))
            {
                if (box == null || !box.name.StartsWith(tombName)) continue;
                if (!tombsDone.Add(box.GetInstanceID())) continue;
                if (box.transform.Find("DuckovHumanSoldiersCorpse") != null) continue; // свежая смерть: тело уже лежит
                DeathLoot.HideModel(box);
                SkinController.SpawnLyingBody(prefab, box.transform, scale, main.characterModel.gameObject.layer);
                Debug.Log(Tag + "надгробие " + box.name + " → тело солдата");
            }
        }

        private IEnumerator PlayerCorpseToTomb(GameObject corpse, Vector3 at)
        {
            string tombName = null;
            try { tombName = Duckov.Utilities.GameplayDataSettings.Prefabs.LootBoxPrefab_Tomb != null ? Duckov.Utilities.GameplayDataSettings.Prefabs.LootBoxPrefab_Tomb.name : null; } catch { }
            for (int i = 0; i < 60 && corpse != null; i++)
            {
                yield return null;
                InteractableLootbox best = null;
                float bestDist = 1.5f;
                foreach (var box in UnityEngine.Object.FindObjectsByType<InteractableLootbox>(FindObjectsSortMode.None))
                {
                    if (box == null || (tombName != null && !box.name.StartsWith(tombName))) continue;
                    float d = Vector3.Distance(box.transform.position, at);
                    if (d < bestDist) { bestDist = d; best = box; }
                }
                if (best == null) continue;
                DeathLoot.HideModel(best);
                corpse.transform.SetParent(best.transform, true);
                Debug.Log(Tag + "игрок погиб: надгробие " + best.name + " спрятано, тело солдата на его месте");
                yield break;
            }
            // Надгробия нет (уровень без него): тело полежит corpseSeconds
            if (corpse != null) Destroy(corpse, Mathf.Max(0.5f, cfg.CorpseSeconds));
        }

        private void DetachAll()
        {
            foreach (var c in UnityEngine.Object.FindObjectsByType<SkinController>(FindObjectsSortMode.None))
                c.Detach();
            foreach (var n in UnityEngine.Object.FindObjectsByType<NpcSkin>(FindObjectsSortMode.None))
                n.Detach();
            DuckCloak.Clear();
            skipped.Clear();
            propDucks.Clear();
            npcDucks.Clear();
            nextPropScan = 0f;
        }
    }
}
