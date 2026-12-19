using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Working with a borrowed tool (user decision of 2026-12-16 « outil emprunté utilisable »): the left mouse button held
/// works with the tool in the fist (<see cref="PlayerBorrowedTool"/>), with the NPCs' chore clip (NPCChoreLibrary) on
/// the arms (<see cref="PlayerWeaponAnimator.KeepAction"/>):
///   - broom: sweeping (Bandage_Loop); useful to the hamlet, nothing to store;
///   - rake or pitchfork: raking hay (Bandage_Loop, Mining_Loop): fodder (<see cref="HamletResource.Fodder"/>) for the
///     tool's hamlet, at the NPCs' rate (<see cref="ChoreYield"/> « Hay »);
///   - scythe or sickle: mowing (TreeChopping_Loop): the grass lies down in front of him (<see cref="GrassTrampleSystem"/>,
///     it stands up again later) and, as for the NPCs, fodder (« Scythe » rate);
///   - scraper: only at a hide rack (« séchoir », <see cref="CraftStations"/>), kneeling (Fixing_Kneeling): hides for the
///     rack's hamlet (« Hides » rate);
///   - any other tool (axe, hammer): nothing here (the axe fells with E, <see cref="PlayerLumber"/>).
/// What the work brings is one world request, <see cref="TryCreditWork"/>: it checks (the tool, near its hamlet or the
/// rack, a store that wants it) then applies: the store (<see cref="HamletStores.Add"/>), at most
/// <see cref="UnitsPerHourCap"/> unit per game hour and per hamlet, and a little regard (<see cref="RegardPerHour"/>,
/// counted with the gifts, at most <see cref="RegardDailyCap"/> a day, <see cref="HamletReputation.AddCapped"/>).
/// On the player's own GameObject (added by <see cref="PlayerBorrowedTool"/>), one per player (ADR 0003). Nothing saved
/// but the stores and the regard themselves (world side).
/// </summary>
[DisallowMultipleComponent]
public class PlayerToolWork : MonoBehaviour
{
    /// <summary>The work is useful within this distance of the tool's hamlet (m): the theft warning's radius.</summary>
    public const float WorkRadius = PlayerBorrowedTool.WarnRadius;
    /// <summary>Most store units one hamlet gets from the traveller's work per game hour (per resource).</summary>
    public const float UnitsPerHourCap = 1f;
    /// <summary>Regard per game hour of useful work.</summary>
    public const float RegardPerHour = 1f;
    /// <summary>Most regard a day for helping (counted with the gifts of the day: the day's gifts already above it leave none).</summary>
    public const float RegardDailyCap = 2f;
    /// <summary>The work is credited by bouts of this many game minutes.</summary>
    const float CreditMinutes = 10f;
    /// <summary>The arms clip lingers this long after the button is released (s).</summary>
    const float ClipLinger = 0.25f;
    const float MowInterval = 0.35f, MowAhead = 1.1f, MowRadius = 1.1f;
    const float NoticeSeconds = 8f;

    PlayerBorrowedTool borrowed;
    PlayerHandTool hands;
    PlayerWeaponAnimator anim;
    PlayerControllerCC controller;
    PlayerVitals vitals;

    bool working;
    float workedMinutes;
    float lastMinute = -1f;
    float nextMow;
    float noticeAt = float.MinValue;
    string lastNotice;
    ToolKind workingKind;

    /// <summary>Units credited per hamlet and resource in the current game hour: key « zone|resource ».</summary>
    static readonly Dictionary<string, Vector2> creditedThisHour = new Dictionary<string, Vector2>();   // x: hour index, y: units

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { creditedThisHour.Clear(); }

    /// <summary>The gesture's name for the prompts (« Balayer »), null for a tool with no work here.</summary>
    public static string VerbOf(ToolKind kind)
    {
        switch (kind)
        {
            case ToolKind.Broom: return "Balayer";
            case ToolKind.Rake:
            case ToolKind.Pitchfork: return "Ratisser le foin";
            case ToolKind.Scythe:
            case ToolKind.Sickle: return "Faucher";
            case ToolKind.Scraper: return "Gratter une peau (au séchoir)";
            default: return null;
        }
    }

