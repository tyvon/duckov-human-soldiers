using System.Collections.Generic;
using UnityEngine;

namespace DuckovHumanSoldiers
{
    /// <summary>
    /// Расходники и гранаты в правой руке солдата (Стан, 24.12). Своей модели у них нет: игра показывает иконку предмета
    /// на общем агенте Agent_Handheld, картинка всегда повёрнута к камере (шейдер BillBoard). Были 40–85 см, висели рядом
    /// с кистью. Теперь длина — настоящей вещи × 1,25 (рост солдата), а предмет в кулаке, в пальцах или на ладони.
    /// </summary>
    internal static class IconGrip
    {
        public enum Hold { Fist, Fingers, Palm }

        public struct Fit
        {
            public float Size;  // длина в мире, м
            public Hold Hold;
            public float At;    // где держат по длине, 0 — низ рисунка, 1 — верх; на ладони — насколько предмет утоплен в неё
            public float Wrap;  // насколько плотно пальцы вокруг предмета: 1 — по краю рисунка, меньше — глубже в ладони
        }

        private const float Vest = 0.2f; // от кости груди до передней стенки бронежилета, м (× рост)
        private const float Body = 1.25f; // солдат выше настоящего человека
        private const float Big = 2f; // Стан, 24.12: настоящий размер мелкий, вдвое больше. Но не больше, чем было в игре

        // Имя предмета: длина настоящей вещи в см (вдоль длинной оси рисунка), хват (f — кулак, c — пальцы, p — ладонь), место хвата
        private const string Table =
            // медицина
            "Bandage 8 p .14;FirstAidKit_L 26 p .08;FirstAidKit_M 21 p .01;FirstAidKit_S 17 p .04;Aspirin 4 p .01;Splint 15 p .01;SplintAdvanced 14 p .01;SurgicalKit 17 p .01;SurgicalKitL 21 p .01;FrostbiteOintment 14 f .45;" +
            // напитки
            "Cola 13 p .01;Vodka 28 p .01;CocoMilk 13 p .01;Soda 13 p .01;Waterbottle 20 p .01;Whisky 26 p .01;Water 22 p .01;MoonShine 26 p .01;" +
            // еда
            "BeanCan 11.5 p .01;Biscuit 8 p .01;TunaCan_1 8.5 p .01;TunaCan_2 9 p .01;Chocalate 15 p .01;EnergyStick 13 p .01;Honey 12 p .01;Ketchup 22 p .01;Egg 7 p .14;Yogurt 9 p .01;Pumpkin 24 p .09;Cake 10 p .05;Dumpling 7 p .14;" +
            "mushroom 10 p .01;ProteinPowder 18 p .01;Orange 9 p .14;CandyCan 13 p .01;Candy 11 f .2;Helmat_PumpkinLight 24 p .09;DarkCarrot 17 p .01;" +
            // овощи и фрукты; у Aritichoke, Cauliflower, Grape, Leek, Mango, Pear, Starfruit в игре рисунок картошки
            "Carrot 17 p .01;Potato 9 p .14;Apple 8.5 p .14;Aritichoke 10 p .11;Aubergine 20 p .01;Banana 19 p .01;Cauliflower 10 p .11;Cherry 6 p .08;Chilli 12 p .01;Coconut 13 p .12;Corn 19 p .01;Cucumber 17 p .01;Garlic 6.5 p .14;" +
            "Grape 10 p .11;Leek 10 p .11;Lemon 9 p .14;Mango 10 p .11;Onion 8 p .14;Pear 10 p .11;Pineapple 27 p .01;Starfruit 10 p .11;Strawberry 5 p .14;Tomato 7.5 p .14;Watermelon 28 p .09;Cabbage 18 p .09;Hazelnut 3.5 p .14;Meat 17 p .01;Pea 9 p .03;Sunflower 28 f .2;Wheat 20 f .2;" +
            // прочее
            "RedBag 16 p .01;PaperBox 28 p .08;Shit 11 p .01;KnifeBox 27 p .07;RedEye 6 p .14;BlueEye 6 p .14;BoomCar 26 p .08;IslandShop 24 p .01;" +
            // гранаты
            "Dynamite 16.8 p .01;DynamiteMultiple 22 p .01;FlashGrenade 11.6 p .01;Grenade 11 p .14;Trap 24 p .01;SmokeGrenade 11.6 p .01;ToxGrenade 11.6 p .01;FireGrenade 11.6 p .01;ElecGrenade 11.6 p .01;IceGrenade 11.6 p .01;" +
            "Shit_Fly 11 p .01;Shit_FlyBoss 11 p .01;Grenade_SpaceBoss 11 p .01;Grenade_SpaceBoss_2 11 p .01;ShitBall 8 p .14;SnowBall 8 p .14;SnowBallWithStone 8 p .14;" +
            "Injection 14 f .45;Other 12 p .01";

