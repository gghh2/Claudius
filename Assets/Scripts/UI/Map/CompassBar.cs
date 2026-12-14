using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Thin compass bar at the top centre of the screen: cardinal letters
/// (N / E / S / O), intercardinals, degree ticks, the active quests (the
/// tracked one bright, with its distance, and pinned to the bar's edge with an
/// arrow when it is behind the player) and, as faint icons, the discovered
/// places and hamlets within <see cref="NearbyRadius"/>.
///
/// North is world +Z, east +X (same convention as the maps). The heading is the
/// camera's, so the bar follows where the player looks. Points come from
/// <see cref="MapPointCollector"/>, so the bar, the mini-map and the world map
/// agree. Hidden behind menus and dialogues, and when the option
/// « Boussole » is off. Added by <see cref="MiniMap"/> at start.
/// </summary>
public class CompassBar : MonoBehaviour
{
    /// <summary>Places and hamlets show up on the bar within this distance (m).</summary>
    public const float NearbyRadius = 150f;

    /// <summary>Below the HUD panels (150) and the floating quest markers (100).</summary>
    const int SortingOrder = 90;
    const float Width = 600f;
    const float Height = 28f;
    const float TopMargin = 10f;
    const float VisibleSpan = 150f;          // degrees across the bar
    const float PixelsPerDegree = Width / VisibleSpan;
    const float EdgeFadePx = 48f;
    const float RefreshInterval = 0.5f;
    const float MarkerRowY = -(TopMargin + Height + 10f);

    class Marker
    {
        public RectTransform rect;
        public Image icon;
        public TextMeshProUGUI distance;
    }

    struct Tick
    {
        public float angle;
        public RectTransform rect;
    }

    GameObject root;
    RectTransform frame;
    RectTransform markerLayer;
    readonly List<Tick> ticks = new List<Tick>();
    readonly List<Marker> markers = new List<Marker>();
    readonly List<MapPoint> points = new List<MapPoint>();
    readonly List<MapPoint> scratch = new List<MapPoint>();
    Transform player;
    float nextRefresh;

    void Start()
    {
        BuildUI();
    }

    void OnDestroy()
    {
        if (root != null) Destroy(root);
    }

    void LateUpdate()
    {
        if (root == null) return;
        bool show = GameSettings.ShowCompass
            && SceneNames.IsGameActive
            && !UnifiedUIManager.HudShouldHide(keepDuringDialogue: false)
            && Camera.main != null;
        if (root.activeSelf != show) root.SetActive(show);
        if (!show) return;

        Vector3 origin = PlayerPosition();
        if (Time.unscaledTime >= nextRefresh)
        {
            nextRefresh = Time.unscaledTime + RefreshInterval;
            RefreshPoints(origin);
        }

        float heading = Heading();
        UpdateTicks(heading);
        UpdateMarkers(heading, origin);
    }

    // ===== Data =====

    void RefreshPoints(Vector3 origin)
    {
        points.Clear();

        scratch.Clear();
        MapPointCollector.CollectPlaces(scratch);
        MapPointCollector.CollectLandmarks(scratch);
        float sqr = NearbyRadius * NearbyRadius;
        foreach (MapPoint p in scratch)
            if (FlatSqrDistance(p.position, origin) <= sqr) points.Add(p);

        MapPointCollector.CollectQuests(points); // last: drawn on top
    }

    Vector3 PlayerPosition()
    {
        if (player == null)
        {
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            if (p != null) player = p.transform.root;
        }
        if (player != null) return player.position;
        Camera cam = Camera.main;
        return cam != null ? cam.transform.position : Vector3.zero;
    }

    /// <summary>Where the camera looks, in degrees (0 = north / +Z, 90 = east / +X).</summary>
    float Heading()
    {
        Transform source = Camera.main != null ? Camera.main.transform : player;
        if (source == null) return 0f;
        Vector3 f = source.forward;
        if (f.x * f.x + f.z * f.z < 1e-6f) f = source.up; // looking straight down / up
        return Bearing(f.x, f.z);
    }

    static float Bearing(float dx, float dz) => Mathf.Repeat(Mathf.Atan2(dx, dz) * Mathf.Rad2Deg, 360f);

    // ===== Per frame =====

    void UpdateTicks(float heading)
    {
        float half = Width * 0.5f;
        for (int i = 0; i < ticks.Count; i++)
        {
            Tick t = ticks[i];
            float x = Mathf.DeltaAngle(heading, t.angle) * PixelsPerDegree;
            bool visible = Mathf.Abs(x) <= half + 20f;
            if (t.rect.gameObject.activeSelf != visible) t.rect.gameObject.SetActive(visible);
            if (!visible) continue;
            Vector2 pos = t.rect.anchoredPosition;
            pos.x = x;
            t.rect.anchoredPosition = pos;
        }
    }

