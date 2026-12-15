using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Imports the gear models made from the user's downloads (2026-12-15, licences in
/// ArtSource/IMPORTED_ASSETS_LICENCES.txt): spear, recurve bow, arrow, back basket (creel).
/// The FBX and textures are copied beforehand into <c>Assets/Models/...</c> (built in Blender from
/// ArtSource/.../*_original.glb). This menu sets the texture importers, makes the URP Lit materials,
/// remaps them on the FBX, makes one prefab per model, and fills the one reference of each
/// (<see cref="HeldWeaponProps"/> spear / bow / arrow, <see cref="BackGearProps"/> basket) when empty,
/// so tuned grips are kept. Re-runnable.
/// </summary>
public static class GearModelsMenu
{
    const string HeldPropsPath = "Assets/Resources/Player/HeldWeaponProps.asset";
    const string BackPropsPath = "Assets/Resources/Player/BackGearProps.asset";

    class Mat
    {
        public string name;       // material name in the FBX
        public string baseMap;    // texture file name in the model folder
        public string normalMap;  // or null
        public float smoothness = 0.2f;
        public Color tint = Color.white;
        public bool matte;        // dry wicker: no specular highlight, no environment reflection
    }

    class Spec
    {
        public string name;
        public string folder;     // model folder (FBX + textures)
        public string prefab;     // prefab path
        public Mat[] mats;
    }

    static readonly Spec Spear = new Spec
    {
        name = "Spear", folder = "Assets/Models/Weapons/Spear", prefab = "Assets/Prefabs/Props/Weapons/Spear.prefab",
        mats = new[]
        {
            new Mat { name = "Spear_0", baseMap = "Spear_BaseColor_0.png", smoothness = 0.15f },   // shaft
            new Mat { name = "Spear_1", baseMap = "Spear_BaseColor_1.png", smoothness = 0.3f },    // point and binding
        }
    };
    static readonly Spec Bow = new Spec
    {
        name = "HuntingBow", folder = "Assets/Models/Weapons/HuntingBow", prefab = "Assets/Prefabs/Props/Weapons/HuntingBow.prefab",
        mats = new[] { new Mat { name = "HuntingBow", baseMap = "HuntingBow_BaseColor.png", normalMap = "HuntingBow_Normal.png", smoothness = 0.3f } }
    };
    static readonly Spec ArrowModel = new Spec
    {
        name = "Arrow", folder = "Assets/Models/Weapons/Arrow", prefab = "Assets/Prefabs/Props/Weapons/Arrow.prefab",
        mats = new[] { new Mat { name = "Arrow", baseMap = "Arrow_BaseColor.png", normalMap = "Arrow_Normal.png", smoothness = 0.25f,
                           tint = new Color(1f, 0.88f, 0.74f) } }   // the grey shaft reads as weathered wood
    };
    static readonly Spec Basket = new Spec
    {
        name = "BackBasket", folder = "Assets/Models/Props/Rustic/BackBasket", prefab = "Assets/Prefabs/Props/Rustic/BackBasket.prefab",
        mats = new[]
        {
            new Mat { name = "BackBasket_0", baseMap = "BackBasket_BaseColor_0.png", smoothness = 0.06f, matte = true },
            new Mat { name = "BackBasket_1", baseMap = "BackBasket_BaseColor_1.png", smoothness = 0.06f, matte = true },
            new Mat { name = "BackBasket_2", baseMap = "BackBasket_BaseColor_2.png", smoothness = 0.06f, matte = true },
            new Mat { name = "BackBasket_3", baseMap = "BackBasket_BaseColor_3.png", smoothness = 0.06f, matte = true },
        }
    };

