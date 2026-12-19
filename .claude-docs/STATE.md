# STATE — Claudius

> Où en est le projet **maintenant**. **Réécrit** (jamais allongé) en fin de session,
> < 60 lignes. Le récit va dans `journal/`, le livré dans `FEATURES.md`, les tâches
> dans `BACKLOG.md`.

**Dernière mise à jour :** 2026-12-18 (après-midi)

## Statut

- Compile sous **Unity 6.3 LTS (6000.3.8f1)**, console à 0 erreur. Input Manager legacy + manette Xbox (`GameInput`).
  ⚠️ L'actualisation automatique d'Unity est **désactivée** : après un `.cs` posé, `AssetDatabase.Refresh` (Ctrl+R).
- Cap (ADR 0001) : survie, chasse, temps qui passe, réaliste. PNJ systémiques (ADR 0002). NavMesh du monde (ADR 0006).
- **Multijoueur coop (ADR 0003) : lancé.** Paquets NGO 2.14.0, Multiplayer Services 2.5.1, Multiplayer Play Mode
  2.0.2 installés ; projet lié à Unity Cloud, Lobby + Relay + Authentication activés.
- Commits : 12 commits par thème le 19 déc. (62e1ac4 → 7d69e30), poussés sur origin/main. Hors dépôt : terrain, NavMesh cuit,
  GanzSe Claudius (96 Mo), _TerrainAutoUpgrade, pack GabrielAguiar. Build 0.1.0 zippé : E:\Claudius_Releases.
- Disque **F: presque plein** (~3,7 Go libres le 18 déc.) : surveiller avant une cuisson du NavMesh du monde entier.

## Posé, à tester par l'utilisateur (16–18 déc.)

- **NavMesh** : 22 blocs de hameaux cuits ; sentiers/lisières et monde entier à lancer (Tools/Claudius/World/Monde).
- **Panneaux** à taille unique ; **manette** (commandes, menus, cadre de sélection, touches affichées selon l'appareil).
- **PNJ** : bûcheron (arbre le plus proche, réservation lointaine libérée), métiers atteignables, pêche au bord de
  l'eau, cueillette, outil rangé sur soi, points d'eau des rives replacés.
- **Quêtes** : FETCH vers une zone inconnue → zone mentionnée ou la plus proche.
- Plus ancien, aussi à tester : réputation, menace, pêche, début guidé, sièges, sang à l'écran, objets dans le dos.
  Détail : BUGS.md « Corrigés (à valider) » et FEATURES.md.

## En cours (agents, vague 1 du multi)

- `mp_registry` : `PlayerRegistry` (Local / All / Nearest) remplace les recherches du joueur.
- `mp_pause` : `GamePause` seul à écrire `Time.timeScale`.
- `mp_save` : sauvegarde monde / personnages + indicateur « Multijoueur » dans Sauvegarder / Charger.
- `mp_session` : session (Relay + Lobby, ou LAN), lobby dans le menu principal, avatars marionnettes (étape 1).

## Points d'attention

- **Sécurité** : clé OpenAI compilée dans le build. Bloquant avant distribution.
- **Crédits** : écran Crédits obligatoire (CC-BY) ; canne CC-BY-NC à remplacer avant une sortie payante.
- **Stabilité** : jamais `SubmitRenderRequest` / `PreviewRenderUtility` via MCP ; jamais de `.cs` pendant un Play.
- **MCP execute_code** : CodeDom cassé (ligne de commande trop longue) → `compiler: "roslyn"`
  (`Editor/Tools/McpRoslynLoader.cs`).
- Terrain (~170 Mo) et données NavMesh non commités (décision à prendre après mesure).

## Prochaines étapes

1. L'utilisateur teste ce qui est posé, puis commits par thème (dossiers non suivis à penser).
2. Poser la vague 1 du multi (fusion 3 voies), test à 2 joueurs (Multiplayer Play Mode), puis vague 2 :
   composants joueur sans `static Instance`, commandes de monde, monde synchronisé (étapes 2–3 de l'étude).
3. QUESTIONS.md : défauts appliqués à valider (manette, NavMesh, multi, outil_dos).
4. Assets à générer : sons, icônes, modèles (listes dans `reference/`).
