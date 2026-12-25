using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Duckov;
using FMOD.Studio;
using UnityEngine;

namespace DuckovHumanSoldiers
{
    /// <summary>
    /// Человеческие фразы вместо кряканья. Игра крякает через FMOD-события
    /// "Char/Voice/vo_&lt;голос&gt;_&lt;ключ&gt;" (ключи: surprise — заметил игрока, normal — реплика
    /// или перезарядка, death — смерть). Без Harmony перехватить вызов нельзя, поэтому мод находит
    /// только что созданное событие в AudioObject персонажа, глушит его и ставит свой файл
    /// из voices/&lt;группа&gt;/&lt;ключ&gt;/ рядом с DLL (wav, mp3, ogg, aiff). Группа по модели:
    /// bandit (обычные враги), prison (тюремщики), boss (боссы); нет файлов у группы — bandit.
    /// </summary>
    internal static class Voices
    {
        private const string Tag = "[DuckovHumanSoldiers] ";
        private static readonly string[] Extensions = { ".wav", ".mp3", ".ogg", ".aiff", ".aif" };

        private static readonly Dictionary<string, string[]> files = new Dictionary<string, string[]>();
        /// <summary>Перемешанная очередь файлов на набор, общая на всех врагов: фраза повторится
        /// только после того, как прозвучат все остальные из набора.</summary>
        private static readonly Dictionary<string, Queue<int>> bags = new Dictionary<string, Queue<int>>();
        private static readonly Dictionary<string, int> lastIndex = new Dictionary<string, int>();
        private static readonly Dictionary<string, float> globalNext = new Dictionary<string, float>();
        private static string root;
        /// <summary>Усиление фраз в FMOD (1 — как в файле; больше 1 — громче).</summary>
        public static float Volume = 3f;

        /// <summary>Язык из настройки voiceLanguage: auto, en или ru.</summary>
        public static string Language = "auto";
        private static string loadedDir;

        /// <summary>Какой язык фраз сейчас нужен: ru, если так задано или игра на русском.</summary>
        private static string ResolveLanguage()
        {
            if (Language == "en" || Language == "ru") return Language;
            try
            {
                return SodaCraft.Localizations.LocalizationManager.CurrentLanguage == SystemLanguage.Russian ? "ru" : "en";
            }
            catch (Exception) { return "en"; }
        }

        public static void Load(string modDir)
        {
            loadedDir = modDir;
            files.Clear();
            bags.Clear();
            root = Path.Combine(modDir, "voices");
            if (!Directory.Exists(root))
            {
                Debug.Log(Tag + "нет папки voices: кряканье врагов просто заглушается");
                return;
            }
            string lang = ResolveLanguage();
            ReadSets(root, null);
            string ru = Path.Combine(modDir, "voices-" + lang);
            if (lang != "en" && Directory.Exists(ru))
            {
                // Английская речь (ai_*) уходит; крики без слов (записи VoiceBosch) остаются
                foreach (var k in files.Keys.ToList())
                {
                    var keep = files[k].Where(f => !Path.GetFileName(f).StartsWith("ai_")).ToArray();
                    if (keep.Length > 0) files[k] = keep; else files.Remove(k);
                }
                ReadSets(ru, files);
            }
            Debug.Log(Tag + "фразы (" + lang + "): " + string.Join(", ", files.Select(kv => kv.Key + " " + kv.Value.Length)));
        }

        /// <summary>Сменился язык игры: при voiceLanguage = auto перечитать фразы.</summary>
        public static void OnGameLanguage(SystemLanguage _)
        {
            if (Language == "auto" && loadedDir != null) Load(loadedDir);
        }

