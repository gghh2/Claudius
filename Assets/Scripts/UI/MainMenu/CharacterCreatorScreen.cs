using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// « Créer votre personnage » (lot mp_perso): full screen of the main menu, built in code with <see cref="UITheme"/>,
/// shown before a new solo game and before the multiplayer screen when this machine has no character yet.
/// A screen of the menu rather than a scene of its own: no scene / build list to maintain, no scene switch while a
/// network session may be open, and the menu canvas, theme and pad navigation are already there.
///
/// Left: 3D preview (<see cref="CharacterPreviewStage"/>, idle pose, drag with the mouse or right stick to turn, close-up
/// on the face for the face rows). Right: name (required, 20 characters), body (man / woman, lot perso_femme: same
/// skeleton, the woman's shape and no beard row), face (hair, hair colour, beard, eyebrows, eyes, eye colour, nose, ears),
/// outfit (top, arms, belt, trousers, shoes, one tint for the whole outfit), « Aléatoire », « Retour », « Valider ».
/// One skin: no skin choice.
/// Every control is a Selectable (<see cref="GamepadUIFocus"/> frames them); pad: Y random, X face / body, B back.
/// The confirmed character is remembered on this machine (<see cref="CharacterStore"/>) and worn in the game (<see cref="PlayerLook"/>).
/// Also the in-game editor (Options, F7 BUG-20261219-140503, lot perso_options): <see cref="OpenWith"/> with a
/// <see cref="Setup"/> (title, starting look, name locked, commit to the player instead of the store).
/// </summary>
public class CharacterCreatorScreen : MonoBehaviour
{
    /// <summary>How the screen is used (<see cref="OpenWith"/>). The defaults are the main menu's creator.</summary>
    public sealed class Setup
    {
        public string title = "Créer votre personnage";
        public string subtitle = "Un colon parmi les autres, homme ou femme : son nom, son visage, sa tenue. Tu pourras le changer avant chaque nouvelle partie.";
        /// <summary>Look shown first (copied); null: the last character of this machine, else a random one.</summary>
        public CharacterAppearance start;
        /// <summary>The name cannot change (network game): field and « Au hasard » disabled, no name required.</summary>
        public bool nameLocked;
        /// <summary>Échap / pad B handled here (false when UnifiedUIManager owns them: in game).</summary>
        public bool handlesBack = true;
        /// <summary>Hides the panel the screen opens from (false when UnifiedUIManager hides it).</summary>
        public bool hidesFrom = true;
        /// <summary>« Valider »: takes the look (a copy) instead of <see cref="CharacterStore.Save"/>; false keeps the screen open.</summary>
        public Func<CharacterAppearance, bool> commit;
    }

    static readonly Vector2 PanelSize = new Vector2(1500f, 860f);
    const float Pad = 28f;
    const float RowH = 42f;
    const float RowGap = 8f;
    const float PreviewW = 560f;
    const float ColumnW = 410f;
    const float StickTurnSpeed = 200f;   // degrees per second at full tilt
    const float DragTurnSpeed = 0.45f;   // degrees per pixel

    sealed class Row
    {
        public string label;
        public bool face;
        public Func<string> value;
        public Action<int> step;
        public TextMeshProUGUI valueText;
        public Button prev, next;
        public TextMeshProUGUI labelText;
        public CharacterSlot? slot;   // type rows: hidden when the body has no such part (a woman's beard)
    }

    /// <summary>Turns the preview when the mouse drags over it.</summary>
    sealed class PreviewDrag : MonoBehaviour, IDragHandler
    {
        public CharacterCreatorScreen owner;
        public void OnDrag(PointerEventData e) { if (owner != null && owner.stage != null) owner.stage.Rotate(e.delta.x * DragTurnSpeed); }
    }

