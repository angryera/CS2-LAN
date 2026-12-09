using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

public enum Cs2RoundPhase
{
    Buy,
    Live,
    RoundOver
}

/// <summary>The kill pip displayed on a confirmed personal HUD kill flag.</summary>
public enum Cs2KillPipType
{
    Default,
    Headshot,
    Blast,
    Burn,
    Slash,
    Shock
}

/// <summary>Discrete world-character actions sent over LAN. Values are protocol data.</summary>
public enum Cs2WorldAction : byte
{
    None = 0,
    Fire = 1,
    Reload = 2,
    Equip = 3,
    GrenadePrime = 4,
    GrenadeThrow = 5,
    KnifeAttack = 6,
    GrenadeThrowUnderhand = 7,
    KnifeHeavyAttack = 8
}

/// <summary>One accepted local hitscan shot. Effects consume resolved points only.</summary>
public struct Cs2ShotReport
{
    public int ShotId;
    public uint InputSequence;
    public int SpreadSeed;
    public int ShooterId;
    public bool Accepted;
    public float FireTime;
    public string WeaponId;
    public bool SecondaryAction;
    public Cs2Damageable Attacker;
    public Vector3 Origin;
    public Vector3 AimDirection;
    public Vector3 FirstPelletDirection;
    public Vector3 FirstPelletEnd;
    public Cs2ShotAccuracySnapshot Accuracy;
    public int PlannedPelletCount;
    public int PelletCount;
    public int HealthDamage;
    public int ArmorDamage;
}

public struct Cs2ShotImpactReport
{
    public int ShotId;
    public int PelletIndex;
    public int ImpactIndex;
    public Collider Collider;
    public Cs2Damageable Victim;
    public Cs2BulletMaterial Material;
    public Vector3 Point;
    public Vector3 Normal;
    public Vector3 IncomingDirection;
    public int HealthDamage;
    public int ArmorDamage;
    public bool Headshot;
    public bool Exit;
    public bool PenetratedSurface;
    public bool ThroughSmoke;
    public Cs2DamageResult Damage;
}

public struct Cs2LanPlayerState
{
    public int Id;
    public string Name;
    public Cs2MatchTeam Team;
    public Vector3 Position;
    public float Yaw;
    public int Health;
    public int Armor;
    public bool HasHelmet;
    public int Money;
    public int Kills;
    public int RoundKills;
    public int Deaths;
    public string WeaponId;
    public byte GrenadeBits;
    public float SpeedUnits;
    public bool Crouched;
    public bool Airborne;
    public Vector3 VelocityUnitsPerSecond;
    public float AimPitchDegrees;
    public Cs2WorldAction Action;
    public uint ActionSequence;
    public float ActionStartTime;
}

public struct Cs2LanKillEvent
{
    public string Attacker;
    public string Victim;
    public string WeaponId;
    public Cs2MatchTeam AttackerTeam;
    public Cs2MatchTeam VictimTeam;
    public bool Headshot;
    public bool PenetratedSurface;
    public bool ThroughSmoke;
}

public struct Cs2LanBuyGrant
{
    public string ItemId;
    public int Price;
    public int RemainingMoney;
}

public struct Cs2LanPickupGrant
{
    public string ItemId;
    public int ConsumedDropId;
    public string ReplacedItemId;
    public int ReplacedDropId;
    public Vector3 ReplacedDropPosition;
}

/// <summary>
/// Offline elimination rounds with autonomous teammates and opponents. All
/// combatants share the same damage, armor, weapon and round rules.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(FirstPersonViewer))]
[DefaultExecutionOrder(100)]
public sealed class Cs2LocalMatch : MonoBehaviour
{
    public const float BuySeconds = 6f;
    public const float LiveSeconds = 90f;
    public const float LanBuySeconds = 20f;
    public const float LanLiveSeconds = 115f;
    public const float PostFreezeBuySeconds = 20f;
    public const float RoundOverSeconds = 5f;
    public const int MaxMoney = 16000;
    public const int RoundWinBonus = 3250;
    public const int RoundLossBonus = 1400;
    public const float HeArmorPenetration = 0.85f;
    private const float LanAvatarMaximumBlendSeconds = 0.1f;
    private const float LanAvatarTeleportMeters = 2.5f;
    private const float LanVelocityFadeStartSeconds = 0.1f;
    private const float LanVelocityFadeEndSeconds = 0.18f;

    public static readonly int HitMask = Physics.DefaultRaycastLayers & ~(1 << 8);

    public static Cs2LocalMatch Instance { get; private set; }

    private FirstPersonViewer viewer;
    private CharacterController playerController;
    private Cs2PlayerHeadHitbox playerHitboxes;
    private FirstPersonViewmodel viewmodel;
    private Cs2Scope scope;
    private Cs2GameUi gameUi;
    private Cs2WeaponInventory inventory;
    [Header("Bots")]
    [SerializeField, Range(0, 9)] private int teammateBotCount = 0;
    [SerializeField, Range(1, 10)] private int opponentBotCount = 3;

    private sealed class BotRecord
    {
        public Cs2Bot Bot;
        public int Kills;
        public int Deaths;
        public int HeadshotKills;
        public int Damage;
    }

    private sealed class LanPlayerRecord
    {
        public int Id;
        public Cs2Bot Avatar;
        public string Name;
        public int Money = MaxMoney;
        public int Kills;
        public int RoundKills;
        public int Deaths;
        public int HeadshotKills;
        public int Damage;
        public string WeaponId;
        public string PrimaryWeapon;
        public string SecondaryWeapon;
        public string EquipmentWeapon;
        public readonly List<string> Grenades = new List<string>();
        public readonly List<string> RoundPurchases = new List<string>();
        public readonly List<string> RebuySnapshot = new List<string>();
        public readonly List<string> RebuySnapshotBeforeRound =
            new List<string>();
        public readonly List<LanPurchaseEntry> RefundablePurchases =
            new List<LanPurchaseEntry>();
        public bool HasDefuseKit;
        public int GrenadesPurchasedThisRound;
        public bool RebuyInProgress;
        public bool SavedSnapshotBeforeRound;
        public float LastShotTime = float.NegativeInfinity;
        public float LastClientShotTime = float.NegativeInfinity;
        public uint LastShotSequence;
        public float LastMoveTime;
        public Vector3 NetworkPosition;
        public Vector3 VisualFromPosition;
        public Vector3 VisualToPosition;
        public float VisualFromAimYaw;
        public float VisualToAimYaw;
        public float VisualFromAimPitch;
        public float VisualToAimPitch;
        public float VisualStartTime;
        public float VisualDuration;
        public Cs2RecoilStance Stance;
        public Vector3 VelocityUnitsPerSecond;
        public float AimYawDegrees;
        public float AimPitchDegrees;
        public Cs2WorldAction Action;
        public uint ActionSequence;
        public float ActionStartTime;
    }

    private sealed class LanPurchaseEntry
    {
        public string ItemId;
        public int Price;
        public int ArmorBefore;
        public bool HelmetBefore;
        public bool Used;
    }

    private readonly List<LanPlayerRecord> lanPlayers = new List<LanPlayerRecord>();
    private bool lanHost;
    private bool lanClient;
    private int roundNumber;

    private readonly List<BotRecord> bots = new List<BotRecord>();
    private Cs2BotNavigation navigation;
    private Cs2Damageable playerBody;
    private Cs2HitFeedback hitFeedback;
    private Cs2VictimOverlays victimOverlays;
    private Cs2LocalDeathView localDeathView;
    private sealed class LocalDamageExchange
    {
        public int Taken;
        public int TakenHits;
        public int Given;
        public int GivenHits;
    }
    private readonly Dictionary<Cs2Damageable, LocalDamageExchange> localDamage =
        new Dictionary<Cs2Damageable, LocalDamageExchange>();
    private Vector3 spawnPosition;
    private Quaternion spawnRotation;
    private int playerLayer;
    private Cs2MatchTeam playerTeam = Cs2MatchTeam.Terrorists;
    private bool spectating;
    private bool running;
    private bool trainingMode;
    private bool hasStartedRound;
    private Cs2MatchTeam previousRoundTeam;
    private bool processingShot;
    private string pendingEliminationReason;
    private float phaseTime;
    private float scoreboardDelay;
    private int kills;
    private int roundKills;
    private int deaths;
    private int headshotKills;
    private int damageDealt;
    private bool kevlarApplied;
    private bool helmetApplied;
    private readonly Cs2SprayBook sprays = new Cs2SprayBook();
    private readonly Vector3[] pelletDirections = new Vector3[16];
    private readonly Vector3[] pelletTracerEnds = new Vector3[16];
    private readonly bool[] pelletTracerValid = new bool[16];
    private readonly Vector3[] firstTracerStarts = new Vector3[Cs2BulletPenetration.MaxTraceIterations];
    private readonly Vector3[] firstTracerEnds = new Vector3[Cs2BulletPenetration.MaxTraceIterations];
    private readonly Vector3[] visualTracerEnds = new Vector3[Cs2BulletPenetration.MaxTraceIterations];
    private int firstTracerSegmentCount;
    private Collider firstTracerBlocker;
    private readonly RaycastHit[] shotHits = new RaycastHit[32];
    private readonly Collider[] muzzleOverlaps = new Collider[32];
    private static int nextShotId;
    private Cs2WorldAction localWorldAction;
    private uint localWorldActionSequence;
    private float localWorldActionStartTime;
    private float localWorldActionUntil;
    private bool localWorldWasReloading;
    private string localWorldWeaponId;
    private string localWorldSkeletalAction;
    private float localWorldSkeletalActionTime;

    [Header("Shot debugging")]
    [SerializeField] private bool debugShotRays;

    public event Action<Cs2ShotReport> ShotResolved;
    public event Action<Cs2ShotImpactReport> ShotImpactResolved;
    public event Action<Cs2KillPipType> LocalEnemyKilled;
    public event Action<Cs2LanKillEvent> LanKill;
    public event Action<Cs2MatchTeam, string> LanRoundResult;

    public Vector3 LastShotDirection { get; private set; }
    public int LastShotId { get; private set; }
    public bool DebugShotRays { get => debugShotRays; set => debugShotRays = value; }
    public float CrosshairFirePenalty => playerBody != null
        ? sprays.ReadFirePenalty(playerBody.GetInstanceID()) : 0f;

    public bool IsSpectating => spectating;

    private bool lanFriendlyFire;
    private int lanPlayerLimit = Cs2LanHostOptions.DefaultMaxPlayers;
    public bool FriendlyFireEnabled => lanHost && lanFriendlyFire;

    /// <summary>All damage is host-owned in LAN; self/environment damage remains enabled.</summary>
    public bool CanApplyDamage(Cs2Damageable attacker, Cs2Damageable victim)
    {
        if (lanClient) return false;
        return !lanHost || lanFriendlyFire || attacker == null || victim == null ||
            attacker == victim || attacker.Team == Cs2MatchTeam.Neutral ||
            attacker.Team != victim.Team;
    }

    public bool TryReadCrosshairAccuracy(string activeWeaponId,
        out Cs2ShotAccuracySnapshot snapshot)
    {
        snapshot = default(Cs2ShotAccuracySnapshot);
        Cs2RecoilWeapon recoil;
        if (playerBody == null || !Cs2WeaponRecoilTable.TryGet(activeWeaponId, out recoil))
            return false;
        if (scope == null) scope = GetComponent<Cs2Scope>();
        recoil.Scoped = IsRevolver(activeWeaponId) ? Input.GetMouseButton(1) :
            scope != null && scope.IsZoomed &&
            string.Equals(scope.WeaponId, activeWeaponId, StringComparison.OrdinalIgnoreCase);
        snapshot = sprays.ReadLiveSnapshot(playerBody.GetInstanceID(), recoil,
            StanceFor(playerBody));
        return true;
    }

    public void ReadCameraPunch(out Vector2 cameraDegrees, out Vector2 viewmodelExtraDegrees)
    {
        int ownerId = playerBody != null ? playerBody.GetInstanceID() : 0;
        sprays.ReadOffsets(ownerId, out cameraDegrees, out viewmodelExtraDegrees);
    }

    public Cs2RoundPhase Phase { get; private set; }
    public bool IsRunning => running;
    public bool ShotsCount { get; private set; }
    public int CounterTerroristScore { get; private set; }
    public int TerroristScore { get; private set; }
    public string ClockText { get; private set; } = "--:--";
    public string PhaseLabel { get; private set; } = "BUY";
    public Cs2Damageable PlayerBody => playerBody;
    public int BotCount => bots.Count;
    public int TeammateBotCount => teammateBotCount;
    public int OpponentBotCount => opponentBotCount;
    public bool IsLanHost => lanHost;
    public bool IsLanClient => lanClient;
    public int RoundNumber => roundNumber;
    public int RoundKills => roundKills;
    public float PhaseSecondsRemaining => phaseTime;
    public int LanPlayerCount => lanPlayers.Count;
    public Cs2Bot GetBot(int index) => index >= 0 && index < bots.Count ? bots[index].Bot : null;

    public Cs2LanPlayerState GetLanPlayerState(int index)
    {
        if (index < 0 || index >= lanPlayers.Count) return default(Cs2LanPlayerState);
        LanPlayerRecord player = lanPlayers[index];
        byte grenadeBits = Cs2GrenadeLoadout.Pack(player.Grenades);
        if (player.Avatar != null) player.Avatar.OverheadGrenadeBits = grenadeBits;
        Cs2Damageable body = player.Avatar != null ? player.Avatar.Body : null;
        float velocityWeight = HostLanVelocityWeight(player, Time.time);
        return new Cs2LanPlayerState
        {
            Id = player.Id,
            Name = player.Name,
            Team = body != null ? body.Team : Cs2MatchTeam.Neutral,
            Position = player.NetworkPosition,
            Yaw = player.AimYawDegrees,
            Health = body != null ? body.Health : 0,
            Armor = body != null ? body.Armor : 0,
            HasHelmet = body != null && body.HasHelmet,
            Money = player.Money,
            Kills = player.Kills,
            RoundKills = player.RoundKills,
            Deaths = player.Deaths,
            WeaponId = player.WeaponId,
            GrenadeBits = grenadeBits,
            SpeedUnits = player.Stance.SpeedUnits * velocityWeight,
            Crouched = player.Stance.Crouched,
            Airborne = player.Stance.Airborne,
            VelocityUnitsPerSecond = player.VelocityUnitsPerSecond * velocityWeight,
            AimPitchDegrees = player.AimPitchDegrees,
            Action = body != null && body.IsAlive ? player.Action : Cs2WorldAction.None,
            ActionSequence = player.ActionSequence,
            ActionStartTime = player.ActionStartTime
        };
    }

    public Cs2LanPlayerState GetLanHostPlayerState()
    {
        RefreshLocalWorldAction();
        Vector3 aimForward = transform.forward;
        Vector3 aimUp;
        if (viewer != null) viewer.ReadAim(out aimForward, out aimUp);
        Vector3 flatAim = Vector3.ProjectOnPlane(aimForward, Vector3.up);
        float aimYaw = flatAim.sqrMagnitude > 0.000001f
            ? Mathf.Atan2(flatAim.x, flatAim.z) * Mathf.Rad2Deg
            : transform.eulerAngles.y;
        return new Cs2LanPlayerState
        {
            Id = 0,
            Name = "HOST",
            Team = playerTeam,
            Position = transform.position,
            Yaw = Mathf.Repeat(aimYaw, 360f),
            Health = playerBody != null ? playerBody.Health : 0,
            Armor = playerBody != null ? playerBody.Armor : 0,
            HasHelmet = playerBody != null && playerBody.HasHelmet,
            Money = inventory != null ? inventory.Money : 0,
            Kills = kills,
            RoundKills = roundKills,
            Deaths = deaths,
            WeaponId = viewmodel != null ? viewmodel.ActiveWeaponId : "weapon_glock",
            GrenadeBits = inventory != null
                ? Cs2GrenadeLoadout.Pack(inventory.Grenades,
                    inventory.FlashbangCount) : (byte)0,
            SpeedUnits = viewer != null ? viewer.HorizontalSpeedUnits : 0f,
            Crouched = viewer != null && viewer.IsDucked,
            Airborne = viewer != null && viewer.IsAirborne,
            VelocityUnitsPerSecond = viewer != null ? viewer.VelocityUnitsPerSecond : Vector3.zero,
            AimPitchDegrees = Mathf.Asin(Mathf.Clamp(-aimForward.y, -1f, 1f)) * Mathf.Rad2Deg,
            Action = playerBody != null && playerBody.IsAlive ? localWorldAction : Cs2WorldAction.None,
            ActionSequence = localWorldActionSequence,
            ActionStartTime = localWorldActionStartTime
        };
    }

    private void BeginLocalWorldAction(Cs2WorldAction action, float startTime, float duration)
    {
        localWorldActionSequence++;
        if (localWorldActionSequence == 0) localWorldActionSequence = 1;
        localWorldAction = action;
        localWorldActionStartTime = Mathf.Clamp(startTime, 0f, Time.time);
        localWorldActionUntil = Time.time + Mathf.Max(0.08f, duration);
    }

    private void ResetLocalWorldAction()
    {
        localWorldAction = Cs2WorldAction.None;
        localWorldActionSequence = 0;
        localWorldActionStartTime = 0f;
        localWorldActionUntil = 0f;
        localWorldWasReloading = false;
        localWorldWeaponId = viewmodel != null ? viewmodel.ActiveWeaponId : null;
        localWorldSkeletalAction = null;
        localWorldSkeletalActionTime = 0f;
    }

