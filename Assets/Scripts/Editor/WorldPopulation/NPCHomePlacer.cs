using System.Collections.Generic;
using System.Text;
using Claudius.EditorTools.Paths;
using Claudius.EditorTools.Vegetation;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// Places the NPC homes (BUG-20261213-204718): settler huts grouped in hamlets
    /// around the settlements (3-6 houses, a campfire and two lanterns each) and
    /// isolated huts along the forest paths (one lantern each). Every site is
    /// flattened locally and cleared of terrain trees, WITHOUT Undo (terrain-wide
    /// Undo snapshots crashed Unity on 2026-12-13): run on a saved scene.
    /// Each hamlet / hut root is registered as a ClearingAnchor of the vegetation
    /// profile so the next forest regen keeps the clearing.
    /// Run before PathDressing (Dress Paths). Re-run: Clear first.
    /// </summary>
    public static class NPCHomePlacer
    {
        const string RootName = "NPCHomes";
        const string CampfirePrefab = "Assets/Prefabs/World/Campfire/Campfire.prefab";
        const int Seed = 4242;

        const float SiteRadius = 5f;           // free disc checked around every house (m)
        const float DefaultPadRadius = 3.5f;   // flattened pad when the prefab is not built yet (dry run)
        const float PadBlend = 4f;             // ramp from the pad to the natural terrain
        const float MaxPadStep = 2.5f;         // height spread under the site accepted before flattening
        const float PathClear = 2.5f;          // free margin beyond the site radius to a path centreline
        const float WaterMargin = 1.2f;
        const float HouseGap = 3f;             // between two site discs
        const int Beds = 2;

        const int IsolatedHuts = 12;
        const float HutPathOffset = 11f;
        const float HutSpacing = 110f;          // between an isolated hut and any other house
        const float HutMinFromSettlement = 80f;
        const float HutSampleEvery = 20f;       // m along the forest paths

        // Settlements grouped into hamlets (zones a few dozen metres apart share one fire).
        static readonly (string[] zones, int houses)[] Hamlets =
        {
            // Zone ids renamed by the de-sci-fi pass (old ids still resolve through ZoneIdAliases).
            (new[] { "Marché", "Maison", "maison_du_guerisseur", "grenier" }, 6),
            // Village of La Grange (village_fusion, 2026-12-18): Le Perche and the Ancien Obélisque merged into it, three
            // quarters, one hamlet (key "grange"); the other names become its MergedZoneIds (save migration, HamletMerges).
            (new[] { "grange", "forge", "Ancien Obelisque", "Le Perche" }, 10),
            (new[] { "Ancien labyrinthe" }, 3), (new[] { "Temple" }, 3),
            (new[] { "L'Oratoire" }, 3), (new[] { "poste_de_garde" }, 3), (new[] { "herboristerie" }, 3),
            (new[] { "Maison du charpentier" }, 3),
        };

        [MenuItem("Tools/Claudius/World/Hameaux/Maisons PNJ - plan (essai à blanc)", priority = 100)]
        static void PlanMenu() => Debug.Log(Run(false));

        [MenuItem("Tools/Claudius/World/Hameaux/Maisons PNJ - placer", priority = 101)]
        static void PlaceMenu() { Debug.Log(Run(true)); NavMeshDirtyZones.MarkHamlets("maisons PNJ"); }

        [MenuItem("Tools/Claudius/World/Hameaux/Maisons PNJ - retirer", priority = 102)]
        static void ClearMenu()
        {
            GameObject root = GameObject.Find("/" + RootName);
            NavMeshDirtyZones.MarkHamlets("maisons PNJ retirées");
            if (root != null) Object.DestroyImmediate(root);
            RemoveAnchors(LoadProfile());
            AssetDatabase.SaveAssets();
            Debug.Log("[Homes] Cleared (the flattened pads stay).");
        }

        // ------------------------------------------------------------------ planning

        class Site
        {
            public Vector3 position;
            public float yaw;                 // degrees
            public GameObject prefab;
            public float padRadius;
        }

        class HamletPlan
        {
            public string name, zone;
            public string[] zones;            // every zone of the group (the others than 'zone' are merged hamlets)
            public Vector3 centre;
            public readonly List<Site> houses = new List<Site>();
            public Site fire;
            public readonly List<Site> lanterns = new List<Site>();
        }

        class Context
        {
            public PathSectionSampler sampler;
            public CentrelineIndex centreline;
            public float water;
            public readonly List<Bounds> colliders = new List<Bounds>();
            public readonly List<(Vector3 p, float r)> taken = new List<(Vector3, float)>();
            public QuestZone[] zones;
            public System.Random rnd = new System.Random(Seed);
            public GameObject[] houses;
            public GameObject lantern, campfire;
        }

        public static string Run(bool apply)
        {
            var report = new StringBuilder("[Homes] " + (apply ? "Place" : "Plan (dry run)") + "\n");
            if (apply && GameObject.Find("/" + RootName) != null)
                return report.Append("A '" + RootName + "' root already exists: run Clear first.").ToString();

            Context ctx = BuildContext(report, apply);
            if (ctx == null) return report.ToString();

            var plans = new List<HamletPlan>();
            int houses = 0;
            foreach (var group in Hamlets)
            {
                HamletPlan plan = PlanHamlet(ctx, group.zones, group.houses);
                if (plan == null) { report.AppendLine("  " + string.Join("+", group.zones) + ": zone not found"); continue; }
                plans.Add(plan);
                houses += plan.houses.Count;
                report.AppendFormat("  {0}: {1}/{2} houses, fire {3}, {4} lanterns\n", plan.name, plan.houses.Count,
                    group.houses, plan.fire != null ? plan.fire.position.ToString("F0") : "none", plan.lanterns.Count);
            }
            List<(Site hut, Site lamp)> huts = PlanHuts(ctx);
            report.AppendFormat("  isolated huts: {0}/{1}\n", huts.Count, IsolatedHuts);
            report.AppendFormat("TOTAL houses {0} ({1} in hamlets + {2} isolated), beds {3}\n",
                houses + huts.Count, houses, huts.Count, (houses + huts.Count) * Beds);

            if (apply) Place(ctx, plans, huts, report);
            return report.ToString();
        }

        static Context BuildContext(StringBuilder report, bool apply)
        {
            var network = Object.FindFirstObjectByType<WorldPathNetwork>();
            if (network == null) { report.AppendLine("No WorldPathNetwork in the scene."); return null; }
            var ctx = new Context();
            ctx.sampler = new PathSectionSampler(network, PathDressingSettings.LoadOrCreate(), WorldReliefMenu.FindWaterLevel());
            ctx.centreline = new CentrelineIndex(ctx.sampler);
            ctx.water = ctx.sampler.WaterLevel;
            ctx.zones = Object.FindObjectsByType<QuestZone>(FindObjectsSortMode.None);

            foreach (Collider c in Object.FindObjectsByType<Collider>(FindObjectsSortMode.None))
            {
                if (c is TerrainCollider || c.isTrigger || !c.enabled) continue;
                if (c.bounds.size.magnitude > 200f) continue;
                if (c.GetComponentInParent<NPCRoutine>() != null || c.transform.root.name == "PathDressing") continue;
                ctx.colliders.Add(c.bounds);
            }

            ctx.houses = new GameObject[SettlerPrefabFactory.Houses.Length];
            for (int i = 0; i < ctx.houses.Length; i++)
                ctx.houses[i] = AssetDatabase.LoadAssetAtPath<GameObject>(SettlerPrefabFactory.PrefabPath(SettlerPrefabFactory.Houses[i]));
            ctx.lantern = AssetDatabase.LoadAssetAtPath<GameObject>(SettlerPrefabFactory.PrefabPath(SettlerPrefabFactory.Lantern));
            ctx.campfire = AssetDatabase.LoadAssetAtPath<GameObject>(CampfirePrefab);
            bool missing = ctx.lantern == null || ctx.campfire == null || System.Array.Exists(ctx.houses, h => h == null);
            if (missing)
            {
                report.AppendLine("Prefabs missing (Build Settler prefabs first)" + (apply ? ": aborted." : ": dry run with default pads."));
                if (apply) return null;
            }
            return ctx;
        }

        static float H(float x, float z) => TerrainQuery.Height(x, z);

        /// <summary>Free site: above water, near-flat enough to flatten, off paths, colliders and other sites.</summary>
        static bool Free(Context ctx, Vector3 p, float r, float pathClear = PathClear)
        {
            float h = H(p.x, p.z);
            if (float.IsNaN(h) || h < ctx.water + WaterMargin) return false;
            float lo = h, hi = h;
            for (int a = 0; a < 8; a++)
            {
                Vector3 q = p + Quaternion.Euler(0f, a * 45f, 0f) * Vector3.forward * r;
                float hh = H(q.x, q.z);
                if (float.IsNaN(hh) || hh < ctx.water + WaterMargin - 0.4f) return false;
                lo = Mathf.Min(lo, hh); hi = Mathf.Max(hi, hh);
            }
            if (hi - lo > MaxPadStep) return false;
            if (ctx.centreline.Distance(p.x, p.z, r + pathClear + 1f) < r + pathClear) return false;
            foreach (var t in ctx.taken)
                if (Flat(t.p - p).magnitude < r + t.r + HouseGap) return false;
            var box = new Bounds(new Vector3(p.x, h + 3f, p.z), new Vector3(r * 2f, 6f, r * 2f));
            foreach (Bounds b in ctx.colliders)
                if (b.Intersects(box)) return false;
            return true;
        }

        static Vector2 Flat(Vector3 v) => new Vector2(v.x, v.z);

        static Site MakeHouse(Context ctx, Vector3 p, Vector3 facing)
        {
            GameObject prefab = ctx.houses[ctx.rnd.Next(ctx.houses.Length)];
            return new Site
            {
                position = new Vector3(p.x, H(p.x, p.z), p.z),
                prefab = prefab,
                yaw = DoorYaw(prefab, facing),
                padRadius = prefab != null ? PadRadius(prefab) : DefaultPadRadius,
            };
        }

        /// <summary>Yaw that turns the prefab's door (DoorPoint, seen from the pivot) toward 'facing'.</summary>
        static float DoorYaw(GameObject prefab, Vector3 facing)
        {
            float want = Mathf.Atan2(facing.x, facing.z) * Mathf.Rad2Deg;
            NPCHome home = prefab != null ? prefab.GetComponent<NPCHome>() : null;
            if (home == null) return want;
            Vector3 door = home.Door - prefab.transform.position;
            return want - Mathf.Atan2(door.x, door.z) * Mathf.Rad2Deg;
        }

        static float PadRadius(GameObject prefab)
        {
            // Prefab assets have no valid Renderer.bounds: use the meshes, in root space.
            float r = 0f;
            Matrix4x4 toRoot = prefab.transform.worldToLocalMatrix;
            foreach (MeshFilter mf in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                Bounds b = mf.sharedMesh.bounds;
                Matrix4x4 m = toRoot * mf.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 q = m.MultiplyPoint3x4(corner);
                    r = Mathf.Max(r, new Vector2(q.x, q.z).magnitude);
                }
            }
            return r > 0f ? r * 0.85f : DefaultPadRadius;
        }

        static HamletPlan PlanHamlet(Context ctx, string[] names, int want)
        {
            Vector3 centre = Vector3.zero;
            float radius = 0f;
            int n = 0;
            string zone = null;
            foreach (QuestZone z in ctx.zones)
                foreach (string name in names)
                    if (ZoneIdAliases.Same(z.zoneName, name))
                    {
                        centre += z.transform.position; radius = Mathf.Max(radius, z.spawnRadius); n++;
                        if (zone == null || System.Array.IndexOf(names, name) < System.Array.IndexOf(names, zone)) zone = name;
                    }
            if (n == 0) return null;
            centre /= n;
            string label = Sanitize(names[0]);
            label = char.ToUpperInvariant(label[0]) + label.Substring(1); // "grange" -> Hamlet_Grange
            var plan = new HamletPlan { name = "Hamlet_" + label, zone = zone, zones = names, centre = centre };

            for (int ring = 0; ring < 12 && plan.houses.Count < want; ring++)
            {
                float r = radius + 14f + ring * 7f;
                for (int k = 0; k < 36 && plan.houses.Count < want; k++)
                {
                    Vector3 p = centre + Quaternion.Euler(0f, (float)(ctx.rnd.NextDouble() * 360.0), 0f) * Vector3.forward * r;
                    if (!Free(ctx, p, SiteRadius)) continue;
                    ctx.taken.Add((p, SiteRadius));
                    plan.houses.Add(MakeHouse(ctx, p, centre - p));
                }
            }
            if (plan.houses.Count == 0) return plan;

            // Campfire among the houses (their centroid), then a lantern between it and the first houses.
            Vector3 among = Vector3.zero;
            foreach (Site h in plan.houses) among += h.position;
            among /= plan.houses.Count;
            for (int k = 0; k < 160 && plan.fire == null; k++)
            {
                Vector3 p = among + Quaternion.Euler(0f, (float)(ctx.rnd.NextDouble() * 360.0), 0f) * Vector3.forward
                            * ((float)ctx.rnd.NextDouble() * (4f + k * 0.2f));
                if (!Free(ctx, p, 2.5f, 1.5f)) continue;
                ctx.taken.Add((p, 2.5f));
                plan.fire = new Site { position = new Vector3(p.x, H(p.x, p.z), p.z), padRadius = 2f };
            }
            Vector3 hub = plan.fire != null ? plan.fire.position : centre;
            for (int i = 0; i < plan.houses.Count && plan.lanterns.Count < 2; i++)
                foreach (float f in new[] { 0.55f, 0.4f, 0.7f, 0.3f })
                {
                    Vector3 p = Vector3.Lerp(hub, plan.houses[i].position, f);
                    if (!Free(ctx, p, 0.6f, 0.8f)) continue;
                    ctx.taken.Add((p, 0.6f));
                    plan.lanterns.Add(new Site { position = new Vector3(p.x, H(p.x, p.z), p.z), yaw = (float)(ctx.rnd.NextDouble() * 360.0) });
                    break;
                }
            return plan;
        }

        static List<(Site, Site)> PlanHuts(Context ctx)
        {
            var huts = new List<(Site, Site)>();
            int every = Mathf.Max(1, Mathf.RoundToInt(HutSampleEvery / PathSectionSampler.Step));
            foreach (List<PathSample> path in ctx.sampler.Paths)
            {
                for (int i = every; i < path.Count && huts.Count < IsolatedHuts; i += every)
                {
                    PathSample s = path[i];
                    if (s.section != PathSection.Forest) continue;
                    if (NearSettlement(ctx, s.position) || NearHouse(ctx, s.position, HutSpacing)) continue;
                    for (int side = -1; side <= 1; side += 2)
                    {
                        Vector3 p = s.position + s.Right * (side * HutPathOffset);
                        if (!Free(ctx, p, SiteRadius)) continue;
                        ctx.taken.Add((p, SiteRadius));
                        Site hut = MakeHouse(ctx, p, s.position - p);
                        // lantern beside the door, toward the path
                        Vector3 towardPath = (s.position - p).normalized;
                        Vector3 lp = p + towardPath * (hut.padRadius + 0.8f) + s.direction * 1.6f;
                        Site lamp = null;
                        if (Free(ctx, lp, 0.6f, 0.8f))
                        {
                            ctx.taken.Add((lp, 0.6f));
                            lamp = new Site { position = new Vector3(lp.x, H(lp.x, lp.z), lp.z), yaw = hut.yaw };
                        }
                        huts.Add((hut, lamp));
                        break;
                    }
                }
            }
            return huts;
        }

        static bool NearSettlement(Context ctx, Vector3 p)
        {
            foreach (QuestZone z in ctx.zones)
                if (!z.IsWild && Flat(z.transform.position - p).magnitude < HutMinFromSettlement) return true;
            return false;
        }

        static bool NearHouse(Context ctx, Vector3 p, float distance)
        {
            foreach (var t in ctx.taken)
                if (t.r >= SiteRadius && Flat(t.p - p).magnitude < distance) return true;
            return false;
        }

        static string Sanitize(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s) sb.Append(char.IsLetterOrDigit(c) ? c : '_');
            return sb.ToString();
        }

        // ------------------------------------------------------------------ placement

        static void Place(Context ctx, List<HamletPlan> plans, List<(Site hut, Site lamp)> huts, StringBuilder report)
        {
            var root = new GameObject(RootName);
            int removedTrees = 0;
            var anchors = new List<ClearingAnchor>();

            foreach (HamletPlan plan in plans)
            {
                if (plan.houses.Count == 0) continue;
                var hamletGo = new GameObject(plan.name);
                hamletGo.transform.SetParent(root.transform, false);
                hamletGo.transform.position = plan.fire != null ? plan.fire.position : plan.centre;
                var hamlet = hamletGo.AddComponent<NPCHamlet>();

                var homes = new List<NPCHome>();
                float extent = 0f;
                foreach (Site s in plan.houses)
                {
                    removedTrees += PrepareGround(s.position, s.padRadius, out float y);
                    s.position.y = y;
                    NPCHome home = Spawn(s.prefab, s.position, s.yaw, hamletGo.transform).GetComponent<NPCHome>();
                    if (home != null) { home.Setup(DoorOf(home), Beds, hamlet, plan.zone); homes.Add(home); }
                    extent = Mathf.Max(extent, Flat(s.position - hamletGo.transform.position).magnitude + s.padRadius);
                }

                Campfire fire = null;
                Transform gathering = null;
                if (plan.fire != null)
                {
                    removedTrees += PrepareGround(plan.fire.position, plan.fire.padRadius, out float y);
                    plan.fire.position.y = y;
                    fire = Spawn(ctx.campfire, plan.fire.position, 0f, hamletGo.transform).GetComponent<Campfire>();
                    gathering = new GameObject("GatheringPoint").transform;
                    gathering.SetParent(hamletGo.transform, false);
                    gathering.position = plan.fire.position + Vector3.forward * 2.5f;
                }
                var lamps = new List<NightLight>();
                foreach (Site s in plan.lanterns)
                {
                    removedTrees += ClearTrees(s.position, 1.5f);
                    NightLight l = Spawn(ctx.lantern, s.position, s.yaw, hamletGo.transform).GetComponent<NightLight>();
                    if (l != null) lamps.Add(l);
                }
                hamlet.Setup(plan.zone, gathering, fire, lamps, homes);
                hamlet.SetMergedZoneIds(plan.zones);   // the group's other zones (SetMergedZoneIds skips plan.zone)
                anchors.Add(new ClearingAnchor { objectName = plan.name, radius = extent + 4f });
            }

            var hutsGo = new GameObject("IsolatedHuts");
            hutsGo.transform.SetParent(root.transform, false);
            for (int i = 0; i < huts.Count; i++)
            {
                (Site s, Site lamp) = huts[i];
                removedTrees += PrepareGround(s.position, s.padRadius, out float y);
                s.position.y = y;
                GameObject go = Spawn(s.prefab, s.position, s.yaw, hutsGo.transform);
                go.name = "Hut_" + (i + 1).ToString("00");
                NPCHome home = go.GetComponent<NPCHome>();
                if (home != null) home.Setup(DoorOf(home), Beds, null, "");
                if (lamp != null)
                {
                    removedTrees += ClearTrees(lamp.position, 1.5f);
                    lamp.position.y = H(lamp.position.x, lamp.position.z);
                    Spawn(ctx.lantern, lamp.position, lamp.yaw, go.transform);
                }
                anchors.Add(new ClearingAnchor { objectName = go.name, radius = s.padRadius + 4f });
            }

            VegetationScatterProfile profile = LoadProfile();
            if (profile != null)
            {
                RemoveAnchors(profile);
                profile.exclusions.anchors.AddRange(anchors);
                EditorUtility.SetDirty(profile);
            }
            foreach (Terrain t in Terrain.activeTerrains) EditorUtility.SetDirty(t.terrainData);
            AssetDatabase.SaveAssets();   // TerrainData + profile; the scene is saved by the user
            report.AppendFormat("Placed. {0} terrain trees removed, {1} clearing anchors. Save the scene.\n",
                removedTrees, anchors.Count);
        }

        static Transform DoorOf(NPCHome home)
        {
            foreach (Transform t in home.GetComponentsInChildren<Transform>(true))
                if (t.name == "DoorPoint") return t;
            return null;
        }

        static GameObject Spawn(GameObject prefab, Vector3 position, float yaw, Transform parent)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            return go;
        }

        /// <summary>Flattens a pad (no Undo) and clears trees over pad + ramp, grass on the pad. Returns removed trees.</summary>
        static int PrepareGround(Vector3 p, float padRadius, out float height)
        {
            float sum = 0f; int n = 0;
            for (int a = 0; a < 8; a++)
            {
                Vector3 q = p + Quaternion.Euler(0f, a * 45f, 0f) * Vector3.forward * (padRadius * 0.6f);
                float h = H(q.x, q.z);
                if (!float.IsNaN(h)) { sum += h; n++; }
            }
            height = n > 0 ? sum / n : H(p.x, p.z);
            VillageTerrainShaper.Flatten(Terrain.activeTerrains, p, padRadius + 1f, PadBlend, height, recordUndo: false);
            ClearDetails(p, padRadius + 1f);
            return ClearTrees(p, padRadius + 1f + PadBlend + 1f);
        }

        /// <summary>Removes terrain trees (and rocks) in the disc; the others keep their height (no snap).</summary>
        static int ClearTrees(Vector3 c, float r)
        {
            int removed = 0;
            foreach (Terrain t in Terrain.activeTerrains)
            {
                TerrainData data = t.terrainData;
                Vector3 origin = t.transform.position, size = data.size;
                if (!TerrainEditing.Overlaps(t, TerrainEditing.Square(c, r))) continue;
                TreeInstance[] trees = data.treeInstances;
                var kept = new List<TreeInstance>(trees.Length);
                foreach (TreeInstance tree in trees)
                {
                    float dx = origin.x + tree.position.x * size.x - c.x, dz = origin.z + tree.position.z * size.z - c.z;
                    if (dx * dx + dz * dz < r * r) removed++;
                    else kept.Add(tree);
                }
                if (kept.Count != trees.Length) data.SetTreeInstances(kept.ToArray(), false);
            }
            return removed;
        }

        static void ClearDetails(Vector3 c, float r)
        {
            foreach (Terrain t in Terrain.activeTerrains)
            {
                TerrainData data = t.terrainData;
                int res = data.detailResolution;
                if (res <= 0 || !TerrainEditing.Patch(t, TerrainEditing.Square(c, r), res, res, out RectInt cells)) continue;
                Vector3 origin = t.transform.position, size = data.size;
                for (int layer = 0; layer < data.detailPrototypes.Length; layer++)
                {
                    int[,] map = data.GetDetailLayer(cells.x, cells.y, cells.width, cells.height, layer);
                    bool changed = false;
                    for (int z = 0; z < cells.height; z++)
                        for (int x = 0; x < cells.width; x++)
                        {
                            if (map[z, x] == 0) continue;
                            float dx = origin.x + (cells.x + x + 0.5f) / res * size.x - c.x;
                            float dz = origin.z + (cells.y + z + 0.5f) / res * size.z - c.z;
                            if (dx * dx + dz * dz >= r * r) continue;
                            map[z, x] = 0; changed = true;
                        }
                    if (changed) data.SetDetailLayer(cells.x, cells.y, layer, map);
                }
            }
        }

        static VegetationScatterProfile LoadProfile() =>
            AssetDatabase.LoadAssetAtPath<VegetationScatterProfile>(VegetationMenu.DefaultProfilePath);

        static void RemoveAnchors(VegetationScatterProfile profile)
        {
            if (profile == null) return;
            profile.exclusions.anchors.RemoveAll(a => a != null && a.objectName != null
                && (a.objectName.StartsWith("Hamlet_") || a.objectName.StartsWith("Hut_")));
            EditorUtility.SetDirty(profile);
        }
    }
}
