using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Runtime owner of the sky: swaps the scene skybox for the atmosphere skybox
/// (same look as Skybox/Procedural, plus moonlit night sky, stars and a small
/// moon), publishes the sun / moon / sky globals used by the skybox, the
/// aerial-perspective fog and the volumetric clouds (AtmosphereRenderFeature),
/// and blends a night colour grade (desaturated, cool, slightly darker).
/// Added at runtime by <see cref="FogController"/> when missing; nothing is
/// saved in the scene.
/// </summary>
[DefaultExecutionOrder(200)]
public class AtmosphereController : MonoBehaviour
{
    public static AtmosphereController Instance { get; private set; }

    /// <summary>True while a controller drives the atmosphere globals.</summary>
    public static bool HasActive => Instance != null && Instance.isActiveAndEnabled;

    /// <summary>Set by systems that take over the fog (e.g. underwater): the atmosphere pass is skipped.</summary>
    public static bool FogSuspended { get; set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Instance = null;
        FogSuspended = false;
    }

    [Header("Sky")]
    [Tooltip("Replace the scene skybox by the atmosphere skybox at runtime (copies the Skybox/Procedural parameters).")]
    public bool replaceSkybox = true;
    [Tooltip("Multiplies the exposure of the scene skybox (brighter, hazier sky).")]
    [Range(0.3f, 3f)] public float skyExposureMultiplier = 2.1f;
    [Tooltip("Skybox exposure multiplier at night (the moonlit sky was tuned with 1.2).")]
    [Range(0.3f, 3f)] public float nightSkyExposureMultiplier = 1.2f;
    [Tooltip("Multiplies the atmosphere thickness of the scene skybox with a high sun (more = greyer, hazier; the base skybox is 0.7).")]
    [Range(0.3f, 3f)] public float skyThicknessMultiplier = 1.0f;
    [Tooltip("Atmosphere thickness multiplier with a low sun: thicker air = golden / orange sky at dawn and dusk.")]
    [Range(0.3f, 3f)] public float sunsetThicknessMultiplier = 1.8f;
    [Tooltip("Brightness of the moonlit night sky (blue scattering of moonlight).")]
    [Range(0f, 0.5f)] public float moonSkyBrightness = 0.15f;
    public Color moonSkyTint = new Color(0.55f, 0.7f, 1f);
    [Range(0f, 10f)] public float starBrightness = 2.5f;
    [Range(0.1f, 3f)] public float moonDiscSize = 0.55f;
    [Range(0f, 10f)] public float moonDiscBrightness = 2.2f;

    [Header("Clouds lighting")]
    [Tooltip("Sunlight on the clouds (HDR multiplier of the atmosphere-filtered sun colour).")]
    public float cloudSunIntensity = 5.5f;
    [Tooltip("Moonlight on the clouds.")]
    public float cloudMoonIntensity = 0.12f;
    [Tooltip("Sky light on the clouds (multiplies the sky colour at the zenith / horizon).")]
    public float cloudAmbientIntensity = 1.0f;

    [Header("Night grading")]
    public bool nightGrading = true;
    [Tooltip("Keep near 0: the night darkness comes from the lighting (moon, ambient).")]
    [Range(-3f, 0f)] public float nightPostExposure = 0f;
    [Range(-100f, 0f)] public float nightSaturation = -40f;
    [Tooltip("White balance shifts produced colour artefacts on very dark pixels: leave at 0.")]
    [Range(-100f, 100f)] public float nightTemperature = 0f;
    public Color nightColorFilter = Color.white;

    [Header("Output")]
    [Tooltip("Enable URP dithering on the main camera: the dark night sky gradient bands badly in 8 bits without it.")]
    public bool ditherMainCamera = true;
    [Tooltip("Build the canopy density map from the terrain trees (forest haze and light shafts).")]
    public bool buildForestMap = true;

    /// <summary>0 in daylight, 1 at night (from the sun elevation).</summary>
    public float Night { get; private set; }
    /// <summary>Sun elevation in degrees (negative below the horizon).</summary>
    public float SunElevation { get; private set; }
    public AtmosphereSkyModel.Params SkyParams => skyParams;
    public Vector3 SunDirection => sunDir;
    public Vector3 MoonDirection => moonDir;
    public Vector3 SunSkyColor => sunSkyColor;
    public Vector3 MoonSky => moonSky;

