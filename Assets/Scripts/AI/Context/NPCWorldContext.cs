// Assets/Scripts/AI/Context/NPCWorldContext.cs
using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>
/// Short « what is going on around me » block for the chat prompt (French,
/// ~100 tokens): time of day (+ morning mist), predators near the NPC, and
/// where the player is coming from; then, for an NPC, what it lived today
/// (<see cref="NPCLifeContext"/>, ~80 tokens more). Chat call only.
/// </summary>
public static class NPCWorldContext
{
    const float DangerRadius = 150f;
    const float VeryCloseRadius = 50f;
    const int MaxDangerLines = 2;
    const float MistThreshold = 0.5f;
    /// <summary>A visit older than this (game minutes) is no longer « on arrive de ».</summary>
    public const float WhereaboutsMaxAgeMinutes = 180f;

    static readonly CreatureSpeciesId[] Predators =
    {
        CreatureSpeciesId.TRex, CreatureSpeciesId.Velociraptor, CreatureSpeciesId.Bear
    };

    /// <summary>The whole block (never null: the time line is always there when a clock exists).</summary>
    public static string Build(Vector3? npcPosition, string recentPlace) => Build(npcPosition, recentPlace, null);

    /// <summary>Same, plus the lived-experience lines of <paramref name="npcObject"/> (its day, hamlet, news, the player's looks).</summary>
    public static string Build(Vector3? npcPosition, string recentPlace, GameObject npcObject)
    {
        var sb = new StringBuilder();
        if (GameClock.Instance != null)
        {
            sb.Append("Contexte : nous sommes au ").Append(GameClock.Instance.FormatNow())
              .Append(" (").Append(GameClock.Instance.TimeOfDayLabel()).Append(')');
            if (!WeatherSystem.HasWeather && AmbienceDirector.Instance != null && AmbienceDirector.Instance.IsReady
                && AmbienceDirector.Instance.MistFactor > MistThreshold)
                sb.Append(", une brume matinale couvre le paysage");
            sb.AppendLine(". Ne donnez JAMAIS une autre heure si on vous la demande.");
            // Weather, felt at the NPC's place, and its trend (SPEC_meteo §4.3).
            string weather = WeatherSystem.PromptLine(npcPosition);
            if (weather != null) sb.AppendLine(weather);
        }

        if (npcPosition.HasValue)
        {
            string location = BuildLocationLine(npcPosition.Value);
            if (location != null) sb.AppendLine(location);
            // The danger line is a separate message (BuildDangerLine), so the
            // dialogue can tone it down once the NPC has given its warning.
        }

        if (!string.IsNullOrEmpty(recentPlace))
            sb.Append("Le voyageur arrive de ").Append(recentPlace).AppendLine(" (lieu naturel).");

        string life = NPCLifeContext.Build(npcObject);
        if (life != null) sb.AppendLine(life);

        // Artisans know what the player can make at their place (Lot C2: forge, hide rack, healer's fire).
        NPC npc = npcObject != null ? npcObject.GetComponent<NPC>() : null;
        string craft = npc != null ? CraftingCatalog.ArtisanLine(npc.npcRole) : null;
        if (craft != null) sb.AppendLine(craft);

        // Fishers know the best fishing spot of the moment (SPEC_peche §5.3).
        string fishing = npc != null ? FishStocks.FisherLine(npc.npcRole, npcPosition) : null;
        if (fishing != null) sb.AppendLine(fishing);

        if (sb.Length == 0) return null;
        sb.Append("Tenez-en compte naturellement si c'est pertinent, sans le rabâcher.");
        return sb.ToString();
    }

