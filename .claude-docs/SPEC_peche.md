# SPEC — Pêche (joueur et pêcheurs PNJ)

- **Statut :** proposition (idée approuvée par l'utilisateur le 2026-12-14), rien de codé.
- **Cadre :** ADR 0001 (survie, réalisme, pas de sci-fi), ADR 0002 (réserves de hameau,
  économie fermée), `specs/SPEC_survie.md`. Ligne du BACKLOG « Pêche » (section « Suite décidée le 2026-12-14 (soir) »).
- **Idée :** une nouvelle source de nourriture. Le joueur pêche à la ligne ou au harpon au bord
  de l'eau. Un métier de pêcheur PNJ remplit les vivres du hameau. Les poissons sont comptés par
  plan d'eau et repeuplent avec le temps de jeu.

## 1. Ce qui existe déjà (points d'appui)

| Système | Ce qu'on réutilise |
|---|---|
| `HuntInteraction` | Actions E maintenues (`ActionKind`), annulées si on bouge ou si l'on est blessé ; invite au-dessus de l'objet. |
| `CraftingCatalog` / `CraftService` | Recettes (station Main / Feu / Établi), entrées, outils non consommés. |
| `MaterialCatalog` | `branche`, `fibre_vegetale`, `silex`, `resine` ; nœuds de cueillette. |
| `CampfireCooking` | Cuisson E 4 s au feu ; `CookedId` (cru → grillé) ; `FirstNonRawFood` connaît déjà le mot « poisson ». |
| `ConsumableCatalog` | Préfixes `viande_crue_` / `viande_grillee_` ; valeurs nutritives. |
| `ShopGoods` / `ShopPricing` | Prix par portion, rachat au joueur. |
| `HamletStores` | `Food` ; `Add(res, qty, source)`. |
| `NPCWorkplaces`, `ChoreKind`, `ChoreYield` | Rôle IA → corvée ; rendement par heure travaillée ; rattrapage des sauts (`BoutDuty`). |
| `WaterSource` (lot 2) | `Kind.Shore` près des hameaux : point de travail du pêcheur. |
| `EcosystemWorld` | `WaterDepth`, `IsUnderWater`, `TryFindShore`, `TryFindDryLand`. |
| `FlyerWorld` | Points d'habitat « lac » (rives) ; les ptérosaures « pêchent » déjà (`fishingChance`). |
| UAL2 (Quaternius) | Clips `Fish_Cast`, `Fish_Cast_Idle_Loop`, `Fish_Reel`, `Fish_Reel_Failed`, `Fish_OH_Idle_Loop`, à importer s'ils manquent (`reference/UAL_clips.tsv`). |

## 2. Les poissons de la planète

Ce sont des animaux vraisemblables, sans rien de sci-fi : la planète est étrangère par les noms,
les couleurs et quelques détails anatomiques, pas par la technologie ni la magie.

| Id (données) | Nom affiché | Où | Quand | Taille | Particularité |
|---|---|---|---|---|---|
| `galet_gris` | Galet-gris | rivières, gués (courant) | jour | petit (0,3 kg) | Poisson de fond plat, tacheté comme un caillou ; le plus facile. |
| `ecaille_cuivre` | Écaille-cuivre | lacs, étangs (eau libre) | matin, soir | moyen (0,8 kg) | Bancs argentés à reflets cuivrés ; pique en surface. |
| `barbe_lune` | Barbe-lune | étangs vaseux, eau calme | nuit | moyen (1,2 kg) | Poisson-chat aux barbillons pâles qui luisent faiblement (bioluminescence discrète, comme les plantes alien). |
| `anguille_roseau` | Anguille des roseaux | roselières (étang aux roseaux) | crépuscule | long (1 kg) | Corps vert olive ; se prend surtout au harpon. |
| `grand_dos_vert` | Grand dos-vert | eau profonde (> 2 m) | rare, toute la journée | gros (4 kg) | Poisson lourd au dos vert mousse ; il casse les lignes faibles. C'est un trophée. |

- Les objets : `poisson_cru_<id>` et `poisson_grille_<id>`. Les mots `poisson_cru_` et
  `poisson_grille_` s'ajoutent à `ConsumableCatalog`, à côté des préfixes de viande.
- **Nutrition :** une portion de poisson grillé nourrit environ 70 % d'une portion de viande
  grillée de lapin ; le grand dos-vert vaut 3 portions. Le poisson cru rend malade comme la
  viande crue (même règle).
- **Ventes :** prix à 60-80 % de la viande au poids (`ShopGoods`) ; le grand dos-vert se vend
  cher (trophée, il peut faire l'objet d'une quête).
- **Écosystème :** les poissons ne sont **pas** des créatures animées de l'écosystème (pas de
  `CreatureBrain`). Ils n'existent que comme stocks (§3). Des ronds dans l'eau et des sauts
  visuels (particules) aux endroits poissonneux sont proposés au lot P5.

