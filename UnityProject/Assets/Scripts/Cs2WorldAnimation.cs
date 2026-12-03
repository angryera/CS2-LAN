using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Samples the imported Source 2 world skeleton without moving the gameplay root.
/// The Source 2 graph is not executable by Unity. This class blends its imported
/// clips on the original Generic skeleton and keeps action sampling above the
/// pelvis so the movement simulation remains the sole owner of position.
/// </summary>
public sealed class Cs2WorldAnimation
{
    private static readonly string[] Directions =
        { "n", "ne", "e", "se", "s", "sw", "w", "nw" };
    private static Dictionary<string, string> sourcePaths;

    private readonly Transform root;
    private readonly Dictionary<string, AnimationClip> clips;
    private readonly Dictionary<AnimationClip, string> clipNames;
    private readonly Transform[] bones;
    private readonly Vector3[] bindPositions;
    private readonly Quaternion[] bindRotations;
    private readonly Vector3[] bindScales;
    private readonly Vector3[] blendedPositions;
    private readonly Quaternion[] blendedRotations;
    private readonly Vector3[] blendedScales;
    private readonly Vector3[] landingPositions;
    private readonly Quaternion[] landingRotations;
    private readonly Vector3[] landingScales;
    private readonly bool[] upperBody;
    private readonly Transform spine1;
    private readonly Transform spine3;
    private readonly Transform pelvis;
    private readonly Transform weaponPivot;
    private Vector3 standingReferencePelvisPosition;
    private Quaternion standingReferencePelvisRotation;
    private Vector3 crouchReferencePelvisPosition;
    private Quaternion crouchReferencePelvisRotation;
    private readonly AnimationClip[] walk = new AnimationClip[8];
    private readonly AnimationClip[] run = new AnimationClip[8];
    private readonly AnimationClip[] crouch = new AnimationClip[8];
    private readonly AnimationClip[] jump = new AnimationClip[8];
    private readonly AnimationClip[] inair = new AnimationClip[8];
    private readonly AnimationClip[] crouchJump = new AnimationClip[8];
    private readonly AnimationClip[] crouchInair = new AnimationClip[8];
    private AnimationClip idle;
    private AnimationClip crouchIdle;
    private AnimationClip fire;
    private AnimationClip hold;
    private AnimationClip crouchHold;
    private AnimationClip reload;
    private AnimationClip crouchReload;
    private AnimationClip equip;
    private AnimationClip grenadePrime;
    private AnimationClip grenadeThrow;
    private AnimationClip grenadeThrowUnderhand;
    private AnimationClip knifeAttack;
    private AnimationClip crouchKnifeAttack;
    private AnimationClip knifeHeavyAttack;
    private AnimationClip crouchKnifeHeavyAttack;
    private string weaponId;
    private string family;
    private float reloadSeconds;
    private float phase;
    private float stance;
    private float presentedSpeed;
    private float airborneSeconds;
    private float landingSeconds;
    private bool wasAirborne;
    private bool jumpedAtTakeoff;
    private float totalWeight;

    public float Speed => presentedSpeed;
    public float CrouchWeight => stance;
    public float LocomotionPhase => phase;
    public float ActionWeight { get; private set; }
    public float WeaponHoldWeight { get; private set; }
    public string WeaponPoseName => hold != null ? clipNames[hold] :
        idle != null ? clipNames[idle] : null;
    public string BaseClipName { get; private set; }
    public string ActionClipName { get; private set; }
    public string BaseSourcePath => SourcePath(BaseClipName);
    public string WeaponPoseSourcePath => SourcePath(WeaponPoseName);
    public string ActionSourcePath => SourcePath(ActionClipName);

