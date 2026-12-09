using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>A reusable range dummy with a real damageable and timed respawn.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Cs2Damageable))]
[DefaultExecutionOrder(-100)]
public sealed class Cs2TrainingTarget : MonoBehaviour
{
    public enum Pattern { Fixed, Strafe, PopUp }

    [SerializeField] private Pattern pattern;
    [SerializeField] private float travelMeters = 3f;
    [SerializeField] private float speed = 1.5f;
    [SerializeField] private float visibleSeconds = 2.5f;
    [SerializeField] private float hiddenSeconds = 1.4f;

    private Cs2Damageable body;
    private Renderer[] renderers;
    private Collider[] colliders;
    private Vector3 home;
    private float nextChange;
    private bool visible;
    private bool waitingForRespawn;
    private Transform model;
    private Cs2WorldAnimation animation;
    private Cs2TrainingHitboxRig hitboxes;
    private AnimationClip hitClip;
    private AnimationClip deathClip;
    private float reactionStarted = float.NegativeInfinity;
    private float deathStarted = float.NegativeInfinity;
    private Vector3 previousPosition;

    public Cs2Damageable Body => body;
    public Pattern MovementPattern => pattern;
    public Collider HeadHitbox => hitboxes != null ? hitboxes.HeadCollider : null;
    public Collider BodyHitbox => hitboxes != null ? hitboxes.BodyCollider : null;
    public int HitboxCount => hitboxes != null ? hitboxes.ColliderCount : 0;
    public string CurrentAnimation => animation != null ? animation.BaseClipName : null;

    public void Configure(Pattern value, float travel, float movementSpeed,
        float showSeconds = 2.5f, float hideSeconds = 1.4f)
    {
        pattern = value;
        travelMeters = Mathf.Max(0f, travel);
        speed = Mathf.Max(0.1f, movementSpeed);
        visibleSeconds = Mathf.Max(0.2f, showSeconds);
        hiddenSeconds = Mathf.Max(0.2f, hideSeconds);
    }

    private void Awake()
    {
        body = GetComponent<Cs2Damageable>();
        body.Configure(gameObject.name, Cs2MatchTeam.CounterTerrorists, false);
        body.ResetVitals(Cs2Damageable.MaxHealth,
            Cs2Damageable.MaxArmor, true);
        model = transform.Find("Agent model");
        if (model == null) throw new InvalidOperationException(
            "Training target has no agent model: " + name);
        Dictionary<string, AnimationClip> clips = new Dictionary<string, AnimationClip>();
        foreach (AnimationClip clip in Resources.LoadAll<AnimationClip>(
            "Agents/Animated/SAS/animated"))
        {
            if (clip == null || clip.empty) continue;
            string clipName = clip.name;
            int separator = Mathf.Max(clipName.LastIndexOf('/'),
                clipName.LastIndexOf('\\'));
            if (separator >= 0) clipName = clipName.Substring(separator + 1);
            if (!clips.ContainsKey(clipName)) clips.Add(clipName, clip);
        }
        if (!clips.ContainsKey("idle_rifle") ||
            !clips.ContainsKey("walk_e_rifle") ||
            !clips.ContainsKey("walk_w_rifle"))
            throw new InvalidOperationException(
                "Training target rifle locomotion clips are missing");
        animation = new Cs2WorldAnimation(model, clips);
        animation.SetWeapon("weapon_m4a1", false, 2f);
        animation.Reset();
        animation.Evaluate(Vector3.zero, transform.eulerAngles.y, 0f,
            false, false, Cs2WorldAction.None, 0f, 0f);
        clips.TryGetValue("hit", out hitClip);
        clips.TryGetValue("death", out deathClip);
        hitboxes = new Cs2TrainingHitboxRig(transform, model);
        renderers = GetComponentsInChildren<Renderer>();
        colliders = GetComponentsInChildren<Collider>();
        gameObject.AddComponent<Cs2TrainingHealthVisual>().Initialize(body);
        home = transform.position;
        previousPosition = transform.position;
        visible = true;
        nextChange = Time.time + visibleSeconds +
            Mathf.Repeat(GetInstanceID() * 0.317f, 1.1f);
        body.Died += OnDied;
        body.Damaged += OnDamaged;
    }

    private void Update()
    {
        if (pattern == Pattern.Strafe && !waitingForRespawn)
            transform.position = home + Vector3.right *
                (Mathf.PingPong(Time.time * speed, travelMeters * 2f) - travelMeters);

        Vector3 velocity = Time.deltaTime > 0f
            ? (transform.position - previousPosition) / Time.deltaTime
            : Vector3.zero;
        previousPosition = transform.position;
        if (waitingForRespawn)
        {
            if (deathClip != null && visible)
            {
                deathClip.SampleAnimation(model.gameObject,
                    Mathf.Min(Time.time - deathStarted, deathClip.length));
                model.localPosition = Vector3.zero;
                model.localRotation = Quaternion.identity;
            }
            if (visible && Time.time - deathStarted >=
                (deathClip != null ? Mathf.Min(deathClip.length, 0.9f) : 0f))
                SetVisible(false);
        }
        else
        {
            animation.Evaluate(velocity, transform.eulerAngles.y, 0f,
                false, false, Cs2WorldAction.None, 0f, Time.deltaTime);
            if (hitClip != null && Time.time - reactionStarted < 0.2f)
            {
                hitClip.SampleAnimation(model.gameObject,
                    Mathf.Min(Time.time - reactionStarted, hitClip.length));
                model.localPosition = Vector3.zero;
                model.localRotation = Quaternion.identity;
            }
        }
        hitboxes.UpdatePose();

        if (Time.time < nextChange) return;
        if (waitingForRespawn)
        {
            body.ResetVitals(Cs2Damageable.MaxHealth,
                Cs2Damageable.MaxArmor, true);
            waitingForRespawn = false;
            animation.Reset();
            animation.Evaluate(Vector3.zero, transform.eulerAngles.y, 0f,
                false, false, Cs2WorldAction.None, 0f, 0f);
            hitboxes.UpdatePose();
            SetVisible(true);
            nextChange = Time.time + visibleSeconds;
        }
        else if (pattern == Pattern.PopUp)
        {
            SetVisible(!visible);
            nextChange = Time.time + (visible ? visibleSeconds : hiddenSeconds);
        }
    }

    private void OnDied(Cs2Damageable victim, Cs2DamageResult result)
    {
        deathStarted = Time.time;
        for (int i = 0; i < colliders.Length; i++)
            if (colliders[i] != null) colliders[i].enabled = false;
        waitingForRespawn = true;
        nextChange = Time.time + Mathf.Max(1.2f,
            deathClip != null ? deathClip.length + 0.25f : 1.2f);
    }

    private void OnDamaged(Cs2Damageable victim, Cs2DamageResult result)
    {
        if (result.Applied && victim.IsAlive) reactionStarted = Time.time;
    }

    private void SetVisible(bool show)
    {
        visible = show;
        for (int i = 0; i < renderers.Length; i++)
            if (renderers[i] != null) renderers[i].enabled = show;
        for (int i = 0; i < colliders.Length; i++)
            if (colliders[i] != null) colliders[i].enabled = show;
    }

    private void OnDestroy()
    {
        if (body != null)
        {
            body.Died -= OnDied;
            body.Damaged -= OnDamaged;
        }
    }
}
