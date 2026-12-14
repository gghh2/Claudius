# BUGS — Claudius

> Bugs signalés en jeu. **F7** en Play (éditeur ou build) : capture d'écran +
> contexte technique (position, zone, objets visés et proches, arbres du terrain,
> console) écrits dans `bugs/BUG-AAAAMMJJ-HHMMSS.{png,md}`, et une ligne ajoutée
> sous « À corriger ».
>
> Workflow : l'utilisateur dit « corrige les bugs » ; Claude traite chaque entrée
> de « À corriger » (lire le .md et la capture), corrige, puis déplace l'entrée
> dans « Corrigés » en cochant `[x]`, avec la date et une note sur le correctif.
> Les captures PNG ne sont pas versionnées (`.gitignore`), les .md le sont.

## À corriger

- [ ] BUG-20261214-171711 — Moi — Clairière des fougères (-651.5, 83.6, -718.8) → bugs/BUG-20261214-171711.md
- [ ] BUG-20261214-171849 — moi — Clairière des fougères (-666.1, 87.2, -563.0) → bugs/BUG-20261214-171849.md
- [ ] BUG-20261214-194540 — Je me susi bloqué, il faut une touche / option se débloquer, je vais respawn dui coup — Cascade des rapides (-478.0, 43.0, -224.2) → bugs/BUG-20261214-194540.md
- [ ] BUG-20261214-194636 — ça confond S'assoir et Parler au PNJ — La Forge (36.8, 3.8, -161.3) → bugs/BUG-20261214-194636.md
- [ ] BUG-20261214-194722 — Je susi assis, je veux parler au PNJ, il se relève, il aurait pu rester assis ! — La Forge (36.8, 3.8, -161.3) → bugs/BUG-20261214-194722.md




## Corrigés

- [x] BUG-20261214-144738 — Quand tu regarde la cartes il y a tout de même un manque de POI, assets,props sur les chemin. Chaque POI/props doit raconter une histoire il doit y avoir une raison de pourquoi il est là, comment il est arrivé là. Tu peux réutiliser x fois la même histoire pour un props/asset à plusiuerus endroit — Clairière des fougères (-648.1, 84.0, -731.5) → bugs/BUG-20261214-144738.md
  — **Corrigé (à valider en jeu)**, 2026-12-14. 13 saynètes de bord de chemin, chacune avec son histoire (`PathVignetteSet`, posées par Dress Paths dans `PathProps.asset`, rendu instancié) : charrette brisée, cairn aux embranchements, cache de chasseur, tombe de colon, campement abandonné, carcasse rongée par les raptors, passerelle faite de demi-troncs et d'une porte de la navette, borne de hameau, fragments d'épave traînés, abri de pluie, offrande aux plantes lumineuses, abattage interrompu, passage d'un grand herbivore. 65 saynètes et 421 props sur le réseau ; l'herbe et les fougères sont dégagées sous chacune. Les pièces solides ont un collider près du joueur (testé en Play : arrêté par la charrette, pas de pic de temps de trame). Notes de lore, mentions PNJ et points sur la carte : 2e lot (BACKLOG chemins 11).
- [x] BUG-20261214-144543 — sauf erreur de ma part, je ne vois plus d'oiseau — Clairière des fougères (-672.1, 104.3, -623.3) → bugs/BUG-20261214-144543.md
  — **Corrigé (à valider en jeu)**, 2026-12-14. Pas une régression du lot faune : les oiseaux (`FlyerManager`) n'ont aucun lien avec l'écosystème ni avec son plafond de 60, et leur affichage marche (vol rendu au hub). Cause : quand le joueur s'éloigne de son point de départ, un seul vol était déplacé toutes les 15 s, seulement s'il était à plus de 1 250 m, et posé au-delà des 550 m d'affichage ; à la Clairière des fougères, le vol le plus proche restait à 650-720 m. Correctif : tant qu'une espèce a moins de 2 vols à moins de 250 m, un vol hors de vue est ramené à 65-190 m, de préférence derrière la caméra. Testé en Play : à la Clairière, un vol à 90 m apparaît en 15 s (capture).
- [x] BUG-20261214-144408 — Je suis allé à l'endroit de la quête mais il n'y a ien à faire :( — Clairière des fougères (-767.5, 103.2, -609.0) → bugs/BUG-20261214-144408.md
  — **Corrigé (testé en Play éditeur)**, 2026-12-14. Quête TREASURE. Cause : à chaque chargement,
  `CreateTreasureQuest` tirait une **nouvelle zone au hasard** (cible du HUD, de la boussole et de la carte) puis la
  restauration remettait le lieu de fouille à sa position sauvegardée, ailleurs → rien à la cible. Corrigé :
  la zone sauvegardée est réutilisée (repli au hasard si elle n'a pas de point d'apparition), et à la
  restauration la zone cible est recalée sur le lieu de fouille (`AnchorTreasureZoneOnDigSpot`) — répare aussi
  les sauvegardes existantes. Titre « …:valee des ossements » : le token TREASURE s'arrête désormais au premier
  deux-points. Doublons : `QuestEquivalence` refuse un trésor au même objet qu'une quête active, quel que soit
  le donneur (tolère fautes, accents, pluriel). Prompt d'analyse (règle TREASURE) ajusté par l'orchestrateur.
  Test : `save_2` de l'utilisateur chargé en lecture → les 3 trésors pointent la zone de leur lieu de fouille ;
  doublon « Reliques_mystique » refusé ; nouveau trésor sauvegardé puis rechargé : même zone, même lieu.
  Les anciens titres restent figés dans la sauvegarde ; « reliques » / « relicues mystiques » est un doublon à
  annuler à la main dans le journal.
- [x] BUG-20261214-141042 — Je pense qu'il pourrait y avoir plus de dinosaure — Ancien Obelisque (48.2, 4.2, -121.6) → bugs/BUG-20261214-141042.md
  — **Corrigé (à valider en jeu)**, 2026-12-14. Faune plus dense (`EcosystemConfig`) : 30 territoires de lapins au lieu de 16, une partie près des villages et la plupart au bord de l'eau ; 6 troupeaux de brachiosaures au lieu de 3, dont 3 à 150-250 m d'un village (l'un se voit depuis l'Herboristerie, de l'autre côté de l'étang). Le brachio est invulnérable (flag de profil, retiré des proies). Jusqu'à 60 animaux affichés au lieu de 50. Une ancienne sauvegarde reçoit au chargement les territoires qui lui manquent. Les prédateurs restent rares (inchangés). En Play : 52 animaux affichés près du hub, coût d'environ 0,7 ms de CPU. Herbivore moyen proposé dans BACKLOG.
- [x] BUG-20261214-140845 — Il faur vraiement que les interraction s'affiche quand on regarde, comme ici , regarder l'eau — Maison du Charpentier (-9.4, 0.9, -60.3) → bugs/BUG-20261214-140845.md
  — **Corrigé (à valider en jeu)**, 2026-12-14. `InteractionAim` vise aussi la surface de l'eau sous le réticule (vue subjective, portée 4 m, profondeur minimale, rien de solide devant) : « Boire (E) » s'affiche en regardant l'eau depuis la berge et disparaît quand on se détourne. En vue à la 3e personne, la proximité reste, mais l'invite de l'eau, de la chasse, du siège près du feu et des objets de quête n'apparaît que si la caméra est tournée vers eux (`IsFacing`, cône de 70°). Testé en Play sur la berge de la Maison du Charpentier.
- [x] BUG-20261214-141445 — Je crosi que les items à trouver revienne après uen sauvegarde — La Maison du guérisseur (96.7, 3.8, -5.6) → bugs/BUG-20261214-141445.md
  — **Corrigé (testé en Play éditeur)**, 2026-12-14. L'objet était une note de lore (`LoreNote` « Lettre
  inachevée », id `note_medicale`). Deux causes : (1) `LoreLibrary` n'est pas dans la scène (créée au premier
  ramassage) → au lancement, `SaveGameManager` sautait la restauration des notes (`Instance == null`) ;
  (2) `LoreNote.Start` teste « déjà ramassée ? » avant que la sauvegarde soit appliquée, et rien ne retirait
  ensuite les notes posées. Correctif : `LoreLibrary.GetOrCreate()` (utilisé au ramassage et à la
  restauration), `LoreNote.DespawnIfAlreadyFound()` appelé par `LoreLibrary.LoadSaveData` sur les notes du
  monde. Test : note ramassée, sauvegarde, relance avec chargement au démarrage → la note n'est plus là.
  Limite connue (chargement rapide vers une sauvegarde plus ancienne) → BACKLOG.
- [x] BUG-20261214-122655 — Il faudrait que le personnage "court" par défaut, et que ce sioit le sprint qui consomme de l'endurance — La Maison du guérisseur (101.4, 3.9, -10.2) → bugs/BUG-20261214-122655.md
  — **Corrigé (à valider en jeu)**, 2026-12-14. Le joueur court par défaut à 4,5 m/s (Jog_Fwd_Loop, nouveau champ `runSpeed`). Seul le sprint (Maj, 6,5 m/s) consomme l'endurance et compte comme effort pour les besoins. W bascule entre marche (3 m/s) et course, et reste ignorée pendant la saisie. La discrétion repart de la marche. La page Contrôles est à jour, le curseur de débogage « Vitesse de course » ajouté, et le compagnon se cale sur la course. Pieds mesurés à 4,5 m/s : même écart d'environ 10 % que la marche et le sprint déjà validés.
