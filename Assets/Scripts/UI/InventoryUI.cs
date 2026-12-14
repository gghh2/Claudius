using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Inventory screen (key I), styled with the shared <see cref="UITheme"/> like
/// the quest journal. The panel comes from the Game scene (registered in
/// UnifiedUIManager as Inventory); its legacy content is hidden and the screen
/// is rebuilt at runtime inside it:
/// - header: title, summary, credits balance, close;
/// - left: two grids of icon cells, « Sac » (carried items, quantity in the corner)
///   then « Équipement » (owned tools and weapons); hovering a cell shows a tooltip
///   (name, description, characteristics), clicking selects it;
/// - right: the selected entry (icon, category, name, quantity, description,
///   characteristics, linked mission, excerpt of a readable item + « Lire » /
///   « Consommer »).
/// Presentation only: data comes from <see cref="PlayerInventory"/> and
/// <see cref="PlayerEquipment"/>.
/// </summary>
public class InventoryUI : MonoBehaviour
{
    public static InventoryUI Instance { get; private set; }

    [Header("UI Elements")]
    [Tooltip("Legacy content area: only used to find the inventory panel when 'Inventory Panel' is not set.")]
    public Transform inventoryContent;

    [Tooltip("Inventory panel from the scene (also referenced by UnifiedUIManager). " +
        "Optional: found from 'Inventory Content' (its own sub-Canvas) when empty. Its children are replaced at runtime.")]
    public GameObject inventoryPanel;

    [Tooltip("Unused since the themed rebuild (kept so the scene reference is not lost).")]
    public GameObject inventoryItemPrefab;

    [Tooltip("Legacy close button (hidden with the legacy content; the themed screen has its own).")]
    public Button closeButton;

    [Tooltip("Optional external credits text, kept up to date. The themed header shows the balance anyway.")]
    public TextMeshProUGUI creditsText;

    // Layout, in theme reference units.
    static readonly Vector2 PanelSize = new Vector2(980f, 640f);
    const float Pad = 24f;
    const float HeaderHeight = 92f;
    const float FooterHeight = 52f;
    const float ListWidth = 480f;
    const float CellSize = 84f;
    const float CellGap = 8f;
    const float CellIcon = 52f;
    const float InfoLabelWidth = 130f;

    /// <summary>One cell: a carried item or an owned piece of equipment.</summary>
    class Entry
    {
        public string id;
        public string name;
        public InventoryItem item;          // null for equipment
        public EquipmentDefinition equip;   // null for an item
        public int Quantity => item != null ? item.quantity : 1;
        public bool Quest => item != null && !string.IsNullOrEmpty(item.questId);
        public bool Readable => item != null && !string.IsNullOrEmpty(item.readableContent);
        public string Key => (equip != null ? "eq:" : "it:") + id;
    }

    // Built cells, to update the selection in place (a click must not rebuild the grid).
    class CellView
    {
        public Entry entry;
        public Button button;
        public Outline outline;
    }
    readonly List<CellView> cells = new List<CellView>();

    RectTransform listContent;
    ScrollRect listScroll;
    TextMeshProUGUI summaryText;
    TextMeshProUGUI headerCredits;
    ItemTooltip tooltip;

    // Detail pane
    GameObject detailRoot;
    TextMeshProUGUI detailEmpty;
    TextMeshProUGUI detailCategory;
    GameObject detailIconRow;
    Image detailIcon;
    TextMeshProUGUI detailName;
    GameObject quantityRow;
    TextMeshProUGUI detailQuantity;
    TextMeshProUGUI detailDescription;
    TextMeshProUGUI detailSpecs;
    GameObject questRow;
    TextMeshProUGUI detailQuest;
    GameObject excerptBlock;
    TextMeshProUGUI detailExcerpt;
    Button readButton;
    Button consumeButton;

    bool built;
    bool isOpen;
    bool wasPanelActive;
    string selectedKey;
    bool equipmentSubscribed;

    #region Unity Lifecycle

    void Awake()
    {
        if (Instance == null) Instance = this;
        else Destroy(gameObject);
    }

