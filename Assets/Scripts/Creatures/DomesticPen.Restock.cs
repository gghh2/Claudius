using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Losses of the pen and how the hamlet makes up for them (F7 BUG-20261218-111939 « Les bêtes se sont carapatées ? »):
///   - a beast that dies is told to its pen (<see cref="NoteDeath"/>, from DomesticAnimal): it stays dead in the save,
///     its carcass lies there (CreatureLife.Die), the keeper keeps the cause in his memory (the traveller, a predator,
///     old age, hunger or sickness: a note for his next conversation) and says it in a bubble when he is near the pen;
///   - a beast gone without a death (destroyed by some other system: a bug) is logged, and comes back to the pen at once
///     in its last seen state (<see cref="UpdateVanished"/>): the save never writes it dead;
///   - restock: while the hamlet has fewer than <see cref="MinAdultsForBirth"/> grown beasts of its own and room in the
///     pen, it gets one every <see cref="restockIntervalDays"/> game days (<see cref="TryRestock"/>, one world request,
///     ADR 0003): traded for its stores (<see cref="RestockHides"/> hides, else <see cref="RestockFood"/> food, else on
///     credit), a grown beast copied from a hidden template of the pen's own (taken at start: an empty pen can still be
///     refilled). The keeper is told and says so when near. Saved with the pen (DomesticPenState.nextRestockMinute).
/// Console: « hameaux enclos reappro » (DomesticPenConsole).
/// </summary>
public partial class DomesticPen
{
    const float VanishCheckSeconds = 5f;
    const float RestockCheckSeconds = 10f;
    const int RestockHides = 2;
    const int RestockFood = 4;
    const float KeeperBubbleMeters = 40f;
    const float KeeperBubbleSeconds = 4.5f;
    const string RestockSource = "nouvelle bête de bât";

    [Tooltip("While the hamlet has fewer than 2 grown beasts of its own (and room), it gets one every this many game days (0: never).")]
    [SerializeField] float restockIntervalDays = 3f;

    /// <summary>Slots whose beast was seen dying (saved dead).</summary>
    readonly HashSet<int> deadSlots = new HashSet<int>();
    /// <summary>Last state of each living beast (a beast gone without dying comes back in it).</summary>
    readonly Dictionary<int, DomesticBeastState> lastSeen = new Dictionary<int, DomesticBeastState>();
    float nextRestockMinute = -1f;
    float nextRestockCheck;
    float nextVanishCheck;
    /// <summary>Hidden copy of a placed beast, under an inactive holder (never awake, never in DomesticAnimal.All).</summary>
    DomesticAnimal template;
    Vector3 templateScale = Vector3.one;

    /// <summary>Game minute of the next beast the hamlet gets; -1: none due (console).</summary>
    public float NextRestockMinute => nextRestockMinute;
    /// <summary>Beasts of this pen seen dying (console).</summary>
    public int DeadCount => deadSlots.Count;

    void MakeTemplate(DomesticAnimal source)
    {
        if (template != null || source == null) return;
        var holder = new GameObject("BeastTemplate");
        holder.SetActive(false);   // the copy under it never wakes up
        holder.transform.SetParent(transform, false);
        GameObject go = Instantiate(source.gameObject, holder.transform);
        go.name = BaseName(source.name);
        template = go.GetComponent<DomesticAnimal>();
        templateScale = source.PlacedScale;
    }

    /// <summary>What a new beast is copied from: the hidden template, else a living beast of the hamlet.</summary>
    DomesticAnimal Template() => template != null ? template : FirstLiving();

    Vector3 ScaleOf(DomesticAnimal source) => source == template ? templateScale : source.PlacedScale;

    /// <summary>A point on the ground in the middle of the pen.</summary>
    Vector3 RandomInPen()
    {
        Vector2 o = Random.insideUnitCircle * WanderRadius * 0.5f;
        Vector3 p = Centre + new Vector3(o.x, 0f, o.y);
        if (Physics.Raycast(p + Vector3.up * 10f, Vector3.down, out RaycastHit hit, 30f, ~0, QueryTriggerInteraction.Ignore))
            p.y = hit.point.y;
        return p;
    }

