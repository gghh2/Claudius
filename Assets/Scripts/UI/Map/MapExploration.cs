using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Fog of war of the maps: which parts of the world the player has seen.
/// A low-resolution mask (one byte per cell, 0 = unexplored, 255 = seen)
/// covers the union of the terrains. <see cref="MapExplorationTracker"/>
/// reveals a radius around the player a few times per second (plus the
/// spot aimed with the binoculars).
///
/// Cleared each time the Game scene loads (new game), restored from the save
/// by SaveGameManager (optional field: an old save starts empty and the
/// tracker reveals around the current position). Read by the world map and
/// the mini-map through <see cref="FogTexture"/>.
/// </summary>
public static class MapExploration
{
    public const int Resolution = 256;
    /// <summary>Fog opacity over unexplored land: high enough that rivers and coasts do not show through.</summary>
    const float FogAlpha = 0.985f;
    static readonly Color FogTint = new Color(0.085f, 0.078f, 0.066f); // dark parchment

    static byte[] mask;
    static Rect area;          // world XZ covered by the mask
    static bool hasArea;
    static bool textureDirty = true;
    static Texture2D fogTexture;
    static bool hooked;

    /// <summary>Incremented on every change (views can skip redundant work).</summary>
    public static int Version { get; private set; }

    /// <summary>Changes when the mask is replaced (new game, save loaded).</summary>
    public static int Generation { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        mask = null;
        hasArea = false;
        textureDirty = true;
        fogTexture = null;
        hooked = false;
        Version = 0;
        Generation = 0;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Hook()
    {
        if (hooked) return;
        hooked = true;
        // A save is applied after the scene load (GameLoadingManager waits), so
        // clearing here never erases a restored mask.
        SceneManager.sceneLoaded += (scene, mode) => { if (scene.name == SceneNames.Game) Clear(); };
    }

    /// <summary>World XZ rectangle covered by the mask (x = world X, y = world Z).</summary>
    public static Rect Area { get { EnsureMask(); return area; } }

    static void Clear()
    {
        Generation++;
        mask = null;
        hasArea = false;
        textureDirty = true;
        Version++;
    }

    static void EnsureMask()
    {
        if (mask != null && hasArea) return;
        Bounds b = WorldMapCapture.ComputeWorldBounds();
        area = new Rect(b.min.x, b.min.z, Mathf.Max(1f, b.size.x), Mathf.Max(1f, b.size.z));
        hasArea = true;
        mask = new byte[Resolution * Resolution];
        textureDirty = true;
        Version++;
    }

    // ---------- Reveal / query ----------

    /// <summary>Marks a disc as explored, with a soft edge (outer quarter of the radius).</summary>
    public static void Reveal(Vector3 worldPosition, float radius)
    {
        if (radius <= 0f) return;
        EnsureMask();
        float cellX = area.width / Resolution, cellZ = area.height / Resolution;
        float cx = (worldPosition.x - area.xMin) / cellX;
        float cz = (worldPosition.z - area.yMin) / cellZ;
        int rx = Mathf.CeilToInt(radius / cellX) + 1, rz = Mathf.CeilToInt(radius / cellZ) + 1;
        int x0 = Mathf.Max(0, Mathf.FloorToInt(cx) - rx), x1 = Mathf.Min(Resolution - 1, Mathf.FloorToInt(cx) + rx);
        int z0 = Mathf.Max(0, Mathf.FloorToInt(cz) - rz), z1 = Mathf.Min(Resolution - 1, Mathf.FloorToInt(cz) + rz);
        float inner = radius * 0.75f;
        bool changed = false;
        for (int z = z0; z <= z1; z++)
        {
            float dz = (z + 0.5f - cz) * cellZ;
            for (int x = x0; x <= x1; x++)
            {
                float dx = (x + 0.5f - cx) * cellX;
                float d = Mathf.Sqrt(dx * dx + dz * dz);
                if (d >= radius) continue;
                float t = d <= inner ? 1f : 1f - (d - inner) / (radius - inner);
                byte value = (byte)Mathf.RoundToInt(255f * t * t * (3f - 2f * t)); // smoothstep
                int i = z * Resolution + x;
                if (value > mask[i]) { mask[i] = value; changed = true; }
            }
        }
        if (changed) { textureDirty = true; Version++; }
    }

    /// <summary>Raw mask value of a cell (0 = unexplored, 255 = seen); 0 outside the grid.</summary>
    public static byte Cell(int x, int z)
    {
        EnsureMask();
        if (x < 0 || z < 0 || x >= Resolution || z >= Resolution) return 0;
        return mask[z * Resolution + x];
    }

    /// <summary>
    /// Bilinear exploration (0..1) at normalised map coordinates (0..1 over
    /// <see cref="Area"/>): what the fog texture shows at that point.
    /// </summary>
    public static float ExploredAt(float u, float v)
    {
        EnsureMask();
        float fx = u * Resolution - 0.5f, fz = v * Resolution - 0.5f;
        int x0 = Mathf.FloorToInt(fx), z0 = Mathf.FloorToInt(fz);
        float tx = fx - x0, tz = fz - z0;
        float a = Mathf.Lerp(CellClamped(x0, z0), CellClamped(x0 + 1, z0), tx);
        float b = Mathf.Lerp(CellClamped(x0, z0 + 1), CellClamped(x0 + 1, z0 + 1), tx);
        return Mathf.Lerp(a, b, tz) / 255f;
    }

    static float CellClamped(int x, int z)
    {
        x = Mathf.Clamp(x, 0, Resolution - 1);
        z = Mathf.Clamp(z, 0, Resolution - 1);
        return mask[z * Resolution + x];
    }

    /// <summary>0 = unexplored, 1 = explored.</summary>
    public static float Explored(Vector3 worldPosition)
    {
        EnsureMask();
        int x = Mathf.FloorToInt((worldPosition.x - area.xMin) / area.width * Resolution);
        int z = Mathf.FloorToInt((worldPosition.z - area.yMin) / area.height * Resolution);
        if (x < 0 || z < 0 || x >= Resolution || z >= Resolution) return 0f;
        return mask[z * Resolution + x] / 255f;
    }

    // ---------- Texture ----------

    /// <summary>
    /// Fog overlay covering <see cref="Area"/>: dark mist where unexplored,
    /// transparent where seen. Rebuilt lazily when the mask changed.
    /// </summary>
    public static Texture2D FogTexture
    {
        get
        {
            EnsureMask();
            if (fogTexture == null)
            {
                fogTexture = new Texture2D(Resolution, Resolution, TextureFormat.RGBA32, false);
                fogTexture.name = "MapFogOfWar";
                fogTexture.wrapMode = TextureWrapMode.Clamp;
                fogTexture.filterMode = FilterMode.Bilinear;
                textureDirty = true;
            }
            if (textureDirty) RebuildTexture();
            return fogTexture;
        }
    }

    static Color32[] pixels;
    static float[] mist; // fixed per-cell irregularity, computed once

    static void RebuildTexture()
    {
        textureDirty = false;
        if (pixels == null || pixels.Length != mask.Length) pixels = new Color32[mask.Length];
        if (mist == null || mist.Length != mask.Length)
        {
            // Faint parchment grain (brightness only: the opacity stays uniform).
            mist = new float[mask.Length];
            for (int z = 0; z < Resolution; z++)
                for (int x = 0; x < Resolution; x++)
                    mist[z * Resolution + x] = 0.85f + 0.2f * Mathf.PerlinNoise(x * 0.11f, z * 0.11f)
                        + 0.06f * (Mathf.PerlinNoise(x * 0.9f + 31f, z * 0.9f + 17f) - 0.5f);
        }
        for (int i = 0; i < mask.Length; i++)
        {
            float hidden = 1f - mask[i] / 255f;
            float shade = mist[i];
            pixels[i] = new Color32(
                (byte)Mathf.Clamp(255f * FogTint.r * shade, 0f, 255f),
                (byte)Mathf.Clamp(255f * FogTint.g * shade, 0f, 255f),
                (byte)Mathf.Clamp(255f * FogTint.b * shade, 0f, 255f),
                (byte)(255f * FogAlpha * hidden + 0.5f));
        }
        fogTexture.SetPixels32(pixels);
        fogTexture.Apply(false);
    }

    // ---------- Save ----------

    public static MapExplorationSaveData GetSaveData()
    {
        EnsureMask();
        return new MapExplorationSaveData
        {
            resolution = Resolution,
            minX = area.xMin,
            minZ = area.yMin,
            sizeX = area.width,
            sizeZ = area.height,
            mask = Convert.ToBase64String(RunLengthEncode(mask)),
        };
    }

    /// <summary>
    /// Restores the mask. Null / empty (old save) or a save made for another
    /// world size: nothing explored, the tracker reveals around the player.
    /// </summary>
    public static void LoadSaveData(MapExplorationSaveData data)
    {
        Clear();
        EnsureMask();
        if (data == null || data.resolution != Resolution || string.IsNullOrEmpty(data.mask)) return;
        if (Mathf.Abs(data.minX - area.xMin) > 1f || Mathf.Abs(data.minZ - area.yMin) > 1f ||
            Mathf.Abs(data.sizeX - area.width) > 1f || Mathf.Abs(data.sizeZ - area.height) > 1f) return;
        try
        {
            byte[] decoded = RunLengthDecode(Convert.FromBase64String(data.mask), mask.Length);
            if (decoded != null) mask = decoded;
        }
        catch (FormatException)
        {
            Debug.LogWarning("[SaveGame] Exploration mask unreadable: map starts unexplored.");
        }
        textureDirty = true;
        Version++;
    }

    /// <summary>(count, value) pairs, count 1-255. The mask is mostly long runs of 0 / 255.</summary>
    static byte[] RunLengthEncode(byte[] data)
    {
        var output = new List<byte>(1024);
        int i = 0;
        while (i < data.Length)
        {
            byte value = data[i];
            int run = 1;
            while (i + run < data.Length && run < 255 && data[i + run] == value) run++;
            output.Add((byte)run);
            output.Add(value);
            i += run;
        }
        return output.ToArray();
    }

    static byte[] RunLengthDecode(byte[] data, int expectedLength)
    {
        var output = new byte[expectedLength];
        int o = 0;
        for (int i = 0; i + 1 < data.Length; i += 2)
        {
            int run = data[i];
            byte value = data[i + 1];
            if (o + run > expectedLength) return null;
            for (int k = 0; k < run; k++) output[o++] = value;
        }
        return o == expectedLength ? output : null;
    }
}

[Serializable]
public class MapExplorationSaveData
{
    public int resolution;
    public float minX, minZ, sizeX, sizeZ;
    /// <summary>Base64 of the run-length encoded mask.</summary>
    public string mask;
}
