using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The standalone viewer's local buy inventory. It accepts menu purchases,
/// tracks the equipped loadout and money, and asks the viewmodel to show items.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(FirstPersonViewer))]
public sealed class Cs2WeaponInventory : MonoBehaviour
{
    [SerializeField] private int money = 16000;
    [SerializeField] private float buyTimeRemaining = 20f;

    private readonly string[] loadout =
        { null, "weapon_glock", "weapon_knife", null, null };
    private readonly List<string> grenades = new List<string>();
    private readonly List<string> roundPurchases = new List<string>();
    private readonly List<string> rebuySnapshot = new List<string>();
    private readonly List<string> rebuySnapshotBeforeRound =
        new List<string>();
    private readonly List<PurchaseEntry> refundablePurchases =
        new List<PurchaseEntry>();
    private Cs2GameUi gameUi;
    private FirstPersonViewmodel viewmodel;
    private int grenadeIndex = -1;
    private int flashbangCount;
    private bool hasKevlar;
    private bool hasHelmet;
    private bool hasDefuseKit;
    private bool secondaryPurchased;
    private bool isCounterTerrorist;
    private int grenadesPurchasedThisRound;
    private bool rebuyInProgress;
    private bool savedSnapshotBeforeRound;

    private sealed class PurchaseEntry
    {
        public string ItemId;
        public int Price;
        public int ArmorBefore;
        public bool HelmetBefore;
        public bool Used;
    }

    public event Action<string> WeaponEquipped;
    public event Action InventoryChanged;

    public int Money => money;
    public float BuyTimeRemaining => buyTimeRemaining;
    public string ActiveWeaponId => viewmodel != null ? viewmodel.ActiveWeaponId : null;
    public bool HasKevlar => hasKevlar;
    public bool HasHelmet => hasHelmet;
    public bool HasDefuseKit => hasDefuseKit;
    public IReadOnlyList<string> Grenades => grenades;
    public int FlashbangCount => flashbangCount;
    public bool HasRebuyHistory => rebuySnapshot.Count > 0;

    private void Awake()
    {
        viewmodel = GetComponent<FirstPersonViewmodel>();
    }

    private void Start()
    {
        gameUi = GetComponent<Cs2GameUi>();
        if (viewmodel == null) viewmodel = GetComponent<FirstPersonViewmodel>();
        if (gameUi != null)
        {
            gameUi.PurchaseRequested += OnPurchaseRequested;
            gameUi.RebuyRequested += OnRebuyRequested;
            gameUi.AutobuyRequested += OnAutobuyRequested;
            gameUi.RefundAllRequested += OnRefundAllRequested;
            gameUi.RefundItemRequested += OnRefundItemRequested;
            gameUi.TeammatePurchaseRequested += OnTeammatePurchaseRequested;
            if (gameUi.BuyMenu != null)
            {
                gameUi.BuyMenu.SetMoney(money);
                gameUi.BuyMenu.SetBuyTime(buyTimeRemaining);
            }
        }
        if (viewmodel != null)
        {
            viewmodel.ConsumableUsed += OnConsumableUsed;
            viewmodel.ShotFired += OnShotFired;
        }
        Cs2Damageable body = GetComponent<Cs2Damageable>();
        if (body != null) body.Damaged += OnDamaged;
    }

    public string GetWeaponId(FirstPersonViewmodel.WeaponSlot slot)
    {
        int index = (int)slot;
        return index >= 0 && index < loadout.Length ? loadout[index] : null;
    }

    /// <summary>Weapons physically carried at death. The knife and armor are
    /// default/personal gear; each flashbang is represented separately.</summary>
    public List<string> GetDroppableItems()
    {
        List<string> items = new List<string>(7);
        string primary = GetWeaponId(FirstPersonViewmodel.WeaponSlot.Primary);
        string secondary = GetWeaponId(FirstPersonViewmodel.WeaponSlot.Secondary);
        string equipment = GetWeaponId(FirstPersonViewmodel.WeaponSlot.Equipment);
        if (!string.IsNullOrEmpty(primary)) items.Add(primary);
        if (!string.IsNullOrEmpty(secondary)) items.Add(secondary);
        if (!string.IsNullOrEmpty(equipment)) items.Add(equipment);
        foreach (string grenade in grenades)
        {
            if (string.IsNullOrEmpty(grenade)) continue;
            items.Add(grenade);
            if (grenade == "weapon_flashbang" && flashbangCount > 1)
                items.Add(grenade);
        }
        return items;
    }

    /// <summary>Remove the carried loadout when the player is eliminated.
    /// The next round grants a fresh team pistol and knife.</summary>
    public List<string> DropAllOnDeath()
    {
        List<string> items = GetDroppableItems();
        loadout[(int)FirstPersonViewmodel.WeaponSlot.Primary] = null;
        loadout[(int)FirstPersonViewmodel.WeaponSlot.Secondary] = null;
        loadout[(int)FirstPersonViewmodel.WeaponSlot.Grenade] = null;
        loadout[(int)FirstPersonViewmodel.WeaponSlot.Equipment] = null;
        grenades.Clear();
        grenadeIndex = -1;
        flashbangCount = 0;
        hasKevlar = false;
        hasHelmet = false;
        hasDefuseKit = false;
        secondaryPurchased = false;
        InventoryChanged?.Invoke();
        return items;
    }

    public bool IsOwned(string itemId)
    {
        if (string.IsNullOrEmpty(itemId)) return false;
        if (itemId == "item_kevlar") return hasKevlar;
        if (itemId == "item_assaultsuit") return hasKevlar && hasHelmet;
        if (itemId == "item_defuser") return hasDefuseKit;
        if (grenades.Contains(itemId)) return true;
        for (int i = 0; i < loadout.Length; i++)
            if (loadout[i] == itemId) return true;
        return false;
    }

