using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Global pool of footprints shared by every creature, one per render mode
/// (quad / decal). Bounded: at most <see cref="GlobalCap"/> visuals ever exist
/// per mode; when full, the oldest footprint is recycled.
///
/// Prints last long enough to follow a trail (~5 min, see
/// <see cref="CreatureFootprints"/>): they pale slowly with age (fresh = dark,
/// old = faint, so the direction and freshness of a trail can be read), then
/// fade out over their last minutes. Prints farther than <see cref="CullDistance"/>
/// from the camera are hidden (not drawn) but keep ageing.
///
/// Cost: ageing / culling is spread over the frames (every print refreshed
/// about once per <see cref="SweepSeconds"/>), never a full pass in one frame.
/// The pool lives in the active scene and goes away with it.
/// </summary>
public sealed class FootprintPool : MonoBehaviour
{
    /// <summary>Hard limit of footprints alive at once per render mode, all creatures together.</summary>
    public const int GlobalCap = 1500;

    /// <summary>Prints beyond this distance from the camera are not drawn (m).</summary>
    public const float CullDistance = 110f;

    /// <summary>Opacity of a print at the start of its fade-out (fresh = 1).</summary>
    const float AgedOpacity = 0.55f;

    /// <summary>Every print's fade / culling is refreshed once per this period (s).</summary>
    const float SweepSeconds = 1f;

    /// <summary>Identifies a spawned footprint; stays safe to release after its slot was recycled.</summary>
    public struct Handle
    {
        internal int Index;
        internal int Generation;
        public bool IsValid => Generation > 0;
    }

    /// <summary>A live print, as seen by the stealth-mode highlight.</summary>
    public struct PrintInfo
    {
        /// <summary>Quad matrix (unit quad in XY, facing up once laid; X mirrored for right feet).</summary>
        public Matrix4x4 Matrix;
        public Texture Texture;
        public CreatureSpeciesId Species;
        public bool Predator;
        /// <summary>0 = just made, 1 = about to disappear.</summary>
        public float Age01;
        public Vector3 Position;
    }

    struct Slot
    {
        public IFootprintVisual Visual;
        public float SpawnTime;
        public float Lifetime;
        public float FadeDuration;
        public int Generation;
        public bool Active;
        public bool Visible;
        public Matrix4x4 Matrix;
        public Vector3 Position;
        public Texture Texture;
        public CreatureSpeciesId Species;
        public bool Predator;
    }

    static readonly FootprintPool[] instances = new FootprintPool[2];

    readonly List<Slot> slots = new List<Slot>(256);
    readonly Stack<int> freeSlots = new Stack<int>();
    FootprintRenderMode mode;
    int activeCount;
    int sweepCursor;
    float sweepBudget;

    public int ActiveCount => activeCount;

    /// <summary>Prints alive in every pool (for tests / debug).</summary>
    public static int TotalActive
    {
        get
        {
            int n = 0;
            for (int i = 0; i < instances.Length; i++) if (instances[i] != null) n += instances[i].activeCount;
            return n;
        }
    }

    /// <summary>The scene's pool for <paramref name="mode"/>, created on first use.</summary>
    public static FootprintPool Get(FootprintRenderMode mode)
    {
        int i = (int)mode;
        if (instances[i] == null)
        {
            // Plain scene object (no DontSave: those survive Play-mode exit and
            // scene changes). Footprints only spawn in Play mode.
            var go = new GameObject("[Footprints " + mode + "]");
            instances[i] = go.AddComponent<FootprintPool>();
            instances[i].mode = mode;
        }
        return instances[i];
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        for (int i = 0; i < instances.Length; i++) instances[i] = null;
    }

    /// <summary>
    /// Live prints within <paramref name="radius"/> of <paramref name="center"/>, all pools,
    /// at most <paramref name="max"/> (no particular order). <paramref name="results"/> is cleared first.
    /// </summary>
    public static void CollectNear(Vector3 center, float radius, List<PrintInfo> results, int max)
    {
        results.Clear();
        float r2 = radius * radius;
        float now = Time.time;
        for (int p = 0; p < instances.Length; p++)
        {
            FootprintPool pool = instances[p];
            if (pool == null || pool.activeCount == 0) continue;
            List<Slot> s = pool.slots;
            for (int i = 0; i < s.Count && results.Count < max; i++)
            {
                Slot slot = s[i];
                if (!slot.Active || (slot.Position - center).sqrMagnitude > r2) continue;
                results.Add(new PrintInfo
                {
                    Matrix = slot.Matrix,
                    Texture = slot.Texture,
                    Species = slot.Species,
                    Predator = slot.Predator,
                    Age01 = Mathf.Clamp01((now - slot.SpawnTime) / slot.Lifetime),
                    Position = slot.Position,
                });
            }
        }
    }

    void OnEnable()
    {
        // After a script recompile in Play mode the slot list is gone but the
        // visuals are still there: this pool is orphaned, a new one takes over.
        if (Application.isPlaying && slots.Count == 0 && transform.childCount > 0)
            Destroy(gameObject);
    }

