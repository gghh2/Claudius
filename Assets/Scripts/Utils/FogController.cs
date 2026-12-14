using UnityEngine;

/// <summary>
/// Brouillard de la scene.
///
/// Mode « perspective atmospherique » (par defaut) : comme sur Terre, plus un
/// objet est loin, plus il palit vers la couleur du ciel derriere lui.
/// - Avec l'AtmosphereRenderFeature (URP) : brouillard de hauteur calcule en
///   plein ecran (plus dense dans les vallees, plus leger sur les sommets),
///   dont la couleur est EXACTEMENT celle du ciel dans chaque direction (meme
///   modele que la skybox) : le relief lointain se fond dans l'horizon a toute
///   heure. Le brouillard integre d'Unity est alors coupe.
/// - Sans la feature (repli) : brouillard integre exponentiel, couleur = ciel a
///   l'horizon dans la direction de la camera.
/// Ajoute aussi l'<see cref="AtmosphereController"/> (ciel, nuages, nuit) s'il manque.
///
/// Mode manuel : anciens reglages (lineaire / exponentiel, couleur fixe).
/// </summary>
public class FogController : MonoBehaviour
{
    [Header("Fog Settings")]
    public bool enableFog = true;

    [Header("Perspective atmospherique (recommande)")]
    [Tooltip("Brouillard realiste qui se fond dans l'horizon du ciel. Decoche = reglages manuels ci-dessous.")]
    public bool aerialPerspective = true;
    [Tooltip("Repli sans AtmosphereRenderFeature : distance (m) a laquelle un objet est a moitie noye.")]
    [Min(10f)] public float halfVisibilityDistance = 500f;
    [Tooltip("Repli : la nuit, la visibilite baisse (multiplicateur de la distance a mi-visibilite).")]
    [Range(0.2f, 1f)] public float nightVisibilityFactor = 0.6f;
    [Tooltip("Repli si aucun AtmosphereController : couleur de l'horizon selon la hauteur du soleil.")]
    public Gradient horizonColorBySun = DefaultHorizonGradient();
    [Tooltip("Distance de vue de la camera principale (m) sans la feature. 0 = ne pas toucher.")]
    [Min(0f)] public float cameraFarClip = 2000f;

    [Header("Brouillard de hauteur (AtmosphereRenderFeature)")]
    [Tooltip("Distance (m) a laquelle un objet est a moitie voile, au niveau de la mer.")]
    // Renamed from groundHalfVisibility: the scene had serialized the old, too dense 1700 m.
    [Min(50f)] public float aerialHalfVisibility = 3000f;
    [Tooltip("Epaisseur (m) de la couche de brume : la densite est divisee par e tous les N metres d'altitude.")]
    // Renamed from fogHeightFalloff (the scene had serialized 420 m).
    [Min(10f)] public float aerialHeightFalloff = 650f;
    [Tooltip("Altitude (m) de reference du brouillard (niveau de la mer).")]
    public float fogBaseHeight = 0f;
    [Tooltip("La nuit : multiplicateur de la distance de visibilite (1 = comme le jour).")]
    [Range(0.3f, 1.5f)] public float nightFogVisibility = 0.9f;
    [Tooltip("Distance de vue (m) quand le brouillard atmospherique tourne (le relief lointain se fond avant d'etre coupe).")]
    [Min(500f)] public float atmosphereFarClip = 4000f;
    [Tooltip("Debut du fondu force vers l'horizon, en fraction de la distance de vue.")]
    [Range(0.3f, 0.98f)] public float farFadeStart = 0.72f;

    [Header("Manuel : mode")]
    public FogMode fogMode = FogMode.Linear;

    [Header("Manuel : Linear Fog")]
    public float linearFogStart = 20f;
    public float linearFogEnd = 80f;

    [Header("Manuel : Exponential Fog")]
    [Range(0.001f, 0.1f)]
    public float fogDensity = 0.02f;

    [Header("Color")]
    public Color fogColor = new Color(0.7f, 0.8f, 0.9f, 1f);

    const float NightElevation = -15f;  // soleil sous l'horizon : nuit noire
    const float DayElevation = 40f;     // soleil haut : plein jour

    static readonly int FogParamsId = Shader.PropertyToID("_AtmoFogParams");
    static readonly int FogFarId = Shader.PropertyToID("_AtmoFogFar");

    Light sun;

    void Start()
    {
        EnsureDefaultGradient();
        if (aerialPerspective && GetComponent<AtmosphereController>() == null && AtmosphereController.Instance == null)
            gameObject.AddComponent<AtmosphereController>();
        ApplyFogSettings();
    }

    void Update()
    {
        if (enableFog && aerialPerspective) UpdateAerialFog();
    }

