using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>What an NPC lived, saved with it (Lot 3): day log, news, acquaintances.</summary>
[Serializable]
public class NPCLifeSaveData
{
    /// <summary>False in older saves (JsonUtility then gives an empty object).</summary>
    public bool hasData;
    public NPCDayLog dayLog;
    public List<NPCFact> facts = new List<NPCFact>();
    public List<string> acquaintances = new List<string>();
}

/// <summary>Capture / restore of <see cref="NPCLifeSaveData"/> (called by SaveGameManager for each NPC).</summary>
public static class NPCLifeSave
{
    public static NPCLifeSaveData Capture(GameObject npcObject)
    {
        NPC npc = npcObject != null ? npcObject.GetComponent<NPC>() : null;
        if (npc == null) return new NPCLifeSaveData();
        NPCRoutine routine = npcObject.GetComponent<NPCRoutine>();
        return new NPCLifeSaveData
        {
            hasData = true,
            dayLog = NPCDayLogs.Get(npc.npcName),
            facts = new List<NPCFact>(NPCFactBook.Of(npc.npcName)),
            acquaintances = routine != null ? routine.AcquaintanceNames() : new List<string>()
        };
    }

    /// <summary>
    /// Restores every NPC's life once they all exist (acquaintances need both ends). The previous
    /// session's logs and news are dropped first; an older save leaves the NPCs with empty ones.
    /// </summary>
    public static void RestoreAll(List<NPCSaveData> npcDataList)
    {
        NPCDayLogs.Clear();
        NPCFactBook.Clear();
        NPCFoodGift.Clear();
        if (npcDataList == null) return;
        foreach (NPCSaveData d in npcDataList)
        {
            if (d == null || string.IsNullOrEmpty(d.npcName) || d.life == null || !d.life.hasData) continue;
            if (d.life.dayLog != null) NPCDayLogs.Set(d.npcName, d.life.dayLog);
            NPCFactBook.Set(d.npcName, d.life.facts);
            NPCRoutine routine = NPCRoutine.Find(d.npcName);
            if (routine != null) routine.RestoreAcquaintances(d.life.acquaintances);
        }
    }
}
