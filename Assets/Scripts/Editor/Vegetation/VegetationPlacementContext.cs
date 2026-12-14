using UnityEngine;

namespace Claudius.EditorTools.Vegetation
{
    /// <summary>
    /// Tout ce qu'il faut pour juger un point d'un terrain : champs écologiques, règles
    /// d'habitat et exclusions de la scène. Partagé par le placement des arbres et des détails.
    /// </summary>
    public class VegetationPlacementContext
    {
        public readonly Terrain terrain;
        public readonly TerrainData data;
        public readonly Vector3 origin;
        public readonly Vector3 size;
        public readonly VegetationEcologyFields fields;
        public readonly VegetationHabitat habitat;
        public readonly VegetationExclusionMap exclusions;

        public VegetationPlacementContext(Terrain terrain, VegetationEcologyFields fields, VegetationHabitat habitat, VegetationExclusionMap exclusions)
        {
            this.terrain = terrain;
            data = terrain.terrainData;
            // Le Terrain ignore l'échelle de ses parents (World3D est en 4,1,4) : position monde + size du TerrainData.
            origin = terrain.GetPosition();
            size = data.size;
            this.fields = fields;
            this.habitat = habitat;
            this.exclusions = exclusions;
        }

        public bool Contains(float x, float z)
        {
            return x >= origin.x && x <= origin.x + size.x && z >= origin.z && z <= origin.z + size.z;
        }

        /// <summary>Poids 0..1 d'une entrée en (x, z) : habitat (± rôle écologique) × exclusions.</summary>
        public float Weight(VegetationEntry e, float x, float z, bool applyRole, out EcoSample sample)
        {
            sample = default(EcoSample);
            if (!Contains(x, z)) return 0f;
            sample = fields.Sample(x, z);
            float w = habitat.Weight(e, sample, applyRole);
            if (w <= 0f) return 0f;
            // Les champs (grille de 4 m) lissent les rives : on vérifie l'eau sur la vraie hauteur.
            sample.height = TrueHeight(x, z);
            if (sample.height < MinimumHeight(e)) return 0f;
            return w * exclusions.GetWeight(new Vector3(x, sample.height, z), e);
        }

        /// <summary>Hauteur monde exacte du terrain en (x, z).</summary>
        public float TrueHeight(float x, float z)
        {
            return origin.y + data.GetInterpolatedHeight((x - origin.x) / size.x, (z - origin.z) / size.z);
        }

        // Rien sous l'eau ; les éléments de rive (rôle Shore) peuvent toucher la ligne d'eau.
        public const float ShoreMinHeightBelowWater = 0.1f;
        public const float DryMargin = 0.1f;

        public float MinimumHeight(VegetationEntry e)
        {
            return e.role == EcologicalRole.Shore
                ? exclusions.WaterLevel - ShoreMinHeightBelowWater
                : exclusions.WaterLevel + DryMargin;
        }

        public Vector3 ToNormalized(float x, float y, float z)
        {
            return new Vector3((x - origin.x) / size.x, (y - origin.y) / size.y, (z - origin.z) / size.z);
        }
    }
}
