# Étude — Claudius en multijoueur coopératif

> Étude de faisabilité et de conception, **sans implémentation**. Rédigée le 2026-12-15 sur l'état
> du code non commité du 15 déc. (Unity 6000.3.8f1, URP 17.3, Input Manager legacy).
> Cible : une partie hébergée sur le PC d'un joueur (hôte), rejointe en LAN ou en pair à pair par
> Internet. Les chiffres « N fichiers » viennent de recherches `grep` sur `Assets/Scripts` (hors
> `Editor/` et `unity-bridge/`) : **454 fichiers `.cs`, environ 97 000 lignes**.

---

## 1. Résumé

> **Principe posé par l'utilisateur :** coopération dans **un seul monde partagé**. Le temps, le
> monde, les hameaux et la faune sont communs à tous les joueurs (« si le temps avance pour l'un,
> il avance pour l'autre »). Il n'y a pas de temps séparé ; seule la manière de déclencher un saut
> de temps à plusieurs est à décider (section 7.2).

- **Faisable, mais cher.** Le jeu a été écrit pour un seul joueur à tous les étages : 51 fichiers
  cherchent « le » joueur par `FindFirstObjectByType<PlayerControllerCC>()`, environ 55 singletons
  `Instance` vivent en `DontDestroyOnLoad`, 15 fichiers écrivent `Time.timeScale`, et la sauvegarde
  mêle monde et personnage dans un seul `SaveData`.
- **Bonnes nouvelles.** Plusieurs choix récents vont dans le bon sens : horloge de jeu
  (`GameClock`) qui avance en temps non mis à l'échelle, saut de temps par rattrapage en bloc
  (`ITimeSkipListener`), réserves de hameau à point d'entrée unique (`HamletStores.Add / TryTake`),
  faune à LOD autour du joueur (bulle de 170 / 230 m, 50 à 60 animaux vivants), IA derrière
  `IAIProvider`. Le moteur de sauvegarde fournit déjà une sérialisation complète de l'état du monde,
  réutilisable pour l'arrivée d'un joueur.
- **Recommandation technique :** Netcode for GameObjects **2.x** + Unity Transport + Unity
  Relay / Lobby (Multiplayer Services), avec un hôte autoritaire. Alternative crédible : FishNet.
- **Ampleur :** de l'ordre de **3 à 6 mois** de travail concentré pour une coop 2 à 4 joueurs
  jouable de bout en bout, dont 3 à 5 semaines de refactoring « prêt pour le multi » utile même en
  solo.
- **À décider maintenant** (section 7) : nombre de joueurs, temps partagé et sommeil collectif,
  journal de quêtes commun ou non, où vit le personnage. Ces choix orientent le refactoring préalable.

---

## 2. Choix technique pour Unity 6

### 2.1 Comparatif

| Solution | Coût | Hôte-client sur PC joueur | LAN | Internet (NAT) | Maturité Unity 6 | Monde ouvert |
|---|---|---|---|---|---|---|
| **Netcode for GameObjects 2.x** + Unity Transport + **Relay / Lobby** | Gratuit ; Relay : 50 CCU moyens/mois et ~3 Gio/CCU gratuits, puis ~0,16 $/CCU et ~0,09 $/Gio (US/EU) | Oui (mode Host natif) | Oui, connexion IP directe par UTP | Relay Unity (pas de NAT punch, tout passe par le relais) + Lobby pour les codes de partie | 1st party, supporté sur 6000.3. **NGO 3.0 exige Unity 6.7** et Netcode for Entities ; la branche 2.x reste maintenue pour les éditeurs antérieurs | Visibilité par objet (`CheckObjectVisibility`, `NetworkShow/Hide`) à coder soi-même |
| **FishNet** (4.7.x, Asset Store / GitHub) | Gratuit (version Pro optionnelle) | Oui (client-host) | Oui (Tugboat, découverte LAN) | Pas de relais propriétaire : Steam (FishySteamworks / Facepunch) ou transport UTP communautaire vers Unity Relay | Unity 6 LTS déclaré entièrement supporté ; builds récentes faites sur 6000.3 | **Observer conditions intégrées** (distance, grille, scène) : le meilleur outil d'intérêt « clé en main » |
| **Mirror** | Gratuit (MIT) | Oui | Oui (KCP, découverte LAN) | Transports Steam (FizzySteamworks / FizzyFacepunch), Epic, ou relais tiers | Très mature, Unity 6 annoncé depuis oct. 2024, publication mensuelle | Interest management par grille / distance fourni |
| **Photon Fusion 2** (Host Mode) | 100 CCU gratuits (dev + soft launch), puis 125 $/mois pour 500 CCU | Oui, mais **le trafic passe toujours par le cloud Photon** | Non natif (nécessite le cloud) | Oui, par le cloud Photon (relais + punch) | Mature (Fusion 2.1.x, Unity 6.0 / 6.3 cités) | Très bon (Area of Interest), mais modèle « tick + prédiction » à adopter partout |
| **Photon PUN 2** | Idem tiers Photon | Pas d'hôte autoritaire (master client) | Non | Cloud Photon | En maintenance, déconseillé pour un nouveau projet | Faible |
| **Steamworks P2P** (Facepunch.Steamworks, Steam Datagram Relay) | Gratuit si le jeu est **sur Steam** (100 $ de Steam Direct) | Ce n'est **qu'un transport** : à coupler avec NGO, Mirror ou FishNet | Oui (via Steam ou transport LAN en parallèle) | Excellent : punch + relais SDR de Valve, IP masquées, invitations d'amis | Facepunch.Steamworks stable mais peu actif ; l'ancienne API P2P est dépréciée au profit de `SteamNetworkingSockets` | n/a |

Sources vérifiées le 2026-12-15 : documentation NGO (`docs.unity3d.com`, paquet 2.x, annonce
« NGO 3.0.0 is now available » sur discussions.unity.com), pages Asset Store FishNet / FishNet Pro
(4.7.3R du 4 sept. 2026, 4.7.4R Pro du 16 oct. 2026), changelog Mirror, tarifs Unity Gaming
Services (Relay) et Photon (blog « Free 100 CCU for Fusion and Quantum »), documentation Steamworks
SDR et wiki Facepunch. **Vérifier la version 2.x exacte dans le Package Manager** avant de démarrer :
les sources citent 2.11.x en version publiée et 2.13 en préversion.

### 2.2 Recommandation

**NGO 2.x + Unity Transport + Multiplayer Services (Relay, Lobby).**

1. **Hôte sur PC joueur et coop 2 à 4** : c'est exactement le cas d'usage de NGO en mode Host.
2. **LAN et Internet avec le même code** : UTP en IP directe pour le LAN, UTP + Relay pour
   Internet ; on change l'allocation, pas le jeu. Le code de partie Lobby/Relay remplace la saisie
   d'IP et contourne tous les NAT (pas de punch à réussir).
3. **Coût nul à l'échelle visée** : une coop de 4 avec un public modeste reste dans les 50 CCU
   gratuits. La bande passante d'un monde coop bien filtré (section 4.4) est faible.
4. **Outillage Unity 6** : *Multiplayer Play Mode* (jusqu'à 4 joueurs virtuels dans l'éditeur) et
   *Multiplayer Tools* (profiler réseau) — utiles pour un projet testé uniquement en Play mode.
5. **Risque connu, à assumer** : NGO 3.0 change de fondation (Netcode for Entities) et exige
   Unity 6.7. Rester sur 6.3 LTS + NGO 2.x est soutenu ; une montée à 6.7 imposera une migration NGO.

**Alternative : FishNet**, à préférer si l'utilisateur veut (a) aucune dépendance aux services
Unity (compte, projet cloud, Unity Authentication) ou (b) une sortie Steam avec invitations
d'amis. Son système d'observateurs par distance colle bien à un monde de 9 km². Coût : moins de
documentation officielle, communauté plus petite.

**Écartés** : Photon (abonnement dès le succès, cloud obligatoire même en LAN, paradigme Fusion
très intrusif dans un code déjà volumineux) ; PUN (pas d'autorité d'hôte, en fin de vie) ; Mirror
reste valable mais n'apporte rien de décisif face à FishNet ou NGO. **Steam SDR** est à garder
comme second transport le jour d'une sortie Steam (existe pour NGO, Mirror et FishNet).

---

## 3. Audit du code : ce qui casse en multijoueur

### 3.1 Le joueur unique (bloquant n°1)

| Motif | Fichiers | Exemples |
|---|---|---|
| `FindFirstObjectByType<PlayerControllerCC>()` | **51** | `Ecosystem/EcosystemManager.cs` (`TryGetPlayerPosition`), `UI/Navigation/UnifiedUIManager.cs` (`DisablePlayerControl`), `Time/TimeSkipDirector.cs`, `Companion/CompanionController.cs` |
| Recherche du joueur au sens large (type, tag `Player`, `CompareTag`) | **73** | perception des créatures, quêtes de zone, PNJ, audio |
| `PlayerInventory.Instance` | 32 | `Inventory/PlayerInventory.cs`, boutique, craft, quêtes FETCH, `NPCGifts` |
| `PlayerVitals.Instance` | 19 | `Survival/PlayerVitals.cs`, `SurvivalHUD`, `CreatureBrain.Defend.cs` (morsures) |
| `PlayerEquipment.Instance` | 19 | `Economy/PlayerEquipment.cs`, armes, jumelles |
| `PlayerWallet.Instance` | 11 | `Player/PlayerWallet.cs`, `Shop/ShopUI.cs` |
| `Camera.main` | 58 | `Player/CameraFollow.cs`, marqueurs, bulles PNJ, `InteractionAim` |
| `Input.Get*` (Input Manager legacy) | 40 | contrôleur, armes, pêche, UI |

Le joueur est **posé dans `Game.unity`** (pas instancié). En réseau, il devient un prefab
instancié par joueur ; chaque script ci-dessus doit savoir s'il parle du **joueur local** (HUD,
caméra, input) ou de **n'importe quel joueur** (perception, menace, zone de quête). Les singletons
`PlayerVitals`, `PlayerInventory`, `PlayerEquipment`, `PlayerWallet`, `PlayerWeapon`, `WeaponHUD`,
`SurvivalHUD`, `InventoryUI` doivent devenir des composants **par joueur** (sur le prefab), avec un
accès `LocalPlayer.Vitals` côté UI.

