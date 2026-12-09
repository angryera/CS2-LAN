using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Player movement, weapon handling, grenade, and round cues. Shot and impact
/// audio stays in Cs2ShotEffects; this component owns a separate voice pool so
/// short gameplay cues can overlap without cutting one another off.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(FirstPersonViewer))]
[DefaultExecutionOrder(-50)]
public sealed class Cs2GameplayAudio : MonoBehaviour
{
    private const int MaxVoices = 32;
    private const float StepStrideUnits = 64f;
    private const float MinFootstepSpeedUnits = 12f;
    private const float WorldFootstepMaxDistance = 28f;
    // Keep enemy movement above cosmetic impacts, but below gunshots.
    private const int WorldFootstepPriority = 120;
    private const float FootstepMinDistance = 2f;
    private const float FootstepStereoWidth = 1.15f;
    private const float FootstepMaxPan = 0.9f;

    private sealed class ClipSet
    {
        public AudioClip[] Clips;
        public int NextIndex;

        public AudioClip Next()
        {
            AudioClip clip = Clips[NextIndex];
            NextIndex = (NextIndex + 1) % Clips.Length;
            return clip;
        }
    }

    private sealed class Voice
    {
        public AudioSource Source;
        public AudioLowPassFilter LowPass;
        public float Started;
        public float BaseVolume;
        public Cs2AudioChannel Channel;
        public bool StereoFootstep;
        public bool FootstepOccluded;
    }

    [Serializable]
    public sealed class ReloadEventManifest
    {
        public ReloadWeapon[] weapons;
    }

    [Serializable]
    public sealed class ReloadWeapon
    {
        public string weaponId;
        public ReloadAction[] actions;
    }

    [Serializable]
    public sealed class ReloadAction
    {
        public string action;
        public string sourceClip;
        public float durationSeconds;
        public ReloadEvent[] events;
    }

    [Serializable]
    public sealed class ReloadEvent
    {
        public float time;
        public string path;
        public string[] variants;
        public float volume;
        public float pitch;
        public float volumeRandomMin;
        public float volumeRandomMax;
        public float pitchRandomMin;
        public float pitchRandomMax;
        public float delaySeconds;
        public float[] positionOffset;
    }

    internal sealed class ScheduledReloadEvent
    {
        public ReloadEvent Cue;
        public float Time;
        public int Order;
    }

    public sealed class ReloadSchedule
    {
        internal ScheduledReloadEvent[] Events;
        internal int NextEvent;
    }

    public static Cs2GameplayAudio Instance { get; private set; }

    private readonly Dictionary<string, ClipSet> clipSets =
        new Dictionary<string, ClipSet>(StringComparer.OrdinalIgnoreCase);
    private readonly List<Voice> voices = new List<Voice>(MaxVoices);
    private readonly System.Random variation = new System.Random();
    private readonly Dictionary<string, Dictionary<string, ReloadEvent[]>> reloadTimelines =
        new Dictionary<string, Dictionary<string, ReloadEvent[]>>(StringComparer.OrdinalIgnoreCase);
    private static ReloadEventManifest sharedReloadManifest;
    private static bool reloadManifestLoaded;
    private GameObject voiceRoot;
    private float stepDistanceUnits;
    private float stepIdleSeconds;
    private Transform listenerTransform;
    private bool suppressNextLanding = true;
    private string reloadingWeapon;
    private ReloadSchedule activeReloadSchedule;
    private float reloadStartedAt;
    private float reloadDuration;
    private Voice roundCueVoice;
    private AudioClip roundCueClip;

    private void Awake()
    {
        Instance = this;
        voiceRoot = new GameObject("CS2 gameplay audio voices");
        LoadReloadTimelines();
    }

    private void OnEnable()
    {
        Cs2AudioSettings.VolumesChanged += RefreshVoiceVolumes;
    }

    private void OnDisable()
    {
        Cs2AudioSettings.VolumesChanged -= RefreshVoiceVolumes;
    }