    private void RefreshLocalWorldAction()
    {
        if (viewmodel == null || playerBody == null || !playerBody.IsAlive)
        {
            if (localWorldAction != Cs2WorldAction.None)
                BeginLocalWorldAction(Cs2WorldAction.None, Time.time, 0f);
            localWorldWasReloading = false;
            return;
        }

        string weaponId = viewmodel.ActiveWeaponId;
        string skeletalAction = viewmodel.ActiveSkeletalAction;
        float actionTime = Mathf.Max(0f, viewmodel.ActiveSkeletalActionTime);
        float actionDuration = Mathf.Max(0f, viewmodel.ActiveSkeletalActionDuration);
        bool reloading = viewmodel.IsReloading;
        Cs2WorldAction observed = Cs2WorldAction.None;
        if (reloading) observed = Cs2WorldAction.Reload;
        else if (skeletalAction == "draw") observed = Cs2WorldAction.Equip;
        else if (skeletalAction == "pullpin") observed = Cs2WorldAction.GrenadePrime;
        else if (skeletalAction == "throw") observed = Cs2WorldAction.GrenadeThrow;
        else if (skeletalAction == "throw_underhand")
            observed = Cs2WorldAction.GrenadeThrowUnderhand;

        bool weaponChanged = !string.Equals(localWorldWeaponId,
            weaponId, StringComparison.Ordinal);
        if (weaponChanged)
        {
            localWorldWeaponId = weaponId;
            if (observed == Cs2WorldAction.None &&
                !((localWorldAction == Cs2WorldAction.Fire ||
                   localWorldAction == Cs2WorldAction.KnifeAttack ||
                   localWorldAction == Cs2WorldAction.KnifeHeavyAttack) &&
                  Time.time < localWorldActionUntil))
                observed = Cs2WorldAction.Equip;
        }
        bool actionRestarted = string.Equals(localWorldSkeletalAction,
            skeletalAction, StringComparison.Ordinal) &&
            actionTime + 0.05f < localWorldSkeletalActionTime;
        if (observed != Cs2WorldAction.None &&
            (weaponChanged || actionRestarted || localWorldAction != observed ||
             (observed == Cs2WorldAction.Reload && reloading && !localWorldWasReloading)))
            BeginLocalWorldAction(observed, Time.time - actionTime,
                Mathf.Max(0.12f, actionDuration - actionTime));
        else if (observed == Cs2WorldAction.None &&
                 ((localWorldAction != Cs2WorldAction.Fire &&
                   localWorldAction != Cs2WorldAction.KnifeAttack &&
                   localWorldAction != Cs2WorldAction.KnifeHeavyAttack) ||
                  Time.time >= localWorldActionUntil))
        {
            if (localWorldAction != Cs2WorldAction.None)
                BeginLocalWorldAction(Cs2WorldAction.None, Time.time, 0f);
        }
        localWorldWasReloading = reloading;
        localWorldSkeletalAction = skeletalAction;
        localWorldSkeletalActionTime = actionTime;
    }

    public Cs2Damageable GetLanPlayerBody(int id)
    {
        LanPlayerRecord player = FindLanPlayer(id);
        return player != null && player.Avatar != null ? player.Avatar.Body : null;
    }

    private LanPlayerRecord FindLanPlayer(int id)
    {
        for (int i = 0; i < lanPlayers.Count; i++)
            if (lanPlayers[i].Id == id) return lanPlayers[i];
        return null;
    }

    public void ConfigureBots(int teammates, int opponents)
    {
        if (lanHost || lanClient) return;
        int allies = Mathf.Clamp(teammates, 0, 9);
        int enemies = Mathf.Clamp(opponents, 1, 10);
        if (teammateBotCount == allies && opponentBotCount == enemies) return;
        teammateBotCount = allies;
        opponentBotCount = enemies;
        if (navigation != null && navigation.IsReady) BeginRound(true);
    }

    public void BeginLanHost()
    {
        BeginLanHost(new Cs2LanHostOptions());
    }

    public void BeginLanHost(Cs2LanHostOptions options)
    {
        Cs2GrenadeProjectile.ClearAll();
        Cs2DroppedEquipment.ClearAll();
        Cs2LanHostOptions rules = (options ?? new Cs2LanHostOptions()).ValidatedCopy();
        lanFriendlyFire = rules.FriendlyFire;
        lanPlayerLimit = rules.PlayerLimit;
        lanClient = false;
        lanHost = true;
        if (playerHitboxes != null) playerHitboxes.SetLanActive(!spectating);
        hasStartedRound = false;
        if (localDeathView != null) localDeathView.ResetForRound();
        CounterTerroristScore = 0;
        TerroristScore = 0;
        roundNumber = 0;
        kills = 0;
        roundKills = 0;
        deaths = 0;
        headshotKills = 0;
        damageDealt = 0;
        sprays.Clear();
        localDamage.Clear();
        if (inventory != null)
        {
            inventory.ResetBuyHistory();
            inventory.BeginRound(false, playerTeam == Cs2MatchTeam.CounterTerrorists);
            inventory.SetMoney(MaxMoney);
        }
        teammateBotCount = 0;
        opponentBotCount = 0;
        ClearBots();
        if (navigation != null && navigation.IsReady) BeginRound(true);
    }

    public void BeginLanClient()
    {
        if (playerHitboxes != null) playerHitboxes.SetLanActive(false);
        Cs2GrenadeProjectile.ClearAll();
        Cs2DroppedEquipment.ClearAll();
        lanHost = false;
        lanClient = true;
        running = false;
        hasStartedRound = false;
        if (localDeathView != null) localDeathView.ResetForRound();
        if (inventory != null)
        {
            inventory.ResetBuyHistory();
            inventory.BeginRound(false, false);
        }
        ResetLocalWorldAction();
        roundNumber = -1;
        playerTeam = Cs2MatchTeam.Neutral;
        if (playerBody != null) playerBody.Configure("YOU", playerTeam, true);
        ClearBots();
        PhaseLabel = "CONNECTING TO LAN HOST";
        ClockText = "--:--";
        if (viewer != null) viewer.SetCombatLocked(true);
        RefreshShots();
    }

    public void ApplyLanClientState(int round, bool hostRunning, Cs2RoundPhase phase,
        float seconds, int ctScore, int tScore, Cs2MatchTeam team,
        Vector3 position, int health, int armor, bool helmet, int money)
    {
        if (!lanClient || !Finite(position) || !Finite(seconds)) return;
        bool newRound = round != roundNumber;
        bool wasAlive = playerBody != null && playerBody.IsAlive;
        bool survived = roundNumber >= 0 && playerBody != null &&
            playerBody.IsAlive && playerTeam == team;
        bool teamChanged = playerTeam != team;
        roundNumber = round;
        Phase = phase;
        phaseTime = Mathf.Max(0f, seconds);
        CounterTerroristScore = Mathf.Max(0, ctScore);
        TerroristScore = Mathf.Max(0, tScore);
        playerTeam = team;
        spectating = team == Cs2MatchTeam.Neutral;
        running = hostRunning && round >= 0;
        PhaseLabel = !running ? "WAITING FOR PLAYERS"
            : phase == Cs2RoundPhase.Buy ? "BUY"
            : phase == Cs2RoundPhase.Live ? "LIVE" : "ROUND OVER";
        ClockText = running ? FormatClock(phaseTime) : "--:--";
        if (teamChanged && !newRound && localDeathView != null)
            localDeathView.ResetForRound();
        if (newRound)
        {
            Cs2GrenadeProjectile.ClearAll();
            Cs2DroppedEquipment.ClearAll();
            if (localDeathView != null) localDeathView.ResetForRound();
            if (victimOverlays != null) victimOverlays.ResetForRound();
            if (hitFeedback != null) hitFeedback.ResetForRound();
            if (inventory != null) inventory.BeginRound(survived,
                team == Cs2MatchTeam.CounterTerrorists);
            ResetLocalWorldAction();
            if (viewer != null && team != Cs2MatchTeam.Neutral)
                viewer.Teleport(position, transform.rotation);
        }
        else if (viewer != null && team != Cs2MatchTeam.Neutral &&
            (position - transform.position).sqrMagnitude > 2.5f * 2.5f)
            viewer.Teleport(position, transform.rotation);
        if (playerBody != null)
        {
            playerBody.Configure("YOU", team, true);
            playerBody.ResetVitals(health, armor, helmet);
        }
        if (viewer != null) viewer.SetCombatLocked(!running || health <= 0 ||
            team == Cs2MatchTeam.Neutral);
        if (playerController != null)
            playerController.enabled = health > 0 && team != Cs2MatchTeam.Neutral;
        if (!newRound && wasAlive && health <= 0 && playerBody != null)
        {
            if (inventory != null) inventory.DropAllOnDeath();
            if (localDeathView != null) localDeathView.Present(new Cs2DamageResult
            {
                Victim = playerBody,
                Killed = true,
                Point = transform.position + Vector3.up * 1.1f,
                HitDirection = -transform.forward,
                WeaponId = "unknown"
            });
        }
        if (gameUi != null)
        {
            if (teamChanged) gameUi.SetTeam(team == Cs2MatchTeam.CounterTerrorists);
            PushBuyTime(RemainingBuySeconds);
            if (inventory != null && inventory.Money != money) gameUi.SetMoney(money);
        }
        if (team == Cs2MatchTeam.Neutral && localDeathView != null &&
            (newRound || teamChanged || !localDeathView.IsActive))
            localDeathView.BeginLanSpectating();
        RefreshShots();
    }

    public void LeaveLanMode()
    {
        if (!lanHost && !lanClient) return;
        if (playerHitboxes != null) playerHitboxes.SetLanActive(false);
        Cs2GrenadeProjectile.ClearAll();
        Cs2DroppedEquipment.ClearAll();
        bool wasClient = lanClient;
        lanHost = false;
        lanClient = false;
        if (localDeathView != null) localDeathView.ResetForRound();
        ClearLanPlayers();
        hasStartedRound = false;
        if (inventory != null) inventory.SetMoney(MaxMoney);
        teammateBotCount = 0;
        opponentBotCount = 3;
        running = false;
        if (wasClient && (navigation == null || !navigation.IsReady))
            StartCoroutine(BeginWhenReady());
        else if (navigation != null && navigation.IsReady)
            BeginRound(true);
    }

    public bool AddLanPlayer(int id)
    {
        if (!lanHost || id <= 0 || FindLanPlayer(id) != null ||
            lanPlayers.Count >= lanPlayerLimit - 1)
            return false;
        int t = playerTeam == Cs2MatchTeam.Terrorists ? 1 : 0;
        int ct = playerTeam == Cs2MatchTeam.CounterTerrorists ? 1 : 0;
        for (int i = 0; i < lanPlayers.Count; i++)
        {
            Cs2MatchTeam side = lanPlayers[i].Avatar.Body.Team;
            if (side == Cs2MatchTeam.Terrorists) t++;
            else if (side == Cs2MatchTeam.CounterTerrorists) ct++;
        }
        Cs2MatchTeam team = ct <= t && ct < 5
            ? Cs2MatchTeam.CounterTerrorists : Cs2MatchTeam.Terrorists;
        if (team == Cs2MatchTeam.Terrorists && t >= 5) team = Cs2MatchTeam.Neutral;
        string name = "PLAYER " + id;
        string pistol = team == Cs2MatchTeam.CounterTerrorists
            ? "weapon_usp_silencer" : "weapon_glock";
        Cs2Bot avatar = Cs2Bot.Create(name, team, pistol, null);
        avatar.SetCombatActive(false);
        avatar.SuppressDeathWeaponDrop = true;
        LanPlayerRecord player = new LanPlayerRecord
        {
            Id = id, Name = name, Avatar = avatar, WeaponId = pistol,
            SecondaryWeapon = pistol,
            NetworkPosition = avatar.transform.position,
            VisualFromPosition = avatar.transform.position,
            VisualToPosition = avatar.transform.position,
            VisualFromAimYaw = avatar.transform.eulerAngles.y,
            VisualToAimYaw = avatar.transform.eulerAngles.y
        };
        lanPlayers.Add(player);
        avatar.Body.Damaged += OnBodyDamaged;
        avatar.Body.Died += OnLanPlayerDied;
        if (navigation != null && navigation.IsReady) BeginRound(true);
        return true;
    }

    public void RemoveLanPlayer(int id)
    {
        LanPlayerRecord player = FindLanPlayer(id);
        if (player == null) return;
        if (player.Avatar != null)
        {
            player.Avatar.Body.Damaged -= OnBodyDamaged;
            player.Avatar.Body.Died -= OnLanPlayerDied;
            player.Avatar.gameObject.SetActive(false);
            Destroy(player.Avatar.gameObject);
        }
        lanPlayers.Remove(player);
        if (running && Phase != Cs2RoundPhase.RoundOver)
            ResolveElimination("Player disconnected");
        PublishScoreboard();
    }

    public bool SetLanPlayerTeam(int id, Cs2MatchTeam team)
    {
        LanPlayerRecord player = FindLanPlayer(id);
        if (!lanHost || player == null) return false;
        int count = playerTeam == team && !spectating ? 1 : 0;
        for (int i = 0; i < lanPlayers.Count; i++)
            if (lanPlayers[i] != player && lanPlayers[i].Avatar.Body.Team == team) count++;
        if (team != Cs2MatchTeam.Neutral && count >= 5) return false;
        if (player.Avatar.Body.Team == team) return true;
        player.Avatar.Body.Configure(player.Name, team, false);
        player.PrimaryWeapon = null;
        player.EquipmentWeapon = null;
        player.Grenades.Clear();
        player.RoundPurchases.Clear();
        player.RebuySnapshot.Clear();
        player.RebuySnapshotBeforeRound.Clear();
        player.SavedSnapshotBeforeRound = false;
        player.RefundablePurchases.Clear();
        player.GrenadesPurchasedThisRound = 0;
        player.HasDefuseKit = false;
        player.SecondaryWeapon = team == Cs2MatchTeam.CounterTerrorists
            ? "weapon_usp_silencer" : "weapon_glock";
        player.WeaponId = player.SecondaryWeapon;
        player.Avatar.Body.SetArmor(0, false);
        if (team == Cs2MatchTeam.Neutral) player.Avatar.gameObject.SetActive(false);
        if (navigation != null && navigation.IsReady) BeginRound(true);
        return true;
    }

    public void MoveLanPlayer(int id, Vector3 position, float yaw, string weaponId,
        bool crouched = false, bool airborne = false, float speedUnits = 0f,
        Vector3 velocityUnitsPerSecond = default(Vector3), float aimPitchDegrees = 0f,
        Cs2WorldAction action = Cs2WorldAction.None, uint actionSequence = 0,
        float actionAgeSeconds = 0f)
    {
        LanPlayerRecord player = FindLanPlayer(id);
        if (!lanHost || player == null || player.Avatar == null ||
            !player.Avatar.Body.IsAlive || !Finite(position) || !Finite(yaw) ||
            !Finite(velocityUnitsPerSecond) || !Finite(aimPitchDegrees) ||
            !Finite(actionAgeSeconds)) return;
        float elapsed = Mathf.Max(0f, Time.time - player.LastMoveTime);
        float maximumMove = Mathf.Max(0.8f, elapsed * 9f);
        if ((position - player.NetworkPosition).sqrMagnitude <=
            maximumMove * maximumMove)
        {
            if (OwnsLanWeapon(player, weaponId))
            {
                player.WeaponId = weaponId;
                player.Avatar.SetPresentedWeapon(weaponId);
            }
            Vector3 visiblePosition = HostAvatarPositionAt(player, Time.time);
            float visibleAimYaw = HostAvatarAimYawAt(player, Time.time);
            float visibleAimPitch = HostAvatarAimPitchAt(player, Time.time);
            player.NetworkPosition = position;
            // Gameplay colliders follow the latest approved move. Only the
            // animated child model lags slightly to hide packet cadence.
            player.Avatar.transform.position = position;
            if ((position - visiblePosition).sqrMagnitude >
                LanAvatarTeleportMeters * LanAvatarTeleportMeters)
            {
                player.VisualFromPosition = position;
                player.VisualToPosition = position;
                player.VisualDuration = 0f;
            }
            else
            {
                player.VisualFromPosition = visiblePosition;
                player.VisualToPosition = position;
                player.VisualDuration = Mathf.Clamp(elapsed, 0.04f,
                    LanAvatarMaximumBlendSeconds);
            }
            // The host sees movement packets at 18 Hz. Interpolate the aim
            // along the same short visual timeline as position so the torso
            // and body turn do not jump at every packet boundary.
            player.VisualFromAimYaw = visibleAimYaw;
            player.VisualToAimYaw = yaw;
            player.VisualFromAimPitch = visibleAimPitch;
            player.VisualToAimPitch = Mathf.Clamp(aimPitchDegrees, -89f, 89f);
            player.VisualStartTime = Time.time;
            player.Avatar.SetLanHostVisualPosition(player.VisualFromPosition);
            player.LastMoveTime = Time.time;
            player.AimYawDegrees = yaw;
            player.AimPitchDegrees = Mathf.Clamp(aimPitchDegrees, -89f, 89f);
            player.VelocityUnitsPerSecond = Vector3.ClampMagnitude(
                velocityUnitsPerSecond, 500f);
            player.Stance = new Cs2RecoilStance
            {
                Crouched = crouched,
                Airborne = airborne,
                SpeedUnits = Mathf.Clamp(speedUnits, 0f, 500f)
            };
            player.Avatar.PresentLanPose(player.VelocityUnitsPerSecond,
                visibleAimYaw, visibleAimPitch, crouched, airborne,
                Time.time);
            if (actionSequence > player.ActionSequence)
            {
                player.ActionSequence = actionSequence;
                player.Action = action;
                player.ActionStartTime = Mathf.Max(0f, Time.time -
                    Mathf.Clamp(actionAgeSeconds, 0f, 60f));
                player.Avatar.PresentLanAction(action, actionSequence,
                    Mathf.Max(0f, Time.time - player.ActionStartTime));
            }
            else if (actionSequence == player.ActionSequence &&
                     action == player.Action)
                player.Avatar.PresentLanAction(action, actionSequence,
                    Mathf.Max(0f, Time.time - player.ActionStartTime));
        }
    }

    private static Vector3 HostAvatarPositionAt(LanPlayerRecord player,
        float now)
    {
        if (player.VisualDuration <= 0f) return player.VisualToPosition;
        return Vector3.Lerp(player.VisualFromPosition, player.VisualToPosition,
            Mathf.Clamp01((now - player.VisualStartTime) /
                player.VisualDuration));
    }

    private static float HostAvatarAimYawAt(LanPlayerRecord player, float now)
    {
        if (player.VisualDuration <= 0f) return player.VisualToAimYaw;
        return Mathf.LerpAngle(player.VisualFromAimYaw, player.VisualToAimYaw,
            Mathf.Clamp01((now - player.VisualStartTime) /
                player.VisualDuration));
    }

    private static float HostAvatarAimPitchAt(LanPlayerRecord player, float now)
    {
        if (player.VisualDuration <= 0f) return player.VisualToAimPitch;
        return Mathf.Lerp(player.VisualFromAimPitch, player.VisualToAimPitch,
            Mathf.Clamp01((now - player.VisualStartTime) /
                player.VisualDuration));
    }

    private static float HostLanVelocityWeight(LanPlayerRecord player, float now)
    {
        float age = Mathf.Max(0f, now - player.LastMoveTime);
        return 1f - Mathf.SmoothStep(0f, 1f,
            Mathf.InverseLerp(LanVelocityFadeStartSeconds,
                LanVelocityFadeEndSeconds, age));
    }

