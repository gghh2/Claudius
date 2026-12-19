# ADR 0008 — Quêtes en multijoueur : un journal de groupe tenu par l'hôte

Date : 2026-12-18. Statut : accepté (à tester à 2 joueurs). Spécification : `specs/SPEC_quetes_multi.md`.

## Contexte
ETUDE_MULTIJOUEUR §7.5 ; l'utilisateur a demandé de « penser les quêtes multi ». Monde partagé, hôte autoritaire
(ADR 0003, 0007). Les quêtes sont générées par l'IA (architecture B2) et l'IA n'est appelée que chez l'hôte.

## Décision
- Un seul journal de quêtes, celui du groupe, tenu par l'hôte et répliqué aux clients (`NetQuestJournal`,
  `QuestNetSync`) ; instantané complet à l'arrivée d'un joueur.
- Accepter, progresser, rendre, abandonner passent par des méthodes « requête » (appel local en solo, RPC client →
  hôte en session) ; l'hôte valide, applique et diffuse. Notices « X a accepté / rendu / abandonné ».
- Accepte le joueur qui parle au PNJ ; n'importe qui peut abandonner ; progression partagée (jamais en recul) ;
  crédits au joueur qui rend, réputation au groupe ; suivi (marqueur) local à chaque joueur ; quêtes du début guidé
  propres à l'hôte, jamais partagées.

## Conséquences
- Pas de quête privée en v1.
- Tant que le monde n'est pas synchronisé (étape 3), chaque client recrée chez lui les objets de quête du groupe
  (copies locales, constante `ClientLocalStandIns`) : objets pas aux mêmes endroits chez l'hôte et le client.
- Sauvegarde : journal côté monde, suivi côté personnage (étape 4 pour « acceptée par » et le suivi par joueur).
