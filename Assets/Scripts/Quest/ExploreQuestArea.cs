using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// EXPLORE quests found from clues (piste « quêtes EXPLORE par indices », 2026-12-18). While the place is not
/// discovered, the maps, the compass and the HUD marker never point at it: they show a circle around it, offset
/// so the place is somewhere inside, and the journal gives the giver's description (distance and direction from
/// the nearest hamlet, high ground, water). Once the player is inside the wide circle, it narrows to a smaller
/// one. Entering the place itself still confirms the exploration (QuestObject marker, unchanged).
///
/// Stateless and deterministic: the offsets come from the quest id, the narrowing from where the player stands,
/// so nothing is saved and every player sees the same circles (each from his own position).
/// A place already discovered is shown exactly, as before.
/// </summary>
public static class ExploreQuestArea
{
    public const float WideRadius = 110f;
    public const float NarrowRadius = 45f;
    /// <summary>The place lies within this fraction of the radius from the circle's centre.</summary>
    const float OffsetFraction = 0.6f;

    static readonly Dictionary<string, string> clues = new Dictionary<string, string>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => clues.Clear();

    /// <summary>
    /// The circle to show for an EXPLORE quest whose place is still unknown. False for any other quest, a quest
    /// explored already (to report) or a place already discovered (shown exactly).
    /// </summary>
    public static bool TryGet(ActiveQuest quest, Vector3 playerPosition, out Vector3 center, out float radius, out QuestZone zone)
    {
        center = Vector3.zero;
        radius = 0f;
        zone = null;
        if (quest == null || quest.isCompleted || quest.questData == null || quest.questData.questType != QuestType.EXPLORE) return false;
        if (quest.currentProgress >= Mathf.Max(1, quest.questData.quantity)) return false;
        zone = quest.GetTargetZone();
        if (zone == null) zone = QuestZone.FindById(quest.questData.zoneName);
        if (zone == null || zone.IsDiscovered) return false;

        Vector3 place = zone.transform.position;
        uint hash = StableHash(quest.questId ?? zone.zoneName);
        Vector3 wide = place + Offset(hash, WideRadius * OffsetFraction);
        if (Flat(playerPosition, wide) <= WideRadius)
        {
            center = place + Offset(hash * 2654435761u + 97u, NarrowRadius * OffsetFraction);
            radius = NarrowRadius;
        }
        else
        {
            center = wide;
            radius = WideRadius;
        }
        center.y = place.y;
        return true;
    }

    /// <summary>
    /// The giver's description, for the journal: « D'après Oriane : à environ 400 m au nord-est de « Le Perche »,
    /// sur une hauteur. » Empty when the place is discovered or unknown. Computed once per quest (stable).
    /// </summary>
    public static string ClueFor(JournalQuest q)
    {
        if (q == null || q.questType != QuestType.EXPLORE || string.IsNullOrEmpty(q.zoneName)) return "";
        QuestZone zone = QuestZone.FindById(q.zoneName);
        if (zone == null || zone.IsDiscovered) return "";
        string key = q.questId ?? q.zoneName;
        if (clues.TryGetValue(key, out string clue)) return clue;

        Vector3 place = zone.transform.position;
        var parts = new List<string>();
        NPCHamlet hamlet = NearestOtherHamlet(place);
        if (hamlet != null)
        {
            Vector3 from = hamlet.GatheringPoint;
            float d = Flat(from, place);
            string name = string.IsNullOrEmpty(hamlet.ZoneId) ? "du hameau" : $"de « {QuestZone.DisplayNameFor(hamlet.ZoneId)} »";
            parts.Add(d < 150f ? $"tout près {name}" : $"à environ {Mathf.RoundToInt(d / 50f) * 50} m au {Direction(from, place)} {name}");
        }
        string relief = Relief(place);
        if (relief != null) parts.Add(relief);
        if (NearWater(place)) parts.Add("près de l'eau");

        string giver = string.IsNullOrEmpty(q.giverNPCName) ? null : TextFormatter.FormatName(q.giverNPCName);
        clue = parts.Count == 0 ? "" : (giver != null ? $"D'après {giver} : " : "Indices : ") + string.Join(", ", parts) + ".";
        clues[key] = clue;
        return clue;
    }

    static NPCHamlet NearestOtherHamlet(Vector3 place)
    {
        NPCHamlet best = null;
        float bestD = float.MaxValue;
        var all = NPCHamlet.All;
        for (int i = 0; i < all.Count; i++)
        {
            if (all[i] == null) continue;
            float d = Flat(all[i].GatheringPoint, place);
            if (d < 80f || d >= bestD) continue;   // the place itself may be a hamlet: describe it from another one
            best = all[i];
            bestD = d;
        }
        return best;
    }

    /// <summary>« sur une hauteur » / « au creux d'un vallon » / null, from the terrain around (read only).</summary>
    static string Relief(Vector3 place)
    {
        if (!TryHeight(place.x, place.z, out float h)) return null;
        float sum = 0f;
        int n = 0;
        for (int k = 0; k < 8; k++)
        {
            float a = k * Mathf.PI / 4f;
            if (!TryHeight(place.x + Mathf.Cos(a) * 100f, place.z + Mathf.Sin(a) * 100f, out float r)) continue;
            sum += r;
            n++;
        }
        if (n < 4) return null;
        float rise = h - sum / n;
        if (rise > 12f) return "sur une hauteur";
        if (rise < -12f) return "au creux d'un vallon";
        return null;
    }

    static bool NearWater(Vector3 place)
    {
        if (!WaterLevel.IsAvailable) return false;
        float water = WaterLevel.Height;
        for (int k = 0; k < 12; k++)
        {
            float a = k * Mathf.PI / 6f;
            for (float d = 15f; d <= 60f; d += 15f)
                if (TryHeight(place.x + Mathf.Cos(a) * d, place.z + Mathf.Sin(a) * d, out float h) && h < water) return true;
        }
        return false;
    }

    static bool TryHeight(float x, float z, out float height)
    {
        foreach (Terrain t in Terrain.activeTerrains)
        {
            if (t == null || t.terrainData == null) continue;
            Vector3 o = t.GetPosition();
            Vector3 s = t.terrainData.size;
            if (x < o.x || z < o.z || x > o.x + s.x || z > o.z + s.z) continue;
            height = t.SampleHeight(new Vector3(x, 0f, z)) + o.y;
            return true;
        }
        height = 0f;
        return false;
    }

    static Vector3 Offset(uint hash, float maxDistance)
    {
        float angle = (hash % 3600u) / 3600f * Mathf.PI * 2f;
        float dist = maxDistance * (0.45f + 0.55f * ((hash / 3600u) % 1000u) / 1000f);
        return new Vector3(Mathf.Cos(angle) * dist, 0f, Mathf.Sin(angle) * dist);
    }

    static readonly string[] Directions = { "nord", "nord-est", "est", "sud-est", "sud", "sud-ouest", "ouest", "nord-ouest" };

    static string Direction(Vector3 from, Vector3 to)
    {
        float angle = Mathf.Atan2(to.x - from.x, to.z - from.z) * Mathf.Rad2Deg;   // +Z = north
        return Directions[Mathf.RoundToInt(Mathf.Repeat(angle, 360f) / 45f) % 8];
    }

    static uint StableHash(string s)
    {
        uint h = 2166136261u;
        foreach (char c in s) { h ^= c; h *= 16777619u; }
        return h;
    }

    static float Flat(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x, dz = a.z - b.z;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }
}
