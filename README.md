
# Duckov Human Soldiers

**A total human conversion for Escape from Duckov. Every duck becomes a person: you, your enemies, the bosses, the traders, even the soldier running across the loading screen.**

[Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3863053835) · [Download](../../releases) · [Report a bug](../../issues)

![Duckov Human Soldiers](docs/images/banner.jpg)

It started as a single soldier skin for the player. Then one human among ducks looked wrong, so the enemies changed too. Then their weapons, their voices, their deaths and the people at the base. The game underneath is the same Duckov: the same maps, quests, loot and damage. Only the ducks are gone.

## Contents

- [What it changes](#what-it-changes)
- [What stays the same](#what-stays-the-same)
- [Installation](#installation)
- [Settings](#settings)
- [Compatibility](#compatibility)
- [FAQ](#faq)
- [Reporting a bug](#reporting-a-bug)
- [For developers](#for-developers)
- [Credits and licences](#credits-and-licences)
- [Coming next](#coming-next-duckov-military-vehicles)

## What it changes

![The player in a firefight with scavengers](docs/images/firefight-topdown.jpg)

### The player

You play as a fully equipped soldier with human walking, running, aiming, reloading, dodging and melee animations. With a firearm he sprints holding it in both hands. Shots and the laser go through the crosshair, although a human holds the weapon higher than a duck does.

### Enemies and bosses

More than 20 character models, assigned by enemy type:

| Group | Look |
| --- | --- |
| Scavengers | Regular, elite and raging scavengers, each with their own model |
| PMCs and raiders | Separate models for each |
| Prison | Riot guards and a uniformed warden |
| Snow areas | Winter soldiers |
| Zombies | Five kinds: regular, big, ranged, exploding and snow |
| Named bosses | Killa and Tagilla have their own models, and so do the commanders |
| Storm bosses | Exoskeletons |
| Laboratory bosses | Hazmat suits |
| Boss escorts | Their own operator model |

The remaining bosses share one heavily armoured model.

### Traders and quest givers

Everyone at the base is human too. Each main trader and quest giver wears a uniform in their own colour, so you can tell them apart from a distance and nobody is confused with you.

![The weapon trader in a red uniform](docs/images/merchant.jpg)

### Weapons and items in hand

Duck wings and human hands hold things differently, so the grips were redone:

- **Firearms** are held in two hands, with separate poses for pistols and long guns.
- **All 4 bows** have an archer's pose. The string is drawn to the chin and released with the shot. The compound bow keeps its own string, because the game's model does not allow it to move.
- **Melee weapons** sit in the fist, and the whole arm makes the swing.
- **17 grenades and 95 consumables** are sized for a human hand. The throwing line starts at the palm.
- **Boss weapons**, such as paired guns and the magic arm, are fitted to a human body.

### Voices instead of quacking

- Enemies speak when they notice you, during a fight and when they die.
- Scavengers, prison guards and bosses have separate sets of lines.
- English and Russian are included. The mod follows the game language, or you can choose one yourself.

### Death and bodies

Enemies fall with a death animation, and the body stays on the ground. You loot the body itself instead of a roast duck. A body you carry hangs over your shoulder.

### Loading screens and the start of a new game

- The running duck on the loading screens is now the soldier, and the stretcher scene has people in it as well.
- A new game goes from the opening video straight to waking up in prison. The duck intro and the face editor are skipped, because a human has no use for a beak. You can switch both back on.

## What stays the same

- Damage, health, loot, quests and maps.
- Mushrooms, animals, pets, drones and vehicles.
- The arcade machine boss. It was never a duck.

## Installation

### Steam (recommended)

1. Open the [Workshop page](https://steamcommunity.com/sharedfiles/filedetails/?id=3863053835) and press **Subscribe**.
2. Start the game and open **Mods** in the main menu.
3. Turn on **Duckov Human Soldiers** and load your save.

Steam downloads updates by itself.

### One command from GitHub

Use this for the Mac App Store version, which has no Workshop, or if you prefer to install without Steam. The command downloads the latest release, finds the game and copies the mod into its `Mods` folder. Run the same command again to update.

**macOS** (Steam or App Store): open Terminal and paste

```sh
curl -fsSL https://raw.githubusercontent.com/tyvon/duckov-human-soldiers/main/install.sh | bash
```

macOS may ask for your password, because the App Store version keeps its files protected. If it still refuses, allow your terminal under **System Settings > Privacy & Security > App Management** and run the command again.

**Windows** (Steam): open PowerShell and paste

```powershell
irm https://raw.githubusercontent.com/tyvon/duckov-human-soldiers/main/install.ps1 | iex
```

Then start the game, open **Mods** and turn on **Duckov Human Soldiers**.

You can read both scripts before running them: [install.sh](install.sh), [install.ps1](install.ps1). They change only the `DuckovHumanSoldiers` folder. If you edited `config.ini`, your version is kept beside the new one as `config.old.ini`.

Do not combine this with a Workshop subscription, or the game will see the mod twice.

### By hand

1. Download `DuckovHumanSoldiers.zip` from [Releases](../../releases/latest) and unpack it.
2. Copy the `DuckovHumanSoldiers` folder into the game's `Mods` folder. Create that folder if it is missing.
   - Windows: `Escape from Duckov\Duckov_Data\Mods`
   - macOS: right-click `Duckov.app`, choose **Show Package Contents**, then `Contents/Mods`
3. Turn the mod on in the game's **Mods** menu.

An App Store update of the game may remove the folder. If the mod disappears, install it again.

### Build it from source

See [For developers](#for-developers).

### Removing the mod

Turn it off in the **Mods** menu, then unsubscribe or run the uninstall command.

```sh
# macOS
curl -fsSL https://raw.githubusercontent.com/tyvon/duckov-human-soldiers/main/install.sh | bash -s -- --uninstall
```

```powershell
# Windows
$env:DHS_UNINSTALL=1; irm https://raw.githubusercontent.com/tyvon/duckov-human-soldiers/main/install.ps1 | iex
```

The ducks come back. If you started a new game with the mod, the skipped intro stays skipped in that save.

## Settings

Open `config.ini` in the mod folder with any text editor and restart the game after a change. An update may overwrite the file, so keep a copy of your changes.

| Setting | Default | What it does |
| --- | --- | --- |
| `enemies` | `true` | Replace enemy ducks |
| `npcs` | `true` | Replace traders and quest givers who stand at the base |
| `scale` | `1.25` | Player height |
| `enemyScale` | `1.25` | Enemy height |
| `voices` | `true` | Human voices. The duck sounds are muted either way |
| `voiceLanguage` | `auto` | `auto`, `en` or `ru` |
| `voiceVolume` | `3` | Voice loudness, where 1 is the original recording |
| `voiceChatter` | `0.5` | Share of casual lines that are spoken, from 0 to 1 |
| `voiceCooldown` | `4` | Minimum seconds between two lines from one enemy |
| `corpseStays` | `true` | Keep the body on the ground as the loot container |
| `carryHang` | `true` | A carried body hangs over the shoulder |
| `tacticalSprint` | `true` | Sprint with the weapon held in both hands |
| `loadingScreen` | `true` | Soldier on the loading screens |
| `skipPrologue` | `true` | Skip the duck intro in a new game |
| `hideBaseFaceEditor` | `true` | Disable the appearance editor at the base washbasin |

### Choose who wears what

Each rule links an enemy to a model. `*` stands for any characters, and the first matching rule wins:

```ini
# Every raider gets the PMC model
skin.EnemyPreset_*Raider = PMC

# Leave this enemy as the game made it
skin.EnemyPreset_Boss_Killa* = none
```

<details>
<summary>All model names</summary>

`CharacterSoldier` (the player), `Scav`, `ScavElite`, `ScavRage`, `Brute`, `PMC`, `Raider`, `Winter`, `Guard`, `Prisoner`, `PrisonGuard`, `PrisonBoss`, `Boss`, `Commander`, `Killa`, `Tagilla`, `StormBoss`, `LabBoss`, `Zombie`, `ZombieBig`, `ZombieRange`, `ZombieBomber`, `ZombieSnow`

</details>

Uniform colours work the same way:

```ini
color.EnemyPreset_*_Jeff = #34508A
defaultColor = #B09A70
```

### Use your own voices

Put `.wav`, `.mp3`, `.ogg` or `.aiff` files into `voices/<group>/<event>/` for English or `voices-ru/<group>/<event>/` for Russian.

- Groups: `bandit`, `prison`, `boss`
- Events: `surprise` (noticed you), `normal` (chatter and reloading), `death`

If a group has no files for an event, the `bandit` lines are used.

## Compatibility

| | Status |
| --- | --- |
| Game version | Built for 2.3.30 |
| macOS, Apple silicon | Tested on 2.3.30, App Store and Steam versions |
| Windows | Not tested yet |
| Harmony | Not needed |
| Other character model mods | Likely to conflict. Use one at a time |
| Weapon mods | New weapons get a general grip and may sit slightly off |

## FAQ

**Does it make the game easier?**
It is not meant to. Damage, health and loot are the game's own.

**Can I add it to an existing save?**
Yes. The skipped intro only affects new games.

**Can I keep my duck and change only the enemies?**
Not at the moment. The reverse works: set `enemies = false` and `npcs = false`.

**Why do some bosses look the same?**
They share one armoured model for now. You can assign another one in `config.ini`.

**A duck flashed for a moment. Is that a bug?**
Yes. Please report where you saw it.

## Reporting a bug

[Open an issue](../../issues/new) and include:

1. Windows or Mac, Steam or App Store, and the game version.
2. Where it happened and what you were holding.
3. A screenshot or a short video.
4. Your list of other mods.
5. The `Player.log` file. On the Mac App Store version it is in `~/Library/Containers/com.bilibili.duckov/Data/Library/Logs/TeamSoda/Duckov/`.

## For developers

The mod is written in C# for `netstandard2.1`. It does not use Harmony, because Harmony patches fail on the arm64 Mac version of the game. It works through game events, reflection and changes to objects in memory.

| Path | Contents |
| --- | --- |
| `src/DuckovHumanSoldiers/` | Mod code, `info.ini`, `config.ini`, voices |
| `unity/` | Unity 2022.3.62f2 project that builds the model bundle |
| `scripts/` | Build, install and voice scripts |
| `docs/` | Notes on development and on how the game works (in Russian) |

Where to look in the code:

| File | Responsibility |
| --- | --- |
| `ModBehaviour.cs` | Start and stop, finding characters, choosing models |
| `CharacterBeacon.cs`, `DuckCloak.cs` | Replacing a duck before it is drawn |
| `SkinController.cs` | The human on one character: animation, weapon, death |
| `NpcSkin.cs`, `UniformPaint.cs` | Traders, quest givers and their colours |
| `HandsOnGun.cs`, `MeleeGrip.cs`, `ItemGrip.cs`, `IconGrip.cs` | Hands on weapons and items |
| `Voices.cs` | Muting the quack and playing voice lines |
| `LoadingScreenSkin.cs`, `NewGameSkip.cs` | Loading screens and the start of a new game |

### Building

You need the game, the .NET SDK and Unity 2022.3.62f2.

```sh
git clone https://github.com/tyvon/duckov-human-soldiers.git
cd duckov-human-soldiers
scripts/build-bundle.sh --setup   # import models, create prefabs, build the bundle
scripts/deploy.sh --no-install    # build the mod into dist/
scripts/deploy.sh                 # build and install (Steam version on macOS; another copy: DUCKOV_APP=path)
```

The repository has no source models or animations. Mixamo does not allow its raw files to be redistributed, so download them from [mixamo.com](https://www.mixamo.com) with your own account. The Sketchfab models are linked in [CREDITS.md](CREDITS.md). To work only on the code, take the ready bundle from Releases.

### For other mods

`DuckovHumanSoldiers.ModBehaviour.ForceSkin(character, "PMC")` puts a chosen model on a character. Call it through reflection, so your mod still works without this one.

Pull requests are welcome. For a large change, please open an issue first.

## Credits and licences

- **Code:** [MIT](LICENSE).
- **Characters and animations:** [Mixamo](https://www.mixamo.com) by Adobe, under Adobe's terms.
- **Sketchfab models, CC BY 4.0, adapted for the game:** doctortex, LokitoBlu, 1az110, silran666, jeandiz, sanyaork, EveBatStudios, Andywoodhead, zach.kolman.
- **Voices:** death screams by VoiceBosch (CC BY-SA 4.0), voice samples by kurt (CC BY 3.0).

Links and the list of changes are in [CREDITS.md](CREDITS.md). The MIT licence covers the code only, not the models or the voices.

**AI-generated content:** most of the spoken lines were made with the [Chatterbox](https://github.com/resemble-ai/chatterbox) speech model. The death screams are real recordings, apart from one Russian line. The icon and banner were made with AI in Adobe Firefly.

This is a fan project. It is not affiliated with or endorsed by Team Soda or bilibili.

## Coming next: Duckov Military Vehicles

We are working on another mod. **Duckov Military Vehicles** will bring tanks and other military vehicles to the maps. It will be a separate mod with its own page.