    private void Update()
    {
        if (reloadingWeapon == null) return;
        float progress = (Time.time - reloadStartedAt) / reloadDuration;
        EmitReloadEvents(activeReloadSchedule, progress, transform.position, false);
    }

    private void LateUpdate()
    {
        Transform listener = ListenerTransform();
        if (listener == null) return;
        for (int i = 0; i < voices.Count; i++)
        {
            Voice voice = voices[i];
            if (voice.StereoFootstep && voice.Source.isPlaying)
                UpdateStereoFootstep(voice, listener);
        }
    }

    /// <summary>Call after an accepted fixed movement tick, using actual displacement.</summary>
    public void RecordPlayerMovement(Vector3 before, Vector3 after,
        bool wasGrounded, bool isGrounded, bool jumped, float previousVerticalSpeed,
        float duckAmount, bool walking)
    {
        if (jumped)
        {
            PlayLocal("Sounds/Movement/jump", 0.48f);
            stepDistanceUnits = 0f;
            stepIdleSeconds = 0f;
            suppressNextLanding = false;
            return;
        }

        if (!isGrounded)
        {
            stepDistanceUnits = 0f;
            stepIdleSeconds = 0f;
            return;
        }

        if (!wasGrounded)
        {
            if (!suppressNextLanding && previousVerticalSpeed < -100f)
            {
                string surface = SurfaceName(GroundSurface(after));
                float volume = Mathf.Lerp(0.32f, 0.65f,
                    Mathf.InverseLerp(120f, 600f, -previousVerticalSpeed));
                PlayLocalWithFallback("Sounds/Movement/" + surface + "_land",
                    "Sounds/Movement/land", volume);
            }
            suppressNextLanding = false;
            stepDistanceUnits = 0f;
            stepIdleSeconds = 0f;
            return;
        }

        suppressNextLanding = false;
        if (walking)
        {
            // CS2's deliberate walk does not emit movement footsteps. Clear
            // the run cadence so releasing Shift cannot trigger a queued step.
            stepDistanceUnits = 0f;
            stepIdleSeconds = 0f;
            return;
        }
        Vector3 movement = after - before;
        movement.y = 0f;
        float movedUnits = movement.magnitude / FirstPersonViewer.MetersPerSourceUnit;
        float speedUnits = movedUnits / FirstPersonViewer.MovementTickSeconds;
        if (movedUnits > 20f)
        {
            stepDistanceUnits = 0f;
            stepIdleSeconds = 0f;
            return;
        }
        if (speedUnits < MinFootstepSpeedUnits)
        {
            stepIdleSeconds += FirstPersonViewer.MovementTickSeconds;
            if (stepIdleSeconds > 0.25f) stepDistanceUnits = 0f;
            return;
        }

        stepIdleSeconds = 0f;
        bool crouched = duckAmount > 0.5f;
        float strideUnits = crouched ? 38f : StepStrideUnits;
        if (stepDistanceUnits <= 0f) stepDistanceUnits = strideUnits * 0.5f;
        stepDistanceUnits += movedUnits;
        if (stepDistanceUnits < strideUnits) return;
        stepDistanceUnits -= strideUnits;

        string footstep = "Sounds/Movement/" +
            SurfaceName(GroundSurface(after)) + "_step";
        float gain = crouched ? 0.48f : 0.78f;
        PlayLocalWithFallback(footstep, "Sounds/Movement/concrete_step", gain);
    }

    public void ResetMovement()
    {
        stepDistanceUnits = 0f;
        stepIdleSeconds = 0f;
        suppressNextLanding = true;
    }

    public void PlayBotFootstep(Collider surface, Vector3 position, float speedUnits)
    {
        if (speedUnits < MinFootstepSpeedUnits) return;
        string path = "Sounds/Movement/" + SurfaceName(surface) + "_step";
        PlayWorldWithFallback(path, "Sounds/Movement/concrete_step",
            position, 0.65f, WorldFootstepMaxDistance, WorldFootstepPriority);
    }

