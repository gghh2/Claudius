using UnityEngine;

/// <summary>
/// Creature d'ambiance (dinosaures...) : erre autour de son point d'apparition,
/// s'arrete, pousse des cris, et reagit au joueur qui approche (se fige, le
/// regarde, cri d'alerte, parfois un claquement de machoire). Aucun degat :
/// purement decoratif.
///
/// Les animations sont « en place » : c'est ce script qui deplace la creature
/// et cale ses pieds sur le sol par raycast. L'Animator attend un float
/// <c>Speed</c> (m/s, pilote un blend tree Idle/Walk/Run) et un trigger
/// <c>Attack</c>.
///
/// Reutilisable pour toute creature : vitesses, rayon d'errance et sons sont
/// reglables dans l'Inspector.
/// </summary>
[RequireComponent(typeof(AudioSource))]
public class DecorativeCreature : MonoBehaviour
{
    enum State { Idle, Roam, Alert }

    static readonly int SpeedParam = Animator.StringToHash("Speed");
    static readonly int AttackParam = Animator.StringToHash("Attack");

    [Header("References")]
    [Tooltip("Animator du modele (enfant). Trouve automatiquement si vide.")]
    [SerializeField] Animator animator;

    [Header("Errance")]
    [Tooltip("Rayon (m) autour du point d'apparition dans lequel la creature se promene.")]
    [SerializeField] float roamRadius = 15f;
    [Tooltip("Vitesse du clip Walk a l'echelle 1 (m/s). Multipliee par l'echelle de la creature pour eviter le glissement des pieds.")]
    [SerializeField] float walkSpeed = 1.1f;
    [Tooltip("Vitesse du clip Run a l'echelle 1 (m/s). Multipliee par l'echelle de la creature.")]
    [SerializeField] float runSpeed = 3.9f;
    [Tooltip("Probabilite qu'un deplacement se fasse en courant.")]
    [Range(0f, 1f)] [SerializeField] float runChance = 0.35f;
    [Tooltip("Duree d'une pause entre deux deplacements (min, max) en secondes.")]
    [SerializeField] Vector2 idleDuration = new Vector2(3f, 8f);
    [Tooltip("Vitesse de rotation (degres/s).")]
    [SerializeField] float turnSpeed = 180f;

    [Header("Reaction au joueur")]
    [Tooltip("Distance (m) a laquelle la creature remarque le joueur.")]
    [SerializeField] float alertRadius = 9f;
    [Tooltip("Delai (s) avant de pouvoir reagir de nouveau au joueur.")]
    [SerializeField] float alertCooldown = 12f;
    [Tooltip("Probabilite d'un claquement de machoire (animation Attack) quand le joueur approche.")]
    [Range(0f, 1f)] [SerializeField] float snapChance = 0.4f;
    [Tooltip("Duree (s) pendant laquelle la creature fixe le joueur avant de reprendre sa promenade.")]
    [SerializeField] float alertDuration = 4f;

    [Header("Sol")]
    [Tooltip("Couches considerees comme le sol (terrain, rochers).")]
    [SerializeField] LayerMask groundMask = ~0;

    [Header("Sons")]
    [SerializeField] AudioClip[] idleSounds;
    [SerializeField] AudioClip[] alertSounds;
    [SerializeField] AudioClip[] attackSounds;
    [Tooltip("Intervalle (s) entre deux occasions de crier au repos (min, max).")]
    [SerializeField] Vector2 idleSoundInterval = new Vector2(25f, 70f);
    [Tooltip("Probabilite de vraiment crier a chaque occasion (le reste du temps : silence).")]
    [Range(0f, 1f)] [SerializeField] float idleSoundChance = 0.5f;
    [Tooltip("Probabilite d'un cri quand le joueur approche (sinon la creature le fixe en silence).")]
    [Range(0f, 1f)] [SerializeField] float alertSoundChance = 0.6f;
    [Tooltip("Silence minimal (s) entre deux cris de N'IMPORTE QUELLE creature : evite les cris qui s'enchainent.")]
    [SerializeField] float globalCryGap = 8f;
    [Range(0f, 1f)] [SerializeField] float volume = 0.9f;

    [Header("Cri anime (procedural, par-dessus l'Animator)")]
    [Tooltip("Os de la machoire (trouve par nom si vide).")]
    [SerializeField] Transform jawBone;
    [Tooltip("Os de la tete (trouve par nom si vide).")]
    [SerializeField] Transform headBone;
    [Tooltip("Ouverture maximale de la gueule (degres).")]
    [SerializeField] float roarJawAngle = 30f;
    [Tooltip("Tete relevee pendant le cri (degres).")]
    [SerializeField] float roarHeadLift = 12f;
    [Tooltip("Amplitude du secouement de tete (degres).")]
    [SerializeField] float roarShakeAngle = 9f;
    [Tooltip("Frequence du secouement de tete (Hz).")]
    [SerializeField] float roarShakeFrequency = 5f;

