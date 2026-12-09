using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

/// <summary>Map-free Edit-mode checks for host rules and final-packet delivery.</summary>
public static class Cs2LanHostRulesProbe
{
    private static int assertions;
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    [MenuItem("Tools/CS2/Validate LAN Host Rules")]
    public static void RunBatch()
    {
        assertions = 0;
        GameObject fixture = new GameObject("LAN host rules probe");
        fixture.SetActive(false);
        Cs2LocalMatch previousMatch = Cs2LocalMatch.Instance;
        Cs2LanTransport transport = null;
        try
        {
            CheckOptions();
            Cs2LocalMatch match = fixture.AddComponent<Cs2LocalMatch>();
            typeof(Cs2LocalMatch).GetProperty("Instance").GetSetMethod(true)
                .Invoke(null, new object[] { match });
            Cs2Damageable attacker = AddBody(fixture.transform, "attacker", Cs2MatchTeam.Terrorists);
            Cs2Damageable teammate = AddBody(fixture.transform, "teammate", Cs2MatchTeam.Terrorists);
            Cs2Damageable enemy = AddBody(fixture.transform, "enemy", Cs2MatchTeam.CounterTerrorists);
            CheckDamage(match, attacker, teammate, enemy);
            CheckMatchCapacity(match);
            CheckRejectedMovementKeepsWeapon(match);
            CheckHostPresentationInterpolation();
            CheckHostBuyRules(match);
            CheckClientPoseClock();
            CheckClientClockRecovery();
            CheckClientAvatarFrameTransitions();
            CheckClientNetworkActionStall();
            CheckLanSendCadence();
            CheckClientRejections(fixture);
            CheckClientSpectatorVisibility(fixture.GetComponent<Cs2LanSession>());
            transport = fixture.AddComponent<Cs2LanTransport>();
            CheckFinalPacket(transport);
            CheckAdvertisingWarning(fixture, transport);
            Debug.Log("CS2 LAN host rules probe PASS: " + assertions +
                " assertions; options isolation, capacity boundaries, shared damage gate, " +
                "rejected movement weapon coherence, pre-map rejection/version errors, " +
                "host/client avatar pose interpolation and stale velocity, " +
                "host buy/refund/rebuy/autobuy authority, flushed TCP rejection, " +
                "persistent discovery warning/recovery.");
        }
        finally
        {
            if (transport != null) transport.Disconnect();
            UnityEngine.Object.DestroyImmediate(fixture);
            typeof(Cs2LocalMatch).GetProperty("Instance").GetSetMethod(true)
                .Invoke(null, new object[] { previousMatch });
        }
    }

    private static void CheckOptions()
    {
        Cs2LanHostOptions source = new Cs2LanHostOptions();
        Cs2LanHostOptions copy = source.ValidatedCopy();
        Require(copy.PlayerLimit == 10 && !copy.FriendlyFire && !string.IsNullOrWhiteSpace(copy.ServerName),
            "default host options changed");
        source.ServerName = "  <b>LAN\n server</b>  ";
        source.PlayerLimit = 1;
        source.FriendlyFire = true;
        copy = source.ValidatedCopy();
        Require(copy.PlayerLimit == 2 && copy.FriendlyFire && !copy.ServerName.Contains("<") &&
            !copy.ServerName.Contains("\n"), "name sanitation or minimum capacity failed");
        source.PlayerLimit = int.MaxValue;
        source.ServerName = new string('\u4e2d', 100) + "\ud800";
        copy = source.ValidatedCopy();
        Require(copy.PlayerLimit == 10 && copy.ServerName.Length <= Cs2LanHostOptions.MaxServerNameLength &&
            new UTF8Encoding(false, true).GetByteCount(copy.ServerName) <= Cs2LanHostOptions.MaximumServerNameBytes,
            "bounded Unicode name or maximum capacity failed");
        source.ServerName = null;
        Require(source.ValidatedCopy().ServerName == Cs2LanHostOptions.DefaultServerName,
            "empty server name has no fallback");
        copy.PlayerLimit = 2;
        Require(source.PlayerLimit == int.MaxValue, "validated options are not an independent copy");
    }

    private static Cs2Damageable AddBody(Transform parent, string name, Cs2MatchTeam team)
    {
        GameObject child = new GameObject(name);
        child.transform.SetParent(parent, false);
        Cs2Damageable body = child.AddComponent<Cs2Damageable>();
        body.Configure(name, team, false);
        return body;
    }

    private static void CheckDamage(Cs2LocalMatch match, Cs2Damageable attacker,
        Cs2Damageable teammate, Cs2Damageable enemy)
    {
        string[] sources = { "weapon_ak47", "weapon_knife", "weapon_hegrenade", "weapon_molotov" };
        int damageEvents = 0;
        teammate.Damaged += (body, hit) => damageEvents++;
        foreach (string weapon in sources)
        {
            match.BeginLanHost(new Cs2LanHostOptions { FriendlyFire = false });
            teammate.ResetVitals(100, 100, true);
            int beforeBlocked = damageEvents;
            Cs2DamageResult blocked = Hit(teammate, attacker, weapon);
            Require(!blocked.Applied && teammate.Health == 100 && teammate.Armor == 100 &&
                damageEvents == beforeBlocked, "friendly-fire off changed health, armor or events: " + weapon);
            int before = damageEvents;
            match.BeginLanHost(new Cs2LanHostOptions { FriendlyFire = true });
            Cs2DamageResult allowed = Hit(teammate, attacker, weapon);
            Require(allowed.Applied && teammate.Health < 100 && damageEvents == before + 1,
                "friendly-fire on did not apply actual damage/event: " + weapon);
        }
        match.BeginLanHost(new Cs2LanHostOptions { FriendlyFire = false });
        Require(Hit(enemy, attacker, "weapon_ak47").Applied, "enemy damage was blocked");
        Require(Hit(attacker, attacker, "weapon_hegrenade").Applied, "self damage was blocked");
        Require(Hit(teammate, null, "environment").Applied, "environment damage was blocked");
        match.BeginLanClient();
        int health = enemy.Health;
        Require(!Hit(enemy, attacker, "weapon_hegrenade").Applied && enemy.Health == health,
            "client applied local damage instead of host state");
        Set(match, "lanClient", false);
        Set(match, "lanHost", false);
        Require(Hit(teammate, attacker, "weapon_hegrenade").Applied,
            "offline ApplyHit behavior changed");
    }

