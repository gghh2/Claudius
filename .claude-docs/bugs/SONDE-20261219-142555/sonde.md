# Sonde de rendu — 2026-12-19 14:25:57

Planche : `planche.png` (3 colonnes, dans l'ordre du tableau). Le système dont la coupure fait le plus baisser la part de blanc est le suspect.

| # | Système coupé | Luminosité moyenne | Écart / référence | Pixels quasi blancs |
|---|---|---|---|---|
| 0 | reference | 0,676 | 0 % | 32,5 % |
| 1 | sans_post_traitement | 0,580 | -14 % | 32,3 % |
| 2 | sans_bloom | 0,677 | 0 % | 32,5 % |
| 3 | sans_brouillard | 0,671 | -1 % | 31,3 % |
| 4 | sans_eau | 0,667 | -1 % | 31,3 % |
| 5 | sans_particules | 0,670 | -1 % | 31,3 % |
| 6 | sans_soleil | 0,668 | -1 % | 31,3 % |
| 7 | terrain_shader_URP_standard | 0,668 | -1 % | 31,3 % |
| 8 | sans_terrain | 0,298 | -56 % | 0,5 % |

## Rendu sous le centre (référence)
- Objet visé : `Player` à 5,4 m, point (236.70, 5.09, -46.74)
- matériau `Base Palette Material URP` — shader `Universal Render Pipeline/Lit`
- Soleil `Directional Light` : intensité 1,86, couleur RGBA(0.969, 0.899, 0.776, 1.000), hauteur 38°, actif True
- Ambiance : mode Custom, intensité 1,50, réflexions 0,96
- Brouillard Unity : coupé ; _AtmoFogParams (0.00, 0.00, 0.00, 1.00)
- Caméra : HDR True, post-traitement True
- Volume `AtmosphereNightGrading` (global, poids 0,00) : pas de bloom
- Volume `Global Volume` (global, poids 1,00) : bloom seuil 1,00 intensité 0,30 limite 16
- Volume `StealthVolume` (global, poids 0,00) : pas de bloom
