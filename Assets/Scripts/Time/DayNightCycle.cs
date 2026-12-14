using UnityEngine;

/// <summary>
/// Cycle jour/nuit visuel : oriente le soleil, ajuste sa couleur et son
/// intensité, gère une lune nocturne, teinte la skybox. Adapté depuis le
/// TimeManager du projet Kingdoms (HDRP) pour URP — la principale différence
/// est l'échelle d'intensité des Light (Lux HDRP ≫ valeurs URP).
///
/// Source de vérité du temps : <see cref="GameClock"/>. Ce composant n'avance
/// pas son propre temps — il lit l'heure courante et applique le visuel.
/// </summary>
public class DayNightCycle : MonoBehaviour
{
    [Header("Sun")]
    [Tooltip("La Directional Light qui sert de soleil. Auto-trouvée si null.")]
    public Light sunLight;
    [Tooltip("Couleur du soleil au fil de la journée (0 = minuit, 0.5 = midi, 1 = minuit).")]
    public Gradient lightColorGradient;
    [Tooltip("Courbe d'intensité (URP : valeurs typiques 0-2.5).")]
    public AnimationCurve lightIntensityCurve;
    [Tooltip("Intensité maximale (midi). URP : 1.5-2.5 selon le rendu voulu.")]
    public float maxLightIntensity = 1.8f;
    [Tooltip("Intensité minimale (cœur de nuit). URP : 0.05-0.15.")]
    public float minNightIntensity = 0.08f;

    [Header("Moon")]
    [Tooltip("Light optionnelle pour la lune. Auto-créée si null.")]
    public Light moonLight;
    [Tooltip("Couleur de la lumière lunaire (bleu froid).")]
    public Color moonColor = new Color(0.5f, 0.6f, 0.85f, 1f);
    [Tooltip("Intensité max de la lune au cœur de nuit (URP : 0.15-0.4).")]
    public float moonMaxIntensity = 0.25f;

    [Header("Skybox")]
    [Tooltip("Matériau de skybox dont on tinte _Tint (optionnel — peut casser " +
        "un skybox HDRI sans propriété _Tint, dans ce cas laisser null).")]
    public Material skyboxMaterial;
    public Gradient skyColorGradient;
    [Tooltip("Nom de la propriété de teinte sur le matériau (varie selon shader).")]
    public string skyboxTintProperty = "_Tint";

    [Header("Ambient (nuit plus sombre)")]
    [Tooltip("Lumiere ambiante en pleine nuit, en fraction de celle du jour " +
        "(sonde d'ambiance mise a l'echelle). L'ambiance vient du skybox et n'est pas " +
        "recalculee quand il s'assombrit : sans ce reglage le sol reste eclaire la nuit.")]
    [Range(0f, 1f)] public float nightAmbientFactor = 0.12f;
    [Tooltip("Reflets de l'environnement en pleine nuit, en fraction de ceux du jour.")]
    [Range(0f, 1f)] public float nightReflectionFactor = 0.1f;

    [Tooltip("Nuit eclairee par la lune : ambiance plate bleutee au lieu de la sonde du jour assombrie.")]
    public bool moonlitAmbient = true;
    [Tooltip("Lumiere ambiante en pleine nuit (bleu sombre, desature).")]
    public Color nightAmbientColor = new Color(0.045f, 0.055f, 0.085f);
    [Tooltip("Multiplies nightAmbientColor in deep night only (weighted by darkness^4, so the " +
        "dusk keeps its darker look). Under a dense canopy the moon does not reach the ground: this " +
        "ambient is then the only light, enough to read silhouettes and the ground a few metres away.")]
    [Min(1f)] public float deepNightAmbientGain = 7f;

    [Tooltip("Switch the scene to Custom ambient at start so this component drives " +
        "RenderSettings.ambientProbe. With Skybox ambient + Realtime GI, Enlighten owns the probe and " +
        "script writes are ignored. Enlighten stays active for the indirect light either way.")]
    public bool driveAmbientProbe = true;

