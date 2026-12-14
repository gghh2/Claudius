using UnityEngine;

/// <summary>
/// The trail network (<see cref="WorldPathNetwork"/>) drawn as a transparent
/// overlay for the maps: the same world rectangle as the fog of war
/// (<see cref="MapExploration.Area"/>), so the world map stretches it over the
/// whole picture and the mini-map frames it with the fog's uvRect. Main trails
/// are wider and stronger than secondary paths and game trails.
///
/// Paths only show where the player has explored: their alpha is multiplied by
/// the exploration mask (bilinear, same soft edge as the fog), so the network
/// never shows through the fog. The raw lines are rasterised once per network;
/// when the mask changes, only the blocks of the changed cells are recomputed,
/// at most every <see cref="MaskRefreshInterval"/> seconds.
/// </summary>
public static class MapPathLayer
{
    const int Resolution = 1024;                 // ~3 m per pixel over 3 km
    const float MaskRefreshInterval = 1f;
    static readonly Color32 PathColor = new Color(0.82f, 0.7f, 0.5f);

    static Texture2D texture;
    static byte[] rawAlpha;        // lines, before the exploration mask
    static Color32[] pixels;       // what the texture holds
    static byte[] seenMask;        // copy of the exploration mask used for pixels
    static int seenGeneration = -1;
    static int seenVersion = -1;
    static int builtFor;           // instance id of the network drawn (0 = none yet)
    static float nextLookup;
    static float nextMaskRefresh;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        texture = null;
        rawAlpha = null;
        pixels = null;
        seenMask = null;
        seenGeneration = -1;
        seenVersion = -1;
        builtFor = 0;
        nextLookup = 0f;
        nextMaskRefresh = 0f;
    }

    /// <summary>Path overlay (explored parts only), or null while the scene has no path network.</summary>
    public static Texture2D Texture
    {
        get
        {
            if (Time.unscaledTime >= nextLookup || texture == null)
            {
                nextLookup = Time.unscaledTime + 5f;
                WorldPathNetwork network = Object.FindFirstObjectByType<WorldPathNetwork>();
                if (network != null && (texture == null || builtFor != network.GetInstanceID())) Build(network);
            }
            if (texture != null && Time.unscaledTime >= nextMaskRefresh)
            {
                nextMaskRefresh = Time.unscaledTime + MaskRefreshInterval;
                ApplyExploration();
            }
            return texture;
        }
    }

    // ---------- Lines ----------

    static void Build(WorldPathNetwork network)
    {
        builtFor = network.GetInstanceID();
        Rect area = MapExploration.Area;
        rawAlpha = new byte[Resolution * Resolution];
        float sx = Resolution / area.width, sz = Resolution / area.height;

        foreach (WorldPathNetwork.Path path in network.paths)
        {
            if (path == null || path.points == null || path.points.Count < 2) continue;
            float radius, alpha;
            switch (path.tier)
            {
                case PathTier.Main:      radius = 1.0f; alpha = 0.9f; break;
                case PathTier.Secondary: radius = 0.75f; alpha = 0.65f; break;
                default:                 radius = 0.55f; alpha = 0.45f; break;
            }
            for (int i = 1; i < path.points.Count; i++)
            {
                Vector3 a = path.points[i - 1], b = path.points[i];
                DrawSegment(rawAlpha,
                    new Vector2((a.x - area.xMin) * sx, (a.z - area.yMin) * sz),
                    new Vector2((b.x - area.xMin) * sx, (b.z - area.yMin) * sz),
                    radius, alpha);
            }
        }

        if (texture == null)
        {
            texture = new Texture2D(Resolution, Resolution, TextureFormat.RGBA32, true);
            texture.name = "MapPaths";
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Trilinear;
        }
        pixels = new Color32[Resolution * Resolution];
        seenMask = null; // force a full pass
        ApplyExploration();
    }

    /// <summary>Anti-aliased thick segment (max blend: overlapping trails do not darken).</summary>
    static void DrawSegment(byte[] target, Vector2 a, Vector2 b, float radius, float alpha)
    {
        float reach = radius + 1f;
        int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, b.x) - reach));
        int x1 = Mathf.Min(Resolution - 1, Mathf.CeilToInt(Mathf.Max(a.x, b.x) + reach));
        int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, b.y) - reach));
        int y1 = Mathf.Min(Resolution - 1, Mathf.CeilToInt(Mathf.Max(a.y, b.y) + reach));
        if (x0 > x1 || y0 > y1) return;

        Vector2 ab = b - a;
        float lengthSqr = Mathf.Max(1e-6f, ab.sqrMagnitude);
        for (int y = y0; y <= y1; y++)
        {
            for (int x = x0; x <= x1; x++)
            {
                var p = new Vector2(x + 0.5f, y + 0.5f);
                float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lengthSqr);
                float d = (p - (a + ab * t)).magnitude;
                float coverage = Mathf.Clamp01(radius + 0.5f - d);
                if (coverage <= 0f) continue;
                byte value = (byte)(255f * alpha * coverage + 0.5f);
                int i = y * Resolution + x;
                if (value > target[i]) target[i] = value;
            }
        }
    }

    // ---------- Exploration mask ----------

    /// <summary>Recomputes the pixels under the mask cells that changed since the last pass.</summary>
    static void ApplyExploration()
    {
        if (rawAlpha == null || pixels == null) return;
        int n = MapExploration.Resolution;
        bool full = seenMask == null || seenGeneration != MapExploration.Generation;
        if (!full && seenVersion == MapExploration.Version) return;
        if (seenMask == null) seenMask = new byte[n * n];

        if (full)
        {
            for (int cz = 0; cz < n; cz++)
                for (int cx = 0; cx < n; cx++) seenMask[cz * n + cx] = MapExploration.Cell(cx, cz);
            UpdateBlock(0, 0, Resolution);
            seenGeneration = MapExploration.Generation;
            seenVersion = MapExploration.Version;
            texture.SetPixels32(pixels);
            texture.Apply(true);
            return;
        }

        int scale = Resolution / n;   // path pixels per mask cell
        bool changed = false;
        for (int cz = 0; cz < n; cz++)
        {
            for (int cx = 0; cx < n; cx++)
            {
                byte value = MapExploration.Cell(cx, cz);
                int i = cz * n + cx;
                if (value == seenMask[i]) continue;
                seenMask[i] = value;
                // Bilinear reach: the neighbouring cells' pixels depend on this one too.
                UpdateBlock((cx - 1) * scale, (cz - 1) * scale, scale * 3);
                changed = true;
            }
        }
        seenGeneration = MapExploration.Generation;
        seenVersion = MapExploration.Version;
        if (!changed) return;
        texture.SetPixels32(pixels);
        texture.Apply(true);
    }

    static void UpdateBlock(int x0, int y0, int size)
    {
        int x1 = Mathf.Min(Resolution, x0 + size), y1 = Mathf.Min(Resolution, y0 + size);
        x0 = Mathf.Max(0, x0);
        y0 = Mathf.Max(0, y0);
        float inv = 1f / Resolution;
        Color32 c = PathColor;
        for (int y = y0; y < y1; y++)
        {
            float v = (y + 0.5f) * inv;
            for (int x = x0; x < x1; x++)
            {
                int i = y * Resolution + x;
                byte raw = rawAlpha[i];
                if (raw == 0) { pixels[i] = default(Color32); continue; }
                float seen = MapExploration.ExploredAt((x + 0.5f) * inv, v);
                c.a = (byte)(raw * seen + 0.5f);
                pixels[i] = c;
            }
        }
    }
}
