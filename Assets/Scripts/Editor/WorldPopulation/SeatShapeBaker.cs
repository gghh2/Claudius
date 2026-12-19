using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// Tools/Claudius/World/Hameaux/Sièges - cuire les formes (BUG-20261215-144635): finds the seat-like prefabs by name
    /// (<see cref="SeatRules"/>), reads their meshes and writes where one sits on each of them
    /// (<see cref="SeatShapeSet"/>, Assets/Resources/World/SeatShapes.asset), read at run time by <see cref="SeatIndex"/>.
    /// Prefabs looked at: those of every <see cref="PathPropSet"/>, those instanced in the open scenes, and those of
    /// the furniture folders below (so a piece placed later is already known).
    ///   - stool, stump: one place at the centre, at the height of the top there;
    ///   - chair: the backrest is what stands above 72 % of the height; the sitter faces away from it;
    ///   - bench, log: places every 0.6 m or so along the long axis; a backrest fixes the side, else both sides do.
    /// Re-runnable; touches no scene. Prints a report (and the prefabs left out, with the reason).
    /// </summary>
    public static class SeatShapeBaker
    {
        const string AssetPath = "Assets/Resources/World/SeatShapes.asset";
        const float BackFrom = 0.72f;        // share of the height above which a part is a backrest
        const float BackOffsetMin = 0.04f;   // backrest centre this far from the middle (m): there is one
        const float ProbeRadius = 0.15f;     // the seat height is the top of the mesh within this radius
        const float SeatSpacing = 0.6f;
        const float MinHeight = 0.12f, MaxHeight = 1.0f;   // of the surface above the prefab's base, before any scale

        /// <summary>Furniture a placer may use later: baked even when not in a scene yet.</summary>
        static readonly string[] Folders =
        {
            "Assets/RawWoodenFurnitureFree/Prefabs",
            "Assets/MedievalTavernPack/Prefabs/Furniture",
            "Assets/RainFall BenchAsset/URP/Prefabs",
            "Assets/Prefabs/Props",
        };

        [MenuItem("Tools/Claudius/World/Hameaux/Sièges - cuire les formes", priority = 213)]
        public static void BakeMenu() { Bake(); }

        /// <summary>Bakes the shapes; returns the report (also logged).</summary>
        public static string Bake()
        {
            var paths = new SortedSet<string>(System.StringComparer.Ordinal);
            foreach (string guid in AssetDatabase.FindAssets("t:PathPropSet"))
            {
                var set = AssetDatabase.LoadAssetAtPath<PathPropSet>(AssetDatabase.GUIDToAssetPath(guid));
                if (set == null || set.prefabs == null) continue;
                foreach (GameObject p in set.prefabs) if (p != null) paths.Add(AssetDatabase.GetAssetPath(p));
            }
            foreach (Transform t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (!PrefabUtility.IsAnyPrefabInstanceRoot(t.gameObject)) continue;
                string path = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(t.gameObject);
                if (!string.IsNullOrEmpty(path)) paths.Add(path);
            }
            var folders = new List<string>();
            foreach (string f in Folders) if (AssetDatabase.IsValidFolder(f)) folders.Add(f);
            if (folders.Count > 0)
                foreach (string guid in AssetDatabase.FindAssets("t:Prefab", folders.ToArray())) paths.Add(AssetDatabase.GUIDToAssetPath(guid));

            var shapes = new List<SeatShapeSet.Shape>();
            var report = new StringBuilder();
            var seenMesh = new HashSet<Mesh>();
            int matched = 0;
            foreach (string path in paths)
            {
                string name = Path.GetFileNameWithoutExtension(path);
                if (!SeatRules.Match(name, out SeatRules.Rule rule)) continue;
                matched++;
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null) continue;
                SeatShapeSet.Shape shape = Analyse(prefab, name, rule, out string why);
                if (shape == null) { report.AppendLine("  ecarte  " + name + " : " + why); continue; }
                if (shape.mesh != null && !seenMesh.Add(shape.mesh)) shape.mesh = null;   // a variant of a prefab already baked: found by prefab only
                shapes.Add(shape);
                var heights = new List<string>();
                foreach (SeatShapeSet.Point p in shape.rootPoints) heights.Add(p.position.y.ToString("F2"));
                report.AppendLine("  " + shape.kind + "  " + name + " : " + shape.rootPoints.Length + " place(s), hauteur " + string.Join(" / ", heights)
                                  + (shape.rootPoints[0].forward.sqrMagnitude > 0f ? ", dossier" : ""));
            }

            Directory.CreateDirectory(Path.GetDirectoryName(AssetPath));
            var asset = AssetDatabase.LoadAssetAtPath<SeatShapeSet>(AssetPath);
            if (asset == null)
            {
                asset = ScriptableObject.CreateInstance<SeatShapeSet>();
                AssetDatabase.CreateAsset(asset, AssetPath);
            }
            asset.shapes = shapes;
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssetIfDirty(asset);

            string summary = "[Seats] " + AssetPath + " : " + shapes.Count + " forme(s) sur " + matched + " prefab(s) au nom de siege ("
                             + paths.Count + " prefabs regardes).\n" + report;
            Debug.Log(summary);
            return summary;
        }

        // ------------------------------------------------------------------ one prefab

        static SeatShapeSet.Shape Analyse(GameObject prefab, string name, SeatRules.Rule rule, out string why)
        {
            why = null;
            Transform root = prefab.transform;
            Matrix4x4 toRoot = root.worldToLocalMatrix;
            var verts = new List<Vector3>();
            MeshFilter main = null;
            float mainVolume = -1f;
            foreach (MeshFilter mf in Lod0Filters(prefab))
            {
                Mesh mesh = mf.sharedMesh;
                if (mesh == null) continue;
                Matrix4x4 m = toRoot * mf.transform.localToWorldMatrix;
                Vector3[] vs = null;
                try { vs = mesh.vertices; } catch (System.Exception) { vs = null; }
                if (vs == null || vs.Length == 0) vs = Corners(mesh.bounds);
                foreach (Vector3 v in vs) verts.Add(m.MultiplyPoint3x4(v));
                Vector3 size = Vector3.Scale(mesh.bounds.size, mf.transform.lossyScale);
                float volume = Mathf.Abs(size.x * size.y * size.z);
                if (volume > mainVolume) { mainVolume = volume; main = mf; }
            }
            if (main == null || verts.Count < 3) { why = "aucun maillage"; return null; }

            var b = new Bounds(verts[0], Vector3.zero);
            foreach (Vector3 v in verts) b.Encapsulate(v);
            float y0 = b.min.y, height = b.size.y;
            if (height < MinHeight) { why = "trop plat (" + height.ToString("F2") + " m)"; return null; }
            Vector3 centre = new Vector3(b.center.x, 0f, b.center.z);

            // Backrest: what stands above BackFrom of the height, off the middle.
            float backY = y0 + BackFrom * height;
            Vector3 backSum = Vector3.zero;
            int backCount = 0;
            foreach (Vector3 v in verts) if (v.y > backY) { backSum += new Vector3(v.x, 0f, v.z); backCount++; }
            Vector3 away = backCount >= 3 ? centre - backSum / backCount : Vector3.zero;
            bool longX = b.size.x >= b.size.z;
            Vector3 axis = longX ? Vector3.right : Vector3.forward;

            SeatShapeKind kind = rule.kind;
            Vector3 forward = Vector3.zero;
            if (kind == SeatShapeKind.Chair)
            {
                if (away.magnitude < BackOffsetMin) kind = SeatShapeKind.Single;   // no backrest: a stool after all
                else forward = Snap(away);
            }
            else if (kind == SeatShapeKind.Linear)
            {
                // Only the offset across the bench counts (a log with a branch at one end has no backrest).
                Vector3 across = away - axis * Vector3.Dot(away, axis);
                // A real backrest stands at one edge; the round top of a log is only a little off the middle.
                float width = longX ? b.size.z : b.size.x;
                if (across.magnitude >= Mathf.Max(BackOffsetMin, 0.25f * width) && backCount >= 8) forward = Snap(across);
            }
            bool hasBack = forward != Vector3.zero;
            float cap = hasBack ? backY : float.PositiveInfinity;

            var points = new List<SeatShapeSet.Point>();
            if (kind == SeatShapeKind.Linear)
            {
                float length = longX ? b.size.x : b.size.z;
                int n = Mathf.Clamp(Mathf.FloorToInt((length - 0.3f) / SeatSpacing), 1, Mathf.Max(1, rule.maxSeats));
                float spacing = n > 1 ? Mathf.Min(0.8f, (length - 0.5f) / (n - 1)) : 0f;
                for (int i = 0; i < n; i++)
                {
                    Vector3 p = centre + axis * ((i - (n - 1) * 0.5f) * spacing) + forward * 0.03f;
                    AddPoint(points, verts, p, forward, cap, b, y0);
                }
            }
            else
            {
                // A chair's height is read in the front half of the seat, clear of the backrest and its lower rails.
                float depth = Mathf.Abs(forward.x) > 0.5f ? b.size.x : b.size.z;
                AddPoint(points, verts, centre + forward * 0.03f, forward, cap, b, y0, forward * (hasBack ? 0.18f * depth : 0f), hasBack ? 0.1f : ProbeRadius);
            }
            if (points.Count == 0) { why = "aucune place a hauteur d'assise (" + MinHeight + " a " + MaxHeight + " m au-dessus de la base, haut a " + height.ToString("F2") + " m)"; return null; }

            // The same in the main mesh's own space (scene objects are found by that mesh).
            Matrix4x4 toNode = main.transform.worldToLocalMatrix * root.localToWorldMatrix;
            var nodePoints = new SeatShapeSet.Point[points.Count];
            for (int i = 0; i < points.Count; i++)
                nodePoints[i] = new SeatShapeSet.Point { position = toNode.MultiplyPoint3x4(points[i].position), forward = Dir(toNode, points[i].forward) };

            return new SeatShapeSet.Shape
            {
                prefabName = name,
                prefab = prefab,
                kind = kind,
                mesh = main.sharedMesh,
                rootAxis = kind == SeatShapeKind.Linear ? axis : Vector3.zero,
                rootPoints = points.ToArray(),
                nodeAxis = kind == SeatShapeKind.Linear ? Dir(toNode, axis) : Vector3.zero,
                nodeUp = Dir(toNode, Vector3.up),
                nodePoints = nodePoints,
            };
        }

        /// <summary>One place: height = top of the mesh around it (under the backrest line), kept if it is a sitting height.</summary>
        static void AddPoint(List<SeatShapeSet.Point> points, List<Vector3> verts, Vector3 xz, Vector3 forward, float cap, Bounds b, float y0,
                             Vector3 probeShift = default, float radius = ProbeRadius)
        {
            float top = float.NegativeInfinity;
            Vector3 probe = xz + probeShift;
            for (float r = radius; r <= radius * 2.01f && float.IsNegativeInfinity(top); r += radius)
            {
                foreach (Vector3 v in verts)
                {
                    if (v.y > cap) continue;
                    float dx = v.x - probe.x, dz = v.z - probe.z;
                    if (dx * dx + dz * dz <= r * r && v.y > top) top = v.y;
                }
            }
            // A seat made of a few big faces has no vertex near its middle: the top of the prop, or the backrest line.
            if (float.IsNegativeInfinity(top)) top = float.IsPositiveInfinity(cap) ? b.max.y : y0 + 0.62f * (cap - y0);
            float h = top - y0;
            if (h < MinHeight || h > MaxHeight) return;
            points.Add(new SeatShapeSet.Point { position = new Vector3(xz.x, top, xz.z), forward = forward });
        }

        static Vector3 Dir(Matrix4x4 m, Vector3 d)
        {
            if (d == Vector3.zero) return Vector3.zero;
            Vector3 v = m.MultiplyVector(d);
            return v.sqrMagnitude > 1e-10f ? v.normalized : Vector3.zero;
        }

        /// <summary>To the nearest of the four flat axes: furniture is modelled square to its axes.</summary>
        static Vector3 Snap(Vector3 d)
        {
            d.y = 0f;
            if (Mathf.Abs(d.x) >= Mathf.Abs(d.z)) return d.x >= 0f ? Vector3.right : Vector3.left;
            return d.z >= 0f ? Vector3.forward : Vector3.back;
        }

        static Vector3[] Corners(Bounds b)
        {
            var c = new Vector3[8];
            for (int i = 0; i < 8; i++)
                c[i] = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
            return c;
        }

        /// <summary>The meshes drawn up close: LOD0 of a LODGroup, else every mesh; collider proxies left out.</summary>
        static IEnumerable<MeshFilter> Lod0Filters(GameObject prefab)
        {
            var lodGroup = prefab.GetComponentInChildren<LODGroup>(true);
            if (lodGroup != null)
            {
                LOD[] lods = lodGroup.GetLODs();
                if (lods.Length > 0 && lods[0].renderers != null)
                {
                    foreach (Renderer r in lods[0].renderers)
                    {
                        MeshFilter mf = r != null ? r.GetComponent<MeshFilter>() : null;
                        if (mf != null) yield return mf;
                    }
                    yield break;
                }
            }
            foreach (MeshFilter mf in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.name.Contains("Collider") || mf.GetComponent<MeshRenderer>() == null) continue;
                yield return mf;
            }
        }
    }
}