    public Cs2WorldAnimation(Transform model,
        Dictionary<string, AnimationClip> animationClips)
    {
        root = model;
        clips = animationClips;
        clipNames = new Dictionary<AnimationClip, string>(animationClips.Count);
        foreach (KeyValuePair<string, AnimationClip> entry in animationClips)
            if (entry.Value != null && !clipNames.ContainsKey(entry.Value))
                clipNames.Add(entry.Value, entry.Key);
        List<Transform> found = new List<Transform>(128);
        CollectBones(model, found);
        bones = found.ToArray();
        int count = bones.Length;
        bindPositions = new Vector3[count];
        bindRotations = new Quaternion[count];
        bindScales = new Vector3[count];
        blendedPositions = new Vector3[count];
        blendedRotations = new Quaternion[count];
        blendedScales = new Vector3[count];
        landingPositions = new Vector3[count];
        landingRotations = new Quaternion[count];
        landingScales = new Vector3[count];
        upperBody = new bool[count];
        Transform firstSpine = null;
        Transform thirdSpine = null;
        Transform foundPelvis = null;
        Transform foundWeaponPivot = null;
        for (int i = 0; i < count; i++)
        {
            Transform bone = bones[i];
            bindPositions[i] = bone.localPosition;
            bindRotations[i] = bone.localRotation;
            bindScales[i] = bone.localScale;
            upperBody[i] = IsUpperBody(bone, model);
            if (bone.name == "spine_1") firstSpine = bone;
            if (bone.name == "spine_3") thirdSpine = bone;
            if (bone.name == "pelvis") foundPelvis = bone;
            if (bone.name == "wpnPivot") foundWeaponPivot = bone;
        }
        spine1 = firstSpine;
        spine3 = thirdSpine;
        pelvis = foundPelvis;
        weaponPivot = foundWeaponPivot;
        LoadSourcePaths();
    }

    public void SetWeapon(string id, bool pistol, float gameplayReloadSeconds)
    {
        Cs2WeaponCatalog.WeaponInfo definition;
        bool knownWeapon = Cs2WeaponCatalog.TryGet(id, out definition);
        bool knife = knownWeapon &&
            definition.Slot == FirstPersonViewmodel.WeaponSlot.Melee;
        bool grenade = knownWeapon &&
            definition.Slot == FirstPersonViewmodel.WeaponSlot.Grenade;
        string nextFamily = knife ? "knife" : pistol ? "pistol" : "rifle";
        if (id == weaponId && family == nextFamily) return;
        weaponId = id;
        family = nextFamily;
        reloadSeconds = Mathf.Max(0.1f, gameplayReloadSeconds);
        idle = Get("idle_" + family);
        crouchIdle = Get("idle_crouch_" + family);
        for (int i = 0; i < Directions.Length; i++)
        {
            string suffix = Directions[i] + "_" + family;
            walk[i] = Get("walk_" + suffix);
            run[i] = Get("run_" + suffix);
            crouch[i] = Get("crouch_" + suffix);
            jump[i] = Get("jump_" + suffix);
            inair[i] = Get("inair_" + suffix);
            crouchJump[i] = Get("jump_crouch_" + suffix);
            crouchInair[i] = Get("inair_crouch_" + suffix);
        }
        // The knife has its own grounded bank. Its world graph shares the
        // airborne locomotion bank with firearm poses, then changes the hold.
        if (knife)
        {
            for (int i = 0; i < Directions.Length; i++)
            {
                string suffix = Directions[i] + "_rifle";
                jump[i] = Get("jump_" + suffix);
                inair[i] = Get("inair_" + suffix);
                crouchJump[i] = Get("jump_crouch_" + suffix);
                crouchInair[i] = Get("inair_crouch_" + suffix);
            }
        }
        // The original ten-clip import used these shortened names.
        if (walk[0] == null) walk[0] = Get("walk_" + family);
        if (run[0] == null) run[0] = Get("run_" + family);
        fire = Get(family == "pistol" ? "fire_pistol" : "fire_rifle");
        hold = null;
        crouchHold = null;
        reload = null;
        crouchReload = null;
        equip = null;
        grenadePrime = null;
        grenadeThrow = null;
        grenadeThrowUnderhand = null;
        knifeAttack = null;
        crouchKnifeAttack = null;
        knifeHeavyAttack = null;
        crouchKnifeHeavyAttack = null;
        string key = knownWeapon ? definition.ResourceKey :
            !string.IsNullOrEmpty(id) && id.StartsWith("weapon_",
                StringComparison.Ordinal) ? id.Substring(7) : id;
        if (id == "weapon_ak47" && Get("idle_ak47") == null) key = "ak";
        if (id == "weapon_glock" && Get("idle_glock18") == null)
            key = "glock";
        if (grenade) key = "grenade";
        if (!string.IsNullOrEmpty(key))
        {
            hold = Get("idle_" + key);
            crouchHold = Get("idle_crouch_" + key);
            fire = Get("shoot_" + key) ?? fire;
            reload = Get("reload_" + key);
            crouchReload = Get("reload_crouch_" + key);
            equip = Get("draw_" + key);
        }
        if (id == "weapon_ak47")
        {
            crouchHold = crouchHold ?? Get("idle_crouch_ak");
            crouchReload = crouchReload ?? Get("reload_crouch_ak");
        }
        else if (id == "weapon_glock")
        {
            crouchHold = crouchHold ?? Get("idle_crouch_glock");
            crouchReload = crouchReload ?? Get("reload_crouch_glock");
        }
        if (knife)
        {
            fire = null;
            knifeAttack = Get("frontswing_knife");
            crouchKnifeAttack = Get("frontswing_crouching_knife");
            knifeHeavyAttack = Get("frontstab_knife") ?? knifeAttack;
            crouchKnifeHeavyAttack = Get("frontstab_crouching_knife") ??
                crouchKnifeAttack;
        }
        else if (grenade)
        {
            fire = null;
            grenadePrime = Get("pullpin_grenade");
            grenadeThrow = Get("throw_overhand_grenade");
            grenadeThrowUnderhand = Get("throw_underhand_grenade");
        }
        CacheReferencePelvisPoses();
    }

