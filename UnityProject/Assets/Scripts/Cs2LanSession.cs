using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Scene-independent LAN match coordinator. The host owns all match rules;
/// clients submit actions and render host snapshots.
/// </summary>
[DisallowMultipleComponent]
public sealed class Cs2LanSession : MonoBehaviour
{
    // Version 16 adds host-validated held-weapon drops.
    public const byte ProtocolVersion = 16;
    private const float SnapshotInterval = 1f / 15f;
    private const float AvatarPresentationDelay = 0.1f;
    private const float AvatarMaximumExtrapolation = 0.04f;
    private const float AvatarVelocityFadeStart = 0.14f;
    private const float AvatarVelocityFadeEnd = 0.22f;
    private const float AvatarClockCorrection = 0.5f;
    private const float AvatarHistoryResetSeconds = 0.5f;
    private const int AvatarPoseHistory = 4;
    private const float MovementInterval = 1f / 18f;
    private const float ScoreboardInterval = 0.5f;
    private const int MaximumPlayers = Cs2LanHostOptions.MaxPlayers;
    private const int MaximumMapBytes = 40;
    private const int MaximumNameBytes = 48;
    private const int MaximumItemBytes = 96;
    private const int MaximumDeathEquipmentItems = 16;
    private const int MaximumShotConfirmImpacts = 32;
    private const int MaximumCosmeticPellets = 16;
    private const int MaximumReasonBytes = 160;
    private const float MaximumCoordinate = 10000f;
    private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

    private enum PacketType : byte
    {
        Welcome = 1,
        Ready = 2,
        Move = 3,
        Shot = 4,
        Team = 5,
        Buy = 6,
        Snapshot = 7,
        ShotFx = 8,
        BuyGrant = 9,
        Map = 10,
        Kill = 11,
        RoundResult = 12,
        Rejected = 13,
        DeathEquipment = 14,
        GrenadeThrow = 15,
        GrenadeSpawn = 16,
        ShotConfirm = 17,
        BuyAction = 18,
        BuyRefund = 19,
        BuyDonation = 20,
        DonationGrant = 21,
        EquipmentDrop = 22,
        PickupRequest = 23,
        PickupGrant = 24,
        PickupConsumed = 25,
        RefundItem = 26,
        WeaponDropRequest = 27,
        WeaponDropGrant = 28
    }

    private sealed class RemoteAvatar
    {
        public int Id;
        public Cs2Bot Bot;
        public int Round;
        public Cs2MatchTeam Team;
        public readonly PoseFrame[] Frames = new PoseFrame[AvatarPoseHistory];
        public int LatestFrame = -1;
        public int FrameCount;
        public bool HasImmediateShotAim;
        public uint ImmediateShotActionSequence;
        public float ImmediateShotYaw;
        public float ImmediateShotPitch;
    }

    private struct PoseFrame
    {
        public float HostTime;
        public Cs2LanPlayerState State;
    }

    public static Cs2LanSession Instance { get; private set; }

    private Cs2LanTransport transport;
    private Cs2GameUi ui;
    private Cs2LocalMatch match;
    private Cs2LanDiscovery discovery;
    private Cs2LanHostOptions hostOptions = new Cs2LanHostOptions();
    private readonly HashSet<int> connectedPeers = new HashSet<int>();
    private readonly HashSet<int> readyPeers = new HashSet<int>();
    private readonly Dictionary<int, uint> lastSentSnapshotByPeer =
        new Dictionary<int, uint>();
    private readonly List<RemoteAvatar> remoteAvatars = new List<RemoteAvatar>();
    private readonly List<Cs2LanPlayerState> latestStates = new List<Cs2LanPlayerState>();
    private readonly List<Cs2LanPlayerState> snapshotStates =
        new List<Cs2LanPlayerState>(MaximumPlayers);
    private readonly HashSet<int> snapshotIds = new HashSet<int>();
    private readonly HashSet<int> presentAvatarIds = new HashSet<int>();
    private readonly Cs2LanHitboxHistory hitboxHistory =
        new Cs2LanHitboxHistory();
    private readonly List<Cs2ShotImpactReport> pendingShotImpacts =
        new List<Cs2ShotImpactReport>(MaximumShotConfirmImpacts);
    private readonly Cs2ShotImpactReport[] pendingPelletImpacts =
        new Cs2ShotImpactReport[MaximumCosmeticPellets];
    private readonly bool[] pendingPelletHasImpact =
        new bool[MaximumCosmeticPellets];
    private int pendingImpactShotId;

    private struct CosmeticPellet
    {
        public Vector3 End;
        public Vector3 Normal;
        public Vector3 Incoming;
        public byte Flags;
    }
    private bool hosting;
    private bool hostMapChanging;
    private bool joining;
    private bool welcomed;
    private bool ready;
    private int localPeerId = -1;
    private int lastSnapshotRound = int.MinValue;
    private uint snapshotSequence;
    private uint lastSnapshotSequence;
    private float latestSnapshotHostTime;
    private float latestSnapshotReceivedTime;
    private float avatarPresentationTime;
    private bool avatarPresentationClockStarted;
    private string hostMap;
    private string endpoint;
    private string status = "Ready for a LAN match.";
    private string sessionStatus = "Ready for a LAN match.";
    private float snapshotClock;
    private float movementClock;
    private float scoreboardClock;

    public bool IsLanActive => hosting || joining;
    public bool IsClient => joining;
    public bool IsHost => hosting;
    public int LocalPlayerId => hosting ? 0 : joining ? localPeerId : -1;
    public string Status => status;
    public string Endpoint => endpoint ?? string.Empty;
    public Cs2LanHostOptions HostOptions => hostOptions.ValidatedCopy();
    public int PlayerCount => hosting ? connectedPeers.Count + 1
        : joining && welcomed ? Mathf.Max(2, latestStates.Count) : 0;
    public event Action StateChanged;
    public int RemoteAvatarCount => hosting && match != null
        ? match.LanPlayerCount : remoteAvatars.Count;

    public bool TryGetLocalKillCount(out int kills)
    {
        for (int i = 0; i < latestStates.Count; i++)
        {
            if (latestStates[i].Id != localPeerId) continue;
            kills = latestStates[i].Kills;
            return joining && ready;
        }
        kills = 0;
        return false;
    }

    public bool TryGetLocalRoundKillCount(out int roundKills)
    {
        for (int i = 0; i < latestStates.Count; i++)
        {
            if (latestStates[i].Id != localPeerId) continue;
            roundKills = latestStates[i].RoundKills;
            return joining && ready;
        }
        roundKills = 0;
        return false;
    }

    public Cs2Damageable GetRemoteAvatarBody(int index)
    {
        if (index < 0) return null;
        if (hosting && match != null)
        {
            if (index >= match.LanPlayerCount) return null;
            return match.GetLanPlayerBody(match.GetLanPlayerState(index).Id);
        }
        return joining && index < remoteAvatars.Count &&
            remoteAvatars[index].Bot != null ? remoteAvatars[index].Bot.Body : null;
    }

    public static Cs2LanSession EnsureInstance()
    {
        if (Instance != null) return Instance;
        GameObject root = new GameObject("CS2 LAN Session");
        return root.AddComponent<Cs2LanSession>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        DontDestroyOnLoad(gameObject);
        transport = Cs2LanTransport.EnsureInstance();
        transport.PeerConnected += OnPeerConnected;
        transport.PeerDisconnected += OnPeerDisconnected;
        transport.PacketReceived += OnPacketReceived;
        transport.Error += OnTransportError;
        Cs2DroppedEquipment.PickupRequested += OnPickupRequested;
        Cs2DroppedEquipment.ConsumedLocally += OnDropConsumedLocally;
    }

    public void BindScene(Cs2GameUi nextUi, Cs2LocalMatch nextMatch)
    {
        UnbindScene();
        ui = nextUi;
        match = nextMatch;
        if (ui == null || match == null) return;

        if (ui.LanMenu != null)
        {
            ui.LanMenu.HostRequested += Host;
            ui.LanMenu.JoinRequested += Join;
            ui.LanMenu.LeaveRequested += Leave;
        }
        ui.TeamSelected += OnTeamSelected;
        ui.SpectateRequested += OnSpectateRequested;
        match.ShotResolved += OnShotResolved;
        match.ShotImpactResolved += OnShotImpactResolved;
        match.LanKill += OnLanKill;
        match.LanRoundResult += OnLanRoundResult;

        // Consume menu hosting only after the scene has a match. This runs in
        // GameUi.Awake, before LocalMatch.Start can begin an offline round.
        if (Cs2SceneFlow.StartPendingHost(this))
        {
            if (!hosting) ui.OpenLanMenu();
            return;
        }

        if (hosting)
        {
            hostMapChanging = false;
            readyPeers.Clear();
            lastSentSnapshotByPeer.Clear();
            match.BeginLanHost(hostOptions);
            foreach (int peerId in connectedPeers)
                if (!match.AddLanPlayer(peerId))
                    transport.DisconnectPeer(peerId);
            foreach (int peerId in connectedPeers)
                if (match.GetLanPlayerBody(peerId) != null)
                    SendWelcome(peerId);
            SetMenuSession(true);
            SetStatus("Hosting " + hostOptions.ServerName + ". Find this server in the LAN browser.");
            AdvertiseHost();
        }
        else if (joining)
        {
            match.BeginLanClient();
            ClearRemoteAvatars();
            latestStates.Clear();
            lastSnapshotRound = int.MinValue;
            lastSnapshotSequence = 0;
            latestSnapshotHostTime = 0f;
            latestSnapshotReceivedTime = 0f;
            avatarPresentationTime = 0f;
            avatarPresentationClockStarted = false;
            ready = false;
            SetMenuSession(true);
            if (welcomed && transport.IsConnected && CurrentMap() == hostMap)
                SendReady();
        }
        else SetMenuSession(false);
    }

    private void UnbindScene()
    {
        if (ui != null)
        {
            if (ui.LanMenu != null)
            {
                ui.LanMenu.HostRequested -= Host;
                ui.LanMenu.JoinRequested -= Join;
                ui.LanMenu.LeaveRequested -= Leave;
            }
            ui.TeamSelected -= OnTeamSelected;
            ui.SpectateRequested -= OnSpectateRequested;
        }
        if (match != null)
        {
            match.ShotResolved -= OnShotResolved;
            match.ShotImpactResolved -= OnShotImpactResolved;
            match.LanKill -= OnLanKill;
            match.LanRoundResult -= OnLanRoundResult;
        }
        ui = null;
        match = null;
        ClearPendingShotImpacts();
        hitboxHistory.Clear();
    }

    /// <summary>
    /// Release scene callbacks before disconnecting for a scene exit. Unlike
    /// Leave, this does not restart an offline match in the departing scene.
    /// </summary>
    public void LeaveScene()
    {
        UnbindScene();
        Leave();
    }

    public void Host(int port)
    {
        Host(new Cs2LanHostOptions(), port);
    }

    public void Host(Cs2LanHostOptions options)
    {
        Host(options, Cs2LanTransport.DefaultPort);
    }

    public void Host(Cs2LanHostOptions options, int port)
    {
        Cs2LanHostOptions rules = (options ?? new Cs2LanHostOptions()).ValidatedCopy();
        Leave();
        hostOptions = rules;
        transport.StartHost(port);
        if (!transport.IsHost) return;
        hosting = true;
        hostMapChanging = false;
        endpoint = FindHostLanAddress() + ":" + port;
        if (match != null) match.BeginLanHost(hostOptions);
        SetMenuSession(true);
        SetStatus("Hosting " + hostOptions.ServerName + ". Find this server in the LAN browser.");
        AdvertiseHost();
    }

    public void Join(string address, int port)
    {
        Leave();
        joining = true;
        endpoint = address + ":" + port;
        hostMap = null;
        localPeerId = -1;
        if (match != null) match.BeginLanClient();
        transport.Connect(address, port);
        // A transport implementation may report validation errors immediately.
        // Preserve that failure if its callback already called Leave().
        if (!joining) return;
        SetMenuSession(true);
        SetStatus("Connecting to " + endpoint + "...");
    }

