# Éditer les props à la main

Les petits décors des hameaux et des sentiers ne sont pas des objets de la scène. Ce sont des données,
dessinées en masse : potagers, carrés de légumes, séchoirs à peaux, champignons lumineux, palissades,
bâtons, pierres, fougères et saynètes des sentiers. On ne peut donc pas les cliquer dans la scène.
L'outil **Éditer les props** les rend éditables le temps d'une retouche.

Menu : **Tools > Claudius > Éditeur de props...** (Ctrl+Maj+E), ou **Window > Claudius > Éditeur de props**, ou le bouton « Éditeur de props » en haut de la Scene view (overlay)

## Retoucher une zone

1. **Choisir la zone.** Placer la vue de la scène sur l'endroit voulu, puis cliquer sur **Centre = vue**.
   On peut aussi choisir un hameau dans **Centrer sur**. Régler le **Rayon** : un cercle bleu le montre
   dans la vue.
2. **Choisir les jeux de props.** `HamletPropSet` contient le décor des hameaux, `PathProps` celui des
   sentiers et des saynètes. Décocher un jeu le laisse intact.
3. **Ouvrir la zone.** Les props de la zone deviennent de vrais objets sous `_EditProps`, dans une scène
   à part non sauvegardée. Game.unity n'est pas modifiée. Le cercle devient jaune.
4. **Retoucher avec les outils habituels.**
   - Déplacer, tourner, mettre à l'échelle.
   - Supprimer avec Suppr, dupliquer avec Ctrl+D.
   - **Ajouter un prop** : choisir le **Jeu cible**, puis cliquer sur un prefab de la palette. Il est posé
     au centre de la vue, au sol. On peut aussi glisser un prefab du projet dans la scène : il va dans le
     jeu cible.
   - **Poser la sélection au sol** recale la hauteur sur le terrain.
   - Le composant **Prop Edit Item** d'un objet permet de cocher **Solid** : le joueur ne le traverse plus.
5. **Valider ou Annuler.**
   - **Valider** écrit la zone dans le jeu de props. Seuls les jeux modifiés sont réécrits. Une copie de
     sauvegarde est faite avant l'écriture, et Ctrl+Z annule la validation.
   - **Annuler** ne change rien.

Tant qu'une zone est ouverte :
- le mode Play est refusé ;
- **ne pas sauvegarder avec Ctrl+S** : Unity proposerait d'enregistrer la scène d'édition.

## Ce que la retouche devient quand on relance un placeur

Une zone validée est **figée à la main**. Quand on relance **Dress Paths** ou
**Hameaux > Habillage - placer**, le placeur régénère tout le reste, mais pas cette zone : ses props
générés y sont retirés, et ceux de la retouche sont remis tels quels.

La liste **Zones figées à la main**, en bas de la fenêtre, montre toutes ces zones :
- **Voir** centre la vue sur la zone ;
- **Rendre au placeur** retire la retouche. La zone reste vide jusqu'au prochain lancement du placeur.

Un prop ajouté à un jeu qui n'était pas ouvert est conservé lui aussi, sans figer la zone.

## Copies de sauvegarde

Les copies sont dans `Library/ClaudiusDev/PropEditBackups/`. Elles portent le nom du jeu, la date et
l'heure, et les 10 dernières sont gardées par jeu. Pour revenir en arrière, fermer Unity et remplacer le
fichier `.asset` du jeu par une copie.

## Points d'attention

- **Bâtons ramassables.** Un bâton ramassé disparaît puis repousse au même endroit. Il est reconnu par sa
  position : un bâton déplacé à la main redevient ramassable, même s'il avait été ramassé dans une partie
  sauvegardée. Rien ne casse ; l'ancien état s'efface tout seul quand le bâton aurait repoussé.
- **Points de collecte** (branches, fibres, silex, herbes, résine). Ils sont posés à côté des props.
  Après une grosse retouche, relancer **Tools > Claudius > World > Monde > Points de cueillette > Placer (depuis les props)** pour les
  recaler. Les points qui n'ont pas bougé gardent leur état de partie.
- **Corvées et postes de travail.** Les carrés de légumes, séchoirs et tas de bois sont retrouvés au
  lancement du jeu, où qu'ils soient. Les déplacer change où les PNJ travaillent.
- **Placeur relancé pendant une zone ouverte.** Les retouches non validées de la zone sont perdues : il
  faut valider avant.
- **Grande zone.** Au-delà de 1500 props, l'outil demande confirmation. Sur un sentier, un rayon de 25 m
  représente déjà quelques centaines de props : herbes, fougères, pierres.
