using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Mini-carte top-down. Crée une caméra orthographique secondaire qui suit
/// le joueur par le dessus, rendue dans une RenderTexture affichée en
/// haut-droite de l'écran. Le Nord est en haut de la map (caméra non tournée).
///
/// Repères (mêmes icônes que la grande carte, voir <see cref="MapIcons"/>) :
/// flèche = joueur, losange = lieu découvert, cible = objectif de quête,
/// point bleu = PNJ, point vert = animal perçu. Seuls les objectifs de quête
/// hors champ restent collés au bord, sous forme de flèche vers leur direction.
/// Les zones inexplorées sont voilées (brouillard de guerre, <see cref="MapExploration"/>).
/// Ajoute aussi la grande carte (<see cref="WorldMapUI"/>, touche M) et le suivi
/// d'exploration (<see cref="MapExplorationTracker"/>).
/// </summary>
public class MiniMap : MonoBehaviour
{
    public static MiniMap Instance { get; private set; }

    [Tooltip("Optionnel — Transform suivi. Si null, le joueur (tag Player) est trouvé.")]
    public Transform target;

    [Tooltip("Taille orthographique de base (utilisée si syncWithPlayerCamera = false).")]
    public float orthoSize = 25f;

    [Tooltip("Si vrai, l'orthoSize de la mini-map suit celle de la caméra joueur " +
        "(multipliée par zoomMultiplier). Permet d'avoir une mini-map qui dézoome " +
        "naturellement quand on dézoome avec la molette.")]
    public bool syncWithPlayerCamera = true;
    [Tooltip("Multiplicateur appliqué à l'orthoSize de la caméra joueur.")]
    public float zoomMultiplier = 4f;

    [Tooltip("Hauteur au-dessus du target.")]
    public float height = 50f;

    [Tooltip("Layers visibles dans la mini-map (par défaut tout).")]
    public LayerMask renderMask = ~0;

    [Header("HUD")]
    [Tooltip("Taille du widget mini-map en pixels.")]
    public Vector2 hudSize = new Vector2(180f, 180f);
    [Tooltip("Marge depuis le coin haut-droit.")]
    public Vector2 hudOffset = new Vector2(-15f, -15f);

    const float IconSize = 9f;
    const float EdgeMargin = 7f;
    const float RefreshInterval = 0.25f;
    const float OtherPlayerSize = 14f;

    Camera mapCam;
    RenderTexture rt;

    // Repères posés par d'autres scripts (DiscoveredPlaceMarker...) : dessinés comme des lieux.
    readonly Dictionary<string, Vector3> customMarkers = new Dictionary<string, Vector3>();

    // Points affichés (rafraîchis RefreshInterval) et leurs vues (pool).
    readonly List<MapPoint> points = new List<MapPoint>();
    readonly List<Image> icons = new List<Image>();
    float nextRefresh;

    RectTransform markerLayer;
    RectTransform playerArrow;
    RawImage hudImage;
    CanvasGroup hudGroup; // hidden under full-screen panels (journal, inventory, options...)
    RawImage fogImage;
    RawImage pathImage;
    RawImage waterImage; // lakes and rivers (MapWaterLayer): the water shader is invisible from above

