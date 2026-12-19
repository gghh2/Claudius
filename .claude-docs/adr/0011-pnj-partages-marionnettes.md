# 0011 — PNJ partagés : population de l'hôte, marionnettes chez les clients, pilote de réplication commun

Date : 2026-12-18 — Statut : proposé (lot mp_pnj, à tester à 2 joueurs)

## Contexte
ADR 0003 (hôte autoritaire), 0007 (session, avatars), 0009 (dialogue IA chez l'hôte, PNJ identifié par son nom).
Test à 2 joueurs : chaque machine générait sa propre population (IA, cache de dev) → PNJ différents.

## Décision
- Seul l'hôte crée la population (IA, cache, sauvegarde, nouveaux venus, marchands, mentor). Le client n'en crée
  aucune et n'appelle aucune IA pour la population.
- Réplication par un pilote unique à messages nommés NGO (`NetPuppets`), pas un NetworkObject par PNJ : apparition /
  mise à jour / disparition fiables, instantanés compacts non fiables (20 octets) à fréquence réduite selon la distance
  à l'avatar de chaque client, arrivée tardive par « hello ». Prévu pour la faune (genre Creature).
- Le client construit chaque PNJ par le chemin de chargement (entrée de sauvegarde) puis en fait une marionnette
  (routine, mouvement, besoins coupés) ; position/rotation interpolées ; pose, corps caché, boucle de travail répliqués.
- Identité = nom du PNJ (unique, clé de sauvegarde), identique partout ; numéro réseau interne aux instantanés.

## Conséquences
- Solo inchangé (aucun chemin réseau sans session).
- Les actions qui modifient un PNJ ou le monde depuis un client restent locales tant que le RPC client→hôte générique
  n'existe pas (étape 2) ; elles sont listées au BACKLOG.
- Détails visuels ponctuels (bulles, lanternes, outils du monde, gestes) non répliqués en v1.
