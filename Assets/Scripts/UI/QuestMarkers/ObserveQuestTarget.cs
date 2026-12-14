using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Where to point for an OBSERVE quest whose token has no zone (« n'importe
/// où » : the AI's zone was dropped because the species does not live there).
/// Target = the quest zone closest to the nearest living animal of the species
/// (its current haunt), else the animal itself. Shared by the 3D quest marker
/// and the maps. Cached briefly: animals move, but slowly at map scale.
/// </summary>
public static class ObserveQuestTarget
{
    const float RefreshSeconds = 2f;
    const float ZoneRadius = 80f;

    struct Entry
    {
        public float time;
        public bool found;
        public Vector3 position;
        public string placeName;
    }

    static readonly Dictionary<string, Entry> cache = new Dictionary<string, Entry>();

    /// <summary>True when the quest is an unfinished zone-less OBSERVE with a reachable animal.</summary>
    public static bool TryGet(ActiveQuest quest, Vector3 from, out Vector3 position, out string placeName)
    {
        position = Vector3.zero;
        placeName = null;
        if (quest == null || quest.questData == null || quest.isCompleted) return false;
        if (quest.questData.questType != QuestType.OBSERVE) return false;
        if (quest.currentProgress >= quest.questData.quantity) return false;
        if (!string.IsNullOrEmpty(quest.questData.zoneName) && QuestZone.FindById(quest.questData.zoneName) != null) return false;

        if (!cache.TryGetValue(quest.questId, out Entry e) || Time.unscaledTime - e.time > RefreshSeconds)
        {
            e = Compute(quest.questData.objectName, from);
            e.time = Time.unscaledTime;
            cache[quest.questId] = e;
        }
        position = e.position;
        placeName = e.placeName;
        return e.found;
    }

    static Entry Compute(string speciesId, Vector3 from)
    {
        var e = new Entry();
        if (!FaunaSpeciesRegistry.TryParse(speciesId, out CreatureSpeciesId species)) return e;

        CreatureBrain nearest = null;
        float best = float.MaxValue;
        IReadOnlyList<CreatureBrain> creatures = CreatureBrain.Active;
        for (int i = 0; i < creatures.Count; i++)
        {
            CreatureBrain c = creatures[i];
            if (c == null || (c.Life != null && c.Life.IsDead)) continue;
            if (FaunaNotebook.SpeciesOf(c) != species) continue;
            float d = (c.transform.position - from).sqrMagnitude;
            if (d < best) { best = d; nearest = c; }
        }
        if (nearest == null) return e;

        e.found = true;
        Vector3 animal = nearest.transform.position;
        QuestZone zone = QuestManagerHelper.FindClosestZoneTo(animal);
        if (zone != null && (zone.transform.position - animal).sqrMagnitude <= ZoneRadius * ZoneRadius)
        {
            e.position = zone.transform.position;
            e.placeName = zone.DisplayName;
        }
        else
        {
            e.position = animal;
        }
        return e;
    }
}