**Ampleur : 80 à 100 fichiers touchés**, la plupart mécaniquement (remplacer la recherche par un
registre de joueurs).

### 3.2 `Time.timeScale` et les pauses

- **15 fichiers écrivent `Time.timeScale`**, dont `UI/Navigation/UnifiedUIManager.cs` (panneaux
  `blocksGameplay` → 0), `Shop/ShopUI.cs`, `SaveSystem/SaveMenuIntegration.cs`,
  `Debug/DevConsole.cs`, `Debug/BugReport/BugReporter.cs`, `UI/PauseMenuUI.cs`,
  `Time/TimeSkipDirector.cs` ; 29 fichiers le lisent.
- Le **dialogue IA met le monde en pause** (`AIDialogueManager.cs` l. 629 le commente : coroutines
  en `WaitForSecondsRealtime` parce que `timeScale = 0`).
- `GameClock` avance en `Time.unscaledDeltaTime` et a son propre `Pause()` : il est déjà découplé.

En multi, **personne ne peut geler le monde** : `timeScale` reste à 1 chez l'hôte (sinon toute la
simulation s'arrête pour tous). Il faut un service unique `GamePause` qui, en multi, ne bloque que
l'input local et ouvre le panneau, et un drapeau « joueur occupé » répliqué (les créatures
peuvent l'attaquer ou non selon la décision de design 7.6). 50 fichiers utilisent `Time.deltaTime`
et 11 des `WaitForSeconds` : ils restent valides tant que `timeScale` vaut 1.

