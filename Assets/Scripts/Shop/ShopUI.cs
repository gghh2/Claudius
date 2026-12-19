using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// UI auto-construite pour une boutique. Singleton. OpenFor(Shop) affiche le catalogue sous la
/// forme de l'inventaire (grille d'icônes à gauche, fiche détaillée à droite : <see cref="ItemGridView"/>,
/// <see cref="ItemDetailPane"/>). Deux onglets (Lot 4) :
/// - « Acheter » : les articles en rayon (prix du jour et quantité sur chaque case, ShopStock) ; les
///   articles épuisés ou déjà possédés sont rangés dans une section repliée en bas ;
/// - « Vendre » : la viande, les peaux, le bois et les herbes du joueur que la boutique rachète,
///   versés aux réserves de son hameau.
/// La grille défile dans une zone fixe ; le bouton de fermeture est dans l'en-tête.
/// </summary>
public class ShopUI : MonoBehaviour
{
    public static ShopUI Instance { get; private set; }

    GameObject root;
    TextMeshProUGUI titleText;
    TextMeshProUGUI creditsText;
    TextMeshProUGUI purseLabel, purseText;   // the hamlet's cash box (BUG-20261217-221720)
    Shop currentShop;
    Transform tabsContainer;
    bool sellTab;
    bool sellOnly;   // the NPC buys but sells nothing now (no catalogue, or the guided-start mentor): « Vendre » alone
    bool showUnavailable;
    ItemGridView grid;
    ItemDetailPane details;
    ItemTooltip tooltip;
    ItemCellData shown;
    public bool IsOpen => root != null && root.activeSelf;

    // The shop is not a UnifiedUIManager panel (it also opens over the dialogue): it owns Échap and its
    // own key while open, and the frame it closes, so the same press neither opens the pause menu
    // nor reopens the shop (BUG-20261215-223825).
    int closedFrame = -1;

    /// <summary>Open, or closed this frame: UnifiedUIManager leaves Échap and its shortcuts alone.</summary>
    public static bool OwnsEscape => Instance != null && (Instance.IsOpen || Instance.closedFrame == Time.frameCount);

    /// <summary>Closed this frame (the key that closed it must not reopen it).</summary>
    public static bool JustClosed => Instance != null && Instance.closedFrame == Time.frameCount;

    /// <summary>Opens <paramref name="shop"/>, creating the UI on first use (dialogue « Boutique » tab, B key).
    /// <paramref name="sell"/>: on the « Vendre » tab (the traveller offered to sell, BUG-20261217-221533).</summary>
    public static void Open(Shop shop, bool sell = false)
    {
        if (shop == null) return;
        if (Instance == null) new GameObject("ShopUI").AddComponent<ShopUI>();
        Instance.OpenFor(shop, sell);
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        BuildUI();
        SetVisible(false);
    }

    void OnDestroy()
    {
        GamePause.Release(this); // never leave the game frozen behind us
        ReleaseKeeper();
        if (PlayerRegistry.LocalWallet != null)
            PlayerRegistry.LocalWallet.OnCreditsChanged -= OnWalletChanged;
        WorldRequests.WorldChanged -= OnWorldChanged;
        if (Instance == this) Instance = null;
    }

    void OnEnable()
    {
        if (PlayerRegistry.LocalWallet != null)
            PlayerRegistry.LocalWallet.OnCreditsChanged += OnWalletChanged;
        WorldRequests.WorldChanged -= OnWorldChanged;
        WorldRequests.WorldChanged += OnWorldChanged;   // network client: the host answered, or its shelves came (lot mp_requetes_1)
    }

    void OnWorldChanged()
    {
        if (!IsOpen || currentShop == null) return;
        UpdateCredits();
        Rebuild();
    }

    void Update()
    {
        if (IsOpen) HoldKeeper();
        if (DevConsole.Instance != null && DevConsole.Instance.IsOpen) return;
        if (!IsOpen) return;
        if (GameInput.MenuBackDown())
        {
            Close();
            return;
        }
        // Its open key (B) toggles it closed; over the dialogue, back to the dialogue.
        if (currentShop != null && GameInput.Down(GameAction.Shop, currentShop.openKey) && !UIInputUtils.IsTypingInInputField())
            Close();
    }

