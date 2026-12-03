using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Presents the local player's death using the same imported CS2 agent and
/// ragdoll adapter as the bots. The camera keeps moving around the body,
/// then follows a living teammate when one is available.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(FirstPersonViewer))]
[DefaultExecutionOrder(200)]
public sealed class Cs2LocalDeathView : MonoBehaviour
{
    private const float ChaseDelaySeconds = 1.5f;
    private const float CorpseOrbitDegreesPerSecond = 14f;
    private const float CorpseCameraResponse = 6.5f;
    private const float ChaseCameraResponse = 10f;

    private readonly RaycastHit[] clearanceHits = new RaycastHit[32];
    private FirstPersonViewer viewer;
    private FirstPersonViewmodel viewmodel;
    private Camera viewCamera;
    private GameObject corpseRoot;
    private Transform corpseModel;
    private AnimationClip deathClip;
    private Cs2Damageable attacker;
    private Cs2Damageable spectatedBody;
    private bool active;
    private bool lanSpectating;
    private bool ragdollActive;
    private float startedAt;
    private Vector3 corpseViewForward;

    public bool IsActive => active;
    public bool HasCorpse => corpseRoot != null;
    public bool HasRagdoll => ragdollActive;
    public bool IsSpectatingTeammate => spectatedBody != null;

    private void Awake()
    {
        viewer = GetComponent<FirstPersonViewer>();
        viewmodel = GetComponent<FirstPersonViewmodel>();
        viewCamera = viewer != null ? viewer.ViewCamera : null;
    }

    /// <summary>Call once for the accepted local-player death, after disabling
    /// the player controller so camera clearance ignores its capsule.</summary>
    public void Present(Cs2DamageResult result)
    {
        if (active || result.Victim == null || !result.Killed) return;
        if (viewer == null) viewer = GetComponent<FirstPersonViewer>();
        if (viewmodel == null) viewmodel = GetComponent<FirstPersonViewmodel>();
        if (viewCamera == null && viewer != null) viewCamera = viewer.ViewCamera;
        if (viewer == null || viewCamera == null) return;

        lanSpectating = false;
        spectatedBody = null;
        attacker = result.Attacker;
        SpawnCorpse(result);
        SetCorpseViewDirection();
        startedAt = Time.unscaledTime;
        active = true;
        viewer.SetDeathViewActive(true);
        if (viewmodel != null) viewmodel.SetDeathHidden(true);
    }

    /// <summary>Enter a direct LAN chase view without showing a death body.
    /// The first living player is selected immediately and replaced if they die.</summary>
    public void BeginLanSpectating()
    {
        if (viewer == null) viewer = GetComponent<FirstPersonViewer>();
        if (viewmodel == null) viewmodel = GetComponent<FirstPersonViewmodel>();
        if (viewCamera == null && viewer != null) viewCamera = viewer.ViewCamera;
        if (viewer == null || viewCamera == null) return;

        if (active) ResetForRound();
        startedAt = Time.unscaledTime;
        spectatedBody = null;
        lanSpectating = true;
        active = true;
        viewer.SetDeathViewActive(true);
        viewer.SetCombatLocked(true);
        CharacterController controller = GetComponent<CharacterController>();
        if (controller != null) controller.enabled = false;
        if (viewmodel != null) viewmodel.SetDeathHidden(true);

        Vector3 position;
        Quaternion rotation;
        if (TryTeammateCamera(out position, out rotation))
            viewCamera.transform.SetPositionAndRotation(position, rotation);
        viewCamera.fieldOfView = FirstPersonViewer.Cs2VerticalFieldOfView;
    }

    public void ResetForRound()
    {
        active = false;
        lanSpectating = false;
        ragdollActive = false;
        attacker = null;
        spectatedBody = null;
        deathClip = null;
        corpseModel = null;
        if (viewer != null) viewer.SetDeathViewActive(false);
        if (viewmodel == null) viewmodel = GetComponent<FirstPersonViewmodel>();
        if (viewmodel != null) viewmodel.SetDeathHidden(false);
        if (corpseRoot != null)
        {
            corpseRoot.SetActive(false);
            Destroy(corpseRoot);
            corpseRoot = null;
        }
    }

