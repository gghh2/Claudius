using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Kind of a work tool laid in the world (<see cref="WorldTools"/>).</summary>
public enum ToolKind { None, Axe, Sickle, Scraper, Broom, Rake, Pitchfork, Scythe, Hammer, Lantern }

/// <summary>
/// One work tool laid in the world: a hand prop of a hamlet dressing set (drawn by a <see cref="PathPropRenderer"/>,
/// Tools/Claudius/World/Outils posés - Placer) or a scene object (the smith's hammer of the forge dressing). Its laid
/// model is hidden while someone holds it, and while it lies elsewhere: a tool put down on the ground where its holder
/// was interrupted (outil_au_sol, user decision of 2026-12-16) is a model of its own there (<see cref="Dropped"/>),
/// until someone takes it again and puts it back in its place. A tool put away on its holder (outil_dos,
/// <see cref="Stowed"/>: at the belt or on the back) is neither in hand nor on the ground: still reserved, its place
/// empty. State of the world, shared; the tools on the ground are saved (<see cref="WorldToolsSaveData"/>), the others
/// (in a hand, put away on someone) are in their place after a load.
/// </summary>
public sealed class LaidTool
{
    public readonly ToolKind Kind;
    /// <summary>Centre of the laid model in its place (world): where it is put back.</summary>
    public readonly Vector3 HomePosition;
    /// <summary>Height of that centre above the ground (m).</summary>
    public readonly float HomeHeight;
    /// <summary>Model laid (null for a scene object: the kind's model of <see cref="NPCToolProps"/> is held).</summary>
    public readonly GameObject Prefab;

    internal readonly string key;
    internal readonly Vector3 scale;   // of the laid model (world)
    internal readonly PathPropRenderer renderer;
    internal readonly int instance;
    internal readonly GameObject sceneObject;
    internal Object holder;
    internal bool inHand;
    internal bool stowed;   // put away on its holder (belt, back): outil_dos

    // On the ground, away from its place.
    internal bool dropped;
    internal Vector3 dropGround;   // ground point it was laid at (saved)
    internal float dropYaw;        // heading of its long side (saved)
    internal Vector3 dropCentre;
    internal float dropHeight;
    internal GameObject dropView;
    internal float droppedAt;      // Time.time

    internal LaidTool(ToolKind kind, Vector3 position, float height, GameObject prefab, Vector3 scale, string key,
                      PathPropRenderer renderer, int instance, GameObject sceneObject)
    {
        Kind = kind; HomePosition = position; HomeHeight = height; Prefab = prefab;
        this.scale = scale; this.key = key;
        this.renderer = renderer; this.instance = instance; this.sceneObject = sceneObject;
    }

    /// <summary>Centre of the tool where it lies now: its place, or the ground where it was put down.</summary>
    public Vector3 Position => dropped ? dropCentre : HomePosition;
    /// <summary>Height of that centre above the ground (m): a tool on the ground is picked up kneeling.</summary>
    public float Height => dropped ? dropHeight : HomeHeight;
    /// <summary>Someone has it in hand (the laid model is hidden).</summary>
    public bool InHand => inHand;
    /// <summary>Put away on its holder, at the belt or on the back (outil_dos): reserved, not in hand, not on the ground.</summary>
    public bool Stowed => stowed;
    /// <summary>Who reserved or holds it (null: free).</summary>
    public Object Holder => holder;
    /// <summary>Lying on the ground away from its place (put down by an interrupted holder).</summary>
    public bool Dropped => dropped;
    /// <summary>Real seconds since it was put down (0 if it is not on the ground).</summary>
    public float SecondsOnGround => dropped ? Time.time - droppedAt : 0f;
    /// <summary>Stable id of the tool in the world (save).</summary>
    public string Key => key;
}

