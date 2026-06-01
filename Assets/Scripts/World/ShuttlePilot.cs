using UnityEngine;

/// <summary>
/// Permet au joueur de monter dans la navette (touche E quand proche) et
/// de la piloter en 6DoF (style espace, sans gravite).
///
/// Conventions clavier AZERTY (que le joueur voit). Unity lit la position
/// physique de la touche, donc les KeyCode mappent bien :
///   - Espace        : strafe haut
///   - Ctrl gauche   : strafe bas
///   - A (KeyCode.Q) : roulis gauche
///   - E             : roulis droit (et touche d'entree quand a l'arret)
///   - Q (KeyCode.A) : strafe gauche
///   - D             : strafe droit
///   - Z (KeyCode.W) : avancer
///   - S             : reculer
///   - F             : sortir de la navette
///
/// A poser sur le GO de la navette. Auto-detecte le joueur a portee, masque
/// le PlayerControllerCC pendant le pilotage, et retargete la CameraFollow
/// sur la navette. Au F, restaure tout et repositionne le joueur a cote.
/// </summary>
[RequireComponent(typeof(Collider))]
public class ShuttlePilot : MonoBehaviour
{
    [Header("Touches (AZERTY par defaut, modifiable)")]
    public KeyCode keyEnter = KeyCode.E;
    public KeyCode keyExit = KeyCode.F;
    public KeyCode keyForward = KeyCode.Z;
    public KeyCode keyBackward = KeyCode.S;
    public KeyCode keyStrafeLeft = KeyCode.Q;
    public KeyCode keyStrafeRight = KeyCode.D;
    public KeyCode keyStrafeUp = KeyCode.Space;
    public KeyCode keyStrafeDown = KeyCode.LeftControl;
    public KeyCode keyRollLeft = KeyCode.A;
    public KeyCode keyRollRight = KeyCode.E;
    [Tooltip("Frein spatial : annule progressivement la vitesse lineaire ET angulaire.")]
    public KeyCode keySpaceBrake = KeyCode.LeftShift;

    [Header("Detection joueur")]
    [Tooltip("Rayon du trigger d'entree (metres).")]
    public float interactionRadius = 4f;

    [Header("Vol — physique realiste (forces + inertie)")]
    [Tooltip("Mode atmospherique : gravite ON + portance proportionnelle a la " +
        "vitesse avant. Tu dois avancer pour rester en altitude (comme un avion). " +
        "Decoche pour un pur espace 6DoF sans gravite.")]
    public bool atmosphericMode = true;

    [Tooltip("Coefficient de portance (multiplie par la vitesse avant). " +
        "Regle pour qu'a vitesse de croisiere la portance compense la gravite.")]
    public float liftCoefficient = 1.5f;

    [Tooltip("Poussee principale du moteur avant/arriere (Z/S) en N.")]
    public float mainThrust = 30f;

    [Tooltip("Poussee laterale (Q/D et Espace/Ctrl) en N.")]
    public float strafeThrust = 15f;

    [Tooltip("Couple de tangage (souris haut/bas) en Nm.")]
    public float pitchTorque = 4f;

    [Tooltip("Couple de lacet (souris gauche/droite) en Nm.")]
    public float yawTorque = 4f;

    [Tooltip("Couple de roulis (A/E) en Nm.")]
    public float rollTorque = 6f;

    [Tooltip("Amortissement lineaire (0 = espace pur sans frottement, 0.5 = un peu de stabilisation).")]
    public float linearDamping = 0.3f;

    [Tooltip("Amortissement angulaire (1 = la rotation se stabilise, 0 = continue indefiniment).")]
    public float angularDamping = 1.5f;

    [Tooltip("Lerp factor du space brake (0.1 = freinage doux, 0.5 = brusque). Applique a v et omega.")]
    [Range(0.05f, 1f)] public float spaceBrakeStrength = 0.2f;