    private void SpawnCorpse(Cs2DamageResult result)
    {
        corpseRoot = new GameObject("Local player death body");
        corpseRoot.layer = 8;
        corpseRoot.transform.SetPositionAndRotation(transform.position,
            transform.rotation);
        string side = result.Victim.Team == Cs2MatchTeam.CounterTerrorists
            ? "SAS" : "Leet";
        string resource = "Agents/Animated/" + side + "/animated";
        GameObject prefab = Resources.Load<GameObject>(resource);
        if (prefab == null)
        {
            resource = "Agents/" + side + "/" + side;
            prefab = Resources.Load<GameObject>(resource);
        }
        if (prefab == null)
        {
            Debug.LogWarning("CS2 local death body is missing: " + resource, this);
            return;
        }

        GameObject instance = Instantiate(prefab, corpseRoot.transform, false);
        instance.name = "Agent model";
        corpseModel = instance.transform;
        corpseModel.localPosition = Vector3.zero;
        corpseModel.localRotation = Quaternion.identity;
        corpseModel.localScale = Vector3.one * 0.92f;
        foreach (Collider collider in instance.GetComponentsInChildren<Collider>(true))
            collider.enabled = false;
        foreach (Animator animator in instance.GetComponentsInChildren<Animator>(true))
            animator.enabled = false;
        foreach (Animation animation in instance.GetComponentsInChildren<Animation>(true))
            animation.enabled = false;
        foreach (Renderer renderer in instance.GetComponentsInChildren<Renderer>(true))
            renderer.gameObject.layer = 0;

        Dictionary<string, AnimationClip> worldClips =
            new Dictionary<string, AnimationClip>(StringComparer.Ordinal);
        foreach (AnimationClip clip in Resources.LoadAll<AnimationClip>(resource))
        {
            if (clip == null || clip.empty) continue;
            string name = clip.name;
            int separator = Math.Max(name.LastIndexOf('/'), name.LastIndexOf('\\'));
            if (separator >= 0) name = name.Substring(separator + 1);
            if (!worldClips.ContainsKey(name)) worldClips.Add(name, clip);
            if (string.Equals(name, "death", StringComparison.OrdinalIgnoreCase))
                deathClip = clip;
        }
        // There is no rendered local world body during first-person play.
        // Reconstruct its current movement/aim/action pose from the same
        // simulation and official clips before activating the ragdoll.
        if (worldClips.ContainsKey("idle_rifle") && viewer != null)
        {
            Cs2WorldAnimation worldPose =
                new Cs2WorldAnimation(corpseModel, worldClips);
            Cs2WeaponCatalog.WeaponInfo equipped;
            string weaponId = viewmodel != null ? viewmodel.ActiveWeaponId : null;
            bool knownWeapon = Cs2WeaponCatalog.TryGet(weaponId, out equipped);
            worldPose.SetWeapon(weaponId, knownWeapon &&
                equipped.Slot == FirstPersonViewmodel.WeaponSlot.Secondary,
                knownWeapon ? equipped.ReloadSeconds : 2f);
            Vector3 aimForward = transform.forward;
            Vector3 aimUp;
            viewer.ReadAim(out aimForward, out aimUp);
            float aimPitch = Mathf.Asin(Mathf.Clamp(-aimForward.y, -1f, 1f)) *
                Mathf.Rad2Deg;
            Vector3 flatAim = Vector3.ProjectOnPlane(aimForward, Vector3.up);
            float aimYaw = flatAim.sqrMagnitude > 0.0001f
                ? Mathf.Atan2(flatAim.x, flatAim.z) * Mathf.Rad2Deg
                : transform.eulerAngles.y;
            Cs2WorldAction action = Cs2WorldAction.None;
            float actionTime = 0f;
            if (viewmodel != null)
            {
                string skeletalAction = viewmodel.ActiveSkeletalAction;
                actionTime = viewmodel.ActiveSkeletalActionTime;
                if (viewmodel.IsReloading) action = Cs2WorldAction.Reload;
                else if (skeletalAction == "draw") action = Cs2WorldAction.Equip;
                else if (skeletalAction == "pullpin")
                    action = Cs2WorldAction.GrenadePrime;
                else if (skeletalAction == "throw")
                    action = Cs2WorldAction.GrenadeThrow;
                else if (skeletalAction == "throw_underhand")
                    action = Cs2WorldAction.GrenadeThrowUnderhand;
                else if (!string.IsNullOrEmpty(skeletalAction) &&
                    (skeletalAction.StartsWith("fire", StringComparison.Ordinal) ||
                     skeletalAction == "heavy"))
                    action = knownWeapon &&
                        equipped.Slot == FirstPersonViewmodel.WeaponSlot.Melee
                            ? skeletalAction == "heavy"
                                ? Cs2WorldAction.KnifeHeavyAttack :
                                  Cs2WorldAction.KnifeAttack
                            : Cs2WorldAction.Fire;
            }
            Vector3 finalVelocity = viewer.VelocityUnitsPerSecond *
                FirstPersonViewer.MetersPerSourceUnit;
            worldPose.SnapMovementState(finalVelocity, viewer.IsDucked);
            worldPose.Evaluate(finalVelocity,
                aimYaw, aimPitch, viewer.IsDucked,
                viewer.IsAirborne, action, actionTime, 0f);
        }
        else if (deathClip != null) deathClip.SampleAnimation(instance, 0f);

        Vector3 impulse = result.HitDirection;
        if (impulse.sqrMagnitude < 0.0001f)
            impulse = attacker != null
                ? transform.position - attacker.transform.position
                : -transform.forward;
        impulse = impulse.sqrMagnitude > 0.0001f
            ? impulse.normalized : -transform.forward;
        Vector3 hitPoint = result.Point;
        if ((hitPoint - transform.position).sqrMagnitude > 9f)
            hitPoint = transform.position + Vector3.up * 1.1f;
        ragdollActive = Cs2BotRagdoll.Activate(corpseModel, hitPoint, impulse,
            viewer != null ? viewer.VelocityUnitsPerSecond *
                FirstPersonViewer.MetersPerSourceUnit : Vector3.zero);
        if (!ragdollActive && deathClip == null)
            corpseModel.localRotation = Quaternion.Euler(0f, 0f, 75f);
    }

