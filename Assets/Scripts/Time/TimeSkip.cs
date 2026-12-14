using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Why the time jumped (Wait / Sleep from the H panel, Debug from the console).</summary>
public enum TimeSkipKind { Wait, Sleep, Debug }

/// <summary>
/// One time skip, in <see cref="GameClock.TotalMinutes"/>. Built by
/// <see cref="TimeSkipDirector"/> at the commit and handed to every
/// <see cref="ITimeSkipListener"/> (SPEC_survie §1.1).
/// </summary>
public struct TimeSkip
{
    public readonly float FromMinutes;
    public readonly float ToMinutes;
    public readonly TimeSkipKind Kind;

    public TimeSkip(float fromMinutes, float toMinutes, TimeSkipKind kind)
    {
        FromMinutes = fromMinutes;
        ToMinutes = Mathf.Max(fromMinutes, toMinutes);
        Kind = kind;
    }

    public float Minutes { get { return ToMinutes - FromMinutes; } }
    public float Hours { get { return Minutes / 60f; } }
    public float Days { get { return Minutes / 1440f; } }
}

/// <summary>
/// A system that catches up a time skip in one block (no frame-by-frame
/// simulation of the skipped hours). Called once per skip, after the clock
/// jumped and the daylight was refreshed, by increasing <see cref="SkipOrder"/>:
/// 100 ecosystem, 190 travelling merchants, 200 NPC routines, 300 player (P2),
/// 400 visuals.
/// </summary>
public interface ITimeSkipListener
{
    int SkipOrder { get; }
    void OnTimeSkipped(TimeSkip skip);
}

/// <summary>
/// Registry of the <see cref="ITimeSkipListener"/>s (register in OnEnable,
/// unregister in OnDisable). <see cref="Publish"/> calls them in order; one
/// failing listener does not stop the others.
/// </summary>
public static class TimeSkipBus
{
    static readonly List<ITimeSkipListener> listeners = new List<ITimeSkipListener>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { listeners.Clear(); }

    public static void Register(ITimeSkipListener listener)
    {
        if (listener != null && !listeners.Contains(listener)) listeners.Add(listener);
    }

    public static void Unregister(ITimeSkipListener listener)
    {
        listeners.Remove(listener);
    }

    public static int Count { get { return listeners.Count; } }

    public static void Publish(TimeSkip skip)
    {
        // Snapshot: a listener may enable / disable objects while catching up.
        var ordered = new List<ITimeSkipListener>(listeners);
        ordered.Sort((a, b) => a.SkipOrder.CompareTo(b.SkipOrder));
        for (int i = 0; i < ordered.Count; i++)
        {
            ITimeSkipListener l = ordered[i];
            if (l is UnityEngine.Object && (UnityEngine.Object)l == null) continue; // destroyed meanwhile
            try
            {
                l.OnTimeSkipped(skip);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }
    }
}
