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
| I30 | Fagots de bois (branches liées par une corde) | quêtes de bois des hameaux (`fagots_de_bois`) |
| I31 | Sac de vivres en toile, noué, avec racines et fruits qui dépassent | livraisons entre hameaux (`sac_de_vivres`) |
| I32 | Bouquet d'herbes médicinales séchées | quêtes et réserves d'herbes |
| I30 ✅ | Jumelles en laiton et cuir | équipement `jumelles` (boutique, inventaire) ; sans icône pour l'instant (2026-12-14) |
| I31 ✅ | Pelle de fouille (manche en bois, lame de fer) | équipement `pelle_de_fouille` (boutique, inventaire) ; sans icône pour l'instant (2026-12-14) |
| I32 ✅ (inutile) | Viande grillée (pièce dorée, marques de grill, un peu fumante) | vivres « viande grillée » : aujourd'hui même icône que la viande crue, indiscernables dans la grille d'inventaire (2026-12-14). Fausse alerte : `Icon_MeatCooked` existait déjà, les deux cases étaient deux viandes crues d'espèces différentes |
| I29 | *(optionnel)* Logo « CLAUDIUS » gravé dans le bois ou la pierre, une étoile ou une planète discrète permise (lore colons), pas de néon ni de métal futuriste | menu principal (remplace `Textures/UI/logo_2.png`) |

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
