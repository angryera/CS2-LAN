# Third-person world animation

This implementation presents the existing CS2 recreation's bots and LAN players with the same official Leet/SAS skeleton and world-animation clips. It keeps gameplay movement, damage, weapon timing, and networking in their existing owners. The first-person arms and weapon remain a separate presentation.

## Project integration

- **Engine:** Unity 2021.3.45f2, Universal Render Pipeline 12.1.15, glTFast 6.10.3.
- **Movement:** `FirstPersonViewer` owns local movement and exposes simulated velocity, crouch, and airborne state. `Cs2Bot` owns NavMesh-driven bot movement. World animation samples either velocity; its root translation never moves the gameplay object.
- **Network:** `Cs2LanSession` retains the project TCP match protocol and host snapshots. Protocol version 5 carries semantic velocity, aim pitch/yaw, stance, weapon, action kind, ordered action sequence, action start time, and the authoritative action sequence in immediate shot effects. Four timestamped frames reconstruct each remote pose on a delayed timeline. The client presentation clock advances monotonically under uneven snapshot arrivals and extrapolates movement for at most 40 ms. The host interpolates the animated model between 18 Hz movement packets while the gameplay root and hitboxes stay at the latest approved position. Both PCs must run the same version 5 build.
- **Character:** `Cs2Bot` instantiates the official Leet or SAS glTF, attaches the catalog's unified weapon model by the agent `wpn` socket and weapon `weapon` mount, and evaluates `Cs2WorldAnimation` in `LateUpdate`. It refreshes the animated muzzle immediately before host or bot shot effects. The existing static body/head gameplay hitboxes remain authoritative. `Cs2BotRagdoll` takes over the evaluated skeleton pose on death and inherits bounded movement velocity.
- **Local death:** `Cs2LocalDeathView` reconstructs a world pose from local simulated movement, aim, stance, weapon, and first-person action before activating its ragdoll. The normal first-person camera never renders a duplicate world body.
- **Audio and spectator:** Bot footsteps retain their existing distance/surface scheduler and official sounds. The chase spectator follows `Cs2Damageable` world avatars. The local viewmodel is hidden during death/spectating by the existing system.

## Official asset pipeline

`Tools/CS2BotAnimationCatalog.json` lists verified resource paths in `game/csgo/pak01_dir.vpk`. The source skeleton is `animation/skeletons/characters/worldmodel.vnmskel_c`; the playable models are `agents/models/tm_leet/tm_leet_varianta.vmdl_c` and `agents/models/ctm_sas/ctm_sas.vmdl_c`. The compiled worldmodel and rifle/pistol/weapon graphs are recorded in the catalog. The fuller [resource map](UnityProject/Assets/Resources/Agents/Animated/world-animation-resource-map.json) records each imported clip's original path, purpose, family, layer, source frame count/duration, additive flag, events, imported duration, channel count, and conversion note. The [runtime source list](UnityProject/Assets/Resources/Agents/Animated/world-animation-sources.txt) supplies the F9 overlay.

From the project root, rebuild the generated assets with:

```powershell
./Tools/Export-CS2BotAgents.ps1
python Tools/Prepare-CS2BotAgents.py
```

The exporter validates every catalog path against the official VPK before extraction. The preparer retargets by exact bone name to both official rigs, preserves the Generic hierarchy, excludes locomotion root translation, trims lower-body tracks from upper-body actions, and restores the official duration of static one-key holds by adding an identical endpoint key. It writes staged `animated.gltf` files and the resource map under `.local/animated-botagents-expanded`. Copy the two staged agent folders and mapping files into `UnityProject/Assets/Resources/Agents/Animated`, retaining their adjacent `.bin` dependencies, then open the Unity project and allow glTF import to finish. The generated files are already in that destination.

The `Viewmodels/<key>/weapon/weapon` resource is the official unified weapon model, as confirmed by the source VMDL's `is_unified_model=true` and `body_hd` mesh group. Its folder name comes from the pre-existing extraction workflow; the world character uses the model's official mount, not a first-person arm rig.

The published Leet and SAS glTFs each contain 345 named animations: 329 distinct official clips and 16 traceable compatibility aliases. The bank covers eight-direction rifle and pistol movement, crouch, cardinal airborne poses, turns, AK/Glock crouch actions, standing actions for all 34 catalog firearms, knife movement/attacks, grenade preparation/throws, and source clips for C4 and defusing. C4 and defuse are cataloged for inspection; the current elimination mode has no objective gameplay state to drive them.

## Presentation order

1. Blend official eight-direction walk/run/crouch and stance idle clips by local simulated velocity and crouch weight. Compatible clips share a gait phase. Standing and crouched cardinal jump/in-air clips use grounded transitions and time from takeoff; a short pose blend smooths landing.
2. Apply the official weapon hold above `spine_0`, leaving pelvis and legs on locomotion. Weapon-specific `idle/draw/reload/shoot_<resource key>` clips override family poses when imported. Knife and grenade use their own official profiles.
3. Overlay the current sequenced action above the spine. A moving reload keeps leg locomotion; gameplay continues to own ammo, projectiles, and damage. Weapon switching and death clear the prior action. An accepted LAN shot starts its world fire pose on the same frame as its shot effect; delayed snapshots cannot replay an older weapon or action over it. Grenade overhand and underhand are distinct network actions.
4. Apply limited spine yaw/pitch adjustment and turn the body when view yaw exceeds the presentation range. The imported fixed 45° turn clips are excluded from runtime playback: they overshot small network yaw updates and snapped back. This is a Unity approximation of the Source 2 graph's `CNmAimCSNode`; its internal torso chain and limits are not present in exported graph DATA.

