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
- **Menu pause** — Reprendre / Respawn / Save-Load / Options / Quitter.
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
  *Tools/Claudius/World/Éditer les props (données)...* : ouvre une zone ronde des props instanciés
  (hameaux : potagers, séchoirs, champignons... ; sentiers : bâtons, pierres, saynètes) en vrais
  prefabs temporaires dans une scène à part, à retoucher avec les outils normaux, palette et
  « Poser au sol ». Valider écrit une couche « à la main » (`handRegions` / `handProps` du
  `PathPropSet`) que *Hamlet dressing* et *Dress Paths* réappliquent après chaque passage ;
  copie de sauvegarde dans `Library/ClaudiusDev/PropEditBackups/` et Ctrl+Z. Annuler ne change
  rien. Guide : `reference/GUIDE_editer_les_props.md`.

## Rendu

- **Pipeline** — URP 17.3, espace colorimétrique linéaire, caméra orthographique.
  Le Render Pipeline Asset du projet (`Assets/Settings/`) est l'actif — pas
  celui d'un pack tiers.
- **Post-traitement** — Volume par défaut : Tonemapping **ACES** en mode de
  grading **HDR**, contraste léger, Split Toning (ombres froides / hautes
  lumières chaudes), vignette. **SSAO** actif (Renderer Feature).
- **Éclairage** — soleil directionnel franc, ombres douces lisibles, ambiant
  skybox, lightmap baké (Mixed / Shadowmask). Rendu contrasté et atmosphérique.
