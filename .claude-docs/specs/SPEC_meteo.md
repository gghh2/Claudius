# SPEC — Météo systémique (ADR 0004)

> Statut : **spécifiée et implémentée en 4 lots** (2026-12-16, agent météo), à poser et tester en Play.
> Lots : `meteo1_core`, `meteo2_visuel`, `meteo3_survie`, `meteo4_pnj_faune` (scratchpad, voir les POSE.txt).
> Règles : ADR 0003. La météo est un **état du monde** : une seule météo partagée, calculée par l'hôte,
> déterministe (graine + `GameClock`), sauvée côté monde. Aucune écriture de `Time.timeScale`.
> Sources reprises de DyingStar (`H:\DyingStars\.claude-docs\rapports\2026-10-06-meteo\`) : hachage entier
> SplitMix64 et ses vecteurs témoins (`hash.rs`), rafales « sans état » (somme de sinus à phases hachées),
> mélange des boucles de son par plages (étude son 06), principe « f(graine, t), le jeu échantillonne ».
> Non repris : la poussière, les tempêtes de sable, le service externe et la carte synoptique (planète entière),
> le modèle de fluides (prototype lourd, inutile à l'échelle d'une vallée).

## 1. Principes

- **Physique simplifiée mais réelle** : des valeurs en °C, hPa, mm/h, m/s, avec des formules publiées
  (Magnus, Stull, Steadman). Les ordres de grandeur sont ceux d'une forêt tropicale humide de plaine
  (Amazonie, Bornéo).
- **Fonction pure du temps** : `WeatherModel.Sample(minutes)` ne dépend que de la graine, de la minute de jeu et
  d'un éventuel forçage console. Pas d'intégration image par image : un saut de temps ou un sommeil arrive
  directement sur la bonne météo, et le time-lapse visuel la joue en accéléré.
- Seul état intégré : **sol mouillé** et **cumuls de pluie** (rattrapés par pas de 10 min après un saut).
- **Requêtes simples** pour les autres systèmes (`IsStorm`, `KeepsPeopleIn`, `LocalAt`...), jamais leurs internes.
- **Couche, pas remplacement** : le rendu existant (DayNightCycle, FogController, AtmosphereRenderFeature,
  ciel de nuit en cours chez l'agent monde) garde ses valeurs ; la météo les **multiplie**.

## 2. Le modèle

### 2.1 Calendrier et saisons
- Année de **60 jours de jeu** (≈ 24 h de jeu réel à 1 min/s). Jour 1 = phase 0,35 : fin de saison sèche,
  les pluies arrivent dans la semaine.
- Humidité de saison `s` (0 sèche → 1 pluies) : cosinus annuel aplati en plateaux, transitions d'environ 10 jours.
- Libellés : « saison sèche », « saison des pluies », « fin de la saison sèche, les pluies arrivent »,
  « fin de la saison des pluies ».

### 2.2 Température (°C)
Référence : niveau de la mer (plan d'eau ≈ 1,5 m), terrain découvert.

| | Saison sèche | Saison des pluies |
|---|---|---|
| Moyenne | 26,5 | 26,0 |
| Demi-amplitude par ciel clair | 6,0 (20,5 → 32,5) | 4,0 (22 → 30) |
| Point de rosée de base | 19,5 | 23,0 |

- **Cycle diurne** : minimum au lever (6 h), maximum à 14 h 30 ; montée en sinus, refroidissement nocturne
  exponentiel (τ = 5 h).
- **Nuages** : l'amplitude diminue de 55 % sous un ciel couvert (nuits moins froides, jours moins chauds).
- **Pluie** : l'air se refroidit vers la **température humide** (Stull 2011), en proportion de la pluie des
  30 dernières minutes (jusqu'à 85 % de l'écart à 8 mm/h) : un orage d'après-midi fait chuter de 31 à ~25 °C.
- Bruit lent ±0,8 °C (12 h).
- **Locale** (`WeatherSystem.LocalAt`) :
  - **altitude** : −6,5 °C/km, rosée −1,8 °C/km. Le monde va de 0 à plus de 80 m, avec des montagnes plus
    hautes : l'effet est réel mais faible (−0,5 °C à 80 m, −1,3 °C à 200 m) ;
  - **creux** (sol moyen à 60 m plus haut de 15 m) : par nuit claire et calme, l'air froid s'y accumule,
    jusqu'à −3 °C (inversion : les fonds de vallée sont les plus froids à l'aube) ;
  - **forêt** : −1,5 °C au plus chaud, +0,8 °C la nuit (tampon de la canopée) ; vent ×0,35 ; 35 % de la pluie
    interceptée ;
  - **eau** : amplitude réduite de 25 % ;
  - **vent** : +1/300 par mètre d'altitude (crêtes plus ventées), borné à ×1,6.

Plages obtenues (simulation hors ligne de 600 jours, 3 graines) : **20,0 à 32,5 °C** au niveau de la mer.

| Heure | Saison sèche, ciel clair, plaine | Saison des pluies, couvert, plaine | À 200 m (crête) |
|---|---|---|---|
| 6 h | ~20,5 (creux : ~18) | ~23,5 | −1,3 |
| 14 h 30 | ~32,5 (forêt : ~31) | ~27,5 ; ~24-25 sous l'orage | −1,3 |
| 22 h | ~24 | ~24,5 | −1,3 |

### 2.3 Régimes et pression
- **Régimes** : beau, nuageux, averses, pluie, orage. La **brume n'est pas un régime** : elle découle du point
  de rosée (§2.4). La console peut la forcer.
- **Chaîne de Markov** sur des blocs de durée tirée (beau 3-8 h, nuageux 2-6 h, averses 1,5-4 h, pluie 3-8 h,
  orage 1-3 h). Le régime suivant et la durée sont tirés par `WeatherHash` (graine, n° du bloc). Les poids de
  base (lignes = de, colonnes = vers beau / nuageux / averses / pluie / orage) :

  | de \ vers | beau | nuageux | averses | pluie | orage |
  |---|---|---|---|---|---|
  | beau | 0,55 | 0,35 | 0,07 | 0,02 | 0,01 |
  | nuageux | 0,30 | 0,35 | 0,20 | 0,10 | 0,05 |
  | averses | 0,15 | 0,35 | 0,25 | 0,15 | 0,10 |
  | pluie | 0,05 | 0,35 | 0,20 | 0,35 | 0,05 |
  | orage | 0,05 | 0,30 | 0,25 | 0,35 | 0,05 |

  Modulés par la saison (beau ×(1,6−0,9 s), averses ×(0,4+1,2 s), pluie ×(0,25+0,75 s), orage ×(0,2+1,3 s)),
  par l'heure de début du bloc (11-17 h : convection, averses ×1,8, orage ×(1+2 s) ; 20-6 h : orage ×0,3,
  averses ×0,6, beau ×1,3). Le **jour 1** ne tire que beau ou nuageux (début guidé).
- **Transitions graduelles** : chaque changement est fondu sur **1 h 15** de jeu.
- **Fréquences obtenues** (600 jours, 3 graines) :

  | | beau | nuageux | averses | pluie | orage | pluie / jour |
  |---|---|---|---|---|---|---|
  | Saison sèche | 67 % | 27 % | 3 % | 2 % | ~0 % | **~2 mm** (60 mm/mois) |
  | Saison des pluies | 28 % | 33 % | 18 % | 17 % | 3-4 % | **~14 mm** (420 mm/mois) |

  Réel : 50-100 mm/mois en saison sèche, 250-450 mm/mois en saison des pluies selon les forêts tropicales.
- **Pression** : 1010 hPa + décalage du régime (beau +2,5, nuageux +0,5, averses −1, pluie −3,5, orage −4,5)
  + **marée atmosphérique semi-diurne** réelle des tropiques (±1,2 hPa, maxima vers 10 h et 22 h) + bruit lent
  ±1,5. Plage obtenue 1003-1015 hPa. **Tendance** sur 3 h : elle nourrit les mots des PNJ (« le temps se gâte »).

### 2.4 Humidité, rosée, brume
- HR par la formule de **Magnus** à partir de T et du point de rosée ; la pluie rapproche la rosée de T (saturation).
- **Brume** quand l'écart T − rosée < 1,2 °C et le vent < 3 m/s (intensité 0-1), moins sous la pluie.
  Calculée dans les creux et au bord de l'eau (où MorningMist pose ses nappes) : c'est le refroidissement
  nocturne des creux qui la fait naître à l'aube. Environ 22 % du temps, surtout en fin de nuit en saison des pluies.

### 2.5 Vent
- Moyenne par régime (beau 2, nuageux 3, averses 3,5, pluie 4,5, orage 5 m/s), brassage de l'après-midi
  (+40 %), nuits calmes (×0,6), bruit lent ; **front de rafales d'orage** +6 m/s.
- **Rafales** : enveloppe 0-1 faite de trois sinus (5,3 / 9,1 / 16,7 min de jeu = secondes réelles) à phases
  hachées : sans état, identique partout. Facteur de rafale 0,45 (beau) à 0,9 (orage). Rafales max ~20 m/s.
- Direction : alizé d'est (vient de 90°) ±35°, puis la direction de l'outflow de l'orage pendant l'orage.

### 2.6 Précipitations
- Averses : cellules hachées de ~25 min, jusqu'à ~9 mm/h, sèches entre elles.
- Pluie : 1 à 2 mm/h, continue.
- Orage : pic au premier tiers du bloc (~15 mm/h, jusqu'à ~25), puis traîne stratiforme ~2 mm/h.
- `precip` (instantané) et `precip30` (moyenne des 30 dernières minutes, ce qui refroidit l'air et éteint les feux).
- **Sol mouillé** 0-1 : 2 mm le détrempent ; il sèche selon le déficit de pression de vapeur, le vent et le soleil
  (quelques heures par beau temps, une nuit humide ne le sèche pas). **Cumul ~24 h** (décroissance exponentielle)
  et cumul depuis le début.

### 2.7 Déterminisme et saut de temps
- Graine 64 bits tirée à la nouvelle partie, sauvée. Hachage SplitMix64 (vecteurs témoins de DyingStar,
  `meteo test`).
- `ITimeSkipListener` ordre **90** (avant l'écosystème, 100, et les PNJ, 200) : intègre le sol et les cumuls par
  pas de 10 min, puis publie la météo d'arrivée. Le corps du joueur (ordre 55) intègre sa propre exposition.
- Forçage console : un régime imposé de t0 à t1, fondu d'entrée 20 min, de sortie 1 h ; sauvé.

## 3. Effets sur le monde

### 3.1 Visuel (lot 2)
- **Nuages** volumétriques : couverture = 0,18 + 0,74 × couvert (au lieu de la valeur fixe 0,38 de la
  feature), densité ×(1 + 0,8 orage + 0,4 pluie). Lissés pour ne pas « sauter ».
- **Lumière** (LateUpdate, après DayNightCycle) : soleil × (1 − 0,75 couvert^1,5 − 0,1 orage), ombres adoucies
  (×(1 − 0,7 couvert)), lune ×(1 − 0,85 couvert), sonde d'ambiance et réflexions ×(1 − 0,3 couvert − 0,15 orage).
- **Brouillard** : densité du brouillard atmosphérique ÷ visibilité, visibilité = 1/(1 + 0,5 mm/h) ×
  (1 − 0,6 brume) × (1 − 0,3 orage), plancher 0,06 (10 mm/h : le lointain à ~500 m).
- **Brume au sol** : `AmbienceDirector.MistFactor` vient du point de rosée quand la météo tourne (avant : fenêtre
  fixe autour de l'aube).
- **Pluie** : particules étirées dans une boîte de 50 m au-dessus de la caméra, 8,5 m/s (vitesse limite des
  gouttes), dérive du vent, tuées au contact du monde (pas de pluie sous un toit), 650 gouttes/s par mm/h,
  9 000 au plus ; atténuées la nuit ; coupées sous l'eau.
- **Vent dans la végétation** : `VegetationWind` (force, rafales, direction) suit le vent réel. FoliageURP lit
  déjà `_ClaudiusWind` / `_ClaudiusWindGust` : rien à faire côté shader.
- **Surfaces mouillées** : globaux `_ClaudiusWetness` (sol 0-1) et `_ClaudiusRain` (0-1) publiés. **Aucun shader
  ne les lit encore** : à brancher par l'agent forêt / terrain (smoothness +, albédo un peu plus sombre).
- **Éclairs** : Poisson, jusqu'à un toutes les ~4 s au pic de l'orage ; 300 m à 8 km ; lumière directionnelle
  bleutée en 2-3 scintillements. Visuels seulement (non partagés en multi : chaque client tire les siens).

### 3.2 Audio (lot 2)
- Boucles mélangées par plages, comme un conteneur de mélange (étude son de DyingStar) : pluie légère 0,2-3 mm/h,
  forte 3-14 mm/h, pluie sur le toit (abrité), vent modéré 2-7 m/s, fort 7-16 m/s, rafales d'orage
  (orage × enveloppe de rafale). Hauteur du vent modulée par la rafale.
- **Sous un toit** : passe-bas 1 100 Hz et boucle de pluie sur le toit. Sous l'eau : 600 Hz.
- **Tonnerre** : retard = distance / 343 m/s, plus grave, plus faible et plus sourd au loin.
- Les oiseaux et insectes de l'ambiance baissent sous la pluie (jusqu'à −45 %) et l'orage (−30 %).
- Sons : `Assets/Sounds/Weather/` (profil `Resources/Weather/WeatherAudioProfile`, menu
  Tools/Claudius/Weather/Profil audio). Repris de DyingStar : `wind_strong_001` (Freesound Nox_Sound, CC0),
  `storm_wind_loop_01` (ex `dust-wall-inside-loop-1`), `thunder_far_1..4` (ex `dust-lightning-far-1..4`).
  Vent modéré : `Sounds/FX/wind-blowing-sfx-12809.mp3`. **Manquent** : pluie (3 boucles) et tonnerre proche (SOUND_REQUESTS).

## 4. Effets systémiques

### 4.1 Le corps du joueur (lot 3, `PlayerWeatherExposure`, sur le joueur)
- **Mouillé** 0-1 : pluie à découvert (+0,035 par mm/h et par minute : trempé en ~6 min sous 5 mm/h, ~30 min
  sous une pluie fine), nage = trempé. Séchage par heure : (0,1 + 0,35 × DPV(kPa) × (1 + 0,25 vent)) × (1 + soleil)
  + 2,5 × feu. Au soleil sec : ~1 h ; nuit humide : ~10 h ; près d'un feu : ~30 min.
- **Ressenti** = température apparente de **Steadman** (BoM) : AT = T + 0,348 e − 0,70 v + 0,70 Q/(v + 10) − 4,25
  (e : pression de vapeur, v : vent, Q : rayonnement absorbé, 100 W/m² au soleil de midi, 0 à l'ombre d'un toit,
  ×0,15 sous la canopée), − mouillé × min(7, 1,5 + 0,6 v) (évaporation), + 8 × feu (< 3,5 m).
- **Seuils** (hystérésis 1 °C) : < 14 « grelotte », < 19 « froid », ≥ 34 « chaud », ≥ 41 « chaleur accablante ».
- **Effets** (via `PlayerVitals.ApplyWeatherDrain`, même échelle de difficulté que les besoins) :
  - chaleur : soif ×(1 + 0,06 × (ressenti − 31)), jusqu'à ×2 ;
  - froid : fatigue ×(1 + 0,08 × (19 − ressenti)), jusqu'à ×1,8 ;
  - endurance (récupération) : −4 %/°C sous 19, −3 %/°C au-dessus de 36 (plancher 0,6 / 0,7).
  - Pas de dégâts directs : sous les tropiques il ne gèle pas ; le danger passe par la soif et l'épuisement.
- **Gourde** : sous ≥ 3 mm/h à découvert, +1 charge toutes les 20 min de jeu (une large feuille en entonnoir :
  1 m² × 5 mm/h = 5 L/h).
- Sommeil : dans un lit ou une tente, abrité ; dehors sous la pluie, on se mouille et le froid retient l'énergie.
- Non sauvé (le corps sèche en une heure).

### 4.2 Feux (lot 3)
- **Allumer** : refusé si ≥ 4 mm/h (30 min) à découvert : « Sous cette pluie, l'amadou ne prend pas :
  abritez-vous sous un toit ou un surplomb. »
- **Feu du joueur** à découvert : la pluie mange le bois (jusqu'à 2× plus vite à 6 mm/h) ; 10 min de jeu
  d'averse ≥ 6 mm/h l'éteignent (toast si le joueur est à < 40 m). Sous un toit, il tient.
- **Feux de hameau** : flammes jusqu'au quart et plus de fumée sous la pluie ; la veillée est annulée (§4.3).
- Limite : pendant un saut de temps, un feu brûle sa durée normale (la pluie n'est pas rejouée sur lui).

### 4.3 PNJ (lot 4)
- `KeepsPeopleIn` (orage ≥ 0,4 ou ≥ 5 mm/h sur 30 min ; sort sous 0,15 et 2 mm/h) : le PNJ abandonne courses,
  chasse et travaux, rentre à sa porte et s'abrite (caché, comme la nuit) ; sans maison, il attend à son point.
  Jamais quand le joueur a affaire à lui (quête). Il ressort par vagues quand la pluie faiblit ; à la nuit,
  l'abri devient la nuit. Le cœur de `NPCMovement` n'est pas touché.
- **Veillée** annulée si ≥ 2 mm/h (30 min) ou orage ≥ 0,3.
- **Prompt de dialogue** (`NPCWorldContext`, donc aussi AIDialogueManager) : « Temps qu'il fait : il pleut, doux
  et humide, du vent de l'est ; le ciel se charge, un orage menace. Saison : ... ». **Des mots, pas de
  chiffres** : les colons n'ont pas d'instruments. La tendance vient de la météo réelle à venir (le prochain
  régime naturel) et du baromètre : c'est le savoir des anciens.
- **Lore** (`WorldGrounding.Climate`) : climat tropical humide, deux saisons, orages d'après-midi, jamais de
  neige ni de gel.
- **Bavardages** : sujet « météo » quand elle vaut un mot (orage, averse qui dure, 25 mm depuis hier, chaleur,
  brume, pluies qui tardent) ; le fait « temps : ... » est toujours donné à l'IA des bavardages.

### 4.4 Chasse et pêche (lot 4)
- Pas de départ en chasse de hameau sous l'orage ou l'averse (le jour n'est pas consommé : ils partent après).
- Pêche (qualité des eaux) : ×1,2 baromètre en baisse (avant un front), ×1,1 pluie fine, ×(1 − 0,5 orage) ;
  foëne ×(1 − 0,4 × cumul 24 h / 25 mm) (eau trouble).

### 4.5 Faune (lot 4)
- Animaux au sol : pauses ×(1 + 1,5 orage + 0,12 × mm/h plafonné à 5) : ils bougent moins.
- Volatiles (oiseaux, ptérosaures) : posés sous `GroundsFlyers` (orage ≥ 0,25, rafales ≥ 15 m/s ou ≥ 6 mm/h ;
  sortie à 0,1 / 11 m/s / 3 mm/h). Ils reprennent leur vol par le mécanisme des perchoirs du matin.

## 5. Interface

### 5.1 HUD : des sensations, pas de thermomètre
Choix : une carte discrète au-dessus des jauges de survie (« Trempé, froid », « Mouillé », « Chaleur
accablante », « · le feu sèche »), visible seulement quand le corps est concerné, et des toasts aux changements
(« Vous êtes trempé. », « Vous grelottez : abritez-vous, approchez-vous d'un feu. », « Vos vêtements sont secs. »).
Pourquoi : les colons n'ont ni thermomètre ni baromètre (ADR 0001, réalisme) ; le joueur lit le ciel, entend
le tonnerre approcher et écoute les PNJ. La carte reprend le style de la carte « Surchargé ».
Pictogrammes à générer plus tard (IMAGE_REQUESTS).

### 5.2 Console et logs
`meteo` (état région + joueur + corps), `meteo force <beau|nuageux|averses|pluie|orage|brume> [h]`,
`meteo stop`, `meteo prevision [h]`, `meteo stats [jours]`, `meteo graine [n]`, `meteo log`, `meteo eclair [m]`,
`meteo test`. Logs `[WEATHER]` sous `GlobalDebugManager` (nouveau `DebugSystem.Weather`, champ `weatherDebug`).

## 6. Sauvegarde (côté monde)
`SaveData.weatherData` (`WeatherSaveData`) : graine (texte), forçage, sol mouillé, cumuls, brume forcée.
Absent (ancienne save) : la météo tirée pour la session, sauvée ensuite. Le corps du joueur n'est pas sauvé.

## 7. Multi (ADR 0003)
- L'hôte possède la graine, le forçage et le sol ; un client recalcule tout de `Sample(minutes)` avec la même
  graine et l'horloge partagée (rien à synchroniser image par image, comme le prévoit DyingStar).
- `PlayerWeatherExposure` est par joueur, sur son GameObject ; les PNJ et la faune ne lisent que des requêtes du
  monde. Seuls éclairs et particules sont locaux.

## 8. Non fait, pistes
- Shaders « mouillé » (lire `_ClaudiusWetness`), flaques, éclaboussures au sol, gouttes sur la caméra.
- Sons de pluie (boucles) et tonnerre proche : à générer.
- Pluie pendant un saut de temps sur les feux du joueur ; PNJ qui se mouillent ; abris légers des PNJ sans maison.
- Inondations, crues des rivières en saison des pluies (lien avec la pêche et les gués).
- Cultures et cueillette selon la saison.
