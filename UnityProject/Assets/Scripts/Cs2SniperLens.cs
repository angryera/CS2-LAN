using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Replaces the exported optic caps with a forward view from the lens. The four
/// sniper meshes have caps in their body atlas; AUG and SG 553 use a separate
/// shared_scope_lens material instead.
/// </summary>
public sealed class Cs2SniperLens : MonoBehaviour
{
    private struct LensRegion
    {
        public Rect Rear;
        public Rect Front;
    }

    private struct LensSurface
    {
        public Renderer Renderer;
        public Mesh Mesh;
        public int Bone;
        public Vector3 CenterOS;
        public float RadiusX;
        public float RadiusY;
    }

    private readonly List<Mesh> ownedMeshes = new List<Mesh>();
    private Material glass;
    private Material rearGlass;
    private string weaponId;
    private LensSurface frontSurface;
    private LensSurface rearSurface;
    private Camera opticCamera;
    private RenderTexture opticTexture;
    private Transform sharedLensDisk;

    private void CaptureLens(Renderer renderer, Mesh mesh, int submesh, bool rear = false)
    {
        if (renderer == null || mesh == null || !mesh.isReadable ||
            submesh >= mesh.subMeshCount) return;
        int[] indices = mesh.GetTriangles(submesh);
        if (indices.Length == 0) return;
        Vector3[] vertices = mesh.vertices;
        Vector3 low = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        Vector3 high = new Vector3(float.MinValue, float.MinValue, float.MinValue);
        foreach (int index in indices)
        {
            low = Vector3.Min(low, vertices[index]);
            high = Vector3.Max(high, vertices[index]);
        }
        float radiusX = (high.x - low.x) * 0.5f;
        float radiusY = (high.y - low.y) * 0.5f;
        if (radiusX < 0.001f || radiusY < 0.001f) return;
        LensSurface surface = new LensSurface
        {
            Renderer = renderer, Mesh = mesh, Bone = -1,
            CenterOS = (low + high) * 0.5f,
            RadiusX = radiusX, RadiusY = radiusY
        };
        SkinnedMeshRenderer skinned = renderer as SkinnedMeshRenderer;
        if (skinned != null && mesh.boneWeights.Length == vertices.Length)
        {
            BoneWeight weight = mesh.boneWeights[indices[0]];
            surface.Bone = weight.boneIndex0;
        }
        if (rear) rearSurface = surface;
        else frontSurface = surface;
    }

    private static bool TryFrame(LensSurface surface, out Vector3 center,
        out Vector3 right, out Vector3 up, out Vector3 forward,
        out Vector3 rightScale, out Vector3 upScale)
    {
        center = right = up = forward = rightScale = upScale = Vector3.zero;
        if (surface.Renderer == null || surface.Mesh == null) return false;
        Matrix4x4 skin = surface.Renderer.localToWorldMatrix;
        SkinnedMeshRenderer skinned = surface.Renderer as SkinnedMeshRenderer;
        if (skinned != null && surface.Bone >= 0 && surface.Bone < skinned.bones.Length &&
            surface.Bone < surface.Mesh.bindposes.Length && skinned.bones[surface.Bone] != null)
            skin = skinned.bones[surface.Bone].localToWorldMatrix *
                surface.Mesh.bindposes[surface.Bone];
        center = skin.MultiplyPoint3x4(surface.CenterOS);
        Vector3 x = skin.MultiplyVector(Vector3.right);
        Vector3 y = skin.MultiplyVector(Vector3.up);
        right = x.normalized;
        up = y.normalized;
        forward = Vector3.Cross(right, up).normalized;
        if (forward.sqrMagnitude < 0.5f || x.sqrMagnitude < 0.000001f ||
            y.sqrMagnitude < 0.000001f) return false;
        rightScale = right / (surface.RadiusX * x.magnitude);
        upScale = up / (surface.RadiusY * y.magnitude);
        return true;
    }

    public bool TryGetLensPose(out Vector3 center, out Vector3 forward,
        out float radiusY)
    {
        Vector3 right, up, rightScale, upScale;
        bool valid = TryFrame(frontSurface, out center, out right, out up,
            out forward, out rightScale, out upScale);
        radiusY = valid ? 1f / upScale.magnitude : 0f;
        return valid;
    }

