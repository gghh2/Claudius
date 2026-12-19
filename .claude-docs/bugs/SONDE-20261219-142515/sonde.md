# Sonde de rendu — 2026-12-19 14:25:19

Planche : `planche.png` (3 colonnes, dans l'ordre du tableau). Le système dont la coupure fait le plus baisser la part de blanc est le suspect.

| # | Système coupé | Luminosité moyenne | Écart / référence | Pixels quasi blancs |
|---|---|---|---|---|
| 0 | reference | 0,293 | 0 % | 0,1 % |
| 1 | sans_post_traitement | 0,356 | +22 % | 0,8 % |
| 2 | sans_bloom | 0,294 | 0 % | 0,1 % |
| 3 | sans_brouillard | 0,294 | 0 % | 0,1 % |
| 4 | sans_eau | 0,291 | -1 % | 0,1 % |
| 5 | sans_particules | 0,294 | +1 % | 0,1 % |
| 6 | sans_soleil | 0,293 | 0 % | 0,1 % |
| 7 | terrain_shader_URP_standard | 0,367 | +25 % | 0,1 % |
| 8 | sans_terrain | 0,301 | +3 % | 0,4 % |

## Rendu sous le centre (référence)
- Objet visé : `Player` à 5,4 m, point (236.70, 5.09, -46.74)
- matériau `Base Palette Material URP` — shader `Universal Render Pipeline/Lit`
- Soleil `Directional Light` : intensité 1,84, couleur RGBA(0.966, 0.896, 0.773, 1.000), hauteur 36°, actif True
- Ambiance : mode Custom, intensité 1,50, réflexions 0,95
- Brouillard Unity : coupé ; _AtmoFogParams (0.00, 0.00, 0.00, 1.00)
- Caméra : HDR True, post-traitement True
- Volume `AtmosphereNightGrading` (global, poids 0,00) : pas de bloom
- Volume `Global Volume` (global, poids 1,00) : bloom seuil 1,00 intensité 0,30 limite 16
- Volume `StealthVolume` (global, poids 0,00) : pas de bloom