    public void PlayBotReloadEvents(ReloadSchedule schedule,
        float progress, Vector3 position)
    {
        EmitReloadEvents(schedule, progress, position, true);
    }

    public void PlayWeaponDraw(string weaponId)
    {
        if (!string.IsNullOrEmpty(weaponId) &&
            GrenadePath(weaponId, "draw") != "Sounds/Grenades/common_draw")
            PlayLocalWithFallback(GrenadePath(weaponId, "draw"),
                "Sounds/Weapons/common_draw", 0.46f);
        else
            PlayWeaponPhase(weaponId, "draw", 0.46f, false, transform.position);
    }

    public void BeginReload(string weaponId, string action, float duration,
        float clipEnd = 1f, float clipStart = 0f)
    {
        CancelReload();
        if (string.IsNullOrEmpty(weaponId)) return;
        reloadingWeapon = weaponId;
        activeReloadSchedule = CreateReloadSchedule(weaponId, action, duration,
            clipEnd, clipStart);
        reloadStartedAt = Time.time;
        reloadDuration = Mathf.Max(0.1f, duration);
    }

    public void CancelReload()
    {
        reloadingWeapon = null;
        activeReloadSchedule = null;
    }

    public void CompleteReload()
    {
        if (reloadingWeapon != null)
            EmitReloadEvents(activeReloadSchedule, 1f, transform.position, false);
        CancelReload();
    }

    public void PlayGrenadePin(string weaponId)
    {
        PlayLocalWithFallback(GrenadePath(weaponId, "pin"),
            "Sounds/Grenades/common_pin", 0.58f);
    }

    public void PlayGrenadeThrow(string weaponId)
    {
        PlayLocalWithFallback(GrenadePath(weaponId, "throw"),
            "Sounds/Grenades/common_throw", 0.5f);
    }

    public void PlayGrenadeBounce(string weaponId, Vector3 position, float speedUnits)
    {
        if (speedUnits < 80f) return;
        float gain = Mathf.Lerp(0.22f, 0.6f,
            Mathf.InverseLerp(80f, 500f, speedUnits));
        PlayWorldWithFallback(GrenadePath(weaponId, "bounce"),
            "Sounds/Grenades/common_bounce", position, gain, 25f, 160);
    }

    public void PlayGrenadeExplode(string weaponId, Vector3 position)
    {
        // The decoy's first fake shot is emitted by the projectile at activation.
        if (weaponId == "weapon_decoy") return;
        if (weaponId == "weapon_smokegrenade")
        {
            PlayWorldWithFallback("Sounds/Grenades/smoke_emit",
                "Sounds/Grenades/smoke_explode", position, 0.72f, 35f, 105);
            return;
        }
        PlayWorldWithFallback(GrenadePath(weaponId, "explode"),
            "Sounds/Grenades/common_explode", position, 0.95f, 55f, 85);
        if (weaponId != "weapon_flashbang") return;

        FirstPersonViewer viewer = GetComponent<FirstPersonViewer>();
        Vector3 ear = viewer != null && viewer.ViewCamera != null
            ? viewer.ViewCamera.transform.position : transform.position + Vector3.up;
        float distance = Vector3.Distance(ear, position);
        if (distance >= 16f || Physics.Linecast(ear, position,
                Physics.DefaultRaycastLayers & ~(1 << 8),
                QueryTriggerInteraction.Ignore)) return;
        PlayLocal("Sounds/Grenades/flash_ring",
            0.55f * (1f - distance / 16f));
    }

    public void PlayDecoyPulse(Vector3 position)
    {
        PlayWorldWithFallback("Sounds/Shots/weapon_ak47",
            "Sounds/Shots/weapon_m4a1", position, 0.46f, 38f, 145);
    }

