using UnityEngine;

/// <summary>
/// Where the news come from (Lot 3b): a hamlet store crossing a threshold (shortage, surplus) is
/// known at once by its residents; a happening watched or a creature met is known by the NPC
/// that saw it. The exchange in chats (<see cref="NPCFactExchange"/>) carries them further.
/// A resident also keeps a shortage in its long memory (<see cref="NPCMemoryStore.AddSelfFact"/>).
/// No component to place: subscribes at launch.
/// </summary>
public static class NPCFactSeeder
{
    /// <summary>Below this level a resource « manque » (same threshold as HamletStores.Describe).</summary>
    public const float ShortageLevel = 0.2f;
    /// <summary>A shortage is over (residents forget it) above this level.</summary>
    public const float RecoveredLevel = 0.4f;
    /// <summary>Above this level the hamlet has plenty to spare.</summary>
    public const float SurplusLevel = 0.85f;

    // Store changes made by these sources are setups, not news (new game, load). The console is news (tests).
    static readonly string[] SilentSources = { "nouvelle partie", "chargement" };

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Subscribe()
    {
        HamletStores.Changed -= OnStoreChanged;
        HamletStores.Changed += OnStoreChanged;
        NPCRoutine.Happened -= OnHappened;
        NPCRoutine.Happened += OnHappened;
        NPCCreatureMemory.Recorded -= OnCreatureMemory;
        NPCCreatureMemory.Recorded += OnCreatureMemory;
    }

    // ───────────────────────── Hamlet stores ─────────────────────────

    static void OnStoreChanged(HamletStores store, HamletResource res, int delta, string source)
    {
        if (store == null || delta == 0 || IsSilent(source)) return;
        int capacity = store.Capacity(res);
        if (capacity <= 0) return;
        float after = store.Level01(res);
        float before = Mathf.Clamp01((store.Amount(res) - delta) / (float)capacity);
        string subject = res.ToString();
        string hamlet = HamletLabel.Of(store.ZoneId);

        if (before >= ShortageLevel && after < ShortageLevel)
            SeedResidents(store.ZoneId, NPCFactKind.Shortage, subject, $"{ShortText(res)} à « {hamlet} »", true, res);
        else if (before < RecoveredLevel && after >= RecoveredLevel)
            foreach (NPCRoutine r in HamletLabel.Residents(store.ZoneId))
                NPCFactBook.Forget(r.NpcName, NPCFactKind.Shortage, store.ZoneId, subject);

        if (before <= SurplusLevel && after > SurplusLevel)
            SeedResidents(store.ZoneId, NPCFactKind.Surplus, subject, $"« {hamlet} » a {SurplusText(res)} en réserve", false, res);
        else if (before > SurplusLevel && after <= SurplusLevel)
            foreach (NPCRoutine r in HamletLabel.Residents(store.ZoneId))
                NPCFactBook.Forget(r.NpcName, NPCFactKind.Surplus, store.ZoneId, subject);
    }

    static void SeedResidents(string zoneId, NPCFactKind kind, string subject, string text, bool remember, HamletResource res)
    {
        float now = NPCDayLogs.Now;
        foreach (NPCRoutine r in HamletLabel.Residents(zoneId))
        {
            string who = r.NpcName;
            NPCFactBook.Learn(who, new NPCFact { kind = kind, zoneId = zoneId, subject = subject, text = text, gameMinute = now, origin = who, hops = 0 });
            if (remember && AIDialogueManager.Instance != null && GameClock.Instance != null)
                AIDialogueManager.Instance.Memory.AddSelfFact(who, $"Jour {GameClock.Instance.Day} : {ShortText(res)} au hameau.");
        }
    }

    static bool IsSilent(string source)
    {
        if (string.IsNullOrEmpty(source)) return false;
        string s = source.ToLowerInvariant();
        foreach (string silent in SilentSources)
            if (s.Contains(silent)) return true;
        return false;
    }

    static string ShortText(HamletResource r)
    {
        switch (r)
        {
            case HamletResource.Food: return "les vivres manquent";
            case HamletResource.Firewood: return "le bois manque";
            case HamletResource.Hides: return "les peaux manquent";
            case HamletResource.Fodder: return "le fourrage manque";
            default: return "les herbes manquent";
        }
    }

    static string SurplusText(HamletResource r)
    {
        switch (r)
        {
            case HamletResource.Food: return "des vivres";
            case HamletResource.Firewood: return "du bois";
            case HamletResource.Hides: return "des peaux";
            case HamletResource.Fodder: return "du foin";
            default: return "des herbes";
        }
    }

    // ───────────────────────── Seen by an NPC ─────────────────────────

    static void OnHappened(NPCRoutine routine, RoutineHappening h)
    {
        if (routine == null || h.kind != RoutineHappeningKind.WentToWatch || string.IsNullOrEmpty(h.label)) return;
        string who = routine.NpcName;
        QuestZone zone = QuestManagerHelper.FindClosestZoneTo(routine.transform.position);
        NPCFactBook.Learn(who, new NPCFact
        {
            kind = NPCFactKind.Sighting, zoneId = zone != null ? zone.zoneName : "", subject = h.label,
            text = $"on a vu {h.label} {h.where}".TrimEnd(), gameMinute = NPCDayLogs.Now, origin = who, hops = 0
        });
    }

    static void OnCreatureMemory(string npcName, CreatureSpeciesId species, bool aboutPlayer, CreatureIncidentKind kind, string location)
    {
        if (string.IsNullOrEmpty(npcName) || species == CreatureSpeciesId.Unknown) return;
        string creature = CreatureSpecies.WithArticle(species);
        NPCFact fact = aboutPlayer
            ? new NPCFact { kind = NPCFactKind.Event, subject = "player:" + species,
                            text = $"le voyageur s'est fait {(kind == CreatureIncidentKind.Bitten ? "mordre" : "poursuivre")} par {creature} {location}".TrimEnd() }
            : new NPCFact { kind = NPCFactKind.Sighting, subject = species.ToString(),
                            text = $"{creature} rôde {location}".TrimEnd() };
        GameObject npc = QuestManagerHelper.FindExistingNPCByName(npcName);
        QuestZone zone = npc != null ? QuestManagerHelper.FindClosestZoneTo(npc.transform.position) : null;
        fact.zoneId = zone != null ? zone.zoneName : "";
        fact.gameMinute = NPCDayLogs.Now;
        fact.origin = npcName;
        fact.hops = 0;
        NPCFactBook.Learn(npcName, fact);
    }
}
