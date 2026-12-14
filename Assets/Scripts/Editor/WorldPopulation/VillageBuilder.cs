using System.Collections.Generic;
using UnityEngine;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// Builds one village on already flattened ground: buildings on a ring around
    /// a small square, all facing it, props (lamps along the paths, benches and
    /// boards on the square, crates by the houses) and the village QuestZone that
    /// WorldNPCPopulator fills with AI NPCs.
    /// </summary>
    public static class VillageBuilder
    {
        const float BuildingSink = 0.3f;
        const float PropSink = 0.05f;
        const float Gap = 2f;              // min free space between two objects (m)
        const int PushSteps = 6;
        const float PushStep = 3f;

        public class Result
        {
            public GameObject Root;
            public List<Vector3> BuildingPositions = new List<Vector3>();
            public int BuildingCount;
            public int PropCount;
        }

        struct Placed
        {
            public Vector3 Position;
            public float Radius;
            public BuildingRole Role;
            public bool IsBuilding;
        }

        public static Result Build(VillagePlan v, Transform parent, WorldPopulationSettings s, IWorldHeightField ground, System.Random rng)
        {
            var center = new Vector3(v.Center.x, ground.Height(v.Center.x, v.Center.z), v.Center.z);
            var result = new Result { Root = ScenePlacement.CreateEmpty(v.ObjectName, parent, center) };
            var placed = new List<Placed>();

            if (s.villageCampfire) PlaceCampfire(s, ground, rng, center, result.Root.transform, placed);

            Transform buildings = ScenePlacement.CreateEmpty("Buildings", result.Root.transform, center).transform;
            PlaceBuildings(v, s, ground, rng, center, buildings, placed, result);

            Transform props = ScenePlacement.CreateEmpty("Props", result.Root.transform, center).transform;
            foreach (PropEntry entry in s.props)
            {
                if (entry.prefab == null) continue;
                int count = WorldPopulationPlanner.Range(rng, entry.countRange);
                for (int i = 0; i < count; i++)
                    if (PlaceProp(entry, i, count, v, s, ground, rng, center, props, placed)) result.PropCount++;
            }

            CreateQuestZone(v, s, center, result.Root.transform);
            return result;
        }

        static void PlaceBuildings(VillagePlan v, WorldPopulationSettings s, IWorldHeightField ground, System.Random rng,
                                   Vector3 center, Transform parent, List<Placed> placed, Result result)
        {
            List<BuildingEntry> picks = PickBuildings(s, v.BuildingCount, rng);
            float step = Mathf.PI * 2f / Mathf.Max(1, picks.Count);
            float start = WorldPopulationPlanner.Range(rng, 0f, Mathf.PI * 2f);

            for (int i = 0; i < picks.Count; i++)
            {
                BuildingEntry entry = picks[i];
                float angle = start + i * step + WorldPopulationPlanner.Range(rng, -0.2f, 0.2f) * step;
                float radius = v.RingRadius + WorldPopulationPlanner.Range(rng, -2f, 3f);
                Vector3 dir = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                Vector3 pos = center + dir * radius;
                float yaw = ScenePlacement.YawTowards(pos, center) + entry.yawOffset;
                float scale = WorldPopulationPlanner.Range(rng, entry.scaleRange.x, entry.scaleRange.y);

                GameObject go = ScenePlacement.Spawn(entry.prefab, parent, pos, yaw, scale, ground, BuildingSink, entry.material);
                float r = ScenePlacement.FootprintRadius(go);
                for (int k = 0; k < PushSteps && Overlaps(pos, r, placed); k++)
                {
                    pos += dir * PushStep;   // crowded ring: push the building outwards
                    go.transform.position = new Vector3(pos.x, go.transform.position.y, pos.z);
                    ScenePlacement.RestOnGround(go, ground, BuildingSink);
                }
                go.name = entry.prefab.name + "_" + (i + 1);
                AddNightLight(go);
                placed.Add(new Placed { Position = pos, Radius = r, Role = entry.role, IsBuilding = true });
                result.BuildingPositions.Add(pos);
                result.BuildingCount++;
            }
        }

        /// <summary>About 60 % houses, at most one landmark (big villages only), the rest utilities.</summary>
        static List<BuildingEntry> PickBuildings(WorldPopulationSettings s, int count, System.Random rng)
        {
            var usable = s.buildings.FindAll(b => b.prefab != null && b.weight > 0f);
            var used = new Dictionary<BuildingEntry, int>();
            var result = new List<BuildingEntry>();

            if (count >= 7) Add(result, used, PickWeighted(usable, used, rng, BuildingRole.Landmark, true));
            int houses = Mathf.CeilToInt(count * 0.6f);
            int houseCount = 0;
            while (result.Count < count)
            {
                BuildingRole role = houseCount < houses ? BuildingRole.House : BuildingRole.Utility;
                BuildingEntry e = PickWeighted(usable, used, rng, role, true)
                               ?? PickWeighted(usable, used, rng, BuildingRole.House, true)
                               ?? PickWeighted(usable, used, rng, BuildingRole.Utility, true)
                               ?? PickWeighted(usable, used, rng, BuildingRole.House, false);
                if (e == null) break;
                if (e.role == BuildingRole.House) houseCount++;
                Add(result, used, e);
            }
            WorldPopulationPlanner.Shuffle(result, rng);
            return result;
        }

        static void Add(List<BuildingEntry> list, Dictionary<BuildingEntry, int> used, BuildingEntry e)
        {
            if (e == null) return;
            list.Add(e);
            int n;
            used.TryGetValue(e, out n);
            used[e] = n + 1;
        }

        static BuildingEntry PickWeighted(List<BuildingEntry> entries, Dictionary<BuildingEntry, int> used, System.Random rng,
                                          BuildingRole role, bool respectMax)
        {
            float total = 0f;
            var pool = new List<BuildingEntry>();
            foreach (BuildingEntry e in entries)
            {
                int n;
                used.TryGetValue(e, out n);
                if (e.role != role || (respectMax && n >= e.maxPerVillage)) continue;
                pool.Add(e);
                total += e.weight;
            }
            float roll = (float)rng.NextDouble() * total;
            foreach (BuildingEntry e in pool)
            {
                roll -= e.weight;
                if (roll <= 0f) return e;
            }
            return pool.Count > 0 ? pool[pool.Count - 1] : null;
        }

        static bool PlaceProp(PropEntry entry, int index, int count, VillagePlan v, WorldPopulationSettings s,
                              IWorldHeightField ground, System.Random rng, Vector3 center, Transform parent, List<Placed> placed)
        {
            float scale = WorldPopulationPlanner.Range(rng, entry.scaleRange.x, entry.scaleRange.y);
            for (int attempt = 0; attempt < 8; attempt++)
            {
                Vector3 pos;
                float yaw;
                if (!ChooseSpot(entry.placement, index, count, attempt, s, rng, center, placed, out pos, out yaw)) return false;

                GameObject go = ScenePlacement.Spawn(entry.prefab, parent, pos, yaw + entry.yawOffset, scale, ground, PropSink, entry.material);
                float r = ScenePlacement.FootprintRadius(go);
                if (Overlaps(pos, r, placed))
                {
                    UnityEditor.Undo.DestroyObjectImmediate(go);
                    continue;
                }
                placed.Add(new Placed { Position = pos, Radius = r });
                AddNightLight(go);
                return true;
            }
            return false;
        }

        static bool ChooseSpot(PropPlacement placement, int index, int count, int attempt, WorldPopulationSettings s,
                               System.Random rng, Vector3 center, List<Placed> placed, out Vector3 pos, out float yaw)
        {
            pos = center;
            yaw = 0f;
            switch (placement)
            {
                case PropPlacement.PlazaRing:
                {
                    float a = WorldPopulationPlanner.Range(rng, 0f, Mathf.PI * 2f);
                    pos = center + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (s.plazaRadius + WorldPopulationPlanner.Range(rng, 0.5f, 2.5f));
                    yaw = ScenePlacement.YawTowards(pos, center);
                    return true;
                }
                case PropPlacement.NearBuilding:
                {
                    var houses = placed.FindAll(p => p.IsBuilding && p.Role == BuildingRole.House);
                    if (houses.Count == 0) houses = placed.FindAll(p => p.IsBuilding);
                    if (houses.Count == 0) return false;
                    Placed h = houses[rng.Next(houses.Count)];
                    Vector3 radial = (h.Position - center); radial.y = 0f; radial.Normalize();
                    // Behind the house (outer side, usually free) or beside it; far enough
                    // to clear the house's own footprint.
                    Vector3 side = Vector3.Cross(Vector3.up, radial) * (rng.Next(2) == 0 ? -1f : 1f);
                    Vector3 away = rng.Next(3) == 0 ? side : radial;
                    pos = h.Position + away * (h.Radius + Gap + WorldPopulationPlanner.Range(rng, 1.5f, 3f))
                                     + Vector3.Cross(Vector3.up, away) * WorldPopulationPlanner.Range(rng, -3f, 3f);
                    yaw = WorldPopulationPlanner.Range(rng, 0f, 360f);
                    return true;
                }
                default: // PathLamp: halfway along the path to a building, on its side
                {
                    var buildings = placed.FindAll(p => p.IsBuilding);
                    if (buildings.Count == 0) return false;
                    Placed b = buildings[(index * buildings.Count / Mathf.Max(1, count) + attempt) % buildings.Count];
                    Vector3 radial = (b.Position - center); radial.y = 0f;
                    float length = radial.magnitude;
                    radial /= Mathf.Max(0.01f, length);
                    float along = (s.plazaRadius + length - b.Radius) * 0.5f;
                    Vector3 side = Vector3.Cross(Vector3.up, radial);
                    pos = center + radial * along + side * (s.pathWidth * 0.5f + 0.8f);
                    yaw = ScenePlacement.YawTowards(pos, center + radial * along);
                    return true;
                }
            }
        }

        const float CampfireClearance = 1.5f;

        static void PlaceCampfire(WorldPopulationSettings s, IWorldHeightField ground, System.Random rng,
                                  Vector3 center, Transform parent, List<Placed> placed)
        {
            GameObject prefab = s.campfirePrefab != null ? s.campfirePrefab : CampfirePrefabFactory.LoadOrCreate();
            if (prefab == null) return;
            GameObject fire = ScenePlacement.Spawn(prefab, parent, center, WorldPopulationPlanner.Range(rng, 0f, 360f), 1f, ground, 0.05f);
            fire.name = "Campfire";
            placed.Add(new Placed { Position = center, Radius = ScenePlacement.FootprintRadius(fire) + CampfireClearance });
        }

        /// <summary>Objects with lights (lamps) are lit only at night.</summary>
        static void AddNightLight(GameObject go)
        {
            if (go.GetComponentInChildren<Light>(true) != null && go.GetComponent<NightLight>() == null)
                go.AddComponent<NightLight>();
        }

        static bool Overlaps(Vector3 pos, float radius, List<Placed> placed)
        {
            foreach (Placed p in placed)
                if (VillageSiteFinder.FlatDistance(pos, p.Position) < radius + p.Radius + Gap) return true;
            return false;
        }

        static void CreateQuestZone(VillagePlan v, WorldPopulationSettings s, Vector3 center, Transform parent)
        {
            GameObject go = ScenePlacement.CreateEmpty(v.ZoneObjectName, parent, center);
            try { go.tag = "QuestZone"; }
            catch (UnityException) { Debug.LogWarning("[WorldPop] Tag 'QuestZone' missing: zone left untagged."); }

            var zone = go.AddComponent<QuestZone>();
            zone.zoneName = v.ZoneName;
            zone.zoneType = v.ZoneType;
            zone.description = v.Description;
            zone.supportedObjects = new List<QuestObjectType>
            {
                QuestObjectType.NPC, QuestObjectType.Item, QuestObjectType.InteractableObject, QuestObjectType.Marker
            };
            zone.spawnRadius = Mathf.Clamp(s.plazaRadius - 2f, 1f, 20f);   // NPCs appear on the square
            zone.spawnInnerRadius = s.villageCampfire ? 3f : 0f;              // ... but not in the campfire
            zone.isMajorPlace = true;                                         // "Vous découvrez <village>"
            zone.maxSpawnPoints = 6;
            zone.zoneColor = new Color(1f, 0.75f, 0.3f);

            // Trigger = whole village: discovery toast on entry, and the vegetation
            // tool keeps the village clear when it is re-run.
            go.AddComponent<DiscoveredPlaceMarker>();   // on the mini-map once discovered

            var trigger = go.AddComponent<SphereCollider>();
            trigger.isTrigger = true;
            trigger.radius = v.RingRadius;
        }
    }
}
