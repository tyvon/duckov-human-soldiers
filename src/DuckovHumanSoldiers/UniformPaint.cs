using System.Collections.Generic;
using UnityEngine;

namespace DuckovHumanSoldiers
{
    /// <summary>
    /// Униформа своего цвета у торговцев, квестодателей и других «своих» (Стан, 24.12: солдат игрока один такой).
    /// Перекрашивается только камуфляж на копии текстуры и копии материала: общий материал префаба
    /// носит игрок, его не трогаем. Бронежилет, шлем, экзоскелет, перчатки и ботинки остаются как есть.
    /// Копии общие для всех с одним цветом и живут до выключения мода (их носят и тела убитых).
    /// </summary>
    internal static class UniformPaint
    {
        private const string Tag = "[DuckovHumanSoldiers] ";
        private const string UniformTexture = "1001"; // Ch15_1001_Diffuse: камуфляж; Ch15_1002 — снаряжение
        private const int Size = 1024;
        private const float MidGrey = 0.42f; // средняя яркость камуфляжа → ровно заданный цвет

        // Где на текстуре ткань: x0, y0, x1, y1 в долях, y сверху
        private static readonly float[][] Cloth =
        {
            new[] { 0f, 0.14f, 0.31f, 0.47f }, new[] { 0.23f, 0f, 0.575f, 0.31f }, // рукава
            new[] { 0.20f, 0.29f, 0.60f, 0.81f }, new[] { 0.56f, 0.49f, 0.90f, 0.95f }, // штанины
            new[] { 0f, 0.45f, 0.29f, 0.66f }, new[] { 0f, 0.68f, 0.59f, 1f }, // воротник, верх штанов
        };
        // Подсумки и заклёпки, попавшие в эти прямоугольники
        private static readonly float[][] Gear =
        {
            new[] { 0.535f, 0f, 0.62f, 0.12f }, new[] { 0.115f, 0.115f, 0.235f, 0.24f },
            new[] { 0f, 0.63f, 0.072f, 0.71f }, new[] { 0f, 0.925f, 0.07f, 1f },
        };

        private static readonly Dictionary<string, Material> materials = new Dictionary<string, Material>();
        private static readonly Dictionary<int, Color32[]> sources = new Dictionary<int, Color32[]>();
        private static readonly List<Object> owned = new List<Object>();

        public static bool Paint(GameObject instance, Color color)
        {
            bool done = false;
            foreach (var r in instance.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials; // копия массива, сами материалы общие
                bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    var tex = mats[i] != null ? mats[i].mainTexture ?? mats[i].GetTexture("_MainTex") : null;
                    if (tex == null || tex.name.IndexOf(UniformTexture, System.StringComparison.Ordinal) < 0) continue;
                    mats[i] = Get(mats[i], tex, color);
                    changed = true;
                }
                if (!changed) continue;
                r.sharedMaterials = mats;
                done = true;
            }
            if (!done) Debug.LogWarning(Tag + "униформа не перекрашена: у " + instance.name + " нет текстуры " + UniformTexture);
            return done;
        }

        private static Material Get(Material source, Texture tex, Color color)
        {
            string key = source.GetInstanceID() + "/" + ColorUtility.ToHtmlStringRGB(color);
            if (materials.TryGetValue(key, out var m) && m != null) return m;
            m = new Material(source) { name = source.name + " " + ColorUtility.ToHtmlStringRGB(color) };
            var painted = Repaint(tex, color);
            m.SetTexture("_MainTex", painted);
            owned.Add(m); owned.Add(painted);
            materials[key] = m;
            return m;
        }

        private static Texture2D Repaint(Texture tex, Color color)
        {
            var src = Pixels(tex);
            var dst = new Color32[src.Length];
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    int i = y * Size + x;
                    var p = src[i];
                    if (!IsCloth((x + 0.5f) / Size, 1f - (y + 0.5f) / Size)) { dst[i] = p; continue; }
                    // Рисунок камуфляжа и складки держатся на яркости, оттенок — заданный
                    float l = (0.3f * p.r + 0.59f * p.g + 0.11f * p.b) / 255f / MidGrey;
                    float k = Mathf.Min(l, 1f), white = Mathf.Clamp01((l - 1f) * 0.35f);
                    dst[i] = new Color32(Mix(color.r, k, white), Mix(color.g, k, white), Mix(color.b, k, white), p.a);
                }
            var t = new Texture2D(Size, Size, TextureFormat.RGBA32, true)
            {
                name = tex.name + " " + ColorUtility.ToHtmlStringRGB(color),
                wrapMode = tex.wrapMode, filterMode = tex.filterMode, anisoLevel = tex.anisoLevel
            };
            t.SetPixels32(dst);
            t.Apply(true, false);
            t.Compress(true);
            t.Apply(false, true);
            return t;
        }

        private static byte Mix(float c, float k, float white) => (byte)(255f * Mathf.Clamp01(Mathf.Lerp(c * k, 1f, white)));

        private static bool IsCloth(float x, float y) => Inside(Cloth, x, y) && !Inside(Gear, x, y);

        private static bool Inside(float[][] rects, float x, float y)
        {
            foreach (var r in rects)
                if (x >= r[0] && x < r[2] && y >= r[1] && y < r[3]) return true;
            return false;
        }

        // Текстура бандла закрыта для чтения: копируем её через видеокарту
        private static Color32[] Pixels(Texture tex)
        {
            if (sources.TryGetValue(tex.GetInstanceID(), out var px)) return px;
            var rt = RenderTexture.GetTemporary(Size, Size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var prev = RenderTexture.active;
            Graphics.Blit(tex, rt);
            RenderTexture.active = rt;
            var t = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
            t.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            px = t.GetPixels32();
            Object.Destroy(t);
            sources[tex.GetInstanceID()] = px;
            return px;
        }

        /// <summary>Мод выключается: все копии удалить.</summary>
        public static void Clear()
        {
            foreach (var o in owned)
                if (o != null) Object.Destroy(o);
            owned.Clear();
            materials.Clear();
            sources.Clear();
        }
    }
}