    public bool IsItemAvailable(string itemId)
    {
        if (!Cs2BuyPlan.IsTeamItem(itemId, isCounterTerrorist)) return false;
        if (itemId == "item_kevlar" || itemId == "item_assaultsuit" ||
            itemId == "item_defuser") return true;
        Cs2WeaponCatalog.WeaponInfo info;
        if (!Cs2WeaponCatalog.TryGet(itemId, out info)) return false;
        if (viewmodel == null) viewmodel = GetComponent<FirstPersonViewmodel>();
        return viewmodel != null && viewmodel.IsWeaponAvailable(itemId);
    }

    public string GetPurchaseBlockReason(string itemId)
    {
        if (!IsItemAvailable(itemId)) return "MODEL UNAVAILABLE";
        Cs2Damageable body = GetComponent<Cs2Damageable>();
        int armor = body != null ? body.Armor : (hasKevlar ? Cs2Damageable.MaxArmor : 0);
        if (itemId == "item_kevlar" && hasKevlar && armor >= Cs2Damageable.MaxArmor ||
            itemId == "item_assaultsuit" && hasHelmet && armor >= Cs2Damageable.MaxArmor ||
            itemId == "item_defuser" && hasDefuseKit ||
            itemId == "weapon_taser" && IsOwned(itemId))
            return "ALREADY OWNED";
        Cs2WeaponCatalog.WeaponInfo info;
        if (Cs2WeaponCatalog.TryGet(itemId, out info))
        {
            if (RoundPurchaseCount(itemId) >=
                Cs2BuyPlan.MaxWeaponPurchasesPerTypePerRound)
                return "ROUND PURCHASE LIMIT REACHED";
            if ((info.Slot == FirstPersonViewmodel.WeaponSlot.Primary ||
                 info.Slot == FirstPersonViewmodel.WeaponSlot.Secondary) &&
                GetWeaponId(info.Slot) == itemId)
                return "ALREADY OWNED";
            if (info.Slot == FirstPersonViewmodel.WeaponSlot.Grenade)
            {
                if (grenadesPurchasedThisRound >= Cs2BuyPlan.MaxGrenadePurchasesPerRound)
                    return "ROUND GRENADE LIMIT REACHED";
                if (itemId == "weapon_flashbang" && flashbangCount >= 2)
                    return "CARRY LIMIT REACHED";
                if (itemId != "weapon_flashbang" && grenades.Contains(itemId))
                    return "ALREADY OWNED";
                int grenadeCount = grenades.Count + Mathf.Max(0, flashbangCount - 1);
                if (grenadeCount >= 4)
                    return "CARRY LIMIT REACHED";
            }
        }
        return null;
    }

    public bool TryEquipSlot(FirstPersonViewmodel.WeaponSlot slot)
    {
        string id = GetWeaponId(slot);
        if (id == null) return false;
        if (slot == FirstPersonViewmodel.WeaponSlot.Grenade && grenades.Count > 1 &&
            viewmodel != null && viewmodel.ActiveSlot == slot)
        {
            int nextIndex = (grenadeIndex + 1) % grenades.Count;
            id = grenades[nextIndex];
        }
        return TryEquipWeapon(id);
    }

    public bool TryEquipWeapon(string itemId)
    {
        if (!IsOwned(itemId)) return false;
        if (viewmodel == null) viewmodel = GetComponent<FirstPersonViewmodel>();
        if (viewmodel == null || !viewmodel.IsWeaponAvailable(itemId) ||
            !viewmodel.EquipWeapon(itemId)) return false;
        Cs2WeaponCatalog.WeaponInfo info;
        if (Cs2WeaponCatalog.TryGet(itemId, out info) &&
            info.Slot == FirstPersonViewmodel.WeaponSlot.Grenade)
        {
            bool selectionChanged = loadout[(int)info.Slot] != itemId;
            grenadeIndex = grenades.IndexOf(itemId);
            loadout[(int)info.Slot] = itemId;
            if (selectionChanged) InventoryChanged?.Invoke();
        }
        WeaponEquipped?.Invoke(itemId);
        return true;
    }

    /// <summary>Drop the item currently in hand. A LAN client waits for the
    /// host to validate ownership before changing its local inventory.</summary>
    public bool TryDropActiveWeapon()
    {
        Cs2Damageable body = GetComponent<Cs2Damageable>();
        if (body == null || !body.IsAlive ||
            body.Team == Cs2MatchTeam.Neutral) return false;
        if (viewmodel == null) viewmodel = GetComponent<FirstPersonViewmodel>();
        if (viewmodel == null || viewmodel.IsConsumableUsePending) return false;
        string itemId = viewmodel.ActiveWeaponId;
        Cs2WeaponCatalog.WeaponInfo weapon;
        if (!Cs2WeaponCatalog.TryGet(itemId, out weapon) ||
            weapon.Slot == FirstPersonViewmodel.WeaponSlot.Melee ||
            !IsOwned(itemId)) return false;

        Cs2LanSession lan = Cs2LanSession.Instance;
        if (lan != null && lan.IsClient)
            return lan.RequestWeaponDrop(itemId);

        Vector3 position = transform.position + transform.forward * 0.75f;
        int dropId = Cs2DroppedEquipment.SpawnMany(position,
            new[] { itemId }, requireUse: true,
            donorPeerId: lan != null && lan.IsHost ? 0 : -1);
        if (Cs2DroppedEquipment.FindById(dropId) == null) return false;
        if (!RemoveCarriedWeapon(itemId))
        {
            Cs2DroppedEquipment.ConsumeById(dropId);
            return false;
        }
        if (lan != null && lan.IsHost)
            lan.BroadcastEquipmentDrop(position, itemId, dropId, true, 0);
        return true;
    }

    public bool ApplyLanDrop(string itemId)
    {
        Cs2LanSession lan = Cs2LanSession.Instance;
        return lan != null && lan.IsClient && RemoveCarriedWeapon(itemId);
    }

