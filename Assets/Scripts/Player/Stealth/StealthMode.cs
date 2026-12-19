using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

/// <summary>
/// Stealth / hunting mode (key C): the player sneaks to watch the fauna.
/// - Gameplay: slower walk (<see cref="PlayerControllerCC.SpeedMultiplier"/>), quieter steps
///   (<see cref="FootstepSystem.VolumeMultiplier"/>), and creatures detect the player from closer
///   (<see cref="PlayerStealth.DetectionScale"/>, read through <see cref="HuntTarget.DetectionScale"/> by their
///   perception, curiosity alert and flight radius) — helps the notebook and OBSERVE quests.
/// - Look: the scenery is desaturated with a light vignette (global URP Volume created at runtime,
///   weight faded in/out), and the nearby fauna stands out — a soft rim, plus a silhouette
///   visible through the vegetation (<see cref="StealthHighlightPass"/>). Radius doubled while
///   looking through the binoculars.
/// - Tracking: the footprints around stand out gently in the same prey / predator colour, the
///   freshest ones brighter (direction and age of the trail can be read). Looking at a print
///   through the binoculars names its species and freshness under the HUD pill.
/// - Turns itself off when sprinting, swimming or talking (dialogue). An inventory, the notebook, the
///   map or any other panel only suspends it: the player is still crouched when it closes (BUG-20261218-110712).
/// Not saved (a loaded game starts in normal mode). Auto-created in the Game scene.
/// The sneaking state itself lives on the player (<see cref="PlayerStealth"/>, ADR 0003 step 0.3b): this object is
/// the machine's key, look and highlight, for its own player.
/// </summary>
public class StealthMode : MonoBehaviour
{
    public const int MaxHighlighted = 12;
    public const int MaxPrintsHighlighted = 256;
    const int HudSortingOrder = 5;
    const float SelectionInterval = 0.25f;

    static StealthMode instance;

    [Header("Input")]
    [SerializeField] KeyCode toggleKey = KeyCode.C;

    [Header("Gameplay")]
    [Tooltip("Walking speed multiplier while sneaking.")]
    [Range(0.2f, 1f)] [SerializeField] float speedMultiplier = 0.4f; // 1.2 m/s at the 3 m/s walk: crouch walk at 2.5x (PlayerCrouch), feet planted
    [Tooltip("Footstep volume multiplier while sneaking.")]
    [Range(0f, 1f)] [SerializeField] float footstepVolume = 0.35f;
    [Tooltip("Creature detection distances (sight, smell, curiosity, flight) multiplier while sneaking.")]
    [Range(0.1f, 1f)] [SerializeField] float detectionScale = 0.55f;

    [Header("Look")]
    [Tooltip("Fade in / out time (s, unscaled).")]
    [Min(0.05f)] [SerializeField] float fadeTime = 0.4f;
    [Range(-100f, 0f)] [SerializeField] float saturation = -50f;
    [Range(0f, 1f)] [SerializeField] float vignette = 0.3f;
    [Tooltip("Fauna highlighted within this distance of the player (m).")]
    [Min(1f)] [SerializeField] float highlightRadius = 30f;
    [Tooltip("Highlight radius multiplier while zooming with the binoculars.")]
    [Min(1f)] [SerializeField] float binocularRadiusMultiplier = 2f;
    [SerializeField] Color preyColor = new Color(1f, 0.82f, 0.5f, 1f);
    [SerializeField] Color predatorColor = new Color(1f, 0.42f, 0.32f, 1f);

    [Header("Tracks")]
    [Tooltip("Footprints highlighted within this distance of the player (m), doubled with the binoculars.")]
    [Min(1f)] [SerializeField] float trackRadius = 25f;
    [Tooltip("Glow of a fresh print / of a print about to vanish.")]
    [SerializeField] Vector2 trackStrength = new Vector2(0.9f, 0.15f);
    [Tooltip("Binoculars: max angle (deg) between the view axis and a print to name it.")]
    [Range(0.5f, 10f)] [SerializeField] float trackLabelAngle = 3f;

    bool active;
    bool wasBlocked = true;
    float blend;

