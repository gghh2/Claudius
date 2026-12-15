# PROP_SWAP_PROPOSALS — Claudius

> **But :** passer en revue les visuels « maison » (primitives en code, placeholders, exports
> Blender) et proposer leur remplacement par des props des bibliothèques importées.
> **Date :** 2026-12-14. Audit hors éditeur : code, prefabs, `ASSET_INVENTORY.md` et rapport de la
> scène vitrine. **Rien n'a été comparé à l'œil en scène** : les avis de qualité sur nos exports
> Blender restent à confirmer dans la vitrine (`Tools/Claudius/Docs/Ouvrir la scène vitrine`).
> Aucun échange n'est fait : ce document est une proposition.

## Lecture rapide

- **Gain net, même rôle (5 lignes « Oui ») :** les outils des corvées des PNJ (hache, faucille,
  panier) et le foyer des villages (pierres et bûches), tous faits de cubes et de cylindres.
- **Pas de remplaçant sur disque :** lance, flèche, tente et couchage du camp, sac de mort,
  lanterne portée. Ils restent en primitives tant qu'aucun asset n'est généré ou acheté.
- **Nos exports Blender** (`Prefabs/Props/Rustic`, `Nature`, `Paths`, `Skeleton`, huttes) sont
  texturés, avec LOD et colliders : je ne propose pas de les remplacer, seulement de les
  **compléter** par endroits. À juger à l'œil.
- **Contrainte Git :** la plupart des bons packs sont hors dépôt (colonne « Git »). Tout code qui
  y pointe doit garder un repli (primitive ou prop versionné), comme `PlayerHeldWeapon` le fait déjà.

Colonne « Sans demander » : **Oui** = amélioration nette, même rôle, je le ferais d'office ;
**Œil** = demande le regard de l'utilisateur ; **—** = rien à échanger aujourd'hui.

## Tableau, classé par gain visuel

