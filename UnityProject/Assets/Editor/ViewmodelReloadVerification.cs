using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>Exercise shell reload cycles without loading a map or entering Play mode.</summary>
public static class ViewmodelReloadVerification
{
    private struct Segment
    {
        public readonly float Start;
        public readonly float End;
        public readonly int Inserts;

        public Segment(float start, float end, int inserts = 1)
        {
            Start = start;
            End = end;
            Inserts = inserts;
        }
    }

    private const BindingFlags InstanceFields = BindingFlags.Instance |
        BindingFlags.Public | BindingFlags.NonPublic;

    [MenuItem("Tools/CS2 Viewer/Verify Viewmodel Reloads")]
    public static void Run()
    {
        try
        {
            ViewmodelAnimationAudit.AuditBindings();
            CheckShellReload("weapon_nova", 0, 8, new[] {
                new Segment(0f, .49f), new Segment(.22f, .49f),
                new Segment(.22f, .49f), new Segment(.22f, .49f),
                new Segment(.22f, .49f), new Segment(.22f, .49f),
                new Segment(.22f, .49f), new Segment(.22f, 1f) });
            CheckShellReload("weapon_sawedoff", 0, 7, new[] {
                new Segment(0f, .55f), new Segment(.24f, .55f),
                new Segment(.24f, .55f), new Segment(.24f, .55f),
                new Segment(.24f, .55f), new Segment(.24f, .55f),
                new Segment(.24f, 1f) });
            CheckShellReload("weapon_nova", 6, 1,
                new[] { new Segment(0f, 1f) });
            CheckShellReload("weapon_sawedoff", 6, 1,
                new[] { new Segment(0f, 1f) });
            CheckShellReload("weapon_xm1014", 0, 7, new[] {
                new Segment(0f, .4f), new Segment(.4f, .57f),
                new Segment(.4f, .57f), new Segment(.4f, .57f),
                new Segment(.4f, 1f, 3) });
            CheckShellReload("weapon_xm1014", 5, 1,
                new[] { new Segment(0f, .42f) });
            CheckShellReload("weapon_xm1014", 0, 2,
                new[] { new Segment(0f, .61f, 2) });
            CheckMagazineReload("weapon_famas");
            CheckMagazineReload("weapon_elite");
            CheckReloadAudio();
            Debug.Log("CS2 Viewer: Reload verification passed for both teams' clips, " +
                "source-speed reloads, continuous shell insertion, final pump, " +
                "partial XM1014 clips, and audio cues.");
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
        int reserve, Segment[] expectedSegments)
    {
        Cs2WeaponCatalog.WeaponInfo info;
        Require(Cs2WeaponCatalog.TryGet(weaponId, out info), "Unknown " + weaponId);
        GameObject root = new GameObject("Reload verification " + weaponId);
        root.SetActive(false);
        try
        {
            FirstPersonViewmodel viewmodel = root.AddComponent<FirstPersonViewmodel>();
            Cs2GameplayAudio audio = root.AddComponent<Cs2GameplayAudio>();
            Invoke(audio, "LoadReloadTimelines");
            Type instanceType = typeof(FirstPersonViewmodel).GetNestedType(
                "WeaponInstance", BindingFlags.NonPublic);
            Require(instanceType != null, "Weapon instance type missing");
            object weapon = Activator.CreateInstance(instanceType, true);
            Write(weapon, "Info", info);
            Write(weapon, "Magazine", magazine);
            Write(weapon, "Reserve", reserve);
            AnimationClip clip = AddReloadClip(weapon, info);
            Write(viewmodel, "activeWeapon", weapon);
            Invoke(viewmodel, "StartReload");
            Require(Read<bool>(viewmodel, "shellReloadActive"),
                weaponId + " did not start shell reload");
            int expectedMagazine = Mathf.Min(info.MagazineSize, magazine + reserve);
            int cycle = 0;
            while (Read<bool>(viewmodel, "shellReloadActive"))
            {
                Require(cycle < expectedSegments.Length,
                    weaponId + " started an extra shell cycle");
                Segment expected = expectedSegments[cycle];
                float clipStart = Read<float>(viewmodel, "shellReloadClipStart");
                float clipEnd = Read<float>(viewmodel, "shellReloadClipEnd");
                Require(Mathf.Abs(clipStart - expected.Start) < 0.001f &&
                    Mathf.Abs(clipEnd - expected.End) < 0.001f,
                    weaponId + " cycle " + cycle + " used wrong clip section");
                int inserts = Read<int>(viewmodel, "shellReloadInsertsPerCycle");
                Require(inserts == expected.Inserts,
                    weaponId + " cycle " + cycle + " inserted wrong shell count");
                int cueStart = Read<int>(viewmodel, "shellReloadCueStartIndex");
                float duration = Read<float>(viewmodel, "reloadDuration");
                Require(Mathf.Abs(duration - clip.length * (clipEnd - clipStart)) < 0.02f,
                    weaponId + " cycle " + cycle + " changed source clip speed");
                float[] fractions = Cs2GameplayAudio.ReloadAmmoCueTimes(weaponId, "reload");
                Require(fractions != null && fractions.Length >= cueStart + inserts,
                    weaponId + " is missing AddAmmo cues");
                Cs2GameplayAudio.ReloadSchedule schedule = audio.CreateReloadSchedule(
                    weaponId, "reload", duration, clipEnd, clipStart);
                float[] audibleAmmo = CueTimes(schedule, "addammo");
                Require(audibleAmmo.Length == inserts,
                    weaponId + " cycle " + cycle + " played wrong AddAmmo count");
                if (weaponId != "weapon_xm1014")
                    Require(HasCue(schedule, "pump") == (cycle == expectedSegments.Length - 1),
                        weaponId + " pump played before the final shell");
                for (int i = 0; i < inserts; i++)
                {
                    float cuePhase = (fractions[cueStart + i] - clipStart) /
                        (clipEnd - clipStart);
                    Require(Mathf.Abs(audibleAmmo[i] - cuePhase) < 0.001f,
                        weaponId + " ammo and sound cue phases differ");
                    int before = Read<int>(weapon, "Magazine");
                    Write(viewmodel, "reloadTime", duration *
                        (1f - cuePhase) + 0.001f);
                    Invoke(viewmodel, "AdvanceShellReload");
                    Require(Read<int>(weapon, "Magazine") == before,
                        weaponId + " credited a shell before its AddAmmo cue");
                    Write(viewmodel, "reloadTime", duration *
                        (1f - cuePhase) - 0.001f);
                    Invoke(viewmodel, "AdvanceShellReload");
                    Require(Read<int>(weapon, "Magazine") == before + 1,
                        weaponId + " missed an AddAmmo cue");
                    Require(Read<bool>(viewmodel, "shellReloadActive"),
                        weaponId + " cut off its closing animation at AddAmmo");
                }
                Write(viewmodel, "reloadTime", 0f);
                Invoke(viewmodel, "FinishReload");
                cycle++;
            }
            Require(cycle == expectedSegments.Length,
                weaponId + " skipped a shell cycle");
            Require(Read<int>(weapon, "Magazine") == expectedMagazine &&
                Read<int>(weapon, "Reserve") == reserve -
                    (expectedMagazine - magazine),
                weaponId + " did not transfer exactly the available shells");
        }
        finally { UnityEngine.Object.DestroyImmediate(root); }
    }

    private static AnimationClip AddReloadClip(object weapon,
        Cs2WeaponCatalog.WeaponInfo info)
    {
        string path = "Viewmodels/" + info.ResourceKey + "/animated/animated";
        AnimationClip clip = Array.Find(Resources.LoadAll<AnimationClip>(path),
            candidate => candidate.name == "reload");
        Require(clip != null, "Missing source reload clip for " + info.Id);
        string ctPath = "Viewmodels/ct/" + info.ResourceKey + "/animated/animated";
        AnimationClip ctClip = Array.Find(Resources.LoadAll<AnimationClip>(ctPath),
            candidate => candidate.name == "reload");
        Require(ctClip != null && Mathf.Abs(ctClip.length - clip.length) < 0.02f,
            info.Id + " teams have different reload durations");
        Read<System.Collections.Generic.Dictionary<string, AnimationClip>>(
            weapon, "ActionClips").Add("reload", clip);
        float sourceDuration = Cs2GameplayAudio.ReloadSourceDuration(
            info.Id, "reload", 0f);
        Require(Mathf.Abs(clip.length - sourceDuration) < 0.02f,
            info.Id + " clip and sound manifest disagree on duration");
        return clip;
    }

    private static void CheckMagazineReload(string weaponId)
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
            object weapon = Activator.CreateInstance(instanceType, true);
            Write(weapon, "Info", info);
            Write(weapon, "Magazine", 1);
            Write(weapon, "Reserve", info.MagazineSize);
            AnimationClip clip = AddReloadClip(weapon, info);
            Write(viewmodel, "activeWeapon", weapon);
            Invoke(viewmodel, "StartReload");
            Require(Mathf.Abs(Read<float>(viewmodel, "reloadDuration") -
                clip.length) < 0.02f, weaponId + " reload sped up its source clip");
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
                float sourceDuration = Cs2GameplayAudio.ReloadSourceDuration(
                    weaponId, "reload", 0f);
                float start = weaponId == "weapon_nova" ? .22f : .24f;
                float end = weaponId == "weapon_nova" ? .49f : .55f;
                Cs2GameplayAudio.ReloadSchedule loop = audio.CreateReloadSchedule(
                    weaponId, "reload", sourceDuration * (end - start), end, start);
                Cs2GameplayAudio.ReloadSchedule last = audio.CreateReloadSchedule(
                    weaponId, "reload", sourceDuration * (1f - start), 1f, start);
                Require(loop != null && last != null,
                    weaponId + " has no reload audio timeline");
                Require(!HasCue(loop, "pump") && HasCue(last, "pump"),
                    weaponId + " pump cue is not limited to the final shell");
                float ammoCue = Cs2GameplayAudio.ReloadAmmoCueTimes(
                    weaponId, "reload")[0];
                Require(Mathf.Abs(CueTime(loop, "addammo") -
                    (ammoCue - start) / (end - start)) < 0.001f,
                    weaponId + " audio and animation shell timing differ");
            }
            float xmDuration = Cs2GameplayAudio.ReloadSourceDuration(
                "weapon_xm1014", "reload", 0f);
            Cs2GameplayAudio.ReloadSchedule xmLoop = audio.CreateReloadSchedule(
                "weapon_xm1014", "reload", xmDuration * .17f, .57f, .4f);
            Require(xmLoop != null && CueCount(xmLoop, "insertshell") == 1 &&
                CueCount(xmLoop, "addammo") == 1,
                "XM1014 repeated section must load one shell continuously");
            Cs2GameplayAudio.ReloadSchedule partial = audio.CreateReloadSchedule(
                "weapon_xm1014", "reload", xmDuration * 0.42f, 0.42f);
            Require(partial != null && CueCount(partial, "insertshell") == 1 &&
                CueCount(partial, "addammo") == 1,
                "XM1014 partial reload played cues for an extra shell");
            float xmAmmoCue = Cs2GameplayAudio.ReloadAmmoCueTimes(
                "weapon_xm1014", "reload")[0];
            Require(Mathf.Abs(CueTime(partial, "addammo") - xmAmmoCue / 0.42f) < 0.001f,
                "XM1014 partial reload audio and shell timing differ");
        }
        finally { UnityEngine.Object.DestroyImmediate(root); }
    }

    private static bool HasCue(Cs2GameplayAudio.ReloadSchedule schedule, string name)
    {
        return CueCount(schedule, name) > 0;
    }

    private static float CueTime(Cs2GameplayAudio.ReloadSchedule schedule, string name)
    {
        float[] times = CueTimes(schedule, name);
        if (times.Length > 0) return times[0];
        throw new Exception("Missing scheduled cue " + name);
    }

    private static float[] CueTimes(Cs2GameplayAudio.ReloadSchedule schedule, string name)
    {
        Array events = Read<Array>(schedule, "Events");
        var times = new List<float>();
        foreach (object entry in events)
        {
            object cue = Read<object>(entry, "Cue");
            if (Read<string>(cue, "path").IndexOf(name,
                StringComparison.OrdinalIgnoreCase) >= 0)
                times.Add(Read<float>(entry, "Time"));
        }
        return times.ToArray();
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
