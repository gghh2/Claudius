using UnityEngine;

/// <summary>Who dealt a blow to an animal (SPEC_survie §1.4).</summary>
public enum DamageSourceKind { Creature, Player, NPCHunter }

/// <summary>
/// One blow to an animal, in « bite units »: <see cref="CreatureLife.TakeDamage"/> divides
/// <see cref="amount"/> by the victim's toughness (a healthy adult has 1 health × toughness),
/// so a rifle bullet (1) kills a rabbit in 1 shot, a raptor in 2, a bear in 4, a T-rex in 12.
/// </summary>
public struct DamageInfo
{
    public float amount;
    public DamageSourceKind source;
    /// <summary>The attacker as a target (player, NPC, the biting animal); null if unknown.</summary>
    public HuntTarget attacker;
    /// <summary>Impact point (bullet, arrow, blade).</summary>
    public Vector3 point;
    /// <summary>Where the blow came from (shooter, biter): the victim flees from or charges there.</summary>
    public Vector3 origin;
    public bool headshot;

    public DamageInfo(float amount, DamageSourceKind source, HuntTarget attacker, Vector3 point, Vector3 origin)
    {
        this.amount = amount;
        this.source = source;
        this.attacker = attacker;
        this.point = point;
        this.origin = origin;
        headshot = false;
    }

    public bool ByHuman { get { return source != DamageSourceKind.Creature; } }
}
