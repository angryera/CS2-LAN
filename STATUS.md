# Project status

Updated 2026-12-03. This page summarizes the implementation and checks documented in this repository; it is not a new gameplay test.

## Available

- Unity 2021.3.45f2 project with Dust2, Inferno, Nuke, and the `$2000$` arena. Imported maps, lightmaps, weapons, agents, audio, and UI assets are included in the repository.
- Offline first-person play with bots, team selection, purchases, weapons, grenades, HUD, settings, and elimination rounds.
- LAN elimination mode for 2–10 players with server discovery, team play, host-resolved shots and HE damage, rounds, score, and money. LAN play uses TCP 27015 and UDP 27016.
- Source asset export and scene-building tools under `Tools` and `UnityProject/Assets/Editor`.

## Known limits

- LAN dropped weapons are visual props and cannot be picked up. Bomb planting/defusing, melee damage, spectator camera cycling, and full server-side movement simulation are not synchronized. There is no matchmaking or internet relay.
- Source 2 rendering, particle, physics, audio, and animation systems are approximated in Unity. Inferno and Nuke lighting use approximate ambient fill.
- A visual LAN playtest across separate PCs and a controlled frame-by-frame CS2 comparison are still outstanding. Existing editor and localhost checks do not establish full gameplay or visual parity.

## Repository and verification

The full Unity asset set is tracked. Six files at or above 50 MiB use Git LFS; the other assets are regular Git files. Generated builds, Unity caches, export staging, and local CS2 depot files are excluded. Run `git lfs pull` after cloning.

The existing [world animation record](WORLD_ANIMATION_IMPLEMENTATION.md) documents editor probes and a two-process localhost LAN check. The [hit feedback record](HIT_FEEDBACK_IMPLEMENTATION.md) documents focused editor and Play Mode probes. See the [project guide](PROJECT_GUIDE.md) for operation and rebuild details. Those records describe prior checks; this documentation update has not rerun Unity.