        // Крупное вдвое закрывало лицо или врезалось в грудь: предел длины в мире, см
        private const string Max = "FirstAidKit_L 42;FirstAidKit_M 36;FirstAidKit_S 32;Splint 32;SplintAdvanced 30;SurgicalKit 34;SurgicalKitL 40;Vodka 50;Whisky 46;Water 44;MoonShine 46;Ketchup 44;Waterbottle 38;" +
            "Pumpkin 40;Helmat_PumpkinLight 40;ProteinPowder 36;Aubergine 40;Corn 38;Coconut 28;Pineapple 46;Watermelon 44;Cabbage 36;Meat 34;Sunflower 56;RedBag 34;PaperBox 40;KnifeBox 44;BoomCar 42;IslandShop 40;Trap 42;DynamiteMultiple 36";

        // Наклон рисунка вправо от вертикали, градусы, там где длинная ось рисунка — не ось самого предмета. Остальное меряет IconShape
        private const string Lean = "Grenade 25;Trap -16;SmokeGrenade 20;ToxGrenade 27;FireGrenade 27;ElecGrenade 27;IceGrenade 27;Bandage -12;FirstAidKit_L -18;FirstAidKit_M 0;FirstAidKit_S -8;Aspirin -20;SurgicalKit -38;SurgicalKitL -38;Biscuit -21;TunaCan_1 -22;TunaCan_2 -17;Dumpling 0;mushroom 27;Orange 0;CandyCan 6;Helmat_PumpkinLight 0;Carrot 20;Apple -17;Cherry 0;Garlic -12;Lemon 45;Onion -8;Strawberry 35;Meat 12;RedBag 8;KnifeBox 4;BoomCar -8;Cake 0;Pumpkin -5;MoonShine -29;Splint -27";
        private static Dictionary<string, float> leans;

        // Середина корпуса по ширине рисунка, где её сбивает рычаг, скоба или цепь. У остальных — ровно середина рисунка (Стан, 24.12: центр над центром ладони)
        private const string Mid = "Grenade .38;Trap .46;SmokeGrenade .56;ToxGrenade .41;FireGrenade .41;ElecGrenade .41;IceGrenade .41;SurgicalKit .54";
        private static Dictionary<string, float> mids;
        /// <summary>Середина ладони: доля пути от запястья к основаниям пальцев</summary>
        public static float Seat = 0.57f;

        public static float MidOf(string prefab)
        {
            if (mids == null)
            {
                mids = new Dictionary<string, float>();
                foreach (var row in Mid.Split(';')) { var p = row.Split(' '); mids[p[0].ToLowerInvariant()] = float.Parse("0" + p[1], System.Globalization.CultureInfo.InvariantCulture); }
            }
            return mids.TryGetValue(prefab.ToLowerInvariant(), out var m) ? m : 0.5f;
        }
        private static readonly Dictionary<Sprite, Sprite> upright = new Dictionary<Sprite, Sprite>();