    [Header("Lumiere physique")]
    [Tooltip("Couleur du soleil filtree par l'atmosphere (blanc a midi, dore puis rouge pres de " +
        "l'horizon) ; multiplie le gradient de couleur. Le soleil s'eteint sous l'horizon et la " +
        "lune devient la lumiere principale (avec ombres).")]
    public bool physicalSunLight = true;
    [Tooltip("Ombres de la lune (lumiere principale la nuit).")]
    public LightShadows moonShadows = LightShadows.Soft;
    [Range(0f, 1f)] public float moonShadowStrength = 0.75f;
    [Tooltip("Multiplie moonMaxIntensity en mode physique (la lune remplace le soleil comme lumiere principale).")]
    [Min(0f)] public float moonlightMultiplier = 4f;
    [Tooltip("Multiplies the sun intensity in physical mode (scene value of maxLightIntensity kept).")]
    [Min(0f)] public float physicalSunIntensityScale = 1.28f;
    [Tooltip("Warm tint of the high sun (warm key light against the cool sky fill).")]
    public Color highSunWarmth = new Color(1f, 0.94f, 0.84f);
    [Tooltip("Scales the daytime ambient (sky) light: lower = stronger warm-key / cool-fill separation.")]
    [Range(0f, 2f)] public float dayAmbientScale = 1.0f;

    UnityEngine.Rendering.SphericalHarmonicsL2 dayAmbientProbe;
    float dayReflectionIntensity = 1f;

    [Header("Sun Rotation")]
    [Tooltip("Angle Y du soleil (azimut). -90 (= 270) fait orbiter le soleil " +
        "dans le plan Est-Ouest (+X = Est, -X = Ouest), donc le lever a lieu sur " +
        "+X et le coucher sur -X. Ajuste si la convention du terrain diffère.")]
    public float sunYAngle = -90f;
    [Tooltip("Tilt of the sun / moon arc around the sunrise-sunset axis (deg). 0 = the sun passes " +
        "through the zenith (flat noon light); 25 = noon elevation 65 deg. Sunrise and sunset times are unchanged.")]
    [Range(0f, 60f)] public float arcTilt = 25f;

    [Header("Cycle horaire")]
    [Range(0f, 23f)] [Tooltip("Heure du lever de soleil (le soleil franchit l'horizon).")]
    public float sunriseHour = 6f;
    [Range(0f, 23f)] [Tooltip("Heure du coucher de soleil (le soleil retombe sous l'horizon).")]
    public float sunsetHour = 18f;

    /// <summary>
    /// 1 en plein jour, 0 au coeur de la nuit, transition douce au lever et au
    /// coucher (meme courbe que l'ambiance). Lu par les lampes et feux de camp.
    /// </summary>
    public float DaylightAmount { get; private set; } = 1f;

    public bool IsDaytime
    {
        get
        {
            if (GameClock.Instance == null) return true;
            float h = GameClock.Instance.HourOfDay;
            return h >= sunriseHour && h < sunsetHour;
        }
    }

    /// <summary>
    /// Calcule la phase normalisée (0..1) du cycle solaire selon les heures
    /// configurées : 0/1 = minuit, 0.25 = lever, 0.5 = midi, 0.75 = coucher.
    /// Le lever/coucher se placent EXACTEMENT à sunriseHour/sunsetHour, le
    /// gradient/courbe gardent leur sémantique (lever orange, midi blanc...).
    /// </summary>
    float ComputePhase(float hour)
    {
        float dayLen = Mathf.Max(0.01f, sunsetHour - sunriseHour);
        float nightLen = Mathf.Max(0.01f, 24f - dayLen);

        if (hour >= sunriseHour && hour < sunsetHour)
        {
            // Demi-jour : lever 0.25 -> coucher 0.75.
            float t = (hour - sunriseHour) / dayLen;
            return 0.25f + t * 0.5f;
        }
        else
        {
            // Demi-nuit : coucher 0.75 -> lever (suivant) 1.25 ≡ 0.25.
            float hAdj = hour < sunriseHour ? hour + 24f : hour;
            float t = (hAdj - sunsetHour) / nightLen;
            float phase = 0.75f + t * 0.5f;
            return phase >= 1f ? phase - 1f : phase;
        }
    }

