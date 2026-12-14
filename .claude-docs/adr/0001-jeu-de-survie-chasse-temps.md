# 0001. Passage en jeu de survie : besoins, chasse réelle, saut de temps hybride

- **Statut :** Accepté sur le principe (arbitrages de l'utilisateur du 2026-12-13 intégrés ; détails à valider en jeu)
- **Date :** 2026-12-13
- **Portée :** projet entier (joueur, PNJ, faune, temps, UI, sauvegarde, dialogue IA)

> Premier ADR du projet : il ouvre le dossier `.claude-docs/adr/`. Spec détaillée : `.claude-docs/specs/SPEC_survie.md`.
> Décision liée, prise le même jour : le sci-fi est retiré du jeu (plus de navette, pas d'arme à
> énergie ; on garde les plantes alien lumineuses, le lore des colons de Zorion, la combinaison du joueur).

## Contexte

Claudius est un jeu d'exploration et de dialogue IA. Le monde est déjà vivant : horloge
(`GameClock`, 1 h de jeu par minute réelle), cycle jour / nuit, routines de PNJ (travail, marché,
nuit chez soi en brouillon), écosystème prédateurs / proies où les animaux ont faim, se blessent,
meurent, laissent des carcasses et se reproduisent. Mais le joueur n'a ni besoins ni points de vie
(une morsure le renvoie au départ), personne ne peut blesser un animal à part un autre animal, les
PNJ n'ont pas de besoins, et il n'existe aucun moyen de passer le temps.

L'utilisateur a décidé le 2026-12-13 de faire de Claudius un jeu de survie : jauges du joueur avec
dégâts, PNJ dont la faim, la soif et la fatigue pilotent la routine, chasse réelle du gibier (y
compris les raptors, en groupe), et un « Attendre / Dormir ».

Kingdoms avait un « Attendre » par accélération continue ×60 du temps et de `Time.timeScale` :
la physique et les états des PNJ s'y dérèglent (gros pas de temps, décisions en rafale).

## Options envisagées

1. **Accélération continue (Kingdoms)** : simple à brancher, mais tous les systèmes tournent ×60 ;
   bugs de physique constatés, métabolisme des créatures emballé, coût CPU.
2. **Saut instantané** (fondu au noir, heure + N) : robuste, mais aucun ressenti du temps qui passe.
3. **Hybride** : 3 à 5 s de time-lapse **visuel** (ciel, soleil, ombres, `timeScale` ≤ 10), puis
   saut direct ; chaque système rattrape le temps écoulé en un bloc par une API dédiée.

Pour la survie : besoins propres au joueur seulement, ou modèle commun joueur / PNJ. Pour la chasse :
nouveau système de combat, ou extension du modèle de vie existant de la faune.

## Décision

- **Saut de temps hybride (option 3).** `GameClock` gagne un mode « saut » : l'heure visuelle avance
  pendant le lapse mais la simulation reçoit zéro ; au commit, les systèmes inscrits comme
  `ITimeSkipListener` rattrapent dans un ordre fixe (écosystème, PNJ, joueur, visuels). Aucune
  simulation n'est intégrée en accéléré. Durées 1-24 h, « jusqu'à l'aube », « jusqu'au soir ».
- **Un modèle de besoins unique** (`NeedsState` / `NeedsProfile` / `NeedsModel`, pur et testable)
  pour le joueur et les PNJ, profils différents. Le temps vient toujours de l'horloge, jamais de
  `Time.deltaTime`.
- **Le joueur a des PV (100) et trois jauges** qui infligent des dégâts à zéro. Les morsures
  deviennent des dégâts. La mort ramène au **dernier lieu de repos** (+6 h, PV 50) et laisse un sac
  (nourriture, munitions) sur place. Réglage de difficulté Détente / Normal / Rude, défaut Normal.
- **Dormir partout, qualité selon le lieu** : lit d'une maison, campement du joueur (tente, sac de
  couchage), près d'un feu, à même le sol. Il n'y a plus de navette, donc pas de base fixe.
- **Quatre armes rustiques** : couteau, lance (estoc et lancer), arc, fusil de chasse (bruyant),
  trouvées sur des points de loot ou achetées ; les boutiques ont des stocks et rachètent au joueur.
  Animations tirées de la bibliothèque UAL (Quaternius).
- **La faune reste celle de l'écosystème** : on ajoute des dégâts d'origine humaine
  (`CreatureLife.TakeDamage`, cause `Hunted`), une riposte, le dépeçage. Le renouvellement des
  populations est déjà assuré par `EcosystemModel`. La chasse est **vivante si la proie est
  vivante** (près du joueur), **simulée par probabilité sinon**, avec quotas et refuges.
- **Les PNJ ne meurent pas** (ils portent quêtes et boutiques) : leurs besoins ajoutent des courses
  (repas, eau, sommeil, chasse) à `NPCRoutine` et à sa partie nuit, nourries par un garde-manger de
  hameau ; ils en parlent via `NPCWorldContext`.
- **Gibier** : lapin, raptor, ours par le joueur et les PNJ ; T-rex par le joueur seulement ;
  brachiosaures intouchables.
- Livraison en cinq phases testables séparément (temps ; survie du joueur ; chasse du joueur ;
  besoins des PNJ ; chasse des PNJ).

## Conséquences

- Le jeu change de genre : il faut un réglage de difficulté et des jauges discrètes pour ne pas
  écraser l'exploration et le dialogue.
- Tout nouveau système qui dépend du temps doit lire `GameClock.SimulationDeltaMinutes` et
  implémenter `ITimeSkipListener` ; compter en secondes réelles devient une dette.
- `EcosystemManager` cesse de calculer son propre pas de temps ; les gros sauts (24 h) se font en
  sous-pas et doivent être vérifiés à l'overlay.
- La sauvegarde gagne les états vitaux, les besoins des PNJ et les garde-mangers (rétrocompatible :
  absent = valeurs par défaut).
- La boutique doit savoir acheter au joueur (viande, trophées) ; l'analyse IA gagne `[GIVE]`, le chat
  ne donne toujours rien (règle B2).
- La bibliothèque UAL couvre arc, lancer, estoc, coups reçus, mort, manger, boire, se coucher,
  s'asseoir ; **elle n'a pas de clip de tir au fusil** : `Pistol_*` en placeholder, un vrai clip
  reste à produire.
- Il faut des points de loot placés dans le monde, des stocks de boutique et leur sauvegarde.
- Aucune mécanique de survie ne doit dépendre d'un objet ou d'un lieu sci-fi (navette, objets à
  plasma ou scanner) en cours de retrait.
