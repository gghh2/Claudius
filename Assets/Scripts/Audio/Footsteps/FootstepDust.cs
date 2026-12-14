using UnityEngine;

/// <summary>
/// Footstep dust particles: creation, configuration and manual emission.
/// The system never emits by itself — particles only come out of Emit()
/// (a looping burst used to replay every 5 s with the player standing still).
/// </summary>
public static class FootstepDust
{
    static Material sharedMaterial;

    /// <summary>
    /// Soft round puff: URP Particles/Unlit, alpha-blended, with the procedural soft mist texture
    /// (an untextured Sprites/Default particle is a hard square). Falls back to Sprites/Default.
    /// </summary>
    static Material SharedMaterial
    {
        get
        {
            if (sharedMaterial != null) return sharedMaterial;
            Shader shader = Shader.Find(AmbienceParticles.ParticleShaderName);
            if (shader != null)
            {
                sharedMaterial = new Material(shader) { name = "FootstepDust (runtime)" };
                AmbienceParticles.ConfigureMaterial(sharedMaterial, false, 0f, 0f, 0f);
                sharedMaterial.SetTexture("_BaseMap", AmbienceParticles.MistTexture);
                sharedMaterial.SetColor("_BaseColor", Color.white);
            }
            else
            {
                sharedMaterial = new Material(Shader.Find("Sprites/Default"));
            }
            return sharedMaterial;
        }
    }

    /// <summary>Creates a "FootstepParticles" child under <paramref name="parent"/> and configures it.</summary>
    public static ParticleSystem Create(Transform parent, float sizeScale, bool looping)
    {
        GameObject particleGO = new GameObject("FootstepParticles");
        particleGO.transform.SetParent(parent, false);
        particleGO.transform.localPosition = Vector3.zero;

        var particles = particleGO.AddComponent<ParticleSystem>();

        var renderer = particles.GetComponent<ParticleSystemRenderer>();
        if (renderer != null)
        {
            renderer.sharedMaterial = SharedMaterial;
        }

        Configure(particles, sizeScale, looping);
        return particles;
    }

    /// <summary>
    /// Applies the footstep look. <paramref name="looping"/> = true keeps the
    /// system simulating forever (player); false lets it fall asleep once its
    /// particles are dead (cheaper for dozens of NPCs: Emit() wakes it up).
    /// </summary>
    public static void Configure(ParticleSystem particles, float sizeScale, bool looping)
    {
        if (particles == null) return;

        // AddComponent<ParticleSystem> starts it playing: stop before editing duration/loop.
        particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = particles.main;
        main.loop = looping;
        main.startLifetime = 1f;
        main.startSpeed = 2f * sizeScale;
        main.startSize = new ParticleSystem.MinMaxCurve(0.08f * sizeScale, 0.16f * sizeScale);
        main.startColor = Color.white;
        main.maxParticles = 100;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.playOnAwake = false;

        var shape = particles.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 45f;
        shape.radius = 0.2f * sizeScale;

        var velocityOverLifetime = particles.velocityOverLifetime;
        velocityOverLifetime.enabled = true;
        velocityOverLifetime.space = ParticleSystemSimulationSpace.Local;
        velocityOverLifetime.radial = new ParticleSystem.MinMaxCurve(-1f * sizeScale);

        var sizeOverLifetime = particles.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        AnimationCurve sizeCurve = new AnimationCurve();
        // Puffs spread a little, then thin out (alpha fades), rather than shrink to a dot.
        sizeCurve.AddKey(0f, 0.7f);
        sizeCurve.AddKey(1f, 1.4f);
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, sizeCurve);

        var colorOverLifetime = particles.colorOverLifetime;
        colorOverLifetime.enabled = true;
        Gradient gradient = new Gradient();
        gradient.SetKeys(
            new GradientColorKey[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new GradientAlphaKey[] { new GradientAlphaKey(0.45f, 0f), new GradientAlphaKey(0f, 1f) }
        );
        colorOverLifetime.color = gradient;

        var emission = particles.emission;
        emission.enabled = false;
        emission.rateOverTime = 0f;
        emission.rateOverDistance = 0f;
        emission.SetBursts(new ParticleSystem.Burst[0]);

        var forceOverLifetime = particles.forceOverLifetime;
        forceOverLifetime.enabled = true;
        forceOverLifetime.y = -2f;

        particles.Clear(true);
        if (looping)
            particles.Play(true);
    }

    /// <summary>Emits <paramref name="count"/> particles tinted with <paramref name="color"/>.</summary>
    public static void Emit(ParticleSystem particles, int count, Color color)
    {
        if (particles == null || count <= 0) return;

        var main = particles.main;
        main.startColor = color;

        if (!particles.isPlaying)
            particles.Play(true);
        particles.Emit(count);
    }
}
