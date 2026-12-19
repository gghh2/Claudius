using System.Collections.Generic;
using UnityEngine;

namespace Claudius.EditorTools.Paths
{
    /// <summary>
    /// Seats a paving slab (PathPaving_*) on the terrain: shared by Dress Paths (<see cref="PathDressingPlacer"/>) and
    /// Tools/Claudius/Paths/Dalles - recaler sur le sol (<see cref="PavingRealignMenu"/>).
    ///   - The ground is sampled on a grid over the slab's real footprint (prefab mesh bounds x scale, turned by its yaw).
    ///   - The slab tilts on the least-squares plane of those heights, capped at maxTilt.
    ///   - It is raised until its top (bounds max y) clears every sample by `proud`: never under the ground.
    ///   - Where it would then stand more than maxRelief proud somewhere (steep or bumpy ground), a smaller slab
    ///     (footprint x smallScale) is tried, else no slab.
    /// The old rule (lowest ground under a 0.7 m radius, minus a sink, tilted on the centre normal) left the uphill side
    /// and every bump under the terrain: the footprint is ~1.4 m half-wide.
    /// </summary>
    public static class PavingGroundFit
    {
        public enum Status { Ok, Smaller, NoGround, TooRough }

        public struct Params
        {
            public float proud, maxTilt, maxRelief, smallScale;

            public static Params From(PathDressingSettings s) => new Params
            {
                proud = s.pavingProud, maxTilt = s.pavingMaxTilt, maxRelief = s.pavingMaxRelief, smallScale = s.pavingSmallScale
            };
        }

        public struct Result
        {
            public Vector3 position;
            public Quaternion rotation;
            public Vector3 scale;
            public float tilt;      // deg
            public float relief;    // m the top stands proud beyond `proud`, at its lowest-ground sample
        }

        const int Grid = 5;             // samples per side
        const float Inset = 0.92f;      // of the bounds extents: the stones' ragged outline

        /// <param name="local">Prefab bounds in its root space (mesh bounds through the hierarchy, unscaled).</param>
        /// <param name="scale">Wanted scale (kept when the slab fits).</param>
        /// <param name="at">Pivot x, z (y ignored).</param>
        /// <param name="yaw">Heading only (the tilt is computed here).</param>
        public static Status Fit(Bounds local, Vector3 scale, Vector3 at, Quaternion yaw, Params prm, out Result result)
        {
            Status s = FitOnce(local, scale, at, yaw, prm, out result);
            if (s != Status.TooRough) return s;
            float small = prm.smallScale;
            // Smaller slab: only from a larger one, never below smallScale (re-running gives the same slab).
            if (small <= 0f || small >= 1f || Mathf.Min(Mathf.Abs(scale.x), Mathf.Abs(scale.z)) <= small + 0.01f) return s;
            Vector3 smaller = new Vector3(Mathf.Sign(scale.x) * Mathf.Min(Mathf.Abs(scale.x), small), scale.y,
                                          Mathf.Sign(scale.z) * Mathf.Min(Mathf.Abs(scale.z), small));
            Status s2 = FitOnce(local, smaller, at, yaw, prm, out Result r2);
            if (s2 != Status.Ok) return s2 == Status.NoGround ? Status.NoGround : Status.TooRough;
            result = r2;
            return Status.Smaller;
        }

