using System;
using UnityEngine;

/// <summary>
/// While a save is being applied, the world is rebuilt through the same calls as
/// live play (quests created, items added, places discovered...): their toasts
/// and sounds would all fire at once. Inside this scope notifications are dropped
/// and quest sounds stay silent; one summary toast (<see cref="ShowSummary"/>)
/// is shown once the restoration is over.
/// The scope ends a short moment after the last <see cref="End"/>, so what the
/// restored systems post on their first frames is silenced too.
/// </summary>
public static class RestoreScope
{
    const float TailSeconds = 1.5f;

    static int depth;
    static float quietUntil = -1f;
    static string summary;
    static NotificationType summaryType;
    static int dropped;

    /// <summary>A save is being restored: no toasts, no quest sounds.</summary>
    public static bool Active => depth > 0 || Time.unscaledTime < quietUntil;

    public static void Begin()
    {
        if (depth == 0 && !Active) dropped = 0;
        depth++;
    }

    public static void End()
    {
        if (depth == 0) return;
        depth--;
        if (depth == 0) quietUntil = Time.unscaledTime + TailSeconds;
    }

    /// <summary>
    /// The one toast of the restoration (« Partie chargée : … »): shown at once
    /// outside a restoration, otherwise when it is over.
    /// </summary>
    public static void ShowSummary(string message, NotificationType type = NotificationType.Success)
    {
        if (!Active)
        {
            if (NotificationManager.Instance != null) NotificationManager.Instance.ShowNotification(message, type);
            return;
        }
        summary = message;
        summaryType = type;
    }

    /// <summary>Called by <see cref="NotificationManager"/> for each toast it drops.</summary>
    public static void CountDropped() => dropped++;

    /// <summary>Polled by <see cref="NotificationManager"/>: the pending summary once the scope is over, else null.</summary>
    public static bool TryTakeSummary(out string message, out NotificationType type)
    {
        message = null;
        type = summaryType;
        if (Active || summary == null) return false;
        message = summary;
        summary = null;
        if (dropped > 0 && GlobalDebugManager.IsDebugEnabled(DebugSystem.UI))
            Debug.Log($"[SaveGame] {dropped} notification(s) silenced during the restoration.");
        dropped = 0;
        return true;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetOnPlay()
    {
        depth = 0;
        quietUntil = -1f;
        summary = null;
        dropped = 0;
    }
}
