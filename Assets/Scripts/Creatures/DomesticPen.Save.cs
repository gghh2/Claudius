using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The pen on the world side of the save (shared by every player): which beasts are dead, the health,
/// hunger, age and position of the living ones, and the beasts born since the start.
/// Each beast has a stable slot in its pen: the beasts placed in the scene take 0..n-1 by name (ordinal),
/// a beast born later takes the next free slot. Older saves (null): the pen as placed in the scene.
/// Slow birth: every <see cref="birthIntervalDays"/> game days, when the pen holds fewer than its capacity
/// and at least <see cref="MinAdultsForBirth"/> grown beasts are alive and fed (hunger at most
/// <see cref="BirthMaxHunger"/>: they eat hay, grazing alone is not enough, DomesticPen.Feed.cs), a young one
/// is born next to one of them (a copy of a living beast: same gear, which stays hidden until it is grown).
/// A beast is saved dead only when its death was seen (DomesticPen.Restock.cs, NoteDeath): a slot whose beast
/// is gone without a death is not written dead (F7 BUG-20261218-111939). Saves of before that fix
/// (<see cref="DomesticPenState.deathsTracked"/> false): their dead placed beasts are not believed (a load
/// destroyed them, EcosystemManager.Restore) and come back as placed.
/// </summary>
public partial class DomesticPen
{
    const int MinAdultsForBirth = 2;
    /// <summary>A mother is fed (hay): grazing alone holds the hunger at <see cref="GrazeHunger"/>, above this.</summary>
    const float BirthMaxHunger = 0.35f;
    const float BirthCheckSeconds = 10f;
    const float MinutesPerDay = 24f * 60f;

    [Tooltip("A young one is born every this many game days when the pen is under its capacity (0: never).")]
    [SerializeField] float birthIntervalDays = 7f;
    [Tooltip("Most beasts in the pen (0: as many as placed in the scene).")]
    [SerializeField] int capacity = 0;

    static readonly List<DomesticPen> pens = new List<DomesticPen>();
    /// <summary>Saved states of pens not in the scene yet (applied by their Start).</summary>
    static DomesticPensSaveData pending;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetSaveStatics() { pens.Clear(); pending = null; }

    /// <summary>slot -> beast (null or destroyed: dead).</summary>
    readonly Dictionary<int, DomesticAnimal> slots = new Dictionary<int, DomesticAnimal>();
    readonly HashSet<int> bornSlots = new HashSet<int>();
    bool slotsReady;
    int placedCount;
    int nextSlot;
    /// <summary>Game minute of the next birth; -1: no countdown (pen full, or too few adults).</summary>
    float nextBirthMinute = -1f;
    float nextBirthCheck;

    /// <summary>Stable id of the pen in the save: hamlet zone and object name (« grange/Pen_grange »).</summary>
    public string Id => hamletZoneId + "/" + name;
    public int Capacity => capacity > 0 ? capacity : placedCount;
    /// <summary>Game minute of the next birth; -1: no countdown (console).</summary>
    public float NextBirthMinute => nextBirthMinute;

    static bool Log => GlobalDebugManager.IsDebugEnabled(DebugSystem.Fauna);

    void OnEnable() { if (!pens.Contains(this)) pens.Add(this); }

    void Start()
    {
        EnsureSlots();
        TakePending();
    }

    /// <summary>Slots of the beasts placed in the scene (once, before any of them is gone).</summary>
    public void EnsureSlots()
    {
        if (slotsReady) return;
        slotsReady = true;
        var placed = new List<DomesticAnimal>();
        IReadOnlyList<DomesticAnimal> all = DomesticAnimal.All;
        for (int i = 0; i < all.Count; i++)
        {
            DomesticAnimal a = all[i];
            if (a != null && a.Pen == this && a.Slot < 0 && !a.IsBorn) placed.Add(a);
        }
        placed.Sort((x, y) => string.CompareOrdinal(x.name, y.name));
        for (int i = 0; i < placed.Count; i++)
        {
            placed[i].SetSlot(i);
            slots[i] = placed[i];
        }
        placedCount = placed.Count;
        nextSlot = Mathf.Max(nextSlot, placedCount);
        if (placed.Count > 0) MakeTemplate(placed[0]);   // DomesticPen.Restock.cs: an empty pen can still be refilled
    }

