using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using UnityEngine;

namespace DuckovHumanSoldiers
{
    /// <summary>Простой key = value конфиг из config.ini рядом с DLL.</summary>
    internal sealed class Config
    {
        public string Bundle = "soldier";
        public string Prefab = "CharacterSoldier";
        public float Scale = 1f;
        public float OffsetY;
        public float OffsetZ;
        public float Yaw;
        public bool ReplaceShader = true;
        public bool AttachWeapon = true;
        public bool WeaponFollowDuck = true;
        public bool AimFix = true;
        public bool WeaponTwoHand = true;
        /// <summary>Спринт с огнестрелом на клипах бега с оружием (без размахивания руками)</summary>
        public bool TacticalSprint = true;
        public float WeaponTwoHandMaxAngle = 60f;
        /// <summary>На сколько градусов отвести правый локоть от груди (0 — как в анимации)</summary>
        public float ElbowOut = 25f;
        // Сдвиг оружия от руки солдата, метры, в осях персонажа (Z — по прицелу, Y — вверх, X — вправо)
        public float WeaponOffsetX;
        public float WeaponOffsetY;
        public float WeaponOffsetZ = 0.15f;
        public float WeaponRotX;
        public float WeaponRotY;
        public float WeaponRotZ;
        // Пистолеты: короче этой длины (м) оружие держится в ладони, а не со сдвигом под автомат,
        // и увеличивается в pistolScale раз (у солдата кисть крупнее утиной)
        public float PistolMaxLength = 0.53f; // замер в игре: ПМ 0.38, «Глик» 0.41, «Узи» 0.43, «Дезерт Игл» 0.51, MP-7 0.67
        public float PistolPalmAlong = 0.3f; // точка хвата пистолета: доля от запястья к пальцам
        public float PistolPalmIn = 0.35f;   // и в сторону ладони (в длинах «запястье → пальцы»)
        public float RunAnimSpeed = 0.9f; // скорость клипов бега (1 — ноги точно под скорость)
        public float PistolLeftF = 0.035f, PistolLeftU = -0.055f, PistolLeftSide = 0.065f; // рукоять ±2 см, пальцы правой ещё ~2, полтолщины ладони ~1.5 // левая ладонь на пистолете от рукояти, м
        public float PistolLeftFingersF = 0.6f, PistolLeftPalmUp = 0.1f; // пальцы левой: вниз и чуть вперёд; ладонь к рукояти, чуть вверх
        public float PistolLeftYaw = 25f; // и к направлению ствола: иначе костяшки заходят внутрь рукояти (Стан, 21.12)
        public float PistolLeftWristMax = 20f; // кисть левой доворачивается от предплечья к горизонтали, градусы
        public float PistolLeftCurl = -0.4f, PistolLeftThumb = 0.2f; // пальцы левой вокруг рукояти; большой вытянут вперёд
        public float PistolLeftElbowDown = 0.8f; // 0 — локоть левой как в клипе, 1 — строго вниз
        public float MeleeForward = 0.85f, MeleeUp = 0.45f; // куда смотрит холодное оружие в покое (вперёд/вверх)
        public float BowDraw = 0.5f, BowMaxHeight = 1.6f, BowLeftBend = 0.02f, BowFaceGap = 0.25f, BowHeight = 1.25f, BowString2Z = -0.03f, BowBodyGap = 0.12f, BowRestY = 0.03f; // BowHeight — видимая высота всех луков на солдате (Стан, 23.12: одинаковые); // лук увеличивается, пока тетива не уйдёт на BowDraw м за рукоять (к правой кисти), но не выше BowMaxHeight м
        public bool BowClips = true; // руки с луком из клипов Mixamo (Standing Aim Idle / Aim Walk); false — своя поза
        public float MeleeSwingTime = 0.7f; // сколько после удара предмет следует взмаху утки, с
        public float PistolScale = 0.8f; // 1.3, 1.15, 1.0, 0.9 — Стану всё ещё крупно (18.12)
        // Где у пистолета рукоять (её кладём в ладонь): доля длины от тыла и доля высоты снизу
        public float PistolGripBack = 0.1f; // 0.18 — кисть на скобе спуска, впереди рукояти
        public float PistolGripUp = 0.45f; // 0.55 — рукоять висела под кистью; // 0.4 — ладонь на низу рукояти, палец далеко от спуска (Стан, 18.12)
        // Руки тянутся к оружию: правая ладонь на рукоять, левая под цевьё (м, в осях ствола)
        public bool HandsOnGun = true;
        public float GripPalmSide = 0.02f; // правая ладонь справа от рукояти
        public float ForePalmUp = 0.03f;   // левая ладонь выше начала модели, если у оружия нет точки Grip
        public float ForePalmBelow = 0.025f; // центр левой ладони ниже точки Grip (низ цевья)
        public float ForeFraction = 0.6f;  // левая — на этой доле пути от рукояти к дулу (0.5 — у MCX на магазине)
        public float ForeMax = 0.36f;
        public float MinForend = 0.24f; // от рукояти до дула меньше — левой руке не за что взяться: поза пистолета
        public float GripFingerCurl = -0.75f;   // пальцы правой вокруг рукояти (−1 — кулак)
        public float TriggerFingerCurl = -0.25f; // указательный на спуске
        public float ForeFingerCurl = -0.55f;   // пальцы левой под цевьём
        public float ForePalmSide = 0.01f;
        // Холодное оружие: плечо и предплечье правой руки, градусы от «вниз» к «вперёд»
        public bool MeleeFlip = false; // развернуть всё холодное оружие кромкой в другую сторону
        public float MeleeOpen = 0.5f; // пальцы перед обхватом рукояти: 1 — выпрямлены, −1 — кулак
        public float MeleeWristMax = 70f; // 45 не хватало: без поправки предмета рукоять шла наискось по пальцам (22.12) // на сколько кисть может довернуться за рукоятью, градусы
        public float MeleeUpperArm = 35f;
        public float MeleeForearm = 95f;

