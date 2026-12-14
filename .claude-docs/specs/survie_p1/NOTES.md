# P1 « Passer le temps » : notes de conception (hors ligne, 2026-12-13)

## 1. Rattrapage de la simulation : jamais heure par heure

Pendant le time-lapse (3 à 5 s réelles), **rien ne simule** : `GameClock.IsSkipping` est vrai,
l'heure affichée avance (soleil, ciel, ombres via `DayNightCycle`). **Seuls l'horloge et le ciel
bougent** : `Time.timeScale` reste à 1 (jamais plus, rien ne peut traverser un mur), et
`TimeSkipDirector.IsLapsing` gèle tout ce qui se déplace :
- `EcosystemManager.DeltaDays` = 0 : métabolisme, âge et pourrissement des carcasses sont gelés ;
- `NPCRoutine.Update` sort tout de suite : aucune décision, aucun départ, pas de nuit déclenchée ;
- `NPCMovement.Update` met la vitesse horizontale à 0, `TravellingMerchant` (Update / FixedUpdate)
  s'arrête, `NPCThreatResponse` ne déclenche aucune fuite : les PNJ restent sur place, en idle
  (`NPCAnimator` déduit la vitesse du déplacement réel, donc idle tout seul) ;
- `CreatureLocomotion` met la vitesse à 0 et l'Animator en idle, `CreatureBrain` et
  `CreaturePerception` ne décident ni ne perçoivent rien : les animaux restent plantés là ;
- le panneau du lapse bloque le jeu dans `UnifiedUIManager` : les créatures ignorent le joueur et
  les contrôles sont coupés.

Au commit, sous un fondu noir de 0,3 s, l'horloge saute (`GameClock.EndSkip`), `WorldDaylight.Refresh()`
recalcule tout de suite le jour et la nuit, puis `TimeSkipBus.Publish` appelle chaque système **une fois**,
avec le temps écoulé en bloc :

| Ordre | Système | Rattrapage |
|---|---|---|
| 100 | Faune (`EcosystemManager`) | Chaque animal vivant retourne à sa fiche (position oubliée : il reparaîtra ailleurs dans son territoire). Le modèle abstrait avance des jours écoulés par **sous-pas de 0,05 jour** (24 h = 20 pas) : âge, faim, santé, naissances, prédation, recolonisation. Les carcasses vieillissent d'un coup (`Carcass.AgeAll`), les pourries disparaissent. Les empreintes sont effacées (`FootprintPool.ClearAll`). Puis tout le voisinage du joueur est recréé d'un coup (`UpdateLod` sans plafond), dans la phase active ou de repos de l'heure d'arrivée. |
| 190 | Marchand ambulant | En route : placé au village suivant, sa halte commence. Au repos : il reste ; sa minuterie étant en minutes de jeu, il peut repartir juste après le saut. |
| 200 | PNJ (`NPCRoutine.TimeSkip.cs`) | Téléporté où sa routine le met à l'heure d'arrivée. **Nuit** (Night ≥ 0,55) : `PickNightSpot()`, la même logique qu'au crépuscule (porte de sa `NPCHome` puis à l'intérieur, sinon cercle du feu du hameau, sinon point de domicile), et `ArriveForNight()` allume le hameau. **Jour** : agenda redessiné si le jour a changé, placé au poste de travail, au marché (marqué fait) ou à la maison ; une visite d'ami prévue est abandonnée. Toujours posé par `GroundSnap` (voir plus bas), vitesse nulle. |
| (100) | Faune recréée | Après `UpdateLod`, chaque animal vivant passe par `GroundSnap` (place sèche, hors de l'eau). |
| après | Feux et lanternes | `Campfire.SnapNow` / `NightLight.SnapNow` : niveau final immédiat, sans fondu de 3-4 s. |

**Pose au sol (`World/GroundSnap.cs`, nouveau)**, utilisée par les PNJ, le marchand et la faune :
1. sol = rayon vers le bas depuis 50 m au-dessus de la cible, contre tous les colliders solides sauf les
   personnages (PNJ, créatures, joueur, rigidbodies dynamiques) et le corps lui-même ; on garde la plus
   haute surface qui n'est pas à plus de 1,5 m au-dessus de la cible (un toit ou une branche au-dessus
   est ignoré ; un corps enterré remonte à la première surface). Repli : `Terrain.SampleHeight` de la
   tuile qui couvre (x, z) ;
2. place libre = `Physics.OverlapCapsule` à la taille du collider solide (rayon et hauteur), qui ne
   doit toucher que le terrain et le corps lui-même. Essayée sur la cible (porte de la `NPCHome`, poste,
   marché, point de domicile), puis en anneaux de 0,75 m jusqu'à 3 m (8 points chacun) ;
3. filtre : point sec (`NPCMovement.IsDryPoint`) pour les PNJ, hors de l'eau (`EcosystemWorld.IsUnderWater`)
   pour la faune ;
