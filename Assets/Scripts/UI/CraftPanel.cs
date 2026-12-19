using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// « Fabrication » panel (Lot C2), key P, built by code like <see cref="TimeSkipPanel"/>: its own
/// canvas, registered at runtime in <see cref="UnifiedUIManager"/> as <see cref="UnifiedUIPanelNames.Craft"/>
/// (Échap closes it, the game is paused while it is open; the timed craft runs on real time).
/// Header (title, how many recipes can be made here), then the shared <see cref="CraftView"/>
/// (recipes by station on the left, the selected recipe on the right). Also reached from the panel tab bar
/// (« Fabriquer », <see cref="PanelTabBar"/>). Created once per session, lives across scenes; only opens in Game.
/// </summary>
public class CraftPanel : MonoBehaviour
{
    public const KeyCode ToggleKey = KeyCode.P;
    const int SortingOrder = 150;

    // Layout, in theme reference units (the card itself is GamePanelFrame.Size).
    const float Pad = 24f;
    const float HeaderHeight = 92f;
    const float FooterHeight = 52f;
    const float ListWidth = 480f;

    public static CraftPanel Instance { get; private set; }

    GameObject root;
    CraftView view;
    ItemTooltip tooltip;
    TextMeshProUGUI summary;
    bool wasOpen;

    public bool IsOpen => root != null && root.activeSelf;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { Instance = null; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (Instance != null) return;
        var go = new GameObject("CraftPanel");
        DontDestroyOnLoad(go);
        Instance = go.AddComponent<CraftPanel>();
    }

    void OnDestroy()
    {
        if (view != null) view.Release();
        if (root != null) Destroy(root);
        if (Instance == this) Instance = null;
    }

    void Update()
    {
        if (IsOpen) view.Tick();
        if (DevConsole.Instance != null && DevConsole.Instance.IsOpen) return;
        if (UIInputUtils.IsTypingInInputField()) return;
        if (!GameInput.Down(GameAction.Craft, ToggleKey)) return;
        if (IsOpen) Close();
        else Open();
    }

    void LateUpdate()
    {
        // Échap: UnifiedUIManager deactivated our root.
        bool open = IsOpen;
        if (wasOpen && !open) OnHidden();
        wasOpen = open;
    }

    public void Open()
    {
        if (!SceneNames.IsGameActive || IsOpen) return;
        UnifiedUIManager ui = UnifiedUIManager.Instance;
        if (ui != null && ui.IsShowingPanel) return;
        if (ShopUI.Instance != null && ShopUI.Instance.IsOpen) return;
        if (PlayerRegistry.LocalVitals != null && PlayerRegistry.LocalVitals.IsDead) return;

        EnsureBuilt();
        if (ui != null)
        {
            ui.RegisterRuntimePanel(UnifiedUIPanelNames.Craft, root, SortingOrder);
            ui.NavigateTo(UnifiedUIPanelNames.Craft);
        }
        else root.SetActive(true);
        view.SetVisible(true);
        wasOpen = true;
    }

    public void Close()
    {
        if (!IsOpen) return;
        UnifiedUIManager ui = UnifiedUIManager.Instance;
        if (ui != null && ui.CurrentPanelName == UnifiedUIPanelNames.Craft) ui.NavigateBack();
        else root.SetActive(false);
        OnHidden();
        wasOpen = false;
    }

    void OnHidden()
    {
        if (view != null) view.SetVisible(false);
        if (tooltip != null) tooltip.Hide();
    }

    void UpdateSummary()
    {
        summary.text = view.Summary;
    }

    // ===== Build =====

    void EnsureBuilt()
    {
        if (root != null) return;
        UITheme theme = UITheme.Current;

        root = new GameObject("CraftPanelCanvas");
        DontDestroyOnLoad(root);
        var canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = SortingOrder;
        theme.StyleScaler(root.AddComponent<CanvasScaler>());
        root.AddComponent<GraphicRaycaster>();

        var dimmer = new GameObject("Dimmer", typeof(RectTransform), typeof(Image));
        dimmer.transform.SetParent(root.transform, false);
        var dimImg = dimmer.GetComponent<Image>();
        dimImg.color = theme.dimmerColor;
        UIThemeApplier.Stretch(dimImg.rectTransform);

        var card = new GameObject("Card", typeof(RectTransform), typeof(Image));
        card.transform.SetParent(root.transform, false);
        var cardImg = card.GetComponent<Image>();
        theme.StylePanel(cardImg, UIAccent.Success);
        cardImg.color = new Color(cardImg.color.r, cardImg.color.g, cardImg.color.b, 1f);
        var cardRT = (RectTransform)card.transform;
        GamePanelFrame.Apply(cardRT);   // same size and place as the other player panels

        // ---- Header
        var title = theme.CreateText(cardRT, "Title", UITextRole.Title);
        title.text = "Fabrication";
        UIThemeApplier.Place(title.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(Pad, -26f), new Vector2(300f, 44f));

        summary = theme.CreateText(cardRT, "Summary", UITextRole.Small);
        summary.alignment = TextAlignmentOptions.MidlineLeft;
        UIThemeApplier.Place(summary.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(Pad + 230f, -32f), new Vector2(520f, 32f));

        var close = theme.CreateButton(cardRT, "X", UIButtonKind.Secondary);
        UIThemeApplier.Place((RectTransform)close.transform, Vector2.one, Vector2.one, Vector2.one,
            new Vector2(-Pad + 4f, -22f), new Vector2(40f, 34f));
        close.onClick.AddListener(Close);

        var divider = new GameObject("Divider", typeof(RectTransform), typeof(Image));
        divider.transform.SetParent(cardRT, false);
        var dimg = divider.GetComponent<Image>();
        dimg.color = new Color(1f, 1f, 1f, 0.06f);
        dimg.raycastTarget = false;
        UIThemeApplier.Place((RectTransform)divider.transform, new Vector2(0f, 1f), Vector2.one, new Vector2(0.5f, 1f),
            new Vector2(0f, -(HeaderHeight - 8f)), new Vector2(-2f * Pad, 1f));

        // ---- Footer hint
        var hint = theme.CreateText(cardRT, "Hint", UITextRole.Small);
        InputHintText.Bind(hint, "Survol : détails rapides   ·   Clic : choisir une recette   ·   P ou Échap : fermer",
            "A : choisir une recette   ·   LB / RB : onglets   ·   croix droite ou B : fermer");
        hint.color = theme.textDisabled;
        UIThemeApplier.Place(hint.rectTransform, Vector2.zero, new Vector2(1f, 0f), Vector2.zero,
            new Vector2(Pad, 14f), new Vector2(-2f * Pad, 24f));

        // ---- Recipes and details; the tooltip last, above them
        tooltip = ItemTooltip.Create(cardRT);
        view = new CraftView(cardRT,
            new Vector2(Pad, FooterHeight), new Vector2(Pad + ListWidth, -HeaderHeight),
            new Vector2(Pad + ListWidth + Pad, FooterHeight), new Vector2(-Pad, -HeaderHeight),
            tooltip, ListWidth);
        view.Rebuilt += UpdateSummary;
        tooltip.transform.SetAsLastSibling();

        root.SetActive(false);
    }
}
