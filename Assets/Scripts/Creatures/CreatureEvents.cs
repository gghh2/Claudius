using System;
using UnityEngine;

/// <summary>Gravite croissante d'un incident avec une creature.</summary>
public enum CreatureIncidentKind
{
    /// <summary>La victime a vu la creature et a fui.</summary>
    Spotted = 0,
    /// <summary>La creature lui a fonce dessus.</summary>
    Chased = 1,
    /// <summary>La creature a referme sa machoire sur elle (PNJ : sans effet ; joueur : croque).</summary>
    Bitten = 2
}

/// <summary>Un incident entre une creature et une proie (PNJ ou joueur).</summary>
public struct CreatureIncident
{
    public CreatureBrain Creature;
    public Transform Victim;
    public bool VictimIsPlayer;
    public CreatureIncidentKind Kind;
    public Vector3 Position;
}

/// <summary>
/// Canal d'evenements des creatures : le code des creatures et des PNJ y
/// publie les incidents sans rien savoir de qui ecoute (memoire des PNJ,
/// dialogue IA...). Voir <see cref="CreatureIncidentRecorder"/>.
/// </summary>
public static class CreatureEvents
{
    public static event Action<CreatureIncident> IncidentOccurred;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { IncidentOccurred = null; }

    public static void Raise(CreatureBrain creature, Transform victim, bool victimIsPlayer, CreatureIncidentKind kind)
    {
        if (creature == null || victim == null) return;
        var handler = IncidentOccurred;
        if (handler == null) return;
        handler(new CreatureIncident
        {
            Creature = creature,
            Victim = victim,
            VictimIsPlayer = victimIsPlayer,
            Kind = kind,
            Position = victim.position
        });
    }
}