    [Tooltip("Sensibilite souris pour pointer le nez (deg par unite Mouse X/Y, rotation directe).")]
    public float mouseLookSensitivity = 3f;

    [Header("Camera de pilotage")]
    [Tooltip("Offset local de la chase cam par rapport a la navette (X droite, Y haut, Z avant).")]
    public Vector3 chaseCamLocalOffset = new Vector3(0f, 2f, -10f);

    [Tooltip("Lerp factor pour le suivi de la chase cam (1 = snap, 0.1 = lag doux).")]
    [Range(0.05f, 1f)] public float chaseCamLerp = 0.25f;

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

    PlayerControllerCC playerCtrl;
    GameObject playerGo;
    CameraFollow camFollow;
    Transform savedCamTarget;
    bool savedMouseLook;
    // SmartCursorManager peut etre desactive pendant le pilotage pour
    // garder le curseur freelock (locked+invisible) en permanence, sans
    // qu'il essaie de le restaurer chaque frame.
    SmartCursorManager savedCursorMgr;

    void Awake()
    {
        // On ajoute un SphereCollider trigger pour la detection d'entree.
        // Le mesh collider existant garde son role de collision physique
        // visuelle (le joueur ne traverse pas la navette).
        triggerCol = gameObject.AddComponent<SphereCollider>();
        triggerCol.isTrigger = true;
        triggerCol.radius = interactionRadius;

        // Force le(s) MeshCollider(s) en convex : Unity n'autorise pas
        // les concave MeshColliders sur un Rigidbody dynamique. Sinon
        // erreur 'Concave Mesh Colliders are not supported...' a chaque
        // frame, et la physique peut etre partiellement cassee.
        foreach (var mc in GetComponentsInChildren<MeshCollider>(true))
        {
            if (!mc.convex) mc.convex = true;
        }

        // Rigidbody requis pour le vol physique. Pas de gravite (espace),
        // amortissement faible (drag spatial discret).
        rb = GetComponent<Rigidbody>();
        if (rb == null) rb = gameObject.AddComponent<Rigidbody>();
        rb.useGravity = atmosphericMode;
        rb.linearDamping = linearDamping;
        rb.angularDamping = angularDamping;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.Continuous;
        // Pause physique tant qu'on ne pilote pas, sinon la navette
        // pourrait deriver toute seule.
        rb.isKinematic = true;

        BuildBillboard();
    }

    void BuildBillboard()
    {
        // Billboard 3D TMP au-dessus de la navette, style NPCNameDisplay.
        // PAS de SetParent : la navette peut avoir un scale non-uniforme ;
        // on suit sa position chaque frame dans Update.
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
        billboardText.text = $"{displayName}\n[E] Piloter";
        billboardGo.SetActive(false);
    }

    void LateUpdate()
    {
        // Billboard : suit la position, fait face a la camera.
        if (billboardGo != null && billboardGo.activeSelf)
        {
            billboardGo.transform.position = transform.position + Vector3.up * billboardHeight;
            if (Camera.main != null)
                billboardGo.transform.rotation = Quaternion.LookRotation(billboardGo.transform.position - Camera.main.transform.position);
        }

        // Chase cam : la cam derriere la navette suit sa rotation, donc
        // Z = forward correspond toujours a "vers l'horizon de l'ecran".
        if (piloting && Camera.main != null)
        {
            Vector3 desired = transform.position + transform.rotation * chaseCamLocalOffset;
            Camera.main.transform.position = Vector3.Lerp(Camera.main.transform.position, desired, chaseCamLerp);
            Camera.main.transform.LookAt(transform.position + transform.up * 0.5f, transform.up);
        }
    }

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

