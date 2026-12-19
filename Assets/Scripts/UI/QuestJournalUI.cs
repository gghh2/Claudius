using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Quest journal screen (key J), styled with the shared <see cref="UITheme"/>.
/// The panel object comes from the Game scene (registered in UnifiedUIManager
/// as QuestJournal); its legacy content is hidden and the screen is rebuilt
/// at runtime inside it:
/// - left: one scroll list, sections « En cours » (tracked first), « Terminées »,
///   « Abandonnées »; each card shows type, description, zone, progress, reward;
/// - right: the selected mission (objective, zone, giver, progress, reward,
///   Suivre / Abandonner).
/// Presentation only: quest data and actions go through <see cref="QuestJournal"/>.
/// </summary>
public class QuestJournalUI : MonoBehaviour
{
    public static QuestJournalUI Instance { get; private set; }

    [Header("UI Elements")]
    [Tooltip("Panel from the scene (also referenced by UnifiedUIManager). Its children are replaced at runtime.")]
    public GameObject journalPanel;

    // Layout, in theme reference units (the panel itself is GamePanelFrame.Size).
    const float Pad = 24f;
    const float HeaderHeight = 92f;
    const float FooterHeight = 52f;
    const float ListWidth = 540f;
    const float ActiveCardHeight = 112f;
    const float ClosedCardHeight = 70f;
    const float SectionHeight = 34f;

    RectTransform listContent;
    ScrollRect listScroll;
    TextMeshProUGUI summaryText;

    // Detail pane
    GameObject detailRoot;
    TextMeshProUGUI detailEmpty;
    TextMeshProUGUI detailType;
    TextMeshProUGUI detailStatus;
    TextMeshProUGUI detailTitle;
    TextMeshProUGUI detailObjective;
    TextMeshProUGUI detailZone;
    TextMeshProUGUI detailGiver;
    TextMeshProUGUI detailReward;
    TextMeshProUGUI detailProgress;
    GameObject progressRow;
    RectTransform progressFill;
    Button trackButton;
    Button abandonButton;

    bool built;
    JournalQuest selectedQuest;
    Button mapButton;   // « Voir sur la carte » (opens WorldMapUI on the quest target)
    QuestStatus currentTab = QuestStatus.InProgress;

    #region Unity Lifecycle

    void Awake()
    {
        if (Instance == null) Instance = this;
        else Destroy(gameObject);
    }

    void Start()
    {
        EnsureBuilt();
        if (journalPanel != null) journalPanel.SetActive(false);
    }

    #endregion

    #region Public API (used by UnifiedUIManager helpers, QuestJournal, QuestListItem)

    public void OpenJournal()
    {
        if (journalPanel == null) return;
        if (UnifiedUIManager.Instance != null) UnifiedUIManager.Instance.NavigateTo(UnifiedUIPanelNames.QuestJournal);
        else journalPanel.SetActive(true);
    }

    public void CloseJournal()
    {
        if (journalPanel == null || !journalPanel.activeSelf) return;
        if (UnifiedUIManager.Instance != null) UnifiedUIManager.Instance.NavigateBack();
        else journalPanel.SetActive(false);
    }

    /// <summary>
    /// Kept for QuestJournalPanelHelper (called when the panel opens): every
    /// status is now on the same list, the « tab » only picks which section
    /// the list scrolls to (InProgress = top).
    /// </summary>
    public void SwitchTab(QuestStatus status)
    {
        currentTab = status;
        Refresh(resetScroll: true);
    }

    public void RefreshCurrentTab() => Refresh(resetScroll: false);

    public void ShowQuestDetails(JournalQuest quest)
    {
        selectedQuest = quest;
        Refresh(resetScroll: false);
    }

    public bool IsJournalOpen() => journalPanel != null && journalPanel.activeInHierarchy;

    #endregion

    #region Content

