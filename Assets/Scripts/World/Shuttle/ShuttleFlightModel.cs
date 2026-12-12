using UnityEngine;

/// <summary>
/// Modele de vol de la navette : fonctions PURES (aucun etat, aucun acces
/// Unity hors maths), testables isolement. Design repris de DyingStar
/// (scenes/_universe/vehicles/spaceship/spaceship.gd) :
///   - poussee le long des axes propres de la navette, plafonnee par axe a une
///     vitesse max, avec un adoucissement (taper) juste sous ce plafond ;
///   - flight assist : un axe sans input est ramene au repos (decel bornee) ;
///   - le frein = assist sur TOUS les axes + consigne de rotation nulle ;
///   - rotation en "rate command" : souris / roulis demandent une VITESSE
///     angulaire, atteinte avec une acceleration angulaire bornee.
/// Toutes les valeurs sont des accelerations (m/s2) : independant de la masse.
/// </summary>
public static class ShuttleFlightModel
{
    /// <summary>
    /// Acceleration (m/s2, repere LOCAL : x droite, y haut, z avant) des
    /// propulseurs + flight assist.
    /// </summary>
    /// <param name="input">Entree de vol (axes -1..1).</param>
    /// <param name="localVelocity">Vitesse lineaire en repere local (m/s).</param>
    /// <param name="axisAcceleration">Pleine poussee par axe : x strafe, y lift, z avant/arriere.</param>
    /// <param name="maxSpeed">Vitesse max par axe (m/s).</param>
    /// <param name="taper">Plage (m/s) sous maxSpeed ou la poussee s'adoucit (0 = coupure seche).</param>
    /// <param name="assistOn">Flight assist actif (sinon un axe relache derive).</param>
    /// <param name="assistDecel">Deceleration max de l'assist (m/s2).</param>
    /// <param name="assistResponse">Raideur de l'assist pres du repos (1/s).</param>
    /// <param name="holdForward">Le regulateur tient l'axe avant : l'assist ne le freine pas.</param>
    public static Vector3 ThrusterAcceleration(ShuttleFlightInput input, Vector3 localVelocity,
        Vector3 axisAcceleration, float maxSpeed, float taper,
        bool assistOn, float assistDecel, float assistResponse, bool holdForward)
    {
        Vector3 asked = new Vector3(
            Mathf.Clamp(input.strafe, -1f, 1f),
            Mathf.Clamp(input.lift, -1f, 1f),
            Mathf.Clamp(input.throttle, -1f, 1f));
        bool braking = input.brake;
        bool keepForward = holdForward && !braking;

        Vector3 result = Vector3.zero;
        for (int i = 0; i < 3; i++)
        {
            float a = braking ? 0f : asked[i];
            float v = localVelocity[i];
            if (a != 0f)
            {
                if (a * v <= 0f)
                    result[i] = a * axisAcceleration[i]; // depuis l'arret ou contre le mouvement : pleine poussee
                else if (Mathf.Abs(v) < maxSpeed)
                    result[i] = a * axisAcceleration[i] * TaperShare(Mathf.Abs(v), maxSpeed, taper);
                else
                    // Au-dela du plafond (limiteur active en vitesse) : on redescend.
                    result[i] = -Mathf.Sign(v) * Mathf.Min(assistDecel, (Mathf.Abs(v) - maxSpeed) * assistResponse);
            }
            else if ((assistOn || braking) && !(i == 2 && keepForward))
            {
                result[i] = -Mathf.Clamp(v * assistResponse, -assistDecel, assistDecel);
            }
            else if (i == 2 && keepForward && v > maxSpeed)
            {
                // Regulateur au-dessus du plafond : on ne depasse pas la vitesse max.
                result[i] = -Mathf.Min(assistDecel, (v - maxSpeed) * assistResponse);
            }
        }
        return result;
    }

    /// <summary>
    /// Part de la poussee gardee a <paramref name="speed"/> sous <paramref name="top"/> :
    /// pleine jusqu'a (top - taper), puis decroit lineairement jusqu'a 0 a top.
    /// La navette se pose sur sa vitesse max au lieu de taper dedans.
    /// </summary>
    public static float TaperShare(float speed, float top, float taper)
    {
        if (taper <= 0f) return speed < top ? 1f : 0f;
        return Mathf.Clamp01((top - speed) / taper);
    }

    /// <summary>
    /// Vitesse angulaire cible (rad/s, repere local Unity) demandee par l'input.
    /// Unity est main gauche : nez haut = rotation negative autour de +X,
    /// nez droite = positive autour de +Y, aile droite basse = negative autour de +Z.
    /// </summary>
    public static Vector3 TargetAngularVelocity(ShuttleFlightInput input, Vector3 maxRatesDeg)
    {
        if (input.brake) return Vector3.zero;
        return new Vector3(
            -Mathf.Clamp(input.pitch, -1f, 1f) * maxRatesDeg.x,
            Mathf.Clamp(input.yaw, -1f, 1f) * maxRatesDeg.y,
            -Mathf.Clamp(input.roll, -1f, 1f) * maxRatesDeg.z) * Mathf.Deg2Rad;
    }

    /// <summary>Un pas de rate command : la vitesse angulaire tend vers la cible a accel bornee.</summary>
    public static Vector3 AngularStep(Vector3 currentLocal, Vector3 targetLocal, float accelRad, float deltaTime)
    {
        return Vector3.MoveTowards(currentLocal, targetLocal, Mathf.Max(0f, accelRad) * Mathf.Max(0f, deltaTime));
    }

    /// <summary>Portance aerodynamique (m/s2, vers le haut monde) : proportionnelle a la vitesse avant.</summary>
    public static float LiftAcceleration(float forwardSpeed, float liftCoefficient)
    {
        return forwardSpeed > 0f ? forwardSpeed * liftCoefficient : 0f;
    }
}