    public void UpdateView(Camera worldCamera, Camera eyeCamera, Cs2Scope scope)
    {
        if (worldCamera == null || !gameObject.activeInHierarchy ||
            (scope != null && scope.HidesViewModel)) return;
        Vector3 center, right, up, forward, rightScale, upScale;
        if (!TryFrame(frontSurface, out center, out right, out up,
            out forward, out rightScale, out upScale)) return;
        if (sharedLensDisk != null)
        {
            // The imported AUG/SG lens mesh is an annulus. Fill its open
            // center so the optic image and reticle actually draw in the lens.
            // The exported inner bezel extends about 2.5 mm behind the
            // shared lens mesh. Put the image on the eye side of that bezel
            // so its polygonal inner wall cannot cut into the optic image.
            sharedLensDisk.SetPositionAndRotation(center - forward * 0.0032f,
                Quaternion.LookRotation(forward, up));
            float radius = Mathf.Min(1f / rightScale.magnitude,
                1f / upScale.magnitude) * 0.995f;
            sharedLensDisk.localScale = new Vector3(radius, radius, 1f);
        }

        if (opticTexture == null)
        {
            opticTexture = new RenderTexture(256, 256, 16, RenderTextureFormat.ARGB32)
            {
                name = weaponId + " optic view", antiAliasing = 1,
                filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
            };
            opticTexture.Create();
            glass.SetTexture("_ScopeView", opticTexture);
            if (rearGlass != null) rearGlass.SetTexture("_ScopeView", opticTexture);
        }
        if (opticCamera == null)
        {
            GameObject cameraObject = new GameObject(weaponId + " optic camera");
            cameraObject.transform.SetParent(transform, false);
            opticCamera = cameraObject.AddComponent<Camera>();
            opticCamera.enabled = false;
            opticCamera.GetUniversalAdditionalCameraData().renderType = CameraRenderType.Base;
            opticCamera.useOcclusionCulling = false;
        }
        opticCamera.transform.SetPositionAndRotation(center + forward * 0.015f,
            Quaternion.LookRotation(forward, up));
        opticCamera.clearFlags = worldCamera.clearFlags;
        opticCamera.backgroundColor = worldCamera.backgroundColor;
        opticCamera.cullingMask = worldCamera.cullingMask & ~(1 << 8);
        opticCamera.nearClipPlane = 0.01f;
        opticCamera.farClipPlane = worldCamera.farClipPlane;
        float hipFov = Cs2WeaponZoomTable.SourceHorizontalFovToVertical(
            Cs2WeaponZoomTable.IsSniper(weaponId) ? 40f : 45f);
        float aimedFov = hipFov;
        if (scope != null && scope.Style == Cs2ScopeStyle.Dot)
        {
            // Match the aimed aperture's screen angle. The firing clips move
            // the lens along its axis, so deriving FOV from the live distance
            // to the eye makes the image pulse on every shot.
            Cs2ZoomInfo zoom;
            if (Cs2WeaponZoomTable.TryGet(weaponId, out zoom))
                aimedFov = Cs2WeaponZoomTable.DotScopeOpticFov(
                    Cs2WeaponZoomTable.SourceHorizontalFovToVertical(zoom.Fov1));
        }
        opticCamera.fieldOfView = Mathf.Lerp(hipFov, aimedFov,
            scope != null && scope.Style == Cs2ScopeStyle.Dot ? scope.AimFraction : 0f);
        opticCamera.aspect = 1f;
        opticCamera.targetTexture = opticTexture;
        opticCamera.Render();

        // These basis vectors make the image and reticle part of the lens
        // surface, including when the skinned optic sways or recoils.
        glass.SetVector("_LensCenterWS", center);
        glass.SetVector("_LensRightWS", rightScale);
        glass.SetVector("_LensUpWS", upScale);
        glass.SetFloat("_SceneMix", 1f);
        float aim = scope != null && scope.Style == Cs2ScopeStyle.Dot
            ? scope.AimFraction : 0f;
        if (!Cs2WeaponZoomTable.IsSniper(weaponId))
        {
            glass.SetFloat("_CenterOpacity", Mathf.Lerp(0.16f, 0.08f, aim));
            glass.SetFloat("_DirtStrength", Mathf.Lerp(0.065f, 0.025f, aim));
        }
        glass.SetFloat("_DotStrength", scope != null && scope.Style == Cs2ScopeStyle.Dot
            ? scope.AimFraction : 0f);
        if (rearGlass != null && TryFrame(rearSurface, out center, out right, out up,
            out forward, out rightScale, out upScale))
        {
            rearGlass.SetVector("_LensCenterWS", center);
            rearGlass.SetVector("_LensRightWS", rightScale);
            rearGlass.SetVector("_LensUpWS", upScale);
            rearGlass.SetFloat("_SceneMix", 1f);
        }
    }

