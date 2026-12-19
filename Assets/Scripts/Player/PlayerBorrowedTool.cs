using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The player takes a work tool laid in the world (user decision 2026-12-16, F7 « outils magiques », part b): a broom
/// against a wall, a pitchfork, a rake, an axe on a billet, the smith's hammer... The registry is
/// <see cref="WorldTools"/>, the same as the NPCs' (requests TryReserve / TryTake / PutBack / Release): its
/// reservation is the law, only a free tool is offered, an NPC on its way to one keeps it.
///   - near a free tool, aimed: « Prendre le balai (E) »: the gesture (kneeling for a tool on the ground, the hand
///     out otherwise), the laid model goes halfway through and the tool shows in the fist (<see cref="PlayerHandTool"/>);
///   - in hand, near its place: « Reposer le balai à sa place (E) »; elsewhere « Poser le balai au sol (E) »: it lies
///     at the feet, and E on it takes it again;
///   - the borrowing rule (default, question stacked): a loan. A tool left on the ground goes back to its place once
///     the player is <see cref="TidyDistance"/> away from it or after <see cref="TidyMinutes"/> game minutes (someone
///     of the hamlet tidies it); after a load every tool is back in place (the registry is not saved). Carried away
///     from its hamlet: warned at <see cref="WarnRadius"/>, a theft at <see cref="TheftRadius"/>
///     (<see cref="TheftPenalty"/> regard with that hamlet, once); it stays in hand.
///   - the hands are needed elsewhere: a weapon taken (<see cref="PlayerWeapon.Equip"/>), a billet on the shoulder or
///     a ladder put the tool down at the feet; swimming or death put it back in its place.
/// While a tool is in hand, the weapons wait (<see cref="PlayerWeapon"/>); an axe in hand fells and bucks
/// (<see cref="PlayerLumber"/>); the left button held works with a broom, a rake, a pitchfork, a scythe, a sickle or a
/// scraper (<see cref="PlayerToolWork"/>, user decision of 2026-12-16). On the player's own GameObject (added by <see cref="PlayerWeapon"/>), one per player,
/// passed to the registry as the holder (ADR 0003). Nothing saved.
/// </summary>
[DisallowMultipleComponent]
public class PlayerBorrowedTool : MonoBehaviour
{
    const float ProbeInterval = 0.2f;
    const float WatchInterval = 0.5f;
    /// <summary>A tool laid on the ground goes back to its place when the player is this far from it (m).</summary>
    public const float TidyDistance = 30f;
    /// <summary>... or after this many game minutes.</summary>
    public const float TidyMinutes = 120f;
    /// <summary>Carried this far from its hamlet's centre: a warning (m).</summary>
    public const float WarnRadius = 80f;
    /// <summary>Carried this far: a theft (m).</summary>
    public const float TheftRadius = 100f;
    /// <summary>A tool farther than this from any hamlet belongs to none: no theft (m).</summary>
    const float OwnerRadius = 150f;
    /// <summary>Regard lost with the tool's hamlet for a theft.</summary>
    public const float TheftPenalty = 6f;
    const float GroundGesture = 1.0f, HighGesture = 0.6f;
    /// <summary>Under this height (m) a tool is taken or laid kneeling.</summary>
    const float LowTool = 0.45f;

    static readonly ToolKind[] Kinds =
        { ToolKind.Axe, ToolKind.Sickle, ToolKind.Scraper, ToolKind.Broom, ToolKind.Rake, ToolKind.Pitchfork, ToolKind.Scythe, ToolKind.Hammer };

    class Grounded
    {
        public LaidTool tool;
        public GameObject view;
        public LumberAimTarget aim;
        public float minute;
    }

    PlayerControllerCC controller;
    PlayerVitals vitals;
    PlayerHandTool hands;
    PlayerWeapon weapon;
    PlayerLumber lumber;
    PlayerWeaponAnimator anim;
    PlayerEquipment equipment;

    LaidTool held;
    NPCHamlet home;
    bool warned, stolen;
    readonly List<Grounded> grounded = new List<Grounded>();

