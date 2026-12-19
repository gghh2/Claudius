using UnityEngine;

/// <summary>
/// The player in the saddle of his pack beast (user decision of 2026-12-16 « monture »), on the player's own
/// GameObject (ADR 0003: no singleton). The beast holds the world side (DomesticAnimal.Ride.cs: TryMount / Dismount,
/// it moves, tires, refuses deep water, throws its rider off); this component holds the body:
///   - E by his beast (<see cref="PlayerBeasts"/>: a tap; holding E leads it or sends it home) gets him into the
///     saddle: the controller and the CharacterController stand aside, the seated pose plays
///     (<see cref="PlayerBodyStates.SitAtFire"/>: the Sitting clips, the UAL library has no riding clip), the thighs
///     are spread round its back after the animation (<see cref="PoseLegs"/>), and the body is set on the saddle
///     every frame (<see cref="PlaceOnSaddle"/>): the camera follows him as usual;
///   - the move keys (axes « Horizontal » / « Vertical », ZQSD or arrows) steer it, relative to the view as on foot;
///     Shift: the trot;
///   - no weapon (put away), no jump; E again (no NPC nor action in focus): he gets off on its left side, then it
///     follows him; also off when it is hurt, in deep water, dead, at a time skip, or when he dies;
///   - a save in the saddle stores the ground point beside the beast (<see cref="SavePositionOf"/>): the game loads
///     with him on foot next to it.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-60)]   // steers before the beasts decide (CreatureBrain -50); seats before the camera (CameraFollow -50)
public class PlayerRiding : MonoBehaviour
{
    const float StandUpTimeout = 2.5f;
    const float WeaponNoticeInterval = 4f;
    /// <summary>Thighs lowered from the chair pose (degrees), so the knees fall along the flanks.</summary>
    const float ThighPitch = 38f;
    const float MinSplay = 12f, MaxSplay = 58f;
    /// <summary>Thigh length and half the hip width of the rider (m, body scale 1): the splay clears the beast's flanks.</summary>
    const float ThighLength = 0.45f, HipHalfWidth = 0.1f;

    DomesticAnimal mount;
    PlayerControllerCC player;
    CharacterController cc;
    PlayerVitals vitals;
    PlayerWeapon weapon;
    Animator animator;
    Transform leftThigh, rightThigh;
    float splay;
    bool seatedPose;
    bool standing;
    float standingSince;
    bool wasWinded;
    float weaponNoticeAt = float.MinValue;
    int offFrame = -1;

    /// <summary>The beast he rides (null: on foot).</summary>
    public DomesticAnimal Mount => mount;
    public bool IsMounted => mount != null;

    /// <summary>E got him off the saddle this frame: the same press does not put him back on.</summary>
    public bool TookKeyThisFrame => offFrame == Time.frameCount;

    /// <summary>The riding of <paramref name="who"/> (the component is added on first use).</summary>
    public static PlayerRiding Of(GameObject who)
    {
        if (who == null) return null;
        PlayerRiding r = who.GetComponent<PlayerRiding>();
        return r != null ? r : who.AddComponent<PlayerRiding>();
    }

    /// <summary>True while <paramref name="who"/> sits on a beast.</summary>
    public static bool IsRiding(GameObject who) => who != null && who.TryGetComponent(out PlayerRiding r) && r.mount != null;

    /// <summary>
    /// Where the save puts <paramref name="who"/>: in the saddle, the ground beside his beast (the ride is not saved,
    /// the beast is: it follows him again after the load); else where he stands.
    /// </summary>
    public static Vector3 SavePositionOf(GameObject who)
    {
        if (who == null) return Vector3.zero;
        if (who.TryGetComponent(out PlayerRiding r) && r.mount != null) return r.mount.DismountPointFor(who);
        return who.transform.position;
    }

    void Awake()
    {
        player = GetComponent<PlayerControllerCC>();
        cc = GetComponent<CharacterController>();
        vitals = GetComponent<PlayerVitals>();
        weapon = GetComponent<PlayerWeapon>();
    }

    void OnEnable()
    {
        SaveGameManager.OnGameLoaded += OnGameLoaded;
    }

    void OnDisable()
    {
        SaveGameManager.OnGameLoaded -= OnGameLoaded;
        if (mount != null) GetOff(null, false);
    }

    /// <summary>A save was loaded while in the saddle: on foot where the save put him (its pens put the beast back).</summary>
    void OnGameLoaded()
    {
        if (mount == null) return;
        if (mount && mount.Rider == gameObject) mount.Dismount(gameObject, out _);
        Land(transform.position);
    }

    // ───────────────────────── Mount / get off ─────────────────────────