    // ───────────────────────── Deaths ─────────────────────────

    /// <summary>A beast of this pen died (DomesticAnimal, once): kept dead in the save, the keeper knows why.</summary>
    internal void NoteDeath(DomesticAnimal a)
    {
        if (a == null || a.Slot < 0 || !deadSlots.Add(a.Slot)) return;
        lastSeen.Remove(a.Slot);
        if (led == a) Release();
        string cause = DeathCause(a);
        if (Log) Debug.Log($"[Domestic] Enclos {Id} : {a.name} est morte ({cause}).");
        if (!isActiveAndEnabled) return;   // scene unloading
        string what = a.IsOwned ? "La bête de bât du voyageur, en pension à l'enclos," : "Une bête de bât de l'enclos";
        TellKeeper($"{what} est morte ({cause}).", DeathBubble(a));
    }

    static string DeathCause(DomesticAnimal a)
    {
        if (a.KilledByPlayer) return "abattue par le voyageur";
        Carcass c = a.GetComponent<Carcass>();
        if (c != null && c.KillerSpecies != CreatureSpeciesId.Unknown) return "tuée par " + HamletDefence.Noun(c.KillerSpecies);
        if (c != null && c.KilledByHuman) return "abattue par un chasseur";
        AnimalRecord r = a.Life != null ? a.Life.Record : null;
        if (r != null && r.ageDays >= r.lifespanDays) return "de vieillesse";
        return "de faim ou de maladie";
    }

    static string DeathBubble(DomesticAnimal a)
    {
        if (a.KilledByPlayer) return "Notre bête… abattue ! Qui a fait ça ?";
        Carcass c = a.GetComponent<Carcass>();
        if (c != null && c.KillerSpecies != CreatureSpeciesId.Unknown)
        {
            string noun = HamletDefence.Noun(c.KillerSpecies);
            return char.ToUpper(noun[0]) + noun.Substring(1) + " a tué une de nos bêtes !";
        }
        return "Une de nos bêtes est morte…";
    }

    /// <summary>A note for the keeper's next conversation, and a bubble when he is outside near the pen.</summary>
    void TellKeeper(string fact, string bubble)
    {
        NPCRoutine k = keeper;
        if (k == null) return;
        if (AIDialogueManager.Instance != null) AIDialogueManager.Instance.InjectContextForNPC(k.NpcName, fact);
        Vector3 d = k.transform.position - Centre;
        d.y = 0f;
        if (!string.IsNullOrEmpty(bubble) && d.magnitude <= KeeperBubbleMeters && KeeperOutside())
            SpeechBubbles.Show(k.transform, bubble, KeeperBubbleSeconds);
    }

    // ───────────────────────── Gone without dying ─────────────────────────

    void UpdateVanished()
    {
        if (!slotsReady || Time.time < nextVanishCheck) return;
        nextVanishCheck = Time.time + VanishCheckSeconds;
        List<int> gone = null;
        foreach (KeyValuePair<int, DomesticAnimal> kv in slots)
        {
            DomesticAnimal a = kv.Value;
            if (ReferenceEquals(a, null) || deadSlots.Contains(kv.Key)) continue;   // none, or seen dying
            if (a == null) { (gone ??= new List<int>()).Add(kv.Key); continue; }    // destroyed, no death seen
            if (a.Life != null && a.Life.IsBound && !a.Life.IsDead) lastSeen[kv.Key] = a.CaptureState(kv.Key, bornSlots.Contains(kv.Key));
        }
        if (gone == null) return;
        DomesticAnimal source = Template();
        foreach (int slot in gone)
        {
            Debug.LogWarning($"[Domestic] Enclos {Id} : la bête du slot {slot} a disparu sans mourir (détruite par un autre système) : elle revient.");
            if (source == null) { slots.Remove(slot); continue; }
            bool wasBorn = bornSlots.Contains(slot);
            lastSeen.TryGetValue(slot, out DomesticBeastState s);
            if (s == null) s = new DomesticBeastState { slot = slot, born = wasBorn, position = RandomInPen(), yaw = Random.Range(0f, 360f) };
            DomesticAnimal back = Spawn(slot, source, s.position, s.yaw);
            if (!wasBorn) bornSlots.Remove(slot);
            back.ApplyState(s);
        }
    }

