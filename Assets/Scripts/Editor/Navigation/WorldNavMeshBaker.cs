using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using Claudius.EditorTools.Paths;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

/// <summary>
/// NavMesh of the whole world, by blocks (ADR 0006). The world is cut into square cells of
/// <see cref="NavPilotZone.BlockSize"/> m (128) aligned on the origin; each cell with dry land gets its own
/// NavMeshData (an asset in <see cref="DataFolder"/>) on a <see cref="NavPilotZone"/> under the NavMeshWorld root.
///   - Resolution: a cell within <see cref="HamletMargin"/> m of a hamlet (fire, gathering point, door points) is
///     « fine » (voxel 0.1 m: the doorways stay open); the others are « coarse » (voxel <see cref="CoarseVoxel"/> m).
///     Both use tiles of 32 m (320 or 200 voxels) built on the world origin, so a block holds exactly 4 × 4 tiles and
///     the tile grids of two blocks line up at their seam.
///   - Seams: after a bake, every seam of a rebuilt block is probed every <see cref="SeamStep"/> m (a short path
///     across it). Where the NavMesh does not join the two blocks by itself (two resolutions, or tiles of two data
///     not stitched), a NavMesh link is added (<see cref="NavMeshLinkSet"/>, loaded by <see cref="NavMeshLinkLoader"/>).
///   - Pontoon ramps whose foot is in the water get a link to the dry bank, as in the pilot.
///   - Queue: the blocks to bake are the « dirty » ones of <see cref="NavMeshDirtyZones"/>; the bake menus first mark
///     their blocks, then bake the queue in order (hamlets, then by distance to them), one block at a time, under
///     a progress bar that can be cancelled. A cancelled or interrupted bake resumes with « recuire les zones
///     modifiées ». Game.unity is saved first (copy in Library/ClaudiusDev/SceneBackups), then every
///     <see cref="SaveEvery"/> blocks and at the end.
///   - A block already baked is rebuilt in place (same asset, same zone): no scene change. That is what the
///     automatic rebake after an edit does (<see cref="StartAuto"/>, asynchronous, a few blocks only).
/// The old pilot volume of the Poste de garde (NavMeshPilot root) is removed: the blocks cover it.
/// </summary>
public static class WorldNavMeshBaker
{
    public const string MenuRoot = "Tools/Claudius/World/Monde/";
    const string RootName = "NavMeshWorld";
    const string LegacyRootName = "NavMeshPilot";
    const string DataFolder = "Assets/Scenes/Game/NavMesh";
    const string LinkSetPath = DataFolder + "/NavMeshLinks.asset";

    public const float FineVoxel = 0.1f;
    public const float CoarseVoxel = 0.16f;
    const float TileWorldSize = 32f;          // 320 voxels of 0.1 m, 200 of 0.16 m; 4 tiles per block
    const float HamletMargin = 50f;           // around the hamlet's points: palisades, yards, the near edge of the woods
    const float PathMargin = 20f;
    const float CollectPad = 4f;              // geometry read past the block's side (trunks across it, erosion)
    const float BelowGround = 6f;
    const float AboveTop = 30f;
    const float LandSampleStep = 8f;
    const int SaveEvery = 25;
    const float SeamStep = 4f;
    const float SeamProbe = 1f;
    const float SeamMaxLinkWidth = 16f;
    const float LinkBankSearch = 6f;
    const float DoorOnMeshTolerance = 0.6f;

    static bool busy;
    /// <summary>A bake is under way (the edit watcher ignores its own changes).</summary>
    public static bool Busy => busy || autoQueue.Count > 0 || autoOp != null;

    // ───────────────────────── Menus ─────────────────────────

    [MenuItem(MenuRoot + "NavMesh - cuire les hameaux", priority = 50)]
    static void BakeHamletsMenu() => BakeTier(Tier.Hamlets);

    [MenuItem(MenuRoot + "NavMesh - cuire hameaux, sentiers et lisières", priority = 51)]
    static void BakePathsMenu() => BakeTier(Tier.Paths);

    [MenuItem(MenuRoot + "NavMesh - tout cuire (monde entier)", priority = 52)]
    static void BakeAllMenu() => BakeTier(Tier.World);

    [MenuItem(MenuRoot + "NavMesh - recuire les zones modifiées", priority = 53)]
    static void RebakeDirtyMenu() => Run("zones modifiées");

    [MenuItem(MenuRoot + "NavMesh - marquer la sélection à recuire", priority = 54)]
    static void MarkSelectionMenu()
    {
        int n = 0;
        foreach (GameObject go in Selection.gameObjects) n += NavMeshDirtyZones.MarkObject(go, "sélection");
        Debug.Log($"[NAV] {n} bloc(s) marqué(s) à recuire ({NavMeshDirtyZones.Count} en attente).");
    }

    [MenuItem(MenuRoot + "NavMesh - état", priority = 55)]
    static void StatusMenu() => Debug.Log("[NAV] " + Status());

    [MenuItem(MenuRoot + "NavMesh - recuisson automatique (activer ou couper)", priority = 56)]
    static void ToggleAutoMenu()
    {
        NavMeshDirtyZones.AutoRebake = !NavMeshDirtyZones.AutoRebake;
        Debug.Log("[NAV] Recuisson automatique après une modification : " + (NavMeshDirtyZones.AutoRebake ? "ACTIVE" : "COUPÉE (avertissement seulement)") + ".");
    }

    [MenuItem(MenuRoot + "NavMesh - recuisson automatique (activer ou couper)", true)]
    static bool ToggleAutoValidate()
    {
        Menu.SetChecked(MenuRoot + "NavMesh - recuisson automatique (activer ou couper)", NavMeshDirtyZones.AutoRebake);
        return true;
    }

