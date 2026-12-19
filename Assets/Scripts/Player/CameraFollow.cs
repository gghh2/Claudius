using System;
using UnityEngine;

/// <summary>
/// Player camera: third-person orbit (right mouse button) or first-person
/// view (toggle key, V by default).
///
/// Frame order, the root of a jitter-free follow:
///  1. Update (this script runs before PlayerControllerCC, see the execution
///     order): mouse input updates <see cref="ViewYaw"/> / pitch.
///  2. PlayerControllerCC.Update moves the player using this frame's
///     <see cref="ViewYaw"/> (not last frame's camera transform).
///  3. LateUpdate (after the animation): the camera is placed from the
///     player's final position and from yaw/pitch, with frame-rate
///     independent smoothing only on the vertical axis (steps, jumps).
/// The rotation never comes from LookAt on a lagging position, so a varying
/// frame time can no longer shake the view.
/// </summary>
[DefaultExecutionOrder(-50)]
public class CameraFollow : MonoBehaviour
{
    public enum ViewMode { ThirdPerson, FirstPerson }

    /// <summary>Raised when the view switches between third and first person.</summary>
    public static event Action<ViewMode> ViewModeChanged;

    [Header("Target")]
    public Transform target; // Le joueur à suivre

    [Header("Camera Settings")]
    [Tooltip("Direction initiale caméra -> joueur (la norme n'est pas utilisée). Mise à jour " +
             "en continu avec l'orientation courante (lue par la sauvegarde).")]
    public Vector3 offset = new Vector3(10f, 10f, -10f);

    [Header("Follow Mode")]
    [Tooltip("Conservé pour la sauvegarde : la caméra garde toujours la distance de zoom.")]
    public bool maintainConstantDistance = true;
    [Tooltip("Distance caméra-joueur courante (pilotée par le zoom).")]
    public float fixedDistance = 14.14f;

    [Header("Framing (3e personne)")]
    [Tooltip("Hauteur au-dessus des pieds du point visé par la caméra. Plus haut = le joueur " +
             "descend à l'écran (moins de sol sous les pieds, plus d'espace au-dessus de la tête).")]
    public float framingHeight = 1.75f;
    [Tooltip("Temps de lissage vertical (s) : adoucit les marches et les sauts. Le suivi " +
             "horizontal est exact (aucun retard, donc aucune saccade).")]
    public float verticalSmoothTime = 0.08f;
    [Tooltip("Au-delà de ce déplacement en une frame (m), la caméra se recale d'un coup (téléportation).")]
    public float teleportSnapDistance = 8f;

    [Header("Zoom Settings")]
    [Tooltip("Zoom fige a lockedZoomDistance : molette, touche R et zoom des sauvegardes ignores.")]
    public bool lockZoom = true;
    [Tooltip("Distance camera-joueur (perspective) ou taille ortho quand le zoom est fige.")]
    public float lockedZoomDistance = 5.6f;
    public bool enableZoom = true;
    public float zoomSpeed = 1f;
    [Tooltip("Caméra ortho : taille orthographique. Caméra perspective : distance minimum.")]
    public float minSize = 2f;
    [Tooltip("Caméra ortho : taille orthographique. Caméra perspective : distance maximum.")]
    public float maxSize = 15f;
    public float defaultSize = 5f;
    public float zoomSmoothness = 5f;
    [Tooltip("Caméra perspective : multiplicateur de zoom.")]
    public float perspectiveZoomSpeedMultiplier = 5f;

    [Header("Mouse Look")]
    [Tooltip("3e personne : la souris fait pivoter la caméra autour du joueur (caméra libre, curseur " +
             "verrouillé en jeu par SmartCursorManager, libéré dès qu'un panneau est ouvert).")]
    public bool enableMouseLook = true;
    [Tooltip("Ancien mode : l'orbite en 3e personne ne tourne que clic droit maintenu.")]
    public bool orbitRequiresRightClick = false;

    /// <summary>PlayerPrefs key of the mouse sensitivity multiplier (options).</summary>
    public const string MouseSensitivityPrefsKey = "Claudius.MouseSensitivity";
    /// <summary>Range offered by the options slider (multiplier, 1 = default).</summary>
    public const float MinMouseSensitivity = 0.2f, MaxMouseSensitivity = 3f;