    private static Cs2DamageResult Hit(Cs2Damageable victim, Cs2Damageable attacker, string weapon)
    {
        return victim.ApplyHit(new Cs2Hit
        {
            Attacker = attacker, WeaponId = weapon, Damage = 20, ArmorPenetration = 0.5f
        });
    }

    private static void CheckMatchCapacity(Cs2LocalMatch match)
    {
        IList players = (IList)Get(match, "lanPlayers");
        Type recordType = typeof(Cs2LocalMatch).GetNestedType("LanPlayerRecord", BindingFlags.NonPublic);
        FieldInfo idField = recordType.GetField("Id");
        FieldInfo nameField = recordType.GetField("Name");
        try
        {
            for (int limit = Cs2LanHostOptions.MinPlayers; limit <= Cs2LanHostOptions.MaxPlayers; limit++)
            {
                match.BeginLanHost(new Cs2LanHostOptions { PlayerLimit = limit });
                // Existing records need valid IDs for duplicate detection. At
                // capacity, rejection happens before avatar/team assignment.
                for (int i = 1; i < limit; i++)
                {
                    object player = Activator.CreateInstance(recordType, true);
                    idField.SetValue(player, i);
                    nameField.SetValue(player, "PROBE PLAYER " + i);
                    players.Add(player);
                }
                Require(!match.AddLanPlayer(42), "match exceeded configured total capacity " + limit);
                players.Clear();
            }
        }
        finally { players.Clear(); }
    }

    private static void CheckRejectedMovementKeepsWeapon(Cs2LocalMatch match)
    {
        GameObject avatarObject = new GameObject("LAN movement weapon probe avatar");
        IList players = (IList)Get(match, "lanPlayers");
        bool wasHost = (bool)Get(match, "lanHost");
        bool wasClient = (bool)Get(match, "lanClient");
        try
        {
            Cs2Bot avatar = avatarObject.AddComponent<Cs2Bot>();
            // Edit-mode AddComponent does not guarantee MonoBehaviour.Awake.
            if (avatar.Body == null) Invoke(avatar, "Awake");
            Require(avatar.Body != null && avatar.Body.IsAlive,
                "movement probe avatar did not initialize");
            Type recordType = typeof(Cs2LocalMatch).GetNestedType(
                "LanPlayerRecord", BindingFlags.NonPublic);
            object player = Activator.CreateInstance(recordType, true);
            recordType.GetField("Id").SetValue(player, 7);
            recordType.GetField("Avatar").SetValue(player, avatar);
            recordType.GetField("WeaponId").SetValue(player, "weapon_glock");
            recordType.GetField("SecondaryWeapon").SetValue(player, "weapon_glock");
            recordType.GetField("PrimaryWeapon").SetValue(player, "weapon_ak47");
            recordType.GetField("LastMoveTime").SetValue(player, Time.time);
            players.Add(player);
            Set(match, "lanHost", true);
            Set(match, "lanClient", false);

            match.MoveLanPlayer(7, new Vector3(3f, 0f, 0f), 45f,
                "weapon_ak47", action: Cs2WorldAction.Fire,
                actionSequence: 1);
            Require((string)recordType.GetField("WeaponId").GetValue(player) ==
                    "weapon_glock" && avatar.WeaponId == "weapon_glock" &&
                    (uint)recordType.GetField("ActionSequence").GetValue(player) == 0,
                "rejected movement changed weapon or action without its pose");

            match.MoveLanPlayer(7, new Vector3(0.1f, 0f, 0f), 45f,
                "weapon_ak47", velocityUnitsPerSecond:
                new Vector3(100f, 0f, 0f), aimPitchDegrees: 30f,
                action: Cs2WorldAction.Fire,
                actionSequence: 1);
            Require((string)recordType.GetField("WeaponId").GetValue(player) ==
                    "weapon_ak47" && avatar.WeaponId == "weapon_ak47" &&
                    (uint)recordType.GetField("ActionSequence").GetValue(player) == 1,
                "accepted movement did not apply weapon and action together");
            Require(Vector3.Distance(match.GetLanPlayerState(0).Position,
                    new Vector3(0.1f, 0f, 0f)) < 0.0001f,
                "host snapshot used delayed visual position");
            Require(Mathf.Abs(avatar.transform.position.x - 0.1f) < 0.0001f &&
                    Mathf.Abs(avatar.transform.Find("Body").position.x - 0.1f) < 0.0001f,
                "host root or body hitbox lagged behind approved position");
            MethodInfo sample = typeof(Cs2LocalMatch).GetMethod(
                "HostAvatarPositionAt", BindingFlags.NonPublic | BindingFlags.Static);
            float start = (float)recordType.GetField("VisualStartTime").GetValue(player);
            float duration = (float)recordType.GetField("VisualDuration").GetValue(player);
            Vector3 halfway = (Vector3)sample.Invoke(null,
                new object[] { player, start + duration * 0.5f });
            Require(Mathf.Abs(halfway.x - 0.05f) < 0.0001f,
                "host avatar did not blend between movement packets");
            GameObject visual = new GameObject("Agent model");
            visual.transform.SetParent(avatar.transform, false);
            Set(avatar, "model", visual.transform);
            Invoke(match, "AdvanceHostLanAvatars", start + duration * 0.5f);
            Require(Mathf.Abs(avatar.transform.position.x - 0.1f) < 0.0001f &&
                    Mathf.Abs(avatar.transform.Find("Body").position.x - 0.1f) < 0.0001f &&
                    Mathf.Abs(visual.transform.position.x - 0.05f) < 0.0001f,
                "host model blend moved gameplay hitboxes");
            Require(Mathf.Abs(Mathf.DeltaAngle(avatar.PresentationAimYaw,
                    22.5f)) < 0.001f &&
                    Mathf.Abs(avatar.PresentationAimPitch - 15f) < 0.001f &&
                    avatar.PresentationVelocity.x > 2f,
                "host avatar did not blend aim with its visual position");
            Invoke(match, "AdvanceHostLanAvatars", start + duration);
            Require(Mathf.Abs(visual.transform.position.x - 0.1f) < 0.0001f,
                "host visual model did not reach approved position");
            Invoke(match, "AdvanceHostLanAvatars", start + 0.25f);
            Require(avatar.PresentationVelocity.sqrMagnitude < 0.000001f &&
                    Mathf.Abs(visual.transform.position.x - 0.1f) < 0.0001f,
                "stalled host avatar continued running at a fixed position");

            // A live shot changes aim immediately while the model is still
            // between approved positions. It must not restart that position
            // blend from its old endpoint.
            recordType.GetField("EquipmentWeapon").SetValue(player,
                "weapon_taser");
            recordType.GetField("VisualFromPosition").SetValue(player,
                Vector3.zero);
            recordType.GetField("VisualToPosition").SetValue(player,
                new Vector3(0.1f, 0f, 0f));
            recordType.GetField("VisualDuration").SetValue(player, 0.1f);
            float shotBlendStart = Time.time - 0.05f;
            recordType.GetField("VisualStartTime").SetValue(player,
                shotBlendStart);
            Vector3 beforeShot = (Vector3)sample.Invoke(null,
                new object[] { player, Time.time });
            PropertyInfo shotsCount = typeof(Cs2LocalMatch).GetProperty(
                "ShotsCount", BindingFlags.Public | BindingFlags.Instance);
            Require(shotsCount != null && shotsCount.GetSetMethod(true) != null,
                "shot gate is missing from the host blend probe");
            bool wasShotsCount = match.ShotsCount;
            try
            {
                shotsCount.GetSetMethod(true).Invoke(match,
                    new object[] { true });
                Require(match.FireLanShot(7, 1,
                    new Vector3(0.1f, 1.58f, 0f), Vector3.forward,
                    Vector3.up, "weapon_taser", false),
                    "shot during host position blend was not accepted");
            }
            finally
            {
                shotsCount.GetSetMethod(true).Invoke(match,
                    new object[] { wasShotsCount });
            }
            Vector3 afterShot = (Vector3)sample.Invoke(null,
                new object[] { player, Time.time });
            Require(Mathf.Abs(beforeShot.x - 0.05f) < 0.01f &&
                    Vector3.Distance(beforeShot, afterShot) < 0.01f &&
                    Mathf.Abs((float)recordType.GetField("VisualStartTime")
                        .GetValue(player) - shotBlendStart) < 0.0001f,
                "shot restarted an in-progress host model position blend");
        }
        finally
        {
            players.Clear();
            Set(match, "lanHost", wasHost);
            Set(match, "lanClient", wasClient);
            UnityEngine.Object.DestroyImmediate(avatarObject);
        }
    }

