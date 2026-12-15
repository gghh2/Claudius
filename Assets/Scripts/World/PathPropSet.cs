using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Path dressing stored as data instead of scene objects (written by Tools/Claudius/Paths/Dress Paths):
/// the prefabs used, and per chunk a packed run of instances (prefab index, flags, position, rotation, scale).
/// Drawn at runtime by <see cref="PathPropRenderer"/> (GPU instancing); colliders only near the player.
/// About 44 bytes per prop instead of ~2.5 KB for a prefab instance in the scene file.
/// </summary>
public class PathPropSet : ScriptableObject
{
    public const int Stride = 44;           // ushort prefab, byte flags, byte story, 3 + 4 + 3 floats
    public const byte FlagSolid = 1;        // keeps the prefab's colliders (or its fitted box) near the player
    public const byte FlagHand = 2;         // written from the hand layer (handProps), not by a placer
    public const byte NoStory = 0;          // story byte of an ordinary prop (not part of a roadside vignette)

    [System.Serializable]
    public struct Chunk
    {
        public Bounds bounds;   // of the instance positions (+ prop size margin)
        public int start;       // first instance index
        public int count;
    }

    public List<GameObject> prefabs = new List<GameObject>();

    /// <summary>
    /// Collider box (prefab root space, as drawn: LOD0, "_Collider" proxies left out) for a prefab that a roadside
    /// vignette marks solid but that has no collider of its own (third-party logs, benches, rocks: their packs are not
    /// versioned, so the collider lives here). Parallel to <see cref="prefabs"/>; size zero = none.
    /// </summary>
    [System.Serializable]
    public struct ColliderBox
    {
        public Vector3 center;
        public Vector3 size;
        public bool IsSet => size.x > 0f && size.y > 0f && size.z > 0f;
    }

    public List<ColliderBox> colliderBoxes = new List<ColliderBox>();

    /// <summary>The fitted box of a prefab without colliders (false: none stored).</summary>
    public bool TryGetColliderBox(int prefab, out ColliderBox box)
    {
        box = default;
        if (colliderBoxes == null || prefab < 0 || prefab >= colliderBoxes.Count) return false;
        box = colliderBoxes[prefab];
        return box.IsSet;
    }
    public List<Chunk> chunks = new List<Chunk>();
    [HideInInspector] public byte[] data = new byte[0];

    // ---------------------------------------------------------------- hand layer (editor: Tools/Claudius/World/Éditer les props)
    // Zones tuned by hand. The placers overwrite prefabs / chunks / data but leave these two lists alone, then re-apply
    // them (PropHandLayer.Apply): every placer prop inside a region is dropped and every hand prop is added, flagged
    // FlagHand. So hand edits survive a re-run of Dress Paths or of the hamlet dressing.

    /// <summary>A zone owned by hand (flat circle): the placers' props inside it are dropped.</summary>
    [System.Serializable]
    public struct HandRegion
    {
        public Vector3 center;
        public float radius;
        public bool Contains(Vector3 p)
        {
            float dx = p.x - center.x, dz = p.z - center.z;
            return dx * dx + dz * dz <= radius * radius;
        }
    }

    /// <summary>One prop placed or tuned by hand (a prefab reference, not an index: the placers rebuild the prefab list).</summary>
    [System.Serializable]
    public struct HandProp
    {
        public GameObject prefab;
        public byte flags;      // FlagSolid or 0 (FlagHand is added when written)
        public byte story;
        public Vector3 position;
        public Quaternion rotation;
        public Vector3 scale;
    }

    public List<HandRegion> handRegions = new List<HandRegion>();
    [HideInInspector] public List<HandProp> handProps = new List<HandProp>();

    public bool InHandRegion(Vector3 p)
    {
        if (handRegions == null) return false;
        foreach (HandRegion r in handRegions) if (r.Contains(p)) return true;
        return false;
    }

    public int InstanceCount => data.Length / Stride;

    public struct Instance
    {
        public int prefab;
        public byte flags;
        public byte story;      // roadside vignette id (PathVignetteSet), NoStory for ordinary dressing
        public Vector3 position;
        public Quaternion rotation;
        public Vector3 scale;

        public bool Solid => (flags & FlagSolid) != 0;
        public Matrix4x4 Matrix => Matrix4x4.TRS(position, rotation, scale);
    }

    public Instance Get(int index)
    {
        int o = index * Stride;
        return new Instance
        {
            prefab = data[o] | (data[o + 1] << 8),
            flags = data[o + 2],
            story = data[o + 3],
            position = new Vector3(F(o + 4), F(o + 8), F(o + 12)),
            rotation = new Quaternion(F(o + 16), F(o + 20), F(o + 24), F(o + 28)),
            scale = new Vector3(F(o + 32), F(o + 36), F(o + 40))
        };
    }

    float F(int offset) => System.BitConverter.ToSingle(data, offset);

    /// <summary>Packs one instance (editor builder).</summary>
    public static void Write(List<byte> buffer, int prefab, byte flags, Vector3 p, Quaternion r, Vector3 s, byte story = NoStory)
    {
        buffer.Add((byte)(prefab & 0xff));
        buffer.Add((byte)(prefab >> 8));
        buffer.Add(flags);
        buffer.Add(story);
        foreach (float f in new[] { p.x, p.y, p.z, r.x, r.y, r.z, r.w, s.x, s.y, s.z })
            buffer.AddRange(System.BitConverter.GetBytes(f));
    }
}
