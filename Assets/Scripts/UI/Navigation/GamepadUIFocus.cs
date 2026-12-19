using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Pad navigation in the menus (BACKLOG « manette »): the EventSystem (StandaloneInputModule: left stick /
/// d-pad axes Horizontal-Vertical, A = Submit, B = Cancel) only moves a selection that exists. While the pad
/// is in use and a menu is up, this keeps one: when nothing usable is selected, or when a menu opens above
/// the selection (higher canvas), it selects the first control of the top menu (top-left first, a close
/// « X » last). It also scrolls a list to keep the selection in view, and the right stick scrolls it.
/// Not in the dialogue (its pad keys are its own, see DialogueUI) nor on the map (the left stick pans).
/// Nothing is selected while the mouse / keyboard is in use (no change for them).
///
/// BUG-20261218-151841 (« le menu marche pas à la manette »): the selection did move, but nothing showed
/// it (every themed button, and the scene's pause buttons, have selectedColor == normalColor), and the
/// d-pad is not on the Horizontal / Vertical axes the EventSystem reads. So this also:
/// - draws a frame around the selected control (own overlay canvas, whatever the button's colours);
/// - moves the selection with the d-pad (with repeat), except in the panels where the d-pad switches
///   panels (inventory, craft, missions, notebook, journal, map);
/// - consumes the A that validates a menu button, so it does not also jump when the menu closes.
/// </summary>
[DefaultExecutionOrder(-500)]
public sealed class GamepadUIFocus : MonoBehaviour
{
    const float RecheckInterval = 0.25f;
    const float StickScrollSpeed = 1.2f;   // viewport heights per second at full tilt
    const int FrameSortingOrder = 32100;   // above every panel, the death panel and the fader
    const float FramePadding = 4f;         // pixels around the control, at 1080p
    const float FrameThickness = 3f;

    static GamepadUIFocus instance;
    float nextCheck;
    GameObject lastSelected;

    Canvas frameCanvas;
    RectTransform frame;
    static readonly Vector3[] Corners = new Vector3[4];

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { instance = null; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (instance != null) return;
        var go = new GameObject("GamepadUIFocus");
        DontDestroyOnLoad(go);
        go.hideFlags = HideFlags.HideInHierarchy;
        instance = go.AddComponent<GamepadUIFocus>();
    }

    void OnDestroy()
    {
        if (frameCanvas != null) Destroy(frameCanvas.gameObject);
    }

    /// <summary>
    /// Before the gameplay scripts: the A that submits a menu button is consumed (it would jump once the
    /// pause closes); the d-pad moves the selection like the stick does.
    /// </summary>
    void Update()
    {
        if (!MenuUp()) return;
        if (GameInput.PadDown(GameAction.Submit)) GameInput.Consume(PadButton.A);
        if (DPadSwitchesPanels()) return;

        MoveDirection dir = MoveDirection.None;
        if (GameInput.PadDown(GameAction.ListUp)) dir = MoveDirection.Up;
        else if (GameInput.PadDown(GameAction.ListDown)) dir = MoveDirection.Down;
        else if (GameInput.PadDown(GameAction.NavLeft)) dir = MoveDirection.Left;
        else if (GameInput.PadDown(GameAction.NavRight)) dir = MoveDirection.Right;
        if (dir == MoveDirection.None) return;

        EventSystem es = EventSystem.current;
        if (es == null) return;
        GameObject sel = es.currentSelectedGameObject;
        if (sel == null || !sel.activeInHierarchy || !IsUsable(sel.GetComponent<Selectable>()))
        {
            // First press with nothing selected: select, do not move yet.
            Selectable best = PickBest(out _);
            if (best != null) es.SetSelectedGameObject(best.gameObject);
            return;
        }
        var data = new AxisEventData(es) { moveDir = dir, moveVector = DirVector(dir) };
        ExecuteEvents.Execute(sel, data, ExecuteEvents.moveHandler);
    }

    static Vector2 DirVector(MoveDirection d)
    {
        switch (d)
        {
            case MoveDirection.Up: return Vector2.up;
            case MoveDirection.Down: return Vector2.down;
            case MoveDirection.Left: return Vector2.left;
            default: return Vector2.right;
        }
    }

    /// <summary>Panels of the tab bar: there the d-pad goes to another panel (PanelTabBar), not to a button.</summary>
    static bool DPadSwitchesPanels()
    {
        UnifiedUIManager ui = UnifiedUIManager.Current;
        if (ui == null || !SceneNames.IsGameActive) return false;
        if (ShopUI.Instance != null && ShopUI.Instance.IsOpen) return false;
        if (ReaderPanel.Instance != null && ReaderPanel.Instance.IsOpen) return false;
        switch (ui.CurrentPanelName)
        {
            case UnifiedUIPanelNames.Inventory:
            case UnifiedUIPanelNames.Craft:
            case UnifiedUIPanelNames.QuestJournal:
            case UnifiedUIPanelNames.AdventureJournal:
            case UnifiedUIPanelNames.FaunaNotebook:
            case UnifiedUIPanelNames.WorldMap:
                return true;
            default:
                return false;
        }
    }

    void LateUpdate()
    {
        GameObject shown = UpdateSelection();
        ShowFrame(shown);
    }

    /// <summary>Keeps a selection in the top menu; returns the control to frame (null: no frame).</summary>
    GameObject UpdateSelection()
    {
        if (!GameInput.UsingPad) { lastSelected = null; return null; }
        EventSystem es = EventSystem.current;
        if (es == null || !MenuUp()) { lastSelected = null; return null; }

        GameObject sel = es.currentSelectedGameObject;
        bool valid = sel != null && sel.activeInHierarchy && IsUsable(sel.GetComponent<Selectable>());
        if (!valid || Time.unscaledTime >= nextCheck)
        {
            nextCheck = Time.unscaledTime + RecheckInterval;
            Selectable best = PickBest(out int bestOrder);
            if (best != null && (!valid || SortOrder(sel.transform) < bestOrder))
            {
                es.SetSelectedGameObject(best.gameObject);
                sel = best.gameObject;
                valid = true;
            }
        }
        if (!valid) return null;

        ScrollRect scroll = sel.GetComponentInParent<ScrollRect>();
        if (scroll == null) { lastSelected = sel; return sel; }
        if (sel != lastSelected) KeepInView(scroll, (RectTransform)sel.transform);
        lastSelected = sel;
        StickScroll(scroll);
        return sel;
    }

    // ---------- Focus frame ----------

    void ShowFrame(GameObject target)
    {
        var rt = target != null ? target.transform as RectTransform : null;
        if (rt == null)
        {
            if (frameCanvas != null && frameCanvas.enabled) frameCanvas.enabled = false;
            return;
        }
        if (frameCanvas == null) BuildFrame();

        Canvas owner = target.GetComponentInParent<Canvas>();
        Camera cam = owner != null && owner.rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay
            ? owner.rootCanvas.worldCamera : null;
        rt.GetWorldCorners(Corners);
        Vector2 min = new Vector2(float.MaxValue, float.MaxValue), max = new Vector2(float.MinValue, float.MinValue);
        for (int i = 0; i < 4; i++)
        {
            Vector2 p = RectTransformUtility.WorldToScreenPoint(cam, Corners[i]);
            min = Vector2.Min(min, p);
            max = Vector2.Max(max, p);
        }
        float scale = Mathf.Max(0.5f, Screen.height / 1080f);
        float pad = FramePadding * scale;
        frame.anchoredPosition = min - new Vector2(pad, pad);
        frame.sizeDelta = max - min + new Vector2(2f * pad, 2f * pad);
        float t = Mathf.Max(2f, Mathf.Round(FrameThickness * scale));
        for (int i = 0; i < frame.childCount; i++)
        {
            var edge = (RectTransform)frame.GetChild(i);
            bool horizontal = i < 2;
            edge.sizeDelta = horizontal ? new Vector2(0f, t) : new Vector2(t, 0f);
        }
        if (!frameCanvas.enabled) frameCanvas.enabled = true;
    }

    void BuildFrame()
    {
        var go = new GameObject("GamepadFocusFrame", typeof(RectTransform));
        DontDestroyOnLoad(go);
        go.hideFlags = HideFlags.HideInHierarchy;
        frameCanvas = go.AddComponent<Canvas>();
        frameCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        frameCanvas.sortingOrder = FrameSortingOrder;   // no GraphicRaycaster: never takes a click

        var frameGo = new GameObject("Frame", typeof(RectTransform));
        frame = (RectTransform)frameGo.transform;
        frame.SetParent(go.transform, false);
        frame.anchorMin = frame.anchorMax = Vector2.zero;
        frame.pivot = Vector2.zero;

        UITheme theme = UITheme.Current;
        Color color = theme != null ? theme.accentQuest : new Color(0.95f, 0.78f, 0.35f);
        color.a = 1f;
        // Bottom, top, left, right.
        Edge("Bottom", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), color);
        Edge("Top", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), color);
        Edge("Left", new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0.5f), color);
        Edge("Right", new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(1f, 0.5f), color);
        frameCanvas.enabled = false;
    }

    void Edge(string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        var rt = (RectTransform)go.transform;
        rt.SetParent(frame, false);
        rt.anchorMin = anchorMin;
        rt.anchorMax = anchorMax;
        rt.pivot = pivot;
        rt.anchoredPosition = Vector2.zero;
        var img = go.GetComponent<Image>();
        img.color = color;
        img.raycastTarget = false;
    }

    /// <summary>A menu that wants a selection is in front of the game.</summary>
    static bool MenuUp()
    {
        if (DialogueUI.Instance != null && DialogueUI.Instance.IsDialogueOpen()) return false;
        UnifiedUIManager ui = UnifiedUIManager.Current;
        if (ui != null && ui.CurrentPanelName == UnifiedUIPanelNames.WorldMap) return false;
        if (!SceneNames.IsGameActive) return true;                       // main menu
        if (ui != null && ui.IsShowingPanel) return true;
        if (ShopUI.Instance != null && ShopUI.Instance.IsOpen) return true;
        if (ReaderPanel.Instance != null && ReaderPanel.Instance.IsOpen) return true;
        return false;
    }

    static bool IsUsable(Selectable s)
    {
        if (s == null || !s.isActiveAndEnabled || !s.IsInteractable()) return false;
        if (s.navigation.mode == Navigation.Mode.None) return false;          // tab bar, decorative widgets
        // A selected text field takes the keyboard (and blocks the shortcuts); a scrollbar first is odd.
        if (s is Scrollbar || s is InputField || s.GetComponent<TMP_InputField>() != null) return false;
        return true;
    }

    static Selectable PickBest(out int bestOrder)
    {
        Selectable best = null;
        bestOrder = int.MinValue;
        bool bestIsClose = true;
        Vector2 bestPos = Vector2.zero;
        foreach (Selectable s in Selectable.allSelectablesArray)
        {
            if (!IsUsable(s) || !OnScreen(s)) continue;
            int order = SortOrder(s.transform);
            bool isClose = LooksLikeClose(s);
            Vector2 pos = ScreenPos(s);
            bool better;
            if (best == null || order != bestOrder) better = best == null || order > bestOrder;
            else if (isClose != bestIsClose) better = !isClose;
            else if (Mathf.Abs(pos.y - bestPos.y) > 8f) better = pos.y > bestPos.y;   // higher first
            else better = pos.x < bestPos.x;                                        // then left first
            if (!better) continue;
            best = s;
            bestOrder = order;
            bestIsClose = isClose;
            bestPos = pos;
        }
        return best;
    }

    /// <summary>Sorting order of the canvas that draws it (the nearest one that sorts on its own).</summary>
    static int SortOrder(Transform t)
    {
        Canvas c = t.GetComponentInParent<Canvas>();
        while (c != null && !c.isRootCanvas && !c.overrideSorting)
        {
            Transform parent = c.transform.parent;
            c = parent != null ? parent.GetComponentInParent<Canvas>() : null;
        }
        return c != null ? c.sortingOrder : 0;
    }

    static Vector2 ScreenPos(Selectable s)
    {
        var rt = (RectTransform)s.transform;
        Canvas canvas = s.GetComponentInParent<Canvas>();
        Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
        return RectTransformUtility.WorldToScreenPoint(cam, rt.TransformPoint(rt.rect.center));
    }

    static bool OnScreen(Selectable s)
    {
        Vector2 p = ScreenPos(s);
        return p.x >= 0f && p.y >= 0f && p.x <= Screen.width && p.y <= Screen.height;
    }

    static bool LooksLikeClose(Selectable s)
    {
        string n = s.gameObject.name.ToLowerInvariant();
        if (n.Contains("close") || n.Contains("fermer") || n.Contains("back") || n.Contains("retour")) return true;
        TMP_Text label = s.GetComponentInChildren<TMP_Text>();
        string t = label != null ? label.text.Trim() : "";
        return t == "X" || t == "x" || t == "×" || t == "✕";
    }

    static void KeepInView(ScrollRect scroll, RectTransform item)
    {
        if (!scroll.vertical || scroll.content == null) return;
        RectTransform viewport = scroll.viewport != null ? scroll.viewport : (RectTransform)scroll.transform;
        Bounds b = RectTransformUtility.CalculateRelativeRectTransformBounds(viewport, item);
        Rect r = viewport.rect;
        float dy = 0f;
        if (b.max.y > r.yMax) dy = b.max.y - r.yMax;          // above the view: bring the content down
        else if (b.min.y < r.yMin) dy = b.min.y - r.yMin;     // below: bring it up
        if (Mathf.Abs(dy) < 0.5f) return;
        scroll.StopMovement();
        scroll.content.anchoredPosition -= new Vector2(0f, dy);
    }

    static void StickScroll(ScrollRect scroll)
    {
        float y = GameInput.Look().y;
        if (y == 0f || !scroll.vertical || scroll.content == null) return;
        RectTransform viewport = scroll.viewport != null ? scroll.viewport : (RectTransform)scroll.transform;
        float overflow = scroll.content.rect.height - viewport.rect.height;
        if (overflow <= 1f) return;
        float delta = y * StickScrollSpeed * Time.unscaledDeltaTime * viewport.rect.height / overflow;
        scroll.verticalNormalizedPosition = Mathf.Clamp01(scroll.verticalNormalizedPosition + delta);
    }
}
