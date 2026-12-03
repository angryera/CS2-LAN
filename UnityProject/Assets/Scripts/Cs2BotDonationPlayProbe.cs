#if UNITY_EDITOR
using System;
using System.Collections;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>Checks that an offline teammate collects a donated firearm, while
/// opponents and bots with an occupied slot leave it on the ground.</summary>
public sealed class Cs2BotDonationPlayProbe : MonoBehaviour
{
    private const string ArmKey = "Cs2.BotDonationPlayProbe.Armed";
    private static double armedAt;

    [MenuItem("Tools/CS2 Viewer/Probe Bot Donation")]
    public static void RunBatch()
    {
        SessionState.SetBool(ArmKey, true);
        EditorSceneManager.OpenScene("Assets/Scenes/de_dust2.unity");
        EditorApplication.EnterPlaymode();
    }

    [InitializeOnLoadMethod]
    private static void ArmWatchdog()
    {
        if (!SessionState.GetBool(ArmKey, false)) return;
        armedAt = EditorApplication.timeSinceStartup;
        EditorApplication.update -= Watchdog;
        EditorApplication.update += Watchdog;
    }

    private static void Watchdog()
    {
        if (!SessionState.GetBool(ArmKey, false))
        {
            EditorApplication.update -= Watchdog;
            return;
        }
        if (EditorApplication.timeSinceStartup - armedAt >= 150d)
            Fail("timed out");
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        if (!SessionState.GetBool(ArmKey, false) ||
            FindObjectOfType<Cs2BotDonationPlayProbe>() != null) return;
        new GameObject("Bot donation play probe")
            .AddComponent<Cs2BotDonationPlayProbe>();
    }

    private void Start() => StartCoroutine(Run());

    private IEnumerator Run()
    {
        float deadline = Time.realtimeSinceStartup + 120f;
        Cs2LocalMatch match = null;
        Cs2BotNavigation navigation = null;
        while (Time.realtimeSinceStartup < deadline)
        {
            match = Cs2LocalMatch.Instance;
            navigation = FindObjectOfType<Cs2BotNavigation>();
            if (match != null && match.IsRunning && match.PlayerBody != null &&
                navigation != null) break;
            yield return null;
        }
        Require(match != null && match.IsRunning && navigation != null,
            "local match did not initialize");
        Cs2Damageable player = match.PlayerBody;
        Cs2WeaponInventory inventory = match.GetComponent<Cs2WeaponInventory>();
        Require(player != null && player.IsAlive && inventory != null,
            "local player inventory is unavailable");

        Cs2MatchTeam team = player.Team;
        string pistol = team == Cs2MatchTeam.CounterTerrorists
            ? "weapon_usp_silencer" : "weapon_glock";
        string rifle = team == Cs2MatchTeam.CounterTerrorists
            ? "weapon_m4a1" : "weapon_ak47";
        int price;
        Require(Cs2BuyMenu.TryGetItemPrice(rifle, out price),
            "rifle price is unavailable");
        inventory.SetMoney(16000);
        inventory.SetBuyTime(20f);
        Require(inventory.TryBuyForTeammate(new Cs2PurchaseRequest(
            rifle, rifle, "rifle", price)),
            "local donation failed");
        Cs2DroppedEquipment drop = FindNewestDrop(rifle);
        Require(drop != null && drop.RequireUse && drop.DonorPeerId == -1,
            "offline donation drop was not created");
        int dropId = drop.DropId;

        Cs2Bot enemy = Cs2Bot.Create("Enemy pickup probe",
            team == Cs2MatchTeam.CounterTerrorists
                ? Cs2MatchTeam.Terrorists
                : Cs2MatchTeam.CounterTerrorists,
            pistol, navigation);
        enemy.Spawn(drop.transform.position, Quaternion.identity,
            team == Cs2MatchTeam.CounterTerrorists
                ? Cs2MatchTeam.Terrorists
                : Cs2MatchTeam.CounterTerrorists);
        yield return new WaitForSeconds(0.55f);
        Require(!enemy.TryCollectNearbyDonation() &&
            Cs2DroppedEquipment.FindById(dropId) != null,
            "enemy bot collected a teammate donation");
        Destroy(enemy.gameObject);

        Cs2Bot teammate = Cs2Bot.Create("Teammate pickup probe",
            team, pistol, navigation);
        teammate.Spawn(drop.transform.position, Quaternion.identity, team);
        int moneyAfterDonation = inventory.Money;
        Require(teammate.TryCollectNearbyDonation() &&
            teammate.WeaponId == rifle &&
            Cs2DroppedEquipment.FindById(dropId) == null &&
            inventory.Money == moneyAfterDonation,
            "teammate failed to collect and equip a donated rifle");

        Require(inventory.TryBuyForTeammate(new Cs2PurchaseRequest(
            rifle, rifle, "rifle", price)),
            "second local donation failed");
        Cs2DroppedEquipment secondDrop = FindNewestDrop(rifle);
        Require(secondDrop != null, "second donation drop missing");
        int secondDropId = secondDrop.DropId;
        yield return new WaitForSeconds(0.55f);
        teammate.Spawn(secondDrop.transform.position, Quaternion.identity, team);
        Require(!teammate.TryCollectNearbyDonation() &&
            Cs2DroppedEquipment.FindById(secondDropId) != null,
            "bot collected a second rifle into an occupied primary slot");

        Cs2Bot otherTeammate = Cs2Bot.Create("Death drop probe",
            team, pistol, navigation);
        otherTeammate.Spawn(secondDrop.transform.position,
            Quaternion.identity, team);
        int normalId = Cs2DroppedEquipment.SpawnMany(
            otherTeammate.transform.position, new[] { rifle });
        Require(normalId > 0 &&
            Cs2DroppedEquipment.FindById(normalId) != null,
            "ordinary world drop was not created");
        Cs2DroppedEquipment.ConsumeById(secondDropId);
        yield return new WaitForSeconds(0.55f);
        Require(!otherTeammate.TryCollectNearbyDonation() &&
            Cs2DroppedEquipment.FindById(normalId) != null,
            "bot treated an ordinary death drop as a donation");

        Destroy(teammate.gameObject);
        Destroy(otherTeammate.gameObject);
        Debug.Log("CS2 Viewer: bot donation play probe passed.");
        Finish(0);
    }

    private static Cs2DroppedEquipment FindNewestDrop(string itemId)
    {
        Cs2DroppedEquipment latest = null;
        foreach (Cs2DroppedEquipment drop in
            FindObjectsOfType<Cs2DroppedEquipment>())
            if (drop.ItemId == itemId &&
                (latest == null || drop.DropId > latest.DropId)) latest = drop;
        return latest;
    }

    private static void Require(bool condition, string message)
    {
        if (condition) return;
        Fail(message);
        throw new InvalidOperationException(message);
    }

    private static void Fail(string message)
    {
        Debug.LogError("CS2 Viewer: bot donation play probe failed: " + message);
        Finish(1);
    }

    private static void Finish(int exitCode)
    {
        SessionState.SetBool(ArmKey, false);
        EditorApplication.update -= Watchdog;
        if (Application.isBatchMode) EditorApplication.Exit(exitCode);
    }
}
#endif
