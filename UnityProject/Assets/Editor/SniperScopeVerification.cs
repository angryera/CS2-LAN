using System;
using UnityEditor;
using UnityEngine;

/// <summary>Checks the real imported scope assets and optic mesh split.</summary>
public static class SniperScopeVerification
{
    [MenuItem("Tools/CS2 Viewer/Verify Sniper Scopes")]
    public static void Verify()
    {
        string detail;
        if (!Cs2WeaponZoomTable.MatchesOfficial(out detail))
            throw new Exception(detail);
        foreach (string texture in new[] { "scope_circle", "scope_lens", "scope_line_blur" })
            if (Resources.Load<Texture2D>("Scopes/" + texture) == null)
                throw new Exception("Missing scope texture: " + texture);
        Shader glassShader = Resources.Load<Shader>("Scopes/SniperGlass");
        if (glassShader == null || !glassShader.isSupported)
            throw new Exception("Scope glass shader is missing or unsupported.");
        VerifySceneLens(glassShader);
        foreach (string key in new[] { "awp", "ssg08", "scar20", "g3sg1", "aug", "sg556" })
        {
            CheckModel("Viewmodels/" + key + "/animated/animated", key);
            CheckModel("Viewmodels/ct/" + key + "/animated/animated", key);
            CheckModel("Viewmodels/" + key + "/weapon/weapon", key);
        }
        Debug.Log("CS2 Viewer: scope verification passed (six rifles, T/CT/fallback optic meshes, forward optic view, lens reticles, scope textures, zoom profiles).");
    }

