using System.Collections.Generic;
using System.IO;
using System.Text;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

/// <summary>
/// What the NavMesh of the NPCs is built from (ADR 0006; taken over from the hamlet pilot of 2026-12-15), for any box
/// of the world:
///   - physics colliders on the layers Default (terrain, buildings, decks, ramps, palisades, furniture and chests),
///     Obstacles (rocks) and Interactable (anything interactive put there is an obstacle). Not Water, Suimono, UI.
///     Dropped: triggers, disabled colliders (seats and tableware of the interiors), moving bodies, NPCs, creatures,
///     companions, the player, quest objects, gather nodes. A roof (<see cref="NoStandSurface"/>) is never walkable;
///   - doors: none opens. A house is entered at its door point, outside (NPCHome.Door), so a closed door panel is an
///     obstacle like a wall and the open doorways (barn, forge) stay walkable;
///   - terrain trees are not GameObjects: one box per tree whose prototype carries a collider (its trunk, plus the
///     buttress boxes of its <see cref="TreeCollisionShape"/>), from a <see cref="TreeIndex"/> built once per run
///     (cells of <see cref="NavPilotZone.BlockSize"/> m: a block reads only its own trees, not the ~480 000 of the
///     world). A prototype without a collider is low vegetation one walks through (ferns, bushes);
///   - path props are not GameObjects either: the « solid » ones (rocks, logs) get the boxes of their colliders
///     (<see cref="PathPropBoxes"/>, prefab boxes cached for the run);
///   - water: everything under the water plane (deeper than 0.1 m, as NPCMovement.IsDryPoint) is not walkable;
///     decks and ramps stand above it and stay walkable.
/// The agent type « PNJ » (radius 0.35, height 1.8, step 0.45, slope 40°) is created or brought up to date by
/// <see cref="EnsureNpcAgentType"/>.
/// </summary>
public static class NavMeshBakeSources
{
    public const float AgentRadius = 0.35f;     // NPC capsule 0.3 (NPCAppearanceConfig) + a little
    public const float AgentHeight = 1.8f;
    public const float AgentClimb = 0.45f;
    public const float AgentSlope = 40f;
    public const float AgentVoxel = 0.1f;
    public const float MinRegionArea = 2f;
    public const int NotWalkableArea = 1;

    static readonly string[] CollectedLayerNames = { "Default", "Obstacles", "Interactable" };
    public static int CollectedLayers => LayerMask.GetMask(CollectedLayerNames);

    const string ProjectSettingsType = "NavMeshProjectSettings";
    const float WaterDryMargin = 0.1f;   // NPCMovement.IsDryPoint
    const float TrunkBoxSide = 1.8f;     // box side / trunk radius: about the capsule's footprint
    const float MinTrunkHeight = 2.5f;
    const float LargeColliderArea = 150f;
    public const string BackupFolder = "Library/ClaudiusDev/SceneBackups";

    /// <summary>What a run of collection dropped or flagged (for the log).</summary>
    public class Stats
    {
        public int dropped, roofs, interactable;
        public readonly HashSet<string> large = new HashSet<string>();
    }

    // ───────────────────────── Scene safety ─────────────────────────

    /// <summary>Unsaved changes in the scene: saved first (and a copy of the file kept), so a bake never mixes them up.</summary>
    public static bool SaveFirst(Scene scene, string tag)
    {
        if (!scene.isDirty) return true;
        if (!EditorSceneManager.SaveScene(scene)) { Debug.LogError("[NAV] " + scene.name + ".unity n'a pas pu être sauvée : cuisson annulée."); return false; }
        Debug.Log("[NAV] " + scene.name + ".unity avait des modifications non sauvées : sauvée avant la cuisson.");
        try
        {
            Directory.CreateDirectory(BackupFolder);
            string copy = $"{BackupFolder}/{scene.name}_{System.DateTime.Now:yyyyMMdd_HHmmss}_{tag}.unity";
            File.Copy(scene.path, copy, true);
            Debug.Log("[NAV] Copie de la scène : " + copy);
        }
        catch (System.Exception e) { Debug.LogWarning("[NAV] Copie de sauvegarde impossible : " + e.Message); }
        return true;
    }

    // ───────────────────────── Geometry helpers ─────────────────────────

    public static Terrain TerrainAt(float x, float z)
    {
        foreach (Terrain t in Terrain.activeTerrains)
        {
            if (t == null || t.terrainData == null) continue;
            Vector3 o = t.transform.position, s = t.terrainData.size;
            if (x >= o.x && x <= o.x + s.x && z >= o.z && z <= o.z + s.z) return t;
        }
        return null;
    }