        public static float LeanOf(string prefab, IconShape shape)
        {
            if (leans == null) ReadLeans(Lean);
            return leans.TryGetValue(prefab.ToLowerInvariant(), out var a) ? a : Mathf.Atan2(shape.Axis.x, shape.Axis.y) * Mathf.Rad2Deg;
        }

        private static void ReadLeans(string rows)
        {
            if (leans == null) leans = new Dictionary<string, float>();
            foreach (var row in rows.Split(';'))
            {
                var p = row.Trim().Split(' ');
                if (p.Length == 2) leans[p[0].ToLowerInvariant()] = float.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture);
            }
            upright.Clear();
        }

        private static Dictionary<string, Fit> fits;

        public static Fit For(string prefab)
        {
            if (fits == null)
            {
                fits = new Dictionary<string, Fit>();
                Read(Table);
                foreach (var row in Max.Split(';'))
                {
                    var p = row.Split(' '); var k = p[0].ToLowerInvariant();
                    var m = fits[k]; m.Size = Mathf.Min(m.Size, int.Parse(p[1]) * 0.01f); fits[k] = m;
                }
            }
            if (fits.TryGetValue(prefab.ToLowerInvariant(), out var f)) return f;
            return fits[prefab.StartsWith("Injection") || prefab == "Jinitaimei" ? "injection" : "other"]; // other — новый предмет игры
        }

