using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Inventory screen (key I), styled with the shared <see cref="UITheme"/> like
/// the quest journal. The panel comes from the Game scene (registered in
/// UnifiedUIManager as Inventory); its legacy content is hidden and the screen
/// is rebuilt at runtime inside it:
/// - header: title, « Sac » / « Fabriquer » tabs, summary, credits balance, close;
/// - left: two grids of icon cells, « Sac » (carried items, quantity in the corner)
///   then « Équipement » (owned tools and weapons); hovering a cell shows a tooltip
///   (name, description, characteristics), clicking selects it;
/// - right: the selected entry (icon, category, name, quantity, description,
///   characteristics, linked mission, excerpt of a readable item + « Lire » /
///   « Consommer »).
/// - « Fabriquer » tab: the craft screen (<see cref="CraftView"/>, same as the P panel) in place of
///   the grids and the pane. The inventory always opens on « Sac ».
/// Presentation only: data comes from <see cref="PlayerInventory"/> and
/// <see cref="PlayerEquipment"/>. The grid and the detail pane are shared with the shop
/// (<see cref="ItemGridView"/>, <see cref="ItemDetailPane"/>).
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

    ItemGridView grid;
    ItemDetailPane details;
    CraftView craftView;
    bool craftTab;
    Button bagTabButton;
    Button craftTabButton;

    RectTransform listContent;
    ScrollRect listScroll;
    TextMeshProUGUI summaryText;
    TextMeshProUGUI headerCredits;
    ItemTooltip tooltip;

    bool built;
    bool isOpen;
    bool wasPanelActive;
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
        if (craftView != null) craftView.Release();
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
            ShowTab(false);
        }
        else if (!active && wasPanelActive)
        {
            isOpen = false;
            if (craftView != null) craftView.SetVisible(false);
            if (tooltip != null) tooltip.Hide();
        }
        wasPanelActive = active;
        if (isOpen && craftTab && craftView != null) craftView.Tick();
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

        grid.Clear();

        List<Entry> items = CollectItems();
        List<Entry> equipment = CollectEquipment();

        int units = 0;
        foreach (Entry e in items) units += e.Quantity;
        var parts = new List<string>();
        if (items.Count > 0)
            parts.Add($"{items.Count} objet{(items.Count > 1 ? "s" : "")} ({units})");
        if (equipment.Count > 0)
            parts.Add($"{equipment.Count} équip.");
        summaryText.text = string.Join("  ·  ", parts);
        if (craftTab) UpdateCraftSummary();

        Entry selected = Find(items, grid.SelectedKey) ?? Find(equipment, grid.SelectedKey);
        if (selected == null) selected = items.Count > 0 ? items[0] : equipment.Count > 0 ? equipment[0] : null;
        grid.SelectedKey = selected != null ? selected.Key : null;

        grid.SectionTitle("Sac");
        if (items.Count == 0)
            grid.EmptyLine("Votre sac est vide. Les objets ramassés, achetés ou confiés pour une mission apparaîtront ici.");
        else
            grid.Grid("SacGrid", Cells(items));

        if (equipment.Count > 0)
        {
            grid.SectionTitle("Équipement");
            grid.Grid("EquipmentGrid", Cells(equipment));
        }

        ShowDetails(selected);
    }

    /// <summary>« Sac » (grids and pane) or « Fabriquer » (<see cref="CraftView"/>).</summary>
    void ShowTab(bool craft)
    {
        EnsureBuilt();
        if (!built) return;
        craftTab = craft;
        if (tooltip != null) tooltip.Hide();
        listScroll.gameObject.SetActive(!craft);
        details.Pane.SetActive(!craft);
        UIThemeApplier.Button(bagTabButton, craft ? UIButtonKind.Secondary : UIButtonKind.Primary, "Sac");
        UIThemeApplier.Button(craftTabButton, craft ? UIButtonKind.Primary : UIButtonKind.Secondary, "Fabriquer");
        if (craftView != null) craftView.SetVisible(craft);
        Refresh();
    }

    void UpdateCraftSummary()
    {
        if (craftView == null || summaryText == null) return;
        summaryText.text = craftView.Summary;
    }

    static List<ItemCellData> Cells(List<Entry> entries)
    {
        var list = new List<ItemCellData>(entries.Count);
        foreach (Entry e in entries)
        {
            Entry captured = e;
            list.Add(new ItemCellData
            {
                key = e.Key,
                id = e.id,
                name = e.name,
                icon = EntryIcon(e),
                accent = EntryAccent(e),
                bottomRight = e.item != null && e.Quantity > 1 ? "×" + e.Quantity : null,
                category = CategoryLabel(e),
                tooltipBody = () => TooltipBody(captured),
                payload = e,
            });
        }
        return list;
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

    void ShowDetails(Entry entry)
    {
        if (entry == null) { details.ShowEmpty(null); return; }

        details.Show(EntryIcon(entry), CategoryLabel(entry), EntryAccent(entry), entry.name);
        if (entry.item != null) details.SetRow(0, "Quantité", entry.Quantity.ToString());
        details.SetDescription(ItemInfo.Description(entry.id));
        details.SetSpecs(ItemInfo.Specs(entry.id));

        bool quest = entry.Quest;
        if (quest) details.SetBlock(0, "Mission", QuestLabel(entry.item), UITheme.Current.accentQuest);

        bool readable = entry.Readable;
        if (readable)
        {
            details.SetBlock(1, "Extrait", Excerpt(entry.item.readableContent, 220), null, italic: true);
            string title = entry.name;
            string body = entry.item.readableContent;
            string itemId = entry.id;
            ItemDetailPane.SetButton(details.Primary, "Lire", UIButtonKind.Primary, () => ReaderPanel.Show(title, body, itemId));
        }

        // Food and drink (SPEC_survie P2): « Consommer » eats one; the grid refreshes through OnItemsChanged.
        if (entry.item != null && !quest && ConsumableCatalog.IsEdible(entry.id) && PlayerVitals.Instance != null)
        {
            string id = entry.id;
            ItemDetailPane.SetButton(readable ? details.Secondary : details.Primary, "Consommer", UIButtonKind.Primary, () =>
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

        // Tabs: « Sac » / « Fabriquer » (the active one is the primary button).
        bagTabButton = theme.CreateButton(bodyRT, "Sac", UIButtonKind.Primary);
        UIThemeApplier.Place((RectTransform)bagTabButton.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(Pad + 190f, -28f), new Vector2(90f, 34f));
        bagTabButton.onClick.AddListener(() => { if (craftTab) ShowTab(false); });
        craftTabButton = theme.CreateButton(bodyRT, "Fabriquer", UIButtonKind.Secondary);
        UIThemeApplier.Place((RectTransform)craftTabButton.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(Pad + 288f, -28f), new Vector2(120f, 34f));
        craftTabButton.onClick.AddListener(() => { if (!craftTab) ShowTab(true); });

        // Summary: right-aligned, just left of the credits.
        summaryText = theme.CreateText(bodyRT, "Summary", UITextRole.Small);
        summaryText.alignment = TextAlignmentOptions.MidlineRight;
        summaryText.textWrappingMode = TextWrappingModes.NoWrap;
        summaryText.overflowMode = TextOverflowModes.Ellipsis;
        UIThemeApplier.Place(summaryText.rectTransform, Vector2.one, Vector2.one, Vector2.one,
            new Vector2(-(Pad + 52f + 220f + 12f), -32f), new Vector2(230f, 32f));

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
        details = ItemDetailPane.Build(bodyRT, new Vector2(Pad + ListWidth + Pad, FooterHeight), new Vector2(-Pad, -HeaderHeight),
            "Aucun objet à afficher.", 74f, 130f);

        // ---- Footer hint
        var hint = theme.CreateText(bodyRT, "Hint", UITextRole.Small);
        hint.text = "Survol : détails rapides   ·   Clic : sélectionner   ·   I ou Échap : fermer";
        hint.color = theme.textDisabled;
        UIThemeApplier.Place(hint.rectTransform, Vector2.zero, new Vector2(1f, 0f), Vector2.zero,
            new Vector2(Pad, 14f), new Vector2(-2f * Pad, 24f));

        // ---- Tooltip, above everything else in the panel
        tooltip = ItemTooltip.Create(panel);
        grid = new ItemGridView(listContent, tooltip, ListWidth);
        grid.Selected += cell => ShowDetails(cell.payload as Entry);

        // ---- « Fabriquer » tab: same place as the grids and the pane
        craftView = new CraftView(bodyRT,
            new Vector2(Pad, FooterHeight), new Vector2(Pad + ListWidth, -HeaderHeight),
            new Vector2(Pad + ListWidth + Pad, FooterHeight), new Vector2(-Pad, -HeaderHeight),
            tooltip, ListWidth);
        craftView.Rebuilt += () => { if (craftTab) UpdateCraftSummary(); };
    }

    #endregion
}