    private bool RemoveCarriedWeapon(string itemId)
    {
        Cs2WeaponCatalog.WeaponInfo weapon;
        if (!Cs2WeaponCatalog.TryGet(itemId, out weapon) ||
            weapon.Slot == FirstPersonViewmodel.WeaponSlot.Melee) return false;
        int slot = (int)weapon.Slot;
        if (weapon.Slot == FirstPersonViewmodel.WeaponSlot.Grenade)
        {
            if (!grenades.Contains(itemId)) return false;
            if (itemId == "weapon_flashbang" && flashbangCount > 1)
                flashbangCount--;
            else
            {
                grenades.Remove(itemId);
                if (itemId == "weapon_flashbang") flashbangCount = 0;
            }
            if (loadout[slot] == itemId && !grenades.Contains(itemId))
            {
                grenadeIndex = grenades.Count > 0
                    ? Mathf.Clamp(grenadeIndex, 0, grenades.Count - 1) : -1;
                loadout[slot] = grenadeIndex >= 0 ? grenades[grenadeIndex] : null;
            }
        }
        else
        {
            if (loadout[slot] != itemId) return false;
            loadout[slot] = null;
            if (weapon.Slot == FirstPersonViewmodel.WeaponSlot.Secondary)
                secondaryPurchased = false;
        }

        MarkLatestPurchaseUsed(itemId);
        if (viewmodel != null && viewmodel.ActiveWeaponId == itemId)
        {
            viewmodel.ResetAfterDrop();
            if (!IsOwned(itemId) &&
                (loadout[(int)FirstPersonViewmodel.WeaponSlot.Grenade] == null ||
                 !TryEquipSlot(FirstPersonViewmodel.WeaponSlot.Grenade)))
                EquipFallbackAfterRefund();
        }
        InventoryChanged?.Invoke();
        return true;
    }

    /// <summary>Acquire a weapon from the world without spending money or
    /// changing buy limits. Enemy weapons are valid if their model is present.</summary>
    public bool TryPickupWorldItem(string itemId)
    {
        return PickupWorldItem(itemId, true);
    }

    /// <summary>Free range loadout change without dropping the replaced weapon.</summary>
    public bool TryEquipTrainingWeapon(string itemId)
    {
        return GetComponent<Cs2TrainingMode>() != null &&
            PickupWorldItem(itemId, false);
    }

    public bool ApplyLanPickup(string itemId)
    {
        Cs2LanSession lan = Cs2LanSession.Instance;
        return lan != null && lan.IsClient && PickupWorldItem(itemId, false);
    }

    private bool PickupWorldItem(string itemId, bool spawnReplaced)
    {
        Cs2Damageable body = GetComponent<Cs2Damageable>();
        Cs2WeaponCatalog.WeaponInfo weapon;
        if (body == null || !body.IsAlive ||
            body.Team == Cs2MatchTeam.Neutral ||
            !Cs2WeaponCatalog.TryGet(itemId, out weapon) ||
            weapon.Slot == FirstPersonViewmodel.WeaponSlot.Melee)
            return false;
        if (viewmodel == null) viewmodel = GetComponent<FirstPersonViewmodel>();
        if (viewmodel == null || !viewmodel.IsWeaponAvailable(itemId))
            return false;
        int slot = (int)weapon.Slot;
        string replaced = null;
        if (weapon.Slot == FirstPersonViewmodel.WeaponSlot.Grenade)
        {
            if (itemId == "weapon_flashbang")
            {
                if (flashbangCount >= 2) return false;
            }
            else if (grenades.Contains(itemId)) return false;
            int carried = grenades.Count + Mathf.Max(0, flashbangCount - 1);
            if (carried >= 4) return false;
            if (!grenades.Contains(itemId)) grenades.Add(itemId);
            if (itemId == "weapon_flashbang") flashbangCount++;
            if (loadout[slot] == null)
            {
                loadout[slot] = itemId;
                grenadeIndex = grenades.IndexOf(itemId);
            }
            viewmodel.ReplenishWeapon(itemId);
        }
        else
        {
            replaced = loadout[slot];
            if (!viewmodel.EquipWeapon(itemId)) return false;
            if (replaced == itemId) replaced = null;
            loadout[slot] = itemId;
            if (weapon.Slot == FirstPersonViewmodel.WeaponSlot.Secondary)
                secondaryPurchased = itemId != (isCounterTerrorist
                    ? "weapon_usp_silencer" : "weapon_glock");
            viewmodel.ReplenishWeapon(itemId);
            WeaponEquipped?.Invoke(itemId);
        }
        if (!string.IsNullOrEmpty(replaced))
        {
            MarkLatestPurchaseUsed(replaced);
            if (spawnReplaced)
            {
                Vector3 dropPosition = transform.position +
                    transform.forward * 0.75f;
                int replacementDropId = Cs2DroppedEquipment.SpawnMany(
                    dropPosition, new[] { replaced });
                Cs2LanSession lan = Cs2LanSession.Instance;
                if (lan != null && lan.IsHost)
                    lan.BroadcastEquipmentDrop(dropPosition, replaced,
                        replacementDropId);
            }
        }
        InventoryChanged?.Invoke();
        return true;
    }

