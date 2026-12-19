# Questions en attente — Claudius

> Questions empilées pendant que l'utilisateur est absent (« ne t'interromps pas, empile »).
> Chaque question indique le **choix par défaut appliqué** en attendant. Réponds à côté de chaque ligne,
> puis Claude la retire (et met à jour ADR / BACKLOG si la réponse tranche une décision).

## À juger en jeu (pas de décision à prendre avant le test)
- **Racloir des PNJ** : trop petit ? 0,5 → ~0,8.
- **Voix provisoire du brachio** (T-rex grave) : fait-elle croire à un danger ?
- **Sons d'orage provisoires** (tempêtes de sable de DyingStar).
- **Tonneaux Ata Khani** amincis (0,62 × 0,9 m) : cercles déformés ?
- **Fréquence des bavardages** des PNJ (une tentative / 14–24 s, 60 % le jour, 2 échanges simultanés).
- **Bille à l'épaule** en vue subjective : traverse-t-elle la caméra ?
- **Lianes d'une fougère arborescente** : E récolte d'abord les lianes, l'abattage ensuite. Gênant ?
- À lancer par l'utilisateur (pas via MCP) : `Tools/Claudius/Docs/Icônes de secours (rendu 3D)`, scène sauvegardée.

## Nouvelles questions (agent PNJ suite)
- **Marchands ambulants** sans maison : gardent leur lanterne la nuit sur la route ? *Par défaut :* oui.
- **Bois d'un saut sans arbre disponible** (ou réserves ≥ 80 %) : forfait de corvée de lisière, ou rien ? *Par défaut :* forfait.

## Nouvelles questions (agent PNJ réglages)
- **Fenêtre d'extinction à la main** : 1 h de jeu (≈ 1 min réelle) entre réveil et secours. Passer à 2 h ? *Par défaut :* 1 h.
- **Feu du hameau le matin** : retombe seul en braise, ou un PNJ le couvre à genoux ? *Par défaut :* seul.

## Nouvelles questions (bête, monture, outils — posé le 2026-12-17, défaut appliqué)

- Désarçonné si un coup retire plus de 25 % des PV ou si les PV passent sous 30 %. *Défaut appliqué.*
- Faucher donne aussi du fourrage (même plafond, 1 par heure). *Défaut : oui.*
- Réputation pour le travail : +1 par heure, au plus 2 par jour (partagé avec les dons). *Défaut appliqué.*
- L'inventaire s'ouvre sur l'onglet « Bête » quand elle est à portée. *Défaut : oui.*
- Geste du dos : 0,5 s (clip accéléré ×2,6) ; 0,8 s possible. *Défaut : 0,5 s.*
- Gratter à genoux en marchant fait glisser les pieds. *Défaut : accepté.*

## Nouvelles questions (posé le 2026-12-17, défaut appliqué, mineures)

- **Vignette de sentier « enclume sur souche »** (hors forge) : gardée. *Défaut : non retirée.*
- **Surfaces fines encore à l'envers** (filet du ponton, peaux, séchoir, bord des champignons lumineux) : sans effet visible. *Défaut : rien fait.*

## Nouvelles questions (lots du 18 déc., défaut appliqué)

- **Carnet du naturaliste** (fusion guide + carnet) : prix par défaut 60 cr en boutique ; il n'élargit plus le rayon de la carte.
- **Furtif** : parler à un PNJ le coupe toujours (les panneaux ne font que le suspendre).
- **Inventaire** : le sous-onglet interne « Fabriquer » est gardé en plus de l'onglet P de la barre.
- **Chute** : rien sous 4 m, mortel vers 18 m (exposant 1,3). À juger en jeu.
- **Faune** : les petits animaux ne participent pas à l'écartement entre corps.
- **Exploration** : marqueur 3D invisible au lieu ; la capsule des trésors (TREASURE) reste visible. Tour du Poste vide quand la guetteuse est absente.
- **Reflet solaire** : seul le relief du terrain masque le soleil (pas les arbres ni les bâtiments).
- **« ! » des PNJ** : pas de « ! » lié à une menace (pas de type de quête « abattre ») ; pendant le début guidé, seuls les autres PNJ que la mentore interpellent ; 1 « ! » par hameau, 2 dès 4 résidents ; objet perdu 25 %/jour/hameau, un seul au monde ; délais 1 jour (proposée/acceptée), 3 jours (refus), 90 s entre bulles, 10 min après une conversation ; rien n'est sauvé.
- **Objectif de fabrication** : bouton toujours « Suivre la récolte » ; l'objectif attend la fabrication (même tout réuni), sinon « Abandonner ».

