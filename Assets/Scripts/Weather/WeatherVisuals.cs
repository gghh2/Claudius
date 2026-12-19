using UnityEngine;

/// <summary>
/// The weather on screen (SPEC_meteo §3.1), as a layer over the day / night cycle, never instead of it:
///  - after DayNightCycle and FogController have written this frame's values (LateUpdate), scales the
///    sun (and its shadows), the moon, the ambient probe, the reflections and the fog density;
///  - feeds <see cref="WeatherLayer"/> (cloud cover and density for the volumetric clouds, mist for
///    MorningMist, hush of the soundscape);
///  - drives VegetationWind (strength, gusts, direction) from the real wind, publishes it for the other
///    presenters (<see cref="WorldWind"/>: cloth) and for the water (_ClaudiusWaterWind / _ClaudiusWaterChop:
///    wave slope, ripples and wind-driven chop of Claudius/WaterURP);
///  - publishes the shader globals _ClaudiusWetness (ground 0..1) and _ClaudiusRain (0..1) for the
///    materials that will read them (wet look: forest / terrain work, see SPEC_meteo §3.1).
/// Each scale is applied only when its owner wrote the value this frame (never compounded).
/// </summary>
public class WeatherVisuals : MonoBehaviour
{
    static readonly int FogParamsId = Shader.PropertyToID("_AtmoFogParams");
    static readonly int WetnessId = Shader.PropertyToID("_ClaudiusWetness");
    static readonly int RainId = Shader.PropertyToID("_ClaudiusRain");
    static readonly int WaterWindId = Shader.PropertyToID("_ClaudiusWaterWind");
    static readonly int WaterChopId = Shader.PropertyToID("_ClaudiusWaterChop");
    const float ChopTiling = 2.2f;          // m: size of the wind ripples (cat's paws)

    DayNightCycle cycle;
    FogController fog;
    VegetationWind vegetation;
    Light sun, moon;
    float sunShadowBase = -1f;
    float vegStrength = -1f, vegGust, vegDirection;
    float nextLookup;
    float smoothCover = -1f;
    Vector2 chopScroll;                     // integrated on the CPU: no jump when the wind changes

    /// <summary>Weather at the listener (player / camera), refreshed each frame for the other presenters.</summary>
    public static WeatherLocal Here { get; private set; }
    public static Vector3 HerePosition { get; private set; }
    public static float HereForest { get; private set; }

    void OnDisable()
    {
        WeatherLayer.Reset();
        Shader.SetGlobalFloat(WetnessId, 0f);
        Shader.SetGlobalFloat(RainId, 0f);
        Shader.SetGlobalVector(WaterWindId, Vector4.zero);   // w = 0: the water shader keeps its material values
        Shader.SetGlobalVector(WaterChopId, Vector4.zero);
        RestoreVegetation();
    }

    void FindRefs()
    {
        if (Time.unscaledTime < nextLookup) return;
        nextLookup = Time.unscaledTime + 2f;
        if (cycle == null) cycle = FindFirstObjectByType<DayNightCycle>();
        if (fog == null) fog = FindFirstObjectByType<FogController>();
        if (vegetation == null) vegetation = FindFirstObjectByType<VegetationWind>();
        if (cycle != null)
        {
            if (sun == null) sun = cycle.sunLight;
            if (moon == null) moon = cycle.moonLight;
        }
        if (sun == null) sun = RenderSettings.sun;
        if (sun != null && sunShadowBase < 0f) sunShadowBase = sun.shadowStrength;
    }