    public void Leave()
    {
        bool wasActive = IsLanActive;
        hosting = false;
        hostMapChanging = false;
        joining = false;
        welcomed = false;
        ready = false;
        localPeerId = -1;
        hostMap = null;
        endpoint = null;
        hostOptions = new Cs2LanHostOptions();
        if (discovery != null) discovery.StopAdvertising();
        connectedPeers.Clear();
        readyPeers.Clear();
        lastSentSnapshotByPeer.Clear();
        latestStates.Clear();
        lastSnapshotSequence = 0;
        latestSnapshotHostTime = 0f;
        latestSnapshotReceivedTime = 0f;
        avatarPresentationTime = 0f;
        avatarPresentationClockStarted = false;
        ClearRemoteAvatars();
        hitboxHistory.Clear();
        ClearPendingShotImpacts();
        if (transport != null) transport.Disconnect();
        if (wasActive && match != null) match.LeaveLanMode();
        SetMenuSession(false);
        if (wasActive) SetStatus("Left the LAN match.");
    }

    /// <summary>GameUi loads the host's local scene after this notification.</summary>
    public void HostMapChange(string sceneName)
    {
        if (!hosting || !KnownMap(sceneName)) return;
        hostMapChanging = true;
        readyPeers.Clear();
        lastSentSnapshotByPeer.Clear();
        hitboxHistory.Clear();
        byte[] packet = MakePacket(PacketType.Map,
            writer => WriteString(writer, sceneName, MaximumMapBytes));
        transport.Broadcast(packet);
        AdvertiseHost(sceneName);
        SetStatus("Changing LAN map to " + sceneName + "...");
    }

    public void SendShot(Cs2WeaponShot shot, Vector3 origin,
        Vector3 forward, Vector3 up)
    {
        if (!joining || !ready || transport == null || !transport.IsConnected ||
            string.IsNullOrEmpty(shot.WeaponId) || !Finite(origin) ||
            !Finite(forward) || !Finite(up)) return;
        Cs2WeaponCatalog.WeaponInfo weapon;
        if (!Cs2WeaponCatalog.TryGet(shot.WeaponId, out weapon) ||
            (weapon.Slot != FirstPersonViewmodel.WeaponSlot.Primary &&
             weapon.Slot != FirstPersonViewmodel.WeaponSlot.Secondary &&
             weapon.Slot != FirstPersonViewmodel.WeaponSlot.Melee)) return;

        // Immediate local presentation keeps firing responsive. The host alone
        // performs the gameplay ray and damage calculation.
        float range = Cs2WeaponDamage.Get(shot.WeaponId,
            shot.SecondaryAction).RangeMeters;
        if (range <= 0f) range = 100f;
        Vector3 direction = forward.normalized;
        RaycastHit hit;
        Vector3 end = Physics.Raycast(origin, direction, out hit, range,
            Cs2LocalMatch.HitMask, QueryTriggerInteraction.Ignore)
            ? hit.point : origin + direction * range;
        if (weapon.Slot != FirstPersonViewmodel.WeaponSlot.Melee)
        {
            Transform muzzle = null;
            Vector3 visualMuzzle = origin;
            if (match != null)
                match.GetLocalShotPresentation(origin, direction, up,
                    out muzzle, out visualMuzzle);
            Vector3 right = Vector3.Cross(Vector3.up, direction).normalized;
            if (right.sqrMagnitude < 0.01f) right = Vector3.right;
            Cs2ShotEffects.PlayMuzzle(muzzle, visualMuzzle, direction,
                shot.WeaponId, true);
            Cs2ShotEffects.PlayGunshot(visualMuzzle, shot.WeaponId, true);
            Cs2ShotEffects.PlayCasing(visualMuzzle, direction, right,
                shot.WeaponId, true);
            Cs2ShotEffects.PlayTracer(visualMuzzle, end, shot.WeaponId, true);
        }

        byte[] packet = MakePacket(PacketType.Shot, writer =>
        {
            writer.Write(shot.InputSequence);
            WriteVector(writer, origin);
            WriteVector(writer, direction);
            WriteVector(writer, up.normalized);
            WriteString(writer, shot.WeaponId, MaximumItemBytes);
            writer.Write(shot.SecondaryAction);
            writer.Write(match != null
                ? match.GetLanHostPlayerState().ActionSequence : 0u);
            writer.Write(lastSnapshotSequence);
            writer.Write(avatarPresentationClockStarted
                ? avatarPresentationTime : 0f);
            writer.Write(shot.FireTime);
        });
        transport.SendToServer(packet);
    }

    /// <summary>Relay the host's authoritative death loadout to LAN clients.</summary>
    public void BroadcastDeathEquipment(int playerId, Vector3 position,
        IReadOnlyList<string> itemIds, int firstDropId)
    {
        if (!hosting || transport == null || playerId < 0 ||
            playerId > 1000000 || !Finite(position) ||
            Mathf.Abs(position.x) > MaximumCoordinate ||
            Mathf.Abs(position.y) > MaximumCoordinate ||
            Mathf.Abs(position.z) > MaximumCoordinate ||
            itemIds == null || itemIds.Count < 1 ||
            itemIds.Count > MaximumDeathEquipmentItems || firstDropId <= 0 ||
            firstDropId > int.MaxValue - itemIds.Count) return;
        for (int i = 0; i < itemIds.Count; i++)
            if (string.IsNullOrEmpty(itemIds[i]) ||
                StrictUtf8.GetByteCount(itemIds[i]) > MaximumItemBytes) return;

        byte[] packet = MakePacket(PacketType.DeathEquipment, writer =>
        {
            writer.Write(playerId);
            WriteVector(writer, position);
            writer.Write(firstDropId);
            writer.Write((byte)itemIds.Count);
            for (int i = 0; i < itemIds.Count; i++)
                WriteString(writer, itemIds[i], MaximumItemBytes);
        });
        foreach (int peerId in readyPeers)
            transport.SendToPeer(peerId, packet);
    }

    /// <summary>Request a grenade throw; the host validates and spawns it.</summary>
    public void SendGrenadeThrow(string weaponId, Vector3 spawn,
        Vector3 velocityUnitsPerSecond, uint throwActionSequence)
    {
        if (!joining || !ready || transport == null || !transport.IsConnected ||
            !ValidGrenadeThrow(weaponId, spawn, velocityUnitsPerSecond)) return;
        transport.SendToServer(MakePacket(PacketType.GrenadeThrow, writer =>
        {
            WriteString(writer, weaponId, MaximumItemBytes);
            WriteVector(writer, spawn);
            WriteVector(writer, velocityUnitsPerSecond);
            writer.Write(throwActionSequence);
        }));
    }

    /// <summary>Relay a grenade already spawned by the host's viewmodel.</summary>
    public void BroadcastHostGrenadeThrow(string weaponId, Vector3 spawn,
        Vector3 velocityUnitsPerSecond, uint throwActionSequence)
    {
        if (!hosting || !ValidGrenadeThrow(weaponId, spawn,
            velocityUnitsPerSecond)) return;
        BroadcastGrenadeThrow(0, weaponId, spawn, velocityUnitsPerSecond,
            throwActionSequence);
    }

    private void BroadcastGrenadeThrow(int throwerId, string weaponId,
        Vector3 spawn, Vector3 velocityUnitsPerSecond, uint throwActionSequence)
    {
        if (transport == null) return;
        byte[] packet = MakePacket(PacketType.GrenadeSpawn, writer =>
        {
            writer.Write(throwerId);
            WriteString(writer, weaponId, MaximumItemBytes);
            WriteVector(writer, spawn);
            WriteVector(writer, velocityUnitsPerSecond);
            writer.Write(throwActionSequence);
        });
        foreach (int peerId in readyPeers)
            transport.SendToPeer(peerId, packet);
    }

    public void RequestPurchase(Cs2PurchaseRequest request)
    {
        if (!joining || !ready || transport == null || !transport.IsConnected ||
            string.IsNullOrEmpty(request.ItemId)) return;
        transport.SendToServer(MakePacket(PacketType.Buy,
            writer => WriteString(writer, request.ItemId, MaximumItemBytes)));
    }

    public void RequestBuyAction(Cs2BuyAction action)
    {
        if (!joining || !ready || transport == null || !transport.IsConnected ||
            action != Cs2BuyAction.Rebuy && action != Cs2BuyAction.Autobuy &&
            action != Cs2BuyAction.RefundAll)
            return;
        transport.SendToServer(MakePacket(PacketType.BuyAction,
            writer => writer.Write((byte)action)));
    }

    public void RequestBuyForTeammate(string itemId)
    {
        if (!joining || !ready || transport == null || !transport.IsConnected ||
            string.IsNullOrEmpty(itemId)) return;
        transport.SendToServer(MakePacket(PacketType.BuyDonation,
            writer => WriteString(writer, itemId, MaximumItemBytes)));
    }

    public bool RequestWeaponDrop(string itemId)
    {
        if (!joining || !ready || transport == null || !transport.IsConnected ||
            string.IsNullOrEmpty(itemId)) return false;
        transport.SendToServer(MakePacket(PacketType.WeaponDropRequest,
            writer => WriteString(writer, itemId, MaximumItemBytes)));
        return true;
    }

    public void BroadcastEquipmentDrop(Vector3 position, string itemId,
        int dropId, bool requireUse = false, int donorPeerId = -1)
    {
        if (!hosting || transport == null || !Finite(position) ||
            string.IsNullOrEmpty(itemId) || dropId <= 0 ||
            donorPeerId < -1 || donorPeerId > 1000000) return;
        byte[] packet = MakePacket(PacketType.EquipmentDrop, writer =>
        {
            WriteVector(writer, position);
            WriteString(writer, itemId, MaximumItemBytes);
            writer.Write(dropId);
            writer.Write(requireUse);
            writer.Write(donorPeerId);
        });
        foreach (int peerId in readyPeers)
            transport.SendToPeer(peerId, packet);
    }

    public void RequestRefundItem(string itemId)
    {
        if (!joining || !ready || transport == null || !transport.IsConnected ||
            string.IsNullOrEmpty(itemId)) return;
        transport.SendToServer(MakePacket(PacketType.RefundItem,
            writer => WriteString(writer, itemId, MaximumItemBytes)));
    }

    private void OnPickupRequested(int dropId)
    {
        if (!joining || !ready || transport == null || !transport.IsConnected ||
            dropId <= 0) return;
        transport.SendToServer(MakePacket(PacketType.PickupRequest,
            writer => writer.Write(dropId)));
    }

    private void OnDropConsumedLocally(int dropId)
    {
        BroadcastPickupConsumed(dropId);
    }

    private void BroadcastPickupConsumed(int dropId)
    {
        if (!hosting || transport == null || dropId <= 0) return;
        byte[] packet = MakePacket(PacketType.PickupConsumed,
            writer => writer.Write(dropId));
        foreach (int peerId in readyPeers)
            transport.SendToPeer(peerId, packet);
    }

    private void Update()
    {
        if (hosting && match != null && transport != null && transport.IsHost)
        {
            snapshotClock += Time.deltaTime;
            if (snapshotClock >= SnapshotInterval)
            {
                snapshotClock = RemainderAfterSend(snapshotClock,
                    SnapshotInterval);
                SendSnapshot();
            }
        }
        else if (joining && ready && match != null && transport != null &&
            transport.IsConnected)
        {
            movementClock += Time.deltaTime;
            if (movementClock >= MovementInterval)
            {
                movementClock = RemainderAfterSend(movementClock,
                    MovementInterval);
                SendMovement();
            }
            InterpolateRemoteAvatars();
            scoreboardClock += Time.deltaTime;
            if (scoreboardClock >= ScoreboardInterval)
            {
                scoreboardClock = 0f;
                PublishClientScoreboard();
            }
        }
    }

    private void SendMovement()
    {
        Cs2LanPlayerState state = match.GetLanHostPlayerState();
        float actionAge = state.Action == Cs2WorldAction.None ? 0f :
            Mathf.Clamp(Time.time - state.ActionStartTime, 0f, 60f);
        byte[] packet = MakePacket(PacketType.Move, writer =>
        {
            WriteVector(writer, state.Position);
            writer.Write(state.Yaw);
            WriteString(writer, state.WeaponId, MaximumItemBytes);
            writer.Write(state.Crouched);
            writer.Write(state.Airborne);
            writer.Write(Mathf.Clamp(state.SpeedUnits, 0f, 500f));
            WriteVector(writer, Vector3.ClampMagnitude(
                state.VelocityUnitsPerSecond, 500f));
            writer.Write(Mathf.Clamp(state.AimPitchDegrees, -89f, 89f));
            writer.Write((byte)state.Action);
            writer.Write(state.ActionSequence);
            writer.Write(actionAge);
        });
        transport.SendToServer(packet);
    }

