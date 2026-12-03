using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>A host-confirmed LAN hit for the shooter's cosmetic feedback.
/// Health and armor remain owned by the host's damageable.</summary>
public struct Cs2LanHitConfirmation
{
    public uint InputSequence;
    public int PelletIndex;
    public int ImpactIndex;
    public string WeaponId;
    public Cs2Damageable Attacker;
    public Cs2Damageable Victim;
    public Vector3 Point;
    public Vector3 Normal;
    public Vector3 IncomingDirection;
    public int HealthDamage;
    public int ArmorDamage;
    public bool Headshot;
    public bool HelmetProtected;
    public bool WasArmored;
    public bool Killed;
}

/// <summary>
/// Cosmetic response to a resolved damage result. Cs2Damageable remains the
/// sole owner of health, armor and death. The offline match passes confirmed
/// impacts here; a future client may submit and reconcile predicted impacts.
/// </summary>
[DisallowMultipleComponent]
public sealed class Cs2HitFeedback : MonoBehaviour
{
    private const int HistoryCapacity = 512;

    // Valve's 2024-11-13 damage-prediction defaults. Offline play does not
    // submit predictions, but the switches are kept separate for a future
    // transport and for the public reconciliation API below.
    [Header("Damage prediction presentation")]
    [SerializeField] private bool predictBodyEffects;
    [SerializeField] private bool predictHeadEffects;
    [SerializeField] private bool predictKillRagdolls = true;
    [SerializeField] private bool debugHitFeedback;

    private enum HitKind
    {
        Body,
        ArmoredBody,
        Head,
        HelmetHead
    }

    private struct ImpactKey : IEquatable<ImpactKey>
    {
        public int Shot;
        public int Pellet;
        public int Impact;
        public int Victim;
        public bool Exit;

        public bool Equals(ImpactKey other)
        {
            return Shot == other.Shot && Pellet == other.Pellet &&
                Impact == other.Impact && Victim == other.Victim &&
                Exit == other.Exit;
        }

        public override bool Equals(object other)
        {
            return other is ImpactKey && Equals((ImpactKey)other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = Shot;
                hash = hash * 31 + Pellet;
                hash = hash * 31 + Impact;
                hash = hash * 31 + Victim;
                return hash * 31 + (Exit ? 1 : 0);
            }
        }
    }

    private struct Prediction
    {
        public HitKind Kind;
        public bool Killed;
        public bool EffectsPresented;
        public Vector3 Point;
        public Vector3 Normal;
        public Cs2HitVisuals.Ticket Visual;
        public Cs2HitAudio.Ticket Audio;
    }

    private readonly Dictionary<ImpactKey, Prediction> predicted =
        new Dictionary<ImpactKey, Prediction>(64);
    private readonly HashSet<ImpactKey> confirmed = new HashSet<ImpactKey>();
    private readonly Queue<ImpactKey> confirmedOrder = new Queue<ImpactKey>(HistoryCapacity);
    private readonly List<ImpactKey> stalePredictionKeys = new List<ImpactKey>(16);
    private Cs2HitVisuals visuals;
    private Cs2HitAudio audioPlayer;
    private Cs2LocalMatch match;
    private GameObject worldRoot;

    public bool PredictBodyEffects
    {
        get { return predictBodyEffects; }
        set { predictBodyEffects = value; }
    }
    public bool PredictHeadEffects
    {
        get { return predictHeadEffects; }
        set { predictHeadEffects = value; }
    }
    public bool PredictKillRagdolls
    {
        get { return predictKillRagdolls; }
        set { predictKillRagdolls = value; }
    }
    public int PendingPredictionCount { get { return predicted.Count; } }

    private void Awake()
    {
        match = GetComponent<Cs2LocalMatch>();
        worldRoot = new GameObject("CS2 hit feedback world");
        visuals = new Cs2HitVisuals(worldRoot.transform);
        FirstPersonViewer viewer = GetComponent<FirstPersonViewer>();
        Transform listener = viewer != null && viewer.ViewCamera != null
            ? viewer.ViewCamera.transform : transform;
        audioPlayer = new Cs2HitAudio(worldRoot.transform, listener,
            debugHitFeedback);
    }

