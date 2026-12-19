using UnityEngine;

/// <summary>
/// Tools taken and put back (BUG-20261216-093356, outils_pnj): an NPC whose chore (or craft, <see cref="WorkStations"/>)
/// needs a tool (<see cref="WorldTools.ForChore"/>) goes to take one laid in the world first (the brooms against the
/// houses, the axe on the chopping block, the smith's hammer on the bench...), bends or reaches for it (UAL PickUp
/// clip), carries it to the work and holds it through the bouts and their pauses; when the chore is over it walks
/// back and puts it down where it was. Never a tool out of thin air:
///   - all tools of the kind taken: it waits (the agenda decides meanwhile) and tries again at the next decision;
///   - none laid near home: no chore needing one (the beds and the hides are worked by hand, the rake gives way to the beds);
///   - talking with the player during the chore: a pause, the tool stays in hand;
///   - interrupted otherwise (night, going home, a hunt, an alarm, the rain, a quest...): it puts the tool away on itself
///     (outil_dos, user request of 2026-12-18, <see cref="StowWorldTool"/>): the axe, the sickle, the scraper and the
///     hammer at the belt (right hip, handle down), the broom, the rake, the pitchfork and the scythe on the back
///     (slots BackItem.Belt* / Back* of BackGearProps, placed by <see cref="BackGear.Place"/>); still its own (reserved),
///     neither in hand nor on the ground (<see cref="WorldTools.Stow"/>);
///   - the chore resumes: before the next bout it takes it in hand again where it stands, a short gesture (the pickup
///     clip, <see cref="DrawStowedTool"/>), without fetching anything; it walks to the work with it put away;
///   - the chore is over for the day (evening, market, a quest): it brings it back to its place, from its hand or from its
///     belt / back, as before. The way back blocked: it keeps it on till it goes indoors (<see cref="KeepToolTillHome"/>);
///   - never stuck reserved: back in its place unseen when the villager goes indoors (its house, away hunting, hiding),
///     when a day has gone by with it put away out of the chore, at a time skip or a load (WorldTools.Release, not saved);
///   - the ground is the last resort: fleeing in a panic, the tool in hand is dropped where it stands (outil_au_sol, user
///     decision of 2026-12-16: <see cref="WorldTools.Drop"/>; put away already, it stays on). It takes it again at its
///     next chore decision (the nearest free tool of the kind is the one at its feet), or another villager passing by
///     brings it back to its place (<see cref="TryTidyDroppedTool"/>, also for the tools of older saves).
/// Hooks in NPCRoutine.Chores.cs: DecideChore (<see cref="ToolStepDecide"/>, <see cref="PrepareChoreTool"/>),
/// ArriveAtChore (<see cref="ToolArrive"/>), BeginChoreBout (<see cref="DrawStowedTool"/>), LateUpdate
/// (<see cref="UpdateWorldTool"/>, <see cref="ChoreClip"/>). NPCRoutine.Arms.cs: <see cref="ToolInHands"/>.
/// </summary>
public partial class NPCRoutine
{
    const float ToolHomeRadius = 140f;   // tools looked for this close to home (m)...
    const float ToolWorkRadius = 45f;    // ...or to the work (the forge's hammer, far from a smith's home)
    const float ToolGestureFallback = 0.9f;   // seconds of the gesture without its clip
    const float TidyRadius = 30f;             // a tool lying this close is brought back by a passer-by (m)...
    const float TidyAfterSeconds = 90f;       // ...once it has lain there this long (its holder may come back for it first)
    static readonly Vector2 TidyCheckSeconds = new Vector2(20f, 40f);

    enum ToolStep { None, Fetch, Take, ToWork, Return, Put, Draw }
    enum ToolGate { Proceed, Walked, Wait, Dropped }

    LaidTool worldTool;          // reserved, then in hand
    GameObject worldToolModel;   // the model in the fist
    ToolStep toolStep;
    float toolSwapTime, toolGestureEnd;
    AnimationClip toolGestureClip;
    bool toolTidy;               // bringing back a tool someone left on the ground (not for a chore)
    float nextTidyCheck;
    int toolStowDay = -1;        // game day it was put away on the villager (outil_dos)
    bool toolKeepTillHome;       // the way back to its place was blocked: kept on till it goes indoors