    private void SendSnapshot()
    {
        if (connectedPeers.Count == 0 || match == null) return;
        uint sequence = ++snapshotSequence;
        float hostTime = Time.time;
        byte[] packet = MakePacket(PacketType.Snapshot, writer =>
        {
            writer.Write(sequence);
            writer.Write(hostTime);
            writer.Write(match.RoundNumber);
            writer.Write(match.IsRunning);
            writer.Write((byte)match.Phase);
            writer.Write(Mathf.Max(0f, match.PhaseSecondsRemaining));
            writer.Write(match.CounterTerroristScore);
            writer.Write(match.TerroristScore);
            writer.Write((byte)Mathf.Min(MaximumPlayers, match.LanPlayerCount + 1));
            WriteState(writer, match.GetLanHostPlayerState());
            for (int i = 0; i < match.LanPlayerCount && i < MaximumPlayers - 1; i++)
                WriteState(writer, match.GetLanPlayerState(i));
        });
        hitboxHistory.BeginCapture(sequence, hostTime, match.RoundNumber);
        hitboxHistory.CaptureTarget(0, match.PlayerBody);
        for (int i = 0; i < match.LanPlayerCount &&
            i < MaximumPlayers - 1; i++)
        {
            Cs2LanPlayerState player = match.GetLanPlayerState(i);
            hitboxHistory.CaptureTarget(player.Id,
                match.GetLanPlayerBody(player.Id));
        }
        hitboxHistory.EndCapture();
        foreach (int peerId in readyPeers)
        {
            transport.SendToPeer(peerId, packet);
            lastSentSnapshotByPeer[peerId] = sequence;
        }
    }

    private void SendWelcome(int peerId)
    {
        if (!hosting || transport == null) return;
        transport.SendToPeer(peerId, MakePacket(PacketType.Welcome, writer =>
        {
            writer.Write(ProtocolVersion);
            writer.Write(peerId);
            WriteString(writer, CurrentMap(), MaximumMapBytes);
            WriteString(writer, hostOptions.ServerName, Cs2LanHostOptions.MaximumServerNameBytes);
            writer.Write((byte)hostOptions.PlayerLimit);
            writer.Write(hostOptions.FriendlyFire);
        }));
    }

    private void SendReady()
    {
        if (!joining || !welcomed || transport == null || !transport.IsConnected ||
            CurrentMap() != hostMap) return;
        transport.SendToServer(MakePacket(PacketType.Ready, writer =>
        {
            writer.Write(ProtocolVersion);
            WriteString(writer, CurrentMap(), MaximumMapBytes);
        }));
        ready = true;
        SetStatus("Connected to LAN host on " + CurrentMap() + ".");
    }

    private void OnPeerConnected(int peerId)
    {
        if (hosting && peerId > 0)
        {
            if (connectedPeers.Count >= hostOptions.PlayerLimit - 1 ||
                !hostMapChanging && match != null &&
                !match.AddLanPlayer(peerId))
            {
                RejectPeer(peerId, "This LAN server is full (" + hostOptions.PlayerLimit + " players).");
                SetStatus("LAN lobby is full; a new player was rejected.");
                return;
            }
            connectedPeers.Add(peerId);
            if (!hostMapChanging) SendWelcome(peerId);
            SetStatus("Player " + peerId + " joined the LAN host.");
            AdvertiseHost();
        }
        else if (joining && peerId == 0)
        {
            SetMenuSession(true);
            SetStatus("Connected. Waiting for the host's map...");
        }
    }

    private void OnPeerDisconnected(int peerId)
    {
        if (hosting)
        {
            if (!connectedPeers.Remove(peerId)) return;
            readyPeers.Remove(peerId);
            lastSentSnapshotByPeer.Remove(peerId);
            if (match != null) match.RemoveLanPlayer(peerId);
            SetStatus("Player " + peerId + " left the LAN match.");
            AdvertiseHost();
        }
        else if (joining && peerId == 0)
        {
            Leave();
            SetStatus("Connection to the LAN host was lost.");
        }
    }

    private void OnTransportError(string error)
    {
        if (joining && transport != null && !transport.IsConnected)
        {
            Leave();
            SetStatus(error);
        }
        else SetStatus(error);
    }

    private void RejectPeer(int peerId, string reason)
    {
        if (connectedPeers.Remove(peerId) && match != null) match.RemoveLanPlayer(peerId);
        readyPeers.Remove(peerId);
        lastSentSnapshotByPeer.Remove(peerId);
        transport.DisconnectPeerAfterSend(peerId, MakePacket(PacketType.Rejected,
            writer => WriteString(writer, reason, MaximumReasonBytes)));
        AdvertiseHost();
    }

    private void AdvertiseHost(string map = null)
    {
        if (!hosting || transport == null || !transport.IsHost) return;
        if (!string.IsNullOrEmpty(map)) hostMap = map;
        else if (!hostMapChanging) hostMap = CurrentMap();
        if (discovery == null) discovery = Cs2LanDiscovery.EnsureInstance();
        discovery.ServersChanged -= OnDiscoveryChanged;
        discovery.ServersChanged += OnDiscoveryChanged;
        discovery.Advertise(hostOptions.ServerName, hostMap,
            transport.Port, PlayerCount, hostOptions.PlayerLimit, hostOptions.FriendlyFire);
    }

    private void OnPacketReceived(int peerId, byte[] packet)
    {
        if (packet == null || packet.Length < 1 || packet.Length >
            Cs2LanTransport.MaxPacketBytes) return;
        try
        {
            using (MemoryStream stream = new MemoryStream(packet, false))
            using (BinaryReader reader = new BinaryReader(stream, StrictUtf8))
            {
                PacketType type = (PacketType)reader.ReadByte();
                if (hosting && peerId > 0 && connectedPeers.Contains(peerId))
                    ReadHostPacket(peerId, type, reader);
                else if (joining && peerId == 0)
                    ReadClientPacket(type, reader);
                else return;
                if (stream.Position != stream.Length)
                    throw new InvalidDataException("Trailing packet bytes.");
            }
        }
        catch (Exception exception)
        {
            if (joining && !welcomed)
            {
                Leave();
                SetStatus("Could not join LAN host: " + exception.Message);
            }
            else SetStatus("Ignored malformed LAN packet: " + exception.Message);
        }
    }

    private void ReadHostPacket(int peerId, PacketType type, BinaryReader reader)
    {
        switch (type)
        {
            case PacketType.Ready:
                byte version = reader.ReadByte();
                if (version != ProtocolVersion)
                {
                    reader.BaseStream.Position = reader.BaseStream.Length;
                    RejectPeer(peerId, "LAN protocol version mismatch. Both players need the same game build.");
                    SetStatus("Player " + peerId + " uses an incompatible LAN protocol version.");
                    return;
                }
                string readyMap = ReadString(reader, MaximumMapBytes);
                if (readyMap != CurrentMap()) return;
                readyPeers.Add(peerId);
                if (match != null && match.GetLanPlayerBody(peerId) == null)
                    match.AddLanPlayer(peerId);
                SendSnapshot();
                break;
            case PacketType.Move:
                Vector3 position = ReadVector(reader);
                float yaw = ReadFiniteFloat(reader);
                string weapon = ReadString(reader, MaximumItemBytes);
                bool crouched = reader.ReadBoolean();
                bool airborne = reader.ReadBoolean();
                float speedUnits = ReadFiniteFloat(reader);
                Vector3 velocityUnits = ReadVector(reader);
                float aimPitch = ReadFiniteFloat(reader);
                byte actionValue = reader.ReadByte();
                uint actionSequence = reader.ReadUInt32();
                float actionAge = ReadFiniteFloat(reader);
                if (speedUnits < 0f || speedUnits > 500f ||
                    velocityUnits.sqrMagnitude > 500f * 500f ||
                    aimPitch < -89f || aimPitch > 89f ||
                    actionValue > (byte)Cs2WorldAction.KnifeHeavyAttack ||
                    actionAge < 0f || actionAge > 60f)
                    throw new InvalidDataException("Invalid LAN movement pose.");
                if (readyPeers.Contains(peerId) && match != null)
                    match.MoveLanPlayer(peerId, position, yaw, weapon,
                        crouched, airborne, speedUnits, velocityUnits,
                        aimPitch, (Cs2WorldAction)actionValue,
                        actionSequence, actionAge);
                break;
            case PacketType.Shot:
                uint sequence = reader.ReadUInt32();
                Vector3 origin = ReadVector(reader);
                Vector3 forward = ReadVector(reader);
                Vector3 up = ReadVector(reader);
                string weaponId = ReadString(reader, MaximumItemBytes);
                bool secondary = reader.ReadBoolean();
                uint shotActionSequence = reader.ReadUInt32();
                uint seenSnapshotSequence = reader.ReadUInt32();
                float renderedHostTime = ReadFiniteFloat(reader);
                float clientFireTime = ReadFiniteFloat(reader);
                if (readyPeers.Contains(peerId) && match != null)
                {
                    uint lastSentSequence;
                    bool rewound = lastSentSnapshotByPeer.TryGetValue(peerId,
                        out lastSentSequence) &&
                        seenSnapshotSequence <= lastSentSequence &&
                        hitboxHistory.TryBeginRewind(peerId,
                            seenSnapshotSequence, renderedHostTime, Time.time,
                            match.RoundNumber);
                    try
                    {
                        match.FireLanShot(peerId, sequence, origin, forward,
                            up, weaponId, secondary, shotActionSequence,
                            clientFireTime);
                    }
                    finally
                    {
                        if (rewound) hitboxHistory.EndRewind();
                    }
                }
                break;
            case PacketType.Team:
                Cs2MatchTeam team = ReadTeam(reader);
                if (readyPeers.Contains(peerId) && match != null)
                    match.SetLanPlayerTeam(peerId, team);
                break;
            case PacketType.Buy:
                string itemId = ReadString(reader, MaximumItemBytes);
                if (!readyPeers.Contains(peerId) || match == null) break;
                int price;
                if (!match.TryLanPurchase(peerId, itemId, out price)) break;
                int remaining = 0;
                for (int i = 0; i < match.LanPlayerCount; i++)
                {
                    Cs2LanPlayerState state = match.GetLanPlayerState(i);
                    if (state.Id == peerId) { remaining = state.Money; break; }
                }
                SendBuyGrant(peerId, itemId, price, remaining);
                break;
            case PacketType.BuyAction:
                byte buyActionValue = reader.ReadByte();
                if (buyActionValue != (byte)Cs2BuyAction.Rebuy &&
                    buyActionValue != (byte)Cs2BuyAction.Autobuy &&
                    buyActionValue != (byte)Cs2BuyAction.RefundAll)
                    throw new InvalidDataException("Invalid LAN buy action.");
                if (!readyPeers.Contains(peerId) || match == null) break;
                List<Cs2LanBuyGrant> buyGrants = new List<Cs2LanBuyGrant>(12);
                match.TryLanBuyAction(peerId, (Cs2BuyAction)buyActionValue,
                    buyGrants);
                for (int i = 0; i < buyGrants.Count; i++)
                    if (buyActionValue == (byte)Cs2BuyAction.RefundAll)
                        SendBuyRefund(peerId, buyGrants[i].ItemId,
                            buyGrants[i].Price, buyGrants[i].RemainingMoney);
                    else
                        SendBuyGrant(peerId, buyGrants[i].ItemId,
                            buyGrants[i].Price, buyGrants[i].RemainingMoney);
                break;
            case PacketType.BuyDonation:
                string donatedItem = ReadString(reader, MaximumItemBytes);
                if (!readyPeers.Contains(peerId) || match == null) break;
                int donationPrice;
                int donationRemaining;
                Vector3 donationPosition;
                int donationDropId;
                if (!match.TryLanBuyForTeammate(peerId, donatedItem,
                    out donationPrice, out donationRemaining,
                    out donationPosition, out donationDropId)) break;
                transport.SendToPeer(peerId,
                    MakePacket(PacketType.DonationGrant, writer =>
                    {
                        WriteString(writer, donatedItem, MaximumItemBytes);
                        writer.Write(donationPrice);
                        writer.Write(donationRemaining);
                    }));
                BroadcastEquipmentDrop(donationPosition, donatedItem,
                    donationDropId, true, peerId);
                break;
            case PacketType.PickupRequest:
                int requestedDropId = reader.ReadInt32();
                if (requestedDropId <= 0)
                    throw new InvalidDataException("Invalid LAN pickup ID.");
                if (!readyPeers.Contains(peerId) || match == null) break;
                Cs2LanPickupGrant pickup;
                if (!match.TryLanPickupWorldItem(peerId, requestedDropId,
                    out pickup)) break;
                BroadcastPickupConsumed(pickup.ConsumedDropId);
                transport.SendToPeer(peerId,
                    MakePacket(PacketType.PickupGrant, writer =>
                    {
                        WriteString(writer, pickup.ItemId, MaximumItemBytes);
                        writer.Write(pickup.ConsumedDropId);
                    }));
                if (!string.IsNullOrEmpty(pickup.ReplacedItemId))
                    BroadcastEquipmentDrop(pickup.ReplacedDropPosition,
                        pickup.ReplacedItemId, pickup.ReplacedDropId);
                break;
            case PacketType.WeaponDropRequest:
                string requestedWeaponDrop = ReadString(reader, MaximumItemBytes);
                if (!readyPeers.Contains(peerId) || match == null) break;
                Vector3 weaponDropPosition;
                int weaponDropId;
                if (!match.TryLanDropWeapon(peerId, requestedWeaponDrop,
                    out weaponDropPosition, out weaponDropId)) break;
                BroadcastEquipmentDrop(weaponDropPosition,
                    requestedWeaponDrop, weaponDropId, true, peerId);
                transport.SendToPeer(peerId,
                    MakePacket(PacketType.WeaponDropGrant, writer =>
                        WriteString(writer, requestedWeaponDrop,
                            MaximumItemBytes)));
                break;
            case PacketType.RefundItem:
                string refundItemId = ReadString(reader, MaximumItemBytes);
                if (!readyPeers.Contains(peerId) || match == null) break;
                Cs2LanBuyGrant itemRefund;
                if (match.TryLanRefundItem(peerId, refundItemId,
                    out itemRefund))
                    SendBuyRefund(peerId, itemRefund.ItemId,
                        itemRefund.Price, itemRefund.RemainingMoney);
                break;
            case PacketType.GrenadeThrow:
                string grenadeId = ReadString(reader, MaximumItemBytes);
                Vector3 grenadeSpawn = ReadVector(reader);
                Vector3 grenadeVelocity = ReadVector(reader);
                uint grenadeActionSequence = reader.ReadUInt32();
                if (!ValidGrenadeThrow(grenadeId, grenadeSpawn, grenadeVelocity))
                    throw new InvalidDataException("Invalid LAN grenade throw.");
                if (readyPeers.Contains(peerId) && match != null &&
                    match.TryLanGrenadeThrow(peerId, grenadeId,
                        grenadeSpawn, grenadeVelocity, grenadeActionSequence))
                    BroadcastGrenadeThrow(peerId, grenadeId,
                        grenadeSpawn, grenadeVelocity,
                        grenadeActionSequence);
                break;
            default:
                throw new InvalidDataException("Unexpected client packet type.");
        }
    }

