# SPEC — Bûcheronnage : abattre, débiter, porter, repousser

- **Statut :** lots `lumber1` (monde) et `lumber2` (PNJ) préparés le 2026-12-16, à poser et tester en Play.
  Joueur (§6) : lot `lumber3` préparé le 2026-12-16, à poser et tester en Play.
- **Demande (mot pour mot) :** « Un arbre coupé doit tomber et être débité et "porté" sur l'épaule jusqu'au
  stockage. Kingdom avait un système de coupe et repousse d'arbre. »
- **Cadre :** ADR 0001 (survie réaliste), ADR 0002 (réserves de hameau, `HamletStores.Add / TryTake`),
  ADR 0003 (prêt pour le multi : état du monde, méthodes « requête », pas de « le joueur » global).
- **Repris de Kingdoms** (`F:\Projets\Kingdoms\Assets\Scripts\`, code de l'utilisateur) :
  - `Tree.cs` : stades `Sapling / Adult / Stump`, seuls les adultes s'abattent, réservation par un seul bûcheron,
    chute avec un couple dans une direction ;
  - `TreeStump.cs` : la souche attend, puis un jeune arbre pousse au même endroit ;
  - `TreeConfig` / `LumberjackConfig` : réglages regroupés.
- **Adapté :**
  - temps de jeu continu (`GameClock.TotalMinutes`) au lieu de `Invoke` ;
  - la chute est **animée** (même résultat sur toutes les machines), pas simulée par un Rigidbody ;
  - pas de GameObject par arbre : les arbres restent des **TreeInstances du terrain**.

## 0. Existant dans Claudius (vérifié)

- Corvée `ChoreKind.Woodcut` (`NPCRoutine.Chores.cs`) : bûcheron, charbonnier, taillebois. Il se tient au bord d'un
  arbre de lisière (`ChoreSites.TryTree`) et joue `TreeChopping_Loop` avec la hache `Axe_001` (`NPCToolProps.axe`).
  L'arbre ne change pas. La production est abstraite (`ChoreYield` : 1,2 bois/h).
- Tas de bois : `Prop_Firewood` (habillage des hameaux, `PathPropSet`), affiché vide / moyen / plein selon la
  réserve (`HamletStoresDisplay`).
- Terrain : environ 480 000 TreeInstances sur 8 tuiles. Collider du tronc sur le prototype (`TerrainCollider`).
  Contreforts près du joueur : `TreeColliderProxyPool`.
- `GatherNodes` cachait déjà les cailloux ramassés sur une copie en mémoire du `TerrainData`, sans écrire l'asset.
  Cette copie est maintenant partagée (`TerrainRuntimeData`).
- Aucune hache pour le joueur, aucun son de bois.
- Clips UAL importés : `TreeChopping_Loop`, `Walk_Carry_Loop` (caisse devant, pas d'épaule), `Mining_Loop`,
  `PickUp_Kneeling`.

## 1. Abattage

- **Arbres abattables :**
  - prototypes dont le nom commence par `RealTree_`, `JunglePalm` ou `JungleTreeFern` (`LumberConfig.FellablePrefixes`) ;
  - jamais `JungleGiant`, `JungleCycad`, les buissons ni les pierres ;
  - adultes seulement : `heightScale` entre 0,6 et 1,35, et hauteur ≤ 24 m.
- **Zones interdites :**
  - à moins de 22 m d'une maison ;
  - à moins de 40 m du centre d'un hameau ;
  - à moins de 7 m d'un sentier ;
  - dans l'eau.
- **Choix :** un arbre dans l'anneau de 25 à 150 m autour du domicile. Il est **réservé** par un seul bûcheron. La
  réservation expire après 36 h sans travail.
- **Direction de chute** (12 caps testés) :
  - la ligne de chute ne touche rien de solide (maison, prop, rocher) ;
  - la cime ne finit ni sur un sentier ni près d'une maison ;
  - préférence pour le côté ouvert (moins d'arbres) et à l'opposé du bûcheron.
- **Coupe :**
  - le bûcheron se tient **sur le côté**, perpendiculaire à la chute, et frappe par séances ;
  - travail = temps de jeu, 14 min par dm de diamètre, entre 40 et 180 min ;
  - un son de coup par boucle du clip.
- **Chute :**
  - Si quelqu'un est dans l'axe (joueur, PNJ, bête), le bûcheron crie « Attention, l'arbre va tomber ! Écartez-vous ! »
    toutes les 4 s, trois fois, puis l'arbre tombe quand même.
  - L'instance du terrain passe à l'échelle 0 sur la copie de la tuile, et le collider du tronc disparaît avec elle.
  - Le même prototype, en GameObject, craque (1,4 s), bascule comme une tige pivotant sur la souche, rebondit, puis
    reste couché sur la pente.
  - Pendant le dernier arc : le joueur dessous perd 35 PV (×0,5 à ×2 selon le diamètre). Une bête perd 3 fois plus.
    **Les PNJ ne sont jamais blessés** : ils sont prévenus.

## 2. Souche

- Une souche reste à la place de l'arbre : un cylindre construit en code, hauteur 0,45 m, avec l'écorce du prototype
  et une coupe nette en bois frais.
- Elle a un collider et sert de marqueur jusqu'à la repousse.
- Modèle dédié demandé (§10).

## 3. Débitage

- Le tronc couché est débité en **N billes de 1,2 m**, N entre 2 et 8 selon le fût (hauteur × 0,5, ou × 0,75 pour un
  palmier).
- Diamètre de chaque bille : celui du tronc, en fuseau. Le rayon est plafonné à 17 cm : un gros tronc est fendu pour
  être porté.
- Travail : 3 min par dm de diamètre et par bille, au moins 10 min.
- Le houppier disparaît avec le tronc.
- Les billes sont alignées au sol le long de l'axe. Elles sont construites en code (écorce et bois coupé). Un modèle
  réglé dans `LumberProps.billetPrefab` les remplace, mis à l'échelle.
- Poids d'une bille (650 kg/m³) : environ 40 à 70 kg.

## 4. Transport

- Le bûcheron va à la bille la plus proche, s'arrête 1,2 s, puis la met **sur l'épaule droite** (`ShoulderCarry`) :
  - la bille est posée sur l'épaule, dans le sens de la marche, l'avant relevé de 12° ;
  - la main droite la tient devant l'épaule, par une IK à deux os appliquée après l'animation ;
  - aucun contrôleur n'est modifié : la marche, la pause et le dialogue continuent de jouer dessous.
- Il marche à 80 % de son allure jusqu'au **tas de bois** (`Prop_Firewood`) le plus proche de son domicile, dans un
  rayon de 90 m. Sinon il va près du feu du hameau.
- Au dépôt : `HamletStores.Add(Firewood, 1,5, "bûcheronnage : bille apportée")`. Le tas de bois visuel suit la réserve.
- Il fait un aller-retour par bille, puis prend un autre arbre si le hameau en a encore besoin.
- **S'il est interrompu en portant** (soir, quête, peur, dialogue qui change son état) :
  - si le tas est à moins de 25 m, la bille est livrée ;
  - sinon, il la pose à ses pieds et la reprend le lendemain.
- **Quotas, pas de coupe à blanc :**
  - un nouvel arbre n'est abattu que si le bois du hameau, billes au sol comprises, est sous 80 % ;
  - au plus 2 arbres par hameau et par jour ;
  - sinon, l'ancienne corvée en lisière reprend.
- **Bilan :** 6 billes × 1,5 = 9 unités par arbre, à peu près la journée de l'ancienne corvée (8,4). Pendant un saut de
  temps, le rattrapage abstrait de `HamletStoresKeeper` paie la corvée comme avant ; aucun arbre n'est abattu pendant le
  saut.

## 5. Repousse (comme Kingdoms)

Tout se calcule depuis `TotalMinutes`. Un saut de temps ou un chargement tombe donc sur le bon stade.

| Temps depuis la chute | État |
|---|---|
| 0 à 3 jours | souche, instance cachée |
| 3 à 5 jours | jeune arbre à 15 % de l'échelle de l'adulte, sur **la même instance** du terrain |
| 5 à 7 jours | 35 % |
| 7 à 9 jours | 60 % |
| 9 à 11 jours | 85 % |
| 11 jours et plus | adulte (échelle d'origine), de nouveau abattable |

- Un tronc jamais débité pourrit et disparaît au bout de 5 jours.
- Le jeune arbre attend que le tronc ne soit plus couché dessus.

## 6. Joueur (lot lumber3)

- `hache_de_bucheron` dans `EquipmentCatalog` : 1,8 kg, 45, vendue par le forgeron et le rétameur, icône `Icon_Axe`.
  Pas de recette d'artisanat.
- `PlayerLumber`, sur le GameObject du joueur, est ajouté par `HuntInteraction.Awake`. Il ne reçoit pas le joueur
  d'ailleurs : c'est lui le joueur. Il ne cherche aucun joueur global.
- Devant un arbre abattable, avec la hache possédée : maintenir E (« Abattre »). Ce sont les mêmes requêtes que les PNJ,
  avec le joueur comme bûcheron : `TryReserveTree`, `AddChop`, puis `TryFell`.
  - Le travail reste sur l'arbre d'une prise à l'autre.
  - S'éloigner de plus de 2,5 m ou prendre un coup annule.
  - Quelqu'un dans l'axe de chute : trois avertissements, comme un PNJ, puis l'arbre tombe.
  - Le bûcheron, joueur ou PNJ, n'est jamais blessé par son propre arbre (`FallingTree` ignore le `feller`).
  - La chasse garde la priorité sur E (`HuntInteraction.HasOffer`). Pendant l'action ou le portage, la chasse s'efface
    (`PlayerLumber.Busy`).
- Sur un tronc couché, E « Débiter ».
- Sur une bille, E « Porter sur l'épaule » :
  - hors du sac (40 à 70 kg dépassent les 20 ou 45 kg de capacité) ;
  - `ShoulderCarry` sur le modèle du joueur ;
  - marche −35 %, pas de sprint ni de saut, armes rangées ;
  - E pose la bille ; nager, grimper ou sortir une arme la fait tomber ;
  - près d'un tas de bois de hameau (`Prop_Firewood`, ≤ 3,5 m) : « Déposer » passe par `DeliverBillet`, donc `HamletStores.Add`.
    Le don est compté par `ReputationSources.OnGiven`, avec le plafond quotidien des dons. Si le tas est plein, la bille
    reste sur l'épaule.
- Fichiers carrefour touchés : `HuntInteraction` (2 lignes), `PlayerControllerCC` (condition du saut) et `PlayerVitals`.
  `PlayerWeapon` n'est pas modifié.

## 7. Sauvegarde, côté monde

- `LumberSaveData` dans `SaveData.lumberData`, chaque arbre repéré par un id stable tiré de sa position.
- **Par arbre suivi :**
  - réservation : propriétaire, hameau, échéance ;
  - travail de coupe ;
  - abattu ou non, minute de la chute ;
  - direction et angle de repos ;
  - débité ou non, travail de débitage, nombre de billes.
- **Par bille :** arbre, propriétaire, hameau, position, rotation, rayon, longueur. Une bille portée au moment de la
  sauvegarde est enregistrée aux pieds du porteur.
- **Au chargement :**
  - tout revient debout, puis l'état est réappliqué ;
  - les troncs couchés sont reposés sans rejouer la chute ;
  - une ancienne sauvegarde laisse tous les arbres debout.
- L'asset `TerrainData` n'est jamais écrit : seule une copie `DontSave` l'est, rendue à la sortie.

## 8. Console et logs

- `abattre [rayon] [tout]` abat l'arbre convenable le plus proche, à l'opposé du joueur. Avec `tout`, il ignore les
  zones interdites.
- `debiter [rayon]` débite tout de suite le tronc couché le plus proche.
- `repousse [jours]` vieillit tous les arbres abattus de N jours (3 par défaut).
- `bucheron` affiche le bilan.
- Logs `[LUMBER]` (et `[Terrain]` pour la copie) sous le drapeau `GlobalDebugManager` NPC (Ecosystem pour `[Terrain]`).

## 9. Architecture (fichiers)

| Fichier | Rôle |
|---|---|
| `World/TerrainRuntimeData.cs` | copie par tuile partagée (Terrain, plus TerrainCollider sur demande) ; utilisée par `GatherNodes` et `LumberWorld` |
| `World/Lumber/LumberConfig.cs` | tous les réglages |
| `World/Lumber/LumberWorld.cs` | source de vérité du monde, requêtes, repousse, sauvegarde, console |
| `World/Lumber/FallingTree.cs` | chute animée, dégâts, colliders au sol |
| `World/Lumber/LumberVisuals.cs` | souche et billes en code |
| `World/Lumber/LumberProps.cs` | sons et modèle optionnel (Resources/World/LumberProps), `LumberAudio` |
| `World/Lumber/ShoulderCarry.cs` | port à l'épaule avec l'IK du bras |
| `NPC/NPCRoutine.Lumber.cs` | cycle du bûcheron ; 7 crochets d'une ligne dans `NPCRoutine.Chores.cs` |
| `Editor/World/LumberPropsMenu.cs` | Tools/Claudius/World/Prefabs et réexports/Abattage - remplir LumberProps (sons) |

**Requêtes** (rejouables par l'hôte pour un client) : `TryStartJob`, `AddChop`, `TryFell`, `AddBuck`, `TakeBillet`,
`DropBillet`, `DeliverBillet`, `ReleaseOwner`.

## 10. Assets à produire

- **Sons**, dans `Assets/Sounds/Lumber/`, puis lancer le menu :
  - `Lumber_Chop_01..04` : coups de hache ;
  - `Lumber_Crack` : craquement de la charnière ;
  - `Lumber_Fall` : cime qui balaie les feuilles ;
  - `Lumber_Impact` : tronc qui tombe au sol ;
  - `Lumber_BilletDrop` : bille posée ;
  - `Lumber_BilletPick` : bille soulevée.
- **Modèles :**
  - souche fraîche coupée à la hache (entaille en biseau, éclats, sans mousse) ;
  - bille écorcée de 1,2 m, deux bouts coupés à la hache.
- **Animation, plus tard :** un clip de débitage (hache vers le bas, sur une bille au sol). En attendant :
  `TreeChopping_Loop`. On peut essayer `Mining_Loop`.

## 11. Limites connues

- Les lianes (`GatherNodes`, nœud tronc de `JungleTreeFern`) restent proposées sur la souche d'un arbre abattu.
- Les imposteurs lointains (`FarForestRenderer`) et les données lues au démarrage (`ChoreSites`, `ForestDensityMap`,
  carte) ignorent les arbres abattus : l'effet n'est visible que de loin.
- Le NavMesh ne connaît pas les troncs couchés : un PNJ peut traverser un tronc avant qu'il soit débité.
- Coût de l'échange du collider du terrain : il est mesuré par le log `[Terrain] Collider…`, une fois par tuile.
  Coût de `SetTreeInstance` à chaque chute ou palier : à mesurer en Play. Repli : `LumberConfig.SwapTerrainCollider = false`.
