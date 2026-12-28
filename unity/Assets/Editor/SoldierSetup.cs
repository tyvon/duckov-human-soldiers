using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Собирает людей из файлов Mixamo:
//   Assets/Art/Mixamo/Character/Swat.fbx       солдат игрока (Humanoid, аватар из неё)
//   Assets/Art/Mixamo/Characters/<Имя>.fbx     модели врагов, префаб называется <Имя>
//   Assets/Art/Mixamo/Animations/*.fbx         клипы (Humanoid, аватар Swat; подходят всем)
// Результат (AssetBundle "soldier"):
//   Assets/Soldier/SoldierController.controller   общий контроллер
//   Assets/Soldier/CharacterSoldier.prefab        игрок
//   Assets/Soldier/Characters/<Имя>.prefab         враги (имя = правило skin.* в config.ini мода)
// Меню: Tools/Duckov/Setup Soldier. Batchmode: -executeMethod SoldierSetup.RunAll
public static class SoldierSetup
{
    const string CharacterPath = "Assets/Art/Mixamo/Character/Swat.fbx";
    const string AnimDir = "Assets/Art/Mixamo/Animations";
    const string OutDir = "Assets/Soldier";
    const string TexDir = OutDir + "/Textures";
    const string MatDir = OutDir + "/Materials";
    const string ControllerPath = OutDir + "/SoldierController.controller";
    const string PrefabPath = OutDir + "/CharacterSoldier.prefab";
    const string BundleName = "soldier";
    const string RightHandBone = "mixamorig:RightHand";
    const string ExtraCharDir = "Assets/Art/Mixamo/Characters";
    const string ExtraOutDir = OutDir + "/Characters";

    // Радиусы колец в 2D blend tree, м/с. Бег в игре около 7,5 м/с.
    const float WalkRadius = 2f;
    const float RunRadius = 4.5f;
    const float SprintRadius = 7.5f;

    // Клипы смерти: стейты Death0..Death5
    static readonly string[] DeathClips =
    {
        "death from the front", "death from the back", "death from right",
        "death from front headshot", "death from back headshot", "death crouching headshot front"
    };

    // Текстуры больше 2K не нужны: персонаж мелкий на экране, а врагов много
    const int MaxTextureSize = 2048;

    static readonly string[] UnusedMaps =
    {
        "_BumpMap", "_SpecGlossMap", "_MetallicGlossMap", "_OcclusionMap", "_EmissionMap", "_ParallaxMap", "_DetailAlbedoMap", "_DetailNormalMap"
    };

    // Кадры клипов (30 fps), которые нужны игре
    static readonly Dictionary<string, (float first, float last)> ClipTrim = new Dictionary<string, (float, float)>
    {
        { "running dive roll", (11f, 51f) },
    };

    // Лишние меши внутри моделей Mixamo. Brute: топор (в руках у врага оружие из игры) и ресницы
    // (шейдер игры не знает прозрачности, на их месте белые полосы)
    static readonly string[] ExtraMeshes = { "BattleAxe_GEO", "MaleBruteA_Eyelashes" };

    // Клипы, которые зацикливаются
    static readonly string[] LoopPrefixes = { "idle", "walk", "run", "sprint", "jump loop", "bow" };

    [MenuItem("Tools/Duckov/Setup Soldier (all steps)")]
    public static void RunAll()
    {
        try
        {
            EnsureUrp();
            Avatar avatar = SetupCharacter(CharacterPath);
            SetupMaterials(CharacterPath, TexDir, MatDir);
            SetupClips(avatar);
            var controller = BuildController();
            BuildPrefab(CharacterPath, avatar, controller, PrefabPath, "CharacterSoldier");

            // Модели врагов: тот же контроллер, у каждой свой аватар (Humanoid ретаргетит клипы)
            int extra = 0;
            if (Directory.Exists(ExtraCharDir))
            {
                foreach (var path in Directory.GetFiles(ExtraCharDir, "*.fbx").Select(p => p.Replace('\\', '/')))
                {
                    string name = Path.GetFileNameWithoutExtension(path);
                    string dir = ExtraOutDir + "/" + name;
                    var av = SetupCharacter(path);
                    SetupMaterials(path, dir + "/Textures", dir + "/Materials");
                    BuildPrefab(path, av, controller, ExtraOutDir + "/" + name + ".prefab", name);
                    extra++;
                }
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[SoldierSetup] готово: игрок + моделей врагов " + extra + ", бандл '" + BundleName + "'");
        }
        catch (Exception e)
        {
            Debug.LogError("[SoldierSetup] ошибка: " + e);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            throw;
        }
    }

    // Setup + сборка бандла одной командой для batchmode
    public static void RunAllAndBuildMac()
    {
        RunAll();
        BuildSoldierBundles.BuildMac();
    }

    // ---------- URP, чтобы префаб было видно в редакторе ----------

    static void EnsureUrp()
    {
        if (GraphicsSettings.defaultRenderPipeline != null) return;
        Directory.CreateDirectory("Assets/Settings");
        var rendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
        AssetDatabase.CreateAsset(rendererData, "Assets/Settings/URP_Renderer.asset");
        var urp = UniversalRenderPipelineAsset.Create(rendererData);
        AssetDatabase.CreateAsset(urp, "Assets/Settings/URP.asset");
        GraphicsSettings.defaultRenderPipeline = urp;
        QualitySettings.renderPipeline = urp;
        AssetDatabase.SaveAssets();
        Debug.Log("[SoldierSetup] создан и назначен URP asset");
    }

    // ---------- модель ----------

    static Avatar SetupCharacter(string path)
    {
        var imp = (ModelImporter)AssetImporter.GetAtPath(path)
                  ?? throw new Exception("нет " + path);
        imp.animationType = ModelImporterAnimationType.Human;
        imp.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
        imp.importAnimation = false;
        imp.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
        imp.SaveAndReimport();

        var avatar = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Avatar>().FirstOrDefault();
        if ((avatar == null || !avatar.isValid || !avatar.isHuman) && path != CharacterPath)
        {
            // Автоматическая разметка не справилась (необычная геометрия, нет костей пальцев).
            // Кости Mixamo называются одинаково, поэтому берём разметку у модели игрока.
            Debug.LogWarning("[SoldierSetup] авторазметка не удалась, беру разметку костей Swat: " + path);
            var src = (ModelImporter)AssetImporter.GetAtPath(CharacterPath);
            var transforms = AssetDatabase.LoadAssetAtPath<GameObject>(path).GetComponentsInChildren<Transform>(true);
            var names = new HashSet<string>(transforms.Select(t => t.name));
            var hd = src.humanDescription;
            hd.human = hd.human.Where(h => names.Contains(h.boneName)).ToArray();
            // Скелет явно из всех узлов модели (поза T): кость без вершин скина иначе считается «невалидной»
            hd.skeleton = transforms.Select(t => new SkeletonBone
            {
                name = t.name, position = t.localPosition, rotation = t.localRotation, scale = t.localScale
            }).ToArray();
            imp.humanDescription = hd;
            imp.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            imp.SaveAndReimport();
            avatar = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Avatar>().FirstOrDefault();
        }
        if (avatar == null || !avatar.isValid || !avatar.isHuman)
            throw new Exception("аватар не создан или не Humanoid: " + path);
        avatar = FixRestPose(path, imp, avatar);
        Debug.Log("[SoldierSetup] аватар: " + avatar.name);
        return avatar;
    }

    // Поза покоя, поправка на модель: поворот бёдер и поясницы вперёд (минус — назад), градусы.
    // У Killa таз уходил на 11–13° за стопы, он будто падал на спину: см. ниже про кость груди.
    // Тагилла, наоборот, на ходу заваливался вперёд на 10°.
    // Подобрано по клипам: наклон ног и корпуса как у остальных моделей
    static readonly Dictionary<string, (float thighs, float spine)> RestFix = new Dictionary<string, (float, float)>
    {
        ["Killa"] = (-6f, 2f),
        ["Tagilla"] = (-7f, -4f),
    };

    static readonly Vector3 KillaSpine = new Vector3(40f, 40f, 15f); // поворот, вбок, вперёд-назад; обычно по 40

    static Avatar FixRestPose(string path, ModelImporter imp, Avatar avatar)
    {
        if (!RestFix.TryGetValue(Path.GetFileNameWithoutExtension(path), out var fix)) return avatar;
        // Поправка уже в настройках модели: второй раз не добавлять. Другие углы — сначала очистить userData и скелет
        string mark = "restfix " + fix.thighs + " " + fix.spine;
        if (imp.userData == mark) return avatar;
        if (!string.IsNullOrEmpty(imp.userData)) throw new Exception("у " + path + " уже другая поправка позы: " + imp.userData);
        var hd = avatar.humanDescription;
        if (Path.GetFileNameWithoutExtension(path) == "Killa")
        {
            // Авторазметка пропустила кость груди: весь изгиб спины доставался пояснице, и корпус уходил назад вдвое
            // сильнее, чем у других. Грудь на место, прогиб спины меньше
            hd.human = hd.human.Append(new HumanBone { boneName = "mixamorig:Spine2", humanName = "Chest" }).ToArray();
            for (int i = 0; i < hd.human.Length; i++)
                if (hd.human[i].humanName == "Spine" || hd.human[i].humanName == "Chest")
                    hd.human[i].limit = new HumanLimit { useDefaultValues = false, min = -KillaSpine, max = KillaSpine, center = Vector3.zero };
        }
        string Bone(string human) => hd.human.First(h => h.humanName == human).boneName;
        var go = (GameObject)UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(path));
        try
        {
            var all = go.GetComponentsInChildren<Transform>(true).Where(t => t != go.transform).ToArray();
            Transform T(string n) => all.FirstOrDefault(t => t.name == n);
            foreach (var b in hd.skeleton)
            {
                var t = T(b.name);
                if (t != null) { t.localPosition = b.position; t.localRotation = b.rotation; t.localScale = b.scale; }
            }
            void Turn(string human, float deg) { var t = T(Bone(human)); t.rotation = Quaternion.Euler(deg, 0f, 0f) * t.rotation; }
            Turn("LeftUpperLeg", fix.thighs);
            Turn("RightUpperLeg", fix.thighs);
            Turn("Spine", fix.spine);
            for (int i = 0; i < hd.skeleton.Length; i++)
            {
                var t = T(hd.skeleton[i].name);
                if (t != null) hd.skeleton[i].rotation = t.localRotation;
            }
        }
        finally { UnityEngine.Object.DestroyImmediate(go); }
        imp.humanDescription = hd;
        imp.userData = mark;
        imp.SaveAndReimport();
        var fixedAvatar = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Avatar>().First();
        if (!fixedAvatar.isValid || !fixedAvatar.isHuman) throw new Exception("аватар после поправки позы негоден: " + path);
        return fixedAvatar;
    }