    private void SendBuyGrant(int peerId, string itemId, int price,
        int remainingMoney)
    {
        transport.SendToPeer(peerId, MakePacket(PacketType.BuyGrant, writer =>
        {
            WriteString(writer, itemId, MaximumItemBytes);
            writer.Write(price);
            writer.Write(remainingMoney);
        }));
    }

    private void SendBuyRefund(int peerId, string itemId, int amount,
        int remainingMoney)
    {
        transport.SendToPeer(peerId, MakePacket(PacketType.BuyRefund, writer =>
        {
            WriteString(writer, itemId, MaximumItemBytes);
            writer.Write(amount);
            writer.Write(remainingMoney);
        }));
    }

    private void ReadClientPacket(PacketType type, BinaryReader reader)
    {
        switch (type)
        {
            case PacketType.Welcome:
                byte version = reader.ReadByte();
                if (version != ProtocolVersion)
                {
                    // A different version may have an entirely different body.
                    // Consume it before leaving so trailing-byte checks cannot
                    // replace the actionable incompatibility message.
                    reader.BaseStream.Position = reader.BaseStream.Length;
                    Leave();
                    SetStatus("LAN protocol version mismatch. Both players need the same game build.");
                    return;
                }
                int id = reader.ReadInt32();
                string map = ReadString(reader, MaximumMapBytes);
                string serverName = ReadString(reader, Cs2LanHostOptions.MaximumServerNameBytes);
                int playerLimit = reader.ReadByte();
                byte friendlyFire = reader.ReadByte();
                if (id <= 0 || !KnownMap(map) || string.IsNullOrWhiteSpace(serverName) ||
                    serverName.Length > Cs2LanHostOptions.MaxServerNameLength ||
                    playerLimit < Cs2LanHostOptions.MinPlayers || playerLimit > MaximumPlayers ||
                    friendlyFire > 1 || reader.BaseStream.Position != reader.BaseStream.Length)
                    throw new InvalidDataException("Invalid LAN welcome.");
                hostOptions = new Cs2LanHostOptions
                {
                    ServerName = serverName, PlayerLimit = playerLimit, FriendlyFire = friendlyFire != 0
                }.ValidatedCopy();
                localPeerId = id;
                welcomed = true;
                PrepareClientMap(map);
                break;
            case PacketType.Rejected:
                string rejection = ReadString(reader, MaximumReasonBytes);
                if (string.IsNullOrWhiteSpace(rejection) ||
                    reader.BaseStream.Position != reader.BaseStream.Length)
                    throw new InvalidDataException("Invalid LAN rejection.");
                Leave();
                SetStatus(rejection);
                break;
            case PacketType.Map:
                string newMap = ReadString(reader, MaximumMapBytes);
                if (!KnownMap(newMap))
                    throw new InvalidDataException("The host selected an unavailable map.");
                welcomed = false;
                PrepareClientMap(newMap);
                break;
            case PacketType.Snapshot:
                ReadSnapshot(reader);
                break;
            case PacketType.ShotFx:
                int shooter = reader.ReadInt32();
                Vector3 start = ReadVector(reader);
                Vector3 end = ReadVector(reader);
                string weapon = ReadString(reader, MaximumItemBytes);
                uint shotActionSequence = reader.ReadUInt32();
                byte shotActionValue = reader.ReadByte();
                Vector3 shotAim = ReadVector(reader);
                Cs2WorldAction shotAction = (Cs2WorldAction)shotActionValue;
                if (shooter < 0 || shooter > 1000000 ||
                    !ValidShotAction(weapon, shotAction) ||
                    shotAim.sqrMagnitude < 0.9f ||
                    shotAim.sqrMagnitude > 1.1f)
                    throw new InvalidDataException("Invalid LAN shot effect.");
                Cs2WeaponDamage.Profile effectProfile =
                    Cs2WeaponDamage.Get(weapon, false);
                int cosmeticPelletCount = reader.ReadByte();
                if (cosmeticPelletCount != (effectProfile.Pellets > 1
                        ? effectProfile.Pellets : 0) ||
                    cosmeticPelletCount > MaximumCosmeticPellets ||
                    (cosmeticPelletCount > 0 && shotAction != Cs2WorldAction.Fire))
                    throw new InvalidDataException("Invalid LAN shotgun pellet count.");
                CosmeticPellet[] cosmeticPellets =
                    new CosmeticPellet[cosmeticPelletCount];
                for (int i = 0; i < cosmeticPelletCount; i++)
                {
                    CosmeticPellet pellet = new CosmeticPellet
                    {
                        End = ReadVector(reader),
                        Normal = ReadVector(reader),
                        Incoming = ReadVector(reader),
                        Flags = reader.ReadByte()
                    };
                    bool impact = (pellet.Flags & 1) != 0;
                    if (pellet.Flags > 3 ||
                        (!impact && (pellet.Flags != 0 ||
                            pellet.Normal.sqrMagnitude > 0.001f ||
                            pellet.Incoming.sqrMagnitude > 0.001f)) ||
                        (impact && (pellet.Normal.sqrMagnitude < 0.5f ||
                            pellet.Normal.sqrMagnitude > 1.1f ||
                            pellet.Incoming.sqrMagnitude < 0.9f ||
                            pellet.Incoming.sqrMagnitude > 1.1f)) ||
                        (pellet.End - start).sqrMagnitude >
                            (effectProfile.RangeMeters + 2f) *
                            (effectProfile.RangeMeters + 2f))
                        throw new InvalidDataException("Invalid LAN shotgun pellet.");
                    cosmeticPellets[i] = pellet;
                }
                if (reader.BaseStream.Position != reader.BaseStream.Length)
                    throw new InvalidDataException("Invalid LAN shot effect length.");
                if (ready && shooter != localPeerId)
                {
                    RemoteAvatar avatar = FindAvatar(shooter);
                    if (avatar != null && avatar.Bot != null)
                    {
                        avatar.Bot.SetPresentedWeapon(weapon);
                        avatar.HasImmediateShotAim = true;
                        avatar.ImmediateShotActionSequence = shotActionSequence;
                        avatar.ImmediateShotYaw = Mathf.Atan2(shotAim.x,
                            shotAim.z) * Mathf.Rad2Deg;
                        avatar.ImmediateShotPitch = -Mathf.Asin(Mathf.Clamp(
                            shotAim.y, -1f, 1f)) * Mathf.Rad2Deg;
                        if (avatar.FrameCount > 0)
                        {
                            Cs2LanPlayerState latest = ChronologicalFrame(
                                avatar, avatar.FrameCount - 1).State;
                            avatar.Bot.PresentLanPose(
                                latest.VelocityUnitsPerSecond *
                                    AvatarVelocityWeight(Time.time -
                                        latestSnapshotReceivedTime),
                                avatar.ImmediateShotYaw,
                                avatar.ImmediateShotPitch, latest.Crouched,
                                latest.Airborne, avatarPresentationTime,
                                false);
                        }
                        if (shotAction == Cs2WorldAction.Fire)
                            avatar.Bot.PresentLanShot(shotActionSequence);
                        else avatar.Bot.PresentLanMeleeAttack(shotAction,
                            shotActionSequence);
                        // Shot FX is handled in Update, before the avatar's
                        // LateUpdate pose. Refresh the new mount before reading
                        // its muzzle, especially when the shot switches weapons.
                        avatar.Bot.RefreshWorldPoseForImmediateEffect();
                    }
                    Transform muzzle = avatar != null && avatar.Bot != null
                        ? avatar.Bot.MuzzleTransform : null;
                    Vector3 direction = shotAim.normalized;
                    Vector3 visualMuzzle = muzzle != null ? muzzle.position : start;
                    Vector3 right = Vector3.Cross(Vector3.up, direction).normalized;
                    if (right.sqrMagnitude < 0.01f) right = Vector3.right;
                    if (shotAction == Cs2WorldAction.Fire)
                    {
                        Cs2ShotEffects.PlayMuzzle(muzzle, visualMuzzle,
                            direction, weapon, false);
                        Cs2ShotEffects.PlayGunshot(visualMuzzle, weapon, false);
                        Cs2ShotEffects.PlayCasing(visualMuzzle, direction,
                            right, weapon, false);
                        if (cosmeticPelletCount == 0)
                            Cs2ShotEffects.PlayTracer(visualMuzzle, end, weapon);
                        else
                            for (int i = 0; i < cosmeticPelletCount; i++)
                            {
                                Cs2ShotEffects.PlayTracer(visualMuzzle,
                                    cosmeticPellets[i].End, weapon);
                                if ((cosmeticPellets[i].Flags & 1) != 0)
                                    PlayRemotePelletImpact(cosmeticPellets[i]);
                            }
                    }
                }
                break;
            case PacketType.ShotConfirm:
                uint confirmedSequence = reader.ReadUInt32();
                string confirmedWeapon = ReadString(reader, MaximumItemBytes);
                int confirmedCount = reader.ReadByte();
                Cs2WeaponCatalog.WeaponInfo confirmedWeaponInfo;
                if (confirmedSequence == 0 || confirmedCount < 1 ||
                    confirmedCount > MaximumShotConfirmImpacts ||
                    !Cs2WeaponCatalog.TryGet(confirmedWeapon,
                        out confirmedWeaponInfo))
                    throw new InvalidDataException("Invalid LAN shot confirmation.");
                // Decode and validate the whole packet before presenting any
                // effect, so a truncated packet cannot play a partial hit.
                Cs2LanHitConfirmation[] confirmations =
                    new Cs2LanHitConfirmation[confirmedCount];
                int[] confirmedVictimIds = new int[confirmedCount];
                for (int i = 0; i < confirmedCount; i++)
                {
                    int victimId = reader.ReadInt32();
                    int pelletIndex = reader.ReadByte();
                    int impactIndex = reader.ReadByte();
                    Vector3 point = ReadVector(reader);
                    Vector3 normal = ReadVector(reader);
                    Vector3 incoming = ReadVector(reader);
                    int healthDamage = reader.ReadInt32();
                    int armorDamage = reader.ReadInt32();
                    byte flags = reader.ReadByte();
                    if (victimId < 0 || victimId > 1000000 ||
                        pelletIndex > 31 || impactIndex > 63 ||
                        healthDamage < 0 || healthDamage > 1000 ||
                        armorDamage < 0 || armorDamage > 1000 ||
                        flags > 15 || normal.sqrMagnitude > 1.1f ||
                        incoming.sqrMagnitude > 1.1f)
                        throw new InvalidDataException("Invalid LAN confirmed impact.");
                    confirmedVictimIds[i] = victimId;
                    confirmations[i] = new Cs2LanHitConfirmation
                    {
                        InputSequence = confirmedSequence,
                        PelletIndex = pelletIndex,
                        ImpactIndex = impactIndex,
                        WeaponId = confirmedWeapon,
                        Point = point,
                        Normal = normal,
                        IncomingDirection = incoming,
                        HealthDamage = healthDamage,
                        ArmorDamage = armorDamage,
                        Headshot = (flags & 1) != 0,
                        HelmetProtected = (flags & 2) != 0,
                        WasArmored = (flags & 4) != 0,
                        Killed = (flags & 8) != 0
                    };
                }
                if (reader.BaseStream.Position != reader.BaseStream.Length)
                    throw new InvalidDataException("Invalid LAN shot confirmation length.");
                if (ready && match != null)
                {
                    Cs2HitFeedback feedback = match.GetComponent<Cs2HitFeedback>();
                    if (feedback != null)
                        for (int i = 0; i < confirmedCount; i++)
                        {
                            RemoteAvatar victimAvatar =
                                FindAvatar(confirmedVictimIds[i]);
                            if (victimAvatar == null || victimAvatar.Bot == null)
                                continue;
                            Cs2LanHitConfirmation confirmation =
                                confirmations[i];
                            confirmation.Attacker = match.PlayerBody;
                            confirmation.Victim = victimAvatar.Bot.Body;
                            feedback.PresentLanConfirmed(confirmation);
                        }
                }
                break;
            case PacketType.BuyGrant:
                string item = ReadString(reader, MaximumItemBytes);
                int cost = reader.ReadInt32();
                int money = reader.ReadInt32();
                if (cost < 0 || cost > Cs2LocalMatch.MaxMoney ||
                    money < 0 || money > Cs2LocalMatch.MaxMoney)
                    throw new InvalidDataException("Invalid LAN buy grant.");
                if (ready && ui != null && ui.Inventory != null)
                    ui.Inventory.ApplyLanPurchase(item, cost, money);
                break;
            case PacketType.BuyRefund:
                string refundedItem = ReadString(reader, MaximumItemBytes);
                int refundAmount = reader.ReadInt32();
                int refundMoney = reader.ReadInt32();
                if (refundAmount < 0 || refundAmount > Cs2LocalMatch.MaxMoney ||
                    refundMoney < 0 || refundMoney > Cs2LocalMatch.MaxMoney)
                    throw new InvalidDataException("Invalid LAN buy refund.");
                if (ready && ui != null && ui.Inventory != null)
                    ui.Inventory.ApplyLanRefund(refundedItem, refundAmount,
                        refundMoney);
                break;
            case PacketType.DonationGrant:
                string donationItem = ReadString(reader, MaximumItemBytes);
                int donationCost = reader.ReadInt32();
                int moneyAfterDonation = reader.ReadInt32();
                int knownPrice;
                if (!Cs2BuyMenu.TryGetItemPrice(donationItem,
                    out knownPrice) || donationCost != knownPrice ||
                    moneyAfterDonation < 0 ||
                    moneyAfterDonation > Cs2LocalMatch.MaxMoney)
                    throw new InvalidDataException("Invalid LAN donation grant.");
                if (ready && ui != null && ui.Inventory != null)
                    ui.Inventory.ApplyLanDonation(donationItem,
                        donationCost, moneyAfterDonation);
                break;
            case PacketType.EquipmentDrop:
                Vector3 equipmentPosition = ReadVector(reader);
                string equipmentItem = ReadString(reader, MaximumItemBytes);
                int equipmentDropId = reader.ReadInt32();
                bool equipmentRequireUse = reader.ReadBoolean();
                int equipmentDonorId = reader.ReadInt32();
                Cs2WeaponCatalog.WeaponInfo equipmentWeapon;
                if (!Finite(equipmentPosition) ||
                    !Cs2WeaponCatalog.TryGet(equipmentItem,
                        out equipmentWeapon) ||
                    equipmentDropId <= 0 || equipmentDonorId < -1 ||
                    equipmentDonorId > 1000000 ||
                    equipmentWeapon.Slot ==
                        FirstPersonViewmodel.WeaponSlot.Melee)
                    throw new InvalidDataException("Invalid LAN equipment drop.");
                if (ready) Cs2DroppedEquipment.SpawnMany(equipmentPosition,
                    new[] { equipmentItem }, equipmentDropId,
                    equipmentRequireUse, equipmentDonorId);
                break;
            case PacketType.DeathEquipment:
                int deceasedId = reader.ReadInt32();
                Vector3 dropPosition = ReadVector(reader);
                int firstDeathDropId = reader.ReadInt32();
                int dropCount = reader.ReadByte();
                if (deceasedId < 0 || deceasedId > 1000000 ||
                    dropCount < 1 || dropCount > MaximumDeathEquipmentItems ||
                    firstDeathDropId <= 0 ||
                    firstDeathDropId > int.MaxValue - dropCount)
                    throw new InvalidDataException("Invalid LAN death equipment.");
                List<string> dropItems = new List<string>(dropCount);
                for (int i = 0; i < dropCount; i++)
                {
                    string dropItem = ReadString(reader, MaximumItemBytes);
                    if (string.IsNullOrEmpty(dropItem))
                        throw new InvalidDataException("Invalid LAN death item.");
                    dropItems.Add(dropItem);
                }
                if (ready)
                {
                    RemoteAvatar deceased = FindAvatar(deceasedId);
                    if (deceased != null && deceased.Bot != null)
                        deceased.Bot.PresentLanVitals(0,
                            deceased.Bot.Body.Armor,
                            deceased.Bot.Body.HasHelmet);
                    Cs2DroppedEquipment.SpawnMany(dropPosition, dropItems,
                        firstDeathDropId);
                }
                break;
            case PacketType.PickupConsumed:
                int consumedDropId = reader.ReadInt32();
                if (consumedDropId <= 0)
                    throw new InvalidDataException("Invalid LAN consumed drop.");
                if (ready) Cs2DroppedEquipment.ConsumeById(consumedDropId);
                break;
            case PacketType.PickupGrant:
                string pickedUpItem = ReadString(reader, MaximumItemBytes);
                int grantedDropId = reader.ReadInt32();
                Cs2WeaponCatalog.WeaponInfo pickedUpWeapon;
                if (grantedDropId <= 0 ||
                    !Cs2WeaponCatalog.TryGet(pickedUpItem,
                        out pickedUpWeapon) ||
                    pickedUpWeapon.Slot ==
                        FirstPersonViewmodel.WeaponSlot.Melee)
                    throw new InvalidDataException("Invalid LAN pickup grant.");
                if (ready && ui != null && ui.Inventory != null)
                    ui.Inventory.ApplyLanPickup(pickedUpItem);
                break;
            case PacketType.WeaponDropGrant:
                string droppedWeapon = ReadString(reader, MaximumItemBytes);
                Cs2WeaponCatalog.WeaponInfo droppedWeaponInfo;
                if (!Cs2WeaponCatalog.TryGet(droppedWeapon,
                    out droppedWeaponInfo) ||
                    droppedWeaponInfo.Slot ==
                        FirstPersonViewmodel.WeaponSlot.Melee)
                    throw new InvalidDataException("Invalid LAN weapon drop grant.");
                if (ready && ui != null && ui.Inventory != null)
                    ui.Inventory.ApplyLanDrop(droppedWeapon);
                break;
            case PacketType.GrenadeSpawn:
                int throwerId = reader.ReadInt32();
                string replicatedGrenade = ReadString(reader, MaximumItemBytes);
                Vector3 replicatedSpawn = ReadVector(reader);
                Vector3 replicatedVelocity = ReadVector(reader);
                uint replicatedThrowSequence = reader.ReadUInt32();
                if (throwerId < 0 || throwerId > 1000000 ||
                    !ValidGrenadeThrow(replicatedGrenade, replicatedSpawn,
                        replicatedVelocity))
                    throw new InvalidDataException("Invalid LAN grenade spawn.");
                if (ready)
                {
                    RemoteAvatar throwerAvatar = FindAvatar(throwerId);
                    Transform thrower = throwerId == localPeerId && match != null
                        ? match.transform : throwerAvatar != null &&
                            throwerAvatar.Bot != null
                            ? throwerAvatar.Bot.transform : null;
                    if (throwerAvatar != null && throwerAvatar.Bot != null)
                        throwerAvatar.Bot.PresentLanGrenadeRelease(
                            replicatedGrenade, replicatedThrowSequence);
                    Cs2GrenadeProjectile.SpawnLanReplica(replicatedGrenade,
                        replicatedSpawn, replicatedVelocity, thrower);
                }
                break;
            case PacketType.Kill:
                string attacker = ReadString(reader, MaximumNameBytes);
                string victim = ReadString(reader, MaximumNameBytes);
                string killWeaponId = ReadString(reader, MaximumItemBytes);
                Cs2MatchTeam attackerTeam = ReadTeam(reader);
                Cs2MatchTeam victimTeam = ReadTeam(reader);
                bool headshot = reader.ReadBoolean();
                bool penetrated = reader.ReadBoolean();
                bool throughSmoke = reader.ReadBoolean();
                if (string.IsNullOrEmpty(victim))
                    throw new InvalidDataException("Invalid LAN kill notice.");
                if (ready && ui != null && ui.MatchOverlays != null)
                {
                    bool localAttacker = IsLocalName(attacker);
                    bool localVictim = IsLocalName(victim);
                    ui.MatchOverlays.AddKill(localAttacker ? "YOU" : attacker,
                        localVictim ? "YOU" : victim,
                        Cs2LocalMatch.WeaponIcon(killWeaponId),
                        attackerTeam, victimTeam, headshot,
                        localAttacker || localVictim,
                        penetrated, throughSmoke);
                }
                break;
            case PacketType.RoundResult:
                Cs2MatchTeam winner = ReadTeam(reader);
                string reason = ReadString(reader, MaximumReasonBytes);
                if (ready && ui != null && ui.MatchOverlays != null)
                    ui.MatchOverlays.ShowRoundWin(winner, reason);
                break;
            default:
                throw new InvalidDataException("Unexpected host packet type.");
        }
    }

