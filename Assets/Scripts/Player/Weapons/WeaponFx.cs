using UnityEngine;

/// <summary>Spawns the hunt's particles and plays its short sounds (see <see cref="WeaponFxLibrary"/>).</summary>
public static class WeaponFx
{
    static WeaponFxLibrary library;
    static bool loaded;
    static AudioClip proceduralGunshot;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { library = null; loaded = false; }

    public static WeaponFxLibrary Library
    {
        get
        {
            if (!loaded) { loaded = true; library = Resources.Load<WeaponFxLibrary>(WeaponFxLibrary.ResourcePath); }
            return library;
        }
    }

    public static float SfxVolume { get { return SoundEffectsManager.Instance != null ? SoundEffectsManager.Instance.masterVolume : 1f; } }

    public static void MuzzleFlash(Vector3 position, Vector3 direction)
    {
        WeaponFxLibrary lib = Library;
        if (lib != null) Spawn(lib.muzzleFlash, position, Quaternion.LookRotation(direction), null, 2f);
    }

    /// <summary>Impact on <paramref name="hit"/>: blood on an animal, dust / splinters / chips elsewhere.</summary>
    public static void Impact(Vector3 point, Vector3 normal, Collider hit, bool flesh)
    {
        WeaponFxLibrary lib = Library;
        if (lib == null) return;
        Quaternion rot = Quaternion.LookRotation(normal.sqrMagnitude > 0.0001f ? normal : Vector3.up);
        if (flesh)
        {
            Spawn(lib.fleshImpact, point, rot, lib.bloodColor, 3f);
            Play(lib.fleshHit, point, 0.8f, 25f);
            return;
        }
        Spawn(SurfacePrefab(lib, hit), point, rot, null, 3f);
    }

    static GameObject SurfacePrefab(WeaponFxLibrary lib, Collider hit)
    {
        if (hit == null || hit is TerrainCollider) return lib.dirtImpact;
        string n = hit.name.ToLowerInvariant();
        if (lib.woodImpact != null && (n.Contains("tree") || n.Contains("wood") || n.Contains("log") || n.Contains("trunk") || n.Contains("bois")))
            return lib.woodImpact;
        if (lib.stoneImpact != null && (n.Contains("rock") || n.Contains("stone") || n.Contains("boulder") || n.Contains("roche") || n.Contains("pierre")))
            return lib.stoneImpact;
        return lib.dirtImpact;
    }

    static void Spawn(GameObject prefab, Vector3 position, Quaternion rotation, Color? tint, float life)
    {
        if (prefab == null) return;
        GameObject fx = Object.Instantiate(prefab, position, rotation);
        if (tint.HasValue)
            foreach (ParticleSystem ps in fx.GetComponentsInChildren<ParticleSystem>(true))
            {
                ParticleSystem.MainModule main = ps.main;
                Color c = tint.Value;
                c.a = main.startColor.color.a;
                main.startColor = c;
            }
        Object.Destroy(fx, life);
    }

    /// <summary>Short 3D one-shot (bow, spear, butchering...), heard up to <paramref name="maxDistance"/> m.</summary>
    public static void Play(AudioClip clip, Vector3 position, float volume, float maxDistance)
    {
        if (clip == null) return;
        var go = new GameObject("WeaponSfx");
        go.transform.position = position;
        AudioSource src = go.AddComponent<AudioSource>();
        src.clip = clip;
        src.spatialBlend = 1f;
        src.rolloffMode = AudioRolloffMode.Linear;
        src.minDistance = 1f;
        src.maxDistance = maxDistance;
        src.dopplerLevel = 0f;
        src.volume = volume * SfxVolume;
        src.pitch = Random.Range(0.94f, 1.06f);
        src.Play();
        Object.Destroy(go, clip.length / src.pitch + 0.1f);
    }

    /// <summary>A recorded rifle shot (random variant), or the procedural one.</summary>
    public static AudioClip GunshotClip()
    {
        WeaponFxLibrary lib = Library;
        if (lib != null && lib.gunshots != null && lib.gunshots.Length > 0)
        {
            AudioClip c = lib.gunshots[Random.Range(0, lib.gunshots.Length)];
            if (c != null) return c;
        }
        if (proceduralGunshot == null) proceduralGunshot = BuildGunshot();
        return proceduralGunshot;
    }

    /// <summary>Placeholder until S1 is recorded: a dry crack (noise transient) over a low thump.</summary>
    static AudioClip BuildGunshot()
    {
        const int rate = 44100;
        int n = rate * 9 / 10;
        var data = new float[n];
        var rng = new System.Random(1234);
        float lp = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)rate;
            float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
            lp += (noise - lp) * 0.35f;                                   // soften the hiss a little
            float crack = noise * Mathf.Exp(-t / 0.012f);
            float body = lp * 0.6f * Mathf.Exp(-t / 0.09f);
            float thump = Mathf.Sin(2f * Mathf.PI * 70f * t) * Mathf.Exp(-t / 0.07f);
            data[i] = Mathf.Clamp((crack + body + thump * 0.8f) * 0.8f, -1f, 1f);
        }
        AudioClip clip = AudioClip.Create("Gunshot_Procedural", n, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }
}