    private static void CheckHostPresentationInterpolation()
    {
        Type recordType = typeof(Cs2LocalMatch).GetNestedType(
            "LanPlayerRecord", BindingFlags.NonPublic);
        MethodInfo yawAt = typeof(Cs2LocalMatch).GetMethod(
            "HostAvatarAimYawAt", BindingFlags.NonPublic | BindingFlags.Static);
        MethodInfo pitchAt = typeof(Cs2LocalMatch).GetMethod(
            "HostAvatarAimPitchAt", BindingFlags.NonPublic | BindingFlags.Static);
        MethodInfo velocityWeight = typeof(Cs2LocalMatch).GetMethod(
            "HostLanVelocityWeight", BindingFlags.NonPublic | BindingFlags.Static);
        Require(recordType != null && yawAt != null && pitchAt != null &&
            velocityWeight != null, "host presentation helpers are missing");
        object player = Activator.CreateInstance(recordType, true);
        recordType.GetField("VisualFromAimYaw").SetValue(player, 350f);
        recordType.GetField("VisualToAimYaw").SetValue(player, 10f);
        recordType.GetField("VisualFromAimPitch").SetValue(player, -30f);
        recordType.GetField("VisualToAimPitch").SetValue(player, 30f);
        recordType.GetField("VisualStartTime").SetValue(player, 1f);
        recordType.GetField("VisualDuration").SetValue(player, 0.1f);
        recordType.GetField("LastMoveTime").SetValue(player, 1f);

        float midpointYaw = (float)yawAt.Invoke(null,
            new object[] { player, 1.05f });
        float midpointPitch = (float)pitchAt.Invoke(null,
            new object[] { player, 1.05f });
        Require(Mathf.Abs(Mathf.DeltaAngle(midpointYaw, 0f)) < 0.001f &&
            Mathf.Abs(midpointPitch) < 0.001f,
            "host aim blend did not take the short path across 360 degrees");
        Require(Mathf.Abs(Mathf.DeltaAngle((float)yawAt.Invoke(null,
                new object[] { player, 0.9f }), 350f)) < 0.001f &&
            Mathf.Abs((float)pitchAt.Invoke(null,
                new object[] { player, 1.2f }) - 30f) < 0.001f,
            "host aim blend did not clamp to its endpoints");
        recordType.GetField("VisualDuration").SetValue(player, 0f);
        Require(Mathf.Abs(Mathf.DeltaAngle((float)yawAt.Invoke(null,
                new object[] { player, 1f }), 10f)) < 0.001f &&
            Mathf.Abs((float)pitchAt.Invoke(null,
                new object[] { player, 1f }) - 30f) < 0.001f,
            "host teleport did not snap its visual aim");

        float fresh = (float)velocityWeight.Invoke(null,
            new object[] { player, 1f });
        float fading = (float)velocityWeight.Invoke(null,
            new object[] { player, 1.14f });
        float stale = (float)velocityWeight.Invoke(null,
            new object[] { player, 1.2f });
        Require(Mathf.Abs(fresh - 1f) < 0.001f &&
            fading > 0f && fading < 1f && stale < 0.001f,
            "stale host movement did not fade to an idle presentation");
    }

