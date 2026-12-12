using UnityEngine;
using UnityEngine.Serialization;

/// <summary>
/// Permet au joueur de monter dans la navette (touche E quand proche) et de la
/// piloter. Modele de vol inspire de DyingStar (Spaceship.gd) :
///   - moteur ON : sustentation (hover) qui annule la gravite -> la navette
///     tient son altitude sans input ; moteur OFF : elle tombe ;
///   - poussee le long des axes propres de la navette, vitesse max par axe ;
///   - flight assist : un axe relache est ramene au repos (desactivable = derive) ;
///   - souris / roulis = consigne de VITESSE angulaire (rate command) ;
///   - frein, limiteur de vitesse, regulateur, vue libre.
///
/// Schema de touches (AZERTY, KeyCode = caractere vu) : voir ShuttleControls.
/// Logique de vol pure : ShuttleFlightModel. Limiteur / regulateur :
/// ShuttleSpeedControl. Camera : ShuttleChaseCamera. HUD : ShuttleFlightHud.
///
/// A poser sur le GO de la navette. Auto-detecte le joueur a portee, masque
/// le PlayerControllerCC pendant le pilotage et desactive la CameraFollow
/// (chase cam manuelle). Au F, restaure tout et repositionne le joueur a cote.
/// </summary>
[RequireComponent(typeof(Collider))]
public class ShuttlePilot : MonoBehaviour
{
    [Header("Touches & souris")]
    public ShuttleControls controls = new ShuttleControls();

    [Header("Detection joueur")]
    [Tooltip("Rayon du trigger d'entree (metres).")]
    public float interactionRadius = 4f;

    [Header("Vol — moteur & gravite")]
    [Tooltip("Mode atmospherique : gravite ON. Decoche pour un pur espace 6DoF sans gravite.")]
    public bool atmosphericMode = true;

    [Tooltip("Sustentation (DyingStar) : moteur ON, une force annule exactement la gravite, " +
        "la navette tient son altitude sans input. Decoche pour voler 'comme un avion' " +
        "avec la portance ci-dessous.")]
    public bool hoverAssist = true;

    [Tooltip("Portance (m/s2 par m/s de vitesse avant). Utilisee seulement si la sustentation " +
        "est inactive (decochee ou moteur coupe : la navette plane).")]
    public float liftCoefficient = 1.5f;

    [Tooltip("Le moteur demarre automatiquement en montant a bord.")]
    public bool startEngineOnBoard = true;

    [Header("Vol — propulseurs (m/s2, independant de la masse)")]
    [FormerlySerializedAs("mainThrust")]
    [Tooltip("Acceleration avant/arriere (Z/S).")]
    public float forwardAcceleration = 30f;

    [FormerlySerializedAs("strafeThrust")]
    [Tooltip("Acceleration laterale (Q/D).")]
    public float strafeAcceleration = 15f;

    [Tooltip("Acceleration verticale (Espace/Ctrl), en plus de la sustentation.")]
    public float liftAcceleration = 18f;

    [Header("Vol — flight assist")]
    [Tooltip("Flight assist actif en montant a bord (basculable en vol).")]
    public bool flightAssistOnBoard = true;

    [Tooltip("Deceleration max (m/s2) pour ramener au repos un axe relache (et sous le frein). " +
        "Plus haut = s'arrete plus vite.")]
    public float assistDeceleration = 12f;

    [Tooltip("Raideur de l'assist pres du repos (1/s). Trop haut = tremblement a l'arret.")]
    public float assistResponse = 1.5f;

    [Header("Vol — rotation (rate command)")]
    [Tooltip("Vitesse de tangage max (deg/s) demandee par la souris.")]
    public float maxPitchRate = 60f;
    [Tooltip("Vitesse de lacet max (deg/s) demandee par la souris.")]
    public float maxYawRate = 45f;
    [Tooltip("Vitesse de roulis max (deg/s) des touches A/E.")]
    public float maxRollRate = 90f;
    [Tooltip("Acceleration angulaire (deg/s2) pour atteindre / quitter la vitesse demandee. " +
        "Plus haut = plus nerveux, plus bas = navette lourde.")]
    public float angularAcceleration = 180f;

    [Header("Vol — frottements")]
    [Tooltip("Frottement de l'air (Rigidbody.linearDamping). 0 = espace pur.")]
    public float linearDamping = 0.3f;

    [Tooltip("Amortissement angulaire, utile moteur coupe (sinon la rotation est pilotee).")]
    public float angularDamping = 1.5f;

    [Header("Vitesse — limiteur / regulateur")]
    public ShuttleSpeedControl speedControl = new ShuttleSpeedControl();

    [Header("Camera de pilotage")]
    public ShuttleChaseCamera chaseCamera = new ShuttleChaseCamera();

