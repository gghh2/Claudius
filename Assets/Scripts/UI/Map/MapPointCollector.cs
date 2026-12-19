using System.Collections.Generic;
using UnityEngine;

/// <summary>What a map point stands for (icon and colour come from <see cref="MapIcons"/>).</summary>
public enum MapPointKind { Place, Quest, Npc, Fauna, Hamlet, Landmark }

/// <summary>One thing drawn on the mini-map or the world map.</summary>
public struct MapPoint
{
    public MapPointKind kind;
    public Vector3 position;
    /// <summary>Quest points: the quest, so the world map can track it on click. Empty otherwise.</summary>
    public string questId;
    /// <summary>Text shown next to the icon on the world map (may be empty).</summary>
    public string label;
    /// <summary>Tracked quest: drawn larger.</summary>
    public bool highlighted;
    /// <summary>Hamlet: its zone key (HamletStores), for the reputation gauge. Empty otherwise.</summary>
    public string zoneId;
    /// <summary>Approximate area (m) drawn around the point (EXPLORE quest by clues, ExploreQuestArea); 0 = a spot.</summary>
    public float radius;
}

/// <summary>
/// Gathers what the maps show, in one place so the mini-map and the world map
/// agree: discovered places (QuestZone, saved through PlaceDiscovery), active
/// quest objectives, and the NPCs / animals the player can currently perceive.
///
/// Perception is limited on purpose: NPCs within <see cref="NpcRadius"/>,
/// animals within <see cref="FaunaRadius"/>, which grows with the binoculars
/// and the fauna scanner (Scripts/Economy).
/// </summary>
public static class MapPointCollector
{
    /// <summary>NPCs are noticed within this distance (m).</summary>
    public const float NpcRadius = 60f;
    /// <summary>Animals noticed with the naked eye (m).</summary>
    public const float BaseFaunaRadius = 35f;
    /// <summary>Animals noticed when the player owns the binoculars (m).</summary>
    public const float BinocularsFaunaRadius = 70f;
    /// <summary>
    /// Was the radius of the naturalist guide. Since it became the notebook everyone starts with (2026-12-18), it no
    /// longer widens the map (the binoculars would be worthless). Kept for reference.
    /// </summary>
    public const float ScannerFaunaRadius = 110f;

