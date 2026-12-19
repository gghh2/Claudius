using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Detecte quand la camera passe sous la surface du bloc d'eau et applique
/// un effet underwater : overlay couleur (teinte verdatre/bleue) + fog
/// dense pour reduire la visibilite. Sortie : tout est restaure.
///
/// A poser dans la scene sur n'importe quel GameObject (typiquement un
/// manager). Le composant trouve sa surface d'eau et sa camera tout seul.
/// </summary>
public class WaterUnderwater : MonoBehaviour
{
    [Header("Surface de l'eau")]
    [Tooltip("Le bloc d'eau dont on surveille la surface (auto-trouve si null par le nom 'WaterBlock').")]
    public Renderer waterRenderer;

    [Tooltip("Offset Y additionnel par rapport a bounds.max.y.\n" +
        "Positif = l'effet se declenche AVANT d'etre completement immerge " +
        "(le seuil descend sous la surface du joueur, donc avant qu'il y plonge totalement).\n" +
        "Default 0.3 → effet visible des qu'on commence a plonger.")]
    public float surfaceOffset = 0.3f;

    [Header("Camera")]
    [Tooltip("Camera a surveiller (auto-trouve via Camera.main si null).")]
    public Camera trackedCamera;

    [Header("Overlay")]
    [Tooltip("Couleur de l'overlay underwater (alpha = intensite).")]
    public Color underwaterTint = new Color(0.1f, 0.35f, 0.45f, 0.55f);

    [Tooltip("Layer d'affichage de l'overlay — au-dessus du monde, sous les UIs critiques.")]
    public int overlayCanvasSortingOrder = 4000;

    [Header("Fog underwater")]
    public bool overrideFog = true;
    public Color underwaterFogColor = new Color(0.08f, 0.25f, 0.32f);
    public float underwaterFogDensity = 0.12f;

    Image overlayImage;
    Canvas overlayCanvas;
    bool isUnderwater;
    float waterSurfaceY;

    // Sauvegarde de l'etat fog initial pour pouvoir le restaurer.
    bool savedFogEnabled;
    Color savedFogColor;
    float savedFogDensity;
    FogMode savedFogMode;
    bool fogStateCaptured;

    void Awake()
    {
        EnsureWired();
    }

    void OnEnable()
    {
        // OnEnable plus robuste qu'Awake face au hot-reload de script en
        // Play mode (Awake peut ne pas se rejouer apres re-compile).
        EnsureWired();
    }

    /// <summary>
    /// Recablage paresseux : refs en cas d'auto-trouve si null, build de
    /// l'overlay, capture fog initial. Idempotent.
    /// </summary>
    void EnsureWired()
    {
        if (waterRenderer == null) AutoFindWater();
        if (trackedCamera == null) trackedCamera = Camera.main;
        if (overlayCanvas == null) BuildOverlay();
        if (!fogStateCaptured) CaptureFogState();
        ComputeSurfaceY();
    }