- [x] BUG-20261214-122231 — On pourrait avoir tout de même un indicateur de là où est la que^te quand on la regarde de face, ou avoir une bousole en haut avec les ° et les marqueurs les plus proche + quêtes en cours ? — Ancien Obelisque (55.2, 5.2, -132.7) → bugs/BUG-20261214-122231.md
  — **Corrigé (à valider en jeu)**, 2026-12-14. Nouvelle barre de boussole en haut au centre (`CompassBar`, ajoutée par la minimap) : N / E / S / O, NE / SE / SO / NO, degrés tous les 15°, graduations tous les 5°, suit le regard de la caméra. Dessous : la quête suivie avec sa distance (flèche plaquée au bord quand elle est derrière), les autres quêtes atténuées, et les lieux découverts et hameaux à moins de 150 m en icônes pâles. Masquée dans les menus et les dialogues ; option Affichage > « Boussole ». Les toasts descendent sous la barre. Vérifié en Play : cible devant (336°, 156 m), cible derrière (flèche au bord, 428 m), journal, option. Elle complète la flèche verte des quêtes ; retirer celle du bord de l'écran reste à décider par l'utilisateur.
- [x] BUG-20261214-122318 — quand on écrtit un rapport de bug et qu'on fait entré, le perosnnage se baisse — Ancien Obelisque (52.7, 5.3, -132.8) → bugs/BUG-20261214-122318.md
  — **Corrigé (à valider en jeu)**, 2026-12-14. Garde de saisie commune (`UIInputUtils.IsTypingInInputField`) : champ actif, clavier capturé, ou focus perdu depuis moins de 2 images (l'Entrée qui envoie le champ le ferme avant que le jeu ne lise la touche). Ajoutée au déplacement, sprint, saut (`PlayerControllerCC`), à la touche C du mode furtif et à la torche. Vérifié en Play : champ actif puis désélectionné → furtif bloqué pendant la grâce, libre ensuite.
- [x] BUG-20261214-140003 — Quand on recharge une partie on a des 10aines de sons de notifs — La Maison du guérisseur (105.0, 4.8, -14.2) → bugs/BUG-20261214-140003.md
  — **Corrigé (à valider en jeu)**, 2026-12-14. `RestoreScope` : pendant l'application d'une sauvegarde (et 1,5 s après la reconstruction des quêtes), les toasts sont ignorés et le son de quête est muet ; « Partie chargée : … » / « Sauvegarde rapide chargée » est l'unique toast, affiché à la fin. Vérifié en Play : chargement de l'autosave → 0 toast pendant, 1 résumé après.
- [x] BUG-20261214-140120 — Quand je clic sur les cases de l'inventaire il y a un clignotement — La Maison du guérisseur (112.4, 4.3, -23.5) → bugs/BUG-20261214-140120.md
  — **Corrigé (à valider en jeu)**, 2026-12-14. Le clic reconstruisait toute la grille (régression du lot de la grille). Il ne met plus à jour que la teinte et le contour des cases et le détail ; une vraie reconstruction (Consommer…) retire les anciennes cases de la mise en page tout de suite. Vérifié en Play : mêmes cases avant / après clic.
- [x] BUG-20261214-122142 — Est ce que les PNJ on des routine de chasse, recolte , travail au champs, chasse ? — Maison (99.8, 10.9, -120.1) → bugs/BUG-20261214-122142.md
  — **Répondu / livré**, 2026-12-14. Corvées de jour posées (potagers, peaux, tas de bois, coupe en lisière, cueillette, outil en main). Chasse et récolte pour le garde-manger : survie P4/P5 (BACKLOG).

- [x] BUG-20261214-121155 — En FPS les objet à ramasser c'est compliqué au niveau des prompt, tout comme parler aux personnages — Temple (158.3, 11.7, -208.7) → bugs/BUG-20261214-121155.md
  — **Corrigé (à valider en jeu)**, 2026-12-14. En vue subjective, la cible est ce qui est sous le réticule (`InteractionAim` : 4 m, 0,3 m de tolérance, pas à travers un mur) : PNJ, objet de quête, note, siège au feu, flèche/carcasse/feu. Une seule ligne sous le réticule (« Parler à X (E) · Boutique (B) », « Ramasser : Y (E) »), E n'agit que sur cette cible ; les étiquettes flottantes « [E] … » sont masquées en FPS, la boisson cède la place à une cible visée. 3e personne inchangée. Vérifié en Play (PNJ, note, siège).
- [x] BUG-20261214-121448 — Peut être avoir un systeme de grille, et au survol de la souis info bulle des infos specs ? — Temple (246.1, 7.3, -176.0) → bugs/BUG-20261214-121448.md
  — **Corrigé (à valider en jeu)**, 2026-12-14. Inventaire en grilles de cases (« Sac » avec quantité ×N, « Équipement »), liseré de couleur par type, initiales quand l'icône manque. Infobulle au survol (`ItemTooltip`) : nom, catégorie, description, caractéristiques (`ItemInfo` : effets des vivres, dégâts/portée/cadence/munitions des armes, usage). Clic : panneau de détail (Lire, Consommer). Pas de poids : aucun système de poids dans le jeu.
- [x] BUG-20261214-121543 — Je ne vois pas l'amadou que j'ai acheté — Temple (246.7, 7.2, -173.4) → bugs/BUG-20261214-121543.md
  — **Corrigé (à valider en jeu)**, 2026-12-14. L'achat avait bien eu lieu : « Silex et amadou » est un équipement (`PlayerEquipment`), que l'inventaire n'affichait pas. La nouvelle section « Équipement » de l'inventaire liste tout l'équipement possédé. Vérifié en Play.
- [x] BUG-20261214-121859 — ça serait bien de pouvoir cliquer genre 'voir sur la carte' — Ancien Labyrinthe (134.0, 6.5, -127.7) → bugs/BUG-20261214-121859.md
  — **Corrigé (à valider en jeu)**, 2026-12-14. Bouton « Voir sur la carte » dans le détail d'une mission en cours du journal : il ferme le journal et ouvre la carte (M) centrée sur la cible (ou sur le donneur une fois la quête prête à rendre), avec une pulsation de 2,4 s et le nom de la mission (`WorldMapUI.ShowAndFocus` / `ShowQuest`). Sans cible localisable, le bouton affiche « Lieu inconnu », désactivé. Vérifié en Play avec deux quêtes de test (exploration localisée, observation sans cible). La carte se referme sur le jeu, pas sur le journal (confort consigné au BACKLOG).
- [x] BUG-20261214-121615 — Il n'a pas de torche / lanterne ? — Ancien Labyrinthe (196.1, 4.5, -128.8) → bugs/BUG-20261214-121615.md
  — **Corrigé (à valider en jeu)**, 2026-12-14. Le marchand ambulant pilote son Rigidbody lui-même sur la route (sans destination NPCMovement), donc `WantsLantern` le croyait immobile. Il compte maintenant comme « en marche » quand il est sur la route (`TravellingMerchant.IsOnRoad`). Vérifié en Play : Leïa Hapana sur la route à 21 h porte sa lanterne.
- [x] BUG-20261214-121642 — Il est bloqué& aussi, soucis de NavMesh ? — Ancien Labyrinthe (196.1, 4.5, -128.8) → bugs/BUG-20261214-121642.md
  — **Corrigé (à valider en jeu)**, 2026-12-14. Togor était coincé entre les contreforts d'un arbre géant sur le chemin. Bloqué et vu du joueur, le marchand cherche un contournement en deux segments (pas de côté, éventuellement après un recul, puis le long de l'obstacle), sondé par SphereCast ; sinon il saute au point suivant, comme avant. Vérifié en Play : contournement trouvé depuis la position coincée mesurée. Le cas est consigné dans l'item NavMesh du BACKLOG.
- [x] BUG-20261214-121753 — Je ne peux pas m'asoir au bord du feu — Ancien Labyrinthe (137.9, 6.1, -123.6) → bugs/BUG-20261214-121753.md
  — **Corrigé (à valider en jeu)**, 2026-12-14. Nouveau `PlayerFireSeat` : « [E] S'asseoir » près d'un siège de feu libre (souche ou sol). Le joueur s'assoit, et se relève en bougeant, avec Espace ou avec E. `H` (passer le temps) reste possible assis. Vérifié en Play : invite, souche, sol, relevé, saut de temps.