    // Только модели из RestFix: аватар, префаб и их ходьба без оружия. Контроллер и остальные модели не трогаются
    public static void RebuildFixed()
    {
        try
        {
            var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            var clips = AssetDatabase.LoadAllAssetsAtPath(ControllerPath).OfType<AnimationClip>().ToArray();
            foreach (var name in RestFix.Keys)
            {
                string path = ExtraCharDir + "/" + name + ".fbx", prefab = ExtraOutDir + "/" + name + ".prefab";
                var aoc = AssetDatabase.LoadAssetAtPath<AnimatorOverrideController>(ExtraOutDir + "/" + name + " walk.overrideController");
                var pairs = new List<KeyValuePair<AnimationClip, AnimationClip>>();
                aoc.GetOverrides(pairs);
                fitJobs.Clear();
                foreach (var key in pairs.Where(p => p.Value != null).Select(p => p.Key))
                {
                    bool walk = key.name.StartsWith(UnarmedWalkClip);
                    var raw = Clip(walk ? UnarmedWalkClip : UnarmedRunClip);
                    var mirrored = walk ? clips.First(c => c != key && c.name.StartsWith(UnarmedWalkClip)) : key;
                    Debug.Log("[SoldierSetup] " + name + ": " + key.name + " ← " + mirrored.name + " ← " + raw.name);
                    fitJobs.Add(new FitJob { Key = key, Mirrored = mirrored, Raw = raw, Walk = walk });
                }
                BuildPrefab(path, SetupCharacter(path), ctrl, prefab, name);
            }
            AssetDatabase.SaveAssets();
        }
        catch (Exception e)
        {
            Debug.LogError("[SoldierSetup] ошибка: " + e);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            throw;
        }
    }