    // Layout (reference resolution from UITheme, scaled with the screen height), as the inventory.
    static readonly Vector2 PanelSize = new Vector2(980f, 640f);
    const float Pad = 24f;
    const float HeaderHeight = 132f;   // title, balance, then the Acheter / Vendre tabs
    const float FooterHeight = 52f;
    const float ListWidth = 480f;
    const float TabWidth = 150f;
    const float TabHeight = 34f;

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
        var bg = root.AddComponent<Image>();
        theme.StylePanel(bg, UIAccent.Credits);
        // Modal: fully opaque so world labels (NPC names) never show through.
        bg.color = new Color(bg.color.r, bg.color.g, bg.color.b, 1f);
        UIThemeApplier.Place(rt, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, PanelSize);
        UIScreenFit.Apply(rt, PanelSize, 0.9f, 0.92f, capAtReferenceScale: true);

        // Header: shop name on the left, balance and close on the right.
        titleText = theme.CreateText(root.transform, "Title", UITextRole.Title);
        titleText.textWrappingMode = TextWrappingModes.NoWrap;
        titleText.overflowMode = TextOverflowModes.Ellipsis;
        var trt = titleText.rectTransform;
        trt.anchorMin = new Vector2(0, 1); trt.anchorMax = new Vector2(1, 1); trt.pivot = new Vector2(0, 1);
        trt.offsetMin = new Vector2(Pad + 4f, -70); trt.offsetMax = new Vector2(-480, -22);

        var balanceLabel = theme.CreateText(root.transform, "BalanceLabel", UITextRole.Label);
        balanceLabel.text = "Vos crédits";
        balanceLabel.alignment = TextAlignmentOptions.BottomRight;
        var blrt = balanceLabel.rectTransform;
        blrt.anchorMin = blrt.anchorMax = blrt.pivot = new Vector2(1, 1);
        blrt.anchoredPosition = new Vector2(-(Pad + 56f), -22);
        blrt.sizeDelta = new Vector2(200, 20);

        creditsText = theme.CreateText(root.transform, "Credits", UITextRole.Price);
        creditsText.alignment = TextAlignmentOptions.TopRight;
        var crt = creditsText.rectTransform;
        crt.anchorMin = crt.anchorMax = crt.pivot = new Vector2(1, 1);
        crt.anchoredPosition = new Vector2(-(Pad + 56f), -44);
        crt.sizeDelta = new Vector2(200, 30);

        // The hamlet's cash box, left of the traveller's balance: what the shops of this hamlet can still pay.
        purseLabel = theme.CreateText(root.transform, "PurseLabel", UITextRole.Label);
        purseLabel.text = "Caisse du hameau";
        purseLabel.alignment = TextAlignmentOptions.BottomRight;
        var plrt = purseLabel.rectTransform;
        plrt.anchorMin = plrt.anchorMax = plrt.pivot = new Vector2(1, 1);
        plrt.anchoredPosition = new Vector2(-(Pad + 56f + 210f), -22);
        plrt.sizeDelta = new Vector2(190, 20);

        purseText = theme.CreateText(root.transform, "Purse", UITextRole.Price);
        purseText.alignment = TextAlignmentOptions.TopRight;
        var prt = purseText.rectTransform;
        prt.anchorMin = prt.anchorMax = prt.pivot = new Vector2(1, 1);
        prt.anchoredPosition = new Vector2(-(Pad + 56f + 210f), -44);
        prt.sizeDelta = new Vector2(190, 30);

        var close = theme.CreateButton(root.transform, "X", UIButtonKind.Secondary);
        UIThemeApplier.Place((RectTransform)close.transform, Vector2.one, Vector2.one, Vector2.one,
            new Vector2(-Pad + 4f, -22f), new Vector2(40f, 34f));
        close.onClick.AddListener(Close);

