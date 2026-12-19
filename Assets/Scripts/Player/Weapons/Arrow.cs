using UnityEngine;

/// <summary>
/// An arrow shot by the bow (<see cref="PlayerWeapon"/>): silent, 60 % chance to be
/// recoverable after any impact (else it breaks; 45 % for a stone-flake point,
/// <see cref="WeaponCatalog.ArrowRecoverChanceOf"/>); one on the ground disappears after
/// <see cref="GroundLifeSeconds"/>. Picked up (E) it goes back to the inventory as the arrow
/// it was (fleche, fleche_ferree since Lot C2, fleche_eclat since the lot « ressources »).
/// </summary>
public class Arrow : WeaponProjectile
{
    const float GroundLifeSeconds = 600f;

    public override string PickUpLabel { get { return "Ramasser la flèche (" + GameInput.Label(GameAction.Interact, "E") + ")"; } }
    protected override float Length { get { return 0.75f; } }
    protected override float Thickness { get { return 0.018f; } }
    protected override Color Tint { get { return new Color(0.55f, 0.42f, 0.27f); } }

    string itemId = WeaponCatalog.Arrow;

    protected override GameObject BuildModel() => NPCChoreTools.BuildArrowProjectile();

    /// <summary>The arrow's item (network state, lot mp_requetes_2).</summary>
    protected override string NetItem { get => itemId; set => itemId = string.IsNullOrEmpty(value) ? WeaponCatalog.Arrow : value; }
    /// <summary>An arrow at rest that the host took over from a client: it lasts as long as one of its own.</summary>
    protected override float NetLifeSeconds => GroundLifeSeconds;

    public static Arrow Shoot(Vector3 position, Vector3 velocity, float damage, HuntTarget by, Transform ignoreRoot,
        string ammoId = WeaponCatalog.Arrow)
    {
        Arrow a = Create<Arrow>("Arrow");
        a.itemId = string.IsNullOrEmpty(ammoId) ? WeaponCatalog.Arrow : ammoId;
        a.Launch(position, velocity, damage, true, by, ignoreRoot);
        return a;
    }

    protected override void OnLanded(bool hitAnimal)
    {
        Recoverable = Random.value < WeaponCatalog.ArrowRecoverChanceOf(itemId);
        if (Recoverable) Destroy(gameObject, GroundLifeSeconds);
    }

    protected override void GiveBack(PlayerIdentity who)
    {
        if (who.Inventory != null) who.Inventory.AddItem(itemId, 1, "");
        RequestFeedback.Info(who, "Flèche récupérée.");
    }
}
