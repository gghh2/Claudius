# SPEC — Réputation auprès des hameaux

> Spec de conception, 2026-12-14. Rien n'est codé. Approuvé sur le principe par l'utilisateur.
> S'appuie sur le chantier PNJ systémiques (ADR 0002) : réserves, faits, boutiques, ateliers.

## 1. Intention

Chaque hameau se souvient de ce que le voyageur a fait **pour lui** ou **contre lui**. On ne
« farme » pas une barre : on gagne sa place en comblant de **vrais manques**, et ce qu'on a fait
se raconte de hameau en hameau. L'effet doit se sentir dans les prix, dans l'accueil et dans
les ateliers, jamais sous forme de jauge à l'écran (la jauge n'existe que dans l'overlay Tab).

## 2. Modèle : hameau d'abord, PNJ ensuite

- **Score de hameau** `rep[zoneId]`, un `float` dans **[-100, +100]**, départ à **0** (« inconnu »).
  C'est lui qui pilote les prix, les dons et les ateliers. Nouvelle classe statique
  `HamletReputation` (même style que `HamletStores` : registre par `zoneId`, événement `Changed`).
- **Mémoire de PNJ**, sans score : le PNJ qui a **vécu** l'acte (donneur de quête, marchand payé,
  victime d'une grossièreté) en garde la trace dans `NPCMemoryStore.AddFact` (« le voyageur m'a
  rapporté six bottes de bois quand on n'en avait plus »). Ça nourrit son dialogue à lui.
- **Biais personnel** léger : `bias[npcName]` dans [-20, +20], seulement pour les actes **directs**
  (cadeau à ce PNJ, insulte à ce PNJ). Accueil perçu = `rep[hameau] + bias[pnj]`. Les prix et les
  ateliers n'utilisent **que** le score de hameau (lisible, pas de cas par cas).

Paliers (servent à tout le reste) :

