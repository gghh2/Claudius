using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Places told by the NPCs (piste « carte qui se complète », 2026-12-18). When an NPC's reply names a place
/// (QuestZone) the player has not discovered and whose spot is still under the map fog, the spot is marked on
/// the map: the fog lifts around it and the place shows with « (d'après X) », until the player goes there.
///
/// Stored with the discoveries (PlaceDiscovery, id « recit_&lt;zone&gt; »): saved and cleared with them, on the
/// player's side (the map is his), nothing to add to the save. Fed by AIDialogueManager after each chat reply
/// (one line); the reply is only read, the dialogue is never changed. Matching is deterministic (normalised
/// display name of the zone, as a whole phrase, articles dropped), no AI call.
/// </summary>
public static class PlaceTales
{
    public const string IdPrefix = "recit_";
    const float RevealRadius = 45f;
    /// <summary>A spot this explored is already on the map: nothing to tell.</summary>
    const float AlreadySeen = 0.5f;
    /// <summary>Shortest core name matched (« Gué » alone would match too much).</summary>
    const int MinCoreLength = 5;

    static readonly Dictionary<string, string> tellers = new Dictionary<string, string>(); // zone -> NPC (session)

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => tellers.Clear();

    static readonly string[] Articles = { "le ", "la ", "les ", "l ", "du ", "des ", "de la ", "de l ", "au ", "aux " };

    /// <summary>True if an NPC told the player about this zone (and he has not discovered it yet).</summary>
    public static bool IsTold(QuestZone zone) =>
        zone != null && !zone.IsDiscovered && PlaceDiscovery.IsDiscovered(IdPrefix + zone.zoneName);

    /// <summary>Who told it this session (null after a reload: the label then says « d'après un récit »).</summary>
    public static string TellerOf(QuestZone zone) =>
        zone != null && tellers.TryGetValue(zone.zoneName, out string npc) ? npc : null;

    /// <summary>Map label of a told place.</summary>
    public static string LabelOf(QuestZone zone)
    {
        string teller = TellerOf(zone);
        return zone.DisplayName + (string.IsNullOrEmpty(teller) ? " (d'après un récit)" : $" (d'après {teller})");
    }

    /// <summary>Reads an NPC reply and marks the places it names. Returns how many were new.</summary>
    public static int NoteReply(string npcName, string reply)
    {
        if (string.IsNullOrWhiteSpace(reply)) return 0;
        string text = " " + QuestTokenDetector.NormalizeForMatch(reply) + " ";
        int added = 0;
        foreach (QuestZone zone in Object.FindObjectsByType<QuestZone>(FindObjectsSortMode.None))
        {
            if (zone == null || zone.IsDiscovered) continue;
            if (PlaceDiscovery.IsDiscovered(IdPrefix + zone.zoneName)) continue;
            Vector3 at = zone.transform.position;
            if (MapExploration.Explored(at) >= AlreadySeen) continue;
            string core = CoreName(zone.DisplayName);
            if (core.Length < MinCoreLength || !text.Contains(" " + core + " ")) continue;

            PlaceDiscovery.MarkDiscovered(IdPrefix + zone.zoneName);
            tellers[zone.zoneName] = npcName;
            MapExploration.Reveal(at, RevealRadius);
            added++;

            string who = string.IsNullOrEmpty(npcName) ? "On" : npcName;
            if (NotificationManager.Instance != null)
                NotificationManager.Instance.ShowInfo($"Carte : {who} vous a indiqué {zone.DisplayName}.");
            if (AdventureJournalUI.Instance != null)
                AdventureJournalUI.Instance.AddEntry($"{who} m'a parlé de {zone.DisplayName} : je l'ai noté sur ma carte.");
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.UI))
                Debug.Log($"[Map] Récit : {npcName} -> {zone.zoneName} (noté sur la carte)");
        }
        return added;
    }

    /// <summary>Normalised name without its leading article (« La Grande Cascade » -> « grande cascade »).</summary>
    static string CoreName(string displayName)
    {
        string n = QuestTokenDetector.NormalizeForMatch(displayName);
        foreach (string a in Articles)
            if (n.StartsWith(a)) return n.Substring(a.Length).Trim();
        return n;
    }
}
