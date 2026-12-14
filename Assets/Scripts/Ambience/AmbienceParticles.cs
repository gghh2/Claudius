using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Shared helpers for the ambience particle systems: URP particle material setup
/// (also used by the editor menu that creates the material assets) and small
/// procedural textures, so no texture asset is needed.
/// </summary>
public static class AmbienceParticles
{
    public const string ParticleShaderName = "Universal Render Pipeline/Particles/Unlit";

    static Texture2D glowTexture;
    static Texture2D mistTexture;

    /// <summary>Transparent URP particle material. additive = glow (fireflies), else alpha blend (mist).</summary>
    public static void ConfigureMaterial(Material m, bool additive, float softParticlesFar, float cameraFadeNear, float cameraFadeFar)
    {
        m.SetFloat("_Surface", 1f);
        m.SetFloat("_Blend", additive ? 2f : 0f);
        m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        m.SetFloat("_DstBlend", (float)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
        m.SetFloat("_SrcBlendAlpha", (float)(additive ? BlendMode.One : BlendMode.One));
        m.SetFloat("_DstBlendAlpha", (float)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
        m.SetFloat("_ZWrite", 0f);
        m.SetFloat("_Cull", (float)CullMode.Off);
        m.SetFloat("_ColorMode", 0f); // multiply by particle color
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        m.DisableKeyword("_ALPHAMODULATE_ON");
        m.DisableKeyword("_ALPHATEST_ON");

        if (softParticlesFar > 0f)
        {
            m.SetFloat("_SoftParticlesEnabled", 1f);
            m.SetFloat("_SoftParticlesNearFadeDistance", 0f);
            m.SetFloat("_SoftParticlesFarFadeDistance", softParticlesFar);
            m.SetVector("_SoftParticleFadeParams", new Vector4(0f, 1f / softParticlesFar, 0f, 0f));
            m.EnableKeyword("_SOFTPARTICLES_ON");
        }
        else
        {
            m.SetFloat("_SoftParticlesEnabled", 0f);
            m.DisableKeyword("_SOFTPARTICLES_ON");
        }

        if (cameraFadeFar > cameraFadeNear)
        {
            m.SetFloat("_CameraFadingEnabled", 1f);
            m.SetFloat("_CameraNearFadeDistance", cameraFadeNear);
            m.SetFloat("_CameraFarFadeDistance", cameraFadeFar);
            m.SetVector("_CameraFadeParams", new Vector4(cameraFadeNear, 1f / (cameraFadeFar - cameraFadeNear), 0f, 0f));
            m.EnableKeyword("_FADING_ON");
        }
        else
        {
            m.SetFloat("_CameraFadingEnabled", 0f);
            m.DisableKeyword("_FADING_ON");
        }

        m.renderQueue = (int)RenderQueue.Transparent;
        m.SetOverrideTag("RenderType", "Transparent");
    }

    /// <summary>Fireflies fade out between these distances to the camera (no glow blob on the lens).</summary>
    public const float FireflyCameraFadeNear = 1.2f, FireflyCameraFadeFar = 3f;

    public static void ConfigureFireflyMaterial(Material m) =>
        ConfigureMaterial(m, true, 0f, FireflyCameraFadeNear, FireflyCameraFadeFar);
    public static void ConfigureMistMaterial(Material m) => ConfigureMaterial(m, false, 4f, 2f, 12f);

    /// <summary>
    /// Runtime material: instance of the profile asset (keeps its shader variants in
    /// builds), or a procedural one in the editor when no asset exists. Null if no shader.
    /// </summary>
    public static Material CreateRuntimeMaterial(Material asset, bool additive, Texture2D texture, Color baseColor)
    {
        Material m;
        if (asset != null) m = new Material(asset);
        else
        {
            Shader shader = Shader.Find(ParticleShaderName);
            if (shader == null) return null;
            m = new Material(shader);
            if (additive) ConfigureFireflyMaterial(m); else ConfigureMistMaterial(m);
        }
        m.name = (asset != null ? asset.name : "AmbienceParticles") + " (runtime)";
        m.SetTexture("_BaseMap", texture);
        m.SetColor("_BaseColor", baseColor);
        return m;
    }

    /// <summary>White dot with a soft halo (alpha falloff).</summary>
    public static Texture2D GlowTexture
    {
        get
        {
            if (glowTexture != null) return glowTexture;
            const int size = 64;
            glowTexture = NewTexture("AmbienceGlow", size);
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float r = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(size, size) * 0.5f) / (size * 0.5f);
                    float core = Mathf.Clamp01(1f - r / 0.25f);
                    float halo = Mathf.Pow(Mathf.Clamp01(1f - r), 3f);
                    pixels[y * size + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(core + halo * 0.6f));
                }
            glowTexture.SetPixels(pixels);
            glowTexture.Apply(true, true); // mipmaps must be generated: tiny dots sample the small mips
            return glowTexture;
        }
    }

    /// <summary>Soft, slightly lumpy puff (radial falloff modulated by Perlin noise).</summary>
    public static Texture2D MistTexture
    {
        get
        {
            if (mistTexture != null) return mistTexture;
            const int size = 128;
            mistTexture = NewTexture("AmbienceMist", size);
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    Vector2 uv = new Vector2(x + 0.5f, y + 0.5f) / size;
                    float r = Vector2.Distance(uv, new Vector2(0.5f, 0.5f)) * 2f;
                    float falloff = Mathf.Pow(Mathf.Clamp01(1f - r), 1.8f);
                    float noise = Mathf.PerlinNoise(uv.x * 4f + 13.1f, uv.y * 4f + 7.7f) * 0.6f
                                + Mathf.PerlinNoise(uv.x * 9f + 3.3f, uv.y * 9f + 1.9f) * 0.4f;
                    float a = falloff * Mathf.Lerp(0.55f, 1f, noise);
                    pixels[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            mistTexture.SetPixels(pixels);
            mistTexture.Apply(true, true);
            return mistTexture;
        }
    }

    static Texture2D NewTexture(string name, int size)
    {
        return new Texture2D(size, size, TextureFormat.RGBA32, true)
        {
            name = name,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.DontSave
        };
    }

    /// <summary>Common particle system setup: world space, manual emission, no shape, cheap renderer.</summary>
    public static ParticleSystem CreateSystem(GameObject host, int maxParticles, Material material, ParticleSystemRenderMode renderMode)
    {
        var ps = host.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = ps.main;
        main.loop = true;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = maxParticles;
        main.startSpeed = 0f;
        main.gravityModifier = 0f;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;

        ParticleSystem.EmissionModule emission = ps.emission;
        emission.enabled = false; // emitted by script, where the biome says so
        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = false;

        var renderer = host.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = renderMode;
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
        renderer.maxParticleSize = 5f; // fraction of the screen: let big mist puffs fill the view
        renderer.sortMode = ParticleSystemSortMode.Distance;

        ps.Play();
        return ps;
    }
}
