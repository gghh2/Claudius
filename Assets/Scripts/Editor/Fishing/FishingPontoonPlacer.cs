using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// The fishing pontoon (SPEC_peche, user decision 5, lot P4): one <c>Poste_Pontoon</c> (the rustic pontoon
/// of the guard post) at a shore water source (<see cref="WaterSource.Kind.Shore"/>), the hamlet with the most
/// water first, away from any existing pontoon. Its ramp end is on the bank and its deck over the water. Two
/// <see cref="FishingPost"/>s sit at its far end, facing out (the NPC fishers claim them).
///
/// Clear of the trails: the deck is a low platform (about 1 m of headroom), so a trail under it is a dead
/// end. The first run put it on the ford of the trail to La Maison du charpentier. The pontoon slides along the
/// bank, from the shore point outward, to the nearest place where:
///   - no path of the <see cref="WorldPathNetwork"/> comes within <see cref="TrailClearance"/> of the
///     deck or the ramp;
///   - the bank entry is dry;
///   - the deck end has fishing water under it.
/// If a source has no such place, the next one is tried.
///
/// A <see cref="PontoonWalkway"/> on the root holds the bank entry, the ramp and the deck. NPCs walk on and
/// off by the ramp only. Every walkway point is checked dry.
/// Under the root « FishingPontoon »; re-runnable (the previous root is removed). The scene is marked
/// dirty, not saved. Reads the ramp and the deck from the prefab's RampCollider / DeckCollider
/// (<c>RusticPropFactory.AddPontoonWalkway</c>).
/// </summary>
public static class FishingPontoonPlacer
{
    const string RootName = "FishingPontoon";
    const string PrefabPath = "Assets/Prefabs/Props/Rustic/Poste_Pontoon.prefab";
    const float AwayFromOtherPontoons = 150f;
    const float DefaultRootBelowWater = 2f;   // the guard post's pontoon: root y −0.5 for water 1.5
    const float TrailClearance = 2.5f;        // no trail this close to the deck or the ramp
    const float SlideStep = 2f;               // along the bank, each side of the shore point
    const float MaxSlide = 40f;
    const float ShoreSearchBack = 8f;         // waterline search along the axis: from this far inland...
    const float ShoreSearchOut = 14f;         // ...to this far out
    const float ShoreSearchStep = 0.5f;
    const float BankEntryOut = 3f;            // bank entry: this far before the ramp foot
    const float DryMargin = 0.1f;             // ground this high above the water counts as dry
    const float MinFishingDepth = 0.4f;       // water under the deck end
    const float RampTopIn = 1f;               // the ramp-top waypoint: this far onto the deck

    /// <summary>The pontoon model's walking surfaces, root at the origin, unrotated.</summary>
    struct Model
    {
        public Bounds bounds;       // renderers
        public Vector3 rampLow;     // ramp walking surface, low end (on the ramp's axis)
        public Vector3 rampHigh;    // ...high end
        public float rampHalfWidth;
        public Vector3 deckCenter;  // deck walking surface
        public float deckHalfLength, deckHalfWidth;
    }

    [MenuItem("Tools/Claudius/World/Hameaux/Ponton de pêche - placer", priority = 182)]
    public static void Place()
    {
        if (EditorApplication.isPlaying) { Debug.LogWarning("[Fish] Pas en Play."); return; }
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (prefab == null) { Debug.LogError("[Fish] Prefab absent : " + PrefabPath); return; }
        Vector3? previous = PreviousPosition();   // a re-run keeps the pontoon at its hamlet (the river is one water)
        Clear();
        Physics.SyncTransforms();

        if (!ReadModel(prefab, out Model model)) return;
        FishWaters.Invalidate();
        float water = WaterLevel.IsAvailable ? WaterLevel.Height : WorldReliefMenu.FindWaterLevel();
        GameObject[] existing = System.Array.FindAll(Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None),
            g => g.name.StartsWith("Poste_Pontoon") && PrefabUtility.GetOutermostPrefabInstanceRoot(g) == g);
        float rootBelow = DefaultRootBelowWater;
        if (existing.Length > 0) rootBelow = water - existing[0].transform.position.y;
        WorldPathNetwork network = Object.FindFirstObjectByType<WorldPathNetwork>();

