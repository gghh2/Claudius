using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Ring buffer of the last console warnings / errors, so a bug report can
/// include what the console said right before F7 was pressed.
/// Installed as early as possible (before the first scene loads).
/// </summary>
public static class BugReportLogBuffer
{
    const int Capacity = 20;
    const int MaxMessageLength = 400;

    // Consecutive identical messages are collapsed into one entry with a count.
    sealed class Entry { public string Key; public string Line; public int Count; }

    static readonly List<Entry> entries = new List<Entry>();
    static bool installed;

    // Domain reload may be disabled in Enter Play Mode options: reset statics.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Application.logMessageReceived -= OnLog;
        installed = false;
        entries.Clear();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    public static void Install()
    {
        if (installed) return;
        installed = true;
        Application.logMessageReceived += OnLog;
    }

    static void OnLog(string condition, string stackTrace, LogType type)
    {
        if (type == LogType.Log) return;

        string message = FirstLine(condition);
        if (message.Length > MaxMessageLength) message = message.Substring(0, MaxMessageLength) + "...";

        string key = type + ":" + message;
        if (entries.Count > 0 && entries[entries.Count - 1].Key == key)
        {
            entries[entries.Count - 1].Count++;
            return;
        }

        string line = $"[{DateTime.Now:HH:mm:ss}] {type}: {message}";
        string frame = CallerFrame(stackTrace);
        if (!string.IsNullOrEmpty(frame)) line += $"  <- {frame}";

        if (entries.Count >= Capacity) entries.RemoveAt(0);
        entries.Add(new Entry { Key = key, Line = line, Count = 1 });
    }

    static string FirstLine(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        int nl = text.IndexOf('\n');
        return (nl >= 0 ? text.Substring(0, nl) : text).Trim();
    }

    /// <summary>First stack frame that is not UnityEngine.Debug itself.</summary>
    static string CallerFrame(string stackTrace)
    {
        if (string.IsNullOrEmpty(stackTrace)) return "";
        foreach (string raw in stackTrace.Split('\n'))
        {
            string frame = raw.Trim();
            if (frame.Length == 0 || frame.StartsWith("UnityEngine.Debug", StringComparison.Ordinal)) continue;
            return frame;
        }
        return "";
    }

    /// <summary>Copy of the buffered lines, oldest first.</summary>
    public static string[] Snapshot()
    {
        var result = new string[entries.Count];
        for (int i = 0; i < entries.Count; i++)
        {
            Entry e = entries[i];
            result[i] = e.Count > 1 ? e.Line + $"  (x{e.Count})" : e.Line;
        }
        return result;
    }
}