    GameObject from;
    Action onConfirm, onBack;
    Setup setup = new Setup();
    string lockedName;
    TextMeshProUGUI titleText, subtitleText;
    Button randomNameButton;
    CharacterPreviewStage stage;
    CharacterAppearance look;
    CharacterPartCatalog catalog;
    readonly System.Random rng = new System.Random();

    RawImage preview;
    TMP_InputField nameField;
    TextMeshProUGUI statusText;
    Button focusButton;
    readonly List<Row> rows = new List<Row>();
    readonly List<Row> faceRows = new List<Row>();
    RectTransform currentColumn;
    readonly Dictionary<GameObject, Row> rowOf = new Dictionary<GameObject, Row>();
    GameObject lastSelected;

    // ---------- Open / close ----------

    /// <summary>
    /// Shows the creator in place of <paramref name="fromPanel"/> (hidden meanwhile). « Valider » remembers the character
    /// then calls <paramref name="confirm"/>; « Retour » calls <paramref name="back"/>. Returns false (nothing shown)
    /// when the screen cannot be built (no canvas, modular character pack missing): the caller goes on without it.
    /// </summary>
    public static bool Open(GameObject fromPanel, Action confirm, Action back) => OpenWith(fromPanel, null, confirm, back) != null;

    /// <summary>
    /// <see cref="Open"/> with a <see cref="Setup"/> (null: the main menu's creator). Returns the screen shown, or null
    /// (nothing shown) when it cannot be built.
    /// </summary>
    public static CharacterCreatorScreen OpenWith(GameObject fromPanel, Setup setup, Action confirm, Action back)
    {
        if (fromPanel == null) return null;
        Canvas c = fromPanel.GetComponentInParent<Canvas>(true);
        if (c == null) return null;
        CharacterPartCatalog cat = CharacterPartCatalog.Get();
        if (cat == null || cat.Types(CharacterSlot.Chest).Length == 0)
        {
            Debug.LogWarning("[Player] Créateur de personnage indisponible (pack GanzSe / NPCAppearanceConfig absent) : partie lancée sans.");
            return null;
        }
        Transform canvas = c.rootCanvas.transform;
        CharacterCreatorScreen screen = canvas.GetComponentInChildren<CharacterCreatorScreen>(true);
        if (screen == null)
        {
            var go = new GameObject("CharacterCreatorPanel", typeof(RectTransform));
            go.transform.SetParent(canvas, false);
            screen = go.AddComponent<CharacterCreatorScreen>();
            screen.catalog = cat;
            screen.Build();
        }
        screen.catalog = cat;
        screen.Show(fromPanel, setup ?? new Setup(), confirm, back);
        return screen;
    }

