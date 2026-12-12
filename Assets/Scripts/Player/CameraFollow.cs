using UnityEngine;

public class CameraFollow : MonoBehaviour
{
    [Header("Target")]
    public Transform target; // Le joueur à suivre
    
    [Header("Camera Settings")]
    public Vector3 offset = new Vector3(10f, 10f, -10f); // Position relative à la caméra
    public float smoothSpeed = 0.125f; // Vitesse de suivi
    
    [Header("Follow Mode")]
    [Tooltip("Maintient toujours la même distance entre la caméra et le joueur")]
    public bool maintainConstantDistance = true;
    
    [Tooltip("Distance fixe à maintenir avec le joueur")]
    public float fixedDistance = 14.14f; // Distance par défaut (correspond à offset 10,10,-10)
    
    [Header("Zoom Settings")]
    public bool enableZoom = true;
    public float zoomSpeed = 1f;
    [Tooltip("Caméra ortho : taille orthographique. Caméra perspective : distance " +
        "minimum (le zoom déplace la cam le long de son offset).")]
    public float minSize = 2f;
    [Tooltip("Caméra ortho : taille orthographique. Caméra perspective : distance " +
        "maximum (cam la plus éloignée du joueur).")]
    public float maxSize = 15f;
    public float defaultSize = 5f;
    public float zoomSmoothness = 5f;
    [Tooltip("Caméra perspective : multiplicateur de zoom (le scroll est moins " +
        "réactif que pour l'ortho car on bouge sur 14m de distance par défaut).")]
    public float perspectiveZoomSpeedMultiplier = 5f;
    
    [Header("Mouse Look (rotation caméra clic-droit)")]
    [Tooltip("Maintenir le clic droit fait pivoter la caméra autour du joueur.")]
    public bool enableMouseLook = true;
    [Tooltip("Sensibilité horizontale (yaw).")]
    public float yawSensitivity = 4f;
    [Tooltip("Sensibilité verticale (pitch).")]
    public float pitchSensitivity = 2.5f;
    [Tooltip("Pitch minimum (en degrés, vue par-dessous → plonge).")]
    public float pitchMin = 10f;
    [Tooltip("Pitch maximum (vue plus rasante).")]
    public float pitchMax = 75f;

    float yaw, pitch;
    bool yawPitchInitialized = false;

    [Header("Boundaries (Optional)")]
    public bool useBoundaries = false;
    public float minX = -10f;
    public float maxX = 10f;
    public float minZ = -10f;
    public float maxZ = 10f;
    
    [Header("Collision caméra (anti-clipping terrain / décor)")]
    [Tooltip("Rapproche la caméra du joueur quand du décor (colline, rocher, " +
        "bâtiment) se trouve entre les deux, pour qu'elle ne rentre jamais dedans.")]
    public bool enableCollision = true;
    [Tooltip("Layers considérés comme décor solide. Défaut : Default + NoTransparency + " +
        "Obstacles. Le joueur, le compagnon et les PNJ sont de toute façon ignorés " +
        "par composant (ils partagent Default/Obstacles avec le décor).")]
    public LayerMask collisionMask = (1 << 0) | (1 << 3) | (1 << 6);
    [Tooltip("Rayon de la sphère lancée (marge autour du near plane de la caméra).")]
    public float collisionRadius = 0.25f;
    [Tooltip("Hauteur (au-dessus des pieds du joueur) d'où part le cast : haut du corps.")]
    public float collisionPivotHeight = 1.5f;
    [Tooltip("Distance minimale caméra-pivot quand le décor colle au joueur.")]
    public float minCollisionDistance = 0.5f;
    [Tooltip("Vitesse de retour à la distance de zoom quand l'obstacle disparaît " +
        "(le rapprochement, lui, est instantané).")]
    public float collisionRecoverSpeed = 4f;
    [Tooltip("Hauteur minimale de la caméra au-dessus du terrain (filet de sécurité " +
        "si le cast rate, ex. caméra déjà dans le décor).")]
    public float minHeightAboveTerrain = 0.5f;

    private Camera cam;
    private float targetSize;

    // Position "idéale" lissée (sans collision) ; la collision est appliquée
    // par-dessus, sinon le retard du Lerp ferait traverser le décor.
    private Vector3 followPosition;
    private bool followInitialized = false;
    // Fraction (0-1] de la distance voulue réellement utilisée (1 = pas d'obstacle).
    // Stockée en ratio pour que le zoom molette reste inchangé hors collision.
    private float collisionRatio = 1f;
    private readonly RaycastHit[] collisionHits = new RaycastHit[16];

    void OnEnable()
    {
        // Ré-activation (ex. sortie de navette) : repartir de la position
        // actuelle de la caméra, sans collision mémorisée.
        followInitialized = false;
        collisionRatio = 1f;
    }

