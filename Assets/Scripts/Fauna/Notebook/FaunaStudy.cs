using System.Collections.Generic;

/// <summary>
/// How far the study of one species has gone in the fauna notebook (BUG-20261218-104619):
/// what the page already holds and what is still to note, and « complete » once everything is.
///
/// A study is complete with: a sketch drawn from life, the size estimated (by eye is enough:
/// the exact measure needs the naturalist guide, it is a bonus, never required), every behaviour
/// the species can show (<see cref="ExpectedBehaviours"/>) and <see cref="MinSightings"/> sightings.
/// The places are not required: the predators live far from every named place, all their
/// sightings are « en pleine nature ».
///
/// The expected behaviours come from the ecosystem profile only (diet, group life, defence,
/// water), never from a hand-written list per species: they are only the ones
/// <see cref="FaunaBehaviourReader"/> can really note for that profile, so a study can always be
/// completed. A behaviour seen that is not expected (aux aguets...) is shown but counts for nothing.
/// Pure function of the notebook entry: the same for every player (multi: per character).
/// </summary>
public static class FaunaStudy
{
    /// <summary>Sightings needed for a complete study.</summary>
    public const int MinSightings = 3;
    /// <summary>Group size the reader needs for a herd / pack (FaunaBehaviourReader.GroupMinSize).</summary>
    const int GroupMinSize = 3;

    public struct Progress
    {
        public bool HasSketch;
        public bool HasSize;
        public int BehavioursSeen;
        public int BehavioursExpected;
        public int Sightings;

        public int BehavioursMissing => BehavioursExpected - BehavioursSeen;
        public int SightingsMissing => System.Math.Max(0, MinSightings - Sightings);
        public bool Complete => HasSketch && HasSize && BehavioursMissing <= 0 && SightingsMissing == 0;

        /// <summary>Points of the study done / total (sketch, size, each behaviour, the sightings).</summary>
        public int Done => (HasSketch ? 1 : 0) + (HasSize ? 1 : 0) + BehavioursSeen + (SightingsMissing == 0 ? 1 : 0);
        public int Total => 3 + BehavioursExpected;
    }

    public static Progress Evaluate(FaunaNotebookEntry entry)
    {
        var p = new Progress();
        if (entry == null) return p;
        FaunaSpeciesRegistry.TryParse(entry.species, out CreatureSpeciesId species);
        List<string> expected = ExpectedBehaviours(species);
        p.HasSketch = !string.IsNullOrEmpty(entry.sketchPng);
        p.HasSize = entry.heightM > 0f;
        p.BehavioursExpected = expected.Count;
        foreach (string b in expected)
            if (entry.behaviours.Contains(b)) p.BehavioursSeen++;
        p.Sightings = entry.sightings;
        return p;
    }

    /// <summary>The behaviour is one the species can show (counts for the study).</summary>
    public static bool IsExpected(CreatureSpeciesId species, string behaviour) => ExpectedBehaviours(species).Contains(behaviour);

    /// <summary>
    /// Behaviours <see cref="FaunaBehaviourReader"/> can note for this species, read from its
    /// ecosystem profile. Without a profile: roaming and resting only.
    /// </summary>
    public static List<string> ExpectedBehaviours(CreatureSpeciesId species)
    {
        var list = new List<string> { FaunaBehaviourReader.Roams, FaunaBehaviourReader.Rests };
        EcosystemConfig config = EcosystemConfig.Load();
        EcosystemSpeciesProfile profile = config != null ? config.Profile(species) : null;
        if (profile == null) return list;

        // Every live animal of the ecosystem sleeps in its rest phase and eats (grazing or a carcass).
        list.Add(FaunaBehaviourReader.Sleeps);
        list.Add(FaunaBehaviourReader.Eats);
        if (profile.IsPredator) list.Add(FaunaBehaviourReader.Hunts);
        // Drinking needs a water point in the territory: only the species placed by the water.
        if (profile.waterShare > 0f) list.Add(FaunaBehaviourReader.Drinks);
        if (profile.defence != EcosystemDefence.None) list.Add(FaunaBehaviourReader.Defends);
        // Flight: a prey that does not stand its ground and that something chases (the brachiosaurus does not).
        else if (!profile.IsPredator && !profile.invulnerable) list.Add(FaunaBehaviourReader.Flees);
        if (profile.sociality != EcosystemSociality.Solitary && profile.capacityPerTerritory >= GroupMinSize)
        {
            list.Add(profile.IsPredator ? FaunaBehaviourReader.Pack : FaunaBehaviourReader.Herd);
            // Young and adults together: the group species (a solitary mother is not followed by the reader).
            list.Add(FaunaBehaviourReader.WithYoung);
        }
        return list;
    }
}