The agent's `wpnPivot` is a sibling of the pelvis, while both hands descend from the pelvis. Sparse weapon hold and action clips have no pelvis track, so their pivot cannot be used in the bind-pose frame while the hands follow locomotion. Before blending an upper-body clip, `Cs2WorldAnimation` maps its sampled weapon pivot from the matching standing or crouched idle pelvis frame into the current gait pelvis frame. This keeps the attached weapon on the animated socket through movement, crouch, and actions. Equip actions fade their draw overlay in over 0.18 seconds so the first rifle draw pose does not briefly show an unsupported weapon ahead of the hands.

The official M4 shoot clip moves its weapon pivot only a few millimeters. A short recoil pass rotates the upper hand chain and carries the weapon pivot through the same transform, giving the held model a visible kick without detaching it from the hands. A switch removes every prior held model from the socket immediately, including models awaiting Unity's end-of-frame destruction; the inventory retains its prior slots.

`Cs2WorldAnimation` uses reusable bone arrays and the imported Generic clips. It does not rebuild Animator controllers per character or allocate during steady pose evaluation. The F9 overlay reports speed, local direction, grounded/stance state, aim/body yaw, base and weapon poses, action sequence/time/weights, presentation time, and original clip paths.

## Inspect and verify

- Open **Tools > CS2 Viewer > Open Third-Person Animation Preview** to inspect both rigs and clips without starting a match.
- Run **Tools > CS2 Viewer > Verify Third-Person Animations** for the import, rig, timing, directional movement, crouch, weapon mount, moving reload, and allocation checks. Batch mode can call `-executeMethod Cs2ThirdPersonAnimationProbe.Verify`.
- For a game session, press **F9** to inspect the nearest world character. Test LAN hosting/joining with the same build on both PCs; watch strafe, crouch, weapon swap, reload while moving, throw type, jump, death, and respawn from a second client.

The strict Unity editor pass resolved all 345 names on each rig (690 bindings), checked source durations and directional/crouch motion, verified moving reload, knife and grenade actions, an extended held prime, underhand throw, and a crouched one-shot pose. At +30° aim yaw and −25° pitch, AK grip drift measured 0.013 m; moving reload ankle drift was below 0.005 m. Steady evaluation allocated 0 managed bytes over 128 frames per rig. The expanded weapon-alignment probe passes 220 poses, including M4/AK draw timing and M4/AK/Glock firing on both rigs; all tested firing weapon mounts had zero positional gap. The stationary turn probe passes 540 samples, including ±10° and 45° yaw on both rigs and pistol/rifle poses. The LAN host-rule probe passes 91 assertions, including jittered client clocks and visual-only host interpolation with authoritative hitbox positions. A graphics-backed Dust II bot visual probe passes for both T and CT, including rapid same-frame knife/AK/Glock switching, live burst shots ahead of delayed snapshots, and an expired shot that a late Fire snapshot cannot replay; captures are under `Temp/bot-visual-probe`.

A version 5 built-player localhost check ran separate host and client processes with real TCP packets and passed on both sides. Each observed rapid knife/rifle switches with one held model, zero weapon-mount gap over more than 11,000 sampled frames, three shots from the peer, and approximately 7° of socket recoil with corresponding hand motion. At 60 Hz sampling, movement changed smoothly on 61/64 host samples and 62/62 client samples; the largest model step was 0.020 m. A scripted 10° aim turn reached 10° on both peers with no fixed-angle `turn_*` clip or abrupt spine step. The temporary smoke runner was removed after the test. A visual playtest across separate PCs has not been completed.

## Fidelity limits

- Source 2 `CNmAimCSNode`, Foot IK, hand IK, animation graph masks, and additive reference solving are not executable in Unity from the compiled resources. The world presentation uses bounded spine rotations and an upper-spine action mask. Exact graph evaluation, per-action mask changes, foot placement, and verified anatomical yaw/pitch limits remain open.
- Official additive start/landing clips are cataloged but are not applied without their reference-pose semantics. Landing uses a brief pose blend. Source-specific jump versus ledge-fall transitions remain an approximation.
- The local death body's pose is reconstructed at death because the local player has no continuously rendered third-person body; its gait phase may differ from a hypothetical hidden body.
- Gameplay body/head hitboxes are deliberately separate from skinned animation. Rendering a crouched or leaned pose can therefore differ from authoritative hit detection. There is no existing lag-compensation pose buffer to preserve or extend.
- Host visual interpolation may place the skinned model briefly behind its latest approved gameplay hitboxes. The difference is bounded by the short movement blend; raycasts sync and use the approved hitbox transform.
- The current game mode has no synchronized bomb planting/defusing or melee damage authority. Imported objective and knife resources can be previewed; world knife action presentation does not add melee gameplay.
- No CS2 front/side/rear motion captures were supplied or found in the workspace, so visual frame-by-frame matching against live CS2 footage has not been claimed. The editor and localhost player checks validate official source assets and functional playback, but a separate-PC visual playtest and capture comparison remain necessary for final visual tuning.
