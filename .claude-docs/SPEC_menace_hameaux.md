# SPEC — Menace des prédateurs sur les hameaux, la nuit

- **Statut :** proposition (idée approuvée par l'utilisateur le 2026-12-14), rien de codé.
- **Cadre :** ADR 0001 (survie, les PNJ ne meurent pas, brachiosaure invulnérable),
  ADR 0002 (réserves de hameau, économie fermée), `specs/SPEC_survie.md`.
- **Idée :** la nuit, un prédateur affamé peut s'approcher d'un hameau pour voler dans les
  réserves (viande, peaux). Le feu, la veillée et les chasseurs le dissuadent, et le joueur peut
  aider. Les pertes et les blessures entrent dans le journal du jour et dans les faits, pour que
  les PNJ parlent du « raptor de cette nuit ».

## 1. Ce qui existe déjà (points d'appui)

| Système | Ce qu'on réutilise |
|---|---|
| `EcosystemModel` / `EcosystemManager` | Territoires, faim (`hunger`), régime (`preys`, `scavenger`), nocturnes (raptors), simulation abstraite et LOD vivant (bulle de 170 m). |
| `CreatureBrain` + `CreatureTrips` | Trajets motivés (`TripMotive`) avec étiquette de debug ; fuite ; `OnAttacked` (riposte ou fuite). |
| `CreatureLife.TakeDamage` | Les dégâts humains (`Hunted`) ; la riposte des prédateurs blessés. |
| `NPCHuntTarget` + `NPCThreatResponse` | Un PNJ chassé détale, la morsure ne lui fait rien. |
| `HamletStores` | `Food`, `Hides` ; `TryTake(res, qty, source)` ; événement `Changed`. |
| `HamletStoresKeeper.FireCanBurn` | Feu du hameau allumé ou non (il dépend du bois). |
| `NPCRoutine.Night` | Veillée au feu jusqu'à 21 h 30-23 h 15, puis coucher. |
| `HamletHunts`, `HunterRoster` | Chasseurs de chaque hameau. |
| `NPCNeeds.IsWeakened`, `NPCMoodLabel` | État « affaibli », humeur affichée. |
| `NPCDayLog`, `NPCFactBook` (`NPCFactKind.Event`, `Sighting`) | Journal du jour et nouvelles qui circulent (2 sauts, 2 jours). |
| `FaunaAlarm` | Alarme sonore (le fusil, les cris) : les oiseaux s'envolent. |
| `ITimeSkipListener` | Rattrapage des sauts de temps : écosystème (100), réserves (150), besoins (180), routine (200). |

## 2. Règles de jeu

### 2.1 Qui menace

- **Raptors** (nocturnes, meute) : la menace principale. Ils viennent à 2 ou 3.
- **Ours** (omnivore, charognard) : plus rare, attiré par la viande et les peaux qui sèchent.
- **T-rex** : jamais de raid (trop rare ; une simple **observation** possible à la lisière,
  qui crée un fait `Sighting` et fait peur à tout le monde, sans perte).
- **Brachiosaure, lapins** : aucun rôle (herbivores ; le brachio est invulnérable et pacifique).

### 2.2 Quand un raid est tenté

Une fois par nuit et par hameau, entre 23 h et 4 h, une **tentative** est tirée au sort :

```
P(tentative) = base × faim × odeur × proximité
  base       = 0,12 par nuit (réglage)
  faim       = moyenne de la faim des prédateurs des territoires proches, ramenée de 0,3-1 à 0-1
  odeur      = 0,5 + 0,5 × niveau de Food (des réserves pleines sentent plus fort)
               + 0,3 si des peaux sèchent (Hides > 30 %)
  proximité  = 1 si un territoire de raptors ou d'ours est à moins de 600 m, 0,5 à moins de 900 m, sinon 0
```

Il ne peut y avoir **qu'un raid par nuit dans tout le monde**. Après un raid, le hameau a
**3 nuits de répit** : les prédateurs se souviennent qu'il est gardé.

### 2.3 Dissuasion

Une tentative devient un raid (ou échoue) selon la **garde** du hameau :

| Facteur | Effet |
|---|---|
| Feu allumé (`FireCanBurn`) | −40 % de réussite. Sans bois, le feu meurt et le hameau est vulnérable. |
| Veillée en cours (au moins un PNJ éveillé au feu) | −30 %. Après le coucher (≈ 23 h), il n'y a plus de veillée. |
| Chasseur présent au hameau (pas en chasse) | −25 % par chasseur, au plus −50 %. |
| Joueur à moins de 60 m | Raid **vivant**, joué devant lui (§2.5). |
| Palissade (hameau qui en a une, `HamletDressing`) | −20 %. |

Les effets se multiplient : par exemple, un feu allumé avec la veillée et un chasseur donne
0,6 × 0,7 × 0,75 ≈ 32 % de réussite. Un raid qui échoue devient un fait `Sighting`
(« des raptors ont rôdé près du Perche cette nuit ») sans perte.

### 2.4 Conséquences d'un raid réussi (simulé)

- **Vol :** `TryTake(Food, 2-4)` et, si l'ours vient, `TryTake(Hides, 1-2)`. La source vaut
  « raid de raptors » ou « raid d'ours ». Les prédateurs mangent : leur faim baisse dans le
  modèle, comme sur une carcasse.
- **Blessé :** si personne ne veille, 25 % de chance qu'un PNJ qui sortait (besoin, chasseur
  de garde) soit **blessé**. Nouvel état PNJ `Injured` (§3.3) : il marche lentement et ne
  travaille pas pendant 1 jour (½ jour si un guérisseur le soigne).
  Un PNJ ne meurt jamais.