    private static void CheckHostBuyRules(Cs2LocalMatch match)
    {
        GameObject avatarObject = new GameObject("LAN buy rules probe avatar");
        Scene previousScene = SceneManager.GetActiveScene();
        Scene buyScene = SceneManager.GetSceneByPath("Assets/Scenes/fy_2000.unity");
        bool openedBuyScene = !buyScene.IsValid() || !buyScene.isLoaded;
        if (openedBuyScene)
            buyScene = EditorSceneManager.OpenScene("Assets/Scenes/fy_2000.unity",
                OpenSceneMode.Additive);
        SceneManager.SetActiveScene(buyScene);
        Vector3 tSpawn = Cs2BotSpawns.GetCandidates("fy_2000",
            Cs2MatchTeam.Terrorists)[0];
        Vector3 ctSpawn = Cs2BotSpawns.GetCandidates("fy_2000",
            Cs2MatchTeam.CounterTerrorists)[0];
        IList players = (IList)Get(match, "lanPlayers");
        bool wasHost = (bool)Get(match, "lanHost");
        bool wasClient = (bool)Get(match, "lanClient");
        Cs2RoundPhase wasPhase = match.Phase;
        float wasPhaseTime = (float)Get(match, "phaseTime");
        PropertyInfo phase = typeof(Cs2LocalMatch).GetProperty("Phase");
        Type recordType = typeof(Cs2LocalMatch).GetNestedType(
            "LanPlayerRecord", BindingFlags.NonPublic);
        try
        {
            Cs2Bot avatar = avatarObject.AddComponent<Cs2Bot>();
            if (avatar.Body == null) Invoke(avatar, "Awake");
            Require(avatar.Body != null && avatar.Body.IsAlive,
                "buy probe avatar did not initialize");
            avatar.Body.Configure("BUY PROBE", Cs2MatchTeam.Terrorists, false);
            object player = Activator.CreateInstance(recordType, true);
            recordType.GetField("Id").SetValue(player, 7);
            recordType.GetField("Avatar").SetValue(player, avatar);
            recordType.GetField("Name").SetValue(player, "BUY PROBE");
            recordType.GetField("Money").SetValue(player, Cs2LocalMatch.MaxMoney);
            recordType.GetField("SecondaryWeapon").SetValue(player, "weapon_glock");
            recordType.GetField("WeaponId").SetValue(player, "weapon_glock");
            recordType.GetField("NetworkPosition").SetValue(player, tSpawn);
            players.Add(player);
            Set(match, "lanHost", true);
            Set(match, "lanClient", false);
            phase.GetSetMethod(true).Invoke(match,
                new object[] { Cs2RoundPhase.Buy });
            Set(match, "phaseTime", Cs2LocalMatch.LanBuySeconds);

            Require(Cs2BotSpawns.IsInBuyZone("fy_2000",
                    Cs2MatchTeam.Terrorists, tSpawn) &&
                !Cs2BotSpawns.IsInBuyZone("fy_2000",
                    Cs2MatchTeam.Terrorists, ctSpawn) &&
                Cs2BotSpawns.IsInBuyZone("fy_2000",
                    Cs2MatchTeam.CounterTerrorists, ctSpawn) &&
                !Cs2BotSpawns.IsInBuyZone("fy_2000",
                    Cs2MatchTeam.CounterTerrorists, tSpawn) &&
                !Cs2BotSpawns.IsInBuyZone("fy_2000",
                    Cs2MatchTeam.Terrorists, tSpawn + Vector3.up * 6f),
                "team buy zones overlap or accept the wrong floor");
            Require(Cs2LocalMatch.BuyWindowRemaining(Cs2RoundPhase.Buy,
                    Cs2LocalMatch.LanBuySeconds, Cs2LocalMatch.LanLiveSeconds) ==
                    Cs2LocalMatch.LanBuySeconds + Cs2LocalMatch.PostFreezeBuySeconds &&
                Cs2LocalMatch.BuyWindowRemaining(Cs2RoundPhase.Live,
                    Cs2LocalMatch.LanLiveSeconds - 5f,
                    Cs2LocalMatch.LanLiveSeconds) == 15f &&
                Cs2LocalMatch.BuyWindowRemaining(Cs2RoundPhase.Live,
                    Cs2LocalMatch.LanLiveSeconds - 20f,
                    Cs2LocalMatch.LanLiveSeconds) == 0f,
                "freeze and post-freeze buy timers are not independent");

            int akPrice;
            Require(Cs2BuyMenu.TryGetItemPrice("weapon_ak47", out akPrice),
                "AK-47 price is unavailable");
            int price;
            Require(!match.TryLanPurchase(7, "weapon_m4a1", out price) &&
                (int)recordType.GetField("Money").GetValue(player) ==
                    Cs2LocalMatch.MaxMoney,
                "host accepted a CT-only rifle for a T player");
            Set(match, "lanHost", false);
            Require(!match.TryLanPurchase(7, "weapon_ak47", out price) &&
                (int)recordType.GetField("Money").GetValue(player) ==
                    Cs2LocalMatch.MaxMoney,
                "non-host purchase changed authoritative money");
            Set(match, "lanHost", true);
            recordType.GetField("NetworkPosition").SetValue(player, ctSpawn);
            Require(!match.TryLanPurchase(7, "weapon_ak47", out price) &&
                (int)recordType.GetField("Money").GetValue(player) ==
                    Cs2LocalMatch.MaxMoney,
                "host accepted an out-of-zone remote purchase");
            recordType.GetField("NetworkPosition").SetValue(player, tSpawn);
            Require(match.TryLanPurchase(7, "weapon_ak47", out price) &&
                price == akPrice &&
                (string)recordType.GetField("PrimaryWeapon").GetValue(player) ==
                    "weapon_ak47" &&
                (int)recordType.GetField("Money").GetValue(player) ==
                    Cs2LocalMatch.MaxMoney - akPrice,
                "host purchase did not grant AK-47 and debit its price");

            Cs2LanBuyGrant refund;
            Set(match, "lanHost", false);
            Require(!match.TryLanRefundItem(7, "weapon_ak47", out refund) &&
                (int)recordType.GetField("Money").GetValue(player) ==
                    Cs2LocalMatch.MaxMoney - akPrice,
                "non-host refund changed authoritative money");
            Set(match, "lanHost", true);
            Require(match.TryLanRefundItem(7, "weapon_ak47", out refund) &&
                refund.ItemId == "weapon_ak47" && refund.Price == akPrice &&
                refund.RemainingMoney == Cs2LocalMatch.MaxMoney &&
                recordType.GetField("PrimaryWeapon").GetValue(player) == null &&
                !match.TryLanRefundItem(7, "weapon_ak47", out refund),
                "single-item refund did not credit exactly one unused rifle");

            // Seed the previous round's held equipment without a scene transition.
            // Rebuy must honor duplicate flashes and avoid buying them again.
            List<string> snapshot = (List<string>)recordType.GetField(
                "RebuySnapshot").GetValue(player);
            snapshot.AddRange(new[]
            {
                "item_assaultsuit", "weapon_ak47",
                "weapon_flashbang", "weapon_flashbang"
            });
            List<Cs2LanBuyGrant> grants = new List<Cs2LanBuyGrant>();
            match.TryLanBuyAction(7, Cs2BuyAction.Rebuy, grants);
            List<string> grenades = (List<string>)recordType.GetField(
                "Grenades").GetValue(player);
            Require(grants.Count == 4 &&
                grenades.FindAll(id => id == "weapon_flashbang").Count == 2 &&
                avatar.Body.Armor == Cs2Damageable.MaxArmor &&
                avatar.Body.HasHelmet &&
                (string)recordType.GetField("PrimaryWeapon").GetValue(player) ==
                    "weapon_ak47" &&
                (int)recordType.GetField("Money").GetValue(player) ==
                    Cs2LocalMatch.MaxMoney - 1000 - akPrice - 400,
                "host rebuy did not grant armor, rifle and two flashes");
            match.TryLanBuyAction(7, Cs2BuyAction.Rebuy, grants);
            Require(grants.Count == 0 && grenades.Count == 2,
                "repeated host rebuy bought surplus equipment");

            int beforeFlashRefund = (int)recordType.GetField("Money").GetValue(player);
            Require(match.TryLanRefundItem(7, "weapon_flashbang", out refund) &&
                refund.Price == 200 && refund.RemainingMoney ==
                    beforeFlashRefund + 200 && grenades.Count == 1 &&
                snapshot.FindAll(id => id == "weapon_flashbang").Count == 1,
                "single flash refund lost duplicate ownership or rebuy state");
            match.TryLanBuyAction(7, Cs2BuyAction.RefundAll, grants);
            Require(grants.Count == 3 && grenades.Count == 0 &&
                avatar.Body.Armor == 0 && !avatar.Body.HasHelmet &&
                recordType.GetField("PrimaryWeapon").GetValue(player) == null &&
                (int)recordType.GetField("Money").GetValue(player) ==
                    Cs2LocalMatch.MaxMoney && snapshot.Count == 0,
                "refund all did not restore money, inventory and rebuy snapshot");

            match.TryLanBuyAction(7, Cs2BuyAction.Autobuy, grants);
            Require(grants.Count == 2 && grants[0].ItemId == "item_assaultsuit" &&
                grants[1].ItemId == "weapon_ak47" &&
                (string)recordType.GetField("PrimaryWeapon").GetValue(player) ==
                    "weapon_ak47" &&
                (int)recordType.GetField("Money").GetValue(player) ==
                    Cs2LocalMatch.MaxMoney - 1000 - akPrice,
                "host autobuy did not apply T loadout and money");
            match.TryLanBuyAction(7, Cs2BuyAction.Autobuy, grants);
            Require(grants.Count == 0, "repeated host autobuy replaced equipment");
            phase.GetSetMethod(true).Invoke(match,
                new object[] { Cs2RoundPhase.Live });
            Set(match, "phaseTime", Cs2LocalMatch.LanLiveSeconds - 5f);
            Require(match.TryLanPurchase(7, "weapon_smokegrenade", out price) &&
                match.TryLanRefundItem(7, "weapon_smokegrenade", out refund),
                "host did not permit a live buy/refund in the post-freeze window");
            recordType.GetField("NetworkPosition").SetValue(player, ctSpawn);
            int moneyBeforeLiveAction = (int)recordType.GetField("Money").GetValue(player);
            Require(!match.TryLanPurchase(7, "weapon_flashbang", out price) &&
                !match.TryLanRefundItem(7, "weapon_ak47", out refund) &&
                (int)recordType.GetField("Money").GetValue(player) ==
                    moneyBeforeLiveAction,
                "host accepted a live purchase or refund outside the T zone");
            avatar.Body.Configure("BUY PROBE", Cs2MatchTeam.CounterTerrorists, false);
            Require(match.TryLanPurchase(7, "item_defuser", out price) &&
                match.TryLanRefundItem(7, "item_defuser", out refund),
                "host did not permit a CT live buy/refund in the CT zone");
            recordType.GetField("NetworkPosition").SetValue(player, tSpawn);
            Require(!match.TryLanPurchase(7, "item_defuser", out price),
                "host accepted a CT purchase in the T zone");
            recordType.GetField("NetworkPosition").SetValue(player, ctSpawn);
            Set(match, "phaseTime", Cs2LocalMatch.LanLiveSeconds - 21f);
            Require(!match.TryLanPurchase(7, "item_defuser", out price) &&
                !match.TryLanRefundItem(7, "weapon_ak47", out refund),
                "host accepted a purchase or refund after post-freeze buy time");
        }
        finally
        {
            players.Clear();
            phase.GetSetMethod(true).Invoke(match, new object[] { wasPhase });
            Set(match, "phaseTime", wasPhaseTime);
            Set(match, "lanHost", wasHost);
            Set(match, "lanClient", wasClient);
            SceneManager.SetActiveScene(previousScene);
            if (openedBuyScene) EditorSceneManager.CloseScene(buyScene, true);
            UnityEngine.Object.DestroyImmediate(avatarObject);
        }
    }

