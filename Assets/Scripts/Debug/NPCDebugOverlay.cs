using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Debug overlay (Tab): above every nearby NPC, its name, role and hamlet, its mood
/// (<see cref="NPCMoodLabel"/>), what it is doing (<see cref="NPCRoutine.DebugActionLabel"/>, with
/// the need that interrupted it), its satiety / hydration / energy bars (survival HUD colours) and
/// the last line of its day log; above each hamlet fire, its food and firewood stores.
///
/// Available in the editor, in development builds, or with the master debug mode on.
/// Cheap: screen-space panels pooled once, the nearest <see cref="MaxNpcPanels"/> NPCs within
/// <see cref="ShowDistance"/> m, the text refreshed 4 times a second (positions every frame).
/// Off: only the key is read. Hidden while a UI panel is open (dialogue, shop, inventory...).
/// </summary>
public class NPCDebugOverlay : MonoBehaviour
{
    public const KeyCode ToggleKey = KeyCode.Tab;

    const int MaxNpcPanels = 12;
    const int MaxHamletPanels = 3;
    const float ShowDistance = 40f;
    const float FadeStartDistance = 30f;
    const float RefreshInterval = 0.25f;
    const float NpcPanelWidth = 210f;
    const float HamletPanelWidth = 200f;
    const float DefaultHeadHeight = 2.3f;   // NPCNameDisplay.nameOffset when there is no label
    const float ScreenLiftPixels = 22f;      // above the name label
    const float HamletLift = 2.6f;           // above the gathering point (m)
    const float SpreadGap = 4f;              // px between spread panels
    const int SpreadRows = 4;
    static readonly int[] SpreadColumns = { 0, 1, -1, 2, -2 };

    static readonly Color FatigueColor = new Color(0.68f, 0.56f, 0.95f);   // SurvivalHUD fatigue gauge
    static readonly Color FirewoodColor = new Color(0.72f, 0.52f, 0.32f);

    static NPCDebugOverlay instance;

    sealed class Panel
    {
        public RectTransform rect;
        public CanvasGroup group;
        public TextMeshProUGUI text;
        public RectTransform[] fills;
        public TextMeshProUGUI[] values;
        public Transform target;
        public Vector3 worldOffset;
        public NPCRoutine routine;
        public NPCHamlet hamlet;
        public float distance;
        public Vector2 screenOffset;   // set by the de-overlap pass (Spread)
    }

    struct Candidate
    {
        public float distance;
        public NPCRoutine routine;
        public NPCHamlet hamlet;
    }

    bool visible;
    Canvas canvas;
    readonly List<Panel> npcPanels = new List<Panel>();
    readonly List<Panel> hamletPanels = new List<Panel>();
    readonly List<Candidate> candidates = new List<Candidate>(64);
    readonly List<Panel> order = new List<Panel>(MaxNpcPanels + MaxHamletPanels);
    readonly List<Rect> placed = new List<Rect>(MaxNpcPanels + MaxHamletPanels);
    readonly StringBuilder sb = new StringBuilder(256);
    float nextRefresh;
    Camera cam;

    /// <summary>The overlay is on screen (speech bubbles step aside).</summary>
    public static bool IsVisible => instance != null && instance.visible;

