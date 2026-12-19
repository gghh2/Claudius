using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

/// <summary>
/// Deterministic checks on the missions the quest analysis proposes (architecture B2), after the token is resolved
/// (F7 BUG-20261218-115637 « c'est un peu une boucle infinie ? »: a guard proposed again, right after its hand-in,
/// the exploration of the ruins where he had seen raptors).
/// - A mission handed in to a giver is not proposed again by the same giver for a while
///   (<see cref="RepeatDelayMinutes"/>, game time; FETCH: <see cref="FetchRepeatDelayMinutes"/>): the analysis is told
///   (<see cref="AnalysisBlock"/>) and the token is dropped anyway (<see cref="Filter"/>).
/// - A dangerous beast that prowls is a hunt, not an exploration: an EXPLORE whose talk names a raptor, a bear or a
///   T-rex becomes the HUNT of that beast when the giver is a guard or a hunter and a real territory of that species is
///   within reach of his hamlet (<see cref="HuntQuestRules.Resolve"/>, the rules of the « ! » hunts); otherwise it stays
///   a plain exploration.
/// Hand-in times are kept for the session (<see cref="QuestJournal.QuestCompleted"/>); the completed quests of a loaded
/// save count from the first time they are checked (no new saved data). Character side (the player's journal).
/// </summary>
public static class QuestProposalGuard
{
    /// <summary>Game minutes before a giver may propose again a mission it was just handed (three days).</summary>
    public const float RepeatDelayMinutes = 3f * 24f * 60f;
    /// <summary>FETCH: the same things may be needed again sooner (one day).</summary>
    public const float FetchRepeatDelayMinutes = 24f * 60f;

    // Matched on the normalised talk (lower case, no accents).
    static readonly Regex RaptorWords = new Regex(@"\b(raptors?|velociraptors?)\b");
    static readonly Regex BearWords = new Regex(@"\b(ours|ourse|oursons?)\b");
    static readonly Regex TRexWords = new Regex(@"\b(t rex|trex|tyrannosaures?|tyrannosaurus)\b");

    /// <summary>Quest id → game minute of its hand-in (session).</summary>
    static readonly Dictionary<string, float> handedInAt = new Dictionary<string, float>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => handedInAt.Clear();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Hook()
    {
        QuestJournal.QuestCompleted -= OnHandedIn;
        QuestJournal.QuestCompleted += OnHandedIn;
    }

    static void OnHandedIn(JournalQuest q)
    {
        if (q != null && !string.IsNullOrEmpty(q.questId)) handedInAt[q.questId] = Now;
    }

    static float Now => GameClock.Instance != null ? GameClock.Instance.TotalMinutes : Time.time / 60f;

    // ───────────────────────── Filter ─────────────────────────

    /// <summary>
    /// The tokens worth proposing: a beast's exploration turned into its hunt when possible, the missions the giver was
    /// just handed dropped. <paramref name="chatReply"/> and <paramref name="playerMessage"/>: the last exchange.
    /// </summary>
    public static List<QuestToken> Filter(List<QuestToken> tokens, string giverName, Vector3? giverPos, string chatReply, string playerMessage)
    {
        if (tokens == null) return null;
        var kept = new List<QuestToken>(tokens.Count);
        string talk = (chatReply ?? "") + "\n" + (playerMessage ?? "");
        foreach (QuestToken t in tokens)
        {
            if (t == null) continue;
            QuestToken token = BeastWorryToHunt(t, giverName, giverPos, talk);
            JournalQuest done = RecentlyHandedIn(token, giverName);
            if (done != null)
            {
                Debug.Log($"[QuestAnalysis] Proposition écartée (rendue récemment à {giverName}) : « {token.description} » ≡ « {done.description} »");
                continue;
            }
            kept.Add(token);
        }
        return kept;
    }

    /// <summary>An EXPLORE about a dangerous beast → the HUNT of that beast (guard or hunter, real beast near), else unchanged.</summary>
    static QuestToken BeastWorryToHunt(QuestToken t, string giverName, Vector3? giverPos, string talk)
    {
        if (t.questType != QuestType.EXPLORE || !giverPos.HasValue) return t;
        if (!TryBeastIn(talk, out CreatureSpeciesId species)) return t;
        if (!NPCErrandBoard.AsksForHunts(FindNpc(giverName))) return t;
        QuestToken hunt = NewHuntToken(species, t.questId);
        if (!HuntQuestRules.Resolve(hunt, giverPos)) return t;
        Debug.Log($"[QuestAnalysis] {giverName} parle d'une bête qui rôde : EXPLORE « {t.description} » remplacée par la chasse « {hunt.description} »");
        return hunt;
    }

    static QuestToken NewHuntToken(CreatureSpeciesId species, string questId) =>
        new QuestToken(QuestType.HUNT, string.IsNullOrEmpty(questId) ? System.Guid.NewGuid().ToString().Substring(0, 8) : questId)
        {
            objectName = FaunaSpeciesRegistry.Id(species),
            zoneName = "",
            quantity = 1,
        };

