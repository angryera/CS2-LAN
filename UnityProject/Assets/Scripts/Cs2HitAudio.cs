using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Plays the exported Player.Damage*/Player.Death* sound events for the one
/// local listener. Event names, variants and scalar playback parameters come
/// from the official soundevent manifest, never from generated audio.
/// </summary>
public sealed class Cs2HitAudio
{
    private const int MaxVoices = 32;
    private const int MaxEventDepth = 5;
    private const string ManifestResource =
        "HitFeedback/soundevents/game_sounds_player";

    [Serializable]
    private sealed class Manifest
    {
        public SoundEvent[] events;
    }

    [Serializable]
    private sealed class DistancePoint
    {
        public float distanceMeters;
        public float volume;
    }

    [Serializable]
    private sealed class SoundEvent
    {
        public string name;
        public string[] clips;
        public string[] sourcePaths;
        public string[] childEvents;
        public float volumeMin = 1f;
        public float volumeMax = 1f;
        public float pitchMin = 1f;
        public float pitchMax = 1f;
        public float delay;
        public float maxDistance;
        public bool spatial;
        public float blockDuration;
        public int instanceLimit;
        public float blockDistanceMeters;
        public string blockOtherEventPrefix;
        public float blockOtherDuration;
        public float blockOtherDistanceMeters;
        public DistancePoint[] distanceCurve;
        [NonSerialized] public AudioClip[] loaded;
        [NonSerialized] public string[] loadedPaths;
        [NonSerialized] public int lastIndex = -1;
        [NonSerialized] public float lastPlayedAt = float.NegativeInfinity;
        [NonSerialized] public AnimationCurve unityDistanceCurve;
    }

    internal sealed class Voice
    {
        public GameObject Object;
        public AudioSource Source;
        public AudioSource Booster;
        public float AvailableAt;
        public int Generation;
        public string EventName;
    }

    private struct CrossBlock
    {
        public string EventPrefix;
        public Vector3 Point;
        public float Until;
        public float Distance;
    }

    public struct Ticket
    {
        internal Voice first;
        internal Voice second;
        internal Voice third;
        internal Voice fourth;
        internal int firstGeneration;
        internal int secondGeneration;
        internal int thirdGeneration;
        internal int fourthGeneration;

        internal void Add(Voice voice)
        {
            if (first == null) { first = voice; firstGeneration = voice.Generation; }
            else if (second == null) { second = voice; secondGeneration = voice.Generation; }
            else if (third == null) { third = voice; thirdGeneration = voice.Generation; }
            else if (fourth == null) { fourth = voice; fourthGeneration = voice.Generation; }
        }
    }

    private readonly Transform owner;
    private readonly Transform listener;
    private readonly bool debugSources;
    private readonly List<Voice> voices = new List<Voice>(MaxVoices);
    private readonly Dictionary<string, SoundEvent> events =
        new Dictionary<string, SoundEvent>(StringComparer.Ordinal);
    private readonly List<CrossBlock> crossBlocks = new List<CrossBlock>(16);
    private bool manifestLoaded;
    private bool warnedMissingManifest;

    public Cs2HitAudio(Transform owner, Transform listener, bool debugSources)
    {
        this.owner = owner;
        this.listener = listener;
        this.debugSources = debugSources;
    }

    public Ticket Play(string eventName, Vector3 point)
    {
        Ticket ticket = default(Ticket);
        LoadManifest();
        PlayRecursive(eventName, point, 0, 0f, ref ticket);
        return ticket;
    }

    private void LoadManifest()
    {
        if (manifestLoaded) return;
        manifestLoaded = true;
        TextAsset asset = Resources.Load<TextAsset>(ManifestResource);
        if (asset == null)
        {
            if (!warnedMissingManifest)
            {
                warnedMissingManifest = true;
                Debug.LogWarning("CS2 hit audio: official soundevent manifest is missing: " +
                    ManifestResource);
            }
            return;
        }
        Manifest data = JsonUtility.FromJson<Manifest>(asset.text);
        if (data == null || data.events == null) return;
        for (int i = 0; i < data.events.Length; i++)
        {
            SoundEvent item = data.events[i];
            if (item != null && !string.IsNullOrEmpty(item.name))
            {
                item.lastPlayedAt = float.NegativeInfinity;
                events[item.name] = item;
            }
        }
    }