        // Tabs: Acheter / Vendre (the active one is the primary button).
        var tabsGo = new GameObject("Tabs");
        tabsGo.transform.SetParent(root.transform, false);
        var tabsRt = tabsGo.AddComponent<RectTransform>();
        tabsRt.anchorMin = new Vector2(0, 1); tabsRt.anchorMax = new Vector2(1, 1); tabsRt.pivot = new Vector2(0, 1);
        tabsRt.offsetMin = new Vector2(Pad + 4f, -(HeaderHeight - 12f)); tabsRt.offsetMax = new Vector2(-Pad, -(HeaderHeight - 12f - TabHeight));
        var tabsLayout = tabsGo.AddComponent<HorizontalLayoutGroup>();
        tabsLayout.spacing = 8f;
        tabsLayout.childAlignment = TextAnchor.MiddleLeft;
        tabsLayout.childForceExpandWidth = false;
        tabsLayout.childForceExpandHeight = true;
        tabsLayout.childControlWidth = true;
        tabsLayout.childControlHeight = true;
        tabsContainer = tabsGo.transform;

        // Grid (left): scrolls inside its own area, never under the footer.
        ScrollRect scroll = UIThemeApplier.CreateScrollList(root.transform, "ShopGrid", out RectTransform listContent, theme.spacing);
        var listRT = (RectTransform)scroll.transform;
        listRT.anchorMin = Vector2.zero;
        listRT.anchorMax = new Vector2(0f, 1f);
        listRT.pivot = new Vector2(0f, 0.5f);
        listRT.offsetMin = new Vector2(Pad, FooterHeight);
        listRT.offsetMax = new Vector2(Pad + ListWidth, -HeaderHeight);
        listContent.GetComponent<VerticalLayoutGroup>().padding = new RectOffset(2, 0, 0, 8);

        // Details (right).
        details = ItemDetailPane.Build((RectTransform)root.transform, new Vector2(Pad + ListWidth + Pad, FooterHeight),
            new Vector2(-Pad, -HeaderHeight), "Choisissez un article.");

        // Footer hint.
        var hint = theme.CreateText(root.transform, "Hint", UITextRole.Small);
        InputHintText.Bind(hint, "Survol : détails rapides   ·   Clic : sélectionner   ·   Échap : fermer",
            "A : sélectionner   ·   B : fermer");
        hint.color = theme.textDisabled;
        UIThemeApplier.Place(hint.rectTransform, Vector2.zero, new Vector2(1f, 0f), Vector2.zero,
            new Vector2(Pad, 14f), new Vector2(-2f * Pad, 24f));

