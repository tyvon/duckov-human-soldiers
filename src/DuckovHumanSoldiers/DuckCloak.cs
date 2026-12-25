using System.Collections.Generic;
using UnityEngine;

namespace DuckovHumanSoldiers
{
    /// <summary>
    /// Утка без пресета: первые мгновения неизвестно, кто это, поэтому модель солдата выбрать нельзя.
    /// Пока ждём, утка не рисуется. Если за секунду ясности нет, решаем по обычным правилам.
    /// </summary>
    internal static class DuckCloak
    {
        private const float MaxWait = 1f;
        private const int MinFrames = 30; // при загрузке уровня кадры длинные, одной секунды мало

        private sealed class Entry
        {
            public float Since;
            public int Frame;
            public readonly List<Renderer> Off = new List<Renderer>();
        }

        private static readonly Dictionary<CharacterModel, Entry> entries = new Dictionary<CharacterModel, Entry>();

        /// <summary>true, пока решение откладывается (утка при этом невидима)</summary>
        public static bool Wait(CharacterModel model)
        {
            if (!entries.TryGetValue(model, out var e))
                entries[model] = e = new Entry { Since = Time.unscaledTime, Frame = Time.frameCount };
            if (Time.unscaledTime - e.Since > MaxWait && Time.frameCount - e.Frame > MinFrames) return false;
            foreach (var r in model.GetComponentsInChildren<Renderer>(true))
            {
                if (r.forceRenderingOff || !(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;
                r.forceRenderingOff = true;
                e.Off.Add(r);
            }
            return true;
        }

        public static void Drop(CharacterModel model)
        {
            if (entries.Count == 0 || !entries.TryGetValue(model, out var e)) return;
            foreach (var r in e.Off)
                if (r != null) r.forceRenderingOff = false;
            entries.Remove(model);
        }

        public static void Clear()
        {
            foreach (var m in new List<CharacterModel>(entries.Keys)) Drop(m);
            entries.Clear();
        }
    }
}