    private void PlayRecursive(string eventName, Vector3 point, int depth,
        float inheritedDelay,
        ref Ticket ticket)
    {
        if (depth >= MaxEventDepth || string.IsNullOrEmpty(eventName)) return;
        SoundEvent item;
        if (!events.TryGetValue(eventName, out item)) return;
        if (IsBlocked(item, point)) return;
        item.lastPlayedAt = Time.unscaledTime;
        if (!string.IsNullOrEmpty(item.blockOtherEventPrefix) &&
            item.blockOtherDuration > 0f)
        {
            if (crossBlocks.Count >= 16) crossBlocks.RemoveAt(0);
            crossBlocks.Add(new CrossBlock
            {
                EventPrefix = item.blockOtherEventPrefix,
                Point = point,
                Until = Time.unscaledTime + item.blockOtherDuration,
                Distance = item.blockOtherDistanceMeters
            });
        }
        string sourcePath;
        AudioClip clip = NextClip(item, out sourcePath);
        float delay = inheritedDelay + Mathf.Max(0f, item.delay);
        if (clip != null)
        {
            Voice voice = Acquire();
            if (voice != null)
            {
                AudioSource source = voice.Source;
                source.Stop();
                if (voice.Booster != null) voice.Booster.Stop();
                voice.Object.transform.position = point;
                source.clip = clip;
                source.spatialBlend = item.spatial ? 1f : 0f;
                source.maxDistance = item.maxDistance > 0f
                    ? item.maxDistance : 30f;
                AnimationCurve curve = DistanceCurve(item);
                if (item.spatial && curve != null)
                {
                    source.rolloffMode = AudioRolloffMode.Custom;
                    source.SetCustomCurve(AudioSourceCurveType.CustomRolloff, curve);
                }
                else source.rolloffMode = AudioRolloffMode.Logarithmic;
                float distanceVolume = 1f;
                if (!item.spatial && curve != null && listener != null)
                {
                    float distance = Vector3.Distance(listener.position, point);
                    distanceVolume = curve.Evaluate(Mathf.Clamp01(
                        distance / Mathf.Max(0.01f, item.maxDistance)));
                }
                float gain = Sample(item.volumeMin, item.volumeMax) *
                    distanceVolume * Cs2AudioSettings.GetVolume(
                        Cs2AudioChannel.Effects);
                source.volume = Mathf.Clamp01(gain);
                source.pitch = Sample(item.pitchMin, item.pitchMax);
                source.pitch = Mathf.Max(0.01f, source.pitch);
                if (gain > 1f)
                {
                    // Source events can request gain above 1, while Unity's
                    // AudioSource.volume is capped at 1. A synchronized second
                    // source preserves the event's relative linear gain.
                    if (voice.Booster == null)
                        voice.Booster = voice.Object.AddComponent<AudioSource>();
                    AudioSource booster = voice.Booster;
                    booster.playOnAwake = false;
                    booster.loop = false;
                    booster.dopplerLevel = 0f;
                    booster.clip = clip;
                    booster.spatialBlend = source.spatialBlend;
                    booster.minDistance = source.minDistance;
                    booster.maxDistance = source.maxDistance;
                    booster.rolloffMode = source.rolloffMode;
                    if (item.spatial && curve != null)
                        booster.SetCustomCurve(
                            AudioSourceCurveType.CustomRolloff, curve);
                    booster.pitch = source.pitch;
                    booster.volume = Mathf.Clamp01(gain - 1f);
                }
                voice.AvailableAt = Time.unscaledTime + delay +
                    clip.length / Mathf.Max(0.01f, source.pitch);
                voice.Generation++;
                voice.EventName = eventName;
                if (delay > 0f)
                {
                    source.PlayDelayed(delay);
                    if (gain > 1f) voice.Booster.PlayDelayed(delay);
                }
                else
                {
                    source.Play();
                    if (gain > 1f) voice.Booster.Play();
                }
                ticket.Add(voice);
                if (debugSources)
                    Debug.Log("CS2 hit audio: event=" + eventName +
                        " source=" + sourcePath + " spatial=" + item.spatial +
                        " delay=" + delay.ToString("F3"));
            }
        }
        if (item.childEvents == null) return;
        for (int i = 0; i < item.childEvents.Length; i++)
            PlayRecursive(item.childEvents[i], point, depth + 1, delay, ref ticket);
    }

    private bool IsBlocked(SoundEvent item, Vector3 point)
    {
        float now = Time.unscaledTime;
        for (int i = crossBlocks.Count - 1; i >= 0; i--)
        {
            CrossBlock block = crossBlocks[i];
            if (block.Until <= now)
            {
                crossBlocks.RemoveAt(i);
                continue;
            }
            if (item.name.IndexOf(block.EventPrefix,
                StringComparison.Ordinal) >= 0 &&
                (block.Distance <= 0f ||
                (block.Point - point).sqrMagnitude <=
                    block.Distance * block.Distance))
                return true;
        }
        if (item.blockDuration > 0f &&
            now - item.lastPlayedAt < item.blockDuration) return true;
        int active = 0;
        for (int i = 0; i < voices.Count; i++)
        {
            Voice voice = voices[i];
            if (voice.AvailableAt <= now || voice.EventName != item.name) continue;
            active++;
            if (item.blockDistanceMeters > 0f &&
                (voice.Object.transform.position - point).sqrMagnitude <
                item.blockDistanceMeters * item.blockDistanceMeters)
                return true;
        }
        return item.instanceLimit > 0 && active >= item.instanceLimit;
    }

