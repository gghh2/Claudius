/// <summary>Where the lines of NPC-to-NPC chatter come from (Options > Jeu > « Bavardages des PNJ »).</summary>
public enum NPCChatterMode
{
    /// <summary>AI with the local model (free), templates with the cloud model (paid).</summary>
    Auto = 0,
    /// <summary>Always the built-in French templates (no AI call).</summary>
    Templates = 1,
    /// <summary>Always an AI call (cloud included), templates as the fallback.</summary>
    AI = 2,
}

/// <summary>Resolution of <see cref="GameSettings.NpcChatter"/> against the AI backend in use.</summary>
public static class NPCChatterSettings
{
    public const string ModeKey = "Npc.ChatterMode";

    public static string Label(NPCChatterMode mode)
    {
        switch (mode)
        {
            case NPCChatterMode.Templates: return "Simples";
            case NPCChatterMode.AI: return "IA";
            default: return "Auto";
        }
    }

    /// <summary>True when chatter lines should be asked to the AI provider.</summary>
    public static bool UseAI
    {
        get
        {
            switch (GameSettings.NpcChatter)
            {
                case NPCChatterMode.Templates: return false;
                case NPCChatterMode.AI: return true;
                default:
                    return AIService.GetConfiguredBackend(out _) == AIService.BackendOllama;
            }
        }
    }
}
