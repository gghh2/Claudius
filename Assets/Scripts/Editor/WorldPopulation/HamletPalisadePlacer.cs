using System.Collections.Generic;
using Claudius.EditorTools.Paths;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// Palisades on the hamlets most exposed to the night raids (SPEC_menace_hameaux, user decision 7):
    /// for each hamlet of <see cref="HamletThreatConfig.PalisadedHamlets"/>, an arc of
    /// « Hamlet_Palisade4m » sections a few metres beyond its outermost house, facing the nearest
    /// predator territory (±55°), with a gap every fourth section and wherever a path, a door, a house,
    /// water or a steep slope is. Scene prefab instances under the root « HamletPalisades » (the
    /// palisade gives the hamlet its guard bonus in <see cref="HamletThreats"/>).
    /// Re-runnable: the previous palisades are removed first. No Undo, no terrain edit; the scene is
    /// marked dirty, not saved.
    /// </summary>
    public static class HamletPalisadePlacer
    {
        const string RootName = "HamletPalisades";
        const string PrefabPath = "Assets/Prefabs/Props/Rustic/Hamlet_Palisade4m.prefab";
        const float SectionLength = 4f;
        const float HalfArcDegrees = 55f;
        const float Margin = 7f, MinRadius = 16f, MaxRadius = 42f;
        const int GateEvery = 4;                 // every 4th section left open (a gate, and room for the NPCs)
        const float PathClearance = 3.5f, DoorClearance = 6f, HomeClearance = 7f, FireClearance = 10f;
        const float WaterMargin = 0.3f, MaxSlope = 15f;

        [MenuItem("Tools/Claudius/World/Hameaux/Palissades - placer", priority = 160)]
        public static void Place()
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("[Hamlet] Not in Play mode."); return; }
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab == null) { Debug.LogError("[Hamlet] Missing prefab " + PrefabPath); return; }
            Clear();
            Physics.SyncTransforms();

            var network = Object.FindFirstObjectByType<WorldPathNetwork>();
            CentrelineIndex trails = network != null
                ? new CentrelineIndex(new PathSectionSampler(network, PathDressingSettings.LoadOrCreate(), WorldReliefMenu.FindWaterLevel()))
                : null;
            if (trails == null) Debug.LogWarning("[Hamlet] No WorldPathNetwork: palisades placed without path gaps.");
            float water = WorldReliefMenu.FindWaterLevel();

            var hamlets = new List<NPCHamlet>(Object.FindObjectsByType<NPCHamlet>(FindObjectsSortMode.None));
            var homes = Object.FindObjectsByType<NPCHome>(FindObjectsSortMode.None);
            var root = new GameObject(RootName).transform;
            int total = 0;
            foreach (PalisadeSite site in HamletThreatConfig.PalisadedHamlets)
            {
                NPCHamlet hm = hamlets.Find(h => HamletStores.KeyOf(h) == site.zoneId);
                if (hm == null) { Debug.LogWarning("[Hamlet] No hamlet " + site.zoneId + " for a palisade"); continue; }
                Vector3 centre = hm.Campfire != null ? hm.Campfire.transform.position : hm.GatheringPoint;
                float reach = 6f;
                foreach (NPCHome home in hm.Homes) if (home != null) reach = Mathf.Max(reach, Flat(home.transform.position - centre));
                float radius = Mathf.Clamp(reach + Margin, MinRadius, MaxRadius);
                Vector3 towards = new Vector3(site.threatX - centre.x, 0f, site.threatZ - centre.z);
                if (towards.sqrMagnitude < 1f) towards = Vector3.forward;
                float baseYaw = Mathf.Atan2(towards.x, towards.z) * Mathf.Rad2Deg;

                var group = new GameObject(hm.name).transform;
                group.SetParent(root, false);
                float step = SectionLength / radius * Mathf.Rad2Deg;
                int count = Mathf.FloorToInt(2f * HalfArcDegrees / step);
                int placed = 0;
                for (int i = 0; i <= count; i++)
                {
                    if (i % GateEvery == GateEvery - 1) continue;
                    float yaw = baseYaw - HalfArcDegrees + i * step;
                    Vector3 dir = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
                    Vector3 p = centre + dir * radius;
                    Quaternion rot = Quaternion.LookRotation(-dir, Vector3.up);   // the section runs along the arc, face to the hamlet
                    Vector3 e0 = p + rot * new Vector3(-SectionLength * 0.5f, 0f, 0f), e1 = p + rot * new Vector3(SectionLength * 0.5f, 0f, 0f);
                    if (!Ground(p, out float y) || !Ground(e0, out float y0) || !Ground(e1, out float y1)) continue;
                    if (Mathf.Min(y, Mathf.Min(y0, y1)) < water + WaterMargin || Slope(p) > MaxSlope) continue;
                    if (trails != null && (trails.Distance(p.x, p.z, PathClearance + 1f) < PathClearance
                                           || trails.Distance(e0.x, e0.z, PathClearance + 1f) < PathClearance
                                           || trails.Distance(e1.x, e1.z, PathClearance + 1f) < PathClearance)) continue;
                    if (NearSettlement(p, homes, hamlets) || NearSettlement(e0, homes, hamlets) || NearSettlement(e1, homes, hamlets)) continue;
                    if (!Free(p, rot)) continue;
                    p.y = Mathf.Min(y, Mathf.Min(y0, y1)) - 0.05f;   // vertical, foot at the lowest end
                    var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, group);
                    go.transform.SetPositionAndRotation(p, rot);
                    placed++;
                }
                total += placed;
                Debug.Log($"[Hamlet] Palisade of {site.zoneId}: {placed} sections at {radius:F0} m, facing ({site.threatX:F0}, {site.threatZ:F0})");
            }
            EditorSceneManager.MarkSceneDirty(root.gameObject.scene);
            Debug.Log($"[Hamlet] {total} palisade sections placed under {RootName} (scene not saved)");
        }

        [MenuItem("Tools/Claudius/World/Hameaux/Palissades - retirer", priority = 161)]
        public static void Clear()
        {
            NavMeshDirtyZones.MarkHamlets("palissades");
            GameObject old;
            while ((old = GameObject.Find(RootName)) != null) Object.DestroyImmediate(old);
        }

        static bool NearSettlement(Vector3 p, NPCHome[] homes, List<NPCHamlet> hamlets)
        {
            foreach (NPCHome h in homes)
                if (h != null && (Flat(h.transform.position - p) < HomeClearance || Flat(h.Door - p) < DoorClearance)) return true;
            foreach (NPCHamlet hm in hamlets)
                if (hm.Campfire != null && Flat(hm.Campfire.transform.position - p) < FireClearance) return true;
            return false;
        }

        // No scene collider (other than terrain / triggers) where the section stands.
        static bool Free(Vector3 p, Quaternion rot)
        {
            var half = new Vector3(SectionLength * 0.5f, 1.2f, 0.3f);
            Ground(p, out float y);
            var c = new Vector3(p.x, y + half.y + 0.2f, p.z);
            foreach (Collider col in Physics.OverlapBox(c, half, rot, ~0, QueryTriggerInteraction.Ignore))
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

        static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;
    }
}
