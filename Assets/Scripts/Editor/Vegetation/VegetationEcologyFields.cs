using System.Collections.Generic;
using UnityEngine;

namespace Claudius.EditorTools.Vegetation
{
    /// <summary>État écologique d'un point du monde (lu dans les champs pré-calculés).</summary>
    public struct EcoSample
    {
        public float height;      // m, monde
        public float altitude;    // m au-dessus de l'eau
        public float slope;       // degrés
        public float northness;   // -1 (adret, face sud) .. 1 (ubac, face nord)
        public float waterDist;   // m jusqu'à l'eau la plus proche
        public float relief;      // m au-dessus de la moyenne locale (~40 m) : + crête, − creux
        public float steepDist;   // m jusqu'à la pente raide la plus proche
        public float moisture;    // 0..1
        public float forest;      // 0..1 couvert forestier
    }

    /// <summary>
    /// Champs écologiques calculés une fois par génération sur tous les terrains (continuité
    /// entre tuiles) : relief, exposition, distance à l'eau et aux falaises, humidité, forêt.
    /// Lus à chaque génération : relancer après un remodelage suffit.
    /// </summary>
    public class VegetationEcologyFields
    {
        private readonly VegetationEcologySettings s;
        private readonly float waterLevel;
        private readonly Vector2 min;
        private readonly int w, h;
        private readonly float cell;
        private readonly float[] height, slope, north, waterDist, relief, steepDist, moisture, forest;

        private const float LocalReliefRadius = 40f;
        private const float ValleyRadius = 150f;

        public VegetationEcologyFields(IList<Terrain> terrains, float waterLevel, VegetationEcologySettings settings, int seed)
        {
            s = settings;
            this.waterLevel = waterLevel;
            cell = settings.fieldCellSize;

            Rect area = TileRect(terrains[0]);
            foreach (var t in terrains)
            {
                var r = TileRect(t);
                area = Rect.MinMaxRect(Mathf.Min(area.xMin, r.xMin), Mathf.Min(area.yMin, r.yMin), Mathf.Max(area.xMax, r.xMax), Mathf.Max(area.yMax, r.yMax));
            }
            min = area.min;
            w = Mathf.CeilToInt(area.width / cell) + 1;
            h = Mathf.CeilToInt(area.height / cell) + 1;
            int n = w * h;
            height = new float[n]; slope = new float[n]; north = new float[n]; waterDist = new float[n];
            relief = new float[n]; steepDist = new float[n]; moisture = new float[n]; forest = new float[n];

            SampleHeights(terrains);
            ComputeGradient();
            ComputeDistances();
            var valley = new float[n];
            ComputeRelief(height, LocalReliefRadius, relief);
            ComputeRelief(height, ValleyRadius, valley);
            ComputeMoistureAndForest(valley, seed);
        }

        public EcoSample Sample(float x, float z)
        {
            float gx = Mathf.Clamp((x - min.x) / cell, 0f, w - 1.001f);
            float gz = Mathf.Clamp((z - min.y) / cell, 0f, h - 1.001f);
            int ix = (int)gx, iz = (int)gz;
            float fx = gx - ix, fz = gz - iz;
            int i00 = iz * w + ix, i10 = i00 + 1, i01 = i00 + w, i11 = i01 + 1;
            var e = new EcoSample
            {
                height = Lerp(height, i00, i10, i01, i11, fx, fz),
                slope = Lerp(slope, i00, i10, i01, i11, fx, fz),
                northness = Lerp(north, i00, i10, i01, i11, fx, fz),
                waterDist = Lerp(waterDist, i00, i10, i01, i11, fx, fz),
                relief = Lerp(relief, i00, i10, i01, i11, fx, fz),
                steepDist = Lerp(steepDist, i00, i10, i01, i11, fx, fz),
                moisture = Lerp(moisture, i00, i10, i01, i11, fx, fz),
                forest = Lerp(forest, i00, i10, i01, i11, fx, fz)
            };
            e.altitude = e.height - waterLevel;
            return e;
        }

        private static float Lerp(float[] g, int i00, int i10, int i01, int i11, float fx, float fz)
        {
            float a = g[i00] + (g[i10] - g[i00]) * fx;
            float b = g[i01] + (g[i11] - g[i01]) * fx;
            return a + (b - a) * fz;
        }

