using System;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Credits page of the main menu (BACKLOG 1224), styled with the shared <see cref="UITheme"/> and rebuilt at
/// runtime inside the scene's credits panel (its legacy content is hidden), like <see cref="OptionsScreen"/>.
/// Lists <see cref="CreditsText"/> (Resources/Credits/credits.txt, generated from .claude-docs/reference/CREDITS.md):
/// mandatory for the CC-BY and CC-BY-NC assets.
/// « Retour », Échap and B go back to the menu. Scrolling: mouse wheel, ↑ ↓ / Page ↑ Page ↓ / Début Fin,
/// pad sticks (left or right) and d-pad (the only selectable control is « Retour », so nothing else uses them).
/// </summary>
public class CreditsScreen : MonoBehaviour
{
    static readonly Vector2 PanelSize = new Vector2(820f, 680f);
    const float Pad = 28f;
    const float HeaderHeight = 92f;
    const float FooterHeight = 84f;

    Action onBack;
    ScrollRect scroll;

    /// <summary>Builds the screen inside <paramref name="panel"/> (once). <paramref name="onBack"/>: « Retour » and Échap.</summary>
    public static CreditsScreen Attach(GameObject panel, Action onBack)
    {
        if (panel == null) return null;
        var screen = panel.GetComponent<CreditsScreen>();
        if (screen != null) return screen;
        screen = panel.AddComponent<CreditsScreen>();
        screen.onBack = onBack;
        screen.Build();
        return screen;
    }

    void OnEnable()
    {
        if (scroll != null) scroll.verticalNormalizedPosition = 1f;
    }

    void Update()
    {
        if (GameInput.MenuBackDown()) { onBack?.Invoke(); return; }
        ScrollInput();
    }

    const float StickScrollSpeed = 1.2f;   // viewport heights per second at full tilt
    const float StepFraction = 0.25f;      // one arrow / d-pad press = a quarter of the viewport

    /// <summary>Keyboard and pad scrolling (the mouse wheel is handled by the ScrollRect itself).</summary>
    void ScrollInput()
    {
        if (scroll == null || scroll.content == null) return;
        RectTransform viewport = scroll.viewport != null ? scroll.viewport : (RectTransform)scroll.transform;
        float overflow = scroll.content.rect.height - viewport.rect.height;
        if (overflow <= 1f) return;
        float perViewport = viewport.rect.height / overflow;   // normalized delta for one viewport height

        float delta = 0f;
        float stick = GameInput.Look().y + GameInput.LeftStickShaped().y;
        delta += Mathf.Clamp(stick, -1f, 1f) * StickScrollSpeed * Time.unscaledDeltaTime * perViewport;
        if (GameInput.PadDown(GameAction.ListUp) || Input.GetKeyDown(KeyCode.UpArrow)) delta += StepFraction * perViewport;
        if (GameInput.PadDown(GameAction.ListDown) || Input.GetKeyDown(KeyCode.DownArrow)) delta -= StepFraction * perViewport;
        if (Input.GetKeyDown(KeyCode.PageUp)) delta += 0.9f * perViewport;
        if (Input.GetKeyDown(KeyCode.PageDown)) delta -= 0.9f * perViewport;
        if (Input.GetKeyDown(KeyCode.Home)) delta = 1f;
        if (Input.GetKeyDown(KeyCode.End)) delta = -1f;
        if (delta == 0f) return;
        scroll.StopMovement();
        scroll.verticalNormalizedPosition = Mathf.Clamp01(scroll.verticalNormalizedPosition + delta);
    }

