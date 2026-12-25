# Разведка: Escape from Duckov, Mac App Store (12.12.2026)

| Что | Результат | Откуда |
| --- | --- | --- |
| Версия игры | 2.3.30 (build 41), `com.bilibili.duckov` | Info.plist |
| Unity | **2022.3.62f2** (7670c08855a9) | Info.plist, globalgamemanagers, Player.log |
| Скриптовый бэкенд | Mono (есть `Managed/*.dll`, `libmonobdwgc-2.0.dylib`) | Contents/Frameworks |
| Архитектура | только arm64 | `file Contents/MacOS/Duckov` |
| Рендер | URP (`Unity.RenderPipelines.Universal.Runtime.dll`) | Managed |
| Шейдеры игры | `SodaCraft/SodaCharacter`, `SodaCraft/SodaLit` в resources.assets | strings |
| Подпись | App Sandbox, без hardened runtime (flags=0x0), без `allow-jit` | codesign |
| Мод-DLL | `Contents/Resources/Data/Managed` (200 сборок), логика в `Assembly-CSharp.dll` | |
| Моды | `Contents/Mods/<имя>/` с `<имя>.dll` + `info.ini`; папка принадлежит root | ls -l |
| Лог | `~/Library/Containers/com.bilibili.duckov/Data/Library/Logs/TeamSoda/Duckov/Player.log` | |

## HarmonyLib в Mac-версии: не работает

Мод ShowQuestsAreaOnMap везёт `0Harmony.dll` 2.4.1. DLL грузится, но каждый патч падает:

```
[QuestSpawnPatcher] 修补 SpawnItemForTask.SpawnItem 失败: Invalid function
[QuestSpawnPatcher] 修补 SpawnPrefabForTask.Spawn (Prefix) 失败: Invalid function
[QuestSpawnPatcher] 修补 Object.Instantiate 失败: Invalid function
```

То есть сборка Harmony загружается, а детуры на arm64 Mono не ставятся. Вывод: всё, что держится на
Harmony-патчах (в том числе DuckovCustomModel), здесь работать не будет или будет частично. Проверка DCM
вживую пока не делалась.

## Решение

Свой мод **DuckovHumanSoldiers** по схеме SVLeopard (события + reflection, без Harmony), код написан заново
(у SVLeopard нет лицензии). Все используемые члены игры есть в `Assembly-CSharp.dll`, мод собирается против
DLL из Mac-версии:

- `CharacterMainControl.Main`, `.characterModel`, `.movementControl.Moving/Running`, `.Dashing`, `.Velocity`,
  `.IsInAdsInput`, `.CurrentHoldItemAgent`, `.ChangeHoldItem`
- события `OnHoldAgentChanged`, `OnTriggerInputUpdateEvent`, `OnActionStartEvent`, `OnAttackEvent`
- приватное поле `CharacterModel.rightHandSocket` (reflection) для оружия в руке солдата