    /// <summary>Player's mouse sensitivity multiplier (both views), from PlayerPrefs; 1 when never set.</summary>
    public static float MouseSensitivity =>
        Mathf.Clamp(PlayerPrefs.GetFloat(MouseSensitivityPrefsKey, 1f), MinMouseSensitivity, MaxMouseSensitivity);

    /// <summary>Sets and saves the mouse sensitivity multiplier (clamped). Safe from any scene.</summary>
    public static void SetMouseSensitivity(float multiplier)
    {
        PlayerPrefs.SetFloat(MouseSensitivityPrefsKey, Mathf.Clamp(multiplier, MinMouseSensitivity, MaxMouseSensitivity));
        PlayerPrefs.Save();
    }
    [Tooltip("Sensibilité horizontale (yaw).")]
    public float yawSensitivity = 4f;
    [Tooltip("Sensibilité verticale (pitch).")]
    public float pitchSensitivity = 2.5f;
    [Tooltip("3e personne : tangage minimal (degrés). Négatif = caméra sous la tête, regard vers " +
             "le haut (canopée, ciel) ; la collision décor la rapproche quand elle touche le sol.")]
    // Renommé (ancien : pitchMin = 10, sérialisé dans la scène) pour que la nouvelle plage s'applique.
    public float thirdPersonPitchMin = -40f;
    [Tooltip("3e personne : plongée maximale (degrés).")]
    public float pitchMax = 75f;

    [Header("Aiming (3e personne)")]
    [Tooltip("Pendant la bande de l'arc ou la charge de la lance : décalage du point visé vers la " +
             "droite (m), pour que le réticule au centre de l'écran ne tombe pas sur le joueur.")]
    public float aimShoulderOffset = 0.55f;
    [Tooltip("Pendant la visée : distance caméra multipliée par ce facteur (rapprochement).")]
    [Range(0.4f, 1f)] public float aimDistanceFactor = 0.75f;
    [Tooltip("Vitesse d'entrée / sortie de la visée (1/s).")]
    public float aimBlendSpeed = 6f;

    [Header("Field Of View")]
    [Tooltip("Champ de vision vertical (degrés) en 3e personne. Fixe : le réglage du joueur ne s'applique qu'en vue subjective.")]
    public float defaultFov = 60f;

    /// <summary>PlayerPrefs key of the player's field of view setting (degrees).</summary>
    public const string FovPrefsKey = "Claudius.CameraFov";
    /// <summary>
    /// Range offered by the options slider: HORIZONTAL degrees measured on a
    /// 16:9 screen (the usual PC convention). Wider screens see more on the
    /// sides at the same vertical angle ("Hor+"), instead of the vertical
    /// angle stretching the image on an ultrawide.
    /// </summary>
    public const float MinFov = 70f, MaxFov = 110f;
    const float FallbackFov = 80f;
    /// <summary>Aspect ratio the horizontal FOV setting refers to.</summary>
    public const float FovReferenceAspect = 16f / 9f;

    /// <summary>
    /// Player's first-person field of view (degrees, horizontal at 16:9), from PlayerPrefs;
    /// the default when never set. Readable from any scene (options menu).
    /// Third person keeps <see cref="defaultFov"/>.
    /// </summary>
    public static float BaseFov => Mathf.Clamp(PlayerPrefs.GetFloat(FovPrefsKey, FallbackFov), MinFov, MaxFov);

    /// <summary>
    /// Sets and saves the player's field of view (clamped to MinFov..MaxFov)
    /// and applies it to the game camera if it is in first person.
    /// Safe from the main menu: only saved then.
    /// While the binoculars zoom, the new value is applied once they are released.
    /// </summary>
    public static void SetBaseFov(float degrees)
    {
        PlayerPrefs.SetFloat(FovPrefsKey, Mathf.Clamp(degrees, MinFov, MaxFov));
        PlayerPrefs.Save();
        foreach (CameraFollow follow in FindObjectsByType<CameraFollow>(FindObjectsSortMode.None))
            follow.fovDirty = true;
    }

    [Header("First Person")]
    [Tooltip("Touche de bascule 3e personne / vue subjective.")]
    public KeyCode viewToggleKey = KeyCode.V;
    [Tooltip("Vue subjective : regard vers le haut maximal (degrés, négatif).")]
    public float firstPersonPitchMin = -80f;
    [Tooltip("Vue subjective : regard vers le bas maximal (degrés).")]
    public float firstPersonPitchMax = 80f;
    [Tooltip("Vue subjective : multiplicateur de sensibilité souris.")]
    public float firstPersonSensitivity = 0.6f;
    [Tooltip("Vue subjective : avancée de l'œil (m) quand on regarde vers le bas, comme une tête " +
             "qui se penche : on voit le torse et les pieds de face plutôt que le dessus des épaules.")]
    public float firstPersonLookDownForward = 0.22f;
    [Tooltip("Vue subjective : plan de coupe proche (m), pour ne pas couper les mains / la torche.")]
    public float firstPersonNearClip = 0.05f;