    public void Reset()
    {
        phase = 0f;
        stance = 0f;
        presentedSpeed = 0f;
        airborneSeconds = 0f;
        landingSeconds = 0f;
        wasAirborne = false;
        jumpedAtTakeoff = false;
        ActionWeight = 0f;
        WeaponHoldWeight = 0f;
        BaseClipName = null;
        ActionClipName = null;
        RestoreBindPose();
    }

    /// <summary>Seed a one-shot pose when no prior visible world body exists.</summary>
    public void SnapMovementState(Vector3 worldVelocity, bool crouched)
    {
        presentedSpeed = new Vector2(worldVelocity.x,
            worldVelocity.z).magnitude;
        stance = crouched ? 1f : 0f;
    }

    public float ActionDuration(Cs2WorldAction action)
    {
        AnimationClip clip = ResolveAction(action);
        if (clip == null) return 0f;
        // First-person pullpin holds the last source pose while the button is
        // held. The ordered Throw/None action ends this state.
        if (action == Cs2WorldAction.GrenadePrime)
            return float.PositiveInfinity;
        return action == Cs2WorldAction.Reload ? reloadSeconds : clip.length;
    }

    public void Evaluate(Vector3 worldVelocity, float aimYaw, float aimPitch,
        bool crouched, bool airborne, Cs2WorldAction action,
        float actionElapsed, float deltaTime)
    {
        float dt = Mathf.Max(0f, deltaTime);
        float targetSpeed = new Vector2(worldVelocity.x, worldVelocity.z).magnitude;
        presentedSpeed = Mathf.Lerp(presentedSpeed, targetSpeed,
            1f - Mathf.Exp(-12f * dt));
        stance = Mathf.MoveTowards(stance, crouched ? 1f : 0f, dt * 6f);
        Vector3 localVelocity = root.parent != null
            ? root.parent.InverseTransformDirection(worldVelocity) : worldVelocity;
        float directionAngle = Mathf.Repeat(
            Mathf.Atan2(localVelocity.x, localVelocity.z) * Mathf.Rad2Deg, 360f);
        float directionIndex = directionAngle / 45f;
        int first = Mathf.FloorToInt(directionIndex) & 7;
        int second = (first + 1) & 7;
        float directionBlend = directionIndex - Mathf.Floor(directionIndex);
        float cardinal = directionAngle / 90f;
        int cardinalFirst = (Mathf.FloorToInt(cardinal) & 3) * 2;
        int cardinalSecond = (cardinalFirst + 2) & 7;

        // Network body yaw already rotates the gameplay root by the actual
        // presented angle. The imported turn clips each add a fixed 45-degree
        // skeleton rotation. Playing one for a 10-degree update makes the
        // remote body overshoot and then snap back to its authoritative yaw.
        // Keep the idle/locomotion base aligned with the presented root yaw.
        if (airborne && !wasAirborne)
        {
            airborneSeconds = 0f;
            jumpedAtTakeoff = worldVelocity.y > 0.8f;
            landingSeconds = 0f;
        }
        if (!airborne && wasAirborne)
        {
            landingSeconds = 0.12f;
            for (int i = 0; i < bones.Length; i++)
            {
                landingPositions[i] = bones[i].localPosition;
                landingRotations[i] = bones[i].localRotation;
                landingScales[i] = bones[i].localScale;
            }
        }
        if (airborne) airborneSeconds += dt;
        wasAirborne = airborne;

        float cycleMeters = Mathf.Lerp(2.3f, 1.7f, stance);
        if (targetSpeed > 0.08f)
            phase = Mathf.Repeat(phase + dt *
                Mathf.Clamp(targetSpeed / cycleMeters, 0.25f, 2.5f), 1f);

        totalWeight = 0f;
        BaseClipName = null;
        if (airborne && (jump[cardinalFirst] != null ||
            inair[cardinalFirst] != null))
        {
            AnimationClip[] takeoff = crouched && crouchJump[cardinalFirst] != null
                ? crouchJump : jump;
            AnimationClip[] floating = crouched && crouchInair[cardinalFirst] != null
                ? crouchInair : inair;
            AnimationClip takeoffReference = takeoff[cardinalFirst];
            bool takingOff = jumpedAtTakeoff && takeoffReference != null &&
                airborneSeconds < takeoffReference.length;
            AnimationClip[] airClips = takingOff ? takeoff : floating;
            if (airClips[cardinalFirst] == null) airClips = inair;
            // The official airborne bank uses cardinal directions, while
            // grounded locomotion has eight samples. Blend adjacent cardinals.
            float airTime = takingOff ? airborneSeconds :
                Mathf.Max(0f, airborneSeconds -
                    (jumpedAtTakeoff && takeoffReference != null
                        ? takeoffReference.length : 0f));
            AddDirectionalSeconds(airClips, cardinalFirst, cardinalSecond,
                cardinal - Mathf.Floor(cardinal), 1f, airTime);
        }
        else
        {
            float moving = Mathf.SmoothStep(0f, 1f,
                Mathf.InverseLerp(0.08f, 0.55f, presentedSpeed));
            float running = Mathf.SmoothStep(0f, 1f,
                Mathf.InverseLerp(2.15f, 3.35f, presentedSpeed));
            float standing = 1f - stance;
            AddSample(idle, standing * (1f - moving), 0f);
            AddDirectional(walk, first, second, directionBlend,
                standing * moving * (1f - running), phase);
            AddDirectional(run, first, second, directionBlend,
                standing * moving * running, phase);
            AddSample(crouchIdle ?? idle, stance * (1f - moving), 0f);
            AddDirectional(crouch, first, second, directionBlend,
                stance * moving, phase);
        }
        if (totalWeight == 0f)
            AddSample(idle, 1f, 0f);
        ApplyBlendedPose();
        if (!airborne && landingSeconds > 0f)
        {
            landingSeconds = Mathf.Max(0f, landingSeconds - dt);
            float blend = 1f - landingSeconds / 0.12f;
            for (int i = 0; i < bones.Length; i++)
            {
                bones[i].localPosition = Vector3.Lerp(landingPositions[i],
                    bones[i].localPosition, blend);
                bones[i].localRotation = Quaternion.Slerp(landingRotations[i],
                    bones[i].localRotation, blend);
                bones[i].localScale = Vector3.Lerp(landingScales[i],
                    bones[i].localScale, blend);
            }
        }
        WeaponHoldWeight = hold != null ? 1f - stance : 0f;
        ApplyUpperOverlay(hold, 0f, WeaponHoldWeight);
        if (crouchHold != null)
        {
            ApplyUpperOverlay(crouchHold, 0f, stance);
            WeaponHoldWeight += stance;
        }
        ApplyAction(action, actionElapsed);
        ApplyApproximateAim(aimYaw, aimPitch);
        ApplyFireRecoil(action, actionElapsed);
    }