    void Refresh(bool resetScroll)
    {
        EnsureBuilt();
        if (!built) return;

        foreach (Transform child in listContent) Destroy(child.gameObject);

        var active = new List<JournalQuest>();
        var completed = new List<JournalQuest>();
        var cancelled = new List<JournalQuest>();
        QuestJournal journal = QuestJournal.Instance;
        if (journal != null)
        {
            active = journal.GetActiveQuests();
            // Tracked mission first.
            active.Sort((a, b) => journal.IsQuestTracked(b.questId).CompareTo(journal.IsQuestTracked(a.questId)));
            completed = journal.GetCompletedQuests();
            completed.Reverse(); // most recent first
            cancelled = journal.GetCancelledQuests();
            cancelled.Reverse();
        }

        // Keep the selection valid; default to the tracked / first active mission.
        if (selectedQuest != null && (journal == null || journal.GetQuest(selectedQuest.questId) == null)) selectedQuest = null;
        if (selectedQuest == null)
        {
            JournalQuest tracked = journal != null ? journal.GetTrackedQuest() : null;
            selectedQuest = tracked ?? (active.Count > 0 ? active[0] : completed.Count > 0 ? completed[0] : cancelled.Count > 0 ? cancelled[0] : null);
        }

        summaryText.text = $"{active.Count} en cours   ·   {completed.Count} terminée{(completed.Count > 1 ? "s" : "")}";

        // Gathering goal of a recipe (PlayerCraftGoal): personal, not a mission, on top.
        PlayerCraftGoal craftGoal = PlayerCraftGoal.LocalActive;
        if (craftGoal != null)
        {
            BuildSection("Objectif de récolte", 1);
            BuildCraftGoalCard(craftGoal);
        }

        BuildSection("En cours", active.Count);
        if (active.Count == 0)
            BuildEmptyLine("Aucune mission en cours. Parlez aux habitants de la planète pour en obtenir.");
        foreach (JournalQuest q in active) BuildCard(q, journal);

        RectTransform completedHeader = null;
        if (completed.Count > 0)
        {
            completedHeader = BuildSection("Terminées", completed.Count);
            foreach (JournalQuest q in completed) BuildCard(q, journal);
        }
        RectTransform cancelledHeader = null;
        if (cancelled.Count > 0)
        {
            cancelledHeader = BuildSection("Abandonnées", cancelled.Count);
            foreach (JournalQuest q in cancelled) BuildCard(q, journal);
        }

        ShowDetails(selectedQuest, journal);

        if (resetScroll)
        {
            LayoutRebuilder.ForceRebuildLayoutImmediate(listContent);
            RectTransform target = currentTab == QuestStatus.Completed ? completedHeader
                                 : currentTab == QuestStatus.Cancelled ? cancelledHeader : null;
            ScrollTo(target);
        }
    }

    void ScrollTo(RectTransform section)
    {
        if (listScroll == null) return;
        float contentH = listContent.rect.height;
        float viewH = listScroll.viewport.rect.height;
        if (section == null || contentH <= viewH) { listScroll.verticalNormalizedPosition = 1f; return; }
        float y = -(section.anchoredPosition.y + section.rect.height * (1f - section.pivot.y)); // top edge, from the content top
        listScroll.verticalNormalizedPosition = 1f - Mathf.Clamp01(y / (contentH - viewH));
    }

    RectTransform BuildSection(string title, int count)
    {
        var theme = UITheme.Current;
        var t = theme.CreateText(listContent, "Section_" + title, UITextRole.Label);
        t.text = $"{title}  <color=#{UIThemeApplier.Hex(theme.textDisabled)}>{count}</color>";
        t.alignment = TextAlignmentOptions.BottomLeft;
        t.margin = new Vector4(4f, 0f, 0f, 4f);
        AddHeight(t.gameObject, SectionHeight);
        return t.rectTransform;
    }

    void BuildEmptyLine(string message)
    {
        var t = UITheme.Current.CreateText(listContent, "Empty", UITextRole.Muted);
        t.text = message;
        t.textWrappingMode = TextWrappingModes.Normal;
        t.alignment = TextAlignmentOptions.TopLeft;
        t.margin = new Vector4(4f, 4f, 4f, 0f);
        AddHeight(t.gameObject, 64f);
    }

