using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Camera-local CS2 hands and weapons. Official skinned action clips are used
/// when an animated glTF is imported; posed meshes retain procedural motion.
/// </summary>
public struct Cs2WeaponShot
{
    public string WeaponId;
    public bool SecondaryAction;
    public float FireTime;
    public uint InputSequence;
}

[DisallowMultipleComponent]
[RequireComponent(typeof(FirstPersonViewer))]
public sealed class FirstPersonViewmodel : MonoBehaviour
{
    public enum WeaponSlot { Primary, Secondary, Melee, Grenade, Equipment }

    private sealed class WeaponInstance
    {
        public Cs2WeaponCatalog.WeaponInfo Info;
        public bool IsCounterTerrorist;
        public GameObject Root;
        public GameObject AnimatedModel;
        public Cs2SniperLens Lens;
        public bool HasScopedEyePose;
        public Vector3 ScopedLensCenterLocal;
        public float ScopedLensRadius;
        public Cs2ViewmodelPoseBlend PoseBlend;
        public Transform Muzzle;
        public string CurrentSkeletalAction;
        public readonly Dictionary<string, AnimationClip> ActionClips =
            new Dictionary<string, AnimationClip>(StringComparer.OrdinalIgnoreCase);
        public float ActionTime;
        public float ActionDuration;
        public bool HoldLastFrame;
        public int InspectVariantIndex;
        public int Magazine;
        public int Reserve;
        public Transform RevolverCylinder;
        public int RevolverChamberIndex;
        public int RevolverSpinFrom;
        public int RevolverSpinTo;
        public float RevolverSpinTime;
    }

    private const int ViewmodelLayer = 8;
    private static readonly Vector3 RestingRootOffset = new Vector3(0f, 0f, 0.03f);
    private const float DrawDuration = 0.42f;
    private const float FireAnimationDuration = 0.18f;
    // The weapon script has cycle times but no cocking delay field.
    private const float RevolverChargeDuration = 0.2f;
    private const float RevolverPrepareClipEnd = 0.3f;
    private const float RevolverChamberSpinDuration = 0.1f;
    // The XM1014 reload clip inserts four shells; the other tube-fed reload
    // clips insert one. The exported AddAmmo cues decide when ammo is granted.
    private static readonly float[] NovaInsertFallback = { 0.3877551f };
    private static readonly float[] SawedoffInsertFallback = { 0.3846154f };
    private static readonly float[] Xm1014InsertFallback =
        { 0.3297872f, 0.5212766f, 0.712766f, 0.9042553f };
    // These boundaries have matching hand and weapon poses in the imported
    // clips. Keep the opening, repeat the insertion, then play the finish.
    private const float NovaLoopStart = 0.22f;
    private const float NovaLoopEnd = 0.49f;
    private const float SawedoffLoopStart = 0.24f;
    private const float SawedoffLoopEnd = 0.55f;
    private const float Xm1014LoopStart = 0.4f;
    private const float Xm1014LoopEnd = 0.57f;
    private const float ShellLoopPoseBlendDuration = 0.025f;
    // End a short XM1014 reload after its last AddAmmo cue and before the
    // next InsertShell cue. A full clip inserts four shells.
    private static readonly float[] Xm1014ClipEnds = { 0.42f, 0.61f, 0.80f, 1f };
    // The Source 2 gun, knife, and grenade graphs enter Attack immediately.
    private const float AttackPoseBlendDuration = 0f;
    private const float ActionPoseBlendDuration = 0.075f;
    // The official gun, knife, and grenade graphs select inspect entry
    // duration from the prior state's status; their easing differs by family.
    private const float InspectFromIdleBlendDuration = 0.4f;
    private const float InspectFromActionBlendDuration = 0.65f;
    // viewmodel_inspects.vnmgraph_c alternates inspect state copies on
    // action_reset, blending the displayed pose into frame zero in 0.3 s.
    private const float InspectRestartBlendDuration = 0.3f;
    private const float ReloadPoseBlendDuration = 0.2f;
    private const float IdlePoseBlendDuration = 0.2f;
    private const float GrenadeReadyPoseBlendDuration = 0.2f;
    private const float ProceduralRootBlendDuration = 0.1f;
    private const int MaxAutomaticShotsPerFrame = 12;
    private const float SniperFireTapBuffer = 0.15f;
    private const float MeleeDuration = 0.43f;
    private const float GrenadePrimeDuration = 0.22f;
    private const float UtilityUseDuration = 0.58f;
    private const float InspectDuration = 2.1f;

    private readonly Dictionary<string, WeaponInstance> weapons =
        new Dictionary<string, WeaponInstance>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> missingWarnings =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> recentWeapons = new List<string>();
    private HashSet<string> availableResourceKeys;
    private bool availabilityManifestChecked;

    private FirstPersonViewer viewer;
    private Cs2GameUi gameUi;
    private Cs2WeaponInventory inventory;
    private Camera worldCamera;
    private Camera viewmodelCamera;
    private Transform viewmodelRoot;
    private bool deathHidden;
    private float viewmodelFov = Cs2SettingsMenu.DefaultViewmodelFov;
    private Vector3 viewmodelOffset = new Vector3(
        Cs2SettingsMenu.DefaultViewmodelOffsetX,
        Cs2SettingsMenu.DefaultViewmodelOffsetY,
        Cs2SettingsMenu.DefaultViewmodelOffsetZ);
    private int originalWorldCullingMask;
    private WeaponInstance activeWeapon;
    private bool isCounterTerrorist;
    private bool wasCursorLocked;
    private Vector3 lastPosition;
    private float bobPhase;
    private float bobWeight;
    private float swayX;
    private float swayY;
    private float recoil;
    private float drawTime;
    private float drawDuration = DrawDuration;
    private bool pendingDraw;
    private float reloadTime;
    private float reloadDuration;
    private bool shellReloadActive;
    private bool shellReloadInserted;
    private int shellReloadNextInsert;
    private int shellReloadInsertsPerCycle;
    private int shellReloadCueStartIndex;
    private float shellReloadClipStart;
    private float shellReloadClipEnd = 1f;
    private float[] shellReloadInsertFractions;
    private float fireCooldown;
    private bool automaticTriggerHeld;
    private bool sniperShotQueued;
    private float sniperShotQueuedAt;
    private float revolverChargeTime;
    private uint inputSequence;
    private float fireAnimationTime;
    private float fireAnimationDuration = FireAnimationDuration;
    private float meleeTime;
    private float meleeDuration = MeleeDuration;
    private float inspectTime;
    private float inspectDuration = InspectDuration;
    private bool proceduralRootBlending;
    private float proceduralRootBlendTime;
    private Vector3 proceduralRootBlendPosition;
    private Quaternion proceduralRootBlendRotation;
    private bool isLeftHanded;
    private float utilityUseTime;
    private float utilityUseDuration = UtilityUseDuration;
    private string utilityActionName = "throw";
    private WeaponInstance pendingConsumable;
    private bool grenadePrimed;
    private bool grenadeUnderhand;
    private bool grenadeBothButtons;
    private bool grenadeReleaseRequested;
    private float grenadePrimeTime;
    private float grenadeReleaseTime;
    private string pendingGrenadeId;
    private uint pendingGrenadeActionSequence;
    private float pendingGrenadeStrength;
    private float pendingGrenadeReleaseTime;
    private float pendingGrenadeConstructTime;
    private Cs2Scope scope;
    private int appliedScopeLevel = -1;

    public event Action<string> ConsumableUsed;
    public event Action<Cs2WeaponShot> ShotFired;

    public WeaponSlot ActiveSlot => activeWeapon != null ? activeWeapon.Info.Slot : WeaponSlot.Primary;
    public string ActiveWeaponId => activeWeapon != null ? activeWeapon.Info.Id : string.Empty;
    public string ActiveWeaponName => activeWeapon != null ? activeWeapon.Info.DisplayName : string.Empty;
    public Transform MuzzleTransform => activeWeapon != null ? activeWeapon.Muzzle : null;
    public Camera ViewmodelCamera => viewmodelCamera;
    public bool IsDeathHidden => deathHidden;
    public int MagazineAmmo => activeWeapon != null ? activeWeapon.Magazine : 0;
    public int MagazineCapacity => activeWeapon != null ? activeWeapon.Info.MagazineSize : 0;
    public int ReserveAmmo => activeWeapon != null ? activeWeapon.Reserve : 0;
    public bool UsesAmmo => activeWeapon != null && activeWeapon.Info.MagazineSize > 0;
    public bool IsReloading => reloadTime > 0f;
    public bool IsConsumableUsePending => pendingConsumable != null;
    public bool IsInspecting => inspectTime > 0f;
    public string ActiveSkeletalAction => activeWeapon != null
        ? activeWeapon.CurrentSkeletalAction : null;
    public float ActiveSkeletalActionTime => activeWeapon != null
        ? activeWeapon.ActionTime : 0f;
    public float ActiveSkeletalActionDuration => activeWeapon != null
        ? activeWeapon.ActionDuration : 0f;
    public bool IsLeftHanded => isLeftHanded;
    public float ViewmodelFov => viewmodelFov;
    public Vector3 ViewmodelOffset => viewmodelOffset;

    /// <summary>Keep the final URP camera active while hiding first-person
    /// hands during the local player's death view.</summary>
    public void SetDeathHidden(bool hidden)
    {
        deathHidden = hidden;
        if (viewmodelRoot != null)
            viewmodelRoot.gameObject.SetActive(!hidden);
    }

    public void SetTeam(bool counterTerrorist)
    {
        if (isCounterTerrorist == counterTerrorist) return;
        isCounterTerrorist = counterTerrorist;
        if (activeWeapon != null)
            EquipWeapon(activeWeapon.Info.Id);
    }

    public void SetViewmodelSettings(float fov, Vector3 offset)
    {
        if (!Cs2SettingsMenu.IsValidViewmodelFov(fov) ||
            !Cs2SettingsMenu.IsValidViewmodelOffset(offset)) return;
        viewmodelFov = fov;
        viewmodelOffset = offset;
        if (viewmodelCamera != null)
            viewmodelCamera.fieldOfView = ToVerticalViewmodelFov(fov);
    }

    private static float ToVerticalViewmodelFov(float horizontalFov)
    {
        // CS2's value is horizontal at 4:3. Unity stores the vertical angle.
        return 2f * Mathf.Atan(Mathf.Tan(horizontalFov * Mathf.Deg2Rad * 0.5f)
            / (4f / 3f)) * Mathf.Rad2Deg;
    }

    private void Awake()
    {
        SetViewmodelSettings(
            Cs2SettingsMenu.LoadViewmodelFov(Cs2SettingsMenu.DefaultViewmodelFov),
            Cs2SettingsMenu.LoadViewmodelOffset(new Vector3(
                Cs2SettingsMenu.DefaultViewmodelOffsetX,
                Cs2SettingsMenu.DefaultViewmodelOffsetY,
                Cs2SettingsMenu.DefaultViewmodelOffsetZ)));
        Initialize();
        if (viewmodelRoot != null && activeWeapon == null)
            EquipWeapon("weapon_glock");
    }