    private void AddDirectional(AnimationClip[] bank, int first, int second,
        float fraction, float weight, float normalizedTime)
    {
        if (weight <= 0.0001f) return;
        AnimationClip a = bank[first] ?? bank[0];
        AnimationClip b = bank[second] ?? bank[0];
        if (a == null && b == null) return;
        if (a == b)
        {
            AddSample(a, weight, normalizedTime * a.length);
            return;
        }
        if (a != null)
            AddSample(a, weight * (1f - fraction), normalizedTime * a.length);
        if (b != null)
            AddSample(b, weight * fraction, normalizedTime * b.length);
    }

    private void AddDirectionalSeconds(AnimationClip[] bank, int first,
        int second, float fraction, float weight, float seconds)
    {
        if (weight <= 0.0001f) return;
        AnimationClip a = bank[first] ?? bank[0];
        AnimationClip b = bank[second] ?? bank[0];
        if (a == b)
        {
            AddSample(a, weight, seconds);
            return;
        }
        if (a != null) AddSample(a, weight * (1f - fraction), seconds);
        if (b != null) AddSample(b, weight * fraction, seconds);
    }

    private void AddSample(AnimationClip clip, float weight, float time)
    {
        if (clip == null || weight <= 0.0001f) return;
        RestoreBindPose();
        clip.SampleAnimation(root.gameObject, Mathf.Clamp(time, 0f, clip.length));
        float next = totalWeight + weight;
        float portion = weight / next;
        for (int i = 0; i < bones.Length; i++)
        {
            Transform bone = bones[i];
            if (totalWeight == 0f)
            {
                blendedPositions[i] = bone.localPosition;
                blendedRotations[i] = bone.localRotation;
                blendedScales[i] = bone.localScale;
            }
            else
            {
                blendedPositions[i] = Vector3.LerpUnclamped(
                    blendedPositions[i], bone.localPosition, portion);
                blendedRotations[i] = Quaternion.SlerpUnclamped(
                    blendedRotations[i], bone.localRotation, portion);
                blendedScales[i] = Vector3.LerpUnclamped(
                    blendedScales[i], bone.localScale, portion);
            }
        }
        totalWeight = next;
        if (BaseClipName == null || weight >= totalWeight * 0.5f)
            BaseClipName = clipNames[clip];
    }