    [Header("HUD")]
    [Tooltip("Affiche le petit tableau de bord (vitesse, moteur, assist, limiteur) pendant le pilotage.")]
    public bool showFlightHud = true;

    [Header("Sortie")]
    [Tooltip("Distance au joueur (a cote de la navette) au moment de la sortie.")]
    public float dismountOffset = 2f;

    [Header("Billboard prompt")]
    [Tooltip("Nom affiche dans le billboard 3D au-dessus de la navette.")]
    public string displayName = "Navette";

    [Tooltip("Hauteur du billboard au-dessus de la navette.")]
    public float billboardHeight = 3.5f;

    [Tooltip("Taille de la police du billboard.")]
    public float billboardFontSize = 4f;

    SphereCollider triggerCol;
    bool playerInRange;
    bool piloting;

    GameObject billboardGo;
    TMPro.TextMeshPro billboardText;
    Rigidbody rb;
    // Bloque les inputs de vol tant que keyEnter (= E par defaut, conflit
    // avec keyRollRight) n'a pas ete relachee apres l'entree.
    bool waitingForEnterKeyRelease;

    // Etat de vol
    bool engineOn;
    bool flightAssistOn;
    bool gameplayBlocked;
    // Input lu en Update, applique en FixedUpdate (Rigidbody pilote au pas physique).
    ShuttleFlightInput pilotInput;
    float lastThrustShare;

    PlayerControllerCC playerCtrl;
    GameObject playerGo;
    CameraFollow camFollow;
    Transform savedCamTarget;
    bool savedMouseLook;
    // SmartCursorManager peut etre desactive pendant le pilotage pour
    // garder le curseur freelock (locked+invisible) en permanence, sans
    // qu'il essaie de le restaurer chaque frame.
    SmartCursorManager savedCursorMgr;

    public bool IsPiloting => piloting;
    public bool EngineOn => engineOn;

    void Awake()
    {
        // SphereCollider trigger pour la detection d'entree. Le mesh collider
        // existant garde son role de collision physique.
        triggerCol = gameObject.AddComponent<SphereCollider>();
        triggerCol.isTrigger = true;
        triggerCol.radius = interactionRadius;

        // Force le(s) MeshCollider(s) en convex : Unity n'autorise pas les
        // concave MeshColliders sur un Rigidbody dynamique.
        foreach (var mc in GetComponentsInChildren<MeshCollider>(true))
        {
            if (!mc.convex) mc.convex = true;
        }

        rb = GetComponent<Rigidbody>();
        if (rb == null) rb = gameObject.AddComponent<Rigidbody>();
        ApplyRigidbodySettings();
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.Continuous;
        // Pause physique tant qu'on ne pilote pas, sinon la navette
        // pourrait deriver toute seule.
        rb.isKinematic = true;

        BuildBillboard();
    }

    void ApplyRigidbodySettings()
    {
        rb.useGravity = atmosphericMode;
        rb.linearDamping = linearDamping;
        rb.angularDamping = angularDamping;
    }

    void BuildBillboard()
    {
        // Billboard 3D TMP au-dessus de la navette, style NPCNameDisplay.
        // PAS de SetParent : la navette peut avoir un scale non-uniforme ;
        // on suit sa position chaque frame dans LateUpdate.
        billboardGo = new GameObject($"{gameObject.name}_Billboard");
        billboardGo.transform.position = transform.position + Vector3.up * billboardHeight;
        billboardGo.transform.localScale = Vector3.one;
        billboardText = billboardGo.AddComponent<TMPro.TextMeshPro>();
        billboardText.fontSize = billboardFontSize;
        billboardText.alignment = TMPro.TextAlignmentOptions.Center;
        billboardText.color = Color.white;
        billboardText.fontStyle = TMPro.FontStyles.Bold;
        billboardText.outlineWidth = 0.2f;
        billboardText.outlineColor = Color.black;
        billboardText.text = $"{displayName}\n[{controls.keyEnter}] Piloter";
        billboardGo.SetActive(false);
    }

    // ===================== Input (Update) =====================

    void Update()
    {
        gameplayBlocked = IsGameplayBlocked();
        if (gameplayBlocked)
        {
            // Un panel ouvert prend tous les controles : input neutre.
            pilotInput = ShuttleFlightInput.Neutral;
            return;
        }

        if (!piloting)
        {
            if (playerInRange)
            {
                ShowPrompt();
                if (Input.GetKeyDown(controls.keyEnter)) EnterShuttle();
            }
            return;
        }

        if (Input.GetKeyDown(controls.keyExit))
        {
            ExitShuttle();
            return;
        }

        // Conflit E (entree) / E (roulis droit) : tant que la touche d'entree
        // n'est pas relachee, on ignore les inputs de vol.
        if (waitingForEnterKeyRelease)
        {
            if (Input.GetKey(controls.keyEnter))
            {
                pilotInput = ShuttleFlightInput.Neutral;
                return;
            }
            waitingForEnterKeyRelease = false;
        }

        HandleSystemKeys();
        pilotInput = controls.ReadFlightInput(Time.deltaTime);
    }

