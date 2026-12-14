using UnityEngine;

/// <summary>
/// Which renderers / materials get the terrain blend (shared by the editor auto mode and
/// the runtime helper). The rules:
///   - MeshRenderer only (no SkinnedMeshRenderer, particles, lines, UI...);
///   - not under a character / creature / UI / physics-driven hierarchy;
///   - bounds touching the terrain surface (± <see cref="TouchMargin"/>);
///   - opaque URP Lit / Simple Lit materials, without alpha clipping (foliage cut-outs);
///     anything else is skipped (and reported by the editor).
/// Note the blend shader limits itself to the ground band: a twin material on a surface
/// far from the terrain renders exactly like the original.
/// </summary>
public static class TerrainBlendEligibility
{
    public const string BlendShaderName = "Claudius/LitTerrainBlend";
    public const string LitShaderName = "Universal Render Pipeline/Lit";
    public const string SimpleLitShaderName = "Universal Render Pipeline/Simple Lit";

    /// <summary>Vertical slack of the terrain-contact test (metres, ≥ max blend height).</summary>
    public const float TouchMargin = 1.5f;

    /// <summary>Renderers whose bounds diagonal is below this (metres) never blend.</summary>
    public const float MinObjectSize = 0.6f;

    static readonly string[] ExcludedNameParts =
    {
        "player", "npc", "faune", "fauna", "creature", "dino", "raptor", "trex", "companion", "water",
        "tree", "palm", "fern", "bush", "plant", "grass", "foliage", "shrub", "heather", "banan", "baban",
        "shuttle", "ship", "vehicle", "lorenote",
    };

    public enum MaterialVerdict
    {
        Eligible,
        AlreadyBlended,
        Transparent,
        AlphaClipped,
        OtherShader,
        Missing,
    }

    public static MaterialVerdict Classify(Material material)
    {
        if (material == null || material.shader == null) return MaterialVerdict.Missing;
        string shader = material.shader.name;
        if (shader == BlendShaderName) return MaterialVerdict.AlreadyBlended;
        if (shader != LitShaderName && shader != SimpleLitShaderName) return MaterialVerdict.OtherShader;
        if (material.HasProperty("_Surface") && material.GetFloat("_Surface") > 0.5f) return MaterialVerdict.Transparent;
        if (material.renderQueue > 2500) return MaterialVerdict.Transparent;
        if ((material.HasProperty("_AlphaClip") && material.GetFloat("_AlphaClip") > 0.5f) || material.IsKeywordEnabled("_ALPHATEST_ON"))
            return MaterialVerdict.AlphaClipped;
        return MaterialVerdict.Eligible;
    }

    /// <summary>True for renderers that must never blend (characters, creatures, UI...).</summary>
    public static bool IsExcludedRenderer(Renderer renderer)
    {
        if (!(renderer is MeshRenderer)) return true;
        // Small items (notes, knobs, pickups): blending would just hide them.
        if (renderer.bounds.size.magnitude < MinObjectSize) return true;
        // Plants / trees: a renderer that also draws foliage (FoliageURP or alpha-clipped
        // leaves) is vegetation — its trunk keeps its own material.
        foreach (Material m in renderer.sharedMaterials)
        {
            if (m == null || m.shader == null) continue;
            if (m.shader.name.IndexOf("Foliage", System.StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (Classify(m) == MaterialVerdict.AlphaClipped) return true;
        }
        for (Transform t = renderer.transform; t != null; t = t.parent)
        {
            if (t.CompareTag("Player")) return true;
            string name = t.name.ToLowerInvariant();
            foreach (string part in ExcludedNameParts)
                if (name.Contains(part)) return true;
            if (t.GetComponent<NPC>() != null || t.GetComponent<CreatureBrain>() != null
                || t.GetComponent<PlayerControllerCC>() != null || t.GetComponent<CompanionController>() != null
                || t.GetComponent<CharacterController>() != null || t.GetComponent<Animator>() != null
                || t.GetComponent<Canvas>() != null || t.GetComponent<ParticleSystem>() != null)
                return true;
            Rigidbody body = t.GetComponent<Rigidbody>();
            if (body != null && !body.isKinematic) return true;
        }
        return false;
    }

    /// <summary>True if the bounds cross the terrain surface (± TouchMargin), sampled on a 3x3 footprint grid.</summary>
    public static bool TouchesTerrain(Bounds bounds)
    {
        Terrain[] terrains = Terrain.activeTerrains;
        if (terrains == null || terrains.Length == 0) return false;

        float hMin = float.MaxValue, hMax = float.MinValue;
        bool any = false;
        for (int iz = 0; iz < 3; iz++)
        {
            for (int ix = 0; ix < 3; ix++)
            {
                Vector3 p = new Vector3(Mathf.Lerp(bounds.min.x, bounds.max.x, ix * 0.5f), 0f,
                                        Mathf.Lerp(bounds.min.z, bounds.max.z, iz * 0.5f));
                Terrain terrain = TerrainAt(terrains, p);
                if (terrain == null) continue;
                float h = terrain.SampleHeight(p) + terrain.transform.position.y;
                hMin = Mathf.Min(hMin, h);
                hMax = Mathf.Max(hMax, h);
                any = true;
            }
        }
        return any && bounds.min.y <= hMax + TouchMargin && bounds.max.y >= hMin - TouchMargin;
    }

    static Terrain TerrainAt(Terrain[] terrains, Vector3 p)
    {
        foreach (Terrain terrain in terrains)
        {
            if (terrain == null || terrain.terrainData == null) continue;
            Vector3 o = terrain.transform.position;
            Vector3 s = terrain.terrainData.size;
            if (p.x >= o.x && p.x <= o.x + s.x && p.z >= o.z && p.z <= o.z + s.z) return terrain;
        }
        return null;
    }
}
