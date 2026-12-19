using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Transport of the world requests (lot mp_requetes_1, <see cref="WorldRequests"/>), NGO named messages like
/// <see cref="NetWorldTime"/> (no network prefab, nothing to build):
///   - client → host « claudius.req »: request id, kind, arguments;
///   - host → that client only « claudius.req.reply »: request id, ok, toast, toast type, result.
/// The host runs the request's handler with the client as a <see cref="RequestActor"/> (his avatar's position).
/// A request without an answer after <see cref="TimeoutSeconds"/>, or when the session ends, is « lost »: its callback
/// runs with <see cref="RequestReply.Lost"/> and the client gives back what it had set aside.
/// Solo: <see cref="NetSession.IsActive"/> is false, <see cref="CanSend"/> too, nothing here runs.
/// </summary>
public static class NetWorldRequests
{
    const string RequestMessage = "claudius.req";
    const string ReplyMessage = "claudius.req.reply";
    const string LogTag = "[NET][REQ]";
    /// <summary>Seconds a client waits for the host's answer before giving back what it set aside.</summary>
    public const float TimeoutSeconds = 15f;
    const int MaxMessageBytes = 64 * 1024;

    sealed class Pending
    {
        public string Kind;
        public float SentAt;
        public Action<RequestReply> Callback;
    }

    static readonly Dictionary<uint, Pending> pending = new Dictionary<uint, Pending>();
    static readonly List<uint> expired = new List<uint>();
    static CustomMessagingManager registered;
    static GameObject driver;
    static uint nextId = 1;

    internal static bool Verbose => GlobalDebugManager.IsDebugEnabled(DebugSystem.Player);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        pending.Clear();
        registered = null;
        driver = null;
        nextId = 1;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Install()
    {
        if (driver != null) return;
        driver = new GameObject("NetWorldRequests");
        driver.hideFlags = HideFlags.HideInHierarchy;
        UnityEngine.Object.DontDestroyOnLoad(driver);
        driver.AddComponent<NetWorldRequestsDriver>();
    }

    /// <summary>This machine is a network client whose requests can reach the host now.</summary>
    public static bool CanSend => NetSession.IsClientOnly && NetWorldTime.Manager != null;