    // ───────────────────────── Restock ─────────────────────────

    void UpdateRestock()
    {
        if (restockIntervalDays <= 0f || Time.time < nextRestockCheck || GameClock.Instance == null) return;
        nextRestockCheck = Time.time + RestockCheckSeconds;
        EnsureSlots();
        float now = GameClock.Instance.TotalMinutes;
        if (!NeedsRestock(out _, out _)) { nextRestockMinute = -1f; return; }
        if (nextRestockMinute < 0f) { nextRestockMinute = now + restockIntervalDays * MinutesPerDay; return; }
        if (now >= nextRestockMinute) TryRestock(out _);
    }

    /// <summary>Fewer than <see cref="MinAdultsForBirth"/> grown beasts of the hamlet's own, room in the pen, something to copy.</summary>
    bool NeedsRestock(out int adults, out int herd)
    {
        Collect(beasts);
        adults = 0;
        herd = 0;
        foreach (DomesticAnimal a in beasts)
        {
            if (a.IsOwned) continue;   // the traveller's (in pension): not the hamlet's herd
            herd++;
            if (!a.Life.IsJuvenile) adults++;
        }
        return adults < MinAdultsForBirth && herd < Capacity && Template() != null;
    }

    /// <summary>
    /// The world request: the hamlet gets a grown beast now (checks the need, pays from its stores, the beast arrives in
    /// the pen, the keeper is told). The host calls it (ADR 0003); the restock countdown and the console too.
    /// </summary>
    public bool TryRestock(out string note)
    {
        EnsureSlots();
        if (!NeedsRestock(out int adults, out int herd))
        {
            note = Template() == null ? "aucune bête à copier" : herd >= Capacity ? "l'enclos est plein" : "le hameau a assez de bêtes adultes";
            nextRestockMinute = -1f;
            return false;
        }
        DomesticAnimal source = Template();
        string paid = PayForBeast();
        int slot = nextSlot++;
        Vector3 at = RandomInPen();
        DomesticAnimal a = Spawn(slot, source, at, Random.Range(0f, 360f));
        a.ApplyState(new DomesticBeastState { slot = slot, born = true, health = 1f, hunger = 0f, ageDays = -1f, position = at, yaw = a.transform.eulerAngles.y });
        float now = GameClock.Instance != null ? GameClock.Instance.TotalMinutes : 0f;
        nextRestockMinute = adults + 1 < MinAdultsForBirth && herd + 1 < Capacity ? now + restockIntervalDays * MinutesPerDay : -1f;
        note = $"une nouvelle bête de bât est arrivée à l'enclos ({paid})";
        Debug.Log($"[Domestic] Enclos {Id} : {a.name} arrive ({paid}), {adults + 1} adulte(s) au hameau.");
        TellKeeper($"Le hameau a obtenu une nouvelle bête de bât pour l'enclos ({paid}).", "Une nouvelle bête pour l'enclos !");
        return true;
    }

    /// <summary>The hamlet pays for the beast from its stores: hides, else food, else on credit (never blocks).</summary>
    string PayForBeast()
    {
        HamletStores store = Stores;
        if (store != null && store.Amount(HamletResource.Hides) >= RestockHides && store.TryTake(HamletResource.Hides, RestockHides, RestockSource))
            return $"échangée contre {RestockHides} peaux";
        if (store != null && store.Amount(HamletResource.Food) >= RestockFood && store.TryTake(HamletResource.Food, RestockFood, RestockSource))
            return $"échangée contre {RestockFood} parts de vivres";
        return "laissée à crédit par un éleveur de passage";
    }
}