    public static void Apply(GameObject model, string weaponId)
    {
        LensRegion region;
        if (model == null || !Cs2WeaponZoomTable.TryGet(weaponId, out _)) return;
        Shader shader = Resources.Load<Shader>("Scopes/SniperGlass");
        if (shader == null)
        {
            Debug.LogWarning("CS2 sniper lens shader is missing.", model);
            return;
        }
        Cs2SniperLens effect = model.AddComponent<Cs2SniperLens>();
        effect.weaponId = weaponId;
        effect.glass = new Material(shader) { name = weaponId + " scope glass" };
        effect.glass.SetFloat("_SceneMix", 1f);
        if (!Cs2WeaponZoomTable.IsSniper(weaponId))
        {
            // AUG and SG 553 use a bright red-dot sight. The four sniper
            // eyepieces retain the darker shader defaults while unzoomed.
            effect.glass.SetFloat("_SceneBrightness", 1f);
            effect.glass.SetFloat("_CenterOpacity", 0.16f);
            effect.glass.SetFloat("_EdgeOpacity", 0.36f);
            effect.glass.SetFloat("_DirtStrength", 0.065f);
        }
        effect.glass.SetFloat("_DotScale", 5f);
        effect.glass.SetTexture("_ScopeDot", Resources.Load<Texture2D>("Scopes/scope_dot"));
        effect.glass.SetColor("_DotColor", weaponId == "weapon_aug"
            ? new Color(0.25f, 1f, 0.25f, 1f) : Color.white);
        if (!TryRegion(weaponId, out region))
        {
            effect.ReplaceSharedLens(model);
            return;
        }
        effect.rearGlass = new Material(shader) { name = weaponId + " rear scope glass" };
        effect.rearGlass.SetFloat("_SceneMix", 1f);
        effect.glass.renderQueue = shader.renderQueue + 1;
        string materialName = weaponId.Replace("weapon_", "weapon_snip_");
        foreach (SkinnedMeshRenderer renderer in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (!HasWeaponMaterial(renderer.sharedMaterials, materialName)) continue;
            Mesh split = effect.Split(renderer.sharedMesh, region, weaponId);
            if (split == null) continue;
            Material body = renderer.sharedMaterial;
            renderer.sharedMesh = split;
            renderer.sharedMaterials = new[] { body, effect.rearGlass, effect.glass };
            effect.CaptureLens(renderer, split, 1, true);
            effect.CaptureLens(renderer, split, 2);
        }
        foreach (MeshRenderer renderer in model.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (!HasWeaponMaterial(renderer.sharedMaterials, materialName)) continue;
            MeshFilter filter = renderer.GetComponent<MeshFilter>();
            if (filter == null) continue;
            Mesh split = effect.Split(filter.sharedMesh, region, weaponId);
            if (split == null) continue;
            Material body = renderer.sharedMaterial;
            filter.sharedMesh = split;
            renderer.sharedMaterials = new[] { body, effect.rearGlass, effect.glass };
            effect.CaptureLens(renderer, split, 1, true);
            effect.CaptureLens(renderer, split, 2);
        }
    }

