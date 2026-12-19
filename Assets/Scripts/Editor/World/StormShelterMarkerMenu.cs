using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Tools/Claudius/World/Hameaux/Abris d'orage - marquer (abris_marqueur, user decision of 2026-12-16): puts the
/// <see cref="StormShelter"/> markers where villagers take cover from a storm (NPCStormCover).
///   1. the open buildings' prefabs (<see cref="RoofPrefabs"/>: tin shelter, forge shelter, barn, granary, healer's and
///      herbalist's corners, watchtower): a Roof marker on the root, its places from the roof's footprint (one villager
///      per ~4 m², 1 to 12); every instance in the scenes gets it;
///   2. Game.unity open: a Doorway marker (1 place) on every NPC home of the scene (its threshold), and a Roof marker
///      on a scene object named like a roof prefab that is not an instance of it.
/// Re-runnable: an existing marker is left as it is (places tuned by hand stay). Game.unity is saved first if it has
/// unsaved changes, copied to Library/ClaudiusDev/SceneBackups, then saved with the markers.
/// The big trees need no marker (computed fallback). Not in Play.
/// </summary>
public static class StormShelterMarkerMenu
{
    static readonly string[] RoofPrefabs =
    {
        "SettlerShelter_Tin", "Forge_Shelter", "Grange_Barn", "Granary_Raised", "Healer_Corner", "Herbalist_Workshop", "Poste_Watchtower",
    };
    const float AreaPerPlace = 4f;
    const int MaxRoofPlaces = 12;
    const string BackupFolder = "Library/ClaudiusDev/SceneBackups";

    [MenuItem("Tools/Claudius/World/Hameaux/Abris d'orage - marquer (toits, auvents, seuils)", priority = 105)]
    public static void Mark()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogWarning("[Abris] Pas en Play."); return; }

        // 1. Prefabs.
        int marked = 0, already = 0, missing = 0;
        var report = new List<string>();
        foreach (string name in RoofPrefabs)
        {
            string path = FindPrefab(name);
            if (path == null) { missing++; report.Add(name + " : prefab introuvable"); continue; }
            GameObject contents = PrefabUtility.LoadPrefabContents(path);
            try
            {
                if (contents.GetComponent<StormShelter>() != null) { already++; continue; }
                int places = PlacesFor(contents);
                contents.AddComponent<StormShelter>().Setup(StormShelter.Kind.Roof, places);
                PrefabUtility.SaveAsPrefabAsset(contents, path);
                marked++;
                report.Add($"{name} : {places} place(s)");
            }
            finally { PrefabUtility.UnloadPrefabContents(contents); }
        }
        AssetDatabase.SaveAssets();
        Debug.Log($"[Abris] Prefabs : {marked} marqué(s), {already} déjà, {missing} introuvable(s). " + string.Join(" ; ", report));

        // 2. Scene.
        Scene scene = SceneManager.GetActiveScene();
        var homes = Object.FindObjectsByType<NPCHome>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        if (homes.Length == 0)
        {
            Debug.LogWarning("[Abris] Aucune maison de PNJ dans la scène ouverte : ouvrir Game.unity et relancer pour les seuils.");
            return;
        }
        if (!SaveAndBackup(scene)) return;
        int doors = 0, doorsAlready = 0;
        foreach (NPCHome h in homes)
        {
            if (h.GetComponent<StormShelter>() != null) { doorsAlready++; continue; }
            Undo.AddComponent<StormShelter>(h.gameObject).Setup(StormShelter.Kind.Doorway, 1);
            doors++;
        }
        int sceneRoofs = 0;
        var roofNames = new HashSet<string>(RoofPrefabs);
        foreach (Transform t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (t.gameObject.scene != scene || t.GetComponent<StormShelter>() != null) continue;
            string baseName = t.name.Split(' ', '(')[0];
            if (!roofNames.Contains(baseName) || PrefabUtility.IsPartOfPrefabInstance(t.gameObject)) continue;
            if (t.GetComponentInParent<StormShelter>() != null) continue;   // inside a marked building
            Undo.AddComponent<StormShelter>(t.gameObject).Setup(StormShelter.Kind.Roof, PlacesFor(t.gameObject));
            sceneRoofs++;
        }
        int instances = 0;
        foreach (StormShelter s in Object.FindObjectsByType<StormShelter>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (s.ShelterKind == StormShelter.Kind.Roof && s.gameObject.scene == scene) instances++;
        EditorSceneManager.MarkSceneDirty(scene);
        bool saved = EditorSceneManager.SaveScene(scene);
        Debug.Log($"[Abris] Scène {scene.name} : {doors} seuil(s) marqué(s) ({doorsAlready} déjà), {sceneRoofs} toit(s) de scène marqué(s), "
                  + $"{instances} toit(s) marqué(s) en tout dans la scène. " + (saved ? "Scène sauvée." : "Scène NON sauvée : la sauver à la main."));
    }

    /// <summary>Unsaved changes saved first, then a copy of the scene file kept before the markers.</summary>
    static bool SaveAndBackup(Scene scene)
    {
        if (scene.isDirty && !EditorSceneManager.SaveScene(scene)) { Debug.LogError("[Abris] La scène n'a pas pu être sauvée : rien de fait."); return false; }
        try
        {
            Directory.CreateDirectory(BackupFolder);
            string copy = $"{BackupFolder}/{scene.name}_{System.DateTime.Now:yyyyMMdd_HHmmss}_avant_abris.unity";
            File.Copy(scene.path, copy, true);
            Debug.Log("[Abris] Copie de la scène : " + copy);
        }
        catch (System.Exception e) { Debug.LogWarning("[Abris] Copie de sauvegarde impossible : " + e.Message); }
        return true;
    }

    static string FindPrefab(string name)
    {
        foreach (string guid in AssetDatabase.FindAssets(name + " t:Prefab", new[] { "Assets/Prefabs" }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (Path.GetFileNameWithoutExtension(path) == name) return path;
        }
        return null;
    }

    /// <summary>One villager per ~4 m² of the roof's footprint (renderers), 1 to 12.</summary>
    static int PlacesFor(GameObject go)
    {
        bool any = false;
        Bounds b = default;
        foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
        {
            if (r is ParticleSystemRenderer) continue;
            if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
        }
        if (!any) return 2;
        return Mathf.Clamp(Mathf.RoundToInt(b.size.x * b.size.z / AreaPerPlace), 1, MaxRoofPlaces);
    }
}
