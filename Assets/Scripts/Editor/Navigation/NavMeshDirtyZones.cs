using System.Collections.Generic;
using System.IO;
using System.Text;
using Claudius.EditorTools.Paths;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// The world blocks of NavMesh to rebake (ADR 0006), kept in Library/ClaudiusDev/NavMeshDirty.txt (per machine, out
/// of git: the bake data is what is shared). Fed by
///   - the world editing tools, one line each (<see cref="MarkObject"/>, <see cref="MarkBounds"/>,
///     <see cref="MarkCircle"/>, <see cref="MarkHamlets"/>, <see cref="MarkAll"/>): prop editor, hamlet placers,
///     path dressing, vegetation, world population;
///   - hand edits in Game.unity (moving, adding, removing an object with a solid collider): ObjectChangeEvents.
/// Only blocks already baked are marked by the tools (an unbaked block is the job of the bake menus); the bake
/// menus put their blocks in the queue themselves (<see cref="Enqueue"/>) and empty it as they go.
/// Some seconds after the last mark (editor, not in Play), the blocks are rebaked in the background when they are
/// few (<see cref="WorldNavMeshBaker.StartAuto"/>, at most <see cref="WorldNavMeshBaker.AutoLimit"/>), else a warning
/// names the menu « NavMesh - recuire les zones modifiées ». <see cref="AutoRebake"/> off: always the warning.
/// </summary>
[InitializeOnLoad]
public static class NavMeshDirtyZones
{
    const string FilePath = "Library/ClaudiusDev/NavMeshDirty.txt";
    const string AutoPref = "Claudius.NavMesh.AutoRebake";
    const double SettleSeconds = 4.0;
    const float MaxWatchedSize = 300f;   // larger objects (terrain, water planes) are left to the menus

    static Dictionary<long, string> dirty;
    static double lastMark;
    static bool pending;
    static readonly Dictionary<int, Bounds> lastBounds = new Dictionary<int, Bounds>();

    static NavMeshDirtyZones()
    {
        ObjectChangeEvents.changesPublished += OnChanges;
        EditorApplication.update += Tick;
        Selection.selectionChanged += RememberSelection;
    }

    /// <summary>Rebake the marked blocks by itself (else only a warning). Editor preference, on by default.</summary>
    public static bool AutoRebake
    {
        get => EditorPrefs.GetBool(AutoPref, true);
        set => EditorPrefs.SetBool(AutoPref, value);
    }

    public static int Count => Dirty.Count;
    public static IEnumerable<long> Keys() => new List<long>(Dirty.Keys);

    static Dictionary<long, string> Dirty
    {
        get
        {
            if (dirty == null) Load();
            return dirty;
        }
    }

    // ───────────────────────── Marks (tools) ─────────────────────────

    /// <summary>The baked blocks under the solid colliders (else renderers) of <paramref name="go"/>. Returns how many were marked.</summary>
    public static int MarkObject(GameObject go, string reason)
    {
        if (go == null) return 0;
        int n = 0;
        bool any = false;
        foreach (Collider c in go.GetComponentsInChildren<Collider>(true))
            if (c != null && !c.isTrigger && !(c is TerrainCollider)) { n += MarkBounds(c.bounds, reason); any = true; }
        if (!any)
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
                if (r != null) n += MarkBounds(r.bounds, reason);
        return n;
    }

    /// <summary>The baked blocks that <paramref name="b"/> (plus 2 m) touches.</summary>
    public static int MarkBounds(Bounds b, string reason)
    {
        b.Expand(4f);
        int n = 0;
        int x0 = NavPilotZone.BlockIndex(b.min.x), x1 = NavPilotZone.BlockIndex(b.max.x);
        int z0 = NavPilotZone.BlockIndex(b.min.z), z1 = NavPilotZone.BlockIndex(b.max.z);
        for (int x = x0; x <= x1; x++)
        for (int z = z0; z <= z1; z++)
            if (NavPilotZone.FindBlock(x, z) != null && Add(WorldNavMeshBaker.Key(x, z), reason)) n++;
        if (n > 0) Changed();
        return n;
    }

