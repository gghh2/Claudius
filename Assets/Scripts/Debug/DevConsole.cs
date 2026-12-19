using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// Console développeur. Touche ² (backquote) pour ouvrir/fermer.
/// Auto-construite (Canvas + InputField + Output) si pas câblée.
/// Tape "help" pour voir les commandes disponibles.
/// </summary>
public class DevConsole : MonoBehaviour
{
    public static DevConsole Instance { get; private set; }

    [Tooltip("Touche principale d'ouverture.")]
    [SerializeField] KeyCode toggleKey = KeyCode.BackQuote;
    // F11, not F12: F12 toggles the master debug mode (GlobalDebugManager).
    // Renamed field so the F12 value serialized in Game.unity is dropped.
    [Tooltip("Touche alternative (souvent + fiable que BackQuote selon le clavier).")]
    [SerializeField] KeyCode altConsoleKey = KeyCode.F11;
    [SerializeField] int historyLines = 20;

    /// <summary>
    /// Auto-bootstrap : à chaque chargement de scène, on s'assure qu'un
    /// DevConsole existe. Évite à l'utilisateur d'avoir à le placer en scène.
    /// </summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void AutoBootstrap()
    {
        if (Instance == null)
        {
            var go = new GameObject("DevConsole");
            go.AddComponent<DevConsole>();
            // L'instance se DontDestroyOnLoad elle-même dans Awake.
        }
    }

    GameObject root;
    TMP_InputField input;
    TextMeshProUGUI output;

    public bool IsOpen => root != null && root.activeSelf;
    readonly Queue<string> lines = new Queue<string>();
    readonly Dictionary<string, Action<string[]>> commands = new Dictionary<string, Action<string[]>>(StringComparer.OrdinalIgnoreCase);