    void Start()
    {
        if (sunLight == null) sunLight = FindMainDirectionalLight();
        if (moonLight == null) moonLight = CreateMoonLight();
        InitializeDefaultGradients();
        // Read the sky probe BEFORE switching to Custom: it is the daytime reference the cycle scales.
        dayAmbientProbe = RenderSettings.ambientProbe * dayAmbientScale;
        dayReflectionIntensity = RenderSettings.reflectionIntensity;
        // RenderSettings belong to the active scene: no restore needed, the next scene brings its own
        // (and leaving Play mode reloads the scene settings in the editor).
        if (driveAmbientProbe)
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Custom;
    }

    void Update()
    {
        if (GameClock.Instance == null) return;
        ApplyLighting();
    }

    /// <summary>
    /// Applies the current hour now (after a time skip: <see cref="DaylightAmount"/>, hence
    /// <see cref="WorldDaylight.Night"/>, must be right before the NPCs read it).
    /// </summary>
    public void ApplyNow()
    {
        if (GameClock.Instance != null) ApplyLighting();
    }

    void ApplyLighting()
    {
        // Phase = avancement du soleil 0..1 selon sunriseHour/sunsetHour
        // (0.25 = lever, 0.5 = midi, 0.75 = coucher). Permet de tordre la
        // courbe d'heures sans modifier le gradient/courbe d'intensité.
        float hour = GameClock.Instance.HourOfDay;
        float t = ComputePhase(hour);

        if (sunLight != null)
        {
            // Soleil : 0 = minuit (orienté vers le bas), 0.25 = lever, 0.5 = zénith.
            float sunRot = t * 360f - 90f;
            sunLight.transform.rotation = ArcRotation(sunRot);

            if (physicalSunLight)
            {
                ApplyPhysicalSun(t);
            }
            else
            {
                if (lightColorGradient != null)
                    sunLight.color = lightColorGradient.Evaluate(t);

                if (lightIntensityCurve != null)
                {
                    float v = lightIntensityCurve.Evaluate(t) * maxLightIntensity;
                    sunLight.intensity = Mathf.Max(v, minNightIntensity);
                }
            }
        }

        UpdateMoon(t);
        UpdateSkybox(t);
        UpdateAmbient(t);
    }

    /// <summary>
    /// 1 de l'aube au crepuscule, 0 au coeur de la nuit, transition douce
    /// autour du lever (phase 0.25) et du coucher (0.75).
    /// </summary>
    static float Daylight(float t)
    {
        const float twilight = 0.06f; // ~1 h 30 de transition de part et d'autre
        float rise = Mathf.InverseLerp(0.25f - twilight, 0.25f + twilight, t);
        float set = Mathf.InverseLerp(0.75f + twilight, 0.75f - twilight, t);
        float d = Mathf.Min(rise, set);
        return d * d * (3f - 2f * d);
    }

    void UpdateAmbient(float t)
    {
        float daylight = Daylight(t);
        DaylightAmount = daylight;
        // La sonde d'ambiance (calculee depuis le skybox de jour) est mise a
        // l'echelle directement : effet immediat, sans recalcul d'eclairage.
        if (moonlitAmbient)
        {
            var night = new UnityEngine.Rendering.SphericalHarmonicsL2();
            float darkness = 1f - daylight;
            darkness *= darkness; // ^4 below: almost no boost at dusk, full boost in deep night
            night.AddAmbientLight(nightAmbientColor * Mathf.Lerp(1f, deepNightAmbientGain, darkness * darkness));
            RenderSettings.ambientProbe = dayAmbientProbe * daylight + night * (1f - daylight);
        }
        else
        {
            RenderSettings.ambientProbe = dayAmbientProbe * Mathf.Lerp(nightAmbientFactor, 1f, daylight);
        }
        RenderSettings.reflectionIntensity = dayReflectionIntensity * Mathf.Lerp(nightReflectionFactor, 1f, daylight);
    }

