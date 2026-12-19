using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Editor tools of the flying fauna:
///   - Setup Flyer Placeholders: importer settings of the placeholder FBX,
///     materials, prefabs and the two configs (Resources/Flyers). Idempotent:
///     an existing config only gets its empty references filled, tuning is kept.
///     The pterosaurs use the Pterodactyl prefab (Pterodactyl - Build Animator, Prefab And Config):
///     the old home-made Pterosaur mesh / material / prefab are no longer made.
///   - Preview Flyers (Play): frames the Scene view on the nearest flock and logs every flock.
///   - Scatter Flyers Near Player (Play): FaunaAlarm at the player.
/// </summary>
public static class FlyerFaunaMenu
{
    const string ModelDir = "Assets/Models/Fauna/Flyers";
    const string MaterialDir = "Assets/Materials/Fauna/Flyers";
    const string PrefabDir = "Assets/Prefabs/Creatures/Flyers";
    const string ConfigDir = "Assets/Settings/Fauna/Resources/Flyers";
    const string PterodactylPrefab = PrefabDir + "/Pterodactyl.prefab";

    [MenuItem("Tools/Claudius/Fauna/Setup Flyer Placeholders")]
    public static void SetupPlaceholders()
    {
        EnsureFolder(MaterialDir); EnsureFolder(PrefabDir); EnsureFolder(ConfigDir);

        Mesh birdMesh = ImportModel("SmallBird");

        Material birdMat = FlapMaterial("SmallBird_Flap", 0.2f, 0.1f);
        Material blob = BlobMaterial();
        Material splash = SplashMaterial();

        GameObject birdPrefab = MeshPrefab("SmallBird", birdMesh, birdMat);
        var pteroPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PterodactylPrefab);
        if (pteroPrefab == null) Debug.LogWarning("[Fauna] Missing " + PterodactylPrefab + ": run Tools/Claudius/Fauna/Pterodactyl - Build Animator, Prefab And Config.");

        FlyingCreatureConfig birds = LoadOrCreateConfig("SmallBirds", out bool newBirds);
        if (newBirds) TuneSmallBirds(birds);
        FillRefs(birds, birdMesh, birdMat, birdPrefab, null, splash);

        FlyingCreatureConfig pteros = LoadOrCreateConfig("Pterosaurs", out bool newPteros);
        if (newPteros) TunePterosaurs(pteros);
        FillRefs(pteros, null, null, pteroPrefab, blob, splash);
        if (pteroPrefab != null && pteros.prefab == pteroPrefab) pteros.renderMode = FlyerRenderMode.Prefab;

