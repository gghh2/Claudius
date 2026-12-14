# Inventaire du sci-fi — Claudius (2026-12-13)

Méthode : table GUID → chemin construite depuis tous les `.meta` de `Assets/`, puis analyse
de `Assets/Scenes/Game.unity` (fichier disque du 13/12 22:16, 81 Mo) : `PrefabInstance.m_SourcePrefab`,
`MeshFilter.m_Mesh`, `MeshRenderer.m_Materials`, scripts. Positions monde recalculées (chaîne de
Transforms, rotations et échelles). Scripts : `descifi/scan.py`, `zones.py`, `trans.py`.

> **Limite** : c'est l'état **sauvegardé** de la scène. Un autre agent travaille dans l'éditeur ;
> ce qui n'est pas encore enregistré n'apparaît pas. Les dumps `SceneHierarchy_*.txt` (juillet 2025
> et mai 2026) sont **périmés** et n'ont pas été utilisés.

## 1. Packs sci-fi présents dans le projet

| Pack / dossier | Contenu | Utilisé en scène ? |
|---|---|---|
| `AssetsStore/Sci-Fi Styled Modular Pack` | couloirs, sols, escaliers, machines, déco | **oui** (12 instances) |
| `AssetsStore/Megapoly.Art/Vintage Controls` | pupitres, cadrans, écrans | **oui** (2 instances) |
| `AssetsStore/ArvisMag_Assets/SpaceShuttle` | vaisseau + skybox galaxie | **oui** (1 instance, déco) |
| `Models/Vehicles/Shuttle` + `Prefabs/Vehicles/Shuttle.prefab` | navette ARES pilotable | **oui** (objet racine « Shuttle ») |
| `Prefabs/Quest/TerminalPrefab.prefab` | « terminal » des quêtes INTERACT (cube gris) | référencé par `QuestManager.terminalPrefab` |
| `Prefabs/Monitor_Round`, `Prefabs/Quest/CristalPrefab`, `Prefabs/Models/terminal*.fbx`, `CristalModel.fbx`, `echantillon_alien*.fbx`, `Prefabs/Dr. Elena Vasquez.prefab` | props futuristes | **non** (orphelins) |
| `3D_Sci-fi_ET_plants_ed_02` | plantes alien lumineuses | **ON GARDE** |
| `FreeAnimatedSpaceMan` | combinaison du joueur | **ON GARDE** |

MainMenu.unity : **aucun** asset sci-fi (fond et écran de chargement = ruines en pierre, OK).
Seul le logo `Textures/UI/logo_2.png` a un halo bleu étoilé « cosmique » (mineur).

## 2. Objets sci-fi dans Game.unity — 16 objets racine (+ leurs sous-objets)

### Hangar — `World3D/Hangar_Zone` (≈ 26, 4, -199) — **c'est la structure de la capture**
Le couloir à hublots surélevé = deux `Corridor_T` posés à y≈4 au-dessus de l'herbe, avec un sol
`floor_3_no_clamps` (×1,5) à y≈9 par-dessus et les modules bleu / rouge / blanc
(`Capacitor`, `storage_container_big`) dessus. Le joueur apparaît à 15 m (35, 8, -187).

| Objet | Source | Position monde |
|---|---|---|
| Corridor_T | Sci-Fi Modular / Corridors | (20, 4, -200) |
| Corridor_T (1) | idem | (32, 4, -200) |
| floor_3_no_clamps (échelle 1,5) | Sci-Fi Modular / Floors | (32, 9, -200) |
| Capacitor | Sci-Fi Modular / Machines | (20, 8, -200) |
| storage_container_big | Sci-Fi Modular / Machines | (32, 8, -200) |
| stairs_small | Sci-Fi Modular / Stairs | (26, 4, -207) |
| stairs_small (1) | idem | (26, 6, -205) |
| SpaceShuttle_01_metal | ArvisMag SpaceShuttle (vaisseau décoratif) | (34, 8, -183) |

### Sécurity Area — `World3D/Security_Zone` (≈ 249, 2, -43), plateforme au-dessus de l'eau
| Objet | Source | Position monde |
|---|---|---|
| Corridor_I | Sci-Fi Modular / Corridors | (252, 2, -43) |
| Corridor_I (1) | idem | (248, 2, -43) |
| Corridor_T | idem | (245, 2, -43) |
| ControlTable_1 (×3,3) | Megapoly Vintage Controls | (258, 2, -42) |
| Unit3 (×3,5) | Megapoly Vintage Controls | (258, 3, -41) |

⚠️ Ces couloirs **sont** la plateforme sur l'eau (cf. BACKLOG : « un PNJ peut tomber d'une
plateforme au-dessus de l'eau (Sécurity Area) »). Les retirer change le sol praticable de la zone.

### Baie Medical — `World3D/Zone_MedicalBay_01` (94, 4, -5)
| bed | Sci-Fi Modular / Decorative elements | (94, 4, -5) |
|---|---|---|

