using UnityEngine;

/// <summary>
/// A rifle shot anywhere in the world, by the player or (later) an NPC hunter (SPEC_survie §1.4):
///   - the wildlife hears it: <see cref="FaunaAlarm.Raise"/> within 300 m (birds take off) and
///     every herbivore within that radius runs away (<see cref="CreatureLife.Startle"/>);
///   - the listener hears it up to 600 m: dedicated roll-off, delay of the speed of sound,
///     high frequencies lost with distance, and a late, muffled echo from the hills.
/// The recorded clip must be dry (S1 in SOUND_REQUESTS): the distance is added here.
/// </summary>
public static class Gunshot
{
    const float SpeedOfSound = 343f;
    const float CloseVolume = 1f;
    const float EchoVolume = 0.28f;

    public static void Fire(Vector3 position)
    {
        FaunaAlarm.Raise(position, WeaponCatalog.RifleAlarmRadius);
        CreatureLife.Startle(position, WeaponCatalog.RifleAlarmRadius);
        PlayDistant(WeaponFx.GunshotClip(), position);
    }

    static Vector3 ListenerPosition()
    {
        AudioListener l = Object.FindFirstObjectByType<AudioListener>();
        if (l != null) return l.transform.position;
        return Camera.main != null ? Camera.main.transform.position : Vector3.zero;
    }

    static void PlayDistant(AudioClip clip, Vector3 position)
    {
        if (clip == null) return;
        float range = WeaponCatalog.RifleAudibleRadius;
        float d = Vector3.Distance(ListenerPosition(), position);
        if (d > range) return;
        float k = d / range;
        float delay = d / SpeedOfSound;

        // Direct sound: bright and loud close by, a dull far-away crack at 500 m.
        Source(clip, position, CloseVolume, delay, Mathf.Lerp(22000f, 1500f, Mathf.Sqrt(k)), range, 1f);
        // Echo: from the hills, later, quieter, darker; louder (relatively) from far away.
        float echoDelay = delay + Random.Range(0.45f, 0.9f);
        Source(clip, position, EchoVolume * Mathf.Lerp(0.6f, 1f, k), echoDelay, 900f, range, Random.Range(0.92f, 0.97f));
    }

    static void Source(AudioClip clip, Vector3 position, float volume, float delay, float cutoff, float range, float pitch)
    {
        var go = new GameObject("Gunshot");
        go.transform.position = position;
        AudioSource src = go.AddComponent<AudioSource>();
        src.clip = clip;
        src.spatialBlend = 1f;
        src.dopplerLevel = 0f;
        src.rolloffMode = AudioRolloffMode.Custom;
        src.maxDistance = range;
        // Time = distance / maxDistance. Still ~0.15 at 500 m (audible, far).
        src.SetCustomCurve(AudioSourceCurveType.CustomRolloff, new AnimationCurve(
            new Keyframe(0f, 1f), new Keyframe(0.04f, 0.85f), new Keyframe(0.25f, 0.42f),
            new Keyframe(0.6f, 0.22f), new Keyframe(0.85f, 0.12f), new Keyframe(1f, 0f)));
        src.spread = 60f;
        src.volume = volume * WeaponFx.SfxVolume;
        src.pitch = pitch;
        AudioLowPassFilter lp = go.AddComponent<AudioLowPassFilter>();
        lp.cutoffFrequency = cutoff;
        src.PlayDelayed(delay);
        Object.Destroy(go, delay + clip.length / pitch + 0.2f);
    }
}
