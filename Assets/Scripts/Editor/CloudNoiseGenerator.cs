using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Generates the tileable noise textures of the volumetric clouds
/// (AtmosphereRenderFeature): a 3D shape noise (Perlin-Worley + Worley FBM),
/// a 3D erosion noise (Worley FBM) and a 2D coverage map.
/// Menu: Tools > Atmosphere > Generate Cloud Noise.
/// </summary>
public static class CloudNoiseGenerator
{
    public const string Folder = "Assets/Textures/Atmosphere";
    public const string ShapePath = Folder + "/CloudShapeNoise.asset";
    public const string DetailPath = Folder + "/CloudDetailNoise.asset";
    public const string WeatherPath = Folder + "/CloudWeatherMap.asset";

    const int ShapeSize = 64;
    const int DetailSize = 32;
    const int WeatherSize = 256;

    [MenuItem("Tools/Atmosphere/Generate Cloud Noise")]
    public static void GenerateAll()
    {
        if (!AssetDatabase.IsValidFolder(Folder))
        {
            Directory.CreateDirectory(Folder);
            AssetDatabase.Refresh();
        }
        Save(GenerateShape(), ShapePath);
        Save(GenerateDetail(), DetailPath);
        Save(GenerateWeather(), WeatherPath);
        AssetDatabase.SaveAssets();
        Debug.Log("[Atmosphere] Cloud noise textures generated in " + Folder);
    }

    static void Save(Object texture, string path)
    {
        var existing = AssetDatabase.LoadAssetAtPath<Object>(path);
        if (existing != null)
        {
            EditorUtility.CopySerialized(texture, existing);
            EditorUtility.SetDirty(existing);
            Object.DestroyImmediate(texture);
        }
        else
        {
            AssetDatabase.CreateAsset(texture, path);
        }
    }

    // ------------------------------------------------------------ textures