    private void PrepareClientMap(string map)
    {
        hostMap = map;
        ready = false;
        latestStates.Clear();
        ClearRemoteAvatars();
        lastSnapshotRound = int.MinValue;
        lastSnapshotSequence = 0;
        latestSnapshotHostTime = 0f;
        latestSnapshotReceivedTime = 0f;
        avatarPresentationTime = 0f;
        avatarPresentationClockStarted = false;
        if (CurrentMap() != map)
        {
            SetStatus("Loading host map " + map + "...");
            if (!Cs2SceneFlow.ChangeSessionMap(map))
                SetStatus("Could not load host map " + map + ".");
        }
        else SendReady();
    }

    private void ReadSnapshot(BinaryReader reader)
    {
        uint sequence = reader.ReadUInt32();
        float hostTime = ReadFiniteFloat(reader);
        int round = reader.ReadInt32();
        bool hostRunning = reader.ReadBoolean();
        byte phaseValue = reader.ReadByte();
        if (phaseValue > (byte)Cs2RoundPhase.RoundOver)
            throw new InvalidDataException("Invalid LAN round phase.");
        Cs2RoundPhase phase = (Cs2RoundPhase)phaseValue;
        float seconds = ReadFiniteFloat(reader);
        int ctScore = reader.ReadInt32();
        int tScore = reader.ReadInt32();
        int count = reader.ReadByte();
        if (sequence == 0 || hostTime < 0f || round < -1 || round > 1000000 ||
            seconds < 0f || seconds > 1000f ||
            ctScore < 0 || tScore < 0 || ctScore > 1000000 || tScore > 1000000 ||
            count < 1 || count > MaximumPlayers)
            throw new InvalidDataException("Invalid LAN snapshot header.");

        snapshotStates.Clear();
        snapshotIds.Clear();
        for (int i = 0; i < count; i++)
        {
            Cs2LanPlayerState state = ReadState(reader);
            if (!snapshotIds.Add(state.Id))
                throw new InvalidDataException("Duplicate LAN player.");
            if (state.ActionStartTime > hostTime + 0.1f)
                throw new InvalidDataException("Invalid LAN action time.");
            snapshotStates.Add(state);
        }
        // TCP preserves order in a connection, but an already queued snapshot
        // may still arrive after a scene or round transition. Never rewind a pose.
        if (sequence <= lastSnapshotSequence ||
            hostTime < latestSnapshotHostTime) return;
        if (!ready || match == null) return;
        Cs2LanPlayerState self = default(Cs2LanPlayerState);
        bool foundSelf = false;
        foreach (Cs2LanPlayerState state in snapshotStates)
            if (state.Id == localPeerId) { self = state; foundSelf = true; break; }
        if (!foundSelf) return;

        if (avatarPresentationClockStarted)
            avatarPresentationTime = RebaseAvatarPresentationClock(
                avatarPresentationTime, latestSnapshotHostTime, hostTime);
        lastSnapshotSequence = sequence;
        latestSnapshotHostTime = hostTime;
        latestSnapshotReceivedTime = Time.time;
        if (!avatarPresentationClockStarted)
        {
            avatarPresentationTime = Mathf.Max(0f,
                hostTime - AvatarPresentationDelay);
            avatarPresentationClockStarted = true;
        }

        match.ApplyLanClientState(round, hostRunning, phase, seconds,
            ctScore, tScore, self.Team, self.Position, self.Health,
            self.Armor, self.HasHelmet, self.Money);
        bool newRound = round != lastSnapshotRound;
        lastSnapshotRound = round;
        ReconcileRemoteAvatars(snapshotStates, round, newRound, hostTime);
        bool playerStatusChanged = latestStates.Count != snapshotStates.Count;
        for (int i = 0; i < snapshotStates.Count && !playerStatusChanged; i++)
        {
            Cs2LanPlayerState previous = latestStates[i];
            Cs2LanPlayerState current = snapshotStates[i];
            playerStatusChanged = previous.Id != current.Id ||
                previous.Team != current.Team ||
                (previous.Health > 0) != (current.Health > 0);
        }
        latestStates.Clear();
        latestStates.AddRange(snapshotStates);
        if (newRound || playerStatusChanged)
        {
            scoreboardClock = 0f;
            PublishClientScoreboard();
        }
    }

