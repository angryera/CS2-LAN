# CS2 LAN project guide

A local first-person viewer for the official Counter-Strike 2 Dust2, Inferno, and Nuke maps, plus a compact `$2000$` test arena. The Unity project imports the official maps' render geometry, props, materials, textures, and sky panoramas from CS2 game files. The `$2000$` scene recreates the classic four-block layout with cube geometry and Dust2 textures, without importing Dust2 model geometry into the arena. Simple colliders keep it inexpensive to simulate. Player movement and grenade trajectories use the values in the [Memorin mechanics reference](https://memorin.app/mechanics).

## GitHub checkout

Install [Git LFS](https://git-lfs.com/) before cloning, then run `git lfs install`.
Clone the repository and run `git lfs pull` in the checkout to fetch the six
largest lightmap and sky files. The other imported assets are stored in Git. The full
Unity project is in `UnityProject`; open that folder with Unity 2021.3.45f2.
Unity will recreate `Library` and download the packages listed in
`UnityProject/Packages/manifest.json` on first open.

Only the six currently listed paths in `.gitattributes` use LFS. Before adding
a new file of 50 MiB or more, add its exact path there so GitHub's regular Git
file limit is not exceeded.

Git excludes generated builds, caches, logs, local CS2 depots, and backups.
The `Build/CS2.exe` mentioned below is a local player build and is not part of
the repository.

## Back up the project

Double-click `Backup.bat` and enter the backup directory when prompted. Press
Enter to use the `Backups` folder next to this project. Python 3.9 or newer is
required (already installed on this machine).

From PowerShell, run either:

```powershell
.\Backup.bat
.\Backup.bat "E:\My Backups"
```

Save your scenes and scripts first. Each run creates a new dated ZIP, verifies
every archived file, and saves a SHA-256 checksum alongside it. It includes all
Unity assets (including files ignored by Git), `.meta` files, packages, project
and user settings, `Tools`, and files in the project root. It excludes Git
metadata, Unity caches/logs, compiled builds, and the `.local`, `depots`, and
`Temp` extraction folders. The original files and older backups stay untouched.

Choose an external backup folder or a dedicated folder such as `CS2\Backups`;
the project root itself and folders inside `UnityProject` or `Tools` are rejected
to prevent the backup from including itself. To restore, extract the ZIP and
open its `CS2\UnityProject` folder in Unity Hub. Unity recreates its cache and
downloads packages on the first open.

## Run CS2 LAN

If you have a local player build, launch `Build/CS2.exe`. It opens the main menu before loading a gameplay map. Keep the adjacent `CS2_Data`, `MonoBleedingEdge`, `UnityPlayer.dll`, and other runtime files in the `Build` folder. You can also open `UnityProject` in Unity 2021.3.45f2, open `Assets/Scenes/MainMenu.unity`, and press Play. Opening a map scene directly in the editor still starts that map.

### Main menu

| Action | Behavior |
| --- | --- |
| Play | Choose `$2000$`, Dust2, Inferno, or Nuke for an offline match with local bots |
| Create Server | Choose a map and server name, set the player limit and friendly fire, then host a LAN match |
| Join Server | Select a server from the LAN list and join; use Refresh to search again, or cancel a connection attempt |
| Options | Open the existing Controls, Viewmodel, Audio, Display, Graphics, and Crosshair settings |
| Exit | Confirm before closing the application |

Press **Esc** or **Back** to return from a menu page. During gameplay,
**Esc → Main Menu** leaves any LAN session and returns to the home screen;
**Exit Game** still closes the application. Play and Create Server display
loading progress. A connection attempt can be cancelled while waiting for the host.

The home screen uses the actual **SlimUI 3D Modern Menu UI 1.3.1** assets,
adapted to call this project's map, settings, and LAN systems. This copy was
imported from a public Unity project's pinned commit, rather than downloaded
directly from the publisher. Its source, retained credits, and local changes
are documented in [the SlimUI integration record](UnityProject/Assets/SlimUI/CS2-Integration.txt).

The home background uses Valve's official Counter-Strike 2 Steam library art
showing two armed operators. It fills the screen with an aspect-preserving,
right-aligned crop so both figures remain visible, plus shading, gentle motion,
and drifting dust, without loading a map or gameplay.
Source details are recorded in [the background metadata](UnityProject/Assets/Art/Menu/source.json).
The Play, Create Server, and in-game map selectors show a scenic image for the
focused map behind the map cards. Loading a map uses that same image with a
progress bar that remains visible while the scene changes. Dust II, Inferno,
and Nuke use official CS2 Panorama screenshots; `$2000$` uses a capture of this
project's arena. Image sources are recorded in
[the map background metadata](UnityProject/Assets/Resources/Art/MapBackgrounds/source.json).

### In-game controls

| Key | Action |
| --- | --- |
| WASD | Move |
| Mouse | Look |
| Left Shift | Walk at 52% movement speed; move faster while flying |
| Space | Jump; rise while flying |
| Ctrl | Duck; descend while flying |
| F | Inspect the equipped weapon |
| H | Switch the weapon between left and right hands |
| I | Toggle the weapon loadout panel |
| F1 | Show / hide the viewer controls |
| F2 | Toggle fly mode without collision |
| F3 | Show / hide the performance panel |
| Esc / left click | Open pause menu / capture the mouse |
| Tab (hold) | Show the scoreboard |
| M / Esc → Switch Teams | Choose T, CT, or Spectate; joining a team starts a new round |
| Esc → Viewer Maps | Open the map selector |
| Esc → LAN Match | Host on the current map, browse LAN servers, or leave a LAN session |
| Esc → Main Menu | Leave the current match and return to the home screen |
| Pause menu → Settings | Adjust controls, viewmodel, audio, display, and graphics |
| B | Open or close the buy menu |
| 1 / 2 / 3 | Equip primary / pistol / knife |
| 4 / 5 | Equip grenades / Zeus x27 when owned |
| 6 / 7 / 8 / 9 / 0 | Equip owned HE / flash / smoke / decoy / Molotov or incendiary grenade |
| Q | Switch to the previously equipped weapon |
| G | Drop the equipped weapon, grenade, or Zeus (knife stays equipped) |
| E | Pick up or swap a nearby dropped weapon |
| Mouse wheel | Cycle owned weapons and grenades |
| Left click | Fire or swing; hold to prime a grenade, release for a full throw |
| Right click | Aim or scope, swing the knife, or prime an underhand grenade; use both buttons for a medium throw |
| R | Reload the equipped gun; an empty automatic gun also reloads while fire is held |
| Esc → bot counts | Adjust allied and opposing bots; starts a new round |

Living players have labels above their heads. Teammates show their name,
health percentage, equipped weapon, and carried grenades; opponents show only their name when
visible. Teammate labels remain visible through cover, while opponent labels
require a clear line of sight. LAN clients receive teammate grenade inventories
in the host snapshot, so all players in a LAN session need the same build. Labels
follow the animated head and shrink with distance while keeping their lower edge
attached to that position on screen. Zoomed views size labels by apparent
distance, and sniper scope labels are restricted to the lens opening.

The camera uses CS2's default 90-degree horizontal view at 4:3, equivalent to a
73.74-degree vertical view in Unity and a 106.26-degree horizontal view at 16:9.
The standing eye is 64 map units (1.6256 m) above the floor. Mouse look starts
at sensitivity 0.5 with 0.022-degree yaw and pitch factors. Open **Settings**
from the pause menu to use six tabs:

| Tab | Settings |
| --- | --- |
| Controls | Mouse sensitivity |
| Viewmodel | Weapon FOV and X/Y/Z position |
| Audio | Master, weapons, footsteps, effects, and round cue volumes |
| Display | Resolution, display mode, vertical sync, and frame rate limit |
| Graphics | Quality preset, exposure, contrast, saturation, sharpness, and edge anti-aliasing |
| Crosshair | Geometry, color, static/dynamic/hybrid behavior, recoil following, presets, and sharing |

Changes to controls, viewmodel, audio, and graphics take effect immediately and
are saved across maps and launches. Use **Apply Display** after choosing a
resolution or display mode. Borderless mode keeps the desktop-sized window and
scales the selected render resolution; choose Windowed to resize the viewer
window or Exclusive to change the monitor mode. The frame rate limit applies
when vertical sync is off. Audio and graphics each have a reset button.

The **Crosshair** settings page renders a live preview on light, dark, and busy
backgrounds. Its idle, movement, firing, and recovery simulations are visual
only. Crosshair dimensions use the HUD's 1920×1080 reference UI units, with
physical pixel snapping. Gap is the signed distance from the aim center to an
arm's inner edge; negative gaps can overlap the arms. Length runs along each
arm, thickness runs across it, and outlines extend beyond the configured fill
without changing those dimensions. The active crosshair is centered within the
world camera's viewport, including a partial viewport.

Static keeps the arms fixed. Dynamic expands their gap using the current weapon
accuracy state from the same spray book that resolves shots. Hybrid keeps its
inner arms fixed and expands separate outer indicators. The display projects
the sum of the inaccuracy and spread cone magnitudes through the current camera
FOV, then applies the configured scale, cap, and frame-rate-independent smoothing.
It is an approximate spread indicator, not a guaranteed hit boundary. Optional
shotgun indicators use the same weapon data and appear for multi-pellet weapons.
Follow Recoil projects the pre-random-spread shot direction through the camera;
the camera already contains part of the weapon punch, so the remaining offset is
shown without applying that camera punch twice. The normal crosshair hides under
scope overlays and whenever an AWP, SSG 08, SCAR-20, or G3SG1 is equipped,
including while unzoomed. Scoped sniper views use the original CS2 circular
mask, lens dirt, and line blur textures from `panorama/images/hud/scope/` in
`pak01_dir.vpk`. The sniper viewmodel optic faces use alpha-blended glass instead
of the weapon atlas's nearly black surface, so the map remains visible through
the lens with a subtle blue edge reflection. The
visibility settings also control reloading, melee, utility, and no-clip flight
sprinting. On-foot Shift is a walk modifier in this viewer.

Crosshair presets and the active configuration are versioned PlayerPrefs data.
The five built-in starter presets are immutable; named user presets can be
saved, duplicated, loaded, or deleted in the Crosshair page. Exports use the
project-specific `CS2VIEW-XH-2-` prefix and are not official CS2 share codes.
Values are rounded to 0.01 reference unit and RGB/opacity to 8 bits. Imports
validate a bounded string and show a preview before applying; malformed or
unsupported strings leave the active configuration unchanged.

The separate weapon camera starts at a 68-degree viewmodel FOV. Its position
controls use CS2-style values: X moves left/right, Y moves near/far, and Z moves
down/up. The initial 2.5/0/-1.5 values preserve the imported weapon pose.
Ground movement uses the equipped weapon's CS2 speed cap, 5.5 acceleration,
5.2 friction, and 80 u/s stop speed.
Air strafing uses 12 acceleration with the 30 u/s wish-speed cap. Gravity is
800 u/s², and movement is stepped at 64 Hz.

The player starts near a Terrorist spawn point on the selected map. On the official maps, the viewer uses exported Source 2 world and prop physics geometry for collision, including crates and player clips. The `$2000$` arena uses simple box collision. Movement can still differ from CS2 because Unity's CharacterController uses a different contact solver. Fly mode is useful for exploring the whole map.

The HUD follows the current CS2 Panorama layout. It uses official radar images
and icons for the official maps and a generated `$2000$` overview, tracks the player's position and heading, and
shows living teammates on the radar. The top strip reflects live team and bot
survival; the lower edge separates cash, health and armor, magazine and reserve
ammo, and a compact weapon selector. Press `I` to hide or show the weapon
selector. Press `F1` for the viewer controls panel; it starts hidden.
Press `F3` for a performance panel showing FPS, frame time, Unity memory, and
rendering counters. It starts hidden by default and remembers its visibility
across maps and launches.
The buy menu keeps the live score and round clock visible above its five-column
purchase grid. Its roster contains 34 firearms, Zeus x27, and six grenades: 41
purchasable weapons in all. Both teams can buy every imported weapon in the
viewer. Select a category and then an item with the number keys, or click a
card. Categories with more than nine items have page buttons. After selecting
a category with its number key, use Left/Right or Page Up/Page Down to change
pages, then press 1–9 to choose an item. Purchases equip imported first-person
weapons with matching skinned hands.

The firearm roster is:

- **Pistols (10):** Glock-18, USP-S, Dual Berettas, P250, Tec-9,
  Five-SeveN, CZ75-Auto, P2000, R8 Revolver, and Desert Eagle.
- **Mid-tier (13):** MAC-10, MP9, MP7, MP5-SD, UMP-45, P90, PP-Bizon,
  Sawed-Off, MAG-7, Nova, XM1014, M249, and Negev.
- **Rifles (11):** Galil AR, FAMAS, AK-47, M4A4, M4A1-S, SG 553, AUG,
  SSG 08, AWP, G3SG1, and SCAR-20.

The XM1014 was called the Leone YG1265 Auto Shotgun in older Counter-Strike
games; those names refer to the same weapon.

The other seven purchasable weapons are Zeus x27, Flashbang, Smoke Grenade,
HE Grenade, Molotov, Incendiary Grenade, and Decoy Grenade.

Purchases update a local loadout and money display; primary and pistol purchases
replace their slot, while distinct grenades remain available on slot 4. The
default knife is separate from the purchasable roster. Official skeletal clips
drive draw, idle, firing, reload, inspect, knife, and utility motions where the
source provides them. The posed models and procedural motions remain as a
fallback.
At a new round, surviving players keep unspent gear and worn armor, and their
carried guns receive full magazines and reserve ammo. Eliminated players lose
their purchased gear and return with a team pistol and knife; no rifle is free.
Holding fire through an empty automatic magazine starts a reload and resumes
firing afterward. Magazine-fed guns discard remaining rounds on reload;
shell-fed shotguns (Sawed-Off, Nova, and XM1014) keep their loaded shells.
They gain shells during each reload animation and can fire after an inserted
shell to interrupt the remaining reload.
Hold left mouse to charge the R8 Revolver's accurate shot, or hold right mouse
for faster shots with wider spread.
First-person clip changes blend from the
pose already on screen, including interrupted reloads and inspections.
Player and bot firearms resolve hitscan damage immediately; tracers only show
the resolved path. Each
accepted shot has a local shot ID and impact events, with separate seeded pellet
rays for shotguns. Recoil, spread, camera punch, and weapon kick are separate.
The firing presentation includes short muzzle flashes and lights, barrel smoke,
weapon sound, casings, restrained material impacts and marks, and occasional
thin tracers that resume after a penetrated surface. Visual muzzle paths are
clipped by nearby cover. Glass gets a procedural crack mark; the glass geometry
itself stays intact. Impacts use the imported physics surface metadata, with mesh-name
fallbacks and an optional `Cs2BulletMaterialOverride` for material rules. Nearby cover blocks
eye-origin shots when the muzzle is obstructed. Thin classified surfaces can
be penetrated with configurable weapon and material limits; unknown surfaces
stop bullets. Bullet paths briefly part grenade smoke before it refills.
Shots, armor, headshots, and HE grenades participate in local elimination rounds.
Bullet damage now selects official CS2 blood, helmet, and listener-specific hit
sounds through the [hit-feedback implementation](HIT_FEEDBACK_IMPLEMENTATION.md).
The [asset map](HIT_FEEDBACK_ASSETS.md) records original resource paths,
dependencies, import status, and fidelity gaps.
Thrown grenades display the bundled official CS2 grenade meshes and textures.
Their projectiles have 320 u/s² gravity, zero air drag, and a 0.45 bounce ratio. Full, medium, and
underhand launch speeds are 675, 438.75, and 202.5 u/s, with 1.25× player
velocity inherited at release.
HE grenades produce a brief fireball, ground pressure wave, rolling dust,
sparks, and radial damage. Smoke builds a dense, layered cloud from animated
Source 2 textures, blocks bot sight, and briefly parts around bullet paths.
Flashbangs burst with sharp streaks and a surface wave in the world and
blind exposed players and bots according to distance, facing, and cover, with a
short screen recovery. Decoys emit repeated muzzle flashes and fake shots that
nearby bots can investigate. Molotov and incendiary grenades spread varied
animated flames over irregular scorched ground. Burning cells damage players
over time and can be extinguished by smoke. These effect shapes and timings
are local approximations of CS2 behavior.

Local matches start with no allied bots and three opposing bots. They spawn at
team positions, route across each map using a navigation mesh built from its
collision geometry, look for enemies within sight, react
to damage, pursue last known positions, reposition while fighting, and fire
weapons with recoil, finite magazines, and reloads. Both teams' kills and damage
appear on the scoreboard. A round ends when a team is eliminated or the 90-second
clock expires; the next round respawns all players. The pause menu lets you set
0–9 allies and 1–10 opponents. Navigation builds when a map loads and may delay
the first round on large maps. Opponents begin at their own team spawn across the
map and advance toward the player's side once the live round starts.
On `$2000$`, the team spawn coordinates are defined in `Cs2BotSpawns.cs` as
staggered positions on the clear floor at each end of the arena. Bots play
looped idle pose motion and a small breathing motion while waiting to move.
On death, each bot switches from animation to a jointed ragdoll built on the
visible skeleton. Its body and dropped weapon settle against map collision,
including ramps and stairs. A new animated model is created at respawn.

## LAN multiplayer

Choose **Create Server** on the main menu, select a map, and enter a server name.
Set a player limit from **2 to 10, including the host**, and choose whether to
enable **Friendly Fire**. The defaults are **10 players** and **Friendly Fire Off**.
The application uses **TCP 27015** for the match and **UDP 27016** for automatic
LAN discovery; there are no address or port fields to configure in the menu.

Other players on the same local network open **Join Server**, select the server
from the list, and choose **Join**. The list shows the server name, map, player
count and limit, friendly-fire setting, and ping. It updates automatically;
**Refresh** starts a new search. Full servers and servers using an incompatible
build cannot be joined. Connection errors remain visible, and an in-progress
connection can be cancelled. You can also create a server on the current map
or browse servers through **Esc → LAN Match** during gameplay.

The host can switch maps through **Viewer Maps**; connected clients load the
same map. The host enforces the chosen total player limit, with at most five
slots per side. Friendly fire is enforced by the host: with it off, teammates
cannot damage one another; enabling it allows teammate damage.
Team selection, the scoreboard, team spawns, health and armor, gun and grenade
purchases, and elimination rounds are shared. The host resolves shots, grenade
throws and HE damage, the round clock, scores, and money. Other players' agent
models blend official directional walking, running, crouched, turn, and airborne
clips from synchronized velocity and stance. Weapon holds, firing, reloading,
equipping, knife gestures, and grenade preparation/throws use imported world
clips. [World animation setup and verification](WORLD_ANIMATION_IMPLEMENTATION.md)
records the source mapping, Unity preview, and fidelity limits. On elimination,
each player's carried rifle, pistol, and unused
grenades drop as physical props for everyone in the match and leave their
inventory immediately; the knife and armor remain personal gear. The death
camera continues to move around the body and
then follows a surviving teammate, or another survivor after the round ends.
Surviving LAN players can still move during the round transition. Dropped props
are cleared at the next round.
LAN rounds use a 20-second buy phase and a 115-second live phase;
Counter-Terrorists win when live time expires. Bots are disabled during LAN
play. Leaving the session returns to the offline bot match.

This is the first playable LAN elimination mode. Bomb planting and defusing, melee damage,
spectator camera cycling, and full server-side movement simulation are not
synchronized yet. There is no matchmaking,
account login, relay, or internet server. Use the **same build on every PC** and
allow the application through the private-network firewall, including **TCP
27015** for gameplay and **UDP 27016** for discovery. If the list is empty,
check that all PCs are on the same local network and that these ports are
allowed, then choose **Refresh**.
Open the dedicated map selector through **Viewer Maps** in the pause menu to
switch between `$2000$`, Dust2, Inferno, and Nuke. Click a map or press `1`/`2`/`3`/`4` while
the selector is open; `Esc` closes it.
Score, timer, money, health, and armor reflect the local match. Barlow is used in
place of CS2's compiled Stratum2 font.

The viewer applies a restrained image pass to the completed world and weapon
frame: exposure, contrast, saturation, edge anti-aliasing, and light sharpening.
The HUD remains sharp above that pass. The default Ultra quality uses 4× MSAA;
Very High also uses 4× and High uses 2×. Lower quality levels retain the
screen-space edge treatment. The effect settings are on `Cs2PostProcessing` on
the world camera in newly built scenes. Older saved scenes receive the default
effect when played or captured for a preview.

Shot presentation timings, tracer frequency and appearance, sound levels, and
penetration rules are tuned for this Unity viewer rather than copied from CS2.
Bullet marks, muzzle flashes, and tracer streaks use textures exported from
the local CS2 VPK. Impacts select concrete, brick, plaster, metal, wood, dirt,
or glass marks from the classified hit surface. Bot shots passing toward the
player receive a brief visible tracer; tracers remain cosmetic and follow only
the resolved clear-air path. The original Source 2 particle graphs and decal
shaders cannot run inside Unity, so their texture assets are rendered with a
small Unity effect shader and pooled objects.
Weapon shots, impact materials, casings, and near misses now use exported CS2
audio clips. Frequent shots and impacts rotate through source variants;
unavailable weapon IDs still use the generated fallback sound.
Movement and action audio uses separate exported CS2 clips: surface-specific
player and bot footsteps, jump and landing, weapon draws, reloads, grenade
pin/throw/bounce/detonation, flash ringing for a nearby unobstructed listener,
and buy/live round music. The decoy uses a short sequence of positional rifle
shots while active. Holding Shift silences the local player's movement steps;
crouching makes steps quieter. Reloads follow each weapon's exported animation
sound events, including magazine handling and bolt actions; interrupted reloads
stop scheduling later cues. Footstep timing uses actual grounded travel. The
local player's steps are 2D for a consistent first-person mix; bots emit 3D
steps from alternating animated ankle positions projected onto the ground. Bot
steps use distance falloff and lose high frequencies with distance or intervening
geometry. Their timing is not driven by foot-contact animation events.
Enable **Debug Shot Rays** on `Cs2LocalMatch` in the Inspector to draw host
authoritative shot segments, hit bounds, and penetration paths and log damage.
`Cs2HitFeedback` exposes a cosmetic prediction and reconciliation API; LAN
clients currently render shot cosmetics locally and receive host state.

## Source files and Unity assets

The source maps are `game/csgo/maps/de_dust2.vpk`, `de_inferno.vpk`, and `de_nuke.vpk`, together with their referenced shared `pak01_*.vpk` archives. This workspace's files were downloaded from the official CS2 Steam depot into `.local/map-only` and verified against its manifest. The isolated `.local/dust2-complete` directory has the game layout used for exports. A normal CS2 installation with `game/csgo/gameinfo.gi`, `pak01_dir.vpk`, map VPKs, and their shared archive chunks can also be used.

The Unity project uses glTFast 6.10.3. Source 2 Viewer exports each map to glTF, and `Tools/Split-GltfMap.py` divides the large visual glTF into parts that Unity can import. Generated visual parts live under `UnityProject/Assets/Maps/<map>/parts`; the official sky textures live under `UnityProject/Assets/Skies`. The splitter preserves texture color roles, strips Source 2 foliage wind data from visible vertex colors, and skips effect surfaces that Source 2 Viewer exports as opaque planes. `Tools/Restore-CS2Alpha.py` restores the official alpha channels for masked foliage and blended textures. `Tools/Prepare-CS2Collision.py` prepares the map's official world and entity physics meshes as separate, invisible collider parts under `UnityProject/Assets/Maps/<map>/collision`, leaving non-solid foliage out of collision. Dust2's split visual glTF parts are then normalized by `Tools/Normalize-Dust2LightmapUVs.py` so Unity reads the source lightmap UVs from UV2. Dust2's official 8192² irradiance atlas is a separate EXR under `UnityProject/Assets/Lightmaps`.

`Tools/Export-CS2ShotAssets.ps1` exports selected official bullet decal,
muzzle flash, and tracer VTEX resources from `game/csgo/pak01_dir.vpk` into
`UnityProject/Assets/Resources/ShotEffects`. Its resource mapping records the
exact VPK paths. The original PNG pixels and decal alpha are preserved; wood
bullet marks use their neutral gray Source 2 modulation as a mask in the Unity
shader. The `CS2/ShotTextured` shader samples the imported textures and keeps
world and first-person effects on their respective camera layers.

`Tools/Export-CS2ShotAudio.py` decompiles official VSND resources into WAVs
under `UnityProject/Assets/Resources/Sounds/Shots` and `Impacts`. It writes
`source-manifest.json` with each VPK path, Unity path, and SHA-256 hash. Unity
loads these clips by weapon ID or impact material at runtime.
`Tools/Export-CS2GameplayAudio.py` exports the movement, weapon handling,
grenade, and round cues under the same Sounds resource tree. Its
`gameplay-source-manifest.json` records each source path and hash. The local
depot provides 162 of these cues; indexed team round-start voice and UI
countdown resources require game archive chunks that are not present here.
`Tools/Export-CS2ReloadAudio.py` reads the selected first-person reload clips
and the official weapon sound event definitions from the CS2 archive. It exports
the referenced audio variants and `reload-event-manifest.json` with per-weapon
event times, delays, source paths, volumes, pitches, and variation ranges. The
current export covers 34 firearms, 76 reload actions, 415 sound events, and 193
audio assets. The manifest also includes silent-reload timelines. The viewer
currently triggers its normal reload action when R is pressed. The original
Source 2 distance curves, reverb,
occlusion, and suppression mix are not reproduced by Unity.

`Tools/Export-CS2Viewmodels.ps1` exports the official models for all weapons in
the viewer's T and CT buy grids, the default T knife, first-person arms, and
matching viewmodel clips, including empty and silent reloads, alternate
inspects and firing, underhand throws, and knife variants. `Tools/Prepare-CS2Viewmodels.py` prepares posed
fallback glTFs, and `Tools/Prepare-CS2AnimatedViewmodels.py` combines skinned arms
and weapons with the action clips. The export script runs both preparers and
copies their output to `UnityProject/Assets/Resources/Viewmodels`. These generated
assets are included in Git. The viewer loads each animated model on
demand and samples the applicable skeletal clips directly.

The same export also prepares official SAS CT first-person hardknuckle gloves,
bare arms, and sleeves. Source 2 Viewer's CT agent has a full-body skeleton, so
`Tools/Prepare-CS2CtViewmodels.py` binds its first-person meshes to the matching
`weapon_arms` viewmodel joints before applying the weapon clips. CT models live
at `UnityProject/Assets/Resources/Viewmodels/ct/<key>/animated/animated.gltf`.
Their arm mesh and nine textures are shared in `Viewmodels/ct/shared/arms`; each
CT glTF references the existing T weapon textures, weapon geometry, and action
clip binaries. `Viewmodels/ct/available.txt` lists the CT model keys. The first-person
CT arm export requires the shared `pak01_504.vpk` chunk matching the same CS2
depot manifest as `pak01_dir.vpk`. Pass `-SkipCt` to the export script only when
rebuilding the older T assets alone. The CT knife still uses the existing
default knife mesh; the arm and glove materials are the SAS CT variant.

## Rebuild from CS2 files

From PowerShell 7 at the project root, with Python on `PATH`:

```powershell
.\Tools\Export-CS2Maps.ps1 -Cs2Install '.local\dust2-complete'
.\Tools\Export-CS2Skies.ps1 -Cs2Install '.local\dust2-complete'
.\Tools\Export-Dust2Lightmap.ps1 -Cs2Install '.local\dust2-complete'
.\Tools\Export-CS2Viewmodels.ps1 -Cs2Install '.local\dust2-complete'
.\Tools\Export-CS2ShotAssets.ps1
python .\Tools\Export-CS2ShotAudio.py
python .\Tools\Export-CS2GameplayAudio.py
python .\Tools\Export-CS2HitFeedback.py
```

To rebuild just CT animated models from an existing export stage after changing
the CT preparer, run:

```powershell
python .\Tools\Prepare-CS2CtViewmodels.py `
  --stage '.local\viewmodel-exports\<run>' `
  --sas-gltf '.local\viewmodel-exports\<run>\source\ct-agent\agents\models\ctm_sas\ctm_sas.gltf' `
  --out 'UnityProject\Assets\Resources\Viewmodels\ct' `
  --t-assets-root 'UnityProject\Assets\Resources\Viewmodels' --key all
```

The scripts use `.local/Source2Viewer/Source2Viewer-CLI.exe` by default; pass `-ViewerCli 'C:\path\to\Source2Viewer-CLI.exe'` to use another copy. `Export-CS2Maps.ps1` checks that materials and every referenced image exist before replacing map assets. It also verifies Dust2's audited UV layout (188 lightmap UV channels moved to Unity UV2, 17 secondary material UV channels excluded); if a game update changes those counts, re-audit the source models before rebuilding. If Source 2 Viewer reports missing resources, download their shared archive chunks and rerun the export. `Tools/Get-NeededPak01Chunks.ps1` and `Tools/Find-LoggedPak01Chunks.py` help identify chunks from an export log.

Open the project in Unity and wait for asset import. Run **Tools > CS2 Viewer > Build Map Scenes** to create any missing official map scenes. For the compact arena, run **Tools > CS2 Viewer > Build $2000$ Test Map** and **Bake $2000$ Lighting**. Run **Tools > CS2 Viewer > Rebuild Main Menu** to regenerate the menu scene from the imported SlimUI template and register it first in Build Settings, then run **Build Windows Viewer**. The `$2000$` builder uses the existing Dust2 scene's Player hierarchy and Dust2 texture assets, but builds the arena's walls and cover from textured cube geometry. It does not require standalone Dust2 model exports or load Dust2's world mesh or lightmap. World-scaled UVs keep the wall and floor textures from stretching across large blocks. Baked lighting supplies shadows and bounce for the static arena, with a live sun for moving characters.

The `$2000$` scene-specific URP profile uses 80% render scale, no MSAA or HDR, a 512-pixel sun shadow map for moving characters, and at most two unshadowed additional lights per object. Rebuilding the arena clears its lightmap, so rerun the bake after a rebuild. Dust2 uses its own URP profile with a 100 m shadow distance and two cascades; other official maps retain the shared 150 m, four-cascade profile. The profile in `Assets/Resources/MapRenderProfiles/de_dust2.asset` is selected when Dust2 is active. Baked occlusion is off by default because a fixed-camera benchmark found no reduction in batches or triangles at six Dust2 views. **Tools > CS2 Viewer > Bake Dust2 Occlusion** and **Clear Dust2 Occlusion** remain available for future experiments. To update collision in existing scenes while keeping their player positions and visual adjustments, run **Tools > CS2 Viewer > Refresh Map Collision** instead. To rebuild only Dust2 from scratch, use **Tools > CS2 Viewer > Rebuild Dust2 Scene**. Scene rebuilding replaces the selected generated scenes, including any manual adjustments to their Player objects. The Windows build requires MainMenu and all four map scenes, with MainMenu as its first scene. The local CS2 game files, export staging folders, and Windows build are excluded by `.gitignore`. The generated Unity map assets and Dust2 EXR are included in Git. After cloning, run `git lfs pull` and open the project in Unity; the original game files and export tools are needed only to rebuild imported assets.

For a script-only batch build after the maps have already imported, pass
`-viewerSkipMapReimport` to `BuildViewer.BuildWindowsViewer` to reuse the imported
map parts.

For a repeatable render-work comparison, bake Dust2 occlusion, then launch the
Windows viewer with `-dust2OcclusionBenchmark`. It freezes the local match,
samples six fixed Dust2 views with camera occlusion off and on, compares three
shadow settings, logs batches, triangles, SetPass calls, and main-thread time,
captures comparison images, then exits. Compare results on the target machine
before changing quality settings.

## Fidelity limits

These are the official CS2 map render assets, viewed through Unity's renderer. The scene builder uses each map's source sun direction and sky. Dust2 additionally uses the official irradiance atlas extracted from its map VPK, with a reduced real-time sun and ambient fill for a closer visual match. Dust2's roof straw, B-door wood overhang, and the two window-bar meshes on the T-spawn apartment use small texture-colored material fills because those meshes lack lightmap UVs and otherwise appear nearly black without CS2's probe lighting. The window shutters behind the bars retain their imported lightmap. CS2 also uses directional irradiance, direct-light shadow data, light probes, local lights, and Source 2 shaders that this Unity viewer does not reproduce. Inferno and Nuke still use approximate ambient fill. The viewer uses Source 2 physics meshes with a Unity CharacterController, so contact and step behavior can differ from CS2's player hull. Grenade effects are visual approximations because the reference does not establish every detonation or rendering detail. Source 2 effects exported as opaque planes are omitted. The project is intended for this local environment. Bots and LAN avatars use rigged Leet and SAS third-person bodies with official directional locomotion and weapon clips. Each selected official weapon mesh attaches to its animated weapon socket. Death uses a Unity jointed ragdoll on the same visible skeleton; its collision response may differ from CS2's Source 2 ragdoll solver. Navigation controls bot translation; animation root translation is excluded while its coordinate-basis rotation is retained. The asset export and merge tools are `Tools/Export-CS2BotAgents.ps1` and `Tools/Prepare-CS2BotAgents.py`. Bot matches use elimination rules rather than CS2's bomb objectives or multiplayer AI. [The world animation record](WORLD_ANIMATION_IMPLEMENTATION.md) details supported actions and remaining graph/pose approximations.
