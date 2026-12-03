using System.Text;
using UnityEngine;

/// <summary>F9 selects the nearest world character for pose diagnostics.</summary>
public sealed class Cs2WorldAnimationDebug : MonoBehaviour
{
    private static Cs2WorldAnimationDebug instance;
    private readonly StringBuilder text = new StringBuilder(1024);
    private bool visible;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Create()
    {
        if (instance != null) return;
        GameObject root = new GameObject("CS2 World Animation Debug");
        DontDestroyOnLoad(root);
        instance = root.AddComponent<Cs2WorldAnimationDebug>();
    }

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.F9)) visible = !visible;
    }

    private void OnGUI()
    {
        if (!visible || Event.current.type != EventType.Repaint) return;
        Cs2Bot bot = NearestBot();
        if (bot == null || bot.WorldAnimation == null) return;
        Cs2WorldAnimation pose = bot.WorldAnimation;
        Vector3 velocity = bot.PresentationVelocity;
        Vector3 local = bot.transform.InverseTransformDirection(velocity);
        text.Length = 0;
        text.Append("WORLD ANIMATION  |  F9 to close\n");
        text.Append(bot.name).Append("   ").Append(bot.WeaponId).Append('\n');
        text.Append("Speed ").Append(pose.Speed.ToString("F2"))
            .Append(" m/s   Local ").Append(local.x.ToString("F2"))
            .Append(", ").Append(local.z.ToString("F2")).Append('\n');
        text.Append("Grounded ").Append(!bot.PresentationAirborne)
            .Append("   Crouch ").Append(pose.CrouchWeight.ToString("F2"))
            .Append("   Gait phase ").Append(pose.LocomotionPhase.ToString("F2"))
            .Append('\n');
        text.Append("Aim yaw/pitch ").Append(bot.PresentationAimYaw.ToString("F1"))
            .Append(" / ").Append(bot.PresentationAimPitch.ToString("F1"))
            .Append("   Body yaw ").Append(bot.transform.eulerAngles.y.ToString("F1"))
            .Append('\n');
        text.Append("Base ").Append(pose.BaseClipName ?? "none")
            .Append("   Weight 1.00\n");
        text.Append("Weapon pose ").Append(pose.WeaponPoseName ?? "none")
            .Append("   Hold weight ")
            .Append(pose.WeaponHoldWeight.ToString("F2")).Append('\n');
        float actionDuration = pose.ActionDuration(bot.ActiveWorldAction);
        text.Append("Action ").Append(bot.ActiveWorldAction)
            .Append(" #").Append(bot.ActiveActionSequence)
            .Append("   t=").Append(bot.ActiveActionElapsed.ToString("F2"))
            .Append("   normalized=")
            .Append(float.IsInfinity(actionDuration) ? "held" :
                actionDuration > 0f
                    ? Mathf.Clamp01(bot.ActiveActionElapsed /
                        actionDuration).ToString("F2") : "0.00")
            .Append("   weight=").Append(pose.ActionWeight.ToString("F2"))
            .Append('\n');
        text.Append("IK targets none; Source 2 Aim IK approximation\n");
        text.Append("Network presentation ")
            .Append(bot.NetworkPresentationTime.ToString("F3")).Append(" s\n");
        text.Append("Base source ").Append(pose.BaseSourcePath).Append('\n');
        text.Append("Weapon source ").Append(pose.WeaponPoseSourcePath).Append('\n');
        text.Append("Action source ").Append(pose.ActionSourcePath);
        GUI.Box(new Rect(12f, 12f, Mathf.Min(Screen.width - 24f, 980f), 284f),
            text.ToString());
    }

    private static Cs2Bot NearestBot()
    {
        Cs2Bot[] bots = FindObjectsOfType<Cs2Bot>();
        Camera camera = Camera.main;
        Vector3 origin = camera != null ? camera.transform.position : Vector3.zero;
        Cs2Bot nearest = null;
        float distance = float.PositiveInfinity;
        foreach (Cs2Bot bot in bots)
        {
            if (bot == null || bot.ModelTransform == null) continue;
            float candidate = (bot.transform.position - origin).sqrMagnitude;
            if (candidate >= distance) continue;
            nearest = bot;
            distance = candidate;
        }
        return nearest;
    }
}