    private void AdvanceHostLanAvatars(float now)
    {
        foreach (LanPlayerRecord player in lanPlayers)
            if (player.Avatar != null && player.Avatar.Body != null &&
                player.Avatar.Body.IsAlive)
            {
                player.Avatar.transform.position = player.NetworkPosition;
                player.Avatar.SetLanHostVisualPosition(
                    HostAvatarPositionAt(player, now));
                player.Avatar.PresentLanPose(player.VelocityUnitsPerSecond *
                    HostLanVelocityWeight(player, now),
                    HostAvatarAimYawAt(player, now),
                    HostAvatarAimPitchAt(player, now),
                    player.Stance.Crouched, player.Stance.Airborne, now);
            }
    }

    public bool FireLanShot(int id, uint sequence, Vector3 origin,
        Vector3 forward, Vector3 up, string weaponId, bool secondary,
        uint actionSequence = 0, float clientFireTime = -1f)
    {
        LanPlayerRecord player = FindLanPlayer(id);
        if (!lanHost || player == null || player.Avatar == null ||
            !player.Avatar.Body.IsAlive || !ShotsCount ||
            !Finite(origin) || !Finite(forward) || !Finite(up) ||
            forward.sqrMagnitude < 0.9f || forward.sqrMagnitude > 1.1f ||
            !OwnsLanWeapon(player, weaponId) ||
            sequence <= player.LastShotSequence) return false;
        Cs2WeaponCatalog.WeaponInfo weapon;
        if (!Cs2WeaponCatalog.TryGet(weaponId, out weapon) ||
            (weapon.Slot != FirstPersonViewmodel.WeaponSlot.Primary &&
             weapon.Slot != FirstPersonViewmodel.WeaponSlot.Secondary &&
             weapon.Slot != FirstPersonViewmodel.WeaponSlot.Equipment &&
             weapon.Slot != FirstPersonViewmodel.WeaponSlot.Melee)) return false;
        float fireInterval = weapon.FireInterval;
        if (secondary && IsRevolver(weaponId))
        {
            Cs2RecoilWeapon revolver;
            if (Cs2WeaponRecoilTable.TryGet(weaponId, out revolver))
                fireInterval = revolver.Cycle(1);
        }
        if (clientFireTime < 0f) clientFireTime = Time.time;
        float acceptedShotTime;
        if (!TryAdvanceLanShotClock(Time.time, clientFireTime,
            player.LastShotTime, player.LastClientShotTime,
            fireInterval * 0.85f, out acceptedShotTime)) return false;
        Vector3 eye = player.NetworkPosition + Vector3.up * 1.58f;
        if ((origin - eye).sqrMagnitude > 1.2f * 1.2f) return false;
        player.LastShotTime = acceptedShotTime;
        player.LastClientShotTime = clientFireTime;
        player.LastShotSequence = sequence;
        MarkLanPurchaseUsed(player, weaponId);
        player.WeaponId = weaponId;
        player.Avatar.SetPresentedWeapon(weaponId);
        Vector3 shotDirection = forward.normalized;
        player.AimYawDegrees = Mathf.Atan2(shotDirection.x,
            shotDirection.z) * Mathf.Rad2Deg;
        player.AimPitchDegrees = -Mathf.Asin(Mathf.Clamp(
            shotDirection.y, -1f, 1f)) * Mathf.Rad2Deg;
        // An accepted shot uses the authoritative aim immediately. Keep the
        // host's visual timeline at that direction for subsequent frames.
        player.VisualFromAimYaw = player.AimYawDegrees;
        player.VisualToAimYaw = player.AimYawDegrees;
        player.VisualFromAimPitch = player.AimPitchDegrees;
        player.VisualToAimPitch = player.AimPitchDegrees;
        player.Avatar.PresentLanPose(player.VelocityUnitsPerSecond *
            HostLanVelocityWeight(player, Time.time),
            player.AimYawDegrees, player.AimPitchDegrees,
            player.Stance.Crouched, player.Stance.Airborne, Time.time);
        Cs2WorldAction shotAction = weapon.Slot ==
            FirstPersonViewmodel.WeaponSlot.Melee
                ? secondary ? Cs2WorldAction.KnifeHeavyAttack :
                    Cs2WorldAction.KnifeAttack
                : Cs2WorldAction.Fire;
        // The host sees its authoritative shot immediately; remote clients
        // reconstruct the same gesture from the ordered snapshot action.
        if (shotAction == Cs2WorldAction.Fire)
            player.Avatar.PresentLanShot();
        else player.Avatar.PresentLanMeleeAttack(shotAction);
        if (actionSequence > player.ActionSequence ||
            (actionSequence == player.ActionSequence &&
             player.Action == shotAction))
        {
            bool newAction = actionSequence > player.ActionSequence;
            player.Action = shotAction;
            player.ActionSequence = actionSequence;
            if (newAction || player.ActionStartTime <= 0f)
                player.ActionStartTime = Time.time;
            player.Avatar.PresentLanAction(player.Action, actionSequence,
                Mathf.Max(0f, Time.time - player.ActionStartTime));
        }
        player.Avatar.RefreshWorldPoseForImmediateEffect();
        FireHitscanAt(origin, forward, up, weaponId, secondary,
            player.Avatar.Body, acceptedShotTime, sequence);
        if (weapon.Slot == FirstPersonViewmodel.WeaponSlot.Equipment)
        {
            player.EquipmentWeapon = null;
            player.WeaponId = !string.IsNullOrEmpty(player.PrimaryWeapon)
                ? player.PrimaryWeapon : player.SecondaryWeapon;
            player.Avatar.SetPresentedWeapon(player.WeaponId);
        }
        return true;
    }

    private static bool TryAdvanceLanShotClock(float hostTime,
        float clientTime, float lastHostShotTime, float lastClientShotTime,
        float minimumInterval, out float acceptedTime)
    {
        const float maximumQueueSeconds = 0.25f;
        acceptedTime = hostTime;
        if (!Finite(hostTime) || !Finite(clientTime) || clientTime < 0f ||
            clientTime > 1000000f || minimumInterval <= 0f)
            return false;
        if (!float.IsNegativeInfinity(lastClientShotTime) &&
            clientTime - lastClientShotTime < minimumInterval)
            return false;
        // TCP may deliver several correctly spaced automatic shots in one
        // host frame. Preserve at most 250 ms of cadence debt; packets forged
        // ahead of that bound cannot gain an unbounded rate advantage.
        float previous = float.IsNegativeInfinity(lastHostShotTime)
            ? hostTime - maximumQueueSeconds - minimumInterval
            : lastHostShotTime;
        acceptedTime = Mathf.Max(previous + minimumInterval,
            hostTime - maximumQueueSeconds);
        return acceptedTime <= hostTime + 0.001f;
    }

    public bool TryLanPurchase(int id, string itemId, out int price)
    {
        price = 0;
        LanPlayerRecord player = FindLanPlayer(id);
        if (!lanHost || player == null || player.Avatar == null ||
            !player.Avatar.Body.IsAlive || !CanLanPlayerBuy(player) ||
            !Cs2BuyPlan.IsTeamItem(itemId,
                player.Avatar.Body.Team == Cs2MatchTeam.CounterTerrorists) ||
            player.Avatar.Body.Team == Cs2MatchTeam.Neutral ||
            !Cs2BuyMenu.TryGetItemPrice(itemId, out price) || price > player.Money)
            return false;
        LanPurchaseEntry purchase = new LanPurchaseEntry
        {
            ItemId = itemId,
            Price = price,
            ArmorBefore = player.Avatar.Body.Armor,
            HelmetBefore = player.Avatar.Body.HasHelmet
        };
        Cs2WeaponCatalog.WeaponInfo weapon;
        if (Cs2WeaponCatalog.TryGet(itemId, out weapon))
        {
            if (LanRoundPurchaseCount(player, itemId) >=
                Cs2BuyPlan.MaxWeaponPurchasesPerTypePerRound)
                return false;
            if (weapon.Slot == FirstPersonViewmodel.WeaponSlot.Grenade)
            {
                if (player.GrenadesPurchasedThisRound >=
                    Cs2BuyPlan.MaxGrenadePurchasesPerRound ||
                    player.Grenades.Count >= 4 ||
                    (itemId == "weapon_flashbang"
                        ? player.Grenades.FindAll(g => g == itemId).Count >= 2
                        : player.Grenades.Contains(itemId))) return false;
                player.Grenades.Add(itemId);
                player.GrenadesPurchasedThisRound++;
            }
            else
            {
                if (weapon.Slot != FirstPersonViewmodel.WeaponSlot.Primary &&
                    weapon.Slot != FirstPersonViewmodel.WeaponSlot.Secondary &&
                    weapon.Slot != FirstPersonViewmodel.WeaponSlot.Equipment)
                    return false;
                if (itemId == player.PrimaryWeapon ||
                    itemId == player.SecondaryWeapon ||
                    itemId == player.EquipmentWeapon)
                    return false;
                if (weapon.Slot == FirstPersonViewmodel.WeaponSlot.Primary)
                    player.PrimaryWeapon = itemId;
                else if (weapon.Slot == FirstPersonViewmodel.WeaponSlot.Secondary)
                    player.SecondaryWeapon = itemId;
                else player.EquipmentWeapon = itemId;
            }
            player.WeaponId = itemId;
            player.Avatar.SetPresentedWeapon(itemId);
        }
        else if (itemId == "item_kevlar" || itemId == "item_assaultsuit")
        {
            if (player.Avatar.Body.Armor >= Cs2Damageable.MaxArmor &&
                (itemId == "item_kevlar" || player.Avatar.Body.HasHelmet))
                return false;
            player.Avatar.Body.SetArmor(Cs2Damageable.MaxArmor,
                itemId == "item_assaultsuit" || player.Avatar.Body.HasHelmet);
        }
        else if (itemId == "item_defuser")
        {
            if (player.HasDefuseKit) return false;
            player.HasDefuseKit = true;
        }
        else return false;
        player.Money -= price;
        player.RoundPurchases.Add(itemId);
        player.RefundablePurchases.Add(purchase);
        if (!player.RebuyInProgress) CaptureLanRebuySnapshot(player);
        PublishScoreboard();
        return true;
    }

    private static void CaptureLanRebuySnapshot(LanPlayerRecord player)
    {
        if (!player.SavedSnapshotBeforeRound)
        {
            player.RebuySnapshotBeforeRound.Clear();
            player.RebuySnapshotBeforeRound.AddRange(player.RebuySnapshot);
            player.SavedSnapshotBeforeRound = true;
        }
        player.RebuySnapshot.Clear();
        Cs2Damageable body = player.Avatar.Body;
        if (body.Armor > 0) player.RebuySnapshot.Add(body.HasHelmet
            ? "item_assaultsuit" : "item_kevlar");
        if (!string.IsNullOrEmpty(player.PrimaryWeapon))
            player.RebuySnapshot.Add(player.PrimaryWeapon);
        if (!string.IsNullOrEmpty(player.SecondaryWeapon))
            player.RebuySnapshot.Add(player.SecondaryWeapon);
        if (!string.IsNullOrEmpty(player.EquipmentWeapon))
            player.RebuySnapshot.Add(player.EquipmentWeapon);
        player.RebuySnapshot.AddRange(player.Grenades);
        if (player.HasDefuseKit) player.RebuySnapshot.Add("item_defuser");
    }

    private static void ReconcileLanRebuySnapshotAfterRefund(
        LanPlayerRecord player)
    {
        if (player.RoundPurchases.Count > 0)
        {
            CaptureLanRebuySnapshot(player);
            return;
        }
        if (!player.SavedSnapshotBeforeRound) return;
        player.RebuySnapshot.Clear();
        player.RebuySnapshot.AddRange(player.RebuySnapshotBeforeRound);
    }

    private static int LanRoundPurchaseCount(LanPlayerRecord player,
        string itemId)
    {
        int count = 0;
        for (int i = 0; i < player.RoundPurchases.Count; i++)
            if (player.RoundPurchases[i] == itemId) count++;
        return count;
    }

    private static void MarkLanPurchaseUsed(LanPlayerRecord player,
        string itemId)
    {
        for (int i = player.RefundablePurchases.Count - 1; i >= 0; i--)
        {
            LanPurchaseEntry entry = player.RefundablePurchases[i];
            if (entry.ItemId != itemId || entry.Used) continue;
            entry.Used = true;
            return;
        }
    }

    public void TryLanRefundAll(int id, List<Cs2LanBuyGrant> refunds)
    {
        if (refunds == null) return;
        refunds.Clear();
        LanPlayerRecord player = FindLanPlayer(id);
        if (!lanHost || player == null || player.Avatar == null ||
            !player.Avatar.Body.IsAlive || !CanLanPlayerBuy(player))
            return;
        for (int i = player.RefundablePurchases.Count - 1; i >= 0; i--)
        {
            LanPurchaseEntry entry = player.RefundablePurchases[i];
            if (entry.Used || !RefundLanCarriedItem(player, entry)) continue;
            player.RefundablePurchases.RemoveAt(i);
            int purchaseIndex = player.RoundPurchases.LastIndexOf(entry.ItemId);
            if (purchaseIndex >= 0) player.RoundPurchases.RemoveAt(purchaseIndex);
            player.Money = Mathf.Min(MaxMoney, player.Money + entry.Price);
            refunds.Add(new Cs2LanBuyGrant
            {
                ItemId = entry.ItemId,
                Price = entry.Price,
                RemainingMoney = player.Money
            });
        }
        if (refunds.Count > 0)
        {
            ReconcileLanRebuySnapshotAfterRefund(player);
            PublishScoreboard();
        }
    }

    public bool TryLanRefundItem(int id, string itemId,
        out Cs2LanBuyGrant refund)
    {
        refund = default(Cs2LanBuyGrant);
        LanPlayerRecord player = FindLanPlayer(id);
        if (!lanHost || player == null || player.Avatar == null ||
            !player.Avatar.Body.IsAlive || !CanLanPlayerBuy(player) ||
            string.IsNullOrEmpty(itemId)) return false;
        for (int i = player.RefundablePurchases.Count - 1; i >= 0; i--)
        {
            LanPurchaseEntry entry = player.RefundablePurchases[i];
            if (entry.ItemId != itemId || entry.Used ||
                !RefundLanCarriedItem(player, entry)) continue;
            player.RefundablePurchases.RemoveAt(i);
            int purchaseIndex = player.RoundPurchases.LastIndexOf(itemId);
            if (purchaseIndex >= 0)
                player.RoundPurchases.RemoveAt(purchaseIndex);
            player.Money = Mathf.Min(MaxMoney, player.Money + entry.Price);
            refund = new Cs2LanBuyGrant
            {
                ItemId = itemId,
                Price = entry.Price,
                RemainingMoney = player.Money
            };
            ReconcileLanRebuySnapshotAfterRefund(player);
            PublishScoreboard();
            return true;
        }
        return false;
    }

    private static bool RefundLanCarriedItem(LanPlayerRecord player,
        LanPurchaseEntry entry)
    {
        string id = entry.ItemId;
        if (id == "item_kevlar" || id == "item_assaultsuit")
        {
            if (player.Avatar.Body.Armor != Cs2Damageable.MaxArmor ||
                !IsLatestLanArmorPurchase(player, entry))
                return false;
            player.Avatar.Body.SetArmor(entry.ArmorBefore,
                entry.HelmetBefore);
            return true;
        }
        if (id == "item_defuser")
        {
            if (!player.HasDefuseKit) return false;
            player.HasDefuseKit = false;
            return true;
        }
        Cs2WeaponCatalog.WeaponInfo weapon;
        if (!Cs2WeaponCatalog.TryGet(id, out weapon)) return false;
        switch (weapon.Slot)
        {
            case FirstPersonViewmodel.WeaponSlot.Primary:
                if (player.PrimaryWeapon != id) return false;
                player.PrimaryWeapon = null;
                break;
            case FirstPersonViewmodel.WeaponSlot.Secondary:
                if (player.SecondaryWeapon != id) return false;
                player.SecondaryWeapon = player.Avatar.Body.Team ==
                    Cs2MatchTeam.CounterTerrorists
                    ? "weapon_usp_silencer" : "weapon_glock";
                break;
            case FirstPersonViewmodel.WeaponSlot.Grenade:
                if (!player.Grenades.Remove(id)) return false;
                player.GrenadesPurchasedThisRound = Mathf.Max(0,
                    player.GrenadesPurchasedThisRound - 1);
                break;
            case FirstPersonViewmodel.WeaponSlot.Equipment:
                if (player.EquipmentWeapon != id) return false;
                player.EquipmentWeapon = null;
                break;
            default: return false;
        }
        if (player.WeaponId == id && !OwnsLanWeapon(player, id))
        {
            player.WeaponId = !string.IsNullOrEmpty(player.PrimaryWeapon)
                ? player.PrimaryWeapon : player.SecondaryWeapon;
            player.Avatar.SetPresentedWeapon(player.WeaponId);
        }
        return true;
    }

    private static bool IsLatestLanArmorPurchase(LanPlayerRecord player,
        LanPurchaseEntry entry)
    {
        for (int i = player.RefundablePurchases.Count - 1; i >= 0; i--)
        {
            LanPurchaseEntry candidate = player.RefundablePurchases[i];
            if (candidate.ItemId == "item_kevlar" ||
                candidate.ItemId == "item_assaultsuit")
                return ReferenceEquals(candidate, entry);
        }
        return false;
    }

    public bool TryLanBuyForTeammate(int id, string itemId, out int price,
        out int remainingMoney, out Vector3 dropPosition,
        out int dropId)
    {
        price = remainingMoney = 0;
        dropPosition = Vector3.zero;
        dropId = 0;
        LanPlayerRecord player = FindLanPlayer(id);
        Cs2WeaponCatalog.WeaponInfo weapon;
        if (!lanHost || player == null || player.Avatar == null ||
            !player.Avatar.Body.IsAlive || !CanLanPlayerBuy(player) ||
            player.Avatar.Body.Team == Cs2MatchTeam.Neutral ||
            !Cs2BuyPlan.IsTeamItem(itemId,
                player.Avatar.Body.Team == Cs2MatchTeam.CounterTerrorists) ||
            !Cs2BuyMenu.TryGetItemPrice(itemId, out price) ||
            price > player.Money ||
            !Cs2WeaponCatalog.TryGet(itemId, out weapon) ||
            LanRoundPurchaseCount(player, itemId) >=
                Cs2BuyPlan.MaxWeaponPurchasesPerTypePerRound ||
            weapon.Slot == FirstPersonViewmodel.WeaponSlot.Melee ||
            weapon.Slot == FirstPersonViewmodel.WeaponSlot.Grenade &&
            player.GrenadesPurchasedThisRound >=
                Cs2BuyPlan.MaxGrenadePurchasesPerRound)
            return false;
        player.Money -= price;
        remainingMoney = player.Money;
        player.RoundPurchases.Add(itemId);
        if (weapon.Slot == FirstPersonViewmodel.WeaponSlot.Grenade)
            player.GrenadesPurchasedThisRound++;
        CaptureLanRebuySnapshot(player);
        dropPosition = player.NetworkPosition +
            player.Avatar.transform.forward * 1.1f;
        dropId = Cs2DroppedEquipment.SpawnMany(dropPosition,
            new[] { itemId }, requireUse: true, donorPeerId: id);
        PublishScoreboard();
        return true;
    }

