using System;
using UnityEngine;

/// <summary>Saved volume controls shared by the game's independent audio pools.</summary>
public enum Cs2AudioChannel
{
    Weapon,
    Footstep,
    Effects,
    Round
}

public static class Cs2AudioSettings
{
    private const string MasterKey = "Cs2Viewer.Audio.Master";
    private const string WeaponKey = "Cs2Viewer.Audio.Weapon";
    private const string FootstepKey = "Cs2Viewer.Audio.Footstep";
    private const string EffectsKey = "Cs2Viewer.Audio.Effects";
    private const string RoundKey = "Cs2Viewer.Audio.Round";

    private static bool loaded;
    private static float masterVolume = 1f;
    private static float weaponVolume = 1f;
    private static float footstepVolume = 1f;
    private static float effectsVolume = 1f;
    private static float roundVolume = 1f;

    /// <summary>Fired after a channel changes so playing voices can update immediately.</summary>
    public static event Action VolumesChanged;

    public static float MasterVolume { get { EnsureLoaded(); return masterVolume; } }
    public static float WeaponVolume { get { EnsureLoaded(); return weaponVolume; } }
    public static float FootstepVolume { get { EnsureLoaded(); return footstepVolume; } }
    public static float EffectsVolume { get { EnsureLoaded(); return effectsVolume; } }
    public static float RoundVolume { get { EnsureLoaded(); return roundVolume; } }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetRuntimeState()
    {
        // Also handles Editor play sessions with domain reload disabled.
        loaded = false;
        VolumesChanged = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void LoadBeforeScene()
    {
        EnsureLoaded();
        AudioListener.volume = masterVolume;
    }

    public static float GetVolume(Cs2AudioChannel channel)
    {
        EnsureLoaded();
        switch (channel)
        {
            case Cs2AudioChannel.Weapon: return weaponVolume;
            case Cs2AudioChannel.Footstep: return footstepVolume;
            case Cs2AudioChannel.Round: return roundVolume;
            default: return effectsVolume;
        }
    }

    public static void SetMasterVolume(float value)
    {
        EnsureLoaded();
        SetVolume(MasterKey, value, ref masterVolume);
        if (Application.isPlaying) AudioListener.volume = masterVolume;
    }

    public static void SetWeaponVolume(float value)
    {
        EnsureLoaded();
        SetVolume(WeaponKey, value, ref weaponVolume);
    }

    public static void SetFootstepVolume(float value)
    {
        EnsureLoaded();
        SetVolume(FootstepKey, value, ref footstepVolume);
    }

    public static void SetEffectsVolume(float value)
    {
        EnsureLoaded();
        SetVolume(EffectsKey, value, ref effectsVolume);
    }

    public static void SetRoundVolume(float value)
    {
        EnsureLoaded();
        SetVolume(RoundKey, value, ref roundVolume);
    }

    public static void ResetToDefaults()
    {
        SetMasterVolume(1f);
        SetWeaponVolume(1f);
        SetFootstepVolume(1f);
        SetEffectsVolume(1f);
        SetRoundVolume(1f);
    }

    /// <summary>Flush pending slider changes when the settings panel closes.</summary>
    public static void Save()
    {
        PlayerPrefs.Save();
    }

    private static void EnsureLoaded()
    {
        if (loaded) return;
        loaded = true;
        masterVolume = ReadVolume(MasterKey);
        weaponVolume = ReadVolume(WeaponKey);
        footstepVolume = ReadVolume(FootstepKey);
        effectsVolume = ReadVolume(EffectsKey);
        roundVolume = ReadVolume(RoundKey);
        if (Application.isPlaying) AudioListener.volume = masterVolume;
    }

    private static float ReadVolume(string key)
    {
        float value = PlayerPrefs.GetFloat(key, 1f);
        return float.IsNaN(value) || float.IsInfinity(value)
            ? 1f : Mathf.Clamp01(value);
    }

    private static void SetVolume(string key, float value, ref float field)
    {
        if (float.IsNaN(value) || float.IsInfinity(value)) return;
        value = Mathf.Clamp01(value);
        if (Mathf.Approximately(field, value)) return;
        field = value;
        PlayerPrefs.SetFloat(key, value);
        VolumesChanged?.Invoke();
    }
}
