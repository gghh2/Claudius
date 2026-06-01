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
    [Header("Detection joueur")]
    [Tooltip("Rayon du trigger d'entree (metres).")]
    public float interactionRadius = 4f;

    [Header("Vitesses")]
    [Tooltip("Vitesse lineaire (m/s) — appliquee a tous les strafes.")]
    public float strafeSpeed = 12f;

    [Tooltip("Vitesse de roulis (deg/s).")]
    public float rollSpeed = 60f;

    [Tooltip("Sensibilite souris pour pointer la nez (deg/s par unite Mouse X/Y).")]
    public float mouseLookSensitivity = 90f;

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
                if (Input.GetKeyDown(KeyCode.E)) EnterShuttle();
            }
            return;
        }

        // ===== En pilotage =====
        if (Input.GetKeyDown(KeyCode.F))
        {
            ExitShuttle();
            return;
        }

        ApplyFlightControls();
    }

    void ApplyFlightControls()
    {
        float dt = Time.deltaTime;

        // Translations dans le repere local de la navette.
        Vector3 localMove = Vector3.zero;
        // Z (AZERTY) = KeyCode.W -> avant
        if (Input.GetKey(KeyCode.W)) localMove.z += 1f;
        // S -> arriere
        if (Input.GetKey(KeyCode.S)) localMove.z -= 1f;
        // Q (AZERTY) = KeyCode.A -> strafe gauche
        if (Input.GetKey(KeyCode.A)) localMove.x -= 1f;
        // D -> strafe droit
        if (Input.GetKey(KeyCode.D)) localMove.x += 1f;
        // Espace -> strafe haut
        if (Input.GetKey(KeyCode.Space)) localMove.y += 1f;
        // Ctrl gauche -> strafe bas
        if (Input.GetKey(KeyCode.LeftControl)) localMove.y -= 1f;

        if (localMove.sqrMagnitude > 1f) localMove.Normalize();
        transform.Translate(localMove * strafeSpeed * dt, Space.Self);

        // Roulis : A (AZERTY = KeyCode.Q) gauche, E droite.
        float roll = 0f;
        if (Input.GetKey(KeyCode.Q)) roll += rollSpeed * dt; // visuel : nez plonge a gauche
        if (Input.GetKey(KeyCode.E)) roll -= rollSpeed * dt;
        if (Mathf.Abs(roll) > 0f)
            transform.Rotate(0f, 0f, roll, Space.Self);

        // Pointage du nez avec la souris — toujours actif en mode pilote
        // (curseur freelock : locked au centre + invisible).
        float yaw = Input.GetAxis("Mouse X") * mouseLookSensitivity * dt;
        float pitch = -Input.GetAxis("Mouse Y") * mouseLookSensitivity * dt;
        if (Mathf.Abs(yaw) > 0f) transform.Rotate(0f, yaw, 0f, Space.World);
        if (Mathf.Abs(pitch) > 0f) transform.Rotate(pitch, 0f, 0f, Space.Self);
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

        // Retargete la camera sur la navette.
        camFollow = Camera.main != null ? Camera.main.GetComponent<CameraFollow>() : null;
        if (camFollow != null)
        {
            savedCamTarget = camFollow.target;
            savedMouseLook = camFollow.enableMouseLook;
            camFollow.target = transform;
            camFollow.enableMouseLook = false; // on tourne la navette, pas la cam
        }

        // Curseur freelock : locked + invisible. On desactive
        // SmartCursorManager le temps du pilotage pour qu'il n'essaie
        // pas de restaurer le curseur visible chaque frame.
        savedCursorMgr = FindFirstObjectByType<SmartCursorManager>();
        if (savedCursorMgr != null) savedCursorMgr.enabled = false;
        Cursor.visible = false;
        Cursor.lockState = CursorLockMode.Locked;

        piloting = true;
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
            camFollow.target = savedCamTarget;
            camFollow.enableMouseLook = savedMouseLook;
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