    private void ReplaceSharedLens(GameObject model)
    {
        foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
        {
            Material[] materials = renderer.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < materials.Length; i++)
            {
                if (materials[i] == null ||
                    materials[i].name.IndexOf("shared_scope_lens", StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                materials[i] = glass;
                changed = true;
            }
            if (changed)
            {
                renderer.sharedMaterials = materials;
                Mesh mesh = renderer is SkinnedMeshRenderer
                    ? ((SkinnedMeshRenderer)renderer).sharedMesh
                    : renderer.GetComponent<MeshFilter>()?.sharedMesh;
                for (int i = 0; i < materials.Length; i++)
                    if (materials[i] == glass) CaptureLens(renderer, mesh, i);
            }
        }
        if (frontSurface.Renderer != null)
        {
            GameObject disk = new GameObject("Scope lens image",
                typeof(MeshFilter), typeof(MeshRenderer));
            disk.transform.SetParent(transform, false);
            disk.layer = frontSurface.Renderer.gameObject.layer;
            Mesh mesh = CreateLensDisk();
            ownedMeshes.Add(mesh);
            disk.GetComponent<MeshFilter>().sharedMesh = mesh;
            disk.GetComponent<MeshRenderer>().sharedMaterial = glass;
            sharedLensDisk = disk.transform;
        }
    }

    private static Mesh CreateLensDisk()
    {
        const int segments = 48;
        Vector3[] vertices = new Vector3[segments + 1];
        Vector3[] normals = new Vector3[segments + 1];
        int[] triangles = new int[segments * 3];
        normals[0] = Vector3.forward;
        for (int i = 0; i < segments; i++)
        {
            float angle = 2f * Mathf.PI * i / segments;
            vertices[i + 1] = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f);
            normals[i + 1] = Vector3.forward;
            int index = i * 3;
            triangles[index] = 0;
            triangles[index + 1] = i + 1;
            triangles[index + 2] = (i + 1) % segments + 1;
        }
        Mesh mesh = new Mesh { name = "Scope lens image disk" };
        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.triangles = triangles;
        mesh.RecalculateBounds();
        return mesh;
    }

    private Mesh Split(Mesh source, LensRegion region, string id)
    {
        if (source == null || !source.isReadable || source.subMeshCount != 1) return null;
        Vector2[] uv = source.uv;
        Vector3[] normals = source.normals;
        if (uv == null || uv.Length != source.vertexCount ||
            normals == null || normals.Length != source.vertexCount) return null;
        Vector3[] vertices = source.vertices;
        int[] triangles = source.GetTriangles(0);
        // The viewmodel and dropped-weapon exports have the same UV islands,
        // but different bind-pose positions. Locate each cap relative to a
        // small, known part of its own mesh before widening the selection.
        Vector3 anchorLow = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        Vector3 anchorHigh = new Vector3(float.MinValue, float.MinValue, float.MinValue);
        if (id == "weapon_ssg08" || id == "weapon_g3sg1")
        {
            Rect anchor = id == "weapon_ssg08"
                ? Rect.MinMaxRect(.250f, .202f, .301f, .254f)
                : Rect.MinMaxRect(.499f, .678f, .522f, .847f);
            int anchorCount = 0;
            for (int i = 0; i < triangles.Length; i += 3)
            {
                int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
                if (!InRegion(uv[a], anchor) || !InRegion(uv[b], anchor) ||
                    !InRegion(uv[c], anchor) ||
                    (id == "weapon_ssg08" &&
                     (normals[a].z <= 0.85f || normals[b].z <= 0.85f ||
                      normals[c].z <= 0.85f))) continue;
                anchorLow = Vector3.Min(anchorLow, vertices[a]);
                anchorLow = Vector3.Min(anchorLow, vertices[b]);
                anchorLow = Vector3.Min(anchorLow, vertices[c]);
                anchorHigh = Vector3.Max(anchorHigh, vertices[a]);
                anchorHigh = Vector3.Max(anchorHigh, vertices[b]);
                anchorHigh = Vector3.Max(anchorHigh, vertices[c]);
                anchorCount++;
            }
            if (anchorCount < 30) return null;
        }
        float ssgFrontZ = (anchorLow.z + anchorHigh.z) * 0.5f;
        Vector2 g3RearCenter = new Vector2((anchorLow.x + anchorHigh.x) * 0.5f,
            (anchorLow.y + anchorHigh.y) * 0.5f);
        List<int> body = new List<int>(triangles.Length);
        List<int> rear = new List<int>(600);
        List<int> front = new List<int>(600);
        for (int i = 0; i < triangles.Length; i += 3)
        {
            int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
            bool rearCap = InRegion(uv[a], region.Rear) &&
                InRegion(uv[b], region.Rear) && InRegion(uv[c], region.Rear) &&
                normals[a].z < -0.6f && normals[b].z < -0.6f &&
                normals[c].z < -0.6f &&
                (id != "weapon_g3sg1" ||
                 (normals[a].z < -0.85f && normals[b].z < -0.85f &&
                  normals[c].z < -0.85f &&
                  ((Vector2)vertices[a] - g3RearCenter).sqrMagnitude < 0.000441f &&
                  ((Vector2)vertices[b] - g3RearCenter).sqrMagnitude < 0.000441f &&
                  ((Vector2)vertices[c] - g3RearCenter).sqrMagnitude < 0.000441f));
            bool frontCap = InRegion(uv[a], region.Front) &&
                InRegion(uv[b], region.Front) && InRegion(uv[c], region.Front) &&
                normals[a].z > 0.85f && normals[b].z > 0.85f &&
                normals[c].z > 0.85f &&
                (id != "weapon_ssg08" ||
                 (Mathf.Abs(vertices[a].z - ssgFrontZ) < 0.004f &&
                  Mathf.Abs(vertices[b].z - ssgFrontZ) < 0.004f &&
                  Mathf.Abs(vertices[c].z - ssgFrontZ) < 0.004f));
            List<int> destination = rearCap ? rear : frontCap ? front : body;
            destination.Add(a);
            destination.Add(b);
            destination.Add(c);
        }
        // A missing lens selection means the imported model layout changed.
        // Keep its original material instead of making the whole gun glass.
        if (rear.Count < 90 || front.Count < 90) return null;
        Mesh result = Instantiate(source);
        result.name = source.name + " + scope glass";
        result.subMeshCount = 3;
        result.SetTriangles(body, 0, false);
        result.SetTriangles(rear, 1, false);
        result.SetTriangles(front, 2, false);
        result.bounds = source.bounds;
        ownedMeshes.Add(result);
        return result;
    }