    // Partage entre toutes les creatures (cris ambiants espaces dans le monde).
    static float lastCryTimeAnyCreature = float.NegativeInfinity;

    AudioSource audioSource;
    float roarStartTime;
    float roarDuration;
    Transform player;
    Vector3 home;
    Vector3 destination;
    State state;
    float stateTimer;
    float currentSpeed;
    float targetSpeed;
    float nextIdleSoundTime;
    float nextAlertAllowedTime;

    void Awake()
    {
        audioSource = GetComponent<AudioSource>();
        // Portee des cris reglee a l'echelle 1 : une creature agrandie dans la
        // scene s'entend proportionnellement plus loin.
        audioSource.minDistance *= BodyScale;
        audioSource.maxDistance *= BodyScale;
        if (animator == null) animator = GetComponentInChildren<Animator>();
        if (jawBone == null) jawBone = FindChildByName(transform, "Jaw");
        if (headBone == null) headBone = FindChildByName(transform, "Head");
        home = transform.position;
    }

    /// <summary>Echelle de la creature : les vitesses des clips sont exprimees a l'echelle 1.</summary>
    float BodyScale => Mathf.Max(0.01f, transform.lossyScale.y);

    void Start()
    {
        var playerGo = GameObject.FindGameObjectWithTag("Player");
        if (playerGo != null) player = playerGo.transform.root;

        // Decalage aleatoire : plusieurs creatures ne bougent/crient pas en rythme.
        EnterIdle(Random.Range(0f, idleDuration.y));
        nextIdleSoundTime = Time.time + Random.Range(idleSoundInterval.x, idleSoundInterval.y);
        SnapToGround();
    }

    void Update()
    {
        if (CanNoticePlayer()) EnterAlert();

        switch (state)
        {
            case State.Idle:  UpdateIdle();  break;
            case State.Roam:  UpdateRoam();  break;
            case State.Alert: UpdateAlert(); break;
        }

        // currentSpeed est en « vitesse de clip » (echelle 1) ; le deplacement reel
        // est multiplie par l'echelle pour que les pieds ne glissent pas.
        currentSpeed = Mathf.MoveTowards(currentSpeed, targetSpeed, runSpeed * 2f * Time.deltaTime);
        if (currentSpeed > 0.01f)
        {
            transform.position += transform.forward * currentSpeed * BodyScale * Time.deltaTime;
            SnapToGround();
        }
        if (animator != null) animator.SetFloat(SpeedParam, currentSpeed);

        UpdateIdleSounds();
    }

    void LateUpdate()
    {
        ApplyRoarPose();
    }

    // ===== Etats =====

    void EnterIdle(float duration)
    {
        state = State.Idle;
        targetSpeed = 0f;
        stateTimer = duration;
    }

    void UpdateIdle()
    {
        stateTimer -= Time.deltaTime;
        if (stateTimer <= 0f) EnterRoam();
    }

    void EnterRoam()
    {
        Vector2 offset = Random.insideUnitCircle * roamRadius;
        destination = home + new Vector3(offset.x, 0f, offset.y);
        state = State.Roam;
        targetSpeed = Random.value < runChance ? runSpeed : walkSpeed;
    }

    void UpdateRoam()
    {
        Vector3 toTarget = destination - transform.position;
        toTarget.y = 0f;
        if (toTarget.magnitude < 0.8f * BodyScale)
        {
            EnterIdle(Random.Range(idleDuration.x, idleDuration.y));
            return;
        }
        TurnTowards(toTarget);
    }

    void EnterAlert()
    {
        state = State.Alert;
        targetSpeed = 0f;
        stateTimer = alertDuration;
        nextAlertAllowedTime = Time.time + alertCooldown;

        if (animator != null && Random.value < snapChance)
        {
            // L'animation Attack anime deja la machoire : pas de cri procedural.
            animator.SetTrigger(AttackParam);
            PlayRandom(attackSounds);
        }
        else if (Random.value < alertSoundChance)
        {
            StartRoar(PlayRandom(alertSounds));
        }
    }

    void UpdateAlert()
    {
        if (player != null)
        {
            Vector3 toPlayer = player.position - transform.position;
            toPlayer.y = 0f;
            TurnTowards(toPlayer);
        }
        stateTimer -= Time.deltaTime;
        if (stateTimer <= 0f) EnterIdle(Random.Range(idleDuration.x, idleDuration.y) * 0.5f);
    }

    bool CanNoticePlayer()
    {
        if (player == null || state == State.Alert || Time.time < nextAlertAllowedTime) return false;
        return (player.position - transform.position).sqrMagnitude < alertRadius * alertRadius;
    }

