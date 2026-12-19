using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Is the main light (sun, or moon at night) hidden by the distant relief, seen from the camera?
/// The URP shadow maps stop at the shadow distance (~80 m): mountains a few km away cast no shadow,
/// so the water kept its sun glitter while the sun was still behind them (BUG-20261218-111624).
///
/// Twice a second, walks the terrain heights (all active tiles) from the camera towards the light
/// azimuth, keeps the highest horizon angle, and compares it with the light elevation. The result is
/// faded over ~2 s and pushed as the global shader float <c>_SunHorizonVisibility</c> (0..1),
/// which WaterURP multiplies into its sun specular.
///
/// Created at runtime (no scene change). Purely local visual: no shared state (multiplayer-safe).
/// </summary>
[DefaultExecutionOrder(100)] // after DayNightCycle has rotated the lights
public class SunHorizonVisibility : MonoBehaviour
{
    public static readonly int VisibilityId = Shader.PropertyToID("_SunHorizonVisibility");

    const float SampleInterval = 0.5f;   // s between two horizon tests
    const float FadeSeconds = 2f;        // full 0 <-> 1 transition
    const float MaxDistance = 4500f;     // world is ~3000 m wide (center + 8 tiles)
    const float MinStep = 6f;            // m, near the camera
    const float StepGrowth = 0.015f;     // step = max(MinStep, distance * growth)
    const float FadeBelowDeg = 0.4f;     // light this far below the ridge line: fully hidden
    const float FadeAboveDeg = 1.2f;     // light this far above the ridge line: fully visible
    const float SnapAngleDeg = 3f;       // light jumped (time skip): no fade

    static SunHorizonVisibility instance;

    readonly List<Terrain> terrains = new List<Terrain>();
    DayNightCycle cycle;
    Camera cam;
    float nextSample;
    float target = 1f;
    float current = 1f;
    Vector3 lastLightDir;
    bool hasSample;

    /// <summary>Current (faded) visibility of the main light over the distant relief, 0..1.</summary>
    public static float Current => instance != null ? instance.current : 1f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Bootstrap()
    {
        Shader.SetGlobalFloat(VisibilityId, 1f);
        if (instance != null) return;
        var go = new GameObject("SunHorizonVisibility");
        go.hideFlags = HideFlags.DontSave;
        DontDestroyOnLoad(go);
        instance = go.AddComponent<SunHorizonVisibility>();
    }

#if UNITY_EDITOR
    [UnityEditor.InitializeOnLoadMethod]
    static void EditorInit() => Shader.SetGlobalFloat(VisibilityId, 1f);
#endif

    void OnDisable() => Shader.SetGlobalFloat(VisibilityId, 1f);

    void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    void Update()
    {
        if (Time.unscaledTime >= nextSample)
        {
            nextSample = Time.unscaledTime + SampleInterval;
            Sample();
        }

        float before = current;
        current = Mathf.MoveTowards(current, target, Time.unscaledDeltaTime / FadeSeconds);
        if (!hasSample || current != before) Shader.SetGlobalFloat(VisibilityId, current);
    }

    void Sample()
    {
        Light light = FindMainLight();
        if (cam == null || !cam.isActiveAndEnabled) cam = Camera.main;
        if (light == null || cam == null)
        {
            target = 1f;
            return;
        }

        Vector3 toLight = -light.transform.forward;
        target = ComputeVisibility(cam.transform.position, toLight);

        // First sample, or the light jumped (sleep, time skip, load): apply at once.
        if (!hasSample || Vector3.Angle(toLight, lastLightDir) > SnapAngleDeg)
        {
            current = target;
            Shader.SetGlobalFloat(VisibilityId, current);
        }
        lastLightDir = toLight;
        hasSample = true;
    }

    /// <summary>The directional light URP uses as main light: the sun by day, the moon at night.</summary>
    Light FindMainLight()
    {
        if (cycle == null) cycle = FindFirstObjectByType<DayNightCycle>();
        if (cycle != null)
        {
            Light sun = cycle.sunLight, moon = cycle.moonLight;
            bool sunOn = sun != null && sun.isActiveAndEnabled && sun.intensity > 0f;
            bool moonOn = moon != null && moon.isActiveAndEnabled && moon.intensity > 0f;
            if (sunOn && moonOn) return sun.intensity >= moon.intensity ? sun : moon;
            if (sunOn) return sun;
            if (moonOn) return moon;
        }
        Light fallback = RenderSettings.sun;
        return fallback != null && fallback.isActiveAndEnabled ? fallback : null;
    }

    /// <summary>1 = light above the terrain ridge line in its azimuth, 0 = hidden behind it.</summary>
    float ComputeVisibility(Vector3 origin, Vector3 toLight)
    {
        Vector2 azimuth = new Vector2(toLight.x, toLight.z);
        if (azimuth.sqrMagnitude < 1e-4f) return 1f; // light at the zenith
        azimuth.Normalize();
        float lightElevation = Mathf.Asin(Mathf.Clamp(toLight.y, -1f, 1f)) * Mathf.Rad2Deg;

        Terrain.GetActiveTerrains(terrains);
        if (terrains.Count == 0) return 1f;

        float ridgeTan = float.NegativeInfinity;
        for (float d = MinStep; d <= MaxDistance; d += Mathf.Max(MinStep, d * StepGrowth))
        {
            float x = origin.x + azimuth.x * d, z = origin.z + azimuth.y * d;
            if (!TrySampleHeight(x, z, out float h)) continue;
            float tan = (h - origin.y) / d;
            if (tan > ridgeTan) ridgeTan = tan;
        }
        if (float.IsNegativeInfinity(ridgeTan)) return 1f;

        float ridgeElevation = Mathf.Atan(ridgeTan) * Mathf.Rad2Deg;
        float margin = lightElevation - ridgeElevation;
        return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-FadeBelowDeg, FadeAboveDeg, margin));
    }

    bool TrySampleHeight(float x, float z, out float height)
    {
        for (int i = 0; i < terrains.Count; i++)
        {
            Terrain t = terrains[i];
            if (t == null || t.terrainData == null) continue;
            Vector3 p = t.GetPosition();
            Vector3 size = t.terrainData.size;
            if (x < p.x || z < p.z || x > p.x + size.x || z > p.z + size.z) continue;
            height = t.SampleHeight(new Vector3(x, 0f, z)) + p.y;
            return true;
        }
        height = 0f;
        return false;
    }
}