    /// <summary>Water plane height (NaN when there is none).</summary>
    public static float WaterHeight()
    {
        float level = WaterLevel.IsAvailable ? WaterLevel.Height : WorldReliefMenu.FindWaterLevel();
        return float.IsInfinity(level) ? float.NaN : level;
    }

    public static NavMeshBuildSource Box(Vector3 center, Quaternion rotation, Vector3 size, int area)
    {
        return new NavMeshBuildSource
        {
            shape = NavMeshBuildSourceShape.Box,
            transform = Matrix4x4.TRS(center, rotation, Vector3.one),
            size = size,
            area = area,
        };
    }

    /// <summary>Build settings of the « PNJ » agent at <paramref name="voxel"/> m, tiles of <paramref name="tileSize"/> voxels.</summary>
    public static NavMeshBuildSettings BuildSettings(int agentType, float voxel, int tileSize)
    {
        NavMeshBuildSettings s = NavMesh.GetSettingsByID(agentType);
        s.agentTypeID = agentType;
        s.agentRadius = AgentRadius;
        s.agentHeight = AgentHeight;
        s.agentClimb = AgentClimb;
        s.agentSlope = AgentSlope;
        s.ledgeDropHeight = 0f;
        s.maxJumpAcrossDistance = 0f;
        s.overrideVoxelSize = true;
        s.voxelSize = voxel;
        s.overrideTileSize = true;
        s.tileSize = tileSize;
        s.minRegionArea = MinRegionArea;
        return s;
    }

    // ───────────────────────── Scene colliders ─────────────────────────

    public static int CollectScene(Scene scene, Bounds bounds, List<NavMeshBuildSource> sources, Stats stats)
    {
        var found = new List<NavMeshBuildSource>();
        UnityEditor.AI.NavMeshEditorHelpers.CollectSourcesInStage(bounds, CollectedLayers, NavMeshCollectGeometry.PhysicsColliders,
            0, false, new List<NavMeshBuildMarkup>(), false, scene, found);
        int interactableLayer = LayerMask.NameToLayer("Interactable");
        int added = 0;
        foreach (NavMeshBuildSource s in found)
        {
            NavMeshBuildSource src = s;
            Collider c = src.component as Collider;
            if (c != null)
            {
                if (Skip(c)) { stats.dropped++; continue; }
                if (c.GetComponentInParent<NoStandSurface>() != null) { src.area = NotWalkableArea; stats.roofs++; }
                if (c.gameObject.layer == interactableLayer) stats.interactable++;
                if (!(c is TerrainCollider))
                {
                    Vector3 sz = c.bounds.size;
                    if (sz.x * sz.z > LargeColliderArea && stats.large.Count < 40) stats.large.Add($"{c.name} ({sz.x:F0}×{sz.z:F0} m)");
                }
            }
            sources.Add(src);
            added++;
        }
        return added;
    }

    public static bool Skip(Collider c)
    {
        if (c.isTrigger) return true;
        if (c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic) return true;
        if (c is CharacterController) return true;
        if (c.name.StartsWith(WaterLevel.WaterBlockName)) return true;
        if (c.GetComponentInParent<NPCMovement>() != null || c.GetComponentInParent<NPC>() != null) return true;
        if (c.GetComponentInParent<CreatureBrain>() != null) return true;
        if (c.GetComponentInParent<PlayerControllerCC>() != null) return true;
        if (c.GetComponentInParent<NavMeshAgent>() != null) return true;
        if (c.GetComponentInParent<TreeColliderProxy>() != null) return true;
        if (c.GetComponentInParent<CompanionController>() != null) return true;
        if (c.GetComponentInParent<QuestObject>() != null) return true;
        if (c.GetComponentInParent<GatherNodeTarget>() != null) return true;
        return false;
    }

    // ───────────────────────── Water ─────────────────────────

    /// <summary>Under the water plane (deeper than the dry margin): not walkable. Decks and ramps stand above it.</summary>
    public static bool AddWater(Bounds bounds, List<NavMeshBuildSource> sources, out float top)
    {
        top = 0f;
        float level = WaterHeight();
        if (float.IsNaN(level)) return false;
        top = level - WaterDryMargin;
        float bottom = bounds.min.y - 1f;
        if (top <= bottom) return false;
        var center = new Vector3(bounds.center.x, (top + bottom) * 0.5f, bounds.center.z);
        var size = new Vector3(bounds.size.x + 2f, top - bottom, bounds.size.z + 2f);
        NavMeshBuildSource src = Box(center, Quaternion.identity, size, NotWalkableArea);
        src.shape = NavMeshBuildSourceShape.ModifierBox;
        sources.Add(src);
        return true;
    }