    public bool TryLanPickupWorldItem(int id, int dropId,
        out Cs2LanPickupGrant result)
    {
        result = default(Cs2LanPickupGrant);
        LanPlayerRecord player = FindLanPlayer(id);
        Cs2DroppedEquipment drop = Cs2DroppedEquipment.FindById(dropId);
        if (!lanHost || player == null || player.Avatar == null ||
            !player.Avatar.Body.IsAlive ||
            player.Avatar.Body.Team == Cs2MatchTeam.Neutral ||
            drop == null || !drop.isActiveAndEnabled ||
            Time.time - drop.SpawnTime < 0.5f)
            return false;
        Vector3 delta = drop.transform.position - player.NetworkPosition;
        if (Mathf.Abs(delta.y) > 1.8f) return false;
        delta.y = 0f;
        if (delta.sqrMagnitude > 1.7f * 1.7f) return false;
        string itemId = drop.ItemId;
        Cs2WeaponCatalog.WeaponInfo weapon;
        if (!Cs2WeaponCatalog.TryGet(itemId, out weapon) ||
            weapon.Slot == FirstPersonViewmodel.WeaponSlot.Melee)
            return false;
        string replaced = null;
        switch (weapon.Slot)
        {
            case FirstPersonViewmodel.WeaponSlot.Primary:
                replaced = player.PrimaryWeapon;
                player.PrimaryWeapon = itemId;
                break;
            case FirstPersonViewmodel.WeaponSlot.Secondary:
                replaced = player.SecondaryWeapon;
                player.SecondaryWeapon = itemId;
                break;
            case FirstPersonViewmodel.WeaponSlot.Grenade:
                if (player.Grenades.Count >= 4 ||
                    itemId == "weapon_flashbang" &&
                    Cs2BuyPlan.CountItems(player.Grenades, itemId) >= 2 ||
                    itemId != "weapon_flashbang" &&
                    player.Grenades.Contains(itemId)) return false;
                player.Grenades.Add(itemId);
                break;
            case FirstPersonViewmodel.WeaponSlot.Equipment:
                replaced = player.EquipmentWeapon;
                player.EquipmentWeapon = itemId;
                break;
            default: return false;
        }
        if (weapon.Slot != FirstPersonViewmodel.WeaponSlot.Grenade)
        {
            if (replaced == itemId) replaced = null;
            player.WeaponId = itemId;
            player.Avatar.SetPresentedWeapon(itemId);
            if (!string.IsNullOrEmpty(replaced))
                MarkLanPurchaseUsed(player, replaced);
        }
        drop.Consume(false);
        result = new Cs2LanPickupGrant
        {
            ItemId = itemId,
            ConsumedDropId = dropId,
            ReplacedItemId = replaced
        };
        if (!string.IsNullOrEmpty(replaced))
        {
            result.ReplacedDropPosition = player.NetworkPosition +
                player.Avatar.transform.forward * 0.75f;
            result.ReplacedDropId = Cs2DroppedEquipment.SpawnMany(
                result.ReplacedDropPosition, new[] { replaced });
        }
        return true;
    }

    /// <summary>Validate a client's held-item drop against host ownership and
    /// create its world item before changing the authoritative loadout.</summary>
    public bool TryLanDropWeapon(int id, string itemId,
        out Vector3 dropPosition, out int dropId)
    {
        dropPosition = Vector3.zero;
        dropId = 0;
        LanPlayerRecord player = FindLanPlayer(id);
        Cs2WeaponCatalog.WeaponInfo weapon;
        if (!lanHost || player == null || player.Avatar == null ||
            !player.Avatar.Body.IsAlive ||
            player.Avatar.Body.Team == Cs2MatchTeam.Neutral ||
            !Cs2WeaponCatalog.TryGet(itemId, out weapon) ||
            weapon.Slot == FirstPersonViewmodel.WeaponSlot.Melee ||
            !OwnsLanWeapon(player, itemId)) return false;

        dropPosition = player.NetworkPosition +
            player.Avatar.transform.forward * 0.75f;
        dropId = Cs2DroppedEquipment.SpawnMany(dropPosition,
            new[] { itemId }, requireUse: true, donorPeerId: id);
        if (Cs2DroppedEquipment.FindById(dropId) == null) return false;

        switch (weapon.Slot)
        {
            case FirstPersonViewmodel.WeaponSlot.Primary:
                player.PrimaryWeapon = null;
                break;
            case FirstPersonViewmodel.WeaponSlot.Secondary:
                player.SecondaryWeapon = null;
                break;
            case FirstPersonViewmodel.WeaponSlot.Grenade:
                player.Grenades.Remove(itemId);
                break;
            case FirstPersonViewmodel.WeaponSlot.Equipment:
                player.EquipmentWeapon = null;
                break;
        }
        MarkLanPurchaseUsed(player, itemId);
        if (player.WeaponId == itemId && !OwnsLanWeapon(player, itemId))
        {
            player.WeaponId = !string.IsNullOrEmpty(player.PrimaryWeapon)
                ? player.PrimaryWeapon : !string.IsNullOrEmpty(player.SecondaryWeapon)
                    ? player.SecondaryWeapon : player.Grenades.Count > 0
                        ? player.Grenades[0] : "weapon_knife";
            player.Avatar.SetPresentedWeapon(player.WeaponId);
        }
        PublishScoreboard();
        return true;
    }

    /// <summary>Resolve one client autobuy/rebuy command against host money and
    /// loadout, returning only the grants the host actually accepted.</summary>
    public void TryLanBuyAction(int id, Cs2BuyAction action,
        List<Cs2LanBuyGrant> accepted)
    {
        if (accepted == null) return;
        accepted.Clear();
        if (action == Cs2BuyAction.RefundAll)
        {
            TryLanRefundAll(id, accepted);
            return;
        }
        LanPlayerRecord player = FindLanPlayer(id);
        if (!lanHost || player == null || player.Avatar == null ||
            !player.Avatar.Body.IsAlive || !CanLanPlayerBuy(player) ||
            player.Avatar.Body.Team == Cs2MatchTeam.Neutral)
            return;
        IReadOnlyList<string> plan = action == Cs2BuyAction.Autobuy
            ? (IReadOnlyList<string>)Cs2BuyPlan.AutobuyItems
            : action == Cs2BuyAction.Rebuy
                ? Cs2BuyPlan.BuildRebuy(player.RebuySnapshot)
                : null;
        if (plan == null) return;
        int targetFlashes = action == Cs2BuyAction.Rebuy
            ? Cs2BuyPlan.CountItems(player.RebuySnapshot,
                "weapon_flashbang") : 0;
        player.RebuyInProgress = action == Cs2BuyAction.Rebuy;
        try
        {
            for (int i = 0; i < plan.Count; i++)
            {
                string itemId = plan[i];
                if (Cs2BuyPlan.IsPrimary(itemId) &&
                    !string.IsNullOrEmpty(player.PrimaryWeapon) ||
                    Cs2BuyPlan.IsSecondary(itemId) &&
                    !string.IsNullOrEmpty(player.SecondaryWeapon) &&
                    player.SecondaryWeapon != "weapon_glock" &&
                    player.SecondaryWeapon != "weapon_usp_silencer")
                    continue;
                if (itemId == "weapon_flashbang" &&
                    Cs2BuyPlan.CountItems(player.Grenades,
                        "weapon_flashbang") >= targetFlashes) continue;
                int price;
                if (!TryLanPurchase(id, itemId, out price)) continue;
                accepted.Add(new Cs2LanBuyGrant
                {
                    ItemId = itemId,
                    Price = price,
                    RemainingMoney = player.Money
                });
            }
        }
        finally { player.RebuyInProgress = false; }
    }

    private static bool OwnsLanWeapon(LanPlayerRecord player, string weaponId)
    {
        return !string.IsNullOrEmpty(weaponId) &&
            (weaponId == "weapon_knife" || weaponId == player.PrimaryWeapon ||
             weaponId == player.SecondaryWeapon ||
             weaponId == player.EquipmentWeapon ||
             player.Grenades.Contains(weaponId));
    }

    /// <summary>Accept a client's grenade only while it is alive and owns one.
    /// The host alone creates the projectile that can affect the match.</summary>
    public bool TryLanGrenadeThrow(int id, string weaponId, Vector3 spawn,
        Vector3 velocity, uint throwActionSequence = 0)
    {
        LanPlayerRecord player = FindLanPlayer(id);
        Cs2WeaponCatalog.WeaponInfo weapon;
        if (!lanHost || player == null || player.Avatar == null ||
            !player.Avatar.Body.IsAlive || !ShotsCount ||
            !Cs2WeaponCatalog.TryGet(weaponId, out weapon) ||
            weapon.Slot != FirstPersonViewmodel.WeaponSlot.Grenade ||
            !player.Grenades.Contains(weaponId) ||
            !Finite(spawn) || !Finite(velocity) ||
            velocity.sqrMagnitude < 20f * 20f ||
            velocity.sqrMagnitude > 2200f * 2200f ||
            (spawn - (player.NetworkPosition + Vector3.up * 1.58f))
                .sqrMagnitude > 2.25f)
            return false;

        player.Grenades.Remove(weaponId);
        MarkLanPurchaseUsed(player, weaponId);
        // A delayed projectile request can arrive after a newer equip. Do
        // not put the already thrown grenade back in that player's hand.
        if (throwActionSequence >= player.ActionSequence)
        {
            player.WeaponId = weaponId;
            player.Avatar.SetPresentedWeapon(weaponId);
            if (throwActionSequence > player.ActionSequence)
            {
                player.ActionSequence = throwActionSequence;
                player.Action = Cs2WorldAction.GrenadeThrow;
                player.ActionStartTime = Time.time;
            }
            player.Avatar.PresentLanGrenadeRelease(weaponId,
                throwActionSequence);
        }
        Cs2GrenadeProjectile.Spawn(weaponId, spawn, velocity,
            player.Avatar.transform);
        return true;
    }

    private static bool Finite(Vector3 value)
    {
        return Finite(value.x) && Finite(value.y) && Finite(value.z);
    }

    private static bool Finite(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }

    private void ClearLanPlayers()
    {
        for (int i = 0; i < lanPlayers.Count; i++)
        {
            Cs2Bot avatar = lanPlayers[i].Avatar;
            if (avatar == null) continue;
            avatar.Body.Damaged -= OnBodyDamaged;
            avatar.Body.Died -= OnLanPlayerDied;
            avatar.gameObject.SetActive(false);
            Destroy(avatar.gameObject);
        }
        lanPlayers.Clear();
    }

    private void Awake()
    {
        Instance = this;
        trainingMode = GetComponent<Cs2TrainingMode>() != null;
        viewer = GetComponent<FirstPersonViewer>();
        playerController = GetComponent<CharacterController>();
        playerLayer = gameObject.layer;
        playerBody = GetComponent<Cs2Damageable>();
        if (playerBody == null) playerBody = gameObject.AddComponent<Cs2Damageable>();
        playerHitboxes = GetComponent<Cs2PlayerHeadHitbox>();
        if (playerHitboxes == null)
            playerHitboxes = gameObject.AddComponent<Cs2PlayerHeadHitbox>();
        playerBody.Configure("YOU", playerTeam, true);
        playerBody.ResetVitals(Cs2Damageable.MaxHealth, 0, false);
        playerBody.Damaged += OnBodyDamaged;
        playerBody.Died += OnBodyDied;
        hitFeedback = GetComponent<Cs2HitFeedback>();
        if (hitFeedback == null) hitFeedback = gameObject.AddComponent<Cs2HitFeedback>();
        victimOverlays = GetComponent<Cs2VictimOverlays>();
        if (victimOverlays == null)
            victimOverlays = gameObject.AddComponent<Cs2VictimOverlays>();
        localDeathView = GetComponent<Cs2LocalDeathView>();
        if (localDeathView == null)
            localDeathView = gameObject.AddComponent<Cs2LocalDeathView>();
        if (GetComponent<Cs2PlayerOverhead>() == null)
            gameObject.AddComponent<Cs2PlayerOverhead>();
    }

    private void OnEnable()
    {
        Instance = this;
    }

    private void Start()
    {
        gameUi = GetComponent<Cs2GameUi>();
        inventory = GetComponent<Cs2WeaponInventory>();
        viewmodel = GetComponent<FirstPersonViewmodel>();
        if (viewmodel != null) viewmodel.ShotFired += OnShotFired;
        localWorldWeaponId = viewmodel != null ? viewmodel.ActiveWeaponId : null;
        if (inventory != null) inventory.InventoryChanged += SyncArmorFromPurchase;
        if (gameUi != null)
        {
            gameUi.TeamSelected += OnTeamSelected;
            gameUi.SpectateRequested += OnSpectate;
        }
        spawnPosition = transform.position;
        spawnRotation = transform.rotation;
        StartCoroutine(BeginWhenReady());
    }

    private IEnumerator BeginWhenReady()
    {
        if (lanClient) yield break;
        yield return null;
        if (trainingMode)
        {
            BeginTraining();
            yield break;
        }
        Physics.SyncTransforms();
        PhaseLabel = "BUILDING BOT NAV";
        navigation = Cs2BotNavigation.Create();
        while (!lanClient && navigation != null && !navigation.IsReady && !navigation.HasFailed)
            yield return null;
        if (lanClient) yield break;
        if (navigation == null || navigation.HasFailed)
        {
            PhaseLabel = "BOT NAV FAILED";
            Debug.LogError("CS2 local bots: navigation could not be built for " +
                SceneManager.GetActiveScene().name + ". " +
                (navigation != null ? navigation.FailureReason : "Navigation component missing."));
            yield break;
        }
        BeginRound(true);
        if (!running) yield break;
        Debug.Log("CS2 local bots: " + bots.Count +
            " autonomous bots ready. Eliminate the opposing team to win the round.");
    }

    private void Update()
    {
        if (lanHost) AdvanceHostLanAvatars(Time.time);
        if (playerBody != null)
        {
            if (scope == null) scope = GetComponent<Cs2Scope>();
            string scopedWeapon = scope != null && scope.IsZoomed ? scope.WeaponId : null;
            sprays.Advance(playerBody.GetInstanceID(), Time.time, StanceFor(playerBody), scopedWeapon);
        }
        RefreshShots();
        if (trainingMode)
        {
            PhaseLabel = "TRAINING";
            ClockText = "--:--";
            return;
        }
        if (lanClient)
        {
            if (running) phaseTime = Mathf.Max(0f, phaseTime - Time.deltaTime);
            ClockText = running ? FormatClock(phaseTime) : "--:--";
            PushBuyTime(running ? RemainingBuySeconds : 0f);
            return;
        }
        bool menusOpen = gameUi != null && gameUi.IsGameplayInputBlocked;
        bool offlinePaused = menusOpen && (gameUi.BuyMenu == null ||
            !gameUi.BuyMenu.IsOpen);
        if (!running || (offlinePaused && !lanHost)) return;

        phaseTime -= Time.deltaTime;
        if (Phase == Cs2RoundPhase.Buy)
        {
            if (phaseTime <= 0f)
            {
                Phase = Cs2RoundPhase.Live;
                phaseTime = lanHost ? LanLiveSeconds : LiveSeconds;
                PhaseLabel = "LIVE";
                PushBuyTime(RemainingBuySeconds);
                SetBotCombatActive(true);
                Cs2GameplayAudio.Instance?.PlayLiveStart();
            }
            else
            {
                PhaseLabel = "BUY";
                PushBuyTime(RemainingBuySeconds);
            }
        }
        else if (Phase == Cs2RoundPhase.Live)
        {
            PhaseLabel = "LIVE";
            PushBuyTime(RemainingBuySeconds);
            if (phaseTime <= 0f) EndRound(TimeWinner(), "Time expired");
        }
        else if (phaseTime <= 0f)
        {
            BeginRound(true);
            return;
        }
        else
        {
            PhaseLabel = "ROUND OVER";
            PushBuyTime(0f);
        }

        ClockText = FormatClock(phaseTime);
        scoreboardDelay += Time.deltaTime;
        if (scoreboardDelay >= 0.5f)
        {
            scoreboardDelay = 0f;
            PublishScoreboard();
        }
    }

    public bool FireHitscan(Vector3 origin, Vector3 forward, Vector3 up,
        string weaponId, bool secondary, Cs2Damageable attacker)
    {
        return FireHitscanAt(origin, forward, up, weaponId, secondary, attacker,
            Time.time);
    }

