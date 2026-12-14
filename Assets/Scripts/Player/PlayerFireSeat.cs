using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// The player sits at a hamlet fire (BUG-20261214-121753), on the same <see cref="FireSeat"/>s
/// as the NPCs of the evening vigil:
///   - near a free seat (no NPC in interaction focus, on the ground, not swimming nor in a UI),
///     the prompt « [E] S'asseoir » shows; E claims the seat, snaps the player onto it (root on
///     the terrain under the seat, facing the fire) and plays the seated pose
///     (<see cref="PlayerBodyStates.SitAtFire"/>: Sitting clips on a stump, GroundSit on the ground);
///   - any move key, jump or E again gets up (exit clip), then the controls come back;
///   - seated, the H panel works as anywhere: near the fire the sleep is rated « Près du feu »
///     (<see cref="RestSpot"/>), and the seated pose is kept through the time skip.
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

    /// <summary>True while the player sits at a fire (or is getting up).</summary>
    public static bool IsSeated => instance != null && instance.seat != null;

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
        if (Time.timeScale <= 0f || TimeSkipDirector.IsLapsing) return false;
        if (NPCInteractionFocus.Any) return false;                  // E talks to the NPC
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
        standing = false;
        player.EnableControls(false);

        float scale = player.animator != null ? Mathf.Max(0.01f, player.animator.transform.lossyScale.y) : 1f;
        Vector3 p = target.RootPoint(scale);
        float groundY;
        if (!GroundSnap.TryTerrainHeight(p, out groundY)) groundY = transform.position.y;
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
        if (move || Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.E)) StandUp();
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