    void Start()
    {
        ResolvePanel();
        EnsureBuilt();

        // Live refresh: credits, items or equipment changing while the panel is open.
        if (PlayerWallet.Instance != null)
        {
            PlayerWallet.Instance.OnCreditsChanged += OnCreditsChanged;
            OnCreditsChanged(PlayerWallet.Instance.Credits);
        }
        if (PlayerInventory.Instance != null)
            PlayerInventory.Instance.OnItemsChanged += OnInventoryChanged;
        SubscribeEquipment();
    }

    void OnDestroy()
    {
        if (PlayerWallet.Instance != null)
            PlayerWallet.Instance.OnCreditsChanged -= OnCreditsChanged;
        if (PlayerInventory.Instance != null)
            PlayerInventory.Instance.OnItemsChanged -= OnInventoryChanged;
        if (equipmentSubscribed && PlayerEquipment.Instance != null)
            PlayerEquipment.Instance.OnEquipmentChanged -= OnEquipmentChanged;
        if (Instance == this) Instance = null;
    }

    // The component lives on the always-active UI root while the panel (a child)
    // is toggled by UnifiedUIManager: OnEnable would fire once. Poll instead.
    void Update()
    {
        if (inventoryPanel == null) return;
        bool active = inventoryPanel.activeInHierarchy;
        if (active && !wasPanelActive)
        {
            isOpen = true;
            Refresh();
        }
        else if (!active && wasPanelActive)
        {
            isOpen = false;
            if (tooltip != null) tooltip.Hide();
        }
        wasPanelActive = active;
    }

    #endregion

    #region Public API

    public void CloseInventory()
    {
        if (UnifiedUIManager.Instance != null) UnifiedUIManager.Instance.NavigateBack();
        else if (inventoryPanel != null) inventoryPanel.SetActive(false);
        isOpen = false;
    }

    public bool IsInventoryOpen() => inventoryPanel != null && inventoryPanel.activeInHierarchy;

    #endregion

    #region Data events

    void OnInventoryChanged()
    {
        if (isOpen) Refresh();
    }

    void OnEquipmentChanged(string id)
    {
        if (isOpen) Refresh();
    }

    // PlayerEquipment may wake after us: subscribed again at each refresh until it exists.
    void SubscribeEquipment()
    {
        if (equipmentSubscribed || PlayerEquipment.Instance == null) return;
        PlayerEquipment.Instance.OnEquipmentChanged += OnEquipmentChanged;
        equipmentSubscribed = true;
    }

    void OnCreditsChanged(int amount)
    {
        if (creditsText != null) creditsText.text = $"Crédits : {amount}";
        if (headerCredits != null) headerCredits.text = $"{FormatCredits(amount)} cr";
    }

    static string FormatCredits(int value) =>
        value.ToString("#,0", System.Globalization.CultureInfo.InvariantCulture).Replace(',', ' ');

    #endregion

    #region Content

    void Refresh()
    {
        EnsureBuilt();
        if (!built) return;

        // Late wallet subscription (PlayerWallet may wake after us).
        if (PlayerWallet.Instance != null)
        {
            PlayerWallet.Instance.OnCreditsChanged -= OnCreditsChanged;
            PlayerWallet.Instance.OnCreditsChanged += OnCreditsChanged;
            OnCreditsChanged(PlayerWallet.Instance.Credits);
        }
        SubscribeEquipment();

        // Out of the layout at once: Destroy waits for the end of the frame, and the
        // old cells would push the new ones down for one frame (a flash).
        foreach (Transform child in listContent)
        {
            child.gameObject.SetActive(false);
            Destroy(child.gameObject);
        }
        cells.Clear();
        if (tooltip != null) tooltip.Hide();

        List<Entry> items = CollectItems();
        List<Entry> equipment = CollectEquipment();

        int units = 0;
        foreach (Entry e in items) units += e.Quantity;
        var parts = new List<string>();
        if (items.Count > 0)
            parts.Add($"{items.Count} objet{(items.Count > 1 ? "s" : "")}  ·  {units} unité{(units > 1 ? "s" : "")}");
        if (equipment.Count > 0)
            parts.Add($"{equipment.Count} équipement{(equipment.Count > 1 ? "s" : "")}");
        summaryText.text = string.Join("   ·   ", parts);

        Entry selected = Find(items, selectedKey) ?? Find(equipment, selectedKey);
        if (selected == null) selected = items.Count > 0 ? items[0] : equipment.Count > 0 ? equipment[0] : null;
        selectedKey = selected != null ? selected.Key : null;

        BuildSectionTitle("Sac");
        if (items.Count == 0)
            BuildEmptyLine("Votre sac est vide. Les objets ramassés, achetés ou confiés pour une mission apparaîtront ici.");
        else
            BuildGrid("SacGrid", items);

        if (equipment.Count > 0)
        {
            BuildSectionTitle("Équipement");
            BuildGrid("EquipmentGrid", equipment);
        }

        ShowDetails(selected);
    }

