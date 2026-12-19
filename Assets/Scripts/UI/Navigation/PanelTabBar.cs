using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Tab bar over the player's panels (BUG-20261218-110846): Inventaire (I), Fabriquer (P), Carnet (K, once
/// the player has the naturalist's notebook), Missions (J), Journal (L), Carte (M). Shown only while one of
/// them is open straight from the game. A click on a tab, or the key of another tab, swaps panels through
/// <see cref="UnifiedUIManager.SwitchTopLevelPanel"/>: the game stays paused, the navigation stack stays
/// [GAME], so Échap or the current panel's key closes it.
/// Placement (user feedback of 2026-12-18): like the tabs of a binder, the bar sits on the top edge of the
/// open panel's frame, centred on it. Every tab's panel uses the shared <see cref="GamePanelFrame"/> (same size, same
/// place): the bar is on its top edge, at the same spot from one tab to the next. Without it, the frame is found from the panel's root RectTransform (a full-screen
/// root, veil or backdrop, is looked through to its largest child); its top includes what sticks out of it
/// (the notebook's bookmarks), a masked area counting as its mask. Recomputed for a short while after each
/// panel change and after a resolution change. When the band above the frame is too thin, the bar goes back
/// to the top of the screen and overlaps the top of the panel.
/// Built by code with its own canvas, above the panels (150) and under the shop (200) / reading page (250).
/// </summary>
public class PanelTabBar : MonoBehaviour
{
    const int SortingOrder = 160;
    const float TabWidth = 148f;
    const float TabHeight = 36f;
    const float TabGap = 6f;
    const float StripPad = 5f;
    const float TopMargin = 8f;
    /// <summary>Between the bar and the frame's top edge, and the least room kept above the bar (reference units).</summary>
    const float FrameGap = 0f;
    const float MinTopRoom = 2f;
    /// <summary>The panels build, fit and lay out over their first frames: the bar follows for that long.</summary>
    const float SettleSeconds = 0.4f;
    /// <summary>A rect this close to the whole screen is a veil or a backdrop, not the panel's frame.</summary>
    const float FullScreenFraction = 0.97f;
    const int MaxFrameDepth = 3;
    const int MaxExtentDepth = 12;
    const float LookupInterval = 1f;

    class Tab
    {
        public string Panel;
        public string Label;
        public KeyCode Key;
        public GameAction Action;   // pad binding (d-pad, Start); None: reached with LB / RB only
        public Func<bool> Available;
        public Action Open;
        public Button Button;
        public bool Shown;
    }

    static PanelTabBar instance;

    Tab[] tabs;
    GameObject root;
    RectTransform strip;
    string styledPanel;
    int styledMask = -1;
    bool styledPad;
    FaunaNotebookUI notebookUI;
    WorldMapUI mapUI;
    float nextLookup;

    // Placement on the panel's frame.
    string placedPanel;
    int placedWidth, placedHeight;
    float settleUntil;
    Camera frameCamera;
    static readonly Vector3[] Corners = new Vector3[4];

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { instance = null; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (instance != null) return;
        var go = new GameObject("PanelTabBar");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<PanelTabBar>();
    }

    void Awake()
    {
        tabs = new[]
        {
            NewTab(UnifiedUIPanelNames.Inventory, "Inventaire", KeyCode.I, GameAction.Inventory,
                () => HasScenePanel(UnifiedUIPanelNames.Inventory),
                () => Navigate(UnifiedUIPanelNames.Inventory)),
            NewTab(UnifiedUIPanelNames.Craft, "Fabriquer", CraftPanel.ToggleKey, GameAction.Craft,
                () => CraftPanel.Instance != null,
                () => CraftPanel.Instance.Open()),
            NewTab(UnifiedUIPanelNames.FaunaNotebook, "Carnet", FaunaNotebookUI.ToggleKey, GameAction.FaunaNotebook,
                () => notebookUI != null && FaunaNotebook.Instance != null && FaunaNotebook.PlayerHasNotebook,
                () => notebookUI.Open()),
            NewTab(UnifiedUIPanelNames.QuestJournal, "Missions", KeyCode.J, GameAction.QuestJournal,
                () => HasScenePanel(UnifiedUIPanelNames.QuestJournal),
                () => Navigate(UnifiedUIPanelNames.QuestJournal)),
            NewTab(UnifiedUIPanelNames.AdventureJournal, "Journal", KeyCode.L, GameAction.AdventureJournal,
                () => HasScenePanel(UnifiedUIPanelNames.AdventureJournal),
                () => Navigate(UnifiedUIPanelNames.AdventureJournal)),
            NewTab(UnifiedUIPanelNames.WorldMap, "Carte", WorldMapUI.ToggleKey, GameAction.Map,
                () => mapUI != null,
                () => mapUI.Open()),
        };
    }