    private static AnimationCurve DistanceCurve(SoundEvent item)
    {
        if (item.unityDistanceCurve != null) return item.unityDistanceCurve;
        if (item.distanceCurve == null || item.distanceCurve.Length == 0 ||
            item.maxDistance <= 0f) return null;
        Keyframe[] keys = new Keyframe[item.distanceCurve.Length + 1];
        keys[0] = new Keyframe(0f, item.distanceCurve[0].volume);
        for (int i = 0; i < item.distanceCurve.Length; i++)
            keys[i + 1] = new Keyframe(Mathf.Clamp01(
                item.distanceCurve[i].distanceMeters / item.maxDistance),
                Mathf.Clamp01(item.distanceCurve[i].volume));
        item.unityDistanceCurve = new AnimationCurve(keys);
        return item.unityDistanceCurve;
    }

    private static float Sample(float minimum, float maximum)
    {
        if (maximum < minimum) maximum = minimum;
        return minimum == maximum ? minimum : UnityEngine.Random.Range(minimum, maximum);
    }

    private static AudioClip NextClip(SoundEvent item, out string sourcePath)
    {
        sourcePath = null;
        if (item.loaded == null)
        {
            if (item.clips == null || item.clips.Length == 0)
            {
                item.loaded = new AudioClip[0];
                item.loadedPaths = new string[0];
                return null;
            }
            List<AudioClip> found = new List<AudioClip>(item.clips.Length);
            List<string> paths = new List<string>(item.clips.Length);
            for (int i = 0; i < item.clips.Length; i++)
            {
                AudioClip loaded = Resources.Load<AudioClip>(item.clips[i]);
                if (loaded == null) continue;
                found.Add(loaded);
                paths.Add(item.sourcePaths != null && i < item.sourcePaths.Length
                    ? item.sourcePaths[i] : item.clips[i]);
            }
            item.loaded = found.ToArray();
            item.loadedPaths = paths.ToArray();
        }
        if (item.loaded.Length == 0) return null;
        if (item.loaded.Length == 1)
        {
            sourcePath = item.loadedPaths[0];
            return item.loaded[0];
        }
        int index = UnityEngine.Random.Range(0, item.loaded.Length);
        if (index == item.lastIndex)
            index = (index + 1) % item.loaded.Length;
        item.lastIndex = index;
        sourcePath = item.loadedPaths[index];
        return item.loaded[index];
    }

    private Voice Acquire()
    {
        float now = Time.unscaledTime;
        for (int i = 0; i < voices.Count; i++)
            if (voices[i].AvailableAt <= now) return voices[i];
        if (voices.Count >= MaxVoices) return null;
        GameObject go = new GameObject("CS2 hit audio voice");
        go.transform.SetParent(owner, false);
        AudioSource source = go.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = false;
        source.dopplerLevel = 0f;
        source.rolloffMode = AudioRolloffMode.Logarithmic;
        source.minDistance = 0.8f;
        Voice created = new Voice { Object = go, Source = source };
        voices.Add(created);
        return created;
    }

    public void Stop(Ticket ticket)
    {
        Stop(ticket.first, ticket.firstGeneration);
        Stop(ticket.second, ticket.secondGeneration);
        Stop(ticket.third, ticket.thirdGeneration);
        Stop(ticket.fourth, ticket.fourthGeneration);
    }

    private static void Stop(Voice voice, int generation)
    {
        if (voice == null || voice.Generation != generation ||
            voice.Source == null) return;
        voice.Source.Stop();
        if (voice.Booster != null) voice.Booster.Stop();
        voice.AvailableAt = 0f;
    }

    public void Reset()
    {
        crossBlocks.Clear();
        foreach (SoundEvent item in events.Values)
            item.lastPlayedAt = float.NegativeInfinity;
        for (int i = 0; i < voices.Count; i++)
        {
            if (voices[i].Source != null) voices[i].Source.Stop();
            if (voices[i].Booster != null) voices[i].Booster.Stop();
            voices[i].AvailableAt = 0f;
            voices[i].EventName = null;
        }
    }

    public void Dispose()
    {
        for (int i = 0; i < voices.Count; i++)
            if (voices[i].Object != null)
            {
                if (Application.isPlaying)
                    UnityEngine.Object.Destroy(voices[i].Object);
                else UnityEngine.Object.DestroyImmediate(voices[i].Object);
            }
        voices.Clear();
    }
}
