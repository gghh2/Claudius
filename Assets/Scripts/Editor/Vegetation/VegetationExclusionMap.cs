using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Claudius.EditorTools.Vegetation
{
    /// <summary>
    /// Photographie (lecture seule) de la scène ouverte : niveau d'eau et zones à garder
    /// dégagées. Donne un poids 0..1 de « droit de pousser » en tout point du monde.
    /// Ne modifie jamais la scène.
    /// </summary>
    public class VegetationExclusionMap
    {
        private struct Circle
        {
            public Vector2 center;
            public float radius;      // rayon de la zone elle-même
            public bool isRuins;
            public string name;
        }

        private struct Rect3
        {
            public Vector2 min, max;
            public float yMin, yMax;
        }

        private readonly VegetationExclusionSettings settings;
        private readonly List<Circle> zones = new List<Circle>();
        private readonly List<Circle> anchors = new List<Circle>();
        private readonly List<Rect3> obstacles = new List<Rect3>();
        // Segments de chemins (x0, z0, x1, z1), indexés par cellule comme les obstacles.
        private readonly List<Vector4> pathSegments = new List<Vector4>();
        private readonly Dictionary<long, List<int>> pathBuckets = new Dictionary<long, List<int>>();
        // Index spatial : cellule de BucketSize m → obstacles qui la recouvrent (marge max incluse).
        private readonly Dictionary<long, List<int>> obstacleBuckets = new Dictionary<long, List<int>>();
        private const float BucketSize = 16f;
        private const float MaxClearanceFactor = 2f;

        private static long BucketKey(float x, float z)
        {
            return BucketKey(Mathf.FloorToInt(x / BucketSize), Mathf.FloorToInt(z / BucketSize));
        }

        private static long BucketKey(int bx, int bz)
        {
            return ((long)bx << 32) ^ (uint)bz;
        }

        public float WaterLevel { get; private set; }

        public VegetationExclusionMap(VegetationExclusionSettings settings)
        {
            this.settings = settings;
            CaptureWater();
            CaptureZones();
            CaptureAnchors();
            CaptureObstacles();
            CapturePaths();
        }

        public string Describe()
        {
            var sb = new StringBuilder();
            sb.AppendFormat("eau={0:0.00} m, zones={1}, points dégagés={2}, obstacles={3}, segments de chemin={4}", WaterLevel, zones.Count, anchors.Count, obstacles.Count, pathSegments.Count);
            return sb.ToString();
        }

        /// <summary>
        /// Poids 0..1 multiplié à la densité. <paramref name="clearanceFactor"/> module toutes les distances.
        /// </summary>
        public float GetWeight(Vector3 world, VegetationEntry entry)
        {
            float cf = entry.clearanceFactor;
            var p = new Vector2(world.x, world.z);
            float weight = 1f;

            foreach (var a in anchors)
                if (Vector2.Distance(p, a.center) < a.radius * cf) return 0f;

            foreach (var z in zones)
            {
                weight *= ZoneWeight(p, z, entry, cf);
                if (weight <= 0f) return 0f;
            }

            if (OnPath(p)) return 0f;

            float margin = settings.colliderMargin * Mathf.Min(cf, MaxClearanceFactor);
            List<int> bucket;
            if (!obstacleBuckets.TryGetValue(BucketKey(p.x, p.y), out bucket)) return weight;
            foreach (int i in bucket)
            {
                var o = obstacles[i];
                if (world.y < o.yMin - 3f || world.y > o.yMax + 3f) continue;
                if (p.x > o.min.x - margin && p.x < o.max.x + margin &&
                    p.y > o.min.y - margin && p.y < o.max.y + margin)
                    return 0f;
            }
            return weight;
        }

        private float ZoneWeight(Vector2 p, Circle z, VegetationEntry entry, float cf)
        {
            float d = Vector2.Distance(p, z.center);
            float hard = (z.radius + settings.zoneMargin) * cf;
            float fade = Mathf.Max(0.01f, settings.zoneFadeWidth);

            if (z.isRuins && entry.allowedNearRuins)
            {
                // Ruines : cœur dégagé, puis végétation clairsemée qui gagne vers l'extérieur.
                float inner = z.radius * settings.ruinsInnerClearFraction * cf;
                if (d < inner) return 0f;
                float outer = hard + fade;
                if (d >= outer) return 1f;
                return Mathf.Lerp(0.15f, 1f, (d - inner) / Mathf.Max(0.01f, outer - inner));
            }

            if (d < hard) return 0f;
            if (d < hard + fade) return (d - hard) / fade;
            return 1f;
        }

        private void CaptureWater()
        {
            WaterLevel = settings.fallbackWaterLevel;
            if (string.IsNullOrEmpty(settings.waterObjectName)) return;
            var water = GameObject.Find(settings.waterObjectName);
            if (water != null) WaterLevel = water.transform.position.y;
        }

        private void CaptureZones()
        {
            foreach (var zone in Object.FindObjectsByType<QuestZone>(FindObjectsSortMode.None))
            {
                // natural landmarks keep their vegetation; wild ruins (abandoned) keep a clear heart like the other ruins
                if (zone.IsWild && zone.zoneType != QuestZoneType.Ruins) continue;
                float radius = Mathf.Max(settings.minZoneRadius, zone.spawnRadius * 1.5f);
                var sphere = zone.GetComponent<SphereCollider>();
                if (sphere != null) radius = Mathf.Max(radius, sphere.bounds.extents.x);
                else
                {
                    var col = zone.GetComponent<Collider>();
                    if (col != null) radius = Mathf.Max(radius, Mathf.Max(col.bounds.extents.x, col.bounds.extents.z));
                }
                var pos = zone.transform.position;
                zones.Add(new Circle
                {
                    center = new Vector2(pos.x, pos.z),
                    radius = radius,
                    isRuins = zone.zoneType == QuestZoneType.Ruins,
                    name = zone.name
                });
            }
        }

        private void CaptureAnchors()
        {
            foreach (var anchor in settings.anchors)
            {
                if (anchor == null || string.IsNullOrEmpty(anchor.objectName)) continue;
                var go = GameObject.Find(anchor.objectName);
                if (go == null) continue;
                var pos = go.transform.position;
                anchors.Add(new Circle { center = new Vector2(pos.x, pos.z), radius = anchor.radius, name = anchor.objectName });
            }
        }

        private void CaptureObstacles()
        {
            var ignoredRoots = new HashSet<string>(settings.ignoredRootNames);
            foreach (var col in Object.FindObjectsByType<Collider>(FindObjectsSortMode.None))
            {
                if (!col.enabled || col.isTrigger) continue;
                if (col is TerrainCollider || col is CharacterController) continue;
                if (col.attachedRigidbody != null && !col.attachedRigidbody.isKinematic) continue;
                if (ignoredRoots.Contains(col.transform.root.name)) continue;
                if (col.gameObject.scene != SceneManager.GetActiveScene()) continue;

                var b = col.bounds;
                if (b.size.x > settings.maxColliderFootprint || b.size.z > settings.maxColliderFootprint) continue;
                AddObstacle(new Rect3
                {
                    min = new Vector2(b.min.x, b.min.z),
                    max = new Vector2(b.max.x, b.max.z),
                    yMin = b.min.y,
                    yMax = b.max.y
                });
            }
        }

        /// <summary>Dans la bande nue d'un chemin (distance au segment le plus proche).</summary>
        private bool OnPath(Vector2 p)
        {
            if (pathSegments.Count == 0) return false;
            List<int> bucket;
            if (!pathBuckets.TryGetValue(BucketKey(p.x, p.y), out bucket)) return false;
            float r2 = settings.pathClearance * settings.pathClearance;
            foreach (int i in bucket)
            {
                var s = pathSegments[i];
                Vector2 a = new Vector2(s.x, s.y), ab = new Vector2(s.z - s.x, s.w - s.y);
                float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
                if ((a + ab * t - p).sqrMagnitude < r2) return true;
            }
            return false;
        }

        private void CapturePaths()
        {
            float r = settings.pathClearance;
            if (r <= 0f) return;
            foreach (var network in Object.FindObjectsByType<WorldPathNetwork>(FindObjectsSortMode.None))
                foreach (var path in network.paths)
                    for (int i = 0; i < path.points.Count; i++)
                    {
                        var a = path.points[i];
                        var b = i + 1 < path.points.Count ? path.points[i + 1] : a;
                        int index = pathSegments.Count;
                        pathSegments.Add(new Vector4(a.x, a.z, b.x, b.z));
                        int x0 = Mathf.FloorToInt((Mathf.Min(a.x, b.x) - r) / BucketSize), x1 = Mathf.FloorToInt((Mathf.Max(a.x, b.x) + r) / BucketSize);
                        int z0 = Mathf.FloorToInt((Mathf.Min(a.z, b.z) - r) / BucketSize), z1 = Mathf.FloorToInt((Mathf.Max(a.z, b.z) + r) / BucketSize);
                        for (int bx = x0; bx <= x1; bx++)
                            for (int bz = z0; bz <= z1; bz++)
                            {
                                long key = BucketKey(bx, bz);
                                List<int> list;
                                if (!pathBuckets.TryGetValue(key, out list)) pathBuckets[key] = list = new List<int>();
                                list.Add(index);
                            }
                    }
        }

        private void AddObstacle(Rect3 rect)
        {
            int index = obstacles.Count;
            obstacles.Add(rect);
            float m = settings.colliderMargin * MaxClearanceFactor;
            int x0 = Mathf.FloorToInt((rect.min.x - m) / BucketSize), x1 = Mathf.FloorToInt((rect.max.x + m) / BucketSize);
            int z0 = Mathf.FloorToInt((rect.min.y - m) / BucketSize), z1 = Mathf.FloorToInt((rect.max.y + m) / BucketSize);
            for (int bx = x0; bx <= x1; bx++)
                for (int bz = z0; bz <= z1; bz++)
                {
                    long key = BucketKey(bx, bz);
                    List<int> list;
                    if (!obstacleBuckets.TryGetValue(key, out list)) obstacleBuckets[key] = list = new List<int>();
                    list.Add(index);
                }
        }
    }
}
