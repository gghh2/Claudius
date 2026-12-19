using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Kind of hidden discovery (piste « découvertes cachées », 2026-12-18).</summary>
public enum DiscoveryKind { Viewpoint, Waterfall, Den, Nest, Bones }

/// <summary>One remarkable spot of the world, found by walking up to it.</summary>
public struct DiscoverySite
{
    /// <summary>Stable id (from the position, or the ecosystem territory id), stored in PlaceDiscovery once found.</summary>
    public string id;
    public DiscoveryKind kind;
    public Vector3 position;
    /// <summary>Flat distance (m) at which walking up to it counts.</summary>
    public float radius;
    /// <summary>Short name, for the map (« Belvédère », « Repaire de vélociraptors »).</summary>
    public string name;
    public CreatureSpeciesId species;
}

/// <summary>
/// Remarkable spots nobody marks on a map: viewpoints (terrain summits that stand out), waterfalls, the dens and
/// egg-laying grounds of the fauna (ecosystem territories), old bones lying in the wild. The player finds them by
/// walking up to them: a discreet notification, an entry in the adventure journal (L), the spot on the map (M), and
/// a small reward that fits a survival game without XP: the view from a summit lifts the map fog far around, the
/// others reveal their surroundings; the find also becomes a rumour the NPCs can pass on.
///
/// Content is generated, never placed by hand: from the terrain (read only), the waterfalls placed by the water
/// tool (WaterfallInfo), the ecosystem territories, and the bone props already in the scene. Same world = same
/// sites and ids (ids from rounded positions / territory ids), so nothing but the found ids is saved: they go with
/// the discoveries (PlaceDiscovery, prefix <see cref="IdPrefix"/>), on the player's side. QuestZones (villages,
/// ruins, wild named places) keep their own discovery (QuestZone): a site next to one is dropped.
///
/// Multi: each player finds for himself (the found ids are his); <see cref="TryDiscover"/> is the one request that
/// validates (distance) then applies.
/// </summary>
public static class HiddenDiscoveries
{
    public const string IdPrefix = "decouverte_";

    // Viewpoints
    const float ViewpointGrid = 40f;           // candidate spacing (m)
    const float ViewpointRing = 150f;          // the summit must stand above the mean of this ring...
    const float ViewpointProminence = 28f;     // ...by this much (m)
    const float ViewpointSpacing = 350f;
    const int MaxViewpoints = 10;
    const float ViewpointRevealRadius = 320f;

    const float MinDistanceFromHamlets = 140f;
    const float MinDistanceFromZones = 45f;
    const float BonesClusterRadius = 18f;

    static readonly List<DiscoverySite> sites = new List<DiscoverySite>();
    static bool built;
    static int builtTerritories = -1;
    static float nextTerritoryCheck;
    static bool hooked;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        sites.Clear();
        built = false;
        builtTerritories = -1;
        nextTerritoryCheck = 0f;
        hooked = false;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Hook()
    {
        if (hooked) return;
        hooked = true;
        SceneManager.sceneLoaded += (scene, mode) =>
        {
            if (scene.name != SceneNames.Game) return;
            sites.Clear();
            built = false;
            builtTerritories = -1;
            var go = new GameObject("HiddenDiscoveries");
            go.AddComponent<HiddenDiscoveryTracker>();
        };
    }

    /// <summary>Every site of the world (built on first use, territories added when the ecosystem is ready).</summary>
    public static IReadOnlyList<DiscoverySite> Sites
    {
        get
        {
            EnsureBuilt();
            return sites;
        }
    }

    public static bool IsFound(DiscoverySite site) => PlaceDiscovery.IsDiscovered(site.id);

    public static int FoundCount
    {
        get
        {
            int n = 0;
            foreach (DiscoverySite s in Sites) if (IsFound(s)) n++;
            return n;
        }
    }

    /// <summary>Found sites, as points of interest on the maps (cross icon, short name).</summary>
    public static void CollectMapPoints(List<MapPoint> into)
    {
        foreach (DiscoverySite s in Sites)
            if (IsFound(s)) into.Add(new MapPoint { kind = MapPointKind.Landmark, position = s.position, label = s.name });
    }

