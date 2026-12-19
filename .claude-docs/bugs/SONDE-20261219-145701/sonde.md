# Sonde de rendu — 2026-12-19 14:57:05

Planche : `planche.png` (3 colonnes, dans l'ordre du tableau). Le système dont la coupure fait le plus baisser la part de blanc est le suspect.

| # | Système coupé | Luminosité moyenne | Écart / référence | Pixels quasi blancs |
|---|---|---|---|---|
| 0 | reference | 0,185 | 0 % | 0,0 % |
| 1 | sans_post_traitement | 0,265 | +44 % | 0,4 % |
| 2 | sans_bloom | 0,185 | 0 % | 0,0 % |
| 3 | sans_brouillard | 0,185 | 0 % | 0,0 % |
| 4 | sans_eau | 0,183 | -1 % | 0,0 % |
| 5 | sans_particules | 0,184 | 0 % | 0,0 % |
| 6 | sans_soleil | 0,072 | -61 % | 0,0 % |
| 7 | sans_vegetation_terrain | 0,252 | +37 % | 0,0 % |
| 8 | sans_decalques | 0,185 | 0 % | 0,0 % |
| 9 | terrain_shader_URP_standard | 0,184 | -1 % | 0,0 % |
| 10 | sans_terrain | 0,176 | -5 % | 0,0 % |

## Rendu sous le centre (référence)
- Objet visé : `World3D/Terrain-groupe/Terrain` à 11,5 m, point (223.08, 3.79, -43.48)
- Terrain `Terrain`, matériau `TerrainHexTiled` — shader `Claudius/TerrainLitHexTiled`
  | # | Couche | Poids | Lissage | Métal | Remap couleur max | Remap masque max | Masque |
  |---|---|---|---|---|---|---|---|
  | 0 | Grass_Dry_TerrainLayer | 0,00 | 0,00 | 0,00 | (0.55, 0.58, 0.40, 1.00) | (1.00, 1.00, 1.00, 0.50) | Grass_Dry_MaskMap |
  | 1 | Grass_Soil_TerrainLayer | 0,02 | 0,00 | 0,00 | (0.62, 0.50, 0.40, 1.00) | (1.00, 1.00, 1.00, 0.50) | Grass_Soil_MaskMap |
  | 2 | Grass_B_TerrainLayer | 0,05 | 0,00 | 0,00 | (0.50, 0.78, 0.55, 1.00) | (1.00, 1.00, 1.00, 0.50) | Grass_B_MaskMap |
  | 3 | Grass_A_TerrainLayer | 0,00 | 0,00 | 0,00 | (0.50, 0.78, 0.55, 1.00) | (1.00, 1.00, 3.00, 0.50) | Grass_A_MaskMap |
  | 4 (passe 2) | Rock_TerrainLayer | 0,00 | 0,00 | 0,00 | (0.62, 0.58, 0.54, 1.00) | (1.00, 1.00, 1.00, 0.50) | Rock_MaskMap |
  | 5 (passe 2) | rock_C_TerrainLayer | 0,00 | 0,00 | 0,00 | (0.66, 0.62, 0.55, 1.00) | (1.00, 1.00, 1.00, 0.50) | Pebbles_C_MaskMap |
  | 6 (passe 2) | Heather_TerrainLayer | 0,00 | 0,00 | 0,00 | (0.90, 0.88, 0.82, 1.00) | (1.00, 1.00, 1.00, 0.50) | Heather_MaskMap |
  | 7 (passe 2) | PathEarth_TerrainLayer | 0,92 | 0,20 | 0,00 | (1.00, 1.00, 1.00, 1.00) | (1.00, 1.00, 1.00, 1.00) | PathEarth_Mask |
- Soleil `Directional Light` : intensité 1,97, couleur RGBA(0.977, 0.905, 0.782, 1.000), hauteur 43°, actif True
- Ambiance : mode Custom, intensité 1,50, réflexions 1,00
- Brouillard Unity : coupé ; _AtmoFogParams (0.00, 0.00, 0.00, 1.00)
- Caméra : HDR True, post-traitement True
- Volume `Global Volume` (global, poids 1,00) : bloom seuil 1,00 intensité 0,30 limite 16
- Volume `StealthVolume` (global, poids 0,00) : pas de bloom
- Volume `AtmosphereNightGrading` (global, poids 0,00) : pas de bloom
