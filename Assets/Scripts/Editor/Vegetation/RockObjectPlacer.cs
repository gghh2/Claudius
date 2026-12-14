using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Claudius.EditorTools.Vegetation
{
    /// <summary>
    /// Les arbres de terrain ne tournent qu'autour de Y : un rocher reste « debout » sur une pente.
    /// Cette passe convertit les instances des entrées rocheuses (éboulis, affleurements, rives,
    /// galets) en GameObjects de scène posés selon la normale du terrain, avec une inclinaison
    /// aléatoire et un enfoncement qui croît avec la pente. Ils sont rangés sous
    /// « VegetationRocks/&lt;tuile&gt; » ; « Clear » les supprime. La scène est marquée modifiée
    /// (l'outil ne la sauvegarde jamais). Les prefabs gardent leurs colliders et leur LODGroup
    /// (cross-fade), et leurs matériaux d'origine : un autre shader peut les remplacer librement.
    /// </summary>
    public static class RockObjectPlacer
    {
        public const string RootName = "VegetationRocks";

        /// <summary>Retire du terrain les instances rocheuses et les recrée en objets. Retourne le nombre d'objets.</summary>
        public static int Convert(VegetationScatterProfile profile, Terrain terrain, Dictionary<VegetationEntry, int> treeIndex, int salt, float waterLevel)
        {
            var rockIndices = new HashSet<int>();
            var cliffIndices = new HashSet<int>();
            foreach (var e in profile.entries)
                // Les galets rattachés aux rochers (attachTo) restent des arbres de terrain : trop petits
                // pour que l'orientation se voie, et ils doubleraient le nombre d'objets.
                if (e.IsValid && e.kind == VegetationKind.Tree && e.IsSceneObject && treeIndex.TryGetValue(e, out int idx))
                {
                    rockIndices.Add(idx);
                    if (e.role == EcologicalRole.Cliff) cliffIndices.Add(idx);
                }
            if (rockIndices.Count == 0) return 0;

            var data = terrain.terrainData;
            var protos = data.treePrototypes;
            var kept = new List<TreeInstance>();
            var rocks = new List<TreeInstance>();
            foreach (var inst in data.treeInstances)
                (rockIndices.Contains(inst.prototypeIndex) ? rocks : kept).Add(inst);
            if (rocks.Count == 0) return 0;
            data.SetTreeInstances(kept.ToArray(), false);

            var parent = TileRoot(terrain, true);
            Vector3 origin = terrain.GetPosition();
            Vector3 size = data.size;
            var rng = new System.Random(unchecked(profile.seed * 92821 + salt * 68917));
            var heights = new Dictionary<GameObject, float>();

            foreach (var inst in rocks)
            {
                var prefab = protos[inst.prototypeIndex].prefab;
                if (prefab == null) continue;
                var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
                if (cliffIndices.Contains(inst.prototypeIndex))
                {
                    PlaceCliff(go, prefab, inst, terrain, rng);
                    continue;
                }

                Vector3 normal = data.GetInterpolatedNormal(inst.position.x, inst.position.z);
                float slope = Vector3.Angle(Vector3.up, normal);
                // Posé sur la pente (pas tout à fait, comme un bloc calé), plus un léger désordre.
                Quaternion align = Quaternion.FromToRotation(Vector3.up, Vector3.Slerp(Vector3.up, normal, 0.85f));
                Quaternion jitter = Quaternion.Euler(Range(rng, -9f, 9f), 0f, Range(rng, -9f, 9f));
                Quaternion yaw = Quaternion.AngleAxis(inst.rotation * Mathf.Rad2Deg, Vector3.up);
                go.transform.rotation = align * jitter * yaw;
                go.transform.localScale = new Vector3(inst.widthScale, inst.heightScale, inst.widthScale);

                if (!heights.TryGetValue(prefab, out float h)) heights[prefab] = h = PrefabHeight(prefab);
                // Enfoncement : un rocher sur une pente est en partie enterré côté amont.
                float sink = h * inst.heightScale * (0.06f + 0.3f * Mathf.Sin(slope * Mathf.Deg2Rad));
                Vector3 world = new Vector3(origin.x + inst.position.x * size.x, 0f, origin.z + inst.position.z * size.z);
                float ground = terrain.SampleHeight(world) + origin.y;
                // L'enfoncement ne fait jamais passer le pied sous la ligne d'eau (rives : y >= eau - 0,1).
                world.y = Mathf.Max(ground - sink, Mathf.Min(ground, waterLevel - VegetationPlacementContext.ShoreMinHeightBelowWater));
                go.transform.position = world;
            }

            EditorSceneManager.MarkSceneDirty(terrain.gameObject.scene);
            return rocks.Count;
        }

        /// <summary>
        /// Pan de falaise : quasi debout, face (axe Z local) tournée vers la vallée, sommet un peu
        /// couché vers l'amont, enfoncé dans la pente. Sur une pente moyenne, la pièce descend
        /// jusqu'à ce que tout son bord inférieur soit sous le terrain. Sur une paroi quasi
        /// verticale, ce critère l'enverrait au pied du mur : elle reste alors centrée sur le point
        /// de la paroi (≈ 60 % sous la hauteur du point) et enfoncée de la moitié de son épaisseur :
        /// seul un contrefort affleure.
        /// </summary>
        private static void PlaceCliff(GameObject go, GameObject prefab, TreeInstance inst, Terrain terrain, System.Random rng)
        {
            var data = terrain.terrainData;
            Vector3 origin = terrain.GetPosition();
            Vector3 size = data.size;
            Vector3 normal = data.GetInterpolatedNormal(inst.position.x, inst.position.z);
            float slope = Vector3.Angle(Vector3.up, normal);
            Vector3 downhill = new Vector3(normal.x, 0f, normal.z);
            downhill = downhill.sqrMagnitude > 1e-4f ? downhill.normalized : Vector3.forward;
            // Les pièces sont rocheuses sur toutes leurs faces : retournement libre, léger désaxage.
            Vector3 forward = Quaternion.AngleAxis(Range(rng, -25f, 25f) + (rng.NextDouble() < 0.5 ? 180f : 0f), Vector3.up) * downhill;
            Vector3 right = Vector3.Cross(Vector3.up, forward);
            // Couché vers l'amont (= -downhill) : signe selon le retournement.
            float lean = (90f - slope) * Range(rng, 0.25f, 0.5f) + Range(rng, -4f, 4f);
            float side = Vector3.Dot(forward, downhill) >= 0f ? -1f : 1f;
            Quaternion rotation = Quaternion.AngleAxis(side * lean, right) * Quaternion.LookRotation(forward, Vector3.up)
                                  // Rotation libre autour de la normale de la face : un même bloc ne se répète pas.
                                  * Quaternion.AngleAxis(Range(rng, -180f, 180f), Vector3.forward);
            go.transform.rotation = rotation;
            go.transform.localScale = new Vector3(inst.widthScale, inst.heightScale, inst.widthScale);

            // Bord inférieur de la pièce (coins + milieux) : tous enterrés d'au moins « bury ».
            Bounds b = LocalBounds(prefab);
            Vector3 s = go.transform.localScale;
            Vector3 centre = new Vector3(origin.x + inst.position.x * size.x, 0f, origin.z + inst.position.z * size.z);
            float bury = 0.6f + 0.08f * b.size.y * inst.heightScale;
            float y = float.MaxValue;
            for (int ix = -1; ix <= 1; ix++)
                for (int iz = -1; iz <= 1; iz++)
                {
                    Vector3 local = new Vector3(b.center.x + ix * b.extents.x, b.min.y, b.center.z + iz * b.extents.z);
                    Vector3 offset = rotation * Vector3.Scale(local, s);
                    float ground = terrain.SampleHeight(centre + new Vector3(offset.x, 0f, offset.z)) + origin.y;
                    y = Mathf.Min(y, ground - offset.y - bury);
                }
            float groundCentre = terrain.SampleHeight(centre) + origin.y;
            float yMid = groundCentre - (b.min.y + 0.62f * b.size.y) * s.y;
            centre.y = Mathf.Max(y, yMid);
            go.transform.position = centre;
            // Sur une paroi raide, la pièce finit souvent noyée dans la pente (la hauteur du sol
            // monte vite vers l'amont) : on la ressort vers l'aval jusqu'à ce qu'une bonne part
            // de son volume dépasse, comme un contrefort.
            ExposeOnFace(go, terrain, downhill);
        }

        /// <summary>
        /// Part (0..1) de la pièce enterrée, mesurée sur les sommets de ses maillages (LOD0) et non
        /// sur sa boîte englobante : un rocher irrégulier peut remplir à moitié sa boîte sous le sol
        /// tout en ne touchant pas la paroi (pièces « flottantes » du 2026-12-13).
        /// </summary>
        public static float ExposedFraction(GameObject go, Terrain terrain)
        {
            var points = WorldMeshPoints(go);
            if (points.Count == 0) return 1f;
            int above = 0;
            foreach (var w in points)
                if (w.y > GroundHeight(w, terrain)) above++;
            return (float)above / points.Count;
        }

        /// <summary>Écart (m) entre le point le plus bas de la pièce, relatif au sol, et le sol : négatif = enterré.</summary>
        public static float LowestClearance(GameObject go, Terrain terrain)
        {
            float best = float.MaxValue;
            foreach (var w in WorldMeshPoints(go))
                best = Mathf.Min(best, w.y - GroundHeight(w, terrain));
            return best;
        }

        /// <summary>
        /// Part (0..1) de l'emprise de la pièce sous laquelle il y a du vide : la grille 6×6 de son
        /// emprise au sol, une case compte quand aucun sommet de la colonne n'est à moins de 0,5 m
        /// au-dessus du terrain. Sur une paroi raide, une pièce peut être à moitié enterrée
        /// côté amont et pourtant surplomber la pente côté aval : c'est ce qui la fait « flotter ».
        /// </summary>
        public static float OverhangFraction(GameObject go, Terrain terrain)
        {
            var pts = WorldMeshPoints(go);
            if (pts.Count == 0) return 0f;
            float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
            foreach (var p in pts)
            {
                minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x);
                minZ = Mathf.Min(minZ, p.z); maxZ = Mathf.Max(maxZ, p.z);
            }
            const int N = 6;
            float sx = (maxX - minX + 1e-3f) / N, sz = (maxZ - minZ + 1e-3f) / N;
            // Par colonne : la plus petite hauteur au-dessus du sol (mesurée sous chaque sommet).
            var low = new float[N * N];
            for (int i = 0; i < low.Length; i++) low[i] = float.MaxValue;
            foreach (var p in pts)
            {
                int i = Mathf.Min(N - 1, (int)((p.x - minX) / sx)) * N + Mathf.Min(N - 1, (int)((p.z - minZ) / sz));
                low[i] = Mathf.Min(low[i], p.y - GroundHeight(p, terrain));
            }
            int cells = 0, air = 0;
            foreach (float clearance in low)
            {
                if (clearance == float.MaxValue) continue;
                cells++;
                if (clearance > 0.5f) air++;
            }
            return cells > 0 ? (float)air / cells : 0f;
        }

        /// <summary>
        /// Déplace la pièce le long de l'aval (horizontal) : ressortie tant que moins de 25 % émerge,
        /// rentrée dans la pente tant qu'elle surplombe le vide (> 25 % de l'emprise) ou émerge à plus
        /// de 45 %, sans jamais rester sous 25 % émergé.
        /// </summary>
        public static void ExposeOnFace(GameObject go, Terrain terrain, Vector3 downhill)
        {
            Transform t = go.transform;
            float step = Mathf.Max(0.2f, 0.03f * WorldSize(go));
            bool pulledIn = false;
            for (int i = 0; i < 80; i++)
            {
                float f = ExposedFraction(go, terrain);
                if (f < 0.25f)
                {
                    // Rentrée trop loin en chassant le surplomb : un pas de retour, puis on garde.
                    t.position += downhill * step;
                    if (pulledIn) break;
                    continue;
                }
                if (f <= 0.45f && OverhangFraction(go, terrain) <= 0.25f) break;
                t.position -= downhill * step;
                pulledIn = true;
            }
        }

        /// <summary>Hauteur du sol sous un point : le terrain qui contient le point, sinon celui donné.</summary>
        public static float GroundHeight(Vector3 w, Terrain fallback)
        {
            foreach (var t in Terrain.activeTerrains)
            {
                Vector3 o = t.GetPosition(), size = t.terrainData.size;
                if (w.x >= o.x && w.x <= o.x + size.x && w.z >= o.z && w.z <= o.z + size.z)
                    return t.SampleHeight(w) + o.y;
            }
            return fallback.SampleHeight(w) + fallback.GetPosition().y;
        }

        static readonly Dictionary<Mesh, Vector3[]> SampledVertices = new Dictionary<Mesh, Vector3[]>();

        /// <summary>Sommets (≤ 256 par maillage) des maillages LOD0 de la pièce, en coordonnées monde.</summary>
        public static List<Vector3> WorldMeshPoints(GameObject go)
        {
            var result = new List<Vector3>();
            foreach (var mf in Lod0MeshFilters(go))
            {
                Mesh mesh = mf.sharedMesh;
                if (mesh == null) continue;
                if (!SampledVertices.TryGetValue(mesh, out var local))
                {
                    // Dans l'éditeur, les sommets restent lisibles même sans « Read/Write » (outil d'édition seulement).
                    var all = mesh.vertices;
                    if (all == null || all.Length == 0) all = CornerPoints(mesh.bounds);
                    int stride = Mathf.Max(1, all.Length / 256);
                    var picked = new List<Vector3>();
                    for (int i = 0; i < all.Length; i += stride) picked.Add(all[i]);
                    SampledVertices[mesh] = local = picked.ToArray();
                }
                Matrix4x4 m = mf.transform.localToWorldMatrix;
                foreach (var v in local) result.Add(m.MultiplyPoint3x4(v));
            }
            return result;
        }

        static IEnumerable<MeshFilter> Lod0MeshFilters(GameObject go)
        {
            var lod = go.GetComponentInChildren<LODGroup>();
            if (lod != null)
            {
                var lods = lod.GetLODs();
                if (lods.Length > 0)
                {
                    var list = new List<MeshFilter>();
                    foreach (var r in lods[0].renderers)
                        if (r != null && r.TryGetComponent<MeshFilter>(out var mf)) list.Add(mf);
                    if (list.Count > 0) return list;
                }
            }
            return go.GetComponentsInChildren<MeshFilter>();
        }

        static Vector3[] CornerPoints(Bounds b)
        {
            var pts = new List<Vector3>();
            for (int ix = -1; ix <= 1; ix++)
                for (int iy = -1; iy <= 1; iy++)
                    for (int iz = -1; iz <= 1; iz++)
                        pts.Add(b.center + Vector3.Scale(b.extents, new Vector3(ix, iy, iz)) * 0.9f);
            return pts.ToArray();
        }

        static float WorldSize(GameObject go)
        {
            bool any = false;
            var b = new Bounds();
            foreach (var r in go.GetComponentsInChildren<Renderer>())
            {
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            return any ? b.size.magnitude : 2f;
        }

        private static Bounds LocalBounds(GameObject prefab)
        {
            Matrix4x4 toRoot = prefab.transform.worldToLocalMatrix;
            bool any = false;
            var b = new Bounds();
            foreach (var mf in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                var mb = mf.sharedMesh.bounds;
                var m = toRoot * mf.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    var c = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = m.MultiplyPoint3x4(c);
                    if (!any) { b = new Bounds(p, Vector3.zero); any = true; } else b.Encapsulate(p);
                }
            }
            return any ? b : new Bounds(Vector3.up * 0.5f, Vector3.one);
        }

        public static void Clear(Terrain terrain)
        {
            var tile = TileRoot(terrain, false);
            if (tile == null) return;
            var scene = tile.gameObject.scene;
            Object.DestroyImmediate(tile.gameObject);
            var root = GameObject.Find("/" + RootName);
            if (root != null && root.transform.childCount == 0) Object.DestroyImmediate(root);
            EditorSceneManager.MarkSceneDirty(scene);
        }

        private static Transform TileRoot(Terrain terrain, bool create)
        {
            var root = GameObject.Find("/" + RootName);
            if (root == null)
            {
                if (!create) return null;
                root = new GameObject(RootName);
                SceneManagerMove(root, terrain);
            }
            var tile = root.transform.Find(terrain.name);
            if (tile == null && create)
            {
                tile = new GameObject(terrain.name).transform;
                tile.SetParent(root.transform, false);
            }
            return tile;
        }

        private static void SceneManagerMove(GameObject go, Terrain terrain)
        {
            if (go.scene != terrain.gameObject.scene)
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, terrain.gameObject.scene);
        }

        private static float PrefabHeight(GameObject prefab)
        {
            var mf = prefab.GetComponentInChildren<MeshFilter>();
            return mf != null && mf.sharedMesh != null ? mf.sharedMesh.bounds.size.y : 1f;
        }

        private static float Range(System.Random rng, float a, float b) => a + (float)rng.NextDouble() * (b - a);
    }
}