    public void PlayBuyStart()
    {
        StopRoundCue();
        roundCueVoice = PlayLocal("Sounds/Rounds/buy_start", 0.36f);
        roundCueClip = roundCueVoice != null ? roundCueVoice.Source.clip : null;
    }

    public void PlayLiveStart()
    {
        StopRoundCue();
        roundCueVoice = PlayLocal("Sounds/Rounds/live_start", 0.47f);
        roundCueClip = roundCueVoice != null ? roundCueVoice.Source.clip : null;
    }

    private void StopRoundCue()
    {
        if (roundCueVoice != null && roundCueVoice.Source.clip == roundCueClip)
            roundCueVoice.Source.Stop();
        roundCueVoice = null;
        roundCueClip = null;
    }

    private static string GrenadePath(string weaponId, string action)
    {
        string kind;
        switch (weaponId)
        {
            case "weapon_hegrenade": kind = "he"; break;
            case "weapon_flashbang": kind = "flash"; break;
            case "weapon_smokegrenade": kind = "smoke"; break;
            case "weapon_molotov": kind = "molotov"; break;
            case "weapon_incgrenade": kind = "incendiary"; break;
            case "weapon_decoy": kind = "decoy"; break;
            default: kind = "common"; break;
        }
        return "Sounds/Grenades/" + kind + "_" + action;
    }

    private void PlayWeaponPhase(string weaponId, string phase, float volume,
        bool world, Vector3 position)
    {
        if (string.IsNullOrEmpty(weaponId)) return;
        string exact = "Sounds/Weapons/" + weaponId + "_" + phase;
        string fallback = "Sounds/Weapons/common_" + phase;
        if (world) PlayWorldWithFallback(exact, fallback, position, volume, 20f);
        else PlayLocalWithFallback(exact, fallback, volume);
    }

    private void LoadReloadTimelines()
    {
        ReloadEventManifest manifest = GetReloadManifest();
        if (manifest == null)
        {
            Debug.LogError("CS2 Viewer: reload event manifest is missing or invalid.");
            return;
        }
        foreach (ReloadWeapon weapon in manifest.weapons)
        {
            if (weapon == null || string.IsNullOrEmpty(weapon.weaponId) ||
                weapon.actions == null) continue;
            Dictionary<string, ReloadEvent[]> actions;
            if (!reloadTimelines.TryGetValue(weapon.weaponId, out actions))
            {
                actions = new Dictionary<string, ReloadEvent[]>(StringComparer.OrdinalIgnoreCase);
                reloadTimelines.Add(weapon.weaponId, actions);
            }
            foreach (ReloadAction action in weapon.actions)
            {
                if (action == null || string.IsNullOrEmpty(action.action) ||
                    action.events == null) continue;
                actions[action.action] = action.events;
            }
        }
    }

    private static ReloadEventManifest GetReloadManifest()
    {
        if (reloadManifestLoaded) return sharedReloadManifest;
        reloadManifestLoaded = true;
        TextAsset json = Resources.Load<TextAsset>("Sounds/reload-event-manifest");
        if (json != null)
        {
            sharedReloadManifest = JsonUtility.FromJson<ReloadEventManifest>(json.text);
            if (sharedReloadManifest != null && sharedReloadManifest.weapons == null)
                sharedReloadManifest = null;
        }
        return sharedReloadManifest;
    }

    private static ReloadAction FindReloadAction(string weaponId, string action)
    {
        ReloadEventManifest manifest = GetReloadManifest();
        if (manifest == null || string.IsNullOrEmpty(weaponId)) return null;
        foreach (ReloadWeapon weapon in manifest.weapons)
        {
            if (weapon == null || weapon.actions == null ||
                !string.Equals(weapon.weaponId, weaponId, StringComparison.OrdinalIgnoreCase))
                continue;
            foreach (ReloadAction candidate in weapon.actions)
                if (candidate != null && string.Equals(candidate.action, action,
                    StringComparison.OrdinalIgnoreCase)) return candidate;
            break;
        }
        return null;
    }

