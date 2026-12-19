using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Single access point to the players (ADR 0003, ETUDE_MULTIJOUEUR step 0.1).
/// Replaces the scattered FindFirstObjectByType&lt;PlayerControllerCC&gt;() / FindGameObjectWithTag("Player").
///
/// - <see cref="Local"/> : the player of this machine (HUD, camera, UI, sound, input).
/// - <see cref="Nearest"/>, <see cref="AnyWithin"/>, <see cref="GetWithin"/> : for world systems
///   (fauna, NPCs, threats...) that must reason on "the nearby players", not "the player".
///
/// Players register themselves through <see cref="PlayerIdentity"/> (added at runtime by
/// PlayerControllerCC.Awake). The registry is lazy: if it is still empty when asked (a system
/// whose Awake/Start runs before the player's), it falls back to a single scene search, once per
/// frame at most. In edit mode it only searches, it never adds a component to the scene.
/// </summary>
public static class PlayerRegistry
{
    static readonly List<PlayerIdentity> identities = new List<PlayerIdentity>();
    static readonly List<PlayerControllerCC> controllers = new List<PlayerControllerCC>();
    static int lastMissFrame = -1;

    /// <summary>Raised when a player joins the registry (spawned / enabled).</summary>
    public static event Action<PlayerControllerCC> Registered;
    /// <summary>Raised when a player leaves the registry (disabled / destroyed).</summary>
    public static event Action<PlayerControllerCC> Unregistered;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        // Play mode without domain reload: start clean.
        identities.Clear();
        controllers.Clear();
        lastMissFrame = -1;
        Registered = null;
        Unregistered = null;
    }

    // ------------------------------------------------------------------ registration

    internal static void Register(PlayerIdentity id)
    {
        if (id == null || identities.Contains(id)) return;
        identities.Add(id);
        controllers.Add(id.Controller);
        Registered?.Invoke(id.Controller);
    }

    internal static void Unregister(PlayerIdentity id)
    {
        int i = identities.IndexOf(id);
        if (i < 0) return;
        PlayerControllerCC pc = controllers[i];
        identities.RemoveAt(i);
        controllers.RemoveAt(i);
        Unregistered?.Invoke(pc);
    }

    static void Prune()
    {
        for (int i = identities.Count - 1; i >= 0; i--)
        {
            if (identities[i] == null || controllers[i] == null)
            {
                identities.RemoveAt(i);
                controllers.RemoveAt(i);
            }
        }
    }

    /// <summary>Lazy fallback: an empty registry searches the scene once (per frame at most).</summary>
    static PlayerControllerCC EnsurePopulated()
    {
        Prune();
        if (controllers.Count > 0) return null;
        if (Application.isPlaying && lastMissFrame == Time.frameCount) return null;

        PlayerControllerCC found = UnityEngine.Object.FindFirstObjectByType<PlayerControllerCC>();   // the one global search (never PlayerRegistry.Local here: recursion)
        if (found == null)
        {
            if (Application.isPlaying) lastMissFrame = Time.frameCount;
            return null;
        }
        if (!Application.isPlaying) return found;   // edit mode: never touch the scene

        PlayerIdentity id = found.GetComponent<PlayerIdentity>();
        if (id == null) id = found.gameObject.AddComponent<PlayerIdentity>();   // OnEnable registers it
        else if (id.isActiveAndEnabled) Register(id);
        return found;
    }

    // ------------------------------------------------------------------ queries

    /// <summary>All registered players (read only). Solo: one element (or none outside the Game scene).</summary>
    public static IReadOnlyList<PlayerControllerCC> All
    {
        get { EnsurePopulated(); return controllers; }
    }

    /// <summary>Number of registered players.</summary>
    public static int Count => All.Count;

    /// <summary>The player of this machine (solo: the only player). Null outside the Game scene.</summary>
    public static PlayerControllerCC Local
    {
        get
        {
            PlayerControllerCC editFound = EnsurePopulated();
            if (editFound != null && !Application.isPlaying) return editFound;
            for (int i = 0; i < identities.Count; i++)
                if (identities[i].IsLocal) return controllers[i];
            return null;
        }
    }

    /// <summary>Transform of the local player, or null.</summary>
    public static Transform LocalTransform
    {
        get { PlayerControllerCC p = Local; return p != null ? p.transform : null; }
    }

    /// <summary>GameObject of the local player, or null.</summary>
    public static GameObject LocalObject
    {
        get { PlayerControllerCC p = Local; return p != null ? p.gameObject : null; }
    }

    /// <summary>Identity of the local player, or null. Play mode only (edit mode: null, like the old singletons).</summary>
    public static PlayerIdentity LocalIdentity
    {
        get
        {
            if (!Application.isPlaying) return null;
            EnsurePopulated();
            for (int i = 0; i < identities.Count; i++)
                if (identities[i].IsLocal) return identities[i];
            return null;
        }
    }

    // State of the local player (ADR 0003, step 0.3: replaces the old static Instance of these components).
    // For the HUD, the UI and the input of this machine. Code acting on a given player (the one who interacts,
    // is hit, buys...) takes that player instead: PlayerIdentity.Of(who).Vitals...

    /// <summary>Survival state of the local player, or null.</summary>
    public static PlayerVitals LocalVitals { get { PlayerIdentity id = LocalIdentity; return id != null ? id.Vitals : null; } }
    /// <summary>Bag of the local player, or null.</summary>
    public static PlayerInventory LocalInventory { get { PlayerIdentity id = LocalIdentity; return id != null ? id.Inventory : null; } }
    /// <summary>Equipment of the local player, or null.</summary>
    public static PlayerEquipment LocalEquipment { get { PlayerIdentity id = LocalIdentity; return id != null ? id.Equipment : null; } }
    /// <summary>Purse of the local player, or null.</summary>
    public static PlayerWallet LocalWallet { get { PlayerIdentity id = LocalIdentity; return id != null ? id.Wallet : null; } }
    /// <summary>Weapon of the local player, or null.</summary>
    public static PlayerWeapon LocalWeapon { get { PlayerIdentity id = LocalIdentity; return id != null ? id.Weapon : null; } }

    // Posture and actions of the local player (ADR 0003, step 0.3b: replaces the old static facades
    // PlayerCrouch.IsCrouched, PlayerFireSeat.IsSeated, StealthMode.IsActive...). HUD, UI and input of this machine only.

    /// <summary>Crouched posture of the local player, or null.</summary>
    public static PlayerCrouch LocalCrouch { get { PlayerIdentity id = LocalIdentity; return id != null ? id.Crouch : null; } }
    /// <summary>Seat at a fire of the local player, or null.</summary>
    public static PlayerFireSeat LocalFireSeat { get { PlayerIdentity id = LocalIdentity; return id != null ? id.FireSeat : null; } }
    /// <summary>Weapon prop in hand of the local player, or null.</summary>
    public static PlayerHeldWeapon LocalHeldWeapon { get { PlayerIdentity id = LocalIdentity; return id != null ? id.HeldWeapon : null; } }
    /// <summary>Gear on the back of the local player, or null.</summary>
    public static PlayerBackGear LocalBackGear { get { PlayerIdentity id = LocalIdentity; return id != null ? id.BackGear : null; } }
    /// <summary>Sneaking state of the local player, or null.</summary>
    public static PlayerStealth LocalStealth { get { PlayerIdentity id = LocalIdentity; return id != null ? id.Stealth : null; } }

    /// <summary>Identity (IsLocal...) of a player, or null.</summary>
    public static PlayerIdentity IdentityOf(PlayerControllerCC player)
    {
        int i = controllers.IndexOf(player);
        return i >= 0 ? identities[i] : null;
    }

    /// <summary>True when <paramref name="who"/> belongs to the local player (or one of its children).</summary>
    public static bool IsLocal(Component who)
    {
        if (who == null) return false;
        PlayerControllerCC local = Local;
        return local != null && who.transform.IsChildOf(local.transform);
    }

    /// <summary>The player closest to <paramref name="position"/>, or null if there is none.</summary>
    public static PlayerControllerCC Nearest(Vector3 position)
    {
        return Nearest(position, out _);
    }

    /// <summary>The player closest to <paramref name="position"/>, with its squared distance.</summary>
    public static PlayerControllerCC Nearest(Vector3 position, out float sqrDistance)
    {
        PlayerControllerCC editFound = EnsurePopulated();
        if (editFound != null && !Application.isPlaying)
        {
            sqrDistance = (editFound.transform.position - position).sqrMagnitude;
            return editFound;
        }
        PlayerControllerCC best = null;
        sqrDistance = float.PositiveInfinity;
        for (int i = 0; i < controllers.Count; i++)
        {
            float d = (controllers[i].transform.position - position).sqrMagnitude;
            if (d < sqrDistance) { sqrDistance = d; best = controllers[i]; }
        }
        return best;
    }

    /// <summary>
    /// Transform of the player closest to <paramref name="position"/>, or null. On a network host, the other players'
    /// avatars count too (<see cref="PlayerAnchors"/>, step 0.6): the transform may carry no PlayerControllerCC.
    /// </summary>
    public static Transform NearestTransform(Vector3 position)
    {
        return PlayerAnchors.NearestTransform(position);
    }

    /// <summary>
    /// True when at least one player stands within <paramref name="radius"/> of <paramref name="position"/>
    /// (on a network host, the other players' avatars too: <see cref="PlayerAnchors"/>).
    /// </summary>
    public static bool AnyWithin(Vector3 position, float radius)
    {
        return PlayerAnchors.AnyWithin(position, radius);
    }

    /// <summary>Fills <paramref name="results"/> (cleared first) with the players within <paramref name="radius"/>.</summary>
    public static void GetWithin(Vector3 position, float radius, List<PlayerControllerCC> results)
    {
        results.Clear();
        IReadOnlyList<PlayerControllerCC> all = All;
        float r2 = radius * radius;
        for (int i = 0; i < all.Count; i++)
            if (all[i] != null && (all[i].transform.position - position).sqrMagnitude <= r2)
                results.Add(all[i]);
    }
}