    private bool FireHitscanAt(Vector3 origin, Vector3 forward, Vector3 up,
        string weaponId, bool secondary, Cs2Damageable attacker, float fireTime,
        uint inputSequence = 0)
    {
        if (!ShotsCount || attacker == null || !attacker.IsAlive ||
            forward.sqrMagnitude < 0.0001f) return false;
        if (attacker == playerBody && spectating) return false;
        Cs2WeaponCatalog.WeaponInfo weapon;
        if (!Cs2WeaponCatalog.TryGet(weaponId, out weapon) ||
            (weapon.Slot != FirstPersonViewmodel.WeaponSlot.Primary &&
             weapon.Slot != FirstPersonViewmodel.WeaponSlot.Secondary &&
             weapon.Slot != FirstPersonViewmodel.WeaponSlot.Melee)) return false;

        forward.Normalize();
        Cs2WeaponDamage.Profile profile = Cs2WeaponDamage.Get(weaponId, secondary);
        if (profile.RangeMeters <= 0f) return false;
        // LAN avatar hitboxes follow the newest approved root position while
        // their rendered models blend. Refresh physics before tracing a shot.
        Physics.SyncTransforms();
        Transform muzzle;
        Vector3 visualMuzzle;
        Vector3 physicalMuzzle;
        GetShotMuzzles(origin, forward, up, attacker,
            out muzzle, out visualMuzzle, out physicalMuzzle);
        // A melee trace starts at the attacker's eye and has no barrel. An
        // animated knife attachment can otherwise put the cover-check origin
        // behind nearby geometry and cancel an unobstructed close hit.
        if (weapon.Slot == FirstPersonViewmodel.WeaponSlot.Melee)
            physicalMuzzle = origin;

        int shotId = unchecked(++nextShotId);
        if (shotId == 0) shotId = unchecked(++nextShotId);
        LastShotId = shotId;
        Cs2ShotReport report = new Cs2ShotReport
        {
            ShotId = shotId,
            InputSequence = inputSequence,
            ShooterId = attacker.GetInstanceID(),
            Accepted = true,
            FireTime = fireTime,
            WeaponId = weaponId,
            SecondaryAction = secondary,
            Attacker = attacker,
            Origin = origin,
            AimDirection = forward
        };

        int pellets;
        int spreadSeed = 0;
        Cs2ShotAccuracySnapshot accuracy = default(Cs2ShotAccuracySnapshot);
        Cs2RecoilWeapon recoil;
        if (Cs2WeaponRecoilTable.TryGet(weaponId, out recoil))
        {
            if (scope == null) scope = GetComponent<Cs2Scope>();
            // The R8 uses its second recoil mode for quick-fire; scoped guns
            // continue to use that mode only while their scope is active.
            recoil.Scoped = IsRevolver(weaponId) ? secondary :
                attacker == playerBody && scope != null && scope.IsZoomed &&
                string.Equals(scope.WeaponId, weaponId, StringComparison.OrdinalIgnoreCase);
            pellets = sprays.Fill(attacker.GetInstanceID(), recoil, fireTime,
                StanceFor(attacker), forward, up, pelletDirections,
                out spreadSeed, out accuracy);
        }
        else
        {
            pellets = Mathf.Min(pelletDirections.Length, Mathf.Max(1, profile.Pellets));
            for (int i = 0; i < pellets; i++)
                pelletDirections[i] = Cs2WeaponDamage.PelletDirection(forward, up, profile, i);
        }
        if (pellets <= 0) return false;

        LastShotDirection = pelletDirections[0].normalized;
        report.FirstPelletDirection = LastShotDirection;
        report.FirstPelletEnd = origin + LastShotDirection * profile.RangeMeters;
        report.SpreadSeed = spreadSeed;
        report.Accuracy = accuracy;
        report.PlannedPelletCount = pellets;
        firstTracerSegmentCount = 0;
        firstTracerBlocker = null;
        Array.Clear(pelletTracerValid, 0, pelletTracerValid.Length);
        processingShot = true;
        pendingEliminationReason = null;
        for (int i = 0; i < pellets; i++)
        {
            PelletResult pellet = TracePellet(origin, pelletDirections[i], profile,
                weaponId, attacker, physicalMuzzle, shotId, i);
            report.HealthDamage += pellet.HealthDamage;
            report.ArmorDamage += pellet.ArmorDamage;
            report.PelletCount++;
            if (i == 0) report.FirstPelletEnd = pellet.End;
        }
        processingShot = false;
        if (pendingEliminationReason != null)
        {
            string reason = pendingEliminationReason;
            pendingEliminationReason = null;
            ResolveElimination(reason);
        }

        PlayShotVisuals(muzzle, visualMuzzle, LastShotDirection,
            firstTracerStarts, firstTracerEnds, firstTracerSegmentCount,
            weaponId, attacker);
        if (pellets > 1)
            PlayAdditionalPelletTracers(visualMuzzle, weaponId, attacker, pellets);
        ShotResolved?.Invoke(report);
        return report.HealthDamage > 0;
    }

    private void GetShotMuzzles(Vector3 origin, Vector3 forward, Vector3 up,
        Cs2Damageable attacker, out Transform muzzle, out Vector3 visual,
        out Vector3 physical)
    {
        bool firstPerson = attacker == playerBody;
        muzzle = null;
        visual = origin;
        physical = origin;
        if (firstPerson)
        {
            muzzle = viewmodel != null ? viewmodel.MuzzleTransform : null;
            Transform camera = viewer != null && viewer.ViewCamera != null
                ? viewer.ViewCamera.transform : null;
            Vector3 right = Vector3.Cross(up, forward).normalized;
            if (right.sqrMagnitude < 0.01f) right = camera != null ? camera.right : Vector3.right;
            float handSide = viewmodel != null && viewmodel.IsLeftHanded ? -1f : 1f;
            physical = origin + forward * 0.19f + right * (0.11f * handSide) - up * 0.08f;
            if (camera != null)
                visual = origin + camera.forward * 0.43f + camera.right * (0.18f * handSide)
                    - camera.up * 0.12f;
            else
                visual = origin + forward * 0.43f + right * (0.18f * handSide)
                    - up * 0.12f;
            if (muzzle != null && viewmodel != null &&
                viewmodel.ViewmodelCamera != null && viewer != null &&
                viewer.ViewCamera != null)
            {
                Camera modelCamera = viewmodel.ViewmodelCamera;
                Vector3 screen = modelCamera.WorldToViewportPoint(muzzle.position);
                if (screen.z > modelCamera.nearClipPlane &&
                    screen.z < modelCamera.farClipPlane &&
                    screen.x >= 0f && screen.x <= 1f &&
                    screen.y >= 0f && screen.y <= 1f)
                    visual = viewer.ViewCamera.ViewportToWorldPoint(
                        new Vector3(screen.x, screen.y, 0.48f));
                else
                    muzzle = null;
            }
        }
        else
        {
            Cs2Bot bot = attacker.GetComponent<Cs2Bot>();
            if (bot != null) muzzle = bot.MuzzleTransform;
            if (muzzle != null)
            {
                // Host LAN avatars blend only their rendered model between
                // approved moves. Keep effects on the visible barrel, while
                // cover checks use that same animated pose at the approved root.
                visual = muzzle.position;
                physical = bot.AuthoritativeMuzzlePosition;
            }
        }
    }

    /// <summary>Use the same visible muzzle for immediate LAN client effects
    /// as the host and offline shot presentation.</summary>
    public void GetLocalShotPresentation(Vector3 origin, Vector3 forward,
        Vector3 up, out Transform muzzle, out Vector3 visualMuzzle)
    {
        Vector3 physicalMuzzle;
        GetShotMuzzles(origin, forward, up, playerBody,
            out muzzle, out visualMuzzle, out physicalMuzzle);
    }

    private void PlayShotVisuals(Transform muzzle, Vector3 visualMuzzle,
        Vector3 direction, Vector3[] segmentStarts, Vector3[] segmentEnds,
        int segmentCount, string weaponId, Cs2Damageable attacker)
    {
        if (weaponId == "weapon_knife") return;
        bool firstPerson = attacker == playerBody;
        Cs2ShotEffects.PlayMuzzle(muzzle, visualMuzzle, direction, weaponId, firstPerson);
        Cs2ShotEffects.PlayGunshot(visualMuzzle, weaponId, firstPerson);
        Vector3 right = Vector3.Cross(Vector3.up, direction).normalized;
        if (right.sqrMagnitude < 0.01f) right = Vector3.right;
        Cs2ShotEffects.PlayCasing(visualMuzzle, direction, right, weaponId, firstPerson);
        if (segmentCount <= 0) return;

        // The eye ray and physical muzzle establish gameplay hits. The visible
        // muzzle is projected from the viewmodel, so its own route to the first
        // resolved point may cross nearby cover. Clip only the cosmetic path.
        CoverBlock visualStartCover;
        if (FindMuzzleCover(visualMuzzle, visualMuzzle, attacker,
                out visualStartCover)) return;
        for (int i = 0; i < segmentCount; i++)
            visualTracerEnds[i] = segmentEnds[i];
        Vector3 firstDelta = segmentEnds[0] - visualMuzzle;
        float firstDistance = firstDelta.magnitude;
        RaycastHit visualBlocker;
        if (firstDistance > 0.05f && FindFirstBulletHit(visualMuzzle,
                firstDelta / firstDistance, firstDistance, attacker,
                out visualBlocker, true))
        {
            visualTracerEnds[0] = visualBlocker.point;
            if (visualBlocker.collider != firstTracerBlocker)
                segmentCount = 1;
        }
        bool incoming = IsIncomingTracer(attacker, visualMuzzle, direction,
            segmentStarts, visualTracerEnds, segmentCount);
        Cs2ShotEffects.PlayTracerPath(visualMuzzle, direction,
            segmentStarts, visualTracerEnds, segmentCount, weaponId, incoming,
            firstPerson);
    }

    private void PlayAdditionalPelletTracers(Vector3 visualMuzzle,
        string weaponId, Cs2Damageable attacker, int pelletCount)
    {
        CoverBlock visualStartCover;
        if (FindMuzzleCover(visualMuzzle, visualMuzzle, attacker,
                out visualStartCover)) return;
        for (int i = 1; i < pelletCount && i < pelletTracerEnds.Length; i++)
        {
            if (!pelletTracerValid[i]) continue;
            Vector3 end = pelletTracerEnds[i];
            Vector3 delta = end - visualMuzzle;
            float distance = delta.magnitude;
            if (distance <= 0.05f) continue;
            RaycastHit visualBlocker;
            if (FindFirstBulletHit(visualMuzzle, delta / distance, distance,
                    attacker, out visualBlocker, true))
                end = visualBlocker.point;
            Cs2ShotEffects.PlayTracer(visualMuzzle, end, weaponId,
                attacker == playerBody);
        }
    }

    private bool IsIncomingTracer(Cs2Damageable attacker, Vector3 visualMuzzle,
        Vector3 direction, Vector3[] segmentStarts, Vector3[] segmentEnds,
        int segmentCount)
    {
        if (attacker == playerBody || viewer == null ||
            viewer.ViewCamera == null || direction.sqrMagnitude < 0.0001f)
            return false;

        Vector3 listener = viewer.ViewCamera.transform.position;
        Vector3 shotForward = direction.normalized;
        const float nearbyRadiusSquared = 36f;
        for (int i = 0; i < segmentCount; i++)
        {
            Vector3 start = i == 0 ? visualMuzzle : segmentStarts[i];
            Vector3 path = segmentEnds[i] - start;
            float pathLengthSquared = path.sqrMagnitude;
            if (pathLengthSquared < 0.0025f ||
                Vector3.Dot(path, shotForward) <= 0f) continue;

            Vector3 towardListener = listener - start;
            // The listener must lie ahead of the shot's start. A bullet
            // traveling away from someone standing behind the shooter is not
            // an incoming tracer, even if it passes close to that shooter.
            if (Vector3.Dot(towardListener, shotForward) <= 0f) continue;
            float t = Mathf.Clamp01(Vector3.Dot(towardListener, path) /
                pathLengthSquared);
            Vector3 closest = start + path * t;
            if ((listener - closest).sqrMagnitude <= nearbyRadiusSquared)
                return true;
        }
        return false;
    }

    private Cs2RecoilStance StanceFor(Cs2Damageable attacker)
    {
        if (attacker != playerBody)
        {
            for (int i = 0; i < lanPlayers.Count; i++)
                if (lanPlayers[i].Avatar != null && lanPlayers[i].Avatar.Body == attacker)
                    return lanPlayers[i].Stance;
            return default(Cs2RecoilStance);
        }
        if (viewer == null) return default(Cs2RecoilStance);
        return new Cs2RecoilStance
        {
            Crouched = viewer.IsDucked,
            Airborne = viewer.IsAirborne,
            SpeedUnits = viewer.HorizontalSpeedUnits
        };
    }

    public static void NotifyExplosion(Vector3 center, Transform attackerRoot,
        string weaponId, int maxDamage, float radiusMeters)
    {
        if (Instance == null) return;
        Instance.ApplyExplosion(center, attackerRoot, weaponId, maxDamage, radiusMeters);
    }

    /// <summary>Damage players standing in ignited inferno cells on the host.</summary>
    public static void NotifyFire(Vector3[] cellPositions, bool[] supported,
        float[] ignitionTimes, float age, Transform attackerRoot,
        string weaponId, int damage, float radiusMeters)
    {
        if (Instance == null) return;
        Instance.ApplyFire(cellPositions, supported, ignitionTimes, age,
            attackerRoot, weaponId, damage, radiusMeters);
    }

    private void OnShotFired(Cs2WeaponShot shot)
    {
        if (viewer == null || viewer.ViewCamera == null || playerBody == null ||
            spectating || !playerBody.IsAlive) return;
        Cs2WeaponCatalog.WeaponInfo worldWeapon;
        Cs2WorldAction worldAction =
            Cs2WeaponCatalog.TryGet(shot.WeaponId, out worldWeapon) &&
            worldWeapon.Slot == FirstPersonViewmodel.WeaponSlot.Melee
                ? shot.SecondaryAction
                    ? Cs2WorldAction.KnifeHeavyAttack :
                      Cs2WorldAction.KnifeAttack
                : Cs2WorldAction.Fire;
        BeginLocalWorldAction(worldAction, shot.FireTime,
            viewmodel != null && viewmodel.ActiveSkeletalActionDuration > 0f
                ? viewmodel.ActiveSkeletalActionDuration : 0.2f);
        Transform camera = viewer.ViewCamera.transform;
        Vector3 aimForward;
        Vector3 aimUp;
        viewer.ReadAim(out aimForward, out aimUp);
        if (lanClient)
        {
            Cs2RecoilWeapon recoil;
            if (Cs2WeaponRecoilTable.TryGet(shot.WeaponId, out recoil))
            {
                if (scope == null) scope = GetComponent<Cs2Scope>();
                recoil.Scoped = IsRevolver(shot.WeaponId) ? shot.SecondaryAction :
                    scope != null && scope.IsZoomed &&
                    string.Equals(scope.WeaponId, shot.WeaponId,
                        StringComparison.OrdinalIgnoreCase);
                sprays.Fill(playerBody.GetInstanceID(), recoil, shot.FireTime,
                    StanceFor(playerBody), aimForward, aimUp, pelletDirections);
            }
            Cs2LanSession session = Cs2LanSession.Instance;
            if (session != null) session.SendShot(shot, camera.position,
                aimForward, aimUp);
            return;
        }
        FireHitscanAt(camera.position, aimForward, aimUp,
            shot.WeaponId, shot.SecondaryAction, playerBody, shot.FireTime,
            shot.InputSequence);
    }

    private static bool IsRevolver(string weaponId)
    {
        return string.Equals(weaponId, "weapon_revolver",
            StringComparison.OrdinalIgnoreCase);
    }

    private struct PelletResult
    {
        public Vector3 End;
        public int HealthDamage;
        public int ArmorDamage;
    }

    private struct CoverBlock
    {
        public Collider Collider;
        public Vector3 Point;
        public Vector3 Normal;
    }

    private PelletResult TracePellet(Vector3 origin, Vector3 direction,
        Cs2WeaponDamage.Profile profile, string weaponId, Cs2Damageable attacker,
        Vector3 physicalMuzzle, int shotId, int pelletIndex)
    {
        PelletResult result = new PelletResult { End = origin };
        if (direction.sqrMagnitude < 0.0001f) return result;
        direction.Normalize();
        CoverBlock muzzleCover;
        if (FindMuzzleCover(origin, physicalMuzzle, attacker, out muzzleCover))
        {
            result.End = muzzleCover.Point;
            Cs2ShotEffects.PlayImpact(muzzleCover.Point, muzzleCover.Normal,
                direction, muzzleCover.Collider, false);
            EmitCoverImpact(shotId, pelletIndex, muzzleCover, direction);
            return result;
        }
        Vector3 current = origin;
        float remaining = profile.RangeMeters;
        float traveled = 0f;
        Cs2BulletPenetration.WeaponSettings settings =
            Cs2BulletPenetration.GetWeaponSettings(weaponId);
        Cs2BulletPenetration.State penetration = Cs2BulletPenetration.Start(settings);
        bool penetratedSurface = false;

        for (int iteration = 0;
             iteration < Cs2BulletPenetration.MaxTraceIterations && remaining > 0.01f;
             iteration++)
        {
            RaycastHit hit;
            if (!FindFirstBulletHit(current, direction, remaining, attacker, out hit))
            {
                result.End = current + direction * remaining;
                if (iteration == 0)
                {
                    Vector3 muzzleLine = result.End - physicalMuzzle;
                    float muzzleDistance = muzzleLine.magnitude;
                    RaycastHit muzzleHit;
                    if (muzzleDistance > 0.05f &&
                        FindFirstBulletHit(physicalMuzzle, muzzleLine / muzzleDistance,
                            muzzleDistance, attacker, out muzzleHit, true))
                    {
                        result.End = muzzleHit.point;
                        if (pelletIndex == 0) firstTracerBlocker = muzzleHit.collider;
                        RecordClearSegment(physicalMuzzle, result.End,
                            attacker, shotId, pelletIndex, false);
                        Cs2ShotEffects.PlayImpact(muzzleHit.point, muzzleHit.normal,
                            direction, muzzleHit.collider, false);
                        EmitImpact(shotId, pelletIndex, muzzleHit, direction,
                            null, 0, 0, false, false);
                        return result;
                    }
                }
                RecordClearSegment(current, result.End, attacker, shotId,
                    pelletIndex, false);
                return result;
            }

            // The gameplay ray starts at the eye. When a weapon is close to
            // cover, its physical muzzle must also have a path to that hit.
            if (iteration == 0)
            {
                RaycastHit cover;
                if (FindMuzzleObstruction(physicalMuzzle, hit, attacker, out cover))
                {
                    result.End = cover.point;
                    if (pelletIndex == 0) firstTracerBlocker = cover.collider;
                    RecordClearSegment(physicalMuzzle, cover.point, attacker,
                        shotId, pelletIndex, false);
                    Cs2ShotEffects.PlayImpact(cover.point, cover.normal, direction,
                        cover.collider, false);
                    EmitImpact(shotId, pelletIndex, cover, direction,
                        null, 0, 0, false, false);
                    return result;
                }
            }

            Collider collider = hit.collider;
            Cs2Damageable victim = collider.GetComponentInParent<Cs2Damageable>();
            bool liveVictim = victim != null && victim.IsAlive;
            result.End = hit.point;
            if (pelletIndex == 0 && iteration == 0)
                firstTracerBlocker = collider;
            RecordClearSegment(current, hit.point, attacker, shotId,
                pelletIndex, victim == playerBody);

            if (liveVictim)
            {
                bool headshot = IsHeadCollider(collider.transform, victim.transform);
                bool friendly = attacker != null && victim != attacker &&
                    victim.Team == attacker.Team && attacker.Team != Cs2MatchTeam.Neutral &&
                    (!lanHost || !lanFriendlyFire);
                Cs2BulletPenetration.ExitResult fleshExit = default(Cs2BulletPenetration.ExitResult);
                bool penetratedFlesh = false;
                float damageScaleAtEntry = penetration.DamageScale;
                if (!friendly && settings.PenetrateCharacters)
                    penetratedFlesh = Cs2BulletPenetration.TryPenetrate(hit, direction,
                        remaining - hit.distance, HitMask, settings, ref penetration,
                        out fleshExit);

                Cs2DamageResult damageResult = default(Cs2DamageResult);
                if (!friendly)
                {
                    int damage = Mathf.RoundToInt(profile.DamageAt(traveled + hit.distance) *
                        damageScaleAtEntry);
                    if (headshot)
                        damage = Mathf.RoundToInt(damage * profile.HeadshotMultiplier);
                    if (damage > 0)
                        damageResult = victim.ApplyHit(new Cs2Hit
                        {
                            Damage = damage,
                            ArmorPenetration = profile.ArmorPenetration,
                            Headshot = headshot,
                            WeaponId = weaponId,
                            Attacker = attacker,
                            Point = hit.point,
                            Normal = hit.normal,
                            HitDirection = direction,
                            ShotId = shotId,
                            PelletIndex = pelletIndex,
                            ImpactIndex = iteration,
                            PenetratedSurface = penetratedSurface,
                            ThroughSmoke = Cs2GrenadeProjectile.CrossesActiveSmoke(origin, hit.point)
                        });
                }
                result.HealthDamage += damageResult.HealthDamage;
                result.ArmorDamage += damageResult.ArmorDamage;
                if (!damageResult.Applied)
                    Cs2ShotEffects.PlayImpact(hit.point, hit.normal, direction,
                        collider, true);
                EmitImpact(shotId, pelletIndex, hit, direction, victim,
                    damageResult.HealthDamage, damageResult.ArmorDamage, headshot, false,
                    damageResult);
                if (!penetratedFlesh || friendly || Phase == Cs2RoundPhase.RoundOver)
                    return result;

                EmitExit(shotId, pelletIndex, fleshExit, direction);
                float step = hit.distance + fleshExit.ThicknessMeters +
                    Cs2BulletPenetration.ExitOffsetMeters;
                traveled += step;
                remaining -= step;
                current = fleshExit.NextOrigin;
                result.End = fleshExit.ExitPoint;
                continue;
            }

            Cs2ShotEffects.PlayImpact(hit.point, hit.normal, direction, collider, false);
            EmitImpact(shotId, pelletIndex, hit, direction,
                null, 0, 0, false, false, iteration);
            Cs2BulletPenetration.ExitResult exit;
            if (!Cs2BulletPenetration.TryPenetrate(hit, direction,
                remaining - hit.distance, HitMask, settings, ref penetration, out exit))
                return result;

            EmitExit(shotId, pelletIndex, exit, direction);
            penetratedSurface = true;
            float traversed = hit.distance + exit.ThicknessMeters +
                Cs2BulletPenetration.ExitOffsetMeters;
            traveled += traversed;
            remaining -= traversed;
            current = exit.NextOrigin;
            result.End = exit.ExitPoint;
        }
        return result;
    }