    /// <summary>The arms (or body, for the scraper) clip of the work: the NPCs' chore clips.</summary>
    static string ClipOf(ToolKind kind)
    {
        switch (kind)
        {
            case ToolKind.Broom:
            case ToolKind.Rake: return "Bandage_Loop";
            case ToolKind.Pitchfork: return "Mining_Loop";
            case ToolKind.Scythe:
            case ToolKind.Sickle: return "TreeChopping_Loop";
            case ToolKind.Scraper: return "Fixing_Kneeling";
            default: return null;
        }
    }

    /// <summary>The NPC chore whose yield the work follows (<see cref="ChoreYield"/>).</summary>
    static ChoreKind ChoreOf(ToolKind kind)
    {
        switch (kind)
        {
            case ToolKind.Rake:
            case ToolKind.Pitchfork: return ChoreKind.Hay;
            case ToolKind.Scythe:
            case ToolKind.Sickle: return ChoreKind.Scythe;
            case ToolKind.Scraper: return ChoreKind.Hides;
            default: return ChoreKind.Sweep;
        }
    }

    /// <summary>What the work is called in the hamlet's news (« balayé la place »).</summary>
    static string DeedOf(ToolKind kind)
    {
        switch (kind)
        {
            case ToolKind.Broom: return "balayé";
            case ToolKind.Rake:
            case ToolKind.Pitchfork: return "ratissé le foin";
            case ToolKind.Scythe:
            case ToolKind.Sickle: return "fauché l'herbe";
            case ToolKind.Scraper: return "gratté des peaux au séchoir";
            default: return "travaillé";
        }
    }

    void Awake()
    {
        borrowed = GetComponent<PlayerBorrowedTool>();
        hands = GetComponent<PlayerHandTool>();
        controller = GetComponent<PlayerControllerCC>();
        vitals = GetComponent<PlayerVitals>();
    }

    void OnDisable() => Stop();

    void Update()
    {
        if (borrowed == null) borrowed = GetComponent<PlayerBorrowedTool>();
        if (hands == null) hands = GetComponent<PlayerHandTool>();
        if (anim == null) anim = GetComponent<PlayerWeaponAnimator>();
        if (borrowed == null || hands == null || GamePause.IsPaused) { Stop(); return; }

        LaidTool tool = borrowed.Held;
        bool can = tool != null && hands.Ready && hands.Borrowed && VerbOf(tool.Kind) != null
                   && !(vitals != null && vitals.IsDead) && !UnifiedUIManager.HudShouldHide(false) && !UIInputUtils.IsTypingInInputField()
                   && !TimeSkipDirector.IsBusy && !NPCInteractionFocus.Any && !PlayerFishingAction.Active
                   && !(controller != null && (controller.IsClimbing || controller.IsSwimming()));
        if (!can || !(Input.GetMouseButton(0) || GameInput.PadHeld(GameAction.Attack)) || (!working && PointerOverUI())) { Stop(); return; }

        ToolKind kind = tool.Kind;
        Vector3 at = transform.position;
        // The scraper works only at a hide rack.
        if (kind == ToolKind.Scraper && !RackNear(at, out _))
        {
            Notice("Le grattoir sert au séchoir à peaux : approchez-vous d'un séchoir.");
            Stop();
            return;
        }

        if (!working || kind != workingKind) Begin(kind);
        string clip = ClipOf(kind);
        if (anim != null && clip != null)
        {
            if (kind == ToolKind.Scraper) anim.KeepBody(clip, ClipLinger);
            else anim.KeepAction(clip, ClipLinger);
        }
        if ((kind == ToolKind.Scythe || kind == ToolKind.Sickle) && Time.time >= nextMow)
        {
            nextMow = Time.time + MowInterval;
            GrassTrampleSystem.Stamp(at + transform.forward * MowAhead, MowRadius, 1f);
        }

        float now = NowMinutes;
        if (lastMinute >= 0f) workedMinutes += Mathf.Clamp(now - lastMinute, 0f, CreditMinutes);
        lastMinute = now;
        if (workedMinutes >= CreditMinutes)
        {
            float hours = workedMinutes / 60f;
            workedMinutes = 0f;
            TryCreditWork(gameObject, kind, borrowed.Home, at, hours, out string note);
            if (!string.IsNullOrEmpty(note)) Notice(note);
        }
    }

