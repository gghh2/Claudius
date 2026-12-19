using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The stumps and billets of the woodcutting (SPEC_bucheronnage §2-3): built in code, sized to the tree, dressed
/// with the tree's own bark (its texture copied onto an URP Lit material: the terrain tree shaders are not meant
/// for a loose mesh) and a fresh-cut wood face. A billet prefab set in <see cref="LumberProps"/> replaces the
/// built billet (scaled to the radius and length). One unit mesh of each, shared (scaled per object).
/// Mesh space: the stump stands on +Y from its foot; the billet lies along +Z, centred.
/// </summary>
public static class LumberVisuals
{
    const int Sides = 14;
    static Mesh stumpMesh, billetMesh;
    static Material cutWood, fallbackBark;
    static readonly Dictionary<GameObject, Material> barks = new Dictionary<GameObject, Material>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { stumpMesh = billetMesh = null; cutWood = fallbackBark = null; barks.Clear(); }

    /// <summary>An URP Lit material with the bark texture of <paramref name="treePrefab"/> (its material named « bark », else the first).</summary>
    public static Material BarkOf(GameObject treePrefab)
    {
        if (treePrefab == null) return FallbackBark();
        if (barks.TryGetValue(treePrefab, out Material m)) return m;
        Material src = null;
        foreach (Renderer r in treePrefab.GetComponentsInChildren<Renderer>(true))
        {
            foreach (Material mat in r.sharedMaterials)
            {
                if (mat == null) continue;
                if (src == null) src = mat;
                if (mat.name.IndexOf("bark", System.StringComparison.OrdinalIgnoreCase) >= 0) { src = mat; break; }
            }
            if (src != null && src.name.IndexOf("bark", System.StringComparison.OrdinalIgnoreCase) >= 0) break;
        }
        m = Lit(treePrefab.name + "_LumberBark", new Color(0.36f, 0.27f, 0.2f), 0.1f);
        if (m != null && src != null)
        {
            Texture main = Tex(src, "_BaseMap", "_MainTex", "_BaseColorMap", "_Albedo");
            Texture normal = Tex(src, "_BumpMap", "_NormalMap", "_NormalTex");
            if (main != null) { m.SetTexture("_BaseMap", main); m.SetColor("_BaseColor", Color.white); m.SetTextureScale("_BaseMap", new Vector2(2f, 1f)); }
            if (normal != null) { m.SetTexture("_BumpMap", normal); m.EnableKeyword("_NORMALMAP"); m.SetTextureScale("_BumpMap", new Vector2(2f, 1f)); }
        }
        barks[treePrefab] = m ?? FallbackBark();
        return barks[treePrefab];
    }

    static Texture Tex(Material m, params string[] names)
    {
        foreach (string n in names)
            if (m.HasProperty(n) && m.GetTexture(n) != null) return m.GetTexture(n);
        return null;
    }

    static Material FallbackBark() => fallbackBark != null ? fallbackBark : (fallbackBark = Lit("LumberBark", new Color(0.36f, 0.27f, 0.2f), 0.1f));

    /// <summary>Fresh-cut wood (the stump's top, the billets' ends).</summary>
    static Material CutWood()
    {
        if (cutWood != null) return cutWood;
        LumberProps props = LumberProps.Load();
        if (props != null && props.cutWood != null) return cutWood = props.cutWood;
        return cutWood = Lit("LumberCutWood", new Color(0.78f, 0.62f, 0.42f), 0.15f);
    }