    static bool IsGameplayBlocked()
    {
        if (UIInputUtils.IsTypingInInputField()) return true;
        if (DevConsole.Instance != null && DevConsole.Instance.IsOpen) return true;
        if (UnifiedUIManager.Instance != null && UnifiedUIManager.Instance.IsBlockingGameplay()) return true;
        return false;
    }

    void HandleSystemKeys()
    {
        if (Input.GetKeyDown(controls.keyEngine))
        {
            SetEngine(!engineOn);
            Notify(engineOn ? "Moteur demarre" : "Moteur coupe");
        }

        if (Input.GetKeyDown(controls.keyFlightAssist))
        {
            flightAssistOn = !flightAssistOn;
            Notify(flightAssistOn ? "Flight assist ON" : "Flight assist OFF (derive)");
        }

        if (Input.GetKeyDown(controls.keySpeedControl))
        {
            if (controls.CruiseModifierHeld)
            {
                bool wasOn = speedControl.CruiseOn;
                if (speedControl.ToggleCruise(ForwardSpeed))
                    Notify(wasOn ? "Regulateur OFF" : $"Regulateur {speedControl.SetSpeed * 3.6f:0} km/h");
                else
                    Notify("Regulateur : trop lent pour l'activer");
            }
            else
            {
                speedControl.ToggleLimiter();
                Notify(speedControl.LimiterOn ? $"Limiteur {speedControl.SetSpeed * 3.6f:0} km/h" : "Limiteur OFF");
            }
        }

        int notches = ShuttleControls.ScrollNotches;
        if (notches != 0) speedControl.AdjustSetSpeed(notches);
    }

    float ForwardSpeed => rb != null ? Vector3.Dot(rb.linearVelocity, transform.forward) : 0f;

    // ===================== Physique (FixedUpdate) =====================

    void FixedUpdate()
    {
        if (!piloting || rb == null || rb.isKinematic) return;

        ShuttleFlightInput input = pilotInput;
        Quaternion frame = rb.rotation;
        Quaternion toLocal = Quaternion.Inverse(frame);
        Vector3 localVelocity = toLocal * rb.linearVelocity;

        // Avant le return moteur coupe : un moteur coupe annule le regulateur.
        bool holdForward = speedControl.ApplyCruise(ref input, localVelocity.z, engineOn);
        bool hovering = engineOn && hoverAssist && rb.useGravity;

        if (engineOn)
        {
            // Sustentation : annule exactement la gravite.
            if (hovering) rb.AddForce(-Physics.gravity, ForceMode.Acceleration);

            Vector3 axisAccel = new Vector3(strafeAcceleration, liftAcceleration, forwardAcceleration);
            Vector3 localAccel = ShuttleFlightModel.ThrusterAcceleration(input, localVelocity, axisAccel,
                speedControl.TopSpeed, speedControl.taper, flightAssistOn,
                assistDeceleration, assistResponse, holdForward);
            rb.AddForce(frame * localAccel, ForceMode.Acceleration);

            // Rotation : rate command (on pilote directement la vitesse angulaire).
            Vector3 maxRates = new Vector3(maxPitchRate, maxYawRate, maxRollRate);
            Vector3 target = ShuttleFlightModel.TargetAngularVelocity(input, maxRates);
            Vector3 localSpin = ShuttleFlightModel.AngularStep(toLocal * rb.angularVelocity, target,
                angularAcceleration * Mathf.Deg2Rad, Time.fixedDeltaTime);
            rb.angularVelocity = frame * localSpin;

            lastThrustShare = input.ThrustShare;
        }
        else
        {
            lastThrustShare = 0f;
        }

        // Portance aerodynamique (mode "avion") : seulement sans sustentation.
        if (atmosphericMode && !hovering)
        {
            float lift = ShuttleFlightModel.LiftAcceleration(Vector3.Dot(rb.linearVelocity, transform.forward), liftCoefficient);
            if (lift > 0f) rb.AddForce(Vector3.up * lift, ForceMode.Acceleration);
        }
    }

    void SetEngine(bool on)
    {
        engineOn = on;
        if (!on) speedControl.Cancel();
    }

    // ===================== Camera / billboard / HUD =====================

    void LateUpdate()
    {
        if (billboardGo != null && billboardGo.activeSelf)
        {
            billboardGo.transform.position = transform.position + Vector3.up * billboardHeight;
            if (Camera.main != null)
                billboardGo.transform.rotation = Quaternion.LookRotation(billboardGo.transform.position - Camera.main.transform.position);
        }

        if (piloting && Camera.main != null)
        {
            bool freeLook = !gameplayBlocked && controls.FreeLookHeld;
            Vector2 mouse = gameplayBlocked ? Vector2.zero : ShuttleControls.MouseDelta;
            chaseCamera.Tick(Camera.main.transform, transform, freeLook, mouse, Time.deltaTime);
        }
    }

