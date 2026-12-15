using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.Paths
{
    /// <summary>
    /// Collider boxes for path props whose prefab has no collider (BUG-20261214-195924: the footbridge deck, made of
    /// RainFall half-logs, was walk-through). The box is fitted to what PathPropRenderer draws (LOD0, "_Collider" proxy
    /// meshes left out), in the prefab root's space, and stored in PathPropSet.colliderBoxes at dress time: the fix lives
    /// in versioned data, not in the third-party packs (gitignored). Half-log decks lie flat face up, so the box top is
    /// the walking surface.
    /// </summary>
    public static class PathColliderBox
    {
        [MenuItem("Tools/Claudius/Paths/Vignettes/List Solid Pieces Without Collider (dry run)", priority = 64)]
        static void DryMenu()
        {
            PathVignetteSet set = PathVignetteSet.LoadOrCreate(PathDressingSettings.LoadOrCreate().vignetteSetPath);
            var lines = new SortedSet<string>();
            foreach (PathVignetteSet.Vignette v in set.vignettes)
            {
                if (v == null) continue;
                foreach (PathVignetteSet.Piece p in v.pieces)
                {
                    if (p == null || !p.solid) continue;
                    foreach (GameObject g in p.prefabs)
                    {
                        if (g == null || g.GetComponentInChildren<Collider>(true) != null) continue;
                        Bounds b;
                        lines.Add(g.name + (Fit(g, out b) ? " box " + b.size.ToString("F2") : " (no mesh: stays walk-through)") + " <- " + v.name);
                    }
                }
            }
            Debug.Log("[Paths] Solid vignette pieces without collider (they get a fitted box at Dress Paths): " + lines.Count +
                      "\n" + string.Join("\n", lines));
        }

        /// <summary>Bounds of the drawn meshes in the prefab root's local space. False if it has none.</summary>
        public static bool Fit(GameObject prefab, out Bounds bounds)
        {
            bounds = new Bounds();
            bool any = false;
            var filters = new List<MeshFilter>();
            LODGroup lod = prefab.GetComponentInChildren<LODGroup>(true);
            if (lod != null && lod.lodCount > 0)
            {
                foreach (Renderer r in lod.GetLODs()[0].renderers)
                    if (r != null && r.GetComponent<MeshFilter>() != null) filters.Add(r.GetComponent<MeshFilter>());
            }
            else
            {
                foreach (MeshFilter mf in prefab.GetComponentsInChildren<MeshFilter>(true))
                    if (!mf.name.EndsWith("_Collider")) filters.Add(mf);
            }
            Matrix4x4 toRoot = prefab.transform.worldToLocalMatrix;
            foreach (MeshFilter mf in filters)
            {
                if (mf.sharedMesh == null) continue;
                Bounds mb = mf.sharedMesh.bounds;
                Matrix4x4 m = toRoot * mf.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 c = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    c = m.MultiplyPoint3x4(c);
                    if (!any) { bounds = new Bounds(c, Vector3.zero); any = true; }
                    else bounds.Encapsulate(c);
                }
            }
            if (any) bounds.size = Vector3.Max(bounds.size, new Vector3(0.05f, 0.05f, 0.05f));
            return any;
        }
    }
}