        // Shore sources by water area, largest first.
        var sources = new List<KeyValuePair<WaterSource, float>>();
        foreach (WaterSource s in Object.FindObjectsByType<WaterSource>(FindObjectsSortMode.None))
        {
            if (s.SourceKind != WaterSource.Kind.Shore) continue;
            bool near = false;
            foreach (GameObject g in existing)
                if (Flat(g.transform.position - s.DrinkPoint) < AwayFromOtherPontoons) near = true;
            if (near) continue;
            FishWater w = FishWaters.Nearest(s.DrinkPoint, 30f);
            if (w != null) sources.Add(new KeyValuePair<WaterSource, float>(s, w.area));
        }
        // Largest water first; on the same water (every bank of the river), the bank of the previous pontoon
        // first, then by name: the choice does not depend on the scene's object order.
        sources.Sort((a, b) =>
        {
            int c = b.Value.CompareTo(a.Value);
            if (c != 0) return c;
            if (previous.HasValue)
            {
                c = Flat(a.Key.DrinkPoint - previous.Value).CompareTo(Flat(b.Key.DrinkPoint - previous.Value));
                if (c != 0) return c;
            }
            return string.CompareOrdinal(a.Key.name, b.Key.name);
        });

        WaterSource best = null;
        float bestArea = 0f, slide = 0f;
        Vector3 pos = Vector3.zero, dir = Vector3.right;
        foreach (KeyValuePair<WaterSource, float> s in sources)
        {
            if (TryFit(s.Key, model, water, rootBelow, network, out pos, out dir, out slide, out string why))
            {
                best = s.Key;
                bestArea = s.Value;
                break;
            }
            Debug.Log($"[Fish] Rive « {s.Key.name} » écartée : {why}");
        }
        if (best == null)
        {
            Debug.LogWarning("[Fish] Aucune rive de hameau libre pour un ponton (à l'écart des sentiers, entrée au sec, eau sous le bout).");
            FishWaters.Invalidate();
            return;
        }

        Quaternion rot = Quaternion.FromToRotation(Vector3.right, dir);
        var root = new GameObject(RootName).transform;
        var pontoon = (GameObject)PrefabUtility.InstantiatePrefab(prefab, root);
        pontoon.transform.SetPositionAndRotation(pos, rot);
        Physics.SyncTransforms();

        // Two posts at the far end, on the deck (ray down onto the pontoon's collider).
        Vector3 side = Vector3.Cross(Vector3.up, dir);
        for (int i = 0; i < 2; i++)
        {
            Vector3 p = pontoon.transform.TransformPoint(new Vector3(model.bounds.max.x - 0.8f, 0f, model.bounds.center.z)) + side * (i == 0 ? 0.7f : -0.7f);
            Vector3 top = new Vector3(p.x, water + 10f, p.z);
            float y = Physics.Raycast(top, Vector3.down, out RaycastHit hit, 20f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                ? hit.point.y : water + 1f;
            var post = new GameObject("FishingPost_" + (i + 1));
            post.transform.SetParent(root, false);
            post.transform.SetPositionAndRotation(new Vector3(p.x, y, p.z), Quaternion.LookRotation(dir));
            post.AddComponent<FishingPost>();
        }

        PontoonWalkway walk = root.gameObject.AddComponent<PontoonWalkway>();
        Fill(walk, model, pos, rot, water);

        FishWaters.Invalidate();
        EditorSceneManager.MarkSceneDirty(root.gameObject.scene);
        Selection.activeGameObject = root.gameObject;
        Debug.Log($"[Fish] Ponton de pêche posé à la rive « {best.name} » ({bestArea:0} m² d'eau), en {pos}, vers {dir}, " +
                  $"décalé de {slide:+0;-0;0} m le long de la rive (sentiers à plus de {TrailClearance} m). " +
                  $"Accès PNJ : entrée {walk.bankEntry}, pied de rampe {walk.rampFoot}, haut de rampe {walk.rampTop}. Scène modifiée, non sauvée.");
    }

