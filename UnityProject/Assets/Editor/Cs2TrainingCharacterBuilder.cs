using System;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Places the same SAS world character and rifle used by live bots.</summary>
internal static class Cs2TrainingCharacterBuilder
{
    private const string AgentResource = "Agents/Animated/SAS/animated";
    private const string RifleResource = "Viewmodels/m4a1/weapon/weapon";

    public static void AddPlayerCharacter(Transform target)
    {
        GameObject agentPrefab = Resources.Load<GameObject>(AgentResource);
        if (agentPrefab == null)
            throw new InvalidOperationException("Training agent model is missing: " + AgentResource);

        GameObject agent = UnityEngine.Object.Instantiate(agentPrefab, target, false);
        agent.name = "Agent model";
        agent.transform.localPosition = Vector3.zero;
        agent.transform.localRotation = Quaternion.identity;
        agent.transform.localScale = Vector3.one * 0.92f;
        PrepareVisual(agent);

        AnimationClip idle = null;
        foreach (AnimationClip clip in Resources.LoadAll<AnimationClip>(AgentResource))
        {
            if (clip == null || clip.empty) continue;
            string clipName = clip.name;
            int separator = Math.Max(clipName.LastIndexOf('/'), clipName.LastIndexOf('\\'));
            if (separator >= 0) clipName = clipName.Substring(separator + 1);
            if (string.Equals(clipName, "idle_rifle", StringComparison.OrdinalIgnoreCase))
            {
                idle = clip;
                break;
            }
        }
        if (idle == null)
            throw new InvalidOperationException("Training agent idle_rifle clip is missing");
        idle.SampleAnimation(agent, 0f);
        agent.transform.localPosition = Vector3.zero;
        agent.transform.localRotation = Quaternion.identity;

        Transform socket = FindBone(agent.transform, "wpn");
        GameObject riflePrefab = Resources.Load<GameObject>(RifleResource);
        if (socket == null || riflePrefab == null)
            throw new InvalidOperationException("Training rifle mount or model is missing");

        GameObject rifle = UnityEngine.Object.Instantiate(riflePrefab, agent.transform, false);
        rifle.name = "Held weapon";
        Transform attachment = FindBone(rifle.transform, "weapon");
        if (attachment == null)
            throw new InvalidOperationException("Training rifle attachment bone is missing");

        // Use the bot's weapon-to-hand alignment so the model follows the pose.
        Vector3 rootToMount = rifle.transform.InverseTransformPoint(attachment.position);
        Quaternion rootToMountRotation =
            Quaternion.Inverse(rifle.transform.rotation) * attachment.rotation;
        rifle.transform.SetParent(socket, false);
        rifle.transform.localRotation = Quaternion.Inverse(rootToMountRotation);
        rifle.transform.localPosition = -(rifle.transform.localRotation * rootToMount);
        rifle.transform.localScale = Vector3.one;
        PrepareVisual(rifle);
    }

    private static void PrepareVisual(GameObject visual)
    {
        // The training target creates its own bone-following hit colliders.
        foreach (Collider collider in visual.GetComponentsInChildren<Collider>(true))
            UnityEngine.Object.DestroyImmediate(collider);
        foreach (Animator animator in visual.GetComponentsInChildren<Animator>(true))
            animator.enabled = false;
        foreach (Animation animation in visual.GetComponentsInChildren<Animation>(true))
            animation.enabled = false;
        foreach (Renderer renderer in visual.GetComponentsInChildren<Renderer>(true))
        {
            renderer.gameObject.layer = 0;
            renderer.shadowCastingMode = ShadowCastingMode.On;
            renderer.receiveShadows = true;
        }
    }

    private static Transform FindBone(Transform root, string name)
    {
        if (root.name == name) return root;
        for (int i = 0; i < root.childCount; i++)
        {
            Transform bone = FindBone(root.GetChild(i), name);
            if (bone != null) return bone;
        }
        return null;
    }
}