    // what E would do now
    LaidTool offerTool;
    Grounded offerGround;
    LumberAimTarget aim;
    float nextProbe, nextWatch;

    // the gesture running: its middle does the change
    System.Action atHalf;
    float halfAt, busyUntil;
    // the weapon in hand goes away first (its own gesture), then this
    System.Action afterWeapon, afterWeaponCancel;
    float afterWeaponUntil;

    Transform promptOwner;
    string promptText;

    /// <summary>Holder id of a borrowed tool in <see cref="PlayerHandTool"/> (« outil:Broom »).</summary>
    public static string IdOf(ToolKind kind) => "outil:" + kind;

    /// <summary>« le balai », « la fourche »: for the prompts and messages.</summary>
    public static string LabelOf(ToolKind kind)
    {
        switch (kind)
        {
            case ToolKind.Axe: return "la hache";
            case ToolKind.Sickle: return "la faucille";
            case ToolKind.Scraper: return "le grattoir";
            case ToolKind.Broom: return "le balai";
            case ToolKind.Rake: return "le râteau";
            case ToolKind.Pitchfork: return "la fourche";
            case ToolKind.Scythe: return "la faux";
            case ToolKind.Hammer: return "le marteau";
            default: return "l'outil";
        }
    }

    /// <summary>The tool borrowed and in hand (null: none).</summary>
    public LaidTool Held => held;

    /// <summary>The hamlet the tool in hand belongs to (null: none, or no tool).</summary>
    public NPCHamlet Home => held != null ? home : null;

    void Awake()
    {
        controller = GetComponent<PlayerControllerCC>();
        vitals = GetComponent<PlayerVitals>();
        hands = GetComponent<PlayerHandTool>();
        weapon = GetComponent<PlayerWeapon>();
        if (GetComponent<PlayerToolWork>() == null) gameObject.AddComponent<PlayerToolWork>();
        var go = new GameObject("BorrowedToolAim");
        go.transform.SetParent(transform, false);
        aim = go.AddComponent<LumberAimTarget>();
    }

    void OnDisable()
    {
        ReturnAll();
        Prompt(null, null);
        BindEquipment(null);
    }

    // ───────────────────────── Frame ─────────────────────────

    void Update()
    {
        if (hands == null) hands = GetComponent<PlayerHandTool>();
        if (weapon == null) weapon = GetComponent<PlayerWeapon>();
        if (lumber == null) lumber = GetComponent<PlayerLumber>();
        if (anim == null) anim = GetComponent<PlayerWeaponAnimator>();
        if (equipment != PlayerIdentity.EquipmentOf(this)) BindEquipment(PlayerIdentity.EquipmentOf(this));
        if (hands == null || GamePause.IsPaused) return;

        if (afterWeapon != null)
        {
            bool free = weapon == null || !weapon.Gesturing && weapon.Equipped == null;
            if (free || Time.time > afterWeaponUntil)
            {
                System.Action next = free ? afterWeapon : afterWeaponCancel;
                afterWeapon = afterWeaponCancel = null;
                next?.Invoke();
            }
            else { Prompt(null, null); return; }
        }
        if (atHalf != null && Time.time >= halfAt)
        {
            System.Action a = atHalf;
            atHalf = null;
            a();
        }
        if (Time.time >= nextWatch)
        {
            nextWatch = Time.time + WatchInterval;
            WatchGrounded();
            if (held != null) WatchTheft();
        }
        if (held != null && Time.time >= busyUntil && ForcedDown()) return;

        bool blocked = vitals != null && vitals.IsDead || UnifiedUIManager.HudShouldHide(false) || UIInputUtils.IsTypingInInputField()
                       || TimeSkipDirector.IsBusy || NPCInteractionFocus.Any || PlayerIdentity.HuntOf(this)?.HasOffer == true || PlayerFishingAction.Active
                       || lumber != null && (lumber.Busy || lumber.Offering) || controller != null && controller.IsClimbing;
        if (blocked || Time.time < busyUntil) { Prompt(null, null); return; }

        if (held != null) { UpdateHeld(); return; }

        if (Time.time >= nextProbe)
        {
            nextProbe = Time.time + ProbeInterval;
            Probe();
        }
        if (offerGround != null)
        {
            if (offerGround.view == null) { offerGround = null; Prompt(null, null); return; }
            InteractionAim.Offer(offerGround.aim, null);
            if (!InteractionAim.IsTarget(offerGround.aim) || !InteractionAim.IsFacing(offerGround.view.transform.position)) { Prompt(null, null); return; }
            Prompt(offerGround.view.transform, $"Reprendre {LabelOf(offerGround.tool.Kind)} ({GameInput.Label(GameAction.Interact, "E")})");
            if (GameInput.Down(GameAction.Interact, HuntInteraction.Key)) TakeFromGround(offerGround);
            return;
        }
        if (offerTool == null || hands.Holding) { Prompt(null, null); return; }
        aim.transform.position = offerTool.Position;
        aim.SetShape(ShapeOf(offerTool));
        InteractionAim.Offer(aim, null);
        if (!InteractionAim.IsTarget(aim) || !InteractionAim.IsFacing(offerTool.Position)) { Prompt(null, null); return; }
        Prompt(aim.transform, $"Prendre {LabelOf(offerTool.Kind)} ({GameInput.Label(GameAction.Interact, "E")})");
        if (GameInput.Down(GameAction.Interact, HuntInteraction.Key)) Take(offerTool);
    }

