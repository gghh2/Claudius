using System.Collections.Generic;
using System.IO;
using System.Linq;
using Claudius.EditorTools.Paths;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Claudius.EditorTools.Fauna
{
    /// <summary>
    /// The hamlet's beasts of burden (BACKLOG « Proto domestique »):
    ///   1. Build Prefab: variant « Protoceratops_Domestic » of the Protoceratops prefab
    ///      (Assets/Prefabs/Creatures/Domestic/, out of the folders read by the sketch baker and the
    ///      ecosystem builder), with <see cref="DomesticAnimal"/> and its pack gear under the « Spine »
    ///      bone: the leather saddle (LeatherSaddle.fbx, URP material made here) on the back, measured
    ///      on the Idle pose, and two baskets (« 3D model Pack Baskets ») hanging on the flanks.
    ///   2. Place Pen At La Grange: a pen (<see cref="DomesticPen"/>) on flat free ground near the hamlet
    ///      « grange », a low fence on three sides and a gate side facing the hamlet, and three beasts.
    ///      Re-runnable: an existing pen keeps its position (move it by hand, run again), its fence and
    ///      beasts are rebuilt. Game.unity is copied first to Library/ClaudiusDev/SceneBackups/; the open
    ///      scene is marked dirty, not saved.
    /// </summary>
    public static class DomesticProtoceratopsMenu
    {
        const string BasePrefab = "Assets/Prefabs/Creatures/Protoceratops.prefab";
        const string Folder = "Assets/Prefabs/Creatures/Domestic";
        const string VariantPath = Folder + "/Protoceratops_Domestic.prefab";
        const string SaddleFolder = "Assets/Models/Props/Rustic/Saddle/";
        const string SaddleFbx = SaddleFolder + "LeatherSaddle.fbx";
        const string SaddleMaterialPath = SaddleFolder + "LeatherSaddle.mat";
        const string BasketPrefab = "Assets/project/3D model Pack Baskets/Prefabs/dark/Basket_02_dark.prefab";
        const string FencePrefab = "Assets/Prefabs/Props/Rustic/Hamlet_LowFence2m.prefab";
        const string GearName = "PackGear";

        /// <summary>The saddle FBX comes from Blender with -Y forward, like the dinosaurs: turned to face +Z.</summary>
        const float SaddleYaw = 180f;
        /// <summary>The saddle's underside sits this far into the back (m): leather on skin, no gap.</summary>
        const float SaddleSink = 0.03f;
        const float BasketHeight = 0.34f;
        const float BasketMinOffset = 0.22f;
        const float BasketDrop = 0.06f;

        // Pen
        const string HamletId = "grange";
        const string PensRoot = "DomesticPens";
        const float PenRadius = 5.5f;
        const int SectionsPerSide = 5;
        const float SectionLength = 2.16f;
        const int BeastCount = 3;
        const float PenSearchMin = 18f, PenSearchMax = 46f;
        const float MaxSlope = 10f, MaxRise = 1.2f, WaterMargin = 0.3f;
        const float PathClearance = 4f, DoorClearance = 7f, HomeClearance = 8f, FireClearance = 12f;

        // ───────────────────────── Prefab ─────────────────────────

        [MenuItem("Tools/Claudius/Fauna/Domestic Protoceratops - Build Prefab")]
        public static void BuildPrefab()
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("[Domestic] Pas en Play."); return; }
            var basePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(BasePrefab);
            if (basePrefab == null) { Debug.LogError("[Domestic] Prefab absent : " + BasePrefab); return; }
            EnsureFolder(Folder);

            if (AssetDatabase.LoadAssetAtPath<GameObject>(VariantPath) == null)
            {
                // In a preview scene: the open scenes are not touched.
                var preview = EditorSceneManager.NewPreviewScene();
                try
                {
                    var instance = (GameObject)PrefabUtility.InstantiatePrefab(basePrefab, preview);
                    instance.name = Path.GetFileNameWithoutExtension(VariantPath);
                    PrefabUtility.SaveAsPrefabAsset(instance, VariantPath);   // an instance of a prefab saves as a variant
                }
                finally { EditorSceneManager.ClosePreviewScene(preview); }
            }

            Material saddleMaterial = BuildSaddleMaterial();
            Mesh saddleMesh = LoadSaddleMesh();
            var basket = AssetDatabase.LoadAssetAtPath<GameObject>(BasketPrefab);

            GameObject root = PrefabUtility.LoadPrefabContents(VariantPath);
            string report;
            try
            {
                if (root.GetComponent<DomesticAnimal>() == null) root.AddComponent<DomesticAnimal>();
                report = DressPackGear(root, saddleMesh, saddleMaterial, basket);
                PrefabUtility.SaveAsPrefabAsset(root, VariantPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            AssetDatabase.SaveAssets();
            Debug.Log("[Domestic] " + VariantPath + " : " + report);
        }

        static string DressPackGear(GameObject root, Mesh saddleMesh, Material saddleMaterial, GameObject basket)
        {
            // A pack gear already in the prefab was tuned by hand in the editor (2026-12-16): kept as is.
            // Delete PackGear from the prefab to have it rebuilt.
            if (root.GetComponentsInChildren<Transform>(true).Any(t => t.name == GearName))
                return "bât déjà présent (réglé à la main) : gardé tel quel";

            Transform spine = Bone(root.transform, "Spine");
            if (spine == null) return "! os « Spine » introuvable, aucun bât posé";
            PoseIdle(root);

            // Back line at the spine: highest skin point within ±12 cm of the spine (root space), and the
            // body's half width a little below it (the baskets hang outside it).
            Vector3 spineLocal = root.transform.InverseTransformPoint(spine.position);
            float top = float.MinValue, halfWidth = 0f;
            List<Vector3> skin = BakedVertices(root);
            foreach (Vector3 v in skin)
                if (Mathf.Abs(v.z - spineLocal.z) < 0.12f && Mathf.Abs(v.x) < 0.08f) top = Mathf.Max(top, v.y);
            if (top == float.MinValue) top = spineLocal.y + 0.2f;   // backlog estimate: ~0.2 m above the bone
            foreach (Vector3 v in skin)
                if (Mathf.Abs(v.z - spineLocal.z) < 0.15f && v.y > top - 0.4f) halfWidth = Mathf.Max(halfWidth, Mathf.Abs(v.x));

            var gear = new GameObject(GearName).transform;
            gear.SetParent(root.transform, false);
            gear.localPosition = new Vector3(0f, top - SaddleSink, spineLocal.z);
            gear.localRotation = Quaternion.identity;

            string saddleNote = "selle absente";
            if (saddleMesh != null)
            {
                var saddle = new GameObject("Saddle");
                saddle.transform.SetParent(gear, false);
                saddle.transform.localRotation = Quaternion.Euler(0f, SaddleYaw, 0f);
                saddle.AddComponent<MeshFilter>().sharedMesh = saddleMesh;
                var r = saddle.AddComponent<MeshRenderer>();
                r.sharedMaterial = saddleMaterial;
                r.shadowCastingMode = ShadowCastingMode.On;
                saddleNote = "selle";
            }

            int baskets = 0;
            float side = BasketMinOffset;
            if (basket != null)
            {
                for (int s = -1; s <= 1; s += 2)
                {
                    GameObject b = Object.Instantiate(basket, gear);   // plain copy (not a nested prefab), in the prefab's scene
                    b.transform.SetParent(null, false);   // measured unparented (stays in the prefab's preview scene)
                    b.name = s < 0 ? "Basket_L" : "Basket_R";
                    foreach (Collider c in b.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
                    foreach (Rigidbody rb in b.GetComponentsInChildren<Rigidbody>(true)) Object.DestroyImmediate(rb);
                    b.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    b.transform.localScale = Vector3.one;
                    Bounds bounds = RendererBounds(b);
                    float scale = bounds.size.y > 0.001f ? BasketHeight / bounds.size.y : 1f;
                    b.transform.localScale = Vector3.one * scale;
                    bounds = RendererBounds(b);
                    side = Mathf.Max(BasketMinOffset, halfWidth + bounds.extents.x * 0.85f);
                    b.transform.SetParent(gear, false);
                    // Bounds centre offset of the model (pivot at the base or the middle): hang it by its top.
                    Vector3 pivotToCentre = bounds.center;
                    b.transform.localPosition = new Vector3(s * side, -BasketDrop - bounds.extents.y, 0f) - pivotToCentre;
                    b.transform.localRotation = Quaternion.identity;
                    foreach (Renderer rr in b.GetComponentsInChildren<Renderer>(true)) rr.shadowCastingMode = ShadowCastingMode.On;
                    baskets++;
                }
            }
            // The gear rides the spine bone (follows the walk and the breathing).
            gear.SetParent(spine, true);
            return $"{saddleNote}, {baskets} panier(s) à ±{side:F2} m, dos à {top:F2} m (os Spine à {spineLocal.y:F2} m, demi-largeur {halfWidth:F2} m)";
        }

        static void PoseIdle(GameObject root)
        {
            Animator animator = root.GetComponentInChildren<Animator>();
            if (animator == null || animator.runtimeAnimatorController == null) return;
            AnimationClip idle = animator.runtimeAnimatorController.animationClips.FirstOrDefault(c => c != null && c.name == "Idle")
                              ?? animator.runtimeAnimatorController.animationClips.FirstOrDefault(c => c != null && c.name.Contains("Idle"));
            if (idle != null) idle.SampleAnimation(animator.gameObject, 0f);
        }

        /// <summary>Skin vertices of the posed body, in root space (one in four).</summary>
        static List<Vector3> BakedVertices(GameObject root)
        {
            var result = new List<Vector3>();
            var baked = new Mesh();
            var vertices = new List<Vector3>();
            foreach (SkinnedMeshRenderer s in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (s.sharedMesh == null) continue;
                s.BakeMesh(baked, true);
                baked.GetVertices(vertices);
                for (int i = 0; i < vertices.Count; i += 4)
                    result.Add(root.transform.InverseTransformPoint(s.transform.position + s.transform.rotation * vertices[i]));
            }
            Object.DestroyImmediate(baked);
            return result;
        }

        static Bounds RendererBounds(GameObject go)
        {
            Renderer[] rs = go.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0) return new Bounds(go.transform.position, Vector3.one * 0.3f);
            Bounds b = rs[0].bounds;
            foreach (Renderer r in rs) b.Encapsulate(r.bounds);
            return b;
        }

        static Mesh LoadSaddleMesh()
        {
            var imp = AssetImporter.GetAtPath(SaddleFbx) as ModelImporter;
            if (imp == null) { Debug.LogWarning("[Domestic] Selle absente : " + SaddleFbx); return null; }
            if (imp.materialImportMode != ModelImporterMaterialImportMode.None || imp.importAnimation || imp.animationType != ModelImporterAnimationType.None)
            {
                imp.materialImportMode = ModelImporterMaterialImportMode.None;
                imp.importAnimation = false;
                imp.animationType = ModelImporterAnimationType.None;
                imp.SaveAndReimport();
            }
            return AssetDatabase.LoadAllAssetsAtPath(SaddleFbx).OfType<Mesh>().FirstOrDefault();
        }

        static Material BuildSaddleMaterial()
        {
            SetTexture(SaddleFolder + "Textures/LeatherSaddle_Normal.png", t => t.textureType = TextureImporterType.NormalMap);
            SetTexture(SaddleFolder + "Textures/LeatherSaddle_MetallicSmoothness.png", t => t.sRGBTexture = false);
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            var m = AssetDatabase.LoadAssetAtPath<Material>(SaddleMaterialPath);
            if (m == null)
            {
                m = new Material(lit) { name = "LeatherSaddle" };
                AssetDatabase.CreateAsset(m, SaddleMaterialPath);
            }
            else if (m.shader != lit) m.shader = lit;
            var baseMap = AssetDatabase.LoadAssetAtPath<Texture2D>(SaddleFolder + "Textures/LeatherSaddle_BaseColor.png");
            var normal = AssetDatabase.LoadAssetAtPath<Texture2D>(SaddleFolder + "Textures/LeatherSaddle_Normal.png");
            var metal = AssetDatabase.LoadAssetAtPath<Texture2D>(SaddleFolder + "Textures/LeatherSaddle_MetallicSmoothness.png");
            m.SetTexture("_BaseMap", baseMap);
            m.SetTexture("_MainTex", baseMap);
            m.SetColor("_BaseColor", Color.white);
            m.SetTexture("_BumpMap", normal);
            m.SetTexture("_MetallicGlossMap", metal);
            m.SetFloat("_Metallic", 0f);
            m.SetFloat("_Smoothness", 0.5f);   // worn leather: the map's smoothness, halved
            m.SetFloat("_SmoothnessTextureChannel", 0f);
            if (normal != null) m.EnableKeyword("_NORMALMAP"); else m.DisableKeyword("_NORMALMAP");
            if (metal != null) m.EnableKeyword("_METALLICSPECGLOSSMAP"); else m.DisableKeyword("_METALLICSPECGLOSSMAP");
            EditorUtility.SetDirty(m);
            return m;
        }

        static void SetTexture(string path, System.Action<TextureImporter> edit)
        {
            var t = AssetImporter.GetAtPath(path) as TextureImporter;
            if (t == null) return;
            edit(t);
            t.maxTextureSize = 1024;
            t.SaveAndReimport();
        }

        // ───────────────────────── Pen ─────────────────────────

        [MenuItem("Tools/Claudius/World/Hameaux/Enclos des protocératops - placer (La Grange)", priority = 202)]
        public static void PlacePen()
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("[Domestic] Pas en Play."); return; }
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.name != "Game") { Debug.LogError("[Domestic] Ouvrir Game.unity d'abord (scène active : " + scene.name + ")."); return; }
            var beast = AssetDatabase.LoadAssetAtPath<GameObject>(VariantPath);
            if (beast == null) { Debug.LogError("[Domestic] Lancer d'abord « Domestic Protoceratops - Build Prefab »."); return; }
            var fence = AssetDatabase.LoadAssetAtPath<GameObject>(FencePrefab);
            NPCHamlet hamlet = Object.FindObjectsByType<NPCHamlet>(FindObjectsSortMode.None).FirstOrDefault(h => HamletStores.KeyOf(h) == HamletId);
            if (hamlet == null) { Debug.LogError("[Domestic] Hameau « " + HamletId + " » introuvable dans la scène."); return; }
            NavMeshDirtyZones.MarkHamlets("enclos des protocératops");
            BackupScene(scene.path);
            Physics.SyncTransforms();

            Vector3 village = hamlet.Campfire != null ? hamlet.Campfire.transform.position : hamlet.GatheringPoint;
            GameObject rootGo = GameObject.Find(PensRoot) ?? new GameObject(PensRoot);
            Transform existing = rootGo.transform.Find("Pen_" + HamletId);
            Transform pen;
            if (existing != null)
            {
                pen = existing;
                for (int i = pen.childCount - 1; i >= 0; i--) Object.DestroyImmediate(pen.GetChild(i).gameObject);
                Debug.Log($"[Domestic] Enclos existant gardé à {pen.position:F1} : clôture et bêtes refaites.");
            }
            else
            {
                if (!FindPenSpot(hamlet, village, out Vector3 spot, out Quaternion facing))
                {
                    Debug.LogError("[Domestic] Aucun terrain plat et libre trouvé près de La Grange : poser « Pen_grange » à la main puis relancer.");
                    if (rootGo.transform.childCount == 0) Object.DestroyImmediate(rootGo);
                    return;
                }
                pen = new GameObject("Pen_" + HamletId).transform;
                pen.SetParent(rootGo.transform, false);
                pen.SetPositionAndRotation(spot, facing);
                Debug.Log($"[Domestic] Enclos posé à {spot:F1}, à {Flat(spot - village):F0} m du feu de La Grange.");
            }

            DomesticPen penComponent = pen.GetComponent<DomesticPen>() ?? pen.gameObject.AddComponent<DomesticPen>();
            var so = new SerializedObject(penComponent);
            so.FindProperty("hamletZoneId").stringValue = HamletId;
            so.FindProperty("radius").floatValue = PenRadius;
            so.ApplyModifiedPropertiesWithoutUndo();

            int sections = fence != null ? BuildFence(pen, fence) : 0;
            int beasts = 0;
            Vector3[] spots = { new Vector3(-2f, 0f, -1.8f), new Vector3(2f, 0f, -0.6f), new Vector3(-0.3f, 0f, 1.8f) };
            for (int i = 0; i < BeastCount; i++)
            {
                Vector3 p = pen.TransformPoint(spots[i % spots.Length]);
                if (Ground(p, out float y)) p.y = y;
                var go = (GameObject)PrefabUtility.InstantiatePrefab(beast, pen);
                go.name = $"Protoceratops_Domestic_{i + 1}";
                go.transform.SetPositionAndRotation(p, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
                var animal = go.GetComponent<DomesticAnimal>();
                if (animal != null)
                {
                    var aso = new SerializedObject(animal);
                    aso.FindProperty("pen").objectReferenceValue = penComponent;
                    aso.FindProperty("hamletZoneId").stringValue = HamletId;
                    aso.ApplyModifiedPropertiesWithoutUndo();
                }
                beasts++;
            }
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log($"[Domestic] Enclos de La Grange : {sections} sections de clôture, {beasts} protocératops bâtés (scène non sauvée).");
        }

        static void BackupScene(string scenePath)
        {
            if (string.IsNullOrEmpty(scenePath) || !File.Exists(scenePath)) return;
            string dir = Path.Combine(Path.GetDirectoryName(Application.dataPath), "Library/ClaudiusDev/SceneBackups");
            Directory.CreateDirectory(dir);
            string target = Path.Combine(dir, $"Game_before_domestic_pen_{System.DateTime.Now:yyyyMMdd_HHmmss}.unity");
            File.Copy(scenePath, target, true);
            Debug.Log("[Domestic] Copie de la scène (version disque) : " + target);
        }

        /// <summary>Three closed sides, and the side facing the hamlet (+Z) with a gate in the middle.</summary>
        static int BuildFence(Transform pen, GameObject fence)
        {
            var group = new GameObject("Fence").transform;
            group.SetParent(pen, false);
            float half = SectionsPerSide * SectionLength * 0.5f;
            int placed = 0;
            for (int side = 0; side < 4; side++)
            {
                // 0: +Z (gate), 1: -Z, 2: +X, 3: -X
                Vector3 normal = side == 0 ? Vector3.forward : side == 1 ? Vector3.back : side == 2 ? Vector3.right : Vector3.left;
                Vector3 along = side < 2 ? Vector3.right : Vector3.forward;
                Quaternion local = side < 2 ? Quaternion.identity : Quaternion.Euler(0f, 90f, 0f);
                for (int i = 0; i < SectionsPerSide; i++)
                {
                    if (side == 0 && i > 0 && i < SectionsPerSide - 1) continue;   // the gate
                    Vector3 lp = normal * half + along * ((i - (SectionsPerSide - 1) * 0.5f) * SectionLength);
                    Vector3 p = pen.TransformPoint(lp);
                    if (!Ground(p, out float y)) continue;
                    p.y = y - 0.03f;
                    var go = (GameObject)PrefabUtility.InstantiatePrefab(fence, group);
                    go.transform.SetPositionAndRotation(p, pen.rotation * local);
                    placed++;
                }
            }
            return placed;
        }

        static bool FindPenSpot(NPCHamlet hamlet, Vector3 village, out Vector3 spot, out Quaternion facing)
        {
            float water = WorldReliefMenu.FindWaterLevel();
            var network = Object.FindFirstObjectByType<WorldPathNetwork>();
            CentrelineIndex trails = network != null
                ? new CentrelineIndex(new PathSectionSampler(network, PathDressingSettings.LoadOrCreate(), water))
                : null;
            var homes = Object.FindObjectsByType<NPCHome>(FindObjectsSortMode.None);
            var hamlets = Object.FindObjectsByType<NPCHamlet>(FindObjectsSortMode.None);
            float half = SectionsPerSide * SectionLength * 0.5f;
            for (float r = PenSearchMin; r <= PenSearchMax; r += 4f)
            {
                for (int a = 0; a < 24; a++)
                {
                    float yaw = a * 15f;
                    Vector3 c = village + Quaternion.Euler(0f, yaw, 0f) * Vector3.forward * r;
                    Vector3 toVillage = village - c;
                    toVillage.y = 0f;
                    Quaternion rot = Quaternion.LookRotation(toVillage.normalized, Vector3.up);   // gate (+Z) toward the hamlet
                    var pts = new List<Vector3> { c };
                    for (int k = 0; k < 4; k++)
                        pts.Add(c + rot * new Vector3(k % 2 == 0 ? -half : half, 0f, k < 2 ? -half : half));
                    float lo = float.MaxValue, hi = float.MinValue;
                    bool ok = true;
                    foreach (Vector3 p in pts)
                    {
                        if (!Ground(p, out float y) || y < water + WaterMargin || Slope(p) > MaxSlope) { ok = false; break; }
                        lo = Mathf.Min(lo, y); hi = Mathf.Max(hi, y);
                        if (trails != null && trails.Distance(p.x, p.z, PathClearance + 1f) < PathClearance) { ok = false; break; }
                        if (NearSettlement(p, homes, hamlets)) { ok = false; break; }
                    }
                    if (!ok || hi - lo > MaxRise) continue;
                    Ground(c, out float cy);
                    c.y = cy;
                    if (!Free(c, rot, half)) continue;
                    spot = c;
                    facing = rot;
                    return true;
                }
            }
            spot = Vector3.zero;
            facing = Quaternion.identity;
            return false;
        }

        static bool NearSettlement(Vector3 p, NPCHome[] homes, NPCHamlet[] hamlets)
        {
            foreach (NPCHome h in homes)
                if (h != null && (Flat(h.transform.position - p) < HomeClearance || Flat(h.Door - p) < DoorClearance)) return true;
            foreach (NPCHamlet hm in hamlets)
                if (hm.Campfire != null && Flat(hm.Campfire.transform.position - p) < FireClearance) return true;
            return false;
        }

        static bool Free(Vector3 c, Quaternion rot, float half)
        {
            var box = new Vector3(half + 0.5f, 1.2f, half + 0.5f);
            foreach (Collider col in Physics.OverlapBox(c + Vector3.up * 1.4f, box, rot, ~0, QueryTriggerInteraction.Ignore))
                if (!(col is TerrainCollider)) return false;
            return true;
        }

        static bool Ground(Vector3 p, out float y)
        {
            foreach (Terrain t in Terrain.activeTerrains)
            {
                Vector3 o = t.transform.position, s = t.terrainData.size;
                if (p.x >= o.x && p.x <= o.x + s.x && p.z >= o.z && p.z <= o.z + s.z) { y = t.SampleHeight(p) + o.y; return true; }
            }
            y = 0f;
            return false;
        }

        static float Slope(Vector3 p)
        {
            foreach (Terrain t in Terrain.activeTerrains)
            {
                Vector3 o = t.transform.position, s = t.terrainData.size;
                if (p.x >= o.x && p.x <= o.x + s.x && p.z >= o.z && p.z <= o.z + s.z)
                    return t.terrainData.GetSteepness((p.x - o.x) / s.x, (p.z - o.z) / s.z);
            }
            return 90f;
        }

        // ───────────────────────── Helpers ─────────────────────────

        static Transform Bone(Transform root, string name)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;
    }
}
