# 0007 — Multijoueur : sessions Multiplayer Services + Relay, LAN direct, avatars « marionnette »

Date : 2026-12-18 — Statut : accepté (étape 1 de ETUDE_MULTIJOUEUR, lobby avancé de l'étape 5)

## Contexte
ADR 0003 vise une coop 2-4 joueurs, hôte autoritaire, NGO 2.x. Lobby et Relay sont activés sur le projet
(paquets NGO 2.14, Multiplayer Services 2.5.1, Multiplayer Play Mode 2.0.2). Le joueur (PlayerControllerCC et ses
~100 dépendances) est posé dans Game.unity et n'est pas réseau.

## Décision
1. **Sessions Multiplayer Services** (Lobby + Relay, `MultiplayerService.CreateSessionAsync(...WithRelayNetwork())`,
   session privée rejointe par code, 4 joueurs max) pour Internet ; le paquet démarre lui-même le NetworkManager.
   Authentification anonyme **à la demande** seulement (le solo ne fait aucun appel réseau).
2. **LAN direct** (UnityTransport IP:port 7777, sans services) en second mode, pour jouer sans Internet et tester.
3. Un service unique `NetSession` (pas de logique joueur) ; approbation NGO : version identique, 4 joueurs max,
   nom dans la charge utile. L'hôte charge Game.unity par le NetworkSceneManager ; quitter = fin de session.
4. **Avatars « marionnette »** à l'étape 1 : on ne transforme pas PlayerControllerCC en NetworkBehaviour. Chaque
   machine garde son joueur local ; un `NetworkAvatar` par joueur (NetworkTransform en autorité propriétaire +
   état d'animator générique) recopie le joueur local chez son propriétaire (invisible) et l'affiche ailleurs.
5. Le client ne sauvegarde ni ne restaure ; il n'a pas de début guidé et arrive près de l'hôte.

## Conséquences
- Solo inchangé ; le réseau s'ajoute à côté sans toucher au contrôleur du joueur.
- Le monde n'est pas encore partagé (étape 3) ; les états joueur (vitals, inventaire) restent locaux (étape 2).
- La marionnette sera remplacée ou enrichie quand le joueur deviendra un prefab réseau (étapes 2-3).
- Pas de migration d'hôte : l'hôte qui part termine la partie.

## Constat (2026-12-18)
Premier essai dans l'éditeur : partie Relay ouverte (code obtenu), lancement de Game par l'hôte, avatar spawné qui suit
le joueur, retour au menu en quittant. Test à deux joueurs (Multiplayer Play Mode / build) restant à faire.
