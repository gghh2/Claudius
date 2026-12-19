using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// World map (key M), in the window shared by the player's panels (<see cref="GamePanelFrame"/>). Shows a top-down picture of the terrain
/// (<see cref="WorldMapCapture"/>), the player, the names of the discovered
/// places, the active quests and the NPCs / animals the player currently
/// perceives (<see cref="MapPointCollector"/>). Unexplored land stays under a
/// dark mist (fog of war, <see cref="MapExploration"/>). Mouse wheel zooms toward the
/// cursor, left drag pans, Space recentres on the player.
///
/// Built at runtime with its own Canvas and registered in
/// <see cref="UnifiedUIManager"/> (panel stack, ESC closes, game paused).
/// Added by <see cref="MiniMap"/> at start: nothing to place in the scene.
/// </summary>
[RequireComponent(typeof(WorldMapCapture))]
public class WorldMapUI : MonoBehaviour
{
    public const KeyCode ToggleKey = KeyCode.M;

    /// <summary>Same level as the fauna notebook: above the HUD, below shop, reader and toasts.</summary>
    const int SortingOrder = 150;
    const float MinZoom = 1f;
    const float MaxZoom = 10f;
    const float OpenZoom = 3f;
    const float ZoomStep = 1.15f;
    const float DetailLabelZoom = 4f;   // NPC / animal names appear from this zoom
    const float RefreshInterval = 0.5f;
    const float IconSize = 14f;
    const float LegendWidth = 340f;
    /// <summary>Vertical step of a legend row: the legend, quests and help fit the shared frame's height.</summary>
    const float LegendRowStep = 30f;
    const int MaxQuestRows = 5;
    const float FocusZoom = 4f;
    const float PulseDuration = 2.4f;   // three rings over the focused spot
    const float PulseCycles = 3f;
    const float GaugeWidth = 90f, GaugeHeight = 7f;   // hamlet reputation, under the name

    /// <summary>PlayerPrefs key of the last zoom chosen with the wheel (interface preference, not world state).</summary>
    public const string ZoomPrefsKey = "WorldMapZoom";
    static float rememberedZoom = -1f;   // < 0: not read from PlayerPrefs yet this session
    static bool zoomPrefsDirty;

    /// <summary>Zoom the map reopens with: the last one chosen with the wheel (session, then PlayerPrefs).</summary>
    static float RememberedZoom
    {
        get
        {
            if (rememberedZoom < 0f)
                rememberedZoom = Mathf.Clamp(PlayerPrefs.GetFloat(ZoomPrefsKey, OpenZoom), MinZoom, MaxZoom);
            return rememberedZoom;
        }
        set
        {
            rememberedZoom = Mathf.Clamp(value, MinZoom, MaxZoom);
            PlayerPrefs.SetFloat(ZoomPrefsKey, rememberedZoom);
            zoomPrefsDirty = true;   // flushed to disk when the map closes
        }
    }

    class Entry
    {
        public RectTransform rect;
        public Image icon;
        public TextMeshProUGUI label;
        public ReputationGauge gauge;   // hamlets only (SPEC_reputation)
        public Image areaFill;          // approximate area (EXPLORE by clues), under the icon
        public Image areaRing;
    }

    WorldMapCapture capture;
    GameObject root;
    Canvas canvas;
    RectTransform viewport;
    RectTransform content;
    RawImage terrainImage;
    RawImage forestImage;
    RawImage fogImage;
    RawImage pathImage;
    RawImage waterImage;       // lakes and rivers (MapWaterLayer): the water shader is invisible from above
    RectTransform markerLayer;
    RectTransform playerArrow;
    Image faunaRing;
    TextMeshProUGUI statusText;
    TextMeshProUGUI faunaLegend;
    TextMeshProUGUI npcLegend;
    TextMeshProUGUI questHeader;
    readonly List<Button> questRows = new List<Button>();
    readonly List<Vector3> questRowTargets = new List<Vector3>();
    readonly List<string> questRowIds = new List<string>();
    readonly List<MapMarkerHit> entryHits = new List<MapMarkerHit>();   // parallel to entries
    string hoveredQuestId;

    readonly List<MapPoint> points = new List<MapPoint>();
    readonly List<Entry> entries = new List<Entry>();
    Transform player;
    float zoom = OpenZoom;
    Vector2 baseSize;          // content size at zoom 1 (map fitted in the viewport)
    Vector2 lastViewportSize;
    bool dragging;
    Vector2 lastMouse;
    float nextRefresh;
    bool centerOnPlayerPending;
    Vector3? focusTarget;      // centre on this instead of the player at the next layout
    Vector3 pulseWorld;
    float pulseStart = -100f;
    Image pulseRing;
    TextMeshProUGUI pulseLabel;
    // Other players of a network session (F7 BUG-20261218-205051), built on first need: nothing in solo.
    readonly List<OtherPlayerMark> others = new List<OtherPlayerMark>();
    MapPlayerArrows otherArrows;

    public bool IsOpen => root != null && root.activeSelf;

    void Awake()
    {
        capture = GetComponent<WorldMapCapture>();
    }

    void Start()
    {
        BuildUI();
        root.SetActive(false);
        capture.Captured += OnCaptured;
    }

    void OnDestroy()
    {
        if (capture != null) capture.Captured -= OnCaptured;
        if (root != null) Destroy(root);
    }

    // ===== Input =====