    void UpdateMoon(float t)
    {
        if (moonLight == null) return;

        if (physicalSunLight)
        {
            UpdatePhysicalMoon(t);
            return;
        }

        bool night = !IsDaytime;
        moonLight.enabled = night;
        if (!night) return;

        // Lune : phase décalée d'une demi-période (coucher du soleil = lever
        // de la lune). On réutilise la phase t et on ajoute 0.5 pour avoir
        // le soleil et la lune opposés. La rotation X suit la même mécanique
        // que le soleil (t*360 - 90 → -90 à minuit, 90 au zénith).
        float moonPhase = (t + 0.5f) % 1f;
        float moonRot = moonPhase * 360f - 90f;
        moonLight.transform.rotation = ArcRotation(moonRot);

        // Intensité : maximale à minuit (phase 0/1), atténuée aux bords de la nuit.
        // Phase = 0.75 (coucher) → 0% ; 0 ou 1 (minuit) → 100% ; 0.25 (lever) → 0%.
        float distFromMidnight = Mathf.Min(t, 1f - t); // 0 à minuit, 0.5 à midi
        float nightProgress = Mathf.Clamp01(1f - distFromMidnight * 4f); // [0, 0.25] → [1, 0]
        moonLight.intensity = Mathf.Lerp(moonMaxIntensity * 0.25f, moonMaxIntensity, nightProgress);
        moonLight.color = moonColor;
    }

    /// <summary>Light rotation on the (tilted) daily arc; arcAngle 0 = horizon at sunrise, 90 = top of the arc.</summary>
    Quaternion ArcRotation(float arcAngle) =>
        Quaternion.Euler(0f, sunYAngle, 0f) * Quaternion.Euler(0f, 0f, arcTilt) * Quaternion.Euler(arcAngle, 0f, 0f);

    static float Elevation(Light light) =>
        Mathf.Asin(Mathf.Clamp(-light.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;

    static float SmoothRange(float from, float to, float value) =>
        Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, value));

    /// <summary>
    /// Sun filtered by the atmosphere: golden then red near the horizon, off
    /// below it (it no longer lights the scene from under the ground at night).
    /// </summary>
    void ApplyPhysicalSun(float t)
    {
        float elevation = Elevation(sunLight);
        Color baseColor = lightColorGradient != null ? lightColorGradient.Evaluate(t) : Color.white;
        Color tint = AtmosphereSkyModel.SunTransmittance(elevation);
        Color c = baseColor * tint * Color.Lerp(Color.white, highSunWarmth, SmoothRange(15f, 55f, elevation));
        c.a = 1f;
        sunLight.color = c;

        float curve = lightIntensityCurve != null ? lightIntensityCurve.Evaluate(t) : 1f;
        float intensity = curve * maxLightIntensity * physicalSunIntensityScale * SmoothRange(-1f, 3f, elevation);
        sunLight.intensity = intensity;
        // Disabled below the horizon: URP then picks the moon as the main light.
        sunLight.enabled = intensity > 0.001f;
    }