    public static float ReloadSourceDuration(string weaponId, string action, float fallback)
    {
        ReloadAction reload = FindReloadAction(weaponId, action);
        return reload != null && reload.durationSeconds > 0f
            ? reload.durationSeconds : fallback;
    }

    public static float[] ReloadAmmoCueTimes(string weaponId, string action)
    {
        ReloadAction reload = FindReloadAction(weaponId, action);
        if (reload == null || reload.events == null) return null;
        var times = new List<float>();
        foreach (ReloadEvent cue in reload.events)
            if (cue != null && !string.IsNullOrEmpty(cue.path) &&
                cue.path.IndexOf("_addammo", StringComparison.OrdinalIgnoreCase) >= 0)
                times.Add(cue.time);
        return times.ToArray();
    }

    private ReloadEvent[] FindReloadEvents(string weaponId, string action)
    {
        Dictionary<string, ReloadEvent[]> actions;
        if (string.IsNullOrEmpty(weaponId) ||
            !reloadTimelines.TryGetValue(weaponId, out actions)) return null;
        ReloadEvent[] events;
        if (actions.TryGetValue(action ?? "reload", out events)) return events;
        // A weapon without a distinct empty clip uses the normal reload.
        if (string.Equals(action, "reload_empty", StringComparison.OrdinalIgnoreCase) &&
            actions.TryGetValue("reload", out events)) return events;
        return null;
    }

    public ReloadSchedule CreateReloadSchedule(string weaponId,
        string action, float duration, float clipEnd = 1f, float clipStart = 0f)
    {
        ReloadEvent[] events = FindReloadEvents(weaponId, action);
        if (events == null) return null;
        float seconds = Mathf.Max(0.1f, duration);
        float end = Mathf.Clamp(clipEnd, 0.01f, 1f);
        float start = Mathf.Clamp(clipStart, 0f, end - 0.001f);
        float span = end - start;
        var selected = new List<ScheduledReloadEvent>(events.Length);
        for (int i = 0; i < events.Length; i++)
        {
            if (events[i].time < start || events[i].time > end) continue;
            selected.Add(new ScheduledReloadEvent
            {
                Cue = events[i],
                Time = (events[i].time - start) / span +
                    Mathf.Max(0f, events[i].delaySeconds) / seconds,
                Order = i
            });
        }
        ScheduledReloadEvent[] scheduled = selected.ToArray();
        // Event delays can put a later animation event ahead of an earlier one.
        Array.Sort(scheduled, (a, b) =>
        {
            int time = a.Time.CompareTo(b.Time);
            return time != 0 ? time : a.Order.CompareTo(b.Order);
        });
        return new ReloadSchedule { Events = scheduled };
    }

    private void EmitReloadEvents(ReloadSchedule schedule,
        float progress, Vector3 position, bool world)
    {
        if (schedule == null) return;
        while (schedule.NextEvent < schedule.Events.Length &&
            progress >= schedule.Events[schedule.NextEvent].Time)
        {
            ReloadEvent cue = schedule.Events[schedule.NextEvent++].Cue;
            if (cue == null || string.IsNullOrEmpty(cue.path)) continue;
            float volume = (cue.volume > 0f ? cue.volume : 1f) +
                RandomOffset(cue.volumeRandomMin, cue.volumeRandomMax);
            float pitch = (cue.pitch > 0f ? cue.pitch : 1f) +
                RandomOffset(cue.pitchRandomMin, cue.pitchRandomMax);
            string resource = cue.variants != null && cue.variants.Length > 0
                ? cue.variants[variation.Next(cue.variants.Length)] : cue.path;
            // Source 2's EntityEyePos position_offset is retained in the
            // manifest; its spatial interpretation is not yet established.
            Play(Resources.Load<AudioClip>(resource), position, volume,
                world, world ? 20f : 0f, world ? 115 : 90, false,
                Cs2AudioChannel.Weapon, pitch);
        }
    }

