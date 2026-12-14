using System.Collections.Generic;
using Claudius.EditorTools.WorldPopulation;
using UnityEngine;

namespace Claudius.EditorTools.Water
{
    /// <summary>A cliff face where a waterfall can fall into the water below.</summary>
    public class WaterfallSite
    {
        public string Name;
        public bool Big;
        public Vector3 Lip;          // top of the face (ground)
        public Vector3 Foot;         // bottom of the face (ground)
        public Vector3 Dir;          // horizontal unit vector, from the cliff outwards
        public float Drop;           // lip - foot (m)
        public float MeanAngle;      // of the face, lip to foot (deg)
        public float Width;          // falling water width (m)
        public float PoolRadius;     // m
        public Vector3 PoolCenter;   // on the water surface
        public List<Vector3> Outflow = new List<Vector3>(); // pool -> nearest existing water
        public float WaterDistance;  // foot -> water (m)
        public float ViewerDistance; // foot -> nearest path / village / zone (m)
        public float Score;
        public float RibbonScore;    // ribbons: height matters less, being seen more

        public Vector3 Side => new Vector3(-Dir.z, 0f, Dir.x);

        public override string ToString()
        {
            return string.Format("{0}: {1} drop {2:0} m, face {3:0} deg, width {4:0.0} m, lip ({5:0},{6:0},{7:0}), " +
                                 "foot {8:0.0} m from water, {9:0} m from paths/villages, score {10:0.0}",
                Name, Big ? "BIG" : "ribbon", Drop, MeanAngle, Width, Lip.x, Lip.y, Lip.z,
                WaterDistance, ViewerDistance, Score);
        }
    }

    public class WaterfallSiteSettings
    {
        public float ScanStep = 6f;
        public float SeedSteepness = 55f;      // a face cell must be at least this steep
        public float MinMeanAngle = 50f;       // lip-to-foot mean angle
        public float MinDrop = 20f, MaxDrop = 120f, BigDrop = 50f;
        public float MaxFootAboveWater = 8f;
        public float MaxWaterDistance = 40f;
        public int MaxBig = 4, MaxTotal = 11, MinTotal = 6;
        public float SpacingBig = 350f, Spacing = 200f;
        public float MinProtectedDistanceFoot = 25f, MinProtectedDistanceLip = 8f;
        public int Seed = 1717;

        public static WaterfallSiteSettings Default => new WaterfallSiteSettings();

        /// <summary>Looser criteria, used when the strict pass finds too few sites.</summary>
        public WaterfallSiteSettings Relaxed()
        {
            var s = (WaterfallSiteSettings)MemberwiseClone();
            s.SeedSteepness = 48f;
            s.MinMeanAngle = 42f;
            s.MaxFootAboveWater = 14f;
            s.MaxWaterDistance = 60f;
            s.Spacing = 160f;
            return s;
        }
    }

    /// <summary>
    /// Finds steep faces whose foot is at, or just above, a lake / river: walks
    /// down and up the slope from every steep cell to get the foot and the lip,
    /// keeps faces high, steep and close to water, prefers the ones seen from
    /// paths and villages, then picks a few big falls and more thin ribbons, spread
    /// across the world.
    /// </summary>
    public static class WaterfallSiteFinder
    {
        const float WalkStep = 2f;
        const int MaxWalk = 90;
        static readonly float GentleSlope = Mathf.Tan(30f * Mathf.Deg2Rad);

