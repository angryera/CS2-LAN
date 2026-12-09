# CS2 LAN

CS2 LAN is a first-person Unity project with Counter-Strike 2's Dust2, Inferno, and Nuke maps, plus a small `$2000$` arena and a training range. It includes offline matches with bots and an early LAN elimination mode.

## Open the project

1. Install [Git LFS](https://git-lfs.com/) and run `git lfs install` before cloning.
2. Clone this repository, then run `git lfs pull` in the checkout.
3. Open `UnityProject` in Unity **2021.3.45f2**.
4. Open `Assets/Scenes/MainMenu.unity` and press Play.

The Unity assets are included. Unity will download the packages and rebuild its local cache on first open. The Windows player build and original CS2 game archives are not included.

## Training range

Choose **Play → Training Range** from the main menu. The range has helmeted SAS character targets at different distances, two moving targets, two pop-up targets, and cover. Its sand floor, plaster walls, and stone backstop reuse the `$2000$` arena materials. Targets use rifle idle and directional walk poses, react to hits, play a death pose, and respawn. Their body and head hitboxes follow the animated skeleton. Damage transitions up each target's body in red from the feet; the unfilled portion shows remaining HP. Press **F7** to cycle practice weapons.

## Documentation

- [Current status and known limits](STATUS.md)
- [Setup, controls, LAN play, and asset rebuild guide](PROJECT_GUIDE.md)
- Technical records: [world animation](WORLD_ANIMATION_IMPLEMENTATION.md), [hit feedback](HIT_FEEDBACK_IMPLEMENTATION.md), [crosshair](CROSSHAIR_IMPLEMENTATION.md), [hit feedback assets](HIT_FEEDBACK_ASSETS.md), and [HUD kill flags](HUD_KILL_FLAGS_ASSETS.md)

## License

The [MIT license](LICENSE) covers original project code and documentation only. Imported Valve and third-party assets have separate rights; see [asset and license notices](THIRD_PARTY_NOTICES.md). This is an unofficial project.