    private float RandomOffset(float minimum, float maximum)
    {
        if (minimum >= maximum) return minimum;
        return Mathf.Lerp(minimum, maximum, (float)variation.NextDouble());
    }

    private static string SurfaceName(Collider surface)
    {
        if (surface != null)
        {
            Cs2BulletMaterialOverride setting =
                surface.GetComponentInParent<Cs2BulletMaterialOverride>();
            if (setting != null)
            {
                switch (setting.Material)
                {
                    case Cs2BulletMaterial.Metal: return "metal";
                    case Cs2BulletMaterial.Wood: return "wood";
                    case Cs2BulletMaterial.Water: return "water";
                }
            }
            string property = setting != null ? setting.SurfaceProperty : null;
            if (Has(property, "sand")) return "sand";
            if (Has(property, "gravel")) return "gravel";
            if (Has(property, "grass")) return "grass";
            if (Has(property, "tile") || Has(property, "pottery") ||
                Has(property, "porcelain")) return "tile";
            if (Has(property, "dirt") || Has(property, "soil") ||
                Has(property, "mud")) return "dirt";
        }
        switch (Cs2BulletMaterials.Classify(surface))
        {
            case Cs2BulletMaterial.Metal: return "metal";
            case Cs2BulletMaterial.Wood: return "wood";
            case Cs2BulletMaterial.Dirt: return "dirt";
            case Cs2BulletMaterial.Water: return "water";
            default: return "concrete";
        }
    }

