using UnityEngine;

/// <summary>
/// Low-lying morning mist around sunrise: a few dozen large, very transparent,
/// soft puffs placed on low ground around the player (shores, river beds,
/// valley floors), drifting slowly and fading as the sun rises.
/// Soft particles + camera fading avoid hard edges against the terrain and
/// when the camera walks through a puff. Does not touch RenderSettings fog
/// (FogController owns it); the puffs only borrow its current colour.
/// </summary>
public class MorningMist : MonoBehaviour
{
    const int MaxEmitPerFrame = 4;
    const int SpawnAttempts = 6;
    const float ValleyProbeDistance = 60f;
    const float RetargetInterval = 0.25f;

    AmbienceDirector director;
    AmbienceProfile profile;
    ParticleSystem ps;
    ParticleSystemRenderer psRenderer;
    Material material;
    Vector3 wind;
    float nextEmitCheck;

    void Start()
    {
        director = GetComponentInParent<AmbienceDirector>();
        profile = director.Profile;

        material = AmbienceParticles.CreateRuntimeMaterial(profile.mistMaterial, false, AmbienceParticles.MistTexture, Color.white);
        if (material == null) { enabled = false; return; }

        ps = AmbienceParticles.CreateSystem(gameObject, profile.mistMaxParticles, material, ParticleSystemRenderMode.Billboard);
        psRenderer = GetComponent<ParticleSystemRenderer>();

        ParticleSystem.MainModule main = ps.main;
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);

        ParticleSystem.RotationOverLifetimeModule rot = ps.rotationOverLifetime;
        rot.enabled = true;
        rot.z = new ParticleSystem.MinMaxCurve(-0.03f, 0.03f);

        ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime;
        col.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.25f), new GradientAlphaKey(1f, 0.7f), new GradientAlphaKey(0f, 1f) });
        col.color = new ParticleSystem.MinMaxGradient(gradient);

        ParticleSystem.SizeOverLifetimeModule size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.85f, 1f, 1.15f));

        float a = Random.Range(0f, Mathf.PI * 2f);
        wind = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 0.4f;
    }

    void OnDestroy()
    {
        if (material != null) Destroy(material);
    }

    void Update()
    {
        if (ps == null || director == null || !director.IsReady) return;
        float mist = director.MistFactor;
        psRenderer.enabled = mist > 0.001f || ps.particleCount > 0;
        if (mist <= 0.001f || Time.time < nextEmitCheck) return;
        nextEmitCheck = Time.time + RetargetInterval;

        int target = Mathf.RoundToInt(profile.mistMaxParticles * Mathf.Clamp01(mist * 1.5f));
        int missing = Mathf.Min(target - ps.particleCount, MaxEmitPerFrame);
        if (missing <= 0) return;

        Vector3 center = director.Player != null ? director.Player.position : director.ListenerPosition;
        AmbienceBiomeSampler sampler = director.Sampler;
        // Unlit puffs: borrow the fog colour (it already follows the daylight) so
        // the mist never glows brighter than the dim dawn scene.
        Color tint = Color.Lerp(RenderSettings.fogColor, Color.white, profile.mistBrightness);
        tint.a = profile.mistMaxAlpha * mist;
        var emit = new ParticleSystem.EmitParams();

        for (int i = 0; i < missing; i++)
        {
            for (int attempt = 0; attempt < SpawnAttempts; attempt++)
            {
                Vector2 d = Random.insideUnitCircle * profile.mistRadius;
                Vector3 p = center + new Vector3(d.x, 0f, d.y);
                float ground = sampler.GroundHeight(p);
                if (float.IsNaN(ground) || !IsLowLying(p, ground, sampler)) continue;

                float puffSize = Random.Range(profile.mistSize.x, profile.mistSize.y);
                // Centre just above the ground: the lower half sinks into the
                // terrain and is faded by soft particles -> a flat, low layer.
                p.y = Mathf.Max(ground, sampler.WaterLevel) + puffSize * Random.Range(0.08f, 0.18f);
                emit.position = p;
                emit.velocity = wind * Random.Range(0.5f, 1.5f);
                emit.startLifetime = Random.Range(profile.mistLifetime.x, profile.mistLifetime.y);
                emit.startSize = puffSize;
                emit.startColor = tint;
                ps.Emit(emit, 1);
                break;
            }
        }
    }

    bool IsLowLying(Vector3 p, float ground, AmbienceBiomeSampler sampler)
    {
        if (ground - sampler.WaterLevel < profile.mistLowlandAltitude) return true;

        float sum = 0f;
        int n = 0;
        for (int i = 0; i < 4; i++)
        {
            float a = i * Mathf.PI * 0.5f;
            float h = sampler.GroundHeight(p + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * ValleyProbeDistance);
            if (float.IsNaN(h)) continue;
            sum += h;
            n++;
        }
        return n > 0 && sum / n - ground > profile.mistValleyDepth;
    }
}