    // ───────────────────────── Terrain trees ─────────────────────────

    /// <summary>
    /// The terrain trees with a collider, bucketed by world block once per run: a block reads only its cell and its
    /// neighbours' (for the trunks across its side), never the whole list of every terrain again.
    /// </summary>
    public sealed class TreeIndex
    {
        struct Tree
        {
            public Vector3 position;
            public float yaw;
            public float width, height;
            public int proto;   // index in protos
        }

        struct Proto
        {
            public GameObject prefab;
            public Collider trunk;
            public TreeCollisionShape shape;
        }

        readonly List<Proto> protos = new List<Proto>();
        readonly Dictionary<long, List<Tree>> cells = new Dictionary<long, List<Tree>>();
        public int Count { get; private set; }

        public static TreeIndex Build()
        {
            var index = new TreeIndex();
            var shapes = new Dictionary<GameObject, TreeCollisionShape>();
            foreach (string guid in AssetDatabase.FindAssets("t:TreeCollisionShape"))
            {
                var s = AssetDatabase.LoadAssetAtPath<TreeCollisionShape>(AssetDatabase.GUIDToAssetPath(guid));
                if (s != null && s.prefab != null) shapes[s.prefab] = s;
            }
            foreach (Terrain terrain in Terrain.activeTerrains)
            {
                TerrainData data = terrain != null ? terrain.terrainData : null;
                if (data == null) continue;
                Vector3 origin = terrain.transform.position, size = data.size;
                TreePrototype[] tp = data.treePrototypes;
                var map = new int[tp.Length];
                for (int p = 0; p < tp.Length; p++)
                {
                    map[p] = -1;
                    GameObject prefab = tp[p].prefab;
                    if (prefab == null) continue;
                    Collider trunk = null;
                    foreach (Collider c in prefab.GetComponents<Collider>())
                        if (!c.isTrigger) { trunk = c; break; }
                    if (trunk == null) continue;   // low vegetation: walked through
                    shapes.TryGetValue(prefab, out TreeCollisionShape shape);
                    map[p] = index.protos.Count;
                    index.protos.Add(new Proto { prefab = prefab, trunk = trunk, shape = shape });
                }
                foreach (TreeInstance inst in data.treeInstances)
                {
                    int p = inst.prototypeIndex;
                    if (p < 0 || p >= map.Length || map[p] < 0) continue;
                    Vector3 pos = origin + Vector3.Scale(inst.position, size);
                    long key = NavPilotZone.BlockKey(NavPilotZone.BlockIndex(pos.x), NavPilotZone.BlockIndex(pos.z));
                    if (!index.cells.TryGetValue(key, out List<Tree> list)) index.cells[key] = list = new List<Tree>();
                    list.Add(new Tree { position = pos, yaw = inst.rotation * Mathf.Rad2Deg, width = inst.widthScale, height = inst.heightScale, proto = map[p] });
                    index.Count++;
                }
            }
            return index;
        }

        /// <summary>One box per tree trunk (and buttress) whose foot lies in <paramref name="bounds"/> (horizontal).</summary>
        public int AddTo(Bounds bounds, List<NavMeshBuildSource> sources)
        {
            int count = 0;
            int x0 = NavPilotZone.BlockIndex(bounds.min.x), x1 = NavPilotZone.BlockIndex(bounds.max.x);
            int z0 = NavPilotZone.BlockIndex(bounds.min.z), z1 = NavPilotZone.BlockIndex(bounds.max.z);
            for (int x = x0; x <= x1; x++)
            for (int z = z0; z <= z1; z++)
            {
                if (!cells.TryGetValue(NavPilotZone.BlockKey(x, z), out List<Tree> list)) continue;
                foreach (Tree t in list)
                {
                    Vector3 pos = t.position;
                    if (pos.x < bounds.min.x || pos.x > bounds.max.x || pos.z < bounds.min.z || pos.z > bounds.max.z) continue;
                    Proto p = protos[t.proto];
                    Vector3 scale = Vector3.Scale(p.prefab.transform.localScale,
                                                  new Vector3(Mathf.Abs(t.width), Mathf.Abs(t.height), Mathf.Abs(t.width)));
                    sources.Add(TrunkBox(p.trunk, pos, t.yaw, scale));
                    count++;
                    if (p.shape != null && p.shape.buttresses != null)
                        foreach (TreeCollisionShape.Buttress b in p.shape.buttresses)
                        {
                            TreeCollisionShape.BoxFor(b, pos, t.yaw, t.width, t.height, out Vector3 center, out Quaternion rot, out Vector3 boxSize);
                            sources.Add(Box(center, rot, boxSize, 0));
                        }
                }
            }
            return count;
        }