    public bool TryPurchase(Cs2PurchaseRequest request)
    {
        int actualPrice;
        if (!Cs2BuyMenu.TryGetItemPrice(request.ItemId, out actualPrice) ||
            request.Price != actualPrice || request.Price > money ||
            buyTimeRemaining <= 0f)
            return false;

        Cs2Damageable buyer = GetComponent<Cs2Damageable>();
        if (buyer != null && (!buyer.IsAlive || buyer.Team == Cs2MatchTeam.Neutral))
            return false;

        string id = request.ItemId;
        if (GetPurchaseBlockReason(id) != null) return false;
        PurchaseEntry purchase = new PurchaseEntry
        {
            ItemId = id,
            Price = actualPrice,
            ArmorBefore = buyer != null ? buyer.Armor : 0,
            HelmetBefore = buyer != null && buyer.HasHelmet
        };
        if (id == "item_kevlar")
        {
            hasKevlar = true;
            Cs2Damageable body = GetComponent<Cs2Damageable>();
            if (body != null && body.IsAlive)
                body.SetArmor(Cs2Damageable.MaxArmor, hasHelmet);
        }
        else if (id == "item_assaultsuit")
        {
            hasKevlar = true;
            hasHelmet = true;
            Cs2Damageable body = GetComponent<Cs2Damageable>();
            if (body != null && body.IsAlive)
                body.SetArmor(Cs2Damageable.MaxArmor, true);
        }
        else if (id == "item_defuser") hasDefuseKit = true;
        else
        {
            Cs2WeaponCatalog.WeaponInfo info;
            if (!Cs2WeaponCatalog.TryGet(id, out info) || !IsItemAvailable(id))
                return false;
            if (viewmodel == null) viewmodel = GetComponent<FirstPersonViewmodel>();
            if (viewmodel == null || !viewmodel.EquipWeapon(id)) return false;

            int slotIndex = (int)info.Slot;
            if (info.Slot == FirstPersonViewmodel.WeaponSlot.Grenade)
            {
                grenadesPurchasedThisRound++;
                if (!grenades.Contains(id)) grenades.Add(id);
                grenadeIndex = grenades.IndexOf(id);
                if (id == "weapon_flashbang") flashbangCount++;
            }
            loadout[slotIndex] = id;
            if (info.Slot == FirstPersonViewmodel.WeaponSlot.Secondary)
                secondaryPurchased = true;
            viewmodel.ReplenishWeapon(id);
            WeaponEquipped?.Invoke(id);
        }

        SetMoney(money - request.Price);
        roundPurchases.Add(id);
        refundablePurchases.Add(purchase);
        if (!rebuyInProgress) CaptureRebuySnapshot();
        InventoryChanged?.Invoke();
        return true;
    }

    /// <summary>Refund only this round's purchases that are still carried and
    /// have not been fired, thrown, or used to absorb damage.</summary>
    public int TryRefundAll()
    {
        if (!CanRunBulkBuy()) return 0;
        Cs2LanSession lan = Cs2LanSession.Instance;
        if (lan != null && lan.IsClient)
        {
            lan.RequestBuyAction(Cs2BuyAction.RefundAll);
            return 0;
        }
        int refunded = 0;
        for (int i = refundablePurchases.Count - 1; i >= 0; i--)
        {
            PurchaseEntry entry = refundablePurchases[i];
            if (entry.Used || !RefundCarriedItem(entry)) continue;
            refundablePurchases.RemoveAt(i);
            int purchaseIndex = roundPurchases.LastIndexOf(entry.ItemId);
            if (purchaseIndex >= 0) roundPurchases.RemoveAt(purchaseIndex);
            SetMoney(Mathf.Min(Cs2LocalMatch.MaxMoney, money + entry.Price));
            refunded++;
        }
        if (refunded > 0) InventoryChanged?.Invoke();
        if (refunded > 0) ReconcileRebuySnapshotAfterRefund();
        return refunded;
    }

    public bool CanRefundItem(string itemId)
    {
        if (string.IsNullOrEmpty(itemId) || !CanRunBulkBuy()) return false;
        for (int i = refundablePurchases.Count - 1; i >= 0; i--)
        {
            PurchaseEntry entry = refundablePurchases[i];
            if (entry.ItemId == itemId && !entry.Used &&
                IsCarryingRefundableItem(entry)) return true;
        }
        return false;
    }

    public bool TryRefundItem(string itemId)
    {
        if (!CanRefundItem(itemId)) return false;
        Cs2LanSession lan = Cs2LanSession.Instance;
        if (lan != null && lan.IsClient)
        {
            lan.RequestRefundItem(itemId);
            return true;
        }
        for (int i = refundablePurchases.Count - 1; i >= 0; i--)
        {
            PurchaseEntry entry = refundablePurchases[i];
            if (entry.ItemId != itemId || entry.Used ||
                !RefundCarriedItem(entry)) continue;
            refundablePurchases.RemoveAt(i);
            int purchaseIndex = roundPurchases.LastIndexOf(itemId);
            if (purchaseIndex >= 0) roundPurchases.RemoveAt(purchaseIndex);
            SetMoney(Mathf.Min(Cs2LocalMatch.MaxMoney, money + entry.Price));
            ReconcileRebuySnapshotAfterRefund();
            InventoryChanged?.Invoke();
            return true;
        }
        return false;
    }

    /// <summary>Pay for a weapon and put a new copy on the ground while keeping
    /// the purchaser's own equipped weapon and inventory unchanged.</summary>
    public bool TryBuyForTeammate(Cs2PurchaseRequest request)
    {
        int actualPrice;
        Cs2WeaponCatalog.WeaponInfo weapon;
        if (!CanRunBulkBuy() ||
            !Cs2BuyMenu.TryGetItemPrice(request.ItemId, out actualPrice) ||
            actualPrice != request.Price || actualPrice > money ||
            !Cs2WeaponCatalog.TryGet(request.ItemId, out weapon) ||
            weapon.Slot == FirstPersonViewmodel.WeaponSlot.Melee ||
            !IsItemAvailable(request.ItemId) ||
            RoundPurchaseCount(request.ItemId) >=
                Cs2BuyPlan.MaxWeaponPurchasesPerTypePerRound)
            return false;
        Cs2LanSession lan = Cs2LanSession.Instance;
        if (lan != null && lan.IsClient)
        {
            lan.RequestBuyForTeammate(request.ItemId);
            return true;
        }
        if (weapon.Slot == FirstPersonViewmodel.WeaponSlot.Grenade &&
            grenadesPurchasedThisRound >= Cs2BuyPlan.MaxGrenadePurchasesPerRound)
            return false;
        SetMoney(money - actualPrice);
        roundPurchases.Add(request.ItemId);
        if (weapon.Slot == FirstPersonViewmodel.WeaponSlot.Grenade)
            grenadesPurchasedThisRound++;
        CaptureRebuySnapshot();
        Vector3 dropPosition = transform.position + transform.forward * 1.1f;
        int donorPeerId = lan != null && lan.IsHost ? 0 : -1;
        int dropId = Cs2DroppedEquipment.SpawnMany(dropPosition,
            new[] { request.ItemId }, requireUse: true,
            donorPeerId: donorPeerId);
        if (lan != null && lan.IsHost)
            lan.BroadcastEquipmentDrop(dropPosition, request.ItemId,
                dropId, true, donorPeerId);
        return true;
    }

