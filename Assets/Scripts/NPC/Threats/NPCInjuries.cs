using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>A villager bitten in a night raid (SPEC_menace_hameaux §3.3): rests until <see cref="untilMinute"/>.</summary>
[Serializable]
public class NPCInjury
{
    public string npcName;
    public string zoneId;
    public CreatureSpeciesId cause;
    public float fromMinute;
    public float untilMinute;
    /// <summary>The player dressed the wound (one bandage per wound).</summary>
    public bool bandaged;
}

/// <summary>
/// The wounded villagers, by NPC name (ADR 0001: an NPC is never killed, a bite costs it a day of rest).
/// Read by <see cref="NPCNeeds.IsWounded"/> (slower, home all day, no hunt, mood « blessé », the chat
/// prompt). The player may dress a wound with a bandage from the dialogue (« Soigner »): the rest left is
/// halved and <see cref="RaidEvents.NPCHealedByPlayer"/> is published (reputation).
/// Game time only (<see cref="NPCDayLogs.Now"/>): a time skip heals by itself.
/// </summary>
public static class NPCInjuries
{
    static readonly Dictionary<string, NPCInjury> byName = new Dictionary<string, NPCInjury>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    public static void Clear() => byName.Clear();

    static float Now => NPCDayLogs.Now;

    public static int Count { get { Prune(); return byName.Count; } }

    public static IEnumerable<NPCInjury> All { get { Prune(); return byName.Values; } }

    /// <summary>The wound of <paramref name="npcName"/>, or null if it is fit.</summary>
    public static NPCInjury Get(string npcName)
    {
        if (string.IsNullOrEmpty(npcName) || byName.Count == 0) return null;
        if (!byName.TryGetValue(npcName, out NPCInjury i)) return null;
        if (Now >= i.untilMinute) { byName.Remove(npcName); return null; }
        return i;
    }

    public static bool IsInjured(string npcName) => Get(npcName) != null;

    /// <summary>Same, from the NPC object (cheap while nobody is hurt).</summary>
    public static bool IsInjured(GameObject npcObject)
    {
        if (byName.Count == 0 || npcObject == null) return false;
        return IsInjured(NameOf(npcObject));
    }

    public static string NameOf(GameObject npcObject)
    {
        NPC npc = npcObject != null ? npcObject.GetComponent<NPC>() : null;
        return npc != null && !string.IsNullOrEmpty(npc.npcName) ? npc.npcName : npcObject != null ? npcObject.name : null;
    }

    /// <summary>Wounds <paramref name="npcName"/> for <see cref="HamletThreatConfig.InjuryHours"/>; false if already hurt.</summary>
    public static bool Injure(string npcName, string zoneId, CreatureSpeciesId cause, float atMinute)
    {
        if (string.IsNullOrEmpty(npcName) || IsInjured(npcName)) return false;
        byName[npcName] = new NPCInjury
        {
            npcName = npcName, zoneId = zoneId, cause = cause,
            fromMinute = atMinute, untilMinute = atMinute + HamletThreatConfig.InjuryHours * 60f
        };
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[Threat] {npcName} blessé ({cause}), repos jusqu'à la minute {atMinute + HamletThreatConfig.InjuryHours * 60f:F0}");
        return true;
    }

    /// <summary>Ends a wound now (console).</summary>
    public static bool Heal(string npcName) => !string.IsNullOrEmpty(npcName) && byName.Remove(npcName);

    // ───────────────────────── The player's bandage ─────────────────────────

    public static int PlayerBandages
    {
        get
        {
            PlayerInventory inv = PlayerInventory.Instance;
            return inv != null ? inv.GetItemQuantity(ConsumableCatalog.Bandage, "") : 0;
        }
    }

    /// <summary>Wounded and not dressed yet: the dialogue offers « Soigner ».</summary>
    public static bool NeedsBandage(string npcName)
    {
        NPCInjury i = Get(npcName);
        return i != null && !i.bandaged;
    }

    /// <summary>
    /// The player dresses the wound of <paramref name="npcName"/>: one bandage used, the rest left
    /// halved, a line in the NPC's day, the event for the reputation. False (and a toast) if impossible.
    /// </summary>
    public static bool BandageByPlayer(string npcName)
    {
        NPCInjury i = Get(npcName);
        string who = TextFormatter.FormatName(npcName);
        if (i == null || i.bandaged) return false;
        PlayerInventory inv = PlayerInventory.Instance;
        if (inv == null || !inv.RemoveItem(ConsumableCatalog.Bandage, 1, ""))
        {
            Toast($"Il vous faut un bandage pour soigner {who}.", NotificationType.Warning);
            return false;
        }
        float now = Now;
        i.untilMinute = now + Mathf.Max(0f, i.untilMinute - now) * HamletThreatConfig.BandageHealFactor;
        i.bandaged = true;
        HamletThreats.LogDay(npcName, "wound:bandage", "a été pansé par le voyageur après la morsure de la nuit", true);
        Toast($"Vous pansez la blessure de {who}. Il se remettra plus vite.", NotificationType.Success);
        RaidEvents.RaiseHealed(i.zoneId, npcName);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[Threat] {npcName} pansé par le joueur : repos jusqu'à la minute {i.untilMinute:F0}");
        return true;
    }

    static void Toast(string text, NotificationType type)
    {
        if (NotificationManager.Instance != null) NotificationManager.Instance.ShowNotification(text, type);
    }

    // ───────────────────────── Prompt ─────────────────────────

    /// <summary>French clause for the chat prompt (« vous avez été mordu par un raptor... »), or null.</summary>
    public static string DescribeForPrompt(string npcName)
    {
        NPCInjury i = Get(npcName);
        if (i == null) return null;
        float hoursLeft = Mathf.Max(1f, (i.untilMinute - Now) / 60f);
        string by = i.cause == CreatureSpeciesId.Bear ? "un ours" : "un raptor";
        string text = $"vous avez été mordu par {by} lors d'un raid sur les réserves du hameau, vous boitez et vous vous reposez (encore {Mathf.RoundToInt(hoursLeft)} h environ)";
        if (i.bandaged) text += " ; le voyageur a pansé votre blessure, vous lui en êtes reconnaissant";
        return text;
    }

    // ───────────────────────── Save ─────────────────────────

    public static List<NPCInjury> Capture()
    {
        Prune();
        return new List<NPCInjury>(byName.Values);
    }

    public static void Restore(List<NPCInjury> list)
    {
        byName.Clear();
        if (list == null) return;
        foreach (NPCInjury i in list)
            if (i != null && !string.IsNullOrEmpty(i.npcName)) byName[i.npcName] = i;
    }

    static readonly List<string> expired = new List<string>();

    static void Prune()
    {
        if (byName.Count == 0) return;
        float now = Now;
        expired.Clear();
        foreach (KeyValuePair<string, NPCInjury> kv in byName) if (now >= kv.Value.untilMinute) expired.Add(kv.Key);
        foreach (string k in expired) byName.Remove(k);
    }
}