    void Start()
    {
        // Récupère la caméra
        cam = GetComponent<Camera>();

        // PAS de force-to-orthographic — la caméra peut être perspective ou
        // ortho selon le choix du projet. Le zoom s'adapte ci-dessous.
        
        // Trouve le target automatiquement
        if (target == null)
        {
            PlayerControllerCC player = FindFirstObjectByType<PlayerControllerCC>();
            if (player != null)
            {
                target = player.transform;
                Debug.Log("Target automatiquement assigné au joueur");
            }
            else
            {
                Debug.LogWarning("Aucun joueur trouvé ! Assignez manuellement le target.");
            }
        }
        
        // Calcule la distance fixe basée sur l'offset initial
        if (maintainConstantDistance)
        {
            fixedDistance = offset.magnitude;
            Debug.Log($"Distance fixe calculée: {fixedDistance:F2}");
        }
        
        // Initialise le zoom selon le mode caméra.
        if (cam.orthographic)
        {
            cam.orthographicSize = defaultSize;
            targetSize = defaultSize;
        }
        else
        {
            // Perspective : la "taille" est interprétée comme une distance.
            // On démarre à la distance fixe par défaut, et le zoom modifie
            // fixedDistance dans la plage [minSize, maxSize].
            targetSize = Mathf.Clamp(fixedDistance, minSize, maxSize);
            fixedDistance = targetSize;
        }

        // Snap initial : on place la cam directement a sa position cible
        // pour eviter le 'glissement' du premier frame (sinon le Lerp avec
        // smoothSpeed=0.125 met plusieurs secondes a rejoindre le joueur
        // depuis la position serialisee de la scene).
        if (target != null)
        {
            Vector3 dir = maintainConstantDistance ? offset.normalized : Vector3.zero;
            Vector3 startPos = maintainConstantDistance
                ? target.position + dir * fixedDistance
                : target.position + offset;
            followPosition = startPos;
            followInitialized = true;
            transform.position = ApplyCollision(startPos, true);
            if (enableMouseLook)
                transform.LookAt(target.position + Vector3.up * 1f);
        }
    }
    
    void Update()
    {
        // Console dev ouverte = jeu en pause complète, on ne traite rien.
        if (DevConsole.Instance != null && DevConsole.Instance.IsOpen) return;

        HandleZoomInput();
        UpdateCameraZoom();
        HandleMouseLook();
    }

    void HandleMouseLook()
    {
        if (!enableMouseLook) return;
        // Bloque la rotation quand un panel UI est ouvert (sinon le joueur
        // bouge la caméra sans s'en rendre compte en cliquant dans des menus).
        if (UnifiedUIManager.Instance != null && UnifiedUIManager.Instance.IsBlockingGameplay())
            return;

        // Initialise yaw/pitch depuis l'offset courant la 1re frame.
        if (!yawPitchInitialized)
        {
            Vector3 dir = offset.normalized;
            yaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
            // Pitch positif quand la cam est au-dessus du joueur.
            pitch = Mathf.Asin(Mathf.Clamp(dir.y, -1f, 1f)) * Mathf.Rad2Deg;
            yawPitchInitialized = true;
        }

        if (Input.GetMouseButton(1)) // bouton droit maintenu
        {
            yaw += Input.GetAxis("Mouse X") * yawSensitivity;
            pitch -= Input.GetAxis("Mouse Y") * pitchSensitivity;
            pitch = Mathf.Clamp(pitch, pitchMin, pitchMax);

            // Reconstruit l'offset (direction) depuis yaw/pitch ; magnitude
            // conservée pour ne pas perturber le zoom.
            float radYaw = yaw * Mathf.Deg2Rad;
            float radPitch = pitch * Mathf.Deg2Rad;
            float cp = Mathf.Cos(radPitch);
            Vector3 dir = new Vector3(Mathf.Sin(radYaw) * cp, Mathf.Sin(radPitch), Mathf.Cos(radYaw) * cp);
            offset = dir * offset.magnitude;
        }
    }



    void HandleZoomInput()
    {
        if (!enableZoom) return;
        
        // Check if any UI is open through UnifiedUIManager
        if (UnifiedUIManager.Instance != null && UnifiedUIManager.Instance.IsBlockingGameplay())
        {
            return; // No zoom when any UI panel is open
        }
        
        // Récupère l'input de la molette
        float scrollInput = Input.GetAxis("Mouse ScrollWheel");
        
        if (scrollInput != 0f)
        {
            // En perspective, on agit sur la distance (échelle 2-15m typiquement,
            // donc multiplicateur pour rendre le scroll utile).
            float speed = zoomSpeed * (cam.orthographic ? 1f : perspectiveZoomSpeedMultiplier);
            targetSize -= scrollInput * speed;
            targetSize = Mathf.Clamp(targetSize, minSize, maxSize);
        }
        
        // Raccourcis clavier
        if (Input.GetKeyDown(KeyCode.R))
        {
            ResetZoom();
        }
    }
    