    private void ApplyBlendedPose()
    {
        if (totalWeight == 0f) return;
        for (int i = 0; i < bones.Length; i++)
        {
            bones[i].localPosition = blendedPositions[i];
            bones[i].localRotation = blendedRotations[i];
            bones[i].localScale = blendedScales[i];
        }
    }

    private void ApplyAction(Cs2WorldAction action, float elapsed)
    {
        AnimationClip clip = ResolveAction(action);
        float duration = ActionDuration(action);
        ActionClipName = clip != null ? clipNames[clip] : null;
        ActionWeight = 0f;
        if (clip == null || elapsed < 0f || elapsed >= duration) return;
        // Rifle draw clips begin with the prop ahead of both hands. Give the
        // new weapon hold time to hand off to that early draw pose so a remote
        // weapon swap does not flash an unsupported floating rifle.
        float fadeIn = Mathf.Clamp01(elapsed /
            (action == Cs2WorldAction.Equip ? 0.18f : 0.055f));
        float fadeOut = action == Cs2WorldAction.GrenadePrime ? 1f :
            Mathf.Clamp01((duration - elapsed) / 0.12f);
        float weight = Mathf.Min(fadeIn, fadeOut);
        if (weight <= 0f) return;
        ApplyUpperOverlay(clip,
            action == Cs2WorldAction.GrenadePrime
                ? Mathf.Min(elapsed, clip.length)
                : Mathf.Clamp01(elapsed / duration) * clip.length, weight);
        ActionWeight = weight;
    }

