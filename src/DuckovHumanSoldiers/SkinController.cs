using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace DuckovHumanSoldiers
{
    /// <summary>
    /// Солдат на одном персонаже (игрок или враг). Вешается на GameObject его CharacterModel,
    /// поэтому уничтожается вместе с персонажем. Прячет утку, переносит оружие в руку солдата,
    /// каждый кадр передаёт аниматору состояние персонажа.
    /// </summary>
    public class SkinController : MonoBehaviour
    {
        private const string Tag = "[DuckovHumanSoldiers] ";
        private const string RightHandLocatorName = "RightHandLocator";
        private const string TargetShaderName = "SodaCraft/SodaCharacter";
        private const int DeathClipCount = 12; // 6 клипов + 6 зеркальных
        private static int lastDeath = -1;

        // Сокеты утки, в которых лежат предметы в руках: их рендеры не прячем
        private static readonly string[] HandSocketNames =
        {
            "RightHandSocket", "LeftHandSocket", "MeleeWeaponSocket", "TestBowSocket"
        };

        internal static readonly FieldInfo RightHandSocketField =
            typeof(CharacterModel).GetField("rightHandSocket", BindingFlags.Instance | BindingFlags.NonPublic);
        internal static readonly FieldInfo MeleeSocketField =
            typeof(CharacterModel).GetField("meleeWeaponSocket", BindingFlags.Instance | BindingFlags.NonPublic);
        internal static readonly FieldInfo LeftHandSocketField =
            typeof(CharacterModel).GetField("lefthandSocket", BindingFlags.Instance | BindingFlags.NonPublic);

        private static Shader sodaShader;

        public CharacterMainControl Character { get; private set; }
        public bool IsPlayer { get; private set; }
        public string PrefabName { get; private set; }
        /// <summary>Манекен тира: модель выбрана по кругу из dummyModels</summary>
        public bool IsDummy { get; internal set; }

        private Config cfg;
        private CharacterModel model;
        private GameObject instance;
        private Animator anim;
        private readonly HashSet<int> animParams = new HashSet<int>();
        private readonly List<Transform> handSockets = new List<Transform>();
        private readonly List<Renderer> hiddenRenderers = new List<Renderer>();
        // Рендеры утки, спрятанные прежней моделью (смена модели через ForceSkin): новая вернёт их при снятии
        private static readonly Dictionary<int, List<Renderer>> leftHidden = new Dictionary<int, List<Renderer>>();
        private readonly Dictionary<Animator, AnimatorCullingMode> duckAnimators = new Dictionary<Animator, AnimatorCullingMode>();
        private Transform originalRightSocket;
        private Transform weaponSocket;
        private readonly List<HandSocket> extraSockets = new List<HandSocket>();
        private float nextHideTime;
        private bool detached;
        private VoiceWatcher voice;

        private bool triggerHeld;
        private float aimUntil;
        private float firingUntil;
        private bool wasDashing;

        private float Scale => IsPlayer ? cfg.Scale : cfg.EnemyScale;

        internal static SkinController Attach(CharacterMainControl character, GameObject prefab, Config cfg, bool isPlayer)
        {
            var model = character.characterModel;
            var c = model.gameObject.AddComponent<SkinController>();
            c.Init(character, model, prefab, cfg, isPlayer);
            return c;
        }

        private void Init(CharacterMainControl character, CharacterModel characterModel, GameObject prefab, Config config, bool isPlayer)
        {
            Character = character;
            model = characterModel;
            cfg = config;
            IsPlayer = isPlayer;
            PrefabName = prefab.name;

            instance = Instantiate(prefab, model.transform, false);
            instance.name = "DuckovHumanSoldiersInstance";
            ApplyTransform();
            SetLayerRecursive(instance.transform, model.gameObject.layer);

            anim = instance.GetComponentInChildren<Animator>();
            if (anim != null)
            {
                anim.applyRootMotion = false;
                anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                foreach (var p in anim.parameters) animParams.Add(p.nameHash);
                // Враги не должны шагать в такт: сдвигаем начало цикла
                if (!isPlayer) anim.Play(0, 0, Random.value);
                relaxedArms = new RelaxedArms(anim, instance.transform);
                standLayer = anim.GetLayerIndex("Unarmed");
                armsLayer = anim.GetLayerIndex("UnarmedArms");
                bodyLayer = anim.GetLayerIndex("UnarmedBody");
                pistolLayer = anim.GetLayerIndex("PistolArms");
                bowLayer = anim.GetLayerIndex("BowArms"); bowRunLayer = anim.GetLayerIndex("BowRun"); bowAimLayer = anim.GetLayerIndex("BowAim");
                hasUnarmedWalk = animParams.Contains(Animator.StringToHash("UnarmedWalk"));
                foreach (var p in anim.parameters)
                    if (p.name == "UnarmedRunClipSpeed") unarmedRunClipSpeed = p.defaultFloat;
            }

            foreach (var n in HandSocketNames)
            {
                var t = FindDeep(model.transform, n);
                if (t != null) handSockets.Add(t);
            }

            // Утка невидима, но её аниматор должен работать: от него берём поворот оружия
            foreach (var a in model.GetComponentsInChildren<Animator>(true))
            {
                if (a.transform.IsChildOf(instance.transform)) continue;
                duckAnimators[a] = a.cullingMode;
                a.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            }

            if (cfg.AttachWeapon) AttachWeaponSocket();
            if (cfg.AttachWeapon) AttachExtraSockets();

            Character.OnHoldAgentChanged += OnHoldAgentChanged;
            Character.OnTriggerInputUpdateEvent += OnTriggerInput;
            Character.OnActionStartEvent += OnActionStart;
            Character.OnAttackEvent += OnAttack;
            Character.OnShootEvent += OnShoot;
            Character.OnSkillStartReleaseEvent += OnThrow;
            Application.onBeforeRender += BowStringToFingers;

            if (!isPlayer && cfg.Voices) voice = new VoiceWatcher(character, () => instance, cfg, Voices.GroupFor(PrefabName));

            int modelId = model.GetInstanceID();
            if (leftHidden.TryGetValue(modelId, out var left)) { hiddenRenderers.AddRange(left); leftHidden.Remove(modelId); }
            bornAt = Time.unscaledTime;
            HideDuck();
            if (isPlayer) Debug.Log(Tag + "модель " + PrefabName + " надета на игрока");
        }

        /// <summary>Снять солдата и вернуть утку (выключение мода, смена настроек).</summary>
        /// <param name="keepDuckHidden">Сразу наденется другая модель: утку не показываем и на кадр</param>
        public void Detach(bool keepDuckHidden = false)
        {
            if (detached) return;
            detached = true;
            Unsubscribe();

            // Сначала вернуть оружие в руку утки, иначе оно уничтожится вместе с солдатом
            bool moved = RestoreExtraSockets();
            if (model != null && originalRightSocket != null && RightHandSocketField != null)
            {
                RightHandSocketField.SetValue(model, originalRightSocket);
                moved = true;
            }
            if (moved) ReequipHeldItem();
            RestoreHitCapsule();
            foreach (var kv in duckAnimators)
                if (kv.Key != null) kv.Key.cullingMode = kv.Value;
            if (keepDuckHidden) leftHidden[model.GetInstanceID()] = hiddenRenderers;
            else
                foreach (var r in hiddenRenderers)
                    if (r != null) r.enabled = true;

            if (instance != null) Destroy(instance);
            Destroy(this);
        }

        /// <summary>
        /// Персонаж погиб: игра сразу удаляет его, поэтому солдат отцепляется и проигрывает
        /// анимацию смерти. С коробкой лута тело становится её дочерним объектом и живёт, пока
        /// есть коробка; без неё исчезает через corpseSeconds.
        /// </summary>
        public GameObject Die(Transform lootBox, bool keep = false)
        {
            if (detached || instance == null) return null;
            detached = true;
            Unsubscribe();
            voice?.SilenceAll();
            magicArm.Set(false, anim, null, weaponSocket); // тело лежит со своей рукой
            if (fingersHidden) { fingersHidden = false; TwinGuns.HideFingers(anim, false); }
            if (anim != null)
            {
                anim.speed = 1f; // спринт мог ускорить аниматор
                // Все слои поверх смерти: и без оружия, и руки с пистолетом или луком. Иначе убитый
                // с пистолетом лежит, держа руки перед собой (Стан, 24.12)
                for (int i = 1; i < anim.layerCount; i++) anim.SetLayerWeight(i, 0f);
            }

            // Оружие возвращаем утке: оно исчезнет вместе с ней или выпадет в лут
            if (weaponSocket != null && originalRightSocket != null)
            {
                for (int i = weaponSocket.childCount - 1; i >= 0; i--)
                    weaponSocket.GetChild(i).SetParent(originalRightSocket, false);
                if (model != null && RightHandSocketField != null)
                    RightHandSocketField.SetValue(model, originalRightSocket);
            }
            RestoreExtraSockets();

            var corpse = instance;
            instance = null;
            corpse.transform.SetParent(lootBox, true);
            corpse.name = "DuckovHumanSoldiersCorpse";
            if (voice != null) Voices.Play(voice.Group, "death", corpse, 0.3f);
            if (anim != null)
            {
                // Случайная смерть, но не та же, что у предыдущего убитого
                int d = Random.Range(0, DeathClipCount);
                if (d == lastDeath) d = (d + 1 + Random.Range(0, DeathClipCount - 1)) % DeathClipCount;
                lastDeath = d;
                int h = Animator.StringToHash("Death" + d);
                if (anim.HasState(0, h)) anim.CrossFadeInFixedTime(h, 0.1f, 0);
            }
            if (lootBox == null && !keep)
                Destroy(corpse, Mathf.Max(0.5f, cfg.CorpseSeconds));
            else if (anim != null)
            {
                var freeze = corpse.AddComponent<CorpseFreeze>();
                freeze.Animator = anim;
                freeze.FreezeAt = Time.time + 4f;
                // Тело можно поднять и нести: тогда оно висит на плече (Стан, 19.12)
                var carry = corpse.AddComponent<CorpseCarry>();
                carry.Animator = anim;
            }
            Destroy(this);
            return corpse;
        }

        private void Unsubscribe()
        {
            if (Character == null) return;
            Character.OnHoldAgentChanged -= OnHoldAgentChanged;
            Character.OnTriggerInputUpdateEvent -= OnTriggerInput;
            Character.OnActionStartEvent -= OnActionStart;
            Character.OnAttackEvent -= OnAttack;
            Character.OnShootEvent -= OnShoot;
            Character.OnSkillStartReleaseEvent -= OnThrow;
            throwLine.Restore();
            Application.onBeforeRender -= BowStringToFingers;
        }

        /// <summary>Солдат на персонаже (для окраски и снимков)</summary>
        internal GameObject Instance => instance;
        public Transform Bone(HumanBodyBones b) => anim != null ? anim.GetBoneTransform(b) : null;
        /// <summary>Куда повёрнут солдат (без оружия — по ходу движения)</summary>
        public Vector3 BodyForward => instance != null ? instance.transform.forward : transform.forward;
        public Vector3 InstanceWorldScale => instance != null ? instance.transform.lossyScale : Vector3.zero;

        /// <summary>Лежащее тело солдата на месте (надгробие прошлой смерти игрока): сразу в конце случайной анимации смерти.</summary>
        public static GameObject SpawnLyingBody(GameObject prefab, Transform parent, Vector3 worldScale, int layer)
        {
            var body = Instantiate(prefab, parent, false);
            body.name = "DuckovHumanSoldiersCorpse";
            body.transform.localPosition = Vector3.zero;
            body.transform.rotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
            Vector3 ps = parent.lossyScale;
            body.transform.localScale = new Vector3(worldScale.x / Mathf.Max(1e-4f, ps.x), worldScale.y / Mathf.Max(1e-4f, ps.y), worldScale.z / Mathf.Max(1e-4f, ps.z));
            SetLayerRecursive(body.transform, layer);
            var a = body.GetComponentInChildren<Animator>();
            if (a != null)
            {
                a.applyRootMotion = false;
                a.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                int h = Animator.StringToHash("Death" + Random.Range(0, DeathClipCount));
                if (a.HasState(0, h)) a.Play(h, 0, 0.999f);
                var freeze = body.AddComponent<CorpseFreeze>();
                freeze.Animator = a;
                freeze.FreezeAt = Time.time + 0.5f;
                body.AddComponent<CorpseCarry>().Animator = a;
            }
            return body;
        }

        private void ApplyTransform()
        {
            var t = instance.transform;
            t.localPosition = new Vector3(0f, cfg.OffsetY, cfg.OffsetZ);
            t.localRotation = Quaternion.Euler(0f, cfg.Yaw, 0f);
            t.localScale = Vector3.one * Scale;
        }

        // ---------- кадр ----------

        private void Update()
        {
            if (detached || instance == null || Character == null) return;
            UpdateAnimator();
        }

        private void LateUpdate()
        {
            if (detached || instance == null) return;
            voice?.Tick();
            FitThrown();
            magicNow = Character != null && MagicArm.Is(Character.CurrentHoldItemAgent);
            magicArm.Set(magicNow, anim, instance.transform, weaponSocket);
            twinNow = Character != null && TwinGuns.Is(Character.CurrentHoldItemAgent);
            if (twinNow != fingersHidden) { fingersHidden = twinNow; TwinGuns.HideFingers(anim, twinNow); }
            // Кулак до установки оружия: SetHumanPose заново ставит все кости
            if (holdingMelee || twinNow || itemKind != ItemGrip.Kind.None) MakeRightFist();
            else if (holdingBow && cfg.BowClips && bowLayer > 0) CurlFingersOnBow();
            else if (!noGun && !holdingBow && Character != null && Character.GetGun() != null && cfg.HandsOnGun && tweak.Pose != WeaponTweaks.PoseKind.Shoulder) CurlFingersOnGun();

            // Поворот оружия берём у невидимой руки утки: игра сама наводит её на прицел.
            // Позиция — от руки солдата со сдвигом в осях персонажа (подобран при scale = 1).
            bool rolling = Character != null && Character.Dashing;
            if (magicArm.On && weaponSocket != null) { rollHeld = false; PlaceMagicArm(rolling); }
            else if (twinNow && weaponSocket != null) rollHeld = false; // парные пушки — ниже, после поправок рук
            else if (weaponSocket != null && rolling)
            {
                // Кувырок: утиная рука крутится вместе с уткой, и оружие крутилось в руках.
                // Пока длится рывок, оружие просто лежит в руке солдата так, как лежало до него.
                if (!rollHeld)
                {
                    rollHeld = true;
                    armHold = 0f;
                    rollLocalPos = weaponSocket.localPosition;
                    rollLocalRot = weaponSocket.localRotation;
                }
                weaponSocket.localPosition = rollLocalPos;
                weaponSocket.localRotation = rollLocalRot;
            }
            else if (weaponSocket != null)
            {
                rollHeld = false;
                // Верх тела (от поясницы) доворачивается так, чтобы линия «правая кисть → левая кисть»
                // шла по прицелу: оружие, смотрящее строго по прицелу, лежит в обеих руках,
                // а ноги бегут прямо. Аниматор каждый кадр заново ставит позу, поэтому доворот
                // применяется поверх неё здесь, после анимации.
                // Пистолет держится одной рукой с поддержкой, поза рук своя: доворот корпуса
                // по линии «правая кисть → левая» (под автомат) ему не нужен
                TickRunPose();
                if (!noGun) StandUprightWhenWalking();
                HoldArmsWhenWalking();
                if (cfg.WeaponTwoHand && !noGun && !holdingPistol && !holdingBow) TwistUpperBody();
                if (!noGun && !holdingPistol && !holdingBow) ElbowOut();
                if (cfg.WeaponFollowDuck && originalRightSocket != null)
                    weaponSocket.rotation = originalRightSocket.rotation *
                                            Quaternion.Euler(cfg.WeaponRotX, cfg.WeaponRotY, cfg.WeaponRotZ);
                var offset = new Vector3(cfg.WeaponOffsetX, cfg.WeaponOffsetY, cfg.WeaponOffsetZ);
                weaponSocket.position = weaponSocket.parent.position + model.transform.rotation * (offset * Scale);
                if (holdingPistol) { KeepPistolGripShift(Character != null ? Character.CurrentHoldItemAgent : null); PlacePistolGrip(); }
                else if (tweak.Pose != WeaponTweaks.PoseKind.Shoulder) KeepButtInFront(); // РПГ лежит на плече: тыльный конец за плечом — так и надо
                if (tweak.Forward != 0f || tweak.Up != 0f || tweak.Right != 0f)
                {
                    var mt = model.transform;
                    weaponSocket.position += (mt.forward * tweak.Forward + mt.up * tweak.Up + mt.right * tweak.Right) * Scale;
                }
                HoldAtChestWhenWalking();
                if (!IsPlayer) LevelNpcGun();
                AimWeaponAtTarget();
                PlaceHandsOnGun(rolling);
            }

            UpdateExtraSockets(rolling);
            if (holdingBow && !rolling) PlaceBow(); else HideBowString();

            // Без оружия руки не держат невидимый автомат (после оружия: его код рук не касается)
            relaxedArms?.Apply(armsTarget, armsSwing, armsSnap);
            FixSprintRightArm();
            relaxedArms?.GuardLeft((holdingMelee || magicArm.On || itemKind != ItemGrip.Kind.None) && !rolling, armsSwing, armsSnap, Character.Velocity);
            // Холодное оружие — в кулак, после всех поправок рук
            if (holdingMelee && weaponSocket != null && !rolling) PlaceMeleeGrip();
            Vector3 gameThrow = weaponSocket != null ? weaponSocket.position : Vector3.zero;
            if (itemKind != ItemGrip.Kind.None && weaponSocket != null && !rolling) PlaceItemGrip();
            if (IsPlayer && weaponSocket != null) TickThrowLine(gameThrow);
            if (twinNow && weaponSocket != null) PlaceTwinGuns(rolling);

            // Голова утки (HelmatSocket) переезжает в голову солдата: на ней висит зона выстрела
            // в голову (HeadCollider), и по ней игра считает высоту полоски здоровья
            MoveHeadSocket();

            // Игра может заново включать рендеры (снаряжение, лицо), поэтому прячем периодически
            if (Time.unscaledTime >= nextHideTime)
            {
                HideDuck();
                nextHideTime = Time.unscaledTime + (IsPlayer ? 0.25f : 1f);
            }
        }

        // Поворот руки утки игра наводит на прицел из точки, где у утки ствол. У солдата ствол
        // выше (у плеча) и правее, поэтому с поворотом утки ствол смотрел параллельно, мимо
        // прицела: лазер и пули уходили вправо. Доворачиваем оружие так, чтобы ствол смотрел
        // из своего настоящего места ровно в точку прицела.
        private void AimWeaponAtTarget()
        {
            if (Character == null || (noGun && !magicArm.On && !twinNow)) return;
            var gun = Character.GetGun();
            if (gun == null || gun.muzzle == null || !gun.muzzle.IsChildOf(weaponSocket)) return;
            // Парные пушки наводим серединой пары: дула стреляют по очереди, и пара дёргалась бы за каждым
            Transform from = twinNow ? gun.transform : gun.muzzle;
            Vector3 aim = Character.GetCurrentAimPoint();
            bool fixedAim = OnCrosshairRay(aim, out Vector3 onRay);
            if (fixedAim) aim = onRay;
            bool close = fixedAim && CloseEnemy(LevelManager.Instance, out _, out _);
            // Игра не поворачивает тело, когда прицел ближе 0,6 м: солдат стоял боком к врагу вплотную
            if (close && triggerHeld && Character.movementControl != null)
                Character.movementControl.SetAimDirection(aim - Character.transform.position);
            // Бег: как у утки, оружие не следит за прицелом, а смотрит прямо по телу на высоте ствола.
            // Переход в обе стороны плавный, без рывка.
            var mvc = Character.movementControl;
            bool runPose = mvc != null && mvc.Running && !triggerHeld && !Character.IsInAdsInput;
            runBlend = Mathf.MoveTowards(runBlend, runPose ? 1f : 0f, Time.deltaTime / 0.2f);
            if (runBlend > 0.001f)
            {
                Vector3 fwd = model.transform.forward; fwd.y = 0f;
                if (fwd.sqrMagnitude > 0.0001f)
                {
                    Vector3 m = from.position;
                    Vector3 toAim = aim - m;
                    Vector3 straight = fwd.normalized * Mathf.Max(5f, toAim.magnitude);
                    float k = runBlend * runBlend * (3f - 2f * runBlend);
                    aim = m + Vector3.Slerp(toAim, straight, k);
                }
            }
            Vector3 laserAim = aim;
            Vector3 flat = aim - Character.transform.position; flat.y = 0f;
            if (flat.magnitude < 0.3f) return;
            // Прицел ближе ствола (стрельба в упор): игра тогда стреляет просто по направлению
            // ствола, а ствол у солдата правее центра. Целимся в точку на линии
            // «центр персонажа → прицел» чуть дальше ствола, чтобы пуля шла по этой линии.
            Vector3 mFlat = from.position - Character.transform.position; mFlat.y = 0f;
            float minDist = mFlat.magnitude + 1.2f;
            if (flat.magnitude < minDist && runBlend < 0.5f)
            {
                Vector3 c = Character.transform.position + flat.normalized * minDist;
                aim = new Vector3(c.x, aim.y, c.z);
                // Дуло уже над врагом: лазер вдоль ствола, иначе он пошёл бы назад
                if (close && flat.magnitude < mFlat.magnitude + 0.2f) laserAim = aim;
            }
            // Вращаем вокруг рукояти (сокета), чтобы оружие осталось в руке; ствол при этом
            // чуть смещается, поэтому два прохода
            for (int pass = 0; pass < 2; pass++)
            {
                Vector3 want = aim - from.position;
                if (want.sqrMagnitude < 0.01f) break;
                Quaternion fix = Quaternion.FromToRotation(from.forward, want.normalized);
                // Защита от рывков: доворот не больше 60°
                fix.ToAngleAxis(out float ang, out _);
                if (ang > 180f) ang = 360f - ang;
                // (лазер всё равно перерисовываем ниже, иначе остаётся луч игры мимо перекрестия)
                if (ang > (runBlend > 0f ? 120f : 60f)) break;
                weaponSocket.rotation = fix * weaponSocket.rotation;
            }
            // Лазер — после поворота оружия, иначе поворот утащит нарисованный луч
            if (IsPlayer && cfg.AimFix && LevelManager.Instance != null && LevelManager.Instance.ControllingCharacter == Character)
                RedrawLasers(gun, laserAim);
        }

        // Когда курсор рядом с врагом, игра «подтягивает» прицел к нему: пускает веер лучей от
        // ствола и берёт первое попадание. Ствол солдата у плеча, гораздо выше утиного, и
        // найденная точка (верх цели) на экране оказывается далеко от перекрестия: лазер
        // и пули уходят мимо. Возвращаем точку на луч из камеры через перекрестие, на той
        // же высоте, что нашла игра: тогда лазер идёт ровно через перекрестие.
        // Только для игрока; true — точку поправили.
        private bool OnCrosshairRay(Vector3 aim, out Vector3 result)
        {
            result = aim;
            if (!IsPlayer || !cfg.AimFix) return false;
            var lm = LevelManager.Instance;
            if (lm == null || lm.InputManager == null || lm.GameCamera == null || lm.GameCamera.renderCamera == null)
                return false;
            if (lm.ControllingCharacter != Character) return false;
            if (CloseEnemy(lm, out result, out _)) return true;
            // В голову игра и так целится по лучу через перекрестие
            if (lm.InputManager.AimingEnemyHead) return false;
            // Перекрестие на враге: целимся в точку его тела под перекрестием. Высокий солдат на
            // экране выше своих ног, и точка «на высоте пояса» под перекрестием лежит на земле за ним:
            // пуля шла бы мимо. Точка на теле лежит на том же луче камеры, лазер идёт через перекрестие.
            if (EnemyUnderCrosshair(lm, out Vector3 onBody))
            {
                if ((onBody - aim).sqrMagnitude < 0.15f * 0.15f) return false;
                result = onBody;
                return true;
            }
            // Перекрестие мимо силуэта: игра сама подтягивает выстрел к врагу рядом. Этого не делаем —
            // и выстрел, и лазер всегда идут ровно через перекрестие (так решил Стан)
            // Точка под перекрестием, которую игра берёт, когда не нашла цель (на высоте пояса):
            // с ней лазер идёт ровно через перекрестие
            Vector3 p = lm.InputManager.InputAimPoint;
            p = NoSteeperThanDuck(lm, p);
            if ((p - aim).sqrMagnitude < 0.15f * 0.15f) return false;
            result = p;
            return true;
        }

        // Враг вплотную (до 3,5 м). Точка на теле со стороны камеры лежит сбоку, у самого края зоны попадания:
        // от ствола пуля проходила по краю мимо, а у широких низких роботов перекрестие на лапе вообще
        // не попадало в зону. Вблизи целимся в глубину тела: точка того же луча камеры у оси врага.
        private const float CloseRange = 3.5f;
        private const float CloseMargin = 0.35f; // лапы робота-паука шире его зоны попадания
        private readonly Collider[] closeCols = new Collider[16];

        private bool CloseEnemy(LevelManager lm, out Vector3 point, out float radius)
        {
            point = Vector3.zero;
            radius = 0f;
            var layers = Duckov.Utilities.GameplayDataSettings.Layers;
            Vector3 me = Character.transform.position;
            int n = Physics.OverlapSphereNonAlloc(me + Vector3.up, CloseRange + 1f, closeCols, layers.damageReceiverLayerMask, QueryTriggerInteraction.Ignore);
            if (n == 0) return false;
            Ray ray = lm.GameCamera.renderCamera.ScreenPointToRay(lm.InputManager.AimScreenPoint);
            float best = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                var col = closeCols[i];
                if (col == null || col.transform.IsChildOf(Character.transform)) continue;
                var dr = col.GetComponent<DamageReceiver>();
                if (dr == null || dr.health == null || dr.IsDead || !Team.IsEnemy(Character.Team, dr.Team)) continue;
                var who = dr.health.TryGetCharacter();
                if (who == null || who == Character || who.Hidden) continue;
                Bounds b = col.bounds;
                Vector3 flat = b.center - me; flat.y = 0f;
                if (flat.magnitude > CloseRange) continue;
                // Ближайшие точки луча камеры и вертикальной оси врага
                Vector3 w = ray.origin - new Vector3(b.center.x, 0f, b.center.z);
                float k = ray.direction.y, den = 1f - k * k;
                if (den < 0.001f) continue;
                float t = (k * w.y - Vector3.Dot(ray.direction, w)) / den;
                float y = Mathf.Clamp((ray.origin + ray.direction * t).y, b.min.y + 0.15f, b.max.y - 0.15f);
                Vector3 axis = new Vector3(b.center.x, y, b.center.z);
                Vector3 near = ray.origin + ray.direction * Vector3.Dot(axis - ray.origin, ray.direction);
                float d = Vector3.Distance(near, axis);
                float r = Mathf.Min(b.extents.x, b.extents.z);
                // Людям запас не нужен: мимо силуэта пуля идёт через перекрестие, как и раньше
                bool human = who.characterModel != null && who.characterModel.GetComponent<SkinController>() != null;
                if (d > r + (human ? 0f : CloseMargin) || d >= best) continue;
                Vector3 q = axis + Vector3.ClampMagnitude(near - axis, r * 0.5f);
                // Сквозь стену не стреляем
                if (Physics.Linecast(me + Vector3.up * 1.2f, q, layers.wallLayerMask, QueryTriggerInteraction.Ignore)) continue;
                best = d;
                point = q;
                radius = r;
            }
            return best < float.MaxValue;
        }

        // Точка игры под перекрестием — на высоте пояса утки (0,5 м). Утиный ствол чуть выше неё,
        // и вблизи утка целится почти горизонтально, а в упор игра стреляет просто вдоль ствола.
        // Ствол солдата у плеча, и в ту же точку он смотрел круто вниз: лазер упирался в ноги.
        // Берём точку на том же луче через перекрестие, но ниже ствола солдата ровно настолько,
        // насколько точка игры ниже утиного ствола: наклон как у утки, лазер идёт через перекрестие.
        // Если такая точка ближе ствола (прицел вплотную) — прямо вперёд на высоте ствола, как у утки.
        private Vector3 NoSteeperThanDuck(LevelManager lm, Vector3 p)
        {
            var gun = Character.GetGun();
            if (gun == null || gun.muzzle == null || originalRightSocket == null) return p;
            float duckDrop = originalRightSocket.position.y - p.y;
            if (duckDrop < 0f) duckDrop = 0f;
            float targetY = gun.muzzle.position.y - duckDrop;
            if (targetY <= p.y) return p;
            var cam = lm.GameCamera.renderCamera;
            Ray ray = new Ray(cam.transform.position, p - cam.transform.position);
            if (Mathf.Abs(ray.direction.y) < 0.05f) return p;
            Vector3 c = Character.transform.position;
            Vector3 mFlat = gun.muzzle.position - c; mFlat.y = 0f;
            Vector3 pFlat = p - c; pFlat.y = 0f;
            // Точку берём всегда на луче через перекрестие — так лазер виден ровно через него.
            // Сверху вниз по высоте: первая, что впереди солдата дальше ствола. Вблизи точка
            // на высоте ствола уходила бы к самому солдату, тогда берём пониже на том же луче
            // Не ближе, чем «упор» в AimWeaponAtTarget (ствол + 1,2 м), иначе точку сдвинет с луча
            float need = mFlat.magnitude + 1.3f;
            for (int k = 0; k <= 10; k++)
            {
                float h = Mathf.Lerp(targetY, p.y, k / 10f);
                Vector3 q = ray.origin + ray.direction * ((h - ray.origin.y) / ray.direction.y);
                Vector3 qFlat = q - c; qFlat.y = 0f;
                if (qFlat.magnitude >= need && Vector3.Dot(qFlat, pFlat) > 0f) return q;
            }
            // Перекрестие почти у ног: как у утки, оружие смотрит прямо вперёд на высоте ствола
            Vector3 dir = pFlat;
            if (dir.sqrMagnitude < 0.0001f) dir = model.transform.forward;
            dir.y = 0f; dir.Normalize();
            Vector3 f = c + dir * (mFlat.magnitude + 1.5f);
            return new Vector3(f.x, gun.muzzle.position.y, f.z);
        }

        /// <summary>Точка на теле врага, ближайшая к лучу камеры через перекрестие (чуть внутрь тела)</summary>
        private bool NearestOnTarget(LevelManager lm, Collider col, out Vector3 q)
        {
            q = Vector3.zero;
            if (col == null) return false;
            var cam = lm.GameCamera.renderCamera;
            Ray ray = cam.ScreenPointToRay(lm.InputManager.AimScreenPoint);
            Vector3 c = col.bounds.center;
            Vector3 r = ray.origin + ray.direction * Vector3.Dot(c - ray.origin, ray.direction);
            bool convex = !(col is MeshCollider mc) || mc.convex;
            q = convex ? col.ClosestPoint(r) : col.ClosestPointOnBounds(r);
            q += (c - q) * 0.2f;
            return true;
        }

        private readonly RaycastHit[] crossHits = new RaycastHit[8];
        private readonly Collider[] nearCols = new Collider[8];
        // Насколько близко к перекрестию (доля высоты экрана) должна быть точка врага, найденная игрой
        private const float SnapScreenFraction = 0.05f;

        private bool GameTargetNearCrosshair(LevelManager lm, Vector3 aim) => GameTargetNearCrosshair(lm, aim, out _);

        private bool GameTargetNearCrosshair(LevelManager lm, Vector3 aim, out Collider target)
        {
            target = null;
            var layers = Duckov.Utilities.GameplayDataSettings.Layers;
            // Точка игры лежит на враге: рядом с ней есть чужая зона попадания
            int n = Physics.OverlapSphereNonAlloc(aim, 0.1f, nearCols, layers.damageReceiverLayerMask, QueryTriggerInteraction.Ignore);
            bool onEnemy = false;
            for (int i = 0; i < n; i++)
            {
                var col = nearCols[i];
                if (col == null || col.transform.IsChildOf(Character.transform)) continue;
                if (Character.mainDamageReceiver != null && col.gameObject == Character.mainDamageReceiver.gameObject) continue;
                onEnemy = true;
                target = col;
                break;
            }
            if (!onEnemy) return false;
            var cam = lm.GameCamera.renderCamera;
            Vector3 sp = cam.WorldToScreenPoint(aim);
            if (sp.z <= 0f) return false;
            float d = Vector2.Distance(new Vector2(sp.x, sp.y), lm.InputManager.AimScreenPoint);
            return d <= Screen.height * SnapScreenFraction;
        }

        /// <summary>Луч камеры через перекрестие задевает зону попадания врага раньше стены: точка на его теле</summary>
        private bool EnemyUnderCrosshair(LevelManager lm, out Vector3 point)
        {
            point = Vector3.zero;
            var layers = Duckov.Utilities.GameplayDataSettings.Layers;
            Ray ray = lm.GameCamera.renderCamera.ScreenPointToRay(lm.InputManager.AimScreenPoint);
            int mask = layers.damageReceiverLayerMask | layers.wallLayerMask;
            int n = Physics.RaycastNonAlloc(ray, crossHits, 200f, mask, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            bool found = false;
            for (int i = 0; i < n; i++)
            {
                var h = crossHits[i];
                if (h.distance >= best) continue;
                var col = h.collider;
                if (col == null || col.transform.IsChildOf(Character.transform)) continue; // свой
                if (Character.mainDamageReceiver != null && col.gameObject == Character.mainDamageReceiver.gameObject) continue;
                bool isWall = ((1 << col.gameObject.layer) & (int)layers.wallLayerMask) != 0;
                best = h.distance;
                found = !isWall;
                // Чуть внутрь тела, чтобы пуля не скользнула по краю капсулы
                point = h.point + ray.direction * 0.15f;
            }
            return found;
        }

        // Лазер игра рисует в Update к своей точке прицела (Accessory_Lazer и TecLazer —
        // лазер, встроенный в модуль оружия). Наша поправленная точка появляется позже,
        // поэтому перерисовываем луч здесь, после игры.
        private const BindingFlags Priv = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly FieldInfo AccLineField = typeof(Accessory_Lazer).GetField("lineRenderer", Priv);
        private static readonly FieldInfo AccMarkerField = typeof(Accessory_Lazer).GetField("hitMarker", Priv);
        private static readonly FieldInfo TecLineField = typeof(TecLazer).GetField("lineRenderer", Priv);
        private static readonly FieldInfo TecMarkerField = typeof(TecLazer).GetField("hitMarker", Priv);
        private static readonly FieldInfo TecGunField = typeof(TecLazer).GetField("gunAgent", Priv);

        private struct Lazer { public Behaviour Owner; public LineRenderer Line; public GameObject Marker; }
        private readonly List<Lazer> lazers = new List<Lazer>();
        private DuckovItemAgent lazersOf;
        private float nextLazerScan;
        private readonly Vector3[] lazerPoints = new Vector3[2];
        private readonly RaycastHit[] lazerHits = new RaycastHit[8];

        private void ScanLasers(ItemAgent_Gun gun)
        {
            lazers.Clear();
            foreach (var lz in Object.FindObjectsByType<Accessory_Lazer>(FindObjectsSortMode.None))
            {
                if (lz == null || !lz.transform.IsChildOf(gun.transform) && !lz.transform.IsChildOf(Character.transform)) continue;
                lazers.Add(new Lazer { Owner = lz, Line = AccLineField?.GetValue(lz) as LineRenderer, Marker = AccMarkerField?.GetValue(lz) as GameObject });
            }
            foreach (var tl in Object.FindObjectsByType<TecLazer>(FindObjectsSortMode.None))
            {
                if (tl == null) continue;
                var g = TecGunField?.GetValue(tl) as ItemAgent_Gun;
                if (g != gun && !tl.transform.IsChildOf(gun.transform)) continue;
                lazers.Add(new Lazer { Owner = tl, Line = TecLineField?.GetValue(tl) as LineRenderer, Marker = TecMarkerField?.GetValue(tl) as GameObject });
            }
        }

        private void RedrawLasers(ItemAgent_Gun gun, Vector3 aim)
        {
            // Лазер может появиться позже оружия: ищем заново при смене оружия и раз в полсекунды
            if (lazersOf != gun || Time.unscaledTime >= nextLazerScan)
            {
                lazersOf = gun;
                nextLazerScan = Time.unscaledTime + 0.5f;
                ScanLasers(gun);
            }
            foreach (var lz in lazers)
            {
                var lr = lz.Line;
                if (lz.Owner == null || lr == null || !lr.enabled || lr.useWorldSpace) continue;
                Vector3 start = lr.transform.position;
                Vector3 dir = aim - start;
                if (dir.sqrMagnitude < 0.01f) continue;
                dir.Normalize();
                float range = Mathf.Max(1f, Character.GetAimRange());
                Vector3 end = start + dir * range;
                bool hit = false;
                var layers = Duckov.Utilities.GameplayDataSettings.Layers;
                int mask = layers.damageReceiverLayerMask | layers.wallLayerMask | layers.groundLayerMask;
                int n = Physics.SphereCastNonAlloc(start, 0.05f, dir, lazerHits, range, mask, QueryTriggerInteraction.Ignore);
                float best = float.MaxValue;
                for (int i = 0; i < n; i++)
                {
                    var h = lazerHits[i];
                    if (h.distance <= 0f) continue;
                    if (Character.mainDamageReceiver != null && h.collider.gameObject == Character.mainDamageReceiver.gameObject) continue;
                    if (h.distance < best) { best = h.distance; hit = true; }
                }
                if (hit) end = start + dir * best;
                lazerPoints[0] = Vector3.zero;
                lazerPoints[1] = lr.transform.InverseTransformPoint(end);
                lr.positionCount = 2;
                lr.SetPositions(lazerPoints);
                var marker = lz.Marker;
                if (marker != null)
                {
                    if (marker.activeSelf != hit) marker.SetActive(hit);
                    if (hit) marker.transform.position = end;
                }
            }
        }

        // Пули игра выпускает в свою точку прицела (до нашей поправки). Сразу после выстрела
        // доворачиваем только что выпущенные пули игрока в точку на луче через перекрестие.
        private static readonly FieldInfo ProjDirField =
            typeof(Projectile).GetField("direction", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo ProjVelField =
            typeof(Projectile).GetField("velocity", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo ProjFirstField =
            typeof(Projectile).GetField("firstFrame", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly MethodInfo ProjClearTrails =
            typeof(Projectile).GetMethod("ClearTrails", BindingFlags.Instance | BindingFlags.NonPublic);

        private void RedirectBullets(Vector3 gameAim, Vector3 fixedAim)
        {
            if (ProjDirField == null || ProjVelField == null || ProjFirstField == null) return;
            var gun = Character.GetGun();
            if (gun == null || gun.muzzle == null) return;
            Vector3 m = gun.muzzle.position;
            bool close = CloseEnemy(LevelManager.Instance, out _, out float radius);
            Vector3 from = m;
            bool moved = false;
            Vector3 a = gameAim - m;
            if (close)
            {
                Vector3 me = Character.transform.position;
                Vector3 mf = m - me; mf.y = 0f;
                Vector3 gf = gameAim - me; gf.y = 0f;
                // Прицел ближе ствола: игра стреляла просто вдоль ствола
                if (gf.magnitude <= mf.magnitude + 0.1f) a = gun.muzzle.forward;
                // Дуло уже внутри врага, за ним или в стороне: пуля вылетает перед врагом,
                // на линии «солдат → цель», иначе она рождалась бы позади него
                Vector3 tf = fixedAim - me; tf.y = 0f;
                float reach = Mathf.Max(0f, tf.magnitude - radius - 0.1f);
                Vector3 dir = tf.normalized;
                if (Vector3.Dot(mf, dir) > reach || Vector3.Dot(mf, dir) < 0f)
                {
                    from = me + dir * Mathf.Min(reach, mf.magnitude);
                    from.y = m.y;
                    moved = true;
                }
            }
            Vector3 b = fixedAim - from;
            if (a.sqrMagnitude < 0.01f || b.sqrMagnitude < 0.01f) return;
            if (!close && Vector3.Angle(a, b) > 60f) return;
            Quaternion rot = Quaternion.FromToRotation(a, b);
            foreach (var p in Object.FindObjectsByType<Projectile>(FindObjectsSortMode.None))
            {
                if (p == null || p.context.fromCharacter != Character || p.context.traceTarget != null) continue;
                if (!(bool)ProjFirstField.GetValue(p)) continue;
                p.context.direction = rot * p.context.direction;
                ProjDirField.SetValue(p, rot * (Vector3)ProjDirField.GetValue(p));
                ProjVelField.SetValue(p, rot * (Vector3)ProjVelField.GetValue(p));
                p.transform.rotation = rot * p.transform.rotation;
                if (close) p.context.firstFrameCheckStartPoint = from;
                if (moved)
                {
                    p.transform.position = from;
                    ProjClearTrails?.Invoke(p, null);
                }
            }
        }

        private void MoveHeadSocket()
        {
            if (anim == null || !anim.isHuman || model == null) return;
            var socket = model.HelmatSocket;
            var head = anim.GetBoneTransform(HumanBodyBones.Head);
            if (socket == null || head == null) return;
            // Центр головы чуть выше кости Head (она у основания черепа)
            socket.position = head.position + Vector3.up * (0.1f * Scale);
            float headR = FitHeadSphere(socket);
            FitHitCapsule(socket, headR);
        }

        // Зона выстрела в голову — сфера HeadCollider на HelmatSocket, размером с голову утки
        // (утиная голова большая). Курсор над ней = выстрел в голову, и пуля летит в точку
        // на полпути от края сферы к центру. Сфера крупнее головы солдата, поэтому эта точка
        // оказывалась над головой, выше тела для пуль, и пуля пролетала мимо.
        // Ужимаем сферу до головы солдата.
        private SphereCollider headSphere;
        private bool headSphereLogged;
        private Vector3 origHeadScale;

        private float FitHeadSphere(Transform socket)
        {
            if (headSphere == null)
            {
                var hc = socket.GetComponentInChildren<HeadCollider>(true);
                if (hc == null) return 0.15f * Scale;
                headSphere = hc.GetComponentInChildren<SphereCollider>(true);
                if (headSphere == null) return 0.15f * Scale;
                origHeadScale = headSphere.transform.localScale;
                float before = headSphere.radius * headSphere.transform.lossyScale.x;
                float want = HeadRadius * Scale;
                if (before > 0.001f)
                    headSphere.transform.localScale *= want / before;
                if (!IsPlayer && !headSphereLogged)
                {
                    headSphereLogged = true;
                    Debug.Log(Tag + PrefabName + ": сфера головы " + before.ToString("F2") + " → " +
                              want.ToString("F2") + " м");
                }
            }
            return headSphere.radius * headSphere.transform.lossyScale.x;
        }

        private const float HeadRadius = 0.16f;

        // Тело врага для пуль — вертикальная капсула mainDamageReceiver. Игра задаёт её высоту
        // один раз, по голове утки (+0.5 м), а солдат выше утки. Прицел в голову ведёт пулю
        // в центр головы солдата, выше капсулы, и пуля пролетала сквозь. Дотягиваем капсулу
        // до макушки солдата (только вверх, ниже исходной не делаем).
        private CapsuleCollider hitCapsule;
        private float origCapsuleHeight = -1f;
        private Vector3 origCapsuleCenter;
        private float capsuleLogged;

        private void FitHitCapsule(Transform socket, float headR)
        {
            if (Character == null || Character.mainDamageReceiver == null) return;
            if (hitCapsule == null)
            {
                hitCapsule = Character.mainDamageReceiver.GetComponent<CapsuleCollider>();
                if (hitCapsule == null) return;
                origCapsuleHeight = hitCapsule.height;
                origCapsuleCenter = hitCapsule.center;
            }
            float baseY = hitCapsule.transform.position.y;
            float sy = Mathf.Max(0.01f, hitCapsule.transform.lossyScale.y);
            // верх капсулы — над всей сферой головы с запасом: у капсулы верх круглый,
            // и в стороне от оси он ниже
            float top = (socket.position.y - baseY + headR + 0.15f) / sy;
            float h = Mathf.Max(origCapsuleHeight, top);
            if (Mathf.Abs(hitCapsule.height - h) < 0.02f) return;
            hitCapsule.height = h;
            hitCapsule.center = new Vector3(origCapsuleCenter.x, h * 0.5f, origCapsuleCenter.z);
            if (!IsPlayer && capsuleLogged < 1)
            {
                capsuleLogged++;
                Debug.Log(Tag + PrefabName + ": капсула попаданий " + origCapsuleHeight.ToString("F2") +
                          " → " + h.ToString("F2") + " м, радиус " + hitCapsule.radius.ToString("F2") +
                          ", центр головы " + (socket.position.y - baseY).ToString("F2") + " м");
            }
        }

        private void RestoreHitCapsule()
        {
            if (hitCapsule == null || origCapsuleHeight < 0f) return;
            hitCapsule.height = origCapsuleHeight;
            hitCapsule.center = origCapsuleCenter;
            if (headSphere != null) headSphere.transform.localScale = origHeadScale;
        }

        private bool rollHeld;
        private Vector3 rollLocalPos;
        private Quaternion rollLocalRot;

        private float smoothTwist;
        private float runBlend;  // 0 — оружие на прицел, 1 — прямо по телу (бег)
        private float faceYaw;   // поворот тела по направлению бега (без огнестрела)
        private bool noGun;
        private bool holdingMelee;
        private ItemGrip.Kind itemKind;
        private readonly MagicArm magicArm = new MagicArm();
        private bool magicNow, magicPlaced, twinNow, twinPlaced, fingersHidden;
        private Vector3 twinRelPos;
        private Quaternion twinRelRot;
        private Quaternion magicRel;
        private DuckovItemAgent itemResized;
        // Пистолет в руках (короткое огнестрельное): рукоять в правой ладони, руки из слоя PistolArms
        private bool holdingPistol;
        private DuckovItemAgent pistolCheckedFor;
        private int pistolLayer = -1, bowLayer = -1, bowRunLayer = -1, bowAimLayer = -1;
        private float bowW, bowRunW, bowAimW;
        private float pistolWeight;
        // Габариты оружия в осях сокета: по ним приклад не уходит за плечо (буллпапы)
        private Vector3[] gunCorners;
        private HumanPoseHandler poseHandler;
        private HumanPose fistPose;
        private int[] rightFingerMuscles;

        // Пустые руки: руки вдоль тела, бег клипами sprint (там руки машут)
        private RelaxedArms relaxedArms;
        private float unarmedRun;   // 0 — шаг/стойка, 1 — бег клипами sprint
        private float armsTarget;   // сила опущенных рук для RelaxedArms
        private bool armsSwing;
        // Слои стойки без оружия в контроллере (-1 в старом бандле: тогда руки опускает только RelaxedArms)
        private int standLayer = -1, armsLayer = -1, bodyLayer = -1;
        private float standWeight, armsWeight, bodyWeight;
        private float unarmedRunClipSpeed; // > 0: в бандле есть клип бега без оружия (слой Unarmed, стейт Run)
        private bool hasUnarmedWalk; // в бандле есть клип ходьбы без оружия (слой Unarmed умеет ходить)
        private bool armsSnap;      // кувырок: поза без оружия снимается сразу, руки как в клипе
        private float sprintArmFix; // бег без оружия: правая кисть в клипе sprint ближе к груди

        // В клипах sprint Mixamo правая кисть в среднем на 6–8 см ближе к середине груди, чем левая
        // (локти почти симметричны). Предплечье доворачиваем наружу вокруг оси «вперёд».
        private const float SprintRightForearmOut = 32f;

        private void FixSprintRightArm()
        {
            if (sprintArmFix <= 0.001f || anim == null || !anim.isHuman) return;
            var lower = anim.GetBoneTransform(HumanBodyBones.RightLowerArm);
            if (lower == null) return;
            lower.rotation = Quaternion.AngleAxis(SprintRightForearmOut * sprintArmFix, instance.transform.forward) * lower.rotation;
        }

        /// <summary>
        /// Угол линии рук относительно прицела берётся из позы, которую только что поставил
        /// аниматор, и позвоночник поворачивается на него в обратную сторону вокруг вертикали.
        /// Если руки не на оружии (перезарядка и т.п.), угол большой — доворот плавно уходит в ноль.
        /// </summary>
        private float standTwist;
        private void TwistUpperBody()
        {
            if (anim == null || !anim.isHuman) return;
            var spine = anim.GetBoneTransform(HumanBodyBones.Spine);
            var right = anim.GetBoneTransform(HumanBodyBones.RightHand);
            var left = anim.GetBoneTransform(HumanBodyBones.LeftHand);
            if (spine == null || right == null || left == null) return;

            float target = 0f;
            // На спринте руки с винтовкой качаются в такт шагам: доворот там только дёргал бы торс
            var mv = Character != null ? Character.movementControl : null;
            bool sprinting = mv != null && mv.Running && !cfg.TacticalSprint;
            Vector3 line = left.position - right.position;
            line.y = 0f;
            Vector3 aim = model.transform.forward;
            aim.y = 0f;
            if (!sprinting && line.sqrMagnitude > 0.0025f && aim.sqrMagnitude > 0.0001f)
            {
                float angle = Vector3.SignedAngle(aim, line, Vector3.up);
                if (Mathf.Abs(angle) <= cfg.WeaponTwoHandMaxAngle) target = -angle;
            }
            // На шаге доворот как стоя: руки клипа ходьбы давали другой угол, и корпус, наклонённый вбок,
            // от этого доворота клонился вперёд на 6–8°, а голова опускалась к оружию (видео Стана 23.12)
            if (mv != null && !mv.Moving) standTwist = smoothTwist;
            if (spineHold > 0.001f) target = Mathf.LerpAngle(target, standTwist, spineHold * (1f - spineRunBlend));
            // Сильное сглаживание: покачивание рук при ходьбе не должно передаваться торсу
            smoothTwist = Mathf.LerpAngle(smoothTwist, target, 1f - Mathf.Exp(-5f * Time.deltaTime));
            spine.rotation = Quaternion.AngleAxis(smoothTwist, Vector3.up) * spine.rotation;
        }

        /// <summary>
        /// У моделей правый локоть прижат к груди, и приклад лежал поверх предплечья. Поворачиваем
        /// руку вокруг линии «плечо → кисть»: локоть уходит наружу и вверх, а кисть (и оружие в ней)
        /// остаётся на месте, так что прицел и лазер не меняются.
        /// </summary>
        private void ElbowOut()
        {
            if (cfg.ElbowOut <= 0f || anim == null || !anim.isHuman) return;
            var upper = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
            var lower = anim.GetBoneTransform(HumanBodyBones.RightLowerArm);
            var hand = anim.GetBoneTransform(HumanBodyBones.RightHand);
            if (upper == null || lower == null || hand == null) return;
            Vector3 axis = hand.position - upper.position;
            if (axis.sqrMagnitude < 1e-4f) return;
            axis.Normalize();
            // В какую сторону крутить: туда, где локоть дальше вправо от тела и выше
            Vector3 outDir = (model.transform.right + Vector3.up * 0.5f).normalized;
            Vector3 e = lower.position - upper.position;
            Vector3 ePlus = Quaternion.AngleAxis(cfg.ElbowOut, axis) * e;
            Vector3 eMinus = Quaternion.AngleAxis(-cfg.ElbowOut, axis) * e;
            float ang = Vector3.Dot(ePlus, outDir) >= Vector3.Dot(eMinus, outDir) ? cfg.ElbowOut : -cfg.ElbowOut;
            upper.rotation = Quaternion.AngleAxis(ang, axis) * upper.rotation;
        }

        // Радиус кольца run в дереве движения (SoldierSetup.RunRadius): дальше начинаются клипы sprint
        private const float TacticalRunSpeed = 4.5f;

        private void UpdateAnimator()
        {
            if (anim == null) return;
            var mv = Character.movementControl;
            bool moving = mv != null && mv.Moving;
            bool running = mv != null && mv.Running;
            bool dashing = Character.Dashing;
            Vector3 velocity = Character.Velocity;
            velocity.y = 0f;
            // Скорость в осях модели: персонаж смотрит в сторону прицела и может идти боком или назад
            Vector3 local = model.transform.InverseTransformDirection(velocity);

            var holding = Character.CurrentHoldItemAgent;
            // Мяч, камень, фонарик, казу — в одной правой руке, как холодное (Стан, 24.12)
            itemKind = ItemGrip.KindOf(holding);
            magicNow = MagicArm.Is(holding);
            twinNow = TwinGuns.Is(holding);
            bool hasGun = holding != null && holding.handAnimationType != HandheldAnimationType.meleeWeapon && itemKind == ItemGrip.Kind.None && !magicNow && !twinNow;
            bool firing = triggerHeld || Time.time < firingUntil;
            bool aiming = IsPlayer
                ? Character.IsInAdsInput || triggerHeld || Time.time < aimUntil
                : hasGun && !running; // ИИ с огнестрелом держит оружие наготове

            // Без огнестрела (холодное оружие, пустые руки) стрейфа нет: солдат поворачивается телом
            // туда, куда бежит, и бежит вперёд. Иначе мародёр с мачете, пока ИИ доворачивает модель
            // к игроку, пару секунд бежал бы спиной.
            float faceTarget = 0f;
            // Кувырок — по направлению рывка, а не туда, куда смотрит прицел
            // Игрок с холодным — как с огнестрелом: тело к прицелу, ноги идут боком/назад. Иначе тело
            // смотрело по бегу, а рука с оружием тянулась к прицелу и выворачивалась (видео Стана 22.12)
            bool meleeNow = holding != null && !hasGun;
            if (((!hasGun && !(IsPlayer && meleeNow) && !magicNow && !twinNow) || dashing) && velocity.sqrMagnitude > 0.09f)
            {
                Vector3 fwd = model.transform.forward; fwd.y = 0f;
                if (fwd.sqrMagnitude > 0.0001f) faceTarget = Vector3.SignedAngle(fwd, velocity, Vector3.up);
                local = new Vector3(0f, 0f, velocity.magnitude);
            }
            // Спринт с огнестрелом: клипы sprint из Mixamo машут руками без оружия, а оружие висит
            // на месте. Вместо них — клипы бега с оружием в руках (кольцо run), ускоренные под скорость.
            float animSpeed = 1f;
            if (cfg.TacticalSprint && hasGun && !dashing)
            {
                float mag = local.magnitude;
                if (mag > TacticalRunSpeed)
                {
                    animSpeed = Mathf.Min(mag / TacticalRunSpeed, 1.6f);
                    local *= TacticalRunSpeed / mag;
                }
            }
            // Пустые руки: стойка, шаг и обычный бег — ноги из клипов walk/run, руки из слоя UnarmedArms
            // и качаются в такт шагам (RelaxedArms). Быстрый бег (Shift) — клипы sprint, где руки машут,
            // сгибаясь в локтях. Клипы walk/run все с винтовкой в руках, поэтому руки им не отдаём.
            // Холодное оружие держится одной правой рукой: тело как без оружия (руки вдоль тела,
            // своя ходьба и бег), предмет в кулаке (PlaceMeleeGrip)
            holdingMelee = holding != null && holding.handAnimationType == HandheldAnimationType.meleeWeapon;
            holdingBow = holding != null && holding.handAnimationType == HandheldAnimationType.bow;
            if (holding != pistolCheckedFor) { pistolCheckedFor = holding; holdingPistol = hasGun && IsPistol(holding); ApplyPistolScale(); gunCorners = hasGun ? GunCorners(holding) : null; hasStandChestRel = false; standButtOut = 0f; pistolHeldSince = Time.time; }
            if (!hasGun) holdingPistol = false;
            // Модель оружия может появиться в сокете на кадр позже смены предмета
            if (hasGun && gunCorners == null && Time.frameCount % 10 == 0) gunCorners = GunCorners(holding);
            if (holdingPistol && gripCenteredFor != holding && gunCorners != null && gunCorners.Length == 8) CenterPistolGrip(holding);
            pistolWeight = Mathf.MoveTowards(pistolWeight, holdingPistol && !dashing ? 1f : 0f, Time.deltaTime * 6f);
            if (pistolLayer > 0) anim.SetLayerWeight(pistolLayer, pistolWeight);
            // Лук: руки из клипов Mixamo с луком (стойка, бег, натянутая тетива), ноги — от walk/run
            {
                bool bowNow = cfg.BowClips && holding != null && holding.handAnimationType == HandheldAnimationType.bow && !dashing;
                bool draw = bowNow && (triggerHeld || Character.IsInAdsInput || Time.time < firingUntil);
                bool bowRun = bowNow && moving; // руки из Standing Aim Walk на любом ходу; ноги бегут своими клипами
                float k = Time.deltaTime * 8f;
                bowAimW = Mathf.MoveTowards(bowAimW, draw ? 1f : 0f, k);
                bowRunW = Mathf.MoveTowards(bowRunW, bowRun ? 1f : 0f, k);
                bowW = Mathf.MoveTowards(bowW, bowNow ? 1f : 0f, k);
                if (bowLayer > 0) anim.SetLayerWeight(bowLayer, bowW);
                if (bowRunLayer > 0) anim.SetLayerWeight(bowRunLayer, bowRunW);
                if (bowAimLayer > 0) anim.SetLayerWeight(bowAimLayer, bowAimW);
            }
            // Холодное оружие — в боевой стойке, как с автоматом (чуть пригнувшись, руки перед собой),
            // предмет в правом кулаке (PlaceMeleeGrip); просьба Стана 18.12
            bool emptyHands = holding == null;
            float runTarget = 0f;
            if (emptyHands && !dashing)
            {
                float mag = local.magnitude;
                // Гистерезис, чтобы на границе шага и бега клипы не дёргались
                // Бег с Shift (Running) — клипы sprint; обычное движение, даже быстрое, — шаг
                bool runNow = running || mag > (unarmedRun > 0.5f ? 5.6f : 6.2f);
                // Есть свой клип бега: слой Unarmed бежит сам (по Running), спринт с размахом не нужен
                if (unarmedRunClipSpeed > 0f && hasUnarmedWalk) runNow = false;
                runTarget = runNow ? 1f : 0f;
            }
            unarmedRun = Mathf.MoveTowards(unarmedRun, runTarget, Time.deltaTime * 5f);
            if (unarmedRun > 0f)
            {
                float mag = local.magnitude;
                if (mag > 0.01f)
                {
                    const float sprintR = 7.5f; // кольцо sprint (SoldierSetup.SprintRadius)
                    float newMag = Mathf.Lerp(mag, sprintR, unarmedRun);
                    local *= newMag / mag;
                    animSpeed = Mathf.Lerp(1f, Mathf.Clamp(mag / sprintR, 0.3f, 1.3f), unarmedRun);
                }
            }
            float unarmed = emptyHands && !dashing ? 1f : 0f;
            float armsW = unarmed * (1f - unarmedRun);
            // Стоит на месте — вся поза из слоя Unarmed (ноги вместе, спина ровная)
            float still = 1f - Mathf.Clamp01((velocity.magnitude - 0.2f) / 1.2f);
            float step = Time.deltaTime * 5f;
            // Кувырок: клип с руками вперёд, как с оружием — слои стойки снимаются сразу
            armsSnap = dashing;
            // Ходьба: с клипом ходьбы без оружия слой Unarmed ведёт всё тело. Без него ноги из сутулых
            // клипов walk с винтовкой: спина и голова прямо (UnarmedBody), ноги чуть выпрямлены (Unarmed 0.35)
            // Любое движение без Shift — шаг (клип ходьбы ускоряется под скорость), с Shift — клипы sprint
            float walkF = armsW * (1f - still);
            float standT, bodyT;
            if (hasUnarmedWalk) { standT = unarmed * still + walkF; bodyT = 0f; }
            else { standT = unarmed * still + walkF * 0.35f; bodyT = walkF; }
            standWeight = dashing ? 0f : Mathf.MoveTowards(standWeight, standT, step);
            // С клипом ходьбы руки качает он сам: слой UnarmedArms на шаге не нужен
            armsWeight = dashing ? 0f : Mathf.MoveTowards(armsWeight, armsW - (hasUnarmedWalk ? walkF : 0f), step);
            bodyWeight = dashing ? 0f : Mathf.MoveTowards(bodyWeight, bodyT, step);
            if (bodyLayer > 0) anim.SetLayerWeight(bodyLayer, bodyWeight);
            sprintArmFix = emptyHands && !dashing ? unarmedRun : 0f;
            if (standLayer > 0) anim.SetLayerWeight(standLayer, standWeight);
            if (armsLayer > 0) anim.SetLayerWeight(armsLayer, armsWeight);
            // RelaxedArms: со слоями — только качание рук на ходьбе, без слоёв — ещё и опускает руки
            armsTarget = armsLayer <= 0 ? armsW : armsW * (1f - still) - (hasUnarmedWalk ? walkF : 0f);
            armsSwing = moving || running;
            // Бег Стану казался частым: ноги на бегу чуть медленнее (runAnimSpeed)
            // Клипы бега идут и без Shift: дерево смешивает walk (2 м/с) с run (4.5) по скорости.
            // Поэтому замедляем по скорости, а не по Running
            if (!dashing) animSpeed *= Mathf.Lerp(1f, cfg.RunAnimSpeed, Mathf.InverseLerp(2f, 4.5f, velocity.magnitude));
            if (!dashing) anim.speed = animSpeed;
            else anim.speed = 1f;
            faceYaw = Mathf.LerpAngle(faceYaw, faceTarget, 1f - Mathf.Exp((dashing ? -30f : -10f) * Time.deltaTime));
            instance.transform.localRotation = Quaternion.Euler(0f, cfg.Yaw + faceYaw, 0f);
            noGun = !hasGun;

            // Speed — для клипов без оружия (ходьба, бег): модель увеличена в Scale раз, шаг у неё
            // во столько же раз длиннее, поэтому скорость клипа делим на Scale
            float clipSpeed = velocity.magnitude / Mathf.Max(0.1f, Scale);
            SetFloat("Speed", clipSpeed);
            if (unarmedRunClipSpeed > 0f)
                SetFloat("UnarmedRunSpeed", Mathf.Clamp(clipSpeed / unarmedRunClipSpeed, 0.4f, 2f));
            SetFloat("MoveX", local.x);
            SetFloat("MoveZ", local.z);
            SetBool("Moving", moving || running);
            SetBool("Running", running);
            SetBool("Aiming", aiming);
            SetBool("Firing", firing);
            SetBool("Dashing", dashing);
            SetInt("HandType", holding != null ? (int)holding.handAnimationType : -1);

            if (dashing && !wasDashing)
            {
                // Кувырок длится ровно столько, сколько рывок в игре
                var clip = RollClip();
                float t = Character.dashAction != null ? Character.dashAction.dashTime : 0f;
                if (clip != null && t > 0.05f) SetFloat("DashSpeed", Mathf.Clamp(clip.length / t, 0.5f, 4f));
                PlayState("Dash");
            }
            wasDashing = dashing;
        }

        private AnimationClip rollClip;
        private bool rollClipSearched;

        private AnimationClip RollClip()
        {
            if (rollClipSearched) return rollClip;
            rollClipSearched = true;
            if (anim == null || anim.runtimeAnimatorController == null) return null;
            foreach (var c in anim.runtimeAnimatorController.animationClips)
                if (c != null && c.name.IndexOf("roll", System.StringComparison.OrdinalIgnoreCase) >= 0) { rollClip = c; break; }
            return rollClip;
        }

        private void OnTriggerInput(bool held, bool pressedThisFrame, bool releasedThisFrame)
        {
            var holding = Character != null ? Character.CurrentHoldItemAgent : null;
            if (holding == null || holding.handAnimationType == HandheldAnimationType.meleeWeapon || itemKind != ItemGrip.Kind.None) { if (itemKind != ItemGrip.Kind.None) triggerHeld = false; return; }
            triggerHeld = held;
            if (!held) aimUntil = Time.time + 0.3f;
        }

        private void OnShoot(DuckovItemAgent agent)
        {
            firingUntil = Time.time + 0.25f;
            bowReleaseUntil = Time.time + 0.3f; bowArrowHideUntil = Time.time + 0.6f;
            if (IsPlayer && Character != null)
            {
                Vector3 gameAim = Character.GetCurrentAimPoint();
                if (OnCrosshairRay(gameAim, out Vector3 fixedAim)) RedirectBullets(gameAim, fixedAim);
            }
        }

        private void OnActionStart(CharacterActionBase action)
        {
            if (action != null && action.ActionPriority() == CharacterActionBase.ActionPriorities.Reload)
                PlayState("Reload");
        }

        private void OnAttack(DuckovItemAgent agent) { meleeSwingUntil = Time.time + cfg.MeleeSwingTime; meleePeak = 0f; meleeReturnT = -1f; PlayState("Melee"); }

        // Новый предмет может прийти с включёнными рендерами вне сокетов рук
        private void OnHoldAgentChanged(DuckovItemAgent agent) => nextHideTime = 0f;

        // ---------- утка и оружие ----------

        private void AttachWeaponSocket()
        {
            if (RightHandSocketField == null) return;
            Transform locator = FindDeep(instance.transform, RightHandLocatorName);
            if (locator == null)
            {
                Debug.LogWarning(Tag + "в префабе " + PrefabName + " нет " + RightHandLocatorName);
                return;
            }
            originalRightSocket = RightHandSocketField.GetValue(model) as Transform;
            weaponSocket = new GameObject("SoldierRightHandSocket").transform;
            weaponSocket.SetParent(locator, false);
            weaponSocket.localPosition = Vector3.zero;
            weaponSocket.localRotation = Quaternion.Euler(cfg.WeaponRotX, cfg.WeaponRotY, cfg.WeaponRotZ);
            // Компенсируем масштаб модели, чтобы оружие было игрового размера
            weaponSocket.localScale = Vector3.one / Mathf.Max(0.01f, Scale);
            RightHandSocketField.SetValue(model, weaponSocket);
            ReequipHeldItem();
        }

        // Холодное оружие игра кладёт в MeleeWeaponSocket утки, луки и часть предметов — в LefthandSocket.
        // Утка невидима, и без подмены эти предметы висели там, где у неё руки. Свои сокеты на кистях
        // солдата: позиция — ладонь солдата, поворот — как у сокета утки (его крутит её анимация удара
        // и наведение), как и с огнестрелом в правой руке.
        private class HandSocket
        {
            public FieldInfo Field;
            public Transform Original, Mine, Hand, Finger;
            public Vector3 BaseScale = Vector3.one;
            public bool Held;
            public Vector3 HeldPos;
            public Quaternion HeldRot;
        }

        private void AttachExtraSockets()
        {
            if (anim == null) return;
            AddHandSocket(MeleeSocketField, HumanBodyBones.RightHand, HumanBodyBones.RightMiddleProximal, "SoldierMeleeSocket");
            AddHandSocket(LeftHandSocketField, HumanBodyBones.LeftHand, HumanBodyBones.LeftMiddleProximal, "SoldierLeftHandSocket");
            if (extraSockets.Count > 0) ReequipHeldItem();
        }

        private void AddHandSocket(FieldInfo field, HumanBodyBones hand, HumanBodyBones finger, string name)
        {
            if (field == null) return;
            var orig = field.GetValue(model) as Transform;
            var h = anim.GetBoneTransform(hand);
            if (orig == null || h == null) return;
            var t = new GameObject(name).transform;
            t.SetParent(h, false);
            Vector3 want = orig.lossyScale, have = h.lossyScale;
            t.localScale = new Vector3(want.x / Mathf.Max(1e-4f, have.x), want.y / Mathf.Max(1e-4f, have.y), want.z / Mathf.Max(1e-4f, have.z));
            field.SetValue(model, t);
            extraSockets.Add(new HandSocket { Field = field, Original = orig, Mine = t, Hand = h, Finger = anim.GetBoneTransform(finger), BaseScale = t.localScale });
        }

        private void UpdateExtraSockets(bool rolling)
        {
            foreach (var s in extraSockets)
            {
                if (s.Mine == null || s.Original == null) continue;
                s.Mine.localScale = s.BaseScale; // лук увеличивает свой сокет каждый кадр заново
                if (rolling)
                {
                    // Кувырок: утка крутится, предмет остаётся в руке как был
                    if (!s.Held) { s.Held = true; s.HeldPos = s.Mine.localPosition; s.HeldRot = s.Mine.localRotation; }
                    s.Mine.localPosition = s.HeldPos;
                    s.Mine.localRotation = s.HeldRot;
                    continue;
                }
                s.Held = false;
                s.Mine.position = s.Finger != null ? Vector3.Lerp(s.Hand.position, s.Finger.position, 0.6f) : s.Hand.position;
                s.Mine.rotation = s.Original.rotation;
            }
        }

        /// <summary>Вернуть предметы и сокеты утке. true — если что-то было подменено</summary>
        private bool RestoreExtraSockets()
        {
            bool any = false;
            foreach (var s in extraSockets)
            {
                if (s.Original == null) continue;
                if (s.Mine != null)
                    for (int i = s.Mine.childCount - 1; i >= 0; i--)
                        s.Mine.GetChild(i).SetParent(s.Original, false);
                if (model != null) s.Field.SetValue(model, s.Original);
                any = true;
            }
            extraSockets.Clear();
            return any;
        }

        // ---------- лук ----------
        // Лук игра кладёт в левый сокет утки и крутит его под её позу: у солдата он лежал почти плашмя,
        // плечи лука проходили сквозь плечо и голову (Стан, 22.12). Держим как лучник: левая рука
        // вытянута вперёд, лук стоит вертикально, правая у тетивы (при прицеливании — натянута к подбородку)
        private bool holdingBow;
        private DuckovItemAgent bowFor;
        private float bowTwist;
        private Vector3 bowAim = Vector3.forward, bowLimb = Vector3.up; // оси лука в осях сокета
        private void PlaceBow()
        {
            HandSocket sock = null;
            foreach (var x in extraSockets) if (x.Field == LeftHandSocketField) sock = x;
            var held = Character != null ? Character.CurrentHoldItemAgent : null;
            if (sock == null || sock.Mine == null || held == null || !held.transform.IsChildOf(sock.Mine)) return;
            var body = instance.transform;
            Vector3 fwd = body.forward, up = body.up, right = body.right;
            var lu = anim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            var ll = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            var lh = anim.GetBoneTransform(HumanBodyBones.LeftHand);
            var ru = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
            var lmid = anim.GetBoneTransform(HumanBodyBones.LeftMiddleProximal);
            var lidx = anim.GetBoneTransform(HumanBodyBones.LeftIndexProximal);
            var llit = anim.GetBoneTransform(HumanBodyBones.LeftLittleProximal);
            if (lu == null || ll == null || lh == null || ru == null || lmid == null || lidx == null || llit == null) return;

            if (bowFor != held) { bowFor = held; MeasureBow(sock.Mine, held.transform); }
            bowHeldT = held.transform; bowSockT = sock.Mine; bowSeenFrame = Time.frameCount;

            float arm = (ll.position - lu.position).magnitude + (lh.position - ll.position).magnitude;
            Vector3 palm = Vector3.Lerp(lh.position, lmid.position, 0.6f);
            if (bowLayer > 0 && cfg.BowClips)
            {
                // Руки ставят клипы с луком: лук идёт за левым кулаком. Рукоять — сквозь кулак (от мизинца
                // к указательному, верхнее плечо со стороны указательного), стрела — куда смотрят пальцы
                // от запястья, без составляющей вдоль рукояти; при прицеливании — точно по корпусу
                // Клип лучника стоит боком: левая рука в сторону, а наш корпус (от клипов с автоматом) смотрит
                // на прицел — лук целился поперёк. Доворачиваем верх тела так, чтобы линия «правая кисть →
                // левая» (стрела) шла по прицелу; голова поворачивается вместе с ним и смотрит вдоль стрелы
                var spine = anim.GetBoneTransform(HumanBodyBones.Spine);
                var rh = anim.GetBoneTransform(HumanBodyBones.RightHand);
                if (spine != null && rh != null)
                {
                    Vector3 line = lh.position - rh.position; line.y = 0f;
                    // Стрела летит в точку прицела игры, а не вдоль корпуса: линия «тетива → рукоять» должна смотреть
                    // туда же, иначе лук на ~20° левее полёта стрелы (видео Стана, 23.12)
                    Vector3 f0 = fwd;
                    if (Character != null)
                    {
                        // От рукояти к точке прицела; прицел у самого солдата (курсор рядом) — по корпусу: иначе
                        // направление прыгало, корпус заворачивало и правая рука складывалась у груди (Стан, 23.12)
                        Vector3 toAim = Character.GetCurrentAimPoint() - lh.position; toAim.y = 0f;
                        Vector3 fromBody = Character.GetCurrentAimPoint() - Character.transform.position; fromBody.y = 0f;
                        if (fromBody.sqrMagnitude > 4f && Vector3.Angle(toAim, fwd) < 35f) f0 = toAim;
                    }
                    f0.y = 0f;
                    float want = line.sqrMagnitude > 1e-4f && f0.sqrMagnitude > 1e-4f ? -Vector3.SignedAngle(f0, line, Vector3.up) : 0f;
                    want += bowAimFix;
                    bowTwist = Mathf.LerpAngle(bowTwist, Mathf.Clamp(want, -120f, 120f), 1f - Mathf.Exp(-10f * Time.deltaTime));
                    spine.rotation = Quaternion.AngleAxis(bowTwist, Vector3.up) * spine.rotation;
                    // Левая рука лучника почти прямая на высоте плеча, локоть наружу (от тетивы), запястье прямое —
                    // в клипе локоть висел галочкой вниз, а кисть была заломлена (Стан, 23.12)
                    {
                        Vector3 a0 = lh.position - rh.position; a0.y = 0f;
                        if (a0.sqrMagnitude > 1e-6f)
                        {
                            a0.Normalize();
                            Vector3 o0 = Vector3.Cross(Vector3.up, a0);
                            Vector3 tgt = lu.position + a0 * (arm * (0.96f - cfg.BowLeftBend)) - Vector3.up * (arm * 0.04f);
                            HandsOnGun.Reach(anim, false, tgt, 1f, -o0 * 0.8f - Vector3.up * 0.4f, 1f);
                            // Вертикальный кулак (Стан, 23.12): кисть по линии предплечья, указательный сверху,
                            // мизинец снизу — рукоять лука проходит сквозь кулак сверху вниз
                            Vector3 hf = lmid.position - lh.position, fa = lh.position - ll.position;
                            Vector3 acr = Vector3.ProjectOnPlane(lidx.position - llit.position, hf);
                            Vector3 wantUp = Vector3.ProjectOnPlane(Vector3.up, fa);
                            if (hf.sqrMagnitude > 1e-8f && fa.sqrMagnitude > 1e-8f && acr.sqrMagnitude > 1e-8f && wantUp.sqrMagnitude > 1e-6f)
                                lh.rotation = Quaternion.LookRotation(fa, wantUp) * Quaternion.Inverse(Quaternion.LookRotation(hf, acr)) * lh.rotation;
                        }
                    }
                    palm = Vector3.Lerp(lh.position, lmid.position, 0.6f);
                }
                // Стрела — от правой кисти (тетива) к левой (рукоять), по горизонтали; плечи лука — вертикально,
                // верхнее плечо чуть наружу (от правой руки)
                Vector3 aimW = rh != null ? lh.position - rh.position : fwd;
                aimW.y = 0f;
                if (aimW.sqrMagnitude < 1e-6f) aimW = fwd;
                aimW.Normalize();
                // Рекурсивные: линию «правая кисть → рукоять» уводим в сторону от корпуса, чтобы нижняя половина
                // тетивы не шла сквозь жилет (Стан, 23.12: отдалить лук вместе с правой рукой от тела)
                if (bowStringBone2 != null && rh != null && cfg.BowBodyGap > 0f)
                {
                    var chest = anim.GetBoneTransform(HumanBodyBones.UpperChest) ?? anim.GetBoneTransform(HumanBodyBones.Chest);
                    Vector3 o0 = Vector3.Cross(Vector3.up, aimW);
                    float side = chest != null && Vector3.Dot(chest.position - rh.position, o0) > 0f ? -1f : 1f;
                    Vector3 a2 = lh.position - (rh.position + o0 * side * cfg.BowBodyGap); a2.y = 0f;
                    if (a2.sqrMagnitude > 1e-6f) aimW = a2.normalized;
                }
                // Левая рука после разворота тянется от плеча и уводит линию стрелы в сторону (~9°):
                // остаток досчитываем по кадрам, пока линия «тетива → рукоять» не смотрит в точку прицела
                if (Character != null && rh != null)
                {
                    Vector3 ta0 = Character.GetCurrentAimPoint() - palm; ta0.y = 0f;
                    // Только когда прицел далеко и почти по линии: вблизи и за спиной поправка раскручивалась
                    // и заворачивала корпус, правая рука складывалась у груди (Стан, 23.12)
                    float res = Vector3.SignedAngle(aimW, ta0, Vector3.up);
                    Vector3 fb0 = Character.GetCurrentAimPoint() - Character.transform.position; fb0.y = 0f;
                    if (ta0.sqrMagnitude > 4f && fb0.sqrMagnitude > 4f && Mathf.Abs(res) < 25f)
                        bowAimFix = Mathf.Clamp(bowAimFix + res * 0.2f, -15f, 15f);
                }
                Vector3 outW = Vector3.Cross(Vector3.up, aimW);
                Vector3 limbW = Vector3.ProjectOnPlane(Quaternion.AngleAxis(-10f, aimW) * Vector3.up, aimW).normalized;
                // Луки сделаны под утку: увеличиваем так, чтобы тетива оказалась у правой кисти лучника
                // (одна тетива, без второй натянутой — Стан, 22.12), но не выше cfg.BowMaxHeight
                {
                    float k0 = sock.Mine.lossyScale.y;
                    float drawLocal = bowGrip.z - bowNock.z;
                    // Размер — только по тетиве в покое: по натянутой лук после первого выстрела уменьшался (Стан, 23.12)
                    float depth = Mathf.Max(0.01f, drawLocal) * k0, height = Mathf.Max(0.05f, bowTipA.y - bowTipB.y) * k0;
                    // Тетива — там, где правая кисть клипа (у подбородка): лук растёт, пока обе руки не лягут на него
                    float want = cfg.BowDraw;
                    if (rh != null)
                    {
                        var rm = anim.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
                        Vector3 pr0 = rm != null ? Vector3.Lerp(rh.position, rm.position, 0.6f) : rh.position;
                        want = Vector3.Dot(palm - pr0, aimW);
                    }
                    // Тетива не дальше чем за cfg.BowFaceGap м до головы: иначе она проходит сквозь шлем, а
                    // нижнее плечо уходит в корпус (снимки 22.12, лук 1,8 м)
                    var head = anim.GetBoneTransform(HumanBodyBones.Head);
                    if (head != null) want = Mathf.Min(want, Vector3.Dot(palm - head.position, aimW) - cfg.BowFaceGap);
                    want = Mathf.Clamp(want, 0.2f, 0.45f); // дальше 45 см нижнее плечо уходило в корпус (Стан, 22.12)
                    // Все луки одной видимой высоты (Стан, 23.12: какие-то маленькие, какие-то гигантские). Высота —
                    // по мешам без стрелы: у рекурсивного видимые плечи (Spring) вдвое длиннее костей Up_end/Down_end
                    float visH = Mathf.Max(0.05f, bowVisH) * k0;
                    float k = cfg.BowHeight / visH;
                    height = visH;
                    sock.Mine.localScale = sock.BaseScale * k;
                    // Стрела увеличивалась вместе с луком: длина — натяг плюс 15 см, наконечник чуть впереди рукояти
                    if (bowArrow != null && bowArrowLen > 0.01f)
                    { bowArrowK = k0 * k; bowArrow.localScale = bowArrowBase * ((want + 0.15f) / (bowArrowLen * k0) / k); }
                    // Увеличенный лук игра натягивает слишком глубоко: тетива уходила сквозь голову. Держим её
                    // не дальше точки у подбородка (want), размер лука не меняется (Стан, 23.12)
                    if (bowStringBone != null)
                    {
                        float maxLocal = want / Mathf.Max(0.0001f, k0 * k);
                        Vector3 sl = sock.Mine.InverseTransformPoint(bowStringBone.position);
                        float restLocal = bowGrip.z - bowNock.z, cur = bowGrip.z - sl.z;
                        // Выстрел: тетива отпущена — сразу прямая у лука, правая кисть её не держит (Стан, 23.12),
                        // потом снова берёт тетиву для следующего натяга
                        bool released = Time.time < bowReleaseUntil;
                        bowReleasedNow = released;
                        // Тетива у подбородка всегда, кроме мига после выстрела: с тетивой в покое (стоя и на ходу без
                        // прицела) правая кисть тянулась вперёд к прямой тетиве и ложилась плашмя (Стан, 23.12, снимок на ходу).
                        // Одобренный хват — только натянутый
                        bool pulled = !released;
                        // Натянут — тетива ровно у правой кисти у подбородка, что бы ни тянула игра; в покое — как есть
                        // Натянута — тетива всегда заметно позади покоя (галочкой, Стан, 23.12: «чтобы оттягивали
                        // тетиву нормально»): не меньше 12 см за положением покоя, правая кисть идёт за ней к уху
                        float drawLocal2 = Mathf.Max(maxLocal, restLocal + 0.12f / Mathf.Max(0.0001f, k0 * k));
                        if (pulled) { sl.z = bowGrip.z - drawLocal2; bowStringBone.position = sock.Mine.TransformPoint(sl); bowStrSet = bowStringBone.position; bowStrLocal = sl; bowStrDrawn = true; bowStrSetFrame = Time.frameCount; PlaceString2(sock.Mine); }
                        else if (released) { sl.z = bowGrip.z - restLocal; bowStringBone.position = sock.Mine.TransformPoint(sl); bowStrSet = bowStringBone.position; bowStrLocal = sl; bowStrDrawn = false; bowStrSetFrame = Time.frameCount; PlaceString2(sock.Mine); }
                        else if (cur > maxLocal) { sl.z = bowGrip.z - Mathf.Max(restLocal, maxLocal); bowStringBone.position = sock.Mine.TransformPoint(sl); bowStrSet = bowStringBone.position; bowStrLocal = sl; bowStrDrawn = false; bowStrSetFrame = Time.frameCount; PlaceString2(sock.Mine); }
                        bowPulledFrame = pulled ? Time.frameCount : -1;
                        bowPulledSock = sock.Mine;
                    }
                }
                // Наклон лука вокруг стрелы подбираем так, чтобы нижнее плечо и тетива не входили в корпус
                // (Стан, 23.12: простой и блочный уходили в жилет). Меряем зазор до оси корпус-шея
                var hips = anim.GetBoneTransform(HumanBodyBones.Hips);
                var neck = anim.GetBoneTransform(HumanBodyBones.Neck);
                // Рекурсивные — всегда вертикально (Стан, 23.12: повёрнуты по оси чуть вправо). Подбор по зазору
                // после загрузки уровня мерил тетиву там, где её оставила игра (зазор 1–3 см вместо 28), и уводил лук
                // на −20°, пока выстрел или смена лука не сбрасывали это; простой — как одобрен
                float bestGap = float.NegativeInfinity, bestAng = bowStringBone2 != null ? 0f : -10f;
                foreach (float ang in bowStringBone2 != null ? new[] { 0f } : new[] { -10f, 0f, -20f, 10f, -30f, 20f, -40f, 30f })
                {
                    Vector3 lw = Vector3.ProjectOnPlane(Quaternion.AngleAxis(ang, aimW) * Vector3.up, aimW).normalized;
                    sock.Mine.SetPositionAndRotation(palm, Quaternion.LookRotation(aimW, lw) * Quaternion.Inverse(Quaternion.LookRotation(bowAim, bowLimb)));
                    sock.Mine.position += palm - sock.Mine.TransformPoint(bowGrip);
                    float g = hips != null && neck != null ? BowGap(sock.Mine, hips.position, neck.position) : 1f;
                    if (g > bestGap + 0.005f) { bestGap = g; bestAng = ang; }
                    if (g >= 0.04f) { bestGap = g; bestAng = ang; break; }
                }
                limbW = Vector3.ProjectOnPlane(Quaternion.AngleAxis(bestAng, aimW) * Vector3.up, aimW).normalized;
                sock.Mine.SetPositionAndRotation(palm, Quaternion.LookRotation(aimW, limbW) * Quaternion.Inverse(Quaternion.LookRotation(bowAim, bowLimb)));
                // Рукоять — точно в кулак
                sock.Mine.position += palm - sock.Mine.TransformPoint(bowGrip);
                bowSockP = sock.Mine.position; bowSockR = sock.Mine.rotation;
                // Правая кисть на тетиве (Стан, 22.12: одной рукой держит лук, другой тетиву и оттягивает её).
                // Без прицела — пальцы на тетиве лука в покое; при прицеливании и выстреле — кисть у подбородка,
                // как в клипе, а тетива (своя линия от концов плеч) тянется за пальцами
                if (rh != null)
                {
                    var rmid = anim.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
                    Vector3 pr = rmid != null ? Vector3.Lerp(rh.position, rmid.position, 0.6f) : rh.position;
                    // Пальцы всегда на родной тетиве увеличенного лука: своя натянутая тетива рядом с родной
                    // выглядела двумя тетивами (Стан, 22.12)
                    Vector3 nock = sock.Mine.TransformPoint(bowNock);
                    if (bowStringBone != null)
                    {
                        // Пальцы на середине тетивы — там, где она сейчас (натянута или нет)
                        var sp = sock.Mine.InverseTransformPoint(bowStringBone.position);
                        nock = sock.Mine.TransformPoint(new Vector3(bowGrip.x, bowGrip.y, Mathf.Min(sp.z, bowNock.z)));
                    }
                    // Рекурсивные: кисть — к подбородку, как у простого лука (там она на 10–14 см впереди головы по
                    // линии стрелы), а не к их тетиве: её точка уходила на 45 см вперёд, рука не дотягивалась, выворачивалась
                    // и уходила в тело (Стан, 23.12). Тетива со стрелой потом идёт к пальцам
                    var headR = anim.GetBoneTransform(HumanBodyBones.Head);
                    if (bowStringBone2 != null && headR != null)
                    {
                        Vector3 gW = sock.Mine.TransformPoint(bowGrip);
                        nock = gW + aimW * (Vector3.Dot(headR.position - gW, aimW) + 0.12f);
                    }
                    // Локоть назад на линии стрелы, чуть выше плеча; кисть: пальцы вперёд к луку крючком на тетиве,
                    // указательный сверху, тыльная сторона наружу (Стан, 23.12). Сначала поворот кисти, потом
                    // запястье ставим так, чтобы точка пальцев легла точно на тетиву; два прохода — IK меняет поворот
                    var ridx = anim.GetBoneTransform(HumanBodyBones.RightIndexProximal);
                    var rlit = anim.GetBoneTransform(HumanBodyBones.RightLittleProximal);
                    Vector3 poleR = -aimW + Vector3.up * 0.35f;
                    if (rmid != null && ridx != null && rlit != null)
                    {
                        Vector3 f = rmid.position - rh.position;
                        Vector3 across = Vector3.ProjectOnPlane(ridx.position - rlit.position, f);
                        Vector3 wantAcross = Vector3.ProjectOnPlane(Vector3.up, aimW);
                        if (f.sqrMagnitude > 1e-8f && across.sqrMagnitude > 1e-8f)
                            rh.rotation = Quaternion.LookRotation(aimW, wantAcross) * Quaternion.Inverse(Quaternion.LookRotation(f, across)) * rh.rotation;
                    }
                    // Поворот кисти в мире запоминаем: IK двигает предплечье и вместе с ним кисть, пальцы уезжали на 8 см
                    Quaternion rq = rh.rotation;
                    // Тетива — в сгибе указательного, среднего и безымянного (средние фаланги), ладонь и запястье со
                    // стороны солдата (Стан, 23.12: кисть ушла за тетиву). Reach ставит точку ладони (0,55 к среднему)
                    Vector3 hook = BowHook(), palmPt = rmid != null ? Vector3.Lerp(rh.position, rmid.position, 0.55f) : rh.position;
                    // После выстрела кисть остаётся у подбородка, где отпустила тетиву, а не едет за ней к луку
                    Vector3 handTgt = nock - (hook - palmPt);
                    if (bowReleasedNow && bowLastHandOk) handTgt = sock.Mine.TransformPoint(bowLastHand);
                    else if (bowPulledFrame == Time.frameCount) { bowLastHand = sock.Mine.InverseTransformPoint(handTgt); bowLastHandOk = true; }
                    HandsOnGun.Reach(anim, true, handTgt, 1f, poleR, 1f);
                    rh.rotation = rq;
                    // Рекурсивные: кисть не дотягивается до тетивы на 10 см (рукоять у них дальше) — тетива со стрелой
                    // идёт к пальцам, а не наоборот (Стан, 23.12: тетива сходилась у запястья, стрела перед костяшками).
                    // Простой лук не трогаем: у него пальцы и так ровно на тетиве
                    if (bowStringBone2 != null && bowStrDrawn && bowStrSetFrame == Time.frameCount && !bowReleasedNow)
                    {
                        Vector3 hk = sock.Mine.InverseTransformPoint(BowHook());
                        float restZ = bowGrip.z - 0.02f;
                        if (hk.z < restZ)
                        {
                            bowStrLocal.z = hk.z;
                            bowStringBone.position = sock.Mine.TransformPoint(bowStrLocal); bowStrSet = bowStringBone.position;
                            PlaceString2(sock.Mine);
                            // Стрела — по настоящему натягу до подбородка, наконечник на 15 см впереди рукояти
                            // (Стан, 23.12: стрела коротенькая, кончалась у левого запястья)
                            if (bowArrow != null && bowArrowLen > 0.01f && bowArrowK > 0.001f)
                            {
                                float drawW = (bowGrip.z - hk.z) * sock.Mine.lossyScale.z;
                                bowArrow.localScale = bowArrowBase * ((drawW + 0.15f) / (bowArrowLen * bowArrowK));
                            }
                        }
                    }
                    HideBowString();
                }
                return;
            }
            bool drawing = triggerHeld || Character.IsInAdsInput;
            // Левая: почти прямая, вперёд на высоте плеча, чуть к середине; локоть вниз-наружу
            Vector3 grip = lu.position + fwd * (arm * 0.88f) + right * (arm * 0.12f) - up * (arm * 0.06f);
            HandsOnGun.Reach(anim, false, grip, 1f, -up - right * 0.5f, 0.7f);
            // Кулак вокруг вертикальной рукояти: большой палец вверх, пальцы обхватывают вправо
            {
                Vector3 f = lmid.position - lh.position;
                Vector3 across = Vector3.ProjectOnPlane(lidx.position - llit.position, f);
                Vector3 wantF = (right * 0.7f + fwd * 0.3f).normalized;
                Vector3 wantAcross = Vector3.ProjectOnPlane(up, wantF);
                if (f.sqrMagnitude > 1e-8f && across.sqrMagnitude > 1e-8f && wantAcross.sqrMagnitude > 1e-6f)
                    lh.rotation = Quaternion.LookRotation(wantF, wantAcross) * Quaternion.Inverse(Quaternion.LookRotation(f, across)) * lh.rotation;
            }
            palm = Vector3.Lerp(lh.position, lmid.position, 0.6f);
            Vector3 limbUp = Quaternion.AngleAxis(-10f, fwd) * up;
            sock.Mine.SetPositionAndRotation(palm, Quaternion.LookRotation(fwd, limbUp) * Quaternion.Inverse(Quaternion.LookRotation(bowAim, bowLimb)));
            Vector3 chin = (lu.position + ru.position) * 0.5f + up * (arm * 0.12f) + fwd * (arm * 0.12f);
            Vector3 str = Vector3.Lerp(palm - fwd * (arm * 0.25f), chin, drawing ? 1f : 0f);
            HandsOnGun.Reach(anim, true, str, 1f, right - fwd * 0.4f, 0.7f);
        }

        // Оси лука по габаритам: самая длинная — плечи, средняя — куда летит стрела (рукоять впереди всего
        // остального, концы плеч и тетива позади), самая тонкая — вбок
        private void MeasureBow(Transform socket, Transform root)
        {
            Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
            bool any = false;
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (!(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;
                var b = r.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var c = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = socket.InverseTransformPoint(c);
                    min = Vector3.Min(min, p); max = Vector3.Max(max, p);
                }
                any = true;
            }
            if (!any) { bowAim = Vector3.forward; bowLimb = Vector3.up; return; }
            Vector3 size = max - min;
            int[] ax = { 0, 1, 2 };
            System.Array.Sort(ax, (a, b) => size[b].CompareTo(size[a]));
            Vector3 Axis(int i) => i == 0 ? Vector3.right : i == 1 ? Vector3.up : Vector3.forward;
            // Куда летит стрела — по дулу лука (по габаритам не понять: у луков 0.6×1.3×1.2 м — плечи и
            // глубина почти равны, и в первый раз лук встал плечами вдоль прицела, Стан 22.12)
            // Проверено снимками в игре (22.12): у всех луков плечи по Y модели, тетива на −Z, стрела по +Z
            MeasureBowString(socket, root);
            if (root.name.StartsWith("IG_Gun_") && root.name.Contains("Bow"))
            {
                bowAim = Vector3.forward; bowLimb = Vector3.up;
                return;
            }
            var gun = Character != null ? Character.GetGun() : null;
            if (gun != null && gun.muzzle != null && gun.muzzle.IsChildOf(root))
            {
                bowAim = socket.InverseTransformDirection(gun.muzzle.forward).normalized;
                // Плечи — самая длинная из двух других осей
                float best = -1f;
                foreach (int i in ax)
                {
                    Vector3 v = Axis(i);
                    if (Mathf.Abs(Vector3.Dot(v, bowAim)) > 0.7f) continue;
                    if (size[i] > best) { best = size[i]; bowLimb = v; }
                }
                bowLimb = Vector3.ProjectOnPlane(bowLimb, bowAim).normalized;
            }
            else
            {
                bowLimb = Axis(ax[0]);
                int aim = ax[1];
                bowAim = Axis(aim) * (Mathf.Abs(max[aim]) < Mathf.Abs(min[aim]) ? 1f : -1f);
            }
        }

        // Тетива лука в осях сокета: концы плеч (крайние по плечам точки со стороны тетивы) и точка натяга
        // на уровне рукояти. Берём локальные границы мешей (без раздувания мировых AABB)
        private Vector3 bowNock, bowTipA, bowTipB, bowGrip;
        private Transform bowStringBone;
        private float bowVisH, bowArrowLen;
        private float bowAimFix, bowReleaseUntil = -1f;
        private float bowArrowHideUntil = -1f, bowArrowK;
        private bool bowArrowForced, bowIsCompound; private Vector3 bowArrowLocal0;
        private static float SegDist(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a; float u = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
            return (p - (a + ab * u)).magnitude;
        }
        private System.Reflection.PropertyInfo bowCountP;
        private bool BowHasArrow()
        {
            if (bowAgentC == null) return true;
            try
            {
                if (bowCountP == null || bowCountP.DeclaringType == null || !bowCountP.DeclaringType.IsInstanceOfType(bowAgentC)) bowCountP = bowAgentC.GetType().GetProperty("BulletCount");
                return bowCountP == null || System.Convert.ToInt32(bowCountP.GetValue(bowAgentC)) > 0;
            }
            catch { return true; }
        }
        private Renderer bowArrowR;
        private bool bowReleasedNow, bowLastHandOk; private Vector3 bowLastHand;
        private int bowPulledFrame = -1;
        private Transform bowPulledSock;
        private Transform bowStringBone2; private Vector3 bowStr2Off; private float bowStr2Apex; private bool bowStrDrawn;
        /// <summary>Видимая тетива рекурсивного: натянута — в той же точке, что и наша (у пальцев), в покое — на своём месте</summary>
        private void PlaceString2(Transform sock)
        {
            if (bowStringBone2 == null || sock == null) return;
            Vector3 p = bowStrLocal + bowStr2Off;
            // Натянута — видимая тетива ровно в точке пальцев (как кость String со стрелой): со сдвигом покоя
            // (−15 см) она уходила к запястью, за кулак (Стан, 23.12, снимок обычного рекурсивного)
            if (bowStrDrawn) p.z = bowStrLocal.z - bowStr2Apex + cfg.BowString2Z;
            bowStringBone2.position = sock.TransformPoint(p);
        }
        private Vector3 bowStrSet, bowStrLocal; private int bowStrSetFrame = -1;
        private Transform bowHeldT, bowSockT, bowRootB; private int bowSeenFrame = -1;
        private readonly System.Collections.Generic.List<(Transform, Vector3, Quaternion)> bowModels = new System.Collections.Generic.List<(Transform, Vector3, Quaternion)>();
        private System.Reflection.FieldInfo bowRecoilF; private Component bowAgentC;
        private Vector3 bowHeldLp, bowRootLp, bowSockP; private Quaternion bowSockR; private Quaternion bowHeldLr, bowRootLr; private Transform bowBaseFor;
        /// <summary>Перед самой отрисовкой: середина натянутой тетивы — в сгибе пальцев правой руки. Игра при
        /// настоящем прицеле двигает кость String уже после нашего LateUpdate, и тетива уходила за кисть к
        /// запястью (скриншот Стана, 23.12)</summary>
        private void BowStringToFingers()
        {
            try
            {
                // Стрела на луке после выстрела: игра сразу кладёт новую, и она торчала у лица, пока первая
                // летит (Стан, 23.12). Прячем её на время выстрела и «наложения» следующей
                if (bowArrowR != null)
                {
                    bool hide = Time.time < bowArrowHideUntil;
                    if (bowArrowR.forceRenderingOff != hide) bowArrowR.forceRenderingOff = hide;
                }
                if (bowSeenFrame == Time.frameCount && bowHeldT != null && bowSockT != null)
                {
                    bowSockT.SetPositionAndRotation(bowSockP, bowSockR);
                    if (bowBaseFor != bowHeldT)
                    {
                        bowBaseFor = bowHeldT; bowRootB = null;
                        foreach (var t in bowHeldT.GetComponentsInChildren<Transform>(true)) if (t.name == "Root") { bowRootB = t; break; }
                        bowHeldLp = bowSockT.InverseTransformPoint(bowHeldT.position); bowHeldLr = Quaternion.Inverse(bowSockT.rotation) * bowHeldT.rotation;
                        if (bowRootB != null) { bowRootLp = bowRootB.localPosition; bowRootLr = bowRootB.localRotation; }
                        bowModels.Clear();
                        foreach (var t in bowHeldT.GetComponentsInChildren<Transform>(true))
                            if (t.name == "Model" || t.name == "GunModel") bowModels.Add((t, t.localPosition, t.localRotation));
                        bowRecoilF = null;
                        var ag0 = bowHeldT.GetComponent("ItemAgent_Gun");
                        if (ag0 != null) { bowAgentC = ag0; bowRecoilF = ag0.GetType().GetField("_recoilDistance", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public); }
                    }
                    // Отдача как у огнестрела выбивала лук из кулака к тетиве (Стан, 23.12) — лук стоит в кулаке
                    bowHeldT.SetPositionAndRotation(bowSockT.TransformPoint(bowHeldLp), bowSockT.rotation * bowHeldLr);
                    if (bowRootB != null) bowRootB.SetLocalPositionAndRotation(bowRootLp, bowRootLr);
                    // У рекурсивного лука игра ставит тетиву после нас (на 40-65 см): повторяем свою тетиву перед кадром.
                    // Только тетиву — кисть не трогаем (Стан, 23.12: снимок ледяного лука, тетива у лука, кулак пустой)
                    if (bowStringBone != null && bowStrSetFrame == Time.frameCount) { bowStringBone.position = bowSockT.TransformPoint(bowStrLocal); PlaceString2(bowSockT); }
                    // Простой лук: игра держит его стрелу выключенной до выстрела, на тетиве её не было (Стан, 23.12).
                    // Пока в луке есть стрела, показываем её и ставим хвостом на тетиву
                    // Рекурсивные: хвост стрелы торчал за кистью, наконечник не доходил до рукояти — ставим хвост на
                    // видимую тетиву (Стан, 23.12)
                    if (bowArrowR != null && bowStringBone != null && bowStrSetFrame == Time.frameCount && bowStrDrawn && Time.time >= bowArrowHideUntil && (bowStringBone2 != null || BowHasArrow()))
                    {
                        var ago = bowArrowR.gameObject;
                        if (bowStringBone2 == null && !ago.activeSelf) { ago.SetActive(true); bowArrowForced = true; }
                        // От исходного места каждый кадр: игра стрелу не возвращает, и сдвиг накапливался — стрела
                        // уезжала за кадр (Стан, 23.12: стрелы пропали)
                        bowArrow.localPosition = bowArrowLocal0;
                        // Блочный: стрела от пальцев у подбородка до полочки и на 15 см за рукоять
                        if (bowIsCompound && bowArrowLen > 0.01f && bowArrowK > 0.001f)
                        {
                            float drawW = (bowGrip.z - bowStrLocal.z) * bowSockT.lossyScale.z;
                            bowArrow.localScale = bowArrowBase * ((drawW + 0.15f) / (bowArrowLen * bowArrowK));
                        }
                        Mesh am = bowArrowR is SkinnedMeshRenderer asm ? asm.sharedMesh : bowArrowR.GetComponent<MeshFilter>()?.sharedMesh;
                        if (ago.activeInHierarchy && am != null)
                        {
                            var ab = am.bounds; float minZ = float.PositiveInfinity;
                            var m = bowSockT.worldToLocalMatrix * bowArrow.localToWorldMatrix;
                            for (int i = 0; i < 8; i++)
                            {
                                var c = ab.center + Vector3.Scale(ab.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                                minZ = Mathf.Min(minZ, m.MultiplyPoint3x4(c).z);
                            }
                            float dz = bowStrLocal.z + (bowStringBone2 != null ? cfg.BowString2Z : 0f) - minZ;
                            // Блочный: стрела висела на 12 см сбоку от лука и ниже полочки (Стан, 23.12) — ставим её ось
                            // в плоскость тетивы, на полочку над рукоятью
                            float dx = 0f, dy = 0f;
                            if (bowIsCompound)
                            {
                                var ac = m.MultiplyPoint3x4(ab.center);
                                dx = bowStrLocal.x - ac.x; dy = bowGrip.y + cfg.BowRestY - ac.y;
                            }
                            if (Mathf.Abs(dz) > 0.005f || dx != 0f || dy != 0f) bowArrow.position += bowSockT.TransformVector(new Vector3(dx, dy, dz));
                        }
                    }
                    else
                    {
                        if (bowArrow != null) bowArrow.localPosition = bowArrowLocal0;
                        if (bowArrowForced && bowArrowR != null && (Time.time < bowArrowHideUntil || !BowHasArrow()))
                        { bowArrowR.gameObject.SetActive(false); bowArrowForced = false; }
                    }
                    // Визуальная отдача игры (ItemAgent_Gun, 20 см назад) — у лука её нет: модель стоит в кулаке
                    if (bowRecoilF != null && bowAgentC != null) try { bowRecoilF.SetValue(bowAgentC, 0f); } catch { }
                    foreach (var (mt, mp, mr) in bowModels)
                    {
                        if (mt == null) continue;
                        mt.SetLocalPositionAndRotation(mp, mr);
                    }
                }
                // Тетиву к пальцам здесь больше не ставим: эта подгонка не работала в одобренной сборке, а включённая
                // замыкала кисть на саму себя (кисть тянется к тетиве, тетива — к кисти) и хват правой ломался (Стан, 23.12)
            }
            catch { }
        }
        /// <summary>Точка крючка правой руки: середина средних фаланг указательного, среднего и безымянного</summary>
        private Vector3 BowHook()
        {
            Vector3 sum = Vector3.zero; int n = 0;
            foreach (var b in new[] { HumanBodyBones.RightIndexIntermediate, HumanBodyBones.RightMiddleIntermediate, HumanBodyBones.RightRingIntermediate })
            {
                var t = anim.GetBoneTransform(b);
                if (t != null) { sum += t.position; n++; }
            }
            var rh = anim.GetBoneTransform(HumanBodyBones.RightHand);
            return n > 0 ? sum / n : (rh != null ? rh.position : Vector3.zero);
        }
        /// <summary>Наименьший зазор (м) от нижнего плеча и тетивы до корпуса — цилиндра радиусом 0,17 м по оси таз-шея</summary>
        private float BowGap(Transform sock, Vector3 a, Vector3 b)
        {
            Vector3 tipB = sock.TransformPoint(bowTipB), tipA = sock.TransformPoint(bowTipA);
            Vector3 str = bowStringBone != null ? bowStringBone.position : sock.TransformPoint(bowNock);
            Vector3 grip = sock.TransformPoint(bowGrip);
            float gap = float.PositiveInfinity;
            for (int i = 0; i <= 6; i++)
            {
                float t = i / 6f;
                foreach (var p in new[] { Vector3.Lerp(grip, tipB, t), Vector3.Lerp(str, tipB, t), Vector3.Lerp(str, tipA, t) })
                {
                    Vector3 ab = b - a;
                    float u = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
                    gap = Mathf.Min(gap, (p - (a + ab * u)).magnitude - 0.22f); // с жилетом и подсумками
                }
            }
            return gap;
        }
        private Transform bowArrow;
        private Vector3 bowArrowBase;
        private Renderer bowOwnString;
        private LineRenderer bowLine;
        private void MeasureBowString(Transform socket, Transform root)
        {
            Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
            bowOwnString = null;
            if (bowArrow != null) { bowArrow.localScale = bowArrowBase; bowArrow.localPosition = bowArrowLocal0; }
            if (bowArrowR != null) bowArrowR.forceRenderingOff = false;
            bowArrow = null; bowArrowR = null; bowArrowLen = 0f;
            bowIsCompound = root.name.Contains("Compound");
            var names = new System.Text.StringBuilder();
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                Bounds lb;
                if (r is SkinnedMeshRenderer sm && sm.sharedMesh != null) lb = sm.sharedMesh.bounds;
                else if (r is MeshRenderer && r.GetComponent<MeshFilter>() is MeshFilter mf && mf.sharedMesh != null) lb = mf.sharedMesh.bounds;
                else continue;
                string n = r.name.ToLowerInvariant();
                // Стрела торчит за тетиву и сдвигала точку натяга на 15–30 см назад (снимки 22.12)
                if (n.Contains("arrow"))
                {
                    names.Append(r.name).Append("(не в счёт) ");
                    if (bowArrow == null)
                    {
                        bowArrow = r.transform; bowArrowR = r; bowArrowBase = r.transform.localScale; bowArrowLocal0 = r.transform.localPosition;
                        var am = socket.worldToLocalMatrix * r.transform.localToWorldMatrix;
                        bowArrowLen = Mathf.Max(am.MultiplyVector(new Vector3(lb.size.x, 0, 0)).magnitude, am.MultiplyVector(new Vector3(0, lb.size.y, 0)).magnitude, am.MultiplyVector(new Vector3(0, 0, lb.size.z)).magnitude);
                    }
                    continue;
                }
                bool str = n.Contains("string") || n.Contains("rope") || n.Contains("line") || n.Contains("xian") || n.Contains("cord");
                if (str) bowOwnString = r;
                names.Append(r.name).Append(str ? "*" : "").Append(' ');
                var m = socket.worldToLocalMatrix * r.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    var c = lb.center + Vector3.Scale(lb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = m.MultiplyPoint3x4(c);
                    min = Vector3.Min(min, p); max = Vector3.Max(max, p);
                }
            }
            if (min.x > max.x) { bowNock = new Vector3(0f, 0f, -0.15f); bowTipA = bowTipB = bowNock; return; }
            bowVisH = max.y - min.y;
            // Плечи по Y, тетива на −Z (снимки 22.12)
            float cx = (min.x + max.x) * 0.5f;
            // Рукоять: середина сечения лука на высоте хвата утки (y≈0) по вершинам мешей. Утка держит лук
            // не за середину рукояти: у увеличенного рекурсивного лука рукоять уходила вперёд кулака (22.12)
            bowGrip = new Vector3(cx, 0f, 0f);
            string gripNote = "вершины недоступны";
            try
            {
                float h = Mathf.Max(0.02f, (max.y - min.y) * 0.05f);
                Vector3 sum = Vector3.zero; int cnt = 0;
                float zMin = float.PositiveInfinity, zMax = float.NegativeInfinity;
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                {
                    if (r.name.ToLowerInvariant().Contains("arrow")) continue;
                    Mesh mesh = r is SkinnedMeshRenderer sm2 ? sm2.sharedMesh : r.GetComponent<MeshFilter>()?.sharedMesh;
                    if (mesh == null || !mesh.isReadable) continue;
                    var m = socket.worldToLocalMatrix * r.transform.localToWorldMatrix;
                    foreach (var v0 in mesh.vertices)
                    {
                        var v = m.MultiplyPoint3x4(v0);
                        if (Mathf.Abs(v.y) > h || v.z < min.z + 0.03f) continue; // без тетивы
                        sum += v; cnt++; zMin = Mathf.Min(zMin, v.z); zMax = Mathf.Max(zMax, v.z);
                    }
                }
                if (cnt > 0)
                {
                    // Сечение рукояти — от задней до передней грани; стабилизатор блочного лука ниже хвата
                    bowGrip = new Vector3(sum.x / cnt, 0f, Mathf.Min((zMin + zMax) * 0.5f, zMin + 0.05f));
                    gripNote = "рукоять по " + cnt + " вершинам: z " + zMin.ToString("0.00") + ".." + zMax.ToString("0.00");
                }
            }
            catch (System.Exception e) { gripNote = e.Message; }
            bowNock = new Vector3(bowGrip.x, 0f, min.z);
            bowTipA = new Vector3(cx, max.y, min.z);
            bowTipB = new Vector3(cx, min.y, min.z);
            // У луков игры есть скелет BowArmature (снимки и лог 22.12): Up/Down — плечи от рукояти, Up_end/Down_end —
            // концы плеч, String — середина тетивы, игра анимирует её натяг. По ним — рукоять, тетива и концы
            bowStringBone = null;
            var bones = new System.Text.StringBuilder();
            Transform up = null, down = null, upEnd = null, downEnd = null;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t == root || t.name.ToLowerInvariant().Contains("arrow")) continue;
                bones.Append(t.name).Append(socket.InverseTransformPoint(t.position).ToString("0.00")).Append(' ');
                switch (t.name)
                {
                    case "Up": if (up == null) up = t; break;
                    case "Down": if (down == null) down = t; break;
                    case "Up_end": if (upEnd == null) upEnd = t; break;
                    case "Down_end": if (downEnd == null) downEnd = t; break;
                    case "String": if (bowStringBone == null) bowStringBone = t; break;
                }
            }
            if (up != null && down != null)
            {
                bowGrip = (socket.InverseTransformPoint(up.position) + socket.InverseTransformPoint(down.position)) * 0.5f;
                gripNote = "рукоять по костям Up/Down";
                // У рекурсивных луков скелет сдвинут от модели: по снимкам 23.12 рукоять между точкой утки и
                // костями (с костями лук уходил за кулак, без них — вперёд)
                if (root.name.Contains("AHBow")) { bowGrip = new Vector3(bowGrip.x * 0.5f, bowGrip.y, 0.10f); gripNote = "рукоять рекурсивного лука по снимкам"; }
            }
            // Видимая тетива может висеть на другой кости: у рекурсивных меш лука привязан к Armature/Root/Arrow,
            // а «String» (BowArmature_1) несёт только стрелу (Стан, 23.12: тетива ледяного лука оставалась у лука)
            bowStringBone2 = null;
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr.name.ToLowerInvariant().Contains("arrow") || smr.bones == null) continue;
                bool hasString = false; Transform alt = null;
                foreach (var bn in smr.bones) { if (bn == null) continue; if (bn == bowStringBone) hasString = true; if (bn.name == "Arrow" || bn.name == "String") alt = alt ?? bn; }
                if (!hasString && alt != null && alt != bowStringBone) bowStringBone2 = alt;
            }
            if (bowStringBone2 != null && bowStringBone != null) bowStr2Off = socket.InverseTransformPoint(bowStringBone2.position) - socket.InverseTransformPoint(bowStringBone.position);
            // Где на самом деле середина видимой тетивы относительно её кости: вершины меша по середине высоты,
            // самые задние (Стан, 23.12: тетива рекурсивного сходилась у запястья, а не в пальцах)
            bowStr2Apex = 0f;
            if (bowStringBone2 != null)
                try
                {
                    foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    {
                        if (smr.name.ToLowerInvariant().Contains("arrow") || System.Array.IndexOf(smr.bones, bowStringBone2) < 0) continue;
                        var baked = new Mesh(); smr.BakeMesh(baked, true);
                        var vs = baked.vertices; float bz = socket.InverseTransformPoint(bowStringBone2.position).z, by = socket.InverseTransformPoint(bowStringBone2.position).y;
                        float minZ = float.PositiveInfinity;
                        Vector3 bmin = Vector3.positiveInfinity, bmax = Vector3.negativeInfinity;
                        // BakeMesh без масштаба: вершины в осях рендерера, масштаб берём из его матрицы целиком
                        baked.Clear(); smr.BakeMesh(baked, false); vs = baked.vertices;
                        var m = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
                        foreach (var v0 in vs) { var l0 = socket.InverseTransformPoint(m.MultiplyPoint3x4(v0)); bmin = Vector3.Min(bmin, l0); bmax = Vector3.Max(bmax, l0); }
                        foreach (var v in vs)
                        {
                            Vector3 w = m.MultiplyPoint3x4(v), l = socket.InverseTransformPoint(w);
                            if (Mathf.Abs(l.y - by) < 0.04f && l.z < minZ) minZ = l.z;
                        }
                        Object.Destroy(baked);
                        if (!float.IsInfinity(minZ)) bowStr2Apex = minZ - bz;
                        break;
                    }
                }
                catch (System.Exception e) { Debug.Log(Tag + "середина тетивы: " + e.Message); }
            if (bowStringBone != null)
            {
                var sl = socket.InverseTransformPoint(bowStringBone.position);
                bowNock = new Vector3(bowGrip.x, bowGrip.y, sl.z);
            }
            else bowNock = new Vector3(bowGrip.x, bowGrip.y, bowNock.z);
            if (upEnd != null) bowTipA = socket.InverseTransformPoint(upEnd.position);
            if (downEnd != null) bowTipB = socket.InverseTransformPoint(downEnd.position);
        }

        // Своя тетива, пока лук натянут: две линии от концов плеч к пальцам; родная тетива прячется, если
        // она отдельным мешем
        private void DrawBowString(Transform socket, Vector3 fingers, bool drawn)
        {
            if (bowLine == null)
            {
                var go = new GameObject("SoldierBowString");
                go.transform.SetParent(instance.transform, false);
                bowLine = go.AddComponent<LineRenderer>();
                var sh = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color");
                if (sh != null) { var mat = new Material(sh); mat.color = new Color(0.92f, 0.9f, 0.85f); bowLine.material = mat; }
                bowLine.positionCount = 3;
                bowLine.widthMultiplier = 0.006f;
                bowLine.useWorldSpace = true;
                bowLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            bowLine.enabled = drawn;
            if (bowOwnString != null) bowOwnString.enabled = !drawn;
            if (!drawn) return;
            bowLine.SetPosition(0, socket.TransformPoint(bowTipA));
            bowLine.SetPosition(1, fingers);
            bowLine.SetPosition(2, socket.TransformPoint(bowTipB));
        }
        private void HideBowString()
        {
            if (bowLine != null) bowLine.enabled = false;
            if (bowOwnString != null) bowOwnString.enabled = true;
        }

        // Пальцы с луком: левая сжата на рукояти, правая крючком на тетиве
        private void CurlFingersOnBow()
        {
            if (anim == null || anim.avatar == null || !anim.avatar.isHuman) return;
            if (poseHandler == null) MakeRightFist();
            if (leftFingerMuscles == null) leftFingerMuscles = FingerMuscles("Left ");
            poseHandler.GetHumanPose(ref fistPose);
            foreach (int i in rightFingerMuscles)
            {
                string n = HumanTrait.MuscleName[i];
                fistPose.muscles[i] = n.Contains("Thumb") ? -0.6f : n.Contains("Little") ? -0.9f : -0.7f; // три пальца крючком на тетиве (Стан, 23.12)
            }
            foreach (int i in leftFingerMuscles)
                fistPose.muscles[i] = HumanTrait.MuscleName[i].Contains("Thumb") ? -0.4f : -1f;
            poseHandler.SetHumanPose(ref fistPose);
        }

        // ---------- холодное оружие ----------

        // Правая кисть сжата в кулак: мышцы пальцев поверх анимации
        private void MakeRightFist()
        {
            if (anim == null || anim.avatar == null || !anim.avatar.isHuman) return;
            if (poseHandler == null)
            {
                poseHandler = new HumanPoseHandler(anim.avatar, anim.transform);
                var idx = new List<int>();
                for (int i = 0; i < HumanTrait.MuscleCount; i++)
                {
                    string m = HumanTrait.MuscleName[i];
                    if (m.StartsWith("Right ") && m.EndsWith("Stretched") &&
                        (m.Contains("Thumb") || m.Contains("Index") || m.Contains("Middle") || m.Contains("Ring") || m.Contains("Little")))
                        idx.Add(i);
                }
                rightFingerMuscles = idx.ToArray();
            }
            // Запись позы заново кладёт поворот модели относительно персонажа (faceYaw) на таз: враг с холодным
            // бежал боком или спиной вперёд, хотя модель повёрнута по ходу (Стан, 25.12). Таз возвращаем
            // как был. У игрока faceYaw на ходу ноль, его поза одобрена и не меняется
            var hips = IsPlayer ? null : anim.GetBoneTransform(HumanBodyBones.Hips);
            Vector3 hipsPos = hips != null ? hips.position : Vector3.zero;
            Quaternion hipsRot = hips != null ? hips.rotation : Quaternion.identity;
            poseHandler.GetHumanPose(ref fistPose);
            foreach (int i in rightFingerMuscles)
                fistPose.muscles[i] = HumanTrait.MuscleName[i].Contains("Thumb") ? -0.3f : cfg.MeleeOpen; // пальцы до рукояти сгибает MeleeGrip
            // Левая без оружия сжата в кулак (Стан, 22.12; полусогнутые пальцы смыкались в кольцо)
            if (leftFingerMuscles == null) leftFingerMuscles = FingerMuscles("Left ");
            foreach (int i in leftFingerMuscles)
                fistPose.muscles[i] = HumanTrait.MuscleName[i].Contains("Thumb") ? -0.4f : -1f;
            poseHandler.SetHumanPose(ref fistPose);
            if (hips != null) hips.SetPositionAndRotation(hipsPos, hipsRot);
        }

        // Пальцы на оружии: в клипах Mixamo кисти полуоткрыты и висят над рукоятью и цевьём.
        // Правая обхватывает рукоять (указательный слегка согнут — на спуске), левая — цевьё.
        private int[] leftFingerMuscles;
        private static int[] FingerMuscles(string side)
        {
            var idx = new List<int>();
            for (int i = 0; i < HumanTrait.MuscleCount; i++)
            {
                string m = HumanTrait.MuscleName[i];
                if (m.StartsWith(side) && m.EndsWith("Stretched") &&
                    (m.Contains("Thumb") || m.Contains("Index") || m.Contains("Middle") || m.Contains("Ring") || m.Contains("Little")))
                    idx.Add(i);
            }
            return idx.ToArray();
        }
        private void CurlFingersOnGun()
        {
            if (anim == null || anim.avatar == null || !anim.avatar.isHuman) return;
            if (poseHandler == null) MakeRightFist();
            if (leftFingerMuscles == null)
            {
                var idx = new List<int>();
                for (int i = 0; i < HumanTrait.MuscleCount; i++)
                {
                    string m = HumanTrait.MuscleName[i];
                    if (m.StartsWith("Left ") && m.EndsWith("Stretched") &&
                        (m.Contains("Thumb") || m.Contains("Index") || m.Contains("Middle") || m.Contains("Ring") || m.Contains("Little")))
                        idx.Add(i);
                }
                leftFingerMuscles = idx.ToArray();
            }
            poseHandler.GetHumanPose(ref fistPose);
            foreach (int i in rightFingerMuscles)
            {
                string m = HumanTrait.MuscleName[i];
                fistPose.muscles[i] = m.Contains("Thumb") ? -0.3f : m.Contains("Index") ? cfg.TriggerFingerCurl : cfg.GripFingerCurl;
            }
            foreach (int i in leftFingerMuscles)
                fistPose.muscles[i] = HumanTrait.MuscleName[i].Contains("Thumb")
                    ? (holdingPistol ? cfg.PistolLeftThumb : -0.2f)
                    : (holdingPistol ? cfg.PistolLeftCurl : cfg.ForeFingerCurl);
            poseHandler.SetHumanPose(ref fistPose);
        }

        // Предмет в кулаке: рукоять в ладони. У предметов игры длинная ось — Y, рукоять в начале координат.
        private void PlaceMeleeGrip()
        {
            // Рука поднята перед собой, предмет смотрит вверх-вперёд, чуть внутрь
            var body = instance.transform;
            // Вверх-вперёд у лица выглядело плохо (Стан, 19.12): предмет вперёд, чуть вверх
            bool ownRest = tweak.RestF != 0f || tweak.RestU != 0f;
            Vector3 blade = (body.forward * (ownRest ? tweak.RestF : cfg.MeleeForward) + body.up * (ownRest ? tweak.RestU : cfg.MeleeUp) - body.right * 0.1f).normalized;
            // Кромка (топора, ножа, тесака) — в сторону удара: вперёд-вниз от рукояти. Раньше бралось
            // направление пальцев, а когда предмет стал смотреть вперёд, пальцы почти совпали с ним, и кромка
            // вставала вверх: всё холодное оружие оказалось вверх ногами (Стан, 19.12)
            Vector3 fwd = Vector3.ProjectOnPlane(body.forward, blade);
            if (fwd.sqrMagnitude < 1e-6f) fwd = Vector3.ProjectOnPlane(-body.up, blade);
            // Кромка у моделей на стороне +Z (топоры, тесаки, кукри, коса), у части ножей на −Z (WeaponTweaks.EdgeBack)
            Quaternion rest = Quaternion.LookRotation(cfg.MeleeFlip != tweak.EdgeBack ? -fwd.normalized : fwd.normalized, blade);
            // Взмах: анимация удара утки крутит её сокет. Берём поворот сокета утки относительно её модели,
            // вне удара запоминаем его как покой, во время удара добавляем отличие от покоя к нашему хвату —
            // предмет снова машет (поворот целиком задавался от тела, и взмах пропал, Стан 19.12)
            Quaternion swing = Quaternion.identity;
            if (originalRightSocket != null)
            {
                var mr = model.transform.rotation;
                Quaternion rel = Quaternion.Inverse(mr) * originalRightSocket.rotation;
                if (!hasMeleeRest || Time.time > meleeSwingUntil)
                {
                    meleeRest = hasMeleeRest ? Quaternion.Slerp(meleeRest, rel, 1f - Mathf.Exp(-10f * Time.deltaTime)) : rel;
                    hasMeleeRest = true;
                }
                else
                {
                    swing = mr * (rel * Quaternion.Inverse(meleeRest)) * Quaternion.Inverse(mr);
                    // После взмаха утка возвращает сокет через верх, и предмет на полсекунды вставал
                    // вертикально сквозь голову (Стан, 22.12). Как только взмах прошёл пик (угол пошёл
                    // назад) или ушёл за 150°, дальше сокет утки не слушаем: от конца взмаха прямо в покой
                    swing.ToAngleAxis(out float ang, out _);
                    if (ang > 180f) ang = 360f - ang;
                    if (meleeReturnT < 0f)
                    {
                        meleePeak = Mathf.Max(meleePeak, ang);
                        if ((meleePeak > 30f && ang < meleePeak - 20f) || ang > 150f) { meleeReturnT = 0f; meleeHeld = meleeLast; }
                        else meleeLast = swing;
                    }
                    if (meleeReturnT >= 0f)
                    {
                        meleeReturnT += Time.deltaTime;
                        swing = Quaternion.Slerp(meleeHeld, Quaternion.identity, Mathf.SmoothStep(0f, 1f, meleeReturnT / 0.2f));
                    }
                }
            }
            // Толщину рукояти меряем один раз на предмет: модель может появиться в сокете на кадр позже
            var held = Character.CurrentHoldItemAgent;
            // и только когда размер и сдвиг (tweak) уже от этого предмета, а не от предыдущего
            if (held != handleFor && held != null && held == pistolCheckedFor && held.transform.IsChildOf(weaponSocket))
            {
                handleFor = held;
                meleeHandle = MeleeGrip.Measure(weaponSocket, held.transform, tweak.Out, tweak.Middle, tweak.Crooked);
            }
            if (MeleeGrip.Place(anim, rest, swing, held == handleFor ? meleeHandle : MeleeGrip.Handle.Default, Scale, cfg.MeleeWristMax, body, out var gripPos, out var gripRot))
            {
                if (tweak.Middle || tweak.ThumbSide) MeleeGrip.WrapThumb(anim, tweak.ThumbSide);
                if (tweak.Rings) MeleeGrip.PlaceRings(anim, weaponSocket.lossyScale.x, ref gripPos, ref gripRot);
                weaponSocket.SetPositionAndRotation(gripPos, gripRot);
            }
        }
        /// <summary>Парные пушки на обеих руках; в кувырке крутятся вместе с грудью</summary>
        private void PlaceTwinGuns(bool rolling)
        {
            var held = Character.CurrentHoldItemAgent;
            var body = instance.transform;
            var chest = anim.GetBoneTransform(HumanBodyBones.Chest) ?? anim.GetBoneTransform(HumanBodyBones.Spine);
            if (held == null || chest == null || !held.transform.IsChildOf(weaponSocket)) { twinPlaced = false; return; }
            if (rolling && twinPlaced)
                weaponSocket.SetPositionAndRotation(chest.position + chest.rotation * twinRelPos, chest.rotation * twinRelRot);
            else
            {
                TwinGuns.Square(anim, body);
                if (!TwinGuns.Centre(anim, body, Scale, out var centre)) return;
                weaponSocket.rotation = Quaternion.LookRotation(body.forward, body.up);
                weaponSocket.position += centre - held.transform.position;
                AimWeaponAtTarget();
                weaponSocket.position += centre - held.transform.position;
                twinRelPos = Quaternion.Inverse(chest.rotation) * (weaponSocket.position - chest.position);
                twinRelRot = Quaternion.Inverse(chest.rotation) * weaponSocket.rotation;
                twinPlaced = true;
            }
            Vector3 p = weaponSocket.position; Quaternion q = weaponSocket.rotation;
            TwinGuns.Arms(anim, held, body);
            weaponSocket.SetPositionAndRotation(p, q); // сокет висит на правой кисти
        }

        /// <summary>Магическая рука вместо правой: от плечевого сустава на прицел; в кувырке крутится вместе с грудью</summary>
        private void PlaceMagicArm(bool rolling)
        {
            var held = Character.CurrentHoldItemAgent;
            var chest = anim.GetBoneTransform(HumanBodyBones.Chest) ?? anim.GetBoneTransform(HumanBodyBones.Spine);
            if (held == null || chest == null || !held.transform.IsChildOf(weaponSocket)) { magicPlaced = false; return; }
            if (rolling && magicPlaced) { weaponSocket.rotation = chest.rotation * magicRel; magicArm.Stick(held); return; }
            if (originalRightSocket != null) weaponSocket.rotation = originalRightSocket.rotation * Quaternion.Euler(cfg.WeaponRotX, cfg.WeaponRotY, cfg.WeaponRotZ);
            // Наведение крутит вокруг сокета, плечо при этом сходит с места: ставим его обратно и наводим ещё раз
            for (int i = 0; i < 3; i++) { magicArm.Stick(held); AimWeaponAtTarget(); }
            magicArm.Stick(held);
            magicRel = Quaternion.Inverse(chest.rotation) * weaponSocket.rotation;
            magicPlaced = true;
        }

        private void PlaceItemGrip()
        {
            var held = Character.CurrentHoldItemAgent;
            if (held == null || !held.transform.IsChildOf(weaponSocket)) return;
            // Предмет мог смениться после Update: вид берём от того, что в руке сейчас, иначе размер достаётся от прошлого
            itemKind = ItemGrip.KindOf(held);
            if (itemKind == ItemGrip.Kind.None) return;
            if (itemKind == ItemGrip.Kind.Icon) { PlaceIcon(held); return; }
            if (held != itemResized) { itemResized = held; ItemGrip.Resize(held, itemKind); }
            if (ItemGrip.Place(anim, itemKind, instance.transform, Scale, weaponSocket.lossyScale.x, cfg.MeleeWristMax, weaponSocket.rotation, out var p, out var r))
                weaponSocket.SetPositionAndRotation(p, r);
        }
        internal IconGrip.Placed Icon;
        /// <summary>Расходник или граната: рука берёт картинку, а сокет остаётся на месте — из него игра бросает гранату</summary>
        private void PlaceIcon(DuckovItemAgent held)
        {
            if (Icon == null || Icon.Agent != held) Icon = IconGrip.Take(held);
            Vector3 p = weaponSocket.position; Quaternion q = weaponSocket.rotation;
            bool ok = IconGrip.Place(anim, Icon, instance.transform, Scale, cfg.MeleeWristMax);
            weaponSocket.SetPositionAndRotation(p, q); // сокет висит на кисти, а кисть переставили
            if (ok) Icon.Face(Camera.main != null ? Camera.main.transform : null);
        }

        // Линия броска и вылет — из ладони
        internal readonly ThrowLine throwLine = new ThrowLine();
        private void TickThrowLine(Vector3 game)
        {
            var held = Character != null ? Character.CurrentHoldItemAgent : null;
            bool icon = held != null && itemKind == ItemGrip.Kind.Icon && Icon != null && Icon.Agent == held && Icon.Sprite != null;
            // Чуть выше ладони — там сам предмет, а не кожа перчатки
            Vector3 palm = icon ? Icon.Grip + Vector3.up * 0.06f : weaponSocket.position;
            throwLine.Tick(Character, palm, game);
        }

        // Брошенное игроком летит того же размера, что было в руке
        private int thrownFrame = -1;
        private float thrownSize;
        private bool thrownIcon;
        private readonly HashSet<Grenade> launched = new HashSet<Grenade>();
        private void OnThrow()
        {
            var held = Character != null ? Character.CurrentHoldItemAgent : null;
            if (!IsPlayer || held == null) return;
            throwLine.OnRelease(Character);
            // Гранаты, что уже летят, не трогаем
            launched.Clear();
            foreach (var g in FindObjectsByType<Grenade>(FindObjectsSortMode.None)) launched.Add(g);
            thrownFrame = Time.frameCount; thrownIcon = ItemGrip.KindOf(held) == ItemGrip.Kind.Icon;
            if (!thrownIcon) return;
            thrownSize = Icon != null && Icon.Agent == held ? Icon.Fit.Size : IconGrip.For(IconGrip.PrefabOf(held)).Size;
        }
        private void FitThrown()
        {
            if (thrownFrame < 0) return;
            if (Time.frameCount > thrownFrame + 1) { thrownFrame = -1; return; }
            foreach (var g in FindObjectsByType<Grenade>(FindObjectsSortMode.None))
            {
                if (g.damageInfo.fromCharacter != Character) continue;
                if (launched.Add(g)) throwLine.Launch(Character, g);
                if (!thrownIcon || g.GetComponent<FlySize>() != null) continue;
                var f = FlySize.Fit(g, thrownSize);
            }
        }
        private DuckovItemAgent handleFor;
        private MeleeGrip.Handle meleeHandle;
        private Quaternion meleeRest;
        private bool hasMeleeRest;
        private float meleeSwingUntil;
        private float meleePeak, meleeReturnT = -1f;
        private Quaternion meleeHeld = Quaternion.identity, meleeLast = Quaternion.identity;

        // Пистолет — по длине модели: у предметов игры нет типа оружия, а сдвиг под автомат (рукоять
        // в 25 см перед кистью) оставлял пистолет висеть между рук
        private bool IsPistol(DuckovItemAgent agent)
        {
            if (agent == null) return false;
            var root = agent.transform;
            Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
            bool any = false;
            void Add(Transform t, Bounds b)
            {
                for (int i = 0; i < 8; i++)
                {
                    var c = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = root.InverseTransformPoint(t.TransformPoint(c));
                    min = Vector3.Min(min, p); max = Vector3.Max(max, p);
                }
                any = true;
            }
            foreach (var mf in agent.GetComponentsInChildren<MeshFilter>(true))
                if (mf.sharedMesh != null) Add(mf.transform, mf.sharedMesh.bounds);
            foreach (var sm in agent.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (sm.sharedMesh != null) Add(sm.transform, sm.sharedMesh.bounds);
            if (!any) return false;
            Vector3 size = Vector3.Scale(max - min, root.lossyScale);
            float len = Mathf.Max(size.x, Mathf.Max(size.y, size.z));
            // В руке солдата сокет может быть увеличен (pistolScale): длину считаем в размере игры
            if (weaponSocket != null && root.IsChildOf(weaponSocket) && weaponSocket.lossyScale.x > 1e-4f) len /= weaponSocket.lossyScale.x;
            // У части пистолетов на модели эффекты (огонь, свечение), и длина выходит больше: их узнаём по имени
            string id = agent.Item != null ? agent.Item.name : "";
            bool named = id.StartsWith("PST_") || id.StartsWith("MAG_Desert") || id.Contains("GLick") || id.Contains("Glick");
            var tweak = WeaponTweaks.For(id);
            // Цевьё короче, чем нужно левой руке (от рукояти до дула меньше minForend): левая висела бы
            // в воздухе — держим как пистолет (правило Стана, 18.12)
            float reach = -1f;
            foreach (var t in agent.GetComponentsInChildren<Transform>(true))
                if (t.name == "Muzzle")
                {
                    reach = (t.position - root.position).magnitude;
                    if (weaponSocket != null && root.IsChildOf(weaponSocket) && weaponSocket.lossyScale.x > 1e-4f) reach /= weaponSocket.lossyScale.x;
                    break;
                }
            bool shortForend = reach > 0f && reach < cfg.MinForend && agent.handAnimationType != HandheldAnimationType.bow;
            bool pistol = tweak.Pose == WeaponTweaks.PoseKind.Pistol ||
                          (tweak.Pose == WeaponTweaks.PoseKind.Auto && (named || shortForend || (len > 0.05f && len < cfg.PistolMaxLength)));
            return pistol;
        }

        private Vector3[] GunCorners(DuckovItemAgent agent)
        {
            if (agent == null || weaponSocket == null || !agent.transform.IsChildOf(weaponSocket)) return null;
            Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
            bool any = false;
            void Add(Transform t, Bounds b)
            {
                for (int i = 0; i < 8; i++)
                {
                    var c = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = weaponSocket.InverseTransformPoint(t.TransformPoint(c));
                    min = Vector3.Min(min, p); max = Vector3.Max(max, p);
                }
                any = true;
            }
            foreach (var mf in agent.GetComponentsInChildren<MeshFilter>(true))
                if (mf.sharedMesh != null) Add(mf.transform, mf.sharedMesh.bounds);
            foreach (var sm in agent.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (sm.sharedMesh != null) Add(sm.transform, sm.sharedMesh.bounds);
            if (!any) return null;
            // Габариты в метры игры; больше 2.5 м — это эффекты на модели, по ним приклад не ищем
            Vector3 size = Vector3.Scale(max - min, weaponSocket.localScale) * Mathf.Max(0.01f, Scale);
            if (Mathf.Max(size.x, Mathf.Max(size.y, size.z)) > 2.5f) return new Vector3[0];
            var r = new Vector3[8];
            for (int i = 0; i < 8; i++)
                r[i] = new Vector3((i & 1) == 0 ? min.x : max.x, (i & 2) == 0 ? min.y : max.y, (i & 4) == 0 ? min.z : max.z);
            return r;
        }

        // Буллпапы (StG-77, MDR, QBZ): магазин за рукоятью, и со сдвигом под автомат приклад
        // уходил за плечо. Задний край оружия должен быть не ближе ButtInFront перед плечевым суставом,
        // как у АК (замер 4 см, Стану нравится); иначе оружие сдвигается вперёд. Было «не дальше 8 см
        // за плечом» — MDR (−6) и StG (−9) так и остались за плечом.
        private const float ButtInFront = 0.04f;
        private void KeepButtInFront()
        {
            if (gunCorners == null) return;
            var shoulder = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
            if (shoulder == null) return;
            Vector3 fwd = model.transform.forward; fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) return;
            fwd.Normalize();
            float back = float.MaxValue;
            foreach (var c in gunCorners)
                back = Mathf.Min(back, Vector3.Dot(weaponSocket.TransformPoint(c) - shoulder.position, fwd));
            float limit = ButtInFront * Scale;
            // Огонь и свечение на модели («Пламенный» АК) раздувают габариты на метры: сдвиг не больше 25 см,
            // иначе оружие улетало от солдата
            if (back < limit) weaponSocket.position += fwd * Mathf.Min(limit - back, 0.25f * Scale);
        }

        private WeaponTweaks.Tweak tweak;

        internal void ApplyPistolScale()
        {
            if (weaponSocket == null) return;
            tweak = WeaponTweaks.For(pistolCheckedFor != null && pistolCheckedFor.Item != null ? pistolCheckedFor.Item.name : null);
            float s = (holdingPistol ? Mathf.Max(0.1f, cfg.PistolScale) : 1f) * Mathf.Max(0.1f, tweak.Scale);
            weaponSocket.localScale = Vector3.one * (s / Mathf.Max(0.01f, Scale));
        }

        // Клипы ходьбы с винтовкой наклоняют корпус вперёд, как при прицеливании. Стан хочет идти в той же
        // позе, что стоя: запоминаем поворот позвоночника и головы (в осях модели) стоя и на ходьбе ставим
        // его же. На бегу без стрельбы — средний наклон из клипа бега (18.12, 25.12)
        private static readonly HumanBodyBones[] spineChain = { HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest, HumanBodyBones.Neck, HumanBodyBones.Head };
        // Стойка у всех автоматов одна, у пистолета своя. Раньше она забывалась при каждой смене оружия,
        // и до первой остановки корпус с руками качало клипом ходьбы
        private readonly Quaternion[] standSpineLong = new Quaternion[5], standSpinePistol = new Quaternion[5];
        private bool hasSpineLong, hasSpinePistol;
        private float spineHold, spineRunBlend;
        private void StandUprightWhenWalking()
        {
            if (Character == null) { spineHold = 0f; spineRunBlend = 0f; return; }
            bool shoulder = tweak.Pose == WeaponTweaks.PoseKind.Shoulder; // РПГ: стоя и на шаге корпус из клипа, держим только бег
            var mvc = Character.movementControl;
            if (mvc == null) return;
            var mr = model.transform.rotation;
            var inv = Quaternion.Inverse(mr);
            bool moving = mvc.Moving;
            bool runPose = mvc.Running && !triggerHeld && !Character.IsInAdsInput;
            var standSpine = holdingPistol ? standSpinePistol : standSpineLong;
            bool hasStandSpine = !shoulder && (holdingPistol ? hasSpinePistol : hasSpineLong);
            if (!moving && !shoulder)
            {
                float k = hasStandSpine ? 1f - Mathf.Exp(-10f * Time.deltaTime) : 1f;
                for (int i = 0; i < spineChain.Length; i++)
                {
                    var b = anim.GetBoneTransform(spineChain[i]);
                    if (b != null) standSpine[i] = hasStandSpine ? Quaternion.Slerp(standSpine[i], inv * b.rotation, k) : inv * b.rotation;
                }
                hasStandSpine = true;
                if (holdingPistol) hasSpinePistol = true; else hasSpineLong = true;
            }
            // Стоя с этим видом оружия ещё не были: корпус стоя у пистолета и автомата почти одинаков
            if (!shoulder && !hasStandSpine && (holdingPistol ? hasSpineLong : hasSpinePistol)) { standSpine = holdingPistol ? standSpineLong : standSpinePistol; hasStandSpine = true; }
            // На бегу плечи крутились в такт шагам, оружие смотрит прямо, и локти от этого ходили на 15–20 см.
            // Держим средний наклон корпуса из клипа бега
            var run = LearnRunPose(runSpines, spineChain, false);
            spineRunBlend = Mathf.MoveTowards(spineRunBlend, moving && runPose && run != null ? 1f : 0f, Time.deltaTime * 5f);
            spineHold = Mathf.MoveTowards(spineHold, moving && (hasStandSpine || (runPose && run != null)) ? 1f : 0f, Time.deltaTime * 5f);
            if (spineHold <= 0.001f || (!hasStandSpine && run == null)) return;
            if (shoulder && !(runPose && moving)) spineRunBlend = 0f;
            for (int i = 0; i < spineChain.Length; i++)
            {
                var b = anim.GetBoneTransform(spineChain[i]);
                if (b == null) continue;
                Quaternion q = !hasStandSpine ? run.Rot[i] : run == null ? standSpine[i] : Quaternion.Slerp(standSpine[i], run.Rot[i], spineRunBlend);
                b.rotation = Quaternion.Slerp(b.rotation, mr * q, spineHold);
            }
        }

        // На шаге плечи и локти качал клип ходьбы: кисти стоят на оружии (PlaceHandsOnGun), а локоть под ними
        // болтался, «как тряпочка» (Стан, 25.12: «зафиксируй руку, как при стоянии»). Запоминаем руки стоя
        // (повороты костей относительно родителя, до поправок) и на ходьбе ставим их же. Перезарядка и лук — как в клипе.
        // На бегу посадка оружия своя, и её Стан одобрял, а качания рук быть не должно (25.12: АК-47 «дёргается
        // именно на бегу»): там держим среднюю за несколько шагов позу рук самого клипа бега
        private static readonly HumanBodyBones[] armBones =
        {
            HumanBodyBones.RightShoulder, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
            HumanBodyBones.LeftShoulder, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand
        };
        private sealed class ArmPose { public readonly Quaternion[] Rot = new Quaternion[8]; }
        // Клипы для всех автоматов одни, у пистолета свой: оружие сменили на ходу — поза стоя уже известна.
        // Общая по модели — для тех, кто взял первое оружие на ходу
        private static readonly System.Collections.Generic.Dictionary<string, ArmPose> armPoses = new System.Collections.Generic.Dictionary<string, ArmPose>();
        private ArmPose standArmsLong, standArmsPistol;
        private float armHold, armStillFor, armRunFor, armRunBlend;
        private const float RunPoseDelay = 0.25f, RunPoseTime = 1.5f; // аниматор переходит к бегу; сколько усредняем
        private sealed class RunPose
        {
            private readonly Vector4[] sum; public readonly Quaternion[] Rot; public float Time;
            public RunPose(int n) { sum = new Vector4[n]; Rot = new Quaternion[n]; for (int i = 0; i < n; i++) Rot[i] = Quaternion.identity; }
            public void Add(int i, Quaternion q, float dt)
            {
                var v = new Vector4(q.x, q.y, q.z, q.w);
                if (Vector4.Dot(sum[i], v) < 0f) v = -v; // q и −q — один поворот
                sum[i] += v * dt;
                Vector4 m = sum[i].normalized;
                Rot[i] = new Quaternion(m.x, m.y, m.z, m.w);
            }
        }
        private static readonly System.Collections.Generic.Dictionary<string, RunPose> runArms = new System.Collections.Generic.Dictionary<string, RunPose>();
        private static readonly System.Collections.Generic.Dictionary<string, RunPose> runSpines = new System.Collections.Generic.Dictionary<string, RunPose>();
        private string PoseKey => PrefabName + (holdingPistol ? "/pistol" : "");

        // Средняя поза за шаги бега: один раз за игру на модель и вид оружия. Пока не набралось RunPoseTime секунд,
        // возвращает null (держим стойку): по неполному шагу средняя сама плывёт, и локоть полз на 7 см.
        // Учим только на установившемся беге лицом вперёд. local — повороты относительно родителя, иначе в осях модели
        private RunPose LearnRunPose(System.Collections.Generic.Dictionary<string, RunPose> store, HumanBodyBones[] bones, bool local)
        {
            string key = PoseKey;
            store.TryGetValue(key, out var run);
            if (run != null && run.Time >= RunPoseTime) return run;
            if (armRunFor <= RunPoseDelay) return null;
            Vector3 v = Character.Velocity; v.y = 0f;
            Vector3 f = model.transform.forward; f.y = 0f;
            if (Vector3.Angle(v, f) > 30f) return null;
            if (run == null) store[key] = run = new RunPose(bones.Length);
            float dt = Mathf.Max(Time.deltaTime, 1e-4f);
            run.Time += dt;
            var inv = Quaternion.Inverse(model.transform.rotation);
            for (int i = 0; i < bones.Length; i++)
            {
                var b = anim.GetBoneTransform(bones[i]);
                if (b != null) run.Add(i, local ? b.localRotation : inv * b.rotation, dt);
            }
            return run.Time >= RunPoseTime ? run : null;
        }

        // Сколько длится бег с огнестрелом без стрельбы и перезарядки (до корпуса и рук: им нужно одно и то же)
        private void TickRunPose()
        {
            var mvc = Character != null ? Character.movementControl : null;
            var gun = Character != null ? Character.GetGun() : null;
            bool run = !noGun && !holdingBow && mvc != null && mvc.Moving && mvc.Running && !triggerHeld && !Character.IsInAdsInput
                       && !(gun != null && gun.IsReloading()) && !InReloadState() && (holdingPistol ? pistolWeight >= 1f : pistolWeight <= 0f);
            armRunFor = run ? armRunFor + Time.deltaTime : 0f;
        }

        private void HoldArmsWhenWalking()
        {
            var mvc = Character != null ? Character.movementControl : null;
            if (noGun || holdingBow || mvc == null || !anim.isHuman) { armHold = 0f; armStillFor = 0f; armRunBlend = 0f; return; }
            bool moving = mvc.Moving;
            bool runPose = mvc.Running && !triggerHeld && !Character.IsInAdsInput;
            var gun = Character.GetGun();
            bool reload = (gun != null && gun.IsReloading()) || InReloadState();
            // Пистолет только что взяли: слой рук ещё не встал
            bool settled = !reload && (holdingPistol ? pistolWeight >= 1f : pistolWeight <= 0f);
            armStillFor = !moving && settled ? armStillFor + Time.deltaTime : 0f;
            var pose = holdingPistol ? standArmsPistol : standArmsLong;
            string key = PoseKey;
            // Сразу после остановки аниматор ещё смешивает шаг со стойкой: ждём, иначе запомнится рука на полпути
            if (armStillFor > 0.35f)
            {
                bool first = pose == null;
                if (first)
                {
                    pose = new ArmPose();
                    if (holdingPistol) standArmsPistol = pose; else standArmsLong = pose;
                    armPoses[key] = pose;
                }
                float k = first ? 1f : 1f - Mathf.Exp(-10f * Time.deltaTime);
                for (int i = 0; i < armBones.Length; i++)
                {
                    var b = anim.GetBoneTransform(armBones[i]);
                    if (b != null) pose.Rot[i] = first ? b.localRotation : Quaternion.Slerp(pose.Rot[i], b.localRotation, k);
                }
            }
            if (pose == null) armPoses.TryGetValue(key, out pose);
            var run = LearnRunPose(runArms, armBones, true);
            armRunBlend = Mathf.MoveTowards(armRunBlend, moving && runPose && run != null ? 1f : 0f, Time.deltaTime * 5f);
            armHold = Mathf.MoveTowards(armHold, moving && !reload && (pose != null || (runPose && run != null)) ? 1f : 0f, Time.deltaTime * 5f);
            if (armHold <= 0.001f || (pose == null && run == null)) return;
            for (int i = 0; i < armBones.Length; i++)
            {
                var b = anim.GetBoneTransform(armBones[i]);
                if (b == null) continue;
                Quaternion q = pose == null ? run.Rot[i] : run == null ? pose.Rot[i] : Quaternion.Slerp(pose.Rot[i], run.Rot[i], armRunBlend);
                b.localRotation = Quaternion.Slerp(b.localRotation, q, armHold);
            }
        }

        private static readonly int reloadState = Animator.StringToHash("Reload");
        private bool InReloadState()
        {
            for (int l = 0; l < anim.layerCount; l++)
                if (anim.GetCurrentAnimatorStateInfo(l).shortNameHash == reloadState || (anim.IsInTransition(l) && anim.GetNextAnimatorStateInfo(l).shortNameHash == reloadState)) return true;
            return false;
        }

        // Стоя оружие прижато к груди, а клип ходьбы с винтовкой держит руки дальше от тела, и оружие
        // (оно от правой кисти) отходило вперёд. Запоминаем, где оружие относительно груди стоя, и на
        // ходьбе ставим его туда же; руки до него дотягивает PlaceHandsOnGun. Только на бегу, когда
        // не стреляют, оружие остаётся чуть впереди, как в клипе (просьба Стана 18.12)
        private Vector3 standChestRel;
        private bool hasStandChestRel;
        private float chestHold;
        // Пато Чапо и «Малый босс» (утка CharacterModel_Duck_Boss_1) держали автомат вертикально: сокет руки
        // этой утки повёрнут иначе, чем у остальных, и оружие, повторяя его, вставало стволом вверх или вниз
        // (Стан 19.12); так же у островных Jeff, Wu и Orange (0_CharacterModel_Boss_*, 24.12). Для таких уток ставим оружие сами: ствол вперёд по корпусу,
        // верх оружия вверх; наведение потом доворачивает ствол на цель как обычно. Остальные NPC и игрок — как было
        private bool? oddDuckSocket;
        private void LevelNpcGun()
        {
            if (noGun || tweak.Pose == WeaponTweaks.PoseKind.Shoulder) return;
            if (oddDuckSocket == null) oddDuckSocket = model != null && (model.name.StartsWith("CharacterModel_Duck_Boss") || model.name.StartsWith("0_CharacterModel_Boss_"));
            if (oddDuckSocket != true) return;
            var gun = Character != null ? Character.GetGun() : null;
            var agent = Character != null ? Character.CurrentHoldItemAgent : null;
            if (gun == null || agent == null || gun.muzzle == null || !gun.muzzle.IsChildOf(weaponSocket)) return;
            var mt = model.transform;
            Vector3 fLocal = weaponSocket.InverseTransformDirection(gun.muzzle.forward);
            Vector3 uLocal = weaponSocket.InverseTransformDirection(gun.muzzle.up); // у ствола оси как у оружия: вперёд по стволу, вверх — верх
            if (fLocal.sqrMagnitude < 1e-6f || Vector3.Cross(fLocal, uLocal).sqrMagnitude < 1e-6f) return;
            Vector3 pivot = weaponSocket.position;
            weaponSocket.rotation = Quaternion.LookRotation(mt.forward, mt.up) * Quaternion.Inverse(Quaternion.LookRotation(fLocal, uLocal));
            weaponSocket.position = pivot;
        }

        private void HoldAtChestWhenWalking()
        {
            if (!cfg.HandsOnGun || tweak.Pose == WeaponTweaks.PoseKind.Shoulder || noGun || holdingPistol || Character == null) { chestHold = 0f; return; }
            var chest = anim.GetBoneTransform(HumanBodyBones.Chest);
            var mvc = Character.movementControl;
            if (chest == null || mvc == null) return;
            // В осях груди, а не модели: на ходьбе ноги идут по движению, а корпус доворачивается к прицелу.
            // В осях модели оружие оставалось перед бёдрами, и при стрельбе вбок приклад торчал
            // за правым плечом (Стан, 19.12). Грудь уже повёрнута TwistUpperBody, оружие идёт с ней
            Quaternion cr = chest.rotation;
            Vector3 rel = Quaternion.Inverse(cr) * (weaponSocket.position - chest.position);
            bool moving = mvc.Moving;
            bool runPose = mvc.Running && !triggerHeld && !Character.IsInAdsInput;
            if (!moving)
            {
                float k = hasStandChestRel ? 1f - Mathf.Exp(-10f * Time.deltaTime) : 1f;
                standChestRel = Vector3.Lerp(standChestRel, rel, k);
                if (ButtOutward(out float butt, out _)) standButtOut = Mathf.Lerp(standButtOut, butt, k);
                hasStandChestRel = true;
            }
            chestHold = Mathf.MoveTowards(chestHold, moving && !runPose && hasStandChestRel ? 1f : 0f, Time.deltaTime * 5f);
            if (chestHold <= 0.001f) return;
            Vector3 want = chest.position + cr * standChestRel;
            weaponSocket.position = Vector3.Lerp(weaponSocket.position, want, chestHold);
            KeepButtInsideArm();
        }

        // На ходьбе со спины приклад торчал снаружи правой руки (Стан, 19.12). Задний конец оружия
        // должен быть не правее плечевого сустава (в линии плеч, с запасом ButtInsideArm внутрь);
        // иначе сдвигаем оружие влево. Только на ходьбе (вес chestHold), стоя поза не меняется
        private const float ButtInsideArm = 0.03f;
        private float standButtOut; // насколько приклад снаружи плеча стоя: стойку не поправляем, и на ходу она та же
        private void KeepButtInsideArm()
        {
            if (chestHold <= 0.001f || !ButtOutward(out float outward, out Vector3 side)) return;
            outward -= Mathf.Max(0f, standButtOut);
            if (outward > 0f) weaponSocket.position -= side * (Mathf.Min(outward, 0.2f * Scale) * chestHold);
        }

        private bool ButtOutward(out float outward, out Vector3 side)
        {
            outward = 0f; side = Vector3.zero;
            if (gunCorners == null) return false;
            var gun = Character != null ? Character.GetGun() : null;
            var rs = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
            var ls = anim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            if (gun == null || gun.muzzle == null || rs == null || ls == null) return false;
            side = rs.position - ls.position; side.y = 0f;
            Vector3 axis = gun.muzzle.position - weaponSocket.position;
            if (side.sqrMagnitude < 1e-6f || axis.sqrMagnitude < 1e-6f) return false;
            side.Normalize(); axis.Normalize();
            float rearmost = float.MaxValue;
            foreach (var c in gunCorners)
                rearmost = Mathf.Min(rearmost, Vector3.Dot(weaponSocket.TransformPoint(c) - weaponSocket.position, axis));
            // Задних углов четыре, и они почти на одной линии: «самый задний» от кадра к кадру был то слева,
            // то справа, и оружие с руками прыгало на 3–6 см. Берём тот из них, что дальше наружу
            outward = float.MinValue;
            foreach (var c in gunCorners)
            {
                Vector3 w = weaponSocket.TransformPoint(c);
                if (Vector3.Dot(w - weaponSocket.position, axis) > rearmost + 0.05f * Scale) continue;
                outward = Mathf.Max(outward, Vector3.Dot(w - rs.position, side) + ButtInsideArm * Scale);
            }
            return true;
        }

        // Руки на оружии (после наведения: само оружие не двигаем, к нему тянутся руки).
        // Правая ладонь — в начало модели оружия: это пистолетная рукоять (так его держит утка;
        // по замерам ⌥9 у АК начало на рукояти, у Мосинки — на шейке приклада). Указательный палец
        // при этом оказывается у спуска. Левая — под цевьём: на половине пути от рукояти к дулу,
        // но не ближе 15 и не дальше 32 см от рукояти. Поправки по оружию — WeaponTweaks.
        private float handsRight, handsLeft;
        private DuckovItemAgent foreGripFor;
        private Transform foreGrip;
        private bool foreGripUse;
        private void PlaceHandsOnGun(bool rolling)
        {
            var gun = Character != null ? Character.GetGun() : null;
            var h = Character != null ? Character.CurrentHoldItemAgent : null;
            if (holdingPistol) { PlaceLeftHandOnPistol(gun, h, rolling); return; }
            bool ok = cfg.HandsOnGun && tweak.Pose != WeaponTweaks.PoseKind.Shoulder && !rolling && !noGun && gun != null && h != null && h.handAnimationType != HandheldAnimationType.bow && gun.muzzle != null && h != null
                      && h.transform.IsChildOf(weaponSocket) && gun.muzzle.IsChildOf(weaponSocket);
            bool reload = ok && gun.IsReloading();
            float step = Time.deltaTime * 6f;
            handsRight = Mathf.MoveTowards(handsRight, ok ? 1f : 0f, step);
            handsLeft = Mathf.MoveTowards(handsLeft, ok && !reload ? 1f : 0f, step);
            if (!ok) return;
            Vector3 f = gun.muzzle.forward;
            Vector3 u = Vector3.ProjectOnPlane(model.transform.up, f).normalized;
            Vector3 r = Vector3.Cross(u, f);
            Vector3 o = h.transform.position;
            float s = Scale;
            Vector3 rightT = o + (f * tweak.GripF + u * tweak.GripU + r * cfg.GripPalmSide) * s;
            float len = Vector3.Dot(gun.muzzle.position - o, f);
            float dist = tweak.ForeF != 0f ? tweak.ForeF * s : Mathf.Clamp(cfg.ForeFraction * len, 0.15f * s, cfg.ForeMax * s);
            float up = cfg.ForePalmUp * s;
            // Точка «Grip» на модели — крепление передней рукоятки на нижней стороне цевья: если она
            // на разумном месте, ладонь ставим прямо под неё (у АК, MCX и др. ладонь висела под цевьём)
            // Как было до 18.12 вечера: точка проверяется каждый кадр, но с запасом у границы (гистерезис):
            // у ППШ она ровно на 42 см, и ладонь прыгала между точкой и цевьём
            if (foreGripFor != h) { foreGripFor = h; foreGrip = null; foreGripUse = false; foreach (var t in h.GetComponentsInChildren<Transform>(true)) if (t.name == "Grip") { foreGrip = t; break; } }
            if (foreGrip != null)
            {
                float gf = Vector3.Dot(foreGrip.position - o, f);
                float far = (foreGripUse ? 0.44f : 0.40f) * s;
                foreGripUse = gf > 0.15f * s && gf < far && gf < len - 0.05f * s;
                if (foreGripUse)
                {
                    if (tweak.ForeF == 0f) dist = gf;
                    up = Vector3.Dot(foreGrip.position - o, u) - cfg.ForePalmBelow * s;
                }
            }
            Vector3 leftT = o + f * dist + u * (up + tweak.ForeU * s) - r * (cfg.ForePalmSide * s);
            // Сокет оружия висит на кисти: после IK возвращаем оружие точно туда, куда его навели
            weaponSocket.GetPositionAndRotation(out Vector3 wp, out Quaternion wr);
            HandsOnGun.Reach(anim, true, rightT, handsRight);
            HandsOnGun.Reach(anim, false, leftT, handsLeft);
            weaponSocket.SetPositionAndRotation(wp, wr);
        }

        // Пистолет наводится правой рукой (AimWeaponAtTarget поворачивает её к цели), а левая оставалась
        // в позе клипа у груди. Левую ладонь ставим на рукоять снизу-слева, обхватом поверх пальцев правой
        // (Стан, 18.12: «пистолет должен держать двумя руками»)
        private void PlaceLeftHandOnPistol(ItemAgent_Gun gun, DuckovItemAgent h, bool rolling)
        {
            bool ok = cfg.HandsOnGun && !rolling && !noGun && gun != null && h != null && gun.muzzle != null && gun.muzzle.IsChildOf(weaponSocket);
            bool reload = ok && gun.IsReloading();
            float step = Time.deltaTime * 6f;
            handsRight = 0f;
            handsLeft = Mathf.MoveTowards(handsLeft, ok && !reload ? 1f : 0f, step);
            if (!ok || handsLeft <= 0.001f) return;
            Vector3 f = gun.muzzle.forward;
            Vector3 u = Vector3.ProjectOnPlane(model.transform.up, f).normalized;
            Vector3 r = Vector3.Cross(u, f);
            float s = Scale;
            Vector3 leftT = weaponSocket.position + (f * cfg.PistolLeftF + u * cfg.PistolLeftU - r * cfg.PistolLeftSide) * s;
            weaponSocket.GetPositionAndRotation(out Vector3 wp, out Quaternion wr);
            // Локоть левой — вниз, а не вбок: иначе рука выглядела сильно согнутой (Стан, 19.12)
            HandsOnGun.Reach(anim, false, leftT, handsLeft, -model.transform.up, cfg.PistolLeftElbowDown);
            // Кисть левой — продолжение предплечья (без излома в запястье), ладонью к рукояти:
            // поворот вокруг запястья после IK (Стан, 18.12: «ладонь и кисть на одной линии»)
            var lh = anim.GetBoneTransform(HumanBodyBones.LeftHand);
            var la = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            var lm = anim.GetBoneTransform(HumanBodyBones.LeftMiddleProximal);
            var ld = anim.GetBoneTransform(HumanBodyBones.LeftMiddleDistal);
            if (lh != null && la != null && lm != null && ld != null)
            {
                Vector3 curF = lm.position - lh.position;
                Vector3 curN = Vector3.ProjectOnPlane(ld.position - lh.position, curF);
                Vector3 wantF = (lh.position - la.position).normalized;
                // Кисть шла круто вверх по предплечью, и пальцы не обхватывали рукоять: доворачиваем к горизонтали
                Vector3 flat = Vector3.ProjectOnPlane(wantF, u);
                if (flat.sqrMagnitude > 1e-6f) wantF = Vector3.RotateTowards(wantF, flat.normalized, cfg.PistolLeftWristMax * Mathf.Deg2Rad, 0f);
                // Предплечье идёт к пистолету наискось: кисть — вдоль ствола, чтобы пальцы легли перед рукоятью, а не в неё
                wantF = Vector3.RotateTowards(wantF, f, cfg.PistolLeftYaw * Mathf.Deg2Rad, 0f);
                Vector3 wantN = Vector3.ProjectOnPlane(r + u * cfg.PistolLeftPalmUp, wantF);
                if (curF.sqrMagnitude > 1e-8f && curN.sqrMagnitude > 1e-8f && wantN.sqrMagnitude > 1e-8f)
                {
                    var q = Quaternion.LookRotation(wantF, wantN) * Quaternion.Inverse(Quaternion.LookRotation(curF, curN));
                    lh.rotation = Quaternion.Slerp(lh.rotation, q * lh.rotation, handsLeft);
                    // Поворот вокруг запястья уводит ладонь на пару см: ставим её обратно на рукоять
                    HandsOnGun.Reach(anim, false, leftT, handsLeft, -model.transform.up, cfg.PistolLeftElbowDown);
                }
            }
            weaponSocket.SetPositionAndRotation(wp, wr);
            // Замер после IK левой (раньше писался до него и показывал левую в позе клипа)
        }

        // У пистолетов начало модели не на рукояти: пистолет висел впереди и выше ладони, курок
        // не под пальцем. Один раз после взятия сдвигаем модель внутри сокета так, чтобы в начале
        // сокета оказалась рукоять: у задней части (18% длины от тыла) и на 40% высоты снизу.
        // Тогда PlacePistolGrip кладёт рукоять в ладонь, а наведение крутит пистолет вокруг неё.
        private DuckovItemAgent gripCenteredFor;
        private void CenterPistolGrip(DuckovItemAgent agent)
        {
            var gun = Character != null ? Character.GetGun() : null;
            if (gun == null || gun.muzzle == null || !gun.muzzle.IsChildOf(weaponSocket) || !agent.transform.IsChildOf(weaponSocket)) return;
            gripCenteredFor = agent;
            gripShiftLocal = Vector3.zero;
            Vector3 f = weaponSocket.InverseTransformDirection(gun.muzzle.forward).normalized;
            Vector3 u = weaponSocket.InverseTransformDirection(model.transform.up);
            u = (u - f * Vector3.Dot(u, f)).normalized;
            if (u.sqrMagnitude < 0.5f) return;
            float f0 = float.MaxValue, f1 = float.MinValue, u0 = float.MaxValue, u1 = float.MinValue;
            Vector3 c = Vector3.zero;
            foreach (var p in gunCorners)
            {
                float df = Vector3.Dot(p, f), du = Vector3.Dot(p, u);
                f0 = Mathf.Min(f0, df); f1 = Mathf.Max(f1, df); u0 = Mathf.Min(u0, du); u1 = Mathf.Max(u1, du);
                c += p / 8f;
            }
            Vector3 grip = c + f * (f0 + cfg.PistolGripBack * (f1 - f0) - Vector3.Dot(c, f))
                             + u * (u0 + cfg.PistolGripUp * (u1 - u0) - Vector3.Dot(c, u));
            if (tweak.GripF != 0f || tweak.GripU != 0f)
            {
                // Рукоять задана вручную (от начала модели, м модели) — для пистолетов необычной формы
                float k = weaponSocket.lossyScale.x * agent.transform.localScale.x;
                Vector3 wf = weaponSocket.TransformDirection(f), wu = weaponSocket.TransformDirection(u);
                grip = weaponSocket.InverseTransformPoint(agent.transform.position + (wf * tweak.GripF + wu * tweak.GripU) * k);
            }
            // У ПП с прикладом (MP7 и т.п.) начало модели уже на рукояти, а «рукоять по габаритам»
            // уезжает к прикладу — сдвиг выходит 20+ см и оружие торчит вперёд. Такие не двигаем
            if (grip.magnitude > 0.15f)
            {
                return;
            }
            var parent = agent.transform.parent;
            gripShiftLocal = parent.InverseTransformVector(weaponSocket.TransformVector(-grip));
            gripBaseLocal = agent.transform.localPosition;
            agent.transform.localPosition = gripBaseLocal + gripShiftLocal;
            gripWrittenLocal = agent.transform.localPosition;
            for (int i = 0; i < gunCorners.Length; i++) gunCorners[i] -= grip;
        }

        // Игра на выстреле сама пишет localPosition оружия (визуальная отдача: назад на N см, потом к нулю)
        // и этим стирала сдвиг рукояти: до выстрела пистолет держался за рукоять, после — нет.
        // Каждый кадр берём то, что поставила игра, и добавляем сдвиг заново
        private Vector3 gripShiftLocal, gripBaseLocal, gripWrittenLocal;
        private void KeepPistolGripShift(DuckovItemAgent agent)
        {
            if (agent == null || gripCenteredFor != agent || gripShiftLocal == Vector3.zero) return;
            var t = agent.transform;
            if ((t.localPosition - gripWrittenLocal).sqrMagnitude > 1e-10f) gripBaseLocal = t.localPosition;
            t.localPosition = gripBaseLocal + gripShiftLocal;
            gripWrittenLocal = t.localPosition;
        }

        // Рукоять пистолета — в правой ладони (поворот остаётся от утки, ствол потом наводит AimWeaponAtTarget)
        private float pistolHeldSince;
        private void PlacePistolGrip()
        {
            var hand = anim.GetBoneTransform(HumanBodyBones.RightHand);
            var middle = anim.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
            if (hand == null || middle == null) return;
            // Рукоять — внутри кулака, а не у костяшек: ближе к запястью и в сторону ладони
            // (на 0.55 к пальцам рукоять оказывалась перед костяшками, Стан 18.12)
            Vector3 dir = middle.position - hand.position;
            float d = dir.magnitude;
            Vector3 n = Vector3.zero;
            // Сторона ладони — куда загнуты пальцы (кончик среднего пальца в сжатом кулаке)
            var tip = anim.GetBoneTransform(HumanBodyBones.RightMiddleDistal);
            if (tip != null && d > 1e-4f)
                n = Vector3.ProjectOnPlane(tip.position - hand.position, dir).normalized;
            weaponSocket.position = hand.position + dir * cfg.PistolPalmAlong + n * (d * cfg.PistolPalmIn);
        }


        private void ReequipHeldItem()
        {
            if (Character == null) return;
            var holding = Character.CurrentHoldItemAgent;
            if (holding == null || holding.Item == null) return;
            var item = holding.Item;
            Character.ChangeHoldItem(null);
            Character.ChangeHoldItem(item);
        }

        private float bornAt;
        private int partsSeen = -1;

        /// <summary>
        /// Шлем, рюкзак и лицо утки игра надевает уже после появления персонажа, и до следующей проверки
        /// (раз в секунду) они висели на солдате. Вызывается перед отрисовкой: первую секунду прячем
        /// каждый кадр, потом только если на утке что-то прибавилось.
        /// </summary>
        internal void HideNewDuckParts()
        {
            if (detached || model == null || instance == null) return;
            int parts = Parts(model.ArmorSocket) + Parts(model.HelmatSocket) + Parts(model.FaceMaskSocket) +
                        Parts(model.BackpackSocket) + Parts(model.MeleeWeaponSocket);
            if (parts == partsSeen && Time.unscaledTime - bornAt > 1f) return;
            partsSeen = parts;
            HideDuck();
        }

        private static int Parts(Transform t) => t != null ? t.childCount : 0;

        private void HideDuck()
        {
            if (model == null || instance == null) return;
            var instT = instance.transform;
            foreach (var r in model.GetComponentsInChildren<Renderer>(true))
            {
                if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
                if (!r.enabled) continue;
                var t = r.transform;
                if (t.IsChildOf(instT)) continue;
                if (IsInHandSocket(t)) continue;
                r.enabled = false;
                hiddenRenderers.Add(r);
            }
        }

        private bool IsInHandSocket(Transform t)
        {
            foreach (var s in handSockets)
                if (s != null && t.IsChildOf(s)) return true;
            return false;
        }

        // ---------- аниматор ----------

        private void SetFloat(string name, float v)
        {
            int h = Animator.StringToHash(name);
            if (animParams.Contains(h)) anim.SetFloat(h, v);
        }

        private void SetBool(string name, bool v)
        {
            int h = Animator.StringToHash(name);
            if (animParams.Contains(h)) anim.SetBool(h, v);
        }

        private void SetInt(string name, int v)
        {
            int h = Animator.StringToHash(name);
            if (animParams.Contains(h)) anim.SetInteger(h, v);
        }

        private void PlayState(string state)
        {
            if (anim == null) return;
            int h = Animator.StringToHash(state);
            if (anim.HasState(0, h)) anim.CrossFadeInFixedTime(h, 0.08f, 0);
        }

        // ---------- шейдеры и утилиты ----------

        /// <summary>Один раз на префаб: общие материалы переводятся на игровой шейдер.</summary>
        internal static int PrepareShaders(GameObject prefab)
        {
            if (sodaShader == null) sodaShader = Shader.Find(TargetShaderName);
            if (sodaShader == null)
            {
                Debug.LogError(Tag + "шейдер не найден: " + TargetShaderName);
                return 0;
            }
            int count = 0;
            foreach (var r in prefab.GetComponentsInChildren<Renderer>(true))
            {
                foreach (var m in r.sharedMaterials)
                {
                    if (m == null || m.shader == sodaShader) continue;
                    count++;
                    if (m == null) continue;
                    Texture tex = m.HasProperty("_BaseMap") ? m.GetTexture("_BaseMap") : null;
                    if (tex == null && m.HasProperty("_MainTex")) tex = m.GetTexture("_MainTex");
                    m.shader = sodaShader;
                    if (tex != null) m.SetTexture("_MainTex", tex);
                    m.SetFloat("_AlphaCutoff", 0.75f);
                    m.SetFloat("_Metallic", 0f);
                    m.SetFloat("_Smoothness", 0f);
                    m.SetColor("_EmissionColor", Color.black);
                }
            }
            return count;
        }

        internal static Transform FindDeep(Transform root, string name)
        {
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                var r = FindDeep(root.GetChild(i), name);
                if (r != null) return r;
            }
            return null;
        }

        private static void SetLayerRecursive(Transform t, int layer)
        {
            t.gameObject.layer = layer;
            for (int i = 0; i < t.childCount; i++) SetLayerRecursive(t.GetChild(i), layer);
        }
    }
}
