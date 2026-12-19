using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// Opens the watchtower's front rail where the ladder arrives (BACKLOG: the climber went through the
    /// rail for 0.35 s when stepping off). The two rails of that face (Blender: logs at PZ + 0.5 and PZ + 1.0,
    /// 6.5 / 7.0 m, along the face at 1.65 m from the axis) are single logs from corner to corner, with
    /// vertices at their ends only: each is replaced by two pieces, corner to the ladder's left rail and
    /// ladder's right rail to the other corner (the moved end ring keeps its UVs: a short stretch on a 5 cm log).
    /// Done on copies of the meshes (render LODs and the body MeshCollider), saved next to the model
    /// (Open/&lt;mesh&gt;_Open.asset) and assigned in the prefab. Re-runnable: meshes already opened are left
    /// as they are; a rebuild of the prefab by RusticPropFactory needs this menu again (after Hameaux/Échelles - poser les marqueurs).
    /// </summary>
    public static class WatchtowerRailOpening
    {
        const string PrefabPath = "Assets/Prefabs/Props/Rustic/Poste_Watchtower.prefab";
        const string OpenFolder = "Assets/Models/Props/Rustic/Poste_Watchtower/Open";
        const string OpenSuffix = "_Open";
        static readonly float[] RailHeights = { 6.5f, 7.0f };   // PZ + 0.5, PZ + 1.0 (rustic_props.py build_watchtower)
        const float RailOffset = 1.65f;     // E = T + 0.5: the rail face, from the tower axis
        const float RailRadius = 0.09f;     // log radius 0.055 + jitter: a vertex closer than this to the axis is the rail's
        const float EndFrom = 1.4f;         // the rail's vertices sit at its ends (|x| ~ 1.65)
        const float Margin = 0.05f;         // beyond the ladder's own rails

        [MenuItem("Tools/Claudius/World/Prefabs et réexports/Tour de guet - ouvrir le garde-corps à l'échelle (après reconstruction)", priority = 332)]
        public static void Open()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogWarning("[Ladders] Not in Play mode."); return; }
            if (!AssetDatabase.IsValidFolder(OpenFolder))
                AssetDatabase.CreateFolder("Assets/Models/Props/Rustic/Poste_Watchtower", "Open");

            GameObject root = PrefabUtility.LoadPrefabContents(PrefabPath);
            try
            {
                Ladder ladder = root.GetComponentInChildren<Ladder>(true);
                if (ladder == null)
                {
                    Debug.LogWarning("[Ladders] No Ladder marker on the watchtower: run Hameaux/Échelles - poser les marqueurs first.");
                    return;
                }
                Transform rt = root.transform;
                Vector3 top = rt.InverseTransformPoint(ladder.TopWorld);
                float railZ = Mathf.Sign(top.z) * RailOffset;
                float half = ladder.width * 0.5f + Margin;
                float cutMin = top.x - half, cutMax = top.x + half;

                int changed = 0;
                foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>(true))
                {
                    Mesh opened = OpenMesh(mf.sharedMesh, rt, mf.transform, railZ, cutMin, cutMax);
                    if (opened != null) { mf.sharedMesh = opened; changed++; }
                }
                foreach (MeshCollider mc in root.GetComponentsInChildren<MeshCollider>(true))
                {
                    Mesh opened = OpenMesh(mc.sharedMesh, rt, mc.transform, railZ, cutMin, cutMax);
                    if (opened != null) { mc.sharedMesh = opened; changed++; }
                }
                if (changed == 0) { Debug.Log("[Ladders] Watchtower rail already open (or no rail found)."); return; }
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
                AssetDatabase.SaveAssets();
                Debug.Log($"[Ladders] Watchtower rail opened between x {cutMin:F2} and {cutMax:F2} ({changed} mesh(es)).");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        /// <summary>A copy of <paramref name="source"/> with the face rails cut, or null (none, or already opened).</summary>
        static Mesh OpenMesh(Mesh source, Transform root, Transform owner, float railZ, float cutMin, float cutMax)
        {
            if (source == null || source.name.EndsWith(OpenSuffix)) return null;
            Matrix4x4 toRoot = root.worldToLocalMatrix * owner.localToWorldMatrix;
            Matrix4x4 fromRoot = toRoot.inverse;

            Vector3[] v = source.vertices;
            var inRoot = new Vector3[v.Length];
            for (int i = 0; i < v.Length; i++) inRoot[i] = toRoot.MultiplyPoint3x4(v[i]);

            // Per vertex: which rail it belongs to (-1: none).
            var rail = new int[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                rail[i] = -1;
                Vector3 p = inRoot[i];
                if (Mathf.Abs(p.x) < EndFrom) continue;
                for (int r = 0; r < RailHeights.Length; r++)
                    if (new Vector2(p.y - RailHeights[r], p.z - railZ).magnitude < RailRadius) { rail[i] = r; break; }
            }

            var positions = new List<Vector3>(v);
            var normals = new List<Vector3>(); source.GetNormals(normals);
            var tangents = new List<Vector4>(); source.GetTangents(tangents);
            var colors = new List<Color>(); source.GetColors(colors);
            var uvs = new List<Vector2>[4];
            for (int c = 0; c < 4; c++) { uvs[c] = new List<Vector2>(); source.GetUVs(c, uvs[c]); }

            // Which channels the source has, decided once: testing Count == v.Length while appending is
            // true for the first added vertex only, and every channel then came out short and dropped.
            bool hasNormals = normals.Count == v.Length, hasTangents = tangents.Count == v.Length,
                 hasColors = colors.Count == v.Length;
            var hasUV = new bool[4];
            for (int ch = 0; ch < 4; ch++) hasUV[ch] = uvs[ch].Count == v.Length;

            int found = 0;
            var subTris = new List<int>[source.subMeshCount];
            for (int s = 0; s < source.subMeshCount; s++)
            {
                int[] t = source.GetTriangles(s);
                var keep = new List<int>(t.Length);
                for (int i = 0; i < t.Length; i += 3)
                {
                    int a = t[i], b = t[i + 1], c = t[i + 2];
                    // A side triangle of a face rail: its three vertices on the same rail, spanning the face
                    // (end caps, and the side rails' ends meeting at the corners, stay as they are).
                    bool isRail = rail[a] >= 0 && rail[a] == rail[b] && rail[b] == rail[c]
                                  && Mathf.Min(inRoot[a].x, Mathf.Min(inRoot[b].x, inRoot[c].x)) < -EndFrom
                                  && Mathf.Max(inRoot[a].x, Mathf.Max(inRoot[b].x, inRoot[c].x)) > EndFrom;
                    if (!isRail) { keep.Add(a); keep.Add(b); keep.Add(c); continue; }
                    found++;
                    // Two pieces: the -x part ends at cutMin, the +x part starts at cutMax.
                    for (int piece = 0; piece < 2; piece++)
                    {
                        foreach (int k in new[] { a, b, c })
                        {
                            Vector3 p = inRoot[k];
                            if (piece == 0 && p.x > 0f) p.x = cutMin;
                            if (piece == 1 && p.x < 0f) p.x = cutMax;
                            keep.Add(positions.Count);
                            positions.Add(fromRoot.MultiplyPoint3x4(p));
                            if (hasNormals) normals.Add(normals[k]);
                            if (hasTangents) tangents.Add(tangents[k]);
                            if (hasColors) colors.Add(colors[k]);
                            for (int ch = 0; ch < 4; ch++) if (hasUV[ch]) uvs[ch].Add(uvs[ch][k]);
                        }
                    }
                }
                subTris[s] = keep;
            }
            if (found == 0) return null;

            var m = new Mesh { name = source.name + OpenSuffix };
            m.indexFormat = positions.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            m.SetVertices(positions);
            if (normals.Count == positions.Count) m.SetNormals(normals);
            if (tangents.Count == positions.Count) m.SetTangents(tangents);
            if (colors.Count == positions.Count) m.SetColors(colors);
            for (int ch = 0; ch < 4; ch++) if (uvs[ch].Count == positions.Count) m.SetUVs(ch, uvs[ch]);
            m.subMeshCount = subTris.Length;
            for (int s = 0; s < subTris.Length; s++) m.SetTriangles(subTris[s], s);
            m.RecalculateBounds();

            string path = OpenFolder + "/" + Sanitize(m.name) + ".asset";
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing != null)
            {
                // Update through the Mesh API (CopySerialized leaves the GPU copy stale).
                existing.Clear();
                existing.indexFormat = m.indexFormat;
                existing.SetVertices(positions);
                if (normals.Count == positions.Count) existing.SetNormals(normals);
                if (tangents.Count == positions.Count) existing.SetTangents(tangents);
                if (colors.Count == positions.Count) existing.SetColors(colors);
                for (int ch = 0; ch < 4; ch++) if (uvs[ch].Count == positions.Count) existing.SetUVs(ch, uvs[ch]);
                existing.subMeshCount = subTris.Length;
                for (int s = 0; s < subTris.Length; s++) existing.SetTriangles(subTris[s], s);
                existing.RecalculateBounds();
                EditorUtility.SetDirty(existing);
                Object.DestroyImmediate(m);
                return existing;
            }
            AssetDatabase.CreateAsset(m, path);
            Debug.Log($"[Ladders] {source.name}: {found} rail triangle(s) split -> {path}");
            return m;
        }

        static string Sanitize(string name)
        {
            foreach (char c in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return name.Replace('.', '_');
        }
    }
}
