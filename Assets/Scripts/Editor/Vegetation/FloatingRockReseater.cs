using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Claudius.EditorTools.Vegetation
{
    /// <summary>
    /// Finds the rock objects under "VegetationRocks" that float off the ground, barely touch it,
    /// or overhang a steep slope (air under a third of their footprint), measured on their mesh vertices (see RockObjectPlacer.ExposedFraction), and seats them
    /// back. "Report" changes nothing: it logs the counts, the worst cases and selects them.
    /// "Reseat" moves them (Undo-able, scene marked dirty, never saved):
    ///   - on steep ground (> 35 degrees), slid horizontally along the slope until 25-45 % of the
    ///     piece is exposed and it no longer overhangs the slope below (same rule as the generator);
    ///   - on gentler ground, lowered until about 15 % of the piece is buried.
    /// A piece that would need to move more than MaxMove metres is left alone and reported.
    /// </summary>
    public static class FloatingRockReseater
    {
        const float SteepSlope = 35f;
        const float PerchedBuried = 0.12f;   // less buried than this = perched
        const float PerchedGap = 0.3f;       // lowest vertex more than this above ground = floating
        const float MaxMove = 2f;
        const float OverhangLimit = 0.34f;  // share of the footprint with air below (steep ground)

        [MenuItem("Tools/Claudius/Vegetation/Rocks - Report Floating (dry run)", priority = 70)]
        static void ReportMenu() => Debug.Log(Run(false));

        [MenuItem("Tools/Claudius/Vegetation/Rocks - Reseat Floating", priority = 71)]
        static void ReseatMenu() => Debug.Log(Run(true));

        struct Case { public GameObject go; public float buried, gap, overhang, move; public bool steep; }

        /// <summary>Returns a report. apply = false never leaves anything moved.</summary>
        public static string Run(bool apply)
        {
            var root = GameObject.Find("/" + RockObjectPlacer.RootName);
            if (root == null) return "[Rocks] no " + RockObjectPlacer.RootName + " root in the scene.";

            var bad = new List<Case>();
            int total = 0, moved = 0, tooFar = 0;
            foreach (Transform tile in root.transform)
                foreach (Transform rock in tile)
                {
                    total++;
                    GameObject go = rock.gameObject;
                    Terrain terrain = TerrainUnder(rock.position);
                    if (terrain == null) continue;
                    float buried = 1f - RockObjectPlacer.ExposedFraction(go, terrain);
                    float gap = RockObjectPlacer.LowestClearance(go, terrain);
                    Vector3 normal = NormalAt(terrain, rock.position);
                    bool steep = Vector3.Angle(Vector3.up, normal) > SteepSlope;
                    float overhang = steep ? RockObjectPlacer.OverhangFraction(go, terrain) : 0f;
                    if (buried >= PerchedBuried && gap <= PerchedGap && overhang <= OverhangLimit) continue;

                    Vector3 before = rock.position;
                    Seat(go, terrain, normal, steep);
                    float move = Vector3.Distance(before, rock.position);
                    bool ok = move <= MaxMove;
                    if (!ok) tooFar++;
                    if (apply && ok)
                    {
                        Vector3 after = rock.position;
                        rock.position = before;
                        Undo.RecordObject(rock, "Reseat floating rocks");
                        rock.position = after;
                        moved++;
                    }
                    else rock.position = before;
                    bad.Add(new Case { go = go, buried = buried, gap = gap, overhang = overhang, move = move, steep = steep });
                }

            if (apply && moved > 0) EditorSceneManager.MarkSceneDirty(root.scene);
            bad.Sort((a, b) => b.overhang.CompareTo(a.overhang) != 0 ? b.overhang.CompareTo(a.overhang) : b.gap.CompareTo(a.gap));
            var sel = new List<Object>();
            foreach (var c in bad) sel.Add(c.go);
            Selection.objects = sel.ToArray();

            var sb = new StringBuilder();
            sb.AppendFormat("[Rocks] {0}: {1} rocks, {2} floating/perched ({3:P1}), {4} need > {5} m ({6:P1} of all){7}\n",
                apply ? "Reseat" : "Report (dry run)", total, bad.Count, total > 0 ? (float)bad.Count / total : 0f,
                tooFar, MaxMove, total > 0 ? (float)tooFar / total : 0f, apply ? ", moved " + moved : "");
            for (int i = 0; i < Mathf.Min(20, bad.Count); i++)
            {
                var c = bad[i];
                Vector3 p = c.go.transform.position;
                sb.AppendFormat("  {0} @({1:F0},{2:F0},{3:F0}) buried {4:P0} gap {5:F2} m overhang {6:P0} move {7:F2} m {8}\n",
                    c.go.name, p.x, p.y, p.z, c.buried, c.gap, c.overhang, c.move, c.steep ? "steep" : "flat");
            }
            return sb.ToString();
        }

        static void Seat(GameObject go, Terrain terrain, Vector3 normal, bool steep)
        {
            if (steep)
            {
                Vector3 downhill = new Vector3(normal.x, 0f, normal.z).normalized;
                RockObjectPlacer.ExposeOnFace(go, terrain, downhill);
                return;
            }
            Transform t = go.transform;
            for (int i = 0; i < 80 && RockObjectPlacer.ExposedFraction(go, terrain) > 0.85f; i++)
                t.position += Vector3.down * 0.05f;
        }

        static Terrain TerrainUnder(Vector3 w)
        {
            foreach (var t in Terrain.activeTerrains)
            {
                Vector3 o = t.GetPosition(), size = t.terrainData.size;
                if (w.x >= o.x && w.x <= o.x + size.x && w.z >= o.z && w.z <= o.z + size.z) return t;
            }
            return null;
        }

        static Vector3 NormalAt(Terrain t, Vector3 w)
        {
            Vector3 o = t.GetPosition(), size = t.terrainData.size;
            return t.terrainData.GetInterpolatedNormal((w.x - o.x) / size.x, (w.z - o.z) / size.z);
        }
    }
}
