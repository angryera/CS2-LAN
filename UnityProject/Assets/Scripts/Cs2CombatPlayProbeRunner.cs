#if UNITY_EDITOR
using System.Collections;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

/// <summary>
/// Play-mode check started by Tools/CS2 Viewer/Probe Bot Combat. This file
/// stays outside the Editor folder so Play mode can attach it.
/// </summary>
public sealed class Cs2CombatPlayProbeRunner : MonoBehaviour
{
    private const string ArmKey = "Cs2.CombatPlayProbe.Armed";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        if (!SessionState.GetBool(ArmKey, false)) return;
        if (FindObjectOfType<Cs2CombatPlayProbeRunner>() != null) return;
        new GameObject("Combat play probe").AddComponent<Cs2CombatPlayProbeRunner>();
    }

    private void Awake()
    {
        // RuntimeInitializeOnLoadMethod runs before the first Start. Configure
        // the match before its navigation build completes and its first round begins.
        if (Cs2LocalMatch.Instance != null)
            Cs2LocalMatch.Instance.ConfigureBots(0, 1);
    }

    private void Start()
    {
        StartCoroutine(Run());
    }

    private IEnumerator Run()
    {
        string failure = CheckArmorFormula();
        if (failure != null)
        {
            Fail(failure);
            yield break;
        }

        float deadline = Time.realtimeSinceStartup + 20f;
        while (Cs2LocalMatch.Instance == null && Time.realtimeSinceStartup < deadline)
            yield return null;
        Cs2LocalMatch match = Cs2LocalMatch.Instance;
        if (match == null)
        {
            Fail("local match was not created");
            yield break;
        }
        match.ConfigureBots(0, 1);

        Cs2BotNavigation navigation = null;
        deadline = Time.realtimeSinceStartup + 120f;
        while (Time.realtimeSinceStartup < deadline)
        {
            if (navigation == null) navigation = FindObjectOfType<Cs2BotNavigation>();
            if (navigation != null && navigation.HasFailed) break;
            if (navigation != null && navigation.IsReady && match.IsRunning &&
                match.BotCount == 1 && match.GetBot(0) != null && match.ShotsCount)
                break;
            yield return null;
        }
        Cs2Bot bot = match.GetBot(0);
        if (navigation == null || !navigation.IsReady || !match.IsRunning ||
            match.BotCount != 1 || bot == null || bot.Body == null || !match.ShotsCount)
        {
            Fail("single bot was not ready. navigation=" +
                (navigation == null ? "missing" : navigation.HasFailed
                    ? navigation.FailureReason : navigation.IsReady ? "ready" : "building") +
                " running=" + match.IsRunning + " bots=" + match.BotCount +
                " phase=" + match.Phase + " shots=" + match.ShotsCount);
            yield break;
        }
        bot.SetCombatActive(false);
        yield return new WaitForFixedUpdate();

        Cs2Damageable target = bot.Body;
        Cs2Damageable player = match.PlayerBody;
        FirstPersonViewer viewer = match.GetComponent<FirstPersonViewer>();
        FirstPersonViewmodel viewmodel = match.GetComponent<FirstPersonViewmodel>();
        Cs2WeaponInventory inventory = match.GetComponent<Cs2WeaponInventory>();
        Cs2GameUi gameUi = match.GetComponent<Cs2GameUi>();
        if (player == null || viewer == null || viewmodel == null || inventory == null)
        {
            Fail("player combat components are missing");
            yield break;
        }
        if (player.Health != 100)
        {
            Fail("player did not start at 100 health");
            yield break;
        }
        if (inventory.GetWeaponId(FirstPersonViewmodel.WeaponSlot.Primary) != null ||
            inventory.GetWeaponId(FirstPersonViewmodel.WeaponSlot.Secondary) != "weapon_glock" ||
            inventory.ActiveWeaponId != "weapon_glock")
        {
            Fail("first round did not start with the default pistol and no primary");
            yield break;
        }

        Vector3 spawn = viewer.transform.position;
        if (target.Team != Cs2MatchTeam.CounterTerrorists ||
            !NearOfficialSpawn(bot.transform.position,
                Cs2BotSpawns.GetCandidates(match.gameObject.scene.name,
                    Cs2MatchTeam.CounterTerrorists)))
        {
            Fail("bot did not start at an official CT spawn");
            yield break;
        }
        Vector3 playerFloor;
        if (!navigation.TrySample(spawn, 3f, out playerFloor))
        {
            Fail("player spawn is not on a navigation surface");
            yield break;
        }
        NavMeshPath route = new NavMeshPath();
        if (!navigation.TryPath(bot.transform.position, playerFloor, route))
        {
            Fail("official bot spawn has no complete navigation route to the player");
            yield break;
        }
        if (!TryStageBotAhead(bot, viewer, player, navigation, playerFloor,
            out string stagingDiagnostic))
        {
            Fail("could not stage a visible, reachable bot: " + stagingDiagnostic);
            yield break;
        }

        // This is the only unscripted damage check in the probe. Keep the
        // player armored so even the bot's first headshot cannot end the round.
        player.ResetVitals(100, 100, true);
        bool botDamagedPlayer = false;
        bool incomingTracerVerified = false;
        string incomingTracerDiagnostic = "no damaging bot shot report";
        System.Action<Cs2ShotReport> onBotShot = shot =>
        {
            if (shot.Attacker != target || shot.HealthDamage <= 0) return;
            incomingTracerVerified = HasIncomingWorldTracer(shot, bot,
                viewer.ViewCamera, out incomingTracerDiagnostic);
        };
        System.Action<Cs2Damageable, Cs2DamageResult> onBotHit = (body, hit) =>
        {
            if (hit.Attacker != target || hit.HealthDamage <= 0) return;
            botDamagedPlayer = true;
            bot.SetCombatActive(false);
        };
        match.ShotResolved += onBotShot;
        player.Damaged += onBotHit;
        bot.SetCombatActive(true);
        deadline = Time.realtimeSinceStartup + 12f;
        while (!botDamagedPlayer && player.IsAlive && match.ShotsCount &&
               Time.realtimeSinceStartup < deadline)
            yield return null;
        bot.SetCombatActive(false);
        player.Damaged -= onBotHit;
        match.ShotResolved -= onBotShot;
        if (!botDamagedPlayer || !player.IsAlive)
        {
            Fail("autonomous bot did not damage the player. health=" +
                player.Health + " phase=" + match.Phase +
                " shots=" + match.ShotsCount);
            yield break;
        }
        if (!incomingTracerVerified)
        {
            Fail("damaging bot shot lacked an incoming world tracer: " +
                incomingTracerDiagnostic);
            yield break;
        }

        player.ResetVitals(100, 0, false);
        if (!TryStageBotAhead(bot, viewer, player, navigation, playerFloor,
            out stagingDiagnostic))
        {
            Fail("could not restage the bot after its shot: " + stagingDiagnostic);
            yield break;
        }
        bot.SetCombatActive(false);
        // Seed equipment and spent ammunition before the survivor transition.
        // The match may already be live after navigation setup, so reopen the
        // inventory's buy window only for these test purchases.
        inventory.SetMoney(16000);
        inventory.SetBuyTime(20f);
        bool boughtAk = inventory.TryPurchase(new Cs2PurchaseRequest(
            "weapon_ak47", "AK-47", "rifle", 2700));
        bool boughtFlash = inventory.TryPurchase(new Cs2PurchaseRequest(
            "weapon_flashbang", "Flashbang", "grenade", 200));
        MethodInfo finishReload = typeof(FirstPersonViewmodel).GetMethod("FinishReload",
            BindingFlags.Instance | BindingFlags.NonPublic);
        if (!boughtAk || !boughtFlash || finishReload == null ||
            !inventory.TryEquipWeapon("weapon_ak47") ||
            !SetActiveAmmo(viewmodel, 4, 90))
        {
            Fail("could not set up magazine replacement check");
            yield break;
        }
        finishReload.Invoke(viewmodel, null);
        if (viewmodel.MagazineAmmo != 30 || viewmodel.ReserveAmmo != 60)
        {
            Fail("magazine reload did not discard the rounds left in the old AK magazine");
            yield break;
        }
        if (!SetActiveAmmo(viewmodel, 4, 12) ||
            !inventory.TryEquipWeapon("weapon_glock") ||
            !SetActiveAmmo(viewmodel, 2, 6))
        {
            Fail("could not seed a purchased AK, flashbang, and spent gun ammunition");
            yield break;
        }
        inventory.SetBuyTime(0f);
        inventory.SetMoney(1000);
        int before = target.Health;
        MethodInfo raiseShot = typeof(FirstPersonViewmodel).GetMethod("RaiseShot",
            BindingFlags.Instance | BindingFlags.NonPublic);
        if (raiseShot == null)
        {
            Fail("viewmodel shot hook is missing");
            yield break;
        }
        for (int attempt = 0; attempt < 4 && target.IsAlive && target.Health >= before; attempt++)
        {
            AimCameraAtBot(viewer.ViewCamera, target);
            raiseShot.Invoke(viewmodel, new object[] { "weapon_glock", false });
            if (attempt == 0 && !HasActiveShotEffects())
            {
                Fail("viewmodel shot did not create a muzzle flash and tracer");
                yield break;
            }
            if (target.Health < before) break;
            yield return new WaitForFixedUpdate();
        }
        if (!target.IsAlive || target.Health >= before)
        {
            Fail("viewmodel shot did not damage the bot. " + Trace(viewer, target));
            yield break;
        }

        Transform head = target.transform.Find("Head");
        Camera camera = viewer.ViewCamera;
        if (head == null || camera == null)
        {
            Fail("head or view camera is missing");
            yield break;
        }
        Vector3 direction = head.position - camera.transform.position;
        match.FireHitscan(camera.transform.position, direction, camera.transform.up,
            "weapon_ak47", false, player);
        if (target.IsAlive)
        {
            Fail("aimed AK shot left the bot at " + target.Health + ". " + Trace(viewer, target));
            yield break;
        }
        if (match.Phase != Cs2RoundPhase.RoundOver || match.TerroristScore != 1 ||
            match.CounterTerroristScore != 0)
        {
            Fail("round did not award the terrorist kill. phase=" + match.Phase +
                " score=" + match.CounterTerroristScore + "-" + match.TerroristScore);
            yield break;
        }
        if (!viewer.IsCombatLocked)
        {
            Fail("round reset did not freeze the player");
            yield break;
        }
        if (inventory.Money != 4550)
        {
            Fail("kill and round rewards left money at " + inventory.Money);
            yield break;
        }
        if (gameUi == null || gameUi.MatchOverlays == null ||
            gameUi.MatchOverlays.VisibleKillCount < 1 ||
            !gameUi.MatchOverlays.IsRoundWinVisible || !HasHeadshotMarker())
        {
            Fail("kill feed or round-win overlay did not record the headshot");
            yield break;
        }
        yield return null;
        Cs2Hud hud = viewer.GetComponent<Cs2Hud>();
        Transform firstCard = viewer.transform.Find(
            "CS2 HUD/Round kill cards/Enemy kill card 1");
        if (hud == null || match.RoundKills != 1 ||
            hud.DisplayedRoundKills != 1 || firstCard == null ||
            !firstCard.gameObject.activeSelf)
        {
            Fail("confirmed enemy kill did not draw one HUD card. round=" +
                match.RoundKills + " hud=" +
                (hud != null ? hud.DisplayedRoundKills : -1));
            yield break;
        }
        RawImage officialFlag = firstCard.Find("Official kill flag art")
            ?.GetComponent<RawImage>();
        RawImage headshotPip = firstCard.Find("Official default kill pip")
            ?.GetComponent<RawImage>();
        if (officialFlag == null || officialFlag.texture == null ||
            officialFlag.texture.name != "kill_1" ||
            officialFlag.material == null ||
            officialFlag.material.shader.name != "CS2/HUD Kill Flag Additive" ||
            headshotPip == null || headshotPip.texture == null ||
            headshotPip.texture.name != "kill_pip_headshot")
        {
            Fail("HUD kill flag art/pip mismatch: art=" +
                (officialFlag != null && officialFlag.texture != null
                    ? officialFlag.texture.name : "missing") +
                " shader=" + (officialFlag != null && officialFlag.material != null &&
                    officialFlag.material.shader != null
                    ? officialFlag.material.shader.name : "missing") +
                " pip=" + (headshotPip != null && headshotPip.texture != null
                    ? headshotPip.texture.name : "missing"));
            yield break;
        }
        if (CountScoreboardEliminationMarkers(gameUi, target.DisplayName) != 1)
        {
            Fail("eliminated bot was not marked dead on the scoreboard");
            yield break;
        }
        yield return new WaitForSecondsRealtime(0.18f);
        CaptureKillCardHud(viewer.ViewCamera, viewer.transform.Find("CS2 HUD"),
            "hud-kill-cards-flash.png");
        yield return new WaitForSecondsRealtime(0.65f);
        CaptureKillCardHud(viewer.ViewCamera, viewer.transform.Find("CS2 HUD"),
            "hud-kill-cards-settled.png");
        string killCardFailure = CaptureAdditionalKillCardStates(hud,
            viewer.ViewCamera, viewer.transform.Find("CS2 HUD"));
        if (killCardFailure != null)
        {
            Fail(killCardFailure);
            yield break;
        }
        deadline = Time.realtimeSinceStartup + 12f;
        while (match.Phase == Cs2RoundPhase.RoundOver && Time.realtimeSinceStartup < deadline)
            yield return null;
        if (match.Phase != Cs2RoundPhase.Buy || player.Health != 100 || viewer.IsCombatLocked ||
            !target.IsAlive)
        {
            Fail("round did not respawn. phase=" + match.Phase + " health=" + player.Health +
                " locked=" + viewer.IsCombatLocked + " botAlive=" + target.IsAlive);
            yield break;
        }
        yield return null;
        if (match.RoundKills != 0 || hud.DisplayedRoundKills != 0 ||
            firstCard.gameObject.activeSelf)
        {
            Fail("enemy kill cards did not reset for the next round");
            yield break;
        }
        if (CountScoreboardEliminationMarkers(gameUi, target.DisplayName) != 0)
        {
            Fail("scoreboard still marks a player dead after the next round respawn");
            yield break;
        }
        Cs2WeaponCatalog.WeaponInfo akInfo;
        Cs2WeaponCatalog.WeaponInfo glockInfo;
        if (inventory.GetWeaponId(FirstPersonViewmodel.WeaponSlot.Primary) != "weapon_ak47" ||
            !inventory.IsOwned("weapon_ak47") ||
            !inventory.IsOwned("weapon_flashbang") ||
            inventory.Grenades.Count != 1 || inventory.FlashbangCount != 1)
        {
            Fail("survivor round did not retain the purchased AK and flashbang");
            yield break;
        }
        if (!Cs2WeaponCatalog.TryGet("weapon_ak47", out akInfo) ||
            !Cs2WeaponCatalog.TryGet("weapon_glock", out glockInfo))
        {
            Fail("AK or Glock ammo profile was unavailable");
            yield break;
        }
        if (!inventory.TryEquipWeapon("weapon_ak47") ||
            viewmodel.MagazineAmmo != akInfo.MagazineSize ||
            viewmodel.ReserveAmmo != akInfo.ReserveAmmo)
        {
            Fail("survivor round did not restore AK ammunition. ammo=" +
                viewmodel.MagazineAmmo + "/" + viewmodel.ReserveAmmo);
            yield break;
        }
        if (!inventory.TryEquipWeapon("weapon_glock") ||
            viewmodel.MagazineAmmo != glockInfo.MagazineSize ||
            viewmodel.ReserveAmmo != glockInfo.ReserveAmmo)
        {
            Fail("survivor round did not restore Glock ammunition. ammo=" +
                viewmodel.MagazineAmmo + "/" + viewmodel.ReserveAmmo);
            yield break;
        }

        bool bought = inventory.TryPurchase(new Cs2PurchaseRequest(
            "item_kevlar", "Kevlar Vest", "armor", 650));
        if (!bought || player.Armor != 100 || !inventory.HasKevlar)
        {
            Fail("kevlar purchase did not fill armor. bought=" + bought +
                " armor=" + player.Armor + " buyTime=" + inventory.BuyTimeRemaining);
            yield break;
        }
        if (inventory.Money != 3900)
        {
            Fail("kevlar price left money at " + inventory.Money);
            yield break;
        }

        Cs2VictimOverlays victimOverlays = viewer.GetComponent<Cs2VictimOverlays>();
        if (victimOverlays == null)
        {
            Fail("local victim overlays are missing");
            yield break;
        }
        Vector3 blast = player.AimPoint + viewer.transform.right * 0.6f -
            Vector3.up * 0.15f;
        Quaternion cameraBeforeDamage = viewer.ViewCamera.transform.localRotation;
        Vector3 aimBeforeDamage;
        Vector3 ignoredAimUp;
        viewer.ReadAim(out aimBeforeDamage, out ignoredAimUp);
        Cs2LocalMatch.NotifyExplosion(blast, player.transform,
            "weapon_hegrenade", 25, 1.5f);
        if (player.Health >= 100 || victimOverlays.LastIndicatorDirection != 1)
        {
            Fail("self-inflicted HE did not show the right-side damage indicator. " +
                "health=" + player.Health + " direction=" +
                victimOverlays.LastIndicatorDirection);
            yield break;
        }
        Transform flashTransform = viewer.transform.Find(
            "CS2 victim feedback/Damage edge flash");
        RawImage flash = flashTransform != null
            ? flashTransform.GetComponent<RawImage>() : null;
        if (victimOverlays.CurrentDamageFlashOpacity <= 0f ||
            flash == null || flash.texture == null || flash.color.a <= 0f)
        {
            Fail("incoming damage did not show the screen-edge flash");
            yield break;
        }
        if (Quaternion.Angle(cameraBeforeDamage,
                viewer.ViewCamera.transform.localRotation) < 0.15f)
        {
            Fail("incoming damage did not kick the player camera");
            yield break;
        }
        Vector3 aimAfterDamage;
        viewer.ReadAim(out aimAfterDamage, out ignoredAimUp);
        if (Vector3.Angle(aimBeforeDamage, aimAfterDamage) < 0.15f)
        {
            Fail("incoming damage changed the camera without changing shot aim");
            yield break;
        }
        player.ResetVitals(100, 100, true);
        CharacterController fireController = player.GetComponent<CharacterController>();
        Vector3 fireFloor = player.transform.position;
        if (fireController != null) fireFloor.y = fireController.bounds.min.y;
        Vector3[] fireCells =
        {
            fireFloor,
            fireFloor + viewer.transform.right * 0.15f
        };
        bool[] fireSupported = { true, true };
        float[] fireIgnition = { 0f, 0f };
        Cs2LocalMatch.NotifyFire(fireCells, fireSupported, fireIgnition,
            1f, player.transform, "weapon_molotov", 7, 0.85f);
        if (player.Health != 93 || player.Armor != 100)
        {
            Fail("burning cells did not apply one armor-piercing fire tick. " +
                "health=" + player.Health + " armor=" + player.Armor);
            yield break;
        }
        fireIgnition[0] = 2f;
        fireIgnition[1] = 2f;
        Cs2LocalMatch.NotifyFire(fireCells, fireSupported, fireIgnition,
            1f, player.transform, "weapon_molotov", 7, 0.85f);
        if (player.Health != 93)
        {
            Fail("fire damaged the player before its cells ignited. health=" +
                player.Health);
            yield break;
        }
        player.ResetVitals(100, 100, true);
        victimOverlays.ResetForRound();
        target.Team = player.Team;
        Cs2DamageResult friendlyHit = player.ApplyHit(new Cs2Hit
        {
            Damage = 5,
            ArmorPenetration = 1f,
            WeaponId = "weapon_glock",
            Attacker = target,
            HitDirection = (player.transform.position -
                target.transform.position).normalized
        });
        target.Team = Cs2MatchTeam.CounterTerrorists;
        if (!friendlyHit.Applied || friendlyHit.HealthDamage <= 0 ||
            victimOverlays.LastIndicatorDirection < 0)
        {
            Fail("same-team damage did not show a directional indicator. " +
                "healthDamage=" + friendlyHit.HealthDamage + " direction=" +
                victimOverlays.LastIndicatorDirection);
            yield break;
        }
        player.ResetVitals(100, 100, true);
        victimOverlays.ResetForRound();

        player.ApplyHit(new Cs2Hit
        {
            Damage = 36,
            ArmorPenetration = 0.775f,
            WeaponId = "weapon_ak47",
            Attacker = target,
            HitDirection = (player.transform.position -
                target.transform.position).normalized
        });
        if (player.Health != 72 || player.Armor != 96)
        {
            Fail("armored AK hit left " + player.Health + " health and " + player.Armor + " armor");
            yield break;
        }
        if (victimOverlays == null || victimOverlays.LastIndicatorDirection < 0)
        {
            Fail("local damage did not show a directional indicator");
            yield break;
        }
        yield return null;
        Text healthLabel = FindText("Viewer health");
        Text clock = FindText("No round timer");
        if (healthLabel == null || healthLabel.text != "72" ||
            clock == null || clock.text == "--:--")
        {
            Fail("HUD did not show live health and clock. health=" +
                (healthLabel != null ? healthLabel.text : "missing") +
                " clock=" + (clock != null ? clock.text : "missing"));
            yield break;
        }

        inventory.SetBuyTime(0f);
        bool blocked = inventory.TryPurchase(new Cs2PurchaseRequest(
            "weapon_flashbang", "Flashbang", "grenade", 200));
        if (blocked)
        {
            Fail("buy window accepted a purchase after it was closed");
            yield break;
        }

        if (gameUi == null || gameUi.BuyMenu == null || !match.ShotsCount)
        {
            Fail("buy menu or damage phase was unavailable for death probe");
            yield break;
        }
        gameUi.OpenBuyMenu();
        if (!gameUi.BuyMenu.IsOpen)
        {
            Fail("buy menu did not open before lethal damage");
            yield break;
        }
        yield return null;
        if (match.ShotsCount)
        {
            Fail("buy menu did not block shots before lethal damage");
            yield break;
        }
        player.ApplyHit(new Cs2Hit
        {
            Damage = 400,
            ArmorPenetration = 1f,
            WeaponId = "weapon_glock",
            Attacker = target,
            HitDirection = (player.transform.position -
                target.transform.position).normalized
        });
        if (player.IsAlive || !viewer.IsCombatLocked || match.CounterTerroristScore != 1)
        {
            Fail("player death did not end the round. alive=" + player.IsAlive +
                " locked=" + viewer.IsCombatLocked + " ct=" + match.CounterTerroristScore);
            yield break;
        }
        if (gameUi.BuyMenu.IsOpen)
        {
            Fail("buy menu stayed open after local death");
            yield break;
        }
        gameUi.OpenBuyMenu();
        if (gameUi.BuyMenu.IsOpen)
        {
            Fail("public OpenBuyMenu reopened the buy menu after local death");
            yield break;
        }
        Cs2LocalDeathView deathView = viewer.GetComponent<Cs2LocalDeathView>();
        FirstPersonViewmodel firstPersonModel =
            viewer.GetComponent<FirstPersonViewmodel>();
        if (deathView == null || !deathView.IsActive || !deathView.HasCorpse ||
            !deathView.HasRagdoll || !viewer.IsDeathViewActive ||
            firstPersonModel == null || !firstPersonModel.IsDeathHidden ||
            victimOverlays == null || !victimOverlays.IsDeathPanelVisible)
        {
            Fail("death feedback missing. view=" +
                (deathView != null && deathView.IsActive) +
                " corpse=" + (deathView != null && deathView.HasCorpse) +
                " ragdoll=" + (deathView != null && deathView.HasRagdoll) +
                " handsHidden=" + (firstPersonModel != null &&
                    firstPersonModel.IsDeathHidden) +
                " panel=" + (victimOverlays != null &&
                    victimOverlays.IsDeathPanelVisible));
            yield break;
        }
        yield return null;
        Transform hudCanvas = viewer.transform.Find("CS2 HUD");
        Text killerName = FindText("Killer name");
        Text taken = FindText("Damage taken text");
        Text given = FindText("Damage given text");
        if (hudCanvas == null || hudCanvas.gameObject.activeSelf ||
            killerName == null || killerName.text != target.DisplayName ||
            taken == null || !taken.text.Contains("Damage taken") ||
            given == null || !given.text.Contains("Damage given"))
        {
            Fail("death HUD or killer/damage rows incorrect. hud=" +
                (hudCanvas != null && hudCanvas.gameObject.activeSelf) +
                " killer=" + (killerName != null ? killerName.text : "missing") +
                " taken=" + (taken != null ? taken.text : "missing") +
                " given=" + (given != null ? given.text : "missing"));
            yield break;
        }
        Vector3 cameraAtDeath = viewer.ViewCamera.transform.position;
        yield return new WaitForSecondsRealtime(0.55f);
        if (SystemInfo.graphicsDeviceType !=
            UnityEngine.Rendering.GraphicsDeviceType.Null)
        {
            string screenshot = Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", "Logs", "death-feedback-panel.png"));
            // ScreenCaptureModule is not a compile reference for this project.
            // The optional visual probe can still use its runtime API.
            try
            {
                System.Type captureType = System.Type.GetType(
                    "UnityEngine.ScreenCapture, UnityEngine.ScreenCaptureModule");
                MethodInfo capture = captureType != null ? captureType.GetMethod(
                    "CaptureScreenshot", new[] { typeof(string) }) : null;
                if (capture != null)
                {
                    capture.Invoke(null, new object[] { screenshot });
                    Debug.Log("CS2 Viewer: death feedback screenshot " + screenshot);
                }
            }
            catch (System.Exception exception)
            {
                Debug.LogWarning("CS2 Viewer: optional death screenshot unavailable: " +
                    exception.Message);
            }
        }
        yield return new WaitForSecondsRealtime(0.35f);
        if (Vector3.Distance(cameraAtDeath,
            viewer.ViewCamera.transform.position) < 0.35f)
        {
            Fail("death camera did not move to show the ragdoll");
            yield break;
        }
        if (inventory.Money != 5300)
        {
            Fail("loss bonus left money at " + inventory.Money);
            yield break;
        }

        deadline = Time.realtimeSinceStartup + 12f;
        while ((player.Health == 0 || viewer.IsCombatLocked) &&
               Time.realtimeSinceStartup < deadline)
            yield return null;
        float drift = Vector3.Distance(viewer.transform.position, spawn);
        if (player.Health != 100 || viewer.IsCombatLocked || drift > 0.35f)
        {
            Fail("respawn did not restore the player. health=" + player.Health +
                " locked=" + viewer.IsCombatLocked + " drift=" + drift.ToString("0.00"));
            yield break;
        }
        yield return null;
        hudCanvas = viewer.transform.Find("CS2 HUD");
        if (deathView.IsActive || deathView.HasCorpse || viewer.IsDeathViewActive ||
            firstPersonModel.IsDeathHidden || victimOverlays.IsDeathPanelVisible ||
            victimOverlays.LastIndicatorDirection >= 0 ||
            hudCanvas == null || !hudCanvas.gameObject.activeSelf)
        {
            Fail("death feedback did not reset on respawn");
            yield break;
        }
        if (inventory.GetWeaponId(FirstPersonViewmodel.WeaponSlot.Primary) != null ||
            inventory.GetWeaponId(FirstPersonViewmodel.WeaponSlot.Secondary) != "weapon_glock" ||
            inventory.GetWeaponId(FirstPersonViewmodel.WeaponSlot.Melee) != "weapon_knife" ||
            inventory.ActiveWeaponId != "weapon_glock")
        {
            Fail("death round did not restore the Glock and knife starting loadout");
            yield break;
        }
        if (inventory.IsOwned("weapon_ak47") || inventory.TryEquipWeapon("weapon_ak47") ||
            inventory.IsOwned("weapon_flashbang") || inventory.Grenades.Count != 0 ||
            inventory.FlashbangCount != 0 || inventory.HasKevlar ||
            inventory.HasHelmet || inventory.HasDefuseKit || player.Armor != 0)
        {
            Fail("death round kept purchased weapon, grenade, or armor");
            yield break;
        }
        if (viewmodel.MagazineAmmo != glockInfo.MagazineSize ||
            viewmodel.ReserveAmmo != glockInfo.ReserveAmmo)
        {
            Fail("death round did not restore default Glock ammunition. ammo=" +
                viewmodel.MagazineAmmo + "/" + viewmodel.ReserveAmmo);
            yield break;
        }

        match.ConfigureBots(2, 3);
        yield return new WaitForFixedUpdate();
        if (match.BotCount != 5)
        {
            Fail("multi-bot round created " + match.BotCount + " bots instead of five");
            yield break;
        }
        Vector3[] botStarts = new Vector3[match.BotCount];
        for (int i = 0; i < match.BotCount; i++)
        {
            Cs2Bot member = match.GetBot(i);
            Cs2MatchTeam expectedTeam = i < 2
                ? Cs2MatchTeam.Terrorists : Cs2MatchTeam.CounterTerrorists;
            if (member == null || member.Body == null || !member.gameObject.activeInHierarchy ||
                !member.Body.IsAlive || member.Body.Team != expectedTeam ||
                !NearOfficialSpawn(member.transform.position,
                    Cs2BotSpawns.GetCandidates(match.gameObject.scene.name, expectedTeam)) ||
                !navigation.TrySample(member.transform.position, 0.7f, out Vector3 sampled))
            {
                Fail("bot " + i + " did not respawn alive on its team navigation surface");
                yield break;
            }
            botStarts[i] = member.transform.position;
        }

        deadline = Time.realtimeSinceStartup + 8f;
        while (match.Phase == Cs2RoundPhase.Buy && Time.realtimeSinceStartup < deadline)
            yield return null;
        if (match.Phase != Cs2RoundPhase.Live)
        {
            Fail("multi-bot round did not enter live play. phase=" + match.Phase);
            yield break;
        }

        bool moved = false;
        float maxTravel = 0f;
        deadline = Time.realtimeSinceStartup + 8f;
        while (!moved && match.Phase == Cs2RoundPhase.Live &&
               Time.realtimeSinceStartup < deadline)
        {
            for (int i = 0; i < match.BotCount; i++)
            {
                Cs2Bot member = match.GetBot(i);
                if (member == null || !member.gameObject.activeInHierarchy ||
                    member.Body == null || !member.Body.IsAlive) continue;
                Vector3 travel = member.transform.position - botStarts[i];
                travel.y = 0f;
                maxTravel = Mathf.Max(maxTravel, travel.magnitude);
                if (travel.magnitude >= 0.75f) moved = true;
            }
            if (!moved) yield return null;
        }
        if (!moved)
        {
            Fail("no bot traversed 0.75 m after live play began. maxTravel=" +
                maxTravel.ToString("0.00") + " phase=" + match.Phase);
            yield break;
        }

        Debug.Log("CS2 Viewer: bot combat play probe passed.");
        Finish(0);
    }

    internal static bool TryStageBotAhead(Cs2Bot bot, FirstPersonViewer viewer,
        Cs2Damageable player, Cs2BotNavigation navigation, Vector3 playerFloor,
        out string diagnostic)
    {
        diagnostic = "camera or bot missing";
        Camera camera = viewer.ViewCamera;
        if (camera == null || bot == null || bot.Body == null) return false;
        Vector3 spawn = viewer.transform.position;
        Vector3 forward = camera.transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.01f) forward = viewer.transform.forward;
        forward.y = 0f;
        forward.Normalize();
        float[] distances = { 2.25f, 3.25f, 4.5f, 6f, 8f };
        float[] angles = { 0f, 45f, -45f, 90f, -90f, 135f, -135f, 180f,
            22.5f, -22.5f, 67.5f, -67.5f, 112.5f, -112.5f,
            157.5f, -157.5f };
        NavMeshPath path = new NavMeshPath();
        int noSurface = 0;
        int wrongLevel = 0;
        int noPath = 0;
        int outOfRange = 0;
        int blocked = 0;
        int blockedBotSight = 0;
        string firstBlocker = null;
        string firstBotSightBlocker = null;

        foreach (float distance in distances)
        {
            foreach (float angle in angles)
            {
                Vector3 desired = spawn + Quaternion.Euler(0f, angle, 0f) * forward * distance;
                if (!navigation.TrySample(desired, 1.2f, out Vector3 floor))
                {
                    noSurface++;
                    continue;
                }
                if (Mathf.Abs(floor.y - playerFloor.y) > 1.2f)
                {
                    wrongLevel++;
                    continue;
                }
                if (!navigation.TryPath(playerFloor, floor, path))
                {
                    noPath++;
                    continue;
                }

                Vector3 botFeet = floor + Vector3.up * 0.08f;
                Vector3 towardsBot = botFeet - spawn;
                towardsBot.y = 0f;
                if (towardsBot.magnitude < 1.8f || towardsBot.magnitude > 9f)
                {
                    outOfRange++;
                    continue;
                }

                Quaternion facing = Quaternion.LookRotation(-towardsBot.normalized, Vector3.up);
                bot.Spawn(botFeet, facing, bot.Body.Team);
                bot.SetCombatActive(false);
                viewer.Teleport(spawn, Quaternion.LookRotation(towardsBot.normalized, Vector3.up));
                AimCameraAtBot(camera, bot.Body);
                Physics.SyncTransforms();
                if (FirstImpactIsBot(camera.transform.position, camera.transform.forward,
                    bot.Body, 11f, out string blocker))
                {
                    Vector3 botEye = bot.transform.position + Vector3.up * 1.58f;
                    Vector3 toPlayer = player.AimPoint - botEye;
                    if (FirstImpactIsPlayer(botEye, toPlayer.normalized,
                        toPlayer.magnitude + 0.15f, bot, player,
                        out string botSightBlocker))
                        return true;
                    blockedBotSight++;
                    if (firstBotSightBlocker == null)
                        firstBotSightBlocker = botSightBlocker;
                    continue;
                }
                blocked++;
                if (firstBlocker == null) firstBlocker = blocker;
            }
        }
        diagnostic = "player=" + spawn.ToString("0.00") +
            " floor=" + playerFloor.ToString("0.00") +
            " forward=" + forward.ToString("0.00") +
            " noSurface=" + noSurface + " wrongLevel=" + wrongLevel +
            " noPath=" + noPath + " range=" + outOfRange +
            " blocked=" + blocked + " firstBlocker=" + (firstBlocker ?? "none") +
            " blockedBotSight=" + blockedBotSight +
            " firstBotSightBlocker=" + (firstBotSightBlocker ?? "none");
        return false;
    }

    private static void AimCameraAtBot(Camera camera, Cs2Damageable botBody)
    {
        if (camera == null || botBody == null) return;
        Vector3 torso = botBody.transform.position + Vector3.up * 1.0f;
        Vector3 direction = torso - camera.transform.position;
        if (direction.sqrMagnitude > 0.001f)
        {
            FirstPersonViewer viewer = camera.GetComponentInParent<FirstPersonViewer>();
            if (viewer != null) viewer.SetAimDirection(direction);
            else camera.transform.rotation = Quaternion.LookRotation(direction, Vector3.up);
        }
    }

    private static bool FirstImpactIsBot(Vector3 origin, Vector3 direction,
        Cs2Damageable botBody, float range, out string blocker)
    {
        RaycastHit[] hits = Physics.RaycastAll(origin, direction, range,
            Cs2LocalMatch.HitMask, QueryTriggerInteraction.Ignore);
        float nearestDistance = float.PositiveInfinity;
        Collider nearest = null;
        for (int i = 0; i < hits.Length; i++)
        {
            Collider collider = hits[i].collider;
            if (collider == null ||
                collider.GetComponentInParent<FirstPersonViewer>() != null ||
                hits[i].distance >= nearestDistance)
                continue;
            nearestDistance = hits[i].distance;
            nearest = collider;
        }
        blocker = nearest != null ? nearest.name + "@" +
            nearestDistance.ToString("0.00") : "no collider";
        return nearest != null &&
            nearest.GetComponentInParent<Cs2Damageable>() == botBody;
    }

    private static bool FirstImpactIsPlayer(Vector3 origin, Vector3 direction,
        float range, Cs2Bot bot, Cs2Damageable player, out string blocker)
    {
        RaycastHit[] hits = Physics.RaycastAll(origin, direction, range,
            Cs2LocalMatch.HitMask, QueryTriggerInteraction.Ignore);
        float nearestDistance = float.PositiveInfinity;
        Collider nearest = null;
        for (int i = 0; i < hits.Length; i++)
        {
            Collider collider = hits[i].collider;
            if (collider == null || collider.transform.IsChildOf(bot.transform) ||
                hits[i].distance >= nearestDistance)
                continue;
            nearestDistance = hits[i].distance;
            nearest = collider;
        }
        blocker = nearest != null ? nearest.name + "@" +
            nearestDistance.ToString("0.00") : "no collider";
        return nearest != null &&
            nearest.GetComponentInParent<Cs2Damageable>() == player;
    }

    private static bool NearOfficialSpawn(Vector3 position, Vector3[] estimates)
    {
        for (int i = 0; i < estimates.Length; i++)
            if (Vector3.Distance(position, estimates[i]) <= 1.4f) return true;
        return false;
    }

    private static string CheckArmorFormula()
    {
        int health;
        int armor;
        Cs2Damageable.ResolveArmor(36, 100, false, false, 0.775f, out health, out armor);
        if (health != 28 || armor != 4)
            return "armor formula expected 28/4, got " + health + "/" + armor;
        Cs2Damageable.ResolveArmor(144, 100, false, true, 0.775f, out health, out armor);
        if (health != 144 || armor != 0)
            return "helmetless headshot expected full damage, got " + health + "/" + armor;
        return null;
    }

    private static bool SetActiveAmmo(FirstPersonViewmodel viewmodel,
        int magazine, int reserve)
    {
        FieldInfo activeField = typeof(FirstPersonViewmodel).GetField("activeWeapon",
            BindingFlags.Instance | BindingFlags.NonPublic);
        object active = activeField != null ? activeField.GetValue(viewmodel) : null;
        if (active == null) return false;
        FieldInfo magazineField = active.GetType().GetField("Magazine",
            BindingFlags.Instance | BindingFlags.Public);
        FieldInfo reserveField = active.GetType().GetField("Reserve",
            BindingFlags.Instance | BindingFlags.Public);
        if (magazineField == null || reserveField == null) return false;
        magazineField.SetValue(active, magazine);
        reserveField.SetValue(active, reserve);
        return viewmodel.MagazineAmmo == magazine && viewmodel.ReserveAmmo == reserve;
    }

    private static bool HasActiveShotEffects()
    {
        GameObject effects = GameObject.Find("CS2 Shot Effects");
        if (effects == null) return false;
        bool flash = false;
        bool tracer = false;
        foreach (Transform child in effects.transform)
        {
            if (!child.gameObject.activeSelf) continue;
            if (child.name == "Muzzle flash") flash = true;
            if (child.name == "Bullet tracer") tracer = true;
        }
        return flash && tracer;
    }

    private static bool HasIncomingWorldTracer(Cs2ShotReport shot, Cs2Bot bot,
        Camera camera, out string diagnostic)
    {
        diagnostic = "camera or bot muzzle missing";
        if (camera == null || bot == null) return false;
        Vector3 listener = camera.transform.position;
        // The verified shot must have resolved at the player, rather than
        // relying on any tracer left by a different shooter or an earlier miss.
        if ((shot.FirstPelletEnd - listener).sqrMagnitude > 2.25f)
        {
            diagnostic = "resolved first pellet ended away from player";
            return false;
        }

        GameObject effects = GameObject.Find("CS2 Shot Effects");
        if (effects == null)
        {
            diagnostic = "shot effects root missing";
            return false;
        }
        Vector3 expectedMuzzle = bot.MuzzleTransform != null
            ? bot.MuzzleTransform.position : shot.Origin;
        int tracerCount = 0;
        string firstTracer = "none";
        foreach (Transform child in effects.transform)
        {
            if (child.name == "Bullet tracer")
            {
                tracerCount++;
                LineRenderer candidate = child.GetComponent<LineRenderer>();
                if (firstTracer == "none")
                    firstTracer = "active=" + child.gameObject.activeSelf +
                        " layer=" + child.gameObject.layer +
                        " enabled=" + (candidate != null && candidate.enabled) +
                        " width=" + (candidate != null ? candidate.endWidth : 0f) +
                        " start=" + (candidate != null && candidate.positionCount > 0
                            ? candidate.GetPosition(0).ToString() : "none") +
                        " end=" + (candidate != null && candidate.positionCount > 1
                            ? candidate.GetPosition(1).ToString() : "none");
            }
            if (child.name != "Bullet tracer" || !child.gameObject.activeSelf ||
                child.gameObject.layer != 0) continue;
            LineRenderer line = child.GetComponent<LineRenderer>();
            if (line == null || !line.enabled || line.positionCount < 2 ||
                line.endWidth < 0.0135f) continue;
            Vector3 start = line.GetPosition(0);
            Vector3 lead = line.GetPosition(1) - start;
            // ShotResolved fires immediately after presentation. A freshly
            // launched tracer has only its short seed segment; an old tracer
            // from a prior bot miss has already moved along the path.
            if (!line.useWorldSpace || lead.sqrMagnitude < 0.0001f ||
                lead.sqrMagnitude > 0.0289f ||
                (start - expectedMuzzle).sqrMagnitude > 0.25f) continue;
            Vector3 lineDirection = lead.normalized;
            Vector3 towardPlayer = listener - start;
            float forwardDistance = Vector3.Dot(towardPlayer, lineDirection);
            if (forwardDistance <= 0f ||
                Vector3.Dot(lineDirection, shot.FirstPelletDirection) < 0.5f)
                continue;
            Vector3 closest = start + lineDirection * forwardDistance;
            if ((listener - closest).sqrMagnitude > 2.25f) continue;
            diagnostic = null;
            return true;
        }
        diagnostic = "no incoming-width world-layer tracer from the bot barrel toward the player; " +
            "count=" + tracerCount + " first=" + firstTracer +
            " expectedMuzzle=" + expectedMuzzle;
        return false;
    }

    private static bool HasHeadshotMarker()
    {
        RawImage[] icons = FindObjectsOfType<RawImage>();
        for (int i = 0; i < icons.Length; i++)
            if (icons[i] != null && icons[i].name == "Headshot marker" &&
                icons[i].texture != null) return true;
        return false;
    }

    private static int CountScoreboardEliminationMarkers(Cs2GameUi gameUi,
        string playerName)
    {
        if (gameUi == null || gameUi.Scoreboard == null) return -1;
        int count = 0;
        Text[] labels = gameUi.Scoreboard.GetComponentsInChildren<Text>(true);
        for (int i = 0; i < labels.Length; i++)
        {
            Text marker = labels[i];
            if (marker == null || marker.name != "Eliminated player marker")
                continue;
            Transform row = marker.transform.parent;
            if (row == null || !row.gameObject.activeSelf) continue;
            Text[] rowLabels = row.GetComponentsInChildren<Text>(true);
            for (int j = 0; j < rowLabels.Length; j++)
                if (rowLabels[j] != null && rowLabels[j].name == "Player name" &&
                    rowLabels[j].text == playerName)
                {
                    count++;
                    break;
                }
        }
        return count;
    }

    private static void CaptureKillCardHud(Camera camera, Transform hudRoot,
        string fileName)
    {
        Canvas hudCanvas = hudRoot != null ? hudRoot.GetComponent<Canvas>() : null;
        if (camera == null || hudCanvas == null || SystemInfo.graphicsDeviceType ==
            UnityEngine.Rendering.GraphicsDeviceType.Null) return;
        const int width = 1920;
        const int height = 1080;
        RenderTexture target = RenderTexture.GetTemporary(width, height, 24,
            RenderTextureFormat.ARGB32);
        RenderTexture previousTarget = camera.targetTexture;
        RenderTexture previousActive = RenderTexture.active;
        RenderMode previousMode = hudCanvas.renderMode;
        Camera previousWorldCamera = hudCanvas.worldCamera;
        float previousPlaneDistance = hudCanvas.planeDistance;
        UniversalAdditionalCameraData baseData =
            camera.GetUniversalAdditionalCameraData();
        Camera[] previousStack = new Camera[baseData.cameraStack.Count];
        baseData.cameraStack.CopyTo(previousStack);
        Texture2D screenshot = null;
        try
        {
            baseData.cameraStack.Clear();
            camera.targetTexture = target;
            hudCanvas.renderMode = RenderMode.ScreenSpaceCamera;
            hudCanvas.worldCamera = camera;
            hudCanvas.planeDistance = Mathf.Max(1f, camera.nearClipPlane + 0.1f);
            Canvas.ForceUpdateCanvases();
            camera.Render();
            RenderTexture.active = target;
            screenshot = new Texture2D(width, height, TextureFormat.RGB24, false);
            screenshot.ReadPixels(new Rect(0f, 0f, width, height), 0, 0);
            screenshot.Apply();
            string path = Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", "Logs", fileName));
            File.WriteAllBytes(path, screenshot.EncodeToPNG());
            Debug.Log("CS2 Viewer: kill card screenshot " + path);
        }
        catch (System.Exception exception)
        {
            Debug.LogWarning("CS2 Viewer: optional kill card screenshot unavailable: " +
                exception.Message);
        }
        finally
        {
            hudCanvas.renderMode = previousMode;
            hudCanvas.worldCamera = previousWorldCamera;
            hudCanvas.planeDistance = previousPlaneDistance;
            baseData.cameraStack.Clear();
            for (int i = 0; i < previousStack.Length; i++)
                baseData.cameraStack.Add(previousStack[i]);
            camera.targetTexture = previousTarget;
            RenderTexture.active = previousActive;
            RenderTexture.ReleaseTemporary(target);
            if (screenshot != null) UnityEngine.Object.Destroy(screenshot);
        }
    }

    private static string CaptureAdditionalKillCardStates(Cs2Hud hud,
        Camera camera, Transform hudRoot)
    {
        Transform deck = hudRoot != null ? hudRoot.Find("Round kill cards") : null;
        MethodInfo setCount = typeof(Cs2Hud).GetMethod("SetRoundKillCount",
            BindingFlags.Instance | BindingFlags.NonPublic);
        MethodInfo animate = typeof(Cs2Hud).GetMethod("AnimateKillCards",
            BindingFlags.Instance | BindingFlags.NonPublic);
        FieldInfo drawTimesField = typeof(Cs2Hud).GetField("killCardDrawTimes",
            BindingFlags.Instance | BindingFlags.NonPublic);
        if (hud == null || deck == null || setCount == null || animate == null ||
            drawTimesField == null)
            return "kill card fan could not be prepared for capture";
        RectTransform medallion = hudRoot.Find("Team medallion") as RectTransform;
        if (medallion == null ||
            deck.GetSiblingIndex() >= medallion.GetSiblingIndex() ||
            ((RectTransform)deck).anchoredPosition.y >= medallion.anchoredPosition.y)
            return "kill cards are not tucked behind the team logo";
        float[] drawTimes = drawTimesField.GetValue(hud) as float[];
        if (drawTimes == null || drawTimes.Length < 2)
            return "kill card fan draw times are unavailable";

        string failure = null;
        try
        {
            setCount.Invoke(hud, new object[] { 2, true });
            drawTimes[1] = Time.unscaledTime - 0.18f;
            animate.Invoke(hud, null);
            failure = ValidateKillCardFan(hud, deck, 2);
            RawImage secondFlash = deck.Find("Enemy kill card 2/Flag white flash")
                ?.GetComponent<RawImage>();
            Image beam = hudRoot.Find("Kill card light beam")
                ?.GetComponent<Image>();
            Image beamBorder = hudRoot.Find("Kill card light beam border")
                ?.GetComponent<Image>();
            RectTransform newestCard = deck.Find("Enemy kill card 2") as RectTransform;
            if (failure == null && (secondFlash == null ||
                secondFlash.color.a < 0.5f || beam == null ||
                beam.color.a < 0.1f || beamBorder == null ||
                beamBorder.color.a < 0.1f))
                failure = "second kill card did not show its active flash";
            if (failure == null && (newestCard == null ||
                Quaternion.Angle(beam.rectTransform.localRotation,
                    newestCard.localRotation) > 0.1f ||
                Quaternion.Angle(beamBorder.rectTransform.localRotation,
                    newestCard.localRotation) > 0.1f ||
                Mathf.Abs(beam.rectTransform.anchoredPosition.x -
                    newestCard.anchoredPosition.x) > 0.1f))
                failure = "kill beam did not follow the newest card's angle and position";
            if (failure == null)
            {
                CaptureKillCardHud(camera, hudRoot,
                    "hud-kill-cards-2-flash.png");
                hud.SetTeam(true);
                animate.Invoke(hud, null);
                RawImage ctArt = deck.Find("Enemy kill card 2/Official kill flag art")
                    ?.GetComponent<RawImage>();
                Text ctMoney = hudRoot.Find("Buy balance")?.GetComponent<Text>();
                Text ctHealth = hudRoot.Find("Viewer health")?.GetComponent<Text>();
                Text ctReserve = hudRoot.Find("Reserve ammunition")?.GetComponent<Text>();
                Image ctBaseline = hudRoot.Find("Left tactical baseline")
                    ?.GetComponent<Image>();
                if (beam.color.b <= beam.color.r ||
                    beamBorder.color.b <= beamBorder.color.r ||
                    ctArt == null || ctArt.color.b <= ctArt.color.r ||
                    ctMoney == null || ctMoney.color.b <= ctMoney.color.r ||
                    ctHealth == null || ctHealth.color.b <= ctHealth.color.r ||
                    ctReserve == null || ctReserve.color.b <= ctReserve.color.r ||
                    ctBaseline == null || ctBaseline.color.b <= ctBaseline.color.r)
                    failure = "CT kill effect and combat HUD did not share the blue team color";
                else
                    CaptureKillCardHud(camera, hudRoot,
                        "hud-kill-cards-ct-2-flash.png");
                hud.SetTeam(false);
                animate.Invoke(hud, null);
            }

            // Settle the same second card before the two-card fan capture.
            drawTimes[1] = Time.unscaledTime - 1f;
            for (int frame = 0; frame < 24; frame++)
                animate.Invoke(hud, null);
            int[] counts = { 2, 3, 5, 6, 7 };
            for (int i = 0; failure == null && i < counts.Length; i++)
            {
                int count = counts[i];
                // These are display-only states. The match still owns one real
                // kill, so restore its HUD count before the next Update.
                setCount.Invoke(hud, new object[] { count, false });
                for (int frame = 0; frame < 24; frame++)
                    animate.Invoke(hud, null);
                failure = ValidateKillCardFan(hud, deck, count);
                if (failure != null) break;
                CaptureKillCardHud(camera, hudRoot,
                    "hud-kill-cards-" + count + "-settled.png");
            }
        }
        catch (System.Exception exception)
        {
            failure = "kill card fan capture failed: " + exception.Message;
        }

        try
        {
            setCount.Invoke(hud, new object[] { 1, false });
            for (int frame = 0; frame < 24; frame++)
                animate.Invoke(hud, null);
            string restoredFailure = ValidateKillCardFan(hud, deck, 1);
            if (restoredFailure != null) failure = restoredFailure;
            RawImage firstPip = deck.Find("Enemy kill card 1/Official default kill pip")
                ?.GetComponent<RawImage>();
            if (firstPip == null || firstPip.texture == null ||
                firstPip.texture.name != "kill_pip_headshot")
                failure = "real headshot pip was lost after kill card fan capture";
        }
        catch (System.Exception exception)
        {
            failure = "kill card fan could not restore the real one-kill state: " +
                exception.Message;
        }
        return failure;
    }

    private static string ValidateKillCardFan(Cs2Hud hud, Transform deck,
        int count)
    {
        if (hud.DisplayedRoundKills != count)
            return "kill card fan count was " + hud.DisplayedRoundKills +
                " instead of " + count;
        RectTransform previous = null;
        for (int i = 0; i < 5; i++)
        {
            Transform card = deck.Find("Enemy kill card " + (i + 1));
            bool expectedActive = count <= 5 && i < count;
            if (card == null || card.gameObject.activeSelf != expectedActive)
                return "kill card " + (i + 1) + " visibility did not match " +
                    count + " kills";
            if (!expectedActive) continue;
            RectTransform rect = card as RectTransform;
            RawImage art = card.Find("Official kill flag art")
                ?.GetComponent<RawImage>();
            if (rect == null || art == null || art.texture == null ||
                art.texture.name != "kill_" + (i + 1))
                return "kill card " + (i + 1) + " lost its numbered art";
            if (previous != null &&
                (rect.anchoredPosition - previous.anchoredPosition).sqrMagnitude <
                    0.01f &&
                Mathf.Abs(Mathf.DeltaAngle(rect.localEulerAngles.z,
                    previous.localEulerAngles.z)) < 0.1f)
                return "kill cards " + i + " and " + (i + 1) +
                    " have coincident silhouettes";
            previous = rect;
        }
        Transform extra = deck.Find("Enemy kill extra card");
        bool expectedExtra = count > 5;
        if (extra == null || extra.gameObject.activeSelf != expectedExtra)
            return "overflow kill card visibility did not match " + count +
                " kills";
        if (expectedExtra)
        {
            RectTransform rect = extra as RectTransform;
            RawImage art = extra.Find("Official kill flag art")
                ?.GetComponent<RawImage>();
            Text total = extra.Find("Extra kill count")?.GetComponent<Text>();
            if (rect == null || art == null || art.texture == null ||
                art.texture.name != "kill_extra" || total == null ||
                total.text != count.ToString())
                return "overflow kill card lost its art or total";
            if (previous != null &&
                (rect.anchoredPosition - previous.anchoredPosition).sqrMagnitude <
                    0.01f &&
                Mathf.Abs(Mathf.DeltaAngle(rect.localEulerAngles.z,
                    previous.localEulerAngles.z)) < 0.1f)
                return "overflow kill card coincided with the fifth card";
        }
        return null;
    }

    private static Text FindText(string objectName)
    {
        Text[] labels = FindObjectsOfType<Text>();
        for (int i = 0; i < labels.Length; i++)
            if (labels[i] != null && labels[i].name == objectName) return labels[i];
        return null;
    }

    private static string Trace(FirstPersonViewer viewer, Cs2Damageable target)
    {
        Camera camera = viewer.ViewCamera;
        StringBuilder text = new StringBuilder();
        text.Append("bot=");
        text.Append(target.transform.position.ToString("0.00"));
        text.Append(" health=");
        text.Append(target.Health);
        if (camera == null) return text.ToString();
        text.Append(" camera=");
        text.Append(camera.transform.position.ToString("0.00"));
        text.Append(" forward=");
        text.Append(camera.transform.forward.ToString("0.00"));
        RaycastHit[] hits = Physics.RaycastAll(camera.transform.position,
            camera.transform.forward, 30f, Cs2LocalMatch.HitMask, QueryTriggerInteraction.Ignore);
        text.Append(" hits=");
        text.Append(hits.Length);
        int limit = Mathf.Min(4, hits.Length);
        for (int i = 0; i < limit; i++)
        {
            text.Append(" [");
            text.Append(hits[i].collider != null ? hits[i].collider.name : "null");
            text.Append(" ");
            text.Append(hits[i].distance.ToString("0.00"));
            text.Append("]");
        }
        return text.ToString();
    }

    private static void Fail(string message)
    {
        Debug.LogError("CS2 Viewer: bot combat play probe failed: " + message);
        Finish(1);
    }

    private static void Finish(int exitCode)
    {
        SessionState.SetBool(ArmKey, false);
        if (Application.isBatchMode) EditorApplication.Exit(exitCode);
    }
}
#endif
