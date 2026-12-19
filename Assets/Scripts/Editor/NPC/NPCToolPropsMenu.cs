using UnityEditor;
using UnityEngine;

/// <summary>
/// Builds Resources/NPC/NPCToolProps.asset: the models of the NPC chore tools (re-runnable).
/// Only empty slots are filled, so grips tuned by hand are kept. A pack absent on this machine
/// leaves its slot empty: the primitive tool is used.
/// outils_pnj: also the artisans' hammer (its grip read from the model: the head is the end of the long side whose
/// vertices spread the most) and the UAL clips of the tool gestures (take / put down) and of the artisans' work.
/// </summary>
public static class NPCToolPropsMenu
{
    const string AssetFolder = "Assets/Resources/NPC";
    const string AssetPath = AssetFolder + "/NPCToolProps.asset";

    const string AxePrefab = "Assets/Gardening_Tools_Pack_26_PBR_objects/Prefabs/Axe_001.prefab";
    const string SicklePrefab = "Assets/Gardening_Tools_Pack_26_PBR_objects/Prefabs/Sickle_001.prefab";
    // Broad blade (12 cm): reads as a hide scraper. Knife_002 is the narrower alternative.
    const string ScraperPrefab = "Assets/Gardening_Tools_Pack_26_PBR_objects/Prefabs/Knife_003.prefab";
    const string RodPrefab = "Assets/Prefabs/Props/Fishing/FishingRod.prefab";       // CC-BY-NC, see ArtSource/IMPORTED_ASSETS_LICENCES.txt
    const string LanternPrefab = "Assets/Prefabs/Props/Rustic/Hand_Lantern.prefab";   // ours (Blender), same family as the wall lantern
    const string Pack = "Assets/Gardening_Tools_Pack_26_PBR_objects/Prefabs/";
    // Long tools (corvees2): where the fist holds the handle, as a share of the height from the head end.
    const float BroomGrip = 0.55f, RakeGrip = 0.55f, PitchforkGrip = 0.5f, ScytheGrip = 0.55f;
    // outils_pnj: the hammer (Blacksmith's Tools first, it is the forge's; the pack is not in the repository everywhere).
    static readonly string[] HammerPrefabs =
    {
        "Assets/Project1/KristianDeLeon/Props/Blacksmith's_Tools/Prefabs/Hammer.prefab",
        "Assets/Gardening_Tools_Pack_26_PBR_objects/Prefabs/Hammer_001.prefab",
    };
    const float HammerLength = 0.4f, HammerGrip = 0.3f;   // metres; the fist at this share of the length from the butt
    const string Clips = "Assets/Animations/UAL/";
    const string BasketPrefab = "Assets/project/3D model Pack Baskets/Prefabs/light/Basket_01_light.prefab"; // pack not in the repository

    [MenuItem("Tools/Claudius/Characters/NPC - Tool Props")]
    public static void Build()
    {
        if (!AssetDatabase.IsValidFolder(AssetFolder)) AssetDatabase.CreateFolder("Assets/Resources", "NPC");
        var props = AssetDatabase.LoadAssetAtPath<NPCToolProps>(AssetPath);
        if (props == null)
        {
            props = ScriptableObject.CreateInstance<NPCToolProps>();
            AssetDatabase.CreateAsset(props, AssetPath);
        }
        int missing = 0;
        Fill(props.axe, AxePrefab, ref missing);
        Fill(props.sickle, SicklePrefab, ref missing);
        Fill(props.basket, BasketPrefab, ref missing);
        Fill(props.scraper, ScraperPrefab, ref missing);
        Fill(props.lantern, LanternPrefab, ref missing);
        Fill(props.rod, RodPrefab, ref missing);
        FillLong(props.broom, Pack + "Broom_001.prefab", BroomGrip, ref missing);
        FillLong(props.rake, Pack + "Rake_002.prefab", RakeGrip, ref missing);
        FillLong(props.pitchfork, Pack + "Pitchfork_001.prefab", PitchforkGrip, ref missing);
        FillLong(props.scythe, Pack + "Scythe_001.prefab", ScytheGrip, ref missing);
        FillHandTool(props.hammer, HammerPrefabs, HammerLength, HammerGrip, ref missing);
        int clipsMissing = 0;
        FillClip(ref props.pickUpLow, "PickUp_Kneeling", ref clipsMissing);
        FillClip(ref props.pickUpHigh, "PickUp_Table", ref clipsMissing);
        FillClip(ref props.smithWork, "TreeChopping_Loop", ref clipsMissing);
        FillClip(ref props.wheelWork, "Fixing_Kneeling", ref clipsMissing);
        EditorUtility.SetDirty(props);
        AssetDatabase.SaveAssetIfDirty(props);
        Debug.Log($"[NPC] {AssetPath} : 11 outils, {missing} modèle(s) absent(s) (outil en primitives à la place), "
                  + $"4 clips de gestes et de métier ({clipsMissing} absent(s)).");
    }

    /// <summary>
    /// A long tool, empty slot only: the model stands upright, head at the bottom. Laid along the fist's
    /// +Z (gripEuler 90,0,0) and moved so that the fist holds the handle at <paramref name="grip"/> of the
    /// model's height from the head (read from its meshes).
    /// </summary>
    static void FillLong(NPCToolProps.Entry entry, string path, float grip, ref int missing)
    {
        if (entry.prefab != null) return;
        Fill(entry, path, ref missing);
        if (entry.prefab == null) return;
        entry.gripEuler = new Vector3(90f, 0f, 0f);
        entry.scale = 1f;
        if (!TryBounds(entry.prefab, out Bounds b)) { entry.gripOffset = Vector3.zero; return; }
        var held = new Vector3(b.center.x, b.min.y + grip * b.size.y, b.center.z);
        entry.gripOffset = -(Quaternion.Euler(entry.gripEuler) * held);
        Debug.Log($"[NPC] {entry.prefab.name} : {b.size.y:F2} m, tenu à {grip:P0} depuis la tête.");
    }