    private void ReconcileRemoteAvatars(List<Cs2LanPlayerState> states,
        int round, bool newRound, float hostTime)
    {
        presentAvatarIds.Clear();
        foreach (Cs2LanPlayerState state in states)
        {
            // The host keeps spectators in snapshots for the scoreboard, but
            // disables their world avatars. Match that visibility here.
            if (state.Id == localPeerId ||
                state.Team == Cs2MatchTeam.Neutral) continue;
            presentAvatarIds.Add(state.Id);
            RemoteAvatar avatar = FindAvatar(state.Id);
            if (avatar == null)
            {
                string weapon = string.IsNullOrEmpty(state.WeaponId)
                    ? "weapon_glock" : state.WeaponId;
                Cs2Bot bot = Cs2Bot.Create(state.Name, state.Team, weapon, null);
                bot.SuppressDeathWeaponDrop = true;
                bot.Spawn(state.Position, Quaternion.Euler(0f, state.Yaw, 0f),
                    state.Team);
                bot.SetCombatActive(false);
                avatar = new RemoteAvatar { Id = state.Id, Bot = bot,
                    Round = round, Team = state.Team };
                remoteAvatars.Add(avatar);
            }
            else if (newRound || avatar.Team != state.Team || avatar.Round != round)
            {
                avatar.Bot.Spawn(state.Position,
                    Quaternion.Euler(0f, state.Yaw, 0f), state.Team);
                avatar.Bot.SetCombatActive(false);
                avatar.Round = round;
                avatar.Team = state.Team;
                avatar.LatestFrame = -1;
                avatar.FrameCount = 0;
                avatar.HasImmediateShotAim = false;
            }
            PushAvatarFrame(avatar, state, hostTime);
        }
        for (int i = remoteAvatars.Count - 1; i >= 0; i--)
        {
            RemoteAvatar avatar = remoteAvatars[i];
            if (presentAvatarIds.Contains(avatar.Id)) continue;
            if (avatar.Bot != null)
            {
                avatar.Bot.gameObject.SetActive(false);
                Destroy(avatar.Bot.gameObject);
            }
            remoteAvatars.RemoveAt(i);
        }
    }

    private static void PushAvatarFrame(RemoteAvatar avatar,
        Cs2LanPlayerState state, float hostTime)
    {
        if (avatar.FrameCount > 0)
        {
            PoseFrame latest = avatar.Frames[avatar.LatestFrame];
            if (hostTime <= latest.HostTime) return;
            if (hostTime - latest.HostTime > AvatarHistoryResetSeconds ||
                (state.Position - latest.State.Position).sqrMagnitude > 2.5f * 2.5f ||
                (latest.State.Health <= 0 && state.Health > 0))
            {
                avatar.LatestFrame = -1;
                avatar.FrameCount = 0;
            }
        }
        avatar.LatestFrame = (avatar.LatestFrame + 1) % AvatarPoseHistory;
        avatar.Frames[avatar.LatestFrame] = new PoseFrame
        {
            HostTime = hostTime,
            State = state
        };
        avatar.FrameCount = Mathf.Min(AvatarPoseHistory, avatar.FrameCount + 1);
    }

    private static PoseFrame ChronologicalFrame(RemoteAvatar avatar, int index)
    {
        int slot = (avatar.LatestFrame - avatar.FrameCount + 1 + index +
            AvatarPoseHistory) % AvatarPoseHistory;
        return avatar.Frames[slot];
    }

    private static Cs2LanPlayerState EvaluateAvatarFrame(RemoteAvatar avatar,
        float presentationTime, out Vector3 position, out Vector3 velocity,
        out float aimYaw, out float aimPitch)
    {
        PoseFrame previous = ChronologicalFrame(avatar, 0);
        for (int i = 1; i < avatar.FrameCount; i++)
        {
            PoseFrame next = ChronologicalFrame(avatar, i);
            if (presentationTime < next.HostTime)
            {
                float blend = Mathf.InverseLerp(previous.HostTime,
                    next.HostTime, presentationTime);
                position = Vector3.Lerp(previous.State.Position,
                    next.State.Position, blend);
                velocity = Vector3.Lerp(previous.State.VelocityUnitsPerSecond,
                    next.State.VelocityUnitsPerSecond, blend);
                aimYaw = Mathf.LerpAngle(previous.State.Yaw,
                    next.State.Yaw, blend);
                aimPitch = Mathf.LerpAngle(previous.State.AimPitchDegrees,
                    next.State.AimPitchDegrees, blend);
                Cs2LanPlayerState selected = previous.State;
                // Position and aim are interpolated through this interval.
                // Change discrete stance near the transition as well, so a
                // rising character does not keep its grounded run pose until
                // the exact next snapshot boundary.
                if (previous.State.Airborne != next.State.Airborne)
                {
                    float airborneThreshold = next.State.Airborne &&
                        next.State.Position.y > previous.State.Position.y + 0.02f
                        ? 0.15f : previous.State.Airborne ? 0.85f : 0.5f;
                    if (blend >= airborneThreshold)
                        selected.Airborne = next.State.Airborne;
                }
                if (blend >= 0.5f)
                {
                    selected.Crouched = next.State.Crouched;
                    selected.GrenadeBits = next.State.GrenadeBits;
                }
                // Actions include a host start timestamp. Advance weapon and
                // action together when that timestamp enters the visual
                // timeline, instead of waiting for the next frame boundary.
                if (next.State.ActionSequence > previous.State.ActionSequence &&
                    presentationTime >= next.State.ActionStartTime)
                {
                    selected.WeaponId = next.State.WeaponId;
                    selected.Action = next.State.Action;
                    selected.ActionSequence = next.State.ActionSequence;
                    selected.ActionStartTime = next.State.ActionStartTime;
                    selected.GrenadeBits = next.State.GrenadeBits;
                }
                return selected;
            }
            previous = next;
        }
        position = previous.State.Position;
        velocity = previous.State.VelocityUnitsPerSecond;
        aimYaw = previous.State.Yaw;
        aimPitch = previous.State.AimPitchDegrees;
        // A short missing packet should not freeze a running player. Use the
        // last approved velocity for at most one render interval beyond the
        // newest host frame; never extrapolate an unbounded network stall.
        float ahead = Mathf.Clamp(presentationTime - previous.HostTime, 0f,
            AvatarMaximumExtrapolation);
        position += velocity * (ahead * FirstPersonViewer.MetersPerSourceUnit);
        return previous.State;
    }

    private static float RebaseAvatarPresentationClock(float current,
        float previousHostTime, float newestHostTime)
    {
        // A long packet stall discards every remote pose history. Once the
        // fresh frame is displayed, a stale global playhead would hold it
        // motionless while its 1.5x clock slowly caught up. Continue from the
        // new frame's timestamp without ever moving the playhead backward.
        return newestHostTime - previousHostTime > AvatarHistoryResetSeconds
            ? Mathf.Max(current, newestHostTime) : current;
    }

    private static float RemainderAfterSend(float elapsed, float interval)
    {
        // Keep sub-frame time so 50/60 FPS clients meet the requested LAN
        // cadence. Drop whole missed intervals after a hitch: a burst of old
        // movements or snapshots would only add latency to a TCP connection.
        return elapsed % interval;
    }

    private static float AdvanceAvatarPresentationClock(float current,
        float newestHostTime, float newestPacketAge, float deltaTime)
    {
        float maximum = newestHostTime + AvatarMaximumExtrapolation;
        float desired = Mathf.Min(maximum, newestHostTime +
            Mathf.Max(0f, newestPacketAge) - AvatarPresentationDelay);
        // Packet arrival jitter changes desired discontinuously. Adjust only
        // the play rate, so an already displayed pose never jumps or rewinds.
        float rate = Mathf.Clamp(1f + (desired - current) * 4f,
            1f - AvatarClockCorrection, 1f + AvatarClockCorrection);
        return Mathf.Min(maximum,
            current + Mathf.Max(0f, deltaTime) * rate);
    }

    private void InterpolateRemoteAvatars()
    {
        if (!avatarPresentationClockStarted) return;
        avatarPresentationTime = AdvanceAvatarPresentationClock(
            avatarPresentationTime, latestSnapshotHostTime,
            Time.time - latestSnapshotReceivedTime, Time.deltaTime);
        float presentationTime = avatarPresentationTime;
        float velocityWeight = AvatarVelocityWeight(Time.time -
            latestSnapshotReceivedTime);
        foreach (RemoteAvatar avatar in remoteAvatars)
        {
            if (avatar.Bot == null || avatar.FrameCount == 0) continue;
            // An authoritative death event can arrive before the delayed
            // snapshot cursor reaches that death. Keep its ragdoll fixed until
            // ReconcileRemoteAvatars calls Spawn for the next round.
            if (avatar.Bot.Body == null || !avatar.Bot.Body.IsAlive) continue;
            Cs2LanPlayerState state = EvaluateAvatarFrame(avatar,
                presentationTime, out Vector3 position, out Vector3 velocity,
                out float aimYaw, out float aimPitch);
            velocity *= velocityWeight;
            avatar.Bot.OverheadGrenadeBits = state.GrenadeBits;
            avatar.Bot.transform.position = position;
            avatar.Bot.PresentLanBufferedWeapon(state.WeaponId,
                state.ActionSequence);
            if (avatar.HasImmediateShotAim)
            {
                if (state.ActionSequence >=
                    avatar.ImmediateShotActionSequence)
                    avatar.HasImmediateShotAim = false;
                else
                {
                    aimYaw = avatar.ImmediateShotYaw;
                    aimPitch = avatar.ImmediateShotPitch;
                }
            }
            avatar.Bot.PresentLanPose(velocity, aimYaw, aimPitch,
                state.Crouched, state.Airborne, presentationTime, false);
            avatar.Bot.PresentLanAction(state.Action, state.ActionSequence,
                Mathf.Max(0f, presentationTime - state.ActionStartTime));
            avatar.Bot.PresentLanVitals(state.Health, state.Armor,
                state.HasHelmet);
        }
    }

