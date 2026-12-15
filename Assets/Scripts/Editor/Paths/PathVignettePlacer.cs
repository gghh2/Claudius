using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Claudius.EditorTools.Paths
{
    /// <summary>
    /// Places the roadside vignettes of a <see cref="PathVignetteSet"/> into the path prop data (after the
    /// ordinary dressing, same Dress Paths run). Deterministic (seeded, terrain read after the idempotent
    /// shaper), so a re-run places the same scenes. Each instance carries its vignette id in the story byte.
    /// </summary>
    public class PathVignettePlacer
    {
        const float CandidateStride = 10f;   // m between roadside candidates along a trail
        const float JunctionReach = 4f;      // a trail end this close to another trail is a fork

        readonly PathSectionSampler sampler;
        readonly PathDressingSettings s;
        readonly PathVignetteSet set;
        readonly PathPropDataBuilder data;
        readonly PathDressingPlacer dressing;
        readonly CentrelineIndex centreline;
        readonly List<Vector3> hamlets = new List<Vector3>();
        readonly List<KeyValuePair<string, Vector3>> zones = new List<KeyValuePair<string, Vector3>>();
        readonly Vector3? wreck;
        readonly List<KeyValuePair<byte, Vector3>> placed = new List<KeyValuePair<byte, Vector3>>();
        readonly Dictionary<byte, PathVignetteSet.Vignette> byId = new Dictionary<byte, PathVignetteSet.Vignette>();
        readonly List<Vector3> trodden = new List<Vector3>();   // x, z, radius: detail grass / ferns cleared there
        readonly Dictionary<GameObject, Bounds> boundsCache = new Dictionary<GameObject, Bounds>();
        readonly Dictionary<GameObject, bool> urpCache = new Dictionary<GameObject, bool>();
        readonly HashSet<string> skippedPrefabs = new HashSet<string>();
        readonly StringBuilder log = new StringBuilder();
        System.Random rnd;
        int[] reject = new int[8];   // per vignette: spacing, water, slope, relief/wet edge, trail, stone, tree, no water near
        static readonly string[] RejectNames = { "spacing", "water", "slope", "relief", "trail", "stone", "tree", "far from water" };

        public int Vignettes { get; private set; }
        public int Props { get; private set; }
        /// <summary>Tall ordinary dressing (edge plants, tree ferns) removed over the scenes.</summary>
        public int Cleared { get; private set; }

        struct Anchor
        {
            public Vector3 position;   // on the terrain
            public Vector3 forward;    // horizontal: away from the trail (along it at a ford)
            public Vector3 side;       // horizontal: along the trail (across it at a ford)
            public float baseY;        // Float pieces: lift is measured from here
            public float forest;
            public float span;         // Ford: length of the ford (m)
            public float clearance;    // the anchor must be at least this far from every trail centreline
            public int hamlet;         // HamletApproach: index of the hamlet, else -1
        }

        public PathVignettePlacer(PathSectionSampler sampler, PathDressingSettings settings, PathVignetteSet set,
                                  PathPropDataBuilder data, PathDressingPlacer dressing)
        {
            this.sampler = sampler;
            s = settings;
            this.set = set;
            this.data = data;
            this.dressing = dressing;
            centreline = new CentrelineIndex(sampler);

            foreach (NPCHamlet h in Object.FindObjectsByType<NPCHamlet>(FindObjectsSortMode.None)) hamlets.Add(h.GatheringPoint);
            foreach (QuestZone z in Object.FindObjectsByType<QuestZone>(FindObjectsSortMode.None))
            {
                zones.Add(new KeyValuePair<string, Vector3>(z.zoneName ?? "", z.transform.position));
                if (!string.IsNullOrEmpty(z.zoneName) && z.zoneName.StartsWith(WorldRouteGraph.VillagePrefix)) hamlets.Add(z.transform.position);
            }
            GameObject w = GameObject.Find("ShuttleWreck");
            if (w != null) wreck = w.transform.position;
        }

        class Job
        {
            public PathVignetteSet.Vignette v;
            public System.Random random;
            public List<Anchor> candidates;
            public int next, count, props;
            public readonly int[] reject = new int[8];
            public readonly Dictionary<int, int> perHamlet = new Dictionary<int, int>();
        }

        public void PlaceAll()
        {
            // Rare, location-bound scenes first (fords, forks, hamlet approaches, wreck), the roadside ones after.
            var order = new List<PathVignetteSet.Vignette>(set.vignettes);
            order.RemoveAll(v => v == null || !v.enabled || v.copies <= 0 || v.id == PathPropSet.NoStory);
            order.Sort((a, b) => Priority(a).CompareTo(Priority(b)));
            foreach (PathVignetteSet.Vignette v in order) byId[v.id] = v;
            var jobs = new List<Job>();
            foreach (PathVignetteSet.Vignette v in order)
            {
                var job = new Job { v = v, random = new System.Random(s.seed * 31 + v.id * 7919) };
                rnd = job.random;
                int preferred;
                job.candidates = Candidates(v, out preferred);
                // The preferred spots (forks) first, the fallback (roadside) ones after, each shuffled.
                Shuffle(job.candidates, 0, preferred);
                Shuffle(job.candidates, preferred, job.candidates.Count);
                jobs.Add(job);
            }
            // The hand-made catalogue takes its copies in turn; the imported scenes then take one copy each (as many
            // stories as possible get a place), then their other copies.
            foreach (Job job in jobs) if (job.v.id < PathVignetteImport.FirstId) Run(job, job.v.copies);
            foreach (Job job in jobs) if (job.v.id >= PathVignetteImport.FirstId) Run(job, 1);
            foreach (Job job in jobs) if (job.v.id >= PathVignetteImport.FirstId) Run(job, job.v.copies);
            foreach (Job job in jobs)
            {
                Vignettes += job.count;
                Props += job.props;
                reject = job.reject;
                log.AppendFormat("    #{0} {1}: {2}/{3} ({4} props, {5} candidates{6})\n", job.v.id, job.v.name, job.count, job.v.copies,
                                 job.props, job.candidates.Count, Rejections());
            }
        }

        /// <summary>Walks the job's candidates on from where it stopped until it has `cap` copies.</summary>
        void Run(Job job, int cap)
        {
            PathVignetteSet.Vignette v = job.v;
            rnd = job.random;
            reject = job.reject;
            while (job.count < cap && job.next < job.candidates.Count)
            {
                Anchor a = job.candidates[job.next++];
                if (a.hamlet >= 0 && job.perHamlet.TryGetValue(a.hamlet, out int n) && n >= 2) continue;
                if (!Spaced(v, a.position)) { reject[0]++; continue; }
                if (!Fits(v, a)) continue;
                int made = Place(v, a);
                if (made == 0) continue;
                placed.Add(new KeyValuePair<byte, Vector3>(v.id, a.position));
                if (v.anchor != VignetteAnchor.Ford)
                {
                    // Undergrowth cleared over the scene and a little beyond, so it reads from the trail.
                    trodden.Add(new Vector3(a.position.x, a.position.z, v.radius + 1.2f));
                    // Edge plants and tree ferns over the scene and between it and the trail would hide it.
                    Cleared += data.RemoveTall(a.position, v.radius + 1.5f, 0.45f, g => LocalBounds(g).size.y);
                }
                if (a.hamlet >= 0) job.perHamlet[a.hamlet] = (job.perHamlet.TryGetValue(a.hamlet, out int m) ? m : 0) + 1;
                job.count++;
                job.props += made;
            }
        }

        /// <summary>
        /// The scenes are trodden ground: clears the terrain detail (grass, ferns) over each footprint so small props
        /// (cairn stones, a grave) are not swallowed by the undergrowth. No Undo (terrain-wide). Returns cells cleared.
        /// </summary>
        public int ClearDetails()
        {
            int cleared = 0;
            foreach (Terrain t in Terrain.activeTerrains)
            {
                TerrainData d = t.terrainData;
                int res = d.detailResolution;
                if (res <= 0 || d.detailPrototypes.Length == 0) continue;
                Vector3 o = t.transform.position, size = d.size;
                float cx = size.x / res, cz = size.z / res;
                foreach (Vector3 c in trodden)
                {
                    int x0 = Mathf.Max(0, Mathf.FloorToInt((c.x - c.z - o.x) / cx)), x1 = Mathf.Min(res - 1, Mathf.FloorToInt((c.x + c.z - o.x) / cx));
                    int z0 = Mathf.Max(0, Mathf.FloorToInt((c.y - c.z - o.z) / cz)), z1 = Mathf.Min(res - 1, Mathf.FloorToInt((c.y + c.z - o.z) / cz));
                    if (x1 < x0 || z1 < z0) continue;
                    int w = x1 - x0 + 1, h = z1 - z0 + 1;
                    for (int layer = 0; layer < d.detailPrototypes.Length; layer++)
                    {
                        int[,] map = d.GetDetailLayer(x0, z0, w, h, layer);
                        bool changed = false;
                        for (int z = 0; z < h; z++)
                            for (int x = 0; x < w; x++)
                            {
                                if (map[z, x] == 0) continue;
                                float wx = o.x + (x0 + x + 0.5f) * cx - c.x, wz = o.z + (z0 + z + 0.5f) * cz - c.y;
                                if (wx * wx + wz * wz > c.z * c.z) continue;
                                map[z, x] = 0;
                                changed = true;
                                cleared++;
                            }
                        if (changed) d.SetDetailLayer(x0, z0, layer, map);
                    }
                }
            }
            return cleared;
        }

        string Rejections()
        {
            var b = new StringBuilder();
            for (int i = 0; i < reject.Length; i++)
                if (reject[i] > 0) b.AppendFormat("{0}{1} {2}", b.Length == 0 ? "; rejected: " : ", ", reject[i], RejectNames[i]);
            return b.ToString();
        }

        public string Describe()
        {
            var b = new StringBuilder();
            b.AppendFormat("{0} vignettes, {1} props ({2} tall edge plants removed over them)\n", Vignettes, Props, Cleared);
            b.Append(log);
            if (skippedPrefabs.Count > 0)
                b.Append("    skipped (not URP, convert their materials): " + string.Join(", ", skippedPrefabs) + "\n");
            return b.ToString();
        }

        static int Priority(PathVignetteSet.Vignette v)
        {
            // The hand-made catalogue first (tuned, it keeps its spots), the imported scenes fill the gaps.
            return (v.id >= PathVignetteImport.FirstId ? 100 : 0) + BasePriority(v);
        }

        static int BasePriority(PathVignetteSet.Vignette v)
        {
            if (v.anchor == VignetteAnchor.Ford) return 0;
            if (v.anchor == VignetteAnchor.HamletApproach) return 1;
            if (v.maxWreckDistance > 0f) return 2;
            if (v.anchor == VignetteAnchor.Junction) return 3;
            return 4 + Mathf.Min(v.copies, 50);   // fewer copies first: they get the best spots
        }

        // ------------------------------------------------------------------ candidates

        bool TierOk(PathVignetteSet.Vignette v, PathTier t)
        {
            return t == PathTier.Main ? v.onMain : t == PathTier.Secondary ? v.onSecondary : v.onGameTrail;
        }

        List<Anchor> Candidates(PathVignetteSet.Vignette v, out int preferred)
        {
            var list = new List<Anchor>();
            int stride = Mathf.Max(1, Mathf.RoundToInt(CandidateStride / PathSectionSampler.Step));
            preferred = 0;
            switch (v.anchor)
            {
                case VignetteAnchor.Ford:
                    foreach (List<PathSample> path in sampler.Paths) FordAnchors(v, path, list);
                    break;
                case VignetteAnchor.Junction:
                    JunctionAnchors(v, list);
                    if (v.junctionFallback)
                    {
                        preferred = list.Count;
                        RoadsideAnchors(v, stride, list);
                    }
                    break;
                default:
                    RoadsideAnchors(v, stride, list);
                    break;
            }
            if (preferred == 0) preferred = list.Count;
            return list;
        }

        void RoadsideAnchors(PathVignetteSet.Vignette v, int stride, List<Anchor> list)
        {
            foreach (List<PathSample> path in sampler.Paths)
                for (int k = stride; k < path.Count - stride; k += stride)
                {
                    PathSample p = path[k];
                    if (!TierOk(v, p.tier) || p.section == PathSection.Ford || p.section == PathSection.Village) continue;
                    if (p.forest < v.minForest) continue;
                    int hamlet;
                    if (!RingOk(v, p.position, out hamlet)) continue;
                    for (int sideIndex = 0; sideIndex < 2; sideIndex++)   // both sides: the flatter one may fit
                    {
                        float side = sideIndex == 0 ? -1f : 1f;
                        float offset = p.half + Range(v.edgeOffset.x, v.edgeOffset.y);
                        Vector3 away = p.Right * side;
                        Vector3 pos = p.position + away * offset;
                        pos.y = TerrainQuery.Height(pos.x, pos.z);
                        if (float.IsNaN(pos.y)) continue;
                        list.Add(new Anchor
                        {
                            position = pos, forward = away, side = p.direction, baseY = pos.y, forest = p.forest,
                            clearance = p.half + v.edgeOffset.x * 0.9f,
                            hamlet = v.anchor == VignetteAnchor.HamletApproach ? hamlet : -1
                        });
                    }
                }
        }

        /// <summary>Hamlet ring, wreck ring, zone keywords. hamlet = index of the nearest hamlet.</summary>
        bool RingOk(PathVignetteSet.Vignette v, Vector3 p, out int hamlet)
        {
            hamlet = -1;
            float best = float.MaxValue;
            for (int i = 0; i < hamlets.Count; i++)
            {
                float d = Flat(p, hamlets[i]);
                if (d < best) { best = d; hamlet = i; }
            }
            if (hamlets.Count > 0)
            {
                if (best < v.minHamletDistance) return false;
                if (v.maxHamletDistance > 0f && best > v.maxHamletDistance) return false;
            }
            if (v.maxWreckDistance > 0f)
            {
                if (!wreck.HasValue) return false;
                float d = Flat(p, wreck.Value);
                if (d > v.maxWreckDistance || d < v.minWreckDistance) return false;
            }
            if (v.nearZones != null && v.nearZones.Count > 0)
            {
                bool near = false;
                foreach (var z in zones)
                {
                    if (Flat(p, z.Value) > v.maxZoneDistance) continue;
                    string name = z.Key.ToLowerInvariant();
                    foreach (string key in v.nearZones)
                        if (!string.IsNullOrEmpty(key) && name.Contains(key.ToLowerInvariant())) { near = true; break; }
                    if (near) break;
                }
                if (!near) return false;
            }
            return true;
        }

        void FordAnchors(PathVignetteSet.Vignette v, List<PathSample> path, List<Anchor> list)
        {
            int k = 0;
            while (k < path.Count)
            {
                if (path[k].section != PathSection.Ford) { k++; continue; }
                int start = k;
                while (k < path.Count && path[k].section == PathSection.Ford) k++;
                int end = k - 1;
                float length = path[end].distance - path[start].distance;
                if (start == 0 || k >= path.Count || length < v.fordLength.x || length > v.fordLength.y) continue;
                PathSample mid = path[(start + end) / 2];
                if (!TierOk(v, mid.tier)) continue;
                // A real stream: water over the middle (the sampler also calls a wet shore stretch a ford).
                float bed = TerrainQuery.Height(mid.position.x, mid.position.z);
                if (float.IsNaN(bed) || bed > sampler.WaterLevel - 0.1f) continue;
                int hamlet;
                if (!RingOk(v, mid.position, out hamlet)) continue;
                // Deck height: the higher bank, at least above the water.
                float bank = Mathf.Max(path[start - 1].position.y, path[k].position.y);
                Vector3 along = path[k].position - path[start - 1].position;
                along.y = 0f;
                if (along.sqrMagnitude < 0.01f) continue;
                along.Normalize();
                Vector3 pos = mid.position;
                list.Add(new Anchor
                {
                    position = pos, forward = along, side = new Vector3(along.z, 0f, -along.x),
                    baseY = DeckBase(path[start - 1].position.y, path[k].position.y), forest = mid.forest, hamlet = -1, span = length
                });
            }
        }

        /// <summary>
        /// Ford deck height (centre of the logs). From the lower bank, so the deck end there is a step the player's
        /// CharacterController climbs (stepOffset 0.3; half-log deck top = centre + ~0.2), never under the higher bank
        /// by more than the ground's own rise; always clear of the water.
        /// </summary>
        float DeckBase(float bankA, float bankB)
        {
            float low = Mathf.Min(bankA, bankB), high = Mathf.Max(bankA, bankB);
            return Mathf.Max(Mathf.Min(high, low + 0.05f), sampler.WaterLevel + 0.15f);
        }

        void JunctionAnchors(PathVignetteSet.Vignette v, List<Anchor> list)
        {
            // Trail ends that touch another trail: index every trail, then test each end against the others.
            const float cell = 4f;
            var index = new Dictionary<long, List<int>>();
            for (int i = 0; i < sampler.Paths.Count; i++)
                foreach (PathSample p in sampler.Paths[i])
                {
                    long key = PathSectionSampler.Key(Mathf.FloorToInt(p.position.x / cell), Mathf.FloorToInt(p.position.z / cell));
                    List<int> l;
                    if (!index.TryGetValue(key, out l)) index[key] = l = new List<int>();
                    if (l.Count == 0 || l[l.Count - 1] != i) l.Add(i);
                }
            var seen = new List<Vector3>();
            for (int i = 0; i < sampler.Paths.Count; i++)
            {
                List<PathSample> path = sampler.Paths[i];
                if (path.Count < 8) continue;
                for (int e = 0; e < 2; e++)
                {
                    PathSample end = e == 0 ? path[0] : path[path.Count - 1];
                    PathSample inner = e == 0 ? path[Mathf.Min(6, path.Count - 1)] : path[Mathf.Max(0, path.Count - 7)];
                    if (!TierOk(v, end.tier) || end.section == PathSection.Village || end.section == PathSection.Ford) continue;
                    if (!TouchesOther(index, cell, i, end.position)) continue;
                    bool dup = false;
                    foreach (Vector3 q in seen) if (Flat(q, end.position) < 30f) { dup = true; break; }
                    if (dup) continue;
                    seen.Add(end.position);
                    int hamlet;
                    if (!RingOk(v, end.position, out hamlet)) continue;
                    // Beside the fork, on the branch side, a little way into the branch.
                    Vector3 into = inner.position - end.position;
                    into.y = 0f;
                    if (into.sqrMagnitude < 0.01f) continue;
                    into.Normalize();
                    float side = rnd.NextDouble() < 0.5 ? -1f : 1f;
                    Vector3 away = new Vector3(into.z, 0f, -into.x) * side;
                    Vector3 pos = end.position + into * 3f + away * (end.half + Range(v.edgeOffset.x, v.edgeOffset.y));
                    pos.y = TerrainQuery.Height(pos.x, pos.z);
                    if (float.IsNaN(pos.y)) continue;
                    list.Add(new Anchor { position = pos, forward = away, side = into, baseY = pos.y, forest = end.forest, hamlet = -1,
                                          clearance = end.half + v.edgeOffset.x * 0.9f });
                }
            }
        }

        bool TouchesOther(Dictionary<long, List<int>> index, float cell, int self, Vector3 p)
        {
            int bx = Mathf.FloorToInt(p.x / cell), bz = Mathf.FloorToInt(p.z / cell);
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    List<int> l;
                    if (!index.TryGetValue(PathSectionSampler.Key(bx + dx, bz + dz), out l)) continue;
                    foreach (int other in l)
                    {
                        if (other == self) continue;
                        foreach (PathSample q in sampler.Paths[other])
                            if (Flat(q.position, p) <= JunctionReach) return true;
                    }
                }
            return false;
        }

        // ------------------------------------------------------------------ checks

        bool Spaced(PathVignetteSet.Vignette v, Vector3 p)
        {
            foreach (var kv in placed)
            {
                float d = Flat(kv.Value, p);
                if (kv.Key == v.id) { if (d < v.spacingSame) return false; continue; }
                PathVignetteSet.Vignette other;
                byId.TryGetValue(kv.Key, out other);
                // Between two hand-made scenes: the placed one's own value (as tuned); with an imported one, the
                // larger of the two, except next to signage.
                bool legacy = other == null || (v.id < PathVignetteImport.FirstId && other.id < PathVignetteImport.FirstId);
                float need = legacy ? v.spacingOthers
                           : other.marker ? other.spacingOthers
                           : v.marker ? v.spacingOthers
                           : Mathf.Max(v.spacingOthers, other.spacingOthers);
                if (other != null && SameFamily(v, other)) need = Mathf.Max(need, Mathf.Max(v.familySpacing, other.familySpacing));
                if (d < need) return false;
            }
            return true;
        }

        /// <summary>Near-duplicate stories: they share one of their comma-separated family tags.</summary>
        static bool SameFamily(PathVignetteSet.Vignette a, PathVignetteSet.Vignette b)
        {
            if (string.IsNullOrEmpty(a.family) || string.IsNullOrEmpty(b.family)) return false;
            foreach (string x in a.family.Split(','))
            {
                string t = x.Trim();
                if (t.Length == 0) continue;
                foreach (string y in b.family.Split(','))
                    if (y.Trim() == t) return true;
            }
            return false;
        }

        bool Fits(PathVignetteSet.Vignette v, Anchor a)
        {
            Vector3 p = a.position;
            float r = Mathf.Max(0.5f, v.radius);
            bool ford = v.anchor == VignetteAnchor.Ford;
            if (!ford)
            {
                if (p.y < sampler.WaterLevel + 0.3f) { reject[1]++; return false; }
                // Footprint: dry, its mean plane not too steep, and not too bumpy around that plane.
                var hs = new float[8];
                for (int i = 0; i < 8; i++)
                {
                    float ang = i * Mathf.PI / 4f;
                    hs[i] = TerrainQuery.Height(p.x + Mathf.Cos(ang) * r, p.z + Mathf.Sin(ang) * r);
                    if (float.IsNaN(hs[i]) || hs[i] < sampler.WaterLevel + 0.2f) { reject[3]++; return false; }
                }
                float gx = (hs[0] - hs[4]) / (2f * r), gz = (hs[2] - hs[6]) / (2f * r);
                if (Mathf.Atan(Mathf.Sqrt(gx * gx + gz * gz)) * Mathf.Rad2Deg > v.maxSlope) { reject[2]++; return false; }
                float bump = 0f;
                for (int i = 0; i < 8; i++)
                {
                    float ang = i * Mathf.PI / 4f;
                    float plane = p.y + (gx * Mathf.Cos(ang) + gz * Mathf.Sin(ang)) * r;
                    bump = Mathf.Max(bump, Mathf.Abs(hs[i] - plane));
                }
                if (bump > v.maxRelief * 0.5f) { reject[3]++; return false; }
                // Not nearer to another trail than to its own (pieces reach the host trail's edge at most).
                if (centreline.Distance(p.x, p.z, a.clearance + 1f) < a.clearance) { reject[4]++; return false; }
                if (dressing != null && dressing.StoneNear(p, r * 0.8f)) { reject[5]++; return false; }
            }
            if (sampler.TreesWithin(p.x, p.z, r * 0.8f + 0.3f) > 0 || sampler.TallTreeNear(p.x, p.z, r * 0.8f)) { reject[6]++; return false; }
            if (v.maxWaterDistance > 0f && !WaterWithin(p, v.maxWaterDistance)) { reject[7]++; return false; }
            return true;
        }

        bool WaterWithin(Vector3 p, float distance)
        {
            for (float d = 8f; d <= distance + 0.1f; d += 8f)
                for (int i = 0; i < 12; i++)
                {
                    float ang = i * Mathf.PI / 6f;
                    float h = TerrainQuery.Height(p.x + Mathf.Cos(ang) * d, p.z + Mathf.Sin(ang) * d);
                    if (!float.IsNaN(h) && h < sampler.WaterLevel) return true;
                }
            return false;
        }

        // ------------------------------------------------------------------ placing

        /// <summary>Places one copy; returns the number of props written (0: nothing usable).</summary>
        int Place(PathVignetteSet.Vignette v, Anchor a)
        {
            var pending = new List<Pending>();
            float previousTop = a.position.y;
            float yawAll = Range(-12f, 12f);
            Quaternion frame = Quaternion.LookRotation(a.forward, Vector3.up) * Quaternion.Euler(0f, yawAll, 0f);
            foreach (PathVignetteSet.Piece piece in v.pieces)
            {
                if (piece == null || rnd.NextDouble() > piece.probability) continue;
                GameObject prefab = Pick(piece);
                if (prefab == null) continue;
                Bounds b = LocalBounds(prefab);
                if (b.size == Vector3.zero) continue;

                // Scale: fit the longest dimension, stretch, jitter.
                float longest = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
                Vector3 scale;
                if (piece.fitToSpan)
                {
                    // Spanning a ford: only the length follows the ford (planks keep their section).
                    Vector3 st = piece.stretch;
                    st.z *= (a.span + piece.fitSize) / longest;
                    scale = OrientedStretch(b, piece.orient, st) * (1f + Range(-piece.scaleJitter, piece.scaleJitter) * 0.3f);
                }
                else
                {
                    float k = piece.fitSize > 0f ? piece.fitSize / longest : 1f;
                    k *= 1f + Range(-piece.scaleJitter, piece.scaleJitter);
                    scale = OrientedStretch(b, piece.orient, piece.stretch) * k;
                }

                // Rotation: orient the longest axis, then the piece's own rotation and jitter, in the anchor frame.
                Vector3 offset = piece.offset + new Vector3(Range(-piece.offsetJitter, piece.offsetJitter), 0f,
                                                            Range(-piece.offsetJitter, piece.offsetJitter));
                if (piece.spanEnd != 0) offset.z += Mathf.Sign(piece.spanEnd) * a.span * 0.5f;
                Vector3 world = a.position + frame * new Vector3(offset.x, 0f, offset.z);
                float ground = TerrainQuery.Height(world.x, world.z);
                if (float.IsNaN(ground)) continue;
                Quaternion rot = frame
                                 * Quaternion.Euler(piece.rotation.x + Range(-piece.tiltJitter, piece.tiltJitter),
                                                    piece.rotation.y + Range(-piece.yawJitter, piece.yawJitter),
                                                    piece.rotation.z + Range(-piece.tiltJitter, piece.tiltJitter))
                                 * Orientation(b, piece.orient);
                if (piece.seat == VignetteSeat.Ground && piece.alignToGround > 0f)
                {
                    Vector3 n = Vector3.Slerp(Vector3.up, TerrainQuery.Normal(world.x, world.z), piece.alignToGround);
                    rot = Quaternion.FromToRotation(Vector3.up, n) * rot;
                }

                // Height: the rotated, scaled bounds' bottom (or centre) where the seat wants it.
                float minY, maxY, midY;
                RotatedHeights(b, rot, scale, out minY, out maxY, out midY);
                float y;
                switch (piece.seat)
                {
                    case VignetteSeat.OnPrevious: y = previousTop - piece.sink - minY; break;
                    // Float: from the ford deck height, else from the piece's own ground (the footprint may slope).
                    case VignetteSeat.Float: y = (v.anchor == VignetteAnchor.Ford ? a.baseY : ground) + piece.lift + offset.y - midY; break;
                    default: y = ground - piece.sink - minY + offset.y; break;
                }
                world.y = y;
                previousTop = y + maxY;
                pending.Add(new Pending { prefab = prefab, position = world, rotation = rot, scale = scale, solid = piece.solid });
            }
            if (pending.Count == 0) return 0;
            foreach (Pending p in pending) data.Add(p.prefab, p.position, p.rotation, p.scale, p.solid, v.id);
            return pending.Count;
        }

        struct Pending
        {
            public GameObject prefab;
            public Vector3 position, scale;
            public Quaternion rotation;
            public bool solid;
        }

        GameObject Pick(PathVignetteSet.Piece piece)
        {
            var usable = new List<GameObject>();
            foreach (GameObject g in piece.prefabs)
                if (g != null && IsUrp(g)) usable.Add(g);
            return usable.Count == 0 ? null : usable[rnd.Next(usable.Count)];
        }

        /// <summary>False if a material of the prefab uses a Built-in / HDRP / broken shader (pink in URP).</summary>
        bool IsUrp(GameObject prefab)
        {
            bool ok;
            if (urpCache.TryGetValue(prefab, out ok)) return ok;
            ok = true;
            // Only what PathPropRenderer draws: LOD0 when there is a LODGroup (packs hide a "_Collider" mesh with the
            // default material outside it).
            var drawn = new List<Renderer>();
            LODGroup lod = prefab.GetComponentInChildren<LODGroup>(true);
            if (lod != null && lod.lodCount > 0) drawn.AddRange(lod.GetLODs()[0].renderers);
            else foreach (MeshRenderer mr in prefab.GetComponentsInChildren<MeshRenderer>(true)) if (!mr.name.EndsWith("_Collider")) drawn.Add(mr);
            foreach (Renderer r in drawn)
                if (r != null)
                foreach (Material m in r.sharedMaterials)
                {
                    if (m == null || m.shader == null) continue;
                    string n = m.shader.name;
                    if (n.StartsWith("Standard") || n == "Autodesk Interactive" || n.StartsWith("Legacy Shaders") ||
                        n.StartsWith("HDRP/") || n == "Hidden/InternalErrorShader" || !m.shader.isSupported)
                        ok = false;
                }
            if (!ok) skippedPrefabs.Add(prefab.name);
            urpCache[prefab] = ok;
            return ok;
        }

        /// <summary>Mesh bounds in the prefab root's space (the root's own transform excluded, as the renderer does).</summary>
        Bounds LocalBounds(GameObject prefab)
        {
            Bounds result;
            if (boundsCache.TryGetValue(prefab, out result)) return result;
            bool any = false;
            Matrix4x4 toRoot = prefab.transform.worldToLocalMatrix;
            foreach (MeshFilter mf in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                Bounds mb = mf.sharedMesh.bounds;
                Matrix4x4 m = toRoot * mf.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 c = m.MultiplyPoint3x4(mb.center + Vector3.Scale(mb.extents,
                        new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
                    if (!any) { result = new Bounds(c, Vector3.zero); any = true; }
                    else result.Encapsulate(c);
                }
            }
            if (!any) result = new Bounds(Vector3.zero, Vector3.zero);
            boundsCache[prefab] = result;
            return result;
        }

        static Vector3 Axis(int i) => i == 0 ? Vector3.right : i == 1 ? Vector3.up : Vector3.forward;

        static int LongestAxis(Bounds b)
        {
            Vector3 s = b.size;
            return s.x >= s.y && s.x >= s.z ? 0 : s.y >= s.z ? 1 : 2;
        }

        /// <summary>Turns the longest mesh axis onto up / forward / side.</summary>
        static Quaternion Orientation(Bounds b, VignetteOrient orient)
        {
            if (orient == VignetteOrient.AsModelled) return Quaternion.identity;
            if (orient == VignetteOrient.LyingFlat)
            {
                Vector3 s = b.size;
                int longest = LongestAxis(b);
                int thinnest = s.x <= s.y && s.x <= s.z ? 0 : s.y <= s.z ? 1 : 2;
                if (thinnest == longest) thinnest = (longest + 1) % 3;
                return Quaternion.LookRotation(Vector3.forward, Vector3.up)
                       * Quaternion.Inverse(Quaternion.LookRotation(Axis(longest), Axis(thinnest)));
            }
            int axis = LongestAxis(b);
            Vector3 from = axis == 0 ? Vector3.right : axis == 1 ? Vector3.up : Vector3.forward;
            Vector3 to = orient == VignetteOrient.LongestUp ? Vector3.up
                       : orient == VignetteOrient.LongestForward ? Vector3.forward : Vector3.right;
            return Quaternion.FromToRotation(from, to);
        }

        /// <summary>
        /// The piece's stretch is given in the oriented frame (y = up after orientation); map it back onto the
        /// mesh axes so the scale applies before the rotation.
        /// </summary>
        static Vector3 OrientedStretch(Bounds b, VignetteOrient orient, Vector3 st)
        {
            if (st == Vector3.one || orient == VignetteOrient.AsModelled) return st;
            Quaternion q = Orientation(b, orient);
            Vector3 result = Vector3.one;
            for (int axis = 0; axis < 3; axis++)
            {
                Vector3 meshAxis = axis == 0 ? Vector3.right : axis == 1 ? Vector3.up : Vector3.forward;
                Vector3 o = q * meshAxis;
                float f = Mathf.Abs(o.x) * st.x + Mathf.Abs(o.y) * st.y + Mathf.Abs(o.z) * st.z;
                if (axis == 0) result.x = f; else if (axis == 1) result.y = f; else result.z = f;
            }
            return result;
        }

        static void RotatedHeights(Bounds b, Quaternion rot, Vector3 scale, out float min, out float max, out float mid)
        {
            min = float.MaxValue;
            max = float.MinValue;
            for (int i = 0; i < 8; i++)
            {
                Vector3 c = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                float y = (rot * Vector3.Scale(c, scale)).y;
                if (y < min) min = y;
                if (y > max) max = y;
            }
            mid = (min + max) * 0.5f;
        }

        // ------------------------------------------------------------------ helpers

        static float Flat(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        float Range(float a, float b) => a + (float)rnd.NextDouble() * (b - a);

        /// <summary>Shuffles list[from, to).</summary>
        void Shuffle<T>(List<T> list, int from, int to)
        {
            for (int i = to - 1; i > from; i--)
            {
                int j = from + rnd.Next(i - from + 1);
                T t = list[i]; list[i] = list[j]; list[j] = t;
            }
        }

        /// <summary>
        /// Glowing mushrooms in the vignettes: night-only emission on the path renderer (same materials and ramp
        /// as the hamlet dressing). Call before PathPropRenderer.Build.
        /// </summary>
        public static void SetupNightGlow(PathPropRenderer renderer)
        {
            var caps = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>("Assets/Models/Props/Rustic/GlowMushrooms/GlowMushrooms.mat");
            var pool = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>("Assets/Models/Props/Rustic/GlowMushrooms/GlowMushrooms_Pool.mat");
            if (caps == null && pool == null) return;
            var glow = renderer.GetComponent<PathPropNightGlow>();     // no ??: Unity fake-null
            if (glow == null) glow = renderer.gameObject.AddComponent<PathPropNightGlow>();
            glow.entries.Clear();
            if (caps != null)
                glow.entries.Add(new PathPropNightGlow.Entry { material = caps, property = "_EmissionColor",
                                                               day = Color.black, night = caps.GetColor("_EmissionColor") });
            if (pool != null)
            {
                Color c = pool.GetColor("_BaseColor");
                glow.entries.Add(new PathPropNightGlow.Entry { material = pool, property = "_BaseColor",
                                                               day = new Color(0f, 0f, 0f, c.a), night = c });
            }
        }
    }
}
