# FEATURES — Claudius

> Inventaire des fonctionnalités **livrées et fonctionnelles**. À mettre à jour à
> chaque feature terminée.
> Le WIP non terminé est dans `STATE.md`, le reste-à-faire dans `BACKLOG.md`.

## Boucle de jeu

- **Joueur** — déplacement (WASD), sprint, saut, stamina. `PlayerControllerCC`.
- **Caméra** — suivi orthographique du joueur, zoom molette (2-15). `CameraFollow`.
- **Footsteps** — sons + particules selon la surface. `FootstepSystem`.
- **Compagnon** — suit le joueur, wander à l'arrêt, presets animaux. `CompanionController`.
- **Corps du joueur** *(2026-12-13, à valider en jeu)* — corps GanzSe à tenue fixe, idle droit,
  torche tenue en main par IK (`TorchHoldIK`). Outils : *Tools/Claudius/Characters*.
- **Marche accroupie** *(2026-12-13, à valider en jeu)* — en mode furtif (C) le joueur s'accroupit :
  états `CrouchIdle`/`CrouchWalk` (clips générés en muscles humanoïdes, *Build Crouch Clips* +
  *Player - Crouch States*), capsule abaissée, cadrage caméra abaissé puis restauré à l'identique,
  pas de relevé sous un plafond bas, torche suivie. `PlayerCrouch`.

- **Poids de l'inventaire** *(2026-12-15, à valider en jeu)* — chaque objet pèse (`InventoryWeight`),
  sac 20 kg, 45 kg avec la hotte. Au-delà de 100 % : surchargé (marche −25 %, pas de sprint,
  endurance plus lente) ; au-delà de 130 % : plus de cueillette ni d'achat, ce qu'on reçoit est posé
  au sol. Barre de poids dans l'inventaire, carte « Surchargé / Trop lourd » au HUD, « Sac n % » en
  boutique. Spec : `specs/SPEC_survie.md` §1.13.
- **Objets posés au sol** *(2026-12-15, à valider en jeu)* — bouton « Poser au sol » de la fiche
  d'inventaire (ni objet de quête ni équipement) ; on reprend l'objet en marchant dessus. Sauvegardés
  côté monde (`GroundItem`) ; un objet ordinaire disparaît après 7 jours de jeu, un objet de quête jamais.
- **Correctifs F7 du 15 déc. soir** *(à valider en jeu)* — canne en main portée relevée, sans fil
  pendant ; rappel de la canne et « Boire » sur deux lignes ; arc en vue subjective visant au réticule
  (flèche encochée alignée) ; couteau en main pendant le dépeçage ; « Griller » assis au feu ne fait
  plus lever (f7_lot4). En vue subjective, viser une souche, une place du banc-bûche ou une chaise
  propose « S'asseoir » jusqu'à 2,6 m (la cible est le corps du siège), dans tous les hameaux (seat_stump).

## PNJ & Dialogue

- **PNJ** — nom / rôle / description, détection de proximité, nom affiché en billboard.
- **Corps des PNJ** *(2026-12-13, à valider en jeu)* — personnages modulaires GanzSe à la
  place des cubes, tirés d'une graine sur le nom (même apparence après save/load), taille variée
  (x1.04 global), semelles recalées au sol, pieds plantés à l'arrêt. `NPCAppearance`,
  `ModularCharacterAssembler`, `NPCAnimator`, `FootPlantIK`.
- **Vie des PNJ** *(2026-12-13, à valider en jeu)* — `NPCRoutine` : repos, flânerie, visites
  de la zone, discussions à deux, nuit au foyer (21 h - 6 h), salut au joueur ; allure de marche ;
  évitement par antennes + abandon d'une destination bloquée. Noms discrets (fondu > 10 m,
  empilés s'ils se chevauchent), « [E] Parler » sur le seul PNJ ciblé (`NPCInteractionFocus`).
- **Réserves de hameau** *(2026-12-14, à valider en jeu, ADR 0002)* — `HamletStores` : vivres, bois,
  peaux, herbes par hameau, remplies par les corvées (`ChoreYield`) et le bois mort. Le feu brûle du bois :
  sans bois, pas de veillée. Tas de bois et paniers en 3 états visibles. Sauvegardé. Console `hameaux`.
