# ASSET_INVENTORY — Claudius

> **But :** inventaire de tous les props et assets 3D disponibles, pour planifier les lieux
> (hameaux, saynètes de bord de chemin, points d'intérêt).
> **Date du relevé :** 2026-12-14 (relevé sur fichiers, sans ouvrir Unity) ; mis à jour le 2026-12-15
> (dinosaures, ptérodactyle, selle, lanterne à main, clôture basse, abri en bois, ménage des vieux arbres).
> **Règle :** mettre à jour à chaque ajout de pack ou d'asset généré.
> **Règle vitrine :** relancer la vitrine à chaque ajout d'assets, menu
> `Tools/Claudius/Docs/Construire la scène vitrine` (puis ranger ce qui tombe dans « À classer »).
> Style jugé d'après les noms, textures et tailles de maillage : à confirmer à l'œil en scène.

## Lecture rapide

- 18 packs importés le 2026-12-14 (15:11-15:20), directement sous `Assets/`, environ 2,3 Go.
- **Rendu rose (Built-in) à convertir :** Alstra Infinite, Crates And Barrels, Easy3D,
  Gardening Tools, LowPolyMedievalPropsLite, MedievalTavernPack, Project1 (forge),
  RawWoodenFurnitureFree, RockFREE, project (paniers), Ata Khani (shader maison Built-in).
- **HDRP seul, à refaire en URP :** Dzeruza (falaises).
- **Déjà URP :** 3D Game Kit Clay Pot, APOO_GLB_bottle, Dnk_Dev, ithappy, RPG MEDIEVAL PROPS
  (dossier URP), RainFall BenchAsset (dossier URP).
- **Hors ton :** ithappy (armes à feu), LowPolyMedievalPropsLite et Alstra Infinite (trop
  cartoon), Easy3D (stylisé, à juger en scène).

Shaders rencontrés : `933532a4…` = URP Lit ; `6e4ae406…` = HDRP Lit ; `fileID 46` = Built-in
Standard ; `fileID 45` = Built-in Standard (Specular setup) ; `fileID 47` = Built-in Autodesk
Interactive ; `0e9d5a90…` = URP Autodesk Interactive (shader graph) ; `fileID 106` = skybox.

Toutes les textures ont `maxTextureSize: 2048` à l'import (sauf RockFREE, en partie 1024) :
les sources 4K pèsent sur le disque et le dépôt, pas sur le build.

## 1. Packs importés le 2026-12-14

Dossiers et scènes trouvés en plus de la liste attendue :
- `Assets/_TerrainAutoUpgrade/` (3 `.terrainlayer`, créé à 15:16) : généré par Unity à l'import
  de la scène de démo de **RockFREE** (noms `Terr_Cliff_Rock`, `Terr_Dirt`, `Terr_Grass`).
- `Assets/Scenes/Overview.unity` : scène de démo de **ithappy / Weapons FREE** (d'après son
  `.meta`), posée dans le dossier des scènes du jeu.
- `Project1/` = **Blacksmith's Tools** de KristianDeLeon.
- `project/` = **3D model Pack Baskets**.

### 3D Game Kit Clay Pot
- `Assets/3D Game Kit Clay Pot/` · 7 prefabs · 197 Mo
- **Contenants :** `pot1`, `pot2 `, `pot3`, `pot4`, `pot5`, `pot6`, `pot7 ` (deux noms ont une
  espace finale).
- **Style :** PBR réaliste (jeux de textures base/normal/metal/roughness/height). Dans le ton.
- **Pipeline :** 7 matériaux URP (Autodesk Interactive, shader graph URP) + 1 skybox de démo.
- **Collisions / LOD :** MeshCollider sur les 7, pas de LOD.
- **Lourd :** 25 textures 4096 px (jusqu'à 21 Mo pièce), 1 scène de démo (`Scenes/Asset.unity`).

### APOO_GLB_bottle
- `Assets/APOO_GLB_bottle/` · 10 prefabs · 16 Mo
- **Bouteilles :** verre `GLB_Bottle_Glass_L_01/02`, `GLB_Bottle_Glass_S_01/02` ; étiquetées
  `GLB_Bottle_Labeled_S_01/02` ; clissées d'osier `GLB_Bottle_Wicker_L_01/02`,
  `GLB_Bottle_Wicker_S_02_01/02`.
- **Style :** PBR réaliste. Les bouteilles clissées sont dans le ton ; étiquettes à vérifier.
- **Pipeline :** 10 matériaux URP Lit.
- **Collisions / LOD :** aucun collider, pas de LOD.
- **Lourd :** textures 2048 px, 1 scène de démo.

### Alstra Infinite (Tool Set - PolyPack)
- `Assets/Alstra Infinite/Tool Set - PolyPack/` · 6 prefabs · 1 Mo
- **Outils :** `AxeV1`, `HammerV1`, `HoeV1`, `PickAxeV1`, `ScytheV1`, `SpadeV1`.
- **Style :** low-poly à palette (une texture 256 px). **Trop cartoon** pour le ton réaliste.
- **Pipeline :** 3 matériaux Built-in Standard (rose).
- **Collisions / LOD :** MeshCollider sur les 6, pas de LOD.
- **Lourd :** rien ; 1 scène de démo (`Scene/Showcase.unity`).

### Ata Khani (Modular Sewer Props)
- `Assets/Ata Khani/Modular Sewer Props/` · 28 prefabs · 75 Mo
- **Tonneaux et caisses :** `Barrel_B_01` à `05`, `Barrel_Box_01` à `03`, `Box_A_01` à `03`,
  `Box_B_01`.
- **Bois de chantier :** `Ladder_A`, `Ladder_B`, `Scaffold_01` à `04`, `Wooden_Plank_01` à `05`.
- **Éclairage :** `Lamp_Hanging_2M/4M/6M`, `Lamp_Wall_01/02` (texture émissive ; type de lampe
  à vérifier, peut être électrique donc hors ton).
- **Style :** PBR réaliste, ambiance chantier et égout. Bois utilisable pour la récupération.
- **Pipeline :** 3 matériaux sur un shader maison **Built-in** (`BRP_MaskMap`, dont 1
  transparent) : rose en URP. Le pack fournit `Shaders/URP_MaskMap.shadergraph`.
- **Collisions / LOD :** MeshCollider sur les 28, LODGroup sur 25.
- **Lourd :** un seul FBX de 22,7 Mo pour tout le pack ; normal map de 18,7 Mo ; 1 scène de
  démo ; 1 script `SelectionBase.cs` porté par les 28 prefabs (ne pas le supprimer, sinon
  « script manquant »).

### Crates And Barrels Pack Volume 1 - Free Version
- `Assets/Crates And Barrels Pack Volume 1 - Free Version/` · 5 prefabs · 12 Mo
- **Contenants :** `Prefab_BigBarrel_color01`, `Prefab_SmallBarrel_color01`,
  `Prefab_BigCrate_color01`, `Prefab_SmallCrate01_color01`, `Prefab_SmallCrate02_color01`.
- **Style :** PBR réaliste (1 atlas 1024 px). Dans le ton.
- **Pipeline :** 1 matériau Built-in Standard (rose).
- **Collisions / LOD :** aucun collider, pas de LOD.
- **Lourd :** rien ; 1 scène de démo, `manual.txt`.

### Dnk_Dev (RockPack)
- `Assets/Dnk_Dev/RockPack/` · 3 prefabs · 133 Mo
- **Rochers :** `P_Rock_01`, `P_Rock_02`, `P_Rock_03`.
- **Style :** PBR réaliste. Dans le ton.
- **Pipeline :** 4 matériaux URP Lit.
- **Collisions / LOD :** aucun collider, pas de LOD.
- **Lourd :** 9 textures TGA 2048 px de 16 Mo pièce ; scène `Demo.unity` avec
  `LightingData.asset` et sonde de réflexion.

### Dzeruza (CliffStonePackL)
- `Assets/Dzeruza/CliffStonePackL/` · 65 prefabs · 273 Mo
- **Falaises (24) :** `SM_Cliff_L1` à `L4`, chacune en 6 finitions.
- **Blocs de falaise (36) :** `SM_CliffStone_L5` à `L10`, chacun en 6 finitions.
- **Tas (2) :** `SM_CliffStone_L9_SS_Mossy_Pile1`, `Pile2`.
- **Herbe (3) :** `SM_Grass1`, `SM_Grass2`, `SM_Grass3`.
- Finitions : `SR` (semi-réaliste) ou `SS` (semi-stylisé) × `Grey`, `Mossy`, `Orange`. Seuls
  les `SS_Mossy` sont des prefabs de base, les autres sont des variantes. 10 maillages de roche
  seulement.
- **Style :** prendre les `SR` (semi-réaliste) pour le ton ; les `SS` sont plus stylisés.
- **Pipeline :** 7 matériaux **HDRP Lit**, aucune version URP fournie.
- **Collisions / LOD :** aucun collider, pas de LOD.
- **Lourd :** 18 textures 4096 px (normal de 34,8 Mo), 2 scènes de démo, 2 profils de volume
  HDRP, textures de terrain de démo, 1 PDF.

### Easy3D (Stylized Farm Asset Pack - Small)
- `Assets/Easy3D/Stylized Farm Asset Pack - Small/` · 16 prefabs · 45 Mo
- **Clôtures :** `Fence`, `Fence Broken`, `Fence Fixed` ; pièces `Fence_Fix`, `Fence_Post_1`,
  `Fence_Post_2`, `Fence_Rail_Bottom`, `Fence_Rail_Top`.
- **Outils :** `Pitchfork`, `Rake`.
- **Panneaux :** `Wooden Sign`, `Wooden Sign - Farm`, `Wooden Sign - Town` (texte anglais sur
  les deux derniers).
- **Divers :** `Wheel` (roue de charrette), `Small Stone`, `Small Leaves`.
- **Style :** stylisé, textures peintes 2048 px. Plus doux que réaliste : à juger en scène
  à côté des props existants, sans doute acceptable de loin (clôtures, roue).
- **Pipeline :** 8 matériaux Built-in Standard (rose).
- **Collisions / LOD :** colliders sur 10 des 16 (pièces de clôture, pierre, roue, panneaux) ;
  aucun sur `Fence`, `Fence Broken`, `Fence Fixed`, `Pitchfork`, `Rake`, `Small Leaves` au
  premier niveau (les clôtures assemblées peuvent hériter de leurs pièces, à vérifier).
  Pas de LOD.
- **Lourd :** rien ; 1 scène de démo.

### Gardening_Tools_Pack_26_PBR_objects
- `Assets/Gardening_Tools_Pack_26_PBR_objects/` · 26 prefabs · 16 Mo
- **Outils des champs :** `Pitchfork_001` à `003`, `Rake_001` à `003`, `Shovel_001` à `003`,
  `Scythe_001`, `Scythe_002`, `Sickle_001`, `Broom_001` à `003`.
- **Outils d'atelier :** `Axe_001`, `Axe_002`, `Hammer_001` à `003`, `Saw_001`, `Saw_002`,
  `Pincers_001`, `Knife_001` à `003`.
- **Style :** PBR réaliste (1 atlas 1024 px). Dans le ton.
- **Pipeline :** 1 matériau Built-in Standard (rose).
- **Collisions / LOD :** MeshCollider sur les 26, pas de LOD.
- **Lourd :** rien ; 1 scène de démo.

### LowPolyMedievalPropsLite
- `Assets/LowPolyMedievalPropsLite/` · 48 prefabs · 5 Mo
- **Contenants :** `Barrel_01`, `Box_01`, `Bucket_01`, `Bag_01`, `Jug_01` à `04`,
  `Bottle_01` à `03`.
- **Vaisselle :** `Cup_01`, `Cup_02`, `Plate_01` à `04`, `Wineglass_01`.
- **Nourriture :** `Food_01` à `06`.
- **Mobilier :** `Furniture_01` à `03`, `Carpet_01`, `Stairs_01`.
- **Feu et lumière :** `Candle_01` à `03`, `Fire_01`, `Firewood_01`, `FX/FX_Fire_01`.
- **Extérieur :** `Fence_01`, `Fence_02`, `Pointer_01` à `03` (poteaux indicateurs),
  `Stone_01`, `WoodPlank_01` à `03`.
- **Divers :** `Axe_01`, `Coin_01` à `03`.
- **Style :** low-poly à palette. **Trop cartoon** pour le ton réaliste.
- **Pipeline :** 3 matériaux Built-in Standard (rose). Deux `.unitypackage` de conversion
  (URP et HDRP) sont dans le dossier.
- **Collisions / LOD :** BoxCollider sur 47 des 48, pas de LOD.
- **Lourd :** rien ; 2 scènes de démo, 2 `.unitypackage`.

### MedievalTavernPack
- `Assets/MedievalTavernPack/` · 44 prefabs · 307 Mo
- **Architecture (24) :** `Column_01/02`, `Door_01/02`, `Floor_01/02`, `Window_01/02`,
  `Fireplace_01/02` et murs `Wall_01`, `Wall_door_01/02`, `Wall_frame_01`, `Wall_window_01/02`,
  chacun en `_cast` (enduit) et `_stone` (pierre).
- **Mobilier (13) :** `Table_01/02`, `Chair_01/02`, `Stool_01/02`, `Cupboard_01/02`,
  `Bar_01_mod`, `Bar_01_corner`, `Bar_02_mod`, `Bar_02_corner`, `Lamp_01`.
- **Ornements (4) :** `Axe_01`, `Barrel_01`, `Chandelier_01`, `Shield_01`.
- **Vaisselle (3) :** `Glass_01`, `Jug_01`, `Plate_01`.
- **Style :** PBR réaliste, médiéval. Mobilier dans le ton ; l'architecture est plus « taverne
  de pierre » que hutte de colon (cheminées et portes utiles quand même).
- **Pipeline :** 42 matériaux Built-in Standard (Specular setup) (rose).
- **Collisions / LOD :** BoxCollider sur 43, 1 collider capsule ou sphère sur le dernier.
  Pas de LOD.
- **Lourd :** 74 textures 2048 px (normales de 7 à 8 Mo), 2 scènes de démo.

### Project1 = Blacksmith's Tools (KristianDeLeon)
- `Assets/Project1/KristianDeLeon/Props/Blacksmith's_Tools/` · 6 prefabs · 353 Mo
- **Forge :** `Anvil`, `Hammer`, `Log` (billot), `TongA`, `TongB`, `TongC`.
- **Style :** PBR réaliste. Dans le ton (forge).
- **Pipeline :** 1 matériau Built-in Standard (rose). Le pack fournit
  `AlternativePipeline/Blacksmith's_Tools_URP.unitypackage`.
- **Collisions / LOD :** aucun collider, pas de LOD.
- **Lourd :** 8 textures 4096 px (normal de 64,7 Mo, base color de 45,4 Mo) ; deux
  `.unitypackage` de 105 et 98 Mo (203 Mo à eux deux) ; 1 scène de démo.

### RPG MEDIEVAL PROPS
- `Assets/RPG MEDIEVAL PROPS/` · 50 prefabs (25 objets × 2 pipelines) · 625 Mo
- Utiliser uniquement `UNIVERSAL RENDER PIPELINE/Prefabs/`.
- **Contenants :** `Barel1`, `Barel2Open`, `Bucket`, `BucketLarge`, `Crate1`, `Crate2`,
  `Crate2Open`, `Trunk` (c'est une **souche d'arbre**, pas un coffre : vu dans la vitrine).
- **Outils :** `Axe1`, `Hammer`, `Pickaxe`.
- **Clôtures et bois :** `Fence1`, `Fence2`, `FencePost`, `PlanksPile`, `Rope`.
- **Roches :** `Rock`, `RockMedium`, `RockBig`.
- **Végétation :** `Dandelion`, `LongGrass`.
- **Divers :** `Anchor` (ancre), `CrystalCluster1`, `CrystalCluster3`, `CrystalCluster4`
  (cristaux : usage à décider, minéral alien possible).
- **Style :** PBR réaliste, un jeu de textures 2048 px par objet. Dans le ton.
- **Pipeline :** 25 matériaux URP Lit + 25 HDRP Lit (doublon complet).
- **Collisions / LOD :** MeshCollider sur 22 des 25 (manquent `CrystalCluster1`, `Dandelion`,
  `LongGrass`), pas de LOD.
- **Lourd :** 177 textures 2048 px ; tout le dossier `HD RENDER PIPELINE/` est un doublon
  (environ la moitié des 625 Mo) ; 2 scènes de démo, 2 PDF.

### RainFall BenchAsset
- `Assets/RainFall BenchAsset/` · 12 prefabs (6 objets × 2 pipelines) · 87 Mo
- Utiliser uniquement `URP/Prefabs/`.
- **Bancs et rondins :** `WoodenBench`, `LogBench`, `Log`, `HalfLog`, `SmallHalfLogFirst`,
  `SmallHalfLogSecond`.
- **Style :** PBR réaliste. Très bien dans le ton (bancs en rondins).
- **Pipeline :** 3 matériaux URP Lit + 3 HDRP Lit.
- **Collisions / LOD :** aucun collider ; LODGroup sur 5 des 6 prefabs URP (pas sur `Log`).
- **Lourd :** textures 2048 px (normales de 7 à 9 Mo) ; dossier `HDRP/` en doublon ; 2 scènes.

### RawWoodenFurnitureFree
- `Assets/RawWoodenFurnitureFree/` · 6 prefabs · 10 Mo
- **Mobilier :** `BedSingle01emptyV1` (cadre de lit vide), `Cabinet04`, `Chair02v2`,
  `Stool01v1`, `Table01v2`, `Table02`.
- **Style :** bois brut, textures 1024 px. Dans le ton.
- **Pipeline :** 7 matériaux Built-in Standard (rose).
- **Collisions / LOD :** aucun collider, pas de LOD.
- **Lourd :** rien ; 1 scène de démo.

### RockFREE
- `Assets/RockFREE/` · 6 prefabs · 129 Mo
- **Rochers :** `rock1_LOD0` à `rock6_LOD0` (dans `LODGroups/`).
- **Style :** réaliste, textures 1024 px. Dans le ton.
- **Pipeline :** 7 matériaux Built-in Standard (rose) + 1 skybox.
- **Collisions / LOD :** LODGroup sur les 6, BoxCollider sur 5.
- **Lourd :** `rockFree/LightingData.asset` de 22,7 Mo, textures de terrain en PSD de 11 à
  13 Mo, skybox, scène `rockFree.unity`. A créé `Assets/_TerrainAutoUpgrade/`.

### ithappy (Weapons_FREE)
- `Assets/ithappy/Weapons_FREE/` · 12 prefabs · 4 Mo
- **Armes blanches :** `axe_001`, `knife_001`, `baseball_bat_001`, `hockey_stick_001`.
- **Armes à feu :** `pistol_001`, `pistol_drum_001`, `rifle_001`, `rifle_magazine_001`,
  `shotgun_001`, `shotgun_handguard_001`, `sight_001`, `sniper_rifle_001`.
- **Style :** low-poly à palette, armes modernes. **Hors ton** (armes à feu et cartoon).
- **Pipeline :** 1 matériau URP Lit.
- **Collisions / LOD :** MeshCollider sur les 12, pas de LOD.
- **Lourd :** rien ; 2 `.unitypackage` de conversion ; scène de démo posée dans
  `Assets/Scenes/Overview.unity`.

### project = 3D model Pack Baskets
- `Assets/project/3D model Pack Baskets/` · 6 prefabs · 23 Mo
- **Paniers :** `Basket_01`, `Basket_02`, `Basket_03`, chacun en `_dark` et `_light`.
- **Style :** PBR réaliste (osier). Dans le ton.
- **Pipeline :** 2 matériaux Built-in Autodesk Interactive (rose).
- **Collisions / LOD :** aucun collider, pas de LOD.
- **Lourd :** textures 2048 px ; 1 scène de démo.

## 2. Sources existantes

### Prefabs du projet
- `Assets/Prefabs/Props/Rustic/` (22) : `Forge_Shelter`, `Granary_Raised`, `Grange_Barn`,
  `Healer_Corner`, `Herbalist_Workshop`, `Poste_Pontoon`, `Poste_Watchtower`,
  `Hamlet_BarrelsBaskets`, `Hamlet_Chimney`, `Hamlet_CookTripod`, `Hamlet_HideRack`,
  `Hamlet_Palisade4m`, `Hamlet_VegBed`, `Hamlet_WallLantern`, `Prop_Cart`, `Prop_CratesSacks`,
  `Prop_Firewood`, `Prop_HayBales`, `GlowMushrooms`, `MushroomTree_Giant`, et depuis le 2026-12-15 :
  `Hand_Lantern` (lanterne à main des PNJ la nuit, 0,32 m, même famille que la murale ; pendue par
  `NPCToolProps.lantern`) et `Hamlet_LowFence2m` (clôture basse de 2 m, deux poteaux, deux lisses
  ligaturées ; pas encore posée dans le monde). `Grange_Barn` a maintenant un intérieur ouvert
  (plancher, entraits), aménagé en salle commune par « Interior dressing - Place (barn hall) ».
- `Assets/Models/Props/Rustic/Saddle/` : `LeatherSaddle.fbx` (selle de cuir, PBR, textures base /
  normal / métal-lissage). Modèle seul, pas encore de prefab ; source `ArtSource/Props/Rustic/Saddle/`.
- `Assets/Prefabs/Props/Fishing/FishingRod` (2026-12-15) : canne à pêche en bois à moulinet, 2,3 m,
  624 triangles, modèle `Assets/Models/Props/Fishing/FishingRod.fbx` (source
  `ArtSource/Fishing/FishingRod/`). Tenue par le joueur et les PNJ pêcheurs via **une seule**
  référence, `NPCToolProps.rod`. Style peint « stylisé », et licence **CC-BY-NC 4.0** (« Stylized
  fishing rod | Sea Land », Vladislav Horiainov) : à remplacer avant toute sortie commerciale.
- Ponton de pêche posé dans `Game.unity` le 2026-12-15 : racine `FishingPontoon` (un `Poste_Pontoon`
  et deux `FishingPost`), à la rive du hameau de la Maison du charpentier (Gué de la rivière).
- `Assets/Prefabs/Props/Nature/` (27) : `Cliff_Ledge`, `Cliff_Slab`, `Cliff_Spire`,
  `Cliff_StrataBand`, `JungleLogFallen`, `JungleMossSlab`, `JungleRibcage`,
  `JungleRiverStones`, `JungleRootsExposed`, `JungleStrataRock`, `JungleStump`,
  `RealStickPile`, `RealStick_1` à `9`, `RealStone_1` à `6`.
- `Assets/Prefabs/Props/Nature/Skeleton/` (7) : `Bone_LegBones`, `Bone_Ribcage`,
  `Bone_Scatter`, `Bone_SkeletonFull`, `Bone_Skull`, `Bone_SkullSunk`, `Bone_TailChain`.
- `Assets/Prefabs/Props/Paths/` (8) : `PathFlag_A/B/C`, `PathLeafLitter_A`, `PathPaving_A`,
  `PathStep_A/B/C`.
- `Assets/Prefabs/Buildings/Settler/` (4) : `SettlerHut_Round`, `SettlerHut_Stilts`,
  `SettlerLanternPost`, `SettlerShelter_Tin` (refait le 2026-12-15 en abri de planches et chaume, plus
  de tôle ; le nom est gardé pour les GUID).
- `Assets/Prefabs/Buildings/` (3 + 1) : `Celtic_Stone_Cross_…`, `Gothic_stone__Sarcophagus_…`,
  `Stone_Obelisk_Monumen_…`, `Magic Tower/Magic_tower`.
- `Assets/Prefabs/World/Campfire/` (1) : `Campfire`.
- `Assets/Prefabs/Vegetation/` : `Imported` (6 : `Pyrrosia_A/B/C`, `RealTree_A/B/C`),
  `Jungle` (14 : `JungleBoulder`, `JungleBush`, `JungleCycad`, `JungleFernBlue/Low/Tall`,
  `JungleFiddlehead`, `JungleGiant`, `JungleGunnera`, `JungleHorsetail`, `JungleMossClump`,
  `JunglePalm`, `JungleRockCluster`, `JungleTreeFern`), `Generated` (67 prefabs `_TR` pour le
  terrain : herbes, fougères, buissons, bâtons, pierres, rochers, plantes alien).
- Autres dossiers de prefabs : `Rocks` (37), `Plants/Jungle` (`Plant alpha 1-6`),
  `Creatures` (8 + 3 volants, voir ci-dessous), `Quest` (7), `Vehicles` (`Shuttle`), `Water` (`Waterfall`).
- **Faune, `Assets/Prefabs/Creatures/`** (modèles dans `Assets/Models/Dinosaurs/<nom>/` : FBX animé,
  contrôleur d'animation, textures base / normal / métal-lissage) : `TRex`, `Velociraptor`,
  `Brachiosaurus` (remplacés le 2026-12-15), `Ankylosaurus`, `Protoceratops`, `Triceratops` (nouveaux),
  plus `Bear` et `Rabbit`. Volants dans `Creatures/Flyers/` : `Pterodactyl` (nouveau, modèle dans
  `Assets/Models/Fauna/Pterodactyl/`), `Pterosaur`, `SmallBird`.
- Supprimés le 2026-12-15 (aucune référence, validé par l'utilisateur) : `Prefabs/Trees/` (64 vieux
  arbres), `Prefabs/Plants/Plane.*` (11), `Terrain/WorldGame_Original.asset`. Copie de secours hors
  dépôt : `Library/ClaudiusDev/DeletedAssets_2026-12-15/`.

### Assets/AssetsStore/
| Pack | Contenu | Note |
|---|---|---|
| `3D_Sci-fi_ET_plants_ed_02` | 4 plantes alien (URP, HDRP, Built-in) | Admis (plantes alien) |
| `ArvisMag_Assets` | `SpaceShuttle_01` | Sci-fi, sert à l'épave seulement |
| `Blink` | 19 FBX d'animaux, aucun prefab | Faune |
| `Cartoon Animal Pack 01` | 7 animaux (chat, vache, cochon…) | **Hors ton** (cartoon) |
| `Columns ancient  ruins` | 13 prefabs : colonnes, murs, cubes et panneaux de pierre | Ruines, dans le ton |
| `FreeAnimatedSpaceMan` | 1 astronaute animé | **Hors ton** (sci-fi) |
| `IgniteCoders` | `WaterBlock_50m`, shader d'eau | Utilisé pour l'eau |
| `JC_StylizedRocks_Lite` | `SM_Rocks_01` à `05` | Stylisé, URP |
| `Megapoly.Art` (Vintage Controls) | 68 prefabs : boutons, jauges, pupitres | **Hors ton** (sci-fi) |
| `Rabbits` | 4 FBX de lapins | Faune |
| `RockBlobs` | 6 FBX de roches, aucun prefab | Matériau Built-in |
| `Rocks and Boulders 2` | 48 prefabs de rochers, avec LOD | Réaliste, 386 Mo |
| `Sci-Fi Styled Modular Pack` | 152 prefabs : couloirs, portes, batteries | **Hors ton** (sci-fi) |
| `TerrainSampleAssets` | 20 prefabs d'herbes, fougères, buissons | Réaliste, 1,9 Go |

## 3. Par usage

| Besoin | Meilleurs assets | Remarque |
|---|---|---|
| Croix de tombe | `Celtic_Stone_Cross_…` (existant) | **Aucune croix en bois** ; à assembler avec `Wooden_Plank_*` |
| Borne, jalon | `PathFlag_A/B/C`, `Stone_Obelisk_…` | **Aucune borne de pierre dédiée** |
| Poteau indicateur | Easy3D `Wooden Sign` (sans texte) | `Pointer_01-03` trop cartoon |
| Ferraille rouillée | RPG `Anchor` | **Aucun asset de ferraille** (tôles, débris d'épave) |
| Charrette | `Prop_Cart` (existant) ; roue seule : Easy3D `Wheel` | |
| Tonneaux | Crates And Barrels `BigBarrel`, `SmallBarrel` ; RPG `Barel1`, `Barel2Open` ; Ata Khani `Barrel_B_01-05` ; Tavern `Barrel_01` | |
| Caisses | Crates And Barrels `BigCrate`, `SmallCrate01/02` ; RPG `Crate1`, `Crate2`, `Crate2Open` ; Ata Khani `Box_A_*`, `Box_B_01` | |
| Seaux | RPG `Bucket`, `BucketLarge` | |
| Bancs | RainFall `WoodenBench`, `LogBench`, `HalfLog` | |
| Tables, chaises, tabourets | RawWooden `Table01v2`, `Table02`, `Chair02v2`, `Stool01v1` ; Tavern `Table_01/02`, `Chair_01/02`, `Stool_01/02` | |
| Armoires | RawWooden `Cabinet04` ; Tavern `Cupboard_01/02` | |
| Lits | RawWooden `BedSingle01emptyV1` | Cadre vide : **aucune literie** (paillasse, peau) |
| Pots et jarres | Clay Pot `pot1` à `pot7` ; Tavern `Jug_01` | |
| Paniers | Baskets `Basket_01-03` dark et light ; `Hamlet_BarrelsBaskets` | |
| Bouteilles | APOO `GLB_Bottle_Wicker_*`, `GLB_Bottle_Glass_*` | |
| Vaisselle | Tavern `Plate_01`, `Glass_01`, `Jug_01` | Peu de variété |
| Outils des champs | Gardening Tools : fourches, râteaux, pelles, faux, faucille, balais | |
| Outils de forge | Blacksmith's Tools `Anvil`, `Hammer`, `TongA/B/C`, `Log` ; Gardening `Pincers_001`, `Hammer_*` ; `Forge_Shelter` | |
| Outils de bûcheron, mine | Gardening `Axe_001/002`, `Saw_001/002` ; RPG `Axe1`, `Pickaxe` | |
| Armes | Gardening `Knife_001-003`, haches ; Tavern `Axe_01`, `Shield_01` | **Aucun arc, lance, épieu, piège** |
| Rochers | Dnk_Dev `P_Rock_01-03` ; RockFREE `rock1-6` ; RPG `Rock*` ; Rocks and Boulders 2 ; `RealStone_*` | |
| Falaises | Dzeruza `SM_Cliff_L1-L4` (SR) ; `Cliff_Ledge`, `Cliff_Slab`, `Cliff_Spire`, `Cliff_StrataBand` | Dzeruza à convertir |
| Clôtures, palissades | RPG `Fence1`, `Fence2`, `FencePost` ; `Hamlet_Palisade4m`, `Hamlet_LowFence2m` ; Easy3D `Fence*` | |
| Planches, bois d'œuvre | RPG `PlanksPile` ; Ata Khani `Wooden_Plank_01-05` ; RainFall `Log` ; `Prop_Firewood` | |
| Échelles, échafaudages | Ata Khani `Ladder_A/B`, `Scaffold_01-04` | |
| Corde | RPG `Rope` | |
| Lanternes | `Hand_Lantern` (à la main), `Hamlet_WallLantern`, `SettlerLanternPost` ; Tavern `Lamp_01` (lustre-roue à bougies, à pendre au plafond), `Chandelier_01` (bougeoir de table) | Lampes Ata Khani : lampes d'égout, shader rose, hors ton |
| Faune, montures | `TRex`, `Velociraptor`, `Brachiosaurus`, `Ankylosaurus`, `Protoceratops`, `Triceratops`, `Pterodactyl` ; `LeatherSaddle.fbx` | Selle sans prefab |
| Feu, foyer | `Campfire`, `Hamlet_CookTripod`, `Hamlet_Chimney` ; Tavern `Fireplace_01/02` | |
| Nourriture | — | **Aucun asset réaliste** (`Food_01-06` trop cartoon) |
| Étal de marché | Tavern `Bar_01_mod`, `Bar_02_mod` en comptoir | **Aucun étal avec auvent** |
| Sacs, ballots | `Prop_CratesSacks`, `Prop_HayBales` | |
| Peaux, séchoirs | `Hamlet_HideRack` | |
| Potager | `Hamlet_VegBed` | |
| Ossements | `Bone_*` (7), `JungleRibcage` | |
| Puits, abreuvoir | — | **Aucun asset** |
| Barque, filets, pêche | RPG `Anchor` seulement | **Aucun asset** |
| Tente, auvent en peau | — | **Aucun asset** |
| Métier à tisser, linge | — | **Aucun asset** |

## 4. À faire avant usage

Pour tous : déplacer le dossier sous `Assets/AssetsStore/` **depuis Unity** (pour garder les
`.meta`), supprimer les scènes de démo, et vérifier le rendu en scène.

| Pack | Étapes |
|---|---|
| 3D Game Kit Clay Pot | Supprimer `Scenes/` et `Skybox_Mat`. Corriger les deux noms à espace finale. Textures 4K : réduire ou laisser plafonnées à 2048. |
| APOO_GLB_bottle | Ajouter des colliders si on doit buter dessus. Supprimer `Scenes/`. |
| Alstra Infinite | Trop cartoon : ne pas utiliser, candidat à la suppression. |
| Ata Khani | Passer les 3 matériaux sur `URP_MaskMap.shadergraph`. Garder `SelectionBase.cs`. Vérifier les lampes. Supprimer `Scenes/`. |
| Crates And Barrels | Convertir 1 matériau en URP Lit. Ajouter des colliders (5 prefabs). Supprimer `Scenes/`. |
| Dnk_Dev | Ajouter des colliders (3 prefabs). Supprimer `Demo.unity` et `Demo/`. |
| Dzeruza | Refaire les 7 matériaux en URP Lit (pas de convertisseur HDRP vers URP ; le mask map HDRP sert de carte métal/lissage et d'occlusion). Ajouter des MeshCollider. Supprimer `Scenes/`, `Volumes/`, textures de terrain de démo. Ne garder que les variantes `SR` si le stylisé ne sert pas. |
| Easy3D | Convertir 8 matériaux en URP Lit. Juger le style en scène. Colliders sur les clôtures assemblées. Supprimer `Demo/`. |
| Gardening Tools | Convertir 1 matériau en URP Lit. Supprimer `Demo_Scene/`. |
| LowPolyMedievalPropsLite | Trop cartoon : ne pas utiliser, candidat à la suppression (sinon importer le `.unitypackage` URP fourni). |
| MedievalTavernPack | Convertir 42 matériaux (Standard Specular) en URP Lit. Supprimer `Scenes/`. |
| Project1 (Blacksmith's Tools) | Convertir 1 matériau en URP Lit (ou importer le package URP fourni). Supprimer `AlternativePipeline/` (203 Mo) et la scène de démo. Ajouter des colliders (6 prefabs). Renommer le dossier. |
| RPG MEDIEVAL PROPS | Supprimer `HD RENDER PIPELINE/` (doublon) et `DEMO URP.unity`. `Trunk` est une souche (ne pas s'en servir comme coffre). Décider du sort des cristaux. |
| RainFall BenchAsset | Supprimer `HDRP/` et `Scene/`. Ajouter des colliders (6 prefabs). |
| RawWoodenFurnitureFree | Convertir 7 matériaux en URP Lit. Ajouter des colliders (6 prefabs). Supprimer `Scenes/`. |
| RockFREE | Convertir 7 matériaux en URP Lit. Supprimer `rockFree.unity`, `rockFree/` (22,7 Mo), `Textures/Skyboxes/`, les textures de terrain si inutiles, et `Assets/_TerrainAutoUpgrade/`. |
| ithappy | Hors ton : ne pas utiliser. Supprimer `Assets/Scenes/Overview.unity`. Candidat à la suppression. |
| project (Baskets) | Convertir 2 matériaux (Autodesk Interactive) en URP Lit. Ajouter des colliders. Supprimer `Demo.unity`. Renommer le dossier. |

Conversion Built-in vers URP : `Window > Rendering > Render Pipeline Converter` (Built-in to
URP, « Material Upgrade »), sur une sélection de matériaux. Les shaders maison (Ata Khani) et
HDRP (Dzeruza) ne sont pas pris par ce convertisseur.