    private bool FindFirstBulletHit(Vector3 origin, Vector3 direction, float range,
        Cs2Damageable attacker, out RaycastHit nearest, bool worldOnly = false)
    {
        int count = Physics.RaycastNonAlloc(origin, direction, shotHits, range,
            HitMask, QueryTriggerInteraction.Ignore);
        RaycastHit[] hits = count == shotHits.Length
            ? Physics.RaycastAll(origin, direction, range, HitMask,
                QueryTriggerInteraction.Ignore) : shotHits;
        if (count == shotHits.Length) count = hits.Length;
        nearest = default(RaycastHit);
        float best = float.PositiveInfinity;
        for (int i = 0; i < count; i++)
        {
            Collider collider = hits[i].collider;
            if (!Cs2BulletMaterials.BlocksBullets(collider) ||
                (attacker != null && BelongsTo(collider.transform, attacker.transform)) ||
                (worldOnly && collider.GetComponentInParent<Cs2Damageable>() != null) ||
                hits[i].distance >= best) continue;
            nearest = hits[i];
            best = hits[i].distance;
        }
        return nearest.collider != null;
    }

    private bool FindMuzzleCover(Vector3 eye, Vector3 muzzle,
        Cs2Damageable attacker, out CoverBlock cover)
    {
        cover = default(CoverBlock);
        Vector3 delta = muzzle - eye;
        float distance = delta.magnitude;
        if (distance > 0.01f)
        {
            RaycastHit crossing;
            if (FindFirstBulletHit(eye, delta / distance, distance,
                attacker, out crossing, true))
            {
                cover = new CoverBlock
                {
                    Collider = crossing.collider,
                    Point = crossing.point,
                    Normal = crossing.normal
                };
                return true;
            }
        }

        // An outward Raycast may miss when its origin lies inside a collider.
        // Check the muzzle volume before allowing the eye ray to cause damage.
        int count = Physics.OverlapSphereNonAlloc(muzzle, 0.015f,
            muzzleOverlaps, HitMask, QueryTriggerInteraction.Ignore);
        Collider[] overlaps = count == muzzleOverlaps.Length
            ? Physics.OverlapSphere(muzzle, 0.015f, HitMask,
                QueryTriggerInteraction.Ignore) : muzzleOverlaps;
        if (count == muzzleOverlaps.Length) count = overlaps.Length;
        for (int i = 0; i < count; i++)
        {
            Collider collider = overlaps[i];
            if (!Cs2BulletMaterials.BlocksBullets(collider) ||
                collider.GetComponentInParent<Cs2Damageable>() != null ||
                (attacker != null && BelongsTo(collider.transform, attacker.transform)))
                continue;
            Vector3 nearest = collider.ClosestPoint(muzzle);
            Vector3 normal = muzzle - nearest;
            if (normal.sqrMagnitude < 0.000001f)
                normal = distance > 0.01f ? -delta / distance : Vector3.up;
            else normal.Normalize();
            cover = new CoverBlock
            {
                Collider = collider,
                Point = nearest,
                Normal = normal
            };
            return true;
        }
        return false;
    }

    private bool FindMuzzleObstruction(Vector3 muzzle, RaycastHit eyeHit,
        Cs2Damageable attacker, out RaycastHit obstruction)
    {
        obstruction = default(RaycastHit);
        Vector3 line = eyeHit.point - muzzle;
        float length = line.magnitude;
        if (length <= 0.05f) return false;
        RaycastHit closest;
        if (!FindFirstBulletHit(muzzle, line / length, length - 0.01f,
            attacker, out closest, true)) return false;
        if (closest.collider == eyeHit.collider) return false;
        Cs2Damageable eyeVictim = eyeHit.collider.GetComponentInParent<Cs2Damageable>();
        Cs2Damageable muzzleVictim = closest.collider.GetComponentInParent<Cs2Damageable>();
        if (eyeVictim != null && eyeVictim == muzzleVictim) return false;
        obstruction = closest;
        return true;
    }

    private void RecordClearSegment(Vector3 start, Vector3 end,
        Cs2Damageable attacker, int shotId, int pelletIndex, bool struckPlayer)
    {
        if (pelletIndex >= 0 && pelletIndex < pelletTracerEnds.Length &&
            !pelletTracerValid[pelletIndex] &&
            (end - start).sqrMagnitude > 0.0025f)
        {
            pelletTracerEnds[pelletIndex] = end;
            pelletTracerValid[pelletIndex] = true;
        }
        if (pelletIndex == 0 && firstTracerSegmentCount < firstTracerStarts.Length &&
            (end - start).sqrMagnitude > 0.0025f)
        {
            firstTracerStarts[firstTracerSegmentCount] = start;
            firstTracerEnds[firstTracerSegmentCount] = end;
            firstTracerSegmentCount++;
        }
        Cs2GrenadeProjectile.DisturbSmoke(start, end);
        if (debugShotRays) Debug.DrawLine(start, end, Color.cyan, 3f);
        if (attacker == playerBody || struckPlayer || viewer == null ||
            viewer.ViewCamera == null) return;
        Cs2ShotEffects.PlayNearMiss(start, end,
            viewer.ViewCamera.transform.position, shotId);
    }

    private void EmitImpact(int shotId, int pelletIndex, RaycastHit hit,
        Vector3 incoming,
        Cs2Damageable victim, int healthDamage, int armorDamage,
        bool headshot, bool exit, int impactIndex = 0)
    {
        EmitImpact(shotId, pelletIndex, hit, incoming, victim, healthDamage,
            armorDamage, headshot, exit, default(Cs2DamageResult), impactIndex);
    }

    private void EmitImpact(int shotId, int pelletIndex, RaycastHit hit,
        Vector3 incoming, Cs2Damageable victim, int healthDamage, int armorDamage,
        bool headshot, bool exit, Cs2DamageResult damage, int impactIndex = 0)
    {
        Cs2ShotImpactReport report = new Cs2ShotImpactReport
        {
            ShotId = shotId,
            PelletIndex = pelletIndex,
            ImpactIndex = damage.Applied ? damage.ImpactIndex : impactIndex,
            Collider = hit.collider,
            Victim = victim,
            Material = victim != null ? Cs2BulletMaterial.Flesh :
                Cs2BulletMaterials.Classify(hit.collider),
            Point = hit.point,
            Normal = hit.normal,
            IncomingDirection = incoming,
            HealthDamage = healthDamage,
            ArmorDamage = armorDamage,
            Headshot = headshot,
            Exit = exit,
            PenetratedSurface = damage.PenetratedSurface,
            ThroughSmoke = damage.ThroughSmoke,
            Damage = damage
        };
        if (hitFeedback != null)
            hitFeedback.PresentConfirmed(report);
        ShotImpactResolved?.Invoke(report);
        if (debugShotRays)
        {
            if (hit.collider != null) DrawDebugBounds(hit.collider.bounds, 3f);
            DrawDebugPoint(report.Point, exit ? Color.magenta : Color.red, 3f);
            string region = victim == null ? "surface" : headshot ? "head" : "body";
            Debug.Log("Shot " + shotId + " pellet " + pelletIndex + " " +
                "local-authoritative " + (exit ? "exit " : "entry ") +
                report.Material + " at " +
                report.Point.ToString("F2") + " damage=" + healthDamage +
                " armor=" + armorDamage + " region=" + region, this);
        }
    }

    private void EmitCoverImpact(int shotId, int pelletIndex, CoverBlock cover,
        Vector3 incoming)
    {
        Cs2ShotImpactReport report = new Cs2ShotImpactReport
        {
            ShotId = shotId,
            PelletIndex = pelletIndex,
            Collider = cover.Collider,
            Material = Cs2BulletMaterials.Classify(cover.Collider),
            Point = cover.Point,
            Normal = cover.Normal,
            IncomingDirection = incoming
        };
        if (hitFeedback != null)
            hitFeedback.PresentConfirmed(report);
        ShotImpactResolved?.Invoke(report);
        if (debugShotRays)
        {
            DrawDebugBounds(cover.Collider.bounds, 3f);
            DrawDebugPoint(report.Point, Color.red, 3f);
            Debug.Log("Shot " + shotId + " pellet " + pelletIndex +
                " local-authoritative muzzle cover " + report.Material +
                " at " + report.Point.ToString("F2"), this);
        }
    }

    private void EmitExit(int shotId, int pelletIndex,
        Cs2BulletPenetration.ExitResult exit, Vector3 direction)
    {
        // A character exit is not a second damage event. Do not replay its
        // hit sound while the official entry feedback is already audible.
        if (exit.Material != Cs2BulletMaterial.Flesh)
            Cs2ShotEffects.PlayImpact(exit.ExitPoint, exit.ExitNormal, direction,
                exit.Collider, false, false, true);
        if (debugShotRays)
        {
            Debug.DrawLine(exit.EntryPoint, exit.ExitPoint, Color.yellow, 3f);
            DrawDebugPoint(exit.ExitPoint, Color.magenta, 3f);
        }
        Cs2ShotImpactReport report = new Cs2ShotImpactReport
        {
            ShotId = shotId,
            PelletIndex = pelletIndex,
            Collider = exit.Collider,
            Victim = exit.Material == Cs2BulletMaterial.Flesh && exit.Collider != null
                ? exit.Collider.GetComponentInParent<Cs2Damageable>() : null,
            Material = exit.Material,
            Point = exit.ExitPoint,
            Normal = exit.ExitNormal,
            IncomingDirection = direction,
            Exit = true
        };
        ShotImpactResolved?.Invoke(report);
        if (debugShotRays)
            Debug.Log("Shot " + shotId + " pellet " + pelletIndex +
                " local-authoritative exit " +
                exit.Material + " thickness=" + exit.ThicknessMeters.ToString("F3") +
                " retention=" + exit.DamageRetention.ToString("F2"), this);
    }

    private static void DrawDebugPoint(Vector3 point, Color color, float duration)
    {
        const float radius = 0.035f;
        Debug.DrawLine(point - Vector3.right * radius,
            point + Vector3.right * radius, color, duration);
        Debug.DrawLine(point - Vector3.up * radius,
            point + Vector3.up * radius, color, duration);
        Debug.DrawLine(point - Vector3.forward * radius,
            point + Vector3.forward * radius, color, duration);
    }

    private static void DrawDebugBounds(Bounds bounds, float duration)
    {
        Vector3 center = bounds.center;
        Vector3 extents = bounds.extents;
        Vector3 a = center + new Vector3(-extents.x, -extents.y, -extents.z);
        Vector3 b = center + new Vector3(extents.x, -extents.y, -extents.z);
        Vector3 c = center + new Vector3(extents.x, -extents.y, extents.z);
        Vector3 d = center + new Vector3(-extents.x, -extents.y, extents.z);
        Vector3 e = center + new Vector3(-extents.x, extents.y, -extents.z);
        Vector3 f = center + new Vector3(extents.x, extents.y, -extents.z);
        Vector3 g = center + new Vector3(extents.x, extents.y, extents.z);
        Vector3 h = center + new Vector3(-extents.x, extents.y, extents.z);
        Debug.DrawLine(a, b, Color.green, duration);
        Debug.DrawLine(b, c, Color.green, duration);
        Debug.DrawLine(c, d, Color.green, duration);
        Debug.DrawLine(d, a, Color.green, duration);
        Debug.DrawLine(e, f, Color.green, duration);
        Debug.DrawLine(f, g, Color.green, duration);
        Debug.DrawLine(g, h, Color.green, duration);
        Debug.DrawLine(h, e, Color.green, duration);
        Debug.DrawLine(a, e, Color.green, duration);
        Debug.DrawLine(b, f, Color.green, duration);
        Debug.DrawLine(c, g, Color.green, duration);
        Debug.DrawLine(d, h, Color.green, duration);
    }

    private void ApplyExplosion(Vector3 center, Transform attackerRoot, string weaponId,
        int maxDamage, float radiusMeters)
    {
        if (!ShotsCount || maxDamage <= 0 || radiusMeters <= 0f) return;
        Cs2Damageable attacker = attackerRoot != null
            ? attackerRoot.GetComponentInParent<Cs2Damageable>() : null;
        Vector3 source = center + Vector3.up * 0.15f;
        Cs2Damageable[] bodies = FindObjectsOfType<Cs2Damageable>();
        for (int i = 0; i < bodies.Length; i++)
        {
            Cs2Damageable body = bodies[i];
            if (body == null || !body.IsAlive) continue;
            Vector3 point = body.AimPoint;
            float distance = Vector3.Distance(source, point);
            if (distance >= radiusMeters) continue;
            if (ExplosionBlocked(source, point, body)) continue;
            if (Phase == Cs2RoundPhase.RoundOver) return;
            int damage = Mathf.Max(1, Mathf.RoundToInt(maxDamage * (1f - distance / radiusMeters)));
            body.ApplyHit(new Cs2Hit
            {
                Damage = damage,
                ArmorPenetration = HeArmorPenetration,
                WeaponId = weaponId,
                Attacker = attacker,
                Point = point,
                HitDirection = (point - source).normalized
            });
        }
    }

    private void ApplyFire(Vector3[] cellPositions, bool[] supported,
        float[] ignitionTimes, float age, Transform attackerRoot,
        string weaponId, int damage, float radiusMeters)
    {
        if (!ShotsCount || Phase == Cs2RoundPhase.RoundOver ||
            cellPositions == null || supported == null || ignitionTimes == null ||
            damage <= 0 || radiusMeters <= 0f) return;

        Cs2Damageable attacker = attackerRoot != null
            ? attackerRoot.GetComponentInParent<Cs2Damageable>() : null;
        Cs2Damageable[] bodies = FindObjectsOfType<Cs2Damageable>();
        int count = Mathf.Min(cellPositions.Length,
            Mathf.Min(supported.Length, ignitionTimes.Length));
        float radiusSquared = radiusMeters * radiusMeters;
        for (int i = 0; i < bodies.Length; i++)
        {
            Cs2Damageable body = bodies[i];
            if (body == null || !body.IsAlive) continue;
            Collider feetCollider = body.GetComponentInChildren<Collider>();
            float feetY = feetCollider != null && feetCollider.enabled
                ? feetCollider.bounds.min.y : body.transform.position.y;
            Vector3 feet = body.transform.position;
            Vector3 nearestCell = Vector3.zero;
            float nearestSquared = float.PositiveInfinity;
            for (int cell = 0; cell < count; cell++)
            {
                if (!supported[cell] || age < ignitionTimes[cell]) continue;
                Vector3 fire = cellPositions[cell];
                // Keep fire on its floor: a player on a balcony above it is safe.
                if (Mathf.Abs(feetY - fire.y) > 0.85f) continue;
                float dx = feet.x - fire.x;
                float dz = feet.z - fire.z;
                float squared = dx * dx + dz * dz;
                if (squared > radiusSquared || squared >= nearestSquared) continue;
                nearestSquared = squared;
                nearestCell = fire;
            }
            if (float.IsPositiveInfinity(nearestSquared)) continue;
            Vector3 source = nearestCell + Vector3.up * 0.18f;
            Vector3 point = body.AimPoint;
            if (ExplosionBlocked(source, point, body)) continue;
            body.ApplyHit(new Cs2Hit
            {
                Damage = damage,
                ArmorPenetration = 1f,
                WeaponId = weaponId,
                Attacker = attacker,
                Point = point,
                HitDirection = (point - source).normalized
            });
        }
    }

    private static bool ExplosionBlocked(Vector3 source, Vector3 point, Cs2Damageable body)
    {
        Vector3 delta = point - source;
        float distance = delta.magnitude;
        if (distance < 0.05f) return false;
        RaycastHit[] hits = Physics.RaycastAll(source, delta / distance, distance,
            HitMask, QueryTriggerInteraction.Ignore);
        SortHits(hits);
        for (int i = 0; i < hits.Length; i++)
        {
            if (hits[i].collider == null) continue;
            Cs2Damageable struck = hits[i].collider.GetComponentInParent<Cs2Damageable>();
            if (struck == body) return false;
            if (struck == null) return true;
        }
        return false;
    }