    private static void CheckClientPoseClock()
    {
        MethodInfo advance = typeof(Cs2LanSession).GetMethod(
            "AdvanceAvatarPresentationClock",
            BindingFlags.NonPublic | BindingFlags.Static);
        Require(advance != null, "client presentation clock is missing");
        float current = 9.9f;
        float newest = 10f;
        float receivedAt = 0f;
        for (int frame = 0; frame < 40; frame++)
        {
            float now = frame * 0.02f;
            // Uneven arrivals include a delayed packet and a short burst.
            if (frame == 4 || frame == 12 || frame == 17 || frame == 30)
            {
                newest += frame == 30 ? 0.2f : frame == 17 ? 0.067f : 0.134f;
                receivedAt = now;
            }
            float next = (float)advance.Invoke(null, new object[]
            {
                current, newest, now - receivedAt, 0.02f
            });
            Require(next >= current - 0.00001f &&
                next - current <= 0.03001f && next <= newest + 0.04001f,
                "jittered client snapshots rewound, jumped or extrapolated too far");
            current = next;
        }
    }

    private static void CheckClientClockRecovery()
    {
        MethodInfo rebase = typeof(Cs2LanSession).GetMethod(
            "RebaseAvatarPresentationClock",
            BindingFlags.NonPublic | BindingFlags.Static);
        MethodInfo advance = typeof(Cs2LanSession).GetMethod(
            "AdvanceAvatarPresentationClock",
            BindingFlags.NonPublic | BindingFlags.Static);
        Require(rebase != null && advance != null,
            "client clock recovery methods are missing");

        // Normal snapshot spacing and a short jitter gap must preserve the
        // continuously advancing playhead rather than jumping to arrival time.
        float current = 9.94f;
        foreach (float newest in new[] { 10.067f, 10.201f, 10.49f })
        {
            float rebased = (float)rebase.Invoke(null, new object[]
            {
                current, 10f, newest
            });
            Require(Mathf.Abs(rebased - current) < 0.00001f,
                "ordinary client snapshot gap jumped the playhead");
        }

        // A one-second stall discards the old pose history. Its replacement
        // frame must be presented promptly or the playhead remains behind
        // the new history and the avatar freezes until a slow catch-up.
        float recovered = (float)rebase.Invoke(null, new object[]
        {
            current, 10f, 11f
        });
        Require(recovered >= 11f - 0.00001f,
            "stalled client playhead remained behind replacement pose history");
        float newestHostTime = 11f;
        for (int frame = 0; frame < 24; frame++)
        {
            if (frame > 0 && frame % 3 == 0)
                newestHostTime += 0.06f;
            float previous = recovered;
            recovered = (float)advance.Invoke(null, new object[]
            {
                previous, newestHostTime, (frame % 3) * 0.02f, 0.02f
            });
            Require(recovered >= previous - 0.00001f &&
                recovered - previous <= 0.03001f &&
                recovered <= newestHostTime + 0.04001f,
                "client clock rewound, jumped or over-extrapolated after recovery");
        }
    }

