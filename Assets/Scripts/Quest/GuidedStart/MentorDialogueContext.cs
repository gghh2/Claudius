using UnityEngine;

/// <summary>
/// Mentor role in the AI context of the guided-start mentor (SPEC_debut_de_partie §3.2, §7).
/// Added and removed by <see cref="GuidedStartDirector"/>; read by AIDialogueManager like any
/// <see cref="INPCDialogueContext"/>. Says the step and its goal, never a key or a command.
/// </summary>
public class MentorDialogueContext : MonoBehaviour, INPCDialogueContext
{
    public string BuildChatContext()
    {
        GuidedStartDirector d = GuidedStartDirector.Instance;
        return d != null ? d.BuildMentorChatBlock() : string.Empty;
    }

    public string BuildQuestAnalysisContext()
    {
        GuidedStartDirector d = GuidedStartDirector.Instance;
        if (d == null || !d.IsActive) return string.Empty;
        return "Cette personne accueille un nouvel arrivant : ses leçons sont déjà prévues par le jeu. " +
               "Elle ne propose AUCUNE autre mission pendant ce temps : réponds NONE.";
    }
}