    void OnDestroy()
    {
        if (root != null) Destroy(root);
        if (instance == this) instance = null;
    }

    static Tab NewTab(string panel, string label, KeyCode key, GameAction action, Func<bool> available, Action open) =>
        new Tab { Panel = panel, Label = label, Key = key, Action = action, Available = available, Open = open };

    static bool HasScenePanel(string panel)
    {
        UnifiedUIManager ui = UnifiedUIManager.Current;
        return ui != null && ui.HasPanel(panel);
    }

    static void Navigate(string panel)
    {
        UnifiedUIManager ui = UnifiedUIManager.Current;
        if (ui != null) ui.NavigateTo(panel);
    }

    // LateUpdate: the panels toggle on their own key in Update (and refuse to open over another
    // panel); here, after them, the key of another tab swaps to it.
    void LateUpdate()
    {
        UnifiedUIManager ui = UnifiedUIManager.Current;
        Tab current = ShouldShow(ui) ? Find(ui.CurrentPanelName) : null;
        if (current == null)
        {
            if (root != null && root.activeSelf) root.SetActive(false);
            placedPanel = null;
            return;
        }

        LookupPanels();
        int mask = 0;
        for (int i = 0; i < tabs.Length; i++)
        {
            tabs[i].Shown = tabs[i] == current || SafeAvailable(tabs[i]);
            if (tabs[i].Shown) mask |= 1 << i;
        }

        EnsureBuilt();
        if (!root.activeSelf) root.SetActive(true);
        bool restyled = mask != styledMask || current.Panel != styledPanel || styledPad != GameInput.UsingPad;
        if (restyled) Restyle(current, mask);
        FollowPanel(ui, current, restyled);

        if (UIInputUtils.IsTypingInInputField() || UIInputUtils.IsKeyboardCaptured) return;
        // Pad LB / RB: the previous / next shown tab, in the bar's order (wraps around).
        int step = GameInput.PadDown(GameAction.TabNext) ? 1 : GameInput.PadDown(GameAction.TabPrevious) ? -1 : 0;
        if (step != 0)
        {
            Tab neighbour = Neighbour(current, step);
            if (neighbour != null) SwitchTo(neighbour);
            return;
        }
        foreach (Tab tab in tabs)
        {
            if (tab == current || !tab.Shown || !GameInput.Down(tab.Action, tab.Key)) continue;
            SwitchTo(tab);
            return;
        }
    }

    Tab Neighbour(Tab current, int step)
    {
        int start = Array.IndexOf(tabs, current);
        for (int k = 1; k < tabs.Length; k++)
        {
            Tab t = tabs[((start + step * k) % tabs.Length + tabs.Length) % tabs.Length];
            if (t != current && t.Shown) return t;
        }
        return null;
    }

    static bool ShouldShow(UnifiedUIManager ui)
    {
        if (ui == null || !SceneNames.IsGameActive || !ui.IsTopLevelPanel) return false;
        if (DevConsole.Instance != null && DevConsole.Instance.IsOpen) return false;
        if (ReaderPanel.OwnsEscape || ShopUI.OwnsEscape) return false;   // modal over the panel
        return true;
    }

    Tab Find(string panel)
    {
        foreach (Tab tab in tabs) if (tab.Panel == panel) return tab;
        return null;
    }

    static bool SafeAvailable(Tab tab)
    {
        try { return tab.Available(); }
        catch (Exception e) { Debug.LogWarning($"[UI] Onglet {tab.Label} : {e.Message}"); return false; }
    }

    void LookupPanels()
    {
        if ((notebookUI != null && mapUI != null) || Time.unscaledTime < nextLookup) return;
        nextLookup = Time.unscaledTime + LookupInterval;
        if (notebookUI == null) notebookUI = FindFirstObjectByType<FaunaNotebookUI>();
        if (mapUI == null) mapUI = FindFirstObjectByType<WorldMapUI>();
    }

    void SwitchTo(Tab tab)
    {
        UnifiedUIManager ui = UnifiedUIManager.Current;
        if (ui == null || !ui.IsTopLevelPanel || ui.CurrentPanelName == tab.Panel || !SafeAvailable(tab)) return;
        bool switched = ui.SwitchTopLevelPanel(tab.Open);
        if (!switched && GlobalDebugManager.IsDebugEnabled(DebugSystem.UI))
            Debug.Log($"[UI] Onglet {tab.Label} : le panneau n'a pas pu s'ouvrir");
        styledMask = -1; // restyle on the next frame
    }