    void OnDestroy()
    {
        for (int i = 0; i < instances.Length; i++)
            if (instances[i] == this) instances[i] = null;
    }

    /// <summary>
    /// Places a footprint. <paramref name="rotation"/>'s forward is the projection
    /// direction (into the ground), its up is the toes' direction.
    /// </summary>
    public Handle Spawn(Material material, Vector3 groundPoint, Quaternion rotation, Vector2 size, float depth,
                        bool mirror, float lifetime, float fadeDuration,
                        CreatureSpeciesId species = CreatureSpeciesId.Unknown, bool predator = false)
    {
        int index = AcquireSlot();
        Slot slot = slots[index];
        slot.Visual.Show(material, groundPoint, rotation, size, depth, mirror);
        slot.SpawnTime = Time.time;
        slot.Lifetime = Mathf.Max(0.1f, lifetime);
        slot.FadeDuration = Mathf.Clamp(fadeDuration, 0f, slot.Lifetime);
        slot.Generation++;
        slot.Active = true;
        slot.Visible = true;
        slot.Position = groundPoint;
        slot.Matrix = QuadFootprintVisual.LaidMatrix(groundPoint, rotation, size, mirror);
        slot.Texture = material != null ? material.mainTexture : null;
        slot.Species = species;
        slot.Predator = predator;
        slots[index] = slot;
        activeCount++;
        return new Handle { Index = index, Generation = slot.Generation };
    }

    /// <summary>Removes a footprint now. Ignored if it has already expired or been recycled.</summary>
    public void Release(Handle handle)
    {
        if (!handle.IsValid || handle.Index < 0 || handle.Index >= slots.Count) return;
        if (slots[handle.Index].Generation != handle.Generation) return;
        Deactivate(handle.Index);
    }

    /// <summary>Removes every footprint of every pool (time skip: the trails of the skipped hours are gone).</summary>
    public static void ClearAll()
    {
        for (int p = 0; p < instances.Length; p++)
        {
            FootprintPool pool = instances[p];
            if (pool == null) continue;
            for (int i = 0; i < pool.slots.Count; i++) pool.Deactivate(i);
        }
    }

    int AcquireSlot()
    {
        if (freeSlots.Count > 0) return freeSlots.Pop();
        if (slots.Count < GlobalCap) return CreateSlot();

        // Full: recycle the oldest footprint.
        int oldest = 0;
        for (int i = 1; i < slots.Count; i++)
            if (slots[i].SpawnTime < slots[oldest].SpawnTime) oldest = i;
        Deactivate(oldest);
        return freeSlots.Pop();
    }

    int CreateSlot()
    {
        IFootprintVisual visual = mode == FootprintRenderMode.Decal
            ? (IFootprintVisual)new DecalFootprintVisual(transform)
            : new QuadFootprintVisual(transform);
        slots.Add(new Slot { Visual = visual });
        return slots.Count - 1;
    }

    void Deactivate(int index)
    {
        Slot slot = slots[index];
        if (!slot.Active) return;
        slot.Active = false;
        slot.Generation++; // invalidates outstanding handles
        slot.Texture = null;
        slots[index] = slot;
        slot.Visual.Hide();
        freeSlots.Push(index);
        activeCount--;
    }

    void Update()
    {
        if (activeCount == 0 || slots.Count == 0) return;

        // Spread the sweep: every slot visited about once per SweepSeconds.
        sweepBudget += slots.Count * Time.deltaTime / SweepSeconds;
        int count = Mathf.Min((int)sweepBudget, slots.Count);
        if (count <= 0) return;
        sweepBudget -= count;

        Camera cam = Camera.main;
        bool hasCam = cam != null;
        Vector3 camPos = hasCam ? cam.transform.position : Vector3.zero;
        float cull2 = CullDistance * CullDistance;
        float now = Time.time;

        for (int n = 0; n < count; n++)
        {
            if (sweepCursor >= slots.Count) sweepCursor = 0;
            int i = sweepCursor++;
            Slot slot = slots[i];
            if (!slot.Active) continue;

            float age = now - slot.SpawnTime;
            if (age >= slot.Lifetime || !slot.Visual.IsAlive)
            {
                Deactivate(i);
                continue;
            }

            bool visible = !hasCam || (slot.Position - camPos).sqrMagnitude <= cull2;
            if (visible != slot.Visible)
            {
                slot.Visible = visible;
                slot.Visual.SetVisible(visible);
                slots[i] = slot;
            }
            if (!visible) continue;

            // Fresh prints are dark and pale slowly, then fade out at the end.
            float fadeStart = slot.Lifetime - slot.FadeDuration;
            float opacity = fadeStart > 0f ? Mathf.Lerp(1f, AgedOpacity, Mathf.Clamp01(age / fadeStart)) : AgedOpacity;
            if (age > fadeStart && slot.FadeDuration > 0f)
                opacity *= 1f - Mathf.SmoothStep(0f, 1f, (age - fadeStart) / slot.FadeDuration);
            slot.Visual.SetFade(opacity);
        }
    }
}