        static NavMeshBuildSource TrunkBox(Collider c, Vector3 root, float yaw, Vector3 scale)
        {
            Quaternion rot = Quaternion.Euler(0f, yaw, 0f);
            float radius, height;
            Vector3 center;
            if (c is CapsuleCollider cap)
            {
                radius = cap.radius * Mathf.Max(scale.x, scale.z);
                height = cap.height * scale.y;
                center = cap.center;
            }
            else if (c is SphereCollider sph)
            {
                radius = sph.radius * Mathf.Max(scale.x, scale.z);
                height = sph.radius * 2f * scale.y;
                center = sph.center;
            }
            else if (c is BoxCollider box)
            {
                radius = 0.5f * Mathf.Max(box.size.x * scale.x, box.size.z * scale.z);
                height = box.size.y * scale.y;
                center = box.center;
            }
            else
            {
                radius = 0.4f * Mathf.Max(scale.x, scale.z);
                height = 4f * scale.y;
                center = Vector3.up * height * 0.5f;
            }
            height = Mathf.Max(height, MinTrunkHeight);
            Vector3 offset = rot * new Vector3(center.x * scale.x, 0f, center.z * scale.z);
            // From a little under the ground up: only the footprint matters.
            Vector3 at = root + offset + Vector3.up * (height * 0.5f - 0.5f);
            return Box(at, rot, new Vector3(radius * TrunkBoxSide, height, radius * TrunkBoxSide), 0);
        }
    }

    // ───────────────────────── Path props ─────────────────────────

    /// <summary>The solid path props (rendered without GameObjects): one box per collider of their prefab, cached per run.</summary>
    public sealed class PathPropBoxes
    {
        readonly List<PathPropRenderer> renderers = new List<PathPropRenderer>();
        readonly Dictionary<(PathPropSet, int), List<Bounds>> boxes = new Dictionary<(PathPropSet, int), List<Bounds>>();

        public PathPropBoxes()
        {
            foreach (PathPropRenderer r in Object.FindObjectsByType<PathPropRenderer>(FindObjectsSortMode.None))
                if (r != null && r.set != null) renderers.Add(r);
        }

        public int AddTo(Bounds bounds, List<NavMeshBuildSource> sources)
        {
            int count = 0;
            foreach (PathPropRenderer renderer in renderers)
            {
                PathPropSet set = renderer.set;
                if (set == null) continue;
                foreach (PathPropSet.Chunk chunk in set.chunks)
                {
                    if (!chunk.bounds.Intersects(bounds)) continue;
                    for (int i = chunk.start; i < chunk.start + chunk.count; i++)
                    {
                        PathPropSet.Instance inst = set.Get(i);
                        if (!inst.Solid || renderer.IsInstanceHidden(i) || !bounds.Contains(inst.position)) continue;
                        if (!boxes.TryGetValue((set, inst.prefab), out List<Bounds> local))
                            boxes[(set, inst.prefab)] = local = PrefabBoxes(set, inst.prefab);
                        foreach (Bounds lb in local)
                        {
                            Vector3 center = inst.position + inst.rotation * Vector3.Scale(lb.center, inst.scale);
                            Vector3 size = Vector3.Scale(lb.size, inst.scale);
                            size = new Vector3(Mathf.Abs(size.x), Mathf.Abs(size.y), Mathf.Abs(size.z));
                            sources.Add(Box(center, inst.rotation, size, 0));
                            count++;
                        }
                    }
                }
            }
            return count;
        }

        /// <summary>Collider boxes of a path prop prefab in its own space (or the box fitted at dress time).</summary>
        static List<Bounds> PrefabBoxes(PathPropSet set, int prefab)
        {
            var list = new List<Bounds>();
            GameObject source = prefab < set.prefabs.Count ? set.prefabs[prefab] : null;
            if (source == null) return list;
            GameObject probe = Object.Instantiate(source);
            probe.hideFlags = HideFlags.HideAndDontSave;
            try
            {
                probe.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                probe.transform.localScale = Vector3.one;
                Physics.SyncTransforms();
                foreach (Collider c in probe.GetComponentsInChildren<Collider>(true))
                    if (!c.isTrigger && c.enabled) list.Add(c.bounds);
            }
            finally { Object.DestroyImmediate(probe); }
            if (list.Count == 0 && set.TryGetColliderBox(prefab, out PathPropSet.ColliderBox box))
                list.Add(new Bounds(box.center, box.size));
            return list;
        }
    }