    private void Update()
    {
        if (visuals != null) visuals.Tick();
    }

    private static HitKind Classify(Cs2DamageResult result)
    {
        if (result.Headshot)
            return result.HelmetProtected ? HitKind.HelmetHead : HitKind.Head;
        return result.WasArmored ? HitKind.ArmoredBody : HitKind.Body;
    }

    private static ImpactKey KeyFor(Cs2ShotImpactReport impact)
    {
        return new ImpactKey
        {
            Shot = impact.ShotId,
            Pellet = impact.PelletIndex,
            Impact = impact.ImpactIndex,
            Victim = impact.Victim != null ? impact.Victim.GetInstanceID() : 0,
            Exit = impact.Exit
        };
    }

    public void PresentPredicted(Cs2ShotImpactReport impact)
    {
        if (impact.Victim == null || impact.Exit || impact.ShotId == 0) return;
        Cs2DamageResult damage = impact.Damage;
        bool effectEnabled = damage.Headshot ? predictHeadEffects : predictBodyEffects;
        bool ragdollEnabled = damage.Killed && predictKillRagdolls;
        if (!effectEnabled && !ragdollEnabled) return;
        ImpactKey key = KeyFor(impact);
        if (confirmed.Contains(key) || predicted.ContainsKey(key)) return;
        HitKind kind = Classify(damage);
        Prediction prediction = new Prediction
        {
            Kind = kind,
            Killed = damage.Killed,
            EffectsPresented = effectEnabled,
            Point = impact.Point,
            Normal = impact.Normal,
            Visual = effectEnabled ? visuals.Play(impact, true) :
                default(Cs2HitVisuals.Ticket),
            Audio = effectEnabled ? audioPlayer.Play(EventName(kind, damage.Killed,
                ListenerRole(damage)), impact.Point) :
                default(Cs2HitAudio.Ticket)
        };
        predicted.Add(key, prediction);
        if (debugHitFeedback) Log(impact, kind, "predicted");
        // Predicted kill ragdolls are handled by a reversible preview in
        // Cs2HitVisuals when a suitable imported skeleton is available.
        if (ragdollEnabled && !HasPreviewForVictim(key.Victim))
            visuals.ShowPredictedRagdoll(impact, ref prediction.Visual);
        predicted[key] = prediction;
    }

    private bool HasPreviewForVictim(int victimId)
    {
        foreach (KeyValuePair<ImpactKey, Prediction> pair in predicted)
            if (pair.Key.Victim == victimId &&
                pair.Value.Visual.PredictedRagdoll != null)
                return true;
        return false;
    }

    public void PresentConfirmed(Cs2ShotImpactReport impact)
    {
        if (impact.Exit) return;
        if (impact.ShotId != 0) RejectStalePredictions(impact);
        if (impact.Victim == null || !impact.Damage.Applied) return;
        ImpactKey key = KeyFor(impact);
        if (impact.ShotId != 0 && confirmed.Contains(key))
        {
            if (debugHitFeedback) Log(impact, Classify(impact.Damage), "duplicate");
            return;
        }
        HitKind kind = Classify(impact.Damage);
        Prediction old;
        if (impact.ShotId != 0 && predicted.TryGetValue(key, out old))
        {
            predicted.Remove(key);
            if (old.Kind == kind && old.Killed == impact.Damage.Killed &&
                old.Point == impact.Point && old.Normal == impact.Normal)
            {
                visuals.Confirm(old.Visual, impact);
                // Ragdoll-only prediction has not presented the impact burst
                // or sound, so confirmation must present those once.
                if (!old.EffectsPresented)
                {
                    visuals.Play(impact, true);
                    audioPlayer.Play(EventName(kind, impact.Damage.Killed,
                        ListenerRole(impact.Damage)), impact.Point);
                }
                if (debugHitFeedback) Log(impact, kind, "confirmed without replay");
                Remember(key);
                return;
            }
            visuals.Stop(old.Visual);
            audioPlayer.Stop(old.Audio);
            if (debugHitFeedback) Log(impact, kind, "corrected prediction");
        }
        visuals.Play(impact, false);
        audioPlayer.Play(EventName(kind, impact.Damage.Killed,
            ListenerRole(impact.Damage)), impact.Point);
        if (debugHitFeedback) Log(impact, kind, "confirmed");
        if (impact.ShotId != 0) Remember(key);
    }

