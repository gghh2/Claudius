# Plan de retrait du sci-fi — Claudius (2026-12-13)

Base : `INVENTAIRE_scifi.md` (même dossier).

**Cadrage (précisé par l'utilisateur, 2026-12-13)** : « on est des colons (donc un univers de space
opera) sur une planète étrangère, mélange de rusticité et de dinosaures ; on est assez libres. Mais
pas de matériaux avancés (du moins pas encore). »
- **Le lore space opera RESTE** : les colons sont venus des étoiles et Zorion est une planète alien.
  On garde aussi les plantes alien lumineuses, les dinosaures et la combinaison space_man.
- **Ce qu'on retire**, c'est le **look et les objets high-tech au présent** : couloirs métalliques,
  écrans, panneaux bleus lumineux, armes à énergie, plasma, implants, scanners. La navette ne sert
  plus de véhicule utilisable.
- **« Pas encore »** : de la technologie avancée pourra arriver plus tard dans la progression du jeu.
  Aucune règle de code ni aucun prompt ne doit l'interdire définitivement. Les prompts parlent
  d'un **état présent** (« pour l'instant, la colonie n'a pas de technologie avancée »), jamais
  d'un « jamais ». Les ids et les enums restent ouverts à des ajouts.
- Les lieux techno deviennent rustiques, sans disparaître.

## Décisions de l'utilisateur (2026-12-13)

1. **Les identifiants sont renommés et migrés** grâce à la table de correspondance du § 3 :
   `grange`, `forge`, `poste_de_garde`, `herboristerie`, `maison_du_guerisseur`, `grenier`.
   Les ids d'équipement sont migrés de la même façon (§ 2).
2. **Sécurity Area** : un ponton en bois et une tour de guet sont posés **avant** le retrait des couloirs.
3. **Musique** : on garde les 6 pistes, aucune piste n'est remplacée.
4. **Nom de la planète (2026-12-14)** : « La planète nommée du premier colon qui en parle, jamais
   bien. » Aucun nom n'est codé en dur, pas même « Zorion ». Le premier PNJ qui évoque la planète
   la nomme (token `[PLANET:…]`), et ce nom est sauvegardé ; les parties existantes gardent le leur
   (save_2 « Zorathis », save_4 « Valeron »). Le nom n'est jamais bien fixé : `WorldLore.Setting`
   dit que les colons hésitent, emploient un surnom ou se chamaillent gentiment à son sujet. Les
   prompts de rôle (`*Prompts.asset`) perdent leur mention de « Zorion » (menu De-sci-fi, étape 3).

## 1. Zone par zone

| Zone actuelle (id) | Nouveau nom affiché | Nouvel id (décidé) | Supprimer | Rhabiller avec |
|---|---|---|---|---|
| Hangar (`Hangar`), 26,4,-199 | La Grange | `grange` | 2 Corridor_T, floor_3, Capacitor, storage_container_big, 2 stairs_small, **SpaceShuttle_01_metal** | grande grange ouverte (Blender), bottes de foin, charrette, enclos ; SettlerLanternPost |
| Local Ingénieur (`Local Ingénieur`), 41,6,-173, sans décor | La Forge | `forge` | — (description « vaisseaux » à réécrire) | forge ouverte + cheminée, enclume, soufflet, tonneau de trempe (Blender) ; sortir l'objet de `Manager/QuestZoneManager` vers `World3D` |
| Sécurity Area (`Sécurity Area`), 249,2,-43, **sur l'eau** | Le Poste de garde | `poste_de_garde` | 2 Corridor_I, Corridor_T, ControlTable_1, Unit3 | ponton de bois à garde-corps + tour de guet sur pilotis (Blender), palissade ; torches |
| Laboratoire Principal, -100,4,-58 | L'Herboristerie | `herboristerie` | 3 cubes gris placeholders | séchoirs à plantes, établi avec mortier, jardin de plantes alien lumineuses (pack gardé) |
| Baie Medical, 94,4,-5 | La Maison du guérisseur | `maison_du_guerisseur` | bed (sci-fi) | SettlerHut_Round + lit de paille, chaudron, séchoir (Blender) |
| Entrepot, 28,0,-62 | Le Grenier | `grenier` | storage_container_big_metal | grenier sur pilotis (variante SettlerHut_Stilts), caisses, tonneaux, sacs (Blender) |
| Maison (`Maison`) | inchangé (optionnel : « Les Cabanes », `les_cabanes`) | — | — | remplir la description vide « Description de la zone pour l'IA » |
| Marché (`Marché`), sans décor | inchangé | — | — | étals en bois, auvents (Blender) ; sortir de `Manager` vers `World3D` |
| Le Perche (type `Laboratory`) | inchangé | — | — | passer le type à `Ruins` ou `Residential` (zone de repli) |
| Temple, Labyrinthe | inchangé | — | — | corriger « extraterresstre » dans la description |
| Navette `Shuttle` (racine), 23,38,-238 | — | — | objet entier | rien : la spec survie prévoit le campement mobile du joueur (tente) |
| `World3D/Materials_Test` (9 cubes) | — | — | tout | rien |