    void UpdateHeld()
    {
        string label = LabelOf(held.Kind);
        bool atPlace = WorldRouteGraph.FlatDistance(held.HomePosition, transform.position) <= WorldTools.Reach;
        if (atPlace)
        {
            aim.transform.position = held.HomePosition;
            aim.SetShape(ShapeOf(held));
            InteractionAim.Offer(aim, null);
            atPlace = InteractionAim.IsTarget(aim) && InteractionAim.IsFacing(held.HomePosition);
        }
        string verb = PlayerToolWork.VerbOf(held.Kind);
        string work = verb != null ? $" · {verb} ({GameInput.Label(GameAction.Attack, "clic gauche")})" : "";
        string e = GameInput.Label(GameAction.Interact, "E");
        if (atPlace) Prompt(aim.transform, $"Reposer {label} à sa place ({e}){work}");
        else if (InteractionAim.HasTarget) { Prompt(null, null); return; }   // first person: something else is aimed, its E
        else Prompt(transform, $"Poser {label} au sol ({e}){work}");
        if (!GameInput.Down(GameAction.Interact, HuntInteraction.Key)) return;
        if (atPlace) PutBack();
        else LayDown(false);
    }

    // ───────────────────────── Requests ─────────────────────────

    /// <summary>The nearest free tool within reach, or a tool of ours lying at hand.</summary>
    void Probe()
    {
        offerTool = null;
        offerGround = null;
        Vector3 at = transform.position;
        float best = WorldTools.Reach;
        foreach (Grounded g in grounded)
        {
            if (g.view == null) continue;
            float d = WorldRouteGraph.FlatDistance(g.view.transform.position, at);
            if (d <= best) { best = d; offerGround = g; }
        }
        if (offerGround != null) return;
        best = float.MaxValue;
        foreach (ToolKind kind in Kinds)
        {
            // Looking only: reserve the nearest free one of the kind, then free it again at once (same frame).
            if (!WorldTools.TryReserve(kind, at, WorldTools.Reach, at, WorldTools.Reach, this, out LaidTool t)) continue;
            if (IsOurs(t)) continue;   // ours already (on the ground): never let it go here
            WorldTools.Release(t, this);
            float d = WorldRouteGraph.FlatDistance(t.Position, at);
            if (d < best) { best = d; offerTool = t; }
        }
    }

    bool IsOurs(LaidTool t)
    {
        if (t == held) return true;
        foreach (Grounded g in grounded) if (g.tool == t) return true;
        return false;
    }

