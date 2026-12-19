using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static Claudius.EditorTools.WorldPopulation.PackModels;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// props_swap (user request 2026-12-16, vitrine): the barrels, crates, baskets, sacks and wheels we made in
    /// Blender give way to the pack models, inside our prefabs, so every placement (scene, hamlet dressing,
    /// roadside vignettes) follows.
    ///   - Hamlet_BarrelsBaskets, Prop_CratesSacks: their « Model » is rebuilt from pack meshes (same layout,
    ///     barrel 0.9 m), one box collider per piece under « Colliders » (names kept: HamletStoresDisplay
    ///     scales « Model » and switches « Colliders »). Other children (points) are kept.
    ///   - Prop_Cart: the re-exported model has no wheels and an empty bed (props_blender); two Easy3D wheels on the
    ///     axle ends, the bed filled with sacks, Ata Khani crates and baskets. Prop_Cart_Empty (wheels only) is made
    ///     beside it, and the overturned carts of the path sets are pointed at it (a load would hang out of a cart
    ///     on its side).
    ///   - Forge_Shelter (quench barrel), Granary_Raised (stores outside and inside the opened door), Poste_Pontoon
    ///     (barrel, crates, rope coil, the fisher's baskets): the re-exported models lost those pieces; pack pieces
    ///     stand at the same spots, and the split collision is rebuilt from the new LOD 1 (no invisible barrel).
    /// Pieces of a prefab with a LOD group are added to its LOD 0 and 1 (PathPropRenderer draws LOD 0 only).
    /// Re-runnable: the pieces made by a previous run are removed first. Prefab assets only: the scene is not
    /// touched (except the path sets' tipped carts, data).
    /// </summary>
    public static class PackPropSwap
    {
        const string PackPropsNode = "PackProps", PackCollidersNode = "PackColliders";

        public class Piece
        {
            public string name; public string[] models; public Vector3 at; public Vector3 euler;
            public Fit fit; public float h, w;
            public bool collider = true;
            public string onTopOf;           // stands on the top of that piece (its height read from the built piece)
            public Vector3 axle;             // non-zero: the model's thin side laid along this axis (a wheel)
            public bool water;               // a dark water disc near the top (open barrel)

            public Piece(string name, float x, float y, float z, float yaw, Fit fit, float h, float w, params string[] models)
            { this.name = name; at = new Vector3(x, y, z); euler = new Vector3(0f, yaw, 0f); this.fit = fit; this.h = h; this.w = w; this.models = models; }
            public Piece On(string piece) { onTopOf = piece; return this; }
            public Piece NoCollider() { collider = false; return this; }
            public Piece Axle(Vector3 axis, float spin) { axle = axis; euler = new Vector3(0f, 0f, spin); return this; }
            public Piece Water() { water = true; return this; }
        }

        static Piece P(string name, float x, float z, float yaw, Fit fit, float h, float w, params string[] models)
            => new Piece(name, x, 0f, z, yaw, fit, h, w, models);
        static Piece P(string name, float x, float y, float z, float yaw, Fit fit, float h, float w, params string[] models)
            => new Piece(name, x, y, z, yaw, fit, h, w, models);

        // ---------------------------------------------------------------- layouts (prefab space, Unity axes)
        // Blender (x, y, z) = Unity (-x, z, -y): the spots below are those of the Blender pieces they replace.

        // Food corner against a house wall (footprint ~1.9 x 1.3 m, placer half (0.8, 0.45, 0.45)).
        static readonly Piece[] BarrelsBaskets =
        {
            P("Barrel", 0f, 0f, 0f, Fit.Stretch, 0.9f, 0.62f, AtaKhaniDir + "Barrel_B_01.prefab", Crates + "Prefab_BigBarrel_color01.prefab"),
            P("WaterBarrel", -0.66f, -0.1f, 40f, Fit.Stretch, 0.8f, 0.56f, AtaKhaniDir + "Barrel_B_02.prefab", Crates + "Prefab_SmallBarrel_color01.prefab"),
            P("Basket1", 0.62f, 0.2f, 15f, Fit.Uniform, 0.42f, 0.5f, Baskets + "light/Basket_02_light.prefab"),
            P("Basket2", 0.58f, -0.36f, -30f, Fit.Uniform, 0.3f, 0.42f, Baskets + "dark/Basket_01_dark.prefab"),
            P("Basket3", -0.25f, 0.56f, 70f, Fit.Uniform, 0.36f, 0.44f, Baskets + "light/Basket_03_light.prefab"),
        };

        // Stack of crates, a barrel and sacks (footprint ~2.3 x 1.6 m).
        static readonly Piece[] CratesSacks =
        {
            P("Crate1", 0f, 0f, 6f, Fit.Uniform, 0.7f, 0.75f, AtaKhaniDir + "Box_A_01.prefab", Crates + "Prefab_SmallCrate01_color01.prefab"),
            P("Crate2", -0.82f, -0.05f, -9f, Fit.Uniform, 0.6f, 0.66f, AtaKhaniDir + "Box_A_02.prefab", Crates + "Prefab_SmallCrate02_color01.prefab"),
            P("Crate3", 0.02f, 0f, 0.02f, 31f, Fit.Uniform, 0.45f, 0.5f, AtaKhaniDir + "Box_A_01.prefab", Crates + "Prefab_SmallCrate02_color01.prefab").On("Crate1"),
            P("Barrel", 0.8f, -0.3f, 0f, Fit.Stretch, 0.92f, 0.64f, AtaKhaniDir + "Barrel_B_01.prefab", Crates + "Prefab_BigBarrel_color01.prefab"),
            P("Sack1", -0.3f, 0.76f, 20f, Fit.Uniform, 0.62f, 0f, Sack),
            P("Sack2", -0.86f, 0.8f, -35f, Fit.Uniform, 0.56f, 0f, Sack),
            P("Sack3", 0.26f, 0.8f, 80f, Fit.Uniform, 0.58f, 0f, Sack),
        };

        // Cart: bed floor top at 0.835, inside x -1.15..1.15, z -0.6..0.6; axle at (-0.2, 0.55), wheels at z +-0.78.
        const float CartFloor = 0.835f;
        static readonly Piece[] CartWheels =
        {
            P("Wheel_L", -0.2f, 0.78f, 0f, Fit.Longest, 1.12f, 0f, Wheel).Axle(Vector3.forward, 17f).NoCollider(),
            P("Wheel_R", -0.2f, -0.78f, 0f, Fit.Longest, 1.12f, 0f, Wheel).Axle(Vector3.forward, -41f).NoCollider(),
        };
        static readonly Piece[] CartLoad =
        {
            P("Sack1", -0.8f, CartFloor, -0.3f, 10f, Fit.Uniform, 0.5f, 0.45f, Sack).NoCollider(),
            P("Sack2", -0.78f, CartFloor, 0.27f, -40f, Fit.Uniform, 0.48f, 0.45f, Sack).NoCollider(),
            P("Sack3", -0.3f, CartFloor, 0.3f, 65f, Fit.Uniform, 0.46f, 0.42f, Sack).NoCollider(),
            P("Crate1", 0.55f, CartFloor, -0.22f, 4f, Fit.Uniform, 0.5f, 0.55f, AtaKhaniDir + "Box_A_01.prefab", Crates + "Prefab_SmallCrate01_color01.prefab").NoCollider(),
            P("Crate2", 0.56f, 0f, -0.2f, -12f, Fit.Uniform, 0.36f, 0.42f, AtaKhaniDir + "Box_A_02.prefab", Crates + "Prefab_SmallCrate02_color01.prefab").On("Crate1").NoCollider(),
            P("Basket1", 0.62f, CartFloor, 0.33f, 25f, Fit.Uniform, 0.34f, 0.46f, Baskets + "light/Basket_02_light.prefab").NoCollider(),
            P("Basket2", -0.25f, CartFloor, -0.27f, -15f, Fit.Uniform, 0.3f, 0.4f, Baskets + "dark/Basket_01_dark.prefab").NoCollider(),
        };

        // Forge: quench barrel at Blender (2.2, -1.2).
        static readonly Piece[] Forge =
        {
            P("QuenchBarrel", -2.2f, 1.2f, 25f, Fit.Stretch, 0.85f, 0.64f, Rpg + "Barel2Open.prefab", AtaKhaniDir + "Barrel_B_02.prefab").Water(),
        };

        // Granary: stores at the foot (Blender sacks, crates, barrel) and inside, seen through the opened door
        // (floor top 1.13, inside x -1.7..1.7, z -1.2..1.2; doorway x -0.4..0.4 at z 1.3 kept clear).
        const float GranaryFloor = 1.13f;
        static readonly Piece[] Granary =
        {
            P("Sack1", -0.9f, 1.9f, 15f, Fit.Uniform, 0.62f, 0f, Sack),
            P("Sack2", -1.38f, 2.15f, -30f, Fit.Uniform, 0.56f, 0f, Sack),
            P("Sack3", -1.15f, 1.5f, 60f, Fit.Uniform, 0.6f, 0f, Sack),
            P("Sack4", 1.05f, 1.75f, -10f, Fit.Uniform, 0.58f, 0f, Sack),
            P("Crate1", 1.6f, 2.3f, 17f, Fit.Uniform, 0.6f, 0.65f, AtaKhaniDir + "Box_A_01.prefab", Crates + "Prefab_SmallCrate01_color01.prefab"),
            P("Crate2", 1.55f, 0f, 2.3f, 6f, Fit.Uniform, 0.45f, 0.5f, AtaKhaniDir + "Box_A_02.prefab", Crates + "Prefab_SmallCrate02_color01.prefab").On("Crate1"),
            P("Barrel", -2.6f, 0.8f, 0f, Fit.Stretch, 0.85f, 0.6f, AtaKhaniDir + "Barrel_B_01.prefab", Crates + "Prefab_BigBarrel_color01.prefab"),
            P("In_Sack1", 1.0f, GranaryFloor, 0.5f, 30f, Fit.Uniform, 0.6f, 0f, Sack),
            P("In_Sack2", 1.25f, GranaryFloor, -0.45f, -20f, Fit.Uniform, 0.58f, 0f, Sack),
            P("In_Sack3", -1.15f, GranaryFloor, -0.55f, 75f, Fit.Uniform, 0.6f, 0f, Sack),
            P("In_Crate", -1.1f, GranaryFloor, 0.55f, 8f, Fit.Uniform, 0.55f, 0.6f, AtaKhaniDir + "Box_A_02.prefab", Crates + "Prefab_SmallCrate01_color01.prefab"),
            P("In_Basket", 0.15f, GranaryFloor, -0.85f, 0f, Fit.Uniform, 0.4f, 0.5f, Baskets + "light/Basket_03_light.prefab"),
        };

        // Pontoon (deck top 2.97; ramp on -X, z -1..1; fishing posts at the +X end, z +-0.7): barrel and crates on the
        // ramp-side corner, rope coil, two baskets behind the fishers (their catch).
        const float Deck = 2.97f;
        static readonly Piece[] Pontoon =
        {
            P("Barrel", -5.6f, Deck, 3.6f, 0f, Fit.Stretch, 0.85f, 0.6f, AtaKhaniDir + "Barrel_B_01.prefab", Crates + "Prefab_BigBarrel_color01.prefab"),
            P("Crate1", -4.7f, Deck, 3.8f, 11f, Fit.Uniform, 0.6f, 0.65f, AtaKhaniDir + "Box_A_01.prefab", Crates + "Prefab_SmallCrate01_color01.prefab"),
            P("Crate2", -4.75f, 0f, 3.75f, 29f, Fit.Uniform, 0.48f, 0.52f, AtaKhaniDir + "Box_A_02.prefab", Crates + "Prefab_SmallCrate02_color01.prefab").On("Crate1"),
            P("RopeCoil", -3.0f, Deck, -3.6f, 20f, Fit.Longest, 0.7f, 0f, Rpg + "Rope.prefab").NoCollider(),
            P("FishBasket1", 5.2f, Deck, 2.1f, 10f, Fit.Uniform, 0.32f, 0.45f, Baskets + "dark/Basket_01_dark.prefab").NoCollider(),
            P("FishBasket2", 5.75f, Deck, 2.45f, -25f, Fit.Uniform, 0.28f, 0.4f, Baskets + "light/Basket_03_light.prefab").NoCollider(),
        };

        // Split collision rebuilt from LOD 1 after the re-export (roof from, as RusticPropFactory.Specs).
        static readonly (string asset, float roofFrom)[] Rebuilt =
        {
            ("Forge_Shelter", 2.3f), ("Granary_Raised", 2.5f), ("Poste_Pontoon", float.MaxValue),
        };

        const string WaterMaterialPath = "Assets/Materials/PackWater.mat";   // versioned (Models/Props is not)

        // ---------------------------------------------------------------- menu
        [MenuItem("Tools/Claudius/World/Prefabs et réexports/Packs de props - remplacer les contenants Blender (prefabs)", priority = 330)]
        public static void SwapAll()
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("[Props] Pas en Play."); return; }
            if (AssetDatabase.LoadAssetAtPath<GameObject>(Sack) == null)
                Debug.LogWarning("[Props] Prop_Sack absent : lancer d'abord « Prefabs et réexports/Props rustiques - construire les prefabs manquants » (sinon pas de sacs).");
            ClearCache();
            var log = new List<string>();
            RebuildModel("Hamlet_BarrelsBaskets", BarrelsBaskets, log);
            RebuildModel("Prop_CratesSacks", CratesSacks, log);
            Cart(log);
            foreach (var (asset, roofFrom) in Rebuilt) RefreshSplitCollision(asset, roofFrom, log);
            AddToLods("Forge_Shelter", Forge, log);
            AddToLods("Granary_Raised", Granary, log);
            AddToLods("Poste_Pontoon", Pontoon, log);
            int tipped = RetargetTippedCarts();
            AssetDatabase.SaveAssets();
            Debug.Log("[Props] Échange des contenants Blender -> packs :\n" + string.Join("\n", log)
                      + "\nCharrettes renversées des sentiers -> Prop_Cart_Empty : " + tipped);
        }

        // forge_peaux: the forge model re-exported (hides added, plain anvil dropped): its LOD 1 split collision rebuilt
        // alone (the old one still held the plain anvil). Re-runnable; the pack pieces keep their own boxes.
        [MenuItem("Tools/Claudius/World/Prefabs et réexports/Packs de props - collisions de la forge (après réexport)", priority = 331)]
        public static void RefreshForgeCollision()
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("[Props] Pas en Play."); return; }
            var log = new List<string>();
            RefreshSplitCollision("Forge_Shelter", 2.3f, log);
            AssetDatabase.SaveAssets();
            Debug.Log("[Props] " + (log.Count > 0 ? string.Join("\n", log) : "Forge_Shelter : prefab absent"));
        }

        // ---------------------------------------------------------------- one-piece props: Model rebuilt
        static void RebuildModel(string asset, Piece[] layout, List<string> log)
        {
            string path = Rustic + asset + ".prefab";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null) { log.Add(asset + " : prefab absent"); return; }
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                Transform old = root.transform.Find("Model");
                if (old != null) Object.DestroyImmediate(old.gameObject);
                Transform oldCol = root.transform.Find("Colliders");
                if (oldCol != null) Object.DestroyImmediate(oldCol.gameObject);
                var model = new GameObject("Model").transform;
                model.SetParent(root.transform, false);
                model.SetSiblingIndex(0);
                var colliders = new GameObject("Colliders").transform;
                colliders.SetParent(root.transform, false);
                var made = new List<Renderer>();
                int n = Build(layout, model, colliders, made, log, asset);
                Lod(model.gameObject, made);
                PrefabUtility.SaveAsPrefabAsset(root, path);
                log.Add($"{asset} : {n} pièces, {made.Count} maillages");
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        /// <summary>One LOD group on the model: every piece at LOD 0, culled when small on screen.</summary>
        static void Lod(GameObject model, List<Renderer> renderers)
        {
            var group = model.AddComponent<LODGroup>();
            group.SetLODs(new[] { new LOD(0.012f, renderers.ToArray()) });
            group.RecalculateBounds();
        }

        // ---------------------------------------------------------------- cart
        static void Cart(List<string> log)
        {
            string path = Rustic + "Prop_Cart.prefab";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null) { log.Add("Prop_Cart : prefab absent"); return; }
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                LODGroup group = StripOurs(root);
                var holder = new GameObject(PackPropsNode).transform;
                holder.SetParent(root.transform, false);
                var made = new List<Renderer>();
                int wheels = Build(CartWheels, holder, null, made, log, "Prop_Cart");
                AddRenderers(group, made);
                PrefabUtility.SaveAsPrefabAsset(root, Rustic + "Prop_Cart_Empty.prefab");   // wheels, empty bed

                var load = new List<Renderer>();
                var loadHolder = new GameObject("Load").transform;
                loadHolder.SetParent(holder, false);
                int pieces = Build(CartLoad, loadHolder, null, load, log, "Prop_Cart");
                AddRenderers(group, load);
                PrefabUtility.SaveAsPrefabAsset(root, path);
                log.Add($"Prop_Cart : {wheels} roues, {pieces} pièces de chargement ; Prop_Cart_Empty : roues seules");
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        /// <summary>
        /// Overturned carts of the path sets (vignette « charrette renversée ») use Prop_Cart_Empty: tilted more than
        /// 45° from upright. Data instances only (the hand layer keeps its own prefabs).
        /// </summary>
        static int RetargetTippedCarts()
        {
            var cart = AssetDatabase.LoadAssetAtPath<GameObject>(Rustic + "Prop_Cart.prefab");
            var empty = AssetDatabase.LoadAssetAtPath<GameObject>(Rustic + "Prop_Cart_Empty.prefab");
            if (cart == null || empty == null) return 0;
            int done = 0;
            foreach (string guid in AssetDatabase.FindAssets("t:PathPropSet"))
            {
                var set = AssetDatabase.LoadAssetAtPath<PathPropSet>(AssetDatabase.GUIDToAssetPath(guid));
                if (set == null || set.data == null) continue;
                int from = set.prefabs.IndexOf(cart);
                if (from < 0) continue;
                int to = -1, changed = 0;
                for (int i = 0; i < set.InstanceCount; i++)
                {
                    PathPropSet.Instance inst = set.Get(i);
                    if (inst.prefab != from || (inst.flags & PathPropSet.FlagHand) != 0) continue;
                    if ((inst.rotation * Vector3.up).y > 0.707f) continue;
                    if (to < 0)
                    {
                        to = set.prefabs.IndexOf(empty);
                        if (to < 0) { set.prefabs.Add(empty); to = set.prefabs.Count - 1; }
                        if (set.colliderBoxes != null && set.colliderBoxes.Count > from)
                        {
                            while (set.colliderBoxes.Count <= to) set.colliderBoxes.Add(default);
                            set.colliderBoxes[to] = set.colliderBoxes[from];
                        }
                    }
                    int o = i * PathPropSet.Stride;
                    set.data[o] = (byte)(to & 0xff);
                    set.data[o + 1] = (byte)(to >> 8);
                    changed++;
                }
                if (changed == 0) continue;
                EditorUtility.SetDirty(set);
                done += changed;
                foreach (PathPropRenderer r in Object.FindObjectsByType<PathPropRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (r.set == set) r.Build();
            }
            return done;
        }

        // ---------------------------------------------------------------- buildings: pieces beside the model
        static void AddToLods(string asset, Piece[] layout, List<string> log)
        {
            string path = Rustic + asset + ".prefab";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null) { log.Add(asset + " : prefab absent"); return; }
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                LODGroup group = StripOurs(root);
                var holder = new GameObject(PackPropsNode).transform;
                holder.SetParent(root.transform, false);
                var colliders = new GameObject(PackCollidersNode).transform;
                colliders.SetParent(root.transform, false);
                var made = new List<Renderer>();
                int n = Build(layout, holder, colliders, made, log, asset);
                AddRenderers(group, made);
                PrefabUtility.SaveAsPrefabAsset(root, path);
                log.Add($"{asset} : {n} pièces");
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        /// <summary>Removes the pieces of a previous run (and their slots in the LOD group); returns the model's LOD group.</summary>
        static LODGroup StripOurs(GameObject root)
        {
            foreach (string node in new[] { PackPropsNode, PackCollidersNode })
            {
                Transform t = root.transform.Find(node);
                if (t != null) Object.DestroyImmediate(t.gameObject);
            }
            LODGroup group = root.GetComponentInChildren<LODGroup>(true);
            if (group != null)
            {
                LOD[] lods = group.GetLODs();
                for (int i = 0; i < lods.Length; i++) lods[i].renderers = System.Array.FindAll(lods[i].renderers, r => r != null);
                group.SetLODs(lods);
            }
            return group;
        }

        /// <summary>Pack pieces shown at LOD 0 and 1 of the model (the far LOD 2 drops them).</summary>
        static void AddRenderers(LODGroup group, List<Renderer> renderers)
        {
            if (group == null || renderers.Count == 0) return;
            LOD[] lods = group.GetLODs();
            for (int i = 0; i < lods.Length && i < 2; i++)
            {
                var list = new List<Renderer>(lods[i].renderers);
                list.AddRange(renderers);
                lods[i].renderers = list.ToArray();
            }
            group.SetLODs(lods);
        }

        // ---------------------------------------------------------------- pieces
        static int Build(Piece[] layout, Transform holder, Transform colliders, List<Renderer> made, List<string> log, string asset)
        {
            var tops = new Dictionary<string, float>();
            int n = 0;
            foreach (Piece piece in layout)
            {
                GameObject prefab = Load(piece.models);
                if (prefab == null) { log.Add($"  {asset}/{piece.name} : modèle absent, sauté"); continue; }
                Bounds model = ModelBounds(prefab);
                Quaternion rot = Quaternion.Euler(piece.euler);
                if (piece.axle != Vector3.zero) rot = rot * ThinAxisTo(model, piece.axle);
                Vector3 scale = FitScale(model, rot, piece.fit, piece.h, piece.w);
                Vector3 foot = piece.at;
                if (piece.onTopOf != null && tops.TryGetValue(piece.onTopOf, out float top)) foot.y = top;
                Vector3 position = RootFor(foot, model, rot, scale);
                Transform t = Flatten(prefab, holder, piece.name, position, rot, scale, made);
                tops[piece.name] = foot.y + Turned(model, rot, scale).size.y;
                if (piece.water) WaterDisc(t, model, made);
                if (colliders != null && piece.collider) BoxFor(colliders, piece.name, model, position, rot, scale);
                log.Add($"  {asset}/{piece.name} : {prefab.name} ({Size(model)} -> x{scale.x:0.00}/{scale.y:0.00})");
                n++;
            }
            return n;
        }

        // Open barrel: a still, dark water surface 9 % under the rim (a flattened cylinder in the piece's model space).
        static void WaterDisc(Transform piece, Bounds model, List<Renderer> made)
        {
            var go = new GameObject("Water");
            go.transform.SetParent(piece, false);
            go.transform.localPosition = new Vector3(model.center.x, model.max.y - model.size.y * 0.09f, model.center.z);
            float d = Mathf.Min(model.size.x, model.size.z) * 0.86f;
            go.transform.localScale = new Vector3(d, 0.004f, d);
            go.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Cylinder.fbx");
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = WaterMaterial();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            made.Add(mr);
        }

        static Material WaterMaterial()
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(WaterMaterialPath);
            if (mat != null) return mat;
            mat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "PackWater", enableInstancing = true };
            mat.SetColor("_BaseColor", new Color(0.05f, 0.07f, 0.07f));
            mat.SetFloat("_Smoothness", 0.92f);
            mat.SetFloat("_Metallic", 0f);
            AssetDatabase.CreateAsset(mat, WaterMaterialPath);
            return mat;
        }

        // ---------------------------------------------------------------- collision after the re-export
        /// <summary>The LOD 1 split collision rebuilt from the re-exported mesh (the old one still held the barrels and crates).</summary>
        static void RefreshSplitCollision(string asset, float roofFrom, List<string> log)
        {
            string path = Rustic + asset + ".prefab";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null) return;
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                Transform model = root.transform.Find("Model");
                Transform lod1 = model != null ? SettlerPrefabFactory.FindChild(model, asset + "_LOD1") : null;
                MeshFilter mf = lod1 != null ? lod1.GetComponent<MeshFilter>() : null;
                if (mf == null || mf.sharedMesh == null) { log.Add(asset + " : pas de LOD1, collision gardée"); return; }
                int removed = 0;
                foreach (MeshCollider mc in model.GetComponentsInChildren<MeshCollider>(true))
                {
                    GameObject go = mc.gameObject;
                    Object.DestroyImmediate(mc);
                    if (go.name == "RoofCollider") Object.DestroyImmediate(go);
                    removed++;
                }
                SettlerPrefabFactory.AddSplitColliders(lod1, mf.sharedMesh, model, roofFrom,
                                                       RusticPropFactory.ModelFolder + "/" + asset + "/" + asset + "_Collision.asset", asset);
                PrefabUtility.SaveAsPrefabAsset(root, path);
                log.Add($"{asset} : collision refaite depuis le LOD1 réexporté ({removed} ancien(s) collider(s))");
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }
    }
}
