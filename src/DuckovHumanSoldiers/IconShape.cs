using System.Collections.Generic;
using UnityEngine;

namespace DuckovHumanSoldiers
{
    /// <summary>
    /// Форма плоской иконки предмета: где на ней сам рисунок (без прозрачных полей), вдоль какой оси он вытянут.
    /// Еду, медицину и гранаты игра показывает в руке картинкой (HandheldSprite), своей модели у них нет.
    /// Всё — в осях спрайта, в его единицах (м при масштабе 1).
    /// </summary>
    internal struct IconShape
    {
        public Vector2 Center;  // середина рисунка
        public Vector2 Axis;    // длинная ось, единичная, смотрит вверх
        public float Length, Width; // вдоль оси и поперёк
        public Vector2 Min, Max; // прямоугольник рисунка без наклона
        public bool Ok;
        private float[] Rows; // середина рисунка по строкам, снизу вверх

        private static readonly Dictionary<Sprite, IconShape> cache = new Dictionary<Sprite, IconShape>();

        public static IconShape Of(Sprite s)
        {
            if (s == null) return default;
            if (!cache.TryGetValue(s, out var r)) cache[s] = r = Measure(s);
            return r;
        }

        /// <summary>Копия картинки спрайта для чтения (текстуры игры закрыты) — через видеокарту</summary>
        internal static Texture2D Copy(Sprite s, int n) => Copy(s, n, n);

        private static Texture2D Copy(Sprite s, int w, int h)
        {
            Rect tr; try { tr = s.textureRect; } catch { tr = s.rect; }
            var t = s.texture;
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
            var old = RenderTexture.active;
            Graphics.Blit(t, rt, new Vector2(tr.width / t.width, tr.height / t.height), new Vector2(tr.x / t.width, tr.y / t.height));
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0); tex.Apply();
            RenderTexture.active = old;
            RenderTexture.ReleaseTemporary(rt);
            return tex;
        }