| # | Notre élément | Où (code ou prefab) | Remplacement proposé | Pourquoi | Effort | Risque | Git | Sans demander |
|---|---|---|---|---|---|---|---|---|
| 1 | Hache des corvées (cylindre + 2 cubes) | `NPCChoreTools.Axe()`, corvées Woodpile / Woodcut | `Assets/Gardening_Tools_Pack_26_PBR_objects/Prefabs/Axe_001.prefab` (ou `Axe_002`) | Outil vu de près dans la main de chaque PNJ ; PBR réaliste, URP | Code : charger un prefab comme `HeldWeaponProps` (prefab + décalage de prise + échelle), repli sur la primitive | Prise et orientation à régler par outil ; retirer le MeshCollider du prefab à l'instanciation | versionné | **Oui** |
| 2 | Faucille (cylindre + 3 cubes) | `NPCChoreTools.Sickle()`, corvée Field | `…/Gardening_Tools_Pack_26_PBR_objects/Prefabs/Sickle_001.prefab` | Idem | Même mécanisme que la ligne 1 | Idem | versionné | **Oui** |
| 3 | Grattoir à peaux (cylindre + cube) | `NPCChoreTools.Scraper()`, corvée Hides | `…/Gardening_Tools_Pack_26_PBR_objects/Prefabs/Knife_002.prefab` ou `Knife_003` | Pas de grattoir en bibliothèque ; un couteau large tient le rôle | Même mécanisme | Lecture « couteau » plutôt que « grattoir » | versionné | Œil |
| 4 | Panier de cueillette (cylindre + 2 cubes) | `NPCChoreTools.Basket()`, corvée Gather, main gauche | `Assets/project/3D model Pack Baskets/Prefabs/light/Basket_01_light.prefab` (ou `dark`) | Osier PBR réaliste | Même mécanisme ; repli obligatoire | Pack hors dépôt ; pivot et taille inconnus, à caler sur 0,3 m ; matériau converti en URP récemment, à vérifier | **ignoré** | **Oui** (avec repli) |
| 5 | Pierres du foyer (cube de ruine antique réduit à 0,22 ; signalées vert vif) | `CampfirePrefabFactory.AddStones`, prefab `Assets/Prefabs/World/Campfire/Campfire.prefab` | `Assets/Prefabs/Props/Nature/RealStone_1.prefab` à `RealStone_6` (les nôtres, scannées) ; variante : `Assets/Dnk_Dev/RockPack/Prefab/P_Rock_01..03` | Le feu est le centre de chaque hameau ; vraies pierres au lieu de cubes | Code de la fabrique + reconstruire le prefab | La fabrique dit « construit une fois, éditable ensuite » : vérifier qu'aucune retouche manuelle du prefab n'est perdue ; échelle à recaler (anneau de 0,8 m) | versionné (Dnk_Dev **ignoré**) | **Oui** |
| 6 | Bûches du foyer (4 cylindres en tipi) | `CampfirePrefabFactory.AddLogs` | `Assets/Prefabs/Props/Nature/RealStick_1..9` épaissis, ou `Assets/RainFall BenchAsset/URP/Prefabs/SmallHalfLogFirst.prefab` | Bois réel au lieu de cylindres lisses | Même passe que la ligne 5 | Les bûches traversent les flammes : garder des silhouettes simples ; RainFall hors dépôt | versionné (RainFall **ignoré**) | **Oui** |
| 7 | Cristal de quête | `Assets/Prefabs/Quest/CristalPrefab.prefab` | `Assets/RPG MEDIEVAL PROPS/UNIVERSAL RENDER PIPELINE/Prefabs/CrystalCluster1.prefab`, `3`, `4` | Amas de cristaux PBR, URP | Données : changer le maillage ou le prefab référencé | Je n'ai pas vu le maillage actuel : peut-être déjà correct ; `CrystalCluster1` n'a pas de collider | **ignoré** | Œil |
| 8 | Objet de quête par défaut (sphère Unity) | `Assets/Prefabs/Quest/DefaultItemPrefab.prefab` | Selon l'objet : `…/RPG MEDIEVAL PROPS/…/Crate1.prefab`, `Trunk.prefab`, `Assets/3D Game Kit Clay Pot/Prefabs/pot3.prefab`, `Assets/APOO_GLB_bottle/GLB_prefab/GLB_Bottle_Wicker_S_02_01.prefab` | Une sphère nue dans le monde ; un contenant rustique se lit comme « objet à ramasser » | Données pour un prefab unique ; code si l'on veut choisir selon le nom de l'objet | Les objets de quête sont générés par l'IA : un seul visuel ne colle pas à tout ; packs hors dépôt | **ignoré** | Œil |
| 9 | Terminal de quête (cube Unity, hors ton) | `Assets/Prefabs/Quest/TerminalPrefab.prefab` | `Assets/Prefabs/Props/Rustic/Healer_Corner.prefab` n'est pas un équivalent ; candidat : `…/RPG MEDIEVAL PROPS/…/Trunk.prefab` ou une pierre gravée (`Assets/AssetsStore/Columns ancient  ruins/Prefab/stone panel 1.prefab`) | Un « terminal » n'a plus sa place (retrait du sci-fi) | Données + renommage du concept (passe 2 du retrait du sci-fi) | Change le sens de l'interaction : décision de design | versionné (ruines) | Œil |
| 10 | Abri en tôle rouge et blanche (dette notée dans STATE) | `Assets/Prefabs/Buildings/Settler/SettlerShelter_Tin.prefab` | Pas d'abri équivalent ; pistes : `Assets/Prefabs/Props/Rustic/Forge_Shelter.prefab` (le nôtre), ou kit `Assets/Ata Khani/Modular Sewer Props/Prefabs/Scaffold_01..04` + `Wooden_Plank_01..05` | Hors ton à côté des huttes | Scène (beaucoup d'instances) ou nouveau modèle Blender | Ata Khani encore en matériau Built-in (28 assets roses dans la vitrine) et hors dépôt | **ignoré** | Œil |
| 11 | Coin vivres des hameaux | `Hamlet_BarrelsBaskets` (Blender), piloté par `HamletStoresDisplay` | Compléter, pas remplacer : `Assets/Crates And Barrels Pack Volume 1 - Free Version/Prefabs/Prefab_BigBarrel_color01.prefab`, pots `Assets/3D Game Kit Clay Pot/Prefabs/pot1..7` | Variété des réserves pleines | Données du `PathPropRenderer` + `HamletStoresDisplay` qui ne connaît que deux noms de prefab | Rendu instancié : il faut un maillage unique avec LOD ; les pots n'ont pas de LOD et des textures 4K | Crates versionné, pots **ignorés** | Œil |
| 12 | Tas de bois des hameaux | `Prop_Firewood` (Blender), piloté par `HamletStoresDisplay` | Garder ; variante `…/RPG MEDIEVAL PROPS/…/PlanksPile.prefab` pour les ateliers | Le nôtre est fait pour l'instanciation et l'état vide / moyen / plein | — | — | — | — |
| 13 | Caisses et sacs | `Assets/Prefabs/Props/Rustic/Prop_CratesSacks.prefab` | Garder ; variété possible avec `…/RPG MEDIEVAL PROPS/…/Crate2Open.prefab`, `Prefab_SmallCrate01_color01.prefab` | Les vignettes des sentiers utilisent déjà les caisses RPG | Données (vignettes) | — | — | Œil |
| 14 | Lanterne murale | `Assets/Prefabs/Props/Rustic/Hamlet_WallLantern.prefab` | `Assets/MedievalTavernPack/Prefabs/Furniture/Lamp_01.prefab` | Seulement si la nôtre paraît pauvre de près | Scène ou données | 7 assets Tavern restent roses dans la vitrine (lesquels : voir le rapport) ; pack hors dépôt | **ignoré** | Œil |
| 15 | Palissade | `Assets/Prefabs/Props/Rustic/Hamlet_Palisade4m.prefab` | Garder ; `…/RPG MEDIEVAL PROPS/…/Fence1.prefab`, `Fence2`, `FencePost` pour les enclos et potagers | Rôle différent (clôture basse) | Données | — | **ignoré** | Œil |
| 16 | Vieux rochers low-poly | `Assets/Prefabs/Rocks/` (37 prefabs, encore référencés dans `Game.unity`) ; `JC_StylizedRocks_Lite` (stylisé, encore référencé) | `Assets/AssetsStore/Rocks and Boulders 2/Rocks/Prefabs/` (avec LOD), `Assets/Prefabs/Props/Nature/RealStone_*`, `Assets/RockFREE/LODGroups/rock1..6_LOD0` | Roches stylisées dans un monde réaliste | Scène : remplacer les instances | Colliders et appuis du joueur changent ; à faire par zone | Rocks and Boulders versionné, RockFREE **ignoré** | Œil |
| 17 | Vieux arbres et plantes low-poly | `Assets/Prefabs/Trees/` (64), `Assets/Prefabs/Plants/` (11) | Aucun échange : **plus référencés dans `Game.unity`** | Candidats au ménage, pas au remplacement | — | Vérifier les autres références (profils de végétation) avant de supprimer | — | — |
| 18 | Pierres des ruines antiques | `Assets/AssetsStore/Columns ancient  ruins/` (très utilisé dans `Game.unity`) | Garder ; seules les pierres du foyer posent problème (ligne 5) | — | — | — | — | — |
| 19 | Lance (cylindre + cube) | `NPCChoreTools.BuildSpear()` : chasseurs (`NPCRoutine.Hunt`) et joueur (`PlayerHeldWeapon`) | **Aucun asset.** Bricolage possible : `RealStick_*` + lame de `Knife_003` | Arme principale du jeu, toujours en primitives | Asset à générer ; puis même mécanisme que la ligne 1 | — | — | — |
| 20 | Flèche et lance lancée (cylindre) | `WeaponProjectile` | **Aucun asset** | Petit et rapide : gain faible | Asset à générer | — | — | — |
| 21 | Arc, fusil en main | `PlayerHeldWeapon` : aucun visuel du tout | **Aucun asset réaliste** (le fusil d'`ithappy` est low-poly et hors ton) | — | Asset à générer | — | — | — |
| 22 | Tente et couchage du camp (cubes + cylindre) | `PlayerCamp`, repli quand `Resources/Survival/PlayerCamp` manque (il manque) | **Aucun asset** (ni tente ni literie) | Vu à chaque nuit hors village | Asset à générer, à poser dans `Resources/Survival/PlayerCamp.prefab` : le code le prend sans changement | — | — | — |
| 23 | Sac de mort (sphère + cylindre) | `DeathBag`, repli quand `Resources/Survival/DeathBag` manque (il manque) | **Aucun asset réaliste** (`Bag_01` de LowPolyMedievalPropsLite est trop cartoon) | — | Asset à générer, à poser dans `Resources/Survival/DeathBag.prefab` | — | — | — |
| 24 | Lanterne portée la nuit (sphère lumineuse) | `NPCLanterns` (pool, plafonné) | **Aucun asset de lanterne à main** ; `Lamp_01` (Tavern) est un meuble | Lu de loin comme un point chaud : suffisant | — | — | — | — |
| 25 | Faisceau des notes de lore (quad) | `LoreNote` | Rien à échanger : c'est un effet de repérage | — | — | — | — | — |
| 26 | Couteau du joueur | `PlayerHeldWeapon` + `Resources/Player/HeldWeaponProps.asset` | **Déjà fait** : `Gardening_Tools…/Knife_001.prefab` ; `NPCChoreTools.BuildKnife()` ne sert plus que de repli | — | — | — | — | — |
| 27 | Baril et seau des points d'eau | `HamletWaterPlacer` | **Déjà fait** : `RPG MEDIEVAL PROPS` `Barel2Open` + `Bucket` | — | — | Pack **ignoré** : sur une autre machine le point d'eau n'a pas de visuel | — | — |

## Ce que je ferais d'office (lignes « Oui »)

1. **Outils des corvées** (lignes 1, 2, 4) : étendre `HeldWeaponProps` (ou un asset jumeau
   `NPCToolProps`) avec un prefab, un décalage de prise et une échelle par `ChoreKind`. Les trois
   prefabs retenus sont des maillages uniques de moins de 0,1 Mo en FBX, portés par une trentaine
   de PNJ au plus : coût négligeable. À la pose : retirer les colliders, couper les ombres si
   besoin, régler la prise en Play sur un PNJ.
2. **Foyer** (lignes 5, 6) : `RealStone_*` et `RealStick_*` sont à nous, versionnés, en URP, avec
   LOD. Une seule passe dans `CampfirePrefabFactory`, puis reconstruction du prefab.

## À montrer à l'utilisateur

- Lignes 3, 7 à 11, 13 à 16 : choix de ton ou de design, ou qualité actuelle non vérifiée.
- Ligne 17 : ménage des vieux arbres et plantes (0 référence dans `Game.unity`).
- Lignes 19 à 23 : rien sur disque ; à ajouter aux demandes d'assets si l'on veut sortir des
  primitives (lance en priorité, puis tente et couchage).

## Limites de l'audit

- Usages comptés par recherche des GUID dans `Game.unity` (ordre de grandeur, pas un nombre
  d'instances).
- Pivot, échelle et densité de maillage des props de bibliothèque non mesurés : à lire dans la
  vitrine avant chaque échange.
- État URP des packs d'après le dernier rapport de la vitrine : restent roses Ata Khani (28),
  MedievalTavernPack (7), Sci-Fi Styled Modular Pack (7), Unity ParticlePack (2).

## Décisions de l'utilisateur (2026-12-15)

- **Abri en tôle (ligne 10)** : un nouvel abri en bois fait dans Blender (poteaux, toit de chaume ou de planches), dans le style des huttes. Il remplace l'abri en tôle partout.
- **Maisons** : on complète l'existant avec les pièces des packs (portes, fenêtres, cheminées en pierre, auvents), en commençant par les plus pauvres, d'après C01 et C02. Pas de reconstruction.
- **Intérieurs** : meublés seulement là où le joueur voit dedans (forge, herboristerie, auberge, échoppes).
- **Rochers stylisés (ligne 16)** : remplacés zone par zone par Rocks and Boulders 2 et RealStone, en vérifiant les appuis du joueur.
- **Objet de quête par défaut (ligne 8)** : un contenant choisi d'après le nom de l'objet (caisse, coffre, pot, bouteille en osier, sac par défaut).
- **Terminal (ligne 9)** : devient une pierre gravée des ruines, et le concept devient « inscription ».
- **Cristal (ligne 7)** : comparer d'abord dans la vitrine ; remplacer seulement s'il est pauvre.
- **Grattoir (ligne 3)** : couteau large du pack Gardening (Knife_002 ou 003).
- **Coin vivres et caisses (lignes 11, 13)** : un peu de variété, en priorité avec les packs versionnés, déclinée selon le niveau des réserves.
- **Lanterne murale (ligne 14)** : comparer d'abord, et passer la lampe Taverne en URP avant toute chose.
- **Clôtures basses (ligne 15)** : oui, autour des potagers et des enclos.
- **Ménage (ligne 17)** : supprimer les vieux arbres et plantes après avoir vérifié qu'aucun profil de végétation ni aucun script ne les utilise.