- **Plafond économique :** un raid ne prend jamais plus de **20 % des vivres** du hameau,
  ni sous le plancher de 2 jours de repas de l'ADR 0002. On veut un événement qui pique,
  pas une spirale de famine.
- **Riposte :** le lendemain à l'aube, les chasseurs du hameau visent en priorité le territoire
  du raid (`HamletHunts` : bonus de choix du territoire), ce qui fait baisser la menace.

### 2.5 Raid vivant (le joueur est là)

Si le joueur est à moins de 60 m (ou arrive pendant le raid) :

1. Les prédateurs sont instanciés en lisière (règle de spawn de l'écosystème, à 40-60 m du
   centre du hameau, côté de leur territoire) avec un trajet `TripMotive.Raid` vers les réserves
   (un point `StoresPoint` du hameau : le séchoir à peaux ou le garde-manger).
2. Les PNJ éveillés crient (`FaunaAlarm` + réplique courte), ceux de la veillée se replient
   vers les maisons (`NPCThreatResponse`). Les chasseurs présents prennent leur arme et restent
   au feu. Ce n'est pas un combat, seulement une animation de menace.
3. Les prédateurs atteignent les réserves, « fouillent » 20-40 s (vol progressif), puis
   repartent. Le joueur peut :
   - **effrayer** : coup de fusil (alarme 300 m), torche brandie à moins de 8 m, cris (action
     à définir), ce qui fait fuir les prédateurs (`Scatter` / `OnAttacked`) ;
   - **blesser ou tuer** : chasse normale (`Hunted`), avec carcasse et dépeçage ;
   - **ne rien faire** : le raid suit les règles du §2.4.
4. Le résultat s'écrit comme pour un raid simulé, avec en plus le rôle du joueur.

### 2.6 Le joueur aide (réputation)

Le spec de réputation est en cours ailleurs ; on ne fixe ici que les **événements publiés** :

| Événement | Quand |
|---|---|
| `RaidRepelledByPlayer(zoneId, species)` | Raid vivant arrêté avant vol par le joueur. |
| `RaidPredatorKilledByPlayer(zoneId, species)` | Un prédateur du raid tué par le joueur. |
| `RaidWitnessedNoHelp(zoneId)` | Le joueur était à moins de 30 m et n'a rien fait (facultatif, à arbitrer). |
| `HamletSuppliedAfterRaid(zoneId, units)` | Le joueur vend ou donne des vivres au hameau dans les 2 jours. |

En attendant la réputation, un raid repoussé donne :

- un fait `Event` qui circule (« le voyageur a chassé les raptors du Perche ») ;
- une ligne dans le journal de chaque témoin ;
- une remise de 10 % chez les marchands du hameau pendant 2 jours (à arbitrer).

### 2.7 Journal et faits