    void UpdateCameraZoom()
    {
        // Transition fluide vers la taille/distance cible selon le mode caméra.
        if (cam.orthographic)
        {
            cam.orthographicSize = Mathf.Lerp(cam.orthographicSize, targetSize, Time.deltaTime * zoomSmoothness);
        }
        else
        {
            // Perspective : c'est la fixedDistance qui change, le LateUpdate
            // applique alors la nouvelle position de caméra.
            fixedDistance = Mathf.Lerp(fixedDistance, targetSize, Time.deltaTime * zoomSmoothness);
        }
    }
    
    void LateUpdate()
    {
        if (target == null) return;
        
        Vector3 desiredPosition;
        
        if (maintainConstantDistance)
        {
            // NOUVEAU : Maintient toujours la même distance
            // La direction reste la même (offset normalisé)
            Vector3 direction = offset.normalized;
            
            // Position désirée = position du joueur + direction * distance fixe
            desiredPosition = target.position + direction * fixedDistance;
        }
        else
        {
            // Ancien comportement : suit avec l'offset fixe
            desiredPosition = target.position + offset;
        }
        
        // Applique les limites si activées
        if (useBoundaries)
        {
            desiredPosition.x = Mathf.Clamp(desiredPosition.x, minX, maxX);
            desiredPosition.z = Mathf.Clamp(desiredPosition.z, minZ, maxZ);
        }
        
        // Mouvement fluide vers la position désirée (position idéale, sans
        // collision : on lisse celle-ci et pas la position réelle de la cam).
        if (!followInitialized)
        {
            followPosition = transform.position;
            followInitialized = true;
        }
        followPosition = Vector3.Lerp(followPosition, desiredPosition, smoothSpeed);
        transform.position = ApplyCollision(followPosition, false);

        // Oriente la caméra vers le joueur (utile dès qu'on active la rotation
        // souris, sinon la cam garde sa rotation d'origine et le cadrage est
        // cassé). Sans mouseLook : pas d'effet visible.
        if (enableMouseLook && target != null)
        {
            transform.LookAt(target.position + Vector3.up * 1f);
        }
    }
    
    // ===== Collision caméra =====

    // Raccourcit la distance pivot -> caméra si du décor est sur le trajet,
    // puis garantit une hauteur minimale au-dessus du terrain.
    // snap = true : pas de lissage du retour (placement initial).
    Vector3 ApplyCollision(Vector3 idealPosition, bool snap)
    {
        if (!enableCollision || target == null) return idealPosition;

        Vector3 pivot = target.position + Vector3.up * collisionPivotHeight;
        Vector3 toCamera = idealPosition - pivot;
        float desiredDistance = toCamera.magnitude;
        if (desiredDistance < 0.001f) return idealPosition;
        Vector3 direction = toCamera / desiredDistance;

        float allowedDistance = GetUnobstructedDistance(pivot, direction, desiredDistance);
        float allowedRatio = allowedDistance / desiredDistance;

        // Rapprochement instantané (aucune frame dans le décor), éloignement lissé.
        if (snap || allowedRatio <= collisionRatio)
            collisionRatio = allowedRatio;
        else
            collisionRatio = Mathf.MoveTowards(collisionRatio, allowedRatio,
                collisionRecoverSpeed * Time.deltaTime / Mathf.Max(desiredDistance, 1f));

        Vector3 position = pivot + direction * (desiredDistance * collisionRatio);
        return ClampAboveTerrain(position);
    }

    // Distance libre depuis le pivot dans la direction donnée (SphereCast).
    float GetUnobstructedDistance(Vector3 pivot, Vector3 direction, float maxDistance)
    {
        int count = Physics.SphereCastNonAlloc(pivot, collisionRadius, direction,
            collisionHits, maxDistance, collisionMask, QueryTriggerInteraction.Ignore);

        float closest = maxDistance;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = collisionHits[i];
            // distance 0 = collider qui chevauche déjà le pivot (capsule du joueur...).
            if (hit.distance <= 0f || hit.distance >= closest) continue;
            if (IsIgnoredByCollision(hit.collider)) continue;
            closest = hit.distance;
        }
        return Mathf.Clamp(closest, Mathf.Min(minCollisionDistance, maxDistance), maxDistance);
    }

    // Personnages (joueur, compagnon, PNJ) : jamais traités comme décor.
    bool IsIgnoredByCollision(Collider col)
    {
        if (col.transform.IsChildOf(target)) return true;
        if (col is CharacterController) return true;
        if (col.GetComponentInParent<NPC>() != null) return true;
        if (col.GetComponentInParent<CompanionController>() != null) return true;
        if (col.GetComponentInParent<DecorativeCreature>() != null) return true;
        return false;
    }

    // Filet de sécurité : la caméra reste au-dessus du terrain sous elle
    // (gère plusieurs tuiles de terrain).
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

    public void ResetZoom()
    {
        targetSize = defaultSize;
        //Debug.Log("Zoom resetté");
    }

    // Zoom instantané (sans transition)
    public void SetZoomInstant(float size)
    {
        targetSize = Mathf.Clamp(size, minSize, maxSize);
        if (cam.orthographic)
            cam.orthographicSize = targetSize;
        else
            fixedDistance = targetSize;
    }
}