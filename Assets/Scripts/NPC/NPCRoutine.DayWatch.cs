using UnityEngine;

/// <summary>
/// The villager's own day watch (<see cref="HamletDayWatch"/> picks who and when): when its session comes and it stands
/// free (idle, strolling, lingering, between two chore bouts), the guard (or hunter) of a hamlet with a watchtower walks to
/// the foot of the tower's ladder by a planned way, climbs it, scans the land from the deck and comes down at the end of
/// the session, with the lookout's machinery (NPCRoutine.Lookout.cs: the climb clips, the spear on its back on the ladder,
/// the talk on the deck, the save at the foot). Up there it calls out a beast coming near (HamletNightWatch.Tick).
/// Not saved: the session is drawn again from the hamlet and the day.
/// </summary>
public partial class NPCRoutine
{
    const float DayWatchCheckSeconds = 2f;

    bool dayLookout;                 // the lookout climb is the day watch's (NPCRoutine.Lookout.cs)
    float dayWatchNextCheck;
    float dayWatchWhyLogTime = float.NegativeInfinity;

    /// <summary>The guard post's own lookout (guetteur, sentinelle, vigie): its tower is its trade, no day watch turn.</summary>
    public bool IsPostLookout => IsLookoutRole();

    /// <summary>Could take a day watch session now: up and about, not hunting, not away, not quest-bound, not hurt,
    /// not in its morning rest after the night watch.</summary>
    public bool FreeForDayWatch =>
        started && errandsEnabled && !IsQuestBound() && !morningRest && hunt == null
        && Current != State.Sheltered && Current != State.Away && (Needs == null || !Needs.IsWounded);

    /// <summary>On its day watch: walking to the tower, on the ladder or up on the deck.</summary>
    public bool OnDayWatch => dayLookout && lookoutPhase != LookoutPhase.None;

    /// <summary>Its session goes on (NPCRoutine.Lookout.cs OnDuty): by day, still the hamlet's holder, fit.</summary>
    bool DayWatchDutyNow()
    {
        if (!dayLookout || GameClock.Instance == null || IsNight() || IsQuestBound()) return false;
        if (Needs != null && Needs.IsWounded) return false;
        return HamletDayWatch.HolderNow(HomeHamlet) == this;
    }

    /// <summary>
    /// NPCRoutine.Lookout.cs UpdateLookout, when no climb runs: its session has come and it stands free: to the tower.
    /// </summary>
    void TryStartDayWatch()
    {
        if (Time.time < dayWatchNextCheck) return;
        dayWatchNextCheck = Time.time + DayWatchCheckSeconds + Random.Range(0f, 0.5f);
        if (!errandsEnabled || !started || GameClock.Instance == null || IsNight() || Time.time < lookoutCooldownUntil) return;
        NPCHamlet hamlet = HomeHamlet;
        if (hamlet == null || HamletDayWatch.HolderNow(hamlet) != this) return;

        // Free: standing about, strolling, visiting (not on a day seat), lingering (a chore bout ends when it walks off).
        bool free = Current == State.Idle || Current == State.Linger || Current == State.Stroll
                    || (Current == State.Visit && daySeat == null);
        if (!free || daySeated || Posed || Time.time < needsBusyUntil) { DayWatchWhy("occupé (" + Current + ")"); return; }
        if (movement.RoutineSuspended || movement.IsInDialogue || movement.IsFleeing) return;

        Ladder ladder = HamletDayWatch.TowerOf(hamlet);
        if (ladder == null) return;
        if (LookoutClaims.TryGetValue(ladder, out NPCRoutine owner) && owner != null && owner != this
            && owner.isActiveAndEnabled && owner.lookoutLadder == ladder) { DayWatchWhy("tour déjà occupée par " + owner.NpcName); return; }

        dayLookout = true;
        if (movement.HasDestination) movement.ClearDestination();
        BeginLookoutWalk(ladder);
        LogDayWatch("va faire le guet de jour à la tour");
    }

    /// <summary>The day lookout is over (NPCRoutine.Lookout.cs EndLookout): back to its day.</summary>
    void AfterDayLookout()
    {
        if (!dayLookout) return;
        dayLookout = false;
        LogDayWatch("fin du guet de jour");
    }

    /// <summary>Debug overlay label while on day watch, else null (NightWatchLabel).</summary>
    string DayWatchLabel()
    {
        if (!OnDayWatch) return null;
        return lookoutPhase == LookoutPhase.Posted ? "Guet de jour sur la tour" : "Guet de jour (montée / descente)";
    }

    /// <summary>« Votre activité du moment » for the chat AI while on day watch, else null.</summary>
    string DescribeDayWatch()
    {
        if (!OnDayWatch) return null;
        return lookoutPhase == LookoutPhase.ToFoot
            ? "Votre activité du moment : vous alliez prendre votre tour de guet en haut de la tour de guet du hameau, quand le voyageur vous a abordé"
            : "Votre activité du moment : vous faites votre tour de guet de la journée en haut de la tour de guet du hameau, à surveiller les environs";
    }

    void DayWatchWhy(string why)
    {
        if (!GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC) || Time.time - dayWatchWhyLogTime < 60f) return;
        dayWatchWhyLogTime = Time.time;
        Debug.Log($"[NPC] {name} (guet de jour) ne monte pas encore : {why}");
    }

    void LogDayWatch(string what)
    {
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] {name} (guet de jour) : {what}");
    }
}