    [MenuItem("Tools/Claudius/Characters/Gear Models - Import")]
    public static void Import()
    {
        var made = new Dictionary<Spec, GameObject>();
        foreach (Spec s in new[] { Spear, Bow, ArrowModel, Basket })
        {
            GameObject prefab = Make(s);
            if (prefab != null) made[s] = prefab;
        }

        var held = AssetDatabase.LoadAssetAtPath<HeldWeaponProps>(HeldPropsPath);
        if (held != null)
        {
            Fill(held.spear, made, Spear);
            Fill(held.bow, made, Bow);
            Fill(held.arrow, made, ArrowModel);
            EditorUtility.SetDirty(held);
            AssetDatabase.SaveAssetIfDirty(held);
        }
        else Debug.LogWarning("[Gear] " + HeldPropsPath + " absent : lance, arc et flèche non branchés.");

        var back = AssetDatabase.LoadAssetAtPath<BackGearProps>(BackPropsPath);
        if (back != null)
        {
            Fill(back.basket, made, Basket);
            EditorUtility.SetDirty(back);
            AssetDatabase.SaveAssetIfDirty(back);
        }
        else Debug.LogWarning("[Gear] " + BackPropsPath + " absent : lancer d'abord « Back Gear - Build », puis ce menu.");

        Debug.Log($"[Gear] {made.Count}/4 modèles importés (lance, arc, flèche, hotte).");
    }

    static void Fill(NPCToolProps.Entry entry, Dictionary<Spec, GameObject> made, Spec spec)
    {
        if (entry.prefab == null && made.TryGetValue(spec, out GameObject p)) entry.prefab = p;
    }

    static GameObject Make(Spec s)
    {
        string fbx = s.folder + "/" + s.name + ".fbx";
        if (AssetDatabase.LoadAssetAtPath<GameObject>(fbx) == null)
        {
            Debug.LogWarning("[Gear] FBX absent : " + fbx);
            return null;
        }

        // Textures: colour in sRGB, normal map typed as such, 1024 at most.
        foreach (Mat m in s.mats)
        {
            SetTexture(s.folder + "/" + m.baseMap, false);
            if (m.normalMap != null) SetTexture(s.folder + "/" + m.normalMap, true);
        }

        // URP Lit materials, remapped on the FBX by name.
        var importer = (ModelImporter)AssetImporter.GetAtPath(fbx);
        importer.importAnimation = false;
        importer.importCameras = false;
        importer.importLights = false;
        importer.animationType = ModelImporterAnimationType.None;
        importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
        foreach (Mat m in s.mats)
        {
            Material mat = MakeMaterial(s.folder, m);
            importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), m.name), mat);
        }
        importer.SaveAndReimport();

        // One prefab: a root, the model under it (the props place the root).
        string dir = Path.GetDirectoryName(s.prefab).Replace('\\', '/');
        EnsureFolder(dir);
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
        var scene = EditorSceneManager.NewPreviewScene();   // never touches the open scene
        try
        {
            var root = new GameObject(s.name);
            EditorSceneManager.MoveGameObjectToScene(root, scene);
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(model, scene);
            inst.name = "Model";
            inst.transform.SetParent(root.transform, false);
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, s.prefab);
            return saved;
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(scene);
        }
    }

    static void SetTexture(string path, bool normal)
    {
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null) { Debug.LogWarning("[Gear] Texture absente : " + path); return; }
        ti.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
        ti.sRGBTexture = !normal;
        ti.maxTextureSize = 1024;
        ti.SaveAndReimport();
    }

    static Material MakeMaterial(string folder, Mat m)
    {
        string path = folder + "/" + m.name + ".mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(mat, path);
        }
        var baseTex = AssetDatabase.LoadAssetAtPath<Texture2D>(folder + "/" + m.baseMap);
        mat.SetTexture("_BaseMap", baseTex);
        mat.SetColor("_BaseColor", m.tint);
        if (m.normalMap != null)
        {
            mat.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(folder + "/" + m.normalMap));
            mat.EnableKeyword("_NORMALMAP");
        }
        mat.SetFloat("_Metallic", 0f);
        mat.SetFloat("_Smoothness", m.smoothness);
        mat.SetFloat("_SpecularHighlights", m.matte ? 0f : 1f);
        mat.SetFloat("_EnvironmentReflections", m.matte ? 0f : 1f);
        if (m.matte)
        {
            mat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            mat.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
        }
        else
        {
            mat.DisableKeyword("_SPECULARHIGHLIGHTS_OFF");
            mat.DisableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
        }
        EditorUtility.SetDirty(mat);
        AssetDatabase.SaveAssetIfDirty(mat);
        return mat;
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }
}