    public bool ApplyLanRefund(string itemId, int refund, int remainingMoney)
    {
        Cs2LanSession lan = Cs2LanSession.Instance;
        if (lan == null || !lan.IsClient || refund < 0 ||
            remainingMoney < 0 || remainingMoney > Cs2LocalMatch.MaxMoney)
            return false;
        // Prefer the same unused copy the host refunded. A predicted local
        // shot can be rejected by the host, so an apparently used copy remains
        // a valid fallback when the host sends an authoritative refund.
        for (int pass = 0; pass < 2; pass++)
        for (int i = refundablePurchases.Count - 1; i >= 0; i--)
        {
            PurchaseEntry entry = refundablePurchases[i];
            if (entry.ItemId != itemId || entry.Price != refund ||
                entry.Used != (pass == 1) ||
                !RefundCarriedItem(entry)) continue;
            refundablePurchases.RemoveAt(i);
            int purchaseIndex = roundPurchases.LastIndexOf(itemId);
            if (purchaseIndex >= 0) roundPurchases.RemoveAt(purchaseIndex);
            SetMoney(remainingMoney);
            InventoryChanged?.Invoke();
            ReconcileRebuySnapshotAfterRefund();
            return true;
        }
        SetMoney(remainingMoney);
        return false;
    }

    public bool ApplyLanDonation(string itemId, int price, int remainingMoney)
    {
        Cs2LanSession lan = Cs2LanSession.Instance;
        Cs2WeaponCatalog.WeaponInfo weapon;
        int knownPrice;
        if (lan == null || !lan.IsClient ||
            !Cs2WeaponCatalog.TryGet(itemId, out weapon) ||
            !Cs2BuyMenu.TryGetItemPrice(itemId, out knownPrice) ||
            price != knownPrice || remainingMoney < 0 ||
            remainingMoney > Cs2LocalMatch.MaxMoney)
            return false;
        roundPurchases.Add(itemId);
        if (weapon.Slot == FirstPersonViewmodel.WeaponSlot.Grenade)
            grenadesPurchasedThisRound++;
        CaptureRebuySnapshot();
        SetMoney(remainingMoney);
        return true;
    }

    private bool RefundCarriedItem(PurchaseEntry entry)
    {
        string id = entry.ItemId;
        if (id == "item_kevlar" || id == "item_assaultsuit")
        {
            Cs2Damageable body = GetComponent<Cs2Damageable>();
            if (body == null || body.Armor != Cs2Damageable.MaxArmor ||
                !IsLatestArmorPurchase(entry))
                return false;
            body.SetArmor(entry.ArmorBefore, entry.HelmetBefore);
            hasKevlar = entry.ArmorBefore > 0;
            hasHelmet = entry.HelmetBefore;
            return true;
        }
        if (id == "item_defuser")
        {
            if (!hasDefuseKit) return false;
            hasDefuseKit = false;
            return true;
        }
        Cs2WeaponCatalog.WeaponInfo weapon;
        if (!Cs2WeaponCatalog.TryGet(id, out weapon)) return false;
        int index = (int)weapon.Slot;
        if (weapon.Slot == FirstPersonViewmodel.WeaponSlot.Grenade)
        {
            if (!grenades.Contains(id)) return false;
            if (id == "weapon_flashbang" && flashbangCount > 1)
                flashbangCount--;
            else
            {
                grenades.Remove(id);
                if (id == "weapon_flashbang") flashbangCount = 0;
            }
            grenadesPurchasedThisRound = Mathf.Max(0,
                grenadesPurchasedThisRound - 1);
            if (loadout[index] == id)
            {
                grenadeIndex = grenades.Count > 0 ? 0 : -1;
                loadout[index] = grenadeIndex >= 0 ? grenades[grenadeIndex] : null;
            }
            if (viewmodel != null && viewmodel.ActiveWeaponId == id &&
                !grenades.Contains(id)) EquipFallbackAfterRefund();
            return true;
        }
        if (loadout[index] != id) return false;
        if (weapon.Slot == FirstPersonViewmodel.WeaponSlot.Primary)
            loadout[index] = null;
        else if (weapon.Slot == FirstPersonViewmodel.WeaponSlot.Secondary)
        {
            loadout[index] = isCounterTerrorist
                ? "weapon_usp_silencer" : "weapon_glock";
            secondaryPurchased = false;
        }
        else if (weapon.Slot == FirstPersonViewmodel.WeaponSlot.Equipment)
            loadout[index] = null;
        else return false;
        if (viewmodel != null && viewmodel.ActiveWeaponId == id)
            EquipFallbackAfterRefund();
        return true;
    }

    private bool IsCarryingRefundableItem(PurchaseEntry entry)
    {
        string id = entry.ItemId;
        if (id == "item_kevlar" || id == "item_assaultsuit")
        {
            Cs2Damageable body = GetComponent<Cs2Damageable>();
            return body != null && body.Armor == Cs2Damageable.MaxArmor &&
                IsLatestArmorPurchase(entry);
        }
        if (id == "item_defuser") return hasDefuseKit;
        Cs2WeaponCatalog.WeaponInfo weapon;
        if (!Cs2WeaponCatalog.TryGet(id, out weapon)) return false;
        return weapon.Slot == FirstPersonViewmodel.WeaponSlot.Grenade
            ? grenades.Contains(id) : loadout[(int)weapon.Slot] == id;
    }

    private bool IsLatestArmorPurchase(PurchaseEntry entry)
    {
        for (int i = refundablePurchases.Count - 1; i >= 0; i--)
        {
            PurchaseEntry candidate = refundablePurchases[i];
            if (candidate.ItemId == "item_kevlar" ||
                candidate.ItemId == "item_assaultsuit")
                return ReferenceEquals(candidate, entry);
        }
        return false;
    }

    private void EquipFallbackAfterRefund()
    {
        if (TryEquipSlot(FirstPersonViewmodel.WeaponSlot.Primary)) return;
        if (TryEquipSlot(FirstPersonViewmodel.WeaponSlot.Secondary)) return;
        TryEquipSlot(FirstPersonViewmodel.WeaponSlot.Melee);
    }