        /// <summary>Строки таблицы: имя, см, хват, место хвата, плотность.</summary>
        private static void Read(string rows)
        {
            if (fits == null) For("");
            var ic = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var row in rows.Split(';'))
            {
                var p = row.Trim().Split(' ');
                if (p.Length < 3) continue;
                var hold = p[2] == "f" ? Hold.Fist : p[2] == "c" ? Hold.Fingers : Hold.Palm;
                fits[p[0].ToLowerInvariant()] = new Fit { Size = float.Parse(p[1], ic) * 0.01f * Body * Big, Hold = hold, At = p.Length > 3 ? float.Parse("0" + p[3], ic) : hold == Hold.Palm ? 0.08f : 0.5f, Wrap = p.Length > 4 ? float.Parse("0" + p[4], ic) : 0.8f };
            }
        }

        public static string PrefabOf(DuckovItemAgent agent) => agent != null && agent.Item != null ? agent.Item.name.Replace("(Clone)", "").Trim() : "";

        /// <summary>Общий агент с картинкой (а не предмет со своей моделью)</summary>
        public static bool Is(DuckovItemAgent agent) => agent.name.StartsWith("Agent_Handheld(");

        /// <summary>Во сколько раз шейдер картинки меньше самого спрайта</summary>
        public static float ShaderScale(SpriteRenderer sr) => sr != null && sr.sharedMaterial != null && sr.sharedMaterial.HasProperty("_Scale") ? sr.sharedMaterial.GetFloat("_Scale") : 0.14f;

        /// <summary>Что и где держит рука: точка хвата в мире и та же точка на рисунке</summary>
        public class Placed
        {
            public DuckovItemAgent Agent;
            public SpriteRenderer Sprite;
            public Sprite Art; // выпрямленная картинка
            public float Lean; // насколько она была наклонена
            public IconShape Shape;
            public Fit Fit;
            public Vector3 Grip; // в мире
            public float World; // метров мира на единицу рисунка
            public Vector2 Local; // на рисунке, м в мире
            public float Mid; // середина корпуса по горизонтали, м в мире
            public Transform Body;
            public float Clear; // столько картинке можно наклониться к груди, м

            /// <summary>Картинка стоит в плоскости камеры, поэтому сдвиг от хвата к её началу — в осях камеры</summary>
            public void Face(Transform cam)
            {
                if (Sprite == null) return;
                Vector3 at = Grip - (cam != null ? cam.right * Local.x + cam.up * Local.y : Vector3.up * Local.y);
                // Камера сверху-спереди: верх высокой картинки наклоняется к груди и тонул в бронежилете.
                // Сдвиг к камере, на экране предмет остаётся на месте
                if (cam != null && Body != null)
                {
                    // Ближний к груди угол рисунка
                    float ux = Vector3.Dot(cam.right, Body.forward), uy = Vector3.Dot(cam.up, Body.forward);
                    float lean = Mathf.Max(-ux * (Shape.Min.x * World - Local.x), -ux * (Shape.Max.x * World - Local.x)) * 0.8f - uy * (Shape.Max.y * World - Local.y) - Clear;
                    if (Fit.Hold != Hold.Palm)
                    {
                        // Узкое и длинное: до груди достаёт верхний конец предмета, а не угол рамки
                        Vector2 tip = new Vector2(Shape.RowX(0.97f), Shape.Max.y) * World - Local;
                        lean = -ux * tip.x - uy * tip.y - Clear - 0.03f * Body.lossyScale.x;
                    }
                    float toCam = -Vector3.Dot(cam.forward, Body.forward);
                    if (lean > 0f && toCam > 0.05f) at -= cam.forward * Mathf.Min(lean / toCam, 0.3f);
                }
                if (cam != null && Fit.Hold == Hold.Palm) at -= cam.forward * Mathf.Lerp(0.015f, 0.065f, (Shape.Width * World - 0.12f) / 0.16f); // иначе кончики пальцев протыкают картинку точками
                Sprite.transform.position = at;
            }
        }

        public static Placed Take(DuckovItemAgent agent)
        {
            var p = new Placed { Agent = agent, Sprite = agent.GetComponentInChildren<SpriteRenderer>(true), Fit = For(PrefabOf(agent)), Shape = IconShape.Of(agent.Item.Icon) };
            if (p.Sprite == null || !p.Shape.Ok) { p.Sprite = null; return p; }
            var t = p.Sprite.transform;
            float parent = t.parent != null ? t.parent.lossyScale.x : 1f;
            float game = t.localScale.x * ShaderScale(p.Sprite) * Mathf.Max(1e-4f, parent) * p.Shape.Length; // длина в игре без мода
            p.Fit.Size = Mathf.Min(p.Fit.Size, game);
            float world = p.Fit.Size / p.Shape.Length; // метров мира на единицу рисунка
            p.Lean = LeanOf(PrefabOf(agent), p.Shape);
            if (!upright.TryGetValue(agent.Item.Icon, out p.Art) || p.Art == null) upright[agent.Item.Icon] = p.Art = IconShape.Upright(agent.Item.Icon, p.Lean);
            p.Shape = IconShape.OfUpright(p.Art);
            t.localScale = Vector3.one * (world / (ShaderScale(p.Sprite) * Mathf.Max(1e-4f, parent)));
            var s = p.Shape;
            float foot = Mathf.Lerp(s.RowX(0.05f), s.Center.x, 0.5f);
            // На ладони: низ рисунка стоит на ней, At — сколько круглого бока уходит в горсть. В кулаке: место хвата по высоте
            p.Mid = Mathf.Lerp(s.Min.x, s.Max.x, MidOf(PrefabOf(agent))) * world;
            p.Local = new Vector2(p.Fit.Hold != Hold.Palm ? s.RowX(p.Fit.At) : p.Mid / world, Mathf.Lerp(s.Min.y, s.Max.y, p.Fit.At)) * world;
            p.World = world;
            return p;
        }

        /// <summary>Рука перед собой, кисть боком: пальцы вперёд, ладонь внутрь, большой палец сверху — чтобы обхватить стоячий предмет</summary>
        private static void Ready(Animator an, Transform body)
        {
            var upper = an.GetBoneTransform(HumanBodyBones.RightUpperArm);
            var lower = an.GetBoneTransform(HumanBodyBones.RightLowerArm);
            var hand = an.GetBoneTransform(HumanBodyBones.RightHand);
            var mid = an.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
            var idx = an.GetBoneTransform(HumanBodyBones.RightIndexProximal);
            var lit = an.GetBoneTransform(HumanBodyBones.RightLittleProximal);
            if (upper == null || lower == null || hand == null || mid == null || idx == null || lit == null) return;
            Vector3 fwd = body.forward, up = body.up, right = body.right;
            Vector3 f = (mid.position - hand.position).normalized, across = Vector3.ProjectOnPlane(idx.position - lit.position, f).normalized;
            Vector3 wantF = (fwd * 0.9f - right * 0.35f).normalized;
            Quaternion natural = hand.localRotation; Vector3 acrossLocal = hand.InverseTransformDirection(across);
            hand.rotation = Quaternion.LookRotation(wantF, up) * Quaternion.Inverse(Quaternion.LookRotation(f, across)) * hand.rotation;
            float arm = (lower.position - upper.position).magnitude + (hand.position - lower.position).magnitude;
            HandsOnGun.Reach(an, true, upper.position + (fwd * 0.8f - up * 0.48f + right * 0.04f) * arm, 1f, (-up * 0.8f + right * 0.5f).normalized, 0.8f);
            Quaternion set = hand.rotation;
            Vector3 fore = (hand.position - lower.position).normalized;
            Vector3 was = Vector3.ProjectOnPlane(lower.rotation * natural * acrossLocal, fore), now = Vector3.ProjectOnPlane(set * acrossLocal, fore);
            if (was.sqrMagnitude > 1e-4f && now.sqrMagnitude > 1e-4f) lower.rotation = Quaternion.AngleAxis(Vector3.SignedAngle(was, now, fore) * 0.6f, fore) * lower.rotation;
            hand.rotation = set;
        }

        private static void Free(Animator an, Placed p, Transform body, float scale)
        {
            var chest = an.GetBoneTransform(HumanBodyBones.Chest) ?? an.GetBoneTransform(HumanBodyBones.Spine);
            p.Clear = chest == null ? 0.05f : Mathf.Max(0f, Vector3.Dot(p.Grip - chest.position, body.forward) - Vest * scale);
        }

        /// <summary>Правая рука держит предмет; сокет игры не двигается — из него вылетает граната</summary>
        public static bool Place(Animator an, Placed p, Transform body, float scale, float wristMax)
        {
            if (p.Sprite == null) return false;
            p.Body = body;
            if (p.Sprite.sprite != p.Art) p.Sprite.sprite = p.Art; // игра ставит свою иконку кадром позже
            float w = p.Shape.Width * p.World, l = p.Shape.Length * p.World;
            if (p.Fit.Hold == Hold.Fist)
            {
                if (p.Fit.At <= 0.2f) w *= 0.25f; // держат за стебель или палочку, а не за цветок
                Ready(an, body);
                Vector3 dir = (body.up * 0.95f + body.forward * 0.15f - body.right * 0.1f).normalized;
                Vector3 side = Vector3.ProjectOnPlane(-body.up, dir);
                var h = new MeleeGrip.Handle { Half = Vector2.one * Mathf.Clamp(w * 0.5f * p.Fit.Wrap, 0.012f, 0.05f), Measured = true };
                if (!MeleeGrip.Place(an, Quaternion.LookRotation(side.normalized, dir), Quaternion.identity, h, scale, wristMax, body, out var pos, out _)) return false;
                if (h.Half.x < 0.035f) MeleeGrip.WrapThumb(an); else ItemGrip.ThumbAround(an, pos, dir, h.Half.x + MeleeGrip.FingerThick * scale);
                p.Grip = pos;
                Free(an, p, body, scale);
                return true;
            }
            bool palm = p.Fit.Hold == Hold.Palm;
            if (!palm && p.Fit.At <= 0.2f) w *= 0.25f; // держат за стебель или палочку, а не за цветок
            Vector3 half = palm ? new Vector3(w, Mathf.Min(w, l), w) * 0.5f : Vector3.one * Mathf.Clamp(Mathf.Min(w, l) * 0.5f * p.Fit.Wrap, 0.012f, 0.1f);
            // Широкое держат чуть дальше от себя, иначе край заходит в плечо и грудь
            float wide = palm ? 0.08f * Mathf.Clamp01((w - 0.25f) / 0.1f) : 0f;
            if (!ItemGrip.Cup(an, palm, body, scale, half, Vector3.zero, out var c, out var rot, palm ? 0.2f + wide : 0.26f, 15f, palm ? Seat : 0f)) return false;
            // Середина рисунка — в середине горсти, без просвета над ладонью (Стан, 24.12)
            p.Grip = palm ? c - rot * Vector3.up * half.y : c;
            Free(an, p, body, scale);
            return true;
        }
    }

    /// <summary>Летящая граната игрока — того же размера, что была в руке. Меняются только модели: тело, скорость, взрыв — игры</summary>
    internal class FlySize : MonoBehaviour
    {
        private readonly List<Transform> parts = new List<Transform>();
        private readonly List<Vector3> home = new List<Vector3>();
        private readonly List<Renderer> meshes = new List<Renderer>();
        private Rigidbody rb;
        private float drop;
        public float WasLength, Length;

        public static FlySize Fit(Grenade g, float length)
        {
            var f = g.gameObject.AddComponent<FlySize>();
            f.rb = g.GetComponent<Rigidbody>();
            Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
            foreach (Transform c in g.transform)
            {
                if (!c.gameObject.activeSelf || c.GetComponent<TrailRenderer>() != null || c.GetComponent("ParticleSystem") != null || c.GetComponent<SodaPointLight>() != null) continue;
                bool any = false;
                foreach (var mf in c.GetComponentsInChildren<MeshFilter>())
                {
                    var r = mf.GetComponent<MeshRenderer>();
                    if (mf.sharedMesh == null || r == null) continue;
                    any = true; f.meshes.Add(r);
                    var b = mf.sharedMesh.bounds;
                    for (int i = 0; i < 8; i++)
                    {
                        Vector3 p = g.transform.InverseTransformPoint(mf.transform.TransformPoint(b.center + Vector3.Scale(b.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1))));
                        min = Vector3.Min(min, p); max = Vector3.Max(max, p);
                    }
                }
                if (any) f.parts.Add(c);
            }
            if (f.parts.Count == 0) { Destroy(f); return null; }
            Vector3 size = max - min;
            f.WasLength = Mathf.Max(size.x, Mathf.Max(size.y, size.z));
            f.Length = length;
            float k = Mathf.Min(1f, length / Mathf.Max(0.01f, f.WasLength));
            foreach (var c in f.parts) { c.localScale *= k; c.localPosition *= k; f.home.Add(c.localPosition); }
            return f;
        }

        // Тело гранаты осталось прежним, и уменьшенная модель, упав, висела бы над землёй: опускаем её на землю
        private void LateUpdate()
        {
            for (int i = 0; i < parts.Count; i++) if (parts[i] != null) parts[i].localPosition = home[i];
            float want = 0f;
            if ((rb == null || rb.velocity.sqrMagnitude < 9f) && meshes.Count > 0 && meshes[0] != null)
            {
                var b = meshes[0].bounds;
                for (int i = 1; i < meshes.Count; i++) if (meshes[i] != null) b.Encapsulate(meshes[i].bounds);
                foreach (var h in Physics.RaycastAll(b.center, Vector3.down, 0.6f, ~0, QueryTriggerInteraction.Ignore))
                {
                    if (h.collider.transform.IsChildOf(transform) || h.collider.GetComponentInParent<CharacterMainControl>() != null) continue;
                    float gap = b.min.y - h.point.y;
                    if (gap > 0f && (want == 0f || gap < want)) want = Mathf.Min(gap, 0.4f);
                }
            }
            drop = Mathf.MoveTowards(drop, want, Time.deltaTime * 1.5f);
            if (drop > 0f) foreach (var c in parts) if (c != null) c.position += Vector3.down * drop;
        }
    }
}
