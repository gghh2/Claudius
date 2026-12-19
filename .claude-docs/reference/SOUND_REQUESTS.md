# Sons à générer (ElevenLabs)

> Liste vivante, à **compléter dès qu'un besoin apparaît**. L'utilisateur génère selon ses crédits ;
> une fois un son déposé dans le projet, cochez sa ligne (préfixe ✅).
> Rappel : pas de sci-fi (ADR 0001).

## Sons (ElevenLabs, prompts en anglais)

Où déposer les fichiers : `Assets/Sounds/<Dossier>/`.

Faites des sons **secs, sans réverbération** : le jeu ajoute lui-même la distance, l'étouffement, l'écho et le retard du son.

| # | Priorité | Son | Prompt | Dossier |
|---|---|---|---|---|
| S1 | haute | Coup de fusil (2 à 3 variantes) | `hunting rifle gunshot, dry, no reverb, outdoors` | Weapons |
| S2 | haute | Feu de camp, en boucle | `campfire crackling loop, gentle, wood pops` | Village |
| S3 | haute | Allumer une lanterne | `striking flint, lighting an oil lantern, small flame whoosh` | Village |
| S4 | moyenne | Rechargement du fusil | `bolt action rifle reload, cartridge insert, bolt close` | Weapons |
| S5 | moyenne | Tir à l'arc | `wooden bow release, string twang, arrow whoosh` | Weapons |
| S6 | moyenne | Impact de flèche ou de lance | `arrow thud into animal flesh, dull impact` | Weapons |
| S7 | moyenne | Dépeçage au couteau | `knife cutting meat, wet slicing, short` | Survival |
| S8 | moyenne | Boire à la rivière | `cupping water from a stream with hands, splashing and drinking gulps` | Survival |
| S9 | moyenne | Manger | `eating cooked meat, chewing, outdoors` | Survival |
| S10 | basse | Estomac qui gargouille | `stomach growling, hungry` | Survival |
| S11 | basse | Viande qui grille | `meat sizzling on campfire, crackling fat` | Survival |
| S12 | moyenne | Porte de hutte en bois | `old wooden door creak open and close, rustic hut` | Village |
| S13 | basse | Pluie sur la tôle, en boucle | `rain on a corrugated tin roof, loop` | Village |
| S14 | basse | Village la nuit, en boucle | `night village ambience, distant low voices, crickets, crackling fire` | Village |
| S15 | basse | Time-lapse (passer le temps) | `soft time passing whoosh with fading jungle ambience` | UI |
| S16 | moyenne | Lancer de lance | `throwing a wooden spear, strong whoosh` | Weapons |
| S17 | basse | Joueur blessé (grognement) | `man grunt of pain, short, outdoors` | Survival |
| S18 | basse | Planter la tente | `pitching a canvas tent, fabric rustle, stakes hammered` | Survival |

### Ajouts du retrait du sci-fi (2026-12-13)

| # | Priorité | Son | Prompt | Dossier |
|---|---|---|---|---|
| S19 | moyenne | Forge, en boucle (marteau sur enclume, soufflet, braises) | `blacksmith forge loop, hammer on anvil at slow pace, bellows, crackling coals` | Village |
| S20 | basse | Grange, en boucle (bois qui craque, animaux calmes) | `wooden barn ambience loop, creaking beams, calm animals shuffling in hay` | Village |
| S21 | basse | Herboristerie (mortier et pilon) | `stone mortar and pestle grinding dried herbs, short` | Village |
| S22 | basse | Poste de garde : cloche d'alarme en bronze | `small bronze alarm bell rung by hand, three strikes, outdoors` | Village |
| S23 | basse | Ponton de bois sous les pas, en boucle | `footsteps on wooden pier planks over water, creaks` | Village |

### Pêche (2026-12-15, pour `SPEC_peche.md`)

| # | Priorité | Son | Prompt | Dossier |
|---|---|---|---|---|
| S24 | haute | Lancer de ligne | `fishing rod cast, line whoosh, small lure plop into calm water` | Survival |
| S25 | haute | Touche (le bouchon plonge) | `fishing bobber dipping under water, small sharp plop` | Survival |
| S26 | moyenne | Remontée à la main | `pulling a fishing line by hand, wet line, fish splashing at surface` | Survival |
| S27 | moyenne | Poisson qui se débat hors de l'eau | `small fish flapping on wet stones, short` | Survival |
| S28 | basse | Coup de foëne dans l'eau | `wooden fishing spear thrust into shallow water, splash` | Survival |
| S29 | basse | Ligne qui casse | `thin fishing line snapping, twang` | Survival |
| S30 | basse | Poisson qui saute (ambiance) | `fish jumping out of a pond and falling back, distant splash` | Ambience |

