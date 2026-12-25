using Duckov.Utilities;
using UnityEngine;

namespace DuckovHumanSoldiers
{
    /// <summary>
    /// Линия броска и сам бросок игрока — из ладони (Стан, 24.12: «линия идёт из локтя»). Игра берёт для них одну точку —
    /// сокет правой руки до того, как мод поставил кисть, — и бросает от неё на расстояние «от середины тела до прицела»,
    /// поэтому граната падала дальше прицела на вынос руки. Здесь линия и граната выходят из одной точки у ладони
    /// и приходят туда, куда целится игрок. Урон, радиус, задержка и дальность прицела — игры.
    /// </summary>
    internal class ThrowLine
    {
        private SkillHud3D hud;
        private float nextFind;
        private ShapesSkillLine own, dummy;
        private float palmWeight = 1f;
        private int lastFrame = -9;

        public Vector3 From, To; // последняя показанная линия
        public bool FromPalm;

        // Бросок этого кадра
        private int thrownFrame = -1;
        private Skill_Grenade skill;
        private Vector3 from, to;

        private static int Walls => (int)GameplayDataSettings.Layers.wallLayerMask | (int)GameplayDataSettings.Layers.groundLayerMask | (int)GameplayDataSettings.Layers.fowBlockLayers;

        /// <summary>Каждый кадр после того, как кисть и предмет на месте</summary>
        public void Tick(CharacterMainControl c, Vector3 palm, Vector3 game)
        {
            var s = Skill(c);
            // Пустышка стоит заранее, иначе в первый кадр замаха мелькнула бы линия из локтя
            if (s == null) { if (c == null || c.GetCurrentRunningSkill() != null) Restore(); else Prepare(); return; }
            Vector3 target = Target(c, s);
            float v = s.SkillContext.grenageVerticleSpeed;
            bool free = PalmFree(c, palm, game, target, v);
            // У стены — сразу прежняя точка, обратно в ладонь плавно
            palmWeight = !free ? 0f : Time.frameCount > lastFrame + 1 ? 1f : Mathf.MoveTowards(palmWeight, 1f, Time.deltaTime / 0.15f);
            lastFrame = Time.frameCount;
            From = Vector3.Lerp(game, palm, palmWeight); FromPalm = palmWeight > 0.99f;
            To = Reach(From, target, v);
            Draw(v);
        }

        private static Skill_Grenade Skill(CharacterMainControl c)
        {
            var s = c != null ? c.GetCurrentRunningSkill() as Skill_Grenade : null;
            var held = c != null ? c.CurrentHoldItemAgent : null;
            return s != null && held != null && s.fromItem != null && s.fromItem == held.Item ? s : null;
        }

        private static Vector3 Target(CharacterMainControl c, Skill_Grenade s)
        {
            Vector3 aim = c.GetCurrentSkillAimPoint();
            if (s.canControlCastDistance) return aim;
            // Бросок всегда на всю дальность, где бы ни был прицел
            Vector3 d = aim - c.transform.position; d.y = 0f;
            Vector3 r = c.transform.position + d.normalized * s.SkillContext.castRange; r.y = aim.y;
            return r;
        }

        // Выше вершины дуги не забросить: цель — на высоте вершины
        private static Vector3 Reach(Vector3 start, Vector3 target, float v)
        {
            target.y = Mathf.Min(target.y, start.y + v * v * 0.5f / Physics.gravity.magnitude - 0.01f);
            return target;
        }

        private static bool PalmFree(CharacterMainControl c, Vector3 palm, Vector3 game, Vector3 target, float v)
        {
            // Ладонь за стеной или в укрытии
            Vector3 body = c.transform.position; body.y = palm.y;
            Vector3 d = palm - body;
            if (Physics.CheckSphere(palm, 0.12f, Walls, QueryTriggerInteraction.Ignore)) return false;
            if (Physics.SphereCast(body, 0.12f, d.normalized, out _, d.magnitude, Walls, QueryTriggerInteraction.Ignore)) return false;
            // Из ладони дуга цепляет укрытие рядом, а из прежней точки, что выше, перелетает
            float a = Clear(palm, Reach(palm, target, v), v);
            return a > 1.5f || Clear(game, Reach(game, target, v), v) < a + 0.3f;
        }