- **Journal du jour** (`NPCDayLog.Add`, `notable = true`) pour chaque habitant :
  - raid réussi : « Cette nuit, des raptors ont volé de la viande dans nos réserves. » ;
  - raid repoussé : « Des raptors ont rôdé près du feu cette nuit ; le voyageur les a chassés. » ;
  - blessure : « Je me suis fait mordre par un raptor cette nuit. » (pour le blessé).
- **Fait** (`NPCFactBook.Learn`) : `Event` pour un raid, `Sighting` pour une tentative ratée ou
  un T-rex vu. Le sujet est l'espèce (`raptor`) et la zone est le hameau ; le fait circule avec
  la règle normale (2 sauts, 2 jours).
- **Dialogue :** `NPCLifeContext` lit déjà le journal et les faits ; il suffit d'une ligne de
  consigne pour le PNJ (« si un raid a eu lieu, tu peux en parler, avec peur ou colère »).
- **Quêtes :** un raid réussi peut faire naître une quête (« rapporte 4 vivres », « chasse les
  raptors du Ravin ») via la règle des vrais manques (ADR 0002).

## 3. Technique

### 3.1 Nouveaux éléments

| Élément | Rôle |
|---|---|
| `HamletThreats` (statique, comme `HamletHunts`) | Tirage nocturne, calcul de la garde, résolution simulée, répit, sauvegarde. |
| `HamletThreatConfig` (statique) | Tous les réglages : base, poids, plafond de 20 %, répit, heures. |
| `TripMotive.Raid` | Nouveau motif de `CreatureTrips` (étiquette « raid sur le hameau »). |
| `NPCHamlet.StoresPoint` | Point visé par les prédateurs (séchoir, garde-manger) ; repli : point de rassemblement. |
| `NPCInjury` (ou un champ de `NPCNeeds`) | État `Injured` avec heure de fin ; lu par la routine et par `NPCMoodLabel` (« blessé »). |
| `RaidEvents` | Événements C# du §2.6 pour la future réputation. |

### 3.2 Temps et sauts de temps

- Le tirage se fait sur le temps de jeu continu (heure de la nuit, jour de jeu), jamais sur
  `Time.deltaTime`.
- **Saut de temps** : `HamletThreats` s'inscrit en `ITimeSkipListener`, ordre **160** (après
  les réserves à 150, avant les besoins à 180). Pour chaque nuit couverte par le saut, une
  tentative abstraite par hameau est tirée avec les mêmes règles. La garde est estimée : feu
  selon le bois restant, veillée jusqu'à 22 h 30. Si le joueur dort dans un hameau, sa
  présence ne compte pas (il dort). Un raid survenu pendant le sommeil apparaît au réveil dans
  les journaux et par un toast : « Cette nuit, des raptors ont pillé les réserves du Perche ».
- Un raid **vivant en cours** quand un saut commence est résolu de façon abstraite tout de suite.

### 3.3 PNJ blessé

- Durée : 24 h de jeu, divisée par deux si un guérisseur du hameau (ou le joueur avec un
  bandage / cataplasme, action E) le soigne.
