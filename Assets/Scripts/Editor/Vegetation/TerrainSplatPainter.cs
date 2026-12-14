using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Claudius.EditorTools.Vegetation
{
    /// <summary>
    /// Repeint la splatmap d'un terrain à partir des champs écologiques globaux (donc sans
    /// couture entre tuiles) : sous-bois, prairies humides / sèches, rives vertes, bruyère,
    /// roche des pentes raides et d'altitude, éboulis, galets / vase des rives.
    /// Ne touche jamais au matériau ni à la liste des couches ; conserve la peinture existante
    /// là où la végétation est exclue (zones de quête, bâtiments, points dégagés).
    /// </summary>
    public class TerrainSplatPainter
    {
        private enum Ground { ForestFloor, HumidMeadow, Riparian, Dry, Heather, Rock, Scree, ShorePebble, ShoreMud, Count }

        private readonly VegetationScatterProfile profile;
        private readonly VegetationPlacementContext ctx;
        private readonly VegetationGroundSettings g;
        private readonly VegetationEntry protection = new VegetationEntry { clearanceFactor = 1f, allowedNearRuins = false };

        public TerrainSplatPainter(VegetationScatterProfile profile, VegetationPlacementContext ctx)
        {
            this.profile = profile;
            this.ctx = ctx;
            g = profile.ground;
        }

        /// <summary>Repeint la splatmap ; retourne une ligne de compte rendu (ou null si rien fait).</summary>
        public string Run()
        {
            var data = ctx.data;
            var layerOf = ResolveLayers(data, out string missing);
            if (layerOf == null) return "    sol : aucune couche reconnue, splatmap inchangée" + missing;

            int res = data.alphamapResolution;
            int layerCount = data.alphamapLayers;
            float[,,] alphas = data.GetAlphamaps(0, 0, res, res);
            var target = new float[(int)Ground.Count];
            var perLayer = new float[layerCount];
            var noise = new Vector2[(int)Ground.Count];
            for (int k = 0; k < noise.Length; k++) noise[k] = VegetationHabitat.NoiseOffset(profile.seed, 7000 + k);
            Vector2 mudNoise = VegetationHabitat.NoiseOffset(profile.seed, 7100);
            float coverage = 0f;

            for (int z = 0; z < res; z++)
                for (int x = 0; x < res; x++)
                {
                    // Texels de bord partagés entre tuiles voisines : même position monde → même valeur.
                    float wx = ctx.origin.x + x / (float)(res - 1) * ctx.size.x;
                    float wz = ctx.origin.z + z / (float)(res - 1) * ctx.size.z;
                    var s = ctx.fields.Sample(wx, wz);

                    float keep = ctx.exclusions.GetWeight(new Vector3(wx, s.height, wz), protection);
                    if (keep <= 0.001f) continue;

                    Evaluate(s, wx, wz, noise, mudNoise, target);

                    System.Array.Clear(perLayer, 0, layerCount);
                    float sum = 0f;
                    for (int k = 0; k < target.Length; k++)
                    {
                        int li = layerOf[k];
                        if (li < 0 || target[k] <= 0f) continue;
                        perLayer[li] += target[k];
                        sum += target[k];
                    }
                    if (sum <= 1e-5f) continue;

                    for (int l = 0; l < layerCount; l++)
                        alphas[z, x, l] = Mathf.Lerp(alphas[z, x, l], perLayer[l] / sum, keep);
                    coverage += keep;
                }

            data.SetAlphamaps(0, 0, alphas);
            return "    sol : " + (100f * coverage / (res * (float)res)).ToString("0") + " % repeint (" + res + "²)" + missing;
        }

        /// <summary>Poids bruts (non normalisés) de chaque type de sol en un point.</summary>
        private void Evaluate(EcoSample s, float wx, float wz, Vector2[] noise, Vector2 mudNoise, float[] w)
        {
            float N(int k) => 1f - g.noiseStrength + 2f * g.noiseStrength * Mathf.PerlinNoise((wx + noise[k].x) / g.noiseSize, (wz + noise[k].y) / g.noiseSize);
            // Bruit grossier pour décaler les limites d'altitude / de pente sans les rendre rectilignes.
            float jitter = Mathf.PerlinNoise((wx + noise[0].y) / (g.noiseSize * 3f), (wz + noise[0].x) / (g.noiseSize * 3f)) - 0.5f;

            // Roche : surtout liée à la pente ; en altitude le seuil baisse (faces rocheuses) mais
            // les replats gardent des corniches herbeuses, comme en montagne.
            float altitudeRock = VegetationEcologyFields.Smooth(g.rockAltitude.x, g.rockAltitude.y, s.altitude + jitter * 40f);
            float slopeShift = 6f * altitudeRock;
            float rock = Mathf.Max(
                VegetationEcologyFields.Smooth(g.rockSlope.x - slopeShift, g.rockSlope.y - slopeShift, s.slope + jitter * 8f),
                altitudeRock * 0.3f);
            float shore = s.altitude < 0f ? 1f
                : (1f - VegetationEcologyFields.Smooth(g.shoreWidth * 0.4f, g.shoreWidth, s.waterDist + jitter * 6f))
                  * (1f - VegetationEcologyFields.Smooth(2f, 6f, s.altitude));
            float scree = (1f - VegetationEcologyFields.Smooth(g.screeWidth * 0.3f, g.screeWidth, s.steepDist)) * (1f - rock) * 0.8f;
            float soil = (1f - rock) * (1f - shore);

            float forest = VegetationEcologyFields.Smooth(g.forestFloor.x, g.forestFloor.y, s.forest);
            float open = 1f - forest;
            float humid = VegetationEcologyFields.Smooth(g.humidMoisture.x, g.humidMoisture.y, s.moisture);
            float riparian = Mathf.Exp(-s.waterDist / Mathf.Max(1f, g.riparianWidth));
            float heather = VegetationEcologyFields.Smooth(g.heatherAltitude.x, g.heatherAltitude.y, s.altitude + jitter * 30f)
                            * (1f - VegetationEcologyFields.Smooth(0.45f, 0.75f, s.moisture));

            // Sous le couvert : litière en taches, mêlée de verdure (pas un aplat de terre brune).
            float litter = VegetationEcologyFields.Smooth(0.36f, 0.64f,
                Mathf.PerlinNoise((wx + noise[1].y) / (g.noiseSize * 1.6f), (wz + noise[1].x) / (g.noiseSize * 1.6f)));
            // Canopée dense : la litière brune gagne sur la verdure (peu de lumière au sol).
            if (g.denseCanopyLitter > 0f)
                litter = Mathf.Lerp(litter, Mathf.Max(litter, g.denseCanopyLitter),
                    VegetationEcologyFields.Smooth(g.denseCanopyForest.x, g.denseCanopyForest.y, s.forest));
            w[(int)Ground.ForestFloor] = soil * forest * litter * N(0);
            w[(int)Ground.Riparian] = soil * open * riparian * N(1);
            w[(int)Ground.HumidMeadow] = soil * (open * humid * (1f - riparian * 0.5f) + forest * (1f - litter)) * N(2);
            w[(int)Ground.Dry] = soil * open * (1f - humid) * (1f - heather) * N(3);
            w[(int)Ground.Heather] = soil * open * heather * N(4);
            w[(int)Ground.Rock] = rock * (1f - shore) * N(5);
            // Faces rocheuses : un tiers en blocs / galets (rock_C) pour casser l'aplat de roche.
            w[(int)Ground.Scree] = (scree + rock * 0.35f) * (1f - shore) * N(6);

            float mud = Mathf.PerlinNoise((wx + mudNoise.x) / (g.noiseSize * 0.7f), (wz + mudNoise.y) / (g.noiseSize * 0.7f)) < g.shoreMudShare ? 1f : 0.25f;
            w[(int)Ground.ShoreMud] = shore * mud;
            w[(int)Ground.ShorePebble] = shore * (1.25f - mud);

            // Contraste : évite les mélanges boueux de 4-5 textures.
            for (int k = 0; k < w.Length; k++) w[k] = Mathf.Pow(Mathf.Max(0f, w[k]), g.sharpness);
        }

        /// <summary>Index de couche terrain pour chaque type de sol (-1 si absente).</summary>
        private int[] ResolveLayers(TerrainData data, out string missing)
        {
            var names = new string[(int)Ground.Count];
            names[(int)Ground.ForestFloor] = g.forestFloorLayer;
            names[(int)Ground.HumidMeadow] = g.humidMeadowLayer;
            names[(int)Ground.Riparian] = g.riparianLayer;
            names[(int)Ground.Dry] = g.dryLayer;
            names[(int)Ground.Heather] = g.heatherLayer;
            names[(int)Ground.Rock] = g.rockLayer;
            names[(int)Ground.Scree] = g.screeLayer;
            names[(int)Ground.ShorePebble] = g.shorePebbleLayer;
            names[(int)Ground.ShoreMud] = g.shoreMudLayer;

            var layers = data.terrainLayers;
            var result = new int[names.Length];
            var absent = new List<string>();
            bool any = false;
            for (int k = 0; k < names.Length; k++)
            {
                result[k] = -1;
                if (string.IsNullOrEmpty(names[k])) continue;
                for (int l = 0; l < layers.Length; l++)
                    if (layers[l] != null && layers[l].name == names[k]) { result[k] = l; any = true; break; }
                if (result[k] < 0 && !absent.Contains(names[k])) absent.Add(names[k]);
            }
            var sb = new StringBuilder();
            if (absent.Count > 0) sb.Append(" — couches absentes ignorées : ").Append(string.Join(", ", absent));
            missing = sb.ToString();
            return any ? result : null;
        }
    }
}