    /// <summary>Moon opposite the sun, main light (with shadows) once the sun has set.</summary>
    void UpdatePhysicalMoon(float t)
    {
        float moonPhase = (t + 0.5f) % 1f;
        moonLight.transform.rotation = ArcRotation(moonPhase * 360f - 90f);

        float sunElevation = sunLight != null ? Elevation(sunLight) : -90f;
        // Cross-fade with the sun (same curve as ApplyPhysicalSun): the moonlit night is brighter
        // than late dusk, so a gap between sunset and moonrise read as a dip then a rise of the
        // light (very visible in dialogue, where the clock keeps running at 1 game minute/s).
        float intensity = moonMaxIntensity * moonlightMultiplier
            * SmoothRange(-3f, 4f, Elevation(moonLight))
            * (1f - SmoothRange(-1f, 3f, sunElevation));
        moonLight.intensity = intensity;
        moonLight.color = moonColor;
        moonLight.shadows = moonShadows;
        moonLight.shadowStrength = moonShadowStrength;
        moonLight.enabled = intensity > 0.001f;
    }

    void UpdateSkybox(float t)
    {
        if (skyboxMaterial == null || skyColorGradient == null) return;
        if (!skyboxMaterial.HasProperty(skyboxTintProperty)) return;
        skyboxMaterial.SetColor(skyboxTintProperty, skyColorGradient.Evaluate(t));
    }

    Light FindMainDirectionalLight()
    {
        foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None))
        {
            if (l.type == LightType.Directional && l.name != "MoonLight")
                return l;
        }
        return null;
    }

    Light CreateMoonLight()
    {
        // Réutilise une MoonLight existante si présente en scène.
        foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None))
        {
            if (l.name == "MoonLight") return l;
        }

        GameObject go = new GameObject("MoonLight");
        go.transform.SetParent(transform);
        Light moon = go.AddComponent<Light>();
        moon.type = LightType.Directional;
        moon.color = moonColor;
        moon.intensity = 0f;
        moon.shadows = LightShadows.None;
        moon.transform.rotation = Quaternion.Euler(90f, sunYAngle, 0f);
        return moon;
    }

    void InitializeDefaultGradients()
    {
        if (lightColorGradient == null || lightColorGradient.colorKeys.Length == 0)
        {
            lightColorGradient = new Gradient();
            var c = new GradientColorKey[5];
            c[0] = new GradientColorKey(new Color(0.30f, 0.30f, 0.50f), 0f);   // Minuit
            c[1] = new GradientColorKey(new Color(1.00f, 0.60f, 0.40f), 0.25f); // Aube
            c[2] = new GradientColorKey(new Color(1.00f, 0.96f, 0.90f), 0.5f);  // Midi
            c[3] = new GradientColorKey(new Color(1.00f, 0.50f, 0.30f), 0.75f); // Crépuscule
            c[4] = new GradientColorKey(new Color(0.30f, 0.30f, 0.50f), 1f);    // Retour minuit
            var a = new GradientAlphaKey[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) };
            lightColorGradient.SetKeys(c, a);
        }

        if (lightIntensityCurve == null || lightIntensityCurve.length == 0)
        {
            // Valeurs adaptées URP : pic à 1 (multiplié par maxLightIntensity).
            lightIntensityCurve = new AnimationCurve();
            lightIntensityCurve.AddKey(0f, 0.05f);   // Minuit
            lightIntensityCurve.AddKey(0.25f, 0.6f); // Aube
            lightIntensityCurve.AddKey(0.5f, 1.0f);  // Midi
            lightIntensityCurve.AddKey(0.75f, 0.6f); // Crépuscule
            lightIntensityCurve.AddKey(1f, 0.05f);   // Minuit
        }

        if (skyColorGradient == null || skyColorGradient.colorKeys.Length == 0)
        {
            skyColorGradient = new Gradient();
            var c = new GradientColorKey[4];
            c[0] = new GradientColorKey(new Color(0.10f, 0.10f, 0.20f), 0f);
            c[1] = new GradientColorKey(new Color(0.80f, 0.50f, 0.30f), 0.25f);
            c[2] = new GradientColorKey(new Color(0.50f, 0.70f, 1.00f), 0.5f);
            c[3] = new GradientColorKey(new Color(0.90f, 0.40f, 0.20f), 0.75f);
            var a = new GradientAlphaKey[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) };
            skyColorGradient.SetKeys(c, a);
        }
    }
}
