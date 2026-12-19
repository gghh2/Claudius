using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The run-time copies of the terrain tiles' TerrainData, shared by every system that changes terrain trees in
/// Play (the pebbles taken, <see cref="GatherNodes"/>; the trees felled, <see cref="LumberWorld"/>).
/// One copy per tile, made the first time someone needs it and given to the Terrain (and, on request, to its
/// TerrainCollider: a felled trunk must lose its capsule). The asset is never written: in the editor a change of
/// treeInstances in Play would stay in it. Tree instance indices are the same in the copy and the asset, so the
/// asset keeps giving each instance's own scale (to show it back).
/// Users <see cref="Acquire"/> a tile and <see cref="Release"/> themselves when destroyed; the last one out gives
/// the tiles their asset back and destroys the copies (memory).
/// </summary>
public static class TerrainRuntimeData
{
    class Tile
    {
        public Terrain terrain;
        public TerrainData asset;
        public TerrainData copy;
        public bool collider;
    }

    static readonly Dictionary<Terrain, Tile> tiles = new Dictionary<Terrain, Tile>();
    static readonly HashSet<object> users = new HashSet<object>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { tiles.Clear(); users.Clear(); }

    /// <summary>The asset the tile had before any copy (its instances' own scales); null without data.</summary>
    public static TerrainData Asset(Terrain terrain)
    {
        if (terrain == null) return null;
        return tiles.TryGetValue(terrain, out Tile t) ? t.asset : terrain.terrainData;
    }

    /// <summary>
    /// The editable copy of <paramref name="terrain"/>'s data, made on first use (one copy of the tile's heights,
    /// splat maps, details and trees in memory, and a short hitch, once per tile). <paramref name="withCollider"/>:
    /// the TerrainCollider reads the copy too (its tree capsules follow the copy's scales; its height field is
    /// rebuilt once). Null if the tile's data was swapped by something else meanwhile.
    /// </summary>
    public static TerrainData Acquire(object user, Terrain terrain, bool withCollider)
    {
        if (terrain == null) return null;
        if (user != null) users.Add(user);
        if (!tiles.TryGetValue(terrain, out Tile t))
        {
            TerrainData asset = terrain.terrainData;
            if (asset == null) return null;
            t = new Tile { terrain = terrain, asset = asset };
            t.copy = Object.Instantiate(asset);
            t.copy.name = asset.name + " (run time)";
            t.copy.hideFlags = HideFlags.DontSave;
            terrain.terrainData = t.copy;
            tiles[terrain] = t;
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Ecosystem))
                Debug.Log($"[Terrain] Copie en mémoire de {asset.name} (l'asset n'est pas modifié).");
        }
        else if (terrain.terrainData != t.copy) return null;   // swapped by someone else: leave it
        if (withCollider && !t.collider)
        {
            TerrainCollider tc = terrain.GetComponent<TerrainCollider>();
            if (tc != null && tc.terrainData == t.asset)
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                tc.terrainData = t.copy;
                if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Ecosystem))
                    Debug.Log($"[Terrain] Collider de {t.asset.name} sur la copie ({watch.ElapsedMilliseconds} ms).");
            }
            t.collider = true;
        }
        return t.copy;
    }

    /// <summary>The copy of the tile if one exists (null otherwise: nothing was changed on it).</summary>
    public static TerrainData CopyOf(Terrain terrain)
    {
        return terrain != null && tiles.TryGetValue(terrain, out Tile t) ? t.copy : null;
    }

    /// <summary>
    /// <paramref name="user"/> is done (destroyed). When nobody is left, every tile gets its asset back (the
    /// Terrain and its collider) and the copies go.
    /// </summary>
    public static void Release(object user)
    {
        users.Remove(user);
        if (users.Count > 0) return;
        foreach (Tile t in tiles.Values)
        {
            if (t.terrain != null)
            {
                if (t.terrain.terrainData == t.copy) t.terrain.terrainData = t.asset;
                TerrainCollider tc = t.terrain.GetComponent<TerrainCollider>();
                if (tc != null && tc.terrainData == t.copy) tc.terrainData = t.asset;
            }
            if (t.copy != null) Object.Destroy(t.copy);
        }
        tiles.Clear();
    }
}
