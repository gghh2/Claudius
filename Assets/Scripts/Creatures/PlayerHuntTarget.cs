using UnityEngine;

/// <summary>
/// Le joueur en tant que proie. Ajoute automatiquement par
/// <see cref="PlayerControllerCC"/> (rien a placer dans la scene).
/// Chassable selon <see cref="PlayerHuntability"/> ; une morsure lui coute des
/// points de vie (<see cref="PlayerVitals.TakeBite"/> : raptor 25, ours 40, T-rex 90).
/// </summary>
public class PlayerHuntTarget : HuntTarget
{
    [Tooltip("Priorite face aux autres cibles (PNJ = 0) : le joueur passe avant.")]
    [SerializeField] int priority = 10;
    [Tooltip("Hauteur (m) visee depuis les pieds (le torse).")]
    [SerializeField] float aimHeight = 1.2f;

    public override int Priority => priority;
    public override bool IsPlayer => true;
    public override bool IsHuntable => PlayerHuntability.CanBeHunted(transform)
                                       && (PlayerVitals.Instance == null || !PlayerVitals.Instance.IsDead);
    public override Vector3 AimPoint => transform.position + Vector3.up * aimHeight;
    public override float DetectionScale => StealthMode.DetectionScale;

    public override bool OnBitten(CreatureBrain biter)
    {
        PlayerVitals vitals = PlayerVitals.Instance;
        if (vitals != null) return vitals.TakeBite(biter);
        // No vitals (should not happen in Game): the old « caught = back to the start ».
        return PlayerRespawn.TryCatchPlayer(biter != null ? biter.name : "creature");
    }
}
