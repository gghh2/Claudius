using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

public class DialogueUI : MonoBehaviour
{
    [Header("===== UI ELEMENTS - Main Interface =====")]
    
    [Header("Main Panels")]
    [Tooltip("UI Element - Main dialogue panel")]
    public GameObject dialoguePanel;
    
    [Tooltip("UI Element - NPC name display")]
    public TextMeshProUGUI npcNameText;
    
    [Tooltip("UI Element - Dialogue text display")]
    public TextMeshProUGUI dialogueText;
    
    [Tooltip("UI Element - Close button")]
    public Button closeButton;
    
    [Header("AI Conversation")]
    [Tooltip("AI SYSTEM - Loading indicator for AI responses")]
    public GameObject loadingIndicator;
    
    [Tooltip("AI SYSTEM - Player input field for AI conversations")]
    public TMP_InputField playerInputField;
    
    [Tooltip("AI SYSTEM - Send button for AI messages")]
    public Button sendButton;
    
    [Header("History")]
    [Tooltip("History button")]
    public Button historyButton;
    
    [Tooltip("History panel")]
    public GameObject historyPanel;
    
    [Tooltip("History text display")]
    public TextMeshProUGUI historyText;
    
    [Tooltip("Close history button")]
    public Button closeHistoryButton;
    
    [Header("Quest Confirmation")]
    [Tooltip("Accept quest button")]
    public Button acceptQuestButton;
    
    [Tooltip("Decline quest button")]
    public Button declineQuestButton;
    
    [Header("Delivery System")]
    [Tooltip("Deliver item button")]
    public Button deliverButton;
    
    [Header("Settings")]
    [Tooltip("Text typing speed")]
    public float typingSpeed = 0.03f;

    [Header("Zone de texte défilante")]
    [Tooltip("Marge (px) entre la zone de texte et les éléments ancrés en haut / en bas du panel (nom, X, input, boutons)")]
    public float textAreaGap = 6f;

    [Tooltip("Vitesse de défilement à la molette")]
    public float textScrollSensitivity = 20f;

    [Tooltip("Largeur de la barre de défilement (masquée si le texte tient dans la zone)")]
    public float textScrollbarWidth = 4f;

    // Zone de texte défilante (construite au runtime, voir SetupScrollableText)
    private const string DialogueViewportName = "DialogueTextViewport";
    private const int TextFadePx = 6;
    private ScrollRect dialogueScroll;
    private RectTransform dialogueViewport;
    private float textAreaLeftInset = 30f;
    private float textAreaRightInset = 30f;
    private string lastLaidOutText;

    // Private variables
    private string currentFullText = "";
    private NPCData currentNPC;
    private bool isCurrentlyDisplaying = false;
    private bool isSendingMessage = false;
    
    // Quest confirmation system
    private List<QuestToken> pendingQuests = new List<QuestToken>();
    private string questGiverName = "";
    /// <summary>A mission proposal waits for Accept / Decline (an automatic close must not drop it).</summary>
    public bool HasPendingQuests => pendingQuests.Count > 0;
    
    // Delivery system
    private string pendingDeliveryQuestId = "";
    private string pendingDeliveryPackage = "";
    
    // Fetch quest completion system
    private string pendingFetchQuestId = "";
    private string pendingFetchObjectName = "";
    private int pendingFetchQuantity = 0;

    // Hand-in of a quest with nothing to take (GUIDED, EXPLORE, TALK...): NPCQuestTurnIn.CompleteInDialogue
    private string pendingTurnInQuestId = "";
    private NPC pendingTurnInNpc;
    private string handInLine;   // giver's line of a hand-in made before the welcome came back

    public static DialogueUI Instance { get; private set; }
    
    void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
            // Auto-attache l'autocompletion si AUCUNE instance n'est deja
            // wired en scene (designer peut l'avoir mise sur DialoguePanel
            // ou ailleurs). FindFirstObjectByType inclut les inactifs si on
            // passe FindObjectsInactive.Include — pertinent car DialoguePanel
            // demarre inactif.
            if (FindFirstObjectByType<DialogueAutocomplete>(FindObjectsInactive.Include) == null)
                gameObject.AddComponent<DialogueAutocomplete>();