    /// <summary>A tool in hand or being taken (not one put away on it): the right hand is not free for the guard's spear.</summary>
    bool ToolInHands => worldTool != null && !worldTool.Stowed;

    /// <summary>Clip of today's chore: the chore library's, else the artisan's (<see cref="WorkStations.WorkClip"/>).</summary>
    static AnimationClip ChoreClip(ChoreKind kind) => NPCChoreLibrary.ClipFor(kind) ?? WorkStations.WorkClip(kind);

    /// <summary>True if <paramref name="kind"/> can be done from home: no tool needed, or one laid near home.</summary>
    bool ChoreToolLaid(ChoreKind kind)
    {
        ToolKind tool = WorldTools.ForChore(kind);
        return tool == ToolKind.None || !WorldTools.Required(kind) || WorldTools.AnyLaid(tool, home, ToolHomeRadius);
    }

    // ───────── Decision (DecideChore) ─────────

    /// <summary>
    /// The tool's own steps, first in DecideChore: a gesture going on, the walk to the work once the tool is in hand,
    /// the walk back to put it down when the chore is over. True if it handled the decision.
    /// </summary>
    bool ToolStepDecide(bool questBound, out bool walk)
    {
        walk = false;
        if (worldTool == null)
        {
            toolStep = ToolStep.None;
            toolTidy = false;
            return !questBound && TryTidyDroppedTool(out walk);
        }
        if (toolStep == ToolStep.Take || toolStep == ToolStep.Put || toolStep == ToolStep.Draw) return true;   // bending for it
        if (toolStep == ToolStep.Fetch || toolStep == ToolStep.Return)
        {
            // Deciding while it should be walking to the tool or its place: the way was blocked (GiveUpErrand).
            // Bringing it back: kept on till it goes indoors (outil_dos); going for it: the reservation is given up.
            if (toolStep == ToolStep.Return && (worldTool.InHand || worldTool.Stowed)) KeepToolTillHome();
            else ReleaseWorldTool();
            return false;
        }
        bool goesOn = !toolTidy && ChoreGoesOn(questBound);   // a tool brought back goes straight to its place
        if (toolStep == ToolStep.ToWork && goesOn)
        {
            toolStep = ToolStep.None;
            walk = StartTravel(Errand.Chore, choreSpot, NPCWorkplaces.NearestSettlement(choreSpot), travelSpeed, State.Travel);
            if (!walk) DropChore();
            return true;
        }
        if ((worldTool.InHand || worldTool.Stowed) && !goesOn)
        {
            // Over for today (or a tool found on the ground): back in its place, from the hand or from the belt / back.
            if (toolKeepTillHome) return false;   // its way back was blocked: on it till it goes indoors
            Vector3 stand = WorldTools.HomeStandPoint(worldTool, transform.position);
            toolStep = ToolStep.Return;
            walk = StartTravel(Errand.Chore, stand, NPCWorkplaces.NearestSettlement(stand), walkSpeed, State.Travel);
            if (!walk)
            {
                KeepToolTillHome();
                return false;
            }
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
                Debug.Log($"[NPC] {name} rapporte son outil ({worldTool.Kind})" + (worldTool.Stowed ? " rangé sur lui" : ""));
            return walk;
        }
        if (toolStep == ToolStep.ToWork) toolStep = ToolStep.None;
        return false;
    }

    /// <summary>Same tests as DecideChore: today's chore still runs at this hour.</summary>
    bool ChoreGoesOn(bool questBound)
    {
        if (questBound || choreKind == ChoreKind.None || !chorePicked || GameClock.Instance == null) return false;
        float h = GameClock.Instance.HourOfDay;
        if (h < workStart || h >= ChoreEndHour) return false;
        return !(marketPlanned && !marketDone && h >= marketHour && marketZone != null);
    }

