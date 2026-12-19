using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Woman's body and long hair for the GanzSe modular character (lot perso_femme, F7 BUG-20261218-203911).
///
/// The shape is made in Blender (source: perso_femme/blender_source/GanzSe_Femme_source.blend, script female.py): a
/// « Female » shape key on every mesh of the pack, and two long hair pieces (shoulder length, braid; v2: hair2.py,
/// F7 BUG-20261218-213303 / -213316) skinned on the head, the neck and the upper back (spine_04 / spine_03) so what lies
/// on the shoulders and the back follows them. Blender writes them to <see cref="DataPath"/>: per mesh, every vertex and
/// its offset; per hair, its triangles, bone weights and palette UVs. Sources: ArtSource/Characters/GanzSe_Female/.
///
/// « Construire » copies the pack's prefab (the original is never touched) into <see cref="ClaudiusPrefabPath"/>:
/// - each mesh becomes a copy of the original (same vertices, bones, bind poses) with a « Female » blend shape
///   (Meshes/ next to the prefab); the vertices are matched by position, the axes found by the best match;
/// - « Hair Type 6 Color 1-5 » (shoulder length) and « Hair Type 7 Color 1-5 » (braid) are added under HAIRS, with the
///   bones, bind poses and material of « Hair Type 1 » (the cap they share);
/// then points Resources/NPCAppearanceConfig at the new prefab. Rerun safely: everything is rebuilt from the pack.
/// « Revenir au prefab du pack » points the config back at the original prefab (the files stay).
/// </summary>
public static class FemaleBodyMenu
{
    public const string Folder = "Assets/Models/Characters/GanzSe Claudius";
    public const string DataPath = Folder + "/GanzSeFemale.bytes";
    public const string MeshFolder = Folder + "/Meshes";
    public const string ClaudiusPrefabPath = Folder + "/GanzSe Claudius Modular Character.prefab";
    const string PackPrefabPath = "Assets/URP GanzSe Free Modular Character Pack/Prefabs/Modular Character/GanzSe Free Modular Character Update 1_1.prefab";
    const string ConfigPath = "Assets/Resources/" + NPCAppearanceConfig.ResourcePath + ".asset";
    const string HairCategory = "HAIRS";
    const float MinMatch = 0.9f;

    sealed class MeshShape { public string name; public Vector3[] pos; public Vector3[] delta; }

    sealed class HairPiece
    {
        public string name, reference;
        public int capTriangles;
        public Vector3[] pos, delta;
        public float[][] weights;   // per vertex, one weight per bone of ShapeData.hairBones
        public bool[] shade;
        public int[] triangles;
    }

    sealed class ShapeData
    {
        public string[] hairBones;
        public readonly Dictionary<string, MeshShape> meshes = new Dictionary<string, MeshShape>();
        public readonly List<HairPiece> hairs = new List<HairPiece>();
        public readonly Dictionary<int, Vector2[]> colourUVs = new Dictionary<int, Vector2[]>(); // colour -> {main, shade}
    }

    // ───────────────────────── Menus ─────────────────────────

