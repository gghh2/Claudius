using UnityEngine;

/// <summary>
/// Weather sound (SPEC_meteo §3.2): rain and wind loops blended by the numbers of the weather at the
/// listener (mm/h, m/s with gusts), like a blend container (DyingStar sound study 06: overlapping
/// ranges with fades): light rain 0.2-4 mm/h, heavy rain 3-15 mm/h, moderate wind 2-9 m/s, strong wind
/// 7-18 m/s, storm gusts on the gust envelope. Under a roof: low-pass and the rain on the roof.
/// Thunder: <see cref="PlayThunder"/> (delay and muffling by distance). Volume = profile x SFX option x
/// AmbientVolume pref, ducked when paused or underwater (same rules as the soundscape).
/// </summary>
public class WeatherAudio : MonoBehaviour
{
    const float SpeedOfSound = 343f;
    const int ThunderVoices = 3;

    public static WeatherAudio Instance { get; private set; }

    WeatherAudioProfile profile;
    AudioSource rainLight, rainHeavy, rainRoof, windModerate, windStrong, stormGusts;
    AudioLowPassFilter[] filters;
    AudioSource[] thunder;
    AudioLowPassFilter[] thunderFilters;
    int nextThunder;
    float userVolume = 1f, nextPrefs, duck = 1f, roofBlend;
    bool roofed;
    float nextRoofProbe;

    void Awake() { Instance = this; }
    void OnDestroy() { if (Instance == this) Instance = null; }

    void Start()
    {
        profile = WeatherAudioProfile.Load();
        rainLight = Loop("RainLight", profile.rainLight);
        rainHeavy = Loop("RainHeavy", profile.rainHeavy);
        rainRoof = Loop("RainRoof", profile.rainOnRoof);
        windModerate = Loop("WindModerate", profile.windModerate);
        windStrong = Loop("WindStrong", profile.windStrong);
        stormGusts = Loop("StormGusts", profile.stormGusts);
        filters = GetComponentsInChildren<AudioLowPassFilter>();

        thunder = new AudioSource[ThunderVoices];
        thunderFilters = new AudioLowPassFilter[ThunderVoices];
        for (int i = 0; i < ThunderVoices; i++)
        {
            var go = new GameObject("Thunder_" + i);
            go.transform.SetParent(transform, false);
            thunder[i] = go.AddComponent<AudioSource>();
            thunder[i].playOnAwake = false;
            thunder[i].spatialBlend = 0f;
            thunder[i].priority = 90;
            thunderFilters[i] = go.AddComponent<AudioLowPassFilter>();
        }
    }

    AudioSource Loop(string name, AudioClip clip)
    {
        if (clip == null) return null;
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        AudioSource s = go.AddComponent<AudioSource>();
        s.clip = clip;
        s.loop = true;
        s.playOnAwake = false;
        s.spatialBlend = 0f;
        s.volume = 0f;
        s.priority = 120;
        s.time = Random.Range(0f, clip.length * 0.9f); // two loops never start in phase
        go.AddComponent<AudioLowPassFilter>().cutoffFrequency = 22000f;
        return s;
    }

