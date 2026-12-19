# BACKLOG — Claudius

> Travail à faire, priorisé. Sources : `Assets/TOTOLIST.txt` (todo de l'auteur)
> + audit code mort du 2026-05-20.
>
> Légende : 🔴 important · 🟡 moyen · 🟢 polish · 🔧 dette technique

## Bugs
- [ ] (2026-12-17) Surfaces fines encore à l'envers dans les scripts Blender, sans effet visible (4 à 15 mm) : filet du ponton, peaux de la forge (forge_hides), séchoir à peaux, bord des GlowMushrooms. À retourner seulement si un défaut apparaît.
- [ ] (2026-12-17) Après réexport des toits : recuire le NavMesh du Poste de garde si les PNJ se déplacent mal près des bâtiments.
- [ ] (2026-12-17) Tente des passants : pas de pose couchée pour le joueur quand il dort sur un couchage (il dort là où il se tient).
- [ ] (2026-12-17) Tente des passants : un couchage pris de jour (7 h–17 h) est libéré 2 s plus tard par le vidage de jour, et se repaye la nuit suivante.

- [x] (2026-12-17) Traduire les étiquettes 3D des objets de quête : [ITEM], [NPC], [INTERACT], [EXPLORE], « Progress: » (après livrer_fr). — Fait le 2026-12-18 (lot f7_explore_18, à valider).
- [ ] (2026-12-17) Commentaire périmé dans InteriorDressingPlacer.cs (« plain anvil on a stump at (-0.9, 0.3) ») : enclume retirée du modèle forge.
- [ ] (2026-12-17) Panneau de dialogue resté actif en coulisse (BUG 224306) : surveiller l'avertissement « [UI] DialoguePanel actif… » pour trouver le chemin qui saute HidePanel, puis corriger la cause.
- [ ] (2026-12-17) NavMesh des hameaux à recuire si les peaux de la forge gênent les PNJ.

- 🟢 *(2026-12-13)* **BoxCollider à taille négative** (6 erreurs « BoxCollider does not support
  negative scale or size » au lancement) : `World3D/Statue_Cthulhu`, les 4 `Celtic_Stone_Cross…`
  de `Ruine_Zone_Temple_3` et `Stone_Obelisk_Monumen…` de `Ruine_Zone_Obelisque` (size x/z
  négatifs). Mettre les tailles en positif. Antérieur aux maisons de PNJ.
- 🟢 *(2026-12-13)* **Maisons de PNJ : hameaux étalés** : Le Perche et Maison du charpentier ont
  des maisons à 60-110 m les unes des autres (anneaux autour d'un grand rayon de zone). Les feux ont
  été déplacés parmi les maisons. À regrouper si l'on veut des hameaux plus serrés : Clear + Place
  avec un rayon d'anneau limité (attention, Place ne doit jamais être relancé sans Clear).

- 🟡 *(2026-12-13)* **Étiquette des objets de quête trop grosse** (« Schéma au charbon /
  [E] Ramasser », capture `Captures/characters_npc_group_labels_v2.png`) : même défaut que
  les noms de PNJ avant correctif. Réutiliser le style de `NPCNameDisplay` (taille bornée
  selon distance, contour, fondu) et le focus d'interaction pour `QuestObject` / `LoreNote`.
- 🟢 *(2026-12-13)* **`FormatName` perd la majuscule après une apostrophe**
  (« Zorak M'Korv » -> « Zorak M'korv » dans l'en-tête du dialogue et l'historique) :
  `ToTitleCase(ToLower())` écrase la casse d'origine. Correctif prêt dans le lot 9
  de l'agent UI (`TextFormatter.NameAfterApostrophe` : casse d'origine conservée,
  ou majuscule si donnée snake_case, préfixe ≤ 2 lettres et segment > 2 lettres ;
  « d'Ambre », « l'Oratoire », « aujourd'hui » inchangés). Posé le 2026-12-13,
  non commité.
- 🟢 *(2026-12-13)* **Zones « Local Ingénieur » et « Marché » sous l'eau** (~(-10,0,3) et
  (3,0,15)) : ignorées au peuplement depuis la passe personnages ; à déplacer ou supprimer.

- 🟡 Journal de quêtes + toast « Nouvelle mission » écrivent tout en minuscules
  (« Explorez la zone temple ») via `TextFormatter.FormatDescription`
  (`QuestJournal.cs`, `QuestManager.cs:173`). Réutiliser
  `QuestTokenDetector.BuildDisplaySummary` (ajouté 2026-12-12).
- 🟢 `Zone_Obelisque` (Game.unity) ne supporte que `NPC` → une quête EXPLORE ne
  peut pas y aller ; ajouter `Marker` aux Supported Quest Objects.
- 🟢 Pas des PNJ/créatures : `TerrainLayerDetector` ne lit que
  `Terrain.activeTerrain` → avec les 8 terrains, la surface détectée peut être
  fausse loin du terrain actif. Vélociraptor : banque de pas dédiée (sons lourds)
  au lieu des pas humains pitchés vers le bas.
- 🟡 `World3D` (racine du décor, Game.unity) a une échelle non uniforme (4, 1, 4) :
  tout enfant qui n'est pas pensé pour (créatures, PNJ posés, objets de quête…)
  est déformé. Ranger tout ce qui bouge hors de `World3D` ; auditer ses enfants
  et, à terme, ramener `World3D` à (1,1,1) en compensant ses enfants (2026-12-12).
- 🟢 Console en Play : « BoxCollider does not support negative scale or size »
  en boucle — coupable identifié : `World3D/Ruine_Zone_Temple_3/Celtic_Stone_Cross_0706215542_texture (2)`
  (échelle négative) → remettre l'échelle positive ou retirer le BoxCollider (2026-12-12).
- 🟡 **Personnages : vrais clips marche / dialogue / assis manquants** (2026-12-13). Seuls
  clips humanoïdes du projet : ceux du space man (Idle, Run, strafes ; rien dans Kingdoms non
  plus). Placeholders générés par *Tools/Claudius/Characters* : `Idle_Upright` (idle du space man,
  jambes droites, bras le long du corps, bassin figé) et `Walk_Derived` (course ralentie et
  amortie). Talk = idle + regard IK. Recommandé : clips Humanoid **Mixamo** (gratuit) — marche,
  idle, gestes de dialogue, assis / travailler (pour les états Linger / Rest de `NPCRoutine`, qui
  jouent aujourd'hui l'idle). Remplacer le motion des états de
  `Assets/Animations/Characters/NPC_Humanoid.controller` et de `space_man_controller` — aucun code
  à toucher.
- 🟡 **Tenue Ranger du joueur sans corps** (2026-12-13) : le pack JC Ranger ne
  contient que des vêtements (pas de tête, mains, peau) — il se porte sur le corps
  de base du pack « JC Stylized Modular Characters », absent du projet. Joueur
  actuellement = corps GanzSe à tenue fixe (graine « Player »). Une fois le corps
  de base importé : *Tools/Claudius/Characters/Player - Dress As Ranger* (à
  compléter pour poser la tenue sur ce corps).
- 🟢 **Routine des PNJ non sauvegardée** (2026-12-13) : l'état de `NPCRoutine` (où il allait,
  avec qui il discutait) repart de zéro au chargement — sans gravité, à voir si besoin.
- 🟢 **Pathfinding PNJ sans NavMesh** (2026-12-13) : antennes + chien de garde (abandon de la
  destination après 2 s sans progrès). Si des PNJ restent coincés dans des structures complexes
  (intérieurs, escaliers), envisager un NavMesh par zone habitée (`com.unity.ai.navigation` 2.0.10
  est installé) plutôt que sur les 8 tuiles.
- 🟢 **Zones « Local Ingénieur » et « Marché » sous l'eau** (2026-12-13) : à (-10, 0.1, 3) et
  (3, 0.1, 15), sous le niveau d'eau 1.5, aucun point de spawn sec → `WorldNPCPopulator` les
  ignore désormais. Les déplacer sur la terre ferme (ou les supprimer si obsolètes).
  → *(2026-12-13, agent chemins)* Cause : ce sont les 2 seules zones rangées sous `Manager/QuestZoneManager`,
  hors de `World3D` (échelle 4,1,4) — elles n'ont pas suivi l'agrandissement ×4 du monde et sont restées aux
  coordonnées de l'ancienne carte (centre, sous l'eau ; la position ×4 est aussi dans le lac). **Déplacées**
  (scène à sauvegarder) : Marché → (76.7, 5.18, -25.3), entre Baie Medical et Maison ; Local Ingénieur →
  (40.7, 6.38, -173.2), à 30 m du Hangar, sans chevauchement de rayon. Positions ajustables par l'utilisateur.
  **Reste après déplacement** : les tracés du réseau « → Marché » et « Maison du charpentier + Entrepot + Local
  Ingénieur » mènent encore à l'ancien point (dans l'eau) — ils attendent un **Populate World** (re-routage).
- 🟢 Zone « Sécurity Area » (Game.unity) : faute de frappe dans le nom affiché,
  reprise telle quelle par l'IA (lore faune, quêtes).
- ✅ *(2026-12-13)* Conversations PNJ créées avant le lore faune (ou chargées d'une
  sauvegarde) sans bloc « FAUNE » : le prompt système est désormais reconstruit à
  chaque conversation (mémoire PNJ bornée).
- 🟡 `PlayerControllerCC` s'est retrouvé désactivé en Play (suspect :
  `PauseMenuUI.OnPauseMenuOpened`) — non investigué (2026-12-12).
- 🔴 La zone de fall-back n'a pas de vrai nom de zone (affiche « Laboratory »).
- 🔴 **Securite contenu — interdire dialogue impliquant des enfants** :
  contrainte a poser dans le system prompt commun et la generation de
  PNJ procedural. Aucun NPC enfant, aucune evocation d'enfants en
  contexte sensible. A cabler dans `BuildSystemPrompt` et a verifier
  cote `ProceduralNPCSpawner` que les roles generes ne produisent pas
  d'enfants.
- ✅ *(2026-05-25)* `F5` / `F9` quick save/load fonctionnels en jeu.
- 🟡 Build&Run : le compagnon est très lent.
- ✅ *(2026-05-24)* Composant orphelin retiré de `NPC_Quest.prefab` (était
  instancié à chaque spawn de PNJ de quête → 10+ erreurs console au Play).