    static List<Entry> CollectItems()
    {
        var list = new List<Entry>();
        if (PlayerInventory.Instance != null)
        {
            foreach (InventoryItem item in PlayerInventory.Instance.items)
                if (item != null && item.quantity > 0)
                    list.Add(new Entry { id = item.itemName, name = DisplayName(item), item = item });
        }
        // Quest items first, then alphabetical (display name).
        list.Sort((a, b) =>
        {
            int q = b.Quest.CompareTo(a.Quest);
            return q != 0 ? q : string.Compare(a.name, b.name, System.StringComparison.CurrentCultureIgnoreCase);
        });
        return list;
    }

    // Catalogue order (tools, then weapons); ids no catalogue knows are skipped.
    static List<Entry> CollectEquipment()
    {
        var list = new List<Entry>();
        PlayerEquipment owned = PlayerEquipment.Instance;
        if (owned == null) return list;
        foreach (EquipmentDefinition def in EquipmentCatalog.All)
            if (owned.Has(def.id))
                list.Add(new Entry { id = def.id, name = def.displayName, equip = def });
        return list;
    }

    static Entry Find(List<Entry> list, string key)
    {
        if (key == null) return null;
        foreach (Entry e in list) if (e.Key == key) return e;
        return null;
    }

    // Only the cells' look and the detail pane change: no rebuild, no flicker.
    void Select(Entry entry)
    {
        selectedKey = entry.Key;
        foreach (CellView view in cells) ApplySelection(view);
        ShowDetails(entry);
    }

    void ApplySelection(CellView view)
    {
        var theme = UITheme.Current;
        bool selected = view.entry.Key == selectedKey;
        Color baseColor = selected ? Shade(theme.cardColor, 2.1f, 1f) : theme.cardColor;
        var colors = view.button.colors;
        colors.normalColor = baseColor;
        colors.highlightedColor = Shade(baseColor, 1.45f, 1f);
        colors.selectedColor = baseColor;
        colors.pressedColor = Shade(baseColor, 0.85f, 1f);
        view.button.colors = colors;

        if (selected && view.outline == null)
        {
            Color accent = EntryAccent(view.entry);
            view.outline = view.button.gameObject.AddComponent<Outline>();
            view.outline.effectColor = new Color(accent.r, accent.g, accent.b, 0.9f);
            view.outline.effectDistance = new Vector2(1.5f, -1.5f);
        }
        if (view.outline != null) view.outline.enabled = selected;
    }

    void BuildSectionTitle(string text)
    {
        var t = UITheme.Current.CreateText(listContent, "Section_" + text, UITextRole.Label);
        t.text = text;
        t.alignment = TextAlignmentOptions.BottomLeft;
        t.margin = new Vector4(2f, 0f, 0f, 2f);
        AddHeight(t.gameObject, 28f);
    }

    void BuildEmptyLine(string message)
    {
        var t = UITheme.Current.CreateText(listContent, "Empty", UITextRole.Muted);
        t.text = message;
        t.textWrappingMode = TextWrappingModes.Normal;
        t.alignment = TextAlignmentOptions.TopLeft;
        t.margin = new Vector4(4f, 8f, 4f, 0f);
        AddHeight(t.gameObject, 80f);
    }

    void BuildGrid(string name, List<Entry> entries)
    {
        var gridGO = new GameObject(name, typeof(RectTransform));
        gridGO.transform.SetParent(listContent, false);
        var grid = gridGO.AddComponent<GridLayoutGroup>();
        grid.cellSize = new Vector2(CellSize, CellSize);
        grid.spacing = new Vector2(CellGap, CellGap);
        grid.startCorner = GridLayoutGroup.Corner.UpperLeft;
        grid.startAxis = GridLayoutGroup.Axis.Horizontal;
        grid.childAlignment = TextAnchor.UpperLeft;
        grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        grid.constraintCount = Mathf.Max(1, Mathf.FloorToInt((ListWidth - 12f + CellGap) / (CellSize + CellGap)));
        foreach (Entry e in entries) BuildCell(gridGO.transform, e);
    }