    /// <summary>Reserves the tool now, takes it halfway through the gesture (the laid model goes, the fist has it).</summary>
    void Take(LaidTool tool)
    {
        if (tool == null || hands.Holding || pendingBorrow != null) return;
        if (!WorldTools.TryReserve(tool.Kind, tool.Position, 0.05f, tool.Position, 0.05f, this, out LaidTool t) || t != tool)
        {
            if (t != null && !IsOurs(t)) WorldTools.Release(t, this);
            return;
        }
        // Network client (lot mp_requetes_2): the host reserves it first (its NPCs then leave it alone).
        if (WorldRequests.Routes(PlayerIdentity.Of(this))) { SendBorrow(tool); return; }
        if (AfterWeapon(() => TakeReserved(tool), () => Free(tool))) return;
        TakeReserved(tool);
    }

    void TakeReserved(LaidTool tool)
    {
        bool low = tool.Height < LowTool;
        float seconds = low ? GroundGesture : HighGesture;
        if (!hands.Draw(IdOf(tool.Kind), LabelOf(tool.Kind), WorldTools.BuildHeld(tool), false, true, seconds))
        {
            Free(tool);
            NotificationManager.Instance?.ShowInfo($"Impossible de prendre {LabelOf(tool.Kind)}");
            return;
        }
        if (low && anim != null) anim.PlayBody("PickUp_Kneeling", seconds);
        Gesture(seconds, () =>
        {
            if (!WorldTools.TryTake(tool, this, transform.position))
            {
                Free(tool);
                hands.Clear();
                return;
            }
            held = tool;
            home = OwnerOf(tool.HomePosition);
            warned = stolen = false;
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
                Debug.Log($"[Player] Outil emprunté : {tool.Kind} ({(home != null ? home.ZoneId : "hors hameau")})");
        });
        offerTool = null;
        Prompt(null, null);
    }

    /// <summary>Back in its place (the registry shows it again), halfway through the gesture.</summary>
    void PutBack()
    {
        LaidTool tool = held;
        bool low = tool.Height < LowTool;
        float seconds = low ? GroundGesture : HighGesture;
        if (low && anim != null) anim.PlayBody("PickUp_Kneeling", seconds);
        hands.Stow(false, seconds);
        Gesture(seconds, () =>
        {
            Free(tool);   // back in place whatever the distance now: the gesture was made there
            if (held == tool) held = null;
        });
        Prompt(null, null);
    }

    /// <summary>
    /// The tool laid at the feet, still ours in the registry (nobody else takes it), until it is tidied
    /// (<see cref="WatchGrounded"/>). <paramref name="now"/>: no gesture (the hands are needed at once).
    /// </summary>
    void LayDown(bool now)
    {
        LaidTool tool = held;
        if (tool == null) return;
        System.Action lay = () =>
        {
            GameObject view = hands.Release();
            if (held == tool) held = null;
            if (view == null) { Free(tool); return; }
            Place(view);
            var g = new Grounded { tool = tool, view = view, aim = view.AddComponent<LumberAimTarget>(), minute = NowMinutes };
            g.aim.SetShape(BoundsOf(view));
            grounded.Add(g);
        };
        Prompt(null, null);
        if (now) { lay(); return; }
        if (anim != null) anim.PlayBody("PickUp_Kneeling", GroundGesture);
        Gesture(GroundGesture, lay);
    }

    void TakeFromGround(Grounded g)
    {
        if (g == null || g.view == null || hands.Holding) return;
        if (AfterWeapon(() => TakeFromGround(g), null)) return;
        GameObject model = WorldTools.BuildHeld(g.tool);
        if (!hands.Draw(IdOf(g.tool.Kind), LabelOf(g.tool.Kind), model, false, true, GroundGesture)) return;
        if (anim != null) anim.PlayBody("PickUp_Kneeling", GroundGesture);
        Gesture(GroundGesture, () =>
        {
            grounded.Remove(g);
            if (g.view != null) Destroy(g.view);
            held = g.tool;
            home = OwnerOf(g.tool.HomePosition);
            warned = stolen = false;
        });
        offerGround = null;
        Prompt(null, null);
    }

