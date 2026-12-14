using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>One line of an NPC's day (French, third person past: « a soupé au feu du hameau »).</summary>
[Serializable]
public class NPCDayLogEntry
{
    /// <summary>Merge key: an entry with the same key is updated in place (chore hours add up).</summary>
    public string key;
    public string text;
    /// <summary>Game minute of the last update (GameClock.TotalMinutes, monotonic).</summary>
    public float gameMinute;
    /// <summary>Worth telling first and keeping in the NPC's long memory (skipped meal, a predator watched).</summary>
    public bool notable;
    /// <summary>Chore entries: hours worked today (text rebuilt from it).</summary>
    public float hours;
}

/// <summary>
/// What an NPC did today (Lot 3 of the NPC plan): bounded to <see cref="MaxEntries"/> lines, fed by
/// <see cref="NPCDayLogFeeder"/>. A new day starts at <see cref="DayStartHour"/>: today's lines are
/// folded into a one-sentence summary of yesterday. Pure data, saved with the NPC.
/// </summary>
[Serializable]
public class NPCDayLog
{
    public const int MaxEntries = 8;
    /// <summary>The log day turns at 4 a.m. (a supper at 21 h is still « today » at midnight).</summary>
    public const float DayStartHour = 4f;

    public int day = int.MinValue;
    public List<NPCDayLogEntry> entries = new List<NPCDayLogEntry>();
    /// <summary>One French sentence on yesterday (« Hier, vous avez travaillé au potager et sauté le souper. »), or empty.</summary>
    public string yesterday = "";

    /// <summary>Log day of a game minute.</summary>
    public static int DayOf(float gameMinute) => Mathf.FloorToInt((gameMinute - DayStartHour * 60f) / 1440f);

    /// <summary>Starts a new day if <paramref name="gameMinute"/> is past the current one (keeps a summary of the last).</summary>
    public void Roll(float gameMinute)
    {
        int d = DayOf(gameMinute);
        if (d == day) return;
        yesterday = d == day + 1 ? Summarize(entries) : "";
        entries.Clear();
        day = d;
    }

    /// <summary>Adds a line, or updates the line with the same <paramref name="key"/>. Returns the entry.</summary>
    public NPCDayLogEntry Add(float gameMinute, string key, string text, bool notable)
    {
        Roll(gameMinute);
        NPCDayLogEntry e = Find(key);
        if (e == null)
        {
            if (entries.Count >= MaxEntries) DropOne();
            e = new NPCDayLogEntry { key = key };
            entries.Add(e);
        }
        e.text = text;
        e.gameMinute = gameMinute;
        e.notable |= notable;
        return e;
    }

    public NPCDayLogEntry Find(string key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        for (int i = 0; i < entries.Count; i++)
            if (entries[i].key == key) return entries[i];
        return null;
    }

    /// <summary>The oldest ordinary line goes first; notable lines last.</summary>
    void DropOne()
    {
        int victim = entries.FindIndex(e => !e.notable);
        entries.RemoveAt(victim >= 0 ? victim : 0);
    }

    /// <summary>
    /// Up to <paramref name="max"/> lines of today for the prompt: notable ones first, then the
    /// most recent. Empty if the log is of another day than <paramref name="gameMinute"/>.
    /// </summary>
    public List<string> Highlights(float gameMinute, int max)
    {
        var result = new List<string>();
        if (DayOf(gameMinute) != day) return result;
        for (int pass = 0; pass < 2 && result.Count < max; pass++)
            for (int i = entries.Count - 1; i >= 0 && result.Count < max; i--)
                if (entries[i].notable == (pass == 0)) result.Add(entries[i].text);
        return result;
    }

    /// <summary>Yesterday as seen from <paramref name="gameMinute"/> (empty when the log is older).</summary>
    public string Yesterday(float gameMinute)
    {
        int d = DayOf(gameMinute);
        if (d == day) return yesterday;
        return d == day + 1 ? Summarize(entries) : "";
    }

    /// <summary>« Hier, vous avez X et Y. » from the two most telling lines.</summary>
    static string Summarize(List<NPCDayLogEntry> lines)
    {
        var picked = new List<string>();
        for (int pass = 0; pass < 2 && picked.Count < 2; pass++)
            foreach (NPCDayLogEntry e in lines)
                if (picked.Count < 2 && e.notable == (pass == 0)) picked.Add(ToSecondPerson(e.text));
        if (picked.Count == 0) return "";
        return "Hier, vous " + string.Join(" et ", picked) + ".";
    }

    /// <summary>
    /// « a pris son repas chez lui » → « avez pris votre repas chez vous » (entries are « il » forms):
    /// the leading verb, then the possessives and « chez lui / elle ».
    /// </summary>
    public static string ToSecondPerson(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        if (text.StartsWith("a ")) text = "avez " + text.Substring(2);
        else if (text.StartsWith("est ")) text = "êtes " + text.Substring(4);
        else if (text.StartsWith("n'a ")) text = "n'avez " + text.Substring(4);
        string padded = " " + text + " ";
        foreach (string[] pair in Possessives)
            padded = padded.Replace(pair[0], pair[1]);
        return padded.Substring(1, padded.Length - 2);
    }

    static readonly string[][] Possessives =
    {
        new[] { " son ", " votre " }, new[] { " sa ", " votre " }, new[] { " ses ", " vos " },
        new[] { " chez lui", " chez vous" }, new[] { " chez elle", " chez vous" },
    };
}