    /// <summary>
    /// The open water plane: <see cref="WaterLevel.WaterBlockName"/> first, else a large renderer named
    /// « waterblock ». A small water surface (quench barrel « Water » of the forge, trough, bucket) is never taken:
    /// with it, every camera lower than the barrel was « underwater » (BUG-20261217-214219, blue screen on dry land).
    /// </summary>
    void AutoFindWater()
    {
        GameObject block = GameObject.Find(WaterLevel.WaterBlockName);
        Renderer named = block != null ? block.GetComponent<Renderer>() : null;
        if (IsOpenWater(named)) { waterRenderer = named; return; }
        foreach (var r in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
        {
            string n = r.gameObject.name.ToLowerInvariant();
            if ((n.Contains("waterblock") || n.Contains("water_block")) && IsOpenWater(r))
            {
                waterRenderer = r;
                return;
            }
        }
    }

    const float MinOpenWaterSize = 20f;   // m: a lake plane, not a barrel

    static bool IsOpenWater(Renderer r)
    {
        if (r == null) return false;
        Vector3 size = r.bounds.size;
        return size.x >= MinOpenWaterSize && size.z >= MinOpenWaterSize;
    }

    /// <summary>The camera is over the water plane (a camera beyond its edges is never underwater).</summary>
    bool OverWater(Vector3 p)
    {
        Bounds b = waterRenderer.bounds;
        return p.x >= b.min.x && p.x <= b.max.x && p.z >= b.min.z && p.z <= b.max.z;
    }

    void ComputeSurfaceY()
    {
        if (waterRenderer == null) { waterSurfaceY = 0f; return; }
        waterSurfaceY = waterRenderer.bounds.max.y + surfaceOffset;
    }

    void CaptureFogState()
    {
        savedFogEnabled = RenderSettings.fog;
        savedFogColor = RenderSettings.fogColor;
        savedFogDensity = RenderSettings.fogDensity;
        savedFogMode = RenderSettings.fogMode;
        fogStateCaptured = true;
    }

    void BuildOverlay()
    {
        var canvasGo = new GameObject("WaterUnderwaterOverlay");
        canvasGo.transform.SetParent(transform, false);
        overlayCanvas = canvasGo.AddComponent<Canvas>();
        overlayCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        overlayCanvas.overrideSorting = true;
        overlayCanvas.sortingOrder = overlayCanvasSortingOrder;
        canvasGo.AddComponent<CanvasScaler>();
        // Pas de GraphicRaycaster : l'overlay ne doit pas bloquer les clics.

        var imgGo = new GameObject("Tint");
        imgGo.transform.SetParent(canvasGo.transform, false);
        overlayImage = imgGo.AddComponent<Image>();
        overlayImage.color = underwaterTint;
        overlayImage.raycastTarget = false;

        var rt = imgGo.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;

        overlayCanvas.enabled = false;
    }

    void Update()
    {
        // Filet de secours : si quelque chose a invalide les refs (hot
        // reload, destruction de scene, etc.), on re-cable.
        if (trackedCamera == null || waterRenderer == null || overlayCanvas == null)
            EnsureWired();
        if (trackedCamera == null || waterRenderer == null)
        {
            if (isUnderwater) ApplyState(false);   // the water is gone: never stay tinted
            return;
        }

        // Recalcule la surface chaque frame si la mer bouge (vagues, level
        // edit). Cout negligeable.
        ComputeSurfaceY();

        Vector3 eye = trackedCamera.transform.position;
        bool nowUnderwater = eye.y < waterSurfaceY && OverWater(eye);
        if (nowUnderwater != isUnderwater) ApplyState(nowUnderwater);
    }

    void ApplyState(bool underwater)
    {
        isUnderwater = underwater;
        // The atmosphere pass (sky-coloured height fog, clouds) steps aside underwater.
        if (overrideFog) AtmosphereController.FogSuspended = underwater;
        if (overlayCanvas != null) overlayCanvas.enabled = underwater;
        if (overlayImage != null) overlayImage.color = underwaterTint;

        if (overrideFog && fogStateCaptured)
        {
            if (underwater)
            {
                RenderSettings.fog = true;
                RenderSettings.fogMode = FogMode.ExponentialSquared;
                RenderSettings.fogColor = underwaterFogColor;
                RenderSettings.fogDensity = underwaterFogDensity;
            }
            else
            {
                RenderSettings.fog = savedFogEnabled;
                RenderSettings.fogMode = savedFogMode;
                RenderSettings.fogColor = savedFogColor;
                RenderSettings.fogDensity = savedFogDensity;
            }
        }
    }

    void OnDisable()
    {
        // Restaure tout pour eviter de laisser le fog underwater bloque en
        // edit mode si le composant est desactive.
        if (overrideFog && fogStateCaptured)
        {
            RenderSettings.fog = savedFogEnabled;
            RenderSettings.fogMode = savedFogMode;
            RenderSettings.fogColor = savedFogColor;
            RenderSettings.fogDensity = savedFogDensity;
        }
        if (overlayCanvas != null) overlayCanvas.enabled = false;
        if (isUnderwater) AtmosphereController.FogSuspended = false;
        isUnderwater = false;
    }
}
