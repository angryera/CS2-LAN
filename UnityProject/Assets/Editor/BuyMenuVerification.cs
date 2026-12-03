using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Checks that every modeled purchase is reachable in the buy grid.</summary>
public static class BuyMenuVerification
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private const BindingFlags PrivateStatic = BindingFlags.Static | BindingFlags.NonPublic;

    [MenuItem("Tools/CS2 Viewer/Verify Buy Menu")]
    public static void Verify()
    {
        GameObject host = new GameObject("Buy menu verification host");
        try
        {
            Cs2BuyMenu menu = host.AddComponent<Cs2BuyMenu>();
            EnsureBuilt(menu);
            menu.SetMoney(16000);
            menu.SetBuyTime(20f);
            menu.SetItemAvailability(_ => true);
            menu.SetPurchaseBlockReason(_ => null);

            VerifyTeam(menu, false);
            VerifyTeam(menu, true);

            menu.SetItemAvailability(id => id != "weapon_mag7");
            menu.SetTeam(false);
            menu.SetOpen(true);
            HashSet<string> filtered = CollectPurchases(menu, new int[] { 4, 10, 12, 11, 6 });
            Require(!filtered.Contains("weapon_mag7"),
                "An unavailable shotgun remained in the buy grid.");
            menu.SetOpen(false);

            VerifyQuickBuyActions(menu);

            Debug.Log("CS2 Viewer: buy menu verification passed for both teams, " +
                "all modeled weapons, category pages, availability filtering, " +
                "quick-buy controls, and per-item refunds.");
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            else throw;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(host);
        }
    }

    private static void VerifyTeam(Cs2BuyMenu menu, bool counterTerrorist)
    {
        menu.SetTeam(counterTerrorist);
        menu.SetOpen(true);
        HashSet<string> actual = CollectPurchases(menu, new int[] { 4, 10, 13, 11, 6 });

        HashSet<string> expected = new HashSet<string>(StringComparer.Ordinal);
        foreach (Cs2WeaponCatalog.WeaponInfo weapon in Cs2WeaponCatalog.AllWeapons)
            if (weapon.Id != "weapon_knife") expected.Add(weapon.Id);
        expected.Add("item_kevlar");
        expected.Add("item_assaultsuit");
        expected.Add("item_defuser");

        Require(actual.SetEquals(expected),
            (counterTerrorist ? "CT" : "T") + " buy grid omits a modeled item.");
        Require(actual.Contains("weapon_sawedoff") && actual.Contains("weapon_mag7"),
            "Both shotguns must be offered to each team.");
        string[] addedWeapons =
        {
            "weapon_cz75a", "weapon_hkp2000", "weapon_revolver",
            "weapon_mp5sd", "weapon_bizon", "weapon_nova", "weapon_xm1014",
            "weapon_m249", "weapon_negev", "weapon_g3sg1", "weapon_scar20"
        };
        foreach (string id in addedWeapons)
            Require(actual.Contains(id), "New weapon missing from buy grid: " + id);
        menu.SetOpen(false);
    }

    private static HashSet<string> CollectPurchases(Cs2BuyMenu menu, int[] expectedPerColumn)
    {
        HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
        Cs2PurchaseRequest request = default(Cs2PurchaseRequest);
        int eventCount = 0;
        Action<Cs2PurchaseRequest> onPurchase = value =>
        {
            request = value;
            eventCount++;
        };
        menu.PurchaseRequested += onPurchase;
        try
        {
            for (int column = 0; column < expectedPerColumn.Length; column++)
            {
                int count = 0;
                int pageCount = (expectedPerColumn[column] + 8) / 9;
                Transform controls = menu.transform.Find("CS2 Buy Menu/Buy menu contents/" +
                    "Buy menu grid/" + CategoryName(column) + "/Page controls");
                Require(controls != null, "Missing page controls in column " + column + ".");
                Require(controls.gameObject.activeSelf == (pageCount > 1),
                    "Page controls visibility differs in column " + column + ".");
                for (int page = 0; page < pageCount; page++)
                {
                    if (page > 0)
                    {
                        Button nextPage = controls.Find("Next page").GetComponent<Button>();
                        Require(nextPage.interactable,
                            "Next page is inaccessible in column " + column + ".");
                        nextPage.onClick.Invoke();
                    }
                    string indicator = controls.Find("Page indicator").GetComponent<Text>().text;
                    if (pageCount > 1)
                        Require(indicator == (page + 1) + "/" + pageCount,
                            "Page indicator is incorrect in column " + column + ".");
                    for (int row = 0; row < 9; row++)
                    {
                        eventCount = 0;
                        bool selected = menu.SelectSlot(column, row);
                        Transform card = menu.transform.Find("CS2 Buy Menu/Buy menu contents/" +
                            "Buy menu grid/" + CategoryName(column) + "/Buy card " +
                            (column + 1) + ":" + (row + 1));
                        Require(card != null, "Missing card " + column + ":" + row + ".");
                        Require(card.gameObject.activeSelf == selected,
                            "Visible card and selectable slot differ at " + column + ":" + row + ".");
                        if (!selected)
                        {
                            Require(eventCount == 0, "Empty slot emitted a purchase request.");
                            continue;
                        }
                        Require(eventCount == 1, "Slot did not emit one purchase request.");
                        Require(ids.Add(request.ItemId), "Duplicate buy card: " + request.ItemId);
                        count++;
                    }
                }
                for (int page = pageCount - 1; page > 0; page--)
                {
                    Button previousPage = controls.Find("Previous page").GetComponent<Button>();
                    Require(previousPage.interactable,
                        "Previous page is inaccessible in column " + column + ".");
                    previousPage.onClick.Invoke();
                }
                Require(count == expectedPerColumn[column],
                    "Column " + column + " has " + count + " purchases; expected " +
                    expectedPerColumn[column] + ".");
            }
        }
        finally
        {
            menu.PurchaseRequested -= onPurchase;
        }
        return ids;
    }

    private static string CategoryName(int column)
    {
        switch (column)
        {
            case 0: return "EQUIPMENT";
            case 1: return "PISTOLS";
            case 2: return "MID-TIER";
            case 3: return "RIFLES";
            default: return "GRENADES";
        }
    }

    private static void VerifyQuickBuyActions(Cs2BuyMenu menu)
    {
        menu.SetItemAvailability(_ => true);
        menu.SetPurchaseBlockReason(id => id == "weapon_ak47" ? "ALREADY OWNED" : null);
        menu.SetRefundEligibility(id => id == "weapon_ak47");
        menu.SetMoney(16000);
        menu.SetBuyTime(20f);
        menu.SetOpen(true);

        int rebuy = 0;
        int autobuy = 0;
        int refund = 0;
        int itemRefund = 0;
        string refundedItem = null;
        int donated = 0;
        Cs2PurchaseRequest donatedItem = default(Cs2PurchaseRequest);
        Action onRebuy = () => rebuy++;
        Action onAutobuy = () => autobuy++;
        Action onRefund = () => refund++;
        Action<string> onItemRefund = itemId =>
        {
            itemRefund++;
            refundedItem = itemId;
        };
        Action<Cs2PurchaseRequest> onDonate = request =>
        {
            donated++;
            donatedItem = request;
        };
        menu.RebuyRequested += onRebuy;
        menu.AutobuyRequested += onAutobuy;
        menu.RefundAllRequested += onRefund;
        menu.RefundItemRequested += onItemRefund;
        menu.TeammatePurchaseRequested += onDonate;
        try
        {
            Require(!menu.SelectSlot(3, 2), "An owned AK-47 was purchasable normally.");
            Transform akCard = menu.transform.Find("CS2 Buy Menu/Buy menu contents/" +
                "Buy menu grid/RIFLES/Buy card 4:3");
            Transform akRefund = akCard != null ? akCard.Find("Refund purchase") : null;
            Require(akRefund != null && akRefund.gameObject.activeSelf,
                "Eligible AK-47 has no visible refund action.");
            Button akRefundButton = akRefund.GetComponent<Button>();
            Require(akRefundButton != null, "Eligible refund action is not clickable.");
            akRefundButton.onClick.Invoke();
            Require(itemRefund == 1 && refundedItem == "weapon_ak47",
                "Refund action did not emit exactly one AK-47 request.");
            Transform galilCard = menu.transform.Find("CS2 Buy Menu/Buy menu contents/" +
                "Buy menu grid/RIFLES/Buy card 4:1");
            Transform galilRefund = galilCard != null
                ? galilCard.Find("Refund purchase") : null;
            Require(galilRefund != null && !galilRefund.gameObject.activeSelf &&
                !menu.RefundSlot(3, 0) && itemRefund == 1,
                "Ineligible Galil card exposed a refund action.");
            typeof(Cs2BuyMenu).GetField("donationKeyHeld", PrivateInstance)
                .SetValue(menu, true);
            typeof(Cs2BuyMenu).GetMethod("Refresh", PrivateInstance)
                .Invoke(menu, null);
            Require(menu.SelectSlot(3, 2), "Ctrl donation did not enable an owned AK-47.");
            Require(donated == 1 && donatedItem.ItemId == "weapon_ak47",
                "Ctrl donation did not emit the requested weapon.");

            InvokeFooter(menu, "F4  RE-BUY PREVIOUS");
            InvokeFooter(menu, "F3  AUTO BUY");
            InvokeFooter(menu, "DEL  REFUND ALL");
            Require(rebuy == 1 && autobuy == 1 && refund == 1,
                "A quick-buy footer action did not emit exactly one request.");
        }
        finally
        {
            menu.RebuyRequested -= onRebuy;
            menu.AutobuyRequested -= onAutobuy;
            menu.RefundAllRequested -= onRefund;
            menu.RefundItemRequested -= onItemRefund;
            menu.TeammatePurchaseRequested -= onDonate;
            menu.SetOpen(false);
        }
    }

    private static void InvokeFooter(Cs2BuyMenu menu, string name)
    {
        Transform action = menu.transform.Find("CS2 Buy Menu/Buy menu navigation/" + name);
        Require(action != null, "Missing buy menu action " + name + ".");
        Button button = action.GetComponent<Button>();
        Require(button != null, "Buy menu action has no button: " + name + ".");
        button.onClick.Invoke();
    }

    private static void EnsureBuilt(Cs2BuyMenu menu)
    {
        if (menu.transform.Find("CS2 Buy Menu") != null) return;
        Type type = typeof(Cs2BuyMenu);
        Font font = Resources.GetBuiltinResource<Font>("Arial.ttf");
        type.GetField("regularFont", PrivateInstance).SetValue(menu, font);
        type.GetField("boldFont", PrivateInstance).SetValue(menu, font);
        type.GetField("cardSprite", PrivateInstance).SetValue(menu,
            type.GetMethod("MakeCardSprite", PrivateStatic).Invoke(null, null));
        type.GetMethod("BuildCanvas", PrivateInstance).Invoke(menu, null);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
