# Credits

The [MIT licence](LICENSE) covers the code of this mod only. The materials below belong to their authors.

## Voices

**Death screams**, `src/DuckovHumanSoldiers/voices/bandit/death/voicebosch_*.wav`: [DEATH SOUNDS (Male) - Audio Pack](https://opengameart.org/content/death-sounds-male-audio-pack) by **VoiceBosch** (OpenGameArt), [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/).
Changes: mixed down to mono, 16-bit, 44.1 kHz, and levelled. These files are shared under the same CC BY-SA 4.0 licence.

**Spoken lines**, `src/DuckovHumanSoldiers/voices/*/*/ai_*.wav`: generated locally with [Chatterbox](https://github.com/resemble-ai/chatterbox) (Resemble AI, MIT licence). Some of the voices take their timbre from the recordings by kurt listed below. The files carry the inaudible Perth watermark that Chatterbox adds.

**Earlier enemy voices**, `art/voices-military/*/human_*.wav`: parts of [Soldier Voice Acting](https://opengameart.org/content/soldier-voice-acting) by **kurt** (OpenGameArt, 2011), [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/).
Changes: `battlecries.ogg` and `wounded.ogg` were cut into separate lines, mixed down to mono 44.1 kHz and levelled. Two lines from `battlecries.ogg` are not used.

## Models from Sketchfab

All of them are under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/).

| Used for | Model | Author |
| --- | --- | --- |
| Scavengers | [Russian Soldier](https://sketchfab.com/3d-models/russian-soldier-e9aa211b67264dc086af1d2f4d4e3d84) | doctortex |
| Elite scavengers | [Character (Type Tactical Man 1)](https://sketchfab.com/3d-models/character-type-tactical-man-1-7c3df60ec3cd4477a3dd365e0cf2acc2) | LokitoBlu |
| Spare model for the raging scavenger (in the bundle, not used by default) | [Ukrainian Soldier](https://sketchfab.com/3d-models/ukrainian-soldier-94f74f6bdd994733a8a40c7ff088e12f) | doctortex |
| Winter enemies and snow bosses | [Soldier](https://sketchfab.com/3d-models/soldier-b3da5a50991d4bf5bc3ff92d066c1871) | doctortex |
| Prison guards | [riot police](https://sketchfab.com/3d-models/riot-police-fb4969d0c26a4e05a47929d490ff2ead) | 1az110 |
| Prison warden | [Generic Male Officer Rig Pro](https://sketchfab.com/3d-models/generic-male-officer-rig-pro-61f85c18472f41faa5b6eecf98a3eaf9) | silran666 |
| Boss escorts | [FSB Operator](https://sketchfab.com/3d-models/fsb-operator-43a561e941704eefb1ab0614be4f0049) | jeandiz |
| Commanders (including the Security Captain and Pato Chapo) | [S.W.A.T. Operator 4k Followers Special Remaster](https://sketchfab.com/3d-models/swat-operator-4k-followers-special-remaster-f6923917c8014578b1c1cb2b4c249268) | jeandiz |
| Killa | [Speznaz1K](https://sketchfab.com/3d-models/speznaz1k-e92cf8059df143f4b41d90bc751b5605) | sanyaork |
| Tagilla | [Radium Raider - Breaker](https://sketchfab.com/3d-models/radium-raider-breaker-eab7714de6d9488cafe6bfba15a1349b) | EveBatStudios |
| Storm bosses | [Rigged for UE4/UE5 Exoskeleton](https://sketchfab.com/3d-models/rigged-for-ue4ue5-exoskeleton-free-c0efb57e2fa940179ebaa58dcb9d0fa7) | Andywoodhead |
| Laboratory bosses | [Low Poly Hazmat Soldier](https://sketchfab.com/3d-models/low-poly-hazmat-soldier-edacc7f2e525461fbcfcc4dd6045be18) | zach.kolman |

Two of these models include parts by other authors, as named on their Sketchfab pages:

- **S.W.A.T. Operator** by jeandiz (SpatialNeglect): [gloves](https://skfb.ly/6TICP) by bobeer, [night vision goggles](https://skfb.ly/6XssB) by VassKacsoHunor, [helmet](https://skfb.ly/JEny) by Simon Coenen, [uniform](https://skfb.ly/6VM8q) by Bzovius, [boots](https://blendswap.com/blend/18191) by Albin, [balaclava](https://skfb.ly/6R8CW) by Shedmon.
- **FSB Operator** by jeandiz (SpatialNeglect): clothing by ErhanMatur, Bzovius, SrGeneroso, shedmon, Albin and Mayess.

Changes to all of these models: weapons and props removed, bones renamed to match Mixamo, converted to metres and placed on the floor, textures reduced to 2048 px. LokitoBlu's model was converted from OBJ, with its textures reconnected and saved as JPEG and a skeleton added in Mixamo. The flag patch on its helmet was painted over. Hand bones were added to the Killa model. The Tagilla, storm boss, boss escort and commander models have fewer polygons. The script is `scripts/blender/convert-sketchfab-glb.py`.

## Mixamo

The other models and the animations come from [Mixamo](https://www.mixamo.com) (Adobe). They are not in this repository: download them with your own account.