- **Besoins des PNJ** *(2026-12-14, à valider en jeu)* — `NPCNeeds` (faim, soif, fatigue, profil fixe) :
  petit-déjeuner, casse-croûte si faim, souper au feu, eau à la rive, « affaibli » si la réserve est vide
  (jamais de mort). Maisons attribuées dès l'apparition et sauvegardées. Hameaux en manque ravitaillés au
  Marché (`HamletTrade`), cueillette de secours. Console `besoins`.
- **Vécu des PNJ** *(2026-12-14, à valider en jeu)* — journal du jour (`NPC/Life`), faits qui circulent
  de PNJ en PNJ (2 relais au plus), bloc « vécu » plafonné à 90 tokens dans le prompt (sa journée, son
  état, les manques du hameau, ce qu'il voit du joueur). Faune connue limitée au voisinage. Quêtes issues
  des vrais manques, rendues dans la réserve ; une portion offerte par jour (`[GIVE]`).
- **Chasseurs** *(2026-12-14, à valider en jeu)* — `HunterRoster` et `HamletHunts` : départ à l'aube
  si vivres < 60 %, lance en main, absence de 2 à 4 h, gibier réellement prélevé (plancher par territoire,
  jamais de brachiosaure), viande et peaux en réserve, nouvelle qui circule. Console `chasse`.
- **Overlay debug PNJ** *(2026-12-14)* — Tab (éditeur, build de dev ou mode debug) : humeur
  (`NPCMoodLabel`), action, motif, dernière ligne du journal, barres de besoins ; réserves au-dessus des feux.
- **Dialogue IA** — 100 % généré par OpenAI, aucune ligne pré-écrite. Contextuel
  (détecte les quêtes en cours, les livraisons). Touche Entrée pour envoyer.

## Quêtes

- **Génération** — quêtes créées par l'IA via tokens `[QUEST:...]`.
- **Types fonctionnels** — FETCH (collecte), DELIVERY (livraison), EXPLORE
  (présence en zone), TALK (parler à un PNJ). INTERACT / ESCORT partiels.
- **Suivi** — `QuestJournal` (quête suivie automatiquement), annulation possible.
- **Journal des quêtes** — panneau UI listant les quêtes actives / terminées.
- **Marqueurs** — flèches directionnelles vers les objectifs.
- **Quêtes OBSERVE** *(2026-12-13, à valider en jeu)* — `[QUEST:OBSERVE:espèce:zone|wilderness[:comportement]]` :
  observer une espèce (éventuellement dans une zone, en train de chasser / boire...). Génériques
  (espèces présentes dans l'écosystème seulement), complétées par le carnet de faune, rendues au
  donneur, 70 crédits. `ObserveQuestRules`.

## Économie & équipement

- **Crédits** — gagnés au turn-in de quête (`QuestRewardScale`), affichés en permanence en
  haut à droite (`CreditsHUD` : montant qui défile, « +N » / « -N » cumulés).
- **Équipement fonctionnel** (`Scripts/Economy/`) — 6 objets vendus dans les boutiques IA,
  placés par code selon le rôle du PNJ (`EquipmentStock`, prix ±10 %) : jumelles (G, zoom x3),
  lanterne à plasma (torche x1.7 portée), combinaison étanche (nage), scanner de faune (N,
  nom + distance + événement `FaunaScanner.OnCreatureScanned`), module d'endurance (+50 %),
  pelle de fouille (pour la future chasse aux fossiles). Sauvegardé (`equipmentData`).
  Console : `give equip <id|all>`.

- **Boutiques nourries par la production** *(2026-12-14, à valider en jeu)* — `ShopStock` : rayons
  réassortis depuis la réserve du hameau (plancher de 2 jours de repas), prix selon la rareté (×0,8 à ×1,6).
  Onglet « Vendre » : viande, peaux, trophées, bois, herbes, au prix d'une table de valeurs (`ShopGoods`),
  sans revente des articles de boutique. Les marchands itinérants rééquilibrent les hameaux. Une quête de
  viande accepte le gibier chassé. Console `boutique`.

## Interface

- **Navigation unifiée** — `UnifiedUIManager` : pile de panels, gestion ESC, layers.
- **Menu principal** — scène dédiée + transitions (`MainMenuUI`, `SceneNavigationManager`).
- **Menu pause** (19 déc., lot menu_pause, PauseMenuColumn sur la même base MenuColumn que le menu principal) — le jeu reste visible
  derrière un voile sombre depuis la gauche ; logo aligné sur la colonne (Reprendre, Sauvegarder / Charger, Options, Se débloquer,
  Revenir au point de départ, Menu principal, Quitter) ; raccourcis C / O / U / R / Q affichés au clavier, masqués à la manette ;
  aide en bas à gauche, version en bas à droite ; tient de 4:3 à 32:9 (MenuReferenceFrame). En multi : code ou adresse, nombre de
  joueurs, « la partie continue pendant la pause ».
- **Inventaire** — fenêtre d'inventaire avec items de quête.
- **Notifications** — toasts empilés, accent coloré par catégorie (zone, quête, crédits...).
- **Thème UI** — `UITheme` (ScriptableObject `Resources/UI/UITheme`) : palette, police,
  tailles, boutons, durées ; appliqué à la boutique, aux toasts, au HUD crédits, à la fenêtre F7.
- **Carnet de faune** *(2026-12-13, à valider en jeu)* — touche K. Observer une créature
  quelques secondes (proche, dans le cadre, idéalement sans être repéré ; jumelles et scanner
  aident) ajoute une esquisse encre + aquarelle rendue à la volée, avec taille, comportements,
  lieux, heure, nombre d'observations. Polices manuscrites Adelia / Aquiline Two, esquisses de
  secours cuites par espèce, sauvegardé avec la partie. `Scripts/Fauna/Notebook/`, console `fauna`.
  Une observation ne démarre que si elle apporte du nouveau (espèce, comportement, lieu,
  meilleure esquisse, quête OBSERVE) — sinon « déjà noté dans le carnet » ; il faut voir
  réellement l'animal (le feuillage dense cache, `FoliageOcclusion`). Prime unique : +15 cr
  par espèce découverte, +5 cr par nouveau comportement (`QuestRewardScale`).
- **Pistage** *(2026-12-13, à valider en jeu)* — les empreintes des dinosaures restent ~5 min
  (pâlissent lentement, s'effacent sur les 2 dernières minutes) ; pool global 1500, culling à
  110 m, recyclage des plus anciennes. En mode chasse (C), les traces proches luisent à la couleur
  proie / prédateur, les fraîches plus vives ; aux jumelles, viser une trace affiche
  « Traces : espèce — fraîches / récentes / anciennes ». `FootprintPool`, `StealthMode`.
- **Déplacements motivés de la faune** *(2026-12-13, à valider en jeu)* — chaque trajet a une
  raison : boire (point d'eau / rive, jamais d'eau profonde), brouter ailleurs, chasser,
  suivre / rejoindre la harde, patrouiller (prédateurs), revenir après une fuite, s'abriter sous
  un arbre la nuit. Lignes droites + antennes, aucun pathfinding. `CreatureTrips`.
- **Journal de bord** — panneau narratif : les événements de jeu (quêtes, zones,
  rencontres PNJ) sont transformés en récit immersif par l'IA. Save/load inclus.

- **Panneaux à taille unique** (18 déc.) — Inventaire, Fabriquer, Carnet, Missions, Journal et
  Carte partagent une même fenêtre centrée de 1120 × 700 (`GamePanelFrame`) : la barre d'onglets
  et le HUD de statut ne bougent plus d'un onglet à l'autre. La carte n'est plus plein écran.

- **Manette Xbox** (18 déc., partie 1) — couche d'entrée unique `GameInput` (clavier inchangé), axes
  installés par `Tools/Claudius/Input/Manette - installer les axes`. Stick gauche : déplacement (clic = sprint) ;
  stick droit : vue (clic bref accroupi, maintenu vue subjective) ; A sauter ; B action (comme E) ; X gourde ;
  Y torche (maintenu : observer) ; RT frapper/tirer ; LT ralentit la vue ; LB/RB arme ; Start carte ; Back pause ;
  croix haut/droite/bas/gauche = Inventaire/Fabriquer/Missions/Carnet. Back maintenu + A temps, + B boutique,
  + X marcher, + Y rapport de bug, + LB journal, + RB identifier, + Start sauvegarde rapide. Menus : stick gauche,
  A valider, B fermer, LB/RB onglets ; dialogue : 10 réponses toutes faites à la croix. Réglages sensibilité et
  zone morte dans Options > Jeu ; tableau dans Options > Contrôles.

## Systèmes

- **Sauvegarde / chargement** — 4 slots, JSON. Restaure joueur, compagnon, quêtes
  (avec positions des objets), PNJ, inventaire, audio, zoom caméra.
- **Audio** — musique par zone (crossfade), SFX 3D poolés, zones d'ambiance,
  volume fonction du zoom caméra.
- **Debug** — `GlobalDebugManager` (flags par système), `HierarchyDebugger`.
- **Abstraction IA** — `IAIProvider` : le moteur d'IA (OpenAI cloud, mock de
  test, futur LLM local) est interchangeable via `AIService.Provider`, sans
  toucher au code de jeu.
- **Scène vitrine des assets** — *Tools/Claudius/Docs/Construire la scène vitrine* régénère
  `Assets/Scenes/AssetShowcase.unity` (non versionnée) : tous les prefabs rangés en allées par
  thème, étiquette nom + pack + drapeau rose si matériau non URP, tableau des icônes d'objets,
  panneau « absent sur cette machine » pour un pack manquant. Rangement en données
  (`Assets/Settings/Docs/AssetShowcaseRules.asset`) ; un avertissement console et l'entrée
  « Scène vitrine (à reconstruire) » signalent tout prefab ajouté ou retiré.
- **Éditer les props (données)** *(2026-12-15, à valider par l'utilisateur)* —
  *Tools/Claudius/Éditeur de props...* (Ctrl+Maj+E ; aussi Window/Claudius/Éditeur de props et bouton « Éditeur de props » dans la Scene view) : ouvre une zone ronde des props instanciés
  (hameaux : potagers, séchoirs, champignons... ; sentiers : bâtons, pierres, saynètes) en vrais
  prefabs temporaires dans une scène à part, à retoucher avec les outils normaux, palette et
  « Poser au sol ». Valider écrit une couche « à la main » (`handRegions` / `handProps` du
  `PathPropSet`) que *Hamlet dressing* et *Dress Paths* réappliquent après chaque passage ;
  copie de sauvegarde dans `Library/ClaudiusDev/PropEditBackups/` et Ctrl+Z. Annuler ne change
  rien. Guide : `reference/GUIDE_editer_les_props.md`.

- **Pause unique `GamePause`** (18 déc., multi étape 0) — Request/Release par demandeur, override d'échelle pour le
  saut de temps, remise à zéro aux changements de scène, `WorldPauseBlocked` pour le futur multi : seul écrivain
  de `Time.timeScale`. Corrige 4 gels oubliés (console dev, F7, boutique sur dialogue, fin de saut de temps).

- **Registre des joueurs `PlayerRegistry`** (18 déc., multi étape 0) — `Local`, `All`, `Nearest(pos)`, `GetWithin` ;
  remplace 84 recherches globales du joueur dans 64 fichiers (systèmes du monde sur le joueur le plus proche).

- **Sauvegarde monde / personnages** (18 déc., multi étape 0) — format 2 : un monde partagé + une liste de
  personnages (`SaveFileFormat`), anciennes sauvegardes converties en mémoire. Mention « Multijoueur · N joueurs ·
  hôte : X » dans Sauvegarder / Charger (rien en solo). Menu de vérification en lecture seule.

- **Multijoueur, étape 1** (18 déc.) — menu « Multijoueur » : nom, héberger en ligne (code de partie, Relay + Lobby)
  ou en réseau local (IP), nouvelle partie ou sauvegarde de l'hôte, rejoindre par code / IP, salle d'attente
  (prêt / lancer), 2 à 4 joueurs qui se voient marcher avec leur nom (avatars « marionnette », ADR 0007). Le monde
  n'est pas encore partagé.

- **Multi, étape 0.3 : état du joueur sans singleton** (18 déc.) — survie, sac, équipement, bourse et arme vivent sur
  le joueur ; accès `PlayerRegistry.LocalX` ou `PlayerIdentity.XOf(qui)` (371 sites, 85 fichiers).
- **Multi : un seul temps** (18 déc.) — l'heure et la météo de l'hôte font foi, le client les suit sans à-coup.
  Dormir / passer le temps à plusieurs : vote « X veut dormir — [H] rejoindre / refuser » (30 s, sans refus =
  rejoindre), refus automatique si un joueur est en danger, besoins rattrapés selon le couchage de chacun.
- **Multi : journal de quêtes de groupe** (18 déc., ADR 0008) — tenu par l'hôte et répliqué ; accepter / progresser /
  rendre / abandonner par requête ; notices aux autres ; crédits au joueur qui rend ; suivi local.

- **Multi : à terre en coop** (18 déc.) — à 0 PV en session : 60 s au sol (pose, HUD, compte à rebours visible des
  autres) ; un coéquipier relève en maintenant E 4 s (requête validée par l'hôte) → 30 PV sans perte ; sinon, abandon
  (Entrée maintenue) ou tous à terre → lieu de repos 50 PV, sac de mort, sans saut de temps. Solo inchangé.

- **Multi, étape 0.4 : commandes de monde** (18 déc.) — acheter, vendre, donner, dépecer, cueillir, ramasser/poser,
  cuire, ranimer un feu, fabriquer, dons des PNJ, panser, déposer du bois, pêcher : chacune passe par une requête
  `TryXxx(PlayerIdentity who, …)` qui valide puis applique ; retour au joueur par `RequestFeedback`.

- **Multi : dialogue IA chez l'hôte** (2026-12-18, lot mp_dialogue) — prompt et appels construits par l'hôte, réponse + missions + boutique renvoyées au client ; un joueur par PNJ (« X parle déjà avec Y », attente auto) ; mémoire « qui a dit quoi » côté monde ; relais IA de tous les appels d'un client. ADR 0009.
- **Filet anti-chute** (2026-12-18) — un joueur passé sous le terrain (ou dans le vide) est remis sur le sol aussitôt (`PlayerUnstuck`) ; un client n'arrive près de l'hôte que si l'hôte est posé au sol.

- **Créateur de personnage** (2026-12-18, lot mp_perso) — écran « Créer votre personnage » dans le menu principal avant chaque nouvelle partie solo (pré-rempli) et avant le multijoueur s'il n'y a aucun personnage (+ bouton « Personnage ») : nom, visage, cheveux, barbe, tenue, casque facultatif, aléatoire, aperçu 3D tournant, manette. Apparence sauvée côté personnage, visible des autres joueurs sur l'avatar réseau, nom et allure donnés aux PNJ. ADR 0010.

- **Multi : avatars fidèles** (2026-12-18, lot mp_anim) — état d'Animator générique (tous les paramètres, poids et état de chaque calque, actions rejouées) lissé chez les autres ; attaques, tirs, à genoux, coup reçu, assis, saut visibles ; arme, outil, objet de pêche, torche allumée et objets dans le dos affichés sur l'avatar avec le code du joueur.
- **Multi : PNJ partagés** (2026-12-18, lot mp_pnj) — l'hôte seul crée la population ; les clients reçoivent chaque PNJ (nom, rôle, corps, maison, catalogue) et le voient marcher, travailler, s'asseoir, rentrer en même temps que l'hôte (interpolé, fréquence selon la distance), arrivée en cours de partie comprise ; un PNJ à qui parle un client s'arrête et se tourne vers lui chez l'hôte. Pilote commun `NetPuppets` (prévu pour la faune). ADR 0011.

- **Multi : faune partagée** (2026-12-18, lot mp_faune) — l'hôte seul fait vivre la faune (sauvage, enclos, raideurs), apparition autour de chaque joueur ; chez les clients, copies animées (vivant/mort, attaque, coup reçu). La faune voit les clients (fuite, charge, morsure appliquée chez le client) ; les coups d'un client passent par l'hôte (distance ≤ 150 m, dégâts plafonnés, brachiosaure immunisé). ADR 0012.

- **Multi : conversations visibles et écoute** (2026-12-18, lot mp_dialogue2) — « en conversation avec … » sous le nom d'un autre joueur et sous celui du PNJ occupé ; E sur un PNJ occupé = écouter la conversation en cours en direct (8 dernières répliques, missions en texte, saisie désactivée), puis bascule automatique vers son propre dialogue. Tableau des conversations tenu par l'hôte (`NetTalkBoard`), aucun appel IA en plus.
- **Multi : les autres joueurs sur les cartes** (2026-12-18, lot mp_carte_joueurs) — flèche orientée par joueur sur la minicarte (au bord quand il est hors du champ) et sur la carte M (avec son nom) ; couleur stable et identique partout (rouge, vert, bleu, violet). Étiquettes des joueurs au style des noms de PNJ (`NetworkAvatarNameTag`).
- **Multi : ce que portent les PNJ** (2026-12-18, lot mp_pnj_outils) — chez le client, chaque PNJ montre la même chose que chez l'hôte : lanterne, lance du garde, outil en main ou rangé à la ceinture / dans le dos, arc ou canne dans le dos ; les outils du monde pris, reposés ou lâchés au sol sont les mêmes partout. État de 10 octets par PNJ envoyé à chaque changement (`NetNpcGear`, `WorldTools.Net`).
- **Multi : affichage partagé** (2026-12-18, lot mp_visuel) — bulles des PNJ et des joueurs relayées par l'hôte, gestes des PNJ (corvées, artisans, outils, guetteur, coup de lance), bouchon et ligne de pêche, pas et corps non traversable des coéquipiers, sang d'une blessure, toasts / cris / casserole des raids, éclairs synchronisés, sac de mort visible par tous.
- **Multi : le monde autour de chaque joueur** (2026-12-18, lot mp_ancres) — arbres, décors de chemin et oiseaux autour de chaque joueur, vols d'oiseaux partagés ; posture, siège, arme en main, furtivité, réapparition, campement et hameçon portés par chaque joueur (plus de singletons).
- **Multi : actions du client exécutées par l'hôte** (2026-12-18, lot mp_requetes_1, ADR 0014) — canal générique client → hôte (`WorldRequests`) : boutique (achat, vente, don au hameau), cadeaux et portions des PNJ, bandage d'un PNJ, redevance d'atelier, fagot sur un feu de hameau, réputation ; réserves, rayons, cargaisons, caisses, réputation et blessés partagés (`NetWorldEconomy`). Le personnage du client reste chez lui : il met de côté ce qu'il donne, l'hôte valide le monde.
- **Multi : monde partagé, suite** (2026-12-18, lot mp_requetes_2, ADR 0014, à tester) — cueillette, pêche, dépeçage, objets au sol, flèches et lances, notes, bûcheronnage, travail et emprunt d'outils d'un client exécutés par l'hôte ; nœuds vidés, stocks de poisson, objets au sol, projectiles au repos, notes, feux de camp des joueurs (partagés, rallumables par tous, 6 max) et bûcheronnage (arbres abattus par les PNJ compris) identiques sur toutes les machines (`NetWorldObjects`, `LumberWorld.Net`).
- **Menu principal refait** (2026-12-19, lot menu_principal, à tester) — colonne de boutons à gauche dans le style de la nouvelle UI (sélection verte + barre jaune, survol = sélection), logo aligné sur la colonne, voile en dégradé, image titre dégagée à droite ; tient du 4:3 au 32:9 ; « v0.1.0 · WarpZone » en bas à droite, aide clavier/manette en bas à gauche ; « Continuer » seulement s'il y a une sauvegarde ; raccourcis O / Q. Options › IA : ligne « Installés » (un bouton par modèle Ollama installé).
- **Habillage pour la diffusion** (2026-12-19, lot prep_build + images de l'utilisateur, à tester) — icône du jeu (exe, barre des tâches), image titre en plein écran sans déformation au menu et au chargement (`CoverImage`, `MenuBackdrop`), nouveau logo en haut du menu et sur le chargement, écran Crédits défilant (source `reference/CREDITS.md`, menu Tools/Claudius/Build/Générer les crédits, alerte au build si pas à jour), script de zip `package.ps1` + LISEZMOI joueurs (scratchpad prep_build).
- **Clé OpenAI fournie par le joueur, choix du moteur IA** (2026-12-19, lot cle_hote, à tester) — Options › Intelligence artificielle : moteur En ligne (OpenAI) / Local (Ollama) sans relancer ; clé masquée, Enregistrer / Tester / Effacer, lien vers la page des clés ; Ollama : modèle, adresse, test « répond / modèle installé ». Clé stockée sur la machine (PlayerPrefs), jamais dans une sauvegarde ; APIConfig.cs réservé à l'éditeur (`#if UNITY_EDITOR`), plus aucune clé dans le build. Moteur local : en début de partie (solo / hôte), Ollama est testé une fois (comme « Tester ») ; s'il ne répond pas ou si le modèle manque, carte d'avertissement avec le message exact et accès aux Options. Sans clé : avertissement en début de partie (solo / hôte), PNJ en phrases de repli, aucune boucle d'erreurs ; un joueur qui rejoint n'a besoin d'aucune clé. Menus : Tools/Claudius/Build/Vérifier l'absence de clé dans le build, Retirer les clés des assets ; Tools/Claudius/IA/Simuler un joueur sans clé.
- **Modifier son personnage en jeu** (2026-12-19, lot perso_options, à tester) — Options › Personnage ouvre l'éditeur (le créateur du menu) sur l'apparence actuelle : corps, visage, coiffure, tenue, teinte ; appliqué tout de suite (`CharacterLookRequests.TryChangeLook`), vu des autres joueurs (avatar réseau), enregistré avec la partie et pour les prochaines parties ; nom modifiable en solo seulement ; pas de pause en multi. Au menu principal, le même bouton règle le personnage des prochaines parties.
- **Sonde de rendu** (2026-12-19, outil de dev) — chaque F7 contient une section « Rendu (sonde) » : matériau / shader sous le centre de l'écran, couches de terrain et poids au point, soleil, ambiance, brouillard, bloom. Console `sonde` ou touche **F6** (au moment où le défaut est visible) : une capture par système coupé (post-traitement, bloom, brouillard, eau, particules, soleil, végétation du terrain, décalques, terrain en shader URP standard, sans terrain), luminosité et part de blanc comparées à la référence, planche et rapport dans `.claude-docs/bugs/SONDE-*/` (`RenderProbe`).
- **PNJ qui restent dans leur rôle** (2026-12-19, à tester) — une réplique où le PNJ parle comme une IA, nomme son modèle ou récite ses consignes est remplacée par une phrase en personnage (`CharacterBreakGuard`, plus une ligne dans le prompt) ; un « Joueur : » / « Nom : » en tête de réplique est retiré ; Ollama joint par 127.0.0.1 (plus rapide que localhost). Variante Ollama `claudius-mistral` (mistral-small3.2:24b en contexte 8k) pour les grosses cartes graphiques.
- **Multi : déplacements lissés chez le client** (2026-12-18, lot mp_lissage, à tester) — PNJ, faune et autres joueurs se déplacent sans à-coups : positions horodatées par l'hôte, affichage avec un léger retard, pas de glisse des pieds, pas de faux sauts ; mesure de la gigue en debug (`DebugSystem.Network`).
- **Multi : dialogue et quêtes d'un client** (2026-12-18, lot mp_requetes_3, à tester) — un client peut se faire conduire par un PNJ (« suivez-moi », « asseyons-nous ») : le PNJ de l'hôte le guide, s'assoit avec lui et la conversation reprend au siège ; les PNJ connaissent le nom, la tenue et le genre d'un client ; les objets de quête (à ramasser, lieux, trésors, pierres) sont les mêmes pour tout le groupe, ramassés une seule fois (`NetQuestObjects`, `NetNpcHosting`).
- **Multi : apparence des PNJ décidée par l'hôte** (2026-12-18, lot mp_pnj_tenue) — code compact (graine, genre, garde) joint à la fiche de chaque PNJ, envoyé à la création, à chaque changement et aux arrivants ; la copie chez le client est habillée par le même code qu'en solo, et refaite si elle diffère.
- **Personnage femme** (2026-12-18, lot perso_femme) — choix Homme / Femme dans le créateur : forme féminine par blend shape sur le même squelette (les tenues suivent), 2 coiffures longues (aux épaules, tresse), pas de barbe ; PNJ femmes d'après le prénom ou la description ; genre connu de l'IA (prompts des PNJ, bavardages, description du joueur). Menu Tools/Claudius/Characters/Corps féminin - Construire (et retour au prefab du pack).
- **Dialogue : fermeture et défilement** (2026-12-18, lot mp_dialogue3) — le dialogue se ferme seul quand le PNJ et le joueur s'éloignent (8 m) ; le texte défile tout seul ; en multi, reprise d'une conversation par celui qui écoutait, avec son propre accueil ; PNJ arrêté pour tout joueur qui lui parle ; écoute avec tout l'historique.

## Rendu

- **Pipeline** — URP 17.3, espace colorimétrique linéaire, caméra orthographique.
  Le Render Pipeline Asset du projet (`Assets/Settings/`) est l'actif — pas
  celui d'un pack tiers.
- **Post-traitement** — Volume par défaut : Tonemapping **ACES** en mode de
  grading **HDR**, contraste léger, Split Toning (ombres froides / hautes
  lumières chaudes), vignette. **SSAO** actif (Renderer Feature).
- **Éclairage** — soleil directionnel franc, ombres douces lisibles, ambiant
  skybox, lightmap baké (Mixed / Shadowmask). Rendu contrasté et atmosphérique.