        // Враги
        public bool EnemiesEnabled = true;
        public bool NpcsEnabled = true;
        public float EnemyScale = 1.15f;
        public float CorpseSeconds = 10f;
        public bool CorpseStays = true;
        public bool CarryHang = true;
        public bool Voices = true;
        public float VoiceCooldown = 4f;
        public float VoiceChatter = 0.5f;
        public float VoiceVolume = 3f;
        /// <summary>Язык фраз: auto (как язык игры), en, ru</summary>
        public string VoiceLanguage = "auto";
        /// <summary>Если задана — все манекены тира в этой модели (Prisoner — манекен Mixamo в оранжевом)</summary>
        public string RangeDummyModel = "";
        /// <summary>Солдат вместо бегущей утки на заставках загрузки</summary>
        public bool LoadingScreen = true;
        /// <summary>Новая игра сразу с пробуждения в тюрьме, без утки и настройки лица</summary>
        public bool SkipPrologue = true;
        /// <summary>Убрать смену внешности у умывальника на базе</summary>
        public bool HideBaseFaceEditor = true;
        /// <summary>
        /// Правила "skin.&lt;маска&gt; = &lt;префаб&gt;": маска сравнивается с именем пресета врага
        /// (EnemyPreset_Scav) и с его nameKey (Cname_Scav), * — любые символы. Первое совпадение
        /// побеждает; префаб "none" — не менять этого врага.
        /// </summary>
        public readonly List<KeyValuePair<Regex, string>> SkinRules = new List<KeyValuePair<Regex, string>>();

        /// <summary>
        /// Правила "color.&lt;маска&gt; = #RRGGBB": цвет униформы тех, кто одет в модель игрока. Маска сравнивается с именем
        /// пресета, nameKey, моделью и объектами над ней в сцене (Building_Merchant_Weapon). Первое совпадение побеждает.
        /// </summary>
        public readonly List<KeyValuePair<Regex, Color>> ColorRules = new List<KeyValuePair<Regex, Color>>();
        /// <summary>Цвет униформы, если правила color.* нет: как игрок не должен выглядеть никто</summary>
        public Color DefaultColor = new Color(0.61f, 0.54f, 0.33f);

        /// <summary>Файлы применяются по порядку: следующий перекрывает предыдущий.</summary>
        public static Config Load(params string[] paths)
        {
            var c = new Config();
            foreach (var p in paths) c.Apply(p);
            return c;
        }