        static Status FitOnce(Bounds local, Vector3 scale, Vector3 at, Quaternion yaw, Params prm, out Result result)
        {
            result = default;
            Vector3 sc = new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
            float hx = local.extents.x * sc.x * Inset, hz = local.extents.z * sc.z * Inset;
            float cx = local.center.x * scale.x, cz = local.center.z * scale.z;
            float topY = local.max.y * scale.y;
            if (hx <= 0f || hz <= 0f) return Status.NoGround;

            // 1. Ground on the footprint grid (horizontal frame of the yaw).
            var us = new float[Grid * Grid];
            var vs = new float[Grid * Grid];
            var hs = new float[Grid * Grid];
            float sumH = 0f, sumUH = 0f, sumVH = 0f, sumUU = 0f, sumVV = 0f;
            for (int j = 0; j < Grid; j++)
                for (int i = 0; i < Grid; i++)
                {
                    int k = j * Grid + i;
                    float u = cx + hx * (2f * i / (Grid - 1) - 1f), v = cz + hz * (2f * j / (Grid - 1) - 1f);
                    Vector3 w = at + yaw * new Vector3(u, 0f, v);
                    float h = TerrainQuery.Height(w.x, w.z);
                    if (float.IsNaN(h)) return Status.NoGround;
                    us[k] = u; vs[k] = v; hs[k] = h;
                    sumH += h;
                }
            float meanU = 0f, meanV = 0f;
            for (int k = 0; k < us.Length; k++) { meanU += us[k]; meanV += vs[k]; }
            meanU /= us.Length; meanV /= vs.Length;
            float meanH = sumH / hs.Length;
            for (int k = 0; k < us.Length; k++)
            {
                float du = us[k] - meanU, dv = vs[k] - meanV, dh = hs[k] - meanH;
                sumUH += du * dh; sumVH += dv * dh; sumUU += du * du; sumVV += dv * dv;
            }

            // 2. Mean plane (the grid is symmetric: u and v are independent), slope capped at maxTilt.
            float gu = sumUU > 0f ? sumUH / sumUU : 0f, gv = sumVV > 0f ? sumVH / sumVV : 0f;
            Vector3 grad = yaw * new Vector3(gu, 0f, gv);     // world horizontal gradient of the ground (m / m)
            float slope = grad.magnitude, maxSlope = Mathf.Tan(prm.maxTilt * Mathf.Deg2Rad);
            if (slope > maxSlope) grad *= maxSlope / slope;
            Vector3 n = new Vector3(-grad.x, 1f, -grad.z).normalized;
            Quaternion rot = Quaternion.FromToRotation(Vector3.up, n) * yaw;

            // 3. Height: the top clears every sample by `proud` (the top point above a sample, after the tilt).
            float y = float.NegativeInfinity;
            var tops = new Vector3[hs.Length];
            var ground = new float[hs.Length];
            for (int k = 0; k < hs.Length; k++)
            {
                Vector3 off = rot * new Vector3(us[k], topY, vs[k]);
                float g = TerrainQuery.Height(at.x + off.x, at.z + off.z);
                if (float.IsNaN(g)) g = hs[k];
                tops[k] = off;
                ground[k] = g;
                y = Mathf.Max(y, g + prm.proud - off.y);
            }
            float relief = 0f;
            for (int k = 0; k < hs.Length; k++) relief = Mathf.Max(relief, y + tops[k].y - ground[k] - prm.proud);

            result = new Result
            {
                position = new Vector3(at.x, y, at.z), rotation = rot, scale = scale,
                tilt = Vector3.Angle(Vector3.up, n), relief = relief
            };
            return relief > prm.maxRelief ? Status.TooRough : Status.Ok;
        }

        /// <summary>Heading of a slab rotation (the tilt taken off exactly: rot = FromTo(up, rot*up) * yaw).</summary>
        public static Quaternion YawOf(Quaternion rot)
        {
            Quaternion tilt = Quaternion.FromToRotation(Vector3.up, rot * Vector3.up);
            Quaternion yaw = Quaternion.Inverse(tilt) * rot;
            Vector3 f = yaw * Vector3.forward;
            f.y = 0f;
            if (f.sqrMagnitude < 1e-6f) { f = yaw * Vector3.right; f.y = 0f; f = new Vector3(-f.z, 0f, f.x); }
            if (f.sqrMagnitude < 1e-6f) return Quaternion.identity;
            return Quaternion.LookRotation(f.normalized, Vector3.up);
        }

        static readonly Dictionary<GameObject, Bounds> boundsCache = new Dictionary<GameObject, Bounds>();

        /// <summary>Mesh bounds of a prefab asset in its root space (all LODs), cached. Works on non-readable meshes.</summary>
        public static Bounds PrefabBounds(GameObject prefab)
        {
            if (boundsCache.TryGetValue(prefab, out Bounds b)) return b;
            bool any = false;
            b = new Bounds();
            Matrix4x4 toRoot = prefab.transform.worldToLocalMatrix;
            foreach (MeshFilter mf in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                Bounds mb = mf.sharedMesh.bounds;
                Matrix4x4 m = toRoot * mf.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 q = m.MultiplyPoint3x4(corner);
                    if (!any) { b = new Bounds(q, Vector3.zero); any = true; } else b.Encapsulate(q);
                }
            }
            boundsCache[prefab] = b;
            return b;
        }

        /// <summary>True for the paving slab prefabs (the settings' one and any PathPaving_* variant).</summary>
        public static bool IsPaving(GameObject prefab, GameObject settingsPaving)
        {
            return prefab != null && (prefab == settingsPaving || prefab.name.StartsWith("PathPaving"));
        }
    }
}
