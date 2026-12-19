using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// The player's gear on the back (<see cref="BackGear"/>): owned but not in hand. The spear goes to the
/// hand when equipped (<see cref="PlayerHeldWeapon"/>) and stays where it fell once thrown; the rod, the
/// fish spear or the spear go to the hand while fishing (<see cref="PlayerFishingAction.InHandItem"/>);
/// the bow shows once its slot has a model; the basket when the player owns
/// <see cref="BackGearProps.playerBasketItemId"/> (none today); the pickaxe leaves the back while in the fist
/// (<see cref="PlayerHandTool.HeldId"/>, breaking a rock). In first person the back gear only casts
/// its shadow. Installs itself on the player in any scene that has one.
/// </summary>
[DefaultExecutionOrder(90)]   // after PlayerHeldWeapon (it decides what is in hand), before FirstPersonHeldItem
public class PlayerBackGear : MonoBehaviour
{
    PlayerControllerCC player;
    CameraFollow view;
    float nextViewSearch;
    BackGear rack;
    PlayerHandTool hands;
    readonly bool[] wanted = new bool[System.Enum.GetValues(typeof(BackItem)).Length];

    /// <summary>Items on this player's back now (debug, captures, network avatar).</summary>
    public System.Collections.Generic.IReadOnlyList<BackItem> Items => rack != null ? rack.Shown : null;

    /// <summary>
    /// Transition only (ADR 0003 step 0.3b): the local player's items, for NetworkAvatarGear (lot mp_visuel) until it
    /// reads <c>PlayerIdentity.BackGearOf(player).Items</c>. Do not use in new code.
    /// </summary>
    public static System.Collections.Generic.IReadOnlyList<BackItem> Shown =>
        PlayerRegistry.LocalBackGear != null ? PlayerRegistry.LocalBackGear.Items : null;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        TryInstall();
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => TryInstall();

    static void TryInstall()
    {
        var p = PlayerRegistry.Local;
        if (p == null || p.GetComponent<PlayerBackGear>() != null) return;
        p.gameObject.AddComponent<PlayerBackGear>();
    }

    /// <summary>Rebuilds the items from the slots (tuning <see cref="BackGearProps"/> in Play).</summary>
    public void Rebuild()
    {
        if (rack != null) rack.Clear();
    }

    void Awake()
    {
        player = GetComponent<PlayerControllerCC>();
        hands = GetComponent<PlayerHandTool>();
    }

    void OnDestroy()
    {
        rack?.Clear();
    }

    void LateUpdate()
    {
        if (rack == null)
        {
            Animator body = player != null && player.animator != null ? player.animator : GetComponentInChildren<Animator>();
            if (body == null) return;
            rack = new BackGear(body, false);
        }
        System.Array.Clear(wanted, 0, wanted.Length);
        PlayerEquipment eq = PlayerIdentity.EquipmentOf(this);
        if (eq != null)
        {
            string fishing = PlayerFishingAction.InHandItem;
            PlayerWeapon weapon = PlayerIdentity.WeaponOf(this);
            PlayerHeldWeapon held = PlayerIdentity.HeldWeaponOf(this);
            bool spearInHand = held != null && held.Shown != null && held.ShownKind == WeaponKind.Spear
                               || fishing == WeaponCatalog.Spear;
            bool spearThrown = weapon != null && weapon.SpearThrown;
            wanted[(int)BackItem.Spear] = eq.Has(WeaponCatalog.Spear) && !spearInHand && !spearThrown;
            wanted[(int)BackItem.FishSpear] = eq.Has(FishCatalog.FishSpear) && fishing != FishCatalog.FishSpear;
            wanted[(int)BackItem.Rod] = Fishing.HasRod() && fishing != FishCatalog.Line && !Fishing.RodInHand;
            wanted[(int)BackItem.Bow] = eq.Has(WeaponCatalog.Bow)
                                        && !(weapon != null && weapon.Equipped != null && weapon.Equipped.kind == WeaponKind.Bow);
            string basket = BackGearProps.Load().playerBasketItemId;
            wanted[(int)BackItem.Basket] = !string.IsNullOrEmpty(basket) && eq.Has(basket);
            if (hands == null) hands = GetComponent<PlayerHandTool>();
            wanted[(int)BackItem.Pickaxe] = eq.Has(EquipmentCatalog.Pickaxe)
                                            && !(hands != null && hands.HeldId == EquipmentCatalog.Pickaxe);
        }
        rack.Show(wanted);

        if (view == null && Time.unscaledTime >= nextViewSearch)
        {
            nextViewSearch = Time.unscaledTime + 2f;
            view = FindFirstObjectByType<CameraFollow>();
        }
        rack.SetShadowsOnly(view != null && view.IsFirstPerson);
    }
}
