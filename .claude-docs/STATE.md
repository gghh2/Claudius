# STATE — Claudius

> Où en est le projet **maintenant**. **Réécrit** (jamais allongé) en fin de session,
> < 60 lignes. Le récit va dans `journal/`, le livré dans `FEATURES.md`, les tâches
> dans `BACKLOG.md`.

**Dernière mise à jour :** 2026-12-12

## Statut

- Compile sous **Unity 6.3 LTS (6000.3.8f1)**. Build Windows fonctionnel.
- **Outillage** : MCP Unity (HTTP `127.0.0.1:8080`, à démarrer depuis
  Window > MCP For Unity) et MCP Blender (Blender 5.2, add-on Blender Lab) déclarés
  dans `.mcp.json`.
- **Dialogue IA** en architecture B2 (chat / analyse de quête séparés), backends
  OpenAI / Ollama / mock, mémoire par PNJ *dans la session*.
- **Monde peuplé par l'IA** au lancement (`WorldNPCPopulator` → 1-3 PNJ par zone,
  `ShopCatalogGenerator` → catalogues), persisté en save/load. Shop ouvert par un
  appel d'analyse dédié (archi C).
- **Économie** : `PlayerWallet` + barème `QuestRewardScale`, crédits au turn-in.
- **Navette pilotable** (`ShuttlePilot`, juin) : 6DoF + mode atmosphérique avec
  portance. Pas de journal de session pour ce travail (voir `git log`).

## En cours

- **Dinosaures** *(démarré 2026-12-12)* : premier modèle = un vélociraptor (GLB
  riggé → Blender : 4 animations Idle/Walk/Run/Attack → FBX dans
  `Assets/Models/Dinosaurs/Velociraptor/`, source dans `ArtSource/`). 11 sons
  ElevenLabs dans `Assets/Sounds/Dinosaurs/Velociraptor/`. Comportement décidé :
  **décoratif pour l'instant** (se promène, crie ; aucun dégât, pas de points de
  vie). Reste : import Unity (rig Generic), prefab, Animator, script de créature.
- **Nettoyage SOLID/DRY (2026-12-12)** : ~1 600 lignes de code mort retirées,
  compile sans erreur, **non commité, à tester en jeu**. Restes et trouvailles
  (menu principal en double, reset « nouvelle partie ») → BACKLOG, section audit.
- **Travail non commité** dans l'arbre : scène `Game.unity`, terrain (`WorldGame.asset`
  + 8 `TerrainData_*` nouveaux), asset store `IgniteCoders` (water shader),
  `ShuttlePilot.cs.meta`, réglages projet (Audio, Dynamics, Tags, URP), suppression
  de `rock_Stone.prefab`. Origine à confirmer avec l'utilisateur avant commit.

## Points d'attention

- **Console** : `AmbiguousMatchException` non identifiée ; `Readme.asset` du pack
  IgniteCoders illisible (sans gravité).
- **Sécurité** : clé OpenAI compilée dans le build — bloquant avant distribution.
- **Polish graphique** : matériaux magenta (shaders non-URP), feuillage saturé,
  `OrthographicFogAdapter` mal calibré, lightmap 1024² trop grossière.
- Petits modèles locaux (qwen2.5:7b) : charabia / mots étrangers occasionnels.
- **Cold-start Ollama** : après 5 min d'inactivité Ollama décharge le modèle ; le
  rechargement prend ~50-70 s → aucun PNJ visible pendant ce temps au lancement
  (constaté 2026-12-12 : warmup 51 s, 1re zone 69 s, puis 31 PNJ en ~20 s).
  Toast « Les habitants de la planète arrivent... » ajouté (non commité, à tester).
- Dette listée au BACKLOG : composants de test en scène, emojis TMP en carrés,
  double tag `Player`.

## Prochaines étapes

1. T-rex : modèle → rig Blender → FBX → prefab Unity + comportement (IA de créature).
2. Au choix ensuite : LLM embarqué (LLMUnity + GGUF, `SPEC_LLM_local.md`), mémoire
   cross-session des PNJ, HUD crédits (`PlayerWallet.OnCreditsChanged`).
3. Décider du sort de DynamicAssets (génération 3D Meshy/CSM) : reprendre ou geler.