    /// <summary>The overlay may be shown: editor, development build, or master debug mode.</summary>
    public static bool Allowed =>
        Application.isEditor || Debug.isDebugBuild
        || (GlobalDebugManager.Instance != null && GlobalDebugManager.Instance.masterDebugEnabled);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        instance = null;
        hamletNames.Clear();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (instance != null) return;
        var go = new GameObject("NPCDebugOverlay");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<NPCDebugOverlay>();
    }

    void Update()
    {
        if (Input.GetKeyDown(ToggleKey) && !UIInputUtils.IsTypingInInputField() && Allowed)
            SetVisible(!visible);
        if (!visible) return;
        if (!Allowed) { SetVisible(false); return; }

        // A panel open (dialogue, shop, inventory, map...): the overlay steps aside.
        bool panelOpen = PanelOpen();
        if (canvas != null && canvas.enabled == panelOpen) canvas.enabled = !panelOpen;
        if (panelOpen) return;

        cam = Camera.main;
        if (cam == null) { HideAll(); return; }
        if (Time.unscaledTime >= nextRefresh)
        {
            nextRefresh = Time.unscaledTime + RefreshInterval;
            Refresh();
        }
    }

    static bool PanelOpen() =>
        (UnifiedUIManager.Instance != null && UnifiedUIManager.Instance.IsShowingPanel)
        || (ShopUI.Instance != null && ShopUI.Instance.IsOpen);

    void LateUpdate()
    {
        if (!visible || cam == null || (canvas != null && !canvas.enabled)) return;
        Vector3 camPos = cam.transform.position;
        for (int i = 0; i < hamletPanels.Count; i++) Place(hamletPanels[i], camPos);
        for (int i = 0; i < npcPanels.Count; i++) Place(npcPanels[i], camPos);
    }

    void SetVisible(bool on)
    {
        visible = on;
        if (on && canvas == null) BuildCanvas();
        if (canvas != null) canvas.enabled = on;
        if (!on) HideAll();
        nextRefresh = 0f;
    }

    // ───────────────────────── Refresh (4 Hz) ─────────────────────────

    void Refresh()
    {
        Vector3 camPos = cam.transform.position;

        candidates.Clear();
        IReadOnlyList<NPCHamlet> hamlets = NPCHamlet.All;
        for (int i = 0; hamlets != null && i < hamlets.Count; i++)
        {
            NPCHamlet h = hamlets[i];
            if (h == null) continue;
            float d = Vector3.Distance(camPos, h.GatheringPoint);
            if (d <= ShowDistance) candidates.Add(new Candidate { distance = d, hamlet = h });
        }
        candidates.Sort((a, b) => a.distance.CompareTo(b.distance));
        int used = 0;
        for (; used < candidates.Count && used < MaxHamletPanels; used++)
            FillHamlet(Get(hamletPanels, used, false), candidates[used]);
        Release(hamletPanels, used);

        candidates.Clear();
        IReadOnlyList<NPCRoutine> routines = NPCRoutine.Active;
        for (int i = 0; routines != null && i < routines.Count; i++)
        {
            NPCRoutine r = routines[i];
            if (r == null || !r.isActiveAndEnabled) continue;
            float d = Vector3.Distance(camPos, r.transform.position);
            if (d <= ShowDistance) candidates.Add(new Candidate { distance = d, routine = r });
        }
        candidates.Sort((a, b) => a.distance.CompareTo(b.distance));
        used = 0;
        for (; used < candidates.Count && used < MaxNpcPanels; used++)
            FillNpc(Get(npcPanels, used, true), candidates[used]);
        Release(npcPanels, used);

        // Nearest drawn last (on top); hamlet stores behind the NPCs.
        order.Clear();
        for (int i = 0; i < npcPanels.Count; i++) if (npcPanels[i].target != null) order.Add(npcPanels[i]);
        order.Sort((a, b) => b.distance.CompareTo(a.distance));
        for (int i = 0; i < hamletPanels.Count; i++) if (hamletPanels[i].target != null) hamletPanels[i].rect.SetAsLastSibling();
        for (int i = 0; i < order.Count; i++) order[i].rect.SetAsLastSibling();

        Spread();
    }

    /// <summary>
    /// Panels overlapping on screen (the vigil: the whole hamlet around one fire) are spread:
    /// the nearest keeps its place, each next one takes the first free slot beside or above it.
    /// Done at the text refresh (4 Hz), applied as an offset every frame.
    /// </summary>
    void Spread()
    {
        placed.Clear();
        for (int i = order.Count - 1; i >= 0; i--) SpreadOne(order[i]);   // nearest first
        for (int i = 0; i < hamletPanels.Count; i++) if (hamletPanels[i].target != null) SpreadOne(hamletPanels[i]);
    }

    void SpreadOne(Panel p)
    {
        p.screenOffset = Vector2.zero;
        Vector3 sp = cam.WorldToScreenPoint(p.target.position + p.worldOffset);
        if (sp.z <= 0f) return;
        Vector2 size = p.rect.rect.size;
        float x0 = sp.x - size.x * 0.5f, y0 = sp.y + ScreenLiftPixels;
        for (int row = 0; row <= SpreadRows; row++)
        {
            for (int k = 0; k < SpreadColumns.Length; k++)
            {
                var off = new Vector2(SpreadColumns[k] * (size.x + SpreadGap), row * (size.y + SpreadGap));
                var rect = new Rect(x0 + off.x, y0 + off.y, size.x, size.y);
                if (rect.xMin < 0f || rect.xMax > Screen.width || rect.yMax > Screen.height) continue;
                if (Overlaps(rect)) continue;
                p.screenOffset = off;
                placed.Add(rect);
                return;
            }
        }
        placed.Add(new Rect(x0, y0, size.x, size.y));   // no free slot: stays on its NPC
    }

    bool Overlaps(Rect rect)
    {
        for (int i = 0; i < placed.Count; i++) if (placed[i].Overlaps(rect)) return true;
        return false;
    }

    void FillNpc(Panel p, Candidate c)
    {
        NPCRoutine r = c.routine;
        if (p.routine != r)
        {
            p.routine = r;
            p.target = r.transform;
            NPCNameDisplay label = r.GetComponent<NPCNameDisplay>();
            p.worldOffset = label != null ? label.nameOffset : Vector3.up * DefaultHeadHeight;
        }
        p.distance = c.distance;

        NPC npc = r.DebugNpc;
        NPCNeeds needs = r.GetComponent<NPCNeeds>();
        NPCMood mood = NPCMoodLabel.For(r.gameObject);

        sb.Length = 0;
        sb.Append("<b>").Append(npc != null ? TextFormatter.FormatName(npc.npcName) : r.name).Append("</b>");
        string role = npc != null ? npc.npcRole : null;
        string hamlet = HamletName(r.HomeHamlet);
        if (!string.IsNullOrEmpty(role) || hamlet != null)
        {
            sb.Append("\n<size=85%><color=#B4B4B4>");
            if (!string.IsNullOrEmpty(role)) sb.Append(role);
            if (!string.IsNullOrEmpty(role) && hamlet != null) sb.Append(" · ");
            if (hamlet != null) sb.Append(hamlet);
            sb.Append("</color></size>");
        }
        sb.Append("\n<color=#").Append(ColorUtility.ToHtmlStringRGB(mood.color)).Append('>').Append(mood.label).Append("</color>");
        sb.Append('\n').Append(r.DebugActionLabel());
        AppendReputation(npc != null ? npc.npcName : null);
        if (needs != null && r.DebugNeedDriven && !string.IsNullOrEmpty(needs.LastInterruption))
            sb.Append("\n<size=80%><color=#D9A866>").Append(needs.LastInterruption).Append("</color></size>");
        AppendLastLog(npc != null ? npc.npcName : null);
        p.text.SetText(sb);

        NeedsState s = needs != null ? needs.State : default(NeedsState);
        bool has = needs != null;
        SetBar(p, 0, has ? s.satiety : -1f);
        SetBar(p, 1, has ? s.hydration : -1f);
        SetBar(p, 2, has ? s.energy : -1f);
    }

    /// <summary>« biais -8 · perçu +15 » when the NPC has a personal feeling toward the traveller.</summary>
    void AppendReputation(string npcName)
    {
        float bias = HamletReputation.Bias(npcName);
        if (Mathf.Abs(bias) < 0.5f) return;
        float perceived = HamletReputation.Perceived(npcName);
        sb.Append("\n<size=80%><color=#").Append(ColorUtility.ToHtmlStringRGB(ReputationGauge.ColorFor(HamletReputation.TierOf(perceived))))
          .Append(">biais ").Append(bias.ToString("+0;-0")).Append(" · perçu ").Append(perceived.ToString("+0;-0;0")).Append("</color></size>");
    }

    void AppendLastLog(string npcName)
    {
        NPCDayLog log = NPCDayLogs.Get(npcName);
        if (log == null || log.entries == null || log.entries.Count == 0) return;
        if (log.day != NPCDayLog.DayOf(NPCDayLogs.Now)) return;
        NPCDayLogEntry last = log.entries[log.entries.Count - 1];
        if (last == null || string.IsNullOrEmpty(last.text)) return;
        int minuteOfDay = Mathf.FloorToInt(Mathf.Repeat(last.gameMinute, 1440f));
        sb.Append("\n<size=78%><i><color=#9A9A9A>")
          .Append(minuteOfDay / 60).Append('h').Append((minuteOfDay % 60).ToString("00"))
          .Append(' ').Append(last.text).Append("</color></i></size>");
    }

    void FillHamlet(Panel p, Candidate c)
    {
        NPCHamlet h = c.hamlet;
        if (p.hamlet != h)
        {
            p.hamlet = h;
            p.target = h.transform;
            p.worldOffset = h.GatheringPoint - h.transform.position + Vector3.up * HamletLift;
        }
        p.distance = c.distance;

        HamletStores stores = HamletStores.ForHamlet(h);
        sb.Length = 0;
        sb.Append("<b>").Append(HamletName(h) ?? h.name).Append("</b>");
        sb.Append("\n<size=85%><color=#B4B4B4>Feu ")
          .Append(h.Lit == true ? "allumé" : h.Lit == false ? "éteint" : "?")
          .Append("</color></size>");
        if (stores != null)
        {
            // The traveller's standing there (SPEC_reputation); the market reads the average.
            float score = HamletReputation.Get(stores.ZoneId);
            ReputationTier tier = HamletReputation.TierOf(score);
            sb.Append("\n<size=85%>Rép. <color=#").Append(ColorUtility.ToHtmlStringRGB(ReputationGauge.ColorFor(tier))).Append('>')
              .Append(score.ToString("+0.#;-0.#;0")).Append(' ').Append(HamletReputation.Label(tier)).Append("</color>")
              .Append(HamletReputation.IsMarket(stores.ZoneId) ? " (moyenne)" : "").Append("</size>");
        }
        p.text.SetText(sb);

        SetStoreBar(p, 0, stores, HamletResource.Food);
        SetStoreBar(p, 1, stores, HamletResource.Firewood);
    }

    /// <summary>Hamlet display names, cached: HamletLabel.Of scans the scene's zones.</summary>
    static readonly Dictionary<NPCHamlet, string> hamletNames = new Dictionary<NPCHamlet, string>();

    static string HamletName(NPCHamlet h)
    {
        if (h == null) return null;
        if (hamletNames.TryGetValue(h, out string cached)) return cached;
        string name = ResolveHamletName(h);
        hamletNames[h] = name;
        return name;
    }

    static string ResolveHamletName(NPCHamlet h)
    {
        string zone = HamletStores.KeyOf(h);
        string label = zone != null ? HamletLabel.Of(zone) : null;
        if (!string.IsNullOrEmpty(label)) return label;
        return !string.IsNullOrEmpty(h.ZoneId) ? TextFormatter.FormatName(h.ZoneId) : h.name;
    }

    static void SetBar(Panel p, int i, float value0to100)
    {
        bool known = value0to100 >= 0f;
        p.fills[i].anchorMax = new Vector2(known ? Mathf.Clamp01(value0to100 / 100f) : 0f, 1f);
        p.values[i].SetText(known ? Mathf.RoundToInt(value0to100).ToString() : "-");
    }

    static void SetStoreBar(Panel p, int i, HamletStores stores, HamletResource res)
    {
        if (stores == null || stores.Capacity(res) <= 0)
        {
            p.fills[i].anchorMax = new Vector2(0f, 1f);
            p.values[i].SetText("-");
            return;
        }
        p.fills[i].anchorMax = new Vector2(stores.Level01(res), 1f);
        p.values[i].SetText(HamletStores.Label(res) + " " + stores.Amount(res) + "/" + stores.Capacity(res));
    }

    // ───────────────────────── Placement (every frame) ─────────────────────────

    void Place(Panel p, Vector3 camPos)
    {
        if (p.target == null) { if (p.group.alpha > 0f) p.group.alpha = 0f; return; }
        Vector3 world = p.target.position + p.worldOffset;
        Vector3 sp = cam.WorldToScreenPoint(world);
        float d = Vector3.Distance(camPos, world);
        if (sp.z <= 0f || d > ShowDistance) { p.group.alpha = 0f; return; }
        p.rect.position = new Vector3(sp.x + p.screenOffset.x, sp.y + ScreenLiftPixels + p.screenOffset.y, 0f);
        p.group.alpha = 1f - Mathf.InverseLerp(FadeStartDistance, ShowDistance, d);
    }

    // ───────────────────────── Pool ─────────────────────────

    Panel Get(List<Panel> pool, int index, bool npc)
    {
        while (pool.Count <= index) pool.Add(npc ? BuildNpcPanel() : BuildHamletPanel());
        Panel p = pool[index];
        if (!p.rect.gameObject.activeSelf) p.rect.gameObject.SetActive(true);
        return p;
    }

    static void Release(List<Panel> pool, int from)
    {
        for (int i = from; i < pool.Count; i++)
        {
            Panel p = pool[i];
            p.target = null;
            p.routine = null;
            p.hamlet = null;
            p.screenOffset = Vector2.zero;
            if (p.rect.gameObject.activeSelf) p.rect.gameObject.SetActive(false);
        }
    }

    void HideAll()
    {
        Release(npcPanels, 0);
        Release(hamletPanels, 0);
    }

    // ───────────────────────── Building ─────────────────────────

    void BuildCanvas()
    {
        var go = new GameObject("NPCDebugCanvas", typeof(RectTransform));
        go.transform.SetParent(transform, false);
        canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 85;   // under the survival HUD (90)
    }

    Panel BuildNpcPanel()
    {
        UITheme theme = UITheme.Current;
        Color hunger = theme != null ? theme.accentQuest : new Color(0.95f, 0.78f, 0.35f);
        Color thirst = theme != null ? theme.accentInfo : new Color(0.45f, 0.72f, 0.95f);
        return BuildPanel("NPCDebugPanel", NpcPanelWidth, new[] { hunger, thirst, FatigueColor }, 28f);
    }

    Panel BuildHamletPanel()
    {
        UITheme theme = UITheme.Current;
        Color food = theme != null ? theme.accentQuest : new Color(0.95f, 0.78f, 0.35f);
        return BuildPanel("HamletDebugPanel", HamletPanelWidth, new[] { food, FirewoodColor }, 78f);
    }

    Panel BuildPanel(string name, float width, Color[] barColors, float valueWidth)
    {
        UITheme theme = UITheme.Current;
        TMP_FontAsset font = theme != null ? theme.font : null;

        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(canvas.transform, false);
        var p = new Panel { rect = (RectTransform)go.transform };
        p.rect.anchorMin = p.rect.anchorMax = Vector2.zero;
        p.rect.pivot = new Vector2(0.5f, 0f);
        p.rect.sizeDelta = new Vector2(width, 60f);

        Image bg = go.AddComponent<Image>();
        bg.color = new Color(0f, 0f, 0f, 0.6f);
        bg.raycastTarget = false;
        p.group = go.AddComponent<CanvasGroup>();
        p.group.blocksRaycasts = false;
        p.group.interactable = false;

        var layout = go.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(7, 7, 5, 6);
        layout.spacing = 3f;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        var fitter = go.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        p.text = NewText(go.transform, "Text", font, 13f, TextAlignmentOptions.TopLeft);
        p.text.textWrappingMode = TextWrappingModes.Normal;

        p.fills = new RectTransform[barColors.Length];
        p.values = new TextMeshProUGUI[barColors.Length];
        for (int i = 0; i < barColors.Length; i++)
            BuildBar(go.transform, font, barColors[i], valueWidth, out p.fills[i], out p.values[i]);

        go.SetActive(false);
        return p;
    }

    static void BuildBar(Transform parent, TMP_FontAsset font, Color color, float valueWidth, out RectTransform fill, out TextMeshProUGUI value)
    {
        var row = new GameObject("Bar", typeof(RectTransform));
        row.transform.SetParent(parent, false);
        var rowLayout = row.AddComponent<HorizontalLayoutGroup>();
        rowLayout.spacing = 5f;
        rowLayout.childAlignment = TextAnchor.MiddleLeft;
        rowLayout.childControlWidth = true;
        rowLayout.childControlHeight = true;
        rowLayout.childForceExpandWidth = false;
        rowLayout.childForceExpandHeight = false;
        var rowElement = row.AddComponent<LayoutElement>();
        rowElement.preferredHeight = 11f;

        var track = new GameObject("Track", typeof(RectTransform));
        track.transform.SetParent(row.transform, false);
        Image trackImage = track.AddComponent<Image>();
        trackImage.color = new Color(1f, 1f, 1f, 0.12f);
        trackImage.raycastTarget = false;
        var trackElement = track.AddComponent<LayoutElement>();
        trackElement.flexibleWidth = 1f;
        trackElement.preferredHeight = 6f;

        var fillGo = new GameObject("Fill", typeof(RectTransform));
        fillGo.transform.SetParent(track.transform, false);
        Image fillImage = fillGo.AddComponent<Image>();
        fillImage.color = color;
        fillImage.raycastTarget = false;
        fill = (RectTransform)fillGo.transform;
        fill.anchorMin = Vector2.zero;
        fill.anchorMax = new Vector2(0f, 1f);
        fill.offsetMin = fill.offsetMax = Vector2.zero;

        value = NewText(row.transform, "Value", font, 10f, TextAlignmentOptions.MidlineRight);
        value.textWrappingMode = TextWrappingModes.NoWrap;
        var valueElement = value.gameObject.AddComponent<LayoutElement>();
        valueElement.preferredWidth = valueWidth;
        valueElement.minWidth = valueWidth;
    }

    static TextMeshProUGUI NewText(Transform parent, string name, TMP_FontAsset font, float size, TextAlignmentOptions alignment)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var t = go.AddComponent<TextMeshProUGUI>();
        if (font != null) t.font = font;
        t.fontSize = size;
        t.alignment = alignment;
        t.richText = true;
        t.raycastTarget = false;
        t.color = new Color(0.94f, 0.94f, 0.94f);
        return t;
    }
}