    void Begin(ToolKind kind)
    {
        working = true;
        workingKind = kind;
        workedMinutes = 0f;
        lastMinute = NowMinutes;
        nextMow = 0f;
    }

    void Stop()
    {
        if (!working) return;
        working = false;
        lastMinute = -1f;
        if (workingKind == ToolKind.Scraper && anim != null) anim.StopBody();
    }

    // ───────────────────────── Request ─────────────────────────

    /// <summary>
    /// Request: <paramref name="hours"/> game hours of work by <paramref name="who"/> with a <paramref name="kind"/> borrowed
    /// from <paramref name="home"/>, done at <paramref name="at"/>. Checks (a tool that works, near its hamlet, or at a hide
    /// rack for the scraper, a store that wants it) then applies (the store, capped per hour; a little regard, capped per
    /// day). <paramref name="note"/>: what the player is told (null: nothing new). True if anything was credited.
    /// </summary>
    public static bool TryCreditWork(GameObject who, ToolKind kind, NPCHamlet home, Vector3 at, float hours, out string note)
    {
        note = null;
        if (who == null || hours <= 0f || VerbOf(kind) == null) return false;
        // Network client (lot mp_requetes_2): the stores and the regard are the host's; its note comes with the answer.
        if (WorldRequests.Routes(PlayerIdentity.Of(who))) { SendCredit(kind, home, at, hours); return true; }
        return CreditWorld(kind, home, at, hours, out note);
    }

    /// <summary>World half of <see cref="TryCreditWork"/>: the store and the regard of the hamlet the work is for.</summary>
    static bool CreditWorld(ToolKind kind, NPCHamlet home, Vector3 at, float hours, out string note)
    {
        note = null;
        HamletStores stores = null;
        string zone = null;
        if (kind == ToolKind.Scraper)
        {
            if (!RackNear(at, out CraftStationInfo rack)) return false;
            stores = rack.stores;
            zone = stores != null ? stores.ZoneId : null;
        }
        else
        {
            if (home == null || string.IsNullOrEmpty(home.ZoneId)) { note = "Cet outil n'appartient à aucun hameau : ce travail ne sert à personne."; return false; }
            if (WorldRouteGraph.FlatDistance(home.GatheringPoint, at) > WorkRadius)
            { note = $"Trop loin de {HamletLabel.Of(home.ZoneId)} : ce travail ne lui sert à rien."; return false; }
            stores = HamletStores.ForHamlet(home);
            zone = home.ZoneId;
        }
        if (string.IsNullOrEmpty(zone)) return false;

        // The goods: the NPCs' rate for the same chore, capped per hamlet and game hour.
        bool useful = kind == ToolKind.Broom;
        int stored = 0;
        HamletResource storedRes = HamletResource.Fodder;
        if (stores != null)
            foreach (ChoreYield.Output o in ChoreYield.For(ChoreOf(kind)))
            {
                if (stores.Capacity(o.resource) <= 0 || stores.Amount(o.resource) >= stores.Capacity(o.resource)) continue;
                useful = true;
                float qty = Mathf.Min(o.perHour * hours, Room(zone, o.resource));
                if (qty <= 0f) continue;
                Spend(zone, o.resource, qty);
                int n = stores.Add(o.resource, qty, "travail du voyageur");
                if (n > 0) { stored += n; storedRes = o.resource; }
            }
        if (!useful)
        {
            note = kind == ToolKind.Scraper ? "Le séchoir n'a plus de place pour d'autres peaux."
                 : $"{HamletLabel.Of(zone)} n'a pas besoin de foin : son enclos est plein, ou il n'en a pas.";
            return false;
        }

        float regard = HamletReputation.AddCapped(zone, RegardPerHour * hours, ReputationReason.Gift, RegardDailyCap,
            $"le voyageur a {DeedOf(kind)} pour « {HamletLabel.Of(zone)} »", null);
        if (stored > 0) note = $"{HamletLabel.Of(zone)} : +{stored} {HamletStores.Label(storedRes)} grâce à votre travail.";
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
            Debug.Log($"[Player] Travail ({kind}, {hours * 60f:0} min) pour {zone} : {stored} unité(s), réputation +{regard:0.##}.");
        return stored > 0 || regard > 0f;
    }

