using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// Furnishes the interiors the player can see into, from the prop packs. First place: the barn of
    /// Hamlet_Grange, turned into the communal hall (tables and seats, a hearth, a counter, storage,
    /// lanterns). Scene prefab instances under a root "InteriorDressing/&lt;place&gt;", positions given in
    /// the local space of the host building (Unity: +Z = its front, the barn doors).
    /// Every piece lists its models in order of preference, versioned packs first; a piece whose packs
    /// are all absent on this machine is skipped (and said). Pivots differ from pack to pack, so a
    /// piece is placed by its bounds: bottom centre on the given point, long side turned along the
    /// asked axis. What cannot be read from the bounds (which way a chair or a cupboard faces) is the
    /// <c>yaw</c> of the layout line: to check by eye after the first run.
    /// Re-runnable: the previous dressing of the place is removed first. No Undo. The scene is marked
    /// dirty, not saved.
    /// </summary>
    public static class InteriorDressingPlacer
    {
        const string RootName = "InteriorDressing";

        // ---- packs (versioned ones first in every list below)
        const string Raw = "Assets/RawWoodenFurnitureFree/Prefabs/";                                    // versioned
        const string Crates = "Assets/Crates And Barrels Pack Volume 1 - Free Version/Prefabs/";        // versioned
        const string Bottles = "Assets/APOO_GLB_bottle/GLB_prefab/";                                    // versioned
        const string Rustic = "Assets/Prefabs/Props/Rustic/";                                           // ours
        const string Tavern = "Assets/MedievalTavernPack/Prefabs/";                                     // versioned from 2026-12-16
        const string Bench = "Assets/RainFall BenchAsset/URP/Prefabs/";                                 // not in the repository
        const string Pots = "Assets/3D Game Kit Clay Pot/Prefabs/";                                     // versioned from 2026-12-16
        const string Campfire = "Assets/Prefabs/World/Campfire/Campfire.prefab";                        // ours
        const string Smith = "Assets/Project1/KristianDeLeon/Props/Blacksmith's_Tools/Prefabs/";        // versioned from 2026-12-16 (Blacksmith's Tools)
        const string AtaKhaniDir = PackModels.AtaKhaniDir, Baskets = PackModels.Baskets, Wheel = PackModels.Wheel;      // versioned from 2026-12-16
        const string Rpg = PackModels.Rpg;                                                              // URP folder: to version (see report)
        const string Herbs = "Assets/Prefabs/Props/Gather/Gather_Herbs.prefab";                         // ours

        enum Long { Any, X, Z }

        class Piece
        {
            public string name; public Vector3 at; public float yaw; public Long along; public bool solid; public bool onTop; public string[] models;
            // props_swap: pack models fitted (their own scale is often x1.3), leaning wheels, hanging lamps, contents
            public float fitH, fitW; public PackModels.Fit fit;
            public Vector3 axle, tilt;          // axle != 0: the model's thin side along this host axis, then tilted (euler, host space)
            public bool hang; public float hangTop;
            public bool lamp;
            public string into; public float sink;
            public Piece(string name, float x, float z, float yaw, Long along, bool solid, params string[] models)
            { this.name = name; at = new Vector3(x, 0f, z); this.yaw = yaw; this.along = along; this.solid = solid; this.models = models; }
            /// <summary>Stands on whatever is under it (a table top), not on the floor.</summary>
            public Piece OnTop() { onTop = true; return this; }
            /// <summary>Fitted to a height <paramref name="h"/> (no wider than <paramref name="w"/>), see <see cref="PackModels.FitScale"/>.</summary>
            public Piece Fit(float h, float w = 0f, PackModels.Fit mode = PackModels.Fit.Uniform) { fitH = h; fitW = w; fit = mode; return this; }
            /// <summary>Thin side along <paramref name="axis"/> (a wheel against a wall), then tilted by <paramref name="euler"/>.</summary>
            public Piece Lean(Vector3 axis, Vector3 euler) { axle = axis; tilt = euler; return this; }
            /// <summary>Hung: the top of the model at <paramref name="top"/> m above the host's base.</summary>
            public Piece Hang(float top) { hang = true; hangTop = top; return this; }
            /// <summary>A warm light under it, on at night only (NightLight), like the wall lanterns.</summary>
            public Piece Lamp() { lamp = true; return this; }
            /// <summary>Set into the piece <paramref name="piece"/> (herbs in a basket): its bottom <paramref name="depth"/> m under that piece's top.</summary>
            public Piece Into(string piece, float depth) { into = piece; sink = depth; return this; }
        }

        // Barn interior (Grange_Barn): 7.5 m wide (x -3.75..3.75), 11.7 m deep (z -5.85..5.85), doors 3.6 m wide in the
        // +Z wall. Kept clear: the aisle x -1..1 from the doors to the hearth, and 1.2 m behind the doors.
        // Left of the door (x < 0, z > 4) the model has loose hay; the lean-to woodshed is outside on -X.
        static readonly Piece[] Barn =
        {
            // hearth at the back, seats around it
            new Piece("Hearth", 0f, -4.1f, 0f, Long.Any, false, Campfire),
            new Piece("HearthSeat_1", -1.2f, -3.6f, 0f, Long.Any, false, Raw + "Stool01v1.prefab", Bench + "SmallHalfLogFirst.prefab"),
            new Piece("HearthSeat_2", 1.2f, -3.6f, 0f, Long.Any, false, Raw + "Stool01v1.prefab", Bench + "SmallHalfLogSecond.prefab"),
            new Piece("HearthSeat_3", -0.75f, -2.9f, 0f, Long.Any, false, Bench + "SmallHalfLogFirst.prefab", Raw + "Stool01v1.prefab"),
            new Piece("HearthSeat_4", 0.75f, -2.9f, 0f, Long.Any, false, Bench + "SmallHalfLogSecond.prefab", Raw + "Stool01v1.prefab"),
            // two long tables on the right side, four seats each
            new Piece("Table_A", 2.4f, 2.0f, 0f, Long.Z, true, Raw + "Table01v2.prefab", Tavern + "Furniture/Table_01.prefab"),
            new Piece("Seat_A1", 1.55f, 2.45f, 90f, Long.Any, false, Raw + "Stool01v1.prefab", Tavern + "Furniture/Stool_01.prefab"),
            new Piece("Seat_A2", 1.55f, 1.55f, 90f, Long.Any, false, Raw + "Stool01v1.prefab", Tavern + "Furniture/Stool_01.prefab"),
            new Piece("Seat_A3", 3.25f, 2.45f, -90f, Long.Any, false, Raw + "Stool01v1.prefab", Tavern + "Furniture/Stool_01.prefab"),
            new Piece("Seat_A4", 3.25f, 1.55f, -90f, Long.Any, false, Raw + "Stool01v1.prefab", Tavern + "Furniture/Stool_01.prefab"),
            new Piece("Table_B", 2.4f, -0.9f, 0f, Long.Z, true, Raw + "Table01v2.prefab", Tavern + "Furniture/Table_01.prefab"),
            new Piece("Seat_B1", 1.55f, -0.45f, 90f, Long.Any, false, Raw + "Chair02v2.prefab", Tavern + "Furniture/Chair_01.prefab"),
            new Piece("Seat_B2", 1.55f, -1.35f, 90f, Long.Any, false, Raw + "Stool01v1.prefab", Tavern + "Furniture/Stool_01.prefab"),
            new Piece("Seat_B3", 3.25f, -0.45f, -90f, Long.Any, false, Raw + "Stool01v1.prefab", Tavern + "Furniture/Stool_01.prefab"),
            new Piece("Seat_B4", 3.25f, -1.35f, -90f, Long.Any, false, Raw + "Chair02v2.prefab", Tavern + "Furniture/Chair_02.prefab"),
            // on the tables
            new Piece("Jug_A", 2.3f, 2.3f, 20f, Long.Any, false, Bottles + "GLB_Bottle_Wicker_L_01.prefab", Tavern + "Tableware/Jug_01.prefab").OnTop(),
            new Piece("Pot_B", 2.5f, -0.7f, 0f, Long.Any, false, Bottles + "GLB_Bottle_Wicker_S_02_01.prefab", Pots + "pot2 .prefab").OnTop(),
            // left side: a round table near the hearth, the counter and its barrels nearer the door
            new Piece("Table_C", -2.4f, -1.2f, 0f, Long.Any, true, Raw + "Table02.prefab", Tavern + "Furniture/Table_02.prefab"),
            new Piece("Seat_C1", -1.45f, -1.2f, -90f, Long.Any, false, Raw + "Chair02v2.prefab", Tavern + "Furniture/Chair_01.prefab"),
            new Piece("Seat_C2", -2.4f, -0.2f, 180f, Long.Any, false, Raw + "Stool01v1.prefab", Tavern + "Furniture/Stool_01.prefab"),
            new Piece("Seat_C3", -2.4f, -2.2f, 0f, Long.Any, false, Raw + "Stool01v1.prefab", Tavern + "Furniture/Stool_01.prefab"),
            new Piece("Counter_1", -2.45f, 2.0f, 0f, Long.Z, true, Tavern + "Furniture/Bar_01_mod.prefab", Raw + "Table01v2.prefab"),
            new Piece("Counter_2", -2.45f, 3.0f, 0f, Long.Z, true, Tavern + "Furniture/Bar_01_mod.prefab"),
            new Piece("CounterBarrel_1", -3.3f, 1.7f, 0f, Long.Any, true, Crates + "Prefab_SmallBarrel_color01.prefab"),
            new Piece("CounterBarrel_2", -3.3f, 2.5f, 40f, Long.Any, true, Crates + "Prefab_SmallBarrel_color01.prefab"),
            new Piece("CounterShelf", -3.5f, 3.4f, 90f, Long.Z, true, Raw + "Cabinet04.prefab", Tavern + "Furniture/Cupboard_01.prefab"),
            // storage: right of the door and the back corners
            new Piece("Store_Crate_1", 3.1f, 5.1f, 8f, Long.Any, true, Crates + "Prefab_SmallCrate01_color01.prefab"),
            new Piece("Store_Crate_2", 2.3f, 5.15f, -12f, Long.Any, true, Crates + "Prefab_SmallCrate02_color01.prefab"),
            new Piece("Store_Barrel_1", 3.15f, 4.2f, 0f, Long.Any, true, Crates + "Prefab_BigBarrel_color01.prefab"),
            new Piece("Store_Barrel_2", -3.15f, -5.2f, 0f, Long.Any, true, Crates + "Prefab_BigBarrel_color01.prefab"),
            new Piece("Store_Barrel_3", 3.15f, -5.2f, 0f, Long.Any, true, Crates + "Prefab_SmallBarrel_color01.prefab"),
            new Piece("Store_Crate_3", 3.0f, -4.3f, 20f, Long.Any, true, Crates + "Prefab_BigCrate_color01.prefab"),
            // lanterns on four inner posts (our wall lantern: light + NightLight). Yaw turns its back to the wall.
            new Piece("Lantern_L1", -3.72f, 3.0f, 90f, Long.Any, false, Rustic + "Hamlet_WallLantern.prefab"),
            new Piece("Lantern_L2", -3.72f, -3.0f, 90f, Long.Any, false, Rustic + "Hamlet_WallLantern.prefab"),
            new Piece("Lantern_R1", 3.72f, 3.0f, -90f, Long.Any, false, Rustic + "Hamlet_WallLantern.prefab"),
            new Piece("Lantern_R2", 3.72f, -3.0f, -90f, Long.Any, false, Rustic + "Hamlet_WallLantern.prefab"),
            // BACKLOG 1280: candle-wheel chandeliers under the tie beams (bottom 4.09; beams at z -3 / 0 / 3): the hall,
            // over the counter, by the hearth. Each with a warm night light (the counter and the back were dark).
            new Piece("Chandelier_Hall", 0f, 0f, 0f, Long.Any, false, Tavern + "Furniture/Lamp_01.prefab").Fit(1.2f, 0.9f).Hang(4.08f).Lamp(),
            new Piece("Chandelier_Counter", -1.7f, 3.0f, 0f, Long.Any, false, Tavern + "Furniture/Lamp_01.prefab").Fit(1.2f, 0.8f).Hang(4.08f).Lamp(),
            new Piece("Chandelier_Hearth", 0f, -3.0f, 0f, Long.Any, false, Tavern + "Furniture/Lamp_01.prefab").Fit(1.2f, 0.8f).Hang(4.08f).Lamp(),
            // props_swap: big wicker baskets in the back-left corner
            new Piece("Store_Basket_1", -3.25f, -4.25f, 20f, Long.Any, false, Baskets + "dark/Basket_03_dark.prefab").Fit(0.55f, 0.8f),
            new Piece("Store_Basket_2", -2.15f, -5.3f, -10f, Long.Any, false, Baskets + "dark/Basket_01_dark.prefab").Fit(0.7f, 0.6f),
            // outside, on the long +X wall (outer face x 4.15; the chore tools lean at z 2.2 and -1.4): a tarp-covered
            // pile of barrels and crates, a spare cart wheel against the wall
            new Piece("Out_TarpPile", 4.95f, -4.3f, 0f, Long.Z, true, AtaKhaniDir + "Barrel_Box_01.prefab", AtaKhaniDir + "Barrel_Box_03.prefab").Fit(1.35f, 2.0f),
            new Piece("Out_Wheel", 4.36f, 4.6f, 0f, Long.Any, false, Wheel).Fit(1.1f, 0f, PackModels.Fit.Longest).Lean(Vector3.right, new Vector3(0f, 0f, 12f)),
        };

        // Forge (Forge_Shelter, zone Engineering): open front +Z, back half-wall at z -2.2, posts at x -3 / 0 / 3.
        // In the model: stone hearth and hood at (1.4, -1.2) (front edge z ~ -0.4, top 0.8 m), bellows at (0.2, -1.3),
        // a plain anvil on a stump at (-0.9, 0.3), bench at (0.3, 1.5), quench barrel at (-2.2, 1.2), tool rack on the
        // back wall (x -0.4..-2.6). The Blacksmith's Tools pack adds a second, finer work station (banded block and
        // anvil) by the tool rack, the hammer on the bench and tongs on the hearth edge (BACKLOG 1279, user request).
        static readonly Piece[] Forge =
        {
            new Piece("Smith_Block", -1.9f, -0.85f, 15f, Long.Any, true, Smith + "Log.prefab").Fit(0.6f, 0.65f),
            new Piece("Smith_Anvil", -1.9f, -0.85f, 15f, Long.X, false, Smith + "Anvil.prefab").Fit(0.3f, 0.6f).OnTop(),
            new Piece("Smith_Hammer", 0.1f, 1.5f, 70f, Long.Any, false, Smith + "Hammer.prefab").Fit(0.45f, 0f, PackModels.Fit.Longest).OnTop(),
            new Piece("Smith_TongsA", 0.95f, -0.6f, 10f, Long.X, false, Smith + "TongA.prefab").Fit(0.55f, 0f, PackModels.Fit.Longest).OnTop(),
            new Piece("Smith_TongsB", 1.95f, -0.55f, -20f, Long.X, false, Smith + "TongB.prefab").Fit(0.55f, 0f, PackModels.Fit.Longest).OnTop(),
            new Piece("Smith_TongsC", 0.8f, 1.45f, -35f, Long.Any, false, Smith + "TongC.prefab").Fit(0.55f, 0f, PackModels.Fit.Longest).OnTop(),
            // props_swap: outside the back half-wall (outer face z -2.37): a cart wheel waiting for its tyre, a crate
            new Piece("Out_Wheel", 1.5f, -2.54f, 0f, Long.Any, false, Wheel).Fit(1.1f, 0f, PackModels.Fit.Longest).Lean(Vector3.forward, new Vector3(12f, 0f, 0f)),
            new Piece("Out_Crate", -0.8f, -2.85f, 8f, Long.Any, true, AtaKhaniDir + "Box_A_02.prefab").Fit(0.55f, 0.6f),
        };

        // Herbalist (Herbalist_Workshop): open front +Z, back wall z -1.6 with two shelves (x -1.0..2.2), workbench
        // x -1.4..1.0 / z -0.7..0.1, stool (-0.3, 0.5); outside: sacks at x 3.0 (z 0..1), A-frame rack at x -3.9.
        // Kept clear: the middle of the front (x -1..1).
        static readonly Piece[] Herbalist =
        {
            new Piece("In_Basket_1", 1.75f, -1.0f, 10f, Long.Any, false, Baskets + "light/Basket_02_light.prefab").Fit(0.45f, 0.4f),
            new Piece("In_Herbs_1", 1.75f, -1.0f, 40f, Long.Any, false, Herbs).Fit(0.22f, 0.3f).Into("In_Basket_1", 0.1f),
            new Piece("In_Basket_2", 2.0f, 0.6f, -20f, Long.Any, false, Baskets + "dark/Basket_01_dark.prefab").Fit(0.4f, 0.38f),
            new Piece("In_Jar_1", -1.95f, -1.05f, 0f, Long.Any, false, Pots + "pot1.prefab").Fit(0.55f, 0.5f),
            new Piece("In_Jar_2", -2.0f, -0.4f, 30f, Long.Any, false, Pots + "pot5.prefab").Fit(0.5f, 0.42f),
            new Piece("In_Basket_3", -1.95f, 0.75f, 0f, Long.Any, false, Baskets + "light/Basket_03_light.prefab").Fit(0.3f, 0.45f),
            new Piece("In_Herbs_3", -1.95f, 0.75f, -30f, Long.Any, false, Herbs).Fit(0.22f, 0.36f).Into("In_Basket_3", 0.1f),
            new Piece("Out_Crate", 3.1f, 1.75f, 12f, Long.Any, true, AtaKhaniDir + "Box_A_02.prefab").Fit(0.5f, 0.55f),
            new Piece("Out_Basket", -2.9f, 1.9f, 0f, Long.Any, false, Baskets + "dark/Basket_03_dark.prefab").Fit(0.35f, 0.5f),
            new Piece("Out_Herbs", -2.9f, 1.9f, 15f, Long.Any, false, Herbs).Fit(0.22f, 0.4f).Into("Out_Basket", 0.1f),
        };

        // Healer (Healer_Corner): awning on poles (x +-2.2, z +-1.8), two cots along z (x 0.5..1.3 each side,
        // z -1.3..0.7), bedside chest (0, -1.3), drying line at the back; fire pit and tripod outside at (3.6, 0.4).
        static readonly Piece[] Healer =
        {
            new Piece("Jar_Water", 1.6f, -1.5f, 0f, Long.Any, true, Pots + "pot1.prefab").Fit(0.55f, 0.5f),
            new Piece("Jar_Oil", -1.6f, -1.45f, 25f, Long.Any, true, Pots + "pot5.prefab").Fit(0.5f, 0.42f),
            new Piece("Bucket", 1.75f, 0.95f, 0f, Long.Any, false, Rpg + "BucketLarge.prefab", Rpg + "Bucket.prefab").Fit(0.4f, 0.45f),
            new Piece("Basket", -1.75f, 0.85f, 0f, Long.Any, false, Baskets + "light/Basket_03_light.prefab").Fit(0.3f, 0.45f),
            new Piece("Herbs", -1.75f, 0.85f, 50f, Long.Any, false, Herbs).Fit(0.2f, 0.36f).Into("Basket", 0.1f),
            new Piece("Bottle", -0.4f, -1.55f, 0f, Long.Any, false, Bottles + "GLB_Bottle_Wicker_L_01.prefab").Fit(0.35f, 0.2f),
        };

        [MenuItem("Tools/Claudius/World/Hameaux/Intérieurs - placer (herboriste)", priority = 140)]
        public static void PlaceHerbalist() => Place("Herbalist_Workshop", "Herboristerie", Herbalist);

        [MenuItem("Tools/Claudius/World/Hameaux/Intérieurs - placer (guérisseur)", priority = 141)]
        public static void PlaceHealer() => Place("Healer_Corner", "Guerisseur", Healer);

        [MenuItem("Tools/Claudius/World/Hameaux/Intérieurs - placer (forge, Blacksmith's Tools)", priority = 142)]
        public static void PlaceForge() => Place("Forge_Shelter", "Forge", Forge);

        // Placed by their own pivot (authored for a wall or the ground), not by their bounds.
        static bool ByPivot(string model) => model.EndsWith("Hamlet_WallLantern.prefab") || model == Campfire;

        [MenuItem("Tools/Claudius/World/Hameaux/Intérieurs - placer (grange)", priority = 143)]
        public static void PlaceBarn() => Place("Grange_Barn", "Grange", Barn);

        [MenuItem("Tools/Claudius/World/Hameaux/Intérieurs - retirer (grange)", priority = 144)]
        public static void ClearBarn()
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("[Interior] Not in Play mode."); return; }
            Transform group = FindGroup("Grange", false);
            if (group == null) return;
            NavMeshDirtyZones.MarkObject(group.gameObject, "intérieur de la grange");
            EditorSceneManager.MarkSceneDirty(group.gameObject.scene);
            Object.DestroyImmediate(group.gameObject);
        }

        static void Place(string hostPrefab, string place, Piece[] layout)
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("[Interior] Not in Play mode."); return; }
            Transform host = FindHost(hostPrefab);
            if (host == null) { Debug.LogError("[Interior] No instance of " + hostPrefab + " in the open scenes."); return; }
            NavMeshDirtyZones.MarkObject(host.gameObject, "intérieur " + place);

            Transform old = FindGroup(place, false);
            if (old != null) Object.DestroyImmediate(old.gameObject);
            Transform group = FindGroup(place, true);
            Physics.SyncTransforms();

            int placed = 0, skipped = 0, fallback = 0;
            var tops = new Dictionary<string, float>();   // top of each placed piece, host space
            foreach (Piece piece in layout)
            {
                string used = null;
                GameObject prefab = null;
                foreach (string path in piece.models)
                {
                    prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (prefab != null) { used = path; break; }
                }
                if (prefab == null)
                {
                    skipped++;
                    Debug.LogWarning("[Interior] " + piece.name + ": no model on this machine (" + string.Join(", ", piece.models) + ")");
                    continue;
                }
                if (used != piece.models[0]) fallback++;

                var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, group);
                go.name = piece.name;
                Quaternion rot = host.rotation * Quaternion.Euler(0f, piece.yaw, 0f);
                Bounds model = piece.fitH > 0f || piece.axle != Vector3.zero ? PackModels.ModelBounds(prefab) : default;
                if (piece.axle != Vector3.zero) rot = host.rotation * Quaternion.Euler(piece.tilt) * PackModels.ThinAxisTo(model, piece.axle);
                Vector3 target = host.TransformPoint(piece.at);
                go.transform.SetPositionAndRotation(target, rot);
                if (piece.fitH > 0f)
                    go.transform.localScale = PackModels.FitScale(model, Quaternion.Inverse(host.rotation) * rot, piece.fit, piece.fitH, piece.fitW);

                Bounds b;
                bool hasBounds = LocalBounds(go.transform, host, out b);
                if (hasBounds && (piece.hang || piece.into != null))
                {
                    // hung by its top, or set into another piece by its bottom
                    float y = piece.hang ? piece.hangTop : tops.TryGetValue(piece.into, out float t) ? t - piece.sink : b.min.y;
                    Vector3 anchor = piece.hang ? new Vector3(b.center.x, b.max.y, b.center.z) : new Vector3(b.center.x, b.min.y, b.center.z);
                    go.transform.position += host.TransformPoint(new Vector3(piece.at.x, y, piece.at.z)) - host.TransformPoint(anchor);
                }
                else if (!ByPivot(used) && hasBounds && piece.axle != Vector3.zero)
                {
                    target.y = FloorUnder(target, go.transform, host, false);
                    go.transform.position += target - host.TransformPoint(new Vector3(b.center.x, b.min.y, b.center.z));
                }
                else if (!ByPivot(used) && hasBounds)
                {
                    // long side along the asked axis of the host (a quarter turn when it is across)
                    bool longX = b.size.x >= b.size.z;
                    if ((piece.along == Long.X && !longX) || (piece.along == Long.Z && longX))
                    {
                        go.transform.rotation = rot * Quaternion.Euler(0f, 90f, 0f);
                        LocalBounds(go.transform, host, out b);
                    }
                    target.y = FloorUnder(target, go.transform, host, piece.onTop);
                    Vector3 foot = host.TransformPoint(new Vector3(b.center.x, b.min.y, b.center.z));
                    go.transform.position += target - foot;
                }
                else if (ByPivot(used))
                {
                    target.y = FloorUnder(target, go.transform, host, false);
                    go.transform.position = target;
                }

                if (piece.solid && go.GetComponentInChildren<Collider>(true) == null && LocalBounds(go.transform, go.transform, out b))
                {
                    // one full box (a solid mass, nothing on legs: NPC ground snapping reads thin colliders as ground)
                    var box = go.AddComponent<BoxCollider>();
                    box.center = b.center;
                    box.size = b.size;
                }
                else if (!piece.solid)
                {
                    foreach (Collider c in go.GetComponentsInChildren<Collider>(true))
                        if (!c.isTrigger && !ByPivot(used)) c.enabled = false;   // seats and tableware: nothing to snag on
                }
                if (piece.lamp) AddNightLamp(go.transform);
                if (LocalBounds(go.transform, host, out b)) tops[piece.name] = b.max.y;
                Physics.SyncTransforms();
                placed++;
            }

            EditorSceneManager.MarkSceneDirty(group.gameObject.scene);
            Debug.LogFormat("[Interior] {0}: {1} pieces placed ({2} with a second-choice model), {3} skipped. Scene not saved.",
                place, placed, fallback, skipped);
        }

        // Warm light under a hung lamp, on at night only and within 35 m of the camera (as the wall lanterns).
        static void AddNightLamp(Transform lamp)
        {
            Bounds b;
            if (!LocalBounds(lamp, lamp, out b)) return;
            var go = new GameObject("Light");
            go.transform.SetParent(lamp, false);
            go.transform.position = lamp.TransformPoint(new Vector3(b.center.x, b.min.y, b.center.z)) - Vector3.up * 0.15f;
            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1f, 0.72f, 0.42f);
            light.range = 8f;
            light.intensity = 2.6f;
            light.shadows = LightShadows.None;
            var night = lamp.gameObject.AddComponent<NightLight>();
            var so = new SerializedObject(night);
            so.FindProperty("maxCameraDistance").floatValue = 35f;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // ---------------------------------------------------------------- helpers
        static Transform FindHost(string prefabName)
        {
            foreach (GameObject go in Object.FindObjectsByType<GameObject>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (!PrefabUtility.IsOutermostPrefabInstanceRoot(go)) continue;
                GameObject src = PrefabUtility.GetCorrespondingObjectFromOriginalSource(go);
                if (src != null && src.name == prefabName) return go.transform;
            }
            return null;
        }

        static Transform FindGroup(string place, bool create)
        {
            GameObject root = null;
            foreach (GameObject go in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
                if (go.name == RootName) { root = go; break; }
            if (root == null)
            {
                if (!create) return null;
                root = new GameObject(RootName);
            }
            Transform group = root.transform.Find(place);
            if (group == null && create)
            {
                group = new GameObject(place).transform;
                group.SetParent(root.transform, false);
            }
            return group;
        }

        /// <summary>Bounds of every mesh under <paramref name="t"/> in the space of <paramref name="space"/>.</summary>
        static bool LocalBounds(Transform t, Transform space, out Bounds bounds)
        {
            bounds = new Bounds();
            bool any = false;
            Matrix4x4 toSpace = space.worldToLocalMatrix;
            LODGroup lod = t.GetComponentInChildren<LODGroup>(true);
            var filters = new List<MeshFilter>();
            if (lod != null && lod.lodCount > 0)
            {
                foreach (Renderer r in lod.GetLODs()[0].renderers)
                {
                    MeshFilter mf = r != null ? r.GetComponent<MeshFilter>() : null;
                    if (mf != null) filters.Add(mf);
                }
            }
            if (filters.Count == 0) filters.AddRange(t.GetComponentsInChildren<MeshFilter>(true));
            foreach (MeshFilter mf in filters)
            {
                Mesh mesh = mf.sharedMesh;
                if (mesh == null) continue;
                Matrix4x4 m = toSpace * mf.transform.localToWorldMatrix;
                Bounds mb = mesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                    Vector3 p = m.MultiplyPoint3x4(corner);
                    if (any) bounds.Encapsulate(p);
                    else { bounds = new Bounds(p, Vector3.zero); any = true; }
                }
            }
            return any;
        }

        /// <summary>
        /// Height to stand on at <paramref name="p"/>: the highest solid surface under 2 m (table top) when
        /// <paramref name="onTop"/>, else the lowest one above the host's base (its floor, or the terrain).
        /// </summary>
        static float FloorUnder(Vector3 p, Transform self, Transform host, bool onTop)
        {
            float baseY = host.position.y;
            RaycastHit[] hits = Physics.RaycastAll(new Vector3(p.x, baseY + 2f, p.z), Vector3.down, 4f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.NaN;
            foreach (RaycastHit h in hits)
            {
                if (h.collider.transform.IsChildOf(self)) continue;
                bool furniture = !h.collider.transform.IsChildOf(host) && !(h.collider is TerrainCollider);
                if (!onTop && (furniture || h.point.y > baseY + 0.6f)) continue;   // the floor only: not the hay, not a table
                if (float.IsNaN(best) || h.point.y > best) best = h.point.y;
            }
            return float.IsNaN(best) ? baseY : best;
        }
    }
}