    private void SetCorpseViewDirection()
    {
        corpseViewForward = Vector3.ProjectOnPlane(viewCamera.transform.rotation *
            Vector3.forward, Vector3.up);
        if (corpseViewForward.sqrMagnitude < 0.001f)
            corpseViewForward = transform.forward;
        corpseViewForward.Normalize();
    }

    private void GetCorpseCamera(float elapsed, out Vector3 position,
        out Quaternion rotation)
    {
        Vector3 focus = (corpseRoot != null
            ? corpseRoot.transform.position : transform.position) +
            Vector3.up * 0.9f;
        Vector3 direction = Quaternion.AngleAxis(
            elapsed * CorpseOrbitDegreesPerSecond, Vector3.up) *
            corpseViewForward;
        Vector3 desired = focus - direction * 2.35f + Vector3.up * 0.6f;
        position = ClearCameraPosition(focus, desired,
            GetComponent<Cs2Damageable>());
        rotation = LookAt(position, focus);
    }

    private Vector3 ClearCameraPosition(Vector3 focus, Vector3 desired,
        Cs2Damageable ignoredBody)
    {
        Vector3 offset = desired - focus;
        float length = offset.magnitude;
        if (length < 0.001f) return desired;
        Vector3 direction = offset / length;
        int count = Physics.SphereCastNonAlloc(focus, 0.12f, direction,
            clearanceHits, length, Cs2LocalMatch.HitMask,
            QueryTriggerInteraction.Ignore);
        float clearLength = length;
        for (int i = 0; i < count; i++)
        {
            Collider collider = clearanceHits[i].collider;
            if (collider == null || (ignoredBody != null &&
                collider.GetComponentInParent<Cs2Damageable>() == ignoredBody) ||
                (corpseRoot != null &&
                collider.transform.IsChildOf(corpseRoot.transform)))
                continue;
            clearLength = Mathf.Min(clearLength,
                Mathf.Max(0.02f, clearanceHits[i].distance - 0.12f));
        }
        return focus + direction * clearLength;
    }

    private bool CanSpectate(Cs2Damageable body, Cs2Damageable local)
    {
        Cs2LocalMatch match = Cs2LocalMatch.Instance;
        bool roundFinishedOnLan = match != null &&
            (match.IsLanHost || match.IsLanClient) &&
            match.Phase == Cs2RoundPhase.RoundOver;
        return body != null && body != local && body.isActiveAndEnabled &&
            body.gameObject.activeInHierarchy && body.IsAlive &&
            body.Team != Cs2MatchTeam.Neutral &&
            (lanSpectating || roundFinishedOnLan ||
             (local != null && body.Team == local.Team));
    }