    private void OnBodyDamaged(Cs2Damageable body, Cs2DamageResult result)
    {
        if (result.ArmorDamage > 0)
        {
            LanPlayerRecord armoredPlayer = FindLanPlayerByBody(body);
            if (armoredPlayer != null)
                for (int i = 0; i < armoredPlayer.RefundablePurchases.Count; i++)
                    if (armoredPlayer.RefundablePurchases[i].ItemId ==
                            "item_kevlar" ||
                        armoredPlayer.RefundablePurchases[i].ItemId ==
                            "item_assaultsuit")
                        armoredPlayer.RefundablePurchases[i].Used = true;
        }
        if (result.Victim == playerBody && victimOverlays != null)
            victimOverlays.PresentDamage(result);
        if (result.Attacker != null && result.Attacker.Team == result.Victim.Team)
            return;
        if (result.Victim == playerBody)
        {
            if (result.Attacker != null && result.Attacker != playerBody)
            {
                LocalDamageExchange exchange = ExchangeFor(result.Attacker);
                exchange.Taken += result.HealthDamage;
                exchange.TakenHits++;
            }
        }
        else if (result.Attacker == playerBody && result.Victim != null)
        {
            LocalDamageExchange exchange = ExchangeFor(result.Victim);
            exchange.Given += result.HealthDamage;
            exchange.GivenHits++;
        }
        if (result.Attacker == playerBody && result.Victim != playerBody)
            damageDealt += result.HealthDamage;
        BotRecord attacker = FindBot(result.Attacker);
        if (attacker != null && result.Victim != result.Attacker)
            attacker.Damage += result.HealthDamage;
        LanPlayerRecord lanAttacker = FindLanPlayerByBody(result.Attacker);
        if (lanAttacker != null && result.Victim != result.Attacker)
            lanAttacker.Damage += result.HealthDamage;
    }

    private void BeginTraining()
    {
        running = true;
        Phase = Cs2RoundPhase.Live;
        PhaseLabel = "TRAINING";
        ClockText = "--:--";
        playerBody.Configure("YOU", Cs2MatchTeam.Terrorists, true);
        playerBody.ResetVitals(Cs2Damageable.MaxHealth, 0, false);
        if (inventory != null)
        {
            inventory.BeginRound(false, false);
            inventory.TryEquipTrainingWeapon("weapon_ak47");
        }
        if (viewer != null) viewer.SetCombatLocked(false);
        RefreshShots();
    }

    private void OnBodyDied(Cs2Damageable body, Cs2DamageResult result)
    {
        if (!running || Phase == Cs2RoundPhase.RoundOver || body != playerBody) return;
        List<string> droppedItems = inventory != null
            ? inventory.DropAllOnDeath() : new List<string>();
        Cs2LanSession session = Cs2LanSession.Instance;
        int firstDropId = session != null && session.IsClient ? 0 :
            Cs2DroppedEquipment.SpawnMany(transform.position, droppedItems);
        if (lanHost)
            Cs2LanSession.Instance?.BroadcastDeathEquipment(0,
                transform.position, droppedItems, firstDropId);
        if (gameUi != null && gameUi.BuyMenu != null)
            gameUi.BuyMenu.SetOpen(false);
        deaths++;
        RecordKill(result);
        AddKillNotice(result);
        LocalDamageExchange exchange = result.Attacker != null
            ? ExchangeFor(result.Attacker) : null;
        if (victimOverlays != null)
            victimOverlays.PresentDeath(result, WeaponIcon(result.WeaponId),
                exchange != null ? exchange.Taken : result.HealthDamage,
                exchange != null ? exchange.TakenHits : 1,
                exchange != null ? exchange.Given : 0,
                exchange != null ? exchange.GivenHits : 0,
                Phase == Cs2RoundPhase.RoundOver);
        if (viewer != null) viewer.SetCombatLocked(true);
        if (playerController != null) playerController.enabled = false;
        if (lanHost && playerHitboxes != null)
        {
            playerHitboxes.SetLanActive(false);
            gameObject.layer = 8;
        }
        if (localDeathView != null) localDeathView.Present(result);
        ResolveElimination(KillReason("You were eliminated", result));
    }

    private LocalDamageExchange ExchangeFor(Cs2Damageable opponent)
    {
        LocalDamageExchange exchange;
        if (!localDamage.TryGetValue(opponent, out exchange))
        {
            exchange = new LocalDamageExchange();
            localDamage.Add(opponent, exchange);
        }
        return exchange;
    }

    private void OnBotDied(Cs2Damageable body, Cs2DamageResult result)
    {
        if (!ShotsCount || Phase == Cs2RoundPhase.RoundOver) return;
        BotRecord victim = FindBot(body);
        if (victim != null) victim.Deaths++;
        RecordKill(result);
        AddKillNotice(result);
        ResolveElimination(KillReason("Bot eliminated", result));
    }

    private void OnLanPlayerDied(Cs2Damageable body, Cs2DamageResult result)
    {
        if (!ShotsCount || Phase == Cs2RoundPhase.RoundOver) return;
        LanPlayerRecord victim = FindLanPlayerByBody(body);
        if (victim != null)
        {
            victim.Deaths++;
            List<string> droppedItems = new List<string>(
                victim.Grenades.Count + 2);
            if (!string.IsNullOrEmpty(victim.PrimaryWeapon))
                droppedItems.Add(victim.PrimaryWeapon);
            if (!string.IsNullOrEmpty(victim.SecondaryWeapon))
                droppedItems.Add(victim.SecondaryWeapon);
            if (!string.IsNullOrEmpty(victim.EquipmentWeapon))
                droppedItems.Add(victim.EquipmentWeapon);
            droppedItems.AddRange(victim.Grenades);
            Vector3 position = victim.NetworkPosition;
            int firstDropId = Cs2DroppedEquipment.SpawnMany(position,
                droppedItems);
            Cs2LanSession.Instance?.BroadcastDeathEquipment(victim.Id,
                position, droppedItems, firstDropId);
            victim.PrimaryWeapon = null;
            victim.SecondaryWeapon = null;
            victim.EquipmentWeapon = null;
            victim.Grenades.Clear();
            victim.WeaponId = null;
        }
        RecordKill(result);
        AddKillNotice(result);
        ResolveElimination(KillReason("Player eliminated", result));
    }

    private LanPlayerRecord FindLanPlayerByBody(Cs2Damageable body)
    {
        if (body == null) return null;
        for (int i = 0; i < lanPlayers.Count; i++)
            if (lanPlayers[i].Avatar != null && lanPlayers[i].Avatar.Body == body)
                return lanPlayers[i];
        return null;
    }

    private void RecordKill(Cs2DamageResult result)
    {
        if (result.Attacker == null || result.Victim == null ||
            result.Attacker.Team == result.Victim.Team) return;
        if (result.Attacker == playerBody)
        {
            kills++;
            roundKills++;
            if (result.Headshot) headshotKills++;
            AddMoney(Cs2WeaponDamage.KillRewardFor(result.WeaponId));
            LocalEnemyKilled?.Invoke(KillPipType(result));
            return;
        }
        BotRecord killer = FindBot(result.Attacker);
        if (killer != null)
        {
            killer.Kills++;
            if (result.Headshot) killer.HeadshotKills++;
            return;
        }
        LanPlayerRecord lanKiller = FindLanPlayerByBody(result.Attacker);
        if (lanKiller != null)
        {
            lanKiller.Kills++;
            lanKiller.RoundKills++;
            if (result.Headshot) lanKiller.HeadshotKills++;
            lanKiller.Money = Mathf.Min(MaxMoney, lanKiller.Money +
                Cs2WeaponDamage.KillRewardFor(result.WeaponId));
        }
    }

