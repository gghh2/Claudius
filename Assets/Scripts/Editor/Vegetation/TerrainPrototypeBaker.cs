using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Claudius.EditorTools.Vegetation
{
    /// <summary>
    /// Fabrique, si besoin, une version « terrain-ready » d'un prefab : un seul mesh à la
    /// racine (meshes enfants fusionnés, LOD0 si LODGroup), pied posé à y=0 (option
    /// d'enfoncement), et un collider racine selon colliderMode (capsule si l'entrée bloque,
    /// boîte ajustée pour les rochers assez grands).
    /// Les prefabs sources (Asset Store, Blender) ne sont jamais modifiés.
    /// Le GUID des assets générés est conservé entre deux bakes (références terrain stables).
    /// </summary>
    public static class TerrainPrototypeBaker
    {
        private const string Suffix = "_TR";
        // Hauteur relative à l'écran sous laquelle une instance n'est plus dessinée.
        private const float CullScreenHeight = 0.012f;
        /// <summary>Taille (m) de la plus petite instance sous laquelle un rocher RockBox reste sans collider.</summary>
        public const float RockMinSize = 0.6f;
        /// <summary>Réduction horizontale de la boîte : un rocher arrondi ne remplit pas les coins de sa boîte.</summary>
        private const float RockBoxInset = 0.85f;

        /// <param name="materialFolder">Dossier des copies URP des matériaux de feuillage ; null = pas de conversion.</param>
        public static GameObject GetPrototype(VegetationEntry entry, string folder, string materialFolder)
        {
            if (entry.bakeMode == PrototypeBakeMode.Never) return entry.prefab;
            if (entry.bakeMode == PrototypeBakeMode.Auto && IsTerrainReady(entry, materialFolder != null)) return entry.prefab;
            return Bake(entry, folder, materialFolder);
        }

        /// <summary>Le prefab peut-il être utilisé tel quel par le terrain ?</summary>
        public static bool IsTerrainReady(VegetationEntry entry, bool convertFoliage)
        {
            var root = entry.prefab;
            if (entry.sinkFraction > 0f) return false;
            // Collider explicite : toujours fabriqué par l'outil (celui du prefab source n'est pas le bon).
            if (entry.colliderMode != PrototypeColliderMode.Auto) return false;

            var renderers = root.GetComponentsInChildren<Renderer>(true);
            if (convertFoliage)
                foreach (var r in renderers)
                    if (FoliageMaterialConverter.AnyNeedsConversion(r.sharedMaterials)) return false;
            bool rootMesh = root.GetComponent<MeshFilter>() != null && root.GetComponent<MeshRenderer>() != null;

            if (entry.kind == VegetationKind.Detail)
                return rootMesh && renderers.Length == 1;

            // Un arbre de terrain sans LODGroup est rendu en billboard au-delà de treeBillboardDistance
            // (taches bleu sombre sous URP, warning « Nature/Soft Occlusion ») : on exige un LODGroup.
            if (root.GetComponent<LODGroup>() == null) return false;

            var colliders = root.GetComponentsInChildren<Collider>(true);
            if (!entry.blocksMovement) return colliders.Length == 0;
            // Un seul collider, à la racine (Capsule de préférence ; les prefabs Jungle validés utilisent aussi MeshCollider).
            return colliders.Length == 1 && colliders[0].gameObject == root;
        }

        private static GameObject Bake(VegetationEntry entry, string folder, string materialFolder)
        {
            EnsureFolder(folder);
            string baseName = entry.prefab.name + Suffix;
            string meshPath = folder + "/" + baseName + "_Mesh.asset";
            string prefabPath = folder + "/" + baseName + ".prefab";

            Material[] materials;
            Mesh mesh = BuildCombinedMesh(entry.prefab, entry.sinkFraction, entry.kind == VegetationKind.Detail, out materials);
            if (mesh == null)
            {
                Debug.LogWarning("[Vegetation] Aucun mesh exploitable dans " + entry.prefab.name + " : prefab source utilisé tel quel.");
                return entry.prefab;
            }
            mesh.name = baseName + "_Mesh"; // = nom du fichier (évite le warning « Main Object Name »)
            if (materialFolder != null)
            {
                // Les détails (herbes) ne projettent pas d'ombre : coût prohibitif pour un tapis dense.
                bool castShadows = entry.kind == VegetationKind.Tree;
                for (int i = 0; i < materials.Length; i++)
                {
                    materials[i] = FoliageMaterialConverter.Convert(materials[i], materialFolder, castShadows, entry.kind == VegetationKind.Detail);
                    // Matériau déjà en FoliageURP (prefabs Blender) : copie « détail » avec fondu tramé, sans ombre.
                    if (entry.kind == VegetationKind.Detail)
                        materials[i] = FoliageMaterialConverter.DetailVariant(materials[i], materialFolder);
                }
            }

            var existingMesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
            if (existingMesh != null)
            {
                EditorUtility.CopySerialized(mesh, existingMesh);
                Object.DestroyImmediate(mesh);
                mesh = existingMesh;
                EditorUtility.SetDirty(mesh);
            }
            else
            {
                AssetDatabase.CreateAsset(mesh, meshPath);
            }

            var go = new GameObject(baseName);
            try
            {
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterials = materials;
                mr.shadowCastingMode = ShadowCastingMode.On;
                if (entry.kind == VegetationKind.Tree)
                {
                    // LOD unique : pas de billboard, et culling des petites instances lointaines.
                    var lod = go.AddComponent<LODGroup>();
                    lod.SetLODs(new[] { new LOD(CullScreenHeight, new Renderer[] { mr }) });
                    // Apparition / disparition en fondu tramé (shaders URP Lit et FoliageURP).
                    lod.fadeMode = LODFadeMode.CrossFade;
                    lod.animateCrossFading = true;
                    lod.RecalculateBounds();
                    // Imposteur octaédrique en dernier LOD s'il a été baké (Tools/Claudius/Rendering) ; sinon rien.
                    Claudius.EditorTools.Rendering.ImpostorLODWiring.AppendIfBaked(go, baseName);
                    AddCollider(go, mesh, entry);
                }
                return PrefabUtility.SaveAsPrefabAsset(go, prefabPath);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        private static void AddCollider(GameObject go, Mesh mesh, VegetationEntry entry)
        {
            switch (entry.colliderMode)
            {
                case PrototypeColliderMode.None:
                    return;
                case PrototypeColliderMode.Capsule:
                    AddCapsule(go, mesh.bounds, entry.colliderRadiusFactor);
                    return;
                case PrototypeColliderMode.RockBox:
                    Bounds b = mesh.bounds;
                    float smallest = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z)) * entry.minScale;
                    if (smallest < RockMinSize)
                    {
                        Debug.Log("[Vegetation] " + entry.prefab.name + " : plus petite instance " + smallest.ToString("F2") +
                                  " m < " + RockMinSize + " m, pas de collider (caillou enjambable).");
                        return;
                    }
                    // Le bas du mesh est enfoncé (sinkFraction) : la boîte part du sol (y = 0).
                    float bottom = Mathf.Max(0f, b.min.y), top = Mathf.Max(bottom + 0.1f, b.max.y);
                    var box = go.AddComponent<BoxCollider>();
                    box.center = new Vector3(b.center.x, (bottom + top) * 0.5f, b.center.z);
                    box.size = new Vector3(b.size.x * RockBoxInset, top - bottom, b.size.z * RockBoxInset);
                    return;
                default:
                    if (entry.blocksMovement) AddCapsule(go, mesh.bounds, entry.colliderRadiusFactor);
                    return;
            }
        }

        private static void AddCapsule(GameObject go, Bounds b, float radiusFactor)
        {
            var capsule = go.AddComponent<CapsuleCollider>();
            float top = Mathf.Max(0.1f, b.max.y);
            float radius = Mathf.Max(0.1f, Mathf.Min(b.extents.x, b.extents.z) * radiusFactor);
            capsule.radius = radius;
            capsule.height = top;
            capsule.direction = 1;
            // Capsule plus large que haute = sphère : on aligne son sommet sur celui du mesh.
            float centerY = top < radius * 2f ? top - radius : top * 0.5f;
            capsule.center = new Vector3(b.center.x, centerY, b.center.z);
        }

        /// <summary>
        /// Fusionne les meshes (LOD0, ou LOD1 pour un détail : un tapis de fougères à 1 600 triangles
        /// par plant coûterait trop cher) dans l'espace de la racine, un sous-mesh par matériau.
        /// </summary>
        private static Mesh BuildCombinedMesh(GameObject root, float sinkFraction, bool isDetail, out Material[] materials)
        {
            var renderers = CollectRenderers(root, isDetail ? 1 : 0);
            var byMaterial = new Dictionary<Material, List<CombineInstance>>();
            var order = new List<Material>();
            Matrix4x4 toRoot = Matrix4x4.Scale(root.transform.lossyScale) * root.transform.worldToLocalMatrix;
            int vertexCount = 0;

            foreach (var r in renderers)
            {
                var mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                var src = mf.sharedMesh;
                vertexCount += src.vertexCount;
                var shared = r.sharedMaterials;
                for (int s = 0; s < src.subMeshCount; s++)
                {
                    var mat = s < shared.Length ? shared[s] : (shared.Length > 0 ? shared[shared.Length - 1] : null);
                    if (mat == null) continue;
                    List<CombineInstance> list;
                    if (!byMaterial.TryGetValue(mat, out list)) { byMaterial[mat] = list = new List<CombineInstance>(); order.Add(mat); }
                    list.Add(new CombineInstance { mesh = src, subMeshIndex = s, transform = toRoot * r.transform.localToWorldMatrix });
                }
            }

            materials = order.ToArray();
            if (order.Count == 0) return null;

            var indexFormat = vertexCount > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            var parts = new List<CombineInstance>();
            var temp = new List<Mesh>();
            foreach (var mat in order)
            {
                var part = new Mesh { indexFormat = indexFormat };
                part.CombineMeshes(byMaterial[mat].ToArray(), true, true);
                temp.Add(part);
                parts.Add(new CombineInstance { mesh = part, transform = Matrix4x4.identity });
            }

            var combined = new Mesh { indexFormat = indexFormat };
            combined.CombineMeshes(parts.ToArray(), false, true);
            foreach (var m in temp) Object.DestroyImmediate(m);

            // Pied du mesh à y=0, puis enfoncement éventuel (rochers).
            combined.RecalculateBounds();
            var b = combined.bounds;
            float shift = -b.min.y - sinkFraction * b.size.y;
            var verts = combined.vertices;
            for (int i = 0; i < verts.Length; i++) verts[i].y += shift;
            combined.vertices = verts;
            combined.RecalculateBounds();
            return combined;
        }

        private static List<Renderer> CollectRenderers(GameObject root, int preferredLod)
        {
            var lod = root.GetComponent<LODGroup>();
            if (lod != null)
            {
                var lods = lod.GetLODs();
                if (lods.Length > 0) return new List<Renderer>(lods[Mathf.Min(preferredLod, lods.Length - 1)].renderers);
            }
            return new List<Renderer>(root.GetComponentsInChildren<MeshRenderer>(false));
        }

        /// <summary>Active le GPU instancing sur les matériaux du prototype (assets éditables uniquement).</summary>
        public static int EnableInstancing(GameObject prototype)
        {
            int changed = 0;
            foreach (var r in prototype.GetComponentsInChildren<Renderer>(true))
                foreach (var mat in r.sharedMaterials)
                {
                    if (mat == null || mat.enableInstancing) continue;
                    string path = AssetDatabase.GetAssetPath(mat);
                    if (string.IsNullOrEmpty(path) || !path.StartsWith("Assets/") || !path.EndsWith(".mat")) continue;
                    mat.enableInstancing = true;
                    EditorUtility.SetDirty(mat);
                    changed++;
                }
            return changed;
        }

        public static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;
            string parent = Path.GetDirectoryName(folder).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }
    }
}
