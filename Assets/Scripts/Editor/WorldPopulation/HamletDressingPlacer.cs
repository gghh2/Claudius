using System.Collections.Generic;
using Claudius.EditorTools.Paths;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// Hamlet dressing after concepts C01 / C02, varied per hamlet (seeded by its name).
    /// Scene prefab instances (under "HamletDressing"): cooking tripod + seats on every fire, a wall lantern
    /// beside each settler door (added to the hamlet's lanterns), stone chimneys with smoke on some houses,
    /// giant mushroom-trees on the horizon. Everything small is data (PathPropSet "HamletPropSet", drawn by
    /// a second PathPropRenderer "HamletProps"): vegetable beds, hide racks, partial palisades,
    /// barrels / baskets / firewood against walls, glowing mushrooms near water.
    /// Re-runnable: the previous dressing is removed first. No Undo, no terrain edit.
    /// </summary>
    public static class HamletDressingPlacer
    {
        const string SetFolder = "Assets/Settings/Hamlets";
        const string SetPath = SetFolder + "/HamletPropSet.asset";
        const string PrefabDir = "Assets/Prefabs/Props/Rustic/";
        // Props taken from packs, by prefab name (the rest is in PrefabDir). A pack absent on this machine: the prop is skipped.
        static readonly Dictionary<string, string> PackPrefabs = new Dictionary<string, string>
        {
            { "Prefab_SmallBarrel_color01", "Assets/Crates And Barrels Pack Volume 1 - Free Version/Prefabs/Prefab_SmallBarrel_color01.prefab" },
            { "Prefab_SmallCrate01_color01", "Assets/Crates And Barrels Pack Volume 1 - Free Version/Prefabs/Prefab_SmallCrate01_color01.prefab" },
            { "Prefab_SmallCrate02_color01", "Assets/Crates And Barrels Pack Volume 1 - Free Version/Prefabs/Prefab_SmallCrate02_color01.prefab" },
            { "Prefab_BigBarrel_color01", "Assets/Crates And Barrels Pack Volume 1 - Free Version/Prefabs/Prefab_BigBarrel_color01.prefab" },
        };
        const string RootName = "HamletDressing";
        const string RendererName = "HamletProps";
        const float WaterLevel = 1.5f;

        struct Placed { public Vector3 P; public float R; public Placed(Vector3 p, float r) { P = p; R = r; } }

        static List<Placed> placed;
        static CentrelineIndex trails;      // path centrelines: no palisade on or beside a path
        static List<GameObject> setPrefabs;
        static List<byte> buffer;

        [MenuItem("Tools/Claudius/World/Hamlet dressing - Place", priority = 44)]
        public static void Place()
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("[Hamlet] Not in Play mode."); return; }
            Clear();
            Physics.SyncTransforms();
            var network = Object.FindFirstObjectByType<WorldPathNetwork>();
            trails = network != null
                ? new CentrelineIndex(new PathSectionSampler(network, PathDressingSettings.LoadOrCreate(), WorldReliefMenu.FindWaterLevel()))
                : null;
            if (trails == null) Debug.LogWarning("[Hamlet] No WorldPathNetwork: palisades skipped.");
            var root = new GameObject(RootName).transform;
            placed = new List<Placed>();
            setPrefabs = new List<GameObject>();
            buffer = new List<byte>();
            var chunks = new List<PathPropSet.Chunk>();
            int prefabCount = 0;

            var hamlets = new List<NPCHamlet>(Object.FindObjectsByType<NPCHamlet>(FindObjectsSortMode.None));
            hamlets.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            // a partial palisade on 4 hamlets only (the most "exposed" ones are not known: seeded pick)
            var palisaded = new HashSet<NPCHamlet>();
            var order = new List<NPCHamlet>(hamlets);
            order.Sort((a, b) => Hash(a.name + "p").CompareTo(Hash(b.name + "p")));
            for (int i = 0; i < order.Count && i < 4; i++) palisaded.Add(order[i]);

            foreach (NPCHamlet hm in hamlets)
            {
                var rnd = new System.Random(Hash(hm.name));
                var group = new GameObject(hm.name).transform;
                group.SetParent(root, false);
                int start = buffer.Count / PathPropSet.Stride;
                Vector3 centre = hm.Campfire != null ? hm.Campfire.transform.position : hm.transform.position;
                float reach = 6f;
                foreach (NPCHome home in hm.Homes)
                    if (home != null) reach = Mathf.Max(reach, Flat(home.transform.position - centre) + 4f);

                // reserve the houses and the fire
                foreach (NPCHome home in hm.Homes) if (home != null) placed.Add(new Placed(home.transform.position, 3.2f));
                placed.Add(new Placed(centre, 2.6f));

                if (hm.Campfire != null)
                {
                    PrefabAt("Hamlet_CookTripod", group, Ground(centre), Quaternion.Euler(0f, (float)rnd.NextDouble() * 360f, 0f));
                    prefabCount++;
                }

                var lamps = new List<NightLight>();
                foreach (NightLight l in hm.Lanterns) if (l != null) lamps.Add(l);
                foreach (NPCHome home in hm.Homes)
                {
                    if (home == null) continue;
                    string kind = Kind(home.gameObject);
                    if (kind == null) continue;
                    prefabCount += DressHouse(home, kind, group, rnd, lamps);
                }
                hm.Setup(hm.ZoneId, GatheringOf(hm), hm.Campfire, lamps, new List<NPCHome>(hm.Homes));
                EditorUtility.SetDirty(hm);

                // fenced kitchen garden on 4 hamlets (palisade around two beds), before the loose props
                if (palisaded.Contains(hm)) Garden(centre, rnd);
                // vegetable beds (3 hamlets in 4), hide rack (6 in 10)
                if (rnd.NextDouble() < 0.75)
                {
                    int n = 1 + rnd.Next(3);
                    for (int i = 0; i < n; i++) Scatter("Hamlet_VegBed", centre, 6f, reach + 2f, new Vector3(1.4f, 0.9f, 0.65f), 1.7f, 12f, true, rnd);
                }
                if (rnd.NextDouble() < 0.6) Scatter("Hamlet_HideRack", centre, 5f, reach, new Vector3(1.7f, 1.1f, 0.7f), 1.8f, 15f, true, rnd);
                // glowing mushrooms: a few in the shade of houses, more on the damp shore nearby
                for (int i = 0; i < 4; i++) Scatter("GlowMushrooms", centre, 4f, reach, new Vector3(0.5f, 0.3f, 0.5f), 0.7f, 30f, false, rnd);
                for (int i = 0; i < 40; i++)
                {
                    Vector3 p = centre + Ring(rnd, reach, reach + 40f);
                    float h = Height(p.x, p.z);
                    if (h < WaterLevel + 0.08f || h > WaterLevel + 0.9f || Slope(p) > 25f || !Clear(p, 0.6f)) continue;
                    p.y = h - 0.03f;
                    AddData("GlowMushrooms", p, Quaternion.Euler(0f, (float)rnd.NextDouble() * 360f, 0f), Vector3.one * Range(rnd, 1.4f, 2.2f), false);
                    placed.Add(new Placed(p, 1.5f));
                }

                int end = buffer.Count / PathPropSet.Stride;
                if (end > start)
                {
                    Bounds b = new Bounds(centre, Vector3.one);
                    for (int i = start; i < end; i++) b.Encapsulate(Position(i));
                    b.Expand(8f);
                    chunks.Add(new PathPropSet.Chunk { bounds = b, start = start, count = end - start });
                }
            }

            prefabCount += MushroomTrees(root, hamlets);
            WriteSet(chunks);
            EditorSceneManager.MarkSceneDirty(root.gameObject.scene);
            Debug.LogFormat("[Hamlet] Dressing: {0} prefab instances, {1} data instances ({2} KB) in {3} chunks.",
                prefabCount, buffer.Count / PathPropSet.Stride, buffer.Count / 1024, chunks.Count);
        }

        [MenuItem("Tools/Claudius/World/Hamlet dressing - Clear", priority = 45)]
        public static void Clear()
        {
            foreach (GameObject go in Object.FindObjectsByType<GameObject>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (go != null && go.transform.parent == null && go.name == RootName) Object.DestroyImmediate(go);
            foreach (NPCHamlet hm in Object.FindObjectsByType<NPCHamlet>(FindObjectsSortMode.None))
            {
                var lamps = new List<NightLight>();
                foreach (NightLight l in hm.Lanterns) if (l != null) lamps.Add(l);
                hm.Setup(hm.ZoneId, GatheringOf(hm), hm.Campfire, lamps, new List<NPCHome>(hm.Homes));
            }
            var set = AssetDatabase.LoadAssetAtPath<PathPropSet>(SetPath);
            if (set != null)
            {
                set.prefabs.Clear(); set.chunks.Clear(); set.data = new byte[0];
                EditorUtility.SetDirty(set);
            }
        }

        // ---------------------------------------------------------------- houses
        // Wall-lantern mount per settler house type (prefab-local position on the front wall, yaw).
        static bool LanternMount(string kind, out Vector3 p, out float yaw)
        {
            yaw = 0f;
            switch (kind)
            {
                case "SettlerHut_Stilts": p = new Vector3(0.8f, 1.1f, 1.7f); return true;     // porch wall, right of the door
                case "SettlerShelter_Tin": p = new Vector3(0.38f, 0.25f, 1.75f); return true;  // between window and door
                case "SettlerHut_Round": p = new Vector3(-0.85f, 0f, 2.41f); yaw = -19.7f; return true;
                default: p = Vector3.zero; return false;
            }
        }

        static int DressHouse(NPCHome home, string kind, Transform group, System.Random rnd, List<NightLight> lamps)
        {
            Transform t = home.transform;
            int n = 0;
            Vector3 lp; float lyaw;
            if (LanternMount(kind, out lp, out lyaw))
            {
                GameObject lantern = PrefabAt("Hamlet_WallLantern", group, t.TransformPoint(lp), t.rotation * Quaternion.Euler(0f, lyaw, 0f));
                NightLight nl = lantern.GetComponent<NightLight>();
                if (nl != null) lamps.Add(nl);
                n++;
            }

            // stone chimney with smoke on some gabled houses (not the round huts: smoke hole)
            if (kind != "SettlerHut_Round" && rnd.NextDouble() < 0.4)
            {
                Vector3 local = kind == "SettlerHut_Stilts"
                    ? new Vector3(rnd.NextDouble() < 0.5 ? 2.6f : -2.6f, 0f, -0.2f)
                    : new Vector3(-1.0f, 0f, -2.25f);
                Vector3 w = t.TransformPoint(local);
                w.y = Height(w.x, w.z) - 0.15f;
                GameObject ch = PrefabAt("Hamlet_Chimney", group, w, t.rotation);
                if (kind == "SettlerShelter_Tin") ch.transform.localScale = new Vector3(1f, 0.72f, 1f);
                n++;
            }

            // barrels & baskets or a firewood stack against a side wall
            if (rnd.NextDouble() < 0.6)
            {
                bool wood = rnd.NextDouble() < 0.45;
                float side = rnd.NextDouble() < 0.5 ? 1f : -1f;
                Vector3 local;
                Quaternion rot = t.rotation;
                switch (kind)
                {
                    case "SettlerHut_Stilts": local = new Vector3(side * 2.95f, 0f, 0.4f); rot *= Quaternion.Euler(0f, 90f, 0f); break;
                    case "SettlerShelter_Tin": local = new Vector3(-2.95f, 0f, 0.3f); rot *= Quaternion.Euler(0f, 90f, 0f); break;
                    default:
                        float a = side * 100f * Mathf.Deg2Rad;
                        local = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * 3.3f;
                        rot *= Quaternion.Euler(0f, side * 100f + 90f, 0f);
                        break;
                }
                Vector3 w = t.TransformPoint(local);
                Vector3 half = wood ? new Vector3(1.0f, 0.5f, 0.3f) : new Vector3(0.8f, 0.45f, 0.45f);   // footprint, a little inside the real one
                if (Free(w, half, rot, t) && Height(w.x, w.z) > WaterLevel + 0.1f)   // leaning on its own house is fine
                {
                    w.y = Height(w.x, w.z) - 0.03f;
                    AddData(wood ? "Prop_Firewood" : "Hamlet_BarrelsBaskets", w, rot, Vector3.one, true);
                    // own generator, seeded by the spot: the rest of the dressing keeps the layout it had before the extras
                    if (!wood) FoodExtras(w, rot, half, t, new System.Random(Mathf.RoundToInt(w.x * 73.1f) ^ Mathf.RoundToInt(w.z * 191.7f)));
                }
            }
            return n;
        }

        // Two or three more barrels and crates along the wall, on both sides of a food corner. Which ones show
        // depends on the food stores (HamletStoresDisplay.FoodExtras: some from « medium », the rest when full).
        static void FoodExtras(Vector3 corner, Quaternion rot, Vector3 cornerHalf, Transform house, System.Random rnd)
        {
            HamletStoresDisplay.FoodExtra[] all = HamletStoresDisplay.FoodExtras;
            int count = 2 + rnd.Next(2);
            int first = rnd.Next(all.Length);
            float[] reach = { cornerHalf.x + 0.08f, cornerHalf.x + 0.08f };    // free length used on each side (-x, +x)
            for (int i = 0; i < count; i++)
            {
                HamletStoresDisplay.FoodExtra e = all[(first + i) % all.Length];
                if (LoadOptional(e.prefab) == null) continue;
                int side = i % 2;
                float along = reach[side] + e.half.x;
                Vector3 p = corner + rot * new Vector3((side == 0 ? -1f : 1f) * along, 0f, Range(rnd, -0.08f, 0.08f));
                Quaternion r = rot * Quaternion.Euler(0f, Range(rnd, -25f, 25f), 0f);
                if (Height(p.x, p.z) < WaterLevel + 0.1f || !Free(p, e.half * 0.9f, r, house)) continue;
                p.y = MinHeight(p, r, e.half) - 0.03f;
                AddData(e.prefab, p, r, Vector3.one, false);   // pack props carry no collider: the solid corner beside them blocks
                reach[side] = along + e.half.x + 0.06f;
            }
        }

        static string Kind(GameObject house)
        {
            GameObject src = PrefabUtility.GetCorrespondingObjectFromOriginalSource(house);
            string name = src != null ? src.name : house.name;
            if (name.StartsWith("SettlerHut_Stilts")) return "SettlerHut_Stilts";
            if (name.StartsWith("SettlerShelter_Tin")) return "SettlerShelter_Tin";
            if (name.StartsWith("SettlerHut_Round")) return "SettlerHut_Round";
            return null;
        }

        // ---------------------------------------------------------------- scattered props
        static bool Scatter(string prefab, Vector3 centre, float rMin, float rMax, Vector3 half, float keep, float maxSlope, bool solid, System.Random rnd)
        {
            for (int attempt = 0; attempt < 30; attempt++)
            {
                Vector3 p = centre + Ring(rnd, rMin, rMax);
                Quaternion rot = Quaternion.Euler(0f, (float)rnd.NextDouble() * 360f, 0f);
                float h = Height(p.x, p.z);
                if (h < WaterLevel + 0.25f || Slope(p) > maxSlope || !Clear(p, keep) || !Free(p, half, rot)) continue;
                // ground props sit on their lowest corner; the mushroom clumps on their centre (the lowest corner
                // of a slope sank them 0.3 m: small caps and the light pool under the ground)
                p.y = prefab == "GlowMushrooms" ? h - 0.02f : MinHeight(p, rot, half) - 0.04f;
                AddData(prefab, p, rot, prefab == "GlowMushrooms" ? Vector3.one * (1.2f + 0.6f * Mathf.Repeat(p.x * 7.31f + p.z * 3.17f, 1f)) : Vector3.one, solid);
                placed.Add(new Placed(p, keep));
                return true;
            }
            return false;
        }

        // Fenced kitchen garden (BUG-20261214-092856 / -093327): the hamlets are spread out (houses 25-80 m
        // from the fire), so a fence around the hamlet means nothing. The palisade closes a 12 x 8 m garden
        // instead: 9 vertical 4 m sections edge to edge (3 at the back, 2 per side, 2 at the front around a 4 m
        // gate facing the fire), two vegetable beds inside. All or nothing: any section in water, on a slope,
        // within 3 m of a path centreline, on a collider or near a house / door / fire -> try another spot.
        const float PathClearance = 3f;
        const float GardenW = 12f, GardenD = 8f;

        static bool Garden(Vector3 fire, System.Random rnd)
        {
            if (trails == null) return false;
            var half = new Vector3(2f, 1.3f, 0.3f);
            for (int attempt = 0; attempt < 400; attempt++)
            {
                Vector3 c = fire + Ring(rnd, 12f, 40f);
                Vector3 toFire = fire - c; toFire.y = 0f;
                Quaternion frame = Quaternion.LookRotation(toFire.normalized, Vector3.up);   // +Z (front, gate) faces the fire
                if (Height(c.x, c.z) < WaterLevel + 0.3f || Slope(c) > 12f || !Clear(c, 7.5f)) continue;
                var sections = new List<(Vector3 p, Quaternion r)>();
                float hw = GardenW * 0.5f, hd = GardenD * 0.5f;
                for (int i = 0; i < 3; i++) sections.Add((new Vector3(-hw + 2f + 4f * i, 0f, -hd), Quaternion.identity));   // back
                for (int i = 0; i < 2; i++)
                {
                    sections.Add((new Vector3(-hw, 0f, -hd + 2f + 4f * i), Quaternion.Euler(0f, 90f, 0f)));                    // sides
                    sections.Add((new Vector3(hw, 0f, -hd + 2f + 4f * i), Quaternion.Euler(0f, 90f, 0f)));
                }
                sections.Add((new Vector3(-hw + 2f, 0f, hd), Quaternion.identity));                                           // front,
                sections.Add((new Vector3(hw - 2f, 0f, hd), Quaternion.identity));                                            // gate between
                bool ok = true;
                var world = new List<(Vector3 p, Quaternion r)>();
                foreach (var (lp, lr) in sections)
                {
                    Vector3 p = c + frame * lp;
                    Quaternion rot = frame * lr;
                    Vector3 e0 = p + rot * new Vector3(-2f, 0f, 0f), e1 = p + rot * new Vector3(2f, 0f, 0f);
                    if (Height(e0.x, e0.z) < WaterLevel + 0.2f || Height(e1.x, e1.z) < WaterLevel + 0.2f || Slope(p) > 15f
                        || !Free(p, half, rot) || NearSettlement(p)
                        || trails.Distance(p.x, p.z, PathClearance + 1f) < PathClearance
                        || trails.Distance(e0.x, e0.z, PathClearance + 1f) < PathClearance
                        || trails.Distance(e1.x, e1.z, PathClearance + 1f) < PathClearance) { ok = false; break; }
                    world.Add((p, rot));
                }
                if (!ok) continue;
                foreach (var (p0, rot) in world)
                {
                    Vector3 p = p0;
                    p.y = MinHeight(p, rot, half) - 0.05f;          // yaw only: vertical, foot at the lowest corner
                    AddData("Hamlet_Palisade4m", p, rot, new Vector3(1f, Range(rnd, 0.95f, 1.05f), 1f), true);
                }
                for (int k = -1; k <= 1; k += 2)                    // two beds, along the garden width
                {
                    Vector3 p = c + frame * new Vector3(0f, 0f, k * 1.6f - 0.4f);
                    Quaternion rot = frame;
                    p.y = MinHeight(p, rot, new Vector3(1.4f, 0.9f, 0.65f)) - 0.04f;
                    AddData("Hamlet_VegBed", p, rot, Vector3.one, true);
                }
                placed.Add(new Placed(c, 7.5f));
                return true;
            }
            Debug.Log("[Hamlet] No room for a fenced garden near " + fire);
            return false;
        }

        // Giant mushroom-trees on the far horizon: on land, far from every hamlet, spread around.
        static int MushroomTrees(Transform root, List<NPCHamlet> hamlets)
        {
            var group = new GameObject("MushroomTrees").transform;
            group.SetParent(root, false);
            Bounds world = new Bounds();
            bool init = false;
            foreach (Terrain t in Terrain.activeTerrains)
            {
                var b = new Bounds(t.transform.position + t.terrainData.size * 0.5f, t.terrainData.size);
                if (!init) { world = b; init = true; } else world.Encapsulate(b);
            }
            if (!init) return 0;
            var rnd = new System.Random(4242);
            var spots = new List<Vector3>();
            for (int attempt = 0; attempt < 4000 && spots.Count < 8; attempt++)
            {
                var p = new Vector3(Range(rnd, world.min.x + 30f, world.max.x - 30f), 0f, Range(rnd, world.min.z + 30f, world.max.z - 30f));
                float h = Height(p.x, p.z);
                if (h < WaterLevel + 1f || Slope(p) > 20f) continue;
                bool ok = true;
                foreach (NPCHamlet hm in hamlets) if (Flat(hm.transform.position - p) < 160f) { ok = false; break; }
                foreach (Vector3 s in spots) if (Flat(s - p) < 140f) { ok = false; break; }
                if (!ok) continue;
                p.y = h - 0.5f;
                spots.Add(p);
                GameObject tree = PrefabAt("MushroomTree_Giant", group, p, Quaternion.Euler(0f, Range(rnd, 0f, 360f), 0f));
                tree.transform.localScale = Vector3.one * Range(rnd, 0.8f, 1.5f);
            }
            return spots.Count;
        }

        // ---------------------------------------------------------------- data set
        static void AddData(string prefab, Vector3 p, Quaternion r, Vector3 s, bool solid)
        {
            GameObject go = Load(prefab);
            if (go == null) return;
            int index = setPrefabs.IndexOf(go);
            if (index < 0) { setPrefabs.Add(go); index = setPrefabs.Count - 1; }
            PathPropSet.Write(buffer, index, solid ? PathPropSet.FlagSolid : (byte)0, p, r, s);
        }

        /// <summary>A pack prop, or null when its pack is not on this machine (said once).</summary>
        static GameObject LoadOptional(string name)
        {
            bool known = cache.ContainsKey(name);
            GameObject go = Load(name);
            if (go == null && !known) Debug.LogWarning("[Hamlet] Pack prop absent on this machine, skipped: " + name);
            return go;
        }

        static Vector3 Position(int index)
        {
            int o = index * PathPropSet.Stride;
            byte[] d = buffer.GetRange(o + 4, 12).ToArray();
            return new Vector3(System.BitConverter.ToSingle(d, 0), System.BitConverter.ToSingle(d, 4), System.BitConverter.ToSingle(d, 8));
        }

        static void WriteSet(List<PathPropSet.Chunk> chunks)
        {
            if (!AssetDatabase.IsValidFolder(SetFolder)) AssetDatabase.CreateFolder("Assets/Settings", "Hamlets");
            var set = AssetDatabase.LoadAssetAtPath<PathPropSet>(SetPath);
            if (set == null) { set = ScriptableObject.CreateInstance<PathPropSet>(); AssetDatabase.CreateAsset(set, SetPath); }
            set.prefabs = new List<GameObject>(setPrefabs);
            set.chunks = chunks;
            set.data = buffer.ToArray();
            // Zones tuned by hand (Éditer les props) win over the placer: its props there dropped, the hand props added.
            string hand = PropHandLayer.Apply(set);
            if (hand != null) Debug.Log("[Hamlet] " + hand);
            EditorUtility.SetDirty(set);
            AssetDatabase.SaveAssets();

            PathPropRenderer renderer = null;
            foreach (PathPropRenderer r in Object.FindObjectsByType<PathPropRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (r.set == set) renderer = r;
            if (renderer == null) renderer = new GameObject(RendererName).AddComponent<PathPropRenderer>();
            renderer.set = set;
            EditorUtility.SetDirty(renderer);
            SetupNightGlow(renderer);
            renderer.Build();
        }

        // Glowing mushrooms: emission and ground pool only from dusk (muted blue-grey caps, no pool by day).
        static void SetupNightGlow(PathPropRenderer renderer)
        {
            var glow = renderer.GetComponent<PathPropNightGlow>();     // no ??: Unity fake-null
            if (glow == null) glow = renderer.gameObject.AddComponent<PathPropNightGlow>();
            glow.entries.Clear();
            var caps = AssetDatabase.LoadAssetAtPath<Material>("Assets/Models/Props/Rustic/GlowMushrooms/GlowMushrooms.mat");
            var pool = AssetDatabase.LoadAssetAtPath<Material>("Assets/Models/Props/Rustic/GlowMushrooms/GlowMushrooms_Pool.mat");
            if (caps != null)
                glow.entries.Add(new PathPropNightGlow.Entry { material = caps, property = "_EmissionColor",
                                                               day = Color.black, night = caps.GetColor("_EmissionColor") });
            if (pool != null)
            {
                Color c = pool.GetColor("_BaseColor");
                glow.entries.Add(new PathPropNightGlow.Entry { material = pool, property = "_BaseColor",
                                                               day = new Color(0f, 0f, 0f, c.a), night = c });
            }
            EditorUtility.SetDirty(glow);
        }

        // ---------------------------------------------------------------- helpers
        static GameObject PrefabAt(string prefab, Transform parent, Vector3 p, Quaternion r)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(Load(prefab), parent);
            go.transform.SetPositionAndRotation(p, r);
            return go;
        }

        static readonly Dictionary<string, GameObject> cache = new Dictionary<string, GameObject>();
        static GameObject Load(string name)
        {
            GameObject go;
            if (!cache.TryGetValue(name, out go) || go == null)
            {
                string packPath;
                bool pack = PackPrefabs.TryGetValue(name, out packPath);
                go = AssetDatabase.LoadAssetAtPath<GameObject>(pack ? packPath : PrefabDir + name + ".prefab");
                if (go == null && !pack) Debug.LogError("[Hamlet] Missing prefab " + name);
                cache[name] = go;
            }
            return go;
        }

        static Transform GatheringOf(NPCHamlet hm)
        {
            var so = new SerializedObject(hm);
            SerializedProperty p = so.FindProperty("gatheringPoint");
            return p != null ? p.objectReferenceValue as Transform : null;
        }

        // Palisades stay outside every hamlet (hamlets overlap): away from all doors and fires.
        static bool NearSettlement(Vector3 p)
        {
            foreach (NPCHome h in Object.FindObjectsByType<NPCHome>(FindObjectsSortMode.None))
                if (Flat(h.transform.position - p) < 8f || Flat(h.Door - p) < 6f) return true;
            foreach (NPCHamlet hm in Object.FindObjectsByType<NPCHamlet>(FindObjectsSortMode.None))
                if (hm.Campfire != null && Flat(hm.Campfire.transform.position - p) < 10f) return true;
            return false;
        }

        static bool Clear(Vector3 p, float r)
        {
            foreach (Placed q in placed) if (Flat(q.P - p) < q.R + r) return false;
            return true;
        }

        // No scene collider (other than terrain / triggers) in the footprint box.
        static bool Free(Vector3 p, Vector3 half, Quaternion rot, Transform ignore = null)
        {
            Vector3 c = new Vector3(p.x, Height(p.x, p.z) + half.y + 0.2f, p.z);
            foreach (Collider col in Physics.OverlapBox(c, half, rot, ~0, QueryTriggerInteraction.Ignore))
                if (!(col is TerrainCollider) && (ignore == null || !col.transform.IsChildOf(ignore))) return false;
            return true;
        }

        static float MinHeight(Vector3 p, Quaternion rot, Vector3 half)
        {
            float m = Height(p.x, p.z);
            for (int i = 0; i < 4; i++)
            {
                Vector3 c = p + rot * new Vector3((i & 1) == 0 ? -half.x : half.x, 0f, (i & 2) == 0 ? -half.z : half.z);
                m = Mathf.Min(m, Height(c.x, c.z));
            }
            return m;
        }

        static Vector3 Ground(Vector3 p) { p.y = Height(p.x, p.z); return p; }

        static float Height(float x, float z)
        {
            foreach (Terrain t in Terrain.activeTerrains)
            {
                Vector3 o = t.transform.position, s = t.terrainData.size;
                if (x >= o.x && x <= o.x + s.x && z >= o.z && z <= o.z + s.z) return t.SampleHeight(new Vector3(x, 0f, z)) + o.y;
            }
            return -100f;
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

        static Vector3 Ring(System.Random rnd, float rMin, float rMax)
        {
            float a = (float)rnd.NextDouble() * Mathf.PI * 2f;
            float r = Mathf.Sqrt(Range(rnd, rMin * rMin, rMax * rMax));
            return new Vector3(Mathf.Sin(a) * r, 0f, Mathf.Cos(a) * r);
        }

        static float Range(System.Random rnd, float a, float b) => a + (float)rnd.NextDouble() * (b - a);
        static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;

        static int Hash(string s)
        {
            unchecked { int h = 23; foreach (char c in s) h = h * 31 + c; return h & 0x7fffffff; }
        }
    }
}
