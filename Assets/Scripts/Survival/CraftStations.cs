using System.Collections.Generic;
using UnityEngine;

/// <summary>A craft station near the player (Lot C2): what it is, where, and for a workbench its hamlet.</summary>
public struct CraftStationInfo
{
    public CraftStation station;
    public CraftWorkbench workbench;
    public Vector3 position;
    /// <summary>Display name, French: « à la main », « feu du hameau », « forge (Lucas Ferreira) », « séchoir à peaux ».</summary>
    public string label;
    /// <summary>The fire (Fire station), else null.</summary>
    public Campfire fire;
    /// <summary>The smith (Forge), else null: paid the recipe's credits.</summary>
    public NPC artisan;
    /// <summary>Stores of the hamlet the workbench belongs to (its fee, ADR 0002), or null.</summary>
    public HamletStores stores;
}

/// <summary>
/// Finds the craft stations around a position (Lot C2), cached a short while (the panel asks every frame):
///   - Hand: always;
///   - Fire: a fire that burns within <see cref="CampfireCooking.Radius"/> (<see cref="CampfireCooking.FindFire"/>);
///   - Forge: an Engineering zone within <see cref="ForgeZoneRadius"/> AND the hamlet's metal worker
///     within <see cref="ArtisanRadius"/> of the player. The rétameur is the smith of the colony (user
///     decision 2026-12-15); a forgeron, armurier or maréchal of an older population counts too;
///   - HideRack: a Hamlet_HideRack prop (path dressing data, <see cref="PathPropSet"/>) within <see cref="RackRadius"/>.
/// </summary>
public static class CraftStations
{
    public const float ForgeZoneRadius = 25f;
    public const float ArtisanRadius = 8f;
    public const float RackRadius = 4f;
    const float CacheSeconds = 0.5f;
    const float NpcRescanSeconds = 5f;
    const string HideRackPrefab = "Hamlet_HideRack";

    /// <summary>Metal trades (accents and case ignored, see <see cref="IsMetalWorker"/>): the rétameur first.</summary>
    static readonly string[] SmithWords = { "retameu", "forgeron", "forgeu", "armurier", "marechal", "ferronn", "chaudronn" };

    /// <summary>True if <paramref name="role"/> works metal (« Rétameur », « retameur du hameau », « Forgeron »...).</summary>
    public static bool IsMetalWorker(string role)
    {
        if (string.IsNullOrEmpty(role)) return false;
        string key = QuestTokenDetector.NormalizeForMatch(role);
        foreach (string w in SmithWords) if (key.Contains(w)) return true;
        return false;
    }

    static List<Vector3> racks;
    static readonly List<NPC> npcs = new List<NPC>();
    static float nextNpcScan = -1f;
    static readonly List<CraftStationInfo> cache = new List<CraftStationInfo>();
    static float cacheUntil = -1f;
    static Vector3 cacheAt;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { racks = null; npcs.Clear(); nextNpcScan = -1f; cache.Clear(); cacheUntil = -1f; }

    /// <summary>Forgets the cached props and NPCs (new scene).</summary>
    public static void Invalidate() { racks = null; nextNpcScan = -1f; cacheUntil = -1f; }

    /// <summary>The stations usable from <paramref name="position"/>; Hand first, always there.</summary>
    public static IReadOnlyList<CraftStationInfo> Near(Vector3 position)
    {
        if (Time.unscaledTime < cacheUntil && (position - cacheAt).sqrMagnitude < 0.25f) return cache;
        cacheUntil = Time.unscaledTime + CacheSeconds;
        cacheAt = position;
        cache.Clear();
        cache.Add(new CraftStationInfo { station = CraftStation.Hand, position = position, label = "à la main" });

        Campfire fire = CampfireCooking.FindFire(position);
        if (fire != null)
        {
            string label = PlayerCampfires.IsPlayerFire(fire) ? "votre feu de camp"
                         : CampfireCooking.HamletOf(fire) != null ? "le feu du hameau" : "un feu";
            cache.Add(new CraftStationInfo { station = CraftStation.Fire, position = fire.transform.position, label = label, fire = fire });
        }

        NPC smith = NearestSmith(position);
        if (smith != null && NPCWorkplaces.ZonesOfType(QuestZoneType.Engineering, position, ForgeZoneRadius).Count > 0)
        {
            cache.Add(new CraftStationInfo
            {
                station = CraftStation.Workbench, workbench = CraftWorkbench.Forge, position = smith.transform.position,
                label = "la forge (" + smith.npcName + ")", artisan = smith, stores = StoresNear(smith.transform.position),
            });
        }

        if (NearestRack(position, out Vector3 rack))
        {
            cache.Add(new CraftStationInfo
            {
                station = CraftStation.Workbench, workbench = CraftWorkbench.HideRack, position = rack,
                label = "le séchoir à peaux", stores = StoresNear(rack),
            });
        }
        return cache;
    }