    void Build()
    {
        var theme = UITheme.Current;
        var panel = (RectTransform)transform;
        foreach (Transform child in panel) child.gameObject.SetActive(false);

        var bg = GetComponent<Image>();
        if (bg == null) bg = gameObject.AddComponent<Image>();
        UIThemeApplier.Panel(bg, UIAccent.Info, alpha: 1f);
        UIThemeApplier.Place(panel, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, PanelSize);
        UIScreenFit.Apply(panel, PanelSize, 0.9f, 0.92f, capAtReferenceScale: true);

        var body = new GameObject("ThemedCredits", typeof(RectTransform));
        body.transform.SetParent(panel, false);
        var bodyRT = (RectTransform)body.transform;
        UIThemeApplier.Stretch(bodyRT);

        var title = theme.CreateText(bodyRT, "Title", UITextRole.Title);
        title.text = "Crédits";
        UIThemeApplier.Place(title.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(Pad, -24f), new Vector2(360f, 44f));
        var subtitle = theme.CreateText(bodyRT, "Subtitle", UITextRole.Small);
        subtitle.text = "Claudius utilise des ressources créées par d'autres. Merci à eux.";
        UIThemeApplier.Place(subtitle.rectTransform, new Vector2(0f, 1f), Vector2.one, new Vector2(0f, 1f),
            new Vector2(Pad, -66f), new Vector2(-2f * Pad, 22f));

        scroll = UIThemeApplier.CreateScrollList(bodyRT, "Sections", out RectTransform content, 6f);
        UIThemeApplier.Stretch((RectTransform)scroll.transform, new Vector2(Pad, FooterHeight), new Vector2(Pad, HeaderHeight + 6f));

        string muted = UIThemeApplier.Hex(theme.textDisabled);
        bool first = true;
        var sections = CreditsText.Load();
        if (sections.Count == 0)
        {
            var missing = theme.CreateText(content, "Missing", UITextRole.Body);
            missing.text = "Liste des crédits introuvable.";
            Wrap(missing);
        }
        foreach (CreditsText.Section section in sections)
        {
            var head = theme.CreateText(content, "Section", UITextRole.Label);
            head.text = Escape(section.title);
            head.color = theme.accentInfo;
            head.alignment = TextAlignmentOptions.BottomLeft;
            head.margin = new Vector4(2f, first ? 0f : 14f, 0f, 2f);
            Wrap(head);
            first = false;

            if (!string.IsNullOrEmpty(section.note))
            {
                var note = theme.CreateText(content, "Note", UITextRole.Small);
                note.text = Escape(section.note);
                note.color = theme.textDisabled;
                note.margin = new Vector4(2f, 0f, 0f, 4f);
                Wrap(note);
            }

            foreach (CreditsText.Entry e in section.entries)
            {
                var line = theme.CreateText(content, "Entry", UITextRole.Body);
                line.text = Format(e, muted);
                line.margin = new Vector4(14f, 2f, 0f, 2f);
                Wrap(line);
            }
        }

        var back = theme.CreateButton(bodyRT, "Retour", UIButtonKind.Primary);
        UIThemeApplier.Place((RectTransform)back.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f),
            new Vector2(-Pad, 20f), new Vector2(160f, 44f));
        back.onClick.AddListener(() => onBack?.Invoke());

        var hint = theme.CreateText(bodyRT, "Hint", UITextRole.Small);
        InputHintText.Bind(hint, "Échap : retour", "B : retour");
        hint.color = theme.textDisabled;
        hint.alignment = TextAlignmentOptions.Center;
        UIThemeApplier.Place(hint.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
            new Vector2(0f, 30f), new Vector2(240f, 24f));
    }

    /// <summary>« Title » par Author, then licence · link · use in a muted second line.</summary>
    static string Format(CreditsText.Entry e, string mutedHex)
    {
        var sb = new StringBuilder();
        sb.Append("<b>« ").Append(Escape(e.title)).Append(" »</b>");
        if (!string.IsNullOrEmpty(e.author)) sb.Append(" par ").Append(Escape(e.author));
        var details = new StringBuilder();
        Join(details, Escape(e.licence));
        Join(details, Escape(e.url));
        Join(details, string.IsNullOrEmpty(e.use) ? null : "dans le jeu : " + Escape(e.use));
        if (details.Length > 0) sb.Append("\n<size=85%><color=#").Append(mutedHex).Append('>').Append(details).Append("</color></size>");
        return sb.ToString();
    }

    /// <summary>The text comes from a data file: no rich-text tag of its own.</summary>
    static string Escape(string s) => string.IsNullOrEmpty(s) ? s : s.Replace("<", "<noparse><</noparse>");

    static void Join(StringBuilder sb, string part)
    {
        if (string.IsNullOrEmpty(part)) return;
        if (sb.Length > 0) sb.Append("  ·  ");
        sb.Append(part);
    }

    /// <summary>Multi-line text whose height follows its content in the scroll list.</summary>
    static void Wrap(TextMeshProUGUI t)
    {
        t.textWrappingMode = TextWrappingModes.Normal;
        t.overflowMode = TextOverflowModes.Overflow;
        t.alignment = t.alignment == TextAlignmentOptions.BottomLeft ? TextAlignmentOptions.BottomLeft : TextAlignmentOptions.TopLeft;
        t.raycastTarget = false;
    }
}