    void BuildCell(Transform parent, Entry entry)
    {
        var theme = UITheme.Current;
        Color accent = EntryAccent(entry);

        var cell = new GameObject("Cell_" + entry.id, typeof(RectTransform));
        cell.transform.SetParent(parent, false);
        var bg = cell.AddComponent<Image>();
        UIThemeApplier.Card(bg);
        // Top line: quest, document or equipment colour; plain items keep a faint one.
        UIThemeApplier.SetAccentColor(bg.rectTransform, accent, top: true);

        // Whole cell is clickable; the background tint shows hover / selection.
        bg.color = Color.white;
        var button = cell.AddComponent<Button>();
        button.targetGraphic = bg;
        var colors = button.colors;
        colors.colorMultiplier = 1f;
        colors.fadeDuration = theme.buttonFadeDuration;
        button.colors = colors;
        Navigation nav = button.navigation;
        nav.mode = Navigation.Mode.None;
        button.navigation = nav;
        Entry captured = entry;
        button.onClick.AddListener(() => Select(captured));

        var view = new CellView { entry = entry, button = button };
        cells.Add(view);
        ApplySelection(view);

        // Icon, or the initials when the item has none yet.
        Sprite sprite = EntryIcon(entry);
        if (sprite != null)
        {
            Image icon = UIIcons.CreateImage(cell.transform, sprite, CellIcon);
            UIThemeApplier.Place(icon.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, 4f), new Vector2(CellIcon, CellIcon));
        }
        else
        {
            var initials = theme.CreateText(cell.transform, "Initials", UITextRole.Heading);
            initials.text = Initials(entry.name);
            initials.color = theme.textMuted;
            initials.alignment = TextAlignmentOptions.Center;
            initials.raycastTarget = false;
            UIThemeApplier.Stretch(initials.rectTransform, new Vector2(4f, 8f), new Vector2(4f, 4f));
        }

        if (entry.item != null && entry.Quantity > 1)
        {
            var qty = theme.CreateText(cell.transform, "Quantity", UITextRole.Small);
            qty.text = "×" + entry.Quantity;
            qty.color = theme.textPrimary;
            qty.fontStyle = FontStyles.Bold;
            qty.alignment = TextAlignmentOptions.BottomRight;
            qty.raycastTarget = false;
            UIThemeApplier.Stretch(qty.rectTransform, new Vector2(4f, 4f), new Vector2(7f, 4f));
        }

