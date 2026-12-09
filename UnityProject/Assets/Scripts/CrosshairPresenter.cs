using System;
using UnityEngine;

/// <summary>
/// Bridges the player's existing aim, recoil and accuracy state to a visual
/// crosshair. It never changes firing or movement state.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(250)]
public sealed class CrosshairPresenter : MonoBehaviour
{
    private CrosshairRenderer crosshairRenderer;
    private RectTransform viewport;
    private Canvas canvas;
    private FirstPersonViewer viewer;
    private FirstPersonViewmodel viewmodel;
    private Cs2WeaponInventory inventory;
    private Cs2LocalMatch match;
    private Cs2GameUi gameUi;
    private Cs2Scope scope;
    private CrosshairSettings settings;
    private string lastWeaponId;
    private float smoothedExpansion;

    public void Initialize(CrosshairRenderer target, RectTransform viewportRoot,
        Canvas hudCanvas)
    {
        crosshairRenderer = target;
        viewport = viewportRoot;
        canvas = hudCanvas;
        viewer = GetComponent<FirstPersonViewer>();
        viewmodel = GetComponent<FirstPersonViewmodel>();
        inventory = GetComponent<Cs2WeaponInventory>();
        match = GetComponent<Cs2LocalMatch>();
        gameUi = GetComponent<Cs2GameUi>();
        scope = GetComponent<Cs2Scope>();
        settings = CrosshairPresetStore.Active;
        CrosshairPresetStore.SettingsChanged += OnSettingsChanged;
    }

    private void OnSettingsChanged(CrosshairSettings changed)
    {
        settings = changed;
    }

    private void OnDestroy()
    {
        CrosshairPresetStore.SettingsChanged -= OnSettingsChanged;
    }

    private void LateUpdate()
    {
        if (crosshairRenderer == null || viewport == null || settings == null || viewer == null)
            return;
        Camera camera = viewer.ViewCamera;
        if (camera == null) return;
        // Match/UI components are attached to the player after the HUD Awake.
        // Resolve them once they exist, then keep the cached references.
        if (inventory == null) inventory = GetComponent<Cs2WeaponInventory>();
        if (viewmodel == null) viewmodel = GetComponent<FirstPersonViewmodel>();
        if (match == null) match = GetComponent<Cs2LocalMatch>();
        Rect pixels = camera.pixelRect;
        UpdateViewport(pixels);

        string weaponId = inventory != null ? inventory.ActiveWeaponId
            : viewmodel != null ? viewmodel.ActiveWeaponId : null;
        bool visible = ShouldShow(camera, weaponId);
        if (!visible)
        {
            crosshairRenderer.Apply(settings, smoothedExpansion, Vector2.zero, false);
            return;
        }

        Cs2ShotAccuracySnapshot accuracy = default(Cs2ShotAccuracySnapshot);
        bool hasAccuracy = match != null &&
            match.TryReadCrosshairAccuracy(weaponId, out accuracy);
        float scale = canvas != null && canvas.rootCanvas != null
            ? Mathf.Max(canvas.rootCanvas.scaleFactor, 0.01f) : 1f;

        // The cone adds two independent random offsets. Their sum is a useful
        // visual spread magnitude, not a probability contour for actual hits.
        float desiredExpansion = settings.Mode == CrosshairMode.Static || !hasAccuracy
            ? 0f
            : Mathf.Min(settings.DynamicMaxExpansion,
                ProjectConeRadius(accuracy.Inaccuracy + accuracy.Spread,
                    camera, scale) * settings.DynamicExpansionScale);
        if (!string.Equals(lastWeaponId, weaponId, StringComparison.OrdinalIgnoreCase))
        {
            lastWeaponId = weaponId;
            smoothedExpansion = desiredExpansion;
        }
        else
        {
            float blend = 1f - Mathf.Exp(-settings.DynamicResponseSpeed *
                Mathf.Max(0f, Time.unscaledDeltaTime));
            smoothedExpansion = Mathf.Lerp(smoothedExpansion,
                desiredExpansion, blend);
        }

        Vector2 recoilOffset = Vector2.zero;
        if (settings.FollowRecoil && hasAccuracy)
            recoilOffset = ProjectRecoilAim(camera, pixels, scale,
                accuracy.AimPunchDegrees);

        float shotgunExpansion = 0f;
        if (settings.ShotgunSpreadIndicator && hasAccuracy)
        {
            Cs2RecoilWeapon weapon;
            if (Cs2WeaponRecoilTable.TryGet(weaponId, out weapon) && weapon.Bullets > 1)
                shotgunExpansion = Mathf.Min(settings.DynamicMaxExpansion,
                    ProjectConeRadius(accuracy.Spread, camera, scale) *
                    settings.DynamicExpansionScale);
        }
        crosshairRenderer.Apply(settings, smoothedExpansion, recoilOffset, true,
            shotgunExpansion);
    }