    /// <summary>
    /// « Lieu : vous êtes à « Local Ingénieur », sur la planète X. Lieux les plus
    /// proches : A (~200 m au nord), B (~350 m au sud-est). » Null without zones.
    /// Zone names go through <see cref="QuestZone.DisplayName"/> (custom display
    /// name, else <see cref="TextFormatter.FormatName"/> of the id).
    /// </summary>
    public static string BuildLocationLine(Vector3 npcPosition)
    {
        QuestZone[] zones = Object.FindObjectsByType<QuestZone>(FindObjectsSortMode.None);
        if (zones.Length == 0) return null;
        System.Array.Sort(zones, (a, b) =>
            (a.transform.position - npcPosition).sqrMagnitude.CompareTo((b.transform.position - npcPosition).sqrMagnitude));

        QuestZone here = zones[0];
        float hereDistance = Vector3.Distance(FlatPosition(here.transform.position), FlatPosition(npcPosition));
        bool inside = IsInside(here, npcPosition) || hereDistance <= InsideRadius;

        var sb = new StringBuilder("Lieu : vous êtes ");
        if (inside) sb.Append("à « ").Append(here.DisplayName).Append(" »");
        else if (hereDistance <= NearRadius) sb.Append("près de « ").Append(here.DisplayName).Append(" »");
        else sb.Append("en pleine nature, loin de tout lieu nommé");
        if (WorldLore.Instance != null && WorldLore.Instance.HasPlanetName)
            sb.Append(", sur la planète ").Append(WorldLore.Instance.PlanetName);
        sb.Append('.');

        var nearby = new List<string>();
        for (int i = 0; i < zones.Length && nearby.Count < MaxNearbyPlaces; i++)
        {
            QuestZone z = zones[i];
            if ((inside || hereDistance <= NearRadius) && z == here) continue;
            Vector3 offset = FlatPosition(z.transform.position) - FlatPosition(npcPosition);
            float distance = offset.magnitude;
            if (distance > NearbyPlacesRadius) break;
            nearby.Add($"{z.DisplayName} (~{RoundDistance(distance)} m {Direction(offset)})");
        }
        if (nearby.Count > 0)
            sb.Append(" Lieux les plus proches : ").Append(string.Join(", ", nearby)).Append('.');
        sb.Append(" Si on vous demande où l'on est, répondez avec ces noms exacts.");
        return sb.ToString();
    }

    const float InsideRadius = 40f;
    const float NearRadius = 120f;
    const float NearbyPlacesRadius = 600f;
    const int MaxNearbyPlaces = 2;

    static bool IsInside(QuestZone zone, Vector3 position)
    {
        Collider c = zone.GetComponent<Collider>();
        return c != null && c.enabled && c.bounds.Contains(position);
    }

    static Vector3 FlatPosition(Vector3 p) => new Vector3(p.x, 0f, p.z);

    static int RoundDistance(float meters) => meters < 100f
        ? Mathf.Max(10, Mathf.RoundToInt(meters / 10f) * 10)
        : Mathf.RoundToInt(meters / 50f) * 50;

    /// <summary>French compass direction of a flat offset (+Z = north, as on the minimap).</summary>
    static string Direction(Vector3 offset)
    {
        string[] names = { "au nord", "au nord-est", "à l'est", "au sud-est", "au sud", "au sud-ouest", "à l'ouest", "au nord-ouest" };
        float angle = Mathf.Atan2(offset.x, offset.z) * Mathf.Rad2Deg; // 0 = +Z, 90 = +X
        if (angle < 0f) angle += 360f;
        return names[Mathf.RoundToInt(angle / 45f) % 8];
    }

    /// <summary>« Danger près d'ici : un T-rex rôde tout près (dans le secteur « Gué ») ». Null if none.</summary>
    public static string BuildDangerLine(Vector3 npcPosition)
    {
        return BuildDangerLine(npcPosition, null);
    }