    // ===== Deplacement =====

    void TurnTowards(Vector3 direction)
    {
        if (direction.sqrMagnitude < 0.0001f) return;
        Quaternion target = Quaternion.LookRotation(direction.normalized, Vector3.up);
        transform.rotation = Quaternion.RotateTowards(transform.rotation, target, turnSpeed * Time.deltaTime);
    }

    /// <summary>Cale la creature sur le sol sous elle (terrain ou decor).</summary>
    void SnapToGround()
    {
        float probeHeight = 5f * BodyScale;
        Vector3 origin = transform.position + Vector3.up * probeHeight;
        int count = Physics.RaycastNonAlloc(origin, Vector3.down, groundHits, probeHeight + 50f, groundMask, QueryTriggerInteraction.Ignore);

        // Le rayon part au-dessus de la creature : ignorer son propre collider.
        float bestDistance = float.MaxValue;
        float groundY = 0f;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = groundHits[i];
            if (hit.collider.transform.IsChildOf(transform) || hit.distance >= bestDistance) continue;
            bestDistance = hit.distance;
            groundY = hit.point.y;
        }
        if (bestDistance == float.MaxValue) return;

        Vector3 p = transform.position;
        p.y = groundY;
        transform.position = p;
    }

    readonly RaycastHit[] groundHits = new RaycastHit[8];

    // ===== Sons =====

    void UpdateIdleSounds()
    {
        if (state == State.Alert || Time.time < nextIdleSoundTime) return;
        if (Random.value < idleSoundChance && Time.time >= lastCryTimeAnyCreature + globalCryGap)
            StartRoar(PlayRandom(idleSounds));
        nextIdleSoundTime = Time.time + Random.Range(idleSoundInterval.x, idleSoundInterval.y);
    }

    /// <summary>Joue un clip au hasard ; renvoie sa duree reelle (0 si rien joue).</summary>
    float PlayRandom(AudioClip[] clips)
    {
        if (clips == null || clips.Length == 0) return 0f;
        AudioClip clip = clips[Random.Range(0, clips.Length)];
        if (clip == null) return 0f;

        float sfxVolume = SoundEffectsManager.Instance != null ? SoundEffectsManager.Instance.masterVolume : 1f;
        audioSource.pitch = Random.Range(0.92f, 1.08f);
        audioSource.PlayOneShot(clip, volume * sfxVolume);
        lastCryTimeAnyCreature = Time.time;

        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[Creature] {name} joue {clip.name}");
        return clip.length / audioSource.pitch;
    }

    // ===== Cri anime =====

    void StartRoar(float duration)
    {
        if (duration <= 0f) return;
        roarStartTime = Time.time;
        roarDuration = duration;
    }

    /// <summary>
    /// Ouvre la gueule, releve et secoue la tete pendant un cri. Applique apres
    /// l'Animator (LateUpdate), en rotations monde autour des axes de la
    /// creature : independant de l'orientation locale des os.
    /// </summary>
    void ApplyRoarPose()
    {
        if (roarDuration <= 0f) return;
        float t = (Time.time - roarStartTime) / roarDuration;
        if (t >= 1f) { roarDuration = 0f; return; }

        // Enveloppe : ouverture rapide, maintien, fermeture sur le dernier quart.
        float envelope = Mathf.SmoothStep(0f, 1f, t / 0.12f) * Mathf.SmoothStep(0f, 1f, (1f - t) / 0.25f);

        Vector3 right = transform.right;
        if (jawBone != null)
            jawBone.rotation = Quaternion.AngleAxis(roarJawAngle * envelope, right) * jawBone.rotation;

        if (headBone != null)
        {
            float phase = (Time.time - roarStartTime) * roarShakeFrequency * 2f * Mathf.PI;
            float shake = Mathf.Sin(phase) * roarShakeAngle * envelope;
            Quaternion lift = Quaternion.AngleAxis(-roarHeadLift * envelope, right);
            Quaternion yaw = Quaternion.AngleAxis(shake, transform.up);
            Quaternion roll = Quaternion.AngleAxis(shake * 0.6f, transform.forward);
            headBone.rotation = yaw * roll * lift * headBone.rotation;
        }
    }

    static Transform FindChildByName(Transform root, string boneName)
    {
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == boneName) return t;
        return null;
    }

    void OnDrawGizmosSelected()
    {
        Vector3 center = Application.isPlaying ? home : transform.position;
        Gizmos.color = new Color(0.3f, 0.8f, 0.3f, 0.6f);
        Gizmos.DrawWireSphere(center, roamRadius);
        Gizmos.color = new Color(1f, 0.6f, 0.2f, 0.6f);
        Gizmos.DrawWireSphere(transform.position, alertRadius);
    }
}
