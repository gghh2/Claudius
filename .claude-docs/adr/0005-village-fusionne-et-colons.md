# 0005. Village fusionné et nouveaux colons

- **Statut :** Accepté (2026-12-18), à valider en jeu
- **Date :** 2026-12-18
- **Portée :** hameaux (NPCHamlet), PNJ, sauvegarde (monde)

## Contexte

Le Perche, La Grange et l'Ancien Obélisque étaient trois hameaux dont les feux tenaient dans 46 m
(F7 BUG-20261218-105653). Les hameaux n'avaient que 31 PNJ pour 10 (F7 BUG-20261218-105807).
L'utilisateur a choisi : un seul village, et 5 à 8 habitants par hameau.

## Décision

- **Un hameau fusionné garde une seule clé** (`grange`) ; les anciennes clés sont listées sur le
  `NPCHamlet` du village (`mergedZoneIds`) et non codées en dur. Les quartiers gardent maisons, feux et
  lanternes, sans composant `NPCHamlet`.
- **Les sauvegardes sont migrées au chargement** (`HamletMerges.MigrateSave`) : réserves additionnées
  et plafonnées, réputation moyenne, caisses additionnées, menaces et chasses rattachées.
- **Population cible** : maisons + 3, entre 5 et 8 ; un village (8 maisons ou plus) entre 8 et 12 ;
  jamais plus que les lits. Les colons arrivent sans appel IA (`HamletSettlers`) avec un métier utile,
  d'un coup en nouvelle partie, un par hameau et par jour dans une partie existante.

## Conséquences

- ~56 PNJ au lieu de 31 : l'équilibre de l'ADR 0002 est à revérifier (saut de 72 h).
- Pas de familles tant que les PNJ sont identifiés par leur nom dans la sauvegarde.
- Ne pas relancer « Maisons PNJ - placer » sans repartir de la table fusionnée de `NPCHomePlacer`.