    /// <summary>Same, and fills <paramref name="species"/> with the species named in the line.</summary>
    public static string BuildDangerLine(Vector3 npcPosition, List<CreatureSpeciesId> species)
    {
        var nearest = new List<KeyValuePair<CreatureSpeciesId, float>>();
        var where = new Dictionary<CreatureSpeciesId, Vector3>();
        foreach (var predator in Predators)
        {
            if (TryNearest(predator, npcPosition, out float distance, out Vector3 position) && distance <= DangerRadius)
            {
                nearest.Add(new KeyValuePair<CreatureSpeciesId, float>(predator, distance));
                where[predator] = position;
            }
        }
        if (nearest.Count == 0) return null;
        nearest.Sort((a, b) => a.Value.CompareTo(b.Value));

        var parts = new List<string>();
        for (int i = 0; i < nearest.Count && i < MaxDangerLines; i++)
        {
            var speciesId = nearest[i].Key;
            if (species != null) species.Add(speciesId);
            string closeness = nearest[i].Value <= VeryCloseRadius ? "tout près" : "dans les environs";
            string subject = speciesId == CreatureSpeciesId.Velociraptor
                ? "des vélociraptors rôdent"
                : CreatureSpecies.WithArticle(speciesId) + " rôde";
            parts.Add($"{subject} {closeness} ({FaunaLore.DescribeLocation(where[speciesId])})");
        }
        // Small models repeat a salient danger every reply: cap it explicitly.
        return "Danger près de chez vous : " + string.Join(" ; ", parts) +
               ". Mettez en garde UNE fois au plus dans la conversation, pas à chaque réplique.";
    }

    /// <summary>Replaces the danger line once the NPC has given its warning.</summary>
    public const string DangerAlreadyToldLine =
        "Vous avez déjà mis le voyageur en garde contre les bêtes des environs : n'en reparlez plus, " +
        "sauf s'il vous pose la question.";

    static readonly Dictionary<CreatureSpeciesId, System.Text.RegularExpressions.Regex> SpeciesWords =
        new Dictionary<CreatureSpeciesId, System.Text.RegularExpressions.Regex>
        {
            { CreatureSpeciesId.Velociraptor, new System.Text.RegularExpressions.Regex(@"raptor", System.Text.RegularExpressions.RegexOptions.IgnoreCase) },
            { CreatureSpeciesId.TRex, new System.Text.RegularExpressions.Regex(@"\bt[- ]?rex|tyrannosaure", System.Text.RegularExpressions.RegexOptions.IgnoreCase) },
            { CreatureSpeciesId.Bear, new System.Text.RegularExpressions.Regex(@"\bours\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase) },
        };

    /// <summary>Does <paramref name="text"/> name one of these species (« raptors », « T-rex », « ours »)?</summary>
    public static bool MentionsAny(string text, List<CreatureSpeciesId> species)
    {
        if (string.IsNullOrEmpty(text) || species == null) return false;
        foreach (var id in species)
            if (SpeciesWords.TryGetValue(id, out var rx) && rx.IsMatch(text)) return true;
        return false;
    }

    /// <summary>Nearest living individual (scene) or populated territory (ecosystem) of a species.</summary>
    static bool TryNearest(CreatureSpeciesId species, Vector3 from, out float distance, out Vector3 position)
    {
        distance = float.MaxValue;
        position = Vector3.zero;

        IReadOnlyList<CreatureBrain> creatures = CreatureBrain.Active;
        for (int i = 0; i < creatures.Count; i++)
        {
            CreatureBrain c = creatures[i];
            if (c == null || CreatureSpecies.Identify(c) != species) continue;
            float d = Vector3.Distance(from, c.transform.position);
            if (d < distance) { distance = d; position = c.transform.position; }
        }

        EcosystemManager ecosystem = EcosystemManager.Instance;
        if (ecosystem != null && ecosystem.Model != null)
        {
            foreach (EcosystemTerritory t in ecosystem.Model.Territories)
            {
                if (t.species != species || t.members.Count == 0) continue;
                float d = Mathf.Max(0f, Vector3.Distance(from, t.center) - t.radius);
                if (d < distance) { distance = d; position = t.center; }
            }
        }
        return distance < float.MaxValue;
    }
}
