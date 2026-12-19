using UnityEngine;

/// <summary>
/// The reputation in a network session (lot mp_requetes_1): one reputation per hamlet for the whole group (ADR 0008),
/// held by the host and mirrored to the clients (<see cref="NetWorldEconomy"/>). On a client, every change asked of
/// <see cref="HamletReputation"/> (<see cref="HamletReputation.Add"/>, <see cref="HamletReputation.AddCapped"/>,
/// <see cref="HamletReputation.AddBias"/>: a theft, a work for the hamlet, a pen beast hurt...) is sent to the host as the
/// request « reputation.change » instead of being applied to the local copy; the host applies it with the same method,
/// its news and toasts included, and the mirror brings the new scores back. Not sent while the client replaces its
/// copy with the host's (<see cref="NetWorldEconomy.Applying"/>) or applies the host's quest journal
/// (<see cref="QuestNetSync.QuietApply"/>): those changes are already the host's. Solo and host: nothing changes.
/// </summary>
public static class ReputationRequests
{
    public enum Op { Add = 0, AddCapped = 1, Bias = 2 }

    public const string Kind = "reputation.change";
    /// <summary>Largest change accepted from a client in one request (the biggest source is a quest, about 10).</summary>
    public const float MaxRemoteAmount = 25f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Register() => WorldRequests.Register(Kind, HostApply);

    /// <summary>
    /// Network client: sends the change to the host and returns true (the caller applies nothing locally).
    /// False everywhere else: the caller applies it as before.
    /// </summary>
    public static bool Forward(Op op, string target, float amount, ReputationReason reason, float dailyCap, string sourceFact, string witness)
    {
        if (!NetWorldRequests.CanSend || NetWorldEconomy.Applying || QuestNetSync.QuietApply) return false;
        var args = new RequestArgs().S(target).S(sourceFact).S(witness).I((int)op).I((int)reason).F(amount).F(dailyCap);
        WorldRequests.Send(Kind, args, null);   // no answer to show: the mirror brings the scores, the host its toasts
        return true;
    }

    /// <summary>Host: a client's reputation change, applied with the same methods (bounded, known hamlet or NPC).</summary>
    static void HostApply(RequestActor actor, RequestArgs args, RequestReply reply)
    {
        string target = args.Str(0);
        string fact = NullIfEmpty(args.Str(1));
        string witness = NullIfEmpty(args.Str(2));
        var op = (Op)args.Int(0);
        var reason = (ReputationReason)args.Int(1);
        float amount = Mathf.Clamp(args.Float(0), -MaxRemoteAmount, MaxRemoteAmount);
        float cap = Mathf.Clamp(args.Float(1), 0f, MaxRemoteAmount);
        if (string.IsNullOrEmpty(target) || float.IsNaN(amount)) { reply.Refuse(null); return; }

        switch (op)
        {
            case Op.Bias:
                if (WorldRequests.FindNpc(target) == null) { reply.Refuse(null); return; }
                HamletReputation.AddBias(target, amount);
                break;
            case Op.AddCapped:
                if (HamletStores.Get(target) == null) { reply.Refuse(null); return; }
                HamletReputation.AddCapped(target, amount, reason, cap, fact, witness);
                break;
            default:
                if (HamletStores.Get(target) == null) { reply.Refuse(null); return; }
                HamletReputation.Add(target, amount, reason, fact, witness);
                break;
        }
        reply.Done();
    }

    static string NullIfEmpty(string s) => string.IsNullOrEmpty(s) ? null : s;
}