    void Update()
    {
        if (root == null) return;
        if (DevConsole.Instance != null && DevConsole.Instance.IsOpen) return;
        if (UIInputUtils.IsTypingInInputField()) return;

        if (GameInput.Down(GameAction.Map, ToggleKey))
        {
            if (IsOpen) Close();
            else Open();
            return;
        }
        if (!IsOpen)
        {
            // Closed (M, Esc or the UI stack): write the remembered zoom once.
            if (zoomPrefsDirty) { zoomPrefsDirty = false; PlayerPrefs.Save(); }
            return;
        }

        if (GameInput.Down(GameAction.MenuX, KeyCode.Space)) CenterOn(PlayerPosition());
        HandleZoom();
        HandleDrag();
        HandlePad();

        if (Time.unscaledTime >= nextRefresh)
        {
            nextRefresh = Time.unscaledTime + RefreshInterval;
            RefreshPoints();
        }
    }

    void LateUpdate()
    {
        if (!IsOpen) return;
        UpdateLayout();
        PlaceMarkers();
    }

    void HandleZoom()
    {
        float wheel = Input.mouseScrollDelta.y;
        if (Mathf.Abs(wheel) < 0.01f || !MouseInViewport(out Vector2 mouse)) return;
        float newZoom = Mathf.Clamp(zoom * Mathf.Pow(ZoomStep, wheel), MinZoom, MaxZoom);
        if (Mathf.Approximately(newZoom, zoom)) return;
        // Keep the point under the cursor where it is.
        Vector2 local = (mouse - content.anchoredPosition) / zoom;
        zoom = newZoom;
        RememberedZoom = zoom;
        SetOffset(mouse - local * zoom);
    }

    // Pad (GameInput): left stick pans, LT / RT zoom out / in around the centre (X recentres, LB / RB change tab).
    const float PadPanSpeed = 900f;        // content units per second at full tilt
    const float PadZoomStepsPerSecond = 6f;

    void HandlePad()
    {
        Vector2 stick = GameInput.LeftStickShaped();
        if (stick != Vector2.zero) SetOffset(content.anchoredPosition - stick * PadPanSpeed * Time.unscaledDeltaTime);

        float dir = (GameInput.PadHeld(GameAction.PageNext) ? 1f : 0f) - (GameInput.PadHeld(GameAction.PagePrevious) ? 1f : 0f);
        if (dir == 0f) return;
        float newZoom = Mathf.Clamp(zoom * Mathf.Pow(ZoomStep, dir * PadZoomStepsPerSecond * Time.unscaledDeltaTime), MinZoom, MaxZoom);
        if (Mathf.Approximately(newZoom, zoom)) return;
        // The centre of the viewport stays put.
        Vector2 offset = content.anchoredPosition * (newZoom / zoom);
        zoom = newZoom;
        RememberedZoom = zoom;
        SetOffset(offset);
    }

    void HandleDrag()
    {
        if (Input.GetMouseButtonDown(0) && MouseInViewport(out _))
        {
            dragging = true;
            lastMouse = Input.mousePosition;
        }
        if (!Input.GetMouseButton(0)) dragging = false;
        if (!dragging) return;

        Vector2 mouse = Input.mousePosition;
        // Screen pixels to viewport units: the canvas scale times the frame's own fit (overlay canvas: world = pixels).
        float scale = viewport.lossyScale.x > 0f ? viewport.lossyScale.x
            : canvas != null && canvas.scaleFactor > 0f ? canvas.scaleFactor : 1f;
        Vector2 delta = (mouse - lastMouse) / scale;
        lastMouse = mouse;
        if (delta.sqrMagnitude > 0f) SetOffset(content.anchoredPosition + delta);
    }

