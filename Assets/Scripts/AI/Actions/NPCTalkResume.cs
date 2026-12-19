using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// « Suivez-moi » then the talk picks up (F7 BUG-20261218-115303, user decision of 2026-12-18): once the NPC is seated
/// where it led the traveller (<see cref="NPCRoutine.StartHostWalk"/>), its next conversation opens on a resume welcome
/// (<see cref="WelcomePrompt"/>) instead of a greeting or « Oui ? »: it says at last what it had to say.
/// Asked by <see cref="NPCRoutine"/> on arrival, used once by <see cref="AIDialogueManager"/> when it builds that
/// conversation (reopened by itself or opened with E). Lapses after <see cref="LifeSeconds"/> (real time). Not saved:
/// the pending note of the arrival (saved) still tells the NPC after a reload.
/// </summary>
public static class NPCTalkResume
{
    /// <summary>The resume welcome is not used for a talk later than this after the arrival (s, real time).</summary>
    public const float LifeSeconds = 600f;

    /// <summary>The user message of the resume welcome (the NPC speaks first).</summary>
    public const string WelcomePrompt =
        "Le voyageur vient de vous rejoindre là où vous l'aviez invité à vous suivre pour parler : vous êtes assis ensemble. " +
        "Ne le saluez PAS et ne répondez pas « Oui ? » : reprenez la conversation là où elle s'était arrêtée (vos dernières " +
        "répliques) et dites-lui enfin, en deux ou trois phrases, ce que vous vouliez lui dire ou lui demander. " +
        "Ne lui proposez ni de s'asseoir, ni de vous suivre, ni d'aller ailleurs.";

    static readonly Dictionary<string, float> requests = new Dictionary<string, float>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => requests.Clear();

    /// <summary>The NPC is seated where it led the traveller: its next talk resumes.</summary>
    public static void Request(string npcName)
    {
        if (!string.IsNullOrEmpty(npcName)) requests[npcName] = Time.realtimeSinceStartup;
    }

    /// <summary>The hosting ended without the talk (traveller gone): nothing to resume any more.</summary>
    public static void Cancel(string npcName)
    {
        if (!string.IsNullOrEmpty(npcName)) requests.Remove(npcName);
    }

    /// <summary>True (once) when the conversation being built with <paramref name="npcName"/> is the resumed one.</summary>
    public static bool Consume(string npcName)
    {
        if (string.IsNullOrEmpty(npcName) || !requests.TryGetValue(npcName, out float at)) return false;
        requests.Remove(npcName);
        return Time.realtimeSinceStartup - at <= LifeSeconds;
    }
}