        tooltip = ItemTooltip.Create(rt);
        grid = new ItemGridView(listContent, tooltip, ListWidth);
        grid.Selected += ShowDetails;
    }

    public void OpenFor(Shop shop, bool sell = false)
    {
        // Last gate for every path (B, « Boutique » tab, AI shop intent): a locked or empty shelf never
        // opens; an NPC that buys (ShopBuyers) still opens on « Vendre » alone.
        if (shop == null) return;
        bool trading = shop.IsTrading;
        if (!trading && !shop.Buys) return;
        if (currentShop != shop) ReleaseKeeper();
        currentShop = shop;
        sellOnly = !trading;
        sellTab = sell || sellOnly;
        showUnavailable = false;
        grid.SelectedKey = null;
        titleText.text = trading ? shop.GetShopName() : "Rachat — " + ShopStock.OwnerOf(shop);
        UpdateCredits();
        Rebuild();
        SetVisible(true);
        // Like the dialogue: the world stops while browsing (creatures, NPCs,
        // physics). The shop is not a UnifiedUIManager panel (it opens over the
        // dialogue), so it applies the same rule itself.
        GamePause.Request(this, "shop");
        PlayerRegistry.Local?.EnableControls(false);
        HoldKeeper();
    }

    // ───────────────────────── Keeper ─────────────────────────
    // BUG-20261215-220901: the keeper serves the player like in a dialogue: stopped, turned to them
    // (body if standing, head and chest if seated: NPCAnimator), on unscaled time while the game is
    // paused. Opened over a dialogue, the dialogue already holds it; otherwise the shop does, and gives
    // the NPC back to its routine on close.

    NPCMovement heldKeeper;

    /// <summary>Keeps the keeper in « dialogue » while the shop is open (also if the dialogue behind closes).</summary>
    void HoldKeeper()
    {
        NPCMovement keeper = currentShop != null ? currentShop.GetComponent<NPCMovement>() : null;
        if (keeper == null || keeper.IsInDialogue) return;
        keeper.StopMovement();
        heldKeeper = keeper;
    }

    /// <summary>Gives the keeper back to its routine, unless a dialogue still holds it.</summary>
    void ReleaseKeeper()
    {
        NPCMovement keeper = heldKeeper;
        heldKeeper = null;
        if (keeper == null) return;
        if (DialogueUI.Instance != null && DialogueUI.Instance.IsDialogueOpen()) return; // its close resumes every NPC
        keeper.ResumeMovement();
    }

    public void Close()
    {
        if (IsOpen) closedFrame = Time.frameCount;
        SetVisible(false);
        if (tooltip != null) tooltip.Hide();
        ReleaseKeeper();
        GamePause.Release(this);
        ResumeIfNothingElseBlocks();
    }

    /// <summary>
    /// Opened over the dialogue, the dialogue still owns the controls; on its
    /// own, the shop gives them back. Time: the shop only releases its own
    /// GamePause request (the dialogue panel holds its own).
    /// </summary>
    static void ResumeIfNothingElseBlocks()
    {
        var ui = UnifiedUIManager.Instance;
        if (ui != null && ui.IsBlockingGameplay()) return;
        PlayerRegistry.Local?.EnableControls(true);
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

    // ───────────────────────── Content ─────────────────────────

    /// <summary>One shop article as shown: data of the cell and of the detail pane.</summary>
    class Article
    {
        public string id;
        public ShopItem item;              // Buy tab
        public EquipmentDefinition equip;
        public bool owned, soldOut;
        public int price;                  // buy price, or sell price (-1 refused)
        public int stock;                  // int.MaxValue: never runs out
        public int held;                   // in the player's bag
        public string refusal;             // Sell tab
        public bool sell;
    }

    void Rebuild()
    {
        if (currentShop == null) return;
        BuildTabs();
        grid.Clear();
        List<ItemCellData> cells = sellTab ? BuildSell() : BuildBuy();

        ItemCellData selected = null;
        foreach (ItemCellData c in cells) if (c.key == grid.SelectedKey) { selected = c; break; }
        if (selected == null && cells.Count > 0 && !(cells[0].payload as Article).soldOut && !(cells[0].payload as Article).owned)
            selected = cells[0];
        grid.Select(selected);
        if (selected == null) details.ShowEmpty(sellTab ? "Rien à vendre ici." : "Choisissez un article.");
    }

    List<ItemCellData> BuildBuy()
    {
        var available = new List<ItemCellData>();
        var unavailable = new List<ItemCellData>();
        foreach (ShopItem item in currentShop.catalog)
        {
            if (item == null || string.IsNullOrEmpty(item.itemName)) continue;
            var a = new Article { id = item.itemName, item = item, equip = EquipmentCatalog.Get(item.itemName) };
            a.owned = a.equip != null && PlayerRegistry.LocalEquipment != null && PlayerRegistry.LocalEquipment.Has(a.equip.id);
            a.stock = ShopStock.Quantity(currentShop, item.itemName);
            a.soldOut = !a.owned && a.stock <= 0;
            a.price = ShopStock.BuyPrice(currentShop, item);
            a.held = Held(item.itemName);
            (a.owned || a.soldOut ? unavailable : available).Add(Cell(a));
        }

        var all = new List<ItemCellData>(available);
        if (available.Count > 0) grid.Grid("BuyGrid", available);
        else grid.EmptyLine("Plus rien en rayon aujourd'hui. Revenez demain.");

        if (unavailable.Count > 0)
        {
            grid.SectionToggle($"Épuisé ou déjà possédé ({unavailable.Count})", showUnavailable, () =>
            {
                showUnavailable = !showUnavailable;
                Rebuild();
            });
            if (showUnavailable)
            {
                grid.Grid("UnavailableGrid", unavailable);
                all.AddRange(unavailable);
            }
        }
        return all;
    }

    List<ItemCellData> BuildSell()
    {
        var owned = new Dictionary<string, int>();
        if (PlayerRegistry.LocalInventory != null)
            foreach (InventoryItem it in PlayerRegistry.LocalInventory.GetAllItems())
            {
                if (it == null || it.quantity <= 0 || !string.IsNullOrEmpty(it.questId)) continue;
                if (!ShopGoods.IsSellable(it.itemName)) continue;
                owned.TryGetValue(it.itemName, out int q);
                owned[it.itemName] = q + it.quantity;
            }

        var cells = new List<ItemCellData>();
        foreach (KeyValuePair<string, int> kv in owned)
        {
            var a = new Article { id = kv.Key, sell = true, held = kv.Value };
            a.price = ShopStock.SellPrice(currentShop, kv.Key, out a.refusal);
            cells.Add(Cell(a));
        }
        if (cells.Count == 0)
            grid.EmptyLine("Rien à vendre ici. On rachète " + ShopBuyers.Label(ShopBuyers.GoodsOf(currentShop)) + ".");
        else
            grid.Grid("SellGrid", cells);
        return cells;
    }

    ItemCellData Cell(Article a)
    {
        var theme = UITheme.Current;
        bool dimmed = a.sell ? a.price < 0 : (a.owned || a.soldOut);
        return new ItemCellData
        {
            key = (a.sell ? "sell:" : "buy:") + a.id,
            id = a.id,
            name = NameOf(a),
            icon = UIIcons.ForItem(a.id),
            accent = Accent(a),
            topRight = a.sell ? null : a.owned ? "Possédé" : a.soldOut ? "Épuisé" : a.stock != int.MaxValue ? "×" + a.stock : null,
            bottomRight = a.sell && a.held > 1 ? "×" + a.held : null,
            bottomLeft = a.price >= 0 ? a.price + " cr" : "-",
            bottomLeftColor = dimmed ? theme.textDisabled : theme.accentCredits,
            dimmed = dimmed,
            category = CategoryOf(a),
            tooltipBody = () => Body(a),
            payload = a,
        };
    }

    void ShowDetails(ItemCellData cell)
    {
        shown = cell;
        var a = cell != null ? cell.payload as Article : null;
        if (a == null) { details.ShowEmpty(null); return; }
        var theme = UITheme.Current;

        details.Show(cell.icon, cell.category, cell.accent, cell.name);
        details.SetDescription(Description(a));
        details.SetSpecs(ItemInfo.Specs(a.id));

        if (a.sell)
        {
            details.SetRow(0, "Rachat", a.price >= 0 ? $"{a.price} cr" : "-", a.price >= 0 ? theme.accentCredits : theme.textDisabled);
            details.SetRow(1, "Vous en avez", a.held.ToString());
            HamletStores store = ShopStock.StoreOf(currentShop);
            if (store != null)
            {
                ReputationTier tier = HamletReputation.TierOf(store.ZoneId);
                details.SetRow(2, "Réputation ici", HamletReputation.Label(tier), ReputationGauge.ColorFor(tier));
            }
            if (a.price < 0) details.SetNote(a.refusal, theme.accentWarning);
            ItemDetailPane.SetButton(details.Primary, "Vendre", a.price >= 0 ? UIButtonKind.Primary : UIButtonKind.Disabled, () => Sell(a.id));
            // Giving to the hamlet (SPEC_reputation): store goods only, the hamlet remembers it.
            if (ShopGoods.TrySale(a.id, out ShopGoods.Sale sale) && sale.toStore && store != null)
            {
                bool canGive = ShopStock.CanGive(currentShop, a.id, out _);
                ItemDetailPane.SetButton(details.Secondary, "Donner", canGive ? UIButtonKind.Secondary : UIButtonKind.Disabled, () => Give(a.id));
            }
            return;
        }

        details.SetRow(0, "Prix", $"{a.price} cr", a.owned || a.soldOut ? theme.textDisabled : theme.accentCredits);
        if (a.owned) details.SetRow(1, "En rayon", "Déjà possédé", theme.textDisabled);
        else details.SetRow(1, "En rayon", a.stock == int.MaxValue ? "Toujours" : a.stock > 0 ? a.stock.ToString() : "Épuisé",
            a.soldOut ? theme.accentWarning : (Color?)null);
        if (a.equip == null && a.held > 0) details.SetRow(2, "Dans le sac", a.held.ToString());
        // Weight (F7 230645): in the specs (ItemInfo, « Poids : »); over 130 % of the bag nothing more is bought.
        bool fits = InventoryWeight.CanTake(a.id);
        float bagRatio = InventoryWeight.PlayerRatio;
        details.SetRow(3, "Sac", Mathf.RoundToInt(bagRatio * 100f) + " %", bagRatio > 1f ? theme.accentWarning : (Color?)null);

        bool canAfford = PlayerRegistry.LocalWallet == null || PlayerRegistry.LocalWallet.Credits >= a.price;
        bool available = !a.owned && !a.soldOut;
        if (a.soldOut) details.SetNote("Épuisé : revenez demain.", theme.accentWarning);
        else if (available && !fits) { details.SetNote("Trop lourd : votre sac est plein.", theme.accentWarning); available = false; }
        else if (available && !canAfford) details.SetNote("Crédits insuffisants.", theme.accentWarning);
        else if (a.equip != null && !a.owned) details.SetNote(a.equip.UsageHint);
        string label = a.owned ? "Possédé" : a.soldOut ? "Épuisé" : "Acheter";
        ItemDetailPane.SetButton(details.Primary, label, available && canAfford ? UIButtonKind.Primary : UIButtonKind.Disabled,
            () => Buy(a.item));
        // Ammunition by the lot (BACKLOG P3: arrows bought one by one): up to LotSize in one click, as many as the
        // shelf, the purse and the bag allow.
        if (a.equip == null && IsSoldByLot(a.id) && available && canAfford)
            ItemDetailPane.SetButton(details.Secondary, "Acheter ×" + LotSize, UIButtonKind.Secondary, () => BuyLot(a.item));
    }

    const int LotSize = 10;

    /// <summary>Small items bought by the lot: arrows, hooks.</summary>
    static bool IsSoldByLot(string id) =>
        id == WeaponCatalog.Arrow || id == FishCatalog.Hooks;

    // ───────────────────────── Texts ─────────────────────────

    static string NameOf(Article a) =>
        a.equip != null ? a.equip.displayName : ConsumableCatalog.DisplayName(a.id); // accents of the catalogues, FormatName otherwise

    static string CategoryOf(Article a)
    {
        if (a.equip != null) return WeaponCatalog.Get(a.id) != null ? "Arme" : "Équipement";
        ConsumableDefinition c = ConsumableCatalog.Get(a.id);
        if (c != null && c.isService) return "Service";
        if (ConsumableCatalog.IsEdible(a.id)) return "Vivres";
        if (WeaponCatalog.GetItem(a.id) != null) return "Chasse";
        return "Objet";
    }

    static Color Accent(Article a)
    {
        var theme = UITheme.Current;
        if (a.equip != null) return theme.accentEquipment;
        if (ConsumableCatalog.IsEdible(a.id)) return theme.accentSuccess;
        Color m = theme.textMuted;
        return new Color(m.r, m.g, m.b, 0.6f);
    }

    static string Description(Article a)
    {
        string own = ItemInfo.Description(a.id);
        if (a.item != null && !string.IsNullOrEmpty(a.item.description) && a.equip == null) return a.item.description;
        return !string.IsNullOrEmpty(own) ? own : a.item != null ? a.item.description : null;
    }

    static string Body(Article a)
    {
        var lines = new List<string>();
        string d = Description(a);
        if (!string.IsNullOrEmpty(d)) lines.Add(d);
        string credits = UIThemeApplier.Hex(UITheme.Current.accentCredits);
        if (a.sell) lines.Add(a.price >= 0 ? $"<color=#{credits}>Rachat : {a.price} cr</color>" : a.refusal);
        else if (a.owned) lines.Add("Déjà possédé");
        else if (a.soldOut) lines.Add("Épuisé : revenez demain");
        else lines.Add($"<color=#{credits}>{a.price} cr</color>" + (a.stock != int.MaxValue ? $"  ·  en rayon : {a.stock}" : ""));
        return string.Join("\n", lines);
    }

    static int Held(string id) => PlayerRegistry.LocalInventory != null ? PlayerRegistry.LocalInventory.GetItemQuantity(id) : 0;

    // ───────────────────────── Actions ─────────────────────────

    void Buy(ShopItem item)
    {
        if (BuyOne(item, true)) AfterBuy();
    }

    /// <summary>Up to <see cref="LotSize"/> of <paramref name="item"/>, stopping at the first refusal (one toast for the lot).</summary>
    void BuyLot(ShopItem item)
    {
        int bought = 0;
        for (int i = 0; i < LotSize; i++)
        {
            if (!BuyOne(item, bought == 0, false)) break;   // the first refusal says why; later ones end the lot quietly
            bought++;
        }
        if (bought == 0) return;
        // Network client: each purchase is answered by the host with its own toast (lot mp_requetes_1).
        if (NotificationManager.Instance != null && !WorldRequests.Routes(PlayerRegistry.LocalIdentity))
            NotificationManager.Instance.ShowSuccess($"Achat : {ConsumableCatalog.DisplayName(item.itemName)} ×{bought}");
        AfterBuy();
    }

    void AfterBuy()
    {
        UpdateCredits();
        Rebuild(); // one less on the shelf, or « Possédé »
    }

    /// <summary>One <paramref name="item"/> bought (true), or a refusal (toast when <paramref name="notify"/>).</summary>
    bool BuyOne(ShopItem item, bool notify, bool toastSuccess = true)
    {
        // The world request (ADR 0003): validated then applied for the player of this panel, the local one.
        ShopRequests.Answer a = ShopRequests.TryBuy(PlayerRegistry.LocalIdentity, currentShop, item);
        if (a.ok ? a.equipment || toastSuccess : notify) RequestFeedback.Show(PlayerRegistry.LocalIdentity, a.message, a.type);
        return a.ok;
    }

    void BuildTabs()
    {
        foreach (Transform c in tabsContainer)
        {
            c.gameObject.SetActive(false);
            Destroy(c.gameObject);
        }
        if (!sellOnly) AddTab("Acheter", false);
        AddTab("Vendre", true);
    }

    void AddTab(string label, bool sell)
    {
        var btn = UITheme.Current.CreateButton(tabsContainer, label, sell == sellTab ? UIButtonKind.Primary : UIButtonKind.Secondary);
        var le = btn.gameObject.AddComponent<LayoutElement>();
        le.preferredWidth = TabWidth;
        le.preferredHeight = TabHeight;
        btn.onClick.AddListener(() =>
        {
            if (sellTab == sell) return;
            sellTab = sell;
            grid.SelectedKey = null;
            Rebuild();
        });
    }

    /// <summary>One item to the shop: out of the inventory, into the hamlet stores, credits to the player.</summary>
    void Sell(string itemId)
    {
        if (PlayerRegistry.LocalWallet == null || PlayerRegistry.LocalInventory == null) return;
        ShopRequests.Answer a = ShopRequests.TrySell(PlayerRegistry.LocalIdentity, currentShop, itemId);
        RequestFeedback.Show(PlayerRegistry.LocalIdentity, a.message, a.type);
        if (!a.ok) return;   // refused: nothing changed (a late refusal gave the item back)
        UpdateCredits();
        Rebuild();
    }

    /// <summary>One item given to the shop's hamlet: out of the inventory, into its stores, no payment (SPEC_reputation).</summary>
    void Give(string itemId)
    {
        if (PlayerRegistry.LocalInventory == null) return;
        ShopRequests.Answer a = ShopRequests.TryGive(PlayerRegistry.LocalIdentity, currentShop, itemId);
        RequestFeedback.Show(PlayerRegistry.LocalIdentity, a.message, a.type);
        if (!a.ok) return;   // refused: nothing changed (a late refusal gave the item back)
        Rebuild();
    }

    void UpdateCredits()
    {
        if (creditsText != null && PlayerRegistry.LocalWallet != null)
            creditsText.text = $"{PlayerRegistry.LocalWallet.Credits} cr";
        if (purseText != null)
        {
            HamletStores store = ShopStock.StoreOf(currentShop);
            purseLabel.text = store != null ? "Caisse du hameau" : "Sur la route";
            purseText.text = store != null ? $"{HamletPurse.Credits(store)} cr" : "ne rachète rien";
        }
    }

    void OnWalletChanged(int credits)
    {
        UpdateCredits();
        if (IsOpen && shown != null) ShowDetails(shown);   // « Acheter » follows the balance
    }
}
