# CS2 LAN kill-flag HUD assets

The Unity-ready art in `UnityProject/Assets/Resources/Hud/KillFlags/` is
exported from the locally installed CS2 archive
`D:\Work\CS2\.local\dust2-complete\game\csgo\pak01_dir.vpk` with
`Tools/Export-CS2KillFlags.py`. Source2Viewer decompiles the compiled Valve
Panorama resources; `resvg_py` rasterizes the SVGs. The matching decompiled
source and a SHA-256 manifest are in
`UnityProject/Assets/CS2Source/HudKillFlags/`.

| Unity resource stem | Valve archive source | Size |
| --- | --- | --- |
| `kill_1` through `kill_5` | `panorama/images/hud/kill_1.vsvg_c` through `kill_5.vsvg_c` | 192 × 504 each |
| `kill_extra` | `panorama/images/hud/kill_extra.vsvg_c` | 192 × 504 |
| `kill_mask` | `panorama/images/hud/kill_mask.vsvg_c` | 192 × 504 |
| `kill_pip_default`, `kill_pip_headshot`, `kill_pip_blast`, `kill_pip_burn`, `kill_pip_grenade`, `kill_pip_shock`, `kill_pip_slash` | Corresponding `panorama/images/hud/*.vsvg_c` | 192 × 504 each |
| `bluedots_large` | `panorama/images/backgrounds/bluedots_large_png.vtex_c` | 512 × 512 |
| `ammo_reserve_magazine`, `ammo_reserve_banana_mag`, `ammo_reserve_shotgun_shell`, `ammo_reserve_box` | Corresponding `panorama/images/hud/*.vsvg_c` | 128 × 128 each |
| `buyzone` | `panorama/images/icons/ui/buyzone.vsvg_c` | 128 × 128 |
| `weapon_pip` | `panorama/images/hud/weapon_pip.vsvg_c` | 216 × 216 |

The kill-flag SVGs have a 48 × 126 canvas; they are rasterized at four times that size
with transparent alpha and imported as uncompressed Unity sprites. The art
occupies the upper portion of each tall canvas, matching Panorama's shared
flag and pip alignment. The SVGs include black, grey, and white detail.
`Cs2Hud` draws them with `Cs2HudKillFlagAdditive.shader` and the active
team HUD tint (CT blue or T gold), so black source fill adds no color while
the pale outlines and numbers take the tint. The kill flags keep that accent when
the health bar temporarily turns red at low health. The official numbered
flags convey kills one through five; the extra flag displays the total above
five without a separate caption. At six or more kills, the viewer shows only
the total card; the numbered fan is hidden.

The official layout and style sources are preserved as
`panorama/layout/hud/hudhealthammocenter.xml.txt`,
`panorama/styles/hud/hudhealthammocenter.css.txt`, and
`panorama/styles/hud/hud.css.txt`, along with Valve's `hudmoney` and
`hudweaponselection` layout and style files. The layout layers numbered flags with a
kill-type pip, masked blur, and a dim blue-dot pattern. It has five individual
flags and an extra-kill count. The style defines a 0.2-second position
transition and a 0.7-second brightness and spotlight animation. `Cs2Hud`
recreates the washed art, masked dot backdrop, fan, and flash in Unity. The
fan is spread slightly wider so the first numbered cards remain visible as
later cards arrive. The cards sit behind the team medallion. Every new card, including kills one and two, briefly
fills with white, brightens its art, and lights a translucent pillar
above the emblem. Its lit sides remain parallel, and both ends fade
gradually. A separate additive layer gives both edges a narrow, bright rim.
The lower HUD line and combat HUD accents switch with the player team. The beam
uses the newest card's live position and rotation, so its lit edges stay
aligned as the card animates. It approximates
the CS2 kill-streak particle scene; Unity does not run the Source 2 particle
asset. A translucent masked backdrop stands in for Panorama's world blur.
The first-person ammo group follows the Valve layout: 42px magazine digits,
32px reserve digits, a live 4px clip bar, and a reserve magazine icon instead
of a slash. Armor and helmet precede the health count. The money group
shows Valve's buy-zone icon when the player can buy. The right loadout stacks
primary, secondary, and knife slots above up to four horizontal grenade icons
and the official weapon-pip art. Armor, ammo, money, bars, cards, and beam use the
active team color; the medallion border rests white. The left and right HUD
strokes fade away from the center. Money, health, ammo, and armor use a washed
team tint with partial opacity instead of solid team colors. Barlow Semibold approximates Valve's
Stratum font, which is not present as a usable font in the local archive.
The layout and style
can also be inspected in
the [tracked CS2 Panorama layout](https://github.com/SteamTracking/GameTracking-CS2/blob/master/game/csgo/pak01_dir/panorama/layout/hud/hudhealthammocenter.xml)
and [tracked CS2 Panorama style](https://github.com/SteamTracking/GameTracking-CS2/blob/master/game/csgo/pak01_dir/panorama/styles/hud/hudhealthammocenter.css).
[Valve's CS2 UI video](https://cdn.akamai.steamstatic.com/apps/csgo/images/csgo_react/cs2/vfx/UI.webm)
shows four settled cards at about 3.7 seconds, a fifth card and narrow
blue-white beam at about 4 seconds, and the settled five-card fan at about
5 seconds. The video informed the active-card flash and persistent fan;
the preserved Panorama style supplies the animation timing.
Rendered play mode captures are saved under `UnityProject/Logs/` as
`hud-kill-cards-flash.png`, `hud-kill-cards-2-flash.png`,
`hud-kill-cards-ct-2-flash.png`,
`hud-kill-cards-settled.png`, and settled two-, three-, five-, and
six-kill states.

Confirmed local and LAN-host player kills select the official default, headshot,
blast, burn, slash, or shock pip from the authoritative damage result. LAN
clients receive authoritative round kill counts through snapshots, but the
current kill-notice packet has no stable attacker ID, so their flags use the
official default pip for every kill type.