    /// <summary>A UAL clip of Assets/Animations/UAL, empty slot only (UAL - Import Clips brings them in).</summary>
    static void FillClip(ref AnimationClip slot, string clip, ref int missing)
    {
        if (slot != null) return;
        slot = AssetDatabase.LoadAssetAtPath<AnimationClip>(Clips + clip + ".anim");
        if (slot != null) return;
        missing++;
        Debug.LogWarning("[NPC] Clip absent : " + Clips + clip + ".anim (Tools/Claudius/Characters/UAL - Import Clips)");
    }

    /// <summary>
    /// A short hand tool (the hammer), empty slot only: the first model found of <paramref name="paths"/>, scaled to
    /// <paramref name="length"/> m, its long side along the fist's +Z with the head out of the top of the fist, the
    /// head's own long side toward the fingers (+Y, like the axe's edge), the fist at <paramref name="grip"/> of the
    /// length from the butt. Which end is the head is read from the vertices (the end that spreads the most across).
    /// </summary>
    static void FillHandTool(NPCToolProps.Entry entry, string[] paths, float length, float grip, ref int missing)
    {
        if (entry.prefab != null) return;
        foreach (string path in paths)
        {
            entry.prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (entry.prefab != null) break;
        }
        if (entry.prefab == null)
        {
            missing++;
            Debug.LogWarning("[NPC] Modèle de marteau absent sur cette machine : " + string.Join(", ", paths));
            return;
        }
        if (!TryBounds(entry.prefab, out Bounds b)) return;
        Vector3 size = b.size;
        int along = size.x >= size.y && size.x >= size.z ? 0 : size.y >= size.z ? 1 : 2;
        int across = -1;
        for (int i = 0; i < 3; i++) if (i != along && (across < 0 || size[i] > size[across])) across = i;
        Vector3 axis = Vector3.zero, side = Vector3.zero;
        axis[along] = 1f;
        side[across] = 1f;
        float head = HeadSide(entry.prefab, b, along, across);
        axis *= head;
        float len = Mathf.Max(0.01f, size[along]);
        Quaternion r = Quaternion.Inverse(Quaternion.LookRotation(axis, side));
        entry.gripEuler = r.eulerAngles;
        entry.scale = Mathf.Clamp(length / len, 0.02f, 50f);
        Vector3 held = b.center + axis * (len * (grip - 0.5f));   // from the butt (-axis end) toward the head
        entry.gripOffset = -(r * (held * entry.scale));
        Debug.Log($"[NPC] {entry.prefab.name} : {len:F2} unités de long (échelle {entry.scale:F2}), tête du côté "
                  + $"{(head > 0f ? "+" : "-")}{"XYZ"[along]}. À vérifier en Play : un forgeron, marteau en main.");
    }

    /// <summary>+1 if the head is at the + end of axis <paramref name="along"/>, -1 at the - end (+1 when the vertices cannot be read).</summary>
    static float HeadSide(GameObject prefab, Bounds b, int along, int across)
    {
        float lowMin = float.MaxValue, lowMax = float.MinValue, highMin = float.MaxValue, highMax = float.MinValue;
        float third = b.size[along] / 3f;
        Transform root = prefab.transform;
        try
        {
            foreach (MeshFilter mf in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                foreach (Vector3 v in mf.sharedMesh.vertices)
                {
                    Vector3 p = root.InverseTransformPoint(mf.transform.TransformPoint(v));
                    float t = p[along] - b.min[along];
                    if (t <= third) { lowMin = Mathf.Min(lowMin, p[across]); lowMax = Mathf.Max(lowMax, p[across]); }
                    else if (t >= 2f * third) { highMin = Mathf.Min(highMin, p[across]); highMax = Mathf.Max(highMax, p[across]); }
                }
            }
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("[NPC] Sommets illisibles (" + prefab.name + ") : tête supposée du côté +. " + e.Message);
            return 1f;
        }
        float low = lowMax - lowMin, high = highMax - highMin;
        if (low < 0f && high < 0f) return 1f;
        return high >= low ? 1f : -1f;
    }

    /// <summary>Bounds of the prefab's meshes in its root space.</summary>
    static bool TryBounds(GameObject prefab, out Bounds bounds)
    {
        bounds = default;
        bool found = false;
        Transform root = prefab.transform;
        foreach (MeshFilter mf in prefab.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            Bounds m = mf.sharedMesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = m.center + Vector3.Scale(m.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                Vector3 p = root.InverseTransformPoint(mf.transform.TransformPoint(corner));
                if (!found) { bounds = new Bounds(p, Vector3.zero); found = true; }
                else bounds.Encapsulate(p);
            }
        }
        return found;
    }

    static void Fill(NPCToolProps.Entry entry, string path, ref int missing)
    {
        if (entry.prefab != null) return;
        entry.prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (entry.prefab == null)
        {
            missing++;
            Debug.LogWarning("[NPC] Modèle d'outil absent sur cette machine : " + path);
        }
    }
}
