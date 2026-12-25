using System.Collections.Generic;
using Duckov.Utilities;
using UnityEngine;

namespace DuckovHumanSoldiers
{
    /// <summary>
    /// Маячок на персонаже: сообщает о нём в момент появления. Висит на общей заготовке персонажа
    /// (в памяти игры, файлы не меняются), поэтому есть у каждого нового врага с первого мгновения,
    /// и утку успеваем заменить до отрисовки. Искать персонажей по всей сцене каждый кадр слишком дорого.
    /// </summary>
    internal sealed class CharacterBeacon : MonoBehaviour
    {
        /// <summary>Включённые сейчас персонажи</summary>
        public static readonly List<CharacterBeacon> Live = new List<CharacterBeacon>();

        private static CharacterBeacon onPrefab;

        public CharacterMainControl Character { get; private set; }

        private void Awake() => Character = GetComponent<CharacterMainControl>();
        private void OnEnable() => Live.Add(this);
        private void OnDisable() => Live.Remove(this);

        public static void Ensure(CharacterMainControl ch)
        {
            if (ch != null && ch.GetComponent<CharacterBeacon>() == null) ch.gameObject.AddComponent<CharacterBeacon>();
        }

        public static void PutOnPrefab()
        {
            if (onPrefab != null) return;
            var prefab = GameplayDataSettings.Prefabs != null ? GameplayDataSettings.Prefabs.CharacterPrefab : null;
            if (prefab == null) return;
            onPrefab = prefab.GetComponent<CharacterBeacon>();
            if (onPrefab == null) onPrefab = prefab.gameObject.AddComponent<CharacterBeacon>();
            Live.Remove(onPrefab); // сама заготовка не персонаж
        }

        public static void RemoveFromPrefab()
        {
            if (onPrefab != null) DestroyImmediate(onPrefab, true);
            onPrefab = null;
        }
    }
}
