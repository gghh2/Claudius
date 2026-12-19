using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// Places the <see cref="Ladder"/> markers on the prefabs whose model carries a ladder
    /// (BUG-20261215-231848), and the watchtower's deck collider. Prefab assets only: the scene
    /// instances get them through the prefab, no scene edit. Re-runnable: the "Ladder" child is
    /// found again and overwritten (also after a prefab rebuild by the factories).
    /// The ladders are given in Blender coordinates, from the builders (ArtSource/Props/Rustic/scripts:
    /// rustic_props.py build_watchtower, settler_huts.py build_stilts). The axis mapping to the prefab
    /// is not trusted blindly: of the four (±x, z, ±y) mappings, the one whose rail ends land on the
    /// model's vertices is used, and the height is checked against an empty of the model (WorkPoint /
    /// DoorPoint). A model that does not match is reported, not marked.
    /// Not marked: the raised granary (its ladder leads to a closed door), the sewer ladders (unused).
    /// </summary>
    public static class LadderMarkersMenu
    {
        struct Spec
        {
            public string prefab, checkEmpty;
            public Vector3 checkAt;                 // Blender coordinates of the empty
            public Vector3 bottom, top, exit, outward; // Blender coordinates (outward: horizontal)
            public float width;
            public bool deckCollider;
            public Vector3 deckCenter, deckSize;    // prefab space (symmetric: mapping-free)
        }

        static Spec[] Specs()
        {
            return new[]
            {
                new Spec
                {
                    prefab = "Assets/Prefabs/Props/Rustic/Poste_Watchtower.prefab",
                    checkEmpty = "WorkPoint", checkAt = new Vector3(0f, 0f, 6.0f),
                    bottom = new Vector3(0.6f, -2.6f, -0.05f), top = new Vector3(0.6f, -1.55f, 6.9f),
                    exit = new Vector3(0.6f, -0.85f, 6.02f), outward = new Vector3(0f, -1f, 0f), width = 0.5f,
                    // planks: top at 6.01, about 3.4 x 3.3 m; the LOD1 MeshCollider holds the rails and the bracing
                    deckCollider = true, deckCenter = new Vector3(0f, 5.985f, 0f), deckSize = new Vector3(3.2f, 0.05f, 3.2f),
                },
                new Spec
                {
                    prefab = "Assets/Prefabs/Buildings/Settler/SettlerHut_Stilts.prefab",
                    // Measured on the exported model (SettlerHut_Stilts.fbx of Dec 14, 08:51): the porch is deeper than
                    // in settler_huts.py as it stands (DoorPoint 4.29 m out, not 3.9). Rails at x ±0.35 from
                    // (-3.685, -0.05) to (-2.882, 1.15); deck top 1.1, porch from 1.65 (door wall) to 3.08 (front edge).
                    checkEmpty = "DoorPoint", checkAt = new Vector3(0f, -4.29f, 0f),
                    bottom = new Vector3(0f, -3.685f, -0.05f), top = new Vector3(0f, -2.882f, 1.15f),
                    exit = new Vector3(0f, -2.3f, 1.12f), outward = new Vector3(0f, -1f, 0f), width = 0.7f,
                },
            };
        }

        const float CheckTolerance = 0.1f;   // the empty (m)
        const float RailTolerance = 0.12f;   // mean distance of the rail ends to the nearest vertex (m)

        [MenuItem("Tools/Claudius/World/Hameaux/Échelles - poser les marqueurs", priority = 104)]
        public static void PlaceMarkers()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogWarning("[Ladders] Not in Play mode."); return; }
            int done = 0, failed = 0;
            foreach (Spec spec in Specs())
            {
                if (Place(spec)) done++;
                else failed++;
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[Ladders] {done} prefab(s) marked, {failed} skipped (see warnings).");
        }

        static Vector3 Map(Vector3 b, float sx, float sz) => new Vector3(sx * b.x, b.z, sz * b.y);

        static bool Place(Spec spec)
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(spec.prefab) == null)
            {
                Debug.LogWarning("[Ladders] Missing prefab " + spec.prefab);
                return false;
            }
            GameObject root = PrefabUtility.LoadPrefabContents(spec.prefab);
            try
            {
                Transform rt = root.transform;
                Transform empty = FindDeep(rt, spec.checkEmpty);
                if (empty == null)
                {
                    Debug.LogWarning($"[Ladders] {spec.prefab}: no {spec.checkEmpty} empty to check the model against, skipped.");
                    return false;
                }
                Vector3 at = rt.InverseTransformPoint(empty.position);

                // Rail ends, as the Blender ladder() builds them (side = axis x up).
                Vector3 axis = spec.top - spec.bottom;
                Vector3 side = Vector3.Cross(axis, Vector3.forward); // Blender up is +z
                side = side.sqrMagnitude > 1e-6f ? side.normalized : Vector3.right;
                Vector3 half = side * spec.width * 0.5f;
                Vector3[] rails = { spec.bottom - half, spec.bottom + half, spec.top - half, spec.top + half };

                var vertices = new System.Collections.Generic.List<Vector3>();
                foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mf.sharedMesh == null) continue;
                    Matrix4x4 m = rt.worldToLocalMatrix * mf.transform.localToWorldMatrix;
                    foreach (Vector3 v in mf.sharedMesh.vertices) vertices.Add(m.MultiplyPoint3x4(v));
                }
                if (vertices.Count == 0)
                {
                    Debug.LogWarning($"[Ladders] {spec.prefab}: no mesh to check the ladder against, skipped.");
                    return false;
                }

                float bestScore = float.MaxValue, bestSx = -1f, bestSz = -1f;
                bool emptyMatched = false;
                foreach (float sx in new[] { -1f, 1f })
                    foreach (float sz in new[] { -1f, 1f })
                    {
                        if (Vector3.Distance(at, Map(spec.checkAt, sx, sz)) > CheckTolerance) continue;
                        emptyMatched = true;
                        float sum = 0f;
                        foreach (Vector3 r in rails) sum += Nearest(vertices, Map(r, sx, sz));
                        float score = sum / rails.Length;
                        if (score < bestScore) { bestScore = score; bestSx = sx; bestSz = sz; }
                    }
                if (!emptyMatched)
                {
                    Debug.LogWarning($"[Ladders] {spec.prefab}: {spec.checkEmpty} at {at}, expected {spec.checkAt} (Blender) under " +
                                     "every axis mapping: model re-exported? Not placed, update LadderMarkersMenu.");
                    return false;
                }
                if (bestScore > RailTolerance)
                {
                    Debug.LogWarning($"[Ladders] {spec.prefab}: the ladder of the builder is not found on the model " +
                                     $"({spec.checkEmpty} at {at}, rail ends {bestScore:F2} m off): not placed, update LadderMarkersMenu.");
                    return false;
                }

                Transform holder = rt.Find("Ladder");
                if (holder == null)
                {
                    holder = new GameObject("Ladder").transform;
                    holder.SetParent(rt, false);
                }
                holder.localPosition = Vector3.zero;
                holder.localRotation = Quaternion.identity;
                holder.localScale = Vector3.one;
                Ladder ladder = holder.GetComponent<Ladder>();
                if (ladder == null) ladder = holder.gameObject.AddComponent<Ladder>();
                ladder.bottom = Map(spec.bottom, bestSx, bestSz);
                ladder.top = Map(spec.top, bestSx, bestSz);
                ladder.exitPoint = Map(spec.exit, bestSx, bestSz);
                ladder.outward = Map(spec.outward, bestSx, bestSz);
                ladder.width = spec.width;

                if (spec.deckCollider)
                {
                    Transform deck = rt.Find("DeckCollider");
                    if (deck == null)
                    {
                        deck = new GameObject("DeckCollider").transform;
                        deck.SetParent(rt, false);
                    }
                    BoxCollider box = deck.GetComponent<BoxCollider>();
                    if (box == null) box = deck.gameObject.AddComponent<BoxCollider>();
                    box.center = spec.deckCenter;
                    box.size = spec.deckSize;
                }

                PrefabUtility.SaveAsPrefabAsset(root, spec.prefab);
                Debug.Log($"[Ladders] Marked {spec.prefab} (mapping x{bestSx:+0;-0} y{bestSz:+0;-0}, rails {bestScore:F3} m)");
                return true;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        static float Nearest(System.Collections.Generic.List<Vector3> points, Vector3 p)
        {
            float best = float.MaxValue;
            for (int i = 0; i < points.Count; i++)
            {
                float d = (points[i] - p).sqrMagnitude;
                if (d < best) best = d;
            }
            return Mathf.Sqrt(best);
        }

        static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            for (int i = 0; i < t.childCount; i++)
            {
                Transform r = FindDeep(t.GetChild(i), name);
                if (r != null) return r;
            }
            return null;
        }
    }
}
