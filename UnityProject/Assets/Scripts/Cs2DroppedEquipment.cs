using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Physical weapon and grenade props left at an eliminated player's position.</summary>
public sealed class Cs2DroppedEquipment : MonoBehaviour
{
    private const int MaximumDrops = 96;
    private const int MaximumItemsPerDeath = 16;
    private const float LifetimeSeconds = 120f;
    private static readonly List<Cs2DroppedEquipment> Active =
        new List<Cs2DroppedEquipment>();
    private static int nextDropId = 1;

    public static event Action<int> PickupRequested;
    public static event Action<int> ConsumedLocally;

    public string ItemId { get; private set; }
    public int DropId { get; private set; }
    public bool RequireUse { get; private set; }
    public int DonorPeerId { get; private set; }
    public float SpawnTime { get; private set; }

    /// <summary>Spawn a set of drops. A host can pass the returned first ID to
    /// clients so pickup and removal refer to the same physical item.</summary>
    public static int SpawnMany(Vector3 position, IReadOnlyList<string> itemIds,
        int firstDropId = 0, bool requireUse = false, int donorPeerId = -1)
    {
        if (itemIds == null || float.IsNaN(position.x) || float.IsNaN(position.y) ||
            float.IsNaN(position.z) || float.IsInfinity(position.x) ||
            float.IsInfinity(position.y) || float.IsInfinity(position.z)) return 0;

        int count = Mathf.Min(itemIds.Count, MaximumItemsPerDeath);
        if (count == 0) return 0;
        if (firstDropId > int.MaxValue - count) return 0;
        if (firstDropId <= 0)
        {
            if (nextDropId > int.MaxValue - MaximumItemsPerDeath)
                nextDropId = 1;
            firstDropId = nextDropId;
        }
        nextDropId = Mathf.Max(nextDropId, firstDropId + count);

        for (int i = 0; i < count; i++)
        {
            Cs2WeaponCatalog.WeaponInfo item;
            if (!Cs2WeaponCatalog.TryGet(itemIds[i], out item) ||
                item.Slot == FirstPersonViewmodel.WeaponSlot.Melee) continue;
            Spawn(position, item, i, firstDropId + i, requireUse,
                donorPeerId);
        }
        EnsurePickupController();
        return firstDropId;
    }

    public static Cs2DroppedEquipment FindById(int dropId)
    {
        if (dropId <= 0) return null;
        for (int i = 0; i < Active.Count; i++)
            if (Active[i] != null && Active[i].DropId == dropId)
                return Active[i];
        return null;
    }

    public static bool TryFindClosest(Vector3 position, float horizontalRadius,
        out Cs2DroppedEquipment closest,
        Predicate<Cs2DroppedEquipment> eligibility = null)
    {
        closest = null;
        float best = horizontalRadius * horizontalRadius;
        for (int i = 0; i < Active.Count; i++)
        {
            Cs2DroppedEquipment candidate = Active[i];
            if (candidate == null || !candidate.isActiveAndEnabled) continue;
            if (eligibility != null && !eligibility(candidate)) continue;
            Vector3 delta = candidate.transform.position - position;
            if (Mathf.Abs(delta.y) > 1.8f) continue;
            delta.y = 0f;
            float distance = delta.sqrMagnitude;
            if (distance >= best) continue;
            best = distance;
            closest = candidate;
        }
        return closest != null;
    }

    public static bool ConsumeById(int dropId, bool notifyLocal = false)
    {
        Cs2DroppedEquipment drop = FindById(dropId);
        if (drop == null) return false;
        drop.Consume(notifyLocal);
        return true;
    }

    public void Consume(bool notifyLocal = true)
    {
        if (!gameObject.activeSelf) return;
        int id = DropId;
        Active.Remove(this);
        gameObject.SetActive(false);
        Destroy(gameObject);
        if (notifyLocal) ConsumedLocally?.Invoke(id);
    }

    public static void RequestPickup(int dropId) => PickupRequested?.Invoke(dropId);

    private static void EnsurePickupController()
    {
        Cs2WeaponInventory inventory = FindObjectOfType<Cs2WeaponInventory>();
        if (inventory != null &&
            inventory.GetComponent<Cs2WorldPickupController>() == null)
            inventory.gameObject.AddComponent<Cs2WorldPickupController>();
    }