    [MenuItem(MenuRoot + "NavMesh - retirer du monde (garde les fichiers)", priority = 57)]
    static void RemoveMenu()
    {
        if (!CheckScene(out Scene scene)) return;
        if (!EditorUtility.DisplayDialog("NavMesh", "Retirer tous les blocs de NavMesh de Game.unity ? Les fichiers de " + DataFolder +
                                         " sont gardés (une nouvelle cuisson les réécrit). Les PNJ marcheront à l'ancienne.", "Retirer", "Annuler")) return;
        if (!NavMeshBakeSources.SaveFirst(scene, "avant_retrait_navmesh")) return;
        GameObject root = FindRoot(scene, RootName);
        if (root != null) Object.DestroyImmediate(root);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log("[NAV] Blocs de NavMesh retirés de Game.unity (fichiers gardés). Game.unity sauvée.");
    }

    // ───────────────────────── Plan ─────────────────────────

    enum Tier { Hamlets, Paths, World }

    /// <summary>Cells and their role, computed from the open scene.</summary>
    sealed class Plan
    {
        public readonly HashSet<long> fine = new HashSet<long>();
        public readonly HashSet<long> paths = new HashSet<long>();
        public readonly HashSet<long> world = new HashSet<long>();
        public readonly List<Vector3> hamletCentres = new List<Vector3>();

        public float Distance(long key)
        {
            Unkey(key, out int x, out int z);
            Vector3 c = new Vector3((x + 0.5f) * NavPilotZone.BlockSize, 0f, (z + 0.5f) * NavPilotZone.BlockSize);
            float best = float.MaxValue;
            foreach (Vector3 h in hamletCentres) best = Mathf.Min(best, WorldRouteGraph.FlatDistance(c, h));
            return best;
        }
    }

    static Plan BuildPlan()
    {
        var plan = new Plan();

        // Hamlets: fine cells.
        foreach (NPCHamlet h in Object.FindObjectsByType<NPCHamlet>(FindObjectsSortMode.None))
        {
            bool any = false;
            Bounds b = default;
            void Grow(Vector3 p) { if (!any) { b = new Bounds(p, Vector3.zero); any = true; } else b.Encapsulate(p); }
            Grow(h.GatheringPoint);
            if (h.Campfire != null) Grow(h.Campfire.transform.position);
            foreach (NPCHome home in h.Homes) if (home != null) { Grow(home.Door); Grow(home.transform.position); }
            if (!any) continue;
            plan.hamletCentres.Add(b.center);
            b.Expand(HamletMargin * 2f);
            AddCells(plan.fine, b);
        }

        // Paths and the edges of the hamlets (one ring around them).
        foreach (long k in plan.fine)
        {
            Unkey(k, out int x, out int z);
            for (int dx = -1; dx <= 1; dx++) for (int dz = -1; dz <= 1; dz++) plan.paths.Add(Key(x + dx, z + dz));
        }
        WorldPathNetwork network = Object.FindFirstObjectByType<WorldPathNetwork>();
        if (network != null && network.paths != null)
            foreach (WorldPathNetwork.Path p in network.paths)
                if (p != null && p.points != null)
                    foreach (Vector3 pt in p.points)
                        AddCells(plan.paths, new Bounds(pt, new Vector3(PathMargin * 2f, 1f, PathMargin * 2f)));

        // The world: every cell of a terrain.
        foreach (Terrain t in Terrain.activeTerrains)
        {
            if (t == null || t.terrainData == null) continue;
            Vector3 o = t.transform.position, size = t.terrainData.size;
            AddCells(plan.world, new Bounds(o + size * 0.5f, new Vector3(size.x - 0.02f, 1f, size.z - 0.02f)));
        }
        plan.paths.IntersectWith(plan.world);
        plan.fine.IntersectWith(plan.world);
        plan.paths.UnionWith(plan.fine);
        return plan;
    }

    static void AddCells(HashSet<long> set, Bounds b)
    {
        int x0 = NavPilotZone.BlockIndex(b.min.x), x1 = NavPilotZone.BlockIndex(b.max.x);
        int z0 = NavPilotZone.BlockIndex(b.min.z), z1 = NavPilotZone.BlockIndex(b.max.z);
        for (int x = x0; x <= x1; x++) for (int z = z0; z <= z1; z++) set.Add(Key(x, z));
    }

    public static long Key(int x, int z) => NavPilotZone.BlockKey(x, z);
    public static void Unkey(long key, out int x, out int z) { x = (int)(key >> 32); z = (int)(uint)(key & 0xffffffffL); }

    /// <summary>Cells of the hamlets (fine), for <see cref="NavMeshDirtyZones.MarkHamlets"/>.</summary>
    public static HashSet<long> HamletCells() => BuildPlan().fine;

    static void BakeTier(Tier tier)
    {
        if (!CheckScene(out _)) return;
        Plan plan = BuildPlan();
        HashSet<long> cells = tier == Tier.Hamlets ? plan.fine : tier == Tier.Paths ? plan.paths : plan.world;
        string what = tier == Tier.Hamlets ? "hameaux" : tier == Tier.Paths ? "hameaux, sentiers et lisières" : "monde entier";
        int before = NavMeshDirtyZones.Count;
        foreach (long k in cells) NavMeshDirtyZones.Enqueue(k, "cuisson : " + what);
        Debug.Log($"[NAV] Cuisson « {what} » : {cells.Count} bloc(s) de {NavPilotZone.BlockSize:F0} m mis en file ({NavMeshDirtyZones.Count} en attente, {before} avant). " +
                  $"Estimation : ~{Estimate(plan, NavMeshDirtyZones.Keys())}.");
        Run(what, plan);
    }

    static string Estimate(Plan plan, IEnumerable<long> keys)
    {
        int fine = 0, coarse = 0;
        foreach (long k in keys) { if (plan.fine.Contains(k)) fine++; else coarse++; }
        // Measured on the pilot (fine, ~4 ha in ~10-20 s); coarse blocks are ~4 times cheaper. To be refined by the log.
        float minutes = (fine * 12f + coarse * 4f) / 60f;
        return $"{fine} fin(s) + {coarse} grossier(s), {minutes:F0} à {minutes * 2.5f:F0} min";
    }

    // ───────────────────────── Run ─────────────────────────

