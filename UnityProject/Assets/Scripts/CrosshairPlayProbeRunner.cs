#if UNITY_EDITOR
using System;
using System.Collections;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Live Dust II checks started by CrosshairPlayProbe.Run. This lives outside
/// Editor so Unity can attach it to a GameObject in Play mode.
/// </summary>
public sealed class CrosshairPlayProbeRunner : MonoBehaviour
{
    private const string ArmKey = "Cs2.CrosshairPlayProbe.Armed";
    private const string ActivePreferenceKey = "Cs2Viewer.Crosshair.Active";
    private const BindingFlags PrivateInstance =
        BindingFlags.Instance | BindingFlags.NonPublic;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        if (!SessionState.GetBool(ArmKey, false) ||
            FindObjectOfType<CrosshairPlayProbeRunner>() != null) return;
        new GameObject("Crosshair integration play probe")
            .AddComponent<CrosshairPlayProbeRunner>();
    }

    private void Start()
    {
        StartCoroutine(Run());
    }

    private IEnumerator Run()
    {
        Cs2LocalMatch match = null;
        FirstPersonViewer viewer = null;
        Cs2WeaponInventory inventory = null;
        CrosshairPresenter presenter = null;
        Cs2GameUi gameUi = null;
        Cs2Scope scope = null;
        Camera camera = null;
        RectTransform viewport = null;
        RectTransform geometry = null;
        RectTransform left = null;
        Canvas canvas = null;
        float deadline = Time.realtimeSinceStartup + 150f;
        while (Time.realtimeSinceStartup < deadline)
        {
            match = Cs2LocalMatch.Instance;
            viewer = match != null ? match.GetComponent<FirstPersonViewer>() : null;
            inventory = match != null ? match.GetComponent<Cs2WeaponInventory>() : null;
            presenter = match != null ? match.GetComponent<CrosshairPresenter>() : null;
            gameUi = match != null ? match.GetComponent<Cs2GameUi>() : null;
            scope = match != null ? match.GetComponent<Cs2Scope>() : null;
            camera = viewer != null ? viewer.ViewCamera : null;
            Transform hud = match != null ? match.transform.Find("CS2 HUD") : null;
            Transform viewportObject = hud != null ? hud.Find("Crosshair viewport") : null;
            viewport = viewportObject as RectTransform;
            geometry = viewport != null ? viewport.Find("Crosshair geometry") as RectTransform : null;
            left = geometry != null ? geometry.Find("Inner left") as RectTransform : null;
            canvas = hud != null ? hud.GetComponent<Canvas>() : null;
            if (match != null && match.IsRunning && match.ShotsCount &&
                match.PlayerBody != null && match.PlayerBody.IsAlive &&
                viewer != null && !viewer.IsUiInputBlocked &&
                !viewer.IsDeathViewActive && inventory != null &&
                !string.IsNullOrEmpty(inventory.ActiveWeaponId) &&
                presenter != null && gameUi != null &&
                !gameUi.IsGameplayInputBlocked && scope != null &&
                !scope.IsZoomed && camera != null && camera.enabled &&
                viewport != null && geometry != null && left != null &&
                canvas != null && Screen.width > 1 && Screen.height > 1 &&
                Time.unscaledDeltaTime > 0f) break;
            yield return null;
        }

        if (match == null || !match.IsRunning || !match.ShotsCount ||
            match.PlayerBody == null || !match.PlayerBody.IsAlive ||
            viewer == null || viewer.IsUiInputBlocked ||
            viewer.IsDeathViewActive || inventory == null ||
            string.IsNullOrEmpty(inventory.ActiveWeaponId) ||
            presenter == null || gameUi == null ||
            gameUi.IsGameplayInputBlocked || scope == null || scope.IsZoomed ||
            camera == null || !camera.enabled || viewport == null ||
            geometry == null || left == null || canvas == null ||
            Screen.width <= 1 || Screen.height <= 1 ||
            Time.unscaledDeltaTime <= 0f)
        {
            Fail("Dust II match, player HUD, or display did not become ready; " +
                "phase=" + (match != null ? match.Phase.ToString() : "missing") +
                " shots=" + (match != null && match.ShotsCount));
            yield break;
        }

        Rect originalCameraRect = camera.rect;
        Quaternion originalCameraRotation = camera.transform.localRotation;
        CrosshairSettings originalSettings = CrosshairPresetStore.Active;
        bool hadActivePreference = PlayerPrefs.HasKey(ActivePreferenceKey);
        string originalPreference = hadActivePreference
            ? PlayerPrefs.GetString(ActivePreferenceKey) : null;
        string originalScopeWeapon = scope.WeaponId;
        FirstPersonViewmodel viewmodel = match.GetComponent<FirstPersonViewmodel>();
        string originalViewmodelWeapon = viewmodel != null ? viewmodel.ActiveWeaponId : null;
        bool originalMenuOpen = gameUi.SettingsMenu != null &&
            gameUi.SettingsMenu.IsOpen;
        FieldInfo deathField = typeof(FirstPersonViewer).GetField(
            "deathViewActive", PrivateInstance);
        FieldInfo spectatorField = typeof(Cs2LocalMatch).GetField(
            "spectating", PrivateInstance);
        FieldInfo bookField = typeof(Cs2LocalMatch).GetField(
            "sprays", PrivateInstance);
        MethodInfo presentMethod = typeof(CrosshairPresenter).GetMethod(
            "LateUpdate", PrivateInstance);
        Cs2SprayBook sprayBook = bookField != null
            ? bookField.GetValue(match) as Cs2SprayBook : null;
        FieldInfo spraysField = typeof(Cs2SprayBook).GetField(
            "sprays", PrivateInstance);
        IDictionary sprayEntries = sprayBook != null && spraysField != null
            ? spraysField.GetValue(sprayBook) as IDictionary : null;
        int ownerId = match.PlayerBody.GetInstanceID();
        bool hadSpray = sprayEntries != null && sprayEntries.Contains(ownerId);
        string failure = null;
        try
        {
            Require(presentMethod != null && deathField != null &&
                spectatorField != null && sprayEntries != null,
                "presenter or reversible state access was unavailable");
            Require(!hadSpray,
                "player already had a spray; probe cannot isolate its live state");
            Require(gameUi.SettingsMenu != null && !originalMenuOpen,
                "settings menu was unavailable or already open");
            Require(!match.IsSpectating && !viewer.IsDeathViewActive,
                "player entered death or spectator view before the probe");

            CrosshairSettings settings = CrosshairSettings.Defaults();
            settings.Mode = CrosshairMode.Static;
            settings.Length = 8f;
            settings.Thickness = 2f;
            settings.Gap = 4f;
            settings.FollowRecoil = false;
            settings.HideWhenScoped = false;
            settings.DynamicResponseSpeed = 30f;
            settings.DynamicMaxExpansion = 200f;
            CrosshairPresetStore.SetActive(settings);
            Present(presenter, presentMethod);
            Require(geometry.gameObject.activeSelf,
                "baseline crosshair was hidden in active combat");

            Rect partial = new Rect(0.12f, 0.18f, 0.62f, 0.70f);
            camera.rect = partial;
            Present(presenter, presentMethod);
            Rect pixels = camera.pixelRect;
            Near(viewport.anchorMin.x, pixels.xMin / Screen.width,
                "viewport left anchor", 0.002f);
            Near(viewport.anchorMin.y, pixels.yMin / Screen.height,
                "viewport bottom anchor", 0.002f);
            Near(viewport.anchorMax.x, pixels.xMax / Screen.width,
                "viewport right anchor", 0.002f);
            Near(viewport.anchorMax.y, pixels.yMax / Screen.height,
                "viewport top anchor", 0.002f);
            Near(geometry.anchorMin.x, 0.5f,
                "crosshair horizontal viewport center", 0.0001f);
            Near(geometry.anchorMin.y, 0.5f,
                "crosshair vertical viewport center", 0.0001f);
            Near(geometry.anchoredPosition.sqrMagnitude, 0f,
                "static crosshair viewport center offset", 0.0001f);
            camera.rect = originalCameraRect;
            Present(presenter, presentMethod);

            Require(viewmodel != null, "viewmodel was missing for sniper visibility check");
            Require(viewmodel.EquipWeapon("weapon_awp"),
                "AWP could not be equipped for hip-fire visibility check");
            Present(presenter, presentMethod);
            Require(!geometry.gameObject.activeSelf,
                "unzoomed AWP displayed a normal crosshair");
            Require(viewmodel.EquipWeapon(originalViewmodelWeapon),
                "previous weapon could not be restored after AWP check");
            Present(presenter, presentMethod);
            Require(geometry.gameObject.activeSelf,
                "normal crosshair did not return after leaving the AWP");

            scope.SetWeapon("weapon_awp");
            Require(scope.TryCycle() && scope.OverlayVisible,
                "scope overlay could not be activated");
            MethodInfo scopeUpdate = typeof(Cs2Scope).GetMethod(
                "LateUpdate", PrivateInstance);
            Require(scopeUpdate != null, "scope overlay update was missing");
            scopeUpdate.Invoke(scope, null);
            Transform scopeVisual = match.transform.Find("CS2 Scope Overlay/Sniper scope");
            RawImage circle = scopeVisual != null
                ? scopeVisual.Find("Scope circular mask")?.GetComponent<RawImage>() : null;
            RawImage lens = scopeVisual != null
                ? scopeVisual.Find("Scope lens")?.GetComponent<RawImage>() : null;
            Require(scopeVisual != null && scopeVisual.gameObject.activeSelf &&
                circle != null && circle.texture == Resources.Load<Texture2D>("Scopes/scope_circle") &&
                lens != null && lens.texture == Resources.Load<Texture2D>("Scopes/scope_lens"),
                "scoped sniper view did not use the CS2 mask and lens textures");
            Present(presenter, presentMethod);
            Require(!geometry.gameObject.activeSelf,
                "scope overlay did not hide the crosshair");
            scope.Cancel();
            scope.Tick(1f);
            scopeUpdate.Invoke(scope, null);
            scope.SetWeapon(originalScopeWeapon);
            Present(presenter, presentMethod);
            Require(geometry.gameObject.activeSelf,
                "crosshair did not return after the scope overlay closed");

            gameUi.SettingsMenu.SetOpen(true);
            Present(presenter, presentMethod);
            Require(!geometry.gameObject.activeSelf,
                "settings menu did not hide the crosshair");
            gameUi.SettingsMenu.SetOpen(false);
            Present(presenter, presentMethod);
            Require(geometry.gameObject.activeSelf,
                "crosshair did not return after the settings menu closed");

            deathField.SetValue(viewer, true);
            Present(presenter, presentMethod);
            Require(!geometry.gameObject.activeSelf,
                "death view did not hide the crosshair");
            deathField.SetValue(viewer, false);
            spectatorField.SetValue(match, true);
            Present(presenter, presentMethod);
            Require(!geometry.gameObject.activeSelf,
                "spectator view did not hide the crosshair");
            spectatorField.SetValue(match, false);
            Present(presenter, presentMethod);
            Require(geometry.gameObject.activeSelf,
                "crosshair did not return after death and spectator gates cleared");

            string weaponId = inventory.ActiveWeaponId;
            Cs2RecoilWeapon weapon;
            Require(Cs2WeaponRecoilTable.TryGet(weaponId, out weapon),
                "active weapon has no recoil/accuracy profile: " + weaponId);
            Cs2ShotAccuracySnapshot idle;
            Require(match.TryReadCrosshairAccuracy(weaponId, out idle),
                "live accuracy was unavailable before firing");
            float scale = Mathf.Max(canvas.rootCanvas.scaleFactor, 0.01f);
            float focal = camera.pixelHeight * 0.5f /
                Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float idleRadius = (idle.Inaccuracy + idle.Spread) * focal / scale;
            settings.DynamicExpansionScale = Mathf.Clamp(
                40f / Mathf.Max(idleRadius, 1f), 0.1f, 10f);
            CrosshairPresetStore.SetActive(settings);
            Present(presenter, presentMethod);
            float staticLeft = left.anchoredPosition.x;

            CrosshairSettings dynamicSettings = settings.Clone();
            dynamicSettings.Mode = CrosshairMode.Dynamic;
            CrosshairPresetStore.SetActive(dynamicSettings);
            PresentMany(presenter, presentMethod, 250);
            float idleDynamicLeft = left.anchoredPosition.x;

            Cs2RecoilStance stance = new Cs2RecoilStance
            {
                Crouched = viewer.IsDucked,
                Airborne = viewer.IsAirborne,
                SpeedUnits = viewer.HorizontalSpeedUnits
            };
            Vector3 forward;
            Vector3 up;
            viewer.ReadAim(out forward, out up);
            Vector3[] directions = new Vector3[Mathf.Max(1, weapon.Bullets)];
            for (int i = 0; i < 8; i++)
                Require(sprayBook.Fill(ownerId, weapon, Time.time, stance,
                    forward, up, directions) > 0,
                    "could not seed live shot recoil");
            sprayBook.Advance(ownerId, Time.time + 0.05f, stance, null);
            Cs2ShotAccuracySnapshot fired;
            Require(match.TryReadCrosshairAccuracy(weaponId, out fired) &&
                fired.Inaccuracy > idle.Inaccuracy + 0.0001f,
                "live firing inaccuracy did not increase");

            CrosshairPresetStore.SetActive(settings);
            PresentMany(presenter, presentMethod, 3);
            Near(left.anchoredPosition.x, staticLeft,
                "static crosshair moved after shot inaccuracy", 1f / scale);
            CrosshairPresetStore.SetActive(dynamicSettings);
            PresentMany(presenter, presentMethod, 250);
            Require(Mathf.Abs(left.anchoredPosition.x) >
                Mathf.Abs(idleDynamicLeft) + 1f / scale,
                "dynamic crosshair did not expand after live firing inaccuracy");

            viewer.ApplyRecoilPunch();
            CrosshairSettings following = dynamicSettings.Clone();
            following.FollowRecoil = true;
            CrosshairPresetStore.SetActive(following);
            Present(presenter, presentMethod);
            Vector3 shotAim = Cs2SprayBook.ApplyAimPunch(forward, up,
                fired.AimPunchDegrees.x, fired.AimPunchDegrees.y);
            Vector3 projected = camera.WorldToViewportPoint(
                camera.transform.position + shotAim * 100f);
            Rect activePixels = camera.pixelRect;
            Vector2 expected = new Vector2(
                (projected.x - 0.5f) * activePixels.width / scale,
                (projected.y - 0.5f) * activePixels.height / scale);
            expected.x = Mathf.Round(expected.x * scale) / scale;
            expected.y = Mathf.Round(expected.y * scale) / scale;
            Require(projected.z > 0f && expected.magnitude > 1f / scale,
                "shot recoil did not generate a measurable projected offset");
            Near(geometry.anchoredPosition.x, expected.x,
                "follow recoil horizontal direction/projection", 1f / scale);
            Near(geometry.anchoredPosition.y, expected.y,
                "follow recoil vertical direction/projection", 1f / scale);
            CrosshairPresetStore.SetActive(dynamicSettings);
            Present(presenter, presentMethod);
            Near(geometry.anchoredPosition.sqrMagnitude, 0f,
                "disabled follow recoil retained an offset", 0.0001f);
        }
        catch (Exception error)
        {
            failure = error.GetBaseException().Message;
            Debug.LogException(error);
        }
        finally
        {
            camera.rect = originalCameraRect;
            deathField?.SetValue(viewer, false);
            spectatorField?.SetValue(match, false);
            if (gameUi.SettingsMenu != null && !originalMenuOpen)
                gameUi.SettingsMenu.SetOpen(false);
            if (scope.IsZoomed) scope.Cancel();
            scope.Tick(1f);
            if (viewmodel != null && !string.IsNullOrEmpty(originalViewmodelWeapon))
                viewmodel.EquipWeapon(originalViewmodelWeapon);
            scope.SetWeapon(originalScopeWeapon);
            if (!hadSpray && sprayEntries != null)
                sprayEntries.Remove(ownerId);
            CrosshairPresetStore.SetActive(originalSettings);
            if (hadActivePreference)
                PlayerPrefs.SetString(ActivePreferenceKey, originalPreference);
            else
                PlayerPrefs.DeleteKey(ActivePreferenceKey);
            PlayerPrefs.Save();
            viewer.ApplyRecoilPunch();
            camera.transform.localRotation = originalCameraRotation;
            try { Present(presenter, presentMethod); }
            catch (Exception error) { Debug.LogException(error); }
        }

        if (failure != null)
        {
            Fail(failure);
            yield break;
        }
        Debug.Log("CS2 Viewer: crosshair integration play probe passed: " +
            "partial camera viewport, unzoomed sniper and scope/menu/death/spectator visibility, " +
            "static and dynamic live accuracy, and follow-recoil projection.");
        Finish(0);
    }

    private static void Present(CrosshairPresenter presenter, MethodInfo method)
    {
        method.Invoke(presenter, null);
    }

    private static void PresentMany(CrosshairPresenter presenter,
        MethodInfo method, int count)
    {
        for (int i = 0; i < count; i++) Present(presenter, method);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Near(float actual, float expected,
        string label, float tolerance)
    {
        Require(Mathf.Abs(actual - expected) <= tolerance,
            label + ": expected " + expected + ", got " + actual);
    }

    private static void Fail(string message)
    {
        Debug.LogError("CS2 Viewer: crosshair integration play probe failed: " + message);
        Finish(1);
    }

    private static void Finish(int exitCode)
    {
        SessionState.SetBool(ArmKey, false);
        if (Application.isBatchMode) EditorApplication.Exit(exitCode);
        else EditorApplication.ExitPlaymode();
    }
}
#endif
