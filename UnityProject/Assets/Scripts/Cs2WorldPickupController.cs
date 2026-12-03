using UnityEngine;

/// <summary>Player interaction with dropped equipment. Empty weapon slots pick
/// up ordinary death drops on contact; E picks up or swaps a nearby item.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Cs2WeaponInventory))]
public sealed class Cs2WorldPickupController : MonoBehaviour
{
    private const float PickupRadius = 1.4f;
    private const float SpawnGraceSeconds = 0.5f;
    private const float ClientRequestInterval = 0.6f;

    private Cs2WeaponInventory inventory;
    private Cs2Damageable body;
    private FirstPersonViewer viewer;
    private Cs2DroppedEquipment focused;
    private int pendingDropId;
    private float nextClientRequestTime;
    private GUIStyle promptStyle;

    private void Awake()
    {
        inventory = GetComponent<Cs2WeaponInventory>();
        body = GetComponent<Cs2Damageable>();
        viewer = GetComponent<FirstPersonViewer>();
    }

    private void Update()
    {
        focused = null;
        if (inventory == null || viewer == null || !viewer.IsCursorLocked ||
            viewer.IsUiInputBlocked || viewer.IsCombatLocked ||
            body != null && (!body.IsAlive || body.Team == Cs2MatchTeam.Neutral))
            return;

        bool usePressed = Input.GetKeyDown(KeyCode.E);
        Cs2DroppedEquipment closest;
        if (Cs2DroppedEquipment.TryFindClosest(transform.position,
            PickupRadius, out closest) &&
            Time.time - closest.SpawnTime >= SpawnGraceSeconds)
            focused = closest;
        if (usePressed)
        {
            if (focused != null) TryPickupDrop(focused);
            return;
        }

        Cs2DroppedEquipment automatic;
        if (Cs2DroppedEquipment.TryFindClosest(transform.position,
            PickupRadius, out automatic, IsAutomaticCandidate))
            TryPickupDrop(automatic);
    }

    private bool IsAutomaticCandidate(Cs2DroppedEquipment drop)
    {
        if (Time.time - drop.SpawnTime < SpawnGraceSeconds ||
            !CanAutoPickup(drop.ItemId)) return false;
        if (!drop.RequireUse) return true;
        Cs2LanSession lan = Cs2LanSession.Instance;
        int localId = lan != null ? lan.LocalPlayerId : -1;
        return drop.DonorPeerId >= 0 && localId >= 0 &&
            drop.DonorPeerId != localId;
    }

    /// <summary>Attempt one world-item transfer. Also used by Play probes so
    /// the transfer can be verified without synthesizing keyboard input.</summary>
    public bool TryPickupDrop(Cs2DroppedEquipment drop)
    {
        if (drop == null || !drop.isActiveAndEnabled ||
            Cs2DroppedEquipment.FindById(drop.DropId) != drop ||
            inventory == null ||
            body != null && (!body.IsAlive || body.Team == Cs2MatchTeam.Neutral))
            return false;
        Vector3 delta = drop.transform.position - transform.position;
        if (Mathf.Abs(delta.y) > 1.8f) return false;
        delta.y = 0f;
        if (delta.sqrMagnitude > PickupRadius * PickupRadius) return false;

        Cs2LanSession lan = Cs2LanSession.Instance;
        if (lan != null && lan.IsClient)
        {
            if (pendingDropId == drop.DropId &&
                Time.time < nextClientRequestTime) return false;
            pendingDropId = drop.DropId;
            nextClientRequestTime = Time.time + ClientRequestInterval;
            Cs2DroppedEquipment.RequestPickup(drop.DropId);
            return false;
        }

        if (inventory.TryPickupWorldItem(drop.ItemId))
        {
            drop.Consume();
            return true;
        }
        return false;
    }

    private bool CanAutoPickup(string itemId)
    {
        Cs2WeaponCatalog.WeaponInfo weapon;
        if (!Cs2WeaponCatalog.TryGet(itemId, out weapon)) return false;
        switch (weapon.Slot)
        {
            case FirstPersonViewmodel.WeaponSlot.Primary:
            case FirstPersonViewmodel.WeaponSlot.Secondary:
            case FirstPersonViewmodel.WeaponSlot.Equipment:
                return string.IsNullOrEmpty(inventory.GetWeaponId(weapon.Slot));
            case FirstPersonViewmodel.WeaponSlot.Grenade:
                int carried = inventory.Grenades.Count +
                    Mathf.Max(0, inventory.FlashbangCount - 1);
                return carried < 4 && (itemId == "weapon_flashbang"
                    ? inventory.FlashbangCount < 2 : !inventory.IsOwned(itemId));
            default:
                return false;
        }
    }

    private void OnGUI()
    {
        if (focused == null) return;
        Cs2WeaponCatalog.WeaponInfo weapon;
        if (!Cs2WeaponCatalog.TryGet(focused.ItemId, out weapon)) return;
        if (promptStyle == null)
        {
            promptStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 16,
                fontStyle = FontStyle.Bold
            };
            promptStyle.normal.textColor = Color.white;
        }

        Rect rect = new Rect((Screen.width - 330f) * 0.5f,
            Screen.height * 0.61f, 330f, 38f);
        Color previous = GUI.color;
        GUI.depth = -10;
        GUI.color = new Color(0.035f, 0.055f, 0.07f, 0.76f);
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = Color.white;
        GUI.Label(rect, "[E]  PICK UP " + weapon.DisplayName.ToUpperInvariant(),
            promptStyle);
        GUI.color = previous;
    }
}
