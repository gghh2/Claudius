# STATE — Claudius

> Où en est le projet **maintenant**. **Réécrit** (jamais allongé) en fin de session,
> < 60 lignes. Le récit va dans `journal/`, le livré dans `FEATURES.md`, les tâches
> dans `BACKLOG.md`.

**Dernière mise à jour :** 2026-12-14 (soir)

## Statut

- Compile sous **Unity 6.3 LTS (6000.3.8f1)**, console à 0 erreur. Input Manager legacy
  uniquement (ne jamais réactiver les nouveaux backends).
- **Cap du jeu (ADR 0001)** : survie, chasse et temps qui passe. Univers space opera
  (colons sur une planète à dinosaures) **sans technologie visible**. Direction artistique
  réaliste ; cibles visuelles dans `reference/concepts/`.
- **Monde** : 10 hameaux, 29 PNJ, sentiers habillés et vignettes « histoires »
  (`PathVignettes.asset`), faune réelle. Inventaire des assets : `reference/ASSET_INVENTORY.md`.
- **PNJ systémiques (ADR 0002, posés le 14 déc., à tester)** : réserves de hameau (vivres,
  bois, peaux, herbes) remplies par les corvées, besoins des PNJ et repas au feu, ravitaillement
  au Marché, journal du jour et faits qui circulent, dialogue qui connaît le vécu, quêtes nées
  des vrais manques, boutiques à stock réel et onglet « Vendre », chasseurs simulés.
  Overlay debug sur **Tab**. Consoles : `hameaux`, `besoins`, `boutique`, `chasse`.

## En cours — gros lot NON COMMITÉ (13-14 déc.), à tester puis commiter par thème

- **À tester en jeu** : correctifs F7 de `BUGS.md` (« Corrigés, à valider en jeu »),
  vignettes des sentiers, conversion des matériaux URP, lots PNJ 1 à 5, overlay Tab.
- **En pose** : lot 4c (production d'herbes de l'herboristerie, plafond des herbes en rayon).
- Board des vignettes : artefact « Vignettes des sentiers » (claude.ai, privé).

## Points d'attention

- **Sécurité** : clé OpenAI compilée dans le build — bloquant avant distribution.
- **Ollama** : `OLLAMA_KEEP_ALIVE=-1` ; cache de population de dev dans `Library/ClaudiusDev/`.
  Le 7B local n'exploite qu'une partie du contexte « vécu » ; à comparer avec gpt-4o-mini.
- **Déplacements** : beaucoup de trajets PNJ échouent (sortie de bâtiments, rive, départs de
  chasse). NavMesh à essayer sur un hameau (décidé : après le chantier PNJ).
- **Dette** : BoxCollider à échelle négative ; abris en tôle hors ton ; catalogues IA avec
  noms franglais ou sci-fi ; icônes manquantes (I30 à I32).
- **Outils docs** : sons dans `reference/SOUND_REQUESTS.md`, images dans `reference/IMAGE_REQUESTS.md`.

## Prochaines étapes

1. L'utilisateur teste (Tab + consoles), puis commits thématiques.
2. À décider par l'utilisateur : arrivées et départs de colons selon la prospérité (idée Kingdoms).
3. Lot 3b partie LLM : conversations entre PNJ à portée de voix, en bulles.
4. NavMesh sur un hameau (ADR), puis chasse vivante devant le joueur.
5. Passe décor des hameaux d'après C01 / C02 ; troisième passe des vignettes si validée.