        var hover = cell.AddComponent<UIHoverHandler>();
        hover.Entered = () => { if (tooltip != null) tooltip.Show(captured.name, CategoryLabel(captured), EntryAccent(captured), TooltipBody(captured)); };
        hover.Exited = () => { if (tooltip != null) tooltip.Hide(); };
    }

    void ShowDetails(Entry entry)
    {
        var theme = UITheme.Current;
        bool has = entry != null;
        detailRoot.SetActive(has);
        detailEmpty.gameObject.SetActive(!has);
        readButton.gameObject.SetActive(false);
        consumeButton.gameObject.SetActive(false);
        if (!has) return;

        Color accent = EntryAccent(entry);
        Sprite iconSprite = EntryIcon(entry);
        UIIcons.SetSprite(detailIcon, iconSprite);
        detailIconRow.SetActive(iconSprite != null);
        detailCategory.text = CategoryLabel(entry);
        detailCategory.color = accent;
        detailName.text = entry.name;

        quantityRow.SetActive(entry.item != null);
        detailQuantity.text = entry.Quantity.ToString();

        string description = ItemInfo.Description(entry.id);
        detailDescription.text = description ?? "";
        detailDescription.gameObject.SetActive(!string.IsNullOrEmpty(description));

        List<string> specs = ItemInfo.Specs(entry.id);
        detailSpecs.text = string.Join("\n", specs);
        detailSpecs.gameObject.SetActive(specs.Count > 0);

        bool quest = entry.Quest;
        questRow.SetActive(quest);
        if (quest) detailQuest.text = QuestLabel(entry.item);

        bool readable = entry.Readable;
        excerptBlock.SetActive(readable);
        if (readable)
        {
            detailExcerpt.text = Excerpt(entry.item.readableContent, 220);
            readButton.gameObject.SetActive(true);
            readButton.onClick.RemoveAllListeners();
            string title = entry.name;
            string body = entry.item.readableContent;
            readButton.onClick.AddListener(() => ReaderPanel.Show(title, body));
        }

        // Food and drink (SPEC_survie P2): « Consommer » eats one; the grid refreshes through OnItemsChanged.
        if (entry.item != null && !quest && ConsumableCatalog.IsEdible(entry.id) && PlayerVitals.Instance != null)
        {
            consumeButton.gameObject.SetActive(true);
            consumeButton.onClick.RemoveAllListeners();
            string id = entry.id;
            consumeButton.onClick.AddListener(() =>
            {
                if (PlayerVitals.Instance != null) PlayerVitals.Instance.Consume(id);
            });
        }
    }

    // Tooltip: description, characteristics, then what the entry is for (mission, reading).
    static string TooltipBody(Entry entry)
    {
        var theme = UITheme.Current;
        var lines = new List<string>();
        string description = ItemInfo.Description(entry.id);
        if (!string.IsNullOrEmpty(description)) lines.Add(description);

        List<string> specs = ItemInfo.Specs(entry.id);
        if (specs.Count > 0)
        {
            if (lines.Count > 0) lines.Add("");
            string hex = UIThemeApplier.Hex(theme.textPrimary);
            foreach (string s in specs) lines.Add($"<color=#{hex}>{s}</color>");
        }

        if (entry.item != null && entry.Quantity > 1) lines.Add($"Quantité : {entry.Quantity}");
        if (entry.Quest)
        {
            JournalQuest q = FindQuest(entry.item);
            if (q != null && !string.IsNullOrEmpty(q.giverNPCName))
                lines.Add($"<color=#{UIThemeApplier.Hex(theme.accentQuest)}>Mission pour {TextFormatter.FormatName(q.giverNPCName)}</color>");
            else
                lines.Add($"<color=#{UIThemeApplier.Hex(theme.accentQuest)}>Objet de mission</color>");
        }
        if (entry.Readable && string.IsNullOrEmpty(description))
            lines.Add("<i>" + Excerpt(entry.item.readableContent, 140) + "</i>");
        return string.Join("\n", lines);
    }

    static Sprite EntryIcon(Entry entry) =>
        entry.equip != null ? UIIcons.ForItem(entry.equip.id) : UIIcons.ForItem(entry.id, entry.Readable);

    static string Initials(string name)
    {
        if (string.IsNullOrEmpty(name)) return "?";
        var sb = new System.Text.StringBuilder();
        foreach (string word in name.Split(' ', '\'', '-'))
        {
            if (word.Length == 0 || !char.IsLetter(word[0])) continue;
            if (word.Length <= 2 && sb.Length > 0) continue; // « de », « la »
            sb.Append(char.ToUpperInvariant(word[0]));
            if (sb.Length == 2) break;
        }
        return sb.Length > 0 ? sb.ToString() : name.Substring(0, 1).ToUpperInvariant();
    }

    // Consumables (survival) carry their own French name, « Viande crue (raptor) »;
    // ConsumableCatalog.DisplayName falls back to FormatName for any other item.
    static string DisplayName(InventoryItem item) =>
        string.IsNullOrEmpty(item.itemName) ? "Objet inconnu" : ConsumableCatalog.DisplayName(item.itemName);

    static string CategoryLabel(Entry entry)
    {
        if (entry.equip != null) return WeaponCatalog.Get(entry.id) != null ? "Arme" : "Équipement";
        if (entry.Quest) return entry.Readable ? "Objet de mission · Document" : "Objet de mission";
        if (entry.Readable) return "Document";
        if (ConsumableCatalog.IsEdible(entry.id)) return "Vivres";
        if (WeaponCatalog.GetItem(entry.id) != null) return "Chasse";
        return "Objet";
    }

    static Color EntryAccent(Entry entry)
    {
        var theme = UITheme.Current;
        if (entry.equip != null) return theme.accentEquipment;
        if (entry.Quest) return theme.accentQuest;
        if (entry.Readable) return theme.accentInfo;
        if (ConsumableCatalog.IsEdible(entry.id)) return theme.accentSuccess;
        Color m = theme.textMuted;
        return new Color(m.r, m.g, m.b, 0.6f);
    }

    /// <summary>
    /// Mission the item belongs to, from the journal: its title (the NPC's wording)
    /// and giver. Found by quest id, else by the quest's object name (an item
    /// carried over from an older save may keep a stale id).
    /// </summary>
    static string QuestLabel(InventoryItem item)
    {
        JournalQuest quest = FindQuest(item);
        if (quest == null) return "Objet lié à une mission qui n'est plus au journal";

        string title = !string.IsNullOrEmpty(quest.description) ? Readable(quest.description)
                     : !string.IsNullOrEmpty(quest.questTitle) ? Readable(quest.questTitle)
                     : "Mission sans titre";
        if (quest.status != QuestStatus.InProgress) title += $"  ({quest.GetStatusText()})";
        if (!string.IsNullOrEmpty(quest.giverNPCName))
            title += $"\n<color=#{UIThemeApplier.Hex(UITheme.Current.textMuted)}>Pour {TextFormatter.FormatName(quest.giverNPCName)}</color>";
        return title;
    }

    static JournalQuest FindQuest(InventoryItem item)
    {
        QuestJournal journal = QuestJournal.Instance;
        if (journal == null) return null;
        JournalQuest byId = journal.GetQuest(item.questId);
        if (byId != null) return byId;
        JournalQuest any = null;
        foreach (JournalQuest q in journal.GetActiveQuests())
            if (q.objectName == item.itemName) return q; // an active one first
        foreach (JournalQuest q in journal.GetCompletedQuests())
            if (q.objectName == item.itemName) { any = q; break; }
        return any;
    }

    static readonly System.Text.RegularExpressions.Regex SnakeToken =
        new System.Text.RegularExpressions.Regex(@"\b[A-Za-z0-9]+(?:_[A-Za-z0-9]+)+\b");

    /// <summary>Free text may embed raw data ids (« fragment_faune »): only those go through FormatName.</summary>
    static string Readable(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        return SnakeToken.Replace(text, m => TextFormatter.FormatName(m.Value));
    }

    static string Excerpt(string text, int maxChars)
    {
        string t = text.Trim().Replace("\r", "");
        if (t.Length <= maxChars) return t;
        int cut = t.LastIndexOf(' ', maxChars);
        if (cut < maxChars / 2) cut = maxChars;
        return t.Substring(0, cut).TrimEnd() + "…";
    }

    #endregion

    #region Layout

    /// <summary>
    /// The panel is the nearest Canvas above the legacy content that is nested in
    /// another Canvas (each panel has its own sub-Canvas). Canvas.isRootCanvas is
    /// not usable here: the panel is inactive at Start and reports itself as root.
    /// </summary>
    void ResolvePanel()
    {
        if (inventoryPanel != null || inventoryContent == null) return;
        Canvas canvas = inventoryContent.GetComponentInParent<Canvas>(true);
        Transform above = canvas != null ? canvas.transform.parent : null;
        if (above != null && above.GetComponentInParent<Canvas>(true) != null) inventoryPanel = canvas.gameObject;
        if (inventoryPanel == null)
            Debug.LogWarning("[UI] InventoryUI: inventory panel not found (set 'Inventory Panel' in the Inspector).");
    }

    void EnsureBuilt()
    {
        if (built || inventoryPanel == null) return;
        built = true;
        var theme = UITheme.Current;
        var panel = (RectTransform)inventoryPanel.transform;

        // Legacy scene content (title, scroll view, close button) is replaced.
        foreach (Transform child in panel) child.gameObject.SetActive(false);

        UIThemeApplier.Panel(inventoryPanel.GetComponent<Image>(), UIAccent.Equipment, alpha: 1f);
        UIThemeApplier.Place(panel, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, PanelSize);
        UIScreenFit.Apply(panel, PanelSize, 0.9f, 0.92f, capAtReferenceScale: true);

        var body = new GameObject("ThemedInventory", typeof(RectTransform));
        body.transform.SetParent(panel, false);
        var bodyRT = (RectTransform)body.transform;
        UIThemeApplier.Stretch(bodyRT);

        // ---- Header
        var title = theme.CreateText(bodyRT, "Title", UITextRole.Title);
        title.text = "Inventaire";
        UIThemeApplier.Place(title.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(Pad, -26f), new Vector2(360f, 44f));

        summaryText = theme.CreateText(bodyRT, "Summary", UITextRole.Small);
        summaryText.alignment = TextAlignmentOptions.MidlineLeft;
        UIThemeApplier.Place(summaryText.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(Pad + 230f, -32f), new Vector2(420f, 32f));

        headerCredits = theme.CreateText(bodyRT, "Credits", UITextRole.Price);
        headerCredits.alignment = TextAlignmentOptions.MidlineRight;
        headerCredits.fontStyle = FontStyles.Bold;
        UIThemeApplier.Place(headerCredits.rectTransform, Vector2.one, Vector2.one, Vector2.one,
            new Vector2(-(Pad + 52f), -24f), new Vector2(220f, 34f));

        var close = theme.CreateButton(bodyRT, "X", UIButtonKind.Secondary);
        UIThemeApplier.Button(close, UIButtonKind.Secondary);
        UIThemeApplier.Place((RectTransform)close.transform, Vector2.one, Vector2.one, Vector2.one,
            new Vector2(-Pad + 4f, -22f), new Vector2(40f, 34f));
        close.onClick.AddListener(CloseInventory);

        var divider = new GameObject("Divider", typeof(RectTransform), typeof(Image));
        divider.transform.SetParent(bodyRT, false);
        var dimg = divider.GetComponent<Image>();
        dimg.color = new Color(1f, 1f, 1f, 0.06f);
        dimg.raycastTarget = false;
        UIThemeApplier.Place((RectTransform)divider.transform, new Vector2(0f, 1f), Vector2.one, new Vector2(0.5f, 1f),
            new Vector2(0f, -(HeaderHeight - 8f)), new Vector2(-2f * Pad, 1f));

        // ---- Grids (left)
        listScroll = UIThemeApplier.CreateScrollList(bodyRT, "ItemGrid", out listContent, theme.spacing);
        var listRT = (RectTransform)listScroll.transform;
        listRT.anchorMin = Vector2.zero;
        listRT.anchorMax = new Vector2(0f, 1f);
        listRT.pivot = new Vector2(0f, 0.5f);
        listRT.offsetMin = new Vector2(Pad, FooterHeight);
        listRT.offsetMax = new Vector2(Pad + ListWidth, -HeaderHeight);
        listContent.GetComponent<VerticalLayoutGroup>().padding = new RectOffset(2, 0, 0, 8);

        // ---- Details (right)
        BuildDetailPane(bodyRT, theme);

        // ---- Footer hint
        var hint = theme.CreateText(bodyRT, "Hint", UITextRole.Small);
        hint.text = "Survol : détails rapides   ·   Clic : sélectionner   ·   I ou Échap : fermer";
        hint.color = theme.textDisabled;
        UIThemeApplier.Place(hint.rectTransform, Vector2.zero, new Vector2(1f, 0f), Vector2.zero,
            new Vector2(Pad, 14f), new Vector2(-2f * Pad, 24f));

        // ---- Tooltip, above everything else in the panel
        tooltip = ItemTooltip.Create(panel);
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
        detailEmpty.text = "Aucun objet à afficher.";
        detailEmpty.alignment = TextAlignmentOptions.Center;
        UIThemeApplier.Stretch(detailEmpty.rectTransform);

        detailRoot = new GameObject("Content", typeof(RectTransform));
        detailRoot.transform.SetParent(paneRT, false);
        var rootRT = (RectTransform)detailRoot.transform;
        UIThemeApplier.Stretch(rootRT, new Vector2(Pad, 80f), new Vector2(Pad, 20f));
        var layout = detailRoot.AddComponent<VerticalLayoutGroup>();
        layout.spacing = 8f;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        // Icon (64 px), top left of the pane; the row is hidden when the item has none.
        detailIconRow = new GameObject("IconRow", typeof(RectTransform));
        detailIconRow.transform.SetParent(rootRT, false);
        AddHeight(detailIconRow, UIIcons.DetailSize);
        detailIcon = UIIcons.CreateImage(detailIconRow.transform, null, UIIcons.DetailSize);
        UIThemeApplier.Place(detailIcon.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
            Vector2.zero, new Vector2(UIIcons.DetailSize, UIIcons.DetailSize));

        detailCategory = theme.CreateText(rootRT, "Category", UITextRole.Label);
        AddHeight(detailCategory.gameObject, 22f);

        detailName = theme.CreateText(rootRT, "Name", UITextRole.Heading);
        detailName.fontStyle = FontStyles.Bold;
        detailName.textWrappingMode = TextWrappingModes.Normal;
        detailName.overflowMode = TextOverflowModes.Ellipsis;
        detailName.alignment = TextAlignmentOptions.TopLeft;
        detailName.enableAutoSizing = true;
        detailName.fontSizeMax = theme.headingSize + 2f;
        detailName.fontSizeMin = theme.smallSize;
        AddHeight(detailName.gameObject, 34f);

        detailQuantity = InfoRow(rootRT, theme, "Quantité");
        quantityRow = detailQuantity.transform.parent.gameObject;

        // Description and characteristics: as tall as their text (TMP preferred height).
        detailDescription = theme.CreateText(rootRT, "Description", UITextRole.Muted);
        detailDescription.textWrappingMode = TextWrappingModes.Normal;
        detailDescription.alignment = TextAlignmentOptions.TopLeft;

        detailSpecs = theme.CreateText(rootRT, "Specs", UITextRole.Small);
        detailSpecs.color = theme.textPrimary;
        detailSpecs.textWrappingMode = TextWrappingModes.Normal;
        detailSpecs.alignment = TextAlignmentOptions.TopLeft;
        detailSpecs.lineSpacing = 6f;

        questRow = new GameObject("QuestBlock", typeof(RectTransform));
        questRow.transform.SetParent(rootRT, false);
        AddHeight(questRow, 74f);
        var qLabel = theme.CreateText(questRow.transform, "Label", UITextRole.Label);
        qLabel.text = "Mission";
        UIThemeApplier.Place(qLabel.rectTransform, new Vector2(0f, 1f), Vector2.one, new Vector2(0f, 1f),
            Vector2.zero, new Vector2(0f, 20f));
        detailQuest = theme.CreateText(questRow.transform, "Value", UITextRole.Body);
        detailQuest.color = theme.accentQuest;
        detailQuest.textWrappingMode = TextWrappingModes.Normal;
        detailQuest.overflowMode = TextOverflowModes.Ellipsis;
        detailQuest.alignment = TextAlignmentOptions.TopLeft;
        UIThemeApplier.Stretch(detailQuest.rectTransform, Vector2.zero, new Vector2(0f, 24f));

        excerptBlock = new GameObject("ExcerptBlock", typeof(RectTransform));
        excerptBlock.transform.SetParent(rootRT, false);
        AddHeight(excerptBlock, 130f);
        var eLabel = theme.CreateText(excerptBlock.transform, "Label", UITextRole.Label);
        eLabel.text = "Extrait";
        UIThemeApplier.Place(eLabel.rectTransform, new Vector2(0f, 1f), Vector2.one, new Vector2(0f, 1f),
            Vector2.zero, new Vector2(0f, 20f));
        detailExcerpt = theme.CreateText(excerptBlock.transform, "Value", UITextRole.Muted);
        detailExcerpt.fontStyle = FontStyles.Italic;
        detailExcerpt.textWrappingMode = TextWrappingModes.Normal;
        detailExcerpt.overflowMode = TextOverflowModes.Ellipsis;
        detailExcerpt.alignment = TextAlignmentOptions.TopLeft;
        UIThemeApplier.Stretch(detailExcerpt.rectTransform, Vector2.zero, new Vector2(0f, 24f));

        // Action, bottom of the pane.
        readButton = theme.CreateButton(paneRT, "Lire", UIButtonKind.Primary);
        UIThemeApplier.Place((RectTransform)readButton.transform, Vector2.zero, Vector2.zero, Vector2.zero,
            new Vector2(Pad, 20f), new Vector2(160f, 44f));
        consumeButton = theme.CreateButton(paneRT, "Consommer", UIButtonKind.Primary);
        UIThemeApplier.Place((RectTransform)consumeButton.transform, Vector2.zero, Vector2.zero, Vector2.zero,
            new Vector2(Pad, 20f), new Vector2(160f, 44f));
    }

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