    /// <summary>Recreate the last equipment snapshot captured by a purchase.
    /// Carried slots and grenade limits are respected.</summary>
    public bool TryRebuy()
    {
        if (!CanRunBulkBuy() || rebuySnapshot.Count == 0) return false;
        Cs2LanSession lan = Cs2LanSession.Instance;
        if (lan != null && lan.IsClient)
        {
            lan.RequestBuyAction(Cs2BuyAction.Rebuy);
            return true;
        }
        bool purchased = false;
        List<string> items = Cs2BuyPlan.BuildRebuy(rebuySnapshot);
        int targetFlashes = Cs2BuyPlan.CountItems(rebuySnapshot,
            "weapon_flashbang");
        rebuyInProgress = true;
        try
        {
            for (int i = 0; i < items.Count; i++)
            {
                string id = items[i];
                if (Cs2BuyPlan.IsPrimary(id) &&
                    GetWeaponId(FirstPersonViewmodel.WeaponSlot.Primary) != null ||
                    Cs2BuyPlan.IsSecondary(id) && secondaryPurchased)
                    continue;
                if (id == "weapon_flashbang" &&
                    flashbangCount >= targetFlashes) continue;
                int price;
                if (!Cs2BuyMenu.TryGetItemPrice(id, out price) || price > money) continue;
                purchased |= TryPurchase(new Cs2PurchaseRequest(id, id, string.Empty, price));
            }
        }
        finally { rebuyInProgress = false; }
        return purchased;
    }

    /// <summary>Buy armor, one affordable primary, and a CT defuse kit using
    /// the traditional CS autobuy priority order.</summary>
    public bool TryAutobuy()
    {
        if (!CanRunBulkBuy()) return false;
        Cs2LanSession lan = Cs2LanSession.Instance;
        if (lan != null && lan.IsClient)
        {
            lan.RequestBuyAction(Cs2BuyAction.Autobuy);
            return true;
        }
        bool purchased = false;
        IReadOnlyList<string> items = Cs2BuyPlan.AutobuyItems;
        for (int i = 0; i < items.Count; i++)
        {
            string id = items[i];
            if (Cs2BuyPlan.IsPrimary(id) &&
                GetWeaponId(FirstPersonViewmodel.WeaponSlot.Primary) != null)
                continue;
            int price;
            if (!Cs2BuyMenu.TryGetItemPrice(id, out price) || price > money) continue;
            purchased |= TryPurchase(new Cs2PurchaseRequest(id, id, string.Empty, price));
        }
        return purchased;
    }

    private bool CanRunBulkBuy()
    {
        Cs2Damageable body = GetComponent<Cs2Damageable>();
        return buyTimeRemaining > 0f &&
            (body == null || body.IsAlive && body.Team != Cs2MatchTeam.Neutral);
    }

    private int RoundPurchaseCount(string itemId)
    {
        int count = 0;
        for (int i = 0; i < roundPurchases.Count; i++)
            if (roundPurchases[i] == itemId) count++;
        return count;
    }

    private void CaptureRebuySnapshot()
    {
        if (!savedSnapshotBeforeRound)
        {
            rebuySnapshotBeforeRound.Clear();
            rebuySnapshotBeforeRound.AddRange(rebuySnapshot);
            savedSnapshotBeforeRound = true;
        }
        rebuySnapshot.Clear();
        Cs2Damageable body = GetComponent<Cs2Damageable>();
        if (body != null && body.Armor > 0)
            rebuySnapshot.Add(body.HasHelmet
                ? "item_assaultsuit" : "item_kevlar");
        string primary = GetWeaponId(FirstPersonViewmodel.WeaponSlot.Primary);
        string secondary = GetWeaponId(FirstPersonViewmodel.WeaponSlot.Secondary);
        if (!string.IsNullOrEmpty(primary)) rebuySnapshot.Add(primary);
        if (!string.IsNullOrEmpty(secondary)) rebuySnapshot.Add(secondary);
        for (int i = 0; i < grenades.Count; i++)
        {
            rebuySnapshot.Add(grenades[i]);
            if (grenades[i] == "weapon_flashbang" && flashbangCount > 1)
                rebuySnapshot.Add(grenades[i]);
        }
        if (hasDefuseKit) rebuySnapshot.Add("item_defuser");
        if (GetWeaponId(FirstPersonViewmodel.WeaponSlot.Equipment) ==
            "weapon_taser") rebuySnapshot.Add("weapon_taser");
    }

    private void ReconcileRebuySnapshotAfterRefund()
    {
        if (roundPurchases.Count > 0)
        {
            CaptureRebuySnapshot();
            return;
        }
        if (!savedSnapshotBeforeRound) return;
        rebuySnapshot.Clear();
        rebuySnapshot.AddRange(rebuySnapshotBeforeRound);
    }

    public bool ApplyLanPurchase(string itemId, int price, int remainingMoney)
    {
        Cs2LanSession lan = Cs2LanSession.Instance;
        if (lan == null || !lan.IsClient || price < 0 ||
            remainingMoney < 0 || remainingMoney > Cs2LocalMatch.MaxMoney)
            return false;
        int previousMoney = money;
        float previousBuyTime = buyTimeRemaining;
        SetMoney(remainingMoney + price);
        SetBuyTime(Mathf.Max(0.01f, buyTimeRemaining));
        bool accepted = TryPurchase(new Cs2PurchaseRequest(itemId, itemId,
            string.Empty, price));
        SetBuyTime(previousBuyTime);
        SetMoney(accepted ? remainingMoney : previousMoney);
        return accepted;
    }

    public void SetMoney(int availableMoney)
    {
        money = Mathf.Max(0, availableMoney);
        if (gameUi == null) gameUi = GetComponent<Cs2GameUi>();
        if (gameUi != null && gameUi.BuyMenu != null)
            gameUi.BuyMenu.SetMoney(money);
        InventoryChanged?.Invoke();
    }