    private static void VerifySceneLens(Shader shader)
    {
        if (shader.renderQueue <= 2000 || shader.renderQueue >= 2500)
            throw new Exception("Scope glass must draw after the solid viewmodel.");

        GameObject cameraObject = new GameObject("Sniper glass verification camera");
        GameObject lens = GameObject.CreatePrimitive(PrimitiveType.Quad);
        GameObject obstruction = GameObject.CreatePrimitive(PrimitiveType.Quad);
        Material material = new Material(shader);
        Material rearMaterial = new Material(shader);
        Material solid = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
        Material black = new Material(solid);
        Texture2D forward = new Texture2D(1, 1, TextureFormat.RGBA32, false);
        RenderTexture target = new RenderTexture(64, 64, 24, RenderTextureFormat.ARGB32);
        Texture2D readback = new Texture2D(1, 1, TextureFormat.RGBA32, false);
        RenderTexture previous = RenderTexture.active;
        try
        {
            forward.SetPixel(0, 0, new Color(0.1f, 0.8f, 0.2f, 1f));
            forward.Apply();
            material.SetTexture("_ScopeView", forward);
            rearMaterial.SetTexture("_ScopeView", forward);
            material.SetVector("_LensCenterWS", new Vector3(0f, 0f, 1f));
            material.SetVector("_LensRightWS", Vector3.right);
            material.SetVector("_LensUpWS", Vector3.up);
            rearMaterial.SetVector("_LensCenterWS", new Vector3(0f, 0f, 1f));
            rearMaterial.SetVector("_LensRightWS", Vector3.right);
            rearMaterial.SetVector("_LensUpWS", Vector3.up);
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.8f, 0.6f, 0.2f, 1f);
            camera.cullingMask = 1 << 8;
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = 10f;
            camera.targetTexture = target;
            lens.name = "Sniper glass verification quad";
            lens.layer = 8;
            lens.transform.position = new Vector3(0f, 0f, 1f);
            obstruction.layer = 8;
            obstruction.transform.position = new Vector3(0f, 0f, 0.9f);
            black.SetColor("_BaseColor", Color.black);
            obstruction.GetComponent<Renderer>().sharedMaterial = black;
            obstruction.SetActive(false);
            Renderer renderer = lens.GetComponent<Renderer>();
            solid.SetColor("_BaseColor", Color.red);
            renderer.sharedMaterial = solid;

            lens.SetActive(false);
            Color scene = ReadCenter(camera, target, readback);
            lens.SetActive(true);
            Color solidPixel = ReadCenter(camera, target, readback);
            if (Mathf.Abs(scene.r - solidPixel.r) < 0.1f)
                throw new Exception("Sniper lens render probe did not draw its reference quad: scene=" +
                    scene + " solid=" + solidPixel);
            renderer.sharedMaterial = material;
            // Unity's renderer queue cache updates on the first Render after a
            // material swap in batch mode; read the settled second frame.
            ReadCenter(camera, target, readback);
            Color throughGlass = ReadCenter(camera, target, readback);
            material.SetFloat("_SceneMix", 0f);
            Color glassOnly = ReadCenter(camera, target, readback);
            material.SetFloat("_SceneMix", 1f);
            float centerOpacity = material.GetFloat("_CenterOpacity");
            float edgeOpacity = material.GetFloat("_EdgeOpacity");
            float dirtStrength = material.GetFloat("_DirtStrength");
            float sceneBrightness = material.GetFloat("_SceneBrightness");
            material.SetFloat("_CenterOpacity", 0f);
            material.SetFloat("_EdgeOpacity", 0f);
            material.SetFloat("_DirtStrength", 0f);
            material.SetFloat("_SceneBrightness", 1f);
            Color fullView = ReadCenter(camera, target, readback);
            material.SetFloat("_CenterOpacity", centerOpacity);
            material.SetFloat("_EdgeOpacity", edgeOpacity);
            material.SetFloat("_DirtStrength", dirtStrength);
            material.SetFloat("_SceneBrightness", sceneBrightness);
            float visibleScene = throughGlass.g - glassOnly.g;
            float fullScene = fullView.g - glassOnly.g;
            if (fullScene < 0.2f || visibleScene < fullScene * 0.07f ||
                visibleScene > fullScene * 0.45f ||
                throughGlass.g < throughGlass.r + 0.03f)
                throw new Exception("Unzoomed sniper glass must show a dim forward view: " +
                    "glass=" + glassOnly + " lens=" + throughGlass +
                    " fullView=" + fullView + " background=" + scene +
                    " solid=" + solidPixel);
            // A nearer scope rim must stay in front of the lens. The old
            // ZTest Always shader failed this and painted the map onto metal.
            obstruction.SetActive(true);
            ReadCenter(camera, target, readback);
            Color occluded = ReadCenter(camera, target, readback);
            if (occluded.r > 0.15f || occluded.g > 0.15f || occluded.b > 0.15f)
                throw new Exception("Scope lens drew through nearer housing: " + occluded);
            obstruction.SetActive(false);
            renderer.sharedMaterial = rearMaterial;
            ReadCenter(camera, target, readback);
            Color rearGlass = ReadCenter(camera, target, readback);
            if (Mathf.Abs(rearGlass.g - throughGlass.g) > 0.05f ||
                rearGlass.g < rearGlass.r + 0.03f)
                throw new Exception("Rear eyepiece does not match the dim forward view: " +
                    rearGlass + " front=" + throughGlass);
        }
        finally
        {
            RenderTexture.active = previous;
            UnityEngine.Object.DestroyImmediate(cameraObject);
            UnityEngine.Object.DestroyImmediate(lens);
            UnityEngine.Object.DestroyImmediate(obstruction);
            UnityEngine.Object.DestroyImmediate(material);
            UnityEngine.Object.DestroyImmediate(rearMaterial);
            UnityEngine.Object.DestroyImmediate(solid);
            UnityEngine.Object.DestroyImmediate(black);
            UnityEngine.Object.DestroyImmediate(forward);
            UnityEngine.Object.DestroyImmediate(readback);
            target.Release();
            UnityEngine.Object.DestroyImmediate(target);
        }
    }

    private static Color ReadCenter(Camera camera, RenderTexture target, Texture2D readback)
    {
        camera.Render();
        RenderTexture.active = target;
        readback.ReadPixels(new Rect(32, 32, 1, 1), 0, 0);
        readback.Apply();
        return readback.GetPixel(0, 0);
    }

    private static void CheckModel(string path, string key)
    {
        GameObject prefab = Resources.Load<GameObject>(path);
        if (prefab == null) throw new Exception("Missing sniper model: " + path);
        GameObject model = UnityEngine.Object.Instantiate(prefab);
        try
        {
            Cs2SniperLens.Apply(model, "weapon_" + key);
            bool found = false;
            bool sniper = Cs2WeaponZoomTable.IsSniper("weapon_" + key);
            bool rearFound = false;
            bool frontFound = false;
            foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
            {
                Mesh mesh = renderer is SkinnedMeshRenderer
                    ? ((SkinnedMeshRenderer)renderer).sharedMesh
                    : renderer.GetComponent<MeshFilter>()?.sharedMesh;
                Material[] materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    if (materials[i] == null ||
                        materials[i].shader.name != "CS2/SniperGlass") continue;
                    float brightness = materials[i].GetFloat("_SceneBrightness");
                    if (sniper ? brightness > 0.4f : brightness < 0.9f)
                        throw new Exception("Incorrect unzoomed optic brightness: " +
                            path + " material=" + materials[i].name +
                            " brightness=" + brightness);
                    if (mesh == null || i >= mesh.subMeshCount ||
                        mesh.GetTriangles(i).Length < (sniper ? 90 : 3))
                        throw new Exception("Optic faces were not isolated: " + path);
                    if (sniper && !CoversLensCenter(mesh, i))
                        throw new Exception("Sniper glass leaves the aperture center opaque: " +
                            path + " material=" + materials[i].name);
                    if (materials[i].name.IndexOf("rear scope glass",
                        StringComparison.OrdinalIgnoreCase) >= 0) rearFound = true;
                    else frontFound = true;
                    for (int j = 0; j < materials.Length; j++)
                        if (j != i && materials[j] != null &&
                            materials[j].shader.name != "CS2/SniperGlass" &&
                            materials[j].renderQueue >= materials[i].renderQueue)
                            throw new Exception("Lens must draw after the solid weapon: " + path);
                    found = true;
                }
            }
            if (!found) throw new Exception("No glass optic material: " + path);
            if (!sniper && model.transform.Find("Scope lens image") == null)
                throw new Exception("Dot optic has no image surface: " + path);
            if (sniper && (!rearFound || !frontFound))
                throw new Exception("Sniper rear and front caps were not separated: " + path);
            if (sniper)
            {
                Material rear = null, front = null;
                foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
                    foreach (Material candidate in renderer.sharedMaterials)
                        if (candidate != null && candidate.shader.name == "CS2/SniperGlass")
                        {
                            if (candidate.name.IndexOf("rear scope glass",
                                StringComparison.OrdinalIgnoreCase) >= 0) rear = candidate;
                            else front = candidate;
                        }
                if (rear == null || front == null || rear.renderQueue >= front.renderQueue)
                    throw new Exception("Front cap must draw after rear eyepiece: " + path);
            }
            if ((sniper && path.EndsWith("/animated/animated",
                    StringComparison.Ordinal)) ||
                path == "Viewmodels/aug/animated/animated" ||
                path == "Viewmodels/sg556/animated/animated")
                VerifyMovingOptic(model, path);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(model);
        }
    }

    private static void VerifyMovingOptic(GameObject model, string path)
    {
        GameObject cameraObject = new GameObject("Forward optic test world camera");
        GameObject poseRoot = null;
        Texture2D pixel = new Texture2D(1, 1, TextureFormat.RGBA32, false);
        RenderTexture previous = RenderTexture.active;
        try
        {
            Camera world = cameraObject.AddComponent<Camera>();
            world.clearFlags = CameraClearFlags.SolidColor;
            world.backgroundColor = Color.magenta;
            world.cullingMask = 0;
            Cs2SniperLens optic = model.GetComponent<Cs2SniperLens>();
            if (optic == null) throw new Exception("Missing lens controller: " + path);
            Vector3 lensCenter, lensForward;
            float lensRadius;
            if (!optic.TryGetLensPose(out lensCenter, out lensForward, out lensRadius))
                throw new Exception("Lens pose is missing: " + path);
            bool dotOptic = path == "Viewmodels/aug/animated/animated" ||
                path == "Viewmodels/sg556/animated/animated";
            if (dotOptic)
            {
                bool foundAim = false;
                foreach (AnimationClip clip in Resources.LoadAll<AnimationClip>(path))
                    if (clip.name.ToLowerInvariant().EndsWith("ironsight_fidget"))
                    {
                        clip.SampleAnimation(model, 0f);
                        if (!optic.TryGetLensPose(out lensCenter, out lensForward,
                            out lensRadius))
                            throw new Exception("Aimed lens pose is missing.");
                        if (Mathf.Abs(lensCenter.x) > 0.025f ||
                            Vector3.Dot(lensForward, Vector3.forward) < 0.9f)
                            throw new Exception("Aimed optic is off-axis: " + lensCenter +
                                " forward=" + lensForward);
                        foundAim = true;
                        break;
                    }
                if (!foundAim) throw new Exception("Dot optic ironsight pose is missing: " + path);
            }
            optic.UpdateView(world, null, null);
            Material lens = null;
            Material rearLens = null;
            foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
                foreach (Material material in renderer.sharedMaterials)
                    if (material != null && material.shader.name == "CS2/SniperGlass")
                    {
                        if (material.name.IndexOf("rear scope glass",
                            StringComparison.OrdinalIgnoreCase) >= 0) rearLens = material;
                        else lens = material;
                    }
            RenderTexture view = lens != null ? lens.GetTexture("_ScopeView") as RenderTexture : null;
            if (view == null) throw new Exception("Lens did not render a forward view: " + path);
            if (rearLens != null && rearLens.GetTexture("_ScopeView") != view)
                throw new Exception("Sniper rear lens did not share the forward view: " + path);
            RenderTexture.active = view;
            pixel.ReadPixels(new Rect(128, 128, 1, 1), 0, 0);
            pixel.Apply();
            Color color = pixel.GetPixel(0, 0);
            RenderTexture.active = previous;
            if (color.r < 0.8f || color.g > 0.2f || color.b < 0.8f)
                throw new Exception("Forward optic camera did not render the scene: " + path +
                    " pixel=" + color);
            if (rearLens != null)
                VerifyRenderedEyepiece(model, optic, world, pixel, path);
            Vector4 first = lens.GetVector("_LensCenterWS");
            Vector4 rearFirst = rearLens != null ? rearLens.GetVector("_LensCenterWS") : Vector4.zero;
            model.transform.position += Vector3.right;
            optic.UpdateView(world, null, null);
            Vector4 second = lens.GetVector("_LensCenterWS");
            if (Mathf.Abs(second.x - first.x - 1f) > 0.01f)
                throw new Exception("Lens view did not follow weapon movement: " + path +
                    " before=" + first + " after=" + second);
            if (rearLens != null && Mathf.Abs(rearLens.GetVector("_LensCenterWS").x -
                rearFirst.x - 1f) > 0.01f)
                throw new Exception("Sniper rear lens did not follow weapon movement: " + path);
            if (dotOptic)
            {
                Cs2Scope scope = cameraObject.AddComponent<Cs2Scope>();
                string weaponId = path.Contains("/aug/") ? "weapon_aug" : "weapon_sg556";
                scope.SetWeapon(weaponId);
                if (!scope.TryCycle()) throw new Exception("Dot optic could not zoom: " + path);
                scope.Tick(1f);
                if (!optic.TryGetLensPose(out lensCenter, out lensForward,
                    out lensRadius))
                    throw new Exception("Aimed lens pose was lost.");
                const float eyeDistance = 0.22f;
                cameraObject.transform.position = lensCenter - lensForward * eyeDistance;
                optic.UpdateView(world, world, scope);
                Camera opticView = model.GetComponentInChildren<Camera>(true);
                Cs2ZoomInfo zoom;
                if (!Cs2WeaponZoomTable.TryGet(weaponId, out zoom))
                    throw new Exception("Missing dot optic zoom profile: " + weaponId);
                float expectedFov = Cs2WeaponZoomTable.DotScopeOpticFov(
                    Cs2WeaponZoomTable.SourceHorizontalFovToVertical(zoom.Fov1));
                if (opticView == null || Mathf.Abs(opticView.fieldOfView - expectedFov) > 0.2f ||
                    opticView.fieldOfView >= 12f)
                    throw new Exception("Aimed dot optic still minifies the scene: actual=" +
                        (opticView != null ? opticView.fieldOfView.ToString("0.00") : "missing") +
                        " expected=" + expectedFov.ToString("0.00"));
                AnimationClip fireClip = null;
                AnimationClip aimClip = null;
                foreach (AnimationClip clip in Resources.LoadAll<AnimationClip>(path))
                {
                    string name = clip.name.ToLowerInvariant();
                    if (name.EndsWith("fire_ironsight")) fireClip = clip;
                    if (name.EndsWith("ironsight_fidget")) aimClip = clip;
                }
                if (fireClip == null || aimClip == null)
                    throw new Exception("Missing aimed firing pose: " + path);
                Vector3 aimedCenter = lensCenter;
                float aimedRadius = lensRadius;
                Vector3 aimedForward = lensForward;
                Vector3 fixedEye = aimedCenter - aimedForward * eyeDistance;
                poseRoot = new GameObject("Aimed optic stabilization test root");
                model.transform.SetParent(poseRoot.transform, true);
                Vector3 aimedCenterLocal =
                    poseRoot.transform.InverseTransformPoint(aimedCenter);
                float maxTravel = 0f;
                foreach (float phase in new[] { 0f, 0.25f, 0.5f, 0.75f })
                {
                    poseRoot.transform.position = Vector3.zero;
                    fireClip.SampleAnimation(model, fireClip.length * phase);
                    if (!optic.TryGetLensPose(out lensCenter, out lensForward,
                        out lensRadius))
                        throw new Exception("Firing pose lost the lens: " + path);
                    maxTravel = Mathf.Max(maxTravel,
                        Vector3.Distance(aimedCenter, lensCenter));
                    Vector3 correction = FirstPersonViewmodel.AimedOpticCorrection(
                        poseRoot.transform, aimedCenterLocal, lensCenter);
                    poseRoot.transform.position += correction;
                    if (!optic.TryGetLensPose(out lensCenter, out lensForward,
                        out lensRadius) ||
                        Vector3.Distance(lensCenter, aimedCenter) > 0.0005f)
                        throw new Exception("Firing optic did not stay centered: " +
                            path + " phase=" + phase);
                    float apparentSize = lensRadius /
                        Vector3.Dot(lensCenter - fixedEye, lensForward);
                    if (Mathf.Abs(apparentSize - aimedRadius / eyeDistance) >
                        aimedRadius / eyeDistance * 0.02f)
                        throw new Exception("Firing optic changed apparent size: " +
                            path + " phase=" + phase);
                    optic.UpdateView(world, world, scope);
                    if (Mathf.Abs(opticView.fieldOfView - expectedFov) > 0.05f)
                        throw new Exception("Optic magnification pulses while firing: " +
                            path + " phase=" + phase + " fov=" + opticView.fieldOfView);
                }
                if (maxTravel < 0.002f)
                    throw new Exception("Firing test did not move the optic: " + path);
                poseRoot.transform.position = Vector3.zero;
                aimClip.SampleAnimation(model, 0f);
                if (!optic.TryGetLensPose(out lensCenter, out lensForward,
                    out lensRadius))
                    throw new Exception("Aimed lens pose was not restored: " + path);
                optic.UpdateView(world, world, scope);
                Transform disk = model.transform.Find("Scope lens image");
                if (disk == null ||
                    Mathf.Abs(Vector3.Dot(lensCenter - disk.position,
                        lensForward) - 0.0032f) > 0.0005f ||
                    Vector3.Cross(lensCenter - disk.position,
                        lensForward).magnitude > 0.0005f)
                    throw new Exception("SG optic image is not in front of its inner bezel.");
                if (weaponId != "weapon_sg556") return;
                foreach (Transform part in model.GetComponentsInChildren<Transform>(true))
                    part.gameObject.layer = 8;
                world.cullingMask = 1 << 8;
                world.nearClipPlane = 0.01f;
                world.fieldOfView = Cs2WeaponZoomTable.SourceHorizontalFovToVertical(45f);
                RenderTexture composite = new RenderTexture(512, 512, 24,
                    RenderTextureFormat.ARGB32);
                try
                {
                    world.targetTexture = composite;
                    optic.UpdateView(world, world, scope);
                    // A camera material swap needs one frame to settle in batch mode.
                    world.Render();
                    world.Render();
                    RenderTexture.active = composite;
                    pixel.ReadPixels(new Rect(256, 256, 1, 1), 0, 0);
                    pixel.Apply();
                    Color center = pixel.GetPixel(0, 0);
                    if (center.g < 0.4f)
                        throw new Exception("SG lens center is still an open hole: " + center);
                }
                finally
                {
                    RenderTexture.active = previous;
                    world.targetTexture = null;
                    composite.Release();
                    UnityEngine.Object.DestroyImmediate(composite);
                }
            }
        }
        finally
        {
            RenderTexture.active = previous;
            if (poseRoot != null)
            {
                if (model != null) model.transform.SetParent(null, true);
                UnityEngine.Object.DestroyImmediate(poseRoot);
            }
            UnityEngine.Object.DestroyImmediate(cameraObject);
            UnityEngine.Object.DestroyImmediate(pixel);
        }
    }

    private static void VerifyRenderedEyepiece(GameObject model, Cs2SniperLens optic,
        Camera camera, Texture2D pixel, string path)
    {
        Vector3 center, forward;
        float radius;
        if (!optic.TryGetLensPose(out center, out forward, out radius))
            throw new Exception("Missing front optic pose: " + path);
        Transform[] parts = model.GetComponentsInChildren<Transform>(true);
        int[] oldLayers = new int[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            oldLayers[i] = parts[i].gameObject.layer;
            parts[i].gameObject.layer = 8;
        }
        RenderTexture target = new RenderTexture(64, 64, 24,
            RenderTextureFormat.ARGB32);
        RenderTexture previousActive = RenderTexture.active;
        RenderTexture previousTarget = camera.targetTexture;
        int previousMask = camera.cullingMask;
        Color previousBackground = camera.backgroundColor;
        Vector3 previousPosition = camera.transform.position;
        Quaternion previousRotation = camera.transform.rotation;
        float previousFov = camera.fieldOfView;
        float previousNear = camera.nearClipPlane;
        try
        {
            camera.targetTexture = target;
            camera.cullingMask = 1 << 8;
            camera.fieldOfView = 20f;
            camera.nearClipPlane = 0.005f;
            camera.transform.SetPositionAndRotation(center - forward * 0.5f,
                Quaternion.LookRotation(forward, Vector3.up));
            camera.backgroundColor = Color.magenta;
            optic.UpdateView(camera, camera, null);
            ReadCenter(camera, target, pixel);
            Color magenta = ReadCenter(camera, target, pixel);
            camera.backgroundColor = Color.green;
            optic.UpdateView(camera, camera, null);
            ReadCenter(camera, target, pixel);
            Color green = ReadCenter(camera, target, pixel);
            float response = Mathf.Abs(green.r - magenta.r) +
                Mathf.Abs(green.g - magenta.g) +
                Mathf.Abs(green.b - magenta.b);
            if (response < 0.06f || Mathf.Max(magenta.r, magenta.g,
                magenta.b, green.r, green.g, green.b) > 0.75f)
                throw new Exception("Sniper eyepiece did not render a dim forward view: " +
                    path + " magenta=" + magenta + " green=" + green);
        }
        finally
        {
            RenderTexture.active = previousActive;
            camera.targetTexture = previousTarget;
            camera.cullingMask = previousMask;
            camera.backgroundColor = previousBackground;
            camera.fieldOfView = previousFov;
            camera.nearClipPlane = previousNear;
            camera.transform.SetPositionAndRotation(previousPosition,
                previousRotation);
            for (int i = 0; i < parts.Length; i++)
                parts[i].gameObject.layer = oldLayers[i];
            target.Release();
            UnityEngine.Object.DestroyImmediate(target);
        }
    }

    private static bool CoversLensCenter(Mesh mesh, int submesh)
    {
        int[] triangles = mesh.GetTriangles(submesh);
        Vector3[] vertices = mesh.vertices;
        Vector2 low = new Vector2(float.MaxValue, float.MaxValue);
        Vector2 high = new Vector2(float.MinValue, float.MinValue);
        foreach (int index in triangles)
        {
            Vector2 point = vertices[index];
            low = Vector2.Min(low, point);
            high = Vector2.Max(high, point);
        }
        Vector2 center = (low + high) * 0.5f;
        for (int i = 0; i < triangles.Length; i += 3)
        {
            Vector2 a = vertices[triangles[i]];
            Vector2 b = vertices[triangles[i + 1]];
            Vector2 c = vertices[triangles[i + 2]];
            float area = Cross2(b - a, c - a);
            if (Mathf.Abs(area) < 0.0000000001f) continue;
            float ab = Cross2(b - a, center - a);
            float bc = Cross2(c - b, center - b);
            float ca = Cross2(a - c, center - c);
            if ((ab >= -0.0000001f && bc >= -0.0000001f &&
                 ca >= -0.0000001f) ||
                (ab <= 0.0000001f && bc <= 0.0000001f &&
                 ca <= 0.0000001f)) return true;
        }
        return false;
    }

    private static float Cross2(Vector2 a, Vector2 b)
    {
        return a.x * b.y - a.y * b.x;
    }
}