    void BuildCard(JournalQuest quest, QuestJournal journal)
    {
        var theme = UITheme.Current;
        bool isActive = quest.status == QuestStatus.InProgress;
        bool tracked = isActive && journal != null && journal.IsQuestTracked(quest.questId);
        bool selected = selectedQuest != null && selectedQuest.questId == quest.questId;
        Color accent = StatusAccent(quest, tracked);

        var card = new GameObject("Quest_" + quest.questId, typeof(RectTransform));
        card.transform.SetParent(listContent, false);
        var bg = card.AddComponent<Image>();
        UIThemeApplier.Card(bg);
        UIThemeApplier.SetAccentColor(bg.rectTransform, accent, top: false);
        AddHeight(card, isActive ? ActiveCardHeight : ClosedCardHeight);

        // Whole card is clickable; the background tint shows hover / selection.
        bg.color = Color.white;
        var button = card.AddComponent<Button>();
        button.targetGraphic = bg;
        Color baseColor = selected ? Shade(theme.cardColor, 1.9f, 1f) : theme.cardColor;
        var colors = button.colors;
        colors.normalColor = baseColor;
        colors.highlightedColor = Shade(baseColor, 1.35f, 1f);
        colors.selectedColor = baseColor;
        colors.pressedColor = Shade(baseColor, 0.85f, 1f);
        colors.colorMultiplier = 1f;
        colors.fadeDuration = theme.buttonFadeDuration;
        button.colors = colors;
        Navigation nav = button.navigation;
        nav.mode = Navigation.Mode.None;
        button.navigation = nav;
        JournalQuest captured = quest;
        button.onClick.AddListener(() => ShowQuestDetails(captured));

        const float inset = 18f;
        // Document icon (32 px), left; the texts start after it.
        Image icon = UIIcons.CreateImage(card.transform, UIIcons.Get(UIIcons.Document), UIIcons.ListSize);
        UIThemeApplier.Place(icon.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
            new Vector2(inset, 0f), new Vector2(UIIcons.ListSize, UIIcons.ListSize));
        float textLeft = inset + UIIcons.ListSize + 12f;

        // Top line: type (+ « Suivie ») on the left, reward on the right.
        var type = theme.CreateText(card.transform, "Type", UITextRole.Label);
        type.color = accent;
        type.text = TypeLabel(quest.questType) + (tracked ? $"   <color=#{UIThemeApplier.Hex(theme.textPrimary)}>Suivie</color>" : "");
        UIThemeApplier.Place(type.rectTransform, new Vector2(0f, 1f), Vector2.one, new Vector2(0f, 1f),
            new Vector2(textLeft, -10f), new Vector2(-(textLeft + 150f), 20f));

        var reward = theme.CreateText(card.transform, "Reward", isActive ? UITextRole.Price : UITextRole.Small);
        reward.alignment = TextAlignmentOptions.MidlineRight;
        reward.text = RewardText(quest, compact: true);
        UIThemeApplier.Place(reward.rectTransform, Vector2.one, Vector2.one, Vector2.one,
            new Vector2(-inset, -6f), new Vector2(150f, 26f));

        var desc = theme.CreateText(card.transform, "Description", isActive ? UITextRole.Body : UITextRole.Muted);
        desc.text = Readable(quest.description);
        if (isActive)
        {
            desc.textWrappingMode = TextWrappingModes.Normal;
            desc.alignment = TextAlignmentOptions.TopLeft;
            desc.fontSize = theme.bodySize - 1f;
            UIThemeApplier.Stretch(desc.rectTransform, new Vector2(textLeft, 32f), new Vector2(inset, 34f));
        }
        else
        {
            desc.fontSize = theme.smallSize + 1f;
            UIThemeApplier.Stretch(desc.rectTransform, new Vector2(textLeft, 10f), new Vector2(inset, 34f));
        }

        if (isActive)
        {
            var meta = theme.CreateText(card.transform, "Meta", UITextRole.Small);
            meta.text = MetaLine(quest);
            UIThemeApplier.Place(meta.rectTransform, Vector2.zero, new Vector2(1f, 0f), Vector2.zero,
                new Vector2(textLeft, 9f), new Vector2(-(textLeft + inset), 22f));
        }
    }

