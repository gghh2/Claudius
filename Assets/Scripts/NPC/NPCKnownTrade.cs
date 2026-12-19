/// <summary>
/// The trade of an NPC as the traveller knows it (F7 BUG-20261218-104451): shown under its name
/// (<see cref="NPCNameDisplay"/>) once the traveller has talked with it, never before (a stranger's
/// trade is not written on its face).
/// « Known » = a first conversation took place: the dialogue history (<see cref="AIDialogueManager.HasSpokenToNPC"/>)
/// or the NPC memory of a past encounter (saved, survives a reload).
/// Multi (ADR 0003): this is the local player's knowledge, like the dialogue history it reads; it moves to the
/// character's data with it.
/// </summary>
public static class NPCKnownTrade
{
    /// <summary>« Chasseuse », « Pisteur des collines »... when the traveller knows it, else null.</summary>
    public static string Of(NPC npc)
    {
        if (npc == null || string.IsNullOrEmpty(npc.npcName)) return null;
        string role = (npc.npcRole ?? "").Trim().Trim('"');
        if (role.Length == 0 || !IsKnown(npc.npcName)) return null;
        return char.ToUpperInvariant(role[0]) + role.Substring(1);
    }

    /// <summary>The traveller has already talked with <paramref name="npcName"/>.</summary>
    public static bool IsKnown(string npcName)
    {
        AIDialogueManager dm = AIDialogueManager.Instance;
        if (dm == null || string.IsNullOrEmpty(npcName)) return false;
        if (dm.HasSpokenToNPC(npcName)) return true;
        NPCMemoryEntry entry = dm.Memory != null ? dm.Memory.Get(npcName) : null;
        return entry != null && (entry.encounters > 0 || entry.turns.Count > 0);
    }
}
