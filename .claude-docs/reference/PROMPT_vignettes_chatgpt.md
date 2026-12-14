# Prompt ChatGPT — vignettes « histoires » des chemins

> Copier tout le bloc ci-dessous dans ChatGPT. Joindre si possible des captures du tableau
> « Vignettes des sentiers » (https://claude.ai/artifact/RVda3uzZiNeEdg2s4uNtJm), surtout celles
> jugées faibles. Rapporter sa réponse à Claude : le format demandé se pose directement.

---

Tu es level designer et environmental storyteller sur un jeu de survie en 3D (Unity, rendu réaliste).

## Le monde

- Des colons venus des étoiles se sont écrasés sur une planète alien couverte de jungle (fougères arborescentes, palmiers, plantes et champignons lumineux), peuplée de dinosaures : raptors, T-rex, brachiosaures, ours, lapins.
- Ils vivent aujourd'hui de façon **rustique** : bois, pierre, peaux, terre cuite, corde, outils forgés. Aucune technologie visible, sauf des morceaux récupérés sur l'épave de leur navette, devenus de la ferraille.
- 10 hameaux de huttes reliés par environ 28 km de sentiers : grands chemins, sentiers secondaires et sentes de gibier. Lieux nommés : La Grange, l'Herboristerie, la Maison du Charpentier, Le Perche, le Poste de garde, le Temple, l'Ancien Obélisque, la Vallée des ossements, la Clairière des fougères, la Cascade des rapides, l'épave de la navette.
- Le joueur chasse, boit, mange, dort et parle aux PNJ.

## Ce que je veux

Le long des chemins, de petites scènes (« vignettes ») de 3 à 10 objets. Chacune raconte une histoire : **pourquoi c'est là, comment c'est arrivé**. Une même histoire peut se répéter à plusieurs endroits.

Règles de lisibilité, les plus importantes :
- **Lisible en 2 secondes, à 5–8 m, à hauteur d'yeux.** Un élément central de grande taille (silhouette forte), puis 2 à 6 détails qui racontent.
- Les objets **montrent un événement** : renversés, cassés, abandonnés en plein geste, traînés, rongés. Pas de rangement propre : une pile bien rangée se lit comme un étal de marché.
- Le sol raconte aussi : traces de traînée, terre retournée, herbe couchée.
- Sous le couvert de la jungle, il fait sombre : l'élément central doit être clair ou contrasté.

## Les 13 vignettes actuelles et leur bilan

| # | Vignette | Histoire | Bilan |
|---|---|---|---|
| 1 | Charrette brisée | Un charroi vers La Grange a cassé une roue dans l'ornière | À améliorer : la charrette ressemble à une caisse, pas de vraie roue |
| 2 | Cairn de sente | Les chasseurs empilent des pierres aux embranchements | Bonne |
| 3 | Cache de chasseur | Bois, peaux et provisions stockés sous un tronc | Faible : trop petite, dispersée |
| 4 | Tombe de colon | Mort pendant la première saison, enterré au bord de son chemin | Faible : minuscule, sombre |
| 5 | Campement abandonné | Prospecteurs partis en hâte, feu froid, trépied debout | Bonne |
| 6 | Carcasse rongée | Proie traînée par des raptors : territoire de chasse | Bonne |
| 7 | Passerelle rafistolée | Tronc fendu jeté sur le ruisseau, pieux et corde | Bonne |
| 8 | Borne de hameau | Pierre levée annonçant le hameau | À améliorer : trop mince, sans nom |
| 9 | Fragments d'épave traînés | Pièces de la navette tirées vers les hameaux, la plus lourde abandonnée | Faible : la porte de coque se lit comme une pierre tombale |
| 10 | Abri de pluie | Appentis à mi-chemin, bois sec laissé au suivant | À améliorer : le séchoir ressemble à un panneau |
| 11 | Offrande aux lumières | Offrande aux plantes lumineuses, superstition née ici | À améliorer : discrète de jour |
| 12 | Abattage interrompu | Arbre abattu, à moitié débité, bûcheron jamais revenu | Bonne |
| 13 | Passage de géant | Un brachiosaure a traversé la sente | Faible : se lit comme un arbre tombé |

## Ta tâche

1. **Refais les 8 vignettes « faibles » ou « à améliorer »** pour qu'elles passent le test des 2 secondes.
2. **Propose 10 nouvelles vignettes**, variées : chasse, peur des dinosaures, vie quotidienne, deuil, entraide, superstition, récupération sur l'épave, humour discret. Évite les doublons avec les 13.
3. Utilise **uniquement les props de la liste ci-dessous**, avec leur nom exact. Si un prop indispensable manque, mets-le dans « assets_manquants » avec une description courte, utilisable pour une génération 3D. N'en mets que si la scène ne tient vraiment pas sans.
4. Pour chaque vignette, donne aussi une **phrase de note de lore** facultative : ce qu'un colon aurait griffonné sur place, ou ce qu'un PNJ en dirait.

## Format de réponse (obligatoire)

Un bloc JSON par vignette, rien d'autre autour :

```json
{
  "id": "charrette_brisee",
  "nom": "Charrette brisée",
  "histoire": "Une phrase : pourquoi c'est là, comment c'est arrivé.",
  "lecture_2s": "Ce que le joueur comprend au premier coup d'œil.",
  "element_central": "Prop_Cart",
  "pieces": [
    {"prefab": "Prop_Cart", "x": 0, "z": 0, "y": -0.2, "rot_y": 15, "incl_x": 0, "incl_z": 25, "echelle": 1.0, "etat": "couchée sur le flanc, une roue côté sentier"},
    {"prefab": "Wheel", "x": 1.4, "z": -0.6, "y": 0, "rot_y": 70, "incl_x": 90, "incl_z": 0, "echelle": 1.0, "etat": "à plat dans l'herbe"}
  ],
  "sol": "ornière creusée, herbe couchée vers le sentier",
  "placement": {"type_de_sentier": "grand | secondaire | sente", "distance_hameau_m": [300, 1500], "pente_max_deg": 8, "pres_de": "eau | forêt | clairière | embranchement | gué | aucun", "copies": 5},
  "note_lore": "Morel, si tu repasses, ramène la roue de secours. — J.",
  "assets_manquants": []
}
```

Repères : x et z en mètres autour du centre de la scène (x vers la droite, z en s'éloignant du sentier) ; y est la hauteur par rapport au sol (négatif = enfoncé) ; angles en degrés. La scène tient dans un rayon de 4 m.

## Props disponibles (nom exact → description)

Bois, stockage et transport
- `Prop_Cart` → charrette à bras en bois
- `Wheel` → roue de charrette seule *(style un peu peint)*
- `Prop_CratesSacks` → caisses et sacs empilés
- `Crate1`, `Crate2`, `Crate2Open` → caisses en bois (fermées, ouverte)
- `Barel1`, `Barel2Open` → tonneaux (fermé, ouvert)
- `Barrel_B_01`…`05`, `Box_A_01`…`03` → tonneaux et caisses de chantier
- `Hamlet_BarrelsBaskets` → tonneaux et paniers groupés
- `Basket_01`, `Basket_02`, `Basket_03` → paniers d'osier
- `Bucket`, `BucketLarge` → seaux en bois
- `pot1`…`pot7` → jarres et pots en terre cuite
- `GLB_Bottle_Wicker_L_01/02`, `GLB_Bottle_Wicker_S_02_01/02` → bouteilles clissées d'osier
- `GLB_Bottle_Glass_L_01/02`, `GLB_Bottle_Glass_S_01/02` → bouteilles en verre
- `Jug_01`, `Plate_01`, `Glass_01` → cruche, assiette, gobelet
- `Rope` → rouleau de corde
- `PlanksPile` → pile de planches
- `Wooden_Plank_01`…`05` → planches seules
- `Ladder_A`, `Ladder_B` → échelles en bois
- `Scaffold_01`…`04` → éléments d'échafaudage en bois
- `Prop_HayBales` → bottes de foin

Bois de feu et forêt
- `Prop_Firewood` → stère de bûches fendues
- `RealStickPile` → fagot de branches
- `RealStick_1`…`9` → bâtons et branches seuls
- `Log`, `HalfLog`, `SmallHalfLogFirst`, `SmallHalfLogSecond` → rondins, demi-rondins
- `LogBench`, `WoodenBench` → banc en rondin, banc en bois
- `JungleLogFallen` → tronc de jungle couché, moussu
- `JungleStump` → souche
- `JungleRootsExposed` → racines arrachées
- `Trunk` → tronçon de bois scié

Outils et armes
- `Axe1`, `Axe_001`, `Axe_002` → haches
- `Pickaxe` → pioche
- `Hammer`, `Hammer_001`…`003` → marteaux
- `Saw_001`, `Saw_002` → scies
- `Shovel_001`…`003` → pelles
- `Pitchfork_001`…`003`, `Rake_001`…`003` → fourches, râteaux
- `Scythe_001/002`, `Sickle_001` → faux, faucille
- `Broom_001`…`003` → balais
- `Knife_001`…`003` → couteaux
- `Pincers_001`, `TongA/B/C` → tenailles et pinces de forge
- `Anvil` → enclume
- `Shield_01` → bouclier en bois

Feu et lumière
- `Campfire` → feu de camp (allumé, avec flammes)
- `Hamlet_CookTripod` → trépied et marmite au-dessus d'un foyer
- `SettlerLanternPost` → poteau avec lanterne
- `Hamlet_WallLantern` → lanterne murale
- `Lamp_01` → lampe à huile

Mobilier
- `Table01v2`, `Table02`, `Table_01/02` → tables
- `Chair02v2`, `Chair_01/02`, `Stool01v1`, `Stool_01/02` → chaises, tabourets
- `Cabinet04`, `Cupboard_01/02` → armoires
- `BedSingle01emptyV1` → cadre de lit vide

Clôtures, abris, signalisation
- `Fence1`, `Fence2`, `FencePost` → clôture en bois, poteau
- `Fence`, `Fence Broken`, `Fence Fixed` → clôture rustique (intacte, cassée, réparée)
- `Hamlet_Palisade4m` → section de palissade de 4 m
- `Hamlet_HideRack` → séchoir à peaux (cadre de perches et peaux tendues)
- `Wooden Sign` → panneau en bois sans texte
- `PathFlag_A/B/C` → fanions de balisage
- `PathStep_A/B/C`, `PathPaving_A` → marches, dalles de chemin
- `Hamlet_VegBed` → planche de potager

Pierre et terrain
- `RealStone_1`…`6` → pierres moyennes
- `Rock`, `RockMedium`, `RockBig` → rochers
- `P_Rock_01`…`03`, `rock1_LOD0`…`rock6_LOD0` → rochers réalistes
- `JungleMossSlab` → dalle moussue
- `JungleRiverStones` → galets de rivière
- `JungleStrataRock`, `Cliff_Ledge`, `Cliff_Slab` → roches stratifiées, rebords
- `Celtic_Stone_Cross` → grande croix de pierre sculptée
- `Stone_Obelisk` → obélisque de pierre
- `Columns ancient ruins` (colonnes, murs, blocs) → ruines anciennes

Ossements
- `Bone_Ribcage`, `JungleRibcage` → cages thoraciques
- `Bone_Skull`, `Bone_SkullSunk` → crânes (posé, à demi enfoui)
- `Bone_SkeletonFull` → squelette complet de dinosaure
- `Bone_TailChain`, `Bone_LegBones`, `Bone_Scatter` → queue, pattes, os épars

Monde alien
- `GlowMushrooms` → bouquet de champignons lumineux (brillent la nuit)
- `MushroomTree_Giant` → champignon géant
- `CrystalCluster1/3/4` → amas de cristaux (minéral alien)

Épave de la navette
- `Scrap_HullDoor` → panneau de porte de coque, métal peint, avec une plaque grise
- `Anchor` → ancre en fer

Pas de prop disponible pour : sac seul, nourriture réaliste, literie (paillasse, peau), étal avec auvent, puits, barque, filet, tente, arc, lance, piège, ferraille rouillée, croix en bois.
