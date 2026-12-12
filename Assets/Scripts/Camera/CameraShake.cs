using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Tremblement de camera par « impulsions » localisees (pas d'un T-rex,
/// explosion...). Toute source appelle <see cref="Impulse"/> : l'intensite
/// diminue avec la distance au joueur et s'estompe dans le temps.
///
/// Le decalage est ajoute apres tous les scripts de camera (LateUpdate tardif)
/// puis retire apres le rendu : CameraFollow / la camera de la navette ne le
/// voient jamais et ne l'accumulent pas. Se cree tout seul sur Camera.main au
/// premier appel : rien a placer dans la scene.
/// </summary>
[DefaultExecutionOrder(10000)]
public class CameraShake : MonoBehaviour
{
    [Tooltip("Decalage maximal (m) a pleine intensite.")]
    [SerializeField] float maxOffset = 0.35f;
    [Tooltip("Roulis maximal (degres) a pleine intensite.")]
    [SerializeField] float maxRoll = 1.2f;
    [Tooltip("Frequence du tremblement (Hz).")]
    [SerializeField] float frequency = 18f;
    [Tooltip("Vitesse a laquelle le tremblement s'eteint (intensite par seconde).")]
    [SerializeField] float decay = 2.5f;

    /// <summary>
    /// Coupe les impulsions venues du sol (pas de creatures...) : ex. pendant le
    /// pilotage de la navette, le joueur n'est plus au sol.
    /// </summary>
    public static bool GroundImpulsesMuted { get; set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { GroundImpulsesMuted = false; instance = null; player = null; }

    static CameraShake instance;
    static Transform player;
    static float nextPlayerSearchTime;

    Camera cam;
    float trauma;
    Vector3 appliedOffset;
    Quaternion appliedRotation = Quaternion.identity;
    bool isApplied;

    /// <summary>
    /// Declenche un tremblement venant de <paramref name="source"/>.
    /// <paramref name="strength"/> (0-1) est l'intensite a bout portant ; elle
    /// tombe a 0 a <paramref name="radius"/> metres du joueur.
    /// </summary>
    public static void GroundImpulse(Vector3 source, float strength, float radius)
    {
        if (GroundImpulsesMuted) return;
        Impulse(source, strength, radius);
    }

    /// <inheritdoc cref="GroundImpulse"/>
    public static void Impulse(Vector3 source, float strength, float radius)
    {
        if (strength <= 0f || radius <= 0f) return;
        CameraShake shaker = GetOrCreate();
        if (shaker == null) return;

        Vector3 listenerPosition = GetPlayerPosition(shaker);
        float distance = Vector3.Distance(listenerPosition, source);
        float falloff = 1f - Mathf.Clamp01(distance / radius);
        float added = strength * falloff;
        if (added > 0f) shaker.trauma = Mathf.Clamp01(Mathf.Max(shaker.trauma, added));
    }

    static CameraShake GetOrCreate()
    {
        if (instance != null) return instance;
        Camera main = Camera.main;
        if (main == null) return null;
        instance = main.GetComponent<CameraShake>();
        if (instance == null) instance = main.gameObject.AddComponent<CameraShake>();
        return instance;
    }

    static Vector3 GetPlayerPosition(CameraShake shaker)
    {
        if (player == null && Time.time >= nextPlayerSearchTime)
        {
            nextPlayerSearchTime = Time.time + 2f;
            GameObject go = GameObject.FindGameObjectWithTag("Player");
            if (go != null) player = go.transform;
        }
        return player != null ? player.position : shaker.transform.position;
    }

    void Awake()
    {
        cam = GetComponent<Camera>();
        if (instance == null) instance = this;
    }

    void OnEnable()  { RenderPipelineManager.endCameraRendering += OnEndCameraRendering; }

    void OnDisable()
    {
        RenderPipelineManager.endCameraRendering -= OnEndCameraRendering;
        RemoveShake();
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    void LateUpdate()
    {
        RemoveShake(); // au cas ou aucun rendu n'a eu lieu depuis la derniere frame
        if (trauma <= 0f) return;

        trauma = Mathf.Max(0f, trauma - decay * Time.deltaTime);
        float intensity = trauma;
        float t = Time.time * frequency;

        appliedOffset = transform.rotation * new Vector3(
            (Mathf.PerlinNoise(t, 0.1f) - 0.5f) * 2f,
            (Mathf.PerlinNoise(0.2f, t) - 0.5f) * 2f,
            0f) * (maxOffset * intensity);
        appliedRotation = Quaternion.AngleAxis((Mathf.PerlinNoise(t, 5.3f) - 0.5f) * 2f * maxRoll * intensity, Vector3.forward);

        transform.position += appliedOffset;
        transform.localRotation *= appliedRotation;
        isApplied = true;
    }

    void OnEndCameraRendering(ScriptableRenderContext context, Camera renderedCamera)
    {
        if (renderedCamera == cam) RemoveShake();
    }

    void RemoveShake()
    {
        if (!isApplied) return;
        transform.localRotation *= Quaternion.Inverse(appliedRotation);
        transform.position -= appliedOffset;
        isApplied = false;
    }
}