    // ───────────────────────── Agent type « PNJ » ─────────────────────────

    /// <summary>
    /// The NPC agent type, created if missing and set to the bake values (radius, height, step, slope, voxel), on the
    /// live NavMeshProjectSettings object (as the Navigation window): idempotent. Returns its id, or -1 on failure.
    /// </summary>
    public static int EnsureNpcAgentType(StringBuilder log)
    {
        string name = NPCNavPilot.AgentTypeName;
        int id = NPCNavPilot.FindAgentType(name);
        bool created = false;
        if (id == NPCNavPilot.NoAgentType)
        {
            id = NavMesh.CreateSettings().agentTypeID;
            created = true;
        }

        Object settingsObject = Unsupported.GetSerializedAssetInterfaceSingleton(ProjectSettingsType);
        if (settingsObject == null) { Debug.LogError("[NAV] Réglages de navigation introuvables (" + ProjectSettingsType + ") : cuisson annulée."); return NPCNavPilot.NoAgentType; }
        var so = new SerializedObject(settingsObject);
        SerializedProperty agents = so.FindProperty("m_Settings");
        SerializedProperty names = so.FindProperty("m_SettingNames");
        if (agents == null || names == null) { Debug.LogError("[NAV] Réglages de navigation illisibles (m_Settings / m_SettingNames) : cuisson annulée."); return NPCNavPilot.NoAgentType; }

        int index = -1;
        for (int i = 0; i < agents.arraySize; i++)
            if (agents.GetArrayElementAtIndex(i).FindPropertyRelative("agentTypeID").intValue == id) { index = i; break; }
        if (index < 0) { Debug.LogError($"[NAV] Type d'agent {id} absent des réglages après création : cuisson annulée."); return NPCNavPilot.NoAgentType; }

        while (names.arraySize < agents.arraySize)
        {
            names.InsertArrayElementAtIndex(names.arraySize);
            names.GetArrayElementAtIndex(names.arraySize - 1).stringValue = "";
        }
        names.GetArrayElementAtIndex(index).stringValue = name;
        SerializedProperty agent = agents.GetArrayElementAtIndex(index);
        SetFloat(agent, "agentRadius", AgentRadius);
        SetFloat(agent, "agentHeight", AgentHeight);
        SetFloat(agent, "agentClimb", AgentClimb);
        SetFloat(agent, "agentSlope", AgentSlope);
        SetFloat(agent, "ledgeDropHeight", 0f);
        SetFloat(agent, "maxJumpAcrossDistance", 0f);
        SetFloat(agent, "minRegionArea", MinRegionArea);
        SetFlag(agent, "manualCellSize", true);
        SetFloat(agent, "cellSize", AgentVoxel);
        bool changed = so.ApplyModifiedPropertiesWithoutUndo();
        if (changed || created) AssetDatabase.SaveAssets();

        NavMeshBuildSettings check = NavMesh.GetSettingsByID(id);
        bool ok = NavMesh.GetSettingsNameFromID(id) == name && Mathf.Approximately(check.agentRadius, AgentRadius)
               && Mathf.Approximately(check.agentHeight, AgentHeight) && Mathf.Approximately(check.agentClimb, AgentClimb);
        string what = created ? "créé" : changed ? "mis à jour" : "déjà à jour";
        log.AppendLine($"Type d'agent « {name} » (id {id}) {what} : rayon {check.agentRadius}, hauteur {check.agentHeight}, " +
                       $"marche {check.agentClimb}, pente {check.agentSlope}°{(ok ? "" : " — ÉCART avec les valeurs voulues, à vérifier dans AI > Navigation > Agents")}.");
        return id;
    }

    static void SetFloat(SerializedProperty parent, string field, float value)
    {
        SerializedProperty p = parent.FindPropertyRelative(field);
        if (p != null) p.floatValue = value;
    }

    static void SetFlag(SerializedProperty parent, string field, bool value)
    {
        SerializedProperty p = parent.FindPropertyRelative(field);
        if (p == null) return;
        if (p.propertyType == SerializedPropertyType.Boolean) p.boolValue = value;
        else p.intValue = value ? 1 : 0;
    }
}