    private static void CheckClientAvatarFrameTransitions()
    {
        Type avatarType = typeof(Cs2LanSession).GetNestedType(
            "RemoteAvatar", BindingFlags.NonPublic);
        MethodInfo push = typeof(Cs2LanSession).GetMethod(
            "PushAvatarFrame", BindingFlags.NonPublic | BindingFlags.Static);
        MethodInfo evaluate = typeof(Cs2LanSession).GetMethod(
            "EvaluateAvatarFrame", BindingFlags.NonPublic | BindingFlags.Static);
        Require(avatarType != null && push != null && evaluate != null,
            "client avatar frame evaluator is missing");
        object avatar = Activator.CreateInstance(avatarType, true);
        Cs2LanPlayerState previous = new Cs2LanPlayerState
        {
            Position = Vector3.zero,
            VelocityUnitsPerSecond = Vector3.zero,
            Yaw = 350f,
            AimPitchDegrees = -20f,
            WeaponId = "weapon_glock",
            Action = Cs2WorldAction.None,
            ActionSequence = 1
        };
        Cs2LanPlayerState next = previous;
        next.Position = new Vector3(0f, 0.4f, 1f);
        next.VelocityUnitsPerSecond = new Vector3(0f, 100f, 100f);
        next.Yaw = 10f;
        next.AimPitchDegrees = 20f;
        next.Crouched = true;
        next.Airborne = true;
        next.WeaponId = "weapon_ak47";
        next.Action = Cs2WorldAction.Reload;
        next.ActionSequence = 2;
        next.ActionStartTime = 10.06f;
        push.Invoke(null, new object[] { avatar, previous, 10f });
        push.Invoke(null, new object[] { avatar, next, 10.1f });

        object[] earlyArgs = { avatar, 10.02f, Vector3.zero,
            Vector3.zero, 0f, 0f };
        Cs2LanPlayerState early = (Cs2LanPlayerState)evaluate.Invoke(
            null, earlyArgs);
        Require(early.Airborne && !early.Crouched &&
            early.ActionSequence == 1 &&
            Mathf.Abs(Mathf.DeltaAngle((float)earlyArgs[4], 354f)) < 0.01f,
            "client takeoff did not lead interpolated rise or yaw wrapped badly");

        object[] middleArgs = { avatar, 10.05f, Vector3.zero,
            Vector3.zero, 0f, 0f };
        Cs2LanPlayerState middle = (Cs2LanPlayerState)evaluate.Invoke(
            null, middleArgs);
        Require(middle.Airborne && middle.Crouched &&
            middle.ActionSequence == 1 &&
            Mathf.Abs(Mathf.DeltaAngle((float)middleArgs[4], 0f)) < 0.01f &&
            Mathf.Abs((float)middleArgs[5]) < 0.01f &&
            Mathf.Abs(((Vector3)middleArgs[2]).y - 0.2f) < 0.001f,
            "client midpoint stance, position, or aim blend changed");

        object[] lateArgs = { avatar, 10.07f, Vector3.zero,
            Vector3.zero, 0f, 0f };
        Cs2LanPlayerState late = (Cs2LanPlayerState)evaluate.Invoke(
            null, lateArgs);
        Require(late.Action == Cs2WorldAction.Reload &&
            late.ActionSequence == 2 && late.WeaponId == "weapon_ak47" &&
            Mathf.Abs(late.ActionStartTime - 10.06f) < 0.001f &&
            Mathf.Abs(Mathf.DeltaAngle((float)lateArgs[4], 4f)) < 0.01f,
            "client action and weapon did not switch at host start time");
    }

