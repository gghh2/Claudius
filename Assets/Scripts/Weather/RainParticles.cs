using UnityEngine;

/// <summary>
/// Rain around the camera (SPEC_meteo §3.1): streaks in a 50 m box above the camera, falling at the
/// terminal velocity of raindrops (~8.5 m/s), drifted by the wind, killed on contact with the world
/// (roofs, canopies, the ground: no rain indoors). Emission follows the rain at the listener (mm/h).
/// Procedural material and texture, no asset. Off underwater.
/// </summary>
public class RainParticles : MonoBehaviour
{
    const int MaxParticles = 9000;
    const float BoxSize = 50f;
    const float BoxHeight = 14f;
    const float FallSpeed = 8.5f;
    const float DropsPerMmPerSecond = 650f;

    ParticleSystem ps;
    ParticleSystemRenderer psRenderer;
    Material material;
    Texture2D streak;

    void Start()
    {
        Shader shader = Shader.Find(AmbienceParticles.ParticleShaderName);
        if (shader == null) { enabled = false; return; }
        streak = MakeStreakTexture();
        material = new Material(shader) { name = "Rain (runtime)" };
        AmbienceParticles.ConfigureMaterial(material, false, 0f, 0f, 0f);
        material.SetTexture("_BaseMap", streak);
        material.SetColor("_BaseColor", Color.white);

        ps = gameObject.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule main = ps.main;
        main.loop = true;
        main.playOnAwake = false;
        main.maxParticles = MaxParticles;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.6f, 2.1f);
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.018f, 0.03f);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.gravityModifier = 0f;
        main.startColor = new Color(0.78f, 0.82f, 0.88f, 0.32f);
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;

        ParticleSystem.EmissionModule em = ps.emission;
        em.rateOverTime = 0f;

        ParticleSystem.ShapeModule shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(BoxSize, 0.1f, BoxSize);

        ParticleSystem.VelocityOverLifetimeModule vel = ps.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.World;
        vel.x = 0f; vel.y = -FallSpeed; vel.z = 0f;

        ParticleSystem.CollisionModule col = ps.collision;
        col.enabled = true;
        col.type = ParticleSystemCollisionType.World;
        col.mode = ParticleSystemCollisionMode.Collision3D;
        col.quality = ParticleSystemCollisionQuality.Low;
        col.lifetimeLoss = 1f;
        col.enableDynamicColliders = false;
        col.collidesWith = Physics.DefaultRaycastLayers;
        col.radiusScale = 0.1f;

        psRenderer = GetComponent<ParticleSystemRenderer>();
        psRenderer.renderMode = ParticleSystemRenderMode.Stretch;
        psRenderer.velocityScale = 0.055f;
        psRenderer.lengthScale = 1f;
        psRenderer.sharedMaterial = material;
        psRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        psRenderer.receiveShadows = false;
        ps.Play();
    }

    void OnDestroy()
    {
        if (material != null) Destroy(material);
        if (streak != null) Destroy(streak);
    }

    void LateUpdate()
    {
        if (ps == null) return;
        Camera cam = Camera.main;
        WeatherLocal here = WeatherVisuals.Here;
        // Rain over the place, not under the player's own roof: the roof itself stops the drops.
        float rain = WeatherSystem.HasWeather ? WeatherSystem.Now.precip * (1f - 0.35f * WeatherVisuals.HereForest) : 0f;
        AmbienceDirector amb = AmbienceDirector.Instance;
        bool underwater = cam != null && amb != null && amb.IsReady && cam.transform.position.y < amb.Sampler.WaterLevel;
        if (cam == null || underwater) rain = 0f;

        ParticleSystem.EmissionModule em = ps.emission;
        em.rateOverTime = Mathf.Min(rain * DropsPerMmPerSecond, MaxParticles / 1.9f);
        psRenderer.enabled = rain > 0.01f || ps.particleCount > 0;
        if (cam == null) return;

        // Wind drift; the box sits upwind so the slanted drops cross the view.
        WeatherState s = WeatherSystem.Now;
        Vector3 drift = s.WindToward * (here.gust * 0.6f);
        ParticleSystem.VelocityOverLifetimeModule vel = ps.velocityOverLifetime;
        vel.x = drift.x; vel.z = drift.z; vel.y = -FallSpeed;
        float fallTime = BoxHeight / FallSpeed;
        transform.position = cam.transform.position + Vector3.up * BoxHeight - drift * fallTime * 0.5f;

        // Dim with the daylight: rain is lit by the sky.
        float day = 1f - WorldDaylight.Night;
        ParticleSystem.MainModule main = ps.main;
        main.startColor = new Color(0.78f, 0.82f, 0.88f, Mathf.Lerp(0.12f, 0.32f, day));
    }

    /// <summary>A thin vertical streak, soft at both ends (8 x 64).</summary>
    static Texture2D MakeStreakTexture()
    {
        const int w = 8, h = 64;
        var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "RainStreak" };
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float fx = 1f - Mathf.Abs((x + 0.5f) / w * 2f - 1f);
                float fy = Mathf.Sin(Mathf.PI * (y + 0.5f) / h);
                t.SetPixel(x, y, new Color(1f, 1f, 1f, fx * fx * fy));
            }
        t.Apply(false, true);
        return t;
    }
}
