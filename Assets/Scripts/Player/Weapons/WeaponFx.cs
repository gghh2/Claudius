using UnityEngine;

/// <summary>Spawns the hunt's particles and plays its short sounds (see <see cref="WeaponFxLibrary"/>).</summary>
public static class WeaponFx
{
    static WeaponFxLibrary library;
    static bool loaded;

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

    /// <summary>Inactive parent the effects are built under, so their demo parts never show nor collide.</summary>
    static Transform staging;

    /// <summary>
    /// The impact prefabs of the Particle Pack (FleshImpacts, SandImpacts, WoodImpacts, StoneImpacts) are its demo
    /// targets: the root is a 1.5 m sphere (FleshSurface material, sphere collider) with the effect as a child
    /// (BUG-20261215-221839: a flesh-coloured ball at each hit). Only the particles are kept: the effect is
    /// instantiated under an inactive parent, every mesh renderer, mesh filter and collider is removed, then it
    /// is let go.
    /// </summary>
    static GameObject Instantiate(GameObject prefab, Vector3 position, Quaternion rotation)
    {
        if (staging == null)
        {
            var holder = new GameObject("WeaponFx_Staging");
            holder.SetActive(false);
            holder.hideFlags = HideFlags.HideInHierarchy;
            Object.DontDestroyOnLoad(holder);
            staging = holder.transform;
        }
        GameObject fx = Object.Instantiate(prefab, position, rotation, staging);
        foreach (Collider c in fx.GetComponentsInChildren<Collider>(true)) { c.enabled = false; Object.Destroy(c); }
        foreach (MeshRenderer r in fx.GetComponentsInChildren<MeshRenderer>(true)) { r.enabled = false; Object.Destroy(r); }
        foreach (MeshFilter f in fx.GetComponentsInChildren<MeshFilter>(true)) Object.Destroy(f);
        fx.transform.SetParent(null, true);
        return fx;
    }

    static void Spawn(GameObject prefab, Vector3 position, Quaternion rotation, Color? tint, float life)
    {
        if (prefab == null) return;
        GameObject fx = Instantiate(prefab, position, rotation);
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
}
