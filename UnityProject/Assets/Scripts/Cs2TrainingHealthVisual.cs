using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Fills the visible agent mesh in red as training health is lost.</summary>
[DisallowMultipleComponent]
public sealed class Cs2TrainingHealthVisual : MonoBehaviour
{
    private const float FillSpeed = 2.5f;
    private readonly List<SkinnedMeshRenderer> originals =
        new List<SkinnedMeshRenderer>();
    private readonly List<SkinnedMeshRenderer> overlays =
        new List<SkinnedMeshRenderer>();
    private MaterialPropertyBlock properties;
    private Cs2Damageable body;
    private Material material;
    private float bottomY;
    private float topY;
    private float displayedDamage;
    private float pulse;

    public float DisplayedDamageFraction => displayedDamage;
    public int OverlayCount => overlays.Count;

    public void Initialize(Cs2Damageable target)
    {
        if (body != null || target == null) return;
        body = target;
        properties = new MaterialPropertyBlock();
        Transform model = transform.Find("Agent model");
        Shader shader = Resources.Load<Shader>("Shaders/CS2TrainingHealthFill");
        if (model == null || shader == null)
        {
            Debug.LogWarning("Training health fill needs the agent model and shader", this);
            return;
        }

        material = new Material(shader) { name = "Training health fill" };
        bottomY = float.PositiveInfinity;
        topY = float.NegativeInfinity;
        SkinnedMeshRenderer[] skins = model.GetComponentsInChildren<SkinnedMeshRenderer>();
        foreach (SkinnedMeshRenderer source in skins)
        {
            if (source.sharedMesh == null) continue;
            bottomY = Mathf.Min(bottomY, source.bounds.min.y);
            topY = Mathf.Max(topY, source.bounds.max.y);
            GameObject layer = new GameObject("Training health fill mesh");
            layer.layer = source.gameObject.layer;
            layer.transform.SetParent(source.transform, false);
            SkinnedMeshRenderer fill = layer.AddComponent<SkinnedMeshRenderer>();
            fill.sharedMesh = source.sharedMesh;
            fill.bones = source.bones;
            fill.rootBone = source.rootBone;
            fill.localBounds = source.localBounds;
            fill.updateWhenOffscreen = source.updateWhenOffscreen;
            fill.shadowCastingMode = ShadowCastingMode.Off;
            fill.receiveShadows = false;
            Material[] fillMaterials = new Material[Mathf.Max(1, source.sharedMaterials.Length)];
            for (int i = 0; i < fillMaterials.Length; i++) fillMaterials[i] = material;
            fill.sharedMaterials = fillMaterials;
            fill.enabled = false;
            originals.Add(source);
            overlays.Add(fill);
        }
        if (overlays.Count == 0)
            Debug.LogWarning("Training agent has no skinned mesh for health fill", this);
        body.Damaged += OnDamaged;
        bottomY = float.IsInfinity(bottomY) ? transform.position.y : bottomY;
        topY = float.IsInfinity(topY) ? bottomY + 1.8f : topY;
        topY = Mathf.Max(topY, bottomY + 0.1f);
        Apply();
    }

    private void OnDamaged(Cs2Damageable target, Cs2DamageResult result)
    {
        if (!result.Applied || result.HealthDamage <= 0) return;
        pulse = 1f;
    }

    private void LateUpdate()
    {
        if (body == null) return;
        float wanted = 1f - body.Health / (float)Cs2Damageable.MaxHealth;
        displayedDamage = wanted <= 0f ? 0f : Mathf.MoveTowards(
            displayedDamage, wanted, FillSpeed * Time.deltaTime);
        pulse = Mathf.MoveTowards(pulse, 0f, Time.deltaTime * 3f);
        Apply();
    }

    private void Apply()
    {
        properties.SetFloat("_DamageFraction", displayedDamage);
        properties.SetFloat("_BottomY", bottomY);
        properties.SetFloat("_TopY", topY);
        properties.SetFloat("_Pulse", pulse);
        for (int i = 0; i < overlays.Count; i++)
        {
            if (overlays[i] == null) continue;
            overlays[i].enabled = displayedDamage > 0.001f &&
                originals[i] != null && originals[i].enabled;
            overlays[i].SetPropertyBlock(properties);
        }
    }

    private void OnDestroy()
    {
        if (body != null) body.Damaged -= OnDamaged;
        if (material != null) Destroy(material);
    }
}