    /// <summary>Called every frame by <see cref="NetWorldRequestsDriver"/>.</summary>
    internal static void Tick()
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null)
        {
            registered = null;   // the manager is gone with its handlers
            if (pending.Count > 0) FailAll("La partie réseau est terminée : action annulée.");
            return;
        }
        if (registered != nm.CustomMessagingManager)
        {
            registered = nm.CustomMessagingManager;
            registered.RegisterNamedMessageHandler(RequestMessage, OnRequest);
            registered.RegisterNamedMessageHandler(ReplyMessage, OnReply);
        }
        if (pending.Count == 0) return;
        expired.Clear();
        foreach (KeyValuePair<uint, Pending> kv in pending)
            if (Time.unscaledTime - kv.Value.SentAt > TimeoutSeconds) expired.Add(kv.Key);
        foreach (uint id in expired)
        {
            Pending p = pending[id];
            pending.Remove(id);
            Debug.LogWarning($"{LogTag} Pas de réponse de l'hôte à « {p.Kind} » : rendu de ce qui avait été mis de côté.");
            Complete(p, RequestReply.LostReply("L'hôte n'a pas répondu : action annulée."));
        }
    }

    static void FailAll(string why)
    {
        var all = new List<Pending>(pending.Values);
        pending.Clear();
        foreach (Pending p in all) Complete(p, RequestReply.LostReply(why));
    }

    static void Complete(Pending p, RequestReply reply)
    {
        try { p.Callback?.Invoke(reply); }
        catch (Exception e) { Debug.LogException(e); }
        WorldRequests.RaiseWorldChanged();
    }

    // ───────────────────────── Serialization ─────────────────────────

    static void WriteArgs(FastBufferWriter w, RequestArgs a)
    {
        w.WriteValueSafe((ushort)a.Strings.Count);
        foreach (string s in a.Strings) w.WriteValueSafe(s ?? "");
        w.WriteValueSafe((ushort)a.Ints.Count);
        foreach (int i in a.Ints) w.WriteValueSafe(i);
        w.WriteValueSafe((ushort)a.Floats.Count);
        foreach (float f in a.Floats) w.WriteValueSafe(f);
    }

    static RequestArgs ReadArgs(FastBufferReader r)
    {
        var a = new RequestArgs();
        r.ReadValueSafe(out ushort n);
        for (int k = 0; k < n; k++) { r.ReadValueSafe(out string s); a.Strings.Add(s); }
        r.ReadValueSafe(out n);
        for (int k = 0; k < n; k++) { r.ReadValueSafe(out int i); a.Ints.Add(i); }
        r.ReadValueSafe(out n);
        for (int k = 0; k < n; k++) { r.ReadValueSafe(out float f); a.Floats.Add(f); }
        return a;
    }

    // ───────────────────────── Client ─────────────────────────

    internal static void Send(string kind, RequestArgs args, Action<RequestReply> onReply)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || nm.IsServer)
        {
            // Called without a session (a caller that did not check WorldRequests.Routes): nothing can answer.
            onReply?.Invoke(RequestReply.LostReply("Pas de partie réseau : action annulée."));
            return;
        }
        if (registered != nm.CustomMessagingManager) Tick();   // handlers ready before the answer can come
        uint id = nextId++;
        using (var w = new FastBufferWriter(256, Allocator.Temp, MaxMessageBytes))
        {
            w.WriteValueSafe(id);
            w.WriteValueSafe(kind ?? "");
            WriteArgs(w, args);
            nm.CustomMessagingManager.SendNamedMessage(RequestMessage, NetworkManager.ServerClientId, w, NetworkDelivery.ReliableFragmentedSequenced);
        }
        pending[id] = new Pending { Kind = kind, SentAt = Time.unscaledTime, Callback = onReply };
        if (Verbose) Debug.Log($"{LogTag} Requête n°{id} « {kind} » envoyée à l'hôte {args}");
    }

    static void OnReply(ulong sender, FastBufferReader reader)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || nm.IsServer) return;
        reader.ReadValueSafe(out uint id);
        reader.ReadValueSafe(out bool ok);
        reader.ReadValueSafe(out string message);
        reader.ReadValueSafe(out byte type);
        RequestArgs result = ReadArgs(reader);
        if (!pending.TryGetValue(id, out Pending p)) return;   // already timed out: what was set aside was given back
        pending.Remove(id);
        var reply = new RequestReply
        {
            Ok = ok, Message = string.IsNullOrEmpty(message) ? null : message, Type = (NotificationType)type, Result = result
        };
        if (Verbose) Debug.Log($"{LogTag} Réponse n°{id} « {p.Kind} » : {(ok ? "acceptée" : "refusée")} {reply.Message} {result}");
        Complete(p, reply);
    }

    // ───────────────────────── Host ─────────────────────────

    static void OnRequest(ulong sender, FastBufferReader reader)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || !nm.IsServer) return;
        reader.ReadValueSafe(out uint id);
        reader.ReadValueSafe(out string kind);
        RequestArgs args = ReadArgs(reader);

        RequestReply reply;
        if (!SceneNames.IsGameActive)
            reply = new RequestReply().Refuse("Le monde de l'hôte n'est pas prêt : réessaie dans un instant.");
        else
        {
            RequestActor actor = RequestActor.Remote(sender, NetSession.NameOf(sender), () => AvatarPosition(sender));
            reply = WorldRequests.RunOnHost(kind, actor, args);
        }
        if (Verbose || !reply.Ok)
            Debug.Log($"{LogTag} {NetSession.NameOf(sender)} : « {kind} » {args} → {(reply.Ok ? "fait" : "refusé")}{(reply.Message != null ? " (" + reply.Message + ")" : "")}");

        using (var w = new FastBufferWriter(256, Allocator.Temp, MaxMessageBytes))
        {
            w.WriteValueSafe(id);
            w.WriteValueSafe(reply.Ok);
            w.WriteValueSafe(reply.Message ?? "");
            w.WriteValueSafe((byte)reply.Type);
            WriteArgs(w, reply.Result ?? new RequestArgs());
            nm.CustomMessagingManager.SendNamedMessage(ReplyMessage, sender, w, NetworkDelivery.ReliableFragmentedSequenced);
        }
        // The world changed: the mirror (stores, shelves, reputation) goes out at its next check, sooner than its period.
        if (reply.Ok) NetWorldEconomy.MarkDirty();
    }

    /// <summary>Where the avatar of <paramref name="clientId"/> stands on the host, or null.</summary>
    static Vector3? AvatarPosition(ulong clientId)
    {
        foreach (NetworkAvatar a in NetworkAvatar.All)
            if (a != null && a.IsSpawned && a.OwnerClientId == clientId) return a.transform.position;
        return null;
    }
}

/// <summary>Per-frame driver of <see cref="NetWorldRequests"/> and <see cref="NetWorldEconomy"/> (persistent, hidden).</summary>
public class NetWorldRequestsDriver : MonoBehaviour
{
    void Update()
    {
        NetWorldRequests.Tick();
        NetWorldEconomy.Tick();
    }
}