    static Material Lit(string name, Color color, float smoothness)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) return null;
        var m = new Material(shader) { name = name };
        m.SetColor("_BaseColor", color);
        m.SetFloat("_Smoothness", smoothness);
        m.SetFloat("_Metallic", 0f);
        return m;
    }

    /// <summary>A stump at <paramref name="foot"/>: a little flared at the base, cut flat at <paramref name="height"/>.</summary>
    public static GameObject BuildStump(Transform parent, Material bark, Vector3 foot, float yawDeg, float radius, float height)
    {
        if (stumpMesh == null) stumpMesh = Frustum("LumberStump", 1.18f, 1f, 1f, false);
        var go = new GameObject("Lumber_Stump");
        go.transform.SetParent(parent, false);
        const float Sink = 0.25f;   // into the ground: the slope and the roots' flare
        go.transform.SetPositionAndRotation(foot - Vector3.up * Sink, Quaternion.Euler(0f, yawDeg, 0f));
        go.transform.localScale = new Vector3(radius, height + Sink, radius);
        go.AddComponent<MeshFilter>().sharedMesh = stumpMesh;
        go.AddComponent<MeshRenderer>().sharedMaterials = new[] { bark != null ? bark : FallbackBark(), CutWood() };
        var box = go.AddComponent<BoxCollider>();
        box.size = new Vector3(1.8f, 1f, 1.8f);
        box.center = new Vector3(0f, 0.5f, 0f);
        return go;
    }

    /// <summary>A billet (inactive colliders until laid down), centred, along +Z.</summary>
    public static GameObject BuildBillet(Transform parent, Material bark, float radius, float length)
    {
        LumberProps props = LumberProps.Load();
        GameObject go;
        if (props != null && props.billetPrefab != null)
        {
            go = new GameObject("Lumber_Billet");
            GameObject model = Object.Instantiate(props.billetPrefab, go.transform, false);
            model.transform.localRotation = Quaternion.Euler(props.billetEuler);
            Bounds b = LocalBounds(model);
            float sz = Mathf.Max(1e-3f, b.size.z), sr = Mathf.Max(1e-3f, Mathf.Max(b.size.x, b.size.y) * 0.5f);
            model.transform.localScale = Vector3.Scale(model.transform.localScale, new Vector3(radius / sr, radius / sr, length / sz));
            foreach (Collider c in model.GetComponentsInChildren<Collider>(true)) Object.Destroy(c);
        }
        else
        {
            if (billetMesh == null) billetMesh = Frustum("LumberBillet", 1f, 1f, 1f, true);
            go = new GameObject("Lumber_Billet");
            var body = new GameObject("Model");
            body.transform.SetParent(go.transform, false);
            body.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);   // mesh Y → +Z
            body.transform.localPosition = new Vector3(0f, 0f, -length * 0.5f);
            body.transform.localScale = new Vector3(radius, length, radius);
            body.AddComponent<MeshFilter>().sharedMesh = billetMesh;
            body.AddComponent<MeshRenderer>().sharedMaterials = new[] { bark != null ? bark : FallbackBark(), CutWood() };
        }
        go.transform.SetParent(parent, false);
        var cap = go.AddComponent<CapsuleCollider>();
        cap.direction = 2;
        cap.radius = radius;
        cap.height = length;
        cap.enabled = false;
        return go;
    }

    static Bounds LocalBounds(GameObject model)
    {
        Bounds b = new Bounds(Vector3.zero, Vector3.one * 0.01f);
        bool any = false;
        Matrix4x4 toLocal = model.transform.parent.worldToLocalMatrix;
        foreach (MeshFilter mf in model.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            Bounds m = mf.sharedMesh.bounds;
            Matrix4x4 tr = toLocal * mf.transform.localToWorldMatrix;
            for (int k = 0; k < 8; k++)
            {
                Vector3 p = tr.MultiplyPoint3x4(m.center + Vector3.Scale(m.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1)));
                if (!any) { b = new Bounds(p, Vector3.zero); any = true; } else b.Encapsulate(p);
            }
        }
        return b;
    }

    /// <summary>
    /// A unit frustum along +Y (0..<paramref name="height"/>), radius <paramref name="r0"/> at the foot, <paramref name="r1"/>
    /// at the top. Submesh 0: bark side (U around, V along, 1 per metre at scale 1); submesh 1: cut ends (top; both if
    /// <paramref name="bothEnds"/>), with growth rings mapped as a disc.
    /// </summary>
    static Mesh Frustum(string name, float r0, float r1, float height, bool bothEnds)
    {
        var v = new List<Vector3>();
        var n = new List<Vector3>();
        var uv = new List<Vector2>();
        var side = new List<int>();
        var ends = new List<int>();
        for (int i = 0; i <= Sides; i++)
        {
            float a = i * Mathf.PI * 2f / Sides;
            var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            // a little irregularity: bark is never a perfect cylinder
            float wob = 1f + 0.04f * Mathf.Sin(a * 3f + 0.7f);
            v.Add(d * r0 * wob); n.Add(d); uv.Add(new Vector2(i / (float)Sides, 0f));
            v.Add(d * r1 * wob + Vector3.up * height); n.Add(d); uv.Add(new Vector2(i / (float)Sides, height));
        }
        for (int i = 0; i < Sides; i++)
        {
            int a = i * 2, b = a + 1, c = a + 2, d = a + 3;
            side.Add(a); side.Add(b); side.Add(c);
            side.Add(c); side.Add(b); side.Add(d);
        }
        AddCap(v, n, uv, ends, height, r1, true);
        if (bothEnds) AddCap(v, n, uv, ends, 0f, r0, false);
        var mesh = new Mesh { name = name };
        mesh.SetVertices(v);
        mesh.SetNormals(n);
        mesh.SetUVs(0, uv);
        mesh.subMeshCount = 2;
        mesh.SetTriangles(side, 0);
        mesh.SetTriangles(ends, 1);
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        return mesh;
    }

    static void AddCap(List<Vector3> v, List<Vector3> n, List<Vector2> uv, List<int> tris, float y, float r, bool up)
    {
        int centre = v.Count;
        Vector3 normal = up ? Vector3.up : Vector3.down;
        v.Add(new Vector3(0f, y, 0f)); n.Add(normal); uv.Add(new Vector2(0.5f, 0.5f));
        for (int i = 0; i <= Sides; i++)
        {
            float a = i * Mathf.PI * 2f / Sides;
            float wob = 1f + 0.04f * Mathf.Sin(a * 3f + 0.7f);
            v.Add(new Vector3(Mathf.Cos(a) * r * wob, y, Mathf.Sin(a) * r * wob));
            n.Add(normal);
            uv.Add(new Vector2(0.5f + 0.5f * Mathf.Cos(a), 0.5f + 0.5f * Mathf.Sin(a)));
        }
        for (int i = 0; i < Sides; i++)
        {
            int a = centre + 1 + i, b = a + 1;
            if (up) { tris.Add(centre); tris.Add(b); tris.Add(a); }
            else { tris.Add(centre); tris.Add(a); tris.Add(b); }
        }
    }
}
