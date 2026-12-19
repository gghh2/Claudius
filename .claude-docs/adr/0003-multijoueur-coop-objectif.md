# 0003. Le multijoueur coop est un objectif : le code se prépare dès maintenant

- **Statut :** Accepté (2026-12-15) ; implémentation non commencée
- **Date :** 2026-12-15
- **Portée :** tout le code joueur, UI (pause), sauvegarde, faune, PNJ, dialogue IA

## Contexte

L'utilisateur veut à terme une **coop** : une partie hébergée sur le PC d'un joueur, que d'autres
rejoignent en LAN ou par Internet. **Un seul monde partagé** : si le temps avance pour l'un, il
avance pour tous.

L'étude `reference/ETUDE_MULTIJOUEUR.md` (2026-12-15) conclut que c'est faisable, sans point
bloquant définitif, mais lourd : environ 200 à 250 fichiers touchés, et 3 à 6 mois à l'échelle
d'un humain. Les obstacles :
- le joueur est cherché comme un objet unique (51 à 73 fichiers) ;
- environ 55 singletons ;
- 15 écritures de `Time.timeScale` ;
- une sauvegarde d'un seul bloc ;
- une faune centrée sur un seul joueur.

Chaque nouvelle fonction écrite « solo » alourdit cette dette.

## Décision

- Le multi coop est un **objectif**, sans date. On n'installe aucun package réseau maintenant.
- **Règles de code immédiates** dans `CLAUDE.md`, section « Règles prêt pour le multi » :
  - pas de nouveau « le joueur » global ;
  - pas de nouvelle écriture de `timeScale` ;
  - pas de nouvel état joueur en singleton ;
  - modifications du monde par méthode-requête ;
  - état sauvé rangé côté monde ou côté personnage ;
  - IA appelée par l'hôte seul.
- Pile visée : **Netcode for GameObjects 2.x + Unity Transport + Relay/Lobby**, avec un hôte
  autoritaire. Alternative : FishNet, si l'on vise Steam.
- On reste sur **Unity 6.3 LTS** tant que ce choix tient.

## Conséquences

- Le refactoring de l'étape 0 de l'étude (registre de joueurs, pause unique, sauvegarde
  monde / personnage, faune à plusieurs ancres) se fera par lots testés. Il améliore aussi le solo.
- **Décisions de game design tranchées par l'utilisateur (2026-12-15)** :
  - **2 à 4 joueurs maximum** ;
  - **dormir / sauter du temps : par vote** des joueurs ;
  - **aucune pause en multi** ;
  - **mort : le joueur reste à terre, un coéquipier peut le relever** ;
  - **journal de quêtes de groupe**.
- Encore ouvertes (recommandations de l'étude) : personnages sauvés chez l'hôte avec un
  identifiant stable ; un seul joueur à la fois en dialogue avec un PNJ ; IA par le fournisseur
  de l'hôte.
- Le dialogue IA fige aujourd'hui le monde : en multi, le monde continue pendant la latence du
  modèle. C'est le principal risque de ressenti.
- La clé OpenAI reste bloquante avant toute distribution, multi ou non.
