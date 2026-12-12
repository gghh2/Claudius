using System;
using UnityEngine;

/// <summary>
/// Limiteur de vitesse + regulateur (cruise control) de la navette, repris de
/// DyingStar (VehicleSpeedLimiter / VehicleCruiseControl appliques au vol) :
///   - limiteur ON : les touches poussent jusqu'a la vitesse reglee seulement
///     (et une navette plus rapide est ramenee dessous) ;
///   - regulateur ON : tient la vitesse AVANT reglee touche relachee (strafe,
///     lift et rotations restent manuels). Le recul, le frein, l'appui a nouveau
///     sur avancer ou le moteur coupe le desactivent ;
///   - les deux s'excluent ; la molette regle la vitesse de consigne.
/// </summary>
[Serializable]
public class ShuttleSpeedControl
{
    [Tooltip("Vitesse max par axe, limiteur coupe (m/s). 80 m/s = 288 km/h.")]
    public float maxSpeed = 80f;

    [Tooltip("Pas de la molette pour la vitesse de consigne (m/s). 5 m/s = 18 km/h.")]
    public float speedStep = 5f;

    [Tooltip("Plage (m/s) sous la vitesse plafond ou la poussee s'adoucit (evite de taper dans le plafond).")]
    public float taper = 5f;

    [Tooltip("Vitesse de consigne initiale du limiteur / regulateur (m/s).")]
    public float initialSetSpeed = 30f;

    public bool LimiterOn { get; private set; }
    public bool CruiseOn { get; private set; }
    public float SetSpeed { get; private set; }

    // Le regulateur s'annule si on rappuie sur "avancer" APRES l'avoir relache.
    bool forwardReleasedSinceCruise;
    bool initialized;

    void EnsureInitialized()
    {
        if (initialized) return;
        SetSpeed = Mathf.Clamp(initialSetSpeed, speedStep, maxSpeed);
        initialized = true;
    }

    /// <summary>Vitesse plafond actuelle pour les touches (m/s).</summary>
    public float TopSpeed
    {
        get
        {
            EnsureInitialized();
            return LimiterOn ? Mathf.Clamp(SetSpeed, 1f, Mathf.Max(maxSpeed, 1f)) : Mathf.Max(maxSpeed, 1f);
        }
    }

    public void ToggleLimiter()
    {
        EnsureInitialized();
        LimiterOn = !LimiterOn;
        CruiseOn = false;
    }

    /// <summary>
    /// Bascule le regulateur. A l'activation, il prend la vitesse avant actuelle
    /// comme consigne. Refuse (retourne false) sous un cran de molette.
    /// </summary>
    public bool ToggleCruise(float forwardSpeed)
    {
        EnsureInitialized();
        if (CruiseOn)
        {
            CruiseOn = false;
            return true;
        }
        if (forwardSpeed < speedStep) return false;
        SetSpeed = Mathf.Min(forwardSpeed, maxSpeed);
        CruiseOn = true;
        LimiterOn = false;
        forwardReleasedSinceCruise = false;
        return true;
    }

    public void Cancel()
    {
        CruiseOn = false;
    }

    /// <summary>Molette : +/- un cran de vitesse de consigne.</summary>
    public void AdjustSetSpeed(int notches)
    {
        EnsureInitialized();
        if (notches == 0) return;
        SetSpeed = Mathf.Clamp(SetSpeed + notches * speedStep, speedStep, Mathf.Max(maxSpeed, speedStep));
    }

    /// <summary>
    /// Applique le regulateur a l'input du pilote (axe avant uniquement).
    /// Retourne true si le regulateur tient l'axe avant (l'assist doit le laisser tranquille).
    /// </summary>
    public bool ApplyCruise(ref ShuttleFlightInput input, float forwardSpeed, bool engineOn)
    {
        EnsureInitialized();
        if (!CruiseOn) return false;

        if (!engineOn || input.brake || input.throttle < 0f) { CruiseOn = false; return false; }
        if (input.throttle > 0f && forwardReleasedSinceCruise) { CruiseOn = false; return false; }
        if (input.throttle == 0f) forwardReleasedSinceCruise = true;

        // Sous la consigne : on pousse (adouci pres de la cible) ; au-dessus : roue libre.
        float gap = SetSpeed - forwardSpeed;
        input.throttle = gap > 0f ? (taper > 0f ? Mathf.Clamp01(gap / taper) : 1f) : 0f;
        return true;
    }
}