    public static int MarkCircle(Vector3 center, float radius, string reason)
        => MarkBounds(new Bounds(center, new Vector3(radius * 2f, 1f, radius * 2f)), reason);

    public static int MarkPoint(Vector3 p, string reason) => MarkCircle(p, 2f, reason);

    /// <summary>Every baked block of the hamlets (for the placers that dress all hamlets at once).</summary>
    public static int MarkHamlets(string reason)
    {
        int n = 0;
        foreach (long k in WorldNavMeshBaker.HamletCells())
        {
            WorldNavMeshBaker.Unkey(k, out int x, out int z);
            if (NavPilotZone.FindBlock(x, z) != null && Add(k, reason)) n++;
        }
        if (n > 0) Changed();
        return n;
    }

    /// <summary>Every baked block (terrain, vegetation or path network redone).</summary>
    public static int MarkAll(string reason)
    {
        int n = 0;
        foreach (NavPilotZone z in NavPilotZone.All)
            if (z.IsBlock && Add(WorldNavMeshBaker.Key(z.BlockX, z.BlockZ), reason)) n++;
        if (n > 0) Changed();
        return n;
    }

    // ───────────────────────── Queue (bake menus) ─────────────────────────

    /// <summary>Puts a block in the queue, baked or not (bake menus).</summary>
    public static void Enqueue(long key, string reason)
    {
        if (Add(key, reason)) Save();
    }

    public static void Remove(long key)
    {
        if (Dirty.Remove(key)) Save();
    }

    static bool Add(long key, string reason)
    {
        if (Dirty.TryGetValue(key, out string old))
        {
            if (!old.Contains(reason) && old.Length < 120) Dirty[key] = old + ", " + reason;
            return false;
        }
        Dirty[key] = reason;
        return true;
    }

    static void Changed()
    {
        Save();
        lastMark = EditorApplication.timeSinceStartup;
        pending = true;
    }

    static void Load()
    {
        dirty = new Dictionary<long, string>();
        if (!File.Exists(FilePath)) return;
        foreach (string line in File.ReadAllLines(FilePath))
        {
            string[] parts = line.Split(new[] { ' ' }, 3);
            if (parts.Length < 2 || !int.TryParse(parts[0], out int x) || !int.TryParse(parts[1], out int z)) continue;
            dirty[WorldNavMeshBaker.Key(x, z)] = parts.Length > 2 ? parts[2] : "";
        }
    }

