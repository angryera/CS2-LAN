using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

/// <summary>
/// Builds a scene-local navigation mesh from the map's physics colliders.
/// Bots query this mesh for complete routes through the map.
/// </summary>
[DisallowMultipleComponent]
public sealed class Cs2BotNavigation : MonoBehaviour
{
    private const float MapRootWaitSeconds = 10f;
    private const float PathEndpointRadius = 0.85f;

    private NavMeshData navMeshData;
    private NavMeshDataInstance navMeshInstance;
    private AsyncOperation buildOperation;
    private readonly List<NavMeshBuildSource> sources = new List<NavMeshBuildSource>();
    private int agentTypeId;

    public bool IsReady { get; private set; }
    public bool HasFailed => !string.IsNullOrEmpty(FailureReason);
    public string FailureReason { get; private set; }
    public bool IsBuilding => buildOperation != null && !buildOperation.isDone;

    /// <summary>Returns one navigation service owned by the active map scene.</summary>
    public static Cs2BotNavigation Create()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid() || !scene.isLoaded)
        {
            Debug.LogError("CS2 bot navigation: no active loaded scene.");
            return null;
        }

        foreach (GameObject root in scene.GetRootGameObjects())
        {
            Cs2BotNavigation existing = root.GetComponent<Cs2BotNavigation>();
            if (existing != null) return existing;
        }

        GameObject owner = new GameObject("Bot Navigation");
        SceneManager.MoveGameObjectToScene(owner, scene);
        return owner.AddComponent<Cs2BotNavigation>();
    }

    private void Start()
    {
        StartCoroutine(BuildWhenMapReady());
    }

    private IEnumerator BuildWhenMapReady()
    {
        Transform collisionRoot = null;
        float deadline = Time.realtimeSinceStartup + MapRootWaitSeconds;
        while (collisionRoot == null && Time.realtimeSinceStartup < deadline)
        {
            collisionRoot = FindCollisionRoot();
            if (collisionRoot == null) yield return null;
        }
        if (collisionRoot == null)
        {
            Fail("map collision root was not found in " + gameObject.scene.name);
            yield break;
        }

        try
        {
            BeginBuild(collisionRoot);
        }
        catch (Exception exception)
        {
            Fail("could not start the navigation build: " + exception.Message);
        }
        if (HasFailed) yield break;

        yield return buildOperation;
        buildOperation = null;
        try
        {
            CompleteBuild();
        }
        catch (Exception exception)
        {
            Fail("could not finish the navigation build: " + exception.Message);
        }
        sources.Clear();
    }

    private void CompleteBuild()
    {
        if (navMeshData == null)
        {
            Fail("the navigation build returned no data");
            return;
        }

        // An update can complete without producing any walkable polygons. The
        // player spawn is the first place bots need a valid route.
        navMeshInstance = NavMesh.AddNavMeshData(navMeshData);
        if (!navMeshInstance.valid)
        {
            Fail("the built navigation data could not be added to the scene");
            return;
        }
        FirstPersonViewer player = null;
        foreach (GameObject root in gameObject.scene.GetRootGameObjects())
        {
            player = root.GetComponentInChildren<FirstPersonViewer>();
            if (player != null) break;
        }
        Vector3 sampled;
        if (player != null && !Sample(player.transform.position, 3f, out sampled))
        {
            Fail("no walkable navigation surface was found near the player spawn");
            return;
        }

        IsReady = true;
        Debug.Log("CS2 bot navigation: ready for " + gameObject.scene.name + ".");
    }

    private Transform FindCollisionRoot()
    {
        string expected = "Map Collision (" + gameObject.scene.name + ")";
        foreach (GameObject root in gameObject.scene.GetRootGameObjects())
            if (root.name == expected) return root.transform;
        return null;
    }

    private void BeginBuild(Transform collisionRoot)
    {
        NavMeshBuilder.CollectSources(collisionRoot, ~0,
            NavMeshCollectGeometry.PhysicsColliders, 0,
            new List<NavMeshBuildMarkup>(), sources);

        // CollectSources is restricted to the collision hierarchy, and this
        // guard makes future helper objects under that root harmless.
        for (int i = sources.Count - 1; i >= 0; i--)
        {
            Collider collider = sources[i].component as Collider;
            if (collider == null || !collider.enabled || collider.isTrigger ||
                !collider.transform.IsChildOf(collisionRoot))
                sources.RemoveAt(i);
        }
        if (sources.Count == 0)
        {
            Fail("the map collision root contains no usable colliders");
            return;
        }

        // Imported maps use MeshColliders, while compact authored maps may use
        // primitive colliders. Both contribute PhysicsCollider build sources.
        Collider[] colliders = collisionRoot.GetComponentsInChildren<Collider>();
        Bounds worldBounds = new Bounds();
        bool hasBounds = false;
        foreach (Collider collider in colliders)
        {
            if (!collider.enabled || collider.isTrigger) continue;
            if (!hasBounds)
            {
                worldBounds = collider.bounds;
                hasBounds = true;
            }
            else worldBounds.Encapsulate(collider.bounds);
        }
        if (!hasBounds)
        {
            Fail("the map collision colliders have no bounds");
            return;
        }

        if (NavMesh.GetSettingsCount() == 0)
        {
            Fail("the project has no navigation agent settings");
            return;
        }
        NavMeshBuildSettings settings = NavMesh.GetSettingsByIndex(0);
        agentTypeId = settings.agentTypeID;
        settings.agentRadius = 16f * FirstPersonViewer.MetersPerSourceUnit;
        settings.agentHeight = 72f * FirstPersonViewer.MetersPerSourceUnit;
        settings.agentClimb = 18f * FirstPersonViewer.MetersPerSourceUnit;
        settings.agentSlope = Mathf.Acos(0.7f) * Mathf.Rad2Deg;
        settings.minRegionArea = 0.25f;
        // Four voxels across the agent radius preserves indoor passages
        // without the much higher cost of an 0.08 m full-map bake.
        settings.overrideVoxelSize = true;
        settings.voxelSize = 0.1f;

        // NavMeshData's position is the center of its local build bounds.
        // Source transforms remain in world space.
        worldBounds.Expand(2f);
        navMeshData = new NavMeshData(agentTypeId);
        navMeshData.position = worldBounds.center;
        Bounds localBounds = new Bounds(Vector3.zero, worldBounds.size);
        buildOperation = NavMeshBuilder.UpdateNavMeshDataAsync(
            navMeshData, settings, sources, localBounds);
        if (buildOperation == null)
            Fail("Unity did not start the asynchronous navigation build");
    }

    private NavMeshQueryFilter QueryFilter()
    {
        return new NavMeshQueryFilter
        {
            agentTypeID = agentTypeId,
            areaMask = NavMesh.AllAreas
        };
    }

    private bool Sample(Vector3 near, float radius, out Vector3 point)
    {
        NavMeshHit hit;
        if (radius > 0f && NavMesh.SamplePosition(near, out hit, radius, QueryFilter()))
        {
            point = hit.position;
            return true;
        }
        point = default(Vector3);
        return false;
    }

    public bool TrySample(Vector3 near, float radius, out Vector3 point)
    {
        point = default(Vector3);
        return IsReady && Sample(near, radius, out point);
    }

    /// <summary>Returns true only for a complete path to the destination.</summary>
    public bool TryPath(Vector3 from, Vector3 to, NavMeshPath path)
    {
        if (path == null) return false;
        path.ClearCorners();
        if (!IsReady) return false;
        Vector3 start;
        Vector3 end;
        if (!Sample(from, PathEndpointRadius, out start) ||
            !Sample(to, PathEndpointRadius, out end)) return false;
        return NavMesh.CalculatePath(start, end, QueryFilter(), path) &&
            path.status == NavMeshPathStatus.PathComplete;
    }

    private void Fail(string reason)
    {
        IsReady = false;
        FailureReason = reason;
        Debug.LogError("CS2 bot navigation: " + reason + ".", this);
        if (navMeshInstance.valid) navMeshInstance.Remove();
    }

    private void OnDestroy()
    {
        IsReady = false;
        if (buildOperation != null && !buildOperation.isDone && navMeshData != null)
            NavMeshBuilder.Cancel(navMeshData);
        if (navMeshInstance.valid) navMeshInstance.Remove();
        if (navMeshData != null) Destroy(navMeshData);
    }
}