            // Theme + layout before the scrollable text (it reads the final
            // anchors) and before DialogueAutocomplete.Start (its banner copies
            // the input field's rect).
            ApplyTheme();
            SetupScrollableText();
            textAreaLeftInset = textAreaRightInset = ThemePadding;
        }
        else
        {
            Destroy(gameObject);
        }
    }
    
    void Start()
    {
        dialoguePanel.SetActive(false);
        closeButton.onClick.AddListener(CloseDialogue);
        
        // Setup pour l'IA
        if (sendButton != null)
            sendButton.onClick.AddListener(SendPlayerMessage);
            
        // Configure l'InputField pour gérer Enter correctement
        if (playerInputField != null)
        {
            // Configure le submit à la validation (Enter)
            playerInputField.onSubmit.RemoveAllListeners();
            playerInputField.onSubmit.AddListener((text) => {
                if (!string.IsNullOrEmpty(text.Trim()) && !isSendingMessage)
                {
                    SendPlayerMessage();
                }
            });
            
            // Optionnel : Configure aussi onEndEdit si besoin
            playerInputField.onEndEdit.RemoveAllListeners();
            playerInputField.onEndEdit.AddListener((text) => {
                // Garde le focus sur l'input
                if (dialoguePanel.activeInHierarchy)
                {
                    StartCoroutine(RefocusInput());
                }
            });
        }
        
        // Setup pour l'historique
        if (historyButton != null)
            historyButton.onClick.AddListener(ShowConversationHistory);
        
        if (closeHistoryButton != null)
            closeHistoryButton.onClick.AddListener(CloseHistory);
            
        if (historyPanel != null)
            historyPanel.SetActive(false);
        
        // Setup pour les quêtes
        if (acceptQuestButton != null)
        {
            acceptQuestButton.onClick.AddListener(AcceptQuests);
            acceptQuestButton.gameObject.SetActive(false);
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.UI)) Debug.Log("[UI] Accept button configured and hidden");
        }
        else
        {
            Debug.LogError("[UI] AcceptQuestButton not assigned in Inspector!");
        }
        
        if (declineQuestButton != null)
        {
            declineQuestButton.onClick.AddListener(DeclineQuests);
            declineQuestButton.gameObject.SetActive(false);
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.UI)) Debug.Log("[UI] Decline button configured and hidden");
        }
        else
        {
            Debug.LogError("[UI] DeclineQuestButton not assigned in Inspector!");
        }
        
        // Setup pour les livraisons
        if (deliverButton != null)
        {
            deliverButton.onClick.AddListener(DeliverPackage);
            deliverButton.gameObject.SetActive(false);
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.UI)) Debug.Log("[UI] Deliver button configured and hidden");
        }
        else
        {
            Debug.LogError("[UI] DeliverButton not assigned in Inspector!");
        }
    }
    
    void Update()
    {
        HealStalePanel();
        WatchDialogueEnd();
        WatchTalkDistance();

        // Gestion ENTER pour envoyer les messages
        if (!isSendingMessage && dialoguePanel.activeInHierarchy)
        {
            if ((Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)))
            {
                if (playerInputField != null && playerInputField.gameObject.activeInHierarchy)
                {
                    if (!string.IsNullOrEmpty(playerInputField.text.Trim()))
                    {
                        SendPlayerMessage();
                        Event.current?.Use();
                    }
                }
            }
        }
        
        // Gestion des raccourcis pour les quêtes
        // Not while typing: a reply containing « a » or « r » must not accept / refuse.
        // The pad's Y / X are never typed: they work with the field focused too.
        bool typing = UIInputUtils.IsTypingInInputField()
                      || (playerInputField != null && playerInputField.isFocused);
        bool panelUp = dialoguePanel != null && dialoguePanel.activeInHierarchy;
        bool acceptKey = (!typing && Input.GetKeyDown(KeyCode.A)) || (panelUp && GameInput.PadDown(GameAction.MenuY));
        bool refuseKey = (!typing && Input.GetKeyDown(KeyCode.R)) || (panelUp && GameInput.PadDown(GameAction.MenuX));
        // Used here: the release of Y / X is not also the torch / the flask.
        if (acceptKey) GameInput.Consume(PadButton.Y);
        if (refuseKey) GameInput.Consume(PadButton.X);
        if (pendingQuests.Count > 0 && acceptQuestButton != null && acceptQuestButton.gameObject.activeInHierarchy)
        {
            // A pour Accepter
            if (acceptKey)
            {
                if (GlobalDebugManager.IsDebugEnabled(DebugSystem.UI)) Debug.Log("[UI] Touche A pressée - Acceptation des quêtes");
                StartCoroutine(AnimateButtonPress(acceptQuestButton));
                AcceptQuests();
            }
            // R pour Refuser
            else if (refuseKey)
            {
                if (GlobalDebugManager.IsDebugEnabled(DebugSystem.UI)) Debug.Log("[UI] Touche R pressée - Refus des quêtes");
                StartCoroutine(AnimateButtonPress(declineQuestButton));
                DeclineQuests();
            }
        }
        // A also hands in (the same key as accepting a mission): items, parcel or finished mission.
        else if (deliverButton != null && deliverButton.gameObject.activeInHierarchy && HasPendingHandIn() && acceptKey)
        {
            StartCoroutine(AnimateButtonPress(deliverButton));
            DeliverPackage();
        }

        if (panelUp && !isSendingMessage) HandlePad();
    }

    // ===== Manette =====
    // The reply is free text (AI): with the pad, the d-pad (up / down) puts a ready-made reply in the
    // field, A sends it, the right stick scrolls the text, Y / X accept / refuse (or hand in), B closes.
    // A virtual keyboard is not there yet (BACKLOG « manette », partie 2).
    static readonly string[] QuickReplies =
    {
        "Bonjour.",
        "Qui êtes-vous ?",
        "Que faites-vous ici ?",
        "Avez-vous du travail pour moi ?",
        "Parlez-moi de cet endroit.",
        "Quelles sont les nouvelles ?",
        "Où puis-je trouver à manger ?",
        "Que vendez-vous ?",
        "Pouvez-vous m'aider ?",
        "Merci. Au revoir.",
    };
    const float PadTextScrollSpeed = 1.5f;   // viewport heights per second, stick at full tilt
    int quickReplyIndex = -1;

    void HandlePad()
    {
        if (playerInputField != null && playerInputField.gameObject.activeInHierarchy && playerInputField.interactable)
        {
            int step = GameInput.PadDown(GameAction.ListDown) ? 1 : GameInput.PadDown(GameAction.ListUp) ? -1 : 0;
            if (step != 0)
            {
                quickReplyIndex = quickReplyIndex < 0
                    ? (step > 0 ? 0 : QuickReplies.Length - 1)
                    : (quickReplyIndex + step + QuickReplies.Length) % QuickReplies.Length;
                playerInputField.text = QuickReplies[quickReplyIndex];
                playerInputField.caretPosition = playerInputField.text.Length;
            }
            if (GameInput.PadDown(GameAction.Submit) && !string.IsNullOrEmpty(playerInputField.text.Trim()))
            {
                GameInput.Consume(PadButton.A);
                SendPlayerMessage();
            }
        }

        float scroll = GameInput.Look().y;
        if (scroll != 0f && dialogueScroll != null && dialogueScroll.content != null && dialogueScroll.viewport != null)
        {
            float overflow = dialogueScroll.content.rect.height - dialogueScroll.viewport.rect.height;
            if (overflow > 1f)
            {
                float delta = scroll * PadTextScrollSpeed * Time.unscaledDeltaTime * dialogueScroll.viewport.rect.height / overflow;
                dialogueScroll.verticalNormalizedPosition = Mathf.Clamp01(dialogueScroll.verticalNormalizedPosition + delta);
            }
        }
    }

    bool HasPendingHandIn() =>
        !string.IsNullOrEmpty(pendingDeliveryQuestId) || !string.IsNullOrEmpty(pendingFetchQuestId)
        || !string.IsNullOrEmpty(pendingTurnInQuestId);

    void LateUpdate()
    {
        if (dialogueScroll == null || dialoguePanel == null || !dialoguePanel.activeInHierarchy)
            return;

        bool boundsChanged = UpdateTextViewportBounds();

        // Nouveau texte (ShowText, ShowAPIError...) : on recalcule la hauteur du contenu et on DESCEND
        // tout seul (F7 BUG-20261218-205230) : le plus bas possible, sans jamais cacher le début de la
        // réplique la plus récente (une longue réponse se lit depuis son début, une réplique ajoutée sous
        // les autres — écoute, bloc mission — amène le texte vers le bas). Si le joueur a remonté le texte
        // lui-même, un ajout ne le déplace pas ; une réplique qui remplace tout repart de zéro.
        string current = dialogueText.text;
        bool textChanged = !string.Equals(current, lastLaidOutText, System.StringComparison.Ordinal);
        if (textChanged || boundsChanged)
        {
            RectTransform content = dialogueScroll.content;
            string previous = lastLaidOutText;
            bool playerScrolled = content != null && PlayerScrolledAway(content);
            lastLaidOutText = current;
            LayoutRebuilder.ForceRebuildLayoutImmediate(dialogueText.rectTransform);
            dialogueScroll.StopMovement();
            if (content == null) { dialogueScroll.verticalNormalizedPosition = 1f; return; }
            if (textChanged)
            {
                int newStart = NewTextStart(previous, current, out bool appended);
                if (appended && playerScrolled) return;   // the player reads higher up: the view stays
                newestLineTop = NewestLineTop(newStart);
            }
            else if (playerScrolled) return;
            ScrollToNewest(content);
        }
    }

    // ----- Auto-scroll (F7 BUG-20261218-205230, lot mp_dialogue3) -----
    float autoScrollY;     // content offset (px from the top) the panel set itself
    float newestLineTop;   // offset of the newest text's first line (px from the top)

    /// <summary>The content is no longer where the panel put it, and not at the bottom either: the player scrolled.</summary>
    bool PlayerScrolledAway(RectTransform content)
    {
        float y = content.anchoredPosition.y;
        if (Mathf.Abs(y - autoScrollY) <= 2f) return false;
        float max = dialogueViewport != null ? Mathf.Max(0f, content.rect.height - dialogueViewport.rect.height) : 0f;
        return y < max - 2f;
    }

    void ScrollToNewest(RectTransform content)
    {
        float max = dialogueViewport != null ? Mathf.Max(0f, content.rect.height - dialogueViewport.rect.height) : 0f;
        autoScrollY = Mathf.Clamp(newestLineTop - TextFadePx, 0f, max);
        content.anchoredPosition = new Vector2(content.anchoredPosition.x, autoScrollY);
    }

    /// <summary>
    /// Where the new part of <paramref name="current"/> starts: after the whole previous text when lines were added
    /// under it (<paramref name="appended"/>), else after the part both share (a reply that replaces the text: 0).
    /// The previous ending found again further on also counts as « added under » (oldest lines dropped at the top).
    /// </summary>
    static int NewTextStart(string previous, string current, out bool appended)
    {
        appended = false;
        if (string.IsNullOrEmpty(previous) || current == null) return 0;
        int n = Mathf.Min(previous.Length, current.Length), shared = 0;
        while (shared < n && previous[shared] == current[shared]) shared++;
        if (shared >= previous.Length) { appended = true; return shared; }
        const int TailChars = 160, MinTail = 40;
        int tail = Mathf.Min(previous.Length, TailChars);
        if (tail >= MinTail)
        {
            int at = current.LastIndexOf(previous.Substring(previous.Length - tail), System.StringComparison.Ordinal);
            if (at >= 0 && at + tail < current.Length) { appended = true; return at + tail; }
        }
        return shared;
    }

    /// <summary>Offset from the top of the line holding the first visible character at or after <paramref name="sourceIndex"/>.</summary>
    float NewestLineTop(int sourceIndex)
    {
        if (sourceIndex <= 0) return 0f;
        dialogueText.ForceMeshUpdate();
        TMP_TextInfo info = dialogueText.textInfo;
        if (info == null || info.characterCount == 0 || info.lineCount == 0) return 0f;
        int line = info.lineCount - 1;   // nothing visible added: the last line
        for (int i = 0; i < info.characterCount; i++)
        {
            TMP_CharacterInfo c = info.characterInfo[i];
            if (c.index < sourceIndex || char.IsWhiteSpace(c.character)) continue;
            line = c.lineNumber;
            break;
        }
        if (line <= 0) return 0f;
        return Mathf.Max(0f, dialogueText.rectTransform.rect.yMax - info.lineInfo[line].ascender);
    }

    // ===== THÈME / MISE EN PAGE =====
    // Le panneau vient de la scène (500 x 250 px, sprite sci-fi, canvas en
    // taille de pixel constante). On le restyle au runtime avec le UITheme
    // partagé et on repositionne ses widgets : en-tête (nom, historique,
    // fermer), texte défilant au milieu, rangée de saisie en bas. Tout est
    // ancré en haut ou en bas du panel, ce que UpdateTextViewportBounds
    // attend pour calculer la zone de texte.

    static readonly Vector2 DialoguePanelSize = new Vector2(780f, 300f);
    const float ThemePadding = 22f;
    const float HeaderButtonHeight = 32f;
    const float InputRowHeight = 46f;
    const float InputRowY = 18f + InputRowHeight * 0.5f; // centre of the bottom row
    const float SendButtonWidth = 140f;

    void ApplyTheme()
    {
        if (dialoguePanel == null) return;
        UITheme theme = UITheme.Current;
        var panelRT = (RectTransform)dialoguePanel.transform;

        UIThemeApplier.Panel(dialoguePanel.GetComponent<Image>(), UIAccent.Info, alpha: 0.94f);
        UIThemeApplier.Place(panelRT, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
            new Vector2(0f, 24f), DialoguePanelSize);
        UIScreenFit.Apply(panelRT, DialoguePanelSize, 0.45f, 0.9f, capAtReferenceScale: true);

        Vector2 top = new Vector2(0f, 1f), topRight = Vector2.one, bottomRight = new Vector2(1f, 0f);

        // Header: NPC name on the left, loading hint + history + close on the right.
        if (npcNameText != null)
        {
            UIThemeApplier.Text(npcNameText, UITextRole.Heading, keepColor: true);
            npcNameText.fontStyle = FontStyles.Bold;
            npcNameText.alignment = TextAlignmentOptions.MidlineLeft;
            npcNameText.textWrappingMode = TextWrappingModes.NoWrap;
            npcNameText.overflowMode = TextOverflowModes.Ellipsis;
            UIThemeApplier.Place(npcNameText.rectTransform, top, topRight, new Vector2(0f, 1f),
                new Vector2(ThemePadding, -14f), new Vector2(-(ThemePadding + 450f), HeaderButtonHeight));
        }
        if (closeButton != null)
        {
            UIThemeApplier.Button(closeButton, UIButtonKind.Secondary, "X");
            UIThemeApplier.Place((RectTransform)closeButton.transform, topRight, topRight, topRight,
                new Vector2(-16f, -14f), new Vector2(38f, HeaderButtonHeight));
        }
        if (historyButton != null)
        {
            UIThemeApplier.Button(historyButton, UIButtonKind.Secondary, "Historique");
            UIThemeApplier.Place((RectTransform)historyButton.transform, topRight, topRight, topRight,
                new Vector2(-62f, -14f), new Vector2(120f, HeaderButtonHeight));
        }
        if (loadingIndicator != null)
        {
            var loadingText = loadingIndicator.GetComponent<TMP_Text>();
            if (loadingText != null)
            {
                UIThemeApplier.Text(loadingText, UITextRole.Small);
                loadingText.fontStyle = FontStyles.Italic;
                loadingText.alignment = TextAlignmentOptions.MidlineRight;
                loadingText.textWrappingMode = TextWrappingModes.NoWrap;
                loadingText.text = "réfléchit...";
            }
            // Same band as the header buttons: showing it never resizes the text area.
            UIThemeApplier.Place((RectTransform)loadingIndicator.transform, topRight, topRight, topRight,
                new Vector2(-308f, -14f), new Vector2(130f, HeaderButtonHeight));
        }

        // Reply text (moved into the scroll viewport by SetupScrollableText).
        if (dialogueText != null)
        {
            UIThemeApplier.Text(dialogueText, UITextRole.Body);
            dialogueText.lineSpacing = 4f;
            dialogueText.paragraphSpacing = 6f;
        }

        // Bottom row: input field + send button; quest / delivery buttons take the same row.
        if (playerInputField != null)
        {
            UIThemeApplier.InputField(playerInputField, UIAccent.Info, "Écrivez votre réponse ou votre question...");
            // The scene field ships with « Tapez votre message... » as real text, not as placeholder.
            playerInputField.text = "";
            float right = ThemePadding + SendButtonWidth + 10f;
            // Pivot centred: DialogueAutocomplete places its banner from the centre.
            UIThemeApplier.Place((RectTransform)playerInputField.transform, Vector2.zero, bottomRight, new Vector2(0.5f, 0.5f),
                new Vector2((ThemePadding - right) * 0.5f, InputRowY), new Vector2(-(ThemePadding + right), InputRowHeight));
        }
        PlaceRowButton(sendButton, UIButtonKind.Primary, "Envoyer", 0f, SendButtonWidth);
        PlaceRowButton(acceptQuestButton, UIButtonKind.Primary, AcceptLabel, 0f, 180f);
        PlaceRowButton(declineQuestButton, UIButtonKind.Secondary, DeclineLabel, 190f, 160f);
        PlaceRowButton(deliverButton, UIButtonKind.Primary, null, 0f, 240f);

        // Legacy buttons still in the scene (hidden): themed so they never stand out if re-enabled.
        foreach (Button b in dialoguePanel.GetComponentsInChildren<Button>(true))
        {
            if (b == closeButton || b == historyButton || b == sendButton || b == acceptQuestButton
                || b == declineQuestButton || b == deliverButton) continue;
            UIThemeApplier.Button(b, UIButtonKind.Secondary);
        }

        ApplyHistoryTheme(theme);
    }

    /// <summary>Button on the bottom row, right-aligned; offset = distance from the right padding.</summary>
    void PlaceRowButton(Button button, UIButtonKind kind, string label, float offsetFromRight, float width)
    {
        if (button == null) return;
        UIThemeApplier.Button(button, kind, label);
        var corner = new Vector2(1f, 0f);
        UIThemeApplier.Place((RectTransform)button.transform, corner, corner, new Vector2(1f, 0.5f),
            new Vector2(-(ThemePadding + offsetFromRight), InputRowY), new Vector2(width, InputRowHeight));
    }

    void ApplyHistoryTheme(UITheme theme)
    {
        if (historyPanel == null) return;
        var rt = (RectTransform)historyPanel.transform;
        UIThemeApplier.Panel(historyPanel.GetComponent<Image>(), UIAccent.Info);
        UIScreenFit.Apply(rt, Vector2.zero, 0.85f, 0.9f, capAtReferenceScale: true);

        if (closeHistoryButton != null) UIThemeApplier.Button(closeHistoryButton, UIButtonKind.Secondary, "X");
        if (historyText != null) UIThemeApplier.Text(historyText, UITextRole.Body);
        foreach (ScrollRect scroll in historyPanel.GetComponentsInChildren<ScrollRect>(true))
            UIThemeApplier.ScrollView(scroll);
        foreach (TMP_Text t in historyPanel.GetComponentsInChildren<TMP_Text>(true))
        {
            if (t == historyText || t.GetComponentInParent<Button>(true) != null) continue;
            UIThemeApplier.Text(t, UITextRole.Title); // panel title
        }
    }

    // ===== ZONE DE TEXTE DÉFILANTE =====
    // Bug d'origine : "Dialogue IA" est un TMP centré verticalement (ancre au
    // milieu, alignement Midline, overflow = Overflow) dont le rect de 200 px
    // dépasse déjà le haut du panel de 250 px. Un texte long débordait donc
    // vers le haut (sur le nom du PNJ / le X) et vers le bas (sur les boutons).
    // On place le texte dans un viewport masqué (RectMask2D + ScrollRect) dont
    // les bornes évitent les éléments ancrés en haut et en bas du panel.
    // Construit au runtime, idempotent : aucune modification de la scène.
    void SetupScrollableText()
    {
        if (dialogueText == null || dialoguePanel == null) return;

        RectTransform panelRT = dialoguePanel.transform as RectTransform;
        RectTransform textRT = dialogueText.rectTransform;
        if (panelRT == null) return;

        Transform existing = panelRT.Find(DialogueViewportName);
        if (existing == null)
        {
            // Conserve les marges latérales d'origine du texte (30 px de chaque côté)
            if (textRT.parent == panelRT && Mathf.Approximately(textRT.anchorMin.x, 0f) && Mathf.Approximately(textRT.anchorMax.x, 1f))
            {
                textAreaLeftInset = Mathf.Max(0f, textRT.offsetMin.x);
                textAreaRightInset = Mathf.Max(0f, -textRT.offsetMax.x);
            }

            GameObject vpGO = new GameObject(DialogueViewportName, typeof(RectTransform));
            dialogueViewport = (RectTransform)vpGO.transform;
            dialogueViewport.SetParent(panelRT, false);
            // Même position dans l'ordre de rendu que l'ancien texte : les
            // boutons restent dessinés (et cliquables) au-dessus.
            dialogueViewport.SetSiblingIndex(textRT.GetSiblingIndex());
        }
        else
        {
            dialogueViewport = (RectTransform)existing;
        }

        dialogueViewport.anchorMin = Vector2.zero;
        dialogueViewport.anchorMax = Vector2.one;
        dialogueViewport.pivot = new Vector2(0.5f, 0.5f);
        dialogueViewport.localScale = Vector3.one;

        GameObject viewportGO = dialogueViewport.gameObject;
        RectMask2D mask = viewportGO.GetComponent<RectMask2D>();
        if (mask == null) mask = viewportGO.AddComponent<RectMask2D>();
        // Fondu vertical : une ligne coupée par le bord s'estompe au lieu d'être
        // tranchée net. Les marges haut/bas du texte (même valeur) évitent que
        // la première / dernière ligne soit estompée quand on est en butée.
        mask.softness = new Vector2Int(0, TextFadePx);

        // Image transparente : capte la molette sur toute la zone, pas
        // seulement sur les lignes de texte.
        Image hitArea = viewportGO.GetComponent<Image>();
        if (hitArea == null) hitArea = viewportGO.AddComponent<Image>();
        hitArea.color = new Color(0f, 0f, 0f, 0f);
        hitArea.raycastTarget = true;

        // Le texte devient le contenu : ancré en haut, hauteur = hauteur préférée.
        if (textRT.parent != dialogueViewport)
            textRT.SetParent(dialogueViewport, false);
        textRT.anchorMin = new Vector2(0f, 1f);
        textRT.anchorMax = new Vector2(1f, 1f);
        textRT.pivot = new Vector2(0.5f, 1f);
        textRT.anchoredPosition = Vector2.zero;
        textRT.sizeDelta = new Vector2(-(textScrollbarWidth + 4f), textRT.sizeDelta.y);
        textRT.localScale = Vector3.one;

        ContentSizeFitter fitter = textRT.GetComponent<ContentSizeFitter>();
        if (fitter == null) fitter = textRT.gameObject.AddComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        // Taille de police conservée ; pas d'auto-size.
        dialogueText.alignment = TextAlignmentOptions.TopLeft;
        dialogueText.overflowMode = TextOverflowModes.Overflow;
        dialogueText.enableAutoSizing = false;
        Vector4 m = dialogueText.margin;
        dialogueText.margin = new Vector4(m.x, TextFadePx, m.z, TextFadePx);

        // Barre de défilement fine (masquée automatiquement si tout tient)
        Scrollbar scrollbar = BuildDialogueScrollbar(dialogueViewport);

        dialogueScroll = viewportGO.GetComponent<ScrollRect>();
        if (dialogueScroll == null) dialogueScroll = viewportGO.AddComponent<ScrollRect>();
        dialogueScroll.content = textRT;
        dialogueScroll.viewport = dialogueViewport;
        dialogueScroll.horizontal = false;
        dialogueScroll.vertical = true;
        dialogueScroll.movementType = ScrollRect.MovementType.Clamped;
        dialogueScroll.inertia = false;
        dialogueScroll.scrollSensitivity = textScrollSensitivity;
        dialogueScroll.verticalScrollbar = scrollbar;
        dialogueScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;

        lastLaidOutText = null;
        UpdateTextViewportBounds();
    }

    Scrollbar BuildDialogueScrollbar(RectTransform parent)
    {
        const string scrollbarName = "DialogueTextScrollbar";
        Transform existing = parent.Find(scrollbarName);
        if (existing != null && existing.GetComponent<Scrollbar>() != null)
            return existing.GetComponent<Scrollbar>();

        return UIThemeApplier.CreateVerticalScrollbar(parent, textScrollbarWidth, scrollbarName);
    }

    /// <summary>
    /// Ajuste les bornes du viewport pour qu'il ne chevauche aucun élément
    /// actif ancré en haut (nom, X, historique) ou en bas (input, bannière
    /// d'autocomplétion, boutons Accepter/Refuser/Livrer). Retourne true si
    /// les bornes ont changé.
    /// </summary>
    bool UpdateTextViewportBounds()
    {
        if (dialogueViewport == null) return false;
        RectTransform panelRT = dialoguePanel.transform as RectTransform;
        if (panelRT == null) return false;

        float topReserve = 0f;
        float bottomReserve = 0f;

        for (int i = 0; i < panelRT.childCount; i++)
        {
            RectTransform child = panelRT.GetChild(i) as RectTransform;
            if (child == null || child == dialogueViewport || !child.gameObject.activeSelf)
                continue;

            float height = child.rect.height;
            if (child.anchorMin.y >= 0.99f && child.anchorMax.y >= 0.99f)
            {
                // Ancré en haut : distance du bord bas de l'élément au haut du panel
                float distFromTop = -child.anchoredPosition.y + child.pivot.y * height;
                topReserve = Mathf.Max(topReserve, distFromTop);
            }
            else if (child.anchorMin.y <= 0.01f && child.anchorMax.y <= 0.01f)
            {
                // Ancré en bas : hauteur du bord haut de l'élément
                float top = child.anchoredPosition.y + (1f - child.pivot.y) * height;
                bottomReserve = Mathf.Max(bottomReserve, top);
            }
        }

        Vector2 newMin = new Vector2(textAreaLeftInset, bottomReserve + textAreaGap);
        Vector2 newMax = new Vector2(-textAreaRightInset, -(topReserve + textAreaGap));

        if ((dialogueViewport.offsetMin - newMin).sqrMagnitude < 0.01f &&
            (dialogueViewport.offsetMax - newMax).sqrMagnitude < 0.01f)
            return false;

        dialogueViewport.offsetMin = newMin;
        dialogueViewport.offsetMax = newMax;
        return true;
    }

    /// <summary>
    /// Démarre un dialogue avec un NPC (toujours en IA)
    /// </summary>
    public void StartDialogue(NPCData npcData)
    {
        currentNPC = npcData;

        // Sans IA configurée (pas de clé), le dialogue s'ouvre quand même : le PNJ répond par une
        // phrase de repli courte (AIDialogueManager.UseFallback, lot cle_hote).
        if (AIDialogueManager.Instance == null)
        {
            ShowAPIError();
            return;
        }

        // Log la première rencontre avec ce NPC dans le Journal d'Aventure
        if (npcData != null && AdventureJournalIntegration.IsFirstTime("npc_" + npcData.name))
        {
            AdventureJournalExtensions.LogFirstMeeting(npcData);
            AdventureJournalIntegration.MarkAsDone("npc_" + npcData.name);
        }
        
        // IMPORTANT : on vide AVANT d'activer le panel, sinon le panel
        // s'affiche brièvement avec l'ancien dialogue (le clear arrive trop
        // tard, après la 1re layout pass de Unity).
        dialogueText.text = "";
        currentFullText = "";
        isCurrentlyDisplaying = false;

        // Affiche le nom du NPC avec sa couleur (avant activation aussi).
        npcNameText.text = TextFormatter.FormatName(currentNPC.name);
        npcNameText.color = GetNPCColor(currentNPC.name);
        // Top accent line in the NPC's colour: who is speaking reads at a glance.
        UIThemeApplier.SetAccentColor((RectTransform)dialoguePanel.transform, npcNameText.color, top: true);

        if (UnifiedUIManager.Instance != null)
        {
            UnifiedUIManager.Instance.NavigateTo(UnifiedUIPanelNames.Dialogue);
        }
        else
        {
            dialoguePanel.SetActive(true);
        }

        // Affiche le bouton historique si on a déjà parlé à ce NPC
        UpdateHistoryButtonVisibility();
        currentShop = FindShopOf(currentNPC);
        UpdateShopButton();
        UpdateHealButton();
        
        // Active les éléments d'interface
        // (a hand-in button left by a dialogue closed without using it never shows at the next NPC)
        ClearPendingHandIn();
        handInLine = null;
        SetAIElementsVisibility(true);
        SetQuestButtonsVisibility(false);

        // Reset le flag d'envoi
        isSendingMessage = false;
        
        // Focus sur l'input
        if (playerInputField != null)
        {
            playerInputField.Select();
            playerInputField.ActivateInputField();
        }
        
        // Désactive les contrôles du joueur
        PlayerRegistry.Local?.EnableControls(false);
        
        // Démarre la conversation IA
        AIDialogueManager.Instance.StartAIConversation(npcData);
    }
    
    /// <summary>
    /// Appelé par l'AIDialogueManager pour afficher le message de bienvenue
    /// </summary>
    public void StartAIDialogue(NPCData npcData, string aiWelcomeMessage)
    {
        // Plus besoin de cette distinction, on utilise toujours StartDialogue
        // Mais on garde cette méthode pour la compatibilité avec AIDialogueManager
        // (a hand-in button shown before the welcome came back keeps its line under it)
        string after = string.IsNullOrEmpty(handInLine) ? "" : "\n\n" + handInLine;
        handInLine = null;
        ShowText(aiWelcomeMessage + TurnInFooter() + after);
    }
    
    /// <summary>
    /// Affiche une erreur API
    /// </summary>
    void ShowAPIError()
    {
        if (UnifiedUIManager.Instance != null)
        {
            UnifiedUIManager.Instance.NavigateTo(UnifiedUIPanelNames.Dialogue);
        }
        else
        {
            dialoguePanel.SetActive(true);
        }
        
        Color errorColor = UITheme.Current.accentError;
        npcNameText.text = "ERREUR SYSTÈME";
        npcNameText.color = errorColor;
        UIThemeApplier.SetAccentColor((RectTransform)dialoguePanel.transform, errorColor, top: true);

        dialogueText.text = $"<color=#{UIThemeApplier.Hex(errorColor)}>Le dialogue n'est pas disponible pour l'instant.\n\n" +
                          "Vérifiez Options › Intelligence artificielle.</color>";
        
        // Cache tous les boutons sauf fermer
        SetAIElementsVisibility(false);
        SetQuestButtonsVisibility(false);
        if (deliverButton != null) deliverButton.gameObject.SetActive(false);
        if (historyButton != null) historyButton.gameObject.SetActive(false);
        if (shopButton != null) shopButton.gameObject.SetActive(false);
        if (healButton != null) healButton.gameObject.SetActive(false);
    }
    
    void SetAIElementsVisibility(bool visible)
    {
        if (playerInputField != null)
        {
            playerInputField.gameObject.SetActive(visible);
            // Garde-fou : un ShowLoadingState(true) ayant ete interrompu
            // (F9 load pendant une attente IA, fermeture forcee, DevConsole
            // qui a laisse interactable=false) pouvait laisser l'input
            // bloque. On le re-active explicitement chaque fois que le
            // panel s'affiche.
            if (visible)
                playerInputField.interactable = true;
        }
        if (sendButton != null)
        {
            sendButton.gameObject.SetActive(visible);
            // S'assurer que le bouton est interactable quand il est visible
            if (visible)
                sendButton.interactable = true;
        }
        if (loadingIndicator != null)
            loadingIndicator.SetActive(false);
    }
    
    void SetQuestButtonsVisibility(bool visible)
    {
        if (acceptQuestButton != null)
            acceptQuestButton.gameObject.SetActive(visible);
        
        if (declineQuestButton != null)
            declineQuestButton.gameObject.SetActive(visible);
    }
    
    public void ShowText(string text)
    {
        if (isCurrentlyDisplaying)
        {
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.UI)) Debug.Log("[UI] ShowText ignoré - déjà en cours d'affichage");
            return;
        }

        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.UI)) Debug.Log($"[UI] ShowText appelé avec: {text}");
        
        StopAllCoroutines();
        isCurrentlyDisplaying = true;
        
        currentFullText = text;
        
        // Colore le texte si c'est une réplique du NPC
        string coloredText = ColorizeNPCText(text);
        dialogueText.text = coloredText;
        
        isCurrentlyDisplaying = false;

        // Every line shown (welcome, player message, reply) is already in the
        // NPC's history: the button must appear during the first conversation,
        // not only when the player talks to the NPC again.
        UpdateHistoryButtonVisibility();
        UpdateShopButton();
        UpdateHealButton();

        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.UI)) Debug.Log($"[UI] Texte affiché: {coloredText}");
    }
    
    string ColorizeNPCText(string text)
    {
        // The player's own line ("Vous: ...") in the muted theme colour.
        const string playerPrefix = "Vous:";
        if (text != null && text.StartsWith(playerPrefix))
        {
            string mutedHex = UIThemeApplier.Hex(UITheme.Current.textMuted);
            text = $"<color=#{mutedHex}><b>Vous :</b></color>" + text.Substring(playerPrefix.Length);
        }

        // The header already shows who speaks: drop the leading « Name: » of
        // the NPC's own line (the history keeps it, several speakers follow).
        text = StripLeadingNPCName(text);

        if (currentNPC != null && text.Contains($"{currentNPC.name}:"))
        {
            string formattedName = TextFormatter.FormatName(currentNPC.name);
            Color npcColor = GetNPCColor(currentNPC.name);
            string hexColor = ColorUtility.ToHtmlStringRGB(npcColor);
            
            string coloredText = text.Replace(
                $"{currentNPC.name}:", 
                $"<color=#{hexColor}>{formattedName}:</color>"
            );
            
            return coloredText;
        }
        
        return text;
    }
    
    /// <summary>
    /// Removes the « Name: » prefix (raw or formatted name, repeated if the
    /// model echoed it) at the start of the current NPC's line.
    /// </summary>
    string StripLeadingNPCName(string text)
    {
        if (currentNPC == null || string.IsNullOrEmpty(text)) return text;
        string raw = currentNPC.name + ":";
        string formatted = TextFormatter.FormatName(currentNPC.name) + ":";
        bool stripped = true;
        while (stripped)
        {
            stripped = false;
            string trimmed = text.TrimStart();
            foreach (string prefix in new[] { raw, formatted })
            {
                if (trimmed.StartsWith(prefix, System.StringComparison.OrdinalIgnoreCase)
                    && trimmed.Length > prefix.Length)
                {
                    text = trimmed.Substring(prefix.Length).TrimStart();
                    stripped = true;
                    break;
                }
            }
        }
        return text;
    }
    
    public void ShowLoadingState(bool isLoading)
    {
        if (loadingIndicator != null)
            loadingIndicator.SetActive(isLoading);
        
        // Gestion du bouton et de l'input pendant le chargement
        if (isLoading)
        {
            // Désactiver pendant le chargement
            if (sendButton != null)
                sendButton.interactable = false;
            
            if (playerInputField != null)
                playerInputField.interactable = false;
        }
        else
        {
            // Réactiver après le chargement
            isSendingMessage = false; // Reset le flag
            
            if (sendButton != null)
                sendButton.interactable = true;
                
            if (playerInputField != null)
            {
                playerInputField.interactable = true;
                // Remettre le focus sur l'input
                playerInputField.Select();
                playerInputField.ActivateInputField();
            }
        }
    }
    
    void SendPlayerMessage()
    {
        if (isSendingMessage) return;
        
        if (playerInputField != null && !string.IsNullOrEmpty(playerInputField.text.Trim()))
        {
            isSendingMessage = true;
            
            string playerMessage = playerInputField.text.Trim();
            
            // Sauvegarde le message du joueur
            if (AIDialogueManager.Instance != null)
            {
                AIDialogueManager.Instance.SaveMessageToHistory(currentNPC.name, playerMessage, true);
            }
            
            // Affiche le message du joueur dans l'interface
            string displayText = $"Vous: {playerMessage}\n\n{currentNPC.name} réfléchit...";
            ShowText(displayText);
            
            // Clear input ET remet le focus
            playerInputField.text = "";
            playerInputField.Select();
            playerInputField.ActivateInputField();
            
            // Demande une réponse à l'IA
            if (AIDialogueManager.Instance != null)
            {
                AIDialogueManager.Instance.ContinueAIConversation(currentNPC, playerMessage);
            }
            else
            {
                ShowText("Erreur: Système IA non disponible.");
                isSendingMessage = false;
            }
            
            // NOTE: Le flag isSendingMessage sera réinitialisé par ShowLoadingState(false)
            // quand l'IA aura répondu
        }
    }
    
    IEnumerator RefocusInput()
    {
        yield return null;
        
        if (playerInputField != null && dialoguePanel.activeInHierarchy)
        {
            playerInputField.Select();
            playerInputField.ActivateInputField();
        }
    }
    
    public void ShowAIResponse(string aiResponse)
    {
        ShowText(aiResponse);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.UI)) Debug.Log($"[UI] Affichage réponse IA: {aiResponse}");
    }
    
    // SYSTÈME DE CONFIRMATION DES QUÊTES
    public void SetPendingQuests(List<QuestToken> quests, string giverName)
    {
        pendingQuests.Clear();
        pendingQuests.AddRange(quests);
        questGiverName = giverName;
        
        if (quests.Count > 0)
        {
            // CACHE les éléments d'input IA et AFFICHE les boutons de quête
            SetAIElementsVisibility(false);
            SetQuestButtonsVisibility(true);
            
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.UI)) Debug.Log($"[UI] Quêtes en attente de confirmation: {quests.Count}");
            
            // Affiche un message d'information
            string questHex = UIThemeApplier.Hex(UITheme.Current.accentQuest);
            string questInfo = $"\n\n<color=#{questHex}><b>MISSION PROPOSÉE</b></color>\n";
            foreach (QuestToken quest in quests)
            {
                // Phrase construite depuis les champs du token (zone réelle
                // résolue, noms formatés un à un, accord de la quantité) —
                // et non FormatName() sur la phrase entière, qui title-casait
                // les mots de liaison (« Dans ») et affichait la zone brute.
                questInfo += $"• {QuestTokenDetector.BuildDisplaySummary(quest)}\n";
                LogMission(DialogueHistoryMarks.Proposed, QuestTokenDetector.BuildDisplaySummary(quest));
            }
            questInfo += "\nAcceptez-vous cette mission ?";
            
            ShowText(currentFullText + questInfo);
        }
    }
    
    void AcceptQuests()
    {
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.UI)) Debug.Log("[UI] ✅ Joueur accepte les quêtes");
        
        // Crée les quêtes
        int proposed = pendingQuests.Count;
        int created = 0;
        if (QuestManager.Instance != null)
        {
            foreach (QuestToken quest in pendingQuests)
            {
                bool success = QuestManager.Instance.CreateQuestFromToken(quest, questGiverName);
                if (success)
                {
                    created++;
                    LogMission(DialogueHistoryMarks.Accepted, QuestTokenDetector.BuildDisplaySummary(quest));
                    if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Quest)) Debug.Log($"[QUEST] ✅ Quête créée: {quest.description}");

                    // Log l'acceptation de la quête dans le Journal d'Aventure
                    AdventureJournalExtensions.LogQuestAccepted(quest.description, questGiverName);
                }
            }
        }
        
        ClearPendingQuests();
        
        // REAFFICHE les éléments IA après acceptation
        SetAIElementsVisibility(true);
        
        ShowText(currentNPC.name + ": " + AcceptanceMessage(proposed, created));
        
        // Reset le flag
        isSendingMessage = false;
        
        // Remet le focus sur l'input
        if (playerInputField != null)
        {
            playerInputField.Select();
            playerInputField.ActivateInputField();
        }
    }
    
    /// <summary>
    /// NPC line after [A]: reflects what QuestManager actually created (it
    /// refuses duplicates), instead of always claiming every mission is active.
    /// </summary>
    static string AcceptanceMessage(int proposed, int created)
    {
        if (created <= 0)
            return proposed > 1
                ? "Ah... vous vous occupez déjà de tout cela, il me semble. Revenez me voir une fois ces missions terminées."
                : "Ah... vous vous occupez déjà de cette mission, il me semble. Revenez me voir une fois qu'elle sera terminée.";
        if (created < proposed)
            return "Entendu. Certaines de ces missions sont déjà dans votre journal ; les autres sont maintenant actives. Bonne chance !";
        return created > 1
            ? "Parfait ! Vos missions sont maintenant actives. Bonne chance !"
            : "Parfait ! Votre mission est maintenant active. Bonne chance !";
    }

    void DeclineQuests()
    {
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.UI)) Debug.Log("[UI] ❌ Joueur refuse les quêtes");
        foreach (QuestToken quest in pendingQuests)
            LogMission(DialogueHistoryMarks.Declined, QuestTokenDetector.BuildDisplaySummary(quest));
        ClearPendingQuests();
        
        // REAFFICHE les éléments IA après refus
        SetAIElementsVisibility(true);
        
        ShowText(currentNPC.name + ": Très bien, revenez me voir si vous changez d'avis.");
        
        // Reset le flag
        isSendingMessage = false;
        
        // Remet le focus sur l'input
        if (playerInputField != null)
        {
            playerInputField.Select();
            playerInputField.ActivateInputField();
        }
    }
    
    /// <summary>Mission line in the NPC's history (F7 BUG-20261218-105359, see <see cref="DialogueHistoryMarks"/>).</summary>
    void LogMission(string label, string text)
    {
        if (currentNPC != null) DialogueHistoryMarks.Log(currentNPC.name, label, text);
    }

    /// <summary>Same, « Mission rendue » with the journal's description of <paramref name="questId"/> (read before it is completed).</summary>
    void LogHandIn(string questId)
    {
        JournalQuest quest = !string.IsNullOrEmpty(questId) && QuestJournal.Instance != null ? QuestJournal.Instance.GetQuest(questId) : null;
        if (quest != null) LogMission(DialogueHistoryMarks.HandedIn, quest.description);
    }

    void ClearPendingQuests()
    {
        pendingQuests.Clear();
        questGiverName = "";
        SetQuestButtonsVisibility(false);
    }
    
    Color GetNPCColor(string npcName)
    {
        NPC[] allNPCs = FindObjectsByType<NPC>(FindObjectsSortMode.None);
        
        foreach (NPC npc in allNPCs)
        {
            if (npc.npcName == npcName)
            {
                return UIThemeApplier.ReadableOnDark(npc.npcColor); // legible on the dark panel
            }
        }
        
        return Color.white;
    }
    
    // SYSTEME DE LIVRAISON
    public void ShowDeliveryButton(string questId, string packageName)
    {
        pendingDeliveryQuestId = questId;
        pendingDeliveryPackage = packageName;
        
        SetDeliverButton("Livrer le colis");

        // Cache les éléments IA
        SetAIElementsVisibility(false);
    }

    /// <summary>
    /// « Rendre la mission » for a quest of <paramref name="giver"/> with every objective done and nothing
    /// to take (GUIDED, EXPLORE, TALK, INTERACT, OBSERVE, ESCORT): replaces the in-world « [F] » key.
    /// </summary>
    public void ShowQuestTurnInButton(NPC giver, string questId)
    {
        if (giver == null || string.IsNullOrEmpty(questId) || !IsDialogueOpen()) return;
        pendingTurnInNpc = giver;
        pendingTurnInQuestId = questId;
        SetDeliverButton("Rendre la mission");
        SetAIElementsVisibility(false);
        SetQuestButtonsVisibility(false);
        // The welcome may already be on screen (cached one): the mission line goes under it now,
        // otherwise StartAIDialogue adds it under the welcome when it comes back.
        bool waiting = loadingIndicator != null && loadingIndicator.activeInHierarchy;
        if (!waiting && !string.IsNullOrEmpty(currentFullText)) ShowText(currentFullText + TurnInFooter());
    }

    /// <summary>Line under the NPC's reply while a finished mission waits to be handed in, else empty.</summary>
    string TurnInFooter()
    {
        if (string.IsNullOrEmpty(pendingTurnInQuestId) || QuestJournal.Instance == null) return "";
        JournalQuest quest = QuestJournal.Instance.GetQuest(pendingTurnInQuestId);
        if (quest == null) return "";
        string questHex = UIThemeApplier.Hex(UITheme.Current.accentQuest);
        return $"\n\n<color=#{questHex}><b>MISSION ACCOMPLIE</b></color>\n• {quest.description}";
    }

    void SetDeliverButton(string verb)
    {
        if (deliverButton == null) return;
        deliverButton.gameObject.SetActive(true);
        deliverVerb = verb;
        var buttonText = deliverButton.GetComponentInChildren<TextMeshProUGUI>();
        if (buttonText != null) buttonText.text = $"{verb}  [{GameInput.Label(GameAction.MenuY, "A")}]";
    }

    // ----- Keys on the quest buttons: A / R with the keyboard, Y / X with the pad (BUG-20261218-151911) -----
    string deliverVerb;
    static string AcceptLabel => $"Accepter  [{GameInput.Label(GameAction.MenuY, "A")}]";
    static string DeclineLabel => $"Refuser  [{GameInput.Label(GameAction.MenuX, "R")}]";

    void OnEnable() => GameInput.DeviceChanged += RefreshKeyLabels;
    void OnDisable() => GameInput.DeviceChanged -= RefreshKeyLabels;

    void RefreshKeyLabels()
    {
        SetButtonLabel(acceptQuestButton, AcceptLabel);
        SetButtonLabel(declineQuestButton, DeclineLabel);
        if (deliverButton != null && deliverButton.gameObject.activeSelf && deliverVerb != null) SetDeliverButton(deliverVerb);
    }

    static void SetButtonLabel(Button button, string label)
    {
        var text = button != null ? button.GetComponentInChildren<TextMeshProUGUI>(true) : null;
        if (text != null) text.text = label;
    }

    void ClearPendingHandIn()
    {
        pendingDeliveryQuestId = "";
        pendingDeliveryPackage = "";
        pendingFetchQuestId = "";
        pendingFetchObjectName = "";
        pendingFetchQuantity = 0;
        pendingTurnInQuestId = "";
        pendingTurnInNpc = null;
        if (deliverButton != null) deliverButton.gameObject.SetActive(false);
    }
    
    public void ShowFetchQuestButton(string questId, string objectName, int quantity)
    {
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.UI)) Debug.Log($"[UI] ShowFetchQuestButton appelé: {objectName} x{quantity}");
        
        pendingFetchQuestId = questId;
        pendingFetchObjectName = objectName;
        pendingFetchQuantity = quantity;
        
        SetDeliverButton("Remettre les objets");
        
        // Cache les éléments IA
        SetAIElementsVisibility(false);
        SetQuestButtonsVisibility(false);
    }
    
    void DeliverPackage()
    {
        // Gestion des quêtes DELIVERY
        if (!string.IsNullOrEmpty(pendingDeliveryQuestId))
        {
            LogHandIn(pendingDeliveryQuestId);
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Quest)) Debug.Log($"[QUEST] 🚚 Livraison du colis via UI: {pendingDeliveryPackage}");
            
            QuestObject[] allQuestObjects = FindObjectsByType<QuestObject>(FindObjectsSortMode.None);
            foreach (QuestObject qo in allQuestObjects)
            {
                if (qo.questId == pendingDeliveryQuestId && qo.isDeliveryTarget)
                {
                    qo.HandleDeliveryFromUI();
                    break;
                }
            }
            
            ShowHandInLine($"{TextFormatter.FormatName(currentNPC.name)}: Parfait ! Merci pour cette livraison rapide. Votre travail est apprécié !");
        }
        // Gestion des quêtes FETCH
        else if (!string.IsNullOrEmpty(pendingFetchQuestId))
        {
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Quest)) Debug.Log($"[QUEST] 📦 Remise des objets via UI: {pendingFetchObjectName} x{pendingFetchQuantity}");
            
            // Objets de la quête d'abord, puis la viande chassée pour une quête de viande (FetchItems).
            bool success = FetchItems.TryRemove(pendingFetchObjectName, pendingFetchQuantity, pendingFetchQuestId);
            
            if (success)
            {
                LogHandIn(pendingFetchQuestId);
                QuestJournal.Instance.CompleteQuest(pendingFetchQuestId);
                
                if (QuestManager.Instance != null)
                {
                    QuestManager.Instance.PlayQuestCompleteSoundPublic();
                    QuestManager.Instance.CleanupCompletedQuest(pendingFetchQuestId);
                }
                
                ShowHandInLine(GetFetchQuestCompletionMessage());
            }
            else
            {
                Debug.LogError("❌ Erreur lors du retrait des objets de l'inventaire");
                ShowText($"{currentNPC.name}: Il semble y avoir un problème... Avez-vous bien tous les objets ?");
            }
        }
        // Finished mission with nothing to take (GUIDED, EXPLORE, TALK...)
        else if (!string.IsNullOrEmpty(pendingTurnInQuestId))
        {
            string questId = pendingTurnInQuestId;
            NPC giver = pendingTurnInNpc;
            pendingTurnInQuestId = "";          // the footer no longer follows the reply
            string handedIn = QuestJournal.Instance != null && QuestJournal.Instance.GetQuest(questId) != null
                ? QuestJournal.Instance.GetQuest(questId).description : null;
            string line = NPCQuestTurnIn.CompleteInDialogue(giver, questId);
            if (line != null) { ShowHandInLine(line); if (handedIn != null) LogMission(DialogueHistoryMarks.HandedIn, handedIn); }
            else if (currentNPC != null)
                ShowText($"{TextFormatter.FormatName(currentNPC.name)}: Hmm... il reste encore à faire, il me semble.");
        }

        // Cache le bouton, réaffiche l'input, reset
        ClearPendingHandIn();
        SetAIElementsVisibility(true);

        // Reset le flag
        isSendingMessage = false;
        
        // Remet le focus sur l'input
        if (playerInputField != null)
        {
            playerInputField.Select();
            playerInputField.ActivateInputField();
        }
    }
    
    /// <summary>
    /// Shows the giver's hand-in line. A welcome still on its way would replace it: it is kept and shown
    /// again under the welcome (BACKLOG 1094, every hand-in: mission, FETCH, DELIVERY).
    /// </summary>
    void ShowHandInLine(string line)
    {
        if (loadingIndicator != null && loadingIndicator.activeInHierarchy) handInLine = line;
        ShowText(line);
    }

    string GetFetchQuestCompletionMessage()
    {
        if (currentNPC == null) return "Merci !";
        
        string formattedNPCName = TextFormatter.FormatName(currentNPC.name);
        // Common noun, lower case and agreed with the quantity; no article (the gender of an AI-made item is unknown).
        int quantity = Mathf.Max(1, pendingFetchQuantity);
        string item = QuestTokenDetector.InflectFrenchNoun(TextFormatter.FormatName(pendingFetchObjectName).ToLowerInvariant(), quantity);

        // L'IA devrait gérer ces messages, mais on garde un fallback minimal
        return $"{formattedNPCName}: Excellent ! C'est exactement ce qu'il me fallait : {quantity} {item}. Merci !";
    }
    
    // ───────── « Soigner »: a villager bitten in a night raid, dressed with a bandage (NPCInjuries) ─────────

    Button healButton;

    /// <summary>« Soigner » left of « Boutique » / « Historique » while the NPC is wounded and not dressed yet.</summary>
    void UpdateHealButton()
    {
        bool show = currentNPC != null && NPCInjuries.NeedsBandage(currentNPC.name);
        if (!show)
        {
            if (healButton != null) healButton.gameObject.SetActive(false);
            return;
        }
        if (healButton == null)
        {
            Transform header = historyButton != null ? historyButton.transform.parent
                             : closeButton != null ? closeButton.transform.parent : dialoguePanel.transform;
            healButton = UITheme.Current.CreateButton(header, "Soigner", UIButtonKind.Secondary);
            healButton.name = "HealButton";
            healButton.onClick.AddListener(() =>
            {
                if (currentNPC != null && NPCInjuries.BandageByPlayer(currentNPC.name)) UpdateHealButton();
            });
        }
        bool historyShown = historyButton != null && historyButton.gameObject.activeSelf;
        bool shopShown = shopButton != null && shopButton.gameObject.activeSelf;
        float right = (historyShown ? -190f : -62f) - (shopShown ? 128f : 0f);
        Vector2 topRight = Vector2.one;
        UIThemeApplier.Place((RectTransform)healButton.transform, topRight, topRight, topRight,
            new Vector2(right, -14f), new Vector2(110f, HeaderButtonHeight));
        healButton.gameObject.SetActive(true);
    }

    // ───────── « Boutique » tab: an NPC with a shop opens it from the dialogue header ─────────

    Button shopButton;
    Shop currentShop;

    static Shop FindShopOf(NPCData npc)
    {
        if (npc == null || string.IsNullOrEmpty(npc.name)) return null;
        foreach (NPC n in FindObjectsByType<NPC>(FindObjectsSortMode.None))
            if (n.npcName == npc.name) return n.GetComponent<Shop>();
        return null;
    }

    /// <summary>« Boutique » left of « Historique » (or in its place when hidden) while the NPC sells something.</summary>
    void UpdateShopButton()
    {
        bool trading = currentShop != null && currentShop.IsTrading;   // hidden while locked (guided-start mentor)
        bool has = trading || (currentShop != null && currentShop.Buys);   // else « Vendre »: it buys its trade's goods (BUG-20261217-221533)
        if (!has)
        {
            if (shopButton != null) shopButton.gameObject.SetActive(false);
            return;
        }
        if (shopButton == null)
        {
            Transform header = historyButton != null ? historyButton.transform.parent
                             : closeButton != null ? closeButton.transform.parent : dialoguePanel.transform;
            shopButton = UITheme.Current.CreateButton(header, "Boutique", UIButtonKind.Secondary);
            shopButton.name = "ShopButton";
            shopButton.onClick.AddListener(() => { if (currentShop != null) ShopUI.Open(currentShop, sell: !currentShop.IsTrading); });
        }
        var shopLabel = shopButton.GetComponentInChildren<TextMeshProUGUI>(true);
        if (shopLabel != null) shopLabel.text = trading ? "Boutique" : "Vendre";
        bool historyShown = historyButton != null && historyButton.gameObject.activeSelf;
        Vector2 topRight = Vector2.one;
        UIThemeApplier.Place((RectTransform)shopButton.transform, topRight, topRight, topRight,
            new Vector2(historyShown ? -190f : -62f, -14f), new Vector2(110f, HeaderButtonHeight));
        shopButton.gameObject.SetActive(true);
    }

    void UpdateHistoryButtonVisibility()
    {
        if (historyButton != null && AIDialogueManager.Instance != null && currentNPC != null)
        {
            // At least one line exchanged with this NPC, current conversation included.
            bool hasHistory = AIDialogueManager.Instance.HasSpokenToNPC(currentNPC.name);
            historyButton.gameObject.SetActive(hasHistory);
        }
    }
    
    void ShowConversationHistory()
    {
        if (AIDialogueManager.Instance != null && currentNPC != null)
        {
            ConversationHistory history = AIDialogueManager.Instance.GetConversationHistory(currentNPC.name);
            
            if (history != null && history.messages.Count > 0)
            {
                if (UnifiedUIManager.Instance != null)
                {
                    UnifiedUIManager.Instance.NavigateTo(UnifiedUIPanelNames.DialogueHistory);
                }
                else
                {
                    dialoguePanel.SetActive(false);
                    historyPanel.SetActive(true);
                }
                
                UITheme theme = UITheme.Current;
                string historyContent = $"<size={theme.headingSize}><b>Historique avec <color=#{UIThemeApplier.Hex(GetNPCColor(currentNPC.name))}>{TextFormatter.FormatName(currentNPC.name)}</color></b></size>\n\n";
                string separator = $"<color=#{UIThemeApplier.Hex(theme.textMuted)}60>────────────────────</color>\n";

                for (int i = 0; i < history.messages.Count; i++)
                {
                    string message = history.messages[i];
                    if (DialogueHistoryMarks.TryFormat(message, out string missionLine)) message = missionLine;
                    if (i > 0)
                        historyContent += separator;
                    historyContent += message + "\n\n";
                }
                
                historyText.text = historyContent;
                
                Canvas.ForceUpdateCanvases();
                
                ScrollRect scrollRect = historyPanel.GetComponentInChildren<ScrollRect>();
                if (scrollRect != null)
                {
                    scrollRect.verticalNormalizedPosition = 1f;
                }
            }
        }
    }
    
    void CloseHistory()
    {
        if (UnifiedUIManager.Instance != null)
        {
            UnifiedUIManager.Instance.NavigateBack();
        }
        else
        {
            if (historyPanel != null)
                historyPanel.SetActive(false);
            if (dialoguePanel != null)
                dialoguePanel.SetActive(true);
        }
    }
    
    IEnumerator AnimateButtonPress(Button button)
    {
        if (button != null)
        {
            ColorBlock colors = button.colors;
            Color normalColor = colors.normalColor;
            
            button.targetGraphic.color = colors.pressedColor;
            yield return new WaitForSeconds(0.1f);
            button.targetGraphic.color = normalColor;
        }
    }
    
    /// <summary>The dialogue is open when its panel shows AND the navigation agrees: a panel left
    /// active while UnifiedUIManager is back in the game no longer blocks [B] (BUG-20261217-224306).</summary>
    public bool IsDialogueOpen()
    {
        if (dialoguePanel == null || !dialoguePanel.activeInHierarchy) return false;
        var ui = UnifiedUIManager.Instance;
        return ui == null || ui.CurrentPanelName == UnifiedUIPanelNames.Dialogue;
    }

    /// <summary>
    /// The dialogue goes on: shown, or covered by a panel opened over it that gives it back (history, bug report F7).
    /// The network lock, the « listen » view and the wait for a busy NPC follow this, not <see cref="IsDialogueOpen"/>:
    /// a covered panel used to end them silently (F7 BUG-20261218-205322, lot mp_dialogue3).
    /// </summary>
    public bool IsDialogueOngoing()
    {
        if (dialoguePanel == null) return false;
        var ui = UnifiedUIManager.Instance;
        return ui == null ? dialoguePanel.activeInHierarchy : ui.IsOpenOrCovered(UnifiedUIPanelNames.Dialogue);
    }

    // ----- End of a dialogue by any path (lot mp_dialogue3) -----
    bool talkOngoing;   // IsDialogueOngoing at the previous frame

    /// <summary>
    /// ESC / pad B / CloseAllPanels leave the dialogue through UnifiedUIManager, without <see cref="CloseDialogue"/>:
    /// the NPC stayed halted and its name hidden. Same end as the X button, whatever closed it.
    /// </summary>
    void WatchDialogueEnd()
    {
        bool ongoing = IsDialogueOngoing();
        if (talkOngoing && !ongoing) ReleaseTalkers();
        talkOngoing = ongoing;
    }

    /// <summary>
    /// The NPCs halted by a dialogue walk again and show their names (X button, ESC...). Not an NPC another player
    /// of the session is talking to (the host's copy of it stays with that player, lot mp_dialogue3).
    /// </summary>
    void ReleaseTalkers()
    {
        foreach (NPCMovement movement in FindObjectsByType<NPCMovement>(FindObjectsSortMode.None))
        {
            NPC npc = movement.GetComponent<NPC>();
            if (npc != null && NetDialogue.HeldByRemote(npc.npcName)) continue;
            movement.ResumeMovement();
        }
        foreach (NPCNameDisplay nameDisplay in FindObjectsByType<NPCNameDisplay>(FindObjectsSortMode.None))
            nameDisplay.ShowName();
    }

    // ----- Too far apart: the dialogue closes by itself (F7 BUG-20261218-204235, lot mp_dialogue3) -----
    /// <summary>Beyond this horizontal distance (m) between the player and the NPC, the dialogue closes.</summary>
    public const float TalkMaxDistance = 8f;
    const float TalkAwayGraceSeconds = 1.5f;
    float talkAwaySince = -1f;
    NPC talkNpc;

    void WatchTalkDistance()
    {
        if (currentNPC == null || !IsDialogueOpen()) { talkAwaySince = -1f; return; }
        if (talkNpc == null || talkNpc.npcName != currentNPC.name)
        {
            talkNpc = null;
            foreach (NPC n in FindObjectsByType<NPC>(FindObjectsSortMode.None))
                if (n.npcName == currentNPC.name) { talkNpc = n; break; }
        }
        Transform me = PlayerRegistry.LocalTransform;
        if (talkNpc == null || me == null) { talkAwaySince = -1f; return; }
        Vector3 d = talkNpc.transform.position - me.position;
        d.y = 0f;
        if (d.sqrMagnitude <= TalkMaxDistance * TalkMaxDistance) { talkAwaySince = -1f; return; }
        if (talkAwaySince < 0f) { talkAwaySince = Time.unscaledTime; return; }
        if (Time.unscaledTime - talkAwaySince < TalkAwayGraceSeconds) return;
        talkAwaySince = -1f;
        string who = TextFormatter.FormatName(currentNPC.name);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.UI)) Debug.Log($"[UI] Dialogue avec {currentNPC.name} fermé : trop loin ({d.magnitude:0.0} m).");
        CloseDialogue();   // the network lock goes with it (NetDialogue / NetDialogueClient watch the panel)
        if (NotificationManager.Instance != null) NotificationManager.Instance.ShowInfo($"Trop loin de {who} : la conversation s'arrête.");
    }

    /// <summary>Self-heal: a dialogue panel still active while the navigation is in plain gameplay is
    /// stale (closed by a path that skipped HidePanel). Hide it and log, to find that path.</summary>
    void HealStalePanel()
    {
        var ui = UnifiedUIManager.Instance;
        if (ui == null || dialoguePanel == null || !dialoguePanel.activeSelf || ui.IsShowingPanel) return;
        Debug.LogWarning("[UI] DialoguePanel actif alors que l'interface est en jeu : refermé (frame " + Time.frameCount + ")");
        dialoguePanel.SetActive(false);
    }
    
    public void CloseDialogue()
    {
        ClearPendingQuests();
        ClearPendingHandIn();
        handInLine = null;
        
        if (UnifiedUIManager.Instance != null)
        {
            UnifiedUIManager.Instance.NavigateBack();
        }
        else
        {
            dialoguePanel.SetActive(false);
            PlayerRegistry.Local?.EnableControls(true);
        }
        
        // REPREND le mouvement et réaffiche les noms (sauf un PNJ qu'un autre joueur tient, lot mp_dialogue3)
        ReleaseTalkers();
        talkOngoing = false;   // done here: WatchDialogueEnd does not do it again

        // Reset
        SetAIElementsVisibility(false);
        SetQuestButtonsVisibility(false);

        if (loadingIndicator != null)
            loadingIndicator.SetActive(false);

        // Reset le flag
        isSendingMessage = false;

        // Vide le texte pour qu'a la prochaine ouverture le panel ne flashe
        // pas avec l'ancien dialogue. Ceinture+bretelles avec le clear en
        // tete de StartDialogue.
        if (dialogueText != null) dialogueText.text = "";
        currentFullText = "";
    }
}