    /// <summary>The station <paramref name="r"/> needs, if it is near <paramref name="position"/>.</summary>
    public static bool TryFind(CraftRecipe r, Vector3 position, out CraftStationInfo info)
    {
        foreach (CraftStationInfo s in Near(position))
        {
            if (s.station != r.station) continue;
            if (r.station == CraftStation.Workbench && s.workbench != r.workbench) continue;
            info = s;
            return true;
        }
        info = default(CraftStationInfo);
        return false;
    }

    static HamletStores StoresNear(Vector3 p)
    {
        NPCHamlet h = NPCHamlet.Nearest(p);
        return h != null ? HamletStores.ForHamlet(h) : null;
    }

    static NPC NearestSmith(Vector3 position)
    {
        if (Time.unscaledTime >= nextNpcScan)
        {
            nextNpcScan = Time.unscaledTime + NpcRescanSeconds;
            npcs.Clear();
            foreach (NPC n in Object.FindObjectsByType<NPC>(FindObjectsSortMode.None))
            {
                // Accent-blind: « Rétameur » was missed by a plain ToLowerInvariant().Contains("retameu").
                if (n != null && IsMetalWorker(n.npcRole)) npcs.Add(n);
            }
        }
        NPC best = null;
        float bestSq = ArtisanRadius * ArtisanRadius;
        foreach (NPC n in npcs)
        {
            if (n == null || !n.isActiveAndEnabled) continue;
            float sq = (n.transform.position - position).sqrMagnitude;
            if (sq < bestSq) { bestSq = sq; best = n; }
        }
        return best;
    }

    /// <summary>The metal worker nearest <paramref name="position"/>, at any distance (craft hint, <see cref="CraftStationHints"/>).</summary>
    public static NPC NearestSmithAnywhere(Vector3 position)
    {
        NearestSmith(position);   // refreshes the cached list
        NPC best = null;
        float bestSq = float.MaxValue;
        foreach (NPC n in npcs)
        {
            if (n == null || !n.isActiveAndEnabled) continue;
            float sq = (n.transform.position - position).sqrMagnitude;
            if (sq < bestSq) { bestSq = sq; best = n; }
        }
        return best;
    }

    /// <summary>The hide rack nearest <paramref name="position"/>, at any distance (craft hint).</summary>
    public static bool NearestRackAnywhere(Vector3 position, out Vector3 rack) => NearestRack(position, float.MaxValue, out rack);

    static bool NearestRack(Vector3 position, out Vector3 rack) => NearestRack(position, RackRadius, out rack);

    static bool NearestRack(Vector3 position, float radius, out Vector3 rack)
    {
        if (racks == null)
        {
            racks = new List<Vector3>();
            foreach (PathPropRenderer r in Object.FindObjectsByType<PathPropRenderer>(FindObjectsSortMode.None))
            {
                PathPropSet set = r != null ? r.set : null;
                if (set == null) continue;
                var rackPrefabs = new HashSet<int>();
                for (int p = 0; p < set.prefabs.Count; p++)
                    if (set.prefabs[p] != null && set.prefabs[p].name == HideRackPrefab) rackPrefabs.Add(p);
                if (rackPrefabs.Count == 0) continue;
                for (int i = 0; i < set.InstanceCount; i++)
                {
                    PathPropSet.Instance inst = set.Get(i);
                    if (rackPrefabs.Contains(inst.prefab)) racks.Add(inst.position);
                }
            }
        }
        rack = Vector3.zero;
        float bestSq = radius >= float.MaxValue ? float.MaxValue : radius * radius;
        bool found = false;
        foreach (Vector3 p in racks)
        {
            Vector3 d = p - position;
            d.y = 0f;
            if (d.sqrMagnitude < bestSq) { bestSq = d.sqrMagnitude; rack = p; found = true; }
        }
        return found;
    }
}