    /// <summary>On foot, free to climb on (no swim, ladder, seat, line out, time skip...). <paramref name="why"/>: the refusal.</summary>
    public bool CanMountNow(out string why)
    {
        why = null;
        if (mount != null || standing) return false;
        if (player == null) return false;
        if (vitals != null && vitals.IsDead) return false;
        if (TimeSkipDirector.IsBusy) return false;
        if (player.IsSwimming()) { why = "Impossible en nageant."; return false; }
        if (player.IsClimbing || PlayerIdentity.FireSeatOf(this)?.IsSeated == true) return false;
        if (PlayerFishingAction.Active) { why = "Rangez d'abord votre ligne."; return false; }
        if (cc != null && cc.enabled && !cc.isGrounded) return false;
        return true;
    }

    /// <summary>Gets into the saddle of <paramref name="beast"/> (the world request is the beast's TryMount).</summary>
    public bool TryRide(DomesticAnimal beast)
    {
        if (beast == null) return false;
        if (!CanMountNow(out string why)) { Notify(why); return false; }
        if (!beast.TryMount(gameObject, out string refusal)) { Notify(refusal); return false; }

        mount = beast;
        standing = false;
        wasWinded = beast.IsWinded;
        if (weapon != null && weapon.Equipped != null) weapon.Equip(null);
        player.EnableControls(false);
        if (cc != null) cc.enabled = false;   // the body is set on the saddle each frame: no collision, no gravity
        seatedPose = PlayerIdentity.BodyStatesOf(this)?.SitAtFire(true) == true;
        ResolveLegs(beast);
        PlaceOnSaddle();
        Notify($"En selle : déplacements pour la diriger, {GameInput.Label(GameAction.Sprint, "Maj")} pour le trot, " +
               $"{GameInput.Label(GameAction.Interact, "E")} pour descendre.");
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
            Debug.Log($"[Player] En selle sur {beast.name} (pose assise : {seatedPose}, écart des cuisses {splay:0}°).");
        return true;
    }

    /// <summary>Gets off (the beast's Dismount request) beside it; <paramref name="notice"/>: a message to show.</summary>
    void GetOff(string notice, bool keyPress)
    {
        DomesticAnimal beast = mount;
        Vector3 ground;
        if (beast == null) ground = transform.position;
        else if (!beast.Dismount(gameObject, out ground)) ground = beast.DismountPointFor(gameObject);   // already thrown off
        Land(ground);
        if (keyPress) offFrame = Time.frameCount;
        Notify(notice);
    }

    void Land(Vector3 ground)
    {
        DomesticAnimal beast = mount;
        mount = null;
        Quaternion facing = transform.rotation;
        if (beast != null)
        {
            Vector3 toBeast = beast.transform.position - ground;
            toBeast.y = 0f;
            if (toBeast.sqrMagnitude > 0.01f) facing = Quaternion.LookRotation(toBeast.normalized, Vector3.up);
        }
        transform.SetPositionAndRotation(ground, facing);
        if (cc != null) cc.enabled = true;
        bool dead = vitals != null && vitals.IsDead;
        if (seatedPose && !dead)
        {
            PlayerIdentity.BodyStatesOf(this)?.StandFromFire();
            standing = true;
            standingSince = Time.time;
        }
        else if (!dead && player != null) player.EnableControls(true);
        seatedPose = false;
    }

    // ───────────────────────── Each frame ─────────────────────────

