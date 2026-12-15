using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Picks the single NPC the player is interacting with: the closest one in
/// interaction range, preferring those in front of the camera. Only this NPC
/// shows "[E] Parler / [B] Boutique" and answers the E key, so NPCs standing
/// together no longer stack prompts or compete for the key.
/// In first person it is the NPC under the reticle (<see cref="InteractionAim"/>).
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

    /// <summary>True if at least one NPC is in range (other names fade a bit).</summary>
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
            if (InteractionAim.FirstPerson)
            {
                Component aimed = InteractionAim.Target;
                NPC npc = aimed != null ? aimed.GetComponent<NPC>() : null;
                if (npc != null && InRange.Contains(npc)) current = npc;
                return current;
            }
            float best = float.MaxValue;
            Camera cam = Camera.main;
            PlayerControllerCC player = Object.FindFirstObjectByType<PlayerControllerCC>();
            Vector3 origin = player != null ? player.transform.position : (cam != null ? cam.transform.position : Vector3.zero);

            InRange.RemoveWhere(n => n == null || !n.isActiveAndEnabled);
            foreach (NPC npc in InRange)
            {
                float score = (npc.transform.position - origin).sqrMagnitude;
                if (cam != null)
                {
                    Vector3 toNpc = npc.transform.position - cam.transform.position;
                    if (Vector3.Dot(cam.transform.forward, toNpc) < 0f) score *= 4f; // behind the camera
                }
                if (score < best) { best = score; current = npc; }
            }
            // A fire seat clearly looked at wins over the NPC: one prompt, one action for E (BUG-20261214-194636).
            if (current != null && PlayerFireSeat.SeatClearlyAimedOver(current)) current = null;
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