    private bool ShouldShow(Camera camera, string weaponId)
    {
        // Cs2GameUi may be attached after Cs2Hud builds its canvas in Awake.
        if (gameUi == null) gameUi = GetComponent<Cs2GameUi>();
        if (!camera.enabled || !camera.gameObject.activeInHierarchy ||
            viewer.IsDeathViewActive || viewer.IsCombatLocked ||
            viewer.IsUiInputBlocked ||
            gameUi != null && gameUi.IsGameplayInputBlocked ||
            match != null && (match.IsSpectating ||
                match.PlayerBody != null && !match.PlayerBody.IsAlive) ||
            string.IsNullOrEmpty(weaponId)) return false;

        // CS2 sniper rifles have no hip-fire crosshair, including during the
        // brief unzoom after a shot. Rifle dot scopes keep the normal crosshair.
        if (Cs2WeaponZoomTable.IsSniper(weaponId)) return false;

        if (scope == null) scope = GetComponent<Cs2Scope>();
        // An active scope overlay is always authoritative: drawing both would
        // produce duplicate reticles even if the user's preference says show.
        if (scope != null && (scope.OverlayVisible ||
            settings.HideWhenScoped && scope.IsZoomed)) return false;
        if (viewmodel != null && viewmodel.IsReloading &&
            !settings.ShowWhenReloading) return false;
        // The viewer walks with Shift on foot. Its only sprint is no-clip flight.
        if (!settings.ShowWhenSprinting && viewer.IsNoClip &&
            (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)))
            return false;

        Cs2WeaponCatalog.WeaponInfo weapon;
        if (Cs2WeaponCatalog.TryGet(weaponId, out weapon))
        {
            if (weapon.Slot == FirstPersonViewmodel.WeaponSlot.Melee &&
                !settings.ShowOnMelee) return false;
            if ((weapon.Slot == FirstPersonViewmodel.WeaponSlot.Grenade ||
                weapon.Slot == FirstPersonViewmodel.WeaponSlot.Equipment) &&
                !settings.ShowOnUtility) return false;
        }
        return true;
    }

    private void UpdateViewport(Rect pixels)
    {
        float width = Mathf.Max(1f, Screen.width);
        float height = Mathf.Max(1f, Screen.height);
        Vector2 min = new Vector2(pixels.xMin / width, pixels.yMin / height);
        Vector2 max = new Vector2(pixels.xMax / width, pixels.yMax / height);
        if (viewport.anchorMin != min) viewport.anchorMin = min;
        if (viewport.anchorMax != max) viewport.anchorMax = max;
    }

    private static float ProjectConeRadius(float tangentMagnitude,
        Camera camera, float uiScale)
    {
        if (tangentMagnitude <= 0f || camera.pixelHeight <= 0) return 0f;
        float focalPixels = camera.pixelHeight * 0.5f /
            Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad);
        return tangentMagnitude * focalPixels / uiScale;
    }

    private Vector2 ProjectRecoilAim(Camera camera, Rect pixels,
        float uiScale, Vector2 aimPunchDegrees)
    {
        Vector3 forward;
        Vector3 up;
        viewer.ReadAim(out forward, out up);
        Vector3 shotAim = Cs2SprayBook.ApplyAimPunch(forward, up,
            aimPunchDegrees.x, aimPunchDegrees.y);
        Vector3 projected = camera.WorldToViewportPoint(
            camera.transform.position + shotAim * 100f);
        if (projected.z <= 0f) return Vector2.zero;
        return new Vector2((projected.x - 0.5f) * pixels.width / uiScale,
            (projected.y - 0.5f) * pixels.height / uiScale);
    }
}