        public static List<WaterfallSite> Find(SceneTerrainHeightField field, float waterLevel, WaterfallSiteSettings s,
                                               ProtectedAreaMap protectedMap, List<Vector3> viewers, System.Text.StringBuilder log)
        {
            var water = new WaterProximityMap(field, waterLevel);
            List<WaterfallSite> candidates = Candidates(field, waterLevel, s, protectedMap, viewers, water);
            log?.AppendFormat("[Water] Waterfall candidates (strict): {0}\n", candidates.Count);
            List<WaterfallSite> picked = Pick(candidates, s);
            if (picked.Count < s.MinTotal)
            {
                WaterfallSiteSettings relaxed = s.Relaxed();
                List<WaterfallSite> more = Candidates(field, waterLevel, relaxed, protectedMap, viewers, water);
                log?.AppendFormat("[Water] Too few sites ({0}): relaxed pass, {1} candidates.\n", picked.Count, more.Count);
                candidates.AddRange(more);
                picked = Pick(candidates, relaxed);
            }

            var rng = new System.Random(s.Seed);
            int index = 1;
            foreach (WaterfallSite site in picked)
            {
                site.Name = string.Format("Waterfall_{0:00}_{1}", index++, site.Big ? "Big" : "Ribbon");
                site.Width = site.Big ? Mathf.Clamp(site.Drop * 0.3f, 14f, 34f) : (float)(2.5 + rng.NextDouble() * 3.0);
                site.PoolRadius = site.Big ? Mathf.Clamp(site.Width * 0.8f, 10f, 20f) : Mathf.Clamp(site.Width * 1.3f + 3f, 5f, 9f);
                Vector3 c = site.Foot + site.Dir * (site.PoolRadius * 0.45f);
                site.PoolCenter = new Vector3(c.x, waterLevel, c.z);
                site.Outflow = TraceOutflow(site.PoolCenter, water, waterLevel);
            }
            return picked;
        }

        static List<WaterfallSite> Candidates(SceneTerrainHeightField field, float waterLevel, WaterfallSiteSettings s,
                                              ProtectedAreaMap protectedMap, List<Vector3> viewers, WaterProximityMap water)
        {
            var list = new List<WaterfallSite>();
            Rect area = field.Area;
            float margin = 40f;
            for (float z = area.yMin + margin; z < area.yMax - margin; z += s.ScanStep)
                for (float x = area.xMin + margin; x < area.xMax - margin; x += s.ScanStep)
                {
                    // cheap filters first: near some water, steep, above the water
                    if (water.DistanceAt(x, z) > s.MaxWaterDistance + 160f) continue;
                    if (field.Steepness(x, z) < s.SeedSteepness) continue;
                    float h = field.Height(x, z);
                    if (h < waterLevel + 4f) continue;

                    WaterfallSite site = Evaluate(field, waterLevel, s, protectedMap, viewers, water, x, z);
                    if (site != null) list.Add(site);
                }
            return list;
        }

        static WaterfallSite Evaluate(SceneTerrainHeightField field, float waterLevel, WaterfallSiteSettings s,
                                      ProtectedAreaMap protectedMap, List<Vector3> viewers, WaterProximityMap water,
                                      float x, float z)
        {
            const float e = 3f;
            float gx = (field.Height(x + e, z) - field.Height(x - e, z)) / (2f * e);
            float gz = (field.Height(x, z + e) - field.Height(x, z - e)) / (2f * e);
            var down = new Vector2(-gx, -gz);
            if (down.sqrMagnitude < 1e-6f) return null;
            down.Normalize();

            Vector2 foot = Walk(field, new Vector2(x, z), down, true);
            Vector2 lip = Walk(field, new Vector2(x, z), -down, false);
            float hFoot = field.Height(foot.x, foot.y);
            float hLip = field.Height(lip.x, lip.y);
            float drop = hLip - hFoot;
            float span = Vector2.Distance(foot, lip);
            if (drop < s.MinDrop || drop > s.MaxDrop || span < 1f) return null;
            float mean = Mathf.Atan2(drop, span) * Mathf.Rad2Deg;
            if (mean < s.MinMeanAngle) return null;
            if (hFoot > waterLevel + s.MaxFootAboveWater) return null;
            float waterDistance = water.DistanceAt(foot.x, foot.y);
            if (waterDistance > s.MaxWaterDistance) return null;
            if (protectedMap.DistanceAt(foot.x, foot.y) < s.MinProtectedDistanceFoot) return null;
            if (protectedMap.DistanceAt(lip.x, lip.y) < s.MinProtectedDistanceLip) return null;

            // the face must be wide enough: the same drop a little to each side
            var side = new Vector2(-down.y, down.x);
            float lateralOk = 0f;
            foreach (float k in new[] { -6f, 6f })
            {
                Vector2 l = lip + side * k, f = foot + side * k;
                float d = field.Height(l.x, l.y) - field.Height(f.x, f.y);
                if (d > drop * 0.6f) lateralOk += 0.5f;
            }
            if (lateralOk < 0.5f) return null;

            float viewer = NearestViewer(viewers, foot);
            float visibility = viewer < 60f ? 0.6f : viewer < 800f ? 1.8f - viewer / 800f : 0.8f;
            float footPenalty = 1f - Mathf.Clamp01((hFoot - waterLevel) / (s.MaxFootAboveWater * 2f));
            float waterPenalty = 1f - 0.5f * Mathf.Clamp01(waterDistance / s.MaxWaterDistance);

            float score = Mathf.Pow(drop, 0.8f) * (mean / 60f) * visibility * footPenalty * waterPenalty * (0.5f + 0.5f * lateralOk);
            return new WaterfallSite
            {
                Lip = new Vector3(lip.x, hLip, lip.y),
                Foot = new Vector3(foot.x, hFoot, foot.y),
                Dir = new Vector3(down.x, 0f, down.y),
                Drop = drop,
                MeanAngle = mean,
                Big = drop >= s.BigDrop,
                WaterDistance = waterDistance,
                ViewerDistance = viewer,
                Score = score,
                RibbonScore = score / Mathf.Pow(drop, 0.6f),
            };
        }

