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
    /// <summary>
    /// The last wound of each NPC, kept after it healed (<see cref="InjuredHoursIn"/>): a time skip is caught up
    /// once the clock is already at its end, when the wound may be over and pruned. Not saved (a few days at most).
    /// </summary>
    static readonly Dictionary<string, NPCInjury> lastByName = new Dictionary<string, NPCInjury>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    public static void Clear() { byName.Clear(); lastByName.Clear(); }

    /// <summary>
    /// Hours of the span [<paramref name="fromMinute"/>, <paramref name="toMinute"/>) during which <paramref name="npcName"/>
    /// was wounded and inside the daily window [<paramref name="startHour"/>, <paramref name="endHour"/>) (its work hours),
    /// even if the wound has healed since (BACKLOG: a wounded NPC no longer produces its chore during a time skip).
    /// </summary>
    public static float InjuredHoursIn(string npcName, float fromMinute, float toMinute, float startHour, float endHour)
    {
        if (string.IsNullOrEmpty(npcName) || lastByName.Count == 0) return 0f;
        if (!lastByName.TryGetValue(npcName, out NPCInjury i) || i == null) return 0f;
        float a = Mathf.Max(fromMinute, i.fromMinute), b = Mathf.Min(toMinute, i.untilMinute);
        return b > a ? HamletStoresKeeper.HoursInWindow(a, b, startHour, endHour) : 0f;
    }

    /// <summary>Same over whole minutes, for the fishing hours (mornings and evenings): the wounded part of the span, in minutes.</summary>
    public static void InjuredSpan(string npcName, float fromMinute, float toMinute, out float a, out float b)
    {
        a = b = 0f;
        if (string.IsNullOrEmpty(npcName) || !lastByName.TryGetValue(npcName, out NPCInjury i) || i == null) return;
        a = Mathf.Max(fromMinute, i.fromMinute);
        b = Mathf.Min(toMinute, i.untilMinute);
        if (b < a) b = a;
    }

    /// <summary>'f', 'm' or 'n' for the NPC named <paramref name="npcName"/> (role and description, else the first name).</summary>
    public static char GenderOf(string npcName)
    {
        if (string.IsNullOrEmpty(npcName)) return 'n';
        foreach (NPCRoutine r in NPCRoutine.Active)
        {
            if (r == null || r.NpcName != npcName) continue;
            NPC npc = r.GetComponent<NPC>();
            if (npc == null) break;
            char g = NPCNames.GuessGender((npc.npcRole ?? "") + " " + (npc.npcDescription ?? ""));
            if (g != 'n') return g;
            break;
        }
        return NPCNames.GenderOfFirstName(npcName);
    }

    /// <summary>« mordu » / « mordue » after the NPC's gender (masculine when unknown is avoided by the callers).</summary>
    public static string Agreed(char gender, string masculine) => gender == 'f' ? masculine + "e" : masculine;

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
        var wound = new NPCInjury
        {
            npcName = npcName, zoneId = zoneId, cause = cause,
            fromMinute = atMinute, untilMinute = atMinute + HamletThreatConfig.InjuryHours * 60f
        };
        byName[npcName] = wound;
        lastByName[npcName] = wound;
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[Threat] {npcName} blessé ({cause}), repos jusqu'à la minute {atMinute + HamletThreatConfig.InjuryHours * 60f:F0}");
        return true;
    }

    /// <summary>Ends a wound now (console).</summary>
    public static bool Heal(string npcName)
    {
        if (string.IsNullOrEmpty(npcName)) return false;
        if (lastByName.TryGetValue(npcName, out NPCInjury i) && i != null && i.untilMinute > Now) i.untilMinute = Now;
        return byName.Remove(npcName);
    }

    // ───────────────────────── The player's bandage ─────────────────────────

    public static int PlayerBandages
    {
        get
        {
            PlayerInventory inv = PlayerRegistry.LocalInventory;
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
    public static bool BandageByPlayer(string npcName) => TryBandage(PlayerRegistry.LocalIdentity, npcName);   // the dialogue of this machine

    /// <summary>
    /// World request (ADR 0003, <see cref="RequestFeedback"/>): the player <paramref name="healer"/> dresses the wound of
    /// <paramref name="npcName"/>. World: the wound (shorter, bandaged), the NPC's day, the reputation event.
    /// Character: one bandage out of the healer's bag. The toasts go to the healer.
    /// </summary>
    public static bool TryBandage(PlayerIdentity healer, string npcName)
    {
        NPCInjury i = Get(npcName);
        string who = TextFormatter.FormatName(npcName);
        if (i == null || i.bandaged) return false;
        PlayerInventory inv = healer != null ? healer.Inventory : null;
        if (inv == null || !inv.RemoveItem(ConsumableCatalog.Bandage, 1, ""))
        {
            RequestFeedback.Warning(healer, $"Il vous faut un bandage pour soigner {who}.");
            return false;
        }
        if (WorldRequests.Routes(healer)) return SendBandage(npcName, inv);   // network client: the bandage is set aside
        BandageWorld(healer, i, npcName);
        return true;
    }

    /// <summary>
    /// World half of the bandage (solo, host; a client's request « npc.bandage » on the host): the wound shorter and
    /// dressed, the NPC's day, the reputation event. The toast goes to <paramref name="healer"/> (a client's: in the reply).
    /// </summary>
    static void BandageWorld(PlayerIdentity healer, NPCInjury i, string npcName)
    {
        string who = TextFormatter.FormatName(npcName);
        float now = Now;
        i.untilMinute = now + Mathf.Max(0f, i.untilMinute - now) * HamletThreatConfig.BandageHealFactor;
        i.bandaged = true;
        HamletThreats.LogDay(npcName, "wound:bandage", "a reçu un pansement du voyageur après la morsure de la nuit", true);
        char g = GenderOf(npcName);
        string soon = g == 'f' ? "Elle se remettra plus vite." : g == 'm' ? "Il se remettra plus vite." : "La plaie guérira plus vite.";
        RequestFeedback.Success(healer, $"Vous pansez la blessure de {who}. {soon}");
        RaidEvents.RaiseHealed(i.zoneId, npcName);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[Threat] {npcName} pansé par le joueur : repos jusqu'à la minute {i.untilMinute:F0}");
    }

    // ───────────────────────── Network (lot mp_requetes_1) ─────────────────────────

    public const string BandageKind = "npc.bandage";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Register() => WorldRequests.Register(BandageKind, HostBandage);

    /// <summary>Network client: the bandage left the bag; the host dresses the wound, or it comes back.</summary>
    static bool SendBandage(string npcName, PlayerInventory inv)
    {
        WorldRequests.Send(BandageKind, new RequestArgs().S(npcName), reply =>
        {
            if (!reply.Ok && inv != null) inv.AddItem(ConsumableCatalog.Bandage, 1, "");
            WorldRequests.Show(reply);
        });
        return true;
    }

    /// <summary>Host: args (NPC name; a bandage was taken from the client's bag).</summary>
    static void HostBandage(RequestActor actor, RequestArgs args, RequestReply reply)
    {
        string npcName = args.Str(0);
        NPC npc = WorldRequests.FindNpc(npcName);
        if (npc == null || !actor.Within(npc.transform.position, WorldRequests.NpcReach))
        { reply.Refuse("Vous êtes trop loin pour le soigner."); return; }
        NPCInjury i = Get(npcName);
        if (i == null || i.bandaged)
        { reply.Refuse($"{TextFormatter.FormatName(npcName)} n'a plus besoin de soins.", NotificationType.Info); return; }
        BandageWorld(null, i, npcName);   // its toast is captured into the reply
        reply.Done();
    }

    // ───────────────────────── Prompt ─────────────────────────

    /// <summary>French clause for the chat prompt (« vous avez été mordu par un raptor... »), or null.</summary>
    public static string DescribeForPrompt(string npcName)
    {
        NPCInjury i = Get(npcName);
        if (i == null) return null;
        float hoursLeft = Mathf.Max(1f, (i.untilMinute - Now) / 60f);
        string by = i.cause == CreatureSpeciesId.Bear ? "un ours" : "un raptor";
        string text = $"vous avez été {Agreed(GenderOf(npcName), "mordu")} par {by} lors d'un raid sur les réserves du hameau, vous boitez et vous vous reposez (encore {Mathf.RoundToInt(hoursLeft)} h environ)";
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
        lastByName.Clear();
        if (list == null) return;
        foreach (NPCInjury i in list)
            if (i != null && !string.IsNullOrEmpty(i.npcName)) { byName[i.npcName] = i; lastByName[i.npcName] = i; }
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
