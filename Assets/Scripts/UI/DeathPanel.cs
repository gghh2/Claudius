using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// « Vous êtes mort » (SPEC_survie §3.4), shown over the black fade by <see cref="PlayerDeathFlow"/>:
/// cause, a line about the dropped bag, [Réapparaître] [Charger la dernière partie].
/// Registered as a runtime panel (blocks the pause menu and the HUD); Échap = Réapparaître.
/// Built by code in the theme; canvas above the ScreenFader (32000).
/// </summary>
public class DeathPanel : MonoBehaviour
{
    public const string PanelName = "Death";
    const int SortingOrder = 32010;

    static DeathPanel instance;

    GameObject root;
    TextMeshProUGUI causeText;
    TextMeshProUGUI bagText;
    Image bagIcon;
    Button respawnButton;
    Button loadButton;
    Action onRespawn;
    Action onLoad;
    bool shown;

    public static void Show(string cause, bool bagDropped, bool canLoad, Action respawn, Action load)
    {
        if (instance == null) instance = new GameObject("DeathPanel").AddComponent<DeathPanel>();
        instance.Open(cause, bagDropped, canLoad, respawn, load);
    }

    public static void Hide()
    {
        if (instance != null) instance.Close();
    }

    void Awake()
    {
        Build();
        root.SetActive(false);
    }

    void OnDestroy()
    {
        if (root != null) Destroy(root);
        if (instance == this) instance = null;
    }

    void Open(string cause, bool bagDropped, bool canLoad, Action respawn, Action load)
    {
        onRespawn = respawn;
        onLoad = load;
        causeText.text = cause;
        bagText.gameObject.SetActive(bagDropped);
        bagIcon.gameObject.SetActive(bagDropped);
        UIThemeApplier.Button(loadButton, canLoad ? UIButtonKind.Secondary : UIButtonKind.Disabled);
        loadButton.interactable = canLoad;

        UnifiedUIManager ui = UnifiedUIManager.Instance;
        if (ui != null)
        {
            ui.RegisterRuntimePanel(PanelName, root, SortingOrder);
            ui.NavigateTo(PanelName);
        }
        root.SetActive(true);
        shown = true;
    }

    void Close()
    {
        if (!shown) return;
        shown = false;
        onRespawn = null;
        onLoad = null;
        UnifiedUIManager ui = UnifiedUIManager.Instance;
        if (ui != null && ui.CurrentPanelName == PanelName) ui.NavigateBack();
        if (root != null) root.SetActive(false);
    }

    void LateUpdate()
    {
        if (!shown) return;
        // Échap closed the panel through UnifiedUIManager: same as Réapparaître.
        if (!root.activeSelf) { Choose(true); return; }
        if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) Choose(true);
    }

    void Choose(bool respawn)
    {
        Action a = respawn ? onRespawn : onLoad;
        if (a != null) a();
    }

    void Build()
    {
        UITheme theme = UITheme.Current;
        root = new GameObject("DeathPanelCanvas");
        DontDestroyOnLoad(root);
        Canvas canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = SortingOrder;
        theme.StyleScaler(root.AddComponent<CanvasScaler>());
        root.AddComponent<GraphicRaycaster>();
        root.AddComponent<DedicatedCanvas>();

        var half = new Vector2(0.5f, 0.5f);
        var cardGo = new GameObject("Card", typeof(RectTransform));
        cardGo.transform.SetParent(root.transform, false);
        Image card = cardGo.AddComponent<Image>();
        UIThemeApplier.Place(card.rectTransform, half, half, half, Vector2.zero, new Vector2(620f, 330f));
        theme.StylePanel(card, UIAccent.Error);
        Transform c = card.transform;

        TextMeshProUGUI title = theme.CreateText(c, "Title", UITextRole.Title);
        title.text = "Vous êtes mort";
        title.alignment = TextAlignmentOptions.Center;
        Row(title.rectTransform, -30f, 48f);

        causeText = theme.CreateText(c, "Cause", UITextRole.Heading);
        causeText.alignment = TextAlignmentOptions.Center;
        causeText.color = theme.accentError;
        Row(causeText.rectTransform, -88f, 34f);

        bagIcon = UIIcons.CreateImage(c, UIIcons.Get("Icon_DroppedBag"), UIIcons.ListSize, "BagIcon");
        UIThemeApplier.Place(bagIcon.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(40f, -146f), new Vector2(UIIcons.ListSize, UIIcons.ListSize));
        bagText = theme.CreateText(c, "Bag", UITextRole.Body);
        bagText.text = "Vos provisions sont restées dans un sac, là où vous êtes tombé.";
        bagText.textWrappingMode = TextWrappingModes.Normal;
        bagText.alignment = TextAlignmentOptions.MidlineLeft;
        UIThemeApplier.Place(bagText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
            new Vector2(24f, -140f), new Vector2(-128f, 50f));

        TextMeshProUGUI hint = theme.CreateText(c, "Hint", UITextRole.Muted);
        hint.text = "Vous reprendrez vos esprits à votre dernier lieu de repos, six heures plus tard.";
        hint.textWrappingMode = TextWrappingModes.Normal;
        hint.alignment = TextAlignmentOptions.Center;
        Row(hint.rectTransform, -200f, 44f);

        respawnButton = theme.CreateButton(c, "Réapparaître", UIButtonKind.Primary);
        UIThemeApplier.Place((RectTransform)respawnButton.transform, half, half, half, new Vector2(-130f, -120f), new Vector2(230f, 46f));
        respawnButton.onClick.AddListener(() => Choose(true));

        loadButton = theme.CreateButton(c, "Charger la dernière partie", UIButtonKind.Secondary);
        UIThemeApplier.Place((RectTransform)loadButton.transform, half, half, half, new Vector2(130f, -120f), new Vector2(230f, 46f));
        loadButton.onClick.AddListener(() => Choose(false));
    }

    static void Row(RectTransform rt, float y, float height)
    {
        UIThemeApplier.Place(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, y), new Vector2(-48f, height));
    }
}