    /// <summary>Id of the beast's record: stable across loads (its size variation derives from it), never an ecosystem id.</summary>
    public static int RecordId(string penId, int slot)
    {
        unchecked
        {
            uint h = 2166136261u;
            string key = penId + "#" + slot;
            for (int i = 0; i < key.Length; i++) h = (h ^ key[i]) * 16777619u;
            return -1 - (int)(h & 0x3fffffff);
        }
    }

    // ───────────────────────── Births ─────────────────────────

    void UpdateBirths()
    {
        if (birthIntervalDays <= 0f || Time.time < nextBirthCheck || GameClock.Instance == null) return;
        nextBirthCheck = Time.time + BirthCheckSeconds;
        EnsureSlots();
        float now = GameClock.Instance.TotalMinutes;
        Collect(beasts);
        int adults = 0, herd = 0;   // the hamlet's own beasts (a sold one is its owner's: DomesticPen.Trade.cs)
        foreach (DomesticAnimal a in beasts)
        {
            if (a.IsOwned) continue;
            herd++;
            if (IsBreeder(a)) adults++;
        }
        if (adults < MinAdultsForBirth || herd >= Capacity) { nextBirthMinute = -1f; return; }
        if (nextBirthMinute < 0f) { nextBirthMinute = now + birthIntervalDays * MinutesPerDay; return; }
        if (now < nextBirthMinute) return;

        DomesticAnimal mother = null;
        int pick = Random.Range(0, adults);
        foreach (DomesticAnimal a in beasts)
            if (IsBreeder(a) && pick-- == 0) { mother = a; break; }
        if (mother == null) return;
        Vector2 offset = Random.insideUnitCircle.normalized * 1.2f;
        Vector3 at = mother.transform.position + new Vector3(offset.x, 0f, offset.y);
        int slot = nextSlot++;
        DomesticAnimal young = Spawn(slot, mother, at, Random.Range(0f, 360f));
        young.ApplyState(new DomesticBeastState { slot = slot, born = true, health = 1f, hunger = 0f, ageDays = 0f, position = at, yaw = young.transform.eulerAngles.y });
        nextBirthMinute = herd + 1 < Capacity ? now + birthIntervalDays * MinutesPerDay : -1f;
        if (Log) Debug.Log($"[Domestic] Naissance dans l'enclos {Id} : {young.name} ({herd + 1}/{Capacity}).");
    }

    /// <summary>A grown, fed beast (hay: DomesticPen.Feed.cs).</summary>
    static bool IsBreeder(DomesticAnimal a) => !a.IsOwned && !a.Life.IsJuvenile && a.Life.Hunger <= BirthMaxHunger;

    /// <summary>A beast of this pen in <paramref name="slot"/>: a copy of <paramref name="template"/> (a living one).</summary>
    DomesticAnimal Spawn(int slot, DomesticAnimal template, Vector3 position, float yaw)
    {
        GameObject go = Instantiate(template.gameObject, position, Quaternion.Euler(0f, yaw, 0f), transform);
        go.name = BaseName(template.name) + "_" + (slot + 1);   // keeps the species in the name (CreatureSpecies.Identify)
        DomesticAnimal a = go.GetComponent<DomesticAnimal>();
        a.InitBorn(slot, ScaleOf(template));
        slots[slot] = a;
        bornSlots.Add(slot);
        nextSlot = Mathf.Max(nextSlot, slot + 1);
        return a;
    }

    static string BaseName(string n)
    {
        int cut = n.IndexOf("(Clone)", System.StringComparison.Ordinal);
        if (cut >= 0) n = n.Substring(0, cut);
        int u = n.LastIndexOf('_');
        if (u > 0 && int.TryParse(n.Substring(u + 1), out _)) n = n.Substring(0, u);
        return n;
    }

