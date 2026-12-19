using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Cloth that moves in the wind (F7 2026-12-17): the parts of a baked prop mesh that are cloth (the
/// fishing net of the pontoon, the healer's awning, linen strips on a line) are cut out of the mesh at
/// load and swing with <see cref="WorldWind"/>: steady push along the sheet's normal, a travelling
/// ripple, pinned where the cloth is tied.
///
/// Set up on a prefab root (Tools/Claudius/World/Vent - Toiles) with boxes in root space. At Start:
///  - every MeshFilter under the root whose mesh has triangles entirely inside a box is split (once per
///    mesh, cached): the original renderer gets the mesh without the cloth, a child renderer draws the
///    cloth with the same materials and joins the same LOD;
///  - vertices shared with the rest of the prop (seams, knots on a post) stay pinned: no tear;
///  - a triangle is cloth when its three corners lie in the same box (boxes may touch at a seam: a corner shared
///    by two panels belongs to each); a region may subdivide its triangles (<see cref="Region.subdivide"/>) so a
///    coarse flat panel (a hide door, a tent wall) can ripple. Points on an edge between two pinned corners stay pinned.
/// Per frame, only near the camera and when seen: a few hundred vertices moved on the CPU.
/// Needs the model imported with Read/Write (the menu sets it); otherwise does nothing (log once).
/// Purely visual, nothing saved, same on every client (driven by the shared weather).
/// </summary>
[DisallowMultipleComponent]
public class WindCloth : MonoBehaviour
{
    public enum Pin { Free, Min, Max, Both }

    [Serializable]
    public class Region
    {
        public string label = "Toile";
        [Tooltip("Boîte de la toile, repère de cet objet (m).")]
        public Vector3 center;
        public Vector3 size = Vector3.one;
        [Tooltip("Normale de la toile (repère de cet objet) : axe de l'ondulation.")]
        public Vector3 normal = Vector3.forward;
        [Tooltip("Attaches par axe de la boîte : Min / Max = bord attaché, Both = deux bords attachés (milieu libre).")]
        public Pin pinX = Pin.Free, pinY = Pin.Max, pinZ = Pin.Free;
        [Tooltip("Part de mouvement gardée près d'un bord « Both » (0 = bord immobile).")]
        [Range(0f, 1f)] public float edgeSlack = 0.25f;
        [Tooltip("Déplacement (m) par vent de 10 m/s au point le plus libre.")]
        public float amplitude = 0.2f;
        [Tooltip("Toile horizontale (auvent) : soulevée par le vent quel que soit son sens.")]
        public bool billow;
        [Tooltip("Découpe chaque triangle de la toile en 4^n (0 = tel quel) : une grande face plate (porte en peau, pan de tente) peut onduler.")]
        [Range(0, 3)] public int subdivide;
    }

    const string PieceName = "WindCloth";

    public Region[] regions = new Region[0];
    [Tooltip("Ne découpe que les meshes dont le nom commence ainsi (vide = tous).")]
    public string meshNamePrefix = "";
    [Tooltip("Au-delà (m de la caméra), la toile ne bouge plus.")]
    public float maxDistance = 45f;

    // ── split cache: one per (mesh, regions), shared by every instance of the prefab ──
    class Split
    {
        public Mesh trimmed;
        public Mesh clothTemplate;
        public Vector3[] rest;         // rest pose, mesh space
        public Vector3[] rootPos;      // rest pose, root space (phase, weights)
        public float[] weight;         // 0 pinned .. 1 free
        public byte[] region;
        public int[] materialIndex;    // cloth submesh -> source submesh
    }
    static readonly Dictionary<long, Split> cache = new Dictionary<long, Split>();
    static readonly HashSet<string> warned = new HashSet<string>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { cache.Clear(); warned.Clear(); }

    class Part
    {
        public Split split;
        public Mesh mesh;
        public MeshRenderer renderer;
        public Vector3[] work;
        public Matrix4x4 rootToMesh;
    }
    readonly List<Part> parts = new List<Part>();
    float seed, smoothPush, clock;   // clock: integrated phase (a frequency change never jumps)

    void Start()
    {
        if (regions == null || regions.Length == 0) return;
        seed = Mathf.Abs(transform.position.x * 0.37f + transform.position.z * 0.61f) % 100f;
        foreach (MeshFilter mf in GetComponentsInChildren<MeshFilter>(true))
        {
            Mesh src = mf.sharedMesh;
            var mr = mf.GetComponent<MeshRenderer>();
            if (src == null || mr == null || mf.gameObject.name == PieceName) continue;
            if (!string.IsNullOrEmpty(meshNamePrefix) && !src.name.StartsWith(meshNamePrefix, StringComparison.Ordinal)) continue;
            if (mr.isPartOfStaticBatch) { Warn(src.name + " : batching statique, toile immobile"); continue; }
            if (!src.isReadable) { Warn(src.name + " : Read/Write désactivé (lancer Tools/Claudius/World/Vent - Toiles)"); continue; }
            Matrix4x4 meshToRoot = transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
            Split split = GetSplit(src, meshToRoot);
            if (split == null) continue;
            AddPart(mf, mr, split, meshToRoot.inverse);
        }
    }

    void Warn(string msg)
    {
        if (warned.Add(msg)) Debug.LogWarning("[WindCloth] " + name + " — " + msg);
    }

    // ───────────────────────── split ─────────────────────────
    Split GetSplit(Mesh src, Matrix4x4 meshToRoot)
    {
        long key = ((long)src.GetInstanceID() << 32) ^ (uint)RegionsHash();
        if (cache.TryGetValue(key, out Split cached) && (cached == null || cached.trimmed != null)) return cached;
        Split built = BuildSplit(src, meshToRoot);
        cache[key] = built;   // null cached too: nothing to cut in this mesh
        return built;
    }

    int RegionsHash()
    {
        int h = 17;
        foreach (Region r in regions)
            h = h * 31 + r.center.GetHashCode() * 7 + r.size.GetHashCode() + r.subdivide * 131;
        return h;
    }

    bool Inside(int region, Vector3 p)
    {
        Vector3 d = p - regions[region].center, e = regions[region].size * 0.5f;
        return Mathf.Abs(d.x) <= e.x && Mathf.Abs(d.y) <= e.y && Mathf.Abs(d.z) <= e.z;
    }

    bool InsideAny(Vector3 p)
    {
        for (int i = 0; i < regions.Length; i++) if (Inside(i, p)) return true;
        return false;
    }

    /// <summary>First region whose box holds the three corners (-1: not cloth).</summary>
    int RegionOfTriangle(Vector3 a, Vector3 b, Vector3 c)
    {
        for (int i = 0; i < regions.Length; i++)
            if (Inside(i, a) && Inside(i, b) && Inside(i, c)) return i;
        return -1;
    }

    static Vector3Int Key(Vector3 p) => new Vector3Int(Mathf.RoundToInt(p.x * 500f), Mathf.RoundToInt(p.y * 500f), Mathf.RoundToInt(p.z * 500f));

    Split BuildSplit(Mesh src, Matrix4x4 meshToRoot)
    {
        Vector3[] v = src.vertices;
        var rp = new Vector3[v.Length];
        var inAny = new bool[v.Length];
        for (int i = 0; i < v.Length; i++) { rp[i] = meshToRoot.MultiplyPoint3x4(v[i]); inAny[i] = InsideAny(rp[i]); }

        int subs = src.subMeshCount;
        var keep = new List<int>[subs];
        var cloth = new List<int>[subs];          // corners (source indices), 3 per triangle
        var clothRegion = new List<int>[subs];    // region per cloth triangle
        var pinned = new HashSet<Vector3Int>();
        int clothTris = 0;
        for (int s = 0; s < subs; s++)
        {
            keep[s] = new List<int>(); cloth[s] = new List<int>(); clothRegion[s] = new List<int>();
            if (src.GetTopology(s) != MeshTopology.Triangles) { keep[s].AddRange(src.GetIndices(s)); continue; }
            int[] t = src.GetTriangles(s);
            for (int i = 0; i + 2 < t.Length; i += 3)
            {
                int a = t[i], b = t[i + 1], c = t[i + 2];
                int region = inAny[a] && inAny[b] && inAny[c] ? RegionOfTriangle(rp[a], rp[b], rp[c]) : -1;
                if (region >= 0)
                {
                    cloth[s].Add(a); cloth[s].Add(b); cloth[s].Add(c);
                    clothRegion[s].Add(region);
                    clothTris++;
                }
                else
                {
                    keep[s].Add(a); keep[s].Add(b); keep[s].Add(c);
                    // a vertex of the rest of the prop inside a box: the cloth is tied there
                    if (inAny[a]) pinned.Add(Key(rp[a]));
                    if (inAny[b]) pinned.Add(Key(rp[b]));
                    if (inAny[c]) pinned.Add(Key(rp[c]));
                }
            }
        }
        if (clothTris == 0) return null;

        // ── the cloth mesh: its own vertices (a source vertex once per region; subdivided triangles get new ones) ──
        Vector3[] nrm = src.normals;
        Vector4[] tan = src.tangents;
        Color32[] col = src.colors32;
        var uv0 = new List<Vector2>(); src.GetUVs(0, uv0);
        var uv1 = new List<Vector2>(); src.GetUVs(1, uv1);
        var b2 = new ClothBuilder
        {
            v = v, rp = rp,
            nrm = nrm.Length == v.Length ? nrm : null, tan = tan.Length == v.Length ? tan : null,
            col = col.Length == v.Length ? col : null,
            uv0 = uv0.Count == v.Length ? uv0 : null, uv1 = uv1.Count == v.Length ? uv1 : null,
        };
        var clothSubs = new List<List<int>>();
        var matIndex = new List<int>();
        for (int s = 0; s < subs; s++)
        {
            if (cloth[s].Count == 0) continue;
            var idx = new List<int>(cloth[s].Count);
            for (int k = 0; k < clothRegion[s].Count; k++)
            {
                int region = clothRegion[s][k];
                int a = cloth[s][3 * k], b = cloth[s][3 * k + 1], c = cloth[s][3 * k + 2];
                int n = 1 << Mathf.Clamp(regions[region].subdivide, 0, 3);
                if (n == 1) { idx.Add(b2.Source(a, region)); idx.Add(b2.Source(b, region)); idx.Add(b2.Source(c, region)); continue; }
                // barycentric grid: P(i, j) = A + (B - A) i / n + (C - A) j / n, i + j <= n; same winding as ABC
                var grid = new int[n + 1, n + 1];
                for (int i = 0; i <= n; i++)
                    for (int j = 0; i + j <= n; j++)
                    {
                        int l = n - i - j;
                        if (i == n) grid[i, j] = b2.Source(b, region);
                        else if (j == n) grid[i, j] = b2.Source(c, region);
                        else if (l == n) grid[i, j] = b2.Source(a, region);
                        else
                        {
                            // on an edge between two corners tied to the prop: tied too (no crack along a seam)
                            bool tie = (l == 0 && pinned.Contains(Key(rp[b])) && pinned.Contains(Key(rp[c])))
                                    || (i == 0 && pinned.Contains(Key(rp[a])) && pinned.Contains(Key(rp[c])))
                                    || (j == 0 && pinned.Contains(Key(rp[a])) && pinned.Contains(Key(rp[b])));
                            grid[i, j] = b2.Blend(a, b, c, (float)l / n, (float)i / n, (float)j / n, region, tie);
                        }
                    }
                for (int i = 0; i < n; i++)
                    for (int j = 0; i + j < n; j++)
                    {
                        idx.Add(grid[i, j]); idx.Add(grid[i + 1, j]); idx.Add(grid[i, j + 1]);
                        if (i + j < n - 1) { idx.Add(grid[i + 1, j]); idx.Add(grid[i + 1, j + 1]); idx.Add(grid[i, j + 1]); }
                    }
            }
            clothSubs.Add(idx);
            matIndex.Add(s);
        }

        int n2 = b2.pos.Count;
        var w = new float[n2];
        var r = new byte[n2];
        for (int i = 0; i < n2; i++)
        {
            r[i] = (byte)b2.region[i];
            w[i] = b2.tied[i] || pinned.Contains(Key(b2.root[i])) ? 0f : Weight(regions[b2.region[i]], b2.root[i]);
        }

        var template = new Mesh { name = src.name + "_Cloth" };
        if (n2 > 65000) template.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        template.SetVertices(b2.pos);
        if (b2.nrm != null) template.SetNormals(b2.outN);
        if (b2.tan != null) template.SetTangents(b2.outT);
        if (b2.col != null) template.SetColors(b2.outC);
        if (b2.uv0 != null) template.SetUVs(0, b2.outU0);
        if (b2.uv1 != null) template.SetUVs(1, b2.outU1);
        template.subMeshCount = clothSubs.Count;
        for (int s = 0; s < clothSubs.Count; s++) template.SetTriangles(clothSubs[s], s, false);
        template.RecalculateBounds();

        var trimmed = Instantiate(src);
        trimmed.name = src.name + "_SansToile";
        for (int s = 0; s < subs; s++)
        {
            if (src.GetTopology(s) == MeshTopology.Triangles) trimmed.SetTriangles(keep[s], s, false);
        }
        trimmed.bounds = src.bounds;

        return new Split { trimmed = trimmed, clothTemplate = template, rest = b2.pos.ToArray(), rootPos = b2.root.ToArray(), weight = w, region = r, materialIndex = matIndex.ToArray() };
    }

    /// <summary>Vertices of the cloth mesh: copies of source vertices (once per region) and blends (subdivision).</summary>
    class ClothBuilder
    {
        public Vector3[] v, rp, nrm;
        public Vector4[] tan;
        public Color32[] col;
        public List<Vector2> uv0, uv1;
        public readonly List<Vector3> pos = new List<Vector3>(), root = new List<Vector3>(), outN = new List<Vector3>();
        public readonly List<Vector4> outT = new List<Vector4>();
        public readonly List<Color32> outC = new List<Color32>();
        public readonly List<Vector2> outU0 = new List<Vector2>(), outU1 = new List<Vector2>();
        public readonly List<int> region = new List<int>();
        public readonly List<bool> tied = new List<bool>();
        readonly Dictionary<long, int> copies = new Dictionary<long, int>();

        public int Source(int o, int reg)
        {
            long key = ((long)o << 8) | (uint)reg;
            if (copies.TryGetValue(key, out int n)) return n;
            n = pos.Count;
            copies[key] = n;
            pos.Add(v[o]); root.Add(rp[o]); region.Add(reg); tied.Add(false);
            if (nrm != null) outN.Add(nrm[o]);
            if (tan != null) outT.Add(tan[o]);
            if (col != null) outC.Add(col[o]);
            if (uv0 != null) outU0.Add(uv0[o]);
            if (uv1 != null) outU1.Add(uv1[o]);
            return n;
        }

        public int Blend(int a, int b, int c, float wa, float wb, float wc, int reg, bool tie)
        {
            int n = pos.Count;
            pos.Add(v[a] * wa + v[b] * wb + v[c] * wc);
            root.Add(rp[a] * wa + rp[b] * wb + rp[c] * wc);
            region.Add(reg);
            tied.Add(tie);
            if (nrm != null) outN.Add((nrm[a] * wa + nrm[b] * wb + nrm[c] * wc).normalized);
            if (tan != null)
            {
                Vector4 t = tan[a] * wa + tan[b] * wb + tan[c] * wc;
                Vector3 t3 = new Vector3(t.x, t.y, t.z).normalized;
                outT.Add(new Vector4(t3.x, t3.y, t3.z, tan[a].w < 0f ? -1f : 1f));
            }
            if (col != null) outC.Add(Color32.Lerp(Color32.Lerp(col[a], col[b], wb / Mathf.Max(1e-5f, wa + wb)), col[c], wc));
            if (uv0 != null) outU0.Add(uv0[a] * wa + uv0[b] * wb + uv0[c] * wc);
            if (uv1 != null) outU1.Add(uv1[a] * wa + uv1[b] * wb + uv1[c] * wc);
            return n;
        }
    }

    static float Profile(Pin pin, float t, float slack)
    {
        t = Mathf.Clamp01(t);
        switch (pin)
        {
            case Pin.Min: return t;
            case Pin.Max: return 1f - t;
            case Pin.Both: return Mathf.Lerp(Mathf.Sin(t * Mathf.PI), 1f, slack);
            default: return 1f;
        }
    }

    static float Weight(Region g, Vector3 p)
    {
        Vector3 t = new Vector3(
            g.size.x > 1e-4f ? (p.x - g.center.x) / g.size.x + 0.5f : 0.5f,
            g.size.y > 1e-4f ? (p.y - g.center.y) / g.size.y + 0.5f : 0.5f,
            g.size.z > 1e-4f ? (p.z - g.center.z) / g.size.z + 0.5f : 0.5f);
        // eased from the pinned edge: the free hem moves, the cloth near a knot hardly
        float w = Profile(g.pinX, t.x, g.edgeSlack) * Profile(g.pinY, t.y, g.edgeSlack) * Profile(g.pinZ, t.z, g.edgeSlack);
        return Mathf.Pow(Mathf.Clamp01(w), 1.3f);
    }

    void AddPart(MeshFilter mf, MeshRenderer mr, Split split, Matrix4x4 rootToMesh)
    {
        var go = new GameObject(PieceName);
        go.layer = mf.gameObject.layer;
        go.transform.SetParent(mf.transform, false);
        var mesh = Instantiate(split.clothTemplate);
        mesh.name = split.clothTemplate.name;
        mesh.MarkDynamic();
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var cr = go.AddComponent<MeshRenderer>();
        Material[] srcMats = mr.sharedMaterials;
        var mats = new Material[split.materialIndex.Length];
        for (int i = 0; i < mats.Length; i++)
            mats[i] = srcMats.Length == 0 ? null : srcMats[Mathf.Min(split.materialIndex[i], srcMats.Length - 1)];
        cr.sharedMaterials = mats;
        cr.shadowCastingMode = mr.shadowCastingMode;
        cr.receiveShadows = mr.receiveShadows;
        cr.lightProbeUsage = mr.lightProbeUsage;
        cr.reflectionProbeUsage = mr.reflectionProbeUsage;
        cr.renderingLayerMask = mr.renderingLayerMask;

        mf.sharedMesh = split.trimmed;
        JoinLod(mr, cr);
        parts.Add(new Part { split = split, mesh = mesh, renderer = cr, work = (Vector3[])split.rest.Clone(), rootToMesh = rootToMesh });
    }

    // The cloth shows and hides with the LOD of the renderer it was cut from.
    static void JoinLod(Renderer original, Renderer cloth)
    {
        LODGroup group = original.GetComponentInParent<LODGroup>();
        if (group == null) return;
        LOD[] lods = group.GetLODs();
        bool changed = false;
        for (int i = 0; i < lods.Length; i++)
        {
            Renderer[] rs = lods[i].renderers;
            if (rs == null || Array.IndexOf(rs, original) < 0) continue;
            var list = new List<Renderer>(rs) { cloth };
            lods[i].renderers = list.ToArray();
            changed = true;
        }
        if (changed) group.SetLODs(lods);
    }

    // ───────────────────────── motion ─────────────────────────
    void LateUpdate()
    {
        if (parts.Count == 0) return;
        Camera cam = Camera.main;
        if (cam != null && (cam.transform.position - transform.position).sqrMagnitude > maxDistance * maxDistance) return;

        float dt = Time.deltaTime, t = Time.time;
        float speed = WorldWind.Speed, gust = Mathf.Max(speed, WorldWind.Gust);
        // own slow gusting on top of the weather's (each prop catches the wind its own way)
        float local = Mathf.PerlinNoise(t * 0.35f, seed);
        float felt = Mathf.Lerp(speed, gust, 0.4f + 0.6f * local);
        float push01 = Mathf.Clamp01(felt / 10f);
        smoothPush = Mathf.Lerp(smoothPush, push01, 1f - Mathf.Exp(-dt / 0.8f));
        float ripple01 = 0.25f + Mathf.Clamp01(felt / 10f);
        clock += (2.5f + 5f * Mathf.Clamp01(felt / 10f)) * dt;
        if (clock > 10000f) clock -= 2f * Mathf.PI * 1000f;
        Vector3 windRoot = transform.InverseTransformDirection(WorldWind.Toward);
        windRoot.y = 0f;
        if (windRoot.sqrMagnitude > 1e-6f) windRoot.Normalize();

        foreach (Part p in parts)
        {
            if (p.renderer == null || !p.renderer.isVisible) continue;
            Split s = p.split;
            Vector3[] rest = s.rest;
            for (int i = 0; i < rest.Length; i++)
            {
                float w = s.weight[i];
                if (w <= 0f) { p.work[i] = rest[i]; continue; }
                Region g = regions[s.region[i]];
                Vector3 n = g.normal.sqrMagnitude > 1e-6f ? g.normal.normalized : Vector3.forward;
                float facing = g.billow ? 1f : Vector3.Dot(windRoot, n);
                Vector3 q = s.rootPos[i];
                float phase = clock - (Vector3.Dot(q, windRoot) * 1.8f + q.y * 2.2f) + seed;
                float wave = Mathf.Sin(phase) + 0.35f * Mathf.Sin(phase * 2.3f + q.x * 3.1f);
                float d = g.amplitude * w * (facing * smoothPush + 0.3f * ripple01 * wave);
                Vector3 disp = n * d;
                if (!g.billow) disp += windRoot * (g.amplitude * w * smoothPush * 0.25f);   // dragged downwind a little
                p.work[i] = rest[i] + p.rootToMesh.MultiplyVector(disp);
            }
            p.mesh.SetVertices(p.work);
        }
    }

    void OnDestroy()
    {
        foreach (Part p in parts) if (p.mesh != null) Destroy(p.mesh);
        parts.Clear();
    }
}