    // ===== Placement =====

    /// <summary>On a panel change, a new strip width or a new resolution, the bar follows the frame for <see cref="SettleSeconds"/>.</summary>
    void FollowPanel(UnifiedUIManager ui, Tab current, bool restyled)
    {
        if (restyled || current.Panel != placedPanel || Screen.width != placedWidth || Screen.height != placedHeight)
        {
            placedPanel = current.Panel;
            placedWidth = Screen.width;
            placedHeight = Screen.height;
            settleUntil = Time.unscaledTime + SettleSeconds;
        }
        else if (Time.unscaledTime > settleUntil) return;
        PlaceStrip(ui.GetPanelObject(current.Panel));
    }

    /// <summary>Bottom of the strip on the frame's top edge, centred on the frame; at the screen top when there is no room.</summary>
    void PlaceStrip(GameObject panel)
    {
        Canvas canvas = root.GetComponent<Canvas>();
        float scale = canvas != null && canvas.scaleFactor > 0f ? canvas.scaleFactor : 1f;
        float sw = Screen.width, sh = Screen.height;
        float stripW = strip.sizeDelta.x * scale, stripH = strip.sizeDelta.y * scale;

        float centreX = sw * 0.5f;
        float bottom = sh - TopMargin * scale - stripH;   // fallback: top of the screen, over the panel's top
        if (TryFrameTop(panel, out float top, out float frameCentreX))
        {
            centreX = frameCentreX;
            float onFrame = top + FrameGap * scale;
            if (onFrame + stripH + MinTopRoom * scale <= sh) bottom = onFrame;
        }
        if (stripW < sw) centreX = Mathf.Clamp(centreX, stripW * 0.5f, sw - stripW * 0.5f);
        else centreX = sw * 0.5f;

        strip.anchorMin = strip.anchorMax = Vector2.zero;
        strip.pivot = new Vector2(0.5f, 0f);
        strip.anchoredPosition = new Vector2(centreX / scale, bottom / scale);
    }

    /// <summary>Top edge (screen pixels, what sticks out included) and horizontal centre of the panel's frame.</summary>
    bool TryFrameTop(GameObject panel, out float top, out float centreX)
    {
        top = 0f; centreX = 0f;
        if (panel == null || !panel.activeInHierarchy || !(panel.transform is RectTransform panelRT)) return false;
        Canvas c = panel.GetComponentInParent<Canvas>();
        frameCamera = c != null && c.rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay ? c.rootCanvas.worldCamera : null;

        // The shared frame holds everything (the notebook's bookmarks included): its edge, nothing added.
        RectTransform frame = GamePanelFrame.FindIn(panel);
        bool shared = frame != null;
        if (!shared) frame = FindFrame(panelRT, 0);
        if (frame == null) return false;
        Rect r = ScreenRect(frame);
        top = r.yMax;
        centreX = r.center.x;
        if (!shared && !IsMasked(frame)) ExtendTop(frame, ref top, 0);
        return true;
    }

    /// <summary>The panel's root, or, when it covers the whole screen, its largest active child that does not.</summary>
    RectTransform FindFrame(RectTransform rt, int depth)
    {
        if (!IsFullScreen(ScreenRect(rt))) return rt;
        if (depth >= MaxFrameDepth) return null;

        RectTransform best = null;
        float bestArea = 0f;
        foreach (Transform child in rt)
        {
            if (!child.gameObject.activeInHierarchy || !(child is RectTransform crt) || IsTransient(child)) continue;
            Rect r = ScreenRect(crt);
            if (IsFullScreen(r)) continue;
            float area = r.width * r.height;
            if (area > bestArea) { bestArea = area; best = crt; }
        }
        if (best != null) return best;

        foreach (Transform child in rt)
        {
            if (!child.gameObject.activeInHierarchy || !(child is RectTransform crt)) continue;
            RectTransform inner = FindFrame(crt, depth + 1);
            if (inner != null) return inner;
        }
        return null;
    }

