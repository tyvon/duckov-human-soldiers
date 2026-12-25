# Заметки для разработки

Мод заменяет утку-игрока на модель солдата из AssetBundle. Работает без Harmony, потому что в Mac-версии
Harmony-патчи не применяются (см. [docs/RECON.md](RECON.md)).

## Чего нет в репозитории

- Модели и анимаций Mixamo (Swat, Rifle 8-Way Locomotion Pack): скачайте их сами с mixamo.com
  (FBX for Unity, 30 fps) и положите в `art/mixamo/character/` и `art/mixamo/animations/`,
  затем скопируйте в `unity/Assets/Art/Mixamo/` (персонаж как `Character/Swat.fbx`).
- Собранного бандла `soldier`, DLL мода и DLL игры: всё собирается локально (см. ниже).

Нужны: Escape from Duckov (Mac App Store), Unity 2022.3.62f2, .NET SDK.

## Структура

| Путь | Что |
| --- | --- |
| `src/DuckovHumanSoldiers/` | DLL мода (netstandard2.1), `info.ini`, `config.ini` |
| `unity/` | Unity-проект для модели и бандла (Unity 2022.3.62f2, URP) |
| `scripts/deploy.sh` | сборка DLL + установка в `Duckov.app/Contents/Mods/DuckovHumanSoldiers` Steam-версии (другая копия игры: `DUCKOV_APP=путь`) |
| `scripts/build-bundle.sh` | сборка бандла `soldier` под StandaloneOSX из терминала |
| `scripts/log.sh` | строки мода из Player.log (`-f` — следить) |

## Что ждёт мод от бандла

- файл `soldier` рядом с DLL, внутри префаб `CharacterSoldier`;
- `Animator` (Humanoid, Apply Root Motion выкл.) с контроллером;
- объект `RightHandLocator` под костью правой руки: туда переедет игровое оружие.

Параметры аниматора (необязательные, лишние можно не заводить):

| Параметр | Тип | Значение |
| --- | --- | --- |
| `Speed` | float | скорость персонажа, м/с |
| `MoveX`, `MoveZ` | float | скорость в осях модели, м/с (вбок / вперёд), для 8-way blend tree |
| `Moving`, `Running` | bool | идёт / бежит |
| `Aiming` | bool | ПКМ, стрельба или 0,3 с после неё |
| `Firing` | bool | зажат курок (не для ближнего боя) |
| `Dashing` | bool | перекат |
| `HandType` | int | `HandheldAnimationType` предмета в руках, -1 пусто |

Стейты базового слоя, которые мод запускает по имени: `Dash`, `Reload`, `Melee`.

## Настройки

Рост солдата и положение оружия задаются только в `config.ini` (`scale`, `weaponOffset*`, `weaponRot*`). Файл читается при запуске игры.

## Новая игра

При `skipPrologue = true` в `config.ini` новая игра после видеозаставки про планету сразу начинается с пробуждения
в тюрьме: без бегущей утки и комнаты, где настраивают лицо. `false` — обычное начало.
Уже начатые игры не затрагиваются.

При `hideBaseFaceEditor = true` умывальник в комнате на базе остаётся просто мебелью: без значка, подсказки
и смены внешности. `false` — как в игре.

## Враги

Врагов-уток мод тоже меняет на людей (`enemies = true`). Модель выбирается правилами
`skin.<маска пресета> = <префаб>` в `config.ini`; `none` — не менять. Питомцы и союзники игрока,
животные, пауки, дроны и транспорт не трогаются. При гибели солдат играет анимацию смерти
и остаётся лежать вместо «жареной утки»: это тело и есть коробка с лутом (`corpseStays`).

Вместо кряканья враги говорят живыми бандитскими фразами. Язык берётся из настроек игры (`voiceLanguage = auto`):
русские фразы лежат в `voices-ru/`, английские — в `voices/`. Внутри папки `<группа>/<ключ>`,
где группа — `bandit` (обычные враги), `prison` (тюремщики), `boss` (боссы), а ключ — `surprise`
(заметил игрока), `normal` (болтовня, перезарядка), `death`. Нет набора у группы — играет `bandit`.
Фразы в `src/DuckovHumanSoldiers/voices/phrases.txt`, озвучка — нейросеть Chatterbox у себя на Mac:
`scripts/make-voices-ai.sh` (первый запуск ставит окружение в `tools/tts`, около 3 ГБ). Свои записи
можно положить в те же папки. Старые военные записи лежат в `art/voices-military`.

## Сборка модели и бандла

Модели врагов: `scripts/add-character.sh ~/Downloads/<файл>.fbx <Имя>` (Mixamo, FBX for Unity, T-pose,
со скином). `<Имя>` — имя префаба, на которое ссылаются правила `skin.*` в `config.ini`
(Scav, ScavElite, ScavRage, Brute, PMC, Raider, Prisoner, Guard, Boss, Killa, Tagilla, Zombie, ZombieBig, ZombieRange, ZombieBomber, ZombieSnow, PMCLeader, PatoChapo, PrisonBoss).
Анимации общие для всех моделей. Если у модели нет костей пальцев (так было у Tagilla), их добавляет
`scripts/blender/add-fingers.py`: без них кисть не сжимается на рукояти. Нет модели для правила — враг получает солдата игрока.

Файлы Mixamo лежат в `art/mixamo/` (не в git), их копии в `unity/Assets/Art/Mixamo/` (Swat.fbx + клипы).

```sh
scripts/build-bundle.sh --setup   # импорт Humanoid, контроллер, префаб + бандл
scripts/build-bundle.sh           # только пересобрать бандл
```

## Сборка мода

```sh
scripts/deploy.sh --no-install   # только собрать в dist/
scripts/deploy.sh                # собрать и установить в Steam-версию
```

## Лицензия

Код мода — [MIT](../LICENSE). Голоса врагов — CC-BY 3.0, автор kurt (см. [CREDITS.md](../CREDITS.md)). Модели и анимации Mixamo в репозиторий не входят и распространяются по условиям Adobe.
