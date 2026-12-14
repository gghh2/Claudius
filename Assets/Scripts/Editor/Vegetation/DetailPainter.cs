using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Claudius.EditorTools.Vegetation
{
    /// <summary>
    /// Peint les couches de détail d'un terrain (InstanceCountMode). Parcourt les cellules une
    /// seule fois : l'état écologique est lu une fois par cellule pour toutes les entrées.
    /// </summary>
    public class DetailPainter
    {
        private readonly VegetationScatterProfile profile;
        private readonly VegetationPlacementContext ctx;
        private readonly Dictionary<VegetationEntry, int> detailIndex;
        private readonly int terrainSalt;
        // Plafond d'instances d'un même prototype dans une cellule (le stockage terrain est sur 8 bits).
        private const int MaxPerCellTotal = 64;

        public DetailPainter(VegetationScatterProfile profile, VegetationPlacementContext ctx, Dictionary<VegetationEntry, int> detailIndex, int terrainSalt)
        {
            this.profile = profile;
            this.ctx = ctx;
            this.detailIndex = detailIndex;
            this.terrainSalt = terrainSalt;
        }

        public long Run(int[] counts)
        {
            if (detailIndex.Count == 0) return 0;
            var data = ctx.data;
            if (data.detailScatterMode != DetailScatterMode.InstanceCountMode)
            {
                Debug.LogWarning("[Vegetation] " + ctx.terrain.name + " : détails en CoverageMode non gérés (InstanceCountMode attendu). Détails ignorés.");
                return 0;
            }

            // Entrées actives, avec leur densité max par cellule et leur bruit de massif.
            var entries = new List<VegetationEntry>();
            var entryIdx = new List<int>();
            // Une couche par prototype de détail : plusieurs entrées peuvent partager le même
            // prefab (ex. herbe de rive + herbe haute humide) et s'additionnent.
            var layerByIndex = new Dictionary<int, int[,]>();
            var layers = new List<int[,]>();
            var offsets = new List<Vector2>();
            float minAltitude = float.MaxValue;
            int resX = data.detailWidth, resZ = data.detailHeight;
            float cellX = ctx.size.x / resX, cellZ = ctx.size.z / resZ;
            float cellArea = cellX * cellZ;
            for (int ei = 0; ei < profile.entries.Count; ei++)
            {
                var e = profile.entries[ei];
                if (!detailIndex.ContainsKey(e)) continue;
                entries.Add(e);
                entryIdx.Add(ei);
                int index = detailIndex[e];
                if (!layerByIndex.TryGetValue(index, out var layer)) layerByIndex[index] = layer = new int[resZ, resX];
                layers.Add(layer);
                offsets.Add(VegetationHabitat.NoiseOffset(profile.seed, ei + 1));
                minAltitude = Mathf.Min(minAltitude, e.altitudeRange.x);
            }
            var expectedMax = entries.Select(e => e.densityPer100m2 / 100f * cellArea).ToArray();

            var rng = new System.Random(unchecked(profile.seed * 15485863 + terrainSalt * 49979687));
            long total = 0;
            for (int z = 0; z < resZ; z++)
                for (int x = 0; x < resX; x++)
                {
                    float wx = ctx.origin.x + (x + 0.5f) * cellX;
                    float wz = ctx.origin.z + (z + 0.5f) * cellZ;
                    var sample = ctx.fields.Sample(wx, wz);
                    if (sample.altitude < minAltitude) continue;
                    // Jamais d'herbe sous l'eau : test sur la vraie hauteur (les champs lissent les rives).
                    sample.height = ctx.TrueHeight(wx, wz);
                    if (sample.height < ctx.exclusions.WaterLevel + VegetationPlacementContext.DryMargin) continue;

                    for (int k = 0; k < entries.Count; k++)
                    {
                        var e = entries[k];
                        float w = ctx.habitat.Weight(e, sample, true);
                        if (w <= 0.01f) continue;
                        w *= ctx.habitat.Patch(e, offsets[k], wx, wz);
                        if (w <= 0.01f) continue;
                        w *= ctx.exclusions.GetWeight(new Vector3(wx, sample.height, wz), e);
                        if (w <= 0.01f) continue;

                        float expected = expectedMax[k] * w;
                        int n = Mathf.FloorToInt(expected);
                        if (rng.NextDouble() < expected - n) n++;
                        n = Mathf.Min(n, e.maxPerCell);
                        if (n == 0) continue;
                        int before = layers[k][z, x];
                        int after = Mathf.Min(before + n, MaxPerCellTotal);
                        layers[k][z, x] = after;
                        total += after - before;
                        counts[entryIdx[k]] += after - before;
                    }
                }

            foreach (var kv in layerByIndex)
                data.SetDetailLayer(0, 0, kv.Key, kv.Value);
            return total;
        }
    }
}