/// <summary>
/// Registry of the work tools laid in the world (BUG-20261216-093356: a tool is not conjured, it is taken where
/// it lies and put back). Found once per scene: the hand props of the dressing sets whose prefab is a known tool
/// model, and the named tools of the interior dressing (InteriorDressing/Forge/Smith_Hammer).
/// Every change goes through a request method that checks, then applies (the host will answer them for the
/// clients): <see cref="TryReserve"/>, <see cref="TryReserveDropped"/>, <see cref="TryTake"/>, <see cref="PutBack"/>,
/// <see cref="Stow"/>, <see cref="TryDraw"/>, <see cref="Drop"/>, <see cref="Release"/>.
/// outil_dos (user request of 2026-12-18, replaces outil_au_sol for the ordinary interruptions): a holder interrupted
/// puts its tool away on itself (<see cref="Stow"/>: the short ones at the belt, the long ones on the back,
/// <see cref="StowSlot"/>), keeps it reserved and takes it in hand again when the work resumes (<see cref="TryDraw"/>);
/// it brings it back to its place when the work is over, or the tool is back there unseen when the holder goes
/// indoors, at a time skip or a load (<see cref="Release"/>). The ground is the last resort (a panicked flight):
/// outil_au_sol (user decision of 2026-12-16): the tool put down on the ground where its holder stands
/// (<see cref="Drop"/>); it takes it again later, or another villager brings it back to its place. A time skip leaves
/// the tools lying about where they are (user decision of 2026-12-17): the villagers' usual tidying (a passer-by,
/// <see cref="TryReserveDropped"/>) goes on after it. A holder gone (destroyed, disabled), a time skip or a load: the
/// tool in a villager's hand is back in place (its chore was done during the skipped hours).
/// lanternes_crochet (user decision of 2026-12-16): the villagers' hand lanterns are laid tools too (kind
/// <see cref="ToolKind.Lantern"/>), hanging on hooks by the house doors (<see cref="LanternHooks"/>): reserved and taken
/// at dusk, put back at dawn with the same requests (<see cref="TakeNow"/> for the time-skip catch-up); never dropped.
/// </summary>
public static partial class WorldTools
{
    /// <summary>Farthest a tool is taken or put back from (m).</summary>
    public const float Reach = 2.5f;
    /// <summary>No longer used: a time skip leaves the tools lying on the ground where they are (decision of 2026-12-17).</summary>
    [System.Obsolete("A time skip no longer tidies the tools on the ground (decision of 2026-12-17).")]
    public const float TidyAfterSkipHours = 1f;
    const float StandOff = 0.75f;   // from the tool's centre to the feet of whoever takes it (m)

    // Laid models (dressing hand props), by prefab name: Gardening Tools pack, Blacksmith's Tools hammer.
    static readonly Dictionary<string, ToolKind> PrefabKinds = new Dictionary<string, ToolKind>
    {
        { "Axe_001", ToolKind.Axe }, { "Axe_002", ToolKind.Axe }, { "Sickle_001", ToolKind.Sickle }, { "Knife_003", ToolKind.Scraper },
        { "Broom_001", ToolKind.Broom }, { "Broom_002", ToolKind.Broom }, { "Broom_003", ToolKind.Broom },
        { "Rake_001", ToolKind.Rake }, { "Rake_002", ToolKind.Rake }, { "Rake_003", ToolKind.Rake },
        { "Pitchfork_001", ToolKind.Pitchfork }, { "Pitchfork_002", ToolKind.Pitchfork }, { "Pitchfork_003", ToolKind.Pitchfork },
        { "Scythe_001", ToolKind.Scythe }, { "Scythe_002", ToolKind.Scythe },
        { "Hammer", ToolKind.Hammer }, { "Hammer_001", ToolKind.Hammer }, { "Hammer_002", ToolKind.Hammer }, { "Hammer_003", ToolKind.Hammer },
    };
    // Scene objects of the interior dressing (InteriorDressingPlacer), by name.
    const string DressingRoot = "InteriorDressing";
    static readonly Dictionary<string, ToolKind> SceneKinds = new Dictionary<string, ToolKind> { { "Smith_Hammer", ToolKind.Hammer } };

    // Long tools of the pack stand upright, head at the bottom: the fist holds the handle at this share of the height
    // from the head (same shares as the NPC - Tool Props menu), for the variants that are not the held model.
    static float LongGrip(ToolKind kind) => kind == ToolKind.Pitchfork ? 0.5f : 0.55f;
    static bool IsLong(ToolKind kind) => kind == ToolKind.Broom || kind == ToolKind.Rake || kind == ToolKind.Pitchfork || kind == ToolKind.Scythe;

    static List<LaidTool> tools;
    static bool hooked;
    static SkipCatchUp skipListener;
    static readonly Dictionary<GameObject, Bounds> boundsCache = new Dictionary<GameObject, Bounds>();
    static readonly Dictionary<GameObject, NPCToolProps.Entry> variants = new Dictionary<GameObject, NPCToolProps.Entry>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { tools = null; hooked = false; skipListener = null; boundsCache.Clear(); variants.Clear(); }