    private void ApplyFireRecoil(Cs2WorldAction action, float elapsed)
    {
        if (action != Cs2WorldAction.Fire || fire == null ||
            spine3 == null || weaponPivot == null || elapsed < 0f ||
            elapsed >= 0.195f) return;
        // The imported non-additive shoot companions move the M4 pivot by
        // only a few millimeters. Apply a short, visible kick to the upper
        // torso and carry the sibling weapon pivot by the same rotation so
        // the hands and held model recoil together. The source clip still
        // supplies the firearm-specific arm pose.
        float attack = Mathf.SmoothStep(0f, 1f, elapsed / 0.035f);
        float recovery = 1f - Mathf.SmoothStep(0f, 1f,
            (elapsed - 0.035f) / 0.16f);
        float degrees = (family == "pistol" ? 8f : 7f) *
            attack * recovery;
        if (degrees <= 0f) return;
        Vector3 right = root.parent != null ? root.parent.right : Vector3.right;
        Quaternion kick = Quaternion.AngleAxis(-degrees, right);
        Vector3 pivotAround = spine3.position;
        spine3.rotation = kick * spine3.rotation;
        weaponPivot.position = pivotAround + kick *
            (weaponPivot.position - pivotAround);
        weaponPivot.rotation = kick * weaponPivot.rotation;
    }

    private void ApplyUpperOverlay(AnimationClip clip, float time, float weight)
    {
        if (clip == null || weight <= 0f) return;
        // The authored weapon pivot is a sibling of the pelvis, while both
        // hands descend from it. Sparse upper clips leave the pelvis at bind
        // pose, although their weapon pivot is authored against the matching
        // standing or crouched idle pose. Carry it into the current gait pose.
        bool carryWeaponWithPelvis = pelvis != null && weaponPivot != null;
        bool crouchedClip = clip == crouchHold || clip == crouchReload;
        Vector3 referencePelvisPosition = root.TransformPoint(crouchedClip
            ? crouchReferencePelvisPosition : standingReferencePelvisPosition);
        Quaternion referencePelvisRotation = root.rotation * (crouchedClip
            ? crouchReferencePelvisRotation : standingReferencePelvisRotation);
        Vector3 basePelvisPosition = carryWeaponWithPelvis
            ? pelvis.position : Vector3.zero;
        Quaternion basePelvisRotation = carryWeaponWithPelvis
            ? pelvis.rotation : Quaternion.identity;
        Vector3 basePivotPosition = carryWeaponWithPelvis
            ? weaponPivot.position : Vector3.zero;
        Quaternion basePivotRotation = carryWeaponWithPelvis
            ? weaponPivot.rotation : Quaternion.identity;
        // Save the base pose in reusable arrays before the full upper clip
        // samples. Pelvis and legs retain their current locomotion phase.
        for (int i = 0; i < bones.Length; i++)
        {
            blendedPositions[i] = bones[i].localPosition;
            blendedRotations[i] = bones[i].localRotation;
            blendedScales[i] = bones[i].localScale;
        }
        RestoreBindPose();
        clip.SampleAnimation(root.gameObject, Mathf.Clamp(time, 0f, clip.length));
        Vector3 sampledPivotPosition = carryWeaponWithPelvis
            ? weaponPivot.position : Vector3.zero;
        Quaternion sampledPivotRotation = carryWeaponWithPelvis
            ? weaponPivot.rotation : Quaternion.identity;
        for (int i = 0; i < bones.Length; i++)
        {
            if (!upperBody[i])
            {
                bones[i].localPosition = blendedPositions[i];
                bones[i].localRotation = blendedRotations[i];
                bones[i].localScale = blendedScales[i];
                continue;
            }
            bones[i].localPosition = Vector3.LerpUnclamped(
                blendedPositions[i], bones[i].localPosition, weight);
            bones[i].localRotation = Quaternion.SlerpUnclamped(
                blendedRotations[i], bones[i].localRotation, weight);
            bones[i].localScale = Vector3.LerpUnclamped(
                blendedScales[i], bones[i].localScale, weight);
        }
        if (carryWeaponWithPelvis)
        {
            Quaternion pelvisDelta = basePelvisRotation *
                Quaternion.Inverse(referencePelvisRotation);
            Vector3 mappedPivotPosition = basePelvisPosition + pelvisDelta *
                (sampledPivotPosition - referencePelvisPosition);
            Quaternion mappedPivotRotation = pelvisDelta * sampledPivotRotation;
            weaponPivot.position = Vector3.LerpUnclamped(basePivotPosition,
                mappedPivotPosition, weight);
            weaponPivot.rotation = Quaternion.SlerpUnclamped(basePivotRotation,
                mappedPivotRotation, weight);
        }
    }

