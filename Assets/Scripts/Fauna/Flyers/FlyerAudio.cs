using UnityEngine;

/// <summary>
/// Pooled 3D one-shots for the flyers (calls, wing beats, take-offs,
/// splashes) and the shared splash particle system. Positional sounds tied to
/// the animals only: the ambient beds stay in the Ambience system.
/// </summary>
public class FlyerAudio : MonoBehaviour
{
    const int PoolSize = 14;

    AudioSource[] pool;
    int next;
    ParticleSystem splash;

    public void Init(Material splashMaterial)
    {
        pool = new AudioSource[PoolSize];
        for (int i = 0; i < PoolSize; i++)
        {
            var go = new GameObject("FlyerVoice" + i);
            go.transform.SetParent(transform, false);
            AudioSource s = go.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.spatialBlend = 1f;
            s.rolloffMode = AudioRolloffMode.Logarithmic;
            s.dopplerLevel = 0f;
            s.priority = 160;
            pool[i] = s;
        }
        BuildSplash(splashMaterial);
    }

    /// <summary>Plays a random clip of <paramref name="clips"/> at <paramref name="position"/>.</summary>
    public void Play(AudioClip[] clips, Vector3 position, float volume, Vector2 distance)
    {
        if (pool == null || clips == null || clips.Length == 0) return;
        AudioClip clip = clips[Random.Range(0, clips.Length)];
        if (clip == null) return;

        AudioSource s = null;
        for (int i = 0; i < PoolSize; i++)
        {
            AudioSource c = pool[(next + i) % PoolSize];
            if (!c.isPlaying) { s = c; next = (next + i + 1) % PoolSize; break; }
        }
        if (s == null) { s = pool[next]; next = (next + 1) % PoolSize; }

        float master = SoundEffectsManager.Instance != null ? SoundEffectsManager.Instance.masterVolume : 1f;
        s.transform.position = position;
        s.minDistance = Mathf.Max(0.1f, distance.x);
        s.maxDistance = Mathf.Max(s.minDistance + 1f, distance.y);
        s.pitch = Random.Range(0.92f, 1.08f);
        s.clip = clip;
        s.volume = volume * master;
        s.Play();
    }

    /// <summary>Water spray at the surface.</summary>
    public void Splash(Vector3 position, int count)
    {
        if (splash == null) return;
        var p = new ParticleSystem.EmitParams { position = position, applyShapeToPosition = true };
        splash.Emit(p, count);
    }

    void BuildSplash(Material material)
    {
        var go = new GameObject("FlyerSplash");
        go.transform.SetParent(transform, false);
        go.transform.rotation = Quaternion.Euler(-90f, 0f, 0f); // cone pointing up
        splash = go.AddComponent<ParticleSystem>();
        splash.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = splash.main;
        main.playOnAwake = false;
        main.loop = false;
        main.duration = 1f;
        main.maxParticles = 600;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 1.1f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(2.5f, 5.5f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.12f, 0.35f);
        main.startColor = new Color(0.85f, 0.92f, 0.95f, 0.75f);
        main.gravityModifier = 1.1f;

        ParticleSystem.EmissionModule em = splash.emission;
        em.enabled = false;

        ParticleSystem.ShapeModule shape = splash.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 28f;
        shape.radius = 0.4f;

        ParticleSystem.SizeOverLifetimeModule size = splash.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.6f, 1f, 1.4f));

        ParticleSystem.ColorOverLifetimeModule col = splash.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(0.8f, 0f), new GradientAlphaKey(0f, 1f) });
        col.color = g;

        var r = go.GetComponent<ParticleSystemRenderer>();
        if (material == null)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (sh != null) material = new Material(sh) { name = "FlyerSplash (runtime)" };
        }
        r.sharedMaterial = material;
        r.renderMode = ParticleSystemRenderMode.Billboard;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
    }
}