        /// <summary>Walks along dir while the slope stays steep (two gentle steps in a row end the face).</summary>
        static Vector2 Walk(SceneTerrainHeightField field, Vector2 start, Vector2 dir, bool downhill)
        {
            Vector2 pos = start, lastSteep = start;
            float h = field.Height(pos.x, pos.y);
            int gentle = 0;
            for (int i = 0; i < MaxWalk; i++)
            {
                Vector2 next = pos + dir * WalkStep;
                float hn = field.Height(next.x, next.y);
                float slope = (downhill ? h - hn : hn - h) / WalkStep;
                pos = next;
                h = hn;
                if (slope >= GentleSlope) { lastSteep = pos; gentle = 0; }
                else if (++gentle >= 2) break;
            }
            return lastSteep;
        }

        static float NearestViewer(List<Vector3> viewers, Vector2 p)
        {
            float best = float.MaxValue;
            foreach (Vector3 v in viewers)
            {
                float dx = v.x - p.x, dz = v.z - p.y;
                float d = dx * dx + dz * dz;
                if (d < best) best = d;
            }
            return Mathf.Sqrt(best);
        }

        static List<WaterfallSite> Pick(List<WaterfallSite> candidates, WaterfallSiteSettings s)
        {
            candidates.Sort((a, b) => b.Score.CompareTo(a.Score));
            var picked = new List<WaterfallSite>();
            int big = 0;
            // big falls first (well apart), then ribbons
            foreach (WaterfallSite c in candidates)
            {
                if (!c.Big || big >= s.MaxBig) continue;
                if (TooClose(picked, c, s.SpacingBig)) continue;
                picked.Add(c);
                big++;
            }
            candidates.Sort((a, b) => b.RibbonScore.CompareTo(a.RibbonScore));
            foreach (WaterfallSite c in candidates)
            {
                if (picked.Count >= s.MaxTotal) break;
                if (picked.Contains(c)) continue;
                if (TooClose(picked, c, s.Spacing)) continue;
                c.Big = false; // the big falls were chosen above: every other face gets a thin ribbon
                picked.Add(c);
            }
            return picked;
        }

        static bool TooClose(List<WaterfallSite> picked, WaterfallSite c, float spacing)
        {
            foreach (WaterfallSite p in picked)
            {
                float dx = p.Foot.x - c.Foot.x, dz = p.Foot.z - c.Foot.z;
                if (dx * dx + dz * dz < spacing * spacing) return true;
            }
            return false;
        }

        /// <summary>Points from the pool down the water-distance gradient to the nearest lake / river.</summary>
        static List<Vector3> TraceOutflow(Vector3 from, WaterProximityMap water, float waterLevel)
        {
            var points = new List<Vector3> { from };
            Vector2 p = new Vector2(from.x, from.z);
            const float step = 3f, e = 8f;
            for (int i = 0; i < 25; i++)
            {
                if (water.DistanceAt(p.x, p.y) <= 0.5f) break;
                float gx = water.DistanceAt(p.x + e, p.y) - water.DistanceAt(p.x - e, p.y);
                float gz = water.DistanceAt(p.x, p.y + e) - water.DistanceAt(p.x, p.y - e);
                var g = new Vector2(-gx, -gz);
                if (g.sqrMagnitude < 1e-6f) break;
                p += g.normalized * step;
                points.Add(new Vector3(p.x, waterLevel, p.y));
            }
            return points;
        }
    }
}
