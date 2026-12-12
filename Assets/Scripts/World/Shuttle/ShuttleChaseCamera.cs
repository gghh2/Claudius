using System;
using UnityEngine;

/// <summary>
/// Chase cam de pilotage : derriere la navette, suit sa rotation (avant =
/// toujours "vers l'horizon de l'ecran"). Vue libre (repris de DyingStar,
/// ship_free_look) : tant que le bouton est tenu, la souris tourne la camera
/// autour de la navette SANS la piloter ; relache, la vue revient derriere.
/// </summary>
[Serializable]
public class ShuttleChaseCamera
{
    [Tooltip("Offset local de la chase cam par rapport a la navette (X droite, Y haut, Z avant).")]
    public Vector3 localOffset = new Vector3(0f, 2f, -10f);

    [Tooltip("Lissage du suivi (fraction par frame a 60 fps : 1 = colle, 0.1 = lag doux).")]
    [Range(0.05f, 1f)] public float followLerp = 0.25f;

    [Tooltip("Sensibilite de la vue libre (degres par unite Mouse X/Y).")]
    public float freeLookSensitivity = 3f;

    [Tooltip("Vitesse de retour de la vue derriere la navette quand on lache la vue libre (1/s).")]
    public float freeLookReturnSpeed = 6f;

    [Tooltip("Debattement vertical max de la vue libre (degres).")]
    public float freeLookPitchLimit = 70f;

    float freeYaw;
    float freePitch;

    public void ResetView()
    {
        freeYaw = 0f;
        freePitch = 0f;
    }

    /// <summary>A appeler en LateUpdate pendant le pilotage.</summary>
    public void Tick(Transform cam, Transform ship, bool freeLook, Vector2 mouseDelta, float deltaTime)
    {
        if (cam == null || ship == null) return;

        if (freeLook)
        {
            freeYaw = Mathf.Repeat(freeYaw + mouseDelta.x * freeLookSensitivity + 180f, 360f) - 180f;
            freePitch = Mathf.Clamp(freePitch - mouseDelta.y * freeLookSensitivity, -freeLookPitchLimit, freeLookPitchLimit);
        }
        else
        {
            float k = Mathf.Clamp01(freeLookReturnSpeed * deltaTime);
            freeYaw = Mathf.Lerp(freeYaw, 0f, k);
            freePitch = Mathf.Lerp(freePitch, 0f, k);
        }

        Quaternion orbit = ship.rotation * Quaternion.Euler(freePitch, freeYaw, 0f);
        Vector3 desired = ship.position + orbit * localOffset;
        // Lerp independant du framerate (followLerp exprime a 60 fps).
        float t = 1f - Mathf.Pow(1f - Mathf.Clamp01(followLerp), deltaTime * 60f);
        cam.position = Vector3.Lerp(cam.position, desired, t);
        cam.LookAt(ship.position + ship.up * 0.5f, ship.up);
    }
}