    static readonly int SunDirId = Shader.PropertyToID("_AtmoSunDir");
    static readonly int SunColorId = Shader.PropertyToID("_AtmoSunColor");
    static readonly int MoonDirId = Shader.PropertyToID("_AtmoMoonDir");
    static readonly int MoonSkyId = Shader.PropertyToID("_AtmoMoonSky");
    static readonly int SkyParamsId = Shader.PropertyToID("_AtmoSkyParams");
    static readonly int SkyTintId = Shader.PropertyToID("_AtmoSkyTint");
    static readonly int GroundColorId = Shader.PropertyToID("_AtmoGroundColor");
    static readonly int NightId = Shader.PropertyToID("_AtmoNight");
    static readonly int CloudLightDirId = Shader.PropertyToID("_AtmoCloudLightDir");
    static readonly int CloudLightColorId = Shader.PropertyToID("_AtmoCloudLightColor");
    static readonly int CloudAmbientTopId = Shader.PropertyToID("_AtmoCloudAmbientTop");
    static readonly int CloudAmbientBottomId = Shader.PropertyToID("_AtmoCloudAmbientBottom");

    DayNightCycle cycle;
    Light sun;
    Light moon;
    Material originalSkybox;
    Material skyMaterial;
    AtmosphereSkyModel.Params skyParams = AtmosphereSkyModel.Params.Default;
    Vector3 sunDir = Vector3.up;
    Vector3 moonDir = Vector3.down;
    Vector3 sunSkyColor = Vector3.one;
    Vector3 moonSky = Vector3.zero;