    /// <summary>
    /// Card of the craft goal (F7 BUG-20261217-221815, steps BUG-20261218-111135): the recipe, its steps in order, what is
    /// looked for now and how far; « Carte » and « Abandonner ». No giver, no reward: never a journal quest.
    /// </summary>
    void BuildCraftGoalCard(PlayerCraftGoal goal)
    {
        var theme = UITheme.Current;
        CraftRecipe recipe = goal.Recipe;
        var card = new GameObject("CraftGoal", typeof(RectTransform));
        card.transform.SetParent(listContent, false);
        var bg = card.AddComponent<Image>();
        UIThemeApplier.Card(bg);
        UIThemeApplier.SetAccentColor(bg.rectTransform, theme.accentQuest, top: false);
        AddHeight(card, ActiveCardHeight);

        const float inset = 18f;
        Sprite sprite = !string.IsNullOrEmpty(recipe.outputId) ? UIIcons.ForItem(recipe.outputId) : UIIcons.Get(UIIcons.Document);
        Image icon = UIIcons.CreateImage(card.transform, sprite, UIIcons.ListSize);
        UIThemeApplier.Place(icon.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
            new Vector2(inset, 0f), new Vector2(UIIcons.ListSize, UIIcons.ListSize));
        float textLeft = inset + UIIcons.ListSize + 12f;
        const float buttonsWidth = 2f * 104f + 6f;

        var type = theme.CreateText(card.transform, "Type", UITextRole.Label);
        type.color = theme.accentQuest;
        type.text = "Objectif   " + $"<color=#{UIThemeApplier.Hex(theme.textPrimary)}>{recipe.displayName}</color>";
        UIThemeApplier.Place(type.rectTransform, new Vector2(0f, 1f), Vector2.one, new Vector2(0f, 1f),
            new Vector2(textLeft, -10f), new Vector2(-(textLeft + buttonsWidth + inset), 20f));

        var abandon = theme.CreateButton(card.transform, "Abandonner", UIButtonKind.Secondary);
        UIThemeApplier.Place((RectTransform)abandon.transform, Vector2.one, Vector2.one, Vector2.one,
            new Vector2(-inset, -6f), new Vector2(104f, 28f));
        abandon.onClick.AddListener(() => { goal.Abandon(); Refresh(resetScroll: false); });

        bool locatable = MapPointCollector.TryGetQuestTarget(PlayerCraftGoal.MapId, out _, out _);
        var map = theme.CreateButton(card.transform, "Carte", locatable ? UIButtonKind.Secondary : UIButtonKind.Disabled);
        UIThemeApplier.Place((RectTransform)map.transform, Vector2.one, Vector2.one, Vector2.one,
            new Vector2(-(inset + 110f), -6f), new Vector2(104f, 28f));
        if (locatable) map.onClick.AddListener(() => WorldMapUI.ShowQuest(PlayerCraftGoal.MapId));

        var desc = theme.CreateText(card.transform, "Progress", UITextRole.Body);
        desc.text = goal.ProgressLine;
        desc.textWrappingMode = TextWrappingModes.Normal;
        desc.alignment = TextAlignmentOptions.TopLeft;
        desc.fontSize = theme.bodySize - 1f;
        UIThemeApplier.Stretch(desc.rectTransform, new Vector2(textLeft, 32f), new Vector2(inset, 40f));

        var meta = theme.CreateText(card.transform, "Next", UITextRole.Small);
        meta.text = goal.NextLine + "   ·   objectif personnel, sans récompense";
        meta.overflowMode = TextOverflowModes.Ellipsis;
        UIThemeApplier.Place(meta.rectTransform, Vector2.zero, new Vector2(1f, 0f), Vector2.zero,
            new Vector2(textLeft, 9f), new Vector2(-(textLeft + inset), 22f));
    }

    void ShowDetails(JournalQuest quest, QuestJournal journal)
    {
        var theme = UITheme.Current;
        bool has = quest != null;
        detailRoot.SetActive(has);
        detailEmpty.gameObject.SetActive(!has);
        trackButton.gameObject.SetActive(false);
        abandonButton.gameObject.SetActive(false);
        mapButton.gameObject.SetActive(false);
        if (!has) return;

        bool isActive = quest.status == QuestStatus.InProgress;
        bool tracked = isActive && journal != null && journal.IsQuestTracked(quest.questId);
        Color accent = StatusAccent(quest, tracked);

        detailType.text = TypeLabel(quest.questType);
        detailType.color = accent;
        detailStatus.text = tracked ? "Suivie" : quest.GetStatusText();
        detailStatus.color = accent;
        detailTitle.text = Readable(quest.description);
        detailObjective.text = ObjectiveText(quest);
        detailZone.text = string.IsNullOrEmpty(quest.zoneName) ? "—" : TextFormatter.FormatName(quest.zoneName);
        detailGiver.text = string.IsNullOrEmpty(quest.giverNPCName) ? "—" : TextFormatter.FormatName(quest.giverNPCName);
        detailReward.text = RewardText(quest, compact: false);
        detailReward.color = quest.status == QuestStatus.Cancelled ? theme.textDisabled : theme.accentCredits;

        bool counted = quest.maxProgress > 1;
        progressRow.SetActive(counted || !isActive);
        float ratio = quest.status == QuestStatus.Completed ? 1f
                    : counted ? Mathf.Clamp01((float)quest.currentProgress / quest.maxProgress) : 0f;
        detailProgress.text = counted && isActive ? $"{quest.currentProgress} / {quest.maxProgress}" : quest.GetStatusText();
        progressFill.anchorMax = new Vector2(ratio, 1f);
        progressFill.GetComponent<Image>().color = accent;

        if (isActive)
        {
            trackButton.gameObject.SetActive(true);
            UIThemeApplier.Button(trackButton, tracked ? UIButtonKind.Disabled : UIButtonKind.Primary,
                tracked ? "Mission suivie" : "Suivre cette mission");
            abandonButton.gameObject.SetActive(true);
            UIThemeApplier.Button(abandonButton, UIButtonKind.Secondary, "Abandonner");
            bool locatable = MapPointCollector.TryGetQuestTarget(quest.questId, out _, out _);
            mapButton.gameObject.SetActive(true);
            UIThemeApplier.Button(mapButton, locatable ? UIButtonKind.Secondary : UIButtonKind.Disabled,
                locatable ? "Voir sur la carte" : "Lieu inconnu");
        }
    }

