using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

/// <summary>
/// Rules of OBSERVE quests (« allez observer telle espèce ») :
/// <c>[QUEST:OBSERVE:species_id:zone_id|wilderness(:behaviour)]</c>.
/// Token data: objectName = species id, zoneName = zone id (null: anywhere),
/// targetName = behaviour key (optional), quantity = 1.
/// Fully driven by <see cref="FaunaSpeciesRegistry"/>: no species is named
/// here, a new species is quest-able as soon as it lives on the planet.
/// Completion comes from <see cref="FaunaNotebook.Observed"/> (QuestManager).
/// </summary>
public static class ObserveQuestRules
{
    /// <summary>Token regex: species, optional zone, optional behaviour.</summary>
    public const string TokenPattern = @"\[QUEST:OBSERVE:([^:\]]+):?([^:\]]*):?([^\]]*)\]";

    /// <summary>An observation within this distance (m) of the requested zone counts.</summary>
    const float ZoneRadius = 80f;

    /// <summary>Zone words meaning « anywhere ».</summary>
    static readonly HashSet<string> AnywhereWords = new HashSet<string>
    {
        "", "wilderness", "wild", "nature", "any", "anywhere", "partout", "aucune", "none", "planete"
    };

    /// <summary>Behaviours a quest may ask for, with accent-free synonyms.</summary>
    static readonly Dictionary<string, string[]> BehaviourSynonyms = new Dictionary<string, string[]>
    {
        { FaunaBehaviourReader.Drinks, new[] { "drinks", "drink", "boit", "boire", "abreuve", "abreuver" } },
        { FaunaBehaviourReader.Eats,   new[] { "eats", "eat", "mange", "manger", "nourrit", "nourrir", "repas" } },
        { FaunaBehaviourReader.Sleeps, new[] { "sleeps", "sleep", "dort", "dormir", "sommeil", "endormi" } },
        { FaunaBehaviourReader.Hunts,  new[] { "hunts", "hunt", "chasse", "chasser", "traque" } }
    };

    // ===== Token =====

    /// <summary>Fills a token from the regex match (raw values, resolved later).</summary>
    public static void Parse(QuestToken token, System.Text.RegularExpressions.Match match)
    {
        token.objectName = match.Groups[1].Value.Trim();
        token.zoneName = match.Groups[2].Value.Trim();
        token.targetName = match.Groups[3].Value.Trim();
        token.quantity = 1;
        token.objectType = null;
        token.zoneType = null;
    }

    /// <summary>
    /// Makes the token concrete: species id, real zone where the species
    /// lives (else anywhere), feasible behaviour (else none). False if the
    /// species is unknown or does not live on the planet.
    /// </summary>
    public static bool Resolve(QuestToken token)
    {
        if (!FaunaSpeciesRegistry.TryParse(token.objectName, out CreatureSpeciesId species))
        {
            Log($"Token OBSERVE rejeté — espèce inconnue : '{token.objectName}'");
            return false;
        }
        Dictionary<CreatureSpeciesId, FaunaSpeciesRegistry.SpeciesPresence> world = FaunaSpeciesRegistry.InWorld();
        if (!world.TryGetValue(species, out FaunaSpeciesRegistry.SpeciesPresence presence))
        {
            Log($"Token OBSERVE rejeté — aucune {species} sur la planète");
            return false;
        }
        token.objectName = FaunaSpeciesRegistry.Id(species);

        // Zone: exact id where the species lives, else anywhere.
        string rawZone = token.zoneName;
        QuestZone zone = null;
        if (!AnywhereWords.Contains(QuestTokenDetector.NormalizeForMatch(rawZone)))
        {
            zone = QuestZone.FindById(rawZone);
            if (zone != null && !presence.ZoneIds.Contains(zone.zoneName))
            {
                Log($"OBSERVE : pas de {species} vers '{zone.zoneName}' — zone ignorée (n'importe où)");
                zone = null;
            }
        }
        token.zoneName = zone != null ? zone.zoneName : null;
        token.zoneType = zone != null ? zone.zoneType : (QuestZoneType?)null;

        // Behaviour: only if this species can show it.
        string behaviour = ParseBehaviour(token.targetName);
        if (behaviour == FaunaBehaviourReader.Hunts && !FaunaSpeciesRegistry.IsPredator(species)) behaviour = null;
        if (behaviour == FaunaBehaviourReader.Drinks && !presence.HasWater) behaviour = null;
        token.targetName = behaviour;

        token.quantity = 1;
        token.description = QuestTokenDetector.BuildDescription(token);
        return true;
    }

    static string ParseBehaviour(string raw)
    {
        string text = QuestTokenDetector.NormalizeForMatch(raw);
        if (text.Length == 0) return null;
        foreach (var kv in BehaviourSynonyms)
            foreach (string word in kv.Value)
                if ((" " + text + " ").Contains(" " + word + " ")) return kv.Key;
        return null;
    }

    // ===== Completion =====

