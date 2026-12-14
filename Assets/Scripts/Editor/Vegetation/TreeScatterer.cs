using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Claudius.EditorTools.Vegetation
{
    /// <summary>
    /// Place les instances d'arbres/décor d'un terrain, entrée par entrée (les plus grandes d'abord) :
    /// 1. « parents » tirés sur une grille jitterée, acceptés selon l'habitat ;
    /// 2. rejets de la même espèce autour de chaque parent (bosquets, colonies) ;
    /// 3. instances attachées à des hôtes d'un autre rôle (sous-bois sous la canopée, cailloux autour des rochers).
    /// Un espacement minimal et un rayon « solide » par instance évitent les chevauchements.
    /// </summary>
    public class TreeScatterer
    {
        private struct Placed
        {
            public Vector2 pos;
            public float scale;
            public float footprint;
            public VegetationEntry entry;
        }

        private readonly VegetationScatterProfile profile;
        private readonly VegetationPlacementContext ctx;
        private readonly Dictionary<VegetationEntry, int> treeIndex;
        private readonly int terrainSalt;
        private readonly List<TreeInstance> instances;
        private readonly List<Placed> placed = new List<Placed>();
        private readonly Dictionary<VegetationEntry, float> footprints = new Dictionary<VegetationEntry, float>();
        // Rayon de la base (contreforts, souche) à l'échelle 1, mesuré sur le mesh : sert à poser
        // l'instance au point le plus bas de son emprise (sinon le côté aval flotte sur une pente).
        private readonly Dictionary<VegetationEntry, float> baseRadii = new Dictionary<VegetationEntry, float>();
        private static readonly Dictionary<GameObject, float> BaseRadiusCache = new Dictionary<GameObject, float>();
        // Écart de hauteur toléré sous la base : au-delà (pente trop forte pour l'emprise), pas de placement.
        private const float MaxBaseDropFactor = 0.9f, MaxBaseDrop = 4f;
        private readonly SpacingGrid spacing;
        private int[] counts;

        public bool BudgetReached { get; private set; }

        public TreeScatterer(VegetationScatterProfile profile, VegetationPlacementContext ctx, Dictionary<VegetationEntry, int> treeIndex, int terrainSalt)
        {
            this.profile = profile;
            this.ctx = ctx;
            this.treeIndex = treeIndex;
            this.terrainSalt = terrainSalt;
            instances = ctx.data.treeInstances.ToList();

            float maxReach = 1f;
            foreach (var pair in treeIndex)
            {
                float f = Footprint(ctx.data.treePrototypes[pair.Value].prefab, pair.Key.blocksMovement);
                footprints[pair.Key] = f;
                baseRadii[pair.Key] = BaseRadius(ctx.data.treePrototypes[pair.Value].prefab);
                maxReach = Mathf.Max(maxReach, Mathf.Max(pair.Key.minSpacing, 2f * f * pair.Key.maxScale));
            }
            spacing = new SpacingGrid(maxReach);
        }

        /// <summary>Place tout et écrit les instances dans le TerrainData. Renvoie le nombre ajouté.</summary>
        public int Run(int[] perEntryCounts)
        {
            counts = perEntryCounts;
            int before = instances.Count;
            for (int ei = 0; ei < profile.entries.Count && !BudgetReached; ei++)
            {
                var e = profile.entries[ei];
                if (!treeIndex.ContainsKey(e)) continue;
                var rng = new System.Random(unchecked(profile.seed * 7919 + ei * 104729 + terrainSalt * 1299709));
                if (e.densityPer100m2 > 0f) PlaceParents(e, ei, rng);
                if (e.attachTo != EcologicalRole.None && e.attachCount > 0f) PlaceAttached(e, ei, rng);
            }
            if (BudgetReached)
                Debug.LogWarning("[Vegetation] Budget d'arbres atteint sur " + ctx.terrain.name + " (" + profile.maxTreeInstancesPerTerrain + ").");
            // Pas de recalage sur le heightmap : la hauteur posée (assise sur le point bas de la base) fait foi.
            ctx.data.SetTreeInstances(instances.ToArray(), false);
            return instances.Count - before;
        }

        private void PlaceParents(VegetationEntry e, int ei, System.Random rng)
        {
            var patchOffset = VegetationHabitat.NoiseOffset(profile.seed, ei + 1);
            float parentDensity = e.densityPer100m2 / (1f + e.clusterChildren);
            float cell = Mathf.Sqrt(100f / parentDensity);
            int nx = Mathf.CeilToInt(ctx.size.x / cell), nz = Mathf.CeilToInt(ctx.size.z / cell);

            for (int iz = 0; iz < nz && !BudgetReached; iz++)
                for (int ix = 0; ix < nx && !BudgetReached; ix++)
                {
                    float wx = ctx.origin.x + (ix + (float)rng.NextDouble()) * cell;
                    float wz = ctx.origin.z + (iz + (float)rng.NextDouble()) * cell;
                    float roll = (float)rng.NextDouble();
                    float patch = ctx.habitat.Patch(e, patchOffset, wx, wz);
                    if (roll >= patch) continue;
                    EcoSample sample;
                    float w = ctx.Weight(e, wx, wz, true, out sample) * patch;
                    if (roll >= w) continue;
                    if (!TryPlace(e, ei, wx, wz, sample, 1f, rng)) continue;
                    if (e.clusterChildren > 0f) PlaceChildren(e, ei, new Vector2(wx, wz), rng);
                }
        }

        /// <summary>Rejets autour d'un parent : bosquet dense au cœur, qui s'éclaircit vers l'extérieur.</summary>
        private void PlaceChildren(VegetationEntry e, int ei, Vector2 parent, System.Random rng)
        {
            int n = Poisson(rng, e.clusterChildren);
            for (int c = 0; c < n && !BudgetReached; c++)
            {
                float angle = (float)rng.NextDouble() * Mathf.PI * 2f;
                float r = e.clusterRadius * Mathf.Sqrt((float)rng.NextDouble());
                float wx = parent.x + Mathf.Cos(angle) * r, wz = parent.y + Mathf.Sin(angle) * r;
                float roll = (float)rng.NextDouble();
                EcoSample sample;
                float w = ctx.Weight(e, wx, wz, true, out sample);
                if (roll >= Mathf.Sqrt(w)) continue;
                TryPlace(e, ei, wx, wz, sample, Mathf.Lerp(0.6f, 1f, (float)rng.NextDouble()), rng);
            }
        }

        /// <summary>Autour des hôtes déjà placés (rôle donné), entre leur tronc/corps et attachRadius.</summary>
        private void PlaceAttached(VegetationEntry e, int ei, System.Random rng)
        {
            int hostCount = placed.Count;
            for (int h = 0; h < hostCount && !BudgetReached; h++)
            {
                var host = placed[h];
                if (!Matches(host.entry, e.attachTo)) continue;
                int n = Poisson(rng, e.attachCount);
                float rMin = host.footprint + 0.4f, rMax = Mathf.Max(rMin + 0.5f, e.attachRadius * host.scale);
                for (int c = 0; c < n && !BudgetReached; c++)
                {
                    float angle = (float)rng.NextDouble() * Mathf.PI * 2f;
                    float r = Mathf.Lerp(rMin, rMax, Mathf.Sqrt((float)rng.NextDouble()));
                    float wx = host.pos.x + Mathf.Cos(angle) * r, wz = host.pos.y + Mathf.Sin(angle) * r;
                    float roll = (float)rng.NextDouble();
                    EcoSample sample;
                    // L'hôte définit déjà la niche : seules les règles physiques et les exclusions comptent.
                    float w = ctx.Weight(e, wx, wz, false, out sample);
                    if (roll >= w) continue;
                    TryPlace(e, ei, wx, wz, sample, 1f, rng);
                }
            }
        }

        private static bool Matches(VegetationEntry host, EcologicalRole wanted)
        {
            // Un élément qui s'attache lui-même (caillou, sous-bois) n'est jamais hôte : évite les cascades.
            if (host.attachTo != EcologicalRole.None) return false;
            return wanted == EcologicalRole.AnyRock ? host.IsRock : host.role == wanted;
        }

        private bool TryPlace(VegetationEntry e, int ei, float wx, float wz, EcoSample sample, float scaleFactor, System.Random rng)
        {
            if (instances.Count >= profile.maxTreeInstancesPerTerrain) { BudgetReached = true; return false; }
            double scaleRoll = rng.NextDouble(), aspectRoll = rng.NextDouble(), rotRoll = rng.NextDouble(), colorRoll = rng.NextDouble();

            float s = Mathf.Lerp(e.minScale, e.maxScale, (float)scaleRoll) * scaleFactor;
            if (e.stuntNearTreeline && e.altitudeFade > 0f)
            {
                float t = Mathf.Clamp01(1f - (e.altitudeRange.y - sample.altitude) / e.altitudeFade);
                s *= Mathf.Lerp(1f, 0.55f, t);
            }
            float footprint = footprints[e] * s;

            // Assise : point le plus bas du terrain sous la base (8 points sur le pourtour).
            float baseY = sample.height;
            float r = baseRadii[e] * s;
            // Entrées de paroi (accrochées aux pentes raides) : posées telles quelles, pas d'assise.
            bool wallEntry = e.slopeRange.x >= 30f;
            if (r > 0.25f && !wallEntry)
            {
                float minH = baseY;
                for (int k = 0; k < 8; k++)
                {
                    float a = k * Mathf.PI * 0.25f;
                    minH = Mathf.Min(minH, ctx.TrueHeight(wx + Mathf.Cos(a) * r, wz + Mathf.Sin(a) * r));
                }
                float drop = baseY - minH;
                if (drop > Mathf.Min(MaxBaseDrop, Mathf.Max(0.5f, MaxBaseDropFactor * r))) return false;
                baseY = minH;
            }

            if (!spacing.TryAdd(new Vector2(wx, wz), e.minSpacing * Mathf.Max(0.5f, scaleFactor), footprint)) return false;

            float aspect = 1f + ((float)aspectRoll * 2f - 1f) * e.aspectJitter;
            instances.Add(new TreeInstance
            {
                position = ctx.ToNormalized(wx, baseY, wz),
                widthScale = s,
                heightScale = s * aspect,
                rotation = (float)rotRoll * Mathf.PI * 2f,
                color = Color.Lerp(Color.white, e.tint, (float)colorRoll * e.colorVariation),
                lightmapColor = Color.white,
                prototypeIndex = treeIndex[e]
            });
            placed.Add(new Placed { pos = new Vector2(wx, wz), scale = s, footprint = footprint, entry = e });
            counts[ei]++;
            return true;
        }

        private static int Poisson(System.Random rng, float mean)
        {
            if (mean <= 0f) return 0;
            double limit = System.Math.Exp(-mean), p = 1.0;
            int k = 0;
            do { k++; p *= rng.NextDouble(); } while (p > limit && k < 64);
            return k - 1;
        }

        /// <summary>
        /// Rayon « solide » d'un prototype à l'échelle 1 : rien d'autre ne pousse dedans.
        /// Capsule racine → son rayon (tronc) ; bloquant sans capsule → ~corps du mesh ; sinon un cœur réduit.
        /// </summary>
        private static float Footprint(GameObject prefab, bool blocks)
        {
            var capsule = prefab.GetComponent<CapsuleCollider>();
            if (capsule != null) return capsule.radius * Mathf.Max(prefab.transform.localScale.x, prefab.transform.localScale.z);
            var renderers = prefab.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return 0.3f;
            var b = renderers[0].bounds;
            foreach (var r in renderers) b.Encapsulate(r.bounds);
            float ext = Mathf.Min(b.extents.x, b.extents.z);
            return ext * (blocks ? 0.8f : 0.25f);
        }

        /// <summary>
        /// Rayon horizontal max des sommets situés dans le premier mètre au-dessus du bas du mesh
        /// (LOD0 si LODGroup), dans l'espace du prefab. 0 si rien de mesurable.
        /// </summary>
        public static float BaseRadius(GameObject prefab)
        {
            if (prefab == null) return 0f;
            float cached;
            if (BaseRadiusCache.TryGetValue(prefab, out cached)) return cached;

            var filters = new List<MeshFilter>();
            var lod = prefab.GetComponent<LODGroup>();
            if (lod != null && lod.lodCount > 0)
            {
                foreach (var rend in lod.GetLODs()[0].renderers)
                    if (rend != null && rend.GetComponent<MeshFilter>() != null) filters.Add(rend.GetComponent<MeshFilter>());
            }
            if (filters.Count == 0) filters.AddRange(prefab.GetComponentsInChildren<MeshFilter>());

            var root = prefab.transform.worldToLocalMatrix;
            float minY = float.MaxValue;
            var points = new List<Vector3>();
            foreach (var mf in filters)
            {
                if (mf.sharedMesh == null || !mf.gameObject.activeSelf) continue;
                var m = root * mf.transform.localToWorldMatrix;
                foreach (var v in mf.sharedMesh.vertices)
                {
                    var p = m.MultiplyPoint3x4(v);
                    points.Add(p);
                    if (p.y < minY) minY = p.y;
                }
            }
            float radius = 0f;
            foreach (var p in points)
                if (p.y < minY + 1f) radius = Mathf.Max(radius, new Vector2(p.x, p.z).magnitude);
            BaseRadiusCache[prefab] = radius;
            return radius;
        }

        /// <summary>Hachage spatial : espacement minimal + rayons solides.</summary>
        private class SpacingGrid
        {
            private readonly float cell;
            // x, z, espacement, rayon solide
            private readonly Dictionary<long, List<Vector4>> cells = new Dictionary<long, List<Vector4>>();

            public SpacingGrid(float maxReach) { cell = Mathf.Max(0.5f, maxReach); }

            public bool TryAdd(Vector2 p, float spacingRadius, float footprint)
            {
                int cx = Mathf.FloorToInt(p.x / cell), cz = Mathf.FloorToInt(p.y / cell);
                for (int dx = -1; dx <= 1; dx++)
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        List<Vector4> list;
                        if (!cells.TryGetValue(Key(cx + dx, cz + dz), out list)) continue;
                        foreach (var q in list)
                        {
                            // Min des espacements : un sous-bois peut pousser près d'un géant, les géants
                            // restent espacés entre eux. Les rayons solides empêchent de pousser DANS un rocher/tronc.
                            float need = Mathf.Max(Mathf.Min(spacingRadius, q.z), footprint + q.w);
                            float ddx = p.x - q.x, ddz = p.y - q.y;
                            if (ddx * ddx + ddz * ddz < need * need) return false;
                        }
                    }
                long key = Key(cx, cz);
                List<Vector4> own;
                if (!cells.TryGetValue(key, out own)) cells[key] = own = new List<Vector4>();
                own.Add(new Vector4(p.x, p.y, spacingRadius, footprint));
                return true;
            }

            private static long Key(int x, int z) { return ((long)x << 32) ^ (uint)z; }
        }
    }
}
