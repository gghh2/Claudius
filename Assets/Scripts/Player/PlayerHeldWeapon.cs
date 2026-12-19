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
/// back every frame here.
/// While the bow is drawn (<see cref="PlayerWeapon.IsDrawingBow"/>) an arrow lies nocked on it (BUG-20261215-215829):
/// the arrow model (<see cref="NPCChoreTools.BuildArrowProjectile"/>) in the bow's space, point just past the grip,
/// shaft back along the string side (−Y) toward the drawing hand.
/// The fishing rod (key 4, BUG-20261215-224131) is the NPCs' rod model (<see cref="NPCChoreTools.Build"/>, ChoreKind.Fish)
/// in the right fist; the line cast uses this very prop (<see cref="PlayerFishingAction"/>).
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

    PlayerControllerCC player;
    PlayerVitals vitals;
    readonly Held knife = new Held();
    readonly Held spear = new Held();
    readonly Held bow = new Held();
    readonly Held rod = new Held();
    Held shown;
    PlayerTorch torch;
    GameObject nockedArrow;
    bool nockFailed;
    bool restPosed;

    /// <summary>Nocked arrow in the bow's space (model: grip at the origin, limbs ±Z, string toward −Y).</summary>
    static readonly Vector3 NockPoint = new Vector3(0.015f, 0.09f, 0f);

    /// <summary>
    /// The rod at rest (BUG-20261215-225820): raised ahead and a little out to the right, about 45° (its model sits
    /// ~10° over the fist's +Z), whatever the arms clip does with the fist; the line stays wound (the Tip's
    /// hanging thread hidden). While fishing (<see cref="PlayerFishingAction.Active"/>) the fist moves it.
    /// </summary>
    const float RodRestPitch = 35f, RodRestYaw = 12f;

    /// <summary>
    /// The bow at rest (BACKLOG: tenu à l'horizontale hors visée): the fist is upright in the idle clip, so the bow's
    /// limbs (+Z) lay flat at the hip. Out of the draw and of any action, the limbs stand up, the top a little forward
    /// (degrees from vertical), the string (−Y) toward the back.
    /// </summary>
    const float BowRestForwardTilt = 18f;

    /// <summary>
    /// The knife at rest (BACKLOG: peu lisible, collé à la jambe): out of any action, the blade (+Z) points forward,
    /// a little down and out from the thigh, edge (+Y) down, so its outline reads against the body.
    /// </summary>
    const float KnifeRestPitch = 25f, KnifeRestYaw = 20f;

    /// <summary>The arrow on the bow while drawn, or null (first person turns it toward the aim: FirstPersonHeldItem).</summary>
    public Transform NockedArrow => nockedArrow != null && nockedArrow.activeSelf ? nockedArrow.transform : null;

    /// <summary>The weapon prop shown in hand now, or null.</summary>
    public Transform Shown => shown != null ? shown.prop.transform : null;

    /// <summary>Kind of the weapon prop shown in hand (meaningful only when <see cref="Shown"/> is not null).</summary>
    public WeaponKind ShownKind =>
        shown == spear ? WeaponKind.Spear
        : shown == bow ? WeaponKind.Bow
        : shown == rod ? WeaponKind.Rod
        : WeaponKind.Knife;

    /// <summary>Hand holding the shown prop (meaningful only when <see cref="Shown"/> is not null).</summary>
    public HumanBodyBones ShownHand => shown != null ? shown.hand : HumanBodyBones.RightHand;

    /// <summary>
    /// What this player shows in hand, for its network avatar (<see cref="NetworkAvatarGear"/>): the weapon kind, the
    /// fist, whether the rest pose applies (<see cref="PoseAtRest"/>) and whether an arrow is nocked. False: nothing shown.
    /// </summary>
    public bool TryGetShown(out WeaponKind kind, out HumanBodyBones hand, out bool atRest, out bool nocked)
    {
        kind = WeaponKind.Knife;
        hand = HumanBodyBones.RightHand;
        atRest = nocked = false;
        if (shown == null || shown.prop == null || !shown.prop.activeSelf) return false;
        kind = shown == spear ? WeaponKind.Spear : shown == bow ? WeaponKind.Bow : shown == rod ? WeaponKind.Rod : WeaponKind.Knife;
        hand = shown.hand;
        atRest = restPosed;
        nocked = nockedArrow != null && nockedArrow.activeSelf;
        return true;
    }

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
        if (p == null || p.GetComponent<PlayerHeldWeapon>() != null) return;
        p.gameObject.AddComponent<PlayerHeldWeapon>();
    }

    void Awake()
    {
        player = GetComponent<PlayerControllerCC>();
        vitals = GetComponent<PlayerVitals>();
        torch = GetComponent<PlayerTorch>();
        // The 2D strafe locomotion rides along with the held weapons (the side step is made while aiming).
        if (GetComponent<PlayerStrafeLocomotion>() == null) gameObject.AddComponent<PlayerStrafeLocomotion>();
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
        UpdateNock();
        restPosed = false;
        if (shown == null) return;
        // Back in the fist (the first-person view moved it last frame).
        shown.prop.transform.localPosition = shown.localPosition;
        shown.prop.transform.localRotation = shown.localRotation;
        restPosed = shown == rod ? !PlayerFishingAction.Active : (shown == bow || shown == knife) && AtRest();
        if (restPosed) PoseAtRest(shown.prop.transform, shown == rod ? WeaponKind.Rod : shown == bow ? WeaponKind.Bow : WeaponKind.Knife, transform);
    }

    /// <summary>
    /// The rest pose of a weapon prop in hand, from the axes of <paramref name="body"/>: the rod raised ahead, the bow
    /// upright, the knife pointing forward and out. Also the network avatar's (<see cref="NetworkAvatarGear"/>).
    /// </summary>
    public static void PoseAtRest(Transform prop, WeaponKind kind, Transform body)
    {
        if (kind == WeaponKind.Rod)
        {
            Vector3 dir = Quaternion.AngleAxis(RodRestYaw, body.up) * Quaternion.AngleAxis(-RodRestPitch, body.right) * body.forward;
            prop.rotation = Quaternion.LookRotation(dir, body.up);
        }
        else if (kind == WeaponKind.Bow)
        {
            // Limbs up, top tilted forward; the belly (+Y, away from the string) faces forward.
            Vector3 limbs = Quaternion.AngleAxis(BowRestForwardTilt, body.right) * body.up;
            prop.rotation = Quaternion.LookRotation(limbs, body.forward);
        }
        else if (kind == WeaponKind.Knife)
        {
            // Outward = toward the side of the holding hand (the right).
            Vector3 blade = Quaternion.AngleAxis(KnifeRestYaw, body.up) * Quaternion.AngleAxis(KnifeRestPitch, body.right) * body.forward;
            prop.rotation = Quaternion.LookRotation(blade, -body.up);
        }
    }

    PlayerWeaponAnimator weaponAnimator;

    /// <summary>No draw, no attack, no kneeling action, on foot: the rest poses apply.</summary>
    bool AtRest()
    {
        PlayerWeapon weapon = PlayerIdentity.WeaponOf(this);
        if (weapon != null && (weapon.IsDrawingBow || weapon.Charge > 0f)) return false;
        if (weaponAnimator == null) weaponAnimator = GetComponent<PlayerWeaponAnimator>();
        if (weaponAnimator != null && weaponAnimator.Acting) return false;
        return PlayerIdentity.HuntOf(this)?.HasOffer != true || !GameInput.Held(GameAction.Interact, KeyCode.E);   // butchering holds E: the knife follows the hand
    }

    /// <summary>The arrow on the string while the bow is drawn, hidden otherwise (built once, on the bow prop).</summary>
    void UpdateNock()
    {
        PlayerWeapon weapon = PlayerIdentity.WeaponOf(this);
        bool want = shown == bow && bow.prop != null && weapon != null && weapon.IsDrawingBow;
        if (want && nockedArrow == null && !nockFailed)
        {
            nockedArrow = BuildNock(bow.prop.transform);
            if (nockedArrow == null) { nockFailed = true; return; }   // no arrow model: nothing to show
        }
        // Every frame: first person turned it toward the aim last frame (FirstPersonHeldItem).
        if (nockedArrow != null && want) PoseNock(nockedArrow.transform);
        if (nockedArrow != null && nockedArrow.activeSelf != want) nockedArrow.SetActive(want);
    }

    /// <summary>The arrow on the string of <paramref name="bowProp"/> (not posed yet); null without an arrow model.</summary>
    public static GameObject BuildNock(Transform bowProp)
    {
        GameObject arrow = NPCChoreTools.BuildArrowProjectile();
        if (arrow == null) return null;
        arrow.name = "NockedArrow";
        arrow.transform.SetParent(bowProp, false);
        return arrow;
    }

    /// <summary>Arrow space: point at the origin, shaft toward −Z. Point forward (+Y of the bow), shaft to the string.</summary>
    public static void PoseNock(Transform arrow)
    {
        arrow.localPosition = NockPoint;
        arrow.localRotation = Quaternion.LookRotation(Vector3.up, Vector3.forward);
    }

    Held Wanted()
    {
        PlayerWeapon weapon = PlayerIdentity.WeaponOf(this);
        if (weapon == null || weapon.Equipped == null || player == null) return null;
        if (vitals != null && vitals.IsDead) return null;
        if (player.IsSwimming()) return null;
        switch (weapon.Equipped.kind)
        {
            case WeaponKind.Knife: return Ready(knife, WeaponKind.Knife);
            case WeaponKind.Spear: return weapon.SpearThrown ? null : Ready(spear, WeaponKind.Spear);
            case WeaponKind.Bow: return Ready(bow, WeaponKind.Bow);
            case WeaponKind.Rod: return Ready(rod, WeaponKind.Rod);
            default: return null;
        }
    }

    /// <summary>The bow in the left fist (the bow clips hold it there), in the right one while the torch is lit.</summary>
    HumanBodyBones HandFor(WeaponKind kind)
    {
        if (kind != WeaponKind.Bow) return HumanBodyBones.RightHand;
        return torch != null && torch.IsOn ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand;
    }

    /// <summary>
    /// The prop of a weapon in hand, inactive, in the fist's tool space (<see cref="NPCChoreTools.Attach"/>); null without a
    /// model (the bow). Also the network avatar's (<see cref="NetworkAvatarGear"/>).
    /// </summary>
    public static GameObject BuildProp(WeaponKind kind)
    {
        GameObject prop = kind == WeaponKind.Spear ? NPCChoreTools.BuildSpear()
                        : kind == WeaponKind.Bow ? NPCChoreTools.BuildBow()
                        : kind == WeaponKind.Rod ? NPCChoreTools.Build(ChoreKind.Fish)
                        : BuildKnife();
        if (prop == null) return null;
        prop.name = "PlayerWeapon_" + kind;
        if (kind == WeaponKind.Rod)
        {
            // The line wound on the rod in hand: no thread hanging to the ground (BUG-20261215-225820).
            foreach (Transform t in prop.GetComponentsInChildren<Transform>(true))
                if (t.name == "Tip") { foreach (Transform c in t) c.gameObject.SetActive(false); break; }
        }
        return prop;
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
        GameObject prop = BuildProp(kind);
        if (prop == null)
        {
            held.failed = true; // no bow model: nothing to show
            return null;
        }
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