    /// <summary>Position of the pontoon placed by a previous run, if any.</summary>
    /// <summary>
    /// BACKLOG 1334 : les autres pontons (celui du poste de garde, en (267, -0.5, -42)) n'avaient pas de
    /// <see cref="PontoonWalkway"/> : un PNJ qui y apparaît ou y va escaladerait le bord du pont. Ajoute un
    /// walkway (même calcul que <see cref="Fill"/>) à chaque instance de Poste_Pontoon qui n'en a pas, hors
    /// ponton de pêche. Relançable (une instance déjà équipée est recalculée). Copie de la scène avant toute
    /// modification dans Library/ClaudiusDev/SceneBackups/ ; la scène est marquée modifiée, non sauvée.
    /// </summary>
    [MenuItem("Tools/Claudius/World/Hameaux/Ponton du poste de garde - passerelle", priority = 184)]
    public static void AddWalkwaysToOtherPontoons()
    {
        if (EditorApplication.isPlaying) { Debug.LogWarning("[Fish] Pas en Play."); return; }
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (prefab == null || !ReadModel(prefab, out Model model)) { Debug.LogError("[Fish] Prefab absent : " + PrefabPath); return; }
        NavMeshDirtyZones.MarkHamlets("passerelles de ponton");
        float water = WaterLevel.IsAvailable ? WaterLevel.Height : WorldReliefMenu.FindWaterLevel();

        var targets = new List<GameObject>();
        foreach (GameObject g in Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None))
        {
            if (!g.name.StartsWith("Poste_Pontoon") || PrefabUtility.GetOutermostPrefabInstanceRoot(g) != g) continue;
            Transform parent = g.transform.parent;
            if (parent != null && parent.name == RootName) continue;   // the fishing pontoon has its own walkway on its root
            targets.Add(g);
        }
        if (targets.Count == 0) { Debug.Log("[Fish] Aucun autre ponton Poste_Pontoon dans la scène."); return; }

        var scene = targets[0].scene;
        if (!string.IsNullOrEmpty(scene.path))
        {
            string dir = System.IO.Path.Combine("Library", "ClaudiusDev", "SceneBackups");
            System.IO.Directory.CreateDirectory(dir);
            string backup = System.IO.Path.Combine(dir, System.IO.Path.GetFileNameWithoutExtension(scene.path) + "_" +
                                                  System.DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_before_walkway.unity");
            System.IO.File.Copy(scene.path, backup, true);
            Debug.Log("[Fish] Copie de la scène (état sur disque) : " + backup);
        }

        Physics.SyncTransforms();
        foreach (GameObject g in targets)
        {
            Transform t = g.transform;
            Vector3 axis = t.right;
            axis.y = 0f;
            Quaternion rot = Quaternion.FromToRotation(Vector3.right, axis.normalized);
            PontoonWalkway walk = g.GetComponent<PontoonWalkway>();
            if (walk == null) walk = g.AddComponent<PontoonWalkway>();
            Fill(walk, model, t.position, rot, water);
            EditorUtility.SetDirty(walk);
            Debug.Log($"[Fish] Walkway sur « {g.name} » en {t.position} : entrée {walk.bankEntry}, pied de rampe {walk.rampFoot}, " +
                      $"haut de rampe {walk.rampTop}, pont {walk.deckCenter}.");
        }
        EditorSceneManager.MarkSceneDirty(scene);
    }

