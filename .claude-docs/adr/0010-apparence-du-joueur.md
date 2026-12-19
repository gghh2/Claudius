# ADR 0010 — Apparence du joueur et créateur de personnage

**Date :** 2026-12-18 · **Statut :** accepté (lot mp_perso)

## Décision
- L'apparence du joueur = un jeu de pièces du pack GanzSe (cheveux, barbe, visage, tenue, teintes) **échangées sur le
  corps existant** (`CharacterAppearanceApplier`), sans reconstruire le corps : Animator, os, armes, hotte intacts.
  Les PNJ ne passent pas par ce code.
- Le créateur est un **écran du menu principal** (pas une scène) : pas de changement de scène pendant une session
  réseau, canvas/thème/manette déjà là ; aperçu 3D par caméra + RenderTexture sur le calque 31.
- L'apparence est un état **personnage** : `CharacterSaveData.appearanceData` (+ `SaveData`, deux copies), et le
  dernier personnage de la machine dans `persistentDataPath/character.json`. Composant `PlayerLook` sur le joueur
  (pas de singleton).
- En réseau : `NetworkVariable` `look` sur `NetworkAvatar`, écrite par le propriétaire.

## Conséquences
- Pas de choix de corps / peau / taille (un seul corps dans le pack).
- Les pièces trop « armure » restent à trier après les avoir vues en jeu (BACKLOG).
