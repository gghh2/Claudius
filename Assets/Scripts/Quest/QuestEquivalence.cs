using System.Collections.Generic;
using System.Linq;
using System.Text;

/// <summary>
/// Deterministic "is this the same quest?" rule, shared by the quest-analysis
/// filter (AIDialogueManager: an equivalent quest is never proposed) and the
/// creation guard (QuestManager: an equivalent quest is never added).
///
/// Two quests are equivalent when they have the same type, the same targets
/// (normalized: case, accents, underscores ignored) and the same zone.
/// - OBSERVE and EXPLORE describe the state of the world: one sighting or one
///   visit fulfils every such quest at once, so the giver does not matter.
///   For OBSERVE the behaviour only differentiates two quests when both ask
///   for one (« un vélociraptor » vs « un vélociraptor qui boit » = same).
/// - Other types (FETCH, DELIVERY, TALK...) spawn per-quest objects: two
///   givers may legitimately want the same thing, so only the same giver
///   counts as a duplicate.
/// </summary>
public static class QuestEquivalence
{
    public static bool AreEquivalent(QuestToken a, string giverA, QuestToken b, string giverB)
    {
        if (a == null || b == null || a.questType != b.questType) return false;

        // TREASURE: the dig spot is drawn at random, so only the object counts —
        // whatever the giver, compared loosely (model typos, accents, plural).
        if (a.questType == QuestType.TREASURE) return SameObjectLoose(a.objectName, b.objectName);

        // HUNT: one beast (the species' territory near a hamlet) is one quest, whoever asks and from which hamlet.
        if (a.questType == QuestType.HUNT) return SameValue(a.objectName, b.objectName) && SameValue(a.targetName, b.targetName);

        if (!SameValue(a.zoneName, b.zoneName)) return false;

        switch (a.questType)
        {
            case QuestType.OBSERVE:
                return SameValue(a.objectName, b.objectName)
                    && (string.IsNullOrEmpty(a.targetName) || string.IsNullOrEmpty(b.targetName)
                        || SameValue(a.targetName, b.targetName));
            case QuestType.EXPLORE:
                return true;
            default:
                return SameValue(giverA, giverB)
                    && SameValue(a.objectName, b.objectName)
                    && SameValue(a.targetName, b.targetName);
        }
    }

    /// <summary>First active quest equivalent to <paramref name="token"/>, else null.</summary>
    public static ActiveQuest FindEquivalent(IEnumerable<ActiveQuest> activeQuests, QuestToken token, string giverNPCName)
    {
        if (activeQuests == null) return null;
        return activeQuests.FirstOrDefault(q => q != null && !q.isCompleted
            && AreEquivalent(q.questData, q.giverNPCName, token, giverNPCName));
    }

    /// <summary>
    /// Block of the quest-analysis prompt listing the player's ongoing quests,
    /// so the model does not offer one of them again. Empty if none.
    /// </summary>
    public static string BuildAnalysisPromptBlock(IEnumerable<ActiveQuest> activeQuests)
    {
        List<ActiveQuest> quests = activeQuests?.Where(q => q != null && !q.isCompleted).ToList();
        if (quests == null || quests.Count == 0) return "";

        var sb = new StringBuilder();
        sb.AppendLine();
        sb.AppendLine();
        sb.AppendLine("MISSIONS DÉJÀ EN COURS DU JOUEUR (données par n'importe quel PNJ) :");
        foreach (ActiveQuest q in quests)
            sb.AppendLine($"- {q.questData.description} (donnée par {q.giverNPCName})");
        sb.Append("- INTERDIT : ne propose JAMAIS une quête équivalente à l'une de celles-ci (même type, même cible, " +
                  "même zone) — le joueur l'a déjà. Si la seule quête possible est l'une d'elles, réponds NONE.");
        return sb.ToString();
    }

    /// <summary>
    /// Same object despite LLM noise: « relicues_mystiques:valee_des_ossements » ≈
    /// « reliques mystiques » ≈ « relique_mystique ». Ignores a « :suffix », case,
    /// accents, separators and plural endings, then allows ~1 typo per 8 letters.
    /// </summary>
    public static bool SameObjectLoose(string a, string b)
    {
        string x = LooseKey(a), y = LooseKey(b);
        if (x.Length == 0 || y.Length == 0) return false;
        if (x == y) return true;
        int allowed = System.Math.Max(1, System.Math.Min(x.Length, y.Length) / 8);
        return System.Math.Abs(x.Length - y.Length) <= allowed && EditDistance(x, y) <= allowed;
    }

    static string LooseKey(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        int colon = s.IndexOf(':');
        if (colon >= 0) s = s.Substring(0, colon);
        var words = QuestTokenDetector.NormalizeForMatch(s).Split(' ');
        for (int i = 0; i < words.Length; i++)
        {
            string w = words[i];
            if (w.Length > 3 && (w.EndsWith("s") || w.EndsWith("x"))) words[i] = w.Substring(0, w.Length - 1);
        }
        return string.Join(" ", words);
    }

    static int EditDistance(string a, string b)
    {
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) prev[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                cur[j] = System.Math.Min(System.Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }
            var t = prev; prev = cur; cur = t;
        }
        return prev[b.Length];
    }

    static bool SameValue(string a, string b)
    {
        return QuestTokenDetector.NormalizeForMatch(a) == QuestTokenDetector.NormalizeForMatch(b);
    }
}