    void Update()
    {
        if (UIInputUtils.IsTypingInInputField()) return;
        if (DevConsole.Instance != null && DevConsole.Instance.IsOpen) return;
        if (UnifiedUIManager.Instance != null && UnifiedUIManager.Instance.IsBlockingGameplay()) return;

        if (!piloting)
        {
            if (playerInRange)
            {
                ShowPrompt();
                if (Input.GetKeyDown(keyEnter)) EnterShuttle();
            }
            return;
        }

        // ===== En pilotage =====
        if (Input.GetKeyDown(keyExit))
        {
            ExitShuttle();
            return;
        }

        // Empeche le conflit E (entree) / E (roll right) : si on attendait
        // que la touche d'entree se libere, on saute les inputs de vol.
        if (waitingForEnterKeyRelease)
        {
            if (!Input.GetKey(keyEnter)) waitingForEnterKeyRelease = false;
            else return;
        }

        ApplyFlightControls();
    }

    // Mises en cache des inputs lus dans Update, appliques en FixedUpdate
    // (Rigidbody doit etre pilote dans le pas physique).
    Vector3 cachedLocalMove;
    Vector3 cachedLocalTorque;

    void ApplyFlightControls()
    {
        // ---- Lecture inputs (Update) ----
        bool fwd = Input.GetKey(keyForward);
        bool bwd = Input.GetKey(keyBackward);
        bool left = Input.GetKey(keyStrafeLeft);
        bool right = Input.GetKey(keyStrafeRight);
        bool up = Input.GetKey(keyStrafeUp);
        bool down = Input.GetKey(keyStrafeDown);

        Vector3 localMove = Vector3.zero;
        if (fwd) localMove.z += mainThrust;
        if (bwd) localMove.z -= mainThrust;
        if (left) localMove.x -= strafeThrust;
        if (right) localMove.x += strafeThrust;
        if (up) localMove.y += strafeThrust;
        if (down) localMove.y -= strafeThrust;
        cachedLocalMove = localMove;

        // Diagnostic : log si >=1 touche active, pour debugger les
        // problemes de combo. A retirer une fois le ghosting / le bug
        // identifie.
        int activeCount = (fwd?1:0) + (bwd?1:0) + (left?1:0) + (right?1:0) + (up?1:0) + (down?1:0);
        if (activeCount >= 2)
        {
            Debug.Log($"[Shuttle] keys: fwd={fwd} bwd={bwd} L={left} R={right} U={up} D={down} -> localMove={localMove}");
        }

        // Couples : roulis SEULEMENT (le roulis garde son inertie pour
        // un feel 'lourd' sur A/E). Yaw/pitch souris sont traites en
        // direct ci-dessous — sinon le delai entre où tu pointes et où
        // le nez se tourne casse le feel 'Z = aller vers le curseur'.
        Vector3 torque = Vector3.zero;
        if (Input.GetKey(keyRollLeft)) torque.z += rollTorque;
        if (Input.GetKey(keyRollRight)) torque.z -= rollTorque;
        cachedLocalTorque = torque;

        // ---- Rotation directe via souris (pas de couple, immediat) ----
        float mouseX = Input.GetAxis("Mouse X") * mouseLookSensitivity;
        float mouseY = Input.GetAxis("Mouse Y") * mouseLookSensitivity;
        if (Mathf.Abs(mouseX) > 0f || Mathf.Abs(mouseY) > 0f)
        {
            // On compose une rotation locale directement sur le rigidbody.
            // Yaw autour de l'axe Y local, pitch autour de l'axe X local.
            Quaternion deltaYaw = Quaternion.AngleAxis(mouseX, transform.up);
            Quaternion deltaPitch = Quaternion.AngleAxis(-mouseY, transform.right);
            Quaternion target = deltaYaw * deltaPitch * transform.rotation;
            if (rb != null && !rb.isKinematic) rb.MoveRotation(target);
            else transform.rotation = target;
        }
    }

