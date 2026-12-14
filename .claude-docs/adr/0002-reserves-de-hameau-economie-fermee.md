# 0002. Réserves de hameau et économie fermée des PNJ

- **Statut :** Accepté (lots 1 à 5 posés le 2026-12-14, à valider en jeu par l'utilisateur)
- **Date :** 2026-12-14
- **Portée :** PNJ (routine, besoins, chasse), boutiques, quêtes, dialogue IA, sauvegarde

> Suite de l'ADR 0001. Spec de départ : `specs/SPEC_survie.md` §1.5, §1.6, §1.7 et §1.11.

## Contexte

Les PNJ jouaient une vie sans la vivre. Leurs corvées et la course au marché étaient des
animations, ils n'avaient pas de besoins, les boutiques avaient un stock infini et le dialogue
ignorait leur journée. L'utilisateur a demandé un monde « cohérent et systémique », avec trois
priorités : des activités qui produisent, des besoins pour les PNJ et un dialogue qui connaît leur
vécu.

L'analyse de Kingdoms (14 déc.) a confirmé l'écueil à éviter. Ses PNJ mangent sans rien prendre
dans un stock, donc aucune pénurie n'est possible et la simulation n'a pas d'enjeu.

## Décision

Une **réserve par hameau** (`HamletStores`, clé : la zone du hameau), seule source de vérité,
avec quatre ressources : vivres, bois, peaux, herbes. Toute entrée et toute sortie passent par
`Add` et `TryTake`, avec un motif texte (`source`), et déclenchent un seul événement, `Changed`.

- **Entrées :**
  - corvées (`ChoreYield`) ;
  - bois mort ramassé ;
  - cueillette quand les vivres sont bas ;
  - chasse simulée (`HamletHunts`) ;
  - quêtes rendues par le joueur (`QuestStoreCredit`) ;
  - ventes du joueur ;
  - marchands itinérants.
- **Sorties :**
  - repas des PNJ (1 portion = 2,5 repas) ;
  - feu du hameau ;
  - réassort des boutiques, au-dessus d'un plancher de 2 jours de repas ;
  - portion offerte au joueur ;
  - marchands itinérants.
- **Circulation :** les hameaux qui manquent vont chercher des vivres au Marché. Les marchands
  déplacent les excédents. Les nouvelles (faits) passent de PNJ en PNJ quand ils discutent.
- **Lecture :** le journal du jour, les faits et le contexte du prompt lisent ces données. Les
  quêtes proposées naissent des vrais manques.
- **Temps :** tout se compte en temps de jeu continu (jamais de différence d'heure du jour). Les
  sauts de temps sont rattrapés de façon abstraite, dans cet ordre : réserves (150), besoins (180),
  routine (200).
- Les PNJ ne meurent jamais (ADR 0001) : une réserve vide rend « affaibli ».

## Conséquences

- Les réglages sont regroupés dans des classes statiques : `ChoreYield`, `HamletTrade`,
  `NPCHuntConfig`, `ShopGoods` et `ShopPricing`.
- L'équilibre est mesuré par des sauts de 72 h : aucun repas sauté avec la population actuelle
  (29 PNJ). Un changement de population ou de production demande un nouveau bilan.
- Le dialogue dépend de la qualité du modèle. Le 7B local n'utilise qu'une partie du contexte.
- Reportés :
  - chasse vivante devant le joueur ;
  - conversation entre PNJ par LLM (point d'accroche : `NPCFactExchange.Exchanged`) ;
  - arrivées et départs de colons ;
  - NavMesh (beaucoup de trajets échouent encore).