    void UpdateMarkers(float heading, Vector3 origin)
    {
        UITheme theme = UITheme.Current;
        float half = Width * 0.5f;
        int used = 0;

        for (int i = 0; i < points.Count; i++)
        {
            MapPoint p = points[i];
            bool quest = p.kind == MapPointKind.Quest;
            bool tracked = quest && p.highlighted;
            Vector3 d = p.position - origin;
            float delta = Mathf.DeltaAngle(heading, Bearing(d.x, d.z));
            float x = delta * PixelsPerDegree;
            bool outside = Mathf.Abs(x) > half - 8f;
            if (outside && !tracked) continue; // only the tracked quest is pinned to the edge

            Marker m = MarkerAt(used++);
            m.rect.gameObject.SetActive(true);

            float alpha;
            Sprite sprite;
            float size;
            Color color;
            if (outside)
            {
                // Behind or far to the side: arrow at the edge, pointing the way to turn.
                x = Mathf.Sign(delta) * (half - 8f);
                sprite = MapIcons.Arrow;
                size = 16f;
                color = theme.accentQuest;
                alpha = 1f;
                m.icon.rectTransform.localEulerAngles = new Vector3(0f, 0f, delta > 0f ? -90f : 90f);
            }
            else
            {
                sprite = MapIcons.SpriteFor(p.kind);
                size = tracked ? 18f : quest ? 13f : 11f;
                color = MapIcons.ColorFor(p.kind);
                alpha = tracked ? 1f : quest ? 0.7f : 0.5f;
                alpha *= EdgeFade(x, half);
                m.icon.rectTransform.localEulerAngles = Vector3.zero;
            }

            m.rect.anchoredPosition = new Vector2(x, MarkerRowY);
            m.icon.sprite = sprite;
            color.a = alpha;
            m.icon.color = color;
            m.icon.rectTransform.sizeDelta = new Vector2(size, size);

            m.distance.gameObject.SetActive(tracked);
            if (tracked)
            {
                m.distance.text = FormatDistance(Mathf.Sqrt(d.x * d.x + d.z * d.z));
                Color dc = theme.accentQuest;
                dc.a = outside ? 1f : Mathf.Max(0.6f, alpha);
                m.distance.color = dc;
                m.rect.SetAsLastSibling();
            }
        }
        for (int i = used; i < markers.Count; i++) markers[i].rect.gameObject.SetActive(false);
    }

    static float EdgeFade(float x, float half)
    {
        float fromEdge = half - Mathf.Abs(x);
        return Mathf.Clamp01(fromEdge / EdgeFadePx);
    }