    void FixedUpdate()
    {
        if (!piloting || rb == null || rb.isKinematic) return;
        // AddRelativeForce/Torque applique dans le repere LOCAL de la
        // navette → poussee dans la direction du nez, roulis autour de
        // l'axe longitudinal, etc. Inertie naturelle gerée par Rigidbody.
        if (cachedLocalMove.sqrMagnitude > 0f)
            rb.AddRelativeForce(cachedLocalMove, ForceMode.Force);
        if (cachedLocalTorque.sqrMagnitude > 0f)
            rb.AddRelativeTorque(cachedLocalTorque, ForceMode.Force);
        cachedLocalMove = Vector3.zero;
        cachedLocalTorque = Vector3.zero;

        // Space brake : reduction progressive de la vitesse lineaire ET
        // angulaire vers 0. Tenu = freinage continu, tap = petit ralenti.
        if (Input.GetKey(keySpaceBrake))
        {
            rb.linearVelocity = Vector3.Lerp(rb.linearVelocity, Vector3.zero, spaceBrakeStrength);
            rb.angularVelocity = Vector3.Lerp(rb.angularVelocity, Vector3.zero, spaceBrakeStrength);
        }

        // Portance atmospherique : force verticale (world up) proportionnelle
        // a la vitesse vers l'avant. Compense la gravite a vitesse de
        // croisiere. A l'arret -> chute. Au freinage -> perte d'altitude.
        if (atmosphericMode)
        {
            float forwardSpeed = Vector3.Dot(rb.linearVelocity, transform.forward);
            if (forwardSpeed > 0f)
            {
                rb.AddForce(Vector3.up * forwardSpeed * liftCoefficient, ForceMode.Acceleration);
            }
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

        // Desactive CameraFollow pour prendre le controle manuel : on
        // veut une vraie chase cam qui yaw/pitch AVEC la navette (sinon
        // Z ne pointe pas dans la direction qu'on voit a l'ecran).
        camFollow = Camera.main != null ? Camera.main.GetComponent<CameraFollow>() : null;
        if (camFollow != null)
        {
            savedCamTarget = camFollow.target;
            savedMouseLook = camFollow.enableMouseLook;
            camFollow.enabled = false;
        }

        // Active la physique du Rigidbody (en kinematic hors pilotage,
        // sinon la navette deriverait toute seule).
        if (rb != null)
        {
            rb.isKinematic = false;
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            rb.linearDamping = linearDamping;
            rb.angularDamping = angularDamping;
            rb.useGravity = atmosphericMode;
        }

        // Curseur freelock : locked + invisible. On desactive
        // SmartCursorManager le temps du pilotage pour qu'il n'essaie
        // pas de restaurer le curseur visible chaque frame.
        savedCursorMgr = FindFirstObjectByType<SmartCursorManager>();
        if (savedCursorMgr != null) savedCursorMgr.enabled = false;
        Cursor.visible = false;
        Cursor.lockState = CursorLockMode.Locked;

        piloting = true;
        // E est la touche d'entree par defaut MAIS aussi le roll right :
        // on attend qu'elle soit relachee avant de lire les inputs de
        // vol, sinon la navette roule a droite des l'entree.
        waitingForEnterKeyRelease = true;
        HidePrompt();
        Debug.Log("[Shuttle] Entree pilot mode — F pour sortir.");
    }

    void ExitShuttle()
    {
        if (!piloting) return;

        // Repositionne le joueur a cote de la navette, sur l'aile droite.
        if (playerGo != null)
        {
            Vector3 outPos = transform.position + transform.right * dismountOffset;
            // Petit offset Y pour ne pas spawner en plein cockpit.
            outPos.y += 1f;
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

        // Repasse la physique en kinematic : la navette reste au repos
        // une fois immobilisee, sans deriver.
        if (rb != null)
        {
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            rb.isKinematic = true;
        }

        // Reactive le SmartCursorManager — il reprend la main et applique
        // le mode curseur normal du jeu (locked car on est en gameplay).
        if (savedCursorMgr != null) savedCursorMgr.enabled = true;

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
        // Le billboard n'est pas enfant -> on doit le nettoyer.
        if (billboardGo != null) Destroy(billboardGo);
    }
}
