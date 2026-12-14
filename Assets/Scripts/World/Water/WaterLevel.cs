using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Single source of truth for the height of the open water (lakes, rivers).
/// The world has one big flat water plane (<see cref="WaterBlockName"/>); lakes
/// and rivers are carved into the terrain below it. Its height is read once per
/// scene from the plane's renderer (fallback: the renderer watched by
/// <see cref="WaterUnderwater"/>), then cached.
///
/// Used by the swimming system (player, companion) and the camera.
/// </summary>
public static class WaterLevel
{
    public const string WaterBlockName = "WaterBlock_50m";

    // A scene without water is re-checked from time to time (the plane may be spawned late).
    const float RetryDelay = 2f;
    const float GroundProbeHeight = 1.5f;
    const float GroundProbeLength = 80f;
    const int ProbeBufferSize = 8;

    static readonly RaycastHit[] probeBuffer = new RaycastHit[ProbeBufferSize];

    static bool resolved;
    static bool available;
    static float height;
    static Bounds area;
    static float nextRetryTime;

    /// <summary>True when the current scene has a water plane.</summary>
    public static bool IsAvailable
    {
        get { Resolve(); return available; }
    }

    /// <summary>World height of the water surface (meaningless when <see cref="IsAvailable"/> is false).</summary>
    public static float Height
    {
        get { Resolve(); return height; }
    }

    /// <summary>True when the horizontal position lies over the water plane.</summary>
    public static bool Covers(Vector3 position)
    {
        if (!IsAvailable) return false;
        return position.x >= area.min.x && position.x <= area.max.x
            && position.z >= area.min.z && position.z <= area.max.z;
    }

    /// <summary>
    /// Water depth above the ground under <paramref name="position"/> (0 on dry land).
    /// The ground is found by a downward ray from slightly above the position
    /// (colliders under <paramref name="ignoreRoot"/> are skipped), then by the
    /// terrain height if the ray finds nothing.
    /// </summary>
    public static float DepthAt(Vector3 position, LayerMask groundLayers, Transform ignoreRoot = null)
    {
        if (!Covers(position)) return 0f;
        float ground;
        if (!TryGetGroundHeight(position, groundLayers, ignoreRoot, out ground)) return 0f;
        return Mathf.Max(0f, height - ground);
    }

    /// <summary>Height of the ground under the horizontal position (ray first, terrain second).</summary>
    public static bool TryGetGroundHeight(Vector3 position, LayerMask groundLayers, Transform ignoreRoot, out float groundHeight)
    {
        Vector3 origin = position + Vector3.up * GroundProbeHeight;
        int count = Physics.RaycastNonAlloc(origin, Vector3.down, probeBuffer, GroundProbeLength,
            groundLayers, QueryTriggerInteraction.Ignore);

        float closest = float.MaxValue;
        groundHeight = 0f;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = probeBuffer[i];
            if (ignoreRoot != null && hit.collider.transform.IsChildOf(ignoreRoot)) continue;
            if (hit.collider is CharacterController) continue; // other characters are not ground
            if (hit.distance < closest)
            {
                closest = hit.distance;
                groundHeight = hit.point.y;
            }
        }
        if (closest < float.MaxValue) return true;

        return TrySampleTerrain(position, out groundHeight);
    }

    /// <summary>Forget the cached plane (scene change, water moved in the editor).</summary>
    public static void Invalidate()
    {
        resolved = false;
        nextRetryTime = 0f;
    }

    static bool TrySampleTerrain(Vector3 position, out float groundHeight)
    {
        foreach (Terrain terrain in Terrain.activeTerrains)
        {
            Vector3 origin = terrain.transform.position;
            Vector3 size = terrain.terrainData.size;
            if (position.x < origin.x || position.x > origin.x + size.x ||
                position.z < origin.z || position.z > origin.z + size.z)
                continue;
            groundHeight = terrain.SampleHeight(position) + origin.y;
            return true;
        }
        groundHeight = 0f;
        return false;
    }

    static void Resolve()
    {
        if (resolved && (available || Time.unscaledTime < nextRetryTime)) return;
        resolved = true;
        nextRetryTime = Time.unscaledTime + RetryDelay;
        available = false;

        Renderer water = null;
        GameObject block = GameObject.Find(WaterBlockName);
        if (block != null) water = block.GetComponent<Renderer>();
        if (water == null)
        {
            var underwater = Object.FindFirstObjectByType<WaterUnderwater>();
            if (underwater != null) water = underwater.waterRenderer;
        }

        if (water != null)
        {
            area = water.bounds;
            height = area.max.y;
            available = true;
        }
        else if (block != null)
        {
            height = block.transform.position.y;
            area = new Bounds(block.transform.position, new Vector3(1e6f, 0f, 1e6f));
            available = true;
        }

        if (available && GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
            Debug.Log($"[Swim] Water level {height:F2} m ({(water != null ? water.name : block.name)}).");
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetOnPlay()
    {
        Invalidate();
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => Invalidate();
}