    private static bool InRegion(Vector2 uv, Rect region)
    {
        // glTFast converts glTF's top-left UV origin to Unity's bottom-left.
        Vector2 sourceUv = new Vector2(uv.x, 1f - uv.y);
        return region.Contains(sourceUv);
    }

    private static bool HasWeaponMaterial(Material[] materials, string name)
    {
        return materials != null && materials.Length == 1 && materials[0] != null &&
            materials[0].name.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static bool TryRegion(string weaponId, out LensRegion region)
    {
        region = new LensRegion();
        switch (weaponId)
        {
            // UV islands for the rear and front optic caps in the official
            // body_hd meshes. The same weapon mesh is used by T and CT arms.
            case "weapon_awp":
                region.Rear = Rect.MinMaxRect(.221f, .018f, .261f, .057f);
                region.Front = Rect.MinMaxRect(.219f, .173f, .265f, .219f);
                return true;
            case "weapon_ssg08":
                region.Rear = Rect.MinMaxRect(.905f, .184f, .945f, .224f);
                region.Front = Rect.MinMaxRect(.246f, .198f, .305f, .259f);
                return true;
            case "weapon_scar20":
                region.Rear = Rect.MinMaxRect(.073f, .209f, .112f, .249f);
                region.Front = Rect.MinMaxRect(.121f, .691f, .180f, .750f);
                return true;
            case "weapon_g3sg1":
                region.Rear = Rect.MinMaxRect(.851f, .131f, .893f, .174f);
                region.Front = Rect.MinMaxRect(.722f, .052f, .773f, .104f);
                return true;
            default:
                return false;
        }
    }

    private void OnDestroy()
    {
        if (opticCamera != null)
        {
            if (Application.isPlaying) Destroy(opticCamera.gameObject);
            else DestroyImmediate(opticCamera.gameObject);
        }
        if (opticTexture != null)
        {
            opticTexture.Release();
            if (Application.isPlaying) Destroy(opticTexture);
            else DestroyImmediate(opticTexture);
        }
        foreach (Mesh mesh in ownedMeshes)
            if (mesh != null)
            {
                if (Application.isPlaying) Destroy(mesh);
                else DestroyImmediate(mesh);
            }
        if (glass != null)
        {
            if (Application.isPlaying) Destroy(glass);
            else DestroyImmediate(glass);
        }
        if (rearGlass != null)
        {
            if (Application.isPlaying) Destroy(rearGlass);
            else DestroyImmediate(rearGlass);
        }
    }
}
