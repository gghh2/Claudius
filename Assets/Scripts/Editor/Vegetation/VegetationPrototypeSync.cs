using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.Vegetation
{
    /// <summary>
    /// Synchronise les prototypes (arbres / détails) d'un TerrainData avec un profil et efface
    /// ce que le profil gère. Les prototypes peints à la main hors profil ne sont jamais touchés.
    /// </summary>
    public static class VegetationPrototypeSync
    {
        public static Dictionary<VegetationEntry, GameObject> ResolvePrototypes(VegetationScatterProfile profile, StringBuilder report)
        {
            var map = new Dictionary<VegetationEntry, GameObject>();
            int instancing = 0;
            // Plusieurs entrées peuvent partager un prefab (ex. Grass_A en rive et en herbe haute) : un seul bake.
            var baked = new Dictionary<(GameObject, VegetationKind), GameObject>();
            foreach (var e in profile.entries)
            {
                if (!e.IsValid) continue;
                if (!baked.TryGetValue((e.prefab, e.kind), out var proto))
                    baked[(e.prefab, e.kind)] = proto = TerrainPrototypeBaker.GetPrototype(e, profile.generatedPrefabFolder,
                        profile.convertFoliageMaterials ? profile.foliageMaterialFolder : null);
                map[e] = proto;
                instancing += TerrainPrototypeBaker.EnableInstancing(proto);
            }
            if (instancing > 0) report.AppendLine("  GPU instancing activé sur " + instancing + " matériau(x).");
            return map;
        }

        /// <summary>Prefabs que le profil possède (source + éventuelle version bakée), même sans re-bake.</summary>
        private static HashSet<GameObject> ManagedPrefabs(VegetationScatterProfile profile, VegetationKind kind)
        {
            var set = new HashSet<GameObject>();
            foreach (var e in profile.entries)
            {
                if (e.prefab == null || e.kind != kind) continue;
                set.Add(e.prefab);
                var baked = AssetDatabase.LoadAssetAtPath<GameObject>(profile.generatedPrefabFolder + "/" + e.prefab.name + "_TR.prefab");
                if (baked != null) set.Add(baked);
            }
            return set;
        }

        public static void ClearManaged(VegetationScatterProfile profile, TerrainData data)
        {
            var managedTrees = ManagedPrefabs(profile, VegetationKind.Tree);
            var protos = data.treePrototypes;
            var kept = data.treeInstances.Where(i => i.prototypeIndex >= protos.Length || !managedTrees.Contains(protos[i.prototypeIndex].prefab)).ToArray();
            if (kept.Length != data.treeInstanceCount) data.SetTreeInstances(kept, false);

            var managedDetails = ManagedPrefabs(profile, VegetationKind.Detail);
            var details = data.detailPrototypes;
            int[,] empty = null;
            for (int i = 0; i < details.Length; i++)
            {
                if (details[i].prototype == null || !managedDetails.Contains(details[i].prototype)) continue;
                if (empty == null) empty = new int[data.detailHeight, data.detailWidth];
                data.SetDetailLayer(0, 0, i, empty);
            }
        }

        public static Dictionary<VegetationEntry, int> SyncTreePrototypes(VegetationScatterProfile profile, TerrainData data, Dictionary<VegetationEntry, GameObject> prototypes)
        {
            PruneObsoleteTreePrototypes(profile, data, prototypes);
            var list = data.treePrototypes.ToList();
            var result = new Dictionary<VegetationEntry, int>();
            foreach (var e in profile.entries)
            {
                if (!e.IsValid || e.kind != VegetationKind.Tree) continue;
                var prefab = prototypes[e];
                int index = list.FindIndex(p => p.prefab == prefab);
                if (index < 0) { list.Add(new TreePrototype { prefab = prefab }); index = list.Count - 1; }
                list[index].bendFactor = e.bendFactor;
                result[e] = index;
            }
            data.treePrototypes = list.ToArray();
            data.RefreshPrototypes();
            return result;
        }

        /// <summary>
        /// Retire les prototypes d'arbres gérés par le profil mais plus utilisés (ex. prefab source
        /// remplacé par sa version bakée). Appelé après ClearManaged : ils n'ont plus d'instance.
        /// Les index des instances conservées (peinture manuelle) sont remappés.
        /// </summary>
        private static void PruneObsoleteTreePrototypes(VegetationScatterProfile profile, TerrainData data, Dictionary<VegetationEntry, GameObject> prototypes)
        {
            var managed = ManagedPrefabs(profile, VegetationKind.Tree);
            var current = new HashSet<GameObject>(prototypes.Values);
            var old = data.treePrototypes;
            var kept = new List<TreePrototype>();
            var remap = new int[old.Length];
            for (int i = 0; i < old.Length; i++)
            {
                bool obsolete = managed.Contains(old[i].prefab) && !current.Contains(old[i].prefab);
                remap[i] = obsolete ? -1 : kept.Count;
                if (!obsolete) kept.Add(old[i]);
            }
            if (kept.Count == old.Length) return;

            var instances = new List<TreeInstance>();
            foreach (var inst in data.treeInstances)
            {
                if (inst.prototypeIndex >= remap.Length || remap[inst.prototypeIndex] < 0) continue;
                var copy = inst;
                copy.prototypeIndex = remap[inst.prototypeIndex];
                instances.Add(copy);
            }
            data.SetTreeInstances(instances.ToArray(), false);
            data.treePrototypes = kept.ToArray();
        }

        /// <summary>
        /// Retire les prototypes de détails gérés mais plus utilisés (ex. prefab source remplacé par
        /// sa version bakée aux matériaux URP). Les couches des prototypes conservés sont recopiées.
        /// </summary>
        private static void PruneObsoleteDetailPrototypes(VegetationScatterProfile profile, TerrainData data, Dictionary<VegetationEntry, GameObject> prototypes)
        {
            var managed = ManagedPrefabs(profile, VegetationKind.Detail);
            var current = new HashSet<GameObject>(prototypes.Values);
            var old = data.detailPrototypes;
            var keptIndices = new List<int>();
            for (int i = 0; i < old.Length; i++)
            {
                bool obsolete = old[i].prototype != null && managed.Contains(old[i].prototype) && !current.Contains(old[i].prototype);
                if (!obsolete) keptIndices.Add(i);
            }
            if (keptIndices.Count == old.Length) return;

            var layers = keptIndices.Select(i => data.GetDetailLayer(0, 0, data.detailWidth, data.detailHeight, i)).ToList();
            data.detailPrototypes = keptIndices.Select(i => old[i]).ToArray();
            for (int k = 0; k < keptIndices.Count; k++)
                data.SetDetailLayer(0, 0, k, layers[k]);
        }

        public static Dictionary<VegetationEntry, int> SyncDetailPrototypes(VegetationScatterProfile profile, TerrainData data, Dictionary<VegetationEntry, GameObject> prototypes)
        {
            PruneObsoleteDetailPrototypes(profile, data, prototypes);
            var list = data.detailPrototypes.ToList();
            var result = new Dictionary<VegetationEntry, int>();
            foreach (var e in profile.entries)
            {
                if (!e.IsValid || e.kind != VegetationKind.Detail) continue;
                var prefab = prototypes[e];
                int index = list.FindIndex(d => d.prototype == prefab && d.usePrototypeMesh);
                if (index < 0) { list.Add(new DetailPrototype()); index = list.Count - 1; }
                var p = list[index];
                p.prototype = prefab;
                p.prototypeTexture = null;
                p.usePrototypeMesh = true;
                p.renderMode = DetailRenderMode.VertexLit;
                p.useInstancing = true;
                p.minWidth = e.minScale;
                p.maxWidth = e.maxScale;
                p.minHeight = e.minScale * (1f - e.aspectJitter);
                p.maxHeight = e.maxScale * (1f + e.aspectJitter);
                p.healthyColor = e.healthyColor;
                p.dryColor = e.dryColor;
                p.noiseSpread = 0.2f;
                p.noiseSeed = profile.seed + index;
                p.density = 1f;
                // Details also scattered on steep walls (moss "parois", slopes up to 66 deg) lie flat on the
                // ground: at 0.5 they stuck out as horizontal slabs, black underneath (BUG-20261214-094209/094339).
                bool steep = profile.entries.Any(o => o.IsValid && o.kind == VegetationKind.Detail
                                                      && prototypes[o] == prefab && o.slopeRange.y > 40f);
                p.alignToGround = steep ? 1f : Mathf.Max(p.alignToGround, 0.5f);
                p.positionJitter = 1f;
                p.useDensityScaling = true;
                result[e] = index;
            }
            data.detailPrototypes = list.ToArray();
            data.RefreshPrototypes();
            return result;
        }
    }
}