    private void Initialize()
    {
        if (viewmodelRoot != null) return;
        viewer = GetComponent<FirstPersonViewer>();
        gameUi = GetComponent<Cs2GameUi>();
        inventory = GetComponent<Cs2WeaponInventory>();
        worldCamera = GetComponentInChildren<Camera>(true);
        if (worldCamera == null)
        {
            Debug.LogError("FirstPersonViewmodel needs the player's camera.", this);
            enabled = false;
            return;
        }
        CreateViewmodelCamera();
        lastPosition = transform.position;
    }

    private void CreateViewmodelCamera()
    {
        int mask = 1 << ViewmodelLayer;
        originalWorldCullingMask = worldCamera.cullingMask;
        worldCamera.cullingMask &= ~mask;

        GameObject cameraObject = new GameObject("First Person Viewmodel Camera");
        cameraObject.transform.SetParent(worldCamera.transform, false);
        viewmodelCamera = cameraObject.AddComponent<Camera>();
        viewmodelCamera.CopyFrom(worldCamera);
        viewmodelCamera.clearFlags = CameraClearFlags.Depth;
        viewmodelCamera.cullingMask = mask;
        viewmodelCamera.depth = worldCamera.depth + 1f;
        viewmodelCamera.nearClipPlane = 0.01f;
        viewmodelCamera.farClipPlane = 10f;
        viewmodelCamera.fieldOfView = ToVerticalViewmodelFov(viewmodelFov);
        viewmodelCamera.useOcclusionCulling = false;

        Cs2PostProcessing worldPost = worldCamera.GetComponent<Cs2PostProcessing>();
        if (worldPost == null)
            worldPost = worldCamera.gameObject.AddComponent<Cs2PostProcessing>();
        Cs2PostProcessing finalPost = cameraObject.AddComponent<Cs2PostProcessing>();
        finalPost.CopySettingsFrom(worldPost);
        worldPost.SetFinalCamera(viewmodelCamera);

        viewmodelRoot = new GameObject("Hands and Weapons").transform;
        // Keep the weapon at the player's eye while the overlay camera moves
        // toward a dot scope. Parenting it to that camera cancels the move.
        viewmodelRoot.SetParent(worldCamera.transform, false);
        viewmodelRoot.gameObject.layer = ViewmodelLayer;

        ViewmodelLighting.Create(cameraObject.transform, mask);
        // URP replaces the screen for every base camera. Stack this one so the
        // weapon draws on the map instead of clearing it.
        Cs2UrpCameras.UseAsOverlay(worldCamera, viewmodelCamera);
    }

