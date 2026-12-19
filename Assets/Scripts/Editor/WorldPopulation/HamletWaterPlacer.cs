using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// Drinking water of the hamlets (SPEC_survie §1.5, Lot 2 of the NPC plan): one
    /// <see cref="WaterSource"/> per <see cref="NPCHamlet"/>, under the root "HamletWater".
    ///   - shore within <see cref="ShoreReach"/> of the fire: a Shore source on the last dry ground
    ///     before the visible water (at least <see cref="VisibleDepth"/> deep), on the side nearest the fire;
    ///   - otherwise: an open barrel and a bucket (RPG Medieval Props, URP) a few metres from the fire,
    ///     clear of the houses, the fire seats and any collider; the source stands in front of the barrel.
    /// Re-runnable: the previous root is removed first. No Undo, no terrain edit. Seeded by the hamlet name.
    /// </summary>
    public static class HamletWaterPlacer
    {
        const string RootName = "HamletWater";
        const string BarrelPrefab = "Assets/RPG MEDIEVAL PROPS/UNIVERSAL RENDER PIPELINE/Prefabs/Barel2Open.prefab";
        const string BucketPrefab = "Assets/RPG MEDIEVAL PROPS/UNIVERSAL RENDER PIPELINE/Prefabs/Bucket.prefab";
        const float ShoreReach = 60f;
        const float ShoreStep = 1f;
        const float VisibleDepth = 0.25f;       // water this deep at least is seen (shallower is mud: EcosystemWorld counts 0.2 m)
        const float DryMargin = 0.15f;          // shore point at least this far above the water
        const float MaxBankHeight = 0.6f;       // ...and at most this: a gentle shore, not the top of a bank
        const float MinShoreFromFire = 4f;      // never in the fire ring
        const float BarrelRingMin = 4.5f, BarrelRingMax = 7.5f;
        const float HouseClearance = 4.5f, SeatClearance = 1.6f, DataPropClearance = 1.5f;
        const float MaxSlope = 15f;
        const float DrinkPointDistance = 0.9f;  // the drinker stands this far from the barrel, toward the fire
        static readonly Vector3 BarrelHalf = new Vector3(0.55f, 0.6f, 0.55f);

        [MenuItem("Tools/Claudius/World/Hameaux/Eau - placer", priority = 180)]
        public static void Place()
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("[HamletWater] Not in Play mode."); return; }
            GameObject barrel = AssetDatabase.LoadAssetAtPath<GameObject>(BarrelPrefab);
            GameObject bucket = AssetDatabase.LoadAssetAtPath<GameObject>(BucketPrefab);
            if (barrel == null || bucket == null) { Debug.LogError($"[HamletWater] Prefab missing: {BarrelPrefab} / {BucketPrefab}"); return; }

            Clear();
            Physics.SyncTransforms();
            float water = WorldReliefMenu.FindWaterLevel();
            var root = new GameObject(RootName).transform;
            var hamlets = new List<NPCHamlet>(Object.FindObjectsByType<NPCHamlet>(FindObjectsSortMode.None));
            hamlets.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            FireSeat[] seats = Object.FindObjectsByType<FireSeat>(FindObjectsSortMode.None);
            dataSets = new List<PathPropSet>();
            foreach (PathPropRenderer r in Object.FindObjectsByType<PathPropRenderer>(FindObjectsSortMode.None))
                if (r != null && r.set != null && !dataSets.Contains(r.set)) dataSets.Add(r.set);
            int shores = 0, barrels = 0, failed = 0;

            foreach (NPCHamlet hm in hamlets)
            {
                Vector3 fire = hm.Campfire != null ? hm.Campfire.transform.position : hm.GatheringPoint;
                if (TryShore(fire, water, out Vector3 shore, out Vector3 toWater))
                {
                    var go = new GameObject($"Shore_{hm.name}");
                    go.transform.SetParent(root, false);
                    go.transform.position = shore + toWater * 0.8f;   // the focus: the water's edge
                    var point = new GameObject("DrinkPoint").transform;
                    point.SetParent(go.transform, false);
                    point.position = shore;
                    go.AddComponent<WaterSource>().Setup(WaterSource.Kind.Shore, point);
                    shores++;
                    Debug.Log($"[HamletWater] {hm.name}: shore at {Flat(shore - fire):F0} m");
                    continue;
                }

                var rnd = new System.Random(Hash(hm.name));
                if (!TryBarrelSpot(hm, fire, seats, water, rnd, out Vector3 spot))
                {
                    failed++;
                    Debug.LogWarning($"[HamletWater] {hm.name}: no free spot for the water barrel near the fire.");
                    continue;
                }
                Vector3 toFire = fire - spot;
                toFire.y = 0f;
                toFire.Normalize();
                var group = new GameObject($"Water_{hm.name}");
                group.transform.SetParent(root, false);
                group.transform.position = spot;
                var b = (GameObject)PrefabUtility.InstantiatePrefab(barrel, group.transform);
                b.transform.SetPositionAndRotation(spot, Quaternion.Euler(0f, (float)rnd.NextDouble() * 360f, 0f));
                Vector3 side = Vector3.Cross(Vector3.up, toFire) * (rnd.NextDouble() < 0.5 ? 0.75f : -0.75f);
                Vector3 bucketAt = Ground(spot + side + toFire * 0.2f);
                var k = (GameObject)PrefabUtility.InstantiatePrefab(bucket, group.transform);
                k.transform.SetPositionAndRotation(bucketAt, Quaternion.Euler(0f, (float)rnd.NextDouble() * 360f, 0f));
                var point2 = new GameObject("DrinkPoint").transform;
                point2.SetParent(group.transform, false);
                point2.position = Ground(spot + toFire * DrinkPointDistance);
                group.AddComponent<WaterSource>().Setup(WaterSource.Kind.WaterBarrel, point2);
                barrels++;
            }

            EditorSceneManager.MarkSceneDirty(root.gameObject.scene);
            Debug.Log($"[HamletWater] {hamlets.Count} hamlets: {shores} shores, {barrels} water barrels, {failed} without water.");
        }

        [MenuItem("Tools/Claudius/World/Hameaux/Eau - retirer", priority = 181)]
        public static void Clear()
        {
            NavMeshDirtyZones.MarkHamlets("eau des hameaux");
            foreach (GameObject go in Object.FindObjectsByType<GameObject>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (go != null && go.transform.parent == null && go.name == RootName) Object.DestroyImmediate(go);
        }

        /// <summary>Nearest water within reach of the fire (rings outward), and the last dry ground before it.</summary>
        static bool TryShore(Vector3 fire, float water, out Vector3 shore, out Vector3 toWater)
        {
            shore = toWater = Vector3.zero;
            for (float r = 3f; r <= ShoreReach; r += ShoreStep)
            {
                int samples = Mathf.Max(12, Mathf.CeilToInt(2f * Mathf.PI * r / ShoreStep));
                for (int i = 0; i < samples; i++)
                {
                    float a = i * Mathf.PI * 2f / samples;
                    Vector3 dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    Vector3 p = fire + dir * r;
                    float hp = Height(p.x, p.z);
                    if (hp <= -99f || hp >= water - VisibleDepth) continue;   // off the terrain, dry, or a film of water over mud (BUG-20261218-141245)
                    // Walk back toward the fire to the first dry, gentle ground.
                    for (float back = r - 0.5f; back >= MinShoreFromFire; back -= 0.5f)
                    {
                        Vector3 q = fire + dir * back;
                        float h = Height(q.x, q.z);
                        if (h < water - 0.05f || Slope(q) > 30f) continue;   // the mud at the edge, dry for NPCMovement.IsDryPoint (< 0.1 m)
                        if (h > water + MaxBankHeight) break;   // a bank: not a drinking spot on this side
                        shore = Ground(q);
                        toWater = dir;
                        return true;
                    }
                }
            }
            return false;
        }

        static bool TryBarrelSpot(NPCHamlet hm, Vector3 fire, FireSeat[] seats, float water, System.Random rnd, out Vector3 spot)
        {
            float start = (float)rnd.NextDouble() * 360f;
            for (float r = BarrelRingMin; r <= BarrelRingMax; r += 1f)
            {
                for (int i = 0; i < 16; i++)
                {
                    float a = (start + i * 22.5f) * Mathf.Deg2Rad;
                    Vector3 p = Ground(fire + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r);
                    if (p.y < water + 0.3f || Slope(p) > MaxSlope) continue;
                    if (!ClearOfHouses(hm, p) || !ClearOfSeats(seats, p) || !ClearOfDataProps(p) || !Free(p)) continue;
                    spot = p;
                    return true;
                }
            }
            spot = fire;
            return false;
        }

        static bool ClearOfHouses(NPCHamlet hm, Vector3 p)
        {
            foreach (NPCHome h in hm.Homes)
            {
                if (h == null) continue;
                if (Flat(h.transform.position - p) < HouseClearance || Flat(h.Door - p) < HouseClearance * 0.6f) return false;
            }
            return true;
        }

        static bool ClearOfSeats(FireSeat[] seats, Vector3 p)
        {
            foreach (FireSeat s in seats)
                if (s != null && Flat(s.transform.position - p) < SeatClearance) return false;
            return true;
        }

        static List<PathPropSet> dataSets;

        // No data-only prop (path and hamlet dressing drawn by PathPropRenderer: baskets, beds, piles) there.
        static bool ClearOfDataProps(Vector3 p)
        {
            foreach (PathPropSet set in dataSets)
            {
                foreach (PathPropSet.Chunk c in set.chunks)
                {
                    if (c.bounds.SqrDistance(p) > DataPropClearance * DataPropClearance) continue;
                    for (int i = c.start; i < c.start + c.count; i++)
                        if (Flat(set.Get(i).position - p) < DataPropClearance) return false;
                }
            }
            return true;
        }

        // No scene collider (other than terrain / triggers) where the barrel stands.
        static bool Free(Vector3 p)
        {
            Vector3 c = p + Vector3.up * (BarrelHalf.y + 0.1f);
            foreach (Collider col in Physics.OverlapBox(c, BarrelHalf, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore))
                if (!(col is TerrainCollider)) return false;
            return true;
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

        static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }

        static int Hash(string s)
        {
            unchecked
            {
                int h = (int)2166136261;
                foreach (char c in s) h = (h ^ c) * 16777619;
                return h & 0x7fffffff;
            }
        }
    }
}