    private static bool Has(string value, string token)
    {
        return !string.IsNullOrEmpty(value) &&
            value.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private Collider GroundSurface(Vector3 feet)
    {
        Vector3 origin = feet + Vector3.up * 0.3f;
        RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.down, 0.85f,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        Collider nearest = null;
        float distance = float.PositiveInfinity;
        for (int i = 0; i < hits.Length; i++)
        {
            Collider candidate = hits[i].collider;
            if (candidate == null || candidate.transform.IsChildOf(transform) ||
                hits[i].distance >= distance) continue;
            nearest = candidate;
            distance = hits[i].distance;
        }
        return nearest;
    }

    private Voice PlayLocal(string path, float volume)
    {
        return Play(Clip(path), transform.position, volume, false, 0f, 80,
            !path.StartsWith("Sounds/Rounds/", StringComparison.Ordinal),
            ChannelForPath(path));
    }

    private void PlayLocalWithFallback(string path, string fallback, float volume)
    {
        AudioClip clip = Clip(path);
        if (clip == null && path != fallback) clip = Clip(fallback);
        Play(clip, transform.position, volume, false, 0f, 90, true,
            ChannelForPath(path));
    }

    private void PlayWorldWithFallback(string path, string fallback,
        Vector3 position, float volume, float maxDistance, int priority = 115)
    {
        AudioClip clip = Clip(path);
        if (clip == null && path != fallback) clip = Clip(fallback);
        Play(clip, position, volume, true, maxDistance, priority, true,
            ChannelForPath(path));
    }

    private static Cs2AudioChannel ChannelForPath(string path)
    {
        if (path.StartsWith("Sounds/Movement/", StringComparison.Ordinal))
            return Cs2AudioChannel.Footstep;
        if (path.StartsWith("Sounds/Rounds/", StringComparison.Ordinal))
            return Cs2AudioChannel.Round;
        if (path.StartsWith("Sounds/Weapons/", StringComparison.Ordinal) ||
            path.StartsWith("Sounds/Shots/", StringComparison.Ordinal))
            return Cs2AudioChannel.Weapon;
        return Cs2AudioChannel.Effects;
    }

    private AudioClip Clip(string path)
    {
        ClipSet set;
        if (!clipSets.TryGetValue(path, out set))
        {
            List<AudioClip> found = new List<AudioClip>(12);
            AudioClip first = Resources.Load<AudioClip>(path);
            if (first != null) found.Add(first);
            for (int index = 2; index <= 12; index++)
            {
                AudioClip next = Resources.Load<AudioClip>(path + "_" + index);
                if (next != null) found.Add(next);
            }
            set = found.Count > 0 ? new ClipSet { Clips = found.ToArray() } : null;
            clipSets.Add(path, set);
        }
        return set != null ? set.Next() : null;
    }

    private Transform ListenerTransform()
    {
        if (listenerTransform != null) return listenerTransform;
        FirstPersonViewer viewer = GetComponent<FirstPersonViewer>();
        if (viewer != null && viewer.ViewCamera != null)
            listenerTransform = viewer.ViewCamera.transform;
        return listenerTransform;
    }

    private bool FootstepOccluded(Vector3 ear, Vector3 foot)
    {
        Vector3 target = foot + Vector3.up * 0.25f;
        Vector3 delta = target - ear;
        float length = delta.magnitude;
        if (length <= 0.4f) return false;

        RaycastHit[] hits = Physics.RaycastAll(ear, delta / length, length,
            Physics.DefaultRaycastLayers & ~(1 << 8),
            QueryTriggerInteraction.Ignore);
        for (int i = 0; i < hits.Length; i++)
        {
            Collider hit = hits[i].collider;
            if (hit == null || hit.transform.IsChildOf(transform) ||
                hit.GetComponentInParent<Cs2Damageable>() != null ||
                hit.GetComponentInParent<Cs2Bot>() != null ||
                hits[i].distance >= length - 0.2f)
                continue;
            return true;
        }
        return false;
    }

    private Voice AcquireVoice(int incomingPriority, Vector3 position, bool world)
    {
        Voice victim = null;
        Transform listener = world ? ListenerTransform() : null;
        float incomingDistance = listener != null
            ? Vector3.Distance(listener.position, position) : 0f;
        for (int i = 0; i < voices.Count; i++)
        {
            Voice voice = voices[i];
            if (!voice.Source.isPlaying) return voice;
            if (voice.Source.priority < incomingPriority) continue;
            // When many bots step together, keep a nearby step rather than
            // cutting it off to admit a quieter, more distant one.
            if (incomingPriority == WorldFootstepPriority &&
                voice.Source.priority == WorldFootstepPriority &&
                voice.StereoFootstep && listener != null &&
                Vector3.Distance(listener.position,
                    voice.Source.transform.position) <= incomingDistance)
                continue;
            if (victim == null || voice.Source.priority > victim.Source.priority ||
                (voice.Source.priority == victim.Source.priority &&
                 voice.Started < victim.Started)) victim = voice;
        }
        if (voices.Count >= MaxVoices) return victim;
        GameObject child = new GameObject("Gameplay audio voice");
        child.transform.SetParent(voiceRoot.transform, false);
        AudioSource source = child.AddComponent<AudioSource>();
        AudioLowPassFilter lowPass = child.AddComponent<AudioLowPassFilter>();
        lowPass.enabled = false;
        source.playOnAwake = false;
        source.loop = false;
        source.dopplerLevel = 0f;
        source.rolloffMode = AudioRolloffMode.Logarithmic;
        source.minDistance = 1f;
        Voice created = new Voice { Source = source, LowPass = lowPass };
        voices.Add(created);
        return created;
    }

    private Voice Play(AudioClip clip, Vector3 position, float volume,
        bool world, float maxDistance, int priority, bool varyPitch,
        Cs2AudioChannel channel, float pitchMultiplier = 1f)
    {
        if (clip == null || volume <= 0f || voiceRoot == null) return null;
        bool spatialFootstep = world && channel == Cs2AudioChannel.Footstep;
        Transform listener = spatialFootstep ? ListenerTransform() : null;
        float distance = listener != null
            ? Vector3.Distance(listener.position, position) : 0f;
        if (spatialFootstep && listener != null && distance >= maxDistance)
            return null;
        bool occluded = spatialFootstep && listener != null &&
            FootstepOccluded(listener.position, position);
        if (occluded) volume *= 0.55f;
        Voice voice = AcquireVoice(priority, position, world);
        if (voice == null) return null;
        voice.Source.Stop();
        voice.Source.transform.position = position;
        voice.Source.clip = clip;
        // Pan mono world footsteps from the listener's facing so the left/right
        // cue remains clear on stereo speakers. Keep distance and occlusion.
        voice.StereoFootstep = spatialFootstep && listener != null;
        voice.FootstepOccluded = occluded;
        voice.Source.spatialBlend = world && !voice.StereoFootstep ? 1f : 0f;
        voice.Source.panStereo = 0f;
        voice.Source.rolloffMode = spatialFootstep
            ? AudioRolloffMode.Linear : AudioRolloffMode.Logarithmic;
        voice.Source.minDistance = spatialFootstep ? FootstepMinDistance : 1f;
        voice.Source.maxDistance = world ? maxDistance : 1f;
        voice.LowPass.enabled = spatialFootstep;
        if (spatialFootstep)
        {
            float far = Mathf.InverseLerp(FootstepMinDistance, maxDistance, distance);
            float cutoff = Mathf.Lerp(18000f, 4000f, far);
            voice.LowPass.cutoffFrequency = occluded
                ? Mathf.Min(2500f, cutoff) : cutoff;
        }
        voice.Source.priority = priority;
        voice.BaseVolume = Mathf.Clamp01(volume);
        voice.Channel = channel;
        voice.Source.volume = voice.BaseVolume * Cs2AudioSettings.GetVolume(channel);
        if (voice.StereoFootstep) UpdateStereoFootstep(voice, listener);
        voice.Source.pitch = (varyPitch
            ? 0.96f + (float)variation.NextDouble() * 0.08f : 1f) *
            pitchMultiplier;
        voice.Started = Time.unscaledTime;
        voice.Source.Play();
        return voice;
    }

    private void RefreshVoiceVolumes()
    {
        Transform listener = ListenerTransform();
        for (int i = 0; i < voices.Count; i++)
        {
            Voice voice = voices[i];
            if (voice.Source != null)
            {
                if (voice.StereoFootstep && listener != null)
                    UpdateStereoFootstep(voice, listener);
                else
                    voice.Source.volume = voice.BaseVolume *
                        Cs2AudioSettings.GetVolume(voice.Channel);
            }
        }
    }

    private static void UpdateStereoFootstep(Voice voice, Transform listener)
    {
        Vector3 offset = voice.Source.transform.position - listener.position;
        Vector3 horizontal = new Vector3(offset.x, 0f, offset.z);
        Vector3 right = listener.right;
        right.y = 0f;
        voice.Source.panStereo = horizontal.sqrMagnitude > 0.0001f &&
            right.sqrMagnitude > 0.0001f
            ? Mathf.Clamp(Vector3.Dot(horizontal.normalized, right.normalized) *
                FootstepStereoWidth, -FootstepMaxPan, FootstepMaxPan)
            : 0f;

        float distance = offset.magnitude;
        float attenuation = 1f - Mathf.InverseLerp(
            FootstepMinDistance, voice.Source.maxDistance, distance);
        voice.Source.volume = voice.BaseVolume *
            Cs2AudioSettings.GetVolume(voice.Channel) * attenuation;

        float cutoff = Mathf.Lerp(18000f, 4000f,
            Mathf.InverseLerp(FootstepMinDistance,
                voice.Source.maxDistance, distance));
        voice.LowPass.cutoffFrequency = voice.FootstepOccluded
            ? Mathf.Min(2500f, cutoff) : cutoff;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (voiceRoot != null) Destroy(voiceRoot);
    }
}