    // ───────────────────────── Network (lot mp_requetes_2) ─────────────────────────

    const string CreditRequest = "toolwork.credit";
    /// <summary>The client's avatar stands this close to where he says he worked (m).</summary>
    const float RemoteReach = 10f;
    /// <summary>Most hours of work one request credits (a bout is <see cref="CreditMinutes"/>).</summary>
    const float MaxRemoteHours = 0.5f;
    static string lastRemoteNote;
    static float lastRemoteNoteAt = float.MinValue;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void RegisterRequests() => WorldRequests.Register(CreditRequest, HostCredit);

    static void SendCredit(ToolKind kind, NPCHamlet home, Vector3 at, float hours)
    {
        var args = new RequestArgs().I((int)kind).S(home != null ? home.ZoneId : "").F(at.x).F(at.y).F(at.z).F(hours);
        WorldRequests.Send(CreditRequest, args, reply =>
        {
            // The same note as in solo, not repeated within NoticeSeconds.
            if (string.IsNullOrEmpty(reply.Message) || reply.Message == lastRemoteNote && Time.time < lastRemoteNoteAt + NoticeSeconds) return;
            lastRemoteNote = reply.Message;
            lastRemoteNoteAt = Time.time;
            NotificationManager.Instance?.ShowInfo(reply.Message);
        });
    }

    /// <summary>Host: args (tool kind; the tool's hamlet zone; where x, y, z, hours).</summary>
    static void HostCredit(RequestActor actor, RequestArgs args, RequestReply reply)
    {
        var at = new Vector3(args.Float(0), args.Float(1), args.Float(2));
        if (!actor.Within(at, RemoteReach)) { reply.Refuse(null); return; }
        string zone = args.Str(0);
        NPCHamlet home = null;
        if (!string.IsNullOrEmpty(zone))
            foreach (NPCHamlet h in NPCHamlet.All)
                if (h != null && h.ZoneId == zone) { home = h; break; }
        bool done = CreditWorld((ToolKind)args.Int(0), home, at, Mathf.Clamp(args.Float(3), 0f, MaxRemoteHours), out string note);
        if (done) reply.Done(note, NotificationType.Info);
        else reply.Refuse(note, NotificationType.Info);
    }

    /// <summary>Units the traveller's work may still bring <paramref name="zone"/> in <paramref name="res"/> this game hour.</summary>
    static float Room(string zone, HamletResource res)
    {
        string key = zone + "|" + res;
        float hour = Mathf.Floor(NowMinutes / 60f);
        if (!creditedThisHour.TryGetValue(key, out Vector2 v) || v.x != hour) return UnitsPerHourCap;
        return Mathf.Max(0f, UnitsPerHourCap - v.y);
    }

    static void Spend(string zone, HamletResource res, float units)
    {
        string key = zone + "|" + res;
        float hour = Mathf.Floor(NowMinutes / 60f);
        if (!creditedThisHour.TryGetValue(key, out Vector2 v) || v.x != hour) v = new Vector2(hour, 0f);
        v.y += units;
        creditedThisHour[key] = v;
    }

    static bool RackNear(Vector3 at, out CraftStationInfo rack)
    {
        foreach (CraftStationInfo s in CraftStations.Near(at))
            if (s.station == CraftStation.Workbench && s.workbench == CraftWorkbench.HideRack) { rack = s; return true; }
        rack = default(CraftStationInfo);
        return false;
    }

    void Notice(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (text == lastNotice && Time.time < noticeAt + NoticeSeconds) return;
        lastNotice = text;
        noticeAt = Time.time;
        NotificationManager.Instance?.ShowInfo(text);
    }

    static bool PointerOverUI() =>
        UnityEngine.EventSystems.EventSystem.current != null && UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject();

    static float NowMinutes => GameClock.Instance != null ? GameClock.Instance.TotalMinutes : Time.time / 60f;
}
