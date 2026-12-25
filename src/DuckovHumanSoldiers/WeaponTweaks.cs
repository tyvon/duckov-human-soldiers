namespace DuckovHumanSoldiers
{
    /// <summary>
    /// Подгонка отдельных моделей оружия в руках солдата.
    /// Ключ — начало имени предмета (Item.name, как в логе: PST_PM_Normal, AR_DTMDR556_Normal…).
    /// Scale — размер (к обычному; у пистолетов ещё ×pistolScale), Forward/Up/Right — сдвиг, м,
    /// в осях персонажа, Pose — как держать: Auto (по длине), Pistol, Rifle.
    /// </summary>
    internal static class WeaponTweaks
    {
        public enum PoseKind { Auto, Pistol, Rifle, Shoulder } // Shoulder — на плече, руки как в анимации (без подтягивания к оружию)

        public struct Tweak
        {
            public string Prefix;
            public float Scale, Forward, Up, Right;
            public PoseKind Pose;
            // Хват (м, в осях ствола от начала модели): правая ладонь (GripF/GripU; у пистолета — где рукоять, вместо расчёта по габаритам), левая (ForeF — от рукояти
            // вперёд, 0 — по умолчанию; ForeU — добавка вверх)
            public float GripF, GripU, ForeF, ForeU;
            public float Out; // холодное: на сколько рукоять выдвинута вперёд из кулака, м
            public bool Crooked; // кривая рукоять (посох): у хвата она далеко от оси предмета, ладонь идёт за ней без ограничения 4 см
            public bool Middle; // холодное: держать за начало модели (гриф гантели посередине), не у нижнего конца
            public bool ThumbSide; // толстая рукоять: большой палец сбоку неё, иначе проходит насквозь
            public float RestF, RestU; // холодное: куда смотрит в покое, вперёд/вверх (0 и 0 — как всё холодное)
            public bool Rings; // кастет: пальцы продеты в кольца (MeleeGrip.PlaceRings)
            public bool EdgeBack; // холодное оружие: режущая кромка со стороны −Z модели (у большинства +Z)
            public Tweak(string prefix, float scale = 1f, PoseKind pose = PoseKind.Auto, float forward = 0f, float up = 0f, float right = 0f,
                         float gripF = 0f, float gripU = 0f, float foreF = 0f, float foreU = 0f, bool edgeBack = false, bool rings = false, float outward = 0f, bool middle = false, float restF = 0f, float restU = 0f, bool thumbSide = false, bool crooked = false)
            { Prefix = prefix; Scale = scale; Pose = pose; Forward = forward; Up = up; Right = right; GripF = gripF; GripU = gripU; ForeF = foreF; ForeU = foreU; EdgeBack = edgeBack; Rings = rings; Out = outward; Middle = middle; RestF = restF; RestU = restU; ThumbSide = thumbSide; Crooked = crooked; }
        }

        private static readonly Tweak[] All =
        {
            // Буллпапы и АШ-12 крупнее остальных автоматов рядом с солдатом (Стан, 18.12)
            // «Особый StG-77A3» — заглушка игры из белых кубов, 157 см: теперь 92, как обычный AUG в руках. Рукоять у неё
            // сзади и ниже начала модели. Раньше общего "AR_AUGA" (Стан, 24.12)
            new Tweak("AR_AUGA3_Quest", 0.585f, PoseKind.Rifle, forward: 0.08f, gripF: -0.1f, gripU: -0.07f),
            // Водяной бомбомёт: 82 × 66 см, бак закрывал лицо, левая рука висела в воздухе. Теперь 53 см, ствол у груди,
            // левая под стволом (Стан, 24.12)
            new Tweak("RKT_WaterGun", 0.65f, PoseKind.Rifle, up: -0.14f, gripU: 0.01f, foreF: 0.115f, foreU: 0.005f),
            // Заготовка автомата из самой игры: размер верный (80 см), левая рука висела впереди ствола (Стан, 24.12)
            new Tweak("1_Rifle-A_template", foreF: 0.25f),
            new Tweak("AR_DTMDR", 0.85f), new Tweak("BR_DTMDR", 0.85f), new Tweak("AR_AUGA", 0.85f), new Tweak("MAG_ASh12", 0.85f),
            new Tweak("AR_MCXSpear", 0.85f), // 1.32 м — крупнее остальных (Стан, 18.12)
            new Tweak("Sniper_Balett", 0.8f), // 1.76 м (Стан, 18.12)
            new Tweak("BR_SKS", 0.85f), // 1.32 м (Стан, 18.12)
            new Tweak("SHT_TOZ66", 0.82f), // двустволка и огненная (Стан, 18.12)
            // Фантастические пистолеты и MP-7: модель длиннее обычного пистолета, а держать — как пистолет (Стан, 18.12)
            new Tweak("Energy_CubeGun", pose: PoseKind.Pistol), new Tweak("NM_NMGun", pose: PoseKind.Pistol),
            new Tweak("SHT_StormBoss", 0.8f, PoseKind.Pistol), new Tweak("MG_StormBoss", 0.8f, PoseKind.Pistol), new Tweak("PST_StormBoss", 0.8f),
            // По фото ⌥9: пушка босса «Шторм» (космос) огромная. «Космическому Глику» подъём на 10 см больше не нужен:
            // рукоять теперь ищется по модели, и он висел над кулаком (Стан, 22.12)
            // РПГ лежит на плече, руки как в анимации: с подтягиванием рук к оружию правая выгибалась вперёд (Стан, 18.12)
            new Tweak("Rocket_", pose: PoseKind.Shoulder),
            // Кукурузный дробовик: початок толщиной 35 см закрывал лицо; курок с рукоятью под початком —
            // держать как пистолет (Стан, 18.12). Начало модели почти на рукояти, рукоять чуть ниже и впереди
            // Огненный «растительный» дробовик — обычная модель MP-155, не початок: держать как дробовик (Стан, 23.12, №11)
            new Tweak("Plant_SHT_Fire", pose: PoseKind.Rifle),
            new Tweak("Plant_SHT", 0.75f, PoseKind.Pistol, gripF: 0.03f, gripU: -0.05f),
            // «Космический Глик»: вокруг модели эффекты, по габаритам выходит 1.69 м, и рукоять не находилась —
            // ставим её как у обычного Глика (по логу: рукоять в 6 см позади и 3 см выше начала модели), Стан 22.12
            new Tweak("PST_Glick_Space", pose: PoseKind.Pistol, gripF: -0.06f, gripU: 0.03f), new Tweak("EGun_StormBoss_5_Space", 0.6f),
            new Tweak("BR_Storm_Space", 0.7f, PoseKind.Pistol), new Tweak("SMG_ArcadeGun", pose: PoseKind.Pistol),
            new Tweak("S_MP7", pose: PoseKind.Pistol), new Tweak("SMG_MP7", pose: PoseKind.Pistol), new Tweak("Poop_", pose: PoseKind.Pistol),
            // Холодное оружие. Топор был почти в полроста солдата (Стан, 19.12)
            new Tweak("SmallAxe", 0.65f),
            // Кромка с другой стороны, чем у топоров и тесаков (по фото 18.12); у удочек так катушка снизу
            // Ножи были 70–112 см, почти с руку. Теперь около 36,5 см, лезвие выдвинуто из кулака; кастет 31 см, кольца по пальцам (Стан, 23.12)
            new Tweak("Knife_01", 0.48f, edgeBack: true, outward: 0.025f), new Tweak("Knife_02", 0.465f, edgeBack: true, outward: 0.025f),
            new Tweak("Knife_03", 0.44f, edgeBack: true, rings: true),
            new Tweak("Knife_04", 0.48f, outward: 0.03f), new Tweak("Knife_06", 0.55f, outward: -0.02f), new Tweak("Knife_07", 0.44f, outward: 0.025f),
            // Кукри и разделочный — мачете (~62 см), тесак чуть крупнее ножей (~44 см) (Стан, 23.12)
            new Tweak("PigKnife", 0.58f, outward: -0.03f), new Tweak("ButcherKnife", 0.405f, outward: 0.015f),
            // Золотая гантель была 114 см, и кулак сидел внутри нижнего блока: теперь кулак посередине грифа (Стан, 23.12)
            new Tweak("GoldDumbbell", 0.42f, middle: true, outward: 0.012f, restF: 0.15f, restU: 1f),
            // Штанга врага из грязи — как золотая гантель; заготовка разделочного ножа — как сам нож (Стан, 24.12)
            new Tweak("BarbedWire_NPC", 0.42f, middle: true, outward: 0.012f, restF: 0.15f, restU: 1f),
            new Tweak("0_MeleeWeapon_Template", 0.58f, outward: -0.03f),
            // Инструменты были 73–94 см: большой молот ~52, ключи ~38 и ~47, молоток ~45, монтировка (была 111) ~62 см (Стан, 23.12).
            // "Wrench" — начало имён и других ключей, поэтому последним
            new Tweak("HammerL", 0.55f, outward: 0.03f, thumbSide: true), new Tweak("HammerS", 0.61f, thumbSide: true),
            new Tweak("Wrench03", 0.56f, outward: -0.02f), new Tweak("Wrench02", 0.53f), new Tweak("Wrench", 0.53f, outward: 0.015f),
            new Tweak("FishingRod", edgeBack: true),
            new Tweak("Wand", crooked: true),
            new Tweak("NailBat", 0.85f), // биты чуть-чуть меньше: 146 → 124 см, 129 → 109 см (Стан, 24.12)
            new Tweak("Bat", 0.85f),
            new Tweak("Axe", 0.85f), // 143 → 122 см
            new Tweak("EnemyGun_", 0.85f), // парные пушки (TwinGuns)
            new Tweak("VehicleGun_", 0.85f),
            new Tweak("ElecStick", 0.74f), // 122 → 90 см, как полицейская (Стан, 24.12)
            new Tweak("PoliceStick", 0.75f), // 120 → 90 см (Стан, 24.12: «чуть уменьшить»)
        };

        public static Tweak For(string itemName)
        {
            if (!string.IsNullOrEmpty(itemName))
                foreach (var t in All)
                    if (itemName.StartsWith(t.Prefix)) return t;
            return new Tweak(null);
        }
    }
}