### Entrepot — `World3D/Zone_Storage_01` (28, 0, -62)
| storage_container_big_metal | Sci-Fi Modular / Machines | (29, 2, -71) |
|---|---|---|

### Navette ARES — objet racine `Shuttle` (23, 38, -238)
Instance de `Prefabs/Vehicles/Shuttle.prefab` (modèle `Models/Vehicles/Shuttle/ares_shuttle.fbx`),
composant `ShuttlePilot`. À ~40 m du point d'apparition du joueur, au-dessus du Hangar.

### Non sci-fi mais à nettoyer au passage
- `World3D/Laboratory_Zone` : 3 cubes gris placeholders (`Neutral_Grey_Lit`) en (-100, 6, -58).
  C'est **tout** l'habillage du « Laboratoire Principal ».
- `World3D/Materials_Test` : 9 cubes de test de matériaux (metal, concrete, sand…) en (41→77, 0, 6),
  près de la Baie Medical. Reste de développement.
- `Local Ingénieur` (`Manager/QuestZoneManager/Zone_Ingineering_01`, 41, 6, -173) et `Marché`
  (77, 5, -25) : zones **sans aucun décor**, rangées sous `Manager`.

## 3. Hors scène, mais qui ré-injecterait du sci-fi

- `Assets/Settings/WorldPopulation/WorldPopulationSettings.asset` (outil Populate World) :
  **10 entrées sci-fi sur 14** — bâtiments `container_big`, `storage_container_big`, `generator`,
  `Battery_big`, `shield_generator` ; props `light_wall_1`, `bulletin_board_big`, `vending_machine`,
  `container_small`, `storage_container_small`. Les villages ne sont **pas** construits actuellement
  (`WorldPopulation/Villages` vide) : sans effet aujourd'hui, mais tout nouveau « Populate » poserait
  des générateurs et distributeurs. Aussi `pathExtraPointNames = { "Shuttle" }` (code).
- `Resources/TerrainBlendMaterialMap.asset` + 3 matériaux `Materials/TerrainBlend/{base color, lattice,
  lattice floor}_TerrainBlend.mat` : utilisent des **textures** du pack Sci-Fi. Supprimer le pack
  casserait ces matériaux (inutilisés une fois les prefabs retirés, à purger avec le pack).
- `Editor/Vegetation/VegetationScatterProfile.cs:272` : clairière d'ancrage `"Shuttle"` (35 m).
- `_Recovery/*.unity` : copies anciennes de la scène (gitignored), à ignorer.

## 4. Zones (QuestZone) — 14 lieux habités, 18 naturels

| GameObject | zoneName (id) | ZoneType | Décor actuel | Verdict |
|---|---|---|---|---|
| Zone_Hangar_01 | `Hangar` | Hangar | couloirs sci-fi + vaisseau | **à rendre rustique** |
| Zone_Ingineering_01 | `Local Ingénieur` | Engineering | aucun ; desc. « Hangar technique avec vaisseaux » | **à rendre rustique** |
| Zone_Security_01 | `Sécurity Area` | SecurityArea | couloirs + pupitres | **à rendre rustique** |
| Zone_Laboratoire_01 | `Laboratoire Principal` | Laboratory | 3 cubes gris ; desc. « équipements de recherche » | **à rendre rustique** |
| Zone_MedicalBay_01 | `Baie Medical` | MedicalBay | lit sci-fi ; desc. « soins avancés » | **à rendre rustique** |
| Zone_Storage_01 | `Entrepot` | Storage | conteneur métal | **à rendre rustique** |
| Zone_Residential_01 | `Maison` | Residential | 3 cabanes `Solitude_in_the_Woods` + tombe | OK (desc. vide « Description de la zone pour l'IA ») |
| Zone_Market_01 | `Marché` | Market | aucun | OK, à habiller |
| Zone_Fallback_01 | `Le Perche` | **Laboratory** | rochers | nom OK ; type à revoir |
| Zone_Ruins_* / Obelisque / Temple / Maze / Carpenter / Oratoire | … | Ruins | pierre | OK (desc. « temple extraterresstre » : ruines de la planète, compatible lore ; coquille à corriger) |
| 18 zones `Wilderness` | snake_case | Wilderness | nature | OK |

Hameaux de colons (`NPCHomes`) nommés d'après ces ids : `Hamlet_Hangar` (38, 4, -160),
`Hamlet_Sécurity_Area` (236, 4, -49), `Hamlet_Laboratoire_Principal` (-85, 5, -71),
`Hamlet_Marché`… et chaque `NPCHome` / `NPCHamlet` stocke `zoneId` = ancien zoneName.

## 5. Code et données

### Navette (`ShuttlePilot` + `World/Shuttle/*`, 972 lignes)
Dépendances à `ShuttlePilot.PlayerIsPiloting` / `FindObjectsByType<ShuttlePilot>` dans **15 fichiers** :
AmbienceSoundscape (+ `AmbienceProfile.pilotingDuck`), FireflyField, PlayerEars, PlayerHuntability,
Binoculars, FaunaScanner, FaunaObservationTracker, NPCWorldEvents (`ShuttleLanding`, « la navette qui
vient de se poser ») + NPCRoutine (`shuttleWatchDistance`), CameraFollow, PlayerTorch, StealthMode,
CreditsHUD, MapExplorationTracker (révélation en vol, `FlightRadius`), WorldMapUI.
Commentaires seulement : CameraShake, CameraOcclusionFader, FootstepSystem, PlayerSwimming,
CreaturePerception, FaunaAlarm, MapExploration, PathNetworkPlanner, WorldPopulationPlan.
Éditeur : VegetationScatterProfile, WorldPopulationSettings (`"Shuttle"`).
**Sauvegarde : aucune donnée navette** (rien dans SaveGameManager) → retrait sans migration.

### Équipement (`Economy/EquipmentCatalog.cs` + `EquipmentEffects.cs`, `FaunaScanner.cs`)
| id | Nom affiché | Problème |
|---|---|---|
| `lanterne_a_plasma` | Lanterne à plasma — « cellule à plasma » | sci-fi |
| `scanner_faune` | Scanner de faune (touche N, readout « Scanner : … ») | sci-fi |
| `module_endurance` | Module d'endurance — « implant de régulation » | sci-fi |
| `combinaison_etanche` | Combinaison étanche — « tissu hydrophobe » | limite (tolérable) |
| `jumelles`, `pelle_de_fouille` | — | OK |
Les ids sont sauvegardés (`PlayerEquipment.GetSaveData`) et cités dans `ShopCatalogGenerator`
(« PAS d'équipement fonctionnel (… scanner, module d'endurance …) ») et `MapPointCollector` (« scanner de faune »).

