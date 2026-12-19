using UnityEngine;

/// <summary>
/// The worry of an NPC who wants a word (<see cref="NPCErrandBoard"/>), for its dialogue: the chat call learns
/// what preoccupies it (it says so in its welcome), the quest analysis call which mission answers it if the
/// player offers to help. Empty when the NPC has no need right now. Added on the NPC by the board, kept after.
/// </summary>
[DisallowMultipleComponent]
public class NPCErrandContext : MonoBehaviour, INPCDialogueContext
{
    NPC npc;

    string NpcName
    {
        get
        {
            if (npc == null) npc = GetComponent<NPC>();
            return npc != null ? npc.npcName : null;
        }
    }

    public string BuildChatContext() => NPCErrandBoard.ChatContextFor(NpcName);

    public string BuildQuestAnalysisContext() => NPCErrandBoard.AnalysisContextFor(NpcName);
}
