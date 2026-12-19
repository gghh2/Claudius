using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// The player sits at a hamlet fire (BUG-20261214-121753), on the same <see cref="FireSeat"/>s
/// as the NPCs of the evening vigil:
///   - near a free seat (no NPC in interaction focus, on the ground, not swimming nor in a UI),
///     the prompt « [E] S'asseoir » shows; E claims the seat, snaps the player onto it (root on
///     the terrain under the seat, facing the fire) and plays the seated pose
///     (<see cref="PlayerBodyStates.SitAtFire"/>: Sitting clips on a stump, GroundSit on the ground);
///   - any move key, jump or E again gets up (exit clip), then the controls come back; E with an
///     NPC in interaction focus talks instead, and the player stays seated (BUG-20261214-194722);
///   - next to an NPC, talking wins: the seat prompt hides, unless the seat is clearly the one
///     looked at (<see cref="SeatClearlyAimedOver"/>), then the NPC gives way (BUG-20261214-194636).
///     One E press never does both (<see cref="TookInteractThisFrame"/>).
///   - seated, the H panel works as anywhere: near the fire the sleep is rated « Près du feu »
///     (<see cref="RestSpot"/>), and the seated pose is kept through the time skip.
///   - the same goes for every other seat of the world (chairs, stools, benches, logs, stumps:
///     BUG-20261215-144635), which <see cref="SeatIndex"/> turns into generic <see cref="FireSeat"/>s.
///   - first person (BUG-20261215-231712): every free seat within <see cref="AimReach"/> is offered to the reticle
///     (<see cref="InteractionAim"/>, aimed at its body: <see cref="FireSeat.TryGetAimShape"/>) and the aimed one is
///     proposed, not only the nearest one within <see cref="InteractRadius"/>: a stump looked at from 1.7 m, or the
///     second place of a log bench, is a seat too.
/// Installs itself on the player in any scene that has one.
/// </summary>
public class PlayerFireSeat : MonoBehaviour
{
    const float InteractRadius = 1.6f;      // third person: flat distance player - seat to offer the nearest one
    const float AimReach = 2.6f;            // first person: flat distance player - seat to offer it to the reticle
    const float StandUpTimeout = 2.5f;      // controls back even if the exit clip is missing
    const float SeatDrift = 0.02f;          // moved less than LeftSeatDistance but more than this: put back
    const float LeftSeatDistance = 0.6f;    // moved this far from the seat by anything: no longer seated
    static string Prompt => GameInput.Bracket(GameAction.Interact) + " S'asseoir";
    bool promptPad;

    PlayerControllerCC player;
    CharacterController cc;
    FireSeat offered;
    FireSeat seat;
    Vector3 seatedAt;
    bool standing;
    float standingSince;
    Vector3 modelBase;
    bool modelShifted;
    const float MaxSeatOffset = 0.3f;
    /// <summary>Third person: the seat beats the focused NPC only within this angle of the view...</summary>
    const float ClearAimAngle = 20f;
    /// <summary>...and this much closer to the view direction than the NPC (degrees).</summary>
    const float ClearAimMargin = 15f;
    int sitFrame = -1;

    /// <summary>True while the player sits at a fire (or is getting up).</summary>
    public bool IsSeated => seat != null;

    /// <summary>E sat the player down this frame: the NPCs do not take the same press.</summary>
    public bool TookInteractThisFrame => sitFrame == Time.frameCount;

    /// <summary>
    /// Third person: is a free seat in reach clearly the thing looked at, rather than <paramref name="npc"/>?
    /// Used by <see cref="NPCInteractionFocus"/>: then the NPC gives way and the seat is offered.
    /// First person: false, the reticle (<see cref="InteractionAim"/>) already picks one target.
    /// </summary>
    public bool SeatClearlyAimedOver(NPC npc)
    {
        if (npc == null || seat != null || InteractionAim.FirstPerson) return false;
        if (!CanOfferIgnoringNPCs()) return false;
        FireSeat s = NearestFreeSeat();
        if (s == null) return false;
        float seatAngle = ViewAngle(s.transform.position);
        return seatAngle <= ClearAimAngle && seatAngle + ClearAimMargin <= ViewAngle(npc.transform.position);
    }

