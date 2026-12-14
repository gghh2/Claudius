using UnityEngine;

/// <summary>
/// An arrow shot by the bow (<see cref="PlayerWeapon"/>): silent, 60 % chance to be
/// recoverable after any impact (else it breaks); one on the ground disappears after
/// <see cref="GroundLifeSeconds"/>. Picked up (E) it goes back to the inventory (fleche).
/// </summary>
public class Arrow : WeaponProjectile
{
    const float GroundLifeSeconds = 600f;

    public override string PickUpLabel { get { return "Ramasser la flèche (E)"; } }
    protected override float Length { get { return 0.75f; } }
    protected override float Thickness { get { return 0.018f; } }
    protected override Color Tint { get { return new Color(0.55f, 0.42f, 0.27f); } }

    public static Arrow Shoot(Vector3 position, Vector3 velocity, float damage, HuntTarget by, Transform ignoreRoot)
    {
        Arrow a = Create<Arrow>("Arrow");
        a.Launch(position, velocity, damage, true, by, ignoreRoot);
        return a;
    }

    protected override void OnLanded(bool hitAnimal)
    {
        Recoverable = Random.value < WeaponCatalog.ArrowRecoverChance;
        if (Recoverable) Destroy(gameObject, GroundLifeSeconds);
    }

    protected override void GiveBack()
    {
        if (PlayerInventory.Instance != null) PlayerInventory.Instance.AddItem(WeaponCatalog.Arrow, 1, "");
        if (NotificationManager.Instance != null) NotificationManager.Instance.ShowInfo("Flèche récupérée.");
    }
}