    public void SetBuyTime(float secondsRemaining)
    {
        buyTimeRemaining = Mathf.Max(0f, secondsRemaining);
        if (gameUi == null) gameUi = GetComponent<Cs2GameUi>();
        if (gameUi != null && gameUi.BuyMenu != null)
            gameUi.BuyMenu.SetBuyTime(buyTimeRemaining);
    }

    public void SetTeam(bool counterTerrorist)
    {
        isCounterTerrorist = counterTerrorist;
        // The sidearm is the only default firearm. Purchased gear remains
        // available until the next round decides whether the player survived.
        string secondary = counterTerrorist ? "weapon_usp_silencer" : "weapon_glock";
        if (!secondaryPurchased && IsItemAvailable(secondary))
            SetStartingWeapon(FirstPersonViewmodel.WeaponSlot.Secondary, secondary);
        InventoryChanged?.Invoke();
    }

    /// <summary>Apply the loadout carried into a new round. A player who was
    /// eliminated returns with the team's default pistol and knife; survivors
    /// keep unspent purchases. Money is handled separately by the match.</summary>
    public void BeginRound(bool survived, bool counterTerrorist)
    {
        isCounterTerrorist = counterTerrorist;
        roundPurchases.Clear();
        refundablePurchases.Clear();
        grenadesPurchasedThisRound = 0;
        rebuySnapshotBeforeRound.Clear();
        savedSnapshotBeforeRound = false;
        if (viewmodel == null) viewmodel = GetComponent<FirstPersonViewmodel>();
        string spawnWeapon = null;
        if (!survived)
        {
            loadout[(int)FirstPersonViewmodel.WeaponSlot.Primary] = null;
            loadout[(int)FirstPersonViewmodel.WeaponSlot.Secondary] =
                counterTerrorist ? "weapon_usp_silencer" : "weapon_glock";
            loadout[(int)FirstPersonViewmodel.WeaponSlot.Melee] = "weapon_knife";
            loadout[(int)FirstPersonViewmodel.WeaponSlot.Grenade] = null;
            loadout[(int)FirstPersonViewmodel.WeaponSlot.Equipment] = null;
            grenades.Clear();
            grenadeIndex = -1;
            flashbangCount = 0;
            hasKevlar = false;
            hasHelmet = false;
            hasDefuseKit = false;
            secondaryPurchased = false;
            spawnWeapon = loadout[(int)FirstPersonViewmodel.WeaponSlot.Secondary];
        }
        else
        {
            // Armor can be fully depleted during a surviving round.
            Cs2Damageable body = GetComponent<Cs2Damageable>();
            if (body != null)
            {
                hasKevlar &= body.Armor > 0;
                hasHelmet &= body.HasHelmet && hasKevlar;
            }
        }

        if (viewmodel != null) viewmodel.ResetForRound(spawnWeapon);
        if (spawnWeapon != null) WeaponEquipped?.Invoke(spawnWeapon);
        InventoryChanged?.Invoke();
    }

    private void SetStartingWeapon(FirstPersonViewmodel.WeaponSlot slot, string itemId)
    {
        int index = (int)slot;
        if (loadout[index] == itemId) return;
        if (viewmodel != null && viewmodel.ActiveSlot == slot)
        {
            if (!viewmodel.EquipWeapon(itemId)) return;
            WeaponEquipped?.Invoke(itemId);
        }
        loadout[index] = itemId;
    }

    private void OnPurchaseRequested(Cs2PurchaseRequest request)
    {
        Cs2LanSession lan = Cs2LanSession.Instance;
        if (lan != null && lan.IsClient)
        {
            lan.RequestPurchase(request);
            return;
        }
        if (!TryPurchase(request))
            Debug.LogWarning("Viewer could not purchase " + request.ItemId + ".", this);
    }

    private void OnRebuyRequested() => TryRebuy();
    private void OnAutobuyRequested() => TryAutobuy();
    private void OnRefundAllRequested() => TryRefundAll();
    private void OnRefundItemRequested(string itemId) => TryRefundItem(itemId);
    private void OnTeammatePurchaseRequested(Cs2PurchaseRequest request) =>
        TryBuyForTeammate(request);

    private void OnShotFired(Cs2WeaponShot shot)
    {
        MarkLatestPurchaseUsed(shot.WeaponId);
    }

    private void OnDamaged(Cs2Damageable body, Cs2DamageResult result)
    {
        if (result.ArmorDamage <= 0) return;
        for (int i = 0; i < refundablePurchases.Count; i++)
            if (refundablePurchases[i].ItemId == "item_kevlar" ||
                refundablePurchases[i].ItemId == "item_assaultsuit")
                refundablePurchases[i].Used = true;
    }

    private void MarkLatestPurchaseUsed(string itemId)
    {
        for (int i = refundablePurchases.Count - 1; i >= 0; i--)
        {
            PurchaseEntry entry = refundablePurchases[i];
            if (entry.ItemId != itemId || entry.Used) continue;
            entry.Used = true;
            return;
        }
    }

    public void ResetBuyHistory()
    {
        roundPurchases.Clear();
        rebuySnapshot.Clear();
        rebuySnapshotBeforeRound.Clear();
        refundablePurchases.Clear();
        grenadesPurchasedThisRound = 0;
        savedSnapshotBeforeRound = false;
    }