- **Quête « abattre » (HUNT)** : bête tuée par un PNJ → reste faisable avec la preuve ; bête morte autrement ou territoire vide → quête annulée proprement ; toute preuve de l'espèce acceptée une fois la bête du territoire morte ; seuls gardes et chasseurs demandent ; marqueur au centre du territoire ; libellé du journal « Chasse » (confirmé par l’utilisateur le 2026-12-18) ; récompense 120.

- **Barre d'onglets collée au panneau** (lot onglets_place) : les sous-onglets « Sac / Bête » restent près de la bête de bât ; si le panneau touche le haut de l'écran, la barre empiète dessus ; sur la Carte, elle se pose dans la bande du titre ; collée au panneau, sans écart.

- **HUD sur les panneaux** : décidé le 2026-12-18 — partout en jeu (6 onglets, dialogue, historique, passer le temps) ; seuls les menus (pause, sauvegarde, options, F7) le cachent ; petite fenêtre → réduits jusqu'à 0,6 puis cachés ; météo, horloge, crédits restent cachés.

- **Boucle de dialogue** (lot f7_dialogue_boucle) : délai avant de reproposer une mission rendue = 3 jours (FETCH 1), non sauvegardé ; bête évoquée sans chasse possible → simple reconnaissance vers un lieu inhabité ; **toutes les ruines sont habitées** (Labyrinthe, Temple, Obélisque) → une exploration « ruines » est rejetée (ajouter des ruines inhabitées ?) ; après « suivez-moi », bulle + reprise à la conversation suivante (pas de réouverture auto).

- **Reprise après « suivez-moi »** : le dialogue se rouvre aussi après un cadeau remis au siège ; s'il y a un panneau ouvert ou un danger, il se rouvre dès que c'est levé (dans les 2 min) ; avec E plus tard, accueil de reprise s'il est encore assis (10 min) ; mission à rendre prioritaire ; 0,6 s à moins de 3,5 m avant de rouvrir ; la pêche en cours ne bloque pas.

- **Exploration** (lots exploration_a–d) : récompense d'une découverte = la carte se complète + rumeur PNJ (pas de réputation) ; une seule « Carte du pays » (70 cr) ; cercle EXPLORE 110 m → 45 m (2 paliers) ; pas de traces de lapins.

