using System.Collections.Generic;
using Claudius.EditorTools.WorldPopulation;
using UnityEngine;

namespace Claudius.EditorTools.Water
{
    /// <summary>
    /// Builds the falling-water mesh of a waterfall: one or more ribbons ("strips")
    /// from the lip down to the pool. Each vertex column follows its own profile of
    /// the cliff (marched along the outward direction), kept a little off the rock
    /// and never inside the free-fall parabola of the water leaving the lip.
    /// See Claudius/WaterfallURP for the uv contract.
    /// </summary>
    public static class WaterfallSheetMesh
    {
        const float Gravity = 9.81f;

        public struct Strip
        {
            public float Offset;  // lateral offset of the strip centre from the lip centre (m)
            public float Width;   // width at the lip (m)
            public float Flare;   // extra width at the bottom (fraction)
            public int Columns;
        }

        public class Result
        {
            public Mesh Mesh;
            public Vector3 Impact;    // world, centre of the main strip on the water
            public Vector3 LipCenter; // world, where the water leaves the lip
        }

        /// <summary>The wet, darker band of rock behind and around the water: the strips, wider.</summary>
        public static List<Strip> WetStrips(List<Strip> strips)
        {
            var wet = new List<Strip>();
            foreach (Strip s in strips)
                wet.Add(new Strip { Offset = s.Offset, Width = s.Width * 1.5f + 3f, Flare = s.Flare + 0.4f, Columns = s.Columns + 2 });
            return wet;
        }

        public static List<Strip> StripsFor(WaterfallSite site, System.Random rng)
        {
            var strips = new List<Strip>();
            float w = site.Width;
            if (site.Big)
            {
                // one veil (reference photos 01/02). Side threads were tried: straight full-height
                // strips read as poles/wires from afar, and ones starting lower on the face end up in
                // front of the curtain (the face slopes outward) and split it.
                strips.Add(new Strip { Offset = 0f, Width = 0.7f * w, Flare = 0.45f, Columns = 11 });
            }
            else
            {
                strips.Add(new Strip { Offset = 0f, Width = w, Flare = 0.9f, Columns = 4 });
                if (rng.NextDouble() < 0.35)
                    strips.Add(new Strip { Offset = w * 1.4f + 1.5f, Width = w * 0.35f + 0.4f, Flare = 1.2f, Columns = 3 });
            }
            return strips;
        }