    bool MouseInViewport(out Vector2 local)
    {
        local = Vector2.zero;
        if (viewport == null) return false;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(viewport, Input.mousePosition, null, out local)) return false;
        return viewport.rect.Contains(local);
    }

    // ===== Open / close =====

    public void Open()
    {
        if (!SceneNames.IsGameActive || root == null) return;
        UnifiedUIManager ui = UnifiedUIManager.Instance;
        if (ui != null && ui.IsShowingPanel) return;

        if (!capture.IsReady && !capture.IsCapturing) capture.RequestCapture();
        terrainImage.texture = capture.Texture;
        forestImage.texture = capture.ForestTexture;
        forestImage.enabled = capture.ForestTexture != null;
        statusText.gameObject.SetActive(!capture.IsReady);

        zoom = RememberedZoom;          // last wheel zoom; the view is recentred on the player
        centerOnPlayerPending = true;
        focusTarget = null;
        pulseStart = -100f;
        dragging = false;
        nextRefresh = 0f;

        if (ui != null)
        {
            ui.RegisterRuntimePanel(UnifiedUIPanelNames.WorldMap, root, SortingOrder);
            ui.NavigateTo(UnifiedUIPanelNames.WorldMap);
        }
        else root.SetActive(true);

        RefreshPoints();
    }

    /// <summary>
    /// Opens the map centred on <paramref name="worldPos"/> with a short pulse
    /// and <paramref name="label"/> next to it. Closes the panel currently shown
    /// (e.g. the quest journal) first: panels only open from the game.
    /// </summary>
    public static bool ShowAndFocus(Vector3 worldPos, string label)
    {
        WorldMapUI map = FindFirstObjectByType<WorldMapUI>();
        if (map == null || map.root == null || !SceneNames.IsGameActive) return false;

        UnifiedUIManager ui = UnifiedUIManager.Instance;
        if (ui != null && ui.CurrentPanelName != UnifiedUIPanelNames.WorldMap)
        {
            for (int guard = 0; guard < 8 && ui.IsShowingPanel; guard++) ui.NavigateBack();
            if (ui.IsShowingPanel) return false;
        }

        if (!map.IsOpen) map.Open();
        if (!map.IsOpen) return false;
        map.Focus(worldPos, label);
        return true;
    }

    /// <summary>Opens the map on an active quest's target (or its giver once done).</summary>
    public static bool ShowQuest(string questId)
    {
        if (!MapPointCollector.TryGetQuestTarget(questId, out Vector3 position, out string label)) return false;
        return ShowAndFocus(position, label);
    }

    void Focus(Vector3 worldPos, string label)
    {
        zoom = Mathf.Max(zoom, FocusZoom);
        focusTarget = worldPos;
        centerOnPlayerPending = true;
        pulseWorld = worldPos;
        pulseStart = Time.unscaledTime;
        pulseLabel.text = label ?? "";
    }

    public void Close()
    {
        if (!IsOpen) return;
        UnifiedUIManager ui = UnifiedUIManager.Instance;
        if (ui != null && ui.CurrentPanelName == UnifiedUIPanelNames.WorldMap) ui.NavigateBack();
        else root.SetActive(false);
    }

    void OnCaptured()
    {
        if (terrainImage != null) terrainImage.texture = capture.Texture;
        if (forestImage != null)
        {
            forestImage.texture = capture.ForestTexture;
            forestImage.enabled = capture.ForestTexture != null;
        }
        if (statusText != null) statusText.gameObject.SetActive(false);
        MapWaterLayer.Invalidate(); // terrain final at capture time: redraw the water from it
        lastViewportSize = Vector2.zero; // bounds may have changed: refit
    }

    // ===== Layout and mapping =====

    void UpdateLayout()
    {
        Vector2 vp = viewport.rect.size;
        if (vp.x <= 1f || vp.y <= 1f) return;
        if (vp != lastViewportSize)
        {
            lastViewportSize = vp;
            Vector3 size = MapBounds().size;
            float fit = Mathf.Min(vp.x / Mathf.Max(1f, size.x), vp.y / Mathf.Max(1f, size.z));
            baseSize = new Vector2(size.x * fit, size.z * fit);
            content.sizeDelta = baseSize;
        }
        content.localScale = new Vector3(zoom, zoom, 1f);

        if (centerOnPlayerPending)
        {
            centerOnPlayerPending = false;
            CenterOn(focusTarget ?? PlayerPosition());
            focusTarget = null;
        }
        else SetOffset(content.anchoredPosition); // re-clamp after a zoom or a resize
    }

    Bounds MapBounds() => capture.IsReady || capture.IsCapturing ? capture.WorldBounds : WorldMapCapture.ComputeWorldBounds();

    /// <summary>World position to content-local position (zoom 1).</summary>
    Vector2 WorldToContent(Vector3 world)
    {
        Bounds b = MapBounds();
        float u = (world.x - b.min.x) / Mathf.Max(1f, b.size.x) - 0.5f;
        float v = (world.z - b.min.z) / Mathf.Max(1f, b.size.z) - 0.5f;
        return new Vector2(u * baseSize.x, v * baseSize.y);
    }

    void CenterOn(Vector3 world)
    {
        SetOffset(-WorldToContent(world) * zoom);
    }

    void SetOffset(Vector2 offset)
    {
        Vector2 vp = viewport.rect.size;
        Vector2 scaled = baseSize * zoom;
        float maxX = Mathf.Max(0f, (scaled.x - vp.x) * 0.5f);
        float maxY = Mathf.Max(0f, (scaled.y - vp.y) * 0.5f);
        content.anchoredPosition = new Vector2(Mathf.Clamp(offset.x, -maxX, maxX), Mathf.Clamp(offset.y, -maxY, maxY));
    }

    Vector3 PlayerPosition()
    {
        if (player == null)
        {
            GameObject p = PlayerRegistry.LocalObject;
            if (p != null) player = p.transform.root;
        }
        return player != null ? player.position : MapBounds().center;
    }

    // ===== Markers =====

    void RefreshPoints()
    {
        points.Clear();
        MapPointCollector.CollectPlaces(points);
        MapPointCollector.CollectLandmarks(points);
        MapPointCollector.CollectNearby(PlayerPosition(), points);
        MapPointCollector.CollectQuests(points); // last: drawn on top
        RefreshLegend();
        fogImage.texture = MapExploration.FogTexture; // rebuilt only if the mask changed
        pathImage.texture = MapPathLayer.Texture;
        pathImage.enabled = pathImage.texture != null;
        waterImage.texture = MapWaterLayer.Texture;
        waterImage.enabled = waterImage.texture != null;
    }

    void PlaceMarkers()
    {
        float inverse = 1f / zoom;
        bool detailLabels = zoom >= DetailLabelZoom;
        GroupFaunaLabels();

        for (int i = 0; i < points.Count; i++)
        {
            MapPoint point = points[i];
            // Only the tracked quest is named on the map; the others on hover (F7 093329).
            bool questPoint = point.kind == MapPointKind.Quest && !string.IsNullOrEmpty(point.questId);
            bool hovered = questPoint && point.questId == hoveredQuestId;
            if (point.kind == MapPointKind.Quest && !point.highlighted && !hovered) point.label = null;
            // Animals of one group are named once (« Lapin ×4 »), on the group's first point.
            if (point.kind == MapPointKind.Fauna) point.label = i < groupedLabels.Count ? groupedLabels[i] : point.label;
            Entry e = EntryAt(i);
            e.rect.gameObject.SetActive(true);
            e.rect.anchoredPosition = WorldToContent(point.position);
            e.rect.localScale = new Vector3(inverse, inverse, 1f);
            entryHits[i].questId = questPoint ? point.questId : null;
            e.icon.raycastTarget = questPoint;

            float size = MapIcons.SizeFor(point.kind, IconSize) * (point.highlighted ? 1.3f : hovered ? 1.2f : 1f);
            e.icon.sprite = MapIcons.SpriteFor(point.kind);
            e.icon.color = MapIcons.ColorFor(point.kind);
            e.icon.rectTransform.sizeDelta = new Vector2(size, size);
            PlaceArea(e, point);

            bool hamletRep = point.kind == MapPointKind.Hamlet && !string.IsNullOrEmpty(point.zoneId);
            // A hamlet with its reputation gauge is always named (SPEC_reputation: gauge visible per hamlet).
            bool showLabel = !string.IsNullOrEmpty(point.label)
                && (point.kind == MapPointKind.Place || point.kind == MapPointKind.Quest
                    || point.kind == MapPointKind.Landmark || hamletRep || detailLabels);
            e.label.gameObject.SetActive(showLabel);
            e.gauge.SetActive(hamletRep && showLabel);
            if (showLabel)
            {
                e.label.text = point.label;
                if (hamletRep)
                {
                    // The traveller's standing there: tier word after the name, gauge under it.
                    float score = HamletReputation.Get(point.zoneId);
                    ReputationTier tier = HamletReputation.TierOf(score);
                    e.label.text = $"{point.label}  <size=80%><color=#{ColorUtility.ToHtmlStringRGB(ReputationGauge.ColorFor(tier))}>{HamletReputation.Label(tier)}</color></size>";
                    e.gauge.Set(score);
                    e.gauge.Root.anchoredPosition = new Vector2(size * 0.5f + 5f, -16f);
                }
                e.label.color = point.kind == MapPointKind.Quest ? UITheme.Current.accentQuest : UITheme.Current.textPrimary;
                e.label.fontStyle = point.kind == MapPointKind.Place ? FontStyles.Bold : FontStyles.Normal;
                e.label.rectTransform.anchoredPosition = new Vector2(size * 0.5f + 4f, 0f);
            }
            labelCandidates[i] = showLabel ? LabelPriority(point, hovered) : -1;
            labelIconSizes[i] = size;
        }
        for (int i = points.Count; i < entries.Count; i++) entries[i].rect.gameObject.SetActive(false);
        HideOverlappingLabels();

        PlaceOtherPlayers(inverse);

        // Player arrow and the animal perception ring, both above / below the markers.
        Vector3 playerPos = PlayerPosition();
        Vector2 playerLocal = WorldToContent(playerPos);
        playerArrow.anchoredPosition = playerLocal;
        playerArrow.localScale = new Vector3(inverse, inverse, 1f);
        if (player != null) playerArrow.localEulerAngles = new Vector3(0f, 0f, MapIcons.HeadingToUiAngle(player.forward));
        playerArrow.SetAsLastSibling();

        Bounds b = MapBounds();
        float diameter = 2f * MapPointCollector.FaunaRadius / Mathf.Max(1f, b.size.x) * baseSize.x;
        faunaRing.rectTransform.anchoredPosition = playerLocal;
        faunaRing.rectTransform.sizeDelta = new Vector2(diameter, diameter);

        UpdatePulse(inverse);
    }

    /// <summary>The approximate circle of a point (EXPLORE by clues): world size, whatever the zoom.</summary>
    /// <summary>The other players (network session): an arrow of their colour along their heading, their name beside it.</summary>
    void PlaceOtherPlayers(float inverse)
    {
        MapOtherPlayers.Collect(others);
        if (otherArrows == null)
        {
            if (others.Count == 0) return;
            otherArrows = new MapPlayerArrows(content, IconSize * 1.6f, true);
        }
        for (int i = 0; i < others.Count; i++)
        {
            OtherPlayerMark o = others[i];
            otherArrows.Show(i, WorldToContent(o.position), MapIcons.HeadingToUiAngle(o.forward), o.color, o.name, inverse, 1f, 1f);
        }
        otherArrows.HideFrom(others.Count);
    }

    void PlaceArea(Entry e, MapPoint point)
    {
        bool show = point.radius > 0f;
        e.areaFill.gameObject.SetActive(show);
        e.areaRing.gameObject.SetActive(show);
        if (!show) return;
        Bounds b = MapBounds();
        // Entries are scaled by 1/zoom: the circle's size is given in viewport units.
        float diameter = 2f * point.radius / Mathf.Max(1f, b.size.x) * baseSize.x * zoom;
        e.areaFill.rectTransform.sizeDelta = new Vector2(diameter, diameter);
        e.areaRing.rectTransform.sizeDelta = new Vector2(diameter, diameter);
        Color c = MapIcons.ColorFor(MapPointKind.Quest);
        e.areaFill.color = new Color(c.r, c.g, c.b, point.highlighted ? 0.16f : 0.09f);
        e.areaRing.color = new Color(c.r, c.g, c.b, point.highlighted ? 0.8f : 0.45f);
    }

    // ===== Label decluttering (BACKLOG « Carte : étiquettes qui se chevauchent ») =====

    /// <summary>Animals of the same species closer than this on screen (canvas units) form one group, named once.</summary>
    const float FaunaGroupPixels = 46f;
    /// <summary>Free space kept between two labels (canvas units).</summary>
    const float LabelGap = 3f;
    const float LabelHeight = 19f;

    readonly List<string> groupedLabels = new List<string>();     // parallel to points (fauna only)
    readonly List<int> labelCandidates = new List<int>();         // parallel to points: priority, -1 = no label
    readonly List<float> labelIconSizes = new List<float>();
    readonly List<int> labelOrder = new List<int>();
    readonly List<Rect> placedLabels = new List<Rect>();
    readonly Dictionary<string, float> labelWidths = new Dictionary<string, float>();

    Vector2 ScreenOf(Vector3 world) => content.anchoredPosition + WorldToContent(world) * zoom;

    /// <summary>
    /// Animals of one species seen close together on screen (a rabbit warren, a raptor pack) share one label
    /// « Lapin ×4 » on the first of them; the others keep their dot. Recomputed each frame: it depends on the zoom.
    /// </summary>
    void GroupFaunaLabels()
    {
        groupedLabels.Clear();
        labelCandidates.Clear();
        labelIconSizes.Clear();
        for (int i = 0; i < points.Count; i++) { groupedLabels.Add(null); labelCandidates.Add(-1); labelIconSizes.Add(IconSize); }

        float groupSqr = FaunaGroupPixels * FaunaGroupPixels;
        for (int i = 0; i < points.Count; i++)
        {
            MapPoint p = points[i];
            if (p.kind != MapPointKind.Fauna || string.IsNullOrEmpty(p.label) || groupedLabels[i] == "") continue;
            Vector2 a = ScreenOf(p.position);
            int count = 1;
            for (int j = i + 1; j < points.Count; j++)
            {
                MapPoint q = points[j];
                if (q.kind != MapPointKind.Fauna || q.label != p.label || groupedLabels[j] == "") continue;
                if ((ScreenOf(q.position) - a).sqrMagnitude > groupSqr) continue;
                groupedLabels[j] = "";   // member of i's group: dot only
                count++;
            }
            groupedLabels[i] = count > 1 ? $"{p.label} ×{count}" : p.label;
        }
    }

    /// <summary>Which label wins when two overlap (lower = kept first).</summary>
    static int LabelPriority(MapPoint point, bool hovered)
    {
        if (point.highlighted || hovered) return 0;
        switch (point.kind)
        {
            case MapPointKind.Quest:    return 1;
            case MapPointKind.Hamlet:   return 2;   // carries the reputation gauge
            case MapPointKind.Place:    return 3;
            case MapPointKind.Landmark: return 4;
            case MapPointKind.Npc:      return 5;
            default:                    return 6;
        }
    }

    /// <summary>
    /// Hides the labels that would cover a label of higher priority (names of two nearby hamlets at low zoom,
    /// a crowd of NPCs): zooming in separates them and they come back. Icons always stay.
    /// </summary>
    void HideOverlappingLabels()
    {
        labelOrder.Clear();
        for (int i = 0; i < points.Count && i < labelCandidates.Count; i++)
            if (labelCandidates[i] >= 0) labelOrder.Add(i);
        labelOrder.Sort((x, y) => labelCandidates[x] != labelCandidates[y] ? labelCandidates[x].CompareTo(labelCandidates[y]) : x.CompareTo(y));

        placedLabels.Clear();
        foreach (int i in labelOrder)
        {
            Entry e = entries[i];
            Vector2 at = ScreenOf(points[i].position);
            bool gauge = e.gauge != null && e.gauge.Root != null && e.gauge.Root.gameObject.activeSelf;
            float left = at.x + labelIconSizes[i] * 0.5f + 4f - LabelGap;
            float width = LabelWidth(e.label) + LabelGap * 2f;
            float top = at.y + LabelHeight * 0.5f + LabelGap;
            float bottom = at.y - (gauge ? LabelHeight * 0.5f + 16f + GaugeHeight : LabelHeight * 0.5f) - LabelGap;
            var rect = new Rect(left, bottom, width, top - bottom);

            bool free = true;
            for (int k = 0; k < placedLabels.Count && free; k++)
                if (placedLabels[k].Overlaps(rect)) free = false;
            if (free) { placedLabels.Add(rect); continue; }
            e.label.gameObject.SetActive(false);
            e.gauge.SetActive(false);
        }
    }

    /// <summary>Preferred width of a label text (cached per text: computed once, not every frame).</summary>
    float LabelWidth(TextMeshProUGUI label)
    {
        string text = label.text ?? "";
        if (labelWidths.TryGetValue(text, out float width)) return width;
        width = label.GetPreferredValues(text).x;
        if (labelWidths.Count > 512) labelWidths.Clear();
        labelWidths[text] = width;
        return width;
    }

    /// <summary>Expanding rings over the spot given to <see cref="ShowAndFocus"/>, then fades out.</summary>
    void UpdatePulse(float inverse)
    {
        float t = (Time.unscaledTime - pulseStart) / PulseDuration;
        bool active = t >= 0f && t < 1f;
        pulseRing.gameObject.SetActive(active);
        pulseLabel.gameObject.SetActive(active && pulseLabel.text.Length > 0);
        if (!active) return;

        Vector2 local = WorldToContent(pulseWorld);
        float phase = Mathf.Repeat(t * PulseCycles, 1f);
        float size = IconSize * Mathf.Lerp(1.5f, 6f, phase);
        Color c = UITheme.Current.accentQuest;
        c.a = (1f - phase) * (1f - t * 0.5f);
        RectTransform ring = pulseRing.rectTransform;
        ring.anchoredPosition = local;
        ring.localScale = new Vector3(inverse, inverse, 1f);
        ring.sizeDelta = new Vector2(size, size);
        pulseRing.color = c;
        ring.SetAsLastSibling();

        RectTransform lrt = pulseLabel.rectTransform;
        lrt.anchoredPosition = local;
        lrt.localScale = new Vector3(inverse, inverse, 1f);
        Color lc = UITheme.Current.accentQuest;
        lc.a = Mathf.Clamp01((1f - t) * 3f);
        pulseLabel.color = lc;
        lrt.SetAsLastSibling();
    }

    Entry EntryAt(int index)
    {
        while (entries.Count <= index)
        {
            var go = new GameObject("MapPoint", typeof(RectTransform));
            go.transform.SetParent(markerLayer, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = Vector2.zero;

            Image areaFill = MapIcons.Create(go.transform, "AreaFill", MapIcons.Circle, Color.white, IconSize);
            areaFill.raycastTarget = false;
            areaFill.gameObject.SetActive(false);
            Image areaRing = MapIcons.Create(go.transform, "AreaRing", MapIcons.Ring, Color.white, IconSize);
            areaRing.raycastTarget = false;
            areaRing.gameObject.SetActive(false);

            Image icon = MapIcons.Create(go.transform, "Icon", MapIcons.Circle, Color.white, IconSize);
            MapMarkerHit hit = icon.gameObject.AddComponent<MapMarkerHit>();
            hit.Clicked = h => TrackQuest(h.questId);
            hit.Hovered = OnMarkerHovered;
            entryHits.Add(hit);

            TextMeshProUGUI label = UITheme.Current.CreateText(go.transform, "Label", UITextRole.Small);
            label.fontSize = 15f;
            label.color = UITheme.Current.textPrimary;
            label.outlineWidth = 0.25f;
            label.outlineColor = new Color32(0, 0, 0, 220);
            label.overflowMode = TextOverflowModes.Overflow;
            RectTransform lrt = label.rectTransform;
            lrt.anchorMin = lrt.anchorMax = new Vector2(0.5f, 0.5f);
            lrt.pivot = new Vector2(0f, 0.5f);
            lrt.sizeDelta = new Vector2(320f, 22f);

            ReputationGauge gauge = ReputationGauge.Create(go.transform, new Vector2(GaugeWidth, GaugeHeight));
            gauge.SetActive(false);

            entries.Add(new Entry { rect = rect, icon = icon, label = label, gauge = gauge, areaFill = areaFill, areaRing = areaRing });
        }
        return entries[index];
    }

    // ===== Legend =====

    void RefreshLegend()
    {
        npcLegend.text = $"PNJ (à moins de {MapPointCollector.NpcRadius:0} m)";
        faunaLegend.text = GameSettings.DebugShowFauna
            ? "Animal (débogage : toute la faune)"
            : $"Animal (à moins de {MapPointCollector.FaunaRadius:0} m, {MapPointCollector.FaunaRadiusSource})";

        questRowTargets.Clear();
        questRowIds.Clear();
        int shown = 0;
        foreach (MapPoint point in points)
        {
            if (point.kind != MapPointKind.Quest || shown >= MaxQuestRows) continue;
            Button row = questRows[shown];
            row.gameObject.SetActive(true);
            row.GetComponentInChildren<TMP_Text>(true).text = point.highlighted ? "> " + point.label : point.label;
            questRowTargets.Add(point.position);
            questRowIds.Add(point.questId);
            // Selected state: the tracked quest's row uses the primary button colour.
            UITheme.Current.StyleButton(row, point.highlighted ? UIButtonKind.Primary : UIButtonKind.Secondary);
            shown++;
        }
        for (int i = shown; i < questRows.Count; i++) questRows[i].gameObject.SetActive(false);
        questHeader.text = shown > 0 ? "Quêtes actives" : "Aucune quête active localisée";
    }

    void OnQuestRowClicked(int index)
    {
        if (index < 0 || index >= questRowTargets.Count) return;
        CenterOn(questRowTargets[index]);
        TrackQuest(questRowIds[index]);
    }

    /// <summary>Makes the quest the tracked one (journal, compass, HUD marker) and redraws the map.</summary>
    void TrackQuest(string questId)
    {
        QuestJournal journal = QuestJournal.Instance;
        if (string.IsNullOrEmpty(questId) || journal == null || journal.IsQuestTracked(questId)) return;
        journal.SetTrackedQuest(questId);
        RefreshPoints();
    }

    void OnMarkerHovered(MapMarkerHit hit, bool entered)
    {
        if (entered) hoveredQuestId = hit.questId;
        else if (hoveredQuestId == hit.questId) hoveredQuestId = null;
    }

    // ===== Construction =====

    void BuildUI()
    {
        UITheme theme = UITheme.Current;

        root = new GameObject("WorldMapPanel");
        canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = SortingOrder;
        theme.StyleScaler(root.AddComponent<CanvasScaler>());
        root.AddComponent<GraphicRaycaster>();

        // Veil over the (paused) world, then the window shared by the player's panels (same size and place
        // as the inventory, the missions, the notebook...): the map, its legend and its help live in it.
        var veil = NewImage("Veil", root.transform, theme.dimmerColor);
        Stretch(veil.rectTransform, Vector2.zero, Vector2.zero);

        var background = NewImage("Background", root.transform, Color.white);
        GamePanelFrame.Apply(background.rectTransform);
        theme.StylePanel(background, UIAccent.Zone);
        RectTransform frame = background.rectTransform;

        TextMeshProUGUI title = theme.CreateText(frame, "Title", UITextRole.Title);
        title.text = "Carte";
        Anchor(title.rectTransform, new Vector2(0f, 1f), new Vector2(32f, -22f), new Vector2(400f, 44f));

        // ---- Map viewport
        var viewportImage = NewImage("Viewport", frame, new Color(0.02f, 0.025f, 0.035f, 1f));
        viewport = viewportImage.rectTransform;
        Stretch(viewport, new Vector2(24f, 24f), new Vector2(-(LegendWidth + 40f), -80f));
        viewport.gameObject.AddComponent<RectMask2D>();

        var contentGo = new GameObject("Content", typeof(RectTransform));
        contentGo.transform.SetParent(viewport, false);
        content = (RectTransform)contentGo.transform;
        content.anchorMin = content.anchorMax = content.pivot = new Vector2(0.5f, 0.5f);

        var terrainGo = new GameObject("Terrain", typeof(RectTransform));
        terrainGo.transform.SetParent(content, false);
        terrainImage = terrainGo.AddComponent<RawImage>();
        terrainImage.raycastTarget = false;
        Stretch(terrainImage.rectTransform, Vector2.zero, Vector2.zero);

        // Forest cover (tree density), over the ground picture.
        var forestGo = new GameObject("Forest", typeof(RectTransform));
        forestGo.transform.SetParent(content, false);
        forestImage = forestGo.AddComponent<RawImage>();
        forestImage.raycastTarget = false;
        forestImage.enabled = false;
        Stretch(forestImage.rectTransform, Vector2.zero, Vector2.zero);

        // Lakes and rivers: same world rectangle as the terrain picture, under the trails.
        var waterGo = new GameObject("Water", typeof(RectTransform));
        waterGo.transform.SetParent(content, false);
        waterImage = waterGo.AddComponent<RawImage>();
        waterImage.raycastTarget = false;
        waterImage.enabled = false;
        Stretch(waterImage.rectTransform, Vector2.zero, Vector2.zero);

        // Trails: same world rectangle as the terrain picture.
        var pathGo = new GameObject("Paths", typeof(RectTransform));
        pathGo.transform.SetParent(content, false);
        pathImage = pathGo.AddComponent<RawImage>();
        pathImage.raycastTarget = false;
        pathImage.enabled = false;
        Stretch(pathImage.rectTransform, Vector2.zero, Vector2.zero);

        // Fog of war: same world rectangle as the terrain picture (union of the terrains).
        var fogGo = new GameObject("FogOfWar", typeof(RectTransform));
        fogGo.transform.SetParent(content, false);
        fogImage = fogGo.AddComponent<RawImage>();
        fogImage.raycastTarget = false;
        Stretch(fogImage.rectTransform, Vector2.zero, Vector2.zero);

        Color ringColor = theme.accentFauna;
        ringColor.a = 0.12f;
        faunaRing = MapIcons.Create(content, "FaunaRange", MapIcons.Circle, ringColor, 10f);

        var layerGo = new GameObject("Markers", typeof(RectTransform));
        layerGo.transform.SetParent(content, false);
        markerLayer = (RectTransform)layerGo.transform;
        Stretch(markerLayer, Vector2.zero, Vector2.zero);

        playerArrow = MapIcons.Create(content, "Player", MapIcons.Arrow, MapIcons.PlayerColor, IconSize * 1.6f).rectTransform;

        pulseRing = MapIcons.Create(content, "FocusPulse", MapIcons.Target, theme.accentQuest, IconSize);
        pulseRing.raycastTarget = false;
        pulseRing.gameObject.SetActive(false);
        pulseLabel = theme.CreateText(content, "FocusLabel", UITextRole.Small);
        pulseLabel.fontSize = 17f;
        pulseLabel.fontStyle = FontStyles.Bold;
        pulseLabel.outlineWidth = 0.25f;
        pulseLabel.outlineColor = new Color32(0, 0, 0, 220);
        pulseLabel.alignment = TextAlignmentOptions.Bottom;
        pulseLabel.overflowMode = TextOverflowModes.Overflow;
        pulseLabel.raycastTarget = false;
        RectTransform plrt = pulseLabel.rectTransform;
        plrt.anchorMin = plrt.anchorMax = new Vector2(0.5f, 0.5f);
        plrt.pivot = new Vector2(0.5f, 0f);
        plrt.sizeDelta = new Vector2(420f, 24f);
        pulseLabel.gameObject.SetActive(false);

        statusText = theme.CreateText(viewport, "Status", UITextRole.Muted);
        statusText.text = "Relevé cartographique en cours...";
        statusText.alignment = TextAlignmentOptions.Center;
        Stretch(statusText.rectTransform, Vector2.zero, Vector2.zero);

        // ---- Legend column
        var legendImage = NewImage("Legend", frame, Color.white);
        theme.StyleCard(legendImage, theme.cardColor, UIAccent.Zone);
        RectTransform legend = legendImage.rectTransform;
        legend.anchorMin = new Vector2(1f, 0f);
        legend.anchorMax = new Vector2(1f, 1f);
        legend.pivot = new Vector2(1f, 0.5f);
        // Full height of the frame (the title only takes the map's side): 652 units for the rows, quests and help.
        legend.offsetMin = new Vector2(-(LegendWidth + 24f), 24f);
        legend.offsetMax = new Vector2(-24f, -24f);

        float y = -18f;
        TextMeshProUGUI legendTitle = theme.CreateText(legend, "LegendTitle", UITextRole.Label);
        legendTitle.text = "Légende";
        Anchor(legendTitle.rectTransform, new Vector2(0f, 1f), new Vector2(20f, y), new Vector2(LegendWidth - 40f, 22f));
        y -= 34f;

        LegendRow(legend, ref y, MapIcons.Arrow, MapIcons.PlayerColor, "Vous");
        LegendRow(legend, ref y, MapIcons.Diamond, MapIcons.ColorFor(MapPointKind.Place), "Lieu découvert");
        LegendRow(legend, ref y, MapIcons.House, MapIcons.ColorFor(MapPointKind.Hamlet), "Hameau");
        ReputationLegendRow(legend, ref y);
        LegendRow(legend, ref y, MapIcons.Cross, MapIcons.ColorFor(MapPointKind.Landmark), "Point d'intérêt");
        LegendRow(legend, ref y, MapIcons.Target, MapIcons.ColorFor(MapPointKind.Quest), "Objectif de quête");
        npcLegend = LegendRow(legend, ref y, MapIcons.Circle, MapIcons.ColorFor(MapPointKind.Npc), "PNJ");
        faunaLegend = LegendRow(legend, ref y, MapIcons.Circle, MapIcons.ColorFor(MapPointKind.Fauna), "Animal");
        faunaLegend.textWrappingMode = TextWrappingModes.Normal;
        faunaLegend.rectTransform.sizeDelta = new Vector2(LegendWidth - 70f, 44f);
        y -= 14f;

        questHeader = theme.CreateText(legend, "QuestHeader", UITextRole.Label);
        Anchor(questHeader.rectTransform, new Vector2(0f, 1f), new Vector2(20f, y), new Vector2(LegendWidth - 40f, 22f));
        y -= 30f;
        for (int i = 0; i < MaxQuestRows; i++)
        {
            Button row = theme.CreateButton(legend, "Quest" + i, UIButtonKind.Secondary);
            Anchor((RectTransform)row.transform, new Vector2(0f, 1f), new Vector2(16f, y), new Vector2(LegendWidth - 32f, 32f));
            TMP_Text label = row.GetComponentInChildren<TMP_Text>(true);
            label.fontSize = theme.smallSize;
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.margin = new Vector4(10f, 0f, 10f, 0f);
            int index = i;
            row.onClick.AddListener(() => OnQuestRowClicked(index));
            row.gameObject.SetActive(false);
            questRows.Add(row);
            y -= 36f;
        }

        TextMeshProUGUI help = theme.CreateText(legend, "Help", UITextRole.Small);
        help.textWrappingMode = TextWrappingModes.Normal;
        help.alignment = TextAlignmentOptions.BottomLeft;
        InputHintText.Bind(help,
            "Zones sombres : inexplorées\nMolette : zoom · Glisser : déplacer\nEspace : recentrer sur vous\nClic sur une quête : la suivre\nM ou Échap : fermer",
            "Zones sombres : inexplorées\nLT / RT : zoom · Stick gauche : déplacer\nX : recentrer sur vous\nStart ou B : fermer");
        RectTransform hrt = help.rectTransform;
        hrt.anchorMin = new Vector2(0f, 0f);
        hrt.anchorMax = new Vector2(1f, 0f);
        hrt.pivot = new Vector2(0.5f, 0f);
        hrt.offsetMin = new Vector2(20f, 18f);
        hrt.offsetMax = new Vector2(-20f, 130f);   // five lines, under the last quest row
    }

    TextMeshProUGUI LegendRow(RectTransform parent, ref float y, Sprite sprite, Color color, string text)
    {
        Image icon = MapIcons.Create(parent, "Icon", sprite, color, 16f);
        Anchor(icon.rectTransform, new Vector2(0f, 1f), new Vector2(28f, y), new Vector2(16f, 16f), new Vector2(0.5f, 0.5f));
        TextMeshProUGUI label = UITheme.Current.CreateText(parent, "Text", UITextRole.Body);
        label.fontSize = UITheme.Current.smallSize + 1f;
        label.text = text;
        Anchor(label.rectTransform, new Vector2(0f, 1f), new Vector2(46f, y), new Vector2(LegendWidth - 70f, 24f), new Vector2(0f, 0.5f));
        y -= LegendRowStep;
        return label;
    }

    /// <summary>A sample gauge (half liked) and what it means.</summary>
    void ReputationLegendRow(RectTransform parent, ref float y)
    {
        ReputationGauge sample = ReputationGauge.Create(parent, new Vector2(24f, GaugeHeight));
        Anchor(sample.Root, new Vector2(0f, 1f), new Vector2(16f, y), new Vector2(24f, GaugeHeight), new Vector2(0f, 0.5f));
        sample.Set(HamletReputation.MaxScore * 0.8f);
        TextMeshProUGUI label = UITheme.Current.CreateText(parent, "Text", UITextRole.Body);
        label.fontSize = UITheme.Current.smallSize + 1f;
        label.text = "Votre réputation au hameau";
        Anchor(label.rectTransform, new Vector2(0f, 1f), new Vector2(46f, y), new Vector2(LegendWidth - 70f, 24f), new Vector2(0f, 0.5f));
        y -= LegendRowStep;
    }

    static Image NewImage(string name, Transform parent, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var img = go.AddComponent<Image>();
        img.color = color;
        return img;
    }

    static void Stretch(RectTransform rt, Vector2 offsetMin, Vector2 offsetMax)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = offsetMin;
        rt.offsetMax = offsetMax;
    }

    static void Anchor(RectTransform rt, Vector2 anchor, Vector2 position, Vector2 size, Vector2? pivot = null)
    {
        rt.anchorMin = rt.anchorMax = anchor;
        rt.pivot = pivot ?? new Vector2(0f, 1f);
        rt.anchoredPosition = position;
        rt.sizeDelta = size;
    }
}