    const float NpcCacheSeconds = 0.5f;
    static NPC[] npcCache = new NPC[0];
    static float npcCacheTime = -1f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        npcCache = new NPC[0];
        npcCacheTime = -1f;
        wreck = null;
        nextWreckLookup = 0f;
    }

    /// <summary>Detection radius for animals, from the owned equipment.</summary>
    public static float FaunaRadius
    {
        get
        {
            if (Owns(EquipmentCatalog.Binoculars)) return BinocularsFaunaRadius;
            return BaseFaunaRadius;
        }
    }

    /// <summary>Where the current fauna radius comes from, for the map legend.</summary>
    public static string FaunaRadiusSource
    {
        get
        {
            if (Owns(EquipmentCatalog.Binoculars)) return "jumelles";
            return "à l'œil nu";
        }
    }

    static bool Owns(string id) => PlayerRegistry.LocalEquipment != null && PlayerRegistry.LocalEquipment.Has(id);

    // ---------- Places ----------

    /// <summary>Every discovered QuestZone, labelled with its display name.</summary>
    public static void CollectPlaces(List<MapPoint> into)
    {
        foreach (QuestZone zone in Object.FindObjectsByType<QuestZone>(FindObjectsSortMode.None))
        {
            if (zone == null) continue;
            // Told by an NPC, not visited yet (PlaceTales): on the map with who told it.
            if (!zone.IsDiscovered && PlaceTales.IsTold(zone))
            {
                into.Add(new MapPoint { kind = MapPointKind.Place, position = zone.transform.position, label = PlaceTales.LabelOf(zone) });
                continue;
            }
            if (!zone.IsDiscovered) continue;
            into.Add(new MapPoint { kind = MapPointKind.Place, position = zone.transform.position, label = zone.DisplayName });
        }
    }

    // ---------- Quests ----------

    /// <summary>
    /// One point per active quest: its target zone, or the giver once the
    /// objective is done (quest to hand in).
    /// </summary>
    public static void CollectQuests(List<MapPoint> into)
    {
        // Gathering goal of a recipe (PlayerCraftGoal): a followed point, drawn like the tracked quest.
        if (TryGetCraftGoalTarget(out Vector3 gatherAt, out string gatherLabel))
            into.Add(new MapPoint { kind = MapPointKind.Quest, position = gatherAt, label = gatherLabel, highlighted = true, questId = PlayerCraftGoal.MapId });

        QuestManager manager = QuestManager.Instance;
        if (manager == null || manager.activeQuests == null) return;

        List<JournalQuest> journal = QuestJournal.Instance != null ? QuestJournal.Instance.GetActiveQuests() : null;
        JournalQuest tracked = QuestJournal.Instance != null ? QuestJournal.Instance.GetTrackedQuest() : null;

        foreach (ActiveQuest quest in manager.activeQuests)
        {
            if (!TryLocate(quest, journal, out Vector3 position, out string label)) continue;
            float area = ExploreQuestArea.TryGet(quest, PlayerPositionOrZero(), out _, out float r, out _) ? r : 0f;
            into.Add(new MapPoint
            {
                kind = MapPointKind.Quest,
                position = position,
                label = label,
                highlighted = tracked != null && tracked.questId == quest.questId,
                questId = quest.questId,
                radius = area,
            });
        }
    }

    /// <summary>
    /// Where the map should point for one active quest (same rule as the quest
    /// markers): its target, or its giver once the objective is done. False if
    /// the quest is not active or has nothing to locate.
    /// </summary>
    public static bool TryGetQuestTarget(string questId, out Vector3 position, out string label)
    {
        position = Vector3.zero;
        label = null;
        if (questId == PlayerCraftGoal.MapId) return TryGetCraftGoalTarget(out position, out label);
        QuestManager manager = QuestManager.Instance;
        if (string.IsNullOrEmpty(questId) || manager == null || manager.activeQuests == null) return false;
        List<JournalQuest> journal = QuestJournal.Instance != null ? QuestJournal.Instance.GetActiveQuests() : null;
        foreach (ActiveQuest quest in manager.activeQuests)
            if (quest != null && quest.questId == questId) return TryLocate(quest, journal, out position, out label);
        return false;
    }

    /// <summary>The gathering goal's node (PlayerCraftGoal), labelled « Ramasser des branches · Hotte d'osier ».</summary>
    static bool TryGetCraftGoalTarget(out Vector3 position, out string label)
    {
        PlayerCraftGoal goal = PlayerCraftGoal.LocalActive;
        if (goal == null || !goal.TryGetTarget(out position, out string verb)) { position = Vector3.zero; label = null; return false; }
        label = verb + " · " + goal.Recipe.displayName;
        return true;
    }

    static bool TryLocate(ActiveQuest quest, List<JournalQuest> journal, out Vector3 position, out string label)
    {
        position = Vector3.zero;
        label = null;
        if (quest == null || quest.isCompleted || quest.questData == null) return false;
        string title = TitleOf(quest, journal);

        if (quest.currentProgress >= quest.questData.quantity)
        {
            NPC giver = FindNpc(quest.giverNPCName);
            if (giver == null) return false;
            position = giver.transform.position;
            label = "Rendre : " + title;
            return true;
        }

        // HUNT: the beast's territory, approximately (its zoneName is the hamlet it prowls around, not the goal).
        if (quest.questData.questType == QuestType.HUNT)
        {
            if (!HuntQuestRules.TryGetArea(quest, out position, out _)) return false;
            label = title;
            return true;
        }

        // EXPLORE by clues: a circle around the place, never the place itself, until it is discovered.
        if (ExploreQuestArea.TryGet(quest, PlayerPositionOrZero(), out Vector3 areaCenter, out _, out _))
        {
            position = areaCenter;
            label = title + " (secteur approximatif)";
            return true;
        }

        QuestZone zone = quest.GetTargetZone();
        if (zone == null) zone = QuestZone.FindById(quest.questData.zoneName);
        if (zone != null) position = zone.transform.position;
        else if (!ObserveQuestTarget.TryGet(quest, PlayerPositionOrZero(), out position, out _)) return false;
        label = title;
        return true;
    }

    static Vector3 PlayerPositionOrZero()
    {
        GameObject player = PlayerRegistry.LocalObject;
        return player != null ? player.transform.position : Vector3.zero;
    }

    static string TitleOf(ActiveQuest quest, List<JournalQuest> journal)
    {
        if (journal != null)
        {
            foreach (JournalQuest j in journal)
                if (j != null && j.questId == quest.questId && !string.IsNullOrWhiteSpace(j.questTitle)) return j.questTitle;
        }
        if (!string.IsNullOrWhiteSpace(quest.questData.description)) return quest.questData.description;
        return TextFormatter.FormatName(quest.questData.objectName);
    }

    // ---------- Hamlets and points of interest ----------

    /// <summary>Scene object of the colony ship wreck (east shore), a point of interest.</summary>
    const string WreckObjectName = "ShuttleWreck";
    const string WreckLabel = "Épave du vaisseau";
    /// <summary>A hamlet or landmark appears once its spot has been explored (fog of war).</summary>
    const float SeenThreshold = 0.5f;

    static GameObject wreck;
    static float nextWreckLookup;

    /// <summary>
    /// Hamlets (NPCHamlet) and the wreck, once the player has explored their
    /// spot: the exploration mask is saved, so they stay on the map.
    /// </summary>
    public static void CollectLandmarks(List<MapPoint> into)
    {
        IReadOnlyList<NPCHamlet> hamlets = NPCHamlet.All;
        for (int i = 0; i < hamlets.Count; i++)
        {
            NPCHamlet hamlet = hamlets[i];
            if (hamlet == null) continue;
            Vector3 pos = hamlet.GatheringPoint;
            if (MapExploration.Explored(pos) < SeenThreshold) continue;
            string zone = string.IsNullOrEmpty(hamlet.ZoneId) ? "" : QuestZone.DisplayNameFor(hamlet.ZoneId);
            into.Add(new MapPoint { kind = MapPointKind.Hamlet, position = pos, label = zone.Length > 0 ? "Hameau (" + zone + ")" : "Hameau",
                                    zoneId = HamletStores.KeyOf(hamlet) });
        }

        if (wreck == null && Time.unscaledTime >= nextWreckLookup)
        {
            nextWreckLookup = Time.unscaledTime + 5f;
            wreck = GameObject.Find(WreckObjectName);
        }
        if (wreck != null && MapExploration.Explored(wreck.transform.position) >= SeenThreshold)
            into.Add(new MapPoint { kind = MapPointKind.Landmark, position = wreck.transform.position, label = WreckLabel });

        // Hidden discoveries the player found (viewpoints, waterfalls, dens, old bones).
        HiddenDiscoveries.CollectMapPoints(into);
    }

    // ---------- NPCs and animals ----------

    /// <summary>NPCs within <see cref="NpcRadius"/> and animals within <see cref="FaunaRadius"/> of <paramref name="center"/>.</summary>
    public static void CollectNearby(Vector3 center, List<MapPoint> into)
    {
        float npcSqr = NpcRadius * NpcRadius;
        foreach (NPC npc in Npcs())
        {
            if (npc == null || !npc.isActiveAndEnabled) continue;
            Vector3 pos = npc.transform.position;
            if (FlatSqrDistance(pos, center) > npcSqr) continue;
            into.Add(new MapPoint { kind = MapPointKind.Npc, position = pos, label = npc.npcName });
        }

        float faunaRadius = FaunaRadius;
        // Debug « Afficher la faune »: every animal, any distance. Markers are drawn
        // above the fog layer on both maps, so the fog does not hide them either.
        float faunaSqr = GameSettings.DebugShowFauna ? float.MaxValue : faunaRadius * faunaRadius;
        IReadOnlyList<CreatureBrain> creatures = CreatureBrain.Active;
        for (int i = 0; i < creatures.Count; i++)
        {
            CreatureBrain brain = creatures[i];
            if (brain == null) continue;
            CreatureLife life = brain.Life;
            if (life != null && life.IsDead) continue;
            Vector3 pos = brain.transform.position;
            if (FlatSqrDistance(pos, center) > faunaSqr) continue;
            string label = life != null && life.Species != CreatureSpeciesId.Unknown ? FaunaSpeciesRegistry.DisplayName(life.Species) : "";
            into.Add(new MapPoint { kind = MapPointKind.Fauna, position = pos, label = label });
        }
    }

    static NPC[] Npcs()
    {
        if (npcCacheTime < 0f || Time.unscaledTime - npcCacheTime > NpcCacheSeconds)
        {
            npcCache = Object.FindObjectsByType<NPC>(FindObjectsSortMode.None);
            npcCacheTime = Time.unscaledTime;
        }
        return npcCache;
    }

    static NPC FindNpc(string npcName)
    {
        if (string.IsNullOrEmpty(npcName)) return null;
        foreach (NPC npc in Npcs())
            if (npc != null && npc.npcName == npcName) return npc;
        return null;
    }

    static float FlatSqrDistance(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x, dz = a.z - b.z;
        return dx * dx + dz * dz;
    }
}
