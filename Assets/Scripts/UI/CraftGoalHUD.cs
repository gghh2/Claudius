using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// HUD card of the craft goal (<see cref="PlayerCraftGoal"/>, F7 BUG-20261217-221815 and BUG-20261218-111135),
/// left column above the survival gauges and the weather card: the recipe on one line, then its steps in order,
/// one per line, live: « Ramasser des branches 0/4 », « Fabriquer : fagot de bois 0/1 », « Fabriquer : Feu de camp ».
/// A step met is struck through and dimmed, the step to do now is marked in the quest colour, the later ones are
/// dimmed. The card grows upwards with the number of steps. Shown only while a goal is followed; hidden under
/// full-screen panels, like <see cref="WeatherFeelHUD"/>, but kept over the inventory and the craft panel, live while
/// crafting (<see cref="StatusHudOverPanel"/>, BUG-20261218-114946): above their veil, shrunk towards its bottom-left
/// corner when it would overlap their frame. Presentation only. Self-installed in the Game scene.
/// </summary>
public class CraftGoalHUD : MonoBehaviour
{
    const float Width = 330f;
    const float TitleHeight = 22f;
    const float LineHeight = 19f;
    const float BottomPad = 6f;
    /// <summary>Longer chains are cut: the first steps not done stay visible.</summary>
    const int MaxLines = 6;
    /// <summary>SurvivalHUD's origin (see WeatherFeelHUD), two rows above the weather card (slot 5).</summary>
    static readonly Vector2 Origin = new Vector2(14f, 84f + 6 * 30f + 4f);

    Canvas canvas;
    CanvasGroup group;
    RectTransform cardRect;
    TextMeshProUGUI title;
    TextMeshProUGUI lines;
    int shownLines = -1;
    readonly StringBuilder sb = new StringBuilder();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Hook()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name != SceneNames.Game || FindFirstObjectByType<CraftGoalHUD>() != null) return;
        var go = new GameObject("CraftGoalHUD");
        SceneManager.MoveGameObjectToScene(go, scene);
        go.AddComponent<CraftGoalHUD>();
    }

    void Awake() { Build(); }

    void Build()
    {
        UITheme theme = UITheme.Current;
        var cgo = new GameObject("CraftGoalCanvas");
        cgo.transform.SetParent(transform, false);
        canvas = cgo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = SurvivalHUD.HudSortingOrder;
        cgo.AddComponent<CanvasScaler>();
        cgo.AddComponent<DedicatedCanvas>();

        var card = new GameObject("Goal", typeof(RectTransform));
        card.transform.SetParent(cgo.transform, false);
        cardRect = (RectTransform)card.transform;
        UIThemeApplier.Place(cardRect, Vector2.zero, Vector2.zero, Vector2.zero, Origin, new Vector2(Width, HeightFor(1)));
        Image bg = card.AddComponent<Image>();
        bg.raycastTarget = false;
        theme.StyleCard(bg, theme.hudColor);
        theme.AddAccentLine(cardRect, theme.accentQuest, top: false);
        group = card.AddComponent<CanvasGroup>();
        group.alpha = 0f;
        group.blocksRaycasts = false;
        group.interactable = false;

        title = theme.CreateText(card.transform, "Title", UITextRole.Label);
        title.color = theme.accentQuest;
        title.alignment = TextAlignmentOptions.MidlineLeft;
        title.raycastTarget = false;
        UIThemeApplier.Place(title.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(8f, -3f), new Vector2(Width - 14f, 18f));

        lines = theme.CreateText(card.transform, "Steps", UITextRole.Small);
        lines.color = theme.textPrimary;
        lines.alignment = TextAlignmentOptions.TopLeft;
        lines.overflowMode = TextOverflowModes.Ellipsis;
        lines.textWrappingMode = TextWrappingModes.NoWrap;
        lines.richText = true;
        lines.raycastTarget = false;
        // Fixed line spacing: the card height follows the number of lines.
        lines.lineSpacing = 0f;
        UIThemeApplier.Stretch(lines.rectTransform, new Vector2(8f, BottomPad), new Vector2(6f, TitleHeight));
    }

    static float HeightFor(int lineCount) => TitleHeight + Mathf.Max(1, lineCount) * LineHeight + BottomPad;

    void Update()
    {
        PlayerCraftGoal goal = PlayerCraftGoal.LocalActive;
        bool overPanel = StatusHudOverPanel.Active;
        canvas.sortingOrder = StatusHudOverPanel.SortingOrder(SurvivalHUD.HudSortingOrder);
        // The card's pivot is its bottom-left corner (Origin): the scale shrinks it towards that corner.
        float fit = overPanel ? StatusHudOverPanel.FitScale(Origin, cardRect.sizeDelta) : 1f;
        if (fit > 0f && !Mathf.Approximately(cardRect.localScale.x, fit)) cardRect.localScale = new Vector3(fit, fit, 1f);
        bool visible = goal != null && (overPanel ? fit > 0f : !UnifiedUIManager.HudShouldHide(keepDuringDialogue: false));
        group.alpha = Mathf.MoveTowards(group.alpha, visible ? 1f : 0f, Time.unscaledDeltaTime * 3f);
        if (goal == null) return;
        string t = "Objectif · " + goal.Recipe.displayName;
        if (title.text != t) title.text = t;

        int count = BuildLines(goal);
        string l = sb.ToString();
        if (lines.text != l) lines.text = l;
        if (count != shownLines)
        {
            shownLines = count;
            cardRect.sizeDelta = new Vector2(Width, HeightFor(count));
        }
    }

    /// <summary>The steps as rich text into <see cref="sb"/>; returns the number of lines.</summary>
    int BuildLines(PlayerCraftGoal goal)
    {
        sb.Length = 0;
        IReadOnlyList<CraftStep> steps = goal.Steps;
        if (steps.Count == 0) { sb.Append(goal.ProgressLine); return 1; }
        UITheme theme = UITheme.Current;
        string muted = UIThemeApplier.Hex(theme.textMuted);
        string quest = UIThemeApplier.Hex(theme.accentQuest);
        int current = goal.CurrentStepIndex;
        // Too many steps: start so that the current one and the next ones fit.
        int first = 0;
        if (steps.Count > MaxLines && current > 0) first = Mathf.Clamp(current - 1, 0, steps.Count - MaxLines);
        int count = 0;
        for (int i = first; i < steps.Count && count < MaxLines; i++, count++)
        {
            if (count > 0) sb.Append('\n');
            CraftStep s = steps[i];
            if (s.done) sb.Append("<color=#").Append(muted).Append("><s>").Append(s.Line).Append("</s></color>");
            else if (i == current) sb.Append("<color=#").Append(quest).Append(">> </color>").Append(s.Line);
            else sb.Append("<color=#").Append(muted).Append(">").Append(s.Line).Append("</color>");
        }
        return count;
    }
}
