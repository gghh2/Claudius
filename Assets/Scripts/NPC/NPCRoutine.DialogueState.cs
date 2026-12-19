/// <summary>
/// What the dialogue prompts need to know of the routine (BACKLOG « Actions de dialogue — limites »):
/// is the NPC already seated, and seated with the traveller it hosts.
/// </summary>
public partial class NPCRoutine
{
    /// <summary>Seated next to the traveller it invited (hosting, seated phase).</summary>
    public bool SeatedWithTraveller => hostPhase == HostPhase.Seated;

    /// <summary>Sitting or lying right now (day seat, vigil, hosting, ground).</summary>
    public bool IsSeated => Posed;
}
