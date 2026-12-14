using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>
/// Souvenirs des PNJ lies aux creatures : ce qu'ils ont vecu (fuite,
/// poursuite, morsure ratee) ou vu arriver au joueur. Cle = nom du PNJ, comme
/// la memoire de conversation d'<see cref="AIDialogueManager"/>.
///
/// Un incident = un souvenir : un incident de la meme espece, sur le meme
/// sujet, dans la minute qui suit est fusionne (gravite max, horodatage mis
/// a jour). Les souvenirs nouveaux depuis la derniere conversation sont
/// injectes dans le contexte du PNJ (appel de chat uniquement) ; une fois
/// racontes, ils vivent dans l'historique de conversation (lui-meme sauve).
/// Le magasin lui-meme ne vit que le temps de la session.
/// </summary>
public static class NPCCreatureMemory
{
    const int MaxEntriesPerNpc = 5;
    const int MaxEntriesInPrompt = 3;
    const float MergeWindowSeconds = 60f;

    class Entry
    {
        public CreatureSpeciesId species;
        public bool aboutPlayer;      // temoin d'un incident du joueur (sinon vecu par le PNJ)
        public CreatureIncidentKind kind;
        public string location;       // « dans le secteur « Temple » »
        public float realTime;        // Time.time : fusion des incidents repetes
        public float gameMinutes;     // horloge du jeu : « il y a X minutes »
        public int stamp;             // ordre d'enregistrement / de mise a jour
    }

    static readonly Dictionary<string, List<Entry>> byNpc = new Dictionary<string, List<Entry>>();

    /// <summary>
    /// (NPC name, species, about the player, kind, location) after each new or worsened memory: the
    /// seam of the fact exchange (NPCFactSeeder). Not cleared by <see cref="Clear"/> (listeners stay).
    /// </summary>
    public static event System.Action<string, CreatureSpeciesId, bool, CreatureIncidentKind, string> Recorded;
    static readonly Dictionary<string, int> lastToldStamp = new Dictionary<string, int>();
    static int stampCounter;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    public static void Clear()
    {
        byNpc.Clear();
        lastToldStamp.Clear();
        stampCounter = 0;
    }

    static float NowGameMinutes =>
        GameClock.Instance != null ? GameClock.Instance.TotalMinutes : Time.time / 60f;

    public static void Record(string npcName, CreatureSpeciesId species, bool aboutPlayer,
                              CreatureIncidentKind kind, string location)
    {
        if (string.IsNullOrWhiteSpace(npcName)) return;
        if (!byNpc.TryGetValue(npcName, out var entries))
        {
            entries = new List<Entry>();
            byNpc[npcName] = entries;
        }

        Entry entry = null;
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            Entry e = entries[i];
            if (e.species == species && e.aboutPlayer == aboutPlayer
                && Time.time - e.realTime <= MergeWindowSeconds)
            {
                entry = e;
                break;
            }
        }

        if (entry == null)
        {
            entry = new Entry { species = species, aboutPlayer = aboutPlayer, kind = kind, location = location };
            entries.Add(entry);
            if (entries.Count > MaxEntriesPerNpc) entries.RemoveAt(0);
        }
        else
        {
            if (kind <= entry.kind && !string.IsNullOrEmpty(entry.location))
            {
                // Rien de neuf (meme incident, pas plus grave) : on prolonge juste la fenetre.
                entry.realTime = Time.time;
                return;
            }
            if (kind > entry.kind) entry.kind = kind;
            if (!string.IsNullOrEmpty(location)) entry.location = location;
        }

        entry.realTime = Time.time;
        entry.gameMinutes = NowGameMinutes;
        entry.stamp = ++stampCounter;

        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Creature))
            Debug.Log($"[Creature] Souvenir de {npcName} : {Describe(entry)}");
        Recorded?.Invoke(npcName, species, aboutPlayer, entry.kind, entry.location);
    }

    /// <summary>Species this NPC met or saw this session (fauna knowledge of the prompt).</summary>
    public static List<CreatureSpeciesId> SpeciesSeenBy(string npcName)
    {
        var seen = new List<CreatureSpeciesId>();
        if (string.IsNullOrEmpty(npcName) || !byNpc.TryGetValue(npcName, out var entries)) return seen;
        foreach (Entry e in entries)
            if (!seen.Contains(e.species)) seen.Add(e.species);
        return seen;
    }

    /// <summary>Le PNJ a-t-il des souvenirs pas encore racontes a l'IA ?</summary>
    public static bool HasFreshFor(string npcName)
    {
        if (string.IsNullOrEmpty(npcName) || !byNpc.TryGetValue(npcName, out var entries)) return false;
        int told = lastToldStamp.TryGetValue(npcName, out var s) ? s : 0;
        for (int i = 0; i < entries.Count; i++)
            if (entries[i].stamp > told) return true;
        return false;
    }

    /// <summary>
    /// Bloc de prompt (francais) des souvenirs recents pas encore racontes,
    /// puis les marque comme racontes. Null s'il n'y en a pas.
    /// </summary>
    public static string ConsumeFreshPromptBlock(string npcName)
    {
        string block = PeekFreshPromptBlock(npcName);
        if (block != null) lastToldStamp[npcName] = stampCounter;
        return block;
    }

    /// <summary>Comme <see cref="ConsumeFreshPromptBlock"/> sans marquer (debug / tests).</summary>
    public static string PeekFreshPromptBlock(string npcName)
    {
        if (!HasFreshFor(npcName)) return null;
        var entries = byNpc[npcName];
        float now = NowGameMinutes;

        var sb = new StringBuilder();
        sb.AppendLine("SOUVENIRS RÉCENTS (vécus par vous, avec le moment où c'est arrivé) :");
        int start = Mathf.Max(0, entries.Count - MaxEntriesInPrompt);
        for (int i = entries.Count - 1; i >= start; i--)
            sb.Append("- ").Append(FormatAgo(now - entries[i].gameMinutes)).Append(", ")
              .Append(entries[i].location).Append(" : ").Append(Describe(entries[i])).AppendLine(".");
        sb.Append("Réagissez-y naturellement selon votre caractère (encore secoué si c'est tout frais, " +
                  "ou en le racontant), sans en faire tout votre discours.");
        return sb.ToString();
    }

    static string Describe(Entry e)
    {
        string creature = CreatureSpecies.WithArticle(e.species);
        if (e.aboutPlayer)
        {
            return e.kind == CreatureIncidentKind.Bitten
                ? $"vous avez vu le voyageur (celui qui vous parle) se faire croquer par {creature} — vous le croyiez perdu, le revoir entier vous étonne"
                : $"vous avez vu {creature} prendre en chasse le voyageur (celui qui vous parle)";
        }
        switch (e.kind)
        {
            case CreatureIncidentKind.Bitten:
                return $"{creature} a failli vous croquer, ses mâchoires ont claqué tout près ; vous en avez réchappé de justesse";
            case CreatureIncidentKind.Chased:
                return $"{creature} vous a pris en chasse ; vous avez couru pour sauver votre peau";
            default:
                return $"vous avez aperçu {creature} et avez dû fuir";
        }
    }

    static string FormatAgo(float minutes)
    {
        if (minutes < 2f) return "à l'instant";
        if (minutes < 60f) return $"il y a {Mathf.FloorToInt(minutes)} minutes";
        int hours = Mathf.FloorToInt(minutes / 60f);
        return hours <= 1 ? "il y a une heure" : $"il y a {hours} heures";
    }
}