    void Show(GameObject fromPanel, Setup how, Action confirm, Action back)
    {
        from = fromPanel;
        setup = how;
        onConfirm = confirm;
        onBack = back;
        if (setup.hidesFrom && from != null && from != gameObject) from.SetActive(false);
        transform.SetAsLastSibling();
        gameObject.SetActive(true);
        titleText.text = setup.title;
        subtitleText.text = setup.subtitle;

        // The last character (or the given one), pre-filled; a first-time player gets a random settler and an empty name.
        look = setup.start != null ? setup.start.Clone() : CharacterStore.Last;
        if (look == null || !look.IsValid)
        {
            string keepName = look != null ? look.name : "";
            look = CharacterAppearance.CreateRandom(rng, catalog);
            look.name = keepName;
        }
        look.KeepCreatorChoices(catalog);
        lockedName = setup.nameLocked ? (look.name ?? "") : null;
        nameField.text = setup.nameLocked ? look.DisplayName : look.name ?? "";
        nameField.interactable = !setup.nameLocked;
        if (randomNameButton != null) randomNameButton.interactable = !setup.nameLocked;

        if (stage == null)
        {
            Rect r = ((RectTransform)preview.transform).rect;
            stage = CharacterPreviewStage.Create(Mathf.Max(256, Mathf.RoundToInt(r.width * 1.5f)), Mathf.Max(256, Mathf.RoundToInt(r.height * 1.5f)));
        }
        preview.texture = stage.Texture;
        stage.ResetView();
        stage.SetFaceFocus(false);
        SetStatus(null, false);
        RefreshAll();
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null); // the pad focus picks the first control
        lastSelected = null;
    }

    void Hide()
    {
        if (stage != null) Destroy(stage.gameObject);
        stage = null;
        if (preview != null) preview.texture = null;
        gameObject.SetActive(false);
    }

    void OnDisable()
    {
        // Leaving the menu scene with the screen open: no orphan stage.
        if (stage != null) Destroy(stage.gameObject);
        stage = null;
    }

    void Back()
    {
        PlayClick();
        Hide();
        onBack?.Invoke();
    }

    /// <summary>Closes the screen without calling back (the caller could not show it as a panel).</summary>
    public void Close() => Hide();

    void Confirm()
    {
        look.name = setup.nameLocked ? lockedName : CharacterAppearance.CleanName(nameField.text);
        if (!setup.nameLocked && string.IsNullOrEmpty(look.name))
        {
            SetStatus("Donne un nom à ton personnage (ou « Au hasard »).", true);
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(nameField.gameObject);
            return;
        }
        PlayClick();
        if (setup.commit != null)
        {
            if (!setup.commit(look.Clone()))
            {
                SetStatus("Ce personnage ne peut pas être appliqué. Essaie une autre tenue.", true);
                return;
            }
        }
        else
        {
            CharacterStore.Save(look);
            Debug.Log($"[Player] Personnage créé : « {look.name} » ({look.ToCode()}).");
        }
        Hide();
        onConfirm?.Invoke();
    }

    void Randomize()
    {
        PlayClick();
        string keep = setup.nameLocked ? lockedName : CharacterAppearance.CleanName(nameField.text);
        NPCAppearanceConfig config = NPCAppearanceConfig.Load();
        int body = look != null ? look.body : -1; // the chosen body stays
        look = config != null
            ? CharacterAppearance.CreateRandom(rng, catalog, config.baldChance, config.facialHairChance, body)
            : CharacterAppearance.CreateRandom(rng, catalog, body: body);
        look.name = string.IsNullOrEmpty(keep) && !setup.nameLocked ? CharacterAppearance.RandomName(rng, look.IsFemale) : keep;
        if (!setup.nameLocked) nameField.text = look.name;
        SetStatus(null, false);
        RefreshAll();
    }

    void RandomName()
    {
        if (setup.nameLocked) return;
        PlayClick();
        nameField.text = CharacterAppearance.RandomName(rng, look != null && look.IsFemale);
        look.name = nameField.text;
        SetStatus(null, false);
    }

    // ---------- Update ----------

    void Update()
    {
        if (stage == null) return;
        bool typing = nameField != null && nameField.isFocused;

        Vector2 stick = GameInput.Look();
        if (Mathf.Abs(stick.x) > 0.01f) stage.Rotate(stick.x * StickTurnSpeed * Time.unscaledDeltaTime);

        // Face rows frame the face, the others the whole body (X / the button override until the next row).
        GameObject sel = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
        if (sel != lastSelected)
        {
            lastSelected = sel;
            if (sel != null && rowOf.TryGetValue(sel, out Row row)) { stage.SetFaceFocus(row.face); RefreshFocusLabel(); }
        }

        if (!typing && GameInput.PadDown(GameAction.MenuY)) { GameInput.Consume(GameAction.MenuY); Randomize(); }
        if (!typing && GameInput.PadDown(GameAction.MenuX)) { GameInput.Consume(GameAction.MenuX); ToggleFocus(); }
        if (!typing && setup.handlesBack && GameInput.MenuBackDown()) Back();
    }

    void ToggleFocus()
    {
        if (stage == null) return;
        stage.SetFaceFocus(!stage.FaceFocus);
        RefreshFocusLabel();
    }

    void RefreshFocusLabel() => SetLabel(focusButton, stage != null && stage.FaceFocus ? "Vue d'ensemble" : "Gros plan sur le visage");

    // ---------- Choices ----------

    void RefreshAll()
    {
        LayoutFaceRows();
        foreach (Row r in rows) r.valueText.text = r.value();
        if (stage != null) stage.Show(look);
        RefreshFocusLabel();
    }

    /// <summary>Man / woman (lot perso_femme): a woman loses the beard row and the beard.</summary>
    void AddBodyRow(RectTransform parent, float y)
    {
        AddRow(parent, y, "Corps", false,
            () => look.IsFemale ? "Femme" : "Homme",
            dir =>
            {
                look.SetBody(look.IsFemale ? CharacterAppearance.BodyMan : CharacterAppearance.BodyWoman);
                LayoutFaceRows();
                foreach (Row r in rows) r.valueText.text = r.value(); // the beard went with the man
            });
    }

    /// <summary>Stacks the face rows the body has (no gap where the beard row was).</summary>
    void LayoutFaceRows()
    {
        if (look == null) return;
        float y = -36f;
        foreach (Row r in faceRows)
        {
            bool show = r.slot == null || look.SlotAllowed(r.slot.Value);
            r.labelText.gameObject.SetActive(show);
            r.prev.gameObject.SetActive(show);
            r.valueText.gameObject.SetActive(show);
            r.next.gameObject.SetActive(show);
            if (!show) continue;
            MoveRow(r, y);
            y -= RowH + RowGap;
        }
    }

    static void MoveRow(Row r, float y)
    {
        void SetY(RectTransform rt) => rt.anchoredPosition = new Vector2(rt.anchoredPosition.x, y);
        SetY(r.labelText.rectTransform);
        SetY((RectTransform)r.prev.transform);
        SetY(r.valueText.rectTransform);
        SetY((RectTransform)r.next.transform);
    }

    void AddTypeRow(RectTransform parent, float y, string label, CharacterSlot slot, string noun, string none)
    {
        var options = new List<int>();
        if (CharacterAppearance.Optional(slot)) options.Add(0);
        int[] offered = catalog.CreatorTypes(slot);
        options.AddRange(offered);
        int count = offered.Length;
        AddRow(parent, y, label, CharacterAppearance.IsFace(slot),
            () =>
            {
                int t = look.TypeOf(slot);
                if (t == 0) return none;
                int i = Array.IndexOf(offered, t);
                return $"{noun} {(i >= 0 ? i + 1 : t)} / {count}";
            },
            dir =>
            {
                int i = options.IndexOf(look.TypeOf(slot));
                i = (i < 0 ? 0 : i + dir + options.Count) % options.Count;
                look.SetType(slot, options[i]);
            });
        rows[rows.Count - 1].slot = slot;
    }

    void AddColourRow(RectTransform parent, float y, string label, CharacterSlot slot, bool face, bool outfit)
    {
        int[] colours = catalog.Colours(slot);
        if (colours.Length == 0) colours = new[] { 1 };
        AddRow(parent, y, label, face,
            () =>
            {
                int i = Array.IndexOf(colours, look.ColourOf(slot));
                return $"Teinte {(i >= 0 ? i + 1 : 1)} / {colours.Length}";
            },
            dir =>
            {
                int i = Array.IndexOf(colours, look.ColourOf(slot));
                i = (i < 0 ? 0 : i + dir + colours.Length) % colours.Length;
                if (outfit) look.OutfitColour = colours[i];
                else look.SetColour(slot, colours[i]);
            });
    }

    void AddRow(RectTransform parent, float y, string label, bool face, Func<string> value, Action<int> step)
    {
        var theme = UITheme.Current;
        var row = new Row { label = label, face = face, value = value, step = step };

        var l = theme.CreateText(parent, "Label_" + label, UITextRole.Body);
        l.text = label;
        l.color = theme.textMuted;
        l.alignment = TextAlignmentOptions.MidlineLeft;
        Place(l.rectTransform, 0f, y, 150f, RowH);
        row.labelText = l;

        row.prev = theme.CreateButton(parent, "<", UIButtonKind.Secondary);
        Place((RectTransform)row.prev.transform, 152f, y, 44f, RowH);
        row.valueText = theme.CreateText(parent, "Value_" + label, UITextRole.Body);
        row.valueText.alignment = TextAlignmentOptions.Center;
        Place(row.valueText.rectTransform, 200f, y, 158f, RowH);
        row.next = theme.CreateButton(parent, ">", UIButtonKind.Secondary);
        Place((RectTransform)row.next.transform, 362f, y, 44f, RowH);

        row.prev.onClick.AddListener(() => StepRow(row, -1));
        row.next.onClick.AddListener(() => StepRow(row, +1));
        rowOf[row.prev.gameObject] = row;
        rowOf[row.next.gameObject] = row;
        rows.Add(row);
        if (face && parent == currentColumn) faceRows.Add(row);
    }

    void StepRow(Row row, int dir)
    {
        PlayClick();
        row.step(dir);
        row.valueText.text = row.value();
        if (stage != null)
        {
            stage.Show(look);
            stage.SetFaceFocus(row.face);
            RefreshFocusLabel();
        }
    }

    // ---------- Build ----------

    void Build()
    {
        var theme = UITheme.Current;

        // Full-screen veil: the menu behind stays visible but takes no click.
        var root = (RectTransform)transform;
        UIThemeApplier.Stretch(root);
        var veil = gameObject.AddComponent<Image>();
        veil.color = theme.dimmerColor;

        var panelGo = new GameObject("Panel", typeof(RectTransform), typeof(Image));
        panelGo.transform.SetParent(root, false);
        var panel = (RectTransform)panelGo.transform;
        UIThemeApplier.Panel(panelGo.GetComponent<Image>(), UIAccent.Info, alpha: 1f);
        UIThemeApplier.Place(panel, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, PanelSize);
        UIScreenFit.Apply(panel, PanelSize, 0.94f, 0.96f, capAtReferenceScale: true);

        var title = theme.CreateText(panel, "Title", UITextRole.Title);
        title.text = "Créer votre personnage";
        titleText = title;
        Place(title.rectTransform, Pad, -22f, 700f, 44f);
        var subtitle = theme.CreateText(panel, "Subtitle", UITextRole.Small);
        subtitle.text = setup.subtitle;
        subtitleText = subtitle;
        subtitle.color = theme.textMuted;
        Place(subtitle.rectTransform, Pad, -66f, PanelSize.x - 2f * Pad, 24f);

        // Preview (left).
        var previewGo = new GameObject("Preview", typeof(RectTransform), typeof(RawImage));
        previewGo.transform.SetParent(panel, false);
        preview = previewGo.GetComponent<RawImage>();
        preview.color = Color.white;
        Place((RectTransform)previewGo.transform, Pad, -104f, PreviewW, 640f);
        previewGo.AddComponent<PreviewDrag>().owner = this;
        focusButton = Btn(theme, panel, "Gros plan sur le visage", UIButtonKind.Secondary, Pad + (PreviewW - 280f) * 0.5f, -754f, 280f, ToggleFocus);

        // Choices (right).
        float x0 = Pad + PreviewW + 40f;
        float y = -104f;
        Label(theme, panel, "Nom", x0, y);
        nameField = Field(theme, panel, "Nom du personnage (obligatoire)", x0 + 152f, y, 420f);
        nameField.characterLimit = CharacterAppearance.MaxNameLength;
        nameField.onValueChanged.AddListener(_ => SetStatus(null, false));
        nameField.onSubmit.AddListener(_ => Confirm());
        randomNameButton = Btn(theme, panel, "Au hasard", UIButtonKind.Secondary, x0 + 590f, y, 170f, RandomName);

        y -= RowH + RowGap;
        AddBodyRow(Column(panel, "Body", x0, y), 0f);

        y -= RowH + 26f;
        var face = Column(panel, "Face", x0, y);
        var outfit = Column(panel, "Outfit", x0 + ColumnW + 30f, y);
        Heading(theme, face, "Visage", 0f);
        Heading(theme, outfit, "Tenue", 0f);

        float step = RowH + RowGap;
        float fy = -36f;
        currentColumn = face;
        AddTypeRow(face, fy, "Cheveux", CharacterSlot.Hair, "Coupe", "Chauve"); fy -= step;
        AddColourRow(face, fy, "Couleur", CharacterSlot.Hair, true, false); fy -= step;
        AddTypeRow(face, fy, "Barbe", CharacterSlot.Beard, "Barbe", "Rasé"); fy -= step;
        AddTypeRow(face, fy, "Sourcils", CharacterSlot.Eyebrows, "Forme", null); fy -= step;
        AddTypeRow(face, fy, "Yeux", CharacterSlot.Eyes, "Forme", null); fy -= step;
        AddColourRow(face, fy, "Iris", CharacterSlot.Eyes, true, false); fy -= step;
        AddTypeRow(face, fy, "Nez", CharacterSlot.Nose, "Forme", null); fy -= step;
        AddTypeRow(face, fy, "Oreilles", CharacterSlot.Ears, "Forme", null);
        currentColumn = null;

        float oy = -36f;
        AddTypeRow(outfit, oy, "Casque", CharacterSlot.Helmet, "Casque", "Aucun"); oy -= step;
        AddTypeRow(outfit, oy, "Haut", CharacterSlot.Chest, "Modèle", null); oy -= step;
        AddTypeRow(outfit, oy, "Manches", CharacterSlot.Arms, "Modèle", null); oy -= step;
        AddTypeRow(outfit, oy, "Ceinture", CharacterSlot.Belt, "Modèle", null); oy -= step;
        AddTypeRow(outfit, oy, "Bas", CharacterSlot.Legs, "Modèle", null); oy -= step;
        AddTypeRow(outfit, oy, "Chaussures", CharacterSlot.Feet, "Modèle", null); oy -= step;
        AddColourRow(outfit, oy, "Teinte", CharacterSlot.Chest, false, true);

        statusText = theme.CreateText(panel, "Status", UITextRole.Body);
        statusText.textWrappingMode = TextWrappingModes.Normal;
        statusText.alignment = TextAlignmentOptions.TopLeft;
        Place(statusText.rectTransform, x0, -666f, 2f * ColumnW + 30f, 60f);

        // Buttons (bottom right).
        BottomBtn(theme, panel, "Valider", UIButtonKind.Primary, -Pad, 200f, Confirm);
        BottomBtn(theme, panel, "Retour", UIButtonKind.Secondary, -Pad - 220f, 170f, Back);
        BottomBtn(theme, panel, "Aléatoire", UIButtonKind.Secondary, -Pad - 410f, 190f, Randomize);

        var hint = theme.CreateText(panel, "Hint", UITextRole.Small);
        InputHintText.Bind(hint, HintText);
        hint.color = theme.textDisabled;
        hint.alignment = TextAlignmentOptions.Center;
        UIThemeApplier.Place(hint.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
            new Vector2(0f, 6f), new Vector2(PanelSize.x - 2f * Pad, 22f));

        gameObject.SetActive(false);
    }

    static string HintText()
    {
        if (GameInput.UsingPad)
            return $"{GameInput.Label(GameAction.Look)} : tourner   ·   {GameInput.Label(GameAction.MenuX)} : visage / corps   ·   " +
                   $"{GameInput.Label(GameAction.MenuY)} : aléatoire   ·   {GameInput.Label(GameAction.MenuBack)} : retour";
        return $"Glisser sur l'aperçu : tourner   ·   {GameInput.Label(GameAction.Submit)} : valider   ·   {GameInput.Label(GameAction.MenuBack)} : retour";
    }

    // ---------- Widgets ----------

    void SetStatus(string text, bool error)
    {
        if (statusText == null) return;
        statusText.text = text ?? "";
        statusText.color = error ? UITheme.Current.accentError : UITheme.Current.textMuted;
    }

    static void SetLabel(Button b, string text)
    {
        var t = b != null ? b.GetComponentInChildren<TMP_Text>(true) : null;
        if (t != null && t.text != text) t.text = text;
    }

    static void PlayClick()
    {
        if (SoundEffectsManager.Instance != null) SoundEffectsManager.Instance.PlaySound("UI_Click");
    }

    static void Place(RectTransform rt, float x, float y, float w, float h) =>
        UIThemeApplier.Place(rt, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, y), new Vector2(w, h));

    static RectTransform Column(RectTransform parent, string name, float x, float y)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        Place(rt, x, y, ColumnW, 460f);
        return rt;
    }

    static void Heading(UITheme theme, RectTransform parent, string text, float y)
    {
        var t = theme.CreateText(parent, "Heading_" + text, UITextRole.Label);
        t.text = text;
        t.color = theme.accentInfo;
        Place(t.rectTransform, 0f, y, ColumnW, 28f);
    }

    static void Label(UITheme theme, RectTransform parent, string text, float x, float y)
    {
        var t = theme.CreateText(parent, "Label_" + text, UITextRole.Label);
        t.text = text;
        t.color = theme.accentInfo;
        t.alignment = TextAlignmentOptions.MidlineLeft;
        Place(t.rectTransform, x, y, 150f, RowH);
    }

    static Button Btn(UITheme theme, RectTransform parent, string label, UIButtonKind kind, float x, float y, float w, Action onClick)
    {
        var b = theme.CreateButton(parent, label, kind);
        Place((RectTransform)b.transform, x, y, w, RowH);
        b.onClick.AddListener(() => onClick());
        return b;
    }

    static Button BottomBtn(UITheme theme, RectTransform parent, string label, UIButtonKind kind, float rightX, float w, Action onClick)
    {
        var b = theme.CreateButton(parent, label, kind);
        UIThemeApplier.Place((RectTransform)b.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f),
            new Vector2(rightX, 34f), new Vector2(w, RowH + 4f));
        b.onClick.AddListener(() => onClick());
        return b;
    }

    static TMP_InputField Field(UITheme theme, RectTransform parent, string placeholder, float x, float y, float w)
    {
        var go = new GameObject("NameField", typeof(RectTransform), typeof(Image));
        go.SetActive(false);
        go.transform.SetParent(parent, false);
        var area = new GameObject("Text Area", typeof(RectTransform), typeof(RectMask2D));
        area.transform.SetParent(go.transform, false);
        var art = (RectTransform)area.transform;
        art.anchorMin = Vector2.zero;
        art.anchorMax = Vector2.one;
        art.offsetMin = new Vector2(10f, 2f);
        art.offsetMax = new Vector2(-10f, -2f);
        TextMeshProUGUI ph = theme.CreateText(art, "Placeholder", UITextRole.Body);
        UIThemeApplier.Stretch(ph.rectTransform);
        TextMeshProUGUI text = theme.CreateText(art, "Text", UITextRole.Body);
        UIThemeApplier.Stretch(text.rectTransform);

        var field = go.AddComponent<TMP_InputField>();
        field.targetGraphic = go.GetComponent<Image>();
        field.textViewport = art;
        field.textComponent = text;
        field.placeholder = ph;
        field.lineType = TMP_InputField.LineType.SingleLine;
        UIThemeApplier.InputField(field, UIAccent.Info, placeholder);
        Place((RectTransform)go.transform, x, y, w, RowH);
        go.SetActive(true);
        return field;
    }
}
