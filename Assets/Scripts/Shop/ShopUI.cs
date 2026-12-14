using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// UI auto-construite pour une boutique. Singleton. OpenFor(Shop) affiche
/// le catalogue ; chaque entrée a un bouton "Acheter" qui débite le wallet
/// et ajoute l'objet à l'inventaire. Deux onglets (Lot 4) : « Acheter » montre
/// les quantités en rayon et les prix du jour (ShopStock) ; « Vendre » liste la
/// viande, les peaux, le bois et les herbes du joueur que la boutique rachète,
/// versés aux réserves de son hameau.
/// </summary>
public class ShopUI : MonoBehaviour
{
    public static ShopUI Instance { get; private set; }

    GameObject root;
    Transform itemsContainer;
    TextMeshProUGUI titleText;
    TextMeshProUGUI creditsText;
    Shop currentShop;
    Transform tabsContainer;
    bool sellTab;
    public bool IsOpen => root != null && root.activeSelf;

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        BuildUI();
        SetVisible(false);
    }

    void OnDestroy()
    {
        if (IsOpen) Time.timeScale = 1f; // never leave the game frozen behind us
        if (PlayerWallet.Instance != null)
            PlayerWallet.Instance.OnCreditsChanged -= OnWalletChanged;
    }

    void OnEnable()
    {
        if (PlayerWallet.Instance != null)
            PlayerWallet.Instance.OnCreditsChanged += OnWalletChanged;
    }

    void Update()
    {
        if (DevConsole.Instance != null && DevConsole.Instance.IsOpen) return;
        if (root != null && root.activeSelf && Input.GetKeyDown(KeyCode.Escape))
        {
            Close();
        }
    }

    // Layout (reference resolution from UITheme, scaled with the screen height).
    const float PanelWidth = 820f;
    const float PanelHeight = 700f;     // maximum: 7 rows (and the tabs)
    const float HeaderHeight = 134f;   // title, balance, then the Acheter / Vendre tabs
    const float TabWidth = 150f;
    const float TabHeight = 34f;
    const float FooterHeight = 76f;
    const float RowSpacing = 6f;
    const float RowHeight = 62f;
    const float PriceColumnWidth = 110f;
    const float ButtonWidth = 120f;
    const float RowPadding = 16f;

    void BuildUI()
    {
        var theme = UITheme.Current;

        var cgo = new GameObject("ShopCanvas");
        cgo.transform.SetParent(transform);
        var canvas = cgo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 200;
        theme.StyleScaler(cgo.AddComponent<CanvasScaler>());
        cgo.AddComponent<GraphicRaycaster>();
        cgo.AddComponent<DedicatedCanvas>();

        root = new GameObject("ShopPanel");
        root.transform.SetParent(cgo.transform, false);
        var rt = root.AddComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.5f, 0.5f);
        rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(PanelWidth, PanelHeight);
        var bg = root.AddComponent<Image>();
        theme.StylePanel(bg, UIAccent.Credits);
        // Modal: fully opaque so world labels (NPC names) never show through.
        bg.color = new Color(bg.color.r, bg.color.g, bg.color.b, 1f);

        // Header: shop name on the left, balance on the right.
        titleText = theme.CreateText(root.transform, "Title", UITextRole.Title);
        var trt = titleText.rectTransform;
        trt.anchorMin = new Vector2(0, 1); trt.anchorMax = new Vector2(1, 1); trt.pivot = new Vector2(0, 1);
        trt.offsetMin = new Vector2(28, -70); trt.offsetMax = new Vector2(-220, -22);

        var balanceLabel = theme.CreateText(root.transform, "BalanceLabel", UITextRole.Label);
        balanceLabel.text = "Vos crédits";
        balanceLabel.alignment = TextAlignmentOptions.BottomRight;
        var blrt = balanceLabel.rectTransform;
        blrt.anchorMin = blrt.anchorMax = blrt.pivot = new Vector2(1, 1);
        blrt.anchoredPosition = new Vector2(-28, -22);
        blrt.sizeDelta = new Vector2(200, 20);

        creditsText = theme.CreateText(root.transform, "Credits", UITextRole.Price);
        creditsText.alignment = TextAlignmentOptions.TopRight;
        var crt = creditsText.rectTransform;
        crt.anchorMin = crt.anchorMax = crt.pivot = new Vector2(1, 1);
        crt.anchoredPosition = new Vector2(-28, -44);
        crt.sizeDelta = new Vector2(200, 30);

        // Tabs: Acheter / Vendre, rebuilt with the list (the active one is the primary button).
        var tabsGo = new GameObject("Tabs");
        tabsGo.transform.SetParent(root.transform, false);
        var tabsRt = tabsGo.AddComponent<RectTransform>();
        tabsRt.anchorMin = new Vector2(0, 1); tabsRt.anchorMax = new Vector2(1, 1); tabsRt.pivot = new Vector2(0, 1);
        tabsRt.offsetMin = new Vector2(28, -(HeaderHeight - 8)); tabsRt.offsetMax = new Vector2(-28, -(HeaderHeight - 8 - TabHeight));
        var tabsLayout = tabsGo.AddComponent<HorizontalLayoutGroup>();
        tabsLayout.spacing = 8f;
        tabsLayout.childAlignment = TextAnchor.MiddleLeft;
        tabsLayout.childForceExpandWidth = false;
        tabsLayout.childForceExpandHeight = true;
        tabsLayout.childControlWidth = true;
        tabsLayout.childControlHeight = true;
        tabsContainer = tabsGo.transform;

        // Item list (no ScrollRect: the catalogue is capped at 7 rows, see EquipmentStock).
        var listGo = new GameObject("Items");
        listGo.transform.SetParent(root.transform, false);
        var listRt = listGo.AddComponent<RectTransform>();
        listRt.anchorMin = new Vector2(0, 0);
        listRt.anchorMax = new Vector2(1, 1);
        listRt.offsetMin = new Vector2(20, FooterHeight);
        listRt.offsetMax = new Vector2(-20, -HeaderHeight);
        var layout = listGo.AddComponent<VerticalLayoutGroup>();
        layout.spacing = RowSpacing;
        layout.childAlignment = TextAnchor.UpperCenter;
        layout.childForceExpandHeight = false;
        layout.childForceExpandWidth = true;
        layout.childControlHeight = true;
        layout.childControlWidth = true;
        itemsContainer = listGo.transform;

        var closeBtn = theme.CreateButton(root.transform, "Fermer (ESC)", UIButtonKind.Secondary);
        var closeRt = (RectTransform)closeBtn.transform;
        closeRt.anchorMin = new Vector2(0.5f, 0);
        closeRt.anchorMax = new Vector2(0.5f, 0);
        closeRt.pivot = new Vector2(0.5f, 0);
        closeRt.anchoredPosition = new Vector2(0, 18);
        closeRt.sizeDelta = new Vector2(200, 44);
        closeBtn.onClick.AddListener(Close);
    }

    public void OpenFor(Shop shop)
    {
        currentShop = shop;
        sellTab = false;
        titleText.text = shop.GetShopName();
        UpdateCredits();
        Rebuild();
        SetVisible(true);
        // Like the dialogue: the world stops while browsing (creatures, NPCs,
        // physics). The shop is not a UnifiedUIManager panel (it opens over the
        // dialogue), so it applies the same rule itself.
        Time.timeScale = 0f;
        FindFirstObjectByType<PlayerControllerCC>()?.EnableControls(false);
    }

    public void Close()
    {
        SetVisible(false);
        ResumeIfNothingElseBlocks();
    }

    /// <summary>
    /// Opened over the dialogue, the dialogue still owns time and controls; on
    /// its own, the shop gives them back. Not a saved timeScale: the dialogue
    /// may have closed meanwhile, and restoring 0 would freeze the game.
    /// </summary>
    static void ResumeIfNothingElseBlocks()
    {
        var ui = UnifiedUIManager.Instance;
        if (ui != null && ui.IsBlockingGameplay()) return;
        Time.timeScale = 1f;
        FindFirstObjectByType<PlayerControllerCC>()?.EnableControls(true);
    }

    bool savedDialogueInputInteractable;
    bool savedDialogueState;

    void SetVisible(bool v)
    {
        root.SetActive(v);
        if (v)
        {
            // Curseur visible géré par SmartCursorManager (UnifiedUIManager n'est
            // pas dans le flow ici, on doit forcer la visibilité manuellement).
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;

            // Si la boutique s'ouvre par-dessus un dialogue, on capture le
            // focus : sinon les frappes vont dans l'input field du dialogue
            // derriere. On desactive son interactable et on deselectionne.
            savedDialogueState = false;
            if (DialogueUI.Instance != null
                && DialogueUI.Instance.IsDialogueOpen()
                && DialogueUI.Instance.playerInputField != null)
            {
                savedDialogueState = true;
                savedDialogueInputInteractable = DialogueUI.Instance.playerInputField.interactable;
                DialogueUI.Instance.playerInputField.interactable = false;
                DialogueUI.Instance.playerInputField.DeactivateInputField();
            }
            var es = UnityEngine.EventSystems.EventSystem.current;
            if (es != null) es.SetSelectedGameObject(null);
        }
        else
        {
            // Restore : le dialogue derriere peut a nouveau capter le focus.
            if (savedDialogueState
                && DialogueUI.Instance != null
                && DialogueUI.Instance.playerInputField != null)
            {
                DialogueUI.Instance.playerInputField.interactable = savedDialogueInputInteractable;
                DialogueUI.Instance.playerInputField.ActivateInputField();
            }
            savedDialogueState = false;
        }
    }

    void Rebuild()
    {
        foreach (Transform c in itemsContainer) Destroy(c.gameObject);
        if (currentShop == null) return;
        BuildTabs();
        int count;
        if (sellTab) count = BuildSellRows();
        else
        {
            foreach (var item in currentShop.catalog)
            {
                BuildRow(item);
            }
            count = currentShop.catalog.Count;
        }
        // Panel height fits the rows (no empty well under a short catalogue).
        int rows = Mathf.Max(3, count);
        float h = HeaderHeight + FooterHeight + rows * RowHeight + (rows - 1) * RowSpacing + 8f;
        ((RectTransform)root.transform).sizeDelta = new Vector2(PanelWidth, Mathf.Min(PanelHeight, h));
    }

    /// <summary>
    /// One row: [name + tag / description] [price, right-aligned] [button].
    /// Every block is anchored to the row's edges, so nothing overlaps
    /// whatever the panel width; long descriptions end with an ellipsis.
    /// Equipment rows get the equipment accent bar on the left.
    /// </summary>
    void BuildRow(ShopItem item)
    {
        var theme = UITheme.Current;
        // Functional equipment (EquipmentCatalog) shows its display name, a tag, and "Possédé" once bought.
        var equip = EquipmentCatalog.Get(item.itemName);
        bool owned = equip != null && PlayerEquipment.Instance != null && PlayerEquipment.Instance.Has(equip.id);

        var row = new GameObject($"Row_{item.itemName}");
        row.transform.SetParent(itemsContainer, false);
        row.AddComponent<RectTransform>();
        var bg = row.AddComponent<Image>();
        if (equip != null) theme.StyleCard(bg, theme.cardColor, UIAccent.Equipment);
        else theme.StyleCard(bg, theme.cardColor);
        var le = row.AddComponent<LayoutElement>();
        le.minHeight = RowHeight;
        le.preferredHeight = RowHeight;

        float textRight = RowPadding + ButtonWidth + 12f + PriceColumnWidth + 12f;

        // Icon (32 px), left; the texts start after it.
        Image icon = UIIcons.CreateImage(row.transform, UIIcons.ForItem(item.itemName), UIIcons.ListSize);
        icon.rectTransform.anchorMin = icon.rectTransform.anchorMax = icon.rectTransform.pivot = new Vector2(0f, 0.5f);
        icon.rectTransform.anchoredPosition = new Vector2(RowPadding, 0f);
        float textLeft = RowPadding + UIIcons.ListSize + 12f;

        // Line 1: name (+ tag).
        var nameTxt = theme.CreateText(row.transform, "Name", UITextRole.Heading);
        Anchor(nameTxt.rectTransform, new Vector2(0, 0.5f), new Vector2(1, 1), new Vector2(textLeft, 0), new Vector2(-textRight, -6));
        nameTxt.alignment = TextAlignmentOptions.BottomLeft;
        string tagHex = ColorUtility.ToHtmlStringRGB(theme.accentEquipment);
        nameTxt.text = equip != null
            ? $"{equip.displayName}  <size={theme.labelSize}><color=#{tagHex}>ÉQUIPEMENT</color></size>"
            : ConsumableCatalog.DisplayName(item.itemName); // accents of the catalogues (« Flèche »), FormatName otherwise

        // Line 2: description, one line, ellipsis.
        var descTxt = theme.CreateText(row.transform, "Description", UITextRole.Small);
        Anchor(descTxt.rectTransform, new Vector2(0, 0), new Vector2(1, 0.5f), new Vector2(textLeft, 6), new Vector2(-textRight, 0));
        descTxt.alignment = TextAlignmentOptions.TopLeft;
        descTxt.text = item.description ?? "";

        // Price column, right-aligned, just left of the button.
        var priceTxt = theme.CreateText(row.transform, "Price", UITextRole.Price);
        Anchor(priceTxt.rectTransform, new Vector2(1, 0), new Vector2(1, 1),
            new Vector2(-(RowPadding + ButtonWidth + 12f + PriceColumnWidth), 0), new Vector2(-(RowPadding + ButtonWidth + 12f), 0));
        priceTxt.alignment = TextAlignmentOptions.MidlineRight;
        int price = ShopStock.BuyPrice(currentShop, item);
        int left = ShopStock.Quantity(currentShop, item.itemName);
        bool soldOut = !owned && left <= 0;
        priceTxt.text = $"{price} cr";
        if (owned || soldOut) priceTxt.color = theme.textDisabled;
        if (left != int.MaxValue && !owned)
            descTxt.text = $"En rayon : {left}" + (string.IsNullOrEmpty(item.description) ? "" : $"  ·  {item.description}");

        // Buy button, on the right edge.
        string label = owned ? "Possédé" : soldOut ? "Épuisé" : "Acheter";
        var bbtn = theme.CreateButton(row.transform, label, owned || soldOut ? UIButtonKind.Disabled : UIButtonKind.Primary);
        var brt = (RectTransform)bbtn.transform;
        brt.anchorMin = new Vector2(1, 0.5f);
        brt.anchorMax = new Vector2(1, 0.5f);
        brt.pivot = new Vector2(1, 0.5f);
        brt.anchoredPosition = new Vector2(-RowPadding, 0);
        brt.sizeDelta = new Vector2(ButtonWidth, 40);
        bbtn.onClick.AddListener(() => Buy(item));
    }

    static void Anchor(RectTransform rt, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
    {
        rt.anchorMin = anchorMin;
        rt.anchorMax = anchorMax;
        rt.offsetMin = offsetMin;
        rt.offsetMax = offsetMax;
    }

    void Buy(ShopItem item)
    {
        if (PlayerWallet.Instance == null) return;
        var equip = EquipmentCatalog.Get(item.itemName);
        if (equip != null)
        {
            if (PlayerEquipment.Instance == null) return;
            if (PlayerEquipment.Instance.Has(equip.id))
            {
                if (NotificationManager.Instance != null)
                    NotificationManager.Instance.ShowInfo("Vous possédez déjà cet équipement");
                return;
            }
        }
        else if (PlayerInventory.Instance == null) return;

        if (ShopStock.Quantity(currentShop, item.itemName) <= 0)
        {
            if (NotificationManager.Instance != null)
                NotificationManager.Instance.ShowWarning("Épuisé : revenez demain");
            return;
        }
        int price = ShopStock.BuyPrice(currentShop, item);
        if (!PlayerWallet.Instance.SpendCredits(price))
        {
            if (NotificationManager.Instance != null)
                NotificationManager.Instance.ShowWarning("Crédits insuffisants");
            return;
        }
        ShopStock.TryBuy(currentShop, item.itemName);

        if (equip != null)
        {
            // Equipment is not an inventory item: it changes gameplay (see EquipmentEffects).
            PlayerEquipment.Instance.Grant(equip.id);
            if (NotificationManager.Instance != null)
                NotificationManager.Instance.ShowSuccess($"{equip.displayName} : {equip.usageHint}");
            Rebuild(); // the row now shows "Possédé"
        }
        else
        {
            PlayerInventory.Instance.AddItem(item.itemName, 1, "");
            if (NotificationManager.Instance != null)
                NotificationManager.Instance.ShowSuccess($"Achat : {ConsumableCatalog.DisplayName(item.itemName)}");
            Rebuild(); // one less on the shelf
        }
        UpdateCredits();
    }

    // ───────────────────────── Tabs, selling (Lot 4) ─────────────────────────

    void BuildTabs()
    {
        foreach (Transform c in tabsContainer) Destroy(c.gameObject);
        AddTab("Acheter", false);
        AddTab("Vendre", true);
    }

    void AddTab(string label, bool sell)
    {
        var btn = UITheme.Current.CreateButton(tabsContainer, label, sell == sellTab ? UIButtonKind.Primary : UIButtonKind.Secondary);
        var le = btn.gameObject.AddComponent<LayoutElement>();
        le.preferredWidth = TabWidth;
        le.preferredHeight = TabHeight;
        btn.onClick.AddListener(() => { if (sellTab == sell) return; sellTab = sell; Rebuild(); });
    }

    /// <summary>One row per kind of goods the player holds (no quest item) that this shop buys. Returns the row count.</summary>
    int BuildSellRows()
    {
        var owned = new System.Collections.Generic.Dictionary<string, int>();
        if (PlayerInventory.Instance != null)
            foreach (InventoryItem it in PlayerInventory.Instance.GetAllItems())
            {
                if (it == null || it.quantity <= 0 || !string.IsNullOrEmpty(it.questId)) continue;
                if (!ShopGoods.IsSellable(it.itemName)) continue;
                owned.TryGetValue(it.itemName, out int q);
                owned[it.itemName] = q + it.quantity;
            }
        if (owned.Count == 0)
        {
            var theme = UITheme.Current;
            var info = theme.CreateText(itemsContainer, "Nothing", UITextRole.Small);
            info.text = "Rien à vendre ici. On rachète la viande, les peaux, les trophées, le bois et les herbes.";
            info.alignment = TextAlignmentOptions.Center;
            var le = info.gameObject.AddComponent<LayoutElement>();
            le.minHeight = RowHeight;
            return 1;
        }
        foreach (var kv in owned) BuildSellRow(kv.Key, kv.Value);
        return owned.Count;
    }

    void BuildSellRow(string itemId, int count)
    {
        var theme = UITheme.Current;
        int pay = ShopStock.SellPrice(currentShop, itemId, out string refusal);

        var row = new GameObject($"Sell_{itemId}");
        row.transform.SetParent(itemsContainer, false);
        row.AddComponent<RectTransform>();
        theme.StyleCard(row.AddComponent<Image>(), theme.cardColor);
        var le = row.AddComponent<LayoutElement>();
        le.minHeight = RowHeight;
        le.preferredHeight = RowHeight;

        float textRight = RowPadding + ButtonWidth + 12f + PriceColumnWidth + 12f;
        Image icon = UIIcons.CreateImage(row.transform, UIIcons.ForItem(itemId), UIIcons.ListSize);
        icon.rectTransform.anchorMin = icon.rectTransform.anchorMax = icon.rectTransform.pivot = new Vector2(0f, 0.5f);
        icon.rectTransform.anchoredPosition = new Vector2(RowPadding, 0f);
        float textLeft = RowPadding + UIIcons.ListSize + 12f;

        var nameTxt = theme.CreateText(row.transform, "Name", UITextRole.Heading);
        Anchor(nameTxt.rectTransform, new Vector2(0, 0.5f), new Vector2(1, 1), new Vector2(textLeft, 0), new Vector2(-textRight, -6));
        nameTxt.alignment = TextAlignmentOptions.BottomLeft;
        nameTxt.text = ConsumableCatalog.DisplayName(itemId);

        var descTxt = theme.CreateText(row.transform, "Description", UITextRole.Small);
        Anchor(descTxt.rectTransform, new Vector2(0, 0), new Vector2(1, 0.5f), new Vector2(textLeft, 6), new Vector2(-textRight, 0));
        descTxt.alignment = TextAlignmentOptions.TopLeft;
        descTxt.text = $"Vous en avez {count}" + (pay < 0 ? $"  ·  {refusal}" : "");

        var priceTxt = theme.CreateText(row.transform, "Price", UITextRole.Price);
        Anchor(priceTxt.rectTransform, new Vector2(1, 0), new Vector2(1, 1),
            new Vector2(-(RowPadding + ButtonWidth + 12f + PriceColumnWidth), 0), new Vector2(-(RowPadding + ButtonWidth + 12f), 0));
        priceTxt.alignment = TextAlignmentOptions.MidlineRight;
        priceTxt.text = pay >= 0 ? $"{pay} cr" : "-";
        if (pay < 0) priceTxt.color = theme.textDisabled;

        var sbtn = theme.CreateButton(row.transform, "Vendre", pay >= 0 ? UIButtonKind.Primary : UIButtonKind.Disabled);
        var brt = (RectTransform)sbtn.transform;
        brt.anchorMin = brt.anchorMax = brt.pivot = new Vector2(1, 0.5f);
        brt.anchoredPosition = new Vector2(-RowPadding, 0);
        brt.sizeDelta = new Vector2(ButtonWidth, 40);
        sbtn.onClick.AddListener(() => Sell(itemId));
    }

    /// <summary>One item to the shop: out of the inventory, into the hamlet stores, credits to the player.</summary>
    void Sell(string itemId)
    {
        if (PlayerWallet.Instance == null || PlayerInventory.Instance == null) return;
        if (ShopStock.SellPrice(currentShop, itemId, out string refusal) < 0)
        {
            if (NotificationManager.Instance != null) NotificationManager.Instance.ShowWarning(refusal);
            return;
        }
        if (!PlayerInventory.Instance.RemoveItem(itemId, 1, "")) return;
        int paid = ShopStock.Sell(currentShop, itemId, out refusal);
        if (paid < 0)
        {
            PlayerInventory.Instance.AddItem(itemId, 1, "");   // the store refused at the last moment: give it back
            if (NotificationManager.Instance != null) NotificationManager.Instance.ShowWarning(refusal);
        }
        else
        {
            PlayerWallet.Instance.AddCredits(paid);
            if (NotificationManager.Instance != null)
                NotificationManager.Instance.ShowSuccess($"Vente : {ConsumableCatalog.DisplayName(itemId)} (+{paid} cr)");
        }
        UpdateCredits();
        Rebuild();
    }

    void UpdateCredits()
    {
        if (creditsText != null && PlayerWallet.Instance != null)
            creditsText.text = $"{PlayerWallet.Instance.Credits} cr";
    }

    void OnWalletChanged(int credits) => UpdateCredits();
}