    /// <summary>Show a confirmed LAN hit without applying damage locally.
    /// The input sequence identifies a shot across the host/client boundary;
    /// the pellet and impact indices preserve distinct shotgun hits.</summary>
    public void PresentLanConfirmed(Cs2LanHitConfirmation confirmation)
    {
        if (confirmation.InputSequence == 0 || confirmation.Victim == null)
            return;
        int shotId = unchecked((int)confirmation.InputSequence);
        Vector3 direction = confirmation.IncomingDirection.sqrMagnitude >
            0.0001f ? confirmation.IncomingDirection.normalized :
            -confirmation.Normal.normalized;
        Cs2DamageResult damage = new Cs2DamageResult
        {
            HealthDamage = Mathf.Max(0, confirmation.HealthDamage),
            ArmorDamage = Mathf.Max(0, confirmation.ArmorDamage),
            HealthRemaining = confirmation.Victim.Health,
            ArmorRemaining = confirmation.Victim.Armor,
            Headshot = confirmation.Headshot,
            Killed = confirmation.Killed,
            Applied = true,
            WasArmored = confirmation.WasArmored,
            HelmetProtected = confirmation.HelmetProtected,
            ShotId = shotId,
            PelletIndex = confirmation.PelletIndex,
            ImpactIndex = confirmation.ImpactIndex,
            WeaponId = confirmation.WeaponId,
            Attacker = confirmation.Attacker,
            Victim = confirmation.Victim,
            Point = confirmation.Point,
            Normal = confirmation.Normal,
            HitDirection = direction
        };
        PresentConfirmed(new Cs2ShotImpactReport
        {
            ShotId = shotId,
            PelletIndex = confirmation.PelletIndex,
            ImpactIndex = confirmation.ImpactIndex,
            Collider = confirmation.Victim.GetComponentInChildren<Collider>(),
            Victim = confirmation.Victim,
            Material = Cs2BulletMaterial.Flesh,
            Point = confirmation.Point,
            Normal = confirmation.Normal,
            IncomingDirection = direction,
            HealthDamage = damage.HealthDamage,
            ArmorDamage = damage.ArmorDamage,
            Headshot = damage.Headshot,
            Damage = damage
        });
    }

    private void RejectStalePredictions(Cs2ShotImpactReport impact)
    {
        ImpactKey actual = KeyFor(impact);
        stalePredictionKeys.Clear();
        foreach (KeyValuePair<ImpactKey, Prediction> pair in predicted)
        {
            ImpactKey key = pair.Key;
            if (key.Shot == actual.Shot && key.Pellet == actual.Pellet &&
                key.Impact == actual.Impact &&
                (key.Victim != actual.Victim || !impact.Damage.Applied))
                stalePredictionKeys.Add(key);
        }
        for (int i = 0; i < stalePredictionKeys.Count; i++)
        {
            ImpactKey key = stalePredictionKeys[i];
            Prediction old = predicted[key];
            predicted.Remove(key);
            visuals.Stop(old.Visual);
            audioPlayer.Stop(old.Audio);
        }
        stalePredictionKeys.Clear();
    }

    public bool RejectPrediction(int shotId, int pelletIndex, int impactIndex,
        Cs2Damageable victim)
    {
        if (shotId == 0 || victim == null) return false;
        ImpactKey key = new ImpactKey
        {
            Shot = shotId, Pellet = pelletIndex, Impact = impactIndex,
            Victim = victim.GetInstanceID()
        };
        Prediction old;
        if (!predicted.TryGetValue(key, out old)) return false;
        predicted.Remove(key);
        visuals.Stop(old.Visual);
        audioPlayer.Stop(old.Audio);
        if (debugHitFeedback)
            Debug.Log("CS2 hit feedback: rejected shot=" + shotId +
                " pellet=" + pelletIndex + " impact=" + impactIndex, this);
        return true;
    }

