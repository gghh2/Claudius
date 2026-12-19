using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Plays the biome x time-of-day beds (2D loops, crossfaded by weight) and sparse
/// 3D one-shots around the listener (linear rolloff, so they really fade to 0).
/// Missing clips are silently skipped. Volume = profile master x SFX option x
/// AmbientVolume pref x ducking (pause, underwater).
/// </summary>
[RequireComponent(typeof(AmbienceDirector))]
public class AmbienceSoundscape : MonoBehaviour
{
    const float SilentVolume = 0.0005f;
    const float MinOneShotWeight = 0.05f;
    const float VolumePrefsRefresh = 1f;
    const float DuckFadeSeconds = 1.5f;

    AmbienceDirector director;
    AmbienceProfile profile;

    readonly Dictionary<AmbienceLayer, AudioSource> loopSources = new Dictionary<AmbienceLayer, AudioSource>();
    readonly Dictionary<AmbienceLayer, float> nextOneShot = new Dictionary<AmbienceLayer, float>();
    AudioSource[] voices;
    int nextVoice;

    float userVolume = 1f;
    float nextPrefsRead;
    float duck = 1f;

    void Start()
    {
        director = GetComponent<AmbienceDirector>();
        profile = director.Profile;
        CreateVoices();
    }

    void CreateVoices()
    {
        voices = new AudioSource[Mathf.Max(1, profile.oneShotVoices)];
        for (int i = 0; i < voices.Length; i++)
        {
            var go = new GameObject("AmbienceVoice_" + i);
            go.transform.SetParent(transform, false);
            AudioSource s = go.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.spatialBlend = 1f;
            s.rolloffMode = AudioRolloffMode.Linear;
            s.minDistance = profile.oneShotRolloffMin;
            s.maxDistance = profile.oneShotRolloffMax;
            s.dopplerLevel = 0f;
            s.spread = 40f;
            s.priority = 180;
            voices[i] = s;
        }
    }

    AudioSource GetLoopSource(AmbienceLayer layer)
    {
        if (loopSources.TryGetValue(layer, out AudioSource s)) return s;
        s = gameObject.AddComponent<AudioSource>();
        s.playOnAwake = false;
        s.loop = true;
        s.spatialBlend = 0f;
        s.priority = 150;
        s.volume = 0f;
        s.clip = layer.loop;
        loopSources[layer] = s;
        return s;
    }

    void Update()
    {
        if (profile == null || voices == null || !director.IsReady) return;
        float dt = Time.unscaledDeltaTime;

        if (Time.unscaledTime >= nextPrefsRead)
        {
            nextPrefsRead = Time.unscaledTime + VolumePrefsRefresh;
            userVolume = ReadUserVolume();
        }
        duck = Mathf.MoveTowards(duck, TargetDuck(), dt / DuckFadeSeconds);
        float master = profile.masterVolume * userVolume * duck;

        BiomeWeights biomes = director.Biomes;
        foreach (AmbienceLayer layer in profile.layers)
        {
            if (layer == null) continue;
            float weight = biomes[layer.biome] * director.SlotWeight(layer.slot);
            UpdateLoop(layer, weight * layer.loopVolume * master, dt);
            UpdateOneShots(layer, weight, master);
        }
    }

    void UpdateLoop(AmbienceLayer layer, float target, float dt)
    {
        if (layer.loop == null)
        {
            if (loopSources.TryGetValue(layer, out AudioSource stale)) stale.Stop();
            return;
        }
        if (target <= SilentVolume && !loopSources.ContainsKey(layer)) return;

        AudioSource s = GetLoopSource(layer);
        if (s.clip != layer.loop) { s.Stop(); s.clip = layer.loop; }

        // Fade speed: a full 0 -> 1 swing takes biomeFadeSeconds.
        s.volume = Mathf.MoveTowards(s.volume, target, dt / profile.biomeFadeSeconds);

        if (s.volume > SilentVolume && !s.isPlaying)
        {
            // Random start so two beds of the same family never phase.
            s.time = Random.Range(0f, Mathf.Max(0f, layer.loop.length - 0.1f));
            s.Play();
            AmbienceDirector.Log($"loop on: {layer.loop.name}");
        }
        else if (s.volume <= SilentVolume && target <= SilentVolume && s.isPlaying)
        {
            s.Stop();
            AmbienceDirector.Log($"loop off: {layer.loop.name}");
        }
    }