### 3.3 Saut de temps et sommeil

`Time/TimeSkipDirector.cs` (lapse visuel 3-5 s, fondu, commit) et `TimeSkipBus` avec 9
écouteurs : `EcosystemManager`, `FishStocks`, `HamletStoresKeeper`, `NPCNeeds.TimeSkip`,
`NPCRoutine.TimeSkip`, `HamletThreats`, `TravellingMerchant`, `PlayerVitals`, `GameClock`.

- Le **commit est un calcul hôte pur** : excellent pour le réseau. Il suffit que l'hôte l'exécute
  puis renvoie aux clients un **instantané** du monde (même chemin que l'arrivée d'un joueur, 3.10).
- Ce qui casse : le déclenchement (un joueur seul ne peut pas avancer l'heure des autres),
  `CanSkip` (prédateur proche **d'un** joueur), `PlayerVitals` (rattrapage par joueur, avec la
  qualité de couchage de chacun), et la **mort** qui ajoute +6 h (`PlayerDeathFlow`) : impossible
  à plusieurs, à remplacer par un réveil sans saut.
- Le temps étant commun à tous (monde partagé), le saut devient un acte **collectif** : tous au
  lit, ou vote (section 7.2).

### 3.4 Faune et PNJ

- **Faune** : `Ecosystem/EcosystemManager.cs` fait déjà du LOD : simulation abstraite par
  territoire (`EcosystemModel`, `System.Random(seed)`), animaux vivants seulement autour du joueur
  (`spawnRadius` 170 m, `despawnRadius` 230 m, `maxLiveAnimals` 60). Tout est indexé sur **une**
  position (`TryGetPlayerPosition`, `IsFarFromPlayer`, `IsNearPlayer`, `CanRecolonize`). Il faut
  une **union de bulles** (une par joueur) et un plafond global ou par bulle. `Carcass.cs` se
  détruit « loin du joueur » : même correction.
- `Creatures/CreatureBrain*.cs`, `CreaturePerception`, `PlayerHuntTarget`, `PlayerHuntability`,
  `FaunaAlarm` : les cibles « joueur » sont uniques (7 fichiers). Il faut une cible par joueur.
- **PNJ** : 29 PNJ en `Rigidbody` (`NPC/NPCMovement.cs`), routine riche (`NPCRoutine.*.cs`, 15
  fichiers partiels), besoins, chasse (`NPC/Hunting/HamletHunts.cs`), menaces
  (`NPC/Threats/HamletThreats*.cs`). Ils sont simulés partout, pas de LOD lié au joueur : **simple à
  garder sur l'hôte**. Côté client : corps kinématiques, position + animation répliquées.
- **Coût hôte** : jusqu'à 4 bulles × 60 animaux = 240 créatures vivantes avec perception et
  locomotion ; c'est le premier risque de performance de l'hôte (à mesurer, prévoir un plafond
  global ~120 et des bulles fusionnées quand les joueurs sont proches).

### 3.5 Appels IA

- `AI/Providers/AIService.cs` résout le provider (`OpenAIProvider`, `OllamaProvider`,
  `OpenAICompatibleProvider`, `MockAIProvider`) ; `AI/Core/AIDialogueManager.cs` (1 600 lignes)
  orchestre chat + analyse (architecture B2), `QuestTokenDetector`, actions
  (`AI/Actions/NPCDialogueActions.cs`, `NPCGifts`), mémoire (`AI/Memory/NPCMemoryStore.cs`).
- **Règle : seul l'hôte appelle le LLM.** Le client envoie sa phrase par RPC, l'hôte construit le
  prompt (il détient l'état du monde), appelle le provider, applique les effets (quête, don,
  boutique) et renvoie la réplique. Bénéfice : un client n'a **jamais besoin de clé**, et Ollama
  local fonctionne pour tous si l'hôte l'a.
- Ce qui casse : `NPCMemoryStore` est indexé par PNJ seulement, et le prompt parle « du joueur »
  sans identité (aucun `playerName` dans `AI/`). Il faut un **nom de joueur** dans le contexte
  (`PlayerAppearance`, `PlayerWhereabouts`, `NPCWorldContext`) et une mémoire par couple
  (PNJ, joueur). `ConversationHistory` idem.
- ⚠️ Rappel du STATE : la clé OpenAI est compilée dans le build (`APIConfig`). Le multi ne règle pas
  ce problème : même l'hôte ne doit pas l'embarquer en clair. Solution propre : clé saisie par
  l'hôte (BYOK) ou proxy serveur.

### 3.6 Quêtes

`Quest/QuestManager.cs` tient **une** liste `activeQuests`, `QuestJournal` un seul journal,
`QuestObject` / `QuestZone` testent « le » joueur, `NPCQuestTurnIn` rend au joueur unique,
`Quest/GuidedStart/*` (début guidé, ~1 250 lignes) suppose un seul joueur. 16 fichiers utilisent
`QuestManager.Instance`. Le plus simple et le plus coopératif : **journal de groupe** tenu par
l'hôte (décision 7.5), récompenses à celui qui rend ou partagées.

### 3.7 Sauvegarde

`SaveSystem/SaveGameManager.cs` (1 450 lignes) écrit un `SaveData` de 31 blocs. Séparation
nécessaire :

- **Monde (hôte)** : `clockData`, `npcData`, `ecosystemData`, `hamletStoresData`,
  `reputationData` (par hameau… mais la réputation est envers *qui* ?), `huntsData`, `threatsData`,
  `shopStockData`, `gatherNodesData`, `playerFiresData`, `fishStocksData`, `merchantData`,
  `rumorData`, `worldLoreData`, `questData` (si journal commun), `conversationsData`.
- **Personnage (par joueur)** : `playerData`, `vitalsData`, `inventoryData`, `walletData`,
  `equipmentData`, `weaponData`, `companionData`, `journalData`, `loreData`, `discoveryData`,
  `explorationData`, `faunaNotebookData`, `guidedStartData`.

`TimeSkipDirector` sauve après un sommeil de 4 h : en multi, c'est l'hôte qui sauve tout.
`RestoreScope` et `GameLoadingManager` chargent une scène puis restaurent : en multi, seul l'hôte
restaure ; les clients reçoivent l'instantané.

### 3.8 Économie et réserves

Point fort : `NPC/HamletStores.cs` est la seule source de vérité, avec `Add` / `TryTake` et
l'événement `Changed` (ADR 0002). Il suffit d'en faire un état hôte et de répliquer les quantités
(4 ressources × ~8 hameaux, quelques octets) sur `Changed`. `ShopStock`, `EquipmentStock`,
`AmmoStock`, `ConsumableStock`, `FishStocks` : même schéma. Les **achats et ventes** deviennent des
requêtes client → hôte (`ServerRpc`) validées par l'hôte (stock, prix, porte-monnaie).
`PlayerWallet` par joueur. La réputation (`NPC/Reputation/HamletReputation.cs`) doit choisir :
réputation du groupe ou par joueur (décision 7.7).

### 3.9 Physique et CharacterController

- `Player/PlayerControllerCC.cs` (920 lignes, marche, sprint, saut, nage, accroupi) : en coop on
  garde **l'autorité du propriétaire sur son mouvement** (transform « owner authoritative »), sans
  prédiction serveur. Pas de triche à craindre entre amis ; c'est le choix le moins coûteux.
- Projectiles (`Player/Weapons/Arrow.cs`, `ThrownSpear.cs`, `Gunshot.cs`, `WeaponHits.cs`) : le
  tireur voit un projectile cosmétique immédiat, **l'hôte décide du coup** (`CreatureLife.TakeDamage`)
  et réplique la mort de l'animal. Les `Carcass` deviennent des objets réseau.
- `NPCMovement` (Rigidbody) et `CreatureLocomotion` (raycasts sol, `GroundSnap`) tournent sur l'hôte ;
  chez le client, simple interpolation de transform.
- Collisions joueur-joueur : `CreatureLocomotion` ignore déjà les `CharacterController` ; à vérifier
  pour la poussée entre joueurs.

### 3.10 Aléatoire et arrivée d'un joueur

- 76 fichiers utilisent `UnityEngine.Random`, 9 `System.Random`. **Aucune exigence de déterminisme**
  si l'hôte simule seul et ne réplique que les résultats. Exception : les effets purement visuels
  (empreintes `CreatureFootprints`, herbe `GrassTrampleSystem`, ambiance `Ambience*`, lucioles)
  restent locaux et non synchronisés, c'est acceptable.
- **Arrivée d'un joueur** : envoyer l'état « monde » de la sauvegarde (section 3.7) sérialisé en
  JSON, compressé, découpé (plusieurs dizaines à centaines de Ko), puis instancier les objets réseau
  proches. C'est le même code que pour le resync après un saut de temps.
- Objets du monde à état : feux (`PlayerCampfires`), nœuds de cueillette (`GatherNodes`), carcasses,
  objets de quête, sac de mort (`DeathBag`), camp (`PlayerCamp`), sièges (`SeatIndex`), ponton.

### 3.11 Autres points

- **55 fichiers en `DontDestroyOnLoad`** : le `NetworkManager` doit l'être aussi ; les managers
  monde deviennent « hôte seulement » ou « répliqués ». Ceux qui détiennent un état joueur
  (`PlayerInventory`, `PlayerVitals`, `PlayerWallet`, `PlayerEquipment`) sortent du modèle singleton.
- `CompanionController` : un compagnon par joueur.
- Audio : `AudioDistanceManager` (zoom caméra), `PlayerEars` : locaux, OK. Sons émis par les autres
  joueurs (pas, tirs) à déclencher par RPC.
- `PlayerPrefs` (18 fichiers) : réglages locaux, OK ; le backend IA (`ai_backend`) n'a de sens que
  chez l'hôte.
- `DevConsole`, `BugReporter`, consoles de debug (`HamletStoresConsole`, `FishConsole`…) : hôte
  seulement.

### 3.12 Synthèse de l'ampleur

| Domaine | Fichiers touchés (est.) | Difficulté |
|---|---|---|
| Joueur unique → joueurs multiples, local vs distant | 80-100 | Mécanique mais massive |
| Pauses / `timeScale` | ~15 | Faible |
| Saut de temps / sommeil / mort | ~12 | Moyenne (design) |
| Faune (bulles multiples, cibles, carcasses) | ~20 | Élevée (perf hôte) |
| PNJ (réplication visuelle, interactions) | ~25 | Moyenne |
| IA (RPC, identité, mémoire par joueur) | ~15 | Moyenne |
| Quêtes et début guidé | ~20 | Moyenne à élevée |
| Sauvegarde (monde / personnage, instantané) | ~35 classes `*SaveData` | Moyenne |
| Économie, boutiques, réserves | ~15 | Faible à moyenne |
| UI (HUD local, panneaux non bloquants, lobby) | ~25 | Moyenne |

**Total : environ 200 à 250 fichiers sur 454**, soit près de la moitié du code d'exécution.

---

## 4. Architecture cible

### 4.1 Principe

**Hôte autoritaire** (« listen server ») : l'hôte joue et simule le monde ; les clients envoient
des intentions et affichent l'état répliqué. Seule exception : chaque joueur possède son propre
mouvement.

### 4.2 Qui simule quoi

| Élément | Simulé chez | Répliqué | Fréquence / mode |
|---|---|---|---|
| Position, rotation, animation du joueur | **Propriétaire** | À tous (si proches) | 15-20 Hz, interpolation |
| Vitals, inventaire, porte-monnaie, équipement | Hôte (état), propriétaire (affichage) | Au seul propriétaire | Sur changement |
| Arme en main, objets dans le dos | Propriétaire | À tous | Sur changement |
| Heure (`GameClock`), météo future | Hôte | À tous | 1 Hz + au saut |
| PNJ : position, animation, état de routine, bulles | Hôte | Aux joueurs proches | 10 Hz position, événements |
| Besoins, réserves, réputation, menaces | Hôte | Résumé aux clients (HUD, panneaux) | Sur `Changed` |
| Faune vivante | Hôte | Aux joueurs proches | 10 Hz, interpolation |
| Faune abstraite (`EcosystemModel`) | Hôte | Jamais (sauf carnet / debug) | — |
| Carcasses, feux, objets au sol, sac de mort | Hôte | Aux joueurs proches | Spawn / despawn + état |
| Quêtes | Hôte | À tous (journal commun) | Sur changement |
| Dialogue IA | Hôte | Au joueur qui parle (+ proches, option) | Par réplique |
| Visuels (herbe, empreintes, ambiance, eau) | Chaque client | Non | — |

### 4.3 Flux d'une action (exemple : vendre une peau)

Client → `ServerRpc SellRequest(itemId, npcId)` → hôte vérifie distance, inventaire, stock →
modifie `PlayerInventory` du vendeur, `PlayerWallet`, `ShopStock`, `HamletStores` → réplique les
changements. Le client n'écrit jamais l'état monde. Ce schéma vaut pour cueillette, dépeçage,
craft, dons, quêtes.

### 4.4 Zone d'intérêt (interest management)

**Indispensable sur 9 km²** : deux joueurs peuvent être à 3 km l'un de l'autre, et rien ne sert
d'envoyer les PNJ du Gué à un joueur dans les ruines.

- Règle simple : un objet réseau est visible d'un client s'il est à moins de **250 m** de son
  joueur (aligné sur le `despawnRadius` de 230 m de la faune). Avec NGO, `CheckObjectVisibility`
  réévalué ~1 fois par seconde ; avec FishNet, `DistanceCondition` natif.
- La faune vivante existe déjà seulement dans les bulles : elle est naturellement filtrée.
- Ordre de grandeur de trafic par client : 1 joueur distant + 15 PNJ + 40 animaux à 10 Hz × ~20
  octets ≈ **10-15 Ko/s**, plus les événements. Négligeable en LAN, raisonnable en Relay.
- Pas besoin de partitionner les scènes : les 8 tuiles de terrain sont statiques et identiques
  chez tous (même build).

### 4.5 Dialogues IA à plusieurs

- Un PNJ en conversation est **réservé** par un joueur (verrou hôte) ; un second joueur voit « en
  discussion avec X » ou peut **rejoindre** la conversation (option 7.8).
- Le PNJ ne s'arrête plus le monde : il se tourne vers le joueur (`NPCInteractionFocus`), la
  routine reprend à la fin, comme aujourd'hui.
- Le prompt reçoit le nom de l'interlocuteur et, si d'autres joueurs sont présents, leur nom.
- La mémoire distingue « ce que X m'a dit » ; les faits sur le monde (`NPCFactExchange`) restent
  communs.
- File d'attente côté hôte : les appels LLM se font en parallèle (OpenAI) ou en série (Ollama local
  sur la machine de l'hôte, qui joue en même temps : **risque de latence et de framerate** pour
  l'hôte si son GPU sert aussi le modèle 7B).

### 4.6 Session

Menu principal → « Héberger » (choix de la sauvegarde, LAN ou Internet) ou « Rejoindre » (code
Lobby/Relay, ou découverte LAN). L'hôte charge `Game.unity`, restaure le monde ; chaque client
charge `Game.unity` sans restaurer, reçoit l'instantané, puis son personnage. Départ de l'hôte =
fin de partie pour tous (pas de migration d'hôte en v1).

---

## 5. Plan par étapes

Estimations en semaines de travail concentré (un développeur assisté d'agents, tests en Play
mode via *Multiplayer Play Mode*). Chaque étape se teste seule.

### Étape 0 — Refactoring « prêt pour le multi » (3 à 5 semaines, utile en solo)

1. **Registre de joueurs** : `PlayerRegistry` (`Local`, `All`, `Nearest(pos)`) remplace les 51
   `FindFirstObjectByType<PlayerControllerCC>()`. Gain solo : plus de recherches coûteuses, ordre
   d'initialisation explicite.
2. **Service de pause unique** (`GamePause.Request / Release`) remplace les 15 écritures de
   `Time.timeScale`. Gain solo : fin des gels oubliés (`ShopUI` l. 51 corrige déjà un cas).
3. **Composants joueur sans `static Instance`** : `PlayerVitals`, `PlayerInventory`,
   `PlayerEquipment`, `PlayerWallet`, `PlayerWeapon` accessibles par `PlayerRegistry.Local`.
4. **Commandes de monde** : toute mutation passe par une méthode « requête » unique (sur le modèle
   `HamletStores.TryTake`) : achats, ventes, dépeçage, cueillette, dons, rendu de quête.
5. **Sauvegarde coupée en deux** : `WorldSaveData` et `CharacterSaveData`, avec rétrocompatibilité.
6. **Faune à ancres multiples** : `EcosystemManager` reçoit une liste de positions (un seul
   élément en solo).
7. **Identité du joueur** dans le contexte IA (nom saisi à la création).

Risques : régressions silencieuses sur un code non couvert par des tests ; à découper en commits
thématiques testés par l'utilisateur (cf. mémoire « tester avant commit »).

### Étape 1 — Prototype LAN : deux joueurs qui se voient marcher (1 à 2 semaines)

Installer NGO 2.x + UTP, `NetworkManager`, prefab joueur réseau (`NetworkObject`,
`NetworkTransform` en autorité propriétaire, `NetworkAnimator`), caméra / input / HUD activés pour
le seul joueur local, menu Héberger / Rejoindre par IP. Monde non synchronisé (chacun voit ses
PNJ). **Risques** : ordre d'initialisation des singletons au chargement de scène ;
`PlayerControllerCC` qui lit l'input sur les avatars distants.

### Étape 2 — Survie et inventaire (3 à 5 semaines)

Vitals, inventaire, porte-monnaie, équipement par joueur ; armes, projectiles, dégâts arbitrés
par l'hôte ; HUD local ; panneaux non bloquants (`UnifiedUIManager` en mode multi) ; boire,
manger, craft, feux de camp ; mort et sac de mort sans saut de +6 h. **Risques** : nombre de
points d'appel (32 pour l'inventaire) ; ressenti des tirs avec latence.

### Étape 3 — Le monde : PNJ et faune (4 à 8 semaines)

PNJ et créatures simulés sur l'hôte, réplication visuelle, zone d'intérêt, bulles multiples de
faune, carcasses et dépeçage, réserves et boutiques en RPC, menaces et raids, pêche, dialogue IA
par RPC avec verrou de PNJ et mémoire par joueur, quêtes en journal commun. **Risques** : coût
CPU de l'hôte (240 créatures au pire), animations des PNJ (outils, sièges, lanternes, objets dans
le dos) à répliquer une par une, début guidé à repenser. **C'est l'étape la plus longue.**