    DomesticAnimal FirstLiving()
    {
        foreach (KeyValuePair<int, DomesticAnimal> kv in slots)
        {
            DomesticAnimal a = kv.Value;
            if (a != null && a.gameObject.activeInHierarchy && !a.IsOwned && (a.Life == null || !a.Life.IsDead)) return a;   // never a ridden one
        }
        return null;
    }

    void Remove(DomesticAnimal a)
    {
        if (a == null) return;
        if (led == a) Release();
        a.gameObject.SetActive(false);   // out of DomesticAnimal.All at once
        Destroy(a.gameObject);
    }

    // ───────────────────────── Save ─────────────────────────

    public static DomesticPensSaveData Capture()
    {
        var data = new DomesticPensSaveData();
        foreach (DomesticPen pen in pens)
            if (pen != null) data.pens.Add(pen.CaptureState());
        // Pens not in the scene: their loaded state is kept as is.
        if (pending != null)
            foreach (DomesticPenState p in pending.pens)
                if (!data.pens.Exists(x => x.id == p.id)) data.pens.Add(p);
        return data;
    }

    /// <summary>Load. Null (older save): every pen as placed in the scene.</summary>
    public static void Apply(DomesticPensSaveData data)
    {
        pending = null;
        if (data == null || data.pens == null) return;
        var rest = new DomesticPensSaveData();
        foreach (DomesticPenState state in data.pens)
        {
            if (state == null) continue;
            DomesticPen pen = pens.Find(p => p != null && p.Id == state.id);
            if (pen != null && pen.slotsReady) pen.ApplyState(state);
            else rest.pens.Add(state);   // its Start takes it
        }
        if (rest.pens.Count > 0) pending = rest;
    }

    void TakePending()
    {
        if (pending == null) return;
        int i = pending.pens.FindIndex(p => p.id == Id);
        if (i < 0) return;
        DomesticPenState state = pending.pens[i];
        pending.pens.RemoveAt(i);
        if (pending.pens.Count == 0) pending = null;
        ApplyState(state);
    }

    DomesticPenState CaptureState()
    {
        EnsureSlots();
        var state = new DomesticPenState
        {
            id = Id, nextSlot = nextSlot, nextBirthMinute = nextBirthMinute,
            nextRestockMinute = nextRestockMinute, deathsTracked = true,
        };
        var keys = new List<int>(slots.Keys);
        keys.Sort();
        foreach (int slot in keys)
        {
            DomesticAnimal a = slots[slot];
            bool born = bornSlots.Contains(slot);
            // Dead only if its death was seen (or it lies dead now): a beast gone without dying is not killed by a save.
            bool dead = deadSlots.Contains(slot) || (a != null && a.Life != null && a.Life.IsDead);
            if (dead)
            {
                if (!born) state.beasts.Add(new DomesticBeastState { slot = slot, dead = true });   // a born one just stays gone
                continue;
            }
            if (a == null) continue;   // gone without a death (UpdateVanished brings it back): placed -> as placed, born -> gone
            state.beasts.Add(a.CaptureState(slot, born));
        }
        return state;
    }