- **Village et colons** (lot village_fusion) : nom « La Grange » (clé gardée) ; réputation fusionnée = moyenne ; feux du Perche et de l'Obélisque gardés en décor ; tour et tentes en trop retirées ; colons : un par hameau au chargement puis un par jour à 8 h ; pas de familles ; ~31 → ~56 PNJ.
- **Ruines** (lot ruines) : facteur du pack ×0,61, Oratoire et Maison du charpentier inclus ; maillage du Labyrinthe gardé (murs 1,45 m) ; « Solitude in the Woods » 6 m ; 5 ruines sauvages (seuils assouplis par l'orchestrateur : relief 4,5 m, pente 22°, sentier ≤ 350 m, lieu habité ≤ 900 m, altitude ≤ 220 m) ; trésor 2 fois sur 3.

- (2026-12-18, outil rangé sur le PNJ, défauts appliqués) 1. En fuite, l'outil tenu en main tombe au sol, même une hache (autre option : les outils courts restent à la ceinture) ; 2. il reprend l'outil en main une fois arrivé au travail ; 3. si le retour de l'outil est bloqué, il le garde rangé jusqu'à chez lui ; 4. tous les outils courts sont à droite, les longs tête en haut ; 5. un emplacement par outil (8) ; 6. si la dépose à sa place échoue de peu, l'outil est remis à sa place au lieu d'être posé au sol.

- (2026-12-18) Manette — sprint au clic du stick gauche : verrouillé jusqu'au retour du stick au repos, ou maintenu ? Défaut : verrouillé.
- (2026-12-18) Manette — boutons manquants : défaut Y bref = lampe torche (Y maintenu = observer), X = gourde, clic stick droit maintenu = vue subjective (bref = accroupi).
- (2026-12-18) Manette — LT : pas de mode visée dans le jeu, défaut = ralentit seulement le stick droit (×0,45). Faut-il une vraie pose de visée ?
- (2026-12-18) Manette — dialogue libre : défaut 10 réponses toutes faites à la croix ; clavier virtuel en partie 2.

- (2026-12-18) Multi — décisions de jeu (ETUDE_MULTIJOUEUR §7), défauts appliqués : 2 à 4 joueurs ; pas de pause en multi (sauf seul) ; sommeil « tous au lit » avec bascule en vote ; mort = à terre 60 s, relevable, sinon lieu de repos sans saut d'heure ; journal de quêtes commun ; un joueur à la fois par PNJ (verrou) ; IA appelée par l'hôte seul ; personnage stocké chez l'hôte.

- (2026-12-18) Multi vague 2 — défauts appliqués : vote de sommeil sans réponse en 30 s = rejoint ; durée = la plus courte permise ; seul l'hôte peut interrompre le lapse ; refus du vote = Retour arrière (rien à la manette) ; console « skip » de l'hôte sans vote. Quêtes : accepte celui qui parle au PNJ, n'importe qui abandonne, crédits à celui qui rend (pas de partage), FETCH sans somme des inventaires, suivi local, quêtes d'un joueur qui part restent au groupe, début guidé jamais partagé. Bourse par joueur ; carnet de faune commun.

## Nouvelles questions (lot mp_dialogue, 18 déc., défaut appliqué)

1. 2e joueur sur un PNJ occupé : **attendre** avec nouvel essai auto (défaut) / rejoindre la conversation (v2).
2. Délai d'inactivité du verrou d'un PNJ : **180 s** (défaut) / 60 s / jamais tant que le panneau est ouvert.
3. Actions du PNJ en multi : **chez le client** tant que le monde n'est pas partagé (défaut) / chez l'hôte dès l'étape 3.
4. Relais IA de **tous** les appels d'un client vers l'hôte (défaut, conforme à CLAUDE.md) / dialogue seulement.
5. PNJ absent chez l'hôte : **dialogue avec la description du client** (défaut) / refus jusqu'au partage des populations.
6. Accueil réutilisé sans IA : **désactivé pour un client** (défaut, régénéré à chaque ouverture), conservé pour l'hôte.

## Nouvelles questions (lot mp_perso, 18 déc., défaut appliqué)

1. Créateur : **écran du menu principal** (défaut) plutôt qu'une scène dédiée.
2. Créateur **à chaque nouvelle partie solo**, pré-rempli (défaut) ; en multi seulement si aucun personnage, + bouton « Personnage ».
3. Pas de corps / peau / taille au choix (un seul corps dans le pack).
4. Toutes les pièces du pack proposées sauf les casques, libellés neutres (« Modèle 3 / 6 ») — à trier ensemble en jeu.
5. L'IA reçoit nom + barbu/rasé + chauve + « en tenue de colon », sans couleurs.

## Nouvelles questions (lots mp_anim et mp_pnj, 18 déc., défaut appliqué)

1. Avatar : le calque de base suit aussi l'état du propriétaire (saut, chute), rattrapage à 0,35 s (défaut) — si l'avatar fait des allers-retours entre deux états, ne suivre que les calques au-dessus.
2. Outil emprunté d'un autre joueur : modèle du type d'outil, pas la variante exacte (défaut).
3. Torche d'un autre joueur : même grande lumière que la sienne (défaut) — à réduire si le coût GPU se voit.
4. PNJ chez le client : interpolation d'un intervalle entre deux échantillons (défaut) plutôt qu'un tampon fixe de 200 ms.
5. PNJ à plus de 250 m chez le client : figés, mis à jour toutes les 5 s (défaut) plutôt que masqués.
6. « Suivez-moi » / « asseyons-nous » demandés par un client : désactivés en attendant la requête client→hôte (défaut).

## Nouvelles questions (lot mp_faune, 18 déc., défaut appliqué)

1. Bonus de tir à la tête d'un client : calculé chez le client (défaut ; sa copie a ~0,1 s de retard), plafond de 30 chez l'hôte.
2. Plafond de 60 animaux vivants : global (défaut) ou par joueur.
3. Portée de contrôle d'un coup de client : 150 m (défaut).
4. Dépeçage par un client : hôte seul en attendant (défaut).

## Nouvelles questions (lot mp_dialogue2, 18 déc., défaut appliqué)

1. Répliques des conversations envoyées à tous les joueurs (défaut) plutôt qu'aux seuls écouteurs.
2. Écoute : 8 dernières répliques (défaut) ou tout l'historique avec défilement auto (demande de toucher DialogueUI).
3. Indicateur « en conversation » en texte (défaut) ou icône bulle.

## Nouvelles questions (lot mp_carte_joueurs, 18 déc., défaut appliqué)

1. 4e joueur : violet (le doré est la flèche locale).
2. Pas de ligne « Autres joueurs » dans la légende de la carte (sinon la colonne des quêtes se décale).
3. Nom seulement sur la grande carte, pas sur la minicarte.
4. Couleur du joueur non reprise ailleurs (étiquette au-dessus de l'avatar, salle d'attente).

## Nouvelles questions (lots mp_dialogue3 et perso_femme, 18 déc., défaut appliqué)

1. Dialogue : fermeture à 8 m (horizontal) pendant 1,5 s, même si une mission est proposée et pas encore acceptée, avec toast « Trop loin de X : la conversation s'arrête. »
2. Dans sa propre conversation, garder visible le début de la dernière réponse plutôt que tout en bas.
3. PNJ réservé tant qu'un panneau couvre le dialogue (F7, Historique), jusqu'aux 180 s d'inactivité ; écoute : 60 répliques gardées.
4. Créateur : cheveux longs proposés aussi aux hommes (les PNJ hommes ne les tirent pas) ; corps tiré 50/50 au premier passage ; « Aléatoire » ne change pas le corps ; une femme peut être chauve dans le créateur, jamais au tirage ; 50 % des PNJ femmes aux cheveux longs.

## Nouvelles questions (lot mp_pnj_tenue, 18 déc., défaut appliqué)

1. Un PNJ qui change de rôle (devenu garde, palefrenier…) garde son corps, comme en solo ; à activer plus tard (`Build()` chez l'hôte au changement, le réseau suit).
2. Genre des PNJ toujours deviné, pas stocké (voir ADR 0013).

## Nouvelles questions (lot mp_requetes_1, 18 déc., défaut appliqué)

1. L'hôte ne connaît pas l'inventaire ni la bourse du client : le client met de côté ce qu'il donne, l'hôte valide le monde (personnage chez l'hôte = étape 4).
2. Ce que le client reçoit arrive à la réponse, ce qu'il donne part tout de suite (sauf le fagot sur un feu de hameau, succès affiché tout de suite comme en solo).
3. Réserves et boutiques : état complet envoyé quand il change, plutôt que des variables réseau fines.
4. Réputation : une par hameau pour le groupe, tenue par l'hôte.
5. Cuisson : reste chez le joueur (ne touche que le personnage) ; feux posés par le joueur locaux pour l'instant.
6. Soigner un autre joueur au bandage : n'existe pas, rien fait.

## Nouvelles questions (lot perso_options, 19 déc., défaut appliqué)
- Q1 Nom en cours de partie : modifiable en solo, verrouillé en réseau. Les PNJ qui connaissent l'ancien nom ne sont pas prévenus.
- Q2 Un changement fait en jeu vaut aussi pour les prochaines parties.
- Q3 Changer de corps (homme ↔ femme) en cours de partie : autorisé.
- Q4 Gratuit depuis les Options (pas de miroir / barbier payant).
- Q5 Après « Valider » : retour aux Options.

## Nouvelles questions (lot menu_pause, 19 déc., défaut appliqué)
- Q1 Ordre : Reprendre, Sauvegarder / Charger, Options, Se débloquer, Revenir au point de départ, Menu principal, Quitter.
- Q2 Libellés : « Reprendre », « Revenir au point de départ » (ex-Respawn), « Sauvegarder / Charger ».
- Q3 Ligne de session en multi (code ou adresse, n / 4 joueurs, la partie continue) ; masquée en solo. Variante : la retirer.
- Q4 Logo de même taille qu'au menu principal.
- Q5 Fond : plus de voile plein écran, seulement voile latéral + bas. Variante : voile global léger si illisible.
- Q6 Cadre de référence propre au menu pause, sans toucher au CanvasScaler du Canvas UI de Game.

## Nouvelles questions (lot prep_build, 19 déc., défaut appliqué)

1. Crédit « Conception et développement : WarpZone ».
2. Packs Asset Store / CGTrader crédités en remerciement.
3. Musiques à la licence douteuse : signalées, rien retiré.
4. Société (companyName) : inchangée (DefaultCompany).
5. Logo du menu placé à l'exécution sous MainMenuPanel (le conteneur de la scène est trop petit pour un logo 3:1) ; scène non modifiée.

## Nouvelles questions (lot cle_hote, 19 déc., défaut appliqué)

1. Moteur par défaut du build distribué : **décidé le 19 déc.** — l'utilisateur utilise Ollama dans l'éditeur et dans l'exe : le build embarque Ollama (réglage de l'éditeur, plus de bascule). Un joueur sans Ollama passe sur « En ligne » dans Options et met sa clé (expliqué dans le LISEZMOI).
2. Avertissement « pas de clé » : une fois par lancement du jeu.
3. Clé Meshy : pas exposée aux joueurs (outil de dev).
4. Phrases de repli des PNJ sans IA : neutres, identiques pour tous les rôles.

## Nouvelles questions (lot mp_lissage, 18 déc., défaut appliqué)

1. Avatars des joueurs : on garde NetworkTransform en mode « Lerp » de NGO plutôt que le tampon des marionnettes (à revoir si à-coups).
2. Entités entre 130 et 250 m affichées avec ~1 s de retard : accepté (option : bande à 0,5 s, ~1 Ko/s de plus).
3. Interpolation linéaire lissée plutôt qu'Hermite (l'instantané ne porte pas de vitesse).

## Nouvelles questions (coiffures femme v2, 18 déc., défaut appliqué)

1. Coupe 6 : elle s'arrête au-dessus des épaulettes (pas de traversée) plutôt que de couvrir les épaules.
2. Oreilles visibles à travers la coupe 6 (cheveux rangés derrière) plutôt qu'une coupe plus large.

## Nouvelles questions (lots mp_requetes_2 et mp_requetes_3, 18 déc., défaut appliqué)

1. Feux de camp posés par un joueur : partagés par le groupe, rallumables par tous, 6 au maximum (le plus ancien s'éteint).
2. Pêche : la prise reste décidée chez le client ; l'hôte ne fait que retirer le poisson de son stock.
3. Bûcheronnage : le travail du client (abattage, débitage) est rejoué chez l'hôte sans vérification fine (coop) ; seule la livraison au tas de bois attend la réponse.
4. Lance ramassée par un autre que son lanceur : elle revient au ramasseur.
5. Notes : bibliothèque de lore du groupe, tenue chez l'hôte ; le client garde une copie pour son journal.
6. FETCH partagée, objets dans plusieurs sacs : rien changé (celui qui rend doit tout avoir) ; « rendu de groupe » recommandé pour un lot suivant (BACKLOG).
7. Objets de quête partagés : miroir compact par messages nommés plutôt qu'un NetworkObject par objet.
8. Cadeau promis avec « suivez-moi » par un client : donné tout de suite, pas au siège.
9. Recette enseignée à un client : reste chez le client (personnage).

## Nouvelles questions (lots mp_visuel et mp_ancres, 18 déc., défaut appliqué)

1. Sac de mort d'un autre joueur : visible, pas ramassable, sans étiquette de nom.
2. Collisions entre joueurs : capsule pleine.
3. Toasts de raid chez le client : mêmes rayons que chez l'hôte ; éclairs tirés autour d'un joueur au hasard ; bulles envoyées aux clients à moins de 50 m du PNJ.
4. Créatures de décor non chassables par un client (en attendant le canal de requêtes).
5. La faune de l'hôte ignore la furtivité d'un client ; le campement d'un client n'est ni sauvé ni montré ; l'hameçon perdu d'une ancienne sauvegarde revient au joueur de l'hôte.

## Décidé le 2026-12-18

- **Personnage féminin (F7 203911)** : variante « Femme » du corps GanzSe sur le même squelette (formes aussi sur les vêtements du créateur) ; 2 coiffures longues (lâchés, tresse ou queue de cheval) ; les PNJ à prénom féminin la prennent ; l'IA reçoit « une femme / un homme » ; pas de barbe pour Femme ; même taille. Lot perso_femme en préparation.

- (2026-12-18) NavMesh : tous les hameaux, plus les sentiers et lisières, plus le monde par tuiles (pas la faune pour l'instant) ; recuisson auto en éditeur et obstacles découpés en jeu (lot navmesh_monde).
- (2026-12-18) Manette Xbox : stick gauche déplacement, stick droit vue, A sauter, B action (E), Start carte, Back menu ; croix = un panneau par direction (haut inventaire, droite fabrication, bas quêtes, gauche carnet de faune) ; aussi combat (RT/LT), sprint (clic stick gauche), accroupi / observer / zoom, menus et dialogues à la manette (lot manette_xbox).

- **Chantiers monde lancés** (après-midi) : fusion des 3 hameaux, ruines à taille humaine, 5–8 habitants par hameau, exploration (4 pistes) — tous.
- **Ruines** : ajouter des ruines sauvages inhabitées (buts d'exploration et de trésor).
- **Commits** : l'utilisateur teste, puis commits par thème.
- **Après « suivez-moi »** : le dialogue se rouvre tout seul à l'arrivée.
- **« ! » de menace** : oui — nouveau type de quête « abattre » (HUNT) : un garde ou un chasseur demande d'abattre la bête qui rôde, preuve à rapporter.
- **Début guidé** : aucun « ! » des autres PNJ tant qu'il n'est pas fini.
- **Bouton de l'objectif** : « Suivre ».
- **Délais des « ! »** : sauvegardés côté monde.

- Guide du naturaliste et carnet de faune fusionnés en un seul objet « Carnet du naturaliste » (K + N), donné au départ (lot f7_carnet_18).
- Exploration : les 4 pistes retenues — découvertes à trouver, indices plutôt que flèche, carte à compléter (brouillard), traces et pistes de bêtes.
- PNJ à mission : « ! » discret + interpellation en bulle, 1-2 par hameau (lot en préparation).
- Échelle : réduire les ruines trop grandes (Temple, Labyrinthe, Obélisque) à une échelle humaine ; personnages inchangés (1,86 m).
- Le Perche, la Grange et l'Obélisque deviennent un seul village à trois quartiers.
- 5 à 8 habitants par hameau.

## Décidé le 2026-12-17

- Alerte de jour : tout le hameau (non-combattants à 80 m) rentre se cacher.
- Rachat des nouveaux métiers : charretier bois et peaux ; palefrenier, bouvier, éleveur vivres ; armurier peaux, bois, trophées ; épicier vivres et herbes.
- Forge : la peau sur cadre reste derrière le mur du fond.
- Tente : le couchage visé passe avant la nuit d'auberge (non consommée) ; herbe dégagée à l'exécution.
- Guet de jour : garde à 300 m max de la tour ; pendant l'orage il reste en haut.
- Alerte de jour : bulle, défenseurs, ET cri d'alarme + les autres rentrent se cacher chez eux (ou fuient si pas de maison et bête à 30 m) — posé, à tester.
- Forge : pare-vent côté enclume ; les peaux bloquent le passage.
- Rôle inconnu avec boutique : rachète tout (marchand général).
- Toits de chaume : « on voit le dessous » en jeu → faces du dessus inversées dans les exports (corrigé à la source, réexports en cours).

- Forge : ajouter des peaux tendues au modèle Blender, qui onduleront au vent.
- Gardes : de jour, ils montent à tour de rôle faire le guet aux tours des hameaux.
- Rachat : les boutiques à catalogue filtrent aussi selon le métier (seuls marchands généraux et intendants rachètent tout).
- « Alien Trader » : retiré (actuel).
- Durée du jour : de 6 h à 18 h en 60 min réelles (0,2 min/s), la nuit en 20 min réelles (0,6 min/s) ; faim, soif et fatigue gardent leur rythme réel actuel (agent lancé).
- Raid : un garde de nuit veille au feu de chaque hameau (relève à minuit) et donne l'alerte.
- Tricératops et ankylosaure : pas allégés (secousse 0,4 et 0,3, rayon réduit).
- Cuisson depuis l'inventaire : deux boutons, « Cuire 1 » et « Cuire tout ».
- Trésor : le joueur le garde (actuel).
- Paniers : seulement le contenu du sac (actuel).
- Bête tuée : son chargement tombe en un seul sac permanent, comme le sac de mort.
- Tente : les 2 couchages sont ouverts aux PNJ (premier arrivé).
- Vent : ondulation aussi pour les portes en peau des huttes, les peaux du séchoir et de la forge, et la toile de la tente.
- FPS : le couteau, la lance et toutes les armes suivent le bras pendant l'attaque, comme les outils (agent lancé).

## Décidé le 2026-12-16 (réponses reçues)
- **Soir, 3e série** : bête de bât ×1,8 ; **inventaire propre de la bête** (déposer/reprendre, laisser à l'enclos) ; désarçonné **sur blessure grave seulement**, **trot ≈ 4 m/s** ; **outil emprunté utilisable** (clic = balayer, faucher…) ; emprunt/vol tel quel (80/100 m, −6) ; geste du dos : **importer Sword_Enter/Exit d'UAL** ; boutique de la mentore au dialogue suivant ; **pioche fabriquée moins chère** ; **extinction au lever du jour** (un habitant, une à une ; secours 1 h après l'aube) ; **lanterne toujours en main** (PNJ à l'arrêt) ; **outils laissés au sol** pendant un saut de temps.
- **Matin, 2e série** : joueur = geste de sortie/rangement des armes et outils **et** prendre/reposer les outils posés ; lanternes allumées dès le retour ; lanternes et torches des PNJ accrochées près de la porte (prises au crépuscule, raccrochées à l'aube) ; bête achetée = +40 kg, **bât chargé visible et monture** ; fusil des anciennes saves **non remboursé** ; assets du fusil gardés ; **canne sur la touche 4** ; bois des sauts **issu des billes livrées** ; hameau d'arrivée **Poste de garde** ; outil interrompu **posé au sol** puis repris ; portes NavMesh qui s'ouvrent : **plus tard** ; abris d'orage par **marqueur posé par menu**.
- Recettes : option (b), artisans pour les postes. Guetteur : posté en haut. Assise : « [E] » à la main. Départ du soir : 17 h 30.
- Packs de props **versionnés dans Git**, dont RPG MEDIEVAL PROPS (dossier URP seulement, HDRP exclu) ; **`Assets/Models/Props/` versionné** aussi. Pack VFX : l'utilisateur l'importe.
- NavMesh : pilote sur un hameau, **type d'agent « PNJ » dédié** (portes et coffres = vrais obstacles). Météo systémique lancée (ADR 0004).
- Bûcheronnage : le joueur abat, débite et porte ; repousse en 11 jours ; fougères arborescentes abattables ; bêtes sous un arbre ×3 sans réputation ; **abattage abstrait pendant un saut de temps (souches visibles au retour)** ; **recette de la hache** en plus de l'achat.
- Météo : année de 60 jours ; jour 1 beau ou nuageux ; sensations seules (pas de thermomètre) ; froid sans dégâts ; **gourde remplie par une action** (pas automatique) ; **PNJ s'abritent sur place pendant l'orage** (auvent, arbre) puis reprennent.
- Enclos : état sauvegardé ; **palefrenier garanti** dans tout hameau avec enclos ; **achat d'une bête au gardien** en plus des naissances ; réputation bétail **plus sévère** (−8 blessée, −25 abattue, −10 auprès du gardien).
- BUG-20261215-222221 : l'utilisateur ne s'en souvient plus → classé non reproductible.
- Mentore : **pas de boutique pendant le début guidé**, boutique ensuite. Hameau d'arrivée **fixe**.
- **Fusil retiré du jeu** (arc et lance seulement). Flèche à pointe de silex + carquois de cuir au dos : à commander (MODEL_REQUESTS).
- Crédits : Claude cherche les URL Sketchfab des dinosaures Made_Rex.
- PNJ méfiant : n'invite plus. **Éclairage du soir : plus d'allumage de secours à 20 h ; un habitant allume le feu puis les lanternes une à une.**
- Guetteur : **animation de guet dédiée** (il monte et regarde au loin). Corvées : **importer des clips UAL** de balayage/ratissage + **ressource « fourrage »** (foin récolté, mangé par les bêtes).
- Prix d'apprentissage des recettes **plus cher** : 10 cr (feu), 15 (séchoir), 25 (forge), gratuit pour « un des nôtres ».
- Forge : **enclume primitive retirée** du modèle. **Outils de métier en main** (marteau du forgeron, etc.).