        private static Rect TileRect(Terrain t)
        {
            Vector3 p = t.GetPosition(), size = t.terrainData.size;
            return new Rect(p.x, p.z, size.x, size.z);
        }

        private void SampleHeights(IList<Terrain> terrains)
        {
            var rects = new Rect[terrains.Count];
            for (int i = 0; i < rects.Length; i++) rects[i] = TileRect(terrains[i]);
            int last = 0;
            for (int z = 0; z < h; z++)
                for (int x = 0; x < w; x++)
                {
                    float wx = min.x + x * cell, wz = min.y + z * cell;
                    int found = -1;
                    if (rects[last].Contains(new Vector2(wx, wz))) found = last;
                    else for (int i = 0; i < rects.Length; i++) if (rects[i].Contains(new Vector2(wx, wz))) { found = i; break; }
                    if (found < 0)
                    {
                        // Bord extrême de la grille : on prend le terrain le plus proche.
                        wx = Mathf.Min(wx, rects[last].xMax - 0.01f); wz = Mathf.Min(wz, rects[last].yMax - 0.01f);
                        found = last;
                    }
                    last = found;
                    var t = terrains[found];
                    height[z * w + x] = t.SampleHeight(new Vector3(wx, 0f, wz)) + t.GetPosition().y;
                }
        }

        private void ComputeGradient()
        {
            for (int z = 0; z < h; z++)
                for (int x = 0; x < w; x++)
                {
                    int xl = Mathf.Max(0, x - 1), xr = Mathf.Min(w - 1, x + 1);
                    int zd = Mathf.Max(0, z - 1), zu = Mathf.Min(h - 1, z + 1);
                    float dhdx = (height[z * w + xr] - height[z * w + xl]) / ((xr - xl) * cell);
                    float dhdz = (height[zu * w + x] - height[zd * w + x]) / ((zu - zd) * cell);
                    float len = Mathf.Sqrt(dhdx * dhdx + dhdz * dhdz);
                    int i = z * w + x;
                    slope[i] = Mathf.Atan(len) * Mathf.Rad2Deg;
                    // Normale (-dhdx, 1, -dhdz) : sa composante z positive = face tournée vers le nord (+Z).
                    north[i] = -dhdz / Mathf.Sqrt(1f + len * len);
                }
        }

        private void ComputeDistances()
        {
            float waterSource = waterLevel + 0.1f;
            for (int i = 0; i < height.Length; i++)
            {
                waterDist[i] = height[i] < waterSource ? 0f : float.MaxValue;
                steepDist[i] = slope[i] > s.cliffAngle ? 0f : float.MaxValue;
            }
            ChamferDistance.Transform(waterDist, w, h, cell);
            ChamferDistance.Transform(steepDist, w, h, cell);
            for (int i = 0; i < height.Length; i++)
            {
                if (waterDist[i] == float.MaxValue) waterDist[i] = 100000f;
                if (steepDist[i] == float.MaxValue) steepDist[i] = 100000f;
            }
        }

        /// <summary>output = hauteur − moyenne locale (boîte de rayon donné), via table de sommes.</summary>
        private void ComputeRelief(float[] src, float radius, float[] output)
        {
            int r = Mathf.Max(1, Mathf.RoundToInt(radius / cell));
            var sat = new double[(w + 1) * (h + 1)];
            for (int z = 0; z < h; z++)
            {
                double row = 0;
                for (int x = 0; x < w; x++)
                {
                    row += src[z * w + x];
                    sat[(z + 1) * (w + 1) + x + 1] = sat[z * (w + 1) + x + 1] + row;
                }
            }
            for (int z = 0; z < h; z++)
                for (int x = 0; x < w; x++)
                {
                    int x0 = Mathf.Max(0, x - r), x1 = Mathf.Min(w - 1, x + r);
                    int z0 = Mathf.Max(0, z - r), z1 = Mathf.Min(h - 1, z + r);
                    double sum = sat[(z1 + 1) * (w + 1) + x1 + 1] - sat[z0 * (w + 1) + x1 + 1] - sat[(z1 + 1) * (w + 1) + x0] + sat[z0 * (w + 1) + x0];
                    int count = (x1 - x0 + 1) * (z1 - z0 + 1);
                    output[z * w + x] = src[z * w + x] - (float)(sum / count);
                }
        }

