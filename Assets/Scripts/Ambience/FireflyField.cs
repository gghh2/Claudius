using UnityEngine;

/// <summary>
/// Fireflies from dusk to dawn in a disc around the listener: soft additive dots
/// hovering 0.3-2.5 m above the ground (or the water), wandering with noise and
/// blinking. Sparse and clustered rather than evenly spread: each spawn point is
/// accepted with a probability that favours shores, forest edges / clearings and the
/// surroundings of glowing alien plants, modulated by a slow noise field (swarms).
/// Busiest at dusk and early night, thinning out after midnight. Faded out near the
/// camera and capped in screen size, so none reads as a lens blob.
/// </summary>
public class FireflyField : MonoBehaviour
{
    const int SpawnAttemptsPerParticle = 3;
    const float HeightAboveGroundMin = 0.3f;
    const float HeightAboveGroundMax = 2.5f;

    // Near-camera handling: no spawn closer than MinCameraDistance, shader camera fade
    // (AmbienceParticles.FireflyCameraFade*), apparent size capped (viewport fraction).
    const float MinCameraDistance = 3f;
    const float MaxScreenSize = 0.02f;

    // Spatial distribution.
    const float ForestInteriorChance = 0.35f;   // under a closed canopy: a few
    const float ForestEdgeCentre = 0.45f;       // Forest01 value of a forest edge / clearing
    const float GlowPlantRadius = 12f;          // attraction radius of a glowing plant (m)
    const float SwarmNoiseScale = 0.05f;        // 1 / swarm patch size (~20 m)
    const float SwarmFloor = 0.3f;             // chance multiplier between swarms

    // Time of night: full activity until LateNightStart hours after sunset, down to LateNightLevel at LateNightEnd.
    const float LateNightStart = 4f;
    const float LateNightEnd = 6.5f;
    const float LateNightLevel = 0.35f;

    AmbienceDirector director;
    AmbienceProfile profile;
    ParticleSystem ps;
    ParticleSystemRenderer psRenderer;
    Material material;
    float emitBudget;
    Vector2 swarmOffset;

