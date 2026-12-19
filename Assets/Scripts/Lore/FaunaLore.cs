using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>
/// Connaissance commune des PNJ sur la faune de la planete : especes, danger,
/// et secteurs ou chacune a ete reperee (calcules a l'execution depuis
/// <see cref="CreatureBrain.Active"/> et les <see cref="QuestZone"/>).
/// Ajoute au prompt systeme de chat (jamais a l'analyse de quete).
/// Lot 3 : les reperages sont limites a ce que le PNJ sait (<see cref="FaunaKnowledge"/>) ;
/// la description des especes reste un savoir commun.
/// </summary>
public static class FaunaLore
{
    /// <summary>Au-dela, une creature n'est rattachee a aucune zone (« en pleine nature »).</summary>
    const float MaxZoneDistance = 150f;

    static readonly CreatureSpeciesId[] KnownSpecies =
    {
        CreatureSpeciesId.Velociraptor, CreatureSpeciesId.TRex, CreatureSpeciesId.Brachiosaurus,
        CreatureSpeciesId.Bear, CreatureSpeciesId.Rabbit, CreatureSpeciesId.Protoceratops,
        CreatureSpeciesId.Triceratops, CreatureSpeciesId.Ankylosaurus
    };

    /// <summary>Name of the flying reptiles in the prompts (pterodactyl model, FlyerManager « Pterosaurs »).</summary>
    public const string Pterosaurs = "ptérosaures";
    const string PterosaurDescription = "grands reptiles volants aux ailes de peau, ils planent haut au-dessus des falaises et des lacs " +
        "et pêchent en piqué ; ils fuient les gens et ne les attaquent pas";

    static string SpeciesDescription(CreatureSpeciesId species)
    {
        switch (species)
        {
            case CreatureSpeciesId.Velociraptor:  return "chasseurs rapides et rusés, en meute ; ils poursuivent tout ce qui bouge";
            case CreatureSpeciesId.TRex:          return "énorme, plus lent, au rugissement terrifiant ; on fuit dès qu'on l'entend";
            case CreatureSpeciesId.Brachiosaurus: return "géants herbivores au long cou, paisibles et inoffensifs";
            case CreatureSpeciesId.Bear:          return "solitaires et costauds, ils chassent les lapins, mangent des plantes et les restes des carcasses";
            case CreatureSpeciesId.Protoceratops: return "petits herbivores trapus à bec et collerette, en hardes ; trop lents pour fuir, ils font front ensemble et mordent ; la proie des raptors";
            case CreatureSpeciesId.Triceratops:   return "grands herbivores à trois cornes, en hardes ; ils menacent puis chargent qui s'approche trop";
            case CreatureSpeciesId.Ankylosaurus:  return "herbivores cuirassés, lents et solitaires ; leur queue en massue brise les os de qui passe derrière eux";
            case CreatureSpeciesId.Rabbit:        return "petits, rapides et très prolifiques ; la proie favorite des raptors et des ours";
            default:                              return "";
        }
    }

    /// <summary>
    /// Lieu d'une position, pour les prompts : « dans le secteur « Temple » »
    /// (zone la plus proche) ou « en pleine nature ».
    /// </summary>
    public static string DescribeLocation(Vector3 position)
    {
        QuestZone zone = QuestManagerHelper.FindClosestZoneTo(position);
        if (zone == null || (zone.transform.position - position).sqrMagnitude > MaxZoneDistance * MaxZoneDistance)
            return "en pleine nature";
        return $"dans le secteur « {zone.DisplayName} »";
    }

    /// <summary>Bloc de prompt (francais, court) sur la faune, connaissance commune (tous les reperages).</summary>
    public static string BuildPromptBlock() => BuildPromptBlock((GameObject)null);

    /// <summary>Bloc de prompt pour ce PNJ : reperages pres de chez lui et ceux qu'il a vus ou entendus.</summary>
    public static string BuildPromptBlock(GameObject npcObject)
    {
        FaunaKnowledge knowledge = FaunaKnowledge.For(npcObject);
        var sb = new StringBuilder();
        sb.AppendLine("FAUNE DE LA PLANÈTE (vous la connaissez comme tout habitant) :");
        foreach (var species in KnownSpecies)
            sb.Append("- ").Append(CreatureSpecies.PluralName(species)).Append(" : ")
              .Append(SpeciesDescription(species)).AppendLine(".");
        // Flying fauna (FlyerManager, not a CreatureSpeciesId): common knowledge too.
        sb.Append("- ").Append(Pterosaurs).Append(" : ").Append(PterosaurDescription).AppendLine(".");

        string sightings = BuildSightings(knowledge);
        if (sightings.Length > 0)
            sb.Append(knowledge.IsOmniscient ? "Repérés ces temps-ci : " : "Repérés près de chez vous : ")
              .Append(sightings).AppendLine(".");
        if (knowledge.HeardSightings.Count > 0)
            sb.Append("Vu ou entendu dire : ").Append(string.Join(" ; ", knowledge.HeardSightings)).AppendLine(".");
        if (!knowledge.IsOmniscient)
            sb.AppendLine("Ailleurs, vous ne savez pas où rôdent les bêtes : ne l'inventez pas.");

        string news = EcosystemLore.BuildNewsLine();
        if (news.Length > 0) sb.Append("Nouvelles de la faune : ").Append(news).AppendLine(".");

        sb.Append("Vous pouvez en parler, mettre en garde le voyageur, avec crainte ou fascination " +
                  "selon votre caractère — sans en parler à chaque réplique.");
        return sb.ToString();
    }

    /// <summary>« T-rex dans le secteur « X » ; vélociraptors dans le secteur « Y » ».</summary>
    static string BuildSightings(FaunaKnowledge knowledge)
    {
        // Espece -> lieux distincts (dans l'ordre de decouverte).
        var places = new Dictionary<CreatureSpeciesId, List<string>>();
        EcosystemManager ecosystem = EcosystemManager.Instance;
        if (ecosystem != null && ecosystem.Model != null)
        {
            // Ecosysteme : tous les territoires peuples, meme loin du joueur.
            foreach (EcosystemTerritory t in ecosystem.Model.Territories)
            {
                if (t.members.Count == 0 || !knowledge.Knows(t.center, t.radius)) continue;
                if (!places.TryGetValue(t.species, out var known)) places[t.species] = known = new List<string>();
                string where = DescribeLocation(t.center);
                if (!known.Contains(where)) known.Add(where);
            }
            return JoinSightings(places);
        }
        IReadOnlyList<CreatureBrain> creatures = CreatureBrain.Active;
        for (int i = 0; i < creatures.Count; i++)
        {
            CreatureBrain c = creatures[i];
            if (c == null || !knowledge.Knows(c.transform.position)) continue;
            CreatureSpeciesId species = CreatureSpecies.Identify(c);
            if (species == CreatureSpeciesId.Unknown) continue;
            if (!places.TryGetValue(species, out var list)) places[species] = list = new List<string>();
            string place = DescribeLocation(c.transform.position);
            if (!list.Contains(place)) list.Add(place);
        }
        return JoinSightings(places);
    }

    static string JoinSightings(Dictionary<CreatureSpeciesId, List<string>> places)
    {
        var sb = new StringBuilder();
        foreach (var species in KnownSpecies)
        {
            if (!places.TryGetValue(species, out var list)) continue;
            if (sb.Length > 0) sb.Append(" ; ");
            sb.Append(CreatureSpecies.PluralName(species)).Append(' ').Append(string.Join(", ", list));
        }
        return sb.ToString();
    }
}