        /// <summary>
        /// Та же картинка, но предмет на ней стоит прямо (Стан, 24.12: «без наклонов»). Шейдер BillBoard поворот объекта не видит,
        /// поэтому повёрнута сама картинка. lean — наклон рисунка вправо от вертикали, градусы.
        /// </summary>
        public static Sprite Upright(Sprite s, float lean)
        {
            Rect tr; try { tr = s.textureRect; } catch { tr = s.rect; }
            float k = Mathf.Min(1f, 512f / Mathf.Max(tr.width, tr.height));
            int w = Mathf.Max(2, Mathf.RoundToInt(tr.width * k)), h = Mathf.Max(2, Mathf.RoundToInt(tr.height * k));
            var tex = Copy(s, w, h);
            var px = tex.GetPixels32();
            Object.Destroy(tex);
            float cos = Mathf.Cos(lean * Mathf.Deg2Rad), sin = Mathf.Sin(lean * Mathf.Deg2Rad);
            int W = Mathf.CeilToInt(Mathf.Abs(w * cos) + Mathf.Abs(h * sin)) + 4, H = Mathf.CeilToInt(Mathf.Abs(h * cos) + Mathf.Abs(w * sin)) + 4;
            var res = new Color32[W * H];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    float dx = x + 0.5f - W * 0.5f, dy = y + 0.5f - H * 0.5f;
                    float u = dx * cos + dy * sin + w * 0.5f - 0.5f, v = -dx * sin + dy * cos + h * 0.5f - 0.5f;
                    int x0 = Mathf.FloorToInt(u), y0 = Mathf.FloorToInt(v);
                    float fx = u - x0, fy = v - y0, R = 0, G = 0, B = 0, A = 0;
                    for (int i = 0; i < 4; i++)
                    {
                        int xi = x0 + (i & 1), yi = y0 + (i >> 1);
                        if (xi < 0 || yi < 0 || xi >= w || yi >= h) continue;
                        var c = px[yi * w + xi];
                        float q = ((i & 1) == 1 ? fx : 1f - fx) * ((i >> 1) == 1 ? fy : 1f - fy) * c.a; // прозрачные точки цвета не дают
                        R += c.r * q; G += c.g * q; B += c.b * q; A += q;
                    }
                    if (A > 0.5f) res[y * W + x] = new Color32((byte)Mathf.Min(255f, R / A), (byte)Mathf.Min(255f, G / A), (byte)Mathf.Min(255f, B / A), (byte)Mathf.Min(255f, A + 0.5f));
                }
            var t = new Texture2D(W, H, TextureFormat.RGBA32, s.texture.mipmapCount > 1) { wrapMode = TextureWrapMode.Clamp, filterMode = s.texture.filterMode, name = s.name };
            t.SetPixels32(res); t.Apply();
            var made = Sprite.Create(t, new Rect(0, 0, W, H), Vector2.one * 0.5f, s.pixelsPerUnit * k, 0, SpriteMeshType.FullRect);
            made.name = s.name;
            return made;
        }

        /// <summary>Мерки уже выпрямленной картинки: ось вверх, середина рисунка на нужной высоте</summary>
        public static IconShape OfUpright(Sprite s)
        {
            var r = Of(s);
            r.Axis = Vector2.up; r.Center = (r.Min + r.Max) * 0.5f; r.Length = r.Max.y - r.Min.y; r.Width = r.Max.x - r.Min.x;
            return r;
        }

        /// <summary>Середина рисунка по горизонтали на высоте at (0 — низ, 1 — верх)</summary>
        public float RowX(float at)
        {
            if (Rows == null) return Center.x;
            int i = Mathf.Clamp((int)(at * Rows.Length), 0, Rows.Length - 1);
            return Rows[i];
        }

        private static IconShape Measure(Sprite s)
        {
            const int N = 96;
            var r = new IconShape { Axis = Vector2.up, Min = Vector2.positiveInfinity, Max = Vector2.negativeInfinity };
            var tex = Copy(s, N);
            var px = tex.GetPixels32();
            Object.Destroy(tex);
            Rect tr; Vector2 off;
            try { tr = s.textureRect; off = s.textureRectOffset; } catch { tr = s.rect; off = Vector2.zero; }
            float k = 1f / s.pixelsPerUnit;
            var pts = new List<Vector2>();
            Vector2 c = Vector2.zero;
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                    if (px[y * N + x].a > 100)
                    {
                        var p = (new Vector2((x + 0.5f) / N * tr.width, (y + 0.5f) / N * tr.height) + off - s.pivot) * k;
                        pts.Add(p); c += p; r.Min = Vector2.Min(r.Min, p); r.Max = Vector2.Max(r.Max, p);
                    }
            if (pts.Count < 20) return r;
            c /= pts.Count;
            float xx = 0, yy = 0, xy = 0;
            foreach (var p in pts) { var d = p - c; xx += d.x * d.x; yy += d.y * d.y; xy += d.x * d.y; }
            float a = 0.5f * Mathf.Atan2(2f * xy, xx - yy);
            float mean = (xx + yy) * 0.5f, diff = Mathf.Sqrt((xx - yy) * (xx - yy) * 0.25f + xy * xy);
            // Почти круглое — без наклона, как нарисовано
            r.Axis = (mean + diff) / Mathf.Max(1e-9f, mean - diff) < 1.35f ? Vector2.up : new Vector2(Mathf.Cos(a), Mathf.Sin(a));
            if (r.Axis.y < 0f) r.Axis = -r.Axis;
            Vector2 side = new Vector2(r.Axis.y, -r.Axis.x);
            Vector2 min = Vector2.positiveInfinity, max = Vector2.negativeInfinity;
            foreach (var p in pts) { var q = new Vector2(Vector2.Dot(p, side), Vector2.Dot(p, r.Axis)); min = Vector2.Min(min, q); max = Vector2.Max(max, q); }
            Vector2 mid = (min + max) * 0.5f;
            r.Center = side * mid.x + r.Axis * mid.y;
            r.Length = max.y - min.y; r.Width = max.x - min.x;
            var lo = new float[20]; var hi = new float[20]; r.Rows = new float[20];
            for (int i = 0; i < 20; i++) { lo[i] = float.MaxValue; hi[i] = float.MinValue; }
            foreach (var p in pts) { int i = Mathf.Clamp((int)((p.y - r.Min.y) / Mathf.Max(1e-6f, r.Max.y - r.Min.y) * 20f), 0, 19); lo[i] = Mathf.Min(lo[i], p.x); hi[i] = Mathf.Max(hi[i], p.x); }
            for (int i = 0; i < 20; i++) r.Rows[i] = lo[i] > hi[i] ? r.Center.x : (lo[i] + hi[i]) * 0.5f;
            r.Ok = true;
            return r;
        }
    }
}
