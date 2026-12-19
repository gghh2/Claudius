# 0014 — Requêtes du monde en multi : canal client → hôte, personnage chez le client, économie en miroir

Date : 2026-12-18 — Statut : proposé (lot mp_requetes_1, à tester à 2 joueurs)

## Contexte
ADR 0003 (hôte autoritaire, méthodes « requête » TryXxx(PlayerIdentity who, …)), 0008 (réputation au groupe), 0011
(PNJ partagés : « le RPC client→hôte générique n'existe pas »), 0012. En session, ce qu'un client faisait au monde
restait chez lui ; réserves, boutiques et réputation n'étaient pas partagées.

## Décision
- Un canal générique (WorldRequests + NetWorldRequests, messages nommés NGO) : requête nommée (« shop.buy »…),
  arguments génériques (chaînes, entiers, flottants), réponse au seul client (ok, toast, résultat). L'hôte exécute la
  moitié monde de la requête avec le client comme RequestActor (nom, position de son avatar) ; les toasts
  RequestFeedback émis pendant ce temps partent dans la réponse.
- Le personnage du client (sac, bourse, équipement) reste sur sa machine. Le client vérifie son côté, met de côté
  ce qu'il DONNE (crédits, objet vendu ou donné, bandage, fagot) avant d'envoyer ; l'hôte valide et applique le monde
  (distance, stock, caisse, état) ; la réponse apporte ce que le client REÇOIT, ou il récupère sa mise (refus,
  délai de 15 s, fin de session).
- Solo et hôte : la requête s'exécute sur place comme avant (WorldRequests.Routes faux), code d'origine inchangé.
- Réserves des hameaux, rayons, cargaisons, caisses, réputation et blessés : état complet de l'hôte (classes de
  sauvegarde) envoyé compressé aux clients quand il change (NetWorldEconomy). La réputation est celle du groupe ;
  tout changement venu d'un client passe par l'hôte.
- Branchés : boutique (achat, vente, don au hameau), cadeau et portion d'un PNJ, bandage d'un PNJ, redevance
  d'atelier de la fabrication, fagot sur un feu de hameau, réputation. Chaque lot suivant branche ses requêtes de la
  même façon (recette dans WorldRequests.cs).
- Branchés ensuite (lot mp_requetes_2) : dépeçage, cueillette, objets au sol, projectiles, notes, bûcheronnage, pêche,
  travail et emprunt d'outils, feux du joueur. Miroir `NetWorldObjects` pour ces objets du monde ; projectiles : vol
  calculé chez le tireur, repos chez l'hôte ; bûcheronnage : travail du client rejoué chez l'hôte.
- Lot mp_requetes_3 : objets de quête partagés, un seul jeu (celui de l'hôte) en miroir compact par messages nommés
  (`NetQuestObjects`), pas de NetworkObject ; prendre / explorer / creuser / utiliser = requête « quest.take »,
  exécutée chez l'hôte avec le code solo de l'objet, au nom du client. Les actions de dialogue d'un client qui
  touchent le monde (suivre, s'asseoir) sont des requêtes (« npc.host ») ; le PNJ de l'hôte héberge l'avatar du
  client et demande à sa machine de rouvrir le dialogue au siège. Ceci remplace les « copies locales » d'objets de
  quête de l'ADR 0008 et « les actions du PNJ s'exécutent chez le client » de l'ADR 0009.

## Conséquences
- Plus de monde divergent pour l'économie ; les dérives locales d'un client non encore branchées sont écrasées par
  l'état suivant de l'hôte.
- Confiance au client sur son propre personnage (coop) ; une coupure au mauvais moment peut dupliquer un achat.
- Quand le personnage sera stocké chez l'hôte (étape 4), seule la moitié client des requêtes change.

LIGNES BACKLOG (proposition)
-------------
- « Multi étape 2 : RPC client → hôte pour chaque requête … » -> [~] canal générique posé (lot mp_requetes_1) ;
  branchés : boutique, cadeau/portion PNJ, bandage, redevance d'atelier, fagot sur feu de hameau, réputation.
  Restent : dépeçage, cueillette, sol, projectiles, notes, bois, pêche, travail d'outil, outils empruntés, bête.
- « Multi : actions de dialogue d'un client … boutique / revente / dons / réputation / bandage d'un client appliqués
  aux réserves et stocks de l'hôte » -> partie boutique / revente / dons / réputation / bandage FAITE (mp_requetes_1) ;
