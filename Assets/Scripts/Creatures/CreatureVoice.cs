using UnityEngine;

/// <summary>
/// Voix d'une creature : cris d'ambiance aleatoires (espaces entre toutes les
/// creatures du monde), cri d'alerte / de chasse, bruit de morsure, et
/// « cri anime » procedural (gueule ouverte, tete relevee et secouee) applique
/// par-dessus l'Animator en LateUpdate.
///
/// Le cerveau coupe les cris d'ambiance (<see cref="AmbientEnabled"/>) quand la
/// creature est occupee (alerte, chasse...).
/// </summary>
[RequireComponent(typeof(AudioSource))]
public class CreatureVoice : MonoBehaviour
{
    [Header("Sons")]
    [SerializeField] AudioClip[] idleSounds;
    [SerializeField] AudioClip[] alertSounds;
    [SerializeField] AudioClip[] attackSounds;
    [Tooltip("Intervalle (s) entre deux occasions de crier au repos (min, max).")]
    [SerializeField] Vector2 idleSoundInterval = new Vector2(25f, 70f);
    [Tooltip("Probabilite de vraiment crier a chaque occasion (le reste du temps : silence).")]
    [Range(0f, 1f)] [SerializeField] float idleSoundChance = 0.5f;
    [Tooltip("Silence minimal (s) entre deux cris d'ambiance de N'IMPORTE QUELLE creature : evite les cris qui s'enchainent.")]
    [SerializeField] float globalCryGap = 8f;
    [Range(0f, 1f)] [SerializeField] float volume = 0.9f;
    [Tooltip("Hauteur de la voix (multiplicateur). Sert a reprendre les cris d'une autre espece en attendant les siens (1 = tel quel).")]
    [Range(0.4f, 2.5f)] [SerializeField] float pitch = 1f;

    [Header("Tremblement de camera au cri")]
    [Tooltip("Intensite (0-1) du tremblement a bout portant quand la creature rugit (0 = aucun).")]
    [Range(0f, 1f)] [SerializeField] float roarShakeStrength = 0f;
    [Tooltip("Portee (m, echelle 1) du tremblement ; multipliee par l'echelle de la creature.")]
    [SerializeField] float roarShakeRadius = 20f;
    [Tooltip("Portee (m, echelle 1) a laquelle le cri fait s'envoler oiseaux et pterosaures (FaunaAlarm) ; 0 = aucun.")]
    [SerializeField] float faunaAlarmRadius = 35f;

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

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { lastCryTimeAnyCreature = float.NegativeInfinity; }

    /// <summary>Cris d'ambiance autorises (le cerveau les coupe en alerte / chasse).</summary>
    public bool AmbientEnabled { get; set; } = true;
    public Transform HeadBone => headBone;

    AudioSource audioSource;
    float nextIdleSoundTime;
    float roarStartTime;
    float roarDuration;

    float BodyScale => CreatureRig.BodyScale(transform);

    void Awake()
    {
        audioSource = GetComponent<AudioSource>();
        // Portee des cris reglee a l'echelle 1 : une creature agrandie dans la
        // scene s'entend proportionnellement plus loin.
        audioSource.minDistance *= BodyScale;
        audioSource.maxDistance *= BodyScale;
        if (jawBone == null) jawBone = CreatureRig.FindBone(transform, "Jaw");
        if (headBone == null) headBone = CreatureRig.FindBone(transform, "Head");
    }

    void Start()
    {
        nextIdleSoundTime = Time.time + Random.Range(idleSoundInterval.x, idleSoundInterval.y);
    }

    void Update()
    {
        if (!AmbientEnabled || Time.time < nextIdleSoundTime) return;
        if (Random.value < idleSoundChance && Time.time >= lastCryTimeAnyCreature + globalCryGap)
            StartRoar(PlayRandom(idleSounds));
        nextIdleSoundTime = Time.time + Random.Range(idleSoundInterval.x, idleSoundInterval.y);
    }

    void LateUpdate()
    {
        ApplyRoarPose();
    }

    // ===== API pour le cerveau =====

    /// <summary>Cri d'alerte / de chasse, gueule ouverte et tremblement eventuel.</summary>
    public void Roar()
    {
        StartRoar(PlayRandom(alertSounds));
        if (faunaAlarmRadius > 0f && alertSounds != null && alertSounds.Length > 0)
            FaunaAlarm.Raise(transform.position, faunaAlarmRadius * BodyScale);
        if (roarShakeStrength > 0f)
            CameraShake.GroundImpulse(transform.position, roarShakeStrength, roarShakeRadius * BodyScale);
    }

    /// <summary>Petit cri / reniflement (recherche) : un son d'ambiance, gueule animee.</summary>
    public void Sniff()
    {
        StartRoar(PlayRandom(idleSounds));
    }

    /// <summary>Claquement de machoire : l'animation Attack anime deja la gueule.</summary>
    public void PlayAttack()
    {
        PlayRandom(attackSounds);
    }

    // ===== Interne =====

    /// <summary>Joue un clip au hasard ; renvoie sa duree reelle (0 si rien joue).</summary>
    float PlayRandom(AudioClip[] clips)
    {
        if (clips == null || clips.Length == 0) return 0f;
        AudioClip clip = clips[Random.Range(0, clips.Length)];
        if (clip == null) return 0f;

        float sfxVolume = SoundEffectsManager.Instance != null ? SoundEffectsManager.Instance.masterVolume : 1f;
        audioSource.pitch = pitch * Random.Range(0.92f, 1.08f);
        audioSource.PlayOneShot(clip, volume * sfxVolume);
        lastCryTimeAnyCreature = Time.time;

        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Creature))
            Debug.Log($"[Creature] {name} joue {clip.name}");
        return clip.length / audioSource.pitch;
    }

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
}