    static float Ramp(float x, float from, float to) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, x));

    void Update()
    {
        if (profile == null) return;
        float dt = Time.unscaledDeltaTime;
        if (Time.unscaledTime >= nextPrefs)
        {
            nextPrefs = Time.unscaledTime + 1f;
            float sfx = SoundEffectsManager.Instance != null ? SoundEffectsManager.Instance.masterVolume : PlayerPrefs.GetFloat("SFXVolume", 1f);
            userVolume = Mathf.Clamp01(sfx) * Mathf.Clamp01(PlayerPrefs.GetFloat("AmbientVolume", 1f));
        }

        WeatherState s = WeatherSystem.Now;
        WeatherLocal l = WeatherVisuals.Here;
        AmbienceDirector amb = AmbienceDirector.Instance;
        bool underwater = amb != null && amb.IsReady && amb.ListenerPosition.y < amb.Sampler.WaterLevel;
        float targetDuck = GamePause.IsPaused ? 0.4f : 1f;
        if (underwater) targetDuck = Mathf.Min(targetDuck, 0.15f);
        duck = Mathf.MoveTowards(duck, targetDuck, dt / 1.5f);

        if (Time.unscaledTime >= nextRoofProbe)
        {
            nextRoofProbe = Time.unscaledTime + 0.5f;
            roofed = amb != null && amb.IsReady && WeatherSystem.IsRoofed(amb.ListenerPosition - Vector3.up * 1.6f, amb.Player);
        }
        roofBlend = Mathf.MoveTowards(roofBlend, roofed ? 1f : 0f, dt * 2f);

        float master = profile.masterVolume * userVolume * duck * (WeatherSystem.HasWeather ? 1f : 0f);
        float rain = s.precip * (1f - 0.35f * WeatherVisuals.HereForest);
        float rainLightW = Ramp(rain, 0.2f, 3f) * (rainHeavy != null ? 1f - 0.6f * Ramp(rain, 6f, 14f) : 1f);
        float rainHeavyW = Ramp(rain, 3f, 14f);
        if (rainHeavy == null) rainLightW = Mathf.Max(rainLightW, rainHeavyW); // one rain loop carries it all
        float outside = 1f - 0.55f * roofBlend;
        Set(rainLight, master * profile.rainVolume * rainLightW * outside);
        Set(rainHeavy, master * profile.rainVolume * rainHeavyW * outside);
        Set(rainRoof, master * profile.rainVolume * Ramp(rain, 0.2f, 6f) * roofBlend);

        float wind = l.gust;
        float shelter = 1f - 0.5f * roofBlend;
        Set(windModerate, master * profile.windVolume * Ramp(wind, 2f, 7f) * (1f - 0.5f * Ramp(wind, 12f, 18f)) * shelter);
        Set(windStrong, master * profile.windVolume * Ramp(wind, 7f, 16f) * shelter);
        Set(stormGusts, master * profile.windVolume * s.storm * (0.35f + 0.65f * s.gustEnvelope) * shelter);
        float pitch = 0.92f + 0.16f * s.gustEnvelope;
        if (windModerate != null) windModerate.pitch = pitch;
        if (windStrong != null) windStrong.pitch = pitch;

        float cutoff = Mathf.Lerp(22000f, profile.roofCutoff, roofBlend);
        if (underwater) cutoff = 600f;
        foreach (AudioLowPassFilter f in filters) if (f != null) f.cutoffFrequency = cutoff;
    }

    static void Set(AudioSource s, float volume)
    {
        if (s == null) return;
        s.volume = volume;
        if (volume > 0.0005f) { if (!s.isPlaying) s.Play(); }
        else if (s.isPlaying) s.Pause();
    }

    /// <summary>Thunder of a strike <paramref name="distance"/> metres away: delayed d / 343 s, duller and quieter far away.</summary>
    public void PlayThunder(float distance)
    {
        if (profile == null || thunder == null) return;
        AudioClip[] near = profile.thunderNear, far = profile.thunderFar;
        AudioClip[] pool = distance < 1200f && near != null && near.Length > 0 ? near : far;
        if (pool == null || pool.Length == 0) return;
        AudioClip clip = pool[Random.Range(0, pool.Length)];
        if (clip == null) return;
        int i = nextThunder++ % thunder.Length;
        AudioSource s = thunder[i];
        float u = Mathf.InverseLerp(300f, 9000f, distance);
        s.clip = clip;
        s.pitch = Mathf.Lerp(1.05f, 0.8f, u) * Random.Range(0.95f, 1.05f);
        s.volume = profile.thunderVolume * profile.masterVolume * userVolume * duck * Mathf.Lerp(1f, 0.25f, u);
        thunderFilters[i].cutoffFrequency = Mathf.Lerp(roofed ? 3000f : 9000f, 700f, u);
        s.PlayDelayed(distance / SpeedOfSound);
    }
}
