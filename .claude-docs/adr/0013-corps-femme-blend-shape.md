# 0013 — Corps femme : blend shape sur les maillages du pack, même squelette

Date : 2026-12-18 — Statut : accepté (lot perso_femme, à valider en jeu)

## Contexte
F7 BUG-20261218-203911 : un personnage féminin, des cheveux longs, le choix Homme / Femme dans le créateur. Le corps
modulaire GanzSe porte toutes les tenues, les animations, les armes et les objets dans le dos (ADR 0010).

## Décision
- Une clé de forme « Female » est faite sous Blender sur le corps et **toutes** les pièces du pack (même déformation,
  les tenues suivent), hauteur inchangée ; deux coiffures longues (types 6 et 7) sur l'os de la tête.
- Pas de FBX réimporté : Blender écrit des données (`GanzSeFemale.bytes`) appariées par position de sommet ; le menu
  *Corps féminin - Construire* copie le prefab du pack, ajoute le blend shape aux maillages copiés et les coiffures, et
  fait pointer `NPCAppearanceConfig` vers la copie. Le prefab du pack n'est pas modifié ; retour arrière par menu.
- Le genre est un champ de l'apparence (côté personnage, code réseau v3, v1/v2 = Homme). PNJ : genre deviné du prénom
  et de la description (`NPCGender`), non stocké pour l'instant.

## Conséquences
- Même squelette : rien à refaire pour les animations et les objets portés. Forme volontairement modérée (pack low poly),
  réglable dans le script Blender puis en relançant le menu.
- Le genre des PNJ peut tomber à côté pour un prénom rare (défaut Homme) : à stocker à la génération plus tard.