    /// <summary>The first huntable beast named in <paramref name="text"/> (raptor, bear, T-rex).</summary>
    public static bool TryBeastIn(string text, out CreatureSpeciesId species)
    {
        species = CreatureSpeciesId.Unknown;
        string n = QuestTokenDetector.NormalizeForMatch(text);
        if (n.Length == 0) return false;
        if (RaptorWords.IsMatch(n)) species = CreatureSpeciesId.Velociraptor;
        else if (TRexWords.IsMatch(n)) species = CreatureSpeciesId.TRex;
        else if (BearWords.IsMatch(n)) species = CreatureSpeciesId.Bear;
        return species != CreatureSpeciesId.Unknown && HuntQuestRules.IsHuntable(species);
    }

    // ───────────────────────── Missions just handed in ─────────────────────────

    /// <summary>A mission of <paramref name="giverName"/> handed in within its delay and the same as <paramref name="token"/>, else null.</summary>
    public static JournalQuest RecentlyHandedIn(QuestToken token, string giverName)
    {
        if (token == null) return null;
        foreach (JournalQuest q in RecentHandIns(giverName))
            if (q.questType == token.questType && SameMission(q, token)) return q;
        return null;
    }

    /// <summary>Missions of <paramref name="giverName"/> handed in within their delay (newest hand-ins included).</summary>
    static List<JournalQuest> RecentHandIns(string giverName)
    {
        var result = new List<JournalQuest>();
        if (QuestJournal.Instance == null || string.IsNullOrEmpty(giverName)) return result;
        float now = Now;
        foreach (JournalQuest q in QuestJournal.Instance.allQuests)
        {
            if (q == null || q.status != QuestStatus.Completed || q.giverNPCName != giverName || string.IsNullOrEmpty(q.questId)) continue;
            // Unknown time (a loaded save) or a clock gone back (an older save loaded): counts from now.
            if (!handedInAt.TryGetValue(q.questId, out float at) || at > now) { at = now; handedInAt[q.questId] = now; }
            float delay = q.questType == QuestType.FETCH ? FetchRepeatDelayMinutes : RepeatDelayMinutes;
            if (now - at < delay) result.Add(q);
        }
        return result;
    }

    /// <summary>Same mission: same sentence (case, accents, underscores ignored); EXPLORE: the same place.</summary>
    static bool SameMission(JournalQuest q, QuestToken t)
    {
        string a = QuestTokenDetector.NormalizeForMatch(q.description);
        string b = QuestTokenDetector.NormalizeForMatch(t.description);
        if (a.Length > 0 && a == b) return true;
        if (t.questType == QuestType.EXPLORE && !string.IsNullOrEmpty(q.zoneName) && !string.IsNullOrEmpty(t.zoneName))
            return QuestTokenDetector.NormalizeForMatch(q.zoneName) == QuestTokenDetector.NormalizeForMatch(QuestZone.DisplayNameFor(t.zoneName));
        return false;
    }

    // ───────────────────────── Analysis prompt ─────────────────────────

    /// <summary>
    /// Block of the quest-analysis prompt: the missions just handed in to this NPC (not to be proposed again) and, for a
    /// guard or a hunter with a real dangerous beast near his hamlet, the hunt token that answers it. Empty if neither.
    /// </summary>
    public static string AnalysisBlock(string giverName)
    {
        var sb = new StringBuilder();
        List<JournalQuest> done = RecentHandIns(giverName);
        if (done.Count > 0)
        {
            sb.Append("\n\nMISSIONS QUE LE JOUEUR VIENT DE RENDRE À ").Append(giverName).Append(" (affaires réglées) :\n");
            foreach (JournalQuest q in done) sb.Append("- ").Append(q.description).Append('\n');
            sb.Append("- INTERDIT : ne repropose aucune de ces missions, même si le PNJ en reparle. Si c'est la seule possible : NONE.");
        }

        NPC npc = FindNpc(giverName);
        if (npc != null && NPCErrandBoard.AsksForHunts(npc))
        {
            Vector3 at = npc.transform.position;
            var lines = new List<string>();
            foreach (CreatureSpeciesId s in HuntQuestRules.Dangerous)
            {
                if (!HuntQuestRules.IsHuntable(s)) continue;
                QuestToken probe = NewHuntToken(s, null);
                if (!HuntQuestRules.Resolve(probe, at)) continue;
                lines.Add($"{HuntQuestRules.BeastPhrase(s)} → {HuntQuestRules.Token(s, probe.zoneName)}");
            }
            if (lines.Count > 0)
            {
                sb.Append("\n\nBÊTE DANGEREUSE QUI RÔDE PRÈS DU HAMEAU DE ").Append(giverName)
                  .Append(" : si le PNJ parle de cette bête (traces, menace, rôdeurs) et que le joueur accepte de s'en occuper, ")
                  .Append("la mission est la chasse, recopiée telle quelle — jamais une exploration (EXPLORE) ni une récolte (FETCH) : ")
                  .Append(string.Join(" ; ", lines)).Append('.');
            }
        }
        return sb.ToString();
    }

    static NPC FindNpc(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        NPCRoutine r = NPCRoutine.Find(name);
        if (r != null) return r.GetComponent<NPC>();
        GameObject go = QuestManagerHelper.FindExistingNPCByName(name);
        return go != null ? go.GetComponent<NPC>() : null;
    }
}