    void LateUpdate()
    {
        if (!WeatherSystem.HasWeather) return;
        FindRefs();
        WeatherState s = WeatherSystem.Now;

        // ── The weather where the player stands ──
        AmbienceDirector amb = AmbienceDirector.Instance;
        Vector3 here = amb != null && amb.IsReady ? amb.ListenerPosition
                     : Camera.main != null ? Camera.main.transform.position : Vector3.zero;
        var site = new WeatherSite();
        if (amb != null && amb.IsReady) { site.forest = amb.Biomes.forest; site.water = amb.Biomes.water; }
        WeatherLocal l = WeatherSystem.LocalAt(here, site);
        Here = l;
        HerePosition = here;
        HereForest = site.forest;

        // Mist where MorningMist puts it (hollows and shores): the same air, pooled cold.
        site.valley = 1f;
        site.water = Mathf.Max(site.water, 0.5f);
        WeatherLayer.Mist = WeatherSystem.LocalAt(here, site).mist;

        // ── Clouds (smoothed: no popping of the volumetric layer) ──
        float cover = Mathf.Clamp01(s.cloud);
        smoothCover = smoothCover < 0f ? cover : Mathf.MoveTowards(smoothCover, cover, Time.unscaledDeltaTime * 0.05f + Mathf.Abs(cover - smoothCover) * Time.unscaledDeltaTime * 0.5f);
        WeatherLayer.CloudCover = smoothCover;
        float rain01 = Mathf.Clamp01(s.precip / 10f);
        WeatherLayer.CloudDensityScale = 1f + 0.8f * s.storm + 0.4f * rain01;
        WeatherLayer.AmbienceDuck = Mathf.Clamp01(1f - 0.45f * Mathf.Clamp01(l.precip / 6f) - 0.3f * s.storm);

        // ── Light: a layer on what DayNightCycle wrote in Update ──
        if (cycle != null && cycle.isActiveAndEnabled)
        {
            float c = smoothCover;
            if (sun != null)
            {
                sun.intensity *= Mathf.Clamp01(1f - 0.75f * Mathf.Pow(c, 1.5f) - 0.1f * s.storm);
                if (sunShadowBase >= 0f) sun.shadowStrength = sunShadowBase * (1f - 0.7f * c);
            }
            if (moon != null) moon.intensity *= 1f - 0.85f * c;
            float ambient = Mathf.Clamp(1f - 0.3f * c - 0.15f * s.storm, 0.4f, 1f);
            RenderSettings.ambientProbe *= ambient;
            RenderSettings.reflectionIntensity *= ambient;
        }

        // ── Fog: rain and mist shorten the view (FogController wrote its values in Update) ──
        float visibility = 1f / (1f + 0.5f * l.precip);
        visibility *= 1f - 0.6f * l.mist;
        visibility *= 1f - 0.3f * s.storm;
        visibility = Mathf.Max(0.06f, visibility);
        if (fog != null && fog.isActiveAndEnabled && fog.enableFog && !AtmosphereController.FogSuspended)
        {
            Vector4 p = Shader.GetGlobalVector(FogParamsId);
            if (p.w > 0.5f)
            {
                p.x /= visibility;
                Shader.SetGlobalVector(FogParamsId, p);
            }
            else if (RenderSettings.fog && RenderSettings.fogMode == FogMode.ExponentialSquared && fog.aerialPerspective)
            {
                RenderSettings.fogDensity /= visibility;
            }
        }

        // ── Wind for the presenters (cloth, water) ──
        WorldWind.Publish(s.wind, s.gust, s.gustEnvelope, s.WindToward, Time.deltaTime);
        UpdateWater();

        // ── Vegetation wind ──
        if (vegetation != null)
        {
            if (vegStrength < 0f) { vegStrength = vegetation.strength; vegGust = vegetation.gustStrength; vegDirection = vegetation.direction; }
            // Drag grows faster than the wind: barely a stir at 1 m/s, x1 near 2.5 m/s, x2.6 from ~7.5 m/s.
            float w = WorldWind.Speed;
            vegetation.strength = vegStrength * Mathf.Clamp(0.25f + 0.28f * w + 0.012f * w * w, 0.25f, 2.6f);
            vegetation.gustStrength = vegGust * (1f + s.storm + 0.05f * s.gust);
            Vector3 to = s.WindToward;
            vegetation.direction = Mathf.Repeat(Mathf.Atan2(to.z, to.x) * Mathf.Rad2Deg, 360f);
        }

        // ── Wet surfaces (globals for the materials) ──
        Shader.SetGlobalFloat(WetnessId, WeatherSystem.GroundWetness);
        Shader.SetGlobalFloat(RainId, rain01);
    }

    /// <summary>
    /// Water under the wind: glassy when calm, the material's look near 3 m/s, choppy beyond. Only the
    /// slopes are scaled (a speed change would make the scrolling jump); the chop layer scrolls downwind
    /// by an offset integrated here.
    /// </summary>
    void UpdateWater()
    {
        float w = WorldWind.Speed;
        float g = Mathf.Max(w, WorldWind.Gust);
        float waves = Mathf.Min(2.6f, 0.35f + 0.65f * Mathf.Clamp01(w / 3f) + 0.25f * Mathf.Max(0f, w - 3f));
        float ripples = Mathf.Min(2f, 0.45f + 0.55f * Mathf.Clamp01(g / 3f) + 0.12f * Mathf.Max(0f, g - 3f));
        Shader.SetGlobalVector(WaterWindId, new Vector4(waves, ripples, 0f, 1f));

        float chop = Mathf.Clamp01((g - 1.5f) / 7f) * 0.7f;
        Vector3 to = WorldWind.Toward;
        float speed = 0.15f + 0.05f * w; // m/s: capillary ripples drift downwind
        chopScroll += new Vector2(to.x, to.z) * (speed * Time.deltaTime / ChopTiling);
        chopScroll.x = Mathf.Repeat(chopScroll.x, 1f);
        chopScroll.y = Mathf.Repeat(chopScroll.y, 1f);
        Shader.SetGlobalVector(WaterChopId, new Vector4(chopScroll.x, chopScroll.y, chop, ChopTiling));
    }

    void RestoreVegetation()
    {
        if (vegetation == null || vegStrength < 0f) return;
        vegetation.strength = vegStrength;
        vegetation.gustStrength = vegGust;
        vegetation.direction = vegDirection;
    }
}