    GameObject nightVolumeObject;
    Volume nightVolume;
    VolumeProfile nightProfile;
    ColorAdjustments nightAdjustments;
    WhiteBalance nightWhiteBalance;

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(this); return; }
        Instance = this;
    }

    void Start()
    {
        cycle = FindFirstObjectByType<DayNightCycle>();
        originalSkybox = RenderSettings.skybox;
        if (replaceSkybox) InstallSkybox();
        if (nightGrading) CreateNightVolume();
        if (ditherMainCamera) EnableCameraDithering();
        if (buildForestMap) ForestDensityMap.Build();
        LateUpdate();
    }

    static void EnableCameraDithering()
    {
        Camera cam = Camera.main;
        if (cam != null && cam.TryGetComponent(out UniversalAdditionalCameraData data))
            data.dithering = true;
    }

    void OnDestroy()
    {
        if (Instance != this) return;
        Instance = null;
        ForestDensityMap.Release();
        if (skyMaterial != null)
        {
            if (RenderSettings.skybox == skyMaterial) RenderSettings.skybox = originalSkybox;
            Destroy(skyMaterial);
        }
        if (nightVolumeObject != null) Destroy(nightVolumeObject);
        if (nightProfile != null) Destroy(nightProfile);
    }

    void InstallSkybox()
    {
        Shader shader = AtmosphereRenderFeature.Active != null ? AtmosphereRenderFeature.Active.SkyboxShader : null;
        if (shader == null) shader = Shader.Find("Claudius/Atmosphere/Skybox");
        if (shader == null || !shader.isSupported)
        {
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Ambience))
                Debug.LogWarning("[Atmosphere] Skybox shader unavailable, keeping the scene skybox.");
            return;
        }
        skyMaterial = new Material(shader) { name = "AtmosphereSkybox (runtime)" };
        RenderSettings.skybox = skyMaterial;
    }

    void CreateNightVolume()
    {
        nightProfile = ScriptableObject.CreateInstance<VolumeProfile>();
        nightProfile.name = "AtmosphereNight (runtime)";
        nightAdjustments = nightProfile.Add<ColorAdjustments>(false);
        nightWhiteBalance = nightProfile.Add<WhiteBalance>(false);

        nightVolumeObject = new GameObject("AtmosphereNightGrading");
        nightVolumeObject.transform.SetParent(transform, false);
        nightVolume = nightVolumeObject.AddComponent<Volume>();
        nightVolume.isGlobal = true;
        nightVolume.priority = 50f;
        nightVolume.weight = 0f;
        nightVolume.sharedProfile = nightProfile;
    }

    void FindLights()
    {
        if (cycle == null) cycle = FindFirstObjectByType<DayNightCycle>();
        if (cycle != null)
        {
            if (sun == null) sun = cycle.sunLight;
            if (moon == null) moon = cycle.moonLight;
        }
        if (sun == null) sun = RenderSettings.sun;
    }

    void LateUpdate()
    {
        FindLights();

        sunDir = sun != null ? -sun.transform.forward : Vector3.up;
        moonDir = moon != null ? -moon.transform.forward : -sunDir;
        SunElevation = Mathf.Asin(Mathf.Clamp(sunDir.y, -1f, 1f)) * Mathf.Rad2Deg;
        float day = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-10f, 2f, SunElevation));
        Night = 1f - day;

        Color transmittance = AtmosphereSkyModel.SunTransmittance(Mathf.Max(SunElevation, 0f));
        sunSkyColor = new Vector3(transmittance.r, transmittance.g, transmittance.b);
        moonSky = new Vector3(moonSkyTint.r, moonSkyTint.g, moonSkyTint.b) * (moonSkyBrightness * Night);

        Shader.SetGlobalVector(SunDirId, sunDir);
        Shader.SetGlobalVector(SunColorId, sunSkyColor);
        Shader.SetGlobalVector(MoonDirId, moonDir);
        Shader.SetGlobalVector(MoonSkyId, moonSky);
        AtmosphereSkyModel.Params baseParams = AtmosphereSkyModel.Params.FromMaterial(originalSkybox);
        baseParams.exposure *= Mathf.Lerp(skyExposureMultiplier, nightSkyExposureMultiplier, Night);
        float highSun = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(4f, 35f, SunElevation));
        baseParams.thickness *= Mathf.Lerp(sunsetThicknessMultiplier, skyThicknessMultiplier, highSun);
        skyParams = baseParams;
        Shader.SetGlobalVector(SkyParamsId, skyParams.ShaderSkyParams);
        Shader.SetGlobalVector(SkyTintId, skyParams.skyTintGamma);
        Shader.SetGlobalVector(GroundColorId, skyParams.groundLinear);
        Shader.SetGlobalVector(NightId, new Vector4(Night, SunElevation, 0f, 0f));

        if (skyMaterial != null)
        {
            skyMaterial.SetFloat("_StarBrightness", starBrightness);
            skyMaterial.SetFloat("_MoonSize", moonDiscSize);
            skyMaterial.SetFloat("_MoonBrightness", moonDiscBrightness);
        }

        UpdateCloudLighting();
        UpdateNightGrading();
    }

    void UpdateCloudLighting()
    {
        float moonElevation = Mathf.Asin(Mathf.Clamp(moonDir.y, -1f, 1f)) * Mathf.Rad2Deg;
        // Clouds 2 km up still catch the sun a few degrees after sunset.
        float sunOnClouds = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-6f, 1f, SunElevation));
        Vector3 sunLight = sunSkyColor * (cloudSunIntensity * sunOnClouds);
        Color moonColor = cycle != null ? cycle.moonColor : new Color(0.5f, 0.6f, 0.85f);
        float moonOnClouds = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 10f, moonElevation)) * Night;
        Vector3 moonLight = new Vector3(moonColor.r, moonColor.g, moonColor.b) * (cloudMoonIntensity * moonOnClouds);

        bool useSun = sunLight.magnitude >= moonLight.magnitude;
        Vector3 lightDir = useSun ? sunDir : moonDir;
        Vector3 light = useSun ? sunLight : moonLight;
        if (lightDir.y < 0.02f) lightDir = new Vector3(lightDir.x, 0.02f, lightDir.z).normalized;

        Vector3 zenith = AtmosphereSkyModel.Sky(Vector3.up, sunDir, Vector3.zero, moonDir, moonSky, 0f, skyParams);
        Vector3 horizon = Vector3.zero;
        for (int i = 0; i < 4; i++)
        {
            float a = i * Mathf.PI * 0.5f;
            horizon += AtmosphereSkyModel.Horizon(new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)), sunDir, Vector3.zero, moonDir, moonSky, skyParams);
        }
        horizon *= 0.25f;

        Shader.SetGlobalVector(CloudLightDirId, lightDir);
        Shader.SetGlobalVector(CloudLightColorId, light);
        Shader.SetGlobalVector(CloudAmbientTopId, (zenith * 0.6f + horizon * 0.4f) * cloudAmbientIntensity);
        Shader.SetGlobalVector(CloudAmbientBottomId, horizon * (0.45f * cloudAmbientIntensity));
    }

    void UpdateNightGrading()
    {
        if (nightVolume == null) return;
        nightVolume.weight = nightGrading ? Night : 0f;
        nightAdjustments.postExposure.Override(nightPostExposure);
        nightAdjustments.saturation.Override(nightSaturation);
        nightAdjustments.colorFilter.Override(nightColorFilter);
        nightWhiteBalance.temperature.Override(nightTemperature);
    }

    /// <summary>Colour of the horizon sky in a direction (what far terrain fades into).</summary>
    public Color HorizonColor(Vector3 direction)
    {
        Vector3 c = AtmosphereSkyModel.Horizon(direction, sunDir, sunSkyColor, moonDir, moonSky, skyParams);
        return AtmosphereSkyModel.ToColor(c);
    }
}