    /// <summary>Does this observation fulfil the quest?</summary>
    public static bool Matches(QuestToken token, FaunaObservation obs)
    {
        if (!FaunaSpeciesRegistry.TryParse(token.objectName, out CreatureSpeciesId species) || species != obs.Species)
            return false;

        if (!string.IsNullOrEmpty(token.zoneName))
        {
            QuestZone zone = QuestZone.FindById(token.zoneName);
            if (zone != null)
            {
                float radius = Mathf.Max(Mathf.Max(ZoneRadius, zone.spawnRadius), FaunaSpeciesRegistry.HabitatRadius(species));
                bool near = (zone.transform.position - obs.Position).sqrMagnitude <= radius * radius;
                if (!near && FaunaNotebook.PlaceIdAt(obs.Position) != zone.zoneName) return false;
            }
        }

        if (!string.IsNullOrEmpty(token.targetName))
            return obs.Behaviours != null && obs.Behaviours.Contains(token.targetName);
        return true;
    }

    // ===== Text =====

    /// <summary>
    /// « Observez un vélociraptor en train de boire » + zone (id in data,
    /// display name for the player).
    /// </summary>
    public static string Sentence(QuestToken token, bool display)
    {
        FaunaSpeciesRegistry.TryParse(token.objectName, out CreatureSpeciesId species);
        var sb = new StringBuilder("Observez ");
        sb.Append(species != CreatureSpeciesId.Unknown ? CreatureSpecies.WithArticle(species) : token.objectName);
        string doing = Doing(token.targetName);
        if (doing.Length > 0) sb.Append(' ').Append(doing);
        if (!string.IsNullOrEmpty(token.zoneName))
            sb.Append(display ? $" près de « {QuestZone.DisplayNameFor(token.zoneName)} »" : $" dans la zone {token.zoneName}");
        return sb.ToString();
    }

    static string Doing(string behaviour)
    {
        switch (behaviour)
        {
            case FaunaBehaviourReader.Drinks: return "en train de boire";
            case FaunaBehaviourReader.Eats:   return "en train de se nourrir";
            case FaunaBehaviourReader.Sleeps: return "en train de dormir";
            case FaunaBehaviourReader.Hunts:  return "en train de chasser";
            default:                          return "";
        }
    }

    /// <summary>Giver's thanks at turn-in.</summary>
    public static string CompletionMessage(string giverDisplayName, string speciesId)
    {
        string what = FaunaSpeciesRegistry.TryParse(speciesId, out CreatureSpeciesId s)
            ? CreatureSpecies.SingularName(s) : "cette créature";
        return $"{giverDisplayName}: Fascinant ! Votre croquis de {what} et vos notes sont précieux. " +
               "Ces observations vont enrichir nos connaissances sur la faune. Voici votre récompense.";
    }

    /// <summary>Fact injected in the giver's AI memory at turn-in.</summary>
    public static string GiverMemoryFact(string description)
    {
        return $"Le voyageur vous a rapporté l'observation demandée ({description}), avec un croquis " +
               "tiré de son carnet de faune. Mission CLOSE.";
    }

    // ===== Analysis prompt =====

    /// <summary>
    /// Block of the quest-analysis prompt describing OBSERVE with the species
    /// living on the planet right now. Empty if none: OBSERVE is then absent.
    /// </summary>
    public static string BuildAnalysisPromptBlock()
    {
        Dictionary<CreatureSpeciesId, FaunaSpeciesRegistry.SpeciesPresence> world = FaunaSpeciesRegistry.InWorld();
        if (world.Count == 0) return "";

        var sb = new StringBuilder();
        sb.AppendLine();
        sb.AppendLine();
        sb.AppendLine("OBSERVATION DE LA FAUNE :");
        sb.AppendLine("[QUEST:OBSERVE:espece:zone]  ou  [QUEST:OBSERVE:espece:zone:comportement]  — aller observer (et croquer dans son carnet) une espèce animale");
        sb.AppendLine("- espece : UNIQUEMENT un de ces identifiants (espèces vivant sur la planète) :");
        foreach (CreatureSpeciesId s in FaunaSpeciesRegistry.All)
        {
            if (!world.TryGetValue(s, out FaunaSpeciesRegistry.SpeciesPresence p)) continue;
            sb.Append("  ").Append(FaunaSpeciesRegistry.Id(s)).Append(" (").Append(CreatureSpecies.SingularName(s)).Append(')');
            if (p.ZoneIds.Count > 0) sb.Append(" — zones : ").Append(string.Join(", ", p.ZoneIds.Take(4)));
            if (FaunaSpeciesRegistry.IsPredator(s)) sb.Append(" — prédateur");
            sb.AppendLine();
        }
        sb.AppendLine("- zone : une des zones listées pour cette espèce, ou wilderness si peu importe où.");
        sb.AppendLine("- comportement (facultatif) : boit, mange, dort, chasse (chasse : prédateurs seulement).");
        sb.Append("- TRIGGER OBSERVE : le joueur accepte d'étudier, d'observer, de dessiner, de recenser ou d'approcher " +
                  "un animal, une bête ou une créature de la planète → OBSERVE. À privilégier pour un PNJ scientifique, " +
                  "naturaliste, biologiste, explorateur, chasseur ou guide.");
        return sb.ToString();
    }

    static void Log(string message)
    {
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Quest)) Debug.Log("[QUEST] " + message);
    }
}