        private void ComputeMoistureAndForest(float[] valley, int seed)
        {
            Vector2 oMoist = VegetationHabitat.NoiseOffset(seed, 101);
            Vector2 oLarge = VegetationHabitat.NoiseOffset(seed, 202);
            Vector2 oMedium = VegetationHabitat.NoiseOffset(seed, 303);
            Vector2 oClear = VegetationHabitat.NoiseOffset(seed, 404);
            float edge = s.forestEdgeWidth * 0.5f;

            for (int z = 0; z < h; z++)
                for (int x = 0; x < w; x++)
                {
                    int i = z * w + x;
                    float wx = min.x + x * cell, wz = min.y + z * cell;
                    float alt = height[i] - waterLevel;
                    if (alt < 0.05f) { moisture[i] = 1f; forest[i] = 0f; continue; }

                    float riparian = Mathf.Exp(-waterDist[i] / Mathf.Max(1f, s.riparianWidth));
                    float lowland = 1f - Mathf.Clamp01(alt / Mathf.Max(1f, s.lowlandHeight));
                    float hollow = Mathf.Clamp01(-valley[i] / 25f);
                    float aspect = north[i] * Mathf.Clamp01(slope[i] / 25f);
                    float noise = (Mathf.PerlinNoise((wx + oMoist.x) / s.moistureNoiseSize, (wz + oMoist.y) / s.moistureNoiseSize) - 0.5f) * 2f;
                    float m = s.riparianWeight * riparian + s.lowlandWeight * lowland + s.valleyWeight * hollow
                              + s.aspectWeight * aspect + s.moistureNoiseWeight * noise * 0.5f + 0.1f
                              + s.orographicWeight * Smooth(s.orographicAltitude.x, s.orographicAltitude.y, alt);
                    moisture[i] = Mathf.Clamp01(m);

                    // Couvert forestier : grands massifs + variation moyenne, poussés par l'humidité.
                    float large = 0.6f * Mathf.PerlinNoise((wx + oLarge.x) / s.forestNoiseLarge, (wz + oLarge.y) / s.forestNoiseLarge)
                                + 0.4f * Mathf.PerlinNoise((wx + oLarge.x) * 2.1f / s.forestNoiseLarge, (wz + oLarge.y) * 2.1f / s.forestNoiseLarge);
                    float medium = Mathf.PerlinNoise((wx + oMedium.x) / s.forestNoiseMedium, (wz + oMedium.y) / s.forestNoiseMedium);
                    float f = 0.7f * large + 0.3f * medium + (moisture[i] - 0.5f) * s.forestMoistureWeight;
                    float cover = Smooth(s.forestThreshold - edge, s.forestThreshold + edge, f);

                    // Clairières, limite des arbres, pentes trop raides.
                    // Clairières de tailles variées (deux octaves) : petites trouées et grandes prairies.
                    float c = 0.6f * Mathf.PerlinNoise((wx + oClear.x) / s.clearingNoiseSize, (wz + oClear.y) / s.clearingNoiseSize)
                            + 0.4f * Mathf.PerlinNoise((wx + oClear.y) / (s.clearingNoiseSize * 0.4f), (wz + oClear.x) / (s.clearingNoiseSize * 0.4f));
                    cover *= 1f - Smooth(s.clearingThreshold - 0.04f, s.clearingThreshold + 0.04f, c);
                    cover *= 1f - Smooth(s.treeline.x, s.treeline.y, alt);
                    cover *= 1f - Smooth(s.forestSlopeCut.x, s.forestSlopeCut.y, slope[i]);
                    if (s.ridgeOpen.y > 0f) cover *= 1f - Smooth(s.ridgeOpen.x, s.ridgeOpen.y, relief[i]);
                    forest[i] = cover;
                }
        }

        public static float Smooth(float a, float b, float v)
        {
            float t = Mathf.Clamp01((v - a) / Mathf.Max(0.0001f, b - a));
            return t * t * (3f - 2f * t);
        }
    }
}