| Palier | Score | Libellé (overlay, prompt) |
|---|---|---|
| Méfiant | < -40 | « on se méfie du voyageur » |
| Froid | -40 à -10 | « on le connaît mal » |
| Neutre | -10 à +15 | (rien n'est dit) |
| Apprécié | +15 à +45 | « il a aidé le hameau » |
| Des nôtres | > +45 | « on le compte parmi les siens » |

## 3. Ce qui fait monter / baisser

Toujours **pondéré par le besoin réel** : `gain = base × urgence`, où `urgence` vient du niveau
de la réserve touchée **avant** l'apport (`HamletStores.Level01`) : ×2 si < 0,2 (manque), ×1 si
< 0,4 (bas), ×0,3 au-delà, **×0** si la réserve est pleine. Combler un manque paie, inonder ne paie pas.

| Source | Accroche existante | Base |
|---|---|---|
| Quête rendue (FETCH / DELIVERY d'un bien de réserve) | `QuestStoreCredit.OnQuestCompleted` (on connaît `res` et le hameau crédité) | +6 × urgence |
| Autre quête rendue (TALK, EXPLORE, OBSERVE…) | `QuestJournal.QuestCompleted`, hameau du donneur | +4 fixe |
| Vente au marchand d'un bien qui manque | onglet « Vendre » de `ShopStock` → `HamletStores.Add` | +1 par unité × urgence, plafond +5 / jour / hameau |
| Don de nourriture / bien au hameau (nouvelle action « Donner ») | `HamletStores.Add` source « don du voyageur » | +2 par unité × urgence, plafond +8 / jour |
| Aide à la veillée, combat aux côtés des PNJ | (plus tard) événement à créer | +3 à +8 |
| Grossièreté envers un PNJ | appel d'**analyse** B2 (voir §6) | -4 hameau, -8 biais du PNJ |
| Vol (si un jour le vol existe) | aucune accroche aujourd'hui | -15, -25 si vu |
| Recevoir un don de vivres (`NPCFoodGift`) | quand le hameau est bas | 0 (pas de perte : l'hospitalité est normale) |

**Ragots (propagation)** : un acte notable (|Δ| ≥ 4) crée un `NPCFact` de nouveau type
`NPCFactKind.Deed` (zoneId = hameau concerné, subject = `"voyageur:+"` ou `"voyageur:-"`,
text = « le voyageur a ramené du bois à « La Grange » »). `NPCFactExchange` le fait voyager tel
quel. Quand un PNJ d'un **autre** hameau apprend un `Deed` pour la première fois, son hameau gagne
**25 % du Δ d'origine, divisé par (hops)**, une seule fois par acte et par hameau (clé = id de l'acte).
Le marchand ambulant (`MerchantTrade.RoadNewsLines`) le colporte aussi : c'est lui qui fait la
réputation « régionale ».

## 4. Effets

1. **Prix** (`ShopPricing`) : facteur `Standing(rep)` multiplié **après** `Scarcity`.
   Achat : ×1,15 (Méfiant), ×1,05 (Froid), ×1 (Neutre), ×0,95 (Apprécié), ×0,90 (Des nôtres).
   Vente : symétrique (le marchand paie 0,85 à 1,10). Bornes serrées pour ne pas écraser la rareté.
2. **Dons** (`NPCFoodGift`) : seuil `MinFoodLevel` 0,3 → 0,2 si Apprécié, 0,1 si Des nôtres ;
   Méfiant : aucun don (« va voir au marché »). Des nôtres : un don possible par jour **et par PNJ**
   au lieu d'un par PNJ et par jour avec réserve haute (inchangé), plus un repas offert au feu.
3. **Ateliers** (`CraftStations`) : la Forge exige le forgeron ; s'il est **Froid ou pire**, il refuse
   (raison : « Le forgeron ne travaille pas pour un inconnu dont on dit du mal »). Le séchoir
   (`HideRack`) d'un hameau Méfiant est refusé. Neutre : accès normal. Des nôtres : frais
   `storeFeeUnits` et crédits de forge réduits de moitié.
4. **Ce que disent les PNJ** : nouveau créneau `SlotRep` dans `NPCLifeContext` (prioritaire après
   `SlotState`), **une seule ligne courte** : le libellé du palier + au plus **un** fait `Deed`
   (le plus frais). Ex. : « On dit ici que le voyageur a aidé « La Grange » à passer l'hiver. »
   Neutre et sans fait → rien n'est ajouté.
5. **Accueil** : le palier perçu (hameau + biais) choisit la consigne de ton déjà passée au chat :
   Méfiant = bref, réticent, ne propose rien ; Des nôtres = chaleureux, tutoie, appelle par un surnom.
   Le chat B2 reste pur roleplay ; c'est l'**analyse** qui lit aussi le palier pour proposer
   (ou non) des quêtes plus importantes (« Des nôtres » débloque les DELIVERY entre hameaux).

## 5. Déclin

- Vers 0, **lentement** : -1 % de l'écart par jour de jeu sans contact (pas de passage dans le
  hameau, aucune action). Un hameau « Des nôtres » (+60) redescend à ~+45 en un mois de jeu.
- Le négatif décline **deux fois plus lentement** (on oublie mal une offense).
- Les biais personnels déclinent à -3 %/jour. Les faits `Deed` suivent la règle d'âge et de
  `MaxHops` de `NPCFactBook` (rien de nouveau).
- Tick : au changement de jour de `GameClock` (pas de coût par frame).

## 6. Grossièreté : comment la détecter

Pas d'analyse de texte côté C#. L'appel d'**analyse** B2 (celui qui produit déjà `[QUEST:...]` et
`[GIVE:...]`) gagne un jeton optionnel `[MOOD:offense]` quand le joueur insulte, menace ou méprise.
Garde-fous : au plus **un** malus par PNJ et par conversation ; ignoré si le joueur s'excuse dans
la réplique suivante (`[MOOD:apology]` annule le biais, pas le malus de hameau). À tester sur
Ollama 7B **et** gpt-4o-mini : risque de faux positifs (humour, roleplay sombre).

## 7. Sauvegarde

Nouveau champ `reputationData` dans `SaveData` (`SaveGameManager`), à côté de `hamletStoresData` :

```
ReputationSaveData { List<HamletRepEntry> hamlets;   // zoneId, score, lastContactDay
                     List<NpcBiasEntry>  bias;      // npcName, value
                     List<string> propagatedDeeds;  // "deedId|zoneId" déjà crédités
                     List<DailyCapEntry> caps; }    // zoneId, day, soldGain, giftGain
```

Absent d'une vieille sauvegarde → tout à 0. Les faits `Deed` passent déjà par `NPCLifeSaveData`.

## 8. Debug