    void OnDisable()
    {
        Shader.SetGlobalVector(FogParamsId, Vector4.zero);
    }

    /// <summary>True when the URP atmosphere pass rendered recently (custom fog active).</summary>
    static bool CustomFogRunning => Time.frameCount - AtmosphereRenderFeature.LastRenderedFrame <= 2;

    void ApplyFogSettings()
    {
        RenderSettings.fog = enableFog;
        if (!enableFog)
        {
            Shader.SetGlobalVector(FogParamsId, Vector4.zero);
            return;
        }

        if (aerialPerspective)
        {
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            UpdateAerialFog();
            return;
        }

        Shader.SetGlobalVector(FogParamsId, Vector4.zero);
        RenderSettings.fogMode = fogMode;
        RenderSettings.fogColor = fogColor;
        if (fogMode == FogMode.Linear)
        {
            RenderSettings.fogStartDistance = linearFogStart;
            RenderSettings.fogEndDistance = linearFogEnd;
        }
        else
        {
            RenderSettings.fogDensity = fogDensity;
        }
    }

    void UpdateAerialFog()
    {
        // Underwater (or any other system) owns the fog for now.
        if (AtmosphereController.FogSuspended) return;

        float daylight = Daylight();
        Camera main = Camera.main;
        AtmosphereController atmosphere = AtmosphereController.HasActive ? AtmosphereController.Instance : null;

        Color horizon;
        if (atmosphere != null)
        {
            Vector3 forward = main != null ? main.transform.forward : Vector3.forward;
            horizon = atmosphere.HorizonColor(forward);
        }
        else
        {
            horizon = horizonColorBySun.Evaluate(daylight);
        }
        // Other systems (morning mist...) read the fog colour even when the custom fog runs.
        RenderSettings.fogColor = horizon;

        if (atmosphere != null && CustomFogRunning)
        {
            RenderSettings.fog = false;
            float night = atmosphere.Night;
            float visibility = aerialHalfVisibility * Mathf.Lerp(1f, nightFogVisibility, night);
            Shader.SetGlobalVector(FogParamsId, new Vector4(Mathf.Log(2f) / visibility, 1f / aerialHeightFalloff, fogBaseHeight, 1f));

            float far = atmosphereFarClip;
            if (main != null)
            {
                main.farClipPlane = far;
                far = main.farClipPlane;
            }
            Shader.SetGlobalVector(FogFarId, new Vector4(far * farFadeStart, far * 0.985f, 1f, 0f));
            return;
        }

        // Fallback: Unity built-in fog.
        Shader.SetGlobalVector(FogParamsId, Vector4.zero);
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        if (main != null && cameraFarClip > 0f) main.farClipPlane = cameraFarClip;
        // ExponentialSquared : f = exp(-(d*z)^2) ; f = 0.5 a z = distance de mi-visibilite.
        float fallbackVisibility = halfVisibilityDistance * Mathf.Lerp(nightVisibilityFactor, 1f, daylight);
        RenderSettings.fogDensity = Mathf.Sqrt(Mathf.Log(2f)) / fallbackVisibility;
    }

    /// <summary>0 = nuit noire, 1 = plein jour, d'apres la hauteur du soleil.</summary>
    float Daylight()
    {
        if (sun == null) sun = FindSun();
        if (sun == null) return 1f;
        float elevation = Mathf.Asin(Mathf.Clamp(-sun.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
        return Mathf.InverseLerp(NightElevation, DayElevation, elevation);
    }

    static Light FindSun()
    {
        if (RenderSettings.sun != null) return RenderSettings.sun;
        foreach (Light l in FindObjectsByType<Light>(FindObjectsSortMode.None))
            if (l.type == LightType.Directional && l.name != "MoonLight") return l;
        return null;
    }

    void EnsureDefaultGradient()
    {
        if (horizonColorBySun == null) horizonColorBySun = DefaultHorizonGradient();
    }

    static Gradient DefaultHorizonGradient()
    {
        var gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(0.015f, 0.02f, 0.04f), 0f),   // nuit
                new GradientColorKey(new Color(0.10f, 0.11f, 0.17f), 0.22f), // fin du crepuscule
                new GradientColorKey(new Color(0.62f, 0.48f, 0.40f), 0.30f), // soleil a l'horizon
                new GradientColorKey(new Color(0.66f, 0.71f, 0.78f), 0.55f), // matinee
                new GradientColorKey(new Color(0.70f, 0.77f, 0.86f), 1f),    // plein jour
            },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
        return gradient;
    }

    void OnValidate()
    {
        if (Application.isPlaying)
        {
            EnsureDefaultGradient();
            ApplyFogSettings();
        }
    }
}
