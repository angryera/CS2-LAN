using System;
using UnityEngine;

/// <summary>
/// Mutable health and armor for the local player and bots.
/// Armor uses the common Source fraction: penetration is the share of damage
/// that reaches health, and armor pays for half of the rest.
/// </summary>
[DisallowMultipleComponent]
public sealed class Cs2Damageable : MonoBehaviour
{
    public const int MaxHealth = 100;
    public const int MaxArmor = 100;

    public string DisplayName = "TARGET";
    public Cs2MatchTeam Team = Cs2MatchTeam.Neutral;
    public bool IsLocalPlayer;

    public int Health { get; private set; } = MaxHealth;
    public int Armor { get; private set; }
    public bool HasHelmet { get; private set; }
    public bool IsAlive => Health > 0;

    public event Action<Cs2Damageable, Cs2DamageResult> Damaged;
    public event Action<Cs2Damageable, Cs2DamageResult> Died;

    public Vector3 AimPoint
    {
        get
        {
            Collider body = GetComponentInChildren<Collider>();
            if (body != null) return body.bounds.center;
            return transform.position + Vector3.up * 1.1f;
        }
    }

    public void Configure(string displayName, Cs2MatchTeam team, bool localPlayer)
    {
        if (!string.IsNullOrEmpty(displayName)) DisplayName = displayName;
        Team = team;
        IsLocalPlayer = localPlayer;
    }

    public void ResetVitals(int health, int armor, bool helmet)
    {
        Health = Mathf.Clamp(health, 0, MaxHealth);
        SetArmor(armor, helmet);
    }

    public void SetArmor(int armor, bool helmet)
    {
        Armor = Mathf.Clamp(armor, 0, MaxArmor);
        HasHelmet = helmet && Armor > 0;
    }

    public Cs2DamageResult ApplyHit(Cs2Hit hit)
    {
        Cs2DamageResult result = new Cs2DamageResult
        {
            IncomingDamage = hit.Damage,
            WeaponId = hit.WeaponId,
            Headshot = hit.Headshot,
            WasArmored = Armor > 0 && (!hit.Headshot || HasHelmet),
            HelmetProtected = hit.Headshot && Armor > 0 && HasHelmet,
            Attacker = hit.Attacker,
            Victim = this,
            Point = hit.Point,
            Normal = hit.Normal,
            HitDirection = hit.HitDirection,
            ShotId = hit.ShotId,
            PelletIndex = hit.PelletIndex,
            ImpactIndex = hit.ImpactIndex,
            PenetratedSurface = hit.PenetratedSurface,
            ThroughSmoke = hit.ThroughSmoke,
            HealthRemaining = Health,
            ArmorRemaining = Armor
        };
        if (!IsAlive || hit.Damage <= 0) return result;
        Cs2LocalMatch match = Cs2LocalMatch.Instance;
        if (match != null && !match.CanApplyDamage(hit.Attacker, this)) return result;

        int healthDamage;
        int armorDamage;
        ResolveArmor(hit.Damage, Armor, HasHelmet, hit.Headshot, hit.ArmorPenetration,
            out healthDamage, out armorDamage);
        Armor = Mathf.Max(0, Armor - armorDamage);
        if (Armor <= 0) HasHelmet = false;
        int actualHealthDamage = Mathf.Min(Health, healthDamage);
        Health -= actualHealthDamage;
        result.HealthDamage = actualHealthDamage;
        result.ArmorDamage = armorDamage;
        result.HealthRemaining = Health;
        result.ArmorRemaining = Armor;
        result.Killed = Health <= 0;
        result.Applied = true;
        Damaged?.Invoke(this, result);
        if (result.Killed) Died?.Invoke(this, result);
        return result;
    }

    public static void ResolveArmor(int incoming, int armor, bool helmet, bool headshot,
        float penetration, out int healthDamage, out int armorDamage)
    {
        if (incoming <= 0)
        {
            healthDamage = 0;
            armorDamage = 0;
            return;
        }

        penetration = Mathf.Clamp01(penetration);
        bool armored = armor > 0 && (!headshot || helmet);
        if (!armored)
        {
            healthDamage = incoming;
            armorDamage = 0;
            return;
        }

        float newDamage = incoming * penetration;
        float armorLost = (incoming - newDamage) * 0.5f;
        if (armorLost > armor)
        {
            armorLost = armor;
            newDamage = incoming - armorLost * 2f;
        }
        if (newDamage < 1f) newDamage = 1f;
        healthDamage = Mathf.Clamp(Mathf.RoundToInt(newDamage), 1, incoming);
        armorDamage = Mathf.Clamp(Mathf.RoundToInt(armorLost), 0, Mathf.Max(0, armor));
    }
}

public struct Cs2Hit
{
    public int Damage;
    public float ArmorPenetration;
    public bool Headshot;
    public string WeaponId;
    public Cs2Damageable Attacker;
    public Vector3 Point;
    public Vector3 Normal;
    public Vector3 HitDirection;
    public int ShotId;
    public int PelletIndex;
    public int ImpactIndex;
    public bool PenetratedSurface;
    public bool ThroughSmoke;
}

public struct Cs2DamageResult
{
    public int IncomingDamage;
    public int HealthDamage;
    public int ArmorDamage;
    public int HealthRemaining;
    public int ArmorRemaining;
    public bool Headshot;
    public bool Killed;
    public bool Applied;
    public bool WasArmored;
    public bool HelmetProtected;
    public bool PenetratedSurface;
    public bool ThroughSmoke;
    public int ShotId;
    public int PelletIndex;
    public int ImpactIndex;
    public string WeaponId;
    public Cs2Damageable Attacker;
    public Cs2Damageable Victim;
    public Vector3 Point;
    public Vector3 Normal;
    public Vector3 HitDirection;
}