    void TrackSelected()
    {
        if (selectedQuest == null || QuestJournal.Instance == null || selectedQuest.status != QuestStatus.InProgress) return;
        QuestJournal.Instance.SetTrackedQuest(selectedQuest.questId);
        Refresh(resetScroll: false);
    }

    void ShowSelectedOnMap()
    {
        if (selectedQuest == null || selectedQuest.status != QuestStatus.InProgress) return;
        WorldMapUI.ShowQuest(selectedQuest.questId);
    }

    void AbandonSelected()
    {
        if (selectedQuest == null || QuestJournal.Instance == null || selectedQuest.status != QuestStatus.InProgress) return;
        QuestJournal.Instance.CancelQuest(selectedQuest.questId);
        Refresh(resetScroll: false);
    }

    #endregion

    #region Texts

    static string TypeLabel(QuestType type)
    {
        switch (type)
        {
            case QuestType.FETCH:    return "Collecte";
            case QuestType.DELIVERY: return "Livraison";
            case QuestType.EXPLORE:  return "Exploration";
            case QuestType.TALK:     return "Message";
            case QuestType.INTERACT: return "Intervention";
            case QuestType.ESCORT:   return "Escorte";
            case QuestType.TREASURE: return "Trésor";
            case QuestType.OBSERVE:  return "Observation";
            case QuestType.HUNT:     return "Chasse";
            default:                 return "Mission";
        }
    }

    /// <summary>Short, structured goal (the card title is the NPC's own wording).</summary>
    static string ObjectiveText(JournalQuest q)
    {
        string obj = string.IsNullOrEmpty(q.objectName) ? null : TextFormatter.FormatName(q.objectName);
        string zone = string.IsNullOrEmpty(q.zoneName) ? null : TextFormatter.FormatName(q.zoneName);
        string giver = string.IsNullOrEmpty(q.giverNPCName) ? null : TextFormatter.FormatName(q.giverNPCName);
        int n = Mathf.Max(1, q.maxProgress);
        // HUNT: kill the beast, then bring its proof (butchered from the carcass) to the giver.
        if (q.questType == QuestType.HUNT)
        {
            string proof = HuntQuestRules.ProofPhrase(q.objectName);
            string to = giver != null ? $" à {giver}" : "";
            if (!q.AreObjectivesComplete)
            {
                string beast = FaunaSpeciesRegistry.TryParse(q.objectName, out CreatureSpeciesId species)
                    ? HuntQuestRules.BeastPhrase(species) : "la bête qui rôde";
                return $"Abattre {beast}" + (zone != null ? $" près de {zone}" : "") + $", puis rapporter {proof}{to}.";
            }
            return HuntQuestRules.HasProof(q)
                ? $"Rapporter {proof}{to}."
                : $"Bête abattue : la dépecer et rapporter {proof}{to}.";
        }
        // Done, only the hand-in is left (BUG-20261218-105415): the goal is now the giver.
        if (q.AreObjectivesComplete && giver != null && q.questType != QuestType.FETCH
            && q.questType != QuestType.DELIVERY && q.questType != QuestType.GUIDED)
            return q.questType == QuestType.EXPLORE
                ? $"Retourner voir {giver} pour lui rendre compte" + (zone != null ? $" ({zone})." : ".")
                : $"Retourner voir {giver}.";
        switch (q.questType)
        {
            case QuestType.FETCH:
                if (obj == null) break;
                return $"Récupérer {n} × {obj}" + (giver != null ? $", puis les rapporter à {giver}." : ".");
            case QuestType.DELIVERY:
                if (obj == null) break;
                return $"Livrer : {obj}" + (zone != null ? $" ({zone})." : ".");
            case QuestType.EXPLORE:
                if (zone == null) break;
                // By clues (ExploreQuestArea): the giver's description while the place is unknown.
                string clue = ExploreQuestArea.ClueFor(q);
                return clue.Length > 0 ? $"Explorer : {zone}. {clue}" : $"Explorer : {zone}.";
            case QuestType.TALK:
                if (obj == null) break;
                return $"Parler à {obj}.";
            case QuestType.INTERACT:
                if (obj == null) break;
                return $"Interagir avec : {obj}" + (zone != null ? $" ({zone})." : ".");
            case QuestType.ESCORT:
                if (obj == null) break;
                return $"Escorter : {obj}.";
            case QuestType.TREASURE:
                return zone != null ? $"Retrouver et déterrer le trésor ({zone})." : "Retrouver et déterrer le trésor.";
            case QuestType.OBSERVE:
                if (obj == null) break;
                return $"Observer : {obj}" + (zone != null ? $" ({zone})." : ".");
        }
        return Readable(q.description);
    }

