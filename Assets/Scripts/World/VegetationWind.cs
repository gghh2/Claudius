using UnityEngine;

/// <summary>
/// Vent global de la végétation : alimente les variables shader lues par « Claudius/FoliageURP »
/// (herbes, fougères, buissons, feuillage de la jungle). Direction qui dérive lentement, force
/// modulée par des rafales (bruit de Perlin). Coût : deux SetGlobalVector par frame.
/// Créé automatiquement au lancement s'il n'existe pas dans la scène ; peut aussi être posé
/// à la main sur un GameObject pour régler les valeurs. Sans ce composant (mode édition),
/// le shader utilise un vent par défaut équivalent.
/// </summary>
[ExecuteAlways]
public class VegetationWind : MonoBehaviour
{
    static readonly int WindId = Shader.PropertyToID("_ClaudiusWind");
    static readonly int GustId = Shader.PropertyToID("_ClaudiusWindGust");

    [Tooltip("Direction moyenne du vent (degrés, 0 = +X, 90 = +Z).")]
    [Range(0f, 360f)] public float direction = 16f;
    [Tooltip("Amplitude de la dérive de direction (degrés).")]
    [Range(0f, 90f)] public float directionWander = 20f;
    [Tooltip("Multiplicateur global de la force (0 = calme plat).")]
    [Range(0f, 3f)] public float strength = 1f;
    [Tooltip("Part des rafales dans le mouvement.")]
    [Range(0f, 2f)] public float gustStrength = 0.6f;
    [Tooltip("Longueur d'onde des rafales qui traversent le paysage (m).")]
    [Min(1f)] public float gustScale = 40f;
    [Tooltip("Vitesse de déplacement des rafales.")]
    [Min(0f)] public float gustSpeed = 1.2f;
    [Tooltip("Vitesse de variation de la force globale (rafales lentes, s⁻¹).")]
    [Min(0f)] public float breathingSpeed = 0.07f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void EnsureInstance()
    {
        if (FindFirstObjectByType<VegetationWind>() != null) return;
        var go = new GameObject("VegetationWind");
        go.AddComponent<VegetationWind>();
        DontDestroyOnLoad(go);
    }

    void Update()
    {
        float t = Application.isPlaying ? Time.time : (float)(Time.realtimeSinceStartupAsDouble % 10000.0);
        float angle = (direction + (Mathf.PerlinNoise(t * 0.013f, 0.37f) - 0.5f) * 2f * directionWander) * Mathf.Deg2Rad;
        // « Respiration » : la force monte et retombe doucement, jamais tout à fait nulle.
        float breathing = Mathf.Lerp(0.55f, 1.25f, Mathf.PerlinNoise(t * breathingSpeed, 4.1f));
        Shader.SetGlobalVector(WindId, new Vector4(Mathf.Cos(angle), Mathf.Sin(angle), strength * breathing, 1f));
        Shader.SetGlobalVector(GustId, new Vector4(gustStrength, gustScale, gustSpeed, 0f));
    }

    void OnDisable()
    {
        // w = 0 : le shader repasse sur son vent par défaut.
        Shader.SetGlobalVector(WindId, Vector4.zero);
    }
}