**Sons provisoires (2026-12-15, lot pêche) :** en attendant S24 à S30, `Resources/Survival/FishingAssets`
utilise des sons secs déjà présents : S24 et S28 = `Sounds/FX/step_water_1`, S25 et S30 = `step_water_2`,
S26 = `step_water_3`, S27 = `step_water_4`, S29 = `no_surface_default`. Déposer les vrais fichiers dans
`Assets/Sounds/Survival/` (noms contenant `cast`, `bobber`, `reel`, `flap`, `fish_spear`, `snap`, `fish_jump`),
puis relancer *Tools/Claudius/Survival/Fishing assets - Build* : ils remplacent les provisoires.

### Nouveaux dinosaures (2026-12-15, protocératops, tricératops, ankylosaure)

**S31 à S43 : provisoire : sons de base.** En attendant ces fichiers, chaque espèce emprunte des sons existants, posés par le menu `Tools/Claudius/Fauna/Dinosaurs - Build Animators, Prefabs And Config` :

- Protocératops : cris du vélociraptor, hauteur ×0,8, pas `RaptorFootstepBank`.
- Tricératops : cris du T-Rex, hauteur ×1,25, pas `HeavyFootstepBank`.
- Ankylosaure : grognements du T-Rex (idle), hauteur ×1,6, pas `HeavyFootstepBank`. Le dossier `Brachiosaurus` est vide, donc on ne peut pas reprendre ses sons.

Pour poser les vrais sons, assigner les clips sur le `CreatureVoice` du prefab et remettre `pitch` à 1. Le menu ne touche plus une voix dont les listes sont remplies. Ce sont des voix d'animaux réels, sèches : pas de rugissement de film.

| # | Priorité | Son | Prompt | Dossier |
|---|---|---|---|---|
| S31 | haute | Protocératops : grognement (2 à 3 variantes) | `small stocky herbivore reptile grunt, short low snort and throaty croak, like a large tortoise or pig, dry` | Dinosaurs |
| S32 | haute | Protocératops : cri d'alarme de la harde | `herd animal alarm call, sharp hoarse honk repeated twice, medium-sized reptile, dry` | Dinosaurs |
| S33 | moyenne | Protocératops : coup de bec | `parrot-like beak snapping shut on flesh, hard click with a grunt, short` | Dinosaurs |
| S34 | moyenne | Protocératops : mort | `medium animal dying, long weak groan fading into a last breath, dry` | Dinosaurs |
| S35 | haute | Tricératops : mugissement | `huge herbivore bellow, deep resonant low moan like an elephant seal mixed with a bull, dry` | Dinosaurs |
| S36 | haute | Tricératops : souffle de menace | `large animal threat snort, heavy nostril blast and low rumbling huff, head shake, dry` | Dinosaurs |
| S37 | haute | Tricératops : charge (galop lourd) | `heavy animal charging, thundering heavy footfalls accelerating on dirt, snorting breath, dry` | Dinosaurs |
| S38 | moyenne | Tricératops : impact de cornes | `massive horn impact, heavy dull thud of bone hitting a body, cracking, dry` | Dinosaurs |
| S39 | moyenne | Tricératops : mort | `giant animal dying, deep long groan, heavy body collapsing to the ground, dry` | Dinosaurs |
| S40 | moyenne | Ankylosaure : grognement grave | `very low guttural grunt of a big armored reptile, short rumbling exhale, dry` | Dinosaurs |
| S41 | haute | Ankylosaure : balayage de la queue | `heavy club swinging through air, slow powerful whoosh, armor plates rattling, dry` | Dinosaurs |
| S42 | haute | Ankylosaure : impact de la massue | `heavy bone club hitting a body, deep crunching thud, dry, no reverb` | Dinosaurs |
| S43 | moyenne | Ankylosaure : mort | `large armored animal dying, low groan, heavy armored body thudding down, plates clacking, dry` | Dinosaurs |