    private static Cs2KillPipType KillPipType(Cs2DamageResult result)
    {
        string weapon = result.WeaponId;
        if (string.Equals(weapon, "weapon_hegrenade", StringComparison.OrdinalIgnoreCase))
            return Cs2KillPipType.Blast;
        if (string.Equals(weapon, "weapon_molotov", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(weapon, "weapon_incgrenade", StringComparison.OrdinalIgnoreCase))
            return Cs2KillPipType.Burn;
        if (string.Equals(weapon, "weapon_knife", StringComparison.OrdinalIgnoreCase))
            return Cs2KillPipType.Slash;
        if (string.Equals(weapon, "weapon_taser", StringComparison.OrdinalIgnoreCase))
            return Cs2KillPipType.Shock;
        return result.Headshot ? Cs2KillPipType.Headshot : Cs2KillPipType.Default;
    }

    private BotRecord FindBot(Cs2Damageable body)
    {
        if (body == null) return null;
        for (int i = 0; i < bots.Count; i++)
            if (bots[i].Bot != null && bots[i].Bot.Body == body) return bots[i];
        return null;
    }

    private int AliveCount(Cs2MatchTeam team)
    {
        int count = !spectating && playerTeam == team && playerBody != null &&
            playerBody.IsAlive ? 1 : 0;
        for (int i = 0; i < bots.Count; i++)
        {
            Cs2Bot bot = bots[i].Bot;
            if (bot != null && bot.gameObject.activeInHierarchy && bot.Body != null &&
                bot.Body.Team == team && bot.Body.IsAlive)
                count++;
        }
        for (int i = 0; i < lanPlayers.Count; i++)
        {
            Cs2Damageable body = lanPlayers[i].Avatar != null
                ? lanPlayers[i].Avatar.Body : null;
            if (body != null && body.Team == team && body.IsAlive) count++;
        }
        return count;
    }

    private void ResolveElimination(string reason)
    {
        if (processingShot)
        {
            pendingEliminationReason = reason;
            return;
        }
        int terrorists = AliveCount(Cs2MatchTeam.Terrorists);
        int counterTerrorists = AliveCount(Cs2MatchTeam.CounterTerrorists);
        if (terrorists == 0 || counterTerrorists == 0)
            EndRound(terrorists > 0 ? Cs2MatchTeam.Terrorists
                : counterTerrorists > 0 ? Cs2MatchTeam.CounterTerrorists
                : Cs2MatchTeam.Neutral, reason);
        else PublishScoreboard();
    }

    private Cs2MatchTeam TimeWinner()
    {
        if (lanHost)
            return AliveCount(Cs2MatchTeam.CounterTerrorists) > 0
                ? Cs2MatchTeam.CounterTerrorists : Cs2MatchTeam.Terrorists;
        int terrorists = AliveCount(Cs2MatchTeam.Terrorists);
        int counterTerrorists = AliveCount(Cs2MatchTeam.CounterTerrorists);
        if (terrorists != counterTerrorists)
            return terrorists > counterTerrorists
                ? Cs2MatchTeam.Terrorists : Cs2MatchTeam.CounterTerrorists;
        int terroristHealth = 0;
        int counterTerroristHealth = 0;
        if (!spectating && playerBody != null)
        {
            if (playerTeam == Cs2MatchTeam.Terrorists) terroristHealth += playerBody.Health;
            else if (playerTeam == Cs2MatchTeam.CounterTerrorists)
                counterTerroristHealth += playerBody.Health;
        }
        for (int i = 0; i < bots.Count; i++)
        {
            Cs2Damageable body = bots[i].Bot != null &&
                bots[i].Bot.gameObject.activeInHierarchy ? bots[i].Bot.Body : null;
            if (body == null) continue;
            if (body.Team == Cs2MatchTeam.Terrorists) terroristHealth += body.Health;
            else if (body.Team == Cs2MatchTeam.CounterTerrorists)
                counterTerroristHealth += body.Health;
        }
        for (int i = 0; i < lanPlayers.Count; i++)
        {
            Cs2Damageable body = lanPlayers[i].Avatar != null
                ? lanPlayers[i].Avatar.Body : null;
            if (body == null) continue;
            if (body.Team == Cs2MatchTeam.Terrorists) terroristHealth += body.Health;
            else if (body.Team == Cs2MatchTeam.CounterTerrorists)
                counterTerroristHealth += body.Health;
        }
        return terroristHealth > counterTerroristHealth ? Cs2MatchTeam.Terrorists
            : counterTerroristHealth > terroristHealth ? Cs2MatchTeam.CounterTerrorists
            : Cs2MatchTeam.Neutral;
    }

    private static string KillReason(string summary, Cs2DamageResult result)
    {
        string weapon = string.IsNullOrEmpty(result.WeaponId) ? "unknown" : result.WeaponId;
        return summary + " (" + weapon + ", " + result.HealthDamage +
            (result.Headshot ? " headshot" : " body") + ")";
    }

    private void EndRound(Cs2MatchTeam winner, string reason)
    {
        if (!running || Phase == Cs2RoundPhase.RoundOver) return;
        Phase = Cs2RoundPhase.RoundOver;
        RefreshShots();
        phaseTime = RoundOverSeconds;
        PhaseLabel = "ROUND OVER";
        ClockText = FormatClock(phaseTime);
        PushBuyTime(0f);
        if (winner != Cs2MatchTeam.Neutral) AddScore(winner);
        if (lanHost) LanRoundResult?.Invoke(winner, reason);
        if (!spectating && winner == playerTeam && playerTeam != Cs2MatchTeam.Neutral)
        {
            AddMoney(RoundWinBonus);
        }
        else if (!spectating && winner != Cs2MatchTeam.Neutral &&
            winner != playerTeam)
        {
            AddMoney(RoundLossBonus);
        }
        for (int i = 0; i < lanPlayers.Count; i++)
        {
            LanPlayerRecord player = lanPlayers[i];
            Cs2MatchTeam team = player.Avatar.Body.Team;
            if (team == Cs2MatchTeam.Neutral || winner == Cs2MatchTeam.Neutral) continue;
            player.Money = Mathf.Min(MaxMoney, player.Money +
                (team == winner ? RoundWinBonus : RoundLossBonus));
        }

        if (viewer != null)
            viewer.SetCombatLocked(!lanHost || spectating ||
                playerBody == null || !playerBody.IsAlive);
        if (victimOverlays != null) victimOverlays.RevealDamageGiven();
        SetBotCombatActive(false);

        if (gameUi != null && gameUi.MatchOverlays != null)
            gameUi.MatchOverlays.ShowRoundWin(winner, reason, RoundOverSeconds);
        PublishScoreboard();
        Debug.Log("CS2 local combat: " + reason + ". Score " +
            CounterTerroristScore + "-" + TerroristScore + ".");
    }

    private void BeginRound(bool teleportPlayer)
    {
        if (navigation == null || !navigation.IsReady) return;
        Cs2GrenadeProjectile.ClearAll();
        Cs2DroppedEquipment.ClearAll();
        // Snapshot the result before ResetVitals revives an eliminated player.
        // A team change also starts with that side's standard loadout.
        bool survived = hasStartedRound && !spectating &&
            playerBody != null && playerBody.IsAlive &&
            playerTeam == previousRoundTeam;
        SetBotCombatActive(false);
        for (int i = 0; i < bots.Count; i++)
            if (bots[i].Bot != null) bots[i].Bot.gameObject.SetActive(false);
        if (playerController != null) playerController.enabled = false;
        running = true;
        processingShot = false;
        pendingEliminationReason = null;
        sprays.Clear();
        localDamage.Clear();
        if (victimOverlays != null) victimOverlays.ResetForRound();
        if (localDeathView != null) localDeathView.ResetForRound();
        if (hitFeedback != null) hitFeedback.ResetForRound();
        if (!spectating && playerTeam == Cs2MatchTeam.Neutral)
            playerTeam = Cs2MatchTeam.Terrorists;
        if (!spectating && inventory != null)
            inventory.BeginRound(survived,
                playerTeam == Cs2MatchTeam.CounterTerrorists);
        ResetLocalWorldAction();
        hasStartedRound = true;
        roundNumber++;
        roundKills = 0;
        for (int i = 0; i < lanPlayers.Count; i++)
        {
            LanPlayerRecord lanPlayer = lanPlayers[i];
            lanPlayer.RoundKills = 0;
            lanPlayer.RoundPurchases.Clear();
            lanPlayer.RefundablePurchases.Clear();
            lanPlayer.RebuySnapshotBeforeRound.Clear();
            lanPlayer.SavedSnapshotBeforeRound = false;
            lanPlayer.GrenadesPurchasedThisRound = 0;
        }
        previousRoundTeam = playerTeam;
        Phase = Cs2RoundPhase.Buy;
        phaseTime = lanHost ? LanBuySeconds : BuySeconds;
        PhaseLabel = "BUY";
        ClockText = FormatClock(phaseTime);
        if (playerBody != null)
        {
            int armor = survived && inventory != null && inventory.HasKevlar
                ? playerBody.Armor : 0;
            bool helmet = armor > 0 && inventory != null && inventory.HasHelmet &&
                playerBody.HasHelmet;
            playerBody.Configure("YOU", playerTeam, true);
            playerBody.ResetVitals(Cs2Damageable.MaxHealth, armor, helmet);
            kevlarApplied = armor > 0;
            helmetApplied = helmet;
        }
        if (playerHitboxes != null && spectating)
            playerHitboxes.SetLanActive(false);
        gameObject.layer = spectating ? 8 : playerLayer;
        if (viewer != null)
        {
            viewer.SetCombatLocked(false);
            if (teleportPlayer && !spectating)
            {
                Vector3 position = spawnPosition;
                Quaternion facing = spawnRotation;
                if (playerTeam == Cs2MatchTeam.CounterTerrorists &&
                    Cs2BotSpawns.TryFindSpawn(SceneManager.GetActiveScene().name,
                        playerTeam, 0, navigation, out Vector3 ctSpawn))
                {
                    position = ctSpawn;
                    Vector3 heading = spawnPosition - position;
                    heading.y = 0f;
                    if (heading.sqrMagnitude > 0.01f)
                        facing = Quaternion.LookRotation(heading.normalized, Vector3.up);
                }
                viewer.Teleport(position, facing);
            }
        }
        if (playerController != null) playerController.enabled = true;
        if (playerHitboxes != null && lanHost && !spectating)
            playerHitboxes.SetLanActive(true);
        EnsureBots();
        SpawnBots();
        if (lanHost) SpawnLanPlayers();
        if (lanHost && spectating)
        {
            if (viewer != null) viewer.SetCombatLocked(true);
            if (playerController != null) playerController.enabled = false;
            if (localDeathView != null) localDeathView.BeginLanSpectating();
        }
        if (AliveCount(Cs2MatchTeam.Terrorists) == 0 ||
            AliveCount(Cs2MatchTeam.CounterTerrorists) == 0)
        {
            running = false;
            PhaseLabel = lanHost ? "WAITING FOR PLAYERS" : "BOT SPAWN FAILED";
            ClockText = "--:--";
            RefreshShots();
            if (!lanHost)
                Debug.LogError("CS2 local bots: a team has no navigable spawn on " +
                    SceneManager.GetActiveScene().name + ".");
            PublishScoreboard();
            return;
        }
        PushBuyTime(RemainingBuySeconds);
        RefreshShots();
        Cs2GameplayAudio.Instance?.PlayBuyStart();
        if (gameUi != null && gameUi.MatchOverlays != null)
            gameUi.MatchOverlays.ClearRoundWin();
        PublishScoreboard();
    }

    private void EnsureBots()
    {
        if (lanHost) { ClearBots(); return; }
        int friendCount = spectating ? opponentBotCount : teammateBotCount;
        int enemyCount = opponentBotCount;
        int expected = friendCount + enemyCount;
        Cs2MatchTeam friends = spectating ? Cs2MatchTeam.Terrorists : playerTeam;
        Cs2MatchTeam enemies = Opposite(friends);
        bool rebuild = bots.Count != expected;
        if (!rebuild)
        {
            for (int i = 0; i < bots.Count; i++)
            {
                Cs2MatchTeam expectedTeam = i < friendCount ? friends : enemies;
                if (bots[i].Bot == null || bots[i].Bot.Body == null ||
                    bots[i].Bot.Body.Team != expectedTeam)
                {
                    rebuild = true;
                    break;
                }
            }
        }
        if (!rebuild) return;
        ClearBots();
        for (int i = 0; i < friendCount; i++)
            AddBot(friends, i);
        for (int i = 0; i < enemyCount; i++)
            AddBot(enemies, i);
    }

    private void AddBot(Cs2MatchTeam team, int index)
    {
        string side = team == Cs2MatchTeam.Terrorists ? "T" : "CT";
        string[] names = { "Atlas", "Bishop", "Cipher", "Delta", "Echo",
            "Falcon", "Ghost", "Havoc", "Ion", "Jade" };
        string name = "BOT " + side + " " + names[index % names.Length];
        string weapon = BotWeapon(team, index);
        Cs2Bot bot = Cs2Bot.Create(name, team, weapon, navigation);
        bot.Body.Damaged += OnBodyDamaged;
        bot.Body.Died += OnBotDied;
        bots.Add(new BotRecord { Bot = bot });
    }

    private static string BotWeapon(Cs2MatchTeam team, int index)
    {
        string[] terroristWeapons =
            { "weapon_ak47", "weapon_galilar", "weapon_mac10", "weapon_tec9" };
        string[] counterTerroristWeapons =
            { "weapon_m4a1", "weapon_famas", "weapon_mp9", "weapon_usp_silencer" };
        string[] weapons = team == Cs2MatchTeam.Terrorists
            ? terroristWeapons : counterTerroristWeapons;
        return weapons[index % weapons.Length];
    }

    private void SpawnBots()
    {
        string sceneName = SceneManager.GetActiveScene().name;
        for (int i = 0; i < bots.Count; i++)
            if (bots[i].Bot != null) bots[i].Bot.gameObject.SetActive(false);
        int terroristSlot = !spectating && playerTeam == Cs2MatchTeam.Terrorists ? 1 : 0;
        int counterTerroristSlot =
            !spectating && playerTeam == Cs2MatchTeam.CounterTerrorists ? 1 : 0;
        for (int i = 0; i < bots.Count; i++)
        {
            Cs2Bot bot = bots[i].Bot;
            if (bot == null || bot.Body == null) continue;
            Cs2MatchTeam team = bot.Body.Team;
            int slot = team == Cs2MatchTeam.Terrorists
                ? terroristSlot++ : counterTerroristSlot++;
            if (!Cs2BotSpawns.TryFindSpawn(sceneName, team, slot,
                navigation, out Vector3 position))
            {
                Debug.LogError("CS2 local bots: no navigable spawn for " +
                    bot.Body.DisplayName + " on " + sceneName + ".");
                bot.gameObject.SetActive(false);
                continue;
            }
            bot.gameObject.SetActive(true);
            Cs2MatchTeam enemyTeam = Opposite(team);
            Vector3 rally = spawnPosition;
            if (Cs2BotSpawns.TryFindSpawn(sceneName, enemyTeam, 0,
                navigation, out Vector3 enemySpawn)) rally = enemySpawn;
            Vector3 heading = rally - position;
            heading.y = 0f;
            Quaternion facing = heading.sqrMagnitude > 0.1f
                ? Quaternion.LookRotation(heading.normalized, Vector3.up)
                : Quaternion.identity;
            bot.Spawn(position, facing, team);
            bot.SetRallyPoint(rally);
            bot.SetCombatActive(false);
        }
        Physics.SyncTransforms();
    }

    private void SpawnLanPlayers()
    {
        string scene = SceneManager.GetActiveScene().name;
        int tSlot = !spectating && playerTeam == Cs2MatchTeam.Terrorists ? 1 : 0;
        int ctSlot = !spectating && playerTeam == Cs2MatchTeam.CounterTerrorists ? 1 : 0;
        for (int i = 0; i < lanPlayers.Count; i++)
        {
            LanPlayerRecord player = lanPlayers[i];
            Cs2MatchTeam team = player.Avatar.Body.Team;
            if (team == Cs2MatchTeam.Neutral)
            {
                player.Avatar.gameObject.SetActive(false);
                continue;
            }
            int slot = team == Cs2MatchTeam.Terrorists ? tSlot++ : ctSlot++;
            Vector3 position;
            if (!Cs2BotSpawns.TryFindSpawn(scene, team, slot, navigation,
                out position))
            {
                Vector3[] candidates = Cs2BotSpawns.GetCandidates(scene, team);
                if (candidates.Length == 0) continue;
                position = candidates[slot % candidates.Length];
            }
            Vector3[] enemyCandidates = Cs2BotSpawns.GetCandidates(scene, Opposite(team));
            Vector3 heading = enemyCandidates.Length > 0
                ? enemyCandidates[0] - position : Vector3.forward;
            heading.y = 0f;
            Quaternion facing = heading.sqrMagnitude > 0.01f
                ? Quaternion.LookRotation(heading.normalized, Vector3.up)
                : Quaternion.identity;
            bool survived = hasStartedRound && player.Avatar.Body.IsAlive;
            int armor = survived ? player.Avatar.Body.Armor : 0;
            bool helmet = survived && player.Avatar.Body.HasHelmet;
            if (!survived)
            {
                player.PrimaryWeapon = null;
                player.EquipmentWeapon = null;
                player.Grenades.Clear();
                player.HasDefuseKit = false;
                player.SecondaryWeapon = team == Cs2MatchTeam.CounterTerrorists
                    ? "weapon_usp_silencer" : "weapon_glock";
                player.WeaponId = player.SecondaryWeapon;
            }
            player.Avatar.gameObject.SetActive(true);
            player.Avatar.Spawn(position, facing, team);
            player.NetworkPosition = position;
            player.VisualFromPosition = position;
            player.VisualToPosition = position;
            player.VisualStartTime = Time.time;
            player.VisualDuration = 0f;
            player.VisualFromAimYaw = facing.eulerAngles.y;
            player.VisualToAimYaw = facing.eulerAngles.y;
            player.VisualFromAimPitch = 0f;
            player.VisualToAimPitch = 0f;
            player.Avatar.Body.SetArmor(armor, helmet);
            player.Avatar.SetPresentedWeapon(player.WeaponId);
            player.AimYawDegrees = facing.eulerAngles.y;
            player.AimPitchDegrees = 0f;
            player.VelocityUnitsPerSecond = Vector3.zero;
            player.Action = Cs2WorldAction.None;
            player.ActionSequence = 0;
            player.ActionStartTime = 0f;
            player.LastMoveTime = Time.time;
            player.LastShotTime = float.NegativeInfinity;
            player.LastClientShotTime = float.NegativeInfinity;
            player.LastShotSequence = 0;
        }
    }

    private void SetBotCombatActive(bool active)
    {
        for (int i = 0; i < bots.Count; i++)
            if (bots[i].Bot != null) bots[i].Bot.SetCombatActive(active);
    }

    private void ClearBots()
    {
        for (int i = 0; i < bots.Count; i++)
        {
            Cs2Bot bot = bots[i].Bot;
            if (bot == null) continue;
            if (bot.Body != null)
            {
                bot.Body.Damaged -= OnBodyDamaged;
                bot.Body.Died -= OnBotDied;
            }
            bot.gameObject.SetActive(false);
            Destroy(bot.gameObject);
        }
        bots.Clear();
    }

    private void OnTeamSelected(bool counterTerrorist)
    {
        if (lanClient)
        {
            if (gameUi != null)
                gameUi.SetTeam(playerTeam == Cs2MatchTeam.CounterTerrorists);
            return;
        }
        Cs2MatchTeam selectedTeam = counterTerrorist
            ? Cs2MatchTeam.CounterTerrorists : Cs2MatchTeam.Terrorists;
        if (lanHost)
        {
            int occupied = 0;
            for (int i = 0; i < lanPlayers.Count; i++)
                if (lanPlayers[i].Avatar != null &&
                    lanPlayers[i].Avatar.Body.Team == selectedTeam) occupied++;
            if (occupied >= 5)
            {
                if (gameUi != null)
                    gameUi.SetTeam(playerTeam == Cs2MatchTeam.CounterTerrorists);
                return;
            }
        }
        if (!spectating && playerTeam == selectedTeam) return;
        spectating = false;
        playerTeam = selectedTeam;
        gameObject.layer = playerLayer;
        if (playerHitboxes != null && lanHost)
            playerHitboxes.SetLanActive(true);
        if (playerBody != null) playerBody.Configure("YOU", playerTeam, true);
        if (lanHost && navigation != null && navigation.IsReady || running)
            BeginRound(true);
        else PublishScoreboard();
    }

    private void OnSpectate()
    {
        if (lanClient) return;
        if (spectating) return;
        spectating = true;
        playerTeam = Cs2MatchTeam.Neutral;
        if (playerHitboxes != null) playerHitboxes.SetLanActive(false);
        gameObject.layer = 8;
        if (playerBody != null) playerBody.Configure("YOU", playerTeam, true);
        if (lanHost && navigation != null && navigation.IsReady || running)
            BeginRound(false);
        else if (lanHost && localDeathView != null)
            localDeathView.BeginLanSpectating();
        else PublishScoreboard();
    }
    private void SyncArmorFromPurchase()
    {
        if (lanClient) return;
        if (inventory == null || playerBody == null || !playerBody.IsAlive) return;
        bool kevlar = inventory.HasKevlar;
        bool helmet = inventory.HasHelmet;
        if (kevlar && !kevlarApplied) playerBody.SetArmor(Cs2Damageable.MaxArmor, helmet);
        else if (helmet && !helmetApplied && playerBody.Armor > 0) playerBody.SetArmor(playerBody.Armor, true);
        if (!kevlar) playerBody.SetArmor(0, false);
        kevlarApplied = kevlar;
        helmetApplied = helmet && kevlar;
    }

    private void AddKillNotice(Cs2DamageResult result)
    {
        if (result.Victim == null) return;
        string attacker = result.Attacker != null ? result.Attacker.DisplayName : "WORLD";
        Cs2MatchTeam attackerTeam = result.Attacker != null
            ? result.Attacker.Team : Cs2MatchTeam.Neutral;
        if (lanHost)
        {
            string hostName = GetLanHostPlayerState().Name;
            LanKill?.Invoke(new Cs2LanKillEvent
            {
                Attacker = result.Attacker == playerBody ? hostName : attacker,
                Victim = result.Victim == playerBody
                    ? hostName : result.Victim.DisplayName,
                WeaponId = result.WeaponId,
                AttackerTeam = attackerTeam,
                VictimTeam = result.Victim.Team,
                Headshot = result.Headshot,
                PenetratedSurface = result.PenetratedSurface,
                ThroughSmoke = result.ThroughSmoke
            });
        }
        if (gameUi == null || gameUi.MatchOverlays == null) return;
        bool local = result.Attacker == playerBody || result.Victim == playerBody;
        gameUi.MatchOverlays.AddKill(attacker, result.Victim.DisplayName,
            WeaponIcon(result.WeaponId), attackerTeam, result.Victim.Team,
            result.Headshot, local, result.PenetratedSurface,
            result.ThroughSmoke);
    }

    private void PublishScoreboard()
    {
        if (gameUi == null) return;
        Cs2ScoreboardData data = new Cs2ScoreboardData();
        data.Mode = lanHost ? "LAN ELIMINATION" : "LOCAL COMBAT";
        data.Map = SceneManager.GetActiveScene().name;
        data.ElapsedTime = ClockText ?? "";
        data.CounterTerroristScore = CounterTerroristScore;
        data.TerroristScore = TerroristScore;
        data.Players.Add(new Cs2ScoreboardPlayer
        {
            Name = "YOU",
            Team = ToBoardTeam(playerTeam),
            IsLocalPlayer = true,
            IsAlive = playerBody != null && playerBody.IsAlive,
            Money = inventory != null ? inventory.Money : 0,
            Kills = kills,
            Deaths = deaths,
            Assists = 0,
            HeadshotPercent = kills > 0 ? headshotKills * 100 / kills : 0,
            Damage = damageDealt
        });
        for (int i = 0; i < bots.Count; i++)
        {
            BotRecord record = bots[i];
            if (record.Bot == null || record.Bot.Body == null) continue;
            data.Players.Add(new Cs2ScoreboardPlayer
            {
                Name = record.Bot.Body.DisplayName,
                Team = ToBoardTeam(record.Bot.Body.Team),
                IsAlive = record.Bot.Body.IsAlive,
                Kills = record.Kills,
                Deaths = record.Deaths,
                Assists = 0,
                HeadshotPercent = record.Kills > 0
                    ? record.HeadshotKills * 100 / record.Kills : 0,
                Damage = record.Damage,
                Money = 0
            });
        }
        for (int i = 0; i < lanPlayers.Count; i++)
        {
            LanPlayerRecord player = lanPlayers[i];
            Cs2Damageable body = player.Avatar != null ? player.Avatar.Body : null;
            if (body == null) continue;
            data.Players.Add(new Cs2ScoreboardPlayer
            {
                Name = player.Name,
                Team = ToBoardTeam(body.Team),
                IsAlive = body.IsAlive,
                Money = player.Money,
                Kills = player.Kills,
                Deaths = player.Deaths,
                HeadshotPercent = player.Kills > 0
                    ? player.HeadshotKills * 100 / player.Kills : 0,
                Damage = player.Damage
            });
        }
        gameUi.SetScoreboardData(data);
    }

    private void AddMoney(int amount)
    {
        if (inventory == null || amount == 0) return;
        inventory.SetMoney(Mathf.Clamp(inventory.Money + amount, 0, MaxMoney));
    }

    private void AddScore(Cs2MatchTeam team)
    {
        if (team == Cs2MatchTeam.CounterTerrorists) CounterTerroristScore++;
        else if (team == Cs2MatchTeam.Terrorists) TerroristScore++;
    }

    private float RemainingBuySeconds => BuyWindowRemaining(
        Phase, phaseTime, lanHost || lanClient ? LanLiveSeconds : LiveSeconds);

    /// <summary>Buy time continues for twenty seconds after freeze ends.</summary>
    public static float BuyWindowRemaining(Cs2RoundPhase phase,
        float phaseSeconds, float liveSeconds)
    {
        if (phase == Cs2RoundPhase.Buy)
            return Mathf.Max(0f, phaseSeconds) + PostFreezeBuySeconds;
        if (phase == Cs2RoundPhase.Live)
            return Mathf.Max(0f, phaseSeconds -
                (liveSeconds - PostFreezeBuySeconds));
        return 0f;
    }

    private bool CanLanPlayerBuy(LanPlayerRecord player)
    {
        return RemainingBuySeconds > 0f &&
            Cs2BotSpawns.IsInBuyZone(SceneManager.GetActiveScene().name,
                player.Avatar.Body.Team, player.NetworkPosition);
    }

    private void PushBuyTime(float seconds)
    {
        if (gameUi == null) return;
        bool inZone = Cs2BotSpawns.IsInBuyZone(
            SceneManager.GetActiveScene().name, playerTeam, transform.position);
        gameUi.SetBuyTime(inZone ? seconds : 0f);
    }

    private void RefreshShots()
    {
        bool menusOpen = gameUi != null && gameUi.IsGameplayInputBlocked;
        ShotsCount = running && Phase != Cs2RoundPhase.RoundOver &&
            (!menusOpen || lanHost);
    }

    private static Cs2MatchTeam Opposite(Cs2MatchTeam team)
    {
        if (team == Cs2MatchTeam.CounterTerrorists) return Cs2MatchTeam.Terrorists;
        return Cs2MatchTeam.CounterTerrorists;
    }

    private static Cs2ScoreboardTeam ToBoardTeam(Cs2MatchTeam team)
    {
        if (team == Cs2MatchTeam.CounterTerrorists) return Cs2ScoreboardTeam.CounterTerrorists;
        if (team == Cs2MatchTeam.Terrorists) return Cs2ScoreboardTeam.Terrorists;
        return Cs2ScoreboardTeam.Spectator;
    }

    private static bool BelongsTo(Transform hit, Transform root)
    {
        return hit != null && root != null && (hit == root || hit.IsChildOf(root));
    }

    private static bool IsHeadCollider(Transform hit, Transform root)
    {
        Transform cursor = hit;
        while (cursor != null)
        {
            if (cursor.name == "Head") return true;
            if (cursor == root) return false;
            cursor = cursor.parent;
        }
        return false;
    }

    private static string FormatClock(float seconds)
    {
        int total = Mathf.Max(0, Mathf.CeilToInt(seconds));
        return (total / 60) + ":" + (total % 60).ToString("00");
    }

    internal static Texture2D WeaponIcon(string weaponId)
    {
        Cs2WeaponCatalog.WeaponInfo info;
        if (!Cs2WeaponCatalog.TryGet(weaponId, out info)) return null;
        return Resources.Load<Texture2D>("Hud/Icons/" + info.IconKey);
    }

    private static void SortHits(RaycastHit[] hits)
    {
        for (int i = 1; i < hits.Length; i++)
        {
            RaycastHit value = hits[i];
            int j = i - 1;
            while (j >= 0 && hits[j].distance > value.distance)
            {
                hits[j + 1] = hits[j];
                j--;
            }
            hits[j + 1] = value;
        }
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (Application.isPlaying) Cs2GrenadeProjectile.ClearAll();
        if (playerBody != null)
        {
            playerBody.Damaged -= OnBodyDamaged;
            playerBody.Died -= OnBodyDied;
        }
        ClearBots();
        ClearLanPlayers();
        if (navigation != null) Destroy(navigation.gameObject);
        if (viewmodel != null) viewmodel.ShotFired -= OnShotFired;
        if (inventory != null) inventory.InventoryChanged -= SyncArmorFromPurchase;
        if (gameUi != null)
        {
            gameUi.TeamSelected -= OnTeamSelected;
            gameUi.SpectateRequested -= OnSpectate;
        }
    }
}