    void UpdateOneShots(AmbienceLayer layer, float weight, float master)
    {
        if (weight < MinOneShotWeight || master <= SilentVolume || !layer.HasOneShots) return;

        float now = Time.time; // scaled: one-shots pause with the game
        if (!nextOneShot.TryGetValue(layer, out float due))
        {
            nextOneShot[layer] = now + RandomInterval(layer) * Random.value;
            return;
        }
        if (now < due) return;
        nextOneShot[layer] = now + RandomInterval(layer);

        if (Random.value > weight) return;
        AudioClip clip = PickClip(layer.oneShots);
        if (clip == null) return;

        AudioSource voice = voices[nextVoice];
        nextVoice = (nextVoice + 1) % voices.Length;
        voice.transform.position = OneShotPosition(layer.biome);
        voice.pitch = Random.Range(0.94f, 1.06f);
        voice.PlayOneShot(clip, layer.oneShotVolume * master * Random.Range(0.75f, 1f));
        AmbienceDirector.Log($"one-shot {clip.name} ({layer.biome}/{layer.slot}) at {voice.transform.position}");
    }

    static float RandomInterval(AmbienceLayer layer) =>
        Mathf.Max(0.5f, Random.Range(layer.oneShotInterval.x, Mathf.Max(layer.oneShotInterval.x, layer.oneShotInterval.y)));

    static AudioClip PickClip(AudioClip[] clips)
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            AudioClip c = clips[Random.Range(0, clips.Length)];
            if (c != null) return c;
        }
        foreach (AudioClip c in clips) if (c != null) return c;
        return null;
    }

    Vector3 OneShotPosition(AmbienceBiome biome)
    {
        Vector3 listener = director.ListenerPosition;
        AmbienceBiomeSampler sampler = director.Sampler;

        if (biome == AmbienceBiome.Village && director.Biomes.hasVillage)
        {
            // From the village, but never beyond audible range: pull it towards the listener.
            Vector2 jitter = Random.insideUnitCircle * 25f;
            Vector3 source = director.Biomes.nearestVillage + new Vector3(jitter.x, 0f, jitter.y);
            Vector3 toSource = source - listener;
            toSource.y = 0f;
            float maxDist = profile.oneShotMaxDistance;
            if (toSource.magnitude > maxDist) source = listener + toSource.normalized * maxDist;
            return Grounded(source, 1.5f, 4f, sampler);
        }

        Vector2 dir = Random.insideUnitCircle.normalized;
        float dist = Random.Range(profile.oneShotMinDistance, profile.oneShotMaxDistance);
        Vector3 p = listener + new Vector3(dir.x, 0f, dir.y) * dist;

        if (biome == AmbienceBiome.Water)
        {
            // Prefer a point over or near water (frogs, splashes); keep the random one otherwise.
            for (int i = 0; i < 6; i++)
            {
                Vector2 d = Random.insideUnitCircle.normalized;
                Vector3 q = listener + new Vector3(d.x, 0f, d.y) * Random.Range(profile.oneShotMinDistance, profile.oneShotMaxDistance);
                if (sampler.IsSubmerged(q)) { p = q; break; }
            }
            float ground = sampler.GroundHeight(p);
            p.y = float.IsNaN(ground) ? listener.y : Mathf.Max(ground, sampler.WaterLevel) + 0.5f;
            return p;
        }
        if (biome == AmbienceBiome.Mountain) return Grounded(p, 6f, 20f, sampler);
        return Grounded(p, 1f, 10f, sampler); // birds, insects: in the vegetation
    }

    static Vector3 Grounded(Vector3 p, float minHeight, float maxHeight, AmbienceBiomeSampler sampler)
    {
        float ground = sampler.GroundHeight(p);
        if (!float.IsNaN(ground)) p.y = Mathf.Max(ground, sampler.WaterLevel) + Random.Range(minHeight, maxHeight);
        return p;
    }

    float TargetDuck()
    {
        float d = 1f;
        if (GamePause.IsPaused) d = Mathf.Min(d, profile.pausedDuck);
        if (director.ListenerPosition.y < director.Sampler.WaterLevel) d = Mathf.Min(d, profile.underwaterDuck);
        d = Mathf.Min(d, WeatherLayer.AmbienceDuck); // birds and insects hush in the rain (SPEC_meteo §3.2)
        return d;
    }

    /// <summary>SFX option (SoundEffectsManager / PauseMenu "SFXVolume") x legacy "AmbientVolume" pref.</summary>
    static float ReadUserVolume()
    {
        float sfx = SoundEffectsManager.Instance != null
            ? SoundEffectsManager.Instance.masterVolume
            : PlayerPrefs.GetFloat("SFXVolume", 1f);
        return Mathf.Clamp01(sfx) * Mathf.Clamp01(PlayerPrefs.GetFloat("AmbientVolume", 1f));
    }
}