### Brachiosaure et ptérosaures (2026-12-16)
Provisoire : brachio = grognements du T-Rex (idle) à ×0,5 (menu Brachiosaurus - Provisional Voice) ; ptérosaures muets
(listes callClips / flapClips / takeoffClips / splashClips de Settings/Fauna/Resources/Flyers/Pterosaurs.asset).
| S44 | haute | Brachiosaure : appel grave (2 à 3 variantes) | `enormous long-necked herbivore call, very deep resonant low hum and rumble, like a whale moan through a huge chest, slow, dry` | Dinosaurs/Brachiosaurus |
| S45 | moyenne | Brachiosaure : souffle et grondement de repos | `giant animal slow heavy exhale, deep stomach rumble, calm, dry` | Dinosaurs/Brachiosaurus |
| S46 | moyenne | Brachiosaure : alerte de la harde | `huge herbivore alarm, deep two-tone honk carried far, low and booming, dry` | Dinosaurs/Brachiosaurus |
| S47 | basse | Brachiosaure : arrachage de feuillage | `large animal tearing leaves from high branches, branches creaking and snapping, chewing, dry` | Dinosaurs/Brachiosaurus |
| S48 | moyenne | Ptérosaure : cri (2 à 3 variantes) | `large flying reptile call, harsh croaking screech like a heron mixed with a crow, distant, dry` | Fauna/Flyers |
| S49 | moyenne | Ptérosaure : battement d'ailes | `huge leathery wings flapping, slow heavy whoosh, skin membrane snapping, dry` | Fauna/Flyers |
| S50 | basse | Ptérosaure : piqué et plongeon | `large bird diving into water, wind whistle then sharp splash, dry` | Fauna/Flyers |

### Végétation (2026-12-16)
| S51 | moyenne | Bruissement de feuillage (3-4 variantes, 0,4-0,8 s) | `brushing through dense ferns and large leaves, soft leafy swish, footsteps not included, dry, no reverb` | Resources/Audio/FoliageRustle |

### Météo (2026-12-16, pour `specs/SPEC_meteo.md`)
Provisoire : vent fort et tonnerre lointain repris de DyingStar (`Assets/Sounds/Weather/`) ; pluie et tonnerre proche muets.
| S52 | haute | Pluie fine sur feuillage tropical (boucle 30 s) | `light tropical rain on broad jungle leaves, steady soft patter, seamless loop, no thunder, dry` | Sounds/Weather |
| S53 | haute | Averse tropicale violente (boucle) | `heavy tropical downpour on jungle canopy, dense roaring rain, seamless loop, no thunder` | Sounds/Weather |
| S54 | haute | Pluie sur toit de chaume ou de bois, vue de l'intérieur (boucle) | `rain on a thatched and wooden roof heard from inside a hut, muffled drumming, drips, seamless loop` | Sounds/Weather |
| S55 | moyenne | Tonnerre proche (3 variantes) | `close thunder strike, sharp crack then long rolling rumble, outdoors, no rain` | Sounds/Weather |
| S56 | basse | Vent modéré dans la canopée (boucle) | `moderate wind through tall jungle canopy, leaves rustling in gusts, seamless loop` | Sounds/Weather |
| S57 | haute | Coups de hache dans un tronc (4 variantes `Lumber_Chop_01..04`) | `axe chopping into a living tree trunk, single solid wooden thunk, wood chips, dry, no reverb` | Sounds/Lumber |
| S58 | haute | Charnière qui cède avant la chute (`Lumber_Crack`) | `tree trunk hinge cracking and creaking before falling, splintering wood fibres, dry` | Sounds/Lumber |
| S59 | haute | Cime qui tombe à travers la canopée, 3 s (`Lumber_Fall`) | `large tree crown falling through jungle canopy, leaves and branches swishing and snapping, 3 s` | Sounds/Lumber |
| S60 | haute | Impact du tronc au sol (`Lumber_Impact`) | `heavy tree trunk hitting the ground, deep thud, branches breaking, ground shake` | Sounds/Lumber |
| S61 | moyenne | Bille posée sur le tas de bois (`Lumber_BilletDrop`) | `heavy wooden log dropped onto a woodpile, hollow knock` | Sounds/Lumber |
| S62 | moyenne | Bille hissée sur l'épaule (`Lumber_BilletPick`) | `lifting a heavy log onto the shoulder, wood scrape, effort exhale` | Sounds/Lumber |
| S63 | haute | Cri d'alerte d'homme la nuit (2-3 variantes, sans paroles) | `man yelling an urgent alarm in the night, short sharp shout, no words, outdoors, dry` | Resources/Sounds/HamletAlarm (`Shout_M_01`…) |
| S64 | haute | Cri d'alerte de femme (2 variantes, sans paroles) | `woman yelling an urgent alarm in the night, short sharp shout, no words, outdoors, dry` | Resources/Sounds/HamletAlarm (`Shout_F_01`…) |
| S65 | moyenne | Casserole frappée pour l'alarme | `banging a metal pot with a stick repeatedly to raise an alarm, urgent, outdoors, dry` | Resources/Sounds/HamletAlarm (`Pot_01`) |
| S66 | moyenne | Réveil en sursaut (joueur) | `man waking up with a start, sharp gasp of breath, short, dry` | Resources/Sounds/Player (`WakeGasp_01`) |
| S67 | moyenne | Grognement de douleur du joueur (chute, morsure ; 3 variantes) | `man grunting in pain after a hard fall, short, breathy, no words, dry` | Resources/Sounds/Player (`Pain_01`…) |