    private void ApplyApproximateAim(float aimYaw, float aimPitch)
    {
        // Source 2's worldmodel graph declares aim_angle_pitch/yaw and Aim IK,
        // but the exported graph does not yield a Unity-ready solver. These
        // restrained rotations are a documented presentation approximation.
        float bodyYaw = root.parent != null ? root.parent.eulerAngles.y : aimYaw;
        float yaw = Mathf.Clamp(Mathf.DeltaAngle(bodyYaw, aimYaw), -45f, 45f);
        float pitch = Mathf.Clamp(aimPitch, -55f, 55f);
        Vector3 right = root.parent != null ? root.parent.right : Vector3.right;
        Vector3 oldSpinePosition = spine3 != null ? spine3.position : Vector3.zero;
        Quaternion oldSpineRotation = spine3 != null
            ? spine3.rotation : Quaternion.identity;
        if (spine1 != null)
            spine1.rotation = Quaternion.AngleAxis(yaw * 0.5f, Vector3.up) *
                Quaternion.AngleAxis(pitch * 0.55f, right) * spine1.rotation;
        if (spine3 != null)
            spine3.rotation = Quaternion.AngleAxis(yaw * 0.3f, Vector3.up) *
                Quaternion.AngleAxis(pitch * 0.25f, right) * spine3.rotation;
        // Source 2 keeps its weapon pivot outside the spine hierarchy. Carry
        // the authored socket along with the adjusted hand chain so aiming
        // cannot leave the weapon floating at the unadjusted torso pose.
        if (spine3 != null && weaponPivot != null)
        {
            Quaternion correction = spine3.rotation *
                Quaternion.Inverse(oldSpineRotation);
            weaponPivot.position = spine3.position + correction *
                (weaponPivot.position - oldSpinePosition);
            weaponPivot.rotation = correction * weaponPivot.rotation;
        }
    }

