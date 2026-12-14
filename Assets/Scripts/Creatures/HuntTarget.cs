using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Quelque chose qu'une creature chasseuse peut reperer et poursuivre : le
/// joueur (<see cref="PlayerHuntTarget"/>) ou un PNJ (<see cref="NPCHuntTarget"/>).
///
/// Les cibles actives s'inscrivent dans un registre statique (OnEnable /
/// OnDisable) : la perception des creatures le parcourt au lieu de chercher
/// les objets de la scene a chaque evaluation.
///
/// La politique de chasse (abandon, morsure, cooldown) reste dans
/// <see cref="CreatureBrain"/> ; la cible ne decrit que ce qu'elle est et ce
/// que lui fait une morsure.
/// </summary>
public abstract class HuntTarget : MonoBehaviour
{
    static readonly List<HuntTarget> active = new List<HuntTarget>();

    /// <summary>Cibles actives (parcourir par index : pas d'allocation).</summary>
    public static IReadOnlyList<HuntTarget> Active => active;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { active.Clear(); }

    /// <summary>
    /// Une creature qui voit plusieurs cibles poursuit celle de plus haute
    /// priorite (joueur 10, PNJ 0), puis la plus proche.
    /// </summary>
    public abstract int Priority { get; }

    /// <summary>Le joueur ? (la creature le traque jusqu'au bout ; un PNJ n'est que poursuivi.)</summary>
    public abstract bool IsPlayer { get; }

    /// <summary>
    /// Un animal de l'ecosysteme (<see cref="CreatureHuntTarget"/>) : une proie
    /// a tuer et manger, poursuivie seulement par les predateurs affames.
    /// </summary>
    public virtual bool IsFood => false;

    /// <summary>Peut-elle etre vue / poursuivie en ce moment ?</summary>
    public abstract bool IsHuntable { get; }

    /// <summary>Position au sol (pieds) : sert a la poursuite et a la zone de morsure.</summary>
    public virtual Vector3 Position => transform.position;

    /// <summary>Point vise par la ligne de vue (torse).</summary>
    public abstract Vector3 AimPoint { get; }

    /// <summary>Rayon horizontal approximatif du corps (m).</summary>
    public virtual float BodyRadius => 0.5f;

    /// <summary>
    /// Facteur applique aux distances de detection des creatures (vue, odorat,
    /// curiosite, fuite) : 1 = normal, moins = plus discret (joueur en mode furtif).
    /// </summary>
    public virtual float DetectionScale => 1f;

    /// <summary>
    /// La creature <paramref name="biter"/> referme sa machoire sur la cible.
    /// Renvoie vrai si la morsure a eu un effet (joueur attrape).
    /// </summary>
    public abstract bool OnBitten(CreatureBrain biter);

    protected virtual void OnEnable() { active.Add(this); }

    protected virtual void OnDisable() { active.Remove(this); }
}