    static void SetupMaterials(string modelPath, string texDir, string matDir)
    {
        Directory.CreateDirectory(texDir);
        Directory.CreateDirectory(matDir);
        var imp = (ModelImporter)AssetImporter.GetAtPath(modelPath);

        // Встроенные в FBX текстуры -> отдельные файлы
        if (imp.ExtractTextures(texDir))
        {
            AssetDatabase.Refresh();
            imp.SaveAndReimport();
        }

        foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { texDir }))
        {
            var ti = (TextureImporter)AssetImporter.GetAtPath(AssetDatabase.GUIDToAssetPath(guid));
            if (ti == null || ti.maxTextureSize <= MaxTextureSize) continue;
            ti.maxTextureSize = MaxTextureSize;
            ti.SaveAndReimport();
        }

        // Встроенные материалы -> отдельные .mat (чтобы перевести их на URP/Lit)
        foreach (var mat in AssetDatabase.LoadAllAssetsAtPath(modelPath).OfType<Material>().ToArray())
        {
            string dst = matDir + "/" + Sanitize(mat.name) + ".mat";
            string err = AssetDatabase.ExtractAsset(mat, dst);
            if (!string.IsNullOrEmpty(err)) Debug.LogWarning("[SoldierSetup] материал " + mat.name + ": " + err);
            AssetDatabase.WriteImportSettingsIfDirty(modelPath);
        }
        AssetDatabase.ImportAsset(modelPath, ImportAssetOptions.ForceUpdate);

        var lit = Shader.Find("Universal Render Pipeline/Lit");
        foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { matDir }))
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
            // В игре мод ставит шейдер SodaCharacter, ему нужна только основная текстура:
            // карты нормалей, бликов и т.п. убираем, чтобы они не попали в бандл
            foreach (var prop in UnusedMaps)
                if (m.HasProperty(prop) && m.GetTexture(prop) != null) { m.SetTexture(prop, null); EditorUtility.SetDirty(m); }
            if (m.shader == lit) continue;
            Texture tex = m.HasProperty("_MainTex") ? m.GetTexture("_MainTex") : null;
            Color col = m.HasProperty("_Color") ? m.GetColor("_Color") : Color.white;
            m.shader = lit;
            if (tex != null)
            {
                m.SetTexture("_BaseMap", tex);
                m.SetTexture("_MainTex", tex);
            }
            m.SetColor("_BaseColor", col);
            m.SetFloat("_Smoothness", 0.2f);
            EditorUtility.SetDirty(m);
            Debug.Log("[SoldierSetup] материал " + m.name + " -> URP/Lit, текстура: " + (tex ? tex.name : "нет"));
        }
        AssetDatabase.SaveAssets();
    }

    // ---------- клипы ----------

    static void SetupClips(Avatar avatar)
    {
        var paths = Directory.GetFiles(AnimDir, "*.fbx").Select(p => p.Replace('\\', '/')).ToArray();
        AssetDatabase.StartAssetEditing();
        try
        {
            foreach (var path in paths)
            {
                var imp = (ModelImporter)AssetImporter.GetAtPath(path);
                imp.animationType = ModelImporterAnimationType.Human;
                // Клипы, скачанные с другим персонажем Mixamo, называют кости иначе (mixamorig8:Hips):
                // им свой аватар из файла, Humanoid всё равно ретаргетит их на всех
                if (SameRig(path))
                {
                    imp.avatarSetup = ModelImporterAvatarSetup.CopyFromOther;
                    imp.sourceAvatar = avatar;
                }
                else
                {
                    imp.sourceAvatar = null;
                    imp.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                }
                imp.importAnimation = true;
                imp.materialImportMode = ModelImporterMaterialImportMode.None;
                imp.importBlendShapes = false;
                imp.SaveAndReimport();
            }
        }
        finally { AssetDatabase.StopAssetEditing(); }

        // Второй проход: настройки клипов (defaultClipAnimations есть только после импорта)
        AssetDatabase.StartAssetEditing();
        try
        {
            foreach (var path in paths)
            {
                var imp = (ModelImporter)AssetImporter.GetAtPath(path);
                string name = Path.GetFileNameWithoutExtension(path);
                // "sprinting forward roll" начинается с "sprint", но кувырок не зацикливаем
                bool loop = LoopPrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase))
                            && name.IndexOf("roll", StringComparison.OrdinalIgnoreCase) < 0;
                var clips = imp.defaultClipAnimations;
                foreach (var c in clips)
                {
                    c.name = name;
                    c.loopTime = loop;
                    // Поворот и высоту запекаем в позу; XZ не запекаем, иначе тело уедет от корня
                    c.lockRootRotation = true;
                    c.keepOriginalOrientation = true;
                    c.lockRootHeightY = true;
                    c.keepOriginalPositionY = true;
                    c.lockRootPositionXZ = false;
                    // Обрезка клипа: в "running dive roll" сначала разбег, в конце вставание
                    if (ClipTrim.TryGetValue(name.ToLowerInvariant(), out var trim))
                    {
                        c.firstFrame = trim.first;
                        c.lastFrame = trim.last;
                    }
                }
                imp.clipAnimations = clips;
                imp.SaveAndReimport();
            }
        }
        finally { AssetDatabase.StopAssetEditing(); }
        Debug.Log("[SoldierSetup] клипов настроено: " + paths.Length);
    }

    static bool SameRig(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var key = System.Text.Encoding.ASCII.GetBytes("mixamorig:Hips");
        for (int i = 0; i + key.Length <= bytes.Length; i++)
        {
            int j = 0;
            while (j < key.Length && bytes[i + j] == key[j]) j++;
            if (j == key.Length) return true;
        }
        return false;
    }

    static AnimationClip Clip(string fileName)
    {
        string path = AnimDir + "/" + fileName + ".fbx";
        var clip = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>()
            .FirstOrDefault(c => !c.name.StartsWith("__preview__"));
        if (clip == null) Debug.LogWarning("[SoldierSetup] нет клипа " + path);
        return clip;
    }

    // ---------- Animator Controller ----------

    static AnimatorController BuildController()
    {
        fitJobs.Clear();
        Directory.CreateDirectory(OutDir);
        AssetDatabase.DeleteAsset(ControllerPath);
        var ctrl = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);

        // Параметры, которые выставляет DuckovHumanSoldiers
        ctrl.AddParameter("Speed", AnimatorControllerParameterType.Float);
        ctrl.AddParameter("MoveX", AnimatorControllerParameterType.Float);
        ctrl.AddParameter("MoveZ", AnimatorControllerParameterType.Float);
        ctrl.AddParameter("Moving", AnimatorControllerParameterType.Bool);
        ctrl.AddParameter("Running", AnimatorControllerParameterType.Bool);
        ctrl.AddParameter("Aiming", AnimatorControllerParameterType.Bool);
        ctrl.AddParameter("Firing", AnimatorControllerParameterType.Bool);
        ctrl.AddParameter("Dashing", AnimatorControllerParameterType.Bool);
        ctrl.AddParameter("HandType", AnimatorControllerParameterType.Int);
        ctrl.AddParameter(new AnimatorControllerParameter { name = "DashSpeed", type = AnimatorControllerParameterType.Float, defaultFloat = 1f });

        var sm = ctrl.layers[0].stateMachine;

        var loco = sm.AddState("Locomotion");
        loco.motion = MakeLocomotionTree(ctrl, "Locomotion", "idle");
        var aim = sm.AddState("AimLocomotion");
        aim.motion = MakeLocomotionTree(ctrl, "AimLocomotion", "idle aiming");
        sm.defaultState = loco;

        var toAim = loco.AddTransition(aim);
        toAim.hasExitTime = false;
        toAim.duration = 0.15f;
        toAim.AddCondition(AnimatorConditionMode.If, 0, "Aiming");

        var toLoco = aim.AddTransition(loco);
        toLoco.hasExitTime = false;
        toLoco.duration = 0.25f;
        toLoco.AddCondition(AnimatorConditionMode.IfNot, 0, "Aiming");

        // Смерть: мод запускает Death0..Death11 по имени (случайный), выхода из них нет.
        // Death6..Death11 — те же клипы зеркально (падение в другую сторону)
        int n = DeathClips.Length;
        for (int i = 0; i < n; i++)
        {
            var clip = Clip(DeathClips[i]);
            if (clip == null) continue;
            var st = sm.AddState("Death" + i, new Vector3(500, 60 * i, 0));
            st.motion = clip;
            var mirrored = sm.AddState("Death" + (i + n), new Vector3(750, 60 * i, 0));
            mirrored.motion = clip;
            mirrored.mirror = true;
        }

        // Стейты Dash / Reload / Melee мод запускает по имени, если они есть.
        // Dash — кувырок: любой клип со словом "roll" в имени файла (Mixamo, In Place).
        // Скорость задаёт мод (DashSpeed), чтобы кувырок длился ровно столько, сколько рывок в игре.
        var rollPath = Directory.Exists(AnimDir)
            ? Directory.GetFiles(AnimDir, "*.fbx").Select(p => Path.GetFileNameWithoutExtension(p))
                .FirstOrDefault(f => f.ToLowerInvariant().Contains("roll"))
            : null;
        var rollClip = rollPath != null ? Clip(rollPath) : null;
        if (rollClip != null)
        {
            var dash = sm.AddState("Dash", new Vector3(250, -120, 0));
            dash.motion = rollClip;
            dash.speedParameterActive = true;
            dash.speedParameter = "DashSpeed";
            var back = dash.AddTransition(loco);
            back.hasExitTime = true;
            back.exitTime = 0.9f;
            back.duration = 0.1f;
            Debug.Log("[SoldierSetup] кувырок: " + rollPath);
        }

        // Без оружия все клипы Mixamo держат невидимую винтовку. Свои слои с позой «стоит ровно,
        // руки вдоль тела»; их вес каждый кадр задаёт мод (по умолчанию 0):
        //   Unarmed      — всё тело, стойка без оружия (и продавцы на базе)
        //   UnarmedArms  — только руки, на ходьбе без оружия (ноги идут клипами walk)
        //   UnarmedBody  — спина и голова, на ходьбе без оружия
        var stand = MakeStandClip(ctrl);
        if (stand != null)
        {
            // Если есть клип ходьбы без оружия (Mixamo "Walking", In Place): слой Unarmed — дерево
            // по Speed: стойка → ходьба, ускоренная под скорость. Мод узнаёт об этом по параметру UnarmedWalk.
            var walk = File.Exists(AnimDir + "/" + UnarmedWalkClip + ".fbx") ? Clip(UnarmedWalkClip) : null;
            if (walk != null)
            {
                ctrl.AddParameter("UnarmedWalk", AnimatorControllerParameterType.Bool);
                var tree = new BlendTree
                {
                    name = "UnarmedWalk", blendType = BlendTreeType.Simple1D, blendParameter = "Speed",
                    useAutomaticThresholds = false, hideFlags = HideFlags.HideInHierarchy
                };
                AssetDatabase.AddObjectToAsset(tree, ctrl);
                tree.AddChild(stand, 0f);
                var walkMirrored = MirrorLegs(ctrl, walk, UnarmedWalkLean, UnarmedWalkPitch);
                var walkBent = BendKnees(ctrl, walkMirrored, 2f);
                // У каждой модели свои ноги: под Ch32 и на пол подгоняет BuildPrefab
                fitJobs.Add(new FitJob { Key = walkBent, Mirrored = walkMirrored, Raw = walk, Walk = true });
                var kids = new List<ChildMotion>(tree.children);
                // Стойка смешивается с ходьбой только почти на месте: иначе на медленном шаге
                // половина позы — прямые ноги стойки, и колени почти не гнутся
                foreach (var k in new[] { 0.25f, 1f, 2f, 3f, 4f })
                    kids.Add(new ChildMotion { motion = walkBent, threshold = UnarmedWalkSpeed * k, timeScale = k });
                tree.children = kids.ToArray();
                var standState = AddPoseLayer(ctrl, "Unarmed", tree, null);
                Debug.Log("[SoldierSetup] ходьба без оружия: " + UnarmedWalkClip);

                // Бег с Shift без оружия (по желанию): Mixamo "Running", In Place → "running unarmed.fbx".
                // Скорость клипа задаёт мод параметром UnarmedRunSpeed = скорость / UnarmedRunClipSpeed.
                var run = File.Exists(AnimDir + "/" + UnarmedRunClip + ".fbx") ? Clip(UnarmedRunClip) : null;
                if (run != null)
                {
                    ctrl.AddParameter(new AnimatorControllerParameter { name = "UnarmedRunClipSpeed", type = AnimatorControllerParameterType.Float, defaultFloat = UnarmedRunSpeed });
                    ctrl.AddParameter(new AnimatorControllerParameter { name = "UnarmedRunSpeed", type = AnimatorControllerParameterType.Float, defaultFloat = 1f });
                    var lsm = ctrl.layers[ctrl.layers.Length - 1].stateMachine;
                    var runState = lsm.AddState("Run");
                    var runMirrored = MirrorLegs(ctrl, run, UnarmedRunLean, UnarmedRunPitch);
                    runState.motion = runMirrored;
                    fitJobs.Add(new FitJob { Key = runMirrored, Mirrored = runMirrored, Raw = run, Walk = false });
                    runState.speedParameterActive = true;
                    runState.speedParameter = "UnarmedRunSpeed";
                    var toRun = standState.AddTransition(runState);
                    toRun.hasExitTime = false; toRun.duration = 0.15f;
                    toRun.AddCondition(AnimatorConditionMode.If, 0, "Running");
                    var toStand = runState.AddTransition(standState);
                    toStand.hasExitTime = false; toStand.duration = 0.2f;
                    toStand.AddCondition(AnimatorConditionMode.IfNot, 0, "Running");
                    // Shift на месте — не бежать на месте
                    toRun.AddCondition(AnimatorConditionMode.If, 0, "Moving");
                    var stop = runState.AddTransition(standState);
                    stop.hasExitTime = false; stop.duration = 0.2f;
                    stop.AddCondition(AnimatorConditionMode.IfNot, 0, "Moving");
                    Debug.Log("[SoldierSetup] бег без оружия: " + UnarmedRunClip);
                }
            }
            else AddPoseLayer(ctrl, "Unarmed", stand, null);
            var armsMask = new AvatarMask { name = "UnarmedArmsMask" };
            for (int i = 0; i < (int)AvatarMaskBodyPart.LastBodyPart; i++)
            {
                var part = (AvatarMaskBodyPart)i;
                armsMask.SetHumanoidBodyPartActive(part,
                    part == AvatarMaskBodyPart.LeftArm || part == AvatarMaskBodyPart.RightArm ||
                    part == AvatarMaskBodyPart.LeftFingers || part == AvatarMaskBodyPart.RightFingers);
            }
            AssetDatabase.AddObjectToAsset(armsMask, ctrl);
            AddPoseLayer(ctrl, "UnarmedArms", stand, armsMask);
            // UnarmedBody — спина и голова прямо на ходьбе без оружия (клипы walk сутулые, с винтовкой)
            var bodyMask = new AvatarMask { name = "UnarmedBodyMask" };
            for (int i = 0; i < (int)AvatarMaskBodyPart.LastBodyPart; i++)
            {
                var part = (AvatarMaskBodyPart)i;
                bodyMask.SetHumanoidBodyPartActive(part, part == AvatarMaskBodyPart.Body || part == AvatarMaskBodyPart.Head);
            }
            AssetDatabase.AddObjectToAsset(bodyMask, ctrl);
            AddPoseLayer(ctrl, "UnarmedBody", stand, bodyMask);
        }

        // PistolArms — руки с пистолетом (Mixamo "Pistol Idle" → "pistol idle.fbx"): клипы walk/run
        // держат автомат у плеча, а пистолет держится в вытянутых руках. Ноги остаются от walk/run.
        if (File.Exists(AnimDir + "/" + PistolArmsClip + ".fbx"))
        {
            var pistol = Clip(PistolArmsClip);
            if (pistol != null)
            {
                var pistolMask = new AvatarMask { name = "PistolArmsMask" };
                for (int i = 0; i < (int)AvatarMaskBodyPart.LastBodyPart; i++)
                {
                    var part = (AvatarMaskBodyPart)i;
                    pistolMask.SetHumanoidBodyPartActive(part,
                        part == AvatarMaskBodyPart.LeftArm || part == AvatarMaskBodyPart.RightArm ||
                        part == AvatarMaskBodyPart.LeftFingers || part == AvatarMaskBodyPart.RightFingers);
                }
                AssetDatabase.AddObjectToAsset(pistolMask, ctrl);
                var still = new AnimationClip { name = "pistol arms", frameRate = pistol.frameRate };
                foreach (var b in AnimationUtility.GetCurveBindings(pistol))
                {
                    float v = AnimationUtility.GetEditorCurve(pistol, b).Evaluate(0f);
                    AnimationUtility.SetEditorCurve(still, b, AnimationCurve.Constant(0f, 1f, v));
                }
                var st = AnimationUtility.GetAnimationClipSettings(still); st.loopTime = true;
                AnimationUtility.SetAnimationClipSettings(still, st);
                AssetDatabase.AddObjectToAsset(still, ctrl);
                AddPoseLayer(ctrl, "PistolArms", still, pistolMask);
                Debug.Log("[SoldierSetup] руки с пистолетом: " + PistolArmsClip);
            }
        }

        // Лук (Mixamo, набор с длинным луком): руки из своих клипов, ноги — от walk/run, как у пистолета.
        //   BowArms — «bow idle.fbx» (Standing Idle 01): лук в опущенной левой руке
        //   BowRun  — «bow run.fbx» (Standing Run Forward): руки на бегу
        //   BowAim  — «bow aim walk.fbx» (Standing Aim Walk Forward), один кадр: лук поднят, тетива натянута
        // Вес каждого слоя задаёт мод (Стан, 22.12)
        {
            AvatarMask BowMask(string n)
            {
                var m = new AvatarMask { name = n };
                for (int i = 0; i < (int)AvatarMaskBodyPart.LastBodyPart; i++)
                {
                    var part = (AvatarMaskBodyPart)i;
                    m.SetHumanoidBodyPartActive(part,
                        part == AvatarMaskBodyPart.LeftArm || part == AvatarMaskBodyPart.RightArm ||
                        part == AvatarMaskBodyPart.LeftFingers || part == AvatarMaskBodyPart.RightFingers);
                }
                AssetDatabase.AddObjectToAsset(m, ctrl);
                return m;
            }
#pragma warning disable CS8321
            AnimationClip Still(AnimationClip src, string n, float t)
            {
                var still = new AnimationClip { name = n, frameRate = src.frameRate };
                foreach (var b in AnimationUtility.GetCurveBindings(src))
                {
                    float v = AnimationUtility.GetEditorCurve(src, b).Evaluate(t);
                    AnimationUtility.SetEditorCurve(still, b, AnimationCurve.Constant(0f, 1f, v));
                }
                var st = AnimationUtility.GetAnimationClipSettings(still); st.loopTime = true;
                AnimationUtility.SetAnimationClipSettings(still, st);
                AssetDatabase.AddObjectToAsset(still, ctrl);
                return still;
            }
            // Второй набор (Стан, 22.12): «bow aim idle.fbx» (Standing Aim Idle 01) — стоит с натянутым луком,
            // «bow aim walk.fbx» (Standing Aim Walk Forward) — руки на ходьбе и бегу (бега с луком в наборе нет)
            if (File.Exists(AnimDir + "/bow aim idle.fbx"))
            {
                var c = Clip("bow aim idle");
                if (c != null) { AddPoseLayer(ctrl, "BowArms", c, BowMask("BowArmsMask")); Debug.Log("[SoldierSetup] руки с луком: bow aim idle"); }
            }
            if (File.Exists(AnimDir + "/bow aim walk.fbx"))
            {
                var c = Clip("bow aim walk");
                if (c != null) { AddPoseLayer(ctrl, "BowRun", c, BowMask("BowRunMask")); Debug.Log("[SoldierSetup] руки с луком на ходу: bow aim walk"); }
            }
        }

        EditorUtility.SetDirty(ctrl);
        AssetDatabase.SaveAssets();
        Debug.Log("[SoldierSetup] контроллер: " + ControllerPath);
        return ctrl;
    }

    static AnimatorState AddPoseLayer(AnimatorController ctrl, string name, Motion clip, AvatarMask mask)
    {
        var lsm = new AnimatorStateMachine { name = name, hideFlags = HideFlags.HideInHierarchy };
        AssetDatabase.AddObjectToAsset(lsm, ctrl);
        var st = lsm.AddState("Stand");
        st.motion = clip;
        ctrl.AddLayer(new AnimatorControllerLayer
        {
            name = name,
            stateMachine = lsm,
            avatarMask = mask,
            blendingMode = AnimatorLayerBlendingMode.Override,
            defaultWeight = 0f
        });
        return st;
    }

    // Клип ходьбы без оружия (по желанию): Mixamo "Walking", In Place, сохранить как "walking unarmed.fbx".
    // Скорость, с которой он шагает при timeScale 1, м/с
    // В Pistol Idle пистолет поднят стволом вверх у лица, в Pistol Walk — в вытянутых руках вперёд.
    // Берём руки из Pistol Walk, одним кадром: качание рук на месте было бы лишним
    const string PistolArmsClip = "pistol idle"; // Pistol Idle с Character Arm Space 35: руки вместе обхватывают пистолет (Стан, 18.12)
    const string UnarmedWalkClip = "walking unarmed";
    const float UnarmedWalkSpeed = 1.75f; // замер 1.5, Стану шаг казался частым — на 15% медленнее
    // То же для бега: Mixamo "Running", In Place → "running unarmed.fbx"
    const string UnarmedRunClip = "running unarmed";
    // Наклон корпуса. В Running на родном скелете тело наклонено вперёд на ~13°, а при переносе
    // на наших солдат наклон теряется (−2°). Возвращаем его поворотом всего тела (pitch, градусы).
    // Ходьба в клипе почти вертикальная: там только лёгкий наклон. Мышцы спины не трогаем (lean = 0),
    // иначе выпячивается живот.
    const float UnarmedWalkLean = -0.06f; // чуть ссутулить: без этого спина прогнута
    const float UnarmedRunLean = 0f;
    const float UnarmedWalkPitch = 8f; // 3° — Стан: тело дугой назад, живот вперёд
    const float UnarmedRunPitch = 14f;
    const float UnarmedRunSpeed = 4.7f; // замерено по опорной стопе

    // Мышцы Humanoid для стойки без оружия (подобраны по рендерам); остальные мышцы тела — 0
    static readonly Dictionary<string, float> StandMuscles = new Dictionary<string, float>
    {
        { "Left Upper Leg Front-Back", 0.5f }, { "Right Upper Leg Front-Back", 0.5f },
        { "Left Lower Leg Stretch", 1f }, { "Right Lower Leg Stretch", 1f },
        // Руки чуть отведены от тела и слегка согнуты в локтях, не «по швам»
        { "Left Arm Down-Up", -0.54f }, { "Right Arm Down-Up", -0.54f },
        { "Left Arm Front-Back", 0.05f }, { "Right Arm Front-Back", 0.05f },
        { "Left Forearm Stretch", 0.85f }, { "Right Forearm Stretch", 0.85f },
    };

    /// <summary>
    /// Клип «стоит ровно, руки вдоль тела»: кривые мышц Humanoid. Корень по высоте поднят так,
    /// чтобы выпрямленные ноги стояли на полу там же, где ступни в idle.
    /// </summary>
    static AnimationClip MakeStandClip(AnimatorController ctrl)
    {
        var idle = Clip("idle");
        var charModel = AssetDatabase.LoadAssetAtPath<GameObject>(CharacterPath);
        if (idle == null || charModel == null) return null;

        // Насколько выше ставить тело: ступни в idle и в стойке при одном положении корпуса
        float lift = 0f;
        var go = (GameObject)UnityEngine.Object.Instantiate(charModel);
        try
        {
            var a = go.GetComponentInChildren<Animator>();
            if (a != null && a.isHuman)
            {
                idle.SampleAnimation(go, 0.3f);
                float idleFoot = FootY(a);
                var h = new HumanPoseHandler(a.avatar, a.transform);
                var pose = new HumanPose();
                h.GetHumanPose(ref pose);
                for (int i = 0; i < pose.muscles.Length; i++)
                    pose.muscles[i] = StandMuscles.TryGetValue(HumanTrait.MuscleName[i], out var v) ? v : 0f;
                pose.bodyRotation = Quaternion.identity;
                h.SetHumanPose(ref pose);
                lift = (idleFoot - FootY(a)) / Mathf.Max(0.1f, a.humanScale);
                h.Dispose();
            }
        }
        finally { UnityEngine.Object.DestroyImmediate(go); }

        var clip = new AnimationClip { name = "stand unarmed", frameRate = 30 };
        const float len = 4f;
        foreach (var b in AnimationUtility.GetCurveBindings(idle))
        {
            if (b.type != typeof(Animator)) continue;
            string p = b.propertyName;
            AnimationCurve curve;
            if (p.StartsWith("RootT."))
            {
                var src = AnimationUtility.GetEditorCurve(idle, b);
                float v = src != null && src.length > 0 ? src.Evaluate(0.3f) : 0f;
                if (p == "RootT.y") v += lift;
                curve = AnimationCurve.Constant(0f, len, v);
            }
            else if (p.StartsWith("RootQ."))
                curve = AnimationCurve.Constant(0f, len, p == "RootQ.w" ? 1f : 0f);
            else if (p.Contains("T.") || p.Contains("Q.")) continue; // цели IK рук и ног
            else
            {
                // Мышцы пальцев в клипе: "LeftHand.Index.1 Stretched" = "Left Index 1 Stretched"
                string m = p.Replace("LeftHand.", "Left ").Replace("RightHand.", "Right ").Replace('.', ' ');
                float v = StandMuscles.TryGetValue(m, out var sv) ? sv : 0f;
                // Пальцы чуть согнуты
                if (m.Contains("Stretched") && !m.Contains("Thumb")) v = 0.25f;
                curve = AnimationCurve.Constant(0f, len, v);
                // Дыхание: грудь чуть поднимается
                if (m == "Chest Front-Back")
                    curve = new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(len / 2, 0.06f), new Keyframe(len, 0f));
            }
            AnimationUtility.SetEditorCurve(clip, b, curve);
        }
        var settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = true;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
        AssetDatabase.AddObjectToAsset(clip, ctrl);
        Debug.Log("[SoldierSetup] стойка без оружия, подъём корня " + lift.ToString("0.000"));
        return clip;
    }

    /// <summary>
    /// Клипы Mixamo Walking/Running скачаны с другим персонажем, и левая сторона ретаргетится
    /// криво (скрутка стопы в беге до -3.4 при норме ±0.5, левая стопа в ходьбе развёрнута
    /// наружу, левое предплечье перекручено): ступни и руки разлетаются. Шаг симметричен, поэтому:
    ///   левые нога и рука = правые со сдвигом на полцикла;
    ///   наклоны и скрутки позвоночника, шеи, головы — антисимметричны через полцикла;
    ///   отведение бёдер почти убрано, скрутки ног вдвое меньше, руки не поднимаются в стороны.
    /// </summary>
    static AnimationClip MirrorLegs(AnimatorController ctrl, AnimationClip src, float lean, float pitch)
    {
        var clip = new AnimationClip { name = src.name + " fixed", frameRate = src.frameRate };
        float len = src.length, half = len / 2f;
        const int n = 60;
        AnimationCurve Sample(System.Func<float, float> f)
        {
            var keys = new List<Keyframe>();
            for (int i = 0; i <= n; i++) { float t = len * i / n; keys.Add(new Keyframe(t, f(t))); }
            return new AnimationCurve(keys.ToArray());
        }
        foreach (var b in AnimationUtility.GetCurveBindings(src))
        {
            var curve = AnimationUtility.GetEditorCurve(src, b);
            string p = b.propertyName;
            if (b.type == typeof(Animator) && !p.Contains("T.") && !p.Contains("Q.") && !p.Contains("Hand."))
            {
                bool limb = p.Contains("Leg") || p.Contains("Foot") || p.Contains("Toes") ||
                            p.Contains("Shoulder") || p.Contains("Arm") || p.Contains("Forearm") || p.Contains("Hand ");
                if (p.StartsWith("Left ") && limb)
                {
                    var rb = b; rb.propertyName = "Right " + p.Substring(5);
                    var right = AnimationUtility.GetEditorCurve(src, rb);
                    if (right != null) curve = Sample(t => right.Evaluate((t + half) % len));
                }
                else if (!limb && (p.Contains("Left-Right")))
                {
                    var c0 = curve;
                    curve = Sample(t => (c0.Evaluate(t) - c0.Evaluate((t + half) % len)) * 0.5f);
                }
                var c = curve;
                if (p.Contains("Upper Leg In-Out")) curve = Sample(t => Mathf.Clamp(c.Evaluate(t), -0.1f, 0.05f));
                else if (p.Contains("Leg Twist") || p.Contains("Foot Twist")) curve = Sample(t => c.Evaluate(t) * 0.5f);
                else if (p.EndsWith("Arm Down-Up")) curve = Sample(t => Mathf.Min(c.Evaluate(t), -0.3f));
                // Наклон корпуса вперёд: без него солдат идёт «доской» и будто выкидывает ноги
                else if (p == "Spine Front-Back" || p == "Chest Front-Back") curve = Sample(t => c.Evaluate(t) + lean);
            }
            AnimationUtility.SetEditorCurve(clip, b, curve);
        }
        // Наклон всего тела вперёд от стоп (pitch, градусы): как у идущего/бегущего человека —
        // плечи впереди таза, а не живот вперёд
        var qb = AnimationUtility.GetCurveBindings(src).Where(x => x.type == typeof(Animator) && x.propertyName.StartsWith("RootQ.")).ToArray();
        if (qb.Length == 4 && Mathf.Abs(pitch) > 0.01f)
        {
            AnimationCurve Get(string c) => AnimationUtility.GetEditorCurve(src, qb.First(x => x.propertyName == "RootQ." + c));
            var cx = Get("x"); var cy = Get("y"); var cz = Get("z"); var cw = Get("w");
            var tilt = Quaternion.AngleAxis(pitch, Vector3.right);
            var kx = new List<Keyframe>(); var ky = new List<Keyframe>(); var kz = new List<Keyframe>(); var kw = new List<Keyframe>();
            for (int i = 0; i <= n; i++)
            {
                float t = len * i / n;
                var q = new Quaternion(cx.Evaluate(t), cy.Evaluate(t), cz.Evaluate(t), cw.Evaluate(t)).normalized;
                // Наклон вокруг оси «вправо» в осях корня (yaw тела сохраняется)
                q = tilt * q;
                kx.Add(new Keyframe(t, q.x)); ky.Add(new Keyframe(t, q.y)); kz.Add(new Keyframe(t, q.z)); kw.Add(new Keyframe(t, q.w));
            }
            foreach (var x in qb)
            {
                var keys = x.propertyName.EndsWith("x") ? kx : x.propertyName.EndsWith("y") ? ky : x.propertyName.EndsWith("z") ? kz : kw;
                AnimationUtility.SetEditorCurve(clip, x, new AnimationCurve(keys.ToArray()));
            }
        }
        var settings = AnimationUtility.GetAnimationClipSettings(src);
        settings.loopTime = true;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
        AssetDatabase.AddObjectToAsset(clip, ctrl);
        return clip;
    }

    /// <summary>
    /// В Walking на наших моделях колено сгибается всего на ~35°, походка на прямых ногах.
    /// Сгиб колена (Lower Leg Stretch ниже 1) усиливаем в factor раз.
    /// </summary>
    static AnimationClip BendKnees(AnimatorController ctrl, AnimationClip src, float factor)
    {
        var clip = new AnimationClip { name = src.name + " knees", frameRate = src.frameRate };
        float len = src.length;
        foreach (var b in AnimationUtility.GetCurveBindings(src))
        {
            var curve = AnimationUtility.GetEditorCurve(src, b);
            if (b.type == typeof(Animator) && b.propertyName.EndsWith("Lower Leg Stretch"))
            {
                var keys = new List<Keyframe>();
                const int n = 60;
                for (int i = 0; i <= n; i++)
                {
                    float t = len * i / n, v = curve.Evaluate(t);
                    keys.Add(new Keyframe(t, v < 1f ? 1f - (1f - v) * factor : v));
                }
                curve = new AnimationCurve(keys.ToArray());
            }
            AnimationUtility.SetEditorCurve(clip, b, curve);
        }
        var settings = AnimationUtility.GetAnimationClipSettings(src);
        settings.loopTime = true;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
        AssetDatabase.AddObjectToAsset(clip, ctrl);
        return clip;
    }

    // Клипы Mixamo, которые подгоняются под каждую модель (BuildPrefab, через override):
    // ключ в контроллере, его основа (с зеркальными ногами, без доработок) и сырой клип Ch32
    class FitJob { public AnimationClip Key, Mirrored, Raw; public bool Walk; }
    static readonly List<FitJob> fitJobs = new List<FitJob>();

    /// <summary>
    /// Walking и Running сняты на Ch32, и при переносе на наши модели ноги ведут себя иначе, чем в
    /// клипе: в ходьбе бёдра на 12° позади, колени и носки висят назад-вниз, подошва уходит в пол до
    /// 12 см. Стану казалось, что тело подаётся вперёд, а ниже колена лишний сустав. Проигрываем
    /// клип на Ch32 и на модели, и в каждом кадре подгоняем мышцы бедра, голени и стопы так, чтобы
    /// углы ног (вид сбоку) были как у Ch32. Потом ставим на пол: в ходьбе в каждом кадре нижняя
    /// точка подошвы на полу (одна нога всегда на земле), в беге — самая низкая точка за цикл.
    /// </summary>
    static AnimationClip FitToModel(UnityEngine.Object container, FitJob job, string modelPath, Avatar avatar, string who)
    {
        string rawPath = AssetDatabase.GetAssetPath(job.Raw);
        var srcGo = (GameObject)UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(rawPath));
        var go = (GameObject)UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(modelPath));
        try
        {
            var srcAnim = srcGo.GetComponent<Animator>();
            if (srcAnim == null || !srcAnim.isHuman) return job.Key;
            srcGo.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            var anim = go.GetComponent<Animator>() ?? go.AddComponent<Animator>();
            anim.avatar = avatar;
            anim.applyRootMotion = false;
            anim.Rebind();
            var smrs = go.GetComponentsInChildren<SkinnedMeshRenderer>();
            var mesh = new Mesh();
            float MinY()
            {
                float m = float.MaxValue;
                foreach (var r in smrs)
                {
                    r.BakeMesh(mesh, true);
                    var tr = r.transform;
                    foreach (var v in mesh.vertices) { float y = tr.TransformPoint(v).y; if (y < m) m = y; }
                }
                return m;
            }
            // Угол звена ноги в плоскости «вперёд-вверх»: 0 — вниз, плюс — вперёд
            float Seg(Animator a, HumanBodyBones from, HumanBodyBones to)
            {
                var f = a.GetBoneTransform(from); var t = a.GetBoneTransform(to);
                if (f == null || t == null) return 0f;
                var d = t.position - f.position;
                return Mathf.Atan2(d.z, -d.y) * Mathf.Rad2Deg;
            }
            HumanBodyBones[] Bones(bool left) => left
                ? new[] { HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes }
                : new[] { HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, HumanBodyBones.RightToes };
            float[] Angles(Animator a, bool left)
            {
                var b = Bones(left);
                return new[] { Seg(a, b[0], b[1]), Seg(a, b[1], b[2]), Seg(a, b[2], b[3]) };
            }

            // Стопа в стойке у двух скелетов лежит по-разному: сравниваем отклонение от стойки
            var idle = Clip("idle");
            if (idle == null) return job.Key;
            idle.SampleAnimation(go, 0f);
            float flatOurs = Angles(anim, false)[2];
            var srcIdlePose = new HumanPose();
            var srcHandler = new HumanPoseHandler(srcAnim.avatar, srcGo.transform);
            srcHandler.GetHumanPose(ref srcIdlePose);
            for (int i = 0; i < srcIdlePose.muscles.Length; i++) srcIdlePose.muscles[i] = 0f;
            srcIdlePose.muscles[Array.IndexOf(HumanTrait.MuscleName, "Right Upper Leg Front-Back")] = 0.5f;
            srcIdlePose.muscles[Array.IndexOf(HumanTrait.MuscleName, "Right Lower Leg Stretch")] = 1f;
            var ourIdle = new HumanPose();
            var handler = new HumanPoseHandler(avatar, go.transform);
            // Одинаковая стойка мышцами на обоих скелетах — от неё и меряем угол стопы
            srcHandler.SetHumanPose(ref srcIdlePose);
            float flatSrc = Angles(srcAnim, false)[2];
            handler.GetHumanPose(ref ourIdle);
            for (int i = 0; i < ourIdle.muscles.Length; i++) ourIdle.muscles[i] = srcIdlePose.muscles[i];
            handler.SetHumanPose(ref ourIdle);
            flatOurs = Angles(anim, false)[2];

            string[] side = { "Left ", "Right " };
            string[] muscle = { "Upper Leg Front-Back", "Lower Leg Stretch", "Foot Up-Down" };
            var idx = new int[2, 3];
            for (int s = 0; s < 2; s++)
                for (int k = 0; k < 3; k++)
                {
                    idx[s, k] = Array.IndexOf(HumanTrait.MuscleName, side[s] + muscle[k]);
                    if (idx[s, k] < 0) return job.Key;
                }

            float len = job.Mirrored.length, half = len / 2f;
            const int n = 60;
            var keys = new List<Keyframe>[2, 3];
            for (int s = 0; s < 2; s++) for (int k = 0; k < 3; k++) keys[s, k] = new List<Keyframe>();
            var lift = new float[n + 1];
            var pose = new HumanPose();
            float worstBefore = 0f, worstAngle = 0f;
            for (int i = 0; i <= n; i++)
            {
                float t = len * (i % n) / n; // последний кадр = первый: цикл без шва
                // Цель: правая нога Ch32 в t, левая — правая же через полцикла (левая сторона Ch32 кривая)
                var target = new float[2][];
                job.Raw.SampleAnimation(srcGo, (t + half) % len);
                target[0] = Angles(srcAnim, false);
                job.Raw.SampleAnimation(srcGo, t);
                target[1] = Angles(srcAnim, false);
                for (int s = 0; s < 2; s++) target[s][2] += flatOurs - flatSrc;

                job.Mirrored.SampleAnimation(go, t);
                worstBefore = Mathf.Min(worstBefore, MinY());
                handler.GetHumanPose(ref pose);
                for (int s = 0; s < 2; s++)
                {
                    bool left = s == 0;
                    for (int pass = 0; pass < 3; pass++)
                        for (int k = 0; k < 3; k++)
                        {
                            int m = idx[s, k];
                            for (int it = 0; it < 6; it++)
                            {
                                handler.SetHumanPose(ref pose);
                                float err = Angles(anim, left)[k] - target[s][k];
                                if (pass == 0 && it == 0) worstAngle = Mathf.Max(worstAngle, Mathf.Abs(err));
                                if (Mathf.Abs(err) < 0.3f) break;
                                // Наклон по мышце численно: у разных мышц и скелетов знак разный
                                float m0 = pose.muscles[m];
                                pose.muscles[m] = m0 + 0.02f;
                                handler.SetHumanPose(ref pose);
                                float slope = (Angles(anim, left)[k] - target[s][k] - err) / 0.02f;
                                if (Mathf.Abs(slope) < 1f) { pose.muscles[m] = m0; break; }
                                pose.muscles[m] = Mathf.Clamp(m0 - err / slope, -1.5f, 1.5f);
                            }
                        }
                }
                handler.SetHumanPose(ref pose);
                for (int s = 0; s < 2; s++)
                    for (int k = 0; k < 3; k++)
                        keys[s, k].Add(new Keyframe(len * i / n, pose.muscles[idx[s, k]]));
                lift[i] = -MinY();
            }

            // На пол. В ходьбе — в каждом кадре, со сглаживанием (без рывков при смене опорной ноги),
            // в беге (есть полёт) — одна поправка на весь цикл
            var liftS = new float[n + 1];
            if (job.Walk)
            {
                for (int i = 0; i < n; i++)
                    liftS[i] = (lift[(i - 1 + n) % n] + 2f * lift[i] + lift[(i + 1) % n]) / 4f;
                liftS[n] = liftS[0];
            }
            else
            {
                float l = lift.Take(n).Max(); // самая низкая точка цикла (наибольший подъём) — на пол
                for (int i = 0; i <= n; i++) liftS[i] = l;
            }
            float scale = anim.humanScale > 0.01f ? anim.humanScale : 1f;

            var clip = new AnimationClip { name = job.Key.name + " " + who, frameRate = job.Mirrored.frameRate };
            foreach (var b in AnimationUtility.GetCurveBindings(job.Mirrored))
            {
                var curve = AnimationUtility.GetEditorCurve(job.Mirrored, b);
                if (b.type == typeof(Animator))
                {
                    for (int s = 0; s < 2; s++)
                        for (int k = 0; k < 3; k++)
                            if (b.propertyName == side[s] + muscle[k]) curve = new AnimationCurve(keys[s, k].ToArray());
                    if (b.propertyName == "RootT.y")
                    {
                        var c = curve;
                        var k2 = new List<Keyframe>();
                        for (int i = 0; i <= n; i++) { float t = len * i / n; k2.Add(new Keyframe(t, c.Evaluate(len * (i % n) / n) + liftS[i] / scale)); }
                        curve = new AnimationCurve(k2.ToArray());
                    }
                }
                AnimationUtility.SetEditorCurve(clip, b, curve);
            }
            var settings = AnimationUtility.GetAnimationClipSettings(job.Mirrored);
            settings.loopTime = true;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
            AssetDatabase.AddObjectToAsset(clip, container);
            Debug.Log("[SoldierSetup] " + who + ": " + job.Raw.name + " — углы ног расходились с Ch32 до " + worstAngle.ToString("0") +
                      "°, подошва уходила в пол на " + (-worstBefore * 100f).ToString("0") + " см — подогнано");
            return clip;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(go);
            UnityEngine.Object.DestroyImmediate(srcGo);
        }
    }

    static float FootY(Animator a)
    {
        var l = a.GetBoneTransform(HumanBodyBones.LeftFoot);
        var r = a.GetBoneTransform(HumanBodyBones.RightFoot);
        return Mathf.Min(l != null ? l.position.y : 0f, r != null ? r.position.y : 0f);
    }

    static BlendTree MakeLocomotionTree(AnimatorController ctrl, string name, string idleClip)
    {
        var tree = new BlendTree
        {
            name = name,
            blendType = BlendTreeType.FreeformDirectional2D,
            blendParameter = "MoveX",
            blendParameterY = "MoveZ",
            useAutomaticThresholds = false,
            hideFlags = HideFlags.HideInHierarchy
        };
        AssetDatabase.AddObjectToAsset(tree, ctrl);

        AddChild(tree, idleClip, Vector2.zero);
        AddRing(tree, "walk", WalkRadius);
        AddRing(tree, "run", RunRadius);
        AddRing(tree, "sprint", SprintRadius);
        return tree;
    }

    // 8 направлений Mixamo: "left"/"right" — движение влево/вправо относительно взгляда
    static readonly (string suffix, Vector2 dir)[] Directions =
    {
        ("forward", new Vector2(0, 1)),
        ("forward right", new Vector2(1, 1).normalized),
        ("right", new Vector2(1, 0)),
        ("backward right", new Vector2(1, -1).normalized),
        ("backward", new Vector2(0, -1)),
        ("backward left", new Vector2(-1, -1).normalized),
        ("left", new Vector2(-1, 0)),
        ("forward left", new Vector2(-1, 1).normalized),
    };

    static void AddRing(BlendTree tree, string gait, float radius)
    {
        foreach (var (suffix, dir) in Directions)
            AddChild(tree, gait + " " + suffix, dir * radius);
    }

    static void AddChild(BlendTree tree, string clipName, Vector2 pos)
    {
        var clip = Clip(clipName);
        if (clip != null) tree.AddChild(clip, pos);
    }

    // ---------- префаб ----------

    static void BuildPrefab(string modelPath, Avatar avatar, AnimatorController ctrl, string prefabPath, string prefabName)
    {
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
        var go = (GameObject)PrefabUtility.InstantiatePrefab(model);
        PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        go.name = prefabName;
        go.transform.position = Vector3.zero;
        go.transform.rotation = Quaternion.identity;
        foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            if (ExtraMeshes.Contains(r.name)) UnityEngine.Object.DestroyImmediate(r.gameObject);

        var animator = go.GetComponent<Animator>() ?? go.AddComponent<Animator>();
        animator.avatar = avatar;
        animator.runtimeAnimatorController = ctrl;
        // Ходьба без оружия, поставленная на пол под стопы этой модели: свой клип через override
        if (fitJobs.Count > 0)
        {
            string aocPath = Path.ChangeExtension(prefabPath, null) + " walk.overrideController";
            AssetDatabase.DeleteAsset(aocPath);
            var aoc = new AnimatorOverrideController(ctrl) { name = prefabName + " walk" };
            AssetDatabase.CreateAsset(aoc, aocPath);
            bool any = false;
            foreach (var job in fitJobs)
            {
                var fitted = FitToModel(aoc, job, modelPath, avatar, prefabName);
                if (fitted != job.Key) { aoc[job.Key] = fitted; any = true; }
            }
            if (any)
            {
                EditorUtility.SetDirty(aoc);
                animator.runtimeAnimatorController = aoc;
                AssetImporter.GetAtPath(aocPath).SetAssetBundleNameAndVariant(BundleName, "");
            }
        }
        animator.applyRootMotion = false;
        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

        foreach (var smr in go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            smr.updateWhenOffscreen = true;

        // Точка крепления игрового оружия. Ориентация = ориентация тела в T-позе,
        // дальше подстраивается weaponRot* в config.ini мода.
        // Кость руки берём из Humanoid-аватара: у моделей Mixamo бывает префикс mixamorig1: и т.п.
        var hand = animator.GetBoneTransform(HumanBodyBones.RightHand) ?? FindDeep(go.transform, RightHandBone)
                   ?? throw new Exception("нет кости правой руки в " + modelPath);
        var locator = new GameObject("RightHandLocator").transform;
        locator.SetParent(hand, false);
        locator.localPosition = Vector3.zero;
        locator.rotation = go.transform.rotation;

        Directory.CreateDirectory(Path.GetDirectoryName(prefabPath));
        PrefabUtility.SaveAsPrefabAsset(go, prefabPath);
        UnityEngine.Object.DestroyImmediate(go);

        AssetImporter.GetAtPath(prefabPath).SetAssetBundleNameAndVariant(BundleName, "");
        AssetDatabase.RemoveUnusedAssetBundleNames();
        Debug.Log("[SoldierSetup] префаб: " + prefabPath);
    }

    static Transform FindDeep(Transform root, string name)
    {
        if (root.name == name) return root;
        foreach (Transform c in root)
        {
            var r = FindDeep(c, name);
            if (r != null) return r;
        }
        return null;
    }

    static string Sanitize(string s)
    {
        foreach (var ch in Path.GetInvalidFileNameChars()) s = s.Replace(ch, '_');
        return s.Replace(':', '_');
    }
}