        /// <param name="hugFace">true: a ribbon laid on the rock (wet streak), no free fall, close to the face</param>
        public static Result Build(WaterfallSite site, List<Strip> strips, IWorldHeightField field, float waterLevel, Transform space,
                                   bool hugFace = false)
        {
            var vertices = new List<Vector3>();
            var uv0 = new List<Vector2>();
            var uv1 = new List<Vector2>();
            var colors = new List<Color>();
            var triangles = new List<int>();

            float outward = hugFace ? 0.35f : site.Big ? 1.6f : 0.7f;
            float v0 = hugFace ? 0.05f : site.Big ? 3.2f : 1.6f;   // horizontal speed over the lip (m/s)
            Vector3 dir = site.Dir, side = site.Side;
            float siteLipY = site.Lip.y + 0.15f;
            var result = new Result { LipCenter = site.Lip };

            for (int s = 0; s < strips.Count; s++)
            {
                Strip strip = strips[s];
                int cols = Mathf.Max(2, strip.Columns);
                int baseIndex = vertices.Count;
                Vector3 stripLip = site.Lip + side * strip.Offset;
                float lipY = siteLipY;
                int rows = Mathf.Clamp(Mathf.CeilToInt((lipY - waterLevel) / 1.6f), 12, 70);

                // travel time per row, from the centre column
                float[] centreR = Profile(field, stripLip, dir, lipY, waterLevel, rows, outward, v0);
                var tau = new float[rows + 2];
                float speedSqr = v0 * v0;
                tau[0] = 0f; tau[1] = 2.5f / v0;
                for (int k = 2; k < rows + 2; k++)
                {
                    float y0 = RowY(k - 1, rows, lipY, waterLevel), y1 = RowY(k, rows, lipY, waterLevel);
                    float dr = centreR[k] - centreR[k - 1];
                    float ds = Mathf.Sqrt(dr * dr + (y0 - y1) * (y0 - y1));
                    float vA = Mathf.Sqrt(speedSqr + 2f * Gravity * (lipY - y0));
                    float vB = Mathf.Sqrt(speedSqr + 2f * Gravity * (lipY - y1));
                    tau[k] = tau[k - 1] + ds / (0.5f * (vA + vB));
                }

                for (int c = 0; c < cols; c++)
                {
                    float u = c / (float)(cols - 1);
                    float[] r = null;
                    for (int k = 0; k < rows + 2; k++)
                    {
                        float v = k / (float)(rows + 1);
                        float width = strip.Width * (1f + strip.Flare * Mathf.Pow(v, 1.5f));
                        float lateral = (u - 0.5f) * width;
                        if (r == null || k == 0)
                        {
                            // the profile of this column, with the lateral position at mid-height
                            float midWidth = strip.Width * (1f + strip.Flare * 0.35f);
                            r = Profile(field, stripLip + side * ((u - 0.5f) * midWidth), dir, lipY, waterLevel, rows, outward, v0);
                        }
                        float y = RowY(k, rows, lipY, waterLevel);
                        Vector3 p = stripLip + side * lateral + dir * r[k];
                        p.y = y;
                        vertices.Add(space.InverseTransformPoint(p));
                        uv0.Add(new Vector2(u, v));
                        uv1.Add(new Vector2(lateral + 37.3f * s, tau[k]));
                        float a = k == 0 ? 0f : k == rows + 1 ? 0.35f : 1f;
                        colors.Add(new Color(1f, 1f, 1f, a));
                    }
                }

                int stride = rows + 2;
                for (int c = 0; c + 1 < cols; c++)
                    for (int k = 0; k + 1 < stride; k++)
                    {
                        int i0 = baseIndex + c * stride + k, i1 = i0 + 1, i2 = i0 + stride, i3 = i2 + 1;
                        triangles.Add(i0); triangles.Add(i2); triangles.Add(i1);
                        triangles.Add(i1); triangles.Add(i2); triangles.Add(i3);
                    }

                if (s == 0)
                {
                    Vector3 bottom = stripLip + dir * centreR[rows + 1];
                    result.Impact = new Vector3(bottom.x, waterLevel, bottom.z);
                }
            }

            var mesh = new Mesh { name = site.Name + "_Sheet" };
            mesh.indexFormat = vertices.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv0);
            mesh.SetUVs(1, uv1);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            result.Mesh = mesh;
            return result;
        }

        /// <summary>Row 0 sits behind the lip (fade-in), row 1 on the lip, row rows+1 on the water.</summary>
        static float RowY(int k, int rows, float lipY, float waterLevel)
        {
            if (k <= 1) return lipY;
            float t = (k - 1) / (float)rows;
            t = t * t * 0.35f + t * 0.65f; // finer rows near the lip where the curve bends
            return Mathf.Lerp(lipY, waterLevel + 0.05f, t);
        }

        /// <summary>Horizontal distance from origin along dir for each row (rows + 2 values).</summary>
        static float[] Profile(IWorldHeightField field, Vector3 origin, Vector3 dir, float lipY, float waterLevel,
                               int rows, float outward, float v0)
        {
            var r = new float[rows + 2];
            r[0] = -2.5f;
            r[1] = 0f;
            float prev = 0f;
            float searchFrom = 0f;
            for (int k = 2; k < rows + 2; k++)
            {
                float y = RowY(k, rows, lipY, waterLevel);
                float face = FaceDistance(field, origin, dir, y, searchFrom);
                searchFrom = face;
                float fall = lipY - y;
                float parabola = v0 * Mathf.Sqrt(2f * fall / Gravity);
                float value = Mathf.Max(face + outward, parabola, prev);
                r[k] = value;
                prev = value;
            }
            return r;
        }

        /// <summary>First distance (>= from) along dir where the ground is below y.</summary>
        static float FaceDistance(IWorldHeightField field, Vector3 origin, Vector3 dir, float y, float from)
        {
            const float step = 0.5f, max = 220f;
            float d = Mathf.Max(0f, from);
            if (field.Height(origin.x + dir.x * d, origin.z + dir.z * d) <= y) return d;
            for (; d < max; d += step)
            {
                float next = d + step;
                if (field.Height(origin.x + dir.x * next, origin.z + dir.z * next) <= y)
                {
                    // refine
                    float lo = d, hi = next;
                    for (int i = 0; i < 5; i++)
                    {
                        float mid = 0.5f * (lo + hi);
                        if (field.Height(origin.x + dir.x * mid, origin.z + dir.z * mid) <= y) hi = mid; else lo = mid;
                    }
                    return hi;
                }
            }
            return max;
        }
    }
}