    private static float AvatarVelocityWeight(float packetAge)
    {
        return 1f - Mathf.SmoothStep(0f, 1f,
            Mathf.InverseLerp(AvatarVelocityFadeStart,
                AvatarVelocityFadeEnd, Mathf.Max(0f, packetAge)));
    }

    private void PublishClientScoreboard()
    {
        if (ui == null || latestStates.Count == 0 || match == null) return;
        Cs2ScoreboardData data = new Cs2ScoreboardData
        {
            Mode = "LAN MATCH",
            Map = CurrentMap(),
            ElapsedTime = match.ClockText,
            CounterTerroristScore = match.CounterTerroristScore,
            TerroristScore = match.TerroristScore
        };
        foreach (Cs2LanPlayerState state in latestStates)
        {
            data.Players.Add(new Cs2ScoreboardPlayer
            {
                Name = state.Name,
                Team = state.Team == Cs2MatchTeam.CounterTerrorists
                    ? Cs2ScoreboardTeam.CounterTerrorists
                    : state.Team == Cs2MatchTeam.Terrorists
                        ? Cs2ScoreboardTeam.Terrorists : Cs2ScoreboardTeam.Spectator,
                IsLocalPlayer = state.Id == localPeerId,
                IsAlive = state.Health > 0,
                Money = state.Money,
                Kills = state.Kills,
                Deaths = state.Deaths,
                Assists = 0
            });
        }
        ui.SetScoreboardData(data);
    }

    private void OnTeamSelected(bool counterTerrorist)
    {
        if (!joining || !ready || transport == null) return;
        Cs2MatchTeam team = counterTerrorist
            ? Cs2MatchTeam.CounterTerrorists : Cs2MatchTeam.Terrorists;
        transport.SendToServer(MakePacket(PacketType.Team,
            writer => writer.Write((byte)team)));
    }

    private void OnSpectateRequested()
    {
        if (!joining || !ready || transport == null) return;
        transport.SendToServer(MakePacket(PacketType.Team,
            writer => writer.Write((byte)Cs2MatchTeam.Neutral)));
    }

    private void OnShotResolved(Cs2ShotReport shot)
    {
        if (!hosting || transport == null || shot.Attacker == null ||
            string.IsNullOrEmpty(shot.WeaponId))
        {
            ClearPendingShotImpacts();
            return;
        }
        int shooter = shot.Attacker == match.PlayerBody ? 0 : -1;
        uint actionSequence = shooter == 0
            ? match.GetLanHostPlayerState().ActionSequence : 0;
        if (shooter < 0)
        {
            for (int i = 0; i < match.LanPlayerCount; i++)
            {
                Cs2LanPlayerState player = match.GetLanPlayerState(i);
                if (match.GetLanPlayerBody(player.Id) == shot.Attacker)
                {
                    shooter = player.Id;
                    actionSequence = player.ActionSequence;
                    break;
                }
            }
        }
        if (shooter < 0)
        {
            ClearPendingShotImpacts();
            return;
        }
        CosmeticPellet[] cosmeticPellets = BuildCosmeticPellets(shot);
        byte[] packet = MakePacket(PacketType.ShotFx, writer =>
        {
            writer.Write(shooter);
            WriteVector(writer, shot.Origin);
            WriteVector(writer, shot.FirstPelletEnd);
            WriteString(writer, shot.WeaponId, MaximumItemBytes);
            writer.Write(actionSequence);
            writer.Write((byte)(shot.WeaponId == "weapon_knife"
                ? shot.SecondaryAction ? Cs2WorldAction.KnifeHeavyAttack :
                    Cs2WorldAction.KnifeAttack : Cs2WorldAction.Fire));
            WriteVector(writer, shot.AimDirection);
            writer.Write((byte)cosmeticPellets.Length);
            for (int i = 0; i < cosmeticPellets.Length; i++)
            {
                WriteVector(writer, cosmeticPellets[i].End);
                WriteVector(writer, cosmeticPellets[i].Normal);
                WriteVector(writer, cosmeticPellets[i].Incoming);
                writer.Write(cosmeticPellets[i].Flags);
            }
        });
        foreach (int peerId in readyPeers)
            transport.SendToPeer(peerId, packet);
        if (shooter > 0 && shot.InputSequence != 0 &&
            readyPeers.Contains(shooter) &&
            pendingImpactShotId == shot.ShotId)
        {
            int count = 0;
            for (int i = 0; i < pendingShotImpacts.Count; i++)
                if (LanVictimId(pendingShotImpacts[i].Victim) >= 0)
                    count++;
            if (count > 0)
            {
                byte[] confirmation = MakePacket(PacketType.ShotConfirm,
                    writer =>
                    {
                        writer.Write(shot.InputSequence);
                        WriteString(writer, shot.WeaponId,
                            MaximumItemBytes);
                        writer.Write((byte)count);
                        for (int i = 0; i < pendingShotImpacts.Count; i++)
                        {
                            Cs2ShotImpactReport hit = pendingShotImpacts[i];
                            int victimId = LanVictimId(hit.Victim);
                            if (victimId < 0) continue;
                            writer.Write(victimId);
                            writer.Write((byte)hit.PelletIndex);
                            writer.Write((byte)hit.ImpactIndex);
                            WriteVector(writer, hit.Point);
                            WriteVector(writer, hit.Normal);
                            WriteVector(writer, hit.IncomingDirection);
                            writer.Write(hit.HealthDamage);
                            writer.Write(hit.ArmorDamage);
                            byte flags = (byte)((hit.Headshot ? 1 : 0) |
                                (hit.Damage.HelmetProtected ? 2 : 0) |
                                (hit.Damage.WasArmored ? 4 : 0) |
                                (hit.Damage.Killed ? 8 : 0));
                            writer.Write(flags);
                        }
                    });
                transport.SendToPeer(shooter, confirmation);
            }
        }
        ClearPendingShotImpacts();
    }

    private void OnShotImpactResolved(Cs2ShotImpactReport impact)
    {
        if (!hosting || impact.ShotId == 0) return;
        if (pendingImpactShotId != impact.ShotId)
        {
            ClearPendingShotImpacts();
            pendingImpactShotId = impact.ShotId;
        }
        if (!impact.Exit && impact.PelletIndex >= 0 &&
            impact.PelletIndex < MaximumCosmeticPellets &&
            !pendingPelletHasImpact[impact.PelletIndex])
        {
            pendingPelletImpacts[impact.PelletIndex] = impact;
            pendingPelletHasImpact[impact.PelletIndex] = true;
        }
        if (impact.Exit || !impact.Damage.Applied ||
            impact.Victim == null ||
            pendingShotImpacts.Count >= MaximumShotConfirmImpacts) return;
        pendingShotImpacts.Add(impact);
    }

    private void ClearPendingShotImpacts()
    {
        pendingShotImpacts.Clear();
        Array.Clear(pendingPelletHasImpact, 0, pendingPelletHasImpact.Length);
        pendingImpactShotId = 0;
    }

    private CosmeticPellet[] BuildCosmeticPellets(Cs2ShotReport shot)
    {
        Cs2WeaponDamage.Profile profile = Cs2WeaponDamage.Get(shot.WeaponId, false);
        if (profile.Pellets <= 1) return new CosmeticPellet[0];
        int count = Mathf.Min(MaximumCosmeticPellets,
            Mathf.Min(profile.Pellets, shot.PlannedPelletCount));
        CosmeticPellet[] result = new CosmeticPellet[count];
        Vector3[] directions = new Vector3[count];
        Cs2RecoilWeapon recoil;
        if (Cs2WeaponRecoilTable.TryGet(shot.WeaponId, out recoil))
        {
            Vector3 shotUp = Vector3.up;
            if (Vector3.Cross(shotUp, shot.AimDirection).sqrMagnitude < 0.0001f)
                shotUp = Vector3.forward;
            Vector3 punched = Cs2SprayBook.ApplyAimPunch(shot.AimDirection,
                shotUp, shot.Accuracy.AimPunchDegrees.x,
                shot.Accuracy.AimPunchDegrees.y);
            Vector3 right = Vector3.Cross(shotUp, punched);
            if (right.sqrMagnitude < 0.0001f)
                right = Vector3.Cross(Vector3.forward, punched);
            right.Normalize();
            Vector3 coneUp = Vector3.Cross(punched, right).normalized;
            Cs2UniformRandom random = new Cs2UniformRandom();
            random.SetSeed(shot.SpreadSeed);
            for (int i = 0; i < count; i++)
            {
                float theta0 = random.RandomFloat(0f, Mathf.PI * 2f);
                float radius0 = random.RandomFloat(0f, 1f);
                float theta1 = random.RandomFloat(0f, Mathf.PI * 2f);
                float radius1 = random.RandomFloat(0f, 1f);
                float x = radius0 * Mathf.Cos(theta0) * shot.Accuracy.Inaccuracy +
                    radius1 * Mathf.Cos(theta1) * shot.Accuracy.Spread;
                float y = radius0 * Mathf.Sin(theta0) * shot.Accuracy.Inaccuracy +
                    radius1 * Mathf.Sin(theta1) * shot.Accuracy.Spread;
                directions[i] = (punched + right * x + coneUp * y).normalized;
            }
        }
        else
            for (int i = 0; i < count; i++)
                directions[i] = Cs2WeaponDamage.PelletDirection(
                    shot.AimDirection, Vector3.up, profile, i);

        // The shot's actual first ray also corrects for any camera-up roll
        // that was not included in the compact shot report.
        if (count > 1 && directions[0].sqrMagnitude > 0.0001f &&
            shot.FirstPelletDirection.sqrMagnitude > 0.0001f)
        {
            Quaternion correction = Quaternion.FromToRotation(directions[0],
                shot.FirstPelletDirection);
            for (int i = 1; i < count; i++)
                directions[i] = correction * directions[i];
        }

        // The first ray's true direction and end are already in the report.
        // Other misses use the same seed and cone sample as the host trace.
        for (int i = 0; i < count; i++)
        {
            Vector3 direction = i == 0 ? shot.FirstPelletDirection : directions[i];
            result[i].End = i == 0 ? shot.FirstPelletEnd :
                shot.Origin + direction * profile.RangeMeters;
            if (pendingImpactShotId != shot.ShotId ||
                !pendingPelletHasImpact[i]) continue;
            Cs2ShotImpactReport impact = pendingPelletImpacts[i];
            result[i].End = impact.Point;
            result[i].Normal = impact.Normal.normalized;
            result[i].Incoming = impact.IncomingDirection.normalized;
            result[i].Flags = (byte)(1 | (impact.Victim != null ? 2 : 0));
        }
        return result;
    }

    private static void PlayRemotePelletImpact(CosmeticPellet pellet)
    {
        bool flesh = (pellet.Flags & 2) != 0;
        Collider selected = null;
        float bestDistance = 0.15f * 0.15f;
        Collider[] nearby = Physics.OverlapSphere(pellet.End, 0.15f,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < nearby.Length; i++)
        {
            Collider candidate = nearby[i];
            if (candidate == null || !Cs2BulletMaterials.BlocksBullets(candidate) ||
                (candidate.GetComponentInParent<Cs2Damageable>() != null) != flesh)
                continue;
            float distance = (candidate.ClosestPoint(pellet.End) - pellet.End).sqrMagnitude;
            if (distance > bestDistance) continue;
            bestDistance = distance;
            selected = candidate;
        }
        if (selected != null)
            Cs2ShotEffects.PlayImpact(pellet.End, pellet.Normal,
                pellet.Incoming, selected, flesh);
    }

    private int LanVictimId(Cs2Damageable victim)
    {
        if (victim == null || match == null) return -1;
        if (victim == match.PlayerBody) return 0;
        for (int i = 0; i < match.LanPlayerCount; i++)
        {
            Cs2LanPlayerState state = match.GetLanPlayerState(i);
            if (match.GetLanPlayerBody(state.Id) == victim)
                return state.Id;
        }
        return -1;
    }