    [MenuItem("Tools/Claudius/Characters/Corps féminin - Construire")]
    public static void Build()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogError("[Characters] Corps féminin : arrêter le Play d'abord.");
            return;
        }
        ShapeData data = ReadData(DataPath);
        if (data == null) return;

        GameObject root = PrefabUtility.LoadPrefabContents(PackPrefabPath);
        if (root == null) { Debug.LogError($"[Characters] Prefab du pack introuvable : {PackPrefabPath}"); return; }
        try
        {
            EnsureFolder(Folder);
            if (AssetDatabase.IsValidFolder(MeshFolder)) AssetDatabase.DeleteAsset(MeshFolder);
            EnsureFolder(MeshFolder);

            var mappings = new Dictionary<string, Matrix4x4>();
            int shaped = 0, skipped = 0;
            var usedNames = new HashSet<string>();
            {
                foreach (SkinnedMeshRenderer smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (smr.sharedMesh == null || !data.meshes.TryGetValue(smr.gameObject.name, out MeshShape shape)) continue;
                    Mesh original = smr.sharedMesh;
                    Vector3[] verts = original.vertices;
                    if (!FindAxes(shape.pos, verts, out Matrix4x4 m, out float score))
                    {
                        Debug.LogWarning($"[Characters] « {smr.gameObject.name} » : sommets non retrouvés ({score:P0}), pièce laissée sans forme féminine.");
                        skipped++;
                        continue;
                    }
                    mappings[smr.gameObject.name] = m;
                    Vector3[] deltas = MatchDeltas(shape, verts, m, out int matched);
                    Mesh copy = Object.Instantiate(original);
                    copy.name = original.name;
                    AddFemaleShape(copy, deltas);
                    string file = UniqueName(Sanitize(smr.gameObject.name), usedNames);
                    AssetDatabase.CreateAsset(copy, $"{MeshFolder}/{file}.asset");
                    smr.sharedMesh = copy;
                    shaped++;
                    if (matched < verts.Length * 0.98f)
                        Debug.LogWarning($"[Characters] « {smr.gameObject.name} » : {matched}/{verts.Length} sommets retrouvés.");
                }

                int hairs = AddLongHairs(root, data, mappings, usedNames);
                Debug.Log($"[Characters] Corps féminin : {shaped} pièces avec la forme « {CharacterBodyShape.FemaleShape} », {skipped} ignorées, {hairs} coiffures longues ajoutées.");
            }

            PrefabUtility.SaveAsPrefabAsset(root, ClaudiusPrefabPath, out bool ok);
            if (!ok) { Debug.LogError($"[Characters] Échec de l'enregistrement de {ClaudiusPrefabPath}."); return; }
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }

        PointConfigAt(ClaudiusPrefabPath);
        AssetDatabase.SaveAssets();
        Debug.Log($"[Characters] {ClaudiusPrefabPath} prêt ; NPCAppearanceConfig pointe dessus.");
    }

    [MenuItem("Tools/Claudius/Characters/Corps féminin - Revenir au prefab du pack")]
    public static void Revert()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[Characters] Arrêter le Play d'abord."); return; }
        PointConfigAt(PackPrefabPath);
        AssetDatabase.SaveAssets();
        Debug.Log("[Characters] NPCAppearanceConfig pointe de nouveau sur le prefab du pack (corps féminin et cheveux longs désactivés).");
    }

    static void PointConfigAt(string prefabPath)
    {
        NPCAppearanceConfig config = AssetDatabase.LoadAssetAtPath<NPCAppearanceConfig>(ConfigPath);
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (config == null || prefab == null) { Debug.LogError($"[Characters] {ConfigPath} ou {prefabPath} introuvable."); return; }
        config.modularCharacterPrefab = prefab;
        EditorUtility.SetDirty(config);
    }

    // ───────────────────────── Data ─────────────────────────

    static ShapeData ReadData(string path)
    {
        if (!File.Exists(path)) { Debug.LogError($"[Characters] Données Blender absentes : {path}"); return null; }
        try
        {
            using (var r = new BinaryReader(File.OpenRead(path)))
            {
                string magic = new string(r.ReadChars(4));
                if (magic != "GZF2" && magic != "GZF3") { Debug.LogError($"[Characters] {path} : format inconnu ({magic})."); return null; }
                bool v3 = magic == "GZF3"; // v3: bone list + one weight per bone; v2: head / neck + head weight
                var d = new ShapeData();
                if (v3)
                {
                    d.hairBones = new string[r.ReadInt32()];
                    for (int i = 0; i < d.hairBones.Length; i++) d.hairBones[i] = r.ReadString();
                }
                else d.hairBones = new[] { r.ReadString(), r.ReadString() };
                int meshCount = r.ReadInt32();
                for (int i = 0; i < meshCount; i++)
                {
                    var s = new MeshShape { name = r.ReadString() };
                    int n = r.ReadInt32();
                    s.pos = new Vector3[n]; s.delta = new Vector3[n];
                    for (int k = 0; k < n; k++) { s.pos[k] = ReadV(r); s.delta[k] = ReadV(r); }
                    d.meshes[s.name] = s;
                }
                int hairCount = r.ReadInt32();
                for (int i = 0; i < hairCount; i++)
                {
                    var h = new HairPiece { name = r.ReadString(), reference = r.ReadString(), capTriangles = r.ReadInt32() };
                    int n = r.ReadInt32();
                    h.pos = new Vector3[n]; h.delta = new Vector3[n]; h.weights = new float[n][]; h.shade = new bool[n];
                    for (int k = 0; k < n; k++)
                    {
                        h.pos[k] = ReadV(r); h.delta[k] = ReadV(r);
                        if (v3)
                        {
                            h.shade[k] = r.ReadSingle() > 0.5f;
                            h.weights[k] = new float[d.hairBones.Length];
                            for (int b = 0; b < d.hairBones.Length; b++) h.weights[k][b] = r.ReadSingle();
                        }
                        else
                        {
                            float head = r.ReadSingle();
                            h.shade[k] = r.ReadSingle() > 0.5f;
                            h.weights[k] = new[] { head, 1f - head };
                        }
                    }
                    int t = r.ReadInt32();
                    h.triangles = new int[t * 3];
                    for (int k = 0; k < t * 3; k++) h.triangles[k] = r.ReadInt32();
                    d.hairs.Add(h);
                }
                int colours = r.ReadInt32();
                for (int i = 0; i < colours; i++)
                {
                    int c = r.ReadInt32();
                    d.colourUVs[c] = new[] { new Vector2(r.ReadSingle(), r.ReadSingle()), new Vector2(r.ReadSingle(), r.ReadSingle()) };
                }
                return d;
            }
        }
        catch (System.Exception e)
        {
            Debug.LogError($"[Characters] {path} illisible : {e.Message}");
            return null;
        }
    }

    static Vector3 ReadV(BinaryReader r) => new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());

    // ───────────────────────── Axes and matching ─────────────────────────

    /// <summary>
    /// Blender mesh space to Unity mesh space: the signed axis swap and scale (and offset) under which the most Blender
    /// vertices land on a Unity vertex. Mirror-symmetric pieces match both ways; the X mirror (Unity's FBX import) wins ties.
    /// </summary>
    static bool FindAxes(Vector3[] blender, Vector3[] unity, out Matrix4x4 best, out float bestScore)
    {
        best = Matrix4x4.identity; bestScore = 0f;
        if (blender.Length == 0 || unity.Length == 0) return false;
        Bounds ub = BoundsOf(unity);
        float tol = Mathf.Max(1e-5f, ub.size.magnitude * 0.0008f);
        var grid = new SpatialHash(unity, tol);

        var sample = new List<Vector3>();
        int step = Mathf.Max(1, blender.Length / 120);
        for (int i = 0; i < blender.Length; i += step) sample.Add(blender[i]);

        int[][] perms = { new[] { 0, 1, 2 }, new[] { 0, 2, 1 }, new[] { 1, 0, 2 }, new[] { 1, 2, 0 }, new[] { 2, 0, 1 }, new[] { 2, 1, 0 } };
        float[] scales = { 1f, 0.01f, 100f };
        float bestDet = 0f;
        foreach (int[] p in perms)
            for (int signs = 0; signs < 8; signs++)
                foreach (float sc in scales)
                {
                    var m = Matrix4x4.zero;
                    for (int row = 0; row < 3; row++) m[row, p[row]] = ((signs >> row) & 1) == 1 ? -sc : sc;
                    m[3, 3] = 1f;
                    // No offset first, then the one that lines up the bounds.
                    for (int pass = 0; pass < 2; pass++)
                    {
                        Matrix4x4 mt = m;
                        if (pass == 1)
                        {
                            Bounds bb = BoundsOf(blender, m);
                            Vector3 t = ub.center - bb.center;
                            if (t.magnitude < tol) continue;
                            mt.SetColumn(3, new Vector4(t.x, t.y, t.z, 1f));
                        }
                        int hit = 0;
                        foreach (Vector3 b in sample)
                            if (grid.Nearest(mt.MultiplyPoint3x4(b), tol) >= 0) hit++;
                        float score = (float)hit / sample.Count;
                        float det = m.determinant;
                        bool better = score > bestScore + 0.02f || (score >= bestScore - 0.02f && det < 0f && bestDet >= 0f);
                        if (better) { best = mt; bestScore = score; bestDet = det; }
                    }
                }
        return bestScore >= MinMatch;
    }

    /// <summary>The Blender offset of each Unity vertex (nearest Blender vertex within tolerance, zero if none).</summary>
    static Vector3[] MatchDeltas(MeshShape shape, Vector3[] unity, Matrix4x4 m, out int matched)
    {
        var mapped = new Vector3[shape.pos.Length];
        for (int i = 0; i < mapped.Length; i++) mapped[i] = m.MultiplyPoint3x4(shape.pos[i]);
        float tol = Mathf.Max(1e-5f, BoundsOf(unity).size.magnitude * 0.0008f);
        var grid = new SpatialHash(mapped, tol);
        var deltas = new Vector3[unity.Length];
        matched = 0;
        for (int i = 0; i < unity.Length; i++)
        {
            int j = grid.Nearest(unity[i], tol);
            if (j < 0) continue;
            deltas[i] = m.MultiplyVector(shape.delta[j]);
            matched++;
        }
        return deltas;
    }

    /// <summary>Adds the « Female » frame (weight 100), with the normals the shaped mesh would have.</summary>
    static void AddFemaleShape(Mesh mesh, Vector3[] deltas)
    {
        Vector3[] verts = mesh.vertices;
        var shapedVerts = new Vector3[verts.Length];
        for (int i = 0; i < verts.Length; i++) shapedVerts[i] = verts[i] + deltas[i];

        Mesh probe = Object.Instantiate(mesh);
        probe.RecalculateNormals();
        Vector3[] before = probe.normals;
        probe.vertices = shapedVerts;
        probe.RecalculateNormals();
        Vector3[] after = probe.normals;
        Object.DestroyImmediate(probe);

        var deltaNormals = new Vector3[verts.Length];
        for (int i = 0; i < verts.Length; i++) deltaNormals[i] = after[i] - before[i];
        mesh.AddBlendShapeFrame(CharacterBodyShape.FemaleShape, 100f, deltas, deltaNormals, null);
    }

    // ───────────────────────── Long hair ─────────────────────────

    static int AddLongHairs(GameObject root, ShapeData data, Dictionary<string, Matrix4x4> mappings, HashSet<string> usedNames)
    {
        int added = 0;
        foreach (HairPiece hair in data.hairs)
        {
            if (!mappings.TryGetValue(hair.reference, out Matrix4x4 m))
            {
                Debug.LogWarning($"[Characters] {hair.name} : repère « {hair.reference} » non retrouvé, coiffure non ajoutée.");
                continue;
            }
            foreach (KeyValuePair<int, Vector2[]> colour in data.colourUVs)
            {
                string refName = hair.reference.Replace("Color 1", "Color " + colour.Key);
                Transform refPart = ModularCharacterAssembler.FindDeep(root.transform, refName);
                SkinnedMeshRenderer refSmr = refPart != null ? refPart.GetComponent<SkinnedMeshRenderer>() : null;
                if (refSmr == null) { Debug.LogWarning($"[Characters] {refName} absent du prefab."); continue; }
                string partName = $"{hair.name} Color {colour.Key}";
                Transform old = ModularCharacterAssembler.FindDeep(root.transform, partName);
                if (old != null) Object.DestroyImmediate(old.gameObject);

                Transform[] bones = HairBones(root.transform, refSmr, data);
                if (bones == null) { Debug.LogWarning($"[Characters] {partName} : os de coiffure introuvables ({string.Join(", ", data.hairBones)})."); continue; }
                Mesh mesh = BuildHairMesh(hair, m, colour.Value, refSmr, BodySkin(root.transform), bones, partName);
                if (mesh == null) continue;
                AssetDatabase.CreateAsset(mesh, $"{MeshFolder}/{UniqueName(Sanitize(partName), usedNames)}.asset");

                var go = new GameObject(partName);
                go.layer = refPart.gameObject.layer;
                go.transform.SetParent(refPart.parent, false);
                go.transform.localPosition = refPart.localPosition;
                go.transform.localRotation = refPart.localRotation;
                go.transform.localScale = refPart.localScale;
                go.transform.SetSiblingIndex(refPart.parent.childCount - 1);
                var smr = go.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = mesh;
                smr.sharedMaterials = refSmr.sharedMaterials;
                smr.bones = bones;
                smr.rootBone = refSmr.rootBone;
                Bounds lb = refSmr.localBounds;
                lb.Expand(1.2f); // the braid and the strands hang below the cap
                smr.localBounds = lb;
                smr.quality = refSmr.quality;
                smr.shadowCastingMode = refSmr.shadowCastingMode;
                smr.receiveShadows = refSmr.receiveShadows;
                added++;
            }
        }
        return added;
    }

    static Transform FindBone(SkinnedMeshRenderer smr, string name)
    {
        foreach (Transform b in smr.bones)
            if (b != null && b.name == name) return b;
        return null;
    }

    /// <summary>The hair's bones: those of the reference hair first (head, neck), the others from the body (spine_04, spine_03).</summary>
    static Transform[] HairBones(Transform root, SkinnedMeshRenderer refSmr, ShapeData data)
    {
        SkinnedMeshRenderer body = BodySkin(root);
        var bones = new Transform[data.hairBones.Length];
        for (int i = 0; i < bones.Length; i++)
        {
            bones[i] = FindBone(refSmr, data.hairBones[i]) ?? (body != null ? FindBone(body, data.hairBones[i]) : null);
            if (bones[i] == null) return null;
        }
        return bones;
    }

    static SkinnedMeshRenderer BodySkin(Transform root)
    {
        Transform t = ModularCharacterAssembler.FindDeep(root, CharacterBodyShape.BaseMeshName);
        return t != null ? t.GetComponent<SkinnedMeshRenderer>() : null;
    }

    /// <summary>
    /// Bind pose of <paramref name="bone"/> for a mesh drawn by <paramref name="target"/>: the reference hair's own when it
    /// has the bone, else the body's, moved from the body's mesh space to the hair's (both renderers are static under the root).
    /// </summary>
    static Matrix4x4 BindposeFor(SkinnedMeshRenderer target, SkinnedMeshRenderer body, Transform bone)
    {
        if (TryBindpose(target, bone, out Matrix4x4 pose)) return pose;
        if (body != null && TryBindpose(body, bone, out Matrix4x4 bodyPose))
            return bodyPose * body.transform.worldToLocalMatrix * target.transform.localToWorldMatrix;
        return bone.worldToLocalMatrix * target.transform.localToWorldMatrix;
    }

    static bool TryBindpose(SkinnedMeshRenderer smr, Transform bone, out Matrix4x4 pose)
    {
        Transform[] bones = smr.bones;
        Matrix4x4[] poses = smr.sharedMesh != null ? smr.sharedMesh.bindposes : new Matrix4x4[0];
        for (int i = 0; i < bones.Length && i < poses.Length; i++)
            if (bones[i] == bone) { pose = poses[i]; return true; }
        pose = Matrix4x4.identity;
        return false;
    }

    /// <summary>Flat-shaded hair (one vertex per triangle corner, like the pack), palette UVs of the colour, skinned on <paramref name="bones"/>.</summary>
    static Mesh BuildHairMesh(HairPiece hair, Matrix4x4 m, Vector2[] uvs, SkinnedMeshRenderer refSmr, SkinnedMeshRenderer body,
                              Transform[] bones, string name)
    {
        int corners = hair.triangles.Length;
        var pos = new Vector3[corners];
        var delta = new Vector3[corners];
        var uv = new Vector2[corners];
        var weights = new BoneWeight[corners];
        var tris = new int[corners];
        for (int i = 0; i < corners; i++)
        {
            int v = hair.triangles[i];
            pos[i] = m.MultiplyPoint3x4(hair.pos[v]);
            delta[i] = m.MultiplyVector(hair.delta[v]);
            uv[i] = hair.shade[v] ? uvs[1] : uvs[0];
            weights[i] = ToBoneWeight(hair.weights[v]);
            tris[i] = i;
        }
        // Winding: the cap's faces must look away from the head (Blender and Unity disagree on the front face).
        if (!CapFacesOut(pos, hair.capTriangles))
            for (int i = 0; i < corners; i += 3) { int t = tris[i + 1]; tris[i + 1] = tris[i + 2]; tris[i + 2] = t; }

        var mesh = new Mesh { name = name };
        mesh.vertices = pos;
        mesh.uv = uv;
        mesh.triangles = tris;
        mesh.boneWeights = weights;
        var poses = new Matrix4x4[bones.Length];
        for (int b = 0; b < bones.Length; b++) poses[b] = BindposeFor(refSmr, body, bones[b]);
        mesh.bindposes = poses;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        mesh.RecalculateTangents();
        AddFemaleShape(mesh, delta);
        return mesh;
    }

    /// <summary>The four heaviest bones, heaviest first, normalised.</summary>
    static BoneWeight ToBoneWeight(float[] w)
    {
        var order = new List<int>();
        for (int i = 0; i < w.Length; i++) if (w[i] > 0f) order.Add(i);
        order.Sort((a, b) => w[b].CompareTo(w[a]));
        if (order.Count == 0) order.Add(0);
        if (order.Count > 4) order.RemoveRange(4, order.Count - 4);
        float total = 0f;
        foreach (int i in order) total += Mathf.Max(0f, w[i]);
        if (total <= 0f) total = 1f;
        float W(int k) => k < order.Count ? Mathf.Max(0f, w[order[k]]) / total : 0f;
        int I(int k) => k < order.Count ? order[k] : 0;
        return new BoneWeight
        {
            boneIndex0 = I(0), weight0 = order.Count == 1 && w[order[0]] <= 0f ? 1f : W(0),
            boneIndex1 = I(1), weight1 = W(1),
            boneIndex2 = I(2), weight2 = W(2),
            boneIndex3 = I(3), weight3 = W(3)
        };
    }

    static bool CapFacesOut(Vector3[] pos, int capTriangles)
    {
        int n = Mathf.Min(capTriangles * 3, pos.Length);
        if (n < 3) return true;
        Vector3 centre = Vector3.zero;
        for (int i = 0; i < n; i++) centre += pos[i];
        centre /= n;
        int outward = 0, inward = 0;
        for (int i = 0; i + 2 < n; i += 3)
        {
            Vector3 normal = Vector3.Cross(pos[i + 1] - pos[i], pos[i + 2] - pos[i]);
            Vector3 mid = (pos[i] + pos[i + 1] + pos[i + 2]) / 3f;
            if (Vector3.Dot(normal, mid - centre) >= 0f) outward++; else inward++;
        }
        return outward >= inward;
    }

    // ───────────────────────── Helpers ─────────────────────────

    sealed class SpatialHash
    {
        readonly Dictionary<long, List<int>> cells = new Dictionary<long, List<int>>();
        readonly Vector3[] points;
        readonly float cell;

        public SpatialHash(Vector3[] points, float tolerance)
        {
            this.points = points;
            cell = tolerance * 2f;
            for (int i = 0; i < points.Length; i++)
            {
                long k = Key(Cell(points[i].x), Cell(points[i].y), Cell(points[i].z));
                if (!cells.TryGetValue(k, out List<int> list)) cells[k] = list = new List<int>();
                list.Add(i);
            }
        }

        int Cell(float v) => Mathf.FloorToInt(v / cell);
        static long Key(int x, int y, int z) => ((long)(x & 0x1FFFFF) << 42) | ((long)(y & 0x1FFFFF) << 21) | (long)(z & 0x1FFFFF);

        /// <summary>Index of the nearest point within <paramref name="tolerance"/>, or -1.</summary>
        public int Nearest(Vector3 p, float tolerance)
        {
            int cx = Cell(p.x), cy = Cell(p.y), cz = Cell(p.z);
            int best = -1;
            float bestSq = tolerance * tolerance;
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        if (!cells.TryGetValue(Key(cx + dx, cy + dy, cz + dz), out List<int> list)) continue;
                        foreach (int i in list)
                        {
                            float d = (points[i] - p).sqrMagnitude;
                            if (d <= bestSq) { bestSq = d; best = i; }
                        }
                    }
            return best;
        }
    }

    static Bounds BoundsOf(Vector3[] pts)
    {
        var b = new Bounds(pts[0], Vector3.zero);
        foreach (Vector3 p in pts) b.Encapsulate(p);
        return b;
    }

    static Bounds BoundsOf(Vector3[] pts, Matrix4x4 m)
    {
        var b = new Bounds(m.MultiplyPoint3x4(pts[0]), Vector3.zero);
        foreach (Vector3 p in pts) b.Encapsulate(m.MultiplyPoint3x4(p));
        return b;
    }

    static string Sanitize(string s)
    {
        foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        return s;
    }

    static string UniqueName(string s, HashSet<string> used)
    {
        string n = s;
        for (int i = 2; !used.Add(n); i++) n = s + " " + i;
        return n;
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }
}
