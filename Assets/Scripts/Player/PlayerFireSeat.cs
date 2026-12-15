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
/// Installs itself on the player in any scene that has one.
/// </summary>
public class PlayerFireSeat : MonoBehaviour
{
    const float InteractRadius = 1.6f;      // flat distance player - seat to offer it
    const float StandUpTimeout = 2.5f;      // controls back even if the exit clip is missing
    const float LeftSeatDistance = 0.6f;    // moved this far from the seat by anything: no longer seated
    const string Prompt = "[E] S'asseoir";

    static PlayerFireSeat instance;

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
    public static bool IsSeated => instance != null && instance.seat != null;

    /// <summary>E sat the player down this frame: the NPCs do not take the same press.</summary>
    public static bool TookInteractThisFrame => instance != null && instance.sitFrame == Time.frameCount;

    /// <summary>
    /// Third person: is a free seat in reach clearly the thing looked at, rather than <paramref name="npc"/>?
    /// Used by <see cref="NPCInteractionFocus"/>: then the NPC gives way and the seat is offered.
    /// First person: false, the reticle (<see cref="InteractionAim"/>) already picks one target.
    /// </summary>
    public static bool SeatClearlyAimedOver(NPC npc)
    {
        if (instance == null || npc == null || instance.seat != null || InteractionAim.FirstPerson) return false;
        if (!instance.CanOfferIgnoringNPCs()) return false;
        FireSeat s = instance.NearestFreeSeat();
        if (s == null) return false;
        float seatAngle = instance.ViewAngle(s.transform.position);
        return seatAngle <= ClearAimAngle && seatAngle + ClearAimMargin <= instance.ViewAngle(npc.transform.position);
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
        var p = FindFirstObjectByType<PlayerControllerCC>();
        if (p == null || p.GetComponent<PlayerFireSeat>() != null) return;
        p.gameObject.AddComponent<PlayerFireSeat>();
    }

    void Awake()
    {
        instance = this;
        player = GetComponent<PlayerControllerCC>();
        cc = GetComponent<CharacterController>();
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
        HidePrompt();
        if (seat != null) seat.Release(gameObject);
    }

    void Update()
    {
        if (player == null) return;
        if (seat != null) { UpdateSeated(); return; }

        FireSeat near = CanOffer() ? NearestFreeSeat() : null;
        // First person: the seat must be under the reticle like any other target (InteractionAim),
        // so E never sits down while another object or an NPC is aimed.
        if (near != null)
        {
            InteractionAim.Offer(near, null);
            // Third person: the seat must be roughly in front of the view.
            if (!InteractionAim.IsTarget(near) || !InteractionAim.IsFacing(near.transform.position)) near = null;
        }
        if (near != offered)
        {
            HidePrompt();
            offered = near;
            if (offered != null) InteractionPrompt.Show(Prompt, offered.transform, new Vector3(0f, 1.2f, 0f));
        }
        if (offered != null && Input.GetKeyDown(KeyCode.E) && !UIInputUtils.IsTypingInInputField())
            SitDown(offered);
    }

    bool CanOffer()
    {
        if (NPCInteractionFocus.Any) return false; // E talks to the NPC (it gives way when the seat is clearly aimed)
        return CanOfferIgnoringNPCs();
    }

    bool CanOfferIgnoringNPCs()
    {
        if (Time.timeScale <= 0f || TimeSkipDirector.IsLapsing) return false;
        if (DialogueUI.Instance != null && DialogueUI.Instance.IsDialogueOpen()) return false; // same E press opened a talk
        if (HuntInteraction.HasOffer) return false;                 // E cooks, relights or gathers (BUG-20261214-195259)
        if (cc != null && !cc.isGrounded) return false;
        if (player.IsSwimming() || StealthMode.IsActive) return false;
        if (PlayerVitals.Instance != null && PlayerVitals.Instance.IsDead) return false;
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

    void SitDown(FireSeat target)
    {
        if (!target.Claim(gameObject)) return;
        bool onStump = target.SeatKind == FireSeat.Kind.Stump;
        if (!PlayerBodyStates.SitAtFire(onStump)) { target.Release(gameObject); return; }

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
            if (!PlayerBodyStates.IsGettingUp || Time.time - standingSince > StandUpTimeout) Release();
            return;
        }

        bool dead = PlayerVitals.Instance != null && PlayerVitals.Instance.IsDead;
        if (dead || WorldRouteGraph.FlatDistance(transform.position, seatedAt) > LeftSeatDistance)
        {
            Release(); // died, respawned or moved by something else: the seat is free again
            return;
        }
        if (Time.timeScale <= 0f || TimeSkipDirector.IsLapsing || UIInputUtils.IsTypingInInputField()) return;
        // A closed panel or the end of a time skip hands the controls back: still seated.
        if (player.ControlsEnabled) player.EnableControls(false);

        bool move = Mathf.Abs(Input.GetAxisRaw("Horizontal")) > 0.1f || Mathf.Abs(Input.GetAxisRaw("Vertical")) > 0.1f;
        // E with an NPC in focus is « Parler »: the dialogue opens and the player stays seated.
        bool standKey = Input.GetKeyDown(KeyCode.E) && !NPCInteractionFocus.Any;
        if (move || Input.GetKeyDown(KeyCode.Space) || standKey) StandUp();
    }

    void StandUp()
    {
        PlayerBodyStates.StandFromFire();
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
        bool dead = PlayerVitals.Instance != null && PlayerVitals.Instance.IsDead;
        if (!dead) player.EnableControls(true);
    }

    void HidePrompt()
    {
        if (offered != null) InteractionPrompt.HideIfCaller(offered.transform);
    }
}
