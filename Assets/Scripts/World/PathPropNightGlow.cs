using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Night-only glow for props drawn by a <see cref="PathPropRenderer"/> (no per-instance GameObject, so no
/// MaterialPropertyBlock): in Play, the listed materials are replaced by runtime copies whose colour property
/// follows the existing day / night factor (<see cref="WorldDaylight.Night"/>, same dusk ramp as
/// <see cref="GlowPlantLights"/>). Glowing mushrooms: emission off by day (muted blue-grey caps), on from dusk;
/// their additive ground pool black (invisible) by day. The assets are never modified.
/// </summary>
[RequireComponent(typeof(PathPropRenderer))]
public class PathPropNightGlow : MonoBehaviour
{
    [Serializable]
    public class Entry
    {
        public Material material;
        public string property = "_EmissionColor";
        [ColorUsage(true, true)] public Color day = Color.black;
        [ColorUsage(true, true)] public Color night = Color.white;
    }

    public List<Entry> entries = new List<Entry>();
    [Tooltip("WorldDaylight.Night range over which the glow ramps up (as GlowPlantLights).")]
    public Vector2 nightRamp = new Vector2(0.05f, 0.55f);

    readonly Dictionary<Material, Material> copies = new Dictionary<Material, Material>();
    readonly List<(Material copy, Entry entry, int id)> live = new List<(Material, Entry, int)>();
    float applied = -1f;

    /// <summary>The material to draw: a runtime copy in Play for listed materials, else the material itself.</summary>
    public Material Runtime(Material m)
    {
        if (!Application.isPlaying || m == null) return m;
        Material copy;
        if (copies.TryGetValue(m, out copy)) return copy;
        Entry e = entries.Find(x => x != null && x.material == m);
        if (e == null) return m;
        copy = new Material(m) { name = m.name + " (night glow)", enableInstancing = true, hideFlags = HideFlags.DontSave };
        copies[m] = copy;
        live.Add((copy, e, Shader.PropertyToID(e.property)));
        applied = -1f;
        return copy;
    }

    void OnEnable()
    {
        // the renderer may have been built before this component (or before Play): rebuild with the copies
        if (Application.isPlaying) GetComponent<PathPropRenderer>().Build();
    }

    void Update()
    {
        if (live.Count == 0) return;
        float t = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(nightRamp.x, nightRamp.y, WorldDaylight.Night));
        if (Mathf.Abs(t - applied) < 0.002f) return;
        applied = t;
        foreach (var (copy, entry, id) in live) copy.SetColor(id, Color.Lerp(entry.day, entry.night, t));
    }

    void OnDestroy()
    {
        foreach (var kv in copies) if (kv.Value != null) Destroy(kv.Value);
        copies.Clear();
        live.Clear();
    }
}
