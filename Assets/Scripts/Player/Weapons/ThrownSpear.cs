using UnityEngine;

/// <summary>
/// The spear once thrown (<see cref="PlayerWeapon"/>, hold then release the click): it flies,
/// sticks in the animal or the ground and always stays there until picked up (E); meanwhile
/// the spear slot is empty. Never lost: if the body it is in disappears it falls to the ground.
/// </summary>
public class ThrownSpear : WeaponProjectile
{
    public override string PickUpLabel { get { return "Ramasser la lance (E)"; } }
    protected override float Length { get { return 2.0f; } }
    protected override float Thickness { get { return 0.035f; } }
    protected override Color Tint { get { return new Color(0.47f, 0.35f, 0.22f); } }

    protected override GameObject BuildModel() => NPCChoreTools.BuildSpearProjectile();

    public static ThrownSpear Throw(Vector3 position, Vector3 velocity, float damage, HuntTarget by, Transform ignoreRoot)
    {
        ThrownSpear s = Create<ThrownSpear>("ThrownSpear");
        s.Launch(position, velocity, damage, false, by, ignoreRoot);
        return s;
    }

    protected override void OnLanded(bool hitAnimal)
    {
        Recoverable = true;
    }

    protected override void GiveBack()
    {
        if (PlayerWeapon.Instance != null) PlayerWeapon.Instance.OnSpearRecovered();
        if (NotificationManager.Instance != null) NotificationManager.Instance.ShowInfo("Lance récupérée.");
    }
}
