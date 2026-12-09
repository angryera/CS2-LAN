# Crosshair implementation

The gameplay crosshair is a runtime UGUI hierarchy of rectangles. `Cs2Hud`
creates its viewport host, `CrosshairRenderer` lays out arms, dot, outlines, and
optional outer indicators, and `CrosshairPresenter` reads camera, player,
scope, inventory, and match state. Settings changes reach both the gameplay
presenter and menu preview through `CrosshairPresetStore.SettingsChanged`.

## Aim, recoil, and accuracy

`FirstPersonViewer.ReadAim` supplies yaw and pitch plus the viewer's optional
damage punch. It deliberately excludes weapon recoil. `Cs2LocalMatch` passes
that direction to `Cs2SprayBook.Fill`, which applies the current weapon aim
punch before adding random inaccuracy and spread to each resolved bullet ray.
After a shot, the spray book adds the next recoil kick to its decaying state.

The visible camera already contains `ViewPunch + Punch * ViewScale`, read via
`Cs2LocalMatch.ReadCameraPunch` and applied in
`FirstPersonViewer.ApplyRecoilPunch`. The viewmodel receives a separate extra
offset. Follow Recoil uses the shared `Cs2SprayBook.ApplyAimPunch` calculation
on the viewer's unpunched aim, then projects that pre-random-spread direction
through the **already punched** world camera. The resulting screen offset is
the difference between shot aim and camera center; random spread is never
added to the recoil-follow offset. The same spray decay returns it to rest.

`Cs2SprayBook.ReadLiveSnapshot` computes inaccuracy with the same stance,
movement, airborne, fire-penalty, weapon-mode, and recovery formula that
`Fill` samples for a shot. The presenter uses the snapshot's inaccuracy and
spread; it does not adjust gameplay accuracy. The dynamic distance is an
approximate screen projection of their summed cone magnitudes, scaled and
clamped by settings. This is a display convention, **not** a probability
boundary or a promise that every shot lands inside the arms. Static ignores
the distance. Hybrid leaves the inner arms fixed and moves outer indicators.

## Units and placement

Length, thickness, gap, dot size, and outline thickness use the HUD's 1920×1080
CanvasScaler reference UI units. Gap is measured from the viewport center to
the *inner edge* of an arm, and can be negative. Outline expands out from the
fill without changing that inner edge or the configured fill size. Visible
sizes and positions snap to physical pixels; dimensions never invert.

The gameplay host follows `FirstPersonViewer.ViewCamera.pixelRect`, so a camera
using a partial viewport gets its own center, and the host clips expansion to
that viewport. Dynamic spread uses the camera's
current vertical FOV and viewport height. The menu preview uses another
`CrosshairRenderer` with local simulation values and does not access player
movement, recoil, ammunition, or the spray book.

## Visibility and storage

Weapon policies are category and state based: melee, utility, reload, the
viewer's no-clip flight sprint, and scoped use are configurable. The normal
crosshair always hides for the four sniper rifles, even when unzoomed, and when
an actual scope overlay is visible to avoid two
reticles. It also hides while spectating, dead, or in blocking menus. On-foot
Shift is a walk modifier, so it is not treated as sprinting.

`CrosshairSettings` validates configuration. `CrosshairPresetStore` saves the
active configuration and user presets in the same PlayerPrefs system as the
rest of the settings menu, with schema migration and safe fallback. Menu slider
drags update the live configuration and defer JSON serialization until the
settings menu closes; explicit preset actions also flush pending edits. Built-in
presets remain separate and immutable. `CrosshairShareCodec` uses a bounded,
versioned `CS2VIEW-XH-2-` string with checksum and strict validation. It is a
project format; official CS2 share codes are not decoded. The panel previews a
valid import before replacing active settings. Values in a share string have
0.01 reference-unit precision and 8-bit RGB/opacity precision.

## Verification

Run the Edit mode checks with the Unity 2021.3.45f2 editor:

```powershell
& 'C:\Program Files\Unity\Hub\Editor\2021.3.45f2\Editor\Unity.exe' -batchmode -nographics -quit -projectPath 'D:\Work\CS2\UnityProject' -logFile 'D:\Work\CS2\UnityProject\Logs\CrosshairVerification.log' -executeMethod CrosshairVerification.Verify
& 'C:\Program Files\Unity\Hub\Editor\2021.3.45f2\Editor\Unity.exe' -batchmode -nographics -quit -projectPath 'D:\Work\CS2\UnityProject' -logFile 'D:\Work\CS2\UnityProject\Logs\CrosshairMenuVerification.log' -executeMethod SettingsMenuVerification.Verify
& 'C:\Program Files\Unity\Hub\Editor\2021.3.45f2\Editor\Unity.exe' -batchmode -nographics -projectPath 'D:\Work\CS2\UnityProject' -logFile 'D:\Work\CS2\UnityProject\Logs\CrosshairPlayProbe.log' -executeMethod CrosshairPlayProbe.Run
```

These cover settings recovery, presets, sharing, geometry, shot-accuracy
parity, and the six-page settings UI. The Play mode probe checks partial
viewport placement, scope/menu/death/spectator visibility, static and dynamic
behavior against live accuracy, and recoil projection. Run these commands one
at a time; the Play probe exits the Editor itself after completing.
