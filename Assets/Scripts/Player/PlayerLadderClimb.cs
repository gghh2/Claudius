using UnityEngine;

/// <summary>
/// Climbing a <see cref="Ladder"/> (BUG-20261215-231848). Lives on the player it moves (installed by
/// <see cref="PlayerControllerCC"/>); the ladders only give points.
/// - At the foot, facing the ladder (third person: <see cref="InteractionAim.IsFacing"/>; first person: aimed,
///   <see cref="InteractionAim.IsTarget"/>): « Monter (E) ». On the deck by the top: « Descendre (E) ».
/// - On the ladder: the controller is off (no gravity, the rungs do not block), Z / S (vertical axis) climb
///   and go down; at the top the climber steps onto the deck, at the foot onto the ground.
///   E or Space lets go (a fall from high hurts, as any fall).
/// - The weapon in hand is put away for the climb and taken back after it.
/// - Animation: UAL Climb_Up_Loop / Climb_Down_Loop / Climb_Idle_Loop on the full-body action layer
///   (<see cref="PlayerWeaponAnimator.PlayBody"/>); without those states the base pose plays (no-op).
/// </summary>
public class PlayerLadderClimb : MonoBehaviour
{
    const KeyCode InteractKey = KeyCode.E;
    const float ReachBottom = 1.1f;    // flat distance from the foot of the ladder (m)
    const float ReachTop = 1.0f;       // flat distance from the deck exit point (m)
    const float BottomHeight = 0.9f;   // height tolerance at the foot (uneven ground)
    const float TopHeight = 0.5f;
    const float ClimbSpeed = 1.3f;     // along the rails (m/s)
    const float BlendSeconds = 0.35f;  // getting on / off
    const float LostDistance = 1f;     // moved away by something else (load, teleport): the climb ends

    public const string ClimbUpState = "Climb_Up_Loop";
    public const string ClimbDownState = "Climb_Down_Loop";
    public const string ClimbIdleState = "Climb_Idle_Loop";

    /// <summary>On a ladder (getting on / off included): <see cref="PlayerControllerCC"/> stands aside.</summary>
    public bool IsClimbing => ladder != null;

    public Ladder Current => ladder;

    PlayerControllerCC player;
    CharacterController cc;
    PlayerWeapon weapon;
    PlayerWeaponAnimator anim;
    PlayerVitals vitals;
    PlayerTorch torch;
    bool torchWasLit;

    Ladder ladder;
    float t;
    int startFrame = -1;
    string storedWeapon;
    string animState;
    string shownPrompt;
    Vector3 expected;

    bool blending;
    float blendTime;
    Vector3 blendFrom, blendTo;
    Quaternion rotFrom, rotTo;
    System.Action blendDone;

    void Awake()
    {
        player = GetComponent<PlayerControllerCC>();
        cc = GetComponent<CharacterController>();
        weapon = GetComponent<PlayerWeapon>();
        anim = GetComponent<PlayerWeaponAnimator>();
        vitals = GetComponent<PlayerVitals>();
    }

    void OnDisable()
    {
        SetPrompt(null);
        if (IsClimbing) Finish();
    }

    void Update()
    {
        if (GamePause.IsPaused) return; // a panel froze the world
        if (weapon == null) weapon = GetComponent<PlayerWeapon>();
        if (anim == null) anim = GetComponent<PlayerWeaponAnimator>();

        bool dead = vitals != null && vitals.IsDead;
        bool blocked = dead || UnifiedUIManager.HudShouldHide(keepDuringDialogue: false) || UIInputUtils.IsTypingInInputField()
                       || TimeSkipDirector.IsBusy || PlayerIdentity.FireSeatOf(this)?.IsSeated == true || (player != null && player.IsSwimming());

        if (IsClimbing)
        {
            SetPrompt(null);
            if (dead) { Finish(); return; }
            Climb(blocked);
            return;
        }
        if (blocked) { SetPrompt(null); return; }

        Ladder l;
        bool fromTop;
        if (!FindLadder(out l, out fromTop)) { SetPrompt(null); return; }
        string e = GameInput.Label(GameAction.Interact, "E");
        string label = fromTop ? $"Descendre ({e})" : $"Monter ({e})";
        // Aimed like any other target, in both views (BUG-20261217-222842).
        InteractionAim.Offer(l, InteractionAim.FirstPerson ? label : null);
        if (!InteractionAim.IsTarget(l)) { SetPrompt(null); return; }
        SetPrompt(label);

        if (GameInput.Down(GameAction.Interact, InteractKey) && PlayerIdentity.FireSeatOf(this)?.TookInteractThisFrame != true) Begin(l, fromTop);
    }

    // ===== Finding a ladder =====