        /// <summary>Сколько метров по земле дуга летит до первого препятствия</summary>
        private static float Clear(Vector3 start, Vector3 target, float v)
        {
            Vector3 vel = Velocity(start, target, v, out float time);
            float flat = new Vector2(vel.x, vel.z).magnitude;
            Vector3 p = start;
            for (int i = 1; i < 20; i++)
            {
                float t = time * i / 20f;
                Vector3 n = start + vel * t + Physics.gravity * (t * t * 0.5f), step = n - p;
                if (Physics.SphereCast(p, 0.2f, step.normalized, out var hit, step.magnitude, Walls, QueryTriggerInteraction.Ignore)) return flat * (t - time / 20f) + hit.distance;
                p = n;
            }
            return 999f;
        }

        /// <summary>Та же дуга, что у игры: вертикальная скорость предмета прежняя, горизонтальная — чтобы попасть в цель</summary>
        private static Vector3 Velocity(Vector3 start, Vector3 target, float v, out float time)
        {
            float g = Physics.gravity.magnitude;
            time = v / g + Mathf.Sqrt(Mathf.Max(0f, 2f * (v * v * 0.5f / g + start.y - target.y) / g));
            time = Mathf.Max(time, 0.001f);
            Vector3 flat = target - start; flat.y = 0f;
            return flat / time + Vector3.up * v;
        }

        // Игра рисует свою линию в тот же кадр, до или после нас: ей достаётся пустышка, настоящую рисуем сами
        private void Draw(float v)
        {
            if (!Prepare() || !hud.projectileLine.gameObject.activeInHierarchy) return;
            var pl = hud.projectileLine;
            pl.line = own;
            Vector3 hit = Vector3.one;
            pl.UpdateLine(From, To, v, ref hit);
            pl.line = dummy;
        }

        private bool Prepare()
        {
            if (hud == null && Time.unscaledTime >= nextFind) { nextFind = Time.unscaledTime + 1f; hud = Object.FindFirstObjectByType<SkillHud3D>(); }
            if (hud == null || hud.projectileLine == null) return false;
            var pl = hud.projectileLine;
            if (dummy == null)
            {
                var go = new GameObject("DuckovHumanSoldiersNoLine"); go.transform.SetParent(pl.transform, false);
                dummy = go.AddComponent<ShapesSkillLine>();
                dummy.points = new Vector3[0]; dummy.colors = new Color[0]; dummy.lineThickness = 0f; dummy.dotRadius = 0f; dummy.worldSpace = false;
                go.transform.position = Vector3.down * 9000f; go.transform.localScale = Vector3.zero;
            }
            if (pl.line != dummy) own = pl.line;
            pl.line = dummy;
            return own != null;
        }

        public void Restore()
        {
            if (hud != null && hud.projectileLine != null && own != null && hud.projectileLine.line == dummy) hud.projectileLine.line = own;
        }

        /// <summary>Игрок отпускает кнопку: навык ещё идёт, граната появится сразу после</summary>
        public void OnRelease(CharacterMainControl c)
        {
            skill = Time.frameCount > lastFrame + 1 ? null : Skill(c);
            if (skill == null) { thrownFrame = -1; return; }
            thrownFrame = Time.frameCount; from = From; to = Reach(From, Target(c, skill), skill.SkillContext.grenageVerticleSpeed);
        }

        /// <summary>Граната игрока в тот же кадр: из ладони в прицел. Веер — теми же углами, что у игры</summary>
        public bool Launch(CharacterMainControl c, Grenade g)
        {
            if (thrownFrame < 0 || Time.frameCount > thrownFrame + 1 || skill == null || skill.fromItem != null && g.damageInfo.fromWeaponItemID != skill.fromItem.TypeID) return false;
            var rb = g.GetComponent<Rigidbody>();
            if (rb == null || rb.isKinematic) return false;
            Vector3 aim = to - c.transform.position; aim.y = 0f;
            Vector3 was = rb.velocity; was.y = 0f;
            float turn = aim.sqrMagnitude > 1e-4f && was.sqrMagnitude > 1e-4f && skill.blastCount > 1 ? Vector3.SignedAngle(aim, was, Vector3.up) : 0f;
            Vector3 flat = Quaternion.AngleAxis(turn, Vector3.up) * new Vector3(to.x - from.x, 0f, to.z - from.z);
            Vector3 target = from + flat; target.y = to.y;
            g.transform.position = from; rb.position = from;
            rb.velocity = Velocity(from, target, skill.SkillContext.grenageVerticleSpeed, out _);
            foreach (var t in g.GetComponentsInChildren<TrailRenderer>(true)) t.Clear();
            return true;
        }
    }
}