    public bool IsWeaponAvailable(string weaponId)
    {
        Cs2WeaponCatalog.WeaponInfo info;
        if (!Cs2WeaponCatalog.TryGet(weaponId, out info)) return false;
        if (!availabilityManifestChecked)
        {
            availabilityManifestChecked = true;
            TextAsset manifest = Resources.Load<TextAsset>("Viewmodels/available");
            if (manifest != null)
            {
                availableResourceKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string line in manifest.text.Split(new[] { '\r', '\n' },
                    StringSplitOptions.RemoveEmptyEntries))
                {
                    string key = line.Trim();
                    if (key.Length > 0 && !key.StartsWith("#", StringComparison.Ordinal))
                        availableResourceKeys.Add(key);
                }
            }
        }
        if (availableResourceKeys != null)
            return availableResourceKeys.Contains(info.ResourceKey);
        string path = "Viewmodels/" + info.ResourceKey;
        return Resources.Load<GameObject>(path + "/arms/arms") != null
            && Resources.Load<GameObject>(path + "/weapon/weapon") != null;
    }

    public bool EquipWeapon(string weaponId)
    {
        Cs2WeaponCatalog.WeaponInfo info;
        if (!Cs2WeaponCatalog.TryGet(weaponId, out info)) return false;
        Initialize();
        if (viewmodelRoot == null) return false;
        if (activeWeapon != null &&
            activeWeapon.IsCounterTerrorist == isCounterTerrorist &&
            string.Equals(activeWeapon.Info.Id, info.Id, StringComparison.OrdinalIgnoreCase))
            return true;

        string cacheKey = WeaponCacheKey(info.Id);
        WeaponInstance next;
        if (!weapons.TryGetValue(cacheKey, out next))
        {
            next = CreateWeapon(info);
            if (next == null) return false;
            weapons.Add(cacheKey, next);
        }
        if (activeWeapon != null)
        {
            if (!string.Equals(activeWeapon.Info.Id, info.Id,
                StringComparison.OrdinalIgnoreCase))
            {
                recentWeapons.RemoveAll(id => string.Equals(id, activeWeapon.Info.Id,
                    StringComparison.OrdinalIgnoreCase));
                recentWeapons.Insert(0, activeWeapon.Info.Id);
                if (recentWeapons.Count > 12)
                    recentWeapons.RemoveRange(12, recentWeapons.Count - 12);
            }
            else if (activeWeapon.IsCounterTerrorist != next.IsCounterTerrorist)
            {
                next.Magazine = activeWeapon.Magazine;
                next.RevolverChamberIndex = activeWeapon.RevolverChamberIndex;
                next.RevolverSpinTime = 0f;
                next.Reserve = activeWeapon.Reserve;
            }
            activeWeapon.Root.SetActive(false);
        }
        activeWeapon = next;
        automaticTriggerHeld = false;
        sniperShotQueued = false;
        next.Root.SetActive(true);
        appliedScopeLevel = -1;
        PushScopeWeapon();
        ResetActionTimers();
        StartDrawWhenVisible();
        recoil = 0f;
        return true;
    }

    public void ReplenishWeapon(string weaponId)
    {
        WeaponInstance weapon;
        if (weaponId != null && weapons.TryGetValue(WeaponCacheKey(weaponId), out weapon))
        {
            weapon.Magazine = weapon.Info.MagazineSize;
            weapon.Reserve = weapon.Info.ReserveAmmo;
            weapon.RevolverChamberIndex = 0;
            weapon.RevolverSpinTime = 0f;
            if (weapon == activeWeapon)
            {
                // A fresh purchase replaces the previous copy, including an
                // unfinished reload or grenade throw.
                ResetActionTimers();
                StartDrawWhenVisible();
                recoil = 0f;
            }
        }
    }

    public void ResetAfterDrop()
    {
        // A LAN drop grant can arrive after the player began a throw. The
        // host already removed this item, so that pending use must be canceled.
        pendingConsumable = null;
        pendingGrenadeId = null;
        pendingGrenadeActionSequence = 0;
        ResetActionTimers();
        StartDrawWhenVisible();
    }

    /// <summary>Begin a fresh round without carrying an unfinished action or
    /// partially spent cached magazine into the next spawn.</summary>
    public void ResetForRound(string spawnWeaponId)
    {
        // A released grenade or fired Zeus has already been used even if its
        // animation was interrupted by the round ending.
        ResetActionTimers();
        pendingGrenadeId = null;
        pendingGrenadeActionSequence = 0;
        pendingGrenadeConstructTime = 0f;
        foreach (WeaponInstance weapon in weapons.Values)
        {
            weapon.Magazine = weapon.Info.MagazineSize;
            weapon.Reserve = weapon.Info.ReserveAmmo;
            weapon.RevolverChamberIndex = 0;
            weapon.RevolverSpinTime = 0f;
        }

        bool sameWeapon = activeWeapon != null &&
            activeWeapon.IsCounterTerrorist == isCounterTerrorist &&
            string.Equals(activeWeapon.Info.Id, spawnWeaponId,
                StringComparison.OrdinalIgnoreCase);
        if (!string.IsNullOrEmpty(spawnWeaponId))
            EquipWeapon(spawnWeaponId);
        if (string.IsNullOrEmpty(spawnWeaponId) || sameWeapon)
            StartDrawWhenVisible();
        if (!string.IsNullOrEmpty(spawnWeaponId)) recentWeapons.Clear();
        automaticTriggerHeld = false;
        wasCursorLocked = false;
        recoil = 0f;
        if (scope != null) scope.Cancel();
    }

    private WeaponInstance CreateWeapon(Cs2WeaponCatalog.WeaponInfo info)
    {
        string path = "Viewmodels/" + info.ResourceKey;
        GameObject root = new GameObject(info.DisplayName);
        root.transform.SetParent(viewmodelRoot, false);
        root.layer = ViewmodelLayer;
        root.SetActive(false);
        WeaponInstance instance = new WeaponInstance
        {
            Info = info, IsCounterTerrorist = isCounterTerrorist, Root = root,
            Magazine = info.MagazineSize, Reserve = info.ReserveAmmo
        };
        if (isCounterTerrorist && TryAddAnimatedModel(instance,
            "Viewmodels/ct/" + info.ResourceKey + "/animated/animated"))
            return instance;
        if (TryAddAnimatedModel(instance, path + "/animated/animated"))
            return instance;
        GameObject armsPrefab = Resources.Load<GameObject>(path + "/arms/arms");
        GameObject weaponPrefab = Resources.Load<GameObject>(path + "/weapon/weapon");
        if (armsPrefab == null || weaponPrefab == null)
        {
            if (missingWarnings.Add(info.Id))
                Debug.LogWarning("Missing first-person viewmodel for " + info.Id + " at " + path, this);
            Destroy(root);
            return null;
        }
        GameObject arms = AddModel(armsPrefab, root.transform, "Arms");
        GameObject weapon = AddModel(weaponPrefab, root.transform, "Weapon");
        Cs2SniperLens.Apply(weapon, info.Id);
        ViewmodelMaterialCalibration.Apply(arms);
        ViewmodelMaterialCalibration.Apply(weapon);
        instance.Lens = weapon.GetComponent<Cs2SniperLens>();
        if (!AttachWeaponToHands(arms.transform, weapon.transform))
        {
            Destroy(root);
            return null;
        }
        instance.Muzzle = FindBone(weapon.transform, "muzzle") ??
            FindBone(arms.transform, "wpnTip");
        return instance;
    }

    private string WeaponCacheKey(string weaponId)
    {
        return (isCounterTerrorist ? "ct/" : "t/") + weaponId;
    }

    private bool TryAddAnimatedModel(WeaponInstance instance, string resourcePath)
    {
        GameObject prefab = Resources.Load<GameObject>(resourcePath);
        if (prefab == null) return false;
        AnimationClip[] importedClips = Resources.LoadAll<AnimationClip>(resourcePath);
        if (importedClips == null || importedClips.Length == 0) return false;

        GameObject model = Instantiate(prefab, instance.Root.transform, false);
        model.name = "Animated Hands and Weapon";
        SetLayerAndShadows(model.transform);
        Cs2SniperLens.Apply(model, instance.Info.Id);
        ViewmodelMaterialCalibration.Apply(model);
        instance.Lens = model.GetComponent<Cs2SniperLens>();
        if (model.GetComponentsInChildren<SkinnedMeshRenderer>(true).Length < 2)
        {
            model.SetActive(false);
            Destroy(model);
            return false;
        }

        // glTFast imports Mecanim clips without a controller. Sample their
        // transform curves directly against the imported model's hierarchy.
        // Unity's Legacy Animation component accepts cloned clips here but
        // leaves the skinned model in its idle pose in the player.
        foreach (Animator animator in model.GetComponentsInChildren<Animator>(true))
            animator.enabled = false;
        foreach (Animation animation in model.GetComponentsInChildren<Animation>(true))
            animation.enabled = false;
        try
        {
            foreach (AnimationClip imported in importedClips)
            {
                if (imported == null || imported.empty) continue;
                string action = GetActionName(imported.name);
                // Static one-frame actions are valid poses. In particular,
                // ironsight_fidget is the AUG / SG 553 scoped idle.
                if (action == null || instance.ActionClips.ContainsKey(action)) continue;
                instance.ActionClips.Add(action, imported);
            }
            if (!instance.ActionClips.ContainsKey("idle"))
                throw new InvalidOperationException("Animated viewmodel has no idle clip.");
            instance.AnimatedModel = model;
            instance.PoseBlend = new Cs2ViewmodelPoseBlend(model);
            AnimationClip scopedIdle;
            AnimationClip hipIdle;
            if (instance.Lens != null &&
                instance.ActionClips.TryGetValue("ironsight_fidget", out scopedIdle) &&
                instance.ActionClips.TryGetValue("idle", out hipIdle))
            {
                // Cache the authored aimed lens position once. Following the
                // live fire clip with the eye makes automatic shots flicker.
                scopedIdle.SampleAnimation(model, 0f);
                Vector3 center, forward;
                float radius;
                if (instance.Lens.TryGetLensPose(out center, out forward, out radius))
                {
                    instance.ScopedLensCenterLocal =
                        instance.Root.transform.InverseTransformPoint(center);
                    instance.ScopedLensRadius = radius;
                    instance.HasScopedEyePose = true;
                }
                instance.PoseBlend.Sample(hipIdle, 0f, 0f);
            }
            if (instance.Info.Id == "weapon_revolver")
                instance.RevolverCylinder = FindBone(model.transform, "cylinder");
            instance.Muzzle = FindBone(model.transform, "muzzle") ??
                FindBone(model.transform, "wpnTip");
            return true;
        }
        catch (Exception error)
        {
            if (missingWarnings.Add(instance.Info.Id + "_animation"))
                Debug.LogWarning("Animated viewmodel could not play for "
                    + instance.Info.Id + ": " + error.Message, this);
            instance.ActionClips.Clear();
            instance.PoseBlend = null;
            model.SetActive(false);
            Destroy(model);
            return false;
        }
    }

    private static string GetActionName(string importedName)
    {
        if (string.IsNullOrEmpty(importedName)) return null;
        string name = importedName.ToLowerInvariant();
        int slash = name.LastIndexOf('/');
        if (slash >= 0) name = name.Substring(slash + 1);
        if (name.Length == 0 || name.Length > 48) return null;
        foreach (char character in name)
        {
            if ((character < 'a' || character > 'z') &&
                (character < '0' || character > '9') && character != '_')
                return null;
        }
        return name;
    }

    private static GameObject AddModel(GameObject prefab, Transform parent, string name)
    {
        GameObject model = Instantiate(prefab, parent, false);
        model.name = name;
        SetLayerAndShadows(model.transform);
        foreach (Animation animation in model.GetComponentsInChildren<Animation>(true))
            animation.enabled = false;
        foreach (Animator animator in model.GetComponentsInChildren<Animator>(true))
            animator.enabled = false;
        return model;
    }

    private bool AttachWeaponToHands(Transform arms, Transform weaponRoot)
    {
        Transform handAttachment = FindBone(arms, "wpn");
        Transform weaponAttachment = FindBone(weaponRoot, "weapon");
        if (handAttachment == null || weaponAttachment == null)
        {
            Debug.LogWarning("Viewmodel is missing its hand or weapon attachment bone.", this);
            return false;
        }
        Vector3 rootToBonePosition = weaponRoot.InverseTransformPoint(weaponAttachment.position);
        Quaternion rootToBoneRotation = Quaternion.Inverse(weaponRoot.rotation) * weaponAttachment.rotation;
        weaponRoot.SetParent(handAttachment, false);
        weaponRoot.localRotation = Quaternion.Inverse(rootToBoneRotation);
        weaponRoot.localPosition = -(weaponRoot.localRotation * rootToBonePosition);
        weaponRoot.localScale = Vector3.one;
        return true;
    }

    private static Transform FindBone(Transform root, string boneName)
    {
        if (root.name == boneName) return root;
        for (int i = 0; i < root.childCount; i++)
        {
            Transform result = FindBone(root.GetChild(i), boneName);
            if (result != null) return result;
        }
        return null;
    }

    private static void SetLayerAndShadows(Transform root)
    {
        root.gameObject.layer = ViewmodelLayer;
        Renderer renderer = root.GetComponent<Renderer>();
        if (renderer != null)
        {
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }
        for (int i = 0; i < root.childCount; i++)
            SetLayerAndShadows(root.GetChild(i));
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        float cooldownAfterFrame = fireCooldown - dt;
        fireCooldown = Mathf.Max(0f, cooldownAfterFrame);
        drawTime = Mathf.Max(0f, drawTime - dt);
        fireAnimationTime = Mathf.Max(0f, fireAnimationTime - dt);
        if (activeWeapon != null)
            activeWeapon.RevolverSpinTime = Mathf.Max(0f,
                activeWeapon.RevolverSpinTime - dt);
        meleeTime = Mathf.Max(0f, meleeTime - dt);
        inspectTime = Mathf.Max(0f, inspectTime - dt);
        grenadePrimeTime = Mathf.Max(0f, grenadePrimeTime - dt);
        if (reloadTime > 0f)
        {
            reloadTime -= dt;
            if (shellReloadActive) AdvanceShellReload();
            if (reloadTime <= 0f && (shellReloadActive || reloadDuration > 0f))
                FinishReload();
        }
        if (utilityUseTime > 0f)
        {
            utilityUseTime -= dt;
            if (utilityUseTime <= 0f) FinishUtilityUse();
        }
        TryConstructPendingGrenade();
        PushScopeWeapon();

        if (inventory == null) inventory = GetComponent<Cs2WeaponInventory>();
        if (gameUi == null) gameUi = GetComponent<Cs2GameUi>();
        bool cursorLocked = viewer != null && viewer.IsCursorLocked && !viewer.IsUiInputBlocked
            && (gameUi == null || !gameUi.IsGameplayInputBlocked);
        Cs2LocalMatch activeMatch = Cs2LocalMatch.Instance;
        bool combatLocked = viewer != null && viewer.IsCombatLocked ||
            activeMatch != null && activeMatch.IsRunning &&
            activeMatch.Phase == Cs2RoundPhase.RoundOver;
        if (pendingDraw && cursorLocked && !combatLocked)
        {
            StartDrawWhenVisible();
            wasCursorLocked = false;
        }
        // Menu hotkeys can change UI state later in this same frame, after
        // this component's Update. Do not let that transition also fire.
        bool menuToggle = Input.GetKeyDown(KeyCode.B) || Input.GetKeyDown(KeyCode.M)
            || Input.GetKeyDown(KeyCode.Escape);
        if (!cursorLocked || !wasCursorLocked || menuToggle || combatLocked)
        {
            automaticTriggerHeld = false;
            sniperShotQueued = false;
            CancelRevolverCharge();
            if (grenadePrimed && (!cursorLocked || menuToggle || combatLocked))
            {
                grenadePrimed = false;
                grenadeUnderhand = false;
                grenadeBothButtons = false;
                grenadeReleaseRequested = false;
                grenadePrimeTime = 0f;
                PlaySkeletalIdle();
            }
            if (!cursorLocked || menuToggle || combatLocked)
            {
                if (scope != null) scope.Cancel();
            }
            wasCursorLocked = cursorLocked && !menuToggle && !combatLocked;
            return;
        }
        wasCursorLocked = true;

        if (grenadePrimed)
        {
            grenadeBothButtons |= Input.GetMouseButton(0) && Input.GetMouseButton(1);
            int button = grenadeUnderhand ? 1 : 0;
            if (Input.GetMouseButtonUp(button) || !Input.GetMouseButton(button))
            {
                if (!grenadeReleaseRequested) grenadeReleaseTime = Time.time;
                grenadeReleaseRequested = true;
            }
            if (grenadeReleaseRequested)
                BeginUtilityUse();
        }

        if (Input.GetKeyDown(KeyCode.Alpha1) || Input.GetKeyDown(KeyCode.Keypad1))
            TryEquipSlot(WeaponSlot.Primary);
        else if (Input.GetKeyDown(KeyCode.Alpha2) || Input.GetKeyDown(KeyCode.Keypad2))
            TryEquipSlot(WeaponSlot.Secondary);
        else if (Input.GetKeyDown(KeyCode.Alpha3) || Input.GetKeyDown(KeyCode.Keypad3))
            TryEquipSlot(WeaponSlot.Melee);
        else if (Input.GetKeyDown(KeyCode.Alpha4) || Input.GetKeyDown(KeyCode.Keypad4))
            TryEquipSlot(WeaponSlot.Grenade);
        else if (Input.GetKeyDown(KeyCode.Alpha5) || Input.GetKeyDown(KeyCode.Keypad5))
            TryEquipSlot(WeaponSlot.Equipment);
        else if (Input.GetKeyDown(KeyCode.Alpha6) || Input.GetKeyDown(KeyCode.Keypad6))
            TryEquipGrenade("weapon_hegrenade");
        else if (Input.GetKeyDown(KeyCode.Alpha7) || Input.GetKeyDown(KeyCode.Keypad7))
            TryEquipGrenade("weapon_flashbang");
        else if (Input.GetKeyDown(KeyCode.Alpha8) || Input.GetKeyDown(KeyCode.Keypad8))
            TryEquipGrenade("weapon_smokegrenade");
        else if (Input.GetKeyDown(KeyCode.Alpha9) || Input.GetKeyDown(KeyCode.Keypad9))
            TryEquipGrenade("weapon_decoy");
        else if (Input.GetKeyDown(KeyCode.Alpha0) || Input.GetKeyDown(KeyCode.Keypad0))
        {
            if (!TryEquipGrenade("weapon_molotov"))
                TryEquipGrenade("weapon_incgrenade");
        }
        else if (Input.GetKeyDown(KeyCode.Q))
            TryEquipPrevious();
        else
        {
            float scroll = Input.GetAxisRaw("Mouse ScrollWheel");
            if (scroll > 0.01f) CycleSlots(-1);
            else if (scroll < -0.01f) CycleSlots(1);
        }

        if (Input.GetKeyDown(KeyCode.F)) StartInspect();
        if (Input.GetKeyDown(KeyCode.H)) isLeftHanded = !isLeftHanded;
        if (Input.GetKeyDown(KeyCode.R)) StartReload();
        if (Input.GetKeyDown(KeyCode.G) && inventory != null &&
            inventory.TryDropActiveWeapon()) return;
        if (activeWeapon == null)
        {
            automaticTriggerHeld = false;
            sniperShotQueued = false;
            CancelRevolverCharge();
            return;
        }
        if (shellReloadActive && shellReloadInserted && reloadTime > 0f &&
            activeWeapon.Magazine > 0 && fireCooldown <= 0f &&
            (Input.GetMouseButtonDown(0) ||
             activeWeapon.Info.Automatic && Input.GetMouseButton(0)))
            CancelShellReload();
        if (activeWeapon.Info.Id == "weapon_revolver")
        {
            automaticTriggerHeld = false;
            sniperShotQueued = false;
            HandleRevolverInput(dt);
            return;
        }
        HandleCombatButtons(Input.GetMouseButtonDown(0), Input.GetMouseButton(0),
            Input.GetMouseButtonDown(1), cooldownAfterFrame);
    }

    private void HandleCombatButtons(bool primaryDown, bool primaryHeld,
        bool secondaryDown, float cooldownAfterFrame)
    {
        // Resolve scope before a same-frame shot so quickscoping uses the
        // scoped firing action and accuracy immediately.
        bool scopeToggled = !grenadePrimed && reloadTime <= 0f &&
            secondaryDown && scope != null && scope.TryCycle();
        // Keep an empty automatic weapon in the held-fire path while reserve
        // ammo remains. The next trigger attempt starts its reload instead of
        // requiring the player to release and press the mouse button again.
        bool automaticHeld = activeWeapon.Info.Automatic && primaryHeld &&
            (activeWeapon.Magazine > 0 || activeWeapon.Reserve > 0) &&
            reloadTime <= 0f &&
            (drawTime <= 0f || Cs2WeaponZoomTable.IsSniper(activeWeapon.Info.Id)) &&
            utilityUseTime <= 0f && !grenadePrimed;
        if (automaticHeld)
        {
            if (automaticTriggerHeld)
                fireCooldown = Mathf.Max(-0.5f, cooldownAfterFrame);
            automaticTriggerHeld = true;
            for (int i = 0; i < MaxAutomaticShotsPerFrame && fireCooldown <= 0f; i++)
            {
                int rounds = activeWeapon.Magazine;
                Fire(false);
                if (activeWeapon.Magazine == rounds) break;
            }
        }
        else
        {
            automaticTriggerHeld = false;
            bool sniperCanQueue = Cs2WeaponZoomTable.IsSniper(activeWeapon.Info.Id) &&
                scope != null && scope.IsZoomed && activeWeapon.Magazine > 0 &&
                reloadTime <= 0f && utilityUseTime <= 0f && !grenadePrimed;
            bool queuedSniper = sniperShotQueued && sniperCanQueue &&
                (primaryHeld || Time.time - sniperShotQueuedAt <= SniperFireTapBuffer);
            if (!queuedSniper) sniperShotQueued = false;
            if (primaryDown && fireCooldown > 0f && sniperCanQueue)
            {
                sniperShotQueued = true;
                sniperShotQueuedAt = Time.time;
            }
            else if (primaryDown || (queuedSniper && fireCooldown <= 0f))
            {
                sniperShotQueued = false;
                Fire(false);
            }
        }
        if (!scopeToggled && (activeWeapon.Info.Slot == WeaponSlot.Grenade ||
             activeWeapon.Info.Slot == WeaponSlot.Melee) && secondaryDown)
            Fire(true);
    }

    private bool TryEquipSlot(WeaponSlot slot)
    {
        if (inventory != null) return inventory.TryEquipSlot(slot);
        string fallback = slot == WeaponSlot.Primary ? "weapon_ak47"
            : slot == WeaponSlot.Secondary ? "weapon_glock"
            : slot == WeaponSlot.Melee ? "weapon_knife" : null;
        return fallback != null && EquipWeapon(fallback);
    }

    private void TryEquipPrevious()
    {
        for (int i = 0; i < recentWeapons.Count; i++)
        {
            string id = recentWeapons[i];
            if (string.Equals(id, ActiveWeaponId, StringComparison.OrdinalIgnoreCase))
                continue;
            if (inventory != null ? inventory.TryEquipWeapon(id) : EquipWeapon(id))
                return;
        }
        if (inventory == null) return;
        for (int slot = 0; slot <= (int)WeaponSlot.Equipment; slot++)
        {
            WeaponSlot candidate = (WeaponSlot)slot;
            if (candidate != ActiveSlot && inventory.TryEquipSlot(candidate))
                return;
        }
    }

    private void CycleSlots(int direction)
    {
        if (inventory == null)
        {
            const int fallbackSlotCount = 3;
            for (int offset = 1; offset < fallbackSlotCount; offset++)
            {
                int index = ((int)ActiveSlot + direction * offset + fallbackSlotCount * 2)
                    % fallbackSlotCount;
                if (TryEquipSlot((WeaponSlot)index)) return;
            }
            return;
        }

        // A wheel step visits each carried grenade, not just the current
        // grenade slot. Repeated 4 still cycles grenades through the inventory.
        List<string> carried = new List<string>();
        for (int slot = 0; slot <= (int)WeaponSlot.Equipment; slot++)
        {
            if ((WeaponSlot)slot == WeaponSlot.Grenade)
            {
                foreach (string grenadeId in inventory.Grenades)
                    if (inventory.IsOwned(grenadeId) && inventory.IsItemAvailable(grenadeId))
                        carried.Add(grenadeId);
            }
            else
            {
                string id = inventory.GetWeaponId((WeaponSlot)slot);
                if (id != null && inventory.IsOwned(id) && inventory.IsItemAvailable(id))
                    carried.Add(id);
            }
        }
        if (carried.Count < 2) return;
        int currentIndex = carried.FindIndex(id =>
            string.Equals(id, ActiveWeaponId, StringComparison.OrdinalIgnoreCase));
        int targetIndex = currentIndex < 0
            ? (direction > 0 ? 0 : carried.Count - 1)
            : (currentIndex + direction + carried.Count) % carried.Count;
        inventory.TryEquipWeapon(carried[targetIndex]);
    }

    private void Fire(bool secondaryAction)
    {
        if (activeWeapon == null || fireCooldown > 0f ||
            (drawTime > 0f && !Cs2WeaponZoomTable.IsSniper(activeWeapon.Info.Id)) ||
            reloadTime > 0f || utilityUseTime > 0f || grenadePrimed) return;
        // The visual draw clip may continue past its 65% firing-ready point.
        // Replace that pose when a sniper shot is actually accepted.
        if (drawTime > 0f) drawTime = 0f;
        sniperShotQueued = false;
        QueueProceduralInspectTransition();
        inspectTime = 0f;
        if (activeWeapon.Info.Slot == WeaponSlot.Melee)
        {
            string action = secondaryAction && HasSkeletalAction("heavy")
                ? "heavy" : "fire";
            meleeDuration = PlaySkeletalAction(action, MeleeDuration);
            meleeTime = meleeDuration;
            fireCooldown = Mathf.Max(activeWeapon.Info.FireInterval, meleeDuration);
            RaiseShot(activeWeapon.Info.Id, secondaryAction);
            return;
        }
        if (activeWeapon.Magazine <= 0)
        {
            if (!activeWeapon.Info.IsConsumable)
            {
                if (activeWeapon.Reserve > 0) StartReload();
                else if (HasSkeletalAction("fire_empty") || HasSkeletalAction("dryfire"))
                {
                    string emptyAction = HasSkeletalAction("fire_empty") ? "fire_empty" : "dryfire";
                    fireAnimationDuration = PlaySkeletalAction(emptyAction, FireAnimationDuration);
                    fireAnimationTime = fireAnimationDuration;
                    fireCooldown = Mathf.Max(0.15f, activeWeapon.Info.FireInterval);
                }
            }
            return;
        }
        if (activeWeapon.Info.IsConsumable)
        {
            if (activeWeapon.Info.Slot == WeaponSlot.Grenade)
            {
                // CS2 primes a grenade on press and throws it on release.
                grenadePrimed = true;
                grenadeUnderhand = secondaryAction;
                grenadeBothButtons = Input.GetMouseButton(0) && Input.GetMouseButton(1);
                grenadeReleaseRequested = false;
                grenadePrimeTime = PlaySkeletalAction("pullpin", GrenadePrimeDuration);
                fireCooldown = grenadePrimeTime;
                Cs2GameplayAudio.Instance?.PlayGrenadePin(activeWeapon.Info.Id);
            }
            else
                BeginUtilityUse();
            return;
        }
        int roundsBeforeShot = activeWeapon.Magazine;
        float shotTime = Time.time + Mathf.Min(0f, fireCooldown);
        activeWeapon.Magazine--;
        if (activeWeapon.Info.Id == "weapon_revolver")
        {
            int previous = activeWeapon.RevolverChamberIndex;
            activeWeapon.RevolverChamberIndex = (previous + 1) & 7;
            activeWeapon.RevolverSpinFrom = previous;
            activeWeapon.RevolverSpinTo = previous + 1;
            activeWeapon.RevolverSpinTime = secondaryAction
                ? RevolverChamberSpinDuration : 0f;
        }
        recoil = Mathf.Min(1.5f, recoil +
            (activeWeapon.Info.Slot == WeaponSlot.Secondary ? 0.72f : 0.56f));
        // The graph restarts Attack at each accepted round without changing
        // the clip rate. Cadence is gameplay state; the pose uses source time.
        float interval = ShotInterval(secondaryAction);
        string shotAction = "fire";
        if (scope != null && scope.IsZoomed && HasSkeletalAction("fire_ironsight"))
            shotAction = "fire_ironsight";
        else if (activeWeapon.Info.Id == "weapon_revolver" && secondaryAction &&
                 HasSkeletalAction("fire_alt1"))
            shotAction = "fire_alt1";
        else if (activeWeapon.Info.Id == "weapon_elite")
        {
            if (roundsBeforeShot == 2 && HasSkeletalAction("fire_rightlast"))
                shotAction = "fire_rightlast";
            else if (roundsBeforeShot == 1 && HasSkeletalAction("fire_leftlast"))
                shotAction = "fire_leftlast";
            else if (activeWeapon.Magazine % 2 == 0 && HasSkeletalAction("fire_left"))
                shotAction = "fire_left";
        }
        bool repeatedScopedShot = shotAction == "fire_ironsight" &&
            IsCurrentSkeletalAction("fire_ironsight");
        float shotBlend = shotAction == "fire_ironsight"
            ? repeatedScopedShot ? 0.065f : 0.03f : -1f;
        fireAnimationDuration = PlaySkeletalAction(shotAction,
            FireAnimationDuration, transitionOverride: shotBlend,
            transitionEasing: repeatedScopedShot
                ? Cs2ViewmodelPoseBlend.Easing.SmoothStep
                : Cs2ViewmodelPoseBlend.Easing.Linear);
        fireAnimationTime = fireAnimationDuration;
        fireCooldown = activeWeapon.Info.Automatic ? fireCooldown + interval : interval;
        RaiseShotAt(activeWeapon.Info.Id, secondaryAction, shotTime);
        if (scope != null) scope.NotifyFired();
    }

    private void HandleRevolverInput(float dt)
    {
        // The accurate primary shot needs a short, uninterrupted hold. The
        // quick secondary shot fires immediately with the recoil table's
        // wider alternate spread and its shorter cycle time.
        if (Input.GetMouseButton(1))
        {
            CancelRevolverCharge();
            if (fireCooldown <= 0f &&
                (activeWeapon.Magazine > 0 || activeWeapon.Reserve > 0 ||
                 Input.GetMouseButtonDown(1)))
                Fire(true);
            return;
        }
        if (!Input.GetMouseButton(0) || drawTime > 0f || reloadTime > 0f ||
            utilityUseTime > 0f || grenadePrimed)
        {
            CancelRevolverCharge();
            return;
        }
        if (activeWeapon.Magazine <= 0)
        {
            CancelRevolverCharge();
            if (fireCooldown <= 0f &&
                (activeWeapon.Reserve > 0 || Input.GetMouseButtonDown(0)))
                Fire(false);
            return;
        }
        // Let the previous shot finish before the next cocking motion. Start
        // only when the remaining cooldown fits the wind-up, so cadence stays
        // at the weapon's configured cycle time while the trigger is held.
        if (revolverChargeTime <= 0f && fireCooldown > RevolverChargeDuration)
            return;
        string prepare = HasSkeletalAction("prepare_shoot_revolver_non_additive")
            ? "prepare_shoot_revolver_non_additive" : "prepare_shoot";
        if (revolverChargeTime <= 0f && HasSkeletalAction(prepare))
        {
            QueueProceduralInspectTransition();
            inspectTime = 0f;
            PlaySkeletalAction(prepare, RevolverChargeDuration, true);
            activeWeapon.HoldLastFrame = true;
        }
        revolverChargeTime = Mathf.Min(RevolverChargeDuration, revolverChargeTime + dt);
        if (revolverChargeTime < RevolverChargeDuration || fireCooldown > 0f) return;
        revolverChargeTime = 0f;
        Fire(false);
    }

    private void CancelRevolverCharge()
    {
        if (revolverChargeTime <= 0f) return;
        revolverChargeTime = 0f;
        if (IsCurrentSkeletalAction("prepare_shoot") ||
            IsCurrentSkeletalAction("prepare_shoot_revolver_non_additive"))
            PlaySkeletalIdle();
    }

    private float ShotInterval(bool secondaryAction)
    {
        float interval = activeWeapon.Info.FireInterval;
        if (activeWeapon.Info.Id == "weapon_revolver")
        {
            Cs2RecoilWeapon revolver;
            if (Cs2WeaponRecoilTable.TryGet(activeWeapon.Info.Id, out revolver))
                interval = revolver.Cycle(secondaryAction ? 1 : 0);
        }
        else
        {
            Cs2ZoomInfo zoom;
            if (Cs2WeaponZoomTable.TryGet(activeWeapon.Info.Id, out zoom))
                interval = zoom.Cycle(scope != null && scope.IsZoomed ? 1 : 0);
        }
        return Mathf.Max(0.04f, interval);
    }

    private void RaiseShot(string weaponId, bool secondaryAction)
    {
        RaiseShotAt(weaponId, secondaryAction, Time.time);
    }

    private void RaiseShotAt(string weaponId, bool secondaryAction, float fireTime)
    {
        if (string.IsNullOrEmpty(weaponId)) return;
        inputSequence++;
        ShotFired?.Invoke(new Cs2WeaponShot
        {
            WeaponId = weaponId,
            SecondaryAction = secondaryAction,
            FireTime = fireTime,
            InputSequence = inputSequence
        });
    }

    private void StartReload()
    {
        if (activeWeapon == null || !UsesAmmo || activeWeapon.Info.IsConsumable ||
            reloadTime > 0f || drawTime > 0f || utilityUseTime > 0f ||
            activeWeapon.Reserve <= 0 || activeWeapon.Magazine >= activeWeapon.Info.MagazineSize)
            return;
        QueueProceduralInspectTransition();
        if (scope != null) scope.Cancel();
        inspectTime = 0f;
        if (Cs2WeaponCatalog.IsShellFed(activeWeapon.Info.Id))
        {
            shellReloadActive = true;
            shellReloadInserted = false;
            StartShellReloadCycle();
            return;
        }
        string action = "reload";
        if (activeWeapon.Magazine == 0)
        {
            if (HasSkeletalAction("reload_empty")) action = "reload_empty";
            else if (HasSkeletalAction("empty_reload")) action = "empty_reload";
        }
        reloadDuration = ReloadActionDuration(action);
        reloadTime = reloadDuration;
        fireCooldown = reloadDuration;
        PlaySkeletalAction(action, reloadDuration, true);
        Cs2GameplayAudio audio = Cs2GameplayAudio.Instance;
        if (audio != null)
        {
            // Some models name their empty clip "empty_reload" while their
            // sound events are attached to the ordinary reload action.
            string audioAction = action == "empty_reload" &&
                audio.CreateReloadSchedule(activeWeapon.Info.Id, action, reloadDuration) == null
                ? "reload" : action;
            audio.BeginReload(activeWeapon.Info.Id, audioAction, reloadDuration);
        }
    }

    private float ReloadActionDuration(string action)
    {
        AnimationClip clip;
        if (activeWeapon.ActionClips.TryGetValue(action, out clip) &&
            clip != null && clip.length > 0f)
            return Mathf.Max(0.25f, clip.length);
        return Mathf.Max(0.25f, Cs2GameplayAudio.ReloadSourceDuration(
            activeWeapon.Info.Id, action, activeWeapon.Info.ReloadSeconds));
    }

    private void StartShellReloadCycle()
    {
        bool xm1014 = activeWeapon.Info.Id == "weapon_xm1014";
        int remaining = Mathf.Min(activeWeapon.Info.MagazineSize - activeWeapon.Magazine,
            activeWeapon.Reserve);
        shellReloadNextInsert = 0;
        shellReloadCueStartIndex = 0;
        if (!shellReloadInserted)
        {
            shellReloadInsertFractions = Cs2GameplayAudio.ReloadAmmoCueTimes(
                activeWeapon.Info.Id, "reload");
            if (shellReloadInsertFractions == null ||
                shellReloadInsertFractions.Length < (xm1014 ? 4 : 1))
                shellReloadInsertFractions = xm1014 ? Xm1014InsertFallback
                    : activeWeapon.Info.Id == "weapon_nova" ? NovaInsertFallback
                    : SawedoffInsertFallback;
        }
        if (xm1014)
        {
            if (!shellReloadInserted)
            {
                shellReloadClipStart = 0f;
                shellReloadInsertsPerCycle = remaining > 4 ? 1 : remaining;
                shellReloadClipEnd = remaining > 4 ? Xm1014LoopStart
                    : Xm1014ClipEnds[remaining - 1];
            }
            else
            {
                shellReloadClipStart = Xm1014LoopStart;
                shellReloadCueStartIndex = 1;
                shellReloadInsertsPerCycle = remaining > 3 ? 1 : remaining;
                shellReloadClipEnd = remaining > 3 ? Xm1014LoopEnd
                    : Xm1014ClipEnds[remaining];
            }
        }
        else
        {
            bool nova = activeWeapon.Info.Id == "weapon_nova";
            shellReloadClipStart = shellReloadInserted
                ? nova ? NovaLoopStart : SawedoffLoopStart : 0f;
            shellReloadClipEnd = remaining == 1 ? 1f
                : nova ? NovaLoopEnd : SawedoffLoopEnd;
            shellReloadInsertsPerCycle = 1;
        }
        reloadDuration = ReloadActionDuration("reload") *
            (shellReloadClipEnd - shellReloadClipStart);
        reloadTime = reloadDuration;
        PlaySkeletalAction("reload", reloadDuration, true,
            shellReloadInserted ? ShellLoopPoseBlendDuration : ReloadPoseBlendDuration);
        Cs2GameplayAudio.Instance?.BeginReload(activeWeapon.Info.Id,
            "reload", reloadDuration, shellReloadClipEnd, shellReloadClipStart);
    }

    private void AdvanceShellReload()
    {
        while (shellReloadActive && shellReloadNextInsert < shellReloadInsertsPerCycle &&
            reloadTime <= reloadDuration *
                (1f - (shellReloadInsertFractions[shellReloadCueStartIndex +
                    shellReloadNextInsert] - shellReloadClipStart) /
                    (shellReloadClipEnd - shellReloadClipStart)))
        {
            InsertReloadShell();
        }
    }

    private void InsertReloadShell()
    {
        shellReloadNextInsert++;
        if (activeWeapon == null || activeWeapon.Reserve <= 0 ||
            activeWeapon.Magazine >= activeWeapon.Info.MagazineSize) return;
        activeWeapon.Magazine++;
        activeWeapon.Reserve--;
        shellReloadInserted = true;
    }

    private void CancelShellReload()
    {
        Cs2GameplayAudio.Instance?.CancelReload();
        reloadTime = 0f;
        reloadDuration = 0f;
        shellReloadActive = false;
        shellReloadInserted = false;
        shellReloadNextInsert = 0;
        shellReloadInsertsPerCycle = 0;
        shellReloadCueStartIndex = 0;
        shellReloadClipStart = 0f;
        shellReloadClipEnd = 1f;
        PlaySkeletalIdle();
    }

    private void FinishReload()
    {
        if (activeWeapon == null) return;
        if (shellReloadActive)
        {
            while (shellReloadNextInsert < shellReloadInsertsPerCycle)
                InsertReloadShell();
            Cs2GameplayAudio.Instance?.CompleteReload();
            if (activeWeapon.Reserve > 0 &&
                activeWeapon.Magazine < activeWeapon.Info.MagazineSize)
                StartShellReloadCycle();
            else
            {
                reloadTime = 0f;
                reloadDuration = 0f;
                shellReloadActive = false;
                shellReloadInserted = false;
                shellReloadNextInsert = 0;
                shellReloadInsertsPerCycle = 0;
                shellReloadCueStartIndex = 0;
                shellReloadClipStart = 0f;
                shellReloadClipEnd = 1f;
                PlaySkeletalIdle();
            }
            return;
        }
        // Detachable magazine reloads keep their existing replacement behavior.
        int transfer = Mathf.Min(activeWeapon.Info.MagazineSize, activeWeapon.Reserve);
        activeWeapon.Magazine = transfer;
        activeWeapon.Reserve -= transfer;
        if (activeWeapon.Info.Id == "weapon_revolver")
        {
            activeWeapon.RevolverChamberIndex = 0;
            activeWeapon.RevolverSpinTime = 0f;
        }
        reloadTime = 0f;
        Cs2GameplayAudio.Instance?.CompleteReload();
        PlaySkeletalIdle();
    }

    private void StartInspect()
    {
        if (activeWeapon == null || drawTime > 0f || reloadTime > 0f ||
            utilityUseTime > 0f || meleeTime > 0f || grenadePrimed) return;
        bool restart = activeWeapon.AnimatedModel != null &&
            IsInspectAction(activeWeapon.CurrentSkeletalAction);
        bool fullyIdle = activeWeapon.AnimatedModel != null &&
            IsIdleAction(activeWeapon.CurrentSkeletalAction) &&
            !activeWeapon.PoseBlend.IsBlending;
        QueueProceduralInspectTransition(true);
        if (scope != null) scope.Cancel();
        string action = restart ? activeWeapon.CurrentSkeletalAction : "inspect";
        if (!restart)
        {
            string[] variants = { "inspect", "inspect_02", "inspect_03" };
            for (int offset = 0; offset < variants.Length; offset++)
            {
                int index = (activeWeapon.InspectVariantIndex + offset) % variants.Length;
                if (!HasSkeletalAction(variants[index])) continue;
                action = variants[index];
                activeWeapon.InspectVariantIndex = (index + 1) % variants.Length;
                break;
            }
        }
        float blendDuration = restart ? InspectRestartBlendDuration
            : fullyIdle ? InspectFromIdleBlendDuration
            : InspectFromActionBlendDuration;
        // The shared inspect restart is InOutQuad for every weapon. Entry is
        // InOutQuad for guns but Linear in the knife and grenade graphs.
        Cs2ViewmodelPoseBlend.Easing easing = restart ||
            (activeWeapon.Info.Slot != WeaponSlot.Melee &&
             activeWeapon.Info.Slot != WeaponSlot.Grenade)
            ? Cs2ViewmodelPoseBlend.Easing.InOutQuad
            : Cs2ViewmodelPoseBlend.Easing.Linear;
        inspectDuration = PlaySkeletalAction(action, InspectDuration, false,
            blendDuration, easing);
        inspectTime = inspectDuration;
    }

    private bool TryEquipGrenade(string weaponId)
    {
        return inventory != null && inventory.TryEquipWeapon(weaponId);
    }

    private void FinishUtilityUse()
    {
        utilityUseTime = 0f;
        WeaponInstance consumed = pendingConsumable;
        pendingConsumable = null;
        if (consumed == null || consumed.Magazine <= 0) return;
        consumed.Magazine--;
        if (consumed.Info.Slot == WeaponSlot.Equipment)
            RaiseShot(consumed.Info.Id, false);
        if (consumed == activeWeapon) PlaySkeletalIdle();
        ConsumableUsed?.Invoke(consumed.Info.Id);
    }

    private void BeginUtilityUse()
    {
        bool underhand = grenadeUnderhand;
        bool mediumThrow = grenadeBothButtons;
        float releaseTime = grenadeReleaseTime;
        grenadePrimed = false;
        grenadeUnderhand = false;
        grenadeBothButtons = false;
        grenadeReleaseRequested = false;
        grenadePrimeTime = 0f;
        if (activeWeapon == null || !activeWeapon.Info.IsConsumable ||
            activeWeapon.Magazine <= 0) return;
        if (activeWeapon.Info.Slot == WeaponSlot.Grenade)
        {
            Cs2GameplayAudio.Instance?.PlayGrenadeThrow(activeWeapon.Info.Id);
            pendingGrenadeId = activeWeapon.Info.Id;
            pendingGrenadeStrength = mediumThrow ? 0.5f : (underhand ? 0f : 1f);
            pendingGrenadeReleaseTime = releaseTime;
            pendingGrenadeConstructTime = releaseTime +
                7f * FirstPersonViewer.MovementTickSeconds;
        }
        pendingConsumable = activeWeapon;
        utilityActionName = activeWeapon.Info.Slot == WeaponSlot.Equipment
            ? "fire" : (underhand && HasSkeletalAction("throw_underhand")
                ? "throw_underhand" : "throw");
        utilityUseDuration = PlaySkeletalAction(utilityActionName, UtilityUseDuration);
        utilityUseTime = utilityUseDuration;
        fireCooldown = utilityUseDuration;
        if (activeWeapon.Info.Slot == WeaponSlot.Grenade &&
            pendingGrenadeId == activeWeapon.Info.Id)
        {
            Cs2LocalMatch match = Cs2LocalMatch.Instance;
            pendingGrenadeActionSequence = match != null
                ? match.GetLanHostPlayerState().ActionSequence : 0;
        }
    }

    private void TryConstructPendingGrenade()
    {
        if (pendingGrenadeId == null || Time.time < pendingGrenadeConstructTime) return;
        if (viewer == null) viewer = GetComponent<FirstPersonViewer>();
        if (viewer == null) return;
        if (viewer.IsJumpThrowLatchPending(pendingGrenadeReleaseTime)) return;

        Vector3 eye;
        Vector3 playerVelocity;
        float yaw;
        float eyePitch;
        viewer.GetGrenadeThrowPose(pendingGrenadeReleaseTime,
            out eye, out yaw, out eyePitch, out playerVelocity);

        float strength = pendingGrenadeStrength;
        float factor = strength == 0.5f ? 0.65f : 0.3f + 0.7f * strength;
        float speed = 675f * factor;
        float throwPitch = eyePitch - (90f - Mathf.Abs(eyePitch)) * (10f / 90f);
        Vector3 forward = Quaternion.Euler(throwPitch, yaw, 0f) * Vector3.forward;
        Vector3 source = eye - Vector3.up *
            (12f * (1f - strength) * FirstPersonViewer.MetersPerSourceUnit);
        float traceLength = 22f * FirstPersonViewer.MetersPerSourceUnit;
        float hullRadius = 2f * FirstPersonViewer.MetersPerSourceUnit;
        float distance = traceLength;
        RaycastHit[] hits = Physics.SphereCastAll(source, hullRadius, forward,
            traceLength, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        foreach (RaycastHit hit in hits)
            if (!hit.collider.transform.IsChildOf(transform) && hit.distance < distance)
                distance = hit.distance;
        Vector3 spawn = source + forward *
            (distance - 6f * FirstPersonViewer.MetersPerSourceUnit);
        Vector3 launchVelocity = speed * forward + 1.25f * playerVelocity;
        Cs2LanSession lan = Cs2LanSession.Instance;
        if (lan != null && lan.IsClient)
        {
            // The host validates the carried grenade and creates the only
            // gameplay projectile. Its accepted spawn is echoed to this client.
            lan.SendGrenadeThrow(pendingGrenadeId, spawn, launchVelocity,
                pendingGrenadeActionSequence);
        }
        else
        {
            Cs2GrenadeProjectile.Spawn(pendingGrenadeId, spawn,
                launchVelocity, transform);
            if (lan != null && lan.IsHost)
                lan.BroadcastHostGrenadeThrow(pendingGrenadeId, spawn,
                    launchVelocity, pendingGrenadeActionSequence);
        }
        pendingGrenadeId = null;
        pendingGrenadeActionSequence = 0;
    }

    private void ResetActionTimers()
    {
        sniperShotQueued = false;
        // Releasing a grenade or firing a Zeus commits the use. Switching
        // weapons may skip the rest of its animation, but not its inventory cost.
        if (pendingConsumable != null) FinishUtilityUse();
        Cs2GameplayAudio.Instance?.CancelReload();
        revolverChargeTime = 0f;
        if (activeWeapon != null) activeWeapon.RevolverSpinTime = 0f;
        reloadTime = 0f;
        reloadDuration = 0f;
        shellReloadActive = false;
        shellReloadInserted = false;
        shellReloadNextInsert = 0;
        shellReloadInsertsPerCycle = 0;
        shellReloadCueStartIndex = 0;
        shellReloadClipStart = 0f;
        shellReloadClipEnd = 1f;
        fireAnimationTime = 0f;
        meleeTime = 0f;
        inspectTime = 0f;
        utilityUseTime = 0f;
        grenadePrimed = false;
        grenadeUnderhand = false;
        grenadeBothButtons = false;
        grenadeReleaseRequested = false;
        grenadePrimeTime = 0f;
        if (activeWeapon != null && activeWeapon.AnimatedModel != null)
        {
            activeWeapon.CurrentSkeletalAction = null;
            activeWeapon.ActionTime = 0f;
            activeWeapon.ActionDuration = 0f;
            activeWeapon.HoldLastFrame = false;
            activeWeapon.PoseBlend.Cut();
        }
    }

    private void QueueProceduralInspectTransition(bool restartActiveBlend = false)
    {
        if (viewmodelRoot == null ||
            (inspectTime <= 0f && !(restartActiveBlend && proceduralRootBlending)))
            return;
        bool skeletalInspect = activeWeapon != null && activeWeapon.AnimatedModel != null &&
            activeWeapon.CurrentSkeletalAction != null &&
            activeWeapon.CurrentSkeletalAction.StartsWith("inspect", StringComparison.Ordinal);
        if (skeletalInspect && !proceduralRootBlending) return;

        // Procedural inspect moves the shared root. Preserve its last rendered
        // pose when fire, reload, or another inspect resets the action timer.
        proceduralRootBlendPosition = viewmodelRoot.localPosition;
        proceduralRootBlendRotation = viewmodelRoot.localRotation;
        proceduralRootBlendTime = 0f;
        proceduralRootBlending = true;
    }

    private void StartDrawWhenVisible()
    {
        proceduralRootBlending = false;
        bool visible = viewer != null && viewer.IsCursorLocked && !viewer.IsUiInputBlocked
            && (gameUi == null || !gameUi.IsGameplayInputBlocked);
        pendingDraw = !visible;
        drawDuration = visible ? PlaySkeletalAction("draw", DrawDuration) : DrawDuration;
        drawTime = visible ? drawDuration : 0f;
        fireCooldown = visible ? drawDuration * 0.65f : 0f;
        if (visible && activeWeapon != null)
            Cs2GameplayAudio.Instance?.PlayWeaponDraw(activeWeapon.Info.Id);
        if (!visible) PlaySkeletalIdle();
    }

    private float PlaySkeletalAction(string action, float fallbackDuration,
                                    bool stretchToDuration = false,
                                    float transitionOverride = -1f,
                                    Cs2ViewmodelPoseBlend.Easing transitionEasing =
                                        Cs2ViewmodelPoseBlend.Easing.Linear)
    {
        if (activeWeapon == null || activeWeapon.AnimatedModel == null)
            return fallbackDuration;
        AnimationClip clip;
        if (!activeWeapon.ActionClips.TryGetValue(action, out clip))
        {
            PlaySkeletalIdle();
            return fallbackDuration;
        }
        float duration = stretchToDuration ? fallbackDuration
            : Mathf.Max(0.05f, clip.length);
        activeWeapon.CurrentSkeletalAction = action;
        activeWeapon.ActionTime = 0f;
        activeWeapon.ActionDuration = duration;
        activeWeapon.HoldLastFrame = action == "pullpin";
        // Source 2 enters attack and deploy immediately. Known graph actions
        // use their sourced durations; remaining actions keep a short fallback.
        float transition = transitionOverride >= 0f ? transitionOverride
            : action == "draw" ? 0f
            : action.StartsWith("reload", StringComparison.Ordinal) ||
              action == "empty_reload" ? ReloadPoseBlendDuration
            : action.StartsWith("fire", StringComparison.Ordinal) || action == "heavy" ||
              action == "throw" || action == "throw_underhand"
                ? AttackPoseBlendDuration
            : action == "pullpin" || action.StartsWith("throwcharge", StringComparison.Ordinal)
                ? GrenadeReadyPoseBlendDuration : ActionPoseBlendDuration;
        activeWeapon.PoseBlend.Begin(transition, transitionEasing);
        SampleSkeletalPose(clip, 0f, 0f);
        return duration;
    }

    private void SampleSkeletalPose(AnimationClip clip, float sampleTime, float deltaTime)
    {
        if (activeWeapon == null || activeWeapon.PoseBlend == null) return;
        Transform cylinder = activeWeapon.RevolverCylinder;
        if (cylinder == null)
        {
            activeWeapon.PoseBlend.Sample(clip, sampleTime, deltaTime);
            return;
        }
        float chamber = activeWeapon.RevolverChamberIndex;
        if (activeWeapon.RevolverSpinTime > 0f)
        {
            float progress = 1f - activeWeapon.RevolverSpinTime /
                RevolverChamberSpinDuration;
            chamber = Mathf.Lerp(activeWeapon.RevolverSpinFrom,
                activeWeapon.RevolverSpinTo, progress);
        }
        activeWeapon.PoseBlend.Sample(clip, sampleTime, deltaTime, cylinder,
            Quaternion.AngleAxis(-45f * chamber, Vector3.right));
    }

    private void PlaySkeletalIdle()
    {
        if (activeWeapon == null || activeWeapon.AnimatedModel == null) return;
        string idleAction = "idle";
        if (WantsScopePose())
            idleAction = "ironsight_fidget";
        else if (activeWeapon.Magazine == 0)
        {
            if (activeWeapon.Info.Id == "weapon_elite" &&
                HasSkeletalAction("idle_leftrightempty"))
                idleAction = "idle_leftrightempty";
            else if (HasSkeletalAction("idle_slide_back"))
                idleAction = "idle_slide_back";
        }
        AnimationClip idle;
        if (!activeWeapon.ActionClips.TryGetValue(idleAction, out idle)) return;
        if (activeWeapon.CurrentSkeletalAction == idleAction) return;
        bool scopeTransition = idleAction == "ironsight_fidget" ||
            activeWeapon.CurrentSkeletalAction == "ironsight_fidget";
        float blendDuration = IdlePoseBlendDuration;
        if (scopeTransition)
        {
            Cs2ZoomInfo zoom;
            if (Cs2WeaponZoomTable.TryGet(activeWeapon.Info.Id, out zoom))
                blendDuration = idleAction == "ironsight_fidget"
                    ? zoom.ZoomTime1 : zoom.ZoomTime0;
        }
        activeWeapon.CurrentSkeletalAction = idleAction;
        activeWeapon.ActionTime = 0f;
        activeWeapon.ActionDuration = idle.length;
        activeWeapon.HoldLastFrame = false;
        activeWeapon.PoseBlend.Begin(blendDuration,
            scopeTransition ? Cs2ViewmodelPoseBlend.Easing.SmoothStep
                : Cs2ViewmodelPoseBlend.Easing.Linear);
        SampleSkeletalPose(idle, 0f, 0f);
    }

    private void PushScopeWeapon()
    {
        if (!Application.isPlaying) return;
        if (scope == null)
        {
            scope = GetComponent<Cs2Scope>();
            if (scope == null) scope = gameObject.AddComponent<Cs2Scope>();
        }
        scope.SetWeapon(activeWeapon != null ? activeWeapon.Info.Id : "");
    }

    private void SyncScopePose()
    {
        if (activeWeapon == null) return;
        if (scope == null && Application.isPlaying) scope = GetComponent<Cs2Scope>();
        int level = scope != null && scope.IsZoomed &&
            string.Equals(scope.WeaponId, activeWeapon.Info.Id, StringComparison.OrdinalIgnoreCase)
            ? scope.ZoomLevel : 0;
        if (level == appliedScopeLevel) return;
        appliedScopeLevel = level;
        if (drawTime > 0f || reloadTime > 0f || utilityUseTime > 0f ||
            inspectTime > 0f || grenadePrimed || fireAnimationTime > 0f)
            return;
        PlaySkeletalIdle();
    }

    private void ApplyScopeCamera()
    {
        if (viewmodelCamera == null) return;
        if (scope == null && Application.isPlaying) scope = GetComponent<Cs2Scope>();
        bool hideGun = scope != null && scope.HidesViewModel;
        viewmodelCamera.cullingMask = hideGun ? 0 : (1 << ViewmodelLayer);
        float hip = ToVerticalViewmodelFov(viewmodelFov);
        float shown = hip;
        if (scope != null && scope.Style == Cs2ScopeStyle.Dot)
        {
            Cs2ZoomInfo zoom;
            if (Cs2WeaponZoomTable.TryGet(scope.WeaponId, out zoom))
            {
                float aimed = FirstPersonViewer.SourceHorizontalFovToVertical(zoom.Fov1);
                shown = Mathf.Lerp(hip, aimed, scope.AimFraction);
            }
        }
        viewmodelCamera.fieldOfView = shown;
    }

    private void ApplyScopeFrame()
    {
        if (activeWeapon == null || activeWeapon.Root == null) return;
        float blend = scope != null && scope.Style == Cs2ScopeStyle.Dot &&
            string.Equals(scope.WeaponId, activeWeapon.Info.Id, StringComparison.OrdinalIgnoreCase)
            ? scope.AimFraction : 0f;
        activeWeapon.Root.transform.localPosition = ScopeFrameOffset(activeWeapon.Info.Id) * blend;
    }

    private void ApplyScopeEye(Vector3 positionOffset, float handSign)
    {
        if (viewmodelCamera == null || worldCamera == null) return;
        float blend = activeWeapon != null && scope != null &&
            scope.Style == Cs2ScopeStyle.Dot &&
            string.Equals(scope.WeaponId, activeWeapon.Info.Id, StringComparison.OrdinalIgnoreCase)
            ? scope.AimFraction : 0f;
        Vector3 target = Vector3.zero;
        if (blend > 0f && activeWeapon.HasScopedEyePose)
        {
            // This target comes from the clip's aimed pose, not the animated
            // fire pose. The eye moves toward the scope on the same zoom
            // fraction as the FOV and remains still through repeated shots.
            Vector3 center = activeWeapon.ScopedLensCenterLocal +
                ScopeFrameOffset(activeWeapon.Info.Id);
            center.x *= handSign;
            // Use the same resting translation as the weapon root below.
            Vector3 basePosition = positionOffset + RestingRootOffset;
            basePosition.x *= handSign;
            center += basePosition;
            Cs2ZoomInfo zoom;
            float aimedFov = Cs2WeaponZoomTable.TryGet(activeWeapon.Info.Id, out zoom)
                ? FirstPersonViewer.SourceHorizontalFovToVertical(zoom.Fov1)
                : viewmodelCamera.fieldOfView;
            float distance = Mathf.Clamp(activeWeapon.ScopedLensRadius /
                (Cs2WeaponZoomTable.DotScopeScreenRadius *
                    Mathf.Tan(aimedFov * Mathf.Deg2Rad * 0.5f)),
                0.12f, 0.19f);
            target = new Vector3(center.x, center.y,
                Mathf.Clamp(center.z - distance, 0f, 0.5f));
        }
        else if (blend > 0f && activeWeapon.Lens != null)
        {
            // Static fallback models have no authored ironsight clip.
            Vector3 center, forward;
            float radius;
            if (activeWeapon.Lens.TryGetLensPose(out center, out forward, out radius))
            {
                Vector3 lensLocal = worldCamera.transform.InverseTransformPoint(center);
                target = new Vector3(lensLocal.x, lensLocal.y,
                    Mathf.Clamp(lensLocal.z - 0.16f, 0f, 0.5f));
            }
        }
        viewmodelCamera.transform.localPosition = Vector3.Lerp(Vector3.zero,
            target, blend);
    }

    public static Vector3 AimedOpticCorrection(Transform weaponRoot,
        Vector3 referenceLensCenterLocal, Vector3 liveLensCenter)
    {
        return weaponRoot.TransformPoint(referenceLensCenterLocal) - liveLensCenter;
    }

    private void StabilizeAimedOptic()
    {
        if (activeWeapon == null || activeWeapon.Lens == null ||
            !activeWeapon.HasScopedEyePose || scope == null ||
            scope.Style != Cs2ScopeStyle.Dot ||
            !IsCurrentSkeletalAction("fire_ironsight")) return;
        Vector3 liveCenter, forward;
        float radius;
        if (!activeWeapon.Lens.TryGetLensPose(out liveCenter, out forward,
            out radius)) return;
        // The authored firing clip pulls the optic almost 3 cm toward the eye.
        // Keep its aimed aperture at the same distance and screen position;
        // the world camera still carries recoil and the rest of the clip runs.
        Vector3 referenceLocal = activeWeapon.ScopedLensCenterLocal +
            ScopeFrameOffset(activeWeapon.Info.Id);
        float weight = Mathf.SmoothStep(0f, 1f,
            Mathf.InverseLerp(0.6f, 1f, scope.AimFraction));
        viewmodelRoot.position += AimedOpticCorrection(viewmodelRoot,
            referenceLocal, liveCenter) * weight;
    }

    // Lens center of the ironsight pose, moved onto the camera axis.
    // Measured from the exported glTF skin (weapon_offset) in metres.
    private static Vector3 ScopeFrameOffset(string weaponId)
    {
        // Both ironsight clips put the optic on the camera axis. Raising the
        // SG 553 another 8 cm placed its aperture above the reticle.
        if (weaponId == "weapon_sg556") return Vector3.zero;
        if (weaponId == "weapon_aug") return new Vector3(0.0001f, 0.0001f, 0f);
        return Vector3.zero;
    }

    private float ScopeSwayScale()
    {
        if (scope == null || scope.Style != Cs2ScopeStyle.Dot || scope.IronSightLooseness <= 0f)
            return 1f;
        return Mathf.Lerp(1f, scope.IronSightLooseness, scope.AimFraction);
    }

    private bool WantsScopePose()
    {
        return scope != null && scope.IsZoomed && activeWeapon != null &&
            HasSkeletalAction("ironsight_fidget") &&
            string.Equals(scope.WeaponId, activeWeapon.Info.Id, StringComparison.OrdinalIgnoreCase);
    }

    private static bool LoopsSkeletalAction(string action)
    {
        return action.StartsWith("idle", StringComparison.Ordinal) ||
            string.Equals(action, "ironsight_fidget", StringComparison.Ordinal);
    }

    private static bool IsIdleAction(string action)
    {
        return action != null && (action.StartsWith("idle", StringComparison.Ordinal) ||
            string.Equals(action, "ironsight_fidget", StringComparison.Ordinal));
    }

    private static bool IsInspectAction(string action)
    {
        return action == "inspect" || action == "inspect_02" || action == "inspect_03";
    }

    private bool HasSkeletalAction(string action)
    {
        return activeWeapon != null && activeWeapon.AnimatedModel != null
            && activeWeapon.ActionClips.ContainsKey(action);
    }

    private bool IsCurrentSkeletalAction(string action)
    {
        return activeWeapon != null && activeWeapon.AnimatedModel != null
            && activeWeapon.CurrentSkeletalAction == action;
    }

    private void LateUpdate()
    {
        if (viewmodelRoot == null) return;
        SyncScopePose();
        ApplyScopeCamera();
        ApplyScopeFrame();
        if (activeWeapon != null && activeWeapon.AnimatedModel != null)
        {
            string action = activeWeapon.CurrentSkeletalAction;
            AnimationClip clip;
            if (action != null && activeWeapon.ActionClips.TryGetValue(action, out clip))
            {
                activeWeapon.ActionTime += Time.deltaTime;
                if (LoopsSkeletalAction(action))
                {
                    float sampleTime = clip.length > 0f
                        ? activeWeapon.ActionTime % clip.length : 0f;
                    SampleSkeletalPose(clip, sampleTime, Time.deltaTime);
                }
                else
                {
                    bool reloadAction = action == "reload" || action == "reload_empty" ||
                        action == "empty_reload";
                    // The reload timer also drives the audio schedule and shell
                    // credit. Sampling it keeps the pose on the same frame.
                    float phase = reloadAction && reloadTime > 0f && reloadDuration > 0f
                        ? Mathf.Clamp01(1f - reloadTime / reloadDuration)
                        : activeWeapon.ActionDuration > 0f
                            ? Mathf.Clamp01(activeWeapon.ActionTime /
                                activeWeapon.ActionDuration) : 1f;
                    float clipEnd = shellReloadActive && action == "reload"
                        ? shellReloadClipEnd : 1f;
                    float clipStart = shellReloadActive && action == "reload"
                        ? shellReloadClipStart : 0f;
                    float sampleEnd = action == "prepare_shoot" ||
                        action == "prepare_shoot_revolver_non_additive"
                        ? Mathf.Min(clip.length, RevolverPrepareClipEnd)
                        : clip.length * clipEnd;
                    SampleSkeletalPose(clip, Mathf.Lerp(clip.length * clipStart,
                        sampleEnd, phase), Time.deltaTime);
                    if (phase >= 1f && !activeWeapon.HoldLastFrame &&
                        !(reloadAction && reloadTime > 0f))
                    {
                        if (IsInspectAction(action)) inspectTime = 0f;
                        PlaySkeletalIdle();
                    }
                }
            }
        }
        float dt = Time.deltaTime;
        Vector3 displacement = transform.position - lastPosition;
        lastPosition = transform.position;
        float horizontalSpeed = dt > 0f
            ? new Vector2(displacement.x, displacement.z).magnitude / dt : 0f;
        float targetBob = viewer != null && viewer.IsCursorLocked
            ? Mathf.Clamp01(horizontalSpeed / 5f) : 0f;
        bobWeight = Mathf.MoveTowards(bobWeight, targetBob, dt * 5f);
        bobPhase += horizontalSpeed * dt * 1.7f;

        float mouseX = viewer != null && viewer.IsCursorLocked ? Input.GetAxisRaw("Mouse X") : 0f;
        float mouseY = viewer != null && viewer.IsCursorLocked ? Input.GetAxisRaw("Mouse Y") : 0f;
        float swayScale = ScopeSwayScale();
        swayX = Mathf.Lerp(swayX, Mathf.Clamp(-mouseX * 0.006f, -0.035f, 0.035f) * swayScale, dt * 12f);
        swayY = Mathf.Lerp(swayY, Mathf.Clamp(-mouseY * 0.006f, -0.035f, 0.035f) * swayScale, dt * 12f);
        recoil = Mathf.MoveTowards(recoil, 0f, dt * 4.5f);

        float draw = drawTime > 0f && !IsCurrentSkeletalAction("draw")
            ? drawTime / drawDuration : 0f;
        float reloadPhase = reloadTime > 0f && reloadDuration > 0f
            ? 1f - reloadTime / reloadDuration : 0f;
        float reloadArc = reloadTime > 0f &&
            !IsCurrentSkeletalAction("reload") && !IsCurrentSkeletalAction("reload_empty")
            ? Mathf.Sin(reloadPhase * Mathf.PI) : 0f;
        bool skeletalFire = activeWeapon != null &&
            activeWeapon.CurrentSkeletalAction != null &&
            (activeWeapon.CurrentSkeletalAction.StartsWith("fire", StringComparison.Ordinal) ||
             activeWeapon.CurrentSkeletalAction == "dryfire");
        float fire = fireAnimationTime > 0f && !skeletalFire
            ? Mathf.Sin((1f - fireAnimationTime / fireAnimationDuration) * Mathf.PI) : 0f;
        float melee = meleeTime > 0f && !IsCurrentSkeletalAction("fire") &&
            !IsCurrentSkeletalAction("heavy")
            ? Mathf.Sin((1f - meleeTime / meleeDuration) * Mathf.PI) : 0f;
        float utilityPhase = utilityUseTime > 0f
            ? 1f - utilityUseTime / utilityUseDuration : 0f;
        float utilityArc = utilityUseTime > 0f && !IsCurrentSkeletalAction(utilityActionName)
            ? Mathf.Sin(utilityPhase * Mathf.PI) : 0f;
        float inspectPhase = inspectTime > 0f
            ? 1f - inspectTime / inspectDuration : 0f;
        bool samplingInspect = activeWeapon != null && activeWeapon.AnimatedModel != null &&
            activeWeapon.CurrentSkeletalAction != null &&
            activeWeapon.CurrentSkeletalAction.StartsWith("inspect", StringComparison.Ordinal);
        float inspectArc = inspectTime > 0f && !samplingInspect
            ? Mathf.Sin(inspectPhase * Mathf.PI) : 0f;
        float dotAim = scope != null && scope.Style == Cs2ScopeStyle.Dot
            ? scope.AimFraction : 0f;
        // The authored ironsight fire clip and spray punch already kick the
        // aimed optic. A second procedural root kick makes its lens jump
        // independently of the camera on every shot.
        float recoilMotion = HasSkeletalAction("fire")
            ? recoil * 0.25f * (1f - dotAim) : recoil;

        float bobX = Mathf.Cos(bobPhase) * 0.012f * bobWeight * swayScale;
        float bobY = Mathf.Abs(Mathf.Sin(bobPhase)) * 0.013f * bobWeight * swayScale;
        float breathe = Mathf.Sin(Time.time * 1.6f) * 0.003f *
            Mathf.Lerp(1f, 0.15f, dotAim);
        float inspectRoll = inspectArc * Mathf.Sin(inspectPhase * Mathf.PI * 0.5f);

        // The exported CS2 clips already contain their authored base pose.
        // Apply console-style offsets relative to the classic values so the
        // default does not shift every weapon a second time. Source X is
        // camera-right, Y is forward, and Z is up; glTF uses metres in Unity.
        Vector3 positionOffset = new Vector3(
            viewmodelOffset.x - Cs2SettingsMenu.DefaultViewmodelOffsetX,
            viewmodelOffset.z - Cs2SettingsMenu.DefaultViewmodelOffsetZ,
            viewmodelOffset.y - Cs2SettingsMenu.DefaultViewmodelOffsetY)
            * FirstPersonViewer.MetersPerSourceUnit;
        // Mirror the parent after sampling clips so both hands and weapon move
        // together, including their authored fire and inspect animations.
        float handSign = isLeftHanded ? -1f : 1f;
        viewmodelRoot.localScale = new Vector3(handSign, 1f, 1f);
        Vector3 posePosition = positionOffset + RestingRootOffset + new Vector3(
            bobX + swayX + inspectArc * 0.055f - utilityArc * 0.04f,
            bobY + swayY + breathe - draw * 0.25f - reloadArc * 0.11f
                - fire * 0.012f - recoilMotion * 0.015f + inspectArc * 0.035f,
            -recoilMotion * 0.045f + melee * 0.055f + utilityArc * 0.11f
                + inspectArc * 0.035f);
        posePosition.x *= handSign;
        Vector2 viewmodelExtra = Vector2.zero;
        Vector2 cameraPunch;
        Cs2LocalMatch match = Cs2LocalMatch.Instance;
        if (match != null) match.ReadCameraPunch(out cameraPunch, out viewmodelExtra);
        // The world camera already carries the spray punch. Preserve the
        // authored scoped fire animation without adding another large optic
        // rotation around the camera's eye.
        viewmodelExtra *= 1f - dotAim;
        float pitch = recoilMotion * 8f + fire * 4f + melee * 34f + reloadArc * 21f
                - utilityArc * 29f - inspectArc * 8f + viewmodelExtra.x;
        float yaw = -swayX * 110f - melee * 23f + utilityArc * 16f + inspectArc * 32f
                + viewmodelExtra.y;
        float roll = -swayY * 110f + draw * 22f + reloadArc * 28f
                - utilityArc * 18f + inspectRoll * 42f;
        Quaternion poseRotation = Quaternion.Euler(pitch, handSign * yaw, handSign * roll);
        if (proceduralRootBlending)
        {
            proceduralRootBlendTime += dt;
            float fraction = Mathf.Clamp01(proceduralRootBlendTime /
                ProceduralRootBlendDuration);
            float eased = fraction * fraction * (3f - 2f * fraction);
            posePosition = Vector3.LerpUnclamped(proceduralRootBlendPosition,
                posePosition, eased);
            poseRotation = Quaternion.SlerpUnclamped(proceduralRootBlendRotation,
                poseRotation, eased);
            if (fraction >= 1f) proceduralRootBlending = false;
        }
        viewmodelRoot.localPosition = posePosition;
        viewmodelRoot.localRotation = poseRotation;
        StabilizeAimedOptic();
        ApplyScopeEye(positionOffset, handSign);
        if (activeWeapon != null && activeWeapon.Lens != null)
            activeWeapon.Lens.UpdateView(worldCamera, viewmodelCamera, scope);
    }

    private void OnEnable()
    {
        if (worldCamera != null)
            worldCamera.cullingMask = originalWorldCullingMask & ~(1 << ViewmodelLayer);
        if (viewmodelCamera != null) viewmodelCamera.enabled = true;
    }

    private void OnDisable()
    {
        if (viewmodelCamera != null) viewmodelCamera.enabled = false;
        if (worldCamera != null) worldCamera.cullingMask = originalWorldCullingMask;
    }

}
