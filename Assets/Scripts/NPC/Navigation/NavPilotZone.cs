using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// One baked NavMesh volume used by the NPCs (<see cref="NPCNavPilot"/>). Two kinds:
///   - a world block (<see cref="IsBlock"/>, ADR 0006): a square cell of <see cref="BlockSize"/> m of the world grid,
///     written by Tools/Claudius/World/Monde/NavMesh - ... (WorldNavMeshBaker). It holds its own NavMeshData and adds
///     it to the NavMesh while enabled (edit mode too: the bake checks the seams and the doors on it);
///   - a legacy hamlet volume (pilot of 2026-12-15) whose data is held by a NavMeshSurface next to it. The world bake
///     removes it (the blocks cover the hamlets).
/// A walk whose ends lie in loaded zones and on their mesh follows NavMesh paths; elsewhere the NPCs keep the old
/// way (feelers + watchdog). Only the loaded (enabled) zones count: <see cref="Find"/>.
/// </summary>
[ExecuteAlways]
[DisallowMultipleComponent]
public class NavPilotZone : MonoBehaviour
{
    /// <summary>Side of a world block (m). The tile grids of both resolutions (32 m) fit in it exactly.</summary>
    public const float BlockSize = 128f;

    static readonly List<NavPilotZone> all = new List<NavPilotZone>();
    static readonly Dictionary<long, NavPilotZone> blocks = new Dictionary<long, NavPilotZone>();
    static int activeCount;

    [Tooltip("Hamlet or block of this NavMesh (display and console).")]
    [SerializeField] string hamletId;
    [Tooltip("Centre of the baked volume (world).")]
    [SerializeField] Vector3 center;
    [Tooltip("Size of the baked volume (world).")]
    [SerializeField] Vector3 size;
    [Tooltip("Off: the NPCs ignore this NavMesh (old way everywhere in the zone).")]
    [SerializeField] bool pilotActive = true;
    [Tooltip("Agent type the NavMesh was baked for (« PNJ », Navigation > Agents). 0 = Humanoid (bakes before 2026-12-16).")]
    [SerializeField] int agentTypeID;

    [Header("World block (empty for a legacy hamlet volume)")]
    [Tooltip("Baked data of the block, added to the NavMesh while this component is enabled.")]
    [SerializeField] NavMeshData navMeshData;
    [SerializeField] bool isBlock;
    [SerializeField] int blockX;
    [SerializeField] int blockZ;
    [Tooltip("Voxel size of the bake (0.1 m in the hamlets, coarser elsewhere).")]
    [SerializeField] float voxelSize;

    NavMeshDataInstance instance;
    bool registeredActive;

    public string HamletId => hamletId;
    public Bounds WorldBounds => new Bounds(center, size);
    public bool PilotActive
    {
        get => pilotActive;
        set
        {
            if (pilotActive == value) return;
            pilotActive = value;
            if (registeredActive) activeCount += value ? 1 : -1;
        }
    }
    public int AgentTypeID => agentTypeID;
    public bool IsBlock => isBlock;
    public int BlockX => blockX;
    public int BlockZ => blockZ;
    public float VoxelSize => voxelSize;
    public NavMeshData Data => navMeshData;

    public static IReadOnlyList<NavPilotZone> All => all;

    public static long BlockKey(int x, int z) => ((long)x << 32) ^ (uint)z;
    public static int BlockIndex(float coordinate) => Mathf.FloorToInt(coordinate / BlockSize);

    void OnEnable()
    {
        if (!all.Contains(this)) all.Add(this);
        if (isBlock) blocks[BlockKey(blockX, blockZ)] = this;
        if (pilotActive) activeCount++;
        registeredActive = true;
        AddData();
    }

    void OnDisable()
    {
        RemoveData();
        all.Remove(this);
        if (isBlock && blocks.TryGetValue(BlockKey(blockX, blockZ), out NavPilotZone z) && z == this) blocks.Remove(BlockKey(blockX, blockZ));
        if (registeredActive && pilotActive) activeCount--;
        registeredActive = false;
    }

