using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Arguments of a world request, and result of its answer (lot mp_requetes_1): strings, ints and floats, each list read
/// back in the order it was written. Generic on purpose: a new request needs no serializer of its own.
/// </summary>
public sealed class RequestArgs
{
    public readonly List<string> Strings = new List<string>();
    public readonly List<int> Ints = new List<int>();
    public readonly List<float> Floats = new List<float>();

    public RequestArgs S(string value) { Strings.Add(value ?? ""); return this; }
    public RequestArgs I(int value) { Ints.Add(value); return this; }
    public RequestArgs F(float value) { Floats.Add(value); return this; }

    /// <summary>String <paramref name="index"/> (empty when missing).</summary>
    public string Str(int index) => index >= 0 && index < Strings.Count ? Strings[index] ?? "" : "";
    /// <summary>Int <paramref name="index"/>, or <paramref name="fallback"/> when missing.</summary>
    public int Int(int index, int fallback = 0) => index >= 0 && index < Ints.Count ? Ints[index] : fallback;
    /// <summary>Float <paramref name="index"/>, or <paramref name="fallback"/> when missing.</summary>
    public float Float(int index, float fallback = 0f) => index >= 0 && index < Floats.Count ? Floats[index] : fallback;

    public override string ToString() =>
        $"[{string.Join("|", Strings)}] [{string.Join("|", Ints)}] [{string.Join("|", Floats)}]";
}

/// <summary>
/// The player a request is run for, on the machine that runs it: the local player (solo, the host's own actions:
/// <see cref="Identity"/> set) or another player of the session (host only: no <see cref="PlayerIdentity"/> here, his
/// character lives on his machine; only his name and where his avatar stands).
/// The world half of a request validates with it (distance to the shop, the NPC, the fire...).
/// </summary>
public sealed class RequestActor
{
    readonly Func<Vector3?> position;

    /// <summary>Network client id (solo: 0, the host's).</summary>
    public ulong ClientId { get; }
    /// <summary>Display name (toasts, logs).</summary>
    public string Name { get; }
    /// <summary>The player of this machine (solo, host acting for itself); null for a remote player.</summary>
    public PlayerIdentity Identity { get; }
    /// <summary>A player of another machine (host side of a client's request).</summary>
    public bool IsRemote => Identity == null;

    RequestActor(ulong clientId, string name, PlayerIdentity identity, Func<Vector3?> position)
    {
        ClientId = clientId;
        Name = string.IsNullOrEmpty(name) ? "Voyageur" : name;
        Identity = identity;
        this.position = position;
    }

    /// <summary>The local player (solo, or the host's own action).</summary>
    public static RequestActor Local(PlayerIdentity who) =>
        new RequestActor(0, who != null ? who.name : null, who, () => who != null ? who.transform.position : (Vector3?)null);

    /// <summary>A remote player (host side): <paramref name="position"/> reads his avatar, null when it is gone.</summary>
    public static RequestActor Remote(ulong clientId, string name, Func<Vector3?> position) =>
        new RequestActor(clientId, name, null, position);

    /// <summary>Where the player stands now (false: unknown, avatar not spawned yet).</summary>
    public bool TryGetPosition(out Vector3 p)
    {
        Vector3? v = position != null ? position() : null;
        p = v ?? Vector3.zero;
        return v.HasValue;
    }

    /// <summary>The player stands within <paramref name="radius"/> m of <paramref name="point"/> (flat distance). False when unknown.</summary>
    public bool Within(Vector3 point, float radius)
    {
        if (!TryGetPosition(out Vector3 p)) return false;
        float dx = p.x - point.x, dz = p.z - point.z;
        return dx * dx + dz * dz <= radius * radius;
    }
}

/// <summary>
/// The answer of a world request: done or refused, the toast for the player who asked (null = nothing to say), and what
/// he gets (<see cref="Result"/>: item ids, credits...). <see cref="Lost"/>: no answer came (host gone, timeout): the
/// client gives back what it had set aside.
/// </summary>
public sealed class RequestReply
{
    public bool Ok;
    public string Message;
    public NotificationType Type = NotificationType.Info;
    public RequestArgs Result = new RequestArgs();
    public bool Lost;

    public RequestReply Done(string message = null, NotificationType type = NotificationType.Success)
    {
        Ok = true;
        if (message != null) { Message = message; Type = type; }
        return this;
    }

    public RequestReply Refuse(string message, NotificationType type = NotificationType.Warning)
    {
        Ok = false;
        Message = message;
        Type = type;
        return this;
    }

    internal static RequestReply LostReply(string why) =>
        new RequestReply { Ok = false, Lost = true, Message = why, Type = NotificationType.Warning };
}

