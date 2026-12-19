# SPEC — Quêtes en multijoueur (coop, hôte autoritaire)

> Statut : **proposée** le 2026-12-18 (lot `mp_quetes`, vague 2 du multi). Base : ETUDE_MULTIJOUEUR §3.6, §4.2,
> §7.5 ; ADR 0003 ; README_QUEST_SYSTEM / README_MARKER_SYSTEM ; code réel (QuestManager, QuestJournal,
> QuestObject, QuestZone, QuestTokenDetector, QuestProposalGuard, NPCQuestTurnIn, DialogueUI, GuidedStart).
> Chaque question a un **défaut appliqué** ; les options écartées sont notées pour arbitrage.

## 1. Principe

- **Un seul journal de quêtes, celui du groupe**, tenu par l'**hôte** (une seule `activeQuests` côté hôte,
  un seul `QuestJournal` qui fait foi). Les clients en ont un **miroir** en lecture.
- Les quatre modifications du journal sont des **méthodes « requête » uniques** (règle ADR 0003) :
  `AddQuest` (accepter), `UpdateQuestProgress` (objectif), `CompleteQuest` (rendre), `CancelQuest` (abandonner).
  En solo et chez l'hôte : appliquées comme aujourd'hui. Chez un client : transmises à l'hôte (RPC), qui
  **valide, applique** (avec le client comme « acteur ») et **diffuse** l'entrée à tous.
- **Solo strictement inchangé** : chaque crochet sort à son premier test (`NetSession.IsActive` faux).

## 2. Décisions (défauts appliqués)

