using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Temporal lighting probe (debug): F10 starts / stops a CSV recording, 10 samples per real
/// second, of everything that drives the scene brightness (clock, sun, moon, ambient probe,
/// reflection intensity, global volume weights, point lights near the camera, timeScale).
/// "ambientMode": DayNightCycle switches the scene to Custom ambient and drives
/// RenderSettings.ambientProbe itself (with Skybox ambient + Realtime GI, Enlighten owns the
/// probe and script writes are ignored: a "Skybox" value here means that override is missing).
/// File: Application.persistentDataPath/lighting_probe_yyyyMMdd_HHmmss.csv
/// </summary>
public class LightingProbeRecorder : MonoBehaviour
{
    const KeyCode ToggleKey = KeyCode.F10;
    const float SampleInterval = 0.1f;
    const float PointLightRadius = 30f;

    static LightingProbeRecorder instance;

    StringBuilder buffer;
    string path;
    float nextSample;
    DayNightCycle cycle;
    Volume[] volumes;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Install()
    {
        if (instance != null) return;
        var go = new GameObject("LightingProbeRecorder");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<LightingProbeRecorder>();
    }

    void Update()
    {
        if (Input.GetKeyDown(ToggleKey))
        {
            if (buffer == null) Begin();
            else End();
        }
    }

    void LateUpdate()
    {
        if (buffer == null || Time.unscaledTime < nextSample) return;
        nextSample = Time.unscaledTime + SampleInterval;
        Sample();
    }

    void OnDisable() => End();

    void Begin()
    {
        path = Path.Combine(Application.persistentDataPath, $"lighting_probe_{System.DateTime.Now:yyyyMMdd_HHmmss}.csv");
        buffer = new StringBuilder();
        buffer.AppendLine("realtime,frame,timeScale,hourOfDay,sunOn,sunIntensity,sunElevation,moonOn,moonIntensity," +
                          "ambientR,ambientG,ambientB,ambientMode,reflectionIntensity,atmoNight,volumeWeights," +
                          "pointLightsNear,pointIntensitySum,dialogueOpen");
        cycle = FindFirstObjectByType<DayNightCycle>();
        volumes = FindObjectsByType<Volume>(FindObjectsSortMode.None);
        nextSample = 0f;
        Debug.Log($"[LightingProbe] Recording to {path}");
    }

    void End()
    {
        if (buffer == null) return;
        File.WriteAllText(path, buffer.ToString());
        Debug.Log($"[LightingProbe] Saved {path}");
        buffer = null;
    }

    void Sample()
    {
        var ci = CultureInfo.InvariantCulture;
        if (cycle == null) cycle = FindFirstObjectByType<DayNightCycle>();
        Light sun = cycle != null ? cycle.sunLight : RenderSettings.sun;
        Light moon = cycle != null ? cycle.moonLight : null;

        SphericalHarmonicsL2 sh = RenderSettings.ambientProbe;

        var weights = new StringBuilder();
        foreach (Volume v in volumes)
            if (v != null && v.isGlobal) weights.Append(v.name).Append('=').Append(v.weight.ToString("0.00", ci)).Append(';');

        int near = 0;
        float sum = 0f;
        Camera cam = Camera.main;
        if (cam != null)
        {
            foreach (Light l in FindObjectsByType<Light>(FindObjectsSortMode.None))
            {
                if (!l.isActiveAndEnabled || l.type == LightType.Directional) continue;
                if ((l.transform.position - cam.transform.position).sqrMagnitude > PointLightRadius * PointLightRadius) continue;
                near++;
                sum += l.intensity;
            }
        }

        bool dialogue = UnifiedUIManager.Instance != null && UnifiedUIManager.Instance.IsBlockingGameplay();
        float hour = GameClock.Instance != null ? GameClock.Instance.HourOfDay : -1f;
        float night = AtmosphereController.Instance != null ? AtmosphereController.Instance.Night : -1f;

        buffer.Append(Time.realtimeSinceStartup.ToString("0.000", ci)).Append(',')
              .Append(Time.frameCount).Append(',')
              .Append(Time.timeScale.ToString("0.##", ci)).Append(',')
              .Append(hour.ToString("0.0000", ci)).Append(',')
              .Append(sun != null && sun.isActiveAndEnabled ? 1 : 0).Append(',')
              .Append(sun != null ? sun.intensity.ToString("0.0000", ci) : "").Append(',')
              .Append(sun != null ? (Mathf.Asin(Mathf.Clamp(-sun.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg).ToString("0.00", ci) : "").Append(',')
              .Append(moon != null && moon.isActiveAndEnabled ? 1 : 0).Append(',')
              .Append(moon != null ? moon.intensity.ToString("0.0000", ci) : "").Append(',')
              .Append(sh[0, 0].ToString("0.00000", ci)).Append(',')
              .Append(sh[1, 0].ToString("0.00000", ci)).Append(',')
              .Append(sh[2, 0].ToString("0.00000", ci)).Append(',')
              .Append(RenderSettings.ambientMode).Append(',')
              .Append(RenderSettings.reflectionIntensity.ToString("0.000", ci)).Append(',')
              .Append(night.ToString("0.000", ci)).Append(',')
              .Append(weights).Append(',')
              .Append(near).Append(',')
              .Append(sum.ToString("0.00", ci)).Append(',')
              .Append(dialogue ? 1 : 0).AppendLine();
    }
}