        private void Apply(string path)
        {
            var c = this;
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
            try
            {
                var kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var raw in File.ReadAllLines(path))
                {
                    var line = raw.Trim();
                    if (line.Length == 0 || line[0] == '#' || line[0] == ';') continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim(), val = line.Substring(eq + 1).Trim();
                    if (key.StartsWith("skin.", StringComparison.OrdinalIgnoreCase))
                    {
                        var mask = "^" + Regex.Escape(key.Substring(5)).Replace("\\*", ".*") + "$";
                        c.SkinRules.Add(new KeyValuePair<Regex, string>(
                            new Regex(mask, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), val));
                        continue;
                    }
                    if (key.StartsWith("color.", StringComparison.OrdinalIgnoreCase))
                    {
                        if (ColorUtility.TryParseHtmlString(val, out var col))
                            c.ColorRules.Add(new KeyValuePair<Regex, Color>(new Regex("^" + Regex.Escape(key.Substring(6)).Replace("\\*", ".*") + "$",
                                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), col));
                        else Debug.LogWarning("[DuckovHumanSoldiers] config.ini: непонятный цвет в строке " + line);
                        continue;
                    }
                    kv[key] = val;
                }
                if (kv.TryGetValue("defaultColor", out var dc) && ColorUtility.TryParseHtmlString(dc, out var dcol)) c.DefaultColor = dcol;
                c.Bundle = Str(kv, "bundle", c.Bundle);
                c.Prefab = Str(kv, "prefab", c.Prefab);
                c.Scale = Num(kv, "scale", c.Scale);
                c.OffsetY = Num(kv, "offsetY", c.OffsetY);
                c.OffsetZ = Num(kv, "offsetZ", c.OffsetZ);
                c.Yaw = Num(kv, "yaw", c.Yaw);
                c.ReplaceShader = Bool(kv, "replaceShader", c.ReplaceShader);
                c.AttachWeapon = Bool(kv, "attachWeapon", c.AttachWeapon);
                c.WeaponFollowDuck = Bool(kv, "weaponFollowDuck", c.WeaponFollowDuck);
                c.AimFix = Bool(kv, "aimFix", c.AimFix);
                c.WeaponTwoHand = Bool(kv, "weaponTwoHand", c.WeaponTwoHand);
                c.TacticalSprint = Bool(kv, "tacticalSprint", c.TacticalSprint);
                c.WeaponTwoHandMaxAngle = Num(kv, "weaponTwoHandMaxAngle", c.WeaponTwoHandMaxAngle);
                c.ElbowOut = Num(kv, "elbowOut", c.ElbowOut);
                c.WeaponOffsetX = Num(kv, "weaponOffsetX", c.WeaponOffsetX);
                c.WeaponOffsetY = Num(kv, "weaponOffsetY", c.WeaponOffsetY);
                c.WeaponOffsetZ = Num(kv, "weaponOffsetZ", c.WeaponOffsetZ);
                c.WeaponRotX = Num(kv, "weaponRotX", c.WeaponRotX);
                c.PistolMaxLength = Num(kv, "pistolMaxLength", c.PistolMaxLength);
                c.PistolScale = Num(kv, "pistolScale", c.PistolScale);
                c.MeleeForward = Num(kv, "meleeForward", c.MeleeForward);
                c.MeleeUp = Num(kv, "meleeUp", c.MeleeUp);
                c.MeleeSwingTime = Num(kv, "meleeSwingTime", c.MeleeSwingTime);
                c.BowClips = Bool(kv, "bowClips", c.BowClips);
                c.BowDraw = Num(kv, "bowDraw", c.BowDraw);
                c.BowMaxHeight = Num(kv, "bowMaxHeight", c.BowMaxHeight);
                c.BowHeight = Num(kv, "bowHeight", c.BowHeight);
                c.BowLeftBend = Num(kv, "bowLeftBend", c.BowLeftBend);
                c.BowFaceGap = Num(kv, "bowFaceGap", c.BowFaceGap);
                c.BowBodyGap = Num(kv, "bowBodyGap", c.BowBodyGap);
                c.PistolLeftCurl = Num(kv, "pistolLeftCurl", c.PistolLeftCurl);
                c.PistolLeftThumb = Num(kv, "pistolLeftThumb", c.PistolLeftThumb);
                c.PistolLeftYaw = Num(kv, "pistolLeftYaw", c.PistolLeftYaw);
                c.PistolLeftWristMax = Num(kv, "pistolLeftWristMax", c.PistolLeftWristMax);
                c.PistolLeftElbowDown = Num(kv, "pistolLeftElbowDown", c.PistolLeftElbowDown);
                c.PistolLeftFingersF = Num(kv, "pistolLeftFingersF", c.PistolLeftFingersF);
                c.PistolLeftPalmUp = Num(kv, "pistolLeftPalmUp", c.PistolLeftPalmUp);
                c.PistolLeftF = Num(kv, "pistolLeftF", c.PistolLeftF);
                c.PistolLeftU = Num(kv, "pistolLeftU", c.PistolLeftU);
                c.PistolLeftSide = Num(kv, "pistolLeftSide", c.PistolLeftSide);
                c.RunAnimSpeed = Num(kv, "runAnimSpeed", c.RunAnimSpeed);
                c.PistolPalmAlong = Num(kv, "pistolPalmAlong", c.PistolPalmAlong);
                c.PistolPalmIn = Num(kv, "pistolPalmIn", c.PistolPalmIn);
                c.PistolGripBack = Num(kv, "pistolGripBack", c.PistolGripBack);
                c.PistolGripUp = Num(kv, "pistolGripUp", c.PistolGripUp);
                c.HandsOnGun = Bool(kv, "handsOnGun", c.HandsOnGun);
                c.GripPalmSide = Num(kv, "gripPalmSide", c.GripPalmSide);
                c.ForePalmUp = Num(kv, "forePalmUp", c.ForePalmUp);
                c.ForePalmSide = Num(kv, "forePalmSide", c.ForePalmSide);
                c.ForeFraction = Num(kv, "foreFraction", c.ForeFraction);
                c.ForePalmBelow = Num(kv, "forePalmBelow", c.ForePalmBelow);
                c.ForeMax = Num(kv, "foreMax", c.ForeMax);
                c.MinForend = Num(kv, "minForend", c.MinForend);
                c.GripFingerCurl = Num(kv, "gripFingerCurl", c.GripFingerCurl);
                c.TriggerFingerCurl = Num(kv, "triggerFingerCurl", c.TriggerFingerCurl);
                c.ForeFingerCurl = Num(kv, "foreFingerCurl", c.ForeFingerCurl);
                c.MeleeUpperArm = Num(kv, "meleeUpperArm", c.MeleeUpperArm);
                c.MeleeFlip = Bool(kv, "meleeFlip", c.MeleeFlip);
                c.MeleeWristMax = Num(kv, "meleeWristMax", c.MeleeWristMax);
                c.MeleeForearm = Num(kv, "meleeForearm", c.MeleeForearm);
                c.WeaponRotY = Num(kv, "weaponRotY", c.WeaponRotY);
                c.WeaponRotZ = Num(kv, "weaponRotZ", c.WeaponRotZ);
                c.EnemiesEnabled = Bool(kv, "enemies", c.EnemiesEnabled);
                c.NpcsEnabled = Bool(kv, "npcs", c.NpcsEnabled);
                c.EnemyScale = Num(kv, "enemyScale", c.EnemyScale);
                c.CorpseSeconds = Num(kv, "corpseSeconds", c.CorpseSeconds);
                c.CorpseStays = Bool(kv, "corpseStays", c.CorpseStays);
                c.CarryHang = Bool(kv, "carryHang", c.CarryHang);
                CorpseCarry.Hang = c.CarryHang;
                c.Voices = Bool(kv, "voices", c.Voices);
                c.VoiceCooldown = Num(kv, "voiceCooldown", c.VoiceCooldown);
                c.VoiceChatter = Num(kv, "voiceChatter", c.VoiceChatter);
                c.VoiceVolume = Num(kv, "voiceVolume", c.VoiceVolume);
                c.VoiceLanguage = Str(kv, "voiceLanguage", c.VoiceLanguage).ToLowerInvariant();
                if (kv.TryGetValue("rangeDummyModel", out var rdm)) c.RangeDummyModel = rdm.Trim();
                c.LoadingScreen = Bool(kv, "loadingScreen", c.LoadingScreen);
                c.SkipPrologue = Bool(kv, "skipPrologue", c.SkipPrologue);
                c.HideBaseFaceEditor = Bool(kv, "hideBaseFaceEditor", c.HideBaseFaceEditor);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[DuckovHumanSoldiers] не удалось прочитать " + path + ": " + e.Message);
            }
        }

