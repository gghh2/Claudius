/// <summary>
/// Component of an NPC that adds its own facts to the AI prompts
/// (e.g. <see cref="TravellingMerchant"/>: route, travel news). Read by
/// <see cref="AIDialogueManager"/> on the NPC's GameObject, found by name.
/// Return null or empty to add nothing.
/// </summary>
public interface INPCDialogueContext
{
    /// <summary>System block injected in the chat call at each conversation start / resume.</summary>
    string BuildChatContext();

    /// <summary>Extra instructions appended to the quest analysis prompt (call 2).</summary>
    string BuildQuestAnalysisContext();
}
