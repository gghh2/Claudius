using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Data captured when the player presses the bug report key.
/// </summary>
public sealed class BugReportSnapshot
{
    public string Id;
    public DateTime CapturedAt;
    public string ZoneLabel;
    public Vector3 ReferencePosition;
    public string ContextMarkdown;
    public Texture2D Screenshot;
}

/// <summary>
/// Builds the technical context of a bug report (player, camera, zone,
/// objects under the screen centre, nearby objects and terrain trees,
/// recent console messages) as Markdown. Pure read-only queries.
/// </summary>
public static class BugReportContextCollector
{
    const float NearbyRadius = 15f;
    const int NearbyCount = 15;
    const int TreeCount = 10;
    const float CenterRayDistance = 1000f;
    const int MaxCenterHits = 6;
    const float HugeRendererSize = 100f;

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static BugReportSnapshot Collect(string activePanel)
    {
        DateTime now = DateTime.Now;
        var snap = new BugReportSnapshot
        {
            Id = "BUG-" + now.ToString("yyyyMMdd-HHmmss", Inv),
            CapturedAt = now
        };

        Camera cam = Camera.main;
        Transform player = FindPlayer();
        Vector3 refPos = player != null ? player.position : (cam != null ? cam.transform.position : Vector3.zero);
        snap.ReferencePosition = refPos;

        var sb = new StringBuilder();

        // --- General context ---
        sb.AppendLine("## Contexte");
        sb.AppendLine($"- Date : {now.ToString("yyyy-MM-dd HH:mm:ss", Inv)}");
        sb.AppendLine($"- Scène : {SceneList()}");
        sb.AppendLine($"- Panneau UI actif : {activePanel}");
        sb.AppendLine($"- Horloge du jeu : {(GameClock.Instance != null ? GameClock.Instance.FormatNow() : "(pas de GameClock)")}");
        sb.AppendLine($"- Time.timeScale : {Time.timeScale.ToString("0.##", Inv)}");
        sb.AppendLine($"- Pauses demandées : {GamePause.Describe()}");
        sb.AppendLine($"- Unity : {Application.unityVersion} ({(Application.isEditor ? "éditeur" : "build " + Application.platform)})");
        sb.AppendLine($"- Commit git : {GitCommit()}");
        sb.AppendLine();

        // --- Player ---
        sb.AppendLine("## Joueur");
        if (player != null)
        {
            sb.AppendLine($"- Objet : `{PathOf(player)}`");
            sb.AppendLine($"- Position : {V(player.position)}");
            sb.AppendLine($"- Rotation (euler) : {V(player.eulerAngles, "F1")}");
        }
        else
        {
            sb.AppendLine("- (joueur introuvable — positions relatives à la caméra)");
        }
        AppendGround(sb, refPos, player);
        sb.AppendLine();

        // --- Camera ---
        sb.AppendLine("## Caméra");
        if (cam != null)
        {
            sb.AppendLine($"- Objet : `{PathOf(cam.transform)}`");
            sb.AppendLine($"- Position : {V(cam.transform.position)}");
            sb.AppendLine($"- Rotation (euler) : {V(cam.transform.eulerAngles, "F1")}");
            sb.AppendLine($"- {(cam.orthographic ? "Taille ortho : " + F(cam.orthographicSize) : "FOV : " + F(cam.fieldOfView, "F1"))}");
            if (player != null) sb.AppendLine($"- Distance au joueur : {F(Vector3.Distance(cam.transform.position, player.position))} m");
        }
        else
        {
            sb.AppendLine("- (pas de Camera.main)");
        }
        sb.AppendLine();

        // --- Zone ---
        sb.AppendLine("## Zone la plus proche");
        snap.ZoneLabel = AppendNearestZone(sb, refPos);
        sb.AppendLine();

        // --- Screen centre ---
        sb.AppendLine("## Sous le centre de l'écran");
        if (cam != null) AppendCenterHits(sb, cam, player);
        else sb.AppendLine("- (pas de caméra)");
        sb.AppendLine();

        // --- Rendering under the centre (RenderProbe: material / shader, terrain layers, lighting) ---
        sb.AppendLine("## Rendu (sonde)");
        try { sb.Append(RenderProbe.Describe(cam)); }
        catch (Exception e) { sb.AppendLine($"- (sonde en échec : {e.Message})"); }
        sb.AppendLine("- Isoler un défaut visuel : console `sonde` (une capture par système coupé, dans bugs/SONDE-*).");
        sb.AppendLine();

        // --- Nearby renderers ---
        sb.AppendLine($"## Objets proches (renderers à moins de {NearbyRadius:0} m, {NearbyCount} max)");
        AppendNearbyRenderers(sb, refPos, player, cam);
        sb.AppendLine();

        // --- Terrain trees ---
        sb.AppendLine($"## Arbres de terrain les plus proches ({TreeCount})");
        AppendNearestTrees(sb, refPos);
        sb.AppendLine();

        // --- Console ---
        sb.AppendLine("## Console (20 derniers warnings / erreurs)");
        string[] logs = BugReportLogBuffer.Snapshot();
        if (logs.Length == 0)
        {
            sb.AppendLine("- (aucun)");
        }
        else
        {
            sb.AppendLine("```");
            foreach (string l in logs) sb.AppendLine(l);
            sb.AppendLine("```");
        }

        snap.ContextMarkdown = sb.ToString();
        return snap;
    }

    // ===================== Sections =====================

    static void AppendGround(StringBuilder sb, Vector3 pos, Transform player)
    {
        Terrain terrain = TerrainAt(pos);
        if (terrain != null)
        {
            float groundY = terrain.SampleHeight(pos) + terrain.GetPosition().y;
            sb.AppendLine($"- Tuile de terrain : `{terrain.name}` (TerrainData `{(terrain.terrainData != null ? terrain.terrainData.name : "?")}`)");
            sb.AppendLine($"- Hauteur du terrain sous le joueur : {F(groundY)} (écart joueur - sol : {F(pos.y - groundY)} m)");
        }
        else
        {
            sb.AppendLine("- Tuile de terrain : (aucune sous cette position)");
        }

        RaycastHit hit;
        if (FirstHitIgnoring(new Ray(pos + Vector3.up * 2f, Vector3.down), 500f, player, QueryTriggerInteraction.Ignore, out hit))
        {
            sb.AppendLine($"- Sol physique (raycast vers le bas) : `{PathOf(hit.collider.transform)}` à y = {F(hit.point.y)}");
        }
        else
        {
            sb.AppendLine("- Sol physique (raycast vers le bas) : rien touché sur 500 m");
        }
    }

    static string AppendNearestZone(StringBuilder sb, Vector3 pos)
    {
        QuestZone best = null;
        float bestDist = float.MaxValue;
        foreach (QuestZone z in UnityEngine.Object.FindObjectsByType<QuestZone>(FindObjectsSortMode.None))
        {
            float d = Vector3.Distance(pos, z.transform.position);
            if (d < bestDist) { bestDist = d; best = z; }
        }

        if (best == null)
        {
            sb.AppendLine("- (aucune QuestZone dans la scène)");
            return "(aucune zone)";
        }

        sb.AppendLine($"- {best.DisplayName} (id `{best.zoneName}`, type {best.zoneType}) à {F(bestDist, "F1")} m");
        return best.DisplayName;
    }

    static void AppendCenterHits(StringBuilder sb, Camera cam, Transform player)
    {
        Ray ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
        RaycastHit[] hits = Physics.RaycastAll(ray, CenterRayDistance, ~0, QueryTriggerInteraction.Collide);
        if (hits.Length == 0)
        {
            sb.AppendLine($"- rien touché sur {CenterRayDistance:0} m");
            return;
        }

        Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
        int shown = Mathf.Min(hits.Length, MaxCenterHits);
        for (int i = 0; i < shown; i++)
        {
            RaycastHit h = hits[i];
            Collider c = h.collider;
            var tags = new List<string>();
            if (c.isTrigger) tags.Add("trigger");
            if (player != null && c.transform.IsChildOf(player)) tags.Add("joueur");
            string tagText = tags.Count > 0 ? " [" + string.Join(", ", tags.ToArray()) + "]" : "";

            sb.AppendLine($"{i + 1}. `{PathOf(c.transform)}`{tagText} — {F(h.distance, "F1")} m, point {V(h.point)}, " +
                          $"layer `{LayerMask.LayerToName(c.gameObject.layer)}`, collider {c.GetType().Name}, prefab : {PrefabSource(c.gameObject)}");

            var terrainCollider = c as TerrainCollider;
            if (terrainCollider != null)
            {
                Terrain terrain = c.GetComponent<Terrain>();
                if (terrain != null)
                {
                    List<TreeHit> trees = NearestTrees(h.point, 1, terrain);
                    if (trees.Count > 0)
                    {
                        TreeHit t = trees[0];
                        sb.AppendLine($"   - Arbre de terrain le plus proche du point : {t.Prototype} à {V(t.World)} " +
                                      $"(échelle l {F(t.Instance.widthScale)} / h {F(t.Instance.heightScale)}, à {F(t.Distance)} m du point)");
                    }
                    else
                    {
                        sb.AppendLine("   - (pas d'arbre sur cette tuile)");
                    }
                }
            }
        }
        if (hits.Length > shown) sb.AppendLine($"- ... et {hits.Length - shown} autre(s) impact(s) plus loin");
    }

    static void AppendNearbyRenderers(StringBuilder sb, Vector3 pos, Transform player, Camera cam)
    {
        var found = new List<KeyValuePair<float, Renderer>>();
        var seenOwners = new HashSet<GameObject>();
        var huge = new List<string>();
        float r2 = NearbyRadius * NearbyRadius;

        foreach (Renderer r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
        {
            if (!r.enabled || !r.gameObject.activeInHierarchy) continue;
            if (player != null && r.transform.IsChildOf(player)) continue;
            if (cam != null && r.transform.IsChildOf(cam.transform)) continue;
            float d2 = r.bounds.SqrDistance(pos);
            if (d2 > r2) continue;
            // Volumes (fog, water planes...) contain the player and would top the list.
            Vector3 s = r.bounds.size;
            if (Mathf.Max(s.x, Mathf.Max(s.y, s.z)) > HugeRendererSize)
            {
                huge.Add(r.name);
                continue;
            }
            found.Add(new KeyValuePair<float, Renderer>(d2, r));
        }
        found.Sort((a, b) => a.Key.CompareTo(b.Key));

        if (huge.Count > 0)
        {
            sb.AppendLine($"- Très grands objets englobants ignorés (> {HugeRendererSize:0} m) : {string.Join(", ", huge.ToArray())}");
            sb.AppendLine();
        }

        if (found.Count == 0)
        {
            sb.AppendLine("- (aucun)");
            return;
        }

        sb.AppendLine("| # | Distance | Objet | Prefab | Position | Taille (bounds) |");
        sb.AppendLine("|---|---|---|---|---|---|");
        int n = 0;
        foreach (var kv in found)
        {
            Renderer r = kv.Value;
            // Several LOD renderers of one object would clutter the table.
            LODGroup lod = r.GetComponentInParent<LODGroup>();
            GameObject owner = lod != null ? lod.gameObject : r.gameObject;
            if (!seenOwners.Add(owner)) continue;

            n++;
            sb.AppendLine($"| {n} | {F(Mathf.Sqrt(kv.Key), "F1")} m | `{Cell(PathOf(owner.transform))}` | {Cell(PrefabSource(owner))} | " +
                          $"{V(owner.transform.position)} | {V(r.bounds.size)} |");
            if (n >= NearbyCount) break;
        }
    }

    static void AppendNearestTrees(StringBuilder sb, Vector3 pos)
    {
        List<TreeHit> trees = NearestTrees(pos, TreeCount, null);
        if (trees.Count == 0)
        {
            sb.AppendLine("- (aucun arbre de terrain)");
            return;
        }

        sb.AppendLine("| # | Distance | Prototype | Tuile | Position | Échelle (l / h) | Écart / sol |");
        sb.AppendLine("|---|---|---|---|---|---|---|");
        for (int i = 0; i < trees.Count; i++)
        {
            TreeHit t = trees[i];
            float groundY = t.Terrain.SampleHeight(t.World) + t.Terrain.GetPosition().y;
            sb.AppendLine($"| {i + 1} | {F(t.Distance, "F1")} m | {Cell(t.Prototype)} | `{Cell(t.Terrain.name)}` | {V(t.World)} | " +
                          $"{F(t.Instance.widthScale)} / {F(t.Instance.heightScale)} | {F(t.World.y - groundY)} m |");
        }
    }

    // ===================== Terrain helpers =====================

    struct TreeHit
    {
        public Terrain Terrain;
        public TreeInstance Instance;
        public Vector3 World;
        public float Distance;
        public string Prototype;
    }

    static Terrain TerrainAt(Vector3 p)
    {
        foreach (Terrain t in Terrain.activeTerrains)
        {
            if (t == null || t.terrainData == null) continue;
            Vector3 o = t.GetPosition();
            Vector3 s = t.terrainData.size;
            if (p.x >= o.x && p.x <= o.x + s.x && p.z >= o.z && p.z <= o.z + s.z) return t;
        }
        return null;
    }

    /// <summary>The k nearest tree instances (all active terrains, or only one).</summary>
    static List<TreeHit> NearestTrees(Vector3 p, int k, Terrain onlyTerrain)
    {
        var best = new List<TreeHit>(k + 1);
        Terrain[] terrains = onlyTerrain != null ? new[] { onlyTerrain } : Terrain.activeTerrains;

        foreach (Terrain terrain in terrains)
        {
            if (terrain == null || terrain.terrainData == null) continue;
            TerrainData td = terrain.terrainData;
            Vector3 size = td.size;
            Vector3 origin = terrain.GetPosition();
            TreeInstance[] instances = td.treeInstances;
            TreePrototype[] prototypes = td.treePrototypes;

            for (int i = 0; i < instances.Length; i++)
            {
                Vector3 world = Vector3.Scale(instances[i].position, size) + origin;
                float d = Vector3.Distance(world, p);
                if (best.Count >= k && d >= best[best.Count - 1].Distance) continue;

                int idx = instances[i].prototypeIndex;
                string proto = idx >= 0 && idx < prototypes.Length && prototypes[idx].prefab != null
                    ? prototypes[idx].prefab.name
                    : "(prototype " + idx + ")";

                var hit = new TreeHit { Terrain = terrain, Instance = instances[i], World = world, Distance = d, Prototype = proto };
                int insertAt = best.FindIndex(b => b.Distance > d);
                if (insertAt < 0) best.Add(hit); else best.Insert(insertAt, hit);
                if (best.Count > k) best.RemoveAt(best.Count - 1);
            }
        }
        return best;
    }

    // ===================== Generic helpers =====================

    static Transform FindPlayer()
    {
        return PlayerRegistry.LocalTransform;
    }

    static bool FirstHitIgnoring(Ray ray, float maxDistance, Transform ignoreRoot, QueryTriggerInteraction triggers, out RaycastHit result)
    {
        RaycastHit[] hits = Physics.RaycastAll(ray, maxDistance, ~0, triggers);
        Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
        foreach (RaycastHit h in hits)
        {
            if (ignoreRoot != null && h.collider.transform.IsChildOf(ignoreRoot)) continue;
            result = h;
            return true;
        }
        result = default(RaycastHit);
        return false;
    }

    static string SceneList()
    {
        var names = new List<string>();
        for (int i = 0; i < SceneManager.sceneCount; i++) names.Add(SceneManager.GetSceneAt(i).name);
        string active = SceneManager.GetActiveScene().name;
        return names.Count <= 1 ? active : active + " (chargées : " + string.Join(", ", names.ToArray()) + ")";
    }

    public static string PathOf(Transform t)
    {
        if (t == null) return "(null)";
        var sb = new StringBuilder(t.name);
        for (Transform p = t.parent; p != null; p = p.parent) sb.Insert(0, p.name + "/");
        return sb.ToString();
    }

    static string PrefabSource(GameObject go)
    {
#if UNITY_EDITOR
        if (UnityEditor.PrefabUtility.IsPartOfPrefabInstance(go))
        {
            string assetPath = UnityEditor.PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go);
            if (!string.IsNullOrEmpty(assetPath)) return "`" + assetPath + "`";
        }
#endif
        // Prefabs instantiated at runtime keep the "(Clone)" suffix on their root.
        for (Transform t = go.transform; t != null; t = t.parent)
        {
            if (t.name.EndsWith("(Clone)", StringComparison.Ordinal))
                return t.name.Substring(0, t.name.Length - "(Clone)".Length).Trim() + " (instancié)";
        }
        return "-";
    }

    static string GitCommit()
    {
#if UNITY_EDITOR
        try
        {
            string gitDir = Path.Combine(Directory.GetParent(Application.dataPath).FullName, ".git");
            string headPath = Path.Combine(gitDir, "HEAD");
            if (!File.Exists(headPath)) return "(pas de dépôt git)";

            string head = File.ReadAllText(headPath).Trim();
            if (!head.StartsWith("ref: ", StringComparison.Ordinal)) return Short(head) + " (HEAD détaché)";

            string refName = head.Substring(5).Trim();
            string branch = refName.StartsWith("refs/heads/", StringComparison.Ordinal) ? refName.Substring(11) : refName;
            string refPath = Path.Combine(gitDir, refName.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(refPath)) return Short(File.ReadAllText(refPath).Trim()) + " (" + branch + ")";

            string packed = Path.Combine(gitDir, "packed-refs");
            if (File.Exists(packed))
            {
                foreach (string line in File.ReadAllLines(packed))
                {
                    if (line.EndsWith(" " + refName, StringComparison.Ordinal))
                        return Short(line.Substring(0, line.IndexOf(' '))) + " (" + branch + ")";
                }
            }
            return "(inconnu, branche " + branch + ")";
        }
        catch (Exception e)
        {
            return "(erreur de lecture : " + e.Message + ")";
        }
#else
        return "(non disponible en build)";
#endif
    }

    static string Short(string sha)
    {
        return sha.Length > 10 ? sha.Substring(0, 10) : sha;
    }

    static string Cell(string s)
    {
        return s.Replace("|", "\\|");
    }

    static string F(float v, string fmt = "F2")
    {
        return v.ToString(fmt, Inv);
    }

    public static string V(Vector3 v, string fmt = "F2")
    {
        return "(" + F(v.x, fmt) + ", " + F(v.y, fmt) + ", " + F(v.z, fmt) + ")";
    }
}