        AssetDatabase.SaveAssets();
        Debug.Log($"[Fauna] Flyer placeholders ready (configs in {ConfigDir}; new: birds {newBirds}, pterosaurs {newPteros}).");
    }

    // ===== Assets

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }

    static Mesh ImportModel(string asset)
    {
        string path = $"{ModelDir}/{asset}.fbx";
        var importer = AssetImporter.GetAtPath(path) as ModelImporter;
        if (importer == null) { Debug.LogWarning($"[Fauna] Missing {path}: run ArtSource/Fauna/Flyers/scripts/flyers.py"); return null; }
        bool dirty = importer.materialImportMode != ModelImporterMaterialImportMode.None
                  || importer.animationType != ModelImporterAnimationType.None
                  || importer.importAnimation || importer.importCameras || importer.importLights
                  || importer.isReadable || importer.importBlendShapes;
        if (dirty)
        {
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.animationType = ModelImporterAnimationType.None;
            importer.importAnimation = false;
            importer.importCameras = false;
            importer.importLights = false;
            importer.importBlendShapes = false;
            importer.isReadable = false;
            importer.SaveAndReimport();
        }
        foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(path))
            if (o is Mesh m) return m;
        return null;
    }

    static Material FlapMaterial(string name, float translucency, float sheen)
    {
        string path = $"{MaterialDir}/{name}.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m != null) return m;
        m = new Material(Shader.Find("Claudius/Fauna/FlyerFlap")) { enableInstancing = true };
        m.SetFloat("_UseVertexColor", 1f);
        m.SetFloat("_Translucency", translucency);
        m.SetFloat("_Smoothness", sheen);
        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    static Material BlobMaterial()
    {
        string path = $"{MaterialDir}/FlyerBlobShadow.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m != null) return m;
        m = new Material(Shader.Find("Claudius/Fauna/FlyerBlobShadow")) { enableInstancing = true };
        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    static Material SplashMaterial()
    {
        string path = $"{MaterialDir}/FlyerSplash.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m != null) return m;
        Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (sh == null) return null;
        m = new Material(sh);
        var tex = AssetDatabase.GetBuiltinExtraResource<Texture2D>("Default-Particle.psd");
        if (tex != null) m.SetTexture("_BaseMap", tex);
        // Transparent, alpha blended.
        m.SetFloat("_Surface", 1f);
        m.SetFloat("_Blend", 0f);
        m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        m.SetFloat("_ZWrite", 0f);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        m.SetColor("_BaseColor", new Color(0.9f, 0.95f, 1f, 0.8f));
        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    static GameObject MeshPrefab(string name, Mesh mesh, Material mat)
    {
        string path = $"{PrefabDir}/{name}.prefab";
        var existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (existing != null || mesh == null) return existing;
        var go = new GameObject(name);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(go, path);
        Object.DestroyImmediate(go);
        return prefab;
    }

    static FlyingCreatureConfig LoadOrCreateConfig(string name, out bool created)
    {
        string path = $"{ConfigDir}/{name}.asset";
        var c = AssetDatabase.LoadAssetAtPath<FlyingCreatureConfig>(path);
        created = c == null;
        if (created)
        {
            c = ScriptableObject.CreateInstance<FlyingCreatureConfig>();
            AssetDatabase.CreateAsset(c, path);
        }
        return c;
    }

    static void FillRefs(FlyingCreatureConfig c, Mesh mesh, Material mat, GameObject prefab, Material blob, Material splash)
    {
        if (c.mesh == null) c.mesh = mesh;
        if (c.material == null) c.material = mat;
        if (c.prefab == null) c.prefab = prefab;
        if (c.blobShadowMaterial == null) c.blobShadowMaterial = blob;
        if (c.splashMaterial == null && c.fishingChance > 0f) c.splashMaterial = splash;
        EditorUtility.SetDirty(c);
    }

    // ===== Default tuning (real sizes: realistic look)

    static void TuneSmallBirds(FlyingCreatureConfig c)
    {
        c.speciesId = "small_bird";
        c.sizeVariation = new Vector2(0.85f, 1.15f);
        c.shoulderHalfWidth = 0.035f; c.wingHalfSpan = 0.35f;
        c.flapAngle = 55f; c.flapFrequency = 10f; c.tipLag = 0.6f; c.bodyBob = 0.008f; c.glideDihedral = 6f;
        c.castShadows = false; c.blobShadow = false;
        c.flockCount = 9; c.flockSize = new Vector2Int(8, 25); c.maxIndividuals = 150;
        c.habitats = FlyerHabitat.Forest | FlyerHabitat.Meadow | FlyerHabitat.VillageOutskirts;
        c.homeRange = 450f;
        c.cruiseSpeed = 11f; c.minSpeed = 6f; c.maxSpeed = 17f; c.turnRate = 150f;
        c.maxBank = 60f; c.bankPerTurnRate = 0.6f; c.pitchResponse = 0.8f;
        c.altitudeBand = new Vector2(6f, 30f); c.maxClimbRate = 4f; c.maxSinkRate = 3f; c.lookAhead = 2f;
        c.flapDuty = 0.6f; c.flapBurst = new Vector2(0.4f, 0.9f); c.glideSpeedLoss = 1.5f;
        c.neighbourRadius = 6f; c.separationDistance = 1.2f;
        c.separationWeight = 2.2f; c.alignmentWeight = 1.2f; c.cohesionWeight = 1.0f; c.goalWeight = 0.7f;
        c.formationSpread = 6f; c.verticalSpread = 3f;
        c.circleChance = 0.15f; c.circleRadius = new Vector2(10f, 20f); c.circleDuration = new Vector2(6f, 14f); c.circleClimb = 4f;
        c.perches = FlyerPerch.TreeCanopy | FlyerPerch.Ground; c.perchChance = 0.45f;
        c.restDuration = new Vector2(15f, 60f); c.perchSearchRadius = 100f; c.groundSpread = 5f; c.landingSpeed = 3.5f;
        c.fishingChance = 0f;
        c.playerScatterRadius = 16f; c.predatorScatterRadius = 28f; c.alarmSensitivity = 1.2f;
        c.panicDuration = 5f; c.panicSpeedMultiplier = 1.35f;
        c.diurnal = true; c.roostBelowDaylight = 0.3f; c.nightFlightChance = 0f;
        c.callInterval = new Vector2(3f, 9f); c.callVolume = 0.6f; c.callDistance = new Vector2(6f, 120f);
        c.flapVolume = 0.4f; c.flapSoundChance = 0.04f; c.flapDistance = new Vector2(2f, 25f); c.takeoffVolume = 0.9f;
        c.simulationRadius = 600f; c.renderDistance = 550f;
        EditorUtility.SetDirty(c);
    }

    static void TunePterosaurs(FlyingCreatureConfig c)
    {
        c.speciesId = "pterosaur";
        c.sizeVariation = new Vector2(0.85f, 1.1f);
        c.shoulderHalfWidth = 0.2f; c.wingHalfSpan = 3.25f;
        c.flapAngle = 38f; c.flapFrequency = 1.3f; c.tipLag = 0.5f; c.bodyBob = 0.06f; c.glideDihedral = 2f;
        c.castShadows = true; c.shadowMaxHeight = 0f;
        c.blobShadow = true; c.blobShadowMaxHeight = 80f; c.blobShadowSize = new Vector2(6.5f, 2.4f); c.blobShadowOpacity = 0.4f;
        c.flockCount = 4; c.flockSize = new Vector2Int(2, 6); c.maxIndividuals = 12;
        c.habitats = FlyerHabitat.Cliff | FlyerHabitat.Mountain | FlyerHabitat.Lake;
        c.homeRange = 700f;
        c.cruiseSpeed = 10f; c.minSpeed = 6.5f; c.maxSpeed = 16f; c.turnRate = 35f;
        c.maxBank = 40f; c.bankPerTurnRate = 1.1f; c.pitchResponse = 0.7f;
        c.altitudeBand = new Vector2(25f, 90f); c.maxClimbRate = 2.5f; c.maxSinkRate = 2.5f; c.lookAhead = 4f;
        c.flapDuty = 0.06f; c.flapBurst = new Vector2(1.6f, 3.2f); c.glideSpeedLoss = 0.35f;
        c.neighbourRadius = 40f; c.separationDistance = 14f;
        c.separationWeight = 1.5f; c.alignmentWeight = 0.4f; c.cohesionWeight = 0.25f; c.goalWeight = 0.6f;
        c.formationSpread = 25f; c.verticalSpread = 12f;
        c.circleChance = 0.55f; c.circleRadius = new Vector2(28f, 55f); c.circleDuration = new Vector2(25f, 60f); c.circleClimb = 40f;
        c.perches = FlyerPerch.CliffTop | FlyerPerch.HighTerrain; c.perchChance = 0.25f;
        c.restDuration = new Vector2(40f, 150f); c.perchSearchRadius = 250f; c.groundSpread = 8f; c.landingSpeed = 5f;
        c.fishingChance = 0.25f; c.fishingCheckInterval = 8f; c.skimDuration = 1.8f; c.skimHeight = 0.5f;
        c.playerScatterRadius = 30f; c.predatorScatterRadius = 25f; c.alarmSensitivity = 0.8f;
        c.panicDuration = 6f; c.panicSpeedMultiplier = 1.25f;
        c.diurnal = true; c.roostBelowDaylight = 0.3f; c.nightFlightChance = 0.1f;
        c.callInterval = new Vector2(12f, 35f); c.callVolume = 0.8f; c.callDistance = new Vector2(20f, 450f);
        c.flapVolume = 0.7f; c.flapSoundChance = 1f; c.flapDistance = new Vector2(5f, 70f); c.takeoffVolume = 1f;
        c.splashVolume = 0.7f;
        c.simulationRadius = 600f; c.renderDistance = 1500f;
        EditorUtility.SetDirty(c);
    }

    // ===== Play-mode tools

    [MenuItem("Tools/Claudius/Fauna/Preview Flyers")]
    public static void PreviewFlyers()
    {
        FlyerManager m = FlyerManager.Instance;
        if (!Application.isPlaying || m == null)
        {
            EditorUtility.DisplayDialog("Preview Flyers", "Enter Play mode in the Game scene: the flyers spawn at runtime.", "OK");
            return;
        }
        Debug.Log("[Fauna] " + m.Describe());
        Camera cam = Camera.main;
        Vector3 from = cam != null ? cam.transform.position : Vector3.zero;
        FlyerFlock best = null;
        float bestD = float.MaxValue;
        foreach (FlyerFlock f in m.Flocks)
        {
            float d = (f.Centre - from).sqrMagnitude;
            if (d < bestD) { bestD = d; best = f; }
        }
        SceneView sv = SceneView.lastActiveSceneView;
        if (best != null && sv != null)
        {
            sv.LookAt(best.Centre, Quaternion.LookRotation(best.Centre - from + Vector3.down * 5f), best.Config.formationSpread * 4f + 10f);
            sv.Repaint();
        }
    }

    [MenuItem("Tools/Claudius/Fauna/Scatter Flyers Near Player")]
    public static void ScatterNearPlayer()
    {
        if (!Application.isPlaying) return;
        var player = Object.FindFirstObjectByType<PlayerControllerCC>();
        Vector3 p = player != null ? player.transform.position : (Camera.main != null ? Camera.main.transform.position : Vector3.zero);
        FaunaAlarm.Raise(p, 200f);
    }
}