    private void OnLanKill(Cs2LanKillEvent kill)
    {
        if (!hosting || transport == null) return;
        byte[] packet = MakePacket(PacketType.Kill, writer =>
        {
            WriteString(writer, kill.Attacker, MaximumNameBytes);
            WriteString(writer, kill.Victim, MaximumNameBytes);
            WriteString(writer, kill.WeaponId, MaximumItemBytes);
            writer.Write((byte)kill.AttackerTeam);
            writer.Write((byte)kill.VictimTeam);
            writer.Write(kill.Headshot);
            writer.Write(kill.PenetratedSurface);
            writer.Write(kill.ThroughSmoke);
        });
        foreach (int peerId in readyPeers)
            transport.SendToPeer(peerId, packet);
    }

    private void OnLanRoundResult(Cs2MatchTeam winner, string reason)
    {
        if (!hosting || transport == null) return;
        byte[] packet = MakePacket(PacketType.RoundResult, writer =>
        {
            writer.Write((byte)winner);
            WriteString(writer, reason, MaximumReasonBytes);
        });
        foreach (int peerId in readyPeers)
            transport.SendToPeer(peerId, packet);
    }

    private bool IsLocalName(string name)
    {
        foreach (Cs2LanPlayerState state in latestStates)
            if (state.Id == localPeerId)
                return string.Equals(name, state.Name, StringComparison.Ordinal);
        return false;
    }

    private void ClearRemoteAvatars()
    {
        foreach (RemoteAvatar avatar in remoteAvatars)
            if (avatar.Bot != null) Destroy(avatar.Bot.gameObject);
        remoteAvatars.Clear();
    }

    private RemoteAvatar FindAvatar(int id)
    {
        foreach (RemoteAvatar avatar in remoteAvatars)
            if (avatar.Id == id) return avatar;
        return null;
    }

    private void SetMenuSession(bool connected)
    {
        if (ui != null && ui.LanMenu != null)
            ui.LanMenu.SetSession(connected, hosting, endpoint);
        StateChanged?.Invoke();
    }

    private void SetStatus(string message)
    {
        sessionStatus = message ?? string.Empty;
        RefreshStatus();
    }

    private void OnDiscoveryChanged()
    {
        if (hosting) RefreshStatus();
    }

    private void RefreshStatus()
    {
        string warning = hosting && discovery != null ? discovery.AdvertisingError : string.Empty;
        status = string.IsNullOrEmpty(warning) ? sessionStatus
            : "Server is running but LAN discovery is unavailable. Close another local server or check " +
              "network permissions, then leave and create the server again.\n" + warning;
        if (ui != null && ui.LanMenu != null)
            ui.LanMenu.SetStatus(status);
        StateChanged?.Invoke();
    }

    private static string CurrentMap() { return SceneManager.GetActiveScene().name; }

    private static string FindHostLanAddress()
    {
        try
        {
            foreach (NetworkInterface network in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (network.OperationalStatus != OperationalStatus.Up ||
                    network.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                    continue;
                foreach (UnicastIPAddressInformation entry in
                    network.GetIPProperties().UnicastAddresses)
                {
                    IPAddress address = entry.Address;
                    if (address == null || address.AddressFamily != AddressFamily.InterNetwork)
                        continue;
                    byte[] octets = address.GetAddressBytes();
                    if (octets[0] == 10 ||
                        octets[0] == 172 && octets[1] >= 16 && octets[1] <= 31 ||
                        octets[0] == 192 && octets[1] == 168)
                        return address.ToString();
                }
            }
        }
        catch (NetworkInformationException) { }
        catch (SocketException) { }
        return IPAddress.Loopback.ToString();
    }

    private static bool KnownMap(string sceneName)
    {
        return Cs2SceneFlow.IsPlayableMap(sceneName);
    }

    private static bool ValidShotAction(string weaponId, Cs2WorldAction action)
    {
        Cs2WeaponCatalog.WeaponInfo weapon;
        if (!Cs2WeaponCatalog.TryGet(weaponId, out weapon)) return false;
        return weapon.Slot == FirstPersonViewmodel.WeaponSlot.Melee
            ? action == Cs2WorldAction.KnifeAttack ||
              action == Cs2WorldAction.KnifeHeavyAttack
            : (weapon.Slot == FirstPersonViewmodel.WeaponSlot.Primary ||
               weapon.Slot == FirstPersonViewmodel.WeaponSlot.Secondary) &&
              action == Cs2WorldAction.Fire;
    }

    private static byte[] MakePacket(PacketType type, Action<BinaryWriter> body)
    {
        using (MemoryStream stream = new MemoryStream())
        using (BinaryWriter writer = new BinaryWriter(stream, StrictUtf8))
        {
            writer.Write((byte)type);
            body(writer);
            writer.Flush();
            return stream.ToArray();
        }
    }

    private static void WriteVector(BinaryWriter writer, Vector3 value)
    {
        writer.Write(value.x);
        writer.Write(value.y);
        writer.Write(value.z);
    }

    private static Vector3 ReadVector(BinaryReader reader)
    {
        Vector3 value = new Vector3(ReadFiniteFloat(reader),
            ReadFiniteFloat(reader), ReadFiniteFloat(reader));
        if (Mathf.Abs(value.x) > MaximumCoordinate ||
            Mathf.Abs(value.y) > MaximumCoordinate ||
            Mathf.Abs(value.z) > MaximumCoordinate)
            throw new InvalidDataException("LAN position is out of range.");
        return value;
    }

    private static float ReadFiniteFloat(BinaryReader reader)
    {
        float value = reader.ReadSingle();
        if (!Finite(value)) throw new InvalidDataException("Invalid LAN number.");
        return value;
    }

    private static bool Finite(Vector3 value)
    {
        return Finite(value.x) && Finite(value.y) && Finite(value.z);
    }

    private static bool Finite(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }

    private static bool ValidGrenadeThrow(string weaponId, Vector3 spawn,
        Vector3 velocityUnitsPerSecond)
    {
        Cs2WeaponCatalog.WeaponInfo weapon;
        if (string.IsNullOrEmpty(weaponId) ||
            StrictUtf8.GetByteCount(weaponId) > MaximumItemBytes ||
            !Cs2WeaponCatalog.TryGet(weaponId, out weapon) ||
            weapon.Slot != FirstPersonViewmodel.WeaponSlot.Grenade ||
            !Finite(spawn) || !Finite(velocityUnitsPerSecond) ||
            Mathf.Abs(spawn.x) > MaximumCoordinate ||
            Mathf.Abs(spawn.y) > MaximumCoordinate ||
            Mathf.Abs(spawn.z) > MaximumCoordinate)
            return false;
        float speedSquared = velocityUnitsPerSecond.sqrMagnitude;
        return speedSquared >= 20f * 20f && speedSquared <= 2200f * 2200f;
    }

    private static Cs2MatchTeam ReadTeam(BinaryReader reader)
    {
        byte value = reader.ReadByte();
        if (value > (byte)Cs2MatchTeam.Terrorists)
            throw new InvalidDataException("Invalid LAN team.");
        return (Cs2MatchTeam)value;
    }

    private static void WriteString(BinaryWriter writer, string value, int maximum)
    {
        byte[] bytes = StrictUtf8.GetBytes(value ?? "");
        if (bytes.Length > maximum)
            throw new InvalidDataException("LAN string exceeds its limit.");
        writer.Write((ushort)bytes.Length);
        writer.Write(bytes);
    }

    private static string ReadString(BinaryReader reader, int maximum)
    {
        int length = reader.ReadUInt16();
        if (length > maximum || length >
            reader.BaseStream.Length - reader.BaseStream.Position)
            throw new InvalidDataException("Invalid LAN string length.");
        byte[] bytes = reader.ReadBytes(length);
        if (bytes.Length != length)
            throw new EndOfStreamException();
        return StrictUtf8.GetString(bytes);
    }

    private static void WriteState(BinaryWriter writer, Cs2LanPlayerState state)
    {
        writer.Write(state.Id);
        WriteString(writer, state.Name, MaximumNameBytes);
        writer.Write((byte)state.Team);
        WriteVector(writer, state.Position);
        writer.Write(state.Yaw);
        writer.Write(state.Health);
        writer.Write(state.Armor);
        writer.Write(state.HasHelmet);
        writer.Write(state.Money);
        writer.Write(state.Kills);
        writer.Write(state.RoundKills);
        writer.Write(state.Deaths);
        WriteString(writer, state.WeaponId, MaximumItemBytes);
        writer.Write(state.GrenadeBits);
        float speed = float.IsNaN(state.SpeedUnits) ||
            float.IsInfinity(state.SpeedUnits) ? 0f : state.SpeedUnits;
        writer.Write((ushort)Mathf.Clamp(Mathf.RoundToInt(speed), 0, 500));
        writer.Write((byte)((state.Crouched ? 1 : 0) |
            (state.Airborne ? 2 : 0)));
        WriteVector(writer, Vector3.ClampMagnitude(
            state.VelocityUnitsPerSecond, 500f));
        writer.Write(Mathf.Clamp(state.AimPitchDegrees, -89f, 89f));
        writer.Write((byte)state.Action);
        writer.Write(state.ActionSequence);
        writer.Write(state.ActionStartTime);
    }

    private static Cs2LanPlayerState ReadState(BinaryReader reader)
    {
        Cs2LanPlayerState state = new Cs2LanPlayerState();
        state.Id = reader.ReadInt32();
        state.Name = ReadString(reader, MaximumNameBytes);
        state.Team = ReadTeam(reader);
        state.Position = ReadVector(reader);
        state.Yaw = ReadFiniteFloat(reader);
        state.Health = reader.ReadInt32();
        state.Armor = reader.ReadInt32();
        state.HasHelmet = reader.ReadBoolean();
        state.Money = reader.ReadInt32();
        state.Kills = reader.ReadInt32();
        state.RoundKills = reader.ReadInt32();
        state.Deaths = reader.ReadInt32();
        state.WeaponId = ReadString(reader, MaximumItemBytes);
        state.GrenadeBits = reader.ReadByte();
        state.SpeedUnits = reader.ReadUInt16();
        byte motionFlags = reader.ReadByte();
        state.Crouched = (motionFlags & 1) != 0;
        state.Airborne = (motionFlags & 2) != 0;
        state.VelocityUnitsPerSecond = ReadVector(reader);
        state.AimPitchDegrees = ReadFiniteFloat(reader);
        byte actionValue = reader.ReadByte();
        state.Action = (Cs2WorldAction)actionValue;
        state.ActionSequence = reader.ReadUInt32();
        state.ActionStartTime = ReadFiniteFloat(reader);
        if (state.Id < 0 || state.Id > 1000000 ||
            state.Health < 0 || state.Health > Cs2Damageable.MaxHealth ||
            state.Armor < 0 || state.Armor > Cs2Damageable.MaxArmor ||
            state.Money < 0 || state.Money > Cs2LocalMatch.MaxMoney ||
            state.Kills < 0 || state.RoundKills < 0 ||
            state.RoundKills > state.Kills || state.Deaths < 0 ||
            state.Kills > 1000000 || state.Deaths > 1000000 ||
            !Cs2GrenadeLoadout.IsValid(state.GrenadeBits) ||
            state.SpeedUnits > 500f || motionFlags > 3 ||
            state.VelocityUnitsPerSecond.sqrMagnitude > 500f * 500f ||
            state.AimPitchDegrees < -89f || state.AimPitchDegrees > 89f ||
            actionValue > (byte)Cs2WorldAction.KnifeHeavyAttack ||
            state.ActionStartTime < 0f)
            throw new InvalidDataException("Invalid LAN player state.");
        return state;
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        Leave();
        UnbindScene();
        Cs2DroppedEquipment.PickupRequested -= OnPickupRequested;
        Cs2DroppedEquipment.ConsumedLocally -= OnDropConsumedLocally;
        if (discovery != null) discovery.ServersChanged -= OnDiscoveryChanged;
        if (transport != null)
        {
            transport.PeerConnected -= OnPeerConnected;
            transport.PeerDisconnected -= OnPeerDisconnected;
            transport.PacketReceived -= OnPacketReceived;
            transport.Error -= OnTransportError;
        }
        Instance = null;
    }
}
