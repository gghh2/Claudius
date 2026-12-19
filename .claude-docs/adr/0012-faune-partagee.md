# 0012 — Faune partagée : écosystème chez l'hôte, marionnettes chez les clients, coups et morsures par messages

Date : 2026-12-18 — Statut : proposé (lot mp_faune, à tester à 2 joueurs)

## Contexte
ADR 0003 (hôte autoritaire), 0011 (PNJ partagés, pilote NetPuppets). Chaque machine avait sa faune.

## Décision
- L'écosystème (modèle, apparitions, cerveaux) ne tourne que chez l'hôte ; sa bulle vivante entoure chaque joueur
  (avatars des clients compris), plafond global inchangé.
- Les créatures sont répliquées par NetPuppets (genre Creature) : fiche (espèce, taille, âge), échantillon d'animation
  et de vie ; le client retire sa faune de scène, construit des copies inertes liées à une copie de fiche.
- Un client est une cible « joueur » pour la faune de l'hôte (NetRemotePlayerTarget) ; morsure = message à ce client,
  dont les PV restent chez lui. Ses coups sont des requêtes à l'hôte (contrôle de distance, plafond, brachiosaure).
- Dépeçage, bêtes de somme, volants : hôte seul / local en v1.

## Conséquences
- Solo inchangé. Coût réseau ≈ 5 Ko/s par client pour la faune.
- Les interactions d'un client qui modifient une créature au-delà du coup (dépeçage, monture) attendent le RPC
  client→hôte générique.