    static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            var sb = new StringBuilder();
            foreach (KeyValuePair<long, string> e in Dirty)
            {
                WorldNavMeshBaker.Unkey(e.Key, out int x, out int z);
                sb.Append(x).Append(' ').Append(z).Append(' ').Append(e.Value).Append('\n');
            }
            File.WriteAllText(FilePath, sb.ToString());
        }
        catch (IOException e) { Debug.LogWarning("[NAV] Registre des zones à recuire non écrit : " + e.Message); }
    }

    // ───────────────────────── Deferred rebake or warning ─────────────────────────

    static void Tick()
    {
        if (!pending || EditorApplication.timeSinceStartup - lastMark < SettleSeconds) return;
        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
        if (WorldNavMeshBaker.Busy || PropEditWindow.SessionOpen) return;
        pending = false;
        if (Count == 0) return;
        if (AutoRebake && Count <= WorldNavMeshBaker.AutoLimit && WorldNavMeshBaker.StartAuto(Keys())) return;
        Warn();
    }

    static void Warn()
    {
        var reasons = new HashSet<string>(Dirty.Values);
        string text = $"NavMesh : {Count} bloc(s) à recuire";
        Debug.LogWarning($"[NAV] {text} ({string.Join(" ; ", reasons)}) : Tools/Claudius/World/Monde/NavMesh - recuire les zones modifiées." +
                         (AutoRebake ? $" (Plus de {WorldNavMeshBaker.AutoLimit} blocs : pas de recuisson automatique.)" : " (Recuisson automatique coupée.)"));
        if (SceneView.lastActiveSceneView != null)
            SceneView.lastActiveSceneView.ShowNotification(new GUIContent(text + " (menu Monde)"), 4.0);
    }

    // ───────────────────────── Hand edits in Game.unity ─────────────────────────

    static void OnChanges(ref ObjectChangeEventStream stream)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || WorldNavMeshBaker.Busy || NavPilotZone.BlockCount == 0) return;
        for (int i = 0; i < stream.length; i++)
        {
            switch (stream.GetEventType(i))
            {
                case ObjectChangeKind.ChangeGameObjectOrComponentProperties:
                    stream.GetChangeGameObjectOrComponentPropertiesEvent(i, out ChangeGameObjectOrComponentPropertiesEventArgs p);
                    Watch(p.instanceId, p.scene);
                    break;
                case ObjectChangeKind.CreateGameObjectHierarchy:
                    stream.GetCreateGameObjectHierarchyEvent(i, out CreateGameObjectHierarchyEventArgs c);
                    Watch(c.instanceId, c.scene);
                    break;
                case ObjectChangeKind.ChangeGameObjectStructureHierarchy:
                    stream.GetChangeGameObjectStructureHierarchyEvent(i, out ChangeGameObjectStructureHierarchyEventArgs h);
                    Watch(h.instanceId, h.scene);
                    break;
                case ObjectChangeKind.DestroyGameObjectHierarchy:
                    stream.GetDestroyGameObjectHierarchyEvent(i, out DestroyGameObjectHierarchyEventArgs d);
                    if (d.scene.name == "Game" && lastBounds.TryGetValue(d.instanceId, out Bounds gone))
                    {
                        MarkBounds(gone, "objet supprimé");
                        lastBounds.Remove(d.instanceId);
                    }
                    break;
            }
        }
    }

    /// <summary>The selected objects' footprint, so that deleting one by hand marks where it stood.</summary>
    static void RememberSelection()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || NavPilotZone.BlockCount == 0) return;
        foreach (GameObject go in Selection.gameObjects)
            if (go != null && go.scene.IsValid() && go.scene.name == "Game" && SolidBounds(go, out Bounds b)) lastBounds[go.GetInstanceID()] = b;
    }

    static bool SolidBounds(GameObject go, out Bounds b)
    {
        int mask = NavMeshBakeSources.CollectedLayers;
        bool any = false;
        b = default;
        foreach (Collider c in go.GetComponentsInChildren<Collider>(true))
        {
            if (c == null || c.isTrigger || c is TerrainCollider || (mask & (1 << c.gameObject.layer)) == 0) continue;
            if (!any) { b = c.bounds; any = true; } else b.Encapsulate(c.bounds);
        }
        return any && b.size.x <= MaxWatchedSize && b.size.z <= MaxWatchedSize;
    }

    /// <summary>An object of Game.unity changed: the blocks under its solid colliders, now and before, are marked.</summary>
    static void Watch(int instanceId, Scene scene)
    {
        if (!scene.IsValid() || scene.name != "Game") return;
        Object o = EditorUtility.EntityIdToObject(instanceId);
        GameObject go = o as GameObject;
        if (go == null && o is Component comp) go = comp.gameObject;
        if (go == null) return;
        if (go.GetComponentInParent<NavPilotZone>() != null || go.GetComponentInParent<NavMeshLinkLoader>() != null) return;
        if (go.GetComponentInParent<NPC>() != null || go.GetComponentInParent<CreatureBrain>() != null || go.GetComponentInParent<PlayerControllerCC>() != null) return;

        if (!SolidBounds(go, out Bounds b)) return;
        int id = go.GetInstanceID();
        if (lastBounds.TryGetValue(id, out Bounds before)) MarkBounds(before, "objet déplacé");
        lastBounds[id] = b;
        MarkBounds(b, "objet modifié à la main");
    }
}
