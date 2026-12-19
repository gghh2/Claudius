using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Inventory screen (key I), styled with the shared <see cref="UITheme"/> like
/// the quest journal. The panel comes from the Game scene (registered in
/// UnifiedUIManager as Inventory); its legacy content is hidden and the screen
/// is rebuilt at runtime inside it:
/// - header: title, summary, credits balance, close (« Sac » / « Bête » tabs by the pack beast);
/// - left: two grids of icon cells, « Sac » (carried items, quantity in the corner)
///   then « Équipement » (owned tools and weapons); hovering a cell shows a tooltip
///   (name, description, characteristics), clicking selects it;
/// - right: the selected entry (icon, category, name, quantity, description,
///   characteristics, linked mission, excerpt of a readable item + « Lire » /
///   « Consommer »).
/// Crafting is not here any more (user decision of 2026-12-18): the « Fabriquer » tab of the panel tab bar
/// (<see cref="PanelTabBar"/>, key P) opens <see cref="CraftPanel"/>.
/// - « Bête » tab (user decision of 2026-12-16 « inventaire propre de la bête »), only by the player's own pack beast
///   (<see cref="DomesticAnimal.PackInReach"/>): the bag and the beast's baskets side by side in the grid; the pane
///   loads a stack on the beast or takes it back (double-click: the whole stack), each move one world request
///   (<see cref="DomesticAnimal.TryTransferPack"/>). Walking away from the beast closes the tab.
/// The inventory opens on « Bête » by the beast, else on « Sac ».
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

    // Layout, in theme reference units (the panel itself is GamePanelFrame.Size).
    const float Pad = 24f;
    const float HeaderHeight = 92f;
    const float FooterHeight = 52f;
    const float ListWidth = 480f;
    /// <summary>Credits in the header (« 12 345 cr »): narrow enough to leave room for the « Bête » tab.</summary>
    const float CreditsWidth = 130f;
    const string BeastTabLabel = "Bête";

    /// <summary>One cell: a carried item or an owned piece of equipment.</summary>
    class Entry
    {
        public string id;
        public string name;
        public InventoryItem item;          // null for equipment
        public EquipmentDefinition equip;   // null for an item
        public bool inPack;                 // a stack in the pack beast's baskets (« Bête » tab)
        public int Quantity => item != null ? item.quantity : 1;
        public bool Quest => item != null && !string.IsNullOrEmpty(item.questId);
        public bool Readable => item != null && !string.IsNullOrEmpty(item.readableContent);
        public string Key => (equip != null ? "eq:" : inPack ? "pk:" : "it:") + id;
    }

    ItemGridView grid;
    ItemDetailPane details;
    /// <summary>« Sac » tab: shown only with the « Bête » one, to come back from it.</summary>
    Button bagTabButton;
    /// <summary>« Bête » tab: the bag and the baskets of <see cref="beast"/>.</summary>
    bool beastTab;
    Button beastTabButton;
    DomesticAnimal beast;
    float nextBeastCheck;
    const float BeastCheckSeconds = 0.5f;

    RectTransform listContent;
    ScrollRect listScroll;
    TextMeshProUGUI summaryText;
    TextMeshProUGUI headerCredits;
    /// <summary>Weight of the bag over its capacity (F7 230645): a thin bar under the summary.</summary>
    RectTransform weightFill;
    Image weightFillImage;
    ItemTooltip tooltip;

    bool built;
    bool isOpen;
    bool wasPanelActive;
    bool equipmentSubscribed;
    PlayerVitals vitalsSubscribed;      // flask charges shown on the « gourde » cell
    PlayerWeapon weaponSubscribed;      // weapon in hand: « En main » on its cell
    int shownFlaskCharges = -1;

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
        if (PlayerRegistry.LocalWallet != null)
        {
            PlayerRegistry.LocalWallet.OnCreditsChanged += OnCreditsChanged;
            OnCreditsChanged(PlayerRegistry.LocalWallet.Credits);
        }
        if (PlayerRegistry.LocalInventory != null)
            PlayerRegistry.LocalInventory.OnItemsChanged += OnInventoryChanged;
        SubscribeEquipment();
    }

    void OnDestroy()
    {
        if (PlayerRegistry.LocalWallet != null)
            PlayerRegistry.LocalWallet.OnCreditsChanged -= OnCreditsChanged;
        if (PlayerRegistry.LocalInventory != null)
            PlayerRegistry.LocalInventory.OnItemsChanged -= OnInventoryChanged;
        if (equipmentSubscribed && PlayerRegistry.LocalEquipment != null)
            PlayerRegistry.LocalEquipment.OnEquipmentChanged -= OnEquipmentChanged;
        if (vitalsSubscribed != null) vitalsSubscribed.Changed -= OnVitalsChanged;
        if (weaponSubscribed != null) weaponSubscribed.Changed -= OnWeaponChanged;
        BindBeast(null);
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
            BindBeast(FindBeast());
            if (beast != null) ShowBeastTab(); else ShowBagTab();
        }
        else if (!active && wasPanelActive)
        {
            isOpen = false;
            if (tooltip != null) tooltip.Hide();
            BindBeast(null);
        }
        wasPanelActive = active;
        if (isOpen && Time.unscaledTime >= nextBeastCheck) CheckBeast();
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

    // Vitals change every tick: only a new flask charge count redraws the panel.
    void OnVitalsChanged()
    {
        if (!isOpen || vitalsSubscribed == null || vitalsSubscribed.FlaskCharges == shownFlaskCharges) return;
        Refresh();
    }

    // The weapon in hand changed (inventory button, keys, wheel): the « En main » tag follows.
    void OnWeaponChanged()
    {
        if (isOpen) Refresh();
    }

    void SubscribeWeapon()
    {
        PlayerWeapon w = PlayerRegistry.LocalWeapon;
        if (w == weaponSubscribed) return;
        if (weaponSubscribed != null) weaponSubscribed.Changed -= OnWeaponChanged;
        weaponSubscribed = w;
        if (w != null) w.Changed += OnWeaponChanged;
    }

    /// <summary>
    /// The entry can be taken in hand: a weapon of <see cref="WeaponCatalog"/>, or a fishing line (the rod,
    /// <see cref="WeaponCatalog.FishingRod"/>, BUG-20261215-224131).
    /// </summary>
    static bool Holdable(Entry entry) =>
        entry.equip != null && PlayerRegistry.LocalWeapon != null && WeaponCatalog.Holdable(entry.id) != null;

    static bool IsHeld(Entry entry)
    {
        if (entry.equip == null || PlayerRegistry.LocalWeapon == null) return false;
        WeaponDefinition w = PlayerRegistry.LocalWeapon.Equipped;
        if (w == null) return false;
        // The rod in hand carries the best line owned: that line's cell is « En main ».
        if (w.kind == WeaponKind.Rod) return entry.id == Fishing.HeldLineId;
        return w.id == entry.id;
    }

    /// <summary>Takes the weapon in hand, or puts it away when it already is (same as its number key, with the gesture).</summary>
    static void ToggleHold(Entry entry)
    {
        PlayerWeapon pw = PlayerRegistry.LocalWeapon;
        if (pw == null || !Holdable(entry)) return;
        PlayerControllerCC body = pw.GetComponent<PlayerControllerCC>();
        if (body != null && body.IsClimbing)
        {
            // Both hands on the rungs (BUG-20261215-234307).
            if (NotificationManager.Instance != null) NotificationManager.Instance.ShowInfo("Impossible sur une échelle.");
            return;
        }
        pw.RequestEquip(IsHeld(entry) ? null : entry.id);
    }

    void SubscribeVitals()
    {
        PlayerVitals v = PlayerRegistry.LocalVitals;
        if (v == vitalsSubscribed) return;
        if (vitalsSubscribed != null) vitalsSubscribed.Changed -= OnVitalsChanged;
        vitalsSubscribed = v;
        if (v != null) v.Changed += OnVitalsChanged;
    }

    /// <summary>« 2/3 » on the flask's cell, or null when the entry is not the flask (or no vitals).</summary>
    static string FlaskBadge(Entry entry)
    {
        if (entry.equip == null || entry.id != EquipmentCatalog.Flask || PlayerRegistry.LocalVitals == null) return null;
        return PlayerRegistry.LocalVitals.FlaskCharges + "/" + PlayerVitals.FlaskMaxCharges;
    }

    /// <summary>The flask's real content, for the detail pane and the tooltip: « Pleine — 3/3 gorgées », « Vide ».</summary>
    public static string FlaskStatus(int charges)
    {
        int max = PlayerVitals.FlaskMaxCharges;
        if (charges <= 0) return "Vide";
        if (charges >= max) return $"Pleine — {max}/{max} gorgées";
        return $"{charges}/{max} gorgée{(charges > 1 ? "s" : "")}";
    }

    static Color FlaskStatusColor(int charges)
    {
        UITheme theme = UITheme.Current;
        return charges <= 0 ? theme.accentWarning : charges >= PlayerVitals.FlaskMaxCharges ? theme.accentInfo : theme.textPrimary;
    }

    void OnEquipmentChanged(string id)
    {
        if (isOpen) Refresh();
    }

    // PlayerEquipment may wake after us: subscribed again at each refresh until it exists.
    void SubscribeEquipment()
    {
        if (equipmentSubscribed || PlayerRegistry.LocalEquipment == null) return;
        PlayerRegistry.LocalEquipment.OnEquipmentChanged += OnEquipmentChanged;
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
        if (PlayerRegistry.LocalWallet != null)
        {
            PlayerRegistry.LocalWallet.OnCreditsChanged -= OnCreditsChanged;
            PlayerRegistry.LocalWallet.OnCreditsChanged += OnCreditsChanged;
            OnCreditsChanged(PlayerRegistry.LocalWallet.Credits);
        }
        SubscribeEquipment();
        SubscribeVitals();
        SubscribeWeapon();
        shownFlaskCharges = PlayerRegistry.LocalVitals != null ? PlayerRegistry.LocalVitals.FlaskCharges : -1;

        grid.Clear();
        if (beastTabButton != null) beastTabButton.gameObject.SetActive(beast != null);
        if (bagTabButton != null) bagTabButton.gameObject.SetActive(beast != null);
        if (beastTab) { RefreshBeast(); return; }

        List<Entry> items = CollectItems();
        List<Entry> equipment = CollectEquipment();

        int units = 0;
        foreach (Entry e in items) units += e.Quantity;
        var parts = new List<string>();
        if (items.Count > 0)
            parts.Add($"{items.Count} objet{(items.Count > 1 ? "s" : "")} ({units})");
        if (equipment.Count > 0)
            parts.Add($"{equipment.Count} équip.");
        // Weight / capacity (F7 230645): 20 kg, 45 with the basket; over 100 % overloaded, over 130 % too heavy.
        float carried = InventoryWeight.PlayerCarried, capacity = InventoryWeight.PlayerCapacity;
        float ratio = carried / Mathf.Max(0.01f, capacity);
        parts.Add($"{InventoryWeight.Format(carried)} / {Mathf.RoundToInt(capacity)} kg");
        summaryText.text = string.Join("  ·  ", parts);
        if (weightFill != null)
        {
            var th = UITheme.Current;
            weightFill.anchorMax = new Vector2(Mathf.Clamp01(ratio / InventoryWeight.BlockRatio), 1f);
            LoadLevel level = InventoryWeight.LoadOf(ratio);
            weightFillImage.color = level == LoadLevel.TooHeavy ? th.accentError : level == LoadLevel.Overloaded ? th.accentWarning : th.accentInfo;
        }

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

    /// <summary>« Sac »: the grids and the pane.</summary>
    void ShowBagTab() => ShowTab(false);

    /// <summary>« Bête » (the bag and the baskets): only by the beast.</summary>
    void ShowBeastTab() => ShowTab(beast != null);

    void ShowTab(bool beastSide)
    {
        EnsureBuilt();
        if (!built) return;
        beastTab = beastSide;
        if (tooltip != null) tooltip.Hide();
        UIThemeApplier.Button(bagTabButton, beastTab ? UIButtonKind.Secondary : UIButtonKind.Primary, "Sac");
        if (beastTabButton != null) UIThemeApplier.Button(beastTabButton, beastTab ? UIButtonKind.Primary : UIButtonKind.Secondary, BeastTabLabel);
        Refresh();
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
                bottomRight = e.item != null && e.Quantity > 1 ? "×" + e.Quantity : FlaskBadge(e),
                category = CategoryLabel(e),
                tooltipBody = () => TooltipBody(captured),
                payload = e,
                held = IsHeld(e),
                activated = Holdable(e) ? (System.Action)(() => ToggleHold(captured)) : null,
            });
        }
        return list;
    }

    static List<Entry> CollectItems()
    {
        var list = new List<Entry>();
        if (PlayerRegistry.LocalInventory != null)
        {
            foreach (InventoryItem item in PlayerRegistry.LocalInventory.items)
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
        PlayerEquipment owned = PlayerRegistry.LocalEquipment;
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
        // Weight of the stack (one: in the specs, « Poids : »).
        float stackKg = entry.item != null ? InventoryWeight.WeightOf(entry.item) * entry.Quantity
                      : entry.id == EquipmentCatalog.Flask && PlayerRegistry.LocalVitals != null ? InventoryWeight.FlaskWeight(PlayerRegistry.LocalVitals.FlaskCharges)
                      : InventoryWeight.WeightOf(entry.id);
        if (stackKg > 0f) details.SetRow(2, "Poids", InventoryWeight.Format(stackKg));
        bool primaryUsed = false;
        if (FlaskBadge(entry) != null)
        {
            int charges = PlayerRegistry.LocalVitals.FlaskCharges;
            details.SetRow(0, "Contenu", FlaskStatus(charges), FlaskStatusColor(charges));
        }
        if (Holdable(entry))
        {
            bool held = IsHeld(entry);
            details.SetRow(1, "État", held ? "En main" : "Rangé", held ? UITheme.Current.accentSuccess : (Color?)null);
            Entry captured = entry;
            ItemDetailPane.SetButton(details.Primary, held ? "Ranger" : "Prendre en main",
                held ? UIButtonKind.Secondary : UIButtonKind.Primary, () => ToggleHold(captured));
            primaryUsed = true;
        }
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
            primaryUsed = true;
        }

        // « Cuire 1 » / « Cuire tout » (BUG-20261217-213129, decision 2026-12-17): raw meat or fish by a burning fire.
        // The inventory closes and one piece, or the stack piece after piece, goes on the fire (HuntInteraction.RequestCook:
        // the same request as holding E at the fire).
        int cookButtons = !quest && !readable ? CookButtons(entry) : 0;
        bool cookUsed = cookButtons > 0;
        if (cookUsed) primaryUsed = true;

        // Food and drink (SPEC_survie P2): « Consommer » eats one; the grid refreshes through OnItemsChanged.
        bool secondaryUsed = cookButtons > 1;
        if (entry.item != null && !quest && !cookUsed && ConsumableCatalog.IsEdible(entry.id) && PlayerRegistry.LocalVitals != null)
        {
            string id = entry.id;
            ItemDetailPane.SetButton(readable ? details.Secondary : details.Primary, "Consommer", UIButtonKind.Primary, () =>
            {
                if (PlayerRegistry.LocalVitals != null) PlayerRegistry.LocalVitals.Consume(id);
            });
            if (readable) secondaryUsed = true; else primaryUsed = true;
        }

        // « Poser au sol » (F7 230645): the whole stack, in front of the player, picked up again by walking onto it
        // (GroundItem). Not the mission items (the quest needs them) nor the equipment. Third button of the row when
        // « Cuire 1 » / « Cuire tout » take the first two.
        if (entry.item != null && !quest && (!secondaryUsed || cookButtons > 1))
        {
            InventoryItem dropped = entry.item;
            if (cookButtons > 1) details.SetThirdButton("Poser au sol", UIButtonKind.Secondary, () => DropStack(dropped));
            else ItemDetailPane.SetButton(primaryUsed ? details.Secondary : details.Primary, "Poser au sol", UIButtonKind.Secondary,
                () => DropStack(dropped));
        }
    }

    /// <summary>
    /// The cooking buttons when the raw entry can go on a burning fire: « Cuire 1 » (primary) and « Cuire tout »
    /// (secondary) for a stack, « Cuire » alone for a single piece; else a note why not. Returns the buttons used (0 to 2).
    /// </summary>
    int CookButtons(Entry entry)
    {
        if (entry.item == null || !CampfireCooking.IsRaw(entry.id) || PlayerRegistry.LocalVitals == null) return 0;
        HuntInteraction cook = PlayerRegistry.LocalVitals.GetComponent<HuntInteraction>();
        Vector3 at = PlayerRegistry.LocalVitals.transform.position;
        if (cook == null || CampfireCooking.FindFire(at) == null)
        {
            details.SetNote(CampfireCooking.FindAnyFire(at) != null ? "Ce feu ne brûle pas : il ne cuit rien."
                                                                    : "Se fait griller près d'un feu allumé.");
            return 0;
        }
        string id = entry.id;
        int n = entry.Quantity;
        int seconds = Mathf.RoundToInt(CampfireCooking.CookSeconds);
        ItemDetailPane.SetButton(details.Primary, n > 1 ? "Cuire 1" : "Cuire", UIButtonKind.Primary, () =>
        {
            if (cook != null && cook.RequestCook(id, 1)) CloseInventory();
        });
        if (n <= 1)
        {
            details.SetNote($"Sur le feu : {seconds} s. {GameInput.Label(GameAction.Interact, "E")} ou s'éloigner : arrêter.");
            return 1;
        }
        ItemDetailPane.SetButton(details.Secondary, "Cuire tout", UIButtonKind.Primary, () =>
        {
            if (cook != null && cook.RequestCook(id, 0)) CloseInventory();
        });
        details.SetNote($"Tout : les {n} morceaux l'un après l'autre ({seconds} s chacun). {GameInput.Label(GameAction.Interact, "E")} ou s'éloigner : arrêter.");
        return 2;
    }

    /// <summary>The stack goes on the ground in front of the player (<see cref="GroundItem"/>).</summary>
    static void DropStack(InventoryItem item)
    {
        PlayerInventory inv = PlayerRegistry.LocalInventory;
        if (inv == null || item == null || item.quantity <= 0) return;
        string id = item.itemName, readable = item.readableContent;
        int qty = item.quantity;
        if (!GroundItem.TryDrop(PlayerRegistry.LocalIdentity, id, qty, readable)) return;   // the world request (ADR 0003)
        if (NotificationManager.Instance != null)
            NotificationManager.Instance.ShowInfo($"Posé au sol : {ConsumableCatalog.DisplayName(id)}" + (qty > 1 ? $" ×{qty}" : ""));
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
        if (IsHeld(entry)) lines.Add($"<color=#{UIThemeApplier.Hex(theme.accentSuccess)}>En main</color>");
        else if (Holdable(entry) && !GameInput.UsingPad) lines.Add("Double-clic : prendre en main");   // pad: the « Prendre en main » button
        if (FlaskBadge(entry) != null)
        {
            int charges = PlayerRegistry.LocalVitals.FlaskCharges;
            if (lines.Count > 0) lines.Add("");
            lines.Add($"<color=#{UIThemeApplier.Hex(FlaskStatusColor(charges))}>Contenu : {FlaskStatus(charges)}</color>");
        }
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

    #region Pack beast (« Bête » tab)

    static GameObject Player => PlayerRegistry.LocalVitals != null ? PlayerRegistry.LocalVitals.gameObject : null;

    static DomesticAnimal FindBeast() => DomesticAnimal.PackInReach(Player);

    void BindBeast(DomesticAnimal a)
    {
        if (beast == a) return;
        if (beast != null) beast.PackChanged -= OnPackChanged;
        beast = a;
        if (beast != null) beast.PackChanged += OnPackChanged;
    }

    void OnPackChanged()
    {
        if (isOpen && beastTab) Refresh();
    }

    /// <summary>The beast walked off (or another came by): the tab follows.</summary>
    void CheckBeast()
    {
        nextBeastCheck = Time.unscaledTime + BeastCheckSeconds;
        DomesticAnimal now = FindBeast();
        if (now == beast) return;
        BindBeast(now);
        if (beastTab && now == null) ShowBagTab();
        else Refresh();
    }

    void RefreshBeast()
    {
        float carried = InventoryWeight.PlayerCarried, capacity = InventoryWeight.PlayerCapacity;
        float ratio = carried / Mathf.Max(0.01f, capacity);
        float packKg = beast != null ? beast.PackKg : 0f;
        summaryText.text = $"Sac {InventoryWeight.Format(carried)} / {Mathf.RoundToInt(capacity)} kg  ·  Bête {InventoryWeight.Format(packKg)} / {DomesticAnimal.PackCapacityKg:0} kg";
        if (weightFill != null)
        {
            var th = UITheme.Current;
            weightFill.anchorMax = new Vector2(Mathf.Clamp01(ratio / InventoryWeight.BlockRatio), 1f);
            LoadLevel level = InventoryWeight.LoadOf(ratio);
            weightFillImage.color = level == LoadLevel.TooHeavy ? th.accentError : level == LoadLevel.Overloaded ? th.accentWarning : th.accentInfo;
        }

        List<Entry> items = CollectItems();
        List<Entry> pack = CollectPack(beast);
        Entry selected = Find(items, grid.SelectedKey) ?? Find(pack, grid.SelectedKey);
        if (selected == null) selected = items.Count > 0 ? items[0] : pack.Count > 0 ? pack[0] : null;
        grid.SelectedKey = selected != null ? selected.Key : null;

        grid.SectionTitle("Votre sac");
        if (items.Count == 0) grid.EmptyLine("Votre sac est vide.");
        else grid.Grid("SacGrid", BeastCells(items));

        grid.SectionTitle($"Paniers de la bête ({InventoryWeight.Format(packKg)} / {DomesticAnimal.PackCapacityKg:0} kg)");
        if (pack.Count == 0) grid.EmptyLine(GameInput.Pick("Ses paniers sont vides. Choisissez un objet du sac puis « Charger sur la bête » (double-clic : toute la pile).",
                                              "Ses paniers sont vides. Choisissez un objet du sac puis « Charger sur la bête »."));
        else grid.Grid("PackGrid", BeastCells(pack));

        ShowBeastDetails(selected);
    }

    static List<Entry> CollectPack(DomesticAnimal a)
    {
        var list = new List<Entry>();
        if (a == null) return list;
        foreach (InventoryItem item in a.PackItems)
            if (item != null && item.quantity > 0)
                list.Add(new Entry { id = item.itemName, name = DisplayName(item), item = item, inPack = true });
        list.Sort((x, y) => string.Compare(x.name, y.name, System.StringComparison.CurrentCultureIgnoreCase));
        return list;
    }

    List<ItemCellData> BeastCells(List<Entry> entries)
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
                bottomRight = e.Quantity > 1 ? "×" + e.Quantity : null,
                category = e.inPack ? "Paniers de la bête" : CategoryLabel(e),
                tooltipBody = () => TooltipBody(captured),
                payload = e,
                dimmed = e.Quest,
                activated = e.Quest ? null : (System.Action)(() => Transfer(captured, captured.Quantity)),
            });
        }
        return list;
    }

    void ShowBeastDetails(Entry entry)
    {
        if (entry == null) { details.ShowEmpty("Rien à charger ni à reprendre."); return; }
        details.Show(EntryIcon(entry), entry.inPack ? "Paniers de la bête" : CategoryLabel(entry), EntryAccent(entry), entry.name);
        details.SetRow(0, "Quantité", entry.Quantity.ToString());
        float stackKg = InventoryWeight.WeightOf(entry.item) * entry.Quantity;
        if (stackKg > 0f) details.SetRow(2, "Poids", InventoryWeight.Format(stackKg));
        details.SetDescription(ItemInfo.Description(entry.id));
        if (entry.Quest)
        {
            details.SetBlock(0, "Mission", "Les objets de mission restent dans votre sac.", UITheme.Current.accentQuest);
            return;
        }
        Entry captured = entry;
        string verb = entry.inPack ? "Reprendre" : "Charger sur la bête";
        ItemDetailPane.SetButton(details.Primary, entry.Quantity > 1 ? $"{verb} (×{entry.Quantity})" : verb, UIButtonKind.Primary,
            () => Transfer(captured, captured.Quantity));
        if (entry.Quantity > 1)
            ItemDetailPane.SetButton(details.Secondary, entry.inPack ? "Reprendre 1" : "Charger 1", UIButtonKind.Secondary,
                () => Transfer(captured, 1));
    }

    /// <summary>The request: <paramref name="qty"/> of the stack, into the baskets or back into the bag.</summary>
    void Transfer(Entry entry, int qty)
    {
        if (entry == null || entry.item == null || beast == null) return;
        int moved = beast.TryTransferPack(Player, PlayerRegistry.LocalInventory, entry.id, qty, !entry.inPack, out string refusal);
        if (moved <= 0)
        {
            if (!string.IsNullOrEmpty(refusal) && NotificationManager.Instance != null) NotificationManager.Instance.ShowWarning(refusal);
        }
        else if (moved < qty && NotificationManager.Instance != null)
        {
            NotificationManager.Instance.ShowInfo(entry.inPack
                ? $"Repris : {moved} sur {qty} — votre sac est trop lourd pour le reste."
                : $"Chargé : {moved} sur {qty} — les paniers sont pleins.");
        }
        Refresh();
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
        GamePanelFrame.Apply(panel);   // same size and place as the other player panels

        var body = new GameObject("ThemedInventory", typeof(RectTransform));
        body.transform.SetParent(panel, false);
        var bodyRT = (RectTransform)body.transform;
        UIThemeApplier.Stretch(bodyRT);

        // ---- Header
        var title = theme.CreateText(bodyRT, "Title", UITextRole.Title);
        title.text = "Inventaire";
        UIThemeApplier.Place(title.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(Pad, -26f), new Vector2(360f, 44f));

        // Tabs « Sac » / « Bête », only by the pack beast (the active one is the primary button). No « Fabriquer »
        // here any more: the panel tab bar's « Fabriquer » (P) opens the craft panel (user decision of 2026-12-18).
        bagTabButton = theme.CreateButton(bodyRT, "Sac", UIButtonKind.Primary);
        UIThemeApplier.Place((RectTransform)bagTabButton.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(Pad + 190f, -28f), new Vector2(90f, 34f));
        bagTabButton.onClick.AddListener(() => { if (beastTab) ShowBagTab(); });
        bagTabButton.gameObject.SetActive(false);
        beastTabButton = theme.CreateButton(bodyRT, BeastTabLabel, UIButtonKind.Secondary);
        UIThemeApplier.Place((RectTransform)beastTabButton.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(Pad + 288f, -28f), new Vector2(90f, 34f));
        beastTabButton.onClick.AddListener(() => { if (!beastTab && beast != null) ShowBeastTab(); });
        beastTabButton.gameObject.SetActive(false);

        // Summary: right-aligned, just left of the credits.
        summaryText = theme.CreateText(bodyRT, "Summary", UITextRole.Small);
        summaryText.alignment = TextAlignmentOptions.MidlineRight;
        summaryText.textWrappingMode = TextWrappingModes.NoWrap;
        summaryText.overflowMode = TextOverflowModes.Ellipsis;
        UIThemeApplier.Place(summaryText.rectTransform, Vector2.one, Vector2.one, Vector2.one,
            new Vector2(-(Pad + 52f + CreditsWidth + 12f), -32f), new Vector2(230f, 32f));

        // Weight bar under the summary (F7 230645): full width = 130 % (nothing more taken).
        var track = new GameObject("WeightTrack", typeof(RectTransform), typeof(Image));
        track.transform.SetParent(bodyRT, false);
        var timg = track.GetComponent<Image>();
        timg.color = new Color(1f, 1f, 1f, 0.12f);
        timg.raycastTarget = false;
        UIThemeApplier.Place((RectTransform)track.transform, Vector2.one, Vector2.one, Vector2.one,
            new Vector2(-(Pad + 52f + CreditsWidth + 12f), -64f), new Vector2(230f, 4f));
        var fill = new GameObject("WeightFill", typeof(RectTransform), typeof(Image));
        fill.transform.SetParent(track.transform, false);
        weightFillImage = fill.GetComponent<Image>();
        weightFillImage.raycastTarget = false;
        weightFill = (RectTransform)fill.transform;
        UIThemeApplier.Stretch(weightFill);
        weightFill.anchorMax = new Vector2(0f, 1f);

        headerCredits = theme.CreateText(bodyRT, "Credits", UITextRole.Price);
        headerCredits.alignment = TextAlignmentOptions.MidlineRight;
        headerCredits.fontStyle = FontStyles.Bold;
        UIThemeApplier.Place(headerCredits.rectTransform, Vector2.one, Vector2.one, Vector2.one,
            new Vector2(-(Pad + 52f), -24f), new Vector2(CreditsWidth, 34f));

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
        InputHintText.Bind(hint, "Survol : détails rapides   ·   Clic : sélectionner   ·   Double-clic : prendre en main   ·   I ou Échap : fermer",
            "A : sélectionner   ·   LB / RB : onglets   ·   croix haut ou B : fermer");
        hint.color = theme.textDisabled;
        UIThemeApplier.Place(hint.rectTransform, Vector2.zero, new Vector2(1f, 0f), Vector2.zero,
            new Vector2(Pad, 14f), new Vector2(-2f * Pad, 24f));

        // ---- Tooltip, above everything else in the panel
        tooltip = ItemTooltip.Create(panel);
        grid = new ItemGridView(listContent, tooltip, ListWidth);
        grid.Selected += cell => { if (beastTab) ShowBeastDetails(cell.payload as Entry); else ShowDetails(cell.payload as Entry); };
    }

    #endregion
}