    void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
            if (transform.parent != null) transform.SetParent(null);
            DontDestroyOnLoad(gameObject);
        }
        else if (Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        RegisterCommands();
    }

    void Start()
    {
        BuildUI();
        SetVisible(false);
        Print("Dev console — tape 'help' pour voir les commandes.");
    }

    void Update()
    {
        if (Input.GetKeyDown(toggleKey) || Input.GetKeyDown(altConsoleKey))
        {
            // Si on est en train de taper dans un autre InputField (dialogue
            // IA, recherche...), on n'ouvre pas la console. Mais on accepte
            // de FERMER : le focus est alors sur l'input de la console
            // elle-meme, qui est aussi un InputField.
            if (IsOpen || !UIInputUtils.IsTypingInInputField())
                SetVisible(!root.activeSelf);
        }
    }

    bool dialogueInputWasInteractable;

    void SetVisible(bool v)
    {
        root.SetActive(v);
        if (v)
        {
            GamePause.Request(this, "dev console");

            // Pause explicite de l'horloge (unscaledDeltaTime ignore timeScale).
            GameClock.Instance?.Pause();

            // Coupe l'input field du DialogueUI pour qu'il arrête de capter
            // les frappes et de re-prendre le focus chaque frame.
            if (DialogueUI.Instance != null && DialogueUI.Instance.playerInputField != null)
            {
                var f = DialogueUI.Instance.playerInputField;
                dialogueInputWasInteractable = f.interactable;
                f.interactable = false;
                f.DeactivateInputField();
            }

            input.text = "";
            var es = UnityEngine.EventSystems.EventSystem.current;
            if (es != null) es.SetSelectedGameObject(input.gameObject);
            input.ActivateInputField();
            input.Select();

            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
        }
        else
        {
            GamePause.Release(this);
            GameClock.Instance?.Resume();

            if (DialogueUI.Instance != null && DialogueUI.Instance.playerInputField != null)
            {
                DialogueUI.Instance.playerInputField.interactable = dialogueInputWasInteractable;
            }

            var es = UnityEngine.EventSystems.EventSystem.current;
            if (es != null) es.SetSelectedGameObject(null);
        }
    }

    void BuildUI()
    {
        var cgo = new GameObject("DevConsoleCanvas");
        cgo.transform.SetParent(transform);
        var canvas = cgo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 5000;
        cgo.AddComponent<CanvasScaler>();
        cgo.AddComponent<GraphicRaycaster>();

        root = new GameObject("DevConsoleRoot");
        root.transform.SetParent(cgo.transform, false);
        var rt = root.AddComponent<RectTransform>();
        rt.anchorMin = new Vector2(0, 0);
        rt.anchorMax = new Vector2(1, 0.4f);
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        var bg = root.AddComponent<Image>();
        bg.color = new Color(0f, 0f, 0f, 0.85f);

        // Output area (top)
        var outGo = new GameObject("Output");
        outGo.transform.SetParent(root.transform, false);
        var outRt = outGo.AddComponent<RectTransform>();
        outRt.anchorMin = new Vector2(0, 0.12f);
        outRt.anchorMax = new Vector2(1, 1f);
        outRt.offsetMin = new Vector2(10, 0);
        outRt.offsetMax = new Vector2(-10, -5);
        output = outGo.AddComponent<TextMeshProUGUI>();
        output.fontSize = 16;
        output.color = new Color(0.9f, 0.95f, 0.85f);
        output.alignment = TextAlignmentOptions.BottomLeft;
        output.text = "";

        // Input field (bottom)
        var inGo = new GameObject("Input");
        inGo.transform.SetParent(root.transform, false);
        var inRt = inGo.AddComponent<RectTransform>();
        inRt.anchorMin = new Vector2(0, 0);
        inRt.anchorMax = new Vector2(1, 0.12f);
        inRt.offsetMin = new Vector2(10, 5);
        inRt.offsetMax = new Vector2(-10, 0);
        var inBg = inGo.AddComponent<Image>();
        inBg.color = new Color(0.1f, 0.1f, 0.1f, 1f);
        input = inGo.AddComponent<TMP_InputField>();
        input.lineType = TMP_InputField.LineType.SingleLine;

        // Text component for the input field
        var textGo = new GameObject("Text");
        textGo.transform.SetParent(inGo.transform, false);
        var textRt = textGo.AddComponent<RectTransform>();
        textRt.anchorMin = Vector2.zero;
        textRt.anchorMax = Vector2.one;
        textRt.offsetMin = new Vector2(8, 0);
        textRt.offsetMax = new Vector2(-8, 0);
        var textComp = textGo.AddComponent<TextMeshProUGUI>();
        textComp.fontSize = 16;
        textComp.color = Color.white;
        textComp.alignment = TextAlignmentOptions.MidlineLeft;
        input.textComponent = textComp;
        input.textViewport = textRt;

        input.onSubmit.AddListener(OnSubmit);
    }

    void OnSubmit(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return;
        Print($"> {raw}");
        var parts = raw.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        string cmd = parts[0];
        var args = parts.Skip(1).ToArray();
        if (commands.TryGetValue(cmd, out var fn))
        {
            try { fn(args); }
            catch (Exception e) { Print($"<color=#ff6060>Erreur : {e.Message}</color>"); }
        }
        else
        {
            Print($"<color=#ff6060>Commande inconnue : {cmd}. Tape 'help'.</color>");
        }
        input.text = "";
        input.ActivateInputField();
    }

    public void Print(string msg)
    {
        if (lines.Count >= historyLines) lines.Dequeue();
        lines.Enqueue(msg);
        if (output != null) output.text = string.Join("\n", lines);
    }

    void RegisterCommands()
    {
        commands["help"] = _ => Print(string.Join(", ", commands.Keys.OrderBy(k => k)));
        commands["clear"] = _ => { lines.Clear(); if (output != null) output.text = ""; };

        commands["give"] = a =>
        {
            if (a.Length < 2) { Print("Usage : give credits N | give item NAME [qty] | give equip ID|all"); return; }
            if (a[0].Equals("credits", StringComparison.OrdinalIgnoreCase))
            {
                if (!int.TryParse(a[1], out int n)) { Print("Quantité invalide"); return; }
                PlayerRegistry.LocalWallet?.AddCredits(n);
                Print($"+{n} crédits (total : {PlayerRegistry.LocalWallet?.Credits})");
            }
            else if (a[0].Equals("item", StringComparison.OrdinalIgnoreCase))
            {
                int qty = a.Length >= 3 && int.TryParse(a[2], out int q) ? q : 1;
                if (PlayerRegistry.LocalInventory == null) { Print("PlayerInventory absent"); return; }
                PlayerRegistry.LocalInventory.AddItem(a[1], qty, "");
                Print($"+{qty}x {a[1]}");
            }
            else if (a[0].Equals("equip", StringComparison.OrdinalIgnoreCase))
            {
                if (PlayerRegistry.LocalEquipment == null) { Print("PlayerEquipment absent"); return; }
                if (a[1].Equals("all", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var def in EquipmentCatalog.All) PlayerRegistry.LocalEquipment.Grant(def.id);
                    Print("Tout l'équipement accordé");
                }
                else if (PlayerRegistry.LocalEquipment.Grant(a[1])) Print($"+ équipement {a[1]}");
                else Print($"Inconnu ou déjà possédé : {a[1]} (ids : {string.Join(", ", EquipmentCatalog.All.Select(d => d.id))})");
            }
            else Print("Sous-commande inconnue (credits | item | equip)");
        };

        commands["settime"] = a =>
        {
            if (GameClock.Instance == null) { Print("GameClock absent"); return; }
            if (a.Length == 0) { Print($"Heure courante : {GameClock.Instance.FormatNow()}"); return; }
            var hm = a[0].Split(':');
            if (!int.TryParse(hm[0], out int h)) { Print("Heure invalide"); return; }
            int m = hm.Length > 1 && int.TryParse(hm[1], out int mm) ? mm : 0;
            GameClock.Instance.LoadSaveData(new GameClockSaveData { totalMinutes = h * 60 + m });
            Print($"Heure : {GameClock.Instance.FormatNow()}");
        };

        // Time skip (TimeSkipDirector): "skip 8" = H panel without the panel; "skip 8 instant" = no lapse, no fade.
        commands["skip"] = a =>
        {
            if (TimeSkipDirector.Instance == null) { Print("TimeSkipDirector absent (scène Game uniquement)"); return; }
            float h;
            if (a.Length == 0 || !float.TryParse(a[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out h) || h <= 0f)
            { Print("Usage : skip HEURES [instant]"); return; }
            bool instant = a.Length > 1 && a[1].Equals("instant", StringComparison.OrdinalIgnoreCase);
            if (instant) TimeSkipDirector.Instance.SkipInstant(h);
            else TimeSkipDirector.Instance.Begin(TimeSkipKind.Debug, h);
            Print($"Saut de {h} h demandé -> {GameClock.Instance?.FormatNow()}");
        };

        // ===== Survie (SPEC_survie P2) =====
        commands["vitals"] = _ =>
        {
            var v = PlayerRegistry.LocalVitals;
            if (v == null) { Print("PlayerVitals absent"); return; }
            var n = v.Needs;
            Print($"PV {v.Health:F0} | faim {n.satiety:F0} | soif {n.hydration:F0} | énergie {n.energy:F0} | gourde {v.FlaskCharges}/{PlayerVitals.FlaskMaxCharges} | " +
                  $"difficulté {SurvivalSettings.Label(SurvivalSettings.Difficulty)} | repos {(v.HasRestPoint ? v.RestPoint.ToString() : "aucun")}");
        };
        commands["needs"] = a =>
        {
            var v = PlayerRegistry.LocalVitals;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var f = System.Globalization.NumberStyles.Float;
            if (v == null || a.Length < 3
                || !float.TryParse(a[0], f, inv, out float sat) || !float.TryParse(a[1], f, inv, out float hyd) || !float.TryParse(a[2], f, inv, out float en))
            { Print("Usage : needs FAIM SOIF ENERGIE [PV]   (0-100, 100 = bien)"); return; }
            float hp = a.Length > 3 && float.TryParse(a[3], f, inv, out float h) ? h : -1f;
            v.DebugSet(sat, hyd, en, hp);
            Print($"Besoins : {sat} / {hyd} / {en}" + (hp >= 0f ? $", PV {hp}" : ""));
        };
        commands["hurt"] = a =>
        {
            var v = PlayerRegistry.LocalVitals;
            if (v == null || a.Length == 0 || !float.TryParse(a[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float d))
            { Print("Usage : hurt PV"); return; }
            v.TakeDamage(d, DamageCause.Other);
            Print($"-{d} PV -> {v.Health:F0}");
        };
        commands["vitalspeed"] = a =>
        {
            if (a.Length == 0 || !float.TryParse(a[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float r) || r < 0f)
            { Print("Usage : vitalspeed N (1 = normal, 60 = une heure de besoins par minute de jeu)"); return; }
            PlayerVitals.DebugRate = r;
            Print($"Besoins x{r}");
        };
        commands["difficulty"] = a =>
        {
            if (a.Length == 0) { Print($"Difficulté : {SurvivalSettings.Label(SurvivalSettings.Difficulty)} (detente | normal | rude)"); return; }
            string d = a[0].ToLowerInvariant();
            SurvivalSettings.Difficulty = d.StartsWith("d") ? SurvivalDifficulty.Detente : d.StartsWith("r") ? SurvivalDifficulty.Rude : SurvivalDifficulty.Normal;
            Print($"Difficulté : {SurvivalSettings.Label(SurvivalSettings.Difficulty)}");
        };
        commands["hudsurvie"] = a =>
        {
            SurvivalHUD.AlwaysShow = a.Length > 0 && (a[0] == "on" || a[0] == "toujours" || a[0] == "1");
            Print(SurvivalHUD.AlwaysShow ? "Jauges toujours affichées" : "Jauges affichées sous 75 %");
        };

        // ===== Chasse (SPEC_survie P3) =====
        commands["armes"] = _ =>
        {
            if (PlayerRegistry.LocalEquipment == null || PlayerRegistry.LocalInventory == null) { Print("Equipement / inventaire absent"); return; }
            foreach (var w in WeaponCatalog.Weapons) PlayerRegistry.LocalEquipment.Grant(w.id);
            PlayerRegistry.LocalInventory.AddItem(WeaponCatalog.Arrow, 20, "");
            Print("3 armes, 20 flèches");
        };
        commands["arme"] = a =>
        {
            var pw = PlayerRegistry.LocalWeapon;
            if (pw == null) { Print("PlayerWeapon absent"); return; }
            if (a.Length == 0) { Print("En main : " + (pw.Equipped != null ? pw.Equipped.id : "rien") + "   (arme 1-3 | ID | aucune)"); return; }
            WeaponDefinition w = int.TryParse(a[0], out int slot) ? WeaponCatalog.BySlot(slot) : WeaponCatalog.Get(a[0]);
            if (w == null) { pw.Equip(null); Print("Mains libres"); return; }
            PlayerRegistry.LocalEquipment?.Grant(w.id);
            Print(pw.Equip(w.id) ? "En main : " + w.displayName : "Impossible");
        };
        commands["gibier"] = a =>
        {
            var p = PlayerRegistry.LocalObject;
            if (p == null) { Print("Joueur absent"); return; }
            CreatureLife best = null; float bestD = float.MaxValue;
            foreach (var l in CreatureLife.Active)
            {
                if (l == null || l.IsDead || !l.IsBound) continue;
                float d = Vector3.Distance(l.transform.position, p.transform.position);
                if (d < bestD) { bestD = d; best = l; }
            }
            if (best == null) { Print("Aucun animal vivant"); return; }
            float dmg = 0f;
            if (a.Length > 0 && float.TryParse(a[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out dmg) && dmg > 0f)
            {
                StrikeResult r = WeaponHits.Strike(best, best.transform.position + Vector3.up, p.transform.position, dmg, false, p.GetComponent<PlayerHuntTarget>());
                Print($"{best.Species} à {bestD:F0} m : -{dmg} -> {r}");
                return;
            }
            Print($"{best.Species} à {bestD:F0} m, santé {best.Record.health:F2}, état {(best.Brain != null ? best.Brain.CurrentState.ToString() : "?")}   (gibier DEGATS pour le blesser)");
        };

        commands["setspeed"] = a =>
        {
            if (GameClock.Instance == null) { Print("GameClock absent"); return; }
            GameClock c = GameClock.Instance;
            if (a.Length > 0 && (a[0] == "auto" || a[0] == "cycle")) c.ClearForcedSpeed();
            else if (a.Length > 0 && float.TryParse(a[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float s) && s >= 0f) c.ForceSpeed(s);
            else if (a.Length > 0) { Print("Usage : setspeed [N | auto]  (N min de jeu par s réelle, forcée ; auto = cycle jour/nuit)"); return; }
            Print($"Vitesse horloge : {c.MinutesPerRealSecond:0.###} min/s ({(c.SpeedForced ? "forcée, setspeed auto pour revenir au cycle" : "cycle")}) ; "
                + $"jour {c.dayMinutesPerRealSecond:0.###}, nuit {c.nightMinutesPerRealSecond:0.###}, un jour = {c.RealMinutesPerGameDay():0} min réelles ; "
                + $"besoins du joueur {GameClock.NeedsMinutesPerRealSecond:0.###} min/s en direct");
        };

        commands["teleport"] = a =>
        {
            if (a.Length == 0) { Print("Usage : teleport ZONE_NAME"); return; }
            var go = PlayerRegistry.LocalObject;
            if (go == null) { Print("Player introuvable"); return; }
            string query = QuestTokenDetector.NormalizeForMatch(string.Join(" ", a)); // accent-insensitive
            var zones = UnityEngine.Object.FindObjectsByType<QuestZone>(FindObjectsSortMode.None);
            var match = zones.FirstOrDefault(z => QuestTokenDetector.NormalizeForMatch(z.zoneName).Contains(query));
            if (match == null) { Print($"Zone '{query}' non trouvée"); return; }
            var cc = go.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            go.transform.position = match.transform.position + Vector3.up * 2f;
            if (cc != null) cc.enabled = true;
            Print($"Téléporté à : {match.zoneName}");
        };

        commands["quests"] = _ =>
        {
            if (QuestJournal.Instance == null) { Print("QuestJournal absent"); return; }
            foreach (var q in QuestJournal.Instance.GetActiveQuests())
                Print($"  [active] {q.questId.Substring(0, Mathf.Min(6, q.questId.Length))} — {q.questTitle} ({q.GetProgressText()})");
        };

        // fauna            : observe la creature connue la plus proche (carnet de faune)
        // fauna clear      : vide le carnet
        // fauna quest TOKEN: cree une quete OBSERVE (ex. fauna quest velociraptor:wilderness:boit),
        //                    donnee par le PNJ le plus proche
        commands["fauna"] = a =>
        {
            if (FaunaNotebook.Instance == null) { Print("FaunaNotebook absent"); return; }
            if (a.Length == 0) { Print(FaunaNotebook.Instance.DevObserveNearest()); return; }
            if (a[0].Equals("clear", StringComparison.OrdinalIgnoreCase)) { FaunaNotebook.Instance.Clear(); Print("Carnet vidé"); return; }
            if (a[0].Equals("quest", StringComparison.OrdinalIgnoreCase) && a.Length >= 2)
            {
                if (QuestTokenDetector.Instance == null || QuestManager.Instance == null) { Print("Systeme de quetes absent"); return; }
                Transform playerT = PlayerRegistry.Local?.transform;
                NPC giver = null;
                float best = float.MaxValue;
                foreach (NPC npc in FindObjectsByType<NPC>(FindObjectsSortMode.None))
                {
                    float d = playerT != null ? (npc.transform.position - playerT.position).sqrMagnitude : 0f;
                    if (d < best) { best = d; giver = npc; }
                }
                if (giver == null) { Print("Aucun PNJ pour donner la quête"); return; }
                var tokens = QuestTokenDetector.Instance.DetectQuestTokens($"[QUEST:OBSERVE:{a[1]}]", giver.transform.position, null);
                if (tokens.Count == 0) { Print("Token OBSERVE rejeté (espèce absente ?)"); return; }
                bool ok = QuestManager.Instance.CreateQuestFromToken(tokens[0], giver.npcName);
                Print(ok ? $"Quête : {QuestTokenDetector.BuildDisplaySummary(tokens[0])} (donneur : {giver.npcName})" : "Création de quête échouée");
                return;
            }
            Print("Usage : fauna | fauna clear | fauna quest espece[:zone[:comportement]]");
        };

        // hameaux : reserves des hameaux (liste ; set / fill / empty, voir HamletStoresConsole)
        commands["hameaux"] = a => Print(HamletStoresConsole.Run(a));
        // reputation : ce que chaque hameau pense du voyageur ; set, +n (un vrai acte), pnj, log, reset (voir ReputationConsole)
        commands["reputation"] = a => Print(ReputationConsole.Run(a));

        // boutique : rayons et prix d'une boutique ; « boutique <pnj|tous> reassort [jours] » (voir ShopStockConsole)
        commands["boutique"] = a => Print(ShopStockConsole.Run(a));
        // craft : « craft list » (recettes, poste, ce qui manque) ; « craft <id> » fabrique tout de suite, poste ignoré (voir CraftConsole)
        commands["craft"] = a => Print(CraftConsole.Run(a));
        // meteo : etat ; force <regime> [h] ; stop ; prevision ; stats ; graine ; log (voir WeatherConsole, SPEC_meteo)
        commands["meteo"] = a => Print(WeatherConsole.Run(a));
        // peche : plans d'eau et stocks ; « peche set <eau|tous> <pct> », « peche donne <espece> [n] », « peche carte » (voir FishConsole)
        commands["peche"] = a => Print(FishConsole.Run(a));
        // besoins : faim / soif / fatigue des PNJ (liste ; detail ; set, voir NPCNeedsConsole)
        commands["besoins"] = a => Print(NPCNeedsConsole.Run(a));
        // chasse : chasseurs des hameaux et leur etat ; chasse <hameau> : les envoie maintenant (HuntConsole)
        commands["chasse"] = a => Print(HuntConsole.Run(a));
        // mentor : debut de partie guide (etat ; start ; stop ; fin ; <etape 0-8>), voir GuidedStartDirector
        commands["mentor"] = a => Print(GuidedStartDirector.ConsoleRun(a));
        // menace : raids nocturnes des predateurs sur les hameaux (HamletThreatConsole)
        commands["menace"] = a => Print(HamletThreatConsole.Run(a));
        // sonde : défaut visuel — une capture par système coupé + planche + rapport dans bugs/SONDE-* (RenderProbe)
        commands["sonde"] = _ => Print(RenderProbe.RunSweep());
        // abattre [rayon] [tout] / debiter [rayon] / repousse [jours] / bucheron : bûcheronnage (LumberConsole, SPEC_bucheronnage)
        commands["abattre"] = a => Print(LumberConsole.Fell(a));
        commands["debiter"] = a => Print(LumberConsole.Buck(a));
        commands["repousse"] = a => Print(LumberConsole.Regrow(a));
        commands["bucheron"] = _ => Print(LumberConsole.Status());
        // icones : ids connus dont l'icône vient d'un repli ; icones remplir : 1 de chaque dans le sac (IconCoverage)
        commands["icones"] = a => Print(IconCoverage.Console(a));
        // sang [gauche|droite|avant|arriere] [force] : éclaboussure de coup sans dégâts (SurvivalHUD / BloodScreenOverlay)
        commands["sang"] = a => Print(SurvivalHUD.DebugHit(a.Length > 0 ? a[0] : null,
            a.Length > 1 && float.TryParse(a[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float f) ? f : 25f));
        // Se débloquer (BUG-20261214-194540): same as the pause menu entry.
        commands["debloquer"] = _ => Print(PlayerUnstuck.TryUnstick(PlayerRegistry.LocalIdentity) ?? "Débloqué.");
        // Night trips home that failed and what became of them (BUG-20261214-195912, data for the NavMesh work).
        commands["bloques"] = _ => Print(NightStrandStats.Report());
        // NavMesh pilot (one hamlet): navmesh [stats [reset] | on | off | zones] (NPCNavPilot).
        commands["navmesh"] = a => Print(NPCNavPilot.ConsoleRun(a));

        commands["npcs"] = _ =>
        {
            var sb = new StringBuilder();
            foreach (var n in UnityEngine.Object.FindObjectsByType<NPC>(FindObjectsSortMode.None))
                sb.Append($"{n.npcName} ({n.npcRole}); ");
            Print(sb.Length == 0 ? "(aucun)" : sb.ToString());
        };

        commands["god"] = _ =>
        {
            var p = PlayerRegistry.Local;
            if (p == null) { Print("Player absent"); return; }
            p.currentStamina = 9999f;
            Print("God mode (stamina ∞)");
        };

        commands["addrumor"] = a =>
        {
            if (a.Length == 0) { Print("Usage : addrumor TEXTE"); return; }
            if (RumorPool.Instance == null) { Print("RumorPool absent"); return; }
            string text = string.Join(" ", a);
            RumorPool.Instance.AddRumor($"dev_{System.Guid.NewGuid().ToString().Substring(0, 6)}", text);
            Print("Rumeur ajoutée");
        };

        commands["addnote"] = a =>
        {
            if (a.Length < 2) { Print("Usage : addnote TITRE TEXTE..."); return; }
            if (LoreLibrary.Instance == null)
            {
                var go = new GameObject("LoreLibrary");
                go.AddComponent<LoreLibrary>();
            }
            string title = a[0];
            string content = string.Join(" ", a, 1, a.Length - 1);
            LoreLibrary.Instance.RegisterNote($"dev_{System.Guid.NewGuid().ToString().Substring(0, 6)}", title, content);
            Print($"Note ajoutée : {title}");
        };
    }
}
