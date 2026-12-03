using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>Exercise shell reload cycles without loading a map or entering Play mode.</summary>
public static class ViewmodelReloadVerification
{
    private const BindingFlags InstanceFields = BindingFlags.Instance |
        BindingFlags.Public | BindingFlags.NonPublic;

    [MenuItem("Tools/CS2 Viewer/Verify Viewmodel Reloads")]
    public static void Run()
    {
        try
        {
            ViewmodelAnimationAudit.AuditBindings();
            CheckShellReload("weapon_nova", 0, 8, new[] { 0.7f, 0.7f, 0.7f,
                0.7f, 0.7f, 0.7f, 0.7f, 1f });
            CheckShellReload("weapon_sawedoff", 0, 7, new[] { 0.7f, 0.7f,
                0.7f, 0.7f, 0.7f, 0.7f, 1f });
            CheckShellReload("weapon_nova", 6, 1, new[] { 1f });
            CheckShellReload("weapon_sawedoff", 6, 1, new[] { 1f });
            CheckShellReload("weapon_xm1014", 0, 7, new[] { 1f, 0.8f });
            CheckShellReload("weapon_xm1014", 5, 1, new[] { 0.42f });
            CheckShellReload("weapon_xm1014", 0, 2, new[] { 0.61f });
            CheckReloadAudio();
            Debug.Log("CS2 Viewer: Reload verification passed for both teams' clips, " +
                "shell insertion cycles, final pump, partial XM1014 clips, and audio cues.");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
        catch (Exception error)
        {
            Debug.LogError("CS2 Viewer: Reload verification failed: " + error);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            else throw;
        }
    }

    private static void CheckShellReload(string weaponId, int magazine,
        int reserve, float[] expectedClipEnds)
    {
        Cs2WeaponCatalog.WeaponInfo info;
        Require(Cs2WeaponCatalog.TryGet(weaponId, out info), "Unknown " + weaponId);
        GameObject root = new GameObject("Reload verification " + weaponId);
        root.SetActive(false);
        try
        {
            FirstPersonViewmodel viewmodel = root.AddComponent<FirstPersonViewmodel>();
            Type instanceType = typeof(FirstPersonViewmodel).GetNestedType(
                "WeaponInstance", BindingFlags.NonPublic);
            Require(instanceType != null, "Weapon instance type missing");
            object weapon = Activator.CreateInstance(instanceType, true);
            Write(weapon, "Info", info);
            Write(weapon, "Magazine", magazine);
            Write(weapon, "Reserve", reserve);
            Write(viewmodel, "activeWeapon", weapon);
            Invoke(viewmodel, "StartReload");
            Require(Read<bool>(viewmodel, "shellReloadActive"),
                weaponId + " did not start shell reload");
            int expectedMagazine = Mathf.Min(info.MagazineSize, magazine + reserve);
            int cycle = 0;
            while (Read<bool>(viewmodel, "shellReloadActive"))
            {
                Require(cycle < expectedClipEnds.Length,
                    weaponId + " started an extra shell cycle");
                float clipEnd = Read<float>(viewmodel, "shellReloadClipEnd");
                Require(Mathf.Abs(clipEnd - expectedClipEnds[cycle]) < 0.001f,
                    weaponId + " cycle " + cycle + " ended at wrong clip frame");
                int inserts = Read<int>(viewmodel, "shellReloadInsertsPerCycle");
                float duration = Read<float>(viewmodel, "reloadDuration");
                float[] fractions = weaponId == "weapon_xm1014"
                    ? new[] { 0.36f, 0.55f, 0.74f, 0.93f } : new[] { 0.42f };
                for (int i = 0; i < inserts; i++)
                {
                    Write(viewmodel, "reloadTime", duration *
                        (1f - fractions[i] / clipEnd) - 0.001f);
                    Invoke(viewmodel, "AdvanceShellReload");
                    Require(Read<bool>(viewmodel, "shellReloadActive"),
                        weaponId + " cut off its closing animation at AddAmmo");
                }
                Write(viewmodel, "reloadTime", 0f);
                Invoke(viewmodel, "FinishReload");
                cycle++;
            }
            Require(cycle == expectedClipEnds.Length,
                weaponId + " skipped a shell cycle");
            Require(Read<int>(weapon, "Magazine") == expectedMagazine &&
                Read<int>(weapon, "Reserve") == reserve -
                    (expectedMagazine - magazine),
                weaponId + " did not transfer exactly the available shells");
        }
        finally { UnityEngine.Object.DestroyImmediate(root); }
    }

    private static void CheckReloadAudio()
    {
        GameObject root = new GameObject("Reload audio verification");
        root.SetActive(false);
        try
        {
            Cs2GameplayAudio audio = root.AddComponent<Cs2GameplayAudio>();
            Invoke(audio, "LoadReloadTimelines");
            foreach (string weaponId in new[] { "weapon_nova", "weapon_sawedoff" })
            {
                Cs2GameplayAudio.ReloadSchedule loop = audio.CreateReloadSchedule(
                    weaponId, "reload", 0.5f, 0.7f);
                Cs2GameplayAudio.ReloadSchedule last = audio.CreateReloadSchedule(
                    weaponId, "reload", 0.7f);
                Require(loop != null && last != null,
                    weaponId + " has no reload audio timeline");
                Require(!HasCue(loop, "pump") && HasCue(last, "pump"),
                    weaponId + " pump cue is not limited to the final shell");
            }
            Cs2GameplayAudio.ReloadSchedule partial = audio.CreateReloadSchedule(
                "weapon_xm1014", "reload", 1f, 0.42f);
            Require(partial != null && CueCount(partial, "insertshell") == 1 &&
                CueCount(partial, "addammo") == 1,
                "XM1014 partial reload played cues for an extra shell");
        }
        finally { UnityEngine.Object.DestroyImmediate(root); }
    }

    private static bool HasCue(Cs2GameplayAudio.ReloadSchedule schedule, string name)
    {
        return CueCount(schedule, name) > 0;
    }

    private static int CueCount(Cs2GameplayAudio.ReloadSchedule schedule, string name)
    {
        Array events = Read<Array>(schedule, "Events");
        int count = 0;
        foreach (object entry in events)
        {
            object cue = Read<object>(entry, "Cue");
            if (Read<string>(cue, "path").IndexOf(name,
                StringComparison.OrdinalIgnoreCase) >= 0) count++;
        }
        return count;
    }

    private static T Read<T>(object target, string field)
    {
        FieldInfo info = target.GetType().GetField(field, InstanceFields);
        Require(info != null, "Missing field " + field);
        return (T)info.GetValue(target);
    }

    private static void Write(object target, string field, object value)
    {
        FieldInfo info = target.GetType().GetField(field, InstanceFields);
        Require(info != null, "Missing field " + field);
        info.SetValue(target, value);
    }

    private static void Invoke(object target, string method)
    {
        MethodInfo info = target.GetType().GetMethod(method, InstanceFields);
        Require(info != null, "Missing method " + method);
        info.Invoke(target, null);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
