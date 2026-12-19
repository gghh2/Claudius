using UnityEngine;

/// <summary>
/// What the chatter director (<see cref="NPCChatter"/>) needs of a routine: who is talking with whom
/// (a day chat or the evening vigil), a chat started on purpose near a listening player, and a chat
/// kept going while a spoken exchange of 3 or 4 lines plays.
/// </summary>
public partial class NPCRoutine
{
    /// <summary>The NPC it is chatting with right now (day chat), or null.</summary>
    public NPCRoutine ChatPartnerNow => Current == State.Chat ? chatPartner : null;

    /// <summary>Seated (or lying) at the evening fire of its hamlet.</summary>
    public bool AtVigil => inVigil && Current == State.Rest;

    /// <summary>Nearest neighbour at the same vigil fire, or null.</summary>
    public NPCRoutine VigilNeighbour() => AtVigil ? NearestVigilMate() : null;

    /// <summary>Still in the same talk as <paramref name="other"/> (same day chat, or the same fire).</summary>
    public bool TalksWith(NPCRoutine other)
    {
        if (other == null) return false;
        if (ChatPartnerNow == other && other.ChatPartnerNow == this) return true;
        return AtVigil && other.AtVigil && other.nightHamlet == nightHamlet
               && (other.transform.position - transform.position).sqrMagnitude <= VigilChatRadius * VigilChatRadius;
    }

    /// <summary>Free for a chat started on purpose: standing, idle, by day.</summary>
    bool FreeForPromptedChat()
    {
        if (!IsFreeToChat() || Posed || nightFlag) return false;
        return Current == State.Idle || Current == State.Linger || Current == State.Stroll;
    }

    /// <summary>
    /// Starts a chat with a free neighbour within <paramref name="radius"/> (m), lasting
    /// <paramref name="seconds"/>. The usual path then runs: ChatStarted, news swap, bubbles.
    /// </summary>
    public bool TryPromptedChat(float radius, float seconds)
    {
        if (!started || !FreeForPromptedChat()) return false;
        NPCRoutine best = null;
        float bestDistance = radius * radius;
        foreach (NPCRoutine other in All)
        {
            if (other == null || other == this || !other.started || !other.FreeForPromptedChat()) continue;
            float d = (other.transform.position - transform.position).sqrMagnitude;
            if (d < bestDistance) { bestDistance = d; best = other; }
        }
        if (best == null) return false;
        StartChat(best, seconds);
        return true;
    }

    /// <summary>Keeps a day chat with its partner going for at least <paramref name="seconds"/> more.</summary>
    public void KeepChatting(float seconds)
    {
        NPCRoutine partner = ChatPartnerNow;
        if (partner == null) return;
        float end = Time.time + seconds;
        if (stateEndTime < end) stateEndTime = end;
        if (partner.stateEndTime < end) partner.stateEndTime = end;
    }
}
