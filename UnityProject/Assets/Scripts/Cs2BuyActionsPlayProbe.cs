#if UNITY_EDITOR
using System;
using System.Collections;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>Exercises buy actions against a real player inventory in Play mode.</summary>
public sealed class Cs2BuyActionsPlayProbe : MonoBehaviour
{
    private const string ArmKey = "Cs2.BuyActionsPlayProbe.Armed";
    private static double armedAt;

    [MenuItem("Tools/CS2 Viewer/Probe Buy Actions")]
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
        if (EditorApplication.timeSinceStartup - armedAt < 150d) return;
        Fail("timed out");
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        if (!SessionState.GetBool(ArmKey, false) ||
            FindObjectOfType<Cs2BuyActionsPlayProbe>() != null) return;
        new GameObject("Buy actions play probe").AddComponent<Cs2BuyActionsPlayProbe>();
    }

    private void Awake()
    {
        if (Cs2LocalMatch.Instance != null)
            Cs2LocalMatch.Instance.ConfigureBots(0, 1);
    }

    private void Start() => StartCoroutine(Run());

    private IEnumerator Run()
    {
        float deadline = Time.realtimeSinceStartup + 120f;
        Cs2LocalMatch match = null;
        Cs2Bot bot = null;
        bool configured = false;
        while (Time.realtimeSinceStartup < deadline)
        {
            match = Cs2LocalMatch.Instance;
            if (match != null && !configured)
            {
                match.ConfigureBots(0, 1);
                configured = true;
            }
            if (match != null && match.IsRunning && match.BotCount == 1)
                bot = match.GetBot(0);
            if (bot != null && bot.Body != null) break;
            yield return null;
        }
        if (bot == null || match == null)
        {
            Fail("local round or bot did not initialize");
            yield break;
        }
        bot.SetCombatActive(false);
        Cs2WeaponInventory inventory = match.GetComponent<Cs2WeaponInventory>();
        Cs2Damageable body = match.PlayerBody;
        if (inventory == null || body == null || !body.IsAlive)
        {
            Fail("player inventory or body missing");
            yield break;
        }

        inventory.ResetBuyHistory();
        inventory.BeginRound(false, false);
        body.ResetVitals(100, 0, false);
        inventory.SetMoney(16000);
        inventory.SetBuyTime(20f);
        Require(!inventory.HasRebuyHistory && !inventory.TryRebuy(),
            "rebuy acted without a purchase snapshot");

        Require(Purchase(inventory, "weapon_ak47") &&
            Purchase(inventory, "weapon_flashbang") &&
            Purchase(inventory, "item_assaultsuit"),
            "could not seed rifle, flash, and armor purchases");
        Require(inventory.HasRebuyHistory, "purchases did not create a rebuy snapshot");
        inventory.BeginRound(false, false);
        body.ResetVitals(100, 0, false);
        inventory.SetMoney(16000);
        inventory.SetBuyTime(20f);
        Require(inventory.TryRebuy() &&
            inventory.GetWeaponId(FirstPersonViewmodel.WeaponSlot.Primary) == "weapon_ak47" &&
            inventory.FlashbangCount == 1 && inventory.HasHelmet,
            "rebuy did not restore the last purchased equipment snapshot");
        Require(!inventory.TryRebuy(), "repeated rebuy bought surplus equipment");

        inventory.BeginRound(false, false);
        body.ResetVitals(100, 0, false);
        inventory.SetMoney(16000);
        inventory.SetBuyTime(20f);
        Require(inventory.TryAutobuy() && inventory.HasHelmet &&
            inventory.GetWeaponId(FirstPersonViewmodel.WeaponSlot.Primary) == "weapon_ak47",
            "autobuy failed to buy T armor and the first eligible rifle");
        Require(!inventory.TryAutobuy(), "repeated autobuy replaced the rifle");

        inventory.ResetBuyHistory();
        inventory.BeginRound(false, false);
        body.ResetVitals(100, 0, false);
        inventory.SetMoney(16000);
        inventory.SetBuyTime(20f);
        int beforeRefund = inventory.Money;
        Require(Purchase(inventory, "weapon_flashbang") &&
            Purchase(inventory, "weapon_flashbang") &&
            Purchase(inventory, "weapon_ak47"),
            "could not seed refundable equipment");
        int flashPrice;
        int beforeSingleRefund = inventory.Money;
        Require(Cs2BuyMenu.TryGetItemPrice("weapon_flashbang", out flashPrice) &&
            inventory.CanRefundItem("weapon_flashbang") &&
            inventory.TryRefundItem("weapon_flashbang") &&
            inventory.FlashbangCount == 1 &&
            inventory.Money == beforeSingleRefund + flashPrice &&
            Purchase(inventory, "weapon_flashbang") &&
            inventory.FlashbangCount == 2,
            "single-item refund failed to return one flashbang");
        Require(inventory.TryRefundAll() > 0 && inventory.Money == beforeRefund &&
            inventory.FlashbangCount == 0 &&
            inventory.GetWeaponId(FirstPersonViewmodel.WeaponSlot.Primary) == null,
            "refund all did not return both flashes and the unused rifle");
        Require(!inventory.HasRebuyHistory,
            "fully refunded purchases remained in rebuy history");

        Require(Purchase(inventory, "weapon_ak47"),
            "could not seed carried rifle for donation");
        int beforeDonation = inventory.Money;
        int dropsBefore = FindObjectsOfType<Cs2DroppedEquipment>().Length;
        int akPrice;
        Require(Cs2BuyMenu.TryGetItemPrice("weapon_ak47", out akPrice) &&
            inventory.TryBuyForTeammate(new Cs2PurchaseRequest(
                "weapon_ak47", "AK-47", "rifle", akPrice)) &&
            inventory.Money == beforeDonation - akPrice &&
            inventory.GetWeaponId(FirstPersonViewmodel.WeaponSlot.Primary) == "weapon_ak47" &&
            FindObjectsOfType<Cs2DroppedEquipment>().Length == dropsBefore + 1,
            "buy-and-throw replaced the carried rifle or failed to drop one");

        Cs2DroppedEquipment donatedDrop = null;
        foreach (Cs2DroppedEquipment drop in FindObjectsOfType<Cs2DroppedEquipment>())
            if (drop.ItemId == "weapon_ak47" &&
                (donatedDrop == null || drop.DropId > donatedDrop.DropId))
                donatedDrop = drop;
        Require(donatedDrop != null, "donated rifle was not identifiable");
        int donatedDropId = donatedDrop.DropId;
        inventory.BeginRound(false, false);
        body.ResetVitals(100, 0, false);
        int beforePickup = inventory.Money;
        Cs2WorldPickupController pickup =
            inventory.GetComponent<Cs2WorldPickupController>();
        Require(pickup != null && pickup.TryPickupDrop(donatedDrop) &&
            inventory.Money == beforePickup &&
            inventory.GetWeaponId(FirstPersonViewmodel.WeaponSlot.Primary) ==
                "weapon_ak47" &&
            Cs2DroppedEquipment.FindById(donatedDropId) == null,
            "donated rifle could not be collected without a second charge");

        Require(inventory.TryEquipWeapon("weapon_ak47") &&
            inventory.TryDropActiveWeapon() &&
            inventory.GetWeaponId(FirstPersonViewmodel.WeaponSlot.Primary) == null &&
            inventory.ActiveWeaponId == "weapon_glock",
            "held rifle did not drop and equip the sidearm");
        Cs2DroppedEquipment rifleDrop = LatestDrop("weapon_ak47");
        Require(rifleDrop != null && rifleDrop.RequireUse &&
            pickup.TryPickupDrop(rifleDrop) &&
            inventory.GetWeaponId(FirstPersonViewmodel.WeaponSlot.Primary) ==
                "weapon_ak47",
            "dropped rifle could not be picked up again");
        Require(inventory.TryEquipWeapon("weapon_glock") &&
            inventory.TryDropActiveWeapon() &&
            inventory.GetWeaponId(FirstPersonViewmodel.WeaponSlot.Secondary) == null &&
            inventory.ActiveWeaponId == "weapon_ak47",
            "held sidearm did not drop and select the remaining rifle");
        Cs2DroppedEquipment sidearmDrop = LatestDrop("weapon_glock");
        Require(sidearmDrop != null && pickup.TryPickupDrop(sidearmDrop) &&
            inventory.GetWeaponId(FirstPersonViewmodel.WeaponSlot.Secondary) ==
                "weapon_glock",
            "dropped sidearm could not be picked up again");
        Require(inventory.TryEquipWeapon("weapon_knife") &&
            !inventory.TryDropActiveWeapon() &&
            inventory.IsOwned("weapon_knife"),
            "knife could be dropped");

        int duplicateDropId = Cs2DroppedEquipment.SpawnMany(
            match.transform.position, new[] { "weapon_ak47" });
        Cs2DroppedEquipment duplicateDrop =
            Cs2DroppedEquipment.FindById(duplicateDropId);
        Require(duplicateDrop != null && pickup.TryPickupDrop(duplicateDrop) &&
            Cs2DroppedEquipment.FindById(duplicateDropId) == null &&
            inventory.GetWeaponId(FirstPersonViewmodel.WeaponSlot.Primary) ==
                "weapon_ak47",
            "same-type dropped rifle could not be collected");

        inventory.SetBuyTime(0f);
        Require(!inventory.TryAutobuy() && !inventory.TryRebuy() &&
            inventory.TryRefundAll() == 0 &&
            !inventory.TryBuyForTeammate(new Cs2PurchaseRequest(
                "weapon_ak47", "AK-47", "rifle", akPrice)),
            "a buy action succeeded after buy time");
        inventory.SetBuyTime(20f);
        body.ResetVitals(0, 0, false);
        Require(!inventory.TryAutobuy() && !inventory.TryRebuy(),
            "a dead player could buy");

        inventory.BeginRound(false, false);
        body.ResetVitals(100, 0, false);
        inventory.SetMoney(16000);
        inventory.SetBuyTime(20f);
        Require(Purchase(inventory, "weapon_flashbang") &&
            Purchase(inventory, "weapon_smokegrenade") &&
            Purchase(inventory, "weapon_hegrenade") &&
            Purchase(inventory, "weapon_molotov"),
            "could not seed four grenade purchases");
        MethodInfo consume = typeof(Cs2WeaponInventory).GetMethod(
            "OnConsumableUsed", BindingFlags.Instance | BindingFlags.NonPublic);
        Require(consume != null, "grenade consumption hook missing");
        consume.Invoke(inventory, new object[] { "weapon_flashbang" });
        Require(!Purchase(inventory, "weapon_decoy"),
            "fifth grenade purchase succeeded after throwing one");

        inventory.BeginRound(false, false);
        body.ResetVitals(100, 0, false);
        inventory.SetMoney(16000);
        inventory.SetBuyTime(20f);
        Require(Purchase(inventory, "weapon_flashbang") &&
            Purchase(inventory, "weapon_flashbang") &&
            inventory.FlashbangCount == 2 &&
            inventory.TryDropActiveWeapon() &&
            inventory.FlashbangCount == 1 &&
            inventory.ActiveWeaponId == "weapon_flashbang",
            "dropping one of two held flashes removed the wrong count");
        Cs2DroppedEquipment flashDrop = LatestDrop("weapon_flashbang");
        Require(flashDrop != null && pickup.TryPickupDrop(flashDrop) &&
            inventory.FlashbangCount == 2,
            "dropped flashbang could not be picked up again");
        Require(inventory.TryDropActiveWeapon() &&
            inventory.TryDropActiveWeapon() &&
            inventory.FlashbangCount == 0 &&
            !inventory.CanRefundItem("weapon_flashbang"),
            "two dropped flashbangs left a refundable copy");

        Debug.Log("CS2 Viewer: buy actions play probe passed.");
        Finish(0);
    }

    private static bool Purchase(Cs2WeaponInventory inventory, string id)
    {
        int price;
        return Cs2BuyMenu.TryGetItemPrice(id, out price) &&
            inventory.TryPurchase(new Cs2PurchaseRequest(id, id, string.Empty, price));
    }

    private static Cs2DroppedEquipment LatestDrop(string itemId)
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
        Debug.LogError("CS2 Viewer: buy actions play probe failed: " + message);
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