- 🟡 *(2026-12-14)* Prompt d'analyse, règle TREASURE resserrée (`AIDialogueManager.BuildQuestAnalysisPrompt`) : **non testée sur le modèle**. À vérifier sur 4 cas, ancien contre nouveau prompt : étalage → NONE ; demande de travail sur une relique enfouie → TREASURE ; bavardage sur des ruines → NONE ; accepte de creuser → TREASURE.
- 🟡 *(2026-12-14)* Sous-bois presque noir en plein après-midi (capture à 16h40 près de l'Étang aux roseaux) : revoir l'éclairage ambiant sous la canopée (agent ambiance).
- 🟡 *(2026-12-14)* Marqueurs de quête en double : une cible à l'écran affiche l'étiquette blanche de `QuestMarkerSystem` **et** un marqueur jaune « [EXPLORE] Vallee des Ossements » (jargon de token, accents perdus). En garder un seul ; l'étiquette blanche, petite et sans fond, se perd dans le feuillage.
- 🟡 Script manquant sur `Assets/Resources/QuestMarkerConfig.asset`
  (à vérifier — l'audit ScriptableObject de cette session n'a rien remonté).
- ✅ *(2026-05-24)* `URPCameraObstacleHandler` : exclut le collider sur
  lequel le joueur est posé (raycast vertical descendant) du raycast
  caméra→joueur, pour ne pas le rendre transparent. Toggle
  `excludeGroundUnderPlayer` dans l'Inspector si besoin de désactiver.
- 🟡 Dialogue : re-parler à un PNJ affiche d'abord brièvement le **texte du
  dialogue précédent**, puis l'efface et le remplace par la nouvelle réponse.
  À étudier (`DialogueUI` / `AIDialogueManager` — sans doute un `ShowText` avec
  l'historique affiché avant l'arrivée de la réponse IA).
- ✅ *(2026-05-26)* 14 erreurs `DontDestroyOnLoad` au Play : le pattern
  `if (transform.parent != null) transform.SetParent(null);` est en place
  dans tous les managers concernés (MeshyGenerator, CSMGenerator,
  CSMModelImporter, DynamicAssetManager, InventoryManager,
  SoundEffectsManager, MusicManager, AudioDistanceManager,
  QuestTokenDetector, QuestJournal, QuestManager, QuestZoneManager,
  QuestMarkerSystem, UnifiedUIManager, GlobalDebugManager,
  AIDialogueManager). Plus d'erreurs au Play, confirmé en jeu.
- ✅ *(2026-05-24)* Double tag "Player" résolu — `space_man_model` est
  désormais `Untagged`, seul le root porte le tag "Player".
- ✅ *(2026-05-24)* Raccourcis I / J / L désormais *toggle* — re-presser
  la touche du panneau ouvert le referme (`UnifiedUIManager.Update`).
- 🟡 **Emojis dans les strings affichées** (toasts, titres de quête, etc.)
  rendent des carrés placeholder dans le jeu — la police TMP ne contient pas
  les glyphes. Soit : (a) purger les emojis des chaînes user-facing (laisser
  ceux des `Debug.Log` console), soit (b) ajouter une fallback font emoji à
  TMP, soit (c) remplacer par des sprites/icônes via TMP `<sprite=...>`.
  Les `Debug.Log` console ne sont pas concernés (rendu OS, pas TMP).

## Décidé le 2026-12-18 — chantiers monde (à planifier)

- [x] (2026-12-18, à valider : lot ruines, ×0,61 pour le pack, obélisque 7 m, arches 3,4 m) Ruines à l'échelle humaine : Temple, Labyrinthe, Obélisque (colonnes 3-4 m, dalles ~1 m) ; vérifier collisions, NavMesh, points de quête.
- [x] (2026-12-18, à valider : lot village_fusion, village « La Grange », migration HamletMerges) Fusion Le Perche + La Grange + Ancien Obélisque en un village à trois quartiers (une caisse, une réputation, une tour) ; migration des sauvegardes (réputation, réserves, PNJ).
- [x] (2026-12-18, à valider : lot village_fusion, HamletSettlers, 12 pour le village, pas de familles) 5 à 8 habitants par hameau (aujourd'hui 31 PNJ / 10 hameaux) : familles, métiers variés ; coût IA/routines/NavMesh à surveiller.
- [~] (2026-12-18) Posé en 4 lots exploration_a/b/c/d (carte du pays + récits PNJ ; découvertes cachées ; traces de faune ; EXPLORE par indices), à tester. — Exploration (4 pistes) : découvertes cachées notées sur la carte ; quêtes EXPLORE par indices et zone approximative ; carte qui se complète (brouillard, cartes achetées, récits) ; traces et pistes de bêtes (empreintes, carcasses, nids).
- [ ] (2026-12-18) Valider en jeu la fusion guide + carnet (« Carnet du naturaliste », K/N) et le suivi d’étude par espèce.
- [ ] (2026-12-18) Vérifier que les fagots fabriqués par le joueur sont acceptés à la remise d’un FETCH « fagots de bois » proposé par un PNJ avec « ! ».
- [ ] (2026-12-18) Son d’interpellation pour les PNJ avec « ! » (pas d’asset).
- [x] (2026-12-18) Les PNJ qui vont boire à la « rive » du hameau visaient un repère sur la terre ferme. Corrigé le 18 : `Eau - placer` ne compte plus comme eau un film de moins de 25 cm sur la vase, outil relancé, 8 rives recalées au bord de l’eau visible.
- [ ] (2026-12-18) Abattage : la liste des arbres inaccessibles (LumberWorld.unreachable) n’est pas sauvegardée ; après un chargement, un arbre déjà jugé inaccessible peut être retenté une fois.
- [ ] (2026-12-18) Corvées : `ChoreSites.LoadTrees` lit les arbres du terrain une seule fois. Un arbre abattu en jeu (échelle 0 sur la copie) peut encore être choisi comme lisière ou bord de fauche. Filtrer les instances cachées au moment du choix.
- [ ] (2026-12-18) Manette, partie 2 : clavier virtuel (dialogue libre, rapport F7) ; ~~invites à l'écran adaptées~~ (fait le 18 déc., lot manette_ui) ; Options > Contrôles filtrées selon l'appareil ; bannière [TAB] du dialogue ; navigation fine inventaire (grille), boutique (quantités), options (onglets au LB/RB) ; vraie pose de visée, vibrations, marche analogique, remappage ; manettes PlayStation et plusieurs manettes.
- [x] (2026-12-18, fait : lot mp_save) Multi : dans les écrans Sauvegarder / Charger, un indicateur « partie multijoueur » sur chaque emplacement (icône + nombre de joueurs / hôte), demandé par l'utilisateur. À prévoir dès le découpage monde / personnage de la sauvegarde (étape 0 point 5).
- [ ] (2026-12-18) Multi réseau : positionner `GamePause.WorldPauseBlocked = (joueurs connectés > 1)` ; distinguer `IsPaused` (monde gelé) et `IsRequested` (joueur local occupé) dans les lectures côté joueur (armes, outils, échelle) quand le multi arrive. (Service de pause unique : fait, lot mp_pause.)
- [x] (2026-12-18) Multi : systèmes du monde encore sur une seule ancre (`PlayerRegistry.Local`) à passer en multi-ancres — LOD de l'écosystème (étape 0.6), `TreeColliderProxyPool`, colliders de `PathPropRenderer`, relocalisation des vols d'oiseaux, visuels de `GatherNodes`. (Registre de joueurs : fait, lot mp_registry.) → FAIT le 18 déc. (mp_ancres, à valider à 2) : arbres du terrain, colliders des décors de chemin, vols d'oiseaux (partagés, NetFlyerSync), raid en direct, salut / regard / marchand autour de chaque joueur ; LOD de l'écosystème déjà fait (mp_faune).
- [ ] (2026-12-18) Multi étape 1 posée (lot mp_session) : à tester à 2 joueurs (Multiplayer Play Mode, build LAN). Hôte seul vérifié dans l'éditeur (Relay, lancement, avatar, retour au menu).
- [x] (2026-12-18) Multi — marionnette : objets tenus et dans le dos, sons de pas, modèle / tenue par joueur, collisions entre joueurs. → sons de pas et collisions entre joueurs faits le 18 déc. (mp_visuel) ; objets tenus / dos (mp_anim) et tenue (mp_perso) déjà faits.
- [ ] (2026-12-18) Multi — ajouter `DebugSystem.Network` (logs [NET] aujourd'hui sous Player) ; clavier virtuel pour le nom / code de partie ; un seul identifiant de joueur Internet / LAN pour SaveSession.
- [~] (2026-12-18) Multi — quêtes partagées (demande de l'utilisateur) : journal de groupe répliqué posé (lot mp_quetes, ADR 0008, SPEC_quetes_multi). Suite (étape 3) : objets de quête en NetworkObject chez l'hôte (fin des copies locales), zones et cibles testées pour chaque joueur, rendu par le joueur qui regarde, acceptation par identifiant de proposition (IA chez l'hôte), rendu FETCH/DELIVERY sur l'inventaire autoritaire, suivi et « acceptée par » sauvés par personnage, accueil du joueur qui rejoint. Risque : un client FETCH perd ses objets si l'hôte refuse le rendu.
 → objets de quête partagés FAITS (mp_requetes_3, miroir compact NetQuestObjects, requête quest.take, à tester) : un seul jeu d'objets, ramassés une fois. Restent : rendu de groupe FETCH, pelle prêtée à un client, sons.
- [~] (2026-12-18) Multi — temps partagé posé (lot mp_temps) : à tester à 2. Restes : éclairs synchronisés, Échap côté client pendant le lapse (texte affiché à tort), mort en multi sans saut de 6 h (lot « à terre 60 s »), console météo d'un client → requête à l'hôte, refus du vote à la manette. → éclairs synchronisés faits le 18 déc. (mp_visuel).
- [~] (2026-12-18) Multi étape 0.3b : façades statiques à instance privée (PlayerCrouch.IsCrouched, PlayerBodyStates, PlayerFireSeat.IsSeated, PlayerHeldWeapon.Shown, PlayerBackGear, PlayerRespawn, PlayerUnstuck, StealthMode, HuntInteraction.HasOffer) → requêtes par joueur. Services à doter d'un paramètre « joueur » pour les RPC : CampfireCooking.CookOne, CraftService, CarcassInteraction.Butcher, ShopUI achat/vente, DeathBag, dons des PNJ, rendu de quête. (Étape 0.3 faite : lot mp_joueur.) → première moitié faite le 18 déc. (mp_ancres) : PlayerCrouch, PlayerBodyStates, PlayerFireSeat, PlayerHeldWeapon, PlayerBackGear, PlayerRespawn, PlayerUnstuck, StealthMode (→ PlayerStealth), HuntInteraction.HasOffer. Reste : supprimer PlayerBackGear.Shown (NetworkAvatarGear l.101) et FishStocks.HookLost ; services à doter d'un paramètre « joueur » (CookOne, CraftService, Butcher, ShopUI, DeathBag, dons, rendu de quête).
- [ ] (2026-12-18) Nettoyage : supprimer l'objet vide « PlayerWalletManager » de Game.unity (la bourse est sur le joueur).
- [ ] (2026-12-18) Existant : le joueur entier est DontDestroyOnLoad (via PlayerInventory) ; au retour du menu, l'ancien joueur est gardé et celui de la scène détruit. À revoir avec le format de sauvegarde 2 et le joueur réseau.
- [ ] (2026-12-18) Multi — à trancher : carnet de faune commun au groupe (défaut actuel, côté monde) ou par joueur ; bourse par joueur (défaut) ou commune.
- [~] (2026-12-18) Multi — mort (lot mp_mort posé, solo vérifié) : dégâts et faune synchronisés ; sac de mort répliqué ; animation « se relever » ; relever avec un bandage → plus de PV. Défauts à valider : abandon = Entrée maintenue (A manette), besoins gardés au relevé, seul en session = mort solo, les bêtes ignorent un joueur à terre, pas de chat à terre. → sac de mort visible par tous, ramassé par son propriétaire, sang sur l'avatar blessé : faits le 18 déc. (mp_visuel).
- [x] (2026-12-18) **Créateur de personnage simple** (demande de l'utilisateur) : écran dédié avant toute partie, solo ou multi, avec les assets du pack de personnages des PNJ (pièces modulaires : visage, cheveux, tenue, couleurs) ; nom du joueur (étape 0.7 de l'étude multi) ; apparence sauvée côté personnage et montrée aux autres joueurs (avatar réseau). Posé le 18 déc. (lot mp_perso).
- [x] (2026-12-18) Multi : population partagée — l'hôte envoie ses PNJ (noms, rôles, maisons, catalogues) au client au lieu d'une génération par machine (test du 18 déc. : PNJ différents d'une fenêtre à l'autre ; prérequis d'un dialogue au contexte complet chez le client). Lot mp_pnj lancé (population de l'hôte, PNJ marionnettes chez les clients) + faune partagée dans le même lot (hôte autoritaire, dégâts client→hôte, carcasses). PNJ posés le 18 déc. (mp_pnj), à valider à 2 ; faune en cours (mp_faune).
- [~] (2026-12-18) Multi : actions / dons / revente d'un dialogue client exécutés chez l'hôte quand le personnage du client y sera stocké. → dons et revente faits (mp_requetes_1, personnage chez le client, mise de côté) ; restent les actions.
- [ ] (2026-12-18) Multi : conversation de groupe (ETUDE §7.8 option 2).
- [ ] (2026-12-18) Multi : comprendre pourquoi l'hôte est tombé sous le terrain au test à 2 (posé à 3,23 m, terrain à 3,27 m, chute ~3 min après) — filet anti-chute posé, cause non établie.
- [x] (2026-12-18) Créateur : trier les pièces GanzSe — retirer celles trop « armure » (pointes, plaques ; vu en capture : haut et manches 6/6) et les oreilles pointues, nommer les autres (chemise, gilet, bottes…) ; couleurs nommées pour l'IA ; aperçu un peu serré en haut (tête coupée). **Fait le 18 déc.** : choix de l'utilisateur sur la planche numérotée — Casque 5 ; Haut, Manches, Ceinture 3 4 5 ; Bas 3 4 5 6 ; tout le reste (`CharacterAppearance.CreatorChoices`). Reste : nommer les pièces, couleurs pour l'IA, aperçu un peu serré en haut.
- [~] (2026-12-18) Multi : outils des PNJ non répliqués (vu en test : Leocadia n'a pas les mêmes objets en main et dans le dos chez le client) — en main, rangés sur le PNJ, lanternes, outils pris et reposés sur leur support. Posé le 18 déc. (mp_pnj_outils), à valider à 2 : état compact par PNJ (lanterne, lances, outil en main ou rangé, dos), outils du monde pris / reposés / au sol, rattrapage à l'arrivée.
- [~] (2026-12-18) Multi : chez celui qui rejoint, écran de chargement → salon → monde (la sécurité de 20 s masquait l'écran pendant le chargement du monde). Posé le 18 déc. (f7_chargement_client), à valider à 2 : la sécurité attend jusqu'à 180 s tant que le monde n'est pas chargé, et le menu affiche « Chargement du monde de l'hôte... » au lieu du salon.
- [~] (2026-12-18) Multi, dialogue (F7 de J2) : reprise de la conversation par un écouteur (mention absente chez J1, suite non reçue), défilement auto du panneau, PNJ qui s'en va pendant un dialogue client + fermeture auto quand on s'éloigne. Posé le 18 déc. (mp_dialogue3), à valider à 2.
- [~] (2026-12-18) Multi : autres joueurs sur la minicarte et la carte (flèches rouge / verte / bleue, nom sur la carte). Posé le 18 déc. (mp_carte_joueurs), à valider à 2.
- [x] (2026-12-18) F7 d'un joueur virtuel (Multiplayer Play Mode) écrits dans la copie Library/VP/… au lieu du projet : ils vont maintenant dans le .claude-docs du vrai projet (BugReportStore.ProjectRoot).
- [x] (2026-12-18) Multi : l'emprunt d'un outil par un joueur client (PlayerBorrowedTool) reste local — en faire une requête à l'hôte (sinon un PNJ de l'hôte peut prendre le même outil : doublon visuel chez le client) ; même chose pour un outil au sol ramassé par un client.
 → FAIT (mp_requetes_2, 18 déc., à tester) : réservé chez l'hôte, rendu au départ du client.
- [x] (2026-12-18) Multi : gestes des PNJ chez le client (prendre / poser un outil, animations d'artisan) — l'objet apparaît au bon moment mais sans le geste. → fait le 18 déc. (mp_visuel), à valider à 2.
- [ ] (2026-12-18) Personnage femme : doser la forme et la coiffure 6 (mèches raides près des oreilles, risque de traverser les grosses épaulettes) après essai en jeu — réglages dans ArtSource/Characters/GanzSe_Female/blender/female.py (relancer build.py) puis le menu ; stocker le genre des PNJ à la génération (champ IA) plutôt que le deviner.
- [ ] (2026-12-18) Solo : vérifier qu'aucune mécanique ne comptait sur le PNJ figé après Échap dans un dialogue (désormais relancé comme avec X).
- [ ] (2026-12-18) Scène vitrine à reconstruire (prefab « GanzSe Claudius Modular Character » ajouté) + ASSET_INVENTORY.
- [ ] (2026-12-18) Multi requêtes, risques (mp_requetes_1) : coupure entre l'application chez l'hôte et la réponse → achat dupliqué ; double-clic côté client → équipement acheté deux fois ; achats en lot = un toast par article chez le client ; refus de portion d'un PNJ → la boutique ne s'ouvre plus d'elle-même chez le client ; feux de camp posés par un joueur non partagés.
- [ ] (2026-12-18) Multi : tri des vendeurs au réassort (AmmoStock / EquipmentStock / ConsumableStock) sur le joueur local ; furtivité d'un client inconnue de la faune de l'hôte ; campement d'un client ni sauvé ni montré aux autres (mp_ancres).
- [ ] (2026-12-18) Multi : pas d'un joueur distant en selle ou à la nage ; capsule des coéquipiers qui arrête la visée, la caméra et les flèches du joueur local (à valider en jeu) ; compagnon local à chaque machine ; guet du guetteur à vitesse 1 chez le client ; l'hôte fait plus d'appels IA de bavardage (près des clients) (mp_visuel).
- [ ] (2026-12-18) Mémoire : deux processus d'import d'Unity (AssetImportWorker) à ~15 Go chacun ont saturé la mémoire (erreur 1455, plus de compilation) ; redémarrer Unity les libère. Surveiller après les gros imports (penser à baisser le nombre de workers dans Preferences > Asset Pipeline si ça revient).
- [~] (2026-12-18) Multi : déconnexion de J2 juste après son arrivée (test de 21 h 35) — la file de réception du transport (128 paquets par défaut) débordait sous l'état complet envoyé à l'arrivée, le lien Relay tombait puis délai dépassé. Files portées à 2048 (NetSession.SizeTransportQueues), à valider à 2. À surveiller : J2 placé à (2.5, 0, -1) près de l'origine au lieu de près de l'hôte (position de l'hôte perdue ?) ; étaler les « hello » d'arrivée si ça déborde encore.
- [~] (2026-12-18) Personnage féminin (F7 203911) : choix Homme / Femme dans le créateur, 2 coiffures longues, PNJ féminins, genre dans le prompt IA. Posé le 18 déc. (perso_femme), à valider en jeu.
- [~] (2026-12-18) Multi : le code de partie est gardé dans le champ « Code de la partie » (le dernier tapé ou hébergé, PlayerPrefs `Net.LastCode`). Reste : afficher le code de l'hôte en jeu (menu pause), pour le redonner sans revenir au menu. Un code Relay ne vaut que pour la partie en cours.
- [ ] (2026-12-18) Pièces GanzSe écartées du créateur (casques 1-4 et 6 ; haut, manches, ceintures 1 2 6 ; bas 1 2) : tenues des gardes (veilleurs, défense des hameaux), puis achetables / fabricables plus tard (équipement porté, `CharacterAppearanceApplier` les applique déjà).
- [~] (2026-12-18) Multi : envoyer nom et tenue d'un client dans son prompt (`NetDialogueHost`, ligne `ctx.Look`) ; apparence des clients dans la sauvegarde de l'hôte (`RemoteCharacters`, étape 2) ; nom affiché d'un hôte qui charge une save = celui du créateur.
 → nom, tenue, état, genre envoyés (mp_requetes_3, à tester) ; reste l'apparence des clients dans la save de l'hôte.
- [ ] (2026-12-18) Créateur : un second `CharacterPreviewStage` restait actif après deux ouvertures du créateur (vu en faisant la planche des pièces) — détruire l'aperçu à la fermeture de l'écran.
- [x] (2026-12-18) Multi : animations de l'avatar (marche/course faussées : floats LocoX/LocoZ/DrawSpeed et calque BodyState non transmis), attaques / actions / prise en main invisibles, objets en main et dans le dos absents de l'avatar. Posé le 18 déc. (lot mp_anim), à valider à 2.
- [ ] (2026-12-18) Multi : comprendre pourquoi le service Lobby retire un client en cours de partie (test du 18 déc., « Tu as été retiré de la partie » quelques minutes après l'arrivée, connexion de jeu intacte). Contournement posé : en partie, le retrait du salon est ignoré tant que la connexion à l'hôte tient.
- [~] (2026-12-18) Multi : ligne et bouchon de pêche des autres joueurs non affichés (canne seule) ; outil emprunté des autres = modèle du type, pas la variante posée. → ligne et bouchon faits le 18 déc. (mp_visuel) ; reste l'outil emprunté des autres = modèle du type.
- [x] (2026-12-18) Multi : actions de dialogue d'un client (suivre, s'asseoir, donner) exécutées chez l'hôte ; boutique / revente / dons / réputation / bandage d'un client appliqués aux réserves et stocks de l'hôte (aujourd'hui locaux). → boutique / revente / dons / réputation / bandage FAITS (mp_requetes_1) ; restent les actions de dialogue (suivre, s'asseoir, apprendre).
 → suivre / s'asseoir / reprise au siège FAITS (mp_requetes_3, requête npc.host, à tester) ; apprendre une recette reste chez le client (personnage).
- [x] (2026-12-18) Multi : répliquer bulles de bavardage, lanterne du soir, outils du monde en main, gestes ponctuels des PNJ ; habit d'un PNJ dont le rôle change — fait le 18 déc. (mp_pnj_tenue, à valider à 2 : l'hôte fait autorité sur l'apparence). → bulles et gestes faits le 18 déc. (mp_visuel), outils / lanternes (mp_pnj_outils), habit (mp_pnj_tenue) — à valider à 2.
- [x] (2026-12-18) Multi : faune partagée (mp_faune) sur NetPuppets genre Creature — apparition hôte autour de chaque joueur, marionnettes, dégâts client→hôte, attaques hôte→client, carcasses ; dépeçage par le client ensuite. **Posé le 18 déc.**, à valider à 2.
- [~] (2026-12-18) Multi faune, reste : dépeçage par un client (hôte seul aujourd'hui) ; monter / bâter / acheter une bête d'enclos depuis un client ; volants locaux à chaque machine ; alertes et toasts de raid chez le client ; créatures décoratives non chassables par le client ; peur du fusil du client seulement chez lui ; copies non inclinées sur les pentes. → alertes / toasts / cris de raid chez le client faits (mp_visuel) ; créatures décoratives : pas de doublon (vérifié), non chassables par un client (→ requêtes).
 → dépeçage par un client FAIT (mp_requetes_2, à tester) ; restent monture / bât / achat de bête d'un client, volants, créatures décoratives non chassables par un client.
- [x] (2026-12-18) Multi : montrer qu'un autre joueur est en conversation (marque sous son nom, étiquette du PNJ occupé) ; E sur un PNJ occupé = écouter la conversation en cours en direct (lecture seule), puis bascule vers son propre dialogue. Posé le 18 déc. (mp_dialogue2), à valider à 2.
- [ ] (2026-12-18) Multi écoute : accueil réutilisé sans IA par le joueur de l'hôte non noté (l'écouteur voit « … ») ; panneau qui revient en haut à chaque mise à jour (8 répliques seulement) — défilement auto vers la dernière à ajouter dans DialogueUI ; icône bulle « en conversation » (IMAGE_REQUESTS).
- [~] (2026-12-18) Multi étape 2 : RPC client → hôte pour chaque requête (boutique, dépeçage, cueillette, sol, projectiles, notes, cuisson, craft, dons, bandage, bois, pêche) + retour du message au client ; validations de distance côté hôte (PNJ, carcasse, nœud, objet). (Étape 0.4 faite : lot mp_commandes.) → [~] canal générique posé le 18 déc. (mp_requetes_1, ADR 0014) ; branchés : boutique, cadeau/portion PNJ, bandage, redevance d'atelier, fagot sur feu de hameau, réputation. Restent : dépeçage, cueillette, sol, projectiles, notes, bois, pêche, travail d'outil, outils empruntés, bête (lot mp_requetes_2).
 → mp_requetes_2 (posé 18 déc. soir, à tester) : dépeçage, cueillette, sol, projectiles, notes, bois, pêche, travail d'outil, outils empruntés, feux du joueur (partagés, 6 max) branchés ; miroir NetWorldObjects. Restent : bêtes d'enclos.
- [~] (2026-12-18) Multi : états du joueur encore globaux à déplacer sur le joueur — `FishStocks.HookLost`, `PlayerCamp.Current`. À trancher : propriétaire du bois et des bêtes par personnage (aujourd'hui le groupe), lance ramassée par n'importe qui, cadeau du jour d'un PNJ unique pour le groupe. → hameçon perdu (→ PlayerEquipment, sauvé par personnage) et campement (un par joueur) faits le 18 déc. (mp_ancres) ; reste « à trancher ».
- [ ] (2026-12-18) Refaire le bilan d’équilibre ADR 0002 (saut de 72 h) avec ~56 PNJ après les nouveaux colons.
- [ ] (2026-12-18) Le générateur de catalogues redemande à l’IA à chaque chargement pour les PNJ sans boutique (réponse vide non sauvée) — ~25 appels de plus avec les colons.
- [ ] (2026-12-18) Carte : « Village (La Grange) » pour un hameau fusionné ; plafonner le générateur IA de PNJ par hameau (le Marché peut dépasser 8).
- [ ] (2026-12-18) Familles de colons (même nom de famille) : incompatible avec l’identification des PNJ par nom dans la sauvegarde.
- [ ] (2026-12-18) Prompt IA : renommer le bloc « LIEUX NATURELS » en « LIEUX SAUVAGES ET RUINES » (les ruines sauvages y apparaissent).
- [ ] (2026-12-18) Feux du Perche et de l’Obélisque (quartiers du village) brûlent seuls sans consommer de bois.
- [ ] (2026-12-18) Icône I68 « Carte du pays » (IMAGE_REQUESTS).
- [ ] (2026-12-18) Pistes de faune effacées par un saut de temps jusqu’au retour du joueur.
- [ ] (2026-12-18) Secteur EXPLORE en cercle sur la mini-carte (aujourd’hui un point).
- [ ] (2026-12-18) Le donneur d’une EXPLORE décrit le lieu dans son dialogue (prompt IA) ; aujourd’hui l’indice n’est qu’au journal.
- [ ] (2026-12-18) Grottes (découvertes) : pas d’asset.
- [ ] (2026-12-18) PathFlag_* (hauteur au centre) et Hamlet_VegBed (coin le plus bas) peuvent s’enterrer en partie sur sol bosselé : leur appliquer PavingGroundFit si on le constate.
- [ ] (2026-12-18) Actions de dialogue : les notes système (cadeau donné…) sont perdues quand la conversation suivante repart de zéro (corrigé seulement pour l’arrivée au siège).
- [x] (2026-12-18) Fait (lot ruines, à valider) : 5 ruines sauvages placées (Colonnade effondrée, Enceinte aux lianes, Autel moussu, Terrasse oubliée, Cercle des pierres levées), zones Ruins « abandoned » visées par EXPLORE et TREASURE. — Ruines : toutes sont des hameaux → pas de mission d’exploration « ruines » possible ; ajouter des ruines inhabitées (lié à la mise à l’échelle des ruines).
- [ ] (2026-12-18) HUNT : aucun outil console pour vider un territoire ou forcer la mort d’une bête (test difficile).
- [ ] (2026-12-18) HUNT : une quête annulée passe en « Annulée » (les « Échouées » ne sont pas sauvegardées) — à revoir.
- [ ] (2026-12-18) Logs runtime qui citent encore les anciens menus World (FireSeat.cs:157, NPCStormCover.cs:267, WindCloth.cs:96) : remplacer par les nouveaux chemins (table : scratchpad menus_world/docs_renames.tsv, section 3).
- [~] (2026-12-18) Lot exploration_a : regroupement « Lapin ×N » et masquage selon priorité et zoom, à tester. — Carte : étiquettes qui se chevauchent (lapins groupés, noms de hameaux proches) — regrouper / masquer selon le zoom.

## Peuplement / Shop IA

- 🟡 **Trop de NPC ont un shop (30/31 observe 2026-05-28)**. Le prompt
  ShopCatalogGenerator.GenerateFor (mode non-marchand) liste des examples
  de qui peut vendre (druide herbes, archeologue trouvailles...) mais le
  modele genere quand meme pour la plupart. Pistes :
  - Renforcer les exemples NEGATIFS et durcir le critere ("uniquement si
    OBVIOUS, dans le doute VIDE").
  - Probabilite mecanique : pour les non-marchands, tirer un coin flip
    (~30% accept) AVANT l'appel IA — si fail, VIDE direct sans appel.
  - Variante hybride : seuls les roles dans une liste "peut vendre"
    (druide, alchimiste, archeologue, mecanicien, herboriste, ferrailleur,
    artisan...) sont consultes ; les autres -> VIDE direct.

### Économie / équipement (reporté, 2026-12-13)

- 🟢 **Jumelles** : pas de réticule ni de vignette pendant le zoom (G) ; la sensibilité de la
  rotation caméra (clic droit) ne diminue pas avec le zoom.
- 🟢 **Scanner de faune** : pas de son ni d'effet visuel au balayage ; pas de test de ligne de
  vue (une créature derrière un rocher est détectée). Le carnet de faune s'abonne à
  `FaunaScanner.OnCreatureScanned`.
- 🟢 **Revente** : rien ne se revend ; les objets « normaux » achetés (catalogue IA) n'ont
  toujours aucun usage en jeu.
- 🟢 **Boutique** : le bouton « Acheter » reste actif quand le solde est insuffisant (le toast
  « Crédits insuffisants » prévient) ; le griser ou afficher le prix en rouge.
- 🟡 **À vérifier en jeu** : sur les captures éditeur (ScreenCapture), la fenêtre F7 laisse voir
  la boutique derrière à ~30 % alors que son fond est à alpha 0,98 et son canvas au-dessus
  (6000 > 200). Probable artefact de capture (même effet sur la capture du BUG-132827) ; si
  visible en jeu, investiguer le compositing de l'UI overlay en URP.
- 🟢 **Équilibrage à observer** : barème 40-100 cr/quête, équipement 100-300 cr (±10 % par
  boutique). Ajuster `EquipmentCatalog.basePrice` si les achats arrivent trop vite / trop tard.

### Interface — harmonisation `UITheme` (passe dédiée à planifier)

Le thème (`Resources/UI/UITheme.asset`, helpers `StylePanel/StyleCard/StyleButton/StyleText`)
est appliqué à : boutique, toasts, HUD crédits, lecteur du scanner, cadre minimap, fenêtre F7.
Reste (estimations) :
- Fenêtre de dialogue (`DialogueUI`, construite en scène, ~1 100 lignes) — 2-3 h.
- Journal de quêtes (`QuestJournalUI`, scène) — 1-2 h.
- Menu pause + options (`PauseMenuUI`, scène, ~25 références) — 1-2 h.
- Menu principal (`MainMenuUI` / `MainMenuManager`, scène MainMenu) — 2 h (+ choix du fond).
- Journal de bord (`AdventureJournalUI`, scène) — 1 h.
- Inventaire (`InventoryUI`, en partie en code) — 45 min.
- DevConsole (outil debug, en code) — 30 min, basse priorité.
- Horloge « Jour 1 — 08:32 » (texte posé en scène, `GameClock.hudText`) — 15 min.
- Barre d'endurance (`StaminaUI`, en code) — 20 min.
Pour les panneaux posés en scène : soit restyler la scène (sauvegarde par l'utilisateur), soit
un composant `UIThemeApplier` qui restyle au runtime (Images / TMP / Buttons) — à trancher.
Le carnet de faune garde son style papier manuscrit (exception voulue) mais son chrome HUD
utilise les couleurs du thème.
- 🟢 HUD crédits et lecteur du scanner restent en taille de pixel constante pour rester
  alignés sous la minimap (elle-même en pixel constant) : à passer en `ScaleWithScreenSize`
  ensemble.

### Carte (M) et minimap
- 🟡 *(2026-12-14)* **Panneau carte voilé / grisâtre en Play** (vu par l'agent carte, cause non trouvée).
  Reproduire : scène Game, Play, ouvrir la carte (M ou `WorldMapUI.Open()`), capture du Game view
  (`manage_camera screenshot`, cf. `Captures/worldmap_pass5_2.png`). Constaté : tout le panneau paraît
  éclairci (noirs relevés vers un gris-brun), le monde 3D se devine à travers le bandeau « Carte » et
  les zones inexplorées laissaient voir les sentiers. Pourtant le fond du panneau est à alpha 0,98
  (`UITheme.panelColor`, vérifié au runtime) et la brume à 0,985 (`MapExploration.FogAlpha`).
  Écarté : post-process de la caméra principale (coupé : aucun changement), HDR output (inactif),
  ordre des calques (Terrain < Forest < Paths < FogOfWar < repères), CanvasGroup (aucun). Seul canvas
  overlay au-dessus (hors toasts/F7/console) : `WaterUnderwaterOverlay` (ordre 4000, image Tint
  alpha 0,55). À vérifier d'abord : l'œil dans le Game view (artefact de l'outil de capture ?), puis
  que `WaterUnderwaterOverlay` est bien désactivé hors de l'eau, puis une passe plein écran après l'UI.
  Les captures précédentes (`worldmap_fog_3.png`, 2026-12-13) étaient nettes et sombres.
  Piste forte (2026-12-14, `Captures/worldmap_pass5b.png`) : un texte fantôme d'une frame
  précédente (« …g » vers le centre-droit) est visible sous le panneau → accumulation / mélange de
  frames (effet temporel plein écran après l'UI, ou outil de capture), pas l'opacité du panneau.
  Indépendamment, les sentiers sont multipliés par le masque d'exploration (`MapPathLayer`, posé le
  2026-12-14) : ils ne dépendent plus de l'opacité de la brume.
- ⚪ *(2026-12-14, confort)* **« Voir sur la carte » depuis le journal : revenir au journal en fermant
  la carte.** Aujourd'hui `WorldMapUI.ShowAndFocus` ferme le journal (le gestionnaire d'UI n'autorise
  pas l'ouverture QuestJournal → WorldMap), et ESC sur la carte ramène donc au jeu. Piste : autoriser
  cette transition dans `UnifiedUIManager` (panneau runtime empilé sur le journal), ou rouvrir le journal
  à la fermeture de la carte quand elle a été ouverte depuis celui-ci.

## Quêtes

- 🟡 *(2026-12-13)* **18 zones sauvages `QuestZoneType.Wilderness`** ajoutées (`World3D/WildZones`,
  scène non sauvegardée) — suites :
  - zones de **cascade** et `lac_des_cascades` centrées sur le bassin (eau à 1,5 m, fond à 0) :
    pas de berge praticable au pied des falaises → `Marker` seul (EXPLORE). Un marker EXPLORE ou un
    **trésor** (TREASURE tire au hasard une zone `Marker`) peut tomber sous ~1,5 m d'eau : à valider en
    jeu ; si gênant, exclure les zones sauvages aquatiques du tirage TREASURE ;
  - `terres_du_tyran`, `combe_du_rugissement`, `plateau_des_raptors`, `prairie_des_geants` sont posées
    sur les territoires réels relevés en Play (`EcosystemTerritoryFinder`, seed 1234, après adoption des
    troupeaux de scène) : si le seed, le terrain, les créatures de scène ou une sauvegarde changent les
    territoires, les noms mentent → re-caler les zones ;
  - le prompt de chat liste désormais les 18 lieux (+~350 tokens par appel) : surveiller la latence
    Ollama et le charabia des petits modèles ; si besoin, ne lister que les lieux proches du PNJ ;
  - pas de grotte ni de gorge trouvée sur le terrain (aucun objet nommé, relief non analysé) ;
  - les squelettes `Bone_Skull` (90,-179) et `Bone_SkullSunk` (58,-92), proches de la base, n'ont
    pas de zone (seul l'ensemble de `vallee_des_ossements` en a une) ;
  - les zones de la base (`Zone_Ingineering_01`, `Zone_Market_01`, `Zone_MedicalBay_01`,
    `Zone_Storage_01`, `Zone_Residential_01`) n'ont **pas de collider trigger** → jamais
    « découvertes » (toast, autocomplétion, mini-carte) ;
  - `zoneName` des zones historiques = texte affiché (« Maison du charpentier », « Sécurity Area »),
    pas du snake_case : à migrer un jour vers un id ASCII + le nouveau champ `QuestZone.displayName`
    (comme les 18 zones sauvages). Les recherches d'id sont désormais insensibles aux accents
    (`QuestZone.MatchesId`), donc une sauvegarde qui stocke l'ancien nom resterait compatible si
    seuls accents / casse / séparateurs changent.
- ✅ *(2026-05-21 — refonte B2)* La génération de quête ne dépend plus du
  dialogue libre : un appel d'analyse séparé décide. Sur-proposition éradiquée,
  tokens absurdes rejetés par validation sémantique.
- ✅ *(2026-05-24)* Doublon de PNJ — désormais **réutilisé** comme cible
  de la quête (TALK / DELIVERY) au lieu d'être rejeté. PNJ existant
  reçoit un QuestObject temporaire, restitué à la complétion.
- 🟡 DELIVERY : le PNJ de destination doit avoir un nom propre inventé.
- ✅ *(2026-05-24)* EXPLORE : un rapport flavor est injecté dans le contexte
  IA du PNJ donneur au retour (`ExplorationReport` + `InjectContextForNPC`).
- ✅ *(2026-05-24)* EXPLORE : durée d'exploration variable (range 3-8s
  tirée aléatoirement à la création de la quête).
- 🟡 TALK : chaîne de quête A→B partiellement câblée. Quand TALK
  complète, un message system est injecté dans le contexte IA du PNJ cible
  ("le voyageur vient de la part de X, c'est l'occasion de proposer une
  mission") — la suite est gérée naturellement par le pipeline d'analyse
  IA. Reste à affiner les prompts pour exploiter au mieux.
- 🟡 **Memoire des transactions PNJ asymetrique (vu 2026-05-27)** : un
  PNJ donneur de quete FETCH (ex. Arcan demande des cristaux d'energie)
  ne se souvient PAS d'avoir recu la livraison au dialogue suivant — il
  parle au conditionnel (« si tu avais ces cristaux »). La conversation
  history existe, mais aucun fait n'est injecte au turn-in. Le mecanisme
  `AIDialogueManager.InjectContextForNPC` existe deja et est cable pour
  les retours EXPLORE — etendre a FETCH / DELIVERY / TALK / INTERACT au
  moment du `QuestJournal.CompleteQuest` : injecter un fait type
  « Le voyageur t'a remis {item} x{qty}, mission accomplie » dans le
  contexte du giver.
- ✅ *(2026-05-24)* Nouveau type **TREASURE** ajouté (token
  `[QUEST:TREASURE:nom]`, location aléatoire, récompense 200 crédits).
  Prompts IA mis à jour pour le proposer naturellement.
- ✅ *(2026-05-24)* **TREASURE — UX du déterrage** revue : marker en mode
  trésor (flag `isTreasure` sur `QuestObject`). Phase 1 : "Appuyer sur E
  pour creuser" affiché au-dessus du marker. Phase 2 : barre de progression
  ASCII en pourcentage, le marker se rétracte progressivement (scale
  vers sol). À 100 % : trésor déterré, toast + crédits. Sortir de la zone
  pendant le creusement reset le progrès et restaure l'échelle.
- 🟡 Écran des quêtes : redesign en cours (chevauchement des entrées).
- 🟡 Quand il y a beaucoup de quêtes, le scroll masque une partie de la liste.
- ✅ *(2026-05-25)* Notification écran (toast) à : entrée de zone, nouvelle
  mission, objectif accompli, trésor déterré, crédits gagnés. Câblé via
  `NotificationManager` aux bons hooks (quête, zone, wallet).

## Système de sauvegarde

- ✅ *(2026-05-24)* Mémoire de conversation des PNJ persistée dans le
  save/load (`ConversationsSaveData` ajoutée à `SaveData` ; serialise
  `conversationHistories` ET `conversationsByNpc` côté `AIDialogueManager`).
- ✅ *(2026-05-24)* Au reload : `SaveGameManager.ApplySaveData` détruit
  les items déjà ramassés (`isActive=false` au save) après la recréation
  full de la quête. À retester si bug reproduit.
- 🟡 Quête EXPLORE déjà explorée mais non rendue : comportement au reload à définir.
- 🟢 *(2026-12-14, BUG-20261214-141445)* **Notes de lore et chargement rapide vers une sauvegarde
  plus ancienne** : une `LoreNote` ramassée dans la session est détruite ; si l'on recharge sans
  quitter la scène une sauvegarde où elle n'était pas encore ramassée, elle ne réapparaît pas
  (seul le cas inverse — note ramassée qui revenait — est corrigé). Piste : faire réapparaître
  (ou recharger la scène) les notes absentes de `LoreLibrary` après `LoadSaveData`.
- 🟡 *(2026-12-13)* **Mémoire PNJ inter-sessions — à tester en jeu** (non commité) :
  `NPCMemoryStore` (résumé roulant + faits + 6 dernières répliques, borné) remplace la
  sauvegarde de la conversation complète ; anciennes sauvegardes migrées au chargement.
  Validé au mock (résumé à la fermeture, save/load en mémoire, prompt reconstruit) ;
  **reste à mesurer avec Ollama** (qualité du résumé qwen2.5:7b, latence de l'appel de
  résumé et de l'accueil suivant).
- 🟢 *(2026-12-13)* L'historique **affiché** des dialogues (`ConversationHistory.messages`,
  bouton Historique) n'est pas borné et reste sauvegardé en entier : plafonner (ex. 100
  dernières lignes) si les fichiers de sauvegarde grossissent.

## Rendu / graphismes

> Issus de la session graphismes du 2026-05-22 (passage à un look type PoE).

- 🟢 **Realtime GI / ambiance Enlighten (constaté 2026-12-13, BUG-204210) — DÉCISION B prise le
  2026-12-13** : `New Lighting Settings` a Realtime GI + Realtime Environment Lighting actifs
  (ambiance Skybox) ; Enlighten possède alors `RenderSettings.ambientProbe` et ignore les écritures
  de `DayNightCycle.UpdateAmbient`. Benchmark A/B/C (3 lieux × 4 heures) : Enlighten coûte
  ~0,07 ms/frame, aucun écart de perf mesurable. **Retenu : B** — `DayNightCycle` passe
  `RenderSettings.ambientMode = Custom` au `Start` (après lecture de la sonde de jour) et écrit
  l'ambiance chaque frame ; crépuscule et nuit plus sombres (choix utilisateur), nuit profonde
  relevée par `deepNightAmbientGain` = 7 (pondéré par l'obscurité⁴ : crépuscule inchangé ; jungle
  dense à 02:00 lisible sans torche — luminance centre 1,0 → 4,8 /255). Enlighten reste actif
  pour l'indirect ; LightingSettings et bakes **inchangés**. Effet de bord : `WorldMapCapture`
  applique désormais vraiment son ambiance plate `captureAmbient` (avant, ignorée) — vérifier
  la carte. Reste ouvert à part : lightmap bakée périmée de la tuile centrale.
- 🟡 **Retours Play utilisateur (2026-12-12), à traiter après les passes en cours :**
  - Troncs cassés / souches : textures trop pâles (même famille que RealTreeBark).
  - Verts des feuillages souvent criards (sur-saturés).
  - Tonemapping : actuellement **ACES** (mode 2, grading HDR, LUT 64). ACES pousse la
    saturation des verts et décale les teintes. Piste utilisateur : **AgX** — non fourni par
    URP 17 (seulement None / Neutral / ACES) → soit Neutral + grading retouché, soit AgX
    maison (tonemapping None + passe post custom / Renderer Feature). Comparer les trois
    sur les captures de référence (`References/`) avant de choisir. Propriétaire : agent atmosphère.

- 🔴 *(2026-12-12)* **TerrainLayers non versionnés** : `Assets/AssetsStore/TerrainSampleAssets/`
  est dans `.gitignore` alors que les 7 couches du terrain (et leurs réglages de teinte /
  smoothness faits le 12/12) en dépendent → un clone neuf aurait un terrain cassé. Dé-ignorer
  au moins `TerrainLayers/` + textures utilisées, ou copier les couches dans `Assets/Settings/Terrain/`.
- 🟡 *(2026-12-13)* **Sol de litière sous canopée** (réf. 08/09 : feuilles mortes brunes,
  racines, mousse) : sous canopée dense, la couche de terrain et l'herbe de détail devraient
  virer au brun foncé au lieu de l'herbe verte. Utiliser le masque de canopée des champs
  écologiques de l'agent forêt. Non fait lors de la passe feuillage olive du 13/12 (pas
  « bon marché »).
  Référence fournie par l'utilisateur pour la prochaine passe forêt/biome :
  https://www.gamedeveloper.com/art/art-tips-for-building-forests
- 🟢 *(2026-12-13)* **Lumière de sous-bois** (réf. 08) : rayons de soleil plus chauds et
  brume de profondeur dans la forêt. Priorité basse après la passe couleurs du feuillage.
- 🟡 *(2026-12-12)* **Lightmap périmée sur la tuile centrale `Terrain`** : c'est la seule
  tuile lightmappée (lightmapIndex 0). Le soleil est en Mixed / Shadowmask et l'ensemble a été
  baké avec l'**ancien** trajet du soleil (avant l'inclinaison `arcTilt` 25° de
  `DayNightCycle`). Les ombres lointaines (shadowmask) et l'indirect de cette tuile ne suivent
  donc plus le soleil, et l'ambiant SH dynamique y est ignoré : elle ne s'éclaire pas comme
  ses 8 voisines. **Recommandé : effacer le bake** (Lighting > Clear Baked Data, ou
  désactiver Contribute GI sur la tuile) plutôt que rebaker, car le soleil bouge en
  permanence. Repasser ensuite le soleil en Realtime.
- 🟡 *(2026-12-12)* `TerrainLitHexTiled` n'a pas de CustomEditor → le keyword `_MASKMAP` n'est
  jamais posé sur `TerrainHexTiled.mat` (mask maps AO/smoothness ignorées). Contourné par un
  remap de smoothness à 0,5 sur les couches.
  *Vérifié le 2026-12-12 (session montagnes) : faux positif probable — avec le keyword
  absent du matériau, une mask map noire sur la couche Rock assombrit bien le rendu ;
  le moteur de terrain pose lui-même `_MASKMAP`/`_NORMALMAP`. À fermer si confirmé.*
- 🟡 *(2026-12-12)* **Montagnes — suites** (passe « Relief - Add Mountain Detail » +
  falaises triplanaires/strates dans `TerrainLitHexTiled`) :
  - ~~**cascades** non faites (réf. 24/25)~~ → faites le 2026-12-12, voir « Cascades — suites » ;
  - pans de falaise Blender (`Cliff_*`, rôle `Cliff`) posés sur les parois : encore
    clairsemés sur les grands dômes quasi verticaux (> 80°) ; à densifier / grouper davantage ;
  - accessoires Blender annoncés mais absents à la génération : `JungleStump`,
    `JungleRootsExposed`, `JungleRibcage` (repère rare, 3-6 dans le monde) → entrées à ajouter ;
  - le **basemap** (> 1000 m) n'a ni projection falaise, ni strates, ni teinte ocre →
    raccord visible au loin ;
  - **faune / créatures** posées avant le changement de relief : à recaler au sol ;
  - 10e terrain supprimé de la scène : son asset `TerrainData_01458af8` reste sur disque → à effacer ;
  - fougères Blender en détails : maillage LOD1 (coût) — vérifier le rendu de près ;
  - squelettes `JungleRibcage` : en faire des lieux « découvrables » (`PlaceDiscovery`) sans
    passer par une `QuestZone` (qui alimenterait la génération de quêtes IA) ; *(2026-12-13 :
    l'utilisateur veut désormais que les repères naturels alimentent les quêtes → la cage de
    (1178,-346) est devenue la zone sauvage `carcasse_du_colosse` ; celle de (999,-507) reste sans zone)* ;
  - ~~**masses forestières** encore trop clairsemées vues de loin (arbres « sucettes »)~~ —
    traité le 2026-12-13 : canopée ×3,5 (JungleGiant 6 k → 22 k + entrée « canopée » 8 k),
    382 k arbres/décor. Restes : batches ×1,85 en vue aérienne (6,1 k → 11,3 k, SetPass stable)
    à valider en build ; émergents étouffés (30, espacement 25 m) ; taches jaunes au sol en
    clairière = couche de terrain (litière), pas l'herbe de détail ;
    *(2026-12-13, 2e passe : pentes 38-50°, crêtes dégagées, jupe de lisière/berge, strate 1-3 m,
    arbres posés au point bas de leur base, Grass_Dry teinté brun-olive → 487 k arbres/décor,
    batches 11,9 k.)* Restes : **collines lointaines** encore peu boisées vues de haut (au-delà de
    la distance des arbres, seuls les impostors des 6 prototypes arbres se voient : buissons et
    jupe de lisière disparaissent → troncs visibles de loin) ; JungleGunnera sous-bois rare (150) ;
    plafond par tuile relevé à 80 k (tuile centrale 69 k) ;
  - direction artistique **réaliste** : les pièces Blender `Cliff_*` (strates empilées, look
    stylisé) sont désactivées dans le profil ; affleurements actuels = Rock2 / Rock5A (photoscan).
    Si besoin : vrais meshes d'affleurements basaltiques / orgues (agent Blender) ;
  - parois façon Ko'olau (réf. 29) : cannelures fines ajoutées en **normale de détail** dans le
    shader terrain (`ApplyCliffFlutes`, `_CliffFlutes` / `_CliffFluteSpacing`, 2,5 m + 7 m) et
    stries de roche resserrées ; buissons/fougères arborescentes « (parois, accroché) » en arbres
    de terrain sur 48-82°. Reste : pas de plantes **pendantes** dédiées (lianes, mousses en
    rideau) — à demander à l'agent d'import / Blender ; valider le rendu en jeu ;
  - shader terrain : une fois, après un gros import, « out of memory during compilation » (D3D)
    sur les deux passes, disparu après ClearShaderMessages + réimport → **surveiller au build** ;
    si ça revient, alléger `SplatmapFragment` (moins d'appels `CliffValueNoise`) ;
  - crêtes en dents de scie : filtre `Despike` ajouté (MountainDetail) ; vérifier en jeu ;
  - affleurements Rock2/Rock5A « (paroi) » : ils étaient noyés dans la pente (~80 % enterrés) ;
    corrigé (`RockObjectPlacer.ExposeOnFace`, ressortis à ~50 % émergés). Certains gros blocs
    peuvent paraître en surplomb : vérifier en jeu, ajuster la cible 45-70 % si besoin ;
  - cannelures : la 1re version (profil par axe X/Z) dessinait des anneaux concentriques sur les
    cuvettes (chute 04) → remplacée par un bruit 3D ridgé étiré en Y ; à revalider en jeu ;
  - **compilateur de shaders instable (2026-12-12)** : « out of memory during compilation » sur
    le terrain (D3D) et crash des AssetImportWorker ; un variant `LitTerrainBlend` est resté sur le
    placeholder cyan (ruine Temple_3). Contournement : `#pragma editor_sync_compilation` dans
    `LitTerrainBlend.shader`. Si ça revient : redémarrer Unity, vider `Library/ShaderCache` ;
  - couleur des parois (chute 04) olive sous soleil chaud : appliqué (matériau seul, à valider en jeu) —
    `_CliffMoss` 1, mousses ~115° (0.06,0.12,0.06)/(0.11,0.20,0.10), `_CliffRockStreaks` 0.6 ;
  - **passe couleurs réf. photos (2026-12-13)** : mousses/basalte du matériau relevés (les couleurs
    sRGB très sombres donnaient ~0,01 linéaire → parois noires) ; couches herbe/sol copiées dans
    `Assets/Settings/Terrain/` (mêmes noms, mêmes index, pack store intact), teintes vert profond /
    sol brun-rouge. Restes : le basalte des rigoles tire au mauve sous le ciel bleu ; derrière les
    chutes la paroi reste surtout verte (réf. 01 = roche dominante) → seuil de roche dédié aux
    parois > 80° (shader) ; herbes de détail (Grass_*) encore jaune pâle (profil, agent forêt) ;
  - **roche mouillée des parois raides (2026-12-13)** : `ApplyCliffMoss` (bloc « Steep walls »),
    basalte mouillé `_CliffWetRockColor` (0.19,0.18,0.16) + mousse en bandes suivant les côtes des
    cannelures, de ~61° (n.y 0.48) à plein vers ~76° ; atténué avec la distance (m/pixel 0,3→0,8)
    pour garder les crêtes lointaines vertes ; `_CliffSheerRock` = interrupteur. Le relief n'a aucune
    face > 80° (parois des chutes 60-70°), d'où le seuil plus bas que prévu. Mauve corrigé
    (`_CliffBasaltColor` 0.37,0.36,0.31). **Passe 2 (2026-12-13)** : damier « camouflage » corrigé
    (`CliffPatchNoise` : domaine déformé + 3 octaves sur grilles tournées, sans sampler ajouté) ;
    seuil abaissé à ~52° (plein vers ~70°) → paroi gauche de la chute 04 striée au lieu d'unie ;
    coût non mesurable en éditeur (~67 FPS avec ou sans). Restes : paroi gauche 04 encore surtout
    verte au soleil ; chute 01 ~moitié roche (réf. 01 = plus de roche) ;
  - **pièces de paroi « flottantes »** (2026-12-13) : `RockObjectPlacer.ExposeOnFace` mesurait
    l'émergence sur la boîte englobante → pièces surplombant la pente. Désormais mesuré sur les
    sommets (LOD0) + critère de surplomb (`OverhangFraction`), cible 25-45 % émergé. Outil
    `Tools/Claudius/Vegetation/Rocks - Report Floating (dry run)` / `Rocks - Reseat Floating`
    (`FloatingRockReseater.cs`). Rocs actuels non déplacés (la regen forêt les recrée) :
    dry run avant regen : 627/11 028 signalés (106 > 2 m) ; **après regen : 155/9 281 (1,7 %), 1 > 2 m** → reste à lancer « Reseat Floating » sur ces 155 (créneau éditeur) ;
  - **colliders des rochers arbres de terrain (2026-12-13, BUG-20261213-133844)** : `colliderMode`
    `RockBox` (boîte ajustée, > 0,6 m) sur RealStone_1..6 et SM_Rocks_04/05. Le TerrainCollider
    ignore les MeshCollider des prototypes (Box et Capsule OK, rotation suivie). Restes : la boîte
    déborde un peu sur les rochers arrondis (coins invisibles) ; les Rock*_TR non convertis en objets
    gardent une capsule verticale (bords traversables sur les blocs allongés) → passer en `RockBox` si
    signalé ;
  - écorces BarkGiant/BarkPalm/BarkFern/RealTreeBark passées en `Claudius/LitTerrainBlend`
    (fondu sol 0,6 / 0,25 / 0,25 / 0,45 m) ; sauvegardes des .mat dans le scratchpad de session ;
  - quelques grandes faces lisses subsistent près des zones protégées ;
  - **mesure FPS en build** (le coût triplanaire n'a été mesuré qu'en éditeur).
- 🟡 *(2026-12-12)* **Cascades — suites** (`Tools/Claudius/Water/Place Waterfalls`, scripts
  `Assets/Scripts/Editor/Water/`) :
  - ~~sons à générer~~ → posés le 2026-12-12 (`WaterfallRoar_A` sur les 4 grandes, `_B` sur
    les 7 rubans, `_B` filtré passe-bas sur les rapides de sortie, départ aléatoire
    `RandomStartAudio`). Reste : pas d'**AudioMixer** dans le projet (sources sur la sortie
    directe) → à router vers un groupe « Ambiance » quand il existera ; les deux mp3 ont un
    fondu d'entrée de ~50 ms → léger creux à chaque boucle (22 s) ; si audible, faire des
    copies WAV en boucle croisée ;
  - **filets latéraux** des grandes chutes retirés (2026-12-13 : ils faisaient « poteaux » de
    loin) → un seul voile par grande chute. Si on veut en remettre : irréguliers (ondulés,
    interrompus, qui s'éteignent à mi-hauteur) et sans passer devant le rideau ;
  - la **roche derrière** : traitée le 2026-12-13 (roche mouillée des parois raides, voir Montagnes) ; avant, c'était la pente verte du terrain ; les photos de réf. montrent un
    basalte brun-gris sombre avec des taches de fougères (shader terrain, côté agent montagnes) ;
  - piège : `EditorUtility.CopySerialized` sur un Mesh asset existant → les renderers gardent
    l'ancien maillage GPU (corrigé dans `WaterfallBuilder.SaveMesh`, réécriture via l'API Mesh) ;
  - le **fond des lacs est à y = 0** (base du terrain) → bassins de réception de 1,5 m max,
    impossible de creuser plus profond sans abaisser les terrains ;
  - chutes vues de loin limitées par le **far clip de la caméra (500 m)** ;
  - roche mouillée = bande sombre (`WetRock`) derrière l'eau seulement ; les rochers
    alentour n'ont qu'une variante « mousse » (pas de vraie humidité dynamique) ;
  - pas de **cascades étagées** (rivières en paliers) : l'eau est un plan unique à 1,5 m ;
  - les sites sont loin des chemins/villages (387 m au plus près, la plupart à 600-1500 m :
    falaises en périphérie) → **relier 1-2 grandes chutes au réseau de chemins**
    (candidates : `Waterfall_04_Big` ≈ (-598, -328), belvédère (-551, 43, -241) ; `Waterfall_05_Ribbon`
    ≈ (-154, 485), belvédère (-272, 29, 705) — transmis à l'agent chemins le 2026-12-12),
    ou en faire un spot « découverte » ;
  - si le relief est relancé (`Relief - Add Mountain Detail` repart de sa propre sauvegarde),
    relancer `Place Waterfalls` ; si la végétation est régénérée, relancer `Place Rapids`.
- 🟡 *(2026-12-12)* Brume lointaine gris pâle plutôt que bleue (réf. 22) : piste = évaluer la
  couleur dans `AtmoHorizonColor` (`AtmosphereCommon.hlsl`) à un angle de ciel un peu plus haut.
- 🟡 *(2026-12-12)* **Chemins en forêt façon sentier de pierres** (réf. utilisateur : marches de pierres
  moussues, feuilles mortes rouges, fougères en bordure, rayons de lumière) : remplacer la simple
  peinture de texture de `PathTerrainPainter` par des pierres/marches posées le long des chemins
  en forêt et en pente + bordure de fougères. À faire après les cascades.
  → **En cours (2026-12-12)** : `Tools/Claudius/Paths/*` (Dress Paths, Clear, Add Trail Branches, Build Path Assets),
  assets `PathStep_A-C`, `PathFlag_A-C`, `PathPaving_A`, `PathLeafLitter_A`, couche `PathEarth`, décalque de traces prairie.
  Branches cascade refaites (cascade 04 : 1161 m, cascade 05 : 2103 m dont ~290 m de gué) et Dress Paths relancé
  (5054 m, ~9 400 objets). Reste : (1) les branches font de longs détours / beaucoup d'eau (05) — garder ou ne
  garder que la 04 ; les couloirs du 1er run erroné restent peints/nivelés sur le terrain (pas d'Undo terrain :
  il a planté Unity) ; (2) captures game_view ; (3) couche PathEarth (8e, add pass) à valider visuellement ;
  (4) pierres/bâtons réalistes (`RealStone_1-6`, `RealStick_1-9`, `RealStickPile`, licence CGTrader royalty-free
  confirmée) intégrés en bordure (1126 pierres, 1819 bâtons) — à valider visuellement en jeu.
- 🟡 *(2026-12-12)* **Réseau de chemins : voies dupliquées** (`WorldPopulation` / `PathNetworkPlanner`) : le réseau
  contient des chemins identiques (ex. P5 = P11) et des voies parallèles à 3-5 m (P13 / P14) entre les mêmes lieux —
  ex. 4 gués parallèles sur l'îlot près de Zone_Storage_01 (~(-5, -57)). Contournement côté habillage : Dress Paths
  n'habille plus un tronçon à moins de `duplicateLaneDistance` (4 m) d'un chemin déjà habillé, mais la peinture de
  terre reste sous chaque voie. Vraie correction : dédoublonner / fusionner les arêtes dans le planificateur du réseau.
- 🟡 *(2026-12-13)* **Chemins : couvert forestier gonflé** (`PathSectionSampler.CountTrees`) : le classement
  Forêt / Prairie compte **tous** les prototypes d'arbres de terrain, y compris brindilles `RealStick_*_TR`,
  rochers `_TR`, `JungleBush`, `JungleStump`, `JungleLogFallen` → des tronçons de prairie peuvent être classés
  « forêt ». Corriger en ne comptant que les prototypes hauts (filtre de hauteur, comme `treeFernTallTree` pour
  les fougères arborescentes) — change le classement de tous les chemins, à faire avec un Dress Paths + contrôle visuel.
- 🟡 *(2026-12-13, agent chemins)* **Réseau organique (BUG-20261213-203354) — suites** : (1) `PathBranchBuilder`
  (Add Trail Branches) ajoute ses branches au réseau **avant** de construire `ProtectedAreaMap`, qui protège tous les
  points de chemin → le nivellement de ses branches est neutralisé (fondu à 0). Corriger en construisant la carte avant
  l'ajout (comme le fait `PathNetworkExtender`). (2) `VegetationExclusionMap.CapturePaths` dégage la même largeur
  (`pathClearance`) sous tous les chemins : à rendre dépendante du `PathTier` (sentes / pistes animales plus étroites)
  avant le prochain re-scatter de végétation. (3) Un **Populate World** complet remplace `network.paths` → les
  sentiers organiques sont perdus (le terrain peint reste) : relancer Extend Network après. (4) Phase 2 : pierres de
  gué sur les passages à gué des sentiers. (5) NavMesh : les pistes animales ne sont pas nivelées (pente brute).
  (6) *(2026-12-14)* `cascade_du_ruban` reste **non reliée** (Extend Periphery : aucune route). Les autres zones
  lointaines le sont (liens ≤ 2 km, lacets, rive la plus proche pour les zones sur l'eau). (7) **Rocks Reseat non
  lancé** après l'extension (arbres vérifiés : 0 flottant > 10 cm). (8) Habillage en données (`PathPropRenderer`) :
  coupure franche à la distance de culling (40 m pour les dalles, jusqu'à 120 m), sans fondu → pop-in possible en
  marchant, à évaluer en jeu ; ajouter un fondu tramé (dither) si gênant. (9) 8 grands arbres touchent encore le
  centre d'une piste animale (`BendAround` en 3 passes ne suffit pas quand deux troncs se gênent).
  (10) *(2026-12-14)* **Remodelage des sentiers non idempotent** (`PathGroundShaper`, lancé par chaque Dress
  Paths) : la cible est recalculée sur le sol déjà remodelé, et le plafond de 0,6 m s'applique au sol courant →
  chaque passage redéplace ~11k points et ~2k arbres, et la dérive se cumule. Correctif préparé hors Unity
  → ✅ *(2026-12-14)* **posé** : calcul depuis une hauteur de base stockée par tuile
  (`Library/ClaudiusDev/PathGroundBase/`, base = terrain du 14/12), éligibilité lue sur la base, écriture à la
  précision du terrain (size.y / 32766) ; 2 relances consécutives = 0 point, 0 arbre, 0 pic.
  (11) *(2026-12-14)* **Saynètes de bord de chemin** (BUG-20261214-144738, 13 histoires, `PathVignetteSet`) :
  → ✅ posées le 2026-12-14 (65 saynètes, 421 props, relance identique). Suites : (a) 2e lot lore : `LoreNote` près de
  certaines saynètes, mentions PNJ via `LoreLibrary`, points d'intérêt sur la carte (clé = id de saynète dans
  l'octet `story` de `PathProps.asset`) ; (b) convertir en URP Gardening Tools (couteau, pelle, scie) et Baskets :
  le placer les saute tant qu'ils sont roses ; (c) vraie croix de tombe et borne gravée (aujourd'hui de fortune :
  bâtons liés, roche étirée) ; (d) beaucoup de candidats refusés pour la pente (jungle en relief) : campement, carcasse, abri sous-représentés ; (e) ✅ herbe des anciens emplacements de réglage : 20 taches (111 cellules) regarnies le 14 déc. (menu Vignettes > Restore Grass) ; (g) passage de géant faible (lit comme un chablis) : ajouter empreintes ou végétation couchée ; passerelle du ravin (1447, 205) : un pieu paraît suspendu sur la paroi ; (f) `Scrap_LandingGear.prefab` inutilisé (le maillage du train couvre toute la coque), à supprimer. ; (h) revue des captures (tableau « Vignettes des sentiers », 14 déc.) : faibles = cache de chasseur (trop petite, dispersée), tombe (minuscule et sombre sous canopée), fragments d'épave (la porte à plaque grise se lit comme une pierre tombale moderne), passage de géant ; à améliorer = charrette (la charrette reste une caisse, pas de roue), borne (trop mince, sans nom), abri (le séchoir ressemble à un panneau), offrande (à juger de nuit). ; (m) lot ChatGPT (37 histoires, 23 posées, 14 sans place) : 15 faibles sur 23 à la revue, surtout cachées par les grandes plantes du terrain ou trop petites ; bug : rocher flottant dans « La borne renversée » ; bonnes : chargement perdu, banc des deux anciens, faux tombeau. ; (i) lot ChatGPT (37 scènes, ids 14-50, `PathVignetteImport` depuis `specs/vignettes_chatgpt_v1.jsonl`, 15 déc.) : 23 posées sur 37 ; 14 à 0 copie faute de place (150 m de toute scène, 600 m des jumelles) : panier trop haut, fausse piste, forge, clôture franchie, lanterne renversée, corde de secours, garde et champignons, outils dans la mare, tronc scellé, camp du fugueur, pont en construction, dernier bois, cercle de garde, mauvais cadeau. Pistes : réduire les copies des cairns et bornes, ou baisser à 120 m ; (j) de grandes plantes à feuilles (arbres du terrain, pas l'habillage) masquent plusieurs scènes depuis le sentier : dégager les petits arbres du terrain entre la scène et le sentier ; (k) `WoodenBench` (RainFall) est teinté orange, hors ton : ne pas l'utiliser ; (l) le panneau `Wooden Sign` (Easy3D) se lit comme un piquet mince. ; (n) passerelle du ravin (1447, 205) : le tablier est solide depuis le correctif du bug 195924, mais il est au fond d'une gorge dont les parois montent à 65-80° de part et d'autre (infranchissables au `slopeLimit` de 45°) : revoir le tracé du sentier ou adoucir les berges à cet endroit ; (o) boîtes ajustées (bug 195924) : les petites pièces solides (bâtons `RealStick_*` de 5 cm, `RealStickPile`, `PathFlag_A`) reçoivent aussi un collider, inutile ; envisager de ne pas marquer solides les pièces de moins de 0,25 m, ou de les ignorer à l'ajustement. Le banc-tronc (`LogBench`) se franchit en l'escaladant au lieu d'arrêter le joueur.
- 🟡 Matériaux **magenta** : shaders cassés (non-URP / HDRP) → à reskinner en URP.
- ✅ *(2026-05-24)* `OrthographicFogAdapter` recalibré (défauts du code) :
  point1 (size 15, start 30, end 200) / point2 (size 2, start 10, end 60),
  aligné sur le vrai range de zoom 2-15. L'instance en scène garde
  toutefois ses anciennes valeurs sérialisées — `Reset` sur le composant
  via Inspector pour les réappliquer.
- 🟢 Lightmap baké unique en 1024² : basse résolution, AO/GI bakés grossiers.
  Monter la résolution / le nombre de lightmaps pour un baké net.
- 🔧 **Shader stripping** désactivé (`GraphicsSettings`) → Unity compile toutes
  les variantes. L'activer réduirait fortement le temps **et** la taille du build.
- 🟢 *(2026-12-12)* **Eau** : nouveau shader `Claudius/WaterURP` (mousse de rive,
  dégradé de profondeur, réfraction). Reste :
  - bande **mouillée / plus sombre** sur le terrain juste au-dessus de l'eau
    (shader `Assets/Shaders/Terrain/`) — non faite (risque de conflit) ;
  - **vagues en vertex** impossibles : le plan `WaterBlock_50m` a ~70 m entre
    sommets → vagues uniquement dans les normales. Mesh plus dense (ou
    tessellation) si on veut des vagues visibles en silhouette ;
  - pas de **réflexions planaires / SSR** (seulement ciel/probe) : les berges ne
    se reflètent pas dans l'eau ;
  - **végétation sous l'eau** (herbe/fougères peintes sous le niveau 1,5 m) :
    visible à travers l'eau, et la mousse l'entoure → filtrer le placement
    par altitude ;
  - pas de vue **sous-marine** (caméra sous l'eau = face arrière cullée) ;
  - la **mousse** est pilotée par la profondeur verticale : sur berge en pente
    très douce les bandes s'élargissent, sur falaise elles disparaissent.

- 🟡 *(2026-12-12)* **Imposteurs / forêt lointaine / GPU Resident Drawer** (session perf rendu, en cours) :
  - fait : `FarForestRenderer.cs` v2 compilé ; JungleGiant/Palm/TreeFern rebakés en mode
    « forêt lointaine » (dernier LOD maillage → 0,05, enfant Impostor inactif), rochers _TR
    (Rock1A, Rock1LOD_grup5, Rock2, Rock3, Rock5A, Rock6A — parois) en imposteur dernier LOD.
    Falaises Blender `Cliff_*` abandonnées (désactivées du profil) → pas d'imposteur.
    RealTree_A/B/C aussi en mode forêt lointaine (rebakés en mip 0 → plus de taches pâles).
    Mesure éditeur, vue large (61 k instances forêt lointaine) : **18 457 → 5 483 batches**
    (−70 %), SetPass ~313→320, 13,8 M → 11,8 M tris. `CrownGrowth` 0,6 (couronnes
    gonflées au loin pour boucher les trous). Compilation async des shaders **désactivée**
    (EditorSettings) contre le placeholder cyan → hitchs éditeur à la 1re compilation.
  - GPU Resident Drawer (+ occlusion GPU), Forward+ et BRG « Keep All » **activés**
    (2026-12-12) — vérifs visuelles et build FPS en cours. FoliageURP / WaterURP n'ont pas
    de DOTS instancing → hors GPU Resident Drawer (rendu classique) ; à ajouter si gain.
  - ✅ *(2026-12-13)* « 3,8 fps en build » = **faux problème** : session Windows déconnectée
    (écran virtuel `WinDisc`) → la vSync cadence Present à ~4 Hz et l'écran n'est pas dessiné.
    Mesure réelle (caméra principale rendue hors écran en 1920×1080, Ultra, RTX 3090) :
    **~6 ms (~165 fps) avec imposteurs, 7,5 ms (134 fps) sans**. Le frame est limité CPU :
    ombres / MSAA / SSAO / décals / atmosphère / eau / GPU Resident Drawer ≈ sans effet ;
    gros postes = arbres du terrain (~2 ms), **caméra de la mini-map (~1,6 ms : re-rend toute
    la scène chaque frame)**, forêt lointaine (~0,6 ms). Pistes : mini-map rendue 1 frame sur N
    ou culling mask réduit. Re-mesurer avec l'écran physique actif.
    Build complet : ~108 min (variantes de shaders, en hausse avec Forward+ / BRG Keep All).
    Banc d'essai : `Assets/Scripts/Rendering/RenderBenchmark.cs`, lancer le build avec
    `-claudiusBenchmark` → `%USERPROFILE%/AppData/LocalLow/DefaultCompany/Claudius/benchmark.txt`.
  - transition 0,05 maillage → imposteur sans fondu (le terrain ne fait pas de crossfade) : pop visible de près.
  - pas d'hémisphère inférieur ; écorce/roche en Lambert (blend terrain perdu sur les rochers imposteurs).
  - idée : `_AtmoForestMap` (ForestDensityMap) pourrait teinter le sol du terrain en vert sombre sous forêt au loin.
  - rochers de paroi fortement inclinés : l'imposteur ne couvre que l'hémisphère supérieur
    (en espace objet) → vue par-dessous approximative.
  - constat : les arbres de terrain avec LODGroup **ignorent `treeDistance`** (seules les hauteurs
    de LOD les cullent) et coûtent **1 draw call chacun** (~12 k dans la vue large).
  - à faire : vérifier torches / feux / décals / atmosphère en Forward+ ; limite D3D11 16 samplers
    (TerrainLitHexTiled en Forward+) ; mesure FPS en build avant/après.
  - `RemoveImpostor` en mode forêt lointaine ne restaure pas la hauteur de cull d'origine du dernier LOD.

## Dette technique — code mort / non câblé (audit 2026-05-20)

### Décisions en attente
- ✅ *(2026-05-25)* **AdventureJournal** = journal d'aventure narratif IA (touche L,
  panel "AdventureJournal" dans UnifiedUIManager). Branché et actif — pas du code mort.
- **DynamicAssets / CSM / Meshy** (~12 fichiers) — sous-système instancié en scène
  mais déconnecté du jeu (Phase 2 jamais faite) : reprendre ou geler proprement ?
- `MeshyGenerator` vs `CSMGenerator` — deux générateurs concurrents : lequel garder ?
- Garder `QuestMarkerDebugger` / `QuestDebugger` comme outils de debug, ou retirer ?

### 🔧 À nettoyer
- Package `com.unity.ai.toolkit` : appelle en boucle une API beta Unity retirée
  (`generators-beta.ai.unity.com` → `ApiNoLongerSupported`) → **pollue le log
  éditeur** même au repos. Le projet ne s'en sert pas → retirer ce package (et
  vérifier les autres `com.unity.ai.*` inutilisés).
- ✅ *(2026-05-24)* Curseur consolidé derrière `SmartCursorManager`
  (autorité unique, déjà en place). Restaient des `Cursor.visible`/
  `Cursor.lockState` parasites dans `GameLoadingManager` et `MainMenuUI` —
  retirés. `PauseMenuUI` était déjà clean.
- ✅ *(2026-05-24)* Blocs de code commentés retirés (auto-save dans
  `SaveGameManager`, quick-save dans `SaveMenuIntegration`).
- Supprimer le code mort de `AIDialogueManager` rendu inutile par la refonte B2 :
  `GetQuestInstructionsForNPC`, `GetAvailableQuestOptionsForAI`,
  `GetRoleSpecificQuestExamples` (~175 lignes).
- ✅ *(2026-05-25)* `PauseMenuUI.Pause()` retirée (aucun caller externe,
  pas de wire scène). `Resume()` conservée (utilisée par `SaveSystemUI`).
- ✅ *(2026-05-25)* `UnifiedUIManager.OpenPanel` / `ClosePanel` retirées
  (passe-plats sans caller externe).
- Nettoyer les `Debug.Log` restants : CSM*, DynamicAsset*, *Tester, NPCQuestTurnIn,
  QuestJournal, PlayerController, StaminaUI, CompanionSpeedSync, DialogueUI,
  AIDialogueManager.
- Audit « bonnes pratiques » **fait** → `.claude-docs/AUDIT_CODE.md` (C# style
  guide + architecture ScriptableObjects). Action concrète qui en ressort :
  remplacer les `FindObjectsByType` répétés (NPC, QuestZone, QuestObject) par
  des **SO Runtime Set** (enregistrement en `OnEnable`/`OnDisable`).
  ⏸️ *(2026-05-25)* Évalué : 14 occurrences, dont 2 dans `QuestMarkerSystem`
  appelées depuis Update. Pas urgent (aucun bottleneck profilé) — à
  reprendre si perf devient un sujet.

### 🔧 Code mort — supprimables (vérifier en scène avant ; dumps datés 2025-07)
- ✅ *(2026-05-25)* `NotificationTester`, `InventoryDebugger`, `AudioSettingsUI`,
  `MusicZoneTrigger`, `QuestMarkerCustomizer` supprimés (0 instance en scène,
  aucun caller).
- ✅ *(2026-05-24)* `APITester` retiré de `Game.unity`.
- ✅ *(2026-05-24)* `AssetManagerTester` retiré de `Game.unity`.

### Audit SOLID / DRY du 2026-12-12 (reste à faire)

Fait ce jour-là (non commité, à tester) : 6 scripts orphelins supprimés, 61 méthodes
jamais appelées retirées (~1 600 lignes), `SceneNames`, `AILineParser`,
`QuestZone.GetRandomSpawnPoint()` (remplace une réflexion sur un champ privé).

- 🔴 **Menu principal : deux contrôleurs actifs** — `MainMenuUI` (sur `Canvas`) et
  `MainMenuManager` (sur `Manager/MainMenuManager`) sont câblés sur les **mêmes
  6 boutons** dans `MainMenu.unity` : chaque clic déclenche deux handlers (deux
  chargements de scène, deux logiques « Continuer » différentes, l'un met
  `timeScale` à 0, l'autre à 1). En garder un seul (`SaveSystemUI` appelle
  `MainMenuManager.LoadGameWithSave`) et supprimer l'autre. À tester en Play.
  → *2026-12-13* : `MainMenuUI` **désactivé** dans la scène (agent UI) ; `MainMenuManager`
  reste seul. Une fois « Continuer » validé en jeu, supprimer `MainMenuUI.cs`
  (référencé nulle part ailleurs). « Continuer » validé en Play le 2026-12-13
  (charge `save_4`, écran de chargement, joueur actif) : la suppression peut se faire
  dès que la scène MainMenu modifiée est sauvegardée.
- 🔧 **Sauvegarde de test `save_4.json`** (2026-12-13) — créée par l'agent UI pendant
  les tests du menu de sauvegarde, dans `persistentDataPath/saves/` ;
  `PlayerPrefs.LastLoadedSave` pointe dessus. À supprimer (menu « Charger une partie »
  > Supprimer) si l'utilisateur n'en veut pas.
- 🔴 **Nouvelle partie sans remise à zéro ?** — `AIDialogueManager`, `WorldLore`,
  `RumorPool`, `LoreLibrary`, `QuestJournal`, `PlayerWallet`, `PlayerInventory`
  sont `DontDestroyOnLoad`, et `WorldLore.ClearForNewGame()`,
  `AIDialogueManager.ClearAllHistory()` / `ResetConversation()` ne sont appelées
  nulle part. Vérifier : Jeu → Menu → Nouvelle partie garde-t-il mémoire des PNJ,
  crédits, inventaire, quêtes ? Si oui, câbler un reset unique au « New Game ».
- ✅ *(2026-12-12)* Composants morts retirés de `Game.unity` et scripts supprimés :
  `AssetMappingTester`, `InventoryManager` (coquille vide), `SkyboxFixer`,
  `OrthographicFogAdapter`, + script manquant `Suimono_UnderwaterFog` sur la
  caméra. `FogController` ne teste plus l'adaptateur.
- 🔧 `ExcludeFromTransparency` (4 objets en scène) : marqueur qu'aucun script ne lit.
- ✅ *(2026-12-12)* `SimpleTerrainCutout` supprimé (inutile depuis la collision
  caméra de `CameraFollow`). `URPCameraObstacleHandler` reste (fondu des objets
  hors `collisionMask`).
- 🔧 **Classes trop grosses (SRP)**, à découper quand on y retouche, pas en masse :
  `SaveGameManager` (~1 140 lignes : collecte + application + fichiers + slots),
  `AIDialogueManager` (~1 030 : prompts + HTTP + mémoire + analyse quête/shop),
  `QuestObject` (~930), `DialogueUI` (~830).
- 🔧 `WorldNPCPopulator` / `ShopCatalogGenerator` : même amorçage (hook
  `sceneLoaded`), même garde « provider configuré », même tri par distance au
  joueur. Factoriser au 3ᵉ générateur du même type (dinosaures ?).
- 🟢 `MockAIProvider` : aucun appelant (pas de tests) — gardé comme point d'entrée
  de test documenté dans `AIService`.

## Évolutions

- 🟡 *(2026-12-13, BUG-20261213-202539)* **PNJ qui accompagne vraiment le joueur** : le
  chat promet « suivez-moi / allons-y ensemble » alors que le PNJ ne bouge pas. Piste de
  feature : état « accompagne le voyageur » dans `NPCRoutine` (suivi du joueur, retour à
  sa routine), déclenché par l'analyse IA ; à défaut, interdire la promesse dans le prompt.
- 🟡 *(2026-12-13)* **PNJ qui radotent sur le danger** — *partiellement traité (fix3)* : la ligne
  « Danger » n'est plus dans le préfixe fixe ; dès qu'une réplique du PNJ nomme l'espèce, elle
  devient « Vous avez déjà mis le voyageur en garde… » (`AIDialogueManager.ToneDownDangerIfTold`).
  Test Ollama (Zoran) : la bascule marche, mais qwen2.5:7b cite encore les raptors dans 2 répliques
  sur 4 (le nom de lieu « plateau des raptors » l'y pousse). Piste suivante : nettoyer aussi les
  réponses (post-traitement) ou tester un modèle plus gros.
- 🟡 *(2026-12-13, fix3)* **Biais des exemples de rôle** : `roleSpecificExamples` est maintenant
  envoyé au chat. Le PNJ Zoran (Ingénieur, donc asset Default) a repris presque mot pour mot
  l'exemple « boussole dans les ruines ». Le garde-fou de l'analyse (`RejectUngroundedExampleObjects`)
  ne vise que les exemples de l'analyse. Pistes : plusieurs exemples variés par rôle, un exemple
  tiré au hasard par conversation, ou un asset dédié à l'Ingénieur.
- 🟡 *(2026-12-13, fix3)* **Analyse de quête qui ré-émet la même mission** à chaque réplique
  (« ok », « d'accord » → même `[QUEST:FETCH:boussole:…]`). Le dédoublonnage aval (QuestEquivalence)
  doit l'absorber : à vérifier en jeu qu'une seule mission est proposée.
- 🟢 *(2026-12-13)* **Cache de population de dev (`DevPopulationCache`)** : si le cache a été écrit
  avant l'arrivée des marchands itinérants, le Play suivant les génère par l'IA, et la passe de
  catalogues qui suit redemande aussi l'IA pour les PNJ qui avaient répondu VIDE (catalogue vide). Cela
  ne se produit qu'une fois (le cache est réécrit avec les marchands). Piste : mémoriser dans
  `NPCSaveData` que le catalogue a déjà été tranché.
- 🟡 *(2026-12-13)* **Noms de PNJ uniques hors populator** : `NPCNames.MakeUnique` (prêt, posé avec le
  garde-fou du populator) n'est pas appliqué aux marchands itinérants (`TravellingMerchantManager.Spawn`) :
  un marchand homonyme d'un habitant serait confondu au chargement (la save identifie les PNJ par leur nom).
  Une ligne à ajouter. Les prompts des catalogues (`ShopCatalogGenerator` : « lore space-opera »,
  `lasergun_leger`) et des marchands restent à passer au lore colons low-tech.
- 🟢 *(2026-12-13)* **Météo pour les PNJ** : aucun système météo n'existe (seule la brume
  matinale `AmbienceDirector.MistFactor` est lue). Quand une météo arrivera, ajouter une
  ligne dans `NPCWorldContext.Build` (bloc « Contexte » du prompt de chat, ~1 ligne).

- 🟡 *(2026-12-13, BUG-20261213-134213)* **Vue FPS** demandée par l'utilisateur : bascule
  3e personne ↔ 1re personne (touche), caméra à la hauteur des yeux du corps GanzSe,
  masquage de la tête, réglage FOV. Toucher `CameraFollow` (collision décor déjà gérée).
  → en cours (agent caméra, 2026-12-13).
- 🟠 *(2026-12-13)* **NavMesh pour PNJ et faune** (AI Navigation 2.0.10 installé, inutilisé ;
  Kingdoms l'utilise). Monde statique → bake éditeur, rebake en fin de chaîne de regen.
  Étapes : (1) PoC sur 1 tuile dense avec village — temps de bake, taille, arbres de terrain
  pris en compte ?, sortie de bâtiment, plateforme, eau exclue ; (2) PNJ sur tout le monde,
  feelers en secours ; (3) faune avec 2-3 gabarits d'agent. **Décision utilisateur** : les
  sauropodes évitent la jungle **dense** mais traversent les arbres **moyens** → le NavMesh
  « grand gabarit » ne doit compter que les gros troncs comme obstacles. ADR à écrire.
  Pièce à conviction (BUG-20261214-121642) : le marchand ambulant Togor Ulgar (196, -128),
  à 21 h, est resté collé au tronc d'un JungleGiant posé sur le sentier (contreforts
  `TreeColliderProxy`). Sous les yeux du joueur, son seul recours était de sauter des points
  du sentier, tous derrière le même arbre. Contournement latéral préparé (lot f7c) ; avec un
  NavMesh, l'arbre serait un obstacle découpé, sans ce rattrapage au cas par cas.
  Pièce à conviction (test des corvées PNJ, 2026-12-14, jour 1 vers 8 h 20) : Rei Kim
  (charpentier, corvée tas de bois), parti de (-22, -33) vers (-94, -31), n'est passé que de
  73 à 66 m de son but en 2 min de jeu (pos. (-31, -50) : il s'écarte vers le sud au lieu
  d'avancer). Les autres PNJ du même test font 60 à 80 m en 1 à 2 min. Probable route
  `NPCTravel` en détour ou capteurs qui patinent : à rejouer avec le debug NPC. → 2026-12-18 : PNJ sur tout le monde posé (lot navmesh_monde, ADR 0006) ; reste la faune.
- 🟡 *(2026-12-13)* **Passe « monde crédible »** — l'utilisateur autorise à tout modifier
  (props, décors, zones, suppression) pour un monde crédible : villages organisés, zones
  sur la terre ferme (le centre de l'ancienne carte ×4 est un lac), props cohérents entre
  eux. Partir de la grande carte (M) pour repérer les incohérences.
- ✅ *(2026-12-13, BUG-20261213-164959)* **Mode chasse / furtif** livré (touche C,
  `Scripts/Player/Stealth/`, à valider en jeu). Restes :
  - 🟡 **Animation accroupie** : le corps GanzSe n'a pas de clip « crouch » ; en mode furtif
    le joueur marche juste plus lentement. Ajouter un clip accroupi (idle + marche) et un
    booléen Animator `Crouch` piloté par `StealthMode.IsActive` (+ caméra un peu plus basse
    dans `CameraFollow`).
  - 🟢 Les volants (`FlyerManager`) ne sont pas surlignés (pas des `CreatureBrain`).
  - 🟢 Les PNJ (`NPCThreatResponse`) ignorent le mode furtif ; seule la faune y réagit.
- 🟡 **LLM embarqué** — un LLM dans le build pour jouer sans coût d'API.
  Spec : `.claude-docs/SPEC_LLM_local.md`. ✅ Faits : abstraction `IAIProvider`,
  multi-backend (OpenAI / Ollama), `gpt-4o-mini`, refonte B2 du dialogue,
  validation des tokens, mémoire de conversation. **Reste le cœur** : intégrer
  **LLMUnity** + un modèle GGUF dans le build, sélecteur Cloud/Local dans les
  Options, et choisir/mesurer le modèle embarquable sur PC modeste.
- 🔴 **Sécurité — clé API dans le build** : `APIConfig.OPENAI_API_KEY` est en
  dur, donc compilée dans le build → extractible par décompilation. Acceptable
  en dev, **interdit pour une distribution** (zip/Steam) : la clé se ferait
  pomper. À résoudre avec le LLM embarqué, ou un schéma « bring-your-own-key ».
- ✅ *(2026-05-24)* **Système de récompense / crédits** — `PlayerWallet`,
  `QuestRewardScale`, attribution au turn-in, save/load, toast au gain,
  **affichage dans l'inventaire** (ligne crédits auto-générée en tête).
- 🟡 **Mécanique d'escorte / PNJ qui se déplacent** — actuellement
  l'IA a interdiction de dire « suivez-moi » dans les prompts globaux
  parce qu'aucun PNJ ne se déplace réellement avec le joueur. Quand on
  aura une vraie mécanique de PNJ qui marche jusqu'à un lieu (escort),
  retirer cette règle dans les `AIPromptConfig` pour libérer ce type de
  formule. Pré-requis : path-following PNJ, état "en route", animation.

## Nage (2026-12-12)

Livré (à tester en jeu) : `PlayerSwimming` (état sec / pataugeage / nage,
flottaison, nage rapide + stamina, aide à la sortie sur la rive),
`PlayerSwimEffects` (ronds dans l'eau, éclaboussures, sons, posture, torche
éteinte), service `WaterLevel`, caméra au-dessus de l'eau, compagnon qui attend
sur la rive.

- 🟡 **Animation de nage** — aucun clip de nage dans le projet : repli = course
  ralentie + buste penché. Récupérer sur Mixamo « Swimming » + « Treading Water »
  (FBX for Unity, sans skin), les poser dans `Assets/Models/Player/Swim/`
  (Rig = Humanoid, Loop Time), puis **Tools > Claudius > Player > Setup Swim
  Animator States**.
- 🟡 **Sons de nage** — emplacements vides : `Assets/Resources/Swim/Strokes/`,
  `Swim/Splashes/`, `Swim/TorchHiss/` (prompts ElevenLabs dans le rapport de
  l'agent nage / journal).
- 🟡 **Plongée** — pas de nage sous l'eau pour l'instant (on ne peut pas couler).
  Suite possible : plonger (Ctrl), jauge d'air, `WaterUnderwater` déjà prêt
  pour l'effet caméra.
- 🟡 **Noyade / épuisement** — à 0 de stamina on nage au ralenti, sans danger.
- 🟢 **Compagnon nageur** — il attend sur la rive ; le faire nager/flotter.
- 🟢 **DRY niveau d'eau** — `AmbienceBiomeSampler.FindWaterLevel` et
  `CreatureFootprints.waterLevel` (1.5 en dur) devraient lire `WaterLevel`.
- 🟢 **Créatures et eau** — les prédateurs suivent-ils le joueur dans un lac ?
  (non vérifié).

## Écosystème prédateurs / proies (2026-12-12)

- 🟡 **À tester en jeu par l'utilisateur** : `EcosystemManager` (auto-créé dans
  Game), ours + lapins importés de Kingdoms. Activer `ecosystemDebug` sur
  `GlobalDebugManager` (scène) pour l'overlay (courbes, vitesse x1…x1000).
- 🟡 Pas de sons pour l'ours et le lapin (`CreatureVoice` vide) — générer des cris
  (ElevenLabs) comme pour les dinosaures.
- 🟡 Les créatures « vivantes » apparaissent à 170 m sans test de visibilité :
  pop possible dans le champ de vision par temps clair (le brouillard le masque
  en général). Envisager un spawn hors frustum.
- 🟡 Les PNJ ne se souviennent pas d'une mise à mort vue de près (seules les
  « nouvelles de la faune » globales vont dans le prompt via `FaunaLore`) ; brancher
  `NPCCreatureMemory` sur un nouvel incident « mise à mort » si utile.
- 🟢 Dinosaures sans animation de mort / de repas : chute procédurale sur le
  flanc + coups de mâchoire (Attack) sur la carcasse. Animer Death / Eat dans Blender.
- 🟡 *(2026-12-12)* **T-rex : clip Walk à refaire dans Blender** — pas trop court (≈ 0,39 × hauteur de hanche :
  1,5 m à l'échelle réaliste 1,0 contre 3-4 m pour un vrai T. rex) et pattes écartées (pieds à ±1,3 m de l'axe :
  piste large, alors que les pistes de théropodes sont étroites). Contourné par `CreatureFootprints.trackwayGauge`
  = 0,35 (empreintes ramenées vers l'axe, décalées jusqu'à ~0,85 m du pied réel). Vraie correction : foulée plus
  longue + pieds sous le corps, puis remettre `trackwayGauge` à 1 et recaler `walkSpeed`.
- 🟢 Raptor / T-rex posés à la main près des villages (scène) : volontairement
  **non adoptés** par l'écosystème (règle « chasseurs hors des villages ») — ils
  gardent l'ancien comportement. Les supprimer ou les déplacer si on n'en veut plus.
- 🟢 `extinctSince` (délai de recolonisation) n'est pas sauvegardé : après un
  chargement, une espèce éteinte attend de nouveau le délai complet.
- 🟢 Les hardes ne se déplacent pas (centre de territoire fixe) ; une dérive lente
  du centre rendrait les migrations visibles. *(Les trajets motivés `CreatureTrips` du
  2026-12-13 les font bouger dans et autour du territoire, mais le centre reste fixe.)*
- 🟢 *(2026-12-13)* **Trajets motivés (`CreatureTrips`)** — restes :
  - Trajets en ligne droite : refusés s'ils traversent l'eau, mais un relief infranchissable
    peut encore faire échouer un trajet (≈ 10 % n'arrivent pas, la créature repart ensuite).
  - Les sauropodes (rayon ≥ 1,2 m) ignorent les arbres du terrain pour ne pas rester bloqués
    dans la jungle : ils traversent visuellement les troncs fins.
  - Fuite (`EnterFlee`) : pas de test d'eau sur la direction de fuite (comportement antérieur).
  - Seuls les animaux liés à l'écosystème ont des motifs ; raptor / T-rex posés à la main
    gardent l'errance aléatoire.
- 🟢 *(2026-12-13)* **Traces en mode chasse** : sous un feuillage dense (jungle), les traces
  luisantes sont masquées par les fougères (ZTest normal). Envisager un passage « à travers »
  très atténué si le pistage en forêt est trop dur. Les prefabs Brachio / TRex / Raptor gardent
  les anciens champs `maxPrints / lifetime / fadeDuration` sérialisés (ignorés, nettoyés à la
  prochaine sauvegarde du prefab).
- 🟢 Ours / lapins : modèles in-place, vitesses estimées (ours 1,2 / 4,5 m/s,
  lapin x6 sur le clip Run) — ajuster si les pieds glissent.
- 🟠 Ours / lapins **stylisés** (Kingdoms) : les matériaux réalistes
  (`Assets/Materials/Creatures/Bear_Realistic.mat`, `Rabbit_Wild.mat`) corrigent
  couleurs et yeux, mais pas les proportions (grosse tête ronde de l'ours, lapin
  « chibi » à grosses oreilles) ni la cadence du saut du lapin (clip Run accéléré
  x6). Pour la direction artistique réaliste, il faudra des modèles de
  remplacement : ours brun ~2 m (bosse d'épaule, tête allongée), lapin de garenne
  ~40 cm, skinnés, avec idle / walk / trot / run / attack / eat / sleep / death
  en root motion ou in-place avec vitesses connues, PBR (albedo, normal, AO,
  fourrure par cartes ou shells).
- 🟢 Faune volante : `EcosystemManager` pourrait implémenter
  `FlyingFaunaHooks.Population` (`IFlyingFaunaPopulation` : nombre de vols par
  zone, foyers persistés dans `EcosystemSaveData`). Pas encore branché : les
  volants tournent en autonome.

## Faune volante — oiseaux et ptérosaures (2026-12-12)

Livré (à tester en jeu) : `FlyerManager` (auto-créé dans Game), configs
`Assets/Settings/Fauna/Resources/Flyers/` (`SmallBirds`, `Pterosaurs`), modèles
provisoires Blender (`ArtSource/Fauna/Flyers/scripts/flyers.py`), shader
`Claudius/Fauna/FlyerFlap`, `FaunaAlarm.Raise(position, rayon)` appelé par le
rugissement des créatures (`CreatureVoice.Roar`).

- 🟠 **Vrai modèle de Ptéranodon** — l'utilisateur cherche un modèle réaliste
  (envergure ~6,5 m). Deux voies sans code : mesh statique + shader FlyerFlap
  (+Z avant, ailes sur ±X, régler `shoulderHalfWidth` / `wingHalfSpan`), ou
  prefab riggé avec Animator (`Flap`, `FlapSpeed`, `Speed`, `Perched`,
  `TakeOff`) en `renderMode = Prefab`. Voir le tooltip de `renderMode`.
- 🟡 **Sons** — emplacements vides dans les deux configs (cris, alarme, battements,
  envol, plongeon) : prompts ElevenLabs dans le journal / rapport de l'agent.
- 🟡 **Chasse des ptérosaures** (hors périmètre) : plonger sur un lapin / un
  poisson, emporter une proie ; aujourd'hui ils ne font qu'effleurer l'eau.
- 🟢 **Écosystème** : `EcosystemManager` n'implémente pas encore
  `IFlyingFaunaPopulation` (voir section Écosystème) : effectifs et foyers des
  volées non persistés, régénérés à chaque chargement.
- 🟢 **Perchoirs partagés** : deux volées peuvent viser le même arbre / la même
  falaise (pas de réservation) ; les petits oiseaux se posent sur la cime
  (pas dans le feuillage).
- 🟢 **Ombres** : ombre portée réelle dans la distance d'ombre URP (80 m), tache
  douce au sol au-delà (ptérosaures seulement). Pas d'ombre sur la canopée pour
  la tache.
- 🟢 **Autres bruits forts** à brancher sur `FaunaAlarm` (explosions, coups de feu si un jour il y en a).

## Carnet de faune (2026-12-13)

Livré (à tester en jeu par l'utilisateur) : carnet (K), esquisses runtime + esquisses de
référence cuites (*Tools/Fauna/Bake Reference Sketches*), quêtes OBSERVE, console `fauna`.

- [x] Observation en maintenant O (posée le 2026-12-15, BUG-20261215-143815) : en vue à la 3e personne, le zoom des jumelles reste centré sur le joueur, qui remplit le milieu de l'écran. Il grossit donc surtout le personnage et peu un animal lointain. Piste : pendant le zoom, viser devant le joueur (dans la direction de la caméra) ou passer en vue subjective. — **Fait le 2026-12-15 (à valider en jeu)** : avec les jumelles, maintenir O passe en vue par les yeux, au cap de la caméra, presque à l'horizontale ; la souris vise ; au relâchement, la vue 3e personne revient à l'identique (`CameraFollow.BeginScopeView` / `EndScopeView`).

- 🟠 **Licences des polices** Adelia et Aquiline Two (fournies par l'utilisateur) : licence
  commerciale à vérifier avant distribution (`ArtSource/IMPORTED_ASSETS_LICENCES.txt`).
- 🟡 **Taille des sauvegardes** : ~110-190 Ko de base64 par esquisse (PNG 640x480 RGBA), soit
  ~1 Mo de JSON avec les 5 espèces. Option : JPG + masque alpha 1 bit, ou 480x360.
- 🟡 **Cadrage caméra** : la caméra de jeu plonge fort et ne voit qu'environ 12 m devant au
  zoom par défaut ; les grandes créatures (brachiosaure, T-rex) se cadrent mal. Le suivi exige
  3 os visibles dans le cadre (marge 10 %) : un brachiosaure dont on ne voit que les pattes ne
  compte pas. Les jumelles (G) multiplient la portée.
- 🟡 Un animal qui fuit (lapin) se laisse difficilement observer jusqu'au bout (progression
  x0,4 une fois repéré, plus le recul). Voulu, mais à vérifier au ressenti.
- 🟢 **Volants** (oiseaux, ptérosaures de `FlyerManager`) absents du carnet : ils ne sont pas
  des `CreatureBrain`. v2 : esquisse + entrée par config de volée.
- 🟢 Une seule esquisse par espèce (remplacée si meilleure) ; v2 : planche de plusieurs
  esquisses (postures, jeunes).
- 🟡 *(2026-12-13)* **`FoliageOcclusion`** : grille construite à la première observation
  (~156 ms pour 474 000 arbres, un à-coup unique) ; la précharger au chargement de la scène
  (ou en tâche de fond) si l'à-coup gêne. Les buissons sont des ellipsoïdes de forme (×0,7) :
  ajuster `FoliageShrink` si l'observation en forêt paraît trop stricte ou trop permissive.
  Coût ~30 µs par ligne de vue (8 lignes max par créature candidate, toutes les 0,2 s).
- 🟢 *(2026-12-13)* Prime du carnet : les comportements vus à la découverte sont inclus dans
  les 15 cr ; la console dev `fauna` paie aussi la prime (sans conséquence en jeu).
- 🟢 `ReaderPanel` utilise encore `enableWordWrapping` (obsolète en TMP / ugui 2.0) — warning
  préexistant, remplacer par `textWrappingMode`.

## Survie, besoins, chasse réelle, passer le temps (décidé 2026-12-13)

Décisions de l'utilisateur (2026-12-13) : le jeu passe en **survie**. Voir ADR 0001 et `specs/SPEC_survie.md`.
- [x] **Passer le temps, version hybride** : time-lapse de 3 à 5 s (physique ×10 au plus), puis saut à l'heure visée ; PNJ et faune replacés selon leur routine. Durée de 1 à 24 h, « jusqu'à l'aube », « jusqu'au soir ». Pas de ×60 continu comme dans Kingdoms (buggé). → livré (défilement visuel + rattrapage, panneau H, plafond 25 h).
- [x] **Besoins des PNJ** (faim, soif, fatigue) qui pilotent la routine : manger, boire à l'eau, dormir (maisons NPCHome), chasser. → livré.
- [x] **Chasse réelle de tout gibier**, raptors compris (en groupe). La faune devient mortelle : PV, dégâts, mort, butin, renouvellement des populations. Hors du champ du joueur, chasse simulée. → livré.
- [x] **Survie du joueur** : faim, soif, fatigue avec dégâts ; PV, mort et respawn ; manger, boire, dormir. → livré (P2).
- [x] Rédiger l'ADR « passage en jeu de survie ». → ADR 0001.

- [~] **Survie P3b** (reporté de P3, 2026-12-14) : points de loot, stocks de boutique, onglet « Vendre » (les trophées ne se vendent pas encore), quotas de chasse des PNJ. En attendant, le fusil s'achète chez l'armurier (260 cr). → livré sauf les points de loot (aucun LootPoint) : ligne gardée pour eux.
- [ ] P3 : aucun modèle d'arme en main (projectiles en cylindres) ; son S1 du fusil remplacé par une détonation procédurale ; la boutique affiche « Fleche » sans accent et vend les flèches à l'unité (prévoir un achat par lot).
- [x] P3 : le brachiosaure ne prend aucun dégât. **Confirmé par l'utilisateur le 2026-12-14 : brachiosaure invulnérable.**
- [~] **Corvées PNJ, finition** (2026-12-14, posées : potagers, peaux, tas de bois, coupe en lisière, cueillette) : racloir invisible (13 cm, à agrandir) ; fer de hache trop petit et carré, on dirait un marteau ; le bûcheron reste de trois quarts vers la caméra au billot (rotation de la racine −38° → environ −30° à tester) ; jamais observé sur une matinée entière sans forçage. Puis P4 (garde-manger alimenté par les corvées), P5 (troupes de chasse). → bûcheron à −30° (lot corvees) ; hache et racloir modélisés ; racloir scale 0,5 à juger.

## Retrait du sci-fi (décidé 2026-12-13)

Décision de l'utilisateur : retirer tout ce qui est sci-fi.
- **On garde** : les plantes alien lumineuses, le lore des colons sur une autre planète (Zorion, dinosaures) et la combinaison du joueur (space_man).
- **Nuance (2026-12-13)** : l'univers reste space opera (colons venus des étoiles) ; seuls les matériaux et la technologie avancés sont exclus, « pas encore » (une montée technologique reste possible plus tard). Reformuler les mentions « space opera », ne pas les effacer.
- [x] **Épave de la navette ARES** (passe 1, 2026-12-14, à valider en jeu) : objet `ShuttleWreck` (ex-`Shuttle`, prefab dépaqueté) posé en (96, 1.41, -268), rot (-9, 97, 6), sur la rive est du lac au sud du Hangar : queue dans l'eau, nez enfoncé dans la colline. Train, feux, lueur moteur et 32 meshes `Col_*` retirés ; 34 BoxColliders remplacés par 3 boîtes pleines (on n'entre pas). Matériaux `Assets/Models/Vehicles/Shuttle/Materials/Wreck/*_wreck.mat` (rouille BauerVision + mousse en détail, masque `wreck_moss_mask.png`), originaux gardés. `Overgrowth` : 180 plantes (mousse, Pyrrosia, rideaux de mousse sur les flancs, fougères au sol). 111 arbres du `Terrain` retirés sous la coque. Capture : `Captures/wreck/wreck_day_shore.png`.
  - 🟡 **Sauver `Game.unity`** : sur disque la scène référence encore le script `ShuttlePilot` supprimé (Missing Script au rechargement tant qu'elle n'est pas sauvée).
  - 🟢 Vraies lianes (pas de prefab dans le projet : les « rideaux » sont des `JungleMossClump` verticaux) ; amorce de sentier vers l'épave non faite ; la coque centrale est une carcasse ajourée (modèle tel quel).
  - 🟢 `Prefabs/Vehicles/Shuttle.prefab` n'est plus utilisé en scène : à supprimer ou garder comme source.
- [x] **Navette pilotable retirée** (2026-12-14) : `ShuttlePilot.cs` et `World/Shuttle/` (6 fichiers) supprimés, composant retiré de `Hangar_Zone/SpaceShuttle_01_metal` (le mesh reste, passe décor). Retirés aussi : catégorie « Navette » des contrôles, `NPCWorldEventKind.ShuttleLanding`, `NPCRoutine.shuttleWatchDistance`, `AmbienceProfile.pilotingDuck`, révélation de carte en vol, `CameraShake.GroundImpulsesMuted`, masquage de la torche/HUD en vol. Aucune donnée navette dans les saves (`save_2` chargée sans erreur). Lit et camp de base : voir campement, `SPEC_survie.md` §1.10.
- [ ] **Lieux techno rendus rustiques** : on les renomme et on change leur habillage en low-tech, plutôt que de les supprimer (Laboratoire Principal, Hangar, Local Ingénieur, Security Area…). Les PNJ, les métiers et les quêtes doivent rester cohérents.
  - [x] **Passe 3 décor (2026-12-14, à valider en jeu, scène non sauvée)** : 11 modèles Blender (`ArtSource/Props/Rustic/scripts/rustic_props.py`, réutilise `settler_huts.py`) → `Models/Props/Rustic/` + prefabs `Prefabs/Props/Rustic/` (menu *Prefabs et réexports/Props rustiques - construire les prefabs manquants*, `RusticPropFactory.cs`). Posés : ponton (pont à y 2.5, BoxCollider exact) + tour de guet à la Security Area, puis 3 couloirs + ControlTable_1 + Unit3 supprimés ; grange + charrette + foin + caisses (8 enfants sci-fi du Hangar supprimés, trigger gardé, terrain aplani r 9) ; forge à la zone forge ; herboristerie (3 cubes supprimés) ; coin du guérisseur (lit supprimé, note de lore reposée sur le coffre) ; grenier sur pierres (conteneur supprimé) ; `Materials_Test` supprimé ; cristaux violets de la tour magique désactivés (override). `SettlerShelter_Tin` refait en planches sombres + chaume (mêmes GUID, collision mise à jour). `WorldPopulationSettings` : 10 entrées sci-fi → prefabs rustiques. Captures `Captures/pass3_*.png`.
  - 🟡 Non testé en Play : marche sur le ponton, spawn des PNJ du poste de garde sur le pont, lumières forge / herboristerie de nuit.
  - 🟡 « Borne tech noire et rouge » non trouvée en scène (aucun matériau des packs Sci-Fi / Megapoly actif) : préciser où elle est.
  - 🟢 Restent alien / fantasy près de la tour magique : statue Cthulhu verte, rochers-cristaux bleu pâle. La tour elle-même (runes) est gardée.
  - [x] Correctif (2026-12-14) : ponton refait avec des pilotis de 4,5 m et déplacé sur la rive est du lac, en (267, -0.5, -42). Le bout ouest est sur la rive, avec la rampe. `Zone_Security_01` est déplacée sur le pont (265.5, 2.55, -42) et la tour de guet sur la rive (258, -51). Les « flaques » venaient du plan d'eau global (y 1.5) visible dans les cuvettes du terrain : 58 cellules du terrain remontées à 1.68 (x 230-256, z -52..-26). Testé en Play : le joueur monte sur le pont par la rampe. Captures `pass3_poste_de_garde_lac_jour/nuit.png`.
  - [x] BoxColliders à taille négative (Statue_Cthulhu, 4 croix celtiques, Stone_Obelisk) : tailles mises en valeur absolue (même boîte).
  - 🟢 Détails C04-C08 non faits : corral et petits dinosaures domestiques, roue à aube, palissade, torches du poste.
- [ ] Retirer les modules Sci-Fi, écrans et props futuristes (pack Sci-Fi Modular, Megapoly Vintage Controls…).
- [~] Revoir les prompts IA et le lore : colons low-tech au présent, sans technologie avancée disponible (le vaisseau d'origine et l'épave restent dans le lore). → 16 déc. : « space opera » retiré, ton rustique et règle « suivez-moi » corrigés (menu lancé, 4 assets). Reste : DynamicAssets (gelé).
  Déjà fait (fix3) : les 4 assets `*Prompts.asset` (consignes de rôle et exemples sans sci-fi). Reste,
  dans le code (`AIDialogueManager`) : gameContext « univers de space opera », « jeu d'aventure
  spatiale » (prompts système et analyse), npcPersonality « garde impérial », « découvertes alien »,
  exemples d'analyse `pieces_de_vaisseau` / `cristal_energie` (constante `AnalysisExampleObjects`
  à garder comme garde-fou), lieux « hangar » / « Local Ingénieur ».
  Point au 2026-12-14 (lot desci3) : les prompts d'`AIDialogueManager`, `QuestTokenDetector` et
  `NPCWorkplaces` n'ont plus de vocabulaire sci-fi. Les anciens mots ne restent que comme alias de
  reconnaissance (mots-clés de `ParseZoneType`, métiers hérités, `AnalysisExampleObjects`) ; les
  commentaires et les exemples de test sont passés en rustique. **Prompts de `DynamicAssets`
  (Meshy/CSM) encore sci-fi, mais gelés** : on n'y touche pas tant que le sous-système n'est pas repris.
- [ ] Armes de survie : fusil, couteau, arc et lance, trouvés ou achetés en boutique. Aucune arme à énergie.
- La monnaie reste « crédits » (décision de l'utilisateur, 2026-12-13).
- Décisions de l'utilisateur (2026-12-13) :
  - les identifiants de zones et d'équipement sont renommés, avec une table de correspondance pour les anciennes sauvegardes (Hangar devient grange, Local Ingénieur forge, Sécurity Area poste de garde, Laboratoire herboristerie, Baie Medical maison du guérisseur, Entrepot grenier) ;
  - Sécurity Area devient un ponton en bois avec une tour de guet, à poser AVANT de retirer les couloirs ;
  - les 6 musiques électroniques sont gardées.
- Plan et inventaire : `specs/PLAN_retrait_scifi.md` et `specs/INVENTAIRE_scifi.md`.
- [ ] Pack VFX « Free Quick Effects Vol. 1 » (Asset Store, proposé par l'utilisateur) : l'importer, puis remplacer ou améliorer les effets actuels (feu de camp, torche, cascade, poussière, éclaboussures, impacts de tir, sang de chasse). → décidé le 2026-12-16 : l'utilisateur l'importe ; ensuite un agent remplace/améliore feu, torche…

## Village de nuit et habillage des hameaux (2026-12-13)

Cibles visuelles : `reference/concepts/C01_hameau_jour.png` et C02 (nuit, à déposer par l'utilisateur).
- [~] Trajets du soir trop longs : au test du lot nuit, la plupart des PNJ mettent plus de 4 h de jeu à rentrer (10 encore en route à 0 h 30). Il faut attribuer une maison proche de la zone du PNJ et faire partir les PNJ plus tôt, au crépuscule. → pnj_soir posé (départ selon la distance, au plus tôt 16 h 30), à tester ; échecs de trajet → pilote NavMesh.
- [x] Réveil du matin vérifié (2026-12-14) : feux éteints, PNJ qui ressortent, par la nuit normale et par la touche H.
- [~] 4 hameaux sur 10 pas encore allumés à 0 h 30. → pnj_soir posé (HamletNightLighting allume à 20 h les hameaux habités).
- [~] Une lanterne sur potence à côté de chaque porte (fait 2026-12-14 : 34 lanternes murales, `HamletDressingPlacer`, plafond 35 m) ; reste : lanternes sur la palissade (C02).
- [x] Fenêtres qui brillent d'une lueur chaude la nuit quand la maison est occupée (C02) : `HouseWindowGlow` (2026-12-14). À valider en jeu : ne s'allume que si un habitant est à moins de 10 m de la porte (7 maisons sur 45 à 23 h 40 au test, car les trajets du soir sont longs).
- [~] Veillée (2026-12-14, lot personnages posé, non commité) : `FireSeat` sur les 70 sièges, PNJ assis sur souche ou au sol, tours de parole, coucher à 21 h 30-23 h 15, réveil vérifié (nuit normale et touche H). Restes constatés au test :
  - [~] trajets du soir très lents : à 20 h 30, 21 PNJ sur 30 encore en route, souvent avec 1 à 4 échecs de trajet (même cause que la ligne « trajets du soir trop longs ») ; → en partie (départs plus tôt) ; échecs de trajet → NavMesh.
  - [x] un PNJ (Furkan) est passé sous le terrain pendant son trajet (y = -632), à 1 m du centre du feu. Cause probable : le MeshCollider **non convexe** de `Hamlet_CookTripod` (trépied, marmite et souches d'un seul tenant, généré par `RusticPropFactory`) coince la capsule et la pousse sous le terrain. C'est le même collider qui a fait asseoir un PNJ en l'air dans `vigil_marche_7.png`. Correctif préparé (lot seatfix) : on approche le siège par l'extérieur du cercle, l'assise se cale sur la hauteur du terrain, et un PNJ tombé est replacé. Reste à remplacer ce collider par des primitives (agent forêt) ; → collider déjà remplacé par des primitives (prefab vérifié).
  - [ ] lanterne : balancement plafonné à 26° (52° mesuré avant) ; à revoir à l'œil en jeu ;
  - [ ] accroupi : la tête est relevée (+0,9 / +0,6), mais le buste du clip UAL `Crouch_Fwd` penche beaucoup ; à juger en jeu ;
  - [ ] mort et sommeil avec arme sortie : vérifiés, mais l'arme se range à la mort (WeaponArms à 0), donc la priorité des couches n'est démontrée que pour le sommeil.
- [ ] Ciel et lumière ambiante de nuit un peu plus bleus et lisibles, sans éclaircir le sol (C02 ; l'ambiance B reste la base).
- [~] Lanterne de main des PNJ trop faible (portée 7, intensité 1,6) : la relever en cohérence avec les poteaux. → lot_night_lights posé (portée 10, intensité 3,5), à tester de nuit.
- [x] Habillage C01 (2026-12-14, `HamletDressingPlacer` + `HamletPropSet.asset`) : potagers, séchoirs à peaux, trépieds et souches, palissade partielle (4 hameaux), tonneaux et paniers, bois empilé, 9 cheminées qui fument. Écarts restants avec C01/C02 :
  - [~] toit de la maison sur pilotis : chevrons apparents sur un chaume gris — cause probable : on voyait le dessous du chaume ; réexporté le 2026-12-17 (lot toits_retournes), à revoir en jeu ;
  - [ ] fougères qui recouvrent les cours : retirer la végétation des cours, pas seulement repeindre le sol ;
  - [ ] hameaux trop étalés pour un cadrage C01 et peu de PNJ dans les cours le jour ;
  - [~] halos des lanternes murales petits ; la lueur nocturne dépend du retour des habitants. → lot_night_lights posé (10 m / 4,5).
- [~] Flore alien (2026-12-14) : 8 arbres-champignons géants loin des hameaux et 68 touffes de champignons bleus lumineux près de l'eau. Reste : les champignons disparaissent sous les fougères (dégager autour ou les poser sur la rive nue), et le look des arbres-champignons est à revoir.
- [~] Quêtes OBSERVE : `SpeciesPresence` ne retient qu'une zone par espèce (BUG-20261213-230229). Constat 2026-12-14 : la présence lit déjà tous les territoires (multi-zones), mais son rayon de 150 m ne trouvait aucune zone pour les prédateurs (à 300 m et plus des villages) ni les brachios (à 120 m et plus). Correctif préparé (lot faune stage5, non posé) : rayon d'habitat par espèce (`HabitatRadius`), repris aussi par la validation `ObserveQuestRules.Matches`.
- [~] Aucun brachiosaure vivant dans la scène au test du 2026-12-13. Cause (2026-12-14) : l'espèce n'est pas éteinte (7 dans les saves), mais ses 3 troupeaux sont à plus de 300 m du hub, hors de la bulle d'apparition de 170 m. Correctif préparé (lot faune stage5, non posé, BUG-20261214-141042) : 6 troupeaux dont 3 à 150-250 m d'un hameau, brachio invulnérable (flag de profil, retiré des proies), 30 territoires de lapins près de l'eau et des villages, plafond de 60 animaux affichés, et les territoires manquants sont ajoutés au chargement d'une ancienne save. À profiler après pose.
- [x] **Proposition à l'utilisateur** : un herbivore moyen (petit ornithopode en harde de 5 à 8, proie des raptors) pour peupler clairières et bords de rivière entre le lapin et le brachio. Il faut une nouvelle espèce : modèle riggé, animations (repos, marche, course, manger, boire, mort), prefab, profil d'écosystème et noms français. Pas maintenant (décision du 2026-12-14). → rempli par le protocératops sauvage (harde 4-8, proie des raptors).
- [ ] Passe 2 du retrait du sci-fi, constats au test (2026-12-14) :
  - [x] quête « Hangar » d'une ancienne sauvegarde : **pas un bug**. Le log montre « Quest recreated with progress: 0/1 » ; le test lisait le journal juste après `ApplySaveData`, avant la coroutine `RecreateQuestObjectsAfterLoad`, et la quête de test venait d'une quête terminée (sauvée sans `objectName`) ;
  - [x] prénoms répétitifs (Nadia ×5) : garde-fou de prénoms posé et testé (lot desci3, 2026-12-14 : 7 prénoms remplacés, aucun prénom en double sur 29 PNJ). Un prénom déjà porté est remplacé, le nom de famille est gardé, et le genre est deviné d'après le rôle et la description ;
  - [x] PLANET non émis : filet `PlanetNameHeuristic` posé (lot desci3, 2026-12-14). Au test, le token a été émis (« Terre des Merveilles »), le filet n'a donc pas servi ; le 2e PNJ hésite entre plusieurs surnoms et garde le nom. Il repère un nom après « planète / monde » suivi d'un verbe de nomination et le verrouille, seulement tant qu'aucun nom n'est fixé. Il refuse les mois (y compris républicains, comme « Brumaire »), les jours, les saisons, les noms communs isolés. Il accepte les composés à trait d'union dont chaque partie a une majuscule (« Terre-Nouvelle », « Nouvelle-Aube »).
- [x] Catalogues de boutique IA tous vides au test des icônes (2026-12-14) : **cause trouvée, ce n'est pas un bug de données**. Ni la migration des ids, ni `notSold`, ni `ShopCatalogGenerator` ne vident un catalogue. Après la passe 2, aucun cache de dev n'existait, donc chaque Play régénérait tout : ~20 s de population, puis ~1 min de catalogues, PNJ par PNJ. Le test a lu les boutiques pendant ce temps, et le Play a été arrêté avant la fin de la passe (le cache n'est écrit qu'à la fin, donc rien n'était gardé). Les réponses « 0 item » en 0,1 s sont des VIDE voulus (garde, cultivateur…). Le cache actuel (08:09) contient 24 catalogues remplis sur 32. Correctif posé et testé (lot desci3, 2026-12-14 : Play arrêté après 7 catalogues, le Play suivant n'en a demandé que 22, le 3e aucun) : le cache est écrit dès la population puis après chaque catalogue, et un Play suivant ne génère que les catalogues manquants.
- [~] Noms des PNJ trop uniformes (Dubois ×4, Tremblay ×3, Gaston ×3, très franco-québécois) : élargir le prompt vers des origines variées. → pnj_noms posé (72 noms, max 2 porteurs) ; ne vaut que pour une population régénérée.

## PNJ systémiques — réserves, besoins, vécu (décidé 2026-12-14)

- [~] Lot 1 : réserves de hameau (nourriture, bois, peaux, herbes) alimentées par les corvées ; feu éteint sans bois ; tas visibles. **Posé le 14 déc., à tester par l'utilisateur.**
  - Tas de bois « vide » = plus rien de visible (le prop est un seul mesh). Mieux : garder un râtelier vide ou quelques bûches. À revoir pendant l'habillage des hameaux.
  - Capture du feu éteint (Le Perche) : les pierres du cercle du feu ressortent vert clair et brillantes. Vérifier leur matériau (peut-être la conversion URP du 14 déc.).
- [~] Lot 2 : besoins des PNJ (faim, soif, fatigue), repas au feu, points d'eau, maisons attribuées et sauvegardées. **Posé le 14 déc., à tester par l'utilisateur.**
  - Équilibre (réglages dans `HamletTrade`) : une portion de la réserve fait 2,5 repas, le déjeuner n'est pris qu'en cas de faim, et un hameau sous 30 % de vivres envoie ses villageois sans métier à la cueillette. Sur 72 h, tous les hameaux restent au-dessus de 0. À revoir quand la production du lot 1 changera.
  - Pas d'animation pour boire : le PNJ reste debout au bord de l'eau. Ajouter un clip UAL (s'accroupir, boire).
  - Beaucoup de trajets vers la rive échouent (route bloquée). Le PNJ boit alors « à sa cruche ». À revoir avec le NavMesh.
  - Le placeur d'eau (`Tools/Claudius/World/Hamlet water`) a trouvé une rive pour les 10 hameaux : aucun tonneau n'est posé. La rive est à 44-45 m pour Labyrinthe, Grange et Oratoire. Un tonneau près du feu serait plus crédible ; voir pendant l'habillage des hameaux.
  - Le soir, les colons sont proches du seuil « fatigué » (profil : 18 h d'éveil). Une sieste se déclenche si la fatigue devient critique. À surveiller en jeu.
  - Lancer un trajet vers l'eau coûte environ 0,7 ms (calcul de route). C'est un pic ponctuel, environ une fois par PNJ toutes les 12 h.
  - Marchands ambulants : la nuit (22 h à 6 h), leur sommeil et leur soif sont gérés de façon abstraite. Ils n'ont ni maison ni repas tirés d'une réserve.
  - Équilibre vivres mesuré au lot 1 (29 PNJ, 1 à 6 par hameau, médiane 2) : seuls 8 PNJ font des corvées. Sur une journée, 5 hameaux sur 10 ne produisent **aucun** vivre : la grange (6 habitants), Le Perche, le poste de garde, l'herboristerie et la Maison du charpentier. Avec 3 repas par jour, il faudra des échanges entre hameaux, des corvées pour les PNJ qui ont un lieu de travail, ou des rations achetées au marché.
  - Bois : les petits hameaux sans corvée de bois perdent environ 1 bûche par jour et se vident en une quinzaine de jours. C'est voulu, à revoir si le joueur trouve trop de feux éteints.
  - Affichage des réserves incomplet : le Temple n'a ni tas de bois ni coin à paniers. L'Ancien Obélisque et Le Perche n'ont pas de tas de bois. Les hameaux Ancien labyrinthe, L'Oratoire et Maison du charpentier n'ont pas de coin à paniers. Il faudra en poser lors de l'habillage des hameaux.
  - Revue des captures du lot 2 (14 déc.) : au souper, les trois PNJ sont assis collés du même côté du feu, alors que des souches restent libres. Mieux répartir les places de veillée.
  - Capture « PNJ qui boit » : une plaque gris clair à bords nets au bord de l'eau, à vérifier (artefact du shader d'eau ou décalque de rive ?).
- [~] Lot 3 : journal du jour par PNJ, contexte de dialogue (sa journée, manques du hameau, état visible du joueur), quêtes issues des vrais manques, [GIVE], rendu de quête qui remplit la réserve. **Posé le 14 déc., à tester par l'utilisateur.**
  - [GIVE] désactivé pendant une quête active : l'analyse s'arrête plus tôt quand le PNJ a déjà une quête en cours avec le joueur.
  - Le « déjà donné aujourd'hui » de [GIVE] n'est pas sauvegardé : il est remis à zéro au rechargement.
  - Les faits ne circulent qu'au début d'un bavardage entre PNJ, pas pendant « passer le temps ».
  - Viande de chasse : le rendu FETCH exige l'objet exact de la quête (`viande_de_gibier`, même questId). La viande chassée (`viande_crue_<espèce>`) n'est pas acceptée. Idée : accepter une viande crue de l'inventaire pour une quête de viande.
  - Icônes manquantes pour les objets de quête des manques : `fagots_de_bois`, `sac_de_vivres` et `herbes_medicinales` n'ont pas d'icône, et `peaux_de_bete` non plus, car la règle `peau` de `UIIcons` ne reconnaît pas le pluriel en « x ». Correctif minimal : ajouter une règle « peaux », plus des icônes pour le bois, le sac et les herbes.
  - Les objets FETCH apparaissent sous forme d'objet générique (`DefaultItemPrefab`), pas de fagot ni de quartier de viande visible.
  - Avec qwen2.5:7b, le PNJ ne parle du manque de son hameau que si la ligne « SOUCI DU MOMENT » est très directive. L'exemple du prompt par défaut (la boussole perdue) était recopié mot pour mot : il a été remplacé le 14 déc. À surveiller.
  - Le journal du jour accorde au masculin (« êtes rentré », « épuisé ») pour toutes les PNJ.
  - Revue du lot 3 (14 déc.) : Zara a dit « des vélociraptors aperçus dans le secteur « Maison » ». Un nom de zone générique ou interne fuit dans le dialogue. Il faut faire nommer les lieux par leur nom affiché (hameau le plus proche, repère).
  - Avec qwen 7B, le PNJ n'utilise pas toujours son journal (tannage) ni la nouvelle qu'il connaît. À réévaluer avec gpt-4o-mini.
  - Icônes manquantes : fagots, sac de vivres, herbes (I30 à I32 dans IMAGE_REQUESTS) ; la règle « peau » de UIIcons ne reconnaît pas « peaux ».
- [~] Overlay debug PNJ (Tab, posé le 14 déc.) : quand il est ouvert, masquer les noms flottants de `NPCNameDisplay`, qui se superposent au milieu de l'écran (capture de la veillée). → lot npc_labels posé 2026-12-15 (noms masqués pendant Tab), à tester.
- [~] La Forge (capture du 14 déc.) : les braises du foyer sont des taches blanches saturées, sans dégradé orange. Revoir l'émissif. → lot_night_lights posé (braises bruitées rouge→jaune), à tester.
- [~] Lot 3b : bulles de bavardage entre PNJ près du joueur (phrases simples, et IA si le réglage « Bavardages des PNJ » le permet), et nom des PNJ assis à la bonne hauteur. **Posé le 14 déc., à tester par l'utilisateur.** Captures dans `Captures/Chatter/`.
  - Appel IA seulement quand une vraie nouvelle change de mains : sans nouvelle, le 7B invente des rumeurs (« des étrangers viennent »). Le simple bavardage reste donc sur les phrases simples.
  - Même avec une vraie nouvelle, le 7B invente parfois un détail (« chercher du maïs à la ferme abandonnée », « chez les Miller »). À comparer avec gpt-4o-mini.
  - Le nom et la bulle suivent la tête seulement sur les modèles humanoïdes. Les autres gardent la hauteur debout.
  - Bulles dessinées par-dessus le décor et les noms. Dans une veillée serrée, une bulle masque le nom d'un voisin pendant 4 à 6 s. Les noms entre eux se chevauchent déjà autour du feu (empilement existant).
  - Le repli sur délai d'attente ou erreur de l'IA n'a pas été provoqué en jeu ; seuls le parseur (texte invalide, mot hors univers) et le repli pendant l'attente de 45 s entre deux appels ont été vérifiés.
  - Idée, non construite : une nouvelle entendue près du joueur entre dans son journal (rubrique « Entendu au hameau »), comme une piste.
- [~] Bavardages PNJ-PNJ **plus fréquents** (décidé par l'utilisateur le 2026-12-15 : « ils devraient le faire davantage ») : aussi le jour, 3 ou 4 répliques, sujets tirés du vécu. Confié à l'agent PNJ. → posé 2026-12-16 (pnj_chatter) : 3-4 répliques, jour + veillée, sujets vrais ; ≤ 80 appels IA/h (Ollama seulement). À tester.
- [~] Lot 3c : monde ancré dans les prompts IA (`WorldGrounding` : faune, vivres, hameaux, bêtes de somme = petits dinosaures herbivores domestiqués, filtre des bêtes et cultures terriennes) et noms des PNJ désencombrés (6 m, 4 noms au plus). Posé le 15 déc., à tester par l'utilisateur. Captures `Captures/Chatter/g*.png`.
  - Remplacer « petits dinosaures herbivores domestiqués » par le nom de l'espèce dès qu'elle est choisie (`WorldGrounding.PackAnimals`).
  - Le 7B invente encore des détails (« jardins lumineux », « Raphaël », des raptors près du Labyrinthe sans fait). Pas d'animal terrien vu en 12 bavardages ni 2 dialogues.
  - `HamletStores.DisplayName` vaut le nom de l'objet (« Hamlet_Grange ») : il est affiché au joueur dans la notification « Réserves de « … » » (`QuestStoreCredit`) et dans les logs. Passer par `HamletLabel.Of(ZoneId)`.
  - Panneaux de l'overlay Tab placés à la hauteur debout (`nameOffset`) : ils flottent haut au-dessus des PNJ assis.
- [ ] Lot 4 : stock des boutiques nourri par la production, onglet Vendre.
  - Catalogues IA en franglais : `herbe_de_moonflower`, `baume_de_healing`… Le prompt de catalogue (`ShopCatalogGenerator`) doit imposer des noms 100 % français.
  - Plantes alien du catalogue non reconnues comme herbes (`feuilles_de_viniper` 50 cr, `tige_de_malvus` 70 cr) : elles restent au prix catalogue, sans plafond ni réserve. Ajouter les mots « feuille », « tige », « fleur » aux règles de `ShopGoods` (et de `QuestStoreYield`, via `ItemWords`).
  - Le guérisseur soigne le joueur blessé contre des herbes de son hameau (et un paiement). Point d'accroche prêt : `HealerRemedies.TryTakeHerbsForCare`.
  - Marché : 3 guérisseurs et 7 articles d'herbes dans ses boutiques. Ses herbes restent au plancher (3) de J0 à J+3, le temps que les rayons se remplissent, puis remontent d'environ 1 par jour. Si c'est gênant : limiter les remèdes par hameau, ou 1 article d'herbes par boutique quand plusieurs guérisseurs y vivent.
  - Journal du jour après « passer le temps » : la ligne « a préparé des remèdes » cumule les après-midi de tout le saut, au lieu de compter par jour.
- [~] Lot 5 : chasseurs (chasse simulée). **Posé le 14 déc., à tester par l'utilisateur.** Commande console `chasse` / `chasse <hameau>`. Lance en primitives dans la main droite (pas de modèle d'arme dans le projet ; à remplacer par un vrai modèle si l'on en importe un).
  - Reporté : chasse vivante devant le joueur (spec §1.6). Si la proie est un animal vivant, les chasseurs approchent, tirent à 25-35 m, la proie fuit, et les raptors ou l'ours contre-attaquent. Le joueur peut se joindre au groupe (part de viande). Pour l'instant, seuls les animaux abstraits sont chassés.
  - Reporté : chasseur blessé (`NPCNeeds.IsWounded`, 10 % de risque contre un raptor, 15 % contre un ours) et repli du groupe. Trophées vendus au marché.
  - Ours jamais chassés en pratique : une tanière compte au plus 3 ours, et la règle « jamais moins de `preyRefugePerTerritory + 1` (3) » ne laisse rien à prendre. Les raptors exigent 3 chasseurs. À revoir si l'on veut voir des ours abattus.
- [ ] Bugs F7 du 14 déc. au soir (lot f7e, préparé hors Unity, en attente du GO). Points reportés :
  - Arc et fusil : aucun objet visible en main. Le couteau utilise le modèle Gardening `Knife_001` (via `Resources/Player/HeldWeaponProps`) ; la lance reste en primitives. Aucun modèle de lance, d'arc ou de flèche dans le projet (inventaire vérifié) : à importer ou à générer. Le fusil cartoon d'ithappy est hors ton.
  - Creux de la Cascade des rapides (-478, -224), mesuré au GO : fond à 42,3 m, bords à 47-51 m dans un rayon de 4 m, pentes de 50 à 65°. Il fait partie d'une bande d'escarpement continue sur au moins 20 m vers l'est : terrain non modifié, « Se débloquer » suffit. À reprendre lors d'une passe sur le relief (chercher d'autres creux du même genre, pente > 45° de tous côtés).
  - PNJ bloqués la nuit : le nouveau compteur (console `bloques`) donne les lieux des retours ratés. Matière première pour le chantier NavMesh. Les trois PNJ de la capture étaient au bord de l'Étang aux roseaux, sans doute venus y boire (lot 2).
  - Assis au feu, avec un PNJ en face, la touche E sert à parler : il faut une touche de déplacement ou Espace pour se lever. À signaler dans l'aide si cela gêne.
- [x] Kingdoms analysé (14 déc.) : prototype, peu de choses abouties. Repris dans le lot 1 : temps de jeu monotone (pas de bug à minuit), rendement fractionnaire, réserve unique par hameau, consommation câblée dès le départ.
- [x] ~~Idée tirée de Kingdoms~~ **abandonnée par l'utilisateur (2026-12-15)** : capacité d'un hameau calculée depuis son environnement (gibier, forêt) ; arrivée de nouveaux colons quand un hameau prospère, départ quand il décline.
- [ ] Idée tirée de Kingdoms : niveaux de simulation selon la distance (complet / ralenti / abstrait) quand le nombre de PNJ augmentera.
- [x] **Pilote NavMesh sur un hameau** — remplacé le 2026-12-18 par le NavMesh du monde par blocs (lot navmesh_monde, ADR 0006) : 22 blocs de hameaux cuits ; sentiers/lisières et monde entier par les menus Tools/Claudius/World/Monde.

## Craft — ramassage et fabrication (plan approuvé 2026-12-14, lots C1 à C4)

- [~] Apprendre les recettes auprès des PNJ (aujourd'hui toutes connues d'office). → décidé : option (b) ; lot recettes préparé, à poser.
- [x] `RestSpot.NearFire` compte aussi un feu éteint (antérieur au craft). → lot survie_fix posé (feux éteints ignorés).
- [x] Risque d'achat-revente du fagot (5 cr) si une boutique IA en met en rayon. → lot eco_fix (rachat sous le plus bas prix du hameau ; bois 3 cr/u).
- [ ] Surveiller la règle « nourriture devinée » (`ConsumableCatalog.Resolve`) : un objet IA classé mangeable à tort.
- [x] Visuels des points de collecte : posés le 14 déc. (`Assets/Prefabs/Props/Gather/Gather_{Branch,Fibre,Flint,Herbs}`, pas de visuel pour la résine, sur le tronc).
- [x] Objet « OM ×2 » sans icône : c'est la note de lore « Ordre de mission » (×2). Les sauvegardes d'avant lot_c12 n'enregistraient pas `readableContent` : la note y a perdu son texte, donc son statut « lisible ». Réglé le 14 déc. : lot_c12 enregistre le texte, et lot20 donne l'icône Document aux titres de lore (ordre, page, reçu, liste…). Les vieilles sauvegardes gardent la note sans texte.
- [~] Rendu 3D des icônes de secours (`Tools/Claudius/Docs/Icônes de secours (rendu 3D)`) **désactivé en dur** (`AutoBakeEnabled = false`) : le 14 déc., lancé par MCP, il a planté l'éditeur (FATAL « GetManagerFromContext: RenderSettings is NULL » dans `new PreviewRenderUtility()`, au 2e modèle, juste après l'import du 1er PNG et le `Cleanup` de la première scène d'aperçu). Une seule image a été produite, valide (`Icon_Firewood_auto.png`). À réécrire sans `PreviewRenderUtility` ni `SubmitRenderRequest` : scène additive temporaire, caméra propre, `Camera.Render` vers une RenderTexture puis `ReadPixels`, imports seulement à la fin. Facultatif. → lot icons_bake posé : outil réécrit sans PreviewRenderUtility ; menu à lancer À LA MAIN par l'utilisateur, scène sauvegardée.
- [ ] Arc et fusil : rien en main (seuls couteau et lance ont un objet tenu). Piste : `ithappy/Weapons_FREE` (style cartoon, à juger).
- [~] Couteau tenu (f7e) : peu lisible en 3e personne, sombre et collé à la jambe. Revoir l'angle (lame vers l'avant) ou un éclairage du métal. → lot armes_main posé (lame vers l'avant), à tester.
- [~] Noms des PNJ (`NPCNameDisplay`) trop hauts quand ils sont assis à la veillée (capture `Captures/vigil/f7e_talk_both_seated.png`). → déjà dans aa9758c, à vérifier en jeu.
- [~] Feu de camp : les bûches (RealStick) font des brindilles croisées. Essayer des bûches plus épaisses (RainFall `Log`, gitignoré : garder un repli). Les pierres sont bonnes. → lot_campfire_logs posé + menu (vraies bûches en tipi), à tester.
- [ ] **Rectangle cyan uni** derrière la palissade, vu sur deux captures (`Captures/c4c_npc_panier.png`, nuit des herbes). Probablement un plan d'eau, ou un mesh avec un matériau manquant ou le skybox. À identifier.
- [x] Un chasseur qui fait une corvée des champs garde sa lance dans la même main que la faucille. Masquer `HuntTool_Spear` pendant les corvées. → réglé : la lance du chasseur est dans le dos (NPCBackGear).
- [~] Bulles IA : le 7B invente des animaux absents du monde (« chevaux », « mon chien », « maïs »). Donner au prompt la faune et les cultures réelles (FaunaKnowledge), et ajouter ces mots au filtre hors-monde. → pnj_dialogue posé (poissons réels, filtre élargi), à tester.
- [~] Veillée : soupe de noms. Huit étiquettes se chevauchent au-dessus du feu. N'afficher le nom que du PNJ visé ou proche (< 6 m), ou atténuer les autres. → déjà dans aa9758c (4 noms max, 6 m), à vérifier en jeu.
- [ ] À confirmer par l'utilisateur : l'établi coûte des frais (crédits + bois de la réserve) au lieu de faire passer l'objet par la réserve ; l'infusion consomme une charge de gourde.
- [x] Points de collecte : l'essai à blanc avec les règles par défaut atteint le plafond de 2500 et donne Résine 0, Herbes 109. 415 000 candidats, la plupart des arbres du terrain (JungleBush, JungleTreeFern). Avant Place : baisser `terrainTreeFactor`, renforcer les herbes (alien_plant, GlowMushrooms), donner des mots à la résine (JungleGiant, RealTree). ✅ Réglé le 14 déc. : 2362 points (Branch 874, Fibre 567, Flint 347, Herbs 355, Resin 219), arbres du terrain seulement à moins de 25 m (cellules) d'un sentier ou d'un hameau, chance propre par règle (`terrainChance`).
- [~] Points de collecte : certains tombent dans les contreforts d'un arbre géant (collider proxy près du joueur) ou sous un buisson : le visuel est caché. Le placeur ne vérifie que le sol et l'eau ; écarter l'empreinte des arbres du terrain et des props solides. → lot_gather posé + menu (2070 points, 2289 essais écartés), à tester.
- [ ] Points de collecte : la fibre (fougère `JungleFiddlehead`) et le silex (petites `RealStone`) ressemblent à l'habillage voisin ; les branches basses se perdent dans les hautes herbes. Envisager un détail distinctif (botte liée, éclat taillé) ou un léger contour à portée.
- [~] Points de collecte : la résine est surtout hors sentier (15 sur 219 à moins de 5 m d'un sentier), sans visuel : à signaler (coulure sur le tronc ?) ou à rapprocher des sentiers. → lot_gather posé (résine près des sentiers, visuel bâton + gouttes), à tester.
- [ ] Rendu de nuit : vu le 14 déc. à 22 h 30 près de (71, 8, -66), une grande zone cyan uni derrière la végétation basse (caméra à 0,6 m du sol). À reproduire et à identifier (eau ? ciel ?).
- [x] Le rétameur (Carlos Lopes) compte comme artisan de la forge (mot `retameu`) : à confirmer, sinon le retirer de `CraftStations.SmithWords`. → confirmé (rétameur = forgeron).
- [~] Conflit E siège / cuisson (BUG-195259) non vu en Play : aucun `FireSeat` dans la scène au moment du test. → réglé par f7_lot4 + seat_stump, à vérifier en jeu.

## Suite décidée le 2026-12-14 (soir)

Choix de l'utilisateur dans la liste « ce qui manque ». Spécifier chaque point avant de le coder.

- [ ] **Réputation auprès des hameaux.** Les PNJ se souviennent de l'aide du joueur. Elle agit sur les prix, les cadeaux, l'accès aux ateliers et ce qu'on dit de lui. Prolonge l'ADR 0002.
- [ ] **Menace sur les hameaux.** Des prédateurs rôdent la nuit autour des réserves. Ça donne un enjeu à la veillée, aux chasseurs et à l'aide du joueur. S'appuie sur l'écosystème existant.
  - Lots M1 (raids simulés) et M2 (PNJ blessés, soin au bandage) posés le 2026-12-15, testés par l'agent, à tester par l'utilisateur, non commités (`SPEC_menace_hameaux.md`, console `menace`). Palissades placées sur L'Oratoire, le poste de garde et l'Ancien labyrinthe : scène Game non sauvée, en attente de l'accord de l'utilisateur.
  - [ ] **M3 raid vivant** et **M4 riposte** : posés le 2026-12-15 (`CreatureBrain.Raid.cs`, `HamletThreats.Live.cs`, console `menace raid <hameau> [ours] [pille]`, événements `RaidEvents.RaidStarted` / `RaidEnded` / `RiposteDone`). Testés par l'agent, à tester par l'utilisateur, non commités. Reste : les quêtes nées d'un raid (vrais manques, ADR 0002).
  - [ ] Réglages tranchés par l'utilisateur, posés le 2026-12-15 (lot menace 5), testés par l'agent, à tester par l'utilisateur : la riposte part toujours et tue au plus 1 bête de la meute, même sous le refuge (jamais la dernière) ; contre l'ours, pas de mise à mort, la tanière est repoussée d'environ 250 m et le répit est de 4 nuits ; rôde de 20 à 40 s.
  - [~] Saut de temps : un PNJ blessé produit encore sa corvée dans `HamletStoresKeeper.ProduceDuring` (à retirer pendant la blessure). → lot survie_fix posé, à tester.
  - [ ] Guérisseur du hameau qui soigne les blessés (spec §3.3), écarté pour l'instant pour laisser le rôle au joueur.
- [ ] **Pêche.** Nouvelle source de nourriture pour le joueur, et métier de pêcheur pour les PNJ.
  Posée le 2026-12-15 (non commitée, à tester par l'utilisateur). Restes vus en test :
  - [~] Foëne : la pose à genoux (`Fixing_Kneeling`) noie le joueur dans 0,8 à 1,2 m d'eau. Il faut une pose debout, ou une profondeur max plus faible. → lot survie_fix : debout + estoc au-delà de 0,45 m d'eau, à tester.
  - [ ] PNJ pêcheur : la canne est bien tenue pendant la séance, mais pas encore vue de près en capture. Les séances sont courtes, car le PNJ part boire. Le voile du ponton gêne la caméra.
  - [x] Pêcheur de métier au hameau du ponton (2026-12-15, `HamletFishers`) : passage au chargement et après la génération ; un habitant sans métier ou au métier partagé devient « Pêcheur / Pêcheuse », sinon un nouveau venu s'installe (sur save_2 : un nouveau venu, Rei Kim et Ariel Sari gardés). Console `peche pecheurs [applique]`. Capture `Captures/Fishing/pecheur_ponton_canne.png`.
  - [ ] **Rampe du ponton infranchissable pour les PNJ** (vu le 2026-12-15) : le pêcheur du ponton et Rei Kim (en route vers la Maison du charpentier) restent bloqués au pied de `RampCollider` (-71, 1.5, -43), y sous le niveau de l'eau, et répètent leurs essais (`travelFailures` jusqu'à l'abandon). La route passe par des points du terrain sous le pont (y 1.28 à (-60.7, -39.6), mouillé). Pour la capture, le pêcheur a été posé sur le pont à la main ; il a ensuite pêché normalement au poste. À régler avec le NavMesh du hameau, ou des points de route sur la rampe et le pont.
  - [ ] Eau du monde profonde d'au plus 1,5 m (fond du terrain). Le grand dos-vert vit donc dès 1,4 m et 10 000 m², au lieu des « plus de 2 m » de la spec.
  - [ ] Sons S24 à S30 provisoires (`FishingAssets`, sons d'eau existants).
- [ ] **Hotte d'osier (`hotte`, préparée le 2026-12-15, lot « dos ») : purement esthétique.** Le joueur n'a pas encore de limite de portage (l'inventaire n'a ni poids ni nombre de places). La hotte devait augmenter la capacité. Il faut d'abord créer une limite de portage, ou lui trouver un autre effet (cueillette plus abondante ?).
- [~] **Dos : la lance et la canne traversent la hotte** (posé le 2026-12-15). Quand la hotte est portée, les objets longs passent au travers. Il faudrait les décaler derrière elle, en ajoutant sa profondeur à leur `offset.z` dans `BackGear.Show`. → réglé par dos2 (posé), à valider en jeu.
- [~] **Dos : la lance pend bas** : le talon descend au genou. On peut monter `Spear` et `FishSpear` d'environ 0,1 à 0,15 m dans `BackGearProps`. → réglé par dos2 (talon à la hanche), à valider en jeu.
- [~] **Arc : tenu à l'horizontale hors visée** : l'arc équipé au repos est à l'horizontale au niveau de la hanche, car le poing est vertical. En visée (Bow_Aim), il est bien droit. On pourrait mettre une seconde orientation pour le repos. → lot armes_main posé (arc debout le long de la jambe), à tester.
- [ ] **Flèche : un seul modèle** (pointe d'acier) pour `fleche` et `fleche_ferree` ; il n'y a pas de carquois. La hotte reste de la photogrammétrie, avec quelques trous sur la paroi intérieure.
- [ ] **Début de partie guidé.** La première heure doit faire découvrir chasse, craft, feu, Tab et dialogue.
  - Posé le 2026-12-15 (lot « debut », non commité), testé par l'agent en Play. Restes :
  - [~] À la remise [F], la phrase de fin de mission est vite remplacée par l'accueil IA du dialogue que la remise ouvre (cas général de `NPCQuestTurnIn`, pas propre au début guidé). → lot turnin_line posé (mission, FETCH, DELIVERY), à tester.
  - [ ] La mentore reçoit une boutique (bouton « Boutique ») comme tout PNJ « Chasseuse ». La garder ou non ?
  - [x] Cache de population de dev (`DevPopulationCache.Write`) : il enregistre la mentore. Un Play direct suivant la fait revenir comme PNJ ordinaire. Proposition : exclure `GuidedStartSteps.MentorName` du cache (une ligne). Le lot gère déjà une mentore périmée trouvée loin du hameau. → déjà fait (DevPopulationCache.Write exclut la mentore).
  - [~] Le point d'arrivée (35 m du feu) peut tomber dans la végétation dense et sombre. Choisir un point dégagé ? → lot guided_arrival posé (point dégagé, vue vers le feu), à tester.
  - [ ] Le hameau d'arrivée varie d'une partie à l'autre (score lapins selon l'écosystème au moment du choix). À voir si un hameau fixe est préférable.
- [ ] **Plus tard, ne pas faire maintenant :** un but à long terme, c'est-à-dire un fil conducteur. Pistes : se faire une place dans une communauté, retrouver quelqu'un, comprendre ce qui est arrivé aux colons.
- [ ] **Proposés, non tranchés :** météo et saisons (pluie qui éteint les feux, pack RainFall) ; camp personnel ; sons de vie au village.

## Réputation auprès des hameaux (lots R1-R5 posés le 2026-12-15, non commités)

Voir `SPEC_reputation.md`. Posé et testé par l'agent (console, prix, dons, ragots, déclin, sauvegarde,
carte M, overlay Tab, boutique). À tester par l'utilisateur ; tests listés dans le POSE.txt de l'agent.
- 🟡 *(2026-12-15)* **Pont raids** posé le 2026-12-15 (blessé pansé +4 / biais +8 testé ; prédateur +3
  testé en levant l'événement, pas par un vrai raptor tué : aucun raptor chargé près des hameaux ;
  raid repoussé +6 non testable avant M3).
- 🟢 *(2026-12-15)* L'appel d'analyse ne lit pas le palier (spec §4.5 : « Des nôtres » débloquerait
  les DELIVERY entre hameaux).
- 🟢 *(2026-12-15)* Le marchand colporte les actes (TellResidents) mais ne les cite pas dans son chat
  (`MerchantTrade.RoadNewsLines` : manques et surplus seulement).
- 🟢 *(2026-12-15)* Veillée / combat aux côtés des PNJ : `ReputationReason.Vigil` prévu, aucune source.
  Vol : `Theft` gardé dans l'enum (décision 5), aucune source.
- 🟢 *(2026-12-15)* Jauge seulement sur la carte (M) et la ligne « Réputation ici » de la boutique ;
  pas dans le journal. Deux hameaux voisins (La Grange, Le Perche) se chevauchent au zoom d'ouverture.
- 🟢 *(2026-12-15)* La ligne « Rép. » de l'overlay Tab sort parfois par le haut de l'écran (placement
  des panneaux de hameau, antérieur).

## Actions de dialogue des PNJ — limites (lot posé le 2026-12-15)

- [ ] Le joueur ne s'assoit pas tout seul quand le PNJ l'invite : il doit prendre le siège voisin lui-même (« [E] S'asseoir »). Envisager une assise automatique sur le siège libre voisin.
- [~] Un lieu inventé par le PNJ (« allons à la taverne ») mène au siège ou au feu réel le plus proche, sans le dire au joueur. → pnj_dialogue posé (lieu réel nommé dans le toast).
- [~] La liste des cadeaux du prompt est figée pour la conversation : après un cadeau, le PNJ peut encore en proposer un autre (refusé par le jeu) jusqu'à la prochaine ouverture du dialogue. → pnj_dialogue posé.
- [~] Le prompt propose encore « vous asseoir / suivre jusqu'au feu » à un PNJ déjà assis avec le joueur. → pnj_dialogue posé.
- [~] La salutation d'accueil peut déclencher une action (« asseyez-vous ») sans demande du joueur. → pnj_dialogue posé (plus d'action à l'accueil).
- [~] Le modèle local (7B) promet parfois des soins ou un sac de provisions malgré l'interdiction du prompt (vu avec Nina Volkov) ; rien ne se passe en jeu, mais la parole ment. Renforcer le prompt ou refuser après coup. → pnj_dialogue posé (interdit + auto-correction), à tester.
- [~] Un PNJ méfiant peut encore inviter à s'asseoir (seuls les cadeaux sont coupés). À trancher. → défaut appliqué : un PNJ méfiant n'invite plus (voir QUESTIONS).
- [~] Faux positif possible : « Voici l'herbe de lune, 50 crédits » contient un mot de don et le nom d'un objet ; seul le « DONNER: non » du modèle d'analyse protège. À tester sur plus de marchands. → pnj_dialogue posé (prix/vente ≠ don).
- [~] Prix inventés par le PNJ dans la boutique (« cinq cents crédits » pour l'herbe de lune à 50) : prompt boutique, hors de ce lot. → pnj_dialogue posé (prix du jour et ruptures dans le catalogue injecté).
- [~] Objet de boutique `baume_de_healing` : identifiant mi-anglais, à renommer (`baume_de_soin`) avec migration des sauvegardes. → lot eco_fix posé (migration des sauvegardes), à tester sur une copie de save_3.
- [~] Les étiquettes de nom écartées (lot 3c) peuvent s'éloigner d'un PNJ assis par terre au milieu d'un groupe (Nina au Marché). → lot npc_labels posé (décalage plafonné, effacement au-delà), à tester.

## Polish / assets

- 🟢 *(2026-12-15)* **`Assets/_TerrainAutoUpgrade` gardé** : ses 3 `.terrainlayer` sont les couches de
  `Assets/RockFREE/New Terrain.asset`, utilisé par la scène de démo `RockFREE/rockFree.unity` (aucune
  dépendance de Game.unity). Supprimer les trois ensemble si l'on retire la démo RockFREE.
  `Assets/Scenes/Overview.unity` (démo ithappy) supprimée, copie dans `Library/ClaudiusDev/DeletedAssets_2026-12-15/`.
- 🟢 *(2026-12-15)* **Forgeron Lucas Ferreira** : le rétameur fait office de forgeron (décision 2026-12-15),
  les forgerons des populations existantes comptent encore à la forge (choix de l'utilisateur).

- 🟢 PNJ mobiles (`NPCRoutine`) : rôles IA non reconnus par `NPCWorkplaces` = travail dans sa propre zone
  (enrichir la table de mots-clés au besoin).
- 🟡 PNJ mobiles : ~1/3 des courses longues abandonnées (mesure 2026-12-13, 8 min, 31 PNJ : 120 départs,
  63 arrivées, 36 abandons dont 14 retours maison) — sans NavMesh, les capteurs se bloquent à la sortie des
  bâtiments et dans le labyrinthe. Pistes : points de sortie par zone, ou NavMesh restreint aux villages.
  Un PNJ peut tomber d'une plateforme au-dessus de l'eau (Sécurity Area) : le garde-eau ne regarde pas les bords.
- ✅ *(2026-12-13)* Marche accroupie : placeholders remplacés par les clips Quaternius UAL (CC0,
  `Assets/Animations/UAL/`, importeur `UALClipImporter`) ; nage branchée sur `Swim_Fwd_Loop` / `Swim_Tread_Loop`.
  - 🟡 **Réglage furtif à valider en jeu** (préparé, posé avec le lot nuit) : `StealthMode.speedMultiplier`
    0,55 → 0,3 (≈ 2,1 m/s accroupi au lieu de 3,85) et plafond de cadence `PlayerCrouch.crouchWalkAnimSpeedRange`
    1,8 → 3,2 (référence 0,7 m/s) pour que les pieds ne glissent plus. Vérifier l'allure et la cadence au clavier ;
    suppression des anciens `Animations/Characters/Crouch_Idle|Crouch_Walk.anim` dans le même lot.
- 🟢 Matériaux : wood FX + material ; shader pour l'eau.
- 🟢 Assigner les sons au compagnon Poule.
- 🟢 Shuttle ARES (`Assets/Models/Vehicles/Shuttle/`) : les 3 textures diamond plate
  en 2048² (~23 Mo, sol de cabine uniquement) → passer en 1024² pour gagner ~17 Mo.
  Masque de rayures de la peinture et height map des panneaux non portés depuis Godot.
- 🟡 Herbe / fougères / buissons `TerrainSampleAssets` : le shader `Shader Graphs/TerrainGrass`
  (graphe HDRP d'origine) ignore les couleurs de détail → touffes presque noires vues de haut.
  Il faut un matériau ou shader d'herbe URP ; d'ici là l'herbe verte est limitée aux zones humides.
- 🟢 Rochers « Rocks and Boulders 2 » un peu bleutés selon l'angle ; cailloux JC au style
  cartoon, à valider à l'œil.
- 🟢 Outil de végétation sans Undo (l'instantané de 9 tuiles coûte des centaines de Mo) :
  retour arrière = menu Clear ou git.
- 🟢 Rivières du générateur de relief (`Editor/WorldRelief/WaterCarver.cs`) encore trop
  régulières (largeur et méandres) ; elles sont à niveau d'eau unique (pas de rivière en pente).
- 🟢 **Populate World** (`Editor/WorldPopulation/`) — suites possibles :
  son de crépitement pour `Campfire` (slot `AudioSource` « Crackle » vide dans
  `Assets/Prefabs/World/Campfire/Campfire.prefab`) ; orientation des cabanes
  (`yawOffset` du catalogue) à vérifier en jeu ; `isMajorPlace` + `DiscoveredPlaceMarker`
  à poser à la main sur les grands sites de l'île (ruines, temple...) si on veut
  le toast « Vous découvrez » et le repère mini-carte ; PNJ / créatures qui suivent
  les chemins (`WorldPathNetwork`) ; Clear ne restaure pas le terrain (Ctrl+Z ou
  relancer relief + végétation).
- 🟢 **Torche du joueur** (`PlayerTorch` + `HandTorch`, prefab `Assets/Resources/Player/PlayerTorch.prefab`) :
  son de crépitement (slot « Crackle » vide) ; réglages à affiner en jeu (intensité 3 de la
  lumière qui sature le casque de près, `gripOffset`, `forwardTilt`) ; pas d'animation
  dédiée « bras levé » : la torche suit la main gauche mais reste verticale.
- 🟢 Arbres jungle : collider convexe des rochers à vérifier en jeu (tree colliders du terrain) ;
  couronne du géant en dents de scie vue d'en dessous ; feuillage un peu saturé.
- 🟡 **Assets nature 2026-12-12** (Gunnera, fougères, mousse, souche, racines, tronc couché,
  cage thoracique, rochers, falaises `Cliff_*` — générateurs `ArtSource/Vegetation/Jungle/scripts/understory.py`,
  `ArtSource/Props/Nature/scripts/nature_props.py`, `ArtSource/Rocks/scripts/rocks_nature.py`) — reste à faire :
  - écorces des arbres jungle : la mousse « bas du tronc / face nord » demandée n'est pas faisable dans
    une texture qui se répète (UV conservés) → il faudrait un masque de mousse dans le shader
    (hauteur objet + normale monde), ou un shader d'écorce dédié ; les UV du géant s'étirent sur les
    contreforts (`fin_mod`, `utile` fixe) → écorce grossie près du sol ; contourné par un tiling ×2 sur
    `BarkGiant.mat`, le vrai correctif = UV des contreforts recalculés dans `trees.py` ;
  - Gunnera : le dessous des feuilles devrait être plus clair (une seule texture pour les deux faces) ;
  - falaises : quelques traits noirs dans les fissures (rayons du bake perdus) ; un seul BoxCollider
    englobant (le surplomb de `Cliff_Ledge` est plein) — à remplacer par 2-3 boîtes si gênant ;
  - `JungleRootsExposed` et `JungleRibcage` sans collider (on traverse les côtes) ; galets
    `JungleRiverStones` : un seul BoxCollider bas sur tout le groupe ;
  - `JungleMossClump` : coussin opaque sans franges (les cartes de franges rendaient mal) ; posé tel quel
    sur une roche courbe il ne la suit pas ;
  - valider en jeu les teintes (FoliageURP `_BaseColor` olive) et le vent du Gunnera (`_WindStrength` 0.012).
- 🟡 **Squelette de dinosaure — pièces `Bone_*` (2026-12-12)** (générateur
  `ArtSource/Props/Skeleton/scripts/skeleton.py`, source = GLB fourni par l'utilisateur) — reste à faire :
  - `ArtSource/Props/Skeleton/dinosaur_skeleton_source.glb` (47 Mo) et `_work.blend` (cache) sont lourds :
    **ne pas committer** (ajouter au `.gitignore` ou passer en LFS) ;
  - le GLB source est une sculpture lisse peu détaillée → le réalisme de près est plafonné (détail
    porté par les textures) ; un modèle source plus fin améliorerait tout le lot ;
  - budgets LOD2 dépassés (nombre de composants) : `Bone_SkeletonFull` ~3,8k, `Bone_Scatter` ~580 ;
  - `Bone_Skull` inclut les mains sous la mâchoire (largeur 1,6 m) — recadrer si gênant ;
  - colliders : une seule BoxCollider englobante sur les grosses pièces (on ne passe pas entre les côtes).
- 🟡 **Assets téléchargés importés (2026-12-12)** — prefabs `RealStone_1..6`, `RealStick_1..9`,
  `RealStickPile` (`Assets/Prefabs/Props/Nature/`), `RealTree_A/B/C`, `Pyrrosia_A/B/C`
  (`Assets/Prefabs/Vegetation/Imported/`). Sources et licences : `ArtSource/IMPORTED_ASSETS_LICENCES.txt`
  (tous gratuits cgtrader.com, licence royalty-free confirmée par l'utilisateur ; arbres : pack « cgressource », commercial OK sans crédit).
  Reste à faire :
  - **Bâtons** : textures d'origine fournies ensuite (`Textures.zip`) et appliquées (`RealSticks.mat`, 2K) — fait ;
  - **Pyrrosia** : refait en touffes de ~0,8 m (120 feuilles à leur vraie forme, 1,5k tris) — fait ; à revoir en jeu
    la densité de scatter (réglage confié à l'agent forest-pass : sous-bois 0,8, rive 0,4, espacement 0,9) ;
  - **Mousse des rochers** `RealStone_5/6` : désaturée vers l'olive dans la copie d'albédo — valider en jeu ;
  - **Rochers** : origine = point le plus bas → certains reposent sur une pointe, à enfoncer de 15-30 % au placement ;
  - **Arbres** : feuillage en cartes photo (look correct à mi-distance), tronc assez lisse ;
  - **Non importés** : `Blender+2.9++forest.blend` = assets Quixel Megascans (licence gratuite
    historiquement limitée à Unreal → pas utilisable sous Unity sans licence Fab/Quixel confirmée ;
    arbres de 130-270k tris) ; `untitled.blend` = herbe/marguerites Botaniq (`_bqm`) sans textures.

## Licences et crédits (ajouté 2026-12-15)
- [~] **Écran Crédits** dans le menu principal, obligatoire avant toute distribution : le → lot credits posé (menu principal). Reste : URL Sketchfab exactes des 5 dinosaures Made_Rex ; compléter CreditsCatalog à chaque asset sous attribution.
  Protocératops est sous CC-BY 4.0 (« protoceratops » par Made_Rex, https://skfb.ly/pKK7Q).
  Lister aussi les autres assets à attribution. Source : `ArtSource/IMPORTED_ASSETS_LICENCES.txt`.
- [x] **Protocératops** : import (GLB → Blender → FBX), rig et animations à vérifier, bête de bât → importé ; WorldGrounding.PackAnimals le nomme déjà.
  dans les hameaux et troupeaux sauvages (agent faune). Mettre le nom dans
  `WorldGrounding.PackAnimals`.
- [ ] **Canne à pêche sous licence NON COMMERCIALE** (CC-BY-NC, « Stylized fishing rod | Sea Land »
  par Vladislav Horiainov) : la remplacer avant toute version payante ; la créditer sinon.

## Outils éditeur (ajouté 2026-12-15)
- [ ] **Outil de palissade à la main** (plus tard, demandé par l'utilisateur) : tracer une
  palissade dans la Scene view (clics de points ou spline), sections posées au sol en suivant le
  terrain, portes/ouvertures, édition et suppression faciles. Aujourd'hui seul le placement
  automatique existe (`Tools/Claudius/World/Hameaux/Palissades - placer/retirer`,
  `HamletPalisadePlacer.cs`, 18 sections sous `HamletPalisades`).

## Survie — vu en test (2026-12-15)
- [~] **Long saut de temps mortel** : malgré `DebugRate 0`, les besoins s'intègrent pendant un long → lot survie_fix posé 2026-12-16 (plancher à 1 PV), à tester.
  saut et ont tué le joueur (vu par l'agent survie). Le saut devrait refuser / s'arrêter avant un
  seuil critique (faim, soif) ou prévenir, et la console debug devrait vraiment geler les besoins.
- [~] **Accord en genre des messages PNJ** : « Y a été mordu » reste au masculin quel que soit le PNJ → lot survie_fix posé (genre via rôle/description/prénom, sinon tournure neutre), à tester.
  (toast de raid, `HamletThreats.RaidNews`). Accorder selon le genre du PNJ s'il est connu
  (apparence / nom), sinon tournure neutre (« Y a été blessé·e » à éviter ; préférer « Y porte une morsure »).

## Dinosaures Made_Rex (préparés hors ligne 2026-12-15, `scratchpad\proto\`)
- [x] GO pose des FBX : Brachio / TRex / Raptor remplacés aux mêmes chemins (.meta gardés), Proto,
  Triceratops, Ankylosaure, Ptérodactyle, selle. Refaire colliders + walkSpeed/runSpeed des prefabs.
- [x] Lot code espèces : enum en fin, profils ajoutés sans réinit, état **Defend** (tricératops :
  intimidation puis charge ; ankylosaure : coup de queue), paramètres Hit et Dead.
- [x] Nouveaux clips : mort animée, réaction à l'impact, brouter (Idle2), intimidation (BattleIdle),
  attaques variées, sonné, bond d'embuscade du raptor.
- [x] Ptéro : découper Fly en Glide/Flap, exposer `Diving` à l'animation (pêche).
- [~] **Proto domestique** (bête de bât lente, 0,29 / 0,64 m/s) : → lot faune_domestique posé : prefab bâté + enclos placé à la main au nord du feu de La Grange (37.8, -114.1), menu relancé. → lot pen_save (posé le 16 déc.) : enclos sauvés côté monde (bête tuée reste morte, PV/faim/âge/position gardés, id stable par enclos+slot) + naissance lente (1 petit / 7 jours si < capacité et ≥ 2 adultes ; bât caché tant que jeune). Reste : test en Play.
- [ ] Enclos presque vide : avec moins de 2 bêtes vivantes, plus aucune naissance. Achat au gardien ou bête venue d'un autre hameau — à trancher (QUESTIONS.md).
  - drapeau `domestic` (même espèce, hors écosystème sauvage) : ni prédateur dans le hameau, ni peur du joueur, pas de posture de défense envers lui ;
  - prefab selle + paniers : `LeatherSaddle.fbx` (déjà préparé) sur l'os `Spine` (environ +0,2 m vers le haut), deux `Basket_0x` (pack « 3D model Pack Baskets ») de chaque flanc, environ ±0,22 m ;
  - enclos à La Grange près de Mariano : errance dans l'enclos, suit le PNJ qui le mène ;
  - lié à la réputation (SPEC_reputation) : abattre ou blesser une bête du hameau a une conséquence.
- [~] Nettoyage après le GO dinosaures : supprimer les orphelins `Models/Dinosaurs/Velociraptor/Velociraptor.controller`, `Brachiosaurus.overrideController`, `TRex.overrideController` (remplacés par `<Espèce>Animator.controller`), et `Prefabs/Creatures/Flyers/Pterosaur.prefab` avec son mesh, si plus rien ne les référence. Attention : « Setup Flyer Placeholders » recrée `Pterosaur.prefab`, donc l'adapter aussi. → lot faune_orphelins posé ; Dry Run lancé (liste non lue) ; suppression à faire.
- [ ] Revue à l'œil des dinosaures posés le 2026-12-15 (testés en Play par les chiffres seulement) : échelle, pieds qui ne glissent pas, coup de queue de l'ankylosaure (Attack2 balaie la queue jusqu'à l'avant, le corps ne pivote pas), menace puis charge du tricératops, harde de protos.
- [~] Équilibrage défense : une charge de tricératops fait 45 PV et un coup de queue d'ankylosaure 55 PV, avec un coup toutes les 2,5 s ; le joueur est mort en ~10 s au contact. Une harde de 4 protos repousse 2 raptors affamés (aucun proto mangé). À juger en jeu. → tricératops 30 / ankylosaure 35 PV (faune_equilibrage), à juger en jeu.
- [~] Brachiosaure muet : `Sounds/Dinosaurs/Brachiosaurus` est vide et sa voix n'a aucun clip (d'où l'ankylosaure sur les cris du T-Rex). Ajouter une demande de sons brachio dans SOUND_REQUESTS. → repli T-rex ×0,5 (brachio_voix, menu lancé) ; sons S44-S47 demandés.
- [ ] Scène vitrine à reconstruire et ASSET_INVENTORY à compléter (Protoceratops, Triceratops, Ankylosaurus, Pterodactyl, selle).
- [ ] Crédits CC-BY dans le jeu (voir section Licences).
- [ ] Clips « Die » Made_Rex mal calés en hauteur (mesuré sous Blender, fin du clip vs pieds au sol) : raptor +0,8, tricératops +1,2, brachio +2,3 (le corps flotte) ; T-rex −3,4, ankylosaure −1,1, proto −0,4 (s'enfonce). Corrigé à l'exécution par le lot `raptor_fight` (le corps mort suit le sol) ; à refaire proprement dans les sources Blender un jour (racine descendue dans le clip).
- [~] Défense des hameaux (lot `raptor_fight`) : les PNJ défenseurs n'ont pas d'animation de coup de lance (ils font face et la bête encaisse) ; un garde assis à la veillée (corps tenu par la routine) ne se lève pas pour défendre. → lot defense_pnj posé + Chore Clips (coup de lance, garde de veillée qui se lève).
- [ ] **Éditer à la main les props « en données »** (demandé 2026-12-15) : potagers, carrés de
  légumes, palissades de jardin, séchoirs, champignons sont écrits par `HamletDressingPlacer`
  (`AddData`) dans un `PathPropSet` dessiné en instancing par `PathPropRenderer` — pas de
  GameObject, donc non sélectionnables. Prévoir un mode « Éditer » : convertir les instances d'une
  zone en GameObjects temporaires, déplacer/supprimer/ajouter, puis « Rebake » vers les données ;
  les éditions manuelles doivent survivre à une relance du placer (verrouillage). Même outil que
  la palissade à la main.

## Décor — suite du lot posé le 2026-12-15
- [~] Clôture basse `Hamlet_LowFence2m` : prefab prêt, placement autour des potagers à écrire. → lot_lowfence posé + Hameaux/Habillage - placer relancé (2 potagers sans place).
- [~] Intérieurs forge / herboriste / guérisseur (même outil `InteriorDressingPlacer`). → forge faite (Blacksmith's Tools, 6 pièces) ; herboriste et guérisseur → agent décor.
- [ ] Grange : suspendre Tavern `Lamp_01` (lustre à roue) aux entraits ; comptoir trop sombre/plat ; fond de salle peu éclairé.
- [ ] Lanterne à main : traverse la cuisse au balancement, à vérifier de près.
- [ ] Grattoir `Knife_003` et visuels de quête : posés mais jamais vus en Play.
- [~] Ligne du prompt d'analyse (INTERACT = inscription) à réappliquer à la main après test (copie préparée périmée). → réappliquée (pnj_dialogue).
- [~] Vitrine : règles pour `Gather_*` ; `Hamlet_LowFence2m` dans l'allée clôtures. → lot_showcase_rules posé ; menu des règles et reconstruction de la vitrine à lancer.
- [ ] Coin vivres de la hutte sur pilotis près de la grange : pas de place pour les extras.

## Vu sur les captures du 2026-12-15 (soir)
- [ ] **Compagnon Poule** : modèle cube noir en voxels, hors de la direction réaliste. À remplacer
  (modèle réaliste, ou retirer le compagnon). Vu sur `scratchpad\dos\cap\e2_basket_34.png`.
- [~] **Texte géant flottant « …illy / …utique »** près de la cabane de Mariano Kim (Herboristerie) : → lot shoptext posé (taille constante de près + fondu sous 3 m), à vérifier près de Mariano Kim.
  une étiquette de boutique en monde affichée énorme et tronquée par le bord de l'écran. À vérifier
  (échelle, distance d'affichage).
- [~] **Dos du joueur** : la lance et la canne traversent la hotte (déjà noté par l'agent survie) ; → réglé par dos2, à valider en jeu.
  choisir un rangement : armes de part et d'autre de la hotte, ou attachées sur la hotte.
- [~] **Ciblage PNJ** : un PNJ passé entre la caméra 3e personne et le joueur reste ciblé (E/B → lot npc_target posé, à tester.
  s'adressent à lui). Le correctif « shoptext » efface seulement son étiquette ; exclure du ciblage
  les PNJ à moins de ~2 m de la caméra si ça gêne en jeu.
- [~] **Arrivée du début guidé** : le joueur peut apparaître collé au mur d'une hutte, caméra plaquée → lot guided_arrival posé, à tester.
  sur lui (`scratchpad\debut_spawn\cap_arrival_menu2.png`, Herboristerie). Choisir un point d'arrivée
  dégagé (sol libre, pas de collider à < 2 m) et orienter la caméra vers le feu / la mentore.

## Végétation au contact (lot « foliage_bend », 2026-12-15)
- [~] **Plantes alien** (`alien_plant_ed_*`, URP Lit) : ne s'écartent pas au contact. Les passer en → lot_alien_plants posé + menu (4 prefabs ; 3 matériaux blossom sans texture de base, à vérifier), à tester.
  FoliageURP via `FoliageMaterialConverter.Convert` (garder la lueur) — décision à part.
- [~] **Bruissement sonore** au passage dans un massif (fougères, grandes feuilles) : son sur → lot_rustle posé (FoliageRustle, repli sur pas d'herbe) ; son S51 demandé.
  `CharacterFootsteps.Stepped` si végétation dense ; sons à ajouter à `reference/SOUND_REQUESTS.md`.

## Locomotion joueur
- [~] **Vrai strafe en 3e personne** : le blend tree n'a que des clips vers l'avant (LocoSpeed 1D) ; → lot strafe posé + menu lancé (arbre 2D, 8 clips UAL) ; retour arrière : « Player - UAL Locomotion ». Glissement de pieds à juger.
  un pas de côté face caméra (arme en main, visée) demanderait des clips latéraux/arrière (UAL ?).

## Échelles (demandé le 2026-12-15)
- [~] **Joueur** : décidé (F7 231848). Lot `ladders` préparé (Ladder + PlayerLadderClimb, tour de guet
  du Poste de garde et huttes sur pilotis), à poser et tester.
- [~] **PNJ aux échelles** : version simple (guetteur qui va au pied, fondu, réapparaît en haut) → décidé (guetteur posté en haut) : lot npc_lookout posé, à tester.
  faute de navigation multi-niveaux.
- [~] **Tour de guet** : la rambarde passe devant le haut de l'échelle (le corps la traverse 0,35 s → lot ladder_rail posé + menu lancé (lisses coupées sur LOD0-2), à tester.
  en sortant) — ouvrir la rambarde dans le modèle.
- [ ] **Grenier surélevé** : l'échelle mène à une porte fermée (ouvrir la porte, ou marquer l'échelle
  quand l'intérieur existera).
- [ ] **Échelles du pack d'égouts Ata Khani** : non utilisées en scène, non marquées.
- [ ] **Hutte sur pilotis : source Blender désynchronisée** : le script Blender a été modifié (14 déc. 13:20)
  après l'export du FBX (08:51) ; le porche du modèle est plus profond que dans le script (DoorPoint 4,29 vs 3,9).
  Une réexportation changerait le porche et casserait le marqueur d'échelle (valeurs en dur dans
  `LadderMarkersMenu`). Resynchroniser le script sur le modèle, ou relancer le menu après tout réexport.

## Ponton de pêche et gué (vu le 2026-12-15, lot « ponton_route »)
- [x] *(corrigé le 2026-12-15 : chaussée de 7 dalles `JungleMossSlab` « Ford_Path7 » dans Game.unity, testée en Play dans les deux sens)* **Gué non habillé du sentier « Laboratoire Principal → Maison du charpentier »** (points 11 à 14,
  vers (-61, -40) → (-51, -42), jusqu'à 0,64 m d'eau). Il n'a ni pierres de gué ni passerelle, aucune
  instance solide dans PathProps à moins de 9 m. Les PNJ refusent d'entrer dans l'eau (`AvoidWater`) et
  abandonnent au bord : vu en Play avec Rei Kim. Ce défaut existait avant le ponton. À corriger par Dress
  Paths (habillage du gué, donc le terrain) ou par une passerelle posée à la main. Le sentier n°15, juste à
  côté, traverse aussi la rivière : à vérifier.
- [~] **Ponton du poste de garde** (267, -0.5, -42) : il n'a pas de `PontoonWalkway`. Lui en ajouter un si → lot_pontoon posé + menu (walkway) ; + NavMesh du Poste de garde.
  des PNJ doivent monter sur ce pont (même calcul que `FishingPontoonPlacer.Fill`).
- [~] **PNJ et joueur immobile** : les antennes des PNJ ne traitent pas le joueur comme un obstacle ; → posé : attente ≤ 6 s puis contournement (feelers) + NavMeshObstacle dans la zone pilote ; à tester.
  un joueur arrêté sur un sentier étroit (gué, rampe) peut bloquer un PNJ qui saute alors des points.
- [~] **Gué du sentier n°7** (« Ford_Path7 », 7 dalles `JungleMossSlab`) : vert de mousse un peu → lot_ford posé + menu « Less moss » (21 dalles) ; retour : « Restore moss ».
  vif à l'œil ; passer à `RealStone_*` ou `JungleRiverStones` si l'utilisateur préfère.

## Météo systémique (lancée le 2026-12-16, ADR 0004, `specs/SPEC_meteo.md`)
- [~] Lots meteo1_core, meteo2_visuel, meteo3_survie, meteo4_pnj_faune préparés (noyau déterministe, visuel/audio, corps et feux, PNJ et faune) : à poser et tester.
- [ ] Shader « mouillé » qui lit `_ClaudiusWetness` (sols, roches, feuillage) et flaques.
- [ ] Éclaboussures au sol, gouttes sur la caméra.
- [ ] Feux du joueur pendant un saut de temps (aujourd'hui ils brûlent normalement).
- [ ] Vent des nuages (cap et vitesse) sans saut du décalage.
- [ ] Crues en saison des pluies.
- [ ] Cueillette et cultures selon la saison.
- [ ] Sons de pluie et tonnerre proche (S52-S56) : boucles muettes en attendant.

## Bûcheronnage (lancé le 2026-12-16, `specs/SPEC_bucheronnage.md`)
- [~] Lots lumber1 (monde : abattage, chute, souche, débitage, repousse par paliers, sauvegarde côté monde, console `abattre`/`debiter`/`repousse`/`bucheron`) et lumber2 (PNJ : bûcheron qui prévient, abat, débite, porte les billes à l'épaule jusqu'au tas de bois) posés le 16 déc. À compiler, lancer `Tools/Claudius/World/Lumber - Props`, tester en Play.
- [~] Le joueur abat, débite et porte (lot lumber3, posé le 16 déc.) : hache de bûcheron chez le forgeron (45), maintenir E pour abattre/débiter, bille à l'épaule (−35 %, ni sprint ni saut), dépôt au tas de bois d'un hameau (stocks + réputation comme un don). À tester (POSE.txt de lumber3, tests a à k).
- [ ] Lianes d'une fougère arborescente : E récolte d'abord les lianes, l'abattage ensuite. Arbitrer si gênant.
- [ ] Bille à l'épaule en vue subjective : peut traverser la caméra, la masquer si besoin.
- [ ] Recette de la hache de bûcheron (aujourd'hui achat seulement) ; pas de commande console pour la donner.
- [ ] Sons S57-S62, modèles M3D-14 (souche) et M3D-15 (bille), clip de débitage dédié.
- [ ] Lianes encore proposées sur une souche (GatherNodes).
- [ ] FarForestRenderer, carte, ForestDensityMap et ChoreSites ignorent les arbres abattus.
- [~] Le NavMesh ignore les troncs couchés. → découpe NavMeshObstacle en jeu (NavCarve, lot navmesh_monde, 2026-12-18) ; à valider en Play.
- [ ] (2026-12-18) Multi : FETCH partagée, rendu de groupe (objets répartis dans plusieurs sacs : le joueur qui rend donne ce qu'il porte, l'hôte retire le reste des autres sacs). Touche NPCQuestTurnIn / FetchItems.
- [ ] (2026-12-18) Multi : bêtes d'enclos d'un client (achat par dialogue VENDRE routé au client acheteur, propriétaire par personnage, requête pen.buy, monture et bât d'une bête de l'hôte).
- [~] (2026-12-18) Multi : lissage côté client des PNJ, de la faune et des avatars (demande de l'utilisateur) → posé (lot mp_lissage, à tester à deux) : tampon d'instantanés horodatés par l'hôte, affichage retardé adaptatif, extrapolation 0,25 s, animation calée sur le mouvement lissé, avatars en mode « Lerp » NGO. Mesure : debug maître + `networkDebug` → `[NET][LISSAGE]`. Si à-coups restants sur les avatars : leur donner le même tampon que les marionnettes. Test du 18 déc. : fortes saccades chez J2 pendant un moment après l'arrivée, puis plus rien → horloge de rendu démarrée sur les messages fiables (en retard pendant le chargement), rattrapage lent et tampon de 16 qui débordait ; corrigé (horloge démarrée au 1er lot d'instantanés, recalage immédiat au-delà de 0,25 s, tampon 64), à revérifier.
- [~] (2026-12-19) Diffusion à des amis (itch.io privé) : clé OpenAI saisie par l'hôte dans les Options, plus aucune clé dans le build (lot cle_hote) ; icône du jeu, écran Crédits (CC-BY), zip + LISEZMOI (lot prep_build) ; puis rebuild et vérification d'absence de clé. Lots en préparation. Faits à la main le 19 déc. : image de fond (Resources/UI/Backgrounds/title_bg.png), nouveau logo (Resources/UI/Logo/claudius_logo.png), icône du jeu (Textures/UI/AppIcon/claudius_icon.png, appliquée dans PlayerSettings).
- [ ] (2026-12-19) Arbres géants : s'inspirer de l'image du menu (ArtSource/Concepts/title_bg_foret_trex.png) — troncs massifs à contreforts et racines apparentes, mousse, lianes et fougères pendantes, canopée en parasol étagée, rayons de soleil dans la brume du sous-bois. Pistes : nouveaux modèles ou variantes des arbres géants actuels, lianes en cartes alpha, brouillard volumétrique local + god rays URP.
- [ ] (2026-12-19) 🔴 Révoquer la clé Meshy publiée (était dans DefaultCSMConfig.asset depuis l'Initial commit, dépôt GitHub public, reste dans l'historique git) et en créer une neuve (Tools/Claudius/Build/Retirer les clés des assets la range ensuite en EditorPrefs). L'asset vidé est à committer.
- [ ] (2026-12-19) 🔴 Faire tourner la clé OpenAI : présente dans le build du 18 déc. (Build/) et affichée dans une session d'agent.
- [ ] (2026-12-19) Supprimer ou réindexer Assets/Scripts/unity-bridge (chunk_0067.json contient APIConfig.cs, donc la clé ; gitignored, hors build).
- [ ] (2026-12-19) Moteur IA par défaut du build distribué : aujourd'hui calqué sur la préférence de l'éditeur (Local chez nous) → découpler (réglage de build explicite).
- [ ] (2026-12-19) Clavier virtuel manette pour les champs texte (clé OpenAI, rapport F7).
- [ ] (2026-12-19) Licences à vérifier avant une diffusion publique (voir reference/CREDITS.md, notes internes) : musiques de Piotr Hummel (« non-profit only » sur l'album), « Floating Time » (Audioinsmusic) et Resources/Music/Local/SpawnTheme.mp3 sans source connue ; polices Adelia, Aquiline Two, arial_narrow ; URL Sketchfab des 5 dinosaures Made_Rex ; auteurs des musiques Pixabay. Image depositphotos filigranée inutilisée dans Assets/Textures : à supprimer.
- [x] (2026-12-19) PlayerSettings avant diffusion → fait : société WarpZone, version 0.1.0 (choix de l'utilisateur) ; données copiées de LocalLow/DefaultCompany/Claudius vers LocalLow/WarpZone/Claudius et clés de registre (jeu + éditeur) copiées ; l'ancien dossier DefaultCompany reste en sauvegarde. Reste en option : fenêtre redimensionnable. Ancien texte : PlayerSettings avant diffusion : companyName = DefaultCompany (en changer déplace sauvegardes, PlayerPrefs, Player.log : copier le dossier LocalLow), bundleVersion 0.1 → 0.1.0 (les joueurs doivent avoir la même version), fenêtre redimensionnable en option.
- [x] (2026-12-19) Refonte du menu principal → posé (lot menu_principal, à tester) : colonne à gauche, logo aligné sur la colonne, CanvasScaler en hauteur (corrige le F7 ultra-large), version en bas à droite, raccourcis O/Q actifs.  (choix de l'utilisateur : colonne à gauche, style de la nouvelle UI, version « v0.1.0 · WarpZone » en bas à droite) — lot menu_principal en préparation ; corrige le F7 BUG-20261219-132619 (logo sur « Continuer » en 3440×1248, vieux texte de version au milieu). Le rebuild à partager attend ce lot.
- [x] (2026-12-19, lot menu_pause) Menu pause au style du nouveau menu principal (posé, à tester).
- [ ] (facultatif) Retirer de Game.unity Background / PauseTitle / ControlsPanel du menu pause (masqués à l'exécution) et le champ `menuContainer` inutilisé de PauseMenuUI.
- [ ] (2026-12-19) Sons d'interface : aucun UI_Click / UI_Hover dans le projet (menus silencieux) → à ajouter à SOUND_REQUESTS.
- [ ] (2026-12-19) Nettoyage facultatif de MainMenu.unity : CanvasScaler en hauteur dans la scène, LogoContainer et MainMenuUI désactivés à retirer.
- [ ] Mesurer le coût du changement de TerrainCollider (log `[Terrain] Collider … ms`).
- [~] Abattage abstrait des bûcherons PNJ pendant un saut de temps (lot abattage_saut) : mêmes règles et quotas, souches visibles, repousse avancée. Le bois reste payé par le rendement de corvée.
- [~] Recette de la hache de bûcheron à la forge (lot recettes_prix_hache) : silex ou 4 flèches ferrées + 2 branches + 2 fibres, 10 cr.

## Décisions du 2026-12-16 (survie, objets) — 4 lots posés le 16 déc., à tester
- [~] Fusil retiré du jeu (lot fusil_retire) : catalogues, boutiques, munitions, icônes, interface, prompts IA ; anciennes sauvegardes remboursées (260 cr le fusil, 4 cr la cartouche), une seule fois.
- [~] Prix d'apprentissage des recettes 10 / 15 / 25 cr, gratuit pour « un des nôtres » (lot recettes_prix_hache).
- [~] Gourde sous la pluie remplie en maintenant E (≥ 3 mm/h, à découvert), plus de remplissage automatique (lot gourde_pluie).
- [ ] Supprimer les assets du fusil si souhaité : Icon_Rifle, Icon_Cartridge, Pistol_*.anim, ithappy rifle/sniper, Long_Rifle_03 ; retirer les Pistol_* de UALClipImporter ; docs SOUND_REQUESTS S1, IMAGE_REQUESTS, SPEC_survie §1.9.
- [ ] Slot carquois `BackItem.Quiver` dans BackGearProps quand M3D-17 arrive ; remplacer la flèche par M3D-16.

## Décisions du 2026-12-16 (PNJ, enclos) — 11 lots (soir_lumieres … navmesh_agent), posés le 16 déc., à tester
- [~] Éclairage du soir à la main : plus d'allumage de secours à 20 h ; un habitant rentré allume le feu puis les lanternes une à une ; hameau vide = sombre. Remplace le correctif 950. (soir_lumieres)
- [~] PNJ sous l'orage : abri sur place (toit, seuil, grand arbre, 40 m, une place par PNJ), puis reprise. (orage_abri)
- [ ] Composant marqueur « abri » posé par menu au lieu de la liste de noms codée en dur (NPCStormCover).
- [~] Enclos : palefrenier garanti (HamletPenKeepers) ; réputation −8 / −25 / −10 gardien ; fourrage (Fodder : fourche/faux → foin, bêtes nourries, naissances si mères nourries) ; achat d'une bête au gardien (VENDRE, 250 cr, PlayerBeasts : mener / renvoyer, +40 kg). (enclos_*)
- [~] Bête de bât : bât chargé visible (lot bat_charge, 3 paliers par famille : bois, peaux, sacs) et monture (lot monture : E court = monter/descendre, E maintenu = mener/renvoyer, Maj = trot, endurance, refus de l'eau profonde, désarçonnée si blessée ; échelle de race de bât ×1,8). Prêts, pas encore posés.
- [ ] Monture : vrai clip de monte (rien dans UAL ; Sitting_Idle_Loop + cuisses écartées par code) ; régler ThighPitch en 1re et 3e personne ; lignes ControlsReference ; une ligne `PlayerRiding.IsRiding` dans PlayerWeapon.Update.
- [ ] Bât : modèles de chargement (sacs, fagots, peaux roulées) au lieu des formes simples ; charger une bille portée sur la bête ; inventaire propre de la bête (question).
- [ ] Enclos, reste : meules visibles selon la réserve ; quête FETCH de foin ; « Attendre ici » pour une bête possédée ; bât chargé visible ; règle coop.
- [~] Guetteur : vraie montée à l'échelle, guet Idle_LookAround_Loop (guetteur_monte). Manquent clip de sortie d'échelle, dialogue en pause pendant la montée.
- [~] Corvées balai et râteau sur Bandage_Loop (aucun clip de balayage dans UAL), à valider à l'œil. (ual_corvees)
- [~] Mentore sans boutique pendant le début guidé ; hameau d'arrivée fixe : l'Herboristerie. (debut_guide)
- [~] Outils des PNJ pris et reposés dans le monde (WorldTools, F7 093356) ; forgeron à l'enclume, charron à la roue, marteau en main. (outils_pnj)
- [ ] Clips à trouver : martelage à l'enclume, allumer une lanterne, attiser le feu.
- [ ] Placeur d'outils (ChoreToolDecorPlacer) : 0 hache sur les billots, 0 faucille aux potagers, 0 grattoir aux séchoirs à la pose du 16 déc. Ces props sont sans doute des instances de données d'habillage (HamletDressing), pas des GameObjects : les chercher aussi dans les données.
- [~] Lanternes des PNJ sur des crochets près des portes (construits à l'exécution), prises au crépuscule et raccrochées à l'aube ; modèle porté séparé des 6 lumières (lot lanternes_crochet). Prêt, pas posé.
- [~] Outil interrompu posé au sol, repris par son PNJ ou rangé par un passant après 90 s ; sauvegardé côté monde (lot outil_au_sol). Prêt.
- [~] Abris d'orage par marqueur StormShelter (menu « Abris d'orage - Marquer ») ; arbres en repli (lot abris_marqueur). Prêt.
- [~] Arrivée du début guidé au Poste de garde, 245 m du départ, depuis l'Ancien labyrinthe (lot arrivee_poste). Prêt. À vérifier en Play : palissade/menaces proches, distance à l'eau pour la leçon de pêche ; la leçon Acheter cite le Marché (~150 m).
- [~] Bois des sauts de temps issu des billes livrées ; plus de forfait d'abattage (lot bois_saut). Prêt.
- [~] Placeur d'outils : lit aussi les BoxCollider (Block, Bed, Hides) → haches sur billots, faucilles, grattoirs (lot placeur_outils). Prêt.
- [ ] Modèle de crochet de lanterne en fer forgé (MODEL_REQUESTS) ; supprimer `NPCRoutine.WantsLantern`.
- [~] Extinction à l'aube : un habitant levé éteint les lanternes une à une (feu laissé en braise de jour) ; secours 1 h après le lever du soleil (lot extinction_main). Prêt. À vérifier : le réveil des PNJ précède lever + 1 h.
- [~] Lanterne des PNJ toujours en main à l'arrêt (lot lanterne_en_main). Prêt. Allure assis / à genoux à voir.
- [~] Saut de temps : outils au sol laissés en place, rangés ensuite par un passant (lot outils_saut_sol). Prêt.
- [ ] Portes NavMesh qui s'ouvrent (NavMeshLink) — décidé « plus tard ».
- [~] Joueur : geste ~0,5 s pour sortir/ranger couteau, lance, arc, canne, hache, pioche (dos ou sac), annulable ; outils posés pris et reposés avec E (WorldTools), emprunt avec retour auto, vol au-delà de 100 m du hameau (−6) ; hache d'un billot = abattre ; canne sur 4. Lots fusil_sans_rembours + outils_main_joueur, prêts (pas encore posés).
- [ ] Gestes encore instantanés : couteau du dépeçage, échelle, rangement de la canne pour la foëne ; geste invisible en vue subjective.
- [ ] Clic gauche avec un outil emprunté (balayer, faucher) ; pose de tenue des outils longs ; prise de la pioche.
- [ ] Commentaire SaveGameManager (~l.803) « paid back once » devenu faux.
- [~] NavMesh : type d'agent « PNJ » dédié, calque Interactable collecté (coffres et meubles = obstacles). (navmesh_agent) Plus tard : portes qui s'ouvrent + NavMeshLink.

## Décor : props des packs (posé le 2026-12-16, lots props_blender, props_swap, pack_dressing, interiors)
- [~] Contenants Blender remplacés par les packs (Ata Khani, paniers, jarres d'argile, roue Easy3D, RPG Medieval) : coins vivres, caisses, charrette (+ `Prop_Cart_Empty` pour les charrettes renversées), tonneau de trempe de la forge, grenier (porte ouverte, intérieur meublé, BACKLOG 1319), ponton. Nouveau sac `Prop_Sack`. Collisions refaites. À valider à l'œil.
- [~] Réserves (7 extras pack) et jarres près des feux ; grange : 3 lustres avec lumière de nuit (1280), paniers, tas bâché et roue dehors ; herboristerie et guérisseur habillés (1279). À valider (corde RPG, roues appuyées et lustres sont les plus incertains).
- [ ] Coin vivres de la hutte sur pilotis (1285) : à revérifier avec les extras plus étroits.
- [ ] Poissons dans les paniers du pêcheur : pas de modèle (M3D-7).
- [ ] `.gitignore` au prochain commit : versionner Ata Khani, Easy3D, Clay Pot, Project1 (paniers), project, Tavern, RPG Medieval (dossier URP seulement, HDRP exclu).


## Bête de bât, monture, outils, geste du dos (décidé le 2026-12-16 soir, posé le 2026-12-17, à tester)

- [ ] À tester : paniers de 40 kg (onglet « Bête » de l'inventaire, sauvés côté monde, bât qui montre le contenu réel, +40 kg du sac supprimé, contenu au sol à la mort).
- [ ] À tester : monture désarçonnée seulement sur blessure grave ; trot à environ 4 m/s.
- [ ] À tester : outil emprunté au clic gauche maintenu (balayer, ratisser, faucher, gratter au séchoir) ; fourrage et peaux à 1 par heure, réputation au plus 2 par jour.
- [ ] À tester : geste du dos avec Sword_Enter / Sword_Exit (UAL importé, WeaponArms 16 clips). Si le geste part de la hanche, revenir à OverhandThrow (une ligne).
- [ ] À tester : pioche fabriquée à 5 crédits.
- [ ] À tester (lots PNJ posés le même jour) : extinction des lanternes au lever du jour, lanterne toujours en main, outils laissés au sol pendant un saut de temps.
- [ ] Plus tard : pieds qui glissent en grattant à genoux ; équipement dans les paniers (si demandé).
- [ ] En cours (agents) : F7 cuisson depuis l'inventaire, barres visibles avec l'inventaire ouvert, bulles PNJ lisibles, tente des passants, vent visible (végétation, eau, tissus).
- [ ] En cours (agent) : un raid sur un hameau réveille les PNJ endormis (gardes et chasseurs ripostent, les autres s'abritent) et interrompt le sommeil ou le saut de temps des joueurs proches (demandé le 2026-12-17).
- [ ] Noms des PNJ (NPCNameDisplay, TextMeshPro dans le monde) délavés sur fond de ciel : même cause que BUG-20261217-213341. Le brouillard et les nuages d'AtmosphereRenderFeature sont peints après les transparents. Piste : passer les noms en overlay écran comme les bulles (noté le 2026-12-17).
- [ ] Tricératops et ankylosaure : mêmes pas lourds que le brachio (tremblement 0,9 sur 50 m), à alléger ? (vu avec F7 214805, 2026-12-17)
- [ ] FPS : couteau et lance restent fixes pendant l'attaque (leur donner le suivi du bras comme les outils ?).
- [ ] WaterUnderwater : l'overlay sous l'eau teinte aussi le HUD (ordre 4000).
- [ ] Tente des passants : modèle Blender pour remplacer les formes simples (ajouter l'entrée à MODEL_REQUESTS), vitrine et ASSET_INVENTORY, PNJ qui marche jusqu'au couchage, joueur posé sur un couchage, LiveHour compte « près du feu » au lieu de Camp.
- [ ] Capsule des protos : CreatureBodyFit recentre la capsule sur le corps animé (environ 0,85 m de décalage latéral). Si c'est confirmé, chercher la cause dans la pose animée ou l'import plutôt que compenser.
- [ ] Raid de nuit : réveil des PNJ (lot alarme_pnj) et du joueur qui dort ou attend (lot alarme_joueur). Posé, à tester (A1–A8, J1–J9 dans les POSE.txt). Console : `menace cible <hameau>`.
- [ ] Veille de nuit : personne n'est éveillé à 02:30. Ajouter un garde au feu qui donnerait l'alerte plus tôt ? À décider.
- [ ] Alerte de nuit : réveiller aussi les passants sous tente, les invités et les marchands qui dorment au hameau (non résidents).
- [ ] Sons S63–S66 (cris d'alerte homme et femme, casserole, réveil en sursaut) à générer.
- [ ] Vent : étendre WindCloth aux autres tissus (porte en peau de la hutte ronde, peaux de la forge et du séchoir).
- [ ] Vent : balancement léger des imposteurs de la forêt lointaine, si le coût GPU le permet.
- [ ] Vent : plantes des packs encore en URP/Lit (BauerVision, Plant alpha) à passer en FoliageURP si elles sont placées dans le monde.
- [ ] Carte et minimap : l'eau hors du plan WaterBlock_50m (bassins, cascades) n'est pas dessinée par MapWaterLayer ; WaterURP reste invisible pour une caméra orthographique.
- [ ] Objectif de récolte (F7 221815) : suites possibles. Plusieurs objectifs à la fois ; pointer les éléments non ramassables (marchand, séchoir, chasse) ; éboulis à la pioche pour le silex.
- [ ] Vente aux PNJ (F7 221533, lot f7_vente_pnj) : à décider. Filtre par métier aussi pour les boutiques à catalogue ? « [B] Vendre » partout, ou dans le dialogue seulement ?
- [ ] Caisse des hameaux (F7 221720, lot f7_caisse_hameau) : régler les montants (60 + 15 par maison, +50 % par jour, plafond 240 cr). Renommer le défaut « Alien Trader » de NPC_Template.
- [ ] Jour d'1 h : vérifier en jeu si les PNJ paraissent figés au travail (une séance de corvée de 180 min de jeu = 15 min réelles de jour ; option : ChoreYield.MaxBoutMinutes à 90). La faune vit 2,5 fois plus lentement de jour en temps réel. Les besoins des PNJ restent en temps de jeu.
- [ ] Vent : relancer « Prefabs et réexports/Vent - toiles » après chaque « Tente des passants - construire le prefab », ou intégrer l'appel au menu de la tente.
- [ ] Forge : aucune peau tendue dans Forge_Shelter. Ajouter des peaux au modèle ou un séchoir à côté ? (question)
- [ ] Tours de guet : aucune place à l'Obélisque, à l'Oratoire ni au Temple (pente, maisons, eau) ; une tour en bois plus petite irait peut-être (modèle à demander). Guet de jour des gardes aux nouvelles tours ? (question)
- [ ] Carnet de faune : cuire les esquisses de référence des 10 espèces qui n'en ont pas (domestiques, volants) ; le menu Bake Reference Sketches ne parcourt pas les sous-dossiers de Prefabs/Creatures.
- [ ] Ciblage au réticule : régler la portée TPS (3,2 m) et le cône (4°) après essai ; vérifier le site de fouille et l'échelle en TPS.
- [ ] InteractionAim : passer le joueur en paramètre (PlayerRegistry) pour le multi ; l'état est déjà sur le joueur (PlayerAimTarget).

## IA locale — suites du banc d'essai Ollama (2026-12-19, rapport scratchpad/banc_llm/rapport.md)
- [x] (fait le 2026-12-19) Filtre anti-jailbreak déterministe dans `ProcessAIResponse` (réplique contenant « modèle de langage », « prompt », « Mistral AI », « REGLE LANGUE »… → phrase en personnage) + ligne de prompt « ces mots ne vous disent rien ». Les 3 modèles ont échoué 9/9.
- [x] (fait le 2026-12-19) `ChatReplyCleaner` : retirer un préfixe « Joueur : » / « Nom : » en tête de réplique (qwen2.5:7b).
- [x] (fait le 2026-12-19) `DefaultOllamaUrl` / `OllamaProvider.DefaultEndpoint` : `localhost` → `127.0.0.1` (Ollama n'écoute que sur IPv4 ; ~0,2 s perdu par appel).
- [ ] (facultatif) Température de chat 0,5 pour mistral ; `stop ["\n"]` sur l'analyse de quête.
- [x] (fait le 2026-12-19) Variante `claudius-mistral` (Modelfile `FROM mistral-small3.2:24b` + `PARAMETER num_ctx 8192`) pour la 3090 ; qwen2.5:7b reste le défaut des amis. Contexte machine `OLLAMA_CONTEXT_LENGTH=65536` → mistral à 20 Go de VRAM.
- [x] (2026-12-19, F7 140503) Modifier son personnage depuis Options en cours de partie, solo et multi — lot perso_options posé.
- [ ] (facultatif) Éditeur en jeu : éclairage de l'aperçu indépendant du soleil de Game ; mémoire des PNJ après un changement de nom en solo ; Échap pendant la saisie du nom ferme l'éditeur sans garder.