        /// <summary>Префаб для врага по правилам skin.*: null — правила нет, "none" — не менять.</summary>
        public string ResolveSkin(string presetName, string nameKey)
        {
            foreach (var r in SkinRules)
                if ((presetName != null && r.Key.IsMatch(presetName)) || (nameKey != null && r.Key.IsMatch(nameKey)))
                    return r.Value;
            return null;
        }

        /// <summary>Цвет униформы по правилам color.*; false — правила нет, цвет запасной.</summary>
        public bool ResolveColor(IEnumerable<string> names, out Color color)
        {
            foreach (var r in ColorRules)
                foreach (var n in names)
                    if (!string.IsNullOrEmpty(n) && r.Key.IsMatch(n)) { color = r.Value; return true; }
            color = DefaultColor;
            return false;
        }

        private static string Str(Dictionary<string, string> kv, string k, string d) =>
            kv.TryGetValue(k, out var v) && v.Length > 0 ? v : d;

        private static float Num(Dictionary<string, string> kv, string k, float d) =>
            kv.TryGetValue(k, out var v) && float.TryParse(v.Replace(',', '.'), NumberStyles.Float,
                CultureInfo.InvariantCulture, out var f) ? f : d;

        private static bool Bool(Dictionary<string, string> kv, string k, bool d) =>
            kv.TryGetValue(k, out var v) && bool.TryParse(v, out var b) ? b : d;
    }
}
