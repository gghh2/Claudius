using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// The weapon in hand is seen (BUG-20261214-200039): while <see cref="PlayerWeapon"/> has the knife
/// (or the spear, until thrown) equipped, a prop sits in the right fist, placed by
/// <see cref="NPCChoreTools.Attach"/> (oriented from the hand's own bones, whatever the rig).
/// The knife, the spear and the bow are real models (<see cref="HeldWeaponProps"/>, colliders and rigidbody
/// removed); without that asset the knife and the spear are primitives like the NPCs' tools, the bow is not
/// shown. The bow sits in the left fist, as the bow clips hold it, but goes to the right one while the
/// torch is lit (<see cref="PlayerTorch"/>, left hand).
/// Hidden when the hands are (dead, swimming). In first person, <see cref="FirstPersonHeldItem"/>
/// moves the shown prop to a fixed point of the view, as for the torch; the pose in the fist is put
/// back every frame here. The rifle has no prop yet (BACKLOG).
/// Installs itself on the player in any scene that has one.
/// </summary>
public class PlayerHeldWeapon : MonoBehaviour
{
    class Held
    {
        public GameObject prop;
        public Vector3 localPosition;
        public Quaternion localRotation;
        public bool failed;
        public HumanBodyBones hand = HumanBodyBones.RightHand;
    }

    static PlayerHeldWeapon instance;

    PlayerControllerCC player;
    PlayerVitals vitals;
    readonly Held knife = new Held();
    readonly Held spear = new Held();
    readonly Held bow = new Held();
    Held shown;
    PlayerTorch torch;

    /// <summary>The weapon prop shown in hand now, or null.</summary>
    public static Transform Shown => instance != null && instance.shown != null ? instance.shown.prop.transform : null;

    /// <summary>Kind of the weapon prop shown in hand (meaningful only when <see cref="Shown"/> is not null).</summary>
    public static WeaponKind ShownKind =>
        instance == null ? WeaponKind.Knife
        : instance.shown == instance.spear ? WeaponKind.Spear
        : instance.shown == instance.bow ? WeaponKind.Bow
        : WeaponKind.Knife;

    /// <summary>Hand holding the shown prop (meaningful only when <see cref="Shown"/> is not null).</summary>
    public static HumanBodyBones ShownHand => instance != null && instance.shown != null ? instance.shown.hand : HumanBodyBones.RightHand;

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
        var p = FindFirstObjectByType<PlayerControllerCC>();
        if (p == null || p.GetComponent<PlayerHeldWeapon>() != null) return;
        p.gameObject.AddComponent<PlayerHeldWeapon>();
    }

    void Awake()
    {
        instance = this;
        player = GetComponent<PlayerControllerCC>();
        vitals = GetComponent<PlayerVitals>();
        torch = GetComponent<PlayerTorch>();
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    /// <summary>After the Animator (the fist has moved), before FirstPersonHeldItem (order 100).</summary>
    void LateUpdate()
    {
        Held want = Wanted();
        if (want != shown)
        {
            if (shown != null && shown.prop != null) shown.prop.SetActive(false);
            shown = want;
            if (shown != null) shown.prop.SetActive(true);
        }
        if (shown == null) return;
        // Back in the fist (the first-person view moved it last frame).
        shown.prop.transform.localPosition = shown.localPosition;
        shown.prop.transform.localRotation = shown.localRotation;
    }

    Held Wanted()
    {
        PlayerWeapon weapon = PlayerWeapon.Instance;
        if (weapon == null || weapon.Equipped == null || player == null) return null;
        if (vitals != null && vitals.IsDead) return null;
        if (player.IsSwimming()) return null;
        switch (weapon.Equipped.kind)
        {
            case WeaponKind.Knife: return Ready(knife, WeaponKind.Knife);
            case WeaponKind.Spear: return weapon.SpearThrown ? null : Ready(spear, WeaponKind.Spear);
            case WeaponKind.Bow: return Ready(bow, WeaponKind.Bow);
            default: return null; // rifle: no prop yet
        }
    }

    /// <summary>The bow in the left fist (the bow clips hold it there), in the right one while the torch is lit.</summary>
    HumanBodyBones HandFor(WeaponKind kind)
    {
        if (kind != WeaponKind.Bow) return HumanBodyBones.RightHand;
        return torch != null && torch.IsOn ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand;
    }

    /// <summary>The knife model from <see cref="HeldWeaponProps"/>, inactive; the primitive one without it.</summary>
    static GameObject BuildKnife()
    {
        HeldWeaponProps props = HeldWeaponProps.Load();
        if (props == null || props.knifePrefab == null) return NPCChoreTools.BuildKnife();
        var root = new GameObject("HeldWeapon_Knife");
        root.SetActive(false); // the model's colliders never reach the physics scene
        GameObject model = Instantiate(props.knifePrefab, root.transform, false);
        model.transform.localPosition = props.knifeGripOffset;
        model.transform.localRotation = Quaternion.Euler(props.knifeGripEuler);
        model.transform.localScale = Vector3.one * Mathf.Max(0.01f, props.knifeScale);
        StripPhysics(model);
        return root;
    }

    /// <summary>A held prop is a picture: no collider, no rigidbody.</summary>
    static void StripPhysics(GameObject model)
    {
        foreach (Rigidbody rb in model.GetComponentsInChildren<Rigidbody>(true)) Destroy(rb);
        foreach (Collider c in model.GetComponentsInChildren<Collider>(true))
        {
            c.enabled = false;
            Destroy(c);
        }
    }

    /// <summary>The prop of <paramref name="kind"/>, built and put in the right fist on first use; null if no hand bone.</summary>
    Held Ready(Held held, WeaponKind kind)
    {
        HumanBodyBones hand = HandFor(kind);
        if (held.prop != null && held.hand != hand)
        {
            // The torch was lit or put out: the bow changes hands.
            if (shown == held) shown = null;
            Destroy(held.prop);
            held.prop = null;
        }
        if (held.prop != null) return held;
        if (held.failed) return null;
        Animator body = player.animator != null ? player.animator : GetComponentInChildren<Animator>();
        GameObject prop = kind == WeaponKind.Spear ? NPCChoreTools.BuildSpear()
                        : kind == WeaponKind.Bow ? NPCChoreTools.BuildBow()
                        : BuildKnife();
        if (prop == null)
        {
            held.failed = true; // no bow model: nothing to show
            return null;
        }
        prop.name = "PlayerWeapon_" + kind;
        if (!NPCChoreTools.Attach(prop, body, hand))
        {
            Destroy(prop);
            held.failed = true;
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
                Debug.LogWarning($"[Weapon] Pas d'os de main droite : {kind} non affiché.");
            return null;
        }
        held.prop = prop;
        held.hand = hand;
        held.localPosition = prop.transform.localPosition;
        held.localRotation = prop.transform.localRotation;
        return held;
    }
}