Le `ZoneType` (enum C#) **ne change pas** : il est sérialisé par index dans la scène. Seuls changent
les libellés vus par l'IA et le joueur (voir § 3).

Métiers (`NPCWorkplaces`, `WorldNPCPopulator`) : Grange → palefrenier, charretier, bouvier ;
Forge → forgeron, charron, rétameur ; Poste de garde → garde, guetteur, milicien ;
Herboristerie → herboriste, naturaliste, botaniste ; Guérisseur → guérisseur, rebouteux, sage-femme ;
Grenier → intendant, meunier. Retirer pilote, navigateur, électricien, technicien, xéno-.

## 2. Code et données à retirer ou réécrire

**Navette** (aucune donnée de sauvegarde → pas de migration) :
retirer l'objet de scène, puis les appels `ShuttlePilot.PlayerIsPiloting` dans les 15 fichiers listés,
`NPCWorldEventKind.ShuttleLanding` et `NPCRoutine.shuttleWatchDistance`, `AmbienceProfile.pilotingDuck`,
`MapExplorationTracker` (révélation en vol), puis supprimer `World/ShuttlePilot.cs`, `World/Shuttle/`,
`Prefabs/Vehicles/`, `Models/Vehicles/Shuttle/`. Éditeur : ancre `"Shuttle"` de
`VegetationScatterProfile` et `pathExtraPointNames` de `WorldPopulationSettings`.
*Piste ouverte, à proposer à l'utilisateur (pas une décision)* : plus tard, le vaisseau de la
colonie pourrait revenir comme **épave ou relique**, un ancrage du lore (lieu à explorer, souvenirs
des PNJ). Pour garder cette porte ouverte, archiver le modèle ARES hors build plutôt que le détruire.

**Équipement** (ids sauvegardés → alias au chargement) :
| Ancien id | Nouveau | Texte |
|---|---|---|
| `lanterne_a_plasma` | `lanterne_a_huile` | « Lanterne à huile » — « mèche et réflecteur de cuivre : votre torche porte plus loin » |
| `scanner_faune` | `guide_du_naturaliste` | « Guide du naturaliste » — touche N : identifie la créature visée (mêmes mécaniques) ; readout « Guide : … » |
| `module_endurance` | `ceinture_de_portage` | « Ceinture de portage » — « répartit la charge : endurance +50 % » |
| `combinaison_etanche` | garder l'id | texte : « Tenue de nage en peau huilée » |
Mettre à jour `ShopCatalogGenerator` (liste « PAS d'équipement fonctionnel »), `MapPointCollector`.

**Armes à énergie** : aucune dans le code ; seul l'exemple `lasergun_leger` du prompt boutique
(→ `couteau_de_chasse`). Les armes rustiques sont déjà dans l'ADR 0001.

**Prompts / lore** : il faut **reformuler** les mentions « space opera », « aventure spatiale »,
« consonance space-opera » des 6 scripts (`AIDialogueManager`, `WorldNPCPopulator`,
`ShopCatalogGenerator`, `TravellingMerchantManager`, `AdventureJournalUI` et le token `[PLANET:…]`),
**pas les effacer**. Formulation type : « space opera : des colons humains récemment arrivés des
étoiles sur Zorion, une planète alien ; ils vivent pour l'instant de façon rustique, sans matériaux
ni technologie avancés ; dinosaures, plantes alien ». Les prompts disent clairement que la
technologie **n'est pas disponible maintenant** : pas d'écran, pas d'arme à énergie, pas de scanner.
Les PNJ peuvent évoquer le voyage et la Terre lointaine comme des souvenirs. Seule « station spatiale »
disparaît, car elle est fausse : on est au sol. Les noms gardent une consonance space opera.
Écrire ce cadre à **un seul endroit**, par exemple une constante `WorldLore`, pour qu'une étape
future de la progression puisse le faire évoluer.
`gameContext` : corriger **aussi** la valeur sérialisée dans Game.unity. `garde impérial` →
`garde` (cases du switch + `GardePrompts.npcPersonality`). `ScientifiquePrompts.npcPersonality` →
naturaliste des colons. `AnalysisExampleObjects` : `pieces_de_vaisseau` → `pieces_de_charrette`,
`cristal_energie` → `racine_de_braise` (garder 4 exemples : garde-fou). `fragment_stellaire` peut rester : un débris venu des étoiles colle au lore et ce n'est pas un objet
high-tech. `NPC.cs` défauts « Alien Trader ». `LoreContentLibrary` « cristaux d'énergie »
→ « peaux tannées ». `TerminalPrefab` (INTERACT) → renommer `InteractPrefab`, modèle : levier ou
coffre en bois ; exemples `terminal_securite` → `cloche_d_alarme`.

**Populate World** : vider les 10 entrées sci-fi de `WorldPopulationSettings.asset` (remplacer par
caisses, tonneaux, panneau d'affichage en bois, lanternes — à modéliser) **avant** tout nouveau Populate.

## 3. Renommage des ids : impacts et parade

`zoneName` est l'id de zone. Il est stocké dans : quêtes sauvegardées (`QuestSaveInfo.zoneName`),
lieux découverts (`PlaceDiscovery`), carnet de faune (`FaunaNotebookSaveData`), `NPCHome.zoneId` /
`NPCHamlet.zoneId` (sérialisés en scène), noms des GameObjects `Hamlet_<id>`, liste codée en dur
de `Editor/WorldPopulation/NPCHomePlacer.cs:44-48`.
Les PNJ sauvegardés sont repérés par **position**, pas par zone : pas d'impact.

### Table de correspondance (décidée)

| Ancien `zoneName` | Nouveau `zoneName` | Nom affiché | Hameau : ancien GameObject → nouveau |
|---|---|---|---|
| `Hangar` | `grange` | La Grange | `Hamlet_Hangar` → `Hamlet_Grange` |
| `Local Ingénieur` | `forge` | La Forge | pas de hameau propre : il partage `Hamlet_Hangar` (groupe « Hangar, Local Ingénieur » de `NPCHomePlacer`) |
| `Sécurity Area` | `poste_de_garde` | Le Poste de garde | `Hamlet_Sécurity_Area` → `Hamlet_Poste_de_garde` |
| `Laboratoire Principal` | `herboristerie` | L'Herboristerie | `Hamlet_Laboratoire_Principal` → `Hamlet_Herboristerie` |
| `Baie Medical` | `maison_du_guerisseur` | La Maison du guérisseur | pas de hameau propre : il partage `Hamlet_Marché` |
| `Entrepot` | `grenier` | Le Grenier | pas de hameau propre : il partage `Hamlet_Marché` |
| `Marché` | **inchangé** | Marché | `Hamlet_Marché`, `zoneId` = « Marché » : ne pas toucher |

Les autres hameaux ne changent pas : Temple, Ancien labyrinthe, L'Oratoire, Ancien Obelisque,
Maison du charpentier, Le Perche.

À migrer dans la scène : il y a 45 `NPCHome` dans 10 hameaux, sous la racine `NPCHomes`. Mettre
à jour le `zoneId` de chaque `NPCHamlet` et de chaque `NPCHome` qui porte un ancien id de la
colonne 1. Il faut aussi renommer les 3 hameaux et changer `NPCHomePlacer.cs:44-48` : sinon, un
nouveau placement recréerait les anciens ids.
**À vérifier dans l'éditeur** : la scène enregistrée (22:16) ne montre que 34 maisons et aucun
`zoneId` renseigné sur les `NPCHome`. Il faut relire les valeurs réelles avant la migration, avec
`find_gameobjects` et `execute_code` : est-ce que des maisons du groupe Marché portent
« Baie Medical » ou « Entrepot » ?

Ids d'équipement : `lanterne_a_plasma` → `lanterne_a_huile`, `scanner_faune` → `guide_du_naturaliste`,
`module_endurance` → `ceinture_de_portage`. `combinaison_etanche` garde son id. La même table
d'alias est appliquée au chargement de `PlayerEquipment`.

Parade : une table `ZoneIdAliases` (ancien → nouveau) consultée par `QuestZone.MatchesId` /
`FindById`, `PlaceDiscovery` au chargement et `QuestTokenDetector.ParseZoneType`. Les anciennes
sauvegardes continuent de trouver leurs zones ; les quêtes en cours restent valides.
Vocabulaire IA des types (`KnownZoneIds`, prompt d'analyse l.881) : nouveaux mots `grange, forge,
poste_de_garde, herboristerie, guerisseur, grenier, market, residential, ruins, wilderness`, les
anciens (`hangar, laboratory, security, engineering, medical, storage`) acceptés comme alias.
`WorldNPCPopulator` : envoyer un libellé rustique du type, pas le nom brut de l'enum.

## 4. Ordre d'exécution sûr

0. **Prérequis** : l'éditeur est libre ; l'arbre de travail est commité ou mis de côté ; copie d'une
   sauvegarde de test faite *avant* (pour vérifier l'alias).
1. **Agent personnages — navette** : supprimer l'objet `Shuttle` de la scène, retirer les appels
   dans les 15 fichiers, puis supprimer scripts, prefab et modèle. `read_console` : 0 erreur.
   Vérifier le point d'apparition (35, 8, -187) et l'écoute (PlayerEars) sans navette.
2. **Agent mémoire/IA — ids et prompts** : table d'alias, nouveaux `zoneName` / `displayName` /
   `description` des 6 zones, `NPCHome.zoneId` + noms `Hamlet_*` (table du § 3, Marché inchangé), `NPCHomePlacer`, `NPCWorkplaces`,
   prompts et assets `*Prompts`, valeur `gameContext` de la scène, ids d'équipement + alias.
   Test : charger une ancienne sauvegarde avec une quête en « Hangar ».
3. **Agent forêt/décor — scène** : d'abord poser le ponton du Poste de garde, **puis** retirer les
   couloirs (les PNJ y ont leurs points d'apparition) ; retirer les 15 instances sci-fi, les 3 cubes,
   `Materials_Test` ; habiller avec huttes de colons et props existants, puis les nouveaux modèles.
   Nettoyer `WorldPopulationSettings`. Vérifier en Play que `WorldNPCPopulator` trouve des points
   de spawn hors de l'eau à `poste_de_garde`.
4. **Agent UI** : noms d'équipement, readout du guide, aide clavier si la touche N change de sens,
   logo (optionnel).
5. **Agent carte** : les libellés suivent `DisplayName` (rien à coder) ; retirer la révélation en vol
   de `MapExplorationTracker` (fait en 1) ; vérifier que les lieux découverts d'une ancienne partie
   restent affichés grâce à l'alias. Pas d'icône par type de zone à changer (formes procédurales).
6. **Purge des packs** (commit séparé, en dernier) : `Sci-Fi Styled Modular Pack`, `Megapoly.Art`,
   `ArvisMag_Assets`, prefabs orphelins (`Monitor_Round`, `CristalPrefab`, `Dr. Elena Vasquez`,
   `Models/terminal*`, `CristalModel`, `echantillon_alien*`), les 3 matériaux TerrainBlend à textures
   sci-fi et leurs entrées dans `TerrainBlendMaterialMap.asset`. `step_metal_*` si plus aucune surface
   métal. Rebuild pour mesurer le gain.

## 5. Risques

- **Sécurity Area** : la plateforme sur l'eau = les couloirs sci-fi. Sans remplaçant, PNJ et spawns
  tombent à l'eau.
- **Valeurs sérialisées** : `gameContext` surchargé en scène ; `NPCHome.zoneId` ; l'enum de
  `QuestZoneType` / `MusicZoneType` ne doit **pas** être réordonné.
- **Édition de scène concurrente** : la scène fait 81 Mo et un autre agent l'occupe ; une seule main
  à la fois sur `Game.unity`, réglages via l'éditeur (pas d'édition YAML).
- **Prompts** : tester en jeu (mémoire « tester avant de commit ») ; les petits modèles Ollama
  peuvent garder le réflexe « hangar / labo » tant que l'alias n'est pas en place.
- **Point d'apparition et respawn** : à 15 m de la structure retirée ; vérifier le sol.
- **Musique** : décision du 13/12, on garde les 6 pistes. Rien à faire.

## 6. Nouveaux props à modéliser (Blender)

Grange ouverte ; forge (foyer, cheminée, enclume, soufflet, tonneau) ; tour de guet sur pilotis +
ponton à garde-corps + palissade ; séchoir à plantes + établi à mortier ; lit de paille + chaudron ;
grenier sur pilotis ; caisses, tonneaux, sacs de grain, bottes de foin ; charrette ; étals de marché
avec auvent ; panneau d'affichage en bois ; lanterne à huile (prop + objet d'équipement) ;
levier / coffre pour les quêtes INTERACT.

Sons et icônes ajoutés aux listes : `SOUND_REQUESTS.md` (S19-S23), `IMAGE_REQUESTS.md` (I25-I29).