## 3. Stocks par plan d'eau

### 3.1 Plans d'eau

Le monde n'a qu'un seul plan d'eau technique (`WaterBlock_50m`). On découpe donc au lancement
la **surface mouillée** (grille de 8 m, `IsUnderWater`) en **composantes connexes**. Chacune
est un `FishWater` :

- `id` : l'id de la zone de quête la plus proche (`etang_aux_roseaux`, `gue_de_la_riviere`...),
  sinon `eau_<n>` ;
- `kind` : `River` (longue et étroite, rapport longueur sur largeur > 4) ou `Lake` ; la
  profondeur maximale est calculée au passage ;
- les espèces présentes viennent du type, de la profondeur et des roselières (zone `etang_aux_roseaux`).

Le découpage est **déterministe** (même terrain, mêmes plans d'eau) et mis en cache dans
`Library/ClaudiusDev/` en développement. Il est refait au chargement si le terrain change.

### 3.2 Stock et repeuplement

Chaque couple (plan d'eau, espèce) a un stock `N` et une capacité `K` qui dépend de la surface
(grand lac ≈ 120 galets-gris, petit étang ≈ 25). Le repeuplement suit une croissance
logistique sur le **temps de jeu continu** :

```
dN/djour = r × N × (1 − N / K)      r = 0,35 / jour de jeu (le grand dos-vert : 0,1)
plancher : N ne descend jamais sous 15 % de K (refuges, comme preyRefugePerTerritory)
```

- **Prise :** chaque poisson pris retire 1 de `N`. La chance de prise dépend de `N / K`
  (§4.2) : un plan d'eau surpêché devient lent, ce que le joueur et les PNJ sentent.
- **Saut de temps :** un `FishStocks` en `ITimeSkipListener`, ordre **110** (après l'écosystème
  à 100, avant les réserves à 150). La croissance est intégrée en un bloc, puis on retire la
  prise abstraite des pêcheurs PNJ couverte par le saut (déjà comptée par `ChoreYield`, §5.3).
- **Sauvegarde :** `N` par (plan d'eau, espèce), ainsi que le jour de jeu.
- **Les ptérosaures** (`fishingChance`) prélèvent un peu (−1 par plongeon réussi près du
  joueur, sinon un taux abstrait). C'est facultatif ; à trancher (question 6).

## 4. Le joueur pêche

### 4.1 Matériel (recettes `CraftingCatalog`)

| Recette | Station | Entrées | Sortie | Note |
|---|---|---|---|---|
| `hamecons_d_os` | Main, 3 s | `griffe_raptor` 1 **ou** `silex` 1 + `resine` 1 (l'objet « os » n'existe pas encore) | `hamecons` ×4 | Consommables : un hameçon se perd parfois (ligne cassée). |
| `ligne_de_peche` | Main, 6 s | `branche` 1 + `fibre_vegetale` 4 + `hamecons` 1 | `ligne_de_peche` (équipement) | Canne simple et fil de fibre tressée. |
| `ligne_renforcee` | Établi (séchoir à peaux), 8 s | `ligne_de_peche` + `cuir` 1 | `ligne_renforcee` (équipement) | Elle ne casse pas sur le grand dos-vert. |
| `foene` | Main, 6 s | `branche` 2 + `silex` 2 + `fibre_vegetale` 2 | `foene` (équipement) | Harpon à trois pointes ; la lance de chasse marche aussi, moins bien (×0,6). |
| `appat` | Main, 2 s | `viande_crue_*` 1 | `appat` ×3 | Facultatif : +30 % de chance de prise pendant une partie. |

Les boutiques du Marché et du ponton (s'il est posé) vendent hameçons et lignes, à stock réel
(ADR 0002).

### 4.2 Action « Pêcher » (`HuntInteraction`, `ActionKind.Fish`)

On ajoute `Fish` à l'enum, inséré **après `Gather` et avant `FireInfo`** dans l'ordre des invites.

- **Condition :** le joueur est sur la rive, avec de l'eau à moins de 3 m devant lui (sondage
  `WaterDepth` sur 3 points devant), et il porte une ligne ou un harpon (foëne ou lance).
- **À la ligne :** E maintenu.
  1. Lancer, avec le clip `Fish_Cast`.
  2. Attente (`Fish_Cast_Idle_Loop`) de 6 à 20 s réelles. La durée raccourcit avec
     `N / K`, l'appât et la bonne heure de l'espèce.
  3. Touche : signal sonore, bouchon qui plonge et invite « Relâchez E ! ».
  4. Relâcher E dans la fenêtre de 1,2 s ferre le poisson et lance `Fish_Reel`.
     Trop tôt ou trop tard, il s'échappe et l'on joue `Fish_Reel_Failed`.

  Bouger ou être blessé annule, comme pour les autres actions. C'est la seule action E « à
  réflexe ». Le reste suit le patron existant : maintien, annulation, invite au-dessus de l'eau.
- **Au harpon :** eau de 0,3 à 1,2 m, au gué ou dans la roselière, le joueur dans l'eau
  jusqu'aux genoux. Maintenir E 3 s (affût accroupi), puis un coup : la réussite est tirée au
  sort (`N / K` × 0,5, ×0,6 avec la lance). Pas de fenêtre de réflexe. Il favorise l'anguille
  des roseaux et le galet-gris.
- **Espèce prise :** tirage pondéré parmi les espèces du plan d'eau, selon l'heure, la
  profondeur et le stock.
- **Ligne cassée :** sur le grand dos-vert avec une ligne simple (70 %), la ligne perd son
  hameçon et il faut en remettre un (un hameçon se consomme).
- **Bruit :** la pêche est silencieuse. Un coup de fusil à moins de 50 m vide la touche en cours.
- **Fatigue :** pêcher compte comme une activité légère (`NeedsProfile` du joueur, coût en
  fatigue faible).

### 4.3 Cuisine et conservation

- `CampfireCooking` cuit aussi `poisson_cru_*` en `poisson_grille_*` (E 4 s, même règle). Il
  faut élargir `FirstRawMeat` à « première viande **ou poisson** cru » et généraliser `CookedId`
  aux deux préfixes.
- Nouvelle recette au feu, `poisson_seche` (comme `viande_sechee`) : 3 poissons crus donnent
  2 poissons séchés, qui se gardent longtemps.
- Les quêtes FETCH peuvent demander du poisson (`FetchItems` : « 3 écailles-cuivre grillées »).

## 5. Le pêcheur PNJ

### 5.1 Métier

- **Rôle :** les mots `pêcheur`, `pêcheuse` et `pêche` ajoutés à `NPCWorkplaces`
  (`IsFisherRole`), puis `ChoreKind.Fish`.
- **Lieu :** la `WaterSource` de type `Shore` de son hameau ; à défaut, la rive la plus proche à
  moins de `MaxCommute` (350 m) avec `TryFindShore`. Pas de ponton aujourd'hui (le ponton du
  plan de retrait du sci-fi en ferait un bon poste).
- **Gestes :** debout au bord de l'eau, la canne en main, avec les clips UAL `Fish_*` en
  boucle. Un accessoire canne (prop rustique via `RusticPropFactory`) est tenu par le PNJ.
- **Horaires :** matin (6 h-11 h) et soir (17 h-20 h), aux heures où ça mord. L'après-midi, il
  vide et fait sécher sa prise au séchoir du hameau, ce qui donne une tâche visible.
- **Pêcheurs non professionnels :** dans les hameaux proches de l'eau, un PNJ sans métier peut
  tirer la corvée `Fish` (poids 1 dans `UntypedMix`, seulement si une rive est à moins de 150 m).

### 5.2 Rendement (`ChoreYield`)

```
Fish : Food 1,3 / h travaillée × min(1, N/K du plan d'eau × 1,4)
```

- C'est un peu moins que les champs (1,6/h) mais sans terrain cultivé. Une journée de pêche
  d'environ 6 h donne près de 8 vivres, soit environ 20 repas.
- Chaque vivre ajouté retire **1 poisson** du stock du plan d'eau. Deux pêcheurs sur un petit
  étang le vident donc en quelques jours, puis rapportent de moins en moins. La surpêche se
  voit dans la console et dans le dialogue (« ça ne mord plus à l'étang »).
- **Équilibre ADR 0002 :** un bilan par saut de 72 h est à refaire (pêcheurs + raids
  éventuels, voir `SPEC_menace_hameaux.md`).

### 5.3 Temps, journal, faits

- **Saut de temps :** la corvée `Fish` passe par le rattrapage existant des corvées
  (`BoutDuty`) ; `FishStocks` reçoit la prise abstraite par `ChoreYield`.
- **Journal du jour :** « J'ai pêché quatre écailles-cuivre à l'étang. », ou « Ça ne mordait pas ».
- **Faits :** un plan d'eau sous 30 % crée un fait `Shortage` (« le gué est vidé de ses
  poissons »), et une belle prise (grand dos-vert) un fait `Event`.
- **Dialogue :** le pêcheur peut indiquer au joueur le meilleur coin du moment (le plan d'eau
  au meilleur `N / K` dans un rayon de 600 m).

## 6. Sons et icônes (propositions)

À ajouter à `reference/SOUND_REQUESTS.md` (dossier `Survival`, sons secs sans réverbération) :

| # | Priorité | Son | Prompt |
|---|---|---|---|
| S24 | haute | Lancer de ligne | `fishing rod cast, line whoosh, small lure plop into calm water` |
| S25 | haute | Touche (le bouchon plonge) | `fishing bobber dipping under water, small sharp plop` |
| S26 | moyenne | Moulinet ou remontée à la main | `pulling a fishing line by hand, wet line, fish splashing at surface` |
| S27 | moyenne | Poisson qui se débat hors de l'eau | `small fish flapping on wet stones, short` |
| S28 | basse | Coup de harpon dans l'eau | `wooden fishing spear thrust into shallow water, splash` |
| S29 | basse | Ligne qui casse | `thin fishing line snapping, twang` |
| S30 | basse | Poisson qui saute (ambiance) | `fish jumping out of a pond and falling back, distant splash` |

À ajouter à `reference/IMAGE_REQUESTS.md` (planche d'icônes, style des icônes existantes) :

| # | Icône | Usage |
|---|---|---|
| I33 | Ligne de pêche (canne en bois, fil de fibre, bouchon) | équipement `ligne_de_peche` |
| I34 | Foëne (harpon de bois à trois pointes de silex) | équipement `foene` |
| I35 | Hameçons d'os (trois petits crochets) | consommable `hamecons` |
| I36 | Poisson cru (argenté à reflets cuivrés) | `poisson_cru_*` |
| I37 | Poisson grillé (doré, marques de grill) | `poisson_grille_*` |
| I38 | Grand dos-vert (gros poisson au dos vert mousse) | trophée, quête |
| I39 | Poisson séché (filets sur une ficelle) | `poisson_seche` |

Ces lignes restent des propositions dans cette spec. On les copiera dans les deux fichiers de
demandes quand l'utilisateur aura validé (question 7).

## 7. Debug et console

| Commande | Effet |
|---|---|
| `peche` | Plans d'eau : id, type, surface, et par espèce `N / K`, pêcheurs affectés. |
| `peche set <eau\|tous> <pct>` | Fixe le stock (tests de surpêche ou d'abondance). |
| `peche donne <espece> [n]` | Donne des poissons crus au joueur. |
| `peche carte` | Dessine les plans d'eau détectés (gizmos colorés) en Play. |

L'overlay **Tab** affiche, pour le pêcheur, son plan d'eau et sa prise du jour. Les logs sont
préfixés `[Fish]`.

## 8. Captures à produire

1. Le joueur qui lance sa ligne à l'étang aux roseaux (`Fish_Cast`), au soir.
2. Le moment de la touche, avec l'invite « Relâchez E ! » et le bouchon qui plonge.
3. Un poisson grillé au feu de camp (inventaire avec les nouvelles icônes).
4. Un PNJ pêcheur au bord de l'eau, la canne en main.
5. `peche` dans la console avant et après une journée de deux pêcheurs (surpêche visible).

## 9. Découpage en lots

| Lot | Contenu | Dépend de |
|---|---|---|
| P1 | Données : espèces, objets cru, grillé et séché, nutrition, prix ; cuisson au feu ; console `peche donne`. | — |
| P2 | `FishWaters` (découpage des plans d'eau) + `FishStocks` (stocks, croissance, saut de temps, sauvegarde) ; consoles `peche`, `peche set`, `peche carte`. | — |
| P3 | Matériel (recettes), `ActionKind.Fish` à la ligne et au harpon, clips UAL, sons provisoires. | P1, P2 |
| P4 | Pêcheur PNJ : rôle, `ChoreKind.Fish`, poste sur la rive, accessoire canne, rendement lié au stock, journal, faits, dialogue. | P2 |
| P5 | Vie de l'eau : ronds et sauts aux endroits poissonneux ; ptérosaures qui prélèvent (si validé). | P2 |
| P6 | Équilibrage (saut de 72 h, surpêche), captures, icônes et sons définitifs. | P1-P4 |

## 10. Questions ouvertes pour l'utilisateur

1. **Le réflexe de la touche** (relâcher E au bon moment) : vous plaît-il, ou préférez-vous une
   pêche purement « maintenir E et attendre », comme la cueillette ?
2. **Les espèces** : les cinq noms et descriptions vous conviennent-ils ? La lueur discrète
   des barbillons de la barbe-lune reste-t-elle dans « alien mais réaliste » ?
3. **Le harpon** : faut-il un objet `foene` à part, ou la lance de chasse suffit-elle (avec un malus) ?
4. **L'appât** : est-il utile, ou est-ce une complication de trop ?
5. **Un ponton** de pêche (déjà prévu dans le plan de retrait du sci-fi) : le poser avec le lot P4 ?
6. **Les ptérosaures** doivent-ils prélever dans les stocks de poissons ?
7. **Sons et icônes** : puis-je copier les propositions S24 à S30 et I33 à I39 dans les listes
   de demandes maintenant ?
8. **Commerce** : le poisson doit-il pouvoir circuler entre hameaux par les marchands itinérants,
   comme les autres vivres (c'est automatique s'il entre dans `Food`) ?

## Décisions de l'utilisateur (2026-12-15)

1. **Relâcher E au bon moment** (réflexe) pour la ligne.
2. **Les 5 espèces sont validées telles quelles**, lueur de la barbe-lune comprise.
3. **Foëne dédiée** (objet à fabriquer), plus efficace que la lance.
4. **Appât optionnel**, qui aide.
5. **Ponton de pêche** à poser avec le lot P4.
6. **Les ptérosaures prélèvent un peu** dans les stocks de poissons.
7. Sons et icônes copiés dans les listes (S24 à S30 ; icônes renumérotées I53 à I59).
8. **Le poisson circule** par les marchands, comme les autres vivres.