        private static void ReadSets(string dirRoot, Dictionary<string, string[]> merge)
        {
            foreach (var groupDir in Directory.GetDirectories(dirRoot))
            foreach (var dir in Directory.GetDirectories(groupDir))
            {
                var list = Directory.GetFiles(dir)
                    .Where(f => Extensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
                    .OrderBy(f => f).ToArray();
                if (list.Length == 0) continue;
                string key = (Path.GetFileName(groupDir) + "/" + Path.GetFileName(dir)).ToLowerInvariant();
                files[key] = merge != null && files.TryGetValue(key, out var had) ? had.Concat(list).ToArray() : list;
            }
        }

        /// <summary>Набор голосов по имени модели врага.</summary>
        public static string GroupFor(string prefabName)
        {
            switch (prefabName)
            {
                case "PrisonGuard": return "prison";
                case "Boss": case "Killa": case "Tagilla": case "Commander":
                case "StormBoss": case "LabBoss": case "PrisonBoss": return "boss";
                default:
                    // Зомби по-человечески не говорят и не крякают: набора «zombie» нет, поэтому они молчат.
                    // Положите файлы в voices/zombie/<ключ>, и они зарычат
                    return prefabName != null && prefabName.StartsWith("Zombie", StringComparison.Ordinal) ? "zombie" : "bandit";
            }
        }

        private static int NextIndex(string id, int count)
        {
            if (!bags.TryGetValue(id, out var bag) || bag.Count == 0)
            {
                var order = Enumerable.Range(0, count).ToArray();
                for (int i = count - 1; i > 0; i--)
                {
                    int j = UnityEngine.Random.Range(0, i + 1);
                    (order[i], order[j]) = (order[j], order[i]);
                }
                // Новый круг не начинается с фразы, которой закончился прошлый
                if (count > 1 && lastIndex.TryGetValue(id, out var last) && order[0] == last)
                    (order[0], order[count - 1]) = (order[count - 1], order[0]);
                bags[id] = bag = new Queue<int>(order);
            }
            int idx = bag.Dequeue();
            if (idx >= count) { bag.Clear(); return NextIndex(id, count); }
            lastIndex[id] = idx;
            return idx;
        }

        /// <summary>Ключ кряка по пути FMOD-события, или null, если это не голос.</summary>
        public static string QuackKey(EventInstance ev)
        {
            if (!ev.isValid()) return null;
            if (ev.getDescription(out var desc) != FMOD.RESULT.OK) return null;
            if (desc.getPath(out var path) != FMOD.RESULT.OK || path == null) return null;
            int i = path.IndexOf("/Voice/vo_", StringComparison.OrdinalIgnoreCase);
            if (i < 0) return null;
            int us = path.LastIndexOf('_');
            return us > i ? path.Substring(us + 1).ToLowerInvariant() : "normal";
        }

        /// <summary>
        /// Сыграть случайную фразу для ключа на объекте. Общий кулдаун на ключ, чтобы группа
        /// врагов не кричала хором.
        /// </summary>
        public static EventInstance? Play(string group, string key, GameObject at, float globalCooldown)
        {
            if (at == null || !at.activeInHierarchy) return null;
            string id = group + "/" + key;
            if (!files.TryGetValue(id, out var list) && (group == "zombie" ||
                !files.TryGetValue(id = "bandit/" + key, out list) &&
                !(key != "normal" && files.TryGetValue(id = "bandit/normal", out list)))) return null;
            // Кулдаун общий на ключ: босс и свита тоже не кричат хором
            if (globalNext.TryGetValue(key, out var next) && Time.time < next) return null;
            globalNext[key] = Time.time + globalCooldown;

            int idx = NextIndex(id, list.Length);
            var ev = AudioManager.PostCustomSFX(list[idx], at);
            if (ev.HasValue && ev.Value.isValid()) ev.Value.setVolume(Volume);
            return ev;
        }
    }

    /// <summary>Следит за голосовыми событиями одного персонажа и заменяет их.</summary>
    internal class VoiceWatcher
    {
        private readonly CharacterMainControl character;
        private readonly Func<GameObject> playAt;
        private readonly Config cfg;
        public readonly string Group;
        private readonly HashSet<IntPtr> seen = new HashSet<IntPtr>();
        private AudioObject[] sources = Array.Empty<AudioObject>();
        private float nextRefresh;
        private float personalNext;
        /// <summary>Фраза, которую этот враг говорит сейчас: обрывается при смерти.</summary>
        private EventInstance? speaking;

        public VoiceWatcher(CharacterMainControl character, Func<GameObject> playAt, Config cfg, string group)
        {
            Group = group;
            this.character = character;
            this.playAt = playAt;
            this.cfg = cfg;
        }

        public void Tick()
        {
            if (character == null) return;
            if (Time.unscaledTime >= nextRefresh)
            {
                // AudioObject создаётся игрой лениво (при первом звуке) на персонаже или его ИИ
                sources = character.GetComponentsInChildren<AudioObject>(true);
                nextRefresh = Time.unscaledTime + 1f;
                if (seen.Count > 512) seen.Clear();
            }
            foreach (var src in sources)
            {
                if (src == null || src.events == null) continue;
                foreach (var ev in src.events)
                {
                    if (!seen.Add(ev.handle)) continue;
                    string key = Voices.QuackKey(ev);
                    if (key == null) continue;
                    ev.stop(STOP_MODE.IMMEDIATE);
                    if (key == "death") continue; // смерть озвучивает тело (см. SkinController.Die)
                    if (Time.time < personalNext) continue;
                    personalNext = Time.time + cfg.VoiceCooldown;
                    if (UnityEngine.Random.value <= (key == "surprise" ? 1f : cfg.VoiceChatter))
                    {
                        var line = Voices.Play(Group, key, playAt(), key == "surprise" ? 0.7f : 2f);
                        if (line.HasValue) speaking = line;
                    }
                }
            }
        }

        /// <summary>Заглушить голоса, которые уже запущены (например, кряк смерти).</summary>
        public void SilenceAll()
        {
            if (speaking.HasValue && speaking.Value.isValid()) speaking.Value.stop(STOP_MODE.IMMEDIATE);
            speaking = null;
            foreach (var src in character != null ? character.GetComponentsInChildren<AudioObject>(true) : sources)
            {
                if (src == null || src.events == null) continue;
                foreach (var ev in src.events)
                    if (Voices.QuackKey(ev) != null) ev.stop(STOP_MODE.IMMEDIATE);
            }
        }
    }
}
