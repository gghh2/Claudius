using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Creates the territories the scene does not provide (rabbit warrens, bear
/// dens, or every species if the world was never populated): random walkable
/// dry ground, near a settlement (herds watchable from the hamlets) or near
/// the anchor species' territories when the profile says so, by the water for
/// a share of them, far enough from settlements (hunters stay in the wild) and
/// from the other territories of the species. Deterministic for a given seed.
/// Also completes an old save whose profiles now want more territories.
/// </summary>
public static class EcosystemTerritoryFinder
{
    const int AttemptsPerTerritory = 250;
    const float MinNormalY = 0.85f;  // about 30 degrees
    const float ShoreSearchDistance = 150f;

    public static void GenerateMissing(EcosystemModel model, EcosystemWorld world, System.Random rng)
    {
        EcosystemConfig config = model.Config;
        var pending = new List<EcosystemSpeciesProfile>();
        foreach (EcosystemSpeciesProfile p in config.species)
            if (p != null && CountTerritories(model, p.species) < p.generatedTerritories) pending.Add(p);

        // Species anchored to others wait until their anchors have territories.
        int guard = pending.Count + 1;
        while (pending.Count > 0 && guard-- > 0)
        {
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                EcosystemSpeciesProfile p = pending[i];
                if (WaitsForAnchors(p, pending)) continue;
                Generate(model, world, rng, p);
                pending.RemoveAt(i);
            }
        }
        foreach (EcosystemSpeciesProfile p in pending) Generate(model, world, rng, p);
    }

    static bool WaitsForAnchors(EcosystemSpeciesProfile p, List<EcosystemSpeciesProfile> pending)
    {
        foreach (EcosystemSpeciesProfile other in pending)
            if (other != p && p.anchorSpecies.Contains(other.species)) return true;
        return false;
    }

    static void Generate(EcosystemModel model, EcosystemWorld world, System.Random rng, EcosystemSpeciesProfile p)
    {
        // Anchors in the order of the profile's list (first species served first).
        var anchors = new List<EcosystemTerritory>();
        foreach (CreatureSpeciesId species in p.anchorSpecies)
            foreach (EcosystemTerritory t in model.Territories)
                if (t.species == species) anchors.Add(t);

        int created = 0;
        int missing = p.generatedTerritories - CountTerritories(model, p.species);
        for (int n = 0; n < missing; n++)
        {
            Vector3 spot;
            if (!TryFindSpot(model, world, rng, p, anchors, n, out spot)) continue;
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Ecosystem))
                Debug.Log($"[Ecosystem] {p.species} territory at {spot:F0} (settlements {world.DistanceToSettlements(spot):F0} m)");
            EcosystemTerritory territory = model.AddTerritory(p.species, spot, p.territoryRadius);
            int size = rng.Next(p.initialGroupSize.x, p.initialGroupSize.y + 1);
            for (int i = 0; i < size; i++) model.AddAdult(territory);
            created++;
        }
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Ecosystem))
            Debug.Log($"[Ecosystem] {created}/{missing} territories generated for {p.species}");
    }

    static bool TryFindSpot(EcosystemModel model, EcosystemWorld world, System.Random rng, EcosystemSpeciesProfile p,
                            List<EcosystemTerritory> anchors, int index, out Vector3 spot)
    {
        Rect area = world.Area;
        IReadOnlyList<Vector3> settlements = world.Settlements;
        // Shares are taken by index, out of each ten: the first ones near a settlement,
        // the water share spread over all indices.
        bool nearSettlement = settlements.Count > 0 && index % 10 < Mathf.RoundToInt(p.settlementShare * 10f);
        bool needsWater = (index * 3 + 1) % 10 < Mathf.RoundToInt(p.waterShare * 10f);
        for (int attempt = 0; attempt < AttemptsPerTerritory; attempt++)
        {
            float x, z;
            // The last attempts drop the preferences: better a lonely territory than none.
            bool strict = attempt < AttemptsPerTerritory * 0.7f;
            // anchoredShare of the territories (by index, out of each ten) near an anchor.
            bool anchored = anchors.Count > 0 && index % 10 < Mathf.RoundToInt(p.anchoredShare * 10f);
            if (nearSettlement && strict)
            {
                Vector3 village = settlements[rng.Next(settlements.Count)];
                float angle = (float)rng.NextDouble() * Mathf.PI * 2f;
                float dist = Mathf.Lerp(p.settlementDistance.x, p.settlementDistance.y, (float)rng.NextDouble());
                x = village.x + Mathf.Cos(angle) * dist;
                z = village.z + Mathf.Sin(angle) * dist;
            }
            else if (anchored && strict)
            {
                // Half of the attempts around "its" anchor, then around the next ones.
                int shift = attempt < AttemptsPerTerritory / 2 ? 0 : attempt;
                EcosystemTerritory anchor = anchors[(index + shift) % anchors.Count];
                float angle = (float)rng.NextDouble() * Mathf.PI * 2f;
                float dist = Mathf.Lerp(p.anchorDistance.x, p.anchorDistance.y, (float)rng.NextDouble());
                x = anchor.center.x + Mathf.Cos(angle) * dist;
                z = anchor.center.z + Mathf.Sin(angle) * dist;
            }
            else
            {
                x = Mathf.Lerp(area.xMin + 40f, area.xMax - 40f, (float)rng.NextDouble());
                z = Mathf.Lerp(area.yMin + 40f, area.yMax - 40f, (float)rng.NextDouble());
            }

            if (!world.TryWalkable(x, z, MinNormalY, out spot)) continue;
            if (world.DistanceToSettlements(spot) < p.minDistanceFromSettlements) continue;
            if (!FarFromOthers(model, p, spot)) continue;
            Vector3 shore;
            if (needsWater && strict && !world.TryFindShore(spot, p.waterSearchDistance, out shore)) continue;
            return true;
        }
        spot = Vector3.zero;
        return false;
    }

    static bool FarFromOthers(EcosystemModel model, EcosystemSpeciesProfile p, Vector3 spot)
    {
        foreach (EcosystemTerritory t in model.Territories)
        {
            float d = Flat(t.center, spot);
            if (t.species == p.species && d < p.minTerritorySpacing) return false;
            // Never right on top of another territory (rabbits in a raptor den...).
            if (d < (p.territoryRadius + t.radius) * 0.8f) return false;
        }
        return true;
    }

    /// <summary>Finds the shore near every territory (drinking trips).</summary>
    public static void FindWaterPoints(EcosystemModel model, EcosystemWorld world, int firstTerritory = 0)
    {
        for (int i = firstTerritory; i < model.Territories.Count; i++)
        {
            EcosystemTerritory t = model.Territories[i];
            Vector3 shore;
            t.hasWater = world.TryFindShore(t.center, Mathf.Max(ShoreSearchDistance, t.radius * 3f), out shore);
            t.waterPoint = shore;
        }
    }

    static int CountTerritories(EcosystemModel model, CreatureSpeciesId species)
    {
        int n = 0;
        foreach (EcosystemTerritory t in model.Territories) if (t.species == species) n++;
        return n;
    }

    static float Flat(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x, dz = a.z - b.z;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }
}