    static bool CheckScene(out Scene scene)
    {
        scene = SceneManager.GetActiveScene();
        if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogWarning("[NAV] Pas en Play."); return false; }
        if (PropEditWindow.SessionOpen) { Debug.LogWarning("[NAV] Une zone de l'éditeur de props est ouverte : la valider ou l'annuler d'abord."); return false; }
        if (scene.name != "Game") { Debug.LogError("[NAV] Ouvrir Game.unity (scène active : " + scene.name + ")."); return false; }
        return true;
    }

    /// <summary>Bakes every block of the dirty queue (cancellable; what is left stays in the queue).</summary>
    static void Run(string what, Plan plan = null)
    {
        if (!CheckScene(out Scene scene)) return;
        StopAuto("cuisson manuelle");
        if (NavMeshDirtyZones.Count == 0) { Debug.Log("[NAV] Aucune zone à recuire."); return; }
        if (!NavMeshBakeSources.SaveFirst(scene, "avant_navmesh")) return;

        var log = new StringBuilder();
        int agentType = NavMeshBakeSources.EnsureNpcAgentType(log);
        if (agentType == NPCNavPilot.NoAgentType) return;
        plan = plan ?? BuildPlan();

        var queue = new List<long>(NavMeshDirtyZones.Keys());
        queue.Sort((a, b) =>
        {
            int fa = plan.fine.Contains(a) ? 0 : plan.paths.Contains(a) ? 1 : 2, fb = plan.fine.Contains(b) ? 0 : plan.paths.Contains(b) ? 1 : 2;
            return fa != fb ? fa.CompareTo(fb) : plan.Distance(a).CompareTo(plan.Distance(b));
        });

        var watch = Stopwatch.StartNew();
        busy = true;
        var done = new List<long>();
        int baked = 0, water = 0, empty = 0, sinceSave = 0;
        double fineSeconds = 0, coarseSeconds = 0;
        int fineCount = 0, coarseCount = 0;
        bool cancelled = false;
        var stats = new NavMeshBakeSources.Stats();
        try
        {
            EditorUtility.DisplayProgressBar("NavMesh du monde", "Préparation (index des arbres, props de sentier)", 0f);
            RemoveLegacyPilot(scene, log);
            GameObject root = EnsureRoot(scene, agentType, out NavMeshLinkLoader loader);
            var ctx = new Context(scene, root, agentType, stats);
            log.AppendLine($"Index : {ctx.trees.Count} arbres de terrain à tronc ({watch.Elapsed.TotalSeconds:F1} s).");

            for (int i = 0; i < queue.Count; i++)
            {
                long key = queue[i];
                Unkey(key, out int x, out int z);
                bool fine = plan.fine.Contains(key);
                string label = $"Bloc {i + 1}/{queue.Count} ({x}, {z}) {(fine ? "fin, hameau" : "grossier")} — {watch.Elapsed.TotalMinutes:F0} min";
                if (EditorUtility.DisplayCancelableProgressBar("NavMesh du monde (Annuler = reprendre plus tard)", label, i / (float)queue.Count))
                { cancelled = true; break; }

                var blockWatch = Stopwatch.StartNew();
                Result r = BakeBlock(ctx, x, z, fine ? FineVoxel : CoarseVoxel, false);
                blockWatch.Stop();
                if (r == Result.Baked)
                {
                    baked++;
                    if (fine) { fineSeconds += blockWatch.Elapsed.TotalSeconds; fineCount++; }
                    else { coarseSeconds += blockWatch.Elapsed.TotalSeconds; coarseCount++; }
                }
                else if (r == Result.Water) water++;
                else empty++;
                NavMeshDirtyZones.Remove(key);
                done.Add(key);
                if (++sinceSave >= SaveEvery)
                {
                    sinceSave = 0;
                    AssetDatabase.SaveAssets();
                    if (scene.isDirty) EditorSceneManager.SaveScene(scene);
                }
            }

            EditorUtility.DisplayProgressBar("NavMesh du monde", "Coutures entre blocs", 0.95f);
            Seams(done, loader, agentType, log);
            EditorUtility.DisplayProgressBar("NavMesh du monde", "Rampes de ponton", 0.97f);
            RampLinks(done, loader, agentType, log);
            int obstacles = AddPlayerObstacles(scene);
            if (obstacles > 0) log.AppendLine($"NavMeshObstacle (immobile, découpe) ajouté sur {obstacles} joueur(s).");
            EditorUtility.DisplayProgressBar("NavMesh du monde", "Vérifications", 0.99f);
            Report(done, agentType, log);

            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }
        finally
        {
            busy = false;
            EditorUtility.ClearProgressBar();
        }

        var head = new StringBuilder();
        head.AppendLine($"[NAV] NavMesh « {what} » : {done.Count}/{queue.Count} bloc(s) traités en {watch.Elapsed.TotalMinutes:F1} min" +
                        (cancelled ? $" — ANNULÉ, {NavMeshDirtyZones.Count} bloc(s) restent en file : « NavMesh - recuire les zones modifiées » reprend." : "."));
        head.AppendLine($"Cuits : {baked} ({fineCount} fins en {Avg(fineSeconds, fineCount)} s/bloc, {coarseCount} grossiers en {Avg(coarseSeconds, coarseCount)} s/bloc) ; " +
                        $"eau seule : {water} ; vides : {empty}.");
        head.AppendLine($"Colliders écartés : {stats.dropped} ; toits non praticables : {stats.roofs} ; Interactable : {stats.interactable}.");
        if (stats.large.Count > 0) head.AppendLine("Grands colliders pris (à vérifier s'ils bloquent un passage) : " + string.Join(", ", stats.large));
        head.Append(Status()).AppendLine();
        Debug.Log(head.ToString() + log + "Game.unity sauvée.");
    }

    static string Avg(double seconds, int n) => n > 0 ? (seconds / n).ToString("F1") : "-";

    /// <summary>What every block of a run shares: indexes built once.</summary>
    sealed class Context
    {
        public readonly Scene scene;
        public readonly GameObject root;
        public readonly int agentType;
        public readonly NavMeshBakeSources.TreeIndex trees;
        public readonly NavMeshBakeSources.PathPropBoxes props;
        public readonly NavMeshBakeSources.Stats stats;
        public readonly float water;

        public Context(Scene scene, GameObject root, int agentType, NavMeshBakeSources.Stats stats)
        {
            this.scene = scene;
            this.root = root;
            this.agentType = agentType;
            this.stats = stats;
            trees = NavMeshBakeSources.TreeIndex.Build();
            props = new NavMeshBakeSources.PathPropBoxes();
            water = NavMeshBakeSources.WaterHeight();
        }
    }

    enum Result { Baked, Water, Empty }

    /// <summary>World box of cell (x, z): its square, from under the lowest ground (or water) to above the highest.</summary>
    static bool CellBounds(int x, int z, float water, out Bounds bounds)
    {
        float s = NavPilotZone.BlockSize;
        float x0 = x * s, z0 = z * s;
        float minY = float.MaxValue, maxY = float.MinValue;
        bool land = false;
        for (float px = x0; px <= x0 + s; px += LandSampleStep)
        for (float pz = z0; pz <= z0 + s; pz += LandSampleStep)
        {
            Terrain t = NavMeshBakeSources.TerrainAt(px, pz);
            if (t == null) continue;
            float y = t.SampleHeight(new Vector3(px, 0f, pz)) + t.transform.position.y;
            minY = Mathf.Min(minY, y);
            maxY = Mathf.Max(maxY, y);
            if (float.IsNaN(water) || y > water - 0.1f) land = true;
        }
        if (minY > maxY) { bounds = default; return false; }
        if (!float.IsNaN(water)) minY = Mathf.Min(minY, water - 2f);
        minY -= BelowGround;
        maxY += AboveTop;
        bounds = new Bounds(new Vector3(x0 + s * 0.5f, (minY + maxY) * 0.5f, z0 + s * 0.5f), new Vector3(s, maxY - minY, s));
        return land;
    }

    static void CollectBlock(Context ctx, Bounds cell, List<NavMeshBuildSource> sources)
    {
        Bounds collect = cell;
        collect.Expand(new Vector3(CollectPad * 2f, 0f, CollectPad * 2f));
        NavMeshBakeSources.CollectScene(ctx.scene, collect, sources, ctx.stats);
        ctx.trees.AddTo(collect, sources);
        ctx.props.AddTo(collect, sources);
        NavMeshBakeSources.AddWater(collect, sources, out _);
    }

    /// <summary>Build volume: the cell, a hair inside its sides, so that exactly its 4 × 4 tiles are built.</summary>
    static Bounds BuildVolume(Bounds cell)
    {
        Bounds b = cell;
        b.Expand(new Vector3(-0.02f, 0f, -0.02f));
        return b;
    }

    static int TileSize(float voxel) => Mathf.RoundToInt(TileWorldSize / voxel);

    static string BlockName(int x, int z) => $"NavBlock_{x}_{z}";
    static string AssetPath(int x, int z) => $"{DataFolder}/{BlockName(x, z)}.asset";

    /// <summary>
    /// Bakes cell (x, z) at <paramref name="voxel"/>: its data asset is rewritten in place when it exists (the zone
    /// keeps its reference), else created with its zone. A cell of water only, or with no walkable ground, loses its
    /// block.
    /// </summary>
    static Result BakeBlock(Context ctx, int x, int z, float voxel, bool inPlaceOnly)
    {
        if (!CellBounds(x, z, ctx.water, out Bounds cell)) { RemoveBlock(ctx.root, x, z); return Result.Water; }
        var sources = new List<NavMeshBuildSource>();
        CollectBlock(ctx, cell, sources);
        NavMeshBuildSettings settings = NavMeshBakeSources.BuildSettings(ctx.agentType, voxel, TileSize(voxel));
        NavMeshData data = UnityEngine.AI.NavMeshBuilder.BuildNavMeshData(settings, sources, BuildVolume(cell), Vector3.zero, Quaternion.identity);
        if (data == null) { RemoveBlock(ctx.root, x, z); return Result.Empty; }
        Store(ctx.root, x, z, cell, ctx.agentType, voxel, data);
        return Result.Baked;
    }

    /// <summary>The new data of cell (x, z) into its asset (in place when it exists) and its zone.</summary>
    static void Store(GameObject root, int x, int z, Bounds cell, int agentType, float voxel, NavMeshData data)
    {
        data.name = BlockName(x, z);
        string path = AssetPath(x, z);
        EnsureFolder(DataFolder);
        NavPilotZone zone = FindBlockZone(root, x, z);
        var asset = AssetDatabase.LoadAssetAtPath<NavMeshData>(path);
        if (asset != null)
        {
            if (zone != null) zone.Unload();
            Bounds built = data.sourceBounds;
            EditorUtility.CopySerialized(data, asset);
            asset.name = BlockName(x, z);
            if ((asset.sourceBounds.center - built.center).sqrMagnitude > 0.01f || (asset.sourceBounds.size - built.size).sqrMagnitude > 0.01f)
                Debug.LogWarning($"[NAV] Bloc ({x}, {z}) : la copie des nouvelles données dans {path} semble ne pas avoir pris (limites {asset.sourceBounds} au lieu de {built}). " +
                                 "Le signaler ; contournement : supprimer le fichier et relancer la cuisson du bloc.");
            Object.DestroyImmediate(data);
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssetIfDirty(asset);
            data = asset;
        }
        else AssetDatabase.CreateAsset(data, path);

        bool sameZone = zone != null && zone.Data == data && zone.IsBlock && Mathf.Approximately(zone.VoxelSize, voxel)
                        && zone.AgentTypeID == agentType && (zone.WorldBounds.center - cell.center).sqrMagnitude < 1e-4f
                        && (zone.WorldBounds.size - cell.size).sqrMagnitude < 1e-4f;
        if (sameZone) { zone.Reload(); return; }   // nothing of the scene changes
        if (zone == null)
        {
            var go = new GameObject(BlockName(x, z));
            go.transform.SetParent(root.transform, false);
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            zone = go.AddComponent<NavPilotZone>();
        }
        zone.SetupBlock(x, z, cell, agentType, voxel, data);
        EditorUtility.SetDirty(zone);
    }

    static void RemoveBlock(GameObject root, int x, int z)
    {
        NavPilotZone zone = FindBlockZone(root, x, z);
        if (zone != null) Object.DestroyImmediate(zone.gameObject);
        if (AssetDatabase.LoadAssetAtPath<NavMeshData>(AssetPath(x, z)) != null) AssetDatabase.DeleteAsset(AssetPath(x, z));
    }

    static NavPilotZone FindBlockZone(GameObject root, int x, int z)
    {
        NavPilotZone loaded = NavPilotZone.FindBlock(x, z);
        if (loaded != null) return loaded;
        if (root == null) return null;
        Transform t = root.transform.Find(BlockName(x, z));
        return t != null ? t.GetComponent<NavPilotZone>() : null;
    }

    static void EnsureFolder(string folder)
    {
        if (AssetDatabase.IsValidFolder(folder)) return;
        string parent = Path.GetDirectoryName(folder).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
    }

    static GameObject FindRoot(Scene scene, string name)
    {
        foreach (GameObject g in scene.GetRootGameObjects()) if (g.name == name) return g;
        return null;
    }

    static GameObject EnsureRoot(Scene scene, int agentType, out NavMeshLinkLoader loader)
    {
        GameObject root = FindRoot(scene, RootName);
        if (root == null)
        {
            root = new GameObject(RootName);
            SceneManager.MoveGameObjectToScene(root, scene);
        }
        loader = root.GetComponent<NavMeshLinkLoader>();
        if (loader == null) loader = root.AddComponent<NavMeshLinkLoader>();
        EnsureFolder(DataFolder);
        var set = AssetDatabase.LoadAssetAtPath<NavMeshLinkSet>(LinkSetPath);
        if (set == null)
        {
            set = ScriptableObject.CreateInstance<NavMeshLinkSet>();
            AssetDatabase.CreateAsset(set, LinkSetPath);
        }
        if (set.agentTypeID != agentType) { set.agentTypeID = agentType; set.links.Clear(); EditorUtility.SetDirty(set); }
        if (loader.Set != set) { loader.Set = set; EditorUtility.SetDirty(loader); }
        return root;
    }

    static void RemoveLegacyPilot(Scene scene, StringBuilder log)
    {
        GameObject legacy = FindRoot(scene, LegacyRootName);
        if (legacy == null) return;
        Object.DestroyImmediate(legacy);
        log.AppendLine("Ancien pilote « " + LegacyRootName + " » (Poste de garde) retiré de la scène : les blocs le couvrent. " +
                       "Son fichier Assets/Scenes/Game/NavMesh_Hamlet_Poste_de_garde.asset ne sert plus (supprimable).");
    }

    // ───────────────────────── Seams ─────────────────────────

    /// <summary>
    /// Every seam of the blocks <paramref name="cells"/> with a loaded neighbour: probed every <see cref="SeamStep"/> m
    /// (a short path from one side to the other); where it does not pass, a link across (grouped up to
    /// <see cref="SeamMaxLinkWidth"/> m wide).
    /// </summary>
    static void Seams(IEnumerable<long> cells, NavMeshLinkLoader loader, int agentType, StringBuilder log)
    {
        if (loader == null || loader.Set == null) return;
        var seams = new HashSet<string>();
        var list = new List<(string key, bool alongX, int x, int z)>();
        foreach (long k in cells)
        {
            Unkey(k, out int x, out int z);
            if (NavPilotZone.FindBlock(x, z) == null) continue;
            void Add(bool alongX, int ax, int az, int bx, int bz)
            {
                if (NavPilotZone.FindBlock(ax, az) == null || NavPilotZone.FindBlock(bx, bz) == null) return;
                string key = $"seam:{(alongX ? "x" : "z")}:{ax}:{az}";
                if (seams.Add(key)) list.Add((key, alongX, ax, az));
            }
            Add(true, x, z, x + 1, z);
            Add(true, x - 1, z, x, z);
            Add(false, x, z, x, z + 1);
            Add(false, x, z - 1, x, z);
        }
        if (list.Count == 0) return;

        NavMeshLinkSet set = loader.Set;
        set.RemoveWhere(seams.Contains);
        loader.Reload();
        var filter = new NavMeshQueryFilter { agentTypeID = agentType, areaMask = NavMesh.AllAreas };
        var path = new NavMeshPath();
        int joined = 0, linked = 0, closed = 0, links = 0;
        var pending = new List<(Vector3 a, Vector3 b)>();
        foreach (var seam in list)
        {
            float s = NavPilotZone.BlockSize;
            float line = seam.alongX ? (seam.x + 1) * s : (seam.z + 1) * s;     // x = line (alongX) or z = line
            float from = (seam.alongX ? seam.z : seam.x) * s;
            pending.Clear();
            for (float t = from + SeamStep * 0.5f; t < from + s; t += SeamStep)
            {
                Vector3 pa = seam.alongX ? new Vector3(line - SeamProbe, 0f, t) : new Vector3(t, 0f, line - SeamProbe);
                Vector3 pb = seam.alongX ? new Vector3(line + SeamProbe, 0f, t) : new Vector3(t, 0f, line + SeamProbe);
                pa.y = WorldRouteGraph.GroundHeight(pa, 0f);
                pb.y = WorldRouteGraph.GroundHeight(pb, 0f);
                if (!Side(pa, line, seam.alongX, true, filter, out Vector3 ha) || !Side(pb, line, seam.alongX, false, filter, out Vector3 hb))
                { Flush(set, seam.key, pending, ref links); closed++; continue; }
                bool through = NavMesh.CalculatePath(ha, hb, filter, path) && path.status == NavMeshPathStatus.PathComplete
                               && PathLength(path) < 4f * SeamProbe + 2f;
                if (through) { Flush(set, seam.key, pending, ref links); joined++; continue; }
                linked++;
                pending.Add((ha, hb));
                if ((pending.Count) * SeamStep >= SeamMaxLinkWidth) Flush(set, seam.key, pending, ref links);
            }
            Flush(set, seam.key, pending, ref links);
        }
        EditorUtility.SetDirty(set);
        AssetDatabase.SaveAssetIfDirty(set);
        loader.Reload();
        log.AppendLine($"Coutures : {list.Count} entre blocs ; points sondés tous les {SeamStep:F0} m : {joined} soudés par le NavMesh, " +
                       $"{linked} reliés par {links} lien(s), {closed} sans sol praticable des deux côtés (eau, pente, mur).");
    }

    /// <summary>The mesh point near <paramref name="p"/>, on its side of the seam line.</summary>
    static bool Side(Vector3 p, float line, bool alongX, bool before, NavMeshQueryFilter filter, out Vector3 onMesh)
    {
        onMesh = p;
        if (!NavMesh.SamplePosition(p, out NavMeshHit hit, SeamProbe * 1.5f, filter)) return false;
        float c = alongX ? hit.position.x : hit.position.z;
        if (before ? c >= line : c <= line) return false;
        if (Mathf.Abs(hit.position.y - p.y) > 1.5f) return false;
        onMesh = hit.position;
        return true;
    }

    static void Flush(NavMeshLinkSet set, string key, List<(Vector3 a, Vector3 b)> pending, ref int links)
    {
        if (pending.Count == 0) return;
        Vector3 a = Vector3.zero, b = Vector3.zero;
        foreach (var p in pending) { a += p.a; b += p.b; }
        a /= pending.Count;
        b /= pending.Count;
        set.links.Add(new NavMeshLinkSet.Link { key = key, start = a, end = b, width = Mathf.Max(1f, pending.Count * SeamStep - 1f) });
        links++;
        pending.Clear();
    }

    static float PathLength(NavMeshPath path)
    {
        Vector3[] c = path.corners;
        float l = 0f;
        for (int i = 1; i < c.Length; i++) l += Vector3.Distance(c[i - 1], c[i]);
        return l;
    }

    // ───────────────────────── Pontoon ramps ─────────────────────────

    /// <summary>
    /// Pontoon ramps (RampCollider) in the blocks <paramref name="cells"/>: when the deck cannot be reached from the
    /// bank on the mesh (the ramp foot stands in the water), a link from the lowest dry point of the ramp to the bank.
    /// </summary>
    static void RampLinks(IEnumerable<long> cells, NavMeshLinkLoader loader, int agentType, StringBuilder log)
    {
        if (loader == null || loader.Set == null) return;
        var cellSet = new HashSet<long>(cells);
        var ramps = new List<BoxCollider>();
        foreach (BoxCollider ramp in Object.FindObjectsByType<BoxCollider>(FindObjectsSortMode.None))
        {
            if (ramp.name != "RampCollider") continue;
            Vector3 c = ramp.bounds.center;
            if (cellSet.Contains(Key(NavPilotZone.BlockIndex(c.x), NavPilotZone.BlockIndex(c.z)))) ramps.Add(ramp);
        }
        if (ramps.Count == 0) return;

        NavMeshLinkSet set = loader.Set;
        var keys = new HashSet<string>();
        foreach (BoxCollider r in ramps) keys.Add(RampKey(r));
        set.RemoveWhere(keys.Contains);
        loader.Reload();

        var filter = new NavMeshQueryFilter { agentTypeID = agentType, areaMask = NavMesh.AllAreas };
        var path = new NavMeshPath();
        foreach (BoxCollider ramp in ramps)
        {
            Transform r = ramp.transform;
            Vector3 c = ramp.center, half = ramp.size * 0.5f;
            Vector3 endA = r.TransformPoint(c + new Vector3(-half.x, half.y, 0f));
            Vector3 endB = r.TransformPoint(c + new Vector3(half.x, half.y, 0f));
            Vector3 low = endA.y <= endB.y ? endA : endB, high = endA.y <= endB.y ? endB : endA;
            Vector3 outward = low - high;
            outward.y = 0f;
            outward.Normalize();
            string pontoon = PrefabUtility.GetOutermostPrefabInstanceRoot(ramp.gameObject) is GameObject pr ? pr.name : ramp.transform.parent.name;

            if (!NavMesh.SamplePosition(high - outward * 1f, out NavMeshHit deck, 1.5f, filter))
            { log.AppendLine($"Ponton {pontoon} : pas de NavMesh sur le pont (rampe {high}) — à vérifier."); continue; }

            Vector3 bank = default;
            bool hasBank = false;
            for (float d = 0.5f; d <= LinkBankSearch && !hasBank; d += 0.5f)
            {
                Vector3 p = low + outward * d;
                p.y = WorldRouteGraph.GroundHeight(p, low.y);
                if (NavMesh.SamplePosition(p, out NavMeshHit h, 0.6f, filter) && Mathf.Abs(h.position.y - p.y) < 0.4f)
                { bank = h.position; hasBank = true; }
            }
            if (!hasBank) { log.AppendLine($"Ponton {pontoon} : aucune rive sèche sur le NavMesh à moins de {LinkBankSearch} m du pied de rampe."); continue; }

            if (NavMesh.CalculatePath(deck.position, bank, filter, path) && path.status == NavMeshPathStatus.PathComplete)
            { log.AppendLine($"Ponton {pontoon} : rampe praticable sur le NavMesh, pas de lien."); continue; }

            Vector3 rampLow = default;
            bool hasRamp = false;
            for (float t = 0f; t <= 1f && !hasRamp; t += 0.05f)
            {
                Vector3 p = Vector3.Lerp(low, high, t);
                if (NavMesh.SamplePosition(p, out NavMeshHit h, 0.5f, filter) && Mathf.Abs(h.position.y - p.y) < 0.3f)
                { rampLow = h.position; hasRamp = true; }
            }
            if (!hasRamp) { log.AppendLine($"Ponton {pontoon} : la rampe n'est pas sur le NavMesh — à vérifier."); continue; }

            float width = Mathf.Max(0.5f, half.z * 2f * r.lossyScale.z - 2f * NavMeshBakeSources.AgentRadius);
            set.links.Add(new NavMeshLinkSet.Link { key = RampKey(ramp), start = bank, end = rampLow, width = width });
            loader.Reload();
            bool ok = NavMesh.CalculatePath(deck.position, bank, filter, path) && path.status == NavMeshPathStatus.PathComplete;
            log.AppendLine($"Ponton {pontoon} : lien rive {bank} -> rampe {rampLow} ajouté ; pont -> rive {(ok ? "praticable" : "TOUJOURS COUPÉ")}.");
        }
        EditorUtility.SetDirty(set);
        AssetDatabase.SaveAssetIfDirty(set);
    }

    static string RampKey(BoxCollider ramp)
    {
        var sb = new StringBuilder(ramp.name);
        for (Transform t = ramp.transform.parent; t != null; t = t.parent) sb.Insert(0, t.name + "/");
        return "ramp:" + sb;
    }

    // ───────────────────────── Player obstacle ─────────────────────────

    /// <summary>A carving obstacle on every player (only while standing still): NPC paths go around a player at rest.</summary>
    static int AddPlayerObstacles(Scene scene)
    {
        int added = 0;
        foreach (PlayerControllerCC player in Object.FindObjectsByType<PlayerControllerCC>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (player.gameObject.scene != scene || player.GetComponent<NavMeshObstacle>() != null) continue;
            NavMeshObstacle o = player.gameObject.AddComponent<NavMeshObstacle>();
            o.shape = NavMeshObstacleShape.Capsule;
            CharacterController cc = player.GetComponent<CharacterController>();
            o.center = cc != null ? cc.center : Vector3.up * 0.9f;
            o.radius = cc != null ? cc.radius : 0.35f;
            o.height = cc != null ? cc.height : 1.8f;
            o.carving = true;
            o.carveOnlyStationary = true;
            o.carvingTimeToStationary = 0.5f;
            o.carvingMoveThreshold = 0.1f;
            EditorUtility.SetDirty(player.gameObject);
            added++;
        }
        return added;
    }

    // ───────────────────────── Report ─────────────────────────

    /// <summary>For each hamlet with a block in <paramref name="cells"/>: fire -> doors, water, decks; door points on the mesh.</summary>
    static void Report(IEnumerable<long> cells, int agentType, StringBuilder log)
    {
        var cellSet = new HashSet<long>(cells);
        var filter = new NavMeshQueryFilter { agentTypeID = agentType, areaMask = NavMesh.AllAreas };
        var path = new NavMeshPath();
        foreach (NPCHamlet hamlet in Object.FindObjectsByType<NPCHamlet>(FindObjectsSortMode.None))
        {
            Vector3 origin = hamlet.GatheringPoint;
            if (!cellSet.Contains(Key(NavPilotZone.BlockIndex(origin.x), NavPilotZone.BlockIndex(origin.z)))) continue;
            log.AppendLine($"Hameau {hamlet.name} ({hamlet.ZoneId}) :");
            if (!NavMesh.SamplePosition(origin, out NavMeshHit o, 2f, filter)) { log.AppendLine("  le point de rassemblement n'est pas sur le NavMesh : à vérifier."); continue; }
            var targets = new List<KeyValuePair<string, Vector3>>();
            foreach (NPCHome home in hamlet.Homes) if (home != null) targets.Add(new KeyValuePair<string, Vector3>("porte " + home.name, home.Door));
            foreach (WaterSource w in Object.FindObjectsByType<WaterSource>(FindObjectsSortMode.None))
                if (WorldRouteGraph.FlatDistance(w.DrinkPoint, origin) < 150f) targets.Add(new KeyValuePair<string, Vector3>("eau " + w.name, w.DrinkPoint));
            foreach (BoxCollider deck in Object.FindObjectsByType<BoxCollider>(FindObjectsSortMode.None))
                if (deck.name == "DeckCollider" && WorldRouteGraph.FlatDistance(deck.bounds.center, origin) < 150f)
                    targets.Add(new KeyValuePair<string, Vector3>("pont " + deck.transform.parent.name, deck.bounds.center + Vector3.up * deck.bounds.extents.y));

            int ok = 0;
            var bad = new List<string>();
            foreach (KeyValuePair<string, Vector3> t in targets)
            {
                string state;
                if (!NavMesh.SamplePosition(t.Value, out NavMeshHit h, 2f, filter)) state = "hors NavMesh";
                else
                {
                    NavMesh.CalculatePath(o.position, h.position, filter, path);
                    state = path.status == NavMeshPathStatus.PathComplete ? "ok" : path.status == NavMeshPathStatus.PathPartial ? "INCOMPLET" : "aucun";
                }
                if (state == "ok") ok++; else bad.Add($"{t.Key} : {state}");
            }
            log.AppendLine($"  chemins depuis le feu : {ok}/{targets.Count} complets" + (bad.Count > 0 ? " ; " + string.Join(" ; ", bad) : "") + ".");

            foreach (NPCHome home in hamlet.Homes)
            {
                if (home == null) continue;
                if (!NavMesh.SamplePosition(home.Door, out NavMeshHit h, 2f, filter)) { log.AppendLine($"  porte {home.name} : HORS NAVMESH"); continue; }
                float d = WorldRouteGraph.FlatDistance(h.position, home.Door);
                if (d > DoorOnMeshTolerance) log.AppendLine($"  porte {home.name} : à {d:F1} m du maillage (obstacle devant la porte ?)");
            }
        }
    }

    // ───────────────────────── Status ─────────────────────────

    public static string Status()
    {
        int blocks = 0, fine = 0;
        foreach (NavPilotZone z in NavPilotZone.All)
            if (z.IsBlock) { blocks++; if (z.VoxelSize <= FineVoxel + 0.001f) fine++; }
        long bytes = 0;
        int files = 0;
        if (Directory.Exists(DataFolder))
            foreach (string f in Directory.GetFiles(DataFolder, "*.asset")) { bytes += new FileInfo(f).Length; files++; }
        var set = AssetDatabase.LoadAssetAtPath<NavMeshLinkSet>(LinkSetPath);
        int seamLinks = 0, rampLinks = 0;
        if (set != null) foreach (NavMeshLinkSet.Link l in set.links) { if (l.key.StartsWith("ramp:")) rampLinks++; else seamLinks++; }
        return $"NavMesh du monde : {blocks} bloc(s) chargé(s) ({fine} fins, {blocks - fine} grossiers), {files} fichier(s), {bytes / (1024f * 1024f):F1} Mo ; " +
               $"liens : {seamLinks} de couture, {rampLinks} de rampe ; {NavMeshDirtyZones.Count} bloc(s) à recuire ; " +
               $"recuisson automatique {(NavMeshDirtyZones.AutoRebake ? "active" : "coupée")}.";
    }

    // ───────────────────────── Automatic rebake (asynchronous) ─────────────────────────

    const int AutoMaxBlocks = 6;
    static readonly Queue<long> autoQueue = new Queue<long>();
    static AsyncOperation autoOp;
    static NavMeshData autoData;
    static long autoKey;
    static float autoVoxel;
    static Bounds autoCell;
    static Context autoCtx;
    static readonly List<long> autoDone = new List<long>();

    /// <summary>The most blocks the automatic rebake takes on (more: a warning, and the menu).</summary>
    public static int AutoLimit => AutoMaxBlocks;

    /// <summary>
    /// Rebuilds the blocks <paramref name="keys"/> (already baked) one after the other in the background, in place:
    /// no scene change, the editor stays usable. Stopped by Play, a compilation or a bake menu (the rest stays dirty).
    /// </summary>
    public static bool StartAuto(IEnumerable<long> keys)
    {
        if (Busy || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) return false;
        Scene scene = SceneManager.GetActiveScene();
        if (scene.name != "Game") return false;
        GameObject root = FindRoot(scene, RootName);
        int agentType = NPCNavPilot.FindAgentType(NPCNavPilot.AgentTypeName);
        if (root == null || agentType == NPCNavPilot.NoAgentType) return false;
        foreach (long k in keys)
        {
            Unkey(k, out int x, out int z);
            NavPilotZone zone = NavPilotZone.FindBlock(x, z);
            if (zone != null && zone.Data != null) autoQueue.Enqueue(k);
        }
        if (autoQueue.Count == 0) return false;
        autoCtx = new Context(scene, root, agentType, new NavMeshBakeSources.Stats());
        autoDone.Clear();
        EditorApplication.update -= AutoTick;
        EditorApplication.update += AutoTick;
        Debug.Log($"[NAV] Recuisson automatique de {autoQueue.Count} bloc(s) en tâche de fond.");
        return true;
    }

    static void StopAuto(string why)
    {
        if (autoQueue.Count == 0 && autoOp == null) return;
        Debug.Log($"[NAV] Recuisson automatique interrompue ({why}) : {autoQueue.Count + (autoOp != null ? 1 : 0)} bloc(s) restent à recuire.");
        autoQueue.Clear();
        autoOp = null;
        if (autoData != null) Object.DestroyImmediate(autoData);
        autoData = null;
        autoCtx = null;
        EditorApplication.update -= AutoTick;
    }

    static void AutoTick()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) { StopAuto("Play ou compilation"); return; }
        if (autoOp != null)
        {
            if (!autoOp.isDone) return;
            autoOp = null;
            Unkey(autoKey, out int x, out int z);
            NavPilotZone zone = NavPilotZone.FindBlock(x, z);
            if (zone != null && autoData != null)
            {
                Store(autoCtx.root, x, z, autoCell, autoCtx.agentType, autoVoxel, autoData);
                NavMeshDirtyZones.Remove(autoKey);
                autoDone.Add(autoKey);
            }
            else if (autoData != null) Object.DestroyImmediate(autoData);
            autoData = null;
        }
        if (autoQueue.Count == 0)
        {
            EditorApplication.update -= AutoTick;
            if (autoDone.Count > 0 && autoCtx != null)
            {
                var log = new StringBuilder();
                NavMeshLinkLoader loader = autoCtx.root != null ? autoCtx.root.GetComponent<NavMeshLinkLoader>() : null;
                Seams(autoDone, loader, autoCtx.agentType, log);
                RampLinks(autoDone, loader, autoCtx.agentType, log);
                Debug.Log($"[NAV] Recuisson automatique terminée : {autoDone.Count} bloc(s).\n{log}");
                if (SceneView.lastActiveSceneView != null)
                    SceneView.lastActiveSceneView.ShowNotification(new GUIContent($"NavMesh recuit ({autoDone.Count} bloc(s))"), 2.5);
            }
            autoCtx = null;
            return;
        }

        autoKey = autoQueue.Dequeue();
        Unkey(autoKey, out int bx, out int bz);
        NavPilotZone block = NavPilotZone.FindBlock(bx, bz);
        if (block == null || block.Data == null) return;
        if (!CellBounds(bx, bz, autoCtx.water, out autoCell)) return;   // turned to water: left dirty for the menu
        autoVoxel = block.VoxelSize > 0f ? block.VoxelSize : CoarseVoxel;
        var sources = new List<NavMeshBuildSource>();
        CollectBlock(autoCtx, autoCell, sources);
        NavMeshBuildSettings settings = NavMeshBakeSources.BuildSettings(autoCtx.agentType, autoVoxel, TileSize(autoVoxel));
        autoData = new NavMeshData(autoCtx.agentType) { position = Vector3.zero, rotation = Quaternion.identity };
        autoOp = UnityEngine.AI.NavMeshBuilder.UpdateNavMeshDataAsync(autoData, settings, sources, BuildVolume(autoCell));
    }
}
