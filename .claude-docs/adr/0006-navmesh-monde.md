# ADR 0006 — NavMesh du monde entier, par blocs de 128 m

Date : 2026-12-18. Statut : accepté (à valider en Play). Remplace le pilote d'un hameau (lot navmesh_pilot, 2026-12-15).

## Contexte
Les PNJ marchaient sans NavMesh (graphe des sentiers WorldRouteGraph, antennes, chien de garde). Le pilote du Poste
de garde a montré le gain (sorties de cabanes, rampe du ponton). L'utilisateur a décidé le 2026-12-18 : NavMesh de
tous les hameaux, des sentiers et lisières, puis du monde entier par tuiles ; mise à jour automatique en éditeur quand
un outil modifie le monde ; obstacles mobiles en jeu par découpe (carving), sans recuisson en Play. Faune : plus tard.
Monde : 3000 × 3000 m, 8 tuiles de terrain, ~480 000 arbres de terrain, de l'eau, 8 hameaux.

## Décision
1. **Blocs de 128 m alignés sur l'origine**, un NavMeshData par bloc (asset Assets/Scenes/Game/NavMesh/NavBlock_x_z),
   porté par une NavPilotZone (sous la racine NavMeshWorld) qui l'ajoute au NavMesh quand elle est active.
   Pas de NavMeshSurface : son bouton « Bake » ne connaît ni les arbres de terrain ni les props de sentier.
2. **Deux résolutions** pour un seul type d'agent « PNJ » (r 0,35, h 1,8, marche 0,45, pente 40°) : blocs « fins »
   (voxel 0,1 m) à moins de 50 m d'un hameau (embrasures de porte) ; « grossiers » (0,16 m) ailleurs. Tuiles de 32 m
   dans les deux cas (320 ou 200 voxels), construites sur l'origine du monde : un bloc = 4 × 4 tuiles, les grilles
   de deux blocs voisins tombent sur la même ligne.
3. **Coutures** : la doc d'AI Navigation ne garantit pas que deux NavMeshData voisins se recousent ; deux résolutions
   ne se recousent pas. Après chaque cuisson, chaque couture d'un bloc refait est sondée tous les 4 m ; là où un
   chemin court ne passe pas, un lien NavMesh (largeur ≤ 16 m) est ajouté. Les liens (coutures et rampes de ponton)
   sont des données (NavMeshLinkSet) ajoutées par NavMeshLinkLoader, pas des GameObjects.
4. **Cuisson par file reprenable** : les menus mettent leurs blocs dans la file des « zones à recuire »
   (Library/ClaudiusDev/NavMeshDirty.txt) puis la vident bloc par bloc (hameaux d'abord), sous une barre annulable ;
   la scène est sauvée avant, tous les 25 blocs et à la fin. Les arbres de terrain sont indexés une fois par cuisson
   (par cellule de 128 m) : un bloc ne lit que les siens.
5. **Mise à jour en éditeur** : les outils qui modifient le monde marquent les blocs cuits touchés (une ligne
   chacun) ; une modification à la main dans Game.unity aussi (ObjectChangeEvents). 4 s après la dernière marque,
   ≤ 6 blocs sont recuits en tâche de fond (asynchrone, données réécrites en place : pas de changement de scène) ;
   au-delà, ou recuisson auto coupée, un avertissement nomme le menu « recuire les zones modifiées ».
6. **En jeu** : pas de recuisson. Ce qui apparaît (feu et tente du joueur, tronc abattu, billes au sol) porte un
   NavMeshObstacle qui découpe le NavMesh une fois immobile (NavCarve). Le joueur garde le sien (immobile = obstacle).
7. **Exécution** : NPCNavPilot utilise le NavMesh partout où un bloc est chargé ; trajets ≤ 250 m : un seul calcul ;
   au-delà, les points du graphe des sentiers restent les étapes (pistes crédibles, calculs bornés) et chaque
   tronçon (fusionné jusqu'à 40 m) passe par le NavMesh. L'ancien système sert de secours (pas de NavMesh, chemin
   partiel : gué sous l'eau, bloc non cuit). Interrupteur console « navmesh on|off ». Requêtes limitées aux zones
   chargées (index par cellule).

## Conséquences
+ Plus de blocage aux portes, ponts, troncs ; un seul système pour tout le monde ; recuisson locale rapide.
+ Prêt pour le multi : données statiques côté monde, requêtes sans « le joueur », obstacles posés par les objets.
− Taille des données : ~20 Mo pour les hameaux, peut-être 50 à 120 Mo pour le monde entier (à mesurer). Commit à
  décider (comme le terrain).
− Cuisson complète longue (30 à 75 min estimés) ; à relancer après un changement de relief ou de végétation.
− Un arbre abattu reste un obstacle cuit jusqu'à la recuisson (la souche est là de toute façon).
− Les liens de couture sont des raccords : un PNJ peut marquer un petit angle à la frontière de deux blocs.
Plus tard : faune (2 ou 3 gabarits d'agent, ADR à part), portes qui s'ouvrent (liens), chargement des blocs autour
des joueurs seulement si la mémoire l'exige.


## Constat à la première cuisson (2026-12-18)
22 blocs de hameaux cuits en 0,2 s/bloc, 141 liens de couture. Le type d'agent « PNJ » a un identifiant négatif
(-1372625422) : les identifiants de type d'agent sont des entiers quelconques, la valeur « aucun » est donc
`NPCNavPilot.NoAgentType = int.MinValue`, jamais un test `< 0`.