    [Header("Boundaries (Optional)")]
    public bool useBoundaries = false;
    public float minX = -10f;
    public float maxX = 10f;
    public float minZ = -10f;
    public float maxZ = 10f;

    [Header("Collision caméra (anti-clipping terrain / décor)")]
    [Tooltip("Rapproche la caméra du joueur quand du décor se trouve entre les deux (3e personne).")]
    public bool enableCollision = true;
    [Tooltip("Layers considérés comme décor solide. Le joueur, le compagnon, les PNJ et les " +
        "créatures sont de toute façon ignorés par composant.")]
    public LayerMask collisionMask = (1 << 0) | (1 << 3) | (1 << 6);
    [Tooltip("Rayon de la sphère lancée (marge autour du near plane de la caméra).")]
    public float collisionRadius = 0.25f;
    [Tooltip("Distance minimale caméra-pivot quand le décor colle au joueur.")]
    public float minCollisionDistance = 0.5f;
    [Tooltip("Vitesse de retour à la distance de zoom quand l'obstacle disparaît " +
        "(le rapprochement, lui, est instantané).")]
    public float collisionRecoverMetersPerSecond = 1.5f;
    [Tooltip("Délai (s) sans obstacle avant que la caméra commence à reculer.")]
    public float collisionRecoverDelay = 0.5f;
    [Tooltip("Douceur du retour : la caméra ralentit en approchant de sa place (0 = vitesse constante).")]
    [Range(0f, 1f)] public float collisionRecoverEase = 0.6f;
    [Tooltip("Hauteur minimale de la caméra au-dessus du terrain.")]
    public float minHeightAboveTerrain = 0.5f;
    [Tooltip("Hauteur minimale de la caméra au-dessus de la surface de l'eau.")]
    public float minHeightAboveWater = 0.45f;

    /// <summary>Current view mode.</summary>
    public ViewMode Mode { get; private set; } = ViewMode.ThirdPerson;

    /// <summary>True while this camera drives a first-person view.</summary>
    public bool IsFirstPerson => Mode == ViewMode.FirstPerson && isActiveAndEnabled;

    /// <summary>
    /// Heading of the view (degrees, world Y), updated in Update before the
    /// player moves: the movement basis and the first-person body yaw.
    /// </summary>
    public float ViewYaw => yaw;

    /// <summary>Third-person look-at pivot (world), valid after LateUpdate.</summary>
    public Vector3 FramingPivot { get; private set; }

    private Camera cam;
    private float targetSize;

    float yaw;    // view heading, degrees
    float pitch;  // view pitch, degrees, positive = looking down
    bool anglesInitialized;

    // Followed pivot: x/z exact, y smoothed (frame-rate independent).
    Vector3 pivot;
    // Over-the-shoulder blend while a weapon is charged (0..1).
    float aimBlend;
    PlayerWeapon weapon;
    float pivotYVelocity;
    bool pivotInitialized;

    float savedNearClip = -1f;
    bool fovDirty = true;
    Binoculars binoculars;
    FirstPersonBody firstPersonBody;

    // Fraction (0-1] of the wanted distance actually used (1 = no obstacle).
    private float collisionRatio = 1f;
    private float lastObstructionTime = float.NegativeInfinity;
    private readonly RaycastHit[] collisionHits = new RaycastHit[16];

    void OnEnable()
    {
        // Re-enabled (camera handed back): restart from the player.
        pivotInitialized = false;
        collisionRatio = 1f;
    }

    void OnDisable()
    {
        // Something takes the camera over: never leave it in first person
        // with a hidden head and a tiny near plane.
        EndScopeView();
        if (Mode == ViewMode.FirstPerson) SetViewMode(ViewMode.ThirdPerson);
    }

    void Awake()
    {
        cam = GetComponent<Camera>();
        // Foliage between the camera and the player fades out (shader global).
        if (GetComponent<CameraOcclusionFader>() == null) gameObject.AddComponent<CameraOcclusionFader>();
    }

