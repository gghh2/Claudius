using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>
/// Generic view of the species known to the game, built at runtime from
/// <see cref="CreatureSpeciesId"/> and the French names of
/// <see cref="CreatureSpecies"/>. Nothing here lists species by hand: a new
/// species (enum value + French names + prefab / ecosystem profile) becomes
/// visible to the fauna notebook and to OBSERVE quests without code changes.
/// </summary>
public static class FaunaSpeciesRegistry
{
    /// <summary>A species within this distance (m) of a zone counts as seen there (same rule as FaunaLore).</summary>
    public const float ZoneRadius = 150f;

    static CreatureSpeciesId[] all;
    static Dictionary<string, CreatureSpeciesId> lookup;

    /// <summary>Every known species (enum order, without Unknown).</summary>
    public static IReadOnlyList<CreatureSpeciesId> All
    {
        get
        {
            if (all == null)
            {
                var list = new List<CreatureSpeciesId>();
                foreach (CreatureSpeciesId s in Enum.GetValues(typeof(CreatureSpeciesId)))
                    if (s != CreatureSpeciesId.Unknown) list.Add(s);
                all = list.ToArray();
            }
            return all;
        }
    }

    /// <summary>Data id in snake_case: TRex -> « t_rex », Velociraptor -> « velociraptor ».</summary>
    public static string Id(CreatureSpeciesId species)
    {
        string name = species.ToString();
        var sb = new StringBuilder(name.Length + 4);
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (i > 0 && char.IsUpper(c) && !char.IsUpper(name[i - 1])) sb.Append('_');
            else if (i > 0 && char.IsUpper(c) && i + 1 < name.Length && char.IsLower(name[i + 1]) && char.IsUpper(name[i - 1])) sb.Append('_');
            sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    /// <summary>
    /// Species from a data id, an enum name or a French name (singular or
    /// plural), ignoring case, accents and separators.
    /// </summary>
    public static bool TryParse(string text, out CreatureSpeciesId species)
    {
        species = CreatureSpeciesId.Unknown;
        string key = Key(text);
        if (key.Length == 0) return false;
        if (lookup == null) BuildLookup();
        return lookup.TryGetValue(key, out species);
    }

    /// <summary>French name with a capital (« Vélociraptor », « T-rex »).</summary>
    public static string DisplayName(CreatureSpeciesId species)
    {
        string name = CreatureSpecies.SingularName(species);
        return string.IsNullOrEmpty(name) ? species.ToString() : char.ToUpperInvariant(name[0]) + name.Substring(1);
    }

    /// <summary>Predator per the ecosystem profile (false if the species has none).</summary>
    public static bool IsPredator(CreatureSpeciesId species)
    {
        EcosystemConfig config = EcosystemConfig.Load();
        EcosystemSpeciesProfile profile = config != null ? config.Profile(species) : null;
        return profile != null && profile.IsPredator;
    }

    /// <summary>
    /// Species living on the planet right now, each with the ids of the
    /// QuestZones near which it lives (ecosystem territories), or near which
    /// it currently is (creatures without ecosystem).
    /// </summary>
    public static Dictionary<CreatureSpeciesId, SpeciesPresence> InWorld()
    {
        var result = new Dictionary<CreatureSpeciesId, SpeciesPresence>();
        EcosystemManager ecosystem = EcosystemManager.Instance;
        if (ecosystem != null && ecosystem.Model != null)
        {
            foreach (EcosystemTerritory t in ecosystem.Model.Territories)
            {
                if (t.members.Count == 0 || t.species == CreatureSpeciesId.Unknown) continue;
                SpeciesPresence p = Get(result, t.species);
                p.AddZoneNear(t.center, HabitatRadius(t.species));
                if (t.hasWater) p.HasWater = true;
            }
        }

        IReadOnlyList<CreatureBrain> creatures = CreatureBrain.Active;
        for (int i = 0; i < creatures.Count; i++)
        {
            CreatureBrain c = creatures[i];
            if (c == null) continue;
            CreatureSpeciesId s = FaunaNotebook.SpeciesOf(c);
            if (s == CreatureSpeciesId.Unknown) continue;
            bool known = result.ContainsKey(s);
            SpeciesPresence p = Get(result, s);
            if (!known) p.AddZoneNear(c.transform.position, HabitatRadius(s));
        }
        return result;
    }

    /// <summary>Where a species lives: zone ids (QuestZone.zoneName) and access to water.</summary>
    public class SpeciesPresence
    {
        public readonly List<string> ZoneIds = new List<string>();
        public bool HasWater;

        public void AddZoneNear(Vector3 position, float radius)
        {
            QuestZone zone = QuestManagerHelper.FindClosestZoneTo(position);
            if (zone == null || (zone.transform.position - position).sqrMagnitude > radius * radius) return;
            if (!ZoneIds.Contains(zone.zoneName)) ZoneIds.Add(zone.zoneName);
        }
    }

    /// <summary>
    /// Distance (m) from a zone within which a species counts as living there:
    /// <see cref="ZoneRadius"/>, widened for the species kept away from the
    /// villages (predators, brachiosaurus), otherwise they would never get a zone.
    /// </summary>
    public static float HabitatRadius(CreatureSpeciesId species)
    {
        EcosystemConfig config = EcosystemConfig.Load();
        EcosystemSpeciesProfile p = config != null ? config.Profile(species) : null;
        return p != null ? p.HabitatRadius(ZoneRadius) : ZoneRadius;
    }

    static SpeciesPresence Get(Dictionary<CreatureSpeciesId, SpeciesPresence> map, CreatureSpeciesId s)
    {
        if (!map.TryGetValue(s, out SpeciesPresence p)) map[s] = p = new SpeciesPresence();
        return p;
    }

    static void BuildLookup()
    {
        lookup = new Dictionary<string, CreatureSpeciesId>();
        foreach (CreatureSpeciesId s in All)
        {
            AddKey(Id(s), s);
            AddKey(s.ToString(), s);
            AddKey(CreatureSpecies.SingularName(s), s);
            AddKey(CreatureSpecies.PluralName(s), s);
        }
    }

    static void AddKey(string text, CreatureSpeciesId species)
    {
        string key = Key(text);
        if (key.Length > 0 && !lookup.ContainsKey(key)) lookup[key] = species;
    }

    /// <summary>Lower case, no accents, letters and digits only.</summary>
    static string Key(string text)
    {
        return QuestTokenDetector.NormalizeForMatch(text).Replace(" ", "");
    }
}
