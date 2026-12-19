using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A system that can wake a sleeper (or stop a wait) before the end of a time skip: a raid on the hamlet where
/// he sleeps (<see cref="HamletThreats"/>), tomorrow maybe a storm or a visitor. Asked once at the start of the
/// skip by <see cref="TimeSkipDirector"/>, which then stops the time-lapse at the earliest wake: the hours
/// after it are not spent (F7 « un raid doit réveiller les PNJ et le joueur »).
/// </summary>
public interface ITimeSkipWaker
{
    /// <summary>
    /// The first game minute in (<paramref name="fromMinutes"/>, <paramref name="toMinutes"/>] at which something
    /// wakes one of the <paramref name="sleepers"/> (positions of the players letting time pass: multi-ready), and
    /// the French reason for the toast (« des bêtes rôdent autour du hameau ! »). False: nothing wakes them.
    /// </summary>
    bool FindWake(float fromMinutes, float toMinutes, IReadOnlyList<Vector3> sleepers, TimeSkipKind kind,
                  out float wakeMinute, out string reason);
}

/// <summary>Registry of the <see cref="ITimeSkipWaker"/>s; <see cref="FindFirst"/> asks them all, the earliest wins.</summary>
public static class TimeSkipWakers
{
    static readonly List<ITimeSkipWaker> wakers = new List<ITimeSkipWaker>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { wakers.Clear(); }

    public static void Register(ITimeSkipWaker waker)
    {
        if (waker != null && !wakers.Contains(waker)) wakers.Add(waker);
    }

    public static void Unregister(ITimeSkipWaker waker) { wakers.Remove(waker); }

    /// <summary>
    /// The earliest wake among all the wakers (every one is asked: some prepare the skip, e.g. the night raids
    /// are drawn ahead). False if nothing wakes the sleepers before <paramref name="toMinutes"/>.
    /// </summary>
    public static bool FindFirst(float fromMinutes, float toMinutes, IReadOnlyList<Vector3> sleepers, TimeSkipKind kind,
                                 out float wakeMinute, out string reason)
    {
        wakeMinute = float.MaxValue;
        reason = null;
        bool found = false;
        foreach (ITimeSkipWaker w in wakers.ToArray())
        {
            try
            {
                if (!w.FindWake(fromMinutes, toMinutes, sleepers, kind, out float m, out string why)) continue;
                m = Mathf.Clamp(m, fromMinutes, toMinutes);
                if (found && m >= wakeMinute) continue;
                found = true;
                wakeMinute = m;
                reason = why;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }
        return found;
    }
}
