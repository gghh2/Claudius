using System.Collections.Generic;
using Claudius.EditorTools.WorldPopulation;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.Water
{
    /// <summary>
    /// Creates one waterfall in the scene under Waterfalls/&lt;name&gt;: the Waterfall
    /// prefab instance (sheet mesh saved as an asset, particles sized to the fall,
    /// pool foam, roar slot), mossy boulders in the pool and the outflow, foam on the
    /// outflow rapids, ferns and gunnera around the pool (lush gorge, refs 27 / 28).
    /// </summary>
    public static class WaterfallBuilder
    {
        public const string RootName = "Waterfalls";
        const string UndoName = "Place waterfalls";

        const string Boulder = "Assets/Prefabs/Vegetation/Jungle/JungleBoulder.prefab";
        const string RockCluster = "Assets/Prefabs/Vegetation/Jungle/JungleRockCluster.prefab";
        const string MossSlab = "Assets/Prefabs/Props/Nature/JungleMossSlab.prefab";
        const string RiverStones = "Assets/Prefabs/Props/Nature/JungleRiverStones.prefab";
        const string StrataRock = "Assets/Prefabs/Props/Nature/JungleStrataRock.prefab";
        const string FernTall = "Assets/Prefabs/Vegetation/Jungle/JungleFernTall.prefab";
        const string FernLow = "Assets/Prefabs/Vegetation/Jungle/JungleFernLow.prefab";
        const string Gunnera = "Assets/Prefabs/Vegetation/Jungle/JungleGunnera.prefab";
        const string TreeFern = "Assets/Prefabs/Vegetation/Jungle/JungleTreeFern.prefab";

        public static Transform EnsureRoot()
        {
            GameObject root = GameObject.Find("/" + RootName);
            if (root == null)
            {
                root = new GameObject(RootName);
                Undo.RegisterCreatedObjectUndo(root, UndoName);
            }
            return root.transform;
        }

        public static GameObject Build(WaterfallSite site, Transform root, SceneTerrainHeightField field, float waterLevel,
                                       ProtectedAreaMap protectedMap, System.Random rng)
        {
            var group = new GameObject(site.Name);
            Undo.RegisterCreatedObjectUndo(group, UndoName);
            group.transform.SetParent(root, false);
            group.transform.position = site.PoolCenter;

            // lip after the notch was carved
            site.Lip = new Vector3(site.Lip.x, field.Height(site.Lip.x, site.Lip.z), site.Lip.z);

            // ---- the fall itself
            Vector3 impact;
            float bottomWidth;
            CreateFall(site, group.transform, field, waterLevel, rng, out impact, out bottomWidth);

            // ---- dressing
            var rocks = Child(group.transform, "Rocks");
            var plants = Child(group.transform, "Plants");
            var rapids = Child(group.transform, "Rapids");
            int rockCount = PlacePoolRocks(site, impact, rocks, field, waterLevel, rng);
            rockCount += PlaceOutflow(site, rocks, rapids, field, waterLevel, rng);
            // foam lines streaming out of the impact across the pool (turbulence)
            int lines = site.Big ? 7 : 3;
            for (int i = 0; i < lines; i++)
            {
                float angle = Mathf.Lerp(-75f, 75f, (i + (float)rng.NextDouble() * 0.6f) / lines);
                Vector3 d = Quaternion.Euler(0f, angle, 0f) * site.Dir;
                float size = (site.Big ? 3.5f : 1.5f) * (0.7f + 0.6f * (float)rng.NextDouble());
                RapidsPlacer.SpawnFoam(rapids, impact + d * (bottomWidth * 0.35f + size), d, size, false, waterLevel);
            }
            int plantCount = PlacePlants(site, plants, field, waterLevel, protectedMap, rng);
            AddRapidsAudio(group.transform, site);

            RecordInstanceChanges(group);
            var info = group.AddComponent<WaterfallInfo>();
            info.drop = site.Lip.y - waterLevel;
            info.width = site.Width;
            info.big = site.Big;
            info.lip = site.Lip;
            info.rocks = rockCount;
            info.plants = plantCount;
            return group;
        }

        /// <summary>Waterfall prefab instance: sheet + wet-rock meshes (saved as assets), particles sized to the fall.</summary>
        static GameObject CreateFall(WaterfallSite site, Transform group, IWorldHeightField field, float waterLevel,
                                     System.Random rng, out Vector3 impact, out float bottomWidth)
        {
            var prefab = WaterfallAssets.Prefab(false);
            var fall = (GameObject)PrefabUtility.InstantiatePrefab(prefab, group.gameObject.scene);
            Undo.RegisterCreatedObjectUndo(fall, UndoName);
            fall.transform.SetParent(group, false);
            fall.name = "Fall";
            Quaternion yaw = Quaternion.LookRotation(site.Dir, Vector3.up);
            // provisional transform to build the mesh, then moved to the impact point
            fall.transform.SetPositionAndRotation(site.PoolCenter, yaw);

            List<WaterfallSheetMesh.Strip> strips = WaterfallSheetMesh.StripsFor(site, rng);
            WaterfallSheetMesh.Result sheet = WaterfallSheetMesh.Build(site, strips, field, waterLevel, fall.transform);
            impact = sheet.Impact;
            Vector3 shift = fall.transform.InverseTransformVector(impact - fall.transform.position);
            OffsetMesh(sheet.Mesh, -shift);
            fall.transform.position = impact;
            Mesh meshAsset = SaveMesh(sheet.Mesh, site.Name + "_Sheet");
            fall.transform.Find(WaterfallAssets.SheetChild).GetComponent<MeshFilter>().sharedMesh = meshAsset;

            // wet dark rock (and moss fringe) behind the water
            Transform wet = fall.transform.Find(WaterfallAssets.WetChild);
            if (wet != null)
            {
                WaterfallSheetMesh.Result wetMesh = WaterfallSheetMesh.Build(site, WaterfallSheetMesh.WetStrips(strips), field,
                                                                             waterLevel, fall.transform, true);
                wet.GetComponent<MeshFilter>().sharedMesh = SaveMesh(wetMesh.Mesh, site.Name + "_WetRock");
            }

            bottomWidth = 0f;
            foreach (WaterfallSheetMesh.Strip s in strips) bottomWidth = Mathf.Max(bottomWidth, s.Width * (1f + s.Flare));
            WaterfallParticles.Configure(fall.transform, bottomWidth, site.Lip.y - waterLevel,
                                         fall.transform.InverseTransformPoint(site.Lip), site.Big);
            WaterFxCuller culler = fall.GetComponent<WaterFxCuller>();
            if (culler != null) culler.cullDistance = 150f;
            Transform roar = fall.transform.Find(WaterfallAssets.RoarChild);
            if (roar != null) WaterfallAssets.ConfigureRoar(roar.GetComponent<AudioSource>(), site.Big);
            return fall;
        }

        /// <summary>
        /// Rebuilds only the "Fall" of every placed waterfall (sheet, wet rock, particles) with the current
        /// code / prefab, keeping sites, terrain, rocks and plants. No terrain edit, no terrain Undo.
        /// </summary>
        public static int RebuildFalls(float waterLevel)
        {
            GameObject root = GameObject.Find("/" + RootName);
            if (root == null) return 0;
            IWorldHeightField field = SceneTerrainHeightField.FromOpenScene();
            int count = 0;
            foreach (Transform group in root.transform)
            {
                WaterfallInfo info = group.GetComponent<WaterfallInfo>();
                Transform old = group.Find("Fall");
                if (info == null || old == null) continue;
                var site = new WaterfallSite
                {
                    Name = group.name, Big = info.big, Lip = info.lip, Width = info.width,
                    Dir = old.forward, PoolCenter = group.position,
                };
                Undo.DestroyObjectImmediate(old.gameObject);
                Vector3 impact;
                float bottomWidth;
                GameObject fall = CreateFall(site, group, field, waterLevel, new System.Random(group.name.GetHashCode()),
                                             out impact, out bottomWidth);
                fall.transform.SetSiblingIndex(0);
                AddRapidsAudio(group, site);
                RecordInstanceChanges(group.gameObject);
                count++;
            }
            return count;
        }

        /// <summary>
        /// Re-applies the current audio settings (clip, range, rolloff) to the Waterfall prefab's
        /// roar and to every placed waterfall (roar + outflow rapids), without touching meshes,
        /// particles or terrain. Returns a summary line.
        /// </summary>
        public static string ReapplyAudio()
        {
            int prefabs = 0, roars = 0, rapids = 0;

            GameObject contents = PrefabUtility.LoadPrefabContents(WaterfallAssets.PrefabPath);
            try
            {
                Transform roar = contents.transform.Find(WaterfallAssets.RoarChild);
                AudioSource source = roar != null ? roar.GetComponent<AudioSource>() : null;
                if (source != null)
                {
                    WaterfallAssets.ConfigureRoar(source, true);
                    PrefabUtility.SaveAsPrefabAsset(contents, WaterfallAssets.PrefabPath);
                    prefabs++;
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }

            foreach (WaterfallInfo info in Object.FindObjectsByType<WaterfallInfo>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                Transform group = info.transform;
                Transform fall = group.Find("Fall");
                Transform roar = fall != null ? fall.Find(WaterfallAssets.RoarChild) : null;
                AudioSource roarSource = roar != null ? roar.GetComponent<AudioSource>() : null;
                if (roarSource != null)
                {
                    Undo.RecordObject(roarSource, UndoName);
                    WaterfallAssets.ConfigureRoar(roarSource, info.big);
                    roars++;
                }
                Transform rapidsAudio = group.Find("Rapids/RapidsAudio");
                AudioSource rapidsSource = rapidsAudio != null ? rapidsAudio.GetComponent<AudioSource>() : null;
                if (rapidsSource != null)
                {
                    Undo.RecordObject(rapidsSource, UndoName);
                    WaterfallAssets.ConfigureRapidsAudio(rapidsSource);
                    rapids++;
                }
                RecordInstanceChanges(group.gameObject);
            }
            return string.Format("[Water] Audio re-applied: prefab {0}, {1} roar(s), {2} rapids source(s). Save the scene.",
                                 prefabs, roars, rapids);
        }

        /// <summary>One quiet, low-passed water sound on the outflow rapids, a little downstream of the pool.</summary>
        static void AddRapidsAudio(Transform group, WaterfallSite site)
        {
            Transform rapids = group.Find("Rapids");
            if (rapids == null) return;
            Transform old = rapids.Find("RapidsAudio");
            if (old != null) Undo.DestroyObjectImmediate(old.gameObject);
            var go = new GameObject("RapidsAudio");
            Undo.RegisterCreatedObjectUndo(go, UndoName);
            go.transform.SetParent(rapids, false);
            go.transform.position = site.PoolCenter + site.Dir * (site.Big ? 22f : 10f) + Vector3.up * 0.5f;
            WaterfallAssets.ConfigureRapidsAudio(go.AddComponent<AudioSource>());
        }

        /// <summary>Changes made by script on prefab instances must be recorded as overrides, or they are lost on save.</summary>
        static void RecordInstanceChanges(GameObject group)
        {
            foreach (Component c in group.GetComponentsInChildren<Component>(true))
                if (c != null && PrefabUtility.IsPartOfPrefabInstance(c))
                    PrefabUtility.RecordPrefabInstancePropertyModifications(c);
        }

        static Transform Child(Transform parent, string name)
        {
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, UndoName);
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        static void OffsetMesh(Mesh mesh, Vector3 offset)
        {
            Vector3[] v = mesh.vertices;
            for (int i = 0; i < v.Length; i++) v[i] += offset;
            mesh.vertices = v;
            mesh.RecalculateBounds();
        }

        static Mesh SaveMesh(Mesh mesh, string name)
        {
            WaterfallAssets.EnsureFolder(WaterfallAssets.MeshFolder);
            string path = WaterfallAssets.MeshFolder + "/" + name + ".asset";
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing != null)
            {
                // Rewrite through the Mesh API, not EditorUtility.CopySerialized: CopySerialized
                // swaps the serialized data but renderers keep drawing the old GPU buffers.
                existing.Clear();
                existing.indexFormat = mesh.indexFormat;
                existing.SetVertices(mesh.vertices);
                existing.SetNormals(mesh.normals);
                var uv = new List<Vector4>();
                for (int channel = 0; channel < 2; channel++)
                {
                    mesh.GetUVs(channel, uv);
                    if (uv.Count > 0) existing.SetUVs(channel, uv);
                }
                if (mesh.colors.Length > 0) existing.SetColors(mesh.colors);
                existing.SetTriangles(mesh.triangles, 0);
                existing.RecalculateBounds();
                existing.UploadMeshData(false);
                Object.DestroyImmediate(mesh);
                EditorUtility.SetDirty(existing);
                return existing;
            }
            AssetDatabase.CreateAsset(mesh, path);
            return mesh;
        }

        // ------------------------------------------------------------------ rocks

        static int PlacePoolRocks(WaterfallSite site, Vector3 impact, Transform parent, IWorldHeightField field,
                                  float waterLevel, System.Random rng)
        {
            int count = site.Big ? 8 : 3;
            int placed = 0;
            for (int attempt = 0; attempt < count * 6 && placed < count; attempt++)
            {
                float angle = (float)(rng.NextDouble() * 220.0 - 110.0);
                float radius = site.PoolRadius * (0.55f + (float)rng.NextDouble() * 0.6f);
                Vector3 dir = Quaternion.Euler(0f, angle, 0f) * site.Dir;
                Vector3 p = site.PoolCenter + dir * radius;
                if (Flat(p - impact).magnitude < (site.Big ? 6f : 2.5f)) continue;
                string path = site.Big && rng.NextDouble() < 0.3 ? RockCluster : rng.NextDouble() < 0.2 ? StrataRock : Boulder;
                if (SpawnRock(path, p, parent, field, waterLevel, rng, site.Big ? 1.2f : 0.8f) != null) placed++;
            }
            // a few slabs on the banks
            for (int i = 0; i < (site.Big ? 3 : 1); i++)
            {
                float angle = (float)(rng.NextDouble() * 200.0 - 100.0);
                Vector3 p = site.PoolCenter + Quaternion.Euler(0f, angle, 0f) * site.Dir * (site.PoolRadius + 1.5f);
                if (SpawnRock(MossSlab, p, parent, field, waterLevel, rng, 1f) != null) placed++;
            }
            return placed;
        }

        static int PlaceOutflow(WaterfallSite site, Transform rocks, Transform rapids, IWorldHeightField field,
                                float waterLevel, System.Random rng)
        {
            int placed = 0;
            List<Vector3> pts = site.Outflow;
            float spacing = site.Big ? 7f : 5f, travelled = 0f;
            for (int i = 1; i < pts.Count; i++)
            {
                Vector3 a = pts[i - 1], b = pts[i];
                travelled += Vector3.Distance(a, b);
                if (travelled < spacing) continue;
                travelled = 0f;
                Vector3 flow = Flat(b - a).normalized;
                Vector3 side = new Vector3(-flow.z, 0f, flow.x) * (rng.NextDouble() < 0.5 ? -1f : 1f);
                float half = site.Big ? 4.5f : 2f;
                Vector3 p = b + side * half * (0.3f + 0.6f * (float)rng.NextDouble());
                string path = rng.NextDouble() < 0.4 ? RiverStones : Boulder;
                GameObject rock = SpawnRock(path, p, rocks, field, waterLevel, rng, site.Big ? 1f : 0.7f);
                if (rock == null) continue;
                placed++;
                Bounds bounds;
                float size = ScenePlacement.TryGetBounds(rock, out bounds) ? Mathf.Max(bounds.size.x, bounds.size.z) : 2f;
                RapidsPlacer.SpawnFoam(rapids, rock.transform.position, flow, size, rng.NextDouble() < 0.5, waterLevel);
            }
            // foam where the pool spills into the outflow
            if (pts.Count > 1)
            {
                Vector3 flow0 = Flat(pts[Mathf.Min(3, pts.Count - 1)] - pts[0]).normalized;
                if (flow0.sqrMagnitude > 0.5f)
                    RapidsPlacer.SpawnFoam(rapids, site.PoolCenter + flow0 * site.PoolRadius, flow0, site.Big ? 7f : 3f, false, waterLevel);
            }
            return placed;
        }

        /// <summary>
        /// A mossy rock sitting on the bed: big enough to break the surface
        /// (top 0.2 - 1.2 m above the water), wet moss materials.
        /// </summary>
        static GameObject SpawnRock(string path, Vector3 p, Transform parent, IWorldHeightField field, float waterLevel,
                                    System.Random rng, float sizeBias)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null) return null;
            float ground = field.Height(p.x, p.z);
            if (ground > waterLevel + 3f) return null;

            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent.gameObject.scene);
            Undo.RegisterCreatedObjectUndo(go, UndoName);
            go.transform.SetParent(parent, false);
            go.transform.rotation = Quaternion.Euler((float)rng.NextDouble() * 16f - 8f, (float)rng.NextDouble() * 360f,
                                                     (float)rng.NextDouble() * 16f - 8f);
            go.transform.position = new Vector3(p.x, ground, p.z);
            Bounds b;
            if (!ScenePlacement.TryGetBounds(go, out b)) return go;

            float height = Mathf.Max(b.size.y, 0.3f);
            float wantedTop = waterLevel + 0.2f + (float)rng.NextDouble() * 1.0f * sizeBias;
            float sink = height * 0.25f;
            float scale = Mathf.Clamp((wantedTop - ground + sink) / height, 0.7f, 3.2f * sizeBias + 0.3f);
            go.transform.localScale = prefab.transform.localScale * scale;
            ScenePlacement.RestOnGround(go, field, height * scale * 0.25f);
            WaterfallAssets.ApplyMoss(go);
            return go;
        }

        // ------------------------------------------------------------------ plants

        static int PlacePlants(WaterfallSite site, Transform parent, IWorldHeightField field, float waterLevel,
                               ProtectedAreaMap protectedMap, System.Random rng)
        {
            int ferns = site.Big ? 26 : 12, gunneras = site.Big ? 8 : 3, treeFerns = site.Big ? 4 : 1;
            int placed = 0;
            // around the pool / on the banks (cliff feet often plunge straight into the lake: wide ring)
            placed += Scatter(FernTall, ferns / 3, site, false, parent, field, waterLevel, protectedMap, rng, 0.8f, 1.4f, 0f, 45f);
            placed += Scatter(FernLow, ferns / 3, site, false, parent, field, waterLevel, protectedMap, rng, 0.8f, 1.5f, 0f, 40f);
            placed += Scatter(Gunnera, gunneras, site, false, parent, field, waterLevel, protectedMap, rng, 0.8f, 1.5f, 0f, 40f);
            placed += Scatter(TreeFern, treeFerns, site, false, parent, field, waterLevel, protectedMap, rng, 0.7f, 1.1f, 4f, 50f);
            // along the stream on top of the cliff, framing the lip
            placed += Scatter(FernTall, ferns - 2 * (ferns / 3), site, true, parent, field, waterLevel, protectedMap, rng, 0.8f, 1.3f, 2f, 16f);
            placed += Scatter(Gunnera, Mathf.Max(1, gunneras / 2), site, true, parent, field, waterLevel, protectedMap, rng, 0.7f, 1.2f, 3f, 16f);
            return placed;
        }

        static int Scatter(string path, int count, WaterfallSite site, bool aroundLip, Transform parent, IWorldHeightField field,
                           float waterLevel, ProtectedAreaMap protectedMap, System.Random rng,
                           float minScale, float maxScale, float minRing, float maxRing)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null) return 0;
            int placed = 0;
            for (int attempt = 0; attempt < count * 12 && placed < count; attempt++)
            {
                Vector3 c;
                float baseRadius;
                if (aroundLip) { c = site.Lip - site.Dir * 4f; baseRadius = 0f; }
                else if (rng.NextDouble() < 0.75 || site.Outflow.Count < 3) { c = site.PoolCenter; baseRadius = site.PoolRadius; }
                else { c = site.Outflow[rng.Next(1, site.Outflow.Count)]; baseRadius = site.Big ? 5f : 2.5f; }
                float angle = (float)rng.NextDouble() * 360f;
                float r = baseRadius + minRing + (float)rng.NextDouble() * (maxRing - minRing);
                Vector3 p = c + Quaternion.Euler(0f, angle, 0f) * Vector3.forward * r;
                float h = field.Height(p.x, p.z);
                if (h < waterLevel + 0.25f) continue;
                if (aroundLip ? Mathf.Abs(h - site.Lip.y) > 8f : h > waterLevel + 30f) continue;
                if (field.Steepness(p.x, p.z) > 40f) continue;
                if (protectedMap.DistanceAt(p.x, p.z) < 3f) continue;
                // not inside the falling water
                Vector3 toLip = p - site.Lip;
                if (aroundLip && Vector3.Dot(new Vector3(toLip.x, 0f, toLip.z), site.Dir) > -1f
                    && Mathf.Abs(Vector3.Dot(toLip, site.Side)) < site.Width * 0.6f) continue;

                var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent.gameObject.scene);
                Undo.RegisterCreatedObjectUndo(go, UndoName);
                go.transform.SetParent(parent, false);
                float scale = Mathf.Lerp(minScale, maxScale, (float)rng.NextDouble());
                go.transform.localScale = prefab.transform.localScale * scale;
                go.transform.SetPositionAndRotation(new Vector3(p.x, h, p.z), Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f));
                ScenePlacement.RestOnGround(go, field, 0.08f);
                placed++;
            }
            return placed;
        }

        static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);
    }
}