- Effets : pas de corvée ni de chasse, vitesse × 0,7, reste chez lui ou près du feu. Il garde
  boutique et quêtes (le dialogue dit qu'il est blessé).
- Cumul : un PNJ déjà blessé ne peut pas l'être une seconde fois.

### 3.4 Sauvegarde

Les données sauvées : jours de répit par hameau, PNJ blessés (fin de blessure) et raid vivant
en cours (résolu au chargement).

## 4. Équilibrage (ADR 0002)

- **Cible :** en moyenne, un raid réussi **tous les 3 à 5 jours dans tout le monde**, pas par
  hameau. Pertes moyennes de 3 vivres, soit environ 7 repas : moins de 3 % de la production
  quotidienne des 10 hameaux.
- **Mesure :** un saut de 7 jours (`attendre 168`), puis `menace bilan` doit montrer : raids
  réussis entre 1 et 3, 0 repas sauté de plus que sans raids, aucun hameau sous le plancher.
- **Protections :**
  - plafond de 20 % par raid ;
  - plancher de 2 jours de repas ;
  - 3 nuits de répit ;
  - un seul raid par nuit dans le monde ;
  - la riposte des chasseurs.
- **Interdits :**
  - aucun raid ne vise le bois ou les herbes ;
  - aucun PNJ ne meurt ;
  - le brachiosaure n'est jamais concerné.

## 5. Debug et console

| Commande | Effet |
|---|---|
| `menace` | État par hameau : garde (feu, veillée, chasseurs), territoires menaçants proches, probabilité de cette nuit, répit. |
| `menace raid <hameau> [raptor\|ours]` | Force un raid **vivant** maintenant (instancie les prédateurs en lisière). |
| `menace simule <hameau>` | Résout un raid simulé tout de suite (vol, blessure, journal, faits). |
| `menace bilan [jours]` | Statistiques depuis le lancement : tentatives, raids, vivres volés, blessés. |
| `menace off\|on` | Coupe ou rallume les raids (tests d'autres systèmes). |

L'overlay **Tab** ajoute une ligne par hameau : « menace : 18 % cette nuit (feu ✓ veillée ✓ chasseurs 1) ».
Les logs sont préfixés `[Threat]` et filtrés par `GlobalDebugManager` (nouveau `DebugSystem.Threat`
ou réutilisation de `Ecosystem`).

## 6. Captures à produire (validation)

1. Raid vivant au Perche, vue depuis le feu : 2 raptors qui approchent du séchoir, la nuit.
2. Les mêmes raptors en fuite après un coup de fusil (étiquette debug « fuite »).
3. L'overlay Tab avec la ligne « menace » de 2 hameaux, l'un gardé et l'autre sans feu.
4. Un dialogue au matin où un PNJ parle du raid de la nuit.
5. La console `menace bilan 7` après un saut de 7 jours.

## 7. Découpage en lots

| Lot | Contenu | Dépend de |
|---|---|---|
| M1 | `HamletThreatConfig`, `HamletThreats` simulé : tirage, garde, vol plafonné, journal, faits, répit, sauvegarde, rattrapage des sauts. Console `menace`, `menace simule`, `menace bilan`. | — |
| M2 | État PNJ `Injured` : routine, humeur, soin par le guérisseur, dialogue. | M1 |
| M3 | Raid vivant : `TripMotive.Raid`, `StoresPoint`, spawn en lisière, fouille, fuite (fusil, torche), réactions des PNJ. Console `menace raid`. | M1 |
| M4 | Riposte des chasseurs (`HamletHunts` vise le territoire du raid) et quêtes nées d'un raid. | M1 |
| M5 | Événements pour la réputation (`RaidEvents`), effet provisoire (remise). Branchement réel quand la spec réputation sera posée. | M3 |
| M6 | Équilibrage : sauts de 7 jours, captures, réglages. | M1-M4 |

## 8. Questions ouvertes pour l'utilisateur

1. **Le joueur peut-il être la cible** d'un raid quand il dort dans un hameau (réveil en
   sursaut, morsure possible) ou bien le sommeil au hameau est-il toujours sûr ?
2. **Fréquence voulue** : un raid tous les 3 à 5 jours dans tout le monde, cela vous convient-il,
   ou voulez-vous plus de tension (tous les 1 à 2 jours) ?
3. **Blessure des PNJ** : un jour d'arrêt, cela vous va ? Et le joueur peut-il les soigner
   (bandage) contre de la réputation ?
4. **« Ne rien faire »** quand le joueur est témoin : doit-il coûter de la réputation ?
5. **Ours** : les inclure dès M1, ou rester sur les raptors au début ?
6. **Récompense provisoire** avant la réputation : remise chez les marchands, crédits, ou rien ?
7. **Palissades** : faut-il en ajouter aux hameaux exposés (aujourd'hui, 4 hameaux en ont une partielle) ?

## Décisions de l'utilisateur (2026-12-15)

1. **Dormir au hameau est toujours sûr.**
2. Fréquence : **un raid tous les 1 à 2 jours** dans le monde. Revoir les plafonds de vol et le répit par hameau pour ne pas vider l'économie (ADR 0002).
3. Blessés : un jour de repos. **Le joueur peut les soigner avec un bandage**, ce qui rapporte de la réputation.
4. **Ne rien faire ne coûte rien.**
5. **Raptors et ours dès le premier lot.**
6. **Pas de récompense provisoire** : on attend la réputation.
7. **Palissades à ajouter** aux hameaux les plus exposés.