    void Update()
    {
        if (standing)
        {
            if (PlayerIdentity.BodyStatesOf(this)?.IsGettingUp != true || Time.time - standingSince > StandUpTimeout)
            {
                standing = false;
                if (player != null && (vitals == null || !vitals.IsDead)) player.EnableControls(true);
            }
            return;
        }
        if (mount == null) return;

        // Thrown off by the beast (hurt, deep water, dead), or a load ended the ride.
        if (!mount || !mount.isActiveAndEnabled || mount.Rider != gameObject)
        {
            string why = mount ? mount.TakeRideNotice() : null;
            GetOff(why, false);
            return;
        }
        if (vitals != null && vitals.IsDead) { GetOff(null, false); return; }
        if (TimeSkipDirector.IsBusy) { GetOff("Vous mettez pied à terre.", false); return; }

        Notify(mount.TakeRideNotice());
        if (wasWinded && !mount.IsWinded) Notify("Votre bête a repris son souffle.");
        wasWinded = mount.IsWinded;

        // A closed panel hands the controls back: still in the saddle.
        if (player.ControlsEnabled) player.EnableControls(false);
        if (cc != null && cc.enabled) cc.enabled = false;
        if (weapon != null && weapon.Equipped != null)
        {
            weapon.Equip(null);
            if (Time.time >= weaponNoticeAt)
            {
                weaponNoticeAt = Time.time + WeaponNoticeInterval;
                Notify($"Pas d'arme en selle : descendez d'abord ({GameInput.Label(GameAction.Interact, "E")}).");
            }
        }

        bool blocked = GamePause.IsPaused || UnifiedUIManager.HudShouldHide(false) || UIInputUtils.IsTypingInInputField()
                       || DevConsole.Instance != null && DevConsole.Instance.IsOpen;
        Vector3 wish = Vector3.zero;
        bool trot = false;
        if (!blocked)
        {
            float x = Input.GetAxisRaw("Horizontal");
            float y = Input.GetAxisRaw("Vertical");
            Quaternion heading = ViewHeading();
            wish = Vector3.ClampMagnitude(heading * Vector3.right * x + heading * Vector3.forward * y, 1f);
            trot = GameInput.Held(GameAction.Sprint, player.sprintKey);
        }
        mount.SetRideInput(gameObject, wish, trot);

        if (!blocked && GameInput.Down(GameAction.Interact, HuntInteraction.Key) && !NPCInteractionFocus.Any && PlayerIdentity.HuntOf(this)?.HasOffer != true)
            GetOff("Vous mettez pied à terre : votre bête vous suit.", true);
    }

    void LateUpdate()
    {
        if (mount == null) return;
        PlaceOnSaddle();
        PoseLegs();
    }

    /// <summary>The view's heading, as the controller moves on foot (the camera's yaw).</summary>
    Quaternion ViewHeading()
    {
        CameraFollow follow = player != null ? player.cameraFollow : null;
        if (follow != null && follow.isActiveAndEnabled) return Quaternion.Euler(0f, follow.ViewYaw, 0f);
        Camera cam = Camera.main;
        Vector3 f = cam != null ? cam.transform.forward : transform.forward;
        f.y = 0f;
        return f.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(f.normalized, Vector3.up) : transform.rotation;
    }

    /// <summary>The hips on the saddle's seat (Sitting clip geometry, UALLocomotion), facing the beast's way.</summary>
    void PlaceOnSaddle()
    {
        if (mount == null) return;
        mount.TryGetSeat(out Vector3 seat, out Quaternion facing);
        float s = BodyScale;
        Vector3 forward = facing * Vector3.forward;
        Vector3 root = seat - Vector3.up * (UALLocomotion.SeatHipsHeight * s) - forward * (UALLocomotion.SeatHipsForward * s);
        transform.SetPositionAndRotation(root, facing);
    }

    float BodyScale
    {
        get
        {
            Animator a = Anim;
            return a != null ? Mathf.Max(0.01f, a.transform.lossyScale.y) : 1f;
        }
    }

    Animator Anim
    {
        get
        {
            if (animator == null && player != null) animator = player.animator;
            return animator;
        }
    }

    void ResolveLegs(DomesticAnimal beast)
    {
        Animator a = Anim;
        leftThigh = rightThigh = null;
        if (a != null && a.isHuman)
        {
            leftThigh = a.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
            rightThigh = a.GetBoneTransform(HumanBodyBones.RightUpperLeg);
        }
        // Spread enough for the knees to clear the flanks (half its width at the saddle).
        float s = BodyScale;
        var capsule = beast.GetComponent<CapsuleCollider>();
        float halfWidth = (capsule != null ? capsule.radius : 0.3f) * CreatureRig.BodyScale(beast.transform);
        float reach = Mathf.Clamp01((halfWidth - HipHalfWidth * s) / Mathf.Max(0.05f, ThighLength * s));
        splay = Mathf.Clamp(Mathf.Asin(reach) * Mathf.Rad2Deg, MinSplay, MaxSplay);
    }

    /// <summary>
    /// After the animation: the chair pose's thighs lowered and spread round the beast's back (astride). A pose
    /// made here rather than a riding clip (none in the UAL library, BACKLOG).
    /// </summary>
    void PoseLegs()
    {
        if (!seatedPose || leftThigh == null || rightThigh == null) return;
        Vector3 forward = transform.forward;
        Vector3 right = transform.right;
        Quaternion lower = Quaternion.AngleAxis(ThighPitch, right);
        leftThigh.rotation = Quaternion.AngleAxis(-splay, forward) * lower * leftThigh.rotation;
        rightThigh.rotation = Quaternion.AngleAxis(splay, forward) * lower * rightThigh.rotation;
    }

    static void Notify(string text)
    {
        if (string.IsNullOrEmpty(text) || NotificationManager.Instance == null) return;
        NotificationManager.Instance.ShowInfo(text);
    }
}