    PlayerControllerCC controller;
    PlayerStealth stealth;
    FootstepSystem footsteps;
    Binoculars binoculars;
    Volume volume;
    VolumeProfile profile;
    Material preyMaterial;
    Material predatorMaterial;
    Material printMaterial;
    StealthHighlightPass pass;
    readonly List<StealthHighlightPass.PrintDraw> printDraws = new List<StealthHighlightPass.PrintDraw>();
    readonly List<FootprintPool.PrintInfo> printInfos = new List<FootprintPool.PrintInfo>(MaxPrintsHighlighted);
    TextMeshProUGUI trackLabel;
    string trackText = "";
    readonly List<StealthHighlightPass.DrawItem> drawItems = new List<StealthHighlightPass.DrawItem>();
    readonly Dictionary<CreatureBrain, StealthHighlightPass.DrawItem[]> rendererCache = new Dictionary<CreatureBrain, StealthHighlightPass.DrawItem[]>();
    readonly List<CreatureBrain> nearest = new List<CreatureBrain>(MaxHighlighted + 1);
    readonly List<float> nearestSqr = new List<float>(MaxHighlighted + 1);
    float nextSelection;

    GameObject hudRoot;
    CanvasGroup hudGroup;

    static readonly int ColorId = Shader.PropertyToID("_Color");
    static readonly int IntensityId = Shader.PropertyToID("_Intensity");
    static readonly int CenterRadiusId = Shader.PropertyToID("_StealthCenterRadius");

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (instance != null) return;
        var go = new GameObject("StealthMode");
        go.AddComponent<StealthMode>();
    }

    void Awake()
    {
        if (instance != null && instance != this) { Destroy(gameObject); return; }
        instance = this;
        transform.SetParent(null);
        DontDestroyOnLoad(gameObject);
        BuildVolume();
        BuildMaterials();
        pass = new StealthHighlightPass(drawItems, printDraws, printMaterial);
        RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
    }

    void OnDestroy()
    {
        if (instance != this) return;
        instance = null;
        RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
        ApplyToPlayer(false);
        if (profile != null) Destroy(profile);
        if (preyMaterial != null) Destroy(preyMaterial);
        if (predatorMaterial != null) Destroy(predatorMaterial);
        if (printMaterial != null) Destroy(printMaterial);
        if (hudRoot != null) Destroy(hudRoot);
    }

    void Update()
    {
        if (!SceneNames.IsGameActive)
        {
            active = false;
            blend = 0f;
            Apply();
            return;
        }

        FindPlayer();
        bool blocked = IsBlocked();
        bool suspended = !blocked && IsSuspended();
        // Also ignore the key on the frame a panel closes: in the pause menu C means "Reprendre",
        // and PauseMenuUI may resume the game earlier in this same frame.
        bool keyAllowed = !blocked && !suspended && !wasBlocked;
        wasBlocked = blocked || suspended;
        if (keyAllowed && GameInput.Down(GameAction.Crouch, toggleKey)) SetActive(!active);
        else if (active && blocked) SetActive(false);

        blend = Mathf.MoveTowards(blend, active ? 1f : 0f, Time.unscaledDeltaTime / fadeTime);
        Apply();
    }

    void SetActive(bool value)
    {
        active = value;
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Creature))
            Debug.Log($"[Stealth] Mode furtif {(value ? "actif" : "coupe")}");
    }

    /// <summary>Situations where sneaking makes no sense: the mode is refused or turned off.</summary>
    bool IsBlocked()
    {
        if (controller == null || !controller.isActiveAndEnabled) return true;
        if (controller.IsSprinting() || controller.IsSwimming()) return true;
        // Talking out loud ends the sneaking.
        UnifiedUIManager ui = UnifiedUIManager.Instance;
        return ui != null && ui.CurrentPanelName == UnifiedUIPanelNames.Dialogue;
    }

    /// <summary>
    /// A panel, the pause or a text field has the hand: the C key is ignored but the mode is kept
    /// (opening the inventory while crouched does not stand the player up).
    /// </summary>
    bool IsSuspended()
    {
        if (GamePause.IsPaused) return true;
        if (DevConsole.Instance != null && DevConsole.Instance.IsOpen) return true;
        if (UIInputUtils.IsTypingInInputField()) return true; // a typed « c », or the Entrée that sends it
        UnifiedUIManager ui = UnifiedUIManager.Instance;
        return ui != null && ui.IsBlockingGameplay();
    }

    void FindPlayer()
    {
        if (controller != null) return;
        controller = PlayerRegistry.Local;
        if (controller == null) return;
        stealth = PlayerStealth.On(controller);
        footsteps = controller.GetComponent<FootstepSystem>();
        if (footsteps == null) footsteps = FindFirstObjectByType<FootstepSystem>();
        binoculars = controller.GetComponent<Binoculars>();
    }

    void Apply()
    {
        ApplyToPlayer(active);
        if (volume != null) volume.weight = blend;
        UpdateHighlight();
        UpdateHud();
    }

    /// <summary>Gameplay follows the mode itself, not the visual fade.</summary>
    void ApplyToPlayer(bool sneaking)
    {
        float g = sneaking ? 1f : 0f;
        if (controller != null) controller.SpeedMultiplier = Mathf.Lerp(1f, speedMultiplier, g);
        if (stealth != null) stealth.Set(sneaking, detectionScale);
        if (footsteps != null) footsteps.VolumeMultiplier = Mathf.Lerp(1f, footstepVolume, g);
    }

    // ===== Fauna highlight =====

    void UpdateHighlight()
    {
        if (blend <= 0.001f || controller == null)
        {
            drawItems.Clear();
            printDraws.Clear();
            trackText = "";
            return;
        }

        Vector3 center = controller.transform.position;
        bool zooming = binoculars != null && binoculars.IsZooming;
        float zoom = zooming ? binocularRadiusMultiplier : 1f;
        float radius = highlightRadius * zoom;
        var centerRadius = new Vector4(center.x, center.y, center.z, radius);
        preyMaterial.SetVector(CenterRadiusId, centerRadius);
        predatorMaterial.SetVector(CenterRadiusId, centerRadius);
        preyMaterial.SetFloat(IntensityId, blend);
        predatorMaterial.SetFloat(IntensityId, blend);
        float printRadius = trackRadius * zoom;
        if (printMaterial != null)
        {
            printMaterial.SetVector(CenterRadiusId, new Vector4(center.x, center.y, center.z, printRadius));
            printMaterial.SetFloat(IntensityId, blend);
        }

        if (Time.unscaledTime < nextSelection) return;
        nextSelection = Time.unscaledTime + SelectionInterval;
        SelectNearest(center, radius);

        drawItems.Clear();
        foreach (CreatureBrain brain in nearest)
            foreach (StealthHighlightPass.DrawItem item in GetDrawItems(brain))
                drawItems.Add(item);

        SelectPrints(center, printRadius, zooming);
    }

    // ===== Tracks =====

    /// <summary>Nearby footprints to glow (fresh = bright) and, with the binoculars, the one looked at.</summary>
    void SelectPrints(Vector3 center, float radius, bool zooming)
    {
        FootprintPool.CollectNear(center, radius, printInfos, MaxPrintsHighlighted);
        printDraws.Clear();
        for (int i = 0; i < printInfos.Count; i++)
        {
            FootprintPool.PrintInfo info = printInfos[i];
            Color c = info.Predator ? predatorColor : preyColor;
            c.a = Mathf.Lerp(trackStrength.x, trackStrength.y, info.Age01);
            printDraws.Add(new StealthHighlightPass.PrintDraw { matrix = info.Matrix, texture = info.Texture, color = c });
        }
        trackText = zooming ? DescribeLookedAtPrint() : "";
    }

    /// <summary>"Traces : Vélociraptor — fraîches" for the print closest to the view axis.</summary>
    string DescribeLookedAtPrint()
    {
        Camera cam = Camera.main;
        if (cam == null) return "";
        Vector3 eye = cam.transform.position, axis = cam.transform.forward;
        float bestAngle = trackLabelAngle;
        int best = -1;
        for (int i = 0; i < printInfos.Count; i++)
        {
            Vector3 to = printInfos[i].Position - eye;
            float angle = Vector3.Angle(axis, to);
            if (angle < bestAngle) { bestAngle = angle; best = i; }
        }
        if (best < 0) return "";
        FootprintPool.PrintInfo info = printInfos[best];
        string species = info.Species != CreatureSpeciesId.Unknown ? FaunaSpeciesRegistry.DisplayName(info.Species) : "Inconnue";
        string age = info.Age01 < 0.2f ? "fraîches" : info.Age01 < 0.6f ? "récentes" : "anciennes";
        return $"Traces : {species} — {age}";
    }

    /// <summary>The <see cref="MaxHighlighted"/> active creatures closest to the player, within the radius.</summary>
    void SelectNearest(Vector3 center, float radius)
    {
        nearest.Clear();
        nearestSqr.Clear();
        float maxSqr = radius * radius;
        IReadOnlyList<CreatureBrain> creatures = CreatureBrain.Active;
        for (int i = 0; i < creatures.Count; i++)
        {
            CreatureBrain c = creatures[i];
            if (c == null) continue;
            float d = (c.transform.position - center).sqrMagnitude;
            if (d > maxSqr) continue;
            int at = nearestSqr.Count;
            while (at > 0 && nearestSqr[at - 1] > d) at--;
            if (at >= MaxHighlighted) continue;
            nearest.Insert(at, c);
            nearestSqr.Insert(at, d);
            if (nearest.Count > MaxHighlighted)
            {
                nearest.RemoveAt(MaxHighlighted);
                nearestSqr.RemoveAt(MaxHighlighted);
            }
        }

        // Forget creatures destroyed since (pooled ones keep their entry).
        if (rendererCache.Count > 64)
        {
            var dead = new List<CreatureBrain>();
            foreach (CreatureBrain b in rendererCache.Keys) if (b == null) dead.Add(b);
            foreach (CreatureBrain b in dead) rendererCache.Remove(b);
        }
    }

    StealthHighlightPass.DrawItem[] GetDrawItems(CreatureBrain brain)
    {
        if (rendererCache.TryGetValue(brain, out var cached)) return cached;
        bool predator = FaunaSpeciesRegistry.IsPredator(FaunaNotebook.SpeciesOf(brain));
        Material material = predator ? predatorMaterial : preyMaterial;
        var list = new List<StealthHighlightPass.DrawItem>();
        foreach (Renderer r in brain.GetComponentsInChildren<Renderer>(true))
        {
            Mesh mesh = null;
            if (r is SkinnedMeshRenderer skinned) mesh = skinned.sharedMesh;
            else if (r is MeshRenderer)
            {
                MeshFilter filter = r.GetComponent<MeshFilter>();
                if (filter != null) mesh = filter.sharedMesh;
            }
            if (mesh == null) continue;
            list.Add(new StealthHighlightPass.DrawItem { renderer = r, subMeshCount = Mathf.Max(1, mesh.subMeshCount), material = material });
        }
        cached = list.ToArray();
        rendererCache[brain] = cached;
        return cached;
    }

    void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
    {
        if ((drawItems.Count == 0 && printDraws.Count == 0) || camera == null || camera != Camera.main) return;
        UniversalAdditionalCameraData data = camera.GetUniversalAdditionalCameraData();
        if (data != null && data.scriptableRenderer != null) data.scriptableRenderer.EnqueuePass(pass);
    }

    // ===== Setup =====

    void BuildVolume()
    {
        profile = ScriptableObject.CreateInstance<VolumeProfile>();
        profile.name = "StealthMode (runtime)";
        // Only the overridden parameters blend in: the scene's own grading is kept.
        var color = profile.Add<ColorAdjustments>(false);
        color.saturation.Override(saturation);
        var vig = profile.Add<Vignette>(false);
        vig.intensity.Override(vignette);
        vig.smoothness.Override(0.45f);

        var go = new GameObject("StealthVolume");
        go.transform.SetParent(transform, false);
        volume = go.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = 50f;
        volume.weight = 0f;
        volume.sharedProfile = profile;
    }

    void BuildMaterials()
    {
        Shader shader = Resources.Load<Shader>("Fauna/FaunaStealthHighlight");
        if (shader == null || !shader.isSupported)
        {
            Debug.LogWarning("[Stealth] Shader FaunaStealthHighlight introuvable : pas de surbrillance de la faune.");
            shader = Shader.Find("Hidden/InternalErrorShader");
        }
        preyMaterial = new Material(shader) { name = "StealthPrey", hideFlags = HideFlags.HideAndDontSave };
        predatorMaterial = new Material(shader) { name = "StealthPredator", hideFlags = HideFlags.HideAndDontSave };
        preyMaterial.SetColor(ColorId, preyColor);
        predatorMaterial.SetColor(ColorId, predatorColor);

        Shader printShader = Resources.Load<Shader>("Fauna/FootprintStealthHighlight");
        if (printShader == null || !printShader.isSupported)
        {
            Debug.LogWarning("[Stealth] Shader FootprintStealthHighlight introuvable : pas de surbrillance des traces.");
            return;
        }
        printMaterial = new Material(printShader) { name = "StealthPrints", hideFlags = HideFlags.HideAndDontSave };
    }

    // ===== HUD =====

    void UpdateHud()
    {
        if (hudRoot == null)
        {
            if (blend <= 0f) return;
            BuildHud();
        }
        hudGroup.alpha = blend;
        if (trackLabel != null && trackLabel.text != trackText)
        {
            trackLabel.text = trackText;
            trackLabel.gameObject.SetActive(trackText.Length > 0);
        }
    }

    void BuildHud()
    {
        UITheme theme = UITheme.Current;
        hudRoot = new GameObject("StealthHUD");
        DontDestroyOnLoad(hudRoot);
        var canvas = hudRoot.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = HudSortingOrder;
        theme.StyleScaler(hudRoot.AddComponent<CanvasScaler>());
        hudGroup = hudRoot.AddComponent<CanvasGroup>();
        hudGroup.alpha = 0f;
        hudGroup.blocksRaycasts = false;
        hudGroup.interactable = false;

        var panel = new GameObject("Panel", typeof(RectTransform), typeof(Image));
        panel.transform.SetParent(hudRoot.transform, false);
        var rt = (RectTransform)panel.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0f);
        rt.pivot = new Vector2(0.5f, 0f);
        rt.anchoredPosition = new Vector2(0f, 96f);
        rt.sizeDelta = new Vector2(360f, 44f);
        Image background = panel.GetComponent<Image>();
        theme.StyleCard(background, theme.hudColor, UIAccent.Fauna);
        background.raycastTarget = false;

        TextMeshProUGUI label = theme.CreateText(panel.transform, "Label", UITextRole.Small);
        KeyCode key = toggleKey;
        InputHintText.Bind(label, () => $"Mode furtif — {GameInput.Label(GameAction.Crouch, key.ToString())} pour quitter");
        label.alignment = TextAlignmentOptions.Center;
        label.color = theme.accentFauna;
        label.raycastTarget = false;
        var lrt = label.rectTransform;
        lrt.anchorMin = Vector2.zero;
        lrt.anchorMax = Vector2.one;
        lrt.offsetMin = new Vector2(12f, 0f);
        lrt.offsetMax = new Vector2(-12f, 0f);

        // Tracking label (binoculars on a print), just above the pill.
        trackLabel = theme.CreateText(hudRoot.transform, "TrackLabel", UITextRole.Small);
        trackLabel.text = "";
        trackLabel.alignment = TextAlignmentOptions.Center;
        trackLabel.color = theme.accentFauna;
        trackLabel.raycastTarget = false;
        var trt = trackLabel.rectTransform;
        trt.anchorMin = trt.anchorMax = new Vector2(0.5f, 0f);
        trt.pivot = new Vector2(0.5f, 0f);
        trt.anchoredPosition = new Vector2(0f, 146f);
        trt.sizeDelta = new Vector2(480f, 32f);
        trackLabel.gameObject.SetActive(false);
    }
}
