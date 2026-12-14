using System.Collections.Generic;
using System.Text;
using Claudius.EditorTools.WorldPopulation;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.Paths
{
    /// <summary>
    /// Adds dead-end trail branches from the existing WorldPathNetwork to points of interest
    /// (waterfall viewpoints): routed with the Populate World cost grid (grade, water, obstacles,
    /// reuse of the existing roads), kept out of the given circles (plunge pools), smoothed, then
    /// levelled / painted like the other paths and appended to the network (from = "Trail junction").
    /// Re-runnable: a branch whose "to" name already exists is replaced. Run Dress Paths afterwards.
    /// </summary>
    public static class PathBranchBuilder
    {
        public const string JunctionName = "Trail junction";

        public static string BuildAll(PathDressingSettings s)
        {
            WorldPathNetwork network = Object.FindFirstObjectByType<WorldPathNetwork>();
            if (network == null) return "no WorldPathNetwork";
            if (s.branches == null || s.branches.Count == 0) return "no branch target in the settings";

            WorldPopulationSettings ws = WorldPopulationDefaults.LoadOrCreate();
            SceneTerrainHeightField field = SceneTerrainHeightField.FromOpenScene();
            float water = WorldReliefMenu.FindWaterLevel();
            var report = new StringBuilder();

            Undo.RecordObject(network, "Add Trail Branches");
            network.paths.RemoveAll(p => p.from == JunctionName && s.branches.Exists(b => b.name == p.to));

            var keepOut = new List<Bounds>();
            foreach (var b in s.branches)
                if (b.keepOutRadius > 0f)
                    keepOut.Add(new Bounds(new Vector3(b.keepOutCentre.x, 0f, b.keepOutCentre.y),
                                           new Vector3(b.keepOutRadius * 2f, 1000f, b.keepOutRadius * 2f)));

            var grid = new PathCostGrid(field, water, ws, keepOut);
            var roadCells = new HashSet<int>();
            foreach (var path in network.paths)
                foreach (Vector3 p in path.points)
                {
                    int c = grid.CellIndex(p);
                    if (c >= 0) roadCells.Add(c);
                }
            grid.MarkRoad(roadCells);

            var plans = new List<PathPlan>();
            foreach (var b in s.branches)
            {
                var target = new Vector3(b.viewpoint.x, 0f, b.viewpoint.y);
                int goal = grid.CellIndex(target);
                if (goal < 0) { report.AppendLine("  " + b.name + ": viewpoint off the terrain"); continue; }
                grid.Unblock(target, grid.Cell);
                // Junction: the closest point of the existing network (straight line), outside every keep-out area.
                int start = -1;
                float best = float.PositiveInfinity;
                foreach (var existing in network.paths)
                {
                    if (existing.from == JunctionName) continue;
                    foreach (Vector3 p in existing.points)
                    {
                        if (InKeepOut(p, s)) continue;
                        float d = (new Vector2(p.x, p.z) - b.viewpoint).sqrMagnitude;
                        int c = grid.CellIndex(p);
                        if (c >= 0 && d < best) { best = d; start = c; }
                    }
                }
                if (start < 0) { report.AppendLine("  " + b.name + ": no junction found"); continue; }
                float cost;
                List<int> route = grid.AStar(start, goal, out cost);
                if (route == null || route.Count < 2) { report.AppendLine("  " + b.name + ": no route"); continue; }

                var raw = new List<Vector3>();
                foreach (int c in route) raw.Add(grid.CellCenter(c));
                raw[raw.Count - 1] = new Vector3(target.x, field.Height(target.x, target.z), target.z);
                List<Vector3> smooth = PathSmoother.Smooth(raw, ws.pathControlSpacing, ws.pathSampleSpacing, field);
                var plan = new PathPlan { From = JunctionName, To = b.name, Points = smooth };
                for (int i = 1; i < smooth.Count; i++) plan.Length += Vector3.Distance(smooth[i - 1], smooth[i]);
                plans.Add(plan);

                var path = new WorldPathNetwork.Path { from = JunctionName, to = b.name };
                for (int i = 0; i < smooth.Count; i += 2) path.points.Add(Grounded(smooth[i], field));
                path.points.Add(Grounded(smooth[smooth.Count - 1], field));
                network.paths.Add(path);
                report.AppendFormat("  {0}: {1:0} m from ({2:0}, {3:0})\n", b.name, plan.Length, raw[0].x, raw[0].z);
            }

            if (plans.Count > 0)
            {
                TerrainEditing.BeginUndo();
                string painted = PathTerrainPainter.Apply(field.Terrains, plans, ws, water, new ProtectedAreaMap(field.Area));
                report.AppendLine("  terrain: " + painted);
            }
            EditorUtility.SetDirty(network);
            return report.ToString();
        }

        static bool InKeepOut(Vector3 p, PathDressingSettings s)
        {
            foreach (var b in s.branches)
                if (b.keepOutRadius > 0f && (new Vector2(p.x, p.z) - b.keepOutCentre).magnitude < b.keepOutRadius) return true;
            return false;
        }

        static Vector3 Grounded(Vector3 p, IWorldHeightField field) => new Vector3(p.x, field.Height(p.x, p.z), p.z);
    }
}