    // Other players of a network session (F7 BUG-20261218-205051), built on first need: nothing in solo.
    readonly List<OtherPlayerMark> others = new List<OtherPlayerMark>();
    MapPlayerArrows otherArrows;

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (rt != null) { rt.Release(); Destroy(rt); }
    }

    void Start()
    {
        if (target == null)
        {
            var p = PlayerRegistry.LocalObject;
            if (p != null) target = p.transform;
        }

        BuildMapCamera();
        BuildHud();

        // Grande carte (touche M), construite au runtime : rien à placer en scène.
        if (FindFirstObjectByType<WorldMapUI>() == null) gameObject.AddComponent<WorldMapUI>();
        if (FindFirstObjectByType<MapExplorationTracker>() == null) gameObject.AddComponent<MapExplorationTracker>();
        if (FindFirstObjectByType<CompassBar>() == null) gameObject.AddComponent<CompassBar>();
    }

    void Update()
    {
        // Steps aside while a full-screen panel is open; kept during the dialogue
        // (bottom of the screen, no overlap).
        if (hudGroup != null) hudGroup.alpha = UnifiedUIManager.HudShouldHide(keepDuringDialogue: true) ? 0f : 1f;

        if (target == null)
        {
            var p = PlayerRegistry.LocalObject;
            if (p != null) target = p.transform;
            else return;
        }

        if (mapCam != null)
        {
            // Suit le joueur en X/Z, fixe en Y (vue dessus).
            mapCam.transform.position = new Vector3(target.position.x, target.position.y + height, target.position.z);
            mapCam.transform.rotation = Quaternion.Euler(90f, 0f, 0f); // Nord = +Z = haut de l'image.

            // Synchronise le zoom avec la caméra joueur si demandé.
            if (syncWithPlayerCamera && Camera.main != null && Camera.main.orthographic)
            {
                mapCam.orthographicSize = Mathf.Max(5f, Camera.main.orthographicSize * zoomMultiplier);
            }
            else
            {
                mapCam.orthographicSize = orthoSize;
            }
        }

        if (Time.unscaledTime >= nextRefresh)
        {
            nextRefresh = Time.unscaledTime + RefreshInterval;
            RefreshPoints();
        }
    }

    void LateUpdate()
    {
        UpdateMarkers();
    }

    /// <summary>
    /// Ajoute ou déplace un repère de lieu (id unique, ex. zoneName). La couleur
    /// est ignorée : un lieu a toujours l'icône et la couleur « lieu découvert ».
    /// </summary>
    public void SetMarker(string id, Vector3 worldPosition, Color color)
    {
        SetMarker(id, worldPosition);
    }

    /// <summary>Ajoute ou déplace un repère de lieu (id unique, ex. zoneName).</summary>
    public void SetMarker(string id, Vector3 worldPosition)
    {
        if (string.IsNullOrEmpty(id)) return;
        customMarkers[id] = worldPosition;
    }

    public void RemoveMarker(string id)
    {
        if (!string.IsNullOrEmpty(id)) customMarkers.Remove(id);
    }

    void RefreshPoints()
    {
        points.Clear();
        foreach (Vector3 position in customMarkers.Values)
            points.Add(new MapPoint { kind = MapPointKind.Place, position = position });
        MapPointCollector.CollectPlaces(points);
        MapPointCollector.CollectLandmarks(points);
        if (target != null) MapPointCollector.CollectNearby(target.position, points);
        MapPointCollector.CollectQuests(points); // en dernier : dessinés par-dessus
        if (fogImage != null) fogImage.texture = MapExploration.FogTexture; // reconstruite seulement si le masque a changé
        if (waterImage != null)
        {
            waterImage.texture = MapWaterLayer.Texture;
            waterImage.enabled = waterImage.texture != null;
        }
        if (pathImage != null)
        {
            pathImage.texture = MapPathLayer.Texture;
            pathImage.enabled = pathImage.texture != null;
        }
    }

    void UpdateMarkers()
    {
        if (markerLayer == null || mapCam == null) return;
        UpdateFogView();

        if (playerArrow != null && target != null)
            playerArrow.localEulerAngles = new Vector3(0f, 0f, MapIcons.HeadingToUiAngle(target.forward));

        Vector2 half = markerLayer.rect.size * 0.5f;
        Vector2 limit = half - new Vector2(EdgeMargin, EdgeMargin);
        float worldSpan = Mathf.Max(0.01f, mapCam.orthographicSize * 2f);
        Vector3 center = mapCam.transform.position;

        int used = 0;
        for (int i = 0; i < points.Count; i++)
        {
            MapPoint point = points[i];
            // Nord = +Z = haut de l'image, Est = +X = droite.
            var p = new Vector2((point.position.x - center.x) / worldSpan * half.x * 2f,
                                (point.position.z - center.z) / worldSpan * half.y * 2f);
            float outside = Mathf.Max(Mathf.Abs(p.x) / limit.x, Mathf.Abs(p.y) / limit.y);
            bool offMap = outside > 1f;
            if (offMap && point.kind != MapPointKind.Quest) continue;

            Image icon = IconAt(used++);
            RectTransform irt = icon.rectTransform;
            Color color = MapIcons.ColorFor(point.kind);
            float size = MapIcons.SizeFor(point.kind, IconSize);
            if (offMap)
            {
                // Objectif hors champ : flèche sur le bord, pointée vers lui.
                irt.anchoredPosition = p / outside;
                irt.localEulerAngles = new Vector3(0f, 0f, -Mathf.Atan2(p.x, p.y) * Mathf.Rad2Deg);
                icon.sprite = MapIcons.Arrow;
                size *= point.highlighted ? 0.95f : 0.8f;
                color.a = point.highlighted ? 1f : 0.75f;
            }
            else
            {
                irt.anchoredPosition = p;
                irt.localEulerAngles = Vector3.zero;
                icon.sprite = MapIcons.SpriteFor(point.kind);
                if (point.highlighted) size *= 1.25f;
            }
            irt.sizeDelta = new Vector2(size, size);
            icon.color = color;
            icon.gameObject.SetActive(true);
        }
        for (int i = used; i < icons.Count; i++) icons[i].gameObject.SetActive(false);
        UpdateOtherPlayers(center, worldSpan, half, limit);
    }

    /// <summary>
    /// The other players (network session): an arrow of their colour along their heading; out of view, a smaller
    /// arrow on the edge pointing toward them. Above the other markers.
    /// </summary>
    void UpdateOtherPlayers(Vector3 center, float worldSpan, Vector2 half, Vector2 limit)
    {
        MapOtherPlayers.Collect(others);
        if (otherArrows == null)
        {
            if (others.Count == 0) return;
            otherArrows = new MapPlayerArrows(markerLayer, OtherPlayerSize, false);
        }
        for (int i = 0; i < others.Count; i++)
        {
            OtherPlayerMark o = others[i];
            var p = new Vector2((o.position.x - center.x) / worldSpan * half.x * 2f,
                                (o.position.z - center.z) / worldSpan * half.y * 2f);
            float outside = Mathf.Max(Mathf.Abs(p.x) / limit.x, Mathf.Abs(p.y) / limit.y);
            if (outside > 1f)
                otherArrows.Show(i, p / outside, -Mathf.Atan2(p.x, p.y) * Mathf.Rad2Deg, o.color, null, 1f, 0.75f, 0.75f);
            else
                otherArrows.Show(i, p, MapIcons.HeadingToUiAngle(o.forward), o.color, null, 1f, 1f, 1f);
        }
        otherArrows.HideFrom(others.Count);
    }

    /// <summary>Cadre la portion du masque d'exploration vue par la caméra de la mini-map.</summary>
    void UpdateFogView()
    {
        if (fogImage == null) return;
        Rect area = MapExploration.Area;
        float span = mapCam.orthographicSize * 2f;
        Vector3 c = mapCam.transform.position;
        fogImage.uvRect = new Rect((c.x - span * 0.5f - area.xMin) / area.width,
                                   (c.z - span * 0.5f - area.yMin) / area.height,
                                   span / area.width, span / area.height);
        if (pathImage != null) pathImage.uvRect = fogImage.uvRect;
        if (waterImage != null) waterImage.uvRect = fogImage.uvRect;
    }

    Image IconAt(int index)
    {
        while (icons.Count <= index)
            icons.Add(MapIcons.Create(markerLayer, "Marker", MapIcons.Circle, Color.white, IconSize));
        return icons[index];
    }

    void BuildMapCamera()
    {
        rt = new RenderTexture(256, 256, 16);
        rt.name = "MiniMapRT";

        var camGo = new GameObject("MiniMapCamera");
        camGo.transform.SetParent(transform);
        mapCam = camGo.AddComponent<Camera>();
        mapCam.orthographic = true;
        mapCam.orthographicSize = orthoSize;
        mapCam.cullingMask = renderMask;
        mapCam.clearFlags = CameraClearFlags.SolidColor;
        mapCam.backgroundColor = new Color(0.05f, 0.06f, 0.08f, 1f);
        mapCam.targetTexture = rt;
        mapCam.depth = -2; // Rendu avant la main camera.
        mapCam.allowHDR = false;
        mapCam.allowMSAA = false;

        // URP : désactive les ombres sur la mini-map (lecture plus propre,
        // moins de bruit pour une vue stylisée carte).
        var urpData = mapCam.GetUniversalAdditionalCameraData();
        if (urpData != null)
        {
            urpData.renderShadows = false;
            urpData.renderPostProcessing = false;
        }
    }

    void BuildHud()
    {
        // Shared HUD canvas only: never a widget's own canvas (credits HUD, shop...).
        Canvas canvas = DedicatedCanvas.FindSharedOverlayCanvas();
        if (canvas == null)
        {
            var cgo = new GameObject("MiniMapCanvas");
            cgo.transform.SetParent(transform);
            canvas = cgo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 91;
            cgo.AddComponent<CanvasScaler>();
            cgo.AddComponent<GraphicRaycaster>();
        }

        var root = new GameObject("MiniMap");
        root.transform.SetParent(canvas.transform, false);
        var rootRt = root.AddComponent<RectTransform>();
        rootRt.anchorMin = new Vector2(1f, 1f);
        rootRt.anchorMax = new Vector2(1f, 1f);
        rootRt.pivot = new Vector2(1f, 1f);
        rootRt.anchoredPosition = hudOffset;
        rootRt.sizeDelta = hudSize;
        hudGroup = root.AddComponent<CanvasGroup>();

        // Cadre.
        var frame = root.AddComponent<Image>();
        UITheme.Current.StyleCard(frame, UITheme.Current.hudColor);

        // Image qui montre la RT.
        var imgGo = new GameObject("Image");
        imgGo.transform.SetParent(root.transform, false);
        var imgRt = imgGo.AddComponent<RectTransform>();
        imgRt.anchorMin = Vector2.zero;
        imgRt.anchorMax = Vector2.one;
        imgRt.offsetMin = new Vector2(4, 4);
        imgRt.offsetMax = new Vector2(-4, -4);
        hudImage = imgGo.AddComponent<RawImage>();
        hudImage.texture = rt;
        hudImage.raycastTarget = false;

        // Eau (lacs, rivières) : même rectangle monde que le brouillard, sous les sentiers.
        var waterGo = new GameObject("Water");
        waterGo.transform.SetParent(imgGo.transform, false);
        waterImage = waterGo.AddComponent<RawImage>();
        waterImage.raycastTarget = false;
        waterImage.enabled = false;
        var waterRt = waterImage.rectTransform;
        waterRt.anchorMin = Vector2.zero;
        waterRt.anchorMax = Vector2.one;
        waterRt.offsetMin = Vector2.zero;
        waterRt.offsetMax = Vector2.zero;

        // Sentiers (même rectangle monde que le brouillard), sous le brouillard.
        var pathGo = new GameObject("Paths");
        pathGo.transform.SetParent(imgGo.transform, false);
        pathImage = pathGo.AddComponent<RawImage>();
        pathImage.raycastTarget = false;
        pathImage.enabled = false;
        var pathRt = pathImage.rectTransform;
        pathRt.anchorMin = Vector2.zero;
        pathRt.anchorMax = Vector2.one;
        pathRt.offsetMin = Vector2.zero;
        pathRt.offsetMax = Vector2.zero;

        // Brouillard de guerre, entre l'image et les repères.
        var fogGo = new GameObject("FogOfWar");
        fogGo.transform.SetParent(imgGo.transform, false);
        fogImage = fogGo.AddComponent<RawImage>();
        fogImage.raycastTarget = false;
        fogImage.texture = MapExploration.FogTexture;
        var fogRt = fogImage.rectTransform;
        fogRt.anchorMin = Vector2.zero;
        fogRt.anchorMax = Vector2.one;
        fogRt.offsetMin = Vector2.zero;
        fogRt.offsetMax = Vector2.zero;

        // Calque des repères, par-dessus l'image.
        var layerGo = new GameObject("Markers");
        layerGo.transform.SetParent(imgGo.transform, false);
        markerLayer = layerGo.AddComponent<RectTransform>();
        markerLayer.anchorMin = Vector2.zero;
        markerLayer.anchorMax = Vector2.one;
        markerLayer.offsetMin = Vector2.zero;
        markerLayer.offsetMax = Vector2.zero;

        // Flèche centrale : le joueur, orientée selon son cap.
        playerArrow = MapIcons.Create(root.transform, "PlayerArrow", MapIcons.Arrow, MapIcons.PlayerColor, 17f).rectTransform;

        // Indicateur "N" en haut.
        var nTxt = UITheme.Current.CreateText(root.transform, "N", UITextRole.Small);
        nTxt.text = "N";
        nTxt.fontSize = 14;
        nTxt.fontStyle = TMPro.FontStyles.Bold;
        nTxt.alignment = TMPro.TextAlignmentOptions.Center;
        nTxt.color = UITheme.Current.textPrimary;
        var nRt = nTxt.rectTransform;
        nRt.anchorMin = nRt.anchorMax = new Vector2(0.5f, 1f);
        nRt.pivot = new Vector2(0.5f, 1f);
        nRt.anchoredPosition = new Vector2(0, -2);
        nRt.sizeDelta = new Vector2(22, 18);

        // Rappel de la grande carte, en bas à gauche du cadre.
        var hint = UITheme.Current.CreateText(root.transform, "MapHint", UITextRole.Small);
        InputHintText.Bind(hint, () => GameInput.Label(GameAction.Map, "M") + " : carte");
        hint.fontSize = 12;
        hint.color = UITheme.Current.textPrimary;
        hint.outlineWidth = 0.25f;
        hint.outlineColor = new Color32(0, 0, 0, 200);
        var hRt = hint.rectTransform;
        hRt.anchorMin = hRt.anchorMax = hRt.pivot = new Vector2(0f, 0f);
        hRt.anchoredPosition = new Vector2(8f, 5f);
        hRt.sizeDelta = new Vector2(90f, 16f);
    }
}
