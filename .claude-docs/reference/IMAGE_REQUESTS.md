# Images et icônes à générer (ChatGPT)

> Liste vivante, à **compléter dès qu'un besoin apparaît**. L'utilisateur génère selon ses crédits ;
> une fois une icône déposée dans le projet, cochez sa ligne (préfixe ✅).
> Rappel : pas de sci-fi (ADR 0001).

## Icônes (ChatGPT, une planche)

> ✅ Planche v1 générée le 2026-12-13 (fond transparent) et découpée en 24 PNG (`Icon_*.png`), à poser dans `Assets/UI/Icons/`.

Où déposer les fichiers : `Assets/UI/Icons/`. Découpez la planche en PNG 256×256 sur fond transparent.

| # | Icône | Usage |
|---|---|---|
| ✅ I1 | Cœur / santé | HUD survie |
| ✅ I2 | Faim (cuisse de viande) | HUD survie |
| ✅ I3 | Soif (goutte d'eau) | HUD survie |
| ✅ I4 | Fatigue (lune croissante) | HUD survie |
| ✅ I5 | Fusil de chasse | inventaire, armes |
| ✅ I6 | Couteau de chasse | inventaire, armes |
| ✅ I7 | Arc en bois | inventaire, armes |
| ✅ I8 | Flèche | munitions |
| ✅ I9 | Lance | inventaire, armes |
| ✅ I10 | Cartouche | munitions |
| ✅ I11 | Viande crue | inventaire |
| ✅ I12 | Viande cuite | inventaire |
| ✅ I13 | Gourde en cuir | inventaire |
| ✅ I14 | Ration de survie | inventaire |
| ✅ I15 | Peau d'animal | butin, vente |
| ✅ I16 | Griffe / trophée | butin, vente |
| ✅ I17 | Silex | allumer un feu |
| ✅ I18 | Tente | campement |
| ✅ I19 | Sac de couchage | campement |
| ✅ I20 | Sablier | Attendre |
| ✅ I21 | Lit | Dormir |
| ✅ I22 | Sac abandonné | sac laissé à la mort, sur la carte |
| ✅ I23 | Pièce / crédits | HUD crédits, boutique |
| ✅ I24 | Document / parchemin | inventaire |

### Prompt ChatGPT (planche de 24 icônes)

```
Create a single sprite sheet of 24 game inventory icons arranged in a clean 6 columns x 4 rows grid,
each icon centered in its own equal square cell, transparent background, no text, no labels, no borders.

Style: realistic painted icons for a grounded survival / frontier game set in a prehistoric jungle
world settled by low-tech colonists. Semi-realistic hand-painted look, natural desaturated colors,
soft top-left lighting, subtle dark outline for readability on a near-black UI, consistent scale
and perspective (3/4 view) across all icons. Absolutely no sci-fi, no glowing tech, no neon.

Icons, in reading order (left to right, top to bottom):
1 red heart (health), 2 roasted meat drumstick (hunger), 3 water drop (thirst), 4 crescent moon (fatigue),
5 bolt-action hunting rifle with wooden stock, 6 hunting knife with leather-wrapped handle,
7 simple wooden longbow, 8 single arrow with feather fletching, 9 wooden spear with stone/iron tip,
10 brass rifle cartridge, 11 raw red meat steak, 12 grilled meat steak with char marks,
13 leather water flask, 14 wrapped survival ration in cloth and twine, 15 tanned animal hide,
16 large curved predator claw trophy, 17 flint stone and steel striker, 18 small canvas tent,
19 rolled sleeping bag tied with straps, 20 wooden hourglass, 21 rustic wooden bed with blanket,
22 dropped canvas backpack on the ground, 23 small stack of old bronze coins, 24 rolled parchment document.
```

Le fichier se coupe ensuite en 24 PNG. Si ChatGPT ne rend pas un fond transparent, demandez une planche sur fond uni #00FF00 ; Claude détourera.

### Ajouts du retrait du sci-fi (2026-12-13)

Même style et même dépôt que la planche ci-dessus (à générer avec la prochaine planche).

| # | Icône | Usage |
|---|---|---|
| I25 ✅ | Lanterne à huile en cuivre | équipement (remplace la lanterne à plasma) |
| I26 ✅ | Guide du naturaliste (livre de cuir, plume) | équipement (remplace le scanner de faune) |
| I27 ✅ | Ceinture de portage en cuir | équipement (remplace le module d'endurance) |
| I28 ✅ | Tenue de nage en peau huilée | équipement (combinaison étanche) |
| I30 | Fagots de bois (branches liées par une corde) | quêtes de bois des hameaux (`fagots_de_bois`) ; → planche v2 |
| I31 | Sac de vivres en toile, noué, avec racines et fruits qui dépassent | livraisons entre hameaux (`sac_de_vivres`) ; → planche v2 |
| I32 | Bouquet d'herbes médicinales séchées | quêtes et réserves d'herbes ; → planche v2 |
| I50 ✅ | Jumelles en laiton et cuir | équipement `jumelles` (boutique, inventaire) ; sans icône pour l'instant (2026-12-14) |
| I51 ✅ | Pelle de fouille (manche en bois, lame de fer) | équipement `pelle_de_fouille` (boutique, inventaire) ; sans icône pour l'instant (2026-12-14) |
| I52 ✅ (inutile) | Viande grillée (pièce dorée, marques de grill, un peu fumante) | vivres « viande grillée » : aujourd'hui même icône que la viande crue, indiscernables dans la grille d'inventaire (2026-12-14). Fausse alerte : `Icon_MeatCooked` existait déjà, les deux cases étaient deux viandes crues d'espèces différentes |
| I29 | *(optionnel)* Logo « CLAUDIUS » gravé dans le bois ou la pierre, une étoile ou une planète discrète permise (lore colons), pas de néon ni de métal futuriste | menu principal (remplace `Textures/UI/logo_2.png`) |

### Planche v2 : matières et craft (2026-12-14)

✅ Livrée le 2026-12-14 (planche 2×7), découpée, détourée (frange rouge retirée) et posée dans `Assets/UI/Icons/` (256 px).

Même style que la planche v1. Sert le ramassage et le craft (plan C1 à C3). Les noms de fichiers sont ceux que le jeu cherche déjà : déposés dans `Assets/UI/Icons/`, ils remplacent aussitôt les icônes de secours.

| # | Icône | Fichier | Usage |
|---|---|---|---|
| I36 ✅ | Branche | `Icon_Branch.png` | matière `branche` |
| I37 ✅ | Fibre végétale (cordelette torsadée) | `Icon_Fiber.png` | matière `fibre_vegetale` |
| I38 ✅ | Silex brut (rognon taillé) | `Icon_FlintStone.png` | matière `silex` (le briquet `silex_et_amadou` garde `Icon_Flint`) |
| I39 ✅ | Résine (morceau d'ambre sur une feuille) | `Icon_Resin.png` | matière `resine` |
| I40 ✅ | Bandage de lin roulé | `Icon_Bandage.png` | soin `bandage` |
| I41 ✅ | Cataplasme (feuille nouée) | `Icon_Poultice.png` | soin `cataplasme` |
| I42 ✅ | Cuir tanné plié | `Icon_Leather.png` | `cuir` |
| I43 ✅ | Flèche à pointe de fer forgé | `Icon_ArrowIron.png` | `fleche_ferree` |
| I44 ✅ | Fagots de bois (remplace I30) | `Icon_Firewood.png` | `fagots_de_bois`, bûches, charbon |
| I45 ✅ | Sac de vivres (remplace I31) | `Icon_FoodSack.png` | `sac_de_vivres` |
| I46 ✅ | Herbes médicinales (remplace I32) | `Icon_Herbs.png` | `herbes_medicinales`, feuilles, tiges, fleurs |
| I47 ✅ | Infusion (tasse d'argile, sachet) | `Icon_Infusion.png` | `infusion_tonique`, tisanes, baumes |
| I48 ✅ | Relique (fragment de pierre gravée) | `Icon_Relic.png` | reliques, fossiles, talismans |
| I49 ✅ | Feu de camp (bûches croisées sur un cercle de pierres, petite flamme) | `Icon_Campfire.png` | recette « Feu de camp » du panneau de fabrication |

```
Create a single sprite sheet of 14 game inventory icons arranged in a clean 5 columns x 3 rows grid
(the last cell empty), each icon centered in its own equal square cell, transparent background,
no text, no labels, no borders.

Style: same as the previous sheet: realistic painted icons for a grounded survival / frontier game set
in a prehistoric jungle world settled by low-tech colonists. Semi-realistic hand-painted look, natural
desaturated colors, soft top-left lighting, subtle dark outline for readability on a near-black UI,
consistent scale and perspective (3/4 view). Absolutely no sci-fi, no glowing tech, no neon.

Icons, in reading order: 1 a single gnarled wooden branch, 2 a coil of twisted plant-fiber cord,
3 a raw flint nodule with a freshly knapped edge, 4 a lump of golden amber resin on a leaf,
5 a rolled linen bandage, 6 an herbal poultice wrapped in a broad leaf tied with string,
7 a folded piece of tanned brown leather, 8 an arrow with a forged iron broadhead,
9 a bundle of firewood sticks tied with a rope, 10 a tied canvas food sack with roots and fruit peeking out,
11 a bunch of dried medicinal herbs tied with twine, 12 a small clay cup of herbal infusion with a cloth
tea sachet, 13 a weathered ancient stone relic fragment with faint carved symbols, 14 a small campfire of crossed
logs in a ring of stones with a modest flame.
```

### Planche v3 : pêche (2026-12-15, pour `SPEC_peche.md`)

Même style que les planches v1 et v2. Numéros I53 à I59 : ils remplacent les I33 à I39 proposés dans la spec, qui étaient déjà pris.

| # | Icône | Fichier | Usage |
|---|---|---|---|
| I53 ✅ | Ligne de pêche (canne en bois, fil de fibre, bouchon) | `Icon_FishingLine.png` | équipement `ligne_de_peche` |
| I54 ✅ | Foëne (harpon de bois à trois pointes de silex) | `Icon_FishSpear.png` | équipement `foene` |
| I55 ✅ | Hameçons d'os (trois petits crochets) | `Icon_Hooks.png` | consommable `hamecons` |
| I56 ✅ | Poisson cru (argenté à reflets cuivrés) | `Icon_FishRaw.png` | `poisson_cru_*` |
| I57 ✅ | Poisson grillé (doré, marques de grill) | `Icon_FishCooked.png` | `poisson_grille_*` |
| I58 ✅ | Grand dos-vert (gros poisson au dos vert mousse) | `Icon_FishTrophy.png` | trophée, quête |
| I59 ✅ | Poisson séché (filets sur une ficelle) | `Icon_FishDried.png` | `poisson_seche` |

Prompt ChatGPT (une planche 1×7, fond transparent) :
```
Game item icons, same painterly realistic style as previous sheets, transparent background, clean alpha edges
(no colored fringe), one row of 7: 1 a simple wooden fishing rod with plant-fibre line and a small cork bobber,
2 a wooden fishing spear with three flint prongs, 3 three small fishing hooks carved from bone,
4 a raw silver fish with copper sheen, 5 a grilled golden fish with grill marks, 6 a large fish with a moss-green
back (trophy), 7 dried fish fillets hanging on a string. No sci-fi elements.
```

### Planche v4 : trophées des nouveaux dinosaures (2026-12-15)

Même style que les planches v1 à v3. Pour l'instant, le jeu affiche les icônes génériques `Icon_Claw` (corne) et `Icon_Hide` (plaque, peau).

| # | Icône | Fichier | Usage |
|---|---|---|---|
| I60 | Corne de tricératops (longue corne courbe, ivoire veiné, base osseuse cassée) | `Icon_HornTriceratops.png` | trophée `corne_triceratops` |
| I61 | Plaque d'ankylosaure (plaque osseuse ovale, bosselée, à arête centrale) | `Icon_PlateAnkylosaurus.png` | trophée `plaque_ankylosaure` |
| I62 | Peau de protocératops (peau roulée, épaisse et grenue, ocre tachetée de brun ; distincte d'`Icon_Hide`) | `Icon_HideProtoceratops.png` | trophée `peau_protoceratops` |
| I63 | Hotte d'osier (panier dorsal tressé, deux bretelles de cuir ; distincte d'un panier à anse) | `Icon_BackBasket.png` | équipement `hotte` ; en attendant : `Icon_Basket`, puis `Icon_Fiber` |

Prompt ChatGPT (une planche 1×3, fond transparent) :
```
Game item icons, same painterly realistic style as previous sheets, transparent background, clean alpha edges
(no colored fringe), one row of 3: 1 a long curved triceratops horn, veined ivory with a broken bony base,
2 an oval bony armour plate from an ankylosaurus, knobbly with a central ridge, weathered grey-brown,
3 a rolled thick reptile hide, grainy scaly texture, ochre with brown spots, tied with a leather cord.
No sci-fi elements.
```

### Planche v5 : objets des boutiques (2026-12-15, M1 à M59 de l'ancienne liste « À générer »)

Deux planches générées : A (« objets artisanaux ») et B (« inventaire fantastique », 44 icônes). Le meilleur des deux a été retenu (planche de contact `choices.png` du staging). Les objets inventés par les boutiques prennent l'icône nommée d'après leur id (`UIIcons.NamedIcon`). Posées telles quelles sur décision de l'utilisateur, même M8, M41, M42 (jugées un peu techno) : à régénérer plus tard si elles détonnent.

| # | Icône | Planche | Note |
|---|---|---|---|
| M1 ✅ | `Icon_Plank.png` | A |  |
| M2 ✅ | `Icon_AmpouleDeLumiereEternelle.png` | B |  |
| M3 ✅ | `Icon_AnneauDeFer.png` | A |  |
| M4 ✅ | `Icon_BarreDeReparations.png` | B |  |
| M5 ✅ | `Icon_BoisDeReparations.png` | A |  |
| M6 ✅ | `Icon_BoisEterno.png` | A |  |
| M7 ✅ | `Icon_BoiteMystique.png` | A |  |
| M8 ✅ | `Icon_BoitierDeStabilisation.png` | A | laiton, steampunk |
| M9 ✅ | `Icon_BouclierDeFerraille.png` | B |  |
| M10 ✅ | `Icon_CharbeDeSerpentAntique.png` | A |  |
| M11 ✅ | `Icon_CharteD'energie.png` | A |  |
| M12 ✅ | `Icon_ClefD'accèsRare.png` | B |  |
| M13 ✅ | `Icon_CristalEnergie.png` | B |  |
| M14 ✅ | `Icon_CristauxLumineux.png` | B |  |
| M15 ✅ | `Icon_EchantillonPlaneteTropicale.png` | A |  |
| M16 ✅ | `Icon_EchantillonUranium.png` | B | cristaux luisants |
| M17 ✅ | `Icon_FiltreHyperspatialRare.png` | A | lentille de laiton |
| M18 ✅ | `Icon_FiltreOptiqueRare.png` | B | lentille de laiton |
| M19 ✅ | `Icon_FragmentCrystallographique.png` | A |  |
| M20 ✅ | `Icon_FragmentDeBrasierMecanique.png` | A |  |
| M21 ✅ | `Icon_FragmentDeCircuit.png` | A |  |
| M22 ✅ | `Icon_FragmentDeLegendeTerraine.png` | A |  |
| M23 ✅ | `Icon_FragmentDeLivresPerdus.png` | A |  |
| M24 ✅ | `Icon_FragmentDePharmacie.png` | A |  |
| M25 ✅ | `Icon_FragmentDePlaquetteIsolante.png` | A |  |
| M26 ✅ | `Icon_FragmentDeTissueVital.png` | A |  |
| M27 ✅ | `Icon_FragmentResteDeCarburant.png` | A |  |
| M28 ✅ | `Icon_InscriptumFroid.png` | A |  |
| M29 ✅ | `Icon_KitReanimationAvancé.png` | A |  |
| M30 ✅ | `Icon_KitReparation.png` | A |  |
| M31 ✅ | `Icon_LaserPenTronc.png` | B |  |
| M32 ✅ | `Icon_LasergunLeger.png` | A |  |
| M33 ✅ | `Icon_LiquideEtoile.png` | A |  |
| M34 ✅ | `Icon_ManuelDeReparation.png` | A |  |
| M35 ✅ | `Icon_ManuelReparations.png` | A |  |
| M36 ✅ | `Icon_MapaRustique.png` | A |  |
| M37 ✅ | `Icon_MappeVierge.png` | A |  |
| M38 ✅ | `Icon_MecanismeDeReparateur.png` | A | engrenages de laiton |
| M39 ✅ | `Icon_MicroOrganismeRare.png` | A |  |
| M40 ✅ | `Icon_MorceauDeFerrailleLeger.png` | B |  |
| M41 ✅ | `Icon_MoteurReparateur.png` | A | moteur à piston |
| M42 ✅ | `Icon_NanoRegenérant.png` | A | seringue |
| M43 ✅ | `Icon_PatrimoineIntergalactique.png` | A |  |
| M44 ✅ | `Icon_PiegeAFourmis.png` | A |  |
| M45 ✅ | `Icon_PierreDeEtherium.png` | A |  |
| M46 ✅ | `Icon_PierreDeFoudre.png` | A |  |
| M47 ✅ | `Icon_PierreDeSoin.png` | A |  |
| M48 ✅ | `Icon_PotentielDeLubrifiant.png` | A |  |
| M49 ✅ | `Icon_PoudreDeCombustion.png` | A |  |
| M50 ✅ | `Icon_PoudreDeMalachite.png` | A |  |
| M51 ✅ | `Icon_PoudreThermaleKraken.png` | A |  |
| M52 ✅ | `Icon_RecetteAntipoison.png` | A |  |
| M53 ✅ | `Icon_SeringueVapeur.png` | A | seringue |
| M54 ✅ | `Icon_SystèmeDeFiltre.png` | A |  |
| M55 ✅ | `Icon_TeintureMorte.png` | A |  |
| M56 ✅ | `Icon_TexteArcheologique.png` | A |  |
| M57 ✅ | `Icon_TronçonneuseDeTubeLeger.png` | A |  |
| M58 ✅ | `Icon_TrouvailleArcheologiqueAntique.png` | A |  |
| M59 ✅ | `Icon_TrouvaillesArcheologiques.png` | A |  |

### Planche v6 : pierres et éclats (2026-12-15, lot « ressources »)

Même style que les planches v1 à v5. En attendant, le jeu affiche `Icon_FlintStone` (pierre, éclat) et `Icon_Arrow` (flèche à éclat). Les lianes donnent de la `fibre_vegetale`, qui a déjà son icône (I37).

| # | Icône | Fichier | Usage |
|---|---|---|---|
| I64 | Pierre (deux galets de rivière gris, arrondis, l'un lisse, l'autre plus rugueux) | `Icon_Stone.png` | matière `pierre` |
| I65 | Éclat de pierre (éclat gris tranchant détaché d'un galet, fil mince presque translucide ; distinct du silex brun) | `Icon_StoneFlake.png` | matière `eclat_de_pierre` |
| I66 | Flèche à éclat (flèche de bois, pointe grossière en éclat de pierre grise ligaturée de fibre ; distincte d'`Icon_Arrow`) | `Icon_ArrowFlake.png` | munition `fleche_eclat` |
| I67 | Pioche (fer de pioche forgé, pointe et panne, emmanché sur un manche de bois dur usé) | `Icon_Pickaxe.png` | équipement `pioche` (en attendant : `Icon_Shovel`) |
| I68 | Carte du pays (carte de papier pliée, usée, tracés de sentiers et de rivières à l’encre, coins écornés) | `Icon_CountryMap.png` | équipement `carte_du_pays` |

Prompt ChatGPT (une planche 1×3, fond transparent) :
```
Game item icons, same painterly realistic style as previous sheets, transparent background, clean alpha edges
(no colored fringe), one row of 3: 1 two rounded grey river stones, one smooth, one rougher,
2 a sharp grey stone flake knapped from a pebble, with a thin almost translucent cutting edge (grey, not brown flint),
3 a wooden arrow with a rough grey stone-flake point lashed on with plant fibre, simple fletching.
(I67, separate or as a 4th cell) an iron pickaxe, forged pointed head, worn hardwood handle.
No sci-fi elements.
```

### Sang à l'écran (2026-12-15, pour `BloodScreenOverlay`)

Remplace les taches procédurales si livré. Découper en PNG carrés (512 px conseillé), **amas collé au coin bas-gauche**
(le jeu les retourne pour les autres coins), le reste transparent, et les poser dans `Assets/Resources/UI/Blood/` :
`Blood_Splatter_0` à `Blood_Splatter_3` (sang frais) et `Blood_Stain_0`, `Blood_Stain_1` (taches séchées, brunes, plus rondes).
Chargés par nom : rien d'autre à faire.

| # | Image | Fichiers |
|---|---|---|
| S1 | Planche de 4 éclaboussures de sang frais + 2 taches séchées | `Blood_Splatter_0..3.png`, `Blood_Stain_0..1.png` |

Prompt ChatGPT :
```
A sheet of 6 separate realistic blood splatter decals on a fully transparent background (real alpha, no checkerboard),
for a game screen-edge damage effect. Each decal is a cluster anchored in its BOTTOM-LEFT corner: large dark-red blots
cut by the corner, then drops, specks and a few elongated streaks thrown diagonally toward the top-right, thinning out
to nothing (top-right of each tile stays empty). Tiles 1-4: fresh blood, deep crimson with darker thick centres, slight
wet sheen. Tiles 5-6: old dried blood stains, dull brown-red, rounder, flat, no sheen. Photographic, realistic, no glow,
no text, no frame, 2 rows of 3 square tiles with clear transparent gaps.
```

## À générer (outil « Icônes manquantes »)

> Section **réécrite** par `Tools/Claudius/Docs/Icônes manquantes` (2026-12-15) : ne pas l'éditer à la main.
> 167 identifiants connus (catalogues, recettes, boutiques générées, sauvegardes), 0 sans icône dessinée. En attendant, le jeu montre un rendu 3D (`_auto`), une icône proche ou l'icône de la catégorie.
> Déposer `Icon_X.png` (256×256, fond transparent) dans `Assets/UI/Icons/`, puis `Tools/Claudius/Dev/De-sci-fi/4`.

Style commun (à coller avant chaque sujet) : *single game inventory icon, transparent background, no text, realistic hand-painted look, natural desaturated colors, soft top-left lighting, subtle dark outline, 3/4 view, grounded low-tech frontier survival game, no sci-fi, no glow.*

Aucune icône manquante.

## Concepts de lieux (inspiration, 2026-12-13)

Images de référence pour construire les lieux. Elles ne vont pas dans le jeu : elles servent de cible visuelle aux agents décor et forêt. Format 16:9, une image par prompt ; en faire 2 ou 3 variantes si possible. À déposer dans `.claude-docs/reference/concepts/` (créer le dossier), nommées `C01_...png`.

**Bloc de style commun** (à coller avant chaque prompt) :

> Photorealistic concept art, cinematic 16:9, natural light, muted earthy palette, realistic PBR materials (wood, stone, thatch, leather, rope, wrought iron), real-world scale. Setting: human colonists who arrived from the stars a generation ago on a lush alien planet, now living a rustic life with no advanced technology: no metal panels, no screens, no glowing tech. Dense tropical-prehistoric jungle with giant buttressed trees, ferns, a few softly bioluminescent alien plants, dinosaurs in the distance.

| # | Lieu | Prompt (après le bloc commun) |
|---|---|---|
| C01 | Hameau de colons (jour) | A small settler hamlet in a jungle clearing: 5-6 timber huts on stone footings with thick weathered thatch roofs, a central fire pit, drying racks with hides, a vegetable patch, a log palisade partly finished, morning mist, a long-necked dinosaur grazing beyond the trees. |
| C02 | Le même hameau la nuit | Same hamlet at night: warm oil lanterns on wooden posts, a campfire with people sitting around it, light spilling from doorways, bioluminescent blue-green flowers at the jungle edge, two moons in a starry sky, deep dark jungle around. |
| C03 | Marché | An open-air frontier market under patched canvas awnings and timber frames: stalls of dried meat, roots, alien fruit, pottery, tools, hides; carts, crates, a public well; villagers trading; muddy ground with plank walkways. |
| C04 | Grange (ex-Hangar) | A large timber barn with a high thatched roof and big double doors, stacked hay and firewood, a wooden cart, a corral with small domesticated herbivorous dinosaurs, a lean-to workshop on the side. |
| C05 | Forge (ex-Local Ingénieur) | A blacksmith's forge in an open-sided log shelter: stone hearth with glowing coals, leather bellows, anvil on a stump, quench barrel, tongs and blades on racks, smoke escaping through the thatch, a water wheel on the nearby stream. |
| C06 | Poste de garde (ponton + tour de guet) | A wooden pontoon on stilts over a calm jungle lake, a tall lashed-log watchtower with a thatched lookout platform and a signal bell, canoes tied to the pontoon, fishing nets drying, a guard with a long rifle and a spear, a large aquatic reptile silhouette under the water. |
| C07 | Herboristerie (ex-Laboratoire) | An herbalist's hut interior: bundles of drying plants hanging from beams, clay jars and glass bottles on shelves, a wooden workbench with mortar and pestle, handwritten notebooks with sketches of alien plants, a few glowing specimens in jars giving soft light. |
| C08 | Maison du guérisseur + grenier | A healer's house with a covered porch and simple cots inside, linen curtains, herbs and bandages; next to it a raised granary on stone mushroom staddles to keep animals out, ladder, sacks of grain. |
| C09 | Paysage de la planète | Wide establishing landscape: river winding through a vast jungle valley, waterfalls from basalt cliffs, herds of dinosaurs on a floodplain, a thin trail of smoke from a distant settlement, a huge ringed planet faintly visible in the daytime sky. |
| C10 | *(optionnel)* Épave du vaisseau colonial | The overgrown wreck of the colonists' original ship, half buried in a hillside and swallowed by vines and trees, ancient and rusted, partly stripped for materials; a small shrine of offerings and a footpath leading to it. Lore anchor only, not usable tech. |