- [x] BUG-20261214-122046 — On est sûr que les FX du feu sont bien ceux de l'asset de FX ? — Ancien Labyrinthe (137.1, 6.2, -121.4) → bugs/BUG-20261214-122046.md
  — **Corrigé (à valider en jeu)**, 2026-12-14. Non : tous les feux (campfire des hameaux et des maisons PNJ, torche) venaient de `FireVfxFactory`, un feu procédural (boules douces additives qui s'empilaient → blob orange et bloom). Le nettoyage des packs n'avait rien retiré de bon. Les flammes utilisent maintenant les flipbooks peints du Particle Pack (MediumFlame01 10×10 pour le campfire, TinyFlame 11×11 pour la torche) via des copies locales des matériaux (`Fire_FlameSheet_Medium/Tiny`, émission ×0,45 : seul le cœur atteint le bloom), et la fumée est la `SmokeLight` éclairée (Particles/Lit, `Fire_SmokeLit`). Braises et lumière qui scintille inchangées. Campfire.prefab et PlayerTorch.prefab reconstruits (trépied et cheminée intacts). Vérifié en Play : flammes peintes au feu du Labyrinthe la nuit, torche en main.
- [x] BUG-20261214-121659 — La vue en FPS semble très ecrasé ? Manque de profondeur ? — Ancien Labyrinthe (196.4, 4.5, -128.6) → bugs/BUG-20261214-121659.md
  — **Corrigé (à valider en jeu)**, 2026-12-14. Cause : le réglage (85) était appliqué comme FOV **vertical**, soit environ 137° à l'horizontale en 3440×1248, d'où l'image étirée. La torche, animée sur la main à environ 0,35 m sous les yeux, remplissait en plus le tiers gauche de l'image avec un halo énorme. Correctif : le réglage est un FOV **horizontal mesuré en 16:9** (convention PC, Hor+), plage 70-110, défaut 80 (`CameraFollow.HorizontalToVerticalFov`). Ses 85 donnent 54,5° vertical, soit environ 110° horizontal sur son écran. Libellé d'options : « Champ de vision horizontal (vue subjective) ». En FPS, la torche est placée dans la vue, en bas à gauche, à 0,75 m (`FirstPersonHeldItem.torchViewPosition`, réglable) ; la main animée est hors champ. Vérifié en Play de nuit par un rendu en 3440×1248 et en 16:9.
- [x] BUG-20261214-072825 — Les pNJ devrais nous faire face quand on leur parle — Ancien Labyrinthe (148.2, 5.4, -141.6) → bugs/BUG-20261214-072825.md
  — **Corrigé (à valider en jeu)**, 2026-12-14. Le dialogue met le jeu en pause (timeScale 0) : NPCAnimator s'arrêtait. Animator en temps non mis à l'échelle pendant le dialogue ; le PNJ se tourne, regarde le joueur, se lève s'il est assis.

- [x] BUG-20261214-092908 — Le FOV reglé doit s'appliquer que en FPS, pas en TPS ;) — La Forge (21.8, 7.4, -177.2) → bugs/BUG-20261214-092908.md
  — **Corrigé (à valider en jeu)**, 2026-12-14. FOV réglable appliqué seulement en vue subjective ; 3e personne à FOV fixe (60), réappliqué à chaque bascule (CameraFollow).

- [x] BUG-20261214-093012 — et FOV de 80 par dafut — La Grange (9.6, 2.4, -197.5) → bugs/BUG-20261214-093012.md
  — **Corrigé (à valider en jeu)**, 2026-12-14. FOV par défaut 80 (CameraFollow + GameSettings). Un réglage déjà sauvé est conservé : « Réinitialiser » pour repartir de 80.

- [x] BUG-20261214-093158 — En FPS le curseur se "stick" bizzarement — Ancien Obelisque (24.7, 4.5, -143.9) → bugs/BUG-20261214-093158.md
  — **Corrigé (à valider en jeu)**, 2026-12-14. C'était le réticule d'arme (WeaponHUD), placé sur le point visé depuis la poitrine avant le mouvement caméra. En FPS il reste au centre.

- [x] BUG-20261214-093535 — Vitesse par défaut de marche 3, du coup adpater la course — L'Herboristerie (-97.7, 5.0, -43.4) → bugs/BUG-20261214-093535.md
  — **Corrigé (à valider en jeu)**, 2026-12-14. Marche 3, course 6,5, accroupi 1,2 ; SprintSpeed et vitesse de référence accroupie recalées pour que les pieds ne glissent pas.

- [x] BUG-20261214-094417 — Le "Boire" se balance quand on marche — Cascade des rapides (-584.9, 1.2, -290.4) → bugs/BUG-20261214-094417.md
  — **Corrigé (à valider en jeu)**, 2026-12-14. Le prompt était ancré sur le joueur et suivait le balancement de la tête ; les prompts ancrés sur le joueur sont fixés à l'écran.

- [x] BUG-20261214-094503 — J'ai beau appuyer sur E, ça commence puis ça s'arrête. D'ailleur je peux creuser sans eplle ? — Cascade des rapides (-593.6, 0.2, -307.9) → bugs/BUG-20261214-094503.md
  — **Corrigé (à valider en jeu)**, 2026-12-14. Le trigger du marqueur rétrécissait avec lui pendant le creusement (OnTriggerExit), et Boire volait le E dans l'eau. Corrigé ; la pelle de fouille est exigée, prêtée par le donneur d'une quête TREASURE.

- [x] BUG-20261214-092856 — Bug de pallissade ? — La Forge (33.5, 6.9, -183.7) → bugs/BUG-20261214-092856.md
  — **Corrigé (à valider en jeu)**, 2026-12-14. Le placeur posait chaque section d'un arc autour du hameau seule, et les hameaux sont étalés (25 à 80 m) : panneaux épars. Remplacé par 2 potagers clos (12 × 8 m, 9 sections jointives verticales, porte vers le feu), tout ou rien, à plus de 3 m des sentiers. L'inclinaison venait du FOV 90 (rotation en lacet seul). Capture `Captures/f7_palissade_potager.png`, `f7_forge_sans_panneaux.png`.
- [x] BUG-20261214-093047 — Je me suis bloqué derrrière la grange — La Grange (38.3, 3.9, -207.9) → bugs/BUG-20261214-093047.md
  — **Corrigé (à valider en jeu)**, 2026-12-14. Sous l'avant-toit bas de l'appentis arrière, le pas de montée du CharacterController (0,3 m) bute contre le toit et le bloque. Boîte `LeanToBlock` ajoutée au prefab `Grange_Barn` (mur jusqu'à l'aplomb du toit). Test piloté : 0 blocage sur 22 points le long de l'arrière.
- [x] BUG-20261214-093327 — Que fais cette barriere ? — Le Grenier (31.8, 2.5, -82.7) → bugs/BUG-20261214-093327.md
  — **Corrigé (à valider en jeu)**, 2026-12-14. Même placeur, sans test des sentiers. Plus aucune section à moins de 3 m d'un axe de sentier, plus de panneau isolé.
- [x] BUG-20261214-094040 — J'ai l'impression que l'imposteur marche olus, je n'ai plsu d'arbres au loin — L'Herboristerie (-218.4, 1.8, -131.2) → bugs/BUG-20261214-094040.md
  — **Corrigé (à valider en jeu)**, 2026-12-14. Non reproduit : `FarForestRenderer` actif (190 000 imposteurs, 11 lots dessinés), distances inchangées. Seuls 12 prototypes sur 68 ont un imposteur (buissons, plantes alien et rochers disparaissent au loin) et les pentes raides n'ont pas d'arbres. Capture `Captures/f7_foret_lointaine.png`. À revoir si l'utilisateur voit encore un manque.
  — **Confirmé par l'utilisateur le 2026-12-14** : les arbres lointains s'affichent bien, sans changement de sa part.
- [x] BUG-20261214-094209 — Qu'est ce que c'est que ces piques ? — Étang aux roseaux (-421.0, 25.5, -259.7) → bugs/BUG-20261214-094209.md
  — **Corrigé (à valider en jeu)**, 2026-12-14. Ligne de 25 pics d'un seul point de heightmap (+5 m) au bord d'une marche, origine non retrouvée (ni sentiers, ni cascades, ni mes outils). Pics lissés (30 points). Les éclats noirs : mousse `JungleMossClump` des parois posée à alignToGround 0,5, passée à 1. Captures `Captures/f7_pyramides_avant.png` / `_apres.png`.
- [x] BUG-20261214-094339 — C'est quoi les truc 'horizontal' qui dépassent ? — Cascade des rapides (-577.0, 36.3, -239.2) → bugs/BUG-20261214-094339.md
  — **Corrigé (à valider en jeu)**, 2026-12-14. Mousse des parois (pentes jusqu'à 66°) à alignToGround 0,5 : passée à 1 sur toutes les tuiles et dans `VegetationPrototypeSync`. Capture `Captures/f7_mousse_pente_apres.png`.

- [x] BUG-20261213-224843 — Je suis monté sur le toit et resté bloqué >< — Hangar (16.1, 7.8, -184.7) → bugs/BUG-20261213-224843.md
  — **Corrigé (à valider en jeu)**, 2026-12-13/14. Toit de la cabane sur pilotis du Perche (chaume à 35°, accessible par la rambarde). Nouveau `NoStandSurface` + patch `PlayerControllerCC` : on glisse de tous les toits ; collision des maisons séparée corps / toit. Pas testé au clavier.
- [x] BUG-20261213-225005 — Les maisons sont globalement trop petites, si on regarde ma tailel à côté — Hangar (9.8, 5.6, -174.8) → bugs/BUG-20261213-225005.md
  — **Corrigé (à valider en jeu)**, 2026-12-13/14. Maisons rehaussées dans Blender (portes 2,2 m, bords de toit ≥ 2,45 m, emprise ×1,1, chaume plus épais), FBX remplacés aux mêmes GUID : les 45 maisons ont suivi sans bouger. Capture `Captures/bug225005_*_after.png`.
- [x] BUG-20261213-225329 — On nage à l'envers >< — Entrepot (26.2, 0.2, -23.7) → bugs/BUG-20261213-225329.md
  — **Corrigé (à valider en jeu)**, 2026-12-13/14. Clips UAL tous tournés de 180° à l'import (`UALClipImporter`, rotation de racine) ; corrigé par rotationOffset 180° et réimport. Vérifié par échantillonnage et en Play piloté, pas au clavier.
- [x] BUG-20261213-225405 — La texture verte claire ne vas pas — Marché (66.8, 4.2, -17.3) → bugs/BUG-20261213-225405.md
  — **Corrigé (à valider en jeu)**, 2026-12-13/14. Le placement des maisons effaçait l'herbe de détail et découvrait le vert vif de base. `NPC Homes - Paint yards` peint de la terre battue autour des 45 maisons et 10 feux. Résultat encore grossier (plaques vertes plus loin) : à reprendre dans l'habillage des hameaux.
- [x] BUG-20261213-225652 — Accroupi ou en chasse on marche à l'envers — Ancien Labyrinthe (210.8, 6.4, -145.1) → bugs/BUG-20261213-225652.md
  — **Corrigé (à valider en jeu)**, 2026-12-13/14. Même cause que 225329 (clips UAL retournés de 180°).
- [x] BUG-20261213-230229 — J'ai eu une mission mais je n'ai pas de marqueur / fleche comme avant — L'Oratoire (457.4, 14.2, -350.7) → bugs/BUG-20261213-230229.md
  — **Corrigé (à valider en jeu)**, 2026-12-13/14. Quête OBSERVE sans zone (`SpeciesPresence` ne retient qu'une zone par espèce). Nouveau `ObserveQuestTarget` : la flèche et les cartes visent la zone la plus proche de l'animal, sinon l'animal. Cause de fond au BACKLOG (présence multi-zones).
- [x] BUG-20261213-230338 — Les Boite de colision des gros arbres ne correspondent pas du tout à la forme. Là je bloque mais ya rien — L'Oratoire (479.9, 9.3, -350.5) → bugs/BUG-20261213-230338.md
  — **Corrigé (à valider en jeu)**, 2026-12-13/14. `TreeCollisionShape.BoxFor` donnait aux contreforts une épaisseur en diagonale qui traversait le tronc (murs invisibles jusqu'à 7,9 m). Corrigé : plus aucune boîte ne dépasse au-delà du tronc (45 115 géants contrôlés). Alignement visuel non vérifié en Play.
- [x] BUG-20261213-230416 — Les modeles des plante ici sont diforme. Surement car elles remplacent les anciennes qui n'avaient pas les même scale — L'Oratoire (445.1, 19.9, -335.3) → bugs/BUG-20261213-230416.md
  — **Corrigé (à valider en jeu)**, 2026-12-13/14. `World3D` avait une échelle (4,1,4) ; les plantes des RuinOvergrowth n'étaient pas compensées. `World3D` remis à (1,1,1), enfants compensés, dérive monde 0,03 mm ; 15 plantes retrouvent leur forme.
- [x] BUG-20261213-231447 — Les PNj rentrent bien chez eux la nuit, avec des torches etc.. Je pense qu'il faut changer les animation de marche/course et topute nos annimation humaine par UAL non ? — Local Ingénieur (22.9, 4.9, -150.9) → bugs/BUG-20261213-231447.md
  — **Corrigé (à valider en jeu)**, 2026-12-13/14. Animations humaines passées sur UAL : PNJ (attente, blend marche/jog, parole, calque lanterne) et joueur (attente, marche/jog, sprint, calque torche). 84 clips importés. Restent saut, chute, coups, mort, assis, dormir (BACKLOG).

- [x] BUG-20261213-203354 — Il faut ajouter de nombreux chemins à travers toutes la cartes, de façon organique — Vallée des ossements (76.7, 2.1, -335.9) → bugs/BUG-20261213-203354.md
  — **Corrigé (à valider en jeu)**, 2026-12-14 (agent chemins). Réseau organique ~27 km (contre ~5 km) : `Paths > Extend Network` (liaisons vers zones et hameaux, sentes vers des clairières avec boucles, pistes animales vers l'eau qui contournent les arbres > 6 m) + `Extend Periphery` (zones lointaines jusqu'à 2 km avec lacets, zones au bord de l'eau reliées à la rive, 6 longs sentiers de vallée / rive). Graphe WorldRouteGraph : 1 composante ; les 10 hameaux comptent comme villages. Habillage désormais en données (`PathProps.asset`, 66k accessoires, 5,6 Mo) rendu en GPU instancing (`PathPropRenderer`), 0 instance de prefab d'habillage en scène. Reste non relié : `cascade_du_ruban`.
- [x] BUG-20261213-231227 — Peut être trop de lucioles non ? — Ancien Labyrinthe (158.1, 5.4, -133.7) → bugs/BUG-20261213-231227.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. `FireflyField` : densité ramenée de 45/s · 400 max à 35/s · 150 max (`AmbienceProfile`), et probabilité d'apparition revue — berges, lisières/clairières et 12 m autour des plantes lumineuses (`GlowPlantLights.Proximity01`) ; sous-bois fermé 0,35 ; essaims par bruit de Perlin (~20 m). Plus de boule sur l'objectif : pas d'apparition à moins de 3 m de la caméra, fondu caméra 3 → 1,2 m (`Ambience_Fireflies.mat`, `_FADING_ON`), taille écran plafonnée à 2 % du viewport. Pic au crépuscule et en début de nuit, puis 35 % à partir de ~6 h 30 après le coucher. Vérifié en Play : 145 particules à 21:54 (400 avant), 67 à 01:30, essaim visible autour d'une plante lumineuse.
- [x] BUG-20261213-230818 — Les animaux se sont enfui dans l'eau.. — Temple (225.7, 1.6, -314.6) → bugs/BUG-20261213-230818.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. La fuite visait un point sans tester l'eau (et le retour après fuite pouvait traverser la rivière). `CreatureBrain.PickFleeDestination` essaie maintenant 9 angles et n'accepte qu'un point à pied sec sans traverser d'eau (repli : longer la berge) ; `CreatureTrips` saute le retour s'il traverse l'eau ; filet de sécurité `TryLeaveWater` (motif « sort de l'eau ») : tout animal plus profond que sa tolérance (≈ 40 % de la hauteur des yeux) court vers la rive la plus proche (`EcosystemWorld.TryFindDryLand`). Les grands corps (tolérance ≥ 1,5 m, ex. brachio 4,5 m) peuvent patauger. Testé en Play : lapins effrayés vers la rivière → fuite le long de la berge ; lapin téléporté à 1,16 m de fond → sorti en 3,6 s ; brachio à 1,43 m de fond → reste dans l'eau.
- [x] BUG-20261213-203310 — On se cogne pas dans les pieds des grands arbres... — Vallée des ossements (57.4, 12.6, -427.7) → bugs/BUG-20261213-203310.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. Collision en étoile du JungleGiant, mesurée sur le mesh (`TreeCollisionShapeBaker`) : capsule de fût réelle (rayon 1,14 au lieu de 1) sur le prefab, seul collider que le terrain accepte pour un arbre, et 7 boîtes fines (une par contrefort) posées par `TreeColliderProxyPool` sur les JungleGiant à moins de 40 m du joueur. Vérifié en Play au point du bug : le joueur entre dans les creux jusqu'à ~1,9 m de l'axe et bute sur les contreforts à 3,1-3,7 m. Les proxys comptent comme arbres de terrain pour `ObstacleFeelers`.
- [x] BUG-20261213-204718 — Il faut ajouter plein de maison partout, les PNJ restent TOUS la nuit dehors, n'allume ni torche, ni lanterne, ni feu de camps — Ancien Labyrinthe (156.4, 5.4, -128.5) → bugs/BUG-20261213-204718.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. 45 maisons de colons (3 modèles Blender : pilotis et chaume, abri en tôle, hutte ronde) posées par `NPCHomePlacer` : 10 hameaux de 3 à 6 maisons, chacun avec un feu de camp et des lanternes sur poteau, plus 11 huttes isolées le long des sentiers, 90 lits. `NPCHome` (Claim/Release/FindFree) et `NPCHamlet.SetLit` (via `Campfire.ForceLit` / `NightLight.ForceLit`) sont prêts pour l'agent personnages : le coucher des PNJ et l'allumage des feux restent à câbler de son côté. Vérifié en Play : portes dégagées (45/45), feux et lanternes allumés la nuit, ForceLit true/false OK. Captures `Captures/homes_*.png`.
- [x] BUG-20261213-204210 — Je ne pense pas que tu puisse debugguer sans sonde temporelle mais lors du dialogue avec le PNJ la luminosité baissait, puis remontait etc.. — Ancien Labyrinthe (152.4, 5.7, -141.7) → bugs/BUG-20261213-204210.md
  - **Corrigé 2026-12-13 (à valider en jeu)** : sonde temporelle (`LightingProbeRecorder`, F10 → CSV dans persistentDataPath) + mesures : au crépuscule (~20:00 avec ce cycle) le soleil s'éteignait vers −1° alors que la lune n'arrivait qu'à +8° d'élévation ; la lumière principale tombait de 1.44 à 0.04 puis remontait à 1.0 (nuit lunaire plus claire que la fin du crépuscule) — et en dialogue l'horloge continue à 1 min de jeu / s, d'où « baisse puis remonte ». `DayNightCycle.UpdatePhysicalMoon` fait désormais un fondu enchaîné avec le soleil : creux 0.55 pendant ~10 min de jeu au lieu de 0.04 pendant ~30. Trouvaille : avec Realtime GI + ambiance Skybox, Enlighten possède `RenderSettings.ambientProbe` (les écritures de DayNightCycle sont ignorées) — couper Realtime GI reste à décider (BACKLOG).
- [x] BUG-20261213-204453 — Je souhaite que les plante alien lumineuse, éclaire les environs, comme ici — Ancien Labyrinthe (134.7, 5.9, -119.3) → bugs/BUG-20261213-204453.md
  - **Corrigé 2026-12-13 (à valider en jeu)** : `GlowPlantLights` (World) — pool de 12 point lights max autour de la caméra (35 m) pour les arbres de terrain émissifs (détection auto `_EMISSION`), couleur de l'émissif, intensité 1.6 × nuit, sans ombres, fondu 0,6 s. Éclaire le sol et le feuillage (FoliageURP reçoit les lumières additionnelles).
- [x] BUG-20261213-203551 — Pourquoi ce PNJ me redis ça alors qu'il m'avait donné la quete et que je reviens avec le dis objet ? — Ancien Obelisque (44.5, 5.6, -137.7) → bugs/BUG-20261213-203551.md
  — **Corrigé (testé en Play éditeur)**, 2026-12-13. Le retour était bien reconnu (bouton « Remettre les
  objets » présent) ; le texte affiché était la réplique **en cache** de 20:27:39 (la proposition de mission) :
  `AIDialogueManager.StartAIConversation` réutilise le dernier message du PNJ si le joueur est parti sans
  répondre, sans tenir compte des quêtes. En plus, l'IA recevait « Progression : En cours » même objectifs
  accomplis (`GetProgressText` pour une quête à 1 objet). Correctif : pas de réutilisation du cache tant
  qu'une quête de ce PNJ est en cours ; nouvel état IA `JournalQuest.GetStatusForAI()` / `AreObjectivesComplete`
  et `QuestJournal.GetActiveQuestFrom()` ; accueil et prompt système disent « objectifs accomplis, invitez-le à
  remettre l'objet, ne reproposez rien ». Test : Kor Vek, FETCH piece_moteur accomplie + objet en inventaire →
  nouvel appel IA, il parle de la pièce rapportée au lieu de répéter son accueil.
- [x] BUG-20261213-202203 — N'a pas réussi à me dire le nom d'où on est — Local Ingénieur (41.6, 5.6, -182.6) → bugs/BUG-20261213-202203.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. Deux causes. (1) Le petit modèle avait écrit le token `[PLANET:Zorathis]` À LA PLACE du nom (« Bienvenue sur . ») : `ExtractAndStripPlanetToken` remet désormais le nom à la place du token quand il n'apparaît pas ailleurs dans la phrase. (2) Le prompt de chat ne donnait pas le lieu : `NPCWorldContext` ajoute une ligne « Lieu » (zone où se trouve le PNJ ou la plus proche, via `QuestZone.DisplayName`, planète si nommée, 2 lieux proches avec distance et direction, consigne de répondre avec ces noms). Vérifié en Play (Ollama) : « Où sommes-nous exactement ? » → « Nous sommes au Local Ingénieur… » ; token planète remis en place (« Zorion pourrait bien être votre nouvelle maison »).
- [x] BUG-20261213-204323 — C'est quoi cette phrase ? — Ancien Labyrinthe (152.4, 5.7, -141.7) → bugs/BUG-20261213-204323.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. Prompt de chat : « répondez UNIQUEMENT par les paroles de votre personnage, sans narration, didascalie ni guillemets ». Post-traitement prudent `ChatReplyCleaner` (dans `ProcessAIResponse`) : retire une didascalie de tête (je/il/elle…, phrase finie) suivie d'un seul bloc entre guillemets, les guillemets englobants, et une action `*…*` / `(…)` en tête ; ne touche à rien d'ambigu (citation dans la réplique). Testé sur 8 cas dont la phrase du rapport. Répétition des vélociraptors : consigne « mettre en garde une fois au plus » (atténue sans supprimer avec qwen2.5:7b). « un proie » : faute du modèle, non traitée.
- [x] BUG-20261213-203126 — Le compagnon fait des bon geant et me défonse parfois, passe en dessous de moi etc.. — Vallée des ossements (86.3, 14.4, -452.6) → bugs/BUG-20261213-203126.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. `CompanionController` : corps cinématique sans gravité, déplacement au sol par raycast (marche ≤ 0,6 m, chute 6 m/s, obstacle devant = arrêt), collisions ignorées avec le joueur, cible à `stoppingDistance` du joueur, allure = celle du joueur +15 % dans les 8 m, sauts bornés à la distance restante, coroutine « Happy » lancée une seule fois, plus de double facteur de sprint (avec `CompanionSpeedSync` : jusqu'à ~25 m/s avant). Vérifié en Play (40 s, joueur immobile puis 5 et 8 m/s) : aucun chevauchement (<0,6 m), distance mini 1,6 m, saut vertical max 0,14 m/image. Le compagnon s'arrête au bord de l'eau profonde (comportement voulu).
- [x] BUG-20261213-204543 — Zorath marche en pas chassé — Ancien Obelisque (96.2, 11.2, -120.8) → bugs/BUG-20261213-204543.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. `NPCMovement` oriente le PNJ selon son déplacement réel mesuré (et non la direction voulue) via `rb.MoveRotation` lissé ; téléportations ignorées. Vérifié en Play (31 PNJ, ~30 000 échantillons en marche) : `MoveRotation` tourne bien les corps à `freezeRotation`, écart > 45° entre regard et marche dans 5 % des échantillons seulement (virages).

- [x] BUG-20261213-203232 — A quoi ça sert d'observer en boucle ? — Vallée des ossements (54.5, 15.9, -444.5) → bugs/BUG-20261213-203232.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. La jauge d'observation ne démarre que si l'observation apporte du nouveau : espèce, comportement ou lieu non notés, première / meilleure esquisse, ou quête OBSERVE en cours qu'elle remplirait ; sinon « Lapin : déjà noté dans le carnet » (3 s, puis silence 45 s pour l'espèce) et rien n'est enregistré. La raison s'affiche pendant la jauge et dans le toast. Prime une seule fois (persistée par le carnet) : +15 cr première observation d'une espèce (comportements vus inclus), +5 cr par nouveau comportement, via `PlayerWallet.AddCredits(notify: false)` et « +N cr » dans le toast ; barème `QuestRewardScale.FAUNA_NEW_SPECIES / FAUNA_NEW_BEHAVIOUR`. Le scanner paie la même prime. Vérifié en Play : +15 cr une fois, deuxième lapin → « déjà noté » sans jauge, nouveaux comportements +5 cr chacun puis 0.
- [x] BUG-20261213-203749 — Qu'on le voit en chasse oui, mais en revanche on le voit pas "Visuelement" ça ne doit donc pas augmenter la barre de chasse — Maison (98.1, 10.4, -102.4) → bugs/BUG-20261213-203749.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. L'observation exige une vraie ligne de vue : raycast physique + végétation (`FoliageOcclusion` : chaque arbre du terrain — fougère, buisson, couronne — approché par un ellipsoïde, grille 8 m ; un buisson contenant le joueur ou la caméra ne compte pas). La silhouette du mode chasse ne fait plus monter la jauge ; le scanner est inchangé. Vérifié en Play : le raptor du signalement (au milieu de JungleBush / fougères) est caché depuis 35 positions autour de lui où le raycast seul le voyait ; les lapins en clairière restent observables.

- [x] BUG-20261213-202539 — Le bouton historique n'apaprait que quand on re-parle au PNJ. Et pas dans la même conversation me^me si plusiueurs répliques. Là le PNJ a tourné en rond dans ses phrase — Local Ingénieur (36.2, 6.5, -174.3) → bugs/BUG-20261213-202539.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. Bouton Historique mis à jour à chaque réplique affichée (`DialogueUI.ShowText`) : visible dès la première conversation ; l'historique contenait déjà la conversation en cours. Vérifié en Play (PNJ jamais rencontré : bouton actif après l'accueil). Partie IA (« le PNJ tourne en rond »), corrigée le 2026-12-13 (à valider en jeu) : l'analyse de quête recopiait le gabarit « objet » (`[QUEST:FETCH:objet:…]`), rejeté 4 fois par la validation, donc aucune mission n'était créée et le PNJ temporisait. Gabarits en MAJUSCULES à remplacer, exemples complets, interdiction des noms génériques, quantité FETCH obligatoire, et consigne anti-répétition dans le chat. Vérifié en Play (Ollama) : `[QUEST:FETCH:pieces_de_vaisseau:hangar:1]` est accepté ; sur « ok », le PNJ propose une suite. Complément du 2026-12-13 (fix3, à valider en jeu). (1) Une demande de travail n'est plus jamais refusée : le PNJ exprime un besoin concret et l'analyse en fait la mission. (2) L'analyse ne recopie plus l'exemple : gabarit abstrait, et un garde-fou rejette un objet d'exemple que le PNJ n'a pas cité. (3) L'alerte danger est atténuée une fois l'espèce nommée. Vérifié en Play (Ollama, Zoran) : « du travail ? » donne « réparer une boussole dans les ruines », puis `[QUEST:FETCH:boussole:ruines_du_plateau_des_raptors:1]`, accepté. Restes au BACKLOG : biais des exemples de rôle, raptors encore cités.
- [x] BUG-20261213-202808 — Le texte du POI de la mission en cours apparait au dessus des UI — Ancien Obelisque (45.0, 5.4, -144.3) → bugs/BUG-20261213-202808.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. Le canvas des repères de quête (`QuestMarkerSystem`) est masqué quand un panel bloquant ou le dialogue est ouvert (`UnifiedUIManager.HudShouldHide`).
- [x] BUG-20261213-203640 — Inventaire non refait au niveau du design — Ancien Obelisque (44.5, 5.6, -137.8) → bugs/BUG-20261213-203640.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. Inventaire refait au thème (`InventoryUI`) : liste de cartes (catégorie Objet / Objet de mission / Document, nom via FormatName, quantité ; objets de mission en tête), détail (quantité, mission liée, extrait + bouton Lire), crédits en en-tête, UIScreenFit. Vérifié en Play (`Captures/ui/ui3_inventory.png`).
- [x] BUG-20261213-204042 — Au même titre qu'en dialogue, ça doit stopper le temps quand on consulte une boutique — Ancien Labyrinthe (145.9, 5.4, -132.7) → bugs/BUG-20261213-204042.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. La boutique met `timeScale` à 0 à l'ouverture ; à la fermeture, temps et contrôles ne reviennent que si aucun panel bloquant n'est ouvert (boutique ouverte depuis le dialogue). Vérifié en Play : 1 → 0 → 1, contrôle rendu.
- [x] BUG-20261213-204420 — On peut pas Chnager le FOV dans les options, d'ailleurs les pages des options ont l'ancien design — Ancien Labyrinthe (143.4, 5.4, -132.1) → bugs/BUG-20261213-204420.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. Écran d'options au thème (`OptionsScreen`, pause et menu principal) : sections Audio (musique, effets), Affichage (champ de vision 50-100° branché sur `CameraFollow.SetBaseFov`, format de l'heure), Débogage si activé ; Réinitialiser / Retour. Réglages centralisés dans `GameSettings`. Vérifié en Play : FOV appliqué à la caméra (remis à 60) (`Captures/ui/ui3_options.png`).
- [x] BUG-20261213-204832 — Pouvoir nommer une SAVE en cliquant dessus — Ancien Labyrinthe (156.4, 5.4, -128.5) → bugs/BUG-20261213-204832.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. Clic sur le nom d'une sauvegarde : champ éditable sur place (Entrée valide, Échap annule, 40 caractères), clavier capturé (`UIInputUtils.CaptureKeyboard`, Échap d'UnifiedUIManager bloqué). Nom stocké dans `SaveData.displayName` (`SaveGameManager.RenameSave`, conservé quand on réécrit le slot), affiché en sauvegarde, chargement, écran de chargement. Vérifié en Play (`Captures/ui/ui3_save_list.png`).
- [x] BUG-20261213-204340 — On peut pas "redresser la tête" en 3 eme personne — Ancien Labyrinthe (144.3, 5.4, -142.7) → bugs/BUG-20261213-204340.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. `CameraFollow` : le tangage minimal en 3e personne passe de +10° à **-40°** (nouveau champ `thirdPersonPitchMin`, renommé pour écraser la valeur sérialisée dans la scène). En regardant vers le haut, la collision décor rapproche la caméra le long de la ligne de visée, au-dessus du sol (0,5 m) : vérifié en Play, caméra à 2,1 m de la tête, ciel et canopée visibles (`Temp/CameraChecks/cam_3p_lookup_-40.png`). Au passage, FOV réglable : `CameraFollow.BaseFov` / `SetBaseFov(deg)` (50-100°, PlayerPrefs `Claudius.CameraFov`), appliqué en 3e personne et en FPS, compatible jumelles, prioritaire sur le FOV des sauvegardes. Le curseur d'options de BUG-20261213-204420 revient à l'agent UI.
- [x] BUG-20261213-164529 — Les plantes autour n'on tpas la bonne colorimétrie — Temple (121.2, 7.6, -205.9) → bugs/BUG-20261213-164529.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. Palette olive réappliquée (voir BUG-161600), puis, sur la
  tuile centrale `Terrain` (TerrainData `WorldGame`), les deux prototypes de details hérités ont été
  remplacés sans toucher aux densités ni aux positions (1 644 et 6 509 instances conservées) :
  `Bush_B` (shader graph HDRP « TerrainGrass », gris-bleu) → nouveau `Generated/Bush_B_Detail.prefab`
  (même mesh que `Bush_B_TR`, matériau `Bush_FoliageURP`, sans LODGroup, que les details refusent) ;
  `Plant alpha 1` (URP/Lit vert vif) → nouveau `Generated/Plant_A_Detail.prefab` (même mesh que
  `Plant_A_TR`, `Plant_FoliageURP`, hors profil pour qu'une regen forêt ne l'efface pas). Couleurs saine/sèche alignées
  sur les autres prototypes. Captures avant/après au point du bug : `Captures/bug164529_temple_before.png`,
  `Captures/bug164529_temple_after-1.png`.

- [x] BUG-20261213-164959 — On pourrait se mettre en mode "chasse" ou "furtif", ça rendrait gris un peu le décor et pourrait mettre en transparence un peu la Faune autour — Sécurity Area (209.0, 3.3, -57.3) → bugs/BUG-20261213-164959.md
  — **Fait (à valider en jeu)**, 2026-12-13. Mode furtif sur **C** (`StealthMode`) : marche ×0,55, pas ×0,35,
  détection du joueur par la faune ×0,55 (vue, odorat, curiosité, fuite : `HuntTarget.DetectionScale`).
  Décor désaturé (-50) + vignette par un Volume URP global au runtime, fondu 0,4 s. Faune à moins de 30 m
  (60 m aux jumelles) en surbrillance : liseré doux, et silhouette translucide à travers le décor
  (`StealthHighlightPass`, passe URP injectée par script, stencil) — ambre pour les proies, rouge pour les
  prédateurs ; ~15 µs GPU pour 2 créatures (12 au plus). Pastille HUD « Mode furtif — C pour quitter ».
  Se coupe en sprint, nage, dialogue / panel, navette. C dans le menu pause = Reprendre, sans basculer le mode.
- [x] BUG-20261213-163533 — avec M, il faudrait pouvoir voir la carte en grand, avec les nom découvert par exemple — Lac des cascades (590.5, 0.9, 370.4) → bugs/BUG-20261213-163533.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. Nouvelle grande carte, touche **M** (`WorldMapUI`,
  panel `WorldMap` de `UnifiedUIManager`, ESC ou M ferme, jeu en pause). Le terrain est une photo
  verticale prise une seule fois à la première ouverture (`WorldMapCapture` : caméra orthographique
  au-dessus des 9 tuiles, rendue en 2048². Les arbres et l'herbe sont masqués, les tuiles uniformisées
  (basemap pleine résolution, sans lightmap ni GI temps réel, qui assombrissait la tuile centrale),
  avec une lumière neutre venant du nord-ouest pour l'ombrage du relief, quelle que soit l'heure.
  Une teinte forêt sobre est dérivée de la densité d'arbres du terrain). Elle affiche le joueur (flèche orientée), les noms des zones **découvertes** (état déjà
  sauvegardé par `PlaceDiscovery` / `SaveGameManager.discoveryData`, rien à ajouter), les objectifs
  de quêtes actives (ou le PNJ donneur quand la quête est à rendre), les PNJ et la faune perçus, plus
  une légende. Quêtes listées à droite (un clic centre la carte dessus). Zoom à la molette vers le
  curseur (x1 à x10), déplacement au clic gauche glissé, Espace recentre. M ne s'ouvre pas pendant le
  pilotage de la navette (M = moteur).
- [x] BUG-20261213-165501 — C'est quoi les losange orange sur la minimap en haut à droite ? — Sécurity Area (349.0, 0.4, 10.4) → bugs/BUG-20261213-165501.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. Réponse : c'étaient les **lieux découverts**
  (`DiscoveredPlaceMarker`, losanges orange). Hors du champ de la minimap (50 m de large), ils
  restaient collés au bord dans leur direction, à demi transparents, d'où ces losanges
  incompréhensibles aux coins. (Le losange jaune à gauche de « 0 cr » est l'icône du HUD crédits.)
  Correctif : icônes communes minimap / carte (`MapIcons`) : losange turquoise = lieu découvert,
  affiché seulement s'il est dans le champ ; cible dorée = objectif de quête, seul repère collé au bord
  quand il est hors champ, sous forme de flèche vers lui ; flèche jaune = joueur orienté ; rappel
  « M : carte » sur la minimap, légende complète sur la grande carte.
- [x] BUG-20261213-170527 — Il seraiit d'avoir un indicateur sur la map/minimap de la où se trouve es animaux/pnj — Gué de la rivière (602.0, 1.6, 61.8) → bugs/BUG-20261213-170527.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. Point bleu = PNJ (à moins de 60 m), point vert =
  animal perçu, sur la minimap et la grande carte (`MapPointCollector`). La portée de la faune est
  limitée : 35 m à l'œil nu, 70 m avec les **jumelles**, 110 m avec le **scanner de faune** ; sur la
  grande carte, un disque vert montre cette portée, la légende en indique la source, et les noms
  (PNJ, espèce) apparaissent à partir du zoom x4.

- [x] BUG-20261213-161344 — le soucis avec les sons qui Loop, s'ils sont en MP3, il y a un 'tic' en fin de son alors que pas en ogg — Grande cascade (-7.8, 0.3, 602.4) → bugs/BUG-20261213-161344.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. Cause : padding encodeur/décodeur du MP3 (~1 100 échantillons
  de silence ajoutés au décodage par Unity) entendu à chaque bouclage. Les 9 MP3 joués en boucle (7 ambiances
  `amb_forest_*` / `amb_water_*` de l'`AmbienceProfile` + `WaterfallRoar_A/B`) sont convertis en OGG Vorbis q8 avec
  ffmpeg (qui applique les infos gapless LAME : 1 056 000 échantillons exacts, jointure fin→début vérifiée).
  `.mp3.meta` renommé en `.ogg.meta` : GUID conservé, aucune référence cassée. Musiques (loop=0), SpawnTheme
  (loop=false), pas, dinosaures (one-shot) laissés en MP3. `wind-blowing-sfx-12809.mp3` n'est référencé nulle part.
- [x] BUG-20261213-161435 — je pense qu'à cette distance on doit encore ettendre la cascade — Grande cascade (29.1, 0.2, 584.4) → bugs/BUG-20261213-161435.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. Le point du rapport est à ~116 m du grondement de la Grande
  cascade (`Waterfall_01_Big`), au-delà de l'ancien maxDistance (110 m) : silence total. Nouvelle atténuation
  `WaterfallAssets.WaterRolloff()` (plateau puis loi 1/d, fondu sur les derniers 40 %) ; grande cascade 260 m,
  rubans 110 m, rapides 60 m (au lieu de 28 m, linéaire). Volume attendu au point du rapport : -15 dB (0,18),
  -12 dB au point du BUG-161344 (81 m). `AudioDistanceManager` n'agit pas sur ces sources. Appliqué au prefab
  Waterfall et aux 11 cascades + 11 rapides de la scène via le menu Tools/Claudius/Water/Reapply Water Audio.
- [x] BUG-20261213-160318 — Le chemin ici est trop accidenté — Étang aux roseaux (-484.8, 59.0, 342.2) → bugs/BUG-20261213-160318.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. Cause : l'aplanissement des chemins de Populate World
  (`PathTerrainPainter.Level`) prenait la hauteur du point de tracé **le plus proche** (un point / 2 m, donc un escalier
  de ressauts en pente) et creusait/remblayait jusqu'à 1,5 m avec un raccord fixe de 3 m (tranchées, remblais en
  arête). Correctif : nouveau `PathGroundShaper`, lancé par Dress Paths avant la pose des pierres (profil lissé le
  long du tracé, mis à niveau en travers, talus adoucis au-delà de 25°, ≤ 0,6 m par passage, zone morte de 12 cm,
  jamais vers l'eau ni sur les falaises ; arbres de terrain recalés avec le sol). `PathTerrainPainter` interpole la
  hauteur sur le segment et élargit le raccord selon la profondeur ; pavés enfoncés au lieu de dépasser. Mesure au
  point : pente max le long 64° → 16°, en travers 49° → 8°, ressaut max / 0,5 m 1,02 → 0,15 m, dévers sur 3 m 0,77 → 0,00 m.
- [x] BUG-20261213-160507 — Le sol du chemin n'est pas trop praticable — Étang aux roseaux (-575.8, 20.1, 429.0) → bugs/BUG-20261213-160507.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. Même cause et même correctif que BUG-20261213-160318 (chemin sur un
  remblai étroit en arête). Mesure au point : pente max le long 39° → 14°, en travers 54° → 4°, ressaut max / 0,5 m
  0,68 → 0,12 m, dévers sur 3 m 1,56 → 0,04 m.
- [x] BUG-20261213-161600 — La plante sous mes pieds n'a pas la bonne couleu — Grande cascade (258.7, 19.2, 521.1) → bugs/BUG-20261213-161600.md
  - **Corrigé 2026-12-13 (à valider en jeu)** : la regen forêt avait relancé `FoliageMaterialConverter`, qui réécrivait l'ancienne palette sauge / bleu-vert sur 13 matériaux FoliageURP (Foliage, Understory, Gunnera, Horsetail, Bush, Fern, Grass, Plant, Heather…). Le convertisseur porte désormais la palette olive de référence, les 13 matériaux sont réalignés, et `Pyrrosia_Leaf` est moins jaune et moins lumineux (base 1.0/0.85/0.32, saturation 0.75, luminosité 0.80). Mesure au point du bug : teinte du feuillage 131° → 87°, saturation 0.40.
- [x] BUG-20261213-170447 — Les animaux de la taille d'un ours devraient aussi applatir les herbes — Gué de la rivière (604.9, 6.5, -2.5) → bugs/BUG-20261213-170447.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. Cause : `GrassTrampleSystem` ne couchait l'herbe qu'aux pas
  (`CharacterFootsteps.Stepped`) ; les ours et lapins de l'écosystème n'ont pas de `CharacterFootsteps`. Ajout
  d'« interacteurs » qui couchent l'herbe sous leur corps en continu (même à l'arrêt) : la faune dont l'emprise
  au sol dépasse 1,2 m s'inscrit d'elle-même (ours, dinosaures ; pas les lapins), API `RegisterInteractor` pour le
  reste. Seuls les 8 plus proches de la caméra tamponnent, et seulement s'ils ont bougé (ou toutes les 3 s) : même
  passe GPU 512², aucun shader modifié. Vérifié en Play : trace d'herbe couchée ~1,5 m de large derrière un ours.
- [x] BUG-20261213-160217 — Le carnet prend toute la place de l'écran — Étang aux roseaux (-539.6, 53.3, 217.3) → bugs/BUG-20261213-160217.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. Carnet au format livre : ~76 % de la hauteur d'écran (92 % de la largeur max), centré, ombre portée, voile léger `UITheme.veilColor` ; pages manuscrites conservées (`FaunaNotebookUI` + `UIScreenFit`).
- [x] BUG-20261213-164308 — Mettre au gout du jour la zone de saisi des dialogues — Hangar (36.7, 4.5, -197.9) → bugs/BUG-20261213-164308.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. Panneau de dialogue restylé au `UITheme` au runtime (`DialogueUI.ApplyTheme` via `UIThemeApplier`) : 780x300 mis à l'échelle de l'écran, ligne d'accent à la couleur du PNJ, champ de saisie sombre avec ligne de focus et caret colorés, boutons Envoyer / Accepter [A] / Refuser [R] / Historique thémés, historique restylé. Message d'acceptation adapté au résultat de `CreateQuestFromToken`.
- [x] BUG-20261213-164421 — Refait aussi lécran de quête — Hangar (55.3, 5.6, -199.2) → bugs/BUG-20261213-164421.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. Journal de quêtes reconstruit au runtime (`QuestJournalUI`) : liste « En cours » (suivie en tête) / « Terminées » / « Abandonnées », cartes avec type, description, zone, progression, récompense en crédits ; panneau de détail (objectif, zone, donneur, récompense, barre de progression, Suivre / Abandonner).
- [x] BUG-20261213-134213 — Prévoir une vue FPS — L'oratoire (378.3, 1.9, -471.4) → bugs/BUG-20261213-134213.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. Touche **V** : bascule 3e personne / vue subjective (V n'était prise que par la navette, où la caméra de suivi est désactivée). Caméra à hauteur des yeux sur l'os de tête humanoïde du corps GanzSe (`FirstPersonBody`, balancement de tête filtré), regard souris permanent, le corps suit le lacet. Les pièces de tête (cheveux, yeux, nez, oreilles, casque…) passent en *Shadows Only* : l'ombre reste complète ; la peau de la tête (dans le mesh du corps) est invisible de l'intérieur (faces arrière). Near clip 0,05 m en FPS. Regard bloqué et curseur libre dès qu'un panel UnifiedUIManager / boutique / lecture est ouvert ; retour forcé en 3e personne quand la caméra de suivi est désactivée (navette). Collision décor inchangée en 3e personne.
- [x] BUG-20261213-160402 — Il faudrait monter la camera, le ratio sous les jambes et au dessus de la tête est mal réparti — Étang aux roseaux (-564.0, 41.3, 380.4) → bugs/BUG-20261213-160402.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. La caméra visait la hanche (+1 m) depuis une orbite centrée sur les pieds. Elle orbite maintenant autour d'un pivot à `framingHeight` = 1,75 m (réglable dans l'inspecteur de `CameraFollow`) : caméra plus haute, joueur plus bas à l'écran, moins de sol sous les pieds.
- [x] BUG-20261213-165352 — Quand je clic droit pour orienter la camera et que je fais "d" pour aller à droite ici, la camera saccade (c'est pareil dans touites les diorections) — Sécurity Area (255.0, 1.6, -18.1) → bugs/BUG-20261213-165352.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. Cause racine (`CameraFollow`) : la position suivait le joueur par `Lerp(pos, cible, 0.125)` **par frame** (sans deltaTime), donc un retard proportionnel au temps de frame, et la rotation venait d'un `LookAt` sur le joueur. En déplacement latéral, chaque variation de framerate changeait ce retard, et le `LookAt` le convertissait en rotation de toute la vue. S'y ajoutaient deux autres causes : le joueur se déplaçait selon l'orientation caméra de la frame **précédente** alors que le clic droit avait déjà changé le lacet, et le retard créait une boucle (caméra qui pivote, donc direction « droite » qui tourne, donc joueur qui tourne autour). Correctif : orientation calculée uniquement depuis yaw/pitch ; suivi horizontal exact, lissage vertical seul (SmoothDamp, indépendant du framerate) ; `CameraFollow` passe avant `PlayerControllerCC` (DefaultExecutionOrder -50), qui lit `ViewYaw` de la frame courante.
- [x] BUG-20261213-162803 — Peut êtrre rendre transparent la végétation quand des choses se trouvent entre la camera et le personnage joueur — Lac des cascades (1107.8, 281.0, 1050.3) → bugs/BUG-20261213-162803.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. Shader `Claudius/FoliageURP` (feuillage des arbres de terrain, buissons, herbes, fougères) : tramage écran (le même que le fondu à distance) dans un cylindre évasé autour du segment caméra → milieu du corps du joueur (0,5 m côté caméra, 1,3 m côté joueur, jusqu'à 0,3 m au-delà du centre du corps, 80 % des pixels retirés au centre ; réglé en Play). Les passes forward, depth et depth-normals sont tramées, mais pas l'ombre. Globales posées par `CameraOcclusionFader` (ajouté tout seul sur la caméra), coupées en FPS et en navette. Coût : 3 globales par frame côté CPU ; côté GPU, quelques ALU par pixel de feuillage derrière une branche uniforme, sans passe, texture ni draw call en plus. Mesuré en Play (FrameTimingManager, 60 frames) : GPU 8,8 / 9,0 ms avec la trame, 9,5 / 8,7 ms sans, différence dans le bruit. Les troncs (shader LitTerrainBlend) ne sont pas tramés, la collision caméra les gère.
- [x] BUG-20261213-162611 — Il faudrait pas pouvoir escalader les pente trop raides, même en sautant — Lac des cascades (920.4, 296.1, 1086.7) → bugs/BUG-20261213-162611.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. `PlayerControllerCC` : la normale du sol vient des contacts du CharacterController (`OnControllerColliderHit`, hémisphère bas) ou de la sonde. Au-delà de `slopeLimit` (45°) + 2° : pas de saut, glissade vers le bas (jusqu'à 9 m/s, réglable), composante d'input vers l'amont supprimée. En l'air, la poussée contre une surface trop raide touchée est annulée, ce qui empêche de grimper en sautant. Au sol plat, le step offset franchit toujours les petites pierres.
- [x] BUG-20261213-165141 — Il me redonne uine mission existante non ? — Sécurity Area (249.8, 2.5, -49.0) → bugs/BUG-20261213-165141.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. Cause racine : pas de double déclenchement — deux PNJ
  **différents** ont proposé la même quête OBSERVE (`missions_proposees.log` : Lia Vellast 16:43:45
  `[QUEST:OBSERVE:velociraptor:gue_de_la_riviere:boit]`, puis Korvan Tharg 16:51:29
  `[QUEST:OBSERVE:velociraptor:gue_de_la_riviere]`). L'analyse B2 ne bloquait qu'une 2e quête **du même
  PNJ** et ne connaissait pas les missions en cours du joueur ; `QuestManager` acceptait tout. Une seule
  observation remplissait d'ailleurs les deux (Player.log). Correctif : nouvelle règle `QuestEquivalence`
  (même type + même cible + même zone ; OBSERVE/EXPLORE tous donneurs confondus, comportement ignoré si
  l'un n'en précise pas ; autres types : même donneur). L'analyse reçoit la liste des missions en cours,
  un token équivalent est écarté avant proposition, et `QuestManager.CreateQuestFromToken` refuse un
  doublon (toast « Mission déjà en cours »). Le chargement de sauvegarde n'est pas filtré.
- [x] BUG-20261213-165215 — les deux mission Vélociraptor identiques — Sécurity Area (241.9, 2.9, -56.1) → bugs/BUG-20261213-165215.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. Même cause et même correctif que BUG-20261213-165141 ci-dessus (quête de Korvan Tharg = doublon de celle de Lia Vellast).
- [x] BUG-20261213-134334 — La nuit j'ai l'impression que seul le sol et les troncs sont éclairés — L'oratoire (409.0, 4.4, -506.4) → bugs/BUG-20261213-134334.md
  - **Corrigé 2026-12-13 (à valider en jeu)** : le shader `FoliageURP` (fougères, buissons, feuilles) n'éclairait qu'avec la lumière principale + ambiance et ignorait les lumières ponctuelles (torche). Ajout des lumières additionnelles (Forward+ cluster loop, même modèle wrap + translucidité). La lune et l'ambiance de nuit étaient correctes.
- [x] BUG-20261213-135406 — L'avancement du temps est très "saccadé, on voit l'ombre faire tac tc tac — Hangar (35.4, 6.4, -186.7) → bugs/BUG-20261213-135406.md
  - **Corrigé 2026-12-13 (à valider en jeu)** : `DayNightCycle` calculait l'heure avec `Hour + Minute/60` (minutes entières) → le soleil sautait de 0,25° chaque seconde réelle. Nouvelle propriété continue `GameClock.HourOfDay`, utilisée par `DayNightCycle` et `WorldDaylight` : rotation lissée à chaque frame.
- [x] BUG-20261213-133844 — Je passe au travers de ces rochers — L'oratoire (311.9, 16.5, -254.9) → bugs/BUG-20261213-133844.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. Les rochers « RealStone (litière) » (arbres de
  terrain) n'avaient aucun collider : le baker de prototypes ne gardait pas celui du prefab source.
  Nouveau réglage d'entrée `colliderMode` ; `RockBox` = boîte ajustée au mesh (rentrée de 15 % à
  l'horizontale), seulement si la plus petite instance dépasse 0,6 m (les petits cailloux restent
  enjambables). Appliqué à RealStone_1..6 et SM_Rocks_04/05 (SM_Rocks_01..03 trop petits). Pas de
  MeshCollider : le TerrainCollider l'ignore sur les arbres de terrain (testé en Play). Prototypes
  rebakés et terrains rafraîchis (2 884 instances), vérifié en Play au point du bug : le joueur
  s'arrête contre le rocher.
- [x] BUG-20261213-132735 — Texte au dessus des perso trop gros ? — Hangar (27.2, 3.9, -194.4) → bugs/BUG-20261213-132735.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. `NPCNameDisplay` refait : police plus petite
  (1.8, le `NPC_Template` imposait 4), trait plus fin + léger contour noir (matériau partagé,
  shader TMP Distance Field), taille compensée selon la distance caméra (bornée), fondu des noms
  entre 10 et 15 m du joueur. « [E] Parler / [B] Boutique » n'apparaît que sur le PNJ ciblé (le
  plus proche à portée, `NPCInteractionFocus`) ; les autres noms proches sont atténués. Les
  étiquettes qui se chevauchent à l'écran s'empilent (la plus proche/ciblée garde sa place).
  Nom posé à 0,25 m au-dessus de la tête.
- [x] BUG-20261213-132757 — Compagnon trop gros ? — Hangar (24.9, 6.1, -186.4) → bugs/BUG-20261213-132757.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. Poulet ramené à 0,50 m (hauteur genou) :
  `CompanionController.modelScale` 0.62 appliqué sur un pivot `ModelScale` (les clips du poulet
  animent l'échelle de sa racine). Root motion du modèle coupé (il faisait dériver le clone et son
  collider sous le sol). Scène : `followDistance` 8 → 3, `stoppingDistance` 5 → 1.5 (scène à
  sauvegarder).
- [x] BUG-20261213-133021 — Les PNJ se promène toujours en courant, ils n'ont pas l'air d'avoir de cycle de vie. Tu peux t'inspirer des PNJ du jeu Kingdoms qu'on developpe ensemble aussi — Maison (99.7, 3.6, -67.1) → bugs/BUG-20261213-133021.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. Nouveau `NPCRoutine` (inspiré de la FSM des PNJ
  de Kingdoms) : repos sur place, flânerie lente, visite de points de la zone, s'attarder,
  discussion entre deux PNJ (ils se rejoignent, se font face), retour au foyer la nuit (21 h - 6 h,
  `GameClock`) puis repos, salut quand le joueur approche. Allure de marche 1,15-1,45 m/s (course
  seulement en fuite). Animations : `Idle_Upright` (bras le long du corps), `Walk_Derived`
  (marche dérivée de la course, provisoire en attendant un vrai clip Mixamo), `Run`. Double pas
  de `NPCMovement` corrigé (vitesse réelle = vitesse voulue). Plus de spawn dans l'eau peu
  profonde (points de zone filtrés ; zone sans point sec ignorée par `WorldNPCPopulator`).
- [x] BUG-20261213-133709 — Le path finding est à voir, les PNG restent souvent bloqué — Sécurity Area (248.0, 2.3, -42.8) → bugs/BUG-20261213-133709.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. `NPCMovement` : évitement par antennes
  (`ObstacleFeelers`, cherche un cap dégagé jusqu'à ±120°) + chien de garde : moins de 0,3 m de
  progrès en 2 s, ou aucun cap libre, → la destination est abandonnée et la routine en choisit une
  autre. Pas de NavMesh (monde de 8 tuiles, PNJ en Rigidbody ; voir BACKLOG).
- [x] BUG-20261213-134125 — La lampe torche n'est pas dans les mains — L'oratoire (434.2, 1.7, -410.9) → bugs/BUG-20261213-134125.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. `TorchHoldIK` (IK de main, ajouté par
  `PlayerTorch` sur l'Animator du joueur) : la main gauche monte au point de port devant l'épaule
  tant que la torche est visible, la torche reste collée à la main. IK pass activé sur
  `space_man_controller` ; l'idle du joueur passe sur `Idle_Upright` (bras le long du corps).
- [x] BUG-20261213-140914 — Les peids des PNJ sont dans le sol — Baie Medical (88.2, 3.6, -3.1) → bugs/BUG-20261213-140914.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. Les semelles des PNJ étaient 1 à 10 cm sous
  le sol (épaisseur des bottes et échelle variables). `NPCAppearance` mesure la vraie semelle
  (sommet le plus bas du maillage posé) une fois l'idle appliqué et recale le corps dessus. Au
  passage (retour utilisateur) : les pieds ne glissent plus en idle — balancement du bassin retiré
  de `Idle_Upright` et pieds plantés par IK à l'arrêt (`FootPlantIK`, PNJ et joueur).

- [x] BUG-20261213-132827 — Probleme dans la boutique des perso, allignement, lisibilité et la fenetre de rapport de bug passe derreire — Ancien Obelisque (51.2, 5.6, -141.7) → bugs/BUG-20261213-132827.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. `ShopUI` reconstruit : chaque ligne est ancrée
  aux bords (nom + étiquette ÉQUIPEMENT / description sur une ligne avec « … » / prix aligné à
  droite / bouton), plus de bloc vide à gauche ni de chevauchement. Canvas en
  `ScaleWithScreenSize` (1920x1080, suit la hauteur) : texte lisible sur écran large. Panneau
  opaque (les noms des PNJ ne transparaissent plus), hauteur ajustée au nombre d'articles.
  Fenêtre F7 : `BugReporter.PanelSortOrder` 45 → 6000 (au-dessus de tous les panneaux, sous
  les toasts 9999). Style commun `UITheme` (voir ci-dessous).
- [x] BUG-20261213-133948 — La fenetre de notif est pas très belle, avons nous moyen de faire mieux ? — L'oratoire (423.5, 20.9, -333.1) → bugs/BUG-20261213-133948.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. `NotificationManager` réécrit (API inchangée) :
  cartes sombres translucides construites en code, barre d'accent fine à gauche colorée selon
  la catégorie (zone, quête, crédits, info, succès, attention, erreur — déduite du message),
  petite étiquette en capitales + texte blanc, entrée en glissé/fondu, empilement (4 max, le
  plus récent en haut), doublons fusionnés. L'ancien `NotificationPanel` de la scène reste
  caché. Couleurs, police, tailles et durées viennent du nouveau `UITheme`
  (`Resources/UI/UITheme.asset`), aussi appliqué à la boutique, au HUD crédits, au lecteur du
  scanner de faune, au cadre de la minimap et à la fenêtre F7.
- [x] BUG-20261213-133929 — Je t'avais pas retransmis les textures des brindilels au sol ? — L'oratoire (391.5, 11.3, -332.6) → bugs/BUG-20261213-133929.md
  — **Corrigé (à valider en jeu)**, 2026-12-13. Cause réelle : ce ne sont pas les brindilles
  (RealSticks.mat / RealSticks_TerrainBlend.mat ont bien l'albedo, la normal map et la mask
  map importés de l'utilisateur). Les formes grises en étoile au pied du géant sont les
  **racines apparentes** `JungleRootsExposed` : leur texture générée
  (`JungleRootsExposed_BaseColor.png`) est lisse et gris-taupe, sans grain d'écorce.
  Correctif : la **source** `Assets/Models/Props/Nature/JungleRootsExposed/JungleRootsExposed.mat`
  passe sur l'écorce du tronc (`BarkGiant_BaseColor` / `BarkGiant_Normal`). Le jumeau
  `JungleRootsExposed_TerrainBlend.mat` se resynchronise depuis cette source (TerrainBlendTwins),
  donc une reconversion n'écrase pas le correctif. Plan B : textures RealSticks. Appliqué
  pendant le créneau éditeur « forest ».