- **Overlay Tab** (`NPCDebugOverlay`) : une colonne « Rép. » par hameau : `+23 Apprécié (↓0,2/j)`,
  et dans la fiche PNJ : `biais -8, perçu +15`. Les 3 derniers Δ avec leur source.
- **Console** (`DevConsole`) : `reputation` (tableau des hameaux), `reputation <hameau> <valeur>`
  (fixe), `reputation +<n> <hameau>` (ajoute, propage comme un vrai acte), `reputation reset`,
  `reputation log` (historique de la session). Logs `[Rep]` sous `DebugSystem.NPC`.

## 9. Risques

- **Grind** : vendre 50 peaux à la chaîne. Parades : urgence ×0 quand la réserve est pleine,
  plafonds journaliers par hameau, et c'est la **réserve** qui se remplit, donc le manque disparaît.
- **Boucle achat/revente** : acheter à un hameau, vendre à l'autre pour la réputation. La vente ne
  rapporte que si la réserve du **vendeur** manque ; le prix ×0,90 / ×1,10 reste sous l'écart de rareté.
- **Croissance du prompt** : `NPCLifeContext.MaxTokens = 90` déjà serré. La réputation prend
  **une ligne** (≤ 25 tokens) dans le budget existant, pas en plus ; elle saute si le budget manque.
  Jamais de liste d'actes, jamais de chiffre dans le prompt.
- **Faux positifs d'offense** (LLM 7B) : voir §6 ; option de désactiver le malus dans les réglages.
- **Incohérence perçue** : un PNJ qui ignore un acte « connu » du hameau. Acceptable : le score est
  collectif, les détails n'existent que chez ceux qui l'ont vécu ou entendu.

## 10. Découpage en lots

| Lot | Contenu | Taille |
|---|---|---|
| R1 | `HamletReputation` (score, paliers, déclin journalier), sauvegarde, console, colonne Tab | petit |
| R2 | Sources : quêtes (`QuestStoreCredit`), ventes, action « Donner au hameau », plafonds | moyen |
| R3 | Effets économiques : `ShopPricing.Standing`, seuils de `NPCFoodGift`, refus Forge / séchoir | petit |
| R4 | Dialogue : créneau `SlotRep` dans `NPCLifeContext`, ton d'accueil, lecture par l'analyse | moyen |
| R5 | Ragots : `NPCFactKind.Deed`, crédit partiel à l'apprentissage, colportage du marchand | moyen |
| R6 | `[MOOD:offense]` dans l'analyse B2, biais par PNJ, tests Ollama vs gpt-4o-mini | moyen, risqué |
| R7 | (plus tard) veillée, combat aux côtés des PNJ, vol | dépend de ces features |

R1 à R3 suffisent pour un premier test en jeu (sans LLM). R4 et R5 donnent l'essentiel du ressenti.

## 11. Questions pour l'utilisateur

1. **Visibilité** : aucune jauge à l'écran (seulement ce que disent les PNJ et les prix), ou une
   mention discrète dans le journal (« On vous apprécie à La Grange ») ?
2. **Grossièreté** : la pénaliser (R6), ou laisser le joueur libre de son ton sans conséquence ?
3. **Refus d'atelier** : un forgeron qui refuse est-il acceptable, ou seulement plus cher ?
4. **Le Marché** compte-t-il comme un hameau à part (score propre) ou comme la moyenne de tous ?
5. **Vol** : prévu un jour ? Sinon on retire la ligne et on garde la place dans l'enum.
6. **Réputation globale** : faut-il un titre régional (« le voyageur de La Grange ») quand plusieurs
   hameaux sont « Des nôtres », ou rester strictement par hameau ?
7. **Lien avec l'idée Kingdoms** (arrivées et départs de colons) : la réputation doit-elle peser
   sur l'arrivée de colons ? À trancher avec cette décision-là.

## Décisions de l'utilisateur (2026-12-15)

1. Visibilité : **jauge visible** par hameau.
2. Grossièreté : **aucune pénalité**. On retire le lot R6 et le jeton `[MOOD:offense]`.
3. Ateliers : **jamais de refus**, l'atelier est seulement plus cher quand la réputation est basse.
4. Marché : **moyenne de tous les hameaux**, pas de score propre.
5. Vol : **pas pour l'instant**. On garde seulement la place dans l'enum.
6. **Strictement par hameau**, pas de titre régional.
7. **Pas d'arrivées ni de départs de colons** : l'idée Kingdoms est abandonnée.
