using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;

namespace DuckovHumanSoldiers
{
    /// <summary>
    /// Заставки загрузки игры — это 3D-сцены LoadingScreen_* (Getout, Move, Evacuate…): камера сбоку,
    /// утка DuckV2_2 с аниматором бежит на месте, сзади пролетают коробки-дома. При загрузке такой
    /// сцены прячем бегущих уток и ставим на их место солдата с клипом бега без оружия.
    /// Если утка нарисована силуэтом (Unlit-материал, чёрный или голубой), солдат получает тот же материал.
    /// Заставка смерти (LoadingScreen 1): две утки несут лежащую утку (DuckV2_2 Lay). Там солдаты несут
    /// носилки, на носилках на спине лежит солдат (стойка без оружия, руки вдоль тела).
    /// </summary>
    internal static class LoadingScreenSkin
    {
        private const string Tag = "[DuckovHumanSoldiers] ";
        private const string RunClip = "running unarmed";
        private const string LieClip = "stand unarmed";
        // «Извлечение»: чистый профиль от камеры там смотрится наискосок (бег в клипе с разворотом корпуса,
        // солдат сбоку от оси камеры). Доворот подобран по снимкам, Стан одобрил вариант «прямо к бункеру» (23.12)
        private const float EvacuateYaw = -30f;
        private const float EvacuateLift = 0.07f; // м: ступни касаются линии земли, Стан одобрил 23.12
        private const float GetoutDepth = 22.5f; // от камеры до бегущего на заставке «Вперёд!», м