/// <summary>
/// Generic channel of the world requests, client → host (lot mp_requetes_1, ETUDE_MULTIJOUEUR step 2, ADR proposed in
/// the lot's POSE). Every change of the world a player makes is a « request » (<see cref="RequestFeedback"/>); in a
/// network session the host's world is the only truth, so a client's request must run there.
///
/// How a request is plugged (the model: <see cref="ShopRequests"/>):
///   1. Its world half is a host handler, registered once by name (<see cref="Register"/>, from a
///      <c>[RuntimeInitializeOnLoadMethod(BeforeSceneLoad)]</c>): it validates with the <see cref="RequestActor"/>
///      (distance, stock, state of the world) then applies, and fills the <see cref="RequestReply"/> (toast, result).
///      Feedback the world code sends through <see cref="RequestFeedback"/> meanwhile is captured into the reply.
///   2. The request method <c>TryXxx(PlayerIdentity who, ...)</c> keeps its solo / host body unchanged and starts with
///      <c>if (WorldRequests.Routes(who)) return SendXxx(...)</c>: on a client it checks the character side, sets aside
///      what the player GIVES (credits, the item sold or given: taken from his bag before sending), sends
///      (<see cref="Send"/>), and returns « sent ». The callback finishes the character side: grants what the host
///      answered (item bought, credits of a sale, change), or gives back what was set aside (refused / lost).
///   3. World state the request changes is replicated by the existing mirrors (NetPuppets, NetWorldTime, QuestNetSync,
///      <see cref="NetWorldEconomy"/> for stores, shelves, cash boxes, reputation, wounds).
/// The character (bag, purse, equipment) stays on the client's machine (ADR proposed): the host never sees it, it
/// trusts what the client set aside and validates the world. Solo and host: <see cref="Routes"/> is false, nothing
/// changes, the request runs at once as before.
/// </summary>
public static class WorldRequests
{
    /// <summary>The world half of a request, on the host: validate with <paramref name="actor"/>, apply, answer.</summary>
    public delegate void HostHandler(RequestActor actor, RequestArgs args, RequestReply reply);

    static readonly Dictionary<string, HostHandler> handlers = new Dictionary<string, HostHandler>();

    /// <summary>
    /// After a reply was handled on this client, or the host's world state was mirrored here
    /// (<see cref="NetWorldEconomy"/>): open panels refresh (shop shelves, purse).
    /// </summary>
    public static event Action WorldChanged;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { WorldChanged = null; }   // handlers stay: pure functions, registered again anyway

    /// <summary>Registers the host handler of <paramref name="kind"/> (« shop.buy »...). Registering again replaces it.</summary>
    public static void Register(string kind, HostHandler handler)
    {
        if (string.IsNullOrEmpty(kind) || handler == null) return;
        handlers[kind] = handler;
    }

    public static bool IsRegistered(string kind) => !string.IsNullOrEmpty(kind) && handlers.ContainsKey(kind);

    /// <summary>
    /// True when the request of <paramref name="who"/> must go to the host: this machine is a network client and
    /// <paramref name="who"/> is its player. Solo, host, no session: false (run the request here, as before).
    /// </summary>
    public static bool Routes(PlayerIdentity who) => who != null && who.IsLocal && NetWorldRequests.CanSend;

    /// <summary>
    /// Client: sends <paramref name="kind"/> to the host. <paramref name="onReply"/> runs on this machine when the answer
    /// comes (or when it is lost: <see cref="RequestReply.Lost"/>), never before this method returns.
    /// </summary>
    public static void Send(string kind, RequestArgs args, Action<RequestReply> onReply)
    {
        NetWorldRequests.Send(kind, args ?? new RequestArgs(), onReply);
    }

    /// <summary>Shows the reply's toast to the player of this machine (the usual end of a client callback).</summary>
    public static void Show(RequestReply reply)
    {
        if (reply != null) RequestFeedback.Show(PlayerRegistry.LocalIdentity, reply.Message, reply.Type);
    }

    /// <summary>Host: runs the world half of <paramref name="kind"/> for <paramref name="actor"/>; never throws.</summary>
    internal static RequestReply RunOnHost(string kind, RequestActor actor, RequestArgs args)
    {
        var reply = new RequestReply();
        if (!handlers.TryGetValue(kind ?? "", out HostHandler handler))
            return reply.Refuse("L'hôte ne connaît pas cette action (versions différentes ?).");
        using (RequestFeedback.CaptureInto(reply))
        {
            try { handler(actor, args ?? new RequestArgs(), reply); }
            catch (Exception e)
            {
                Debug.LogException(e);
                reply.Refuse("L'hôte n'a pas pu faire cette action.");
            }
        }
        return reply;
    }

    internal static void RaiseWorldChanged()
    {
        try { WorldChanged?.Invoke(); }
        catch (Exception e) { Debug.LogException(e); }
    }

    // ───────────────────────── Shared helpers for the host handlers ─────────────────────────

    /// <summary>A client's request about an NPC (gift, bandage) is accepted when his avatar stands this close to it (m).</summary>
    public const float NpcReach = 20f;

    /// <summary>The NPC named <paramref name="npcName"/> (host world), or null.</summary>
    public static NPC FindNpc(string npcName)
    {
        if (string.IsNullOrEmpty(npcName)) return null;
        GameObject go = QuestManagerHelper.FindExistingNPCByName(npcName);
        return go != null ? go.GetComponent<NPC>() : null;
    }
}