    private void OnConsumableUsed(string itemId)
    {
        MarkLatestPurchaseUsed(itemId);
        if (itemId == "weapon_taser")
            loadout[(int)FirstPersonViewmodel.WeaponSlot.Equipment] = null;
        else
        {
            if (itemId == "weapon_flashbang" && flashbangCount > 1)
            {
                flashbangCount--;
                viewmodel.ReplenishWeapon(itemId);
                InventoryChanged?.Invoke();
                return;
            }
            if (itemId == "weapon_flashbang") flashbangCount = 0;
            int removedIndex = grenades.IndexOf(itemId);
            if (removedIndex < 0) return;
            grenades.RemoveAt(removedIndex);
            if (grenades.Count == 0)
            {
                grenadeIndex = -1;
                loadout[(int)FirstPersonViewmodel.WeaponSlot.Grenade] = null;
            }
            else
            {
                grenadeIndex = Mathf.Clamp(removedIndex, 0, grenades.Count - 1);
                loadout[(int)FirstPersonViewmodel.WeaponSlot.Grenade] = grenades[grenadeIndex];
            }
        }

        InventoryChanged?.Invoke();
        if (viewmodel == null || viewmodel.ActiveWeaponId != itemId) return;
        string nextGrenade = GetWeaponId(FirstPersonViewmodel.WeaponSlot.Grenade);
        if (nextGrenade != null && TryEquipWeapon(nextGrenade)) return;
        if (TryEquipSlot(FirstPersonViewmodel.WeaponSlot.Primary)) return;
        if (TryEquipSlot(FirstPersonViewmodel.WeaponSlot.Secondary)) return;
        TryEquipSlot(FirstPersonViewmodel.WeaponSlot.Melee);
    }

    private void OnDestroy()
    {
        if (gameUi != null)
        {
            gameUi.PurchaseRequested -= OnPurchaseRequested;
            gameUi.RebuyRequested -= OnRebuyRequested;
            gameUi.AutobuyRequested -= OnAutobuyRequested;
            gameUi.RefundAllRequested -= OnRefundAllRequested;
            gameUi.RefundItemRequested -= OnRefundItemRequested;
            gameUi.TeammatePurchaseRequested -= OnTeammatePurchaseRequested;
        }
        if (viewmodel != null)
        {
            viewmodel.ConsumableUsed -= OnConsumableUsed;
            viewmodel.ShotFired -= OnShotFired;
        }
        Cs2Damageable body = GetComponent<Cs2Damageable>();
        if (body != null) body.Damaged -= OnDamaged;
    }
}

public enum Cs2BuyAction : byte
{
    Rebuy = 1,
    Autobuy = 2,
    RefundAll = 3
}

/// <summary>Shared purchase ordering and team rules for local and LAN buys.</summary>
internal static class Cs2BuyPlan
{
    public const int MaxGrenadePurchasesPerRound = 4;
    public const int MaxWeaponPurchasesPerTypePerRound = 5;

    public static int CountItems(IReadOnlyList<string> items, string itemId)
    {
        int count = 0;
        for (int i = 0; i < items.Count; i++)
            if (items[i] == itemId) count++;
        return count;
    }

    // The familiar default autobuy sequence. Unsupported or unaffordable
    // entries are skipped, and the first primary that succeeds fills the slot.
    public static readonly string[] AutobuyItems =
    {
        "item_assaultsuit", "item_kevlar", "weapon_m4a1", "weapon_ak47",
        "weapon_famas", "weapon_galilar", "weapon_mp7", "weapon_nova",
        "item_defuser"
    };

    public static bool IsPrimary(string id)
    {
        Cs2WeaponCatalog.WeaponInfo weapon;
        return Cs2WeaponCatalog.TryGet(id, out weapon) &&
            weapon.Slot == FirstPersonViewmodel.WeaponSlot.Primary;
    }

    public static bool IsSecondary(string id)
    {
        Cs2WeaponCatalog.WeaponInfo weapon;
        return Cs2WeaponCatalog.TryGet(id, out weapon) &&
            weapon.Slot == FirstPersonViewmodel.WeaponSlot.Secondary;
    }

    public static bool IsTeamItem(string id, bool counterTerrorist)
    {
        switch (id)
        {
            case "item_defuser":
            case "weapon_usp_silencer":
            case "weapon_hkp2000":
            case "weapon_fiveseven":
            case "weapon_mp9":
            case "weapon_mag7":
            case "weapon_famas":
            case "weapon_m4a1":
            case "weapon_m4a1_silencer":
            case "weapon_aug":
            case "weapon_scar20":
            case "weapon_incgrenade":
                return counterTerrorist;
            case "weapon_glock":
            case "weapon_tec9":
            case "weapon_mac10":
            case "weapon_sawedoff":
            case "weapon_galilar":
            case "weapon_ak47":
            case "weapon_sg556":
            case "weapon_g3sg1":
            case "weapon_molotov":
                return !counterTerrorist;
            default:
                return true;
        }
    }

    public static List<string> BuildRebuy(IReadOnlyList<string> previousPurchases)
    {
        string armor = null;
        string primary = null;
        string secondary = null;
        int flashes = 0;
        bool smoke = false, defuser = false, he = false, molotov = false;
        bool incendiary = false, decoy = false, taser = false;
        for (int i = 0; i < previousPurchases.Count; i++)
        {
            string id = previousPurchases[i];
            switch (id)
            {
                case "item_kevlar":
                case "item_assaultsuit": armor = id; break;
                case "weapon_flashbang": flashes++; break;
                case "weapon_smokegrenade": smoke = true; break;
                case "item_defuser": defuser = true; break;
                case "weapon_hegrenade": he = true; break;
                case "weapon_molotov": molotov = true; break;
                case "weapon_incgrenade": incendiary = true; break;
                case "weapon_decoy": decoy = true; break;
                case "weapon_taser": taser = true; break;
                default:
                    if (IsPrimary(id)) primary = id;
                    else if (IsSecondary(id)) secondary = id;
                    break;
            }
        }
        // Mirrors the traditional cl_rebuy category order. A second flash
        // occupies its later slot, after smoke, kit, and HE.
        List<string> plan = new List<string>(12);
        if (armor != null) plan.Add(armor);
        if (primary != null) plan.Add(primary);
        if (flashes > 0) plan.Add("weapon_flashbang");
        if (smoke) plan.Add("weapon_smokegrenade");
        if (defuser) plan.Add("item_defuser");
        if (he) plan.Add("weapon_hegrenade");
        if (flashes > 1) plan.Add("weapon_flashbang");
        if (secondary != null) plan.Add(secondary);
        if (molotov) plan.Add("weapon_molotov");
        if (incendiary) plan.Add("weapon_incgrenade");
        if (decoy) plan.Add("weapon_decoy");
        if (taser) plan.Add("weapon_taser");
        return plan;
    }
}