    static string FormatDistance(float meters)
    {
        if (meters < 1000f) return Mathf.RoundToInt(meters) + " m";
        return (meters / 1000f).ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("fr-FR")) + " km";
    }

    static float FlatSqrDistance(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x, dz = a.z - b.z;
        return dx * dx + dz * dz;
    }

    Marker MarkerAt(int index)
    {
        while (markers.Count <= index)
        {
            var go = new GameObject("CompassMarker", typeof(RectTransform));
            go.transform.SetParent(markerLayer, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 1f);
            rect.sizeDelta = Vector2.zero;

            Image icon = MapIcons.Create(go.transform, "Icon", MapIcons.Circle, Color.white, 12f);
            icon.raycastTarget = false;

            TextMeshProUGUI dist = UITheme.Current.CreateText(go.transform, "Distance", UITextRole.Small);
            dist.fontSize = 13f;
            dist.fontStyle = FontStyles.Bold;
            dist.alignment = TextAlignmentOptions.Top;
            dist.outlineWidth = 0.25f;
            dist.outlineColor = new Color32(0, 0, 0, 220);
            dist.overflowMode = TextOverflowModes.Overflow;
            dist.raycastTarget = false;
            RectTransform drt = dist.rectTransform;
            drt.anchorMin = drt.anchorMax = new Vector2(0.5f, 0.5f);
            drt.pivot = new Vector2(0.5f, 1f);
            drt.anchoredPosition = new Vector2(0f, -11f);
            drt.sizeDelta = new Vector2(90f, 18f);

            markers.Add(new Marker { rect = rect, icon = icon, distance = dist });
        }
        return markers[index];
    }

    // ===== Construction =====

    void BuildUI()
    {
        UITheme theme = UITheme.Current;

        root = new GameObject("CompassBar");
        var canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = SortingOrder;
        theme.StyleScaler(root.AddComponent<CanvasScaler>());

        // Frame: dark translucent band with faint rules, like the other HUD pieces.
        var frameGo = new GameObject("Frame", typeof(RectTransform), typeof(Image));
        frameGo.transform.SetParent(root.transform, false);
        frame = (RectTransform)frameGo.transform;
        frame.anchorMin = frame.anchorMax = frame.pivot = new Vector2(0.5f, 1f);
        frame.anchoredPosition = new Vector2(0f, -TopMargin);
        frame.sizeDelta = new Vector2(Width, Height);
        var bg = frameGo.GetComponent<Image>();
        bg.color = theme.hudColor;
        bg.raycastTarget = false;

        Color rule = theme.textMuted;
        rule.a = 0.3f;
        Rule(frame, "RuleTop", rule, 1f);
        Rule(frame, "RuleBottom", rule, 0f);

        var stripGo = new GameObject("Strip", typeof(RectTransform), typeof(RectMask2D));
        stripGo.transform.SetParent(frame, false);
        var strip = (RectTransform)stripGo.transform;
        strip.anchorMin = Vector2.zero;
        strip.anchorMax = Vector2.one;
        strip.offsetMin = strip.offsetMax = Vector2.zero;
        stripGo.GetComponent<RectMask2D>().softness = new Vector2Int((int)EdgeFadePx, 0);

        // Ticks every 5 degrees, labels every 15: cardinals, intercardinals, then degrees.
        Color tickColor = theme.textMuted;
        tickColor.a = 0.65f;
        for (int a = 0; a < 360; a += 5)
        {
            bool labelled = a % 15 == 0;
            float h = a % 45 == 0 ? 7f : labelled ? 5f : 3f;
            var tick = new GameObject("Tick" + a, typeof(RectTransform), typeof(Image));
            tick.transform.SetParent(strip, false);
            var trt = (RectTransform)tick.transform;
            trt.anchorMin = trt.anchorMax = new Vector2(0.5f, 0f);
            trt.pivot = new Vector2(0.5f, 0f);
            trt.anchoredPosition = new Vector2(0f, 1f);
            trt.sizeDelta = new Vector2(a % 45 == 0 ? 2f : 1f, h);
            var timg = tick.GetComponent<Image>();
            timg.color = tickColor;
            timg.raycastTarget = false;
            ticks.Add(new Tick { angle = a, rect = trt });

            if (!labelled) continue;
            TextMeshProUGUI label = theme.CreateText(strip, "Label" + a, UITextRole.Small);
            label.raycastTarget = false;
            label.alignment = TextAlignmentOptions.Center;
            label.overflowMode = TextOverflowModes.Overflow;
            string cardinal = CardinalFor(a);
            if (a % 90 == 0)
            {
                label.text = cardinal;
                label.fontSize = 17f;
                label.fontStyle = FontStyles.Bold;
                label.color = a == 0 ? theme.accentWarning : theme.textPrimary;
            }
            else if (cardinal != null)
            {
                label.text = cardinal;
                label.fontSize = 12f;
                label.color = theme.textPrimary;
            }
            else
            {
                label.text = a.ToString();
                label.fontSize = 10f;
                label.color = theme.textMuted;
            }
            RectTransform lrt = label.rectTransform;
            lrt.anchorMin = lrt.anchorMax = new Vector2(0.5f, 0.5f);
            lrt.pivot = new Vector2(0.5f, 0.5f);
            lrt.anchoredPosition = new Vector2(0f, 3f);
            lrt.sizeDelta = new Vector2(40f, 20f);
            ticks.Add(new Tick { angle = a, rect = lrt });
        }

        // Centre notch: where the camera looks.
        var notch = new GameObject("Notch", typeof(RectTransform), typeof(Image));
        notch.transform.SetParent(frame, false);
        var nrt = (RectTransform)notch.transform;
        nrt.anchorMin = nrt.anchorMax = new Vector2(0.5f, 0f);
        nrt.pivot = new Vector2(0.5f, 0f);
        nrt.anchoredPosition = Vector2.zero;
        nrt.sizeDelta = new Vector2(2f, Height);
        var nimg = notch.GetComponent<Image>();
        Color notchColor = theme.accentCredits;
        notchColor.a = 0.85f;
        nimg.color = notchColor;
        nimg.raycastTarget = false;

        // Markers under the band (not masked: the tracked quest pins to the edge).
        var layerGo = new GameObject("Markers", typeof(RectTransform));
        layerGo.transform.SetParent(root.transform, false);
        markerLayer = (RectTransform)layerGo.transform;
        markerLayer.anchorMin = Vector2.zero;
        markerLayer.anchorMax = Vector2.one;
        markerLayer.offsetMin = markerLayer.offsetMax = Vector2.zero;

        root.SetActive(false);
    }

    static string CardinalFor(int angle)
    {
        switch (angle)
        {
            case 0: return "N";
            case 45: return "NE";
            case 90: return "E";
            case 135: return "SE";
            case 180: return "S";
            case 225: return "SO";
            case 270: return "O";
            case 315: return "NO";
            default: return null;
        }
    }

    static void Rule(RectTransform parent, string name, Color color, float anchorY)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = new Vector2(0f, anchorY);
        rt.anchorMax = new Vector2(1f, anchorY);
        rt.pivot = new Vector2(0.5f, anchorY);
        rt.anchoredPosition = Vector2.zero;
        rt.sizeDelta = new Vector2(0f, 1f);
        var img = go.GetComponent<Image>();
        img.color = color;
        img.raycastTarget = false;
    }
}