    /// <summary>
    /// Before setting off to the chore spot (picked): the tool of the chore, from where it lies. Proceed: no tool needed,
    /// already in hand, or worked by hand; Walked: on the way to the tool; Wait: all taken (spot given back, retried
    /// later); Dropped: none laid near home, no chore today.
    /// </summary>
    ToolGate PrepareChoreTool(out bool walk)
    {
        walk = false;
        ToolKind kind = WorldTools.ForChore(choreKind);
        if (kind == ToolKind.None) return ToolGate.Proceed;
        if (worldTool != null)
        {
            if (worldTool.Kind == kind && (worldTool.InHand || worldTool.Stowed)) return ToolGate.Proceed;   // put away: in hand again at the work
            ReleaseWorldTool();
        }
        if (!WorldTools.AnyLaid(kind, home, ToolHomeRadius) && !WorldTools.AnyLaid(kind, choreSpot, ToolWorkRadius))
        {
            if (choreKind == ChoreKind.Rake)
            {
                choreKind = ChoreKind.Field;   // no rake about: the beds, by hand or with a sickle (same claim)
                return PrepareChoreTool(out walk);
            }
            if (!WorldTools.Required(choreKind)) return ToolGate.Proceed;   // by hand
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
                Debug.Log($"[NPC] {name} : aucun outil ({kind}) posé près de chez lui, pas de corvée {choreKind}");
            DropChore();
            return ToolGate.Dropped;
        }
        if (!WorldTools.TryReserveOnTheWay(kind, transform.position, home, ToolHomeRadius, choreSpot, ToolWorkRadius, this, out LaidTool tool))
        {
            if (!WorldTools.Required(choreKind)) return ToolGate.Proceed;   // all taken: by hand today
            // All taken: the spot is given back, tried again at a later decision.
            chorePicked = false;
            ReleaseChoreClaim();
            LumberAbandon();
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
                Debug.Log($"[NPC] {name} : tous les outils ({kind}) sont pris, attend");
            if (DrawsUntypedChores && Random.value < 0.5f) choreKind = PickUntypedChore();   // or something else today
            return ToolGate.Wait;
        }
        worldTool = tool;
        toolStep = ToolStep.Fetch;
        Vector3 stand = WorldTools.StandPoint(tool, transform.position);
        walk = StartTravel(Errand.Chore, stand, NPCWorkplaces.NearestSettlement(stand), travelSpeed, State.Travel);
        if (!walk)
        {
            ReleaseWorldTool();
            DropChore();
        }
        else if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] {name} va prendre un outil ({kind}) à {WorldRouteGraph.FlatDistance(transform.position, tool.Position):F0} m");
        return ToolGate.Walked;
    }

    /// <summary>
    /// A villager free for a moment (between its decisions, its chore not under way) sees a tool left on the ground in
    /// its hamlet: it goes to pick it up and brings it back to its place (the user's « un autre PNJ le rapporte »).
    /// True if it set off (<paramref name="walk"/>).
    /// </summary>
    bool TryTidyDroppedTool(out bool walk)
    {
        walk = false;
        if (Time.time < nextTidyCheck || !errandsEnabled || CurrentErrand == Errand.Chore || hunt != null) return false;
        nextTidyCheck = Time.time + Random.Range(TidyCheckSeconds.x, TidyCheckSeconds.y);
        if (WorldTools.DroppedCount() == 0 || GameClock.Instance == null) return false;
        float h = GameClock.Instance.HourOfDay;
        if (h < workStart || h >= ChoreEndHour) return false;
        if (!WorldTools.TryReserveDropped(transform.position, TidyRadius, TidyAfterSeconds, home, ToolHomeRadius, this, out LaidTool tool))
            return false;
        Vector3 stand = WorldTools.StandPoint(tool, transform.position);
        worldTool = tool;
        toolTidy = true;
        toolStep = ToolStep.Fetch;
        walk = StartTravel(Errand.Chore, stand, NPCWorkplaces.NearestSettlement(stand), walkSpeed, State.Travel);
        if (!walk)
        {
            ReleaseWorldTool();
            return false;
        }
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] {name} ramasse {ToolName(tool.Kind)} laissé(e) au sol ({WorldRouteGraph.FlatDistance(transform.position, tool.Position):F0} m) pour le ranger");
        return true;
    }

    /// <summary>ArriveAtChore: at the tool's place, to take it or to put it down. True if it handled the arrival.</summary>
    bool ToolArrive()
    {
        if (worldTool == null || (toolStep != ToolStep.Fetch && toolStep != ToolStep.Return)) return false;
        SetAnchor(transform.position, travelZone, Errand.Chore);
        StartToolGesture(toolStep == ToolStep.Fetch);
        return true;
    }

    void StartToolGesture(bool take)
    {
        NPCToolProps props = NPCToolProps.Load();
        AnimationClip clip = props == null ? null : worldTool.Height < 0.45f ? props.pickUpLow : props.pickUpHigh;
        StartGesture(clip, take ? ToolStep.Take : ToolStep.Put);
    }

    /// <summary>
    /// BeginChoreBout (outil_dos): the tool put away on it comes back in hand first, where it stands, with a short
    /// gesture (the standing pickup clip); the bout starts at the next decision. True if the gesture started.
    /// </summary>
    bool DrawStowedTool()
    {
        if (worldTool == null || !worldTool.Stowed || toolStep != ToolStep.None) return false;
        NPCToolProps props = NPCToolProps.Load();
        StartGesture(props != null ? props.pickUpHigh : null, ToolStep.Draw);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] {name} reprend {ToolName(worldTool.Kind)} en main");
        return true;
    }

    void StartGesture(AnimationClip clip, ToolStep step)
    {
        float seconds = clip != null ? Mathf.Clamp(clip.length, 0.6f, 2.5f) : ToolGestureFallback;
        Enter(State.Linger);
        stateEndTime = Time.time + seconds + 1f;
        toolGestureClip = clip;
        toolSwapTime = Time.time + seconds * 0.5f;   // the hand reaches the tool
        toolGestureEnd = Time.time + seconds;
        toolStep = step;
    }

    // ───────── Every frame (LateUpdate) ─────────

    /// <summary>
    /// The tool reserved, held or put away: put away on the NPC as soon as it leaves its chore (outil_dos), back in its
    /// place once it goes indoors; the hand-over in the middle of the gesture. True while a take / put / draw gesture
    /// plays (its clip: <see cref="toolGestureClip"/>).
    /// </summary>
    bool UpdateWorldTool()
    {
        if (worldTool == null) return false;
        if (worldTool.Holder != (Object)this)
        {
            // The world took it back (time skip, load): in its place already, the hands empty.
            DropWorldToolModel();
            ClearWorldTool();
            return false;
        }
        bool log = GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC);
        if (sheltered || Current == State.Away || Current == State.Sheltered)
        {
            // Gone indoors (its house, away hunting, hiding from a beast): back in its place, unseen (outil_dos).
            if (log && (worldTool.InHand || worldTool.Stowed)) Debug.Log($"[NPC] {name} rentre : {ToolName(worldTool.Kind)} revient à sa place");
            ReleaseWorldTool();
            return false;
        }
        bool onChore = Current == State.Travel ? travelErrand == Errand.Chore : CurrentErrand == Errand.Chore;
        if (worldTool.Stowed && !onChore && GameClock.Instance != null && GameClock.Instance.Day != toolStowDay)
        {
            // A night went by with it put away out of the chore (asleep by the fire, a long errand): back in its place.
            if (log) Debug.Log($"[NPC] {name} : {ToolName(worldTool.Kind)} rangé(e) depuis la veille revient à sa place");
            ReleaseWorldTool();
            return false;
        }
        if (toolStep == ToolStep.Draw) return UpdateDrawGesture();
        bool free = onChore && hunt == null && Current != State.GoHome && Current != State.Rest && movement != null
                    && !movement.IsInDialogue && !movement.IsFleeing && !movement.RoutineSuspended;
        // A word with the player is a pause, not the end of the work: the tool stays in hand (BUG-20261218-140632).
        if (onChore && movement != null && movement.IsInDialogue && hunt == null && !movement.IsFleeing) return false;
        if (!free)
        {
            if (worldTool.Stowed)
            {
                // Put away already: kept on; the walk or the gesture it was on (back to its place, putting it there)
                // is planned again at its next decision.
                toolStep = ToolStep.None;
                toolGestureClip = null;
                toolSwapTime = 0f;
                return false;
            }
            if (!worldTool.InHand)
            {
                if (log) Debug.Log($"[NPC] {name} interrompu : renonce à {ToolName(worldTool.Kind)}");
                ReleaseWorldTool();
                return false;
            }
            if (movement != null && movement.IsFleeing)
            {
                // Last resort: running for its life, the tool in hand is dropped where it stands (outil_au_sol).
                if (log) Debug.Log($"[NPC] {name} s'enfuit : lâche {ToolName(worldTool.Kind)} au sol");
                DropWorldToolOnGround();
                return false;
            }
            if (!StowWorldTool()) DropWorldToolOnGround();   // a kind never put away (none today)
            return false;
        }
        if (toolStep != ToolStep.Take && toolStep != ToolStep.Put) return false;

        // Faces the tool while reaching for it.
        Vector3 to = worldTool.Position - transform.position;
        to.y = 0f;
        if (to.sqrMagnitude > 0.01f)
        {
            lookRotation = Quaternion.LookRotation(to);
            transform.rotation = Quaternion.Slerp(transform.rotation, lookRotation, 1f - Mathf.Exp(-6f * Time.deltaTime));
        }
        nextLookTime = Time.time + 1f;

        if (toolSwapTime > 0f && Time.time >= toolSwapTime)
        {
            toolSwapTime = 0f;
            if (toolStep == ToolStep.Take)
            {
                if (WorldTools.TryTake(worldTool, this, transform.position)) HoldWorldToolModel();
                else { ReleaseWorldTool(); return false; }
            }
            else
            {
                DropWorldToolModel();
                // Short of its place (a step too far): in its place all the same, never on the ground (outil_dos).
                if (!WorldTools.PutBack(worldTool, this, transform.position)) WorldTools.Release(worldTool, this);
            }
        }
        if (Time.time < toolGestureEnd) return true;

        // Gesture over: to the work with the tool, or free hands.
        toolGestureClip = null;
        if (toolStep == ToolStep.Take) toolStep = ToolStep.ToWork;
        else ClearWorldTool();
        nextDecisionTime = Time.time;
        return false;
    }

    /// <summary>The draw gesture (outil_dos): the tool from the belt / back to the fist halfway through. Cut short by anything that stops the work.</summary>
    bool UpdateDrawGesture()
    {
        if (hunt != null || movement == null || movement.IsFleeing || movement.IsInDialogue || movement.RoutineSuspended || Current != State.Linger)
        {
            // Stopped: put away still (or in hand already: the usual rules next frame); the next decision goes on.
            toolStep = ToolStep.None;
            toolGestureClip = null;
            toolSwapTime = 0f;
            return false;
        }
        if (toolSwapTime > 0f && Time.time >= toolSwapTime)
        {
            toolSwapTime = 0f;
            if (!WorldTools.TryDraw(worldTool, this)) { ReleaseWorldTool(); return false; }
            toolKeepTillHome = false;
            HoldWorldToolModel();
        }
        if (Time.time < toolGestureEnd) return true;
        toolGestureClip = null;
        toolStep = ToolStep.None;   // in hand: the bout starts at the next decision (BeginChoreBout)
        nextDecisionTime = Time.time;
        return false;
    }

    void HoldWorldToolModel()
    {
        DropWorldToolModel();
        Animator body = animator != null ? animator.GetComponent<Animator>() : null;
        GameObject model = WorldTools.BuildHeld(worldTool);
        if (model == null) return;
        if (!NPCChoreTools.Attach(model, body, HumanBodyBones.RightHand)) { Destroy(model); return; }
        model.SetActive(true);
        worldToolModel = model;
    }

    void DropWorldToolModel()
    {
        if (worldToolModel != null) Destroy(worldToolModel);
        worldToolModel = null;
    }

    /// <summary>
    /// outil_dos: the tool in hand is put away on the NPC (belt or back, <see cref="WorldTools.Stow"/>), its model moved
    /// from the fist to its slot (<see cref="BackGearProps"/>, NPC slots; none: out of sight). False if it cannot be.
    /// </summary>
    bool StowWorldTool()
    {
        if (worldTool == null || !WorldTools.Stow(worldTool, this)) return false;
        toolStep = ToolStep.None;
        toolGestureClip = null;
        toolSwapTime = 0f;
        toolStowDay = GameClock.Instance != null ? GameClock.Instance.Day : -1;
        PlaceStowedToolModel();
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] {name} interrompu : range {ToolName(worldTool.Kind)} " + (IsLongTool(worldTool.Kind) ? "dans son dos" : "à sa ceinture"));
        return true;
    }

    void PlaceStowedToolModel()
    {
        GameObject model = worldToolModel != null ? worldToolModel : WorldTools.BuildHeld(worldTool);
        worldToolModel = null;
        if (model == null) return;
        Animator body = animator != null ? animator.GetComponent<Animator>() : null;
        BackGearProps.Slot slot = WorldTools.StowSlot(worldTool.Kind, out BackItem item) ? BackGearProps.Load().Find(item, true) : null;
        if (slot == null || !BackGear.Place(model, body, slot)) { Destroy(model); return; }   // no slot: put away out of sight
        model.SetActive(true);
        worldToolModel = model;
    }

    /// <summary>
    /// The way back to its place blocked (outil_dos): the tool stays on the NPC, put away, till it goes indoors (back in
    /// its place then, or after a night, <see cref="UpdateWorldTool"/>); no new walk back meanwhile.
    /// </summary>
    void KeepToolTillHome()
    {
        if (worldTool == null) return;
        if (worldTool.InHand && !StowWorldTool()) { ReleaseWorldTool(); return; }
        toolStep = ToolStep.None;
        toolKeepTillHome = true;
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] {name} ne peut pas rapporter {ToolName(worldTool.Kind)} : le garde sur lui jusqu'à chez lui");
    }

    /// <summary>
    /// The tool given up at once, in hand, put away or only reserved: back in its place unseen (indoors, a blocked way,
    /// another kind needed: outil_dos); a tool on the ground only reserved stays there. The hands empty.
    /// </summary>
    void ReleaseWorldTool()
    {
        DropWorldToolModel();
        if (worldTool != null) WorldTools.Release(worldTool, this);
        ClearWorldTool();
    }

    /// <summary>Last resort (a panicked flight): the tool in hand or put away is dropped on the ground where it stands (outil_au_sol).</summary>
    void DropWorldToolOnGround()
    {
        DropWorldToolModel();
        if (worldTool != null && !WorldTools.Drop(worldTool, this, transform.position, transform.forward))
            WorldTools.Release(worldTool, this);
        ClearWorldTool();
    }

    void ClearWorldTool()
    {
        worldTool = null;
        toolTidy = false;
        toolStep = ToolStep.None;
        toolGestureClip = null;
        toolSwapTime = 0f;
        toolKeepTillHome = false;
    }

    static bool IsLongTool(ToolKind kind) =>
        kind == ToolKind.Broom || kind == ToolKind.Rake || kind == ToolKind.Pitchfork || kind == ToolKind.Scythe;

    /// <summary>« (va prendre la hache) »... for the debug tab, empty without a tool.</summary>
    string ToolTabSuffix()
    {
        if (worldTool == null) return "";
        string tool = ToolName(worldTool.Kind);
        switch (toolStep)
        {
            case ToolStep.Fetch: return toolTidy ? " (va ramasser " + tool + " laissé au sol)" : " (va prendre " + tool + ")";
            case ToolStep.Take: return " (prend " + tool + ")";
            case ToolStep.Return: return " (rapporte " + tool + " à sa place)";
            case ToolStep.Put: return " (repose " + tool + ")";
            case ToolStep.Draw: return " (reprend " + tool + " en main)";
            default:
                if (worldTool.Stowed) return " (" + tool + (IsLongTool(worldTool.Kind) ? " dans le dos)" : " à la ceinture)");
                return worldTool.InHand ? " (" + tool + " en main)" : "";
        }
    }

    static string ToolName(ToolKind kind)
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
            case ToolKind.Lantern: return "la lanterne";
            default: return "l'outil";
        }
    }
}