    static bool Log => GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC);

    // ───────── Chores ─────────

    /// <summary>Tool laid in the world that <paramref name="chore"/> is done with (None: bare hands, or personal gear on the back).</summary>
    public static ToolKind ForChore(ChoreKind chore)
    {
        switch (chore)
        {
            case ChoreKind.Woodpile:
            case ChoreKind.Woodcut: return ToolKind.Axe;
            case ChoreKind.Field: return ToolKind.Sickle;
            case ChoreKind.Hides: return ToolKind.Scraper;
            case ChoreKind.Sweep: return ToolKind.Broom;
            case ChoreKind.Rake: return ToolKind.Rake;
            case ChoreKind.Hay: return ToolKind.Pitchfork;
            case ChoreKind.Scythe: return ToolKind.Scythe;
            case ChoreKind.Smith:
            case ChoreKind.Wheelwright: return ToolKind.Hammer;
            default: return ToolKind.None;   // Gather (basket), Fish (rod): carried on the back
        }
    }

    /// <summary>True if <paramref name="chore"/> cannot be done without its tool (the beds and the hides can, by hand).</summary>
    public static bool Required(ChoreKind chore) => ForChore(chore) != ToolKind.None && chore != ChoreKind.Field && chore != ChoreKind.Hides;

    // ───────── Requests ─────────

    /// <summary>True if a tool of <paramref name="kind"/> lies within <paramref name="radius"/> of <paramref name="near"/>, free or not.</summary>
    public static bool AnyLaid(ToolKind kind, Vector3 near, float radius)
    {
        Ensure();
        Sweep();
        foreach (LaidTool t in tools)
            if (t.Kind == kind && WorldRouteGraph.FlatDistance(t.Position, near) <= radius) return true;
        return false;
    }

    /// <summary>
    /// Reserves the free tool of <paramref name="kind"/> nearest to <paramref name="work"/>, among those within
    /// <paramref name="homeRadius"/> of <paramref name="home"/> or <paramref name="workRadius"/> of the work (where it
    /// lies now: in its place, or on the ground). False if none is free (all taken: wait, or do something else).
    /// </summary>
    public static bool TryReserve(ToolKind kind, Vector3 home, float homeRadius, Vector3 work, float workRadius, Object who, out LaidTool tool)
    {
        Ensure();
        tool = null;
        if (kind == ToolKind.None || who == null) return false;
        Sweep();
        float best = float.MaxValue;
        foreach (LaidTool t in tools)
        {
            if (t.Kind != kind || !IsFree(t, who)) continue;
            float d = WorldRouteGraph.FlatDistance(t.Position, work);
            if (d > workRadius && WorldRouteGraph.FlatDistance(t.Position, home) > homeRadius) continue;
            if (d < best) { best = d; tool = t; }
        }
        if (tool == null) return false;
        tool.holder = who;
        return true;
    }

    /// <summary>
    /// Like <see cref="TryReserve"/>, but the tool chosen is the one that makes the shortest walk from
    /// <paramref name="from"/> (where the NPC stands) to the tool and on to <paramref name="work"/>: the axe at its door
    /// rather than one in the next hamlet a little closer to the tree (BUG-20261218-140632).
    /// </summary>
    public static bool TryReserveOnTheWay(ToolKind kind, Vector3 from, Vector3 home, float homeRadius, Vector3 work, float workRadius, Object who, out LaidTool tool)
    {
        Ensure();
        tool = null;
        if (kind == ToolKind.None || who == null) return false;
        Sweep();
        float best = float.MaxValue;
        foreach (LaidTool t in tools)
        {
            if (t.Kind != kind || !IsFree(t, who)) continue;
            float d = WorldRouteGraph.FlatDistance(t.Position, work);
            if (d > workRadius && WorldRouteGraph.FlatDistance(t.Position, home) > homeRadius) continue;
            float walk = WorldRouteGraph.FlatDistance(from, t.Position) + d;
            if (walk < best) { best = walk; tool = t; }
        }
        if (tool == null) return false;
        tool.holder = who;
        return true;
    }

    /// <summary>
    /// Reserves a tool lying on the ground (put down by someone interrupted) to bring it back to its place: the nearest
    /// to <paramref name="from"/> within <paramref name="radius"/>, on the ground for <paramref name="minSeconds"/> at
    /// least (its holder may come back for it first), whose place is within <paramref name="homeRadius"/> of
    /// <paramref name="home"/> (a villager tidies its own hamlet). False if none.
    /// </summary>
    public static bool TryReserveDropped(Vector3 from, float radius, float minSeconds, Vector3 home, float homeRadius, Object who, out LaidTool tool)
    {
        Ensure();
        tool = null;
        if (who == null) return false;
        Sweep();
        float best = float.MaxValue;
        foreach (LaidTool t in tools)
        {
            if (!t.dropped || !IsFree(t, who) || t.SecondsOnGround < minSeconds) continue;
            if (WorldRouteGraph.FlatDistance(t.HomePosition, home) > homeRadius) continue;
            float d = WorldRouteGraph.FlatDistance(t.Position, from);
            if (d <= radius && d < best) { best = d; tool = t; }
        }
        if (tool == null) return false;
        tool.holder = who;
        return true;
    }

    /// <summary>
    /// Takes the reserved <paramref name="tool"/> in hand: <paramref name="who"/> holds the reservation and stands within
    /// reach of where it lies (its place, or the ground). The laid model is hidden.
    /// </summary>
    public static bool TryTake(LaidTool tool, Object who, Vector3 from)
    {
        if (tool == null || tool.holder != who || tool.inHand || tool.stowed) return false;
        if (WorldRouteGraph.FlatDistance(tool.Position, from) > Reach) return false;
        if (tool.dropped) ClearDrop(tool);   // off the ground (its place stays empty: it is in hand)
        tool.inHand = true;
        SetHidden(tool, true);
        return true;
    }

    /// <summary>
    /// Time-skip catch-up (host side, no gesture, no walk): the tool free or reserved by <paramref name="who"/> is in its
    /// hand at once, wherever it stands (a villager placed home at night has taken its lantern during the skipped evening).
    /// </summary>
    public static bool TakeNow(LaidTool tool, Object who)
    {
        if (tool == null || who == null || tool.inHand || (tool.holder != null && tool.holder != who)) return false;
        if (tool.dropped) ClearDrop(tool);
        tool.holder = who;
        tool.stowed = false;
        tool.inHand = true;
        SetHidden(tool, true);
        return true;
    }

    /// <summary>Puts the <paramref name="tool"/> held by <paramref name="who"/> back in its place (within reach of it); it is free again.</summary>
    public static bool PutBack(LaidTool tool, Object who, Vector3 from)
    {
        if (tool == null || tool.holder != who) return false;
        if ((tool.inHand || tool.stowed) && WorldRouteGraph.FlatDistance(tool.HomePosition, from) > Reach) return false;
        Free(tool);
        return true;
    }

    /// <summary>
    /// outil_dos: the holder <paramref name="who"/> is interrupted and puts the <paramref name="tool"/> in its hand away
    /// on itself (belt or back, <see cref="StowSlot"/>). Still reserved by it, neither in hand nor on the ground, its
    /// place still empty. False if it does not hold it in hand, or for a kind never put away (the lantern).
    /// </summary>
    public static bool Stow(LaidTool tool, Object who)
    {
        if (tool == null || tool.holder != who || !tool.inHand || !StowSlot(tool.Kind, out _)) return false;
        tool.inHand = false;
        tool.stowed = true;
        return true;
    }

    /// <summary>outil_dos: the <paramref name="tool"/> put away on <paramref name="who"/> is back in its hand (the work resumes, wherever it stands).</summary>
    public static bool TryDraw(LaidTool tool, Object who)
    {
        if (tool == null || tool.holder != who || !tool.stowed) return false;
        tool.stowed = false;
        tool.inHand = true;
        return true;
    }

    /// <summary>
    /// Where a tool of <paramref name="kind"/> is put away on a villager (outil_dos): the short ones at the belt (axe,
    /// sickle, scraper, hammer), the long ones on the back (broom, rake, pitchfork, scythe). False for the lantern (it
    /// keeps its own ways: on its hook, in hand at night) and none.
    /// </summary>
    public static bool StowSlot(ToolKind kind, out BackItem item)
    {
        switch (kind)
        {
            case ToolKind.Axe: item = BackItem.BeltAxe; return true;
            case ToolKind.Sickle: item = BackItem.BeltSickle; return true;
            case ToolKind.Scraper: item = BackItem.BeltScraper; return true;
            case ToolKind.Hammer: item = BackItem.BeltHammer; return true;
            case ToolKind.Broom: item = BackItem.BackBroom; return true;
            case ToolKind.Rake: item = BackItem.BackRake; return true;
            case ToolKind.Pitchfork: item = BackItem.BackPitchfork; return true;
            case ToolKind.Scythe: item = BackItem.BackScythe; return true;
            default: item = BackItem.Spear; return false;
        }
    }

    /// <summary>
    /// Last resort (outil_dos: a panicked flight; else <see cref="Stow"/>): the holder <paramref name="who"/> puts the
    /// tool down where it stands: in hand or put away on it, it is laid flat on the ground beside <paramref name="feet"/>,
    /// in front of <paramref name="forward"/>; only reserved, it stays where it lies. Free either way (its holder, or another
    /// villager, takes it again later: <see cref="TryReserve"/>, <see cref="TryReserveDropped"/>).
    /// </summary>
    public static bool Drop(LaidTool tool, Object who, Vector3 feet, Vector3 forward)
    {
        if (tool == null || tool.holder != who) return false;
        if (!tool.inHand && !tool.stowed)
        {
            tool.holder = null;
            return true;
        }
        forward.y = 0f;
        forward = forward.sqrMagnitude > 0.01f ? forward.normalized : Vector3.forward;
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        Vector3 at = feet + forward * 0.55f + right * 0.25f;
        float yaw = Quaternion.LookRotation(right).eulerAngles.y;   // across in front of it
        tool.inHand = false;
        tool.stowed = false;
        tool.holder = null;
        LayDown(tool, at, feet.y, yaw);
        return true;
    }

    /// <summary>
    /// The holder is gone or the world is reset (time skip, load), or it cannot bring the tool back (indoors, the way
    /// blocked: outil_dos): the tool reserved, held or put away by <paramref name="who"/> is back in its place at once,
    /// free. A tool on the ground only reserved stays there.
    /// </summary>
    public static void Release(LaidTool tool, Object who)
    {
        if (tool != null && tool.holder == who) Free(tool);
    }

    /// <summary>Where to stand to take <paramref name="tool"/> where it lies: beside it, on the side nearest <paramref name="from"/>.</summary>
    public static Vector3 StandPoint(LaidTool tool, Vector3 from) => StandNear(tool.Position, tool.Position.y - tool.Height, from);

    /// <summary>Where to stand to put <paramref name="tool"/> back in its place.</summary>
    public static Vector3 HomeStandPoint(LaidTool tool, Vector3 from) => StandNear(tool.HomePosition, tool.HomePosition.y - tool.HomeHeight, from);

    static Vector3 StandNear(Vector3 centre, float groundY, Vector3 from)
    {
        Vector3 to = from - centre;
        to.y = 0f;
        Vector3 start = to.sqrMagnitude > 0.01f ? to.normalized : Vector3.forward;
        foreach (float a in new[] { 0f, 45f, -45f, 90f, -90f, 135f, -135f, 180f })
        {
            Vector3 p = centre + Quaternion.Euler(0f, a, 0f) * start * StandOff;
            p.y = ChoreSites.GroundHeight(p, groundY);
            if (ChoreSites.IsStandable(p)) return p;
        }
        return NPCTravel.DryPointNear(centre, 1.5f);
    }

    /// <summary>Model of <paramref name="tool"/> to hold, in the fist's tool space (<see cref="NPCChoreTools.Attach"/>), inactive; null without one.</summary>
    public static GameObject BuildHeld(LaidTool tool)
    {
        NPCToolProps props = NPCToolProps.Load();
        NPCToolProps.Entry entry = props != null ? props.EntryFor(tool.Kind) : null;
        if (tool.Prefab != null && entry != null && tool.Prefab != entry.prefab && IsLong(tool.Kind))
            entry = LongVariant(tool.Prefab, entry, LongGrip(tool.Kind));   // another broom of the pack: same grip, its own length
        GameObject model = NPCChoreTools.Model("HeldTool_" + tool.Kind, entry);
        if (model == null)
        {
            ChoreKind primitive = PrimitiveChore(tool.Kind);
            if (primitive != ChoreKind.None) model = NPCChoreTools.Build(primitive);
        }
        return model;
    }

    /// <summary>
    /// Model of a tool of <paramref name="kind"/> to hold (the kind's own model, not a laid variant), inactive; null without
    /// one. A borrowed tool in a network avatar's fist (<see cref="NetworkAvatarGear"/>).
    /// </summary>
    public static GameObject BuildHeld(ToolKind kind)
    {
        NPCToolProps props = NPCToolProps.Load();
        GameObject model = NPCChoreTools.Model("HeldTool_" + kind, props != null ? props.EntryFor(kind) : null);
        if (model == null)
        {
            ChoreKind primitive = PrimitiveChore(kind);
            if (primitive != ChoreKind.None) model = NPCChoreTools.Build(primitive);
        }
        return model;
    }

    /// <summary>Builds the registry now (the lantern hooks by the doors appear): NPCLanterns at its first frame.</summary>
    public static void Prepare() => Ensure();

    /// <summary>Tools lying on the ground now (debug, map).</summary>
    public static int DroppedCount()
    {
        if (tools == null) return 0;
        int n = 0;
        foreach (LaidTool t in tools) if (t.dropped) n++;
        return n;
    }

    // ───────── Save (world side) ─────────

    /// <summary>The tools lying on the ground away from their place (those in a hand or put away on someone are back in place after a load).</summary>
    public static WorldToolsSaveData Capture()
    {
        var data = new WorldToolsSaveData();
        if (tools == null) return data;
        foreach (LaidTool t in tools)
            if (t.dropped && !t.inHand && t.Kind != ToolKind.Lantern)
                data.dropped.Add(new DroppedToolSave { key = t.key, kind = t.Kind.ToString(), ground = t.dropGround, yaw = t.dropYaw });
        return data;
    }

    /// <summary>Load: every tool back in its place, then the saved ones on the ground again. Null (older save): all in place.</summary>
    public static void Apply(WorldToolsSaveData data)
    {
        Ensure();
        foreach (LaidTool t in tools)
        {
            // A lantern in the hand of a villager still in the world stays there (its night goes on).
            if (t.Kind == ToolKind.Lantern && t.inHand && t.holder is Behaviour b && b != null && b.isActiveAndEnabled) continue;
            if (t.dropped) ClearDrop(t);
            Free(t);
            SetHidden(t, false);
        }
        if (data == null || data.dropped == null) return;
        int laid = 0;
        foreach (DroppedToolSave s in data.dropped)
        {
            if (s == null || string.IsNullOrEmpty(s.key)) continue;
            LaidTool t = tools.Find(x => x.key == s.key && x.Kind.ToString() == s.kind);
            if (t == null) continue;   // the dressing changed since the save: in its place
            SetHidden(t, true);
            LayDown(t, s.ground, s.ground.y, s.yaw);
            laid++;
        }
        if (Log) Debug.Log($"[NPC] Outils au sol rechargés : {laid}/{data.dropped.Count}");
    }

    // ───────── Time skip ─────────

    /// <summary>Order 140: before the stores keeper (150) and the NPC routines (200), which find their hands empty.</summary>
    sealed class SkipCatchUp : ITimeSkipListener
    {
        public int SkipOrder => 140;
        public void OnTimeSkipped(TimeSkip skip) => CatchUp(skip);
    }

    /// <summary>
    /// The tools held or reserved by villagers are free again: in hand or put away on them, back in their place (the chore was done during
    /// the skipped hours); only reserved on the ground, they stay there. The tools on the ground stay where they lie,
    /// whatever the length of the skip: a passer-by brings them back afterwards, as usual.
    /// </summary>
    static void CatchUp(TimeSkip skip)
    {
        if (tools == null) return;
        int back = 0, left = 0;
        foreach (LaidTool t in tools)
        {
            if (t.holder is NPCRoutine) { Free(t); back++; }   // the villagers' hours were not walked: their tools are in place
            if (t.dropped) left++;
        }
        if (Log && back + left > 0) Debug.Log($"[NPC] Saut de temps ({skip.Hours:F1} h) : {back} outil(s) des villageois remis à leur place, {left} outil(s) laissé(s) au sol.");
    }

    // ───────── Registry ─────────

    static bool IsFree(LaidTool t, Object who)
    {
        if (t.holder == null || t.holder == who) return true;
        bool gone = t.holder is Behaviour b ? b == null || !b.isActiveAndEnabled : t.holder == null;
        if (gone) Free(t);   // its holder left the world: back in place (on the ground: stays there, free)
        return gone;
    }

    /// <summary>Tools whose holder left the world (destroyed, disabled, a reloaded scene's NPC) are free again.</summary>
    static void Sweep()
    {
        foreach (LaidTool t in tools) if (t.holder != null) IsFree(t, null);
    }

    static void Free(LaidTool t)
    {
        if (t.inHand || t.stowed) SetHidden(t, false);
        t.inHand = false;
        t.stowed = false;
        t.holder = null;
    }

    static void SetHidden(LaidTool t, bool hidden)
    {
        if (t.renderer != null) t.renderer.SetInstanceHidden(t.instance, hidden);
        else if (t.sceneObject != null) t.sceneObject.SetActive(!hidden);
    }

    static void ClearDrop(LaidTool t)
    {
        if (t.dropView != null) Object.Destroy(t.dropView);
        t.dropView = null;
        t.dropped = false;
    }

    /// <summary>
    /// Lays <paramref name="t"/> flat on the ground at <paramref name="at"/>: its longest side along the heading
    /// <paramref name="yaw"/>, its thinnest side up, its lowest point on the ground (as the decor placer lays them).
    /// Its place stays empty (the laid model hidden).
    /// </summary>
    static void LayDown(LaidTool t, Vector3 at, float fallbackY, float yaw)
    {
        if (t.dropped) ClearDrop(t);
        Vector3 ground = new Vector3(at.x, ChoreSites.GroundHeight(at, fallbackY), at.z);
        t.dropped = true;
        t.dropGround = ground;
        t.dropYaw = yaw;
        t.droppedAt = Time.time;
        t.dropCentre = ground + Vector3.up * 0.05f;
        t.dropHeight = 0.05f;

        GameObject source = t.Prefab != null ? t.Prefab : t.sceneObject;
        if (source == null) return;
        Bounds b = BoundsOf(source);
        Vector3 size = Vector3.Scale(b.size, t.scale);
        Vector3 centre = Vector3.Scale(b.center, t.scale);
        int longest = size.x >= size.y && size.x >= size.z ? 0 : size.y >= size.z ? 1 : 2;
        int thinnest = -1;
        for (int i = 0; i < 3; i++) if (i != longest && (thinnest < 0 || size[i] < size[thinnest])) thinnest = i;
        Vector3 l = Vector3.zero, up = Vector3.zero;
        l[longest] = 1f;
        up[thinnest] = 1f;
        Vector3 along = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
        Quaternion r = Quaternion.LookRotation(along, Vector3.up) * Quaternion.Inverse(Quaternion.LookRotation(l, up));
        float minY = float.MaxValue;
        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
            minY = Mathf.Min(minY, (r * Vector3.Scale(corner, t.scale)).y);
        }
        Vector3 c = r * centre;
        var position = new Vector3(ground.x - c.x, ground.y - minY + 0.005f, ground.z - c.z);

        var root = new GameObject("DroppedTool_" + t.Kind);
        root.SetActive(false);
        root.transform.SetPositionAndRotation(position, r);
        GameObject model = Object.Instantiate(source, root.transform, false);
        model.transform.localPosition = Vector3.zero;
        model.transform.localRotation = Quaternion.identity;
        model.transform.localScale = t.scale;
        // A picture of the tool: nothing to bump into, no behaviour of the dressing object.
        foreach (Rigidbody rb in model.GetComponentsInChildren<Rigidbody>(true)) Object.Destroy(rb);
        foreach (Collider col in model.GetComponentsInChildren<Collider>(true)) { col.enabled = false; Object.Destroy(col); }
        foreach (MonoBehaviour mb in model.GetComponentsInChildren<MonoBehaviour>(true)) Object.Destroy(mb);
        model.SetActive(true);
        root.SetActive(true);
        t.dropView = root;
        t.dropCentre = position + c;
        t.dropHeight = Mathf.Max(0.02f, t.dropCentre.y - ground.y);
    }

    static void Ensure()
    {
        if (!hooked)
        {
            hooked = true;
            SceneManager.sceneLoaded += (scene, mode) => { tools = null; };   // a new world: found again
        }
        if (skipListener == null) skipListener = new SkipCatchUp();
        TimeSkipBus.Register(skipListener);   // idempotent
        if (tools != null) return;
        tools = new List<LaidTool>();
        foreach (PathPropRenderer r in Object.FindObjectsByType<PathPropRenderer>(FindObjectsSortMode.None))
        {
            PathPropSet set = r != null ? r.set : null;
            if (set == null) continue;
            var kinds = new Dictionary<int, ToolKind>();
            for (int p = 0; p < set.prefabs.Count; p++)
                if (set.prefabs[p] != null && PrefabKinds.TryGetValue(set.prefabs[p].name, out ToolKind k)) kinds[p] = k;
            if (kinds.Count == 0) continue;
            for (int i = 0; i < set.InstanceCount; i++)
            {
                PathPropSet.Instance inst = set.Get(i);
                if (!kinds.TryGetValue(inst.prefab, out ToolKind kind)) continue;
                GameObject prefab = set.prefabs[inst.prefab];
                Vector3 centre = inst.Matrix.MultiplyPoint3x4(BoundsOf(prefab).center);
                tools.Add(new LaidTool(kind, centre, centre.y - ChoreSites.GroundHeight(centre, centre.y), prefab, inst.scale,
                                       set.name + "#" + i, r, i, null));
            }
        }
        int laid = tools.Count;
        for (int s = 0; s < SceneManager.sceneCount; s++)
        {
            Scene scene = SceneManager.GetSceneAt(s);
            if (!scene.isLoaded) continue;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.name != DressingRoot) continue;
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                {
                    if (!SceneKinds.TryGetValue(t.name, out ToolKind kind) || !t.gameObject.activeInHierarchy) continue;
                    Vector3 centre = t.position;
                    Renderer[] rs = t.GetComponentsInChildren<Renderer>();
                    if (rs.Length > 0)
                    {
                        Bounds b = rs[0].bounds;
                        foreach (Renderer rr in rs) b.Encapsulate(rr.bounds);
                        centre = b.center;
                    }
                    tools.Add(new LaidTool(kind, centre, centre.y - ChoreSites.GroundHeight(centre, centre.y), null, t.lossyScale,
                                           "scene:" + PathOf(t), null, -1, t.gameObject));
                }
            }
        }
        int forge = tools.Count - laid;
        int lanterns = LanternHooks.Build(tools);   // lanternes_crochet: the hand lanterns by the doors
        if (Log) Debug.Log($"[NPC] Outils posés dans le monde : {tools.Count} ({laid} du décor des hameaux, {forge} de la forge, {lanterns} lanternes au crochet)");
    }

    static string PathOf(Transform t)
    {
        string path = t.name;
        for (Transform p = t.parent; p != null; p = p.parent) path = p.name + "/" + path;
        return path + "@" + t.GetSiblingIndex();
    }

    /// <summary>A kind's primitive tool of <see cref="NPCChoreTools"/> when the model is missing.</summary>
    static ChoreKind PrimitiveChore(ToolKind kind)
    {
        switch (kind)
        {
            case ToolKind.Axe: return ChoreKind.Woodpile;
            case ToolKind.Sickle: return ChoreKind.Field;
            case ToolKind.Scraper: return ChoreKind.Hides;
            case ToolKind.Broom: return ChoreKind.Sweep;
            case ToolKind.Rake: return ChoreKind.Rake;
            case ToolKind.Pitchfork: return ChoreKind.Hay;
            case ToolKind.Scythe: return ChoreKind.Scythe;
            default: return ChoreKind.None;   // no primitive hammer: nothing shown in hand
        }
    }

    /// <summary>A long tool of the pack held like <paramref name="like"/>, the grip moved to its own length.</summary>
    static NPCToolProps.Entry LongVariant(GameObject prefab, NPCToolProps.Entry like, float grip)
    {
        if (variants.TryGetValue(prefab, out NPCToolProps.Entry e)) return e;
        Bounds b = BoundsOf(prefab);
        e = new NPCToolProps.Entry { prefab = prefab, gripEuler = like.gripEuler, scale = 1f };
        var held = new Vector3(b.center.x, b.min.y + grip * b.size.y, b.center.z);
        e.gripOffset = -(Quaternion.Euler(e.gripEuler) * held);
        variants[prefab] = e;
        return e;
    }

    /// <summary>Bounds of the object's meshes in its root space (zero size if none).</summary>
    static Bounds BoundsOf(GameObject prefab)
    {
        if (boundsCache.TryGetValue(prefab, out Bounds cached)) return cached;
        var result = new Bounds(Vector3.zero, Vector3.zero);
        bool found = false;
        Transform root = prefab.transform;
        foreach (MeshFilter mf in prefab.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            Bounds m = mf.sharedMesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = m.center + Vector3.Scale(m.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                Vector3 p = root.InverseTransformPoint(mf.transform.TransformPoint(corner));
                if (!found) { result = new Bounds(p, Vector3.zero); found = true; }
                else result.Encapsulate(p);
            }
        }
        boundsCache[prefab] = result;
        return result;
    }
}

/// <summary>Work tools lying on the ground away from their place (world side, outil_au_sol); null for older saves.</summary>
[System.Serializable]
public class WorldToolsSaveData
{
    public List<DroppedToolSave> dropped = new List<DroppedToolSave>();
}

[System.Serializable]
public class DroppedToolSave
{
    public string key;      // LaidTool.Key: dressing set name + instance, or scene path
    public string kind;     // ToolKind name (a mismatch: the dressing changed, the tool stays in its place)
    public Vector3 ground;
    public float yaw;
}