    private AnimationClip ResolveAction(Cs2WorldAction action)
    {
        switch (action)
        {
            case Cs2WorldAction.Fire: return fire;
            case Cs2WorldAction.Reload:
                return stance >= 0.5f && crouchReload != null
                    ? crouchReload : reload;
            case Cs2WorldAction.Equip: return equip;
            case Cs2WorldAction.GrenadePrime: return grenadePrime;
            case Cs2WorldAction.GrenadeThrow: return grenadeThrow;
            case Cs2WorldAction.GrenadeThrowUnderhand:
                return grenadeThrowUnderhand ?? grenadeThrow;
            case Cs2WorldAction.KnifeAttack:
                return stance >= 0.5f && crouchKnifeAttack != null
                    ? crouchKnifeAttack : knifeAttack;
            case Cs2WorldAction.KnifeHeavyAttack:
                return stance >= 0.5f && crouchKnifeHeavyAttack != null
                    ? crouchKnifeHeavyAttack : knifeHeavyAttack;
            default: return null;
        }
    }

    private AnimationClip Get(string name)
    {
        AnimationClip clip;
        return clips.TryGetValue(name, out clip) ? clip : null;
    }

    private void RestoreBindPose()
    {
        for (int i = 0; i < bones.Length; i++)
        {
            bones[i].localPosition = bindPositions[i];
            bones[i].localRotation = bindRotations[i];
            bones[i].localScale = bindScales[i];
        }
    }

    private void CacheReferencePelvisPoses()
    {
        if (pelvis == null) return;
        // Weapon changes are infrequent. Sample each complete idle clip once
        // so sparse weapon actions have a meaningful pelvis reference.
        for (int i = 0; i < bones.Length; i++)
        {
            blendedPositions[i] = bones[i].localPosition;
            blendedRotations[i] = bones[i].localRotation;
            blendedScales[i] = bones[i].localScale;
        }
        try
        {
            RestoreBindPose();
            if (idle != null) idle.SampleAnimation(root.gameObject, 0f);
            standingReferencePelvisPosition =
                root.InverseTransformPoint(pelvis.position);
            standingReferencePelvisRotation =
                Quaternion.Inverse(root.rotation) * pelvis.rotation;

            RestoreBindPose();
            AnimationClip crouchReference = crouchIdle ?? idle;
            if (crouchReference != null)
                crouchReference.SampleAnimation(root.gameObject, 0f);
            crouchReferencePelvisPosition =
                root.InverseTransformPoint(pelvis.position);
            crouchReferencePelvisRotation =
                Quaternion.Inverse(root.rotation) * pelvis.rotation;
        }
        finally
        {
            for (int i = 0; i < bones.Length; i++)
            {
                bones[i].localPosition = blendedPositions[i];
                bones[i].localRotation = blendedRotations[i];
                bones[i].localScale = blendedScales[i];
            }
        }
    }

    private static bool IsUpperBody(Transform bone, Transform model)
    {
        for (Transform cursor = bone; cursor != null && cursor != model;
            cursor = cursor.parent)
            if (cursor.name == "spine_0" || cursor.name == "wpnPivot")
                return true;
        return false;
    }

    private static void CollectBones(Transform parent, List<Transform> found)
    {
        for (int i = 0; i < parent.childCount; i++)
        {
            Transform child = parent.GetChild(i);
            found.Add(child);
            CollectBones(child, found);
        }
    }

    private static void LoadSourcePaths()
    {
        if (sourcePaths != null) return;
        sourcePaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        TextAsset map = Resources.Load<TextAsset>(
            "Agents/Animated/world-animation-sources");
        if (map == null) return;
        string[] lines = map.text.Split('\n');
        foreach (string line in lines)
        {
            int tab = line.IndexOf('\t');
            if (tab <= 0) continue;
            int end = line.IndexOf('\t', tab + 1);
            string name = line.Substring(0, tab).Trim();
            string path = (end >= 0 ? line.Substring(tab + 1, end - tab - 1)
                : line.Substring(tab + 1)).Trim();
            if (!sourcePaths.ContainsKey(name)) sourcePaths.Add(name, path);
        }
    }

    private static string SourcePath(string clipName)
    {
        if (string.IsNullOrEmpty(clipName) || sourcePaths == null)
            return string.Empty;
        string path;
        return sourcePaths.TryGetValue(clipName, out path) ? path : string.Empty;
    }
}