| # | Question | Défaut | Options écartées |
|---|---|---|---|
| Q1 | Qui peut accepter une quête proposée à un joueur ? | **Le joueur qui parle au PNJ** (celui qui tient le verrou du PNJ). La quête entre dans le journal du groupe, marquée « acceptée par X ». | Vote du groupe ; acceptation par l'hôte seul. |
| Q2 | Un PNJ parlé par plusieurs joueurs ? | **Un joueur à la fois par PNJ** (verrou tenu par l'hôte, ETUDE §4.5 / §7.8). Les autres voient « en discussion avec X ». Hors de ce lot (lot dialogue). | Conversation de groupe (plus tard). |
| Q3 | Qui voit les quêtes ? | **Tous** : journal commun, onglets identiques chez chacun. | Journaux individuels ; mixte. |
| Q4 | Qui peut abandonner ? | **N'importe quel joueur** (coop entre amis) ; les autres reçoivent « X a abandonné la mission : … ». | Seulement celui qui a accepté, ou l'hôte. |
| Q5 | Progression partagée | **Oui** : n'importe quel joueur fait avancer n'importe quelle quête du groupe. L'hôte garde la **meilleure** progression reçue (elle ne recule jamais). | Progression par joueur. |
| Q6 | FETCH : quel inventaire ? | **Celui de qui ramasse.** Pour rendre, **le joueur qui rend doit porter la quantité** (comme en solo). La progression affichée est celle du meilleur porteur. Se passer les objets = don entre joueurs (étape 2, inventaire autoritaire). | Inventaire commun ; somme des inventaires (exige des inventaires répliqués). |
| Q7 | DELIVERY | **Le colis va à celui qui accepte** ; seul celui qui le porte peut livrer au destinataire. | Colis partagé. |
| Q8 | EXPLORE / OBSERVE | N'importe quel joueur qui atteint le lieu / observe l'espèce remplit l'objectif ; **n'importe quel joueur** rend compte au donneur. | Celui qui a accepté seulement. |
| Q9 | TALK / INTERACT / ESCORT | Le joueur qui parle à la cible / agit / escorte remplit l'objectif ; même règle de rendu. ESCORT : le PNJ escorté suit **celui qui l'a pris en charge** (étape 3, PNJ répliqués). | — |
| Q10 | HUNT | La bête vit chez l'hôte (faune autoritaire) ; n'importe quel joueur l'abat ; le trophée revient à qui dépèce ; il le rend. | — |
| Q11 | Rendu : récompense | **Crédits et objets au joueur qui rend.** Mémoire du donneur (IA), rumeur, réserves des hameaux : **chez l'hôte**, au monde. | Partage égal des crédits entre joueurs présents. |
| Q12 | Rendu : réputation | **Au groupe** (réputation des hameaux = monde, ETUDE §7.7). Inchangé : `ReputationSources` écoute `QuestCompleted` chez l'hôte. | Réputation par joueur. |
| Q13 | Suivi (quête suivie, marqueur HUD, carte) | **Par joueur, local** : chacun suit la quête qu'il veut. Une quête que **j'**accepte devient ma suivie ; celle d'un autre seulement si je n'en suis aucune. | Suivi commun. |
| Q14 | Notifications aux autres | Toast chez les **autres** joueurs : « X a accepté une mission : … », « X a rendu la mission à Y : … », « X a abandonné la mission : … », « Objectifs accomplis — retournez voir Y ». Pas de toast à l'acteur (il a déjà le sien). | Journal d'événements seulement. |
| Q15 | Joueur qui arrive en cours de partie | Il reçoit **tout le journal** (instantané) quelques secondes après le chargement de la scène, et suit la première quête en cours. | — |
| Q16 | Joueur qui part | **Ses quêtes restent au groupe** (journal commun) ; ce qu'il porte (objets FETCH, colis) part avec lui. Si le colis d'une DELIVERY est parti, n'importe qui peut l'abandonner. | Annuler ses quêtes à son départ. |
| Q17 | Hôte qui part | Fin de partie pour tous (pas de migration d'hôte, ETUDE §4.6). Le journal est dans la sauvegarde de l'hôte. | — |
| Q18 | Génération IA | **Chez l'hôte seul** (`IAIProvider`) : appel de chat et appel d'analyse B2, `QuestTokenDetector`, `QuestProposalGuard`. Le client reçoit la proposition (texte + identifiant) et répond « accepter » ; l'hôte crée la quête à partir de **sa** proposition. | IA par joueur. |
| Q19 | Sauvegarde | **Journal = monde** (`WorldSaveData.questData`, déjà le cas), sauvé par l'hôte. **Suivi = personnage** : le `isTracked` actuel est celui de l'hôte ; le suivi des autres va dans `CharacterSaveData` à l'étape 4. « Acceptée par » : non sauvé en v1. | — |
| Q20 | Début guidé (mentore, quêtes GUIDED) | **Hôte seul**, nouvelle partie seulement (déjà gardé par `GuidedStartAdapters`). Les quêtes GUIDED **ne sont pas partagées** (ni journal, ni notices). Un client qui arrive reçoit plus tard un court accueil (ETUDE §7.10). | Début guidé pour chaque joueur. |
| Q21 | Plafond de quêtes actives | **Celui du groupe** (`maxActiveQuests` de l'hôte). | Par joueur. |
| Q22 | Concurrence (deux joueurs rendent la même quête) | **Le premier arrivé chez l'hôte gagne** ; l'autre reçoit « Cette mission est déjà rendue ou abandonnée. ». | — |

## 3. Flux réseau (implémenté, lot `mp_quetes`)

- **Objet réseau** : `NetQuestJournal` (NetworkBehaviour) posé sur `Resources/Network/NetSessionState`
  (avec `NetRoster`), spawné par l'hôte à l'ouverture de la session, gardé au changement de scène.
- **Règles** : `QuestNetSync` (statique). Données : `NetQuestEntry`, `NetQuestToken` (`INetworkSerializable`).
- Client → hôte : `AcceptRpc(token, donneur)`, `ProgressRpc(id, n)`, `CompleteRpc(id)`, `CancelRpc(id)`,
  `RequestSnapshotRpc`.
- Hôte → clients : `UpsertRpc(entrée, acteur, changement)`, `SnapshotBegin/EndRpc`, `NoticeRpc`,
  `RefusedRpc` (au demandeur), `CreditsRpc` (au joueur qui rend).
- L'hôte vérifie toutes les 2 s une empreinte du journal : un changement fait hors des méthodes (chargement
  de sauvegarde) est renvoyé en entier.
- Validation hôte : quête connue et en cours ; progression bornée à `[0, max]` et croissante ; acceptation
  refusée si doublon (`QuestEquivalence`) ou plafond atteint (le client retire alors sa copie locale).

## 4. Pont provisoire (avant le monde synchronisé)

Tant que l'étape 3 n'est pas faite, chaque machine a **son propre monde** (PNJ, faune, objets au sol).
Pour que les quêtes restent jouables à plusieurs :
- Le client **reconstruit dans son monde** les objets des quêtes du groupe (« copies locales », depuis le token
  envoyé par l'hôte) : chacun peut ramasser, parler à la cible, explorer, livrer chez lui.
- Ses accomplissements remontent à l'hôte par les requêtes ; la quête finie, les copies locales et les objets de
  quête marqués à son nom disparaissent chez tous.
- **HUNT** : jamais copiée chez le client (la faune du client n'est pas celle de l'hôte ; sa propre faune
  l'annulerait à tort). Seule la bête de l'hôte compte.
- Le client a encore **sa propre IA** pour parler aux PNJ (le lot dialogue fera passer l'IA chez l'hôte) :
  en attendant, l'hôte accepte le token que le client envoie.
- Limite connue : un client qui rend une FETCH retire ses objets **avant** la réponse de l'hôte ; si l'hôte
  refuse (déjà rendue), les objets sont perdus (inventaire autoritaire = étape 2).
- Limite connue : les objets de quête de l'hôte et du client ne sont pas aux mêmes endroits (tirage local).

## 5. Ce qui dépend de la synchro du monde (étape 3)

- **Objets de quête au sol** (FETCH, TREASURE, marqueurs EXPLORE) : spawnés par l'hôte seul en
  `NetworkObject`, visibles des joueurs proches ; ramassage = requête (`TryPickUp`) → inventaire du joueur.
  Supprime les copies locales.
- **PNJ** : cibles TALK / DELIVERY, PNJ temporaires de quête, ESCORT (suivre un joueur précis), marqueur « ? »
  de rendu (`NPCQuestTurnIn` doit tester le joueur qui regarde, pas « le » joueur), verrou de dialogue.
- **Zones** (`QuestZone`, `ExploreQuestArea`) : détection « un joueur est entré » pour **chaque** joueur
  (aujourd'hui « le » joueur) — côté hôte, sur les positions des avatars.
- **Faune** : HUNT et OBSERVE sur la faune de l'hôte (observation faite par un client = requête).
- **Dialogue IA chez l'hôte** : proposition de quête identifiée côté hôte, acceptation par identifiant.
- **Inventaire autoritaire (étape 2)** : rendu FETCH / DELIVERY validé par l'hôte sur l'inventaire du joueur
  qui rend ; dons entre joueurs.
- **Sauvegarde (étape 4)** : suivi par personnage, « acceptée par », quêtes des joueurs qui reviennent.

## 6. Hors périmètre

- Conversation de groupe avec un PNJ ; partage des crédits ; quêtes individuelles privées.
