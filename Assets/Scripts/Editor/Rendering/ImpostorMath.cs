using UnityEngine;

namespace Claudius.EditorTools.Rendering
{
    /// <summary>
    /// C# mirror of Assets/Shaders/Impostor/ImpostorCommon.hlsl (frame layout of the
    /// octahedral impostors). Keep both in sync.
    /// </summary>
    public static class ImpostorMath
    {
        public static Vector3 HemiOctDecode(Vector2 uv)
        {
            Vector2 p = uv * 2f - Vector2.one;
            float x = (p.x + p.y) * 0.5f;
            float z = (p.x - p.y) * 0.5f;
            float y = 1f - Mathf.Abs(x) - Mathf.Abs(z);
            return new Vector3(x, y, z).normalized;
        }

        public static void FrameBasis(Vector3 dir, out Vector3 right, out Vector3 up)
        {
            Vector3 up0 = Mathf.Abs(dir.y) > 0.999f ? new Vector3(0f, 0f, 1f) : Vector3.up;
            right = Vector3.Cross(up0, dir).normalized;
            up = Vector3.Cross(dir, right);
        }

        /// <summary>Direction (towards the viewer) of frame (ix, iy) in an N x N grid.</summary>
        public static Vector3 FrameDirection(int ix, int iy, int frames)
        {
            float n1 = Mathf.Max(frames - 1, 1);
            return HemiOctDecode(new Vector2(ix / n1, iy / n1));
        }

        /// <summary>Unity-convention view matrix (camera looks down -Z) of an orthographic frame.</summary>
        public static Matrix4x4 FrameView(Vector3 center, float radius, Vector3 dir)
        {
            Vector3 right, up;
            FrameBasis(dir, out right, out up);
            Vector3 eye = center + dir * (2f * radius);
            var view = Matrix4x4.identity;
            view.SetRow(0, new Vector4(right.x, right.y, right.z, -Vector3.Dot(right, eye)));
            view.SetRow(1, new Vector4(up.x, up.y, up.z, -Vector3.Dot(up, eye)));
            view.SetRow(2, new Vector4(dir.x, dir.y, dir.z, -Vector3.Dot(dir, eye)));
            view.SetRow(3, new Vector4(0f, 0f, 0f, 1f));
            return view;
        }
    }
}