### Étape 4 — Saut de temps et sauvegarde (2 à 4 semaines)

Sommeil collectif (vote ou tous couchés), lapse visuel joué chez tous, commit hôte puis
instantané, rattrapage des vitals par joueur ; arrivée en cours de partie (late join) ; sauvegarde
monde + personnages côté hôte, reprise d'une partie multi avec des joueurs qui reviennent.
**Risques** : taille et cohérence de l'instantané ; joueur qui se connecte pendant un saut.

### Étape 5 — Internet (1 à 2 semaines + tests)

Unity Authentication anonyme, Lobby (code de partie), Relay (allocation UTP), gestion des
déconnexions et des timeouts, réglages de fréquence. Tests réels avec des amis sur des réseaux
différents. **Risques** : qualité du relais selon la région, temps passé à déboguer à distance.

**Total : 14 à 26 semaines**, soit 3 à 6 mois, hors nouvelles features solo menées en parallèle
(qui ralentissent tout, car chaque nouveau système doit être écrit « réseau » ou repris).

---

## 6. Risques transverses

- **Dette continue** : chaque feature solo ajoutée d'ici là augmente l'ampleur ; d'où l'intérêt
  de l'étape 0 et d'une règle de code (section 8).
- **Performance de l'hôte** : il joue, simule le monde entier, plusieurs bulles de faune, et
  éventuellement le LLM local.
