using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Street lamp behaviour: the child Lights (and emissive materials) are on only
/// at night, with a smooth fade at dusk and dawn. By day, and when the camera is
/// far, the Light components are disabled (no cost). Shadows can be turned off.
/// </summary>
[DisallowMultipleComponent]
public class NightLight : MonoBehaviour
{
    static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

    [Tooltip("Seconds to fade in / out.")]
    [SerializeField] float fadeDuration = 3f;
    [Tooltip("Lights farther than this from the camera (m) are switched off.")]
    [SerializeField] float maxCameraDistance = 150f;
    [Tooltip("Realtime shadows of these lights (expensive with many lamps).")]
    [SerializeField] bool castShadows = false;
    [Tooltip("Also dims the emissive materials by day.")]
    [SerializeField] bool driveEmission = true;

    struct Emissive
    {
        public Renderer Renderer;
        public int Index;
        public Color Color;
    }

    Light[] lights;
    float[] baseIntensity;
    readonly List<Emissive> emissives = new List<Emissive>();
    MaterialPropertyBlock block;
    float level = -1f;    // -1: not applied yet
    float appliedEmission = -1f;

    /// <summary>
    /// Override set by the villagers (NPCHamlet.SetLit): true = on, false = off,
    /// null = automatic (on at night).
    /// </summary>
    public bool? ForceLit { get; set; }

    void Awake()
    {
        lights = GetComponentsInChildren<Light>(true);
        baseIntensity = new float[lights.Length];
        for (int i = 0; i < lights.Length; i++)
        {
            baseIntensity[i] = lights[i].intensity;
            if (!castShadows) lights[i].shadows = LightShadows.None;
        }
        if (driveEmission) CollectEmissives();
    }

    void CollectEmissives()
    {
        foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
        {
            Material[] mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                Material m = mats[i];
                if (m == null || !m.HasProperty(EmissionColorId) || !m.IsKeywordEnabled("_EMISSION")) continue;
                Color c = m.GetColor(EmissionColorId);
                if (c.maxColorComponent <= 0.001f) continue;
                emissives.Add(new Emissive { Renderer = r, Index = i, Color = c });
            }
        }
        if (emissives.Count > 0) block = new MaterialPropertyBlock();
    }

    /// <summary>Takes the target level at once on the next frame (after a time skip, no fade).</summary>
    public void SnapNow() { level = -1f; }

    void Update()
    {
        float target = ForceLit.HasValue ? (ForceLit.Value ? 1f : 0f) : WorldDaylight.LightsOn();
        level = level < 0f ? target : Mathf.MoveTowards(level, target, Time.deltaTime / Mathf.Max(0.01f, fadeDuration));

        bool near = true;
        Camera cam = Camera.main;
        if (cam != null) near = (cam.transform.position - transform.position).sqrMagnitude < maxCameraDistance * maxCameraDistance;

        for (int i = 0; i < lights.Length; i++)
        {
            if (lights[i] == null) continue;
            bool on = near && level > 0.01f;
            if (lights[i].enabled != on) lights[i].enabled = on;
            if (on) lights[i].intensity = baseIntensity[i] * level;
        }

        if (Mathf.Abs(level - appliedEmission) < 0.005f) return;
        appliedEmission = level;
        foreach (Emissive e in emissives)
        {
            if (e.Renderer == null) continue;
            e.Renderer.GetPropertyBlock(block, e.Index);
            block.SetColor(EmissionColorId, e.Color * level);
            e.Renderer.SetPropertyBlock(block, e.Index);
        }
    }
}
