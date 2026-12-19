/// <summary>
/// Mission lines of the dialogue history (F7 BUG-20261218-105359): when a mission is proposed, accepted,
/// declined or handed in during a talk, a tagged line goes into the NPC's <see cref="ConversationHistory"/>
/// (saved with it), and the « Historique » panel draws it as « MISSION PROPOSÉE : ... » in the quest colour.
/// The history is display-only (the AI reads its own memory), so the tag never reaches a prompt.
/// Older saves have no tagged line: nothing changes for them.
/// </summary>
public static class DialogueHistoryMarks
{
    /// <summary>Start of a tagged line in the stored history (never shown as is).</summary>
    const string Tag = "◆MISSION◆";

    public const string Proposed = "Mission proposée";
    public const string Accepted = "Mission acceptée";
    public const string Declined = "Mission refusée";
    public const string HandedIn = "Mission rendue";

    /// <summary>The stored line for <paramref name="label"/> (« Mission proposée ») and its <paramref name="text"/>.</summary>
    public static string Make(string label, string text) =>
        Tag + label + (string.IsNullOrEmpty(text) ? "" : " : " + text.Trim());

    /// <summary>
    /// A mission line was logged: NPC name and label (<see cref="Proposed"/>, <see cref="Accepted"/>...). The NPC who
    /// hailed the player about a need (<see cref="NPCErrandBoard"/>) drops its « ! » on it.
    /// </summary>
    public static event System.Action<string, string> Logged;

    [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => Logged = null;

    /// <summary>Adds the line to <paramref name="npcName"/>'s history (no-op without a dialogue manager).</summary>
    public static void Log(string npcName, string label, string text)
    {
        if (string.IsNullOrEmpty(npcName)) return;
        Logged?.Invoke(npcName, label);
        if (AIDialogueManager.Instance == null) return;
        AIDialogueManager.Instance.SaveMessageToHistory(npcName, Make(label, text), false);
    }

    /// <summary>True for a tagged line: <paramref name="rich"/> is the line to show (« MISSION PROPOSÉE : ... », quest colour).</summary>
    public static bool TryFormat(string stored, out string rich)
    {
        rich = null;
        if (string.IsNullOrEmpty(stored) || !stored.StartsWith(Tag, System.StringComparison.Ordinal)) return false;
        string body = stored.Substring(Tag.Length);
        int colon = body.IndexOf(" : ", System.StringComparison.Ordinal);
        string label = colon >= 0 ? body.Substring(0, colon) : body;
        string text = colon >= 0 ? body.Substring(colon + 3) : "";
        string hex = UIThemeApplier.Hex(UITheme.Current.accentQuest);
        // Same look as the dialogue's « MISSION PROPOSÉE » header (no special glyph: the theme font may lack it).
        rich = $"<color=#{hex}><b>{label.ToUpperInvariant()}</b>{(text.Length > 0 ? " : " + text : "")}</color>";
        return true;
    }
}