    void ApplyState(DomesticPenState state)
    {
        EnsureSlots();
        Release();
        DomesticAnimal template = Template();   // before any removal
        var saved = new HashSet<int>();
        int disbelieved = 0;
        if (state.beasts != null)
            foreach (DomesticBeastState b in state.beasts)
            {
                if (b == null) continue;
                saved.Add(b.slot);
                slots.TryGetValue(b.slot, out DomesticAnimal a);
                bool alive = a != null && (a.Life == null || !a.Life.IsDead);
                if (b.dead && !state.deathsTracked && !b.born && b.slot < placedCount)
                {
                    // Save of before 2026-12-18: every load destroyed the hamlet beasts (EcosystemManager.Restore) and the
                    // next save wrote them dead (BUG-20261218-111939). Not believed: the placed beast is back, as placed.
                    disbelieved++;
                    deadSlots.Remove(b.slot);
                    if (alive || template == null) continue;
                    a = Spawn(b.slot, template, RandomInPen(), Random.Range(0f, 360f));
                    bornSlots.Remove(b.slot);   // still a placed beast's slot
                    a.ApplyState(new DomesticBeastState { slot = b.slot, position = a.transform.position, yaw = a.transform.eulerAngles.y });
                    continue;
                }
                if (b.dead)
                {
                    deadSlots.Add(b.slot);
                    lastSeen.Remove(b.slot);
                    if (alive) Remove(a);
                    if (a == null || alive) slots[b.slot] = null;   // a carcass already there stays
                    continue;
                }
                deadSlots.Remove(b.slot);
                if (!alive)
                {
                    if (template == null) continue;   // nothing to copy: forgotten
                    a = Spawn(b.slot, template, b.position, b.yaw);
                }
                if (b.born) bornSlots.Add(b.slot); else bornSlots.Remove(b.slot);
                a.ApplyState(b);
            }
        if (disbelieved > 0)
            Debug.Log($"[Domestic] Enclos {Id} : ancienne sauvegarde, {disbelieved} mort(s) non constatée(s) ignorée(s) (BUG-20261218-111939), les bêtes reviennent.");
        // Born after that save (same scene loaded again): gone.
        foreach (int slot in new List<int>(slots.Keys))
        {
            if (saved.Contains(slot) || !bornSlots.Contains(slot)) continue;
            Remove(slots[slot]);
            slots.Remove(slot);
            bornSlots.Remove(slot);
            deadSlots.Remove(slot);
            lastSeen.Remove(slot);
        }
        int top = state.nextSlot;
        foreach (int slot in slots.Keys) top = Mathf.Max(top, slot + 1);
        nextSlot = Mathf.Max(top, placedCount);
        nextBirthMinute = state.nextBirthMinute;
        nextRestockMinute = state.nextRestockMinute;
        if (Log) Debug.Log($"[Domestic] Enclos {Id} chargé : {state.beasts?.Count ?? 0} bête(s) en sauvegarde.");
    }
}

[System.Serializable]
public class DomesticPensSaveData
{
    public List<DomesticPenState> pens = new List<DomesticPenState>();
}

[System.Serializable]
public class DomesticPenState
{
    /// <summary><see cref="DomesticPen.Id"/>.</summary>
    public string id;
    public int nextSlot;
    /// <summary>Game minute of the next birth (-1: no countdown).</summary>
    public float nextBirthMinute = -1f;
    /// <summary>Game minute of the next beast the hamlet gets (DomesticPen.Restock.cs; -1: none due).</summary>
    public float nextRestockMinute = -1f;
    /// <summary>Written since 2026-12-18: a dead beast here is a death seen. False (older saves): see DomesticPen.ApplyState.</summary>
    public bool deathsTracked;
    public List<DomesticBeastState> beasts = new List<DomesticBeastState>();
}

[System.Serializable]
public class DomesticBeastState
{
    public int slot;
    public bool dead;
    /// <summary>Born during the game (not placed in the scene): spawned again on load.</summary>
    public bool born;
    /// <summary>1 = unhurt (the wounds of a creature are its lost health).</summary>
    public float health = 1f;
    public float hunger;
    /// <summary>-1: unknown (a grown beast).</summary>
    public float ageDays = -1f;
    public Vector3 position;
    public float yaw;
    /// <summary>Id of the character who bought it ("" or missing: the hamlet's). World side: the beast lives in the world.</summary>
    public string owner = "";
    /// <summary>Its owner was leading it: the lead is taken again on load.</summary>
    public bool ownerLed;
    /// <summary>What its baskets hold (DomesticAnimal.Pack.cs; null in older saves: empty).</summary>
    public List<PackItemState> pack = new List<PackItemState>();
}
