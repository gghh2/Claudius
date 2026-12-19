using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// What the player saw at the place of an EXPLORE quest, for the giver's AI when he comes back to report
/// (BUG-20261218-105415 « les missions d'exploration, on devrait rendre compte au PNJ »). Read by
/// <see cref="QuestTurnInPrompt"/> (welcome and system note of the giver's chat) and by the giver's memory of the
/// hand-in (<see cref="QuestJournal"/>).
/// - The observations come from the kind of place (ruins, wild landmark, settlement...), realistic, and are drawn from the
///   quest id: the same report on every query and after a load, with nothing saved.
/// - Facts of the world now: the people standing there (their names), the name of the place.
/// </summary>
public static class ExplorationReport
{
    static readonly string[] RuinsNotes =
    {
        "des murs effondrés envahis par les racines",
        "un passage dont la voûte tient encore",
        "des pierres taillées éparpillées dans les fougères",
        "les traces d'un ancien foyer sous les gravats",
        "des marches usées qui descendent vers une salle comblée",
        "des empreintes de bêtes dans la boue, entre les blocs",
        "un pan de mur couvert de mousse, gravé de signes effacés",
        "un coin à l'abri du vent où quelqu'un a dormi il n'y a pas longtemps",
    };

    static readonly string[] WildNotes =
    {
        "des empreintes fraîches de grosses bêtes",
        "une coulée où le gibier passe pour aller boire",
        "des arbres écorcés à hauteur d'épaule",
        "un point d'eau clair au pied des rochers",
        "des ossements blanchis dans les herbes",
        "un sentier de bêtes qui grimpe vers les hauteurs",
        "des fientes et des plumes sous un grand arbre",
        "un sol retourné, comme fouillé par un animal",
    };

    static readonly string[] SettledNotes =
    {
        "des abris en bon état et un feu entretenu",
        "des réserves rangées sous une bâche",
        "un sentier bien battu qui mène à l'eau",
        "des outils laissés près des abris",
        "une palissade à reprendre par endroits",
        "des traces de bêtes autour des réserves",
    };

    /// <summary>
    /// The report for <paramref name="q"/>, or null when it is no EXPLORE quest. Same text on every call for one quest.
    /// </summary>
    public static string Describe(JournalQuest q)
    {
        if (q == null || q.questType != QuestType.EXPLORE) return null;
        QuestZone zone = FindZone(q.zoneName);
        string place = zone != null ? zone.DisplayName : TextFormatter.FormatName(q.zoneName ?? "");
        if (string.IsNullOrEmpty(place)) place = "le lieu indiqué";

        string[] pool = zone == null ? RuinsNotes
            : zone.zoneType == QuestZoneType.Ruins ? RuinsNotes
            : zone.IsWild ? WildNotes
            : SettledNotes;
        var rng = new System.Random(StableHash(q.questId));
        int a = rng.Next(pool.Length);
        int b = (a + 1 + rng.Next(pool.Length - 1)) % pool.Length;

        string report = $"Le voyageur est allé à « {place} ». Il y a vu {pool[a]}, et {pool[b]}.";
        string people = SettlersAt(zone);
        if (people != null) report += " " + people;
        return report;
    }

    /// <summary>The zone by its id, else by its display name (the journal may hold either).</summary>
    static QuestZone FindZone(string name)
    {
        QuestZone zone = QuestZone.FindById(name);
        if (zone != null || string.IsNullOrWhiteSpace(name)) return zone;
        string wanted = QuestTokenDetector.NormalizeForMatch(name);
        foreach (QuestZone z in Object.FindObjectsByType<QuestZone>(FindObjectsSortMode.None))
            if (z != null && QuestTokenDetector.NormalizeForMatch(z.DisplayName) == wanted) return z;
        return null;
    }

    /// <summary>People standing at the place now (names), or null.</summary>
    static string SettlersAt(QuestZone zone)
    {
        if (zone == null) return null;
        float reach = Mathf.Max(25f, zone.spawnRadius * 1.5f);
        var names = new List<string>();
        foreach (NPC npc in Object.FindObjectsByType<NPC>(FindObjectsSortMode.None))
        {
            if (npc == null || string.IsNullOrEmpty(npc.npcName) || npc.GetComponent<QuestObject>() != null) continue;
            Vector3 d = npc.transform.position - zone.transform.position;
            d.y = 0f;
            if (d.magnitude <= reach) names.Add(TextFormatter.FormatName(npc.npcName));
        }
        if (names.Count == 0) return null;
        if (names.Count > 4) return $"Des colons s'y trouvent en ce moment ({names.Count} personnes, dont {string.Join(", ", names.GetRange(0, 3))}).";
        return $"Sur place, il a croisé {string.Join(", ", names)}.";
    }

    /// <summary>FNV-1a of the id: a seed that does not change from a run to the next (string.GetHashCode may).</summary>
    static int StableHash(string s)
    {
        unchecked
        {
            uint h = 2166136261;
            foreach (char c in s ?? "") h = (h ^ c) * 16777619;
            return (int)(h & 0x7fffffff);
        }
    }
}