    /// <summary>
    /// A weapon in hand (or coming): it is put away first, with its gesture, then <paramref name="then"/> runs
    /// (<paramref name="otherwise"/> if that takes too long). False when the hands are already free.
    /// </summary>
    bool AfterWeapon(System.Action then, System.Action otherwise)
    {
        if (weapon == null || weapon.WantedInHand == null && weapon.Equipped == null && !weapon.Gesturing) return false;
        weapon.RequestEquip(null);
        afterWeaponUntil = Time.time + 2f * PlayerWeapon.GestureSeconds + 0.5f;
        afterWeapon = then;
        afterWeaponCancel = otherwise;
        return true;
    }

    void Gesture(float seconds, System.Action half)
    {
        atHalf = half;
        halfAt = Time.time + seconds * 0.5f;
        busyUntil = Time.time + seconds;
    }

    // ───────────────────────── Rules ─────────────────────────

    /// <summary>The hands are needed elsewhere: the tool goes down (true if it did).</summary>
    bool ForcedDown()
    {
        bool lost = !(hands.Borrowed && hands.ToolId == IdOf(held.Kind));   // something else took the fist
        if (lost || vitals != null && vitals.IsDead || controller != null && controller.IsSwimming())
        {
            if (!lost) hands.Clear();
            Free(held);   // back in its place
            held = null;
            Prompt(null, null);
            return true;
        }
        if (weapon != null && weapon.Equipped != null || lumber != null && lumber.Carrying || controller != null && controller.IsClimbing)
        {
            LayDown(true);
            return true;
        }
        return false;
    }

    /// <summary>Tools left on the ground go back to their place once out of the player's way.</summary>
    void WatchGrounded()
    {
        float now = NowMinutes;
        for (int i = grounded.Count - 1; i >= 0; i--)
        {
            Grounded g = grounded[i];
            bool far = g.view == null || WorldRouteGraph.FlatDistance(g.view.transform.position, transform.position) > TidyDistance;
            if (!far && now - g.minute < TidyMinutes) continue;
            if (g.view != null) Destroy(g.view);
            Free(g.tool);
            grounded.RemoveAt(i);
        }
    }

    /// <summary>Carried out of its hamlet: a warning, then a theft (once per loan).</summary>
    void WatchTheft()
    {
        if (home == null || stolen || string.IsNullOrEmpty(home.ZoneId)) return;
        float d = WorldRouteGraph.FlatDistance(home.GatheringPoint, transform.position);
        string place = HamletLabel.Of(home.ZoneId);
        string label = LabelOf(held.Kind);
        if (d > TheftRadius)
        {
            stolen = true;
            HamletReputation.Add(home.ZoneId, -TheftPenalty, ReputationReason.Theft,
                $"le voyageur a emporté {label} de « {place} »");
            NotificationManager.Instance?.ShowWarning($"Vous avez emporté {label} de {place} : c'est un vol.");
            return;
        }
        if (d > WarnRadius && !warned)
        {
            warned = true;
            NotificationManager.Instance?.ShowInfo($"Vous quittez {place} avec {label} : plus loin, ce serait un vol.");
        }
    }

    /// <summary>The hamlet a tool belongs to: the nearest within <see cref="OwnerRadius"/>, else none.</summary>
    static NPCHamlet OwnerOf(Vector3 p)
    {
        NPCHamlet h = NPCHamlet.Nearest(p);
        return h != null && WorldRouteGraph.FlatDistance(h.GatheringPoint, p) <= OwnerRadius ? h : null;
    }

    // ───────────────────────── Network (lot mp_requetes_2) ─────────────────────────
    // The laid tools are world (WorldTools, mirrored by NetNpcGearSync): a client's borrowing is reserved on the host
    // first (« tool.borrow »: a stand-in holder per client, NetToolHolder), and given back there (« tool.release »).
    // Laid at the client's feet the tool stays his on the host too (away from its place), as in solo.

    const string BorrowRequest = "tool.borrow", ReleaseRequest = "tool.release";
    /// <summary>Slack over <see cref="WorldTools.Reach"/> for a client's avatar (interpolated on the host) (m).</summary>
    const float RemoteSlack = 3f;