    /// <summary>Raises <paramref name="top"/> to what is drawn above it (bookmarks); a masked area counts as its mask.</summary>
    void ExtendTop(Transform t, ref float top, int depth)
    {
        foreach (Transform child in t)
        {
            if (!child.gameObject.activeInHierarchy || !(child is RectTransform crt) || IsTransient(child)) continue;
            bool masked = IsMasked(child);
            Graphic g = child.GetComponent<Graphic>();
            if (masked || (g != null && g.enabled && g.color.a > 0.01f))
            {
                Rect r = ScreenRect(crt);
                if (r.width > 0f && r.height > 0f && !IsFullScreen(r)) top = Mathf.Max(top, r.yMax);
            }
            if (!masked && depth < MaxExtentDepth) ExtendTop(child, ref top, depth + 1);
        }
    }

    static bool IsMasked(Transform t) => t.GetComponent<RectMask2D>() != null || t.GetComponent<Mask>() != null;

    // A hover tooltip comes and goes: never part of the frame.
    static bool IsTransient(Transform t) => t.GetComponent<ItemTooltip>() != null;

    static bool IsFullScreen(Rect r) =>
        r.width >= Screen.width * FullScreenFraction && r.height >= Screen.height * FullScreenFraction;

    Rect ScreenRect(RectTransform rt)
    {
        rt.GetWorldCorners(Corners);
        Vector2 a = RectTransformUtility.WorldToScreenPoint(frameCamera, Corners[0]);
        Vector2 b = RectTransformUtility.WorldToScreenPoint(frameCamera, Corners[2]);
        return Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
    }

    // ===== Look =====

    void Restyle(Tab current, int mask)
    {
        styledMask = mask;
        styledPanel = current.Panel;
        styledPad = GameInput.UsingPad;
        UITheme theme = UITheme.Current;
        string keyColor = UIThemeApplier.Hex(theme.textMuted);

        int count = 0;
        foreach (Tab tab in tabs) if (tab.Shown) count++;
        float width = count * TabWidth + Mathf.Max(0, count - 1) * TabGap;
        strip.sizeDelta = new Vector2(width + 2f * StripPad, TabHeight + 2f * StripPad);

        float x = -width * 0.5f + TabWidth * 0.5f;
        foreach (Tab tab in tabs)
        {
            tab.Button.gameObject.SetActive(tab.Shown);
            if (!tab.Shown) continue;
            var rt = (RectTransform)tab.Button.transform;
            UIThemeApplier.Place(rt, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(x, 0f), new Vector2(TabWidth, TabHeight));
            x += TabWidth + TabGap;
            bool active = tab == current;
            // Pad: no key on the tab (LB / RB go from tab to tab; the d-pad names would not fit).
            UIThemeApplier.Button(tab.Button, active ? UIButtonKind.Primary : UIButtonKind.Secondary,
                styledPad ? tab.Label : $"{tab.Label}  <color=#{keyColor}><size=85%>{KeyName(tab.Key)}</size></color>");
        }
    }

    static string KeyName(KeyCode key)
    {
        string s = key.ToString();
        return s.Length == 1 ? s : s.Replace("Alpha", "");
    }

    void EnsureBuilt()
    {
        if (root != null) return;
        UITheme theme = UITheme.Current;

        root = new GameObject("PanelTabBarCanvas");
        DontDestroyOnLoad(root);
        var canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = SortingOrder;
        theme.StyleScaler(root.AddComponent<CanvasScaler>());
        root.AddComponent<GraphicRaycaster>();

        // A slim dark strip on the open panel's top edge (PlaceStrip): over the paper notebook it sits
        // above the bookmarks, over the map on the map view, beside the « Carte » title.
        var stripGo = new GameObject("Strip", typeof(RectTransform), typeof(Image));
        stripGo.transform.SetParent(root.transform, false);
        strip = (RectTransform)stripGo.transform;
        UIThemeApplier.Place(strip, Vector2.zero, Vector2.zero, new Vector2(0.5f, 0f),
            Vector2.zero, new Vector2(TabWidth, TabHeight + 2f * StripPad));
        var stripImage = stripGo.GetComponent<Image>();
        theme.StyleCard(stripImage, theme.hudColor);

        foreach (Tab tab in tabs)
        {
            Tab captured = tab;
            tab.Button = theme.CreateButton(strip, tab.Label, UIButtonKind.Secondary);
            tab.Button.gameObject.name = "Tab_" + tab.Panel;
            tab.Button.onClick.AddListener(() =>
            {
                // No lingering selection: Espace / Entrée belong to the panel (the map recentres on Espace).
                if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
                SwitchTo(captured);
            });
            Navigation none = tab.Button.navigation;
            none.mode = Navigation.Mode.None;
            tab.Button.navigation = none;
        }
        root.SetActive(false);
    }
}