    void Start()
    {
        director = GetComponentInParent<AmbienceDirector>();
        profile = director.Profile;

        material = AmbienceParticles.CreateRuntimeMaterial(profile.fireflyMaterial, true, AmbienceParticles.GlowTexture, profile.fireflyColor);
        if (material == null) { enabled = false; return; }
        // Same setup as the asset (AmbienceProfileTools), re-applied so an older asset still gets the camera fade.
        AmbienceParticles.ConfigureFireflyMaterial(material);

        ps = AmbienceParticles.CreateSystem(gameObject, profile.fireflyMaxParticles, material, ParticleSystemRenderMode.Billboard);
        psRenderer = GetComponent<ParticleSystemRenderer>();
        psRenderer.maxParticleSize = MaxScreenSize;
        swarmOffset = new Vector2(Random.Range(0f, 1000f), Random.Range(0f, 1000f));

        ParticleSystem.NoiseModule noise = ps.noise;
        noise.enabled = true;
        noise.quality = ParticleSystemNoiseQuality.Low;
        noise.strength = 0.6f;
        noise.frequency = 0.35f;
        noise.scrollSpeed = 0.25f;
        noise.damping = true;

        // Blink: two pulses over the lifetime, out of phase between particles thanks to random lifetimes.
        ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime;
        col.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[]
            {
                new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.12f), new GradientAlphaKey(0.15f, 0.35f),
                new GradientAlphaKey(0.05f, 0.45f), new GradientAlphaKey(1f, 0.6f), new GradientAlphaKey(0.2f, 0.8f),
                new GradientAlphaKey(0f, 1f)
            });
        col.color = new ParticleSystem.MinMaxGradient(gradient);
    }

    void OnDestroy()
    {
        if (material != null) Destroy(material);
    }

    void Update()
    {
        if (ps == null || director == null || !director.IsReady) return;
        float night = director.NightFactor;
        bool visible = night > 0.001f;
        // Live fireflies fade with the night as a whole, not only at birth: after a jump of the
        // clock (save loaded, time skip, a client catching up with the host's hour) the ones born
        // at night would otherwise linger for their whole lifetime in daylight, blown up by bloom.
        ApplyNightTint(night);
        if (!visible)
        {
            emitBudget = 0f;
            if (ps.particleCount > 0) ps.Clear();
            psRenderer.enabled = false;
            return;
        }
        psRenderer.enabled = true;

        float activity = night * TimeOfNightActivity();
        emitBudget += profile.fireflyRate * activity * Time.deltaTime;
        int count = Mathf.Min(Mathf.FloorToInt(emitBudget), 20);
        if (count <= 0) return;
        emitBudget -= count;
        if (ps.particleCount >= Mathf.CeilToInt(profile.fireflyMaxParticles * activity)) return;

        Vector3 center = director.Player != null ? director.Player.position : director.ListenerPosition;
        Camera cam = Camera.main;
        Vector3 camPos = cam != null ? cam.transform.position : center;
        float minCamDistSq = MinCameraDistance * MinCameraDistance;
        AmbienceBiomeSampler sampler = director.Sampler;
        var emit = new ParticleSystem.EmitParams();
        const byte alpha = 255;   // the night fade is on the material (ApplyNightTint)

        for (int i = 0; i < count; i++)
        {
            for (int attempt = 0; attempt < SpawnAttemptsPerParticle; attempt++)
            {
                // Linear (not area-uniform) radius: denser near the player, where the camera looks.
                Vector2 d = Random.insideUnitCircle.normalized * (profile.fireflyRadius * Random.value);
                Vector3 p = center + new Vector3(d.x, 0f, d.y);
                float ground = sampler.GroundHeight(p);
                if (float.IsNaN(ground)) continue;
                if (Random.value > SpawnChance(p, ground, sampler)) continue;

                p.y = Mathf.Max(ground, sampler.WaterLevel) + Random.Range(HeightAboveGroundMin, HeightAboveGroundMax);
                if ((p - camPos).sqrMagnitude < minCamDistSq) continue;
                emit.position = p;
                emit.velocity = Random.insideUnitSphere * 0.25f;
                emit.startLifetime = Random.Range(profile.fireflyLifetime.x, profile.fireflyLifetime.y);
                emit.startSize = Random.Range(profile.fireflySize.x, profile.fireflySize.y);
                emit.startColor = new Color32(255, 255, 255, alpha);
                ps.Emit(emit, 1);
                break;
            }
        }
    }

    float appliedTint = -1f;

    void ApplyNightTint(float night)
    {
        night = Mathf.Clamp01(night);
        if (Mathf.Abs(night - appliedTint) < 0.01f) return;
        appliedTint = night;
        Color c = profile.fireflyColor;
        material.SetColor("_BaseColor", new Color(c.r * night, c.g * night, c.b * night, c.a * night));
    }

    /// <summary>1 from dusk to a few hours after sunset, then down to LateNightLevel for the rest of the night.</summary>
    static float TimeOfNightActivity()
    {
        float sinceSunset = Mathf.Repeat(AmbienceClock.Hour - AmbienceClock.SunsetHour, 24f);
        return Mathf.Lerp(1f, LateNightLevel, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(LateNightStart, LateNightEnd, sinceSunset)));
    }

    float SpawnChance(Vector3 p, float ground, AmbienceBiomeSampler sampler)
    {
        float altitude = ground - sampler.WaterLevel;
        if (altitude > profile.mountainFullAltitude) return 0f;

        float shore = 0f;
        if (altitude < -2f) shore = 0.35f;          // above open water: a few
        else if (altitude < 3f) shore = 1f;          // banks and shallows: many

        // Forest: edges and clearings (mid density) attract, the closed interior much less.
        float forest = sampler.Forest01(p);
        float edge = 1f - Mathf.Clamp01(Mathf.Abs(forest - ForestEdgeCentre) / ForestEdgeCentre);
        float woods = Mathf.Max(edge, forest * ForestInteriorChance);

        float glow = GlowPlantLights.Proximity01(p, GlowPlantRadius);
        float chance = Mathf.Max(profile.fireflyOpenGroundChance, Mathf.Max(woods, Mathf.Max(shore, glow)));

        // Swarms: a slow noise field groups them in patches instead of an even spread (glow plants keep theirs).
        float n = Mathf.PerlinNoise(p.x * SwarmNoiseScale + swarmOffset.x, p.z * SwarmNoiseScale + swarmOffset.y);
        float swarm = Mathf.Lerp(SwarmFloor, 1f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.45f, 0.7f, n)));
        chance *= Mathf.Max(swarm, glow);

        float heightFade = Mathf.InverseLerp(profile.mountainFullAltitude, profile.mountainStartAltitude, altitude);
        return chance * heightFade;
    }
}