    /// <summary>Client: the tool asked of the host, waiting for its answer (no other take meanwhile).</summary>
    LaidTool pendingBorrow;
    /// <summary>Client: the tools the host holds for this player (released there when they are here).</summary>
    readonly HashSet<LaidTool> netBorrowed = new HashSet<LaidTool>();
    static readonly Dictionary<ulong, NetToolHolder> holders = new Dictionary<ulong, NetToolHolder>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetNetStatics() { holders.Clear(); }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void RegisterRequests()
    {
        WorldRequests.Register(BorrowRequest, HostBorrow);
        WorldRequests.Register(ReleaseRequest, HostRelease);
    }

    /// <summary>Gives <paramref name="tool"/> back to the registry (its place); the host's too when it holds it for us.</summary>
    void Free(LaidTool tool)
    {
        WorldTools.Release(tool, this);
        if (tool != null && netBorrowed.Remove(tool) && NetWorldRequests.CanSend)
            WorldRequests.Send(ReleaseRequest, new RequestArgs().I((int)WorldTools.NetId(tool)), reply => { });
    }

    /// <summary>Client: reserved here; the gesture starts once the host has it reserved too, else it is let go.</summary>
    void SendBorrow(LaidTool tool)
    {
        pendingBorrow = tool;
        WorldRequests.Send(BorrowRequest, new RequestArgs().I((int)WorldTools.NetId(tool)), reply =>
        {
            if (this == null) return;
            pendingBorrow = null;
            if (!reply.Ok)
            {
                WorldTools.Release(tool, this);
                WorldRequests.Show(reply);
                return;
            }
            netBorrowed.Add(tool);
            if (hands == null || hands.Holding) { Free(tool); return; }
            if (AfterWeapon(() => TakeReserved(tool), () => Free(tool))) return;
            TakeReserved(tool);
        });
    }

    static NetToolHolder HolderOf(ulong clientId)
    {
        if (holders.TryGetValue(clientId, out NetToolHolder h) && h != null && h.enabled) return h;
        var go = new GameObject("NetToolHolder_" + clientId);
        go.hideFlags = HideFlags.HideInHierarchy;
        DontDestroyOnLoad(go);
        h = go.AddComponent<NetToolHolder>();
        h.ClientId = clientId;
        holders[clientId] = h;
        return h;
    }

    /// <summary>Host: args (tool network id): reserved and taken for that client's stand-in holder.</summary>
    static void HostBorrow(RequestActor actor, RequestArgs args, RequestReply reply)
    {
        LaidTool tool = WorldTools.NetFind((uint)args.Int(0));
        if (tool == null) { reply.Refuse("Cet outil n'est plus là."); return; }
        if (!actor.Within(tool.Position, WorldTools.Reach + RemoteSlack)) { reply.Refuse("Vous êtes trop loin de cet outil."); return; }
        NetToolHolder holder = HolderOf(actor.ClientId);
        if (tool.holder == holder) { reply.Done(); return; }   // asked again (a retry): already ours
        if (!WorldTools.TryReserve(tool.Kind, tool.Position, 0.05f, tool.Position, 0.05f, holder, out LaidTool t) || t != tool)
        {
            if (t != null) WorldTools.Release(t, holder);
            reply.Refuse($"Quelqu'un a déjà pris {LabelOf(tool.Kind)}.", NotificationType.Info);
            return;
        }
        if (!WorldTools.TryTake(tool, holder, tool.Position))
        {
            WorldTools.Release(tool, holder);
            reply.Refuse($"Impossible de prendre {LabelOf(tool.Kind)}");
            return;
        }
        reply.Done();
    }

    /// <summary>Host: args (tool network id): back in its place if that client holds it.</summary>
    static void HostRelease(RequestActor actor, RequestArgs args, RequestReply reply)
    {
        LaidTool tool = WorldTools.NetFind((uint)args.Int(0));
        if (tool != null && holders.TryGetValue(actor.ClientId, out NetToolHolder h) && h != null) WorldTools.Release(tool, h);
        reply.Done();
    }