    private static void CheckClientNetworkActionStall()
    {
        MethodInfo advance = typeof(Cs2Bot).GetMethod(
            "AdvanceNetworkActionElapsed",
            BindingFlags.NonPublic | BindingFlags.Static);
        Require(advance != null, "network action clock helper is missing");

        float buffered = (float)advance.Invoke(null, new object[] {
            0.25f, 10.01f, 10f, 9.75f, 0.016f, false });
        Require(Mathf.Abs(buffered - 0.26f) < 0.0001f,
            "moving client playhead advanced action at local frame rate");

        float first = (float)advance.Invoke(null, new object[] {
            0.25f, 10f, float.NegativeInfinity, 9.75f, 0.016f, false });
        Require(Mathf.Abs(first - 0.25f) < 0.0001f,
            "new action advanced before its first network clock sample");

        float stalled = (float)advance.Invoke(null, new object[] {
            0.25f, 10f, 10f, 9.75f, 0.016f, false });
        Require(Mathf.Abs(stalled - 0.266f) < 0.0001f,
            "stalled client playhead froze its active action");

        float recovered = (float)advance.Invoke(null, new object[] {
            stalled, 10.01f, 10f, 9.75f, 0.016f, false });
        Require(Mathf.Abs(recovered - stalled) < 0.0001f,
            "resumed client playhead rewound or accelerated an action");

        float host = (float)advance.Invoke(null, new object[] {
            0.25f, 10f, 10f, 9.75f, 0.016f, true });
        Require(Mathf.Abs(host - 0.25f) < 0.0001f,
            "host action used client stall fallback");
    }

    private static void CheckLanSendCadence()
    {
        MethodInfo remainder = typeof(Cs2LanSession).GetMethod(
            "RemainderAfterSend",
            BindingFlags.NonPublic | BindingFlags.Static);
        Require(remainder != null, "LAN cadence remainder helper is missing");
        foreach (int framesPerSecond in new[] { 50, 60 })
        {
            foreach (int sendsPerSecond in new[] { 15, 18 })
            {
                float interval = 1f / sendsPerSecond;
                float clock = 0f;
                int sent = 0;
                for (int frame = 0; frame < framesPerSecond * 10; frame++)
                {
                    clock += 1f / framesPerSecond;
                    if (clock < interval) continue;
                    clock = (float)remainder.Invoke(null, new object[]
                    {
                        clock, interval
                    });
                    sent++;
                    Require(clock >= 0f && clock < interval,
                        "LAN send clock retained a full unsent interval");
                }
                Require(Mathf.Abs(sent - sendsPerSecond * 10) <= 1,
                    "LAN send cadence lost fractional frame time at " +
                    framesPerSecond + " FPS and " + sendsPerSecond + " Hz");
            }
        }
        float hitchInterval = 1f / 15f;
        float hitchRemainder = (float)remainder.Invoke(null, new object[]
        {
            3.02f, hitchInterval
        });
        Require(hitchRemainder >= 0f && hitchRemainder < hitchInterval,
            "LAN send clock queued a burst after a long frame hitch");
    }

    private static void CheckClientRejections(GameObject fixture)
    {
        Cs2LanSession session = fixture.AddComponent<Cs2LanSession>();
        Set(session, "hostOptions", new Cs2LanHostOptions { ServerName = "Original", PlayerLimit = 2 });
        Cs2LanHostOptions exposed = session.HostOptions;
        exposed.PlayerLimit = 10;
        exposed.ServerName = "Changed";
        Require(session.HostOptions.PlayerLimit == 2 && session.HostOptions.ServerName == "Original",
            "HostOptions exposes mutable session rules");
        Set(session, "hosting", true);
        Require(session.PlayerCount == 1, "host was omitted from player count");
        HashSet<int> peers = (HashSet<int>)Get(session, "connectedPeers");
        peers.Add(7);
        Require(session.PlayerCount == 2, "connected peer was omitted from player count");
        session.Leave();
        string scene = SceneManager.GetActiveScene().path;
        Set(session, "joining", true);
        Invoke(session, "OnPacketReceived", 0, new byte[] { 1, (byte)(Cs2LanSession.ProtocolVersion - 1), 255, 42 });
        Require(!session.IsClient && session.Status.Contains("version mismatch") &&
            SceneManager.GetActiveScene().path == scene, "incompatible welcome loaded a map or hid its error");
        Set(session, "joining", true);
        byte[] reason = Encoding.UTF8.GetBytes("This LAN server is full (2 players).");
        byte[] rejected = new byte[reason.Length + 3];
        rejected[0] = 13;
        rejected[1] = (byte)reason.Length;
        Buffer.BlockCopy(reason, 0, rejected, 3, reason.Length);
        Invoke(session, "OnPacketReceived", 0, rejected);
        Require(!session.IsClient && session.Status.Contains("server is full") &&
            SceneManager.GetActiveScene().path == scene, "full rejection loaded a map or hid its error");
    }

    private static void CheckClientSpectatorVisibility(Cs2LanSession session)
    {
        Require(session != null, "spectator visibility session is missing");
        IList avatars = (IList)Get(session, "remoteAvatars");
        IList states = (IList)Get(session, "latestStates");
        Cs2LanPlayerState spectator = new Cs2LanPlayerState
        {
            Id = 23,
            Name = "SPECTATOR",
            Team = Cs2MatchTeam.Neutral,
            WeaponId = "weapon_glock",
            Health = Cs2Damageable.MaxHealth
        };
        var incoming = new List<Cs2LanPlayerState> { spectator };
        GameObject existingAvatar = null;
        try
        {
            avatars.Clear();
            states.Clear();
            states.Add(spectator);
            Invoke(session, "ReconcileRemoteAvatars", incoming, 1, false, 1f);
            Require(avatars.Count == 0,
                "neutral spectator created a visible remote avatar");

            existingAvatar = new GameObject("spectator transition avatar");
            Cs2Bot bot = existingAvatar.AddComponent<Cs2Bot>();
            Type avatarType = typeof(Cs2LanSession).GetNestedType(
                "RemoteAvatar", BindingFlags.NonPublic);
            object avatar = Activator.CreateInstance(avatarType, true);
            avatarType.GetField("Id").SetValue(avatar, spectator.Id);
            avatarType.GetField("Bot").SetValue(avatar, bot);
            avatarType.GetField("Round").SetValue(avatar, 1);
            avatarType.GetField("Team").SetValue(avatar,
                Cs2MatchTeam.Terrorists);
            avatars.Add(avatar);
            Invoke(session, "ReconcileRemoteAvatars", incoming, 1, false, 1.067f);
            Require(avatars.Count == 0 || existingAvatar == null ||
                !existingAvatar.activeSelf,
                "team change to spectator left its avatar visible");
            Require(states.Count == 1 &&
                ((Cs2LanPlayerState)states[0]).Team == Cs2MatchTeam.Neutral,
                "hiding a spectator removed its scoreboard state");
        }
        finally
        {
            avatars.Clear();
            states.Clear();
            if (existingAvatar != null)
                UnityEngine.Object.DestroyImmediate(existingAvatar);
        }
    }

