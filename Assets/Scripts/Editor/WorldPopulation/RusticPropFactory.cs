using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// Builds the rustic set-piece prefabs (de-sci-fi pass 3: poste de garde, grange, forge, herboristerie,
    /// guerisseur, grenier + small population props) from the Blender exports in
    /// Assets/Models/Props/Rustic/&lt;Asset&gt;/ (same pipeline as the settler huts: FBX _LOD0.._LOD2,
    /// baked BaseColor / Normal / optional Emission, LightPoint / WorkPoint empties).
    /// Colliders: LOD1 MeshCollider split at the eaves (roof = NoStandSurface), plus exact BoxColliders for
    /// walkable decks. New prefabs only: an existing prefab is left alone (scene overrides keep their fileIDs).
    /// </summary>
    public static class RusticPropFactory
    {
        public const string ModelFolder = "Assets/Models/Props/Rustic";
        public const string PrefabFolder = "Assets/Prefabs/Props/Rustic";

        struct Spec
        {
            public string Name; public float RoofFrom; public bool Emissive; public Color Glow; public float GlowIntensity;
            public float LightRange, LightIntensity;
            public bool NoCollider, NightLamp, Smoke, Seats;
            public Spec(string name, float roofFrom)
            {
                Name = name; RoofFrom = roofFrom; Emissive = false; Glow = Color.white; GlowIntensity = 0f; LightRange = 0f; LightIntensity = 0f;
                NoCollider = false; NightLamp = false; Smoke = false; Seats = false;
            }
        }

        static Spec[] Specs()
        {
            var forge = new Spec("Forge_Shelter", 2.3f) { Emissive = true, Glow = new Color(1f, 0.45f, 0.15f), GlowIntensity = 5f, LightRange = 7f, LightIntensity = 3f };
            var herb = new Spec("Herbalist_Workshop", 2.2f) { Emissive = true, Glow = new Color(0.45f, 1f, 0.75f), GlowIntensity = 2.5f, LightRange = 3.5f, LightIntensity = 0.8f };
            return new[]
            {
                new Spec("Poste_Pontoon", float.MaxValue), new Spec("Poste_Watchtower", 8.1f), new Spec("Grange_Barn", 2.3f),
                forge, herb, new Spec("Healer_Corner", 2.0f), new Spec("Granary_Raised", 2.5f),
                new Spec("Prop_Cart", float.MaxValue), new Spec("Prop_HayBales", float.MaxValue),
                new Spec("Prop_Firewood", float.MaxValue), new Spec("Prop_CratesSacks", float.MaxValue),
                // hamlet dressing (C01 / C02)
                new Spec("Hamlet_VegBed", float.MaxValue), new Spec("Hamlet_HideRack", float.MaxValue),
                new Spec("Hamlet_CookTripod", float.MaxValue) { Seats = true },
                new Spec("Hamlet_Palisade4m", float.MaxValue), new Spec("Hamlet_BarrelsBaskets", float.MaxValue),
                new Spec("Hamlet_LowFence2m", float.MaxValue),
                new Spec("Hamlet_Chimney", float.MaxValue) { Smoke = true },
                new Spec("Hamlet_WallLantern", float.MaxValue) { NoCollider = true, Emissive = true, Glow = new Color(1f, 0.72f, 0.42f), GlowIntensity = 6f, LightRange = 7f, LightIntensity = 2.5f, NightLamp = true },
                // carried by NPCs at night (NPCToolProps.lantern): no light of its own, NPCLanterns adds the pooled one
                new Spec("Hand_Lantern", float.MaxValue) { NoCollider = true, Emissive = true, Glow = new Color(1f, 0.72f, 0.42f), GlowIntensity = 6f },
                new Spec("MushroomTree_Giant", float.MaxValue),
                new Spec("GlowMushrooms", float.MaxValue) { NoCollider = true, Emissive = true, Glow = MushroomGlow, GlowIntensity = MushroomGlowIntensity },
            };
        }

        public static string PrefabPath(string asset) => PrefabFolder + "/" + asset + ".prefab";

        [MenuItem("Tools/Claudius/World/Rustic props - Build missing prefabs", priority = 40)]
        public static void BuildMissing()
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("[Rustic] Not in Play mode."); return; }
            if (!AssetDatabase.IsValidFolder("Assets/Prefabs/Props")) AssetDatabase.CreateFolder("Assets/Prefabs", "Props");
            if (!AssetDatabase.IsValidFolder(PrefabFolder)) AssetDatabase.CreateFolder("Assets/Prefabs/Props", "Rustic");
            foreach (Spec spec in Specs())
            {
                if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath(spec.Name)) != null) continue;
                Build(spec);
            }
            AssetDatabase.SaveAssets();
        }

        // The barn became the communal hall (open doorway, plank floor): rebuilds its prefab alone from the
        // re-exported model, at the same path, so the scene instance keeps its reference.
        [MenuItem("Tools/Claudius/World/Rustic props - Rebuild barn prefab (open interior)", priority = 40)]
        public static void RebuildBarn()
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("[Rustic] Not in Play mode."); return; }
            foreach (Spec spec in Specs())
                if (spec.Name == "Grange_Barn") Build(spec);
        }

        static void Build(Spec spec)
        {
            string asset = spec.Name;
            string dir = ModelFolder + "/" + asset;
            string fbx = dir + "/" + asset + ".fbx";
            var importer = AssetImporter.GetAtPath(fbx) as ModelImporter;
            if (importer == null) { Debug.LogError("[Rustic] Missing model " + fbx); return; }
            if (importer.materialImportMode != ModelImporterMaterialImportMode.None)
            {
                importer.materialImportMode = ModelImporterMaterialImportMode.None;
                importer.SaveAndReimport();
            }
            SettlerPrefabFactory.SetNormalMap(dir + "/Textures/" + asset + "_Normal.png");
            Material mat = SettlerPrefabFactory.BuildMaterial(asset, dir, spec.Emissive, spec.Glow, spec.GlowIntensity);

            var model = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
            var root = new GameObject(asset);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(model, root.transform);
            instance.name = "Model";
            foreach (Renderer r in instance.GetComponentsInChildren<Renderer>(true))
            {
                r.sharedMaterial = mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            }
            SettlerPrefabFactory.SetupLods(instance);

            Transform lod1 = SettlerPrefabFactory.FindChild(instance.transform, asset + "_LOD1");
            var mf = lod1 != null ? lod1.GetComponent<MeshFilter>() : null;
            if (spec.NoCollider) { }
            else if (AddPrimitiveColliders(root, instance.transform, asset)) { }
            else if (mf != null)
                SettlerPrefabFactory.AddSplitColliders(lod1, mf.sharedMesh, instance.transform, spec.RoofFrom,
                                                       dir + "/" + asset + "_Collision.asset", asset);
            else Debug.LogWarning("[Rustic] No LOD1 mesh for the collider of " + asset);

            if (asset == "Poste_Pontoon") AddPontoonWalkway(root);
            if (asset == "Grange_Barn") AddBarnLeanToBlock(root);
            if (asset == "GlowMushrooms") AddGlowPool(root, instance);
            if (spec.LightRange > 0f) AddLight(root, instance, spec);
            if (spec.Smoke) AddSmoke(root, instance);
            if (spec.Seats) AddSeats(root, instance);

            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath(asset));
            Object.DestroyImmediate(root);
            Debug.Log("[Rustic] Prefab " + PrefabPath(asset));
        }

        // ------------------------------------------------------------------ NPC-safe colliders
        // A one-piece non-convex MeshCollider on small props is read as ground by GroundSnap: any sloped
        // thin part (tripod legs, bean stakes, A-frame legs, cart shafts) below StepUp (1.5 m) lifts an NPC
        // onto it (NPCs seated 1.5 m above the fire, one pushed under the terrain). These props get simple
        // primitives instead (child "Colliders"): solid masses only, nothing on legs, stakes and shafts.
        // Coordinates are prefab-root space (Blender (x, y, z) = Unity (-x, z, -y)), from the Blender builders.
        static readonly string[] PrimitiveColliderAssets =
        {
            "Hamlet_CookTripod", "Hamlet_VegBed", "Hamlet_HideRack", "Hamlet_Palisade4m", "Hamlet_BarrelsBaskets",
            "Hamlet_Chimney", "Prop_Cart", "Prop_HayBales", "Prop_Firewood", "Prop_CratesSacks", "Hamlet_LowFence2m",
        };

        static bool AddPrimitiveColliders(GameObject root, Transform model, string asset)
        {
            if (System.Array.IndexOf(PrimitiveColliderAssets, asset) < 0) return false;
            var holder = new GameObject("Colliders").transform;
            holder.SetParent(root.transform, false);
            switch (asset)
            {
                case "Hamlet_CookTripod":
                    // Low box over the hearth (keeps feet out of the fire); legs, pot and hook: nothing.
                    Box(holder, "Hearth", new Vector3(0f, 0.15f, 0f), new Vector3(1.4f, 0.3f, 1.4f));
                    // One capsule per stump (top = its Seat_Stump point, on the axis), one along the log bench.
                    var bench = new System.Collections.Generic.List<Vector3>();
                    foreach (Transform t in model.GetComponentsInChildren<Transform>(true))
                    {
                        if (!t.name.StartsWith("SeatPoint")) continue;
                        Vector3 p = root.transform.InverseTransformPoint(t.position);
                        if (t.name.EndsWith("_a") || t.name.EndsWith("_b")) { bench.Add(p); continue; }
                        Capsule(holder, "Stump_" + t.name.Substring("SeatPoint_".Length),
                                new Vector3(p.x, (p.y - 0.1f) * 0.5f, p.z), Vector3.up, 0.25f, p.y + 0.1f);
                    }
                    if (bench.Count == 2)
                    {
                        Vector3 axis = bench[1] - bench[0]; axis.y = 0f;
                        Vector3 mid = (bench[0] + bench[1]) * 0.5f;
                        // log: radius 0.2, 1.4 m long, axis 0.2 m up; seats sit on its top (0.4)
                        Capsule(holder, "LogBench", new Vector3(mid.x, mid.y - 0.2f, mid.z), axis, 0.2f, 1.4f);
                    }
                    break;
                case "Hamlet_VegBed":           // the planked bed only, not the bean stakes
                    Box(holder, "Bed", new Vector3(0f, 0.2f, 0f), new Vector3(2.7f, 0.4f, 1.2f));
                    break;
                case "Hamlet_HideRack":         // two upright A-frame slabs + the hanging hides, basket
                    Box(holder, "FrameL", new Vector3(-1.3f, 1.05f, 0f), new Vector3(0.12f, 2.1f, 1.3f));
                    Box(holder, "FrameR", new Vector3(1.3f, 1.05f, 0f), new Vector3(0.12f, 2.1f, 1.3f));
                    Box(holder, "Hides", new Vector3(0f, 1.4f, -0.05f), new Vector3(2.5f, 1.3f, 0.08f));
                    Box(holder, "Basket", new Vector3(-1f, 0.175f, 0.6f), new Vector3(0.55f, 0.35f, 0.55f));
                    break;
                case "Hamlet_Palisade4m":
                    Box(holder, "Wall", new Vector3(0f, 1.3f, -0.05f), new Vector3(4.1f, 2.8f, 0.42f));
                    break;
                case "Hamlet_LowFence2m":       // rails and posts as one thin wall, 1 m high (stepped over by nothing)
                    Box(holder, "Fence", new Vector3(0.02f, 0.52f, 0.04f), new Vector3(2.16f, 1.05f, 0.2f));
                    break;
                case "Hamlet_BarrelsBaskets":
                    Box(holder, "Barrel", new Vector3(0f, 0.45f, 0f), new Vector3(0.6f, 0.9f, 0.6f));
                    Box(holder, "WaterBarrel", new Vector3(-0.65f, 0.4f, -0.1f), new Vector3(0.54f, 0.8f, 0.54f));
                    Box(holder, "Basket1", new Vector3(0.6f, 0.21f, 0.2f), new Vector3(0.5f, 0.42f, 0.5f));
                    Box(holder, "Basket2", new Vector3(0.55f, 0.16f, -0.35f), new Vector3(0.4f, 0.32f, 0.4f));
                    Box(holder, "Basket3", new Vector3(-0.25f, 0.18f, 0.55f), new Vector3(0.44f, 0.36f, 0.44f));
                    break;
                case "Hamlet_Chimney":
                    Box(holder, "Stack", new Vector3(0f, 2.75f, 0f), new Vector3(0.95f, 5.5f, 0.95f));
                    break;
                case "Prop_Cart":               // bed + wheels as one block; shafts on the ground: nothing
                    Box(holder, "Body", new Vector3(0f, 0.65f, 0f), new Vector3(2.45f, 1.3f, 1.8f));
                    break;
                case "Prop_HayBales":
                    Box(holder, "Bales", new Vector3(0f, 0.24f, -0.325f), new Vector3(3.1f, 0.48f, 1.25f));
                    Box(holder, "TopBale", new Vector3(-0.5f, 0.71f, -0.3f), new Vector3(0.5f, 0.48f, 1.0f));
                    break;
                case "Prop_Firewood":
                    Box(holder, "Stack", new Vector3(0f, 0.61f, 0f), new Vector3(2.1f, 1.22f, 0.62f));
                    Box(holder, "Block", new Vector3(1.3f, 0.3f, -0.5f), new Vector3(0.45f, 0.6f, 0.45f));
                    break;
                case "Prop_CratesSacks":
                    Box(holder, "Crate1", new Vector3(0f, 0.35f, 0f), new Vector3(0.75f, 0.7f, 0.75f));
                    Box(holder, "Crate2", new Vector3(-0.8f, 0.3f, -0.05f), new Vector3(0.65f, 0.6f, 0.65f));
                    Box(holder, "Crate3", new Vector3(-0.35f, 0.975f, 0f), new Vector3(0.6f, 0.55f, 0.6f));
                    Box(holder, "Barrel", new Vector3(0.8f, 0.46f, -0.3f), new Vector3(0.64f, 0.92f, 0.64f));
                    Box(holder, "Sacks", new Vector3(-0.3f, 0.3f, 0.775f), new Vector3(1.7f, 0.6f, 0.55f));
                    break;
            }
            return true;
        }

        static void Box(Transform parent, string name, Vector3 center, Vector3 size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var b = go.AddComponent<BoxCollider>();
            b.center = center;
            b.size = size;
        }

        // Capsule centred at 'center', axis along 'axis', total length 'height' (caps included).
        static void Capsule(Transform parent, string name, Vector3 center, Vector3 axis, float radius, float height)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = center;
            if (axis.sqrMagnitude > 1e-6f) go.transform.localRotation = Quaternion.FromToRotation(Vector3.up, axis.normalized);
            var c = go.AddComponent<CapsuleCollider>();
            c.direction = 1;
            c.radius = radius;
            c.height = Mathf.Max(height, radius * 2f);
        }

        /// <summary>
        /// Existing prefabs: swaps the one-piece MeshCollider for the primitives above, in place (prefab
        /// contents edited and saved; scene instances keep their fileIDs). Seat_* markers are untouched.
        /// </summary>
        [MenuItem("Tools/Claudius/World/Rustic props - NPC-safe colliders (existing prefabs)", priority = 41)]
        public static void RebuildPrimitiveColliders()
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("[Rustic] Not in Play mode."); return; }
            int done = 0;
            foreach (string asset in PrimitiveColliderAssets)
            {
                string path = PrefabPath(asset);
                if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null) continue;
                GameObject root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    Transform model = root.transform.Find("Model");
                    if (model == null) { Debug.LogWarning("[Rustic] No Model child in " + path); continue; }
                    int removed = 0;
                    foreach (MeshCollider mc in model.GetComponentsInChildren<MeshCollider>(true))
                    {
                        GameObject go = mc.gameObject;
                        Object.DestroyImmediate(mc);
                        if (go.name == "RoofCollider" && go.GetComponents<Component>().Length <= 2) Object.DestroyImmediate(go);
                        removed++;
                    }
                    Transform old = root.transform.Find("Colliders");
                    if (old != null) Object.DestroyImmediate(old.gameObject);
                    AddPrimitiveColliders(root, model, asset);
                    PrefabUtility.SaveAsPrefabAsset(root, path);
                    AssetDatabase.DeleteAsset(ModelFolder + "/" + asset + "/" + asset + "_Collision.asset");
                    Debug.LogFormat("[Rustic] {0}: {1} MeshCollider(s) -> primitives", asset, removed);
                    done++;
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[Rustic] NPC-safe colliders on " + done + " prefab(s).");
        }

        // Exact walkable surfaces (the decimated LOD1 planks are uneven): deck 14 x 9 m, top 3 m above the
        // pivot, and the 28 deg plank ramp on the -X side (Unity) down to 1.6 m.
        static void AddPontoonWalkway(GameObject root)
        {
            var deck = new GameObject("DeckCollider");
            deck.transform.SetParent(root.transform, false);
            var box = deck.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, 2.965f, 0f);
            box.size = new Vector3(14.1f, 0.07f, 9.1f);

            var ramp = new GameObject("RampCollider");
            ramp.transform.SetParent(root.transform, false);
            ramp.transform.localPosition = new Vector3(-8.45f, 2.23f, 0f);
            ramp.transform.localRotation = Quaternion.Euler(0f, 0f, 28.3f);
            var rbox = ramp.AddComponent<BoxCollider>();
            rbox.size = new Vector3(2.95f, 0.06f, 2.0f);
        }

        // ------------------------------------------------------------------ glowing mushrooms
        // Bioluminescent clumps (C01): blue-teal caps with a soft glow (emission mask 0.6 on the cap flesh,
        // 0.12 on the gills, 0 on the stems), and a faint additive pool of light on the ground (no real light:
        // 70+ clumps). The first version (pale cream caps, mask 1 on the whole cap, x1.6) read as flat white blobs.
        static readonly Color MushroomGlow = new Color(0.15f, 0.55f, 1f);
        const float MushroomGlowIntensity = 1.1f;
        const string PoolTexturePath = ModelFolder + "/GlowMushrooms/Textures/GlowMushrooms_Pool.png";
        const string PoolMaterialPath = ModelFolder + "/GlowMushrooms/GlowMushrooms_Pool.mat";

        static void AddGlowPool(GameObject root, GameObject instance)
        {
            var lodGroup = instance.GetComponentInChildren<LODGroup>();
            var go = new GameObject("GlowPool");
            go.transform.SetParent(lodGroup != null ? lodGroup.transform : root.transform, false);   // LOD renderers live under their group
            go.transform.SetPositionAndRotation(root.transform.TransformPoint(new Vector3(0f, 0.15f, 0f)),
                                                root.transform.rotation * Quaternion.Euler(90f, 0f, 0f));
            go.transform.localScale = Vector3.one * 1.7f;
            go.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = PoolMaterial();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            // drawn with the clump: part of LOD0 (the instanced PathPropRenderer draws LOD0 renderers only)
            if (lodGroup == null) return;
            LOD[] lods = lodGroup.GetLODs();
            var r0 = new System.Collections.Generic.List<Renderer>(lods[0].renderers) { mr };
            lods[0].renderers = r0.ToArray();
            lodGroup.SetLODs(lods);
        }

        static Material PoolMaterial()
        {
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(PoolTexturePath);
            if (tex == null)
            {
                const int n = 64;
                var t = new Texture2D(n, n, TextureFormat.RGBA32, false);
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        float d = new Vector2(x + 0.5f - n * 0.5f, y + 0.5f - n * 0.5f).magnitude / (n * 0.5f);
                        float a = Mathf.Clamp01(1f - d); a = a * a * (3f - 2f * a); a *= a;
                        t.SetPixel(x, y, new Color(a, a, a, a));
                    }
                System.IO.File.WriteAllBytes(PoolTexturePath, t.EncodeToPNG());
                Object.DestroyImmediate(t);
                AssetDatabase.ImportAsset(PoolTexturePath);
                tex = AssetDatabase.LoadAssetAtPath<Texture2D>(PoolTexturePath);
            }
            var mat = AssetDatabase.LoadAssetAtPath<Material>(PoolMaterialPath);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
                AssetDatabase.CreateAsset(mat, PoolMaterialPath);
            }
            mat.SetTexture("_BaseMap", tex);
            mat.SetColor("_BaseColor", new Color(0.08f, 0.3f, 0.65f, 1f));     // additive: faint blue on the ground (0.15 m up: clears uneven ground)
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 2f);                                          // additive
            mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
            mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
            mat.SetFloat("_ZWrite", 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        /// <summary>Existing GlowMushrooms prefab: new material values and the ground pool, in place.</summary>
        [MenuItem("Tools/Claudius/World/Rustic props - Glow mushrooms refresh", priority = 42)]
        public static void RefreshGlowMushrooms()
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("[Rustic] Not in Play mode."); return; }
            const string asset = "GlowMushrooms";
            string dir = ModelFolder + "/" + asset;
            AssetDatabase.ImportAsset(dir + "/" + asset + ".fbx", ImportAssetOptions.ForceUpdate);
            SettlerPrefabFactory.SetNormalMap(dir + "/Textures/" + asset + "_Normal.png");
            SettlerPrefabFactory.BuildMaterial(asset, dir, true, MushroomGlow, MushroomGlowIntensity);
            string path = PrefabPath(asset);
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                    if (t != null && t.name == "GlowPool") Object.DestroyImmediate(t.gameObject);
                Transform model = root.transform.Find("Model");
                if (model != null)
                {
                    LODGroup lg = model.GetComponentInChildren<LODGroup>();
                    if (lg != null)
                    {
                        LOD[] lods = lg.GetLODs();
                        for (int i = 0; i < lods.Length; i++) lods[i].renderers = System.Array.FindAll(lods[i].renderers, r => r != null);
                        lg.SetLODs(lods);
                    }
                    AddGlowPool(root, model.gameObject);
                }
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            AssetDatabase.SaveAssets();
            Debug.Log("[Rustic] GlowMushrooms refreshed (material + ground pool).");
        }

        // BUG-20261214-093047: the player got wedged between the rear lean-to posts, crates and wall of the
        // decimated LOD1 MeshCollider. One flat box closes the lean-to (prefab space, wall to post line).
        static void AddBarnLeanToBlock(GameObject root)
        {
            var go = new GameObject("LeanToBlock");
            go.transform.SetParent(root.transform, false);
            var box = go.AddComponent<BoxCollider>();
            box.center = new Vector3(-5.75f, 1.2f, 2.85f);   // out to the eave drip line: under the low eave the CC step pass jams
            box.size = new Vector3(3.3f, 2.4f, 10.1f);
        }

        static void AddLight(GameObject root, GameObject instance, Spec spec)
        {
            Transform point = SettlerPrefabFactory.FindChild(instance.transform, "LightPoint");
            var lightGo = new GameObject("Light");
            lightGo.transform.SetParent(root.transform, false);
            lightGo.transform.position = point != null ? point.position : new Vector3(0f, 1.2f, 0f);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = spec.Glow;
            light.range = spec.LightRange;
            light.intensity = spec.LightIntensity;
            light.shadows = LightShadows.None;
            if (!spec.NightLamp) return;
            // Door lanterns (C02): on at night only, real light only within 35 m of the camera.
            var night = root.AddComponent<NightLight>();
            var so = new SerializedObject(night);
            so.FindProperty("maxCameraDistance").floatValue = 35f;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // Chimney smoke: the campfire smoke system only (thin, slow), at the SmokePoint empty.
        static void AddSmoke(GameObject root, GameObject instance)
        {
            Transform point = SettlerPrefabFactory.FindChild(instance.transform, "SmokePoint");
            Vector3 top = point != null ? root.transform.InverseTransformPoint(point.position) : new Vector3(0f, 5.6f, 0f);
            var style = new FireVfxFactory.Style { Scale = 0.7f, Rate = 0.5f, SmokeLifetime = 1.5f, WorldRise = 0.35f };
            FireVfxFactory.Fire fire = FireVfxFactory.Build(root.transform, top - new Vector3(0f, 0.63f, 0f), style);
            Object.DestroyImmediate(fire.Flames.gameObject);
            Object.DestroyImmediate(fire.Embers.gameObject);
            fire.Smoke.gameObject.name = "ChimneySmoke";
        }

        // Evening vigil seats (for FireSeat): "Seat_Stump_NN" at the centre of each stump top / log-bench place,
        // "Seat_Ground_NN" on the ground between them; +Z faces the fire (the prefab pivot = fire centre).
        static void AddSeats(GameObject root, GameObject instance)
        {
            int n = 0;
            var angles = new System.Collections.Generic.List<float>();
            foreach (Transform t in instance.GetComponentsInChildren<Transform>(true))
            {
                if (!t.name.StartsWith("SeatPoint")) continue;
                Vector3 p = root.transform.InverseTransformPoint(t.position);
                AddSeat(root, "Seat_Stump_" + (++n).ToString("00"), p);
                angles.Add(Mathf.Atan2(p.x, p.z));
            }
            angles.Sort();
            int g = 0;
            for (int i = 0; i < angles.Count && g < 3; i++)
            {
                float a0 = angles[i], a1 = i + 1 < angles.Count ? angles[i + 1] : angles[0] + 2f * Mathf.PI;
                if (a1 - a0 < 1.4f) continue;                       // room for someone on the ground in between
                float a = (a0 + a1) * 0.5f;
                AddSeat(root, "Seat_Ground_" + (++g).ToString("00"), new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * 1.5f);
            }
            n += g;
            Debug.Log("[Rustic] Hamlet_CookTripod: " + n + " Seat_* points");
        }

        static void AddSeat(GameObject root, string name, Vector3 p)
        {
            var seat = new GameObject(name);
            seat.transform.SetParent(root.transform, false);
            seat.transform.localPosition = p;
            Vector3 toFire = new Vector3(-p.x, 0f, -p.z);
            if (toFire.sqrMagnitude > 1e-4f) seat.transform.localRotation = Quaternion.LookRotation(toFire.normalized, Vector3.up);
        }
    }
}