    void OnGUI()
    {
        if (!piloting || !showFlightHud || gameplayBlocked || rb == null) return;
        ShuttleFlightHud.Draw(rb.linearVelocity.magnitude, engineOn, flightAssistOn, speedControl, lastThrustShare);
    }

    static void Notify(string message)
    {
        var notifications = NotificationManager.Instance;
        if (notifications != null) notifications.ShowInfo(message);
    }

    // ===================== Entree / sortie =====================

    void OnTriggerEnter(Collider other)
    {
        if (other.transform.root.CompareTag("Player"))
            playerInRange = true;
    }

    void OnTriggerExit(Collider other)
    {
        if (other.transform.root.CompareTag("Player"))
        {
            playerInRange = false;
            HidePrompt();
        }
    }

    void EnterShuttle()
    {
        if (piloting) return;
        var playerObj = GameObject.FindGameObjectWithTag("Player");
        if (playerObj == null) return;
        playerGo = playerObj;
        playerCtrl = playerObj.GetComponent<PlayerControllerCC>();

        // Stop le joueur et le rend invisible.
        if (playerCtrl != null) playerCtrl.EnableControls(false);
        SetPlayerVisible(false);

        // Desactive CameraFollow pour prendre le controle manuel (chase cam
        // qui tourne AVEC la navette).
        camFollow = Camera.main != null ? Camera.main.GetComponent<CameraFollow>() : null;
        if (camFollow != null)
        {
            savedCamTarget = camFollow.target;
            savedMouseLook = camFollow.enableMouseLook;
            camFollow.enabled = false;
        }
        chaseCamera.ResetView();

        if (rb != null)
        {
            rb.isKinematic = false;
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            ApplyRigidbodySettings();
        }

        // Curseur freelock : locked + invisible.
        savedCursorMgr = FindFirstObjectByType<SmartCursorManager>();
        if (savedCursorMgr != null) savedCursorMgr.enabled = false;
        Cursor.visible = false;
        Cursor.lockState = CursorLockMode.Locked;

        SetEngine(startEngineOnBoard);
        flightAssistOn = flightAssistOnBoard;
        pilotInput = ShuttleFlightInput.Neutral;

        piloting = true;
        CameraShake.GroundImpulsesMuted = true; // en vol, les pas des creatures ne secouent pas la camera
        // E = entree ET roulis droit : on attend qu'elle soit relachee.
        waitingForEnterKeyRelease = true;
        HidePrompt();
        Debug.Log($"[Shuttle] Entree pilot mode — {controls.keyExit} pour sortir.");
    }

    void ExitShuttle()
    {
        if (!piloting) return;
        CameraShake.GroundImpulsesMuted = false;

        // Repositionne le joueur a cote de la navette, sur l'aile droite.
        if (playerGo != null)
        {
            Vector3 outPos = transform.position + transform.right * dismountOffset;
            outPos.y += 1f; // pas de spawn en plein cockpit
            var cc = playerGo.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            playerGo.transform.position = outPos;
            if (cc != null) cc.enabled = true;
            SetPlayerVisible(true);
        }
        if (playerCtrl != null) playerCtrl.EnableControls(true);

        if (camFollow != null)
        {
            camFollow.enabled = true;
            camFollow.target = savedCamTarget;
            camFollow.enableMouseLook = savedMouseLook;
        }

        // Repasse la physique en kinematic : la navette reste au repos.
        if (rb != null)
        {
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            rb.isKinematic = true;
        }

        if (savedCursorMgr != null) savedCursorMgr.enabled = true;

        SetEngine(false);
        pilotInput = ShuttleFlightInput.Neutral;
        lastThrustShare = 0f;
        piloting = false;
        Debug.Log("[Shuttle] Sortie pilot mode.");
    }

    void SetPlayerVisible(bool visible)
    {
        if (playerGo == null) return;
        foreach (var r in playerGo.GetComponentsInChildren<Renderer>(true))
            r.enabled = visible;
    }

    void ShowPrompt()
    {
        if (billboardGo != null && !billboardGo.activeSelf)
            billboardGo.SetActive(true);
    }

    void HidePrompt()
    {
        if (billboardGo != null && billboardGo.activeSelf)
            billboardGo.SetActive(false);
    }

    void OnDisable()
    {
        // Securite : si le composant est desactive pendant le pilotage,
        // on rend le joueur visible.
        if (piloting) ExitShuttle();
    }

    void OnDestroy()
    {
        if (billboardGo != null) Destroy(billboardGo);
    }
}
