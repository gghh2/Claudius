# ADR 0015 — Éclairage en direct, sans lightmap

**Date :** 2026-12-19 · **Statut :** accepté

## Contexte
Le monde fait 3 km × 3 km, avec un cycle jour/nuit, une météo et un terrain modifié en cours de partie (arbres abattus, herbe retirée). Une lightmap cuite le 24 mai 2026 était restée attachée à la tuile centrale, avec le GI temps réel actif. Elle blanchissait le sol par moments (BUG-20261219-141651).

## Décision
- Pas de GI cuit ni de GI temps réel : `bakedGI` et `realtimeGI` sont coupés dans `Assets/Settings/New Lighting Settings.lighting` (réglages partagés par Game et MainMenu).
- Les tuiles de terrain n'ont jamais de lightmap. `World/TerrainLightmapGuard` force l'index à -1 au chargement de chaque scène.
- La lumière vient du soleil (DayNightCycle), de l'éclairage ambiant et des lumières locales (feux, lanternes).

## Conséquences
- Rien à cuire avant un build.
- Pas d'ombre indirecte cuite. Si l'on veut plus de relief, on passe par l'ambiant ou le SSAO d'URP, jamais par une lightmap.
- Une lightmap réintroduite par erreur est neutralisée sur le terrain par le garde. Pour les autres objets, elle reste à surveiller avec la sonde (F6).