    /// <summary>Flat angle between the camera heading and the direction player -> point (0 right at the feet).</summary>
    float ViewAngle(Vector3 point)
    {
        Camera cam = Camera.main;
        if (cam == null) return 0f;
        Vector3 to = point - transform.position;
        to.y = 0f;
        if (to.sqrMagnitude < 0.36f) return 0f;
        Vector3 fwd = cam.transform.forward;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 0.0001f) return 0f;
        return Vector3.Angle(fwd, to);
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
        if (p == null || p.GetComponent<PlayerFireSeat>() != null) return;
        p.gameObject.AddComponent<PlayerFireSeat>();
    }

    void Awake()
    {
        player = GetComponent<PlayerControllerCC>();
        cc = GetComponent<CharacterController>();
        // The berths of the passers' tents, same reticle rule (BUG-20261217-224553).
        if (GetComponent<PlayerTentBerth>() == null) gameObject.AddComponent<PlayerTentBerth>();
    }

    // The hamlet fire markers (Seat_Stump_NN...) get their FireSeat at run time: here too, not only when
    // the seat index or the evening vigil first looks for them.
    void Start() => FireSeat.EnsureMarkers();

    void OnDestroy()
    {
        HidePrompt();
        if (seat != null) seat.Release(gameObject);
    }

    void Update()
    {
        if (player == null) return;
        if (seat != null) { UpdateSeated(); return; }

        FireSeat near = null;
        if (CanOffer())
        {
            // The seat must be under the reticle like any other target (InteractionAim), in both views
            // (BUG-20261217-222842: the stump aimed, not the fire next to it), so E never sits down while
            // another object or an NPC is aimed.
            near = AimedFreeSeat();
        }
        if (near != offered || offered != null && promptPad != GameInput.UsingPad)
        {
            HidePrompt();
            offered = near;
            promptPad = GameInput.UsingPad;
            if (offered != null) InteractionPrompt.Show(Prompt, offered.transform, new Vector3(0f, 1.2f, 0f));
        }
        if (offered != null && GameInput.Down(GameAction.Interact, KeyCode.E) && !UIInputUtils.IsTypingInInputField())
            SitDown(offered);
    }

    bool CanOffer()
    {
        if (NPCInteractionFocus.Any) return false; // E talks to the NPC (it gives way when the seat is clearly aimed)
        return CanOfferIgnoringNPCs();
    }

    bool CanOfferIgnoringNPCs()
    {
        if (GamePause.IsPaused || TimeSkipDirector.IsLapsing) return false;
        if (DialogueUI.Instance != null && DialogueUI.Instance.IsDialogueOpen()) return false; // same E press opened a talk
        if (PlayerIdentity.HuntOf(this)?.HasOffer == true) return false;   // E cooks, relights or gathers (BUG-20261214-195259)
        if (cc != null && !cc.isGrounded) return false;
        if (player.IsSwimming() || PlayerIdentity.StealthOf(this)?.IsActive == true) return false;
        if (PlayerIdentity.VitalsOf(this) != null && PlayerIdentity.VitalsOf(this).IsDead) return false;
        return true;
    }

    FireSeat NearestFreeSeat()
    {
        FireSeat best = null;
        float bd = InteractRadius;
        foreach (FireSeat s in FireSeat.All)
        {
            if (s == null || !s.IsFree) continue;
            float d = WorldRouteGraph.FlatDistance(transform.position, s.transform.position);
            if (d < bd) { bd = d; best = s; }
        }
        return best;
    }

    /// <summary>
    /// Offers every free seat within <see cref="AimReach"/> to the reticle (both views), returns the one it aims at
    /// (or null). The target is picked among this frame's and last frame's offers (InteractionAim).
    /// </summary>
    FireSeat AimedFreeSeat()
    {
        FireSeat aimed = null;
        foreach (FireSeat s in FireSeat.All)
        {
            if (s == null || !s.IsFree) continue;
            if (WorldRouteGraph.FlatDistance(transform.position, s.transform.position) > AimReach) continue;
            if (Mathf.Abs(s.transform.position.y - transform.position.y) > 2f) continue;   // another storey
            InteractionAim.Offer(s, null);
        }
        Component target = InteractionAim.Target;
        if (target != null) aimed = target as FireSeat;
        return aimed != null && aimed.IsFree ? aimed : null;
    }

    void SitDown(FireSeat target)
    {
        if (!target.Claim(gameObject)) return;
        bool onStump = target.SeatKind == FireSeat.Kind.Stump;
        PlayerBodyStates body = PlayerIdentity.BodyStatesOf(this);
        if (body == null || !body.SitAtFire(onStump)) { target.Release(gameObject); return; }

        HidePrompt();
        offered = null;
        seat = target;
        sitFrame = Time.frameCount;
        standing = false;
        player.EnableControls(false);

        float scale = player.animator != null ? Mathf.Max(0.01f, player.animator.transform.lossyScale.y) : 1f;
        Vector3 p = target.RootPoint(scale);
        float groundY;
        // A chair on a plank floor or a deck: its own floor, not the terrain under the building.
        if (!target.TryFloorY(out groundY) && !GroundSnap.TryTerrainHeight(p, out groundY)) groundY = transform.position.y;
        seatedAt = new Vector3(p.x, groundY, p.z);
        bool wasEnabled = cc != null && cc.enabled;
        if (cc != null) cc.enabled = false; // the CharacterController would undo a direct move
        transform.SetPositionAndRotation(seatedAt, target.Facing);
        if (cc != null) cc.enabled = wasEnabled;

        // Hips onto the stump top: the Sitting clip has its own seat height (as NPCAnimator does).
        if (onStump && player.animator != null)
        {
            modelBase = player.animator.transform.localPosition;
            float offset = Mathf.Clamp(target.HeightAbove(groundY) - UALLocomotion.SeatHipsHeight * scale, -MaxSeatOffset, MaxSeatOffset);
            float parentScale = player.animator.transform.parent != null ? Mathf.Max(0.01f, player.animator.transform.parent.lossyScale.y) : 1f;
            player.animator.transform.localPosition = modelBase + Vector3.up * (offset / parentScale);
            modelShifted = true;
        }
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
            Debug.Log($"[Player] Assis au feu : {target.name} ({(onStump ? "souche" : "sol")}).");
    }

    void UpdateSeated()
    {
        if (standing)
        {
            if (PlayerIdentity.BodyStatesOf(this)?.IsGettingUp != true || Time.time - standingSince > StandUpTimeout) Release();
            return;
        }

        bool dead = PlayerIdentity.VitalsOf(this) != null && PlayerIdentity.VitalsOf(this).IsDead;
        if (dead || WorldRouteGraph.FlatDistance(transform.position, seatedAt) > LeftSeatDistance)
        {
            Release(); // died, respawned or moved by something else: the seat is free again
            return;
        }
        // Pushed a little (the seat's collider, a body): back on the seat, at the height it sat down at.
        if ((transform.position - seatedAt).sqrMagnitude > SeatDrift * SeatDrift)
        {
            bool wasEnabled = cc != null && cc.enabled;
            if (cc != null) cc.enabled = false;
            transform.position = seatedAt;
            if (cc != null) cc.enabled = wasEnabled;
        }
        if (GamePause.IsPaused || TimeSkipDirector.IsLapsing || UIInputUtils.IsTypingInInputField()) return;
        // A closed panel or the end of a time skip hands the controls back: still seated.
        if (player.ControlsEnabled) player.EnableControls(false);

        bool move = Mathf.Abs(Input.GetAxisRaw("Horizontal")) > 0.1f || Mathf.Abs(Input.GetAxisRaw("Vertical")) > 0.1f;
        // E with an NPC in focus is « Parler »: the dialogue opens and the player stays seated. E with an action
        // offered (grill at this fire, relight, gather) does that action, seated (BUG-20261215-230540).
        bool standKey = GameInput.Down(GameAction.Interact, KeyCode.E) && !NPCInteractionFocus.Any && PlayerIdentity.HuntOf(this)?.HasOffer != true;
        if (move || GameInput.Down(GameAction.Jump, KeyCode.Space) || standKey) StandUp();
    }

    void StandUp()
    {
        PlayerIdentity.BodyStatesOf(this)?.StandFromFire();
        standing = true;
        standingSince = Time.time;
    }

    void Release()
    {
        if (modelShifted && player.animator != null) player.animator.transform.localPosition = modelBase;
        modelShifted = false;
        if (seat != null) seat.Release(gameObject);
        seat = null;
        standing = false;
        bool dead = PlayerIdentity.VitalsOf(this) != null && PlayerIdentity.VitalsOf(this).IsDead;
        if (!dead) player.EnableControls(true);
    }

    void HidePrompt()
    {
        if (offered != null) InteractionPrompt.HideIfCaller(offered.transform);
    }
}
