# 0004. Météo systémique fondée sur des valeurs physiques réelles

- **Statut :** Accepté (2026-12-15) ; spec et implémentation en cours (`specs/SPEC_meteo.md`)
- **Date :** 2026-12-15
- **Portée :** monde (ciel, lumière, brouillard, pluie, vent), survie (joueur, feux), PNJ, faune, audio, sauvegarde

## Contexte

La météo était notée « proposée, non tranchée » au BACKLOG (pluie qui éteint les feux, pack RainFall).
Le 15 déc., l'utilisateur l'a demandée : « conceptualise et mets en place la météo, avec les vraies
valeurs (température, hauteur…), une météo systémique qui évolue au cours du temps ».

## Décision

- **La météo est simulée** à partir d'un modèle physique simplifié, et non choisie au hasard pour faire joli :
  - température selon l'heure, l'altitude (gradient d'environ 6,5 °C/km), les nuages et la pluie ;
  - humidité et point de rosée (brume du matin) ;
  - régimes de temps qui évoluent graduellement (beau, nuageux, averses, orage, brume) ;
  - vent et précipitations en mm/h ;
  - climat tropical humide, avec des saisons si la spec en retient.
- **Elle est systémique** : elle agit sur la survie du joueur (froid, pluie, chaleur), sur les feux,
  sur la routine et les paroles des PNJ, sur la faune, sur le rendu et sur le son.
- **Elle est un état du monde** au sens de l'ADR 0003 : une seule météo partagée, calculée par l'hôte,
  déterministe à partir d'une graine et de `GameClock`, cohérente avec les sauts de temps, sauvegardée
  côté monde.

## Conséquences

- La météo est une nouvelle source d'enjeux de survie (s'abriter, garder un feu, se sécher).
  Les valeurs sont à équilibrer en jeu.
- Les autres systèmes l'interrogent par des requêtes simples, comme `IsStorm` ou la température locale,
  plutôt que d'en dépendre directement.
- Les visuels s'appliquent comme une couche par-dessus le cycle jour/nuit existant, sans le remplacer.