    static Vector3? PreviousPosition()
    {
        foreach (GameObject go in Object.FindObjectsByType<GameObject>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (go != null && go.transform.parent == null && go.name == RootName && go.transform.childCount > 0)
                return go.transform.GetChild(0).position;
        return null;
    }

    [MenuItem("Tools/Claudius/World/Hameaux/Ponton de pêche - retirer", priority = 183)]
    public static void Clear()
    {
        NavMeshDirtyZones.MarkHamlets("pontons de pêche");
        foreach (GameObject go in Object.FindObjectsByType<GameObject>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (go != null && go.transform.parent == null && go.name == RootName) Object.DestroyImmediate(go);
    }

    // ------------------------------------------------------------------ fit

    /// <summary>
    /// The nearest spot along the bank of <paramref name="source"/> where the pontoon fits (see the class
    /// summary). <paramref name="pos"/> = the root, <paramref name="dir"/> = toward the water.
    /// </summary>
    static bool TryFit(WaterSource source, Model model, float water, float rootBelow, WorldPathNetwork network,
                       out Vector3 pos, out Vector3 dir, out float slide, out string why)
    {
        pos = Vector3.zero;
        slide = 0f;
        why = null;
        dir = source.Focus - source.DrinkPoint;
        dir.y = 0f;
        if (dir.sqrMagnitude < 0.01f) { why = "pas de direction vers l'eau"; return false; }
        dir.Normalize();
        Quaternion rot = Quaternion.FromToRotation(Vector3.right, dir);
        Vector3 side = Vector3.Cross(Vector3.up, dir);
        var reasons = new Dictionary<string, int>();

        for (int k = 0; k <= 2 * Mathf.RoundToInt(MaxSlide / SlideStep); k++)
        {
            float o = (k + 1) / 2 * SlideStep * (k % 2 == 1 ? 1f : -1f);   // 0, +2, −2, +4, −4...
            string fail = null;
            Vector3 anchor = source.DrinkPoint + side * o;
            if (!Waterline(anchor, dir, water, out Vector3 shore)) fail = "pas de rive sèche puis d'eau sur l'axe";
            else
            {
                Vector3 p = shore - rot * new Vector3(model.bounds.min.x, 0f, model.bounds.center.z);
                p.y = water - rootBelow;
                Vector3 entry = p + rot * (model.rampLow - Vector3.right * BankEntryOut);
                Vector3 end = p + rot * new Vector3(model.deckCenter.x + model.deckHalfLength - 1f, 0f, model.deckCenter.z);
                if (Ground(entry) < water + DryMargin) fail = "entrée mouillée";
                else if (Ground(end) > water - MinFishingDepth) fail = "trop peu d'eau sous le bout";
                else
                {
                    string trail = TrailAcross(network, p, rot, model);
                    if (trail != null) fail = "sentier « " + trail + " » dessous";
                }
                if (fail == null) { pos = p; slide = o; return true; }
            }
            reasons.TryGetValue(fail, out int n);
            reasons[fail] = n + 1;
        }
        var parts = new List<string>();
        foreach (KeyValuePair<string, int> r in reasons) parts.Add(r.Key + " ×" + r.Value);
        why = "aucune place sur ±" + MaxSlide + " m (" + string.Join(", ", parts) + ")";
        return false;
    }

    /// <summary>Last dry ground before the water on the line through <paramref name="anchor"/> along <paramref name="dir"/>.</summary>
    static bool Waterline(Vector3 anchor, Vector3 dir, float water, out Vector3 shore)
    {
        shore = anchor;
        Vector3 prev = anchor - dir * ShoreSearchBack;
        if (Ground(prev) < water) return false;   // starts in the water
        for (float t = -ShoreSearchBack + ShoreSearchStep; t <= ShoreSearchOut; t += ShoreSearchStep)
        {
            Vector3 p = anchor + dir * t;
            if (Ground(p) < water) { shore = prev; return true; }
            prev = p;
        }
        return false;
    }

    /// <summary>
    /// Name of a path that comes within <see cref="TrailClearance"/> of the pontoon (deck, ramp),
    /// null if none. The path segments are sampled every metre.
    /// </summary>
    static string TrailAcross(WorldPathNetwork network, Vector3 pos, Quaternion rot, Model model)
    {
        if (network == null || network.paths == null) return null;
        float xMin = Mathf.Min(model.rampLow.x, model.bounds.min.x) - TrailClearance;   // a trail behind the bank entry is fine
        float xMax = model.bounds.max.x + TrailClearance;
        float zMin = model.bounds.min.z - TrailClearance, zMax = model.bounds.max.z + TrailClearance;
        Quaternion inv = Quaternion.Inverse(rot);
        foreach (WorldPathNetwork.Path path in network.paths)
        {
            List<Vector3> pts = path.points;
            if (pts == null) continue;
            for (int i = 0; i < pts.Count; i++)
            {
                Vector3 a = pts[i], b = i + 1 < pts.Count ? pts[i + 1] : pts[i];
                int steps = Mathf.Max(1, Mathf.CeilToInt(Flat(b - a)));
                for (int s = 0; s <= steps; s++)
                {
                    Vector3 l = inv * (Vector3.Lerp(a, b, s / (float)steps) - pos);
                    if (l.x >= xMin && l.x <= xMax && l.z >= zMin && l.z <= zMax) return path.from + " → " + path.to;
                }
            }
        }
        return null;
    }

    // ------------------------------------------------------------------ model and walkway

    /// <summary>The model's bounds, ramp and deck, read on a temporary instance at the origin.</summary>
    static bool ReadModel(GameObject prefab, out Model model)
    {
        model = default;
        var probe = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        try
        {
            probe.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            model.bounds = LocalBounds(probe);
            BoxCollider ramp = Box(probe, "RampCollider"), deck = Box(probe, "DeckCollider");
            if (ramp == null || deck == null)
            {
                Debug.LogError("[Fish] RampCollider / DeckCollider absents du prefab : relancer Rustic props - NPC-safe colliders.");
                return false;
            }
            Transform r = ramp.transform;
            Vector3 c = ramp.center, half = ramp.size * 0.5f;
            Vector3 endA = r.TransformPoint(c + new Vector3(-half.x, half.y, 0f));
            Vector3 endB = r.TransformPoint(c + new Vector3(half.x, half.y, 0f));
            model.rampLow = endA.y <= endB.y ? endA : endB;
            model.rampHigh = endA.y <= endB.y ? endB : endA;
            model.rampHalfWidth = half.z * r.lossyScale.z;
            Transform d = deck.transform;
            model.deckCenter = d.TransformPoint(deck.center + new Vector3(0f, deck.size.y * 0.5f, 0f));
            model.deckHalfLength = deck.size.x * 0.5f * d.lossyScale.x;
            model.deckHalfWidth = deck.size.z * 0.5f * d.lossyScale.z;
            return true;
        }
        finally { Object.DestroyImmediate(probe); }
    }

    static BoxCollider Box(GameObject root, string name)
    {
        foreach (BoxCollider b in root.GetComponentsInChildren<BoxCollider>(true))
            if (b.name == name) return b;
        return null;
    }

    /// <summary>
    /// The walkway, in world space. The ramp foot is where its walking surface leaves the ground: the low end
    /// of the ramp can be buried in the bank.
    /// </summary>
    static void Fill(PontoonWalkway walk, Model model, Vector3 pos, Quaternion rot, float water)
    {
        Vector3 low = pos + rot * model.rampLow, high = pos + rot * model.rampHigh;
        Vector3 foot = low;
        for (float t = 0f; t <= 1f; t += 0.05f)
        {
            Vector3 p = Vector3.Lerp(low, high, t);
            foot = p;
            if (p.y >= Ground(p) - 0.02f) break;
        }
        Vector3 entry = pos + rot * (model.rampLow - Vector3.right * BankEntryOut);
        entry.y = Ground(entry);
        Vector3 axis = rot * Vector3.right;
        Vector3 deckCenter = pos + rot * model.deckCenter;
        Vector3 rampTop = deckCenter - axis * (model.deckHalfLength - RampTopIn);

        walk.bankEntry = entry;
        walk.rampFoot = foot;
        walk.rampTop = rampTop;
        walk.rampHalfWidth = model.rampHalfWidth;
        walk.deckCenter = deckCenter;
        walk.deckAxis = axis;
        walk.deckHalfLength = model.deckHalfLength;
        walk.deckHalfWidth = model.deckHalfWidth;

        // No walkway point under water, by the NPCs' own rule (the ramp foot is at the waterline by construction).
        foreach (Vector3 p in new[] { entry, foot, rampTop })
            if (!NPCMovement.IsDryPoint(p))
                Debug.LogWarning($"[Fish] Point d'accès du ponton sous l'eau : {p} (eau {water:0.00}).");
    }

    static float Ground(Vector3 p) => WorldRouteGraph.GroundHeight(p, float.NegativeInfinity);

    static Bounds LocalBounds(GameObject go)
    {
        Renderer[] rs = go.GetComponentsInChildren<Renderer>();
        if (rs.Length == 0) return new Bounds(Vector3.zero, Vector3.one);
        Bounds b = rs[0].bounds;
        foreach (Renderer r in rs) b.Encapsulate(r.bounds);
        return b;   // the instance is at the origin, unrotated: world = local
    }

    static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }
}