    private Cs2Damageable FindLivingTeammate()
    {
        Cs2LocalMatch match = Cs2LocalMatch.Instance;
        Cs2Damageable local = GetComponent<Cs2Damageable>();
        if (local == null) return null;
        Cs2Damageable opponent = null;

        // Host avatars are owned by the match; client replicas are owned by
        // the LAN session. Both expose the same damageable target for chase.
        if (match != null && match.IsLanHost)
        {
            for (int i = 0; i < match.LanPlayerCount; i++)
            {
                Cs2LanPlayerState player = match.GetLanPlayerState(i);
                Cs2Damageable body = match.GetLanPlayerBody(player.Id);
                if (!CanSpectate(body, local)) continue;
                if (lanSpectating || body.Team == local.Team) return body;
                if (opponent == null) opponent = body;
            }
        }
        else
        {
            Cs2LanSession session = Cs2LanSession.Instance;
            if (session != null && session.IsClient)
            {
                for (int i = 0; i < session.RemoteAvatarCount; i++)
                {
                    Cs2Damageable body = session.GetRemoteAvatarBody(i);
                    if (!CanSpectate(body, local)) continue;
                    if (lanSpectating || body.Team == local.Team) return body;
                    if (opponent == null) opponent = body;
                }
            }
        }

        if (match == null) return null;
        for (int i = 0; i < match.BotCount; i++)
        {
            Cs2Bot bot = match.GetBot(i);
            if (bot != null && bot.isActiveAndEnabled &&
                CanSpectate(bot.Body, local))
                return bot.Body;
        }
        return opponent;
    }

    private bool TryTeammateCamera(out Vector3 position, out Quaternion rotation)
    {
        position = viewCamera.transform.position;
        rotation = viewCamera.transform.rotation;
        Cs2Damageable local = GetComponent<Cs2Damageable>();
        if (!CanSpectate(spectatedBody, local))
            spectatedBody = FindLivingTeammate();
        if (spectatedBody == null) return false;
        Vector3 focus = spectatedBody.AimPoint;
        Vector3 desired = focus - spectatedBody.transform.forward * 2.3f +
            Vector3.up * 0.55f;
        position = ClearCameraPosition(focus, desired, spectatedBody);
        // This is a chase view; the project does not yet have a spectator
        // viewmodel or player-select input.
        rotation = LookAt(position, focus + spectatedBody.transform.forward);
        return true;
    }

    private static Quaternion LookAt(Vector3 cameraPosition, Vector3 focus)
    {
        Vector3 direction = focus - cameraPosition;
        return direction.sqrMagnitude > 0.001f
            ? Quaternion.LookRotation(direction.normalized, Vector3.up)
            : Quaternion.identity;
    }

    private void LateUpdate()
    {
        if (!active || viewCamera == null) return;
        float elapsed = Mathf.Max(0f, Time.unscaledTime - startedAt);
        if (!ragdollActive && corpseModel != null && deathClip != null)
            deathClip.SampleAnimation(corpseModel.gameObject,
                Mathf.Min(deathClip.length, elapsed));

        Vector3 position = viewCamera.transform.position;
        Quaternion rotation = viewCamera.transform.rotation;
        bool chasing = (lanSpectating || elapsed >= ChaseDelaySeconds) &&
            TryTeammateCamera(out position, out rotation);
        if (!chasing && !lanSpectating)
            GetCorpseCamera(elapsed, out position, out rotation);

        float response = chasing ? ChaseCameraResponse : CorpseCameraResponse;
        float blend = 1f - Mathf.Exp(-response * Time.unscaledDeltaTime);
        viewCamera.transform.SetPositionAndRotation(
            Vector3.Lerp(viewCamera.transform.position, position, blend),
            Quaternion.Slerp(viewCamera.transform.rotation, rotation, blend));
        viewCamera.fieldOfView = FirstPersonViewer.Cs2VerticalFieldOfView;
    }

    private void OnDisable()
    {
        if (active) ResetForRound();
    }

    private void OnDestroy()
    {
        if (active) ResetForRound();
    }
}
