using System.Collections.Generic;
using UnityEngine;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// Turns a stair-stepped grid route into a natural curve: control points every
    /// few tens of metres, Catmull-Rom through them, resampled at a fixed spacing;
    /// heights follow the ground, smoothed along the path (gentle profile).
    /// </summary>
    public static class PathSmoother
    {
        const float HeightWindow = 12f;   // metres averaged on each side for the longitudinal profile

        public static List<Vector3> Smooth(List<Vector3> raw, float controlSpacing, float sampleSpacing, IWorldHeightField field)
        {
            List<Vector3> controls = ControlPoints(raw, controlSpacing);
            var points = new List<Vector3>();
            for (int i = 0; i < controls.Count - 1; i++)
            {
                Vector3 p0 = controls[Mathf.Max(0, i - 1)], p1 = controls[i], p2 = controls[i + 1], p3 = controls[Mathf.Min(controls.Count - 1, i + 2)];
                int steps = Mathf.Max(1, Mathf.CeilToInt(VillageSiteFinder.FlatDistance(p1, p2) / sampleSpacing));
                for (int k = 0; k < steps; k++) points.Add(CatmullRom(p0, p1, p2, p3, k / (float)steps));
            }
            points.Add(controls[controls.Count - 1]);

            var ground = new float[points.Count];
            for (int i = 0; i < points.Count; i++) ground[i] = field.Height(points[i].x, points[i].z);
            int window = Mathf.Max(1, Mathf.RoundToInt(HeightWindow / sampleSpacing));
            for (int i = 0; i < points.Count; i++)
            {
                float sum = 0f;
                int count = 0;
                for (int k = Mathf.Max(0, i - window); k <= Mathf.Min(points.Count - 1, i + window); k++) { sum += ground[k]; count++; }
                points[i] = new Vector3(points[i].x, sum / count, points[i].z);
            }
            return points;
        }

        /// <summary>First and last points, plus one point every spacing metres along the route.</summary>
        static List<Vector3> ControlPoints(List<Vector3> raw, float spacing)
        {
            var controls = new List<Vector3> { raw[0] };
            float run = 0f;
            for (int i = 1; i < raw.Count - 1; i++)
            {
                run += VillageSiteFinder.FlatDistance(raw[i - 1], raw[i]);
                if (run < spacing) continue;
                controls.Add(raw[i]);
                run = 0f;
            }
            Vector3 last = raw[raw.Count - 1];
            if (controls.Count > 1 && VillageSiteFinder.FlatDistance(controls[controls.Count - 1], last) < spacing * 0.4f)
                controls[controls.Count - 1] = last;   // avoid a kink right before the end
            else
                controls.Add(last);
            return controls;
        }

        static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
        {
            float t2 = t * t, t3 = t2 * t;
            return 0.5f * (2f * p1 + (p2 - p0) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (3f * p1 - p0 - 3f * p2 + p3) * t3);
        }
    }
}