    /// <summary>Host: the clients gone (not in <paramref name="connected"/>): their tools go back to their places.</summary>
    internal static void NetReleaseGone(ICollection<ulong> connected)
    {
        if (holders.Count == 0) return;
        foreach (KeyValuePair<ulong, NetToolHolder> kv in holders)
            if (kv.Value != null && kv.Value.enabled && (connected == null || !connected.Contains(kv.Key)))
                kv.Value.enabled = false;   // a holder gone: the registry frees its tools at its next sweep
    }

    /// <summary>A load (or a new game): every borrowed tool is back in its place, the hand empty (the registry is not saved).</summary>
    void ReturnAll()
    {
        afterWeaponCancel?.Invoke();
        afterWeapon = afterWeaponCancel = null;
        atHalf = null;
        busyUntil = 0f;
        if (held != null)
        {
            if (hands != null && hands.Borrowed) hands.Clear();
            Free(held);
            held = null;
        }
        foreach (Grounded g in grounded)
        {
            if (g.view != null) Destroy(g.view);
            Free(g.tool);
        }
        grounded.Clear();
    }

    void BindEquipment(PlayerEquipment e)
    {
        if (equipment == e) return;
        if (equipment != null) equipment.OnEquipmentChanged -= OnEquipmentChanged;
        equipment = e;
        if (equipment != null) equipment.OnEquipmentChanged += OnEquipmentChanged;
    }

    void OnEquipmentChanged(string id)
    {
        if (id == null) ReturnAll();   // a game was loaded
    }

    static float NowMinutes => GameClock.Instance != null ? GameClock.Instance.TotalMinutes : Time.time / 60f;

    // ───────────────────────── Shapes ─────────────────────────

    /// <summary>The tool laid flat at the feet, a little ahead, across the way.</summary>
    void Place(GameObject view)
    {
        Vector3 p = transform.position + transform.forward * 0.8f;
        p.y = WorldRouteGraph.GroundHeight(p, transform.position.y);
        view.transform.SetPositionAndRotation(p, Quaternion.LookRotation(transform.right, Vector3.up));
        view.SetActive(true);
        Bounds b = BoundsOf(view);
        if (b.size.sqrMagnitude > 0f) view.transform.position += Vector3.up * (p.y + 0.01f - b.min.y);
    }

    static Bounds BoundsOf(GameObject go)
    {
        Renderer[] rs = go.GetComponentsInChildren<Renderer>();
        if (rs.Length == 0) return new Bounds(go.transform.position, Vector3.one * 0.5f);
        Bounds b = rs[0].bounds;
        foreach (Renderer r in rs) b.Encapsulate(r.bounds);
        b.Expand(0.15f);
        return b;
    }

    /// <summary>Aim shape of a laid tool: a long one stands upright against a wall, the others lie small.</summary>
    static Bounds ShapeOf(LaidTool t)
    {
        bool tall = t.Kind == ToolKind.Broom || t.Kind == ToolKind.Rake || t.Kind == ToolKind.Pitchfork || t.Kind == ToolKind.Scythe;
        return tall && t.Height >= LowTool ? new Bounds(t.Position, new Vector3(0.6f, 1.5f, 0.6f)) : new Bounds(t.Position, new Vector3(0.6f, 0.4f, 0.6f));
    }

    void Prompt(Transform owner, string text)
    {
        if (owner == promptOwner && text == promptText) return;
        if (promptOwner != null && promptOwner != owner) InteractionPrompt.HideIfCaller(promptOwner);
        promptOwner = owner;
        promptText = text;
        if (owner != null && text != null) InteractionPrompt.Show(text, owner);
        else if (owner != null) InteractionPrompt.HideIfCaller(owner);
    }
}

/// <summary>
/// Host: the stand-in holder of the tools a network client borrowed (lot mp_requetes_2), one per client. Disabled when
/// that client leaves: the registry then frees its tools (<see cref="WorldTools"/> sees a holder gone).
/// </summary>
public class NetToolHolder : MonoBehaviour
{
    public ulong ClientId;
}
