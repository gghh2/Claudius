using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Tools/Claudius/World/Prefabs et réexports/Vent - toiles (F7 2026-12-17 « tissu, plante, eau : rien ne bouge », extended the same day by
/// user decision « porte en peau des huttes, peaux du séchoir, toile de la tente »): makes the cloth of the rustic
/// props move in the wind (<see cref="WindCloth"/>):
///   - Poste_Pontoon: the fishing net hung on its rack (corner +X / -Z of the deck), pinned on the bar;
///   - Healer_Corner: the canvas awning (tied on its two rails, billows) and the linen strips and herb bundles
///     on the drying line (pinned on the line);
///   - Hamlet_HideRack: the three hides hung on the bar (pinned on the bar; the posts, lashings and bar stay still).
///     The hamlet racks are path dressing drawn by instancing: <see cref="PathPropRenderer"/> swaps the ones near
///     the player for a live copy so they move too;
///   - SettlerHut_Round: the hide curtain of the door (pinned at the top, subdivided: a flat box in the model);
///   - Hamlet_PassersTent: the canvas (generated mesh, PassersTentMenu): walls and gables breathe between their
///     edges, the roof slopes between ridge and eave, the valance over the opening flutters (subdivided).
///   - Forge_Shelter (forge_peaux, user decision « peaux dans le modèle »): the windbreak hide on the right side,
///     the deer hide laced in its frame behind the back wall, the hide thrown over the left tie beam
///     (rustic_props.forge_hides). Only the model's meshes (the pack barrel and its water are not readable).
/// Boxes in the prefab root's space, measured on the meshes (FBX read outside Unity, Blender (x, y, z) -> Unity
/// (-x, z, -y); every triangle inside a box checked to be cloth, posts / bars / lashings left out).
/// Sets Read/Write on the models (the split is done at load, on the CPU) and adds the component on the prefab
/// roots: every instance in the scenes gets it. Re-runnable: an existing component with boxes is left as it is
/// (values tuned by hand stay). Scenes untouched. Not in Play. To run again after « Tente des passants - construire le prefab »
/// or the settler house factory (they rebuild their prefab from scratch).
/// </summary>
public static class WindClothMenu
{
    const string RusticModels = "Assets/Models/Props/Rustic";
    const string RusticPrefabs = "Assets/Prefabs/Props/Rustic";

    class Target
    {
        public string name, prefab, model, meshPrefix = "";
        public WindCloth.Region[] regions;
    }

    static IEnumerable<Target> Targets()
    {
        yield return Rustic("Poste_Pontoon", PontoonRegions());
        yield return Rustic("Healer_Corner", HealerRegions());
        yield return Rustic("Hamlet_HideRack", HideRackRegions());
        yield return new Target
        {
            name = "Forge_Shelter", prefab = RusticPrefabs + "/Forge_Shelter.prefab",
            model = RusticModels + "/Forge_Shelter/Forge_Shelter.fbx", meshPrefix = "Forge_Shelter", regions = ForgeRegions(),
        };
        yield return new Target
        {
            name = "SettlerHut_Round", prefab = "Assets/Prefabs/Buildings/Settler/SettlerHut_Round.prefab",
            model = "Assets/Models/Buildings/Settler/SettlerHut_Round/SettlerHut_Round.fbx", regions = RoundHutRegions(),
        };
        yield return new Target
        {
            name = "Hamlet_PassersTent", prefab = RusticPrefabs + "/Hamlet_PassersTent.prefab",
            model = null, meshPrefix = "Hamlet_PassersTent_Canvas", regions = PassersTentRegions(),   // a mesh asset, readable
        };
    }

    static Target Rustic(string asset, WindCloth.Region[] regions) => new Target
    {
        name = asset, prefab = RusticPrefabs + "/" + asset + ".prefab", model = RusticModels + "/" + asset + "/" + asset + ".fbx", regions = regions,
    };

    [MenuItem("Tools/Claudius/World/Prefabs et réexports/Vent - toiles (filet, auvent, peaux, porte des huttes, tente)", priority = 319)]
    public static void Setup()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogWarning("[WindCloth] Pas en Play."); return; }
        var report = new List<string>();
        foreach (Target t in Targets()) Apply(t, report);
        AssetDatabase.SaveAssets();
        Debug.Log("[WindCloth] Toiles au vent :\n  " + string.Join("\n  ", report));
    }

    static void Apply(Target t, List<string> report)
    {
        string readable = "mesh généré (lisible)";
        if (t.model != null)
        {
            var importer = AssetImporter.GetAtPath(t.model) as ModelImporter;
            if (importer == null) { report.Add(t.name + " : modèle absent (" + t.model + ")"); return; }
            readable = "Read/Write déjà actif";
            if (!importer.isReadable)
            {
                importer.isReadable = true;
                importer.SaveAndReimport();
                readable = "Read/Write activé";
            }
        }
        if (AssetDatabase.LoadAssetAtPath<GameObject>(t.prefab) == null) { report.Add(t.name + " : prefab absent (" + t.prefab + ")"); return; }

        GameObject root = PrefabUtility.LoadPrefabContents(t.prefab);
        try
        {
            var cloth = root.GetComponent<WindCloth>();
            string state;
            if (cloth != null && cloth.regions != null && cloth.regions.Length > 0) state = "composant déjà réglé (" + cloth.regions.Length + " toile(s)), laissé tel quel";
            else
            {
                if (cloth == null) cloth = root.AddComponent<WindCloth>();
                cloth.regions = t.regions;
                cloth.meshNamePrefix = t.meshPrefix;
                PrefabUtility.SaveAsPrefabAsset(root, t.prefab);
                state = "WindCloth posé (" + t.regions.Length + " toile(s))";
            }
            report.Add(t.name + " : " + readable + ", " + state);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    static WindCloth.Region Box(string label, Vector3 min, Vector3 max, Vector3 normal, float amplitude,
                                WindCloth.Pin x, WindCloth.Pin y, WindCloth.Pin z, float slack, bool billow = false, int subdivide = 0)
    {
        return new WindCloth.Region
        {
            label = label, center = (min + max) * 0.5f, size = max - min, normal = normal.normalized, amplitude = amplitude,
            pinX = x, pinY = y, pinZ = z, edgeSlack = slack, billow = billow, subdivide = subdivide,
        };
    }

    // Net rack: posts at x 3.6 / 6.2, bar at y 5.0, net 3.7..6.1 x 3.15..5.0 hanging at z -4.08..-3.84
    // (stilt at x 4.53 z -4.3 and railing at z -4.5 left out).
    static WindCloth.Region[] PontoonRegions() => new[]
    {
        Box("Filet du séchoir", new Vector3(3.68f, 3.1f, -4.14f), new Vector3(6.12f, 4.97f, -3.72f), Vector3.forward, 0.22f,
            WindCloth.Pin.Both, WindCloth.Pin.Max, WindCloth.Pin.Free, 0.35f),
    };

    // Awning 4.8 x 4.0 m at y 2.1..2.6 tied on rails at z ±1.8 (rails at the box edge, poles cut off);
    // drying line at y 1.85, z -1.6: linen strips 1.25..1.85, herb bundles 1.49..1.84.
    static WindCloth.Region[] HealerRegions() => new[]
    {
        Box("Auvent", new Vector3(-2.45f, 2.02f, -1.83f), new Vector3(2.45f, 2.7f, 1.83f), Vector3.up, 0.1f,
            WindCloth.Pin.Both, WindCloth.Pin.Free, WindCloth.Pin.Both, 0.5f, billow: true),
        Box("Linge et herbes", new Vector3(-2.15f, 1.2f, -1.75f), new Vector3(2.15f, 1.855f, -1.45f), Vector3.forward, 0.12f,
            WindCloth.Pin.Free, WindCloth.Pin.Max, WindCloth.Pin.Free, 0f),
    };

    // Hides (hamlet_props.build_hiderack): three 6 x 6 sheets x -1.30..1.15, top y 2.0 (bar 2.005..2.095), lowest
    // hem 0.65, z -0.08..0.0. Posts at |x| 1.25..1.35 and lashings (|x| 1.23..1.37, y 1.95..2.09, z ±0.07) left out:
    // z max 0.02 keeps the lashing caps out (measured: 576 / 308 / 100 triangles per LOD, hides only).
    static WindCloth.Region[] HideRackRegions() => new[]
    {
        Box("Peaux", new Vector3(-1.31f, 0.55f, -0.1f), new Vector3(1.2f, 2.03f, 0.02f), Vector3.forward, 0.09f,
            WindCloth.Pin.Free, WindCloth.Pin.Max, WindCloth.Pin.Free, 0f),
    };

    // Forge hides (rustic_props.forge_hides, model unscaled: Blender (x, y, z) = Unity (-x, z, -y); checked on the
    // prefab: quench barrel Blender (2.2, -1.2, 0) = Unity (-2.2, 0, 1.2), light Blender (-1.4, 1.1, 1.2) = Unity
    // (1.4, 1.2, -1.1)). Measured on the builder's points (tools/check_hides.py of the lot): every hide vertex inside
    // its box, posts / beams / rails / stones at least 2 cm out (lace ends inside: shared vertices, pinned).
    //   windbreak  x -3.24..-3.195, y 0.40..2.64, z -2.00..-0.35: tied on top (tie beam), laced to the back post (z min);
    //   frame hide x -2.55..-1.55, y 0.35..1.55, z -2.50..-2.28 (tilted 10°, outward normal): laced on its four sides;
    //   hung hide  x 2.885..3.17, y 1.28..2.815, z 0.75..1.90: over the beam (top), the hem free.
    static WindCloth.Region[] ForgeRegions() => new[]
    {
        Box("Peau pare-vent", new Vector3(-3.27f, 0.30f, -2.03f), new Vector3(-3.17f, 2.66f, -0.30f), Vector3.left, 0.14f,
            WindCloth.Pin.Free, WindCloth.Pin.Max, WindCloth.Pin.Min, 0f),
        Box("Peau sur cadre", new Vector3(-2.57f, 0.32f, -2.54f), new Vector3(-1.53f, 1.58f, -2.26f), new Vector3(0f, 0.174f, -0.985f), 0.035f,
            WindCloth.Pin.Both, WindCloth.Pin.Both, WindCloth.Pin.Free, 0f),
        Box("Peau sur la traverse", new Vector3(2.87f, 1.25f, 0.73f), new Vector3(3.22f, 2.83f, 1.92f), Vector3.right, 0.12f,
            WindCloth.Pin.Free, WindCloth.Pin.Max, WindCloth.Pin.Free, 0f),
    };

    // Door hide (settler_huts.build_round): a thin box x -0.396..0.132, y 0.425..2.175, z 2.541..2.563 (12 triangles,
    // 4 at LOD1/2), alone in its box (door logs at |x| 0.68, lintel at y 2.18+ outside). Subdivided x 8 to ripple.
    static WindCloth.Region[] RoundHutRegions() => new[]
    {
        Box("Porte en peau", new Vector3(-0.41f, 0.41f, 2.53f), new Vector3(0.145f, 2.185f, 2.575f), Vector3.forward, 0.14f,
            WindCloth.Pin.Free, WindCloth.Pin.Max, WindCloth.Pin.Free, 0f, subdivide: 3),
    };

    // Canvas (PassersTentMenu.BuildCanvasMesh): HalfW 1.6, HalfL 1.8, WallH 1.15, RidgeH 2.35, buried 0.35, roof
    // overhang 0.12, eave (±1.76, 1.03). Panels pinned on all their edges (seams stay closed: no slack), the valance
    // (y 0.97..1.15 over the opening) pinned on top only. Boxes touch at the seams: a triangle goes to the box that
    // holds its three corners. The flap rolls, poles and ropes are other meshes (meshNamePrefix).
    static WindCloth.Region[] PassersTentRegions() => new[]
    {
        Box("Pente droite", new Vector3(-0.01f, 1.0f, -1.95f), new Vector3(1.8f, 2.37f, 1.95f), new Vector3(0.6f, 0.8f, 0f), 0.06f,
            WindCloth.Pin.Both, WindCloth.Pin.Free, WindCloth.Pin.Both, 0f, subdivide: 3),
        Box("Pente gauche", new Vector3(-1.8f, 1.0f, -1.95f), new Vector3(0.01f, 2.37f, 1.95f), new Vector3(-0.6f, 0.8f, 0f), 0.06f,
            WindCloth.Pin.Both, WindCloth.Pin.Free, WindCloth.Pin.Both, 0f, subdivide: 3),
        Box("Paroi droite", new Vector3(1.58f, -0.37f, -1.81f), new Vector3(1.62f, 1.17f, 1.81f), Vector3.right, 0.07f,
            WindCloth.Pin.Free, WindCloth.Pin.Both, WindCloth.Pin.Both, 0f, subdivide: 3),
        Box("Paroi gauche", new Vector3(-1.62f, -0.37f, -1.81f), new Vector3(-1.58f, 1.17f, 1.81f), Vector3.left, 0.07f,
            WindCloth.Pin.Free, WindCloth.Pin.Both, WindCloth.Pin.Both, 0f, subdivide: 3),
        Box("Fond et pignon arrière", new Vector3(-1.61f, -0.37f, -1.82f), new Vector3(1.61f, 2.37f, -1.78f), Vector3.back, 0.05f,
            WindCloth.Pin.Both, WindCloth.Pin.Both, WindCloth.Pin.Free, 0f, subdivide: 2),
        Box("Lambrequin", new Vector3(-1.61f, 0.95f, 1.78f), new Vector3(1.61f, 1.151f, 1.82f), Vector3.forward, 0.07f,
            WindCloth.Pin.Both, WindCloth.Pin.Max, WindCloth.Pin.Free, 0.6f, subdivide: 2),
        Box("Pignon avant", new Vector3(-1.61f, 1.149f, 1.78f), new Vector3(1.61f, 2.37f, 1.82f), Vector3.forward, 0.04f,
            WindCloth.Pin.Both, WindCloth.Pin.Both, WindCloth.Pin.Free, 0f, subdivide: 2),
    };
}