    void Start()
    {
        if (target == null)
        {
            PlayerControllerCC player = PlayerRegistry.Local;
            if (player != null) target = player.transform;
            else Debug.LogWarning("[Camera] No player found: assign CameraFollow.target.");
        }

        fixedDistance = offset.magnitude;
        if (cam.orthographic)
        {
            cam.orthographicSize = defaultSize;
            targetSize = defaultSize;
        }
        else
        {
            targetSize = Mathf.Clamp(fixedDistance, minSize, maxSize);
            fixedDistance = targetSize;
        }

        if (lockZoom) ApplyZoomInstant(lockedZoomDistance);
        ApplyBaseFov();

        InitializeAngles();
        SnapToTarget();
    }

    void InitializeAngles()
    {
        if (anglesInitialized) return;
        Vector3 dir = offset.sqrMagnitude > 1e-6f ? offset.normalized : new Vector3(0f, 0.5f, -1f).normalized;
        // offset = camera position relative to the player: the view looks the other way.
        yaw = Mathf.Atan2(-dir.x, -dir.z) * Mathf.Rad2Deg;
        pitch = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(dir.y, -1f, 1f)) * Mathf.Rad2Deg, thirdPersonPitchMin, pitchMax);
        anglesInitialized = true;
    }

    /// <summary>
    /// Turns the view to look along <paramref name="forward"/> (flat) and snaps the camera there: an arrival
    /// facing the hamlet's fire, not the way the scene left the camera.
    /// </summary>
    public void LookAlong(Vector3 forward)
    {
        forward.y = 0f;
        if (forward.sqrMagnitude < 1e-4f) return;
        InitializeAngles();
        yaw = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
        SnapToTarget();
    }

    /// <summary>
    /// Places the camera on its follow position immediately (no smoothing).
    /// Call after teleporting the player (respawn...).
    /// </summary>
    public void SnapToTarget()
    {
        if (target == null) return;
        if (cam == null) cam = GetComponent<Camera>();
        InitializeAngles();
        pivotInitialized = false;
        collisionRatio = 1f;
        PlaceCamera(true);
    }

    void Update()
    {
        // Console dev ouverte = jeu en pause complète, on ne traite rien.
        if (DevConsole.Instance != null && DevConsole.Instance.IsOpen) return;

        InitializeAngles();
        HandleViewToggle();
        HandleZoomInput();
        UpdateCameraZoom();
        HandleMouseLook();
    }

    // ===== Input =====

    /// <summary>
    /// A UI is in front of the game (cursor freed by SmartCursorManager), the
    /// player is typing: the view does not react to the mouse.
    /// </summary>
    static bool IsLookBlocked()
    {
        if (UnifiedUIManager.Instance != null && UnifiedUIManager.Instance.IsShowingPanel) return true;
        if (ShopUI.Instance != null && ShopUI.Instance.IsOpen) return true;
        if (ReaderPanel.Instance != null && ReaderPanel.Instance.IsOpen) return true;
        if (UIInputUtils.IsTypingInInputField()) return true;
        return false;
    }

    void HandleViewToggle()
    {
        if (scope.active || !GameInput.Down(GameAction.ViewToggle, viewToggleKey) || IsLookBlocked()) return;
        SetViewMode(Mode == ViewMode.ThirdPerson ? ViewMode.FirstPerson : ViewMode.ThirdPerson);
    }

    /// <summary>Switches between third person and first person.</summary>
    public void SetViewMode(ViewMode mode)
    {
        if (mode == Mode) return;
        Mode = mode;
        fovDirty = true; // each view has its own field of view

        if (cam == null) cam = GetComponent<Camera>();
        FirstPersonBody body = GetFirstPersonBody();
        if (mode == ViewMode.FirstPerson)
        {
            savedNearClip = cam.nearClipPlane;
            cam.nearClipPlane = Mathf.Min(cam.nearClipPlane, firstPersonNearClip);
            if (body != null) body.SetHeadHidden(true);
        }
        else
        {
            if (savedNearClip > 0f) cam.nearClipPlane = savedNearClip;
            savedNearClip = -1f;
            if (body != null) body.SetHeadHidden(false);
            pitch = Mathf.Clamp(pitch, thirdPersonPitchMin, pitchMax);
            pivotInitialized = false;
            collisionRatio = 1f;
        }

        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
            Debug.Log($"[Camera] View mode: {mode}");
        ViewModeChanged?.Invoke(mode);
    }

    FirstPersonBody GetFirstPersonBody()
    {
        if (firstPersonBody != null || target == null) return firstPersonBody;
        firstPersonBody = target.GetComponent<FirstPersonBody>();
        if (firstPersonBody == null) firstPersonBody = target.gameObject.AddComponent<FirstPersonBody>();
        // Held torch placed in the view (lower left) while in first person.
        if (target.GetComponent<FirstPersonHeldItem>() == null) target.gameObject.AddComponent<FirstPersonHeldItem>();
        return firstPersonBody;
    }

    // ===== Scope view (binoculars) =====

    /// <summary>Third-person state kept while the binoculars borrow the first-person view.</summary>
    struct ScopeState
    {
        public bool active, fromThirdPerson;
        public float yaw, pitch, fixedDistance, targetSize, collisionRatio, lastObstructionTime, pivotYVelocity;
        public Vector3 pivot;
        public bool pivotInitialized;
    }
    ScopeState scope;

    /// <summary>Downward tilt (degrees) of the scope view taken from a third-person camera.</summary>
    const float ScopeLookDownDegrees = 5f;

    /// <summary>True while the binoculars hold the view (<see cref="BeginScopeView"/>).</summary>
    public bool InScopeView => scope.active;

    /// <summary>
    /// Binoculars: looks through the player's eyes. From third person, the view keeps the camera's heading,
    /// nearly level (the orbit looks down at the player, not at the distance), and the third-person state is
    /// kept for <see cref="EndScopeView"/>. Already in first person: nothing changes.
    /// </summary>
    public void BeginScopeView()
    {
        if (scope.active || target == null) return;
        InitializeAngles();
        scope = new ScopeState
        {
            active = true,
            fromThirdPerson = Mode == ViewMode.ThirdPerson,
            yaw = yaw, pitch = pitch, fixedDistance = fixedDistance, targetSize = targetSize,
            collisionRatio = collisionRatio, lastObstructionTime = lastObstructionTime,
            pivot = pivot, pivotYVelocity = pivotYVelocity, pivotInitialized = pivotInitialized
        };
        if (!scope.fromThirdPerson) return;
        Vector3 forward = transform.forward;
        if (new Vector2(forward.x, forward.z).sqrMagnitude > 1e-6f) yaw = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
        pitch = ScopeLookDownDegrees;
        SetViewMode(ViewMode.FirstPerson);
    }

    /// <summary>Back to the exact third-person view of <see cref="BeginScopeView"/> (angles, distance, pivot).</summary>
    public void EndScopeView()
    {
        if (!scope.active) return;
        ScopeState s = scope;
        scope = default;
        if (!s.fromThirdPerson) return;
        SetViewMode(ViewMode.ThirdPerson);
        yaw = s.yaw;
        pitch = s.pitch;
        fixedDistance = s.fixedDistance;
        targetSize = s.targetSize;
        collisionRatio = s.collisionRatio;
        lastObstructionTime = s.lastObstructionTime;
        pivot = s.pivot;
        pivotYVelocity = s.pivotYVelocity;
        pivotInitialized = s.pivotInitialized;   // UpdatePivot snaps anyway if the player moved far
        if (target != null) PlaceCamera(false);
    }

    void HandleMouseLook()
    {
        if (IsLookBlocked()) return;

        if (Mode == ViewMode.FirstPerson)
        {
            yaw += Input.GetAxis("Mouse X") * yawSensitivity * firstPersonSensitivity * MouseSensitivity;
            pitch -= Input.GetAxis("Mouse Y") * pitchSensitivity * firstPersonSensitivity * MouseSensitivity;
            pitch = Mathf.Clamp(pitch, firstPersonPitchMin, firstPersonPitchMax);
        }
        else if (enableMouseLook && (!orbitRequiresRightClick || Input.GetMouseButton(1)))
        {
            // Free look: the cursor is locked in game, the mouse always orbits.
            yaw += Input.GetAxis("Mouse X") * yawSensitivity * MouseSensitivity;
            pitch -= Input.GetAxis("Mouse Y") * pitchSensitivity * MouseSensitivity;
            pitch = Mathf.Clamp(pitch, thirdPersonPitchMin, pitchMax);
        }
        HandlePadLook();
        yaw = Mathf.Repeat(yaw, 360f);
    }

    // Pad right stick (GameInput): degrees per second at full tilt, times the options' stick sensitivity.
    const float PadYawSpeed = 180f, PadPitchSpeed = 110f;
    const float PadFirstPersonYawSpeed = 150f, PadFirstPersonPitchSpeed = 100f;
    /// <summary>LT held (aiming): finer stick.</summary>
    const float PadAimFactor = 0.45f;
    /// <summary>One LB / RB press, in mouse-wheel units (a notch is about 0.1).</summary>
    const float PadZoomTick = 0.2f;

    void HandlePadLook()
    {
        Vector2 stick = GameInput.Look();
        if (stick == Vector2.zero) return;
        bool firstPerson = Mode == ViewMode.FirstPerson;
        float k = GameInput.LookSensitivity * Time.unscaledDeltaTime * (GameInput.PadHeld(GameAction.Aim) ? PadAimFactor : 1f);
        yaw += stick.x * (firstPerson ? PadFirstPersonYawSpeed : PadYawSpeed) * k;
        pitch -= stick.y * (firstPerson ? PadFirstPersonPitchSpeed : PadPitchSpeed) * k;   // as the mouse: up looks up
        pitch = firstPerson ? Mathf.Clamp(pitch, firstPersonPitchMin, firstPersonPitchMax)
                            : Mathf.Clamp(pitch, thirdPersonPitchMin, pitchMax);
    }

    void HandleZoomInput()
    {
        if (!enableZoom || lockZoom || Mode == ViewMode.FirstPerson) return;
        if (UnifiedUIManager.Instance != null && UnifiedUIManager.Instance.IsBlockingGameplay()) return;

        float scrollInput = Input.GetAxis("Mouse ScrollWheel")
                            + GameInput.PadWheel(GameAction.ZoomIn, GameAction.ZoomOut) * PadZoomTick;
        if (scrollInput != 0f)
        {
            float speed = zoomSpeed * (cam.orthographic ? 1f : perspectiveZoomSpeedMultiplier);
            targetSize = Mathf.Clamp(targetSize - scrollInput * speed, minSize, maxSize);
        }

        if (Input.GetKeyDown(KeyCode.R)) ResetZoom();
    }

    void UpdateCameraZoom()
    {
        float k = 1f - Mathf.Exp(-zoomSmoothness * Time.deltaTime);
        if (cam.orthographic) cam.orthographicSize = Mathf.Lerp(cam.orthographicSize, targetSize, k);
        else fixedDistance = Mathf.Lerp(fixedDistance, targetSize, k);
    }

    // ===== Placement =====

    void LateUpdate()
    {
        // Also re-applied when something else wrote the FOV (a loaded save restores
        // the camera's FOV of the moment it was saved).
        if (fovDirty || (cam != null && !cam.orthographic && !Mathf.Approximately(cam.fieldOfView, ViewFov)))
            ApplyBaseFov();
        if (target == null)
        {
            // Target gone (scene reload, menu then network game): follow the local player again.
            PlayerControllerCC player = PlayerRegistry.Local;
            if (player == null) return;
            target = player.transform;
            PlaceCamera(true);
            return;
        }
        PlaceCamera(false);
    }

    void PlaceCamera(bool snap)
    {
        Quaternion rotation = Quaternion.Euler(pitch, yaw, 0f);
        // Kept for the save system (camera direction from the player).
        offset = rotation * Vector3.back * Mathf.Max(fixedDistance, 0.01f);

        if (Mode == ViewMode.FirstPerson)
        {
            FirstPersonBody body = GetFirstPersonBody();
            Vector3 eye = body != null ? body.GetEyePosition() : target.position + Vector3.up * framingHeight;
            float lookDown = Mathf.Max(0f, Mathf.Sin(pitch * Mathf.Deg2Rad));
            eye += Quaternion.Euler(0f, yaw, 0f) * Vector3.forward * (firstPersonLookDownForward * lookDown);
            transform.SetPositionAndRotation(eye, rotation);
            FramingPivot = eye;
            return;
        }

        UpdatePivot(snap);
        FramingPivot = pivot;

        // Aiming a charged weapon: over the shoulder, a bit closer, so the
        // screen centre (where the shot goes) shows the target, not the player.
        float aimTarget = IsAimingWeapon() ? 1f : 0f;
        aimBlend = snap ? aimTarget : Mathf.MoveTowards(aimBlend, aimTarget, aimBlendSpeed * Time.deltaTime);
        float eased = aimBlend * aimBlend * (3f - 2f * aimBlend);
        Vector3 center = ShoulderCenter(rotation, eased);
        float distance = fixedDistance * Mathf.Lerp(1f, aimDistanceFactor, eased);

        Vector3 desired = center + rotation * Vector3.back * distance;
        if (useBoundaries)
        {
            desired.x = Mathf.Clamp(desired.x, minX, maxX);
            desired.z = Mathf.Clamp(desired.z, minZ, maxZ);
        }

        Vector3 position = ApplyCollision(center, desired, snap);
        // Collision / terrain clamps may move the camera off the orbit: keep the centre framed.
        Vector3 toPivot = center - position;
        Quaternion finalRotation = toPivot.sqrMagnitude > 1e-6f
            ? Quaternion.LookRotation(toPivot, Vector3.up)
            : rotation;
        transform.SetPositionAndRotation(position, finalRotation);
    }

    bool IsAimingWeapon()
    {
        if (target == null) return false;
        if (weapon == null) weapon = target.GetComponent<PlayerWeapon>();
        return weapon != null && weapon.Charge > 0f;
    }

    // Pivot shifted to the right of the view, never through a wall beside the head.
    Vector3 ShoulderCenter(Quaternion rotation, float blend)
    {
        if (blend <= 0f || aimShoulderOffset <= 0f) return pivot;
        Vector3 right = rotation * Vector3.right;
        right.y = 0f;
        if (right.sqrMagnitude < 1e-6f) return pivot;
        right.Normalize();
        float side = aimShoulderOffset * blend;
        float free = side;
        int count = Physics.SphereCastNonAlloc(pivot, collisionRadius, right, collisionHits, side,
                                               collisionMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = collisionHits[i];
            if (hit.distance <= 0f || hit.distance >= free || IsIgnoredByCollision(hit.collider)) continue;
            free = hit.distance;
        }
        return pivot + right * free;
    }

    void UpdatePivot(bool snap)
    {
        Vector3 wanted = target.position + Vector3.up * framingHeight;
        if (snap || !pivotInitialized || (wanted - pivot).sqrMagnitude > teleportSnapDistance * teleportSnapDistance)
        {
            pivot = wanted;
            pivotYVelocity = 0f;
            pivotInitialized = true;
            return;
        }
        // Horizontal: exact (no lag that would vary with the frame time).
        // Vertical: critically damped, frame-rate independent.
        float y = Mathf.SmoothDamp(pivot.y, wanted.y, ref pivotYVelocity, verticalSmoothTime,
                                   Mathf.Infinity, Time.deltaTime);
        pivot = new Vector3(wanted.x, y, wanted.z);
    }

    // ===== Collision caméra =====

    // Shortens the pivot -> camera distance when scenery is in the way, then
    // keeps a minimum height above the terrain and the water.
    // snap = true: no smoothing of the recovery (initial placement).
    Vector3 ApplyCollision(Vector3 center, Vector3 idealPosition, bool snap)
    {
        if (!enableCollision || target == null) return idealPosition;

        Vector3 toCamera = idealPosition - center;
        float desiredDistance = toCamera.magnitude;
        if (desiredDistance < 0.001f) return idealPosition;
        Vector3 direction = toCamera / desiredDistance;

        float allowedDistance = GetUnobstructedDistance(center, direction, desiredDistance);
        float allowedRatio = allowedDistance / desiredDistance;

        // Closer: instantly (never a frame inside the scenery). Back out:
        // after a short delay, slowly, easing in.
        if (snap || allowedRatio <= collisionRatio)
        {
            if (allowedRatio < 0.999f) lastObstructionTime = Time.time;
            collisionRatio = allowedRatio;
        }
        else if (Time.time - lastObstructionTime >= collisionRecoverDelay)
        {
            float remaining = (allowedRatio - collisionRatio) * desiredDistance; // meters
            float easedSpeed = Mathf.Lerp(collisionRecoverMetersPerSecond,
                Mathf.Min(collisionRecoverMetersPerSecond, remaining * 2f), collisionRecoverEase);
            easedSpeed = Mathf.Max(easedSpeed, 0.1f);
            collisionRatio = Mathf.MoveTowards(collisionRatio, allowedRatio,
                easedSpeed * Time.deltaTime / Mathf.Max(desiredDistance, 1f));
        }

        Vector3 position = center + direction * (desiredDistance * collisionRatio);
        return ClampAboveWater(ClampAboveTerrain(position));
    }

    // Free distance from the pivot along the direction (SphereCast).
    float GetUnobstructedDistance(Vector3 origin, Vector3 direction, float maxDistance)
    {
        int count = Physics.SphereCastNonAlloc(origin, collisionRadius, direction,
            collisionHits, maxDistance, collisionMask, QueryTriggerInteraction.Ignore);

        float closest = maxDistance;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = collisionHits[i];
            // distance 0 = collider already overlapping the pivot (player capsule...).
            if (hit.distance <= 0f || hit.distance >= closest) continue;
            if (IsIgnoredByCollision(hit.collider)) continue;
            closest = hit.distance;
        }
        return Mathf.Clamp(closest, Mathf.Min(minCollisionDistance, maxDistance), maxDistance);
    }

    // Characters (player, companion, NPCs, creatures) are never scenery.
    bool IsIgnoredByCollision(Collider col)
    {
        if (col.transform.IsChildOf(target)) return true;
        if (col is CharacterController) return true;
        if (col.GetComponentInParent<NPC>() != null) return true;
        if (col.GetComponentInParent<CompanionController>() != null) return true;
        if (col.GetComponentInParent<CreatureBrain>() != null) return true;
        return false;
    }

    // Safety net: the camera stays above the terrain under it (several tiles).
    Vector3 ClampAboveTerrain(Vector3 position)
    {
        foreach (Terrain terrain in Terrain.activeTerrains)
        {
            Vector3 origin = terrain.transform.position;
            Vector3 size = terrain.terrainData.size;
            if (position.x < origin.x || position.x > origin.x + size.x ||
                position.z < origin.z || position.z > origin.z + size.z)
                continue;

            float minY = terrain.SampleHeight(position) + origin.y + minHeightAboveTerrain;
            if (position.y < minY) position.y = minY;
            break;
        }
        return position;
    }

    // Water has no collider: keep the camera of a swimming player above it.
    Vector3 ClampAboveWater(Vector3 position)
    {
        if (!WaterLevel.Covers(position)) return position;
        float minY = WaterLevel.Height + minHeightAboveWater;
        if (position.y < minY) position.y = minY;
        return position;
    }

    // ===== Field of view =====

    /// <summary>Field of view of the current view: the player's setting in first person, fixed in third person.</summary>
    public float ViewFov => Mode == ViewMode.FirstPerson
        ? HorizontalToVerticalFov(BaseFov, FovReferenceAspect)
        : Mathf.Clamp(defaultFov, 1f, 179f);

    /// <summary>Vertical FOV (what Camera.fieldOfView takes) giving <paramref name="horizontalDegrees"/> at <paramref name="aspect"/>.</summary>
    public static float HorizontalToVerticalFov(float horizontalDegrees, float aspect)
    {
        float halfH = Mathf.Clamp(horizontalDegrees, 1f, 179f) * 0.5f * Mathf.Deg2Rad;
        return 2f * Mathf.Atan(Mathf.Tan(halfH) / Mathf.Max(aspect, 0.01f)) * Mathf.Rad2Deg;
    }

    // Applies the view's FOV, unless the binoculars are zooming (they own
    // the FOV meanwhile and restore what they captured): retried each frame.
    void ApplyBaseFov()
    {
        if (cam == null) cam = GetComponent<Camera>();
        if (cam == null || cam.orthographic) { fovDirty = false; return; }
        if (binoculars == null && target != null) binoculars = target.GetComponent<Binoculars>();
        if (binoculars != null && binoculars.IsZooming) { fovDirty = true; return; }
        cam.fieldOfView = ViewFov;
        fovDirty = false;
    }

    // ===== Zoom =====

    public void ResetZoom()
    {
        targetSize = lockZoom ? lockedZoomDistance : defaultSize;
    }

    // Instant zoom (no transition). Ignored when the zoom is locked
    // (e.g. zoom restored from a save).
    public void SetZoomInstant(float size)
    {
        // Loading a save restores the FOV it stored just before calling this:
        // the player's setting (options) wins over the saved value.
        fovDirty = true;
        ApplyZoomInstant(lockZoom ? lockedZoomDistance : size);
    }

    void ApplyZoomInstant(float size)
    {
        if (cam == null) cam = GetComponent<Camera>();
        targetSize = lockZoom ? size : Mathf.Clamp(size, minSize, maxSize);
        if (cam.orthographic)
            cam.orthographicSize = targetSize;
        else
            fixedDistance = targetSize;
    }
}