    void AddData()
    {
        if (navMeshData == null || instance.valid) return;
        instance = NavMesh.AddNavMeshData(navMeshData);
        if (instance.valid) instance.owner = this;
    }

    void RemoveData()
    {
        if (instance.valid) NavMesh.RemoveNavMeshData(instance);
        instance = default;
    }

    /// <summary>Takes the data off the NavMesh (before its content is rewritten in place); <see cref="Reload"/> adds it back.</summary>
    public void Unload() => RemoveData();

    /// <summary>Removes and adds the data again (after its content changed in place, or a new asset).</summary>
    public void Reload()
    {
        RemoveData();
        if (isActiveAndEnabled) AddData();
    }

    // The inspector toggle bypasses the setter: count again.
    void OnValidate()
    {
        int n = 0;
        foreach (NavPilotZone z in all) if (z.registeredActive && z.pilotActive) n++;
        activeCount = n;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        all.Clear();
        blocks.Clear();
        activeCount = 0;
    }

    /// <summary>True when <paramref name="p"/> lies in the volume, at least <paramref name="inset"/> m from its sides.</summary>
    public bool Contains(Vector3 p, float inset)
    {
        Vector3 min = center - size * 0.5f, max = center + size * 0.5f;
        return p.x >= min.x + inset && p.x <= max.x - inset
            && p.z >= min.z + inset && p.z <= max.z - inset
            && p.y >= min.y && p.y <= max.y;
    }

    /// <summary>
    /// The loaded zone containing <paramref name="p"/>, or null. A world block is found by its cell (no inset: its
    /// neighbours carry on past its side); a legacy volume needs <paramref name="inset"/> m to its sides.
    /// <paramref name="activeOnly"/>: skip switched-off zones.
    /// </summary>
    public static NavPilotZone Find(Vector3 p, float inset, bool activeOnly = true)
    {
        if (blocks.Count > 0 && blocks.TryGetValue(BlockKey(BlockIndex(p.x), BlockIndex(p.z)), out NavPilotZone b)
            && b != null && (!activeOnly || b.pilotActive) && b.navMeshData != null)
        {
            Vector3 min = b.center - b.size * 0.5f, max = b.center + b.size * 0.5f;
            if (p.y >= min.y && p.y <= max.y) return b;
        }
        if (all.Count == blocks.Count) return null;
        foreach (NavPilotZone z in all)
            if (!z.isBlock && (!activeOnly || z.pilotActive) && z.Contains(p, inset)) return z;
        return null;
    }

    /// <summary>The loaded world block of cell (<paramref name="x"/>, <paramref name="z"/>), or null.</summary>
    public static NavPilotZone FindBlock(int x, int z) => blocks.TryGetValue(BlockKey(x, z), out NavPilotZone b) ? b : null;

    public static int ActiveCount => activeCount;
    public static int BlockCount => blocks.Count;

    /// <summary>Agent type of the loaded zones (they are all baked for the same one), or <see cref="NPCNavPilot.NoAgentType"/> when none is loaded.</summary>
    public static int LoadedAgentTypeID => all.Count > 0 ? all[0].agentTypeID : NPCNavPilot.NoAgentType;

    /// <summary>Editor baker only (legacy hamlet volume).</summary>
    public void Setup(string hamlet, Bounds worldBounds, int agentType)
    {
        hamletId = hamlet;
        center = worldBounds.center;
        size = worldBounds.size;
        agentTypeID = agentType;
    }

    /// <summary>Editor baker only: a world block with its data (added to the NavMesh at once when enabled).</summary>
    public void SetupBlock(int x, int z, Bounds worldBounds, int agentType, float voxel, NavMeshData data)
    {
        if (isActiveAndEnabled && isBlock && (x != blockX || z != blockZ)) blocks.Remove(BlockKey(blockX, blockZ));
        hamletId = $"bloc {x},{z}";
        center = worldBounds.center;
        size = worldBounds.size;
        agentTypeID = agentType;
        isBlock = true;
        blockX = x;
        blockZ = z;
        voxelSize = voxel;
        navMeshData = data;
        if (isActiveAndEnabled) blocks[BlockKey(x, z)] = this;
        Reload();
    }
}