    private static void CheckFinalPacket(Cs2LanTransport transport)
    {
        TcpListener reservation = new TcpListener(IPAddress.Loopback, 0);
        reservation.Start();
        int port = ((IPEndPoint)reservation.LocalEndpoint).Port;
        reservation.Stop();
        transport.StartHost(port);
        Require(transport.IsHost, "loopback transport host could not start");
        byte[] message = Encoding.UTF8.GetBytes("final rejection before disconnect");
        bool accepted = false;
        transport.PeerConnected += id =>
        {
            accepted = true;
            transport.DisconnectPeerAfterSend(id, message);
        };
        using (TcpClient client = new TcpClient())
        {
            client.Connect(IPAddress.Loopback, port);
            Stopwatch timeout = Stopwatch.StartNew();
            while (!accepted && timeout.ElapsedMilliseconds < 3000)
            {
                Invoke(transport, "Update");
                Thread.Sleep(5);
            }
            Require(accepted, "transport never dispatched loopback connection");
            NetworkStream stream = client.GetStream();
            stream.ReadTimeout = 3000;
            byte[] header = ReadExactly(stream, 4);
            int length = (header[0] << 24) | (header[1] << 16) | (header[2] << 8) | header[3];
            Require(length == message.Length, "final frame header was discarded or corrupt");
            Require(Encoding.UTF8.GetString(ReadExactly(stream, length)) == Encoding.UTF8.GetString(message),
                "final rejection payload was not flushed");
            Require(stream.ReadByte() == -1, "transport did not close after its final packet");
        }
        transport.Disconnect();
    }

    private static byte[] ReadExactly(Stream stream, int length)
    {
        byte[] bytes = new byte[length];
        int offset = 0;
        while (offset < length)
        {
            int count = stream.Read(bytes, offset, length - offset);
            if (count == 0) throw new EndOfStreamException("Rejection packet ended early.");
            offset += count;
        }
        return bytes;
    }

    private static void CheckAdvertisingWarning(GameObject fixture, Cs2LanTransport transport)
    {
        Cs2LanSession session = fixture.GetComponent<Cs2LanSession>();
        Cs2LanDiscovery discovery = fixture.AddComponent<Cs2LanDiscovery>();
        using (Socket occupied = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
        {
            occupied.ExclusiveAddressUse = true;
            occupied.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            int udpPort = ((IPEndPoint)occupied.LocalEndPoint).Port;
            Type backendType = typeof(Cs2LanDiscovery).Assembly.GetType("Cs2LanDiscoveryBackend", true);
            object backend = Activator.CreateInstance(backendType,
                new object[] { udpPort, (int)Cs2LanSession.ProtocolVersion, true });
            Set(discovery, "backend", backend);
            Set(session, "discovery", discovery);
            Set(session, "transport", transport);
            TcpListener reservation = new TcpListener(IPAddress.Loopback, 0);
            reservation.Start();
            int tcpPort = ((IPEndPoint)reservation.LocalEndpoint).Port;
            reservation.Stop();
            try
            {
                transport.StartHost(tcpPort);
                Set(session, "hosting", true);
                Invoke(session, "SetStatus", "Hosting probe server. Find this server in the LAN browser.");
                Invoke(session, "AdvertiseHost", "fy_2000");
                PumpDiscovery(discovery, () => discovery.AdvertisingError.Contains("UDP " + udpPort));
                Require(session.IsHost && transport.IsHost && session.Status.Contains("discovery is unavailable"),
                    "UDP bind failure hid the warning or shut down the TCP host");
                Invoke(session, "SetStatus", "Player 2 joined the LAN host.");
                Require(session.Status.Contains("discovery is unavailable"),
                    "ordinary host status replaced the discovery warning");
                discovery.StopAdvertising();
                Require(discovery.AdvertisingError.Length == 0 && session.Status == "Player 2 joined the LAN host.",
                    "stopping advertisement did not clear the stale warning");
                occupied.Close();
                Invoke(session, "AdvertiseHost", "fy_2000");
                PumpDiscovery(discovery, () => AdvertisementBound(backend));
                Require(discovery.AdvertisingError.Length == 0 && session.IsHost && transport.IsHost &&
                    !session.Status.Contains("unavailable"), "successful advertisement retained its old failure");
                session.Leave();
                Require(discovery.AdvertisingError.Length == 0 && !session.Status.Contains("unavailable"),
                    "leaving retained a stale host warning");
            }
            finally
            {
                session.Leave();
                ((IDisposable)backend).Dispose();
            }
        }
    }

    private static void PumpDiscovery(Cs2LanDiscovery discovery, Func<bool> ready)
    {
        Stopwatch timeout = Stopwatch.StartNew();
        do
        {
            Invoke(discovery, "Update");
            if (ready()) return;
            Thread.Sleep(5);
        } while (timeout.ElapsedMilliseconds < 3000);
        throw new TimeoutException("Discovery warning/recovery was not delivered.");
    }

    private static bool AdvertisementBound(object backend)
    {
        object host = Get(backend, "host");
        if (host == null) return false;
        Socket socket = host.GetType().GetField("Socket").GetValue(host) as Socket;
        try { return socket != null && socket.LocalEndPoint != null; }
        catch (ObjectDisposedException) { return false; }
        catch (SocketException) { return false; }
    }

    private static object Get(object target, string field) =>
        target.GetType().GetField(field, PrivateInstance).GetValue(target);
    private static void Set(object target, string field, object value) =>
        target.GetType().GetField(field, PrivateInstance).SetValue(target, value);
    private static void Invoke(object target, string method, params object[] args) =>
        target.GetType().GetMethod(method, PrivateInstance).Invoke(target, args);
    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("LAN host rules probe: " + message);
        assertions++;
    }
}