### Prompts IA et lore
- `AIDialogueManager.cs` : `gameContext` (l.23) « univers de space opera… station spatiale » —
  **surchargé dans Game.unity** (l.1680578, même texte) : corriger aussi la valeur sérialisée ;
  « jeu d'aventure spatiale » (l.477, 518, 858) ; fallback « anomalies spatiales » (l.1146) ;
  token `[PLANET:…]` « space-opera » (l.1307) ; `AnalysisExampleObjects` `pieces_de_vaisseau`,
  `cristal_energie` (l.67) ; exemple « fragment_stellaire » (l.890) ; cases `"garde impérial"`
  (l.429, 1116, 1147) ; vocabulaire de zones `laboratory, hangar, security, engineering, medical` (l.881).
- `GardePrompts.asset` : « garde impérial » (l.15). `ScientifiquePrompts.asset` : « passionné par les découvertes alien… jargon technique ». (Le BACKLOG dit ces 4 assets déjà nettoyés en « fix3 » : seules les consignes de rôle et exemples l’ont été, pas `npcPersonality`.)
- `WorldNPCPopulator.cs` : « jeu d'aventure spatiale », « consonance space-opera », mapping
  `hangar -> pilote/mecanicien`, `laboratory -> scientifique` ; envoie aussi le **nom brut de l'enum**
  (`Type : Hangar / SecurityArea / Laboratory`) au LLM.
- `ShopCatalogGenerator.cs` : « aventure spatiale », « lore space-opera », exemple `lasergun_leger`.
- `TravellingMerchantManager.cs` : « aventure spatiale », « consonance space-opera ».
- `AdventureJournalUI.cs` : « univers de space opera », « planète alien ».
- `QuestTokenDetector.cs` : `KnownZoneIds` (hangar, laboratory, security, engineering, medical),
  `ParseZoneType` (vaisseau, ship, réacteur, propulsion, informatique…), exemples en commentaire.
- `NPCQuestTurnIn.cs` (l.346-351 : `scientifique`, `garde impérial`), `NPCWorkplaces.cs`
  (pilote/navigat → Hangar, ingénieur/électricien/technicien → Engineering, xeno → Laboratory).
- `NPC.cs` : défauts « Alien Trader », « marchand alien qui vend des équipements spatiaux ».
- `LoreContentLibrary.cs:26` : « Reçu pour cristaux d'énergie ».
- `QuestManager.terminalPrefab` : objet INTERACT nommé « terminal ».

### UI, sons, musique
- Textes UI : rien de sci-fi dans les scènes (aide clavier OK, « Les habitants… arrivent » OK).
  Libellés à suivre : readout « Scanner : … », noms d'équipement, `MusicZoneType` (Hangar, Bridge…, code).
- Sons : aucun son sci-fi (`Sounds/` = nature, pas, eau, dinosaures). `step_metal_*` utilisé
  par les surfaces métal (couloirs) : deviendra inutile.
- Musique (`MusicManager` de Game.unity, 10 pistes aléatoires) : titres à connotation spatiale /
  électronique — *Burning Planet*, *Ultranova*, *Parallel Universe*, *Future Horizons*,
  *Moth Lament (electronic)*, *Floating Time*. **À écouter par l'utilisateur** (non jugeable à l'écrit).
  *Church* (choeur) joue dans les Ruines. `Resources/Music/Local/SpawnTheme.mp3` à écouter aussi.
