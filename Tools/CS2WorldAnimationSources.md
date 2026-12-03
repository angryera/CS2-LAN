# Official third-person animation sources

`Build-CS2BotAnimationCatalog.py` is the checked inventory for the animated
Leet and SAS agents. Every source path in `CS2BotAnimationCatalog.json` must
exist in the local official `pak01_dir.vpk` index before the catalog is written.
The catalog deliberately names each resource rather than finding a clip by a
loose filename match. The primary archive in this workspace is
`.local/dust2-complete/game/csgo/pak01_dir.vpk`; its animation data is in the
matching `pak01_473.vpk` chunk.

## Generated resources

The two Unity resources are
`UnityProject/Assets/Resources/Agents/Animated/Leet/animated.gltf` and
`UnityProject/Assets/Resources/Agents/Animated/SAS/animated.gltf`. Their
character model sources are, respectively,
`agents/models/tm_leet/tm_leet_varianta.vmdl_c` and
`agents/models/ctm_sas/ctm_sas.vmdl_c`. Both use the official
`animation/skeletons/characters/worldmodel.vnmskel_c` bone names.

The current merged set contains 345 imported animation names per agent: 329
distinct official clips plus 16 compatibility or ResourceKey aliases.
`world-animation-sources.txt` in the Animated directory is a tab-delimited
runtime lookup: imported name, exact official VPK path, and a short note. The
adjacent `world-animation-resource-map.json` records the complete source path,
family, intended layer, loop flag, Source 2 frame count and duration, imported
duration, Source 2 event IDs, retargeted channel count, and whether a static
hold duration key was restored. Both maps describe the Leet and SAS merged
glTFs, whose animation name sets are required to be identical.

The common rifle and pistol banks contain eight directions each for walk, run,
and crouch movement, standing and crouched idle, cardinal and stationary jump
and in-air clips, turns in both directions, and additive jump accents. The
default knife bank also contains eight-direction ground movement. Shared
grenade, C4, and defuse actions and catalog firearm action overrides are named
in the same trace table. Firearm overrides use `Cs2WeaponCatalog.ResourceKey`
for their imported suffix. For example, `reload_m4a1` maps to the official
`rifle_m4a4/reload_m4a4` source, and `reload_m4a1_silencer` maps to
`rifle_m4a1_silencer/reload_m4a1s`. The P2000 and USP-S resource names map
to `hkp` and `usp` source suffixes. CZ75-Auto's `shoot_cz75a` name maps to
`shoot_cz75`; Dual Berettas' `shoot_elite` uses the verified
`shoot_right1_elite` variant. Existing `ak` and `glock` clip names remain,
with `ak47` and `glock18` aliases for ResourceKey lookup. The official archive
has no generic rifle/pistol draw or reload world clip; those actions come from
weapon folders.

## Rebuild

From the project root in PowerShell, with Python 3 on `PATH`:

```powershell
python Tools/Build-CS2BotAnimationCatalog.py
./Tools/Export-CS2BotAgents.ps1
python Tools/Prepare-CS2BotAgents.py
```

The exporter stages model and clip glTFs in `.local/bot-animation-probe` and
reads Source 2 DATA for frame counts, durations, additive flags, and event
start positions. The preparer writes `.local/animated-botagents-expanded`.
Inspect and copy its `Leet`, `SAS`, and two source-map files into
`UnityProject/Assets/Resources/Agents/Animated` before running the Unity import
probe. The exporter accepts `-OnlyNames` to add a checked subset to an existing
stage; it retains previously exported metadata for the other catalog names.

The preparer matches animation tracks to each agent's bones by exact name.
It removes root translation and scale so gameplay movement remains authoritative,
while retaining the root rotation used to change the source coordinate basis.
It removes pelvis and leg tracks from upper-body action clips so locomotion can
continue underneath them. Source2Viewer collapses some static two-frame hold
clips to a single zero-time key; the preparer adds an identical key at the
official Source 2 duration. This changes playback length without changing the
pose. Compatibility aliases share the original clip samplers and buffers.

Source 2 marks some hold, shot, and flinch clips as additive and includes an
official `+non_additive.vnmclip_c` companion. The catalog selects that companion
for direct upper-body playback. The four jump accents remain original additive
data and require an additive composition layer; their source skeleton reference
pose and exact Unity blend relationship have not been established. The source
world model graph at
`animation/graphs/worldmodel/worldmodel.vnmgraph_c` contains
`CNmAimCSNode::CDefinition` node 67, with vertical input node 26
(`aim_angle_pitch`), horizontal input node 27 (`aim_angle_yaw`), and child node
68 (`CNmFootIKNode::CDefinition`). The aim node lists a 0.3 s hand IK blend in,
0.4 s action blend, and 0.2 s planting blend. It does not expose a verified
aim bone chain, axis, or pitch/yaw joint limits, so the exporter does not invent
aim bone rotations.
