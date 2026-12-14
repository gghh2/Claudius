# Plan de test en Play : P1 « Passer le temps »

Préparation : scène Game, `GlobalDebugManager` avec les flags NPC et Ecosystem (logs `[TimeSkip]`,
`[NPC] … apres le saut de temps`, `[Ecosystem] Saut de temps`), overlay de l'écosystème visible.
Après le Refresh, `read_console` doit afficher 0 erreur.

| # | Action | Attendu |
|---|---|---|
| 1 | Options > Contrôles | Lignes « Passer le temps : attendre / dormir — H » et « durée / valider » |
| 2 | En jeu à 14 h, H | Panneau ouvert, jeu en pause, « Fin : Jour N — 22:00 » pour 8 h ; flèches, molette et −/+ bornés de 1 à 24 h |
| 3 | « Jusqu'au soir » puis « Jusqu'à l'aube » | Durées exactes (jusqu'à 18:00 / 06:00) ; fin affichée correcte |
| 4 | Échap, puis H, puis H | Ferme ; rouvre ; referme. Aucun reste de pause (timeScale 1) |
| 5 | 14 h, Attendre 8 h, Entrée | Lapse de ~3,8 s : soleil qui se couche, ombres qui tournent, horloge qui défile, son plus bas ; fondu ; toast « Vous avez attendu 8 h… » ; horloge HUD à 22:00 |
| 5b | Pendant le #5, regarder le village et les animaux proches | **Personne ne bouge** : PNJ et animaux sur place, en idle (pas de marche sur place, pas de glissade) ; eau et particules animées à vitesse normale ; aucune fuite ni attaque déclenchée |
| 5c | Lapse lancé alors qu'un PNJ marche contre un mur ou une maison | Il s'arrête net, aucun passage à travers le mur |
| 6 | Juste après le #5, au village | Aucun PNJ sur un chemin. Les PNJ qui ont une maison sont rentrés (invisibles), les autres sont assis au cercle du feu, hameau allumé tout de suite (pas de fondu). Logs `[NPC] … Sheltered / Rest` |
| 7 | 22 h, « Jusqu'à l'aube » | À 06:00 : les PNJ sortent de chez eux ou sont à leur point de domicile, hameau rendu à la lumière du jour, l'agenda du nouveau jour est dans les logs |
| 8 | 06 h, attendre 4 h | À 10:00 : PNJ au travail ou au marché, aucun n'est enterré, en l'air ou dans l'eau |
| 8b | Même chose, puis faire le tour du village | Chaque PNJ a les pieds au sol (terrain, plancher, pavés), aucun dans un mur, un rocher, une caisse ou un autre PNJ ; écart ≤ 3 m de sa porte ou de son poste |
| 8c | Poser un PNJ en pente raide ou sur une tuile de terrain voisine (`teleport`), attendre 2 h | Toujours au sol (repli `Terrain.SampleHeight` si le rayon ne touche rien) |
| 8d | Log NPC activé, maison entourée de props | Éventuel avertissement « aucune place libre a 3 m » : le PNJ est alors posé au sol sur la cible, ni enterré ni en l'air |
| 9 | Dormir 8 h | Voile sombre pendant le lapse, « Vous dormez… », toast « Vous avez dormi 8 h » |
| 10 | Échap au milieu d'un lapse de 24 h | Arrêt à l'heure atteinte, fondu, rattrapage partiel (toast « (interrompu) ») ; pas de menu Pause ouvert |
| 11 | Près d'un territoire de lapins, attendre 24 h | Overlay de l'écosystème : jour du modèle +1, effectifs plausibles (pas d'effondrement ni d'explosion), animaux recréés autour du joueur à d'autres places ; carcasses récentes disparues ; empreintes effacées |
| 11b | Après le #11, faire le tour des animaux recréés | Tous au sol, hors de l'eau, aucun dans un rocher, un arbre ou un autre animal |
| 12 | Raptor à environ 45 m (`fauna` / `teleport`), H | Bouton grisé, « Impossible : un vélociraptor rôde à 45 m. » (distance réelle arrondie au mètre) ; même texte en toast si on valide quand même (Entrée) |
| 12b | Raptor posé à la main près d'un village, H depuis la place | Refus avec l'espèce et la distance : le joueur comprend pourquoi et où regarder |
| 13 | Se faire poursuivre, H | « Impossible : un vélociraptor vous traque, à N m. » |
| 14 | Dans l'eau (pieds mouillés), H | « Impossible dans l'eau. » |
| 15 | Pendant un lapse : F5, F9, I, J, M | Rien ne se passe |
| 16 | Après un saut : F5, puis F9 | Sauvegarde et rechargement normaux ; l'heure rechargée est celle d'après le saut |
| 17 | Marchand ambulant en route, attendre 3 h | Il est au village suivant, en halte (log `[Merchant] … fait halte`) |
| 18 | Console : `skip 2 instant` | Saut immédiat sans fondu, PNJ replacés ; `skip 5` : lapse complet sans contrôle de danger |
| 19 | 5 sauts de 24 h d'affilée | Pas d'erreur, pas de fuite (nombre d'animaux vivants ≤ 50), framerate normal après chaque saut |
| 20 | Retour au menu principal pendant un lapse (si possible) | timeScale à 1, son revenu au menu |
| 21 | Pendant le lapse : `Time.timeScale` (console ou inspecteur) | Toujours 1, jamais plus |

À noter dans BUGS.md (F7) : un PNJ ou un animal mal placé (enterré, en l'air, dans un mur), quelqu'un qui bouge pendant le lapse, un à-coup après le fondu.