    static Texture3D GenerateShape()
    {
        int n = ShapeSize;
        var worley4 = new WorleyGrid(4, 11);
        var worley8 = new WorleyGrid(8, 23);
        var worley16 = new WorleyGrid(16, 37);
        var worley32 = new WorleyGrid(32, 53);
        var colors = new Color32[n * n * n];
        for (int z = 0; z < n; z++)
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            Vector3 p = new Vector3((x + 0.5f) / n, (y + 0.5f) / n, (z + 0.5f) / n);
            float perlin = PerlinFbm(p, 4, 4);
            float w4 = 1f - worley4.Distance(p);
            float w8 = 1f - worley8.Distance(p);
            float w16 = 1f - worley16.Distance(p);
            float w32 = 1f - worley32.Distance(p);
            float worleyFbm = w4 * 0.625f + w8 * 0.25f + w16 * 0.125f;
            // Perlin-Worley: billowy Perlin, carved by Worley cells.
            float perlinWorley = Remap(perlin, worleyFbm - 1f, 1f, 0f, 1f);
            float g = w4 * 0.625f + w8 * 0.25f + w16 * 0.125f;
            float b = w8 * 0.625f + w16 * 0.25f + w32 * 0.125f;
            float a = w16 * 0.75f + w32 * 0.25f;
            colors[x + y * n + z * n * n] = new Color(Mathf.Clamp01(perlinWorley), g, b, a);
        }
        var tex = new Texture3D(n, n, n, TextureFormat.RGBA32, false)
        {
            name = "CloudShapeNoise",
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Bilinear,
        };
        tex.SetPixels32(colors);
        tex.Apply(false, false);
        return tex;
    }

    static Texture3D GenerateDetail()
    {
        int n = DetailSize;
        var worley4 = new WorleyGrid(4, 71);
        var worley8 = new WorleyGrid(8, 83);
        var worley16 = new WorleyGrid(16, 97);
        var colors = new Color32[n * n * n];
        for (int z = 0; z < n; z++)
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            Vector3 p = new Vector3((x + 0.5f) / n, (y + 0.5f) / n, (z + 0.5f) / n);
            float w4 = 1f - worley4.Distance(p);
            float w8 = 1f - worley8.Distance(p);
            float w16 = 1f - worley16.Distance(p);
            colors[x + y * n + z * n * n] = new Color(
                w4 * 0.625f + w8 * 0.25f + w16 * 0.125f,
                w8 * 0.75f + w16 * 0.25f,
                w16,
                1f);
        }
        var tex = new Texture3D(n, n, n, TextureFormat.RGBA32, false)
        {
            name = "CloudDetailNoise",
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Bilinear,
        };
        tex.SetPixels32(colors);
        tex.Apply(false, false);
        return tex;
    }

    static Texture2D GenerateWeather()
    {
        int n = WeatherSize;
        var worley = new WorleyGrid(6, 131, true);
        var colors = new Color32[n * n];
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            Vector3 p = new Vector3((x + 0.5f) / n, (y + 0.5f) / n, 0.37f);
            float perlin = PerlinFbm(p, 3, 5);
            float cells = 1f - worley.Distance(p);
            // Coverage: clumps of cumulus separated by clear sky.
            float coverage = Mathf.Clamp01(Remap(perlin * 0.65f + cells * 0.35f, 0.3f, 0.85f, 0f, 1f));
            // Cloud type (vertical extent): another low-frequency field.
            float type = Mathf.Clamp01(PerlinFbm(p + new Vector3(0.5f, 0.21f, 0.6f), 2, 3) * 1.2f - 0.1f);
            colors[x + y * n] = new Color(coverage, type, 0f, 1f);
        }
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false, true)
        {
            name = "CloudWeatherMap",
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Bilinear,
        };
        tex.SetPixels32(colors);
        tex.Apply(false, false);
        return tex;
    }

    // ------------------------------------------------------------ noise

    static float Remap(float v, float l0, float h0, float l1, float h1) => l1 + (v - l0) * (h1 - l1) / (h0 - l0);

    static float Hash(int x, int y, int z, int seed)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + z * 2147483647 + seed * 144665);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0xFFFFFF) / (float)0x1000000;
        }
    }

    static int Wrap(int v, int period) => ((v % period) + period) % period;

    /// <summary>Tileable gradient noise in [0,1], period = cells.</summary>
    static float Perlin(Vector3 p, int period)
    {
        Vector3 q = p * period;
        int x0 = Mathf.FloorToInt(q.x), y0 = Mathf.FloorToInt(q.y), z0 = Mathf.FloorToInt(q.z);
        Vector3 f = q - new Vector3(x0, y0, z0);
        Vector3 u = new Vector3(Fade(f.x), Fade(f.y), Fade(f.z));
        float result = 0f;
        for (int dz = 0; dz <= 1; dz++)
        for (int dy = 0; dy <= 1; dy++)
        for (int dx = 0; dx <= 1; dx++)
        {
            int cx = Wrap(x0 + dx, period), cy = Wrap(y0 + dy, period), cz = Wrap(z0 + dz, period);
            Vector3 g = new Vector3(Hash(cx, cy, cz, 1) * 2f - 1f, Hash(cx, cy, cz, 2) * 2f - 1f, Hash(cx, cy, cz, 3) * 2f - 1f).normalized;
            float d = Vector3.Dot(g, f - new Vector3(dx, dy, dz));
            float w = (dx == 1 ? u.x : 1f - u.x) * (dy == 1 ? u.y : 1f - u.y) * (dz == 1 ? u.z : 1f - u.z);
            result += d * w;
        }
        return Mathf.Clamp01(result * 0.9f + 0.5f);
    }

    static float Fade(float t) => t * t * t * (t * (t * 6f - 15f) + 10f);

    static float PerlinFbm(Vector3 p, int basePeriod, int octaves)
    {
        float sum = 0f, amp = 0.5f, norm = 0f;
        int period = basePeriod;
        for (int i = 0; i < octaves; i++)
        {
            sum += Perlin(p, period) * amp;
            norm += amp;
            amp *= 0.5f;
            period *= 2;
        }
        return sum / norm;
    }

    /// <summary>Tileable Worley (cellular) noise with one feature point per cell.</summary>
    class WorleyGrid
    {
        readonly int cells;
        readonly bool flat;
        readonly Vector3[] points;

        public WorleyGrid(int cells, int seed, bool flat = false)
        {
            this.cells = cells;
            this.flat = flat;
            points = new Vector3[cells * cells * cells];
            for (int z = 0; z < cells; z++)
            for (int y = 0; y < cells; y++)
            for (int x = 0; x < cells; x++)
                points[x + y * cells + z * cells * cells] = new Vector3(Hash(x, y, z, seed), Hash(x, y, z, seed + 1), Hash(x, y, z, seed + 2));
        }

        /// <summary>Distance to the closest feature point, in cell units, clamped to [0,1].</summary>
        public float Distance(Vector3 p)
        {
            Vector3 q = p * cells;
            int x0 = Mathf.FloorToInt(q.x), y0 = Mathf.FloorToInt(q.y), z0 = Mathf.FloorToInt(q.z);
            float best = float.MaxValue;
            int zRange = flat ? 0 : 1;
            for (int dz = -zRange; dz <= zRange; dz++)
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int cx = x0 + dx, cy = y0 + dy, cz = z0 + dz;
                Vector3 fp = points[Wrap(cx, cells) + Wrap(cy, cells) * cells + Wrap(cz, cells) * cells * cells];
                Vector3 pos = new Vector3(cx, cy, cz) + fp;
                if (flat) pos.z = q.z;
                float d = (pos - q).sqrMagnitude;
                if (d < best) best = d;
            }
            return Mathf.Clamp01(Mathf.Sqrt(best));
        }
    }
}