4. aucune place libre : la cible posée au sol (log d'avertissement NPC). Jamais enterré ni en l'air.
Le pivot des PNJ est remonté de l'écart pivot / bas du collider ; celui des créatures est aux pieds.

**Minuteries de quête** : il n'y en a pas dans le code. Les seules quêtes liées au temps
(`QuestObject.requiredHour`) testent l'heure courante en direct, et le saut les met à jour sans rien faire.
`PlayerWhereabouts`, `NPCCreatureMemory`, `FaunaNotebook` et `RumorPool` lisent `TotalMinutes` ou `Day` :
leurs « il y a N heures » vieillissent naturellement avec le saut.

**Pas pris en charge en P1** : l'ambiance sonore (fondus de biomes de quelques secondes, acceptables), les
volées d'oiseaux (autonomes), les jauges du joueur (P2), les besoins des PNJ (P4).

## 2. Parcours UI

1. **H** (en jeu, aucun panneau ouvert, pas en train de taper) ouvre « Passer le temps ». Le jeu est en pause.
2. Le panneau affiche :
   - l'heure courante ;
   - [Attendre] / [Dormir] ;
   - la durée : [−] 8 h [+], aussi avec les flèches ou la molette, de 1 à 24 h ;
   - [Jusqu'à l'aube] / [Jusqu'au soir] : heure exacte du lever ou du coucher, jusqu'à 25 h au plus ;
   - « Fin : Jour 3 — 22:20 » (« Réveil : » en mode Dormir).
3. **Refus** : `CanSkip` est évalué à l'ouverture. Le bouton est grisé et la raison s'affiche en orange :
   - « Impossible : un vélociraptor vous traque. » ;
   - « … rôde à moins de 60 m. » (n'importe quel prédateur, ou créature chasseuse, à moins de 60 m) ;
   - « Impossible dans l'eau. » ;
   - « Pas maintenant. » (réapparition en cours).
4. **Entrée** ou le bouton valide. Échap, H ou « Annuler » ferme.
5. **Time-lapse**, d'une durée de 3 s + 0,1 s par heure, 5 s au plus :
   - grande horloge en haut au centre qui défile, fine barre de progression ;
   - « Le temps passe… / Vous dormez…   Échap : s'arrêter » ;
   - voile sombre à 55 % en mode Dormir ;
   - son global à 40 %.
6. **Échap** pendant le lapse : arrêt à l'heure atteinte, le rattrapage porte sur cette durée.
7. **Fondu** au noir de 0,3 s, saut et rattrapage, fondu retour, puis le toast « Vous avez attendu 8 h. Jour 3, 22:20. ».
8. F5 / F9 sont ignorés pendant tout le saut. La console offre `skip 8` (lapse complet, sans contrôle de
   danger) et `skip 8 instant` (sans lapse ni fondu).

## 3. Écarts avec la spec, et pourquoi

- Le registre des écouteurs est `TimeSkipBus` (statique, dans `TimeSkip.cs`) et non `GameClock.Register`.
  `GameClock` reste minimal (4 membres ajoutés) et ne connaît pas les systèmes qui rattrapent.
- `TimeSkip` est une `struct` à champs `readonly` (le `readonly struct` et le paramètre `in` sont du C# 7.2,
  non disponibles en C# 6).
- La durée se règle par boutons, flèches et molette, sans curseur : un `Slider` construit par code
  n'apporterait rien de plus en P1.
- Le refus « jauge critique » viendra avec P2. Le refus « en navette » est retiré (la navette disparaît).

## 4. Risques à surveiller en Play

- Des raptors ou T-rex **posés à la main près d'un village** (non adoptés, `huntsPlayer`) bloquent
  l'attente dans un rayon de 60 m. C'est voulu ; le refus dit qui et à quelle distance
  (« Impossible : un vélociraptor rôde à 45 m. », « … vous traque, à 12 m. »), dans le panneau et le toast.
- ~~×5 pendant le lapse~~ : retiré. `lapseTimeScale` n'existe plus, timeScale reste à 1 et la locomotion
  est gelée. Rien ne demande plus de 1 : le défilement visible vient de l'horloge et du ciel, pas de la
  vitesse du monde. (Le lapse est un panneau bloquant, qui mettrait timeScale à 0 ; le directeur le
  maintient à 1 pour garder l'idle, l'eau et les particules vivants.)
- Recréer d'un coup les animaux du voisinage (jusqu'à `maxLiveAnimals`, 50) peut provoquer un à-coup.
  Il est caché par le fondu.
- Le PNJ qui parle au joueur : impossible, H ne s'ouvre pas pendant un dialogue.
- Pose au sol : si un PNJ ou un animal apparaît encore enterré, en l'air ou dans un mur, regarder
  `GroundSnap` (layers des colliders de décor, collider solide du corps).
- Un corps très large (brachiosaure) trouve rarement une capsule libre parmi les arbres : il garde alors
  sa place, posée au sol (comportement de repli).
