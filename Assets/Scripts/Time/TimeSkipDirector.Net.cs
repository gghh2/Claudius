using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Network side of the time skip (lot mp_temps): the host runs a shared skip decided by the vote
/// (<see cref="NetTimeSkip"/>) and tells the clients, which play the same lapse and jump to the hour the host reached.
/// Solo never comes here (<see cref="NetTimeSkip.InSharedWorld"/> is false): <see cref="Run"/> stays as it was.
/// </summary>
public partial class TimeSkipDirector
{
    /// <summary>Host: positions of every sleeper of the shared skip in progress (null: a solo skip).</summary>
    List<Vector3> netSleepers;
    /// <summary>Client: the lapse is the host's (no cancel, the end comes from <see cref="FinishRemote"/>).</summary>
    bool remoteRun;
    bool remoteDone, remoteWoken;
    float remoteReached;
    string remoteWakeReason;
    const float RemoteTimeout = 20f;

    /// <summary>The wakers see every sleeper of a shared skip, or the local player alone.</summary>
    bool TryFindWake(float from, float to, TimeSkipKind kind, PlayerControllerCC sleeper, out float wake, out string why)
    {
        wake = 0f;
        why = null;
        List<Vector3> sleepers = netSleepers != null ? new List<Vector3>(netSleepers) : new List<Vector3>();
        if (sleeper != null && (netSleepers == null || sleepers.Count == 0)) sleepers.Add(sleeper.transform.position);
        if (sleepers.Count == 0) return false;
        return TimeSkipWakers.FindFirst(from, to, sleepers, kind, out wake, out why);
    }

    void NetLapseBegins(float from, float to, TimeSkipKind kind, float duration)
    {
        if (netSleepers != null) NetTimeSkip.SendLapse(from, to, kind, duration, netRequestedHours);
    }

    void NetLapseEnds(TimeSkip skip, bool woken, string wakeReason)
    {
        if (netSleepers == null) return;
        netSleepers = null;
        NetTimeSkip.SendDone(skip, woken, wakeReason);
    }

    float netRequestedHours;

    /// <summary>
    /// Host: the vote passed, every player lets <paramref name="hours"/> pass (the shortest body limit of all;
    /// <paramref name="requestedHours"/> = what was asked, for the « la soif vous réveille » toast).
    /// </summary>
    internal bool StartShared(TimeSkipKind kind, float hours, float requestedHours, List<Vector3> sleepers, PassersTent tent, int berth)
    {
        if (phase != Phase.Idle || GameClock.Instance == null) return false;
        hours = Mathf.Clamp(hours, 0.25f, MaxPresetHours);
        PrepareLocalSleeper(kind, requestedHours, tent, berth);
        netSleepers = sleepers ?? new List<Vector3>();
        netRequestedHours = requestedHours;
        StartCoroutine(Run(kind, hours));
        return true;
    }

    /// <summary>Where the local player sleeps and when his body stops him (each machine for its own player).</summary>
    void PrepareLocalSleeper(TimeSkipKind kind, float requestedHours, PassersTent tent, int berth)
    {
        PlayerControllerCC pc = Player;
        currentSpot = kind == TimeSkipKind.Sleep && pc != null ? RestSpot.Evaluate(pc.transform.position, pc.gameObject, tent, berth) : default(RestSpotInfo);
        stopReason = null;
        string refusal, stop;
        float safe = AllowedHours(kind, requestedHours, currentSpot.quality, out refusal, out stop);
        if (safe < requestedHours - 0.01f) stopReason = stop;
        CurrentSleepQuality = kind == TimeSkipKind.Sleep ? currentSpot.quality : SleepQuality.None;
        if (kind == TimeSkipKind.Sleep && pc != null) RestSpot.BeforeSleep(currentSpot, pc.transform);
    }

    /// <summary>Client: the host's lapse starts; it is played here the same way, the end comes with <see cref="FinishRemote"/>.</summary>
    internal void StartRemote(float from, float to, TimeSkipKind kind, float duration, float requestedHours, PassersTent tent, int berth)
    {
        if (phase != Phase.Idle || GameClock.Instance == null) return; // busy: FinishRemote jumps without a lapse
        PrepareLocalSleeper(kind, requestedHours, tent, berth);
        remoteDone = false;
        remoteRun = true;
        StartCoroutine(RunRemote(from, Mathf.Max(from, to), kind, Mathf.Max(0.5f, duration)));
    }

    /// <summary>Client: the host reached <paramref name="reached"/>. Without a lapse running here, jumps at once.</summary>
    internal void FinishRemote(float from, float reached, TimeSkipKind kind, bool woken, string wakeReason)
    {
        if (remoteRun)
        {
            remoteReached = reached;
            remoteWoken = woken;
            remoteWakeReason = wakeReason;
            remoteDone = true;
            return;
        }
        GameClock clock = GameClock.Instance;
        if (clock == null || phase != Phase.Idle) return;
        float start = clock.TotalMinutes;
        if (reached <= start + 0.5f) return;
        phase = Phase.Commit;
        clock.BeginSkip();
        clock.EndSkip(reached);
        TimeSkip skip = CatchUp(start, clock.TotalMinutes, kind);
        phase = Phase.Idle;
        if (Completed != null) Completed(skip);
    }

    IEnumerator RunRemote(float from, float to, TimeSkipKind kind, float duration)
    {
        GameClock clock = GameClock.Instance;
        phase = Phase.Lapse;
        currentKind = kind;
        cancelRequested = false;
        lapseProgress = 0f;
        float audioBefore = AudioListener.volume;
        float start = clock.TotalMinutes; // this machine's hour before the jump (its systems catch up from there)

        clock.BeginSkip();
        panel.ShowLapse(kind);
        AudioListener.volume = audioBefore * lapseAudioVolume;
        GamePause.SetTimeScaleOverride(this, 1f, "time skip");

        float t = 0f;
        while (!remoteDone && t < duration + RemoteTimeout)
        {
            t += Time.unscaledDeltaTime;
            lapseProgress = Mathf.Clamp01(t / duration);
            float k = lapseProgress * lapseProgress * (3f - 2f * lapseProgress); // ease in-out, as the host
            clock.SetVisualMinutes(Mathf.Lerp(from, to, k));
            yield return null;
        }
        bool woken = remoteDone && remoteWoken;
        float reached = remoteDone ? remoteReached : clock.TotalMinutes;

        phase = Phase.Commit;
        SetPlayerControls(false);
        if (ScreenFader.Instance != null) yield return ScreenFader.Instance.FadeOut(fadeSeconds);

        clock.EndSkip(reached);
        TimeSkip skip = CatchUp(start, clock.TotalMinutes, kind);

        panel.HideLapse();
        GamePause.ClearTimeScaleOverride(this);
        AudioListener.volume = audioBefore;
        if (woken) WakeJolt();
        if (ScreenFader.Instance != null) yield return ScreenFader.Instance.FadeIn(woken ? fadeSeconds * 0.35f : fadeSeconds);
        SetPlayerControls(true);

        phase = Phase.Idle;
        remoteRun = false;
        CurrentSleepQuality = SleepQuality.None;
        if (kind == TimeSkipKind.Sleep) RestSpot.AfterSleep(currentSpot, skip.Hours, Player != null ? Player.transform : null);
        if (woken) WakeToast(skip, remoteWakeReason);
        else Toast(skip, false, skip.Hours < (to - from) / 60f - 0.05f ? null : stopReason);
        if (Completed != null) Completed(skip);
    }
}
