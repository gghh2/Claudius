using UnityEngine;

namespace Claudius.EditorTools.Vegetation
{
    /// <summary>
    /// Règles d'habitat pures : à partir de l'état écologique d'un point (EcoSample),
    /// donne le poids 0..1 d'une entrée. Aucun accès scène/terrain.
    /// </summary>
    public class VegetationHabitat
    {
        private readonly VegetationEcologySettings ecology;

        public VegetationHabitat(VegetationEcologySettings ecology)
        {
            this.ecology = ecology;
        }

        /// <summary>Poids 0..1 (habitat physique × place écologique). 0 = interdit.</summary>
        public float Weight(VegetationEntry e, EcoSample p, bool applyRole)
        {
            float w = Physical(e, p);
            if (w <= 0f || !applyRole) return w;
            return w * RoleWeight(e.role, e, p);
        }

        /// <summary>Altitude, pente, humidité, limite des arbres, goût pour les pentes.</summary>
        public float Physical(VegetationEntry e, EcoSample p)
        {
            if (p.altitude < e.altitudeRange.x || p.altitude > e.altitudeRange.y) return 0f;
            if (p.slope < e.slopeRange.x || p.slope > e.slopeRange.y) return 0f;

            const float soft = 0.12f;
            float w = 1f;
            if (p.moisture < e.moistureRange.x) w = 1f - (e.moistureRange.x - p.moisture) / soft;
            else if (p.moisture > e.moistureRange.y) w = 1f - (p.moisture - e.moistureRange.y) / soft;
            if (w <= 0f) return 0f;

            float slopeSpan = Mathf.Max(1f, e.slopeRange.y - e.slopeRange.x);
            w *= Mathf.Lerp(0.4f, 1f, Mathf.Clamp01((e.slopeRange.y - p.slope) / (slopeSpan * 0.25f)));
            if (e.altitudeFade > 0f) w *= Mathf.Clamp01((e.altitudeRange.y - p.altitude) / e.altitudeFade);
            if (e.preferSteep > 0f) w *= 1f - e.preferSteep * (1f - Mathf.InverseLerp(0f, 45f, p.slope));
            // Limite de couvert : fondu doux au-delà de maxForest (ex. espèces tempérées hors du cœur de jungle)
            if (e.maxForest < 1f) w *= 1f - VegetationEcologyFields.Smooth(e.maxForest - 0.08f, e.maxForest + 0.08f, p.forest);
            return Mathf.Clamp01(w);
        }

        public float RoleWeight(EcologicalRole role, VegetationEntry e, EcoSample p)
        {
            float f = p.forest;
            switch (role)
            {
                case EcologicalRole.ForestCanopy: return f * Mathf.Sqrt(f);
                case EcologicalRole.Understory: return f;
                case EcologicalRole.ForestEdge: return Mathf.Clamp01(4f * f * (1f - f) + 0.08f);
                case EcologicalRole.Meadow: return 1f - f;
                case EcologicalRole.Riparian: return Mathf.Exp(-p.waterDist / Mathf.Max(1f, ecology.riparianWidth * 0.6f));
                case EcologicalRole.Scree: return Scree(e, p);
                case EcologicalRole.Outcrop:
                    return Mathf.Max(VegetationEcologyFields.Smooth(28f, 45f, p.slope), VegetationEcologyFields.Smooth(2f, 8f, p.relief));
                case EcologicalRole.Cliff: return Cliff(p);
                case EcologicalRole.Shore: return p.waterDist > 0f ? 1f - Mathf.Clamp01(p.waterDist / 14f) : 0f;
                default: return 1f;
            }
        }

        /// <summary>
        /// Éboulis : bande de distance en aval d'une pente raide (trapèze), sur terrain
        /// moins pentu et pas sur une crête. La bande règle le tri des tailles.
        /// </summary>
        private static float Scree(VegetationEntry e, EcoSample p)
        {
            float d = p.steepDist, a = e.screeDistance.x, b = e.screeDistance.y;
            if (d < a || d > b) return 0f;
            float ramp = (b - a) * 0.3f;
            float band = Mathf.Min(Mathf.Clamp01((d - a) / Mathf.Max(0.01f, ramp) + 0.2f), Mathf.Clamp01((b - d) / Mathf.Max(0.01f, ramp)));
            float notOnFace = 1f - VegetationEcologyFields.Smooth(32f, 42f, p.slope);
            float notOnRidge = p.relief > 3f ? 0.3f : 1f;
            return band * notOnFace * notOnRidge;
        }

        /// <summary>
        /// Pans de falaise : faces raides, jusqu'au quasi-vertical. Les instances sont tirées sur une
        /// grille horizontale, or une paroi à 80° a 5× plus de surface que son emprise au sol : la
        /// densité de l'entrée est donc celle d'une paroi verticale, réduite sur les faces moins
        /// raides au prorata de l'emprise (cos 78° / cos pente) pour garder une couverture homogène.
        /// </summary>
        private static float Cliff(EcoSample p)
        {
            float band = VegetationEcologyFields.Smooth(36f, 46f, p.slope) * (1f - VegetationEcologyFields.Smooth(86f, 89.5f, p.slope));
            float footprint = Mathf.Cos(78f * Mathf.Deg2Rad) / Mathf.Max(0.02f, Mathf.Cos(p.slope * Mathf.Deg2Rad));
            return band * Mathf.Clamp01(footprint);
        }

        /// <summary>Poids 0..1 des massifs propres à l'espèce : bruit à deux octaves seuillé.</summary>
        public float Patch(VegetationEntry e, Vector2 offset, float x, float z)
        {
            if (e.patchCoverage >= 0.999f) return 1f;
            float fx = (x + offset.x) / e.patchSize, fz = (z + offset.y) / e.patchSize;
            float n = 0.7f * Mathf.PerlinNoise(fx, fz) + 0.3f * Mathf.PerlinNoise(fx * 2.3f + 17.1f, fz * 2.3f + 5.7f);
            float threshold = Mathf.Lerp(0.2f, 0.8f, 1f - e.patchCoverage);
            return VegetationEcologyFields.Smooth(threshold - e.patchSoftness, threshold + e.patchSoftness, n);
        }

        public static Vector2 NoiseOffset(int seed, int salt)
        {
            var rng = new System.Random(unchecked(seed * 486187739 + salt));
            return new Vector2((float)rng.NextDouble() * 5000f, (float)rng.NextDouble() * 5000f);
        }
    }
}
