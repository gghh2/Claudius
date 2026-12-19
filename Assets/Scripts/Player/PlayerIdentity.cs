using UnityEngine;

/// <summary>
/// Registers its player in <see cref="PlayerRegistry"/> while the GameObject is active.
/// Added at runtime by PlayerControllerCC.Awake (no prefab / scene change). Kept separate from
/// the controller on purpose: the controller component is sometimes disabled (death, loading),
/// the player must stay registered all the same.
/// </summary>
[DisallowMultipleComponent]
public class PlayerIdentity : MonoBehaviour
{
    PlayerControllerCC controller;

    /// <summary>The player's controller.</summary>
    public PlayerControllerCC Controller
    {
        get { if (controller == null) controller = GetComponent<PlayerControllerCC>(); return controller; }
    }

    /// <summary>
    /// True for the player of this machine. Solo: always true.
    /// Tomorrow (Netcode): the network owner (IsOwner of the NetworkObject).
    /// </summary>
    public bool IsLocal => true;

    // ------------------------------------------------------------------ player state (ADR 0003)
    // The player's own state lives on its GameObject (no static Instance): survival, bag, equipment,
    // purse, weapon. Cached GetComponent; a missing component reads as a real null (safe with ?.).

    PlayerVitals vitals;
    PlayerInventory inventory;
    PlayerEquipment equipment;
    PlayerWallet wallet;
    PlayerWeapon weapon;

    /// <summary>Health, hunger, thirst, fatigue of this player.</summary>
    public PlayerVitals Vitals => Cached(ref vitals);
    /// <summary>Bag of this player.</summary>
    public PlayerInventory Inventory => Cached(ref inventory);
    /// <summary>Equipment (tools, flask, weapons owned) of this player.</summary>
    public PlayerEquipment Equipment => Cached(ref equipment);
    /// <summary>Purse (credits) of this player.</summary>
    public PlayerWallet Wallet => Cached(ref wallet);
    /// <summary>Weapon in hand of this player.</summary>
    public PlayerWeapon Weapon => Cached(ref weapon);

    // Posture and actions of this player (step 0.3b: they used to be static facades over a private instance).
    PlayerCrouch crouch;
    PlayerBodyStates bodyStates;
    PlayerFireSeat fireSeat;
    PlayerHeldWeapon heldWeapon;
    PlayerBackGear backGear;
    PlayerRespawn respawn;
    PlayerUnstuck unstuck;
    PlayerStealth stealth;
    HuntInteraction hunt;

    /// <summary>Crouched posture (sneaking, low ceiling).</summary>
    public PlayerCrouch Crouch => Cached(ref crouch);
    /// <summary>Whole-body poses (death, lying, seated at a fire, getting up).</summary>
    public PlayerBodyStates BodyStates => Cached(ref bodyStates);
    /// <summary>Seat at a hamlet fire.</summary>
    public PlayerFireSeat FireSeat => Cached(ref fireSeat);
    /// <summary>Weapon prop shown in hand.</summary>
    public PlayerHeldWeapon HeldWeapon => Cached(ref heldWeapon);
    /// <summary>Gear shown on the back.</summary>
    public PlayerBackGear BackGear => Cached(ref backGear);
    /// <summary>Respawn and grace after it (null until the first respawn or grace).</summary>
    public PlayerRespawn Respawn => Cached(ref respawn);
    /// <summary>« Se débloquer » and the safe positions on the way.</summary>
    public PlayerUnstuck Unstuck => Cached(ref unstuck);
    /// <summary>Sneaking state (stealth mode).</summary>
    public PlayerStealth Stealth => Cached(ref stealth);
    /// <summary>The E actions of the hunt, gathering, cooking, fishing.</summary>
    public HuntInteraction Hunt => Cached(ref hunt);

    T Cached<T>(ref T field) where T : Component
    {
        if (field == null)
        {
            T c = GetComponent<T>();
            field = c != null ? c : null;
        }
        return field != null ? field : null;
    }

    /// <summary>The identity of the player <paramref name="who"/> belongs to (itself or a parent), or null.</summary>
    public static PlayerIdentity Of(Component who)
    {
        if (who == null) return null;
        PlayerIdentity id = who.GetComponentInParent<PlayerIdentity>();
        return id != null ? id : null;
    }

    /// <summary>The identity of the player <paramref name="who"/> belongs to (itself or a parent), or null.</summary>
    public static PlayerIdentity Of(GameObject who)
    {
        return who != null ? Of(who.transform) : null;
    }

    // State of the player a component belongs to (the one who acts, is hit, buys...), or null.
    public static PlayerVitals VitalsOf(Component who) { PlayerIdentity id = Of(who); return id != null ? id.Vitals : null; }
    public static PlayerInventory InventoryOf(Component who) { PlayerIdentity id = Of(who); return id != null ? id.Inventory : null; }
    public static PlayerEquipment EquipmentOf(Component who) { PlayerIdentity id = Of(who); return id != null ? id.Equipment : null; }
    public static PlayerWallet WalletOf(Component who) { PlayerIdentity id = Of(who); return id != null ? id.Wallet : null; }
    public static PlayerWeapon WeaponOf(Component who) { PlayerIdentity id = Of(who); return id != null ? id.Weapon : null; }
    public static PlayerCrouch CrouchOf(Component who) { PlayerIdentity id = Of(who); return id != null ? id.Crouch : null; }
    public static PlayerBodyStates BodyStatesOf(Component who) { PlayerIdentity id = Of(who); return id != null ? id.BodyStates : null; }
    public static PlayerFireSeat FireSeatOf(Component who) { PlayerIdentity id = Of(who); return id != null ? id.FireSeat : null; }
    public static PlayerHeldWeapon HeldWeaponOf(Component who) { PlayerIdentity id = Of(who); return id != null ? id.HeldWeapon : null; }
    public static PlayerBackGear BackGearOf(Component who) { PlayerIdentity id = Of(who); return id != null ? id.BackGear : null; }
    public static PlayerRespawn RespawnOf(Component who) { PlayerIdentity id = Of(who); return id != null ? id.Respawn : null; }
    public static PlayerUnstuck UnstuckOf(Component who) { PlayerIdentity id = Of(who); return id != null ? id.Unstuck : null; }
    public static PlayerStealth StealthOf(Component who) { PlayerIdentity id = Of(who); return id != null ? id.Stealth : null; }
    public static HuntInteraction HuntOf(Component who) { PlayerIdentity id = Of(who); return id != null ? id.Hunt : null; }

    void Awake()
    {
        // Purse and equipment are the player's own state (they used to be scene singletons): carried by the player.
        if (GetComponent<PlayerWallet>() == null) gameObject.AddComponent<PlayerWallet>();
        if (GetComponent<PlayerEquipment>() == null) gameObject.AddComponent<PlayerEquipment>();
    }

    void OnEnable()
    {
        if (Controller != null) PlayerRegistry.Register(this);
    }

    void OnDisable()
    {
        PlayerRegistry.Unregister(this);
    }
}
