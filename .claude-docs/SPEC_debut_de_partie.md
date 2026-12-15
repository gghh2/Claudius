# SPEC — Début de partie guidé

> Statut : **proposition** (2026-12-14), à valider par l'utilisateur. Aucune ligne de code posée.
> Approuvé sur le principe : « début de partie guidé ». Cadre : ADR 0001 (survie, chasse, temps qui
> passe), direction artistique réaliste, aucune technologie visible, nom de la planète jamais écrit
> en dur (`WorldLore` : c'est le premier colon qui le donne).

## 1. Objectif

La première heure doit apprendre au joueur, **sans mur de texte**, ce qui fait le jeu :

| # | Savoir-faire | Systèmes existants |
|---|---|---|
| 1 | Se déplacer, sprinter, s'accroupir, caméra | `PlayerControllerCC`, `CameraFollow` |
| 2 | Parler à un PNJ piloté par l'IA (texte libre) | `AIDialogueManager`, `DialogueUI` |
| 3 | Chasser, puis dépecer une carcasse | armes 1 à 4, `HuntInteraction`, `Carcass` |
| 4 | Griller la viande au feu | `CampfireCooking`, `FireSeat` |
| 5 | Ramasser des matériaux, puis fabriquer (P) | points de collecte (C1), `CraftService`, `CraftPanel` |
| 6 | Lire le monde : PNJ (Tab), carte (M), carnet de faune (K) | `NPCDebugOverlay`, carte, `FaunaNotebook` |
| 7 | Passer le temps et dormir (H) | `TimeSkipPanel` |
| 8 | Sauvegarder | `SaveGameManager`, F5 |

Critère de réussite : un joueur qui n'a lu aucune aide sait faire les huit points au bout d'une
heure environ, et un joueur expérimenté peut tout couper dès le menu.

## 2. Principes

1. **Diégétique d'abord.** C'est un colon du hameau qui apprend au joueur, par ses mots à lui
   (dialogue IA) et par de petites missions. L'interface n'intervient que pour **nommer une touche**.
2. **Une aide au bon moment.** Une bulle n'apparaît que lorsque l'action devient possible
   (une carcasse à portée, un feu allumé, trois branches dans le sac), jamais en avance.
3. **Une phrase, une touche.** Une bulle fait au plus une ligne, avec la touche entre crochets :
   « [E] Dépecer ». Rien de plus.
4. **Rien d'obligatoire.** Le joueur peut ignorer le mentor, partir explorer, revenir plus tard.
   Les étapes se valident aussi si l'action est faite hors mission.
5. **Une aide vue est retenue.** Une aide n'apparaît qu'une fois, puis elle est marquée « vue ».
   On peut la passer, et toutes les remettre depuis Options.
6. **Aucun système neuf quand un système existe.** Missions par `QuestManager`, toasts par
   `NotificationManager`, invites par `InteractionPrompt`, libellés des touches par
   `ControlsReference`, retours du joueur par F7.

## 3. Le fil : un mentor et cinq petites missions

### 3.1 Arrivée

- Nouvelle partie : le joueur arrive **à pied, au bord d'un hameau**, au petit matin, sac léger.
  Il porte un couteau, une gourde vide, un silex et de l'amadou, et quelques crédits.
  Aucune navette, aucun écran de chargement « orbital ». Le contexte tient en une ligne de récit
  à l'écran noir, en fondu : « Vous arrivez au hameau après des jours de marche. »
  (*Question Q1 : d'où vient le joueur ?*)
- Le hameau d'arrivée est celui du `PlayerSpawnPoint` actuel ou du point retenu (Q2). Il doit
  avoir un feu commun, un chasseur, un séchoir à peaux et du gibier facile (lapins) à moins
  de 80 m.

### 3.2 Le mentor

- Un **PNJ existant** du hameau d'arrivée, de rôle chasseur ou chasseuse, choisi au moment de
  la population (pas un PNJ écrit à la main). Il reçoit un **rôle de mentor** dans son contexte IA :
  - un bloc court ajouté à son prompt (`NPCWorldContext`) : « Vous accueillez un nouvel arrivant.
    Étape en cours : … Vous pouvez lui expliquer comment faire, avec vos mots. » ;
  - le texte nomme l'étape et son but, jamais une touche : les touches restent dans les bulles.
- Son nom est marqué sur la carte et par l'invite habituelle « [E] Parler ». Un premier
  toast d'accueil l'indique : « Quelqu'un vous fait signe près du feu. »
- Le mentor reste un PNJ normal : routine, besoins, chasse simulée. Pendant le fil, sa routine
  le garde au hameau le jour (pas de départ en chasse lointaine avant la fin de l'étape 3).

### 3.3 Les missions (chaîne)

Les missions sont **scriptées**, pas générées par l'appel d'analyse : on les crée avec
`QuestManager.CreateQuestFromToken` à partir de jetons fixes, dans les types existants. Elles
apparaissent au journal (J) comme les autres, données par le mentor.

| Étape | Mission (journal) | Jeton / validation | Ce qu'elle apprend |
|---|---|---|---|
| 0 | — | parler au mentor (premier dialogue) | marcher, E, dialogue libre, A / R pour accepter |
| 1 | « Rapporter 3 branches et 2 fibres » | `FETCH` sur `branche` ×3 puis `fibre_vegetale` ×2 | points de collecte, E maintenu, inventaire (I) |
| 2 | « Fabriquer 4 flèches » | flèches fabriquées (événement `CraftService.OnCrafted`) | P, recettes à la main, manques en rouge |
| 3 | « Rapporter une peau de lapin » | `FETCH` sur `peau_lapin` | arc (3), accroupi (C), viser, dépecer (E maintenu), carnet K à la première rencontre |
| 4 | « Partager un repas au feu » | viande grillée puis mangée au feu commun | griller (E), s'asseoir, manger, faim et soif |
| 5 | « Passer la nuit à l'abri » | dormir avec H dans un lieu de repos du hameau | H, dormir, qualité du lieu ; sauvegarde proposée au réveil |

- Récompenses modestes (crédits, ou une gourde remplie), selon `QuestRewardScale`.
- À la fin de l'étape 5, le mentor « libère » le joueur. Il le dit avec ses mots, et le rôle de
  mentor est retiré de son contexte. Le joueur reçoit une entrée au journal d'aventure.
- Chaque étape se valide si l'action est faite **avant** qu'elle soit proposée : si le joueur a
  déjà fabriqué des flèches, l'étape 2 est cochée d'office et le mentor le remarque.
- **Refus ou abandon** : le mentor reprend le fil à la conversation suivante, sans insister
  (une phrase au plus). Aucune pénalité.

### 3.4 Ce que le fil ne couvre pas, laissé aux bulles

La carte (M), l'overlay Tab, le fusil, la nage, la boutique (B), F7 : ils sont appris par les
bulles contextuelles (§4) quand l'occasion se présente.

## 4. Bulles contextuelles (« premières fois »)

### 4.1 Forme

- Une **seule** bulle à la fois, en bas au centre, au-dessus de la barre d'action : le style de
  `InteractionPrompt`, avec un fond légèrement plus clair et une icône de touche.
- Texte : une ligne, verbe à l'infinitif, touche entre crochets, libellé tiré de
  `ControlsReference` (jamais une touche écrite en dur, pour suivre une éventuelle
  réassignation future).
- Durée : jusqu'à ce que l'action soit faite, ou 12 s, ou passée avec **Entrée** (ou un clic sur
  « Passer »). Passer une bulle la marque « vue ».
- Pas pendant un dialogue, un panneau ouvert, le passage du temps ou un combat
  (menace à moins de 15 m) : la bulle attend.
- Au plus une bulle neuve par tranche de 30 s, pour ne pas noyer le joueur.

### 4.2 Catalogue (premier jet)

| Id | Déclencheur | Bulle |
|---|---|---|
| `move` | début de partie, 3 s après le fondu | « [Z Q S D] Marcher   [Clic droit] Regarder » |
| `sprint` | 20 m parcourus | « [Maj] Courir (fatigue) » |
| `talk` | PNJ à portée d'invite pour la 1re fois | « [E] Parler, puis écrivez ce que vous voulez dire » |
| `quest_accept` | première mission proposée | « [A] Accepter   [R] Refuser » |
| `journal` | première mission acceptée | « [J] Journal de missions » |
| `gather` | point de collecte à portée | « [E] (maintenir) Ramasser » |
| `inventory` | premier objet ramassé | « [I] Inventaire » |
| `craft` | une recette devient possible pour la 1re fois | « [P] Fabriquer » |
| `weapon` | arc ou lance possédé, gibier à moins de 40 m | « [3] Arc en main   [C] S'accroupir pour approcher » |
| `aim` | arme en main | « Maintenir [Clic gauche] pour bander, relâcher pour tirer » |
| `fauna` | première espèce aperçue de près | « [K] Carnet de faune » |
| `skin` | carcasse à portée | « [E] (maintenir) Dépecer » |
| `cook` | viande crue dans le sac, feu allumé à portée | « [E] (maintenir) Griller la viande » |
| `eat` | faim sous 50 % avec de la nourriture | « [I] puis Consommer » |
| `drink` | soif sous 50 % près de l'eau | « [E] (maintenir) Boire   [X] Boire à la gourde » |
| `map` | sortie du hameau (100 m) | « [M] Carte » |
| `npc_view` | 3e PNJ rencontré | « [Tab] Voir ce que font les colons » (voir Q4) |
| `night` | première tombée de la nuit | « [T] Lampe   [H] Passer le temps » |
| `sleep` | fatigue sous 30 % | « [H] Dormir, mieux à l'abri ou près d'un feu » |
| `save` | après le premier sommeil, ou 20 min de jeu | « [F5] Sauvegarde rapide, ou Échap > Sauvegarder » |
| `shop` | premier marchand à portée | « [B] Boutique » |
| `bug` | 30 min de jeu (bulle discrète, une fois) | « [F7] Signaler un problème » |

Le catalogue est une table de données (une classe statique, comme les autres catalogues) :
id, déclencheur, texte, touches et priorité. On l'ajuste ici, pas dans le code des systèmes.

### 4.3 Déclencheurs

Ils viennent des systèmes qui savent déjà quand l'action devient possible. On ne fait pas de
sondage global : chaque système appelle `Hints.Offer("skin")` à l'endroit où il affiche
aujourd'hui son invite (carcasse, collecte, feu, PNJ, marchand). Le service ignore l'appel si
l'aide est déjà vue, désactivée, ou si une autre bulle est à l'écran.

## 5. Mémoire, réglages, reprise

- **Vu / pas vu** : par profil de joueur, pas par sauvegarde (`PlayerPrefs`, via
  `GameSettings`), un ensemble d'ids. Une nouvelle partie ne réaffiche pas ce que le joueur
  connaît déjà.
- **Progression du fil** (étape du mentor, id du PNJ mentor) : **dans la sauvegarde**, car elle
  est propre à la partie. Une partie chargée reprend à son étape.
- **Options > Jeu** :
  - « Aides contextuelles » : Activées / Désactivées ;
  - « Début de partie guidé » (nouvelle partie) : Oui / Non. Non = pas de mentor, missions
    libres dès le départ ;
  - bouton « Revoir toutes les aides » : vide la liste des aides vues (confirmation).
- **Écran nouvelle partie** : une case « Partie guidée » cochée par défaut, qui reprend le réglage.
- Les aides passées ou vues restent consultables dans Options > Commandes
  (`ControlsReference`, inchangé).

## 6. Retour du joueur (F7)

- Le rapport F7 ajoute au contexte `.md` l'étape du fil et la liste des aides vues : un bug
  signalé pendant le tutoriel sera reproductible.
- Console de dev : `aides` (liste vues / non vues), `aides reset`, `mentor <étape>` pour sauter
  directement à une étape.

## 7. Garde-fous

- **Le mentor IA peut dérailler** : il peut promettre une récompense inexistante, inventer une
  touche, ou proposer une autre quête par l'appel d'analyse. Parade :
  - pendant le fil, l'appel d'analyse ne crée **pas** de quête pour le mentor
    (les missions du fil sont les siennes) ;
  - le prompt interdit de citer des touches et des commandes ;
  - le texte de mission du journal reste le texte scripté.
- **Gibier absent** (écosystème, nuit) : l'étape 3 accepte toute peau, et le mentor donne un
  lieu de chasse tiré des zones réelles. Si aucun lapin n'existe à moins de 150 m au moment
  de l'étape 3, l'écosystème en fait apparaître deux (respawn local existant).
- **Mort pendant le fil** : réapparition au dernier lieu de repos, l'étape est conservée.
- **Nom de la planète** : jamais dans les textes scriptés. Seul le mentor (IA) peut le dire,
  comme tout PNJ.
- **Lore / DA** : pas de « briefing », pas de terminal, pas d'hologramme. La seule
  « interface » est la bulle de touche, en style rustique du thème.

## 8. Découpage en lots

| Lot | Contenu | Dépend de | Agent |
|---|---|---|---|
| **T1** | Service `Hints` (catalogue, file, une bulle, vue / passée, `PlayerPrefs`), widget de bulle, réglages Options, console `aides` | — | UI |
| **T2** | Branchement des déclencheurs dans les systèmes (collecte, carcasse, feu, PNJ, marchand, armes, vitals, horloge, carte) : un appel `Hints.Offer` par endroit | T1, C1 / C2 posés | survie + UI |
| **T3** | Fil du mentor : choix du PNJ à la population, état dans la sauvegarde, bloc de prompt par étape, blocage de l'analyse pendant le fil | — | IA / PNJ |
| **T4** | Les 5 missions scriptées (jetons fixes, validation par événements, validation anticipée), récompenses, entrée de journal d'aventure | T3 | quêtes |
| **T5** | Arrivée : écran noir et phrase, kit de départ, point d'arrivée, garantie de gibier | T3 ; Q1, Q2 | monde + survie |
| **T6** | Case « Partie guidée » au menu, F7 enrichi, passe de textes (une ligne chacun) | T1 à T5 | UI |
| **T7** | Test complet par l'utilisateur, en novice (Options > Revoir toutes les aides, nouvelle partie) | tout | utilisateur |

Ordre conseillé : T1 et T3 en parallèle, puis T2 et T4, puis T5 et T6. T1 + T2 seuls apportent
déjà de la valeur sans le mentor.

## 9. Questions pour l'utilisateur

1. **Arrivée** : le joueur arrive-t-il à pied d'un autre hameau (proposé), avec une caravane, ou
   est-il déjà un colon du hameau qui « reprend » une vie ? Et faut-il une phrase de récit à
   l'écran noir, ou rien du tout ?
2. **Lieu de départ** : garder le point actuel ou choisir le hameau le plus « didactique »
   (feu, séchoir, lapins proches) ?
3. **Mentor** : un PNJ tiré au hasard parmi les chasseurs du hameau, ou un PNJ fixe, présent
   dans chaque partie, avec un nom et un caractère stables ?
4. **Overlay Tab** : c'est aujourd'hui un outil de débogage (humeur, besoins, barres). Faut-il
   l'apprendre au joueur tel quel, en faire une version « joueur » plus sobre, ou le retirer
   du tutoriel ?
5. **Fusil** : le garder hors du tutoriel (arrive plus tard, cher), ou le montrer ?
6. **Difficulté** : le fil doit-il protéger le joueur (pas de prédateur près du hameau la
   première heure), ou laisser le monde tel quel ?
7. **Durée** : cinq étapes, environ une heure. Trop long, trop court ?
8. **Récompense finale** : simple fin de mentorat, ou un objet marquant (par exemple une lance
   offerte par le mentor) ?

## Décisions de l'utilisateur (2026-12-15)

1. Le joueur arrive **à pied d'un autre hameau**, avec une courte phrase de récit sur écran noir.
2. Départ dans **le hameau le plus didactique** (feu, séchoir, lapins proches).
3. **Mentor fixe**, présent dans chaque partie avec un nom et un caractère stables.
4. **L'overlay Tab reste hors du tutoriel** (outil de débogage).
5. **Fusil hors du tutoriel.**
6. **Le monde reste tel quel**, sans protection la première heure.
7. **Fil plus long** : ajouter la pêche, la boutique et une défense de hameau aux 5 étapes.
8. **Un objet offert par le mentor** à la fin.
