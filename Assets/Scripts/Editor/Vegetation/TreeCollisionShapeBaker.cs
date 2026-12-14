using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.Vegetation
{
    /// <summary>
    /// Measures the buttress roots of a tree prefab on its LOD0 bark mesh and
    /// writes a <see cref="TreeCollisionShape"/>: horizontal sections of the
    /// mesh, radial profile around the trunk axis, one box per root peak, plus
    /// the real trunk radius for the prefab's root capsule (the only collider a
    /// terrain tree prototype supports).
    /// </summary>
    public static class TreeCollisionShapeBaker
    {
        const string GiantPrefab = "Assets/Prefabs/Vegetation/Jungle/JungleGiant.prefab";
        const string GiantShape = "Assets/Settings/Vegetation/JungleGiant_CollisionShape.asset";

        const int AngleStep = 2;              // degrees per radial sample
        const float TipHeight = 0.1f;         // section used for the root tips (prefab pivot = ground)
        const float WidthHeight = 0.4f;       // section used for the root thickness
        const float TrunkHeight = 4f;         // section giving the real trunk radius
        const float MinProminence = 1.2f;     // a root reaches at least this far beyond the trunk (m)
        const float MinSeparationDeg = 16f;
        static readonly float[] Heights = { 0.1f, 0.4f, 0.7f, 1f, 1.4f, 1.8f, 2.3f, 3f, 4f };

        [MenuItem("Tools/Claudius/Vegetation/Tree Collision - Bake JungleGiant (dry run)")]
        static void DryRun() => Bake(GiantPrefab, GiantShape, false);

        [MenuItem("Tools/Claudius/Vegetation/Tree Collision - Bake JungleGiant")]
        static void Apply() => Bake(GiantPrefab, GiantShape, true);

        public static TreeCollisionShape Bake(string prefabPath, string shapePath, bool write)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null) { Debug.LogError("[TreeCollision] Prefab not found: " + prefabPath); return null; }
            if (!BarkTriangles(prefab, out List<Vector3> verts, out List<int> tris)) return null;

            var sections = new Dictionary<float, List<Vector4>>();
            foreach (float h in Heights) sections[h] = Section(verts, tris, h);
            List<Vector4> tipSection = sections[TipHeight];
            if (tipSection.Count == 0) { Debug.LogError("[TreeCollision] No bark section at the ground."); return null; }

            Vector2 axis = Centroid(tipSection);
            var profiles = new Dictionary<float, float[]>();
            foreach (float h in Heights) profiles[h] = Polar(sections[h], axis);

            float trunkRadius = Mathf.Clamp(EquivalentRadius(sections[TrunkHeight]), 0.4f, 2f);
            float[] ground = profiles[TipHeight];
            List<int> peaks = Peaks(ground, trunkRadius);

            var shape = ScriptableObject.CreateInstance<TreeCollisionShape>();
            shape.prefab = prefab;
            shape.trunkRadius = trunkRadius;
            var log = new StringBuilder();
            log.AppendFormat("[TreeCollision] {0}: axis ({1:F2}, {2:F2}), trunk r {3:F2}, {4} roots\n",
                prefab.name, axis.x, axis.y, trunkRadius, peaks.Count);

            foreach (int p in peaks)
            {
                float tip = Reach(ground, p);
                float innerHeight = 0f;
                foreach (float h in Heights)
                    if (Reach(profiles[h], p) >= trunkRadius + 0.5f) innerHeight = h;
                float thickness = Thickness(profiles[WidthHeight], p, (trunkRadius + tip) * 0.5f, peaks);

                var b = new TreeCollisionShape.Buttress
                {
                    angleDeg = p * AngleStep,
                    innerRadius = trunkRadius * 0.9f,
                    innerHeight = Mathf.Max(innerHeight, 0.6f),
                    tipRadius = Mathf.Max(tip - 0.1f, trunkRadius + 0.3f),
                    tipHeight = 0.15f,
                    thickness = thickness,
                };
                shape.buttresses.Add(b);
                log.AppendFormat("  {0,3} deg  tip {1:F2} m  top {2:F2} m  thick {3:F2} m\n",
                    b.angleDeg, b.tipRadius, b.innerHeight, b.thickness);
            }
            Debug.Log(log.ToString());
            if (!write) return shape;

            // The terrain sees the trunk capsule only: real trunk radius.
            var capsule = prefab.GetComponent<CapsuleCollider>();
            if (capsule != null)
            {
                capsule.radius = trunkRadius;
                EditorUtility.SetDirty(capsule);
                PrefabUtility.SavePrefabAsset(prefab);
            }
            else Debug.LogWarning("[TreeCollision] No CapsuleCollider on the prefab root.");

            var existing = AssetDatabase.LoadAssetAtPath<TreeCollisionShape>(shapePath);
            if (existing != null)
            {
                EditorUtility.CopySerialized(shape, existing);
                EditorUtility.SetDirty(existing);
                Object.DestroyImmediate(shape);
                shape = existing;
            }
            else AssetDatabase.CreateAsset(shape, shapePath);
            AssetDatabase.SaveAssets();
            return shape;
        }

        /// <summary>LOD0 bark triangles in prefab-root space.</summary>
        static bool BarkTriangles(GameObject prefab, out List<Vector3> verts, out List<int> tris)
        {
            verts = new List<Vector3>();
            tris = new List<int>();
            Renderer lod0 = null;
            LODGroup group = prefab.GetComponentInChildren<LODGroup>();
            if (group != null && group.GetLODs().Length > 0 && group.GetLODs()[0].renderers.Length > 0)
                lod0 = group.GetLODs()[0].renderers[0];
            if (lod0 == null) lod0 = prefab.GetComponentInChildren<MeshRenderer>();
            MeshFilter mf = lod0 != null ? lod0.GetComponent<MeshFilter>() : null;
            if (mf == null || mf.sharedMesh == null) { Debug.LogError("[TreeCollision] No LOD0 mesh."); return false; }

            Mesh mesh = mf.sharedMesh;
            int sub = 0;
            Material[] mats = lod0.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
                if (mats[i] != null && mats[i].name.IndexOf("Bark", System.StringComparison.OrdinalIgnoreCase) >= 0) { sub = i; break; }

            Matrix4x4 toRoot = prefab.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
            mesh.GetVertices(verts);
            for (int i = 0; i < verts.Count; i++) verts[i] = toRoot.MultiplyPoint3x4(verts[i]);
            mesh.GetTriangles(tris, sub);
            return true;
        }

        /// <summary>Segments (x1, z1, x2, z2) where the plane y = h cuts the triangles.</summary>
        static List<Vector4> Section(List<Vector3> v, List<int> t, float h)
        {
            var segs = new List<Vector4>();
            var pts = new List<Vector2>(3);
            for (int i = 0; i < t.Count; i += 3)
            {
                pts.Clear();
                for (int e = 0; e < 3; e++)
                {
                    Vector3 a = v[t[i + e]], b = v[t[i + (e + 1) % 3]];
                    if ((a.y - h) * (b.y - h) >= 0f || Mathf.Approximately(a.y, b.y)) continue;
                    float k = (h - a.y) / (b.y - a.y);
                    pts.Add(new Vector2(a.x + (b.x - a.x) * k, a.z + (b.z - a.z) * k));
                }
                if (pts.Count == 2) segs.Add(new Vector4(pts[0].x, pts[0].y, pts[1].x, pts[1].y));
            }
            return segs;
        }

        static Vector2 Centroid(List<Vector4> segs)
        {
            Vector2 sum = Vector2.zero;
            foreach (Vector4 s in segs) sum += new Vector2(s.x + s.z, s.y + s.w);
            return sum / (2f * segs.Count);
        }

        static float EquivalentRadius(List<Vector4> segs)
        {
            float area = 0f;
            foreach (Vector4 s in segs) area += (s.x * s.w - s.z * s.y) * 0.5f;
            return Mathf.Sqrt(Mathf.Abs(area) / Mathf.PI);
        }

        /// <summary>Outer distance of the section from the axis, every AngleStep degrees.</summary>
        static float[] Polar(List<Vector4> segs, Vector2 axis)
        {
            var r = new float[360 / AngleStep];
            for (int i = 0; i < r.Length; i++)
            {
                float a = i * AngleStep * Mathf.Deg2Rad;
                float dx = Mathf.Cos(a), dy = Mathf.Sin(a), best = 0f;
                foreach (Vector4 s in segs)
                {
                    float x1 = s.x - axis.x, y1 = s.y - axis.y, ex = s.z - s.x, ey = s.w - s.y;
                    float den = dx * ey - dy * ex;
                    if (Mathf.Abs(den) < 1e-9f) continue;
                    float d = (x1 * ey - y1 * ex) / den, u = (x1 * dy - y1 * dx) / den;
                    if (d > 0f && u >= 0f && u <= 1f && d > best) best = d;
                }
                r[i] = best;
            }
            return r;
        }

        static float Reach(float[] r, int i)
        {
            int n = r.Length;
            return Mathf.Max(r[(i - 1 + n) % n], Mathf.Max(r[i], r[(i + 1) % n]));
        }

        /// <summary>Local maxima of the smoothed ground profile that stand out of the trunk.</summary>
        static List<int> Peaks(float[] r, float trunkRadius)
        {
            int n = r.Length;
            var sm = new float[n];
            for (int i = 0; i < n; i++) sm[i] = (r[(i - 1 + n) % n] + 2f * r[i] + r[(i + 1) % n]) * 0.25f;
            var peaks = new List<int>();
            for (int i = 0; i < n; i++)
                if (sm[i] >= sm[(i - 1 + n) % n] && sm[i] > sm[(i + 1) % n] && sm[i] > trunkRadius + MinProminence)
                    peaks.Add(i);

            // Keep the tallest of peaks closer than MinSeparationDeg.
            int sep = Mathf.RoundToInt(MinSeparationDeg / AngleStep);
            peaks.Sort((a, b) => sm[b].CompareTo(sm[a]));
            var kept = new List<int>();
            foreach (int p in peaks)
            {
                bool near = false;
                foreach (int k in kept)
                {
                    int d = Mathf.Abs(p - k);
                    if (Mathf.Min(d, n - d) < sep) { near = true; break; }
                }
                if (!near) kept.Add(p);
            }
            kept.Sort();
            return kept;
        }

        /// <summary>
        /// Chord of the root at radius <paramref name="atRadius"/>: angular span
        /// where the profile stays beyond it, at most halfway to the next root.
        /// </summary>
        static float Thickness(float[] r, int peak, float atRadius, List<int> peaks)
        {
            int n = r.Length;
            int limit = n / 2;
            foreach (int q in peaks)
            {
                if (q == peak) continue;
                int d = Mathf.Abs(q - peak);
                limit = Mathf.Min(limit, Mathf.Min(d, n - d) / 2);
            }
            int span = 1;
            for (int s = -1; s <= 1; s += 2)
                for (int k = 1; k <= limit && r[((peak + s * k) % n + n) % n] >= atRadius; k++) span++;
            // The flange thins toward its top edge: a box as thick as the chord at its base would fill the hollows.
            float chord = atRadius * span * AngleStep * Mathf.Deg2Rad;
            return Mathf.Clamp(chord * 0.6f, 0.35f, 0.9f);
        }
    }
}