- **Tests** : aucun test automatisé ; le multi exige des sessions à plusieurs instances.
  *Multiplayer Play Mode* aide, mais les agents MCP pilotent un seul éditeur.
- **IA** : coût OpenAI multiplié par le nombre de joueurs qui parlent ; latence Ollama sur l'hôte.
- **Clé API** : toujours dans le build (bloquant de distribution, indépendant du multi).
- **Montée Unity 6.7+** : impose NGO 3 (migration) si on choisit NGO.

---

## 7. Décisions de design à soumettre

### 7.1 Nombre de joueurs
Options : 2 ; 2-4 ; 8+. **Recommandation : 2 à 4.** Au-delà, la faune (bulles) et les PNJ (29)
deviennent un goulot, et l'économie fermée (ADR 0002) se vide trop vite.

### 7.2 Saut de temps et sommeil à plusieurs
**Principe acquis (précision de l'utilisateur) : un seul monde partagé.** Le temps, le monde, les
hameaux et la faune sont communs : si le temps avance pour l'un, il avance pour l'autre. La
question n'est donc pas « temps séparé ou non », mais **qui peut déclencher un saut et comment**.

| Option | Fonctionnement | Pour | Contre |
|---|---|---|---|
| (a) **Tous au lit** | Le saut part quand chaque joueur est couché (lit, camp, feu, sol) | Simple, juste, connu (Minecraft, Valheim) | Un joueur absent ou occupé bloque tout le groupe |
| (b) **Vote** | Un joueur propose (durée / « jusqu'à l'aube ») ; majorité ou unanimité en 20 s ; les autres « s'endorment » sur place | Ne bloque pas sur un joueur AFK | Un joueur loin, en pleine chasse, est arraché à son action |
| (c) **Hôte seul** | Seul l'hôte déclenche ; les autres subissent | Trivial à coder | Frustrant pour les clients, injuste pour leurs besoins |
| (d) **Pas de saut en multi** | Seul le temps réel (1 h de jeu / min) | Aucun travail | Perte d'un pilier de l'ADR 0001 (nuits, sommeil, récupération) |

**Recommandation : (a) par défaut, avec bascule en (b)** : quand au moins un joueur est couché,
les autres voient « X dort — rejoindre / voter » ; si tous les joueurs **éveillés** acceptent (ou
au bout de 30 s sans refus), ceux qui ne sont pas couchés s'endorment sur place (qualité « sol »)
et le saut part. Le refus existant (`CanSkip` : prédateur à moins de 60 m, eau, respawn) s'évalue
pour **chaque** joueur. Le lapse visuel se joue chez tous ; le commit est fait par l'hôte, puis
instantané envoyé aux clients ; chaque joueur rattrape ses besoins selon sa qualité de couchage.
« Attendre » éveillé suit la même règle (vote). Un sommeil de 4 h ou plus met à jour le lieu de
repos de chaque joueur et déclenche la sauvegarde de l'hôte.

### 7.3 Pause impossible
Options : pause pour tous (l'hôte seul) ; aucune pause ; pause seulement si un seul joueur.
**Recommandation : aucune pause en multi**, sauf partie à un seul joueur. Menus, inventaire,
boutique et dialogues ne figent plus le monde.

### 7.4 Mort
> **2026-12-18 : décidé (défaut ci-dessous) et implémenté — lot mp_mort.**
Options : retour au dernier lieu de repos sans saut de temps ; relève par un coéquipier (état
« à terre ») ; mort définitive du personnage.
**Recommandation : à terre 60 s, relevable par un coéquipier, sinon retour au lieu de repos
(PV 50) sans avancer l'heure**, avec le sac de mort conservé.

### 7.5 Quêtes
Options : journal de groupe ; journaux individuels ; mixte (quête individuelle partageable).
**Recommandation : journal de groupe** en v1 (une seule `activeQuests`, simple à garder) ;
récompense au joueur qui rend, réputation au groupe.

### 7.6 Joueur dans un menu ou en dialogue
Options : vulnérable ; invulnérable tant que le panneau est ouvert ; invulnérable mais ne peut pas
ouvrir de menu près d'un danger. **Recommandation : vulnérable**, avec le refus existant
(`CanSkip` : prédateur à moins de 60 m) étendu à l'ouverture des panneaux longs.

### 7.7 Progression et personnage
Options : personnage stocké chez l'hôte (lié à la partie) ; personnage portable chez le joueur
(Valheim). **Recommandation : chez l'hôte, indexé par un identifiant stable** (Unity
Authentication ou SteamID) : pas de triche par import, sauvegarde unique. Réputation : du groupe.

### 7.8 Dialogue IA à plusieurs
Options : un joueur par PNJ (verrou) ; conversation de groupe (les répliques de tous sont lues
par le PNJ et affichées aux proches). **Recommandation : verrou en v1**, conversation de groupe
plus tard (le prompt multi-interlocuteurs est plus délicat, surtout pour le 7B local).

### 7.9 Fournisseur IA en multi
Options : OpenAI chez l'hôte ; Ollama chez l'hôte ; chaque joueur son propre fournisseur.
**Recommandation : un seul fournisseur, celui de l'hôte.** Une seule vérité pour les quêtes et
les dons.

### 7.10 Début guidé et monde
Le début guidé (mentore Oriane) ne s'applique qu'à la création de la partie par l'hôte ; un
joueur qui rejoint reçoit un court accueil. Une seule économie fermée pour tous : bilan des
réserves à refaire avec 2-4 joueurs qui chassent et vendent (ADR 0002 : « un changement de
population demande un nouveau bilan »).

---

## 8. Verdict

- **Coût réel** : 3 à 6 mois pour une coop 2-4 jouable, à peu près **la moitié du code** à
  reprendre. Ce n'est pas un ajout : c'est une deuxième architecture pour le joueur, l'UI et la
  sauvegarde. Le monde (PNJ, faune, réserves, temps) s'y prête mieux que la moyenne, grâce aux
  choix des ADR 0001 et 0002.
- **Points bloquants** : (1) le joueur unique omniprésent ; (2) la pause par `timeScale` et le
  dialogue qui fige le monde ; (3) le saut de temps et la mort +6 h ; (4) la sauvegarde monolithique ;
  (5) la performance de l'hôte avec plusieurs bulles de faune. Aucun n'est rédhibitoire.
- **À décider maintenant pour ne pas fermer la porte** :
  1. Le multi est-il un objectif ? Si oui, adopter l'**étape 0** au fil de l'eau, et une **règle
     de code** dans `CLAUDE.md` : *« pas de nouveau `FindFirstObjectByType<PlayerControllerCC>`,
     pas de nouvelle écriture de `Time.timeScale`, pas de nouvel état joueur en singleton ; toute
     mutation du monde passe par une méthode de requête ; tout état nouveau a son bloc de
     sauvegarde monde ou personnage »*.
  2. Les décisions 7.1 (2-4 joueurs), 7.2 (déclenchement du sommeil : tous au lit ou vote) et
     7.3 (pas de pause) : elles
     changent la conception des prochaines features (météo, saisons, camp personnel).
  3. Rester sur Unity 6.3 LTS tant que NGO 2.x est le choix ; ou choisir FishNet si l'on vise
     Steam et l'indépendance vis-à-vis des services Unity.
- **Si le multi n'est qu'une envie lointaine**, ne rien installer : faire seulement les points 1, 2
  et 5 de l'étape 0, qui améliorent aussi le solo, et appliquer la règle de code. Le reste attendra
  une décision ferme, sous forme d'ADR.
