using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// « Only the host calls the AI » (CLAUDE.md, ETUDE_MULTIJOUEUR §7.9), for every AI use of a network client (lot
/// mp_dialogue): while the client is in a session, <see cref="AIService.Provider"/> is this relay. Each request goes
/// to the host (<see cref="NetDialogue"/>), which runs it on its own provider and sends the text back. A client never
/// needs a key; Ollama on the host serves everyone. The dialogue itself does not use it: the host builds the dialogue
/// prompts (<see cref="NetDialogueClient"/>); what remains goes through here (the actions analysis of the client's own
/// NPC, its population and catalogues while the world is not shared, chatter, the journal).
/// Solo and host: never active.
/// </summary>
public static class NetAIRelay
{
    /// <summary>Seconds a client waits for the host's answer (a local 7B can be slow).</summary>
    public const float TimeoutSeconds = 150f;

    static IAIProvider relay;
    static int nextId;
    static readonly HashSet<int> pending = new HashSet<int>();
    static readonly Dictionary<int, AIResponse> results = new Dictionary<int, AIResponse>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        relay = null; nextId = 0;
        pending.Clear(); results.Clear();
    }

    /// <summary>This machine is a network client with the dialogue transport up.</summary>
    public static bool Active => NetSession.IsClientOnly && NetDialogue.Ready;

    public static IAIProvider Provider => relay ?? (relay = new NetRelayAIProvider());

    internal static int Send(AIRequest request)
    {
        int id = ++nextId;
        pending.Add(id);
        NetDialogue.Instance.RequestCompletion(id, NetAIRequest.From(request));
        return id;
    }

    internal static void Receive(int id, bool success, string text)
    {
        if (!pending.Remove(id)) return;   // timed out meanwhile
        results[id] = success ? AIResponse.Ok(text) : AIResponse.Fail(string.IsNullOrEmpty(text) ? "échec chez l'hôte" : text);
    }

    internal static bool TryTake(int id, out AIResponse response)
    {
        if (results.TryGetValue(id, out response)) { results.Remove(id); return true; }
        return false;
    }

    internal static void Forget(int id) { pending.Remove(id); results.Remove(id); }

    internal static void OnSessionEnded()
    {
        pending.Clear();
        results.Clear();
    }
}

/// <summary>The provider of a network client: <see cref="NetAIRelay"/>.</summary>
public sealed class NetRelayAIProvider : IAIProvider
{
    public string DisplayName => "IA de l'hôte (réseau)";

    public bool IsConfigured => NetDialogue.Ready;

    public IEnumerator Complete(AIRequest request, Action<AIResponse> onComplete)
    {
        if (!NetDialogue.Ready)
        {
            onComplete?.Invoke(AIResponse.Fail("Pas de session réseau."));
            yield break;
        }
        int id = NetAIRelay.Send(request);
        float deadline = Time.realtimeSinceStartup + NetAIRelay.TimeoutSeconds;
        AIResponse response;
        while (!NetAIRelay.TryTake(id, out response))
        {
            if (!NetDialogue.Ready || Time.realtimeSinceStartup > deadline)
            {
                NetAIRelay.Forget(id);
                response = AIResponse.Fail("L'hôte n'a pas répondu.");
                break;
            }
            yield return null;
        }
        onComplete?.Invoke(response);
    }
}
