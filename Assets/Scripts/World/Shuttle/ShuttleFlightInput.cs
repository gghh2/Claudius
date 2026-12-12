/// <summary>
/// Entree de vol d'une frame : six axes normalises (-1..1) + frein.
/// Conventions (repere local Unity de la navette, avant = +Z) :
///   throttle +1 = avant,  strafe +1 = droite,  lift +1 = haut,
///   pitch +1 = nez vers le haut, yaw +1 = nez vers la droite,
///   roll +1 = aile droite vers le bas.
/// Modele repris de DyingStar (Spaceship.flight_input).
/// </summary>
public struct ShuttleFlightInput
{
    public float throttle;
    public float strafe;
    public float lift;
    public float pitch;
    public float yaw;
    public float roll;
    public bool brake;

    public static ShuttleFlightInput Neutral => default(ShuttleFlightInput);

    /// <summary>Part de poussee demandee (0..1) : l'axe de translation le plus sollicite.</summary>
    public float ThrustShare
    {
        get
        {
            float share = UnityEngine.Mathf.Max(UnityEngine.Mathf.Abs(throttle), UnityEngine.Mathf.Abs(strafe));
            return UnityEngine.Mathf.Clamp01(UnityEngine.Mathf.Max(share, UnityEngine.Mathf.Abs(lift)));
        }
    }
}
