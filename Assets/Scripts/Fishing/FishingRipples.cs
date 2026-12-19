using UnityEngine;

/// <summary>
/// Rings on the water round the bobber (BUG-20261215-220502): when it lands, when a fish nibbles or bites,
/// and a faint one now and then while it rocks. A few thin circles (LineRenderer, URP Particles/Unlit,
/// alpha blended) that widen and fade, one after another. No asset, no particle system: cheap, and
/// nothing left behind (each ring destroys itself).
/// </summary>
public class FishingRipples : MonoBehaviour
{
    const int Segments = 40;
    const float Lifetime = 1.6f;
    const float StartRadius = 0.06f;
    const float Spacing = 0.28f;   // seconds between the rings of one splash
    const float Width = 0.012f;

    static Material material;

    LineRenderer line;
    float age;
    float maxRadius;
    float strength;
    readonly Vector3[] points = new Vector3[Segments];

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { material = null; }

    /// <summary>
    /// <paramref name="rings"/> rings at <paramref name="at"/> (put on the water surface), widening to
    /// <paramref name="radius"/> m; <paramref name="strength"/> 0..1 = their opacity.
    /// </summary>
    public static void Spawn(Vector3 at, int rings, float radius, float strength)
    {
        if (WaterLevel.IsAvailable) at.y = WaterLevel.Height;
        at.y += 0.015f;   // over the surface, not in it
        for (int i = 0; i < rings; i++)
        {
            var go = new GameObject("FishingRipple");
            go.hideFlags = HideFlags.DontSave;
            go.transform.position = at;
            var r = go.AddComponent<FishingRipples>();
            r.age = -i * Spacing;   // the next ring follows the first
            r.maxRadius = radius * (1f - 0.18f * i);
            r.strength = Mathf.Clamp01(strength) * (1f - 0.25f * i);
        }
    }

    void Awake()
    {
        line = gameObject.AddComponent<LineRenderer>();
        line.loop = true;
        line.useWorldSpace = false;
        line.positionCount = Segments;
        line.widthMultiplier = Width;
        line.alignment = LineAlignment.TransformZ;   // lies flat on the water
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        line.sharedMaterial = Material;
        transform.rotation = Quaternion.Euler(90f, 0f, 0f);   // the ring's plane (local XY) horizontal
        line.enabled = false;
    }

    void Update()
    {
        age += Time.deltaTime;
        if (age < 0f) return;
        float t = age / Lifetime;
        if (t >= 1f) { Destroy(gameObject); return; }
        line.enabled = true;
        float ease = 1f - (1f - t) * (1f - t);   // fast at first, then slows, like a real ring
        float radius = Mathf.Lerp(StartRadius, maxRadius, ease);
        for (int i = 0; i < Segments; i++)
        {
            float a = i * Mathf.PI * 2f / Segments;
            points[i] = new Vector3(Mathf.Cos(a) * radius, Mathf.Sin(a) * radius, 0f);
        }
        line.SetPositions(points);
        line.widthMultiplier = Width * Mathf.Lerp(1.4f, 0.7f, t);
        var c = new Color(0.86f, 0.9f, 0.92f, strength * 0.55f * (1f - t));
        line.startColor = c;
        line.endColor = c;
    }

    static Material Material
    {
        get
        {
            if (material != null) return material;
            Shader shader = Shader.Find(AmbienceParticles.ParticleShaderName);
            if (shader != null)
            {
                material = new Material(shader) { name = "FishingRipple (runtime)" };
                AmbienceParticles.ConfigureMaterial(material, false, 0f, 0f, 0f);
                material.SetColor("_BaseColor", Color.white);
            }
            else material = new Material(Shader.Find("Sprites/Default")) { name = "FishingRipple (runtime)" };
            return material;
        }
    }
}