    public static void ClearAll()
    {
        for (int i = Active.Count - 1; i >= 0; i--)
            if (Active[i] != null)
            {
                Active[i].gameObject.SetActive(false);
                Destroy(Active[i].gameObject);
            }
        Active.Clear();
    }

    private static void Spawn(Vector3 position, Cs2WeaponCatalog.WeaponInfo item,
        int index, int dropId, bool requireUse, int donorPeerId)
    {
        string path = "Viewmodels/" + item.ResourceKey + "/weapon/weapon";
        GameObject prefab = Resources.Load<GameObject>(path);
        if (prefab == null)
        {
            Debug.LogWarning("CS2 death drop model is missing: " + path);
            return;
        }

        for (int i = Active.Count - 1; i >= 0; i--)
            if (Active[i] == null) Active.RemoveAt(i);
        if (Active.Count >= MaximumDrops)
        {
            Cs2DroppedEquipment oldest = Active[0];
            Active.RemoveAt(0);
            if (oldest != null) Destroy(oldest.gameObject);
        }

        float angle = index * 137.5f * Mathf.Deg2Rad;
        Vector3 outward = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
        GameObject root = new GameObject("Dropped " + item.DisplayName);
        root.layer = 2;
        root.transform.SetPositionAndRotation(
            position + Vector3.up * 0.8f + outward * 0.16f,
            Quaternion.Euler(0f, index * 137.5f, 75f));
        Cs2DroppedEquipment drop = root.AddComponent<Cs2DroppedEquipment>();
        drop.ItemId = item.Id;
        drop.DropId = dropId;
        drop.RequireUse = requireUse;
        drop.DonorPeerId = donorPeerId;
        drop.SpawnTime = Time.time;
        Active.Add(drop);

        GameObject model = Instantiate(prefab, root.transform, false);
        model.name = "Weapon model";
        foreach (Collider collider in model.GetComponentsInChildren<Collider>(true))
            collider.enabled = false;
        foreach (Animator animator in model.GetComponentsInChildren<Animator>(true))
            animator.enabled = false;
        foreach (Animation animation in model.GetComponentsInChildren<Animation>(true))
            animation.enabled = false;
        foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
        {
            renderer.gameObject.layer = 2;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            renderer.receiveShadows = true;
        }

        Bounds localBounds = new Bounds();
        bool found = false;
        foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
        {
            Bounds world = renderer.bounds;
            for (int x = 0; x < 2; x++)
            for (int y = 0; y < 2; y++)
            for (int z = 0; z < 2; z++)
            {
                Vector3 corner = root.transform.InverseTransformPoint(new Vector3(
                    x == 0 ? world.min.x : world.max.x,
                    y == 0 ? world.min.y : world.max.y,
                    z == 0 ? world.min.z : world.max.z));
                if (!found)
                {
                    localBounds = new Bounds(corner, Vector3.zero);
                    found = true;
                }
                else localBounds.Encapsulate(corner);
            }
        }
        BoxCollider box = root.AddComponent<BoxCollider>();
        box.center = found ? localBounds.center : Vector3.zero;
        box.size = found ? new Vector3(
            Mathf.Max(0.06f, localBounds.size.x),
            Mathf.Max(0.06f, localBounds.size.y),
            Mathf.Max(0.06f, localBounds.size.z)) : new Vector3(0.25f, 0.1f, 0.1f);

        Rigidbody body = root.AddComponent<Rigidbody>();
        body.mass = item.Slot == FirstPersonViewmodel.WeaponSlot.Grenade ? 0.35f : 2f;
        body.drag = 0.15f;
        body.angularDrag = 0.25f;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        body.interpolation = RigidbodyInterpolation.Interpolate;
        body.AddForce(outward * 1.2f + Vector3.up * 0.7f, ForceMode.Impulse);
        body.AddTorque(new Vector3(1f, 1.5f, 0.5f) * (index + 1), ForceMode.Impulse);
        Destroy(root, LifetimeSeconds);
    }

    private void OnDestroy()
    {
        Active.Remove(this);
    }
}
