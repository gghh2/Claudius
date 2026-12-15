# STATE — Claudius

> Où en est le projet **maintenant**. **Réécrit** (jamais allongé) en fin de session,
> < 60 lignes. Le récit va dans `journal/`, le livré dans `FEATURES.md`, les tâches
> dans `BACKLOG.md`.

**Dernière mise à jour :** 2026-12-15 (soir)

## Statut

- Compile sous **Unity 6.3 LTS (6000.3.8f1)**, console à 0 erreur. Input Manager legacy.
  ⚠️ L'actualisation automatique d'Unity est **désactivée** dans cet éditeur : après un `.cs`
  posé, `AssetDatabase.Refresh` (ou Ctrl+R) à la main.
- Cap (ADR 0001) : survie, chasse, temps qui passe, réaliste. PNJ systémiques (ADR 0002).
- Dernier commit : a37800a (14 déc.), **non poussé**. **Tout le travail des 14 et 15 déc. est
  posé mais NON COMMITÉ** : à commiter par thème après le test de l'utilisateur.

## Posé le 15 déc., testé en Play par les agents, à tester par l'utilisateur

- **Specs réalisées** : réputation (R1–R5) ; menace M1–M4 + réglages (raid en direct,
  riposte ≤ 1 bête, ours chassé au loin, rôde 20–40 s, chasseurs blessés exclus) ; **pêche**
  (ligne, foëne, 5 espèces, stocks, pêcheurs PNJ, ponton du Gué, canne CC-BY-NC) ; **début
  de partie guidé** (mentore Oriane, 8 étapes, seulement en nouvelle partie).
- **Rétameur = forgeron** (les forgerons comptent aussi). `Overview.unity` supprimée.
- **F7** : quête FETCH trop proche du donneur, observation volontaire (O maintenu, jumelles en
  vue subjective), page de lecture « papier », sièges partout (joueur + PNJ), actions des PNJ
  dans le dialogue (suivre, s'asseoir, donner sur stock réel). Tous dans « Corrigés (à valider) ».
- **Retour de dégâts** : éclaboussures de sang dans les coins (taches séchées pour faim/soif).
- **Pêcheur du ponton** : nouveau venu (Zoltan Okafor dans save_2) ; accès PNJ par la rampe,
  ponton déplacé de 8 m (Game.unity sauvé 17:02, copie dans `Library/ClaudiusDev/SceneBackups/`).
- **Objets dans le dos** + modèles lance (CC0), arc et flèche (CC-BY), hotte (CC0, cosmétique).
- **Docs** : `reference/MODEL_REQUESTS.md` (menu Tools/Claudius/Docs) ; crédits dans
  `ArtSource/IMPORTED_ASSETS_LICENCES.txt` ; sources Blender dans `ArtSource/`.
- Aussi posés avant (14–15 déc.) : craft, icônes v2–v5, boutique, bulles PNJ, dinosaures
  Made_Rex, édition des props, grange, menace M1–M2, palissades.

## Points d'attention

- **Sécurité** : clé OpenAI compilée dans le build. Bloquant avant distribution.
- **Crédits** : écran Crédits obligatoire (CC-BY) ; canne CC-BY-NC à remplacer avant une sortie
  payante.
- **Stabilité** : jamais de `SubmitRenderRequest` / `PreviewRenderUtility` via MCP ; jamais
  écrire un `.cs` pendant un Play ; attendre la fin de compilation avant Play.
- **Déplacements PNJ** : gué du sentier n°7 empierré (Game.unity sauvé 17:08), NavMesh d'un hameau à faire.
- Terrain (~170 Mo) non commité (décision : pas maintenant). Démo RockFREE et
  `_TerrainAutoUpgrade` supprimables ensemble si l'utilisateur veut.

## Prochaines étapes

1. L'utilisateur teste tout (liste ci-dessus), puis commits par thème (penser aux dossiers
   non suivis : Scripts/Fishing, Scripts/Quest/GuidedStart, Scripts/AI/Actions, Models/Weapons,
   Models/Props/Fishing, Prefabs/Props/Weapons, Resources/Player…).
2. Restes notés au BACKLOG : dos (armes qui traversent la hotte), poule cube, texte de
   boutique géant, mentore et boutique, PNJ qui promet des soins (7B).
3. Assets à générer : sons S24–S43 + brachio, icônes I60–I63 + sang ; modèles MODEL_REQUESTS.
4. Plus tard : but à long terme, météo et saisons, camp personnel, outil de palissade.