    /// <summary>Call after the authoritative shot is complete to clear any
    /// predicted impacts for which no confirmation arrived, including a miss.
    /// Confirmed impacts have already been removed from the pending set.</summary>
    public void RejectUnconfirmedShot(int shotId)
    {
        if (shotId == 0) return;
        stalePredictionKeys.Clear();
        foreach (KeyValuePair<ImpactKey, Prediction> pair in predicted)
            if (pair.Key.Shot == shotId)
                stalePredictionKeys.Add(pair.Key);
        for (int i = 0; i < stalePredictionKeys.Count; i++)
        {
            ImpactKey key = stalePredictionKeys[i];
            Prediction old = predicted[key];
            predicted.Remove(key);
            visuals.Stop(old.Visual);
            audioPlayer.Stop(old.Audio);
        }
        if (debugHitFeedback && stalePredictionKeys.Count > 0)
            Debug.Log("CS2 hit feedback: rejected " +
                stalePredictionKeys.Count + " unconfirmed impacts for shot=" +
                shotId, this);
        stalePredictionKeys.Clear();
    }

    public void ResetForRound()
    {
        foreach (Prediction old in predicted.Values)
        {
            visuals.Stop(old.Visual);
            audioPlayer.Stop(old.Audio);
        }
        predicted.Clear();
        confirmed.Clear();
        confirmedOrder.Clear();
        visuals.Reset();
        audioPlayer.Reset();
    }

    private void Remember(ImpactKey key)
    {
        if (!confirmed.Add(key)) return;
        confirmedOrder.Enqueue(key);
        if (confirmedOrder.Count > HistoryCapacity)
            confirmed.Remove(confirmedOrder.Dequeue());
    }

    private int ListenerRole(Cs2DamageResult result)
    {
        Cs2Damageable local = match != null ? match.PlayerBody : null;
        if (local != null && result.Victim == local) return 1;
        if (local != null && result.Attacker == local) return 0;
        return 2;
    }

    private static readonly string[,] EventNames =
    {
        { "Player.DamageBody.AttackerFeedback", "Player.DamageBody.Victim", "Player.DamageBody.Onlooker" },
        { "Player.DeathBody.AttackerFeedback", "Player.DeathBody.Victim", "Player.DeathBody.Onlooker" },
        { "Player.DamageBodyArmor.AttackerFeedback", "Player.DamageBodyArmor.Victim", "Player.DamageBodyArmor.Onlooker" },
        { "Player.DeathBodyArmor.AttackerFeedback", "Player.DeathBodyArmor.Victim", "Player.DeathBodyArmor.Onlooker" },
        { "Player.DamageHeadShot.AttackerFeedback", "Player.DamageHeadShot.Victim", "Player.DamageHeadShot.Onlooker" },
        { "Player.DeathHeadShot.AttackerFeedback", "Player.DeathHeadShot.Victim", "Player.DeathHeadShot.Onlooker" },
        { "Player.DamageHeadShotArmor.AttackerFeedback", "Player.DamageHeadShotArmor.Victim", "Player.DamageHeadShotArmor.Onlooker" },
        { "Player.DeathHeadShotArmor.AttackerFeedback", "Player.DeathHeadShotArmor.Victim", "Player.DeathHeadShotArmor.Onlooker" }
    };

    private static string EventName(HitKind kind, bool killed, int role)
    {
        int row = (int)kind * 2 + (killed ? 1 : 0);
        return EventNames[row, role];
    }

    private void Log(Cs2ShotImpactReport impact, HitKind kind, string state)
    {
        Debug.Log("CS2 hit feedback: shot=" + impact.ShotId +
            " pellet=" + impact.PelletIndex + " impact=" + impact.ImpactIndex +
            " kind=" + kind + " lethal=" + impact.Damage.Killed +
            " wall=" + impact.PenetratedSurface +
            " smoke=" + impact.ThroughSmoke + " " + state +
            " particle=" + visuals.SourcePath(impact.Damage) +
            " event=" + EventName(kind, impact.Damage.Killed,
                ListenerRole(impact.Damage)), this);
    }

    private void OnDestroy()
    {
        if (visuals != null && audioPlayer != null) ResetForRound();
        if (visuals != null) visuals.Dispose();
        if (audioPlayer != null) audioPlayer.Dispose();
        if (worldRoot != null)
        {
            if (Application.isPlaying) Destroy(worldRoot);
            else DestroyImmediate(worldRoot);
        }
    }
}