    static readonly System.Text.RegularExpressions.Regex SnakeToken =
        new System.Text.RegularExpressions.Regex(@"\b[A-Za-z0-9]+(?:_[A-Za-z0-9]+)+\b");

    /// <summary>Free text (AI wording) may embed raw data ids such as « grande_cascade » :
    /// only those snake_case tokens go through TextFormatter.FormatName, the rest is kept.</summary>
    static string Readable(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        return SnakeToken.Replace(text, m => TextFormatter.FormatName(m.Value));
    }

    static string MetaLine(JournalQuest q)
    {
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(q.zoneName)) parts.Add(TextFormatter.FormatName(q.zoneName));
        if (q.maxProgress > 1) parts.Add($"{q.currentProgress} / {q.maxProgress}");
        if (!string.IsNullOrEmpty(q.giverNPCName)) parts.Add(TextFormatter.FormatName(q.giverNPCName));
        return string.Join("   ·   ", parts);
    }

    static string RewardText(JournalQuest q, bool compact)
    {
        int reward = QuestRewardScale.GetReward(q.questType, q.maxProgress);
        if (q.status == QuestStatus.Cancelled) return compact ? "Abandonnée" : "Aucune (abandonnée)";
        if (reward <= 0) return "—";
        if (q.status == QuestStatus.Completed) return compact ? $"{reward} cr reçus" : $"{reward} cr (reçus)";
        return compact ? $"+{reward} cr" : $"{reward} cr à la remise";
    }

    static Color StatusAccent(JournalQuest q, bool tracked)
    {
        var theme = UITheme.Current;
        switch (q.status)
        {
            case QuestStatus.InProgress:
                if (tracked) return theme.accentQuest;
                Color m = theme.textMuted;
                return new Color(m.r, m.g, m.b, 0.8f);
            case QuestStatus.Completed: return theme.accentSuccess;
            case QuestStatus.Failed: return theme.accentError;
            default: return theme.textDisabled;
        }
    }

    #endregion

    #region Layout

    void EnsureBuilt()
    {
        if (built || journalPanel == null) return;
        built = true;
        var theme = UITheme.Current;
        var panel = (RectTransform)journalPanel.transform;

        // Legacy scene content (tabs, prefab rows, detail texts) is replaced.
        foreach (Transform child in panel) child.gameObject.SetActive(false);

        UIThemeApplier.Panel(journalPanel.GetComponent<Image>(), UIAccent.Quest, alpha: 1f);
        GamePanelFrame.Apply(panel);   // same size and place as the other player panels

        var body = new GameObject("ThemedJournal", typeof(RectTransform));
        body.transform.SetParent(panel, false);
        var bodyRT = (RectTransform)body.transform;
        UIThemeApplier.Stretch(bodyRT);

        // ---- Header
        var title = theme.CreateText(bodyRT, "Title", UITextRole.Title);
        title.text = "Journal de quêtes";
        UIThemeApplier.Place(title.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(Pad, -26f), new Vector2(520f, 44f));

        summaryText = theme.CreateText(bodyRT, "Summary", UITextRole.Small);
        summaryText.alignment = TextAlignmentOptions.MidlineRight;
        UIThemeApplier.Place(summaryText.rectTransform, Vector2.one, Vector2.one, Vector2.one,
            new Vector2(-(Pad + 52f), -24f), new Vector2(360f, 32f));

        var close = theme.CreateButton(bodyRT, "X", UIButtonKind.Secondary);
        UIThemeApplier.Button(close, UIButtonKind.Secondary);
        UIThemeApplier.Place((RectTransform)close.transform, Vector2.one, Vector2.one, Vector2.one,
            new Vector2(-Pad + 4f, -22f), new Vector2(40f, 34f));
        close.onClick.AddListener(CloseJournal);

        var divider = new GameObject("Divider", typeof(RectTransform), typeof(Image));
        divider.transform.SetParent(bodyRT, false);
        var dimg = divider.GetComponent<Image>();
        dimg.color = new Color(1f, 1f, 1f, 0.06f);
        dimg.raycastTarget = false;
        UIThemeApplier.Place((RectTransform)divider.transform, new Vector2(0f, 1f), Vector2.one, new Vector2(0.5f, 1f),
            new Vector2(0f, -(HeaderHeight - 8f)), new Vector2(-2f * Pad, 1f));

        // ---- List (left)
        listScroll = UIThemeApplier.CreateScrollList(bodyRT, "QuestList", out listContent, theme.spacing);
        var listRT = (RectTransform)listScroll.transform;
        listRT.anchorMin = Vector2.zero;
        listRT.anchorMax = new Vector2(0f, 1f);
        listRT.pivot = new Vector2(0f, 0.5f);
        listRT.offsetMin = new Vector2(Pad, FooterHeight);
        listRT.offsetMax = new Vector2(Pad + ListWidth, -HeaderHeight);
        listContent.GetComponent<VerticalLayoutGroup>().padding = new RectOffset(0, 0, 0, 8);

        // ---- Details (right)
        BuildDetailPane(bodyRT, theme);

        // ---- Footer hint
        var hint = theme.CreateText(bodyRT, "Hint", UITextRole.Small);
        InputHintText.Bind(hint, "J ou Échap : fermer", "LB / RB : onglets   ·   croix bas ou B : fermer");
        hint.color = theme.textDisabled;
        UIThemeApplier.Place(hint.rectTransform, Vector2.zero, new Vector2(1f, 0f), Vector2.zero,
            new Vector2(Pad, 14f), new Vector2(-2f * Pad, 24f));
    }

    void BuildDetailPane(RectTransform parent, UITheme theme)
    {
        var pane = new GameObject("Details", typeof(RectTransform), typeof(Image));
        pane.transform.SetParent(parent, false);
        var paneRT = (RectTransform)pane.transform;
        paneRT.anchorMin = Vector2.zero;
        paneRT.anchorMax = Vector2.one;
        paneRT.offsetMin = new Vector2(Pad + ListWidth + Pad, FooterHeight);
        paneRT.offsetMax = new Vector2(-Pad, -HeaderHeight);
        var paneBg = pane.GetComponent<Image>();
        UIThemeApplier.Card(paneBg);
        paneBg.raycastTarget = false;

        detailEmpty = theme.CreateText(paneRT, "Empty", UITextRole.Muted);
        detailEmpty.text = "Aucune mission à afficher.";
        detailEmpty.alignment = TextAlignmentOptions.Center;
        UIThemeApplier.Stretch(detailEmpty.rectTransform);

        detailRoot = new GameObject("Content", typeof(RectTransform));
        detailRoot.transform.SetParent(paneRT, false);
        var rootRT = (RectTransform)detailRoot.transform;
        UIThemeApplier.Stretch(rootRT, new Vector2(Pad, 124f), new Vector2(Pad, 20f)); // room for two button rows
        var layout = detailRoot.AddComponent<VerticalLayoutGroup>();
        layout.spacing = 10f;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        // Type + status on one line.
        var top = new GameObject("TypeRow", typeof(RectTransform));
        top.transform.SetParent(rootRT, false);
        AddHeight(top, 22f);
        detailType = theme.CreateText(top.transform, "Type", UITextRole.Label);
        UIThemeApplier.Stretch(detailType.rectTransform);
        detailStatus = theme.CreateText(top.transform, "Status", UITextRole.Label);
        detailStatus.alignment = TextAlignmentOptions.MidlineRight;
        UIThemeApplier.Stretch(detailStatus.rectTransform);

        detailTitle = theme.CreateText(rootRT, "Title", UITextRole.Heading);
        detailTitle.fontStyle = FontStyles.Bold;
        detailTitle.textWrappingMode = TextWrappingModes.Normal;
        detailTitle.overflowMode = TextOverflowModes.Ellipsis;
        detailTitle.alignment = TextAlignmentOptions.TopLeft;
        detailTitle.enableAutoSizing = true;
        detailTitle.fontSizeMax = theme.headingSize;
        detailTitle.fontSizeMin = theme.smallSize;
        AddHeight(detailTitle.gameObject, 92f);

        var objectiveLabel = theme.CreateText(rootRT, "ObjectiveLabel", UITextRole.Label);
        objectiveLabel.text = "Objectif";
        AddHeight(objectiveLabel.gameObject, 18f);
        detailObjective = theme.CreateText(rootRT, "Objective", UITextRole.Body);
        detailObjective.textWrappingMode = TextWrappingModes.Normal;
        detailObjective.alignment = TextAlignmentOptions.TopLeft;
        AddHeight(detailObjective.gameObject, 52f);

        detailZone = InfoRow(rootRT, theme, "Zone");
        detailGiver = InfoRow(rootRT, theme, "Donneur");
        detailReward = InfoRow(rootRT, theme, "Récompense");
        detailReward.fontStyle = FontStyles.Bold;

        // Progress: value + bar.
        progressRow = new GameObject("ProgressRow", typeof(RectTransform));
        progressRow.transform.SetParent(rootRT, false);
        AddHeight(progressRow, 44f);
        var pLabel = theme.CreateText(progressRow.transform, "Label", UITextRole.Label);
        pLabel.text = "Progression";
        UIThemeApplier.Place(pLabel.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
            Vector2.zero, new Vector2(InfoLabelWidth, 24f));
        detailProgress = theme.CreateText(progressRow.transform, "Value", UITextRole.Body);
        UIThemeApplier.Place(detailProgress.rectTransform, new Vector2(0f, 1f), Vector2.one, new Vector2(0f, 1f),
            new Vector2(InfoLabelWidth, 0f), new Vector2(-InfoLabelWidth, 24f));
        var track = new GameObject("Track", typeof(RectTransform), typeof(Image));
        track.transform.SetParent(progressRow.transform, false);
        var trackImg = track.GetComponent<Image>();
        trackImg.color = new Color(1f, 1f, 1f, 0.08f);
        trackImg.raycastTarget = false;
        UIThemeApplier.Place((RectTransform)track.transform, Vector2.zero, new Vector2(1f, 0f), Vector2.zero,
            new Vector2(InfoLabelWidth, 6f), new Vector2(-InfoLabelWidth, 6f));
        var fill = new GameObject("Fill", typeof(RectTransform), typeof(Image));
        fill.transform.SetParent(track.transform, false);
        fill.GetComponent<Image>().raycastTarget = false;
        progressFill = (RectTransform)fill.transform;
        progressFill.anchorMin = Vector2.zero;
        progressFill.anchorMax = new Vector2(0f, 1f);
        progressFill.offsetMin = Vector2.zero;
        progressFill.offsetMax = Vector2.zero;

        // Actions, bottom of the pane.
        trackButton = theme.CreateButton(paneRT, "Suivre cette mission", UIButtonKind.Primary);
        UIThemeApplier.Place((RectTransform)trackButton.transform, Vector2.zero, Vector2.zero, Vector2.zero,
            new Vector2(Pad, 20f), new Vector2(230f, 44f));
        trackButton.onClick.AddListener(TrackSelected);
        abandonButton = theme.CreateButton(paneRT, "Abandonner", UIButtonKind.Secondary);
        UIThemeApplier.Place((RectTransform)abandonButton.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f),
            new Vector2(-Pad, 20f), new Vector2(150f, 44f));
        abandonButton.onClick.AddListener(AbandonSelected);
        mapButton = theme.CreateButton(paneRT, "Voir sur la carte", UIButtonKind.Secondary);
        UIThemeApplier.Place((RectTransform)mapButton.transform, Vector2.zero, new Vector2(1f, 0f), Vector2.zero,
            new Vector2(Pad, 72f), new Vector2(-2f * Pad, 40f));
        mapButton.onClick.AddListener(ShowSelectedOnMap);
    }

    const float InfoLabelWidth = 140f;

    static TextMeshProUGUI InfoRow(RectTransform parent, UITheme theme, string label)
    {
        var row = new GameObject("Row_" + label, typeof(RectTransform));
        row.transform.SetParent(parent, false);
        AddHeight(row, 26f);
        var l = theme.CreateText(row.transform, "Label", UITextRole.Label);
        l.text = label;
        UIThemeApplier.Place(l.rectTransform, Vector2.zero, new Vector2(0f, 1f), new Vector2(0f, 0.5f),
            Vector2.zero, new Vector2(InfoLabelWidth, 0f));
        var v = theme.CreateText(row.transform, "Value", UITextRole.Body);
        UIThemeApplier.Stretch(v.rectTransform, new Vector2(InfoLabelWidth, 0f), Vector2.zero);
        return v;
    }

    static void AddHeight(GameObject go, float height)
    {
        var le = go.GetComponent<LayoutElement>();
        if (le == null) le = go.AddComponent<LayoutElement>();
        le.minHeight = height;
        le.preferredHeight = height;
        le.flexibleHeight = 0f;
    }

    static Color Shade(Color c, float k, float alpha) =>
        new Color(Mathf.Clamp01(c.r * k), Mathf.Clamp01(c.g * k), Mathf.Clamp01(c.b * k), alpha);

    #endregion
}