    bool FindLadder(out Ladder found, out bool fromTop)
    {
        found = null;
        fromTop = false;
        Vector3 p = transform.position;
        float best = float.MaxValue;
        var all = Ladder.All;
        for (int i = 0; i < all.Count; i++)
        {
            Ladder l = all[i];
            if (l == null) continue;

            Vector3 foot = l.ClimbPoint(0f);
            float d = Flat(p - foot);
            if (d <= ReachBottom && Mathf.Abs(p.y - foot.y) <= BottomHeight
                && Vector3.Dot(Flatten(p - l.BottomWorld), l.OutwardWorld) > -0.2f
                && InteractionAim.IsFacing(l.BottomWorld) && d < best)
            {
                best = d; found = l; fromTop = false;
            }

            Vector3 exit = l.ExitWorld;
            d = Flat(p - exit);
            if (d <= ReachTop && Mathf.Abs(p.y - exit.y) <= TopHeight
                && InteractionAim.IsFacing(l.TopWorld) && d < best)
            {
                best = d; found = l; fromTop = true;
            }
        }
        return found != null;
    }

    static Vector3 Flatten(Vector3 v) { v.y = 0f; return v; }
    static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }

    // ===== Climb =====

    void Begin(Ladder l, bool fromTop)
    {
        ladder = l;
        startFrame = Time.frameCount;
        storedWeapon = weapon != null && weapon.Equipped != null ? weapon.Equipped.id : null;
        if (storedWeapon != null) weapon.Equip(null);
        if (torch == null) torch = GetComponent<PlayerTorch>();
        torchWasLit = torch != null && torch.Douse();
        if (cc != null) cc.enabled = false;
        t = fromTop ? l.ExitT : 0f;
        SetAnim(ClimbIdleState);
        BlendTo(l.ClimbPoint(t), l.FacingRotation, null);
    }

    void Climb(bool blocked)
    {
        if (ladder == null) { Finish(); return; }
        // Hands on the rungs (BUG-20261215-234307): whatever took a weapon out meanwhile, it goes back.
        if (weapon != null && weapon.Equipped != null) weapon.Equip(null);
        if (blending) { StepBlend(); return; }
        if ((transform.position - expected).sqrMagnitude > LostDistance * LostDistance) { Finish(); return; }
        if (blocked) { SetAnim(ClimbIdleState); return; }

        if (Time.frameCount > startFrame && (GameInput.Down(GameAction.Interact, InteractKey) || GameInput.Down(GameAction.Jump, KeyCode.Space)))
        {
            Finish(); // let go: the controller takes over, gravity included
            return;
        }

        float v = Input.GetAxisRaw("Vertical");
        float exitT = ladder.ExitT;
        if (v > 0.1f && t >= exitT - 1e-3f) { StepOffTop(); return; }
        if (v < -0.1f && t <= 1e-3f) { StepOffBottom(); return; }

        t = Mathf.Clamp(t + v * ClimbSpeed / Mathf.Max(0.5f, ladder.Length) * Time.deltaTime, 0f, exitT);
        Place(ladder.ClimbPoint(t), ladder.FacingRotation);
        SetAnim(v > 0.1f ? ClimbUpState : v < -0.1f ? ClimbDownState : ClimbIdleState);
    }

    void StepOffTop()
    {
        Ladder l = ladder;
        BlendTo(l.ExitWorld + Vector3.up * 0.02f, Quaternion.LookRotation(-l.OutwardWorld), Finish);
    }

    void StepOffBottom()
    {
        Vector3 foot = ladder.ClimbPoint(0f);
        Vector3 ground = foot;
        RaycastHit[] hits = Physics.RaycastAll(foot + Vector3.up * 1f, Vector3.down, 3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float bestDist = float.MaxValue;
        foreach (RaycastHit h in hits)
        {
            if (h.collider.transform.IsChildOf(transform)) continue;
            if (h.distance < bestDist) { bestDist = h.distance; ground = h.point; }
        }
        BlendTo(ground + Vector3.up * 0.02f, ladder.FacingRotation, Finish);
    }

    /// <summary>Off the ladder: the controller back on (at the current place), the weapon back in hand.</summary>
    void Finish()
    {
        blending = false;
        blendDone = null;
        ladder = null;
        if (cc != null) cc.enabled = true;
        if (anim != null && animState != null) anim.StopBody();
        animState = null;
        if (storedWeapon != null && weapon != null) weapon.Equip(storedWeapon);
        storedWeapon = null;
        if (torchWasLit && torch != null) torch.Relight();
        torchWasLit = false;
    }

    void BlendTo(Vector3 position, Quaternion rotation, System.Action done)
    {
        blending = true;
        blendTime = 0f;
        blendFrom = transform.position;
        rotFrom = transform.rotation;
        blendTo = position;
        rotTo = rotation;
        blendDone = done;
    }

    void StepBlend()
    {
        blendTime += Time.deltaTime;
        float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(blendTime / BlendSeconds));
        Place(Vector3.Lerp(blendFrom, blendTo, k), Quaternion.Slerp(rotFrom, rotTo, k));
        if (k < 1f) return;
        blending = false;
        System.Action done = blendDone;
        blendDone = null;
        if (done != null) done();
    }

    void Place(Vector3 position, Quaternion rotation)
    {
        transform.SetPositionAndRotation(position, rotation);
        expected = position;
    }

    void SetAnim(string state)
    {
        if (state == animState || anim == null) return;
        animState = state;
        anim.PlayBody(state, 1e6f);
    }

    void SetPrompt(string text)
    {
        if (text == shownPrompt) return;
        shownPrompt = text;
        if (text == null) InteractionPrompt.HideIfCaller(transform);
        else InteractionPrompt.Show(text, transform);
    }
}
