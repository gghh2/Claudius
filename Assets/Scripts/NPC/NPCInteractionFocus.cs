using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Picks the single NPC the player is interacting with. Only this NPC shows
/// "[E] Parler / [B] Boutique" (with its name) and answers the E key, so NPCs
/// standing together no longer stack prompts or compete for the key.
/// It is the NPC under the aim point (<see cref="InteractionAim"/>), in first and third person alike
/// (BUG-20261217-222842): the reticle decides, among the NPCs in interaction range and every other
/// interactable (a seat, the fire, a node), so E never talks to one NPC while another thing is aimed.
/// Its name shows (<see cref="NPCNameDisplay"/>); with none in reach, the NPC looked at farther away
/// (<see cref="NPCLookTarget"/>, same aim ray) shows its name without a prompt.
/// </summary>
public static class NPCInteractionFocus
{
    static readonly HashSet<NPC> InRange = new HashSet<NPC>();
    static NPC current;
    static int computedFrame = -1;

    /// <summary>Registers / unregisters an NPC whose player is within interaction range.</summary>
    public static void SetInRange(NPC npc, bool inRange)
    {
        if (inRange) InRange.Add(npc);
        else InRange.Remove(npc);
        computedFrame = -1;
    }

    /// <summary>True if an NPC is the interaction target (other E users give way).</summary>
    public static bool Any => Current != null;

    /// <summary>The focused NPC this frame, or null.</summary>
    public static NPC Current
    {
        get
        {
            if (computedFrame == Time.frameCount) return current;
            computedFrame = Time.frameCount;
            current = null;
            InRange.RemoveWhere(n => n == null || !n.isActiveAndEnabled);
            Component aimed = InteractionAim.Target;
            NPC npc = aimed != null ? aimed.GetComponent<NPC>() : null;
            if (npc != null && InRange.Contains(npc)) current = npc;
            return current;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetOnPlay()
    {
        InRange.Clear();
        current = null;
        computedFrame = -1;
    }
}