        public static bool IsLoadingScene(Scene scene) =>
            scene.IsValid() && scene.name.StartsWith("LoadingScreen", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// LoadingScreen_Duckry: вместо сцены перед камерой щит с рисунком, где утка с автоматом выходит из моря.
        /// Рисунок убран (Стан, 24.12), остаётся чёрный экран загрузки, как на LoadingScreen_Black.
        /// </summary>
        public static void HideDuckPicture(Scene scene)
        {
            if (!IsLoadingScene(scene)) return;
            foreach (var root in scene.GetRootGameObjects())
                foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
                {
                    var m = r.sharedMaterial;
                    if (m == null || !m.name.StartsWith("LoadingScreen_Island", StringComparison.Ordinal)) continue;
                    r.enabled = false;
                    Debug.Log(Tag + "заставка " + scene.name + ": рисунок с уткой убран");
                }
        }

        public static void Apply(Scene scene, GameObject prefab, Config cfg)
        {
            if (prefab == null || !IsLoadingScene(scene)) return;
            var runners = new List<Animator>();
            var lying = new List<Animator>();
            foreach (var root in scene.GetRootGameObjects())
                foreach (var a in root.GetComponentsInChildren<Animator>(true))
                {
                    if (!a.name.StartsWith("DuckV2", StringComparison.Ordinal)) continue;
                    if (a.name.IndexOf("Lay", StringComparison.OrdinalIgnoreCase) >= 0) lying.Add(a);
                    else if (IsRunningDuck(a)) runners.Add(a);
                }

            var soldiers = new List<Animator>();
            foreach (var a in runners)
            {
                try
                {
                    var s = Swap(a, prefab, cfg, out _);
                    if (s != null)
                    {
                        PlayClip(s, FindClip(s, RunClip, longest: true), paused: false, fists: true);
                        FaceProfile(s, a, scene);
                        soldiers.Add(s);
                    }
                }
                catch (Exception e)
                {
                    Debug.LogWarning(Tag + "заставка " + scene.name + ": не удалось заменить " + a.name + ": " + e.Message);
                }
            }

            int carried = 0;
            foreach (var lay in lying)
            {
                try
                {
                    var carriers = NearestPair(lay.transform.position, soldiers);
                    if (carriers == null) continue;
                    var body = Swap(lay, prefab, cfg, out var mat);
                    if (body == null) continue;
                    PlayClip(body, FindClip(body, LieClip, longest: false) ?? FindClip(body, "idle", longest: false), paused: true);
                    var st = new GameObject("SoldierStretcher").AddComponent<Stretcher>();
                    SceneManager.MoveGameObjectToScene(st.gameObject, scene);
                    st.Init(carriers[0], carriers[1], body, mat, cfg.Scale, lay.gameObject.layer);
                    carried++;
                }
                catch (Exception e)
                {
                    Debug.LogWarning(Tag + "заставка " + scene.name + ": носилки для " + lay.name + ": " + e.Message);
                }
            }
            Debug.Log(Tag + "заставка " + scene.name + ": бегущих солдат " + soldiers.Count + ", на носилках " + carried);
        }

        /// <summary>Утка бежит/идёт, а не лежит и не сидит: в её контроллере есть клип Walk или Run.</summary>
        private static bool IsRunningDuck(Animator a)
        {
            var ctrl = a.runtimeAnimatorController;
            if (ctrl == null) return false;
            foreach (var c in ctrl.animationClips)
                if (c != null && (c.name.IndexOf("Walk", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                  c.name.IndexOf("Run", StringComparison.OrdinalIgnoreCase) >= 0))
                    return true;
            return false;
        }

        private static Animator[] NearestPair(Vector3 p, List<Animator> soldiers)
        {
            if (soldiers.Count < 2) return null;
            var sorted = new List<Animator>(soldiers);
            sorted.Sort((x, y) => (x.transform.position - p).sqrMagnitude.CompareTo((y.transform.position - p).sqrMagnitude));
            return new[] { sorted[0], sorted[1] };
        }

        /// <summary>Прячет утку, ставит на её место солдата. Возвращает аниматор солдата.</summary>
        private static Animator Swap(Animator duck, GameObject prefab, Config cfg, out Material duckMat)
        {
            var duckGo = duck.gameObject;
            duckMat = null;
            var model = duck.GetComponentInChildren<CharacterModel>(true);
            if (model == null) model = duck.GetComponentInParent<CharacterModel>();
            var parent = model != null ? model.transform : duckGo.transform;
            if (parent.Find("SoldierLoadingScreen") != null) return null;

            // Материал утки: Unlit — значит силуэт, солдат будет того же цвета
            Material silhouette = null;
            foreach (var smr in duckGo.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                duckMat = smr.sharedMaterial;
                if (duckMat != null && duckMat.shader != null && duckMat.shader.name.IndexOf("Unlit", StringComparison.OrdinalIgnoreCase) >= 0)
                    silhouette = duckMat;
                break;
            }

            // Прячем утку и всё, что на ней (шапка, рюкзак, глаза). forceRenderingOff не трогает Timeline
            foreach (var r in duckGo.GetComponentsInChildren<Renderer>(true))
                r.forceRenderingOff = true;

            var inst = UnityEngine.Object.Instantiate(prefab, parent, false);
            inst.name = "SoldierLoadingScreen";
            var t = inst.transform;
            t.localPosition = new Vector3(0f, cfg.OffsetY, cfg.OffsetZ);
            t.localRotation = Quaternion.Euler(0f, cfg.Yaw, 0f);
            t.localScale = Vector3.one * cfg.Scale;
            SetLayer(t, duckGo.layer);

            foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
            {
                r.forceRenderingOff = false;
                if (silhouette != null)
                {
                    var mats = new Material[r.sharedMaterials.Length];
                    for (int i = 0; i < mats.Length; i++) mats[i] = silhouette;
                    r.sharedMaterials = mats;
                }
            }

            var anim = inst.GetComponentInChildren<Animator>();
            if (anim == null) return null;
            anim.applyRootMotion = false;
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            return anim;
        }

        internal static AnimationClip FindClip(Animator anim, string prefix, bool longest)
        {
            AnimationClip clip = null;
            if (anim.runtimeAnimatorController == null) return null;
            foreach (var c in anim.runtimeAnimatorController.animationClips)
                // longest: "running unarmed fixed …" (левая нога выправлена) лучше исходного "running unarmed"
                if (c != null && c.name.StartsWith(prefix, StringComparison.Ordinal) &&
                    (clip == null || (longest && c.name.Length > clip.name.Length))) clip = c;
            return clip;
        }

        internal static void PlayClip(Animator anim, AnimationClip clip, bool paused, bool fists = false)
        {
            if (clip == null)
            {
                Debug.LogWarning(Tag + "заставка: у солдата нет нужного клипа");
                return;
            }
            var lc = anim.gameObject.AddComponent<LoadingClip>();
            lc.Fists = fists;
            lc.Play(anim, clip, paused);
        }

        /// <summary>
        /// Бегущий солдат строго в профиль к камере заставки. На «Извлечении» утка повёрнута к камере
        /// вполоборота, и солдат бежал наискосок (Стан, 23.12). Направление бега сохраняется (влево/вправо).
        /// </summary>
        private static void FaceProfile(Animator soldier, Animator duck, Scene scene)
        {
            Camera cam = null;
            int bit = 1 << duck.gameObject.layer;
            foreach (var root in scene.GetRootGameObjects())
                foreach (var c in root.GetComponentsInChildren<Camera>(true))
                    if ((c.cullingMask & bit) != 0 && (cam == null || c.depth > cam.depth)) cam = c;
            if (cam == null) return;
            var t = soldier.transform;
            while (t.name != "SoldierLoadingScreen" && t.parent != null) t = t.parent;
            var p = t.gameObject.AddComponent<ProfileFacing>();
            bool evac = scene.name.IndexOf("Evacuate", StringComparison.OrdinalIgnoreCase) >= 0;
            p.Init(cam, t, evac ? EvacuateYaw : 0f);
            // «Извлечение»: утка бежит в глубине сцены (на 7 м дальше, чем на «Вперёд!»), солдат выходил мелким.
            // Стан (23.12): на базу должен бежать тот же солдат, что на вылазку, — подгоняем размер на экране
            if (evac)
            {
                Vector3 v = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized;
                float depth = Vector3.Dot(t.position - cam.transform.position, v);
                float lift = EvacuateLift; // ступни уходили под линию земли (Стан, 23.12)
                t.position += Vector3.up * lift;
                if (depth > GetoutDepth)
                {
                    t.localScale *= depth / GetoutDepth;
                    Debug.Log(Tag + "заставка " + scene.name + ": солдат увеличен в " + (depth / GetoutDepth).ToString("0.00") + " раза, как на «Вперёд!»");
                }
            }
        }

        [DefaultExecutionOrder(-200)]
        internal sealed class ProfileFacing : MonoBehaviour
        {
            private Camera cam;
            private Transform t;
            private bool logged;
            private float extraYaw;
            private Vector3 baseSide;

            public void Init(Camera c, Transform target, float extra) { cam = c; t = target; extraYaw = extra; Face(); }

            private void LateUpdate() => Face();

            private void Face()
            {
                if (cam == null || t == null) return;
                if (baseSide != Vector3.zero)
                {
                    t.rotation = Quaternion.LookRotation(baseSide, Vector3.up) * Quaternion.Euler(0f, extraYaw, 0f);
                    return;
                }
                Vector3 v = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up);
                Vector3 f = Vector3.ProjectOnPlane(t.forward, Vector3.up);
                if (v.sqrMagnitude < 1e-6f || f.sqrMagnitude < 1e-6f) return;
                v.Normalize();
                Vector3 side = f - Vector3.Dot(f, v) * v; // убираем составляющую «к камере / от камеры»
                if (side.sqrMagnitude < 1e-4f) return;
                if (!logged)
                {
                    logged = true;
                    Debug.Log(Tag + "заставка: солдат развёрнут в профиль на " + Vector3.Angle(f, side).ToString("0") + "°");
                }
                baseSide = side.normalized; // один раз: дальше t.forward уже с доворотом
                t.rotation = Quaternion.LookRotation(baseSide, Vector3.up) * Quaternion.Euler(0f, extraYaw, 0f);
            }
        }

        private static void SetLayer(Transform t, int layer)
        {
            t.gameObject.layer = layer;
            for (int i = 0; i < t.childCount; i++) SetLayer(t.GetChild(i), layer);
        }

        /// <summary>
        /// Крутит один клип через Playables (или стоит на последнем кадре), граф уничтожается вместе с заставкой.
        /// Подгонка стоп (foot IK) выключена: на нашем скелете она задирает колени и тянет ступни носком вниз.
        /// </summary>
        [DefaultExecutionOrder(-100)] // кулаки до IK носилок
        internal sealed class LoadingClip : MonoBehaviour
        {
            private PlayableGraph graph;
            public bool Fists;
            private Animator anim;
            private HumanPoseHandler pose;
            private HumanPose hp;
            private int[] fingers;

            // Кисти сжаты в кулак поверх клипа бега: в нём пальцы полуоткрыты и болтаются (Стан, 23.12).
            // Своя копия, игровой код хвата оружия не трогаем
            private void LateUpdate()
            {
                if (!Fists || anim == null || anim.avatar == null || !anim.avatar.isHuman) return;
                if (pose == null)
                {
                    pose = new HumanPoseHandler(anim.avatar, anim.transform);
                    var idx = new List<int>();
                    for (int i = 0; i < HumanTrait.MuscleCount; i++)
                    {
                        string m = HumanTrait.MuscleName[i];
                        if (m.EndsWith("Stretched") && (m.StartsWith("Left ") || m.StartsWith("Right ")) &&
                            (m.Contains("Thumb") || m.Contains("Index") || m.Contains("Middle") || m.Contains("Ring") || m.Contains("Little")))
                            idx.Add(i);
                    }
                    fingers = idx.ToArray();
                }
                pose.GetHumanPose(ref hp);
                foreach (int i in fingers)
                    hp.muscles[i] = HumanTrait.MuscleName[i].Contains("Thumb") ? -0.4f : -1f;
                pose.SetHumanPose(ref hp);
            }

            public void Play(Animator anim, AnimationClip clip, bool paused)
            {
                this.anim = anim;
                graph = PlayableGraph.Create("SoldierLoadingClip");
                graph.SetTimeUpdateMode(DirectorUpdateMode.UnscaledGameTime);
                var output = AnimationPlayableOutput.Create(graph, "Clip", anim);
                var cp = AnimationClipPlayable.Create(graph, clip);
                cp.SetApplyFootIK(false);
                if (paused)
                {
                    cp.SetTime(clip.length);
                    cp.Pause();
                }
                output.SetSourcePlayable(cp);
                graph.Play();
            }

            private void OnDestroy()
            {
                pose?.Dispose();
                if (graph.IsValid()) graph.Destroy();
            }
        }

        /// <summary>
        /// Носилки между двумя бегущими солдатами: две жерди и полотно, руки носильщиков тянутся к ручкам
        /// (IK на две кости поверх бега), на полотне лежит солдат. Всё пересчитывается каждый кадр
        /// после анимации, потому что Timeline двигает уток.
        /// </summary>
        internal sealed class Stretcher : MonoBehaviour
        {
            private Animator a, b, body;
            private float s;
            private Transform poleL, poleR, cloth;

            public void Init(Animator c1, Animator c2, Animator lyingBody, Material mat, float scale, int layer)
            {
                a = c1; b = c2; body = lyingBody; s = scale;
                if (mat == null)
                {
                    var r = c1.GetComponentInChildren<Renderer>();
                    mat = r != null ? r.sharedMaterial : null;
                }
                poleL = Part(PrimitiveType.Cylinder, mat, layer);
                poleR = Part(PrimitiveType.Cylinder, mat, layer);
                cloth = Part(PrimitiveType.Cube, mat, layer);
            }

            private Transform Part(PrimitiveType type, Material mat, int layer)
            {
                var go = GameObject.CreatePrimitive(type);
                var col = go.GetComponent<Collider>();
                if (col != null) Destroy(col);
                if (mat != null) go.GetComponent<Renderer>().sharedMaterial = mat;
                go.layer = layer;
                go.transform.SetParent(transform, false);
                return go.transform;
            }

            internal void LateUpdate()
            {
                if (a == null || b == null || body == null) return;
                bool visible = a.isActiveAndEnabled && b.isActiveAndEnabled && body.isActiveAndEnabled;
                poleL.gameObject.SetActive(visible); poleR.gameObject.SetActive(visible); cloth.gameObject.SetActive(visible);
                if (!visible) return;

                // Направление бега: вперёд солдата; кто впереди — тот передний носильщик
                Vector3 fwd = Vector3.ProjectOnPlane(a.transform.forward, Vector3.up).normalized;
                Animator back = a, front = b;
                if (Vector3.Dot(b.transform.position - a.transform.position, fwd) < 0) { back = b; front = a; }
                Vector3 side = Vector3.Cross(Vector3.up, fwd).normalized; // вправо

                // Концы носилок у каждого носильщика: на высоте чуть ниже его таза в этом кадре
                // (носилки качаются вместе с бегом). Задний держит ручки перед собой, передний — у бёдер.
                float half = 0.24f * s; // половина ширины носилок
                Vector3 rearEnd = Reachable(back, EndAt(back, fwd * (0.24f * s)), side, half);
                Vector3 frontEnd = Reachable(front, EndAt(front, -fwd * (0.04f * s)), side, half);
                Vector3 mid = (rearEnd + frontEnd) * 0.5f;
                Vector3 along = frontEnd - rearEnd;
                float len = along.magnitude;

                // Ручки торчат за кисти на 6 см, чтобы кисть держала жердь, а не её торец
                Vector3 ext = (len > 1e-3f ? along / len : fwd) * (0.06f * s);
                PlacePole(poleL, rearEnd - ext - side * half, frontEnd + ext - side * half);
                PlacePole(poleR, rearEnd - ext + side * half, frontEnd + ext + side * half);
                // Полотно между жердями, без концов-ручек
                cloth.position = mid + Vector3.up * (0.01f * s);
                cloth.rotation = Quaternion.LookRotation(len > 1e-3f ? along : fwd, Vector3.up);
                cloth.localScale = new Vector3(half * 2f, 0.02f * s, Mathf.Max(0.1f, len - 0.5f * s));

                // Кисти носильщиков на ручках: запястье над жердью, пальцы вниз, обхватывают её
                ReachArms(back, rearEnd, side, half, fwd);
                ReachArms(front, frontEnd, side, half, -fwd);

                // Лежащий солдат вдоль носилок: голова вперёд, таз над серединой полотна
                PlaceBody(mid + Vector3.up * (0.02f * s), fwd);
            }

            private static Vector3 Flat(Vector3 p, float y) => new Vector3(p.x, y, p.z);

            private void PlacePole(Transform pole, Vector3 p0, Vector3 p1)
            {
                Vector3 d = p1 - p0;
                pole.position = (p0 + p1) * 0.5f;
                pole.rotation = Quaternion.FromToRotation(Vector3.up, d.sqrMagnitude > 1e-6f ? d : Vector3.forward);
                float r = 0.025f * s;
                pole.localScale = new Vector3(r * 2f, d.magnitude * 0.5f, r * 2f); // цилиндр Unity высотой 2
            }

            private void PlaceBody(Vector3 clothTop, Vector3 fwd)
            {
                var t = body.transform;
                var hips = body.GetBoneTransform(HumanBodyBones.Hips);
                if (hips == null) return;
                // На спине: лицо вверх, голова вперёд по ходу
                t.rotation = Quaternion.LookRotation(Vector3.up, fwd);
                // Таз над серединой полотна, на толщину тела выше
                t.position += clothTop + Vector3.up * (0.08f * s) - hips.position;
            }

            private float HandY(Animator c)
            {
                var hips = c.GetBoneTransform(HumanBodyBones.Hips);
                return hips != null ? hips.position.y - (hips.position.y - c.transform.position.y) * 0.08f : c.transform.position.y + 0.85f * s;
            }

            private Vector3 EndAt(Animator c, Vector3 offset) => Flat(c.transform.position, HandY(c)) + offset;

            /// <summary>Конец носилок там, куда носильщик дотягивается обеими руками (иначе кисти не на ручках).</summary>
            private Vector3 Reachable(Animator c, Vector3 end, Vector3 side, float half)
            {
                Vector3 r = Clamp(c, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, end + side * half + Grip) - side * half - Grip;
                Vector3 l = Clamp(c, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, end - side * half + Grip) + side * half - Grip;
                return (r + l) * 0.5f;
            }

            private Vector3 Grip => Vector3.up * (0.035f * s);

            private static Vector3 Clamp(Animator c, HumanBodyBones up, HumanBodyBones low, HumanBodyBones hand, Vector3 target)
            {
                var ta = c.GetBoneTransform(up); var tb = c.GetBoneTransform(low); var tc = c.GetBoneTransform(hand);
                if (ta == null || tb == null || tc == null) return target;
                float reach = ((tb.position - ta.position).magnitude + (tc.position - tb.position).magnitude) * 0.96f;
                Vector3 d = target - ta.position;
                return d.magnitude > reach ? ta.position + d.normalized * reach : target;
            }

            private void ReachArms(Animator c, Vector3 end, Vector3 side, float half, Vector3 outward)
            {
                Arm(c, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
                    end + side * half + Grip, side, outward);
                Arm(c, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
                    end - side * half + Grip, -side, outward);
            }

            /// <summary>IK на две кости: плечо и локоть доворачиваются так, чтобы кисть легла на ручку.</summary>
            private static void Arm(Animator c, HumanBodyBones up, HumanBodyBones low, HumanBodyBones hand,
                                    Vector3 target, Vector3 sideOut, Vector3 outward)
            {
                var ta = c.GetBoneTransform(up); var tb = c.GetBoneTransform(low); var tc = c.GetBoneTransform(hand);
                if (ta == null || tb == null || tc == null) return;
                Vector3 pa = ta.position;
                float la = (tb.position - pa).magnitude, lb = (tc.position - tb.position).magnitude;
                Vector3 toT = target - pa;
                float d = Mathf.Clamp(toT.magnitude, 0.01f, (la + lb) * 0.999f);
                Vector3 dir = toT.normalized;
                // Локоть в сторону и назад от ручки
                Vector3 hint = sideOut * 0.6f - outward * 0.8f - Vector3.up * 0.2f;
                Vector3 bend = Vector3.ProjectOnPlane(hint, dir);
                if (bend.sqrMagnitude < 1e-6f) bend = Vector3.ProjectOnPlane(sideOut, dir);
                bend.Normalize();
                float cosA = Mathf.Clamp((la * la + d * d - lb * lb) / (2f * la * d), -1f, 1f);
                float sinA = Mathf.Sqrt(1f - cosA * cosA);
                Vector3 elbow = pa + dir * (la * cosA) + bend * (la * sinA);
                ta.rotation = Quaternion.FromToRotation(tb.position - pa, elbow - pa) * ta.rotation;
                tb.rotation = Quaternion.FromToRotation(tc.position - tb.position, target - tb.position) * tb.rotation;
                // Кисть пальцами вниз, к жерди
                var finger = c.GetBoneTransform(hand == HumanBodyBones.RightHand ? HumanBodyBones.RightMiddleProximal : HumanBodyBones.LeftMiddleProximal);
                if (finger != null)
                    tc.rotation = Quaternion.FromToRotation(finger.position - tc.position, Vector3.down * 0.9f + outward * 0.1f) * tc.rotation;
            }
        }
    }
}