    /// <summary>
    /// Request: <paramref name="player"/> found <paramref name="site"/>. Validates (close enough, not found yet),
    /// then applies (stored, map, journal, rumour, reward). False if refused.
    /// </summary>
    public static bool TryDiscover(GameObject player, DiscoverySite site)
    {
        if (player == null || string.IsNullOrEmpty(site.id) || IsFound(site)) return false;
        Vector3 p = player.transform.position;
        float dx = p.x - site.position.x, dz = p.z - site.position.z;
        if (dx * dx + dz * dz > site.radius * site.radius * 1.2f) return false;
        if (!PlaceDiscovery.MarkDiscovered(site.id)) return false;

        string full = FullName(site);
        MapExploration.Reveal(site.position, RevealRadius(site.kind));
        int found = FoundCount, total = Sites.Count;
        if (NotificationManager.Instance != null)
            NotificationManager.Instance.ShowInfo($"Découverte ({found}/{total}) : {full}{RewardText(site.kind)}");
        if (AdventureJournalUI.Instance != null)
            AdventureJournalUI.Instance.AddEntry($"Découverte : {full}.");
        if (RumorPool.Instance != null)
            RumorPool.Instance.AddRumor(site.id, $"Le voyageur a trouvé {Lower(site.name)} {Where(site.position)}.");
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.UI))
            Debug.Log($"[Map] Découverte {site.id} ({site.kind}) à {site.position:F0}");
        return true;
    }

    static float RevealRadius(DiscoveryKind kind)
    {
        switch (kind)
        {
            case DiscoveryKind.Viewpoint: return ViewpointRevealRadius;
            case DiscoveryKind.Waterfall: return 90f;
            case DiscoveryKind.Den:
            case DiscoveryKind.Nest: return 60f;
            default: return 40f;
        }
    }

    static string RewardText(DiscoveryKind kind)
    {
        switch (kind)
        {
            case DiscoveryKind.Viewpoint: return ". La vue porte loin : votre carte se complète.";
            case DiscoveryKind.Den: return ". Ne vous attardez pas.";
            default: return "";
        }
    }

    /// <summary>« Belvédère, à 600 m au nord-est de « Le Perche » ».</summary>
    public static string FullName(DiscoverySite site) => $"{site.name}, {Where(site.position)}";

    static string Lower(string s) => string.IsNullOrEmpty(s) ? s : char.ToLowerInvariant(s[0]) + s.Substring(1);

    /// <summary>« à 600 m au nord-est de « Le Perche » » (nearest hamlet), or « en pleine nature ».</summary>
    static string Where(Vector3 position)
    {
        NPCHamlet hamlet = NPCHamlet.Nearest(position);
        if (hamlet == null) return "en pleine nature";
        Vector3 from = hamlet.GatheringPoint;
        float d = Flat(from, position);
        string zone = string.IsNullOrEmpty(hamlet.ZoneId) ? "du hameau" : $"de « {QuestZone.DisplayNameFor(hamlet.ZoneId)} »";
        int rounded = Mathf.Max(100, Mathf.RoundToInt(d / 50f) * 50);
        return $"à {rounded} m au {Direction(from, position)} {zone}";
    }

    static readonly string[] Directions = { "nord", "nord-est", "est", "sud-est", "sud", "sud-ouest", "ouest", "nord-ouest" };

    /// <summary>Compass direction from <paramref name="from"/> to <paramref name="to"/> (+Z = north).</summary>
    static string Direction(Vector3 from, Vector3 to)
    {
        float angle = Mathf.Atan2(to.x - from.x, to.z - from.z) * Mathf.Rad2Deg;
        int i = Mathf.RoundToInt(Mathf.Repeat(angle, 360f) / 45f) % 8;
        return Directions[i];
    }

    // ───────────────────────── Building the sites ─────────────────────────

    /// <summary>
    /// Builds the static sites once, and adds the territory sites when the ecosystem has its territories (it may
    /// be generated after the scene start, or replaced by a loaded save).
    /// </summary>
    static void EnsureBuilt()
    {
        if (!built)
        {
            built = true;
            sites.Clear();
            AddWaterfalls();
            AddBones();
            AddViewpoints();
        }
        if (Time.unscaledTime < nextTerritoryCheck) return;
        nextTerritoryCheck = Time.unscaledTime + 5f;
        EcosystemModel model = EcosystemManager.Instance != null ? EcosystemManager.Instance.Model : null;
        int count = model != null ? model.Territories.Count : 0;
        if (count == builtTerritories) return;
        builtTerritories = count;
        sites.RemoveAll(s => s.kind == DiscoveryKind.Den || s.kind == DiscoveryKind.Nest);
        if (model != null) AddTerritories(model);
    }

    static void AddTerritories(EcosystemModel model)
    {
        foreach (EcosystemTerritory t in model.Territories)
        {
            if (t == null) continue;
            string name;
            DiscoveryKind kind = DiscoveryKind.Den;
            switch (t.species)
            {
                case CreatureSpeciesId.Velociraptor: name = "Repaire de vélociraptors"; break;
                case CreatureSpeciesId.TRex: name = "Antre du T-rex"; break;
                case CreatureSpeciesId.Bear: name = "Tanière d'ours"; break;
                case CreatureSpeciesId.Protoceratops: name = "Aire de ponte des protocératops"; kind = DiscoveryKind.Nest; break;
                default: continue;
            }
            if (NearZone(t.center)) continue;
            sites.Add(new DiscoverySite
            {
                id = $"{IdPrefix}{(kind == DiscoveryKind.Nest ? "ponte" : "repaire")}_{FaunaSpeciesRegistry.Id(t.species)}_{t.id}",
                kind = kind,
                position = t.center,
                radius = Mathf.Clamp(t.radius * 0.6f, 15f, 30f),
                name = name,
                species = t.species,
            });
        }
    }

    static void AddWaterfalls()
    {
        foreach (WaterfallInfo fall in Object.FindObjectsByType<WaterfallInfo>(FindObjectsSortMode.None))
        {
            if (fall == null) continue;
            Vector3 at = fall.lip != Vector3.zero ? fall.lip : fall.transform.position;
            if (NearZone(at)) continue;
            sites.Add(new DiscoverySite
            {
                id = IdPrefix + "cascade_" + Key(at),
                kind = DiscoveryKind.Waterfall,
                position = at,
                radius = 30f,
                name = fall.big ? "Grande cascade" : "Cascade",
            });
        }
    }

    /// <summary>Bone props (Bone_*) lying in the wild, grouped: « Vieux ossements ».</summary>
    static void AddBones()
    {
        var found = new List<Vector3>();
        foreach (MeshRenderer r in Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
        {
            if (r == null) continue;
            Transform root = r.transform;
            while (root.parent != null && !root.name.StartsWith("Bone_")) root = root.parent;
            if (!root.name.StartsWith("Bone_")) continue;
            Vector3 at = root.position;
            if (DistanceToHamlets(at) < MinDistanceFromHamlets || NearZone(at)) continue;
            bool clustered = false;
            foreach (Vector3 f in found) if (Flat(f, at) < BonesClusterRadius) { clustered = true; break; }
            if (!clustered) found.Add(at);
        }
        foreach (Vector3 at in found)
            sites.Add(new DiscoverySite { id = IdPrefix + "ossements_" + Key(at), kind = DiscoveryKind.Bones, position = at, radius = 12f, name = "Vieux ossements" });
    }

    /// <summary>
    /// Summits that stand out: on a grid, the highest point of its neighbourhood that rises well above the
    /// mean of a ring around it; the most prominent first, kept apart from each other and from the hamlets.
    /// </summary>
    static void AddViewpoints()
    {
        Terrain[] terrains = Terrain.activeTerrains;
        if (terrains == null || terrains.Length == 0) return;
        Bounds b = WorldMapCapture.ComputeWorldBounds();
        float water = WaterLevel.IsAvailable ? WaterLevel.Height : float.MinValue;

        var candidates = new List<KeyValuePair<float, Vector3>>();
        for (float x = b.min.x + ViewpointRing; x <= b.max.x - ViewpointRing; x += ViewpointGrid)
        {
            for (float z = b.min.z + ViewpointRing; z <= b.max.z - ViewpointRing; z += ViewpointGrid)
            {
                if (!TryHeight(terrains, x, z, out float h) || h < water + 5f) continue;
                if (!IsLocalTop(terrains, x, z, h, ViewpointGrid)) continue;
                float ring = 0f;
                int n = 0;
                for (int k = 0; k < 12; k++)
                {
                    float a = k * Mathf.PI / 6f;
                    if (!TryHeight(terrains, x + Mathf.Cos(a) * ViewpointRing, z + Mathf.Sin(a) * ViewpointRing, out float hr)) continue;
                    ring += hr;
                    n++;
                }
                if (n < 8) continue;
                float prominence = h - ring / n;
                if (prominence < ViewpointProminence) continue;
                candidates.Add(new KeyValuePair<float, Vector3>(prominence, new Vector3(x, h, z)));
            }
        }
        candidates.Sort((p, q) => q.Key.CompareTo(p.Key));

        var kept = new List<Vector3>();
        foreach (var c in candidates)
        {
            if (kept.Count >= MaxViewpoints) break;
            Vector3 top = ClimbToTop(terrains, c.Value);
            if (DistanceToHamlets(top) < MinDistanceFromHamlets || NearZone(top)) continue;
            bool apart = true;
            foreach (Vector3 k in kept) if (Flat(k, top) < ViewpointSpacing) { apart = false; break; }
            if (!apart) continue;
            kept.Add(top);
            sites.Add(new DiscoverySite { id = IdPrefix + "vue_" + Key(top), kind = DiscoveryKind.Viewpoint, position = top, radius = 14f, name = "Belvédère" });
        }
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.UI))
            Debug.Log($"[Map] Découvertes : {kept.Count} belvédères sur {candidates.Count} sommets candidats, {sites.Count} sites en tout");
    }

    static bool IsLocalTop(Terrain[] terrains, float x, float z, float h, float step)
    {
        for (int dx = -1; dx <= 1; dx++)
            for (int dz = -1; dz <= 1; dz++)
            {
                if (dx == 0 && dz == 0) continue;
                if (TryHeight(terrains, x + dx * step, z + dz * step, out float hn) && hn > h) return false;
            }
        return true;
    }

    /// <summary>Hill-climbs on a 5 m grid to the real summit near a grid candidate.</summary>
    static Vector3 ClimbToTop(Terrain[] terrains, Vector3 start)
    {
        Vector3 best = start;
        for (int iter = 0; iter < 20; iter++)
        {
            Vector3 next = best;
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (!TryHeight(terrains, best.x + dx * 5f, best.z + dz * 5f, out float h)) continue;
                    if (h > next.y + 0.05f) next = new Vector3(best.x + dx * 5f, h, best.z + dz * 5f);
                }
            if (next == best) break;
            best = next;
        }
        return best;
    }

    static bool TryHeight(Terrain[] terrains, float x, float z, out float height)
    {
        foreach (Terrain t in terrains)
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

    static float DistanceToHamlets(Vector3 p)
    {
        float best = float.MaxValue;
        var all = NPCHamlet.All;
        for (int i = 0; i < all.Count; i++)
            if (all[i] != null) best = Mathf.Min(best, Flat(all[i].GatheringPoint, p));
        return best;
    }

    static bool NearZone(Vector3 p)
    {
        foreach (QuestZone z in Object.FindObjectsByType<QuestZone>(FindObjectsSortMode.None))
            if (z != null && Flat(z.transform.position, p) < MinDistanceFromZones) return true;
        return false;
    }

    static string Key(Vector3 p) => $"{Mathf.RoundToInt(p.x / 10f) * 10}_{Mathf.RoundToInt(p.z / 10f) * 10}";

    static float Flat(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x, dz = a.z - b.z;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }
}

/// <summary>
/// Checks, a few times per second, whether the local player walked up to a hidden discovery
/// (<see cref="HiddenDiscoveries"/>). Created in the Game scene by HiddenDiscoveries; the player comes from the
/// single local access point (PlayerVitals), never a tag search.
/// </summary>
public class HiddenDiscoveryTracker : MonoBehaviour
{
    const float Interval = 0.5f;
    const float MaxHeightGap = 15f;
    float next;

    void Update()
    {
        if (Time.unscaledTime < next) return;
        next = Time.unscaledTime + Interval;
        PlayerVitals local = PlayerRegistry.LocalVitals;
        if (local == null) return;
        GameObject player = local.gameObject;
        Vector3 p = player.transform.position;

        IReadOnlyList<DiscoverySite> all = HiddenDiscoveries.Sites;
        for (int i = 0; i < all.Count; i++)
        {
            DiscoverySite s = all[i];
            float dx = p.x - s.position.x, dz = p.z - s.position.z;
            if (dx * dx + dz * dz > s.radius * s.radius) continue;
            if (Mathf.Abs(p.y - s.position.y) > MaxHeightGap) continue;
            if (HiddenDiscoveries.TryDiscover(player, s)) break;   // one per tick: the toasts do not pile up
        }
    }
}
